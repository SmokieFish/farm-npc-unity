// 自动冒烟测试。只有启动参数带 -smoketest 时才会挂上（见 Game.Awake），平时不运行。
// 用法：FarmNpc.exe -smoketest -smokeout <输出目录>
// 它按脚本把主要流程走一遍（线索、种地、浇水壶、锄头、合成、摆摊、送礼和口味、自由对话、工具链和三个场地、
// 夜间反思、轮换存档、手动存档、读档），每步做检查并截图，最后把结果写进 report.txt 然后退出。
// 用的是单独的一组存档（文件名以 smoke- 开头）。
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

public class SmokeTest : MonoBehaviour
{
    string dir;
    readonly StringBuilder rep = new StringBuilder();
    readonly List<string> errors = new List<string>();
    int pass, fail, shot;

    void Start()
    {
        string[] args = Environment.GetCommandLineArgs();
        int k = Array.IndexOf(args, "-smokeout");
        dir = k >= 0 && k + 1 < args.Length ? args[k + 1] : Path.Combine(Application.persistentDataPath, "smoke");
        Directory.CreateDirectory(dir);
        Application.logMessageReceived += OnLog;
        StartCoroutine(Run());
    }

    void OnLog(string msg, string stack, LogType type)
    {
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
            errors.Add(type + ": " + msg + "\n" + stack);
    }

    void Note(string s) { rep.AppendLine(s); }

    void Check(string name, bool ok, string detail = "")
    {
        if (ok) pass++; else fail++;
        rep.AppendLine((ok ? "[通过] " : "[失败] ") + name + (detail.Length > 0 ? "    " + detail : ""));
    }

    IEnumerator Shot(string name)
    {
        yield return null;
        yield return null;
        ScreenCapture.CaptureScreenshot(Path.Combine(dir, (++shot).ToString("00") + "-" + name + ".png"));
        yield return null;
        yield return null;
    }

    IEnumerator WaitReply(float max)
    {
        float t0 = Time.realtimeSinceStartup;
        while (Game.I.hud.Waiting && Time.realtimeSinceStartup - t0 < max) yield return null;
    }

    IEnumerator WaitNight(float max)
    {
        float t0 = Time.realtimeSinceStartup;
        while (Game.I.NightBusy() && Time.realtimeSinceStartup - t0 < max) yield return null;
    }

    IEnumerator Say(string text)
    {
        Game.I.hud.Send(text);
        yield return WaitReply(90f);
    }

    /// <summary>对话记录的最后 n 行。</summary>
    string Last(int n)
    {
        IList<string> log = Game.I.hud.Log;
        var sb = new StringBuilder();
        for (int i = Mathf.Max(0, log.Count - n); i < log.Count; i++) sb.Append(sb.Length > 0 ? " / " : "").Append(log[i]);
        return sb.ToString();
    }

    void TalkTo(Npc n)
    {
        Game g = Game.I;
        g.hud.Close();
        g.player.pos = n.fpos + new Vector2(0.8f, 0f);
        g.hud.OpenTalk(n);
    }

    /// <summary>找一棵（一块）还能采的、指定等级的树或石头，让玩家站到它下面一格。</summary>
    int StandBy(int kind, int level)
    {
        Game g = Game.I;
        for (int i = 0; i < g.world.nodes.Count; i++)
        {
            Node n = g.world.nodes[i];
            if (n.kind != kind || n.level != level || g.day < g.nodeReady[i]) continue;
            g.player.pos = new Vector2(n.x, n.y - 1);
            g.player.facing = Vector2Int.up;
            return i;
        }
        return -1;
    }

    static Vector2Int V(int x, int y) { return World.V(x, y); }

    void Flush()
    {
        var sb = new StringBuilder();
        sb.AppendLine("通过 " + pass + " 项，失败 " + fail + " 项，运行时报错 " + errors.Count + " 条");
        sb.AppendLine();
        sb.Append(rep);
        if (errors.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("==== 运行时报错 ====");
            for (int i = 0; i < errors.Count && i < 20; i++) sb.AppendLine(errors[i]);
        }
        File.WriteAllText(Path.Combine(dir, "report.txt"), sb.ToString(), Encoding.UTF8);
    }

    IEnumerator Run()
    {
        Game g = Game.I;
        g.ResetSave();
        Note("分辨率 " + Screen.width + "×" + Screen.height + "，地图 " + Cfg.W + "×" + Cfg.H + "，树和石头 " + g.world.nodes.Count + " 个");

        // 等 Ollama 探测结束（最多 8 秒）和预热（最多 60 秒）
        float t0 = Time.realtimeSinceStartup;
        while (!g.llm.online && Time.realtimeSinceStartup - t0 < 8f) yield return null;
        Note("大模型：" + (g.llm.online ? "在线" : "离线") + "，模型" + (g.llm.modelFound ? "已找到 " : "未找到 ") + g.llm.model);
        t0 = Time.realtimeSinceStartup;
        while ((g.llm.InFlight > 0 || g.llm.Queued > 0) && Time.realtimeSinceStartup - t0 < 60f) yield return null;
        Note("预热用时 " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " 秒");
        yield return Shot("开局");

        Npc zhou = g.npcs[0], mei = g.npcs[1], zhuang = g.npcs[2], granny = g.npcs[4];
        IList<string> log = g.hud.Log;

        // ---- 听来的记忆只算一成 ----
        {
            Npc t = g.npcs[3];
            var saved = t.entries;
            t.entries = new List<MemoryEntry> { new MemoryEntry { eventId = 0, source = 1, valence = -1f, importance = 1f } };
            g.memory.RecomputeAttitude(t);
            float heard = t.attitude;
            t.entries = new List<MemoryEntry> { new MemoryEntry { eventId = 0, source = -1, valence = -1f, importance = 1f } };
            g.memory.RecomputeAttitude(t);
            float own = t.attitude;
            t.entries = saved;
            g.memory.RecomputeAttitude(t);
            Check("听别人说的坏事只算一成好感", Mathf.Abs(heard - own * 0.1f) < 0.01f, "同一件坏事：亲身经历 " + own.ToString("0.0") + "，听来的 " + heard.ToString("0.0"));
        }

        // ---- 线索：见面不说；说无关的不说；聊到话题才说；没到日子不给 ----
        Hook h1 = g.hooks.Active(mei.id);
        TalkTo(mei);
        Check("第一次搭话，小梅不会主动说线索", h1 != null && h1.state == HookBook.Untold && log.Count == 1, Last(1));
        yield return Say("今天天气真不错。");
        Check("聊无关的话题，线索还是不说", h1.state == HookBook.Untold, Last(1));
        yield return Say("你家院子里种了些什么呀？");
        Check("聊到话题「院子」，小梅说起那件事", h1.state == HookBook.Told && g.items[h1.item] == 0,
            Last(1) + "    触发方式：" + g.hooks.lastMatch + "，第 " + (h1.readyDay + 1) + " 天起可领");
        yield return Say("那花开了吗？");
        Check("没到日子就问：不给东西", g.items[h1.item] == 0 && h1.state == HookBook.Told, Last(1) + "    触发方式：" + g.hooks.lastMatch);
        yield return Shot("线索-聊到话题");
        g.hud.Close();

        // ---- 种地、浇水、过夜、收获；什么时候都能睡 ----
        g.player.pos = V(5, 9);
        for (int x = 4; x <= 6; x++) { g.farm.Interact(V(x, 9).x, 9); g.farm.Interact(V(x, 9).x, 9); }
        Plot p = g.farm.plots[Farm.Idx(V(5, 9).x, 9)];
        Check("种下并浇水", p.crop == 0 && p.watered && g.seeds[0] == 2, "作物 " + p.crop + "，剩余种子 " + g.seeds[0]);
        g.minute = 9 * 60; g.Sleep();
        Check("上午 9 点也能睡觉，进入第 2 天", g.day == 1 && p.growth == 1 && !p.watered, "day=" + g.day + " growth=" + p.growth);
        for (int x = 4; x <= 6; x++) g.farm.Interact(V(x, 9).x, 9);
        g.minute = 19 * 60; g.Sleep();
        Check("两天后成熟", p.growth == 2, "growth=" + p.growth);
        yield return Shot("作物成熟");
        for (int x = 4; x <= 6; x++) g.farm.Interact(V(x, 9).x, 9);
        Check("收获 3 个萝卜", g.crops[0] == 3 && p.crop == -1, "背包萝卜 " + g.crops[0]);
        g.seeds[2] = 1; g.player.selSeed = 2; g.farm.Interact(V(4, 9).x, 9);
        Check("春天种不了番茄", g.farm.plots[Farm.Idx(V(4, 9).x, 9)].crop == -1 && g.seeds[2] == 1);
        g.seeds[2] = 0; g.player.selSeed = 0;

        // ---- 浇水壶和锄头 ----
        g.money += 1000;
        g.hud.BuyTool(Gear.Can);
        g.hud.BuyTool(Gear.Hoe);
        Check("在杂货店买到浇水壶和锄头", g.tools[Gear.Can] == 1 && g.tools[Gear.Hoe] == 1);
        g.seeds[0] += 20;
        for (int x = 3; x <= 5; x++) g.farm.Interact(V(x, 10).x, 10);
        g.player.pos = V(3, 10); g.player.facing = Vector2Int.right; g.player.selTool = 1;
        g.player.Act();
        int w1 = 0;
        for (int x = 3; x <= 5; x++) if (g.farm.plots[Farm.Idx(V(x, 10).x, 10)].watered) w1++;
        Check("1 级浇水壶一次浇 2 格", w1 == 2, "浇了 " + w1 + " 格");
        g.tools[Gear.Can] = 3;
        for (int y = 8; y <= 9; y++) for (int x = 3; x <= 5; x++) g.farm.Interact(V(x, y).x, y);
        g.player.pos = V(3, 8); g.player.facing = Vector2Int.right;
        g.player.Act();
        int w3 = 0;
        for (int y = 8; y <= 9; y++) for (int x = 3; x <= 5; x++) if (g.farm.plots[Farm.Idx(V(x, y).x, y)].watered) w3++;
        Check("3 级喷壶一次浇 6 格", w3 == 6, "浇了 " + w3 + " 格");
        g.tools[Gear.Can] = 1;
        Vector2Int till = V(3, 6);
        g.player.pos = till; g.player.facing = Vector2Int.up; g.player.selTool = 2;
        Tile before = g.world.t[till.x, till.y];
        g.player.Act();
        g.player.selTool = Player.HandSlot;
        g.farm.Interact(till.x, till.y);
        Check("锄头把田边的草地开垦成田，能种", before == Tile.Grass && g.world.t[till.x, till.y] == Tile.Soil && g.farm.plots[Farm.Idx(till.x, till.y)].crop == 0,
            "原来是 " + before + "，现在是 " + g.world.t[till.x, till.y]);
        yield return Shot("浇水和开垦");

        // ---- 合成 ----
        float min0 = g.minute;
        bool crafted = g.Craft(0);
        Check("按合成表做出腌萝卜", crafted && g.items[6] == 1 && g.crops[0] == 1 && g.minute > min0, "腌萝卜 " + g.items[6] + "，剩余萝卜 " + g.crops[0]);
        Check("原料不够时做不出来", !g.Craft(1) && g.items[7] == 0);

        // ---- 摆摊：把时间加速，等村民自己走过来决定买不买 ----
        g.crops[0] = 1; g.stall[0] = 2; g.stallMult = 1.0f;
        g.minute = 9 * 60;
        g.player.pos = V(8, 13);
        for (int i = 1; i < g.npcs.Count; i++) g.npcs[i].want = 90f;
        int money0 = g.money, ev0 = g.memory.events.Count;
        Time.timeScale = 6f;
        t0 = Time.realtimeSinceStartup;
        while (g.memory.events.Count == ev0 && Time.realtimeSinceStartup - t0 < 60f) yield return null;
        yield return Shot("摆摊");
        float t1 = Time.realtimeSinceStartup;
        while (Time.realtimeSinceStartup - t1 < 8f) yield return null;   // 再等一会儿，让其他人也来、顺便闲聊
        Time.timeScale = 1f;
        Check("村民自己来逛摊位并留下记忆", g.memory.events.Count > ev0, "新事件 " + (g.memory.events.Count - ev0) + " 件，收入 " + (g.money - money0) + "，用时 " + (t1 - t0).ToString("0.0") + " 秒");
        for (int i = ev0; i < g.memory.events.Count; i++)
        {
            GameEvent e = g.memory.events[i];
            var who = new List<string>();
            for (int j = 0; j < g.npcs.Count; j++) if (g.npcs[j].known.Contains(e.id)) who.Add(g.npcs[j].name);
            Note("    事件：" + e.text + "    知道的人：" + string.Join("、", who.ToArray()));
        }
        Note("    闲聊转告次数 " + g.memory.gossipCount + "，寻路距离场 " + g.world.FieldCount + " 张，NPC 模拟 " + g.npcMs.ToString("0.000") + " ms/帧，帧率 " + g.fps.ToString("0"));

        for (int i = 0; i < g.stall.Length; i++) { g.crops[i] += g.stall[i]; g.stall[i] = 0; }
        g.items[6]--; g.itemStall[6]++;
        int m1 = g.money, e1 = g.memory.events.Count;
        granny.TryBuy();
        Check("做出来的成品能在摊位上卖掉", g.money == m1 + 65 && g.itemStall[6] == 0 && g.memory.events.Count == e1 + 1,
            g.memory.events[g.memory.events.Count - 1].text + "，收入 " + (g.money - m1));

        // ---- 送礼：口味不同，好感变化不同；在场才知道 ----
        TalkTo(mei);
        g.crops[0] = Mathf.Max(g.crops[0], 1);
        int evGift = g.memory.nextId;
        float att0 = mei.attitude;
        g.hud.GiveGift(0);
        float dLike = mei.attitude - att0;
        Check("送小梅喜欢的萝卜，好感上升", mei.known.Contains(evGift) && dLike > 0f, "好感 +" + dLike.ToString("0.0"));
        bool farKnows = false, farExists = false;
        for (int i = 0; i < g.npcs.Count; i++)
        {
            Npc n = g.npcs[i];
            if (n == mei || Vector2.Distance(n.fpos, g.player.pos) <= 5f) continue;
            farExists = true;
            if (n.known.Contains(evGift)) farKnows = true;
        }
        Check("不在场的村民不知道这件事", farExists && !farKnows, farExists ? "" : "（这次所有人都在 5 格内，没测到）");
        g.items[Data.Ore] += 1;
        att0 = mei.attitude;
        g.hud.GiveGift(Data.Gid(Data.Ore));
        float dHate = mei.attitude - att0;
        Check("送小梅讨厌的铜矿，好感下降", dHate < 0f, "好感 " + dHate.ToString("0.0") + "    " + Last(2));
        TalkTo(zhuang);
        g.items[7] += 1;
        att0 = zhuang.attitude;
        g.hud.GiveGift(Data.Gid(7));
        float dLove = zhuang.attitude - att0;
        Check("送大壮最爱的烤土豆，好感涨得比「喜欢」多", dLove > dLike, "最爱 +" + dLove.ToString("0.0") + "，喜欢 +" + dLike.ToString("0.0"));
        yield return Shot("送礼-口味");

        // ---- 自由对话（调用大模型）----
        TalkTo(mei);
        yield return Say("我明天还给你带最新鲜的萝卜，说话算数！");
        string last = log.Count > 0 ? log[log.Count - 1] : "";
        Check("自由对话有回复", !g.hud.Waiting && last.StartsWith(mei.name), last);
        Check("这次回复来自大模型", g.llm.dialogueCalls >= 1 && g.llm.fails == 0 && !last.Contains("离线模式"),
            "对话调用 " + g.llm.dialogueCalls + "，失败 " + g.llm.fails + "，延迟 " + g.llm.lastLatency.ToString("0.00") + " 秒" + (g.llm.lastError.Length > 0 ? "，" + g.llm.lastError : ""));
        yield return Say("你还记得我做过哪些事吗？说说你对我的印象。");
        last = log.Count > 0 ? log[log.Count - 1] : "";
        Check("问「记得什么」有回复", last.StartsWith(mei.name), last);
        Note("    提示词里放了 " + g.memory.lastInjected + " / " + g.memory.lastAvailable + " 条记忆，共 " + g.memory.lastPromptChars + " 字");
        Note("    小梅的记忆：");
        for (int i = 0; i < mei.entries.Count; i++) Note("      " + g.memory.Describe(mei, mei.entries[i]));
        yield return Shot("对话-记得什么");

        Npc far = null;
        for (int i = 0; i < g.npcs.Count; i++) if (!g.npcs[i].known.Contains(evGift)) { far = g.npcs[i]; break; }
        if (far != null)
        {
            TalkTo(far);
            yield return Say("你知道我今天送了小梅什么东西吗？");
            Note("    问不在场的" + far.name + "：" + Last(1));
        }
        g.hud.Close();

        // ---- 工具链：跟老周说想钓鱼 → 斧头上架 → 开放树场砍树 → 木镐 → 开放矿场挖矿 → 鱼钩 → 鱼竿 → 开放渔场钓鱼 ----
        TalkTo(zhou);
        g.hud.OpenShop();
        Check("一开始杂货店不卖斧头", !g.axeOffered && !g.BuyTool(Gear.Axe));
        g.hud.mode = Mode.Talk;
        yield return Say("我想去钓鱼，该从哪儿开始？");
        Check("跟老周说想钓鱼，斧头上架", g.axeOffered, Last(2));
        g.hud.OpenShop();
        yield return Shot("商店-斧头上架");
        int mAxe = g.money;
        g.hud.BuyTool(Gear.Axe);
        Check("买到石斧", g.tools[Gear.Axe] == 1 && g.money < mAxe, "花了 " + (mAxe - g.money));
        g.hud.Close();

        Gate tg = g.world.gates[0];
        g.player.pos = tg.pos + Vector2Int.down;
        bool blocked = !g.world.Walkable(tg.pos.x, tg.pos.y);
        g.player.selTool = Player.HandSlot;
        g.player.Act();
        bool asked = g.hud.mode == Mode.Gate;
        yield return Shot("树场-未开放");
        g.hud.Close();
        int mGate = g.money;
        g.OpenArea(0);
        Check("树场的门开放前走不过去，按 E 弹出开放界面，花钱后能走", blocked && asked && g.world.Walkable(tg.pos.x, tg.pos.y) && mGate - g.money == World.AreaPrices[0],
            "花了 " + (mGate - g.money));

        g.minute = 8 * 60;
        g.player.selTool = 3;
        int wood = Data.Wood;
        int node = StandBy(0, 1);
        g.player.Act();
        Check("1 级斧头砍 1 级树，得到木材", node >= 0 && g.items[wood] == 2 && g.nodeReady[node] > g.day, "木材 " + g.items[wood]);
        yield return Shot("树场-砍树");
        node = StandBy(0, 2);
        g.player.Act();
        Check("1 级斧头砍不了 2 级树", g.items[wood + 1] == 0 && g.nodeReady[node] <= g.day);
        for (int k = 0; k < 3; k++) { StandBy(0, 1); g.player.Act(); }
        ToolRecipe pick1 = Gear.Next(Gear.Pick, 0);
        bool pickOk = g.CraftTool(pick1);
        Check("5 份木材做出木镐", pickOk && g.tools[Gear.Pick] == 1, "剩余木材 " + g.items[wood]);

        g.OpenArea(1);
        g.player.selTool = 4;
        int ore = Data.Ore, tries = 0;
        while (g.items[ore] < 2 && tries < 10) { StandBy(1, 1); g.player.Act(); tries++; }
        Check("开放矿场，木镐挖到铜矿", g.areas[1] && g.items[ore] >= 2, "铜矿 " + g.items[ore] + "，挖了 " + tries + " 次");
        yield return Shot("矿场-挖矿");
        node = StandBy(1, 2);
        int iron0 = g.items[ore + 1];
        g.player.Act();
        Check("木镐挖不了 2 级的铁矿", g.items[ore + 1] == iron0);
        int hookRecipe = Data.Recipes.Length - 1;
        bool hookOk = g.Craft(hookRecipe);
        g.player.selTool = 3;
        while (g.items[wood] < 3) { StandBy(0, 1); g.player.Act(); }
        bool rodOk = g.CraftTool(Gear.Next(Gear.Rod, 0));
        Check("铜矿做鱼钩，木材 + 鱼钩做鱼竿", hookOk && rodOk && g.tools[Gear.Rod] == 1);

        g.money += 500;
        bool fishOpen = g.OpenArea(2);
        g.player.pos = new Vector2(9, 14);
        g.player.selTool = 5;
        int fish = 0, casts = 0;
        for (; casts < 20 && fish == 0; casts++)
        {
            g.minute = 8 * 60;
            g.player.Act();
            for (int i = 0; i < 4; i++) fish += g.items[Data.FishItem + i];
        }
        Check("开放渔场，鱼竿钓到鱼", fishOpen && fish > 0 && g.items[Data.FishItem + 1] == 0, "甩了 " + casts + " 竿，钓到鲫鱼 " + g.items[Data.FishItem]);
        yield return Shot("渔场-钓鱼");
        int mFish = g.money, gid = Data.Gid(Data.FishItem);
        bool sold = g.SellToShop(gid, 1);
        Check("鱼可以直接卖给杂货店", sold && g.money == mFish + g.ShopBuyPrice(gid), "收入 " + (g.money - mFish));

        // 升级要先有上一级：没有铜斧做不了铁斧；有了铜矿做出铜斧，就能砍 2 级树
        g.items[ore + 1] += 3; g.items[wood + 1] += 2;
        bool skip = g.CraftTool(Gear.Next(Gear.Axe, 2));
        g.items[ore + 1] -= 3; g.items[wood + 1] -= 2;
        g.items[ore] += 3; g.items[wood] += 2;
        bool axe2 = g.CraftTool(Gear.Next(Gear.Axe, 1));
        g.player.selTool = 3;
        StandBy(0, 2);
        g.player.Act();
        Check("工具只能一级一级升：跳级做不了，铜斧能砍 2 级树出硬木", !skip && axe2 && g.tools[Gear.Axe] == 2 && g.items[wood + 1] == 2, "硬木 " + g.items[wood + 1]);
        g.minute = 9 * 60;
        g.player.pos = World.HomeDoor + Vector2Int.down;
        g.player.selTool = Player.HandSlot;
        g.hud.OpenCraft();
        yield return Shot("合成表-工具");
        g.hud.Close();

        // ---- 夜间整理：印象摘要更新，原始记忆一条不少 ----
        int entriesBefore = g.memory.TotalEntries();
        g.minute = 19 * 60; g.Sleep();
        t0 = Time.realtimeSinceStartup;
        yield return WaitNight(120f);
        Check("夜间整理完成，原始记忆没有减少", !g.NightBusy() && g.memory.TotalEntries() == entriesBefore,
            "整理 " + g.memory.consolidations + " 次，记忆引用 " + entriesBefore + " → " + g.memory.TotalEntries() + "，用时 " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " 秒");
        for (int i = 0; i < g.npcs.Count; i++)
            Note("    " + g.npcs[i].name + "：好感 " + g.npcs[i].attitude.ToString("0.0") + "，记忆 " + g.npcs[i].entries.Count + " 条，印象：" + g.npcs[i].impression);
        g.hud.showMem = true;
        yield return Shot("记忆面板");
        g.hud.showMem = false;

        // ---- 线索：到日子了。说无关的话不触发；提起那件事才给 ----
        TalkTo(mei);
        int flowers0 = g.items[h1.item];
        yield return Say("今天天气真不错。");
        Check("说无关的话不会触发线索", g.items[h1.item] == flowers0 && h1.state == HookBook.Told, Last(1));
        float attH = mei.attitude;
        yield return Say("对了，上次你说院子里的花快开了，现在开了吗？");
        Check("到了日子再提起：拿到鲜花，小梅也记下了这件事", g.day >= h1.readyDay && g.items[h1.item] == flowers0 + h1.qty && h1.state == HookBook.Done && mei.attitude > attH,
            Last(2) + "    触发方式：" + g.hooks.lastMatch + "，好感 " + attH.ToString("0.0") + " → " + mei.attitude.ToString("0.0"));
        yield return Shot("线索-兑现");

        // ---- 夜间反思：让大模型提交一条新线索，代码校验 ----
        g.hud.Greet();
        g.crops[0] = Mathf.Max(g.crops[0], 1);
        g.hud.GiveGift(0);
        g.hud.Close();
        int prop0 = g.hooks.proposed, acc0 = g.hooks.accepted, cons0 = g.memory.consolidations;
        g.minute = 19 * 60; g.Sleep();
        t0 = Time.realtimeSinceStartup;
        yield return WaitNight(120f);
        Hook h2 = g.hooks.Active(mei.id);
        Check("夜间反思后小梅有了一条新线索（大模型提交，代码校验通过）", h2 != null && !h2.preset && g.hooks.accepted > acc0,
            "反思 " + (g.memory.consolidations - cons0) + " 次，大模型提交 " + (g.hooks.proposed - prop0) + " 条，通过 " + g.hooks.accepted + "，退回 " + g.hooks.rejected
            + (g.hooks.lastReject.Length > 0 ? "（" + g.hooks.lastReject + "）" : "") + "，用时 " + (Time.realtimeSinceStartup - t0).ToString("0.0") + " 秒");
        if (h2 != null)
        {
            Note("    新线索：" + g.hooks.Describe(h2) + "，等 " + h2.wait + " 天");
            TalkTo(mei);
            bool silent = h2.state == HookBook.Untold && log.Count == 1;
            string topic = h2.topics.Length > 0 ? h2.topics[h2.topics.Length - 1] : h2.tease;
            string chat = "最近" + topic + "怎么样？";
            yield return Say(chat);
            Check("新线索见面不说，聊到它的话题才说", silent && h2.state == HookBook.Told, "你：" + chat + " / " + Last(1) + "    触发方式：" + g.hooks.lastMatch);
            h2.readyDay = g.day;   // 测试里不再等，直接当作到了日子
            int it0 = g.items[h2.item];
            string ask = h2.keys.Length > 0 ? "上次你提到的" + h2.keys[0] + "，现在怎么样了？" : "你上次说「" + h2.tease + "」，现在怎么样了？";
            yield return Say(ask);
            Check("提起大模型生成的线索，拿到东西", g.items[h2.item] == it0 + h2.qty && h2.state == HookBook.Done,
                Last(3) + "    触发方式：" + g.hooks.lastMatch);
            yield return Shot("线索-大模型生成的");
            g.hud.Close();
        }
        yield return WaitNight(30f);

        // ---- 存档：睡了 4 觉，3 个存档位轮流覆盖 ----
        g.RefreshSlots();
        Check("睡了 4 觉：3 个存档位轮流用，最旧的被顶掉", g.slots[0].exists && g.slots[1].exists && g.slots[2].exists
            && g.slots[0].day == 4 && g.slots[1].day == 2 && g.slots[2].day == 3 && g.Newest() == 0,
            "存档 1、2、3 分别是第 " + (g.slots[0].day + 1) + "、" + (g.slots[1].day + 1) + "、" + (g.slots[2].day + 1) + " 天，最新的是存档 " + (g.Newest() + 1));

        // 手动存档：存的是此刻，包括钟点
        g.minute = 14 * 60 + 30;
        g.Write(1);
        g.RefreshSlots();
        Check("随时手动存档，存下当时的钟点", g.slots[1].day == g.day && Mathf.Abs(g.slots[1].minute - (14 * 60 + 30)) < 0.5f,
            "存档 2：第 " + (g.slots[1].day + 1) + " 天 " + Game.ClockOf(g.slots[1].minute));
        g.hud.OpenSaves();
        yield return Shot("存档界面");
        g.hud.Close();

        // ---- 读回旧存档，再读回最新的 ----
        int evCount = g.memory.events.Count, dayNow = g.day, moneyNow = g.money, hookCount = g.hooks.list.Count, flowersNow = g.items[0];
        float meiAtt = mei.attitude; int meiEntries = mei.entries.Count; string meiImp = mei.impression;
        int[] toolsNow = (int[])g.tools.Clone();
        g.Write(Game.QuitSlot);
        bool old = g.LoadSlot(2);
        Hook hOld = g.hooks.Active(mei.id);
        Check("读回第 4 天早上的存档：鲜花还没拿到，线索还在等", old && g.day == 3 && g.items[0] == 0 && hOld != null && hOld.preset && hOld.state == HookBook.Told,
            "第 " + (g.day + 1) + " 天，鲜花 " + g.items[0] + "，事件 " + g.memory.events.Count + " 件");
        bool manual = g.LoadSlot(1);
        Check("读回手动存档，钟点也回来了", manual && g.Clock == "14:30" && g.day == dayNow, "第 " + (g.day + 1) + " 天 " + g.Clock);
        bool loaded = g.LoadSlot(Game.QuitSlot);
        bool same = loaded && g.memory.events.Count == evCount && g.day == dayNow && g.money == moneyNow
            && mei.entries.Count == meiEntries && Mathf.Abs(mei.attitude - meiAtt) < 0.01f && mei.impression == meiImp
            && g.hooks.list.Count == hookCount && g.items[0] == flowersNow;
        bool gear = g.tools[Gear.Axe] == toolsNow[Gear.Axe] && g.tools[Gear.Rod] == toolsNow[Gear.Rod] && g.areas[0] && g.areas[1] && g.areas[2]
            && g.world.Walkable(tg.pos.x, tg.pos.y) && g.world.t[till.x, till.y] == Tile.Soil;
        Check("再读回最新进度，状态一致（含工具、场地、开垦的田）", same && gear,
            "same=" + same + " gear=" + g.tools[Gear.Axe] + "/" + toolsNow[Gear.Axe] + "," + g.tools[Gear.Rod] + "/" + toolsNow[Gear.Rod]
            + ",场地 " + g.areas[0] + g.areas[1] + g.areas[2] + ",门 " + g.world.Walkable(tg.pos.x, tg.pos.y) + "，天 " + g.day + "/" + dayNow + "，金币 " + g.money + "/" + moneyNow
            + "，鲜花 " + g.items[0] + "/" + flowersNow + "，印象相同 " + (mei.impression == meiImp) + "    事件 " + g.memory.events.Count + "/" + evCount + "，小梅记忆 " + mei.entries.Count + "/" + meiEntries + "，好感 " + mei.attitude.ToString("0.0") + "/" + meiAtt.ToString("0.0")
            + "，线索 " + g.hooks.list.Count + "/" + hookCount + "，斧头 " + g.tools[Gear.Axe] + "，鱼竿 " + g.tools[Gear.Rod] + "，开垦的田 " + g.world.t[till.x, till.y]);

        // ---- 大模型统计 ----
        Llm m = g.llm;
        int done = m.calls - m.fails;
        Note("");
        Note("大模型统计：调用 " + m.calls + " 次（对话 " + m.dialogueCalls + "，后台 " + m.backgroundCalls + "），失败 " + m.fails
            + "；延迟 平均 " + Llm.Avg(m.latencies).ToString("0.00") + " 秒，P50 " + Llm.Pct(m.latencies, 0.5f).ToString("0.00") + "，P95 " + Llm.Pct(m.latencies, 0.95f).ToString("0.00")
            + "；每次输入 " + (done > 0 ? m.promptTokens / done : 0) + " token，输出 " + (done > 0 ? m.outputTokens / done : 0) + " token"
            + "；生成速度 " + (m.evalSeconds > 0 ? (m.outputTokens / m.evalSeconds).ToString("0") : "0") + " token/s");
        int hu, ht, hd, he;
        g.hooks.Counts(out hu, out ht, out hd, out he);
        Note("话题词被筛掉 " + g.hooks.droppedTopics + " 个");
        Note("线索：还没透露 " + hu + "，等玩家来问 " + ht + "，已兑现 " + hd + "，过期 " + he + "；大模型提交 " + g.hooks.proposed + " 条，校验通过 " + g.hooks.accepted + "，退回 " + g.hooks.rejected);
        int shared, copied;
        g.memory.TextSizes(out shared, out copied);
        Note("记忆存储：事件 " + g.memory.events.Count + " 件，引用 " + g.memory.TotalEntries() + " 条，共享正文 " + shared + " 字，各存副本需 " + copied + " 字");
        yield return Shot("结束");

        Flush();
        Application.Quit();
    }

    void OnApplicationQuit() { Flush(); }
}
