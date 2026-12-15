// 线索：村民心里的一件「过几天会有结果」的小事。村民不会主动说，玩家聊到相关的话题，他才顺口提起；
// 过几天玩家还记得来问，村民就把东西送给他。
//
// 分工和对话一样，大模型只提建议，代码说了算：
// - 线索从哪来：开局每人预设一条；之后每晚整理记忆时，由大模型顺带提交一条（那件事、话题词、关键词、送什么、等几天）。
// - 代码校验：送的东西只能从这个村民的清单里选，而且要和那件事对得上；天数限制在 1 到 3；太泛的词不能用；一个村民同时只有一条。
// - 透露：玩家的话里出现话题词，村民才把这件事说出来。判断不调用大模型。
// - 兑现：之后玩家的话里出现关键词，或者和那件事的字面重合够多，就算提起了。到没到日子、给不给、给几份，全部由代码决定。
// 线索的原文只显示在性能面板和记忆面板里，给开发和演示看。
using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public class Hook
{
    public int id, npc, item, qty, wait;                 // wait：告诉玩家之后要等几天
    public int madeDay, toldDay, readyDay, expireDay;
    public int state;                                    // 见 HookBook 里的四个状态
    public bool preset;
    public string tease;                                 // 村民对玩家说的那句话
    public string[] keys;                                // 关键词：兑现时用
    public string[] topics;                              // 话题词：玩家聊到这些，村民才会说起这件事
}

/// <summary>夜间反思的输出：印象摘要，外加一条可选的新线索。</summary>
[System.Serializable]
public class ReflectReply
{
    public string impression, say, reward;
    public string[] keywords, topics;
    public int days;
}

public class HookBook
{
    public const int Untold = 0, Told = 1, Done = 2, Expired = 3;   // 还没告诉玩家 / 已告诉，等玩家提起 / 已兑现 / 过期

    public List<Hook> list = new List<Hook>();
    public int nextId = 1;
    public int proposed, accepted, rejected;     // 本次运行里大模型提交了几条，校验通过几条，退回几条
    public int droppedTopics;                    // 被筛掉的话题词个数（太泛或者和这件事不沾边）
    public string lastReject = "", lastMatch = "";

    // 开局预设：每个村民一条，送的是他清单里的第一样东西
    static readonly string[] PresetSay =
    {
        "过两天店里要到一批新磨的面粉。",
        "我院子里的花快开了。",
        "我这两天在后山劈柴，劈完能剩下不少。",
        "我家的母鸡这几天该下蛋了。",
        "我屋后的蜂箱再过几天就能割蜜了。",
    };
    static readonly string[][] PresetKeys =
    {
        new[] { "面粉", "到货", "进货", "新货" },
        new[] { "花开", "开花", "的花", "花呢", "院子" },
        new[] { "木柴", "劈柴", "柴火", "后山" },
        new[] { "鸡蛋", "下蛋", "母鸡" },
        new[] { "蜂蜜", "割蜜", "蜂箱" },
    };
    static readonly string[][] PresetTopics =
    {
        new[] { "面粉", "进货", "生意", "做饭", "面条" },
        new[] { "鲜花", "花园", "院子", "开花", "种花", "花草" },
        new[] { "干活", "后山", "木柴", "柴火", "力气", "忙什么" },
        new[] { "养鸡", "母鸡", "鸡蛋", "喂鸡" },
        new[] { "蜂蜜", "蜜蜂", "蜂箱", "养蜂", "甜的" },
    };
    static readonly int[] PresetWait = { 2, 3, 1, 2, 3 };

    // 太泛的词不能当关键词，否则随口一句话就触发了
    static readonly HashSet<string> Stop = new HashSet<string>
    {
        "玩家", "你好", "今天", "明天", "后天", "昨天", "什么", "东西", "记得", "知道", "时候", "这个", "那个", "我们", "你们",
        "几天", "两天", "三天", "一下", "可以", "怎么", "现在", "已经", "还是", "就是", "没有", "不是", "一个", "自己", "事情",
        "几天后", "过几天", "过两天", "到时候", "很快", "快了", "结果", "瞧见", "看见", "送你", "给你", "上次", "最近",
        "聊天", "说话", "天气", "心情", "开心", "喜欢", "好吃", "日子", "生活",
    };
    const string Function = "我你他她它的了吗呢啊吧呀是在有和就都也很这那个不没要会能去来说过到又再还";

    public void Clear()
    {
        list = new List<Hook>();
        nextId = 1; proposed = 0; accepted = 0; rejected = 0; droppedTopics = 0; lastReject = ""; lastMatch = "";
    }

    public void Load(List<Hook> hooks, int next)
    {
        list = hooks ?? new List<Hook>();
        nextId = Mathf.Max(next, 1);
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].keys == null) list[i].keys = new string[0];
            if (list[i].tease == null) list[i].tease = "";
            // 旧存档里没有话题词：预设的用预设表，大模型生成的就用关键词
            if (list[i].topics == null || list[i].topics.Length == 0)
                list[i].topics = list[i].preset && list[i].npc < PresetTopics.Length ? PresetTopics[list[i].npc] : list[i].keys;
            nextId = Mathf.Max(nextId, list[i].id + 1);
        }
    }

    public void AddPresets()
    {
        Game g = Game.I;
        for (int i = 0; i < g.npcs.Count && i < PresetSay.Length; i++)
            list.Add(new Hook
            {
                id = nextId++, npc = i, item = g.npcs[i].gives[0], qty = 1, wait = PresetWait[i], madeDay = g.day,
                state = Untold, preset = true, tease = PresetSay[i], keys = PresetKeys[i], topics = PresetTopics[i],
            });
    }

    /// <summary>这个村民手上还没了结的那条线索（没告诉玩家的，或者告诉了还没兑现的）。</summary>
    public Hook Active(int npc)
    {
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i].npc == npc && (list[i].state == Untold || list[i].state == Told)) return list[i];
        return null;
    }

    public void Counts(out int untold, out int told, out int done, out int expired)
    {
        untold = 0; told = 0; done = 0; expired = 0;
        for (int i = 0; i < list.Count; i++)
        {
            int s = list[i].state;
            if (s == Untold) untold++; else if (s == Told) told++; else if (s == Done) done++; else expired++;
        }
    }

    /// <summary>
    /// 玩家这句话聊到了某条还没说出口的线索的话题，村民就把它说出来。纯代码判断。
    /// 讨厌玩家的人不会说。返回被说出来的线索，没有返回 null。
    /// </summary>
    public Hook Reveal(Npc n, string text)
    {
        Game g = Game.I;
        if (n.attitude <= -10f || string.IsNullOrEmpty(text)) return null;
        for (int i = 0; i < list.Count; i++)
        {
            Hook h = list[i];
            if (h.npc != n.id || h.state != Untold) continue;
            string hit = Hit(h.topics, text) ?? Hit(h.keys, text);
            if (hit == null) continue;
            h.state = Told;
            h.toldDay = g.day;
            h.readyDay = g.day + h.wait;
            h.expireDay = h.readyDay + 5;
            lastMatch = "说起：" + hit;
            g.memory.Add("hook", n.name + "对玩家说过：" + h.tease, n.id, g.player.pos, 0.1f, 0.25f, 0f);
            return h;
        }
        return null;
    }

    static string Hit(string[] words, string text)
    {
        if (words == null) return null;
        for (int k = 0; k < words.Length; k++)
            if (words[k] != null && words[k].Length >= 2 && text.Contains(words[k])) return "「" + words[k] + "」";
        return null;
    }

    /// <summary>
    /// 玩家这句话有没有提起这个村民说过的某条线索。纯代码判断：先看关键词，再看和那句话的字面重合。
    /// 同时命中几条时，优先返回已经可以兑现的。
    /// </summary>
    public Hook Match(Npc n, string text)
    {
        Game g = Game.I;
        Hook best = null;
        int bestRank = 99;
        string how = "";
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Hook h = list[i];
            if (h.npc != n.id || h.state == Untold) continue;
            string hit = HitBy(h, text);
            if (hit == null) continue;
            int rank = h.state == Told ? (g.day >= h.readyDay ? 0 : 1) : 2;
            if (rank < bestRank) { best = h; bestRank = rank; how = hit; }
        }
        if (best != null) lastMatch = how;
        return best;
    }

    static string HitBy(Hook h, string text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        string hit = Hit(h.keys, text) ?? Hit(h.topics, text);
        if (hit != null) return "关键词" + hit;
        HashSet<string> grams = ContentBigrams(h.tease);
        int n = 0;
        foreach (string gm in grams) if (text.Contains(gm)) n++;
        return n >= 2 ? "和原话重合 " + n + " 处" : null;
    }

    /// <summary>一句话里有实际意思的二字片段：去掉标点和「我、的、了」这类虚字。</summary>
    static HashSet<string> ContentBigrams(string s)
    {
        var set = new HashSet<string>();
        if (s == null) return set;
        for (int i = 0; i + 1 < s.Length; i++)
        {
            char a = s[i], b = s[i + 1];
            if (!char.IsLetterOrDigit(a) || !char.IsLetterOrDigit(b)) continue;
            if (Function.IndexOf(a) >= 0 || Function.IndexOf(b) >= 0) continue;
            set.Add(s.Substring(i, 2));
        }
        return set;
    }

    /// <summary>兑现：把东西放进玩家背包，并记下「玩家还记得这件事」。被记住的村民会更喜欢玩家。</summary>
    public void Claim(Hook h, Npc n)
    {
        Game g = Game.I;
        h.state = Done;
        g.items[h.item] += h.qty;
        g.memory.Add("hookdone", "玩家还记得" + n.name + "说过的话（" + h.tease.TrimEnd('。', '！', '.') + "），" + n.name + "送了玩家"
            + h.qty + "份" + Data.Items[h.item].name, n.id, g.player.pos, 0.5f, 0.5f, 3f);
    }

    /// <summary>新的一天：告诉过玩家、但过了期限还没人来问的线索作废。预设的线索没说出口之前不会过期。</summary>
    public void NewDay()
    {
        int day = Game.I.day;
        for (int i = 0; i < list.Count; i++)
        {
            Hook h = list[i];
            if (h.state == Told && day > h.expireDay) h.state = Expired;
            else if (h.state == Untold && !h.preset && day > h.madeDay + 7) h.state = Expired;
        }
    }

    /// <summary>今晚要不要让这个村民想一条新线索：手上没有未了结的，对玩家印象不差，而且上一条不是刚刚才有的。</summary>
    public bool Wants(Npc n)
    {
        if (n.attitude < 5f || Active(n.id) != null) return false;
        int day = Game.I.day;
        for (int i = 0; i < list.Count; i++)
            if (list[i].npc == n.id && list[i].madeDay + 2 > day) return false;
        return true;
    }

    /// <summary>校验大模型提交的线索。合格才收下，返回是否收下。</summary>
    public bool Propose(Npc n, ReflectReply r)
    {
        Game g = Game.I;
        string say = r == null || r.say == null ? "" : r.say.Trim();
        if (say.Length == 0) return false;   // 大模型没提，不算退回
        proposed++;
        if (say.Length > 40) return Reject(n, "说的话太长（" + say.Length + " 字）");
        if (Active(n.id) != null) return Reject(n, "手上已经有一条");

        // 关键词：2 到 6 个字，不能是太泛的词，而且得是那句话里出现过的词（玩家只听过那句话）
        var keys = new List<string>();
        if (r.keywords != null)
            for (int i = 0; i < r.keywords.Length && keys.Count < 4; i++)
            {
                string k = r.keywords[i] == null ? "" : r.keywords[i].Trim();
                if (k.Length < 2 || k.Length > 6 || Stop.Contains(k) || keys.Contains(k) || !say.Contains(k)) continue;
                keys.Add(k);
            }
        // 送什么：只能是这个村民清单里的东西，而且要和说的事对得上（说「花快开了」就不能送蜂蜜）。
        // 大模型选的对不上时，换成清单里对得上的那样；都对不上就退回。
        int item = -1;
        for (int i = 0; i < n.gives.Length; i++)
            if (Data.Items[n.gives[i]].name == r.reward && Related(say, n.gives[i])) item = n.gives[i];
        for (int i = 0; i < n.gives.Length && item < 0; i++)
            if (Related(say, n.gives[i])) item = n.gives[i];
        if (item < 0) return Reject(n, "说的事和能送的东西对不上：" + say);

        // 那样东西自己的说法（鲜花：花开、开花……）也算关键词：玩家提起「花开了吗」时能对上
        ItemDef d = Data.Items[item];
        if (d.keys != null)
            for (int i = 0; i < d.keys.Length; i++) if (!keys.Contains(d.keys[i])) keys.Add(d.keys[i]);

        // 话题词：玩家可能先聊到的词，可以不在那句话里，但不能太泛，而且要和这件事沾边：
        // 至少有一个实词字出现在那句话或那样东西的名字里。大模型给花的事配「萝卜」「聊天」这种词会被筛掉
        string anchor = say + d.name;
        var topics = new List<string>();
        if (r.topics != null)
            for (int i = 0; i < r.topics.Length && topics.Count < 4; i++)
            {
                string k = r.topics[i] == null ? "" : r.topics[i].Trim();
                if (k.Length < 2 || k.Length > 4 || Stop.Contains(k) || topics.Contains(k) || !SharesWord(k, anchor)) { if (k.Length > 0) droppedTopics++; continue; }
                topics.Add(k);
            }
        for (int i = 0; i < keys.Count && topics.Count < 6; i++) if (!topics.Contains(keys[i])) topics.Add(keys[i]);

        list.Add(new Hook
        {
            id = nextId++, npc = n.id, item = item, qty = n.attitude >= 30f ? 2 : 1, wait = Mathf.Clamp(r.days, 1, 3),
            madeDay = g.day, state = Untold, tease = say, keys = keys.ToArray(), topics = topics.ToArray(),
        });
        accepted++;
        return true;
    }

    // 判断「沾边」时不算的字：虚字，以及天、人、事这类到处都有的字
    const string Generic = "天日年月人事儿点些样么什";

    static bool SharesWord(string word, string anchor)
    {
        for (int i = 0; i < word.Length; i++)
        {
            char c = word[i];
            if (!char.IsLetterOrDigit(c) || Function.IndexOf(c) >= 0 || Generic.IndexOf(c) >= 0) continue;
            if (anchor.IndexOf(c) >= 0) return true;
        }
        return false;
    }

    /// <summary>退回大模型提交的线索，改用固定说法，免得这个村民一直没有新线索。</summary>
    bool Reject(Npc n, string why)
    {
        rejected++;
        lastReject = n.name + "：" + why;
        if (Active(n.id) == null) Fallback(n);
        return false;
    }

    /// <summary>这句话和这样东西有没有字面上的关系：出现了它的关键词，或者名字里的某个字。</summary>
    static bool Related(string say, int item)
    {
        ItemDef d = Data.Items[item];
        if (d.keys != null)
            for (int i = 0; i < d.keys.Length; i++) if (say.Contains(d.keys[i])) return true;
        for (int i = 0; i < d.name.Length; i++) if (say.IndexOf(d.name[i]) >= 0) return true;
        return false;
    }

    /// <summary>大模型离线时的兜底：从这个村民能送的东西里随便挑一样，用固定的说法。</summary>
    public void Fallback(Npc n)
    {
        int item = n.gives[Random.Range(0, n.gives.Length)];
        ItemDef d = Data.Items[item];
        if (d.tease == null) return;
        list.Add(new Hook
        {
            id = nextId++, npc = n.id, item = item, qty = n.attitude >= 30f ? 2 : 1, wait = 2,
            madeDay = Game.I.day, state = Untold, tease = d.tease, keys = d.keys, topics = d.keys,
        });
    }

    public string Describe(Hook h)
    {
        return "「" + h.tease + "」→ " + Data.Items[h.item].name + "×" + h.qty + "，" + State(h) + "，话题：" + string.Join("/", h.topics) + "，关键词：" + string.Join("/", h.keys);
    }

    public static string State(Hook h)
    {
        return h.state == Untold ? "还没透露" : h.state == Told ? "第" + (h.readyDay + 1) + "天起可领" : h.state == Done ? "已兑现" : "已过期";
    }
}
