using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 城市精细层：城堡(见 CastleSystem，照 2026-12-27 定的近看参考图)，正俯视，一格 4×4 像素，太阳在西北：
//   · 木堡：土丘上一圈木栅、一座木楼；石堡：石山头上一圈石墙、四角圆塔、中间主楼；大堡：里外两圈墙，外面一道水壕；
//   · 废堡：断墙、院里长草；
//   · 城丢了堡还在守：堡外有兵的画一圈浅壕，围死的外面再画营帐和围城方的旗。
// 下面 dy 是往南数的(同地标)，落到画布上翻过来
public partial class PureMapPatch
{
    private static readonly Color32 KeepStone = Rgb(146, 140, 130), KeepLight = Rgb(176, 170, 160), KeepDark = Rgb(112, 108, 100), KeepYard = Rgb(190, 184, 170),
        KeepSlate = Rgb(96, 98, 112), KeepHall = Rgb(152, 82, 66), KeepChapel = Rgb(118, 114, 126), KeepGrass = Rgb(132, 168, 104), KeepWood = Rgb(122, 86, 52),
        KeepWoodDark = Rgb(84, 58, 36), KeepDirt = Rgb(190, 164, 118), KeepWater = Rgb(82, 134, 186), KeepRock = Rgb(134, 130, 118), KeepThatch = Rgb(206, 150, 74),
        KeepRubble = Rgb(214, 208, 196), KeepTent = Rgb(226, 218, 196), KeepPole = Rgb(60, 50, 40);

    // 哪一国的旗色(同国家图层的底色)
    internal static Color32 FlagColor(Kingdom kingdom)
    {
        if (kingdom?.getColor() is not { } color) return Rgb(196, 52, 44);
        Color32 flag = MapTone.Nation(color.getColorBorderInsideAlpha32());
        return new Color32(flag.r, flag.g, flag.b, 255);
    }

    private sealed class KeepBrush
    {
        public Canvas C;
        public int Cx, Cy;
        public long Seed;

        public void Put(int dx, int dy, Color32 color, byte kind = KFixed)
        {
            int px = Cx + dx, py = Cy - dy;
            if (C.In(px, py) && C.FortLand(px, py)) C.Put(px, py, color, kind);
        }

        public float Hash(int dx, int dy, int salt) => DetailHash(Seed + dx * 131L + dy * 7919L, salt);

        public void Shade(int dx, int dy)
        {
            int px = Cx + dx, py = Cy - dy;
            if (C.In(px, py) && C.FortLand(px, py)) C.Put(px, py, new Color32(24, 20, 16, 72), KFixed);
        }

        public void Box(int x0, int y0, int x1, int y1, Color32 color)
        {
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                Put(x, y, color);
        }

        // 一圈墙：雉堞深浅相间，里面一道影子
        public void Wall(int x0, int y0, int x1, int y1)
        {
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if (x == x0 || x == x1 || y == y0 || y == y1) Put(x, y, (x + y) % 2 == 0 ? KeepLight : KeepStone);
                else if (x == x0 + 1 || x == x1 - 1 || y == y0 + 1 || y == y1 - 1) Put(x, y, KeepDark);
            }
        }

        public void Dome(int cx, int cy, float r, Color32 color)
        {
            int reach = Mathf.CeilToInt(r);
            for (int y = -reach; y <= reach; y++)
            for (int x = -reach; x <= reach; x++)
                if (x * x + y * y <= r * r) Put(cx + x, cy + y, Darker(color, x + y < 0 ? 1.28f : x + y > 0 ? 0.74f : 1f));
        }

        // 四坡顶：北坡最亮，南坡最暗
        public void Hip(int x0, int y0, int x1, int y1, Color32 color)
        {
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int least = Mathf.Min(Mathf.Min(y - y0, x - x0), Mathf.Min(x1 - x, y1 - y));
                Put(x, y, Darker(color, least == y1 - y && y > (y0 + y1) / 2 ? 0.72f : least == x1 - x && x > (x0 + x1) / 2 ? 0.86f : least == x - x0 ? 1.12f : 1.3f));
            }
        }

        // 两坡长屋：along 正脊东西走向
        public void Gable(int x0, int y0, int x1, int y1, Color32 color, bool along)
        {
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float side = along ? y - (y0 + y1) / 2f : x - (x0 + x1) / 2f;
                Put(x, y, Darker(color, side < 0f ? 1.18f : side == 0f ? 1.32f : 0.82f));
            }
            for (int x = x0 + 1; x <= x1 + 1; x++) Shade(x, y1 + 1);
            for (int y = y0 + 1; y <= y1; y++) Shade(x1 + 1, y);
        }

        public void Flag(int x, int y, Color32 color)
        {
            for (int i = 0; i < 5; i++) Put(x, y - i, KeepPole);
            for (int i = 1; i <= 3; i++)
            {
                Put(x + i, y - 4, color);
                Put(x + i, y - 3, Darker(color, 0.86f));
            }
        }

        // 土丘、山头：顶上平，坡上西北亮、东南暗，边缘毛
        public void Slope(float top, float edge, Color32 color)
        {
            float a = Hash(0, 0, 1) * 6.28f, b = Hash(0, 0, 2) * 6.28f;
            int reach = Mathf.CeilToInt(edge) + 3;
            for (int y = -reach; y <= reach; y++)
            for (int x = -reach; x <= reach; x++)
            {
                float far = Mathf.Sqrt(x * x + y * y), angle = Mathf.Atan2(y, x);
                if (far >= edge + 1.3f * Mathf.Sin(3f * angle + a) + 0.9f * Mathf.Sin(7f * angle + b)) continue;
                float light = far < top ? 1f : 1f - (x + y < 0 ? 0.16f : 0.28f) * (x + y) / Mathf.Max(1f, far) / 1.42f;
                if (far > top && (int)far % 3 == 0) light *= 0.93f;
                Put(x, y, Darker(color, light * (0.96f + 0.08f * Hash(x, y, 3))));
            }
        }
    }

    private static void DrawCastles(Canvas c, UrbanFabric.Geometry g)
    {
        bool spill = c.Spill;
        c.Spill = true;
        foreach (CastleData castle in g.Castles)
        {
            var b = new KeepBrush { C = c, Cx = (castle.x - c.X0) * DetailScale + DetailScale / 2, Cy = (castle.y - c.Y0) * DetailScale + DetailScale / 2, Seed = castle.id * 7349L + 11L };
            Castle(b, castle);
        }
        c.Spill = spill;
    }

    private static void Castle(KeepBrush b, CastleData castle)
    {
        int level = Mathf.Clamp(castle.level, 1, 3), state = CastleSystem.State(castle);
        if (castle.ruined_at >= 0d)
        {
            RuinedCastle(b, level);
            return;
        }
        if (state != CastleRules.Loose) Siege(b, CastleSystem.Reach(level) * DetailScale + (level == 1 ? 9 : 11), state == CastleRules.Invested, FlagColor(CastleSystem.WatcherOf(castle)));
        Color32 flag = FlagColor(CastleSystem.OwnerOf(castle));
        if (level == 1)
        {
            b.Slope(6f, 10f, Rgb(138, 156, 92));
            for (int y = -7; y <= 7; y++)
            for (int x = -7; x <= 7; x++)
            {
                float far = Mathf.Sqrt(x * x + y * y);
                if (far > 6.6f) continue;
                b.Put(x, y, far <= 5.4f ? KeepDirt : ((int)(Mathf.Atan2(y, x) * 9f) & 1) != 0 ? KeepWood : KeepWoodDark);
            }
            b.Box(-1, 6, 1, 11, KeepDirt);
            b.Box(-3, -4, 3, 2, KeepWoodDark);
            b.Hip(-2, -3, 2, 1, KeepThatch);
            for (int i = 0; i < 6; i++) b.Shade(4, -3 + i);
            b.Flag(0, -3, flag);
            return;
        }
        bool great = level == 3;
        int r = great ? 13 : 9;
        if (great)
        {
            for (int y = -21; y <= 21; y++)
            for (int x = -21; x <= 21; x++)
            {
                float far = Mathf.Sqrt(x * x + y * y);
                if (far >= 18.4f && far <= 20.6f) b.Put(x, y, (x + 2 * y) % 7 != 0 ? KeepWater : Rgb(120, 166, 208));
            }
            b.Slope(16f, 18.2f, Rgb(150, 160, 112));
        }
        else b.Slope(11f, 14.5f, KeepRock);
        b.Box(-r, -r, r, r, KeepYard);
        for (int y = -r + 2; y <= r - 2; y++)
        for (int x = -r + 2; x <= r - 2; x++)
            if (b.Hash(x, y, 4) < 0.09f) b.Put(x, y, KeepGrass);
        b.Wall(-r, -r, r, r);
        if (great)
        {
            b.Wall(-8, -9, 8, 5);
            foreach (int x in new[] { -8, 8 })
            foreach (int y in new[] { -9, 5 })
                b.Dome(x, y, 1.8f, KeepSlate);
            b.Box(-1, 4, 1, 5, KeepYard);
            b.Gable(-r + 3, 8, -3, 10, KeepHall, true);
            b.Gable(4, 8, r - 3, 10, KeepHall, true);
            b.Gable(-6, -6, -5, 2, KeepHall, false);
            b.Gable(5, -5, 6, 0, KeepChapel, false);
            b.Wall(-3, -7, 3, 0);
            b.Hip(-2, -6, 2, -1, KeepSlate);
        }
        else
        {
            b.Gable(-6, -4, -5, 4, KeepHall, false);
            b.Gable(5, -1, 6, 4, KeepChapel, false);
            b.Wall(-3, -6, 3, 1);
            b.Hip(-2, -5, 2, 0, KeepSlate);
        }
        for (int i = 1; i < 6; i++) b.Shade(4, -6 + i);
        b.Box(-1, r - 1, 1, r + (great ? 6 : 5), KeepDirt);
        foreach (int x in new[] { -r + 1, r - 1 })
        foreach (int y in new[] { -r + 1, r - 1 })
            b.Dome(x, y, great ? 2.4f : 2f, KeepSlate);
        b.Dome(-3, r - 1, 1.6f, KeepStone);
        b.Dome(3, r - 1, 1.6f, KeepStone);
        b.Flag(3, great ? -7 : -6, flag);
    }

    private static void RuinedCastle(KeepBrush b, int level)
    {
        int r = level == 1 ? 5 : level == 3 ? 13 : 9;
        b.Slope(r + 2f, r + 5f, level == 1 ? Rgb(138, 156, 92) : KeepRock);
        for (int y = -r; y <= r; y++)
        for (int x = -r; x <= r; x++)
        {
            if (Math.Max(Math.Abs(x), Math.Abs(y)) >= r - 1)
            {
                bool standing = Mathf.Sin(x * 0.55f + 1f) + Mathf.Sin(y * 0.5f) > -0.1f;
                b.Put(x, y, !standing ? Darker(KeepRock, 0.8f) : level == 1 ? (x + y) % 2 == 0 ? KeepWood : KeepWoodDark : (x + y) % 2 == 0 ? KeepLight : KeepRubble);
            }
            else b.Put(x, y, b.Hash(x, y, 5) < 0.06f ? Rgb(92, 88, 82) : b.Hash(x, y, 6) < 0.72f ? KeepGrass : Darker(KeepYard, 0.86f));
        }
        if (level == 1) return;
        b.Wall(-3, -5, 3, 1);
        b.Box(-1, -3, 1, -1, Rgb(70, 66, 60));
        b.Box(1, -1, 3, 1, KeepGrass);
    }

    // 一圈浅壕(隔一段留个口子)；围死的外面七处营帐，隔一处插旗
    private static void Siege(KeepBrush b, int radius, bool camps, Color32 flag)
    {
        for (int i = 0; i < 720; i++)
        {
            float a = i * Mathf.PI / 360f;
            if ((int)(a * 14f) % 5 == 0) continue;
            float cos = Mathf.Cos(a), sin = Mathf.Sin(a);
            b.Put(Mathf.RoundToInt(radius * cos), Mathf.RoundToInt(radius * sin), Rgb(108, 84, 56));
            b.Put(Mathf.RoundToInt((radius + 1) * cos), Mathf.RoundToInt((radius + 1) * sin), Rgb(204, 180, 134));
        }
        if (!camps) return;
        for (int i = 0; i < 7; i++)
        {
            float a = i * 0.898f + 0.35f;
            int x = Mathf.RoundToInt((radius + 6) * Mathf.Cos(a)), y = Mathf.RoundToInt((radius + 6) * Mathf.Sin(a));
            for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
                if (dx * dx + dy * dy <= 17) b.Put(x + dx, y + dy, KeepDirt);
            b.Dome(x - 2, y - 1, 1.4f, KeepTent);
            b.Dome(x + 2, y + 1, 1.4f, KeepTent);
            b.Dome(x - 1, y + 3, 1.4f, KeepTent);
            if (i % 2 == 0) b.Flag(x + 3, y - 2, flag);
        }
    }
}
