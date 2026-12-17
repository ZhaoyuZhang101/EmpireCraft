using System;
using System.Collections.Generic;
using System.Text;
using EmpireCraft.Scripts.Data;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 自制国旗的画法(纯 C#，服务器与手机照样画)：旗面 → 各件从下到上 → 花边，画在同一张 600×400 底稿上，
// 地图铺旗、圆徽照旧从底稿取；整旗成图比规则旗细一倍(117×78 格，一格一像素)，一两个字、细纹也看得清。
// 每件先按最大尺寸画成一片(Piece：墨、暗线、固定色、镂空)，摆放时缩放旋转翻面，换颜色不用重画。
public static partial class FlagMaker
{
    private const int AW = FlagCanvas.AW, AH = FlagCanvas.AH, R = FlagCanvas.R, W = FlagCanvas.W, H = FlagCanvas.H;
    public const float LeastSize = 3f, MostSize = 60f, MostStretch = 16f;
    private const int None = -1, Ink = -2, Dark = -3;

    public static readonly string[] Trims = { "none", "border", "double", "meander", "clouds", "zigzag" };
    public static readonly string[] Holders = { "none", "disc", "ring", "square", "shield" };

    public sealed class Piece
    {
        public int Wide, High;
        public byte[] Code;      // 0 空 1 墨 2 暗线 3+ 固定色
        public bool[] Relief;
        public int[] Fixed;
        public double Unit;      // 缩放 = size × R / Unit
        public int Own = 0xC8A04A;   // 原色(起手那面旗的主纹里用得最多的颜色)
    }

    // ───────── 整旗 ─────────
    public static FlagImage Draw(FlagDesign design, string name)
    {
        FlagCanvas canvas = Paint(design, name);
        if (FlagArt.BadgeMode || FlagFinish.Grab)
        {
            FlagFinish.Captured = canvas;
            return null;
        }
        FlagFinish.Shape shape = ShapeOf(design);
        // 方幡：上有横杆、下有穗，颜色随花边
        if (shape == FlagFinish.Shape.Vexillum)
        {
            canvas.Rect(0, 0, W, BarHigh * R, design.trimColor, FlagLayer.Image);
            canvas.Rect(0, FringeTop * R, W, H, design.trimColor, FlagLayer.Image);
        }
        return Finish(canvas, shape);
    }

    private const double BarHigh = 2, FringeTop = 37;

    private static FlagFinish.Shape ShapeOf(FlagDesign design) =>
        Enum.TryParse(design.shape, out FlagFinish.Shape shape) && Enum.IsDefined(typeof(FlagFinish.Shape), shape) ? shape : FlagFinish.Shape.Plain;

    public static FlagCanvas Paint(FlagDesign design, string name)
    {
        FlagArt f = new(design.a);
        Layers own = design.origin == null ? null : LayersOf(design.origin);
        if (design.layout == "origin" && own != null)
        {
            Array.Copy(own.Bare, f.Canvas.Rgb, own.Bare.Length);
            Array.Copy(own.BareRelief, f.Canvas.Emblem, own.BareRelief.Length);
            f.Canvas.BorderColor = own.Border;
        }
        else PaintField(f, design.layout, design.a, design.b, design.c);
        FlagItem main = null;
        double most = 0;
        if (design.items != null)
            foreach (FlagItem item in design.items)
            {
                if (item == null || Put(f, design, item, name) is not { } size) continue;
                double span = Math.Max(size.w, size.h);
                if (span <= most) continue;
                most = span;
                main = item;
            }
        if (main != null) f.Focus(main.x, main.y, most);
        Trim(f, design.trim, design.trimColor);
        return f.Canvas;
    }

    public static void PaintField(FlagArt f, string layout, int a, int b, int c)
    {
        if (layout is "triband" or "triband_v") f.Triband(a, b, c, layout == "triband_v");
        else f.Division(Array.IndexOf(FlagArt.DivisionNames, layout) >= 0 ? layout : "plain", a, b);
    }

    public static void Trim(FlagArt f, string trim, int color)
    {
        switch (trim)
        {
            case "border": f.Border(color, 1.0, 0.8); break;
            case "double":
                f.Border(color, 1.0, 0.0);
                f.Border(color, 0.6, 2.2);
                break;
            case "meander":
                if (FlagArt.BadgeMode) f.Canvas.BorderColor ??= color;
                else f.MeanderBorder(color);
                break;
            case "clouds": if (!FlagArt.BadgeMode) f.Clouds(color); break;
            case "zigzag": if (!FlagArt.BadgeMode) f.ZigzagBorder(color); break;
        }
    }

    // 一件连底托占多宽多高(格，没转之前)；画不出的(没这个图案、没有字)给 null
    public static (double w, double h)? Bounds(FlagDesign design, FlagItem item, string name)
    {
        Piece piece = PieceOf(design, item, name);
        if (piece == null) return null;
        (double kx, double ky) = Scale(item, piece);
        double w = piece.Wide * kx / R, h = piece.High * ky / R, r = HolderSize(item.holder, w, h);
        return r > 0 ? (r * 2, r * 2) : (w, h);
    }

    // 横竖各放大多少：拉伸只加长一边，另一边照大小
    private static (double x, double y) Scale(FlagItem item, Piece piece)
    {
        double k = Math.Max(LeastSize, Math.Min(MostSize, item.size)) * R / piece.Unit, s = Math.Max(1 / MostStretch, Math.Min(MostStretch, item.stretch));
        return (k * Math.Max(1, s), k * Math.Max(1, 1 / s));
    }

    // 从 size、stretch 起，宽乘 x、高乘 y
    public static void Pull(FlagItem item, float size, float stretch, float x, float y)
    {
        float wide = Math.Max(LeastSize, Math.Min(MostSize, size * Math.Max(1f, stretch) * x)), high = Math.Max(LeastSize, Math.Min(MostSize, size * Math.Max(1f, 1f / stretch) * y));
        float ratio = Math.Max(1f / MostStretch, Math.Min(MostStretch, wide / high));
        // 快到正方时吸住
        item.stretch = Math.Abs(ratio - 1f) < 0.04f ? 1f : (float)Math.Round(ratio, 4);
        item.size = (float)Math.Round(Math.Min(wide, high), 2);
    }

    private static double HolderSize(string holder, double w, double h) => holder switch
    {
        "disc" or "ring" => Math.Sqrt(w * w + h * h) * 0.46 + 1.4,
        "square" => Math.Max(w, h) / 2 + 2.0,
        "shield" => Math.Max(w, h) * 0.6 + 1.6,
        _ => 0,
    };

    private static (double w, double h)? Put(FlagArt f, FlagDesign design, FlagItem item, string name)
    {
        Piece piece = PieceOf(design, item, name);
        if (piece == null) return null;
        int ink = item.color < 0 ? piece.Own : item.color;
        (double kx, double ky) = Scale(item, piece);
        double w = piece.Wide * kx / R, h = piece.High * ky / R, r = HolderSize(item.holder, w, h);
        switch (item.holder)
        {
            case "disc":
                f.Ellipse(item.x, item.y, r, r, item.back, false);
                f.Ring(item.x, item.y, r, 0.9, ink);
                break;
            case "ring": f.Ring(item.x, item.y, r, 1.3, item.back); break;
            case "square":
                f.Rect(item.x - r, item.y - r, item.x + r, item.y + r, ink, true);
                f.Rect(item.x - r + 0.9, item.y - r + 0.9, item.x + r - 0.9, item.y + r - 0.9, item.back);
                Flatten(f.Canvas, item, r);
                break;
            case "shield":
                Shield(f, item.x, item.y, r, ink, true);
                Shield(f, item.x, item.y, r - 0.9, item.back, false);
                Flatten(f.Canvas, item, r * 1.3);
                break;
        }
        Stamp(f.Canvas, piece, item, kx, ky, ink);
        return r > 0 ? (r * 2, r * 2) : (w, h);
    }

    // 底托里面是平的：框那一遍画出来的浮雕记号，落在托色上的抹掉
    private static void Flatten(FlagCanvas canvas, FlagItem item, double half)
    {
        for (int y = Math.Max(0, (int)((item.y - half) * R)); y <= Math.Min(H - 1, (int)((item.y + half) * R)); y++)
            for (int x = Math.Max(0, (int)((item.x - half) * R)); x <= Math.Min(W - 1, (int)((item.x + half) * R)); x++)
                if (canvas.Rgb[y * W + x] == item.back) canvas.Emblem[y * W + x] = false;
    }

    public static void Shield(FlagArt f, double cx, double cy, double r, int color, bool relief)
    {
        List<(double x, double y)> pts = new() { (cx - r, cy - r), (cx + r, cy - r), (cx + r, cy + r * 0.1) };
        for (int i = 1; i <= 12; i++)
        {
            double t = i / 12.0 * Math.PI;
            pts.Add((cx + r * Math.Cos(t), cy + r * 0.1 + r * 1.05 * Math.Pow(Math.Sin(t), 0.85)));
        }
        f.Poly(pts, color, relief);
    }

    private static void Stamp(FlagCanvas canvas, Piece piece, FlagItem item, double kx, double ky, int ink)
    {
        double turn = FlagArt.Rad(item.turn), cos = Math.Cos(turn), sin = Math.Sin(turn), cx = item.x * R, cy = item.y * R;
        double halfW = piece.Wide * kx / 2, halfH = piece.High * ky / 2;
        double reachX = Math.Abs(halfW * cos) + Math.Abs(halfH * sin), reachY = Math.Abs(halfW * sin) + Math.Abs(halfH * cos);
        int dark = Shade(ink, 0.36);
        for (int y = Math.Max(0, (int)(cy - reachY)); y <= Math.Min(H - 1, (int)(cy + reachY)); y++)
        {
            double dy = y + 0.5 - cy;
            for (int x = Math.Max(0, (int)(cx - reachX)); x <= Math.Min(W - 1, (int)(cx + reachX)); x++)
            {
                double dx = x + 0.5 - cx;
                double u = (dx * cos + dy * sin) / kx, v = (-dx * sin + dy * cos) / ky;
                if (item.flip) u = -u;
                if (item.flop) v = -v;
                int px = (int)Math.Floor(u + piece.Wide / 2.0), py = (int)Math.Floor(v + piece.High / 2.0);
                if ((uint)px >= piece.Wide || (uint)py >= piece.High) continue;
                int at = py * piece.Wide + px;
                byte code = piece.Code[at];
                if (code == 0) continue;
                int to = y * W + x;
                canvas.Rgb[to] = code == 1 ? ink : code == 2 ? dark : piece.Fixed[code - 3];
                canvas.Emblem[to] = piece.Relief[at];
            }
        }
    }

    private static int Shade(int c, double k) => ((int)(((c >> 16) & 0xFF) * k) << 16) | ((int)(((c >> 8) & 0xFF) * k) << 8) | (int)((c & 0xFF) * k);

    // ───────── 一片 ─────────
    private static readonly Dictionary<string, Piece> Pieces = new();
    private static readonly object Gate = new();

    public static Piece PieceOf(FlagDesign design, FlagItem item, string name)
    {
        if (item == null) return null;
        if (item.kind == FlagItem.Origin) return design?.origin == null ? null : LayersOf(design.origin)?.Mark;
        string key;
        if (item.kind == FlagItem.Text)
        {
            string words = item.Words(name);
            if (words.Length == 0) return null;
            StringBuilder all = new();
            all.Append("t|").Append(words).Append('|').Append(item.font).Append(item.vertical ? "|v" : "|h");
            if (item.glyphs != null)
                foreach (char ch in words)
                    if (item.glyphs.TryGetValue(ch.ToString(), out string glyph)) all.Append('|').Append(ch).Append(glyph);
            key = all.ToString();
        }
        else if (FlagCharges.Find(item.kind) != null) key = item.kind;
        else return null;
        lock (Gate)
        {
            if (Pieces.TryGetValue(key, out Piece cached)) return cached;
            if (Pieces.Count > 160) Pieces.Clear();
            return Pieces[key] = item.kind == FlagItem.Text ? Lettering(item, item.Words(name)) : Cut(FlagCharges.Find(item.kind));
        }
    }

    private const double Nominal = 34;   // 图案按这么高画一片

    private static Piece Cut(FlagCharges.Charge charge)
    {
        bool blank = FlagCanvas.Blank;
        FlagCanvas.Blank = false;
        try
        {
            FlagArt f = new(None);
            charge.Draw(f, AW / 2.0, AH / 2.0, Nominal, Ink, Dark, None);
            return Crop(f.Canvas.Rgb, f.Canvas.Emblem, W, H, Nominal * R);
        }
        finally
        {
            FlagCanvas.Blank = blank;
        }
    }

    // 从底稿上裁出一片：没画到的与镂空的是空
    private static Piece Crop(int[] rgb, bool[] relief, int wide, int high, double unit, bool own = false)
    {
        int x0 = wide, y0 = high, x1 = -1, y1 = -1;
        Dictionary<int, int> tally = new();
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide; x++)
            {
                int c = rgb[y * wide + x];
                if (c == None) continue;
                x0 = Math.Min(x0, x);
                x1 = Math.Max(x1, x);
                y0 = Math.Min(y0, y);
                y1 = Math.Max(y1, y);
                tally.TryGetValue(c, out int n);
                tally[c] = n + 1;
            }
        if (x1 < x0) return null;
        Dictionary<int, byte> codes = new() { [Ink] = 1, [Dark] = 2 };
        List<int> palette = new();
        Piece piece = new() { Wide = x1 - x0 + 1, High = y1 - y0 + 1, Unit = unit };
        if (own)
        {
            // 起手那面旗的主纹：用得最多的颜色当墨，换颜色换的是它
            int most = 0;
            foreach (KeyValuePair<int, int> pair in tally)
                if (pair.Value > most) (piece.Own, most) = (pair.Key, pair.Value);
            codes[piece.Own] = 1;
            piece.Unit = Math.Max(piece.Wide, piece.High);
        }
        foreach (int c in tally.Keys)
            if (!codes.ContainsKey(c))
            {
                if (palette.Count >= 250)
                {
                    codes[c] = 1;
                    continue;
                }
                palette.Add(c);
                codes[c] = (byte)(palette.Count + 2);
            }
        piece.Fixed = palette.ToArray();
        piece.Code = new byte[piece.Wide * piece.High];
        piece.Relief = new bool[piece.Code.Length];
        for (int y = 0; y < piece.High; y++)
            for (int x = 0; x < piece.Wide; x++)
            {
                int from = (y0 + y) * wide + x0 + x, to = y * piece.Wide + x;
                if (rgb[from] == None) continue;
                piece.Code[to] = codes[rgb[from]];
                piece.Relief[to] = relief[from];
            }
        return piece;
    }

    // 一行(竖排是一列)字：一字占 100 见方
    private static Piece Lettering(FlagItem item, string words)
    {
        const int em = 100, spare = 12;   // 个别字形比字框略高略宽
        List<(bool[] mask, int w, int h, int broad, int tall, int cell)> glyphs = new();
        foreach (char ch in words)
        {
            (bool[] mask, int w, int h, int px) = FlagGlyphs.Find(item, ch);
            if (mask == null) continue;
            int broad = Math.Max(1, w * em / px), tall = Math.Max(1, h * em / px);
            glyphs.Add((mask, w, h, broad, tall, FlagItem.Wide(ch) ? em : broad + 12));
        }
        if (glyphs.Count == 0) return null;
        int wide = 0, high = 0;
        foreach ((bool[] _, int _, int _, int broad, int _, int cell) in glyphs)
        {
            wide = item.vertical ? Math.Max(wide, Math.Max(broad, cell)) : wide + cell;
            high = item.vertical ? high + em : em;
        }
        int fullW = wide + spare * 2, fullH = high + spare * 2, at = spare;
        int[] rgb = new int[fullW * fullH];
        bool[] relief = new bool[rgb.Length];
        for (int i = 0; i < rgb.Length; i++) rgb[i] = None;
        foreach ((bool[] mask, int w, int h, int broad, int tall, int cell) in glyphs)
        {
            int ox = item.vertical ? (fullW - broad) / 2 : at + (cell - broad) / 2, oy = (item.vertical ? at : spare) + (em - tall) / 2;
            for (int y = 0; y < tall; y++)
                for (int x = 0; x < broad; x++)
                {
                    int tx = ox + x, ty = oy + y;
                    if ((uint)tx >= fullW || (uint)ty >= fullH || !Sample(mask, w, h, (x + 0.5) * w / broad - 0.5, (y + 0.5) * h / tall - 0.5)) continue;
                    rgb[ty * fullW + tx] = Ink;
                    relief[ty * fullW + tx] = true;
                }
            at += item.vertical ? em : cell;
        }
        return Crop(rgb, relief, fullW, fullH, em);
    }

    private static bool Sample(bool[] mask, int w, int h, double x, double y)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double tx = x - x0, ty = y - y0;
        double At(int px, int py) => mask[Math.Max(0, Math.Min(h - 1, py)) * w + Math.Max(0, Math.Min(w - 1, px))] ? 1 : 0;
        return At(x0, y0) * (1 - tx) * (1 - ty) + At(x0 + 1, y0) * tx * (1 - ty) + At(x0, y0 + 1) * (1 - tx) * ty + At(x0 + 1, y0 + 1) * tx * ty >= 0.5;
    }
}
