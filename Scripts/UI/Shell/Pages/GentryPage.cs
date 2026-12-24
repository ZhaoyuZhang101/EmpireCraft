using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 世家(见 GentrySystem)：名录(占官的饼、按门第官田兵排的名单)、朝堂(把持度、在朝各家、各家与朝廷的恩怨)、
// 兴衰(官田商三足、世爵、近年兴衰)；右边一直是选中的一族：族长、家底、田产在哪、施加影响
public sealed class GentryPage
{
    private const int Roll = 0, Court = 1, Trend = 2;
    private const float Side = 338f;
    private static readonly int[] Tones = { 0x8A6238, 0x3D5590, 0x9C3328, 0xC07038, 0x626A74, 0x4C7A55, 0x6D4A7C, 0x3A3F3C };

    private readonly Action _redraw;
    private Empire _empire;
    private int _tab, _sort, _at;
    private long _picked = -1L;
    private string _word = "";

    // 一族画一遍只算一回的几个数
    private sealed class House
    {
        public SpecificClan Clan;
        public string Name;
        public int Office, Arms, Members, Grade;
        public float Land, Influence, Regard;
        public int Stance;
        public PersonView Head;
    }

    public GentryPage(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _tab = _sort = _at = 0;
        _picked = -1L;
        _word = "";
    }

    private string Term(string key) => GentrySystem.Term(key, _empire);

    private House Read(SpecificClan clan)
    {
        CompanyRealm realm = CompanyRealm.Of(_empire);
        HouseHead head = GentrySystem.HeadOf(clan);
        PersonalClanIdentity person = SpecificClanManager.getPerson(head?.identity ?? -1L);
        float regard = GentrySystem.Regard(clan, realm);
        return new House
        {
            Clan = clan, Name = GentrySystem.JunWang(clan), Office = GentrySystem.InOffice(clan), Arms = GentrySystem.Retainers(clan),
            Members = GentrySystem.Members(clan), Grade = GentrySystem.Grade(clan.gentry_pedigree), Land = GentrySystem.LandShare(clan),
            Influence = GentrySystem.Influence(clan), Regard = regard, Stance = GentrySystem.Stance(clan, realm),
            Head = person == null ? default : PersonView.Of(person)
        };
    }

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _empire = realm.GetEmpire();
        Pane page = shell.OpenPage();
        List<House> houses = GentrySystem.Of(_empire).Select(Read).ToList();
        void Turn(int tab)
        {
            _tab = tab;
            _redraw();
        }
        var tabs = new (string text, bool on, UnityAction action)[]
        {
            (LM.Get("gentry_tab_roll"), _tab == Roll, () => Turn(Roll)), (LM.Get("gentry_court_title"), _tab == Court, () => Turn(Court)),
            (LM.Get("gentry_tab_trend"), _tab == Trend, () => Turn(Trend))
        };
        float favor = GentrySystem.Favor(_empire), grip = GentrySystem.Grip(_empire);
        float top = RealmShell.Head(page, tabs,
            ("gentry", string.Format(Term("gentry_chip"), houses.Count), ShellColors.Text, string.Format(Term("gentry_chip_local"), houses.Count, GentrySystem.LocalCount(_empire)) + "\n\n" +
                Term("gentry_rules_hint") + "\n" + Term("gentry_rules_hint_more") + "\n" + LM.Get("gentry_rules_hint_trade")),
            ("envoy", FavorLabel(favor), favor >= GentrySystem.FavorHigh ? ShellColors.Green : favor <= GentrySystem.FavorLow ? ShellColors.Orange : ShellColors.Text, LM.Get("gentry_kpi_favor")),
            ("hu", $"{grip:P0}", GripColor(), LM.Get("gentry_court_grip") + "\n" + LM.Get("gentry_court_hint")));
        if (houses.Count == 0)
        {
            Pane none = page.Card(0f, top, page.W, page.H - top, Term("gentry_table_title"), "gentry");
            none.Empty("gentry", Term("gentry_page_none_title"));
            none.Paragraph((none.W - 600f) / 2f, none.H / 2f + 50f, 600f, Term("gentry_page_none_hint"), ShellColors.Muted, 14f);
            return;
        }
        page.Search(tabs.Sum(tab => Pane.TextWidth(tab.text, 16f) + 32f) + 6f, 0f, 150f, _word, LM.Get("gentry_search"), word =>
        {
            _word = word;
            _at = 0;
            _tab = Roll;
            _redraw();
        });
        House current = houses.FirstOrDefault(house => house.Clan.id == _picked) ?? houses[0];
        float left = page.W - Side - 8f, height = page.H - top;
        if (_tab == Court) DrawCourt(page, top, left, height, houses, current);
        else if (_tab == Trend) DrawTrend(page, top, left, height, houses, current);
        else DrawRoll(page, top, left, height, houses, current);
        DrawHouse(page, left + 8f, top, Side, height, current);
    }

    private Color32 GripColor() => GentrySystem.GripLevel(_empire) switch { 2 => ShellColors.Red, 1 => ShellColors.Orange, _ => ShellColors.Green };

    private static string FavorLabel(float favor) => string.Format(LM.Get(favor >= GentrySystem.FavorHigh ? "gentry_favor_close"
        : favor <= GentrySystem.FavorLow ? "gentry_favor_tense" : "gentry_favor_neutral"), Mathf.RoundToInt(favor));

    private void Choose(House house)
    {
        _picked = house.Clan.id;
        _redraw();
    }

    private static Color32 GradeColor(int grade) => grade == 1 ? ShellColors.Orange : grade == 2 ? ShellColors.Gold : grade == 3 ? ShellColors.Text : ShellColors.Muted;

    private static (string text, Color32 color) Stance(House house) => (LM.Get(house.Stance > 0 ? "gentry_stance_loyal" : house.Stance < 0 ? "gentry_stance_estranged" : "gentry_stance_neutral"),
        house.Stance > 0 ? ShellColors.Green : house.Stance < 0 ? ShellColors.Orange : ShellColors.Muted);

    // ───────── 名录 ─────────
    private void DrawRoll(Pane page, float top, float width, float height, List<House> houses, House current)
    {
        const float upper = 256f;
        // 占官：全国在任的官，出自哪几家
        List<Actor> officials = _empire.getUnits().Where(actor => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.IsOnOffice() && actor.id != _empire.EmperorPerson.Id).ToList();
        int held = houses.Sum(house => house.Office), all = Mathf.Max(held, officials.Count);
        Pane office = page.Card(0f, top, width, upper, Term("gentry_kpi_officials"), "hu", all == 0 ? null : $"{held} / {all}");
        List<House> serving = houses.Where(house => house.Office > 0).OrderByDescending(house => house.Office).Take(7).ToList();
        if (serving.Count == 0) office.Empty("hu", LM.Get("gentry_court_none"));
        else
        {
            var parts = serving.Select((house, i) => ((float)house.Office, ShellColors.Hex(Tones[i]), (Sprite)null)).ToList();
            int rest = all - serving.Sum(house => house.Office);
            if (rest > 0) parts.Add((rest, ShellColors.Hex(Tones[7]), null));
            float side = office.Pie(parts, 0f, (office.H - 196f) / 2f, 46, 22, ShellArt.Icon("hu")), x = side + 18f, row = office.H / 7f;
            for (int i = 0; i < serving.Count; i++)
            {
                House house = serving[i];
                float y = i * row;
                office.Fill(x, y, 3f, row, ShellColors.Hex(Tones[i]));
                office.Avatar(house.Head, x + 9f, y + 1f, row - 2f);
                office.Text(house.Name, x + 44f, y, 200f, row, house == current ? ShellColors.Gold : ShellColors.Text, 15f);
                office.Text(house.Office.ToString(), office.W - 60f, y, 56f, row, ShellColors.Text, 15f, TextAnchor.MiddleRight);
                office.Hit(x, y, office.W - x, row, () => Choose(house));
            }
        }

        float below = top + upper + 8f, lower = height - upper - 8f;
        Pane list = page.Card(0f, below, width, lower, Term("gentry_table_title"), "list");
        List<House> shown = houses.Where(house => _word.Length == 0 || house.Name.NameHas(_word)).ToList();
        shown = (_sort switch
        {
            1 => shown.OrderByDescending(house => house.Office),
            2 => shown.OrderByDescending(house => house.Land),
            3 => shown.OrderByDescending(house => house.Arms),
            4 => shown.OrderByDescending(house => house.Influence),
            _ => shown.OrderByDescending(house => house.Clan.gentry_pedigree)
        }).ToList();
        const float tall = 46f, gap = 5f;
        int size = Mathf.Max(1, Mathf.FloorToInt((list.H + gap) / (tall + gap))), pages = Mathf.Max(1, Mathf.CeilToInt(shown.Count / (float)size));
        _at = Mathf.Clamp(_at, 0, pages - 1);
        float used = page.Pager(width - 11f, below + 7f, _at, pages, turn =>
        {
            _at = turn;
            _redraw();
        });
        string[] sorts = { Term("gentry_col_grade"), LM.Get("gentry_col_office"), LM.Get("gentry_col_land"), LM.Get("kov_kpi_army"), LM.Get("gentry_col_influence") };
        page.Choice(width - 11f - (used > 0f ? used + 8f : 0f), below + 6f, sorts.Select((text, i) => (text, _sort == i, (UnityAction)(() =>
        {
            _sort = i;
            _at = 0;
            _redraw();
        }))).ToArray());
        for (int i = 0; i < size && _at * size + i < shown.Count; i++)
        {
            House house = shown[_at * size + i];
            Pane row = list.Cell(0f, i * (tall + gap), list.W, tall, house == current);
            (string stance, Color32 tone) = Stance(house);
            row.Fill(2f, 2f, 4f, tall - 4f, tone);
            row.Avatar(house.Head, 10f, 6f, 34f);
            row.Text(house.Name, 54f, 0f, 130f, tall);
            row.Text(GentrySystem.GradeName(house.Clan), 188f, 0f, 56f, tall, GradeColor(house.Grade), 14f);
            float bar = row.W - 250f - 210f;
            row.Bar(250f, 19f, bar, 9f, (Mathf.Clamp01(house.Clan.gentry_pedigree / 100f), ShellColors.Gold));
            row.IconText("hu", house.Office.ToString(), row.W - 200f, 9f, house.Office > 0 ? ShellColors.Text : ShellColors.Locked, 15f, 30f);
            row.IconText("farmland", $"{house.Land:0.#}", row.W - 136f, 9f, house.Land > 0f ? ShellColors.Text : ShellColors.Locked, 15f, 34f);
            row.IconText("helmet", UIHelper.ShortCount(house.Arms), row.W - 70f, 9f, house.Arms > 0 ? ShellColors.Text : ShellColors.Locked, 15f, 34f);
            row.Hit(0f, 0f, row.W, tall, () => Choose(house), house.Name, $"{Term("gentry_col_grade")} {house.Clan.gentry_pedigree:0} · {stance}\n" +
                $"{LM.Get("gentry_col_members")} {UIHelper.ShortCount(house.Members)} · {LM.Get("gentry_col_influence")} {house.Influence:0}");
        }
        if (shown.Count == 0) list.Text(LM.Get("label_none"), 0f, 0f, list.W, list.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
    }

    // ───────── 朝堂与恩怨 ─────────
    private void DrawCourt(Pane page, float top, float width, float height, List<House> houses, House current)
    {
        const float upper = 300f, gauge = 236f;
        GentrySystem.CourtPicture picture = GentrySystem.Picture(_empire);
        Pane card = page.Card(0f, top, width, upper, LM.Get("gentry_court_title"), "palace", LM.Get("gentry_grip_" + GentrySystem.GripLevel(_empire)));
        page.Hit(0f, top, width, 40f, null, LM.Get("gentry_court_title"), LM.Get("gentry_court_hint"));
        // 把持度的表盘，下面席位、议程官
        card.Picture(ShellArt.Gauge(GentrySystem.Grip(_empire)), 18f, 0f, 200f, 110f);
        card.Text($"{LM.Get("gentry_court_grip")} {GentrySystem.Grip(_empire):P0}", 0f, 108f, gauge, 24f, GripColor(), 16f, TextAnchor.MiddleCenter);
        card.Line(0f, 140f, gauge, "hu", LM.Get("gentry_court_seats"), $"{picture.gentrySeats}/{picture.seats}", GripColor());
        // 议程官按人认(纯净地图下多半没有实体，宗族看族谱)
        PersonView setter = CourtSystem.AgendaSetterPerson(_empire);
        bool ours = setter.Alive && (setter.Body != null ? GentrySystem.IsGentry(setter.Body) : GentrySystem.OfHouse(FactionPeople.ClanOf(setter)));
        card.Line(0f, 170f, gauge, "minister", LM.Get("gentry_court_setter"), setter.Alive ? setter.Name : "—", ours ? ShellColors.Orange : ShellColors.Text,
            ours ? LM.Get("gentry_setter_gentry") : null, setter.Alive ? () => ShellPeople.Open(setter) : null);
        // 正在议的奏议：大家族的利害
        CourtState state = CourtSystem.State(_empire);
        TemporaryFaction claim = state?.memorial == null ? null : CourtSystem.FindClaim(_empire, state.memorial);
        if (claim != null)
        {
            float lean = GentrySystem.CourtLean(_empire, claim.type, out _) + GentrySystem.GripPullOn(_empire, claim.type, out _);
            string issue = CourtSystem.IssueName(claim.type, _empire);
            card.Line(0f, 200f, gauge, "sentencing", issue, lean == 0f ? "—" : PageBits.Signed(Mathf.Round(lean * 100f)) + "%",
                lean > 0f ? ShellColors.Green : lean < 0f ? ShellColors.Red : ShellColors.Muted, lean == 0f ? string.Format(LM.Get("gentry_court_memorial_none"), issue)
                    : string.Format(LM.Get(lean > 0f ? "gentry_court_memorial_for" : "gentry_court_memorial_against"), issue, Mathf.RoundToInt(Mathf.Abs(lean) * 100f)));
        }
        // 在朝各家：官、依附哪一派、立场
        float x = gauge + 18f;
        card.Fill(x - 10f, 0f, 2f, card.H, ShellColors.Rule);
        List<SpecificClan> inCourt = GentrySystem.InCourt(_empire);
        if (inCourt.Count == 0) card.Text(LM.Get("gentry_court_none"), x, 0f, card.W - x, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        Pane list = card.Scroll(x, 0f, card.W - x, card.H, inCourt.Count * 45f, "gentry_court");
        for (int i = 0; i < inCourt.Count; i++)
        {
            House house = houses.FirstOrDefault(item => item.Clan == inCourt[i]) ?? Read(inCourt[i]);
            List<string> posts = picture.byClan.TryGetValue(house.Clan.id, out var seats) ? seats.Select(seat => seat.office).ToList() : new List<string>();
            FixedFaction faction = GentrySystem.Faction(house.Clan);
            (string stance, Color32 tone) = Stance(house);
            Pane row = list.Cell(0f, i * 45f, list.W, 40f, house == current);
            row.Avatar(house.Head, 6f, 4f, 32f);
            row.Text(house.Name, 46f, 0f, 112f, 40f, ShellColors.Text, 15f);
            row.Text(string.Join(" ", posts.Take(2)) + (posts.Count > 2 ? " …" : ""), 162f, 0f, row.W - 162f - 94f, 40f, ShellColors.Gold, 14f);
            if (faction != null)
            {
                row.Picture(ShellArt.Emblem(faction, _empire.CoreKingdom), row.W - 90f, 6f, 28f, 28f);
            }
            row.Text(stance, row.W - 56f, 0f, 50f, 40f, tone, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, row.W, 40f, () => Choose(house), house.Name, string.Join("\n", posts) + (faction == null ? "" : $"\n{LM.Get("gentry_court_col_faction")} {faction.Name}"));
        }

        // 恩怨：各家对朝廷的恩义(见 GentrySystem.Bonds)，条从正中往两边长；最要紧的两笔旧账写在后面
        float below = top + upper + 8f;
        Pane bonds = page.Card(0f, below, width, height - upper - 8f, LM.Get("gentry_tab_bonds"), "chain", LM.Get("gentry_kpi_favor"));
        CompanyRealm realm = CompanyRealm.Of(_empire);
        List<House> order = houses.OrderBy(house => house.Regard).ToList();
        Pane board = bonds.Scroll(0f, 0f, bonds.W, bonds.H, order.Count * 40f, "gentry_bonds");
        const float from = 170f, span = 190f;
        for (int i = 0; i < order.Count; i++)
        {
            House house = order[i];
            float y = i * 40f;
            List<(BondMark mark, float value)> marks = GentrySystem.LiveMarks(GentrySystem.BondWith(house.Clan, realm));
            (string stance, Color32 _) = Stance(house);
            if (house == current) board.Fill(0f, y, board.W, 38f, ShellColors.Alpha(ShellColors.CellOn, 0.8f));
            board.Avatar(house.Head, 2f, y + 3f, 32f);
            board.Text(house.Name, 42f, y, from - 46f, 38f, ShellColors.Text, 15f);
            float half = span / 2f, length = Mathf.Round(half * Mathf.Clamp01(Mathf.Abs(house.Regard) / 60f));
            board.Fill(from, y + 14f, span, 10f, ShellColors.Trough);
            board.Fill(house.Regard >= 0f ? from + half : from + half - length, y + 14f, length, 10f, house.Regard >= 0f ? ShellColors.For : ShellColors.Against);
            board.Fill(from + half - 1f, y + 10f, 2f, 18f, ShellColors.Cream);
            board.Text(PageBits.Signed(Mathf.Round(house.Regard)), from + span + 6f, y, 40f, 38f, house.Regard >= 0f ? ShellColors.Green : ShellColors.Red, 15f);
            board.Text(string.Join(" · ", marks.OrderByDescending(entry => Mathf.Abs(entry.value)).Take(2).Select(entry => LM.Get("gentry_bond_" + entry.mark.key))),
                from + span + 52f, y, board.W - from - span - 56f, 38f, ShellColors.Muted, 14f);
            board.Hit(0f, y, board.W, 38f, () => Choose(house), $"{house.Name} · {stance}", Marks(marks));
        }
    }

    private static string Marks(List<(BondMark mark, float value)> marks)
    {
        double now = World.world.getCurWorldTime();
        return string.Join("\n", marks.Select(entry => string.Format(LM.Get("clan_regard_mark"), LM.Get("gentry_bond_" + entry.mark.key), GentrySystem.MarkYears(entry.mark, now)) +
                                                       "  " + PageBits.Signed(Mathf.Round(entry.value))));
    }

    // ───────── 兴衰 ─────────
    private void DrawTrend(Pane page, float top, float width, float height, List<House> houses, House current)
    {
        float half = (width - 8f) / 2f, upper = Mathf.Round(height * 0.5f), below = top + upper + 8f;
        // 官·田·商三足：门第最高的几家各一条叠色条(官爵与先世 金、田产 绿、家资 青)，看哪一足撑着门第
        Pane legs = page.Card(0f, top, half, upper, LM.Get("gentry_legs_title"), "gentry", LM.Get("gentry_legs_hint"));
        page.Hit(0f, top, half, 40f, null, LM.Get("gentry_legs_title"), LM.Get("gentry_legs_legend"));
        List<House> graded = houses.Where(house => house.Clan.gentry_parts != null).OrderByDescending(house => house.Clan.gentry_pedigree).ToList();
        if (graded.Count == 0) legs.Empty("gentry", LM.Get("label_none"));
        Pane rows = legs.Scroll(0f, 0f, legs.W, legs.H, graded.Count * 36f, "gentry_legs");
        for (int i = 0; i < graded.Count; i++)
        {
            House house = graded[i];
            (float office, float land, float wealth) = GentrySystem.Legs(house.Clan);
            float total = Mathf.Max(1f, office + land + wealth), y = i * 36f;
            rows.Text(house.Name, 2f, y, 108f, 34f, house == current ? ShellColors.Gold : ShellColors.Text, 15f);
            rows.Bar(114f, y + 11f, rows.W - 114f - 38f, 12f, (office / total, ShellColors.Gold), (land / total, ShellColors.For), (wealth / total, ShellColors.Cyan));
            rows.Text($"{house.Clan.gentry_pedigree:0}", rows.W - 34f, y, 32f, 34f, GradeColor(house.Grade), 15f, TextAnchor.MiddleRight);
            rows.Hit(0f, y, rows.W, 34f, () => Choose(house), house.Name,
                string.Format(LM.Get("gentry_legs_tip"), office.ToString("0"), land.ToString("0"), wealth.ToString("0"), Mathf.RoundToInt(house.Clan.gentry_pedigree)));
        }

        // 世爵：爵名、持爵人、传了几代(见 GentrySystem.Peerage)；点一行看那一家的世系表
        List<House> peers = houses.Where(house => GentrySystem.HoldsPeerage(house.Clan)).OrderBy(house => house.Clan.house.peerage.step).ThenByDescending(house => house.Clan.gentry_pedigree).ToList();
        Pane peerage = page.Card(half + 8f, top, half, upper, LM.Get("gentry_peerage_card"), "imperial_seal", peers.Count.ToString());
        page.Hit(half + 8f, top, half, 40f, null, LM.Get("gentry_peerage_card"), LM.Get("gentry_peerage_hint"));
        if (peers.Count == 0) peerage.Empty("imperial_seal", LM.Get("label_none"));
        Pane nobles = peerage.Scroll(0f, 0f, peerage.W, peerage.H, peers.Count * 49f, "gentry_peers");
        for (int i = 0; i < peers.Count; i++)
        {
            House house = peers[i];
            var held = house.Clan.house.peerage;
            Pane row = nobles.Cell(0f, i * 49f, nobles.W, 44f, house == current);
            row.Avatar(house.Head, 6f, 5f, 34f);
            row.Text(GentrySystem.StandingPeerage(house.Clan), 48f, 2f, row.W - 130f, 22f, held.step <= 4 ? ShellColors.Orange : ShellColors.Gold, 15f);
            row.Text($"{house.Name} · {GentrySystem.HeadOf(house.Clan)?.name}", 48f, 22f, row.W - 130f, 20f, ShellColors.Muted, 13f);
            row.Text(string.Format(LM.Get("gentry_generation"), held.generation), row.W - 80f, 0f, 44f, 44f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            if (held.perpetual) row.Icon("seal", row.W - 32f, 9f, 26f);
            row.Hit(0f, 0f, row.W, 44f, () => GentryLineageWindow.Open(house.Clan), house.Name,
                GentrySystem.PeerageBelow(house.Clan) ?? string.Format(LM.Get(held.perpetual ? "gentry_peerage_row_perpetual" : "gentry_peerage_row"), GentrySystem.PeerageName(house.Clan), GentrySystem.HeadOf(house.Clan)?.name, held.generation));
        }

        // 近年兴衰：各家大事记里的缘由(门第分项涨落、分家、抄没、中第、南渡、从龙……)按时间排
        page.Card(0f, below, width, height - upper - 8f, LM.Get("gentry_causes_title"), "tablet", LM.Get("gentry_causes_hint"))
            .Log(houses.SelectMany(house => (house.Clan.clan_history ?? new List<PersonalHistoryRecord>()).Where(GentrySystem.IsCause))
                .OrderByDescending(record => record.timestamp).Take(24).Select(record => (record.date ?? "", record.content)), LM.Get("label_none"), "gentry_causes", 110f);
    }

    // ───────── 选中的一族 ─────────
    private void DrawHouse(Pane page, float x, float y, float width, float height, House house)
    {
        SpecificClan clan = house.Clan;
        Pane card = page.Card(x, y, width, height, house.Name, "gentry", GentrySystem.GradeName(clan), true);
        (string stance, Color32 tone) = Stance(house);
        bool known = house.Head.Exists;
        card.Avatar(house.Head, 0f, 0f, 84f, null, known ? () => ShellPeople.Open(house.Head) : () => SpecificClanWindow.ShowClan(clan));
        card.Text(GentrySystem.HeadOf(clan)?.name ?? "—", 96f, 6f, card.W - 96f, 24f, ShellColors.Gold, 17f);
        card.Text(GentrySystem.HoldsPeerage(clan) ? GentrySystem.StandingPeerage(clan) : GentrySystem.Standing(clan), 96f, 32f, card.W - 96f, 22f, ShellColors.Muted, 14f);
        card.Text($"{stance} {PageBits.Signed(Mathf.Round(house.Regard))}", 96f, 54f, card.W - 96f, 22f, tone, 15f);
        card.Hit(92f, 50f, card.W - 92f, 28f, null, stance, Marks(GentrySystem.LiveMarks(GentrySystem.BondWith(clan, CompanyRealm.Of(_empire)))));
        float half = (card.W - 6f) / 2f;
        City seat = GentrySystem.Seat(clan);
        bool fortress = seat != null && GentrySystem.FortressOf(seat) == clan;
        float worth = GentrySystem.Wealth(clan);
        const float at = 94f;
        card.Stat(0f, at, half, 54f, "people", LM.Get("gentry_col_members"), UIHelper.ShortCount(house.Members));
        card.Stat(half + 6f, at, half, 54f, "farmland", LM.Get("gentry_col_land"), $"{house.Land:0.#}");
        card.Stat(0f, at + 60f, half, 54f, "helmet", LM.Get("gentry_retainers"), UIHelper.ShortCount(house.Arms), null, fortress ? LM.Get("gentry_fortress_mark") + " · " + seat.GetCityName() : null);
        card.Stat(half + 6f, at + 60f, half, 54f, fortress ? "wall" : "money_bag", LM.Get("gentry_col_wealth"), worth <= 0f ? "—" : UIHelper.ShortCount((long)worth));

        // 田产在哪些城：越亮占得越多，郡望描金边
        Dictionary<City, float> land = LandEconomySystem.GetSpecificClanHoldings(clan).Where(holding => holding.City != null).GroupBy(holding => holding.City)
            .ToDictionary(group => group.Key, group => group.Sum(holding => (float)holding.Share));
        float most = Mathf.Max(0.01f, land.Values.DefaultIfEmpty(0f).Max());
        const float tiles = 158f;
        float mapTop = at + 124f;
        ShellMap.Cities(card, 0f, mapTop, card.W, card.H - mapTop - tiles - 46f, "gentry:" + clan.id, new[] { seat?.kingdom ?? _empire.CoreKingdom }, seat?.GetCityName() ?? "",
            city => land.TryGetValue(city, out float share) ? RealmMiniMap.Mix(RealmMiniMap.QuietColor, ShellColors.Gold, 0.35f + 0.65f * share / most) : null,
            ringed: city => city == seat, tell: city => land.TryGetValue(city, out float share) ? $"{city.GetCityName()}  {LM.Get("gentry_col_land")} {share:0.#}" : city.GetCityName());

        // 施加影响(见 GentrySystem.Acts)：办不了的灰着，缘由在悬停里
        string[] marks = { "hu", "wine", "imperial_seal", "calligraphy", "ingots", "axe", "flag" };
        const int across = 4;
        float wide = (card.W - 6f * (across - 1)) / across, tall = (tiles - 6f) / 2f, below = card.H - tiles - 40f;
        for (int i = 0; i < GentrySystem.Acts.Count && i < marks.Length; i++)
        {
            GentryAct act = GentrySystem.Acts[i];
            string blocked = act.Blocked(clan);
            Pane tile = card.Cell(i % across * (wide + 6f), below + i / across * (tall + 6f), wide, tall);
            tile.Icon(marks[i], (wide - 28f) / 2f, tall / 2f - 27f, 28f, blocked != null);
            tile.Text(act.Label, 2f, tall / 2f + 5f, wide - 4f, 22f, blocked != null ? ShellColors.Locked : act.Harsh ? ShellColors.Red : ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            tile.Hit(0f, 0f, wide, tall, blocked != null ? null : () =>
            {
                string failed = act.Act(clan);
                WorldTip.showNow(failed != null ? LM.Get(failed) : string.Format(LM.Get("gentry_act_done"), house.Name, act.Title), false, "top", 2.5f);
                _redraw();
            }, act.Title, act.Hint + (blocked == null ? "" : "\n" + LM.Get(blocked).ColorString(ShellColors.Tag(ShellColors.Orange))));
        }
        float door = (card.W - 6f) / 2f;
        card.Button(LM.Get("gentry_open_clan"), 0f, card.H - 32f, door, 32f, () => SpecificClanWindow.ShowClan(clan));
        card.Button(LM.Get("gentry_open_lineage"), door + 6f, card.H - 32f, door, 32f, () => GentryLineageWindow.Open(clan), true);
    }
}
