using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 政制签的军管情形(参考稿 gf3)：一页答"谁掌兵、何时还政"——委员会(各将领兵权)、出路(还政/被迫还政/一人独揽各差几条)、
// 外国反应(谁在制裁、实际损失)、军费与兵源(军管多拨多征)。规则数见 ModernRules.json junta、sanctions
public sealed partial class EmpireSummaryPage
{
    private static readonly Color32[] GeneralColors = { ShellColors.Against, ShellColors.Hex(0xC07038), ShellColors.Hex(0x8A7434), ShellColors.Hex(0x6F7A4A) };

    private void DrawJuntaTab(Pane page, float top, GovResult form)
    {
        JuntaRules rules = JuntaSystem.Rules;
        List<PersonView> members = JuntaSystem.Members(_empire);
        List<(PersonView general, float share, City seat)> generals = MilitaryCoupSystem.Generals(_empire);
        List<SanctionData> sanctions = WorldOrderSystem.SanctionsOn(_empire);
        int years = Mathf.FloorToInt(JuntaSystem.Years(_empire));
        int legitimacy = _empire.Legitimacy;
        float y = page.Kpis(top,
            K("military", G("gov_ui_kpi_form"), GovernmentForm.Name(form), ShellColors.Red, G("gov_ui_suspended"), true, GovernmentForm.Tooltip(_empire)),
            K("calendar", G("gov_ui_junta_years"), GF("condition_years", years), ShellColors.Text,
                _empire.data.constitutional_economy?.junta_since >= 0d ? HistoryDateFormatter.GetYear(_empire.data.constitutional_economy.junta_since) : null),
            K("imperial_seal", G(_empire.LegitimacyLabelKey), legitimacy.ToString(), legitimacy < rules.restore_legitimacy ? ShellColors.Red : ShellColors.Text),
            K("chain", G("gov_ui_sanctioned"), GF("gov_ui_states", sanctions.SelectMany(WorldOrderSystem.Sanctioners).Distinct().Count()),
                sanctions.Count > 0 ? ShellColors.Red : ShellColors.Green,
                sanctions.Count > 0 ? string.Join(LM.Get("list_separator"), sanctions.Select(item => SanctionEffects.KindName(item.kind)).Distinct()) : null));
        float width = (page.W - Gap) / 2f, height = (page.H - 26f - y - Gap) / 2f;
        DrawCouncilCard(page, 0f, y, width, height, members, generals, rules);
        DrawExitsCard(page, width + Gap, y, width, height, members, generals, rules, years, legitimacy);
        DrawReactionCard(page, 0f, y + height + Gap, width, height, sanctions);
        DrawArmsCard(page, width + Gap, y + height + Gap, width, height, rules);
        page.Hint(G("gov_ui_junta_hint"));
    }

    private static float ShareOf(List<(PersonView general, float share, City seat)> generals, PersonView person) =>
        generals.FirstOrDefault(entry => entry.general.Id == person.Id).share;

    // ───────── 委员会 ─────────
    private void DrawCouncilCard(Pane page, float x, float y, float width, float height, List<PersonView> members,
        List<(PersonView general, float share, City seat)> generals, JuntaRules rules)
    {
        bool single = members.Count <= 1;
        Pane card = page.TagCard(x, y, width, height, G(single ? "gov_ui_strongman" : "gov_ui_council"), "military",
            (G(single ? "gov_form_military_government" : "gov_ui_rotating"), TagGold), (single ? null : GF("gov_ui_rotate_years", rules.rotate_years), TagPlain));
        List<PersonView> shown = members.Take(4).ToList();
        float cell = shown.Count == 0 ? card.W : (card.W - 6f * (shown.Count - 1)) / shown.Count;
        for (int i = 0; i < shown.Count; i++)
        {
            PersonView person = shown[i];
            Pane box = card.Cell(i * (cell + 6f), 0f, cell, 110f, i == 0);
            box.Avatar(person, cell / 2f - 23f, 5f, 46f, null, () => ShellPeople.Open(person));
            box.Text(G(i == 0 ? "gov_ui_chair" : "gov_ui_member"), 2f, 51f, cell - 4f, 18f, ShellColors.Muted, 12f, TextAnchor.MiddleCenter);
            box.Text(person.Name, 2f, 68f, cell - 4f, 20f, i == 0 ? ShellColors.Gold : ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            box.Text(Percent(ShareOf(generals, person)), 2f, 88f, cell - 4f, 20f, GeneralColors[i % GeneralColors.Length], 14f, TextAnchor.MiddleCenter);
        }
        float at = 118f;
        card.Text(G("gov_ui_army_share"), 0f, at, card.W, 18f, ShellColors.Muted, 13f);
        var parts = shown.Select((person, i) => (ShareOf(generals, person), GeneralColors[i % GeneralColors.Length])).ToList();
        float rest = Mathf.Max(0f, 1f - parts.Sum(part => part.Item1));
        parts.Add((rest, ShellColors.Neutral));
        card.Shares(0f, at + 20f, card.W, 16f, parts);
        var legend = shown.Select((person, i) => (person.Name, GeneralColors[i % GeneralColors.Length])).ToList();
        legend.Add((GF("gov_ui_others_share", Percent(rest)), ShellColors.Neutral));
        at += 40f + card.Legend(0f, at + 40f, card.W, legend) + 4f;
        List<float> ranked = shown.Select(person => ShareOf(generals, person)).OrderByDescending(share => share).ToList();
        string verdict = single ? G("gov_ui_verdict_strongman")
            : ranked.Count > 1 && ranked[0] - ranked[1] < rules.rival_gap ? GF("gov_ui_verdict_rivals", Percent(ranked[0] - ranked[1]))
            : ranked.Count > 0 && ranked[0] >= rules.strongman_share ? G("gov_ui_verdict_consolidating")
            : G("gov_ui_verdict_council_steady");
        card.Verdict(0f, at, card.W, verdict, single || ranked.Count > 1 && ranked[0] - ranked[1] < rules.rival_gap);
    }

    // ───────── 出路 ─────────
    private void DrawExitsCard(Pane page, float x, float y, float width, float height, List<PersonView> members,
        List<(PersonView general, float share, City seat)> generals, JuntaRules rules, int years, int legitimacy)
    {
        Pane card = page.TagCard(x, y, width, height, G("gov_ui_exits"), "compass", (GF("gov_ui_ways", 3), TagPlain));
        int street = HarshRuleSystem.GetStreetStage(_empire);
        int sanctioned = SanctionEffects.YearsSanctioned(_empire);
        float at = 0f;
        float Banner(string icon, string name, Color32 tone, string note)
        {
            Pane band = card.Sub(0f, at, card.W, 26f, "Way");
            band.Fill(0f, 0f, card.W, 26f, ShellColors.CardEdge);
            band.Fill(2f, 2f, card.W - 4f, 22f, ShellColors.Hex(0x3A3424));
            band.Icon(icon, 6f, 1f, 24f);
            band.Text(name, 36f, 0f, 160f, 26f, tone, 15f);
            band.Text(note, 190f, 0f, card.W - 198f, 26f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            return 28f;
        }
        bool calm = street <= rules.restore_unrest;
        at += Banner("diet", G("gov_ui_exit_restore"), ShellColors.Green, G("gov_ui_exit_restore_note"));
        at += card.Checks(0f, at, card.W, new[]
        {
            (years >= rules.restore_years, GF("gov_ui_check_years", rules.restore_years), $"{years} / {rules.restore_years}", years / (float)Mathf.Max(1, rules.restore_years), (string)null),
            (legitimacy >= rules.restore_legitimacy && calm, GF("gov_ui_check_calm", rules.restore_legitimacy), $"{legitimacy} · " + GF("gov_ui_street_stage", street),
                legitimacy / (float)Mathf.Max(1, rules.restore_legitimacy), null)
        }) + 2f;
        at += Banner("chain", G("gov_ui_exit_forced"), ShellColors.Red, GF("gov_ui_exit_forced_note", rules.forced_unrest));
        at += card.Checks(0f, at, card.W, new[]
        {
            (sanctioned >= rules.forced_sanction_years, GF("gov_ui_check_sanction", rules.forced_sanction_years), $"{sanctioned} / {rules.forced_sanction_years}",
                sanctioned / (float)Mathf.Max(1, rules.forced_sanction_years), (string)null)
        }) + 2f;
        float top = members.Count == 0 ? 0f : members.Max(person => ShareOf(generals, person));
        string grab = members.Count <= 1
            ? GF("gov_ui_exit_dictator_note", Mathf.Min(years, rules.dictator_years), rules.dictator_years)
            : GF("gov_ui_exit_grab_note", Mathf.RoundToInt(top * 100f), Mathf.RoundToInt(rules.strongman_share * 100f));
        at += Banner("sentencing", G("gov_ui_exit_grab"), ShellColors.Orange, grab) + 4f;
        string verdict = years < rules.restore_years ? GF("gov_ui_verdict_restore_wait", rules.restore_years - years)
            : sanctioned > 0 && sanctioned < rules.forced_sanction_years ? GF("gov_ui_verdict_forced_wait", rules.forced_sanction_years - sanctioned)
            : legitimacy < rules.restore_legitimacy ? G("gov_ui_verdict_restore_legitimacy")
            : G("gov_ui_verdict_restore_ready");
        card.Verdict(0f, at, card.W, verdict);
    }

    // ───────── 外国反应 ─────────
    private void DrawReactionCard(Pane page, float x, float y, float width, float height, List<SanctionData> sanctions)
    {
        var by = new Dictionary<Empire, SanctionData>();
        foreach (SanctionData sanction in sanctions)
            foreach (Empire empire in WorldOrderSystem.Sanctioners(sanction))
                if (!by.ContainsKey(empire)) by[empire] = sanction;
        Pane card = page.TagCard(x, y, width, height, G("gov_ui_reaction"), "hu",
            (GF("gov_ui_sanction_count", by.Count), by.Count > 0 ? TagRed : TagGreen), (G("gov_ui_democracies"), TagPlain));
        var focus = new HashSet<Kingdom>(by.Keys.Select(empire => empire.CoreKingdom).Where(kingdom => kingdom != null)) { _realm };
        ShellMap.Tinted(card, 0f, 0f, 232f, 120f, "gov_reaction:" + _realm.id, focus, "",
            kingdom => kingdom == _realm ? ShellColors.RingOn : kingdom.GetEmpire() is { } empire && by.ContainsKey(empire) ? ShellColors.Against : null,
            _realm, null, kingdom => kingdom.GetKingdomFullName(), null);
        float share = SanctionEffects.SanctionerShare(_empire), right = 244f, wide = card.W - right;
        card.Text(G("gov_ui_sanctioner_power"), right, 0f, wide, 20f, ShellColors.Muted, 13f);
        card.Shares(right, 22f, wide, 14f, new[] { (share, ShellColors.Against), (1f - share, ShellColors.Blank) });
        card.Legend(right, 40f, wide, new[] { (GF("gov_ui_sanction_share", Percent(share)), ShellColors.Against) });
        float at = 126f;
        var rows = by.Take(2).Select(pair => R(KingdomFlagSystem.FlagPicture(pair.Key.CoreKingdom), pair.Key.GetEmpireName(),
                GF("condition_years", Mathf.Max(0, Years(pair.Value.since))), ShellColors.Muted)
            .WithTag(SanctionEffects.KindName(pair.Value.kind), pair.Value.kind == SanctionEffects.Full || pair.Value.kind == SanctionEffects.Assets ? TagRed : TagOrange)).ToList();
        if (rows.Count == 0) rows.Add(R("hands", G("gov_ui_no_sanctions"), "", ShellColors.Green));
        at += card.Block(0f, at, card.W, rows) + 6f;
        card.Verdict(0f, at, card.W, rows.Count == 0 || by.Count == 0 ? G("gov_ui_verdict_no_sanction")
            : GF("gov_ui_verdict_losses", Percent(SanctionEffects.OutputLoss(_empire)), Percent(SanctionEffects.TreasuryLoss(_empire)), Percent(SanctionEffects.FireLoss(_empire))), by.Count > 0);
    }

    // ───────── 军费与兵源 ─────────
    private void DrawArmsCard(Pane page, float x, float y, float width, float height, JuntaRules rules)
    {
        Pane card = page.TagCard(x, y, width, height, G("gov_ui_arms"), "helmet", (GF("gov_ui_peace_extra", Percent(rules.army_budget)), TagOrange));
        long income = StateDebtSystem.AnnualStableIncome(_realm);
        int extra = Mathf.RoundToInt(income * rules.army_budget);
        int warriors = _empire.countWarriors();
        float cell = (card.W - 12f) / 3f;
        card.Tile(0f, 0f, cell, 96f, "cash_coins", G("gov_ui_arms_budget"), "+" + Percent(rules.army_budget), ShellColors.Orange);
        card.Tile(cell + 6f, 0f, cell, 96f, "people", G("gov_ui_arms_pool"), "+" + Percent(rules.army_pool), ShellColors.Orange);
        card.Tile(2f * (cell + 6f), 0f, cell, 96f, "helmet", G("kov_kpi_army"), UIHelper.ShortCount(warriors), ShellColors.Gold);
        float at = 104f;
        at += card.Block(0f, at, card.W, new[]
        {
            R("cash_coins", G("gov_ui_arms_budget"), GF("gov_ui_per_year", MoneyDisplay.Format(-extra)), ShellColors.Orange).WithNote(G("gov_ui_of_income")),
            R("people", G("gov_ui_arms_pool"), "+" + Percent(rules.army_pool), ShellColors.Orange),
            R("helmet", G("kov_kpi_army"), $"{UIHelper.ShortCount(warriors)} / {UIHelper.ShortCount(_empire.countWarriorsMax())}")
        }) + 6f;
        card.Verdict(0f, at, card.W, G("gov_ui_verdict_arms"));
    }
}
