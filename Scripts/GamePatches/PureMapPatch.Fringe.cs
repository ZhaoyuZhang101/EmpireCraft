using System.Collections.Generic;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 城市精细层：城郊过渡带(用户 2026-10-16："城市区和背景的地形不存在什么过渡"，演示版看过说"可以，移植进游戏")。
// 从城边(精细图上画了城的格子：街坊、城墙、大道、新城区)往外量格数，加一点噪声，边不跟着格子走：
//   · 几丛树林；田和人家都归到村镇里，不撒在城边；
//   · 地面颜色从城边的土黄绿慢慢过渡回国色。
// 只画在本城或无主的陆地上；画在村镇、田块、小路之前，它们照旧压在上面。
public partial class PureMapPatch
{
    private const int FringeReach = 7;
    private static readonly Color32 FringeSoft = Rgb(104, 128, 78), FringeWood = Rgb(72, 108, 64), FringeWoodLit = Rgb(88, 126, 74);

    // 二维值噪声(0~1)
    private static float DetailNoise2(float x, float y, float cell, long seed)
    {
        float fx = x / cell, fy = y / cell;
        int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy);
        float sx = fx - ix, sy = fy - iy;
        sx = sx * sx * (3f - 2f * sx);
        sy = sy * sy * (3f - 2f * sy);
        float a = DetailHash(seed, ix, iy), b = DetailHash(seed, ix + 1, iy), c = DetailHash(seed, ix, iy + 1), d = DetailHash(seed, ix + 1, iy + 1);
        return Mathf.Lerp(Mathf.Lerp(a, b, sx), Mathf.Lerp(c, d, sx), sy);
    }

    private static void DrawFringe(Canvas c, DetailStyle style, Color32 tint, long seed)
    {
        int s = DetailScale, w = c.W, h = c.H;
        SoftenRough(c, tint, seed);
        // 每格离城边几格(四邻广度优先，至多 FringeReach)
        var dist = new int[w * h];
        var queue = new Queue<int>();
        for (int ty = 0; ty < h; ty++)
        for (int tx = 0; tx < w; tx++)
        {
            int i = ty * w + tx;
            byte kind = c.Kind(tx * s + s / 2, ty * s + s / 2);
            bool city = kind is not (KEmpty or KWater or KOff or KPath);
            dist[i] = city ? 0 : int.MaxValue;
            if (city) queue.Enqueue(i);
        }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue(), x = i % w, y = i / w, d = dist[i];
            if (d >= FringeReach) continue;
            void Visit(int nx, int ny)
            {
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) return;
                int j = ny * w + nx;
                if (dist[j] <= d + 1) return;
                dist[j] = d + 1;
                queue.Enqueue(j);
            }
            Visit(x + 1, y);
            Visit(x - 1, y);
            Visit(x, y + 1);
            Visit(x, y - 1);
        }
        for (int py = 0; py < c.PH; py++)
        for (int px = 0; px < c.PW; px++)
        {
            if (c.Kind(px, py) != KEmpty || !c.FortLand(px, py)) continue;
            int baseDist = dist[py / s * w + px / s];
            if (baseDist <= 0 || baseDist > FringeReach) continue;
            float d = baseDist - 0.5f + (DetailNoise2(px, py, 7f, seed + 600) - 0.5f) * 2.2f;
            if (d > 6.5f) continue;
            // 地色往城边过渡：城边是土黄绿，往外慢慢回到国色
            float k = Mathf.Max(0f, 1f - d / 6.5f);
            Color32 under = c.Pixels[py * c.PW + px];
            Color32 ground = Lerp(under.a > 0 ? under : tint, FringeSoft, 0.5f * k * k * (3f - 2f * k));
            // 紧挨着街坊的两格多：城里的地色参差着淡出去，不在地块边上齐齐切断
            if (d < 2.4f && c.Block.a > 0) ground = Lerp(ground, c.Block, 0.85f * (1f - d / 2.4f));
            // 越往外越透，到外圈与底下的地图分不出界线
            byte alpha = (byte)(255f * Mathf.Clamp01(k * 2.5f));
            ground.a = under.a > alpha ? under.a : alpha;
            c.Pixels[py * c.PW + px] = ground;
            if (d < 1.2f || !c.Land(px, py)) continue;
            // 几丛树林
            if (DetailNoise2(px, py, 12f, seed + 602) > 0.66f)
            {
                c.Put(px, py, DetailHash(seed, px, py, 603) < 0.5f ? FringeWood : FringeWoodLit, KEmpty);
                continue;
            }
        }
    }

    // 山边：地形是一格一个颜色，山格深、平地浅，近看就是一块块方砖。本城空地上挨着山的格按邻格的颜色揉开，
    // 取色的位置再加一点噪声，山脚参差着淡出去
    private static void SoftenRough(Canvas c, Color32 tint, long seed)
    {
        int s = DetailScale, w = c.W, h = c.H;
        var shade = new Color32[(w + 2) * (h + 2)];
        var rough = new bool[(w + 2) * (h + 2)];
        for (int ty = -1; ty <= h; ty++)
        for (int tx = -1; tx <= w; tx++)
        {
            WorldTile tile = World.world.GetTile(c.X0 + tx, c.Y0 + ty);
            int i = (ty + 1) * (w + 2) + tx + 1;
            if (tile?.Type == null || tile.Type.liquid) continue;
            shade[i] = Shade(tile, tint);
            rough[i] = tile.Type.mountains || tile.Type.block || tile.Type.rocks;
        }
        for (int ty = 0; ty < h; ty++)
        for (int tx = 0; tx < w; tx++)
        {
            int at = (ty + 1) * (w + 2) + tx + 1;
            if (shade[at].a == 0) continue;
            bool near = false;
            for (int oy = -1; oy <= 1 && !near; oy++)
            for (int ox = -1; ox <= 1 && !near; ox++) near = rough[at + oy * (w + 2) + ox];
            if (!near) continue;
            for (int sy = 0; sy < s; sy++)
            for (int sx = 0; sx < s; sx++)
            {
                int px = tx * s + sx, py = ty * s + sy;
                if (c.Kind(px, py) != KEmpty || c.Pixels[py * c.PW + px].a != 0 || !c.FortLand(px, py)) continue;
                float fx = (px + 0.5f) / s + 0.5f + (DetailNoise2(px, py, 4f, seed + 620) - 0.5f) * 0.9f;
                float fy = (py + 0.5f) / s + 0.5f + (DetailNoise2(px, py, 4f, seed + 621) - 0.5f) * 0.9f;
                int ix = Mathf.Clamp(Mathf.FloorToInt(fx), 0, w), iy = Mathf.Clamp(Mathf.FloorToInt(fy), 0, h);
                float u = fx - ix, v = fy - iy;
                Color32 Pick(int x, int y)
                {
                    Color32 found = shade[y * (w + 2) + x];
                    return found.a == 0 ? shade[at] : found;
                }
                // 往图边上淡出去，不露出一条直边
                float edge = Mathf.Min(Mathf.Min(px, c.PW - 1 - px), Mathf.Min(py, c.PH - 1 - py)) / (float)s;
                Color32 mixed = Lerp(Lerp(Pick(ix, iy), Pick(ix + 1, iy), u), Lerp(Pick(ix, iy + 1), Pick(ix + 1, iy + 1), u), v);
                mixed.a = (byte)(255f * Mathf.Clamp01(edge / 6f));
                c.Pixels[py * c.PW + px] = mixed;
            }
        }
    }
}
