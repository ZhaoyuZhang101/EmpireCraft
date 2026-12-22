using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 宋制(用户 2026-12-22 "华夏制度没有宋朝的制度"，选"七项合并版")：华夏线三省六部之后、内阁之前的七项制度，
// 宋朝走华夏线所以用得上，别的华夏王朝推行了也一样。代码只认特性(见 InstitutionTrees/Huaxia.json)，数在根目录 SongStatecraftRules.json：
//   · 二府三司(two_bureaus)：中书门下理政、枢密院掌兵、三司理财——成年皇帝亲政时权臣坐大慢四成(见 Empire.UpdatePowerfulMinister，
//     接在军机处后面)；衙门叠床架屋，冗费积弊每年多长一点；
//   · 台谏合一(censorate_remonstrance)：言官风闻言事——吏治积弊每年少长，党争每年多长；清议每年回落到的中线抬高(见 QingyiSystem)；
//   · 分路监司(circuit_intendants)：路设转运、提刑、提举常平，州设通判——三省六部阶段的行政区改称"路"、长官称转运使
//     (同剧本里宋、金的称谓，见 DynastyNaming.CircuitLu)；各行政区与各城的腐败每年降一点(见 MaladySystem.Apply)；
//   · 禁厢更戍(garrison_rotation)：禁军厢军、更戍法、以文驭武——禁军忠诚目标加、统领掌军多年不算私兵化、
//     武人独大使禁军跋扈的减半(见 PalaceArmySystem)；兵不识将、养兵日多，武备、冗费积弊每年各多长；
//   · 殿试糊名(sealed_examination)：弥封誊录——世家靠恩荫、家学占官位的机会再打折(见 GentrySystem.Monopoly)，
//     科场舞弊少六成、每次常科天命多加(见 KejuSystem)；
//   · 交子会子(paper_money)：每年多进一笔钞引之利；国库亏空时滥发会子，铸劣钱、滥发钞多进五成，钱法也败坏得快五成(见 CoinageSystem)。
//     有了央行、进了近代就归近代币制(见 MonetarySystem)；
//   · 市舶司(maritime_trade_office)：本国港口海上商路的关税抽解加重(见 TradeRouteSystem.Earn)。
// 积弊、权臣、清议、禁军只有传统君主制的帝国才有，王国推行了这几项只得市舶、糊名的那部分。
public static class SongStatecraft
{
    public const string BureausFeature = "two_bureaus", CensorFeature = "censorate_remonstrance",
        CircuitFeature = "circuit_intendants", RotationFeature = "garrison_rotation", SealedFeature = "sealed_examination",
        PaperFeature = "paper_money", MaritimeFeature = "maritime_trade_office";

    private static SongStatecraftRules Rules => SongStatecraftRules.Config;

    private static bool Has(Empire empire, string feature) =>
        Rules.enabled && empire?.data != null && !empire.isRekt() && InstitutionSystem.HasFeature(empire, feature);

    // 王国(帝国成员照帝国核心)的制度特性，照制度文化(旧制犹存的照旧制，见 LegacyInstitutionSystem)
    private static bool Has(Kingdom kingdom, string feature)
    {
        if (!Rules.enabled || kingdom?.data == null) return false;
        Kingdom realm = kingdom.GetEmpire()?.CoreKingdom ?? kingdom;
        string culture = CultureService.GetInstitutionCulture(realm);
        return CultureService.IsValidCulture(culture) && InstitutionSystem.HasFeature(culture, feature);
    }

    #region 积弊、权臣、清议

    // 六弊每年的增减(见 MaladySystem.Grow)：正数多长、负数少长
    public static float MaladyDrift(Empire empire, string key)
    {
        if (!Rules.enabled || empire?.data == null) return 0f;
        float drift = 0f;
        switch (key)
        {
            case MaladySystem.Graft:
                if (Has(empire, CensorFeature)) drift -= Mathf.Max(0f, Rules.censor_graft);
                break;
            case MaladySystem.Factionalism:
                if (Has(empire, CensorFeature)) drift += Mathf.Max(0f, Rules.censor_faction);
                break;
            case MaladySystem.Bloat:
                if (Has(empire, BureausFeature)) drift += Mathf.Max(0f, Rules.bureaus_bloat);
                if (Has(empire, RotationFeature)) drift += Mathf.Max(0f, Rules.rotation_bloat);
                break;
            case MaladySystem.Military:
                if (Has(empire, RotationFeature)) drift += Mathf.Max(0f, Rules.rotation_military);
                break;
        }
        return drift;
    }

    // 权臣每月坐大多少(见 Empire.UpdatePowerfulMinister)：二府三司下成年皇帝亲政，相权分散，坐大慢下来；摄政、太后临朝照旧
    public static int MinisterGrowth(Empire empire, int monthlyChange, bool regency) =>
        monthlyChange <= 0 || regency || !Has(empire, BureausFeature) ? monthlyChange : Rules.MinisterGrowth(monthlyChange);

    // 清议每年回落到的中线(见 QingyiSystem.Yearly)
    public static float QingyiCenter(Empire empire) =>
        Has(empire, CensorFeature) ? Mathf.Clamp(Rules.censor_qingyi, 0f, 100f) : QingyiSystem.Neutral;

    #endregion

    #region 分路监司

    // 行政区称"路"(见 DynastyNaming.CircuitLu)
    public static bool Circuits(Empire empire) => Has(empire, CircuitFeature);

    // 各行政区与各城的腐败每年降几分(见 MaladySystem.Apply)
    public static float CircuitCorruptionRelief(Empire empire) =>
        Has(empire, CircuitFeature) ? Mathf.Max(0f, Rules.circuit_corruption) : 0f;

    #endregion

    #region 禁厢更戍

    public static float PalaceLoyalty(Empire empire) => Has(empire, RotationFeature) ? Rules.rotation_loyalty : 0f;

    // 更戍法：将不专兵，统领掌军多年不再算私兵化
    public static bool RotatesCommanders(Empire empire) => Rules.rotation_no_private_army && Has(empire, RotationFeature);

    // 以文驭武：武人一派独大使禁军跋扈的扣分乘这么多
    public static float PalaceUnrestFactor(Empire empire) =>
        Has(empire, RotationFeature) ? Mathf.Clamp01(Rules.rotation_unrest) : 1f;

    #endregion

    #region 殿试糊名

    // 开了科举以后世家靠恩荫、家学占官位的机会乘这么多(culture 为选官之制的制度文化，见 GentrySystem.Monopoly)
    public static float GentryMonopolyFactor(string culture) =>
        Rules.enabled && CultureService.IsValidCulture(culture) && InstitutionSystem.HasFeature(culture, SealedFeature)
            ? Mathf.Clamp01(Rules.sealed_gentry) : 1f;

    public static float FraudFactor(Empire empire) => Has(empire, SealedFeature) ? Mathf.Max(0f, Rules.sealed_fraud) : 1f;

    public static int ExamMandate(Empire empire) => Has(empire, SealedFeature) ? Rules.sealed_mandate : 0;

    #endregion

    #region 交子会子

    // 纸币归古代币制：有了央行、进了近代的归近代(见 MonetarySystem)
    public static bool PaperApplies(Empire empire) =>
        Has(empire, PaperFeature) && empire.CoreKingdom?.data != null && DynasticCycleSystem.Applies(empire) &&
        !ModernStability.IsModern(empire.CoreKingdom) && !MonetarySystem.HasCentralBank(empire);

    // 亏空时滥发会子：铸劣钱、滥发钞多进的钱乘这么多(见 CoinageSystem.Yearly)
    public static float PaperDebaseGain(Empire empire) => PaperApplies(empire) ? Mathf.Max(1f, Rules.paper_debase_gain) : 1f;

    // 滥发会子后钱法败坏到几成：本来从 before 败坏到 after
    public static float PaperDebase(Empire empire, float before, float after) =>
        PaperApplies(empire) ? Rules.PaperDebase(before, after) : after;

    // 每年(帝国例行检查，见 EmpireCraftEmpireBehCheckMandate；一年要来十来回，按核心上记的时间一年一次)：钞引之利
    public static void Yearly(Empire empire)
    {
        if (!PaperApplies(empire) || World.world == null) return;
        Kingdom core = empire.CoreKingdom;
        if (core.isRekt() || !TreasurySystem.Enabled(core)) return;
        var extra = core.GetOrCreate();
        double now = World.world.getCurWorldTime();
        if (extra.paper_money_at >= 0d && now >= extra.paper_money_at && Date.getYearsSince(extra.paper_money_at) < 1) return;
        bool first = extra.paper_money_at < 0d;
        extra.paper_money_at = now;
        // 头一回只记时间：刚施行那一年不算
        if (first) return;
        double gain = StateDebtSystem.AnnualStableIncome(core) * (double)Mathf.Max(0f, Rules.paper_income);
        if (gain >= 1d) core.AddMoney((int)Math.Min(int.MaxValue, gain), TreasuryCategory.PaperMoney);
    }

    #endregion

    #region 市舶司

    // 港口商路的关税税率(见 TradeRouteSystem.Earn)
    public static double MaritimeRate(Kingdom kingdom, double rate) =>
        rate > 0d && Has(kingdom, MaritimeFeature) ? Rules.MaritimeRate(rate) : rate;

    #endregion
}
