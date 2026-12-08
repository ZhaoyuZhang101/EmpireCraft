using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 一面旗的画法(照 Tools/IconForge 的 flag_formal.Flag + flag_elements + flag_creator 的小件)：
// 坐标都按 60×40 的旗面像素格；"纹"(charge)同时记进纹样遮罩起浮雕，"分割"(field)只上色。
// 方法名照 Python 原名，规则改动时两边对着改。
public sealed class FlagArt
{
    public const int AW = FlagCanvas.AW, AH = FlagCanvas.AH, R = FlagCanvas.R;
    public const int W = FlagCanvas.W, H = FlagCanvas.H;
    public const double MinStroke = 1.0;   // 格：细过一格的笔画缩到 60×40 上会糊

    public static readonly int GOLD = C("#C8A04A"), GOLD_DARK = C("#7A5E2A"), BONE = C("#D6CFBC");
    public readonly FlagCanvas Canvas;

    // 排徽章时重画一遍旗：方边框不画、只记颜色(徽章自己有一圈环)
    [ThreadStatic] public static bool BadgeMode;
    // 只画底、不画主纹(挂宗主国旗时拿它与照常画的那一遍相减，得出主纹本身挪到右半边，见 FlagForge.Flag)
    [ThreadStatic] public static bool NoCharge;

    // 主纹的落点与大小(格)：徽章的圆面对着它取；只认第一个
    public void Focus(double cx, double cy, double span)
    {
        if (!double.IsNaN(Canvas.FocusX)) return;
        Canvas.FocusX = cx;
        Canvas.FocusY = cy;
        Canvas.FocusSpan = span;
    }

    public FlagArt(int field)
    {
        Canvas = new FlagCanvas(field);
    }

    public static int C(string hex) => FlagCanvas.Hex(hex);

    public static (double x, double y)[] Pts(params double[] xy)
    {
        (double, double)[] pts = new (double, double)[xy.Length / 2];
        for (int i = 0; i < pts.Length; i++) pts[i] = (xy[i * 2], xy[i * 2 + 1]);
        return pts;
    }

    private static (double x, double y)[] Px(IList<(double x, double y)> pts)
    {
        (double, double)[] o = new (double, double)[pts.Count];
        for (int i = 0; i < o.Length; i++) o[i] = (pts[i].x * R, pts[i].y * R);
        return o;
    }

    private static FlagLayer L(bool relief) => relief ? FlagLayer.Both : FlagLayer.Image;

    // ───────── 基本笔画(flag_elements 头部) ─────────
    public void Poly(IList<(double x, double y)> pts, int color, bool relief = true) => Canvas.Polygon(Px(pts), color, L(relief));

    public void Ellipse(double cx, double cy, double rx, double ry, int color, bool relief = true) =>
        Canvas.Ellipse((cx - rx) * R, (cy - ry) * R, (cx + rx) * R, (cy + ry) * R, color, L(relief));

    public void Ring(double cx, double cy, double r, double width, int color, bool relief = true)
    {
        width = Math.Max(width, MinStroke);
        Canvas.EllipseOutline((cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R, Math.Max(1, (int)(width * R)), color, L(relief));
    }

    public void Line(IList<(double x, double y)> pts, double width, int color, bool relief = true)
    {
        width = Math.Max(width, MinStroke);
        Canvas.Line(Px(pts), Math.Max(1, (int)(width * R)), color, L(relief), true);
    }

    public void Rect(double x0, double y0, double x1, double y1, int color, bool relief = false) =>
        Poly(Pts(x0, y0, x1, y0, x1, y1, x0, y1), color, relief);

    public static (double x, double y)[] StarPts(double cx, double cy, double r, double inner = 0.42, int n = 5, double rot = -90)
    {
        (double, double)[] pts = new (double, double)[n * 2];
        for (int i = 0; i < n * 2; i++)
        {
            double a = Rad(rot + i * 180.0 / n);
            double rr = i % 2 == 0 ? r : r * inner;
            pts[i] = (cx + rr * Math.Cos(a), cy + rr * Math.Sin(a));
        }
        return pts;
    }

    public void Star(double cx, double cy, double r, int color, int n = 5, double inner = 0.42) => Poly(StarPts(cx, cy, r, inner, n), color);

    public static double Rad(double deg) => deg * Math.PI / 180;

    // 原始像素画法(Python 里的 f.d.*)：坐标按画布像素
    public void RawLine(double x0, double y0, double x1, double y1, int width, int color) =>
        Canvas.Line(new[] { (x0, y0), (x1, y1) }, width, color, FlagLayer.Image, false);

    public void RawRect(double x0, double y0, double x1, double y1, int color) => Canvas.Rect(x0, y0, x1, y1, color, FlagLayer.Image);

    // Flag.border：金边，离旗边 inset 格、宽 width 格
    public void Border(int color, double width = 1.0, double inset = 1.4)
    {
        Canvas.BorderColor ??= color;
        if (BadgeMode) return;
        int o = (int)(inset * R), w = Math.Max(1, (int)(width * R));
        Canvas.RectOutline(o, o, W - 1 - o, H - 1 - o, w, color, FlagLayer.Image);
    }

    public void PieSlice(double cx0, double cy0, double cx1, double cy1, double start, double end, int color, bool relief) =>
        Canvas.PieSlice(cx0 * R, cy0 * R, cx1 * R, cy1 * R, start, end, color, L(relief));

    // ───────── 遮罩件：纹章兽纹、旧图标剪影、字 ─────────
    // flag_creator.charge / flag_formal.place：剪影按高度 height(格)摆在 (cx, cy)，线条另上色
    public void Charge(string name, int color, int? line, double cx, double cy, double height, bool flip = false)
    {
        FlagMask m = FlagKit.Get(name);
        if (m == null) return;
        int h = (int)(height * R);
        int w = Math.Max(1, (int)(m.Width * (double)h / m.Height));
        int x = (int)(cx * R - w / 2.0), y = (int)(cy * R - h / 2.0);
        Canvas.Stamp(m.Sil, m.Width, m.Height, x, y, w, h, flip, color, FlagLayer.Both);
        if (line.HasValue && m.Lines != null) Canvas.Stamp(m.Lines, m.Width, m.Height, x, y, w, h, flip, line.Value, FlagLayer.Image);
    }

    // flag_modern.flat_old：旧图标只取剪影，铺单色
    public void FlatOld(string name, double cx, double cy, double height, int ink) => Charge(name, ink, null, cx, cy, height);

    // 字(小篆或罗马字头)：遮罩按 180 像素字号成图，按字号缩放，居中
    public void Glyph(string key, double cx, double cy, double fontPx, int color)
    {
        FlagMask m = FlagKit.Get(key);
        if (m == null) return;
        double k = fontPx / FlagKit.GlyphPx;
        int w = Math.Max(1, (int)(m.Width * k)), h = Math.Max(1, (int)(m.Height * k));
        Canvas.Stamp(m.Sil, m.Width, m.Height, (int)(cx * R - w / 2.0), (int)(cy * R - h / 2.0), w, h, false, color, FlagLayer.Both);
    }

    public void SealGlyph(char ch, double cx, double cy, double size, int color) => Glyph("seal:" + ch, cx, cy, size * R, color);

    public void BigGlyph(char ch, double cx, double cy, double size, int color) => Glyph("seal:" + ch, cx, cy, size * R * 0.95, color);

    public void Letters(string text, double cx, double cy, double size, int color) => Glyph("latin:" + text, cx, cy, size * R, color);

    // ───────── flag_creator 的小件 ─────────
    public void Disc(double cx, double cy, double r, int ring, int inner)
    {
        Canvas.Ellipse((cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R, ring, FlagLayer.Image);
        Canvas.Ellipse((cx - r + 1.2) * R, (cy - r + 1.2) * R, (cx + r - 1.2) * R, (cy + r - 1.2) * R, inner, FlagLayer.Image);
        Canvas.EllipseOutline((cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R, (int)(1.2 * R), 0, FlagLayer.Emblem);
    }

    public void Seal(double cx, double cy, double s, int ring, int inner)
    {
        RawRect((cx - s) * R, (cy - s) * R, (cx + s) * R, (cy + s) * R, ring);
        RawRect((cx - s + 1.2) * R, (cy - s + 1.2) * R, (cx + s - 1.2) * R, (cy + s - 1.2) * R, inner);
        Canvas.RectOutline((cx - s) * R, (cy - s) * R, (cx + s) * R, (cy + s) * R, (int)(1.2 * R), 0, FlagLayer.Emblem);
    }

    // 牙旗火焰齿：旗尾一条齿带，四个大齿朝外
    public void Teeth(int color, double depth = 6.0, int n = 4)
    {
        double x0 = W - depth * R;
        RawRect(x0 - 1.0 * R, 0, x0, H, color);
        for (int i = 0; i < n; i++)
        {
            double y0 = H * i / (double)n, y1 = H * (i + 1) / (double)n;
            Canvas.Polygon(new[] { (x0, y0 + 0.6 * R), ((double)W, (y0 + y1) / 2), (x0, y1 - 0.6 * R) }, color, FlagLayer.Image);
        }
        Canvas.Rect(x0 - 1.0 * R, 0, x0, H, 0, FlagLayer.Emblem);
    }

    public void DoubleBorder(int outer, int inner)
    {
        Border(outer, 1.2, 0.0);
        Border(inner, 0.5, 2.2);
    }

    // 四角云头
    public void Clouds(int color, double inset = 4.6, double r = 1.9)
    {
        foreach ((double x, double y) in new[] { (inset, inset), (AW - inset, inset), (inset, AH - inset), (AW - inset, AH - inset) })
        {
            foreach ((double dx, double dy, double rr) in new[] { (0.0, 0.0, r), (-r * 0.8, r * 0.5, r * 0.7), (r * 0.8, r * 0.5, r * 0.7) })
                Canvas.Ellipse((x + dx - rr) * R, (y + dy - rr) * R, (x + dx + rr) * R, (y + dy + rr) * R, color, FlagLayer.Image);
            Canvas.Ellipse((x - r) * R, (y - r) * R, (x + r) * R, (y + r) * R, 0, FlagLayer.Emblem);
        }
    }

    // 文字饰带(不写真实文字)：一道带，带上一行抽象笔画
    public void ScriptBand(double y, int color, int field)
    {
        RawRect(4 * R, (y - 2.2) * R, (AW - 4) * R, (y + 2.2) * R, color);
        PyRandom rnd = new(7);
        double x = 7.0;
        double[] ws = { 1.2, 2.0, 2.8 }, hs = { 1.0, 1.6, 2.6 }, gaps = { 0.8, 1.4 };
        while (x < AW - 8)
        {
            double w = rnd.Choice(ws), h = rnd.Choice(hs);
            RawRect(x * R, (y + 1.2 - h) * R, (x + w) * R, (y + 1.2) * R, field);
            x += w + rnd.Choice(gaps);
        }
    }

    // ───────── 一、旗面分割(纹章的分割与寻常纹；只上色) ─────────
    private static List<(double x, double y)> EdgePoints(double x0, double x1, double y, string kind, double amp = 1.2, double step = 4.0)
    {
        List<(double, double)> pts = new();
        int n = (int)((x1 - x0) / step * 4) + 1;
        for (int i = 0; i <= n; i++)
        {
            double x = x0 + (x1 - x0) * i / n;
            double t = (x - x0) / step;
            double frac = t - Math.Floor(t);
            double dy = kind switch
            {
                "wavy" => amp * Math.Sin(t * 2 * Math.PI),
                "indented" => amp * (1 - 2 * Math.Abs(frac - 0.5) * 2),
                "embattled" => frac < 0.5 ? amp : -amp,
                _ => 0,
            };
            pts.Add((x, y + dy));
        }
        return pts;
    }

    public void PerFess(int a, int b, string edge = "plain")
    {
        Rect(0, 0, AW, AH, a);
        List<(double, double)> pts = new() { (0, AH) };
        pts.AddRange(EdgePoints(0, AW, AH / 2.0, edge));
        pts.Add((AW, AH));
        Poly(pts, b, false);
    }

    public void PerPale(int a, int b)
    {
        Rect(0, 0, AW / 2.0, AH, a);
        Rect(AW / 2.0, 0, AW, AH, b);
    }

    public void PerBend(int a, int b)
    {
        Rect(0, 0, AW, AH, a);
        Poly(Pts(0, 0, AW, AH, 0, AH), b, false);
    }

    public void PerSaltire(int a, int b)
    {
        Rect(0, 0, AW, AH, a);
        Poly(Pts(0, 0, AW / 2.0, AH / 2.0, 0, AH), b, false);
        Poly(Pts(AW, 0, AW / 2.0, AH / 2.0, AW, AH), b, false);
    }

    public void Quarterly(int a, int b)
    {
        Rect(0, 0, AW, AH, a);
        Rect(AW / 2.0, 0, AW, AH / 2.0, b);
        Rect(0, AH / 2.0, AW / 2.0, AH, b);
    }

    public void Gyronny(int a, int b)
    {
        Rect(0, 0, AW, AH, a);
        double cx = AW / 2.0, cy = AH / 2.0;
        (double, double)[] corners = { (0, 0), (cx, 0), (AW, 0), (AW, cy), (AW, AH), (cx, AH), (0, AH), (0, cy) };
        for (int i = 0; i < 8; i += 2) Poly(new[] { (cx, cy), corners[i], corners[(i + 1) % 8] }, b, false);
    }

    public void Chequy(int a, int b, int n = 6)
    {
        double s = AH / (double)n;
        for (int i = 0; i < (int)(AW / s) + 1; i++)
            for (int j = 0; j < n; j++)
                Rect(i * s, j * s, (i + 1) * s, (j + 1) * s, (i + j) % 2 == 0 ? a : b);
    }

    public void Lozengy(int a, int b, double s = 6.0)
    {
        Rect(0, 0, AW, AH, a);
        for (int i = -1; i < (int)(AW / s) + 2; i++)
            for (int j = -1; j < (int)(AH / s) + 2; j++)
                if (((i + j) % 2 + 2) % 2 == 0)
                {
                    double cx = i * s, cy = j * s;
                    Poly(Pts(cx, cy - s / 2, cx + s / 2, cy, cx, cy + s / 2, cx - s / 2, cy), b, false);
                }
    }

    public void Paly(int a, int b, int n = 6)
    {
        for (int i = 0; i < n; i++) Rect(AW * i / (double)n, 0, AW * (i + 1) / (double)n, AH, i % 2 == 0 ? a : b);
    }

    public void Barry(int a, int b, int n = 6)
    {
        for (int i = 0; i < n; i++) Rect(0, AH * i / (double)n, AW, AH * (i + 1) / (double)n, i % 2 == 0 ? a : b);
    }

    public void Bendy(int a, int b, int n = 6)
    {
        Rect(0, 0, AW, AH, a);
        double w = (AW + AH) / (double)n;
        for (int i = 0; i < n; i += 2)
        {
            double x = -AH + i * w;
            Poly(Pts(x, 0, x + w, 0, x + w + AH, AH, x + AH, AH), b, false);
        }
    }

    public void Fess(int field, int color, string edge = "plain")
    {
        Rect(0, 0, AW, AH, field);
        List<(double, double)> pts = EdgePoints(0, AW, AH * 0.36, edge);
        List<(double, double)> bottom = EdgePoints(0, AW, AH * 0.64, edge);
        bottom.Reverse();
        pts.AddRange(bottom);
        Poly(pts, color, false);
    }

    public void Pale(int field, int color)
    {
        Rect(0, 0, AW, AH, field);
        Rect(AW * 0.36, 0, AW * 0.64, AH, color);
    }

    public void Bend(int field, int color, bool sinister = false)
    {
        Rect(0, 0, AW, AH, field);
        (double x, double y)[] pts = Pts(-4, -2, 4, -2, AW + 4, AH - 6, AW + 4, AH + 2, AW - 4, AH + 2, -4, 6);
        if (sinister)
            for (int i = 0; i < pts.Length; i++) pts[i] = (AW - pts[i].x, pts[i].y);
        Poly(pts, color, false);
    }

    public void Chevron(int field, int color)
    {
        Rect(0, 0, AW, AH, field);
        Poly(Pts(0, AH * 0.95, AW / 2.0, AH * 0.22, AW, AH * 0.95, AW, AH * 0.95 + 0.1, AW, AH, AW - 7, AH,
                 AW / 2.0, AH * 0.52, 7, AH, 0, AH), color, false);
    }

    public void Cross(int field, int color, bool nordic = false, double w = 6.0)
    {
        Rect(0, 0, AW, AH, field);
        double cx = nordic ? AH / 2.0 : AW / 2.0;
        Rect(cx - w / 2, 0, cx + w / 2, AH, color);
        Rect(0, AH / 2.0 - w / 2, AW, AH / 2.0 + w / 2, color);
    }

    public void Saltire(int field, int color, double w = 5.0)
    {
        Rect(0, 0, AW, AH, field);
        Line(Pts(0, 0, AW, AH), w, color, false);
        Line(Pts(AW, 0, 0, AH), w, color, false);
    }

    public void Chief(int field, int color, double depth = 0.3, string edge = "plain")
    {
        Rect(0, 0, AW, AH, field);
        List<(double, double)> pts = new() { (0, 0), (AW, 0) };
        List<(double, double)> e = EdgePoints(0, AW, AH * depth, edge);
        e.Reverse();
        pts.AddRange(e);
        Poly(pts, color, false);
    }

    public void Pile(int field, int color)
    {
        Rect(0, 0, AW, AH, field);
        Poly(Pts(AW * 0.22, 0, AW * 0.78, 0, AW / 2.0, AH * 0.9), color, false);
    }

    public void HoistTriangle(int field, int color)
    {
        Rect(0, 0, AW, AH, field);
        Poly(Pts(0, 0, AW * 0.42, AH / 2.0, 0, AH), color, false);
    }

    public void Canton(int field, int color)
    {
        Rect(0, 0, AW, AH, field);
        Rect(0, 0, AW * 0.42, AH / 2.0, color);
    }

    public void Bordure(int field, int color, double w = 3.0)
    {
        Rect(0, 0, AW, AH, color);
        Rect(w, w, AW - w, AH - w, field);
    }

    public void Triband(int a, int b, int? c = null, bool vertical = false)
    {
        int cc = c ?? a;
        if (vertical)
        {
            Rect(0, 0, AW / 3.0, AH, a);
            Rect(AW / 3.0, 0, AW * 2 / 3.0, AH, b);
            Rect(AW * 2 / 3.0, 0, AW, AH, cc);
        }
        else
        {
            Rect(0, 0, AW, AH / 3.0, a);
            Rect(0, AH / 3.0, AW, AH * 2 / 3.0, b);
            Rect(0, AH * 2 / 3.0, AW, AH, cc);
        }
    }

    public static readonly string[] DivisionNames =
    {
        "plain", "per_fess", "per_fess_wavy", "per_fess_embattled", "per_pale", "per_bend", "per_saltire", "quarterly", "gyronny",
        "chequy", "lozengy", "paly", "barry", "bendy", "fess", "fess_wavy", "fess_indented", "pale", "bend", "bend_sinister", "chevron",
        "cross", "nordic_cross", "saltire", "chief", "chief_embattled", "pile", "hoist_triangle", "canton", "bordure", "triband", "triband_v",
    };

    public void Division(string name, int a, int b)
    {
        switch (name)
        {
            case "plain": Rect(0, 0, AW, AH, a); break;
            case "per_fess": PerFess(a, b); break;
            case "per_fess_wavy": PerFess(a, b, "wavy"); break;
            case "per_fess_embattled": PerFess(a, b, "embattled"); break;
            case "per_pale": PerPale(a, b); break;
            case "per_bend": PerBend(a, b); break;
            case "per_saltire": PerSaltire(a, b); break;
            case "quarterly": Quarterly(a, b); break;
            case "gyronny": Gyronny(a, b); break;
            case "chequy": Chequy(a, b); break;
            case "lozengy": Lozengy(a, b); break;
            case "paly": Paly(a, b); break;
            case "barry": Barry(a, b); break;
            case "bendy": Bendy(a, b); break;
            case "fess": Fess(a, b); break;
            case "fess_wavy": Fess(a, b, "wavy"); break;
            case "fess_indented": Fess(a, b, "indented"); break;
            case "pale": Pale(a, b); break;
            case "bend": Bend(a, b); break;
            case "bend_sinister": Bend(a, b, true); break;
            case "chevron": Chevron(a, b); break;
            case "cross": Cross(a, b); break;
            case "nordic_cross": Cross(a, b, true); break;
            case "saltire": Saltire(a, b); break;
            case "chief": Chief(a, b); break;
            case "chief_embattled": Chief(a, b, edge: "embattled"); break;
            case "pile": Pile(a, b); break;
            case "hoist_triangle": HoistTriangle(a, b); break;
            case "canton": Canton(a, b); break;
            case "bordure": Bordure(a, b); break;
            case "triband": Triband(a, b); break;
            case "triband_v": Triband(a, b, vertical: true); break;
        }
    }

    // ───────── 二、西方纹章的几何纹 ─────────
    public void Roundels(double cx, double cy, double s, int color, int n = 3)
    {
        double[] spots = n switch
        {
            1 => new[] { 0.0, 0 },
            2 => new[] { -0.5, 0, 0.5, 0 },
            5 => new[] { -0.6, -0.5, 0.6, -0.5, 0, 0, -0.6, 0.5, 0.6, 0.5 },
            _ => new[] { -0.55, -0.35, 0.55, -0.35, 0, 0.5 },
        };
        for (int i = 0; i < spots.Length; i += 2) Ellipse(cx + spots[i] * s, cy + spots[i + 1] * s, s * 0.3, s * 0.3, color);
    }

    public void Mullets(double cx, double cy, double s, int color, int n = 3)
    {
        double[] spots = n switch
        {
            1 => new[] { 0.0, 0 },
            6 => new[] { -0.6, -0.4, 0, -0.4, 0.6, -0.4, -0.6, 0.4, 0, 0.4, 0.6, 0.4 },
            _ => new[] { -0.55, -0.35, 0.55, -0.35, 0, 0.5 },
        };
        for (int i = 0; i < spots.Length; i += 2) Star(cx + spots[i] * s, cy + spots[i + 1] * s, s * (n == 1 ? 0.45 : 0.28), color);
    }

    public void CrossPattee(double cx, double cy, double s, int color)
    {
        double a = s * 0.18, b = s * 0.5;
        for (int rot = 0; rot < 4; rot++)
        {
            (double x, double y)[] pts = Pts(-a, 0, a, 0, b * 0.7, -b, -b * 0.7, -b);
            double ang = Rad(rot * 90);
            for (int i = 0; i < pts.Length; i++)
                pts[i] = (cx + pts[i].x * Math.Cos(ang) - pts[i].y * Math.Sin(ang), cy + pts[i].x * Math.Sin(ang) + pts[i].y * Math.Cos(ang));
            Poly(pts, color);
        }
        Ellipse(cx, cy, a * 1.1, a * 1.1, color);
    }

    public void CrossCouped(double cx, double cy, double s, int color)
    {
        double w = s * 0.24;
        Rect(cx - w / 2, cy - s / 2, cx + w / 2, cy + s / 2, color, true);
        Rect(cx - s / 2, cy - w / 2, cx + s / 2, cy + w / 2, color, true);
    }

    public void Tower(double cx, double cy, double s, int color)
    {
        foreach ((double dx, double hh) in new[] { (-0.32, 0.62), (0.0, 0.85), (0.32, 0.62) })
        {
            double x0 = cx + (dx - 0.13) * s, x1 = cx + (dx + 0.13) * s;
            double y0 = cy + s * 0.45 - hh * s;
            Rect(x0, y0, x1, cy + s * 0.45, color, true);
            for (int k = 0; k < 3; k++)
                if (k != 1)
                {
                    double xx = x0 + (x1 - x0) * k / 2.4;
                    Rect(xx, y0 - s * 0.08, xx + (x1 - x0) * 0.3, y0, color, true);
                }
        }
        Rect(cx - s * 0.45, cy + s * 0.1, cx + s * 0.45, cy + s * 0.45, color, true);
    }

    public void CrossedKeys(double cx, double cy, double s, int color)
    {
        foreach (int sign in new[] { -1, 1 })
        {
            double ang = Rad(35 * sign);
            (double, double) bow = (cx - Math.Sin(ang) * s * 0.35, cy - Math.Cos(ang) * s * 0.35);
            (double, double) tip = (cx + Math.Sin(ang) * s * 0.42, cy + Math.Cos(ang) * s * 0.42);
            Ring(bow.Item1, bow.Item2, s * 0.12, s * 0.06, color);
            Line(new[] { bow, tip }, s * 0.07, color);
        }
    }

    public void SwordUp(double cx, double cy, double s, int color, int? hilt = null)
    {
        int h = hilt ?? color;
        Poly(Pts(cx - s * 0.05, cy + s * 0.25, cx + s * 0.05, cy + s * 0.25, cx + s * 0.05, cy - s * 0.4, cx, cy - s * 0.5,
                 cx - s * 0.05, cy - s * 0.4), color);
        Rect(cx - s * 0.2, cy + s * 0.22, cx + s * 0.2, cy + s * 0.29, h, true);
        Rect(cx - s * 0.035, cy + s * 0.29, cx + s * 0.035, cy + s * 0.46, h, true);
    }

    public void Annulets(double cx, double cy, double s, int color, int n = 3)
    {
        for (int i = 0; i < n; i++) Ring(cx + (i - (n - 1) / 2.0) * s * 0.36, cy, s * 0.2, s * 0.07, color);
    }

    public void Lozenges(double cx, double cy, double s, int color, int n = 3)
    {
        for (int i = 0; i < n; i++)
        {
            double x = cx + (i - (n - 1) / 2.0) * s * 0.4;
            Poly(Pts(x, cy - s * 0.3, x + s * 0.17, cy, x, cy + s * 0.3, x - s * 0.17, cy), color);
        }
    }

    // ───────── 三、华夏纹饰 ─────────
    public void SunDisc(double cx, double cy, double r, int color, int ringColor)
    {
        Ellipse(cx, cy, r, r, color);
        Ring(cx, cy, r, 0.8, ringColor);
    }

    public void MoonDisc(double cx, double cy, double r, int color, int field)
    {
        Ellipse(cx, cy, r, r, color);
        Ellipse(cx + r * 0.42, cy - r * 0.2, r * 0.85, r * 0.85, field, false);
    }

    public void Dipper(double cx, double cy, double s, int color)
    {
        double[] raw = { -0.5, 0.1, -0.25, 0.25, -0.05, 0.05, -0.25, -0.15, 0.12, -0.2, 0.32, -0.32, 0.55, -0.25 };
        (double x, double y)[] p = new (double, double)[7];
        for (int i = 0; i < 7; i++) p[i] = (cx + raw[i * 2] * s, cy + raw[i * 2 + 1] * s);
        Line(new[] { p[0], p[1], p[2], p[3], p[0] }, s * 0.025, color);
        Line(new[] { p[2], p[4], p[5], p[6] }, s * 0.025, color);
        foreach ((double x, double y) in p) Star(x, y, s * 0.075, color, 4, 0.45);
    }

    public static readonly string[] Trigrams = { "111", "000", "001", "100", "010", "101", "011", "110" };

    public void Bagua(double cx, double cy, double r, int color)
    {
        for (int i = 0; i < Trigrams.Length; i++)
        {
            double a = Rad(-90 + i * 45);
            double tx = cx + r * Math.Cos(a), ty = cy + r * Math.Sin(a);
            for (int k = 0; k < 3; k++)
            {
                double off = (k - 1) * r * 0.16;
                double px = tx + off * Math.Cos(a), py = ty + off * Math.Sin(a);
                double nx = -Math.Sin(a), ny = Math.Cos(a);
                double len = r * 0.22, gap = r * 0.05;
                if (Trigrams[i][k] == '1')
                    Line(Pts(px - nx * len, py - ny * len, px + nx * len, py + ny * len), r * 0.08, color);
                else
                {
                    Line(Pts(px - nx * len, py - ny * len, px - nx * gap, py - ny * gap), r * 0.08, color);
                    Line(Pts(px + nx * gap, py + ny * gap, px + nx * len, py + ny * len), r * 0.08, color);
                }
            }
        }
    }

    public void Taiji(double cx, double cy, double r, int light, int dark)
    {
        Ellipse(cx, cy, r, r, light);
        Canvas.PieSlice((cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R, 90, 270, dark, FlagLayer.Image);
        Ellipse(cx, cy - r / 2, r / 2, r / 2, light, false);
        Ellipse(cx, cy + r / 2, r / 2, r / 2, dark, false);
        Ellipse(cx, cy - r / 2, r / 7, r / 7, dark, false);
        Ellipse(cx, cy + r / 2, r / 7, r / 7, light, false);
        Ring(cx, cy, r, 0.6, dark);
    }

    public void MeanderBorder(int color, double inset = 1.4, double w = 2.6)
    {
        double step = w * 1.5;
        for (int edge = 0; edge < 4; edge++)
        {
            int n = (int)(((edge % 2 == 0 ? AW : AH) - 2 * inset) / step);
            for (int i = 0; i < n; i++)
            {
                double t = inset + i * step, x, y;
                if (edge == 0) { x = t; y = inset; }
                else if (edge == 2) { x = t; y = AH - inset - w; }
                else if (edge == 1) { x = AW - inset - w; y = t; }
                else { x = inset; y = t; }
                double u = w / 4;
                Line(Pts(x, y + w, x, y, x + w, y, x + w, y + w - u, x + u, y + w - u, x + u, y + u, x + w - u * 1.8, y + u), u * 0.9, color);
            }
        }
    }

    public void SeaCliff(int color, int field, double? yy = null)
    {
        double y = yy ?? AH - 7;
        for (int k = 0; k < 3; k++)
        {
            double ly = y + k * 2.1;
            List<(double, double)> pts = new() { (0, AH) };
            for (int i = 0; i < 31; i++) pts.Add((AW * i / 30.0, ly + 0.8 * Math.Sin(i * Math.PI / 2.5)));
            pts.Add((AW, AH));
            Poly(pts, k % 2 == 0 ? color : field, k == 0);
        }
        foreach ((double dx, double h) in new[] { (-6.0, 5.0), (0.0, 8.0), (6.0, 5.0) })
            Poly(Pts(AW / 2.0 + dx - 2.6, y + 2, AW / 2.0 + dx, y + 2 - h, AW / 2.0 + dx + 2.6, y + 2), color);
    }

    public void RuyiCorners(int color, double inset = 4.5, double s = 2.6)
    {
        foreach ((double x, double y, int sx, int sy) in new[] { (inset, inset, 1, 1), (AW - inset, inset, -1, 1), (inset, AH - inset, 1, -1), (AW - inset, AH - inset, -1, -1) })
        {
            Ellipse(x, y, s * 0.6, s * 0.6, color);
            Ellipse(x + sx * s * 0.75, y, s * 0.42, s * 0.42, color);
            Ellipse(x, y + sy * s * 0.75, s * 0.42, s * 0.42, color);
            Line(Pts(x + sx * s * 0.5, y + sy * s * 0.5, x + sx * s * 1.6, y + sy * s * 1.6), s * 0.22, color);
        }
    }

    // ───────── 四、日本家纹(几何) ─────────
    public void MonTomoe(double cx, double cy, double r, int color, int n = 3)
    {
        for (int i = 0; i < n; i++)
        {
            double a = Rad(-90 + i * 360.0 / n);
            double hx = cx + r * 0.42 * Math.Cos(a), hy = cy + r * 0.42 * Math.Sin(a);
            Ellipse(hx, hy, r * 0.32, r * 0.32, color);
            List<(double, double)> tail = new() { (hx, hy) };
            for (int k = 0; k < 10; k++)
            {
                double t = k / 9.0;
                double aa = a + Rad(35 + t * 95);
                double rr = r * (0.42 + 0.48 * t);
                tail.Add((cx + rr * Math.Cos(aa), cy + rr * Math.Sin(aa)));
            }
            Line(tail, r * 0.2 * 1.0, color);
        }
        Ring(cx, cy, r * 1.05, r * 0.08, color);
    }

    public void MonHishi(double cx, double cy, double r, int color)
    {
        double s = r * 0.5;
        foreach ((int dx, int dy) in new[] { (0, -1), (1, 0), (0, 1), (-1, 0) })
        {
            double x = cx + dx * s * 0.62, y = cy + dy * s * 0.62;
            Poly(Pts(x, y - s * 0.56, x + s * 0.56, y, x, y + s * 0.56, x - s * 0.56, y), color);
        }
    }

    public void MonKuyo(double cx, double cy, double r, int color)
    {
        Ellipse(cx, cy, r * 0.32, r * 0.32, color);
        for (int i = 0; i < 8; i++)
        {
            double a = Rad(i * 45);
            Ellipse(cx + r * 0.72 * Math.Cos(a), cy + r * 0.72 * Math.Sin(a), r * 0.2, r * 0.2, color);
        }
    }

    public void MonHikiryo(double cx, double cy, double r, int color, int n = 2)
    {
        Ring(cx, cy, r, r * 0.12, color);
        for (int i = 0; i < n; i++)
        {
            double y = cy + (i - (n - 1) / 2.0) * r * 0.5;
            Rect(cx - r * 0.86, y - r * 0.14, cx + r * 0.86, y + r * 0.14, color, true);
        }
    }

    public void MonKikyo(double cx, double cy, double r, int color, int field)
    {
        for (int i = 0; i < 5; i++)
        {
            double a = Rad(-90 + i * 72);
            Ellipse(cx + r * 0.5 * Math.Cos(a), cy + r * 0.5 * Math.Sin(a), r * 0.42, r * 0.42, color);
        }
        Ellipse(cx, cy, r * 0.18, r * 0.18, field, false);
    }

    public void MonWachigai(double cx, double cy, double r, int color)
    {
        Ring(cx - r * 0.32, cy, r * 0.55, r * 0.13, color);
        Ring(cx + r * 0.32, cy, r * 0.55, r * 0.13, color);
    }

    public void MonKagome(double cx, double cy, double r, int color)
    {
        (double, double)[] pts = new (double, double)[7];
        for (int i = 0; i < 7; i++) pts[i] = (cx + r * Math.Cos(Rad(30 + i * 60)), cy + r * Math.Sin(Rad(30 + i * 60)));
        Line(pts, r * 0.16, color);
        Ellipse(cx, cy, r * 0.28, r * 0.28, color);
    }

    public void Mon(string kind, double cx, double cy, double r, int color)
    {
        switch (kind)
        {
            case "tomoe": MonTomoe(cx, cy, r, color); break;
            case "hishi": MonHishi(cx, cy, r, color); break;
            case "kuyo": MonKuyo(cx, cy, r, color); break;
            case "hikiryo": MonHikiryo(cx, cy, r, color); break;
            case "wachigai": MonWachigai(cx, cy, r, color); break;
            case "kagome": MonKagome(cx, cy, r, color); break;
        }
    }

    // ───────── 五、游牧塔木加(部落烙印)：每个印记是几笔折线，坐标在 [-1, 1] 方格里 ─────────
    public static readonly string[] TamgaNames = { "fork", "trident", "comb", "arrow", "hook", "ladder", "sun_tail", "chevrons" };

    private static double[][] TamgaStrokes(string kind) => kind switch
    {
        "fork" => new[] { new[] { 0, 1, 0, -0.2 }, new[] { -0.6, -1, 0, -0.2, 0.6, -1 } },
        "trident" => new[] { new[] { 0.0, 1, 0, -1 }, new[] { -0.7, -0.9, -0.7, -0.2, 0.7, -0.2, 0.7, -0.9 } },
        "comb" => new[] { new[] { -0.8, -0.4, 0.8, -0.4 }, new[] { -0.8, -0.4, -0.8, 0.8 }, new[] { 0, -0.4, 0, 0.8 }, new[] { 0.8, -0.4, 0.8, 0.8 }, new[] { 0, -0.4, 0, -1 } },
        "arrow" => new[] { new[] { 0.0, 1, 0, -1 }, new[] { -0.55, -0.45, 0, -1, 0.55, -0.45 }, new[] { -0.5, 0.6, 0.5, 0.6 } },
        "hook" => new[] { new[] { 0, -1, 0, 0.5, -0.5, 1, -0.9, 0.6 }, new[] { 0, -0.2, 0.7, -0.6 } },
        "ladder" => new[] { new[] { -0.5, -1, -0.5, 1 }, new[] { 0.5, -1, 0.5, 1 }, new[] { -0.5, -0.3, 0.5, -0.3 }, new[] { -0.5, 0.4, 0.5, 0.4 } },
        "sun_tail" => new[] { new[] { 0, 0.1, 0.0, 1 }, new[] { -0.6, 0.8, 0.6, 0.8 } },
        _ => new[] { new[] { -0.8, -0.2, 0, -0.9, 0.8, -0.2 }, new[] { -0.8, 0.6, 0, -0.1, 0.8, 0.6 } },
    };

    public void Tamga(double cx, double cy, double s, int color, string kind)
    {
        foreach (double[] stroke in TamgaStrokes(kind))
        {
            (double, double)[] pts = new (double, double)[stroke.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = (cx + stroke[i * 2] * s, cy + stroke[i * 2 + 1] * s);
            Line(pts, s * 0.2, color);
        }
        if (kind == "sun_tail") Ring(cx, cy - s * 0.45, s * 0.45, s * 0.2, color);
    }

    // ───────── 六、伊斯兰纹样 ─────────
    public void Crescent(double cx, double cy, double r, int color, int field, double tilt = 0.0)
    {
        Ellipse(cx, cy, r, r, color);
        double ox = r * 0.38 * Math.Cos(tilt), oy = r * 0.38 * Math.Sin(tilt);
        Ellipse(cx + ox, cy + oy, r * 0.82, r * 0.82, field, false);
    }

    public void Khatam(double cx, double cy, double r, int color) => Poly(StarPts(cx, cy, r * 1.25, 0.62, 8), color);

    public void Zulfiqar(double cx, double cy, double s, int color)
    {
        Poly(Pts(cx - s * 0.07, cy + s * 0.3, cx + s * 0.07, cy + s * 0.3, cx + s * 0.07, cy - s * 0.3, cx + s * 0.12, cy - s * 0.55,
                 cx + s * 0.02, cy - s * 0.4, cx, cy - s * 0.48, cx - s * 0.02, cy - s * 0.4, cx - s * 0.12, cy - s * 0.55,
                 cx - s * 0.07, cy - s * 0.3), color);
        Rect(cx - s * 0.24, cy + s * 0.27, cx + s * 0.24, cy + s * 0.34, color, true);
        Rect(cx - s * 0.04, cy + s * 0.34, cx + s * 0.04, cy + s * 0.52, color, true);
    }

    public void ZigzagBorder(int color, double w = 2.2)
    {
        foreach ((double y0, int sgn) in new[] { (0.0, 1), ((double)AH, -1) })
        {
            List<(double, double)> pts = new() { (0, y0) };
            int n = 20;
            for (int i = 0; i <= n; i++) pts.Add((AW * i / (double)n, y0 + sgn * (i % 2 == 1 ? w : w * 0.3)));
            pts.Add((AW, y0));
            Poly(pts, color);
        }
    }

    // ───────── 七、近代徽记 ─────────
    public void StarArc(double cx, double cy, double r, int color, int n = 5, double size = 2.2)
    {
        for (int i = 0; i < n; i++)
        {
            double a = Rad(200 + i * 140.0 / (n - 1));
            Star(cx + r * Math.Cos(a), cy + r * Math.Sin(a), size, color);
        }
    }

    public void StarCircle(double cx, double cy, double r, int color, int n = 8, double size = 1.8)
    {
        for (int i = 0; i < n; i++)
        {
            double a = Rad(-90 + i * 360.0 / n);
            Star(cx + r * Math.Cos(a), cy + r * Math.Sin(a), size, color);
        }
    }

    public void RisingSun(double cx, double cy, double r, int color, int rays = 12)
    {
        Canvas.PieSlice((cx - r) * R, (cy - r) * R, (cx + r) * R, (cy + r) * R, 180, 360, color, FlagLayer.Both);
        for (int i = 0; i < rays; i++)
        {
            double a = Rad(180 + (i + 0.5) * 180 / rays);
            Line(Pts(cx + r * 1.15 * Math.Cos(a), cy + r * 1.15 * Math.Sin(a), cx + r * 1.7 * Math.Cos(a), cy + r * 1.7 * Math.Sin(a)), 0.7, color);
        }
    }

    public void Cog(double cx, double cy, double r, int color, int field, int teeth = 10)
    {
        for (int i = 0; i < teeth; i++)
        {
            double a = Rad(i * 360.0 / teeth), w = Rad(360.0 / teeth / 4);
            Poly(Pts(cx + r * 0.8 * Math.Cos(a - w), cy + r * 0.8 * Math.Sin(a - w), cx + r * Math.Cos(a - w * 0.7), cy + r * Math.Sin(a - w * 0.7),
                     cx + r * Math.Cos(a + w * 0.7), cy + r * Math.Sin(a + w * 0.7), cx + r * 0.8 * Math.Cos(a + w), cy + r * 0.8 * Math.Sin(a + w)), color);
        }
        Ellipse(cx, cy, r * 0.82, r * 0.82, color);
        Ellipse(cx, cy, r * 0.38, r * 0.38, field, false);
    }

    public void Book(double cx, double cy, double s, int color, int edge)
    {
        Poly(Pts(cx - s * 0.5, cy - s * 0.3, cx, cy - s * 0.2, cx + s * 0.5, cy - s * 0.3, cx + s * 0.5, cy + s * 0.3, cx, cy + s * 0.4,
                 cx - s * 0.5, cy + s * 0.3), color);
        Line(Pts(cx, cy - s * 0.2, cx, cy + s * 0.4), s * 0.04, edge);
    }

    public void Anchor(double cx, double cy, double s, int color)
    {
        Ring(cx, cy - s * 0.42, s * 0.1, s * 0.05, color);
        Line(Pts(cx, cy - s * 0.32, cx, cy + s * 0.42), s * 0.08, color);
        Line(Pts(cx - s * 0.22, cy - s * 0.18, cx + s * 0.22, cy - s * 0.18), s * 0.07, color);
        List<(double, double)> arc = new();
        for (int a = 10; a < 171; a += 16) arc.Add((cx + s * 0.38 * Math.Cos(Rad(a)), cy + s * 0.12 + s * 0.3 * Math.Sin(Rad(a))));
        Line(arc, s * 0.08, color);
    }

    public void Wreath(double cx, double cy, double r, int color)
    {
        foreach (int side in new[] { -1, 1 })
        {
            List<(double, double)> stem = new();
            for (int a = -55; a < 101; a += 13) stem.Add((cx + side * r * Math.Cos(Rad(a)), cy + r * Math.Sin(Rad(a))));
            Line(stem, 0.7, color);
            for (int a = -48; a < 101; a += 25)
            {
                double x = cx + side * r * Math.Cos(Rad(a)), y = cy + r * Math.Sin(Rad(a));
                double tang = Math.Atan2(Math.Cos(Rad(a)), -side * Math.Sin(Rad(a)));
                foreach (int off in new[] { -1, 1 })
                {
                    double rot = tang + off * 0.55;
                    (double, double)[] pts = new (double, double)[12];
                    for (int t = 0; t < 12; t++)
                    {
                        double tt = t / 12.0 * 2 * Math.PI;
                        double px = 2.3 * Math.Cos(tt) + 2.0, py = 1.05 * Math.Sin(tt);
                        pts[t] = (x + px * Math.Cos(rot) - py * Math.Sin(rot), y + px * Math.Sin(rot) + py * Math.Cos(rot));
                    }
                    Poly(pts, color);
                }
            }
        }
    }

    // 三辰：日(左)、月(右)、北斗七星(下方横跨)——周礼"日月为常"，天子之旗
    public void Sanchen(double cx, double cy, double s, int sun, int moon, int star, int ground)
    {
        SunDisc(cx - s * 0.3, cy - s * 0.17, s * 0.14, sun, star);
        Crescent(cx + s * 0.3, cy - s * 0.17, s * 0.14, moon, ground, 0.4);
        Dipper(cx, cy + s * 0.2, s * 0.5, star);
    }
}
