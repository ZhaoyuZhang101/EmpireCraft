using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 元老院(席位见 TransmigrantSystem)：元老(议事厅与名册，右边看一席、提请换任)、归化民(流程、岗位、各城、培养重点)、院务(见 SenateWindow.Affairs)、大事(原著节点事件)、席位(主席、阶段、按原著分组)
public partial class SenateWindow : ShellWindow<SenateWindow>, IShellRealm
{
    private const string Hall = "hall", Roster = "roster", People = "people", Affairs = "affairs", Events = "events", Seats = "seats";
    private const int Core = 0, Founders = 1, Heirs = 2, All = 3;
    private const int PerPage = 12, LastStage = 6;

    private string _page = Hall;
    private int _scope, _turn, _seat = -1;
    // 「换任」点过一下、等再点一次确认的那一席
    private int _recall = -1;
    // 议事厅底下长席翻到第几页；-1 = 跟着点着的人
    private int _bench = -1;
    // 空 = 全部分组
    private string _group = "", _search = "";
    private long _city = -1L;

    private static Kingdom Realm => TransmigrantSystem.Active();
    public Kingdom ShellRealm => Realm;

    protected override void OnOpen()
    {
        _page = Hall;
        _bench = -1;
        _scope = Core;
        _turn = 0;
        _seat = _recall = -1;
        _group = _search = "";
        _city = -1L;
    }

    private static IEnumerable<SenatorSeat> Scope(List<SenatorSeat> seats, int scope) => scope switch
    {
        Core => seats.Where(TransmigrantSystem.IsCore),
        Founders => seats.Where(seat => seat.generation <= 1),
        Heirs => seats.Where(seat => seat.generation > 1),
        _ => seats
    };

    private static string StageName(int stage) => TransmigrantSystem.Say("institution_" + TransmigrantSystem.StageNode(stage));
    private static string Short(float people) => CorpsSystem.ShortStrength(people);

    private static string Post(TransmigrantState state, SenatorSeat seat)
    {
        string post = TransmigrantSystem.PostOf(state, seat);
        return string.IsNullOrEmpty(post) ? LM.Get("transmigrant_senator") : post;
    }

    private static string Generation(SenatorSeat seat) => seat.generation <= 1 ? LM.Get("transmigrant_senate_generation_founder")
        : string.Format(LM.Get("transmigrant_senate_generation_n"), seat.generation);

    private void Go(string page)
    {
        _page = page;
        _turn = 0;
        Refresh();
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Kingdom realm = Realm;
        TransmigrantState state = TransmigrantSystem.Of(realm);
        if (state == null)
        {
            Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("diet"), Nation = ShellArt.DefaultNation, Name = LM.Get("transmigrant_senate_suffix") },
                "", Array.Empty<RailNavItem>());
            return;
        }
        RailNavItem Nav(string id, string key, string icon, string count) => new()
            { Id = id, Label = LM.Get(key), Icon = ShellArt.Icon(icon), Count = count, Open = () => Go(id) };
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("diet"), Nation = ShellArt.Nation(realm), Name = LM.Get("transmigrant_senate_suffix"), Line = StageName(state.stage),
            Title = realm.GetKingdomFullName(), Facts = string.Format(LM.Get("transmigrant_senate_rail_summary"), StageName(state.stage), HistoryDateFormatter.GetYear(state.landed_at)),
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (KingdomFlagSystem.FlagPicture(realm) ?? KingdomFlagSystem.BadgePicture(realm), realm.GetKingdomName(), () => KingdomOverviewWindow.Open(realm), null)
            }
        }, _page == Roster ? Hall : _page, new[]
        {
            Nav(Hall, "transmigrant_senator", "people", null), Nav(People, "naturalization_title", "houses", Short(TransmigrantSystem.NaturalizedPopulation(realm))),
            Nav(Affairs, "senate_nav_affairs", "two_bureaus", null),
            Nav(Events, "senate_nav_events", "tablet", TransmigrantSystem.EventOrder.Count(id => TransmigrantSystem.EventFired(state, id)).ToString()),
            Nav(Seats, "transmigrant_senate_list_title", "edict", state.seats.Count.ToString())
        });
    }

    protected override void DrawPage(Pane page)
    {
        Kingdom realm = Realm;
        TransmigrantState state = TransmigrantSystem.Of(realm);
        if (state == null)
        {
            page.Empty("diet", LM.Get("transmigrant_senate_none"));
            page.Text(LM.Get("transmigrant_senate_empty_hint"), 150f, page.H / 2f + 50f, page.W - 300f, 80f, ShellColors.Locked, 15f, TextAnchor.UpperCenter, true);
            return;
        }
        switch (_page)
        {
            case People: DrawPeople(page, realm, state); break;
            case Affairs: DrawAffairs(page, realm, state); break;
            case Events: DrawEvents(page, realm, state); break;
            case Seats: DrawSeats(page, realm, state); break;
            case Roster: DrawRoster(page, realm, state); break;
            default: DrawHall(page, realm, state); break;
        }
    }

    private static readonly (string, bool, UnityAction)[] NoChips = Array.Empty<(string, bool, UnityAction)>();

    private void Select(SenatorSeat seat)
    {
        _seat = seat?.seat ?? -1;
        _recall = _bench = -1;
    }

    private void Pick(SenatorSeat seat)
    {
        Select(seat);
        Refresh();
    }

    private static string GroupName(string group) => string.IsNullOrEmpty(group) ? LM.Get("senate_ungrouped") : group;

    // ───────── 元老：议事厅 ─────────
    private const float HallWidth = SenateChart.Width * 2f, HallHeight = SenateChart.Height * 2f;
    private static readonly Color32 Picked = ShellColors.Hex(0xF0C864);

    private void DrawHall(Pane page, Kingdom realm, TransmigrantState state)
    {
        int founders = state.seats.Count(seat => seat.generation <= 1);
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get("senate_hall"), true, null), (LM.Get("senate_roster"), false, () => Go(Roster)) },
            ("people", string.Format(LM.Get("transmigrant_senate_chip_seats"), state.seats.Count), ShellColors.Text, LM.Get("transmigrant_senate_kpi_seats")),
            ("crown", founders.ToString(), ShellColors.Gold, LM.Get("transmigrant_senate_kpi_founders")),
            ("phoenix", (state.seats.Count - founders).ToString(), ShellColors.Text, LM.Get("transmigrant_senate_kpi_heirs")));
        // 搜人转到名册
        page.Search(190f, 0f, 170f, "", LM.Get("faction_search_person"), value =>
        {
            _search = value ?? "";
            _scope = All;
            _group = "";
            Go(Roster);
        });
        SenatorSeat chair = state.seats.FirstOrDefault(seat => seat.seat == state.chairman_seat);
        SenatorSeat picked = state.seats.FirstOrDefault(seat => seat.seat == _seat) ?? chair ?? state.seats.FirstOrDefault();
        string group = TransmigrantSystem.GroupOf(picked);

        var chart = new SenateChart(state.seats);
        Pane hall = page.Sub(0f, top, HallWidth, HallHeight, "Hall");
        hall.Picture(ShellArt.Icon("hall_senate"), 0f, 0f, HallWidth, HallHeight, keepAspect: false);
        hall.Picture(chart.Draw(group, picked?.seat ?? -1, state.chairman_seat), 0f, 0f, HallWidth, HallHeight, keepAspect: false);
        PixelLabel pointed = hall.Text("", 10f, HallHeight - 30f, 230f, 24f, ShellColors.Cream, 15f);
        // 五百来席共用一块点击区
        PlotInput.Attach(hall.Sub(0f, 0f, HallWidth, HallHeight, "Seats"), (x, y) => chart.Nearest(x * SenateChart.Width, y * SenateChart.Height),
            spot => pointed.Text = spot is SenateChart.Spot { Seat: not null } over ? TransmigrantSystem.FullName(over.Seat) + " · " + GroupName(over.Group) : "", spot =>
            {
                if (spot is SenateChart.Spot { Seat: not null } chosen) Pick(chosen.Seat);
            });

        // 徽号压在自己那一片上，点了看这组
        foreach ((string name, int count, float x, float y) in chart.Emblems)
        {
            bool on = name == group;
            int radius = on ? 18 : 15;
            float side = radius + 3f, left = x * 2f - side, up = y * 2f - side;
            Color32 color = SenateChart.ColorOf(name);
            hall.Picture(Disc(on ? Picked : ShellColors.Shade(color, 1.35f), radius), left, up, 2f * side, 2f * side);
            hall.Picture(Disc(ShellColors.Shade(color, 0.55f), radius - 3), left + 3f, up + 3f, 2f * side - 6f, 2f * side - 6f);
            hall.Icon(SenateChart.IconOf(name), x * 2f - 14f, y * 2f - 14f);
            hall.Hit(left, up, 2f * side, 2f * side, () => Pick(state.seats.Where(seat => TransmigrantSystem.GroupOf(seat) == name).OrderBy(seat => seat.seat).FirstOrDefault()), name,
                string.Format(LM.Get("transmigrant_senate_chip_seats"), count));
        }

        // 主席台：主席居中，核心元老分坐两边
        List<SenatorSeat> lead = state.seats.Where(seat => TransmigrantSystem.IsCore(seat) && seat != chair).OrderBy(seat => seat.seat).Take(8).ToList();
        const float slot = 67f, face = 52f;
        for (int i = 0; i < lead.Count; i++)
        {
            SenatorSeat seat = lead[i];
            float x = i < 4 ? 6f + i * slot : HallWidth - 6f - (8 - i) * slot;
            hall.Avatar(TransmigrantSystem.PersonOfSeat(seat), x + (slot - face) / 2f, 22f, face, null, null, realm);
            Pane name = hall.Sub(x, 76f, slot - 2f, 22f, "Name");
            if (seat == picked) name.Fill(0f, 0f, slot - 2f, 22f, Picked);
            name.Fill(2f, 2f, slot - 6f, 18f, ShellColors.Trough);
            name.Text(TransmigrantSystem.FullName(seat), 0f, 0f, slot - 2f, 22f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
            hall.Hit(x, 20f, slot - 2f, 80f, () => Pick(seat), TransmigrantSystem.FullName(seat), Post(state, seat));
        }
        hall.Avatar(chair == null ? default : TransmigrantSystem.PersonOfSeat(chair), HallWidth / 2f - 42f, 4f, 84f, null, null, realm);
        Pane plate = hall.Sub(HallWidth / 2f - 72f, 92f, 144f, 30f, "Plate").Style(ShellStyle.ChipOn);
        plate.Text(chair == null ? LM.Get("transmigrant_senate_vacant") : TransmigrantSystem.FullName(chair), 4f, 0f, 136f, 30f, chair == null ? ShellColors.Orange : ShellColors.Cream, 17f,
            TextAnchor.MiddleCenter);
        if (chair != null) hall.Hit(HallWidth / 2f - 72f, 4f, 144f, 118f, () => Pick(chair), TransmigrantSystem.FullName(chair), Post(state, chair));
        hall.Sub(0f, 0f, HallWidth, HallHeight, "Edge").Outline(0f, 0f, HallWidth, HallHeight, ShellColors.CardEdge);

        DrawBench(page, realm, state, group, picked, top + HallHeight + 8f);
        DrawSide(page, realm, state, picked, HallWidth + 8f, top);
    }

    private static Sprite Disc(Color32 color, int radius) => ShellArt.Pie(new List<(float, Color32)> { (1f, color) }, radius);

    // 点着的那一组坐在长席上，一屏八位
    private void DrawBench(Pane page, Kingdom realm, TransmigrantState state, string group, SenatorSeat picked, float y)
    {
        const int perRow = 8;
        float height = page.H - y;
        List<SenatorSeat> members = state.seats.Where(seat => TransmigrantSystem.GroupOf(seat) == group).OrderBy(seat => seat.seat).ToList();
        int pages = Mathf.Max(1, (members.Count + perRow - 1) / perRow);
        int turn = Mathf.Clamp(_bench >= 0 ? _bench : members.IndexOf(picked) / perRow, 0, pages - 1);
        Pane bench = page.Sub(0f, y, HallWidth, height, "Bench").Style(ShellStyle.Card);
        bench.Fade(4f, 4f, HallWidth - 8f, height - 8f, ShellColors.Shade(SenateChart.ColorOf(group), 0.4f), ShellColors.Chip, false);
        bench.Icon(SenateChart.IconOf(group), 12f, 8f);
        string title = GroupName(group);
        float wide = Pane.TextWidth(title, 19f) + 8f;
        bench.Text(title, 46f, 8f, wide, 28f, ShellColors.Gold, 19f);
        bench.Text(string.Format(LM.Get("transmigrant_senate_chip_seats"), members.Count), 52f + wide, 8f, 80f, 28f);
        bench.Pager(HallWidth - 12f, 9f, turn, pages, next =>
        {
            _bench = next;
            Refresh();
        });
        const float top = 42f;
        float slot = (HallWidth - 16f) / perRow, face = Mathf.Min(78f, height - top - 62f);
        for (int i = 0; i < perRow && turn * perRow + i < members.Count; i++)
        {
            SenatorSeat seat = members[turn * perRow + i];
            float x = 8f + i * slot;
            bool on = seat == picked;
            bench.Avatar(TransmigrantSystem.PersonOfSeat(seat), x + (slot - face) / 2f, top, face, null, null, realm);
            // 坐席的横木，压在头像框下沿
            Pane rail = bench.Sub(x + 1f, top + face - 3f, slot - 2f, 12f, "Rail");
            rail.Fill(0f, 0f, slot - 2f, 12f, ShellColors.Hex(0x2C1D10));
            rail.Fill(0f, 0f, slot - 2f, 9f, on ? ShellColors.RingOn : ShellColors.Hex(0x6A4628));
            rail.Fill(0f, 0f, slot - 2f, 3f, on ? ShellColors.Cream : ShellColors.Hex(0xA8783F));
            bench.Text(TransmigrantSystem.FullName(seat), x, top + face + 11f, slot, 20f, on ? ShellColors.Gold : ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            bench.Text(Post(state, seat), x + 2f, top + face + 31f, slot - 4f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            bench.Hit(x, top, slot, face + 50f, () =>
            {
                Select(seat);
                _bench = turn;
                Refresh();
            }, TransmigrantSystem.FullName(seat), Post(state, seat));
        }
    }

    // ───────── 元老：名册 ─────────
    private void DrawRoster(Pane page, Kingdom realm, TransmigrantState state)
    {
        List<SenatorSeat> shown = Scope(state.seats, _scope).Where(seat => string.IsNullOrEmpty(_group) || TransmigrantSystem.GroupOf(seat) == _group)
            .Where(seat => string.IsNullOrWhiteSpace(_search) || TransmigrantSystem.FullName(seat).NameHas(_search.Trim()))
            .OrderByDescending(seat => seat.seat == state.chairman_seat).ThenBy(seat => seat.seat).ToList();
        int pages = Mathf.Max(1, (shown.Count + PerPage - 1) / PerPage);
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        (string, bool, UnityAction) Chip(int scope, string key) => (LM.Get(key), _scope == scope, () =>
        {
            _scope = scope;
            _group = "";
            _turn = 0;
            Refresh();
        });
        float top = RealmShell.Head(page, new[]
            {
                (LM.Get("senate_hall"), false, () => Go(Hall)), Chip(Core, "senate_scope_core"), Chip(Founders, "transmigrant_senate_kpi_founders"), Chip(Heirs, "transmigrant_senate_kpi_heirs"), Chip(All, "talent_all")
            }, ("people", string.Format(LM.Get("transmigrant_senate_chip_seats"), shown.Count), ShellColors.Text, LM.Get("transmigrant_senate_kpi_seats")),
            ("hu", state.seats.Count(seat => TransmigrantSystem.PersonOfSeat(seat).OnOffice).ToString(), ShellColors.Gold, LM.Get("transmigrant_senate_kpi_seated")));
        page.Search(390f, 0f, 150f, _search, LM.Get("faction_search_person"), value =>
        {
            _search = value ?? "";
            _turn = 0;
            Refresh();
        });
        const float left = 660f;
        Pane card = page.Card(0f, top, left, page.H - top, LM.Get("faction_roster") + (string.IsNullOrEmpty(_group) ? "" : " · " + _group), "people");
        card.Pager(card.W, -36f, _turn, pages, turn =>
        {
            _turn = turn;
            Refresh();
        });
        if (!string.IsNullOrEmpty(_group)) card.Choice(pages > 1 ? card.W - 110f : card.W, -40f, (LM.Get("senate_group_clear"), false, () =>
        {
            _group = "";
            _turn = 0;
            Refresh();
        }));
        if (shown.Count == 0) card.Empty("people", LM.Get("transmigrant_senate_empty_view"));
        SenatorSeat picked = shown.FirstOrDefault(seat => seat.seat == _seat) ?? shown.ElementAtOrDefault(_turn * PerPage);
        float wide = (card.W - 12f) / 3f, tall = (card.H - 18f) / 4f;
        for (int i = 0; i < PerPage && _turn * PerPage + i < shown.Count; i++)
        {
            SenatorSeat seat = shown[_turn * PerPage + i];
            int number = seat.seat;
            Pane cell = card.Person(i % 3 * (wide + 6f), i / 3 * (tall + 6f), wide, tall, TransmigrantSystem.PersonOfSeat(seat), TransmigrantSystem.FullName(seat), Post(state, seat),
                string.Format(LM.Get("faction_age"), TransmigrantSystem.AgeOf(seat)) + " · " + Generation(seat), seat == picked, null, realm, () =>
                {
                    Select(seat);
                    Refresh();
                });
            if (number == state.chairman_seat) cell.Icon("seal", wide - 32f, 4f, 24f);
        }

        DrawSide(page, realm, state, picked, left + 8f, top);
    }

    // 右边：点着的那一席(上)、换任主席(下)，议事厅与名册两页共用
    private void DrawSide(Pane page, Kingdom realm, TransmigrantState state, SenatorSeat seat, float x, float top)
    {
        const float upper = 350f;
        float width = page.W - x;
        Pane hero = page.Sub(x, top, width, upper, "Hero").Style(ShellStyle.CardOn);
        Pane duel = page.Card(x, top + upper + 8f, width, page.H - top - upper - 8f, LM.Get("senate_recall_title"), "seal", LM.Get("senate_recall_yearly"));
        if (seat == null)
        {
            hero.Empty("people", LM.Get("transmigrant_senate_empty_view"));
            duel.Empty("seal", LM.Get("label_none"));
            return;
        }
        DrawSeat(hero, realm, state, seat);
        DrawRecall(duel, realm, seat);
    }

    private static void DrawSeat(Pane hero, Kingdom realm, TransmigrantState state, SenatorSeat seat)
    {
        PersonView person = TransmigrantSystem.PersonOfSeat(seat);
        string group = TransmigrantSystem.GroupOf(seat);
        // 组色方格底上站着本人
        const float banner = 150f;
        Color32 ground = SenateChart.ColorOf(group), square = ShellColors.Shade(ground, 0.88f);
        float wide = hero.W - 8f;
        hero.Fill(4f, 4f, wide, banner, ground);
        for (int row = 0; row * 12f < banner; row++)
            for (float at = row % 2 * 12f; at < wide; at += 24f) hero.Fill(4f + at, 4f + row * 12f, Mathf.Min(12f, wide - at), Mathf.Min(12f, banner - row * 12f), square);
        hero.Fade(4f, 4f, wide, banner, new Color32(0, 0, 0, 0), new Color32(0, 0, 0, 150), false);
        hero.Icon(SenateChart.IconOf(group), 14f, 14f, 56f);
        hero.Hit(14f, 14f, 56f, 56f, null, GroupName(group));
        hero.Avatar(person, hero.W / 2f - 58f, 4f + banner - 124f, 116f, null, person.Exists ? () => ShellPeople.Open(person) : null, realm);

        const float x = 13f;
        float width = hero.W - 26f, text = banner + 12f;
        string note = string.Format(LM.Get("faction_age"), TransmigrantSystem.AgeOf(seat)) + " · " + Generation(seat);
        float noteWidth = Pane.TextWidth(note, 14f) + 4f;
        hero.Text(TransmigrantSystem.FullName(seat), x, text, width - noteWidth - 6f, 28f, ShellColors.Text, 21f);
        hero.Text(note, x + width - noteWidth, text, noteWidth, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        hero.Text(Post(state, seat), x, text + 30f, width, 22f, ShellColors.Gold);
        string number = string.Format(LM.Get("transmigrant_senate_seat_no"), seat.seat) + " · "
            + (seat.seat == state.chairman_seat ? string.Format(LM.Get("senate_terms"), Mathf.Max(1, state.chairman_terms)) : GroupName(group));
        hero.Text(number, x, text + 53f, width, 20f, ShellColors.Muted, 14f);
        // 只在名册上的元老没有才干数
        if (person.Exists)
        {
            (string stat, string icon)[] stats = { ("stewardship", "cash_coins"), ("intelligence", "open_book"), ("warfare", "swords") };
            float cell = width / stats.Length;
            for (int i = 0; i < stats.Length; i++)
            {
                hero.Icon(stats[i].icon, x + i * cell + cell / 2f - 14f, text + 78f);
                hero.Text(person.Stat(stats[i].stat).ToString(), x + i * cell, text + 106f, cell, 20f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
                hero.Hit(x + i * cell, text + 78f, cell, 48f, null, LM.Get(stats[i].stat));
            }
        }
        hero.Button(LM.Get("court_page_view"), x, hero.H - 43f, width, 32f, () => ShellPeople.Open(person), true, person.Exists);
    }

    // 换任：两人对坐，中间是预计票数与过半线；头一下变「再点一次」，再点才开票
    private void DrawRecall(Pane card, Kingdom realm, SenatorSeat seat)
    {
        TransmigrantSystem.RecallPoll poll = TransmigrantSystem.PollRecall(realm, seat);
        string reason = poll.Block == null ? null : LM.Get(poll.Block);
        const float face = 76f, bar = face + 54f;
        void Face(SenatorSeat who, bool right)
        {
            float x = right ? card.W - face : 0f;
            card.Avatar(who == null ? default : TransmigrantSystem.PersonOfSeat(who), x, 0f, face, null, null, realm);
            if (who == null) return;
            card.Text(TransmigrantSystem.FullName(who), right ? card.W - 130f : 0f, face + 2f, 130f, 20f, ShellColors.Text, 16f, right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
            card.Hit(x, 0f, face, face, () => Pick(who), TransmigrantSystem.FullName(who));
        }
        Face(poll.Nominee, false);
        Face(poll.Chair, true);
        card.Icon("diet", card.W / 2f - 28f, 10f, 56f);
        int total = poll.For + poll.Against;
        const float tall = 38f;
        float foot = card.H - tall;
        if (total > 0)
        {
            float yes = (card.W - 4f) * poll.For / total;
            card.Text(poll.For.ToString(), 0f, bar - 30f, 90f, 28f, ShellColors.Green, 21f);
            card.Text(LM.Get("senate_recall_expected"), 90f, bar - 30f, card.W - 180f, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            card.Text(poll.Against.ToString(), card.W - 90f, bar - 30f, 90f, 28f, ShellColors.Red, 21f, TextAnchor.MiddleRight);
            card.Fill(0f, bar, card.W, 18f, ShellColors.CardEdge);
            card.Fill(2f, bar + 2f, yes, 14f, ShellColors.For);
            card.Fill(2f + yes, bar + 2f, card.W - 4f - yes, 14f, ShellColors.Against);
            card.Fill(card.W / 2f - 1.5f, bar - 5f, 3f, 28f, ShellColors.Cream);
            card.Text(reason ?? string.Format(LM.Get("senate_recall_majority"), total / 2 + 1), 0f, bar + 25f, card.W, 22f, reason == null ? ShellColors.Muted : ShellColors.Orange, 14f,
                TextAnchor.MiddleCenter);
        }
        else card.Text(reason, 0f, face + 26f, card.W, foot - face - 30f, ShellColors.Orange, 14f, TextAnchor.MiddleCenter, true);
        bool asked = reason == null && _recall == seat.seat;
        string tip = reason ?? string.Format(LM.Get("senate_recall_tip"), TransmigrantSystem.FullName(poll.Nominee), TransmigrantSystem.FullName(poll.Chair), poll.For, poll.Against);
        card.Button(LM.Get(asked ? "senate_recall_again" : "senate_recall"), 0f, foot, card.W, tall, () =>
        {
            if (asked)
            {
                if (TransmigrantSystem.CallRecall(realm, seat)) Select(poll.Nominee);
                _recall = -1;
            }
            else _recall = seat.seat;
            Refresh();
        }, false, reason == null, LM.Get("senate_recall_title"), tip);
    }

    private static void DrawShares(Pane card, TransmigrantState state)
    {
        int founders = state.seats.Count(seat => seat.generation <= 1), heirs = state.seats.Count - founders;
        if (state.seats.Count == 0)
        {
            card.Empty("edict", LM.Get("transmigrant_senate_empty_view"));
            return;
        }
        Color32 first = ShellColors.Hex(0x3D5590), second = ShellColors.RingOn;
        float y = Mathf.Max(0f, (card.H - 172f) / 2f);
        card.Pie(new List<(float, Color32, Sprite)> { (Mathf.Max(0.01f, founders), first, null), (Mathf.Max(0.01f, heirs), second, null) }, 0f, y, 40, 20, ShellArt.Icon("edict"));
        void Legend(int row, Color32 color, string icon, string key, int count)
        {
            card.Fill(182f, y + 46f + row * 40f, 4f, 32f, color);
            card.Line(192f, y + 46f + row * 40f, card.W - 192f, icon, LM.Get(key), count.ToString());
        }
        Legend(0, first, "people", "transmigrant_senate_kpi_founders", founders);
        Legend(1, second, "gentry", "transmigrant_senate_kpi_heirs", heirs);
    }

    // ───────── 席位：主席、阶段、按原著分组 ─────────
    private void DrawSeats(Pane page, Kingdom realm, TransmigrantState state)
    {
        float top = RealmShell.Head(page, NoChips, ("people", string.Format(LM.Get("transmigrant_senate_chip_seats"), state.seats.Count), ShellColors.Text, LM.Get("transmigrant_senate_kpi_seats")));
        const float upper = 250f;
        float half = (page.W - 8f) / 2f, low = top + upper + 8f, rest = page.H - low;
        SenatorSeat chair = state.seats.FirstOrDefault(seat => seat.seat == state.chairman_seat);
        Pane lead = page.Card(0f, top, half, upper, LM.Get(state.stage >= 5 ? "Transmigrant_officiallevel_0_cabinet" : "Transmigrant_officiallevel_0"), "seal", null, true);
        PersonView person = chair == null ? default : TransmigrantSystem.PersonOfSeat(chair);
        lead.Avatar(person, 0f, 0f, 104f, null, person.Exists ? () => ShellPeople.Open(person) : null, realm);
        lead.Text(chair == null ? LM.Get("transmigrant_senate_vacant") : TransmigrantSystem.FullName(chair), 118f, 12f, lead.W - 118f, 30f, chair == null ? ShellColors.Orange : ShellColors.Text, 21f);
        if (chair != null)
        {
            lead.Text(Post(state, chair), 118f, 44f, lead.W - 118f, 22f, ShellColors.Gold);
            lead.Text(string.Format(LM.Get("transmigrant_senate_seat_no"), chair.seat) + " · " + Generation(chair), 118f, 68f, lead.W - 118f, 20f, ShellColors.Muted, 14f);
        }
        bool elected = chair != null && state.chairman_elected_at >= 0d;
        float third = (lead.W - 12f) / 3f, tall = lead.H - 114f;
        lead.Stat(0f, 114f, third, tall, "calendar", LM.Get("transmigrant_senate_metric_elected"), elected ? HistoryDateFormatter.GetYear(state.chairman_elected_at) : "—");
        lead.Stat(third + 6f, 114f, third, tall, "seal", LM.Get("transmigrant_senate_metric_terms"), elected ? Mathf.Max(1, state.chairman_terms).ToString() : "—", ShellColors.Cyan);
        lead.Stat(2f * (third + 6f), 114f, third, tall, "keys", LM.Get("transmigrant_senate_metric_term_end"),
            elected ? HistoryDateFormatter.GetYear(state.chairman_elected_at + TransmigrantSystem.TermYears * 60d) : "—");

        Pane stage = page.Card(half + 8f, top, half, upper, LM.Get("transmigrant_senate_stage_title"), "flag", $"{Mathf.Min(state.stage, LastStage)} / {LastStage}");
        float step = (stage.W - 5f * 6f) / LastStage;
        for (int i = 1; i <= LastStage; i++)
        {
            stage.Fill((i - 1) * (step + 6f), 4f, step, 12f, i <= state.stage ? ShellColors.RingOn : ShellColors.Trough);
            stage.Hit((i - 1) * (step + 6f), 0f, step, 22f, null, i + " · " + StageName(i), "");
        }
        stage.Text(StageName(state.stage), 0f, 26f, stage.W, 34f, ShellColors.Gold, 22f, TextAnchor.MiddleCenter);
        string next = TransmigrantSystem.NextStageNode(state.stage);
        if (next == null) stage.Text(LM.Get("transmigrant_senate_stage_final"), 0f, 80f, stage.W, 30f, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
        else
        {
            InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(next);
            int cities = realm.cities.Count, required = node?.requires_cities ?? 0;
            bool done = InstitutionSystem.IsEnacted(TransmigrantSystem.Culture, next);
            stage.Line(0f, 76f, stage.W, "bamboo", LM.Get("senate_stage_next"), TransmigrantSystem.Say("institution_" + next), ShellColors.Text, InstitutionSystem.GetNodeDescription(node, TransmigrantSystem.Culture));
            stage.Meter(0f, 114f, stage.W, "city", LM.Get("transmigrant_senate_metric_cities"), required > 0 ? cities / (float)required : 1f, required > 0 && cities < required ? ShellColors.Against : ShellColors.For,
                required > 0 ? $"{cities} / {required}" : cities.ToString(), valueWidth: 70f);
            stage.Line(0f, 152f, stage.W, "edict", LM.Get("transmigrant_senate_metric_stage"), LM.Get(done ? "transmigrant_senate_stage_done" : "transmigrant_senate_stage_pending"),
                done ? ShellColors.Green : ShellColors.Orange);
        }

        // 分组：点一组看这组的元老
        List<(string group, int count)> groups = state.seats.Select(TransmigrantSystem.GroupOf).Where(group => !string.IsNullOrEmpty(group)).GroupBy(group => group)
            .Select(group => (group.Key, group.Count())).OrderByDescending(group => group.Item2).ToList();
        Pane card = page.Card(0f, low, 620f, rest, LM.Get("transmigrant_senate_by_group"), "party_affairs", groups.Count.ToString());
        if (groups.Count == 0) card.Empty("party_affairs", LM.Get("label_none"));
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (groups.Count + 1) / 2 * 42f, "senate_groups");
        float column = (list.W - 6f) / 2f;
        for (int i = 0; i < groups.Count; i++)
        {
            (string group, int count) = groups[i];
            Pane cell = list.Cell(i % 2 * (column + 6f), i / 2 * 42f, column, 36f);
            cell.Text(group, 10f, 0f, 120f, 36f);
            cell.Bar(136f, 13f, column - 136f - 48f, 10f, (count / (float)groups[0].count, ShellColors.RingOn));
            cell.Text(count.ToString(), column - 44f, 0f, 36f, 36f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, column, 36f, () =>
            {
                _group = group;
                _scope = All;
                _search = "";
                Go(Roster);
            }, group, LM.Get("senate_group_tip"));
        }
        DrawShares(page.Card(628f, low, page.W - 628f, rest, LM.Get("transmigrant_senate_list_title"), "people", state.seats.Count.ToString()), state);
    }

    // ───────── 原著大事 ─────────
    private static void DrawEvents(Pane page, Kingdom realm, TransmigrantState state)
    {
        int done = TransmigrantSystem.EventOrder.Count(id => TransmigrantSystem.EventFired(state, id));
        float top = RealmShell.Head(page, NoChips, ("tablet", $"{done} / {TransmigrantSystem.EventOrder.Length}", ShellColors.Gold, LM.Get("transmigrant_events_title")));
        float foot = state.engine_until_year > 0 ? 70f : 0f;
        Pane card = page.Card(0f, top, page.W, page.H - top - foot, LM.Get("transmigrant_events_title"), "tablet");
        string place = realm.capital?.GetCityName() ?? "";
        string[] order = TransmigrantSystem.EventOrder;
        const float step = 62f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, order.Length * step, "senate_events");
        for (int i = 0; i < order.Length; i++)
        {
            string id = order[i], name = string.Format(TransmigrantSystem.Say("transmigrant_event_" + id), place);
            int year = TransmigrantSystem.EventYear(state, id);
            bool past = year > 0;
            string body = TransmigrantSystem.Say(past ? "transmigrant_event_" + id + "_desc" : year < 0 ? "transmigrant_event_passed" : "transmigrant_event_" + id + "_hint");
            float y = i * step;
            list.Fill(104f, y, 3f, step, past ? ShellColors.RingOn : ShellColors.Rule);
            list.Fill(98f, y + step / 2f - 9f, 15f, 15f, past ? ShellColors.RingOn : ShellColors.Trough);
            list.Text(past ? string.Format(LM.Get("transmigrant_event_year"), year) : year < 0 ? "—" : LM.Get("transmigrant_event_pending"), 0f, y, 88f, step - 6f,
                past ? ShellColors.Gold : ShellColors.Muted, 15f, TextAnchor.MiddleRight);
            Pane cell = list.Cell(126f, y, list.W - 126f, step - 6f);
            cell.Text(name, 12f, 0f, 170f, step - 6f, past ? ShellColors.Text : ShellColors.Locked, 17f);
            cell.Text(body, 190f, 4f, cell.W - 200f, step - 14f, ShellColors.Muted, 14f, TextAnchor.MiddleLeft, true);
            cell.Hit(0f, 0f, cell.W, step - 6f, null, name, body);
        }
        if (foot > 0f)
            page.Cell(0f, page.H - 62f, page.W, 62f, true).Text(string.Format(LM.Get("transmigrant_event_engine_running"), Mathf.RoundToInt(state.engine_moved), state.engine_until_year), 14f, 0f,
                page.W - 28f, 62f, ShellColors.Cyan);
    }

    // ───────── 归化民 ─────────
    private static readonly (NaturalizationState state, string key, string icon)[] Posts =
    {
        (NaturalizationState.Worker, "naturalization_post_worker", "factory"), (NaturalizationState.Soldier, "naturalization_post_soldier", "rifle_shells"),
        (NaturalizationState.Cadre, "naturalization_post_cadre", "staff"), (NaturalizationState.Teacher, "naturalization_post_teacher", "open_book"),
        (NaturalizationState.Nurse, "naturalization_post_nurse", "flask")
    };

    private void DrawPeople(Pane page, Kingdom realm, TransmigrantState state)
    {
        NaturalizationSnapshot data = NaturalizationSystem.Snapshot(realm);
        float top = RealmShell.Head(page, NoChips, ("houses", Short(data.Completed), ShellColors.Gold, LM.Get("naturalization_kpi_total") + "\n" + LM.Get("naturalization_note")),
            ("people", Short(data.untrained), ShellColors.Muted, LM.Get("naturalization_kpi_untrained")),
            ("open_book", Short(data.last?.graduates ?? 0f), ShellColors.Green, LM.Get("naturalization_kpi_graduates")));
        const float upper = 206f;
        float[] wants = { data.workerWant, data.soldierWant, data.cadreWant, data.teacherWant, data.nurseWant };

        // 流程四步：登记、检疫、教育、岗位
        Pane flow = page.Card(0f, top, page.W, upper, LM.Get("naturalization_flow_title"), "token", $"{LM.Get("naturalization_kpi_process")} {Short(data.InProcess)}");
        float box = (flow.W - 3f * 24f) / 4f;
        void Step(int index, string icon, string key, float people, float room, string time, NaturalizationFlow last)
        {
            float x = index * (box + 24f);
            string block = last != null && !string.IsNullOrEmpty(last.block) ? LM.Get(last.block) : null;
            Pane cell = flow.Cell(x, 0f, box, flow.H);
            cell.Icon(icon, box / 2f - 22f, 8f, 44f);
            cell.Text(LM.Get(key), 0f, 54f, box, 24f, ShellColors.Text, 17f, TextAnchor.MiddleCenter);
            cell.Text($"{Short(people)} / {Short(room)}", 0f, 78f, box, 22f, ShellColors.Gold, 15f, TextAnchor.MiddleCenter);
            cell.Text(block ?? (last == null ? "" : LM.Get(people > 0.5f ? "naturalization_state_ok" : "naturalization_state_idle")), 0f, 98f, box, 18f, block != null ? ShellColors.Orange : ShellColors.Muted, 13f,
                TextAnchor.MiddleCenter);
            float share = room <= 0f ? 0f : Mathf.Clamp01(people / room);
            cell.Bar(14f, flow.H - 22f, box - 28f, 10f, (share, block != null ? ShellColors.Against : ShellColors.RingOn));
            string tip = time == null ? "" : LM.Get("naturalization_col_time") + " " + time;
            if (last != null) tip += $"\n{LM.Get("naturalization_col_moved")} {Short(last.moved)}\n{LM.Get("naturalization_col_cost")} {MoneyDisplay.Format(last.cost)}";
            cell.Hit(0f, 0f, box, flow.H, null, LM.Get(key), tip);
            if (index < 3) flow.Text("›", x + box, 0f, 24f, flow.H, ShellColors.Gold, 22f, TextAnchor.MiddleCenter);
        }
        Step(0, "list", "naturalization_stage_registered", data.Count(NaturalizationState.Registered), data.registryCapacity, LM.Get("naturalization_time_instant"), data.last?.Intake);
        Step(1, "flask", "naturalization_stage_quarantine", data.Count(NaturalizationState.Quarantine), data.quarantineCapacity, string.Format(LM.Get("naturalization_time_years"), 1), data.last?.Quarantine);
        Step(2, "open_book", "naturalization_stage_schooling", data.Count(NaturalizationState.Schooling), data.schoolCapacity,
            string.Format(LM.Get("naturalization_time_years"), Mathf.RoundToInt(NaturalizationSystem.Config.school_years)), data.last?.School);
        Step(3, "factory", "naturalization_posts_title", Posts.Sum(post => data.Count(post.state)), wants.Sum(), null, null);

        float low = top + upper + 8f, rest = page.H - low;
        Pane posts = page.Card(0f, low, 385f, rest, LM.Get("naturalization_posts_title"), "factory");
        float row = posts.H / Posts.Length;
        for (int i = 0; i < Posts.Length; i++)
        {
            float have = data.Count(Posts[i].state), want = wants[i];
            bool enough = have + 0.5f >= want;
            posts.Meter(0f, i * row + (row - 30f) / 2f, posts.W, Posts[i].icon, LM.Get(Posts[i].key), want <= 0f ? 1f : have / want, enough ? ShellColors.For : ShellColors.Against,
                $"{Short(have)} / {Short(want)}", 56f, 110f);
        }

        // 各城归化了几成；缺干部的城插旗
        var gaps = new Dictionary<City, (float have, float need)>();
        foreach ((City city, float have, float need) in data.gaps)
            if (city != null) gaps[city] = (have, need);
        Pane map = page.Card(393f, low, 430f, rest, LM.Get("senate_cities"), "title", LM.Get("senate_share"));
        Color32 none = ShellColors.Hex(0x2C3A55), full = ShellColors.Hex(0x7BA0E0);
        bool Ours(City city) => NaturalizationSystem.HasLedger(city);
        City picked = World.world.cities.get(_city);
        if (picked == null || picked.isRekt() || !Ours(picked)) picked = data.gaps.Count > 0 ? data.gaps[0].city : realm.capital;
        string Share(City city) => $"{Mathf.RoundToInt(Mathf.Clamp01(NaturalizationSystem.Identity(city)) * 100f)}%";
        ShellMap.Cities(map, 0f, 0f, map.W, map.H - 34f, "senate", new[] { realm }, $"{LM.Get("naturalization_gaps_title")} {data.gaps.Count}",
            city => Ours(city) ? RealmMiniMap.Mix(none, full, Mathf.Clamp01(NaturalizationSystem.Identity(city))) : null, city => Ours(city) ? city : (object)city.kingdom, city => city == picked,
            city => gaps.ContainsKey(city) ? ShellArt.Icon("staff") : null, city => Ours(city) ? $"{city.GetCityName()} {Share(city)}" : city.GetCityName(), city =>
            {
                if (!Ours(city)) return;
                _city = city.id;
                Refresh();
            });
        if (picked != null)
        {
            float y = map.H - 30f;
            map.IconText("city", picked.GetCityName(), 0f, y, ShellColors.Gold, 15f, 110f);
            map.IconText("people", Short(NaturalizationSystem.Completed(picked)), 150f, y, ShellColors.Text, 15f);
            bool short_ = gaps.TryGetValue(picked, out (float have, float need) gap);
            map.IconText("staff", short_ ? $"{Short(gap.have)} / {Short(gap.need)}" : Short(NaturalizationSystem.Count(picked, NaturalizationState.Cadre)), 260f, y, short_ ? ShellColors.Orange : ShellColors.Green, 15f);
            map.Hit(0f, y, map.W, 30f, () => CityOverviewWindow.Open(picked), picked.GetCityName(), short_ ? LM.Get("naturalization_gaps_title") : LM.Get("naturalization_gaps_none"));
        }

        Pane focus = page.Card(831f, low, page.W - 831f, rest, LM.Get("naturalization_focus_title"), "brush", null, true);
        float button = (focus.H + 6f) / 6f;
        void Choice(int index, string icon, string key, NaturalizationState? target)
        {
            bool on = target == null ? state.naturalization_focus < 0 : state.naturalization_focus == (int)target.Value;
            Pane cell = focus.Cell(0f, index * button, focus.W, button - 6f, on);
            cell.Icon(icon, 10f, (button - 34f) / 2f);
            cell.Text(LM.Get(key), 46f, 0f, focus.W - 50f, button - 6f, on ? ShellColors.Gold : ShellColors.Text, 17f);
            cell.Hit(0f, 0f, focus.W, button - 6f, () =>
            {
                NaturalizationSystem.SetFocus(state, target);
                Refresh();
            });
        }
        Choice(0, "token", "naturalization_focus_auto", null);
        for (int i = 0; i < Posts.Length; i++) Choice(i + 1, Posts[i].icon, Posts[i].key, Posts[i].state);
    }
}
