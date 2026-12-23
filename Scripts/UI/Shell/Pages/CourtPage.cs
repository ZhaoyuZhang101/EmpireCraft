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

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 官署(参考稿 Tasks/ui-mockups/shell-court-1.png)：一座朝堂，御座居中，三位首辅立在丹陛下，各部夹红毯列班；
// 每人一席——头像、官职、姓名、爵位、品级，底边是所属派系的颜色。右边是选中的人和各派占官。
// 帝国列中枢官职；没有中枢官职的王国列储君、统帅、派系首领与各城城主
public sealed class CourtPage
{
    // 一席。Office 为空的(城主、储君)不能在这里换人
    private sealed class Seat
    {
        public string Title;
        public PersonView Holder;
        public OfficeObject Office;
        public FixedFaction Faction;
        public string Key;
        // 只有空位才该显示"任命"；别的空位写空缺
        public bool Appointable;
        public UnityAction Enter;
        public Kingdom Realm;
    }

    private enum Tab { Hall, Local, Harem, Peerage, Bodies }

    private const float StageWidth = 740f, StageHeight = 682f;

    private readonly Action _redraw;
    private readonly Action _drawBodies;
    private readonly Func<bool> _hasBodies;
    private Tab _tab = Tab.Hall;
    private string _selected;
    private int _hallPage;

    private Kingdom _realm;
    private Empire _empire;

    // drawBodies：议会、诸侯会议、八旗这些专门机构单独一页(见 BodiesPage)
    public CourtPage(Action redraw, Func<bool> hasBodies = null, Action drawBodies = null)
    {
        _redraw = redraw;
        _hasBodies = hasBodies;
        _drawBodies = drawBodies;
    }

    public void Reset()
    {
        _tab = Tab.Hall;
        _selected = null;
        _hallPage = 0;
    }

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _realm = realm;
        Empire empire = realm.GetEmpire();
        _empire = empire != null && !empire.isRekt() && empire.CoreKingdom == realm ? empire : null;
        if (_tab == Tab.Bodies && _hasBodies?.Invoke() != true) _tab = Tab.Hall;
        if (_tab == Tab.Bodies)
        {
            _drawBodies();
            return;
        }
        Pane page = shell.OpenPage();
        List<Seat> central = Central(), harem = Harem(), local = Local();
        List<Seat> peers = _tab == Tab.Peerage ? Peers() : null;
        if (_tab == Tab.Harem && harem.Count == 0) _tab = Tab.Hall;
        List<Seat> all = _tab switch { Tab.Local => local, Tab.Harem => harem, Tab.Peerage => peers, _ => central };
        int vacant = all.Count(seat => !seat.Holder.Alive);
        float top = RealmShell.Head(page, Chips(harem.Count > 0),
            ("minister", (all.Count - vacant).ToString(), ShellColors.Text, LM.Get("court_page_filled")),
            ("lock", vacant.ToString(), vacant > 0 ? ShellColors.Orange : ShellColors.Muted, LM.Get("office_vacant")));
        if (_tab == Tab.Hall) DrawHall(page, top, central);
        else DrawGrid(page, top, all);
        DrawSide(page, top, all);
    }

    public (string text, bool on, UnityAction action)[] Chips(bool harem)
    {
        var chips = new List<(string, bool, UnityAction)>();
        void Add(Tab tab, string key) => chips.Add((LM.Get(key), _tab == tab, () =>
        {
            _tab = tab;
            _selected = null;
            _redraw();
        }));
        Add(Tab.Hall, "court_page_hall");
        Add(Tab.Local, _empire != null ? "court_page_local" : "court_page_cities");
        if (harem) Add(Tab.Harem, "Harems");
        Add(Tab.Peerage, "court_page_peerage");
        if (_hasBodies?.Invoke() == true) Add(Tab.Bodies, "court_page_bodies");
        return chips.ToArray();
    }

    // ───────── 谁在哪一席 ─────────
    private Seat OfOffice(long id, NanoObject owner = null)
    {
        if (!OfficeManager.Offices.TryGetValue(id, out OfficeObject office) || office == null) return null;
        PersonView holder = office.GetHolder();
        return new Seat
        {
            Title = office.GetOfficeName(owner), Holder = holder, Office = office, Faction = ShellPeople.Faction(holder, _empire),
            Key = "o" + id, Appointable = true
        };
    }

    private List<Seat> Offices(IEnumerable<long> ids) =>
        (ids ?? Enumerable.Empty<long>()).Select(id => OfOffice(id)).Where(seat => seat != null).ToList();

    private Seat OfPerson(string title, PersonView person, string key) => new()
    {
        Title = title, Holder = person, Faction = ShellPeople.Faction(person, _realm.GetEmpire()), Key = key
    };

    private List<Seat> Central()
    {
        if (_empire?.data.centerOffice is { } office)
        {
            List<Seat> seats = Offices((office.CoreOffices ?? new List<long>()).Concat(office.Divisions ?? new List<long>()));
            if (seats.Count > 0) return seats;
        }
        // 王国：储君、统帅、派系首领，再列各城城主
        var court = new List<Seat>();
        PersonView heir = _realm.GetHeirPerson();
        if (heir.Alive) court.Add(OfPerson(LM.Get("empire_heir"), heir, "heir"));
        foreach (CorpsData corps in CorpsSystem.Of(_realm))
        {
            PersonView general = CorpsSystem.GeneralView(corps);
            if (general.Alive) court.Add(OfPerson(CorpsSystem.Name(corps), general, "c" + corps.id));
        }
        foreach (FixedFaction faction in _realm.GetRegime()?.GetPlayerFactions() ?? new List<FixedFaction>())
        {
            PersonView leader = faction.GetLeaderPerson();
            if (leader.Alive) court.Add(OfPerson(faction.Name, leader, "f" + faction.GetID()));
        }
        court = court.GroupBy(seat => seat.Holder.Id).Select(group => group.First()).ToList();
        court.AddRange(Cities().Where(seat => court.All(other => other.Holder.Id != seat.Holder.Id || !seat.Holder.Alive)));
        return court;
    }

    private List<Seat> Cities() => _realm.cities.Where(city => city?.data != null && !city.isRekt())
        .OrderByDescending(city => city == _realm.capital).ThenByDescending(city => city.getPopulationPeople()).Select(city =>
        {
            Seat seat = OfPerson(city.GetCityName(), city.LeaderPerson(), "t" + city.data.id);
            return seat;
        }).ToList();

    private List<Seat> Local()
    {
        if (_empire == null) return Cities();
        return _empire.kingdoms_list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != _realm)
            .OrderByDescending(kingdom => kingdom.countCities()).Select(kingdom =>
            {
                Seat seat = OfOffice(kingdom.GetOfficeID(), kingdom) ?? OfPerson(kingdom.GetKingdomName(), default, "k" + kingdom.data.id);
                PersonView ruler = kingdom.RulerPerson();
                if (ruler.Alive)
                {
                    seat.Holder = ruler;
                    seat.Faction = ShellPeople.Faction(ruler, _empire);
                }
                seat.Realm = kingdom;
                seat.Enter = () =>
                {
                    if (!kingdom.isRekt()) KingdomOverviewWindow.Open(kingdom);
                };
                return seat;
            }).ToList();
    }

    private List<Seat> Harem() => _empire?.data.centerOffice is { } office ? Offices(office.Harems) : new List<Seat>();

    // 有爵的人：法理封地的王公、荣衔、以城为食邑的侯王
    private List<Seat> Peers()
    {
        var seats = new List<Seat>();
        if (_empire == null)
        {
            foreach (Seat seat in Central().Where(seat => ShellPeople.Peerage(seat.Holder).Length > 0))
                seats.Add(OfPerson(ShellPeople.Peerage(seat.Holder), seat.Holder, "p" + seat.Holder.Id));
            return seats;
        }
        foreach (EmpireBeaurauWindow.PeerageEntry peer in EmpireBeaurauWindow.PeeragesOf(_empire))
        {
            Seat seat = OfPerson(peer.Title, peer.Holder, "p" + peer.Key);
            seats.Add(seat);
        }
        return seats.OrderByDescending(seat => seat.Holder.Alive).ToList();
    }

    // ───────── 朝堂 ─────────
    private void DrawHall(Pane page, float top, List<Seat> seats)
    {
        Pane stage = page.Sub(0f, top, StageWidth, StageHeight, "Hall");
        bool huaxia = InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(_realm)) == "Huaxia";
        Color32 nation = ShellArt.Nation(_realm);
        stage.Picture(ShellArt.Icon(huaxia ? "hall_huaxia" : "hall_stone"), 0f, 0f, StageWidth, StageHeight, keepAspect: false);
        stage.Picture(ShellArt.Icon("hall_tint"), 0f, 0f, StageWidth, StageHeight, keepAspect: false).color = nation;
        stage.Picture(ShellArt.Icon("hall_seat"), 0f, 0f, StageWidth, StageHeight, keepAspect: false);

        // 殿上挂本国的旗，两侧再挂两面属国的
        stage.Flag(_realm, 112f, 18f, 56f);
        stage.Flag(_realm, StageWidth - 168f, 18f, 56f);
        if (_empire != null)
        {
            List<Kingdom> members = _empire.kingdoms_list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != _realm)
                .OrderByDescending(kingdom => kingdom.countCities()).Take(2).ToList();
            for (int i = 0; i < members.Count; i++)
            {
                Kingdom member = members[i];
                stage.Flag(member, i == 0 ? 212f : StageWidth - 258f, 22f, 46f, () => KingdomOverviewWindow.Open(member));
            }
        }
        PersonView ruler = _realm.RulerPerson();
        stage.Avatar(ruler, StageWidth / 2f - 36f, 28f, 72f);
        stage.Text(ruler.Alive ? ruler.Name : LM.Get("office_vacant"), StageWidth / 2f - 90f, 104f, 180f, 22f, ShellColors.Cream, 16f, TextAnchor.MiddleCenter);

        // 丹陛下三席：一人居中，两人分列，三人左中右
        int lead = Mathf.Min(3, _empire?.data.centerOffice?.CoreOffices?.Count ?? 3);
        lead = Mathf.Min(lead, seats.Count);
        float[] spots = lead == 1 ? new[] { StageWidth / 2f - 84f }
            : lead == 2 ? new[] { 58f, StageWidth - 226f } : new[] { 58f, StageWidth / 2f - 84f, StageWidth - 226f };
        for (int i = 0; i < lead; i++) DrawSeat(stage, spots[i], 212f, 168f, 64f, seats[i]);

        // 其余四人一排，夹着红毯；一屏三排，多了翻页
        const int perPage = 12;
        List<Seat> rest = seats.Skip(lead).ToList();
        int pages = Mathf.Max(1, Mathf.CeilToInt(rest.Count / (float)perPage));
        _hallPage = Mathf.Clamp(_hallPage, 0, pages - 1);
        float[] columns = { 6f, 164f, 424f, 582f };
        int[] order = { 1, 2, 0, 3 };
        List<Seat> shown = rest.Skip(_hallPage * perPage).Take(perPage).ToList();
        for (int i = 0; i < shown.Count; i++) DrawSeat(stage, columns[order[i % 4]], 338f + i / 4 * 114f, 152f, 52f, shown[i]);
        if (pages > 1)
            stage.Button($"{_hallPage + 1} / {pages} ›", StageWidth / 2f - 40f, StageHeight - 36f, 80f, 28f, () =>
            {
                _hallPage = (_hallPage + 1) % pages;
                _redraw();
            }, quiet: true);
        stage.Outline(0f, 0f, StageWidth, StageHeight, ShellColors.CardEdge);
    }

    private void DrawSeat(Pane parent, float x, float y, float width, float avatar, Seat seat)
    {
        const float height = 92f;
        bool vacant = !seat.Holder.Alive, on = seat.Key == _selected;
        Pane box = parent.Sub(x, y, width, height, "Seat");
        box.Fill(0f, 0f, width, height, ShellColors.Alpha(ShellColors.Hex(0x14130F), 0.92f));
        Color32 party = seat.Faction != null ? ShellArt.ColorOf(seat.Faction) : ShellColors.Hex(0x3A3A34);
        if (vacant)
            for (float at = 0f; at < width; at += 14f) box.Fill(at, height - 4f, Mathf.Min(9f, width - at), 4f, party);
        else box.Fill(0f, height - 4f, width, 4f, party);
        if (on) box.Outline(0f, 0f, width, height, ShellColors.Hex(0xE0B45A));

        void Select()
        {
            _selected = seat.Key;
            _redraw();
        }
        float left = 4f + avatar + 8f, room = width - left - 3f;
        box.Hit(0f, 0f, width, height, vacant && seat.Appointable ? () => Appoint(seat) : Select, seat.Title, Tip(seat));
        box.Avatar(seat.Holder, 4f, (height - 4f - avatar) / 2f, avatar, seat.Faction, vacant && seat.Appointable ? () => Appoint(seat) : Select, _realm);
        if (vacant)
        {
            box.Text(seat.Title, left, 24f, room, 20f, ShellColors.Gold, 14f);
            box.Text(LM.Get(seat.Appointable ? "court_page_appoint" : "office_vacant"), left, 44f, room, 20f, ShellColors.Orange, 14f);
            return;
        }
        string peerage = ShellPeople.PeerageBeside(seat.Title, seat.Holder), rank = ShellPeople.Rank(seat.Holder);
        int lines = 2 + (peerage.Length > 0 ? 1 : 0) + (rank.Length > 0 ? 1 : 0);
        float at0 = (height - 4f - lines * 19f) / 2f;
        void Line(string text, Color32 color, float size)
        {
            box.Text(text, left, at0, room, 19f, color, size);
            at0 += 19f;
        }
        Line(seat.Title, ShellColors.Gold, 14f);
        Line(seat.Holder.Name, ShellColors.Text, 15f);
        if (peerage.Length > 0) Line(peerage, ShellColors.Purple, 13f);
        if (rank.Length > 0) Line(rank, ShellColors.Muted, 13f);
    }

    private static string Tip(Seat seat)
    {
        var lines = new List<string>();
        if (seat.Holder.Alive)
        {
            lines.Add(seat.Holder.Name + " · " + seat.Holder.Age);
            string peerage = ShellPeople.PeerageBeside(seat.Title, seat.Holder), rank = ShellPeople.Rank(seat.Holder);
            if (peerage.Length > 0) lines.Add(peerage);
            if (rank.Length > 0) lines.Add(rank);
            if (seat.Faction != null) lines.Add(seat.Faction.Name);
        }
        else lines.Add(LM.Get("office_vacant"));
        if (seat.Office != null) lines.Add(string.Format(LM.Get("office_history_count"), seat.Office.history_officers.Count));
        return string.Join("\n", lines);
    }

    private static void Appoint(Seat seat)
    {
        ConfigData.CURRENT_SELECTED_OFFICE = seat.Office;
        SelectedMetas.selected_city = null;
        ScrollWindow.showWindow(nameof(ChangeUnitWindow));
    }

    // ───────── 地方、后宫、品爵：同样的席位，四列排开 ─────────
    private void DrawGrid(Pane page, float top, List<Seat> seats)
    {
        const int columns = 4;
        const float width = 176f, step = 100f;
        Pane card = page.Sub(0f, top, StageWidth, StageHeight, "Grid").Style(ShellStyle.Card);
        if (seats.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, StageWidth, StageHeight, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        Pane list = card.Scroll(10f, 10f, StageWidth - 18f, StageHeight - 20f, Mathf.Ceil(seats.Count / (float)columns) * step);
        for (int i = 0; i < seats.Count; i++)
        {
            float x = i % columns * (width + 2f), y = i / columns * step;
            DrawSeat(list, x, y, width, 60f, seats[i]);
            if (seats[i].Realm != null) list.Flag(seats[i].Realm, x + width - 40f, y + 4f, 36f, seats[i].Enter);
        }
    }

    // ───────── 右边：选中的人、各派占官 ─────────
    private void DrawSide(Pane page, float top, List<Seat> seats)
    {
        const float left = StageWidth + 10f;
        float width = page.W - left;
        Seat seat = seats.FirstOrDefault(item => item.Key == _selected) ?? seats.FirstOrDefault(item => item.Holder.Alive);
        const float heroHeight = 404f;
        Pane hero = page.Sub(left, top, width, heroHeight, "Hero").Style(ShellStyle.CardOn);
        if (seat == null) hero.Text(LM.Get("office_vacant"), 0f, 0f, width, heroHeight, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
        else DrawHero(hero, seat);

        Pane card = page.Card(left, top + heroHeight + 8f, width, StageHeight - heroHeight - 8f, null);
        var shares = ShellPeople.Shares(seats.Select(item => item.Faction), _realm);
        if (shares.Count == 0)
        {
            card.Text(LM.Get("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        const int radius = 40;
        float side = (2 * radius + 6) * 2f;
        card.Pie(shares.Select(part => (part.share, part.color, part.emblem)).ToList(), (card.W - side) / 2f, 0f, radius);
        for (int i = 0; i < Mathf.Min(6, shares.Count); i++)
        {
            float cell = card.W / 3f, x = i % 3 * cell, y = side + 4f + i / 3 * 30f;
            card.IconText(shares[i].emblem, shares[i].share.ToString("0"), x + (cell - 50f) / 2f, y);
            card.Hit(x, y, cell, 28f, null, shares[i].faction.Name, string.Format(LM.Get("court_page_share"), shares[i].share, seats.Count(item => item.Faction != null)));
        }
    }

    private void DrawHero(Pane hero, Seat seat)
    {
        PersonView person = seat.Holder;
        Kingdom flag = seat.Realm ?? _realm;
        const float banner = 150f;
        hero.Fill(4f, 4f, hero.W - 8f, banner, ShellColors.Shade(ShellArt.Nation(flag), 0.8f));
        Sprite picture = KingdomFlagSystem.FlagPicture(flag);
        if (picture != null) hero.Picture(picture, 4f, 4f, hero.W - 8f, banner, keepAspect: false).color = new Color(0.7f, 0.7f, 0.7f, 1f);
        hero.Avatar(person, hero.W / 2f - 58f, 4f + banner - 124f, 116f, null, person.Exists ? () => ShellPeople.Open(person) : null, _realm);

        float x = 13f, width = hero.W - 26f, y = banner + 12f;
        hero.Text(person.Alive ? person.Name : LM.Get("office_vacant"), x, y, width - 34f, 28f, ShellColors.Text, 21f);
        if (seat.Faction != null)
        {
            hero.Picture(ShellArt.Emblem(seat.Faction, _realm), x + width - 28f, y, 28f, 28f);
            FixedFaction faction = seat.Faction;
            hero.Hit(x + width - 30f, y, 30f, 28f, () => UIHelper.OpenFactionDetail(faction, _realm), faction.Name);
        }
        y += 30f;
        hero.Text(seat.Title, x, y, width, 22f, ShellColors.Gold);
        y += 23f;
        string peerage = ShellPeople.PeerageBeside(seat.Title, person), rank = ShellPeople.Rank(person);
        if (peerage.Length > 0)
        {
            hero.Text(peerage, x, y, width, 22f, ShellColors.Purple);
            y += 23f;
        }
        if (rank.Length > 0)
        {
            hero.Text(rank, x, y, width, 20f, ShellColors.Muted, 14f);
            y += 21f;
        }

        // 官职的几项权能；没有官职的列才干
        List<(string icon, string name, int value)> abilities = Abilities(seat);
        float cell = width / Mathf.Max(1, abilities.Count);
        for (int i = 0; i < abilities.Count; i++)
        {
            hero.Icon(abilities[i].icon, x + i * cell + cell / 2f - 14f, 276f);
            hero.Text(abilities[i].value.ToString(), x + i * cell, 304f, cell, 20f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
            hero.Hit(x + i * cell, 276f, cell, 48f, null, abilities[i].name);
        }
        if (seat.Office != null && person.Alive)
            hero.Hit(x, banner + 12f, width - 34f, 28f, null, person.Name, LM.Get("i_on_office_time") + " " + seat.Office.GetOnTime());

        float half = (width - 6f) / 2f, third = hero.H - 11f - 30f;
        hero.Button(LM.Get(seat.Enter != null ? "court_page_enter" : "court_page_view"), x, third, half, 30f,
            seat.Enter ?? (() => ShellPeople.Open(person)), quiet: true, enabled: seat.Enter != null || person.Exists);
        hero.Button(LM.Get("court_page_change"), x + half + 6f, third, half, 30f, () => Appoint(seat), enabled: seat.Office != null);
        // 纯净地图没有小人可点，谋划从人这里开
        hero.Button(LM.Get("scheme_page"), x, third - 36f, width, 30f, () => SchemeRequested?.Invoke(person), quiet: true,
            enabled: person.Alive && SchemeRequested != null);
    }

    // 点「谋划」：由窗口翻到谋划页并选中这个人
    public Action<PersonView> SchemeRequested;

    private List<(string icon, string name, int value)> Abilities(Seat seat)
    {
        var list = new List<(string, string, int)>();
        if (!seat.Holder.Alive) return list;
        if (seat.Office?.powers is { Count: > 0 } powers && _empire != null)
            foreach (OfficerPowerType power in powers.Take(4))
            {
                int value = OfficeManager.AllPower.Contains(power) ? OfficePeople.CalcPower(seat.Holder, power, _empire).addition[power] : 0;
                list.Add((PowerIcon(power), power.ToString(), value));
            }
        if (list.Count > 0) return list;
        foreach ((string stat, string icon) in new[] { ("stewardship", "cash_coins"), ("intelligence", "open_book"), ("diplomacy", "envoy"), ("warfare", "swords") })
            list.Add((icon, LM.Get(stat), seat.Holder.Stat(stat)));
        return list;
    }

    public static string PowerIcon(OfficerPowerType power) => power switch
    {
        OfficerPowerType.宗教 => "temple",
        OfficerPowerType.天子智教 or OfficerPowerType.教育 => "open_book",
        OfficerPowerType.天子政教 => "envoy",
        OfficerPowerType.天子护理 => "ding",
        OfficerPowerType.备选 => "crown",
        OfficerPowerType.拟定 => "brush",
        OfficerPowerType.审核 => "seal",
        OfficerPowerType.执行 => "token",
        OfficerPowerType.人事 => "hu",
        OfficerPowerType.财政 => "cash_coins",
        OfficerPowerType.礼仪 => "calligraphy",
        OfficerPowerType.军事 => "swords",
        OfficerPowerType.司法 => "sentencing",
        OfficerPowerType.建设 => "palace",
        OfficerPowerType.生育 => "phoenix",
        _ => "minister"
    };
}
