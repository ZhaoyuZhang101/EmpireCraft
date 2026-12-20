using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using static EmpireCraft.Scripts.UI.Shell.LedgerParts;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 总览的「政制」签(参考稿 Tasks/ui-mockups/build_gov_form.py gf1、gf3，用户 2026-12-20 认可)：
// 一页答"谁当家、权怎么分、从哪来"——页首四项主指标，下面元首、议会、央地、沿革四张等大卡；军管时换成委员会、出路、外国反应、军费(见 .Junta.cs)。
// 页首右边的政制签与指着时的大悬停(gf2)也在这里
public sealed partial class EmpireSummaryPage
{
    private static string G(string key) => LM.Get(key);
    private static string GF(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static string Percent(float share) => Mathf.RoundToInt(share * 100f) + "%";

    private void DrawGovernmentTab(Pane page, float top)
    {
        GovResult form = GovernmentForm.Of(_empire);
        if (string.IsNullOrEmpty(form.Key))
        {
            page.Card(0f, top, page.W, page.H - top).Empty("staff", G("gov_ui_none"));
            return;
        }
        if (JuntaSystem.Active(_empire))
        {
            DrawJuntaTab(page, top, form);
            return;
        }
        float y = page.Kpis(top, GovernmentKpis(form));
        float width = (page.W - Gap) / 2f, height = (page.H - 26f - y - Gap) / 2f;
        DrawHeadCard(page, 0f, y, width, height, form);
        DrawChamberCard(page, width + Gap, y, width, height, form);
        DrawStructureCard(page, 0f, y + height + Gap, width, height, form);
        DrawLineageCard(page, width + Gap, y + height + Gap, width, height, form);
        page.Hint(G("gov_ui_hint"));
    }

    private Kpi[] GovernmentKpis(GovResult form)
    {
        bool republic = Republic;
        FixedFaction ruling = republic ? PartySystem.GetGovernmentParty(_empire) : null;
        ParliamentView view = ParliamentSystem.HasParliament(_empire) ? ParliamentSystem.GetView(_empire) : null;
        int rulingSeats = ruling == null || view == null ? 0 : view.Factions.Where(party => party.Faction == ruling).Sum(party => party.Seats);
        ConstitutionData constitution = ConstitutionSystem.Get(_empire);
        Kpi power = ruling != null
            ? K(ShellArt.Emblem(ruling, _realm), G("gov_ui_kpi_ruling"), ruling.Name, ShellArt.ColorOf(ruling),
                view != null && view.TotalSeats > 0 ? GF("gov_ui_seat_share", Percent(rulingSeats / (float)view.TotalSeats)) : GovernmentForm.PowerName(form.Power))
            : K("crown", G("gov_ui_kpi_power"), GovernmentForm.PowerName(form.Power), ShellColors.Text, GovernmentForm.HeadName(form.Head));
        Kpi gauge = republic
            ? K("sentencing", G("empire_rail_autocracy"), Mathf.RoundToInt(PartyBanSystem.GetAutocracy(_empire)).ToString(),
                PageBits.WorryBar(PartyBanSystem.GetAutocracy(_empire)), G(PartyBanSystem.GetAutocracy(_empire) >= 50f ? "gov_ui_autocratic" : "gov_ui_democratic"))
            : K("imperial_seal", G(_empire.LegitimacyLabelKey), _empire.Legitimacy.ToString(), PageBits.WorryBar(100f - _empire.Legitimacy));
        Kpi charter = constitution == null
            ? K("edict", G("gov_ui_kpi_constitution"), G("gov_ui_no_constitution"), ShellColors.Muted)
            : K("edict", G("gov_ui_kpi_constitution"), constitution.provisional ? G("gov_ui_provisional_charter") : GF("gov_ui_constitution_no", Mathf.Max(1, constitution.number)),
                constitution.suspended ? ShellColors.Red : ShellColors.Text,
                constitution.suspended ? G("gov_ui_suspended") : constitution.promulgated_at >= 0d ? GF("gov_ui_promulgated_years", Years(constitution.promulgated_at)) : null,
                tip: string.IsNullOrWhiteSpace(constitution.name) ? null : constitution.name, action: () => _open("empire_constitution"));
        return new[]
        {
            K(GovIcon(form.Key), G("gov_ui_kpi_form"), GovernmentForm.Name(form), ShellColors.Gold, Transitional(form), true, GovernmentForm.Tooltip(_empire)),
            power, gauge, charter
        };
    }

    private static int Years(double since) => since < 0d ? 0 : Mathf.Max(0, Mathf.FloorToInt(Date.getYearsSince(since)));

    private static string Transitional(GovResult form) => form.Transition switch
    {
        GovTransition.Revolutionary => G("gov_ui_transition_revolutionary"),
        GovTransition.Provisional => G("gov_ui_transition_provisional"),
        _ => GovernmentForm.HeadName(form.Head)
    };

    // 各政制的图标(主名键见 GovernmentFormLogic.MainKey)
    internal static string GovIcon(string key) => key switch
    {
        "revolutionary" => "heat_flag",
        "provisional" => "tablet",
        "military_government" or "military_junta" or "shogunate" => "military",
        "one_party" => "party_affairs",
        "dictatorship" => "sentencing",
        "oligarchy" or "colonial" => "coins",
        "direct_democracy" => "people",
        "confederation" => "flag_map",
        "absolute_monarchy" or "semi_constitutional" or "principate" => "crown",
        "constitutional_monarchy" => "imperial_seal",
        "feudal_monarchy" or "elective_monarchy" => "banners",
        "tribal" => "hu",
        _ when key != null && key.StartsWith("federal_") => "flag_map",
        _ => "staff"
    };

    // ───────── 元首 ─────────
    private void DrawHeadCard(Pane page, float x, float y, float width, float height, GovResult form)
    {
        bool republic = Republic;
        PersonView head = _empire.EmperorPerson;
        string title = republic ? RepublicSystem.GetHeadOfStateTitle(_empire) : G(DynastyNaming.Term(_empire, "emperor"));
        if (string.IsNullOrWhiteSpace(title)) title = G("legislature_head_of_state");
        ParliamentView view = ParliamentSystem.HasParliament(_empire) ? ParliamentSystem.GetView(_empire) : null;
        int term = republic ? ParliamentSystem.TermYears(_empire) : 0;
        Pane card = page.TagCard(x, y, width, height, G("gov_ui_head"), "staff",
            (GovernmentForm.HeadName(form.Head), TagGold), (head.Alive ? GF("gov_ui_in_office", _empire.GetEmperorYear()) : G("office_vacant"), TagPlain));
        float at = 0f;
        FixedFaction party = head.Alive ? FactionPeople.FactionOf(head, _empire) : null;
        card.Avatar(head.Alive ? head : default, 0f, 0f, 62f, party, head.Alive ? () => ShellPeople.Open(head) : null);
        card.Text(title, 72f, 0f, 200f, 18f, ShellColors.Muted, 13f);
        card.Text(head.Alive ? head.Name : G("office_vacant"), 72f, 17f, 220f, 24f, head.Alive ? ShellColors.Gold : ShellColors.Orange, 18f);
        if (head.Alive) card.Text(GF("realm_age", head.Age) + (party != null ? " · " + party.Name : ""), 72f, 41f, 230f, 18f, ShellColors.Muted, 13f);
        // 右边：共和国的总理(半总统、议会制)，君主国的储君
        PersonView second = republic ? ParliamentSystem.GetPrimeMinisterPerson(_empire) : _realm.GetHeirPerson();
        if (second.Exists && (!head.Exists || second.Id != head.Id))
        {
            string post = G(republic ? "prime_minister_title" : "empire_heir");
            card.Avatar(second, card.W - 150f, 6f, 46f, republic ? FactionPeople.FactionOf(second, _empire) : null, () => ShellPeople.Open(second));
            card.Text(post, card.W - 98f, 6f, 98f, 20f, ShellColors.Muted, 13f);
            card.Text(second.Name, card.W - 98f, 26f, 98f, 22f, ShellColors.Text, 15f);
        }
        at = 70f;
        int governing = view?.Factions.Where(item => item.Governing).Sum(item => item.Seats) ?? 0;
        if (view != null && view.TotalSeats > 0)
        {
            float share = governing / (float)view.TotalSeats;
            Color32 ours = party != null ? ShellArt.ColorOf(party) : ShellColors.For;
            card.Tug(0f, at, card.W, share, ours, ShellColors.Neutral, "diet");
            card.Legend(0f, at + 24f, card.W, new[] { (GF("gov_ui_government_side", Percent(share)), ours), (GF("gov_ui_opposition_side", Percent(1f - share)), ShellColors.Neutral) });
        }
        else
        {
            card.Meter(0f, at, card.W, "imperial_seal", G(_empire.LegitimacyLabelKey), _empire.Legitimacy / 100f, ShellColors.Gold, _empire.Legitimacy.ToString(), 70f, 40f);
            card.Legend(0f, at + 26f, card.W, new[] { (G("gov_ui_no_chamber"), ShellColors.Neutral) });
        }
        at += 50f;
        var rows = new List<Row>();
        if (republic && term > 0)
            rows.Add(R("calendar", G("gov_ui_term"), view != null ? GF("gov_ui_term_value", term, view.YearsUntilElection) : GF("gov_ui_term_years", term), ShellColors.Text));
        else if (!republic)
            rows.Add(R("phoenix", G("empire_heir"), second.Exists && !republic ? second.Name : G("empire_heir_unset"), second.Exists ? ShellColors.Text : ShellColors.Orange));
        rows.Add(R("scales", G("gov_ui_confidence"), G(view != null && view.ResponsibleGovernment ? "gov_ui_confidence_yes" : "gov_ui_confidence_no"),
            view != null && view.ResponsibleGovernment ? ShellColors.Text : ShellColors.Muted));
        at += card.Block(0f, at, card.W, rows) + 6f;
        card.Verdict(0f, at, card.W, HeadVerdict(form, view, governing, head, party), form.Power == GovPower.Dictatorship);
    }

    private string HeadVerdict(GovResult form, ParliamentView view, int governing, PersonView head, FixedFaction party)
    {
        if (!head.Alive) return G("gov_ui_verdict_vacant");
        if (GovernmentForm.Cohabitation(_empire)) return G("gov_ui_verdict_cohabitation");
        switch (form.Power)
        {
            case GovPower.Dictatorship: return G("gov_ui_verdict_dictator");
            case GovPower.OneParty: return G("gov_ui_verdict_one_party");
            case GovPower.Monarch: return G("gov_ui_verdict_monarch");
            case GovPower.Nobility: return G("gov_ui_verdict_nobility");
            case GovPower.Oligarchy: return G("gov_ui_verdict_oligarchy");
        }
        if (form.Head == GovHead.ConstitutionalMonarch) return G("gov_ui_verdict_crown_in_parliament");
        if (view == null || view.TotalSeats == 0) return GovernmentForm.Description(form);
        bool majority = governing * 2 > view.TotalSeats;
        bool same = party != null && view.Factions.Any(item => item.Governing && item.Faction == party);
        return G(majority && same ? "gov_ui_verdict_united" : majority ? "gov_ui_verdict_coalition" : "gov_ui_verdict_minority");
    }

    // ───────── 议会 ─────────
    private void DrawChamberCard(Pane page, float x, float y, float width, float height, GovResult form)
    {
        ParliamentView view = ParliamentSystem.HasParliament(_empire) ? ParliamentSystem.GetView(_empire) : null;
        if (view == null || view.TotalSeats == 0)
        {
            // 没有议会：照旧看朝中各派(政党)的份额
            DrawFactionShares(page, x, y, width, height);
            return;
        }
        List<ParliamentFactionView> parties = view.Factions.Where(item => item.Faction != null && item.Seats > 0)
            .OrderBy(item => PartySystem.GetPosition(item.Ideology).x).ThenByDescending(item => item.Seats).ToList();
        Dictionary<string, Color32> colors = BodiesPage.PartyColors(parties);
        bool universal = PartySystem.HasUniversalSuffrage(_empire);
        Pane card = page.TagCard(x, y, width, height, G("gov_ui_chamber"), "diet", (G(universal ? "gov_ui_universal" : "gov_ui_restricted"), universal ? TagGreen : TagOrange),
            (GF("gov_ui_parties", parties.Count), TagPlain));
        page.Hit(x, y, width, 40f, () => _open("empire_diet"), G("gov_ui_chamber"), G("gov_ui_open_chamber"));
        DietPage.Hemicycle(card, 0f, 0f, 232f, 118f, parties.Select(item => (item.Seats, colors[item.Faction.GetID()])).ToList());
        List<ParliamentFactionView> top = parties.OrderByDescending(item => item.Seats).Take(4).ToList();
        for (int i = 0; i < top.Count; i++)
        {
            ParliamentFactionView item = top[i];
            float row = i * 28f;
            card.Picture(ShellArt.Emblem(item.Faction, _realm), 244f, row, 26f, 26f);
            card.Text(item.Faction.Name, 276f, row, card.W - 330f, 26f, ShellColors.Text, 14f);
            card.Text(Percent(item.Seats / (float)view.TotalSeats), card.W - 52f, row, 52f, 26f, item.Governing ? ShellColors.Gold : ShellColors.Text, 14f, TextAnchor.MiddleRight);
            card.Hit(240f, row, card.W - 240f, 26f, () => UIHelper.OpenFactionDetail(item.Faction, _realm));
        }
        float at = 124f;
        int governing = view.GovernmentSeats > 0 ? view.GovernmentSeats : view.Factions.Where(item => item.Governing).Sum(item => item.Seats);
        int half = view.TotalSeats / 2 + 1, amend = Mathf.CeilToInt(view.TotalSeats * ConstitutionSystem.AmendmentThreshold(_empire));
        bool bills = governing >= half, charter = governing >= amend;
        at += card.Block(0f, at, card.W, new[]
        {
            R("edict", G("gov_ui_bills"), $"{governing} / {view.TotalSeats}" + (bills ? " ✓" : ""), bills ? ShellColors.Green : ShellColors.Red)
                .WithTag(G("gov_ui_half"), bills ? TagGreen : TagRed),
            R("scales", G("gov_ui_amend"), charter ? "✓" : GF("gov_ui_short_seats", amend - governing), charter ? ShellColors.Green : ShellColors.Red)
                .WithTag(G(ConstitutionSystem.AmendmentThreshold(_empire) > 0.6f ? "gov_ui_two_thirds" : "gov_ui_half"), TagOrange)
        }) + 6f;
        ParliamentFactionView lead = parties.OrderByDescending(item => item.Seats).FirstOrDefault();
        string verdict = lead != null && lead.Seats >= half ? GF("gov_ui_verdict_majority", lead.Faction.Name)
            : bills ? G("gov_ui_verdict_coalition_bills") : G("gov_ui_verdict_hung");
        card.Verdict(0f, at, card.W, verdict, !bills);
    }

    // ───────── 央地 ─────────
    private void DrawStructureCard(Pane page, float x, float y, float width, float height, GovResult form)
    {
        ConstitutionClauses clauses = ConstitutionSystem.GetClauses(_empire);
        List<Kingdom> members = Members();
        List<Kingdom> others = members.Where(kingdom => kingdom != _realm).OrderByDescending(kingdom => kingdom.countCities()).ToList();
        GovStructure structure = form.Structure;
        string structureName = structure == GovStructure.None ? G("gov_ui_structure_none") : GovernmentForm.StructureName(structure);
        Pane card = page.TagCard(x, y, width, height, G("gov_ui_structure"), "flag_map", (structureName, TagCyan), (GF("gov_ui_members", members.Count), TagPlain));
        bool elections = ProvincialPoliticsSystem.HasLocalElections(_empire);
        Color32? Tint(Kingdom kingdom)
        {
            if (kingdom == _realm) return ShellArt.Nation(kingdom);
            if (!members.Contains(kingdom)) return null;
            if (elections && ProvincialPoliticsSystem.GetGoverningParty(_empire, kingdom) is { } party) return ShellArt.ColorOf(party);
            return ModernAutonomySystem.Tier(kingdom) switch
            {
                ModernAutonomySystem.Defiant => ShellColors.Against,
                ModernAutonomySystem.Strongman => ShellColors.Orange,
                _ => ShellColors.Shade(ShellArt.Nation(_realm), 1.25f)
            };
        }
        ShellMap.Tinted(card, 0f, 0f, 226f, 120f, "gov_structure:" + _realm.id, members, "", Tint, _realm, new[] { _realm },
            kingdom => kingdom.GetKingdomFullName(), kingdom =>
            {
                if (kingdom != _realm && PageBits.Alive(kingdom)) KingdomOverviewWindow.Open(kingdom);
            });
        int central = ConfederationSystem.CentralPercent(clauses?.territory);
        float right = 238f, wide = card.W - right;
        card.Text(G("gov_ui_tax_split"), right, 0f, wide, 20f, ShellColors.Muted, 13f);
        card.Shares(right, 22f, wide, 16f, new[] { (central / 100f, ShellColors.RingOn), (1f - central / 100f, ShellColors.Hex(0x4A7F86)) });
        card.Legend(right, 42f, wide, new[] { (GF("gov_ui_central_share", central + "%"), ShellColors.RingOn), (GF("gov_ui_member_share", 100 - central + "%"), ShellColors.Hex(0x4A7F86)) });
        if (structure == GovStructure.Confederal)
            card.Text(G("gov_ui_confederal_army"), right, 84f, wide, 38f, ShellColors.Cyan, 13f, TextAnchor.UpperLeft, true);
        float at = 124f;
        var rows = new List<Row>();
        foreach (Kingdom member in others.Take(2))
        {
            int tier = ModernAutonomySystem.Tier(member);
            Row row = R(KingdomFlagSystem.FlagPicture(member) ?? KingdomFlagSystem.BadgePicture(member), member.GetKingdomName(),
                G("modern_autonomy_tier_" + Mathf.Clamp(tier, 0, 2)), tier == ModernAutonomySystem.Direct ? ShellColors.Muted : tier == ModernAutonomySystem.Strongman ? ShellColors.Orange : ShellColors.Red,
                null, () => KingdomOverviewWindow.Open(member));
            if (elections && ProvincialPoliticsSystem.GetGoverningParty(_empire, member) is { } party)
                row = row.WithTag(party.Name, ProvincialPoliticsSystem.IsOppositionHeld(_empire, member) ? TagOrange : TagPlain);
            rows.Add(row);
        }
        if (rows.Count == 0) rows.Add(R("city", G("gov_ui_no_members"), "", ShellColors.Muted));
        at += card.Block(0f, at, card.W, rows) + 6f;
        card.Verdict(0f, at, card.W, StructureVerdict(structure, members, elections));
    }

    private string StructureVerdict(GovStructure structure, List<Kingdom> members, bool elections)
    {
        int held = elections ? members.Count(kingdom => kingdom != _realm && ProvincialPoliticsSystem.IsOppositionHeld(_empire, kingdom)) : 0;
        int defiant = members.Count(kingdom => kingdom != _realm && ModernAutonomySystem.Tier(kingdom) == ModernAutonomySystem.Defiant);
        switch (structure)
        {
            case GovStructure.Confederal: return G("gov_ui_verdict_confederal");
            case GovStructure.Federal:
                int streak = _empire.data.constitutional_economy?.local_opposition_streak ?? 0;
                return held == 0 ? G("gov_ui_verdict_federal_calm")
                    : GF("gov_ui_verdict_federal_risk", held, Mathf.Max(0, ConfederationSystem.LoosenStreak - streak));
        }
        if (defiant > 0) return GF("gov_ui_verdict_defiant", defiant);
        return G(structure == GovStructure.Unitary ? "gov_ui_verdict_unitary" : "gov_ui_verdict_court_rule");
    }

    // ───────── 沿革 ─────────
    private void DrawLineageCard(Pane page, float x, float y, float width, float height, GovResult form)
    {
        ConstitutionalEconomyState state = _empire.data.constitutional_economy;
        List<GovernmentFormRecord> records = state?.government_forms?.Where(item => item != null && !string.IsNullOrEmpty(item.form)).ToList() ?? new List<GovernmentFormRecord>();
        Pane card = page.TagCard(x, y, width, height, G("gov_ui_lineage"), "tablet", (GF("gov_ui_changes", Mathf.Max(0, records.Count - 1)), TagPlain));
        var nodes = new List<(Sprite, string, string, bool, string)>();
        List<GovernmentFormRecord> shown = records.Skip(Mathf.Max(0, records.Count - 4)).ToList();
        for (int i = 0; i < shown.Count; i++)
        {
            GovernmentFormRecord record = shown[i];
            string name = GovernmentForm.RecordName(record);
            nodes.Add((ShellArt.Icon(GovIcon(record.form)), name, record.since >= 0d ? HistoryDateFormatter.GetYear(record.since) : "—", i == shown.Count - 1, null));
        }
        if (nodes.Count == 0) nodes.Add((ShellArt.Icon(GovIcon(form.Key)), GovernmentForm.Name(form), "—", true, null));
        float at = card.Timeline(0f, 0f, card.W, nodes) + 6f;
        ConstitutionData constitution = ConstitutionSystem.Get(_empire);
        var rows = new List<Row>();
        if (constitution != null)
            rows.Add(R("edict", G("gov_ui_kpi_constitution"), string.IsNullOrWhiteSpace(constitution.name) ? GF("gov_ui_constitution_no", Mathf.Max(1, constitution.number)) : constitution.name,
                    constitution.suspended ? ShellColors.Red : ShellColors.Text, null, () => _open("empire_constitution"))
                .WithNote(constitution.promulgated_at >= 0d ? HistoryDateFormatter.GetYear(constitution.promulgated_at) : null));
        if (state != null && state.is_republic && state.republic_since >= 0d)
            rows.Add(R("staff", G("gov_ui_republic_since"), GF("gov_ui_years_ago", Years(state.republic_since))).WithNote(HistoryDateFormatter.GetYear(state.republic_since)));
        else rows.Add(R("calendar", G("gov_ui_founded"), GF("gov_ui_years_ago", _realm.getAge())));
        if (state != null && state.last_coup_at >= 0d)
            rows.Add(R("military", G("gov_ui_last_coup"), GF("gov_ui_years_ago", Years(state.last_coup_at)), ShellColors.Orange).WithNote(HistoryDateFormatter.GetYear(state.last_coup_at)));
        at += card.Block(0f, at, card.W, rows.Take(3).ToList()) + 6f;
        card.Verdict(0f, at, card.W, LineageVerdict(state, records));
    }

    private string LineageVerdict(ConstitutionalEconomyState state, List<GovernmentFormRecord> records)
    {
        if (state != null && state.is_republic && state.last_coup_at >= 0d)
        {
            int left = JuntaSystem.Rules.coup_cooldown_years - Years(state.last_coup_at);
            if (left > 0) return GF("gov_ui_verdict_coup_cooldown", left);
        }
        if (records.Count <= 1) return G("gov_ui_verdict_stable");
        GovernmentFormRecord last = records[records.Count - 1];
        return GF("gov_ui_verdict_since", GovernmentForm.RecordName(last), Years(last.since));
    }

    // ───────── 页首的政制签与大悬停(gf2) ─────────
    // right：右边几个数让出来以后的右缘；返回签占的宽(没有政制返回 0)
    private float DrawGovernmentChip(Pane page, float right)
    {
        GovResult form = GovernmentForm.Of(_empire);
        if (string.IsNullOrEmpty(form.Key)) return 0f;
        string name = GovernmentForm.Name(form);
        float width = Pane.TextWidth(name, 15f) + 48f, x = right - width;
        Pane chip = page.Sub(x, 0f, width, 30f, "GovChip");
        chip.Fill(0f, 0f, width, 30f, Tab == Government ? ShellColors.TabOn : ShellColors.Trim);
        chip.Fill(2f, 2f, width - 4f, 26f, ShellColors.Hex(0x2A2418));
        chip.Icon(GovIcon(form.Key), 8f, 2f, 26f);
        chip.Text(name, 38f, 0f, width - 44f, 30f, ShellColors.Hex(0xF2D58C), 15f);
        Pane hit = chip.Sub(0f, 0f, width, 30f, "Peek");
        Image area = hit.Object.AddComponent<Image>();
        area.color = Color.clear;
        UIHelper.MakeClickable(hit.Object, () => Turn(Government));
        Pane tip = DrawGovernmentPeek(page, form, page.W - 372f, 36f);
        tip.Object.SetActive(false);
        hit.Object.AddComponent<FullScreenPeek>().Shown = on =>
        {
            if (tip.Object != null) tip.Object.SetActive(on);
        };
        return width;
    }

    // 指着政制签时浮出的一块：旗、主名、三轴、元首、议席，一句说明
    private Pane DrawGovernmentPeek(Pane page, GovResult form, float x, float y)
    {
        const float width = 372f;
        ParliamentView view = ParliamentSystem.HasParliament(_empire) ? ParliamentSystem.GetView(_empire) : null;
        bool seats = view != null && view.TotalSeats > 0;
        float height = 252f + (seats ? 30f : 0f);
        Pane tip = page.Sub(x, y, width, height, "GovPeek");
        tip.Rect.SetAsLastSibling();
        CanvasGroup group = tip.Object.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        tip.Fill(0f, 0f, width, height, ShellColors.Edge);
        tip.Fill(2f, 2f, width - 4f, height - 4f, ShellColors.RingOn);
        tip.Fill(4f, 4f, width - 8f, height - 8f, ShellColors.Hex(0x14130F));
        tip.Flag(_realm, 14f, 14f, 60f);
        tip.Text(GovernmentForm.Name(form), 84f, 14f, width - 98f, 24f, ShellColors.Gold, 17f);
        tip.Text(G("gov_ui_peek_sub"), 84f, 38f, width - 98f, 18f, ShellColors.Muted, 13f);
        float cell = (width - 28f - 12f) / 3f;
        (string icon, string label, string value, Color32 color)[] axes =
        {
            ("staff", G("gov_tip_head"), GovernmentForm.HeadName(form.Head), ShellColors.Gold),
            ("flag_map", G("gov_tip_structure"), form.Structure == GovStructure.None ? "—" : GovernmentForm.StructureName(form.Structure), ShellColors.Cyan),
            ("diet", G("gov_tip_power"), GovernmentForm.PowerName(form.Power), ShellColors.Green)
        };
        for (int i = 0; i < axes.Length; i++)
        {
            Pane box = tip.Cell(14f + i * (cell + 6f), 66f, cell, 78f);
            box.Icon(axes[i].icon, cell / 2f - 14f, 6f);
            box.Text(axes[i].label, 2f, 36f, cell - 4f, 18f, ShellColors.Muted, 12f, TextAnchor.MiddleCenter);
            box.Text(axes[i].value, 2f, 54f, cell - 4f, 20f, axes[i].color, 14f, TextAnchor.MiddleCenter);
        }
        PersonView head = _empire.EmperorPerson;
        float at = 154f;
        tip.Avatar(head.Alive ? head : default, 14f, at, 40f, head.Alive ? FactionPeople.FactionOf(head, _empire) : null);
        string title = Republic ? RepublicSystem.GetHeadOfStateTitle(_empire) : G(DynastyNaming.Term(_empire, "emperor"));
        tip.Text(head.Alive ? head.Name + " · " + title : G("office_vacant"), 62f, at, width - 76f, 20f, ShellColors.Text, 14f);
        tip.Text(head.Alive ? GF("gov_ui_in_office", _empire.GetEmperorYear()) : "", 62f, at + 20f, width - 76f, 18f, ShellColors.Muted, 13f);
        at += 48f;
        if (seats)
        {
            List<ParliamentFactionView> parties = view.Factions.Where(item => item.Faction != null && item.Seats > 0)
                .OrderBy(item => PartySystem.GetPosition(item.Ideology).x).ToList();
            Dictionary<string, Color32> colors = BodiesPage.PartyColors(parties);
            tip.Shares(14f, at, width - 28f, 14f, parties.Select(item => ((float)item.Seats, colors[item.Faction.GetID()])).ToList());
            at += 22f;
        }
        string line = GovernmentForm.Cohabitation(_empire) ? G("gov_cohabitation") : GovernmentForm.Description(form);
        tip.Text(line, 14f, at, width - 28f, height - at - 8f, ShellColors.Orange, 13f, TextAnchor.UpperLeft, true);
        return tip;
    }
}
