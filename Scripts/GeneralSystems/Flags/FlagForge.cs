using System;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 一国的旗怎么定(纯 C#，模组与独立游戏共用)：
//   · 古代：本文化的旗(FlagAncient)，换了王朝整面重抽；华夏的王朝另有两成用五德牙旗、一成用古龙旗，五德随改朝换代相生推一位；
//   · 过渡(华夏，工业时代起、还没改近代政体)：三辰旗或龙旗，旗面是本朝五德色(原色)；
//   · 近代：民族层随国(立国定)、执政党层随执政理念(FlagModern)。
// 同一组(文明、阶段、国、王朝、理念、五德、错开号)永远画出同一面旗，事件改了其中一项旗就跟着变。
public enum FlagStage
{
    Ancient,
    Transition,
    Modern,
}

public sealed class FlagSpec
{
    public string Civ;          // 华夏 游牧 罗马 埃及 日本 西方 伊斯兰
    public FlagStage Stage;
    public long Realm;          // 国(立国时定的种子)
    public long Dynasty;        // 王朝(换王朝整面重抽)
    public string Name = "";    // 国号(华夏旗上取一个篆字)
    public string Ideology = "中间派";
    public int Virtue;          // 五德 0 木 1 火 2 土 3 金 4 水
    public int Shift;           // 与同文化别国撞了时往后错开的号
    public FlagSpec Canton;     // 傀儡、属地：左上角挂的宗主国旗(照英国属地旗)；没有为空
    // 亲手改过的(旗帜与颜色窗口，只对古代本文化旗起效)：纹样种子、旗面三色(0xRRGGBB)；-1 = 照抽出来的
    public long Charge = -1;
    public int A = -1, B = -1, C = -1, D = -1;   // D 镶边

    public Data.FlagDesign Custom;   // 自制的旗：有就照它画，文明、王朝、理念都不管

    public bool Tuned => Charge >= 0 || A >= 0 || B >= 0 || C >= 0 || D >= 0;

    public FlagSpec Copy() => (FlagSpec)MemberwiseClone();

    public string Key => Custom != null ? "m|" + Custom.Signature() + (Custom.Live() ? "|" + Name : "") + (Canton == null ? "" : "|c:" + Canton.Key) : Civ + "|" + Stage + "|" + Realm + "|" + Dynasty + "|" + Name + "|" + Ideology + "|" + Virtue + "|" + Shift +
                         (Tuned ? "|t:" + Charge + "," + A + "," + B + "," + C + "," + D : "") + (Canton == null ? "" : "|c:" + Canton.Key);

    public long DesignSeed => ((Realm * 1000003L + Dynasty * 7919L) & 0x3FFFFFFFFFFFL) + Shift * 104729L;
}

public static class FlagForge
{
    public static bool Supports(string civ) => FlagAncient.Cultures.ContainsKey(civ);

    // 华夏古代用哪一种：0 本文化抽的旗(写国号)，1 五德牙旗(大书国号)。古龙旗不写字，立宪以后才挂(见 KingdomFlagSystem 的新式旗)
    private static int HuaxiaAncientKind(FlagSpec s)
    {
        double roll = new PyRandom(s.DesignSeed + 11).Random();
        return roll < 0.75 ? 0 : 1;
    }

    // 成品旗；傀儡、属地在左上角叠上宗主国旗(用户 2026-12-08 "傀儡国的话右上角加上宗主国的旗帜""参考英国"，问答定左上角、傀儡和属地)。
    // 底稿(Sheet)、圆徽(Badge)借这里成图时不叠：那时 Captured 记的是本国旗，叠了宗主的会被宗主旗顶掉
    public static FlagImage Flag(FlagSpec s)
    {
        bool canton = s.Canton != null && !FlagArt.BadgeMode;
        if (!canton) return Draw(s);
        // 自制的旗主纹摆在哪由人定，不往右挪
        FlagCanvas full = s.Custom != null ? null : Grab(s, false), bare = s.Custom != null ? null : Grab(s, true);
        FlagFinish.Replace = full != null && bare != null ? FlagFinish.Fly(full, bare) : null;
        FlagImage img;
        try
        {
            img = Draw(s);
        }
        finally
        {
            FlagFinish.Replace = null;
        }
        if (img == null) return null;
        FlagImage lord = Draw(s.Canton);
        if (lord != null) FlagFinish.Canton(img, lord);
        return img;
    }

    // 照常画一遍(或不画主纹画一遍)，只取画布不成图
    private static FlagCanvas Grab(FlagSpec s, bool noCharge)
    {
        FlagFinish.Grab = true;
        FlagArt.NoCharge = noCharge;
        FlagFinish.Captured = null;
        try
        {
            Draw(s);
            return FlagFinish.Captured;
        }
        finally
        {
            FlagFinish.Grab = false;
            FlagArt.NoCharge = false;
            FlagFinish.Captured = null;
        }
    }

    private static FlagImage Draw(FlagSpec s)
    {
        if (s.Custom != null) return FlagMaker.Draw(s.Custom, s.Name);
        if (!Supports(s.Civ)) return null;
        switch (s.Stage)
        {
            case FlagStage.Modern:
                return FlagModern.Flag(FlagModern.CivNation(s.Civ, s.Realm * 31 + s.Shift), Ideology(s));
            case FlagStage.Transition when s.Civ == "华夏":
            {
                // 立宪以后：三辰旗、龙旗之外，三成多挂华夏新式国旗(白日、嘉禾、星环、横带这一套，帝制挂王室徽)，
                // 免得满图只有五德那五色(用户 2026-12-08 嫌配色单调)；三种都用古代配色、套旧铜调(用户 "立宪旗帜用古代配色")
                double roll = new PyRandom(s.DesignSeed + 5).Random();
                if (roll < 0.33) return FlagModern.SanchenFlag(s.Virtue, s.DesignSeed, true);
                if (roll < 0.62) return FlagModern.DragonFlag(s.Virtue, s.DesignSeed, true);
                FlagFinish.ForceGrade = true;
                FlagFinish.Remap = FlagAncient.HuaxiaPalette();
                try
                {
                    return FlagModern.Flag(FlagModern.CivNation(s.Civ, s.Realm * 31 + s.Shift), "保守主义");
                }
                finally
                {
                    FlagFinish.ForceGrade = false;
                    FlagFinish.Remap = null;
                }
            }
        }
        if (s.Civ == "华夏")
        {
            int kind = HuaxiaAncientKind(s);
            if (kind == 1) return FlagModern.Yaqi(s.Virtue, s.Name, new PyRandom(s.DesignSeed + 13).Random() < 0.4);
            if (kind == 2) return FlagModern.DragonFlag(s.Virtue, s.DesignSeed, true);
        }
        return FlagAncient.Render(DesignOf(s));
    }

    // 古代本文化旗的设计：先照种子抽，亲手改过的几项再盖上去
    private static FlagAncient.Design DesignOf(FlagSpec s)
    {
        FlagAncient.Design d = FlagAncient.Make(s.Civ, s.DesignSeed, s.Name);
        if (s.Charge >= 0) d.ChargeSeed = s.Charge;
        if (s.A >= 0) d.A = s.A;
        if (s.B >= 0) d.B = s.B;
        if (s.C >= 0) d.Cc = s.C;
        if (s.D >= 0) d.Trim = s.D;
        return d;
    }

    // 这面旗能改什么(旗帜与颜色窗口)：0 只能整面换一式(近代旗、华夏新式国旗)，1 古代本文化旗(另可换纹样、旗面三色)，
    // 2 按五德定色的(五德牙旗、三辰旗、龙旗)
    public static int EditKind(FlagSpec s)
    {
        if (s?.Custom != null || s == null || !Supports(s.Civ) || s.Stage == FlagStage.Modern) return 0;
        if (s.Stage == FlagStage.Transition && s.Civ == "华夏") return new PyRandom(s.DesignSeed + 5).Random() < 0.62 ? 2 : 0;
        return s.Civ == "华夏" && HuaxiaAncientKind(s) != 0 ? 2 : 1;
    }

    // 古代本文化旗眼下的四色(底、辅、点缀、镶边)；这面旗上没有镶边的第四项是 -1。别的种类给 null
    public static int[] DesignColours(FlagSpec s)
    {
        if (EditKind(s) != 1) return null;
        FlagAncient.Design d = DesignOf(s);
        return new[] { d.A, d.B, d.Cc, FlagAncient.HasTrim(d) ? FlagAncient.TrimOf(d) : -1 };
    }

    // 本文化的旗色池(旗帜与颜色窗口里旗面三色从这里挑)；trim 为真给镶边色的池
    public static int[] Palette(string civ, bool trim = false) =>
        !Supports(civ) ? new int[0] : trim ? FlagAncient.TrimPalette(civ) : FlagAncient.Cultures[civ].Colours;

    // 古代本文化旗的签名(构图、主纹、底色、辅色)：同文化两国撞了三项以上就错开；别的种类不查
    public static string[] Signature(FlagSpec s)
    {
        if (!Supports(s.Civ) || s.Stage != FlagStage.Ancient) return null;
        if (s.Civ == "华夏" && HuaxiaAncientKind(s) != 0) return new[] { "yaqi" + s.Virtue + HuaxiaAncientKind(s), s.Name, "", "" };
        FlagAncient.Design d = DesignOf(s);
        // 只为得出签名：不落像素、不成图。新君即位、立国都要比对同文化各国的旗(至多试八面)，
        // 以前每面都照 600×400 整幅画一遍再丢掉，立一国卡几十到几百毫秒
        bool keep = FlagCanvas.Blank;
        FlagCanvas.Blank = true;
        try
        {
            FlagAncient.Render(d);
        }
        finally
        {
            FlagCanvas.Blank = keep;
        }
        return d.Signature;
    }

    // 这面旗的高分辨率底稿(600×400，没缩成像素格、没画方边框；Graded 说明成图时套不套旧铜调)：地图铺旗用(见 KingdomFlagSystem.PixelsOf)
    public static FlagCanvas Sheet(FlagSpec s)
    {
        if (s.Custom == null && !Supports(s.Civ)) return null;
        FlagArt.BadgeMode = true;
        FlagFinish.Captured = null;
        try
        {
            Flag(s);
            return FlagFinish.Captured;
        }
        finally
        {
            FlagArt.BadgeMode = false;
            FlagFinish.Captured = null;
        }
    }

    public static FlagImage Badge(FlagSpec s)
    {
        if (s.Custom == null && !Supports(s.Civ)) return null;
        FlagArt.BadgeMode = true;
        FlagFinish.Captured = null;
        try
        {
            Flag(s);
            return FlagFinish.Captured == null ? null : FlagBadge.Compose(FlagFinish.Captured);
        }
        finally
        {
            FlagArt.BadgeMode = false;
            FlagFinish.Captured = null;
        }
    }

    // 一面照规则生成的旗拆成两层(自制旗起手用)：照常画的、不画主纹的，连同旗形、配色换法
    public static bool Split(FlagSpec s, out FlagCanvas full, out FlagCanvas bare, out FlagFinish.Shape shape, out int[] remap)
    {
        full = bare = null;
        shape = FlagFinish.Shape.Plain;
        remap = null;
        if (s == null || s.Custom != null || !Supports(s.Civ)) return false;
        bool grab = FlagFinish.Grab, plain = FlagArt.NoCharge;
        FlagCanvas before = FlagFinish.Captured, swap = FlagFinish.Replace;
        FlagFinish.Replace = null;
        try
        {
            full = Grab(s, false);
            shape = FlagFinish.CapturedShape;
            remap = FlagFinish.CapturedRemap;
            bare = Grab(s, true);
        }
        finally
        {
            FlagFinish.Grab = grab;
            FlagArt.NoCharge = plain;
            FlagFinish.Captured = before;
            FlagFinish.Replace = swap;
        }
        return full != null && bare != null;
    }

    private static string Ideology(FlagSpec s) => FlagModern.Ideology.ContainsKey(s.Ideology) ? s.Ideology : "中间派";
}
