using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 贫富差距与资本家两派的角力(用户 2026-12-24 "还有资本家之间的博弈平复差距")。工业时代起：
//   · 差距(0~100)逐年往去向靠：工业化、财阀垄断、市面兴旺、私有化拉大，福利、工钱、劳动法、国有化压小；
//   · 资本家分两派：肯让步的怕闹出革命，工会越响、革命形势越紧、工潮越多，这一派越大；财阀垄断越重、工会被取缔，不肯让步的越硬；
//   · 差距够大时隔几年争出一个结果：肯让步的占上风，涨工钱、办福利、立劳动法，或者拆掉最大的财阀，差距跟着落，
//     落下来以后肯让步的也就少了；不肯让步的占上风就拖着，劳工怨气、工会声势、革命形势都涨，下一回肯让步的又多起来；
//   · 差距悬殊本身是一种时局，把穷的往左推、富的往右推(见 IdeologyMoodSystem)。
// 数值在 ModernRules.json wealth_gap。统制经济没有两派可争，只算差距。
public static class WealthGapSystem
{
    private static WealthGapRules R => ModernRules.Config.wealth_gap;

    public static bool Applies(Empire empire) => LabourSystem.Applies(empire);

    // 每年(ConstitutionalEconomySystem，劳工之后)
    public static void Yearly(Empire empire, ConstitutionalEconomyState state)
    {
        try
        {
            if (!Applies(empire) || state == null) return;
            float monopoly = ConglomerateSystem.Monopoly(empire);
            float target = WealthGapLogic.Target(R, IndustrializationSystem.Empire(empire), monopoly,
                EconomicCycleSystem.Phase(empire) is EconomicCycleSystem.Boom or EconomicCycleSystem.Overheat, state.nationalization,
                state.welfare_funded ? state.welfare_level : 0, state.wage_level, state.labour_law);
            FixedFaction governing = PartySystem.GetGovernmentParty(empire);
            float camp = WealthGapLogic.Camp(R, state.union_strength, state.revolution_tension, state.strike_stage > LabourSystem.NoStrike,
                governing != null && IdeologyFamilies.IsLabourMovement(governing.Ideology), monopoly, state.union_status == LabourSystem.Banned);
            // 头一回算(旧档)直接站到位
            bool first = state.capital_moderates < 0f;
            state.wealth_gap = first ? target : state.wealth_gap + (target - state.wealth_gap) * R.gap_pace;
            state.capital_moderates = first ? camp : state.capital_moderates + (camp - state.capital_moderates) * R.camp_pace;
            if (!EconomicCycleSystem.Planned(empire)) Contest(empire, state);
            Note(empire, state);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][贫富] 失败: {exception.Message}");
        }
    }

    private static void Contest(Empire empire, ConstitutionalEconomyState state)
    {
        if (state.wealth_gap < R.contest_at || state.capital_contest_at >= 0d && Date.getYearsSince(state.capital_contest_at) < R.contest_gap_years ||
            UnityEngine.Random.value >= R.contest_chance) return;
        state.capital_contest_at = World.world.getCurWorldTime();
        string name = empire.GetEmpireFullName();
        if (UnityEngine.Random.value < WealthGapLogic.Odds(state.capital_moderates) && Reform(empire, state) is { } text)
        {
            state.wealth_gap = Mathf.Max(0f, state.wealth_gap - R.reform_relief);
            state.capital_moderates = Mathf.Max(0.05f, state.capital_moderates - R.reform_sated);
            EventRecorder.RecordRoutine(empire, text);
            return;
        }
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, R.blocked_grievance);
        state.union_strength = Mathf.Min(100f, state.union_strength + R.blocked_union);
        RevolutionSystem.Shock(empire, R.blocked_tension);
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get("wealth_gap_blocked_history"), name));
    }

    // 让哪一步：能办的里随便挑一样。没有一样能办的返回 null
    private static string Reform(Empire empire, ConstitutionalEconomyState state)
    {
        var ways = new List<string>();
        if (state.wage_level < LabourSystem.MaxWage) ways.Add("wage");
        if (state.labour_law < LabourSystem.MaxLabourLaw) ways.Add("law");
        // 执政党的纲领容得下、国库撑得住才加福利，不然隔年又被减回去
        if (state.welfare_level < 3 && GovernmentProgramSystem.WelfareTarget(empire) is var most && (most < 0 || most > state.welfare_level) &&
            empire.CoreKingdom.GetMoney() >= ConstitutionalEconomySystem.GetWelfareAnnualCost(empire, state.welfare_level + 1) * 2f) ways.Add("welfare");
        if (ConglomerateSystem.Monopoly(empire) >= 0.3f && ConglomerateSystem.CanBreak(empire)) ways.Add("antitrust");
        if (ways.Count == 0) return null;
        string way = ways[UnityEngine.Random.Range(0, ways.Count)], house = "";
        switch (way)
        {
            case "wage":
                state.wage_level++;
                ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, -10f);
                ClaimPolicySystem.AddGrievance(empire, SocialClass.Capitalist, 4f);
                break;
            case "law":
                LabourSystem.RaiseLabourLaw(empire);
                break;
            case "welfare":
                state.welfare_level++;
                ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, -6f);
                ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, -4f);
                break;
            default:
                house = ConglomerateSystem.Break(empire) ?? "";
                break;
        }
        return string.Format(LM.Get("wealth_gap_" + way + "_history"), empire.GetEmpireFullName(), house);
    }

    private static void Note(Empire empire, ConstitutionalEconomyState state)
    {
        bool high = state.wealth_gap >= R.high_at;
        if (high == state.wealth_gap_high || !high && state.wealth_gap > R.eased_at) return;
        state.wealth_gap_high = high;
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get(high ? "wealth_gap_high_history" : "wealth_gap_eased_history"), empire.GetEmpireFullName()));
    }
}
