using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 成图后的旗：RGBA、自上而下逐行
public sealed class FlagImage
{
    public int Width, Height;
    public byte[] Rgba;

    public FlagImage(int w, int h)
    {
        Width = w;
        Height = h;
        Rgba = new byte[w * h * 4];
    }
}

// 成图(照 Tools/IconForge/flag_formal.finish 与 flag_variety.finish_shaped)：
// 高分辨率 → 60×40 像素格(按格取平均) → 古代旗套冷峻旧铜调色、近代旗用原色 → 限色(中位切分) → 纹样一格浮雕与投影 →
// 旗面边缘明暗(只正式长方旗) → 1 像素深框与右下投影 → 最近邻放大两倍，摆进 120×120 的画布。
public static class FlagFinish
{
    public const int Canvas = 120;
    private const int Outline = 0x0E0C0C;   // (14, 12, 12)
    private const int AW = FlagCanvas.AW, AH = FlagCanvas.AH, R = FlagCanvas.R;

    public enum Shape
    {
        Plain,
        Swallowtail,
        Pennant,
        Gonfanon,
        Vexillum,
        Arched,
    }

    // 旗外的附件(牙旗斿、罗马旗穗与横杆)：60×40 格上的遮罩与颜色
    public sealed class Extra
    {
        public bool[] Mask = new bool[AW * AH];
        public int Color;
    }

    public static FlagImage Finish(FlagCanvas f, bool grade, int colors = 16) => Build(f, grade, colors, null, null, true);

    public static FlagImage Shaped(FlagCanvas f, Shape shape, List<Extra> extras, bool grade, int colors = 16) =>
        Build(f, grade, colors, ShapeMask(shape), extras, false);

    // ───────── 旗形(60×40 格上，照 PIL 在 60×40 小图上画) ─────────
    public static bool[] ShapeMask(Shape kind)
    {
        Small m = new();
        switch (kind)
        {
            case Shape.Swallowtail:
                m.Polygon(new[] { (0.0, 0.0), (AW, 0.0), (AW - 12.0, AH / 2.0), (AW, AH), (0.0, AH) });
                break;
            case Shape.Pennant:
                m.Polygon(new[] { (0.0, 0.0), (AW, AH * 0.5), (0.0, AH) });
                break;
            case Shape.Gonfanon:
                m.Rect(0, 0, AW, AH * 0.62);
                for (int i = 0; i < 4; i++)
                {
                    double x0 = i * AW / 4.0;
                    m.Polygon(new[] { (x0 + 1, AH * 0.62), (x0 + AW / 4.0 - 1, AH * 0.62), (x0 + AW / 8.0, AH - 1.0) });
                }
                break;
            case Shape.Vexillum:
                m.Rect(AW * 0.18, 2, AW * 0.82, AH - 5);
                break;
            case Shape.Arched:
                m.Rect(0, 0, AW - 4, AH);
                for (int i = 0; i < 5; i++)
                {
                    double y0 = i * AH / 5.0;
                    m.Ellipse(AW - 9, y0, AW, y0 + AH / 5.0);
                }
                break;
            default:
                m.Rect(0, 0, AW, AH);
                break;
        }
        return m.Bits;
    }

    // 60×40 小图上的 PIL 画法(多边形/矩形/椭圆)，给旗形与旗外附件用
    public sealed class Small
    {
        public readonly bool[] Bits = new bool[AW * AH];

        public void Polygon(IList<(double x, double y)> pts)
        {
            int n = pts.Count;
            List<double> xs = new();
            for (int y = 0; y < AH; y++)
            {
                double sy = y + 0.5;
                xs.Clear();
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    (double xi, double yi) = pts[i];
                    (double xj, double yj) = pts[j];
                    if ((yi > sy) != (yj > sy)) xs.Add(xi + (sy - yi) * (xj - xi) / (yj - yi));
                }
                xs.Sort();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int a = (int)Math.Ceiling(xs[k] - 0.5), b = (int)Math.Floor(xs[k + 1] - 0.5);
                    for (int x = Math.Max(0, a); x <= Math.Min(AW - 1, b); x++) Bits[y * AW + x] = true;
                }
            }
            // PIL 的多边形连边线也画上
            for (int i = 0, j = n - 1; i < n; j = i++) Edge(pts[j], pts[i]);
        }

        private void Edge((double x, double y) a, (double x, double y) b)
        {
            int steps = (int)Math.Ceiling(Math.Max(Math.Abs(b.x - a.x), Math.Abs(b.y - a.y))) + 1;
            for (int s = 0; s <= steps; s++)
            {
                double t = (double)s / steps;
                Set((int)Math.Round(a.x + (b.x - a.x) * t), (int)Math.Round(a.y + (b.y - a.y) * t));
            }
        }

        public void Rect(double x0, double y0, double x1, double y1)
        {
            for (int y = (int)Math.Round(y0); y <= (int)Math.Round(y1); y++)
                for (int x = (int)Math.Round(x0); x <= (int)Math.Round(x1); x++) Set(x, y);
        }

        public void Ellipse(double x0, double y0, double x1, double y1)
        {
            double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rx = (x1 - x0) / 2, ry = (y1 - y0) / 2;
            for (int y = (int)Math.Floor(y0); y <= (int)Math.Ceiling(y1); y++)
                for (int x = (int)Math.Floor(x0); x <= (int)Math.Ceiling(x1); x++)
                {
                    double dx = (x + 0.5 - cx) / rx, dy = (y + 0.5 - cy) / ry;
                    if (dx * dx + dy * dy <= 1) Set(x, y);
                }
        }

        public void Line(double x0, double y0, double x1, double y1) => Edge((x0, y0), (x1, y1));

        public void Set(int x, int y)
        {
            if ((uint)x < AW && (uint)y < AH) Bits[y * AW + x] = true;
        }
    }

    // ───────── 成图 ─────────
    // 排徽章时只要画好的画布，不成图
    [ThreadStatic] public static FlagCanvas Captured;

    private static FlagImage Build(FlagCanvas f, bool grade, int colors, bool[] shape, List<Extra> extras, bool formalEdges)
    {
        f.Graded = grade;
        if (FlagArt.BadgeMode)
        {
            Captured = f;
            return null;
        }
        int n = AW * AH;
        double[] r = new double[n], g = new double[n], b = new double[n];
        bool[] em = new bool[n];
        for (int y = 0; y < AH; y++)
            for (int x = 0; x < AW; x++)
            {
                double sr = 0, sg = 0, sb = 0;
                int marks = 0;
                for (int j = 0; j < R; j++)
                {
                    int row = (y * R + j) * FlagCanvas.W + x * R;
                    for (int i = 0; i < R; i++)
                    {
                        int c = f.Rgb[row + i];
                        sr += (c >> 16) & 0xFF;
                        sg += (c >> 8) & 0xFF;
                        sb += c & 0xFF;
                        if (f.Emblem[row + i]) marks++;
                    }
                }
                int k = y * AW + x;
                r[k] = sr / (R * R);
                g[k] = sg / (R * R);
                b[k] = sb / (R * R);
                em[k] = marks * 255 > 110 * R * R && (shape == null || shape[k]);
            }
        if (grade)
            for (int k = 0; k < n; k++) Grade(ref r[k], ref g[k], ref b[k]);
        int[] q = Quantize(r, g, b, colors);
        double[] rr = new double[n], gg = new double[n], bb = new double[n];
        for (int k = 0; k < n; k++)
        {
            rr[k] = (q[k] >> 16) & 0xFF;
            gg[k] = (q[k] >> 8) & 0xFF;
            bb[k] = q[k] & 0xFF;
        }
        // 纹样一格浮雕：左上边亮、右下边暗；纹样在旗面上的投影(右下一格)
        for (int y = 0; y < AH; y++)
            for (int x = 0; x < AW; x++)
            {
                int k = y * AW + x;
                bool up = y > 0 && em[k - AW], left = x > 0 && em[k - 1];
                bool down = y < AH - 1 && em[k + AW], right = x < AW - 1 && em[k + 1];
                if (em[k])
                {
                    bool light = !up || !left;
                    bool dark = !light && (!down || !right);
                    if (light) Scale(rr, gg, bb, k, 1.22, 18);
                    else if (dark) Scale(rr, gg, bb, k, 0.62, 0);
                }
                else if (x > 0 && y > 0 && em[k - AW - 1]) Scale(rr, gg, bb, k, 0.72, 0);
            }
        if (formalEdges)
        {
            for (int x = 0; x < AW; x++) Scale(rr, gg, bb, x, 1.12, 0);
            for (int y = 0; y < AH; y++) Scale(rr, gg, bb, y * AW, 1.12, 0);
            for (int x = 0; x < AW; x++) Scale(rr, gg, bb, (AH - 1) * AW + x, 0.78, 0);
            for (int y = 0; y < AH; y++) Scale(rr, gg, bb, y * AW + AW - 1, 0.78, 0);
        }
        // 63×43 的像素图：旗面、外框、投影
        int AWp = AW + 3, AHp = AH + 3;
        int[] art = new int[AWp * AHp];        // ARGB
        bool[] full = new bool[AWp * AHp];
        for (int y = 0; y < AH; y++)
            for (int x = 0; x < AW; x++)
            {
                int k = y * AW + x;
                if (shape != null && !shape[k]) continue;
                int i = (y + 1) * AWp + x + 1;
                art[i] = unchecked((int)0xFF000000) | (Clamp(rr[k]) << 16) | (Clamp(gg[k]) << 8) | Clamp(bb[k]);
                full[i] = true;
            }
        if (shape == null)
        {
            // 正式长方旗：照 flag_formal.finish 的框与投影
            for (int x = 0; x <= AW + 1; x++)
            {
                art[x] = unchecked((int)0xFF000000) | Outline;
                art[(AH + 1) * AWp + x] = unchecked((int)0xFF000000) | Outline;
            }
            for (int y = 0; y <= AH + 1; y++)
            {
                art[y * AWp] = unchecked((int)0xFF000000) | Outline;
                art[y * AWp + AW + 1] = unchecked((int)0xFF000000) | Outline;
            }
            for (int y = 2; y < AHp; y++) art[y * AWp + AW + 2] = 90 << 24;
            for (int x = 2; x < AWp; x++) art[(AH + 2) * AWp + x] = 90 << 24;
        }
        else
        {
            if (extras != null)
                foreach (Extra e in extras)
                    for (int y = 0; y < AH; y++)
                        for (int x = 0; x < AW; x++)
                        {
                            int i = (y + 1) * AWp + x + 1;
                            if (!e.Mask[y * AW + x] || full[i]) continue;
                            art[i] = unchecked((int)0xFF000000) | e.Color;
                            full[i] = true;
                        }
            bool[] ring = new bool[full.Length];
            for (int y = 0; y < AHp; y++)
                for (int x = 0; x < AWp; x++)
                {
                    int i = y * AWp + x;
                    if (full[i]) continue;
                    if ((x > 0 && full[i - 1]) || (x < AWp - 1 && full[i + 1]) || (y > 0 && full[i - AWp]) || (y < AHp - 1 && full[i + AWp]))
                        ring[i] = true;
                }
            for (int i = 0; i < art.Length; i++)
                if (ring[i]) art[i] = unchecked((int)0xFF000000) | Outline;
            for (int y = AHp - 1; y >= 1; y--)
                for (int x = AWp - 1; x >= 1; x--)
                {
                    int i = y * AWp + x, src = i - AWp - 1;
                    if (!full[i] && !ring[i] && (full[src] || ring[src])) art[i] = 90 << 24;
                }
        }
        return Place(art, AWp, AHp);
    }

    // 最近邻放大两倍，摆进 120×120 正中
    public static FlagImage Place(int[] art, int w, int h)
    {
        FlagImage img = new(Canvas, Canvas);
        int ox = (Canvas - w * 2) / 2, oy = (Canvas - h * 2) / 2;
        for (int y = 0; y < h * 2; y++)
            for (int x = 0; x < w * 2; x++)
            {
                int c = art[(y / 2) * w + x / 2];
                int px = ox + x, py = oy + y;
                if ((uint)px >= Canvas || (uint)py >= Canvas) continue;
                int o = (py * Canvas + px) * 4;
                img.Rgba[o] = (byte)((c >> 16) & 0xFF);
                img.Rgba[o + 1] = (byte)((c >> 8) & 0xFF);
                img.Rgba[o + 2] = (byte)(c & 0xFF);
                img.Rgba[o + 3] = (byte)((c >> 24) & 0xFF);
            }
        return img;
    }

    private static void Scale(double[] r, double[] g, double[] b, int k, double mul, double add)
    {
        r[k] = Math.Min(255, r[k] * mul + add);
        g[k] = Math.Min(255, g[k] * mul + add);
        b[k] = Math.Min(255, b[k] * mul + add);
    }

    private static int Clamp(double v) => v < 0 ? 0 : v > 255 ? 255 : (int)v;

    // 冷峻调色(照 flag_forge.grade)：冷色多降饱和，金黄转氧化旧铜，提对比、压中间调
    public static void Grade(ref double r8, ref double g8, ref double b8)
    {
        double r = r8 / 255, g = g8 / 255, b = b8 / 255;
        double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
        double d = mx - mn == 0 ? 1 : mx - mn;
        double hue;
        if (mx == r) hue = Mod((g - b) / d, 6) * 60;
        else if (mx == g) hue = ((b - r) / d + 2) * 60;
        else hue = ((r - g) / d + 4) * 60;
        double lum = r * 0.3 + g * 0.59 + b * 0.11;
        double k = hue > 75 && hue < 280 ? 0.55 : 0.4;
        r += (lum - r) * k;
        g += (lum - g) * k;
        b += (lum - b) * k;
        if (hue >= 28 && hue <= 68 && mx - mn > 0.18)
        {
            double br = Math.Min(1, Math.Max(0, 150 / 255.0 * (lum / 0.45)));
            double bg = Math.Min(1, Math.Max(0, 120 / 255.0 * (lum / 0.45)));
            double bbr = Math.Min(1, Math.Max(0, 64 / 255.0 * (lum / 0.45)));
            r = r * 0.4 + br * 0.6;
            g = g * 0.4 + bg * 0.6;
            b = b * 0.4 + bbr * 0.6;
        }
        r8 = Math.Pow(Math.Min(1, Math.Max(0, (r - 0.5) * 1.3 + 0.5)), 1.18) * 255;
        g8 = Math.Pow(Math.Min(1, Math.Max(0, (g - 0.5) * 1.3 + 0.5)), 1.18) * 255;
        b8 = Math.Pow(Math.Min(1, Math.Max(0, (b - 0.5) * 1.3 + 0.5)), 1.18) * 255;
    }

    private static double Mod(double a, double m)
    {
        double v = a % m;
        return v < 0 ? v + m : v;
    }

    // ───────── 限色：中位切分(照 PIL MEDIANCUT 的意思：按像素数挑最大的盒子、沿跨度最大的轴在中位处切) ─────────
    public static int[] Quantize(double[] r, double[] g, double[] b, int colors)
    {
        int n = r.Length;
        int[] px = new int[n];
        Dictionary<int, int> counts = new();
        for (int k = 0; k < n; k++)
        {
            int c = (Clamp(r[k]) << 16) | (Clamp(g[k]) << 8) | Clamp(b[k]);
            px[k] = c;
            counts.TryGetValue(c, out int v);
            counts[c] = v + 1;
        }
        if (counts.Count <= colors) return px;
        List<(int c, int count)> all = new();
        foreach (KeyValuePair<int, int> kv in counts) all.Add((kv.Key, kv.Value));
        List<List<(int c, int count)>> boxes = new() { all };
        while (boxes.Count < colors)
        {
            int pick = -1, best = 0;
            for (int i = 0; i < boxes.Count; i++)
            {
                if (boxes[i].Count < 2) continue;
                int pop = 0;
                foreach ((int _, int count) in boxes[i]) pop += count;
                if (pop > best) { best = pop; pick = i; }
            }
            if (pick < 0) break;
            List<(int c, int count)> box = boxes[pick];
            int axis = WidestAxis(box);
            box.Sort((p, q) => Channel(p.c, axis).CompareTo(Channel(q.c, axis)));
            int half = best / 2, acc = 0, cut = 1;
            for (int i = 0; i < box.Count - 1; i++)
            {
                acc += box[i].count;
                if (acc >= half) { cut = i + 1; break; }
                cut = i + 1;
            }
            boxes[pick] = box.GetRange(0, cut);
            boxes.Add(box.GetRange(cut, box.Count - cut));
        }
        List<(double r, double g, double b)> palette = new();
        foreach (List<(int c, int count)> box in boxes)
        {
            double sr = 0, sg = 0, sb = 0, total = 0;
            foreach ((int c, int count) in box)
            {
                sr += ((c >> 16) & 0xFF) * count;
                sg += ((c >> 8) & 0xFF) * count;
                sb += (c & 0xFF) * count;
                total += count;
            }
            palette.Add((sr / total, sg / total, sb / total));
        }
        Dictionary<int, int> map = new();
        int[] outPx = new int[n];
        for (int k = 0; k < n; k++)
        {
            int c = px[k];
            if (!map.TryGetValue(c, out int m))
            {
                double cr = (c >> 16) & 0xFF, cg = (c >> 8) & 0xFF, cb = c & 0xFF, bestD = double.MaxValue;
                foreach ((double pr, double pg, double pb) in palette)
                {
                    double dd = (pr - cr) * (pr - cr) + (pg - cg) * (pg - cg) + (pb - cb) * (pb - cb);
                    if (dd < bestD)
                    {
                        bestD = dd;
                        m = (Clamp(Math.Round(pr)) << 16) | (Clamp(Math.Round(pg)) << 8) | Clamp(Math.Round(pb));
                    }
                }
                map[c] = m;
            }
            outPx[k] = m;
        }
        return outPx;
    }

    private static int Channel(int c, int axis) => (c >> (16 - axis * 8)) & 0xFF;

    private static int WidestAxis(List<(int c, int count)> box)
    {
        int best = 0, axis = 0;
        for (int a = 0; a < 3; a++)
        {
            int lo = 255, hi = 0;
            foreach ((int c, int _) in box)
            {
                int v = Channel(c, a);
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
            if (hi - lo > best) { best = hi - lo; axis = a; }
        }
        return axis;
    }
}
