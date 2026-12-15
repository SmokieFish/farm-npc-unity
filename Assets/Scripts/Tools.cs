// 工具和采集：浇水壶、锄头、斧头、镐、鱼竿。
//
// 升级路线是一条链，每一级都要用上一步才拿得到的材料：
//   老周那里买石斧（先要跟他说想砍树、挖矿或者钓鱼）→ 砍 1 级树得木材 → 木材做木镐 → 挖铜矿
//   → 铜矿做鱼钩 → 木材 + 鱼钩做木鱼竿 → 钓鱼。
//   之后斧头和镐交替升级：铜斧要铜矿，铜镐要硬木（2 级树），铁斧要铁矿（2 级矿）……
// 每个场地 4 个等级的收获物，工具是几级，就能拿到几级以下的东西。
using UnityEngine;

public class ToolRecipe
{
    public int kind, level; public int[] need;   // need：货物编号、数量，成对出现
    public ToolRecipe(int kind, int level, params int[] need) { this.kind = kind; this.level = level; this.need = need; }
}

public static class Gear
{
    public const int Can = 0, Hoe = 1, Axe = 2, Pick = 3, Rod = 4, Count = 5;
    public static readonly string[] KindName = { "浇水壶", "锄头", "斧头", "镐", "鱼竿" };
    public static readonly string[][] Names =
    {
        new[] { "", "浇水壶", "铜浇水壶", "铁喷壶" },
        new[] { "", "锄头" },
        new[] { "", "石斧", "铜斧", "铁斧", "银斧" },
        new[] { "", "木镐", "铜镐", "铁镐", "银镐" },
        new[] { "", "木鱼竿", "硬木鱼竿", "红木鱼竿", "乌木鱼竿" },
    };
    public static readonly int[] CanTiles = { 1, 2, 3, 6 };   // 浇水壶每一级一次能浇几格（0 级是空手，一次一格）
    public static readonly int[] ShopPrice = { 60, 150, 120, 0, 0 };   // 杂货店里卖的 1 级工具；斧头要先跟老周说过才上架

    static int W(int lv) { return Data.Gid(Data.Wood + lv - 1); }
    static int O(int lv) { return Data.Gid(Data.Ore + lv - 1); }

    public static readonly ToolRecipe[] Recipes =
    {
        new ToolRecipe(Pick, 1, W(1), 5),
        new ToolRecipe(Rod, 1, W(1), 3, Data.Gid(Data.HookItem), 1),
        new ToolRecipe(Axe, 2, O(1), 3, W(1), 2),
        new ToolRecipe(Pick, 2, O(1), 3, W(2), 2),
        new ToolRecipe(Rod, 2, W(2), 3, O(2), 1),
        new ToolRecipe(Axe, 3, O(2), 3, W(2), 2),
        new ToolRecipe(Pick, 3, O(2), 3, W(3), 2),
        new ToolRecipe(Rod, 3, W(3), 3, O(3), 1),
        new ToolRecipe(Axe, 4, O(3), 3, W(3), 2),
        new ToolRecipe(Pick, 4, O(3), 3, W(4), 2),
        new ToolRecipe(Rod, 4, W(4), 3, O(4), 1),
        new ToolRecipe(Can, 2, O(1), 4),
        new ToolRecipe(Can, 3, O(2), 4, W(2), 1),
    };

    public static int Max(int kind) { return Names[kind].Length - 1; }

    public static string Name(int kind, int level) { return level <= 0 ? "没有" + KindName[kind] : Names[kind][Mathf.Min(level, Max(kind))]; }

    /// <summary>把手上这件工具升到下一级的配方。已经满级或者下一级要去商店买时返回 null。</summary>
    public static ToolRecipe Next(int kind, int have)
    {
        for (int i = 0; i < Recipes.Length; i++) if (Recipes[i].kind == kind && Recipes[i].level == have + 1) return Recipes[i];
        return null;
    }

    /// <summary>这一级工具能做什么。</summary>
    public static string Use(int kind, int level)
    {
        switch (kind)
        {
            case Can: return "一次浇 " + CanTiles[level] + " 格";
            case Hoe: return "把田边的草地开垦成田";
            case Axe: return "能砍 " + level + " 级以下的树，最高出" + Data.Items[Data.Wood + level - 1].name;
            case Pick: return "能挖 " + level + " 级以下的石头，最高出" + Data.Items[Data.Ore + level - 1].name;
            default: return "能钓到 " + level + " 级以下的鱼，最高是" + Data.Items[Data.FishItem + level - 1].name;
        }
    }
}

/// <summary>在树场、矿场、渔场里干活。返回给玩家看的一句话。</summary>
public static class Outdoor
{
    public const int ChopMinutes = 15, MineMinutes = 20, FishMinutes = 30;
    static readonly int[] Regrow = { 2, 3 };   // 树 2 天长回来，石头 3 天
    static readonly int[] FishWeight = { 50, 30, 15, 5 };

    /// <summary>砍一棵树或挖一块石头。</summary>
    public static bool Gather(int i, out string msg)
    {
        Game g = Game.I;
        Node n = g.world.nodes[i];
        bool tree = n.kind == 0;
        int tool = tree ? Gear.Axe : Gear.Pick;
        int item = (tree ? Data.Wood : Data.Ore) + n.level - 1;
        string what = tree ? "树" : "石头";
        if (g.day < g.nodeReady[i])
        {
            msg = (tree ? "这棵树刚砍过" : "这块石头刚挖过") + "，第 " + (g.nodeReady[i] + 1) + " 天长回来";
            return false;
        }
        if (g.tools[tool] < n.level)
        {
            msg = "这是 " + n.level + " 级的" + what + "（出" + Data.Items[item].name + "），要 " + n.level + " 级的" + Gear.KindName[tool] + "（"
                + Gear.Names[tool][n.level] + "）。你" + (g.tools[tool] == 0 ? "还没有" + Gear.KindName[tool] : "手上是" + Gear.Name(tool, g.tools[tool]));
            return false;
        }
        int qty = tree ? 2 : (Random.value < 0.4f ? 2 : 1);
        g.items[item] += qty;
        g.minute += tree ? ChopMinutes : MineMinutes;
        g.nodeReady[i] = g.day + Regrow[n.kind];
        g.world.ShowNode(i, false);
        msg = (tree ? "砍到 " : "挖到 ") + qty + " 份" + Data.Items[item].name;
        return true;
    }

    /// <summary>钓一次鱼。鱼竿越好，越可能钓到高等级的鱼。</summary>
    public static bool Fish(out string msg)
    {
        Game g = Game.I;
        int rod = g.tools[Gear.Rod];
        if (rod <= 0) { msg = "你还没有鱼竿。木材 + 鱼钩可以做，鱼钩要用铜矿做"; return false; }
        g.minute += FishMinutes;
        if (Random.value < 0.25f) { msg = "等了半天，鱼没上钩"; return false; }
        int total = 0;
        for (int k = 0; k < rod; k++) total += FishWeight[k];
        int r = Random.Range(0, total), lv = 0;
        while (lv < rod - 1 && r >= FishWeight[lv]) { r -= FishWeight[lv]; lv++; }
        int item = Data.FishItem + lv;
        g.items[item]++;
        msg = "钓到一条" + Data.Items[item].name;
        return true;
    }
}
