using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 子天下(用户 2026-12-22 定，朝鲜、越南、琉球用)：文化配置 setting.sub_tianxia 写主天下的标识(华夏写 Huaxia)。只是一项设定，
// 各条规矩接在现成的系统上：
//   · 本文化自成一个天下(彼此照常相争)，又算在主天下的势力范围里：主天下的统一战争、区域霸业不打它，它也不在主天下里问鼎
//     (见 UnificationSystem.Tally、SameRealm)；
//   · 不称帝：可以立朝廷(朝堂、科举、派系照常)，但君主称王、国号只称"某国"、后妃称王妃(各政体 OfficialType.csv 的 _<文化> 称谓)，
//     谋划写"立朝廷"；近代(StateModernization.IsModernPower)或成了主天下以外国家的从属，就改称帝国(用户选"成了外部势力的从属")，
//     此后不再改回、不再来朝；
//   · 主动称藩：主天下有共主、天下治世时，不论强弱，够得着的每年 TributeChance 来朝(见 TianxiaSystem.Tribute)，天下动荡时也不散；
//   · 宗主援救：称藩以后遭本天下以外的国家攻打，宗主正打着别的仗、兵力不如攻方也出兵(见 TributaryRelations.Protect)；
//   · 复国：亡于外敌时君臣投奔宗主，宗主打回旧城就交还复国(借流亡政府，见 ExileGovernmentSystem)。
// 法理台另能按地设(用户 2026-12-22 "法理台里面可以设置嘛""子天下需要能命名""给子天下设置多个帝国法理")：帝国法理记子天下名
// (EmpireCore.sub_tianxia_name)，同一天下里同名的几片连成一个子天下；都城在里面的国不论什么文化都照上面的规矩，主天下是这片所在的天下。
// 文化定的优先(朝鲜文化的国在哪都是华夏的子天下)
public static class SubTianxia
{
    public const float TributeChance = 0.5f;
    // 改称帝国以后的称谓键后缀(LvLing_empire_subtianxia_imperial = 帝国)；没有这个键的照华夏本来的称谓
    public const string ImperialSuffix = "_subtianxia_imperial";
    // 按地设的子天下、本文化没有专属称谓时的称王称谓(LvLing_empire_subtianxia = 国)
    public const string KingSuffix = "_subtianxia";

    // 这个文化从属的主天下标识(不是子天下为空)
    public static string MainOf(string culture) => CultureService.IsValidCulture(culture) ? culture.GetMainTianxiaId() : "";

    public static string MainOf(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return "";
        string main = MainOf(CultureService.GetRealmCulture(kingdom));
        if (main.Length > 0) return main;
        EmpireCore lead = MainLeadOf(SeatCore(kingdom));
        return lead == null ? "" : TianxiaSystem.TianxiaId(lead);
    }

    // 法理台设的子天下：这片帝国法理所在天下之首；没设、自己就是天下之首的为 null
    public static EmpireCore MainLeadOf(EmpireCore core)
    {
        if (core == null || string.IsNullOrEmpty(core.sub_tianxia_name)) return null;
        EmpireCore lead = TianxiaSystem.Lead(core);
        return lead != null && lead != core ? lead : null;
    }

    // 都城所在的帝国法理(临时子核心按它的母核心)
    private static EmpireCore SeatCore(Kingdom kingdom)
    {
        EmpireCore core = kingdom.capital?.GetEmpireCore();
        if (core != null && core.warlord_parent_core_id >= 0 && EmpireCoreManager.Get(core.warlord_parent_core_id) is EmpireCore parent) core = parent;
        return core;
    }

    // 同一天下里与这片同名的子天下各片(含自己)；没设为空
    public static List<EmpireCore> Fellows(EmpireCore core)
    {
        EmpireCore lead = MainLeadOf(core);
        if (lead == null) return new List<EmpireCore>();
        return TianxiaSystem.Members(lead).Where(member => member.sub_tianxia_name == core.sub_tianxia_name).ToList();
    }

    // 这个天下里已有的各个子天下名
    public static List<string> NamesIn(EmpireCore lead) =>
        TianxiaSystem.Members(lead).Where(member => MainLeadOf(member) == lead).Select(member => member.sub_tianxia_name).Distinct().ToList();

    // 法理台改了子天下以后：都城在这片的帝国国号后缀按新身份重取(见 Empire.GetBaseEmpireFullName)
    public static void Restyle(EmpireCore core)
    {
        if (core == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && !empire.IsArchived() && empire.CoreKingdom?.capital?.GetEmpireCore() == core)
                empire.data.empire_type_key = "";
    }

    public static bool Is(Kingdom kingdom) => MainOf(kingdom).Length > 0;

    // 这一国是 tianxia 这个主天下的子天下之国
    public static bool Under(Kingdom kingdom, string tianxia) => !string.IsNullOrEmpty(tianxia) && MainOf(kingdom) == tianxia;

    // 两国里有一国是另一国所在天下的子天下之国：统一战争里不算同一个天下(同一个子天下里的照常相争)
    public static bool Apart(Kingdom a, Kingdom b) => (Under(a, TianxiaOf(b)) || Under(b, TianxiaOf(a))) && Circle(a) != Circle(b);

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

    // 宗主为藩属出兵不论自己忙不忙、打不打得过：攻方是这个子天下以外的国家(子天下里自家相争照常规)
    public static bool Defends(Kingdom tributary, Kingdom lord, Kingdom attacker) =>
        lord != null && attacker?.data != null && !attacker.isRekt() && Suzerain(tributary) == lord && Circle(attacker) != Circle(tributary);

    // 同属一个圈子：文化定的按文化的天下，按地设的按"主天下+子天下名"，其余按文化的天下
    private static string Circle(Kingdom kingdom)
    {
        if (MainOf(CultureService.GetRealmCulture(kingdom)).Length == 0 && MainLeadOf(SeatCore(kingdom)) is EmpireCore lead)
            return TianxiaSystem.TianxiaId(lead) + "|" + SeatCore(kingdom).sub_tianxia_name;
        return TianxiaOf(kingdom);
    }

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
