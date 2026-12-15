// 玩家：WASD 移动，E 用手上的东西（种地、浇水、开垦、砍树、挖矿、钓鱼，摊位旁摆摊，家门口睡觉），
// 1–6 换工具栏里的工具，Q 换种子，空格和 NPC 说话，C 打开合成表。
using UnityEngine;

public class Player
{
    public const int HandSlot = 0, Slots = 6;    // 工具栏：0 手（种子），1 浇水壶，2 锄头，3 斧头，4 镐，5 鱼竿
    public Vector2 pos;     // 以格为单位，整数是格子中心
    public int selSeed, selTool;
    public Vector2Int facing = Vector2Int.down;
    readonly SpriteRenderer sr;
    Vector2 lastPos;
    float sleepAsk = -10f;

    public Player(Transform parent)
    {
        sr = Art.Make("Player", Art.Character(new Color(0.55f, 0.33f, 0.16f), new Color(0.22f, 0.48f, 0.95f), new Color(0.25f, 0.25f, 0.38f), 0), Color.white, Vector3.zero, 1f, 10, parent);
    }

    public Vector2Int Tile { get { return new Vector2Int(Mathf.RoundToInt(pos.x), Mathf.RoundToInt(pos.y)); } }

    /// <summary>工具栏第 slot 格对应的工具种类；手返回 -1。</summary>
    public static int KindOf(int slot) { return slot - 1; }

    bool Free(float x, float y)
    {
        const float r = 0.3f;
        World w = Game.I.world;
        return w.Walkable(Mathf.RoundToInt(x - r), Mathf.RoundToInt(y - r)) && w.Walkable(Mathf.RoundToInt(x + r), Mathf.RoundToInt(y - r))
            && w.Walkable(Mathf.RoundToInt(x - r), Mathf.RoundToInt(y + r)) && w.Walkable(Mathf.RoundToInt(x + r), Mathf.RoundToInt(y + r));
    }

    public void Update(float dt)
    {
        Vector2 d = Vector2.zero;
        if (Keys.Held(KeyCode.W) || Keys.Held(KeyCode.UpArrow)) d.y += 1;
        if (Keys.Held(KeyCode.S) || Keys.Held(KeyCode.DownArrow)) d.y -= 1;
        if (Keys.Held(KeyCode.A) || Keys.Held(KeyCode.LeftArrow)) d.x -= 1;
        if (Keys.Held(KeyCode.D) || Keys.Held(KeyCode.RightArrow)) d.x += 1;
        if (d != Vector2.zero)
        {
            facing = Mathf.Abs(d.x) > Mathf.Abs(d.y) ? new Vector2Int((int)Mathf.Sign(d.x), 0) : new Vector2Int(0, (int)Mathf.Sign(d.y));
            d.Normalize();
            Vector2 np = pos + d * 5.5f * dt;
            if (Free(np.x, pos.y)) pos.x = np.x;
            if (Free(pos.x, np.y)) pos.y = np.y;
        }

        for (int i = 0; i < Slots; i++) if (Keys.Down(KeyCode.Alpha1 + i) || Keys.Down(KeyCode.Keypad1 + i)) Select(i);
        if (Keys.Down(KeyCode.Q)) NextSeed();
        if (Keys.Down(KeyCode.E)) Act();
        if (Keys.Down(KeyCode.Space)) TalkToNearest();
        if (Keys.Down(KeyCode.C)) Game.I.hud.OpenCraft();
    }

    public void Select(int slot)
    {
        Game g = Game.I;
        selTool = slot;
        if (slot == HandSlot) { g.Say("手：种地、收获、一次浇一格"); return; }
        int k = KindOf(slot);
        g.Say(g.tools[k] > 0 ? Gear.Name(k, g.tools[k]) + "：" + Gear.Use(k, g.tools[k]) : "还没有" + Gear.KindName[k]);
    }

    void NextSeed()
    {
        Game g = Game.I;
        int n = g.seeds.Length;
        for (int k = 1; k <= n; k++)
        {
            int i = (selSeed + k) % n;
            if (g.seeds[i] > 0) { selSeed = i; g.Say("手持种子：" + Data.Crops[i].name); return; }
        }
        g.Say("背包里没有种子");
    }

    /// <summary>按 E。摊位、家门口、场地的门优先；其他情况看手上拿的是什么。</summary>
    public void Act()
    {
        Game g = Game.I;
        if (Vector2.Distance(pos, World.StallTile) < 1.7f) { g.hud.OpenStall(); return; }
        if (Vector2.Distance(pos, World.HomeDoor) < 1.1f) { AskSleep(); return; }
        for (int i = 0; i < g.world.gates.Length; i++)
            if (!g.areas[i] && Vector2.Distance(pos, g.world.gates[i].pos) < 1.6f) { g.hud.OpenGate(i); return; }

        switch (selTool)
        {
            case 1: Water(); return;
            case 2: Till(); return;
            case 3: Gather(0); return;
            case 4: Gather(1); return;
            case 5: Fish(); return;
        }
        Vector2Int t = Tile;
        if (g.world.t[t.x, t.y] == global::Tile.Soil) { g.farm.Interact(t.x, t.y); return; }

        // 空手站在树、石头、水边：有对应的工具就自动换上
        int node = g.world.NearNode(pos + (Vector2)facing * 0.3f, 1.6f, -1);
        if (node >= 0)
        {
            int kind = g.world.nodes[node].kind == 0 ? Gear.Axe : Gear.Pick;
            if (g.tools[kind] > 0) { selTool = kind + 1; Gather(g.world.nodes[node].kind); }
            else g.Say("要用" + Gear.KindName[kind] + "。" + (kind == Gear.Axe ? "跟老周说说你想砍树，他店里有斧头" : "木镐用 5 份木材就能做，按 C 看合成表"));
            return;
        }
        if (g.world.NearWater(pos, 1.6f))
        {
            if (g.tools[Gear.Rod] > 0) { selTool = Gear.Rod + 1; Fish(); }
            else g.Say("要用鱼竿。木材 + 鱼钩可以做，按 C 看合成表");
            return;
        }
        g.Say("这里没什么可做的。田里按 E 种地，摊位旁按 E 摆摊，家门口按 E 睡觉（睡觉时自动存档）");
    }

    void AskSleep()
    {
        Game g = Game.I;
        if (g.Hour >= 18 || Time.unscaledTime - sleepAsk < 4f) { sleepAsk = -10f; g.Sleep(); return; }
        sleepAsk = Time.unscaledTime;
        g.Say("现在才 " + g.Clock + "，再按一次 E 就睡到明天早上（会自动存档）");
    }

    /// <summary>浇水壶：从脚下或面前那块田开始，朝面向的方向浇一排（6 格的是两排）。</summary>
    void Water()
    {
        Game g = Game.I;
        int lv = g.tools[Gear.Can];
        if (lv <= 0) { g.Say("还没有浇水壶，杂货店有卖。空手（按 1）也能一格一格浇"); return; }
        Vector2Int start = Tile;
        if (g.world.t[start.x, start.y] != global::Tile.Soil) start += facing;
        if (!g.world.InBounds(start.x, start.y) || g.world.t[start.x, start.y] != global::Tile.Soil) { g.Say("面前没有田"); return; }
        int n = Gear.CanTiles[lv], len = Mathf.Min(n, 3), rows = n > 3 ? 2 : 1;
        Vector2Int side = new Vector2Int(facing.y, facing.x);   // 和面向垂直的方向
        int watered = 0;
        for (int r = 0; r < rows; r++)
            for (int k = 0; k < len; k++)
            {
                Vector2Int p = start + facing * k + side * r;
                if (g.farm.Water(p.x, p.y)) watered++;
            }
        g.Say(watered > 0 ? "用" + Gear.Names[Gear.Can][lv] + "浇了 " + watered + " 格" : "这几格不用浇：没种东西，或者今天浇过了");
    }

    /// <summary>锄头：把面前（或脚下）田边的草地开垦成田。</summary>
    void Till()
    {
        Game g = Game.I;
        if (g.tools[Gear.Hoe] <= 0) { g.Say("还没有锄头，杂货店有卖"); return; }
        Vector2Int[] tries = { Tile + facing, Tile };
        for (int i = 0; i < tries.Length; i++)
        {
            Vector2Int p = tries[i];
            if (!g.world.CanTill(p.x, p.y)) continue;
            g.world.Till(p.x, p.y);
            g.farm.AddSoil(p.x, p.y);
            g.minute += 10;
            g.Say("开垦了一块新田");
            return;
        }
        g.Say("这里开垦不了。只有自家田附近的空草地可以开垦");
    }

    void Gather(int nodeKind)
    {
        Game g = Game.I;
        int node = g.world.NearNode(pos + (Vector2)facing * 0.3f, 1.6f, nodeKind);   // 两边都有树时，砍面朝的那棵
        if (node < 0) { g.Say(nodeKind == 0 ? "附近没有能砍的树，树场在村子北边" : "附近没有能挖的石头，矿场在村子东边"); return; }
        string msg;
        Outdoor.Gather(node, out msg);
        g.Say(msg);
    }

    void Fish()
    {
        Game g = Game.I;
        if (!g.world.NearWater(pos, 1.6f)) { g.Say("要站在水边才能钓鱼，渔场在村子西边"); return; }
        string msg;
        Outdoor.Fish(out msg);
        g.Say(msg);
    }

    void TalkToNearest()
    {
        Game g = Game.I;
        Npc best = null;
        float bd = 1.9f;
        for (int i = 0; i < g.npcs.Count; i++)
        {
            float dist = Vector2.Distance(pos, g.npcs[i].fpos);
            if (dist < bd) { bd = dist; best = g.npcs[i]; }
        }
        if (best == null) { g.Say("附近没有人。走到村民旁边再按空格"); return; }
        if (best.Asleep) { g.Say(best.name + "已经睡了"); return; }
        g.hud.OpenTalk(best);
    }

    public void Sync()
    {
        Vector2 d = pos - lastPos;
        bool moving = d.sqrMagnitude > 1e-8f && d.sqrMagnitude < 1f;   // 瞬移（读档、回家）不算走路
        if (moving && Mathf.Abs(d.x) > 1e-4f) sr.flipX = d.x < 0f;
        float bob = moving ? Mathf.Abs(Mathf.Sin(Time.time * 12f)) * 0.08f : 0f;
        sr.transform.position = World.ToWorld(pos.x, pos.y + 0.15f + bob);
        lastPos = pos;
    }
}
