using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国库的「币制」签(参考稿 fin1，用户 2026-12-20 认可)：一页答"钱值不值钱，借不借得到"。
// 页首币制、央行利率、通胀、国债信用四项；下面币制、利率与物价、国债(谁借给谁)、银行四张卡。数都出自 MonetarySystem
public sealed partial class TreasuryPage
{
    private const int Currency = 5;
    private static readonly Color32 RateTone = ShellColors.Hex(0xB08A3E), InflationTone = ShellColors.Hex(0x8FB8BC);
    private static readonly Color32 PeopleTone = ShellColors.Hex(0x8A7434), CompanyTone = ShellColors.Hex(0x3D5590), ForeignTone = ShellColors.Hex(0x9C3328);

    private MacroEconomyState Macro => MonetarySystem.Of(_empire);
    private static string Rate(float rate) => (rate * 100f).ToString("0.0") + "%";
    private static string SignedRate(float rate) => (rate > 0.0005f ? "+" : rate < -0.0005f ? "−" : "±") + (Mathf.Abs(rate) * 100f).ToString("0.0") + "%";

    private void DrawCurrency(Pane page, float top)
    {
        MacroEconomyState macro = Macro;
        FinanceRules rules = MacroRules.Finance;
        bool bank = macro.central_bank_since >= 0d, gold = bank && macro.gold_standard;
        string standard = !bank ? T("fin_ui_no_bank") : gold ? T("fin_ui_gold") : T("fin_ui_fiat");
        float credit = MonetarySystem.Credit(_core);
        bool borrow = credit >= rules.foreign_min_credit;
        float y = page.Kpis(top,
            K("ingots", T("fin_ui_standard"), standard, bank ? ShellColors.Gold : ShellColors.Muted,
                !bank ? T("fin_ui_no_bank_note") : gold ? T("fin_ui_gold_note") : T("fin_ui_fiat_note"), true),
            K("scales", T("fin_ui_rate"), bank ? Rate(macro.policy_rate) : "—", ShellColors.Text, TF("fin_ui_neutral", Rate(rules.neutral_rate))),
            K("stock_chart", T("fin_ui_inflation"), bank ? SignedRate(macro.inflation) : "—", !bank ? ShellColors.Muted : InflationColor(macro.inflation, rules),
                bank ? TF("fin_ui_price", macro.price_level.ToString("0.00")) : null),
            K("seal", T("fin_ui_credit"), Mathf.RoundToInt(credit).ToString(), CreditColor(credit, rules),
                borrow ? T("fin_ui_can_borrow_abroad") : T("fin_ui_no_borrow_abroad"),
                tip: TF("fin_ui_credit_tip", Mathf.RoundToInt(macro.credit), Mathf.RoundToInt(macro.credit - credit), rules.debt_burden_credit.ToString("0.#"))));
        float width = (page.W - 8f) / 2f, height = (page.H - 26f - y - 8f) / 2f;
        DrawStandard(page, 0f, y, width, height, macro, rules, bank, gold);
        DrawRates(page, width + 8f, y, width, height, macro, rules, bank);
        DrawLenders(page, 0f, y + height + 8f, width, height, macro, rules);
        DrawBanks(page, width + 8f, y + height + 8f, width, height, macro, rules, bank);
        page.Hint(TF("fin_ui_hint", Pc(rules.hyperinflation)));
    }

    private static Color32 InflationColor(float inflation, FinanceRules rules) =>
        inflation >= rules.hyperinflation ? ShellColors.Red : inflation >= rules.grievance_inflation ? ShellColors.Orange
        : inflation < -0.02f ? ShellColors.Orange : ShellColors.Green;

    private static Color32 CreditColor(float credit, FinanceRules rules) =>
        credit < rules.foreign_min_credit ? ShellColors.Red : credit < rules.lender_credit ? ShellColors.Orange : ShellColors.Green;

    private static Color32 CreditTag(float credit, FinanceRules rules) =>
        credit < rules.foreign_min_credit ? TagRed : credit < rules.lender_credit ? TagOrange : TagGreen;

    // ───────── 币制 ─────────
    private void DrawStandard(Pane page, float x, float y, float width, float height, MacroEconomyState macro, FinanceRules rules, bool bank, bool gold)
    {
        double since = gold ? macro.gold_standard_since : macro.central_bank_since;
        Pane card = page.TagCard(x, y, width, height, T("fin_ui_standard"), "ingots",
            (!bank ? T("fin_ui_no_bank") : gold ? T("fin_ui_gold") : T("fin_ui_fiat"), bank ? TagGold : TagPlain),
            (bank && since >= 0d ? TF("fin_ui_since_year", Date.getYear(since)) : null, TagPlain));
        float cell = (card.W - 6f) / 2f;
        card.Tile(0f, 0f, cell, 96f, "ingots", T("fin_ui_gold"), T("fin_ui_stable"), gold ? ShellColors.Gold : ShellColors.Muted, gold,
            body: TF("fin_ui_tip_gold", Rate(rules.gold_rate_floor)));
        card.Tile(cell + 6f, 0f, cell, 96f, "paper_sheet", T("fin_ui_fiat"), T("fin_ui_fiat_note"), bank && !gold ? ShellColors.Gold : ShellColors.Muted, bank && !gold,
            body: TF("fin_ui_tip_fiat", rules.print_cap_years.ToString("0.#")));
        float at = 104f;
        float premium = MonetarySystem.BondPremium(_core);
        at += card.Block(0f, at, card.W, new[]
        {
            R("scales", T("fin_ui_rate_floor"), gold ? Rate(rules.gold_rate_floor) : "—", gold ? ShellColors.Text : ShellColors.Muted),
            R("paper_sheet", T("fin_ui_print"), bank && !gold ? TF("fin_ui_print_cap", rules.print_cap_years.ToString("0.#")) : T("fin_ui_cannot"),
                bank && !gold ? ShellColors.Orange : ShellColors.Muted),
            R("seal", T("fin_ui_bond_premium"), SignedRate(premium), premium > 0.0005f ? ShellColors.Red : premium < -0.0005f ? ShellColors.Green : ShellColors.Text,
                T("fin_ui_bond_premium_tip"))
        }) + 6f;
        card.Verdict(0f, at, card.W, !bank ? T("fin_ui_verdict_no_bank") : gold ? T("fin_ui_verdict_gold") : T("fin_ui_verdict_fiat"));
    }

    // ───────── 利率与物价 ─────────
    private void DrawRates(Pane page, float x, float y, float width, float height, MacroEconomyState macro, FinanceRules rules, bool bank)
    {
        int phase = EconomicCycleSystem.Phase(_empire);
        bool control = MarketRegimeSystem.Controlled(_empire);
        float heat = bank ? MacroRules.HeatShift(rules, macro.policy_rate) : 0f;
        Pane card = page.TagCard(x, y, width, height, T("fin_ui_rate_card"), "stock_chart",
            (control ? T("market_ui_controlled") : EconomicCycleSystem.PhaseName(phase), control ? TagCyan : phase >= EconomicCycleSystem.Panic ? TagRed
                : phase == EconomicCycleSystem.Overheat ? TagOrange : TagGreen),
            (bank ? TF("fin_ui_heat", PageBits.Signed(heat)) : null, TagPlain));
        if (!bank)
        {
            card.Empty("stock_chart", T("fin_ui_verdict_no_bank"));
            return;
        }
        float chart = Mathf.Max(56f, card.H - 20f - 4f - BlockHeight(1) - 6f - 22f - 4f);
        TwoLines(card, 0f, 0f, card.W, chart, macro.rate_history, macro.inflation_history);
        float at = chart + 4f;
        at += card.Legend(0f, at, card.W, new[]
        {
            (TF("fin_ui_rate_legend", Rate(macro.policy_rate)), RateTone),
            (TF("fin_ui_inflation_legend", SignedRate(macro.inflation)), InflationTone)
        }) + 4f;
        string effect = heat > 0.05f ? T("fin_ui_heating") : heat < -0.05f ? T("fin_ui_cooling") : T("fin_ui_neutral_effect");
        at += card.Block(0f, at, card.W, new[] { R("heat_flag", T("fin_ui_market"), effect, heat > 0.05f ? ShellColors.Green : heat < -0.05f ? ShellColors.Orange : ShellColors.Text) }) + 6f;
        bool hyper = macro.hyperinflation_since >= 0d;
        string verdict = hyper ? T("fin_ui_verdict_hyper")
            : macro.inflation >= rules.grievance_inflation ? TF("fin_ui_verdict_high_inflation", Pc(rules.grievance_inflation))
            : macro.gold_standard && macro.inflation < -0.02f ? T("fin_ui_verdict_deflation")
            : TF("fin_ui_verdict_rate", rules.heat_per_rate_point.ToString("0.#"));
        card.Verdict(0f, at, card.W, verdict, hyper || macro.inflation >= rules.grievance_inflation);
    }

    // 两条走势同一把尺：利率画成面、通胀画成线；跌破零(通缩)另画零线
    private static void TwoLines(Pane card, float x, float y, float width, float height, List<float> rates, List<float> inflation)
    {
        Pane area = card.Sub(x, y, width, height, "Rates");
        for (float line = 0f; line < height; line += Mathf.Max(16f, height / 4f))
            for (float at = 0f; at < width; at += 16f) area.Fill(at, line, 8f, 2f, ShellColors.Alpha(ShellColors.Rule, 0.6f));
        area.Fill(0f, height - 2f, width, 2f, ShellColors.Rule);
        int count = Mathf.Max(rates?.Count ?? 0, inflation?.Count ?? 0);
        if (count < 2)
        {
            area.Text(T("market_ui_no_history"), 0f, 0f, width, height, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        IEnumerable<float> all = (rates ?? new List<float>()).Concat(inflation ?? new List<float>());
        float low = Mathf.Min(0f, all.Min()), high = Mathf.Max(0.05f, all.Max());
        float span = Mathf.Max(0.0001f, high - low);
        float Level(float value) => Mathf.Round((value - low) / span * (height - 6f) / 2f) * 2f;
        if (low < 0f) area.Fill(0f, height - Level(0f), width, 2f, ShellColors.Muted);
        float step = Mathf.Max(4f, Mathf.Round(width / 220f) * 2f);
        for (float at = 0f; at < width; at += step)
        {
            float wide = Mathf.Min(step, width - at);
            if (rates is { Count: >= 2 })
            {
                float tall = Mathf.Max(2f, Level(Sample(rates, (at + step / 2f) / width)));
                area.Fade(at, height - tall, wide, tall, RateTone, ShellColors.Shade(RateTone, 0.4f), false);
                area.Fill(at, height - tall, wide, 2f, ShellColors.Shade(RateTone, 1.5f));
            }
            if (inflation is { Count: >= 2 })
                area.Fill(at, height - 2f - Level(Sample(inflation, (at + step / 2f) / width)), wide, 2f, InflationTone);
        }
    }

    private static float Sample(List<float> values, float share)
    {
        float spot = Mathf.Clamp01(share) * (values.Count - 1);
        int left = Mathf.Min((int)spot, values.Count - 2);
        return Mathf.Lerp(values[left], values[left + 1], spot - left);
    }

    // ───────── 国债：谁借给谁 ─────────
    private void DrawLenders(Pane page, float x, float y, float width, float height, MacroEconomyState macro, FinanceRules rules)
    {
        List<StateBond> bonds = (StateDebtSystem.Bonds(_core) ?? new List<StateBond>()).Where(bond => bond != null && bond.principal > 0L).ToList();
        long people = bonds.Where(bond => bond.lender_kingdom_id < 0L && bond.company_id <= 0).Sum(bond => bond.principal);
        long companies = bonds.Where(bond => bond.lender_kingdom_id < 0L && bond.company_id > 0).Sum(bond => bond.principal);
        long foreign = bonds.Where(bond => bond.lender_kingdom_id >= 0L).Sum(bond => bond.principal);
        long total = people + companies + foreign;
        float credit = MonetarySystem.Credit(_core);
        Pane card = page.TagCard(x, y, width, height, T("state_debt"), "cash_coins",
            (TF("fin_ui_credit_tag", Mathf.RoundToInt(credit)), CreditTag(credit, rules)), (MoneyDisplay.Format(total), TagPlain));
        if (total <= 0L)
        {
            card.Empty("cash_coins", T("fin_ui_no_debt"));
            return;
        }
        card.Shares(0f, 0f, card.W, 14f, new[] { (people / (float)total, PeopleTone), (companies / (float)total, CompanyTone), (foreign / (float)total, ForeignTone) });
        float at = 18f;
        at += card.Legend(0f, at, card.W, new[]
        {
            (T("fin_ui_people") + " " + Pc(people / (float)total), PeopleTone),
            (T("fin_ui_companies") + " " + Pc(companies / (float)total), CompanyTone),
            (T("fin_ui_foreign") + " " + Pc(foreign / (float)total), ForeignTone)
        }) + 4f;
        var rows = new List<Row>();
        if (people > 0L) rows.Add(R("people", T("fin_ui_people_row"), Amount(people, AverageRate(bonds, bond => bond.lender_kingdom_id < 0L && bond.company_id <= 0))));
        if (companies > 0L) rows.Add(R("factory", T("fin_ui_company_row"), Amount(companies, AverageRate(bonds, bond => bond.lender_kingdom_id < 0L && bond.company_id > 0))));
        BlocData bloc = WorldOrderSystem.BlocOf(_empire);
        int room = Mathf.Max(0, Mathf.FloorToInt((card.H - at - 6f - 40f - 6f) / RowHeight)) - rows.Count;
        foreach (IGrouping<long, StateBond> group in bonds.Where(bond => bond.lender_kingdom_id >= 0L).GroupBy(bond => bond.lender_kingdom_id)
                     .OrderByDescending(group => group.Sum(bond => bond.principal)).Take(Mathf.Max(0, room)))
        {
            Kingdom lender = World.world.kingdoms.get(group.Key);
            if (lender?.data == null) continue;
            long owed = group.Sum(bond => bond.principal);
            Row row = R(KingdomFlagSystem.FlagPicture(lender), lender.GetKingdomName(), Amount(owed, AverageRate(group.ToList(), _ => true)));
            if (bloc != null && WorldOrderSystem.BlocOf(lender) == bloc) row = row.WithTag(T("fin_ui_same_bloc"), TagCyan);
            rows.Add(row);
        }
        at += card.Block(0f, at, card.W, rows) + 6f;
        string verdict = credit < rules.foreign_min_credit ? TF("fin_ui_verdict_credit_low", Mathf.RoundToInt(rules.foreign_min_credit))
            : MonetarySystem.DefaultedWithin(_empire, rules.grudge_years) ? TF("fin_ui_verdict_defaulted", rules.grudge_years)
            : TF("fin_ui_verdict_credit", Mathf.RoundToInt(rules.foreign_min_credit));
        card.Verdict(0f, at, card.W, verdict, credit < rules.foreign_min_credit);
    }

    private static float AverageRate(List<StateBond> bonds, global::System.Func<StateBond, bool> which)
    {
        long sum = 0L;
        double weighted = 0d;
        foreach (StateBond bond in bonds)
        {
            if (!which(bond)) continue;
            sum += bond.principal;
            weighted += bond.principal * (double)bond.rate;
        }
        return sum <= 0L ? 0f : (float)(weighted / sum);
    }

    private static string Amount(long amount, float rate) => MoneyDisplay.Format(amount) + " · " + Rate(rate);

    // ───────── 银行 ─────────
    private void DrawBanks(Pane page, float x, float y, float width, float height, MacroEconomyState macro, FinanceRules rules, bool bank)
    {
        float health = macro.bank_health;
        bool danger = health < rules.run_threshold, weak = health < rules.run_threshold + 15f;
        Pane card = page.TagCard(x, y, width, height, T("fin_ui_bank"), "imperial_seal",
            (!bank ? T("fin_ui_no_bank") : danger ? T("fin_ui_bank_danger") : weak ? T("fin_ui_bank_weak") : T("fin_ui_bank_healthy"),
                !bank ? TagPlain : danger ? TagRed : weak ? TagOrange : TagGreen),
            (bank ? Mathf.RoundToInt(health).ToString() : null, TagPlain));
        if (!bank)
        {
            card.Empty("imperial_seal", T("fin_ui_verdict_no_bank"));
            return;
        }
        Gauge(card, 0f, 0f, card.W, 14f, health / 100f, danger ? ShellColors.Against : weak ? ShellColors.Hex(0xC07038) : ShellColors.For, rules.run_threshold / 100f);
        card.Text(TF("fin_ui_run_line", Mathf.RoundToInt(rules.run_threshold)), 0f, 16f, card.W / 2f, 18f, ShellColors.Muted, 13f);
        card.Text(TF("fin_ui_health", Mathf.RoundToInt(health)), card.W / 2f, 16f, card.W / 2f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        float at = 40f;
        float odds = MonetarySystem.BailOdds(_empire);
        at += card.Block(0f, at, card.W, new[]
        {
            R("heat_flag", T("fin_ui_drift_crash"), PerYear(MacroRules.BankDrift(EconomicCycleSystem.Panic, 0f, 0f, false, false)), ShellColors.Red),
            R("scales", T("fin_ui_drift_hike"), Points(MacroRules.BankDrift(1, 1f, 0f, false, false) - MacroRules.BankDrift(1, 0f, 0f, false, false)), ShellColors.Red),
            R("market", T("fin_ui_drift_boom"), PerYear(MacroRules.BankDrift(EconomicCycleSystem.Boom, 0f, 0f, false, false)), ShellColors.Green),
            R("stamp", T("fin_ui_on_run"), macro.bank_runs > 0 ? TF("fin_ui_runs", macro.bank_runs) : "", ShellColors.Muted, T("fin_ui_bailout_tip"))
                .WithTag(odds <= 0f ? T("fin_ui_no_bailout") : odds >= 1f ? T("fin_ui_bailout") : TF("fin_ui_bailout_odds", Pc(odds)), odds <= 0f ? TagRed : odds >= 0.5f ? TagGreen : TagOrange)
        }) + 6f;
        card.Verdict(0f, at, card.W, TF("fin_ui_verdict_bank", Mathf.RoundToInt(rules.run_threshold), Pc(rules.run_savings_loss)), danger);
    }

    private static string Points(float delta) => (delta > 0f ? "+" : delta < 0f ? "−" : "±") + Mathf.Abs(Mathf.Round(delta)).ToString("0");
    private static string PerYear(float delta) => Points(delta) + " / " + T("Year");

    // 一道进度条，外面黑边；mark 处一道金线(门槛)
    private static void Gauge(Pane pane, float x, float y, float width, float height, float share, Color32 color, float mark = -1f)
    {
        share = Mathf.Clamp01(share);
        pane.Shares(x, y, width, height, new[] { (share, color), (1f - share, ShellColors.Blank) });
        if (mark >= 0f) pane.Fill(x + 2f + (width - 4f) * Mathf.Clamp01(mark) - 1f, y - 3f, 2f, height + 6f, ShellColors.Gold);
    }
}
