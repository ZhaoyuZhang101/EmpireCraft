using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 旗面画布：60×40 像素格、每格 10 像素的高分辨率画布(照 Tools/IconForge/flag_formal.Flag)，
// 另有一张"纹样"遮罩，成图时纹样起一格浮雕。画法照 PIL ImageDraw：多边形、椭圆(实心/描边)、扇形、粗线(圆角接头)、
// 矩形(实心/描边)、遮罩盖印(兽纹、旧图标、字)。坐标一律按像素格，乘 R 落到画布上。
[Flags]
public enum FlagLayer
{
    Image = 1,
    Emblem = 2,
    Both = 3,
}

public sealed class FlagCanvas
{
    public const int AW = 60, AH = 40, R = 10;
    public const int W = AW * R, H = AH * R;
    // 空画：只走一遍抽签、不落像素(只要签名时用，见 FlagForge.Signature)。画布只写不读，抽出来的与真画一样
    [ThreadStatic] public static bool Blank;
    private readonly bool _blank = Blank;
    public readonly int[] Rgb = Blank ? Array.Empty<int>() : new int[W * H];
    public readonly bool[] Emblem = Blank ? Array.Empty<bool>() : new bool[W * H];
    // 徽章用：主纹落在哪(格)、多大一片；旗的方边框什么色(有边框的徽章用旧铜环)；成图套没套旧铜调
    public double FocusX = double.NaN, FocusY, FocusSpan;
    public int? BorderColor;
    public bool Graded;

    public FlagCanvas(int field)
    {
        for (int i = 0; i < Rgb.Length; i++) Rgb[i] = field;
    }

    public static int Hex(string hex)
    {
        int at = hex[0] == '#' ? 1 : 0;
        return Convert.ToInt32(hex.Substring(at, 6), 16);
    }

    private void Put(int x, int y, int color, FlagLayer layer)
    {
        if ((uint)x >= W || (uint)y >= H) return;
        int i = y * W + x;
        if ((layer & FlagLayer.Image) != 0) Rgb[i] = color;
        if ((layer & FlagLayer.Emblem) != 0) Emblem[i] = true;
    }

    private void Span(int y, int x0, int x1, int color, FlagLayer layer)
    {
        if ((uint)y >= H) return;
        if (x0 < 0) x0 = 0;
        if (x1 >= W) x1 = W - 1;
        int row = y * W;
        bool img = (layer & FlagLayer.Image) != 0, em = (layer & FlagLayer.Emblem) != 0;
        for (int x = x0; x <= x1; x++)
        {
            if (img) Rgb[row + x] = color;
            if (em) Emblem[row + x] = true;
        }
    }

    // ───────── 多边形(像素坐标；扫描线按像素中心，奇偶规则) ─────────
    public void Polygon(IList<(double x, double y)> pts, int color, FlagLayer layer)
    {
        if (_blank) return;
        int n = pts.Count;
        if (n < 3) return;
        double minY = double.MaxValue, maxY = double.MinValue;
        for (int i = 0; i < n; i++)
        {
            minY = Math.Min(minY, pts[i].y);
            maxY = Math.Max(maxY, pts[i].y);
        }
        int y0 = Math.Max(0, (int)Math.Floor(minY)), y1 = Math.Min(H - 1, (int)Math.Ceiling(maxY));
        List<double> xs = new(16);
        for (int y = y0; y <= y1; y++)
        {
            double sy = y + 0.5;
            xs.Clear();
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                (double xi, double yi) = pts[i];
                (double xj, double yj) = pts[j];
                if ((yi > sy) != (yj > sy))
                    xs.Add(xi + (sy - yi) * (xj - xi) / (yj - yi));
            }
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int a = (int)Math.Ceiling(xs[k] - 0.5), b = (int)Math.Floor(xs[k + 1] - 0.5);
                if (b >= a) Span(y, a, b, color, layer);
            }
        }
    }

    // ───────── 椭圆(外接框按 PIL：[x0, y0, x1, y1]) ─────────
    public void Ellipse(double x0, double y0, double x1, double y1, int color, FlagLayer layer)
    {
        if (_blank) return;
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rx = (x1 - x0) / 2, ry = (y1 - y0) / 2;
        if (rx <= 0 || ry <= 0) return;
        int ya = Math.Max(0, (int)Math.Floor(y0)), yb = Math.Min(H - 1, (int)Math.Ceiling(y1));
        for (int y = ya; y <= yb; y++)
        {
            double dy = (y + 0.5 - cy) / ry;
            double t = 1 - dy * dy;
            if (t < 0) continue;
            double half = rx * Math.Sqrt(t);
            int a = (int)Math.Ceiling(cx - half - 0.5), b = (int)Math.Floor(cx + half - 0.5);
            if (b >= a) Span(y, a, b, color, layer);
        }
    }

    // 椭圆描边：宽 width 像素，往里长
    public void EllipseOutline(double x0, double y0, double x1, double y1, double width, int color, FlagLayer layer)
    {
        if (_blank) return;
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rx = (x1 - x0) / 2, ry = (y1 - y0) / 2;
        double irx = rx - width, iry = ry - width;
        if (rx <= 0 || ry <= 0) return;
        int ya = Math.Max(0, (int)Math.Floor(y0)), yb = Math.Min(H - 1, (int)Math.Ceiling(y1));
        int xa = Math.Max(0, (int)Math.Floor(x0)), xb = Math.Min(W - 1, (int)Math.Ceiling(x1));
        for (int y = ya; y <= yb; y++)
        {
            double py = y + 0.5 - cy;
            for (int x = xa; x <= xb; x++)
            {
                double px = x + 0.5 - cx;
                double outer = px * px / (rx * rx) + py * py / (ry * ry);
                if (outer > 1) continue;
                if (irx > 0 && iry > 0 && px * px / (irx * irx) + py * py / (iry * iry) < 1) continue;
                Put(x, y, color, layer);
            }
        }
    }

    // 扇形：角度照 PIL(度，从三点钟方向顺时针)
    public void PieSlice(double x0, double y0, double x1, double y1, double start, double end, int color, FlagLayer layer)
    {
        if (_blank) return;
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rx = (x1 - x0) / 2, ry = (y1 - y0) / 2;
        if (rx <= 0 || ry <= 0) return;
        double span = end - start;
        while (span < 0) span += 360;
        int ya = Math.Max(0, (int)Math.Floor(y0)), yb = Math.Min(H - 1, (int)Math.Ceiling(y1));
        int xa = Math.Max(0, (int)Math.Floor(x0)), xb = Math.Min(W - 1, (int)Math.Ceiling(x1));
        for (int y = ya; y <= yb; y++)
        {
            double py = y + 0.5 - cy;
            for (int x = xa; x <= xb; x++)
            {
                double px = x + 0.5 - cx;
                if (px * px / (rx * rx) + py * py / (ry * ry) > 1) continue;
                double ang = Math.Atan2(py / ry, px / rx) * 180 / Math.PI;
                double rel = ang - start;
                while (rel < 0) rel += 360;
                while (rel >= 360) rel -= 360;
                if (rel <= span) Put(x, y, color, layer);
            }
        }
    }

    // ───────── 粗线：每段一块矩形，接头处补圆(PIL joint="curve")；两端平头 ─────────
    public void Line(IList<(double x, double y)> pts, double width, int color, FlagLayer layer, bool roundJoints)
    {
        if (_blank) return;
        double hw = width / 2;
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            (double ax, double ay) = pts[i];
            (double bx, double by) = pts[i + 1];
            double dx = bx - ax, dy = by - ay, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9) continue;
            double nx = -dy / len * hw, ny = dx / len * hw;
            Polygon(new[] { (ax + nx, ay + ny), (bx + nx, by + ny), (bx - nx, by - ny), (ax - nx, ay - ny) }, color, layer);
        }
        if (!roundJoints) return;
        for (int i = 1; i + 1 < pts.Count; i++)
            Ellipse(pts[i].x - hw, pts[i].y - hw, pts[i].x + hw, pts[i].y + hw, color, layer);
    }

    // ───────── 矩形(PIL rectangle：两端都含) ─────────
    public void Rect(double x0, double y0, double x1, double y1, int color, FlagLayer layer)
    {
        if (_blank) return;
        int a = (int)Math.Round(Math.Min(x0, x1)), b = (int)Math.Round(Math.Max(x0, x1));
        int c = (int)Math.Round(Math.Min(y0, y1)), d = (int)Math.Round(Math.Max(y0, y1));
        for (int y = Math.Max(0, c); y <= Math.Min(H - 1, d); y++) Span(y, a, b, color, layer);
    }

    public void RectOutline(double x0, double y0, double x1, double y1, int width, int color, FlagLayer layer)
    {
        int a = (int)Math.Round(x0), b = (int)Math.Round(x1), c = (int)Math.Round(y0), d = (int)Math.Round(y1);
        Rect(a, c, b, c + width - 1, color, layer);
        Rect(a, d - width + 1, b, d, color, layer);
        Rect(a, c, a + width - 1, d, color, layer);
        Rect(b - width + 1, c, b, d, color, layer);
    }

    // ───────── 遮罩盖印：遮罩双线性缩到 w×h 像素，左上角 (x, y)，过半即上色 ─────────
    public void Stamp(bool[] mask, int mw, int mh, int x, int y, int w, int h, bool flip, int color, FlagLayer layer)
    {
        if (_blank || mask == null || w <= 0 || h <= 0) return;
        double sx = (double)mw / w, sy = (double)mh / h;
        for (int j = 0; j < h; j++)
        {
            int py = y + j;
            if ((uint)py >= H) continue;
            double fy = (j + 0.5) * sy - 0.5;
            int y0 = (int)Math.Floor(fy);
            double ty = fy - y0;
            for (int i = 0; i < w; i++)
            {
                int px = x + i;
                if ((uint)px >= W) continue;
                double fx = ((flip ? w - 1 - i : i) + 0.5) * sx - 0.5;
                int x0 = (int)Math.Floor(fx);
                double tx = fx - x0;
                double v = Sample(mask, mw, mh, x0, y0) * (1 - tx) * (1 - ty) + Sample(mask, mw, mh, x0 + 1, y0) * tx * (1 - ty)
                           + Sample(mask, mw, mh, x0, y0 + 1) * (1 - tx) * ty + Sample(mask, mw, mh, x0 + 1, y0 + 1) * tx * ty;
                if (v >= 0.5) Put(px, py, color, layer);
            }
        }
    }

    private static double Sample(bool[] mask, int mw, int mh, int x, int y)
    {
        if (x < 0) x = 0;
        if (y < 0) y = 0;
        if (x >= mw) x = mw - 1;
        if (y >= mh) y = mh - 1;
        return mask[y * mw + x] ? 1 : 0;
    }
}
