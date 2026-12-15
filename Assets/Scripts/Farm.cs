// 田地：种、浇水、生长、收获、换季枯萎。
using UnityEngine;

[System.Serializable]
public class Plot
{
    public int crop = -1;   // -1 表示空地
    public int growth;      // 已经长了几天
    public bool watered;    // 今天浇过水没有
}

public class Farm
{
    public Plot[] plots = new Plot[Cfg.W * Cfg.H];
    readonly SpriteRenderer[] cropSr = new SpriteRenderer[Cfg.W * Cfg.H];
    readonly World w;
    readonly Transform root;

    public Farm(World world, Transform parent)
    {
        w = world;
        root = new GameObject("Crops").transform;
        root.SetParent(parent, false);
        for (int x = 0; x < Cfg.W; x++)
            for (int y = 0; y < Cfg.H; y++)
            {
                int i = Idx(x, y);
                plots[i] = new Plot();
                if (w.t[x, y] != Tile.Soil) continue;
                cropSr[i] = Art.Make("Crop", Art.Crop(0, 0), Color.white, World.ToWorld(x, y), 1f, 1, root);
                cropSr[i].enabled = false;
            }
    }

    public static int Idx(int x, int y) { return x + y * Cfg.W; }

    /// <summary>锄头新开垦出一块田：给它配上画作物的精灵。</summary>
    public void AddSoil(int x, int y)
    {
        int i = Idx(x, y);
        if (cropSr[i] == null)
        {
            cropSr[i] = Art.Make("Crop", Art.Crop(0, 0), Color.white, World.ToWorld(x, y), 1f, 1, root);
            cropSr[i].enabled = false;
        }
        Refresh(i);
    }

    /// <summary>浇一格。种了东西、今天还没浇过才算数。</summary>
    public bool Water(int x, int y)
    {
        if (!w.InBounds(x, y) || w.t[x, y] != Tile.Soil) return false;
        int i = Idx(x, y);
        Plot p = plots[i];
        if (p.crop < 0 || p.watered || p.growth >= Data.Crops[p.crop].days) return false;
        p.watered = true;
        Refresh(i);
        return true;
    }

    public void Clear()
    {
        for (int i = 0; i < plots.Length; i++) plots[i] = new Plot();
        RefreshAll();
    }

    /// <summary>玩家在一块田上按 E：空地就种，熟了就收，没浇水就浇水。</summary>
    public void Interact(int x, int y)
    {
        Game g = Game.I;
        int i = Idx(x, y);
        Plot p = plots[i];
        if (p.crop < 0)
        {
            int s = g.player.selSeed;
            if (s < 0 || g.seeds[s] <= 0) { g.Say("没有种子了，去杂货店找老周买，或按 Q 换一种"); return; }
            CropDef d = Data.Crops[s];
            if (d.season != g.Season) { g.Say(d.name + "是" + Cfg.SeasonNames[d.season] + "季作物，现在种不了"); return; }
            g.seeds[s]--;
            p.crop = s; p.growth = 0; p.watered = false;
            g.Say("种下了" + d.name + "，记得每天浇水");
        }
        else
        {
            CropDef d = Data.Crops[p.crop];
            if (p.growth >= d.days)
            {
                g.crops[p.crop]++;
                g.harvested++;
                g.Say("收获了" + d.name);
                p.crop = -1; p.growth = 0; p.watered = false;
            }
            else if (!p.watered) { p.watered = true; g.Say("浇了水"); }
            else g.Say(d.name + "今天浇过水了，还要 " + (d.days - p.growth) + " 天成熟");
        }
        Refresh(i);
    }

    /// <summary>过夜：当天浇过水的作物长一天。</summary>
    public void NightGrow()
    {
        for (int i = 0; i < plots.Length; i++)
        {
            Plot p = plots[i];
            if (p.crop < 0) continue;
            if (p.watered) p.growth = Mathf.Min(Data.Crops[p.crop].days, p.growth + 1);
            p.watered = false;
        }
    }

    /// <summary>换季：不属于新季节的作物枯萎。返回枯萎的块数。</summary>
    public int Wither(int season)
    {
        int n = 0;
        for (int i = 0; i < plots.Length; i++)
        {
            Plot p = plots[i];
            if (p.crop < 0 || Data.Crops[p.crop].season == season) continue;
            p.crop = -1; p.growth = 0; p.watered = false;
            n++;
        }
        return n;
    }

    public void RefreshAll() { for (int i = 0; i < plots.Length; i++) Refresh(i); }

    void Refresh(int i)
    {
        if (cropSr[i] == null) return;
        int x = i % Cfg.W, y = i / Cfg.W;
        Plot p = plots[i];
        w.sr[x, y].color = w.TileColor(x, y, p.watered);
        if (p.crop < 0) { cropSr[i].enabled = false; return; }
        CropDef d = Data.Crops[p.crop];
        // 生长进度换成图集里的 5 个阶段：0 刚种下 … 4 成熟
        int stage = p.growth >= d.days ? 4 : Mathf.Clamp(Mathf.RoundToInt(p.growth / (float)d.days * 4f), 0, 3);
        cropSr[i].enabled = true;
        cropSr[i].sprite = Art.Crop(p.crop, stage);
    }
}
