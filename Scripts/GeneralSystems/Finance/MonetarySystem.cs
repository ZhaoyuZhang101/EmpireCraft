using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 近代金融(用户 2026-12-20 "还有金融体系央行什么的")。以前国家借钱只向本国百姓借，利息照固定的式子，违约了一年借不到就完了，
// 没有币值、没有央行、没有银行。现在掌握"银行"、进了工业时代的帝国：
//   1. 设中央银行，每年定利率(中性利率加通胀偏离、景气冷热，打仗压低)：利率低于中性给景气加热、推高通胀，高于中性降温；
//      萧条里把利率压到很低(信用货币)，有机会早一年复苏；利率偏离中性的部分传到国债年息上；
//   2. 币制：设央行时多半实行金本位(这个时代以前)——物价稳、国债便宜、不能印钞，萧条里利率压不下去、还会通缩拖长萧条；
//      总体战、世界大战停兑，萧条满两年有机会放弃(货币贬值、早一年复苏)，原子时代各国都改信用货币；战后安定了有机会回到金本位；
//   3. 通胀：信用货币看景气、利率、印钞、打仗、战后通胀还债。国库见底又借不到钱时央行垫钱(印钞，一年至多半年经常收入)，
//      通胀跟着涨；通胀稀释国债本金；物价涨过八成工人市民农民官吏添怨；恶性通胀(一年翻半倍以上)民间积蓄蒸发、民心大失，
//      连着两年就币制改革；
//   4. 信用：废债重组、拖欠利息都扣信用，信用越低国债越贵，按时付息慢慢回升；废债那年民心、正统受损、商人资本家怨，
//      工业国随之陷入金融恐慌；
//   5. 银行：景气好时健康，崩盘、萧条、骤然加息、废债、恶性通胀、战败都伤银行，太弱就挤兑——
//      央行出手救市(花钱或印钞，工人骂替银行家埋单)，不救就银行倒闭：民间存款、公司资本没了几成，经济陷入恐慌；
//   6. 外债：本国百姓借不够时，向信用好、库银多、不在交战、没被禁运的外国借(同一阵营优先)，利息还给对方国库；
//      赖了外国的债，债主记恨多年、对方银行也受损。
// 数值在 ModernRules.json 的 economy.finance(见 MacroRules)。
public static class MonetarySystem
{
    private static FinanceRules R => MacroRules.Finance;
    private const int Depression = 5;

    public static MacroEconomyState Of(Empire empire)
    {
        ConstitutionalEconomyState state = empire?.data?.constitutional_economy;
        return state == null ? null : state.macro ??= new MacroEconomyState();
    }

    // 国债按国结算：只有帝国本国(核心国)算帝国的信用与币制
    public static MacroEconomyState Of(Kingdom kingdom) =>
        kingdom?.GetEmpire() is Empire empire && empire.CoreKingdom == kingdom ? Of(empire) : null;

    private static int Era(Empire empire) => TechnologySystem.GetEraTier(InstitutionSystem.GetPrimaryCulture(empire));

    public static bool HasCentralBank(Empire empire) => Of(empire) is { central_bank_since: >= 0d };
    public static bool GoldStandard(Empire empire) => Of(empire) is { central_bank_since: >= 0d, gold_standard: true };
    public static bool Fiat(Empire empire) => Of(empire) is { central_bank_since: >= 0d, gold_standard: false };
    public static bool Hyperinflation(Empire empire) => Of(empire) is { hyperinflation_since: >= 0d };
    public static bool DefaultedWithin(Empire empire, float years) =>
        Of(empire) is { default_at: >= 0d } macro && Date.getYearsSince(macro.default_at) < years;

    private static bool CanFoundBank(Empire empire) =>
        Era(empire) >= R.central_bank_era && TechnologySystem.HasTech(InstitutionSystem.GetPrimaryCulture(empire), "banking");

    #region 国债接口(见 StateDebtSystem)

    // 加在国债年息上的部分：信用、金本位、央行利率
    public static float BondPremium(Kingdom kingdom)
    {
        MacroEconomyState macro = Of(kingdom);
        if (macro == null) return 0f;
        bool bank = macro.central_bank_since >= 0d;
        return MacroRules.RatePremium(R, Credit(kingdom), bank && macro.gold_standard, bank ? macro.policy_rate : -1f);
    }

    // 实际信用(信用分扣掉欠债的负担)：帝国本国才有，别的国为 0
    public static float Credit(Kingdom kingdom)
    {
        MacroEconomyState macro = Of(kingdom);
        if (macro == null) return 0f;
        long income = Math.Max(1L, StateDebtSystem.AnnualStableIncome(kingdom));
        return MacroRules.EffectiveCredit(R, macro.credit, StateDebtSystem.Outstanding(kingdom) / (float)income);
    }

    public static bool CanPrint(Kingdom kingdom) => Of(kingdom) is { central_bank_since: >= 0d, gold_standard: false };

    // 国库不够又借不到：信用货币的央行垫钱，返回垫了多少(钞票没人收了就不垫)
    public static long Print(Kingdom kingdom, long need)
    {
        MacroEconomyState macro = Of(kingdom);
        if (macro == null || macro.central_bank_since < 0d || macro.gold_standard || need <= 0L) return 0L;
        if (macro.inflation >= R.hyperinflation * 2f) return 0L;
        long cap = (long)(StateDebtSystem.AnnualStableIncome(kingdom) * (double)R.print_cap_years) - macro.printed_this_year;
        long amount = Math.Min(need, cap);
        if (amount < 10L) return 0L;
        macro.printed_this_year += amount;
        return amount;
    }

    public static void OnMissedPayment(Kingdom kingdom)
    {
        MacroEconomyState macro = Of(kingdom);
        if (macro != null) macro.credit = Mathf.Max(0f, macro.credit - R.credit_missed);
    }

    // 废债重组：before → after；foreignCuts 是各外国债主被削掉的本金
    public static void OnRestructure(Kingdom kingdom, long before, long after, List<(long lender, long cut)> foreignCuts)
    {
        MacroEconomyState macro = Of(kingdom);
        Empire empire = kingdom?.GetEmpire();
        if (macro == null || empire == null || World.world == null) return;
        double now = World.world.getCurWorldTime();
        macro.credit = Mathf.Max(0f, macro.credit - R.credit_restructure);
        macro.default_at = now;
        macro.defaults++;
        macro.restructured_this_year += Math.Max(0L, before - after);
        PartyFinanceSystem.Adjust(empire, "approval_default", -8f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Merchant, 8f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Capitalist, 6f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Citizen, 5f);
        RevolutionSystem.Shock(empire, 4f);
        empire.AddMandate(-5);
        if (Era(empire) >= EconomicCycleSystem.IndustrialEra) EconomicCycleSystem.Shock(empire, "default");
        EventRecorder.Record(empire, string.Format(LM.Get("finance_default_history"), empire.GetEmpireFullName()));
        if (foreignCuts == null) return;
        foreach ((long lenderId, long cut) in foreignCuts)
        {
            Kingdom lender = World.world.kingdoms.get(lenderId);
            Empire creditor = lender?.GetEmpire();
            MacroEconomyState theirs = creditor?.CoreKingdom == lender ? Of(creditor) : null;
            if (theirs == null || cut <= 0L) continue;
            (theirs.foreign_defaults ??= new List<ForeignDefault>()).RemoveAll(entry => entry == null || entry.empire_id == empire.id);
            theirs.foreign_defaults.Add(new ForeignDefault { empire_id = empire.id, at = now, amount = cut });
            long income = Math.Max(1L, StateDebtSystem.AnnualStableIncome(lender));
            theirs.bank_health = Mathf.Clamp(theirs.bank_health - Mathf.Min(30f, cut / (float)income * 30f), 0f, 100f);
        }
    }

    // 外国债主：信用好、库银够、不在交战、没被禁运、没被这一家赖过账的帝国本国；同一阵营优先，库银多的优先
    public static (Kingdom lender, long amount) ForeignLender(Kingdom borrower, long need)
    {
        Empire own = borrower?.GetEmpire();
        MacroEconomyState mine = Of(borrower);
        if (own == null || mine == null || need <= 0L || Credit(borrower) < R.foreign_min_credit || ModClass.EMPIRE_MANAGER == null)
            return (null, 0L);
        BlocData bloc = WorldOrderSystem.BlocOf(borrower);
        Kingdom best = null;
        long bestSpare = 0L;
        bool bestAlly = false;
        foreach (Empire other in ModClass.EMPIRE_MANAGER.ToList())
        {
            Kingdom lender = other?.CoreKingdom;
            if (other == own || lender?.data == null || lender.isRekt() || !TreasurySystem.Enabled(lender)) continue;
            MacroEconomyState theirs = Of(other);
            if (theirs == null || theirs.central_bank_since < 0d || Credit(lender) < R.lender_credit) continue;
            if (lender.isInWarWith(borrower) || MarketSystem.Embargoed(borrower, lender)) continue;
            if (theirs.foreign_defaults?.Exists(entry => entry != null && entry.empire_id == own.id) == true) continue;
            long spare = lender.GetTreasuryBalance() - (long)(TreasurySystem.SafetyReserve(lender) * (double)R.lender_reserve);
            if (spare <= 0L) continue;
            bool ally = bloc != null && WorldOrderSystem.BlocOf(lender) == bloc;
            if (best != null && (bestAlly && !ally || bestAlly == ally && spare <= bestSpare)) continue;
            best = lender;
            bestSpare = spare;
            bestAlly = ally;
        }
        if (best == null) return (null, 0L);
        return (best, Math.Min(need, (long)(bestSpare * (double)R.lend_share)));
    }

    public static float ForeignRate(float domestic) => domestic + R.foreign_rate_spread;

    // 债主(main)记恨赖账的(target)
    public static int CreditorGrudge(Empire main, Empire target) =>
        main == null || target == null ? 0
            : Of(main)?.foreign_defaults?.Exists(entry => entry != null && entry.empire_id == target.id) == true ? R.grudge_opinion : 0;

    #endregion

    #region 年结

    // 每年(ConstitutionalEconomySystem 年结，先于景气)
    public static void Yearly(Empire empire, ConstitutionalEconomyState state)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null || state == null || World.world == null) return;
        MacroEconomyState macro = state.macro ??= new MacroEconomyState();
        double now = World.world.getCurWorldTime();
        if (macro.default_at < 0d || Date.getYearsSince(macro.default_at) >= 1)
            macro.credit = Mathf.Min(100f, macro.credit + R.credit_recovery);
        macro.foreign_defaults?.RemoveAll(entry => entry == null || entry.at < 0d || Date.getYearsSince(entry.at) >= R.grudge_years);
        if (TransmigrantSystem.Governs(empire)) return;
        if (macro.central_bank_since < 0d)
        {
            if (!CanFoundBank(empire)) return;
            Found(empire, state, macro, now);
        }
        int phase = state.cycle_phase;
        bool war = CorpsSystem.IsAtWar(core);
        float totalWar = war ? CorpsSystem.TotalWar(core) : 0f;
        UpdateStandard(empire, state, macro, Era(empire), totalWar, now);

        macro.policy_rate_last = macro.policy_rate;
        macro.policy_rate = MacroRules.PolicyRate(R, macro.policy_rate, macro.inflation, phase, war, macro.gold_standard);
        if (EconomicCycleSystem.Applies(empire))
        {
            if (phase is 1 or 2 or 3)
                state.cycle_heat = Mathf.Clamp(state.cycle_heat + MacroRules.HeatShift(R, macro.policy_rate), 0f, 100f);
            else if (phase == Depression && !macro.gold_standard && macro.policy_rate <= R.easy_money_rate &&
                     state.cycle_depression_years > 1 && UnityEngine.Random.value < R.easy_money_recovery)
                state.cycle_depression_years--;
            // 金本位下的通缩：欠债的越欠越重，萧条拖长
            else if (phase == Depression && macro.gold_standard && macro.inflation < -0.02f && UnityEngine.Random.value < 0.25f)
                state.cycle_depression_years++;
        }

        long income = Math.Max(1L, StateDebtSystem.AnnualStableIncome(core));
        bool inflate = macro.war_debt_policy == "inflate" && macro.war_debt_years > 0;
        float inflation = MacroRules.Inflation(R, macro.gold_standard, phase, macro.policy_rate, macro.printed_this_year / (float)income,
            totalWar, war, inflate, UnityEngine.Random.Range(-0.01f, 0.01f));
        // 计划经济管着物价：涨得慢，缺货顶上(见 MarketRegimeSystem)
        if (MarketRegimeSystem.PlannedEconomy(state)) inflation *= 0.5f;
        macro.inflation = inflation;
        Remember(macro.rate_history ??= new List<float>(), macro.policy_rate);
        Remember(macro.inflation_history ??= new List<float>(), inflation);
        macro.price_level = Mathf.Clamp(macro.price_level * (1f + inflation), 0.01f, 1e9f);
        macro.printed_total += macro.printed_this_year;
        macro.printed_this_year = 0L;
        if (inflation > 0f) ErodeDebts(core, inflation);
        UpdateHyperinflation(empire, macro, inflation, now);
        Banks(empire, state, macro, phase, income, now);
    }

    private static void Remember(List<float> history, float value)
    {
        history.Add(value);
        if (history.Count > MacroEconomyState.HistoryYears) history.RemoveRange(0, history.Count - MacroEconomyState.HistoryYears);
    }

    private static void Found(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, double now)
    {
        macro.central_bank_since = now;
        macro.policy_rate = R.neutral_rate;
        macro.policy_rate_last = R.neutral_rate;
        macro.price_level = 1f;
        macro.inflation = 0f;
        macro.bank_health = 70f;
        bool gold = Era(empire) <= R.gold_adopt_max_era && !MarketRegimeSystem.PlannedEconomy(state) &&
                    UnityEngine.Random.value < R.gold_adopt_chance;
        if (gold) AdoptGold(macro, now);
        string text = string.Format(LM.Get(gold ? "finance_central_bank_gold_history" : "finance_central_bank_history"), empire.GetEmpireFullName());
        // 新立之国(分出来的、改朝换代的)开国就设，只记流水；立国久的改革币制才上大事
        if (empire.data.created_time >= 0d && Date.getYearsSince(empire.data.created_time) < 10d) EventRecorder.RecordRoutine(empire, text);
        else EventRecorder.Record(empire, text);
    }

    private static void AdoptGold(MacroEconomyState macro, double now)
    {
        macro.gold_standard = true;
        macro.gold_standard_since = now;
    }

    private static void UpdateStandard(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, int era, float totalWar,
        double now)
    {
        Kingdom core = empire.CoreKingdom;
        if (macro.gold_standard)
        {
            string why = null;
            if (era >= R.gold_end_era) why = "era";
            else if (totalWar >= 0.5f || WorldOrderSystem.InWorldWar(core)) why = "war";
            else if (MarketRegimeSystem.PlannedEconomy(state) || macro.default_at >= 0d && Date.getYearsSince(macro.default_at) < 1) why = "crisis";
            else if (state.cycle_phase == Depression && state.cycle_phase_since >= 0d && Date.getYearsSince(state.cycle_phase_since) >= 2 &&
                     UnityEngine.Random.value < R.gold_leave_depression * (WorldOrderSystem.WorldDepression ? 2f : 1f))
                why = "depression";
            if (why != null) LeaveGold(empire, state, macro, why, now);
            return;
        }
        // 战后安定了回到金本位(还没到改行信用货币的时代)
        if (era >= R.gold_end_era || macro.gold_left_at < 0d || Date.getYearsSince(macro.gold_left_at) < 5) return;
        if (MarketRegimeSystem.PlannedEconomy(state) || CorpsSystem.IsAtWar(core) || state.cycle_phase is not (1 or 2)) return;
        if (macro.inflation < -0.02f || macro.inflation > 0.05f || macro.credit < 50f || UnityEngine.Random.value >= 0.15f) return;
        AdoptGold(macro, now);
        EventRecorder.Record(empire, string.Format(LM.Get("finance_gold_return_history"), empire.GetEmpireFullName()));
    }

    private static void LeaveGold(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, string why, double now)
    {
        macro.gold_standard = false;
        macro.gold_left_at = now;
        if (why != "era")
        {
            macro.credit = Mathf.Max(0f, macro.credit - 5f);
            macro.price_level *= 1.05f;
        }
        // 货币贬值，出口好卖，萧条早一年过去
        if (state.cycle_phase == Depression && state.cycle_depression_years > 1) state.cycle_depression_years--;
        string key = why switch
        {
            "war" => "finance_gold_suspend_history",
            "era" => "finance_fiat_era_history",
            _ => "finance_gold_leave_history"
        };
        EventRecorder.Record(empire, string.Format(LM.Get(key), empire.GetEmpireFullName()));
    }

    private static void ErodeDebts(Kingdom core, float inflation)
    {
        List<StateBond> bonds = StateDebtSystem.Bonds(core);
        if (bonds == null) return;
        foreach (StateBond bond in bonds) bond.principal = MacroRules.Eroded(bond.principal, inflation);
        bonds.RemoveAll(bond => bond.principal <= 0L);
    }

    private static void UpdateHyperinflation(Empire empire, MacroEconomyState macro, float inflation, double now)
    {
        if (inflation < R.hyperinflation)
        {
            if (macro.hyperinflation_since < 0d) return;
            macro.hyperinflation_since = -1d;
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("finance_hyperinflation_end_history"), empire.GetEmpireFullName()));
            return;
        }
        bool start = macro.hyperinflation_since < 0d;
        if (start) macro.hyperinflation_since = now;
        float loss = MacroRules.SavingsLoss(R, inflation);
        if (loss > 0f) WipeSavings(empire, loss);
        PartyFinanceSystem.Adjust(empire, "approval_hyperinflation", -10f);
        RevolutionSystem.Shock(empire, 8f);
        empire.AddMandate(-5);
        string name = empire.GetEmpireFullName();
        if (start)
        {
            EventRecorder.Record(empire, string.Format(LM.Get("finance_hyperinflation_history"), name, Mathf.RoundToInt(inflation * 100f)));
            return;
        }
        // 连着两年：废旧币、发新币，物价重新算起，信用再扣一截
        if (Date.getYearsSince(macro.hyperinflation_since) < 2) return;
        macro.hyperinflation_since = -1d;
        macro.price_level = 1f;
        macro.inflation = R.base_inflation;
        macro.credit = Mathf.Max(0f, macro.credit - 10f);
        EventRecorder.Record(empire, string.Format(LM.Get("finance_currency_reform_history"), name));
    }

    private static IEnumerable<Kingdom> Realm(Empire empire)
    {
        if (empire.kingdoms_hashset == null) yield return empire.CoreKingdom;
        else
            foreach (Kingdom kingdom in empire.kingdoms_hashset)
                if (kingdom?.data != null && !kingdom.isRekt()) yield return kingdom;
    }

    // 民间存款蒸发：各城百姓手里的现金没了几成
    private static void WipeSavings(Empire empire, float share)
    {
        foreach (Kingdom kingdom in Realm(empire))
            foreach (City city in kingdom.cities ?? new List<City>())
            {
                if (city?.data == null || city.isRekt()) continue;
                CityPopulationData data = CityPopulationSystem.Get(city);
                long cash = EnterpriseSystem.Cash(data);
                if (cash > 0L) EnterpriseSystem.TakeCash(data, (long)(cash * (double)share));
            }
    }

    private static void Banks(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, int phase, long income, double now)
    {
        float hike = macro.policy_rate_last >= 0f ? macro.policy_rate - macro.policy_rate_last : 0f;
        float restructured = macro.restructured_this_year / (float)Math.Max(1L, income);
        macro.restructured_this_year = 0L;
        bool lost = macro.war_lost && macro.war_ended_at >= 0d && Date.getYearsSince(macro.war_ended_at) < 1;
        macro.bank_health = Mathf.Clamp(macro.bank_health +
            MacroRules.BankDrift(phase, hike, restructured, macro.hyperinflation_since >= 0d, lost), 0f, 100f);
        if (macro.bank_run_at >= 0d && Date.getYearsSince(macro.bank_run_at) < 3) return;
        if (UnityEngine.Random.value >= MacroRules.RunChance(R, macro.bank_health)) return;
        BankRun(empire, state, macro, income, now);
    }

    // 央行肯不肯救：原子时代以前的大多看着银行倒，经济偏左的、计划经济的多半救
    // 挤兑时央行出手的机会(国库拿不出、又不能印钞为 0；1 以上为必救)：计划经济必救，现代以后多半救，左翼政府更肯救。国库·币制页同用
    public static float BailOdds(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        MacroEconomyState macro = Of(empire);
        if (core?.data == null || macro == null) return 0f;
        long cost = Math.Max(10L, (long)(Math.Max(1L, StateDebtSystem.AnnualStableIncome(core)) * (double)R.bailout_years));
        bool canPay = core.GetTreasuryBalance() - TreasurySystem.SafetyReserve(core) / 4 >= cost;
        bool canPrint = !macro.gold_standard && macro.inflation < R.hyperinflation;
        if (!canPay && !canPrint) return 0f;
        if (MarketRegimeSystem.PlannedEconomy(empire.data.constitutional_economy)) return 2f;
        float chance = Era(empire) >= 9 ? 0.85f : 0.3f;
        if (GovernmentProgramSystem.Position(empire) is Vector2 at && at.x <= 0f) chance += 0.3f;
        return chance;
    }

    private static void BankRun(Empire empire, ConstitutionalEconomyState state, MacroEconomyState macro, long income, double now)
    {
        Kingdom core = empire.CoreKingdom;
        macro.bank_run_at = now;
        macro.bank_runs++;
        string name = empire.GetEmpireFullName();
        long cost = Math.Max(10L, (long)(income * (double)R.bailout_years));
        bool canPay = core.GetTreasuryBalance() - TreasurySystem.SafetyReserve(core) / 4 >= cost;
        bool canPrint = !macro.gold_standard && macro.inflation < R.hyperinflation;
        float odds = canPay || canPrint ? BailOdds(empire) : 0f;
        if (odds >= 1f || odds > 0f && UnityEngine.Random.value < odds)
        {
            if (canPay) core.SubMoney((int)Math.Min(int.MaxValue, cost), TreasuryCategory.Policy);
            else macro.printed_this_year += cost;
            macro.bank_health = 55f;
            ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, 4f);
            ClaimPolicySystem.AddGrievance(empire, SocialClass.Citizen, 2f);
            PartyFinanceSystem.Adjust(empire, "approval_bank_bailout", -4f);
            EventRecorder.Record(empire, string.Format(LM.Get("finance_bank_bailout_history"), name));
            return;
        }
        WipeSavings(empire, R.run_savings_loss);
        foreach (CompanyData company in CompanySystem.All)
            if (company != null && company.capital > 0f && CompanySystem.RealmOf(company) == empire)
                company.capital *= 1f - R.run_capital_loss;
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Citizen, 10f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Merchant, 8f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Capitalist, 8f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, 4f);
        PartyFinanceSystem.Adjust(empire, "approval_bank_run", -10f);
        RevolutionSystem.Shock(empire, 5f);
        macro.bank_health = 45f;
        // 市面跟着崩盘的，史书记"市面崩盘：银行挤兑……"那一条(见 EconomicCycleSystem.Crash)，不重记
        if (state.cycle_phase is not (4 or Depression) && EconomicCycleSystem.Applies(empire))
        {
            EconomicCycleSystem.Shock(empire, "bank_run");
            return;
        }
        if (state.cycle_phase == Depression) state.cycle_depression_years++;
        EventRecorder.Record(empire, string.Format(LM.Get("finance_bank_run_history"), name));
    }

    #endregion

    #region 民心与正统

    // 阶层怨气(InstitutionSystem 年度阶层怨气的近代那一项)：通胀吃掉工钱和俸禄，通缩压垮欠债的农民，废债后商人资本家不安
    public static float GrievanceShift(Empire empire, SocialClass socialClass)
    {
        MacroEconomyState macro = Of(empire);
        if (macro == null || macro.central_bank_since < 0d) return 0f;
        float shift = 0f;
        if (macro.inflation > R.grievance_inflation)
        {
            float over = Mathf.Min(15f, (macro.inflation - R.grievance_inflation) * 50f);
            shift += socialClass switch
            {
                SocialClass.Labour or SocialClass.Citizen => over,
                SocialClass.Peasant => over * 0.6f,
                SocialClass.Officer or SocialClass.Intellectual => over * 0.5f,
                _ => 0f
            };
        }
        else if (macro.inflation < -0.02f)
        {
            float deflation = Mathf.Min(8f, (-0.02f - macro.inflation) * 150f);
            shift += socialClass switch
            {
                SocialClass.Peasant => deflation,
                SocialClass.Labour => deflation * 0.6f,
                SocialClass.Merchant => deflation * 0.5f,
                _ => 0f
            };
        }
        if (macro.default_at >= 0d && Date.getYearsSince(macro.default_at) < 2 &&
            socialClass is SocialClass.Merchant or SocialClass.Capitalist)
            shift += 4f;
        return shift;
    }

    // 近代正统的几项(见 ModernLegitimacy)
    public static void LegitimacyItems(Empire empire, List<(string key, int value)> items)
    {
        if (Hyperinflation(empire)) items.Add(("legitimacy_hyperinflation", -15));
        if (DefaultedWithin(empire, 2f)) items.Add(("legitimacy_default", -8));
    }

    #endregion
}
