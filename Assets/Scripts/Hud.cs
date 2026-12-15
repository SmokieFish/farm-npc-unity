// 界面：顶栏、工具栏、对话、商店、摊位、合成表（C）、场地开放、存档（F3）、性能面板（F1）、记忆面板（F2）。
// 全部用 IMGUI 画，不需要场景里摆任何东西。
// 键盘也在这里接：IMGUI 事件在新旧输入系统下都有，所以不依赖项目的输入设置。
using System.Collections.Generic;
using UnityEngine;

public enum Mode { None, Talk, Gift, Shop, Stall, Craft, Saves, Gate }

public class Hud : MonoBehaviour
{
    public Mode mode = Mode.None;
    public bool Modal { get { return mode != Mode.None; } }

    Npc cur;
    int gate = -1;
    readonly List<string> log = new List<string>();
    readonly List<System.Action> pending = new List<System.Action>();
    string input = "", toast = "", confirm = "";
    Vector2 scroll;
    bool waiting;
    public bool showPerf = true, showMem;
    public bool Waiting { get { return waiting; } }
    public IList<string> Log { get { return log; } }
    int talkSeq;
    float toastUntil, s = 1f, vw = 1280f, mw = 1280f;   // vw：整个窗口的虚拟宽度；mw：地图区域的宽度（不含右侧性能栏）
    public const float Side = 330f;                      // 性能栏宽度（虚拟像素）
    /// <summary>性能栏占窗口宽度的比例。Game 用它把相机画面让到左边，地图不会被面板挡住。</summary>
    public float SideFrac { get { return showPerf ? Mathf.Clamp(Side / Mathf.Max(Screen.width / (Screen.height / VH), 1f), 0f, 0.5f) : 0f; } }
    const float VH = 720f;

    Font font;
    GUIStyle lbl, small, center, btn, field, tiny;

    static readonly string[] AreaInfo =
    {
        "村子北边的树林。4 个等级的树，要用斧头砍：木材、硬木、红木、乌木。斧头几级就能砍几级以下的树。",
        "村子东边的石场。4 个等级的石头，要用镐挖：铜矿、铁矿、银矿、金矿。镐几级就能挖几级以下的石头。",
        "村子西边的池塘。要用鱼竿钓：鲫鱼、鲤鱼、鳜鱼、金鲤。鱼竿越好，越容易钓到好鱼。鱼可以上摊位卖，也能直接卖给老周。",
    };

    void Awake()
    {
        font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei", "Arial" }, 16);
    }

    public void Toast(string msg) { toast = msg; toastUntil = Time.time + 3.5f; }

    // 村民不会一见面就把线索说出来：玩家得自己聊到相关的话题
    public void OpenTalk(Npc n)
    {
        cur = n; n.talking = true; mode = Mode.Talk; waiting = false; input = "";
        log.Clear();
        log.Add(n.name + "：" + Talk.Greeting(n));
        Keys.held.Clear();
    }

    public void OpenStall() { mode = Mode.Stall; scroll = Vector2.zero; Keys.held.Clear(); }
    public void OpenCraft() { mode = Mode.Craft; scroll = Vector2.zero; Keys.held.Clear(); }
    public void OpenSaves() { Game.I.RefreshSlots(); mode = Mode.Saves; confirm = ""; Keys.held.Clear(); }
    public void OpenGate(int i) { gate = i; mode = Mode.Gate; Keys.held.Clear(); }
    public void OpenShop() { mode = Mode.Shop; scroll = Vector2.zero; }

    public void Close()
    {
        if (cur != null) cur.talking = false;
        cur = null; mode = Mode.None; waiting = false; talkSeq++; gate = -1;
        Keys.held.Clear();
    }

    // ---------------- 对话逻辑 ----------------

    void Line(Npc n, string text)
    {
        if (n == cur) { log.Add(n.name + "：" + text); if (log.Count > 30) log.RemoveAt(0); }
        else n.Say(text.Length > 14 ? text.Substring(0, 14) + "…" : text, 5f);
    }

    void Note(Npc n, string text) { if (n == cur) log.Add(text); else Game.I.Say(text); }

    public void Send(string text)
    {
        if (cur == null || waiting) return;
        text = text.Trim();
        if (text.Length == 0) return;
        Game g = Game.I;
        Npc npc = cur;
        var history = new List<string>(log);
        log.Add("你：" + text);
        List<MemoryEntry> mems = g.memory.Retrieve(npc, text, 4);   // 只放最相关的 4 条，控制提示词长度

        // 下面几件事都由代码判断，不看大模型怎么回：大模型只拿到一行说明，负责把它说出来
        var notes = new List<string>();
        var after = new List<string>();
        string fallback = null;
        bool claimed = false;

        // 线索：玩家提起了村民说过的事，到了日子就当场兑现；还没说过的，聊到话题村民才会想起来。
        // 只对上一条已经了结的旧线索时，先看看有没有同话题的新线索可以说（比如又一茬花），新的优先
        Hook hook = g.hooks.Match(npc, text);
        Hook rv = hook == null || hook.state != HookBook.Told ? g.hooks.Reveal(npc, text) : null;
        if (rv != null)
        {
            notes.Add(Talk.RevealNote(rv));
            fallback = Talk.RevealFallback(rv);
        }
        else if (hook != null)
        {
            claimed = hook.state == HookBook.Told && g.day >= hook.readyDay;
            notes.Add(Talk.HookNote(hook, claimed));
            fallback = Talk.HookFallback(hook, claimed);
            if (claimed)
            {
                g.hooks.Claim(hook, npc);
                after.Add("（" + npc.name + "送了你 " + hook.qty + " 份" + Data.Items[hook.item].name + "，因为你还记得这件事）");
            }
        }

        // 工具：跟老周说想砍树、挖矿或钓鱼，店里就上架斧头
        if (npc.id == 0 && !g.axeOffered)
        {
            int goal = Talk.ToolGoal(text);
            if (goal >= 0)
            {
                g.axeOffered = true;
                notes.Add(Talk.ToolNote(goal));
                after.Add("（杂货店上架了石斧，" + Gear.ShopPrice[Gear.Axe] + " 金币）");
                if (fallback == null) fallback = "店里刚进了斧头，要的话找我买。想干啥都得从砍树开始。";
            }
        }

        string user = Talk.BuildUser(npc, mems, history, text, notes.Count > 0 ? string.Join("\n", notes.ToArray()) : null);
        waiting = true;
        int my = ++talkSeq;
        int ep = g.epoch;
        g.llm.Ask("dialogue", 0, Talk.SystemPrompt, user, Talk.Schema, 0.7f, res =>
        {
            if (my == talkSeq) waiting = false;
            if (Game.I == null || Game.I.epoch != ep) return;   // 等回复的时候读了档，这个回复作废
            OnReply(npc, mems, res, claimed, fallback, after);
        });
    }

    void OnReply(Npc npc, List<MemoryEntry> mems, LlmResult res, bool claimed, string fallback, List<string> after)
    {
        Game g = Game.I;
        NpcReply r = null;
        if (res.ok)
        {
            try { r = JsonUtility.FromJson<NpcReply>(res.content); }
            catch (System.Exception) { r = null; }
        }
        if (r == null || string.IsNullOrEmpty(r.reply))
        {
            Line(npc, fallback ?? Talk.Fallback(npc, mems));
            for (int i = 0; i < after.Count; i++) Note(npc, after[i]);
            return;
        }

        Line(npc, r.reply);
        for (int i = 0; i < after.Count; i++) Note(npc, after[i]);
        if (!string.IsNullOrEmpty(r.mood)) npc.mood = r.mood;

        // LLM 给出的是「建议」，下面由代码决定是否生效
        int delta = Mathf.Clamp(r.attitude_change, -10, 10);
        if (delta > 0)   // 光靠聊天每天最多涨 10 点，防止刷好感
        {
            delta = Mathf.Min(delta, Mathf.Max(0, 10 - npc.talkGainToday));
            npc.talkGainToday += delta;
        }
        string rem = r.remember == null ? "" : r.remember.Trim();
        // 这条记忆会被旁观者和听说的人共用，所以不能留第一人称：把「我」换成这个村民的名字
        rem = rem.Replace("我们", npc.name + "和玩家").Replace("我", npc.name);
        if (rem.Length > 0 || Mathf.Abs(delta) >= 3)
        {
            string text = rem.Length > 0 ? rem : "玩家和" + npc.name + "聊了天，" + npc.name + "觉得" + (delta > 0 ? "很愉快" : "很不愉快");
            float imp = Mathf.Clamp(Mathf.Max(r.importance, Mathf.Abs(delta)) / 10f, 0.15f, 0.6f);
            g.memory.Add("talk", text, npc.id, g.player.pos, delta / 10f, imp, 2.5f);
        }

        // 这句话刚兑现过线索时，不再接受大模型另外提出的送礼，免得一句话送两次
        if (r.action == "gift" && !claimed && npc.attitude >= 20f && !npc.giftedToday)
        {
            for (int i = 0; i < Data.Crops.Length; i++)
            {
                if (Data.Crops[i].season != g.Season) continue;
                g.seeds[i] += 2;
                npc.giftedToday = true;
                Note(npc, "（" + npc.name + "送了你 2 包" + Data.Crops[i].name + "种子）");
                g.memory.Add("npcgift", npc.name + "送了玩家 2 包" + Data.Crops[i].name + "种子", npc.id, g.player.pos, 0.2f, 0.3f, 0f);
                break;
            }
        }
        else if (r.action == "discount" && npc.id == 0 && npc.attitude >= 10f && !npc.discountToday)
        {
            npc.discountToday = true;
            Note(npc, "（老周答应今天给你便宜一成）");
        }
        else if (r.action == "refuse") Note(npc, "（" + npc.name + "不想再聊了）");
    }

    public void Greet()
    {
        Game g = Game.I;
        log.Add("你：你好！");
        log.Add(cur.name + "：" + Talk.Greeting(cur));
        if (!cur.greetedToday)
        {
            cur.greetedToday = true;
            g.memory.Add("greet", "玩家主动和" + cur.name + "打了招呼", cur.id, g.player.pos, 0.2f, 0.15f, 0f);
        }
    }

    // 送礼对好感的影响：最爱、喜欢、一般、讨厌（情感，重要度）
    static readonly float[] GiftValence = { -0.4f, 0.3f, 0.6f, 1.0f };
    static readonly float[] GiftImportance = { 0.5f, 0.4f, 0.6f, 0.7f };

    /// <summary>送礼。gid 是货物编号：作物、材料、成品、鱼都能送。送什么由村民的口味决定好感涨多少。</summary>
    public void GiveGift(int gid)
    {
        Game g = Game.I;
        mode = Mode.Talk;
        if (g.Bag(gid) <= 0) return;
        if (cur.giftsToday >= 2) { log.Add(cur.name + "：今天收了你不少东西了，心意我领了。"); return; }
        g.BagAdd(gid, -1);
        cur.giftsToday++;
        int pref = cur.Pref(gid);
        string good = Data.GoodName(gid);
        log.Add("你：这个" + good + "送给你。");
        log.Add(cur.name + "：" + Talk.GiftReply(cur, good, pref));
        cur.mood = pref >= 0 ? "开心" : "平静";
        string how = pref == 2 ? "，正是" + cur.name + "最爱的" : pref == 1 ? "，" + cur.name + "挺喜欢" : pref < 0 ? "，可" + cur.name + "不喜欢这个" : "";
        float before = cur.attitude;
        // 附近 5 格内醒着的村民也会看到这件事
        g.memory.Add("gift", "玩家送给" + cur.name + "一" + Data.Unit(gid) + good + how, cur.id, g.player.pos, GiftValence[pref + 1], GiftImportance[pref + 1], 5f);
        int d = Mathf.RoundToInt(cur.attitude - before);
        log.Add("（" + cur.name + "的好感 " + (d >= 0 ? "+" : "") + d + "）");
    }

    public void BuySeed(int i)
    {
        Game g = Game.I;
        int price = Mathf.Max(1, Mathf.RoundToInt(Data.Crops[i].seed * g.ShopFactor()));
        if (g.money < price) { g.Say("金币不够"); return; }
        g.money -= price; g.seeds[i]++;
        if (g.seeds[g.player.selSeed] <= 0) g.player.selSeed = i;
        Bought();
    }

    public void BuyDeco(int i)
    {
        Game g = Game.I;
        int price = Mathf.Max(1, Mathf.RoundToInt(Data.Decos[i].price * g.ShopFactor()));
        if (g.money < price) { g.Say("金币不够"); return; }
        g.money -= price; g.decos[i]++;
        g.RefreshDecos();
        Bought();
    }

    public void BuyTool(int kind) { if (Game.I.BuyTool(kind)) Bought(); }

    void Bought()
    {
        Game g = Game.I;
        Npc keeper = g.npcs[0];
        if (keeper.soldToday) return;
        keeper.soldToday = true;
        g.memory.Add("shop", "玩家来杂货店买了东西", 0, g.player.pos, 0.2f, 0.2f, 0f);
    }

    // ---------------- 绘制 ----------------

    void Fill(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    /// <summary>画一个货物图标：作物用图集里的图，有图的道具画图，其他用色块代替。</summary>
    void IconAt(Rect r, int gid)
    {
        if (Data.IsCrop(gid)) { Art.DrawCropIcon(r, gid); return; }
        int item = gid - Data.Crops.Length;
        Sprite sp; Color tint;
        if (Art.ItemSprite(item, out sp, out tint)) { Art.DrawSprite(r, sp, tint); return; }
        float k = r.width / 26f;
        Fill(new Rect(r.x + 4f * k, r.y + 4f * k, 18f * k, 18f * k), new Color(0.12f, 0.10f, 0.12f));
        Fill(new Rect(r.x + 6f * k, r.y + 6f * k, 14f * k, 14f * k), Data.Items[item].color);
    }

    /// <summary>在当前这一行里画一个货物图标。</summary>
    void Icon(int gid) { IconAt(GUILayoutUtility.GetRect(26f, 26f, GUILayout.Width(26f), GUILayout.Height(26f)), gid); }

    void ToolIcon(int kind, bool owned)
    {
        Rect r = GUILayoutUtility.GetRect(26f, 26f, GUILayout.Width(26f), GUILayout.Height(26f));
        Art.DrawSprite(r, Art.ToolSprite(kind), owned ? Color.white : new Color(1f, 1f, 1f, 0.35f));
    }

    /// <summary>要点两次才生效的按钮，用在读档、存档和新游戏上。</summary>
    bool Confirm(string key, string label, float width)
    {
        bool armed = confirm == key;
        if (GUILayout.Button(armed ? "再点一次确认" : label, btn, GUILayout.Width(width)))
        {
            if (armed) { pending.Add(() => confirm = ""); return true; }
            pending.Add(() => confirm = key);
        }
        return false;
    }

    string Need(int[] need)
    {
        Game g = Game.I;
        var sb = new System.Text.StringBuilder();
        for (int j = 0; j + 1 < need.Length; j += 2)
        {
            int have = g.Bag(need[j]);
            bool enough = have >= need[j + 1];
            sb.Append(j > 0 ? " + " : "").Append(enough ? "" : "<color=#ff9a8a>").Append(Data.GoodName(need[j])).Append(" ")
              .Append(have).Append("/").Append(need[j + 1]).Append(enough ? "" : "</color>");
        }
        return sb.ToString();
    }

    Vector2 ToGui(Vector3 world)
    {
        Vector3 sp = Game.I.cam.WorldToScreenPoint(world);
        return new Vector2(sp.x / s, (Screen.height - sp.y) / s);
    }

    void Tag(string text, Vector3 world, float dy, Color col)
    {
        Vector2 p = ToGui(world);
        if (p.x < -150f || p.x > mw + 150f || p.y < -40f || p.y > VH + 40f) return;   // 不在镜头里的不画
        var r = new Rect(p.x - 120f, p.y + dy - 11f, 240f, 22f);
        Color old = GUI.color;
        GUI.color = new Color(0, 0, 0, 0.75f);
        GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, center);
        GUI.color = col;
        GUI.Label(r, text, center);
        GUI.color = old;
    }

    void OnGUI()
    {
        Game g = Game.I;
        if (g == null || g.world == null) return;

        // 键盘
        Event e = Event.current;
        if (e.type == EventType.KeyDown && e.keyCode != KeyCode.None)
        {
            bool fresh = !Keys.held.Contains(e.keyCode);
            Keys.held.Add(e.keyCode);
            if (fresh)
            {
                Keys.down.Add(e.keyCode);
                if (e.keyCode == KeyCode.F1) pending.Add(() => showPerf = !showPerf);
                if (e.keyCode == KeyCode.F2) pending.Add(() => showMem = !showMem);
                if (e.keyCode == KeyCode.F3) pending.Add(() => { if (mode == Mode.Saves) Close(); else if (mode == Mode.None) OpenSaves(); });
                if (e.keyCode == KeyCode.Escape && Modal) pending.Add(Close);
            }
            if (mode == Mode.Talk && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && !waiting && input.Trim().Length > 0)
            {
                string text = input;
                input = "";
                pending.Add(() => Send(text));
                e.Use();
            }
        }
        else if (e.type == EventType.KeyUp) Keys.held.Remove(e.keyCode);

        if (lbl == null)
        {
            GUI.skin.font = font;
            lbl = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true, richText = true };
            lbl.normal.textColor = Color.white;
            small = new GUIStyle(lbl) { fontSize = 12 };
            small.normal.textColor = new Color(0.82f, 0.82f, 0.82f);
            tiny = new GUIStyle(small) { fontSize = 11, alignment = TextAnchor.UpperCenter, wordWrap = false };
            center = new GUIStyle(lbl) { alignment = TextAnchor.MiddleCenter, wordWrap = false, fontSize = 13 };
            btn = new GUIStyle(GUI.skin.button) { fontSize = 14 };
            field = new GUIStyle(GUI.skin.textField) { fontSize = 15 };
        }
        GUI.skin.font = font;

        s = Screen.height / VH;
        vw = Screen.width / s;
        mw = vw - (showPerf ? Side : 0f);
        GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));

        DrawWorldTags(g);
        DrawTopBar(g);
        if (!Modal) DrawToolbar(g);
        if (showPerf) DrawPerf(g);
        if (showMem) DrawMem(g);

        if (mode == Mode.Talk && cur != null) DrawTalk(g);
        else if (mode == Mode.Gift && cur != null) DrawGift(g);
        else if (mode == Mode.Shop) DrawShop(g);
        else if (mode == Mode.Stall) DrawStall(g);
        else if (mode == Mode.Craft) DrawCraft(g);
        else if (mode == Mode.Saves) DrawSaves(g);
        else if (mode == Mode.Gate && gate >= 0) DrawGate(g);

        // 界面状态的改动统一放到这一轮画完之后，避免 IMGUI 布局前后不一致
        if (pending.Count > 0)
        {
            var todo = new List<System.Action>(pending);
            pending.Clear();
            for (int i = 0; i < todo.Count; i++) todo[i]();
        }
    }

    void DrawWorldTags(Game g)
    {
        for (int i = 0; i < g.world.labels.Count; i++)
        {
            var kv = g.world.labels[i];
            Tag(kv.Key, World.ToWorld(kv.Value.x, kv.Value.y), 0f, new Color(1f, 1f, 0.85f));
        }
        for (int i = 0; i < g.world.gates.Length; i++)
        {
            Gate gt = g.world.gates[i];
            if (g.areas[i]) continue;
            Tag(gt.name + " · " + gt.price + " 金币开放（按 E）", World.ToWorld(gt.pos.x, gt.pos.y), -22f, new Color(1f, 0.85f, 0.5f));
        }
        for (int i = 0; i < g.npcs.Count; i++)
        {
            Npc n = g.npcs[i];
            Vector3 w = World.ToWorld(n.fpos.x, n.fpos.y);
            Tag(n.Asleep ? n.name + " zZ" : n.name, w, -20f, Color.white);
            if (Time.time < n.bubbleUntil && n.bubble.Length > 0) Tag("「" + n.bubble + "」", w, -38f, new Color(1f, 0.95f, 0.6f));
        }
        Tag("你", World.ToWorld(g.player.pos.x, g.player.pos.y), -20f, new Color(0.7f, 0.85f, 1f));
    }

    void DrawTopBar(Game g)
    {
        Fill(new Rect(0, 0, mw, 28), new Color(0, 0, 0, 0.65f));
        var sb = new System.Text.StringBuilder();
        sb.Append("第 ").Append(g.day + 1).Append(" 天 · ").Append(Cfg.SeasonNames[g.Season]).Append("季（本季第 ")
          .Append(g.day % Cfg.SeasonDays + 1).Append("/").Append(Cfg.SeasonDays).Append(" 天） · ").Append(g.Clock)
          .Append("    金币 ").Append(g.money).Append("    背包：");
        int shown = 0, more = 0;
        for (int i = 0; i < Data.Goods; i++)
        {
            if (g.Bag(i) <= 0) continue;
            if (shown < 7) { sb.Append(Data.GoodName(i)).Append("×").Append(g.Bag(i)).Append(" "); shown++; }
            else more++;
        }
        if (shown == 0) sb.Append("空");
        if (more > 0) sb.Append("等，还有 ").Append(more).Append(" 样（按 C 看全部）");
        GUI.Label(new Rect(10, 3, mw - 20, 24), sb.ToString(), lbl);

        Fill(new Rect(0, VH - 24, mw, 24), new Color(0, 0, 0, 0.55f));
        GUI.Label(new Rect(10, VH - 23, mw - 20, 22),
            "WASD 移动 · E 用手上的工具（摊位旁摆摊，家门口睡觉并存档） · 1–6 换工具 · Q 换种子 · 空格 说话 · C 合成 · F1 性能 · F2 记忆 · F3 存档 · Esc 关闭", small);

        if (Time.time < toastUntil)
        {
            float w = Mathf.Min(mw - 40f, 760f);
            var r = new Rect((mw - w) / 2f, 36f, w, 28f);
            Fill(r, new Color(0, 0, 0, 0.7f));
            GUI.Label(r, toast, center);
        }
    }

    /// <summary>屏幕下方的工具栏：1 手（种子），2 浇水壶，3 锄头，4 斧头，5 镐，6 鱼竿。</summary>
    void DrawToolbar(Game g)
    {
        const float sw = 76f, sh = 54f;
        float x0 = (mw - sw * Player.Slots) / 2f, y0 = VH - 24f - sh - 6f;
        for (int i = 0; i < Player.Slots; i++)
        {
            var r = new Rect(x0 + i * sw, y0, sw - 4f, sh);
            bool sel = g.player.selTool == i;
            if (sel) Fill(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), new Color(1f, 0.85f, 0.3f, 0.95f));
            Fill(r, new Color(0.08f, 0.08f, 0.10f, 0.88f));
            GUI.Label(new Rect(r.x + 3f, r.y + 1f, 16f, 14f), (i + 1).ToString(), small);
            var icon = new Rect(r.x + (r.width - 28f) / 2f, r.y + 4f, 28f, 28f);
            string name;
            if (i == Player.HandSlot)
            {
                int sd = g.player.selSeed;
                if (g.seeds[sd] > 0) { Art.DrawCropIcon(icon, sd); name = Data.Crops[sd].name + "×" + g.seeds[sd]; }
                else name = "空手";
            }
            else
            {
                int k = Player.KindOf(i), lv = g.tools[k];
                Art.DrawSprite(icon, Art.ToolSprite(k), lv > 0 ? Color.white : new Color(1f, 1f, 1f, 0.25f));
                name = lv > 0 ? Gear.Names[k][lv] : "（无）";
            }
            GUI.Label(new Rect(r.x, r.y + 34f, r.width, 18f), name, tiny);
            if (GUI.Button(r, "", GUIStyle.none)) { int slot = i; pending.Add(() => g.player.Select(slot)); }
        }
    }

    void DrawTalk(Game g)
    {
        float pw = Mathf.Min(780f, mw - 40f);
        var r = new Rect((mw - pw) / 2f, VH - 330f, pw, 300f);
        Fill(r, new Color(0.05f, 0.05f, 0.08f, 0.88f));
        GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 8f, r.width - 28f, r.height - 16f));
        GUILayout.Label("<color=#ffe08a>" + cur.name + "</color>    心情：" + cur.mood + "    好感：" + (int)cur.attitude, lbl);
        int from = Mathf.Max(0, log.Count - 4);
        for (int i = from; i < log.Count; i++) GUILayout.Label(log[i], lbl);
        if (waiting) GUILayout.Label("（" + cur.name + "正在想…）", small);
        GUILayout.FlexibleSpace();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("打招呼", btn)) pending.Add(Greet);
        if (GUILayout.Button("送礼物", btn)) pending.Add(() => { mode = Mode.Gift; scroll = Vector2.zero; });
        if (GUILayout.Button("你还记得我做过什么吗", btn) && !waiting) pending.Add(() => Send("你还记得我做过哪些事吗？说说你对我的印象。"));
        if (cur.id == 0 && GUILayout.Button("买东西", btn)) pending.Add(OpenShop);
        if (GUILayout.Button("离开", btn)) pending.Add(Close);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        input = GUILayout.TextField(input, 80, field);
        if (GUILayout.Button("发送", btn, GUILayout.Width(72f)) && !waiting && input.Trim().Length > 0)
        {
            string text = input;
            input = "";
            pending.Add(() => Send(text));
        }
        GUILayout.EndHorizontal();
        GUILayout.Label("也可以直接打字说任何话，回车发送。上一次提示词里放了 " + g.memory.lastInjected + " 条记忆（该村民共 " + cur.entries.Count + " 条），"
            + (g.llm.online ? (g.llm.warming ? "模型正在载入，第一句会慢一些" : "模型 " + g.llm.model) : "模型离线，用固定回答"), small);
        GUILayout.EndArea();
    }

    void DrawGift(Game g)
    {
        float pw = Mathf.Min(560f, mw - 40f);
        var r = new Rect((mw - pw) / 2f, VH - 330f, pw, 300f);
        Fill(r, new Color(0.05f, 0.05f, 0.08f, 0.88f));
        GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 8f, r.width - 28f, r.height - 16f));
        GUILayout.Label("<color=#ffe08a>送什么给" + cur.name + "？</color>    每个人口味不同，送对了好感涨得多，送了讨厌的会掉", lbl);
        scroll = GUILayout.BeginScrollView(scroll);
        bool any = false;
        for (int i = 0; i < Data.Goods; i++)
        {
            if (g.Bag(i) <= 0) continue;
            any = true;
            int c = i;
            GUILayout.BeginHorizontal();
            Icon(i);
            if (GUILayout.Button(Data.GoodName(i) + "（背包 " + g.Bag(i) + "）", btn)) pending.Add(() => GiveGift(c));
            GUILayout.EndHorizontal();
        }
        if (!any) GUILayout.Label("背包里没有能送的东西。先去田里种一些。", lbl);
        GUILayout.EndScrollView();
        if (GUILayout.Button("返回", btn)) pending.Add(() => mode = Mode.Talk);
        GUILayout.EndArea();
    }

    void DrawShop(Game g)
    {
        float pw = Mathf.Min(660f, mw - 40f);
        var r = new Rect((mw - pw) / 2f, 50f, pw, 610f);
        Fill(r, new Color(0.05f, 0.05f, 0.08f, 0.92f));
        GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 8f, r.width - 28f, r.height - 16f));
        float f = g.ShopFactor();
        string priceNote = f < 0.995f ? "老周给你打了折（×" + f.ToString("0.00") + "）" : f > 1.005f ? "老周对你有意见，加了价（×" + f.ToString("0.00") + "）" : "原价";
        GUILayout.Label("<color=#ffe08a>杂货店</color>    金币 " + g.money + "    " + priceNote, lbl);
        GUILayout.Label("价格随老周对你的好感变化：他记得你做过的事，也会听别的村民说起你。", small);
        scroll = GUILayout.BeginScrollView(scroll);

        GUILayout.Label("本季种子（" + Cfg.SeasonNames[g.Season] + "）", lbl);
        for (int i = 0; i < Data.Crops.Length; i++)
        {
            CropDef d = Data.Crops[i];
            if (d.season != g.Season) continue;
            int c = i;
            int price = Mathf.Max(1, Mathf.RoundToInt(d.seed * f));
            GUILayout.BeginHorizontal();
            Icon(i);
            GUILayout.Label(d.name + "种子    " + d.days + " 天成熟，一个卖 " + d.sell + "    已有 " + g.seeds[i], lbl);
            if (GUILayout.Button("买  " + price, btn, GUILayout.Width(100f))) pending.Add(() => BuySeed(c));
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(6f);
        GUILayout.Label("工具", lbl);
        int[] sold = { Gear.Can, Gear.Hoe, Gear.Axe };
        for (int k = 0; k < sold.Length; k++)
        {
            int kind = sold[k];
            GUILayout.BeginHorizontal();
            ToolIcon(kind, true);
            if (kind == Gear.Axe && !g.axeOffered)
            {
                GUILayout.Label("？？？    老周好像还有别的货。跟他说说你想干什么，比如砍树、挖矿、钓鱼", small);
                GUILayout.EndHorizontal();
                continue;
            }
            int price = Mathf.Max(1, Mathf.RoundToInt(Gear.ShopPrice[kind] * f));
            GUILayout.Label(Gear.Names[kind][1] + "    " + Gear.Use(kind, 1) + (g.tools[kind] > 0 ? "    <color=#9be28a>已有</color>" : ""), lbl);
            GUI.enabled = g.tools[kind] == 0;
            if (GUILayout.Button("买  " + price, btn, GUILayout.Width(100f))) pending.Add(() => BuyTool(kind));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(6f);
        GUILayout.Label("装饰品（买了会摆在你家周围）", lbl);
        for (int i = 0; i < Data.Decos.Length; i++)
        {
            DecoDef d = Data.Decos[i];
            int c = i;
            int price = Mathf.Max(1, Mathf.RoundToInt(d.price * f));
            GUILayout.BeginHorizontal();
            GUILayout.Label(d.name + "    已有 " + g.decos[i], lbl);
            if (GUILayout.Button("买  " + price, btn, GUILayout.Width(100f))) pending.Add(() => BuyDeco(c));
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(6f);
        GUILayout.Label("收鱼（八折，不用等人来摊位买）", lbl);
        bool anyFish = false;
        for (int i = 0; i < Data.Goods; i++)
        {
            if (!Data.IsFish(i) || g.Bag(i) <= 0) continue;
            anyFish = true;
            int c = i;
            GUILayout.BeginHorizontal();
            Icon(i);
            GUILayout.Label(Data.GoodName(i) + "    背包 " + g.Bag(i) + "    一条 " + g.ShopBuyPrice(i), lbl);
            if (GUILayout.Button("卖 1 条", btn, GUILayout.Width(80f))) pending.Add(() => g.SellToShop(c, 1));
            if (GUILayout.Button("全卖", btn, GUILayout.Width(64f))) pending.Add(() => g.SellToShop(c, g.Bag(c)));
            GUILayout.EndHorizontal();
        }
        if (!anyFish) GUILayout.Label("背包里没有鱼。", small);
        GUILayout.EndScrollView();

        GUILayout.BeginHorizontal();
        if (cur != null && GUILayout.Button("返回对话", btn)) pending.Add(() => mode = Mode.Talk);
        if (GUILayout.Button("离开", btn)) pending.Add(Close);
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    void DrawStall(Game g)
    {
        float pw = Mathf.Min(640f, mw - 40f);
        var r = new Rect((mw - pw) / 2f, 90f, pw, 520f);
        Fill(r, new Color(0.05f, 0.05f, 0.08f, 0.9f));
        GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 8f, r.width - 28f, r.height - 16f));
        GUILayout.Label("<color=#ffe08a>你的摊位</color>    金币 " + g.money, lbl);
        GUILayout.Label("村民白天会来逛。买不买由他们自己决定：看价格、看合不合口味、看对你的印象。卖贵了他们会记住，还会告诉别人。", small);

        GUILayout.Space(6f);
        GUILayout.BeginHorizontal();
        GUILayout.Label("定价：", lbl, GUILayout.Width(60f));
        PriceButton(g, "便宜（八折）", 0.8f);
        PriceButton(g, "公道（原价）", 1.0f);
        PriceButton(g, "偏贵（一倍半）", 1.5f);
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        scroll = GUILayout.BeginScrollView(scroll);
        bool any = false;
        for (int i = 0; i < Data.Goods; i++)
        {
            if (!Data.Sellable(i) || g.Bag(i) + g.OnStall(i) <= 0) continue;
            any = true;
            int c = i;
            GUILayout.BeginHorizontal();
            Icon(i);
            GUILayout.Label(Data.GoodName(i) + "    背包 " + g.Bag(i) + "    摊位上 " + g.OnStall(i) + "    单价 " + Mathf.RoundToInt(Data.GoodPrice(i) * g.stallMult), lbl);
            if (GUILayout.Button("上架 1", btn, GUILayout.Width(72f))) pending.Add(() => { if (g.Bag(c) > 0) { g.BagAdd(c, -1); g.StallAdd(c, 1); } });
            if (GUILayout.Button("全部上架", btn, GUILayout.Width(84f))) pending.Add(() => { int n = g.Bag(c); g.BagAdd(c, -n); g.StallAdd(c, n); });
            if (GUILayout.Button("收回", btn, GUILayout.Width(60f))) pending.Add(() => { int n = g.OnStall(c); g.StallAdd(c, -n); g.BagAdd(c, n); });
            GUILayout.EndHorizontal();
        }
        if (!any) GUILayout.Label("还没有东西可卖。先去田里种地、浇水、收获。", lbl);
        GUILayout.EndScrollView();

        GUILayout.Label("能卖的是作物、做好的成品和鱼。木材、矿石这类材料不能直接卖：按 C 打开合成表，用来做工具和成品。", small);
        if (GUILayout.Button("关闭", btn)) pending.Add(Close);
        GUILayout.EndArea();
    }

    void DrawCraft(Game g)
    {
        float pw = Mathf.Min(760f, mw - 40f);
        var r = new Rect((mw - pw) / 2f, 40f, pw, 630f);
        Fill(r, new Color(0.05f, 0.05f, 0.08f, 0.92f));
        GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 8f, r.width - 28f, r.height - 16f));
        GUILayout.Label("<color=#ffe08a>合成表</color>    每做一样花 " + Cfg.CraftMinutes + " 分钟", lbl);
        var mats = new System.Text.StringBuilder("手里的材料：");
        bool anyMat = false;
        for (int i = 0; i < Data.Items.Length; i++)
            if (Data.Items[i].kind == 0 && g.items[i] > 0) { mats.Append(Data.Items[i].name).Append("×").Append(g.items[i]).Append("  "); anyMat = true; }
        if (!anyMat) mats.Append("还没有");
        GUILayout.Label(mats.ToString(), small);

        scroll = GUILayout.BeginScrollView(scroll);
        GUILayout.Label("工具（升级会用掉旧的那件）", lbl);
        for (int k = 0; k < Gear.Count; k++)
        {
            int kind = k, lv = g.tools[k];
            GUILayout.BeginHorizontal();
            ToolIcon(kind, lv > 0);
            string now = Gear.Name(kind, lv);
            if (lv >= Gear.Max(kind)) GUILayout.Label(now + "    已经是最好的了", lbl);
            else if (lv == 0 && Gear.ShopPrice[kind] > 0)
                GUILayout.Label(now + "    → " + Gear.Names[kind][1] + "：在杂货店买" + (kind == Gear.Axe && !g.axeOffered ? "（先跟老周说说你想做什么）" : ""), lbl);
            else
            {
                ToolRecipe rc = Gear.Next(kind, lv);
                GUILayout.Label(now + "    → " + Gear.Names[kind][lv + 1] + "（" + Gear.Use(kind, lv + 1) + "）    需要 " + Need(rc.need), lbl);
                GUI.enabled = g.CanCraftTool(rc);
                if (GUILayout.Button("做", btn, GUILayout.Width(56f))) pending.Add(() => g.CraftTool(rc));
                GUI.enabled = true;
            }
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(6f);
        GUILayout.Label("食物和零件（材料可以从村民那里得到：他们提过的事，过几天你还记得去问，就会送你）", lbl);
        for (int k = 0; k < Data.Recipes.Length; k++)
        {
            RecipeDef rc = Data.Recipes[k];
            ItemDef d = Data.Items[rc.item];
            int idx = k;
            GUILayout.BeginHorizontal();
            Icon(Data.Gid(rc.item));
            GUILayout.Label(d.name + "（" + (d.kind == 0 ? "零件" : "卖 " + d.sell) + "，已有 " + g.items[rc.item] + "）    需要 " + Need(rc.need), lbl);
            GUI.enabled = g.CanCraft(rc);
            if (GUILayout.Button("做 1 份", btn, GUILayout.Width(80f))) pending.Add(() => g.Craft(idx));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
        }
        GUILayout.EndScrollView();
        if (GUILayout.Button("关闭", btn)) pending.Add(Close);
        GUILayout.EndArea();
    }

    void DrawGate(Game g)
    {
        Gate gt = g.world.gates[gate];
        float pw = Mathf.Min(520f, mw - 40f);
        var r = new Rect((mw - pw) / 2f, 220f, pw, 220f);
        Fill(r, new Color(0.05f, 0.05f, 0.08f, 0.92f));
        GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 8f, r.width - 28f, r.height - 16f));
        GUILayout.Label("<color=#ffe08a>" + gt.name + "</color>    开放要 " + gt.price + " 金币，你有 " + g.money, lbl);
        GUILayout.Label(AreaInfo[gate], lbl);
        GUILayout.FlexibleSpace();
        GUILayout.BeginHorizontal();
        GUI.enabled = g.money >= gt.price;
        int a = gate;
        if (GUILayout.Button("花 " + gt.price + " 金币开放", btn)) pending.Add(() => { if (g.OpenArea(a)) Close(); });
        GUI.enabled = true;
        if (GUILayout.Button("先不了", btn)) pending.Add(Close);
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    void DrawSaves(Game g)
    {
        float pw = Mathf.Min(760f, mw - 40f);
        var r = new Rect((mw - pw) / 2f, 150f, pw, 360f);
        Fill(r, new Color(0.05f, 0.05f, 0.08f, 0.92f));
        GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 8f, r.width - 28f, r.height - 16f));
        GUILayout.Label("<color=#ffe08a>存档</color>    现在是第 " + (g.day + 1) + " 天 " + g.Clock, lbl);
        GUILayout.Label("每次睡觉自动存一次，3 个存档位轮流用，都满了就覆盖最旧的。也可以随时手动存到任意一个位置，存的就是此刻（包括时间）。退出游戏时另存一份「上次退出」。", small);

        GUILayout.Space(6f);
        int newest = g.Newest();
        for (int i = 0; i < g.slots.Length; i++)
        {
            SlotInfo si = g.slots[i];
            int slot = i;
            string title = i == Game.QuitSlot ? "上次退出" : "存档 " + (i + 1);
            string text = si != null && si.exists
                ? "第 " + (si.day + 1) + " 天 " + Game.ClockOf(si.minute) + " · " + Cfg.SeasonNames[(si.day / Cfg.SeasonDays) % 4] + "季 · 金币 " + si.money
                  + " · 存于 " + si.savedAt + (i == newest ? "  <color=#9be28a>最新</color>" : "")
                : "（空）";
            GUILayout.BeginHorizontal();
            GUILayout.Label(title + "    " + text, lbl);
            if (i != Game.QuitSlot && Confirm("save" + i, "存到这里", 110f))
                pending.Add(() => { bool ok = g.Write(slot); Toast(ok ? "已存到" + title + "：第 " + (g.day + 1) + " 天 " + g.Clock : "存档失败"); });
            if (si != null && si.exists && Confirm("load" + i, "读取", 110f))
                pending.Add(() => { bool ok = g.LoadSlot(slot); Toast(ok ? "已读取：" + title : "这个存档读不出来"); });
            GUILayout.EndHorizontal();
        }

        GUILayout.FlexibleSpace();
        GUILayout.Label("读取存档或新开游戏，都会丢掉当前还没存的进度。", small);
        GUILayout.BeginHorizontal();
        if (Confirm("new", "新游戏", 120f)) pending.Add(() => { g.NewGame(); Close(); Toast("新游戏开始了。原来的存档还在，之后每次睡觉会依次覆盖它们"); });
        if (GUILayout.Button("关闭", btn)) pending.Add(Close);
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    void PriceButton(Game g, string text, float mult)
    {
        bool on = Mathf.Abs(g.stallMult - mult) < 0.01f;
        if (GUILayout.Button((on ? "● " : "○ ") + text, btn)) pending.Add(() => g.stallMult = mult);
    }

    // ---------------- 性能面板 ----------------

    float py;
    Rect panel;

    void Row(string text) { if (py > panel.yMax - 18f) return; GUI.Label(new Rect(panel.x + 10f, py, panel.width - 20f, 20f), text, small); py += 17f; }
    void Head(string text) { py += 4f; GUI.Label(new Rect(panel.x + 10f, py, panel.width - 20f, 22f), "<color=#ffe08a>" + text + "</color>", lbl); py += 21f; }

    void DrawPerf(Game g)
    {
        Llm m = g.llm;
        panel = new Rect(vw - Side, 0f, Side, VH);
        Fill(panel, new Color(0.07f, 0.08f, 0.10f, 1f));   // 不透明：这一栏不在相机画面里
        py = panel.y + 4f;

        Head("性能面板（F1 开关）");
        Row("帧率 " + g.fps.ToString("0") + " fps    每帧 " + (1000f / Mathf.Max(g.fps, 1f)).ToString("0.0") + " ms");
        Row("NPC " + g.npcs.Count + " 个    行为模拟 " + g.npcMs.ToString("0.000") + " ms/帧（零 LLM 调用）");
        Row("寻路距离场缓存 " + g.world.FieldCount + " 张");

        Head("大模型");
        Row((m.online ? (m.modelFound ? (m.warming ? "正在载入模型… · " : "在线 · ") : "在线，但缺模型 · ") : "离线 · ") + m.model);
        Row("进行中 " + m.InFlight + "    排队 " + m.Queued + "    调用 " + m.calls + " 次（对话 " + m.dialogueCalls + "，后台 " + m.backgroundCalls + "）    失败 " + m.fails);
        int ok = m.latencies.Count;
        Row("延迟 平均 " + Llm.Avg(m.latencies).ToString("0.00") + " s    P50 " + Llm.Pct(m.latencies, 0.5f).ToString("0.00")
            + "    P95 " + Llm.Pct(m.latencies, 0.95f).ToString("0.00") + "    最近 " + m.lastLatency.ToString("0.00"));
        int done = m.calls - m.fails;
        Row("排队等待 " + Llm.Avg(m.waits).ToString("0.00") + " s    每次 输入 " + (done > 0 ? m.promptTokens / done : 0) + " / 输出 " + (done > 0 ? m.outputTokens / done : 0) + " token");
        Row("生成速度 " + (m.evalSeconds > 0 ? (m.outputTokens / m.evalSeconds).ToString("0") : "0") + " token/s    读入速度 "
            + (m.prefillSeconds > 0 ? (m.promptTokens / m.prefillSeconds).ToString("0") : "0") + " token/s");
        if (m.lastError.Length > 0) Row("提示：" + Cut(m.lastError, 40));

        // 最近 30 次调用的延迟
        var chart = new Rect(panel.x + 10f, py + 2f, panel.width - 20f, 34f);
        Fill(chart, new Color(1, 1, 1, 0.06f));
        int n = Mathf.Min(30, ok);
        if (n > 0)
        {
            float max = 0.1f;
            for (int i = ok - n; i < ok; i++) max = Mathf.Max(max, m.latencies[i]);
            float bw = chart.width / 30f;
            for (int i = 0; i < n; i++)
            {
                float h = m.latencies[ok - n + i] / max * chart.height;
                Fill(new Rect(chart.x + i * bw + 1f, chart.yMax - h, bw - 2f, h), new Color(0.35f, 0.8f, 0.5f, 0.9f));
            }
        }
        py = chart.yMax + 2f;
        Row("↑ 最近 " + n + " 次调用的延迟（最高 " + (n > 0 ? Llm.Pct(m.latencies, 1f).ToString("0.00") : "0") + " s）");

        Head("记忆");
        int entries = g.memory.TotalEntries();
        int shared, copied;
        g.memory.TextSizes(out shared, out copied);
        Row("事件 " + g.memory.events.Count + " 件    记忆引用 " + entries + " 条    正文 " + shared + " 字（各存副本需 " + copied + "）");
        Row("上次对话放入提示词 " + g.memory.lastInjected + " / " + g.memory.lastAvailable + " 条，" + g.memory.lastPromptChars + " 字");
        Row("转告 " + g.memory.gossipCount + " 次（听来的只算 " + (Memory.HeardWeight * 100f).ToString("0") + "% 好感）    夜间整理 " + g.memory.consolidations + " 次");

        Head("线索（村民不会主动说，聊到话题才透露）");
        int hu, ht, hd, he;
        g.hooks.Counts(out hu, out ht, out hd, out he);
        Row("还没透露 " + hu + "  等玩家来问 " + ht + "  已兑现 " + hd + "  过期 " + he + "  ·  大模型提交 " + g.hooks.proposed + "，通过 " + g.hooks.accepted + "，退回 " + g.hooks.rejected);
        if (g.hooks.lastMatch.Length > 0) Row("最近一次触发：" + Cut(g.hooks.lastMatch, 24));
        for (int i = 0; i < g.npcs.Count; i++)
        {
            Hook h = g.hooks.Active(g.npcs[i].id);
            if (h == null) { Row("<color=#bbbbbb>" + g.npcs[i].name + "：暂时没有</color>"); continue; }
            Row("<color=#9be28a>" + g.npcs[i].name + "</color> " + HookBook.State(h) + " → " + Data.Items[h.item].name + "×" + h.qty + "  话题：" + Cut(string.Join("/", h.topics), 16));
            Row("    「" + Cut(h.tease, 22) + "」");
        }
    }

    // ---------------- 记忆面板 ----------------

    void DrawMem(Game g)
    {
        panel = new Rect(8f, 34f, 470f, 600f);
        Fill(panel, new Color(0, 0, 0, 0.78f));
        py = panel.y + 4f;
        Head("村民记得什么（F2 开关）");
        for (int i = 0; i < g.npcs.Count; i++)
        {
            Npc n = g.npcs[i];
            py += 3f;
            Row("<color=#ffe08a>" + n.name + "</color>    好感 " + (int)n.attitude + "    记忆 " + n.entries.Count + " 条    在做：" + GoalName(n.goal));
            Row("口味  " + Cut(n.Taste(), 36));
            if (!string.IsNullOrEmpty(n.impression)) Row("印象：" + Cut(n.impression, 34));
            // 列出最重要的 3 条
            var top = new List<MemoryEntry>(n.entries);
            top.Sort((a, b) => b.importance.CompareTo(a.importance));
            for (int k = 0; k < top.Count && k < 3; k++) Row("  · " + Cut(g.memory.Describe(n, top[k]), 36));
        }
    }

    static string Cut(string t, int n) { return t.Length > n ? t.Substring(0, n) + "…" : t; }

    static string GoalName(string goal)
    {
        switch (goal)
        {
            case "sleep": return "睡觉";
            case "work": return "看店";
            case "stall": return "逛你的摊位";
            case "chat": return "找人聊天";
            case "wander": return "闲逛";
            case "home": return "回家";
            default: return "发呆";
        }
    }
}
