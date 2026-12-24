using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 时局牵动民心(用户 2026-12-24 "理念太固定了""不同时局的理念是会变动的")。以前每年的漂移只看经济形态、阶层和谁碰见谁，
// 又年年往自己的理念抱团，实测某国四十年里民心重心一分没动。现在打仗、厌战、战败、得胜、外敌压境、萧条、兴旺、承平、高压、
// 内乱、贫富悬殊、一派执政太久，各是一种时局：
//   · 每种按眼下的国情算出深浅(0~1)，来得快、退得慢，过去了还留几年余波(存在 state.ideology_moods)；
//   · 每种时局有一个或几个去向，各人往离自己近的那个走：萧条里穷的更左、富的更右；时局越深，抱团越松、改信越快(见 PopulationContactMath)；
//   · 一派执政过了十来年，人心往它的对面回摆，谁也坐不稳百年。
// 政党的纲领、转向跟着选民走(见 PartyPlatformSystem)，立国理念跟着执政的走(见 FoundingIdeologySystem)。
// 去向与快慢在 IdeologyRules.json 的 moods。只管有政党政治的国家。
public static class IdeologyMoodSystem
{
    public const string War = "war", Weary = "weary", Defeat = "defeat", Triumph = "triumph", Invaded = "invaded", Slump = "slump",
        Boom = "boom", Peace = "peace", Oppression = "oppression", Unrest = "unrest", Gap = "gap", Tide = "tide";

    private const int TideAfterYears = 10, TideFullYears = 30, PeaceAfterYears = 8, PeaceFullYears = 25;

    private static readonly Dictionary<long, IdeologyMood[]> Cache = new();

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    public static void ResetWorldState() => Cache.Clear();

    // 眼下的各种时局(每年算一次，读档后头一回用到时照存下的深浅补)
    public static IdeologyMood[] Of(Empire empire)
    {
        if (empire?.data == null) return Array.Empty<IdeologyMood>();
        if (!Cache.TryGetValue(empire.id, out IdeologyMood[] moods)) Cache[empire.id] = moods = Build(empire, State(empire));
        return moods;
    }

    // 每年(ConstitutionalEconomySystem，民意之后)
    public static void Yearly(Empire empire, ConstitutionalEconomyState state)
    {
        try
        {
            if (empire?.CoreKingdom == null || state == null || World.world == null) return;
            state.ideology_moods ??= new Dictionary<string, float>();
            bool active = PartySystem.IsActive(empire);
            foreach (KeyValuePair<string, IdeologyMoodRule> pair in IdeologyAxes.Rules.moods)
            {
                state.ideology_moods.TryGetValue(pair.Key, out float level);
                level = IdeologyAxes.SettleMood(level, active ? Target(empire, state, pair.Key) : 0f, pair.Value);
                if (level < 0.02f) state.ideology_moods.Remove(pair.Key);
                else state.ideology_moods[pair.Key] = level;
            }
            Cache[empire.id] = Build(empire, state);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][时局] 失败: {exception.Message}");
        }
    }

    // 大战收场(PostwarSystem)：当场震动，往后逐年淡去
    public static void OnWarEnded(Empire empire, bool won)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || !PartySystem.IsActive(empire)) return;
        state.ideology_moods ??= new Dictionary<string, float>();
        state.ideology_moods[won ? Triumph : Defeat] = won ? 0.8f : 1f;
    }

    private static float Target(Empire empire, ConstitutionalEconomyState state, string mood)
    {
        MacroEconomyState macro = MonetarySystem.Of(empire);
        switch (mood)
        {
            case War: return WarScale(empire);
            case Weary: return Mathf.Clamp01(((macro?.war_weariness ?? 0f) - 30f) / 50f);
            case Invaded: return Mathf.Clamp01((NationalSentimentSystem.GetEmpire(empire) - 25f) / 50f);
            case Slump: return EconomicCycleSystem.InCrisis(empire) || state.economic_crisis ? 1f : state.bankrupt_since >= 0d ? 0.6f : 0f;
            case Boom:
                return EconomicCycleSystem.Phase(empire) is EconomicCycleSystem.Boom or EconomicCycleSystem.Overheat ? 1f
                    : state.economic_trend >= IdeologyDynamicsSystem.GrowthThreshold ? 0.5f : 0f;
            case Peace:
            {
                if (empire.CoreKingdom.hasEnemies() || empire.Legitimacy < 50) return 0f;
                double since = Math.Max(macro?.war_ended_at ?? -1d, state.regime_since);
                return since < 0d ? 0f : Mathf.Clamp01((Date.getYearsSince(since) - PeaceAfterYears) / (float)(PeaceFullYears - PeaceAfterYears));
            }
            case Oppression:
                return Mathf.Clamp01(((float)CorruptionSystem.GetRate(empire) - 0.2f) * 2f +
                                     (ConstitutionSystem.GetSpeech(empire) == ConstitutionSpeech.Strict ? 0.4f : 0f) + (JuntaSystem.Active(empire) ? 0.4f : 0f));
            case Unrest:
                return Mathf.Clamp01(Mathf.Max(HarshRuleSystem.GetStreetStage(empire) / 3f, RepublicSystem.HasActiveRevolutionWar(empire) ? 1f : 0f));
            case Gap: return Mathf.Clamp01((state.wealth_gap - 40f) / 40f);
            case Tide:
                return state.ruling_streak_since < 0d ? 0f
                    : Mathf.Clamp01((Date.getYearsSince(state.ruling_streak_since) - TideAfterYears) / (float)(TideFullYears - TideAfterYears));
            // 战败、得胜只由收场那一下震起来
            default: return 0f;
        }
    }

    // 仗有多大：对面合起来的国力比本国，差不多大的算足。革命战争算内乱，不算在这里
    private static float WarScale(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        double own = Math.Max(1d, core.GetNationalPower()), foes = 0d;
        foreach (War war in core.getWars())
        {
            if (war?.data == null || war.hasEnded() || RepublicSystem.IsRevolutionWar(war)) continue;
            foreach (Kingdom foe in war._list_attackers.Contains(core) ? war._list_defenders : war._list_attackers)
                if (foe != null && !foe.isRekt() && foe.GetEmpire() != empire) foes += foe.GetNationalPower();
        }
        return Mathf.Clamp01((float)(foes / own) * 1.25f);
    }

    private static IdeologyMood[] Build(Empire empire, ConstitutionalEconomyState state)
    {
        if (state?.ideology_moods == null || state.ideology_moods.Count == 0) return Array.Empty<IdeologyMood>();
        var moods = new List<IdeologyMood>();
        foreach (KeyValuePair<string, float> pair in state.ideology_moods)
        {
            if (pair.Value <= 0f || !IdeologyAxes.Rules.moods.TryGetValue(pair.Key, out IdeologyMoodRule rule)) continue;
            IdeologyMoodPole[] poles = pair.Key == Tide ? Against(empire, state) : IdeologyAxes.Poles(rule);
            if (poles.Length > 0) moods.Add(new IdeologyMood(pair.Key, Mathf.Clamp01(pair.Value), poles));
        }
        return moods.ToArray();
    }

    // 执政的站在哪边，人心就往另一边回摆：以全国重心为中点照过去
    private static IdeologyMoodPole[] Against(Empire empire, ConstitutionalEconomyState state)
    {
        float[] mean = state.ideology_years?.LastOrDefault()?.axes;
        if (mean == null || mean.Length < IdeologyAxes.Count || GovernmentProgramSystem.Position(empire) is not { } seat) return Array.Empty<IdeologyMoodPole>();
        IdeologyPoint center = IdeologyPoint.From(mean);
        return new[] { new IdeologyMoodPole((center + (center - seat)).Clamped(), IdeologyAxes.All, center - seat) };
    }
}
