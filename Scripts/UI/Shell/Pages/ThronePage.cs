using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 王位(别处叫宗室)：次序见 ThronePage.Order，联姻、王朝见 ThronePage.Ties；下面三页只有西方王国有(见 ThroneWarSystem)：
//   争位：世系、筹码、争位的几家；站边：城主跟谁、开什么价、可能的结局；旧案：了结过的
public sealed partial class ThronePage
{
    public const string Id = "throne_page";

    private const int Order = 0, Ties = 1, Claims = 2, Sides = 3, Past = 4, Princes = 5;
    private const float Gap = 8f;

    // 三家的颜色：线与条、地图底色、字
    private static readonly Color32[] Tones = { ShellColors.Hex(0xC0563A), ShellColors.Hex(0x4F86C9), ShellColors.Hex(0xC9A040) };
    private static readonly Color32[] Lands = { ShellColors.Hex(0x8D3F2C), ShellColors.Hex(0x3A608F), ShellColors.Hex(0x96772F) };
    private static readonly Color32[] Words = { ShellColors.Hex(0xFF8A73), ShellColors.Hex(0x8FB8EA), ShellColors.Hex(0xF0CC70) };
    private static readonly Color32 OpenLand = ShellColors.Hex(0x62665A);

    private static readonly (string icon, string key)[] Merits =
    {
        ("tablet", "blood"), ("edict", "will"), ("west_crown", "grown"), ("latin_cross", "church"), ("great_helm", "might"), ("kite_shield", "lords")
    };

    private readonly Action _redraw;
    // -1：正闹王位之争的先看争位，平时先看次序
    private int _tab = -1;
    private Kingdom _realm;
    private ThroneWarState _state;
    private List<ThroneClaimant> _left;

    public ThronePage(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _tab = -1;
        _stair = 0;
    }

    private bool West => WesternRealm.Applies(_realm);

    // 左栏上的名字、图标：西方叫王位，别处叫宗室
    public static (string label, string icon) Label(Kingdom kingdom) => WesternRealm.Applies(kingdom) ? (Id, "west_crown") : ("house_page", "tablet");

    // 目录里摆不摆：君位世袭的国，或争过王位的
    public static bool Shown(Kingdom kingdom) => HeirLine.Applies(kingdom) || Contested(kingdom);

    private static bool Contested(Kingdom kingdom) => ThroneWarSystem.Of(kingdom) != null || ThroneWarSystem.Records(kingdom)?.Count > 0 || ThroneWarSystem.Applies(kingdom);

    private static string L(string key) => LM.Get("throne_" + key);
    private static string F(string key, params object[] args) => string.Format(LM.Get("throne_" + key), args);
    private static string Percent(float share) => Mathf.RoundToInt(share * 100f) + "%";

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _realm = realm;
        _state = ThroneWarSystem.Of(realm);
        _left = _state == null ? new List<ThroneClaimant>() : ThroneWarSystem.Standing(_state).Take(Tones.Length).ToList();
        Pane page = shell.OpenPage();
        void Turn(int tab)
        {
            _tab = tab;
            _redraw();
        }
        bool contested = Contested(realm), hereditary = HeirLine.Applies(realm), west = West;
        var tabs = new List<int>();
        if (hereditary) tabs.AddRange(west ? new[] { Order, Ties } : new[] { Order, Princes, Ties });
        if (contested) tabs.AddRange(_state != null ? new[] { Claims, Sides, Past } : new[] { Claims, Past });
        if (!tabs.Contains(_tab)) _tab = _state != null || !hereditary ? Claims : Order;
        var facts = new List<(string, string, Color32, string)>();
        if (_tab is Order or Princes) facts.AddRange(OrderFacts(realm));
        if (_tab == Ties)
        {
            ReadTies();
            if (_family.Count > 1) facts.Add(("banners", H("one_house", _family.Count), ShellColors.Gold, H("houses_tip")));
            facts.Add(("envoy", H("partners", _partners.Count), ShellColors.Text, H("pact_tip")));
        }
        if (_state != null && _tab is Claims or Sides)
        {
            facts.Add(("west_crown", F("count", _left.Count), ShellColors.Text, L("count_tip")));
            int open = _state.lords.Count(lord => lord.side < 0L);
            if (open > 0) facts.Add(("kite_shield", F("undecided", open), ShellColors.Text, L("undecided_tip")));
        }
        string Name(int tab) => tab switch
        {
            Order => H("tab_order"), Ties => H(west ? "tab_ties" : "tab_heqin"), Princes => H("tab_princes"), Sides => L("tab_sides"), Past => L("tab_past"), _ => L("tab_claims")
        };
        float top = RealmShell.Head(page, tabs.Select(tab => (Name(tab), tab == _tab, (UnityEngine.Events.UnityAction)(() => Turn(tab)))).ToArray(), facts.ToArray());
        if (_tab == Order || _tab == Ties || _tab == Princes)
        {
            if (_tab == Order) DrawOrder(page, top);
            else if (_tab == Ties) DrawTies(page, top);
            else DrawPrinces(page, top);
            return;
        }
        if (_tab == Past)
        {
            DrawPast(page, top);
            return;
        }
        if (_state == null)
        {
            Pane none = page.Card(0f, top, page.W, page.H - top, L("title_quiet"), "west_crown");
            none.Empty("west_crown", L("none"));
            none.Text(F("none_hint", ThroneWarRules.Config.min_cities), 0f, none.H / 2f + 46f, none.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        DrawStages(page, top);
        top += 58f + Gap;
        if (_tab == Sides) DrawSides(page, top);
        else DrawClaims(page, top);
    }

    // 空位 → 站边 → 交兵 → 定局
    private void DrawStages(Pane page, float y)
    {
        Pane bar = page.WholeCard(0f, y, page.W, 58f);
        float middle = bar.H / 2f;
        string title = F("title", _realm.GetKingdomName());
        bar.Icon("west_crown", 8f, middle - 14f);
        float left = 46f + Mathf.Min(300f, Pane.TextWidth(title, 18f) + 8f);
        bar.Text(title, 46f, middle - 14f, left - 46f, 28f, ShellColors.Gold, 18f);
        string[] names = { L("stage_vacant"), L("stage_sides"), L("stage_war"), L("stage_end") };
        int on = _state.stage == ThroneWarState.War ? 2 : 1;
        float[] widths = names.Select(name => Pane.TextWidth(name, 15f) + 18f).ToArray();
        left += 14f;
        float line = Mathf.Max(8f, (bar.W - left - 12f - widths.Sum()) / 3f - 16f);
        for (int i = 0; i < names.Length; i++)
        {
            if (i > 0)
            {
                bar.Fill(left + 8f, middle - 1f, line, 2f, i <= on ? ShellColors.Trim : ShellColors.Rule);
                left += line + 16f;
            }
            bar.Fill(left, middle - 6f, 12f, 12f, ShellColors.Trough);
            bar.Fill(left + 2f, middle - 4f, 8f, 8f, i == on ? ShellColors.Gold : i < on ? ShellColors.Trim : ShellColors.Rule);
            bar.Text(names[i], left + 18f, middle - 12f, widths[i] - 14f, 24f, i == on ? ShellColors.TabOn : ShellColors.Muted, 15f);
            left += widths[i];
        }
        bar.Hit(0f, 0f, bar.W, bar.H, null, title, _state.stage == ThroneWarState.War ? L("stage_war_tip") : F("stage_sides_tip", ThroneWarSystem.Month(_state), ThroneWarRules.Config.rally_months));
    }

    // ───────── 争位 ─────────
    private void DrawClaims(Pane page, float top)
    {
        const float merits = 366f, below = 192f;
        float upper = page.H - top - below - Gap;
        Pane tree = page.Card(0f, top, page.W - merits - Gap, upper, L("tree"), "tablet");
        DrawTree(tree);
        DrawMerits(page.Card(page.W - merits, top, merits, upper, L("merits"), "sentencing"));
        float width = (page.W - Gap * (_left.Count - 1)) / Mathf.Max(1, _left.Count), y = top + upper + Gap;
        float[] odds = ThroneWarSystem.Odds(_realm, _state, _left);
        for (int i = 0; i < _left.Count; i++) DrawClaimant(page, i, i * (width + Gap), y, width, page.H - y, odds[i]);
    }

    private void DrawTree(Pane card)
    {
        // 正中一列是先君与他的长辈、子女，两边是旁支与外家
        List<ThroneClaimant> aside = _left.Where(claimant => claimant.kind != ThroneClaimant.Direct).OrderBy(claimant => claimant.kind).ToList();
        float trunk = aside.Count > 2 ? 0.4f : 0.5f;
        float[] slots = aside.Count > 2 ? new[] { 0.13f, 0.66f, 0.89f } : new[] { 0.17f, 0.83f };
        // 只有外家来争：摆右边
        int shift = aside.Count == 1 && aside[0].kind == ThroneClaimant.Cognate ? 1 : 0;
        var spots = new Dictionary<long, (float x, int level, PersonalClanIdentity person, int claimant)>();
        var links = new List<(long from, long to, int claimant)>();
        foreach (ThroneClaimant claimant in _left.OrderBy(claimant => claimant.kind))
        {
            int index = _left.IndexOf(claimant), side = aside.IndexOf(claimant);
            List<(PersonalClanIdentity person, int level)> line = ThroneWarSystem.Lineage(_state, claimant);
            bool turned = false;
            for (int i = 0; i < line.Count; i++)
            {
                (PersonalClanIdentity person, int level) = line[i];
                // 往下一辈走了就离开正中那一列
                if (i > 0 && level >= line[i - 1].level) turned = true;
                float x = side >= 0 && turned ? slots[Mathf.Min(slots.Length - 1, side + shift)] : trunk;
                bool end = person.id == claimant.identity;
                if (!spots.TryGetValue(person.id, out var spot)) spots[person.id] = (x, level, person, end ? index : -1);
                else if (end) spots[person.id] = (spot.x, spot.level, spot.person, index);
                if (i > 0) links.Add((line[i - 1].person.id, person.id, index));
            }
        }
        if (spots.Count == 0) return;
        // 远亲辈分拉得太开：只留四行，中间的合到边上
        int high = Mathf.Max(-3, spots.Values.Min(spot => spot.level)), low = Mathf.Min(high + 3, spots.Values.Max(spot => spot.level));
        int rows = low - high + 1;
        float row = card.H / rows, face = Mathf.Min(52f, row - 48f);
        float Y(int level) => (Mathf.Clamp(level, high, low) - high) * row + Mathf.Max(0f, (Mathf.Min(row, 124f) - face - 46f) / 2f);
        void Line(float x0, float y0, float x1, float y1, Color32 color) =>
            card.Fill(Mathf.Min(x0, x1) - 1f, Mathf.Min(y0, y1) - 1f, Mathf.Abs(x1 - x0) + 3f, Mathf.Abs(y1 - y0) + 3f, color);
        int drawn = 0;
        foreach ((long from, long to, int claimant) in links)
        {
            var (a, b) = (spots[from], spots[to]);
            if (a.level > b.level) (a, b) = (b, a);
            Color32 color = a.x == b.x && b.person.id == _state.dead_identity ? ShellColors.Muted : Tones[claimant];
            float ax = a.x * card.W, bx = b.x * card.W, ay = Y(a.level) + face / 2f, by = Y(b.level) + face / 2f, bend = by - face / 2f - 8f - drawn++ % 3 * 3f;
            if (Mathf.Abs(ax - bx) < 1f || a.level == b.level) bend = by;
            Line(ax, ay, ax, bend, color);
            Line(ax, bend, bx, bend, color);
            Line(bx, bend, bx, by, color);
        }
        foreach (var spot in spots.Values)
        {
            float x = spot.x * card.W, y = Y(spot.level), wide = Mathf.Min(150f, card.W * 0.27f);
            PersonView person = PersonView.Of(spot.person);
            bool claims = spot.claimant >= 0;
            if (claims) card.Outline(x - face / 2f - 3f, y - 3f, face + 6f, face + 6f, Tones[spot.claimant], 3f);
            card.Avatar(person, x - face / 2f, y, face, null, () => ShellPeople.Open(person));
            if (claims && ThroneWarSystem.Home(_left[spot.claimant]) is { } home) card.Flag(home, x + face / 2f - 8f, y + face - 18f, 32f);
            // 名字压在线上：先铺一块卡片底色
            string name = spot.person.name, note = spot.person.id == _state.dead_identity ? L("late_king") : claims ? Kind(_left[spot.claimant]) : person.Alive ? "" : L("departed");
            float text = Mathf.Min(wide, Mathf.Max(Pane.TextWidth(name, 15f), Pane.TextWidth(note, 13f)) + 8f);
            card.Fill(x - text / 2f, y + face + 4f, text, 40f, ShellColors.Card);
            card.Text(name, x - wide / 2f, y + face + 4f, wide, 20f, claims ? Words[spot.claimant] : ShellColors.Tab, 15f, TextAnchor.MiddleCenter);
            card.Text(note, x - wide / 2f, y + face + 23f, wide, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        }
    }

    // 旁支、外家、直系，加上岁数
    private static string Kind(ThroneClaimant claimant)
    {
        PersonView person = ThroneWarSystem.Person(claimant);
        string kind = L(claimant.kind switch { ThroneClaimant.Direct => "kind_direct", ThroneClaimant.Agnate => "kind_agnate", ThroneClaimant.Natural => "kind_natural", _ => "kind_cognate" });
        return F("kind_age", kind, person.Age);
    }

    private void DrawMerits(Pane card)
    {
        const float label = 86f, head = 48f, foot = 38f;
        float column = (card.W - label) / Mathf.Max(1, _left.Count), row = (card.H - head - foot) / Merits.Length;
        for (int k = 0; k < _left.Count; k++)
        {
            PersonView person = ThroneWarSystem.Person(_left[k]);
            card.Outline(label + k * column - 2f, 0f, 44f, 44f, Tones[k]);
            card.Avatar(person, label + k * column, 2f, 40f, null, () => ShellPeople.Open(person));
        }
        List<int[]> points = _left.Select(claimant => ThroneWarSystem.Merits(_realm, _state, claimant)).ToList();
        for (int i = 0; i < Merits.Length; i++)
        {
            float y = head + i * row;
            card.Icon(Merits[i].icon, 0f, y + (row - 26f) / 2f, 26f);
            card.Text(L("merit_" + Merits[i].key), 32f, y, label - 34f, row, ShellColors.Text, 14f);
            for (int k = 0; k < _left.Count; k++)
                for (int dot = 0; dot < 3; dot++)
                {
                    float x = label + k * column + dot * 17f;
                    card.Fill(x, y + row / 2f - 7f, 14f, 14f, ShellColors.Trough);
                    card.Fill(x + 2f, y + row / 2f - 5f, 10f, 10f, dot < points[k][i] ? Tones[k] : ShellColors.Chip);
                }
            card.Hit(0f, y, card.W, row, null, L("merit_" + Merits[i].key), L("merit_" + Merits[i].key + "_tip"));
        }
        card.Fill(0f, card.H - foot + 2f, card.W, 2f, ShellColors.Rule);
        card.Text(L("merit_total"), 0f, card.H - foot + 6f, label, foot - 6f, ShellColors.Muted, 14f);
        for (int k = 0; k < _left.Count; k++) card.Text(points[k].Sum().ToString(), label + k * column, card.H - foot + 6f, column, foot - 6f, Words[k], 21f);
    }

    private void DrawClaimant(Pane page, int index, float x, float y, float width, float height, float odds)
    {
        ThroneClaimant claimant = _left[index];
        PersonView person = ThroneWarSystem.Person(claimant);
        Kingdom home = ThroneWarSystem.Home(claimant);
        bool seated = claimant.identity == _state.incumbent;
        Pane card = page.WholeCard(x, y, width, height, null, (string)null, null, seated);
        page.Fill(x, y, width, 4f, Tones[index]);
        card.Avatar(person, 0f, 4f, 54f, null, () => ShellPeople.Open(person));
        List<Kingdom> backers = ThroneWarSystem.Backers(claimant);
        float flags = backers.Count == 0 ? Pane.TextWidth(L("no_backer"), 13f) + 2f : backers.Count * 40f, at = card.W - flags;
        if (backers.Count == 0) card.Text(L("no_backer"), at, 8f, flags, 22f, ShellColors.Muted, 13f);
        foreach (Kingdom backer in backers)
        {
            card.Flag(backer, at + 4f, 8f, 34f, () => EmpireCraft.Scripts.UI.Windows.KingdomOverviewWindow.Open(backer));
            at += 40f;
        }
        float wide = card.W - 66f;
        card.Text(claimant.name, 66f, 6f, wide - flags - 4f, 24f, Words[index], 16f);
        string role = home != null ? F("role_foreign", home.GetKingdomName()) : seated ? L(_state.stage == ThroneWarState.War ? "role_crowned" : "role_seated")
            : CityLeaders.CityOf(person) is { } city ? F("role_lord", city.GetCityName()) : Kind(claimant);
        card.Text(role, 66f, 30f, wide, 20f, ShellColors.Muted, 14f);
        int cities = ThroneWarSystem.Followers(_realm, _state, claimant).Count;
        float after = card.IconText("great_helm", UIHelper.ShortCount((long)ThroneWarSystem.Force(_realm, _state, claimant)), 0f, 64f);
        card.IconText("city", F("cities", cities), after + 14f, 64f);
        string aim = L(home != null ? "aim_union" : seated ? "aim_keep" : "aim_take");
        float aimed = Pane.TextWidth(aim, 14f) + 4f;
        card.Text(aim, card.W - aimed, 66f, aimed, 24f, home != null ? ShellColors.Orange : ShellColors.Green, 14f);
        float label = Pane.TextWidth(L("odds"), 14f) + 8f;
        card.Text(L("odds"), 0f, 96f, label, 22f, ShellColors.Muted, 14f);
        card.Bar(label, 101f, card.W - label - 50f, 12f, (odds, Tones[index]), (1f - odds, ShellColors.Trough));
        card.Text(Percent(odds), card.W - 46f, 96f, 46f, 22f, Words[index], 15f, TextAnchor.MiddleRight);
        float half = (card.W - 8f) / 2f, foot = card.H - 38f;
        long who = claimant.identity;
        bool barrable = _state.stage != ThroneWarState.War || !seated;
        card.Button(L("act_crown"), 0f, foot, half, 34f, () => Act(() => ThroneWarSystem.Decree(_realm, who)), false, true, L("act_crown"), L("act_crown_tip"));
        card.Button(L("act_bar"), half + 8f, foot, half, 34f, () => Act(() => ThroneWarSystem.Bar(_realm, who)), true, barrable, L("act_bar"),
            L(!barrable ? "act_bar_seated" : home != null ? "act_bar_foreign_tip" : "act_bar_tip"));
    }

    private void Act(Func<bool> act)
    {
        MembershipCooldown.ByGod(() => act());
        _redraw();
    }

    // ───────── 站边 ─────────
    private void DrawSides(Pane page, float top)
    {
        const float below = 172f, left = 628f;
        float upper = page.H - top - below - Gap;
        Pane land = page.Card(0f, top, left, upper, L("sides"), "title", F("cities", _state.cities.Count));
        var side = new Dictionary<City, int>();
        for (int i = 0; i < _left.Count; i++)
            foreach (City city in ThroneWarSystem.Followers(_realm, _state, _left[i])) side[city] = i;
        foreach (ThroneLord lord in _state.lords)
            if (ThroneWarSystem.LordCity(lord) is { } city && !side.ContainsKey(city)) side[city] = -1;
        var focus = new HashSet<Kingdom>(side.Keys.Select(city => city.kingdom).Where(kingdom => kingdom != null)) { _realm };
        ShellMap.Cities(land, 0f, 0f, land.W, land.H - 54f, "throne_sides", focus, L("map_hint"),
            city => side.TryGetValue(city, out int who) ? who < 0 ? OpenLand : Lands[who] : null, null, side.ContainsKey,
            city => city.id == _state.capital ? ShellArt.Icon("west_crown") : null,
            city => side.TryGetValue(city, out int who) ? city.GetCityName() + LM.Get("punct_colon") + (who < 0 ? L("open") : _left[who].name) : city.GetCityName(),
            city => EmpireCraft.Scripts.UI.Windows.KingdomOverviewWindow.Open(city.kingdom));
        int[] counts = _left.Select((_, i) => side.Values.Count(who => who == i)).ToArray();
        int open = side.Values.Count(who => who < 0), total = Mathf.Max(1, side.Count);
        land.Bar(0f, land.H - 48f, land.W, 18f, counts.Select((count, i) => (count / (float)total, Lands[i])).Append((open / (float)total, OpenLand)).ToArray());
        float at = 0f, share = land.W / (_left.Count + 1);
        for (int i = 0; i <= _left.Count; i++)
        {
            bool last = i == _left.Count;
            land.Fill(at, land.H - 17f, 10f, 10f, last ? OpenLand : Lands[i]);
            land.Text($"{(last ? L("open") : _left[i].name)} {(last ? open : counts[i])}", at + 16f, land.H - 24f, share - 20f, 24f, ShellColors.Text, 14f);
            at += share;
        }
        DrawLords(page, left + Gap, top, page.W - left - Gap, upper);
        DrawEndings(page, top + upper + Gap, below);
    }

    // 还能争取的在前，其余按人口
    private void DrawLords(Pane page, float x, float y, float width, float height)
    {
        List<(ThroneLord lord, City city)> lords = _state.lords.Select(lord => (lord, city: ThroneWarSystem.LordCity(lord))).Where(item => item.city != null)
            .OrderBy(item => item.lord.side >= 0L).ThenByDescending(item => CityPopulationSystem.Households(item.city)).ToList();
        Pane card = page.Card(x, y, width, height, L("lords"), "kite_shield", F("count", lords.Count));
        const float row = 84f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, lords.Count * (row + 7f), "throne_lords");
        for (int i = 0; i < lords.Count; i++)
        {
            (ThroneLord lord, City city) = lords[i];
            PersonView person = city.LeaderPerson();
            int side = _left.FindIndex(claimant => claimant.identity == lord.side);
            Pane cell = list.Cell(0f, i * (row + 7f), list.W, row, side < 0);
            cell.Avatar(person, 9f, 16f, 50f, null, person.Exists ? () => ShellPeople.Open(person) : null, city.kingdom);
            const float text = 70f;
            string stand = side < 0 ? L("open") : F("joined", _left[side].name);
            float standing = Mathf.Min(150f, Pane.TextWidth(stand, 13f) + 4f);
            cell.Text(F("lord_of", city.GetCityName()), text, 6f, cell.W - text - standing - 12f, 22f, ShellColors.Text, 15f);
            cell.Text(stand, cell.W - standing - 8f, 6f, standing, 22f, side < 0 ? ShellColors.Tab : Words[side], 13f, TextAnchor.MiddleRight);
            float[] leans = ThroneWarRules.Shares(_left.Select(claimant => ThroneWarSystem.Lean(_realm, _state, lord, claimant)).ToList());
            cell.Bar(text, 33f, cell.W - text - 10f, 10f, leans.Select((lean, k) => (lean, Tones[k])).ToArray());
            string icon = lord.want switch { ThroneWarRules.Church => "latin_cross", ThroneWarRules.Tax => "cash_coins", ThroneWarRules.Kin => "token", _ => "kite_shield" };
            cell.Icon(icon, text, 50f, 26f);
            cell.Text(L("want_" + lord.want), text + 32f, 51f, cell.W - text - 42f, 24f, ShellColors.Text, 14f);
            string offers = lord.want == ThroneWarRules.Kin ? "" : string.Join(LM.Get("list_separator"), _left.Where(claimant => lord.offers.Contains(claimant.identity)).Select(claimant => claimant.name));
            cell.Hit(text, 0f, cell.W - text, row, null, L("want_" + lord.want), L("want_" + lord.want + "_tip") + (offers.Length == 0 ? "" : "\n" + F("offered", offers)));
        }
    }

    private void DrawEndings(Pane page, float y, float height)
    {
        Pane card = page.Card(0f, y, page.W, height, L("endings"), "calendar");
        (float one, float union, float split, float bought) = ThroneWarSystem.Endings(_realm, _state);
        var ends = new (string icon, string key, float share, Color32 color)[]
        {
            ("west_crown", "one", one, Tones[0]), ("globe", "union", union, Tones[1]), ("broken_chain", "split", split, ShellColors.Hex(0xB08A3E)), ("ingots", "bought", bought, ShellColors.For)
        };
        float most = ends.Max(end => end.share), width = (card.W - 7f * 3f) / 4f;
        for (int i = 0; i < ends.Length; i++)
        {
            (string icon, string key, float share, Color32 color) = ends[i];
            Pane cell = card.Cell(i * (width + 7f), 0f, width, card.H, share >= most);
            cell.Icon(icon, width / 2f - 14f, 6f);
            cell.Text(L("end_" + key), 4f, 36f, width - 8f, 22f, share >= most ? ShellColors.Gold : ShellColors.Text, 16f, TextAnchor.MiddleCenter);
            cell.Text(L("end_" + key + "_note"), 4f, 58f, width - 8f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            cell.Bar(18f, cell.H - 22f, width - 78f, 8f, (share, color), (1f - share, ShellColors.Trough));
            cell.Text(Percent(share), width - 54f, cell.H - 30f, 44f, 22f, ShellColors.Text, 13f, TextAnchor.MiddleRight);
        }
    }

    // ───────── 旧案 ─────────
    private void DrawPast(Pane page, float top)
    {
        Pane card = page.Card(0f, top, page.W, page.H - top, L("tab_past"), "book");
        card.Log((ThroneWarSystem.Records(_realm) ?? new List<ThroneWarRecord>()).Select(record => (PageBits.Ago(record.at), record.text)), L("past_none"), "throne_past", 110f);
    }
}
