using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 近代国旗(照 Tools/IconForge/flag_modern.py)：民族层(立国时定：构图、本文明色系里抽的民族色) + 执政党层(随执政理念换：党色、党徽、
// 理念的设计倾向)。用原色，不套旧铜调；极简的国家(东亚多)只画一两色加一个几何形。撞上现实国旗的格局就换色、换位。
// 另有华夏的过渡期旗：三辰旗、龙旗，与古代的五德牙旗。
public static class FlagModern
{
    private const int AW = FlagArt.AW, AH = FlagArt.AH, R = FlagArt.R;
    private static readonly int GOLD = FlagArt.GOLD, BONE = FlagArt.BONE;
    private static int C(string h) => FlagCanvas.Hex(h);

    public sealed class Nation
    {
        public string Civ, Layout, Name;
        public int Dark, Light, Third;
        public long Seed;
        public bool Minimal;
        public string SocialistVariant;
    }

    // 执政理念：党色与纹样池
    public static readonly Dictionary<string, (int party, string[] pool)> Ideology = new()
    {
        ["共产主义"] = (C("#C8102E"), new[] { "star", "star_canton_ring", "wreath_star", "star_circle" }),
        ["社会主义"] = (C("#A6192E"), new[] { "cog_wheat", "cog", "wreath_cog", "book" }),
        ["社会民主"] = (C("#E03C31"), new[] { "rose", "wreath_rose", "rose_star" }),
        ["社会自由"] = (C("#2E86C1"), new[] { "dove", "rising_sun", "book" }),
        ["自由意志"] = (C("#F2A900"), new[] { "torch", "torch_stars", "star" }),
        ["资本主义"] = (C("#00843D"), new[] { "coins", "anchor", "cog" }),
        ["保守自由"] = (C("#1F4E9C"), new[] { "oak", "wreath_oak", "anchor" }),
        ["中间派"] = (C("#7A3E9D"), new[] { "ring", "star_arc", "star_circle" }),
        ["保守主义"] = (C("#002868"), new[] { "crown", "wreath_crown", "oak" }),
        ["宗教民主"] = (C("#F4F1E6"), new[] { "radiance", "wreath_radiance" }),
        ["威权主义"] = (C("#4A4A4F"), new[] { "sword", "sword_laurel", "eagle" }),
        ["军国主义"] = (C("#141414"), new[] { "crossed_swords", "eagle", "wreath_sword" }),
    };

    public static readonly Dictionary<string, string> Style = new()
    {
        ["共产主义"] = "communist", ["社会主义"] = "socialist", ["社会民主"] = "liberal", ["社会自由"] = "liberal", ["自由意志"] = "liberal",
        ["资本主义"] = "liberal", ["保守自由"] = "liberal", ["中间派"] = "liberal", ["保守主义"] = "monarchist", ["宗教民主"] = "religious",
        ["威权主义"] = "authoritarian", ["军国主义"] = "militarist",
    };

    // 近代旗色(与史实真旗同一套)
    public static readonly Dictionary<string, int> FlagColours = new()
    {
        ["red"] = C("#CE1126"), ["crimson"] = C("#C8102E"), ["scarlet"] = C("#ED2939"), ["white"] = C("#FFFFFF"), ["royal"] = C("#0038A8"),
        ["navy"] = C("#00247D"), ["sky"] = C("#75AADB"), ["green"] = C("#007A3D"), ["forest"] = C("#006C35"), ["yellow"] = C("#FCD116"),
        ["gold"] = C("#FFD700"), ["orange"] = C("#E87722"), ["black"] = C("#111111"), ["maroon"] = C("#8D153A"), ["teal"] = C("#00877A"),
        ["purple"] = C("#6A2D7E"), ["qing"] = C("#0A2A8C"),
    };

    // 各文明的代表色(重复=权重)
    public static readonly Dictionary<string, string[]> CivColours = new()
    {
        ["华夏"] = new[] { "red", "red", "red", "qing", "qing", "white", "yellow", "gold", "black" },
        ["日本"] = new[] { "white", "white", "white", "crimson", "crimson", "red", "navy", "black" },
        ["游牧"] = new[] { "sky", "sky", "sky", "yellow", "yellow", "gold", "white", "red" },
        ["罗马"] = new[] { "purple", "purple", "crimson", "crimson", "gold", "gold", "white", "maroon" },
        ["埃及"] = new[] { "red", "red", "white", "white", "black", "black", "gold", "green" },
        ["西方"] = new[] { "royal", "royal", "navy", "white", "white", "red", "red", "yellow" },
        ["伊斯兰"] = new[] { "green", "green", "green", "forest", "white", "white", "black", "red" },
    };

    // 构图按文明偏重
    public static readonly Dictionary<string, string[]> CivLayouts = new()
    {
        ["华夏"] = new[] { "field", "field", "canton", "canton", "stars", "disc", "border", "triband_h", "bicolor", "quartered" },
        ["游牧"] = new[] { "field_hoist", "field", "hoist_band", "disc", "stars", "triband_v", "bicolor", "chevron" },
        ["罗马"] = new[] { "field", "border", "triband_v", "triband_h", "quartered", "center_cross", "diagonal", "bicolor" },
        ["埃及"] = new[] { "field", "chevron", "hoist_triangle", "triband_h", "disc", "stars", "bicolor", "diagonal" },
        ["日本"] = new[] { "field", "field", "disc", "border", "field_hoist", "bicolor", "canton" },
        ["西方"] = new[] { "nordic", "center_cross", "saltire", "quartered", "canton", "triband_v", "triband_h", "diagonal", "field", "border" },
        ["伊斯兰"] = new[] { "field", "field_hoist", "hoist_band", "chevron", "hoist_triangle", "disc", "triband_h", "stars" },
    };

    private static readonly Dictionary<string, double> CivMinimal = new()
    {
        ["华夏"] = 0.7, ["日本"] = 0.8, ["游牧"] = 0.4, ["罗马"] = 0.25, ["埃及"] = 0.25, ["西方"] = 0.25, ["伊斯兰"] = 0.3,
    };

    private static readonly Dictionary<string, string[]> CivMinimalShapes = new()
    {
        ["华夏"] = new[] { "star", "stars", "white_sun", "iron_star" }, ["日本"] = new[] { "disc", "disc", "ring", "mon" },
        ["游牧"] = new[] { "sun", "sun", "tamga", "ring" }, ["罗马"] = new[] { "star", "eagle", "eagle" }, ["埃及"] = new[] { "stars", "star", "eagle" },
        ["西方"] = new[] { "cross", "cross", "star" }, ["伊斯兰"] = new[] { "crescent", "crescent", "star8", "stars" },
    };

    private const double CivEmblemShare = 0.65;

    // 现实里的极简旗(底色、形、形的颜色、位置)
    private static readonly HashSet<string> RealMinimal = new()
    {
        "red star yellow center", "white disc red center", "green disc red center", "green disc red hoist", "blue disc yellow hoist",
        "blue disc yellow center", "red star yellow canton", "red star_row yellow canton", "blue star white center", "white ring red center",
        "red disc white center", "blue disc white center", "white star red center", "red star white center", "red cross white center",
        "red cross white hoist",
    };

    private static readonly Dictionary<string, Dictionary<string, string>> CivPartySwap = new()
    {
        ["华夏"] = new() { ["eagle"] = "sword", ["crown"] = "star_canton_ring", ["wreath_crown"] = "star", ["rose"] = "plum", ["wreath_rose"] = "plum",
                         ["rose_star"] = "plum", ["radiance"] = "star", ["wreath_radiance"] = "star" },
        ["日本"] = new() { ["eagle"] = "sword", ["rose"] = "plum", ["wreath_rose"] = "plum", ["rose_star"] = "plum", ["crown"] = "ring", ["wreath_crown"] = "ring" },
        ["伊斯兰"] = new() { ["eagle"] = "sword", ["crown"] = "star", ["wreath_crown"] = "star", ["radiance"] = "star", ["wreath_radiance"] = "star" },
        ["游牧"] = new() { ["crown"] = "star", ["wreath_crown"] = "star", ["rose"] = "star", ["wreath_rose"] = "star" },
    };

    private static readonly string[] NationNames = { "安", "康", "平", "和", "新", "嘉", "正", "吉", "祥", "华", "夏", "明" };

    // ───────── 色 ─────────
    private static double Lum(int c) => FlagAncient.Lum(c);
    private static bool Light(int c) => Lum(c) >= 0.55;

    private static void Hls(int c, out double h, out double l, out double s)
    {
        double r = ((c >> 16) & 0xFF) / 255.0, g = ((c >> 8) & 0xFF) / 255.0, b = (c & 0xFF) / 255.0;
        double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
        l = (mx + mn) / 2;
        if (mx == mn)
        {
            h = 0;
            s = 0;
            return;
        }
        s = l <= 0.5 ? (mx - mn) / (mx + mn) : (mx - mn) / (2.0 - mx - mn);
        double rc = (mx - r) / (mx - mn), gc = (mx - g) / (mx - mn), bc = (mx - b) / (mx - mn);
        if (r == mx) h = bc - gc;
        else if (g == mx) h = 2.0 + rc - bc;
        else h = 4.0 + gc - rc;
        h = h / 6.0 % 1.0;
        if (h < 0) h += 1.0;
    }

    // 粗分色名(查撞真实国旗用)
    public static string HueName(int c)
    {
        Hls(c, out double h, out double l, out double sat);
        if (l > 0.85 || (sat < 0.2 && l > 0.6)) return "white";
        if (l < 0.15 || (sat < 0.2 && l < 0.35)) return "black";
        double deg = h * 360;
        if (deg < 15 || deg >= 330) return "red";
        if (deg < 40) return "orange";
        if (deg < 70) return "yellow";
        if (deg < 170) return "green";
        if (deg < 260) return "blue";
        return "purple";
    }

    private static bool InSet(string a, string b, params string[] pairs)
    {
        foreach (string p in pairs)
            if (p == a + " " + b) return true;
        return false;
    }

    public static bool Collides(string layout, int[] cols)
    {
        string[] n = new string[cols.Length];
        for (int i = 0; i < cols.Length; i++) n[i] = HueName(cols[i]);
        switch (layout)
        {
            case "triband_v": return FlagAncient.RealTribands.Contains("v " + string.Join(" ", n));
            case "triband_h": return FlagAncient.RealTribands.Contains("h " + string.Join(" ", n));
            case "nordic":
                return InSet(n[0], n[1], "red white", "blue yellow", "blue white", "white blue", "red blue", "white red", "yellow red", "green yellow", "red yellow");
            case "bicolor":
            {
                HashSet<string> s = new() { n[0], n[1] };
                return s.SetEquals(new[] { "white", "red" }) || s.SetEquals(new[] { "red", "yellow" }) || s.SetEquals(new[] { "blue", "yellow" }) || s.SetEquals(new[] { "white", "blue" });
            }
            case "center_cross":
            case "saltire":
                return InSet(n[0], n[1], "red white", "white red", "blue white", "white blue", "blue yellow", "white black", "yellow black");
        }
        return false;
    }

    private static int InkOn(int ground, PyRandom rnd) =>
        Light(ground) ? rnd.Choice(new[] { C("#111111"), C("#111111"), C("#00247D"), C("#CE1126") })
                      : rnd.Choice(new[] { C("#FFFFFF"), C("#FFFFFF"), C("#FCD116"), C("#FFD700") });

    private static List<int> Pool(string civ)
    {
        List<int> pool = new();
        foreach (string k in CivColours[civ]) pool.Add(FlagColours[k]);
        return pool;
    }

    // 执政党的颜色换成本文明色系里最接近的那一个
    public static int ToPalette(int colour, string civ)
    {
        List<int> pool = new();
        foreach (int c in Pool(civ))
            if (!pool.Contains(c)) pool.Add(c);
        Hls(colour, out double h0, out double l0, out double s0);
        int best = pool[0];
        double bestD = double.MaxValue;
        foreach (int c in pool)
        {
            Hls(c, out double h, out double l, out double s);
            double dh = Math.Min(Math.Abs(h - h0), 1 - Math.Abs(h - h0)) * (s0 + s);
            double d = dh * 2 + Math.Abs(l - l0) + Math.Abs(s - s0) * 0.5;
            if (d < bestD)
            {
                bestD = d;
                best = c;
            }
        }
        return best;
    }

    // ───────── 民族层 ─────────
    public static Nation CivNation(string civ, long seed)
    {
        PyRandom rnd = new(seed);
        string layout = rnd.Choice(CivLayouts[civ]);
        List<int> pool = Pool(civ);
        int a = 0, b = 0, c = 0;
        for (int t = 0; t < 60; t++)
        {
            a = rnd.Choice(pool);
            List<int> bs = new();
            foreach (int x in pool)
                if (Math.Abs(Lum(x) - Lum(a)) > 0.25 && x != a) bs.Add(x);
            b = rnd.Choice(bs.Count > 0 ? bs : pool);
            List<int> cs = new();
            foreach (int x in pool)
                if (x != a && x != b) cs.Add(x);
            if (cs.Count == 0) cs.Add(a);
            c = rnd.Choice(cs);
            if (!Collides(layout, layout.StartsWith("triband", StringComparison.Ordinal) ? new[] { a, b, c } : new[] { a, b })) break;
        }
        bool minimal = rnd.Random() < (CivMinimal.TryGetValue(civ, out double m) ? m : 0.25);
        long nseed = rnd.RandRange(1L << 30);
        string name = rnd.Choice(NationNames);
        return new Nation { Civ = civ, Layout = layout, Dark = a, Light = b, Third = c, Seed = nseed, Minimal = minimal, Name = name };
    }

    public static FlagImage Flag(Nation n, string ideology) => n.Minimal ? MinimalFlag(n, ideology) : FullFlag(n, ideology);

    private static FlagImage True(FlagArt f) => FlagFinish.Finish(f.Canvas, false, 24);

    // ───────── 党徽 ─────────
    private static void Emblem(FlagArt f, string kind, double cx, double cy, double s, int ink, int ground)
    {
        if (kind.StartsWith("wreath_", StringComparison.Ordinal)) kind = kind.Substring(7);
        if (kind == "sword_laurel") kind = "sword";
        switch (kind)
        {
            case "plum": f.MonKikyo(cx, cy, s * 0.34, ink, ground); break;
            case "star": f.Star(cx, cy, s * 0.48, ink); break;
            case "star_canton_ring":
                f.Ring(cx, cy, s * 0.5, s * 0.06, ink);
                f.Star(cx, cy, s * 0.34, ink);
                break;
            case "star_circle": f.StarCircle(cx, cy, s * 0.4, ink, 7, s * 0.09); break;
            case "cog_wheat": f.FlatOld("cog_wheat", cx, cy, s, ink); break;
            case "cog": f.Cog(cx, cy, s * 0.4, ink, ground); break;
            case "book": f.Book(cx, cy, s * 0.8, ink, ground); break;
            case "rose": f.FlatOld("rose", cx, cy, s, ink); break;
            case "rose_star":
                f.FlatOld("rose", cx, cy, s * 0.8, ink);
                f.StarArc(cx, cy + s * 0.1, s * 0.5, ink, 5, s * 0.06);
                break;
            case "dove": f.FlatOld("dove", cx, cy, s * 0.85, ink); break;
            case "rising_sun": f.RisingSun(cx, cy + s * 0.2, s * 0.25, ink); break;
            case "torch": f.FlatOld("torch", cx, cy, s, ink); break;
            case "torch_stars":
                f.FlatOld("torch", cx, cy, s * 0.85, ink);
                f.Star(cx - s * 0.35, cy - s * 0.2, s * 0.08, ink);
                f.Star(cx + s * 0.35, cy - s * 0.2, s * 0.08, ink);
                break;
            case "coins": f.FlatOld("coins", cx, cy, s * 0.85, ink); break;
            case "anchor": f.Anchor(cx, cy, s * 0.9, ink); break;
            case "oak": f.FlatOld("oak", cx, cy, s, ink); break;
            case "ring": f.FlatOld("ring", cx, cy, s * 0.9, ink); break;
            case "star_arc": f.StarArc(cx, cy + s * 0.15, s * 0.42, ink, 5, s * 0.09); break;
            case "crown": f.FlatOld("crown_blue", cx, cy, s * 0.75, ink); break;
            case "radiance": f.FlatOld("radiance", cx, cy, s, ink); break;
            case "sword": f.SwordUp(cx, cy, s * 0.95, ink); break;
            case "eagle": f.Charge("eagle", ink, C("#2A2620"), cx, cy, s * 0.95); break;
            case "crossed_swords":
                foreach (int sign in new[] { -1, 1 })
                {
                    f.Line(FlagArt.Pts(cx - sign * s * 0.35, cy + s * 0.38, cx + sign * s * 0.35, cy - s * 0.38), s * 0.07, ink);
                    f.Line(FlagArt.Pts(cx - sign * s * 0.42, cy + s * 0.2, cx - sign * s * 0.18, cy + s * 0.42), s * 0.06, ink);
                }
                break;
        }
    }

    // ───────── 文明的王徽、信仰纹与代表纹样 ─────────
    // 菊：十六瓣圆头瓣、金色(皇家菊纹)；不画成放射芒(放射白芒在青底上就成了青天白日)
    internal static void Chrysanthemum(FlagArt f, double cx, double cy, double r, int ink, int ground)
    {
        int gold = FlagColours["gold"];
        for (int i = 0; i < 16; i++)
        {
            double a = FlagArt.Rad(i * 22.5);
            f.Ellipse(cx + r * 0.68 * Math.Cos(a), cy + r * 0.68 * Math.Sin(a), r * 0.2, r * 0.2, gold);
        }
        f.Ellipse(cx, cy, r * 0.6, r * 0.6, gold);
        f.Ring(cx, cy, r * 0.6, 0.8, ground, false);
        f.Ellipse(cx, cy, r * 0.22, r * 0.22, gold);
    }

    internal static void Torii(FlagArt f, double cx, double cy, double s, int ink)
    {
        f.Rect(cx - s * 0.5, cy - s * 0.42, cx + s * 0.5, cy - s * 0.32, ink, true);
        f.Rect(cx - s * 0.4, cy - s * 0.22, cx + s * 0.4, cy - s * 0.15, ink, true);
        foreach (double dx in new[] { -0.3, 0.3 }) f.Rect(cx + dx * s - s * 0.05, cy - s * 0.35, cx + dx * s + s * 0.05, cy + s * 0.45, ink, true);
    }

    private static void CrownOver(FlagArt f, double cx, double cy, double s, int ink) =>
        f.Poly(FlagArt.Pts(cx - s * 0.3, cy, cx - s * 0.3, cy - s * 0.18, cx - s * 0.15, cy - s * 0.08, cx, cy - s * 0.24,
                           cx + s * 0.15, cy - s * 0.08, cx + s * 0.3, cy - s * 0.18, cx + s * 0.3, cy), ink);

    internal static void NomadSun(FlagArt f, double cx, double cy, double r, int ink)
    {
        for (int i = 0; i < 16; i++)
        {
            double a = FlagArt.Rad(i * 22.5);
            f.Line(FlagArt.Pts(cx + r * 1.25 * Math.Cos(a), cy + r * 1.25 * Math.Sin(a), cx + r * 1.7 * Math.Cos(a), cy + r * 1.7 * Math.Sin(a)), 1.0, ink);
        }
        f.Ellipse(cx, cy, r, r, ink);
    }

    private static void OrnBand(FlagArt f, double x0, double x1, int colour, int ground)
    {
        f.Rect(x0, 0, x1, AH, colour);
        double w = x1 - x0;
        for (int k = 0; k < 6; k++)
        {
            double y = 3.5 + k * 6.6;
            f.Poly(FlagArt.Pts((x0 + x1) / 2, y - 2.6, x1 - w * 0.2, y, (x0 + x1) / 2, y + 2.6, x0 + w * 0.2, y), ground, false);
        }
    }

    private static void Shield(FlagArt f, double cx, double cy, double s, int field, int ink, PyRandom rnd)
    {
        f.Poly(FlagArt.Pts(cx - s * 0.42, cy - s * 0.5, cx + s * 0.42, cy - s * 0.5, cx + s * 0.42, cy + s * 0.1, cx, cy + s * 0.55, cx - s * 0.42, cy + s * 0.1), ink);
        f.Poly(FlagArt.Pts(cx - s * 0.35, cy - s * 0.43, cx + s * 0.35, cy - s * 0.43, cx + s * 0.35, cy + s * 0.08, cx, cy + s * 0.46, cx - s * 0.35, cy + s * 0.08), field, false);
        string pick = rnd.Choice(new[] { "cross", "lion", "fleur", "eagle" });
        if (pick == "cross") f.CrossCouped(cx, cy - s * 0.02, s * 0.5, ink);
        else if (pick == "lion")
        {
            f.Ellipse(cx, cy + s * 0.02, s * 0.18, s * 0.12, ink);
            f.Ellipse(cx - s * 0.14, cy - s * 0.12, s * 0.09, s * 0.09, ink);
            f.Rect(cx - s * 0.16, cy + s * 0.08, cx - s * 0.1, cy + s * 0.22, ink, true);
            f.Rect(cx + s * 0.1, cy + s * 0.08, cx + s * 0.16, cy + s * 0.22, ink, true);
        }
        else if (pick == "fleur") f.Charge("fleur", ink, ink, cx, cy, s * 0.55);
        else f.Charge("eagle2", ink, ink, cx, cy, s * 0.6);
        if (rnd.Random() < 0.5)
            f.Poly(FlagArt.Pts(cx - s * 0.3, cy - s * 0.55, cx - s * 0.3, cy - s * 0.72, cx - s * 0.15, cy - s * 0.62, cx, cy - s * 0.78,
                               cx + s * 0.15, cy - s * 0.62, cx + s * 0.3, cy - s * 0.72, cx + s * 0.3, cy - s * 0.55), ink);
    }

    // 铁血星：深色多角星，角尖各一颗金点，中心一圈金点(角数随国，金点总数不取十八)
    internal static void IronStar(FlagArt f, double cx, double cy, double r, int star, int dot, int points)
    {
        f.Poly(FlagArt.StarPts(cx, cy, r, 0.55, points), star);
        for (int i = 0; i < points; i++)
        {
            double a = FlagArt.Rad(-90 + i * 360.0 / points);
            f.Ellipse(cx + r * 0.78 * Math.Cos(a), cy + r * 0.78 * Math.Sin(a), r * 0.09, r * 0.09, dot);
        }
        f.Ellipse(cx, cy, r * 0.12, r * 0.12, dot);
    }

    internal static void WhiteSun(FlagArt f, double cx, double cy, double r, int color, int ground, int rays)
    {
        for (int i = 0; i < rays; i++)
        {
            double a = FlagArt.Rad(-90 + i * 360.0 / rays), w = FlagArt.Rad(180.0 / rays) * 0.62;
            f.Poly(FlagArt.Pts(cx + r * 0.62 * Math.Cos(a - w), cy + r * 0.62 * Math.Sin(a - w), cx + r * Math.Cos(a), cy + r * Math.Sin(a),
                               cx + r * 0.62 * Math.Cos(a + w), cy + r * 0.62 * Math.Sin(a + w)), color);
        }
        f.Ellipse(cx, cy, r * 0.56, r * 0.56, ground, false);
        f.Ellipse(cx, cy, r * 0.47, r * 0.47, color);
    }

    private static void GrainEar(FlagArt f, double cx, double cy, double s, int side, int color)
    {
        (double x, double y)[] pts = new (double, double)[13];
        for (int k = 0; k < 13; k++)
        {
            double t = k / 12.0;
            pts[k] = (cx + side * (s * 0.12 + s * 0.38 * Math.Sin(t * 1.4)), cy + s * 0.5 - s * 0.95 * t);
        }
        f.Line(new ArraySegment<(double, double)>(pts, 0, 9), 1.0, color);
        for (int k = 0; k < 7; k++)
        {
            (double x, double y) = pts[6 + k];
            double size = 1.5 - k * 0.12;
            f.Ellipse(x + side * 0.9, y + 0.4, size, size * 0.8, color);
            f.Ellipse(x - side * 0.6, y + 0.9, size * 0.9, size * 0.75, color);
        }
        (double mx, double my) = pts[3];
        f.Poly(FlagArt.Pts(mx, my, mx + side * s * 0.32, my - s * 0.08, mx + side * s * 0.42, my - s * 0.02, mx + side * 0.5, my + 0.9), color);
    }

    internal static void Jiahe(FlagArt f, double cx, double cy, double s, int color)
    {
        GrainEar(f, cx, cy, s, -1, color);
        GrainEar(f, cx, cy, s, 1, color);
        f.Line(FlagArt.Pts(cx - s * 0.18, cy + s * 0.5, cx + s * 0.18, cy + s * 0.38), 1.0, color);
    }

    private static void RoyalSymbol(FlagArt f, Nation n, double cx, double cy, double s, int ink, int ground)
    {
        PyRandom rnd = new(n.Seed + 41);
        switch (n.Civ)
        {
            case "华夏":
                f.Charge("dragon", ink, C("#2A0C0A"), cx + s * 0.06, cy, s * 0.95);
                f.Ellipse(cx - s * 0.38, cy - s * 0.3, s * 0.08, s * 0.08, HueName(ground) != "red" ? FlagColours["red"] : FlagColours["gold"]);
                break;
            case "日本": Chrysanthemum(f, cx, cy, s * 0.5, ink, ground); break;
            case "游牧":
                NomadSun(f, cx, cy + s * 0.05, s * 0.2, ink);
                CrownOver(f, cx, cy - s * 0.28, s * 0.6, ink);
                break;
            case "罗马":
            case "埃及":
                f.Charge("eagle", ink, ink, cx, cy + s * 0.06, s * 0.75);
                CrownOver(f, cx, cy - s * 0.32, s * 0.5, ink);
                break;
            case "西方":
                Shield(f, cx, cy + s * 0.06, s * 0.8, HueName(ground) != HueName(ink) ? ground : C("#FFFFFF"), ink, rnd);
                CrownOver(f, cx, cy - s * 0.4, s * 0.55, ink);
                break;
            default:
                f.Crescent(cx - s * 0.06, cy + s * 0.04, s * 0.34, ink, ground);
                f.Khatam(cx + s * 0.16, cy + s * 0.04, s * 0.1, ink);
                CrownOver(f, cx, cy - s * 0.34, s * 0.5, ink);
                break;
        }
    }

    private static void FaithSymbol(FlagArt f, Nation n, double cx, double cy, double s, int ink, int ground)
    {
        switch (n.Civ)
        {
            case "西方":
            case "罗马": f.CrossCouped(cx, cy, s * 0.55, ink); break;
            case "伊斯兰":
            case "埃及":
                f.Crescent(cx - s * 0.05, cy - s * 0.08, s * 0.3, ink, ground);
                f.Star(cx + s * 0.16, cy - s * 0.08, s * 0.09, ink);
                f.ScriptBand(cy + s * 0.32, ink, ground);
                break;
            case "华夏": f.Taiji(cx, cy, s * 0.3, HueName(ground) != "white" ? C("#FFFFFF") : FlagColours["qing"], C("#111111")); break;
            case "日本": Torii(f, cx, cy, s * 0.8, ink); break;
            default: NomadSun(f, cx, cy, s * 0.2, ink); break;
        }
    }

    private static void CivEmblem(FlagArt f, Nation n, double cx, double cy, double s, int ink, int ground)
    {
        PyRandom rnd = new(n.Seed + 31);
        switch (n.Civ)
        {
            case "华夏":
            {
                string kind = rnd.Choice(new[] { "star", "stars", "white_sun", "white_sun", "star_arc", "jiahe", "iron_star", "iron_star", "sanchen", "sanchen" });
                // 不复刻青天白日：青底上的白日不画白的；白底红芒日是旭日旗的样子
                if (kind == "white_sun" && HueName(ground) == "blue" && HueName(ink) == "white") ink = FlagColours["gold"];
                if (kind == "white_sun" && HueName(ground) == "white" && HueName(ink) == "red") ink = FlagColours["qing"];
                switch (kind)
                {
                    case "star": f.Star(cx, cy, s * 0.48, ink); break;
                    case "stars":
                        f.Star(cx, cy - s * 0.1, s * 0.34, ink);
                        foreach (double dx in new[] { -0.36, 0, 0.36 }) f.Star(cx + dx * s, cy + s * 0.36, s * 0.1, ink);
                        break;
                    case "white_sun": WhiteSun(f, cx, cy, s * 0.42, ink, ground, rnd.Choice(new[] { 8, 9, 10, 14, 16 })); break;
                    case "jiahe": Jiahe(f, cx, cy + s * 0.04, s * 1.0, ink); break;
                    case "sanchen":
                    {
                        int sun = HueName(ground) != "red" ? FlagColours["red"] : FlagColours["gold"];
                        int moon = HueName(ground) != "white" ? C("#FFFFFF") : FlagColours["qing"];
                        f.Sanchen(cx, cy, s * 1.3, sun, moon, ink, ground);
                        break;
                    }
                    case "iron_star":
                    {
                        int pts = rnd.Choice(new[] { 7, 8, 10, 11, 12 });
                        int body = Lum(ground) > 0.2 && HueName(ground) != "black" ? C("#111111") : FlagColours["red"];
                        IronStar(f, cx, cy, s * 0.5, body, FlagColours["gold"], pts);
                        break;
                    }
                    default: f.StarArc(cx, cy + s * 0.2, s * 0.42, ink, 5, s * 0.1); break;
                }
                break;
            }
            case "日本":
            {
                string kind = rnd.Choice(new[] { "disc", "mon", "mon", "ring" });
                if (kind == "disc") f.Ellipse(cx, cy, s * 0.36, s * 0.36, ink, false);
                else if (kind == "ring") f.Ring(cx, cy, s * 0.36, s * 0.08, ink, false);
                else FlagAncient.MonGen(f, cx, cy, s * 0.4, ink, ground, rnd);
                break;
            }
            case "游牧":
            {
                string kind = rnd.Choice(new[] { "sun", "tamga", "sun_tamga" });
                if (kind == "sun") NomadSun(f, cx, cy, s * 0.22, ink);
                else if (kind == "tamga") f.Tamga(cx, cy, s * 0.4, ink, rnd.Choice(FlagArt.TamgaNames));
                else
                {
                    NomadSun(f, cx, cy - s * 0.2, s * 0.13, ink);
                    f.Tamga(cx, cy + s * 0.22, s * 0.22, ink, rnd.Choice(FlagArt.TamgaNames));
                }
                break;
            }
            case "罗马":
            {
                string kind = rnd.Choice(new[] { "eagle", "eagle", "laurel_star" });
                if (kind == "eagle") f.Charge("eagle", ink, ink, cx, cy, s * 0.85);
                else
                {
                    f.Wreath(cx, cy, s * 0.42, ink);
                    f.Star(cx, cy - s * 0.04, s * 0.2, ink);
                }
                break;
            }
            case "埃及":
            {
                string kind = rnd.Choice(new[] { "eagle", "stars2", "stars3", "winged" });
                if (kind == "eagle") f.Charge("eagle", ink, ink, cx, cy, s * 0.8);
                else if (kind == "winged") FlagAncient.WingedSun(f, cx, cy, s * 1.1, ink);
                else
                {
                    int k = kind == "stars2" ? 2 : 3;
                    for (int i = 0; i < k; i++) f.Star(cx + (i - (k - 1) / 2.0) * s * 0.42, cy, s * 0.16, ink);
                }
                break;
            }
            case "西方":
                Shield(f, cx, cy, s * 0.95, ground != ink ? ground : C("#FFFFFF"), ink, rnd);
                break;
            default:
            {
                string kind = rnd.Choice(new[] { "crescent_star", "crescent_star", "star8", "sword", "crescent" });
                if (kind.StartsWith("crescent", StringComparison.Ordinal))
                {
                    f.Crescent(cx - s * 0.08, cy, s * 0.36, ink, ground);
                    if (kind == "crescent_star") f.Star(cx + s * 0.2, cy, s * 0.12, ink);
                }
                else if (kind == "star8") f.Khatam(cx, cy, s * 0.28, ink);
                else f.Zulfiqar(cx, cy, s * 0.95, ink);
                break;
            }
        }
    }

    // ───────── 理念整面旗：共产、军国、社会主义 ─────────
    // 共产：民族色是红的就党色铺满、旗杆上角金星、底边一道浅色；民族色不是红的就留民族色旗面，旗杆上角一个红角块配金星
    private static FlagImage CommunistFlag(Nation n, int party)
    {
        PyRandom rnd = new(n.Seed + 51);
        string kind = rnd.Choice(new[] { "star", "star_arc", "star_cog", "stars" });
        FlagArt f;
        int ground;
        double cx, cy;
        if (HueName(n.Dark) == "red")
        {
            f = new FlagArt(party);
            if (rnd.Random() < 0.6) f.Rect(0, AH * 0.82, AW, AH, n.Light);
            (ground, cx, cy) = (party, AW * 0.17, AH * 0.26);
        }
        else
        {
            f = new FlagArt(n.Dark);
            f.Rect(0, 0, AW * 0.4, AH * 0.5, FlagColours["red"]);
            (ground, cx, cy) = (FlagColours["red"], AW * 0.2, AH * 0.25);
        }
        int gold = HueName(ground) != "yellow" ? FlagColours["gold"] : FlagColours["red"];
        f.Focus(cx, cy, 16);
        if (kind == "star") f.Star(cx, cy, 5.5, gold);
        else if (kind == "star_arc")
        {
            f.Star(cx, cy - 0.5, 4.2, gold);
            f.StarArc(cx, cy + 4.5, 5.5, gold, 3, 1.3);
        }
        else if (kind == "star_cog")
        {
            f.Cog(cx, cy, 4.6, gold, ground);
            f.Star(cx, cy, 2.0, gold);
        }
        else
            for (int i = 0; i < 3; i++) f.Star(cx - 4 + i * 4, cy, 1.8, gold);
        return True(f);
    }

    private static FlagImage MilitaristFlag(Nation n, int party)
    {
        PyRandom rnd = new(n.Seed + 61);
        int field = Lum(n.Dark) < 0.35 ? n.Dark : FlagColours["black"];
        int band = HueName(party) != HueName(field) ? party : n.Light;
        FlagArt f = new(field);
        f.RawLine(0, AH * R, AW * R, 0, 13 * R, FlagColours["gold"]);
        f.RawLine(0, AH * R, AW * R, 0, 10 * R, band);
        int gold = FlagColours["gold"];
        f.Focus(AW * 0.16, AH * 0.3, 18);
        if (rnd.Random() < 0.5) f.SwordUp(AW * 0.16, AH * 0.3, 14, gold);
        else f.Star(AW * 0.16, AH * 0.28, 5, gold);
        return True(f);
    }

    internal static void WheatWreath(FlagArt f, double cx, double cy, double r, int ink)
    {
        foreach (int side in new[] { -1, 1 })
        {
            List<(double, double)> stem = new();
            for (int a = 10; a < 161; a += 15) stem.Add((cx + side * r * Math.Sin(FlagArt.Rad(a)), cy + r * Math.Cos(FlagArt.Rad(a))));
            f.Line(stem, 1.0, ink);
            for (int a = 35; a < 156; a += 20)
            {
                double x = cx + side * r * Math.Sin(FlagArt.Rad(a)), y = cy + r * Math.Cos(FlagArt.Rad(a));
                f.Ellipse(x + side * 0.7, y, 1.15, 0.85, ink);
                f.Ellipse(x - side * 0.7, y + 0.6, 1.0, 0.8, ink);
            }
        }
        f.Rect(cx - 2.2, cy + r - 0.6, cx + 2.2, cy + r + 1.2, ink, true);
    }

    private static void Hoe(FlagArt f, double x0, double y0, double x1, double y1, int ink)
    {
        f.Line(FlagArt.Pts(x0, y0, x1, y1), 1.0, ink);
        f.Poly(FlagArt.Pts(x1 - 1.5, y1 - 2.5, x1 + 2.5, y1 - 0.5, x1 + 1.2, y1 + 1.4, x1 - 2.2, y1), ink);
    }

    private static readonly HashSet<string> PanArab = new() { "red", "white", "black", "green" };
    private static readonly string[] SocialistVariants = { "tricolour_star", "emblem", "republic", "tools", "half_cog" };

    private static FlagImage SocialistFlag(Nation n, int party)
    {
        string civ = n.Civ;
        PyRandom rnd = new(n.Seed + 71);
        int red = ToPalette(FlagColours["red"], civ);
        int gold = FlagColours["gold"];
        int dark = n.Dark, lite = n.Light, third = n.Third;
        string variant = n.SocialistVariant ?? rnd.Choice(SocialistVariants);
        FlagArt f = new(dark);
        switch (variant)
        {
            case "tricolour_star":
            {
                int mid = HueName(lite) != "red" ? lite : third;
                f.Triband(dark, mid, third != dark ? third : lite);
                f.Star(AW / 2.0, AH / 2.0, 11, HueName(mid) != "red" ? red : gold);
                if (HueName(mid) != "red")
                {
                    f.Star(AW / 2.0, AH / 2.0, 11, red);
                    List<(double, double)> ring = new();
                    foreach ((double x, double y) in FlagArt.StarPts(AW / 2.0, AH / 2.0, 11, 0.42)) ring.Add((x * R, y * R));
                    ring.Add(ring[0]);
                    f.Canvas.Line(ring, (int)(0.8 * R), gold, FlagLayer.Image, true);
                }
                break;
            }
            case "emblem":
            {
                f.Triband(dark, lite, third != dark ? third : dark);
                int ground = lite;
                f.Ellipse(AW / 2.0, AH / 2.0, 10.5, 10.5, HueName(ground) != "red" ? red : dark, false);
                WheatWreath(f, AW / 2.0, AH / 2.0 - 0.5, 9.5, gold);
                if (rnd.Random() < 0.5) f.Cog(AW / 2.0, AH / 2.0 - 0.5, 4.4, gold, HueName(ground) != "red" ? red : dark);
                else f.Star(AW / 2.0, AH / 2.0 - 0.5, 4.6, gold);
                break;
            }
            case "republic":
            {
                f = new FlagArt(red);
                f.Focus(AW * 0.3, AH * 0.3, 20);
                int stripe = HueName(dark) != "red" ? dark : lite;
                if (rnd.Random() < 0.5)
                {
                    f.Rect(0, 0, AW * 0.18, AH, stripe);
                    f.Star(AW * 0.3, AH * 0.22, 3.6, gold);
                }
                else
                {
                    f.Rect(0, AH * 0.72, AW, AH, stripe);
                    f.Star(AW * 0.14, AH * 0.22, 3.6, gold);
                }
                break;
            }
            case "tools":
            {
                int low = HueName(lite) != HueName(dark) ? lite : third;
                // 红白黑绿配红三角太像莫桑比克、巴勒斯坦：下半换金色
                if (PanArab.Contains(HueName(dark)) && PanArab.Contains(HueName(low))) low = gold;
                f.PerFess(dark, low);
                f.Poly(FlagArt.Pts(0, 0, AW * 0.42, AH / 2.0, 0, AH), red, false);
                double cx = AW * 0.15, cy = AH / 2.0;
                f.Focus(cx, cy, 18);
                f.Star(cx, cy, 7.5, gold);
                if (rnd.Random() < 0.5) f.Cog(cx, cy + 0.5, 2.6, C("#111111"), gold);
                else
                {
                    f.Rect(cx - 2.6, cy - 1.2, cx + 2.6, cy + 1.8, C("#FFFFFF"), true);
                    Hoe(f, cx - 3.5, cy + 3.5, cx + 3.2, cy - 3.2, C("#111111"));
                }
                break;
            }
            default:
            {
                int low = HueName(dark) != "red" ? dark : C("#111111");
                if (HueName(low) == "black") low = HueName(lite) is not ("red" or "black") ? lite : FlagColours["navy"];   // 红上黑下是安哥拉
                f.PerFess(red, low);
                double cx = AW / 2.0, cy = AH / 2.0;
                for (int i = 0; i < 8; i++)
                {
                    double a = FlagArt.Rad(200 + i * 20);
                    f.Poly(FlagArt.Pts(cx + 8.2 * Math.Cos(a - 0.12), cy + 8.2 * Math.Sin(a - 0.12), cx + 10 * Math.Cos(a - 0.08), cy + 10 * Math.Sin(a - 0.08),
                                       cx + 10 * Math.Cos(a + 0.08), cy + 10 * Math.Sin(a + 0.08), cx + 8.2 * Math.Cos(a + 0.12), cy + 8.2 * Math.Sin(a + 0.12)), gold);
                }
                List<(double, double)> arc = new();
                for (int a = 195; a < 346; a += 10) arc.Add((cx + 8.4 * Math.Cos(FlagArt.Rad(a)), cy + 8.4 * Math.Sin(FlagArt.Rad(a))));
                f.Line(arc, 1.6, gold);
                f.Star(cx, cy - 1.5, 4.6, gold);
                foreach (int dx in new[] { -1, 1 }) f.Line(FlagArt.Pts(cx + dx * 2, cy + 6, cx + dx * 8, cy + 1), 1.0, gold);
                break;
            }
        }
        f.Focus(AW / 2.0, AH / 2.0, 26);
        return True(f);
    }

    // ───────── 华夏各理念 ─────────
    private static readonly string[] RealWuse = { "red", "yellow", "blue", "white", "black" };

    private static FlagArt HuaxiaBands(PyRandom rnd)
    {
        List<int> cols = new() { FlagColours["red"], FlagColours["yellow"], FlagColours["qing"], FlagColours["white"], FlagColours["black"] };
        for (int t = 0; t < 10; t++)
        {
            rnd.Shuffle(cols);
            bool same = true;
            for (int i = 0; i < 5; i++)
                if (HueName(cols[i]) != RealWuse[i]) same = false;
            if (!same) break;
        }
        FlagArt f = new(cols[0]);
        for (int i = 0; i < 5; i++) f.Rect(0, AH * i / 5.0, AW, AH * (i + 1) / 5.0, cols[i]);
        return f;
    }

    internal static void DharmaWheel(FlagArt f, double cx, double cy, double r, int ink)
    {
        f.Ring(cx, cy, r, 1.4, ink);
        for (int i = 0; i < 8; i++)
        {
            double a = FlagArt.Rad(i * 45);
            f.Line(FlagArt.Pts(cx, cy, cx + r * Math.Cos(a), cy + r * Math.Sin(a)), 1.0, ink);
            f.Ellipse(cx + r * 1.12 * Math.Cos(a), cy + r * 1.12 * Math.Sin(a), r * 0.12, r * 0.12, ink);
        }
        f.Ellipse(cx, cy, r * 0.25, r * 0.25, ink);
    }

    private static FlagImage HuaxiaIdeologyFlag(Nation n, string ideology, string style, int party)
    {
        PyRandom rnd = new(n.Seed + PyRandom.OrdSum(ideology) + 3);
        int gold = FlagColours["gold"];
        switch (style)
        {
            case "liberal":
            {
                double pick = rnd.Random();
                if (pick < 0.4)
                {
                    FlagArt f = HuaxiaBands(rnd);
                    if (rnd.Random() < 0.4)
                    {
                        int disc = rnd.Random() < 0.5 ? FlagColours["qing"] : FlagColours["red"];
                        f.Ellipse(AW / 2.0, AH / 2.0, 10, 10, disc, false);
                        f.Ring(AW / 2.0, AH / 2.0, 10, 1.0, FlagColours["gold"], false);
                        Jiahe(f, AW / 2.0, AH / 2.0 + 0.5, 17, FlagColours["gold"]);
                    }
                    return True(f);
                }
                if (pick < 0.7)
                {
                    FlagArt f = new(n.Dark);
                    f.Focus(AW / 2.0, AH / 2.0 + 1, 30);
                    int ink = InkOn(n.Dark, rnd);
                    Jiahe(f, AW / 2.0, AH / 2.0 + 1, 30, ink);
                    return True(f);
                }
                return null;
            }
            case "authoritarian":
            {
                FlagArt f = new(n.Dark);
                f.Focus(AW / 2.0, AH * 0.42, 24);
                if (HueName(n.Light) != HueName(n.Dark)) f.Rect(0, AH * 0.75, AW, AH, n.Light);
                int disc = HueName(party) != HueName(n.Dark) ? party : FlagColours["white"];
                f.Ellipse(AW / 2.0, AH * 0.42, 11, 11, disc, false);
                if (rnd.Random() < 0.5)
                    IronStar(f, AW / 2.0, AH * 0.42, 8.5, HueName(disc) != "black" ? C("#111111") : FlagColours["red"], gold, rnd.Choice(new[] { 7, 8, 10, 11 }));
                else
                    WhiteSun(f, AW / 2.0, AH * 0.42, 8, HueName(disc) != "yellow" ? gold : FlagColours["red"], disc, rnd.Choice(new[] { 8, 9, 10, 14 }));
                return True(f);
            }
            case "militarist":
            {
                int field = rnd.Random() < 0.5 ? FlagColours["red"] : C("#111111");
                FlagArt f = new(field);
                bool black = field == C("#111111");
                f.Focus(black ? AW * 0.2 : AW * 0.3, black ? AH * 0.28 : AH * 0.5, black ? 20 : 28);
                if (black) f.RawLine(0, AH * R, AW * R, 0, 9 * R, FlagColours["red"]);
                IronStar(f, black ? AW * 0.2 : AW * 0.3, black ? AH * 0.28 : AH * 0.5, black ? 7 : 11, black ? FlagColours["red"] : C("#111111"), gold,
                         rnd.Choice(new[] { 7, 8, 10, 11, 12 }));
                return True(f);
            }
            case "religious":
            {
                FlagArt f = new(n.Dark);
                int ink = InkOn(n.Dark, rnd);
                string pick = rnd.Choice(new[] { "taiji", "bagua", "wheel" });
                if (pick == "taiji") f.Taiji(AW / 2.0, AH / 2.0, 8, HueName(n.Dark) != "white" ? C("#FFFFFF") : FlagColours["qing"], C("#111111"));
                else if (pick == "bagua")
                {
                    f.Bagua(AW / 2.0, AH / 2.0, 13, ink);
                    f.Taiji(AW / 2.0, AH / 2.0, 5.5, C("#FFFFFF"), C("#111111"));
                }
                else DharmaWheel(f, AW / 2.0, AH / 2.0, 10, ink);
                return True(f);
            }
        }
        return null;
    }

    // ───────── 一面近代旗：民族层 + 执政党层 ─────────
    private static FlagImage FullFlag(Nation n, string ideology)
    {
        (int party, string[] pool) = Ideology[ideology];
        party = ToPalette(party, n.Civ);
        string style = Style.TryGetValue(ideology, out string st) ? st : "liberal";
        if (n.Civ == "华夏" && style is "liberal" or "authoritarian" or "militarist" or "religious")
        {
            FlagImage special = HuaxiaIdeologyFlag(n, ideology, style, party);
            if (special != null) return special;
        }
        if (style == "communist") return CommunistFlag(n, party);
        if (style == "militarist") return MilitaristFlag(n, party);
        if (style == "socialist") return SocialistFlag(n, party);
        PyRandom rnd = new(n.Seed * 31 + PyRandom.OrdSum(ideology));
        string kind = rnd.Choice(pool);
        if (CivPartySwap.TryGetValue(n.Civ, out Dictionary<string, string> swap) && swap.TryGetValue(kind, out string swapped)) kind = swapped;
        if (n.Civ == "日本" && kind is "radiance" or "wreath_radiance" or "rising_sun") kind = "star";
        FlagArt f = new(0);
        int dark = n.Dark, lite = n.Light, third = n.Third;
        string layout = n.Layout;
        HashSet<string> panArab = new() { "red", "white", "black", "green" };
        if (layout is "hoist_triangle" or "chevron" && panArab.Contains(HueName(dark)) && panArab.Contains(HueName(lite)) && panArab.Contains(HueName(third))
            && HueName(party) is "red" or "green" or "black")
            party = HueName(dark) != "yellow" ? C("#FFD700") : C("#FFFFFF");
        if (layout == "disc" && HueName(dark) == "green" && HueName(party) == "red") party = C("#FFFFFF");
        // 单色旗面上的圆撞现实极简旗(白底红圆是日本、蓝底黄圆是帕劳……)：圆换本文明里对比够、又不撞的颜色
        if (layout == "disc" && RealMinimal.Contains(HueName(dark) + " disc " + HueName(party) + " center"))
        {
            List<int> cands = new() { third, lite };
            if (CivColours.TryGetValue(n.Civ, out string[] ks))
                foreach (string k in ks) cands.Add(FlagColours[k]);
            cands.Add(C("#111111"));
            cands.Add(C("#FFD700"));
            foreach (int c in cands)
                if (Math.Abs(Lum(c) - Lum(dark)) > 0.3 && !RealMinimal.Contains(HueName(dark) + " disc " + HueName(c) + " center"))
                {
                    party = c;
                    break;
                }
        }
        double cx, cy, s;
        int? ground;
        switch (layout)
        {
            case "triband_h":
                if (Collides("triband_h", new[] { dark, party, third })) third = !Collides("triband_h", new[] { dark, party, lite }) ? lite : dark;
                f.Triband(dark, party, third);
                (cx, cy, s, ground) = (AW / 2.0, AH / 2.0, 12, party);
                break;
            case "triband_v":
            {
                int right = !Collides("triband_v", new[] { party, lite, dark }) ? dark : third;
                f.Triband(party, lite, right, true);
                (cx, cy, s, ground) = (AW / 6.0, AH / 2.0, 14, party);
                break;
            }
            case "canton":
            {
                bool Bad(int x, int y)
                {
                    HashSet<string> hs = new() { HueName(x), HueName(y) };
                    return hs.SetEquals(new[] { "green", "yellow" }) || hs.SetEquals(new[] { "white", "blue" }) || hs.SetEquals(new[] { "red", "white" });
                }
                if (Bad(dark, lite))
                {
                    List<int> alt = new();
                    List<int> cands = new() { third };
                    if (CivColours.TryGetValue(n.Civ, out string[] keys))
                        foreach (string k in keys) cands.Add(FlagColours[k]);
                    foreach (int c in cands)
                        if (!Bad(dark, c) && Math.Abs(Lum(c) - Lum(dark)) > 0.2) alt.Add(c);
                    if (alt.Count > 0) lite = alt[0];
                }
                if (n.Civ == "华夏" && HueName(dark) == "red" && HueName(party) == "blue") party = FlagColours["black"];   // 赤底青角块是中华民国国旗的格局
                f.Barry(dark, lite, 5);
                f.Rect(0, AH * 0.8, AW, AH, third);
                f.Rect(0, 0, AW * 0.45, AH * 0.6, party);
                (cx, cy, s, ground) = (AW * 0.225, AH * 0.3, 15, party);
                break;
            }
            case "hoist_triangle":
                f.Rect(0, 0, AW, AH / 2.0, dark);
                f.Rect(0, AH / 2.0, AW, AH, lite);
                f.Poly(FlagArt.Pts(0, 0, AW * 0.45, AH / 2.0, 0, AH), party, false);
                (cx, cy, s, ground) = (AW * 0.14, AH / 2.0, 13, party);
                break;
            case "hoist_band":
                f.Rect(0, 0, AW, AH / 2.0, dark);
                f.Rect(0, AH / 2.0, AW, AH, third);
                f.Rect(AW * 0.62, 0, AW, AH, lite);
                f.Rect(0, 0, AW * 0.32, AH, party);
                (cx, cy, s, ground) = (AW * 0.16, AH / 2.0, 15, party);
                break;
            case "frame":
                f.Bordure(dark, party, 4);
                f.Rect(4, AH / 2.0 - 3, AW - 4, AH / 2.0 + 3, lite);
                (cx, cy, s, ground) = (AW / 2.0, AH / 2.0, 20, null);
                break;
            case "bicolor":
                f.PerFess(dark, lite);
                (cx, cy, s, ground) = (AW / 2.0, AH / 2.0, 20, null);
                break;
            case "field":
                f.Rect(0, 0, AW, AH, dark);
                (cx, cy, s, ground) = (AW / 2.0, AH / 2.0, 22, dark);
                break;
            case "field_hoist":
                f.Rect(0, 0, AW, AH, dark);
                if (n.Civ == "游牧")
                {
                    OrnBand(f, 2, 8, ToPalette(C("#FCD116"), "游牧"), dark);
                    (cx, cy, s, ground) = (AW * 0.5, AH / 2.0, 20, dark);
                }
                else (cx, cy, s, ground) = (AW * 0.33, AH / 2.0, 20, dark);
                break;
            case "disc":
                f.Rect(0, 0, AW, AH, dark);
                f.Ellipse(AW * 0.46, AH / 2.0, 11, 11, party, false);
                (cx, cy, s, ground) = (AW * 0.46, AH / 2.0, 14, party);
                break;
            case "diagonal":
                f.Rect(0, 0, AW, AH, dark);
                f.Poly(FlagArt.Pts(AW, 0, AW, AH, 0, AH), third, false);
                f.RawLine(0, AH * R, AW * R, 0, 11 * R, lite);
                f.RawLine(0, AH * R, AW * R, 0, 7 * R, party);
                (cx, cy, s, ground) = (AW * 0.17, AH * 0.25, 12, dark);
                break;
            case "saltire":
                f.Saltire(dark, lite, 7);
                (cx, cy, s, ground) = (AW / 2.0, AH / 2.0, 12, null);
                break;
            case "center_cross":
                f.Cross(dark, lite, false, 7);
                (cx, cy, s, ground) = (AW / 2.0, AH / 2.0, 13, null);
                break;
            case "quartered":
                f.Quarterly(dark, third);
                (cx, cy, s, ground) = (AW * 0.25, AH * 0.25, 12, dark);
                break;
            case "chevron":
                f.Rect(0, 0, AW, AH / 2.0, dark);
                f.Rect(0, AH / 2.0, AW, AH, third);
                f.Poly(FlagArt.Pts(0, 0, AW * 0.36, AH / 2.0, 0, AH), party, false);
                (cx, cy, s, ground) = (AW * 0.12, AH / 2.0, 11, party);
                break;
            case "border":
                f.Bordure(party, dark, 3.5);
                (cx, cy, s, ground) = (AW / 2.0, AH / 2.0, 20, party);
                break;
            case "stars":
                f.Rect(0, 0, AW, AH, dark);
                f.Rect(0, AH * 0.75, AW, AH, party);
                f.StarCircle(AW / 2.0, AH * 0.4, 9, InkOn(dark, new PyRandom(n.Seed + 9)), new PyRandom(n.Seed).Choice(new[] { 5, 6, 7, 9, 12 }), 1.8);
                (cx, cy, s, ground) = (AW / 2.0, AH * 0.4, 8, dark);
                break;
            default:   // nordic
                f.Cross(dark, lite, true, 6);
                f.Rect(AH / 2.0 - 1.5, 0, AH / 2.0 + 1.5, AH, party);
                f.Rect(0, AH / 2.0 - 1.5, AW, AH / 2.0 + 1.5, party);
                (cx, cy, s, ground) = (AW * 0.72, AH * 0.25, 13, dark);
                break;
        }
        f.Focus(cx, cy, Math.Max(s * 1.5, 18));
        if (FlagArt.NoCharge) return True(f);
        if (ground == null)
        {
            f.Ellipse(cx, cy, s * 0.62, s * 0.62, party, false);
            f.Ring(cx, cy, s * 0.62, 0.8, InkOn(party, new PyRandom(n.Seed + 5)));
            ground = party;
        }
        int g = ground.Value;
        int ink = InkOn(g, new PyRandom(n.Seed + 3));
        if (layout is "field" or "field_hoist" or "disc" && kind is "star" or "star_circle" or "ring")
        {
            string shape = kind == "star" ? "star" : "ring";
            string place = layout == "field_hoist" ? "hoist" : "center";
            if (RealMinimal.Contains(HueName(g) + " " + shape + " " + HueName(ink) + " " + place))
                foreach (string hex in new[] { "#FFFFFF", "#FCD116", "#111111", "#CE1126", "#0038A8", "#007A3D" })
                {
                    int c = C(hex);
                    if (Math.Abs(Lum(c) - Lum(g)) > 0.3 && !RealMinimal.Contains(HueName(g) + " " + shape + " " + HueName(c) + " " + place))
                    {
                        ink = c;
                        break;
                    }
                }
        }
        if (style == "liberal" && new PyRandom(n.Seed + PyRandom.OrdSum(ideology)).Random() < 0.5) return True(f);   // 自由派、中间派：约一半不加徽
        if (style == "monarchist") RoyalSymbol(f, n, cx, cy, Math.Max(s, 14), ink, g);
        else if (style == "religious") FaithSymbol(f, n, cx, cy, Math.Max(s, 14), ink, g);
        else if (style == "socialist")
        {
            f.Wreath(cx, cy, s * 0.46, ink);
            Emblem(f, new PyRandom(n.Seed).Choice(new[] { "cog", "star", "book" }), cx, cy, s * 0.6, ink, g);
        }
        else if (style == "authoritarian")
        {
            f.Ellipse(cx, cy, s * 0.5, s * 0.5, HueName(party) != HueName(g) ? party : ink, false);
            Emblem(f, kind, cx, cy, s * 0.75, HueName(party) != HueName(ink) ? ink : g, party);
        }
        else if (new PyRandom(n.Seed + 21).Random() < CivEmblemShare) CivEmblem(f, n, cx, cy, s, ink, g);
        else Emblem(f, kind, cx, cy, s, ink, g);
        return True(f);
    }

    // ───────── 极简旗 ─────────
    private static FlagImage MinimalFlag(Nation n, string ideology)
    {
        int party = ToPalette(Ideology[ideology].party, n.Civ);
        PyRandom rnd = new(n.Seed * 17 + PyRandom.OrdSum(ideology));
        string shape = rnd.Choice(CivMinimalShapes[n.Civ]);
        List<int> pool = Pool(n.Civ);
        int field = n.Dark;
        List<int> inkPool = new();
        List<int> cands = new() { party };
        cands.AddRange(pool);
        foreach (int c in cands)
            if (Math.Abs(Lum(c) - Lum(field)) > 0.3 && c != field) inkPool.Add(c);
        if (inkPool.Count == 0) inkPool.Add(C("#FFFFFF"));
        int ink = rnd.Random() < 0.5 ? inkPool[0] : rnd.Choice(inkPool);
        string pos = rnd.Choice(new[] { "center", "center", "hoist", "canton" });
        bool split = rnd.Random() < 0.3;
        if (RealMinimal.Contains(HueName(field) + " " + shape + " " + HueName(ink) + " " + pos))
            foreach (string p in new[] { "hoist", "canton", "center" })
            {
                int found = -1;
                foreach (int c in inkPool)
                    if (!RealMinimal.Contains(HueName(field) + " " + shape + " " + HueName(c) + " " + p))
                    {
                        found = c;
                        break;
                    }
                if (found >= 0)
                {
                    pos = p;
                    ink = found;
                    break;
                }
            }
        FlagArt f = new(field);
        if (split)
        {
            List<int> others = new();
            foreach (int c in pool)
                if (c != field && c != ink) others.Add(c);
            if (others.Count == 0) others.Add(field);
            f.Rect(0, AH * 0.62, AW, AH, rnd.Choice(others));
        }
        (double cx, double cy, double sz) = pos switch
        {
            "hoist" => (AW * 0.36, AH / 2.0, 0.9),
            "canton" => (AW * 0.2, AH * 0.27, 0.55),
            _ => (AW / 2.0, AH / 2.0, 1.0),
        };
        if (split && pos == "center") cy = AH * 0.4;
        f.Focus(cx, cy, 22 * sz);
        if (!FlagArt.NoCharge)
        switch (shape)
        {
            case "sun": NomadSun(f, cx, cy, 5.5 * sz, ink); break;
            case "white_sun":
                if (HueName(field) == "blue" && HueName(ink) == "white") ink = FlagColours["gold"];
                if (HueName(field) == "white" && HueName(ink) == "red") ink = FlagColours["qing"];
                WhiteSun(f, cx, cy, 9 * sz, ink, field, rnd.Choice(new[] { 8, 9, 10, 14, 16 }));
                break;
            case "iron_star":
                IronStar(f, cx, cy, 11 * sz, HueName(field) != "black" ? C("#111111") : FlagColours["red"], FlagColours["gold"], rnd.Choice(new[] { 7, 8, 10, 11, 12 }));
                break;
            case "tamga": f.Tamga(cx, cy, 9 * sz, ink, rnd.Choice(FlagArt.TamgaNames)); break;
            case "mon": FlagAncient.MonGen(f, cx, cy, 9 * sz, ink, field, rnd); break;
            case "crescent":
                f.Crescent(cx - 1.5 * sz, cy, 9 * sz, ink, field);
                f.Star(cx + 5 * sz, cy, 3 * sz, ink);
                break;
            case "star8": f.Khatam(cx, cy, 7 * sz, ink); break;
            case "cross": f.CrossCouped(cx, cy, 18 * sz, ink); break;
            case "eagle": f.Charge("eagle", ink, ink, cx, cy, 20 * sz); break;
            case "stars":
            {
                int k = rnd.Choice(new[] { 2, 3 });
                for (int i = 0; i < k; i++) f.Star(cx + (i - (k - 1) / 2.0) * 9 * sz, cy, 3.6 * sz, ink);
                break;
            }
            case "star": f.Star(cx, cy, 10 * sz, ink); break;
            case "star_row":
            {
                int k = rnd.Choice(new[] { 3, 5 });
                for (int i = 0; i < k; i++) f.Star(cx + (i - (k - 1) / 2.0) * 7 * sz, cy, 3.2 * sz, ink);
                break;
            }
            case "disc": f.Ellipse(cx, cy, 10 * sz, 10 * sz, ink, false); break;
            default: f.Ring(cx, cy, 9.5 * sz, 2.4 * sz, ink, false); break;
        }
        return True(f);
    }

    // ───────── 华夏：五德牙旗(古代)、三辰旗与龙旗(过渡) ─────────
    public static readonly (string name, int colour)[] Wude =
    {
        ("木", C("#2E5546")), ("火", C("#7E1C18")), ("土", C("#9C7A2C")), ("金", C("#CFC8B4")), ("水", C("#1E1F24")),
    };

    public static readonly (string name, int colour)[] WudeTrue =
    {
        ("木", C("#1E6B52")), ("火", C("#CE1126")), ("土", C("#E0A800")), ("金", C("#F2F0E6")), ("水", C("#111111")),
    };

    // 牙旗：五德正色、大书国号(小篆)、旗尾火焰齿、双金边、四角云头；土、金两德是浅底，纹样转深色。国号里没有篆字的改画团龙
    public static FlagImage Yaqi(int virtue, string name, bool sealFrame = false, int? split = null)
    {
        int color = Wude[virtue].colour;
        bool light = virtue is 2 or 3;
        int ink = light ? C("#2A0C0A") : GOLD;
        int trim = light ? C("#5A1410") : GOLD;
        FlagArt f = new(color);
        f.Teeth(trim);
        if (split.HasValue) f.RawRect(0, 0, 13 * R, AH * R, split.Value);
        double cx = AW / 2.0 - 2 + (split.HasValue ? 5 : 0);
        f.Focus(cx, AH / 2.0, 32);
        char? ch = FlagAncient.SealChar(name) ?? FlagAncient.AnySealChar(name);
        if (FlagArt.NoCharge) { }
        else if (ch.HasValue)
        {
            if (sealFrame) f.Seal(cx, AH / 2.0, 14, trim, color);
            else f.Disc(cx, AH / 2.0, 15, trim, color);
            f.BigGlyph(ch.Value, cx, AH / 2.0 + 0.6, 22, ink);
        }
        else
        {
            f.Disc(cx, AH / 2.0, 15, trim, color);
            f.Charge("dragon", ink, light ? C("#7A5E2A") : C("#5A1410"), cx, AH / 2.0 + 0.3, 24);
        }
        f.DoubleBorder(trim, trim);
        f.Clouds(trim);
        return FlagFinish.Finish(f.Canvas, true);
    }

    // ancient：古代配色(五德旧色、旧金、朱、骨白，成图套旧铜调)；华夏立宪以后用它(用户 2026-12-08 "立宪旗帜用古代配色")
    public static FlagImage SanchenFlag(int virtue, long seed, bool ancient = false)
    {
        int field = ancient ? Wude[virtue].colour : WudeTrue[virtue].colour;
        PyRandom rnd = new(seed);
        bool lightField = Lum(field) > 0.55;
        int star = ancient ? (lightField ? C("#2A0C0A") : GOLD) : lightField ? FlagColours["qing"] : FlagColours["gold"];
        int sun = ancient ? (virtue != 1 ? C("#B8402A") : GOLD) : virtue != 1 ? FlagColours["red"] : FlagColours["gold"];
        int moon = ancient ? (!lightField ? FlagArt.BONE : C("#2E5546")) : !lightField ? C("#FFFFFF") : FlagColours["qing"];
        FlagArt f = new(field);
        if (rnd.Random() < 0.5) f.Border(star, 1.0, 0.0);
        f.Focus(AW / 2.0, AH / 2.0, 36);
        if (!FlagArt.NoCharge) f.Sanchen(AW / 2.0, AH / 2.0, 40, sun, moon, star, field);
        return ancient ? FlagFinish.Finish(f.Canvas, true) : True(f);
    }

    // 龙旗：横龙戏珠，三角与长方两式；旗面随本朝五德色，古代(旧铜调)与过渡(原色)都可用
    public static FlagImage DragonFlag(int virtue, long seed, bool ancient)
    {
        PyRandom rnd = new(seed);
        int field = ancient ? Wude[virtue].colour : WudeTrue[virtue].colour;
        bool lightField = Lum(field) > 0.55;
        int dragon = !ancient ? (virtue == 2 ? FlagColours["red"] : lightField ? C("#111111") : FlagColours["gold"])
                              : (lightField ? C("#2A0C0A") : GOLD);
        int pearl = virtue != 1 ? FlagColours["red"] : FlagColours["gold"];
        string shape = rnd.Choice(new[] { "pennant", "plain" });
        FlagArt f = new(field);
        if (shape == "pennant") f.Focus(AW * 0.3, AH * 0.45, 28);
        else f.Focus(AW * 0.5, AH * 0.5, 34);
        if (FlagArt.NoCharge) { }
        else if (shape == "pennant")
        {
            f.Charge("dragon", dragon, C("#2A0C0A"), AW * 0.36, AH * 0.5, 24);
            f.Ellipse(AW * 0.12, AH * 0.24, 2.6, 2.6, pearl);
        }
        else
        {
            f.Charge("dragon", dragon, C("#2A0C0A"), AW * 0.55, AH * 0.55, 30);
            f.Ellipse(AW * 0.18, AH * 0.25, 3.2, 3.2, pearl);
        }
        FlagFinish.Shape sh = shape == "pennant" ? FlagFinish.Shape.Pennant : FlagFinish.Shape.Plain;
        if (ancient)
        {
            if (shape == "plain") f.DoubleBorder(GOLD, GOLD);
            return FlagFinish.Shaped(f.Canvas, sh, null, true);
        }
        return FlagFinish.Shaped(f.Canvas, sh, null, false, 24);
    }
}
