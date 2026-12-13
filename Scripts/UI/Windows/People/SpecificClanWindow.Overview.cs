using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 门第(参考稿 c04)：页首改族名；上面一条门户高低(宗族 → 豪族 → 世家，走到哪一等、门第分的八个分项)；
// 下面左：宗子与门第诸项；中：门第走势、在朝、最近往事；右：朝廷处置、与本朝恩义(见 .House)。不入豪族的换成显赫族人
public partial class SpecificClanWindow
{
    private const int NotableCount = 6, CourtSeats = 3, RecentDeeds = 3;
    private const float LadderH = 212f, BelowTop = Top + LadderH + Gap, BelowH = BodyH - LadderH - Gap, TrendH = 176f, CourtH = 134f;
    private static readonly string[] PartIcons = { "hu", "tablet", "farmland", "temple", "people", "calendar", "phoenix", "money_bag" };

    private void DrawOverview(Pane page)
    {
        PersonalClanIdentity founder = SpecificClanManager.getPerson(_sc.founder);
        // 世家另记族众(远支旁系，见 GentrySystem.Kin)：写族众，悬停注谱上在世的人数
        int members = GentrySystem.Members(_sc, _living.Count), officials = _living.Count(OnOffice);
        CompanyRealm realm = _ruling == null && GentrySystem.IsLanded(_sc) ? GentrySystem.RealmOf(_sc) : null;
        if (realm != null && GentrySystem.IsRoyal(_sc, realm)) realm = null;
        var facts = new List<(string, string, Color32, string)>
        {
            ("tablet", Year(_sc.established_timestamp), ShellColors.Muted,
                founder == null ? LM.Get("clan_overview_established") : string.Format(LM.Get("clan_overview_founder_chip"), founder.name)),
            ("people", UIHelper.ShortCount(members), members > 0 ? ShellColors.Green : ShellColors.Red,
                PopulationHint() ?? string.Format(LM.Get("clan_members_chip"), UIHelper.ShortCount(_living.Count), UIHelper.ShortCount(_people.Count))),
            ("hu", officials.ToString(), ShellColors.Gold, LM.Get("clan_kpi_officials"))
        };
        if (realm != null)
        {
            (string stance, Color32 tone) = StanceText(GentrySystem.Stance(_sc, realm));
            facts.Add(("seal", stance, tone, string.Format(LM.Get("clan_card_regard"), realm.ShortName)));
        }
        RealmShell.Head(page, new (string, bool, UnityAction)[0], facts.ToArray());
        page.Icon("brush", 0f, 1f);
        page.Hit(0f, 0f, 30f, 30f, null, LM.Get("clan_rail_rename"));
        page.Input(34f, 0f, 190f, 30f, _sc.name, LM.Get("clan_rail_rename"), Rename, 12);

        DrawLadder(page.Card(0f, Top, page.W, LadderH, LM.Get("clan_card_ladder"), "gentry", LegsLine()));
        DrawStanding(page.Card(0f, BelowTop, 292f, BelowH, LM.Get("clan_card_pedigree"), "imperial_seal",
            _sc.gentry && _sc.gentry_since >= 0d ? string.Format(LM.Get("clan_card_pedigree_since"), Year(_sc.gentry_since)) : null));
        DrawTrend(page.Card(300f, BelowTop, 390f, TrendH, LM.Get("clan_card_trend"), "temple", TrendSpan()));
        DrawCourtCard(page);
        DrawRecent(page);

        const float right = 698f, acts = 222f;
        float width = page.W - right;
        if (realm == null)
        {
            DrawNotables(page.Card(right, BelowTop, width, BelowH, LM.Get("clan_card_notables"), "minister"));
            return;
        }
        DrawActs(page.Card(right, BelowTop, width, acts, LM.Get("clan_card_acts"), "edict", null, true));
        DrawRegard(page.Card(right, BelowTop + acts + Gap, width, BelowH - acts - Gap, string.Format(LM.Get("clan_card_regard"), realm.ShortName), "seal"), realm);
    }

    // 族人现在在哪座城(虚拟族人按并入时所在的城)
    private static string CityName(PersonalClanIdentity person) => GentrySystem.MemberCity(person)?.GetCityName();

    // 有未单独入谱的族众时的一句说明；没有为空
    private string PopulationHint()
    {
        int unrecorded = GentrySystem.UnrecordedMembers(_sc, _living.Count);
        return unrecorded <= 0 ? null : string.Format(LM.Get("clan_population_hint"), UIHelper.ShortCount(GentrySystem.Members(_sc, _living.Count)),
            UIHelper.ShortCount(_living.Count), UIHelper.ShortCount(unrecorded));
    }

    // ───────── 门户高低 ─────────
    // 官·田·商三足(见 GentrySystem.Legs)：门第里官爵先世、田产、家资各占几分
    private string LegsLine()
    {
        if (_ruling != null || !_sc.gentry_assessed || _sc.gentry_parts == null) return null;
        (float office, float land, float wealth) = GentrySystem.Legs(_sc);
        return string.Format(LM.Get("gentry_legs_value"), office.ToString("0"), land.ToString("0"), wealth.ToString("0"));
    }

    private void DrawLadder(Pane card)
    {
        // 在位皇室不评门第(见 GentrySystem)，存着的门第分是登基前的旧数，不显示
        if (_ruling != null || !_sc.gentry_assessed)
        {
            card.Icon(_ruling != null ? "crown" : "gentry", card.W / 2f - 28f, 8f, 56f, _ruling == null);
            card.Text(_standing.text, 0f, 70f, card.W, 28f, PeopleKit.Tone(_standing.hex), 18f, TextAnchor.MiddleCenter);
            card.Text(LM.Get("clan_pedigree_unassessed_hint"), 0f, 102f, card.W, 44f, ShellColors.Muted, 14f, TextAnchor.UpperCenter, true);
            return;
        }
        bool great = _sc.gentry, landed = GentrySystem.IsLanded(_sc);
        float pedigree = GentrySystem.Pedigree(_sc);
        (float years, int cities, bool office) = GentrySystem.HouseProgress(_sc);
        int met = (years >= GentryHouseRules.HouseYears ? 1 : 0) + (cities >= GentryHouseRules.HouseCities ? 1 : 0) + (office ? 1 : 0) +
                  (pedigree >= GentryHouseRules.HouseEnter ? 1 : 0);
        string progress = string.Format(LM.Get("clan_ladder_house_value"), Mathf.RoundToInt(years), cities,
            LM.Get(office ? "clan_ladder_office" : "clan_ladder_no_office"));
        const float gap = 26f, height = 92f;
        float width = (card.W - 2f * gap) / 3f;
        void Step(int index, string icon, string name, string rule, string value, bool reached, bool current, float share)
        {
            float x = index * (width + gap);
            Pane cell = card.Cell(x, 0f, width, height, current);
            cell.Icon(icon, 10f, (height - 56f) / 2f, 56f, !reached);
            Color32 color = current ? ShellColors.Gold : reached ? ShellColors.Green : ShellColors.Muted;
            cell.Text(name, 78f, 8f, width - 88f, 24f, color, 18f);
            cell.Text(value, 78f, 34f, width - 88f, 22f, ShellColors.Text, 15f);
            cell.Bar(78f, 66f, width - 90f, 10f, (Mathf.Clamp01(share), color));
            cell.Hit(0f, 0f, width, height, null, name, rule);
            if (index > 0) card.Text("›", x - gap, 0f, gap, height, reached ? ShellColors.Gold : ShellColors.Locked, 24f, TextAnchor.MiddleCenter);
        }
        Step(0, "people", LM.Get("clan_ladder_clan"), LM.Get("clan_ladder_clan_rule"),
            string.Format(LM.Get("clan_ladder_clan_value"), Generations(), UIHelper.ShortCount(_living.Count)), true, !landed, 1f);
        Step(1, "farmland", GentrySystem.Term("gentry_word_local", _sc), string.Format(LM.Get("clan_ladder_local_rule"), GentrySystem.EnterAt),
            string.Format(LM.Get("clan_ladder_local_value"), Mathf.RoundToInt(pedigree)), landed, landed && !great, pedigree / GentrySystem.EnterAt);
        string house = GentrySystem.Term("gentry_word_house", _sc);
        if (GentrySystem.IsNobility(_sc))
            Step(2, "gentry", house, LM.Get("noble_ladder_rule"), great ? GentrySystem.GradeName(_sc) : LM.Get("noble_ladder_none"), great, great, great ? 1f : 0f);
        else
            Step(2, "gentry", house, string.Format(LM.Get("clan_ladder_house_rule"), GentryHouseRules.HouseYears, GentryHouseRules.HouseCities,
                GentryHouseRules.HouseEnter) + "\n" + progress, great ? GentrySystem.GradeName(_sc) : progress, great, great, great ? 1f : met / 4f);

        // 门第分的八个分项
        int count = GentrySystem.PartIds.Length;
        float[] parts = Enumerable.Range(0, count).Select(i => GentrySystem.Part(_sc, i)).ToArray();
        float most = Mathf.Max(10f, parts.Max()), cellWidth = (card.W - 12f * (count - 1)) / count;
        for (int i = 0; i < count; i++)
        {
            float x = i * (cellWidth + 12f);
            string name = GentrySystem.Term("gentry_part_" + GentrySystem.PartIds[i], _sc);
            card.Icon(PartIcons[i % PartIcons.Length], x, height + 12f, 28f, parts[i] <= 0f);
            card.Text($"{name} {parts[i]:0.#}", x + 34f, height + 10f, cellWidth - 34f, 18f, parts[i] > 0f ? ShellColors.Text : ShellColors.Muted, 14f);
            card.Bar(x + 34f, height + 30f, cellWidth - 34f, 8f, (Mathf.Clamp01(parts[i] / most), ShellColors.Gold));
            card.Hit(x, height + 10f, cellWidth, 32f, null, LM.Get("gentry_parts_title"), $"{name} {parts[i]:0.#}");
        }
    }

    // ───────── 宗子与诸项 ─────────
    private void DrawStanding(Pane card)
    {
        SpecificClan house = GentrySystem.GreatHouse(_sc) ?? _sc;
        HouseHead head = GentrySystem.HeadOf(house);
        PersonalClanIdentity lord = (head != null ? SpecificClanManager.getPerson(head.identity) : null) ?? Heir(_sc);
        float at = 0f;
        if (lord != null)
        {
            string note = head == null ? Life(lord) : string.Format(LM.Get("clan_pedigree_head_value"), LM.Get("clan_pedigree_head"), house.house.heads.Count);
            card.Person(0f, 0f, card.W, 76f, PersonView.Of(lord), lord.name, Post(lord), note, action: () => Focus(lord, Page.Profile), tip: Life(lord));
            at = 82f;
        }
        if (head != null)
        {
            card.Button(LM.Get("clan_page_lineage"), 0f, at, card.W, 28f, () => GentryLineageWindow.Open(house), quiet: true, size: 14f);
            at += 34f;
        }

        var rows = new List<(string icon, string label, string value, Color32 color, UnityAction action, string tip)>();
        void Row(string icon, string key, string value, Color32 color, UnityAction action = null, string tip = null) =>
            rows.Add((icon, LM.Get(key), value, color, action, tip));
        Row("imperial_seal", "clan_pedigree_status", _standing.text, PeopleKit.Tone(_standing.hex));
        if (_sc.gentry_assessed && _ruling == null)
        {
            Row("city", "clan_pedigree_seat", GentrySystem.JunWang(_sc), ShellColors.Gold);
            // 同源各支挂世家之名的是哪一支
            if (house != _sc) Row("houses", "clan_pedigree_house", GentrySystem.JunWang(house), ShellColors.Gold, () => ShowBranch(house));
            if (_sc.house?.peerage is { } peerage)
            {
                bool held = GentrySystem.HoldsPeerage(_sc);
                string title = GentrySystem.PeerageName(_sc);
                Row("crown", "clan_pedigree_peerage", held
                    ? string.Format(LM.Get(peerage.perpetual ? "clan_pedigree_peerage_perpetual" : "clan_pedigree_peerage_value"), title, peerage.generation)
                    : string.Format(LM.Get("clan_pedigree_peerage_ended"), title), held ? ShellColors.Purple : ShellColors.Muted);
            }
            if (GentrySystem.IsLanded(_sc)) ReachRows(Row);
        }
        Empire patron = _sc.gentry_patron_empire_id >= 0 ? ModClass.EMPIRE_MANAGER?.get(_sc.gentry_patron_empire_id) : null;
        if (patron?.data != null && !patron.isRekt()) Row("token", "clan_pedigree_patron", patron.GetEmpireName(), ShellColors.Text);
        if (_sc.HasHistoryEmpire()) Row("imperial_seal", "clan_pedigree_empire", _sc.empire_name, ShellColors.Red);
        List<ClanLandHoldingView> holdings = LandEconomySystem.GetSpecificClanHoldings(_sc);
        Row("farmland", "clan_card_land", $"{string.Format(LM.Get("clan_kpi_cities"), holdings.Count)} · {holdings.Sum(holding => holding.Share):0.#}%",
            ShellColors.Green, () => Go(Page.Land));
        SpecificClan parent = _sc.parent_clan_id >= 0 ? SpecificClanManager.Get(_sc.parent_clan_id) : null;
        Row("houses", "clan_lineage_from", parent == null ? LM.Get("clan_lineage_root") : BranchName(parent), ShellColors.Purple, () => ShowBranch(parent ?? _sc));

        Pane list = card.Scroll(0f, at, card.W + 6f, card.H - at, rows.Count * 30f, "clan_standing");
        for (int i = 0; i < rows.Count; i++)
            list.Line(0f, i * 30f, list.W, rows[i].icon, rows[i].label, rows[i].value, rows[i].color, rows[i].tip ?? rows[i].value, rows[i].action);
    }

    private delegate void StandingRow(string icon, string key, string value, Color32 color, UnityAction action = null, string tip = null);

    // 世家的声势(见 GentrySystem.Kin)：族众与上限、势力、产业、荫户、部曲、坞堡、几年没人出仕
    private void ReachRows(StandingRow row)
    {
        City seat = GentrySystem.Seat(_sc);
        int cap = Mathf.RoundToInt(Mathf.Max(GentrySystem.KinCap(_sc, seat), _living.Count));
        row("people", "clan_pedigree_kin", string.Format(LM.Get("clan_pedigree_kin_value"), UIHelper.ShortCount(GentrySystem.Members(_sc, _living.Count)),
            UIHelper.ShortCount(cap)), ShellColors.Green, () => Go(Page.Members), PopulationHint());
        row("temple", "clan_pedigree_influence", Mathf.RoundToInt(GentrySystem.Influence(_sc)).ToString(), ShellColors.Gold);
        // 产业：家资合计(商号、庄园积蓄、庄园作价、承办分成)、自家作坊商号几处、承办官办厂几处(见 GentrySystem.Wealth)
        int firms = CompanySystem.All.Count(company => company.clan_id == _sc.id && !company.state);
        int contracts = CompanySystem.All.Count(company => company.state && company.contractor_clan_id == _sc.id);
        long wealth = (long)GentrySystem.Wealth(_sc);
        row("money_bag", "clan_pedigree_estate", UIHelper.ShortCount(wealth), ShellColors.Cyan, null, string.Format(LM.Get("clan_pedigree_estate_value"),
            UIHelper.ShortCount(wealth), UIHelper.ShortCount((long)_sc.gentry_purse), firms, contracts));
        int sheltered = GentrySystem.ShelteredBy(_sc), retainers = GentrySystem.Retainers(_sc);
        if (sheltered > 0) row("wheat", "clan_pedigree_sheltered", string.Format(LM.Get("clan_kpi_people"), UIHelper.ShortCount(sheltered)), ShellColors.Cyan);
        if (retainers > 0)
            row("shield", "clan_pedigree_retainers", UIHelper.ShortCount(retainers), ShellColors.Orange, null,
                string.Format(LM.Get("clan_pedigree_retainers_value"), UIHelper.ShortCount(retainers)));
        if (seat != null && GentrySystem.FortressOf(seat) == _sc)
            row("tower", "gentry_fortress_mark", string.Format(LM.Get("clan_pedigree_fortress_value"), GentrySystem.FortressFactor(seat).ToString("0.00")),
                ShellColors.Text);
        float idle = GentrySystem.IdleYears(_sc);
        if (idle >= 1f)
            row("hu", "clan_pedigree_idle", string.Format(LM.Get("clan_pedigree_idle_value"), Mathf.RoundToInt(idle)),
                idle >= GentryHouseRules.IdleGrace ? ShellColors.Red : ShellColors.Text);
    }

    private void ShowBranch(SpecificClan clan)
    {
        _branch = clan == _sc ? null : clan;
        _page = Page.Branches;
        _clanRail = true;
        Pane.ForgetScroll("clan_line");
        Refresh();
    }

    // ───────── 门第走势、在朝、最近往事、显赫族人 ─────────
    private int TrendCount => Mathf.Min(_sc.pedigree_years?.Count ?? 0, _sc.pedigree_values?.Count ?? 0);

    private string TrendSpan() => TrendCount < 2 ? null : string.Format(LM.Get("clan_card_trend_span"), TrendCount);

    // 每年一点(近 80 年)；没评过门第、或门第不到 20 的寒门不记走势(见 GentrySystem.TrendFloor)
    private void DrawTrend(Pane card)
    {
        int count = TrendCount;
        if (count < 2)
        {
            bool never = count == 0 && (!_sc.gentry_assessed || _ruling != null || !_sc.gentry && GentrySystem.Pedigree(_sc) < GentrySystem.TrendFloor);
            card.Text(LM.Get(never ? "label_none" : "clan_trend_waiting"), 0f, 0f, card.W, card.H, ShellColors.Muted, 14f, TextAnchor.MiddleCenter, true);
            return;
        }
        List<int> years = _sc.pedigree_years, values = _sc.pedigree_values;
        List<float> series = values.Take(count).Select(value => (float)value).ToList();
        int high = series.IndexOf(series.Max()), low = series.IndexOf(series.Min());
        card.Curve(0f, 0f, card.W, card.H - 22f, series, ShellColors.Orange);
        card.Text(years[0].ToString(), 0f, card.H - 20f, 90f, 20f, ShellColors.Muted, 13f);
        card.Text($"{values[low]} – {values[high]}", 90f, card.H - 20f, card.W - 180f, 20f, ShellColors.Text, 13f, TextAnchor.MiddleCenter);
        card.Text(years[count - 1].ToString(), card.W - 90f, card.H - 20f, 90f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        card.Hit(0f, 0f, card.W, card.H, null, LM.Get("clan_card_trend"), string.Format(LM.Get("clan_trend_summary"), years[0], years[count - 1],
            values[high], years[high], values[low], years[low]));
    }

    // 在朝(见 GentrySystem.Politics)：本族在中枢的人与官，按人认(纯净地图下的数据官员没有实体)
    private void DrawCourtCard(Pane page)
    {
        const float top = BelowTop + TrendH + Gap;
        List<(PersonView person, string office)> held = GentrySystem.IsLanded(_sc)
            ? GentrySystem.SeatsOf(GentrySystem.RealmOf(_sc), _sc) : new List<(PersonView person, string office)>();
        Pane card = page.Card(300f, top, 390f, CourtH, LM.Get("clan_card_court"), "diet", held.Count == 0 ? null : string.Format(LM.Get("clan_court_chip"), held.Count));
        if (held.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float width = (card.W - 6f * (CourtSeats - 1)) / CourtSeats;
        for (int i = 0; i < Mathf.Min(CourtSeats, held.Count); i++)
        {
            (PersonView person, string office) = held[i];
            PersonalClanIdentity identity = person.Identity;
            float x = i * (width + 6f);
            Pane cell = card.Cell(x, 0f, width, card.H);
            cell.Avatar(person, 4f, (card.H - 44f) / 2f, 44f, ShellPeople.Faction(person, Realm));
            cell.Text(person.Name, 52f, card.H / 2f - 21f, width - 56f, 20f, ShellColors.Text, 14f);
            cell.Text(office, 52f, card.H / 2f, width - 56f, 20f, ShellColors.Gold, 13f);
            cell.Hit(0f, 0f, width, card.H, () =>
            {
                if (identity != null) Focus(identity, Page.Profile);
                else ShellPeople.Open(person);
            }, person.Name, office);
        }
        if (held.Count > CourtSeats)
            page.Hit(300f, top, 390f, 34f, () =>
            {
                _memberFilter = MemberFilter.Office;
                Go(Page.Members);
            }, LM.Get("clan_card_court"), string.Join("\n", held.Skip(CourtSeats).Take(12).Select(item => item.office + " " + item.person.Name)));
    }

    private void DrawRecent(Pane page)
    {
        const float top = BelowTop + TrendH + Gap + CourtH + Gap;
        List<PersonalHistoryRecord> deeds = Deeds();
        Pane card = page.Card(300f, top, 390f, Top + BodyH - top, LM.Get("clan_card_recent"), "book",
            deeds.Count > RecentDeeds ? string.Format(LM.Get("clan_recent_all"), deeds.Count) : null);
        if (deeds.Count == 0) card.Text(LM.Get("clan_chronicle_empty"), 0f, 0f, card.W, card.H, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        int room = Mathf.Min(RecentDeeds, Mathf.FloorToInt((card.H + 4f) / PeopleKit.TimeStep));
        for (int i = 0; i < Mathf.Min(deeds.Count, room); i++) DeedRow(card, i * PeopleKit.TimeStep, card.W, deeds[i]);
        page.Hit(300f, top, 390f, 34f, () => Go(Page.Chronicle), LM.Get("clan_page_chronicle"));
    }

    private void DrawNotables(Pane card)
    {
        List<PersonalClanIdentity> notables = _living.OrderByDescending(OnOffice).ThenByDescending(Renown).ThenBy(person => person.generation)
            .Take(NotableCount).ToList();
        if (notables.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        float height = (card.H - 6f * (NotableCount - 1)) / NotableCount;
        for (int i = 0; i < notables.Count; i++) KinCell(card, 0f, i * (height + 6f), card.W, height, ClanRelation.NONE, notables[i], Page.Profile);
    }
}
