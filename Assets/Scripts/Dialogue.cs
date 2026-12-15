// 对话用的提示词、输出格式和不需要 LLM 的固定台词。
// 分工沿用 npc-lab 的结论：LLM 负责「理解和表达」，把玩家的话翻译成结构化结果；
// 好感怎么变、送不送东西、打不打折，由代码校验后执行。
using System.Collections.Generic;
using System.Text;
using UnityEngine;

[System.Serializable]
public class NpcReply
{
    public string reply, mood, remember, action;
    public int attitude_change, importance;
}

public static class Talk
{
    public const string SystemPrompt =
        "你在扮演种田游戏里的一个村民，正在和玩家面对面说话。只输出 JSON。\n" +
        "规则：\n" +
        "- reply：你对玩家说的话，口语化，不超过 50 个字，要符合你的性格和你对玩家的印象。\n" +
        "- 谈到玩家做过什么时，只能依据「你记得的事」。上面没有的事就说不记得或不知道，不要编造。\n" +
        "- 听别人说的事，要说明是听谁说的。\n" +
        "- attitude_change：这次对话让你对玩家的好感变了多少，-10 到 10 的整数。普通闲聊、提问、打听消息是 0 到 2；只有玩家骂人、威胁、欺骗你时才是负数。\n" +
        "- remember：如果玩家这次说了值得你以后记住的事（承诺、请求、冒犯、重要消息），用一句话写下来，以「玩家」开头，提到你自己时写你的名字，不要写「我」；没有就填空字符串。\n" +
        "- importance：这件事有多重要，0 到 10 的整数。\n" +
        "- action：gift 表示你想送玩家一点种子（只有你很喜欢玩家时才选）；discount 表示你愿意今天给玩家优惠（只有杂货店老板能选）；refuse 表示你不想再聊了；其他情况填 none。\n" +
        "- 如果下面有以【约定】开头的一行，那是已经确定的事，reply 必须照着说，不要改里面的东西和天数，也不要另外许诺别的东西。\n" +
        "- 如果下面有以【想起】开头的一行，在 reply 里顺口带出那件事，用你自己的话说，自然一点，像聊天时随口一提。\n" +
        "- 没有【约定】时，不要说你要送玩家东西，也不要说你已经送了。";

    public const string Schema =
        "{\"type\":\"object\",\"required\":[\"reply\",\"mood\",\"attitude_change\",\"remember\",\"importance\",\"action\"],\"properties\":{" +
        "\"reply\":{\"type\":\"string\"}," +
        "\"mood\":{\"enum\":[\"开心\",\"平静\",\"生气\",\"难过\",\"惊讶\"]}," +
        "\"attitude_change\":{\"type\":\"integer\",\"minimum\":-10,\"maximum\":10}," +
        "\"remember\":{\"type\":\"string\"}," +
        "\"importance\":{\"type\":\"integer\",\"minimum\":0,\"maximum\":10}," +
        "\"action\":{\"enum\":[\"none\",\"gift\",\"discount\",\"refuse\"]}}}";

    public const string ConsolidateSystem =
        "你在帮游戏里的一个村民整理记忆。只输出 JSON。\n" +
        "把原来的印象和新发生的事合并成一段不超过 60 个字的印象，用第一人称，保留最重要的事实和感受。不要编造没有发生的事。\n" +
        "标着「亲眼看到」或「听某人说」的事发生在别人身上，不是发生在你身上，写的时候要说清楚是谁的事。";

    public const string ConsolidateSchema =
        "{\"type\":\"object\",\"required\":[\"impression\"],\"properties\":{\"impression\":{\"type\":\"string\"}}}";

    // 夜间反思：在整理印象的同一次调用里，顺带让村民想一条新线索。不多花一次调用。
    public const string ReflectSystem = ConsolidateSystem + "\n" +
        "另外，从「你能送的东西」里选一样，围绕它想一件你可以顺口告诉玩家、过几天才有结果的小事。到时候玩家要是还记得来问，你就把这样东西送给他。\n" +
        "- reward：选中的那样东西，只能从「你能送的东西」里选。\n" +
        "- say：你会对玩家说的那句话，口语化，不超过 25 个字，说的必须是 reward 这样东西快要有了（比如 reward 是鲜花，就说花快开了；是鸡蛋，就说母鸡快下蛋了）。不要提送东西，也不要叫玩家来问。\n" +
        "- keywords：2 到 4 个词，每个 2 到 4 个字，必须是 say 里原样出现的词，是玩家以后提起这件事时最可能说到的词。\n" +
        "- topics：2 到 4 个词，每个 2 到 4 个字，是玩家和你闲聊时可能说到、会让你想起这件事的话题（比如花的事：花园、院子、种花），可以不在 say 里。\n" +
        "- days：几天后有结果，1 到 3 的整数。\n" +
        "如果你不喜欢玩家，或者想不出合适的事，say 填空字符串。";

    /// <summary>反思的输出格式。reward 的可选值限定为这个村民能送的东西。</summary>
    public static string ReflectSchema(Npc n)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < n.gives.Length; i++) sb.Append(i > 0 ? "," : "").Append(Llm.Q(Data.Items[n.gives[i]].name));
        return "{\"type\":\"object\",\"required\":[\"impression\",\"reward\",\"say\",\"keywords\",\"topics\",\"days\"],\"properties\":{" +
            "\"impression\":{\"type\":\"string\"}," +
            "\"reward\":{\"enum\":[" + sb + "]}," +
            "\"say\":{\"type\":\"string\"}," +
            "\"keywords\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"maxItems\":4}," +
            "\"topics\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"maxItems\":4}," +
            "\"days\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":3}}}";
    }

    /// <summary>玩家提起了一条线索时，加进提示词的那一行。给不给东西已经由代码定了，这里只是告诉大模型该怎么说。</summary>
    public static string HookNote(Hook h, bool claimed)
    {
        string item = Data.Items[h.item].name;
        string head = "【约定】你以前对玩家说过「" + h.tease + "」，玩家现在提起了这件事。";
        if (claimed) return head + "东西已经好了，你当场送给玩家 " + h.qty + " 份" + item + "。回复里要说到这件事和送的" + item + "。";
        if (h.state == HookBook.Told) return head + "现在还没好，还要等 " + Mathf.Max(1, h.readyDay - Game.I.day) + " 天，你让玩家到时候再来。现在不送任何东西。";
        if (h.state == HookBook.Done) return head + "那次的" + item + "你已经送给过玩家了，现在没有多的。";
        return head + "可是玩家太久没来问，东西已经没有了。";
    }

    /// <summary>玩家聊到的话题让村民想起一条还没说过的线索。</summary>
    public static string RevealNote(Hook h)
    {
        return "【想起】玩家聊到的话让你想起最近的一件事：「" + h.tease + "」。在回复里顺口提一句，不要提送东西，也不要叫玩家以后来问。";
    }

    // 玩家跟老周说想砍树、挖矿或钓鱼时，老周的店里上架斧头。三件事都要从砍树开始，所以都先卖斧头
    public static readonly string[][] ToolGoals =
    {
        new[] { "砍树", "伐木", "木头", "木材", "斧头", "斧子" },
        new[] { "挖矿", "采矿", "矿石", "矿场", "镐" },
        new[] { "钓鱼", "鱼竿", "渔场", "打鱼", "捕鱼" },
    };

    /// <summary>玩家这句话里有没有说想做哪件事。返回 0 砍树，1 挖矿，2 钓鱼，-1 没有。</summary>
    public static int ToolGoal(string text)
    {
        for (int i = 0; i < ToolGoals.Length; i++)
            for (int k = 0; k < ToolGoals[i].Length; k++)
                if (text.Contains(ToolGoals[i][k])) return i;
        return -1;
    }

    public static string ToolNote(int goal)
    {
        string head = "【约定】玩家说想" + new[] { "砍树", "挖矿", "钓鱼" }[goal] + "。你告诉他：店里刚进了斧头，可以卖给他。";
        if (goal == 0) return head + "有了斧头，去村子北边的树场就能砍树，树场要先花 100 金币开放。";
        if (goal == 1) return head + "挖矿得用镐，镐要拿木材做，所以得先买斧头去北边的树场砍树。";
        return head + "鱼竿要木材和鱼钩，鱼钩要铜矿，所以得先买斧头砍树，再做镐挖矿，一步一步来。";
    }

    public static string BuildUser(Npc n, List<MemoryEntry> mems, List<string> history, string text, string hookNote = null)
    {
        Game g = Game.I;
        var sb = new StringBuilder();
        sb.Append("你是").Append(n.name).Append("，").Append(n.persona).Append("。\n");
        sb.Append("现在：第").Append(g.day + 1).Append("天，").Append(Cfg.SeasonNames[g.Season]).Append("季，").Append(g.Clock).Append("\n");
        sb.Append("你的口味：").Append(n.Taste()).Append("\n");
        sb.Append("你对玩家的好感：").Append(((int)n.attitude).ToString()).Append("（-100 到 100）\n");
        sb.Append("你对玩家的整体印象：").Append(string.IsNullOrEmpty(n.impression) ? "还不熟" : n.impression).Append("\n");
        sb.Append("你记得的事：\n");
        if (mems.Count == 0) sb.Append("（没有）\n");
        for (int i = 0; i < mems.Count; i++) sb.Append("- ").Append(g.memory.Describe(n, mems[i])).Append("\n");
        if (history.Count > 0)
        {
            sb.Append("刚才的对话：\n");
            int from = history.Count > 6 ? history.Count - 6 : 0;
            for (int i = from; i < history.Count; i++) sb.Append(history[i]).Append("\n");
        }
        if (!string.IsNullOrEmpty(hookNote)) sb.Append(hookNote).Append("\n");
        sb.Append("玩家说：").Append(text);
        g.memory.lastPromptChars = sb.Length;
        return sb.ToString();
    }

    public static string Greeting(Npc n)
    {
        if (n.attitude >= 40) return "哎，你来啦！正想着你呢。";
        if (n.attitude >= 10) return "来啦，今天怎么样？";
        if (n.attitude > -10) return "你好，有事吗？";
        if (n.attitude > -40) return "……有什么事，说吧。";
        return "哼，你还好意思来找我。";
    }

    public static string GiftReply(Npc n, string good, int pref)
    {
        switch (pref)
        {
            case 2: return "是" + good + "！我最爱这个了，太谢谢你了。";
            case 1: return good + "啊，我挺喜欢的，谢谢你。";
            case -1: return "呃……" + good + "我实在用不上，心意我领了。";
            default: return "给我的？谢谢，有心了。";
        }
    }

    /// <summary>LLM 不可用时，村民想起线索的固定说法。</summary>
    public static string RevealFallback(Hook h) { return "说起这个，" + h.tease; }

    /// <summary>LLM 不可用时，线索被提起的固定回答。</summary>
    public static string HookFallback(Hook h, bool claimed)
    {
        string item = Data.Items[h.item].name;
        if (claimed) return "你还记得这事啊！正好好了，这" + item + "你拿着。";
        if (h.state == HookBook.Told) return "还没好呢，再等 " + Mathf.Max(1, h.readyDay - Game.I.day) + " 天，到时候你再来。";
        if (h.state == HookBook.Done) return "那次的" + item + "不是已经给你了嘛。";
        return "你来晚了，那些" + item + "早就没了。";
    }

    /// <summary>LLM 不可用时的兜底回答：直接把检索到的记忆念出来。</summary>
    public static string Fallback(Npc n, List<MemoryEntry> mems)
    {
        if (mems.Count == 0) return "（离线模式）咱们好像还不太熟，我想不起什么。";
        var sb = new StringBuilder("（离线模式）我记得这些：");
        for (int i = 0; i < mems.Count; i++) sb.Append(Game.I.memory.Describe(n, mems[i])).Append(i + 1 < mems.Count ? "；" : "。");
        return sb.ToString();
    }
}
