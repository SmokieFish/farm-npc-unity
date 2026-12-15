// 村民。日常行为用效用打分（纯代码，零 LLM 调用）：睡觉、上班、逛摊位、找人聊天、闲逛。
// LLM 只在玩家和他对话时才用。买不买玩家的菜也由代码决定，依据是好感、价格和口味。
using System.Collections.Generic;
using UnityEngine;

public class Npc
{
    public int id;
    public string name, persona;
    public int[] loves, likes, dislikes;   // 最爱、喜欢、讨厌的东西（货物编号）。送礼和逛摊位时用
    public int[] gives;        // 能送给玩家的材料（道具编号）。线索兑现时只能从这里面选
    public Vector2Int home;

    public Vector2Int tile, target;
    public Vector2 fpos;
    public string goal = "sleep", mood = "平静", impression = "", bubble = "";
    public float waitUntil, stay, want, social, attitude, bubbleUntil, stallCooldown;
    public bool talking, greetedToday, discountToday, soldToday, giftedToday, consolidating;
    public int giftsToday, talkGainToday;

    // 记忆：只存对共享事件的引用和自己的感受，事件正文在 Memory.events 里只有一份
    public List<MemoryEntry> entries = new List<MemoryEntry>();
    public HashSet<int> known = new HashSet<int>();

    bool arrived;
    SpriteRenderer sr;

    // 每个人的口味。最爱的送了好感涨得多，讨厌的送了反而掉好感
    public static List<Npc> CreateAll(Transform parent)
    {
        var list = new List<Npc>();
        list.Add(Make(0, "老周", "杂货店老板，五十多岁，话少，精明但讲信用，谁对他实在他就对谁实在",
            new[] { "金矿", "蜂蜜面包", "金鲤" }, new[] { "土豆", "玉米", "烤土豆", "玉米饼", "银矿", "鳜鱼" }, new[] { "鲜花", "花束" },
            new[] { 3, 2 }, new Color(0.62f, 0.45f, 0.28f), new Color(0.55f, 0.55f, 0.58f), 0, parent));
        list.Add(Make(1, "小梅", "二十出头，爱聊天，消息灵通，喜欢花和新鲜事，藏不住话",
            new[] { "花束", "鲜花", "草莓牛奶" }, new[] { "萝卜", "番茄", "草莓", "番茄炒蛋", "金鲤" }, new[] { "铜矿", "铁矿", "木材", "鲫鱼" },
            new[] { 0, 1 }, new Color(0.95f, 0.50f, 0.70f), new Color(0.40f, 0.24f, 0.16f), 1, parent));
        list.Add(Make(2, "大壮", "力气大、饭量大的工人，性子直，最讨厌被人当冤大头",
            new[] { "烤土豆", "玉米饼", "鳜鱼" }, new[] { "土豆", "玉米", "甜瓜", "番茄炒蛋", "鲤鱼", "硬木" }, new[] { "花束", "草莓牛奶" },
            new[] { 4, 2 }, new Color(0.85f, 0.30f, 0.25f), new Color(0.15f, 0.13f, 0.15f), 0, parent));
        list.Add(Make(3, "阿木", "勤快的农夫，自己也种地，懂行，有点好胜，但佩服真正会种地的人",
            new[] { "烤茄子", "红木", "乌木" }, new[] { "茄子", "草莓", "鲫鱼", "木材", "硬木" }, new[] { "腌萝卜", "金矿" },
            new[] { 2, 5 }, new Color(0.35f, 0.62f, 0.32f), new Color(0.45f, 0.30f, 0.18f), 2, parent));
        list.Add(Make(4, "婆婆", "村里的老人，慢性子，记性特别好，关心晚辈，看重礼数",
            new[] { "蜜渍甜瓜", "金鲤", "蜂蜜面包" }, new[] { "甜瓜", "冬麦", "草莓", "腌萝卜", "鲤鱼", "鲜花" }, new[] { "鲫鱼", "铁矿" },
            new[] { 1, 3 }, new Color(0.66f, 0.52f, 0.85f), new Color(0.86f, 0.86f, 0.90f), 3, parent));
        return list;
    }

    static int[] Ids(string[] names)
    {
        var r = new List<int>();
        for (int i = 0; i < names.Length; i++)
        {
            int g = Data.Find(names[i]);
            if (g < 0) Debug.LogError("口味表里有不存在的东西：" + names[i]); else r.Add(g);
        }
        return r.ToArray();
    }

    static Npc Make(int id, string name, string persona, string[] loves, string[] likes, string[] dislikes, int[] gives, Color shirt, Color hair, int style, Transform parent)
    {
        var n = new Npc { id = id, name = name, persona = persona, loves = Ids(loves), likes = Ids(likes), dislikes = Ids(dislikes), gives = gives, home = World.NpcHomes[id] };
        n.sr = Art.Make(name, Art.Character(hair, shirt, new Color(0.30f, 0.30f, 0.42f), style), Color.white, Vector3.zero, 1f, 9, parent);
        n.Reset();
        return n;
    }

    public bool Asleep { get { return goal == "sleep" && tile == home && arrived; } }

    /// <summary>对这样东西的喜好：2 最爱，1 喜欢，0 一般，-1 讨厌。</summary>
    public int Pref(int gid)
    {
        if (System.Array.IndexOf(loves, gid) >= 0) return 2;
        if (System.Array.IndexOf(likes, gid) >= 0) return 1;
        if (System.Array.IndexOf(dislikes, gid) >= 0) return -1;
        return 0;
    }

    public bool Likes(int gid) { return Pref(gid) > 0; }

    static string Names(int[] ids)
    {
        var s = new string[ids.Length];
        for (int i = 0; i < ids.Length; i++) s[i] = Data.GoodName(ids[i]);
        return string.Join("、", s);
    }

    /// <summary>给大模型看的口味说明，玩家问起来村民能答上来。</summary>
    public string Taste() { return "最爱：" + Names(loves) + "；喜欢：" + Names(likes) + "；讨厌：" + Names(dislikes); }

    public void Say(string text, float seconds) { bubble = text; bubbleUntil = Time.time + seconds; }

    public void Reset()
    {
        entries.Clear(); known.Clear();
        attitude = 0; impression = ""; mood = "平静"; consolidating = false; stallCooldown = 0;
        want = Random.Range(20f, 60f); social = Random.Range(10f, 60f);
        NewDay();
    }

    public void NewDay()
    {
        tile = home; target = home; fpos = home;
        goal = "sleep"; arrived = true; waitUntil = 0; talking = false;
        greetedToday = false; discountToday = false; soldToday = false; giftedToday = false;
        giftsToday = 0; talkGainToday = 0;
    }

    public void LoadFrom(NpcSave s)
    {
        NewDay();
        consolidating = false; stallCooldown = 0; mood = "平静"; bubble = "";
        greetedToday = s.greetedToday; discountToday = s.discountToday; soldToday = s.soldToday; giftedToday = s.giftedToday;
        giftsToday = s.giftsToday; talkGainToday = s.talkGainToday;
        entries = s.entries ?? new List<MemoryEntry>();
        known.Clear();
        for (int i = 0; i < entries.Count; i++) known.Add(entries[i].eventId);
        impression = s.impression ?? "";
        want = s.want; social = s.social;
        if (Game.I.world.Walkable(s.x, s.y)) { tile = new Vector2Int(s.x, s.y); target = tile; fpos = tile; arrived = true; goal = "idle"; }
        Game.I.memory.RecomputeAttitude(this);
    }

    public void Update(float dt)
    {
        Game g = Game.I;
        if (talking) return;
        float gm = dt * Cfg.MinutesPerSecond;
        want = Mathf.Min(100f, want + gm * 0.14f);
        social = Mathf.Min(100f, social + gm * 0.11f);

        Vector2 c = tile;
        if ((fpos - c).sqrMagnitude > 0.0001f) { fpos = Vector2.MoveTowards(fpos, c, 3f * dt); return; }
        if (tile != target)
        {
            Vector2Int n = g.world.Step(tile, target);
            if (n == tile) target = tile; else tile = n;
            return;
        }
        if (!arrived) { arrived = true; waitUntil = g.AbsMin + stay; OnArrive(); }
        if (g.AbsMin < waitUntil) return;
        Decide();
    }

    void Go(string newGoal, Vector2Int to, float stayMinutes)
    {
        goal = newGoal; target = to; stay = stayMinutes; arrived = false;
    }

    /// <summary>效用打分选下一个目标。</summary>
    void Decide()
    {
        Game g = Game.I;
        int h = g.Hour;
        if (h >= 21 || h < 7) { Go("sleep", home, 60); return; }
        if (id == 0 && h >= 8 && h < 18) { Go("work", World.ShopSpot, 30); return; }

        float sStall = 0f;
        if (h >= 8 && h < 20 && g.StallCount() > 0 && g.AbsMin >= stallCooldown)
            sStall = want / 100f * Mathf.Clamp(0.6f + attitude / 250f, 0.1f, 1f) + Random.value * 0.1f;
        float sChat = social / 100f * 0.7f + Random.value * 0.1f;
        float sWander = 0.25f + Random.value * 0.1f;
        float sHome = 0.1f + Random.value * 0.1f;

        if (sStall >= sChat && sStall >= sWander && sStall >= sHome) { Go("stall", World.StallFront, 20); return; }
        if (sChat >= sWander && sChat >= sHome)
        {
            var awake = new List<Npc>();
            for (int i = 0; i < g.npcs.Count; i++) if (g.npcs[i] != this && !g.npcs[i].Asleep) awake.Add(g.npcs[i]);
            if (awake.Count > 0) { Go("chat", awake[Random.Range(0, awake.Count)].tile, 20); return; }
        }
        if (sWander >= sHome) { Go("wander", g.world.RandomNear(World.Square, 5), Random.Range(15f, 45f)); return; }
        Go("home", home, 40);
    }

    void OnArrive()
    {
        if (goal == "stall") TryBuy();
    }

    /// <summary>走到摊位前，决定买不买。这次经历会记下来，影响以后对玩家的态度。</summary>
    public void TryBuy()
    {
        Game g = Game.I;
        int pick = -1;
        int best = -2;
        for (int i = 0; i < Data.Goods; i++)
        {
            if (g.OnStall(i) <= 0) continue;
            int p = Pref(i);
            if (p > best) { best = p; pick = i; }   // 挑最喜欢的那样；讨厌的东西只有摊位上只剩它时才会看
        }
        if (pick < 0) { Say("摊位空了…", 3f); stallCooldown = g.AbsMin + 120f; return; }

        string good = Data.GoodName(pick), unit = Data.IsCrop(pick) ? "个" : "份";
        int price = Data.GoodPrice(pick);
        float mult = g.stallMult;
        float will = 0.55f + attitude / 200f + new[] { -0.4f, 0f, 0.25f, 0.35f }[Pref(pick) + 1] - (mult - 1f) * 1.2f + Random.Range(-0.1f, 0.1f);
        string priceWord = mult <= 0.85f ? "很便宜" : (mult <= 1.1f ? "价格公道" : "价格偏贵");

        if (will >= 0.5f)
        {
            int qty = (want > 80f && g.OnStall(pick) >= 2) ? 2 : 1;
            int pay = Mathf.RoundToInt(price * mult) * qty;
            g.StallAdd(pick, -qty);
            g.money += pay;
            want = 0f;
            Say("买了" + good + (mult > 1.1f ? "，有点贵" : ""), 4f);
            g.Say(name + "在你的摊位买了 " + qty + " " + unit + good + "，收入 " + pay + " 金币");
            float valence = mult <= 0.85f ? 0.5f : (mult <= 1.1f ? 0.2f : -0.25f);
            g.memory.Add("sale", name + "在玩家的摊位买了" + qty + unit + good + "，" + priceWord, id,
                World.StallFront, valence, mult <= 1.1f && mult > 0.85f ? 0.3f : 0.5f, 4f);
        }
        else
        {
            stallCooldown = g.AbsMin + 180f;
            Say("太贵了！", 4f);
            g.Say(name + "看了看你的摊位，嫌贵没买");
            g.memory.Add("refuse", name + "去玩家的摊位看了看，" + good + "要价太高，没买", id, World.StallFront, -0.45f, 0.5f, 4f);
        }
    }

    public void Sync()
    {
        // 走路时轻轻上下颠，并朝行进方向翻转
        Vector2 c = tile;
        bool moving = (fpos - c).sqrMagnitude > 0.0001f;
        if (moving && Mathf.Abs(c.x - fpos.x) > 0.01f) sr.flipX = c.x < fpos.x;
        float bob = moving ? Mathf.Abs(Mathf.Sin(Time.time * 12f)) * 0.08f : 0f;
        sr.transform.position = World.ToWorld(fpos.x, fpos.y + 0.15f + bob);
        sr.color = Asleep ? new Color(1f, 1f, 1f, 0.4f) : Color.white;
    }
}
