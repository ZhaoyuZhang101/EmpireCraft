using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 城市精细层：修道院与大学(见 AbbeySystem，照 2026-12-30 定的参考图)，正俯视，笔法同城堡(KeepBrush，dy 往南数)：
//   · 小修道院：十字形教堂、南边回廊院、几垄田；大修道院：外面一圈墙，钟楼、教堂、带水井的回廊院、两座附屋；
//   · 没收改作庄园的：断墙、庄园大屋、国王的旗，田还在；
//   · 大学：两座方院、一座礼堂、一座金尖顶的藏书楼，嵌在城区里；
//   · 刚遭劫的着火冒烟。
public partial class PureMapPatch
{
    private static readonly Color32 AbbeyRoof = Rgb(150, 92, 72), AbbeyBarn = Rgb(150, 120, 90), CloisterLight = Rgb(196, 150, 110), CloisterStone = Rgb(176, 130, 96),
        CloisterDark = Rgb(148, 110, 84), AbbeyField = Rgb(196, 170, 96), AbbeyFurrow = Rgb(150, 150, 84), AbbeyTree = Rgb(84, 122, 66),
        SchoolGround = Rgb(198, 188, 164), SchoolSpire = Rgb(206, 170, 84);

    private static void DrawAbbeys(Canvas c, UrbanFabric.Geometry g)
    {
        if (g == null || g.Abbeys.Count == 0) return;
        bool spill = c.Spill;
        c.Spill = true;
        foreach (AbbeyData site in g.Abbeys)
        {
            var b = new KeepBrush { C = c, Cx = (site.x - c.X0) * DetailScale + DetailScale / 2, Cy = (site.y - c.Y0) * DetailScale + DetailScale / 2, Seed = site.id * 6151L + 29L };
            if (site.kind == AbbeyData.School) School(b);
            else if (site.seized_at >= 0d) Manor(b, site.kind == AbbeyData.Great, FlagColor(c.City?.kingdom));
            else
            {
                bool great = site.kind == AbbeyData.Great;
                if (great) GreatAbbey(b);
                else SmallAbbey(b);
                if (VikingSystem.Burning(c.City, out bool abbey) && abbey) Blaze(b, great);
            }
        }
        c.Spill = spill;
    }

    private static void Cloister(KeepBrush b, int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y <= y1; y++)
        for (int x = x0; x <= x1; x++)
        {
            int inner = Mathf.Min(Mathf.Min(x - x0, x1 - x), Mathf.Min(y - y0, y1 - y));
            b.Put(x, y, inner == 0 ? (x + y) % 2 == 0 ? CloisterLight : CloisterStone : inner == 1 ? CloisterDark : inner == 2 ? CloisterLight : KeepGrass);
        }
    }

    private static void Furrows(KeepBrush b, int x0, int y0, int x1, int rows)
    {
        for (int i = 0; i < rows; i++) b.Box(x0, y0 + i, x1, y0 + i, i % 2 == 0 ? AbbeyField : AbbeyFurrow);
    }

    private static void Grove(KeepBrush b, params int[] at)
    {
        for (int i = 0; i + 1 < at.Length; i += 2)
        {
            b.Shade(at[i] + 2, at[i + 1] + 1);
            b.Dome(at[i], at[i + 1], 1.6f, AbbeyTree);
        }
    }

    private static void SmallAbbey(KeepBrush b)
    {
        Furrows(b, -17, 11, 3, 8);
        b.Box(-10, -11, 10, 9, Darker(KeepYard, 0.96f));
        b.Gable(-8, -7, 7, -4, AbbeyRoof, true);
        b.Gable(1, -10, 4, -1, AbbeyRoof, false);
        b.Box(-9, -8, -7, -3, KeepYard);
        Cloister(b, -8, -1, 1, 7);
        b.Box(4, 2, 5, 17, KeepDirt);
        Grove(b, -14, -12, 14, -10, 14, 6, 9, 13);
    }

    private static void GreatAbbey(KeepBrush b)
    {
        Furrows(b, -20, 21, 12, 5);
        b.Box(-20, -19, 20, 19, KeepYard);
        for (int y = -17; y <= 17; y++)
        for (int x = -18; x <= 18; x++)
            if (b.Hash(x, y, 4) < 0.16f) b.Put(x, y, KeepGrass);
        b.Wall(-21, -20, 21, 19);
        b.Box(-1, 18, 1, 25, KeepDirt);
        b.Gable(-15, -11, 16, -6, AbbeyRoof, true);
        b.Gable(3, -16, 8, -1, AbbeyRoof, false);
        b.Box(-18, -13, -14, -4, KeepLight);
        b.Hip(-18, -13, -14, -9, KeepSlate);
        Cloister(b, -13, -3, 2, 13);
        b.Dome(-6, 5, 1.6f, KeepWater);
        b.Gable(7, 3, 17, 7, AbbeyBarn, true);
        b.Gable(7, 11, 17, 15, AbbeyBarn, true);
        Grove(b, 14, -14, -17, 16);
    }

    private static void Manor(KeepBrush b, bool great, Color32 flag)
    {
        Furrows(b, -17, great ? 21 : 11, great ? 12 : 3, great ? 5 : 8);
        int r = great ? 18 : 10;
        for (int i = -r; i <= r; i++)
        {
            if (b.Hash(i, 0, 5) < 0.5f) b.Put(i, -r, (i & 1) == 0 ? KeepLight : KeepRubble);
            if (b.Hash(0, i, 6) < 0.5f) b.Put(-r, i, (i & 1) == 0 ? KeepLight : KeepRubble);
            if (b.Hash(i, 1, 7) < 0.3f) b.Put(r, i, KeepStone);
        }
        b.Box(-7, -5, 8, 5, KeepDirt);
        b.Gable(-7, -4, 8, 3, KeepHall, true);
        if (great) b.Gable(9, 7, 17, 11, AbbeyBarn, true);
        b.Flag(1, -4, flag);
        Grove(b, -13, -8, 13, -7, great ? -12 : 13, great ? 9 : 6);
    }

    private static void School(KeepBrush b)
    {
        b.Box(-22, -20, 22, 20, SchoolGround);
        for (int i = -22; i <= 22; i++)
        {
            b.Put(i, -20, Darker(SchoolGround, 0.84f));
            b.Put(i, 20, Darker(SchoolGround, 0.76f));
        }
        for (int i = -20; i <= 20; i++)
        {
            b.Put(-22, i, Darker(SchoolGround, 0.84f));
            b.Put(22, i, Darker(SchoolGround, 0.76f));
        }
        foreach (int x in new[] { -20, 2 })
        {
            b.Box(x + 5, -13, x + 13, -5, KeepGrass);
            b.Gable(x, -18, x + 18, -14, KeepSlate, true);
            b.Gable(x, -4, x + 18, 0, KeepSlate, true);
            b.Gable(x, -14, x + 4, -4, KeepSlate, false);
            b.Gable(x + 14, -14, x + 18, -4, KeepSlate, false);
            b.Box(x + 9, -13, x + 9, -5, KeepYard);
            b.Box(x + 6, -9, x + 12, -9, KeepYard);
        }
        b.Gable(-19, 6, 5, 13, AbbeyRoof, true);
        b.Box(9, 5, 17, 13, KeepLight);
        b.Hip(10, 6, 16, 12, SchoolSpire);
        b.Dome(13, 9, 2.2f, Rgb(232, 196, 104));
        Grove(b, -17, 17, -9, 17, -1, 17, 20, 17);
    }

    private static void Blaze(KeepBrush b, bool great)
    {
        int k = great ? 2 : 1;
        foreach ((int x, int y) in new[] { (-4, -7), (2, -10), (5, -5), (-6, 1) })
        {
            // 烟越高越散
            for (int i = 1; i <= 8; i++)
            for (int w = 0; w <= 1 + i / 4; w++)
                b.Put(x * k + i / 2 + w, y * k - 3 - i, new Color32(74, 70, 70, (byte)(170 - i * 17)));
            b.Box(x * k, y * k - 1, x * k + 1, y * k + 1, Rgb(240, 150, 50));
            b.Put(x * k, y * k - 2, Rgb(250, 220, 110));
        }
    }
}
