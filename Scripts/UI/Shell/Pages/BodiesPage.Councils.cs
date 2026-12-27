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

// 没有议会的各种会议：内阁、中央朝廷(周汉唐)、选帝侯、元老院与城邦同盟、诸部议事会、执委会。
// 人一律按人认(纯净地图下官员、诸侯多半没有实体)
public sealed partial class BodiesPage
{
    // 内阁(律令制)：首辅掌票拟，阁臣两人一行，右边阁席按派系
    private Body Cabinet()
    {
        List<PersonView> members = _empire.GetCabinetPeople();
        int size = Mathf.Max(members.Count, CourtSystem.CabinetSize(_empire));
        string Skill(PersonView person) => !person.Alive ? null : Join(NameOf(FactionOf(person)), string.Format(LM.Get("cabinet_competence"), CourtSystem.Competence(person).ToString("0")));
        var body = new Body
        {
            Title = LM.Get("cabinet_title"), Header = string.Format(LM.Get("cabinet_header"), members.Count, size), Icon = "minister", RowsTitle = LM.Get("cabinet_composition"), RowsIcon = "people",
            People = { Of(members.FirstOrDefault(), LM.Get(DynastyNaming.OfficeKey("cabinet_leader", _core)), Skill(members.FirstOrDefault())) }, Officers = new List<Figure>()
        };
        for (int i = 1; i < size; i++)
        {
            PersonView minister = i < members.Count ? members[i] : default;
            body.Officers.Add(Of(minister, LM.Get("cabinet_minister"), Skill(minister)));
        }
        float efficiency = CourtSystem.CabinetEfficiency(_empire), average = members.Count == 0 ? 0f : members.Average(person => CourtSystem.Competence(person));
        string corruption = (efficiency > 0f ? "-" : "+") + Mathf.Abs(efficiency * 2f).ToString("0.0") + "%";
        body.Facts.Add(("brush", LM.Get("bodies_drafting"), LM.Get(DynastyNaming.OfficeKey("cabinet_leader", _core)), ShellColors.Gold, LM.Get("cabinet_drafting_body")));
        body.Facts.Add(("sentencing", LM.Get("law_discovery_corruption"), corruption, efficiency >= 0f ? ShellColors.Green : ShellColors.Orange,
            string.Format(LM.Get("cabinet_efficiency"), average.ToString("0"), corruption)));
        AddStrategy(body);
        return body;
    }

    // 周、汉、唐：三位核心长官，各部各卿
    private Body CentralCourt(string key, string ministers, params string[] duties)
    {
        List<OfficeObject> cores = CourtSystem.CoreOfficeObjects(_empire), divisions = CourtSystem.DivisionOfficeObjects(_empire);
        var body = new Body
        {
            Title = LM.Get(key + "_title"), Header = LM.Get(key + "_header"), Icon = "palace", RowsTitle = LM.Get("cabinet_composition"), RowsIcon = "people", Officers = new List<Figure>()
        };
        for (int i = 0; i < cores.Count && i < duties.Length; i++)
        {
            string rank = cores[i].GetName(null);
            PersonView holder = CourtSystem.HolderOf(cores[i]);
            body.People.Add(Of(holder, string.IsNullOrWhiteSpace(rank) ? LM.Get(duties[i]) : rank, Join(LM.Get(duties[i]), holder.Alive ? NameOf(FactionOf(holder)) : null)));
        }
        foreach (OfficeObject office in divisions) body.Officers.Add(Of(CourtSystem.HolderOf(office), office.GetOfficeName(null)));
        int filled = body.Officers.Count(figure => figure.Who.Alive);
        body.Facts.Add(("minister", LM.Get(ministers), $"{filled}/{body.Officers.Count}", filled == body.Officers.Count ? ShellColors.Text : ShellColors.Orange, null));
        body.Facts.Add(("book", LM.Get("bodies_process"), LM.Get("bodies_look"), ShellColors.Cyan, LM.Get(key + "_body")));
        body.Facts.Add(("bulb", LM.Get("senate_stage_next"), LM.Get("bodies_look"), ShellColors.Muted, LM.Get(key + "_unlock")));
        AddStrategy(body);
        return body;
    }

    // 选帝侯团：教会三席、世俗四席；出缺时的选举次序
    private Body Electors()
    {
        List<PersonView> electors = _empire.GetCabinetPeople() ?? new List<PersonView>();
        PersonView chief = electors.FirstOrDefault(), emperor = _empire.EmperorPerson;
        // 教会选帝侯是高神权国的城主，世俗选帝侯是最强的几位成员国君主
        List<PersonView> church = electors.Where(person => !KingdomRulers.IsRuler(person)).ToList(), secular = electors.Where(person => KingdomRulers.IsRuler(person)).ToList();
        var body = new Body
        {
            Title = LM.Get("electors_title"), Header = string.Format(LM.Get("bodies_seats_of"), electors.Count, 7), Icon = "crown", RowsTitle = LM.Get("bodies_ranking"), RowsIcon = "list",
            Tip = LM.Get("electors_rule")
        };
        void Place(List<PersonView> seated, int count, string key)
        {
            for (int i = 0; i < Mathf.Max(count, seated.Count); i++)
            {
                PersonView person = i < seated.Count ? seated[i] : default;
                bool first = person.Exists && chief.Exists && person.Id == chief.Id;
                Kingdom home = person.Exists ? HomeOf(person) : null;
                body.Middle.Add(new Seat(person.Alive ? ShellArt.ColorOf(FactionOf(person)) : ShellColors.Blank, first));
                body.People.Add(Of(person, LM.Get(key) + (first ? " · " + LM.Get("electors_chief") : ""), person.Exists ? Join(home?.GetKingdomName(), NameOf(FactionOf(person))) : null, home));
            }
        }
        Place(church, 3, "electors_ecclesiastical_group");
        Place(secular, 4, "electors_secular_group");
        body.Legend = Legend(electors);
        List<(PersonView candidate, Kingdom realm, int votes)> ranking = OfficeSelector.RankElectivePeople(_core);
        body.Rows = Ranking(ranking.Select(item => (item.candidate, item.realm, (long)item.votes, string.Format(LM.Get("senate_votes"), item.votes))), emperor);
        body.Facts.Add(("book", LM.Get("bodies_process"), LM.Get("bodies_look"), ShellColors.Cyan, LM.Get("electors_rule")));
        body.Facts.Add(("list", LM.Get("bodies_ranking"), LM.Get("bodies_by_votes"), ShellColors.Text, LM.Get("electors_ranking")));
        AddStrategy(body);
        return body;
    }

    // 元老院(施行以后)或城邦同盟：一席一位元老，或一席一城邦
    private Body Senate()
    {
        bool senate = CityStateService.HasSenate(_empire);
        List<Kingdom> states = _empire.kingdoms_list.Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom != _core)
            .OrderByDescending(kingdom => kingdom.countTotalWarriors()).ToList();
        List<PersonView> senators = senate ? _empire.GetCabinetPeople() : new List<PersonView>();
        PersonView consul = _empire.EmperorPerson;
        Kingdom home = consul.Alive ? states.FirstOrDefault(kingdom => KingdomRulers.IsRulerOf(consul, kingdom)) : null;
        string consulKey = DynastyNaming.RankKey(RegimeType.ClassicalRepublic, 0, _core);
        var body = new Body
        {
            Title = LM.Get(senate ? "senate_title" : "city_league_title"), Header = string.Format(LM.Get(senate ? "senate_header" : "city_league_header"), senate ? senators.Count : states.Count),
            People = { Of(consul, LM.Has(consulKey) ? LM.Get(consulKey) : LM.Get("legislature_head_of_state"),
                consul.Exists ? Join(home == null ? null : string.Format(LM.Get("senate_leader_detail"), home.GetKingdomName()), NameOf(FactionOf(consul))) : null, home) }
        };
        List<(PersonView candidate, Kingdom realm, int votes)> elective = senate ? OfficeSelector.RankElectivePeople(_core) : new();
        if (senate && senators.Count > 0)
        {
            // 支持第一人选的那一派描金边
            bool leading = elective.Count > 0 && elective[0].votes > 0;
            FixedFaction front = leading ? FactionOf(elective[0].candidate) : null;
            foreach (var group in senators.GroupBy(FactionOf).OrderByDescending(group => group.Count()))
                body.Middle.AddRange(group.Select(_ => new Seat(ShellArt.ColorOf(group.Key), leading && group.Key == front)));
            body.Legend = Legend(senators);
            body.Caption = string.Format(LM.Get("cabinet_seats"), senators.Count);
            body.Tip = string.Join("\n", senators.GroupBy(HomeOf).Where(group => group.Key != null)
                .Select(group => $"{group.Key.GetKingdomName()}{LM.Get("punct_colon")}{string.Join(LM.Get("list_separator"), group.Select(person => person.Name))}")) + "\n" + LM.Get("senate_chamber_legend");
        }
        else
        {
            body.Middle = states.Select(kingdom => new Seat(kingdom.HasRulerPerson() ? ColorOf(kingdom) : ShellColors.Blank, kingdom == home)).ToList();
            body.Legend = states.Select(kingdom => (ColorOf(kingdom), kingdom.GetKingdomName())).ToList();
            body.Tip = string.Join("\n", states.Select(kingdom =>
            {
                PersonView lord = kingdom.RulerPerson();
                return Join(kingdom.GetKingdomName(), lord.Exists ? lord.Name : LM.Get("label_none"), NameOf(FactionOf(lord)));
            })) + "\n" + LM.Get("city_league_chamber_legend");
        }
        // 元老院里有头面的几位(城邦同盟就是各城邦之主)
        body.People.AddRange(senate && senators.Count > 0
            ? senators.OrderByDescending(person => person.Renown).Select(person => Of(person, HomeOf(person)?.GetKingdomName() ?? "", null, HomeOf(person)))
            : states.Where(kingdom => kingdom.HasRulerPerson()).Select(kingdom => Of(kingdom.RulerPerson(), string.Format(LM.Get("senate_leader_detail"), kingdom.GetKingdomName()), null, kingdom)));

        string order;
        if (senate)
        {
            bool votes = elective.Any(item => item.votes > 0);
            order = votes ? "senate_rank_votes" : "senate_rank_renown";
            body.Rows = Ranking(elective.Select(item => votes ? (item.candidate, item.realm, (long)item.votes, string.Format(LM.Get("senate_votes"), item.votes))
                : (item.candidate, item.realm, (long)item.candidate.Renown, item.candidate.Renown.ToString())), consul);
        }
        else
        {
            order = "city_league_rank";
            body.Rows = Ranking(OfficeSelector.RankStrongestPeople(_core).Select(item =>
            {
                long warriors = item.realm?.countTotalWarriors() ?? 0;
                return (item.candidate, item.realm, warriors, UIHelper.ShortCount(warriors));
            }), consul);
        }
        body.RowsTitle = LM.Get(order);
        body.Facts.Add(("book", LM.Get("bodies_process"), LM.Get("bodies_look"), ShellColors.Cyan, LM.Get(senate ? "senate_rule" : "city_league_rule")));
        if (senate && senators.Count == 0) body.Facts.Add(("calendar", LM.Get("senate_forming"), "", ShellColors.Orange, LM.Get("senate_forming")));
        foreach (Kingdom state in states)
        {
            int count = senators.Count(person => HomeOf(person) == state);
            if (count > 0) body.Facts.Add(("city", state.GetKingdomName(), string.Format(LM.Get("cabinet_seats"), count), ShellColors.Text, null));
        }
        return body;
    }

    // 诸部议事会：同部坐在一起；还在推举时按票排人选，家天下以后排各部席位
    private Body TribalCouncil()
    {
        bool elective = ShanrangSystem.Elective(_empire);
        List<Kingdom> tribes = TribalCouncilSystem.Tribes(_empire);
        List<PersonView> members = TribalCouncilSystem.MemberPeople(_empire);
        PersonView ruler = _empire.EmperorPerson;
        var body = new Body
        {
            Title = LM.Get("tribal_council_title"), Header = string.Format(LM.Get(elective ? "tribal_council_header" : "tribal_council_header_hereditary"), members.Count, tribes.Count),
            Caption = members.Count > 0 ? string.Format(LM.Get("cabinet_seats"), members.Count) : null,
            People = { Of(ruler, LM.Get(DynastyNaming.Term(_empire, "emperor")), string.Format(LM.Get("tribal_council_ruler_detail"), _core.GetKingdomName())) }
        };
        List<IGrouping<Kingdom, PersonView>> blocs = members.GroupBy(HomeOf).Where(group => group.Key != null)
            .OrderBy(group => group.Key == _core ? 0 : 1).ThenByDescending(group => group.Count()).ToList();
        foreach (var group in blocs) body.Middle.AddRange(group.Select(_ => new Seat(ColorOf(group.Key), group.Key == _core)));
        if (body.Middle.Count == 0) body.Middle = tribes.Select(_ => new Seat(ShellColors.Blank)).ToList();
        body.Legend = blocs.Select(group => (ColorOf(group.Key), $"{group.Key.GetKingdomName()} {group.Count()}")).ToList();
        body.Tip = string.Join("\n", blocs.Select(group => $"{group.Key.GetKingdomName()}{LM.Get("punct_colon")}{string.Join(LM.Get("list_separator"), group.Select(person => person.Name))}")) +
                   "\n" + LM.Get("tribal_council_chamber_legend");
        body.People.AddRange(blocs.SelectMany(group => group).Where(person => !ruler.Exists || person.Id != ruler.Id)
            .Select(person => Of(person, HomeOf(person)?.GetKingdomName() ?? "", null, HomeOf(person))));
        if (elective)
        {
            var tally = TribalCouncilSystem.TallyPeople(_empire, ShanrangSystem.CandidatePeople(_empire, ruler.Body));
            bool votes = tally.Any(item => item.votes > 0);
            body.RowsTitle = LM.Get(votes ? "tribal_council_rank_votes" : "tribal_council_rank_renown");
            body.Rows = Ranking(tally.Select(item => votes ? (item.person, item.tribe, (long)item.votes, string.Format(LM.Get("senate_votes"), item.votes))
                : (item.person, item.tribe, (long)item.person.Renown, item.person.Renown.ToString())), ruler);
        }
        else
        {
            body.RowsTitle = LM.Get("tribal_council_rank_seats");
            body.Rows = Ranking(tribes.Where(tribe => tribe.HasRulerPerson()).Select(tribe =>
            {
                int count = members.Count(person => HomeOf(person) == tribe);
                return (tribe.RulerPerson(), tribe, (long)count, string.Format(LM.Get("tribal_council_seat_count"), count));
            }).OrderByDescending(item => item.Item3), ruler);
        }
        body.Facts.Add(("book", LM.Get("bodies_process"), LM.Get("bodies_look"), ShellColors.Cyan, LM.Get(elective ? "tribal_council_rule" : "tribal_council_rule_hereditary")));
        if (members.Count == 0) body.Facts.Add(("calendar", LM.Get("tribal_council_forming"), "", ShellColors.Orange, LM.Get("tribal_council_forming")));
        foreach (var group in blocs) body.Facts.Add(("houses", group.Key.GetKingdomName(), string.Format(LM.Get("cabinet_seats"), group.Count()), ShellColors.Text, null));
        return body;
    }

    // 穿越政体：元老院五百二十一席与执委会；名册在 SenateWindow
    private Body Committee()
    {
        TransmigrantState state = TransmigrantSystem.Of(_core);
        if (state == null) return null;
        List<SenatorSeat> seats = state.seats;
        List<SenatorSeat> committee = seats.Where(seat => TransmigrantSystem.IsCore(seat) && seat.generation <= 1)
            .OrderBy(seat => seat.seat == state.chairman_seat ? 0 : 1).ThenBy(seat => seat.seat).ToList();
        var inner = new HashSet<int>(committee.Select(seat => seat.seat));
        int founders = seats.Count(seat => seat.generation <= 1 && !inner.Contains(seat.seat)), heirs = seats.Count(seat => seat.generation > 1 && !inner.Contains(seat.seat));
        int serving = seats.Count(seat => TransmigrantSystem.PersonOfSeat(seat).Alive);
        string chairTitle = LM.Get(DynastyNaming.RankKey(RegimeType.Transmigrant, 0, _core));
        // 临时执委会 → 执行委员会 → 元老院内阁
        string name = LM.Get(state.stage <= 1 ? "transmigrant_bureau_committee_provisional" : state.stage >= 5 ? "transmigrant_bureau_committee_cabinet" : "transmigrant_bureau_committee");
        Color32 first = ShellColors.Gold, second = ShellColors.Cyan, third = ShellColors.For;
        var body = new Body
        {
            Title = LM.Get("transmigrant_bureau_title"), Header = string.Format(LM.Get("transmigrant_senate_chip_seats"), seats.Count), RowsTitle = LM.Get("bodies_seat_kinds"), RowsIcon = "people",
            Caption = string.Format(LM.Get("cabinet_seats"), seats.Count),
            Tip = string.Format(LM.Get("transmigrant_bureau_chamber"), committee.Count, founders, heirs, serving),
            Button = (LM.Get("bodies_open_roll"), () => ScrollWindow.showWindow(nameof(SenateWindow)))
        };
        body.Middle.AddRange(committee.Select(_ => new Seat(first, true)));
        body.Middle.AddRange(Enumerable.Repeat(new Seat(second), founders));
        body.Middle.AddRange(Enumerable.Repeat(new Seat(third), heirs));
        void Kind(string label, int count, Color32 color, string icon)
        {
            body.Legend.Add((color, $"{label} {count}"));
            body.Rows.Add(new Row { Icon = ShellArt.Icon(icon), Label = label, Value = $"{count}/{seats.Count}", Share = count / (float)Mathf.Max(1, seats.Count), Color = color });
        }
        Kind(name, committee.Count, first, "crown");
        Kind(LM.Get("bodies_founders"), founders, second, "compass");
        Kind(LM.Get("bodies_heirs"), heirs, third, "gentry");
        body.Rows.Add(new Row { Icon = ShellArt.Icon("minister"), Label = LM.Get("court_page_filled"), Value = $"{serving}/{seats.Count}", Share = serving / (float)Mathf.Max(1, seats.Count), Color = ShellColors.Neutral });

        // 主席的席位上是在位者本人；还没落成实体的照名册写名字
        PersonView ruler = _empire.EmperorPerson;
        foreach (SenatorSeat seat in committee)
        {
            bool chair = seat.seat == state.chairman_seat;
            PersonView sitting = TransmigrantSystem.PersonOfSeat(seat);
            if (chair && !sitting.Exists) sitting = ruler;
            string post = chair ? chairTitle : TransmigrantSystem.PostOf(state, seat);
            body.People.Add(new Figure
            {
                Who = sitting, Name = TransmigrantSystem.FullName(seat), Post = string.IsNullOrEmpty(post) ? LM.Get("transmigrant_senate_core_title") : post,
                Note = string.Format(LM.Get("transmigrant_senate_seat_no"), seat.seat), Realm = _core, Faction = FactionOf(sitting)
            });
        }
        // 主席不在核心元老里(继承席位的当选)也要排第一
        if (ruler.Exists && committee.All(seat => seat.seat != state.chairman_seat)) body.People.Insert(0, Of(ruler, chairTitle));

        if (state.chairman_elected_at >= 0d)
            body.Facts.Add(("calendar", chairTitle, string.Format(LM.Get("transmigrant_bureau_term"), Mathf.Max(1, state.chairman_terms),
                HistoryDateFormatter.GetYear(state.chairman_elected_at + TransmigrantSystem.TermYears * 60d)), ShellColors.Text, null));
        string next = TransmigrantSystem.NextStageNode(state.stage), stage = TransmigrantSystem.Say("institution_" + TransmigrantSystem.StageNode(state.stage));
        body.Facts.Add(("flag", LM.Get("bodies_stage"), stage, ShellColors.Gold, null));
        if (next != null) body.Facts.Add(("bulb", LM.Get("senate_stage_next"), TransmigrantSystem.Say("institution_" + next), ShellColors.Muted, null));
        body.Facts.Add(("book", LM.Get("bodies_process"), LM.Get("bodies_look"), ShellColors.Cyan, LM.Get("transmigrant_bureau_rule")));
        return body;
    }

    private List<(Color32, string)> Legend(IEnumerable<PersonView> people) => people.Where(person => person.Alive).GroupBy(FactionOf).OrderByDescending(group => group.Count())
        .Select(group => (ShellArt.ColorOf(group.Key), $"{NameOf(group.Key)} {group.Count()}")).ToList();
}
