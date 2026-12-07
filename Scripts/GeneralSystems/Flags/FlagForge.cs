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

    public string Key => Civ + "|" + Stage + "|" + Realm + "|" + Dynasty + "|" + Name + "|" + Ideology + "|" + Virtue + "|" + Shift;

    public long DesignSeed => ((Realm * 1000003L + Dynasty * 7919L) & 0x3FFFFFFFFFFFL) + Shift * 104729L;
}

public static class FlagForge
{
    public static bool Supports(string civ) => FlagAncient.Cultures.ContainsKey(civ);

    // 华夏古代用哪一种：0 本文化抽的旗，1 五德牙旗，2 古龙旗
    private static int HuaxiaAncientKind(FlagSpec s)
    {
        double roll = new PyRandom(s.DesignSeed + 11).Random();
        return roll < 0.7 ? 0 : roll < 0.9 ? 1 : 2;
    }

    public static FlagImage Flag(FlagSpec s)
    {
        if (!Supports(s.Civ)) return null;
        switch (s.Stage)
        {
            case FlagStage.Modern:
                return FlagModern.Flag(FlagModern.CivNation(s.Civ, s.Realm * 31 + s.Shift), Ideology(s));
            case FlagStage.Transition when s.Civ == "华夏":
                return new PyRandom(s.DesignSeed + 5).Random() < 0.5
                    ? FlagModern.SanchenFlag(s.Virtue, s.DesignSeed)
                    : FlagModern.DragonFlag(s.Virtue, s.DesignSeed, false);
        }
        if (s.Civ == "华夏")
        {
            int kind = HuaxiaAncientKind(s);
            if (kind == 1) return FlagModern.Yaqi(s.Virtue, s.Name, new PyRandom(s.DesignSeed + 13).Random() < 0.4);
            if (kind == 2) return FlagModern.DragonFlag(s.Virtue, s.DesignSeed, true);
        }
        return FlagAncient.Render(FlagAncient.Make(s.Civ, s.DesignSeed, s.Name));
    }

    // 古代本文化旗的签名(构图、主纹、底色、辅色)：同文化两国撞了三项以上就错开；别的种类不查
    public static string[] Signature(FlagSpec s)
    {
        if (!Supports(s.Civ) || s.Stage != FlagStage.Ancient) return null;
        if (s.Civ == "华夏" && HuaxiaAncientKind(s) != 0) return new[] { "yaqi" + s.Virtue + HuaxiaAncientKind(s), s.Name, "", "" };
        FlagAncient.Design d = FlagAncient.Make(s.Civ, s.DesignSeed, s.Name);
        bool keep = FlagArt.BadgeMode;
        FlagArt.BadgeMode = true;   // 只为得出签名：不成图
        try
        {
            FlagAncient.Render(d);
        }
        finally
        {
            FlagArt.BadgeMode = keep;
            FlagFinish.Captured = null;
        }
        return d.Signature;
    }

    // 这面旗的高分辨率底稿(600×400，没缩成像素格、没画方边框；Graded 说明成图时套不套旧铜调)：地图铺旗用(见 KingdomFlagSystem.PixelsOf)
    public static FlagCanvas Sheet(FlagSpec s)
    {
        if (!Supports(s.Civ)) return null;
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
        if (!Supports(s.Civ)) return null;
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

    private static string Ideology(FlagSpec s) => FlagModern.Ideology.ContainsKey(s.Ideology) ? s.Ideology : "中间派";
}
