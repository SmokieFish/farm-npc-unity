// 地图：格子类型、建筑位置、BFS 距离场寻路（沿用 npc-lab 的做法：每个目的地算一张距离场，所有 NPC 共用）。
// 画面用 Kenney Tiny Town 图集拼：地面一层，房子、树、摊位等物件一层。水、石头是代码画的。
//
// 整张图 60×32：中间偏下是村子（36×22），左边是渔场，右边是矿场，上面是树场。
// 三个场地各有一道门，花钱开放之前走不进去。
using System.Collections.Generic;
using UnityEngine;

// Block：树、水井、告示牌这类挡路的摆设。Floor：矿场的石板地，能走。Water：水，不能走。
public enum Tile { Grass, Path, Soil, Block, Wall, Door, Stall, Floor, Water }

/// <summary>树场的一棵树或矿场的一块石头。kind 0 树，1 石头。level 1–4 对应收获物的等级。</summary>
public class Node
{
    public int x, y, kind, level;
    public SpriteRenderer sr;
}

/// <summary>场地的门。area 0 树场，1 矿场，2 渔场。</summary>
public class Gate
{
    public int area, price;
    public string name;
    public Vector2Int pos;
    public SpriteRenderer sr;
}

public class World
{
    public const int INF = 9999;
    public const int OX = 12;      // 村子在整张图里的横向偏移：左边 12 列是渔场
    const int VW = 36, VH = 22;     // 村子的大小
    const float Overlap = 1.002f;  // 图块极轻微地互相压住，防止浮点误差在相邻图块之间露出细缝

    /// <summary>村子里的坐标换算成整张图的坐标。</summary>
    public static Vector2Int V(int x, int y) { return new Vector2Int(x + OX, y); }

    public static readonly Vector2Int HomeDoor = V(5, 15);     // 玩家家门口
    public static readonly Vector2Int StallTile = V(9, 15);    // 摊位
    public static readonly Vector2Int StallFront = V(9, 14);   // 顾客站的位置
    public static readonly Vector2Int ShopSpot = V(28, 15);    // 杂货店门口，老周白天站在这里
    public static readonly Vector2Int Square = V(18, 11);      // 村中心
    public static readonly Vector2Int[] NpcHomes =             // 各家门口：老周、小梅、大壮、阿木、婆婆
    {
        V(28, 15), V(18, 17), V(20, 5), V(28, 5), V(13, 5),
    };
    // 锄头能开垦的范围：玩家田地周围的草地
    public static readonly RectInt TillZone = new RectInt(OX + 1, 1, 12, 12);

    public static readonly string[] AreaNames = { "树场", "矿场", "渔场" };
    public static readonly int[] AreaPrices = { 100, 300, 500 };

    public Tile[,] t = new Tile[Cfg.W, Cfg.H];
    public SpriteRenderer[,] sr = new SpriteRenderer[Cfg.W, Cfg.H];   // 地面层
    public readonly List<KeyValuePair<string, Vector2>> labels = new List<KeyValuePair<string, Vector2>>();
    public readonly List<Node> nodes = new List<Node>();
    public readonly Gate[] gates = new Gate[3];
    readonly Dictionary<int, int[]> fields = new Dictionary<int, int[]>();
    readonly HashSet<int> tilled = new HashSet<int>();
    Transform objRoot;

    public int FieldCount { get { return fields.Count; } }

    public static Vector3 ToWorld(float x, float y)
    {
        return new Vector3(x - Cfg.W / 2f + 0.5f, y - Cfg.H / 2f + 0.5f, 0);
    }

    public bool InBounds(int x, int y) { return x >= 0 && y >= 0 && x < Cfg.W && y < Cfg.H; }

    public bool Walkable(int x, int y)
    {
        if (!InBounds(x, y)) return false;
        Tile k = t[x, y];
        return k != Tile.Block && k != Tile.Wall && k != Tile.Stall && k != Tile.Water;
    }

    void Fill(int x0, int y0, int x1, int y1, Tile k)
    {
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                if (InBounds(x, y)) t[x, y] = k;
    }

    /// <summary>在村子坐标里填一块。</summary>
    void FillV(int x0, int y0, int x1, int y1, Tile k) { Fill(x0 + OX, y0, x1 + OX, y1, k); }

    SpriteRenderer Obj(int col, int row, int x, int y, int order = 2)
    {
        return Art.Make("O", Art.Town(col, row), Color.white, ToWorld(x, y), Overlap, order, objRoot);
    }

    /// <summary>
    /// 一栋房子（村子坐标）：最上面两行是屋顶，下面是墙，门画在最下面一行的 door.x 处。
    /// door 是门前的那一格（整张图坐标，在房子外面，能走），村民回家就站在这里。
    /// roof：0 灰瓦，1 红瓦。wall：0 木墙，1 石墙。
    /// </summary>
    void Building(string name, int x0, int y0, int x1, int y1, Vector2Int door, int roof, int wall)
    {
        x0 += OX; x1 += OX;
        Fill(x0, y0, x1, y1, Tile.Wall);
        t[door.x, door.y] = Tile.Door;
        labels.Add(new KeyValuePair<string, Vector2>(name, new Vector2((x0 + x1) / 2f, y1 - 0.5f)));

        int wb = wall * 4, rb = roof * 4;
        int wallRows = (y1 - y0 + 1) - 2;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int row = y - y0;
                if (row < wallRows)
                {
                    if (row == 0 && x == door.x) Obj(wb + 1, 7, x, y);                       // 门
                    else if (x == x0) Obj(wb + 0, 6, x, y);                                  // 墙左端
                    else if (x == x1) Obj(wb + 3, 6, x, y);                                  // 墙右端
                    else if (row == 0 && Mathf.Abs(x - door.x) == 2) Obj(wb + 0, 7, x, y);   // 窗
                    else Obj(wb + 1, 6, x, y);                                               // 墙
                }
                else if (y == y1) Obj(rb + (x == x0 ? 0 : x == x1 ? 2 : 1), 4, x, y);         // 屋顶上沿
                else if (x == door.x) Obj(rb + 3, 5, x, y);                                  // 门上方的山墙
                else Obj(rb + (x == x0 ? 0 : x == x1 ? 2 : 1), 5, x, y);                      // 屋顶下沿
            }
    }

    public static int Hash(int x, int y)
    {
        unchecked
        {
            int h = x * 73856093 ^ y * 19349663;
            h ^= h >> 13; h *= 1274126177; h ^= h >> 16;
            return (h & 0x7fffffff) % 100;
        }
    }

    /// <summary>(x,y) 周围 r 格内是不是全是草地。种树时用，保证树不挡路、不贴着房子和田。</summary>
    bool AllGrass(int x, int y, int r)
    {
        for (int dx = -r; dx <= r; dx++)
            for (int dy = -r; dy <= r; dy++)
            {
                int nx = x + dx, ny = y + dy;
                if (InBounds(nx, ny) && t[nx, ny] != Tile.Grass) return false;
            }
        return true;
    }

    /// <summary>一格挡路的小树或灌木，用作各个区域的围墙。</summary>
    void Hedge(int x, int y)
    {
        if (!InBounds(x, y)) return;
        t[x, y] = Tile.Block;
        int h = Hash(x + 5, y + 9);
        Obj(h % 7 == 0 ? 5 : (h % 5 == 0 ? 3 : 4), h % 7 == 0 ? 0 : 2, x, y);
    }

    public void Build(Transform parent)
    {
        var ground = new GameObject("Ground").transform;
        ground.SetParent(parent, false);
        objRoot = new GameObject("Objects").transform;
        objRoot.SetParent(parent, false);

        Fill(0, 0, Cfg.W - 1, Cfg.H - 1, Tile.Grass);
        BuildVillage();
        BuildTreeFarm();
        BuildMine();
        BuildFishing();

        // 四个角落是密林
        for (int x = 0; x < Cfg.W; x++)
            for (int y = VH; y < Cfg.H; y++)
                if (x < OX || x >= OX + VW) Hedge(x, y);

        // 地面层
        for (int x = 0; x < Cfg.W; x++)
            for (int y = 0; y < Cfg.H; y++)
                sr[x, y] = Art.Make("G", GroundSprite(x, y), Color.white, ToWorld(x, y), Overlap, 0, ground);
    }

    void BuildVillage()
    {
        FillV(4, 14, 30, 14, Tile.Path);       // 横向主路
        FillV(18, 4, 18, 17, Tile.Path);       // 纵向主路
        FillV(13, 4, 28, 4, Tile.Path);        // 南边的小路
        FillV(16, 10, 21, 13, Tile.Path);      // 村中心广场
        FillV(3, 7, 10, 11, Tile.Soil);        // 玩家的田
        FillV(0, 14, 3, 14, Tile.Path);        // 往西去渔场的路
        FillV(31, 14, 35, 14, Tile.Path);      // 往东去矿场的路
        FillV(23, 15, 23, 21, Tile.Path);      // 往北去树场的路

        Building("你的家", 3, 16, 7, 19, HomeDoor, 1, 1);
        Building("杂货店", 26, 16, 31, 19, ShopSpot, 0, 0);
        Building("小梅家", 16, 18, 19, 20, NpcHomes[1], 1, 0);
        Building("大壮家", 19, 6, 22, 8, NpcHomes[2], 0, 1);
        Building("阿木家", 27, 6, 30, 8, NpcHomes[3], 1, 0);
        Building("婆婆家", 12, 6, 15, 8, NpcHomes[4], 0, 0);

        t[StallTile.x, StallTile.y] = Tile.Stall;
        Obj(9, 4, StallTile.x, StallTile.y);                                  // 摊位：小推车
        labels.Add(new KeyValuePair<string, Vector2>("摊位", new Vector2(StallTile.x, StallTile.y + 0.75f)));

        Vector2Int well = V(21, 12);                                           // 广场上的水井，占两格高
        t[well.x, well.y] = Tile.Block; t[well.x, well.y + 1] = Tile.Block;
        Obj(8, 8, well.x, well.y); Obj(8, 7, well.x, well.y + 1);
        Vector2Int s1 = V(30, 15), s2 = V(11, 12);                             // 杂货店门口和田边的告示牌
        t[s1.x, s1.y] = Tile.Block; Obj(11, 6, s1.x, s1.y);
        t[s2.x, s2.y] = Tile.Block; Obj(11, 6, s2.x, s2.y);

        // 树：只种在离路、田、房子都至少两格远的草地上；玩家家门口那一片留空，给装饰品用
        var keep = new bool[VW, VH];
        for (int x = 0; x < VW; x++)
            for (int y = 0; y < VH; y++)
                keep[x, y] = AllGrass(x + OX, y, 1) && (x == 0 || y == VH - 1 || !(x <= 10 && y >= 12));
        for (int y = VH - 1; y >= 0; y--)
            for (int x = 0; x < VW; x++)
            {
                int gx = x + OX;
                if (!keep[x, y] || t[gx, y] != Tile.Grass) continue;
                bool edge = x == 0 || y == 0 || x == VW - 1 || y == VH - 1;
                int h = Hash(x, y);
                if (!edge && h >= 14) continue;
                bool orange = h % 5 == 0;
                bool tall = h % 3 != 0 && y + 1 < VH && keep[x, y + 1] && t[gx, y + 1] == Tile.Grass;
                t[gx, y] = Tile.Block;
                if (tall)
                {
                    t[gx, y + 1] = Tile.Block;
                    Obj(orange ? 3 : 4, 1, gx, y);
                    Obj(orange ? 3 : 4, 0, gx, y + 1);
                }
                else if (h % 7 == 0) Obj(5, 0, gx, y);                         // 灌木
                else Obj(orange ? 3 : 4, 2, gx, y);                            // 小树
            }

        // 村子四周补齐围墙：路口旁边的空当也堵上，只留三道门
        for (int x = 0; x < VW; x++)
            for (int y = 0; y < VH; y++)
            {
                bool edge = x == 0 || y == 0 || x == VW - 1 || y == VH - 1;
                if (edge && t[x + OX, y] == Tile.Grass) Hedge(x + OX, y);
            }

        MakeGate(0, V(23, 21), 9, 6);   // 北门：树场，横的篱笆
        MakeGate(1, V(35, 14), 11, 4);  // 东门：矿场，竖的篱笆
        MakeGate(2, V(0, 14), 11, 4);   // 西门：渔场
    }

    void MakeGate(int area, Vector2Int p, int col, int row)
    {
        gates[area] = new Gate
        {
            area = area, name = AreaNames[area], price = AreaPrices[area], pos = p,
            sr = Obj(col, row, p.x, p.y, 4),
        };
        t[p.x, p.y] = Tile.Block;
    }

    /// <summary>开放或关上一个场地的门。</summary>
    public void SetGate(int area, bool open)
    {
        Gate g = gates[area];
        t[g.pos.x, g.pos.y] = open ? Tile.Path : Tile.Block;
        g.sr.enabled = !open;
        fields.Clear();   // 能不能走变了，缓存的距离场作废
    }

    // 树场：村子北边，4 行树，越往北等级越高
    void BuildTreeFarm()
    {
        int x0 = OX, x1 = OX + VW - 1, y0 = VH, y1 = Cfg.H - 1;
        int door = V(23, 0).x;
        for (int x = x0; x <= x1; x++) Hedge(x, y1);
        for (int y = y0; y < y1; y++) { Hedge(x0, y); Hedge(x1, y); }
        Fill(door, y0, door, y1 - 1, Tile.Path);
        for (int lv = 1; lv <= 4; lv++)
        {
            int y = y0 + lv * 2;
            for (int x = x0 + 2; x <= x1 - 1; x += 2)
            {
                if (Mathf.Abs(x - door) <= 1) continue;
                AddNode(0, lv, x, y);
            }
            labels.Add(new KeyValuePair<string, Vector2>(lv + " 级", new Vector2(x0 + 1, y)));
        }
        labels.Add(new KeyValuePair<string, Vector2>("树场", new Vector2(door, y0 + 0.6f)));
    }

    // 矿场：村子东边，4 列石头，越往东等级越高
    void BuildMine()
    {
        int x0 = OX + VW, x1 = Cfg.W - 1;
        for (int x = x0; x <= x1; x++) { Hedge(x, 0); Hedge(x, VH - 1); }
        for (int y = 1; y < VH - 1; y++) Hedge(x1, y);
        Fill(x0, 1, x1 - 1, VH - 2, Tile.Floor);
        int[] cols = { x0 + 2, x0 + 4, x0 + 6, x0 + 8, x0 + 10 };
        int[] lvOf = { 1, 1, 2, 3, 4 };
        for (int c = 0; c < cols.Length; c++)
        {
            for (int y = 2; y <= VH - 2; y += 2)
            {
                if (y == 14) continue;    // 进门的那一行留空当通道
                AddNode(1, lvOf[c], cols[c], y);
            }
            if (c == 0 || lvOf[c] != lvOf[c - 1]) labels.Add(new KeyValuePair<string, Vector2>(lvOf[c] + " 级", new Vector2(cols[c], 1f)));
        }
        labels.Add(new KeyValuePair<string, Vector2>("矿场", new Vector2(x0 + 1, 17f)));
    }

    // 渔场：村子西边，一个池塘
    void BuildFishing()
    {
        int x1 = OX - 1;
        for (int x = 0; x <= x1; x++) { Hedge(x, 0); Hedge(x, VH - 1); }
        for (int y = 1; y < VH - 1; y++) Hedge(0, y);
        for (int x = 1; x <= 8; x++)
            for (int y = 2; y <= VH - 3; y++)
            {
                float dx = (x - 4.5f) / 4.2f, dy = (y - 10.5f) / 8.6f;
                if (dx * dx + dy * dy <= 1f) t[x, y] = Tile.Water;
            }
        Fill(9, 14, x1, 14, Tile.Path);
        labels.Add(new KeyValuePair<string, Vector2>("渔场", new Vector2(10f, 18f)));
    }

    void AddNode(int kind, int level, int x, int y)
    {
        t[x, y] = Tile.Block;
        var n = new Node { kind = kind, level = level, x = x, y = y };
        n.sr = Art.Make(kind == 0 ? "Tree" : "Rock", null, Color.white, ToWorld(x, y), Overlap, 2, objRoot);
        nodes.Add(n);
        ShowNode(nodes.Count - 1, true);
    }

    /// <summary>树和石头的样子：ready 为 false 时是砍过、挖过的样子，过几天才长回来。</summary>
    public void ShowNode(int i, bool ready)
    {
        Node n = nodes[i];
        if (n.kind == 0)
        {
            n.sr.sprite = ready ? Art.TreeSprite(n.level) : Art.Town(5, 1);
            n.sr.color = ready ? Art.TreeTint(n.level) : Color.white;
        }
        else
        {
            n.sr.sprite = ready ? Art.Rock(n.level) : Art.Rubble();
            n.sr.color = Color.white;
        }
    }

    Sprite GroundSprite(int x, int y)
    {
        switch (t[x, y])
        {
            case Tile.Path:
            case Tile.Door:
                return Art.Town(7, 3);                                        // 石板路
            case Tile.Floor:
                return Art.Town(1, 9);                                        // 矿场的石板地
            case Tile.Water:
                return Art.Water(Hash(x, y) % 3);
            case Tile.Soil:
            {
                // 田用九宫格拼出带草边的泥地
                bool l = !InBounds(x - 1, y) || t[x - 1, y] != Tile.Soil, r = !InBounds(x + 1, y) || t[x + 1, y] != Tile.Soil;
                bool up = !InBounds(x, y + 1) || t[x, y + 1] != Tile.Soil, dn = !InBounds(x, y - 1) || t[x, y - 1] != Tile.Soil;
                return Art.Town(l ? 0 : r ? 2 : 1, up ? 1 : dn ? 3 : 2);
            }
            default:
            {
                // 门在没开时下面也是路
                for (int i = 0; i < gates.Length; i++) if (gates[i] != null && gates[i].pos.x == x && gates[i].pos.y == y) return Art.Town(7, 3);
                if (x >= OX + VW && y > 0 && y < VH - 1 && x < Cfg.W - 1) return Art.Town(1, 9);
                int h = Hash(x + 31, y + 17);
                return Art.Town(h < 70 ? 0 : h < 93 ? 1 : 2, 0);              // 草地：大多是平草，少量草丛和小花
            }
        }
    }

    void Redraw(int x, int y)
    {
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                if (InBounds(x + dx, y + dy)) sr[x + dx, y + dy].sprite = GroundSprite(x + dx, y + dy);
    }

    /// <summary>这一格能不能用锄头开垦：在田边的范围内，而且是空着的草地。</summary>
    public bool CanTill(int x, int y)
    {
        return TillZone.Contains(new Vector2Int(x, y)) && InBounds(x, y) && t[x, y] == Tile.Grass;
    }

    public void Till(int x, int y)
    {
        t[x, y] = Tile.Soil;
        tilled.Add(x + y * Cfg.W);
        Redraw(x, y);
    }

    public List<int> Tilled() { return new List<int>(tilled); }

    /// <summary>新开游戏或读档时：之前开垦出来的地变回草地。</summary>
    public void ClearTilled()
    {
        foreach (int i in tilled)
        {
            int x = i % Cfg.W, y = i / Cfg.W;
            t[x, y] = Tile.Grass;
            sr[x, y].color = Color.white;
        }
        var old = new List<int>(tilled);
        tilled.Clear();
        foreach (int i in old) Redraw(i % Cfg.W, i / Cfg.W);
    }

    /// <summary>地面的染色。浇过水的田压暗一些。</summary>
    public Color TileColor(int x, int y, bool watered)
    {
        return t[x, y] == Tile.Soil && watered ? new Color(0.70f, 0.66f, 0.74f) : Color.white;
    }

    /// <summary>离 p 最近、在 range 以内的水面格子；没有返回 false。</summary>
    public bool NearWater(Vector2 p, float range)
    {
        int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
        for (int dx = -2; dx <= 2; dx++)
            for (int dy = -2; dy <= 2; dy++)
            {
                int x = cx + dx, y = cy + dy;
                if (InBounds(x, y) && t[x, y] == Tile.Water && Vector2.Distance(p, new Vector2(x, y)) <= range) return true;
            }
        return false;
    }

    /// <summary>离 p 最近、在 range 以内的树或石头；kind 为 -1 时不限种类。</summary>
    public int NearNode(Vector2 p, float range, int kind)
    {
        int best = -1;
        float bd = range;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (kind >= 0 && nodes[i].kind != kind) continue;
            float d = Vector2.Distance(p, new Vector2(nodes[i].x, nodes[i].y));
            if (d <= bd) { bd = d; best = i; }
        }
        return best;
    }

    /// <summary>到 (tx,ty) 的距离场。每个目的地只算一次，之后所有 NPC 复用。</summary>
    public int[] Field(int tx, int ty)
    {
        int key = tx + ty * Cfg.W;
        int[] f;
        if (fields.TryGetValue(key, out f)) return f;

        f = new int[Cfg.W * Cfg.H];
        for (int i = 0; i < f.Length; i++) f[i] = INF;
        var q = new Queue<int>();
        f[key] = 0;
        q.Enqueue(key);
        while (q.Count > 0)
        {
            int cur = q.Dequeue();
            int cx = cur % Cfg.W, cy = cur / Cfg.W;
            for (int d = 0; d < 4; d++)
            {
                int nx = cx + DX[d], ny = cy + DY[d];
                if (!Walkable(nx, ny)) continue;
                int ni = nx + ny * Cfg.W;
                if (f[ni] != INF) continue;
                f[ni] = f[cur] + 1;
                q.Enqueue(ni);
            }
        }
        fields[key] = f;
        return f;
    }

    static readonly int[] DX = { 0, 0, -1, 1 };
    static readonly int[] DY = { 1, -1, 0, 0 };

    /// <summary>从 from 朝 to 走一格；到了或者走不通就返回 from。</summary>
    public Vector2Int Step(Vector2Int from, Vector2Int to)
    {
        if (from == to || !InBounds(to.x, to.y) || !InBounds(from.x, from.y)) return from;
        int[] f = Field(to.x, to.y);
        int best = f[from.x + from.y * Cfg.W];
        if (best >= INF) return from;
        Vector2Int res = from;
        for (int d = 0; d < 4; d++)
        {
            int nx = from.x + DX[d], ny = from.y + DY[d];
            if (!Walkable(nx, ny)) continue;
            int v = f[nx + ny * Cfg.W];
            if (v < best) { best = v; res = new Vector2Int(nx, ny); }
        }
        return res;
    }

    public Vector2Int RandomNear(Vector2Int c, int r)
    {
        for (int i = 0; i < 30; i++)
        {
            int x = c.x + Random.Range(-r, r + 1), y = c.y + Random.Range(-r, r + 1);
            if (Walkable(x, y) && t[x, y] != Tile.Soil) return new Vector2Int(x, y);
        }
        return c;
    }
}
