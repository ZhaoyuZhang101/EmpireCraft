using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using UnityEngine;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 近代外交的革命一页(参考稿 gf5，用户 2026-12-20 认可)：一页答"向谁输出，谁在围堵"。
// 输出革命的国家：页首热忱、资助、志愿军、反革命同盟四项，下面简图、资助、革命战争、反革命同盟四张卡；
// 不输出的国家(多是挨着革命国的君主国)看反面：谁在向本国输出、本国革命组织多强、开战时谁会来援。规则数见 ModernRules.json revolution_export
public sealed partial class EmbassyPage
{
    private static readonly Color32 Mine = ShellColors.Hex(0x9C3328), Prey = ShellColors.Hex(0xB08A3E), Rising = ShellColors.Hex(0xC07038),
        Guard = ShellColors.Hex(0x3F5A86);

    // 外交窗口左栏要不要列「革命」：本国在输出，或挨着输出革命的国家
    public static bool RevolutionRelevant(Empire empire) =>
        empire != null && (RevolutionExportSystem.Exports(empire) || RevolutionExportSystem.ExportersNear(empire).Count > 0);

    public void DrawRevolution(Pane page)
    {
        float top = RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[0]);
        if (_empire == null)
        {
            page.Card(0f, top, page.W, page.H - top).Empty("heat_flag", L("revolution_ui_none"));
            return;
        }
        if (RevolutionExportSystem.Exports(_empire)) DrawExporter(page, top);
        else DrawThreatened(page, top);
    }

    private void Pick(Kingdom kingdom)
    {
        if (kingdom != null && kingdom != _empire.CoreKingdom) _choose?.Invoke(kingdom);
    }

    // ───────── 输出的一方 ─────────
    private void DrawExporter(Pane page, float top)
    {
        RevolutionExportRules rules = RevolutionExportSystem.Rules;
        int zeal = RevolutionExportSystem.ZealYearsLeft(_empire);
        Empire next = RevolutionExportSystem.NextFundTarget(_empire);
        Empire volunteering = RevolutionExportSystem.VolunteeringIn(_empire);
        Empire target = RevolutionExportSystem.CrusadeTarget(_empire);
        List<Empire> league = target == null ? new List<Empire>() : RevolutionExportSystem.LeagueCandidates(_empire, target);
        int founded = _empire.data.constitutional_economy?.republic_since >= 0d ? Mathf.FloorToInt(Date.getYearsSince(_empire.data.constitutional_economy.republic_since)) : 0;
        float y = page.Kpis(top,
            K("heat_flag", L("revolution_ui_zeal"), zeal < 0 ? L("revolution_ui_zeal_open") : F("revolution_ui_years_left", zeal), ShellColors.Gold,
                zeal < 0 ? L("gov_ui_transition_revolutionary") : F("revolution_ui_founded", founded), true, F("revolution_ui_zeal_tip", rules.zeal_years)),
            K("cash_coins", L("revolution_ui_fund"), Money(RevolutionExportSystem.FundCost(_empire)), ShellColors.Orange,
                next == null ? L("revolution_ui_no_target") : next.CoreKingdom.GetKingdomName()),
            K("helmet", L("revolution_ui_volunteers"), volunteering == null ? L("revolution_ui_none_short") : volunteering.CoreKingdom.GetKingdomName(),
                volunteering == null ? ShellColors.Muted : ShellColors.Text, F("revolution_ui_volunteer_chance", Pct(rules.volunteer_chance))),
            K("shield", L("revolution_ui_league"), F("gov_ui_states", league.Count), league.Count > 0 ? ShellColors.Red : ShellColors.Muted, L("revolution_ui_monarchies")));
        float width = (page.W - Gap) / 2f, height = (page.H - 26f - y - Gap) / 2f;
        DrawRevolutionMap(page, 0f, y, width, height, target, league);
        DrawFunding(page, width + Gap, y, width, height, next, volunteering);
        DrawCrusade(page, 0f, y + height + Gap, width, height, target);
        DrawLeagueCard(page, width + Gap, y + height + Gap, width, height, target, league);
        page.Hint(F("revolution_ui_hint", rules.zeal_years));
    }

    private void DrawRevolutionMap(Pane page, float x, float y, float width, float height, Empire target, List<Empire> league)
    {
        bool ready = target != null && Ready(target);
        Pane card = page.TagCard(x, y, width, height, L("revolution_ui_map"), "title", (ready ? F("revolution_ui_crusadable", 1) : L("revolution_ui_no_crusade"), ready ? TagRed : TagPlain));
        Kingdom core = _empire.CoreKingdom;
        var rising = new HashSet<Kingdom>(RevolutionExportSystem.RevolutionNeighbours(_empire).Where(other => RevolutionSystem.CurrentWar(other) != null).Select(other => other.CoreKingdom));
        var guards = new HashSet<Kingdom>(league.Select(other => other.CoreKingdom));
        var focus = new HashSet<Kingdom>(guards.Concat(rising)) { core };
        if (target != null) focus.Add(target.CoreKingdom);
        ShellMap.Tinted(card, 0f, 0f, card.W, card.H - 64f, "revolution_map:" + core.id, focus, "",
            kingdom => kingdom == core ? Mine : target != null && kingdom == target.CoreKingdom ? Prey : rising.Contains(kingdom) ? Rising : guards.Contains(kingdom) ? Guard : null,
            core, focus, kingdom => kingdom.GetKingdomFullName(), Pick);
        float at = card.H - 62f;
        at += card.Legend(0f, at, card.W, new[]
        {
            (L("revolution_ui_self"), Mine), (L("revolution_ui_prey"), Prey), (L("revolution_ui_rising"), Rising), (L("revolution_ui_league"), Guard)
        }) + 2f;
        card.Verdict(0f, at, card.W, target == null ? L("revolution_ui_verdict_no_monarchy")
            : ready ? F("revolution_ui_verdict_ready", target.CoreKingdom.GetKingdomName(), Ratio(target))
            : F("revolution_ui_verdict_not_ready", target.CoreKingdom.GetKingdomName()), ready);
    }

    private bool Ready(Empire target)
    {
        (float _, bool power, bool reach, bool peace) = RevolutionExportSystem.CrusadeChecks(_empire, target);
        return power && reach && peace;
    }

    private string Ratio(Empire target) => RevolutionExportSystem.CrusadeChecks(_empire, target).ratio.ToString("0.0") + " : 1";

    private void DrawFunding(Pane page, float x, float y, float width, float height, Empire next, Empire volunteering)
    {
        RevolutionExportRules rules = RevolutionExportSystem.Rules;
        List<Empire> neighbours = RevolutionExportSystem.RevolutionNeighbours(_empire);
        Pane card = page.TagCard(x, y, width, height, L("revolution_ui_fund"), "cash_coins",
            (F("gov_ui_states", neighbours.Count), TagGold), ("−" + Money(RevolutionExportSystem.FundCost(_empire)) + " / " + L("Year"), TagPlain));
        card.Text(L("revolution_ui_neighbour_org"), 0f, 0f, card.W, 18f, ShellColors.Muted, 13f);
        float at = 20f;
        var rows = neighbours.Take(3).Select(other =>
        {
            float org = RevolutionSystem.Organization(other);
            bool rising = RevolutionSystem.CurrentWar(other) != null;
            Row row = R(KingdomFlagSystem.FlagPicture(other.CoreKingdom), other.CoreKingdom.GetKingdomName(), Mathf.RoundToInt(org) + "%",
                    rising ? Rising : org >= RevolutionSystem.OrgNeeded ? ShellColors.Gold : ShellColors.Text, null, () => Pick(other.CoreKingdom))
                .WithBar(org / 100f, rising ? Rising : Mine);
            if (rising) row = row.WithTag(L("revolution_ui_risen"), TagOrange);
            else if (other == next) row = row.WithTag(L("revolution_ui_funding"), TagGold);
            return row;
        }).ToList();
        if (rows.Count == 0) rows.Add(R("hands", L("revolution_ui_no_target"), "", ShellColors.Muted));
        at += card.Block(0f, at, card.W, rows) + 4f;
        at += card.Block(0f, at, card.W, new[]
        {
            R("helmet", L("revolution_ui_volunteers"), volunteering == null ? "—" : volunteering.CoreKingdom.GetKingdomName())
                .WithTag(L(volunteering == null ? "revolution_ui_not_sent" : "revolution_ui_sent"), volunteering == null ? TagPlain : TagGreen),
            R("people", L("revolution_ui_grievance"), next == null ? "—" : "+" + rules.fund_grievance.ToString("0"), ShellColors.Orange)
        }) + 6f;
        string verdict = next == null ? L("revolution_ui_verdict_no_fund")
            : RevolutionSystem.Organization(next) >= RevolutionSystem.OrgNeeded ? F("revolution_ui_verdict_org_ripe", next.CoreKingdom.GetKingdomName())
            : F("revolution_ui_verdict_org_short", next.CoreKingdom.GetKingdomName(), Mathf.CeilToInt(RevolutionSystem.OrgNeeded - RevolutionSystem.Organization(next)));
        card.Verdict(0f, at, card.W, verdict);
    }

    private void DrawCrusade(Pane page, float x, float y, float width, float height, Empire target)
    {
        RevolutionExportRules rules = RevolutionExportSystem.Rules;
        bool ready = target != null && Ready(target);
        Pane card = page.TagCard(x, y, width, height, L("revolution_ui_war"), "swords",
            (L(ready ? "revolution_ui_war_ready" : "revolution_ui_war_not_ready"), ready ? TagRed : TagPlain), (F("revolution_ui_per_year", Pct(rules.war_chance)), TagPlain));
        if (target == null)
        {
            card.Empty("swords", L("revolution_ui_verdict_no_monarchy"));
            return;
        }
        (float ratio, bool power, bool reach, bool peace) = RevolutionExportSystem.CrusadeChecks(_empire, target);
        float middle = card.W / 2f;
        card.Flag(_empire.CoreKingdom, middle - 130f, 0f, 56f);
        card.Flag(target.CoreKingdom, middle + 74f, 0f, 56f);
        card.Text(L("revolution_ui_power_ratio"), middle - 70f, 4f, 140f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        card.Text(ratio.ToString("0.0") + " : 1", middle - 70f, 22f, 140f, 28f, ShellColors.Gold, 20f, TextAnchor.MiddleCenter);
        card.Hit(middle + 74f, 0f, 56f, 56f, () => Pick(target.CoreKingdom), target.GetEmpireFullName(), null);
        float at = 62f;
        card.Tug(0f, at, card.W, ratio / (ratio + 1f), Mine, Prey, "swords");
        at += 24f;
        at += card.Checks(0f, at, card.W, new[]
        {
            (reach, L("revolution_ui_check_reach"), reach ? "✓" : "✗", -1f, (string)null),
            (power, F("revolution_ui_check_power", rules.war_power.ToString("0.0")), ratio.ToString("0.0") + "×", Mathf.Clamp01(ratio / Mathf.Max(0.1f, rules.war_power)), null),
            (peace, L("revolution_ui_check_peace"), peace ? "✓" : "✗", -1f, null)
        }) + 6f;
        card.Verdict(0f, at, card.W, L("revolution_ui_verdict_war"));
    }

    private void DrawLeagueCard(Pane page, float x, float y, float width, float height, Empire target, List<Empire> league)
    {
        RevolutionExportRules rules = RevolutionExportSystem.Rules;
        Pane card = page.TagCard(x, y, width, height, L("revolution_ui_league"), "shield", (F("gov_ui_states", league.Count), TagCyan), (L("revolution_ui_join_on_war"), TagPlain));
        if (target == null)
        {
            card.Empty("shield", L("revolution_ui_verdict_no_monarchy"));
            return;
        }
        double ours = _empire.GetNationalPower(), theirs = target.GetNationalPower() + league.Sum(other => other.GetNationalPower());
        float share = (float)(ours / global::System.Math.Max(1d, ours + theirs));
        card.Text(L("revolution_ui_if_war"), 0f, 0f, card.W, 18f, ShellColors.Muted, 13f);
        card.Tug(0f, 20f, card.W, share, Mine, Guard, "shield");
        float at = 44f;
        at += card.Legend(0f, at, card.W, new[] { (F("revolution_ui_our_side", Pct(share)), Mine), (F("revolution_ui_their_side", target.CoreKingdom.GetKingdomName(), Pct(1f - share)), Guard) }) + 4f;
        var rows = league.Take(3).Select(other =>
        {
            bool both = _empire.IsNeighbourWith(other.CoreKingdom) && target.IsNeighbourWith(other.CoreKingdom);
            return R(KingdomFlagSystem.FlagPicture(other.CoreKingdom), other.CoreKingdom.GetKingdomName(), UIHelper.ShortCount((long)other.GetNationalPower()), ShellColors.Muted,
                    null, () => Pick(other.CoreKingdom))
                .WithTag(L(both ? "revolution_ui_borders_both" : target.IsNeighbourWith(other.CoreKingdom) ? "revolution_ui_borders_target" : "revolution_ui_borders_us"),
                    both ? TagCyan : TagPlain);
        }).ToList();
        if (rows.Count == 0) rows.Add(R("hands", L("revolution_ui_no_league"), "", ShellColors.Green));
        at += card.Block(0f, at, card.W, rows) + 6f;
        card.Verdict(0f, at, card.W, F("revolution_ui_verdict_league", Pct(rules.league_chance)), share < 0.5f);
    }

    // ───────── 被输出的一方 ─────────
    private void DrawThreatened(Pane page, float top)
    {
        List<Empire> exporters = RevolutionExportSystem.ExportersNear(_empire);
        float org = RevolutionSystem.Organization(_empire);
        bool monarchy = RevolutionExportSystem.IsMonarchy(_empire);
        Empire strongest = exporters.FirstOrDefault();
        List<Empire> league = strongest == null ? new List<Empire>() : RevolutionExportSystem.LeagueCandidates(strongest, _empire);
        float y = page.Kpis(top,
            K("heat_flag", L("revolution_ui_exporters"), F("gov_ui_states", exporters.Count), exporters.Count > 0 ? ShellColors.Red : ShellColors.Green, L("revolution_ui_neighbouring"), true),
            K("people", L("revolution_ui_own_org"), Mathf.RoundToInt(org) + "%", org >= RevolutionSystem.OrgNeeded ? ShellColors.Red : ShellColors.Text,
                F("revolution_ui_rise_line", Mathf.RoundToInt(RevolutionSystem.OrgNeeded))),
            K("crown", L("revolution_ui_crown"), L(monarchy ? "revolution_ui_monarchy" : "revolution_ui_not_monarchy"), monarchy ? ShellColors.Orange : ShellColors.Muted,
                L(monarchy ? "revolution_ui_may_be_crusaded" : "revolution_ui_safe_from_crusade")),
            K("shield", L("revolution_ui_league"), F("gov_ui_states", league.Count), league.Count > 0 ? ShellColors.Cyan : ShellColors.Muted, L("revolution_ui_would_help")));
        float width = (page.W - Gap) / 2f, height = page.H - 26f - y;
        Pane map = page.TagCard(0f, y, width, height, L("revolution_ui_map"), "title", (F("revolution_ui_exporter_count", exporters.Count), exporters.Count > 0 ? TagRed : TagGreen));
        Kingdom core = _empire.CoreKingdom;
        var red = new HashSet<Kingdom>(exporters.Select(other => other.CoreKingdom));
        var blue = new HashSet<Kingdom>(league.Select(other => other.CoreKingdom));
        var focus = new HashSet<Kingdom>(red.Concat(blue)) { core };
        ShellMap.Tinted(map, 0f, 0f, map.W, map.H - 60f, "revolution_threat:" + core.id, focus, "",
            kingdom => kingdom == core ? Prey : red.Contains(kingdom) ? Mine : blue.Contains(kingdom) ? Guard : null, core, focus, kingdom => kingdom.GetKingdomFullName(), Pick);
        float at = map.H - 58f;
        at += map.Legend(0f, at, map.W, new[] { (L("revolution_ui_self"), Prey), (L("revolution_ui_exporter"), Mine), (L("revolution_ui_league"), Guard) }) + 2f;
        map.Verdict(0f, at, map.W, exporters.Count == 0 ? L("revolution_ui_verdict_quiet") : F("revolution_ui_verdict_pressed", strongest.CoreKingdom.GetKingdomName()), exporters.Count > 0);

        Pane list = page.TagCard(width + Gap, y, width, height, L("revolution_ui_exporters"), "heat_flag", (F("gov_ui_states", exporters.Count), exporters.Count > 0 ? TagRed : TagPlain));
        var rows = exporters.Take(4).Select(other =>
        {
            int zeal = RevolutionExportSystem.ZealYearsLeft(other);
            bool can = monarchy && RevolutionExportSystem.CrusadeTarget(other) == _empire;
            Row row = R(KingdomFlagSystem.FlagPicture(other.CoreKingdom), other.CoreKingdom.GetKingdomName(),
                zeal < 0 ? L("revolution_ui_zeal_open") : F("revolution_ui_years_left", zeal), ShellColors.Muted, null, () => Pick(other.CoreKingdom));
            return can ? row.WithTag(L("revolution_ui_eyes_us"), TagRed) : row;
        }).ToList();
        if (rows.Count == 0) rows.Add(R("hands", L("revolution_ui_no_exporters"), "", ShellColors.Green));
        float line = list.Block(0f, 0f, list.W, rows) + 8f;
        list.Text(L("revolution_ui_own_org"), 0f, line, list.W, 18f, ShellColors.Muted, 13f);
        line += 20f;
        line += list.Block(0f, line, list.W, new[]
        {
            R("people", L("revolution_ui_own_org"), Mathf.RoundToInt(org) + "%", org >= RevolutionSystem.OrgNeeded ? ShellColors.Red : ShellColors.Text)
                .WithBar(org / 100f, org >= RevolutionSystem.OrgNeeded ? ShellColors.Against : Rising)
        }) + 8f;
        if (league.Count > 0)
        {
            list.Text(L("revolution_ui_would_help"), 0f, line, list.W, 18f, ShellColors.Muted, 13f);
            line += 20f;
            line += list.Block(0f, line, list.W, league.Take(3).Select(other => R(KingdomFlagSystem.FlagPicture(other.CoreKingdom), other.CoreKingdom.GetKingdomName(),
                UIHelper.ShortCount((long)other.GetNationalPower()), ShellColors.Muted, null, () => Pick(other.CoreKingdom))).ToList()) + 8f;
        }
        list.Verdict(0f, line, list.W, org >= RevolutionSystem.OrgNeeded ? L("revolution_ui_verdict_ripe_home") : L("revolution_ui_verdict_home_ok"), org >= RevolutionSystem.OrgNeeded);
    }
}
