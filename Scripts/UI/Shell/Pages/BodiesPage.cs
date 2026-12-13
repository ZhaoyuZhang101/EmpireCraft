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
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 官署的「会议」页：按政体各有一套机构——议会(见 BodiesPage.Parliament.cs)、内阁 / 三省六部 / 三公九卿 / 王室卿士、选帝侯、元老院、
// 诸部议事会、执委会(见 BodiesPage.Councils.cs)；八旗、族群等第、各省选举各成一小页。
// 有议席的机构一律「席位图 + 主事的人 + 次序 + 规矩」四块，没有议席的是「官员格 + 派系饼图 + 规矩」
public sealed partial class BodiesPage
{
    private const float Gap = 8f, Left = 600f, Upper = 312f;

    private const string Main = "main", Provinces = "provinces", Banner = "banner", Ethnic = "ethnic";

    private readonly Action _redraw;
    private string _tab = Main;
    private Empire _empire;
    private Kingdom _core;

    public BodiesPage(Action redraw) => _redraw = redraw;

    // ───────── 一座议会 ─────────
    private readonly struct Seat
    {
        public readonly Color32 Color;
        public readonly bool Marked;

        public Seat(Color32 color, bool marked = false)
        {
            Color = color;
            Marked = marked;
        }
    }

    private enum Shape { Arc, Benches, Hall }

    private struct Figure
    {
        public PersonView Who;
        public string Name, Post, Note;
        public Kingdom Realm;
        public FixedFaction Faction;
        public UnityAction Action;
    }

    private struct Row
    {
        public Sprite Icon;
        public string Label, Value, Tip;
        public float Share;
        public Color32 Color;
        public UnityAction Action;
    }

    private sealed class Body
    {
        public string Title = "", Header = "", Icon = "diet", Tip;
        public Shape Shape;
        // 弧形只用 Middle；对席用 Left / Right；会堂三块都用
        public List<Seat> LeftSeats = new(), Middle = new(), RightSeats = new();
        public string Caption;
        public List<(Color32 color, string text)> Legend = new();
        public List<Figure> People = new();
        // 没有议席的机构：一格一位官员
        public List<Figure> Officers;
        public string RowsTitle = "", RowsIcon = "list";
        public List<Row> Rows = new();
        public List<(string icon, string label, string value, Color32 color, string tip)> Facts = new();
        public (string text, UnityAction action)? Button;
    }

    // ───────── 总画 ─────────
    public void Draw(RealmShell shell, Empire empire, (string text, bool on, UnityAction action)[] chips)
    {
        _empire = empire;
        _core = empire?.CoreKingdom;
        Pane page = shell.OpenPage();
        if (_core?.data == null) return;
        Body body = BuildBody();
        var tabs = new List<(string id, string name)>();
        if (body != null) tabs.Add((Main, body.Title));
        List<Kingdom> provinces = ProvinceList();
        if (provinces.Count > 0) tabs.Add((Provinces, ProvinceTitle()));
        if (BannerSystem.Organized(_core)) tabs.Add((Banner, LM.Get("banner_section")));
        if (EthnicRankSystem.SchemeOf(empire) != EthnicRankRules.Scheme.None) tabs.Add((Ethnic, LM.Get("ethnic_rank_section")));
        float top = RealmShell.Head(page, chips ?? Array.Empty<(string, bool, UnityAction)>());
        if (tabs.Count == 0)
        {
            page.Sub(0f, top, page.W, page.H - top).Empty("diet", LM.Get("empire_bureau_no_cabinet"));
            return;
        }
        if (tabs.All(tab => tab.id != _tab)) _tab = tabs[0].id;
        if (tabs.Count > 1)
        {
            page.Chips(0f, top, tabs.Select(tab => (tab.name, tab.id == _tab, (UnityAction)(() =>
            {
                _tab = tab.id;
                _redraw();
            }))).ToArray());
            top += 38f;
        }
        switch (_tab)
        {
            case Provinces: DrawProvinces(page, top, provinces); break;
            case Banner: DrawBanner(page, top); break;
            case Ethnic: DrawEthnic(page, top); break;
            default:
                if (body.Officers != null) DrawOfficers(page, top, body);
                else DrawAssembly(page, top, body);
                break;
        }
    }

    private Body BuildBody()
    {
        if (ParliamentSystem.HasParliament(_empire)) return Parliament();
        return _core.GetRegime()?.type switch
        {
            RegimeType.Feudalism => Electors(),
            RegimeType.LvLing => CourtSystem.Stage(_empire) switch
            {
                HuaxiaCourtStage.Han => CentralCourt("han_court", "han_court_ministers", "han_duty_chancellor", "han_duty_commandant", "han_duty_censor"),
                HuaxiaCourtStage.Tang => CentralCourt("three_departments", "three_departments_ministries", "three_departments_duty_zhongshu",
                    "three_departments_duty_shangshu", "three_departments_duty_menxia"),
                _ => Cabinet()
            },
            RegimeType.ClassicalRepublic => Senate(),
            RegimeType.Transmigrant => Committee(),
            RegimeType.ZhouFeudalism => CentralCourt("zhou_court", "zhou_court_ministers", "zhou_duty_shi", "zhou_duty_fu", "zhou_duty_bao"),
            RegimeType.HuaxiaOrigin when TribalCouncilSystem.Active(_empire) => TribalCouncil(),
            _ => null
        };
    }

    // 有议席的：上排席位图与主事的人，下排次序与规矩
    private void DrawAssembly(Pane page, float top, Body body)
    {
        float side = page.W - Left - Gap, lower = page.H - top - Upper - Gap, below = top + Upper + Gap;
        Pane house = page.Card(0f, top, Left, Upper, body.Title, body.Icon, body.Header);
        DrawSeats(house, body);
        Pane people = page.Card(Left + Gap, top, side, Upper, LM.Get("bodies_people"), "crown", null);
        DrawFigures(people, body.People, 1, 78f, "bodies_people");
        Pane rows = page.Card(0f, below, Left, lower, body.RowsTitle, body.RowsIcon, null);
        DrawRows(rows, body.Rows);
        DrawFacts(page.Card(Left + Gap, below, side, lower, LM.Get("fief_rules"), "book", null), body);
    }

    // 没有议席的：左边一格一位官员，右边派系饼图与规矩
    private void DrawOfficers(Pane page, float top, Body body)
    {
        float side = page.W - Left - Gap, tall = page.H - top;
        Pane grid = page.Card(0f, top, Left, tall, body.Title, body.Icon, body.Header);
        // 三位核心长官(内阁是首辅一位)单独一排，框亮着
        int lead = body.People.Count;
        float at = 0f;
        if (lead > 0)
        {
            float wide = (grid.W - 6f * (lead - 1)) / lead;
            for (int i = 0; i < lead; i++) DrawFigure(grid, i * (wide + 6f), 0f, wide, 92f, body.People[i], true);
            at = 100f;
        }
        DrawFigures(grid.Sub(0f, at, grid.W, grid.H - at), body.Officers, 2, 78f, "bodies_officers");

        List<PersonView> seated = body.People.Concat(body.Officers).Select(figure => figure.Who).Where(person => person.Alive).ToList();
        DrawShares(page.Card(Left + Gap, top, side, Upper, body.RowsTitle, body.RowsIcon, null), seated.Select(FactionOf).ToList());
        DrawFacts(page.Card(Left + Gap, top + Upper + Gap, side, tall - Upper - Gap, LM.Get("fief_rules"), "book", null), body);
    }

    // ───────── 席位图 ─────────
    private static void DrawSeats(Pane card, Body body)
    {
        const float legend = 26f;
        float height = card.H - legend - 4f;
        switch (body.Shape)
        {
            case Shape.Benches:
            {
                // 左政府席、右在野席，中间议长
                float half = (card.W - 60f) / 2f;
                card.Text(LM.Get("legislature_government_benches"), 0f, 0f, half, 22f, ShellColors.Gold, 14f);
                card.Text(LM.Get("legislature_opposition_benches"), card.W - half, 0f, half, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
                Block(card, 0f, 26f, half, height - 26f, body.LeftSeats, 1f);
                Block(card, card.W - half, 26f, half, height - 26f, body.RightSeats, 0f);
                card.Icon("seal", card.W / 2f - 14f, 26f + (height - 26f) / 2f - 14f);
                break;
            }
            case Shape.Hall:
            {
                // 领导党居中，别的党派分坐两侧
                int all = Mathf.Max(1, body.LeftSeats.Count + body.Middle.Count + body.RightSeats.Count);
                float spare = card.W - 24f;
                float wing = Mathf.Clamp(Mathf.Max(body.LeftSeats.Count, body.RightSeats.Count) / (float)all * spare, 60f, spare * 0.3f);
                Block(card, 0f, 0f, wing, height, body.LeftSeats, 0.5f);
                Block(card, wing + 12f, 0f, spare - 2f * wing, height, body.Middle, 0.5f);
                Block(card, card.W - wing, 0f, wing, height, body.RightSeats, 0.5f);
                break;
            }
            default:
                Arc(card, 0f, 0f, card.W, height, body.Middle);
                if (!string.IsNullOrEmpty(body.Caption))
                    card.Text(body.Caption, card.W / 2f - 110f, height - 34f, 220f, 30f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter);
                break;
        }
        float x = 0f;
        foreach ((Color32 color, string text) in body.Legend)
        {
            float wide = Mathf.Min(170f, Pane.TextWidth(text, 14f) + 2f);
            if (x + 18f + wide > card.W) break;
            Spot(card, x, height + 10f, 12f, new Seat(color));
            card.Text(text, x + 18f, height + 3f, wide, 26f, ShellColors.Text, 14f);
            x += 18f + wide + 14f;
        }
        card.Hit(0f, 0f, card.W, card.H, null, body.Title, body.Tip);
    }

    // 一席：黑边色块，执政(本派、现任)的描金边
    private static void Spot(Pane pane, float x, float y, float size, Seat seat)
    {
        float edge = size >= 10f ? 2f : 1f;
        pane.Fill(x, y, size, size, seat.Marked ? ShellColors.Gold : ShellColors.Edge);
        pane.Fill(x + edge, y + edge, size - 2f * edge, size - 2f * edge, seat.Color);
    }

    // 方阵：挑放得下的最大格子；pull 是靠左(0)、居中(0.5)还是靠右(1)
    private static void Block(Pane pane, float x, float y, float width, float height, List<Seat> seats, float pull)
    {
        if (seats.Count == 0) return;
        int step = 30;
        while (step > 6 && Mathf.FloorToInt(width / step) * Mathf.FloorToInt(height / step) < seats.Count) step -= 2;
        int rows = Mathf.Max(1, Mathf.FloorToInt(height / step));
        int used = Mathf.Min(rows, Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(seats.Count * height / Mathf.Max(1f, width)))));
        while (used < rows && Mathf.CeilToInt(seats.Count / (float)used) * step > width) used++;
        int columns = Mathf.CeilToInt(seats.Count / (float)used);
        float left = x + Mathf.Round((width - columns * step) * pull), top = y + Mathf.Round((height - used * step) / 2f);
        for (int i = 0; i < seats.Count; i++)
        {
            // 靠右的(政府席)从过道那一头排起
            int column = pull >= 1f ? columns - 1 - i / used : i / used;
            Spot(pane, left + column * step, top + i % used * step, step - 4f, seats[i]);
        }
    }

    // 弧形席：按角度从左排到右，同派的坐在一起；席位太多按比例折
    private static void Arc(Pane pane, float x, float y, float width, float height, List<Seat> seats)
    {
        const int cap = 300;
        if (seats.Count == 0) return;
        int shown = Mathf.Min(cap, seats.Count);
        int rows = shown <= 9 ? 1 : shown <= 30 ? 2 : shown <= 60 ? 3 : shown <= 110 ? 5 : 8;
        float outer = Mathf.Min(width / 2f, height) - 14f, inner = rows == 1 ? outer * 0.85f : outer * 0.45f;
        float[] radii = Enumerable.Range(0, rows).Select(row => rows == 1 ? inner : Mathf.Lerp(inner, outer, row / (rows - 1f))).ToArray();
        float pitch = Mathf.Min(rows == 1 ? 40f : (outer - inner) / (rows - 1f), Mathf.PI * radii.Sum() / shown);
        float size = Mathf.Clamp(Mathf.Floor(pitch * 0.8f / 2f) * 2f, 6f, 26f);
        var spots = new List<(float angle, float radius)>();
        int placed = 0;
        for (int row = 0; row < rows; row++)
        {
            int count = row == rows - 1 ? shown - placed : Mathf.Min(shown - placed, Mathf.RoundToInt(shown * radii[row] / radii.Sum()));
            for (int i = 0; i < count; i++) spots.Add((count == 1 ? 0.5f : i / (count - 1f), radii[row]));
            placed += count;
        }
        spots = spots.OrderBy(spot => spot.angle).ToList();
        for (int i = 0; i < spots.Count; i++)
        {
            float angle = Mathf.PI * (1f - spots[i].angle);
            Spot(pane, Mathf.Round(x + width / 2f + Mathf.Cos(angle) * spots[i].radius - size / 2f),
                Mathf.Round(y + height - size / 2f - 4f - Mathf.Sin(angle) * spots[i].radius - size / 2f), size, seats[i * seats.Count / spots.Count]);
        }
    }

    // ───────── 人、次序、派系、规矩 ─────────
    private void DrawFigure(Pane pane, float x, float y, float width, float height, Figure figure, bool on = false)
    {
        bool seated = figure.Who.Exists;
        pane.Person(x, y, width, height, figure.Who, figure.Name ?? (seated ? figure.Who.Name : LM.Get("office_vacant")), figure.Post, figure.Note, on && seated, figure.Faction, figure.Realm, figure.Action);
    }

    private void DrawFigures(Pane pane, List<Figure> figures, int columns, float tall, string keep)
    {
        if (figures.Count == 0)
        {
            pane.Empty("people", LM.Get("label_none"));
            return;
        }
        int lines = Mathf.CeilToInt(figures.Count / (float)columns);
        Pane list = pane.Scroll(0f, 0f, pane.W, pane.H, lines * (tall + 6f) - 6f, keep);
        float wide = (list.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < figures.Count; i++) DrawFigure(list, i % columns * (wide + 6f), i / columns * (tall + 6f), wide, tall, figures[i]);
    }

    private static void DrawRows(Pane card, List<Row> rows)
    {
        if (rows.Count == 0)
        {
            card.Empty("list", LM.Get("label_none"));
            return;
        }
        const float line = 34f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows.Count * line, "bodies_rows");
        for (int i = 0; i < rows.Count; i++)
        {
            if (i % 2 == 1) list.Fill(0f, i * line, list.W, line, ShellColors.Alpha(ShellColors.Cell, 0.55f));
            list.Meter(4f, i * line + 3f, list.W - 8f, rows[i].Icon, rows[i].Label, Mathf.Clamp01(rows[i].Share), rows[i].Color, rows[i].Value, 230f, 124f, rows[i].Tip, rows[i].Action);
        }
    }

    private void DrawShares(Pane card, List<FixedFaction> factions)
    {
        if (factions.Count == 0)
        {
            card.Empty("people", LM.Get("label_none"));
            return;
        }
        var shares = ShellPeople.Shares(factions, _core);
        int none = factions.Count(faction => faction == null);
        var parts = shares.Select(share => (share.share, share.color, share.emblem)).ToList();
        if (none > 0) parts.Add((none, ShellColors.Blank, null));
        float side = card.Pie(parts, (card.W - 152f) / 2f, 0f, 35);
        Pane list = card.Scroll(0f, side + 6f, card.W, card.H - side - 6f, (shares.Count + (none > 0 ? 1 : 0)) * 30f, "bodies_shares");
        for (int i = 0; i < shares.Count; i++)
        {
            FixedFaction faction = shares[i].faction;
            list.Meter(0f, i * 30f, list.W, shares[i].emblem, faction.Name, shares[i].share / factions.Count, shares[i].color, shares[i].share.ToString("0"), 140f, 30f, null,
                () => UIHelper.OpenFactionDetail(faction, _core));
        }
        if (none > 0) list.Meter(0f, shares.Count * 30f, list.W, "people", LM.Get("senate_no_faction"), none / (float)factions.Count, ShellColors.Blank, none.ToString(), 140f, 30f);
    }

    private static void DrawFacts(Pane card, Body body)
    {
        float foot = body.Button.HasValue ? 40f : 0f;
        card.Sub(0f, 0f, card.W, card.H - foot).Facts(body.Facts, "bodies_facts");
        if (body.Button is { } button) card.Button(button.text, 0f, card.H - 34f, card.W, 34f, button.action);
    }

    // ───────── 共用的取数 ─────────
    private FixedFaction FactionOf(PersonView person) => person.Alive ? CourtSystem.FactionOf(_empire, person) : null;

    private static string NameOf(FixedFaction faction) => string.IsNullOrWhiteSpace(faction?.Name) ? LM.Get("senate_no_faction") : faction.Name;

    private static Kingdom HomeOf(PersonView person) => person.Body?.kingdom ?? HolyRomanSystem.RealmOfPrince(person);

    private static Color32 ColorOf(Kingdom kingdom)
    {
        Color color = kingdom?.getColor()?.getColorMain() ?? Color.gray;
        color.a = 1f;
        return color;
    }

    private static string Join(params string[] parts) => string.Join(" · ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));

    private Figure Of(PersonView person, string post, string note = null, Kingdom realm = null)
    {
        FixedFaction faction = FactionOf(person);
        return new Figure { Who = person, Post = post, Note = note ?? (person.Exists ? NameOf(faction) : null), Faction = faction, Realm = realm ?? _core };
    }

    // 候选人的次序：第几、国、名字，按票数(威望、兵力)占最多的几成
    private static List<Row> Ranking(IEnumerable<(PersonView who, Kingdom realm, long metric, string value)> list, PersonView incumbent)
    {
        var all = list.ToList();
        long most = all.Count == 0 ? 1L : global::System.Math.Max(1L, all.Max(item => item.metric));
        return all.Select((item, index) =>
        {
            bool now = incumbent.Exists && item.who.Id == incumbent.Id;
            PersonView who = item.who;
            return new Row
            {
                Icon = item.realm == null ? ShellArt.Icon("people") : KingdomFlagSystem.BadgePicture(item.realm) ?? KingdomFlagSystem.FlagPicture(item.realm),
                Label = $"{index + 1}. {who.Name}" + (now ? LM.Get("senate_incumbent") : ""), Value = item.value, Share = item.metric / (float)most,
                Color = now ? ShellColors.Gold : ShellColors.Neutral, Tip = item.realm?.GetKingdomName() ?? "", Action = () => ShellPeople.Open(who)
            };
        }).ToList();
    }

    // 皇帝方略(见 CourtSystem.State)
    private void AddStrategy(Body body)
    {
        var state = CourtSystem.State(_empire);
        if (!CourtSystem.Applies(_empire) || string.IsNullOrEmpty(state?.strategy)) return;
        string strategy = CourtCustoms.Text("court_strategy_" + state.strategy, _empire), target = CourtSystem.FindFaction(_empire, state.strategy_target)?.Name;
        body.Facts.Add(("crown", LM.Get("bodies_strategy"), strategy, ShellColors.Gold,
            (string.IsNullOrEmpty(target) ? "" : target + "\n") + CourtCustoms.Text("court_strategy_desc_" + state.strategy, _empire)));
    }

    // ───────── 八旗、族群等第 ─────────
    private void DrawBanner(Pane page, float top)
    {
        BannerSystem.Summary summary = BannerSystem.SummaryOf(_empire);
        float tall = page.H - top, side = page.W - Left - Gap;
        float share = summary.people > 0f ? summary.bannermen / summary.people : 0f;
        Pane card = page.Card(0f, top, Left, tall, LM.Get("banner_section"), "banners", LM.Get(summary.multi ? "regime_type_Banner" : "banner_section_khanate"));
        float half = (card.W - Gap) / 2f;
        Color32 vigor = summary.vigor >= 70f ? ShellColors.Green : summary.vigor >= 45f ? ShellColors.Orange : ShellColors.Red;
        card.Stat(0f, 0f, half, 54f, "people", LM.Get("banner_row_people"), $"{UIHelper.ShortCount(summary.bannermen)}  {share:P0}", ShellColors.Gold);
        card.Stat(half + Gap, 0f, half, 54f, "swords", LM.Get("banner_row_vigor"), $"{summary.vigor:0}", vigor);
        string none = LM.Get("label_none");
        var facts = new List<(string, string, string, Color32, string)>
        {
            ("envoy", LM.Get("banner_row_leagues"), summary.leagues == 0 ? none : string.Format(LM.Get("banner_leagues_value"), summary.leagues, summary.leaguesMarried),
                summary.leagues == 0 ? ShellColors.Muted : ShellColors.Text, null)
        };
        // 入关前只编旗：没有旗饷、圈地、逃人法、满城
        if (summary.multi)
        {
            facts.Add(("houses", LM.Get("banner_row_idle"), string.Format(LM.Get(summary.hanjunReleased ? "banner_idle_released" : "banner_idle_value"), summary.idle),
                summary.idle <= 0.2f ? ShellColors.Green : summary.idle <= 0.4f ? ShellColors.Orange : ShellColors.Red, null));
            facts.Add(("cash_coins", LM.Get("banner_row_stipend"), summary.unpaidYears > 0
                ? string.Format(LM.Get("banner_stipend_unpaid"), summary.stipend, summary.unpaidYears) : summary.stipend.ToString(), summary.unpaidYears > 0 ? ShellColors.Red : ShellColors.Text, null));
            facts.Add(("wall", LM.Get("banner_row_entry"), summary.enteredYears < 0f ? LM.Get("banner_entry_none") : string.Format(LM.Get("banner_entry_years"), (int)summary.enteredYears),
                summary.enteredYears < 0f ? ShellColors.Muted : ShellColors.Text, null));
            facts.Add(("lock", LM.Get("banner_row_seal"), LM.Get("banner_seal_" + summary.seal),
                summary.seal == 1 ? ShellColors.Cyan : summary.seal == 2 ? ShellColors.Orange : ShellColors.Muted, null));
            facts.Add(("edict", LM.Get("banner_row_queue"), LM.Get(summary.queued ? "banner_law_on" : "banner_law_off"), summary.queued ? ShellColors.Orange : ShellColors.Muted, null));
            facts.Add(("farmland", LM.Get("banner_row_enclosed"), summary.enclosureStopped ? string.Format(LM.Get("banner_enclosed_stopped"), summary.enclosed) : summary.enclosed.ToString(),
                !summary.enclosureStopped && summary.enclosed > 0 ? ShellColors.Orange : ShellColors.Muted, null));
            facts.Add(("sentencing", LM.Get("banner_row_law"), LM.Get(summary.fugitiveLaw ? "banner_law_on" : summary.lawRelaxed ? "banner_law_relaxed" : "banner_law_off"),
                summary.fugitiveLaw ? ShellColors.Red : ShellColors.Muted, null));
        }
        card.Sub(0f, 64f, card.W, card.H - 64f).Facts(facts, "bodies_banner");

        Stack(page, Left + Gap, top, side, tall, summary.multi
            ? new[] { ("city", LM.Get("banner_row_garrisons"), summary.garrisons), ("rifle_shells", LM.Get("banner_row_yongying"), summary.yongying) }
            : Array.Empty<(string, string, List<string>)>(), LM.Get(summary.multi ? "banner_section_desc" : "banner_section_desc_khanate"));
    }

    // 右栏：几张名单卡，最底下一段说明
    private static void Stack(Pane page, float x, float y, float width, float height, (string icon, string title, List<string> names)[] lists, string note)
    {
        float tall = (height - Gap * lists.Length) / (lists.Length + 1);
        for (int i = 0; i < lists.Length; i++)
        {
            (string icon, string title, List<string> names) = lists[i];
            Pane card = page.Card(x, y + i * (tall + Gap), width, tall, title, icon, names.Count.ToString());
            if (names.Count == 0) card.Empty(icon, LM.Get("label_none"));
            else card.Facts(names.Select(name => (icon, name, "", ShellColors.Text, (string)null)).ToList(), "bodies_names_" + i, 2);
        }
        Pane rules = page.Card(x, y + lists.Length * (tall + Gap), width, tall, LM.Get("fief_rules"), "book", null);
        Pane text = rules.Scroll(0f, 0f, rules.W, rules.H, ShellText.HeightOf(note, rules.W - 14f), "bodies_note");
        text.Paragraph(0f, 0f, rules.W - 14f, note, ShellColors.Text);
    }

    private void DrawEthnic(Pane page, float top)
    {
        EthnicRankSystem.Summary summary = EthnicRankSystem.SummaryOf(_empire);
        Color32[] colors = { ShellColors.Gold, ShellColors.Cyan, ShellColors.For, ShellColors.Against };
        int ranks = summary.scheme == EthnicRankRules.Scheme.FourClasses ? EthnicRankRules.Count : EthnicRankRules.Late;
        float tall = page.H - top;
        Pane card = page.Card(0f, top, Left, tall, LM.Get("ethnic_rank_section"), "people", EthnicRankSystem.SchemeName(summary.scheme));
        var parts = new List<(float, Color32, Sprite)>();
        for (int rank = 0; rank < ranks; rank++) parts.Add((summary.people[rank], colors[rank % colors.Length], null));
        float side = summary.total > 0f ? card.Pie(parts, (card.W - 252f) / 2f, 6f, 60) : 0f;
        for (int rank = 0; rank < ranks; rank++)
        {
            float share = summary.total > 0f ? summary.people[rank] / summary.total : 0f;
            card.Meter(0f, side + 26f + rank * 40f, card.W, rank == EthnicRankRules.Ruling ? "crown" : "people", EthnicRankSystem.RankName(summary.scheme, rank, _empire), share,
                colors[rank % colors.Length], $"{UIHelper.ShortCount(summary.people[rank])}  {share:P0}", 120f, 130f);
        }
        Stack(page, Left + Gap, top, page.W - Left - Gap, tall, Array.Empty<(string, string, List<string>)>(), LM.Get($"ethnic_rank_scheme_{summary.scheme}_desc"));
    }
}
