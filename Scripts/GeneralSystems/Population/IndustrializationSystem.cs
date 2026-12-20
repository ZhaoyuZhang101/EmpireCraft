using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 工业化进度(用户 2026-12-20 "工业革命""目前就感觉阶层在近代没什么用")：
//   以前工业化只有"本文化进没进工业时代"一道门，同文化各国同时进门；阶层结构挂在政体上，君主立宪国工厂再多也按古代算。
//   现在每座城有一个 0~1 的工业化进度：
//     · 门槛：本国的科技文化进了工业时代才起步，电气时代以后才能走满(档次与上限见 TechTree.json 的 industry.industrial_gates)；
//     · 进度：厂里的岗位(CountFactories × jobs_per_factory)占本城成年户数的比例，到 full_factory_share 算走满；
//   一国的进度按各城户数加权。同一文化各国的厂多厂少不同，先发后发就分出来了。
//   阶层构成跟着进度从古代公式渐变到近代公式(见 CityPopulationSystem.TargetClassShares)；城市的进度在算阶层时顺手记下，
//   国家的按年缓存。只读城市数据，主线程调用。
public static class IndustrializationSystem
{
    private static TechIndustryConfig Config => TechnologySystem.Config.industry;

    // 门槛：科技文化所处时代 → 进度上限(没进工业时代为 0)。科技系统关着时按政体：近代国家 1，别的 0
    public static float Gate(Kingdom kingdom)
    {
        if (kingdom?.data == null) return 0f;
        if (!TechnologySystem.IsEnabled) return ModernStability.IsModern(kingdom) ? 1f : 0f;
        int tier = TechnologySystem.GetEraTier(TechnologySystem.GetCultureOf(kingdom));
        float gate = 0f;
        foreach (KeyValuePair<int, float> pair in Config.industrial_gates)
            if (tier >= pair.Key && pair.Value > gate) gate = pair.Value;
        return Mathf.Clamp01(gate);
    }

    // 一座城的进度：厂里的岗位占成年户数的比例 ÷ full_factory_share，再乘门槛
    public static float Compute(City city, int households, int factories)
    {
        if (city?.kingdom == null || households <= 0 || factories <= 0) return 0f;
        float gate = Gate(city.kingdom);
        if (gate <= 0f) return 0f;
        float share = factories * (float)Config.jobs_per_factory / Mathf.Max(1f, households * 0.7f);
        return gate * Mathf.Clamp01(share / Mathf.Max(0.01f, Config.full_factory_share));
    }

    public static float City(City city) => CityPopulationSystem.Get(city)?.industrialization ?? 0f;

    private static readonly Dictionary<long, (double at, float value)> KingdomCache = new();

    // 一国的进度(各城按户数加权)，一年算一次
    public static float Kingdom(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.cities == null || World.world == null) return 0f;
        double now = World.world.getCurWorldTime();
        if (KingdomCache.TryGetValue(kingdom.id, out var cached) && cached.at >= 0d && Date.getYearsSince(cached.at) < 1d)
            return cached.value;
        float weighted = 0f, total = 0f;
        foreach (City city in kingdom.cities)
        {
            if (city?.data == null || city.isRekt()) continue;
            float households = Mathf.Max(1f, CityPopulationSystem.Households(city));
            weighted += City(city) * households;
            total += households;
        }
        float value = total > 0f ? weighted / total : 0f;
        KingdomCache[kingdom.id] = (now, value);
        return value;
    }

    private static readonly Dictionary<long, (double at, float value)> EmpireCache = new();

    // 帝国(近代国家)的进度：成员各国按户数加权，一年算一次
    public static float Empire(Empire empire)
    {
        if (empire?.data == null || empire.kingdoms_hashset == null || World.world == null) return Kingdom(empire?.CoreKingdom);
        if (EmpireCache.TryGetValue(empire.id, out var cached) && cached.at >= 0d && Date.getYearsSince(cached.at) < 1d)
            return cached.value;
        float value = Measure(empire);
        EmpireCache[empire.id] = (World.world.getCurWorldTime(), value);
        return value;
    }

    private static float Measure(Empire empire)
    {
        float weighted = 0f, total = 0f;
        foreach (Kingdom kingdom in empire.kingdoms_hashset)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.cities == null) continue;
            float households = 0f;
            foreach (City city in kingdom.cities)
                if (city?.data != null && !city.isRekt()) households += CityPopulationSystem.Households(city);
            weighted += Kingdom(kingdom) * households;
            total += households;
        }
        return total > 0f ? weighted / total : 0f;
    }

    // 厂区 AI 自建的勤快程度(1 = 平均一年一件，见 FactorySystem.Tick)：
    //   · 统制经济(五年计划)×2；威权、法西斯、共产主义这类当局主导工业化 ×1.5；
    //   · 后发追赶：进了电气时代、自家工业化还不到三成的，照搬现成的技术 +0.3；
    //   · 国家预算的实业投资、五年计划(见 NationalBudgetSystem.BuildPaceFactor)
    public static float BuildPace(Kingdom kingdom)
    {
        if (kingdom?.data == null || Gate(kingdom) <= 0f) return 1f;
        Empire empire = kingdom.GetEmpire();
        float pace = 1f;
        if (empire != null && EconomicCycleSystem.Planned(empire)) pace = 2f;
        else if (empire != null && PartySystem.IsActive(empire) &&
                 IdeologyFamilies.StateIdeology(empire) is PartyIdeology.Communism or PartyIdeology.Socialism or PartyIdeology.Fascism or
                     PartyIdeology.Authoritarianism) pace = 1.5f;
        if (Gate(kingdom) >= 1f && Kingdom(kingdom) < 0.3f) pace += 0.3f;
        return pace * NationalBudgetSystem.BuildPaceFactor(kingdom);
    }

    // 工业化的阴暗面与赢家输家(InstitutionSystem 年度阶层怨气的近代那一项)：
    //   · 工人：工业化走到一半最苦(工时长、贫民窟、失业)，劳动立法、工钱、福利发得出能抵掉；
    //   · 农民：工厂吸走人口、地价翻番，乡里凋敝；
    //   · 贵族、地主：工业化越深越失势；
    //   · 资本家：怕工会坐大、怕统制经济；
    //   · 知识分子：恨出版审查，言论自由时最安分
    public static float GrievanceShift(Empire empire, SocialClass socialClass)
    {
        ConstitutionalEconomyState state = empire?.data?.constitutional_economy;
        if (state == null) return 0f;
        float industry = Empire(empire);
        switch (socialClass)
        {
            case SocialClass.Labour:
            {
                if (industry <= 0f) return 0f;
                float misery = 4f * industry * (1f - industry) * 20f;
                float relief = state.labour_law * 4f + state.wage_level * 3f + (state.welfare_funded ? state.welfare_level * 3f : 0f);
                return Mathf.Max(0f, misery - relief);
            }
            case SocialClass.Peasant:
                return industry > 0.3f ? (industry - 0.3f) * 10f : 0f;
            case SocialClass.Noble:
            case SocialClass.Landlord:
                return industry * 10f;
            case SocialClass.Capitalist:
                return state.union_strength * 0.15f + (EconomicCycleSystem.Planned(empire) ? 30f : 0f);
            case SocialClass.Intellectual:
                return ConstitutionSystem.GetSpeech(empire) switch
                {
                    ConstitutionSpeech.Strict => 25f,
                    ConstitutionSpeech.Free => -10f,
                    _ => 0f
                } + (RepublicSystem.IsOneParty(empire) ? 10f : 0f);
            default:
                return 0f;
        }
    }

    public static void Clear()
    {
        KingdomCache.Clear();
        EmpireCache.Clear();
    }
}
