using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 国库的「市场」签(参考稿 gf6，用户 2026-12-20 认可)：一页答"谁定价，行情与制裁伤多少"。
// 页首经济制度、工厂产值、景气、制裁损失四项；下面经济制度(宪法条款与产业归属合一，见 MarketRegimeSystem)、景气、受制裁、实施制裁四张卡。
// 只有近代主权国家才有这一签(制裁、市场机制都是近代外交与宪政的事)
public sealed partial class TreasuryPage
{
    private const int Market = 4;
    private int _sanctionKind = SanctionEffects.Arms, _sanctionTarget;

    private static string T(string key) => LM.Get(key);
    private static string TF(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static string Pc(float share) => Mathf.RoundToInt(share * 100f) + "%";
    private static string Times(float factor) => "×" + factor.ToString("0.00");

    private bool HasMarket => _empire?.data?.constitutional_economy != null && WorldOrderSystem.Sovereign(_empire);

    private static ConstitutionEconomy EconomyNow(ConstitutionalEconomyState state) => MarketRegimeSystem.EconomyOf(state?.nationalization ?? 0);

    private float OutputNow(ConstitutionalEconomyState state)
    {
        MarketRegimeRules rules = MarketRegimeSystem.Rules;
        float factor = MarketRegimeSystem.PlannedEconomy(state) ? rules.planned_output
            : state.nationalization <= ModernPolicySystem.Privatized ? rules.free_output : 1f;
        if (MarketRegimeSystem.WarControl(state)) factor *= rules.war_output;
        return factor * SanctionEffects.OutputFactor(_empire);
    }

    private void DrawMarket(Pane page, float top)
    {
        ConstitutionalEconomyState state = _empire.data.constitutional_economy;
        MarketRegimeRules rules = MarketRegimeSystem.Rules;
        ConstitutionEconomy economy = EconomyNow(state);
        List<SanctionData> sanctions = WorldOrderSystem.SanctionsOn(_empire);
        int phase = EconomicCycleSystem.Phase(_empire);
        bool control = MarketRegimeSystem.Controlled(_empire);
        int phaseYears = state.cycle_phase_since >= 0d ? Mathf.FloorToInt(Date.getYearsSince(state.cycle_phase_since)) + 1 : 0;
        float output = OutputNow(state), loss = SanctionEffects.OutputLoss(_empire);
        float y = page.Kpis(top,
            K("market", T("market_ui_regime"), T("market_ui_regime_" + economy), ShellColors.Gold, T("constitution_economy_" + economy), true, null, () => _open("empire_constitution")),
            K("factory", T("market_ui_output"), Times(output), output >= 1f ? ShellColors.Green : ShellColors.Red, T("market_ui_vs_mixed")),
            K("heat_flag", T("market_ui_cycle"), control ? T("market_ui_controlled") : EconomicCycleSystem.PhaseName(phase), PhaseColor(phase, control),
                control || phaseYears <= 0 ? null : TF("market_ui_phase_year", phaseYears)),
            K("chain", T("market_ui_sanction_loss"), loss > 0f ? "−" + Pc(loss) : "—", loss > 0f ? ShellColors.Red : ShellColors.Muted, TF("market_ui_items", sanctions.Count)));
        float width = (page.W - 8f) / 2f, height = (page.H - 26f - y - 8f) / 2f;
        DrawRegime(page, 0f, y, width, height, state, economy, rules);
        DrawCycle(page, width + 8f, y, width, height, state, phase, control, rules);
        DrawSanctioned(page, 0f, y + height + 8f, width, height, sanctions);
        DrawImpose(page, width + 8f, y + height + 8f, width, height);
        page.Hint(TF("market_ui_hint", rules.war_years, "+" + Pc(rules.war_output - 1f)));
    }

    private static Color32 PhaseColor(int phase, bool control) => control ? ShellColors.Cyan : phase switch
    {
        EconomicCycleSystem.Boom or EconomicCycleSystem.Recovery => ShellColors.Green,
        EconomicCycleSystem.Overheat => ShellColors.Orange,
        EconomicCycleSystem.Panic or EconomicCycleSystem.Depression => ShellColors.Red,
        _ => ShellColors.Muted
    };

    // ───────── 经济制度 ─────────
    private void DrawRegime(Pane page, float x, float y, float width, float height, ConstitutionalEconomyState state, ConstitutionEconomy economy, MarketRegimeRules rules)
    {
        Pane card = page.TagCard(x, y, width, height, T("market_ui_regime"), "market", (T("market_ui_clause"), TagGold), (T("market_ui_amendable"), TagPlain));
        page.Hit(x, y, width, 40f, () => _open("empire_constitution"), T("market_ui_regime"), T("market_ui_open_constitution"));
        (ConstitutionEconomy kind, string icon, float factor, Color32 tone)[] tiles =
        {
            (ConstitutionEconomy.PrivateProperty, "cash_coins", rules.free_output, ShellColors.Green),
            (ConstitutionEconomy.Mixed, "scales", 1f, ShellColors.Muted),
            (ConstitutionEconomy.Planned, "heavy_works", rules.planned_output, ShellColors.Red)
        };
        float cell = (card.W - 12f) / 3f;
        for (int i = 0; i < tiles.Length; i++)
            card.Tile(i * (cell + 6f), 0f, cell, 96f, tiles[i].icon, T("market_ui_regime_" + tiles[i].kind), Times(tiles[i].factor), tiles[i].tone, tiles[i].kind == economy,
                body: T("market_ui_regime_tip_" + tiles[i].kind));
        float at = 104f;
        bool war = MarketRegimeSystem.WarControl(state);
        at += card.Block(0f, at, card.W, new[]
        {
            R("factory", T("market_ui_output"), Times(economy == ConstitutionEconomy.Planned ? rules.planned_output : economy == ConstitutionEconomy.PrivateProperty ? rules.free_output : 1f),
                economy == ConstitutionEconomy.Planned ? ShellColors.Red : economy == ConstitutionEconomy.PrivateProperty ? ShellColors.Green : ShellColors.Text),
            R("heat_flag", T("market_ui_swing"), economy == ConstitutionEconomy.Planned ? T("market_ui_controlled") : economy == ConstitutionEconomy.PrivateProperty ? "× " + rules.free_swing.ToString("0.0") : "× 1.0",
                economy == ConstitutionEconomy.PrivateProperty ? ShellColors.Orange : ShellColors.Text),
            R("helmet", T("market_ui_war_control"), war ? TF("market_ui_war_on", "+" + Pc(rules.war_output - 1f)) : T("market_ui_war_off"), war ? ShellColors.Cyan : ShellColors.Muted)
        }) + 6f;
        string verdict = economy == ConstitutionEconomy.Planned ? TF("market_ui_verdict_planned", Pc(rules.shortage_chance))
            : economy == ConstitutionEconomy.PrivateProperty ? T("market_ui_verdict_free") : T("market_ui_verdict_mixed");
        card.Verdict(0f, at, card.W, verdict);
    }

    // ───────── 景气 ─────────
    private void DrawCycle(Pane page, float x, float y, float width, float height, ConstitutionalEconomyState state, int phase, bool control, MarketRegimeRules rules)
    {
        bool applies = EconomicCycleSystem.Applies(_empire);
        Pane card = page.TagCard(x, y, width, height, T("market_ui_cycle"), "heat_flag",
            (control ? T("market_ui_controlled") : EconomicCycleSystem.PhaseName(phase), control ? TagCyan : phase >= EconomicCycleSystem.Panic ? TagRed : phase == EconomicCycleSystem.Overheat ? TagOrange : TagGreen),
            (state.nationalization <= ModernPolicySystem.Privatized && !control ? "× " + rules.free_swing.ToString("0.0") : null, TagPlain));
        List<float> history = state.prosperity_history?.Where(value => !float.IsNaN(value)).ToList() ?? new List<float>();
        if (history.Count > 20) history = history.Skip(history.Count - 20).ToList();
        const float chart = 96f;
        if (history.Count >= 2) card.Curve(0f, 0f, card.W, chart, history, ShellColors.Hex(0xB08A3E));
        else card.Text(T("market_ui_no_history"), 0f, 0f, card.W, chart, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        float at = chart + 4f;
        card.Text(T("market_ui_heat"), 0f, at, 90f, 20f, ShellColors.Muted, 13f);
        card.Shares(92f, at + 3f, card.W - 92f, 12f, new[]
        {
            (Mathf.Clamp01(state.cycle_heat / 100f), state.cycle_heat >= EconomicCycleSystem.OverheatAt ? ShellColors.Against : ShellColors.Hex(0xB08A3E)),
            (1f - Mathf.Clamp01(state.cycle_heat / 100f), ShellColors.Blank)
        });
        at += 24f;
        at += card.Block(0f, at, card.W, new[]
        {
            R("coins", T("market_ui_tax_effect"), Signed(EconomicCycleSystem.TaxFactor(_empire.CoreKingdom?.capital) - 1f), Tone(EconomicCycleSystem.TaxFactor(_empire.CoreKingdom?.capital))),
            R("factory", T("market_ui_factory_effect"), Signed(EconomicCycleSystem.FactoryFactor(_empire.CoreKingdom?.capital) - 1f), Tone(EconomicCycleSystem.FactoryFactor(_empire.CoreKingdom?.capital)))
        }) + 6f;
        string verdict = control ? T("market_ui_verdict_controlled")
            : !applies ? T("market_ui_verdict_preindustrial")
            : phase == EconomicCycleSystem.Overheat ? T("market_ui_verdict_overheat")
            : phase >= EconomicCycleSystem.Panic ? T("market_ui_verdict_crisis")
            : T("market_ui_verdict_cycle_ok");
        card.Verdict(0f, at, card.W, verdict, phase >= EconomicCycleSystem.Panic && !control);
    }

    private static string Signed(float delta) => Mathf.Abs(delta) < 0.005f ? "±0" : (delta > 0f ? "+" : "−") + Pc(Mathf.Abs(delta));
    private static Color32 Tone(float factor) => factor > 1.005f ? ShellColors.Green : factor < 0.995f ? ShellColors.Red : ShellColors.Text;

    // ───────── 受制裁 ─────────
    private void DrawSanctioned(Pane page, float x, float y, float width, float height, List<SanctionData> sanctions)
    {
        int years = SanctionEffects.YearsSanctioned(_empire);
        Pane card = page.TagCard(x, y, width, height, T("market_ui_sanctioned"), "chain",
            (TF("market_ui_items", sanctions.Count), sanctions.Count > 0 ? TagRed : TagGreen), (sanctions.Count > 0 ? TF("condition_years", years) : null, TagPlain));
        var rows = new List<Row>();
        foreach (SanctionData sanction in sanctions.Take(2))
        {
            List<Empire> by = WorldOrderSystem.Sanctioners(sanction);
            Empire first = by.FirstOrDefault();
            string name = first == null ? "—" : by.Count == 1 ? first.GetEmpireName() : TF("market_ui_and_others", first.GetEmpireName(), by.Count);
            int since = sanction.since >= 0d ? Mathf.FloorToInt(Date.getYearsSince(sanction.since)) : 0;
            rows.Add(R(first?.CoreKingdom != null ? KingdomFlagSystem.FlagPicture(first.CoreKingdom) : ShellArt.Icon("chain"), name, TF("condition_years", since), ShellColors.Muted)
                .WithTag(SanctionEffects.KindName(sanction.kind), sanction.kind is SanctionEffects.Full or SanctionEffects.Assets ? TagRed : TagOrange));
        }
        if (rows.Count == 0) rows.Add(R("hands", T("gov_ui_no_sanctions"), "", ShellColors.Green));
        float at = card.Block(0f, 0f, card.W, rows) + 6f;
        card.Text(T("market_ui_loss_on"), 0f, at, card.W, 18f, ShellColors.Muted, 13f);
        at += 20f;
        (string icon, string label, float value, string unit)[] losses =
        {
            ("factory", T("market_ui_output"), SanctionEffects.OutputLoss(_empire), ""),
            ("cash_coins", T("market_ui_treasury"), SanctionEffects.TreasuryLoss(_empire), " / " + T("Year")),
            ("swords", T("market_ui_fire"), SanctionEffects.FireLoss(_empire), "")
        };
        at += card.Block(0f, at, card.W, losses.Select(item => R(item.icon, item.label, item.value > 0f ? "−" + Pc(item.value) + item.unit : "—", item.value > 0f ? ShellColors.Red : ShellColors.Muted)
            .WithBar(item.value / 0.3f, ShellColors.Against)).ToList()) + 6f;
        float share = SanctionEffects.SanctionerShare(_empire);
        card.Verdict(0f, at, card.W, sanctions.Count == 0 ? T("gov_ui_verdict_no_sanction") : TF("market_ui_verdict_sanctioned", Pc(share)), sanctions.Count > 0);
    }

    // ───────── 实施制裁 ─────────
    private void DrawImpose(Pane page, float x, float y, float width, float height)
    {
        List<Empire> targets = WorldOrderSystem.Sovereigns().Where(other => other != _empire && WorldOrderSystem.CanSanction(_empire, other) == null)
            .OrderBy(other => DiplomacyLedger.Opinion(_empire.CoreKingdom, other.CoreKingdom)).ToList();
        Pane card = page.TagCard(x, y, width, height, T("market_ui_impose"), "stamp", (T("market_ui_pick_kind"), TagGold));
        if (targets.Count == 0)
        {
            card.Empty("stamp", T("market_ui_no_targets"));
            return;
        }
        _sanctionTarget = Mathf.Clamp(_sanctionTarget, 0, targets.Count - 1);
        Empire target = targets[_sanctionTarget];
        card.Flag(target.CoreKingdom, 0f, 0f, 36f);
        card.Text(target.GetEmpireFullName(), 44f, 0f, card.W - 160f, 36f, ShellColors.Text, 16f);
        card.Pager(card.W, 5f, _sanctionTarget, targets.Count, index =>
        {
            _sanctionTarget = index;
            _redraw();
        });
        float cell = (card.W - 18f) / 4f, at = 44f;
        string[] icons = { "chain", "rifle_shells", "res_oil", "lock" };
        string[] what = { T("market_ui_output"), T("market_ui_treasury"), T("market_ui_fire") };
        for (int kind = SanctionEffects.Full; kind <= SanctionEffects.Assets; kind++)
        {
            int chosen = kind;
            (int main, float loss) = SanctionEffects.MainLoss(kind);
            string line = kind == SanctionEffects.Full ? T("market_ui_cut_trade") : what[main] + " −" + Pc(loss);
            card.Tile(kind * (cell + 6f), at, cell, 86f, icons[kind], SanctionEffects.KindName(kind), line, kind == _sanctionKind ? ShellColors.Gold : ShellColors.Muted, kind == _sanctionKind,
                action: () =>
                {
                    _sanctionKind = chosen;
                    _redraw();
                }, body: T("sanction_kind_tip_" + kind), iconSize: 36f);
        }
        at += 92f;
        (float output, float treasury, float fire, float share) estimate = SanctionEffects.Estimate(_empire, target, _sanctionKind);
        float hit = _sanctionKind == SanctionEffects.Full ? estimate.output : Mathf.Max(estimate.output, Mathf.Max(estimate.treasury, estimate.fire));
        int hitWhat = estimate.output >= estimate.treasury && estimate.output >= estimate.fire ? 0 : estimate.treasury >= estimate.fire ? 1 : 2;
        at += card.Block(0f, at, card.W, new[]
        {
            R("scales", T("market_ui_their_loss"), what[hitWhat] + " −" + Pc(hit), ShellColors.Red).WithNote(TF("market_ui_our_share", Pc(estimate.share))),
            R("hu", T("market_ui_their_opinion"), ModernRules.Statecraft.sanction_opinion.ToString(), ShellColors.Red)
        }) + 6f;
        string label = TF("market_ui_impose_button", target.CoreKingdom.GetKingdomName(), SanctionEffects.KindName(_sanctionKind));
        card.Button(label, 0f, at, card.W, 32f, () =>
        {
            string reason = WorldOrderSystem.ImposeSanction(_empire, target, _sanctionKind);
            if (reason != null) WorldTip.showNow(LM.Get(reason), false, "top");
            _redraw();
        });
    }
}
