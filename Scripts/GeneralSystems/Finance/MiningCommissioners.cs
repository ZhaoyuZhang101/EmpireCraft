using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 矿监税使(用户 2026-12-22 "继续做剩下几条末年设定"，派法选"阉党奏议")：
//   · 阉党奏请派矿监税使(见 TempFac_派矿监税使)：内帑紧(君主的私财不到国库几个月的进项)才议；准了，宦官分赴直辖有矿、
//     有市的几座城，管若干年，每月从城库里拿一份进内帑(内帑账上记"矿税"，见 PrivyPurse)；
//   · 派去的城安定下降，商人怨望年年涨；每城每年有几成罢市、打死税监(商人怨望满了更容易)：税监离了那城，
//     那城一两年里商税、工税收不上来几成(见 LateDynasty.TaxFactor)，不起事立国；
//   · 外朝奏请撤回(见 TempFac_撤矿监税使)；到期自撤。
// 算法的数在 LateDynastyRules.json 的 mines 一节
public static class MiningCommissioners
{
    private const string Tag = "[EmpireCraft][矿监]";
    public const string PurseSource = "mines";
    private static LateDynastyRules.MineRules Rules => LateDynastyRules.Config.mines;

    // 派着税监的城(读档、换世界后照各帝国的记录重建)
    private static readonly HashSet<long> Envoys = new();
    private static MapBox _world;
    private static double _at = -1d;

    public static void ResetWorldState()
    {
        Envoys.Clear();
        _world = null;
        _at = -1d;
    }

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    private static double Now => World.world.getCurWorldTime();

    private static void EnsureWorld()
    {
        if (ReferenceEquals(_world, World.world)) return;
        _world = World.world;
        _at = -1d;
        Rebuild();
    }

    private static void Rebuild()
    {
        Envoys.Clear();
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (Active(empire))
                foreach (long id in empire.data.mine_envoy_cities)
                    Envoys.Add(id);
    }

    #region 对外

    public static bool Active(Empire empire) =>
        empire?.data != null && !empire.isRekt() && empire.data.mine_envoy_cities is { Count: > 0 } &&
        empire.data.mine_envoys_until >= 0d && World.world != null && Now < empire.data.mine_envoys_until;

    // 城里派着税监
    public static bool HasEnvoy(City city)
    {
        if (!Rules.enabled || !Alive(city) || World.world == null) return false;
        EnsureWorld();
        return Envoys.Contains(city.data.id);
    }

    // 安定度另扣(见 LateDynasty.StabilityLoss)
    public static float StabilityLoss(City city) => HasEnvoy(city) ? Rules.stability : 0f;

    // 罢市之城的商税、工税(见 LateDynasty.TaxFactor)
    public static float TaxFactor(City city, TreasuryCategory category)
    {
        if (!Rules.enabled || category is not (TreasuryCategory.CommercialTax or TreasuryCategory.IndustrialTax) || !Alive(city))
            return 1f;
        double until = city.GetOrCreate().mine_strike_until;
        return until >= 0d && World.world != null && Now < until ? 1f - Rules.strike_loss : 1f;
    }

    // 内帑紧：君主的私财不到国库几个月的进项
    public static bool Tight(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null) return false;
        PersonView ruler = core.RulerPerson();
        if (!ruler.Alive) return false;
        TreasuryReport report = TreasurySystem.Report(core);
        float monthly = report == null ? 0f : Math.Max(0L, report.income + report.transfer_in) / (float)Math.Max(1, report.months);
        return Rules.Tight(ruler.Money, monthly);
    }

    // 朝堂议题的紧迫度(见 LateDynasty.Urgency)
    public static float DispatchUrgency(Empire empire) =>
        Rules.enabled && DynasticCycleSystem.Applies(empire) && !Active(empire) && Tight(empire) && Candidates(empire).Count > 0
            ? 8f + (RulerQualitySystem.Indulgent(empire.EmperorPerson) ? 6f : 0f) : 0f;

    public static float RecallUrgency(Empire empire) => Active(empire) ? 6f + empire.data.mine_envoy_cities.Count : 0f;

    // 有矿、有市的直辖之城：有矿的在前，再按港口、人口
    public static List<City> Candidates(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.cities == null) return new List<City>();
        return core.cities.Where(Alive).Select(city => (city, score: Score(city))).Where(pair => pair.score > 0f)
            .OrderByDescending(pair => pair.score).ThenByDescending(pair => CityPopulationSystem.GetBackgroundTotal(pair.city))
            .Take(Math.Max(1, Rules.cities)).Select(pair => pair.city).ToList();
    }

    private static float Score(City city)
    {
        float score = 0f;
        foreach ((string id, _, _, float chance) in MineralResourceSystem.Minerals)
            if (MineralResourceSystem.HasDeposit(city, id, chance))
            {
                score += 2f;
                break;
            }
        if (NavySystem.IsPort(city)) score += 1f;
        if (city == city.kingdom?.capital || CityPopulationSystem.GetBackgroundTotal(city) >= 3000f) score += 1f;
        return score;
    }

    #endregion

    #region 派与撤

    // 派(见 TempFac_派矿监税使)：返回结果的一句话
    public static string Dispatch(Empire empire, PersonView proposer)
    {
        List<City> cities = Candidates(empire);
        if (!Rules.enabled || cities.Count == 0) return LM.Get("claim_outcome_派矿监税使_none");
        EnsureWorld();
        empire.data.mine_envoy_cities = cities.Select(city => city.data.id).ToList();
        empire.data.mine_envoys_until = Now + Rules.years * YearlyStagger.YearSeconds;
        foreach (City city in cities) Envoys.Add(city.data.id);
        string names = string.Join(LM.Get("list_separator"), cities.Take(4).Select(city => city.GetCityName()));
        string who = proposer.Alive ? proposer.Name : LM.Get("mine_envoy_eunuchs");
        Note(empire, string.Format(LM.Get("mine_envoy_dispatched_history"), who, names, cities.Count), proposer);
        return string.Format(LM.Get("claim_outcome_派矿监税使_done"), names, cities.Count);
    }

    // 撤(见 TempFac_撤矿监税使)
    public static string Recall(Empire empire)
    {
        if (!Active(empire)) return LM.Get("claim_outcome_撤矿监税使_none");
        int count = empire.data.mine_envoy_cities.Count;
        Clear(empire);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Merchant, -Rules.recall_relief);
        Note(empire, string.Format(LM.Get("mine_envoy_recalled_history"), count), default);
        return string.Format(LM.Get("claim_outcome_撤矿监税使_done"), count);
    }

    private static void Clear(Empire empire)
    {
        if (empire.data.mine_envoy_cities != null)
            foreach (long id in empire.data.mine_envoy_cities)
                Envoys.Remove(id);
        empire.data.mine_envoy_cities = null;
        empire.data.mine_envoys_until = -1d;
    }

    #endregion

    #region 每月

    public static void Tick()
    {
        if (!Rules.enabled || World.world?.cities?.list == null || ModClass.EMPIRE_MANAGER == null) return;
        EnsureWorld();
        double now = Now;
        if (_at >= 0d && now >= _at && Date.getMonthsSince(_at) < 1) return;
        _at = now;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data?.mine_envoy_cities == null) continue;
            try
            {
                Month(empire, now);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} {empire.GetEmpireName()} 月结失败: {exception.Message}");
            }
        }
    }

    private static void Month(Empire empire, double now)
    {
        if (empire.isRekt() || now >= empire.data.mine_envoys_until || empire.CoreKingdom?.data == null)
        {
            if (!empire.isRekt() && empire.data.mine_envoy_cities.Count > 0)
                Note(empire, string.Format(LM.Get("mine_envoy_expired_history"), empire.data.mine_envoy_cities.Count), default);
            Clear(empire);
            return;
        }
        Kingdom core = empire.CoreKingdom;
        PersonView ruler = core.RulerPerson();
        float grievance = MerchantGrievance(empire);
        int taken = 0;
        var gone = new List<long>();
        foreach (long id in empire.data.mine_envoy_cities)
        {
            City city = World.world.cities.get(id);
            // 城丢了、不再直辖，税监跟着撤
            if (!Alive(city) || city.kingdom != core)
            {
                gone.Add(id);
                continue;
            }
            int take = Rules.Take(city.GetMoney());
            if (take > 0 && ruler.Alive)
            {
                city.SubMoney(take, TreasuryCategory.Palace);
                ruler.AddMoney(take);
                taken += take;
            }
            if (UnityEngine.Random.value < Rules.MonthlyRiot(grievance))
            {
                gone.Add(id);
                city.GetOrCreate().mine_strike_until = now + Rules.strike_years * YearlyStagger.YearSeconds;
                Note(empire, string.Format(LM.Get("mine_envoy_riot_history"), city.GetCityName()), default, core);
            }
        }
        if (taken > 0) PrivyPurse.Note(core, PurseSource, taken);
        foreach (long id in gone)
        {
            empire.data.mine_envoy_cities.Remove(id);
            Envoys.Remove(id);
        }
        int left = empire.data.mine_envoy_cities.Count;
        if (left == 0)
        {
            Clear(empire);
            return;
        }
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Merchant, Rules.grievance * left / 12f);
    }

    private static float MerchantGrievance(Empire empire)
    {
        Dictionary<SocialClass, float> grievances = empire.data.institution_state?.class_grievances;
        return grievances != null && grievances.TryGetValue(SocialClass.Merchant, out float value) ? value : 0f;
    }

    #endregion

    private static void Note(Empire empire, string text, PersonView person, Kingdom kingdom = null)
    {
        kingdom ??= empire.CoreKingdom;
        EventRecorder.Record(empire, text, person, kingdom);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"{Tag} {text}");
    }
}
