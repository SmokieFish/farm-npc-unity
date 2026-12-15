// 美术资源。
// - 地面、房子、树、篱笆等来自 Kenney 的 Tiny Town（CC0），图集在 Resources/Art/town.bytes，16×16，12 列 11 行。
// - 作物来自 josehzz 的 Farming Crops 16x16（CC0），图集在 Resources/Art/crops.bytes，每行两种作物，每种 6 格：图标 + 5 个生长阶段。
// - 人物是这里用代码画的 16×16 像素小人。
// 图集按原始 PNG 字节存成 .bytes，运行时解码，这样不依赖 Unity 的贴图导入设置（压缩、缩放到 2 的幂都会破坏像素图）。
using System.Collections.Generic;
using UnityEngine;

public static class Art
{
    public const int Px = 16;
    public static Sprite Square, Circle;
    public static Texture2D TownTex, CropsTex;
    static readonly Dictionary<int, Sprite> townCache = new Dictionary<int, Sprite>();
    static readonly Dictionary<int, Sprite> cropCache = new Dictionary<int, Sprite>();

    // 游戏里 8 种作物在作物图集里的位置：第几行、左半边还是右半边
    static readonly int[] CropRow = { 0, 7, 2, 9, 3, 2, 6, 5 };    // 萝卜 土豆 番茄 玉米 茄子 甜瓜 草莓 冬麦
    static readonly int[] CropSide = { 0, 0, 0, 0, 0, 1, 0, 0 };

    public static void Init()
    {
        var t = new Texture2D(1, 1) { filterMode = FilterMode.Point };
        t.SetPixel(0, 0, Color.white);
        t.Apply();
        Square = Sprite.Create(t, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1);

        const int n = 32;
        var c = new Texture2D(n, n) { filterMode = FilterMode.Bilinear };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                c.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01((1f - d) * 8f)));
            }
        c.Apply();
        Circle = Sprite.Create(c, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);

        TownTex = LoadSheet("Art/town");
        CropsTex = LoadSheet("Art/crops");
        townCache.Clear();
        cropCache.Clear();
    }

    static Texture2D LoadSheet(string path)
    {
        var ta = Resources.Load<TextAsset>(path);
        if (ta == null) { Debug.LogError("找不到图集 " + path); return null; }
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.LoadImage(ta.bytes);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        return tex;
    }

    static Sprite Cut(Texture2D tex, int col, int row)
    {
        if (tex == null) return Square;
        var r = new Rect(col * Px, tex.height - (row + 1) * Px, Px, Px);   // 图集第 0 行在最上面，贴图坐标原点在左下
        return Sprite.Create(tex, r, new Vector2(0.5f, 0.5f), Px, 0, SpriteMeshType.FullRect);
    }

    /// <summary>城镇图集里第 col 列、第 row 行的图块（从 0 数，第 0 行在最上面）。</summary>
    public static Sprite Town(int col, int row)
    {
        int key = col + row * 100;
        Sprite s;
        if (!townCache.TryGetValue(key, out s)) { s = Cut(TownTex, col, row); townCache[key] = s; }
        return s;
    }

    /// <summary>作物图。stage：0 刚种下 … 4 成熟。</summary>
    public static Sprite Crop(int crop, int stage)
    {
        stage = Mathf.Clamp(stage, 0, 4);
        int key = crop * 10 + stage;
        Sprite s;
        if (!cropCache.TryGetValue(key, out s)) { s = Cut(CropsTex, CropSide[crop] * 6 + 5 - stage, CropRow[crop]); cropCache[key] = s; }
        return s;
    }

    /// <summary>在 IMGUI 里画作物图标。</summary>
    public static void DrawCropIcon(Rect r, int crop)
    {
        if (CropsTex == null) return;
        float w = CropsTex.width, h = CropsTex.height;
        var uv = new Rect(CropSide[crop] * 6 * Px / w, 1f - (CropRow[crop] + 1) * Px / h, Px / w, Px / h);
        GUI.DrawTextureWithTexCoords(r, CropsTex, uv);
    }

    public static SpriteRenderer Make(string name, Sprite s, Color col, Vector3 pos, float scale, int order, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        go.transform.localScale = new Vector3(scale, scale, 1);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = s; sr.color = col; sr.sortingOrder = order;
        return sr;
    }

    // ---------------- 代码画的小人 ----------------
    // . 透明  O 描边  H 头发  S 皮肤  E 眼睛  C 上衣  P 裤子  T 帽子

    static readonly string[] Body =
    {
        "................",
        ".....OOOOOO.....",
        "....OHHHHHHO....",
        "...OHHHHHHHHO...",
        "...OHHSSSSHHO...",
        "...OHSSSSSSHO...",
        "...OSSESSESSO...",
        "...OSSSSSSSSO...",
        "....OSSSSSSO....",
        "...OOCCCCCCOO...",
        "..OSOCCCCCCOSO..",
        "..OSOCCCCCCOSO..",
        "...OOCCCCCCOO...",
        "....OPPOOPPO....",
        "....OPPOOPPO....",
        "....OOOOOOOO....",
    };

    /// <summary>style：0 短发，1 长发，2 草帽，3 发髻。</summary>
    public static Sprite Character(Color hair, Color shirt, Color pants, int style)
    {
        var rows = (string[])Body.Clone();
        if (style == 1)
        {
            rows[6] = "...OHSESSESHO...";
            rows[7] = "...OHSSSSSSHO...";
            rows[8] = "...OHHSSSSHHO...";
            rows[9] = "...OHCCCCCCHO...";
        }
        else if (style == 2)
        {
            rows[1] = ".....OOOOOO.....";
            rows[2] = "....OTTTTTTO....";
            rows[3] = "..OOTTTTTTTTOO..";
            rows[4] = "..OTTTTTTTTTTO..";
            rows[5] = "...OOSSSSSSOO...";
        }
        else if (style == 3)
        {
            rows[0] = "......OOOO......";
            rows[1] = ".....OHHHHO.....";
        }

        var outline = new Color(0.17f, 0.12f, 0.15f);
        var skin = new Color(0.98f, 0.80f, 0.63f);
        var hat = new Color(0.93f, 0.80f, 0.42f);
        var tex = new Texture2D(Px, Px, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < Px; y++)
            for (int x = 0; x < Px; x++)
            {
                char ch = rows[y][x];
                Color c;
                switch (ch)
                {
                    case 'O': c = outline; break;
                    case 'H': c = hair; break;
                    case 'S': c = skin; break;
                    case 'E': c = outline; break;
                    case 'C': c = (y == 12 || x == 10) ? shirt * 0.82f : shirt; break;   // 右侧和下沿压暗一点，有点体积感
                    case 'P': c = pants; break;
                    case 'T': c = (y == 4) ? hat * 0.85f : hat; break;
                    default: c = new Color(0, 0, 0, 0); break;
                }
                if (ch != '.') c.a = 1f;
                tex.SetPixel(x, Px - 1 - y, c);
            }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, Px, Px), new Vector2(0.5f, 0.5f), Px, 0, SpriteMeshType.FullRect);
    }
    // ---------------- 代码画的水、石头、鱼、鱼竿 ----------------
    // 素材包里没有这些，用和人物一样的字符模板画。

    static readonly Dictionary<string, Sprite> drawn = new Dictionary<string, Sprite>();

    static Sprite FromRows(string key, string[] rows, Dictionary<char, Color> pal)
    {
        Sprite s;
        if (drawn.TryGetValue(key, out s)) return s;
        var tex = new Texture2D(Px, Px, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < Px; y++)
            for (int x = 0; x < Px; x++)
            {
                Color c;
                if (!pal.TryGetValue(rows[y][x], out c)) c = new Color(0, 0, 0, 0);
                tex.SetPixel(x, Px - 1 - y, c);
            }
        tex.Apply();
        s = Sprite.Create(tex, new Rect(0, 0, Px, Px), new Vector2(0.5f, 0.5f), Px, 0, SpriteMeshType.FullRect);
        drawn[key] = s;
        return s;
    }

    static readonly Color Outline = new Color(0.17f, 0.12f, 0.15f);

    static readonly string[][] WaterRows =
    {
        new[] { "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWLLLWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWLLLWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW",
                "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWLLLLWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWLL", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW" },
        new[] { "WWWWWWWWWWWWWWWW", "WWWWWWWWLLLWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WLLWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWLLLWW",
                "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWLLLWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW" },
        new[] { "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWLLLWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW",
                "WWLLLWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWLLLLWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW", "WWWWWWWWWWWWWWWW" },
    };

    public static Sprite Water(int variant)
    {
        var pal = new Dictionary<char, Color> { { 'W', new Color(0.27f, 0.55f, 0.86f) }, { 'L', new Color(0.62f, 0.82f, 0.98f) } };
        return FromRows("water" + variant, WaterRows[variant % WaterRows.Length], pal);
    }

    static readonly string[] RockRows =
    {
        "................",
        "................",
        "................",
        "......OOOOO.....",
        "....OOGGGGGOO...",
        "...OGGGLGGGGGO..",
        "...OGLLGGGXGGO..",
        "..OGGGGGGXXGGGO.",
        "..OGGXGGGGGGGGO.",
        "..OGXXGGGGLGGGO.",
        "..OGGGGGGGGGXGO.",
        "..ODGGGGGXGGGDO.",
        "...ODDGGGGGDDO..",
        "....OODDDDDOO...",
        "......OOOOO.....",
        "................",
    };

    // 矿石的颜色：1 铜，2 铁，3 银，4 金
    static readonly Color[] OreColor =
    {
        Color.white, new Color(0.86f, 0.50f, 0.25f), new Color(0.55f, 0.32f, 0.28f), new Color(0.92f, 0.95f, 1.00f), new Color(1.00f, 0.84f, 0.20f),
    };

    public static Sprite Rock(int level)
    {
        level = Mathf.Clamp(level, 1, 4);
        float k = level == 2 ? 0.8f : 1f;   // 铁矿的石头颜色深一些
        var pal = new Dictionary<char, Color>
        {
            { 'O', Outline }, { 'G', new Color(0.58f, 0.58f, 0.62f) * k }, { 'L', new Color(0.76f, 0.76f, 0.80f) * k },
            { 'D', new Color(0.42f, 0.42f, 0.47f) * k }, { 'X', OreColor[level] },
        };
        foreach (var key in new List<char>(pal.Keys)) { Color c = pal[key]; c.a = 1f; pal[key] = c; }
        return FromRows("rock" + level, RockRows, pal);
    }

    public static Sprite Rubble()
    {
        string[] rows =
        {
            "................", "................", "................", "................", "................", "................",
            "................", "................", "................", "......OOO.......", ".....OGGGO..OO..", "..OO.ODDDO.OGGO.",
            ".OGGO.OOO..ODDO.", ".ODDO........OO.", "..OO............", "................",
        };
        var pal = new Dictionary<char, Color> { { 'O', Outline }, { 'G', new Color(0.62f, 0.62f, 0.66f) }, { 'D', new Color(0.45f, 0.45f, 0.50f) } };
        return FromRows("rubble", rows, pal);
    }

    static readonly string[] FishRows =
    {
        "................",
        "................",
        "................",
        "................",
        "................",
        ".....OOOOO....OO",
        "...OOFFFFFOO.OFO",
        "..OFEFFFFFFFOOFO",
        ".OFFFFFFFFFFFFFO",
        "..OBBBBBBBBBOOBO",
        "...OOBBBBBOO.OBO",
        ".....OOOOO....OO",
        "................",
        "................",
        "................",
        "................",
    };

    // 鱼的颜色：1 鲫鱼，2 鲤鱼，3 鳜鱼，4 金鲤
    static readonly Color[] FishColor =
    {
        Color.white, new Color(0.55f, 0.60f, 0.55f), new Color(0.80f, 0.45f, 0.30f), new Color(0.50f, 0.55f, 0.30f), new Color(1.00f, 0.75f, 0.15f),
    };

    public static Sprite Fish(int level)
    {
        level = Mathf.Clamp(level, 1, 4);
        Color body = FishColor[level];
        var pal = new Dictionary<char, Color> { { 'O', Outline }, { 'F', body }, { 'B', Color.Lerp(body, Color.white, 0.45f) }, { 'E', Outline } };
        return FromRows("fish" + level, FishRows, pal);
    }

    public static Sprite Rod()
    {
        string[] rows =
        {
            "..............OB", ".............OBO", "............OBO.", "...........OBO..", "..........OBO..S",
            ".........OBO...S", "........OBO....S", ".......OBO.....S", "......OBO......S", ".....OBO.......S",
            "....OBO........S", "...OBO.......OOO", "..OHO........OGO", ".OHHO........OOO", "OHHO............", "OOO.............",
        };
        var pal = new Dictionary<char, Color>
        {
            { 'O', Outline }, { 'B', new Color(0.72f, 0.52f, 0.30f) }, { 'H', new Color(0.45f, 0.30f, 0.18f) },
            { 'S', new Color(0.90f, 0.90f, 0.90f) }, { 'G', new Color(0.85f, 0.85f, 0.88f) },
        };
        return FromRows("rod", rows, pal);
    }

    public static Sprite Hook()
    {
        string[] rows =
        {
            "................", "......OOO.......", "......OGO.......", ".......O........", ".......OG.......", ".......OG.......",
            ".......OG.......", ".......OG.......", ".......OG.......", "..OO...OG.......", "..OGO..OG.......", "...OGOOGO.......",
            "....OGGO........", ".....OO.........", "................", "................",
        };
        var pal = new Dictionary<char, Color> { { 'O', Outline }, { 'G', new Color(0.86f, 0.55f, 0.30f) } };
        return FromRows("hook", rows, pal);
    }

    // 树场的树：1 级普通绿树，2 级秋色树，3 级红褐色，4 级深紫色（乌木）
    public static Sprite TreeSprite(int level) { return Town(level == 2 ? 3 : 4, 2); }

    public static Color TreeTint(int level)
    {
        switch (level)
        {
            case 3: return new Color(0.95f, 0.55f, 0.45f);
            case 4: return new Color(0.55f, 0.45f, 0.70f);
            default: return Color.white;
        }
    }

    /// <summary>道具的图：有现成的图就返回 true，tint 是要叠加的颜色。</summary>
    public static bool ItemSprite(int item, out Sprite s, out Color tint)
    {
        tint = Color.white;
        s = null;
        if (item >= Data.Wood && item < Data.Wood + 4) { s = Town(10, 8); tint = TreeTint(item - Data.Wood + 1); if (item == Data.Wood + 1) tint = new Color(1f, 0.8f, 0.5f); }
        else if (item >= Data.Ore && item < Data.Ore + 4) s = Rock(item - Data.Ore + 1);
        else if (item >= Data.FishItem && item < Data.FishItem + 4) s = Fish(item - Data.FishItem + 1);
        else if (item == Data.HookItem) s = Hook();
        else if (item == 1) s = Town(10, 7);   // 蜂蜜：蜂箱
        return s != null;
    }

    /// <summary>工具的图。kind 见 Gear。</summary>
    public static Sprite ToolSprite(int kind)
    {
        switch (kind)
        {
            case Gear.Can: return Town(11, 10);
            case Gear.Hoe: return Town(8, 9);
            case Gear.Axe: return Town(7, 10);
            case Gear.Pick: return Town(7, 9);
            default: return Rod();
        }
    }

    /// <summary>在 IMGUI 里画一个精灵。</summary>
    public static void DrawSprite(Rect r, Sprite s, Color tint)
    {
        if (s == null) return;
        Texture2D tex = s.texture;
        Rect tr = s.textureRect;
        var uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
        Color old = GUI.color;
        GUI.color = tint;
        GUI.DrawTextureWithTexCoords(r, tex, uv);
        GUI.color = old;
    }
}
