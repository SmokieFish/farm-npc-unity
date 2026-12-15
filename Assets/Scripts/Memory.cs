// 记忆系统。
// - 事件只存一份（events）。每个 NPC 只保存对事件的引用，加上自己的感受和重要度。
// - 在场才记得：事件发生时，当事人和附近醒着的 NPC 得到「亲历」记忆，其他人只能靠闲聊听说。
// - 情感（valence）和重要度（importance）换算成好感，好感影响买不买菜、打不打折。
// - 不遗忘，只精简：原始记忆一直保留；每天夜里把新记忆并进一段「印象」摘要。
//   对话时提示词里只放印象和最相关的几条，控制输入长度。
using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class GameEvent
{
    public int id, day, minute, target;   // target：当事 NPC 的编号
    public string kind, text;
    public float valence, importance;     // 情感 -1..1，重要度 0..1
}

[System.Serializable]
public class MemoryEntry
{
    public int eventId, day;
    public int source = -1;               // -1 亲历；否则是告诉他这件事的 NPC 编号
    public float valence, importance;
    public bool consolidated;             // 是否已并入印象摘要
    public int recalls;                   // 被想起过几次
}

[System.Serializable]
public class ImpressionReply { public string impression; }

public class Memory
{
    public const float HeardWeight = 0.1f;   // 听来的记忆对好感的权重
    public List<GameEvent> events = new List<GameEvent>();
    public int nextId = 1;
    public int gossipCount, consolidations, lastInjected, lastAvailable, lastPromptChars;
    readonly Dictionary<int, GameEvent> byId = new Dictionary<int, GameEvent>();

    public void Clear()
    {
        events = new List<GameEvent>();
        byId.Clear();
        nextId = 1; gossipCount = 0; consolidations = 0; lastInjected = 0; lastAvailable = 0; lastPromptChars = 0;
    }

    public void Load(List<GameEvent> list, int next)
    {
        events = list ?? new List<GameEvent>();
        byId.Clear();
        for (int i = 0; i < events.Count; i++) byId[events[i].id] = events[i];
        nextId = Mathf.Max(next, events.Count + 1);
    }

    public GameEvent Get(int id)
    {
        GameEvent e;
        return byId.TryGetValue(id, out e) ? e : null;
    }

    /// <summary>记录一件和玩家有关的事。当事人一定记得；radius 范围内醒着的其他 NPC 算目击者。</summary>
    public GameEvent Add(string kind, string text, int target, Vector2 pos, float valence, float importance, float radius)
    {
        Game g = Game.I;
        var e = new GameEvent
        {
            id = nextId++, day = g.day, minute = (int)g.minute, target = target, kind = kind, text = text,
            valence = Mathf.Clamp(valence, -1f, 1f), importance = Mathf.Clamp01(importance),
        };
        events.Add(e);
        byId[e.id] = e;
        for (int i = 0; i < g.npcs.Count; i++)
        {
            Npc n = g.npcs[i];
            if (n.id == target) Give(n, e, -1, e.valence, e.importance);
            else if (radius > 0f && !n.Asleep && Vector2.Distance(n.fpos, pos) <= radius)
                Give(n, e, -1, e.valence * 0.6f, e.importance * 0.6f);   // 旁观者感受没有当事人强
        }
        return e;
    }

    void Give(Npc n, GameEvent e, int source, float valence, float importance)
    {
        if (n.known.Contains(e.id)) return;
        n.known.Add(e.id);
        n.entries.Add(new MemoryEntry { eventId = e.id, day = Game.I.day, source = source, valence = valence, importance = importance });
        RecomputeAttitude(n);
    }

    /// <summary>好感 = 各条记忆的 情感 × 重要度 之和。听别人说的只算一成：主要看自己亲身经历和亲眼看到的。</summary>
    public void RecomputeAttitude(Npc n)
    {
        float s = 0f;
        for (int i = 0; i < n.entries.Count; i++)
        {
            MemoryEntry m = n.entries[i];
            s += m.valence * m.importance * 25f * (m.source < 0 ? 1f : HeardWeight);
        }
        n.attitude = Mathf.Clamp(s, -100f, 100f);
    }

    /// <summary>两个 NPC 闲聊：各自把对方还不知道的、最重要的一件事讲给对方。</summary>
    public void Gossip(Npc a, Npc b)
    {
        bool t1 = Tell(a, b), t2 = Tell(b, a);
        if (t1 || t2)
        {
            gossipCount++;
            a.Say("聊起了你的事…", 4f);
            b.Say("是吗？", 4f);
        }
        else { a.Say("…", 2f); b.Say("…", 2f); }
    }

    bool Tell(Npc from, Npc to)
    {
        MemoryEntry best = null;
        for (int i = 0; i < from.entries.Count; i++)
        {
            MemoryEntry m = from.entries[i];
            if (m.importance < 0.3f || to.known.Contains(m.eventId)) continue;
            if (best == null || m.importance > best.importance) best = m;
        }
        if (best == null) return false;
        GameEvent e = Get(best.eventId);
        if (e == null) return false;
        Give(to, e, from.id, best.valence * 0.8f, best.importance * 0.8f);   // 转述一次，强度减两成
        return true;
    }

    /// <summary>为一次对话挑出最相关的 k 条记忆：重要度、新近程度、和玩家这句话的字面重合度、是否亲历。</summary>
    public List<MemoryEntry> Retrieve(Npc n, string query, int k)
    {
        var grams = new HashSet<string>();
        if (query != null)
            for (int i = 0; i + 1 < query.Length; i++) grams.Add(query.Substring(i, 2));

        var scored = new List<KeyValuePair<float, MemoryEntry>>();
        int today = Game.I.day;
        for (int i = 0; i < n.entries.Count; i++)
        {
            MemoryEntry m = n.entries[i];
            GameEvent e = Get(m.eventId);
            if (e == null) continue;
            float overlap = 0f;
            if (grams.Count > 0)
            {
                int hit = 0;
                for (int j = 0; j + 1 < e.text.Length; j++) if (grams.Contains(e.text.Substring(j, 2))) hit++;
                overlap = Mathf.Clamp01(hit / (float)grams.Count);
            }
            float recency = 1f / (1f + (today - m.day));
            float score = m.importance * 0.5f + recency * 0.3f + overlap * 0.4f + (m.source < 0 ? 0.1f : 0f);
            scored.Add(new KeyValuePair<float, MemoryEntry>(score, m));
        }
        scored.Sort((x, y) => y.Key.CompareTo(x.Key));
        var res = new List<MemoryEntry>();
        for (int i = 0; i < scored.Count && i < k; i++) { scored[i].Value.recalls++; res.Add(scored[i].Value); }
        lastInjected = res.Count;
        lastAvailable = n.entries.Count;
        return res;
    }

    public string Describe(Npc n, MemoryEntry m)
    {
        GameEvent e = Get(m.eventId);
        if (e == null) return "";
        string src = m.source < 0 ? (e.target == n.id ? "亲身经历" : "亲眼看到") : "听" + Game.I.npcs[m.source].name + "说";
        return "（第" + (e.day + 1) + "天，" + src + "）" + e.text;
    }

    /// <summary>夜里整理：有 3 条以上新记忆的 NPC，把新记忆并进印象摘要。原始记忆不删。</summary>
    public void Consolidate()
    {
        Game g = Game.I;
        for (int i = 0; i < g.npcs.Count; i++)
        {
            Npc n = g.npcs[i];
            if (n.consolidating) continue;
            var fresh = new List<MemoryEntry>();
            for (int j = 0; j < n.entries.Count; j++) if (!n.entries[j].consolidated) fresh.Add(n.entries[j]);
            if (fresh.Count < 3) continue;

            bool wantHook = g.hooks.Wants(n);   // 今晚要不要顺带想一条新线索
            if (!g.llm.online)
            {
                n.impression = CodeSummary(n);
                for (int j = 0; j < fresh.Count; j++) fresh[j].consolidated = true;
                consolidations++;
                if (wantHook) g.hooks.Fallback(n);
                continue;
            }

            var sb = new System.Text.StringBuilder();
            sb.Append("你是").Append(n.name).Append("，").Append(n.persona).Append("。\n");
            sb.Append("你原来对玩家的印象：").Append(string.IsNullOrEmpty(n.impression) ? "（还没有）" : n.impression).Append("\n");
            sb.Append("最近新发生的事：\n");
            for (int j = 0; j < fresh.Count; j++) sb.Append("- ").Append(Describe(n, fresh[j])).Append("\n");
            if (wantHook)
            {
                sb.Append("你能送的东西：");
                for (int j = 0; j < n.gives.Length; j++) sb.Append(j > 0 ? "、" : "").Append(Data.Items[n.gives[j]].name);
                sb.Append("\n");
            }
            sb.Append(wantHook ? "请写出你现在对玩家的印象，再想一件可以顺口告诉玩家的小事。" : "请写出你现在对玩家的印象。");

            n.consolidating = true;
            Npc npc = n;
            List<MemoryEntry> batch = fresh;
            int ep = g.epoch;
            // 优先级 1：后台任务，排在玩家对话（优先级 0）后面
            g.llm.Ask("consolidate", 1, wantHook ? Talk.ReflectSystem : Talk.ConsolidateSystem, sb.ToString(),
                wantHook ? Talk.ReflectSchema(n) : Talk.ConsolidateSchema, wantHook ? 0.5f : 0.2f, res =>
            {
                if (Game.I == null || Game.I.epoch != ep) return;   // 这期间读过档或新开了游戏，这个结果作废
                npc.consolidating = false;
                ReflectReply r = null;
                if (res.ok)
                {
                    try { r = JsonUtility.FromJson<ReflectReply>(res.content); }
                    catch (System.Exception) { r = null; }
                }
                npc.impression = r == null || string.IsNullOrEmpty(r.impression) ? CodeSummary(npc) : r.impression;
                for (int j = 0; j < batch.Count; j++) batch[j].consolidated = true;
                consolidations++;
                // 大模型提交的线索要过代码校验才算数；大模型没回上来就用固定说法兜底
                if (wantHook) { if (r != null) Game.I.hooks.Propose(npc, r); else Game.I.hooks.Fallback(npc); }
            }, 300);
        }
    }

    /// <summary>不用 LLM 的兜底摘要：好感档位加上最重要的一件事。</summary>
    public string CodeSummary(Npc n)
    {
        string tier = n.attitude >= 40 ? "很喜欢这个人" : n.attitude >= 10 ? "印象不错" : n.attitude > -10 ? "不太熟" : n.attitude > -40 ? "有点反感" : "很讨厌这个人";
        MemoryEntry top = null;
        for (int i = 0; i < n.entries.Count; i++)
            if (top == null || n.entries[i].importance > top.importance) top = n.entries[i];
        GameEvent e = top == null ? null : Get(top.eventId);
        return tier + (e == null ? "" : "。印象最深的是：" + e.text);
    }

    public int TotalEntries()
    {
        int n = 0;
        for (int i = 0; i < Game.I.npcs.Count; i++) n += Game.I.npcs[i].entries.Count;
        return n;
    }

    /// <summary>事件正文的字数：共享存一份 vs 每个 NPC 各存一份副本。</summary>
    public void TextSizes(out int shared, out int copied)
    {
        shared = 0; copied = 0;
        for (int i = 0; i < events.Count; i++) shared += events[i].text.Length;
        for (int i = 0; i < Game.I.npcs.Count; i++)
        {
            List<MemoryEntry> es = Game.I.npcs[i].entries;
            for (int j = 0; j < es.Count; j++) { GameEvent e = Get(es[j].eventId); if (e != null) copied += e.text.Length; }
        }
    }
}
