using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 子天下(用户 2026-12-22 定，朝鲜、越南用)：文化配置 setting.sub_tianxia 写主天下的标识(华夏写 Huaxia)。只是一项设定，
// 各条规矩接在现成的系统上：
//   · 本文化自成一个天下(彼此照常相争)，又算在主天下的势力范围里：主天下的统一战争、区域霸业不打它，它也不在主天下里问鼎
//     (见 UnificationSystem.Tally、SameRealm)；
//   · 不称帝：可以立朝廷(朝堂、科举、派系照常)，但君主称王、国号只称"某国"、后妃称王妃(各政体 OfficialType.csv 的 _<文化> 称谓)，
//     谋划写"立朝廷"；近代(StateModernization.IsModernPower)或成了主天下以外国家的从属，就改称帝国(用户选"成了外部势力的从属")，
//     此后不再改回、不再来朝；
//   · 主动称藩：主天下有共主、天下治世时，不论强弱，够得着的每年 TributeChance 来朝(见 TianxiaSystem.Tribute)，天下动荡时也不散；
//   · 宗主援救：称藩以后遭本天下以外的国家攻打，宗主正打着别的仗、兵力不如攻方也出兵(见 TributaryRelations.Protect)；
//   · 复国：亡于外敌时君臣投奔宗主，宗主打回旧城就交还复国(借流亡政府，见 ExileGovernmentSystem)。
public static class SubTianxia
{
    public const float TributeChance = 0.5f;
    // 改称帝国以后的称谓键后缀(LvLing_empire_subtianxia_imperial = 帝国)；没有这个键的照华夏本来的称谓
    public const string ImperialSuffix = "_subtianxia_imperial";

    // 这个文化从属的主天下标识(不是子天下为空)
    public static string MainOf(string culture) => CultureService.IsValidCulture(culture) ? culture.GetMainTianxiaId() : "";

    public static string MainOf(Kingdom kingdom) =>
        kingdom?.data == null || kingdom.isRekt() ? "" : MainOf(CultureService.GetRealmCulture(kingdom));

    public static bool Is(Kingdom kingdom) => MainOf(kingdom).Length > 0;

    // 这一国是 tianxia 这个主天下的子天下之国
    public static bool Under(Kingdom kingdom, string tianxia) => !string.IsNullOrEmpty(tianxia) && MainOf(kingdom) == tianxia;

    // 两国里有一国是另一国所在天下的子天下之国：统一战争里不算同一个天下
    public static bool Apart(Kingdom a, Kingdom b) => Under(a, TianxiaOf(b)) || Under(b, TianxiaOf(a));

    private static string TianxiaOf(Kingdom kingdom) =>
        kingdom?.data == null || kingdom.isRekt() ? "" : CultureService.GetRealmCulture(kingdom).GetTianxiaId();

    // 称王：子天下之国(立了朝廷的按中央)，还没改称帝国
    public static bool StyledAsKing(Kingdom kingdom)
    {
        Kingdom core = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetEmpire()?.CoreKingdom ?? kingdom;
        return Is(core) && !core.GetOrCreate().sub_tianxia_imperial;
    }

    // 已改称帝国(称谓照华夏本来的，见 DynastyNaming.CultureVariant)
    public static bool Imperial(Kingdom kingdom)
    {
        Kingdom core = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetEmpire()?.CoreKingdom ?? kingdom;
        return Is(core) && core.GetOrCreate().sub_tianxia_imperial;
    }

    // 子天下的朝廷可以受主天下之国册封、称藩(见 JapanCourt.MaySubmit)
    public static bool MaySubmit(Kingdom court, Empire suzerain)
    {
        Kingdom lord = suzerain?.CoreKingdom;
        return lord?.data != null && court?.data != null && lord != court && court.IsEmpire() && StyledAsKing(court) &&
               Under(court, TianxiaOf(lord));
    }

    // 宗主：这一国称藩的主天下之国(帝国按中央)；不是子天下之国、没称藩、宗主不是主天下的为 null
    public static Kingdom Suzerain(Kingdom kingdom)
    {
        if (!Is(kingdom)) return null;
        Kingdom lord = kingdom.GetTakenAllianceEmpire()?.CoreKingdom;
        return lord?.data != null && !lord.isRekt() && Under(kingdom, TianxiaOf(lord)) ? lord : null;
    }

    // 宗主为藩属出兵不论自己忙不忙、打不打得过：攻方是本天下以外的国家(本天下里自家相争照常规)
    public static bool Defends(Kingdom tributary, Kingdom lord, Kingdom attacker) =>
        lord != null && attacker?.data != null && Suzerain(tributary) == lord && TianxiaOf(attacker) != TianxiaOf(tributary);

    // 王国 AI 每月一查(见 EmpireCraftKingdomBehCheckPlots)：子天下的朝廷进了近代，或成了主天下以外国家的从属，就改称帝国
    public static void Monthly(Kingdom kingdom)
    {
        if (!StyledAsKing(kingdom) || !kingdom.IsEmpire()) return;
        Kingdom outsider = OutsideLord(kingdom);
        if (outsider == null && !StateModernization.IsModernPower(kingdom)) return;
        Empire empire = kingdom.GetEmpire();
        if (empire?.data == null) return;
        string before = empire.GetEmpireFullName();
        kingdom.GetOrCreate().sub_tianxia_imperial = true;
        // 国号后缀按帝国重取(见 Empire.GetBaseEmpireFullName)
        empire.data.empire_type_key = "";
        if (Suzerain(kingdom) != null) kingdom.RemoveTakenAlliance();
        string key = outsider != null ? "sub_tianxia_forced_empire_history" : "sub_tianxia_modern_empire_history";
        EventRecorder.Record(empire, string.Format(LM.Get(key), before, empire.GetEmpireFullName(), outsider?.GetKingdomName() ?? ""));
    }

    // 主天下以外的上家：封建附庸的领主、朝贡的宗主、傀儡的主国、殖民地的宗主国(同一主天下的不算)
    private static Kingdom OutsideLord(Kingdom kingdom)
    {
        Kingdom lord = FeudalVassalService.GetOverlord(kingdom) ?? kingdom.GetTakenAllianceEmpire()?.CoreKingdom ??
                       PuppetStateSystem.Master(kingdom) ?? ColonySystem.MetropoleOf(kingdom);
        if (lord?.data == null || lord.isRekt() || lord == kingdom) return null;
        string main = MainOf(kingdom);
        return TianxiaOf(lord) == main || MainOf(lord) == main ? null : lord;
    }
}
