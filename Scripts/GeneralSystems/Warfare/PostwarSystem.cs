using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战争的代价与战后(用户 2026-12-20 "以及战后持续")。以前只有世界大战打完有正统、革命、萧条的后果，普通的仗打完国内一切如常，
// 阵亡多少、打几年民间都不在乎。现在工业时代以后的帝国：
//   1. 厌战(0~100)：打仗每年按阵亡占人口、丢城、久战涨，被侵略守土的减半，言论自由的放大、威权压着的压低；和平时每年消退。
//      厌战高了工人农民市民读书人添怨、执政支持率掉、革命形势升温、城里人心浮动(见 FrontCollapse.WarWeariness)；
//      多党国家到六十、别的国家到八十不再开新仗(见 WarGate)；到八十、打满两年就有机会求和(见 WarGoalSystem.TrySueForPeace)；
//   2. 收场：打满一年或阵亡过半个百分点才算大仗——败方正统受损、革命升温、军人(怨"背后一刀")工人市民添怨、支持率大跌，
//      久战或厌战深的随之陷入恐慌；胜方正统、支持率回升，厌战消去一截；
//   3. 复员：收场时现役兵力六成回乡成为老兵，每年安顿一成多；头三年工人失业添怨；抚恤按老兵占人口的比例从国库发，
//      发不出军人添怨，打输了的老兵还会投向革命(革命形势升温)；
//   4. 战债：收场时债务超过年经常收入 1.2 倍就定一条还债的路子走五年——信用货币偏左的或债台太高的通胀稀释(通胀每年多几个点，
//      见 MonetarySystem)，否则紧缩还债(每年拿一成经常收入还本，工人市民添怨、支持率掉、市面降温)；
//   5. 重建：按打了几年、丢城多少、胜败记一笔重建的钱，每年从余钱里拿一部分，带动市面；没建完的乡里市民添怨。
// 阵亡本来就从背景人口里扣(见 CorpsSystem.Casualties)，厂里缺人、产值跟着掉。数值在 ModernRules.json 的 economy.postwar。
public static class PostwarSystem
{
    private static PostwarRules R => MacroRules.Postwar;

    private static MacroEconomyState Of(Empire empire) => MonetarySystem.Of(empire);
    private static int Era(Empire empire) => TechnologySystem.GetEraTier(InstitutionSystem.GetPrimaryCulture(empire));
    private static bool Applies(Empire empire) => empire?.CoreKingdom?.data != null && Era(empire) >= EconomicCycleSystem.IndustrialEra;

    private static IEnumerable<Kingdom> Realm(Empire empire)
    {
        if (empire.kingdoms_hashset == null) yield return empire.CoreKingdom;
        else
            foreach (Kingdom kingdom in empire.kingdoms_hashset)
                if (kingdom?.data != null && !kingdom.isRekt()) yield return kingdom;
    }

    private static float Population(Empire empire) => Mathf.Max(1f, Realm(empire).Sum(CityPopulationSystem.KingdomBackground));

    public static float Weariness(Empire empire) => Of(empire)?.war_weariness ?? 0f;

    // 阵亡(见 WarChronicle.Casualties)
    public static void OnCasualties(Kingdom kingdom, float dead)
    {
        if (dead <= 0f) return;
        MacroEconomyState macro = Of(kingdom?.GetEmpire());
        if (macro != null) macro.casualties_year += dead;
    }

    // 厌战到这一步不再开新仗(见 WarGate.ModernWarRestraint)
    public static bool TooWeary(Kingdom attacker)
    {
        Empire empire = attacker?.GetEmpire();
        if (empire?.CoreKingdom != attacker || Of(empire) is not { } macro) return false;
        float limit = PublicOpinionSystem.HasCompetitiveElections(empire) ? R.war_block_democracy : R.war_block_all;
        return macro.war_weariness >= limit;
    }

    // 城里人心浮动(见 FrontCollapse.WarWeariness)
    public static float StabilityLoss(Kingdom kingdom) => MacroRules.StabilityLoss(R, Weariness(kingdom?.GetEmpire()));

    private static float PressFactor(Empire empire)
    {
        if (PublicOpinionSystem.HasCompetitiveElections(empire)) return R.free_press;
        return PartySystem.IsActive(empire) ? R.repressed : 1f;
    }

    #region 年结

    // 每年(ConstitutionalEconomySystem 年结，先于革命形势与民意)
    public static void Yearly(Empire empire, ConstitutionalEconomyState state)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null || state == null || World.world == null) return;
        MacroEconomyState macro = state.macro ??= new MacroEconomyState();
        float casualties = macro.casualties_year;
        macro.casualties_year = 0f;
        if (!Applies(empire))
        {
            macro.war_weariness = Mathf.Max(0f, macro.war_weariness - R.weariness_decay);
            return;
        }
        float population = Population(empire);
        UpdateWeariness(empire, macro, core, casualties / population);
        UpdateVeterans(empire, macro, core, population);
        UpdateWarDebt(empire, state, macro, core);
        UpdateReconstruction(empire, state, macro, core);
    }

    private static List<War> ActiveWars(Kingdom core) =>
        (core.getWars() ?? Enumerable.Empty<War>()).Where(war => war?.data != null && !war.hasEnded()).ToList();

    private static void UpdateWeariness(Empire empire, MacroEconomyState macro, Kingdom core, float casualtyShare)
    {
        List<War> wars = ActiveWars(core);
        if (wars.Count == 0) macro.war_weariness = Mathf.Max(0f, macro.war_weariness - R.weariness_decay);
        else
        {
            float years = 0f, lostShare = 0f;
            bool defending = true;
            foreach (War war in wars)
            {
                years = Mathf.Max(years, WarSituation.WarYears(war));
                int lost = WarSituation.CitiesLost(war, core);
                int before = lost + WarSituation.SideCities(core);
                if (lost > 0 && before > 0) lostShare = Mathf.Max(lostShare, lost / (float)before);
                if (war.isAttacker(core)) defending = false;
            }
            macro.war_weariness = Mathf.Clamp(macro.war_weariness +
                MacroRules.WearinessGain(R, casualtyShare, lostShare, years, defending, PressFactor(empire)), 0f, 100f);
            TrySue(empire, core, wars, macro.war_weariness, years);
        }
        float weariness = macro.war_weariness;
        if (weariness > R.approval_from) PartyFinanceSystem.Adjust(empire, "approval_war_weariness", -(weariness - R.approval_from) / 10f);
        if (weariness > R.revolution_from) RevolutionSystem.Shock(empire, (weariness - R.revolution_from) / 5f);
    }

    private static void TrySue(Empire empire, Kingdom core, List<War> wars, float weariness, float years)
    {
        float chance = MacroRules.SueChance(R, weariness, years);
        if (chance <= 0f || UnityEngine.Random.value >= chance) return;
        // 存亡之战不求和，除非民间已经撑不下去
        if (weariness < 95f && WarGoalSystem.FightingForSurvival(core)) return;
        foreach (War war in wars)
        {
            if (war.main_attacker != core && war.main_defender != core) continue;
            if (!WarGoalSystem.TrySueForPeace(war, core)) continue;
            EventRecorder.Record(empire, string.Format(LM.Get("postwar_sue_history"), empire.GetEmpireFullName()));
            return;
        }
    }

    private static void UpdateVeterans(Empire empire, MacroEconomyState macro, Kingdom core, float population)
    {
        macro.pension_unpaid = false;
        if (macro.veterans < 1f)
        {
            macro.veterans = 0f;
            macro.veteran_share = 0f;
            return;
        }
        macro.veteran_share = macro.veterans / population;
        long income = StateDebtSystem.AnnualStableIncome(core);
        long pension = (long)(income * (double)Mathf.Min(R.pension_cap, macro.veteran_share * R.pension_income));
        if (pension > 0L)
        {
            if (core.GetTreasuryBalance() - TreasurySystem.SafetyReserve(core) / 4 >= pension)
                core.SubMoney((int)Math.Min(int.MaxValue, pension), TreasuryCategory.Welfare);
            else
            {
                macro.pension_unpaid = true;
                // 打输了、没人管的老兵投向革命
                if (macro.war_lost) RevolutionSystem.Shock(empire, 2f);
            }
        }
        macro.veterans *= 1f - R.veterans_settle;
    }

    private static void UpdateWarDebt(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, Kingdom core)
    {
        if (macro.war_debt_years <= 0)
        {
            macro.war_debt_policy = "";
            return;
        }
        long income = StateDebtSystem.AnnualStableIncome(core);
        if (macro.war_debt_policy == "austerity")
        {
            StateDebtSystem.PayDown(core, (long)(income * (double)R.austerity_repay));
            PartyFinanceSystem.Adjust(empire, "approval_austerity", -3f);
            if (EconomicCycleSystem.Applies(empire) && state.cycle_phase is 1 or 2 or 3)
                state.cycle_heat = Mathf.Max(0f, state.cycle_heat - 3f);
        }
        macro.war_debt_years--;
        if (StateDebtSystem.Outstanding(core) < income / 2) macro.war_debt_years = 0;
        if (macro.war_debt_years > 0) return;
        macro.war_debt_policy = "";
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get("postwar_debt_settled_history"), empire.GetEmpireFullName()));
    }

    private static void UpdateReconstruction(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, Kingdom core)
    {
        if (macro.reconstruction <= 0L) return;
        long income = Math.Max(1L, StateDebtSystem.AnnualStableIncome(core));
        long spend = Math.Min(macro.reconstruction, (long)(income * (double)R.rebuild_spend));
        spend = Math.Min(spend, Math.Max(0L, StateSettlementSystem.DiscretionaryBalance(core)));
        if (spend > 0L)
        {
            core.SubMoney((int)Math.Min(int.MaxValue, spend), TreasuryCategory.Construction);
            macro.reconstruction -= spend;
            // 重建带动市面
            if (EconomicCycleSystem.Applies(empire) && state.cycle_phase is 1 or 2 or 3)
                state.cycle_heat = Mathf.Clamp(state.cycle_heat + spend / (float)income * 20f, 0f, 100f);
        }
        if (macro.reconstruction > 0L) return;
        macro.reconstruction = 0L;
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get("postwar_rebuilt_history"), empire.GetEmpireFullName()));
    }

    #endregion

    #region 收场

    // 战争收场(见 WarPatch.endWar，在清掉占领、各方退出之前)
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (war?.data == null || World.world == null) return;
        try
        {
            float years = WarSituation.WarYears(war);
            Side(war, war._list_attackers, true, winner, years);
            Side(war, war._list_defenders, false, winner, years);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][战后] 收场结算失败: {exception.Message}");
        }
    }

    private static void Side(War war, IEnumerable<Kingdom> kingdoms, bool attackers, WarWinner winner, float years)
    {
        List<Kingdom> side = kingdoms?.Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).ToList() ?? new List<Kingdom>();
        if (side.Count == 0) return;
        float population = Mathf.Max(1f, side.Sum(CityPopulationSystem.KingdomBackground));
        float casualtyShare = WarChronicle.Losses(war, attackers) / population;
        var seen = new HashSet<long>();
        foreach (Kingdom kingdom in side)
        {
            Empire empire = kingdom.GetEmpire();
            if (empire == null || empire.CoreKingdom != kingdom || !seen.Add(empire.id) || !Applies(empire)) continue;
            Ended(empire, war, attackers, winner, years, casualtyShare);
        }
    }

    private static void Ended(Empire empire, War war, bool attackers, WarWinner winner, float years, float casualtyShare)
    {
        MacroEconomyState macro = Of(empire);
        if (macro == null) return;
        Kingdom core = empire.CoreKingdom;
        bool won = attackers ? winner == WarWinner.Attackers : winner == WarWinner.Defenders;
        bool lost = attackers ? winner == WarWinner.Defenders : winner == WarWinner.Attackers;
        macro.war_ended_at = World.world.getCurWorldTime();
        macro.war_lost = lost;
        if (years >= 0.5f) macro.veterans += CorpsSystem.Strength(core, false) * R.demobilize_share;
        if (years < R.major_war_years && casualtyShare < R.major_war_losses) return;
        string name = empire.GetEmpireFullName();
        if (lost)
        {
            empire.AddMandate(-(5 + Mathf.RoundToInt(10f * Mathf.Min(1f, casualtyShare * 20f))));
            RegimeAgeingSystem.OnWarLost(empire);
            IdeologyMoodSystem.OnWarEnded(empire, false);
            RevolutionSystem.Shock(empire, 8f + Mathf.Min(12f, casualtyShare * 400f));
            ClaimPolicySystem.AddGrievance(empire, SocialClass.Army, 8f);
            ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, 5f);
            ClaimPolicySystem.AddGrievance(empire, SocialClass.Citizen, 4f);
            PartyFinanceSystem.Adjust(empire, "approval_war_lost", -8f);
            if (years >= 3f || macro.war_weariness >= 60f) EconomicCycleSystem.Shock(empire, "war");
            EventRecorder.Record(empire, string.Format(LM.Get("postwar_defeat_history"), name));
        }
        else if (won)
        {
            empire.AddMandate(Mathf.Min(6, 3 + Mathf.FloorToInt(years)));
            PartyFinanceSystem.Adjust(empire, "approval_war_won", 6f);
            IdeologyMoodSystem.OnWarEnded(empire, true);
            macro.war_weariness = Mathf.Max(0f, macro.war_weariness - 20f);
        }
        else PartyFinanceSystem.Adjust(empire, "approval_war_stalemate", -3f);

        // 重建：仗打在自家地面上(丢过城)的多，败方加倍半
        long income = StateDebtSystem.AnnualStableIncome(core);
        int lostCities = WarSituation.CitiesLost(war, core), before = lostCities + WarSituation.SideCities(core);
        float lostShare = lostCities > 0 && before > 0 ? lostCities / (float)before : 0f;
        long rebuild = (long)(MacroRules.Rebuild(R, income, years, lost) * (0.3d + 0.7d * Mathf.Min(1f, lostShare * 3f)));
        if (rebuild > 0L)
        {
            macro.reconstruction += rebuild;
            macro.reconstruction_total = macro.reconstruction;
        }

        // 战债：定一条还债的路子
        if (macro.war_debt_years > 0) return;
        bool left = GovernmentProgramSystem.Position(empire) is { } at && at.E < 0f;
        string policy = MacroRules.WarDebtPolicy(R, StateDebtSystem.Outstanding(core), income, MonetarySystem.Fiat(empire), left);
        if (string.IsNullOrEmpty(policy)) return;
        macro.war_debt_policy = policy;
        macro.war_debt_years = R.war_debt_policy_years;
        EventRecorder.Record(empire, string.Format(LM.Get(policy == "inflate" ? "postwar_inflate_history" : "postwar_austerity_history"), name));
    }

    #endregion

    #region 民心与正统

    // 阶层怨气(InstitutionSystem 年度阶层怨气的近代那一项)
    public static float GrievanceShift(Empire empire, SocialClass socialClass)
    {
        MacroEconomyState macro = Of(empire);
        if (macro == null) return 0f;
        float shift = 0f;
        if (macro.war_weariness > 30f)
        {
            float over = Mathf.Min(7f, (macro.war_weariness - 30f) / 10f);
            shift += socialClass switch
            {
                SocialClass.Labour or SocialClass.Peasant or SocialClass.Citizen or SocialClass.Intellectual => over,
                SocialClass.Army => over * 0.5f,
                _ => 0f
            };
        }
        // 复员头三年：老兵回来找不到活
        if (macro.veteran_share > 0f && macro.war_ended_at >= 0d && Date.getYearsSince(macro.war_ended_at) < 3 && socialClass == SocialClass.Labour)
            shift += Mathf.Min(6f, macro.veteran_share * 300f);
        if (macro.pension_unpaid && socialClass == SocialClass.Army) shift += 6f;
        if (macro.war_debt_policy == "austerity" && macro.war_debt_years > 0)
            shift += socialClass switch
            {
                SocialClass.Labour => 4f,
                SocialClass.Citizen => 3f,
                SocialClass.Peasant => 2f,
                _ => 0f
            };
        if (macro.reconstruction > 0L && socialClass is SocialClass.Citizen or SocialClass.Peasant) shift += 2f;
        return shift;
    }

    public static void LegitimacyItems(Empire empire, List<(string key, int value)> items)
    {
        float weariness = Weariness(empire);
        if (weariness > 50f) items.Add(("legitimacy_war_weariness", -Mathf.RoundToInt((weariness - 50f) / 3f)));
    }

    #endregion
}
