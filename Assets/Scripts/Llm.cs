// 本地 Ollama 调用：关闭思考、JSON schema 约束输出、请求队列、统计。
// 沿用 npc-lab 的经验：走原生 /api/chat（/v1 兼容接口不认 think=false）。
// 队列带优先级：玩家正在等的对话（0）先于后台的记忆整理（1）。
// 环境变量：OLLAMA_URL（默认 http://localhost:11434）、NPC_MODEL（默认 qwen3.5:4b）。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

[Serializable] public class OllamaMsg { public string role, content; }

[Serializable]
public class OllamaResp
{
    public OllamaMsg message;
    public int prompt_eval_count, eval_count;
    public long total_duration, prompt_eval_duration, eval_duration;   // 纳秒
}

public class LlmResult
{
    public bool ok; public string content, error, tag;
    public int promptTokens, outputTokens;
    public float latency, wait;   // 秒：从发出到返回；排队等待
}

class LlmJob
{
    public string system, user, schema, tag; public float temp; public int priority, maxTokens;
    public Action<LlmResult> cb; public float enqueued, started; public Task<string> task;
}

public class Llm : MonoBehaviour
{
    public string url, model, lastError = "";
    public bool online, modelFound, warming;   // warming：模型正在载入显存
    public int maxConcurrent = 2;

    // 统计（预热请求不计入）
    public int calls, fails, dialogueCalls, backgroundCalls;
    public long promptTokens, outputTokens;
    public double evalSeconds, prefillSeconds;
    public float lastLatency;
    public readonly List<float> latencies = new List<float>();
    public readonly List<float> waits = new List<float>();

    static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
    readonly List<LlmJob> queue = new List<LlmJob>();
    readonly List<LlmJob> running = new List<LlmJob>();
    Task<string> checkTask;
    float nextCheck;

    public int InFlight { get { return running.Count; } }
    public int Queued { get { return queue.Count; } }

    void Awake()
    {
        url = Env("OLLAMA_URL", "http://localhost:11434").TrimEnd('/');
        model = Env("NPC_MODEL", "qwen3.5:4b");
        Check();
    }

    static string Env(string key, string fallback)
    {
        string v = Environment.GetEnvironmentVariable(key);
        return string.IsNullOrEmpty(v) ? fallback : v;
    }

    public void Check() { checkTask = Get(url + "/api/tags"); }

    static async Task<string> Get(string u)
    {
        try
        {
            using (var r = await http.GetAsync(u).ConfigureAwait(false))
            {
                string s = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                return r.IsSuccessStatusCode ? s : "ERR:" + (int)r.StatusCode + " " + s;
            }
        }
        catch (Exception e) { return "ERR:" + e.Message; }
    }

    static async Task<string> Post(string u, string body)
    {
        try
        {
            using (var c = new StringContent(body, Encoding.UTF8, "application/json"))
            using (var r = await http.PostAsync(u, c).ConfigureAwait(false))
            {
                string s = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
                return r.IsSuccessStatusCode ? s : "ERR:" + (int)r.StatusCode + " " + s;
            }
        }
        catch (Exception e) { return "ERR:" + e.Message; }
    }

    /// <summary>JSON 字符串字面量（带引号）。</summary>
    public static string Q(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char ch in s ?? "")
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                    else sb.Append(ch);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    /// <summary>排队发一次请求。回调总在主线程、之后的某一帧执行。</summary>
    public void Ask(string tag, int priority, string system, string user, string schema, float temp, Action<LlmResult> cb, int maxTokens = 220)
    {
        queue.Add(new LlmJob
        {
            tag = tag, priority = priority, system = system, user = user, schema = schema, temp = temp,
            cb = cb, enqueued = Time.realtimeSinceStartup, maxTokens = maxTokens,
        });
    }

    void Update()
    {
        float now = Time.realtimeSinceStartup;

        if (checkTask != null && checkTask.IsCompleted)
        {
            string s = checkTask.Result;
            checkTask = null;
            bool was = online;
            online = !s.StartsWith("ERR:");
            modelFound = online && s.Contains("\"" + model + "\"");
            lastError = !online ? "连不上 Ollama（" + url + "）" : (modelFound ? "" : "没找到模型 " + model + "，请先运行 ollama pull " + model);
            nextCheck = now + (online ? 60f : 10f);
            if (online && !was && modelFound)   // 预热：把模型载入显存，免得第一句对话特别慢
            {
                warming = true;
                Ask("warmup", 1, "只输出 JSON。", "说 ok", "{\"type\":\"object\",\"required\":[\"ok\"],\"properties\":{\"ok\":{\"type\":\"boolean\"}}}", 0f, r => warming = false, 8);
            }
        }
        else if (checkTask == null && now >= nextCheck) Check();

        for (int i = running.Count - 1; i >= 0; i--)
        {
            LlmJob j = running[i];
            if (!j.task.IsCompleted) continue;
            running.RemoveAt(i);
            Finish(j, j.task.Result, now);
        }

        while (queue.Count > 0 && (running.Count < maxConcurrent || !online))
        {
            int best = 0;
            for (int i = 1; i < queue.Count; i++) if (queue[i].priority < queue[best].priority) best = i;
            LlmJob j = queue[best];
            queue.RemoveAt(best);
            if (!online)   // 离线：立刻失败，调用方走兜底逻辑，游戏照常能玩
            {
                if (j.cb != null) j.cb(new LlmResult { ok = false, tag = j.tag, error = "offline" });
                continue;
            }
            j.started = now;
            string body = "{\"model\":" + Q(model) + ",\"stream\":false,\"think\":false,\"keep_alive\":\"30m\",\"format\":" + j.schema
                + ",\"options\":{\"temperature\":" + j.temp.ToString(CultureInfo.InvariantCulture) + ",\"num_predict\":" + j.maxTokens + "}"
                + ",\"messages\":[{\"role\":\"system\",\"content\":" + Q(j.system) + "},{\"role\":\"user\",\"content\":" + Q(j.user) + "}]}";
            j.task = Post(url + "/api/chat", body);
            running.Add(j);
        }
    }

    void Finish(LlmJob j, string raw, float now)
    {
        var res = new LlmResult { tag = j.tag, latency = now - j.started, wait = j.started - j.enqueued };
        if (raw.StartsWith("ERR:"))
        {
            res.error = raw.Length > 200 ? raw.Substring(0, 200) : raw;
        }
        else
        {
            try
            {
                var r = JsonUtility.FromJson<OllamaResp>(raw);
                if (r != null && r.message != null && !string.IsNullOrEmpty(r.message.content))
                {
                    res.ok = true;
                    res.content = r.message.content;
                    res.promptTokens = r.prompt_eval_count;
                    res.outputTokens = r.eval_count;
                    if (j.tag != "warmup")
                    {
                        evalSeconds += r.eval_duration / 1e9;
                        prefillSeconds += r.prompt_eval_duration / 1e9;
                    }
                }
                else res.error = "empty response";
            }
            catch (Exception e) { res.error = "bad json: " + e.Message; }
        }

        if (j.tag != "warmup")
        {
            calls++;
            if (j.priority == 0) dialogueCalls++; else backgroundCalls++;
            if (res.ok)
            {
                promptTokens += res.promptTokens;
                outputTokens += res.outputTokens;
                lastLatency = res.latency;
                latencies.Add(res.latency);
                waits.Add(res.wait);
                if (latencies.Count > 200) { latencies.RemoveAt(0); waits.RemoveAt(0); }
            }
            else { fails++; lastError = res.error; }
        }
        if (j.cb != null) j.cb(res);
    }

    public static float Avg(List<float> xs)
    {
        if (xs.Count == 0) return 0f;
        float s = 0f;
        for (int i = 0; i < xs.Count; i++) s += xs[i];
        return s / xs.Count;
    }

    public static float Pct(List<float> xs, float p)
    {
        if (xs.Count == 0) return 0f;
        var c = new List<float>(xs);
        c.Sort();
        return c[Mathf.Clamp(Mathf.CeilToInt(p * c.Count) - 1, 0, c.Count - 1)];
    }
}
