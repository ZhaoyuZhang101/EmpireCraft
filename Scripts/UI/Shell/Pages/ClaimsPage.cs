using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 法理与宣称(规则见 TitleClaims)：帝国、王国共用一页。
//   · 上：简化地图，只画法理的界；宣称的地打金色斜纹，选中的描金边，点图选一块；
//   · 左下：名目——我之宣称、实占、他人对我的宣称、可添的；
//   · 右：选中那一块——两家的旗、来由、占了几城、兵力对比、各城归谁，底下否掉、撤回、添加、去交涉
public sealed class ClaimsPage
{
    private enum Tab { Mine, Held, Others, Add }

    private const int MostRows = 80;

    private sealed class Row
    {
        public KingdomTitle Title;
        // 我之宣称、可添的：眼下在谁手里；他人之宣：谁在争
        public Kingdom Side;
        public string Source = "";
        public int Ours, Total;
        public bool Denied;
        // 手添的、已否的：账本上有记录，可以撤回
        public bool Ledger;
        public string Key => Title.id + "/" + (Side?.id ?? -1L);
    }

    private readonly Action _redraw;
    private Kingdom _kingdom, _realm;
    private Tab _tab;
    private string _selected;
    private List<Row> _mine, _held, _others;

    public ClaimsPage(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _tab = Tab.Mine;
        _selected = null;
        Forget();
    }

    private void Forget() => _mine = _held = _others = null;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static string NameOf(KingdomTitle title) => title?.data?.name ?? "";

    private static string SourceText(TitleClaims.Entry entry) => entry.denied ? LM.Get("kcl_denied")
        : entry.years >= 0f && LM.Has("kcl_source_" + entry.source + "_years")
            ? string.Format(LM.Get("kcl_source_" + entry.source + "_years"), Mathf.CeilToInt(entry.years)) : LM.Get("kcl_source_" + entry.source);

    private bool Ours(City city) => city.kingdom != null && FrontSystem.Realm(city.kingdom) == _realm;

    private (int ours, int total) Count(KingdomTitle title)
    {
        int ours = 0, total = 0;
        foreach (City city in title.getCities())
        {
            if (!Alive(city)) continue;
            total++;
            if (Ours(city)) ours++;
        }
        return (ours, total);
    }

    private Row RowOf(KingdomTitle title, Kingdom side, string source)
    {
        (int ours, int total) = Count(title);
        return new Row { Title = title, Side = side, Source = source, Ours = ours, Total = total };
    }

    private void Read()
    {
        if (_mine != null) return;
        _mine = TitleClaims.Of(_kingdom).Select(entry =>
        {
            Row row = RowOf(entry.title, entry.holder, SourceText(entry));
            row.Denied = entry.denied;
            row.Ledger = entry.denied || entry.source == "god";
            return row;
        }).ToList();
        _held = TitleClaims.Held(_kingdom).Select(item => new Row
        {
            Title = item.title, Side = _realm, Ours = item.ours, Total = item.total, Source = item.capital ? LM.Get("kcl_capital") : ""
        }).ToList();
    }

    // 别国对我手里的地有宣称的：逐国算，翻到这一页才取
    private List<Row> Others()
    {
        if (_others != null) return _others;
        var held = new HashSet<long>(_held.Select(row => row.Title.id));
        _others = new List<Row>();
        foreach (Kingdom other in World.world.kingdoms.list.Where(kingdom => Alive(kingdom) && !kingdom.isNeutral())
                     .Select(FrontSystem.Realm).Where(kingdom => Alive(kingdom) && kingdom != _realm).Distinct().ToList())
            foreach (TitleClaims.Entry entry in TitleClaims.Of(other))
                if (!entry.denied && held.Contains(entry.title.id)) _others.Add(RowOf(entry.title, other, SourceText(entry)));
        return _others = _others.OrderByDescending(row => row.Ours).ToList();
    }

    // 可添的：别人手里的、还没宣称的法理，离都城近的在前
    private List<Row> Open()
    {
        var taken = new HashSet<long>(_mine.Where(row => !row.Denied).Select(row => row.Title.id));
        Vector2 home = _kingdom.capital != null ? (Vector2)_kingdom.capital.city_center : Vector2.zero;
        var found = new List<(Row row, float far)>();
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (title == null || title.isRekt() || taken.Contains(title.id)) continue;
            float far = float.MaxValue;
            var holders = new Dictionary<Kingdom, int>();
            foreach (City city in title.getCities())
            {
                if (!Alive(city) || city.kingdom == null || Ours(city)) continue;
                holders[city.kingdom] = holders.TryGetValue(city.kingdom, out int count) ? count + 1 : 1;
                far = Mathf.Min(far, Vector2.Distance(home, city.city_center));
            }
            if (holders.Count > 0) found.Add((RowOf(title, holders.OrderByDescending(pair => pair.Value).First().Key, ""), far));
        }
        return found.OrderBy(item => item.far).Select(item => item.row).ToList();
    }

    public void Draw(RealmShell shell, Kingdom kingdom)
    {
        if (_kingdom != kingdom) Reset();
        _kingdom = kingdom;
        _realm = FrontSystem.Realm(kingdom) ?? kingdom;
        Read();
        List<Row> rows = _tab switch { Tab.Held => _held, Tab.Others => Others(), Tab.Add => Open(), _ => _mine };
        Row current = rows.Find(row => row.Key == _selected) ?? rows.FirstOrDefault();
        // 点图选中了一块不在名目里的：也给它一张卡
        if (_selected != null && current?.Key != _selected && long.TryParse(_selected.Split('/')[0], out long id))
        {
            Row same = rows.Find(row => row.Title.id == id);
            KingdomTitle title = same == null ? ModClass.KINGDOM_TITLE_MANAGER.get(id) : null;
            if (same != null) current = same;
            else if (title != null && !title.isRekt()) current = Find(title);
        }

        Pane page = shell.OpenPage();
        string rule = LM.Get(WesternRealm.Applies(kingdom) ? "kcl_rule_blood" : HuaxiaClaims.Applies(kingdom) ? "kcl_rule_huaxia" : "kcl_rule_dejure");
        // 西方之国：这位君主已取过一块王国法理的，写明是哪一块(见 WesternRealm.MayTake)
        if (WesternRealm.Applies(kingdom))
        {
            long taken = WesternRealm.TakenTitle(kingdom);
            rule += "\n" + (taken >= 0 ? string.Format(LM.Get("kcl_taken"), NameOf(ModClass.KINGDOM_TITLE_MANAGER.get(taken))) : LM.Get("kcl_take_free"));
            if (PowerBalance.Text(kingdom) is { } powers) rule += "\n" + powers;
        }
        int live = _mine.Count(row => !row.Denied);
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
            {
                (LM.Get("claims_tab_mine"), _tab == Tab.Mine, () => Turn(Tab.Mine)),
                (LM.Get("kcl_held"), _tab == Tab.Held, () => Turn(Tab.Held)),
                (LM.Get("claims_tab_others"), _tab == Tab.Others, () => Turn(Tab.Others)),
                (LM.Get("kcl_add"), _tab == Tab.Add, () => Turn(Tab.Add))
            },
            ("title", live.ToString(), ShellColors.Gold, LM.Get("kcl_claims") + "\n" + rule),
            ("city", string.Format(LM.Get("claims_missing"), _mine.Where(row => !row.Denied).Sum(row => row.Total - row.Ours)), ShellColors.Text, rule));
        const float left = 626f, mapHeight = 398f;
        DrawMap(page.Card(0f, top, left, mapHeight, LM.Get("kcl_page"), "title"), rows, current);
        float below = top + mapHeight + 8f;
        DrawRows(page.Card(0f, below, left, page.H - below, LM.Get("claims_list"), "list", rows.Count.ToString()), rows, current);
        Pane side = page.Card(left + 8f, top, page.W - left - 8f, page.H - top, current == null ? LM.Get("kcl_none") : NameOf(current.Title), "tablet",
            current == null ? null : $"{current.Ours} / {current.Total}", true);
        if (current != null) DrawTitle(side, current);
    }

    private Row Find(KingdomTitle title)
    {
        Row known = _mine.Find(row => row.Title == title) ?? _held.Find(row => row.Title == title);
        if (known != null) return known;
        Kingdom holder = title.getCities().Where(city => Alive(city) && city.kingdom != null && !Ours(city)).GroupBy(city => city.kingdom)
            .OrderByDescending(group => group.Count()).Select(group => group.Key).FirstOrDefault();
        return RowOf(title, holder, "");
    }

    private void Turn(Tab tab)
    {
        if (_tab == tab) return;
        _tab = tab;
        _selected = null;
        Pane.ForgetScroll("claims_rows");
        _redraw();
    }

    private void Select(Row row)
    {
        _selected = row.Key;
        _redraw();
    }

    // ───────── 图 ─────────
    private void DrawMap(Pane card, List<Row> rows, Row current)
    {
        var marked = new HashSet<long>((_tab == Tab.Others ? rows : _mine.Where(row => !row.Denied)).Select(row => row.Title.id));
        var focus = new HashSet<Kingdom> { _kingdom, _realm };
        foreach (Kingdom other in World.world.kingdoms.list)
            if (Alive(other) && FrontSystem.Realm(other) == _realm) focus.Add(other);
        var own = new HashSet<Kingdom>(focus);
        foreach (Row row in _mine)
            if (!row.Denied && row.Side != null) focus.Add(row.Side);
        var tones = new Dictionary<Kingdom, Color32>();
        string legend = $"<color={ShellColors.Tag(ShellColors.Gold)}>▨ {LM.Get("claims_legend")}</color>  {LM.Get("mini_map_zoom_hint")}";
        ShellMap.Place(card, 0f, 0f, card.W, card.H, "claims:" + _kingdom.id, focus, legend, (map, say) =>
        {
            // 分界：同一块法理、同一家手里的是一片；没有法理的按国
            var groups = new Dictionary<(long title, int owner), int>();
            var groupTitle = new List<long>();
            var titles = new KingdomTitle[map.Cities.Count];
            for (int i = 0; i < titles.Length; i++)
            {
                KingdomTitle title = map.Cities[i]?.GetTitle();
                titles[i] = title == null || title.isRekt() ? null : title;
            }
            var tone = new Color32[map.Kingdoms.Count];
            var side = new int[map.Kingdoms.Count];
            for (int i = 0; i < tone.Length; i++)
            {
                Kingdom kingdom = map.Kingdoms[i];
                if (!tones.TryGetValue(kingdom, out Color32 color)) tones[kingdom] = color = ShellMap.Tone(own.Contains(kingdom) ? _realm : kingdom, own.Contains(kingdom));
                tone[i] = color;
                side[i] = own.Contains(kingdom) ? -1 : i;
            }
            var pixels = new Color32[map.Owner.Length];
            var cell = new int[map.Owner.Length];
            int stripe = Mathf.Max(4, map.Width / 60);
            for (int at = 0; at < pixels.Length; at++)
            {
                int owner = map.Owner[at];
                if (owner < 0)
                {
                    pixels[at] = owner == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
                    cell[at] = owner;
                    continue;
                }
                KingdomTitle title = map.City[at] >= 0 ? titles[map.City[at]] : null;
                (long, int) key = (title?.id ?? -1L, side[owner]);
                if (!groups.TryGetValue(key, out int group))
                {
                    groups[key] = group = groupTitle.Count;
                    groupTitle.Add(key.Item1);
                }
                cell[at] = group;
                bool hatch = title != null && marked.Contains(title.id) && (_tab == Tab.Others ? side[owner] < 0 : side[owner] >= 0) &&
                             (at % map.Width + at / map.Width) % stripe < stripe / 2;
                pixels[at] = hatch ? RealmMiniMap.Mix(tone[owner], ShellColors.Gold, 0.55f) : tone[owner];
            }
            long chosen = current?.Title.id ?? -2L;
            RealmMiniMap.Outline(map, pixels, cell, group => groupTitle[group] == chosen, ShellColors.Gold);
            KingdomTitle At(int x, int y)
            {
                int city = x < 0 ? -1 : map.City[y * map.Width + x];
                return city < 0 ? null : titles[city];
            }
            var frame = new ClaimTargetMap.Frame
            {
                Width = map.Width, Height = map.Height, Pixels = pixels,
                OnClick = (x, y) =>
                {
                    if (At(x, y) is not { } title) return;
                    Row row = rows.Find(item => item.Title == title) ?? Find(title);
                    Select(row);
                },
                OnHover = (x, y) =>
                {
                    int owner = x < 0 ? -1 : map.Owner[y * map.Width + x];
                    string title = NameOf(At(x, y));
                    say(owner < 0 ? null : (title.Length > 0 ? title + " · " : "") + map.Kingdoms[owner].GetKingdomName());
                }
            };
            ShellMap.PlantFlags(frame, map, new[] { _kingdom }, 10);
            return frame;
        });
    }

    // ───────── 名目 ─────────
    private void DrawRows(Pane card, List<Row> rows, Row current)
    {
        if (rows.Count == 0)
        {
            card.Text(LM.Get("kcl_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        const float step = 45f;
        List<Row> shown = rows.Take(MostRows).ToList();
        Pane list = card.Scroll(0f, 0f, card.W, card.H, shown.Count * step - 5f, "claims_rows");
        for (int i = 0; i < shown.Count; i++)
        {
            Row row = shown[i];
            Pane line = list.Cell(0f, i * step, list.W, 40f, row.Key == current?.Key);
            line.Icon("title", 8f, 6f, dim: row.Denied);
            line.Text(NameOf(row.Title), 42f, 0f, 120f, 40f, row.Denied ? ShellColors.Locked : ShellColors.Text);
            line.Flag(row.Side, 168f, 6f, 40f);
            line.Text(row.Source, 216f, 0f, 138f, 40f, row.Denied ? ShellColors.Red : ShellColors.Muted, 14f);
            float share = row.Total == 0 ? 0f : row.Ours / (float)row.Total, bar = line.W - 360f - 62f;
            line.Bar(360f, 16f, bar, 8f, (share, row.Ours >= row.Total ? ShellColors.For : ShellColors.RingOn));
            line.Text($"{row.Ours} / {row.Total}", line.W - 58f, 0f, 50f, 40f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            line.Hit(0f, 0f, line.W, 40f, () => Select(row));
        }
    }

    // ───────── 选中那一块 ─────────
    private int Troops(Kingdom realm) =>
        World.world.kingdoms.list.Where(kingdom => Alive(kingdom) && FrontSystem.Realm(kingdom) == realm).Sum(kingdom => kingdom.countTotalWarriors());

    private void DrawTitle(Pane body, Row row)
    {
        Kingdom side = row.Side != null && FrontSystem.Realm(row.Side) != _realm ? row.Side : null;
        body.Flag(_realm, 0f, 0f, 88f);
        if (side != null) body.Flag(side, body.W - 88f, 0f, 88f, () => KingdomOverviewWindow.Open(side));
        body.Icon(side == null ? "city" : "title", body.W / 2f - 14f, 4f);
        body.Text(row.Source, 92f, 34f, body.W - 184f, 24f, row.Denied ? ShellColors.Red : ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
        float y = 74f;
        void Line(string icon, string label, float share, Color32 color, string value)
        {
            body.Icon(icon, 0f, y);
            body.Text(label, 34f, y, 76f, 28f);
            float tail = Pane.TextWidth(value) + 4f;
            if (share >= 0f) body.Bar(112f, y + 10f, body.W - 112f - tail - 8f, 8f, (share, color));
            body.Text(value, body.W - tail, y, tail, 28f, color, 16f, TextAnchor.MiddleRight);
            y += 36f;
        }
        body.Fill(0f, y - 6f, body.W, 2f, ShellColors.Rule);
        if (side != null) Line("banners", LM.Get(_tab == Tab.Others ? "claims_claimant" : "claims_holder"), -1f, ShellColors.Text, side.GetKingdomName());
        Line("city", LM.Get("claims_ours"), row.Total == 0 ? 0f : row.Ours / (float)row.Total, ShellColors.RingOn, $"{row.Ours} / {row.Total}");
        if (side != null)
        {
            float mine = Troops(_realm), theirs = Troops(FrontSystem.Realm(side) ?? side);
            Line("helmet", LM.Get("claims_troops"), mine / Mathf.Max(1f, mine + theirs), mine >= theirs ? ShellColors.Green : ShellColors.Orange,
                mine >= theirs ? $"{mine / Mathf.Max(1f, theirs):0.#} : 1" : $"1 : {theirs / Mathf.Max(1f, mine):0.#}");
        }
        body.Fill(0f, y, body.W, 2f, ShellColors.Rule);
        y += 8f;

        float bottom = body.H - 40f;
        List<City> cities = row.Title.getCities().Where(Alive).OrderByDescending(city => city.getPopulationPeople()).ToList();
        Pane list = body.Scroll(0f, y, body.W, bottom - y - 8f, cities.Count * 39f - 5f);
        for (int i = 0; i < cities.Count; i++)
        {
            City city = cities[i];
            Pane cell = list.Cell(0f, i * 39f, list.W, 34f);
            cell.Flag(city.kingdom, 8f, 4f, 36f);
            cell.Text(city.GetCityName(), 52f, 0f, cell.W - 130f, 34f, Ours(city) ? ShellColors.Green : ShellColors.Text);
            cell.Text(UIHelper.ShortCount(city.getPopulationPeople()), cell.W - 78f, 0f, 70f, 34f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        }

        var buttons = new List<(string text, bool quiet, UnityAction action, string tip)>
        {
            (LM.Get("claims_title_window"), true, () =>
            {
                EmpireCraftMetaTypeLibrary.selected_kingdomTitle = row.Title;
                ScrollWindow.showWindow(nameof(KingdomTitleWindow));
            }, null)
        };
        Row claim = _mine.Find(item => item.Title == row.Title);
        if (_tab != Tab.Others)
        {
            if (claim is { Ledger: true }) buttons.Add((LM.Get("kcl_clear"), true, () => Change(TitleClaims.Clear, row), LM.Get("kcl_hint")));
            if (claim is { Denied: false }) buttons.Add((LM.Get("kcl_deny"), true, () => Change(TitleClaims.Deny, row), LM.Get("kcl_hint")));
            if (claim == null && row.Ours < row.Total) buttons.Add((LM.Get("kcl_add"), false, () => Change(TitleClaims.Add, row), LM.Get("kcl_hint")));
        }
        if (side != null && (claim is { Denied: false } || _tab == Tab.Others))
            buttons.Add((LM.Get("diplomacy_window"), false, () => DiplomacyWindow.Open(_kingdom, side), null));
        float width = (body.W - 6f * (buttons.Count - 1)) / buttons.Count;
        for (int i = 0; i < buttons.Count; i++)
            body.Button(buttons[i].text, i * (width + 6f), bottom + 4f, width, 34f, buttons[i].action, buttons[i].quiet,
                title: buttons[i].tip == null ? null : buttons[i].text, body: buttons[i].tip, size: buttons.Count > 3 ? 14f : 16f);
    }

    private void Change(Action<KingdomTitle, Kingdom> act, Row row)
    {
        act(row.Title, _kingdom);
        _selected = row.Key;
        Forget();
        _redraw();
    }
}
