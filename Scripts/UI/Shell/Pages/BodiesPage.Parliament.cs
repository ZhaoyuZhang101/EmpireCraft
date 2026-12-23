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

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 议会，按体制四样，名字取本国实际的机构：
//   · 君主立宪：君主统而不治 + 总理大臣，对席(政府席 | 在野席)；二元君主制时内阁对君主负责；
//   · 议会内阁制共和国：虚位元首 + 总理，弧形席，执政一方描金边，可倒阁；
//   · 总统制(含半总统制)：总统兼政府首脑，国会一致 / 分立，任期固定；
//   · 代表大会制(一党领导、统一战线)：会堂方阵，领导党居中、协商党派分坐两侧，没有倒阁。
// 各省一小页：有地方选举的画各省执政党与得票，代表大会制画各省代表团，普选后画各省选区议席
public sealed partial class BodiesPage
{
    private enum Chamber { Monarchy, Parliamentary, Presidential, Congress }

    private static readonly string[] HouseKeys =
        { "npc", "peoples_assembly", "commune_congress", "congress", "bicameral_parliament", "parliament", "corporative_chamber", "grand_council" };

    private static readonly string[] TwoHouses = { "house_of_lords", "house_of_commons" };

    private static readonly string[] ExecutiveKeys =
        { "state_council", "council_of_ministers", "executive_council", "syndicate_federation", "state_council_meeting", "leaders_office", "presidential_office", "cabinet" };

    private Chamber Kind() => !RepublicSystem.IsRepublic(_empire) ? Chamber.Monarchy
        : RepublicSystem.IsOneParty(_empire) || PartyBanSystem.UsesDemocraticCentralism(_empire) ? Chamber.Congress
        : RepublicSystem.IsParliamentaryRepublic(_empire) ? Chamber.Parliamentary : Chamber.Presidential;

    private static OfficeObject FindOffice(List<OfficeObject> offices, IEnumerable<string> keys) =>
        keys.Select(key => offices.FirstOrDefault(office => office.pre == $"ideology_office_{key}_full")).FirstOrDefault(office => office != null);

    private static string HouseName(Chamber kind, List<OfficeObject> offices)
    {
        List<string> two = TwoHouses.Select(key => FindOffice(offices, new[] { key })?.GetOfficeName(null)).Where(name => name != null).ToList();
        if (two.Count > 0) return string.Join("·", two);
        return FindOffice(offices, HouseKeys)?.GetOfficeName(null) ?? LM.Get(kind switch
        {
            Chamber.Monarchy => "legislature_imperial_diet",
            Chamber.Congress => "legislature_peoples_congress",
            _ => "parliament_title"
        });
    }

    // 政党色取理念色；同一理念的几个党依次调亮
    internal static Dictionary<string, Color32> PartyColors(IEnumerable<ParliamentFactionView> parties)
    {
        var result = new Dictionary<string, Color32>();
        var used = new Dictionary<PartyIdeology, int>();
        foreach (ParliamentFactionView party in parties)
        {
            used.TryGetValue(party.Ideology, out int repeat);
            used[party.Ideology] = repeat + 1;
            result[party.Faction.GetID()] = Color32.Lerp(UIHelper.IdeologyColor(party.Ideology), Color.white, 0.28f * repeat);
        }
        return result;
    }

    private static string IdeologyName(ParliamentFactionView party) => PartySystem.GetIdeologyName(party.Ideology, CultureDoctrines.CultureOf(party.Faction));

    private static List<ParliamentFactionView> Ordered(ParliamentView view) => view.Factions.Where(party => party.Faction != null)
        .OrderBy(party => PartySystem.GetPosition(party.Ideology).E).ThenByDescending(party => party.Seats).ToList();

    private string Terms(PersonView person)
    {
        int served = person.Exists ? ParliamentSystem.GetServedTerms(_empire, person) : 0, limit = ConstitutionSystem.GetClauses(_empire)?.max_terms ?? 0;
        return served <= 0 ? "" : limit > 0 ? string.Format(LM.Get("legislature_terms_of_max"), served, limit) : string.Format(LM.Get("legislature_terms"), served);
    }

    private Body Parliament()
    {
        ParliamentView view = ParliamentSystem.GetView(_empire);
        Chamber kind = Kind();
        List<OfficeObject> offices = CourtSystem.CoreOfficeObjects(_empire);
        List<ParliamentFactionView> ordered = Ordered(view), bySeats = ordered.OrderByDescending(party => party.Seats).ToList();
        Dictionary<string, Color32> colors = PartyColors(ordered);
        PersonView head = _empire.EmperorPerson;
        FixedFaction headParty = FactionOf(head);
        ParliamentFactionView lead = view.Factions.FirstOrDefault(party => party.Governing && party.Faction != null) ?? bySeats.FirstOrDefault();
        int years = ParliamentSystem.TermYears(_empire), most = view.TotalSeats / 2 + 1;
        // 一席一席：执政一方描金边，议员出缺的压暗
        IEnumerable<Seat> SeatsOf(ParliamentFactionView party) => view.Seats.Where(seat => seat.Faction == party.Faction)
            .Select(seat => new Seat(seat.RepresentativePerson.Exists ? colors[party.Faction.GetID()] : ShellColors.Shade(colors[party.Faction.GetID()], 0.4f), party.Governing));

        string headTitle = RepublicSystem.GetHeadOfStateTitle(_empire);
        if (string.IsNullOrWhiteSpace(headTitle)) headTitle = LM.Get("legislature_head_of_state");
        var body = new Body
        {
            Title = HouseName(kind, offices), RowsTitle = LM.Get("ideology_window_parties"), RowsIcon = "party_affairs", Caption = string.Format(LM.Get("cabinet_seats"), view.TotalSeats),
            Header = kind == Chamber.Congress ? string.Format(LM.Get("legislature_header_congress"), view.Term, view.TotalSeats, view.YearsUntilElection)
                : string.Format(LM.Get(kind == Chamber.Presidential ? "legislature_header_presidential" : "legislature_header_parliament"), view.Term, view.YearsUntilElection)
        };
        string legend = "parliament_hemicycle_legend";
        Figure Premier(string title) => Of(view.PrimeMinisterPerson, LM.Get(title), string.IsNullOrWhiteSpace(view.GovernmentType) ? LM.Get("prime_minister_vacant")
            : Join(view.PrimeMinisterFaction?.Name, LM.Get("parliament_government_" + view.GovernmentType)));
        void Opposition(string title)
        {
            PersonView leader = PersonView.Of(RepublicSystem.GetOppositionLeader(_empire));
            if (leader.Alive) body.People.Add(Of(leader, LM.Get(title)));
        }
        switch (kind)
        {
            case Chamber.Monarchy:
            {
                bool responsible = Responsible(view);
                body.Shape = Shape.Benches;
                legend = "legislature_bench_legend";
                body.LeftSeats = bySeats.Where(party => party.Governing).SelectMany(SeatsOf).ToList();
                body.RightSeats = bySeats.Where(party => !party.Governing).SelectMany(SeatsOf).ToList();
                body.People.Add(Of(head, Join(RepublicSystem.CustomHeadTitle(_empire) ?? LM.Get(head.Exists && !head.Male ? "actor_emperor_G" : "actor_emperor_B"),
                    LM.Get(responsible ? "legislature_monarch_reigns" : "legislature_monarch_rules")), LM.Get("legislature_monarch_hereditary")));
                body.People.Add(Premier("prime_minister_title"));
                Opposition("legislature_opposition_leader");
                break;
            }
            case Chamber.Parliamentary:
                body.Middle = ordered.SelectMany(SeatsOf).ToList();
                body.People.Add(Of(head, Join(headTitle, LM.Get("legislature_ceremonial_head")), string.Format(LM.Get("legislature_elected_by_parliament"), Terms(head)).TrimEnd(' ', '·')));
                body.People.Add(Premier("legislature_premier"));
                Opposition("republic_opposition_leader");
                break;
            case Chamber.Presidential:
                body.Middle = ordered.SelectMany(SeatsOf).ToList();
                body.People.Add(Of(head, Join(headTitle, LM.Get("legislature_head_of_both")), Join(NameOf(headParty), Terms(head))));
                break;
            default:
            {
                body.Shape = Shape.Hall;
                legend = "legislature_hall_legend";
                foreach (ParliamentFactionView party in bySeats)
                    (party == lead ? body.Middle : body.LeftSeats.Count <= body.RightSeats.Count ? body.LeftSeats : body.RightSeats).AddRange(SeatsOf(party));
                body.People.Add(Of(head, Join(headTitle, LM.Get("legislature_head_of_state")),
                    head.Alive && lead != null && headParty == lead.Faction ? string.Format(LM.Get("legislature_party_leader"), lead.Faction.Name) : null));
                foreach (OfficeObject office in new[] { FindOffice(offices, ExecutiveKeys), FindOffice(offices, HouseKeys) })
                    if (office != null) body.People.Add(Of(CourtSystem.HolderOf(office), office.GetOfficeName(null), Join(office.GetName(null), NameOf(FactionOf(CourtSystem.HolderOf(office))))));
                break;
            }
        }

        // 政党：理念徽、议席(较上届增减)、得票；执政 / 总统党 / 领导党标出来
        List<FixedFaction> consulted = PartyBanSystem.GetConsultativeParties(_empire);
        foreach (ParliamentFactionView party in bySeats)
        {
            FixedFaction faction = party.Faction;
            string mark = kind == Chamber.Congress ? party == lead ? "legislature_leading_party" : consulted.Contains(faction) ? "consultation_title" : null
                : kind == Chamber.Presidential ? faction == headParty ? "bodies_president_party" : null : party.Governing ? "bodies_governing" : null;
            int moved = party.PreviousSeats < 0 ? 0 : party.Seats - party.PreviousSeats;
            string seats = string.Format(LM.Get(kind == Chamber.Congress ? "legislature_delegates_short" : "parliament_seats_short"), party.Seats);
            body.Legend.Add((colors[faction.GetID()], $"{faction.Name} {party.Seats}"));
            body.Rows.Add(new Row
            {
                Icon = KingdomFlagSystem.PartyBadge(_core, party.Ideology) ?? ShellArt.Emblem(party.Ideology, CultureDoctrines.CultureOf(faction)), Label = Join(faction.Name, mark == null ? null : LM.Get(mark)),
                Value = seats + (moved == 0 ? "" : $" {(moved > 0 ? "+" : "")}{moved}"), Share = party.Seats / (float)Mathf.Max(1, view.TotalSeats), Color = colors[faction.GetID()],
                Tip = Join(IdeologyName(party), $"{party.Seats * 100 / Mathf.Max(1, view.TotalSeats)}%", party.VoteShare < 0f ? null
                    : string.Format(LM.Get("parliament_vote_share"), (party.VoteShare * 100f).ToString("0"))),
                Action = () => UIHelper.OpenFactionDetail(faction, _core)
            });
        }
        body.Tip = string.Join("\n", body.Rows.Select(row => $"{row.Label}  {row.Value}  {row.Tip}")) + (kind == Chamber.Congress ? "" : "\n" + string.Format(LM.Get("parliament_majority_note"), most, view.TotalSeats)) +
                   "\n" + LM.Get(legend);

        ParliamentFacts(body, view, kind, bySeats, headParty, head, consulted, most, years);
        return body;
    }

    private bool Responsible(ParliamentView view) => view.ResponsibleGovernment && ConstitutionSystem.GetClauses(_empire)?.power_center != ConstitutionPowerCenter.DualMonarchy;

    private void ParliamentFacts(Body body, ParliamentView view, Chamber kind, List<ParliamentFactionView> parties, FixedFaction headParty, PersonView head, List<FixedFaction> consulted, int most, int years)
    {
        // 施政纲领 / 议程
        GovernmentAgenda agenda = view.Agenda;
        bool congress = kind == Chamber.Congress;
        body.Facts.Add(("edict", LM.Get("bodies_agenda"), agenda == null ? LM.Get("label_none") : $"{agenda.progress:0}%" + (agenda.stalled ? LM.Get("government_agenda_stalled") : ""),
            agenda == null ? ShellColors.Muted : agenda.stalled ? ShellColors.Orange : ShellColors.Cyan, agenda == null ? LM.Get(congress ? "congress_agenda_none" : "government_agenda_none")
                : string.Format(LM.Get(congress ? "congress_agenda_label" : "government_agenda_label"), LM.Get("constitution_clause_" + agenda.clause),
                    ConstitutionSystem.ValueText(agenda.clause, agenda.target), agenda.progress.ToString("0"))));
        int total = Mathf.Max(1, view.TotalSeats);
        if (kind == Chamber.Presidential)
        {
            // 一致(总统党过半) / 分立(另一党过半) / 无党过半
            int own = parties.FirstOrDefault(party => party.Faction == headParty)?.Seats ?? 0;
            ParliamentFactionView rival = parties.FirstOrDefault(party => party.Faction != headParty && party.Seats * 2 > total);
            bool unified = own * 2 > total;
            body.Facts.Add(("diet", LM.Get("legislature_control"), LM.Get(unified ? "legislature_unified" : rival != null ? "legislature_divided" : "legislature_no_majority"),
                unified ? ShellColors.Green : rival != null ? ShellColors.Red : ShellColors.Orange, unified ? string.Format(LM.Get("legislature_control_president"), own, total)
                    : rival != null ? string.Format(LM.Get("legislature_control_opposition"), rival.Faction.Name, rival.Seats, total) : string.Format(LM.Get("legislature_control_none"), own, total)));
            int limit = ConstitutionSystem.GetClauses(_empire)?.max_terms ?? 0;
            bool last = head.Alive && limit > 0 && ParliamentSystem.GetServedTerms(_empire, head) >= limit;
            body.Facts.Add(("calendar", LM.Get(last ? "legislature_last_term" : "legislature_fixed_term"), "", ShellColors.Orange, LM.Get("legislature_fixed_term")));
        }
        else if (!congress)
        {
            body.Facts.Add(("diet", LM.Get("bodies_majority"), $"{view.GovernmentSeats}/{most}", view.GovernmentSeats >= most ? ShellColors.Green : ShellColors.Orange,
                string.Format(LM.Get("parliament_majority_note"), most, view.TotalSeats)));
            string answer = kind == Chamber.Parliamentary || Responsible(view) ? "legislature_confidence" : "legislature_dual_monarchy";
            body.Facts.Add(("seal", LM.Get(answer), "", ShellColors.Text, LM.Get(answer)));
        }
        if (view.NextSeatCount != view.TotalSeats && view.NextSeatCount > 0)
            body.Facts.Add(("people", LM.Get("bodies_next_seats"), view.NextSeatCount.ToString(), ShellColors.Text, string.Format(LM.Get("parliament_next_seat_count"), view.NextSeatCount)));
        if (consulted.Count > 0)
            body.Facts.Add(("envoy", LM.Get("consultation_title"), consulted.Count.ToString(), ShellColors.Cyan, string.Format(LM.Get("consultation_body"),
                string.Join(LM.Get("list_separator"), consulted.Select(party => $"{party.Name}[{PartySystem.GetIdeologyName(party.Ideology)}]")), PartyBanSystem.ConsultationLegitimacy,
                Mathf.RoundToInt(PartyBanSystem.ConsultationDissent * 100f))));
        if (kind == Chamber.Monarchy && ParliamentSystem.KeepsCabinet(_empire))
        {
            int electors = _empire.GetCabinetPeople().Count(person => person.Alive);
            body.Facts.Add(("crown", LM.Get("electors_title"), electors.ToString(), ShellColors.Text, string.Format(LM.Get("parliament_electoral_college_note"), electors)));
        }
        string how = LM.Get(kind switch
        {
            Chamber.Congress => "legislature_how_congress",
            Chamber.Presidential => "legislature_how_presidential",
            Chamber.Parliamentary => "legislature_how_republic",
            _ => "parliament_how_body"
        });
        how = string.Format(how, view.TotalSeats, years);
        if (kind is Chamber.Monarchy or Chamber.Parliamentary)
            how += "\n" + LM.Get("parliament_politics_body") + (view.ResponsibleGovernment ? "\n" + LM.Get("parliament_responsible_government_body") : "");
        body.Facts.Add(("book", LM.Get("bodies_process"), LM.Get("bodies_look"), ShellColors.Cyan, how));
    }

    // ───────── 各省 ─────────
    private List<Kingdom> ProvinceList()
    {
        if (!ParliamentSystem.HasParliament(_empire)) return new List<Kingdom>();
        bool local = ProvincialPoliticsSystem.HasLocalElections(_empire);
        var districts = new HashSet<long>(ParliamentSystem.GetView(_empire).Seats.Where(seat => seat.District > 0).Select(seat => seat.District));
        if (!local && districts.Count == 0) return new List<Kingdom>();
        return _empire.kingdoms_hashset.Where(kingdom => kingdom != null && !kingdom.isRekt() &&
                (ProvincialPoliticsSystem.IsProvince(_empire, kingdom) || kingdom == _core && districts.Contains(kingdom.id)))
            .OrderByDescending(kingdom => kingdom == _core ? 1 : 0).ThenByDescending(kingdom => kingdom.getPopulationPeople()).ToList();
    }

    private string ProvinceTitle() => LM.Get(Kind() == Chamber.Congress ? "legislature_delegations"
        : ProvincialPoliticsSystem.HasLocalElections(_empire) ? "legislature_local_title" : "legislature_districts");

    private void DrawProvinces(Pane page, float top, List<Kingdom> provinces)
    {
        const int columns = 3;
        const float tall = 92f;
        ParliamentView view = ParliamentSystem.GetView(_empire);
        Chamber kind = Kind();
        bool local = ProvincialPoliticsSystem.HasLocalElections(_empire);
        Dictionary<string, Color32> colors = PartyColors(Ordered(view));
        int next = local ? ProvincialPoliticsSystem.YearsUntilLocalElection(_empire) : -1;
        string header = kind == Chamber.Congress ? LM.Get("legislature_delegations_header") : !local ? LM.Get("legislature_districts_header")
            : string.Format(LM.Get("legislature_local_header"), Mathf.RoundToInt(ProvincialPoliticsSystem.CoalitionProvinceShare(_empire) * 100f),
                next < 0 ? "" : string.Format(LM.Get("legislature_local_next"), next));
        Pane card = page.Card(0f, top, page.W, page.H - top, ProvinceTitle(), "city", header);
        if (local) page.Hit(0f, top, 260f, 40f, null, LM.Get("local_politics_title"), LM.Get("local_politics_help_body"));
        int lines = Mathf.CeilToInt(provinces.Count / (float)columns);
        Pane list = card.Scroll(0f, 0f, card.W, card.H, lines * (tall + Gap) - Gap, "bodies_provinces");
        float wide = (list.W - Gap * (columns - 1)) / columns;
        for (int i = 0; i < provinces.Count; i++)
            DrawProvince(list.Cell(i % columns * (wide + Gap), i / columns * (tall + Gap), wide, tall), provinces[i],
                view.Seats.Where(seat => seat.District == provinces[i].id && seat.Faction != null).ToList(), kind, local, colors);
    }

    // 一省：旗、名字、议席，得票(没有地方选举的是议席)条，执政党；点开那一省的政体
    private void DrawProvince(Pane cell, Kingdom province, List<ParliamentSeatView> seats, Chamber kind, bool local, Dictionary<string, Color32> colors)
    {
        bool center = province == _core;
        Color32 ColorFor(FixedFaction party) => party != null && colors.TryGetValue(party.GetID(), out Color32 color) ? color : ShellArt.ColorOf(party);
        List<(FixedFaction party, float share)> shares = local && !center ? ProvincialPoliticsSystem.GetShares(_empire, province) : new();
        List<(FixedFaction party, int count)> blocs = seats.GroupBy(seat => seat.Faction).Select(group => (group.Key, group.Count())).OrderByDescending(item => item.Item2).ToList();
        cell.Flag(province, 8f, 10f, 34f);
        string count = seats.Count == 0 ? "" : string.Format(LM.Get(kind == Chamber.Congress ? "legislature_delegates_short" : "legislature_district_seats"), seats.Count);
        cell.Text(province.GetKingdomName(), 50f, 8f, cell.W - 138f, 26f, ShellColors.Gold);
        cell.Text(count, cell.W - 84f, 8f, 76f, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        cell.Bar(8f, 42f, cell.W - 16f, 12f, shares.Count > 0 ? shares.Select(item => (item.share, ColorFor(item.party))).ToArray()
            : blocs.Select(item => (item.count / (float)seats.Count, ColorFor(item.party))).ToArray());

        FixedFaction governing = local && !center ? ProvincialPoliticsSystem.GetGoverningParty(_empire, province) : null;
        bool resisting = governing != null && ProvincialPoliticsSystem.IsOppositionHeld(_empire, province);
        FixedFaction shown = governing ?? (local || blocs.Count == 0 ? null : blocs[0].party);
        string status = center ? LM.Get("legislature_province_direct")
            : governing != null ? string.Format(LM.Get("legislature_province_governing"), governing.Name) + (resisting ? LM.Get("legislature_province_resisting") : "")
            : local ? LM.Get("legislature_province_no_election") : shown == null ? "" : $"{shown.Name} {blocs[0].count}/{seats.Count}";
        float x = 8f;
        if (shown != null)
        {
            cell.Picture(ShellArt.Emblem(shown, _core), x, 59f, 28f, 28f);
            x += 33f;
        }
        cell.Text(status, x, 60f, cell.W - x - 8f, 26f, center ? ShellColors.Cyan : governing == null ? ShellColors.Muted : resisting ? ShellColors.Orange : ShellColors.Green, 14f);

        var tip = new List<string>();
        PersonView governor = province.RulerPerson();
        if (governor.Exists) tip.Add(string.Format(LM.Get("legislature_province_governor"), governor.Name));
        tip.AddRange(shares.Where(item => item.party != null).Select(item => $"{item.party.Name} {item.share * 100f:0}%"));
        tip.AddRange(blocs.Select(item => string.Format(LM.Get("legislature_province_seat_line"), item.party.Name, item.count)));
        cell.Hit(0f, 0f, cell.W, cell.H, () =>
        {
            if (province.data == null || province.isRekt()) return;
            SelectedMetas.selected_kingdom = province;
            ScrollWindow.showWindow(nameof(RegimeWindow));
        }, province.GetKingdomName(), string.Join("\n", tip));
    }
}
