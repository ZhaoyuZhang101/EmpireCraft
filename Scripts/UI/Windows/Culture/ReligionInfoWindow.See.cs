using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 宗教窗口的教廷页(伊斯兰是哈里发座)：
//   教廷 → 教首(怎么选立的、圣地、正统与教权)、正统构成、奉教各国的图、天下之名；教派与地方教会没有教廷，给号召力所在的那一教与本教的中心
//   各帝国 → 加冕、叙任、什一税、奉哪位教宗；历代 → 历任教首
//   大分裂(西方，在闹的与上次的)、对立哈里发(伊斯兰，含各自历任、已废的、复古运动)各一签
public partial class ReligionInfoWindow
{
    private const int SeeMain = 0, SeeEmpires = 1, SeeHeads = 2, SeeRift = 3;

    private static string SeeState(Religion religion)
    {
        var data = religion.GetOrCreate();
        if (data.Caesaropapist) return L("religion_state_caesaropapist");
        if (data.Schism) return L("papacy_state_schism");
        if (PapacySystem.ExileCity(religion) is { } exile) return F("papacy_state_exile", exile.GetCityName());
        if (PapacySystem.IsCaptive(religion)) return L("papacy_state_captive");
        return L(PapacySystem.Papacy(religion) == null ? "papacy_see_lost" : "papacy_state_free");
    }

    private static List<Empire> EmpiresOf(Religion religion) =>
        (ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>()).Where(empire => empire?.data != null && !empire.IsArchived() && !empire.isRekt() &&
                                                                                  PapacySystem.ReligionOf(empire) == religion).ToList();

    private void DrawPapacy(Pane page)
    {
        Religion religion = _religion;
        if (!ReligionFaith.HasHierarchy(religion))
        {
            page.Empty("staff", L("religion_no_hierarchy_hint"));
            return;
        }
        bool see = PapacySystem.HasSee(religion), caliphal = see && ReligionFaith.IsCaliphal(religion);
        Religion root = see ? religion : RootOf(religion);
        List<Empire> empires = EmpiresOf(religion);
        PapalSchismData schism = see ? PapacySystem.ActiveSchism(religion) : null, last = see ? religion.GetOrCreate().PapalSchism : null;
        bool rift = caliphal || schism != null || last != null && last.ended_at >= 0d;
        if (_tab == SeeRift && !rift || _tab == SeeHeads && !see) _tab = SeeMain;
        var tabs = new List<(string, bool, UnityAction)>
        {
            (ReligionDisplay.HierarchyName(religion), _tab == SeeMain, () => Turn(SeeMain)), (L("religion_tab_empires"), _tab == SeeEmpires, () => Turn(SeeEmpires))
        };
        if (see) tabs.Add((L("religion_tab_heads"), _tab == SeeHeads, () => Turn(SeeHeads)));
        if (rift) tabs.Add((L(caliphal ? "religion_card_rival_caliphs" : "papacy_state_schism"), _tab == SeeRift, () => Turn(SeeRift)));

        var facts = new List<(string, string, Color32, string)>
        {
            ("crown", $"{empires.Count(PapacySystem.IsCrowned)}/{empires.Count}", ShellColors.Cyan, L("religion_kpi_crowned")),
            ("staff", root != null && PapacySystem.HasSee(root) ? $"{PapacySystem.Authority(root):0}" : "—", ShellColors.Gold, L("papacy_authority"))
        };
        if (caliphal)
        {
            int rivals = IslamicSchismSystem.ActiveRivals(religion).Count;
            facts.Insert(0, ("broken_chain", rivals.ToString(), rivals > 0 ? ShellColors.Red : ShellColors.Green, L("religion_card_rival_caliphs")));
        }
        else if (see)
        {
            int banned = empires.Count(PapacySystem.IsExcommunicated);
            facts.Insert(0, ("sentencing", banned.ToString(), banned > 0 ? ShellColors.Red : ShellColors.Green, L("religion_kpi_banned")));
        }
        facts.Insert(0, ("temple", see ? SeeState(religion) : ReligionDisplay.HierarchyValue(religion), ShellColors.Text, null));
        float top = RealmShell.Head(page, tabs.ToArray(), facts.ToArray());

        switch (_tab)
        {
            case SeeEmpires: DrawEmpires(page, top, empires); break;
            case SeeHeads:
                List<ReligionExtension.ReligionHeadRecord> heads = ReligionHeads.Of(religion);
                DrawHeads(page.Card(0f, top, page.W, page.H - top, F("religion_card_heads", ReligionDisplay.HeadTitle(religion)), "tablet", heads.Count.ToString()), heads, 3, "religion:heads");
                break;
            case SeeRift when caliphal: DrawCaliphates(page, top); break;
            case SeeRift when schism != null: DrawSchism(page, top, schism); break;
            case SeeRift: DrawLastSchism(page, top, last); break;
            default:
                if (see) DrawSee(page, top);
                else DrawNoSee(page, top, root);
                break;
        }
    }

    private void DrawFollowers(Pane card, IEnumerable<Kingdom> focus) =>
        ShellMap.Realms(card, 0f, 0f, card.W, card.H, "religion:see:" + _religion.id, new HashSet<Kingdom>(focus), L("mini_map_zoom_hint"),
            kingdom => $"{kingdom.GetKingdomFullName()} · {(kingdom.hasReligion() ? kingdom.religion.name : L("religion_tip_no_faith"))}", OpenKingdom);

    // ───────── 教廷 ─────────
    private void DrawSee(Pane page, float top)
    {
        Religion religion = _religion;
        Kingdom seat = PapacySystem.Papacy(religion);
        PersonView head = PapacySystem.PopePerson(religion);
        const float upper = 258f, left = 586f;
        Pane who = page.Card(0f, top, left, upper, ReligionDisplay.HeadTitle(religion), "staff", seat != null ? seat.GetKingdomName() : L("papacy_see_lost"), true);
        who.Avatar(head, 4f, 4f, 110f, null, head.Exists ? () => ShellPeople.Open(head) : null, seat);
        who.Text(head.Exists ? head.Name : L("label_none"), 130f, 4f, who.W - 250f, 28f, ShellColors.Gold, 20f);
        who.Text(ReligionDisplay.HeadCaption(religion, head), 130f, 34f, who.W - 250f, 24f, ShellColors.Muted, 15f);
        if (seat != null) who.Flag(seat, who.W - 106f, 4f, 102f, () => OpenKingdom(seat));
        // 记着的现任教宗是不是他：单位编号、族谱编号两种记法都认(见 RulerKeys)
        var data = religion.GetOrCreate();
        int chosen = head.Exists && RulerKeys.Is(seat, head, data.LeaderID) ? data.PopeChosenBy : 0;
        City holy = PapacySystem.HolyCity(religion);
        who.Line(130f, 86f, who.W - 130f, "seal", L("religion_row_chosen"), L("religion_chosen_" + chosen),
            chosen == PapalElection.ByConclave ? ShellColors.Green : chosen == PapalElection.ByImposition ? ShellColors.Red : ShellColors.Text);
        bool papal = PopeLegitimacy.Applies(religion);
        int legitimacy = papal ? PopeLegitimacy.Get(religion) : 0;
        float authority = PapacySystem.Authority(religion), half = (who.W - 16f) / 2f;
        who.Line(0f, 124f, half, "sun", L("papacy_holy_city"), holy?.GetCityName() ?? L("papacy_see_lost"), holy != null ? ShellColors.Gold : ShellColors.Red, null,
            holy != null ? () => CultureNav.OpenCity(holy) : null);
        who.Line(half + 16f, 124f, half, "temple", L("papacy_state"), SeeState(religion));
        who.Meter(0f, 160f, half, "staff", L("papacy_authority"), authority / 100f, ShellColors.Purple, $"{authority:0}", 50f);
        if (papal)
            who.Meter(half + 16f, 160f, half, "seal", L("religion_pope_legitimacy"), legitimacy / 100f,
                legitimacy < PopeLegitimacy.AntipopeBelow ? ShellColors.Red : ShellColors.Gold, legitimacy.ToString(), 70f);

        float x = left + Gap, side = page.W - x;
        Pane parts = page.Card(x, top, side, upper, L("religion_card_pope_legitimacy"), "seal", papal ? legitimacy.ToString() : "—");
        List<(string key, int value)> breakdown = papal ? PopeLegitimacy.Breakdown(religion) : new List<(string, int)>();
        if (!papal) parts.Empty("seal", L("religion_caliph_legitimacy_hint"));
        Pane list = parts.Scroll(0f, 0f, parts.W, parts.H, breakdown.Count * 29f, "religion:legitimacy");
        for (int i = 0; i < breakdown.Count; i++)
        {
            (string key, int value) = breakdown[i];
            bool plain = key == "pope_legit_base";
            list.Line(0f, i * 29f, list.W, plain ? "seal" : value < 0 ? "broken_chain" : "imperial_seal", L(key), value > 0 && !plain ? $"+{value}" : value.ToString(),
                value < 0 ? ShellColors.Red : plain ? ShellColors.Text : ShellColors.Green);
        }

        float below = top + upper + Gap, tall = page.H - below;
        bool naming = ReligionFaith.IsPapal(religion);
        Pane map = page.Card(0f, below, naming ? left : page.W, tall, L("religion_obedient_realms"), "title", _states.Count.ToString());
        DrawFollowers(map, _states);
        if (naming) DrawNaming(page.Card(x, below, side, tall, L("religion_card_tianxia_name"), "hall_seat"));
    }

    // 天下之名：只有教廷能授，也只授教廷所在天下这一个(见 RealmNamingSystem.SeeLead)
    private void DrawNaming(Pane card)
    {
        EmpireCore realm = RealmNamingSystem.SeeLead(_religion);
        Empire universal = realm == null ? null : RealmNamingSystem.OtherUniversal(realm, null);
        string name = realm == null ? "" : RealmNamingSystem.TianxiaBaseName(realm);
        if (string.IsNullOrWhiteSpace(name)) name = L("label_none");
        card.Icon("hall_seat", (card.W - 84f) / 2f, 6f, 84f);
        card.Text(name, 0f, 94f, card.W, 34f, ShellColors.Gold, 22f, TextAnchor.MiddleCenter);
        card.Line(0f, 140f, card.W, "title", L("religion_row_see_realm"), realm == null ? L("label_none") : TianxiaSystem.Name(realm), ShellColors.Gold, null,
            realm != null ? () => TianxiaWindow.Open(realm) : null);
        card.Line(0f, 170f, card.W, "edict", L("religion_row_grant_name"), name, ShellColors.Gold);
        card.Line(0f, 200f, card.W, "crown", L("religion_row_universal"), universal != null ? universal.GetEmpireFullName() : L("religion_universal_none"),
            universal != null ? ShellColors.Cyan : ShellColors.Muted, null, universal != null ? () => OpenKingdom(universal.CoreKingdom) : null);
        float need = ShellText.HeightOf(L("religion_tianxia_name_hint"), card.W - 14f, 13f);
        card.Scroll(0f, 238f, card.W, card.H - 238f, need, "religion:naming").Paragraph(0f, 0f, card.W - 14f, L("religion_tianxia_name_hint"), ShellColors.Muted, 13f);
    }

    // 教派、地方教会没有教廷：号召力所在的本宗/正教，与本教自己的中心
    private void DrawNoSee(Pane page, float top, Religion root)
    {
        Religion religion = _religion;
        bool branch = ReligionSphere.IsBranch(religion);
        PersonView pope = root != null ? PapacySystem.PopePerson(root) : default;
        Kingdom papacy = root != null ? PapacySystem.Papacy(root) : null;
        City holy = ReligionSphere.HolySite(religion) ?? (root != null ? PapacySystem.HolyCity(root) : null), center = ReligionSphere.Center(religion);
        const float left = 420f;
        Pane see = page.Card(0f, top, left, 250f, L("religion_card_root_see"), "staff", root != null ? root.name : L("label_none"), true);
        see.Person(0f, 0f, see.W, 78f, pope, pope.Exists ? pope.Name : L("label_none"), root != null ? ReligionDisplay.HeadCaption(root, pope) : null, null, false, null, papacy);
        see.Line(0f, 88f, see.W, "sun", L("papacy_holy_city"), holy?.GetCityName() ?? L("label_none"), ShellColors.Gold, null, holy != null ? () => CultureNav.OpenCity(holy) : null);
        see.Line(0f, 118f, see.W, "temple", root != null ? ReligionDisplay.HierarchyName(root) : L("religion_hierarchy_papacy"), papacy != null ? papacy.GetKingdomName() : L("papacy_see_lost"),
            papacy != null ? ShellColors.Text : ShellColors.Red, null, papacy != null ? () => OpenKingdom(papacy) : null);
        if (root != null) see.Button(L("religion_view_this"), 0f, see.H - 34f, see.W, 32f, () => Open(root, Page.Papacy), true);

        Pane own = page.Card(0f, top + 258f, left, page.H - top - 258f, religion.name, ReligionBadge.Of(religion), null);
        own.Line(0f, 0f, own.W, "temple", L("religion_center_city"), center?.GetCityName() ?? L("label_none"), null, null, center != null ? () => CultureNav.OpenCity(center) : null);
        own.Line(0f, 30f, own.W, "flag", L("religion_holy_owner"), center?.kingdom?.GetKingdomName() ?? L("label_none"), null, null,
            center?.kingdom != null ? () => OpenKingdom(center.kingdom) : null);
        float y = 60f;
        if (branch)
        {
            own.Line(0f, y, own.W, "broken_chain", L("religion_row_split_cause"), ReligionDisplay.SplitCause(religion), ShellColors.Purple);
            y += 30f;
        }
        own.Paragraph(0f, y + 10f, own.W, F(branch ? "religion_branch_hint" : "religion_local_hint", religion.name, root != null ? root.name : L("label_none"),
            root != null ? ReligionDisplay.HeadTitle(root) : L("papacy_pope"), holy?.GetCityName() ?? L("label_none"), center?.GetCityName() ?? L("label_none")), ShellColors.Muted, 14f);

        DrawFollowers(page.Card(left + Gap, top, page.W - left - Gap, page.H - top, L("religion_obedient_realms"), "title", _states.Count.ToString()), _states);
    }

    // ───────── 各帝国 ─────────
    private void DrawEmpires(Pane page, float top, List<Empire> empires)
    {
        Pane card = page.Card(0f, top, page.W, page.H - top, L("religion_card_empires"), "crown", empires.Count.ToString());
        if (empires.Count == 0)
        {
            card.Empty("crown", L("religion_empires_none"));
            return;
        }
        const float row = 78f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (empires.Count + 1) / 2 * row, "religion:empires");
        float width = (list.W - 6f) / 2f;
        for (int i = 0; i < empires.Count; i++)
        {
            Empire empire = empires[i];
            Kingdom core = empire.CoreKingdom;
            bool banned = PapacySystem.IsExcommunicated(empire), crowned = PapacySystem.IsCrowned(empire);
            string detail = EmpireDetail(empire);
            Pane cell = list.Cell(i % 2 * (width + 6f), i / 2 * row, width, row - 6f);
            cell.Flag(core, 8f, 10f, 72f);
            cell.Text(empire.GetEmpireFullName(), 92f, 6f, width - 136f, 24f, ShellColors.Text);
            cell.Text(detail, 92f, 30f, width - 136f, 38f, banned ? ShellColors.Red : crowned ? ShellColors.Green : ShellColors.Muted, 13f, TextAnchor.UpperLeft, true);
            cell.Icon(banned ? "sentencing" : "crown", width - 38f, 22f, 28f, !banned && !crowned);
            cell.Hit(0f, 0f, width, row - 6f, () => OpenKingdom(core), empire.GetEmpireFullName(), detail);
        }
    }

    private static string EmpireDetail(Empire empire)
    {
        // 大分裂中先标奉哪位教宗(见 PapacySystem.Antipope)；有对立哈里发时末尾标奉哪位哈里发(见 IslamicSchismSystem)
        string obedience = ReligionDisplay.ObedienceTag(empire.CoreKingdom), detail = EmpirePapalDetail(empire), caliph = IslamicSchismSystem.ObedienceLabel(empire);
        if (obedience.Length > 0) detail = obedience + " · " + detail;
        return caliph.Length > 0 ? detail + " · " + caliph : detail;
    }

    private static string EmpirePapalDetail(Empire empire)
    {
        if (!PapacySystem.Applies(empire) && !PapacySystem.AppliesCaliphal(empire)) return L("religion_empire_na");
        var state = PapacySystem.State(empire);
        if (PapacySystem.IsExcommunicated(empire)) return L("papacy_crown_banned");
        string crown = L(PapacySystem.IsCrowned(empire)
            ? state.self_crowned ? "papacy_crown_self" : state.crowned_by_rival ? "papacy_crown_antipope" : "papacy_crown_pope"
            : HolyRomanSystem.Romzug(empire) == HolyRomanSystem.RomzugTravelling ? "religion_romzug" : "papacy_crown_none");
        return !PapacySystem.Applies(empire) ? crown
            : F("religion_empire_detail", crown, L("papacy_investiture_" + PapacySystem.Investiture(empire)), MoneyDisplay.Format(state.tithe_paid));
    }

    // ───────── 历代 ─────────
    // 新的在前；按族谱认人(并回人口的也取得到现在的名字，见 ReligionHeads.Person)
    private static void DrawHeads(Pane card, List<ReligionExtension.ReligionHeadRecord> heads, int columns, string keep)
    {
        if (heads.Count == 0)
        {
            card.Empty("tablet", L("religion_heads_none"));
            return;
        }
        const float row = 82f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (heads.Count + columns - 1) / columns * row, keep);
        float width = (list.W - 6f * (columns - 1)) / columns;
        int at = 0;
        foreach (ReligionExtension.ReligionHeadRecord record in Enumerable.Reverse(heads))
        {
            PersonView person = ReligionHeads.Person(record);
            bool reigning = record.to < 0d;
            string name = ReligionHeads.Alive(person) ? person.Name : record.name,
                years = $"{HistoryDateFormatter.GetYear(record.from)} — {(reigning ? L("religion_head_now") : HistoryDateFormatter.GetYear(record.to))}",
                how = L(record.chosen_by > 0 ? "religion_chosen_" + record.chosen_by : "religion_head_succeeded");
            if (!reigning && !string.IsNullOrEmpty(record.end)) how += " · " + L(record.end);
            list.Person(at % columns * (width + 6f), at / columns * row, width, row - 6f, person, name, years, how, reigning, null, null, null, HeadDetail(record));
            at++;
        }
    }

    private static string HeadDetail(ReligionExtension.ReligionHeadRecord record)
    {
        bool reigning = record.to < 0d;
        int years = reigning ? Date.getYearsSince(record.from) : Mathf.Max(0, Date.getYear(record.to) - Date.getYear(record.from));
        string detail = F("religion_head_detail", HistoryDateFormatter.GetYear(record.from), reigning ? L("religion_head_now") : HistoryDateFormatter.GetYear(record.to), years,
            L(record.chosen_by > 0 ? "religion_chosen_" + record.chosen_by : "religion_head_succeeded"));
        return reigning || string.IsNullOrEmpty(record.end) ? detail : detail + " · " + L(record.end);
    }

    // ───────── 大分裂 ─────────
    // 上面一条两边各占几成；左右各一位教宗与服从的国；底下对立一线的历任
    private void DrawSchism(Pane page, float top, PapalSchismData schism)
    {
        Religion religion = _religion;
        (List<Kingdom> rome, List<Kingdom> rival) = PapacySystem.Obediences(religion);
        float share = PapacySystem.AntipopeShare(religion);
        Pane bar = page.Card(0f, top, page.W, 92f, L("religion_card_schism"), "broken_chain",
            F("religion_schism_header", Date.getYearsSince(schism.started_at), ReligionDisplay.SchismCause(schism)));
        bar.Text($"{1f - share:P0}", 0f, 0f, 60f, 28f, ShellColors.Gold, 18f);
        bar.Bar(66f, 6f, bar.W - 132f, 18f, (1f - share, ShellColors.Gold), (share, ShellColors.Red));
        bar.Text($"{share:P0}", bar.W - 60f, 0f, 60f, 28f, ShellColors.Red, 18f, TextAnchor.MiddleRight);

        List<RivalPopeRecord> line = schism.line ?? new List<RivalPopeRecord>();
        const float foot = 130f;
        float y = top + 100f, half = (page.W - Gap) / 2f, tall = page.H - y - foot - Gap;
        Kingdom patron = PapacySystem.AntipopeSee(religion);
        DrawObedience(page.Card(0f, y, half, tall, L("religion_schism_side_rome"), "staff", F("religion_schism_side_detail", rome.Count, $"{1f - share:P0}")),
            PapacySystem.PopePerson(religion), L("papacy_pope"), PapacySystem.SeeCity(religion)?.GetCityName() ?? L("papacy_see_lost"), PapacySystem.Papacy(religion), rome, "religion:rome");
        DrawObedience(page.Card(half + Gap, y, half, tall, L("religion_schism_side_antipope"), "broken_chain", F("religion_schism_side_detail", rival.Count, $"{share:P0}")),
            PapacySystem.AntipopePerson(religion), L("papacy_antipope"), F("religion_schism_see_detail", schism.see_city_name, patron?.GetKingdomName() ?? L("label_none")), patron, rival,
            "religion:rival");

        Pane past = page.Card(0f, page.H - foot, page.W, foot, L("religion_schism_line"), "tablet", line.Count.ToString());
        if (line.Count == 0) past.Text(L("label_none"), 0f, 0f, past.W, past.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        const int columns = 5;
        Pane list = past.Scroll(0f, 0f, past.W, past.H, (line.Count + columns - 1) / columns * 36f, "religion:line");
        float width = (list.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < line.Count; i++)
        {
            RivalPopeRecord record = line[i];
            string text = F("religion_schism_line_entry", record.name, HistoryDateFormatter.GetYear(record.from),
                record.to < 0d ? L("religion_head_now") : HistoryDateFormatter.GetYear(record.to));
            Pane cell = list.Cell(i % columns * (width + 6f), i / columns * 36f, width, 32f, record.to < 0d);
            cell.Text(text, 6f, 0f, width - 12f, 32f, record.to < 0d ? ShellColors.Gold : ShellColors.Text, 13f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, 32f, null, text);
        }
    }

    private static void DrawObedience(Pane card, PersonView person, string post, string note, Kingdom seat, List<Kingdom> realms, string keep)
    {
        card.Person(0f, 0f, card.W, 84f, person, person.Exists ? person.Name : L("label_none"), post, note, false, null, seat);
        if (realms.Count == 0)
        {
            card.Text(L("label_none"), 0f, 90f, card.W, card.H - 90f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        const int columns = 2;
        Pane list = card.Scroll(0f, 92f, card.W, card.H - 92f, (realms.Count + columns - 1) / columns * 46f, keep);
        float width = (list.W - 6f) / columns;
        for (int i = 0; i < realms.Count; i++)
        {
            Kingdom realm = realms[i];
            Pane cell = list.Cell(i % columns * (width + 6f), i / columns * 46f, width, 40f);
            cell.Flag(realm, 6f, 5f, 42f);
            cell.Text(realm.GetKingdomName(), 56f, 0f, width - 64f, 40f, ShellColors.Text, 15f);
            cell.Hit(0f, 0f, width, 40f, () => OpenKingdom(realm), realm.GetKingdomFullName(), StateDetail(realm));
        }
    }

    private static void DrawLastSchism(Pane page, float top, PapalSchismData last)
    {
        Pane card = page.Card(0f, top, page.W, page.H - top, L("religion_schism_last"), "broken_chain");
        float x = (card.W - 560f) / 2f, y = card.H / 2f - 130f;
        card.Icon("broken_chain", (card.W - 84f) / 2f, y, 84f, true);
        card.Text(ReligionDisplay.SchismCause(last), 0f, y + 92f, card.W, 34f, ShellColors.Gold, 20f, TextAnchor.MiddleCenter);
        string outcome = ReligionDisplay.SchismOutcome(last);
        card.Line(x, y + 140f, 560f, "calendar", L("religion_schism_span"), $"{HistoryDateFormatter.GetYear(last.started_at)} — {HistoryDateFormatter.GetYear(last.ended_at)}");
        card.Line(x, y + 172f, 560f, "edict", L("religion_schism_outcome"), outcome, ShellColors.Text, outcome);
    }

    // ───────── 对立哈里发 ─────────
    // 左：现存对立哈里发(点开其国)、已废的；右上：各对立一线的历任；右下：复古运动(新的在前)
    private void DrawCaliphates(Pane page, float top)
    {
        Religion religion = _religion;
        List<RivalCaliphateData> active = IslamicSchismSystem.ActiveRivals(religion),
            ended = IslamicSchismSystem.AllRivals(religion).Where(rival => rival.ended_at >= 0d).OrderByDescending(rival => rival.ended_at).ToList();
        List<ReformMovementData> movements = IslamicSchismSystem.Movements(religion).OrderByDescending(movement => movement.founded_at).ToList();
        float half = (page.W - Gap) / 2f, tall = (page.H - top - Gap) / 2f, x = half + Gap, y = top + tall + Gap;

        Pane now = page.Card(0f, top, half, tall, L("religion_card_rival_caliphs"), "broken_chain", active.Count.ToString(), active.Count > 0);
        if (active.Count == 0) now.Empty("shield", L("religion_rival_caliphs_none"));
        else Notes(now, active.Select(rival => (IslamicSchismSystem.Seat(rival), IslamicSchismSystem.RivalSummary(rival), ShellColors.Text)).ToList(), "broken_chain", "religion:rivals");

        Pane gone = page.Card(0f, y, half, tall, L("religion_card_rival_caliphs_ended"), "tablet", ended.Count.ToString());
        if (ended.Count == 0) gone.Empty("tablet", L("label_none"));
        else Notes(gone, ended.Select(rival => ((Kingdom)null, IslamicSchismSystem.RivalEndedSummary(rival), ShellColors.Muted)).ToList(), "tablet", "religion:ended");

        var heads = active.Where(rival => rival.heads is { Count: > 0 })
            .SelectMany(rival => Enumerable.Reverse(rival.heads).Select(record => (seat: IslamicSchismSystem.Seat(rival)?.capital?.GetCityName() ?? rival.seat_name, record))).ToList();
        Pane line = page.Card(x, top, half, tall, L("religion_tab_heads"), "staff", heads.Count.ToString());
        if (heads.Count == 0) line.Empty("staff", L("religion_heads_none"));
        Pane list = line.Scroll(0f, 0f, line.W, line.H, heads.Count * 74f, "religion:rival-heads");
        for (int i = 0; i < heads.Count; i++)
        {
            (string seat, ReligionExtension.ReligionHeadRecord record) = heads[i];
            PersonView person = ReligionHeads.Person(record);
            list.Person(0f, i * 74f, list.W, 68f, person, ReligionHeads.Alive(person) ? person.Name : record.name, F("religion_card_rival_heads", seat), HeadDetail(record), record.to < 0d);
        }

        Pane reform = page.Card(x, y, half, tall, L("religion_card_reform_movements"), "book", movements.Count.ToString());
        if (movements.Count == 0) reform.Empty("book", L("label_none"));
        else Notes(reform, movements.Select(movement => ((Kingdom)null, IslamicSchismSystem.MovementSummary(movement), movement.stage == 2 ? ShellColors.Muted : ShellColors.Orange)).ToList(),
            "book", "religion:movements");
    }

    // 一条一格：旗或图标、一两行字；有国的点开那国
    private static void Notes(Pane card, List<(Kingdom realm, string text, Color32 color)> notes, string icon, string keep)
    {
        const float row = 62f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, notes.Count * row, keep);
        for (int i = 0; i < notes.Count; i++)
        {
            (Kingdom realm, string text, Color32 color) = notes[i];
            Pane cell = list.Cell(0f, i * row, list.W, row - 6f);
            if (realm != null) cell.Flag(realm, 6f, 10f, 48f);
            else cell.Icon(icon, 16f, 14f);
            cell.Text(text, 62f, 0f, cell.W - 70f, row - 6f, color, 14f, TextAnchor.MiddleLeft, true);
            cell.Hit(0f, 0f, cell.W, row - 6f, realm != null ? () => OpenKingdom(realm) : null, realm != null ? realm.GetKingdomFullName() : L("ReligionInfoWindow Title"), text);
        }
    }
}
