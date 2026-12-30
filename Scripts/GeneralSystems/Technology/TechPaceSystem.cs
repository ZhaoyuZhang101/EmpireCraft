using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 科技的节奏与历史关口(规则见 TechPaceRules，数在 TechTree.json 的 pace)：
//   · 费用有上限(领头的几年一项)，也有最短年数；每个时代至少待够年数，下一时代的节点科技才能研成；
//   · 科学方法跟着学问积累走(文艺复兴、大学、印刷、著书)，工业化跟着工场积累，电气跟着工厂铺开；这些科技不占研究位；
//     没有文艺复兴的文化慢慢也攒得满，接触的文化已经掌握的直接学得来；
//   · 科学革命、工业革命、电气革命各记一笔世界日志与国史，学者偶有发现，推进一项在望的科技。
public static class TechPaceSystem
{
    // 本文化各城文风的平均(0~1)，见 RenaissanceSystem
    public static Func<string, float> Humanism = RenaissanceSystem.Humanism;

    private sealed class Pace
    {
        public double At;
        public int Known;
        public float Unit;
    }

    private static readonly Dictionary<string, Pace> Paces = new(StringComparer.Ordinal);
    private static double _leaderAt = -1d;
    private static float _leader;

    public static TechPaceConfig Rules => TechnologySystem.Config.pace;
    private static double Now => World.world?.getCurWorldTime() ?? 0d;
    private static bool Free(string culture) => !Rules.enabled || culture == TransmigrantSystem.Culture;

    public static void ResetWorldState()
    {
        Paces.Clear();
        _leaderAt = -1d;
        _leader = 0f;
    }

    public static void Forget(string culture) => Paces.Remove(culture ?? "");

    #region 费用与年限

    public static float CostCap(string culture, TechNodeConfig tech)
    {
        TechPaceConfig rules = Rules;
        if (!rules.enabled || string.IsNullOrEmpty(culture)) return float.MaxValue;
        // 剧本世界的近代科技另有按年代走的上限(见 TechnologySystem.CalendarCostCap)
        if (TechnologySystem.CalendarActive && tech.tier >= TechnologySystem.Config.research.pace_from_tier) return float.MaxValue;
        CultureTechState state = TechnologySystem.GetState(culture);
        float points = state.pace_points > 0f ? state.pace_points : state.last_yearly_points;
        if (points <= 0f) return float.MaxValue;
        double now = Now;
        if (!Paces.TryGetValue(culture, out Pace pace) || pace.Known != state.researched_techs.Count || Math.Abs(now - pace.At) >= HelperFunc.WorldPace.YearSeconds)
        {
            Paces[culture] = pace = new Pace { At = now, Known = state.researched_techs.Count };
            pace.Unit = TechPaceRules.YearUnit(rules, points, Leader(now), TechnologySystem.GetResearchSlots(culture), state.city_count, state.learning);
        }
        return pace.Unit * TechPaceRules.At(rules.years_per_tech, tech.tier, 5f) / TechPaceRules.Speed(rules, tech.branch, tech.tier, state.humanism, state.factories);
    }

    // 眼下还在结算的文化里产出最高的(亡了的文化留着旧数，不算)
    private static float Leader(double now)
    {
        if (_leaderAt >= 0d && Math.Abs(now - _leaderAt) < HelperFunc.WorldPace.YearSeconds) return _leader;
        _leaderAt = now;
        _leader = 0f;
        foreach (CultureTechState state in TechnologySystem.States)
            if (state.pace_at >= 0d && now - state.pace_at < 3d * HelperFunc.WorldPace.YearSeconds) _leader = Math.Max(_leader, state.pace_points);
        return _leader;
    }

    public static float YearLimit(string culture, TechNodeConfig tech, float cost) =>
        Free(culture) ? float.MaxValue : TechPaceRules.YearLimit(Rules, tech.tier, cost);

    // 照眼下的产出还要几年；-1 = 说不准
    public static int YearsLeft(string culture, TechNodeConfig tech)
    {
        CultureTechState state = TechnologySystem.GetState(culture);
        float cost = TechnologySystem.GetCost(culture, tech), left = Math.Max(0f, cost - TechnologySystem.GetProgress(culture, tech.id));
        if (state.last_yearly_points <= 0.01f) return -1;
        float yearly = Math.Min(state.last_yearly_points * Math.Max(0.01f, CommodityMarketSystem.ResearchFactor(culture, tech.id)), YearLimit(culture, tech, cost));
        int years = Math.Max(1, Mathf.CeilToInt(left / yearly));
        // 关键科技还要看时代停留与积累
        years = Math.Max(years, StayLeft(culture, tech, out _, out _, out _, out _));
        if (!GateShut(culture, tech, out string kind)) return years;
        return state.lore_step <= 0f ? -1 : Math.Max(years, Mathf.CeilToInt((1f - Gathered(state, kind)) / state.lore_step));
    }

    #endregion

    #region 时代停留与历史关口

    private static int NodeEra(string techId)
    {
        foreach (TechEraConfig era in TechnologySystem.Config.eras)
            if (era.node != null && era.node.Contains(techId)) return era.tier;
        return 0;
    }

    // 隔着一个时代的节点科技：先进了中间那个时代再说，不然一进去就连跳两级。只有这种才锁着
    private static int EraFirst(string culture, TechNodeConfig tech)
    {
        if (Free(culture) || TechnologySystem.CalendarActive) return 0;
        int node = NodeEra(tech.id), era = TechnologySystem.GetEraTier(culture);
        if (node <= era + 1 || era < 1) return 0;
        int first = TechnologySystem.Config.eras.Where(item => item.tier > era).Min(item => item.tier);
        return first < node ? first : 0;
    }

    // 下一时代的节点科技：本时代还要待几年；剧本世界的时代由年代定，不另设停留
    private static int StayLeft(string culture, TechNodeConfig tech, out int era, out float elapsed, out bool follows, out float share)
    {
        era = 0;
        elapsed = 0f;
        follows = false;
        share = 1f;
        if (Free(culture) || TechnologySystem.CalendarActive) return 0;
        int node = NodeEra(tech.id);
        if (node == 0) return 0;
        era = TechnologySystem.GetEraTier(culture);
        if (node <= era || era < 1) return 0;
        CultureTechState state = TechnologySystem.GetState(culture);
        elapsed = Math.Max(0f, (float)((Now - EraAt(state, era)) / HelperFunc.WorldPace.YearSeconds));
        follows = TechnologySystem.IsKnownElsewhere(culture, tech.id);
        share = TechPaceRules.Share(Rules, state.pace_points, Leader(Now));
        return TechPaceRules.StayLeft(Rules, era, elapsed, follows, share);
    }

    // 进本时代是哪年：旧档没记的照节点科技的获得时间
    private static double EraAt(CultureTechState state, int era)
    {
        if (state.era_at >= 0d) return state.era_at;
        double at = double.MaxValue;
        foreach (string node in TechnologySystem.Config.eras.Where(item => item.tier == era).SelectMany(item => item.node ?? new List<string>()))
            if (state.timestamps.TryGetValue("tech:" + node, out double when)) at = Math.Min(at, when);
        return state.era_at = at == double.MaxValue ? 0d : at;
    }

    public static void EnterEra(CultureTechState state) => state.era_at = Now;

    private static float Gathered(CultureTechState state, string kind) => kind switch
    {
        TechPaceRules.Science => state.science_lore,
        TechPaceRules.Industry => state.industry_lore,
        TechPaceRules.Machinery => state.machinery_lore,
        _ => 1f
    };

    private static bool GateShut(string culture, TechNodeConfig tech, out string kind) =>
        Rules.gates.TryGetValue(tech.id, out kind) && !Free(culture) && Gathered(TechnologySystem.GetState(culture), kind) < 1f &&
        !TechnologySystem.IsKnownElsewhere(culture, tech.id);

    public static bool Blocks(string culture, TechNodeConfig tech) =>
        TechnologySystem.IsEnabled && tech != null && EraFirst(culture, tech) > 0;

    // 进度至多走到几成(1 = 不受限)。关键科技不锁着，从能研究起就一直在研，跟着时代停留与积累慢慢走：
    // 锁着的话别的早研完了，一个时代空等几百年
    public static float Ceiling(string culture, TechNodeConfig tech)
    {
        if (!TechnologySystem.IsEnabled || tech == null || NodeEra(tech.id) == 0 && !Rules.gates.ContainsKey(tech.id)) return 1f;
        float lore = GateShut(culture, tech, out string kind) ? Gathered(TechnologySystem.GetState(culture), kind) : 1f;
        int left = StayLeft(culture, tech, out int era, out float elapsed, out bool follows, out float share);
        return left <= 0 && lore >= 1f ? 1f : TechPaceRules.Ceiling(Rules, era, left <= 0 ? float.MaxValue : elapsed, follows, share, lore);
    }

    public static bool Held(string culture, TechNodeConfig tech) => Ceiling(culture, tech) < 1f;

    // 卡在哪：写明差多少
    public static IEnumerable<string> Reasons(string culture, TechNodeConfig tech)
    {
        if (!TechnologySystem.IsEnabled || TechnologySystem.HasTech(culture, tech.id)) yield break;
        int first = EraFirst(culture, tech), stay = first > 0 ? 0 : StayLeft(culture, tech, out _, out _, out _, out _);
        if (first > 0) yield return string.Format(LM.Get("tech_pace_order"), TechnologySystem.EraName(first));
        if (stay > 0) yield return string.Format(LM.Get("tech_pace_stay"), stay);
        if (GateShut(culture, tech, out string kind))
            yield return string.Format(LM.Get("tech_gate_" + kind), Mathf.FloorToInt(Mathf.Clamp01(Gathered(TechnologySystem.GetState(culture), kind)) * 100f));
    }

    // 前置都齐却没动静：超出时代、岁末了结、等研究位、经费不足
    public static string Note(string culture, TechNodeConfig tech)
    {
        if (TechnologySystem.HasTech(culture, tech.id)) return null;
        if (TechnologySystem.BeyondEra(culture, tech))
            return string.Format(LM.Get("tech_note_beyond"), TechnologySystem.Config.research.beyond_era_cost_multiplier.ToString("0.#"));
        if (!TechnologySystem.ArePrerequisitesMet(culture, tech)) return null;
        if (TechnologySystem.IsFull(culture, tech)) return LM.Get("tech_note_full");
        CultureTechState state = TechnologySystem.GetState(culture);
        if (!state.current_techs.Contains(tech.id)) return state.auto_research ? LM.Get("tech_note_queue") : null;
        return state.last_unfunded > Math.Max(1f, state.last_yearly_points * 0.1f) ? LM.Get("tech_note_unfunded") : null;
    }

    #endregion

    #region 每年

    // 每年算完研究点以后：平滑产出、记学风与文风、攒三种积累，再看有没有发现
    public static void Yearly(string culture, List<City> cities, CultureTechState state, Dictionary<string, float> income)
    {
        TechPaceConfig rules = Rules;
        state.pace_points = TechPaceRules.Smooth(rules, state.pace_points, state.last_yearly_points);
        state.pace_at = Now;
        float studied = 0f;
        foreach (string source in new[] { "schools", "books_written", "books_read" }) studied += income.TryGetValue(source, out float value) ? value : 0f;
        state.learning = Mathf.Lerp(state.learning, TechPaceRules.Learning(rules, studied, cities.Count), 0.2f);
        int era = TechnologySystem.GetEraTier(culture);
        // 文艺复兴的推力从火药时代算起，免得中古一开头就奔着科学革命去
        state.humanism = era >= 6 ? Mathf.Clamp01(Humanism?.Invoke(culture) ?? 0f) : 0f;
        state.factories = era >= 7 && cities.Count > 0 ? Mathf.Clamp01(cities.Average(IndustrializationSystem.City)) : 0f;
        bool Has(string tech) => TechnologySystem.HasTech(culture, tech);
        float rush = 1f;
        if (TechnologySystem.CalendarActive && TechnologySystem.CalendarMaxTier() > era) rush = rules.calendar_rush;
        float science = state.science_lore, industry = state.industry_lore, machinery = state.machinery_lore;
        if (era >= 5)
            state.science_lore = Mathf.Clamp01(state.science_lore + rush * TechPaceRules.ScienceStep(rules, state.learning, state.humanism,
                Has("printing") || Has("movable_type"), state.known_books?.Count ?? 0, Has("ocean_navigation")));
        if (Has("scientific_method"))
            state.industry_lore = Mathf.Clamp01(state.industry_lore + rush * TechPaceRules.IndustryStep(rules,
                InstitutionSystem.GetFeature(culture, InstitutionFeatures.UrbanProductionStage) >= 2f, TechnologySystem.HasMaterial(culture, "coal"), Has("banking"), Has("ocean_navigation")));
        if (era >= 7) state.machinery_lore = Mathf.Clamp01(state.machinery_lore + rush * TechPaceRules.MachineryStep(rules, state.factories));
        // 眼下在攒的那一种一年涨多少(估还要几年用)
        state.lore_step = science < 1f ? state.science_lore - science : industry < 1f ? state.industry_lore - industry : state.machinery_lore - machinery;
        Rein(culture, state);
        Discover(culture, cities, state, era);
        Forget(culture);
    }

    // 费用随年景变，关键科技攒过头的收到该到的地方
    private static void Rein(string culture, CultureTechState state)
    {
        foreach (string id in state.tech_progress.Keys.ToList())
        {
            if (!TechnologySystem.TryGetTech(id, out TechNodeConfig tech)) continue;
            float ceiling = Ceiling(culture, tech);
            if (ceiling < 1f) state.tech_progress[id] = Math.Min(state.tech_progress[id], TechnologySystem.GetCost(culture, tech) * ceiling);
        }
    }

    // 学者有所发现：已知科学方法，或文风已盛
    private static void Discover(string culture, List<City> cities, CultureTechState state, int era)
    {
        if (cities.Count == 0 || !TechnologySystem.HasTech(culture, "scientific_method") && state.humanism < 0.2f) return;
        float chance = Rules.discovery_chance * (0.3f + state.learning) * (1f + state.humanism + state.factories);
        if (UnityEngine.Random.value >= chance) return;
        List<TechNodeConfig> open = TechnologySystem.Techs.Where(tech => tech.tier <= era + 1 && tech.branch is "science" or "metallurgy" or "construction" &&
            !TechnologySystem.HasTech(culture, tech.id) && TechnologySystem.ArePrerequisitesMet(culture, tech)).ToList();
        if (open.Count == 0) return;
        TechNodeConfig found = open[UnityEngine.Random.Range(0, open.Count)];
        City city = cities[UnityEngine.Random.Range(0, cities.Count)];
        TechnologySystem.AddTechProgressFraction(culture, found.id, Rules.discovery_gain);
        // 别家早就会的不值一提
        if (TechnologySystem.IsKnownElsewhere(culture, found.id)) return;
        TechnologySystem.Announce(culture, cities, string.Format(LM.Get("tech_discovery_log"), city.name, TechnologySystem.GetTechName(found.id, culture),
            Mathf.RoundToInt(Rules.discovery_gain * 100f)));
    }

    // 科学革命、工业革命、电气革命：天下头一回与后来传到各处分开写。不是关口科技返回 false
    public static bool AnnounceMilestone(string culture, List<City> cities, TechNodeConfig tech, bool worldFirst)
    {
        if (!Rules.gates.TryGetValue(tech.id, out string kind)) return false;
        TechnologySystem.Announce(culture, cities, string.Format(LM.Get("tech_milestone_" + kind + (worldFirst ? "" : "_spread")), culture.GetCultureTranslate()));
        return true;
    }

    // 旧档读进来、剧本开局：时代已经走到的，相应的积累也早就有了；百倍费用时代发出来的进度收回
    public static void Migrate(string culture, CultureTechState state)
    {
        if (state.pace_line) return;
        state.pace_line = true;
        int era = TechnologySystem.GetEraTier(culture);
        state.science_lore = Math.Max(state.science_lore, era >= 6 ? 0.6f : era == 5 ? 0.2f : 0f);
        state.industry_lore = Math.Max(state.industry_lore, era >= 7 ? 1f : era == 6 ? 0.3f : 0f);
        state.machinery_lore = Math.Max(state.machinery_lore, era >= 8 ? 1f : era == 7 ? 0.3f : 0f);
        foreach (string id in state.tech_progress.Keys.ToList())
            if (TechnologySystem.TryGetTech(id, out TechNodeConfig tech))
                state.tech_progress[id] = TechPaceRules.Trim(state.tech_progress[id], TechnologySystem.GetBaseCost(culture, tech), TechnologySystem.ArePrerequisitesMet(culture, tech));
    }

    #endregion
}
