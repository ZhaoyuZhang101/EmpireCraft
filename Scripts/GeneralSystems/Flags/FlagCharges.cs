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
        Add("huaxia", "sanchen", (f, x, y, s, ink, dark, hole) => f.Sanchen(x, y, s * 1.15, red, bone, ink, hole));
        Add("huaxia", "bagua", (f, x, y, s, ink, dark, hole) => f.Bagua(x, y, s * 0.42, ink));
        Add("huaxia", "taiji", (f, x, y, s, ink, dark, hole) => f.Taiji(x, y, s * 0.46, bone, black));
        Add("huaxia", "taiji_two", (f, x, y, s, ink, dark, hole) => f.Taiji(x, y, s * 0.46, hole, ink));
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
