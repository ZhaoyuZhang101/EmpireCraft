using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using UnityEngine;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国库的「预算」签(参考稿 fin2，用户 2026-12-20 认可)：一页答"钱先花在哪，仗打完怎么收拾"。
// 页首军备、民生、实业三份比重与厌战；下面三份比重(照执政纲领)、五年计划(市场经济为实业投资)、战后、军需四张卡。
// 数出自 NationalBudgetSystem、PostwarSystem；工业时代起才有预算(MacroEconomyState.budget_arms 定了才有这一签)
public sealed partial class TreasuryPage
{
    private const int Budget = 6;
    private static readonly Color32 ArmsTone = ShellColors.Hex(0x9C3328), WelfareTone = ShellColors.Hex(0x4C7A55), IndustryTone = ShellColors.Hex(0xB08A3E);

    private bool HasBudget => HasMarket && Macro is { budget_arms: >= 0f };

    private void DrawBudget(Pane page, float top)
    {
        MacroEconomyState macro = Macro;
        BudgetRules rules = MacroRules.Budget;
        PostwarRules postwar = MacroRules.Postwar;
        bool war = CorpsSystem.IsAtWar(_core);
        int peace = !war && macro.war_ended_at >= 0d ? Mathf.FloorToInt(Date.getYearsSince(macro.war_ended_at)) : -1;
        float arms = NationalBudgetSystem.ArmsShift(_core);
        float y = page.Kpis(top,
            K("swords", T("budget_ui_arms"), Pc(macro.budget_arms), ShellColors.Red, TF("budget_ui_arms_note", SignedPc(arms))),
            K("people", T("budget_ui_welfare"), Pc(macro.budget_welfare), ShellColors.Green,
                TF("budget_ui_welfare_note", macro.welfare_relief > 0.05f ? "−" + macro.welfare_relief.ToString("0.#") : "±0")),
            K("heavy_works", T("budget_ui_industry"), Pc(macro.budget_industry), ShellColors.Gold, TF("budget_ui_industry_note", Pc(macro.industry_share)), true),
            K("helmet", T("budget_ui_weariness"), Mathf.RoundToInt(macro.war_weariness).ToString(), WearyColor(macro.war_weariness, postwar),
                war ? T("budget_ui_at_war") : peace >= 0 ? TF("budget_ui_peace_years", peace) : null));
        float width = (page.W - 8f) / 2f, height = (page.H - 26f - y - 8f) / 2f;
        DrawSplit(page, 0f, y, width, height, macro, rules, war);
        if (MarketRegimeSystem.PlannedEconomy(_empire.data.constitutional_economy)) DrawPlan(page, width + 8f, y, width, height, macro, rules);
        else DrawInvestment(page, width + 8f, y, width, height, macro, rules);
        DrawAftermath(page, 0f, y + height + 8f, width, height, macro, postwar, war, peace);
        DrawSupply(page, width + 8f, y + height + 8f, width, height, macro, rules);
        page.Hint(T("budget_ui_hint"));
    }

    private static string SignedPc(float share) => Mathf.Abs(share) < 0.005f ? "±0" : (share > 0f ? "+" : "−") + Pc(Mathf.Abs(share));

    private static Color32 WearyColor(float weariness, PostwarRules rules) =>
        weariness >= rules.war_block_democracy ? ShellColors.Red : weariness >= rules.approval_from ? ShellColors.Orange : ShellColors.Text;

    // ───────── 三份比重 ─────────
    private void DrawSplit(Pane page, float x, float y, float width, float height, MacroEconomyState macro, BudgetRules rules, bool war)
    {
        FixedFaction ruling = PartySystem.IsActive(_empire) ? PartySystem.GetGovernmentParty(_empire) : null;
        Pane card = page.TagCard(x, y, width, height, T("budget_ui_split"), "scales",
            (T("budget_ui_by_program"), TagGold), (ruling?.Name ?? T("budget_ui_no_party"), TagPlain));
        card.Shares(0f, 0f, card.W, 18f, new[] { (macro.budget_arms, ArmsTone), (macro.budget_welfare, WelfareTone), (macro.budget_industry, IndustryTone) });
        float at = 22f;
        at += card.Legend(0f, at, card.W, new[]
        {
            (T("budget_ui_arms") + " " + Pc(macro.budget_arms), ArmsTone),
            (T("budget_ui_welfare") + " " + Pc(macro.budget_welfare), WelfareTone),
            (T("budget_ui_industry") + " " + Pc(macro.budget_industry), IndustryTone)
        }) + 6f;
        IdeologyPoint at2 = GovernmentProgramSystem.Position(_empire) ?? new IdeologyPoint(0f, 20f, 0f, 0f);
        bool planned = MarketRegimeSystem.PlannedEconomy(_empire.data.constitutional_economy);
        var rows = new List<Row>
        {
            R(ruling != null ? ShellArt.Emblem(ruling, _core) : ShellArt.Icon("staff"), T("budget_ui_program"),
                T(at2.E <= -20f ? "budget_ui_econ_left" : at2.E >= 20f ? "budget_ui_econ_right" : "budget_ui_econ_center") + " · " +
                T(at2.P >= 20f ? "budget_ui_auth" : at2.P <= -20f ? "budget_ui_lib" : "budget_ui_mid")),
            R("swords", T("budget_ui_war"), TF("budget_ui_war_arms", "+" + Pc(rules.war_arms)), war ? ShellColors.Orange : ShellColors.Muted),
            R("factory", T("budget_ui_planned"), TF("budget_ui_planned_industry", "+" + Pc(rules.planned_industry)), planned ? ShellColors.Gold : ShellColors.Muted)
        };
        if (macro.budget_last_arms >= 0f)
            rows.Add(R("calendar", T("budget_ui_last_year"), Mathf.RoundToInt(macro.budget_last_arms * 100f) + " · " +
                Mathf.RoundToInt(macro.budget_last_welfare * 100f) + " · " + Mathf.RoundToInt(macro.budget_last_industry * 100f), ShellColors.Muted));
        at += card.Block(0f, at, card.W, rows) + 6f;
        card.Verdict(0f, at, card.W, ruling != null ? T("budget_ui_verdict_split") : T("budget_ui_verdict_split_none"));
    }

    // ───────── 五年计划(计划经济) ─────────
    private void DrawPlan(Pane page, float x, float y, float width, float height, MacroEconomyState macro, BudgetRules rules)
    {
        bool active = !string.IsNullOrEmpty(macro.plan_kind);
        int period = macro.plans_done + (active ? 1 : 0);
        Pane card = page.TagCard(x, y, width, height, T("budget_ui_plan"), "calendar",
            (period > 0 ? TF("budget_ui_period", period) : null, TagGold),
            (active ? T("budget_plan_" + macro.plan_kind) : null, macro.plan_kind == NationalBudgetSystem.Heavy ? TagOrange : TagPlain));
        bool war = CorpsSystem.IsAtWar(_core);
        if (!active)
        {
            card.Empty("calendar", war ? T("budget_ui_plan_war") : T("budget_ui_plan_next"));
            return;
        }
        int year = macro.plan_since >= 0d ? Mathf.Clamp(Mathf.FloorToInt(Date.getYearsSince(macro.plan_since)) + 1, 1, 5) : 1;
        string record = macro.plan_record ?? "";
        var nodes = new List<(Sprite, string, string, bool, string)>();
        if (period > 1)
        {
            char last = record.Length > 0 ? record[record.Length - 1] : '0';
            nodes.Add((ShellArt.Icon(PlanIcon(null)), TF("budget_ui_period", period - 1),
                last == '1' ? T("budget_ui_done") : last == '2' ? T("budget_ui_interrupted") : T("budget_ui_failed"), false, null));
        }
        nodes.Add((ShellArt.Icon(PlanIcon(macro.plan_kind)), TF("budget_ui_period", period), TF("budget_ui_year_n", year), true, T("budget_plan_" + macro.plan_kind)));
        nodes.Add((ShellArt.Icon("wheat"), TF("budget_ui_period", period + 1), "—", false, null));
        float at = card.Timeline(0f, 0f, card.W, nodes) + 4f;
        float now = IndustrializationSystem.Empire(_empire);
        // 工业化一行：名目在左、进度条接着(指标处一道金线)，下面开局、现在、指标
        float label = Mathf.Min(140f, Pane.TextWidth(T("budget_ui_industrialization"), 13f) + 10f);
        card.Text(T("budget_ui_industrialization"), 0f, at, label, 18f, ShellColors.Muted, 13f);
        Gauge(card, label, at + 2f, card.W - label, 14f, now, IndustryTone, macro.plan_target);
        at += 20f;
        float third = card.W / 3f;
        card.Text(TF("budget_ui_start", Pc(macro.plan_start_level)), 0f, at, third, 18f, ShellColors.Muted, 13f);
        card.Text(TF("budget_ui_now", Pc(now)), third, at, third, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        card.Text(TF("budget_ui_target", Pc(macro.plan_target)), third * 2f, at, third, 18f, ShellColors.Gold, 13f, TextAnchor.MiddleRight);
        at += 22f;
        var rows = new List<Row> { R("factory", T("budget_ui_build"), Times(NationalBudgetSystem.BuildPaceFactor(_core)), ShellColors.Green) };
        if (macro.plan_kind == NationalBudgetSystem.Heavy)
        {
            rows.Add(R("people", T("budget_ui_workers"), TF("budget_ui_grievance", "+" + rules.heavy_grievance.ToString("0.#")), ShellColors.Red));
            if (macro.plans_done == 0) rows.Add(R("wheat", T("budget_ui_peasants"), TF("budget_ui_grievance", "+" + rules.collectivize_grievance.ToString("0.#")), ShellColors.Red));
        }
        at += card.Block(0f, at, card.W, rows) + 6f;
        // 照开局以来每年的进度推到期满
        float elapsed = macro.plan_since >= 0d ? Mathf.Max(0.5f, (float)Date.getYearsSince(macro.plan_since)) : 0.5f;
        float projected = now + (now - macro.plan_start_level) / elapsed * Mathf.Max(0f, 5f - elapsed);
        bool onTrack = projected >= macro.plan_target - 0.0001f;
        if (war) card.Verdict(0f, at, card.W, TF("budget_ui_verdict_plan_war", MacroRules.Budget.plan_war_interrupt), true);
        else card.Verdict(0f, at, card.W, onTrack ? T("budget_ui_verdict_on_track") : T("budget_ui_verdict_behind"), !onTrack, onTrack);
    }

    private static string PlanIcon(string kind) => kind switch
    {
        NationalBudgetSystem.Light => "wheat",
        NationalBudgetSystem.Defense => "rifle_shells",
        _ => "heavy_works"
    };

    // ───────── 实业投资(市场经济) ─────────
    private void DrawInvestment(Pane page, float x, float y, float width, float height, MacroEconomyState macro, BudgetRules rules)
    {
        Pane card = page.TagCard(x, y, width, height, T("budget_ui_invest"), "heavy_works",
            (TF("budget_ui_industry_note", Pc(macro.industry_share)), TagGold));
        float now = IndustrializationSystem.Empire(_empire);
        card.Text(T("budget_ui_industrialization"), 0f, 0f, card.W, 18f, ShellColors.Muted, 13f);
        Gauge(card, 0f, 20f, card.W, 14f, now, IndustryTone);
        card.Text(TF("budget_ui_now", Pc(now)), 0f, 36f, card.W, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        float at = 60f;
        at += card.Block(0f, at, card.W, new[]
        {
            R("cash_coins", T("budget_ui_invested"), MoneyDisplay.Format(macro.industry_spent), ShellColors.Text),
            R("factory", T("budget_ui_build"), Times(NationalBudgetSystem.BuildPaceFactor(_core)), ShellColors.Green, TF("budget_ui_pace_tip", Pc(0.1f), Pc(rules.pace_per_tenth))),
            R("people", T("budget_ui_relief"), MoneyDisplay.Format(macro.welfare_spent), ShellColors.Text)
        }) + 6f;
        card.Verdict(0f, at, card.W, T("budget_ui_verdict_market"));
    }

    // ───────── 战后 ─────────
    private void DrawAftermath(Pane page, float x, float y, float width, float height, MacroEconomyState macro, PostwarRules rules, bool war, int peace)
    {
        float weariness = macro.war_weariness;
        float limit = PublicOpinionSystem.HasCompetitiveElections(_empire) ? rules.war_block_democracy : rules.war_block_all;
        Pane card = page.TagCard(x, y, width, height, T("budget_ui_postwar"), "helmet",
            (TF("budget_ui_weariness_tag", Mathf.RoundToInt(weariness)), weariness >= limit ? TagRed : weariness >= rules.approval_from ? TagOrange : TagGreen),
            (war ? T("budget_ui_at_war") : peace >= 0 ? TF("budget_ui_peace_years", peace) : null, TagPlain));
        Gauge(card, 0f, 0f, card.W, 14f, weariness / 100f, weariness >= limit ? ShellColors.Against : ShellColors.Hex(0xC07038), limit / 100f);
        card.Text(TF("budget_ui_weariness_tag", Mathf.RoundToInt(weariness)), 0f, 16f, card.W / 2f, 18f, ShellColors.Muted, 13f);
        card.Text(TF("budget_ui_block_line", Mathf.RoundToInt(limit)), card.W / 2f, 16f, card.W / 2f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        float at = 40f;
        long income = global::System.Math.Max(1L, StateDebtSystem.AnnualStableIncome(_core));
        float pension = Mathf.Min(rules.pension_cap, macro.veteran_share * rules.pension_income);
        string debt = macro.war_debt_years <= 0 ? null : macro.war_debt_policy == "austerity" ? TF("budget_ui_austerity", macro.war_debt_years)
            : TF("budget_ui_inflate", macro.war_debt_years);
        var rows = new List<Row>
        {
            R("helmet", T("budget_ui_veterans"), macro.veterans >= 1f ? TF("budget_ui_pension", CorpsSystem.ShortStrength(macro.veterans), "−" + Pc(pension)) : "—",
                macro.pension_unpaid ? ShellColors.Red : macro.veterans >= 1f ? ShellColors.Text : ShellColors.Muted),
            R("houses", T("budget_ui_rebuild"), macro.reconstruction > 0L
                ? TF("budget_ui_rebuild_left", Pc(macro.reconstruction / (float)global::System.Math.Max(1L, macro.reconstruction_total)), Pc(rules.rebuild_spend)) : "—",
                macro.reconstruction > 0L ? ShellColors.Text : ShellColors.Muted, TF("budget_ui_rebuild_tip", MoneyDisplay.Format(macro.reconstruction), MoneyDisplay.Format(income))),
            R("cash_coins", T("budget_ui_war_debt"), debt == null ? "—" : "", ShellColors.Muted),
            R("whiteflag", TF("budget_ui_sue_line", Mathf.RoundToInt(rules.sue_from)), TF("budget_ui_sue_note", rules.sue_years.ToString("0.#")), ShellColors.Muted)
        };
        if (debt != null) rows[2] = rows[2].WithTag(debt, macro.war_debt_policy == "austerity" ? TagOrange : TagRed);
        at += card.Block(0f, at, card.W, rows) + 6f;
        string verdict = weariness >= limit ? TF("budget_ui_verdict_blocked", Mathf.RoundToInt(limit))
            : macro.pension_unpaid ? T("budget_ui_verdict_unpaid")
            : debt != null && macro.war_debt_policy == "austerity" ? T("budget_ui_verdict_austerity")
            : debt != null ? T("budget_ui_verdict_inflate")
            : TF("budget_ui_verdict_calm", rules.weariness_decay.ToString("0.#"));
        card.Verdict(0f, at, card.W, verdict, weariness >= limit || macro.pension_unpaid);
    }

    // ───────── 军需 ─────────
    private void DrawSupply(Pane page, float x, float y, float width, float height, MacroEconomyState macro, BudgetRules rules)
    {
        int era = TechnologySystem.GetEraTier(TechnologySystem.GetCultureOf(_core));
        bool mechanized = era >= 8;
        float shortage = mechanized ? CommodityMarketSystem.Shortage(_core, "oil") : 0f;
        bool priority = MarketRegimeSystem.Controlled(_empire);
        float fire = NationalBudgetSystem.FuelFactor(_core);
        Pane card = page.TagCard(x, y, width, height, T("budget_ui_supply"), "res_oil",
            !mechanized ? (T("budget_ui_pre_mech"), TagPlain) : shortage > 0.005f ? (TF("budget_ui_oil_short", Pc(shortage)), TagRed) : (T("budget_ui_oil_ok"), TagGreen));
        card.Icon("res_oil", 0f, 0f, 48f);
        card.Text(T("budget_ui_front_oil"), 58f, 2f, card.W - 58f, 18f, ShellColors.Muted, 13f);
        float supplied = 1f - shortage * (priority ? 0.5f : 1f);
        Gauge(card, 58f, 24f, card.W - 58f, 14f, mechanized ? supplied : 0f, ShellColors.Hex(0x3D5590));
        float at = 54f;
        string note = priority && shortage > 0.005f ? string.Format(T("paren_wrap"), T("budget_ui_priority_note")) : null;
        Row fireRow = R("swords", T("budget_ui_mech_fire"), mechanized ? SignedPc(fire - 1f) : "—", fire < 0.995f ? ShellColors.Red : ShellColors.Muted);
        if (note != null) fireRow = fireRow.WithNote(note);
        at += card.Block(0f, at, card.W, new[]
        {
            fireRow,
            R("people", T("budget_ui_civil"), macro.war_priority ? TF("budget_ui_squeezed", "+" + rules.priority_grievance.ToString("0.#")) : "—",
                macro.war_priority ? ShellColors.Red : ShellColors.Muted),
            R("powder_barrel", T("budget_ui_mech"), T("budget_ui_mech_note"), ShellColors.Muted)
        }) + 6f;
        card.Verdict(0f, at, card.W, mechanized && shortage > 0.005f ? T("budget_ui_verdict_supply_short") : T("budget_ui_verdict_supply"), mechanized && shortage > 0.05f);
    }
}
