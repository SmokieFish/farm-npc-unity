// 游戏入口和全局状态：时间、季节、金币、背包、工具、合成、存档。
// 不依赖场景和预制体：进入运行模式时由 Boot() 用代码搭出整个世界。
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class Cfg
{
    public const int W = 60, H = 32;            // 地图格数：村子 36×22，左边渔场，右边矿场，上面树场
    public const float MinutesPerSecond = 6f;   // 现实 1 秒 = 游戏 6 分钟，一天（06:00–24:00）约 3 分钟
    public const int DayStart = 6 * 60, DayEnd = 24 * 60;
    public const int SeasonDays = 7;            // 每季 7 天
    public const int CraftMinutes = 20;         // 做一份东西花的游戏时间
    public const int TileRows = 22;             // 镜头竖着能看到多少格
    public static readonly string[] SeasonNames = { "春", "夏", "秋", "冬" };
}

public class CropDef
{
    public string name; public int season, days, seed, sell; public Color color;
    public CropDef(string name, int season, int days, int seed, int sell, Color color)
    { this.name = name; this.season = season; this.days = days; this.seed = seed; this.sell = sell; this.color = color; }
}

public class DecoDef
{
    public string name; public int price, col, row;   // col、row：在城镇图集里的位置
    public DecoDef(string name, int price, int col, int row) { this.name = name; this.price = price; this.col = col; this.row = row; }
}

/// <summary>
/// 道具。kind 0 是材料：不能上架卖，用来合成。kind 1 是成品：用合成表做出来，可以上架卖。
/// kind 2 是鱼：可以上架，也可以直接卖给杂货店。
/// </summary>
public class ItemDef
{
    public string name; public int kind, sell; public Color color;
    public string tease; public string[] keys;   // 只有村民送的材料用：大模型离线时，村民用这句固定的话和这些关键词生成线索
    public ItemDef(string name, int kind, int sell, Color color, string tease = null, string[] keys = null)
    { this.name = name; this.kind = kind; this.sell = sell; this.color = color; this.tease = tease; this.keys = keys; }
}

/// <summary>合成表的一行。need 成对出现：货物编号、数量。货物编号见 Data.Gid。</summary>
public class RecipeDef
{
    public int item; public int[] need;
    public RecipeDef(int item, params int[] need) { this.item = item; this.need = need; }
}

public static class Data
{
    public static readonly CropDef[] Crops =
    {
        new CropDef("萝卜", 0, 2, 10, 25, new Color(0.95f, 0.95f, 0.90f)),
        new CropDef("土豆", 0, 3, 20, 55, new Color(0.80f, 0.65f, 0.40f)),
        new CropDef("番茄", 1, 3, 25, 65, new Color(0.90f, 0.20f, 0.15f)),
        new CropDef("玉米", 1, 4, 30, 90, new Color(0.98f, 0.85f, 0.20f)),
        new CropDef("茄子", 2, 3, 25, 70, new Color(0.50f, 0.20f, 0.60f)),
        new CropDef("甜瓜", 2, 4, 35, 110, new Color(0.95f, 0.55f, 0.10f)),
        new CropDef("草莓", 3, 3, 15, 45, new Color(0.75f, 0.90f, 0.70f)),
        new CropDef("冬麦", 3, 4, 20, 70, new Color(0.85f, 0.75f, 0.45f)),
    };

    public static readonly DecoDef[] Decos =
    {
        new DecoDef("花丛", 50, 2, 0),
        new DecoDef("篱笆", 80, 9, 6),
        new DecoDef("蜂箱", 150, 10, 7),
        new DecoDef("果树", 300, 3, 2),
    };

    // 道具编号。新道具只能往后加，否则旧存档里的数量会对错位置
    public const int Wood = 15, Ore = 19, FishItem = 23, HookItem = 27;

    public static readonly ItemDef[] Items =
    {
        // 0–5：村民送的材料
        new ItemDef("鲜花", 0, 30, new Color(0.96f, 0.45f, 0.65f), "我种的花过两天又要开一茬。", new[] { "鲜花", "花开", "开花", "的花" }),
        new ItemDef("蜂蜜", 0, 40, new Color(0.95f, 0.72f, 0.15f), "过两天又能割一回蜜。", new[] { "蜂蜜", "割蜜", "蜂箱" }),
        new ItemDef("鸡蛋", 0, 20, new Color(0.96f, 0.90f, 0.78f), "家里的鸡过两天又该下蛋了。", new[] { "鸡蛋", "下蛋" }),
        new ItemDef("面粉", 0, 20, new Color(0.92f, 0.92f, 0.95f), "过两天又要磨一批新面粉。", new[] { "面粉", "磨面" }),
        new ItemDef("木柴", 0, 15, new Color(0.55f, 0.38f, 0.22f), "过两天又要劈一堆柴。", new[] { "木柴", "劈柴", "柴火" }),
        new ItemDef("牛奶", 0, 25, new Color(0.80f, 0.90f, 1.00f), "过两天能挤到新鲜牛奶。", new[] { "牛奶", "挤奶" }),
        // 6–14：成品
        new ItemDef("腌萝卜", 1, 65, new Color(0.95f, 0.85f, 0.70f)),
        new ItemDef("烤土豆", 1, 95, new Color(0.75f, 0.55f, 0.30f)),
        new ItemDef("番茄炒蛋", 1, 115, new Color(0.95f, 0.45f, 0.25f)),
        new ItemDef("玉米饼", 1, 145, new Color(0.98f, 0.82f, 0.35f)),
        new ItemDef("烤茄子", 1, 115, new Color(0.55f, 0.30f, 0.60f)),
        new ItemDef("蜜渍甜瓜", 1, 195, new Color(0.98f, 0.65f, 0.25f)),
        new ItemDef("草莓牛奶", 1, 95, new Color(0.98f, 0.70f, 0.78f)),
        new ItemDef("蜂蜜面包", 1, 175, new Color(0.85f, 0.62f, 0.32f)),
        new ItemDef("花束", 1, 85, new Color(0.85f, 0.40f, 0.85f)),
        // 15–18：树场，1–4 级
        new ItemDef("木材", 0, 5, new Color(0.70f, 0.50f, 0.30f)),
        new ItemDef("硬木", 0, 12, new Color(0.80f, 0.60f, 0.35f)),
        new ItemDef("红木", 0, 25, new Color(0.75f, 0.35f, 0.25f)),
        new ItemDef("乌木", 0, 50, new Color(0.35f, 0.28f, 0.40f)),
        // 19–22：矿场，1–4 级
        new ItemDef("铜矿", 0, 8, new Color(0.86f, 0.50f, 0.25f)),
        new ItemDef("铁矿", 0, 18, new Color(0.55f, 0.32f, 0.28f)),
        new ItemDef("银矿", 0, 35, new Color(0.90f, 0.92f, 0.98f)),
        new ItemDef("金矿", 0, 80, new Color(1.00f, 0.84f, 0.20f)),
        // 23–26：渔场，1–4 级
        new ItemDef("鲫鱼", 2, 20, new Color(0.55f, 0.60f, 0.55f)),
        new ItemDef("鲤鱼", 2, 45, new Color(0.80f, 0.45f, 0.30f)),
        new ItemDef("鳜鱼", 2, 90, new Color(0.50f, 0.55f, 0.30f)),
        new ItemDef("金鲤", 2, 200, new Color(1.00f, 0.75f, 0.15f)),
        // 27：做鱼竿的零件
        new ItemDef("鱼钩", 0, 0, new Color(0.86f, 0.55f, 0.30f)),
    };

    // 货物编号：前 8 个是作物，后面接着是道具。摊位、送礼、合成都用这个编号。
    public static int Goods { get { return Crops.Length + Items.Length; } }
    public static int Gid(int item) { return Crops.Length + item; }
    public static bool IsCrop(int gid) { return gid < Crops.Length; }
    public static string GoodName(int gid) { return gid < Crops.Length ? Crops[gid].name : Items[gid - Crops.Length].name; }
    public static int GoodPrice(int gid) { return gid < Crops.Length ? Crops[gid].sell : Items[gid - Crops.Length].sell; }
    /// <summary>能不能上架：作物、成品、鱼可以，材料不行。</summary>
    public static bool Sellable(int gid) { return gid < Crops.Length || Items[gid - Crops.Length].kind != 0; }
    public static bool IsFish(int gid) { return gid >= Crops.Length && Items[gid - Crops.Length].kind == 2; }
    /// <summary>量词：作物一个，鱼一条，其他一份。</summary>
    public static string Unit(int gid) { return IsCrop(gid) ? "个" : IsFish(gid) ? "条" : "份"; }

    /// <summary>按名字找货物编号，找不到返回 -1。</summary>
    public static int Find(string name)
    {
        for (int i = 0; i < Goods; i++) if (GoodName(i) == name) return i;
        return -1;
    }

    // 合成表是写死的，不让大模型改：成品的卖价都略高于原料之和，多出来的是手工的钱。
    public static readonly RecipeDef[] Recipes =
    {
        new RecipeDef(6, 0, 2),                          // 腌萝卜 = 萝卜×2
        new RecipeDef(7, 1, 1, Gid(4), 1),               // 烤土豆 = 土豆 + 木柴
        new RecipeDef(8, 2, 1, Gid(2), 1),               // 番茄炒蛋 = 番茄 + 鸡蛋
        new RecipeDef(9, 3, 1, Gid(3), 1),               // 玉米饼 = 玉米 + 面粉
        new RecipeDef(10, 4, 1, Gid(4), 1),              // 烤茄子 = 茄子 + 木柴
        new RecipeDef(11, 5, 1, Gid(1), 1),              // 蜜渍甜瓜 = 甜瓜 + 蜂蜜
        new RecipeDef(12, 6, 1, Gid(5), 1),              // 草莓牛奶 = 草莓 + 牛奶
        new RecipeDef(13, 7, 1, Gid(3), 1, Gid(1), 1),   // 蜂蜜面包 = 冬麦 + 面粉 + 蜂蜜
        new RecipeDef(14, Gid(0), 2),                    // 花束 = 鲜花×2
        new RecipeDef(HookItem, Gid(Ore), 2),            // 鱼钩 = 铜矿×2
    };
}

/// <summary>键盘状态。由 Hud.OnGUI 里的 IMGUI 事件填充，新旧输入系统下都能用。</summary>
public static class Keys
{
    public static readonly HashSet<KeyCode> held = new HashSet<KeyCode>();
    public static readonly HashSet<KeyCode> down = new HashSet<KeyCode>();
    public static bool Held(KeyCode k) { return held.Contains(k); }
    public static bool Down(KeyCode k) { return down.Contains(k); }
}

[System.Serializable]
public class NpcSave
{
    public int x, y; public float want, social; public string impression;
    public bool greetedToday, discountToday, soldToday, giftedToday;
    public int giftsToday, talkGainToday;
    public List<MemoryEntry> entries = new List<MemoryEntry>();
}

[System.Serializable]
public class SaveData
{
    public int version;            // 1（或缺省）：只有作物；2：加了道具和线索；3：地图扩大，加了工具和场地
    public long stamp;             // 存档时刻，用来判断哪个存档最新、哪个最旧
    public string savedAt;
    public int day, money, harvested, selSeed, selTool, nextEventId, nextHookId; public float minute, stallMult, px, py;
    public int[] seeds, crops, decos, stall, items, itemStall, tools, nodeReady;
    public bool[] areas;
    public bool axeOffered;
    public List<int> tilled = new List<int>();
    public Plot[] plots;
    public List<GameEvent> events = new List<GameEvent>();
    public List<NpcSave> npcs = new List<NpcSave>();
    public List<Hook> hooks = new List<Hook>();
}

/// <summary>存档列表里的一行。</summary>
public class SlotInfo
{
    public bool exists; public int day, money; public float minute; public long stamp; public string savedAt = "";
}

public class Game : MonoBehaviour
{
    public static Game I;
    public const int SaveVersion = 3;
    public const int NightSlots = 3;   // 睡觉时轮流覆盖的存档位
    public const int QuitSlot = 3;     // 退出游戏时单独存的一份，不参加轮换
    const int OldW = 36, OldH = 22;    // 版本 3 之前的地图大小

    public int day, money, harvested;
    public float minute;
    public int[] seeds, crops, decos, stall, items, itemStall;
    public int[] tools = new int[Gear.Count];   // 每种工具的等级，0 表示没有
    public bool[] areas = new bool[3];          // 树场、矿场、渔场开放了没有
    public int[] nodeReady;                     // 每棵树、每块石头哪天能再采
    public bool axeOffered;                     // 老周的店里上架斧头了没有
    public float stallMult = 1f;
    public int epoch;                  // 每次读档或新开游戏加一。还在路上的大模型回复靠它判断自己是不是过期了

    public World world; public Farm farm; public Player player;
    public List<Npc> npcs = new List<Npc>();
    public Memory memory; public HookBook hooks; public Llm llm; public Hud hud; public Camera cam;
    public float npcMs, fps = 60f;
    public readonly SlotInfo[] slots = new SlotInfo[NightSlots + 1];
    public int lastNightSlot = -1;

    string saveDir, savePrefix;
    long lastStamp;
    bool nightPending;                 // 夜间整理还没做完，做完后要把同一个存档位补存一次
    float gossipTimer;
    readonly List<GameObject> decoObjs = new List<GameObject>();
    readonly Dictionary<int, float> lastGossip = new Dictionary<int, float>();

    static readonly Vector2Int[] DecoSlots =
    {
        World.V(2, 15), World.V(3, 15), World.V(7, 15), World.V(8, 16),
        World.V(2, 16), World.V(2, 17), World.V(2, 18), World.V(2, 19),
        World.V(8, 17), World.V(8, 18), World.V(8, 19), World.V(2, 20),
        World.V(3, 20), World.V(4, 20), World.V(5, 20), World.V(6, 20),
    };

    public int Season { get { return (day / Cfg.SeasonDays) % 4; } }
    public float AbsMin { get { return day * 1440f + minute; } }
    public int Hour { get { return (int)(minute / 60f); } }
    public string Clock { get { return string.Format("{0:00}:{1:00}", Hour, (int)minute % 60); } }
    public static string ClockOf(float m) { return string.Format("{0:00}:{1:00}", (int)(m / 60f), (int)m % 60); }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (I != null) return;
        new GameObject("Game").AddComponent<Game>();
    }

    void Awake()
    {
        I = this;
        bool smoke = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-smoketest") >= 0;   // 自动测试用单独的存档
        bool testSave = smoke || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-testsave") >= 0;
        saveDir = Application.persistentDataPath;
        savePrefix = testSave ? "smoke-" : "";
        Application.targetFrameRate = 60;
        Application.runInBackground = true;
        Art.Init();

        cam = Camera.main;
        if (cam == null)
        {
            var cg = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = cg.AddComponent<Camera>();
        }
        cam.orthographic = true;
        cam.transform.position = new Vector3(0, 0, -10);
        cam.transform.rotation = Quaternion.identity;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.16f, 0.22f, 0.16f);

        world = new World();
        world.Build(transform);
        nodeReady = new int[world.nodes.Count];
        farm = new Farm(world, transform);
        player = new Player(transform);
        npcs = Npc.CreateAll(transform);
        memory = new Memory();
        hooks = new HookBook();
        llm = gameObject.AddComponent<Llm>();
        hud = gameObject.AddComponent<Hud>();

        if (!LoadNewest()) NewGame();
        if (smoke) gameObject.AddComponent<SmokeTest>();
    }

    void OnDestroy() { if (I == this) I = null; }
    void OnApplicationQuit() { Write(QuitSlot); }
    void OnApplicationFocus(bool focus) { if (!focus) { Keys.held.Clear(); Keys.down.Clear(); } }

    void Update()
    {
        float dt = Time.deltaTime;
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-5f), 0.05f);

        if (!hud.Modal)   // 打开对话、商店、摊位界面时，游戏时间暂停
        {
            minute += dt * Cfg.MinutesPerSecond;
            player.Update(dt);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < npcs.Count; i++) npcs[i].Update(dt);
            gossipTimer += dt;
            if (gossipTimer > 0.5f) { gossipTimer = 0; CheckGossip(); }
            sw.Stop();
            npcMs = Mathf.Lerp(npcMs, (float)sw.Elapsed.TotalMilliseconds, 0.05f);

            if (minute >= Cfg.DayEnd)
            {
                Say("太晚了，你回到家倒头就睡");
                player.pos = World.HomeDoor + Vector2Int.down;
                NewDay();
            }
        }

        // 夜间整理是后台的大模型调用，睡觉那一刻还没出结果。等它做完，把印象和新线索补存进同一个存档位
        if (nightPending && !NightBusy())
        {
            nightPending = false;
            if (lastNightSlot >= 0) Write(lastNightSlot);
        }

        player.Sync();
        for (int i = 0; i < npcs.Count; i++) npcs[i].Sync();
        FollowCamera();
        Keys.down.Clear();
    }

    /// <summary>镜头跟着玩家走，但不移出地图。一格正好占整数个屏幕像素，像素图才不会糊。</summary>
    void FollowCamera()
    {
        cam.rect = new Rect(0f, 0f, 1f - hud.SideFrac, 1f);   // 性能栏打开时，地图让到左边
        float raw = cam.pixelHeight / (float)Cfg.TileRows;
        int tilePx = raw >= 16f ? Mathf.FloorToInt(raw / 16f) * 16 : Mathf.Max(1, Mathf.FloorToInt(raw));   // 尽量取 16 的整数倍
        float halfH = cam.pixelHeight / (2f * tilePx), halfW = cam.pixelWidth / (2f * tilePx);
        cam.orthographicSize = halfH;
        Vector3 p = World.ToWorld(player.pos.x, player.pos.y);
        float x = halfW * 2f >= Cfg.W ? 0f : Mathf.Clamp(p.x, -Cfg.W / 2f + halfW, Cfg.W / 2f - halfW);
        float y = halfH * 2f >= Cfg.H ? 0f : Mathf.Clamp(p.y, -Cfg.H / 2f + halfH, Cfg.H / 2f - halfH);
        x = Mathf.Round(x * tilePx) / tilePx;
        y = Mathf.Round(y * tilePx) / tilePx;
        cam.transform.position = new Vector3(x, y, -10f);
    }

    public bool NightBusy()
    {
        for (int i = 0; i < npcs.Count; i++) if (npcs[i].consolidating) return true;
        return false;
    }

    /// <summary>两个醒着的 NPC 走到一起就闲聊，顺便互相转告关于玩家的事。</summary>
    void CheckGossip()
    {
        for (int i = 0; i < npcs.Count; i++)
            for (int j = i + 1; j < npcs.Count; j++)
            {
                Npc a = npcs[i], b = npcs[j];
                if (a.talking || b.talking || a.Asleep || b.Asleep) continue;
                if (Vector2.Distance(a.fpos, b.fpos) > 1.6f) continue;
                int key = i * 100 + j;
                float last;
                if (lastGossip.TryGetValue(key, out last) && AbsMin - last < 90f) continue;
                lastGossip[key] = AbsMin;
                memory.Gossip(a, b);
                a.social = 0; b.social = 0;
            }
    }

    public void Say(string msg) { if (hud != null) hud.Toast(msg); }

    // ---------------- 背包和摊位：作物和道具统一用货物编号 ----------------

    public int Bag(int gid) { int nc = Data.Crops.Length; return gid < nc ? crops[gid] : items[gid - nc]; }
    public void BagAdd(int gid, int d) { int nc = Data.Crops.Length; if (gid < nc) crops[gid] += d; else items[gid - nc] += d; }
    public int OnStall(int gid) { int nc = Data.Crops.Length; return gid < nc ? stall[gid] : itemStall[gid - nc]; }
    public void StallAdd(int gid, int d) { int nc = Data.Crops.Length; if (gid < nc) stall[gid] += d; else itemStall[gid - nc] += d; }

    public int StallCount()
    {
        int n = 0;
        for (int i = 0; i < stall.Length; i++) n += stall[i];
        for (int i = 0; i < itemStall.Length; i++) n += itemStall[i];
        return n;
    }

    static bool Enough(int[] need)
    {
        for (int k = 0; k + 1 < need.Length; k += 2) if (I.Bag(need[k]) < need[k + 1]) return false;
        return true;
    }

    static void Spend(int[] need) { for (int k = 0; k + 1 < need.Length; k += 2) I.BagAdd(need[k], -need[k + 1]); }

    public bool CanCraft(RecipeDef r) { return Enough(r.need); }

    /// <summary>按合成表做一份东西。原料不够就什么都不做。</summary>
    public bool Craft(int recipe)
    {
        RecipeDef r = Data.Recipes[recipe];
        if (!CanCraft(r)) { Say("原料不够"); return false; }
        Spend(r.need);
        items[r.item]++;
        minute += Cfg.CraftMinutes;
        Say("做好了一份" + Data.Items[r.item].name + "，花了 " + Cfg.CraftMinutes + " 分钟");
        return true;
    }

    public bool CanCraftTool(ToolRecipe r) { return tools[r.kind] == r.level - 1 && Enough(r.need); }

    /// <summary>做出或者升级一件工具。升级时旧的那件算作原料用掉了。</summary>
    public bool CraftTool(ToolRecipe r)
    {
        if (tools[r.kind] != r.level - 1) { Say(r.level == 1 ? "这件已经有了" : "要先有" + Gear.Names[r.kind][r.level - 1]); return false; }
        if (!Enough(r.need)) { Say("材料不够"); return false; }
        Spend(r.need);
        tools[r.kind] = r.level;
        minute += Cfg.CraftMinutes;
        Say("做好了" + Gear.Names[r.kind][r.level] + "：" + Gear.Use(r.kind, r.level));
        return true;
    }

    /// <summary>在杂货店买 1 级工具。</summary>
    public bool BuyTool(int kind)
    {
        int price = Mathf.Max(1, Mathf.RoundToInt(Gear.ShopPrice[kind] * ShopFactor()));
        if (tools[kind] > 0) { Say("已经有" + Gear.KindName[kind] + "了"); return false; }
        if (kind == Gear.Axe && !axeOffered) { Say("老周没说过卖斧头"); return false; }
        if (money < price) { Say("金币不够"); return false; }
        money -= price;
        tools[kind] = 1;
        Say("买了" + Gear.Names[kind][1] + "：" + Gear.Use(kind, 1));
        return true;
    }

    /// <summary>花钱开放一个场地。</summary>
    public bool OpenArea(int area)
    {
        if (areas[area]) return true;
        int price = World.AreaPrices[area];
        if (money < price) { Say("开放" + World.AreaNames[area] + "要 " + price + " 金币，钱不够"); return false; }
        money -= price;
        areas[area] = true;
        world.SetGate(area, true);
        Say(World.AreaNames[area] + "开放了");
        return true;
    }

    /// <summary>把鱼直接卖给杂货店，八折。</summary>
    public bool SellToShop(int gid, int qty)
    {
        qty = Mathf.Min(qty, Bag(gid));
        if (qty <= 0 || !Data.IsFish(gid)) return false;
        int pay = ShopBuyPrice(gid) * qty;
        BagAdd(gid, -qty);
        money += pay;
        Say("卖给老周 " + qty + " 条" + Data.GoodName(gid) + "，收入 " + pay + " 金币");
        return true;
    }

    public int ShopBuyPrice(int gid) { return Mathf.Max(1, Mathf.RoundToInt(Data.GoodPrice(gid) * 0.8f)); }

    /// <summary>杂货店价格系数：老周对玩家的好感越高越便宜，答应优惠时再减一成。</summary>
    public float ShopFactor()
    {
        Npc keeper = npcs[0];
        float f = 1f - Mathf.Clamp(keeper.attitude, -50f, 50f) / 250f;
        if (keeper.discountToday) f -= 0.1f;
        return f;
    }

    /// <summary>睡觉：什么时候都能睡，睡醒是第二天早上 6 点，并自动存档。</summary>
    public void Sleep()
    {
        Say("你睡了一觉，已自动存档");
        NewDay();
    }

    void NewDay()
    {
        farm.NightGrow();
        int oldSeason = Season;
        day++;
        minute = Cfg.DayStart;
        if (Season != oldSeason)
        {
            int lost = farm.Wither(Season);
            Say(Cfg.SeasonNames[Season] + "天到了" + (lost > 0 ? "，有 " + lost + " 块地里的过季作物枯萎了" : ""));
        }
        farm.RefreshAll();
        RefreshNodes();
        for (int i = 0; i < npcs.Count; i++) npcs[i].NewDay();
        lastGossip.Clear();
        hooks.NewDay();
        memory.Consolidate();   // 夜里整理记忆：原始记忆保留，只更新「印象」摘要；顺便让大模型提一条新线索
        SaveNight();
    }

    void RefreshNodes()
    {
        for (int i = 0; i < world.nodes.Count; i++) world.ShowNode(i, day >= nodeReady[i]);
    }

    void ApplyAreas()
    {
        for (int i = 0; i < areas.Length; i++) world.SetGate(i, areas[i]);
    }

    public void RefreshDecos()
    {
        for (int i = 0; i < decoObjs.Count; i++) Destroy(decoObjs[i]);
        decoObjs.Clear();
        int slot = 0;
        for (int d = 0; d < decos.Length; d++)
            for (int k = 0; k < decos[d] && slot < DecoSlots.Length; k++, slot++)
            {
                Vector2Int p = DecoSlots[slot];
                var sr = Art.Make("Deco", Art.Town(Data.Decos[d].col, Data.Decos[d].row), Color.white, World.ToWorld(p.x, p.y), 1f, 3, transform);
                decoObjs.Add(sr.gameObject);
            }
    }

    public void NewGame()
    {
        epoch++;
        nightPending = false;
        day = 0; minute = Cfg.DayStart; money = 100; harvested = 0; stallMult = 1f;
        seeds = new int[Data.Crops.Length];
        crops = new int[Data.Crops.Length];
        stall = new int[Data.Crops.Length];
        decos = new int[Data.Decos.Length];
        items = new int[Data.Items.Length];
        itemStall = new int[Data.Items.Length];
        tools = new int[Gear.Count];
        areas = new bool[3];
        nodeReady = new int[world.nodes.Count];
        axeOffered = false;
        seeds[0] = 5;
        world.ClearTilled();
        farm.Clear();
        ApplyAreas();
        RefreshNodes();
        player.pos = World.HomeDoor + Vector2Int.down;
        player.selSeed = 0;
        player.selTool = Player.HandSlot;
        memory.Clear();
        for (int i = 0; i < npcs.Count; i++) npcs[i].Reset();
        hooks.Clear();
        hooks.AddPresets();
        lastGossip.Clear();
        RefreshDecos();
    }

    // ---------------- 存档 ----------------
    // 睡觉时自动存档，3 个存档位轮流用：先填空位，都满了就覆盖最旧的那个。
    // 也可以在存档界面（F3）随时存到任意一个位置，存的是当下的时刻。
    // 退出游戏时另存一份（QuitSlot），不参加轮换，所以中途退出不会丢掉当天的进度。

    public string SlotPath(int i)
    {
        return Path.Combine(saveDir, savePrefix + (i == QuitSlot ? "save.json" : "slot" + (i + 1) + ".json"));
    }

    public void RefreshSlots()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            var info = new SlotInfo();
            try
            {
                string p = SlotPath(i);
                if (File.Exists(p))
                {
                    var s = JsonUtility.FromJson<SaveData>(File.ReadAllText(p));
                    if (s != null && s.seeds != null)
                    {
                        System.DateTime mt = File.GetLastWriteTime(p);
                        info.exists = true; info.day = s.day; info.money = s.money; info.minute = s.minute;
                        info.stamp = s.stamp > 0 ? s.stamp : mt.ToUniversalTime().Ticks;   // 旧存档没有时间戳，用文件修改时间
                        info.savedAt = string.IsNullOrEmpty(s.savedAt) ? mt.ToString("MM-dd HH:mm") : s.savedAt;
                    }
                }
            }
            catch (System.Exception) { info = new SlotInfo(); }
            slots[i] = info;
            if (info.exists && info.stamp > lastStamp) lastStamp = info.stamp;
        }
    }

    /// <summary>最新的存档位，没有存档时返回 -1。</summary>
    public int Newest()
    {
        int best = -1;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] != null && slots[i].exists && (best < 0 || slots[i].stamp > slots[best].stamp)) best = i;
        return best;
    }

    /// <summary>启动时用：从最新的存档开始试，读不出来就试下一个。</summary>
    bool LoadNewest()
    {
        RefreshSlots();
        var order = new List<int>();
        for (int i = 0; i < slots.Length; i++) if (slots[i].exists) order.Add(i);
        order.Sort((a, b) => slots[b].stamp.CompareTo(slots[a].stamp));
        for (int i = 0; i < order.Count; i++) if (LoadSlot(order[i])) return true;
        return false;
    }

    void SaveNight()
    {
        RefreshSlots();
        int slot = 0;
        for (int i = 0; i < NightSlots; i++)
        {
            if (!slots[i].exists) { slot = i; break; }
            if (slots[i].stamp < slots[slot].stamp) slot = i;
        }
        lastNightSlot = slot;
        Write(slot);
        nightPending = NightBusy();
    }

    /// <summary>把当前状态写进一个存档位。先写临时文件再替换，写到一半断电也不会留下半个存档。</summary>
    public bool Write(int slot)
    {
        try
        {
            lastStamp = System.Math.Max(System.DateTime.UtcNow.Ticks, lastStamp + 1);
            var s = new SaveData
            {
                version = SaveVersion, stamp = lastStamp, savedAt = System.DateTime.Now.ToString("MM-dd HH:mm"),
                day = day, minute = minute, money = money, harvested = harvested, stallMult = stallMult,
                seeds = seeds, crops = crops, decos = decos, stall = stall, items = items, itemStall = itemStall, plots = farm.plots,
                tools = tools, areas = areas, nodeReady = nodeReady, axeOffered = axeOffered, tilled = world.Tilled(),
                selSeed = player.selSeed, selTool = player.selTool, px = player.pos.x, py = player.pos.y,
                nextEventId = memory.nextId, events = memory.events,
                nextHookId = hooks.nextId, hooks = hooks.list,
            };
            for (int i = 0; i < npcs.Count; i++)
            {
                Npc n = npcs[i];
                s.npcs.Add(new NpcSave
                {
                    x = n.tile.x, y = n.tile.y, want = n.want, social = n.social, impression = n.impression, entries = n.entries,
                    greetedToday = n.greetedToday, discountToday = n.discountToday, soldToday = n.soldToday, giftedToday = n.giftedToday,
                    giftsToday = n.giftsToday, talkGainToday = n.talkGainToday,
                });
            }
            string path = SlotPath(slot), tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(s));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            RefreshSlots();
            return true;
        }
        catch (System.Exception e) { Debug.LogWarning("存档失败：" + e.Message); return false; }
    }

    public bool LoadSlot(int slot)
    {
        try
        {
            string path = SlotPath(slot);
            if (!File.Exists(path)) return false;
            var s = JsonUtility.FromJson<SaveData>(File.ReadAllText(path));
            int nc = Data.Crops.Length, ni = Data.Items.Length;
            if (s == null || s.seeds == null || s.seeds.Length != nc || s.crops == null || s.crops.Length != nc
                || s.stall == null || s.stall.Length != nc || s.decos == null || s.decos.Length != Data.Decos.Length
                || s.plots == null || s.npcs == null || s.npcs.Count != npcs.Count)
                return false;
            if (s.version < 3) Migrate(s);   // 旧地图上的坐标整体右移，田地数组换成新地图的大小
            if (s.plots.Length != Cfg.W * Cfg.H) return false;

            epoch++;
            nightPending = false;
            if (hud != null) hud.Close();
            day = s.day; minute = Mathf.Clamp(s.minute, Cfg.DayStart, Cfg.DayEnd - 1); money = s.money; harvested = s.harvested;
            stallMult = s.stallMult <= 0 ? 1f : s.stallMult;
            seeds = s.seeds; crops = s.crops; decos = s.decos; stall = s.stall;
            // 旧存档没有道具和工具，补成空的；以后种类变多时也按新长度补齐
            items = Fit(s.items, ni);
            itemStall = Fit(s.itemStall, ni);
            tools = Fit(s.tools, Gear.Count);
            for (int i = 0; i < Gear.Count; i++) tools[i] = Mathf.Clamp(tools[i], 0, Gear.Max(i));
            areas = new bool[3];
            if (s.areas != null) for (int i = 0; i < 3 && i < s.areas.Length; i++) areas[i] = s.areas[i];
            nodeReady = Fit(s.nodeReady, world.nodes.Count);
            axeOffered = s.axeOffered;

            world.ClearTilled();
            if (s.tilled != null)
                for (int i = 0; i < s.tilled.Count; i++)
                {
                    int x = s.tilled[i] % Cfg.W, y = s.tilled[i] / Cfg.W;
                    if (world.CanTill(x, y)) { world.Till(x, y); farm.AddSoil(x, y); }
                }
            farm.plots = s.plots;
            for (int i = 0; i < farm.plots.Length; i++) if (farm.plots[i] == null) farm.plots[i] = new Plot();
            farm.RefreshAll();
            ApplyAreas();
            RefreshNodes();
            player.pos = new Vector2(s.px, s.py);
            if (!world.Walkable(Mathf.RoundToInt(s.px), Mathf.RoundToInt(s.py))) player.pos = World.HomeDoor + Vector2Int.down;
            player.selSeed = Mathf.Clamp(s.selSeed, 0, nc - 1);
            player.selTool = Mathf.Clamp(s.selTool, 0, Player.Slots - 1);

            memory.Clear();
            memory.Load(s.events, s.nextEventId);
            for (int i = 0; i < npcs.Count; i++) npcs[i].LoadFrom(s.npcs[i]);
            hooks.Load(s.hooks, s.nextHookId);
            if (s.version < 2) hooks.AddPresets();   // 版本 1 的存档里没有线索，补上开局预设的那几条
            lastGossip.Clear();
            RefreshDecos();
            return true;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("读档失败：" + e.Message);
            return false;
        }
    }

    /// <summary>版本 3 之前地图只有村子（36×22）。村子现在右移了 World.OX 格，坐标跟着移。</summary>
    static void Migrate(SaveData s)
    {
        if (s.plots.Length == OldW * OldH)
        {
            var p = new Plot[Cfg.W * Cfg.H];
            for (int i = 0; i < s.plots.Length; i++)
            {
                int x = i % OldW, y = i / OldW;
                p[(x + World.OX) + y * Cfg.W] = s.plots[i];
            }
            s.plots = p;
        }
        s.px += World.OX;
        for (int i = 0; i < s.npcs.Count; i++) s.npcs[i].x += World.OX;
        s.tilled = new List<int>();
    }

    static int[] Fit(int[] a, int n)
    {
        var r = new int[n];
        if (a != null) for (int i = 0; i < n && i < a.Length; i++) r[i] = a[i];
        return r;
    }

    /// <summary>自动测试用：删掉所有存档位，重新开始。</summary>
    public void ResetSave()
    {
        for (int i = 0; i < slots.Length; i++)
        {
            try { string p = SlotPath(i); if (File.Exists(p)) File.Delete(p); } catch (System.Exception) { }
        }
        lastNightSlot = -1;
        RefreshSlots();
        NewGame();
        Say("已重置存档");
    }
}
