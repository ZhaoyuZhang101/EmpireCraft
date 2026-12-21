using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国家预算与资源分配(用户 2026-12-20 "资源分配")。以前钱往哪里花各管各的：军费按固定比例封顶，福利按档，建厂看各城自己，
// 换谁执政都一样，打仗时民间也照常买得到东西。现在工业时代以后的帝国每年定一份预算，分军备、民生、实业三份：
//   1. 比重照执政纲领(见 GovernmentProgramSystem.Position)：经济偏左多给民生，威权多给军备，经济偏右与威权多给实业；
//      没有执政党的照稍偏威权算；打仗军备多要(总体战加倍)，计划经济实业多要；每年往目标挪一半；
//   2. 军备：比重高出基准一成，平时军费上限多拿经常收入的四个点(见 NationalProgramSystem.ArmsBudget → CorpsSystem 养兵)；
//   3. 实业：按比重每年从余钱里拿出一部分投进去，建厂更快(见 IndustrializationSystem.BuildPace)；
//   4. 民生：按比重每年加拨一笔，拨得出来工人农民市民少些怨气；
//   5. 五年计划：计划经济每五年定一期——重工业(建厂快、民用挤占、头一期集体化农民苦)、轻工业(怨气少)、国防(军费多)，
//      期满按工业化指标论成败，正统随之升降；
//   6. 军需优先：打总体战时民用物资让给前线(市场经济工人市民添怨，计划经济、战时统制下前线缺油打对折)；
//      机械化的军队缺油火力下降(见 NationalProgramSystem.FireFactor)。
// 数值在 ModernRules.json 的 economy.budget。
public static class NationalBudgetSystem
{
    private static BudgetRules R => MacroRules.Budget;
    public const string Heavy = "heavy", Light = "light", Defense = "defense";

    private static MacroEconomyState Of(Empire empire) => MonetarySystem.Of(empire);
    private static int Era(Empire empire) => TechnologySystem.GetEraTier(InstitutionSystem.GetPrimaryCulture(empire));
    private static bool Applies(Empire empire) => empire?.CoreKingdom?.data != null && Era(empire) >= EconomicCycleSystem.IndustrialEra;

    private static MacroEconomyState Active(Kingdom kingdom) =>
        kingdom?.GetEmpire() is Empire empire && Of(empire) is { budget_arms: >= 0f } macro ? macro : null;

    #region 各系统取用

    // 平时军费上限多拿(少拿)经常收入的比例
    public static float ArmsShift(Kingdom kingdom) => Active(kingdom) is { } macro
        ? MacroRules.ArmsShift(R, macro.budget_arms) + (macro.plan_kind == Defense ? R.defense_arms : 0f)
        : 0f;

    // 建厂快慢：实业投资、五年计划
    public static float BuildPaceFactor(Kingdom kingdom)
    {
        if (Active(kingdom) is not { } macro) return 1f;
        float plan = macro.plan_kind switch
        {
            Heavy => R.heavy_pace,
            Light => R.light_pace,
            Defense => R.defense_pace,
            _ => 1f
        };
        return MacroRules.PaceFromInvestment(R, macro.industry_share) * plan;
    }

    // 缺油对火力的折扣(电气时代起机械化)；计划经济、战时统制军需优先
    public static float FuelFactor(Kingdom kingdom)
    {
        if (kingdom?.data == null) return 1f;
        int era = TechnologySystem.GetEraTier(TechnologySystem.GetCultureOf(kingdom));
        if (era < 8) return 1f;
        float shortage = CommodityMarketSystem.Shortage(kingdom, "oil");
        if (shortage <= 0f) return 1f;
        Empire empire = kingdom.GetEmpire();
        bool priority = empire != null && MarketRegimeSystem.Controlled(empire);
        return MacroRules.FuelFactor(R, era, shortage, priority);
    }

    #endregion

    #region 年结

    // 每年(ConstitutionalEconomySystem 年结)
    public static void Yearly(Empire empire, ConstitutionalEconomyState state)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null || state == null || World.world == null) return;
        MacroEconomyState macro = state.macro ??= new MacroEconomyState();
        if (!Applies(empire))
        {
            macro.budget_arms = macro.budget_welfare = macro.budget_industry = -1f;
            macro.plan_kind = "";
            macro.industry_share = macro.welfare_relief = 0f;
            macro.war_priority = false;
            return;
        }
        bool war = CorpsSystem.IsAtWar(core);
        float totalWar = war ? CorpsSystem.TotalWar(core) : 0f;
        SetShares(empire, state, macro, war, totalWar);
        Spend(empire, macro, core);
        macro.war_priority = war && totalWar > 0f && !MarketRegimeSystem.PlannedEconomy(state);
        Plan(empire, state, macro, war);
    }

    private static void SetShares(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, bool war, float totalWar)
    {
        // 没有执政党的略偏威权
        IdeologyPoint at = GovernmentProgramSystem.Position(empire) ?? new IdeologyPoint(0f, 20f, 0f, 0f);
        (float arms, float welfare, float industry) = MacroRules.Shares(R, at.E, -at.P);
        if (war) arms += R.war_arms * (1f + Mathf.Clamp01(totalWar));
        if (MarketRegimeSystem.PlannedEconomy(state)) industry += R.planned_industry;
        float total = arms + welfare + industry;
        arms /= total;
        welfare /= total;
        industry /= total;
        macro.budget_last_arms = macro.budget_arms;
        macro.budget_last_welfare = macro.budget_welfare;
        macro.budget_last_industry = macro.budget_industry;
        if (macro.budget_arms < 0f)
        {
            macro.budget_arms = arms;
            macro.budget_welfare = welfare;
            macro.budget_industry = industry;
            return;
        }
        macro.budget_arms = Mathf.Lerp(macro.budget_arms, arms, 0.5f);
        macro.budget_welfare = Mathf.Lerp(macro.budget_welfare, welfare, 0.5f);
        macro.budget_industry = Mathf.Lerp(macro.budget_industry, industry, 0.5f);
    }

    // 实业投资与民生加拨：从余钱里拿，拿不出来就少拿
    private static void Spend(Empire empire, MacroEconomyState macro, Kingdom core)
    {
        long income = Math.Max(1L, StateDebtSystem.AnnualStableIncome(core));
        long spare = Math.Max(0L, StateSettlementSystem.DiscretionaryBalance(core));
        long invest = Math.Min(spare, (long)(income * (double)R.industry_pool * macro.budget_industry / Mathf.Max(0.01f, R.base_industry)));
        if (invest > 0L) core.SubMoney((int)Math.Min(int.MaxValue, invest), TreasuryCategory.Construction);
        macro.industry_spent = Math.Max(0L, invest);
        macro.industry_share = invest / (float)income;
        spare -= Math.Max(0L, invest);
        float welfareScale = macro.budget_welfare / Mathf.Max(0.01f, R.base_welfare);
        long wanted = (long)(income * (double)R.welfare_pool * welfareScale);
        long welfare = Math.Min(Math.Max(0L, spare), wanted);
        if (welfare > 0L) core.SubMoney((int)Math.Min(int.MaxValue, welfare), TreasuryCategory.Welfare);
        macro.welfare_spent = Math.Max(0L, welfare);
        macro.welfare_relief = wanted > 0L ? R.welfare_relief * welfareScale * welfare / (float)wanted : 0f;
    }

    private static void Plan(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, bool war)
    {
        if (!MarketRegimeSystem.PlannedEconomy(state))
        {
            macro.plan_kind = "";
            macro.plan_since = -1d;
            return;
        }
        if (!string.IsNullOrEmpty(macro.plan_kind))
        {
            if (war) macro.plan_war_years++;
            if (macro.plan_since >= 0d && Date.getYearsSince(macro.plan_since) < 5) return;
            Finish(empire, macro);
        }
        // 打着仗不定新计划(厂区打仗时不添)，先顾战时经济；军备竞赛中定国防计划
        if (war) return;
        string kind = (WorldOrderSystem.BlocOf(empire)?.arms_level ?? 0) >= 2 ? Defense
            : CommodityMarketSystem.ConsumerGrievanceShift(empire.CoreKingdom) > 3f ? Light : Heavy;
        float level = IndustrializationSystem.Empire(empire);
        macro.plan_kind = kind;
        macro.plan_since = World.world.getCurWorldTime();
        macro.plan_start_level = level;
        macro.plan_target = MacroRules.PlanTarget(R, level, kind == Heavy);
        macro.plan_war_years = 0;
        EventRecorder.Record(empire, string.Format(LM.Get("budget_plan_start_history"), empire.GetEmpireFullName(), macro.plans_done + 1,
            LM.Get("budget_plan_" + kind)));
    }

    private static void Finish(Empire empire, MacroEconomyState macro)
    {
        int outcome = MacroRules.PlanOutcome(R, IndustrializationSystem.Empire(empire), macro.plan_target, macro.plan_war_years);
        macro.plans_done++;
        macro.plan_record = (macro.plan_record ?? "") + outcome;
        if (outcome != 2) empire.AddMandate(outcome == 1 ? 3 : -3);
        string key = outcome == 2 ? "budget_plan_interrupted_history" : outcome == 1 ? "budget_plan_done_history" : "budget_plan_failed_history";
        EventRecorder.Record(empire, string.Format(LM.Get(key), empire.GetEmpireFullName(), macro.plans_done, LM.Get("budget_plan_" + macro.plan_kind)));
        macro.plan_kind = "";
        macro.plan_war_years = 0;
    }

    #endregion

    // 阶层怨气(InstitutionSystem 年度阶层怨气的近代那一项)
    public static float GrievanceShift(Empire empire, SocialClass socialClass)
    {
        MacroEconomyState macro = Of(empire);
        if (macro == null || macro.budget_arms < 0f) return 0f;
        float shift = 0f;
        if (macro.welfare_relief > 0f && socialClass is SocialClass.Labour or SocialClass.Peasant or SocialClass.Citizen)
            shift -= macro.welfare_relief;
        if (macro.plan_kind == Heavy)
        {
            if (socialClass is SocialClass.Labour or SocialClass.Citizen) shift += R.heavy_grievance;
            if (macro.plans_done == 0 && socialClass == SocialClass.Peasant) shift += R.collectivize_grievance;
        }
        if (macro.war_priority && socialClass is SocialClass.Labour or SocialClass.Citizen) shift += R.priority_grievance;
        return shift;
    }
}
