using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 游牧得了中原，钱从哪来(用户 2027-01-02 "入主后可以直接抄世家的家，因为没有联姻没有顾忌"
// "也可以直接劫掠抢了后聚集在他们的统治中心")：
//   · 破城掠归：攻下定居之国的城，金帛、存粮、百姓工匠掳走一部分，聚到大汗的都城(成数同劫掠之战，见 NomadRaidSystem.Haul)；
//     金帛一份归都城、一份归国库。朝廷正在安抚属地的约束军纪，不抢；已入主的每抢一城，属地正统降一点；
//   · 抄世家：入主的朝廷缺钱，每几年有机会抄一家郡望在属地的世家，挑最富的。与皇家结过亲的、赐过国姓的下不去手，先师之后历代优礼也不动——
//     所以越往后联姻越多，能抄的越少。抄来的钱先抵安抚欠着的那几成(见 SteppeContest.Govern)。
//     从俗的朝廷倚重世家，少抄；暴君多抄。世家记抄没之恨，田主贵人怨、农民喜。
//   · 怎么抄看治理路线(用户 2027-01-02 "参考清朝入关是怎么做的""还有元朝")：
//     分治的照元朝——一入主就借查账"理算钱粮"抄富户，谁富抄谁；
//     兼用的、编旗的照清朝——入关先减赋开科收人心(头一回必安抚，见 Govern)，站稳 purge_calm 年以后才以"积欠钱粮"为名办士绅，离心的先办。
public static partial class SteppeContest
{
    // 破城易主时(城还在原主手里)
    public static void OnCityTaken(City city, Kingdom taker, Kingdom former)
    {
        if (!Alive(taker) || former?.data == null || city?.data == null) return;
        Kingdom khan = Core(taker), foe = Core(former);
        City court = khan?.capital;
        if (!Alive(khan) || khan == foe || court?.data == null || court.isRekt() || court == city || !NomadRaidSystem.IsNomad(khan) ||
            NomadRaidSystem.IsNomad(foe) || CompositeEmpireService.FixedCourt(khan)) return;
        string culture = CultureService.GetMainCulture(city, initialize: false);
        if (!CultureService.IsValidCulture(culture) || CompositeEmpireService.IsNomadicCulture(culture)) return;
        Empire empire = khan.GetEmpire();
        // 几年内掠过的没剩什么，反复易手的城不再掠
        if (Soothing(empire) || YearsSince(city.GetOrCreate().steppe_plundered_at) < Rules.plunder_years) return;
        try
        {
            (int money, int food, float people) = NomadRaidSystem.Haul(city, former, khan, Rules.plunder_share);
            city.GetOrCreate().steppe_plundered_at = World.world.getCurWorldTime();
            if (money <= 0 && food <= 0 && people < 1f) return;
            int kept = (int)(money * Rules.plunder_court);
            if (kept > 0) court.AddMoney(kept, TreasuryCategory.Tribute);
            if (money > kept) khan.AddMoney(money - kept, TreasuryCategory.Tribute);
            if (Seated(empire) || BannerSystem.Practices(empire)) empire.data.central_plains_legitimacy = Clamp100(empire.data.central_plains_legitimacy - Rules.plunder_central);
            TranslateHelper.LogEventOnly(string.Format(LM.Get("steppe_plunder_log"), khan.GetKingdomName(), city.GetCityName(), money, food,
                UnityEngine.Mathf.RoundToInt(people), court.GetCityName()), khan);
            LogService.LogInfo($"{LogTag} 掠归：{khan.GetKingdomName()} 破{former.GetKingdomName()}的{city.GetCityName()}，金帛{money} 粮{food} 人口{people:0} 聚到{court.GetCityName()}");
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{LogTag} {khan.GetKingdomName()} 掠归{city.data.name}结算失败: {exception.Message}");
        }
    }

    // 眼下拿的主意是安抚
    private static bool Soothing(Empire empire) => Seated(empire) && empire.data.steppe_govern == Soothe &&
                                                  YearsSince(empire.data.steppe_govern_at) < Rules.govern_years;

    // 抄一家世家；返回入库的钱(没抄为 0)
    private static void Purge(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        EmpireData data = empire.data;
        bool banner = BannerSystem.Practices(empire);
        if (!banner && !Governs(empire)) return;
        if (data.steppe_entered_at < 0d && !banner) data.steppe_entered_at = World.world.getCurWorldTime();
        if (!core.HasRulerPerson() || !TreasurySystem.Enabled(core) || YearsSince(data.steppe_purge_at) < Rules.purge_years) return;
        int route = CompositeEmpireService.GetRoute(empire);
        bool joint = banner || route == CompositeEmpireService.RouteJoint;
        double entered = banner ? core.GetOrCreate().banner_entered_at : data.steppe_entered_at;
        if (entered < 0d || joint && YearsSince(entered) < Rules.purge_calm) return;
        // 手头宽裕的不动世家
        if (StateSettlementSystem.DiscretionaryFunds(core) >= Rules.SoothePrice(StateDebtSystem.AnnualStableIncome(core))) return;
        float chance = Rules.PurgeChance(route, core.RulerPerson().HasTrait(RulerQualitySystem.Tyrant));
        if (UnityEngine.Random.value >= chance) return;
        List<SpecificClan> houses = GentrySystem.Of(empire).Where(clan => Governed(GentrySystem.Seat(clan))).ToList();
        SpecificClan target = houses.Where(clan => !GentrySystem.KinTied(clan, empire) && !GentrySystem.OfSage(clan))
            .OrderByDescending(clan => joint && GentrySystem.Stance(clan, CompanyRealm.Of(empire)) < 0).ThenBy(clan => GentrySystem.Seizures(clan, empire)).ThenByDescending(clan => clan.gentry_purse).ThenByDescending(clan => clan.gentry_kin).FirstOrDefault();
        if (target == null)
        {
            if (houses.Count > 0) LogService.LogInfo($"{LogTag} 抄家：{empire.GetEmpireName()} 属地{houses.Count}家世家都沾亲或受优礼，无从下手");
            return;
        }
        data.steppe_purge_at = World.world.getCurWorldTime();
        string house = GentrySystem.JunWang(target);
        int money = GentrySystem.SeizeHouse(target, empire);
        if (money > 0) core.AddMoney(money, TreasuryCategory.RecoveredFunds);
        data.central_plains_legitimacy = Clamp100(data.central_plains_legitimacy - Rules.purge_central);
        Chronicle(string.Format(LM.Get(joint ? "steppe_purge_arrears_history" : route == CompositeEmpireService.RouteDual ? "steppe_purge_audit_history" : "steppe_purge_history"), empire.GetEmpireName(), house, money), core);
        LogService.LogInfo($"{LogTag} 抄家：{empire.GetEmpireName()} {(joint ? "追积欠" : route == CompositeEmpireService.RouteDual ? "理算" : "")}抄没{house}，得钱{money}(属地世家{houses.Count}家，沾亲的{houses.Count(clan => GentrySystem.KinTied(clan, empire))}家)");
        PayDue(empire, money);
    }

    // 安抚欠着的那几成：有钱就接着补，funds 是这一回拿得出的钱；补足为止
    private static void PayDue(Empire empire, int funds)
    {
        EmpireData data = empire.data;
        if (funds <= 0 || !Soothing(empire) || data.steppe_govern_share >= 1f) return;
        Kingdom core = empire.CoreKingdom;
        int price = Rules.SoothePrice(StateDebtSystem.AnnualStableIncome(core));
        int spent = Math.Min(funds, Rules.SootheDue(price, data.steppe_govern_share));
        if (spent <= 0) return;
        core.SubMoney(spent, TreasuryCategory.Tribute);
        Credit(empire, Rules.SootheShare(price, spent), $"再付{spent}");
    }

    // 安抚没付足的，属地之城减赋：税率乘多少(见 PopulationEconomySystem.PayTaxes)。仗打得国库见底也减得起，少收的抵进成数
    public static float TaxFactor(City city)
    {
        EmpireData data = city?.kingdom?.GetEmpire()?.data;
        return data != null && data.steppe_govern == Soothe && data.steppe_govern_share < 1f && Soothing(city.kingdom.GetEmpire()) && Governed(city)
            ? 1f - Rules.relief_rate : 1f;
    }

    // 这座城这回照减了的税率收上来 collected，少收的记账
    public static void NoteRelief(City city, float factor, long collected)
    {
        if (factor < 1f && factor > 0f && collected > 0L && city?.kingdom?.GetEmpire()?.data is { } data)
            data.steppe_relief += collected * (1f / factor - 1f);
    }

    // 每年把减掉的赋税折成成数
    private static void CreditRelief(Empire empire)
    {
        float relief = empire.data.steppe_relief;
        empire.data.steppe_relief = 0f;
        if (relief < 1f || !Soothing(empire) || empire.data.steppe_govern_share >= 1f) return;
        Credit(empire, Rules.SootheShare(Rules.SoothePrice(StateDebtSystem.AnnualStableIncome(empire.CoreKingdom)), (int)relief), $"减赋{relief:0}");
    }

    private static void Credit(Empire empire, float share, string how)
    {
        EmpireData data = empire.data;
        float before = data.steppe_govern_share, after = Math.Min(1f, before + share);
        data.steppe_govern_share = after;
        ApplyGovern(empire, before, after);
        if (before <= 0f) NoteSoothe(empire);
        LogService.LogInfo($"{LogTag} 补安抚：{empire.GetEmpireName()} {how}，钱给到{after:P0} 属地正统{data.central_plains_legitimacy}");
    }

    // 安抚给到 before 成变为 after 成，两边的正统、天命补上差额(分几回付的合起来同一回付清)
    private static void ApplyGovern(Empire empire, float before, float after)
    {
        int Step(int full) => UnityEngine.Mathf.RoundToInt(after * full) - UnityEngine.Mathf.RoundToInt(before * full);
        EmpireData data = empire.data;
        data.central_plains_legitimacy = Clamp100(data.central_plains_legitimacy + Step(Rules.govern_central));
        data.ruling_tradition_legitimacy = Clamp100(data.ruling_tradition_legitimacy - Step(Rules.govern_ruling));
        if (Step(Rules.govern_mandate) is not 0 and int mandate) empire.AddMandate(mandate);
    }

    private static void NoteSoothe(Empire empire)
    {
        string culture = CompositeEmpireService.GetInstitutionalCulture(empire);
        Chronicle(string.Format(LM.Get(CultureDoctrines.IsHuaxia(culture) ? "steppe_govern_soothe_history" : "steppe_govern_soothe_other_history"),
            empire.GetEmpireName(), culture.GetCultureTranslate()), empire.CoreKingdom);
    }
}
