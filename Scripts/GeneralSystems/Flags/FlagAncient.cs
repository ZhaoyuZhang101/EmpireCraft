using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 古代国旗(照 Tools/IconForge/flag_variety.py)：旗形(古代旗式)× 构图(取自现实国旗的布局)× 本文化纹样池(程序生成)× 色，
// 同一文化两国至少两处不同(构图、主纹、底色、辅色)，撞了换种子重抽。华夏旗上的字一律小篆，国号里没有字库收的字就改用别的纹样。
public static class FlagAncient
{
    private const int AW = FlagArt.AW, AH = FlagArt.AH, R = FlagArt.R;
    private static readonly int GOLD = FlagArt.GOLD, GOLD_DARK = FlagArt.GOLD_DARK, BONE = FlagArt.BONE;
    private static int C(string h) => FlagCanvas.Hex(h);

    public sealed class Culture
    {
        public string Key;
        public string[] Shapes, Layouts, Deco;
        public int[] Colours, Metals, Darks;
        public string[] Names;
        public Func<FlagArt, double, double, double, int, int, PyRandom, string, string> Charge;
    }

    public sealed class Design
    {
        public string Culture, Shape, Layout, Name, Deco;
        public long Seed, ChargeSeed;
        public int A, B, Cc;
        public bool Damask, Frame2, Corners;
        public int Trim = -1;   // 镶边、角饰、飘带的颜色；-1 = 照规则抽
        public string[] Signature;
    }

    // ───────── 色与色名 ─────────
    public static double Lum(int c) => (0.3 * ((c >> 16) & 0xFF) + 0.59 * ((c >> 8) & 0xFF) + 0.11 * (c & 0xFF)) / 255;
    public static bool IsDark(int c) => Lum(c) < 0.42;

    // flag_gallery.HUE：粗分色相(查撞真实国旗用)；表里没有的按色值本身
    private static readonly Dictionary<int, string> Hue = new()
    {
        [C("#D6CFBC")] = "white", [C("#CFC8B4")] = "white", [C("#C8A04A")] = "yellow", [C("#9C7A3A")] = "yellow", [C("#9C7A2C")] = "yellow",
        [C("#7A1A1A")] = "red", [C("#6E1E1E")] = "red", [C("#7E1C18")] = "red", [C("#7E2A1E")] = "red", [C("#1F3A66")] = "blue",
        [C("#22284E")] = "blue", [C("#2F4A6A")] = "blue", [C("#24502E")] = "green", [C("#1E3A2A")] = "green", [C("#1F4A30")] = "green",
        [C("#2E5546")] = "green", [C("#2A5450")] = "green", [C("#18181A")] = "black", [C("#141416")] = "black", [C("#1E1F24")] = "black",
        [C("#4A2458")] = "purple", [C("#3E2650")] = "purple", [C("#7A4A22")] = "orange", [C("#6A3A22")] = "orange",
    };

    public static string HueOf(int c) => Hue.TryGetValue(c, out string h) ? h : "#" + c.ToString("X6");

    // 现存国旗的三色带(竖、横)：撞上就重抽(flag_gallery.REAL_TRIBANDS)
    public static readonly HashSet<string> RealTribands = new()
    {
        "v green white red", "v blue white red", "v green white orange", "v black yellow red", "v blue yellow red", "v green yellow red",
        "v red yellow green", "v orange white green", "v red white red", "v green white green", "v blue white blue",
        "h black red yellow", "h white blue red", "h red white green", "h white green red", "h red white blue", "h yellow green red",
        "h red white red", "h blue white blue", "h red white black", "h green white green", "h white red white", "h blue yellow blue",
        "h red yellow red", "h black white green", "h red blue red", "h green yellow red",
        "h red yellow purple", "h green white blue", "h green yellow blue", "h yellow blue red", "h red blue orange", "h red yellow green",
        "h green white red", "h orange white green", "v red white blue", "v black red green", "v red white green",
    };

    public static bool LooksReal(string division, int a, int b)
    {
        if (division is "triband" or "triband_v")
            return RealTribands.Contains((division == "triband_v" ? "v " : "h ") + HueOf(a) + " " + HueOf(b) + " " + HueOf(a));
        if (division == "nordic_cross")
        {
            string k = HueOf(a) + " " + HueOf(b);
            return k is "red white" or "blue yellow" or "blue white" or "white red" or "white blue";
        }
        if (division is "plain" or "per_fess" or "per_pale")
        {
            HashSet<string> s = new() { HueOf(a), HueOf(b) };
            if (s.SetEquals(new[] { "white", "red" }) || s.SetEquals(new[] { "red", "yellow" })) return true;
        }
        return false;
    }

    private static readonly int SILVER = C("#C8CCC4"), BRONZE = C("#A0683A"), JADE = C("#8FB09A");
    private static readonly int[] HeraldColours = { C("#7A1A1A"), C("#1F3A66"), C("#24502E"), C("#18181A"), C("#4A2458"), C("#7A4A22"), C("#22284E") };

    private static int[] Cs(params string[] hex)
    {
        int[] o = new int[hex.Length];
        for (int i = 0; i < hex.Length; i++) o[i] = C(hex[i]);
        return o;
    }

    private static int[] Concat(int[] a, params int[] b)
    {
        int[] o = new int[a.Length + b.Length];
        a.CopyTo(o, 0);
        b.CopyTo(o, a.Length);
        return o;
    }

    private static readonly string[] WestDivisions =
    {
        "plain", "per_pale", "per_fess", "per_fess_wavy", "per_fess_embattled", "per_bend", "per_saltire", "quarterly", "gyronny", "chequy",
        "lozengy", "paly", "barry", "bendy", "fess", "fess_wavy", "fess_indented", "pale", "bend", "bend_sinister", "chevron", "cross", "saltire",
        "chief", "chief_embattled", "pile", "bordure",
    };

    private static string[] WestLayouts()
    {
        List<string> l = new() { "center", "frame", "ermine", "vair" };
        foreach (string n in WestDivisions) l.Add("div:" + n);
        return l.ToArray();
    }

    public static readonly Dictionary<string, Culture> Cultures = new()
    {
        ["华夏"] = new Culture
        {
            Key = "华夏", Shapes = new[] { "plain", "plain", "swallowtail", "pennant", "yaqi" },
            Layouts = new[] { "center", "center", "frame", "hoist_band", "disc", "bicolor" },
            Colours = Cs("#7E1C18", "#1E1F24", "#2E5546", "#9C7A2C", "#CFC8B4", "#A0301E", "#6A1E2A", "#B04A30", "#7A3E22",
                         "#C8B070", "#2E6A5E", "#3A4E5A", "#22284E", "#4A2458", "#2A3A3E"),
            Metals = new[] { GOLD, GOLD, SILVER, BRONZE, JADE }, Darks = Cs("#2A0C0A", "#1E1F24", "#5A1410"),
            Charge = HuaxiaCharge, Names = new[] { "大乾", "靖", "昭", "大华", "安", "康", "平", "大夏", "新", "嘉", "正", "吉", "祥", "大宁", "泰", "和" },
            Deco = new[] { "clouds", "ruyi", "meander", "teeth", "sea", "none" },
        },
        ["游牧"] = new Culture
        {
            Key = "游牧", Shapes = new[] { "plain", "plain", "pennant", "swallowtail", "tug" },
            Layouts = new[] { "center", "center", "hoist_band", "bicolor", "frame", "disc" },
            Colours = Cs("#2F4A6A", "#4A6A8A", "#18181A", "#6A3A22", "#2A5450", "#7A1A1A", "#D6CFBC", "#4A5A30", "#5A5A6E", "#8A6A3A"),
            Metals = new[] { GOLD, SILVER, BRONZE }, Darks = Cs("#18181A", "#2A1A10"),
            Charge = NomadCharge, Names = Array.Empty<string>(), Deco = new[] { "none", "none", "border" },
        },
        ["罗马"] = new Culture
        {
            Key = "罗马", Shapes = new[] { "vexillum", "vexillum", "plain", "swallowtail" },
            Layouts = new[] { "center", "center", "frame", "hoist_band", "quartered", "triband_h" },
            Colours = Cs("#7A1616", "#4A2458", "#5A1A1A", "#22284E", "#C8A04A", "#D6CFBC", "#24502E", "#6A3A2A", "#8A2A4A"),
            Metals = new[] { GOLD, GOLD, SILVER, BRONZE }, Darks = Cs("#2A0C0A", "#18181A"),
            Charge = RomaCharge, Names = Array.Empty<string>(), Deco = new[] { "border", "none" },
        },
        ["埃及"] = new Culture
        {
            Key = "埃及", Shapes = new[] { "plain", "plain", "pennant", "swallowtail" },
            Layouts = new[] { "center", "triband_h", "hoist_band", "frame", "disc", "chevron", "bicolor" },
            Colours = Cs("#1C3570", "#2E7A78", "#8A3020", "#2E6A40", "#A8782A", "#C8A04A", "#18181A", "#D6CFBC", "#1E4E4A"),
            Metals = new[] { GOLD, GOLD, SILVER, BRONZE }, Darks = Cs("#18181A", "#2A0C0A", "#1C3570"),
            Charge = EgyptCharge, Names = Array.Empty<string>(), Deco = new[] { "border", "none", "zigzag" },
        },
        ["日本"] = new Culture
        {
            Key = "日本", Shapes = new[] { "plain", "plain", "swallowtail", "nobori" },
            Layouts = new[] { "center", "center", "disc", "hoist_band", "bicolor", "frame" },
            Colours = Cs("#7E2A1E", "#22284E", "#18181A", "#D6CFBC", "#4A2458", "#6A7A30", "#6A4A2A", "#4A8A8A", "#5A2A22", "#C8A04A"),
            Metals = new[] { GOLD, SILVER, C("#D6CFBC") }, Darks = Cs("#18181A", "#22284E"),
            Charge = JapanCharge, Names = Array.Empty<string>(), Deco = new[] { "none", "none", "top_bar" },
        },
        ["西方"] = new Culture
        {
            Key = "西方", Shapes = new[] { "plain", "plain", "swallowtail", "gonfanon", "pennant" },
            Layouts = WestLayouts(),
            Colours = Concat(HeraldColours, C("#A85A22"), C("#6A1E3A"), GOLD, BONE),
            Metals = new[] { GOLD, BONE }, Darks = HeraldColours,
            Charge = WestCharge, Names = Array.Empty<string>(), Deco = new[] { "none", "border" },
        },
        ["伊斯兰"] = new Culture
        {
            Key = "伊斯兰", Shapes = new[] { "plain", "plain", "arched", "swallowtail", "pennant" },
            Layouts = new[] { "center", "center", "hoist_band", "frame", "disc", "bicolor", "triband_h" },
            Colours = Cs("#D6CFBC", "#141416", "#1F4A30", "#6E1E1E", "#22284E", "#7A4A22", "#B8945A", "#2E6A5E", "#3A2A4A"),
            Metals = new[] { GOLD, GOLD, SILVER, BONE }, Darks = Cs("#141416", "#1F4A30", "#6E1E1E"),
            Charge = IslamCharge, Names = Array.Empty<string>(), Deco = new[] { "none", "border", "zigzag", "band" },
        },
    };

    // ───────── 小篆 ─────────
    private const string Generic = "大国國朝王";

    public static char? SealChar(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (char ch in name)
            if (FlagKit.HasSeal(ch) && Generic.IndexOf(ch) < 0) return ch;
        return null;
    }

    // 华夏古代色池连同旧金、骨白、朱、墨(华夏立宪以后的新式国旗把颜色换成这里头最近的，见 FlagForge)
    public static int[] HuaxiaPalette()
    {
        List<int> all = new(Cultures["华夏"].Colours) { GOLD, BONE, RED_SUN, INK_BLACK };
        return all.ToArray();
    }

    // 与旗底明暗差得开的一色(没有就照底色深浅给骨白或墨)
    private static int Contrasting(int ground, PyRandom rnd, int[] pool, params int[] extra)
    {
        List<int> picks = new();
        foreach (int c in pool)
            if (Math.Abs(Lum(c) - Lum(ground)) > 0.22 && c != ground) picks.Add(c);
        foreach (int c in extra)
            if (Math.Abs(Lum(c) - Lum(ground)) > 0.22 && c != ground) picks.Add(c);
        return picks.Count > 0 ? rnd.Choice(picks) : IsDark(ground) ? BONE : INK_BLACK;
    }

    // 退一步：国号里篆书字库收了的任何一个字(大、国、朝、王也算)
    public static char? AnySealChar(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (char ch in name)
            if (FlagKit.HasSeal(ch)) return ch;
        return null;
    }

    // ───────── 程序生成的纹样 ─────────
    internal static void Constellation(FlagArt f, double cx, double cy, double s, int color, PyRandom rnd)
    {
        int n = rnd.RandInt(4, 7);
        List<(double, double)> pts = new();
        double x = cx - s * 0.4, y = cy + rnd.Uniform(-0.2, 0.2) * s;
        for (int i = 0; i < n; i++)
        {
            pts.Add((x, y));
            x += rnd.Uniform(0.1, 0.22) * s;
            y += rnd.Uniform(-0.25, 0.25) * s;
            y = Math.Min(Math.Max(y, cy - s * 0.38), cy + s * 0.38);
        }
        f.Line(pts, s * 0.022, color);
        double[] sizes = { 0.06, 0.075, 0.09 };
        foreach ((double px, double py) in pts) f.Star(px, py, s * rnd.Choice(sizes), color, 4, 0.45);
    }

    private static readonly string[] TamgaTops = { "circle", "fork", "bar", "hook", "none", "chev" };
    private static readonly string[] TamgaBottoms = { "fork", "bar", "hook", "none", "foot", "circle" };
    private static readonly string[] TamgaStems = { "straight", "straight", "bent", "double" };

    public static string TamgaGen(FlagArt f, double cx, double cy, double s, int color, PyRandom rnd)
    {
        double w = s * 0.2;
        string top = rnd.Choice(TamgaTops), bottom = rnd.Choice(TamgaBottoms), stem = rnd.Choice(TamgaStems);
        double t = cy - s * 0.55, b = cy + s * 0.65;
        if (stem == "double")
        {
            f.Line(FlagArt.Pts(cx - s * 0.25, t, cx - s * 0.25, b), w, color);
            f.Line(FlagArt.Pts(cx + s * 0.25, t, cx + s * 0.25, b), w, color);
        }
        else if (stem == "bent") f.Line(FlagArt.Pts(cx, t, cx, cy + s * 0.1, cx + s * 0.35, b), w, color);
        else f.Line(FlagArt.Pts(cx, t, cx, b), w, color);
        switch (top)
        {
            case "circle": f.Ring(cx, t - s * 0.25, s * 0.25, w, color); break;
            case "fork": f.Line(FlagArt.Pts(cx - s * 0.5, t - s * 0.35, cx, t, cx + s * 0.5, t - s * 0.35), w, color); break;
            case "bar": f.Line(FlagArt.Pts(cx - s * 0.45, t, cx + s * 0.45, t), w, color); break;
            case "hook": f.Line(FlagArt.Pts(cx, t, cx + s * 0.35, t - s * 0.2, cx + s * 0.45, t + s * 0.1), w, color); break;
            case "chev": f.Line(FlagArt.Pts(cx - s * 0.45, t + s * 0.25, cx, t - s * 0.2, cx + s * 0.45, t + s * 0.25), w, color); break;
        }
        switch (bottom)
        {
            case "fork": f.Line(FlagArt.Pts(cx - s * 0.45, b + s * 0.2, cx, b - s * 0.2, cx + s * 0.45, b + s * 0.2), w, color); break;
            case "bar": f.Line(FlagArt.Pts(cx - s * 0.4, b, cx + s * 0.4, b), w, color); break;
            case "hook": f.Line(FlagArt.Pts(cx, b, cx - s * 0.4, b, cx - s * 0.5, b - s * 0.3), w, color); break;
            case "foot": f.Line(FlagArt.Pts(cx - s * 0.3, b, cx + s * 0.3, b), w * 1.4, color); break;
            case "circle": f.Ellipse(cx, b, s * 0.16, s * 0.16, color); break;
        }
        if (rnd.Random() < 0.35) f.Line(FlagArt.Pts(cx - s * 0.35, cy, cx + s * 0.35, cy), w, color);
        return "(" + top + "," + bottom + "," + stem + ")";
    }

    private static readonly string[] MonKinds = { "tomoe", "hishi", "kuyo", "hikiryo", "kikyo", "wachigai", "kagome" };
    private static readonly int[] OneTwoThree = { 1, 2, 3 };

    public static string MonGen(FlagArt f, double cx, double cy, double r, int color, int field, PyRandom rnd)
    {
        string kind = rnd.Choice(MonKinds);
        if (kind == "tomoe") f.MonTomoe(cx, cy, r, color, rnd.Choice(OneTwoThree));
        else if (kind == "hikiryo") f.MonHikiryo(cx, cy, r, color, rnd.Choice(OneTwoThree));
        else if (kind == "kikyo") f.MonKikyo(cx, cy, r, color, field);
        else f.Mon(kind, cx, cy, r, color);
        if (kind != "tomoe" && kind != "hikiryo" && rnd.Random() < 0.5) f.Ring(cx, cy, r * 1.15, r * 0.1, color);
        return kind;
    }

    internal static void Ding(FlagArt f, double cx, double cy, double s, int color)
    {
        f.Poly(FlagArt.Pts(cx - s * 0.42, cy - s * 0.15, cx + s * 0.42, cy - s * 0.15, cx + s * 0.32, cy + s * 0.25, cx - s * 0.32, cy + s * 0.25), color);
        f.Rect(cx - s * 0.48, cy - s * 0.25, cx + s * 0.48, cy - s * 0.15, color, true);
        foreach (double dx in new[] { -0.32, 0.32 }) f.Rect(cx + (dx - 0.06) * s, cy - s * 0.45, cx + (dx + 0.06) * s, cy - s * 0.25, color, true);
        foreach (double dx in new[] { -0.25, 0, 0.25 }) f.Rect(cx + (dx - 0.04) * s, cy + s * 0.25, cx + (dx + 0.04) * s, cy + s * 0.48, color, true);
    }

    internal static void BiDisc(FlagArt f, double cx, double cy, double r, int color, int field)
    {
        f.Ellipse(cx, cy, r, r, color);
        f.Ellipse(cx, cy, r * 0.35, r * 0.35, field, false);
        for (int i = 0; i < 12; i++)
        {
            double a = FlagArt.Rad(i * 30);
            f.Ellipse(cx + r * 0.68 * Math.Cos(a), cy + r * 0.68 * Math.Sin(a), r * 0.08, r * 0.08, field, false);
        }
    }

    internal static void YueAxe(FlagArt f, double cx, double cy, double s, int color)
    {
        f.Rect(cx - s * 0.04, cy - s * 0.5, cx + s * 0.04, cy + s * 0.5, color, true);
        f.PieSlice(cx - s * 0.05, cy - s * 0.38, cx + s * 0.55, cy + s * 0.22, -90, 90, color, true);
    }

    public static void Ankh(FlagArt f, double cx, double cy, double s, int color)
    {
        f.Ring(cx, cy - s * 0.28, s * 0.17, s * 0.08, color);
        f.Rect(cx - s * 0.05, cy - s * 0.12, cx + s * 0.05, cy + s * 0.5, color, true);
        f.Rect(cx - s * 0.3, cy - s * 0.08, cx + s * 0.3, cy + s * 0.02, color, true);
    }

    internal static void Scarab(FlagArt f, double cx, double cy, double s, int color)
    {
        f.Ellipse(cx, cy + s * 0.05, s * 0.2, s * 0.28, color);
        f.Ellipse(cx, cy - s * 0.27, s * 0.12, s * 0.09, color);
        foreach (int sign in new[] { -1, 1 })
            f.Poly(FlagArt.Pts(cx + sign * s * 0.15, cy - s * 0.05, cx + sign * s * 0.62, cy - s * 0.25, cx + sign * s * 0.55, cy + s * 0.05,
                               cx + sign * s * 0.15, cy + s * 0.12), color);
    }

    internal static void Pyramid(FlagArt f, double cx, double cy, double s, int color) =>
        f.Poly(FlagArt.Pts(cx - s * 0.5, cy + s * 0.35, cx, cy - s * 0.4, cx + s * 0.5, cy + s * 0.35), color);

    internal static void Lotus(FlagArt f, double cx, double cy, double s, int color)
    {
        foreach (int a in new[] { -50, -25, 0, 25, 50 })
        {
            double rad = FlagArt.Rad(a - 90);
            f.Poly(FlagArt.Pts(cx - s * 0.07, cy + s * 0.25, cx + s * 0.5 * Math.Cos(rad), cy + s * 0.1 + s * 0.5 * Math.Sin(rad), cx + s * 0.07, cy + s * 0.25), color);
        }
        f.Rect(cx - s * 0.04, cy + s * 0.25, cx + s * 0.04, cy + s * 0.5, color, true);
    }

    public static void WingedSun(FlagArt f, double cx, double cy, double s, int color)
    {
        f.Ellipse(cx, cy, s * 0.13, s * 0.13, color);
        foreach (int sign in new[] { -1, 1 })
            for (int k = 0; k < 3; k++)
            {
                double y = cy - s * 0.06 + k * s * 0.07;
                f.Poly(FlagArt.Pts(cx + sign * s * 0.15, y, cx + sign * s * (0.62 - k * 0.1), y - s * 0.06, cx + sign * s * (0.6 - k * 0.1), y + s * 0.04,
                                   cx + sign * s * 0.15, y + s * 0.06), color);
            }
    }

    // ───────── 各文化的纹样(按落点和种子画，返回纹样签名) ─────────
    private static readonly int RED_SUN = C("#B8402A"), DRAGON_LINE = C("#2A0C0A"), INK_BLACK = C("#18181A");

    private static string HuaxiaCharge(FlagArt f, double cx, double cy, double size, int ink, int ground, PyRandom rnd, string name)
    {
        // 华夏古旗一律写国号(用户 2026-12-08 "华夏国旗改为百分百使用汉字旗，立宪后改用图案")：先挑不是大/国/朝/王的字，
        // 没有就退一步用这几个字，篆书字库一个字都没收的国号才用纹样
        char? ch = SealChar(name) ?? AnySealChar(name);
        List<string> pool = new() { "constellation", "trigram", "ding", "bi", "yue", "sunmoon", "dragon", "bagua", "dipper", "sanchen", "sanchen", "longqi", "longqi" };
        string kind = ch.HasValue ? "glyph" : rnd.Choice(pool);
        double s = size;
        switch (kind)
        {
            case "glyph":
            {
                // 一律写字以后配色单调(用户 2026-12-08 "改后的配色怎么更单调了")：字底多一半是色地——
                // 朱印(方)、色地圆，从华夏色池与朱、骨白里挑一色与旗底明暗差得开的作底，字换成与字底对比的颜色；
                // 不加底的字也不只金与墨，旗底深的可写骨白，浅的可写朱
                string holder = rnd.Choice(new[] { "ring", "seal", "none", "stamp", "stamp", "stamp", "round", "round", "round" });
                if (s <= 0.6 && holder != "none") holder = "plain";
                int glyphInk = ink;
                if (holder is "stamp" or "round")
                {
                    int fill = Contrasting(ground, rnd, Cultures["华夏"].Colours, RED_SUN, RED_SUN, RED_SUN, RED_SUN, BONE, BONE, BONE, C("#2E6A5E"), C("#22284E"));
                    glyphInk = IsDark(fill) ? rnd.Choice(new[] { GOLD, BONE, BONE }) : rnd.Choice(new[] { INK_BLACK, DRAGON_LINE, RED_SUN });
                    if (Math.Abs(Lum(glyphInk) - Lum(fill)) < 0.3) glyphInk = IsDark(fill) ? BONE : INK_BLACK;
                    if (holder == "stamp") f.Seal(cx, cy, 13 * s, glyphInk, fill);
                    else f.Disc(cx, cy, 14 * s, glyphInk, fill);
                }
                else
                {
                    if (holder != "plain" && rnd.Random() < 0.7)
                    {
                        int alt = IsDark(ground) ? BONE : RED_SUN;
                        if (Math.Abs(Lum(alt) - Lum(ground)) > 0.3) glyphInk = alt;
                    }
                    if (holder == "ring") f.Disc(cx, cy, 14 * s, glyphInk, ground);
                    else if (holder == "seal") f.Seal(cx, cy, 13 * s, glyphInk, ground);
                }
                bool framed = holder is "ring" or "seal" or "stamp" or "round";
                f.SealGlyph(ch.Value, cx, cy + 0.4, framed ? 23 * s : 28 * s, glyphInk);
                break;
            }
            case "constellation": Constellation(f, cx, cy, 34 * s, ink, rnd); break;
            case "trigram":
            {
                string tri = rnd.Choice(FlagArt.Trigrams);
                for (int k = 0; k < 3; k++)
                {
                    double y = cy + (k - 1) * 6 * s;
                    if (tri[k] == '1') f.Rect(cx - 10 * s, y - 1.6 * s, cx + 10 * s, y + 1.6 * s, ink, true);
                    else
                    {
                        f.Rect(cx - 10 * s, y - 1.6 * s, cx - 2 * s, y + 1.6 * s, ink, true);
                        f.Rect(cx + 2 * s, y - 1.6 * s, cx + 10 * s, y + 1.6 * s, ink, true);
                    }
                }
                kind = "trigram" + tri;
                break;
            }
            case "sanchen": f.Sanchen(cx, cy, 34 * s, RED_SUN, BONE, ink, ground); break;
            case "longqi":
                f.Charge("dragon", ink, DRAGON_LINE, cx + 3 * s, cy + 2 * s, 30 * s);
                f.Ellipse(cx - 15 * s, cy - 10 * s, 3.2 * s, 3.2 * s, RED_SUN);
                break;
            case "bagua":
                f.Bagua(cx, cy, 14 * s, ink);
                f.Taiji(cx, cy, 6.5 * s, BONE, INK_BLACK);
                break;
            case "dipper": f.Dipper(cx, cy, 34 * s, ink); break;
            case "ding": Ding(f, cx, cy, 26 * s, ink); break;
            case "bi": BiDisc(f, cx, cy, 12 * s, ink, ground); break;
            case "yue": YueAxe(f, cx - 4 * s, cy, 28 * s, ink); break;
            case "sunmoon":
                f.SunDisc(cx - 8 * s, cy, 6 * s, RED_SUN, ink);
                f.MoonDisc(cx + 8 * s, cy, 6 * s, BONE, ground);
                break;
            default:
                f.Disc(cx, cy, 14.5 * s, ink, ground);
                f.Charge("dragon", ink, DRAGON_LINE, cx, cy + 0.3, 23 * s);
                break;
        }
        return kind;
    }

    private static string NomadCharge(FlagArt f, double cx, double cy, double size, int ink, int ground, PyRandom rnd, string name)
    {
        string kind = rnd.Choice(new[] { "tamga", "tamga", "tamga_sun", "falcon", "twin_tamga", "classic" });
        if (kind == "classic")
        {
            string k = rnd.Choice(FlagArt.TamgaNames);
            f.Tamga(cx, cy - 1 * size, 12 * size, ink, k);
            return "classic" + k;
        }
        if (kind == "tamga") return "tamga" + TamgaGen(f, cx, cy, 13 * size, ink, rnd);
        if (kind == "tamga_sun")
        {
            f.SunDisc(cx, cy - 8 * size, 4.5 * size, ink, ink);
            return "tsun" + TamgaGen(f, cx, cy + 4 * size, 9 * size, ink, rnd);
        }
        if (kind == "twin_tamga")
        {
            string a = TamgaGen(f, cx - 9 * size, cy, 9 * size, ink, rnd);
            string b = TamgaGen(f, cx + 9 * size, cy, 9 * size, ink, rnd);
            return "twin" + a + b;
        }
        f.Charge("eagle", ink, C("#2A2620"), cx, cy, 28 * size);
        return "falcon";
    }

    private static readonly string[] RomaInitials = { "SPQ", "SPR", "SRP", "PQR", "SPA", "SPM", "SPV" };

    private static string RomaCharge(FlagArt f, double cx, double cy, double size, int ink, int ground, PyRandom rnd, string name)
    {
        string kind = rnd.Choice(new[] { "eagle_letters", "eagle", "wreath_letters", "wolf", "letters" });
        string initials = rnd.Choice(RomaInitials);
        int line = C("#2A1A10");
        switch (kind)
        {
            case "eagle_letters":
                f.Charge("eagle", ink, line, cx, cy - 4 * size, 19 * size);
                f.Letters(initials, cx, cy + 12 * size, 7 * size, ink);
                break;
            case "eagle": f.Charge("eagle", ink, line, cx, cy, 28 * size); break;
            case "wreath_letters":
                f.Wreath(cx, cy, 13 * size, ink);
                f.Letters(initials, cx, cy, 7 * size, ink);
                break;
            case "wolf": f.Charge("wolf", ink, line, cx, cy, 24 * size); break;
            default: f.Letters(initials, cx, cy, 11 * size, ink); break;
        }
        return kind + initials;
    }

    private static string EgyptCharge(FlagArt f, double cx, double cy, double size, int ink, int ground, PyRandom rnd, string name)
    {
        string kind = rnd.Choice(new[] { "winged_sun", "ankh", "scarab", "pyramid", "lotus", "ankh_pair", "sun_pyramid" });
        double s = size;
        switch (kind)
        {
            case "winged_sun": WingedSun(f, cx, cy, 36 * s, ink); break;
            case "ankh": Ankh(f, cx, cy, 28 * s, ink); break;
            case "ankh_pair":
                Ankh(f, cx - 7 * s, cy, 22 * s, ink);
                Ankh(f, cx + 7 * s, cy, 22 * s, ink);
                break;
            case "scarab": Scarab(f, cx, cy, 30 * s, ink); break;
            case "pyramid": Pyramid(f, cx, cy, 30 * s, ink); break;
            case "sun_pyramid":
                f.Ellipse(cx, cy - 7 * s, 4 * s, 4 * s, ink);
                Pyramid(f, cx, cy + 4 * s, 26 * s, ink);
                break;
            default: Lotus(f, cx, cy, 28 * s, ink); break;
        }
        return kind;
    }

    private static string JapanCharge(FlagArt f, double cx, double cy, double size, int ink, int ground, PyRandom rnd, string name) =>
        MonGen(f, cx, cy, 13 * size, ink, ground, rnd);

    private static readonly string[] WestCharges = new[] { "fleur", "eagle", "eagle2", "wolf", "roundels", "mullets", "pattee", "couped", "tower", "keys", "sword", "lozenges" };

    // 一家的徽记种子：避开三件分列的(圆、星、菱)，缩进圆徽里只剩个空底
    public static long HouseCharge(long house)
    {
        long seed = house & 0x3FFFFFFF;
        while (new PyRandom(seed).Choice(WestCharges) is "roundels" or "mullets" or "lozenges") seed++;
        return seed;
    }

    private static string WestCharge(FlagArt f, double cx, double cy, double size, int ink, int ground, PyRandom rnd, string name)
    {
        string pick = rnd.Choice(WestCharges);
        double s = 24 * size;
        switch (pick)
        {
            case "fleur": f.Charge("fleur", ink, GOLD_DARK, cx, cy, s); break;
            case "eagle":
            case "eagle2": f.Charge(pick == "eagle2" ? "eagle2" : "eagle", ink, C("#46403A"), cx, cy, s * 1.15); break;
            case "wolf": f.Charge("wolf", ink, C("#2A1A10"), cx, cy, s); break;
            case "roundels": f.Roundels(cx, cy, s, ink, 3); break;
            case "mullets": f.Mullets(cx, cy, s, ink, 3); break;
            case "pattee": f.CrossPattee(cx, cy, s * 0.9, ink); break;
            case "couped": f.CrossCouped(cx, cy, s * 0.85, ink); break;
            case "tower": f.Tower(cx, cy, s, ink); break;
            case "keys": f.CrossedKeys(cx, cy, s, ink); break;
            case "sword": f.SwordUp(cx, cy, s * 1.1, ink); break;
            default: f.Lozenges(cx, cy, s * 1.1, ink); break;
        }
        return pick;
    }

    private static string IslamCharge(FlagArt f, double cx, double cy, double size, int ink, int ground, PyRandom rnd, string name)
    {
        string kind = rnd.Choice(new[] { "crescent_star", "crescent", "crescent_tilt", "zulfiqar", "khatam", "crescent_stars", "khatam_ring" });
        double s = size;
        if (kind.StartsWith("crescent", StringComparison.Ordinal))
        {
            f.Crescent(cx - 3 * s, cy, 12 * s, ink, ground, kind == "crescent_tilt" ? -0.6 : 0.0);
            if (kind == "crescent_star") f.Khatam(cx + 9 * s, cy, 3.6 * s, ink);
            else if (kind == "crescent_stars")
                foreach (int dy in new[] { -6, 0, 6 }) f.Star(cx + 9 * s, cy + dy * s, 3.2 * s, ink);
        }
        else if (kind == "zulfiqar") f.Zulfiqar(cx, cy, 32 * s, ink);
        else if (kind == "khatam_ring")
        {
            f.Ring(cx, cy, 13 * s, 1.0, ink);
            f.Khatam(cx, cy, 8 * s, ink);
        }
        else
        {
            f.Khatam(cx, cy, 10 * s, ink);
            f.Ellipse(cx, cy, 4 * s, 4 * s, ground, false);
        }
        return kind;
    }

    // ───────── 构图 ─────────
    private static readonly HashSet<string> SplitCentre = new()
    {
        "per_pale", "per_fess", "per_fess_wavy", "per_fess_embattled", "per_bend", "per_saltire", "quarterly", "gyronny", "chequy", "lozengy",
        "paly", "barry", "bendy", "chevron", "cross", "saltire", "pile", "bend", "bend_sinister", "nordic_cross", "triband", "triband_v",
        "hoist_triangle", "canton",
    };

    // 纹样落点：(cx, cy, 尺寸, 落点下的底色；null=画一个圆托底)，"stars" 落点用 Stars=true
    private struct Spot
    {
        public double X, Y, Size;
        public int? Ground;
        public bool Stars;
    }

    private static List<Spot> Lay(FlagArt f, string layout, int a, int b, int c)
    {
        List<Spot> spots = new();
        if (layout.StartsWith("div:", StringComparison.Ordinal))
        {
            string name = layout.Substring(4);
            f.Division(name, a, b);
            if (SplitCentre.Contains(name))
            {
                f.Poly(FlagArt.Pts(AW / 2.0 - 12, AH / 2.0 - 14, AW / 2.0 + 12, AH / 2.0 - 14, AW / 2.0 + 12, AH / 2.0 + 3, AW / 2.0, AH / 2.0 + 15,
                                   AW / 2.0 - 12, AH / 2.0 + 3), GOLD);
                f.Poly(FlagArt.Pts(AW / 2.0 - 10.8, AH / 2.0 - 12.8, AW / 2.0 + 10.8, AH / 2.0 - 12.8, AW / 2.0 + 10.8, AH / 2.0 + 2.6, AW / 2.0, AH / 2.0 + 13.6,
                                   AW / 2.0 - 10.8, AH / 2.0 + 2.6), c, false);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0 - 1.5, Size = 0.7, Ground = c });
                return spots;
            }
            int ground = name is "fess" or "fess_wavy" or "fess_indented" or "pale" ? b : a;
            spots.Add(new Spot
            {
                X = AW / 2.0, Y = AH / 2.0 + (name.StartsWith("chief", StringComparison.Ordinal) ? 3 : 0),
                Size = name is "fess" or "fess_wavy" or "fess_indented" ? 0.6 : 0.9, Ground = ground,
            });
            return spots;
        }
        switch (layout)
        {
            case "center":
                f.Rect(0, 0, AW, AH, a);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0, Size = 1.0, Ground = a });
                break;
            case "triband_h":
                f.Triband(a, b, c);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0, Size = 0.55, Ground = b });
                break;
            case "triband_v":
                f.Triband(a, b, c, true);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0, Size = 0.7, Ground = b });
                break;
            case "canton":
                f.Barry(a, b, 5);
                f.Rect(0, 0, AW * 0.45, AH * 0.6, c != a ? c : b);
                spots.Add(new Spot { X = AW * 0.225, Y = AH * 0.3, Size = 0.5, Ground = c != a ? c : b });
                break;
            case "hoist_triangle":
                f.Rect(0, 0, AW, AH / 2.0, a);
                f.Rect(0, AH / 2.0, AW, AH, b);
                f.Poly(FlagArt.Pts(0, 0, AW * 0.45, AH / 2.0, 0, AH), c, false);
                spots.Add(new Spot { X = AW * 0.15, Y = AH / 2.0, Size = 0.45, Ground = c });
                break;
            case "hoist_band":
                f.Rect(0, 0, AW, AH, a);
                f.Rect(0, 0, AW * 0.3, AH, b);
                spots.Add(new Spot { X = AW * 0.62, Y = AH / 2.0, Size = 0.85, Ground = a });
                break;
            case "frame":
                f.Bordure(a, b, 4);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0, Size = 0.85, Ground = a });
                break;
            case "nordic":
                f.Cross(a, b, true, 5);
                spots.Add(new Spot { X = AW * 0.68, Y = AH * 0.25, Size = 0.32, Ground = a });
                break;
            case "diagonal":
                f.Bend(a, b);
                spots.Add(new Spot { X = AW * 0.22, Y = AH * 0.72, Size = 0.4, Ground = a });
                spots.Add(new Spot { X = AW * 0.78, Y = AH * 0.28, Size = 0.4, Ground = a });
                break;
            case "chevron":
                f.Rect(0, 0, AW, AH, a);
                f.Poly(FlagArt.Pts(0, 0, AW * 0.3, AH / 2.0, 0, AH), b, false);
                f.Rect(AW * 0.4, AH * 0.42, AW, AH * 0.58, b);
                spots.Add(new Spot { X = AW * 0.66, Y = AH * 0.25, Size = 0.4, Ground = a });
                break;
            case "disc":
                f.Rect(0, 0, AW, AH, a);
                f.Ellipse(AW / 2.0, AH / 2.0, 14, 14, b, false);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0, Size = 0.75, Ground = b });
                break;
            case "quartered":
                f.Quarterly(a, b);
                spots.Add(new Spot { X = AW * 0.25, Y = AH * 0.25, Size = 0.4, Ground = a });
                spots.Add(new Spot { X = AW * 0.75, Y = AH * 0.75, Size = 0.4, Ground = a });
                break;
            case "bicolor":
                f.PerFess(a, b);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0, Size = 0.85, Ground = null });
                break;
            case "ermine":
            {
                int sable = C("#18181A");
                f.Rect(0, 0, AW, AH, BONE);
                for (int j = 0; j < 5; j++)
                    for (int i = 0; i < 8; i++)
                    {
                        double x = 4 + i * 7.5 + (j % 2 == 1 ? 3.75 : 0), y = 4 + j * 8;
                        f.Poly(FlagArt.Pts(x, y - 1.6, x + 1.0, y + 1.4, x, y + 0.8, x - 1.0, y + 1.4), sable, false);
                        f.Ellipse(x, y - 2.2, 0.5, 0.5, sable, false);
                    }
                f.Ellipse(AW / 2.0, AH / 2.0, 13, 13, a);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0, Size = 0.75, Ground = a });
                break;
            }
            case "vair":
            {
                int azure = C("#1F3A66");
                f.Rect(0, 0, AW, AH, BONE);
                for (int j = 0; j < 5; j++)
                    for (int i = -1; i < 9; i++)
                    {
                        double x = i * 7.5 + (j % 2 == 1 ? 3.75 : 0), y = j * 8;
                        f.Poly(FlagArt.Pts(x, y + 8, x + 1.5, y + 3, x + 3, y + 1, x + 4.5, y + 1, x + 6, y + 3, x + 7.5, y + 8), azure, false);
                    }
                f.Poly(FlagArt.Pts(AW / 2.0 - 12, AH / 2.0 - 14, AW / 2.0 + 12, AH / 2.0 - 14, AW / 2.0 + 12, AH / 2.0 + 3, AW / 2.0, AH / 2.0 + 15,
                                   AW / 2.0 - 12, AH / 2.0 + 3), a);
                spots.Add(new Spot { X = AW / 2.0, Y = AH / 2.0 - 1.5, Size = 0.7, Ground = a });
                break;
            }
            case "stars":
                f.Rect(0, 0, AW, AH, a);
                spots.Add(new Spot { Stars = true, Ground = a });
                break;
        }
        return spots;
    }

    private static int InkFor(Culture spec, int ground, PyRandom rnd)
    {
        int[] pool = IsDark(ground) ? spec.Metals : spec.Darks;
        List<int> choices = new();
        foreach (int c in pool)
            if (Math.Abs(Lum(c) - Lum(ground)) > 0.3) choices.Add(c);
        if (choices.Count == 0) choices.Add(!IsDark(ground) ? C("#18181A") : GOLD);
        return rnd.Choice(choices);
    }

    // ───────── 抽设计(只抽不画)与画 ─────────
    public static Design Make(string culture, long seed, string name = null)
    {
        Culture spec = Cultures[culture];
        PyRandom rnd = new(seed);
        string shape = rnd.Choice(spec.Shapes);
        string layout = rnd.Choice(spec.Layouts);
        if (shape is "pennant" or "vexillum" or "nobori" or "tug" && layout is not ("center" or "frame" or "disc")) layout = "center";
        int[] colours = spec.Colours;
        int a = rnd.Choice(colours);
        List<int> others = new();
        foreach (int x in colours)
            if (Math.Abs(Lum(x) - Lum(a)) > 0.18) others.Add(x);
        if (others.Count == 0)
            foreach (int x in colours)
                if (x != a) others.Add(x);
        int b = rnd.Choice(others);
        if (LooksReal(layout == "triband_h" ? "triband" : layout == "triband_v" ? "triband_v" : layout, a, b)) b = rnd.Choice(others);
        List<int> rest = new();
        foreach (int x in colours)
            if (x != a && x != b) rest.Add(x);
        if (rest.Count == 0) rest.Add(a);
        int c = rnd.Choice(rest);
        string pickedName = spec.Names.Length > 0 ? rnd.Choice(spec.Names) : "";
        string deco = rnd.Choice(spec.Deco);
        bool damask = rnd.Random() < 0.55, frame2 = rnd.Random() < 0.6, corners = rnd.Random() < 0.45;
        long chargeSeed = rnd.RandRange(1L << 30);
        return new Design
        {
            Culture = culture, Seed = seed, Shape = shape, Layout = layout, A = a, B = b, Cc = c, Name = name ?? pickedName, Deco = deco,
            Damask = damask, Frame2 = frame2, Corners = corners, ChargeSeed = chargeSeed,
        };
    }

    private static readonly int[] StarCounts = { 5, 7, 9, 12 };

    // 镶边、角饰、飘带用的颜色：亲手定过的照定的，不然照规则抽
    public static int TrimOf(Design d) => d.Trim >= 0 ? d.Trim : InkFor(Cultures[d.Culture], d.A, new PyRandom(d.ChargeSeed + 2));

    // 这面旗上有没有用到镶边色的地方(条件同 Render 里画镶边的各处)
    public static bool HasTrim(Design d)
    {
        if (d.Shape == "yaqi" || d.Deco is not ("none" or "top_bar")) return true;
        bool plainEdge = d.Shape is "plain" or "swallowtail" or "arched";
        if (d.Frame2 && plainEdge) return true;
        return d.Corners && plainEdge ? d.Culture is "华夏" or "伊斯兰" or "埃及" or "西方" : d.Deco == "top_bar";
    }

    // 镶边色从哪些颜色里挑：本文化的金属色与深色
    public static int[] TrimPalette(string culture)
    {
        List<int> all = new();
        foreach (int c in Cultures[culture].Metals)
            if (!all.Contains(c)) all.Add(c);
        foreach (int c in Cultures[culture].Darks)
            if (!all.Contains(c)) all.Add(c);
        return all.ToArray();
    }

    public static FlagImage Render(Design d)
    {
        Culture spec = Cultures[d.Culture];
        FlagArt f = new(0);
        PyRandom rnd = new(d.ChargeSeed);
        List<Spot> spots = Lay(f, d.Layout, d.A, d.B, d.Cc);
        if (d.Damask && d.Layout is "center" or "frame" or "disc")
        {
            // 暗花：底色压暗一档的菱格(锦缎感)
            double k = Lum(d.A) > 0.5 ? 0.86 : 0.8;
            int tone = ((int)(((d.A >> 16) & 0xFF) * k) << 16) | ((int)(((d.A >> 8) & 0xFF) * k) << 8) | (int)((d.A & 0xFF) * k);
            double step = 8.0;
            for (int i = -6; i < 14; i++)
            {
                double x = i * step;
                f.RawLine(x * R, 0, (x + AH) * R, FlagArt.H, R, tone);
                f.RawLine((x + AH) * R, 0, x * R, FlagArt.H, R, tone);
            }
        }
        if (d.Shape == "nobori")
        {
            f.Rect(0, 0, AW * 0.3, AH, d.A);
            f.Rect(AW * 0.7, 0, AW, AH, d.A);
        }
        List<string> sig = new();
        foreach (Spot spot in spots)
        {
            if (FlagArt.NoCharge) continue;
            if (spot.Stars)
            {
                f.Focus(AW / 2.0, AH / 2.0, 26);
                int sink = InkFor(spec, d.A, new PyRandom(d.ChargeSeed + 1));
                f.StarCircle(AW / 2.0, AH / 2.0, 11, sink, rnd.Choice(StarCounts));
                sig.Add("stars");
                continue;
            }
            f.Focus(spot.X, spot.Y, 30 * spot.Size);
            int ground;
            if (spot.Ground == null)
            {
                f.Ellipse(spot.X, spot.Y, 14 * spot.Size, 14 * spot.Size, d.Cc);
                ground = d.Cc;
            }
            else ground = spot.Ground.Value;
            int ink = InkFor(spec, ground, new PyRandom(d.ChargeSeed + 1));
            PyRandom crnd = new(d.ChargeSeed);
            sig.Add(spec.Charge(f, spot.X, spot.Y, spot.Size, ink, ground, crnd, d.Name));
        }
        int decoColor = TrimOf(d);
        switch (d.Deco)
        {
            case "clouds": f.Clouds(decoColor); break;
            case "ruyi": f.RuyiCorners(decoColor); break;
            case "meander": f.MeanderBorder(decoColor); break;
            case "teeth": f.Teeth(decoColor); break;
            case "sea": f.SeaCliff(decoColor, d.A); break;
            case "border": f.Border(decoColor, 0.8, 1.4); break;
            case "zigzag": f.ZigzagBorder(decoColor); break;
            case "band": f.ScriptBand(AH - 6.5, decoColor, d.A); break;
        }
        bool plainEdge = d.Shape is "plain" or "swallowtail" or "arched" && d.Deco is not ("meander" or "border" or "zigzag");
        if (d.Frame2 && plainEdge)
        {
            // 双线金边：外粗内细
            f.Border(decoColor, 1.0, 0.0);
            f.Border(decoColor, 0.6, 2.2);
        }
        if (d.Corners && plainEdge && d.Deco is not ("clouds" or "ruyi"))
        {
            (double, double)[] corners = { (5, 5), (AW - 5, 5), (5, AH - 5), (AW - 5, AH - 5) };
            if (d.Culture == "华夏") f.Clouds(decoColor);
            else if (d.Culture == "伊斯兰")
                foreach ((double x, double y) in corners) f.Khatam(x, y, 1.8, decoColor);
            else if (d.Culture == "埃及")
                foreach ((double x, double y) in corners) f.Ellipse(x, y, 1.4, 1.4, decoColor);
            else if (d.Culture == "西方")
                foreach ((double x, double y) in corners) f.CrossCouped(x, y, 3.4, decoColor);
        }
        else if (d.Deco == "top_bar") f.Rect(0, 0, AW, 3, decoColor);
        d.Signature = new[] { d.Layout, sig.Count > 0 ? sig[0] : "", HueOf(d.A), HueOf(d.B) };
        if (FlagCanvas.Blank) return null;
        switch (d.Shape)
        {
            case "yaqi": return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Plain, new List<FlagFinish.Extra> { Streamers(decoColor) }, true);
            case "vexillum": return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Vexillum, new List<FlagFinish.Extra> { Fringe(GOLD) }, true);
            case "tug": return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Plain, new List<FlagFinish.Extra> { Streamers(C("#18181A")) }, true);
            case "nobori": return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Plain, null, true);
            case "swallowtail": return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Swallowtail, null, true);
            case "pennant": return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Pennant, null, true);
            case "gonfanon": return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Gonfanon, null, true);
            case "arched": return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Arched, null, true);
            default: return FlagFinish.Shaped(f.Canvas, FlagFinish.Shape.Plain, null, true);
        }
    }

    // 牙旗斿：旗尾三四条飘带(画在旗外)
    private static FlagFinish.Extra Streamers(int color)
    {
        FlagFinish.Small m = new();
        for (int i = 0; i < 4; i++)
        {
            double y = 4 + i * 10;
            m.Polygon(FlagArt.Pts(AW - 7, y, AW, y + 2, AW - 2, y + 4, AW - 7, y + 3));
        }
        return new FlagFinish.Extra { Mask = m.Bits, Color = color };
    }

    // 罗马方旗：下缘穗、顶上横杆
    private static FlagFinish.Extra Fringe(int color)
    {
        FlagFinish.Small m = new();
        m.Rect(AW * 0.12, 0, AW * 0.88, 1);
        for (int x = (int)(AW * 0.2); x < (int)(AW * 0.81); x += 2) m.Line(x, AH - 5, x, AH - 2);
        return new FlagFinish.Extra { Mask = m.Bits, Color = color };
    }

    // 同文化两国至少两处不同(构图、主纹、底色、辅色)
    public static bool Distinct(string[] signature, IEnumerable<string[]> taken)
    {
        foreach (string[] other in taken)
        {
            int same = 0;
            for (int i = 0; i < 4; i++)
                if (signature[i] == other[i]) same++;
            if (same >= 3) return false;
        }
        return true;
    }
}
