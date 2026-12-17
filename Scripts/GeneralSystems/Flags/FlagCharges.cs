using System;
using System.Collections.Generic;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 自制国旗可挑的图案：名字存进存档，不要改名。画法都借旗帜引擎现成的，画在 (cx, cy)、大小 s 格；
// ink 是图案的颜色，dark 是图案上的细线(比 ink 暗一档)，hole 是镂空(露出底下的旗面)
public static class FlagCharges
{
    public delegate void Pen(FlagArt f, double cx, double cy, double s, int ink, int dark, int hole);

    public sealed class Charge
    {
        public string Name, Group;
        public Pen Draw;
    }

    public static readonly string[] Groups = { "huaxia", "steppe", "west", "rome", "egypt", "japan", "islam", "modern", "plain" };
    public static readonly List<Charge> All = new();
    private static readonly Dictionary<string, Charge> ByName = new();

    public static Charge Find(string name) => name != null && ByName.TryGetValue(name, out Charge charge) ? charge : null;

    private static void Add(string group, string name, Pen draw)
    {
        Charge charge = new() { Name = name, Group = group, Draw = draw };
        All.Add(charge);
        ByName[name] = charge;
    }

    // 烘好的剪影(FlagKit)
    private static void Cut(string group, string name, string key = null, double scale = 1.0) =>
        Add(group, name, (f, x, y, s, ink, dark, hole) => f.Charge(key ?? name, ink, dark, x, y, s * scale));

    private static int C(string hex) => FlagCanvas.Hex(hex);

    static FlagCharges()
    {
        int red = C("#B8402A"), bone = C("#D6CFBC"), black = C("#1E1F24"), gold = C("#C8A04A");
        Cut("huaxia", "dragon");
        Add("huaxia", "monkey", (f, x, y, s, ink, dark, hole) => Monkey(f, x, y, s, ink, hole));
        Add("huaxia", "sanchen", (f, x, y, s, ink, dark, hole) => f.Sanchen(x, y, s * 1.15, red, bone, ink, hole));
        Add("huaxia", "bagua", (f, x, y, s, ink, dark, hole) => f.Bagua(x, y, s * 0.42, ink));
        Add("huaxia", "taiji", (f, x, y, s, ink, dark, hole) => f.Taiji(x, y, s * 0.46, bone, black));
        Add("huaxia", "taiji_two", (f, x, y, s, ink, dark, hole) => f.Taiji(x, y, s * 0.46, hole, ink));
        Add("huaxia", "manji", (f, x, y, s, ink, dark, hole) => Manji(f, x, y, s * 0.44, ink));
        Add("huaxia", "dipper", (f, x, y, s, ink, dark, hole) => f.Dipper(x, y, s * 1.1, ink));
        Add("huaxia", "stars_line", (f, x, y, s, ink, dark, hole) => FlagAncient.Constellation(f, x, y, s * 1.1, ink, new PyRandom(5)));
        Add("huaxia", "ding", (f, x, y, s, ink, dark, hole) => FlagAncient.Ding(f, x, y, s * 0.95, ink));
        Add("huaxia", "bi", (f, x, y, s, ink, dark, hole) => FlagAncient.BiDisc(f, x, y, s * 0.46, ink, hole));
        Add("huaxia", "yue", (f, x, y, s, ink, dark, hole) => FlagAncient.YueAxe(f, x, y, s, ink));
        Add("huaxia", "sun_crow", (f, x, y, s, ink, dark, hole) => f.SunDisc(x, y, s * 0.44, red, ink));
        Add("huaxia", "moon_hare", (f, x, y, s, ink, dark, hole) => f.MoonDisc(x, y, s * 0.44, ink, hole));
        Add("huaxia", "jiahe", (f, x, y, s, ink, dark, hole) => FlagModern.Jiahe(f, x, y, s, ink));
        Add("huaxia", "white_sun", (f, x, y, s, ink, dark, hole) => FlagModern.WhiteSun(f, x, y, s * 0.48, ink, hole, 12));

        Cut("steppe", "wolf", null, 0.9);
        foreach (string tamga in FlagArt.TamgaNames)
            Add("steppe", "tamga_" + tamga, (f, x, y, s, ink, dark, hole) => f.Tamga(x, y, s * 0.42, ink, tamga));
        for (int i = 1; i <= 8; i++)
        {
            int seed = i * 37;
            Add("steppe", "brand_" + i, (f, x, y, s, ink, dark, hole) => FlagAncient.TamgaGen(f, x, y, s * 0.46, ink, new PyRandom(seed)));
        }
        Add("steppe", "steppe_sun", (f, x, y, s, ink, dark, hole) => FlagModern.NomadSun(f, x, y, s * 0.26, ink));
        Add("steppe", "dharma_wheel", (f, x, y, s, ink, dark, hole) => FlagModern.DharmaWheel(f, x, y, s * 0.4, ink));

        Cut("west", "fleur");
        Cut("west", "raven");
        Cut("west", "rose");
        Cut("west", "crown", "crown_blue", 0.6);
        Add("west", "tower", (f, x, y, s, ink, dark, hole) => f.Tower(x, y, s * 0.95, ink));
        Add("west", "keys", (f, x, y, s, ink, dark, hole) => f.CrossedKeys(x, y, s * 0.95, ink));
        Add("west", "cross_pattee", (f, x, y, s, ink, dark, hole) => f.CrossPattee(x, y, s * 0.9, ink));
        Add("west", "cross_couped", (f, x, y, s, ink, dark, hole) => f.CrossCouped(x, y, s * 0.9, ink));
        Add("west", "cross_long", (f, x, y, s, ink, dark, hole) =>
        {
            f.Rect(x - s * 0.06, y - s * 0.5, x + s * 0.06, y + s * 0.5, ink, true);
            f.Rect(x - s * 0.3, y - s * 0.24, x + s * 0.3, y - s * 0.12, ink, true);
        });
        Add("west", "sword", (f, x, y, s, ink, dark, hole) => f.SwordUp(x, y, s, ink));
        Add("west", "swords", (f, x, y, s, ink, dark, hole) =>
        {
            foreach (int sign in new[] { -1, 1 })
            {
                f.Line(FlagArt.Pts(x - sign * s * 0.4, y + s * 0.42, x + sign * s * 0.4, y - s * 0.42), s * 0.08, ink);
                f.Line(FlagArt.Pts(x - sign * s * 0.46, y + s * 0.2, x - sign * s * 0.18, y + s * 0.46), s * 0.07, ink);
            }
        });
        Add("west", "roundels", (f, x, y, s, ink, dark, hole) => f.Roundels(x, y, s * 0.62, ink));
        Add("west", "mullets", (f, x, y, s, ink, dark, hole) => f.Mullets(x, y, s * 0.62, ink));
        Add("west", "annulets", (f, x, y, s, ink, dark, hole) => f.Annulets(x, y, s, ink));
        Add("west", "lozenges", (f, x, y, s, ink, dark, hole) => f.Lozenges(x, y, s, ink));

        Cut("rome", "eagle");
        Cut("rome", "eagle_two", "eagle2");
        Cut("rome", "labarum", null, 0.8);
        Add("rome", "laurel", (f, x, y, s, ink, dark, hole) => f.Wreath(x, y, s * 0.48, ink));
        Add("rome", "laurel_star", (f, x, y, s, ink, dark, hole) =>
        {
            f.Wreath(x, y, s * 0.48, ink);
            f.Star(x, y - s * 0.04, s * 0.22, ink);
        });
        foreach (string letters in new[] { "SPQ", "SPR", "PQR", "SPA", "SPM", "SPV" })
            Add("rome", "latin_" + letters, (f, x, y, s, ink, dark, hole) => f.Letters(letters, x, y, s * 0.55, ink));

        Add("egypt", "winged_sun", (f, x, y, s, ink, dark, hole) => FlagAncient.WingedSun(f, x, y, s * 1.2, ink));
        Add("egypt", "ankh", (f, x, y, s, ink, dark, hole) => FlagAncient.Ankh(f, x, y, s, ink));
        Add("egypt", "lotus", (f, x, y, s, ink, dark, hole) => FlagAncient.Lotus(f, x, y, s, ink));
        Add("egypt", "pyramid", (f, x, y, s, ink, dark, hole) => FlagAncient.Pyramid(f, x, y, s, ink));
        Add("egypt", "scarab", (f, x, y, s, ink, dark, hole) => FlagAncient.Scarab(f, x, y, s, ink));

        Add("japan", "tomoe", (f, x, y, s, ink, dark, hole) => f.MonTomoe(x, y, s * 0.46, ink));
        Add("japan", "tomoe_two", (f, x, y, s, ink, dark, hole) => f.MonTomoe(x, y, s * 0.46, ink, 2));
        Add("japan", "hishi", (f, x, y, s, ink, dark, hole) => f.MonHishi(x, y, s * 0.48, ink));
        Add("japan", "kuyo", (f, x, y, s, ink, dark, hole) => f.MonKuyo(x, y, s * 0.46, ink));
        Add("japan", "hikiryo", (f, x, y, s, ink, dark, hole) => f.MonHikiryo(x, y, s * 0.46, ink));
        Add("japan", "kikyo", (f, x, y, s, ink, dark, hole) => f.MonKikyo(x, y, s * 0.48, ink, hole));
        Add("japan", "wachigai", (f, x, y, s, ink, dark, hole) => f.MonWachigai(x, y, s * 0.46, ink));
        Add("japan", "kagome", (f, x, y, s, ink, dark, hole) => f.MonKagome(x, y, s * 0.46, ink));
        Add("japan", "kiku", (f, x, y, s, ink, dark, hole) => Kiku(f, x, y, s * 0.46, ink, hole));
        Add("japan", "torii", (f, x, y, s, ink, dark, hole) => FlagModern.Torii(f, x, y, s, ink));

        Add("islam", "crescent_star", (f, x, y, s, ink, dark, hole) =>
        {
            f.Crescent(x - s * 0.1, y, s * 0.42, ink, hole);
            f.Star(x + s * 0.26, y, s * 0.14, ink);
        });
        Add("islam", "crescent", (f, x, y, s, ink, dark, hole) => f.Crescent(x, y, s * 0.44, ink, hole));
        Add("islam", "khatam", (f, x, y, s, ink, dark, hole) => f.Khatam(x, y, s * 0.38, ink));
        Add("islam", "zulfiqar", (f, x, y, s, ink, dark, hole) => f.Zulfiqar(x, y, s, ink));

        Cut("modern", "cog_wheat");
        Add("modern", "hammer_sickle", (f, x, y, s, ink, dark, hole) =>
        {
            Hammer(f, x, y, s, ink);
            Sickle(f, x, y, s, hole, 0.035, false);   // 镰刀压在锤上，交叉处留一道缝
            Sickle(f, x, y, s, ink, 0, true);
        });
        Add("modern", "sickle", (f, x, y, s, ink, dark, hole) => Sickle(f, x, y, s, ink, 0, true));
        Add("modern", "hammer", (f, x, y, s, ink, dark, hole) => Hammer(f, x, y, s, ink));
        Cut("modern", "dove");
        Cut("modern", "torch");
        Cut("modern", "oak");
        Cut("modern", "coins", null, 0.9);
        Cut("modern", "scales", "ring", 0.8);
        Cut("modern", "radiance");
        Add("modern", "cog", (f, x, y, s, ink, dark, hole) => f.Cog(x, y, s * 0.4, ink, hole));
        Add("modern", "book", (f, x, y, s, ink, dark, hole) => f.Book(x, y, s * 0.95, ink, hole));
        Add("modern", "anchor", (f, x, y, s, ink, dark, hole) => f.Anchor(x, y, s * 0.95, ink));
        Add("modern", "wheat", (f, x, y, s, ink, dark, hole) => FlagModern.WheatWreath(f, x, y, s * 0.44, ink));
        Add("modern", "rising_sun", (f, x, y, s, ink, dark, hole) => f.RisingSun(x, y + s * 0.2, s * 0.26, ink));
        Add("modern", "iron_star", (f, x, y, s, ink, dark, hole) => FlagModern.IronStar(f, x, y, s * 0.5, ink, gold, 10));
        Add("modern", "star_arc", (f, x, y, s, ink, dark, hole) => f.StarArc(x, y + s * 0.2, s * 0.44, ink, 5, s * 0.1));
        Add("modern", "star_circle", (f, x, y, s, ink, dark, hole) => f.StarCircle(x, y, s * 0.42, ink, 12, s * 0.07));
        Add("modern", "stars_five", (f, x, y, s, ink, dark, hole) =>
        {
            f.Star(x - s * 0.2, y, s * 0.28, ink);
            foreach ((double dx, double dy) in new[] { (0.2, -0.36), (0.36, -0.14), (0.36, 0.14), (0.2, 0.36) }) f.Star(x + dx * s, y + dy * s, s * 0.09, ink);
        });

        Add("plain", "star5", (f, x, y, s, ink, dark, hole) => f.Star(x, y, s * 0.5, ink));
        Add("plain", "star4", (f, x, y, s, ink, dark, hole) => f.Star(x, y, s * 0.5, ink, 4, 0.36));
        Add("plain", "star6", (f, x, y, s, ink, dark, hole) => f.Star(x, y, s * 0.5, ink, 6, 0.577));
        Add("plain", "star7", (f, x, y, s, ink, dark, hole) => f.Star(x, y, s * 0.5, ink, 7, 0.5));
        Add("plain", "star16", (f, x, y, s, ink, dark, hole) => f.Star(x, y, s * 0.5, ink, 16, 0.6));
        Add("plain", "disc", (f, x, y, s, ink, dark, hole) => f.Ellipse(x, y, s * 0.46, s * 0.46, ink));
        Add("plain", "ring", (f, x, y, s, ink, dark, hole) => f.Ring(x, y, s * 0.46, s * 0.08, ink));
        Add("plain", "half", (f, x, y, s, ink, dark, hole) => f.PieSlice(x - s * 0.46, y - s * 0.46, x + s * 0.46, y + s * 0.46, 180, 360, ink, true));
        Add("plain", "square", (f, x, y, s, ink, dark, hole) => f.Rect(x - s * 0.42, y - s * 0.42, x + s * 0.42, y + s * 0.42, ink, true));
        Add("plain", "lozenge", (f, x, y, s, ink, dark, hole) => f.Poly(FlagArt.Pts(x, y - s * 0.5, x + s * 0.36, y, x, y + s * 0.5, x - s * 0.36, y), ink));
        Add("plain", "triangle", (f, x, y, s, ink, dark, hole) => f.Poly(FlagArt.Pts(x, y - s * 0.46, x + s * 0.5, y + s * 0.4, x - s * 0.5, y + s * 0.4), ink));
        Add("plain", "bar", (f, x, y, s, ink, dark, hole) => f.Rect(x - s * 0.75, y - s * 0.06, x + s * 0.75, y + s * 0.06, ink, true));
        Add("plain", "shield", (f, x, y, s, ink, dark, hole) => FlagMaker.Shield(f, x, y, s * 0.46, ink, true));
    }

    // 卍：佛家的吉祥字，上臂往左折；左右翻就是卐，两样佛家都用
    private static void Manji(FlagArt f, double cx, double cy, double r, int ink)
    {
        double half = r * 0.17;
        f.Rect(cx - half, cy - r, cx + half, cy + r, ink, true);
        f.Rect(cx - r, cy - half, cx + r, cy + half, ink, true);
        f.Rect(cx - r, cy - r, cx + half, cy - r + half * 2, ink, true);
        f.Rect(cx - half, cy + r - half * 2, cx + r, cy + r, ink, true);
        f.Rect(cx - r, cy - half, cx - r + half * 2, cy + r, ink, true);
        f.Rect(cx + r - half * 2, cy - r, cx + r, cy + half, ink, true);
    }

    // 猴头：正脸，圆耳、桃形脸、头顶一撮毛
    private static void Monkey(FlagArt f, double cx, double cy, double s, int ink, int hole)
    {
        void Round(double x, double y, double rx, double ry, int color, bool relief) => f.Ellipse(cx + x * s, cy + y * s, rx * s, ry * s, color, relief);
        foreach (int side in new[] { -1, 1 })
        {
            Round(side * 0.39, -0.02, 0.135, 0.15, ink, true);
            Round(side * 0.405, -0.02, 0.07, 0.085, hole, false);
        }
        f.Poly(FlagArt.Pts(cx - 0.16 * s, cy - 0.34 * s, cx - 0.1 * s, cy - 0.47 * s, cx - 0.03 * s, cy - 0.4 * s, cx + 0.04 * s, cy - 0.52 * s,
            cx + 0.08 * s, cy - 0.4 * s, cx + 0.16 * s, cy - 0.44 * s, cx + 0.17 * s, cy - 0.32 * s), ink);
        Round(0, -0.04, 0.35, 0.37, ink, true);
        Round(0, 0.2, 0.28, 0.24, ink, true);
        // 脸：两只眼窝连着嘴
        foreach (int side in new[] { -1, 1 }) Round(side * 0.125, -0.08, 0.15, 0.16, hole, false);
        Round(0, 0.19, 0.22, 0.175, hole, false);
        f.Rect(cx - 0.13 * s, cy - 0.04 * s, cx + 0.13 * s, cy + 0.14 * s, hole);
        foreach (int side in new[] { -1, 1 })
        {
            Round(side * 0.12, -0.06, 0.05, 0.062, ink, true);
            Round(side * 0.04, 0.1, 0.022, 0.028, ink, false);
        }
        List<(double, double)> smile = new();
        for (int a = 20; a <= 160; a += 20) smile.Add((cx + 0.13 * s * Math.Cos(FlagArt.Rad(a)), cy + (0.18 + 0.07 * Math.Sin(FlagArt.Rad(a))) * s));
        f.Line(smile, s * 0.035, ink, false);
    }

    // 锤：锤头在左上，柄斜到右下
    private static void Hammer(FlagArt f, double cx, double cy, double s, int ink)
    {
        // u 沿柄向右下，v 垂直于柄向右上
        (double, double) At(double u, double v) => (cx + (u + v) * 0.7071 * s, cy + (u - v) * 0.7071 * s);
        f.Poly(new[] { At(-0.3, -0.05), At(-0.3, 0.05), At(0.6, 0.05), At(0.6, -0.05) }, ink);
        f.Poly(new[] { At(-0.46, -0.2), At(-0.46, 0.13), At(-0.34, 0.25), At(-0.24, 0.25), At(-0.24, -0.2) }, ink);
    }

    // 镰：刃从左上的尖绕过右边收到左下，接一截短柄；grow 往外放宽一圈(给压在别的东西上时留缝)
    private static void Sickle(FlagArt f, double cx, double cy, double s, int ink, double grow, bool relief)
    {
        const int steps = 36;
        const double from = -108, to = 128, radius = 0.45;
        List<(double, double)> blade = new(), inner = new();
        for (int i = 0; i <= steps; i++)
        {
            double t = i / (double)steps, a = FlagArt.Rad(from + (to - from) * t);
            // 尖上收成一点，六成处最宽，到柄前收窄
            double wide = 0.17 * Math.Pow(Math.Sin(Math.PI * Math.Pow(t, 1.25) * 0.86), 0.9);
            double far = radius + grow, near = radius - wide - grow;
            blade.Add((cx + (0.03 + far * Math.Cos(a)) * s, cy + (-0.04 + far * Math.Sin(a)) * s));
            inner.Add((cx + (0.03 + near * Math.Cos(a)) * s, cy + (-0.04 + near * Math.Sin(a)) * s));
        }
        inner.Reverse();
        blade.AddRange(inner);
        f.Poly(blade, ink, relief);
        (double, double) At(double u, double v) => (cx + (-0.22 + (-u + v) * 0.7071) * s, cy + (0.27 + (u + v) * 0.7071) * s);
        double half = 0.055 + grow;
        f.Poly(new[] { At(-0.02 - grow, -half), At(-0.02 - grow, half), At(0.25 + grow, half), At(0.25 + grow, -half) }, ink, relief);
    }

    // 菊：十六瓣(引擎里那一枚颜色写死是金的，这里随图案颜色)
    private static void Kiku(FlagArt f, double cx, double cy, double r, int ink, int hole)
    {
        for (int i = 0; i < 16; i++)
        {
            double a = FlagArt.Rad(i * 22.5);
            f.Ellipse(cx + r * 0.8 * Math.Cos(a), cy + r * 0.8 * Math.Sin(a), r * 0.2, r * 0.2, ink);
        }
        f.Ellipse(cx, cy, r * 0.72, r * 0.72, ink);
        for (int i = 0; i < 16; i++)
        {
            double a = FlagArt.Rad(i * 22.5 + 11.25);
            f.Line(FlagArt.Pts(cx + r * 0.34 * Math.Cos(a), cy + r * 0.34 * Math.Sin(a), cx + r * 0.92 * Math.Cos(a), cy + r * 0.92 * Math.Sin(a)), r * 0.06, hole, false);
        }
        f.Ring(cx, cy, r * 0.3, r * 0.07, hole, false);
    }
}
