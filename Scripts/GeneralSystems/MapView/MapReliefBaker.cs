using System;
using System.Collections.Generic;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 照地形画出一张底图(水面、纸底、山形，垫在国色底下)和一张起伏图(背光压暗、受光提亮、高处偏深，盖在国色上面)。
// 纯算：只认每格是哪一类地形，不碰世界对象，后台跑(见 UI.Components.MapReliefOverlay)。y 往上，光从左上来
public static class MapReliefBaker
{
    // 地形的类：Other 是岩浆、灰雾这类，底图上空着，露出原来的样子
    public const byte Other = 0, Shallow = 1, Sea = 2, Ocean = 3, Sand = 4, Low = 5, High = 6, Loess = 7, Steppe = 8, Alpine = 9,
        Hill = 10, Mountain = 11, Summit = 12;

    // 各类的高低(只管画起伏)
    private static readonly float[] Heights = { 1.2f, 0.6f, 0.6f, 0.6f, 1f, 1.2f, 1.8f, 2.4f, 2.2f, 3f, 4f, 6.5f, 9f };
    private const float Steepest = 1.4f, HighFrom = 2.6f, HighSpan = 6f;
    // 山头之间至少隔几格(丘陵再宽两格)、山头多高(格)
    private const int PeakGap = 6;
    private const float PeakSize = 1.4f;

    public sealed class Result
    {
        // 不用画的为 null
        public Color32[] Sheet, Shade;
    }

    private struct Peak
    {
        public int X, Y, Height;
        public bool Low;
        public float Seed;
    }

    private static bool IsWater(byte kind) => kind is Shallow or Sea or Ocean;

    public static Result Bake(byte[] kinds, int width, int height, MapStyle style, bool relief)
    {
        relief &= style.HasRelief;
        var result = new Result();
        if (!relief && !style.HasSheet) return result;
        int count = width * height;
        float[] fine = null, broad = null;
        if (relief)
        {
            fine = new float[count];
            for (int i = 0; i < count; i++)
            {
                byte kind = kinds[i];
                fine[i] = Heights[kind];
                // 山里掺一点高低不平，不然一大片山头是平的
                if (kind >= Hill) fine[i] += Rough(i % width, i / width) * 1.3f;
            }
            broad = (float[])fine.Clone();
            var scratch = new float[count];
            Blur(fine, scratch, width, height, 1);
            Blur(broad, scratch, width, height, 3);
        }
        if (style.HasSheet) result.Sheet = Sheet(kinds, width, height, style, relief ? fine : null, relief ? broad : null);
        if (relief && (style.slope_shade > 0f || style.slope_light > 0f || style.highland_alpha > 0f))
            result.Shade = Shade(kinds, width, height, style, fine, broad);
        return result;
    }

    // 受光为正、背光为负
    private static float Slope(float[] fine, float[] broad, int width, int height, int x, int y)
    {
        int left = y * width + Math.Max(0, x - 1), right = y * width + Math.Min(width - 1, x + 1);
        int down = Math.Max(0, y - 1) * width + x, up = Math.Min(height - 1, y + 1) * width + x;
        float near = (fine[right] - fine[left] - fine[up] + fine[down]) * 0.5f, far = (broad[right] - broad[left] - broad[up] + broad[down]) * 0.5f;
        return Mathf.Clamp(near * 0.55f + far * 0.9f, -Steepest, Steepest);
    }

    private static Color32[] Shade(byte[] kinds, int width, int height, MapStyle style, float[] fine, float[] broad)
    {
        var pixels = new Color32[kinds.Length];
        Color32 dark = MapStyle.Hex(style.highland, new Color32(40, 34, 28, 255));
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int at = y * width + x;
            byte kind = kinds[at];
            if (kind == Other || IsWater(kind)) continue;
            float slope = Slope(fine, broad, width, height, x, y);
            float high = Mathf.Clamp01((broad[at] - HighFrom) / HighSpan) * style.highland_alpha;
            if (slope < 0f)
            {
                float alpha = 1f - (1f - high) * (1f - Mathf.Min(0.6f, -slope * style.slope_shade));
                pixels[at] = new Color32(dark.r, dark.g, dark.b, (byte)(alpha * 255f));
                continue;
            }
            // 先压高处、再提受光面，合成一层；雪顶受光的一面更亮
            float light = slope * style.slope_light + (kind == Summit ? slope * style.slope_light : 0f);
            light = Mathf.Min(0.5f, light);
            float total = 1f - (1f - high) * (1f - light);
            if (total < 0.004f) continue;
            float white = light / total;
            pixels[at] = new Color32((byte)(dark.r + (255 - dark.r) * white), (byte)(dark.g + (255 - dark.g) * white),
                (byte)(dark.b + (255 - dark.b) * white), (byte)(total * 255f));
        }
        return pixels;
    }

    private static Color32[] Sheet(byte[] kinds, int width, int height, MapStyle style, float[] fine, float[] broad)
    {
        int count = kinds.Length;
        var pixels = new Color32[count];
        var clear = new Color32(0, 0, 0, 0);
        Color32 wash = MapStyle.Hex(style.wash, clear, style.wash_alpha), paper = MapStyle.Hex(style.paper, wash);
        Color32 water = MapStyle.Hex(style.water, clear), deep = MapStyle.Hex(style.water_deep, water), shore = MapStyle.Hex(style.shore, water);
        Color32 ink = MapStyle.Hex(style.ink, new Color32(26, 22, 17, 255));
        bool wet = water.a > 0;
        // 离岸：近岸到远海、岸到近岸，都要平滑过渡
        var depth = new float[count];
        for (int i = 0; i < count; i++) depth[i] = kinds[i] is Sea or Ocean ? 1f : 0f;
        var scratch = new float[count];
        Blur(depth, scratch, width, height, 3);
        float[] offshore = null;
        if (style.rings)
        {
            offshore = new float[count];
            for (int i = 0; i < count; i++) offshore[i] = IsWater(kinds[i]) ? 1f : 0f;
            Blur(offshore, scratch, width, height, 3);
        }
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int at = y * width + x;
            byte kind = kinds[at];
            if (kind == Other)
            {
                pixels[at] = style.HasPaper ? clear : wash;
                continue;
            }
            if (IsWater(kind) && wet)
            {
                Color32 color = Mix(water, deep, depth[at]);
                // 岸线：挨着陆地的一圈水
                if (Land(x + 1, y) || Land(x - 1, y) || Land(x, y + 1) || Land(x, y - 1)) color = Mix(color, shore, 0.8f);
                else if (style.waves && depth[at] > 0.9f && Wave(x, y)) color = Mix(color, new Color32(214, 226, 214, 255), 0.3f);
                else if (offshore != null && (Mathf.Abs(offshore[at] - 0.72f) < 0.05f || Mathf.Abs(offshore[at] - 0.9f) < 0.03f)) color = Mix(color, shore, 0.35f);
                color = Grain(color, x, y, style.paper_grain * 0.6f, false);
                color.a = style.water_alpha;
                pixels[at] = color;
                continue;
            }
            if (!style.HasPaper)
            {
                pixels[at] = wash;
                continue;
            }
            pixels[at] = Grain(paper, x, y, style.paper_grain);
            // 斜线：背光的坡上画
            if (style.peaks == "hatch" && fine != null && (x - y) % 3 == 0 && broad[at] > 2.4f && Slope(fine, broad, width, height, x, y) < -0.25f)
                pixels[at] = Mix(pixels[at], ink, 0.6f);
        }
        if (fine != null && style.peaks is "green" or "ink")
            foreach (Peak peak in Peaks(kinds, width, height, fine))
                Draw(pixels, kinds, width, height, peak, style.peaks == "ink");
        return pixels;

        bool Land(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && !IsWater(kinds[y * width + x]);
    }

    // 山头摆在哪：高的先占位，挨得太近的不摆；靠上的先画，靠下的压在前面
    private static List<Peak> Peaks(byte[] kinds, int width, int height, float[] fine)
    {
        var tall = new List<(float order, int at)>();
        var low = new List<(float order, int at)>();
        for (int i = 0; i < kinds.Length; i++)
        {
            if (kinds[i] < Hill) continue;
            float seed = Noise(i % width, i / width, 5);
            if (kinds[i] == Hill) low.Add((seed, i));
            else tall.Add((-fine[i] + seed * 0.8f, i));
        }
        tall.Sort();
        low.Sort();
        var taken = new bool[kinds.Length];
        var peaks = new List<Peak>();
        Place(tall, false);
        Place(low, true);
        peaks.Sort((a, b) => a.Y != b.Y ? b.Y.CompareTo(a.Y) : a.X.CompareTo(b.X));
        return peaks;

        void Place(List<(float order, int at)> spots, bool hill)
        {
            int gap = hill ? PeakGap + 2 : PeakGap;
            foreach ((float _, int at) in spots)
            {
                if (taken[at]) continue;
                int x = at % width, y = at / width;
                for (int j = Math.Max(0, y - gap + 1); j < Math.Min(height, y + gap); j++)
                for (int i = Math.Max(0, x - gap); i <= Math.Min(width - 1, x + gap); i++)
                    taken[j * width + i] = true;
                float seed = Noise(x, y, 9);
                float size = hill ? 2.4f + seed : (4f + seed * 2.4f) * (kinds[at] == Summit ? 1.35f : 1f);
                peaks.Add(new Peak { X = x, Y = y - (hill ? 1 : 2), Height = Mathf.RoundToInt(size * PeakSize), Low = hill, Seed = seed });
            }
        }
    }

    private static void Draw(Color32[] pixels, byte[] kinds, int width, int height, Peak peak, bool inked)
    {
        float half = peak.Height * (peak.Low ? 1.5f : 1.02f), lean = (peak.Seed - 0.5f) * 0.5f * peak.Height;
        int reach = (int)(half + Mathf.Abs(lean)) + 1;
        for (int dx = -reach; dx <= reach; dx++)
        {
            int x = peak.X + dx;
            float t = (dx - lean) / half;
            if (x < 0 || x >= width || t < -1f || t > 1f) continue;
            float outline = peak.Low ? 1f - t * t : Mathf.Pow(1f - Mathf.Abs(t), 0.85f);
            float jag = peak.Low ? 0f : ((x * 7 + (int)(peak.Seed * 97f)) % 3 - 1) * 0.5f;
            int top = Mathf.RoundToInt(outline * peak.Height + jag);
            for (int k = 0; k <= top && top >= 1; k++)
            {
                int y = peak.Y + k;
                if (y < 0 || y >= height) continue;
                int at = y * width + x;
                if (kinds[at] == Other || IsWater(kinds[at])) continue;
                float up = k / (float)peak.Height, share = k / (float)top;
                bool shadow = t > 0f, crest = k == top;
                bool crease = !peak.Low && k < top - 1 && k > peak.Height * 0.25f && Mathf.Abs(dx - lean - (peak.Height - k) * 0.22f) < 0.6f;
                Color32 color;
                float alpha;
                if (inked)
                {
                    color = new Color32(34, 36, 40, 255);
                    alpha = peak.Low ? 0.3f * share : shadow ? 0.26f + 0.46f * up : 0.08f + 0.34f * up;
                    if (crest) alpha = peak.Low ? 0.55f : 0.92f;
                    else if (!peak.Low && Math.Abs(dx * 2 + k * 3 + (int)(peak.Seed * 9f)) % 5 == 0) alpha = Mathf.Min(0.85f, alpha + 0.26f);
                }
                else
                {
                    // 山脚赭石、山腰石绿、山顶石青
                    color = Mix(new Color32(176, 160, 104, 255), new Color32(54, 122, 96, 255), Mathf.Clamp01(up * 1.2f));
                    if (up > 0.55f && !peak.Low) color = Mix(color, new Color32(34, 86, 116, 255), 0.6f);
                    if (shadow) color = MapTone.Scale(color, 0.72f);
                    alpha = peak.Low ? 0.55f * Mathf.Pow(share, 1.3f) : 0.4f + 0.58f * Mathf.Min(1f, up * 1.5f);
                    if (crest || crease)
                    {
                        color = crest ? new Color32(44, 38, 30, 255) : new Color32(40, 54, 48, 255);
                        alpha = crest ? peak.Low ? 0.5f : 0.95f : 0.6f;
                    }
                }
                pixels[at] = Mix(pixels[at], color, alpha);
            }
        }
    }

    // 水纹：错开的短波浪
    private static bool Wave(int x, int y) =>
        (y + Mathf.RoundToInt(1.6f * Mathf.Sin(x / 3.2f)) + 9) % 9 == 0 && (x / 11 + y / 9) % 3 != 0;

    private static Color32 Grain(Color32 color, int x, int y, float strength, bool cloudy = true)
    {
        if (strength <= 0f) return color;
        // 细的纤维，纸上再加一层大片深浅(水面不加：平平一片，看得出方格)
        float shift = ((Noise(x, y, 1) - 0.5f) * 5f + (y % 3 == 0 ? 1.4f : 0f) - (x % 4 == 0 ? 1f : 0f) + (cloudy ? (Smooth(x, y, 34, 2) - 0.5f) * 14f : 0f)) * strength;
        return new Color32(Byte(color.r + shift), Byte(color.g + shift), Byte(color.b + shift), color.a);
    }

    private static float Rough(int x, int y) => (Smooth(x, y, 5, 3) - 0.5f) * 2f + (Noise(x, y, 4) - 0.5f) * 0.6f;

    // 0~1，同一处每次都一样
    private static float Noise(int x, int y, int salt)
    {
        unchecked
        {
            uint hash = (uint)(x * 374761393 + y * 668265263 + salt * 1274126177);
            hash = (hash ^ hash >> 13) * 1274126177u;
            return ((hash ^ hash >> 16) & 0xFFFF) / 65535f;
        }
    }

    private static float Smooth(int x, int y, int cell, int salt)
    {
        int cx = x / cell, cy = y / cell;
        float fx = Ease(x % cell / (float)cell), fy = Ease(y % cell / (float)cell);
        float low = Mathf.Lerp(Noise(cx, cy, salt), Noise(cx + 1, cy, salt), fx), high = Mathf.Lerp(Noise(cx, cy + 1, salt), Noise(cx + 1, cy + 1, salt), fx);
        return Mathf.Lerp(low, high, fy);
    }

    // 0~1 两头缓中间快
    internal static float Ease(float t) => t * t * (3f - 2f * t);

    // 两遍方框平滑，图边按边上那格延出去
    private static void Blur(float[] data, float[] scratch, int width, int height, int radius)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            for (int y = 0; y < height; y++) Line(data, scratch, y * width, 1, width, radius);
            for (int x = 0; x < width; x++) Line(scratch, data, x, width, height, radius);
        }
    }

    private static void Line(float[] from, float[] to, int start, int step, int length, int radius)
    {
        float sum = 0f, share = 1f / (radius * 2 + 1);
        for (int i = -radius; i <= radius; i++) sum += from[start + Math.Min(length - 1, Math.Max(0, i)) * step];
        for (int i = 0; i < length; i++)
        {
            to[start + i * step] = sum * share;
            sum += from[start + Math.Min(length - 1, i + radius + 1) * step] - from[start + Math.Max(0, i - radius) * step];
        }
    }

    private static Color32 Mix(Color32 a, Color32 b, float t) =>
        new(Byte(a.r + (b.r - a.r) * t), Byte(a.g + (b.g - a.g) * t), Byte(a.b + (b.b - a.b) * t), a.a);

    private static byte Byte(float value) => (byte)Mathf.Clamp(value + 0.5f, 0f, 255f);
}
