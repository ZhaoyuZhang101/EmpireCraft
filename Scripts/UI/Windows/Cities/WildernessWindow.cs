using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 无人区(2026-12-13 照 Tasks/ui-mockups/full/d06；用户 2026-11-08 "无人区没法自定义命名, 也没有无人区的界面")：
// 地图上点一片无人区(那个图层自己不接这一下时，见 HookClicks)打开这一片；营建页「无人区」按钮打开名册。
//   · 本片：页首定位、命名(留空恢复自动起名，见 WildernessSystem.Rename) → 地图(点邻片切过去，点城、点国开它) | 分属、地力(通行、开发、永久中立)
//     → 辖属城池 | 法理；
//   · 名册：按类型筛，全图各片按大小排，一页 ListPageSize 片，点一片切到它。
public class WildernessWindow : ShellWindow<WildernessWindow>, IShellRealm
{
    private const int ListPageSize = 30;
    private const string RegionPage = "region", ListPage = "list";
    private static int _pendingId = -1;

    // 状态(返回时还原)：看哪一片、本片还是名册、名册的类型筛选与页码
    private int _regionId = -1;
    private bool _list;
    private WildKind _kind = WildKind.None;
    private int _listPage;

    // 每次重画前算(Prepare)。不进返回状态的都 readonly 或重算
    private WildRegion _region;
    private int _zones, _neutral, _unowned, _untitled, _developing, _passable, _developed;
    private float _devSum;
    private readonly List<(Kingdom kingdom, int zones)> _realms = new();
    private readonly List<(City city, int zones)> _cities = new();
    private readonly List<(KingdomTitle title, int zones)> _titles = new();
    private readonly List<(string key, int zones)> _passages = new();

    public Kingdom ShellRealm => _realms.Count > 0 && Alive(_realms[0].kingdom) ? _realms[0].kingdom : null;

    public static void Open(WildRegion region)
    {
        if (region == null) return;
        _pendingId = region.Id;
        ScrollWindow.showWindow(nameof(WildernessWindow));
    }

    // 点到的是一片无人区就打开它(地块归了城的不算)
    public static bool TryOpen(WorldTile tile)
    {
        TileZone zone = tile?.zone;
        if (!WildernessSystem.Enabled || zone == null || zone.city != null) return false;
        WildRegion region = WildernessSystem.RegionOf(zone);
        if (region == null || region.Kind == WildKind.None) return false;
        Open(region);
        return true;
    }

    // 各图层点地块：原来的处理没接(点到的不是城、国……返回 false)且点的是无人区时打开无人区窗口。
    // 图层都建好以后(MainTab.Init)挂一次；同一图层不重复挂
    private static readonly HashSet<MetaTypeAsset> Hooked = new();

    public static void HookClicks()
    {
        if (AssetManager.meta_type_library?.list == null) return;
        foreach (MetaTypeAsset asset in AssetManager.meta_type_library.list)
        {
            if (asset?.click_action_zone == null || !Hooked.Add(asset)) continue;
            MetaZoneClickAction original = asset.click_action_zone;
            asset.click_action_zone = new MetaZoneClickAction((tile, power) => original(tile, power) || TryOpen(tile));
        }
    }

    protected override void OnOpen()
    {
        // 点地图打开那一片；按钮打开名册(编号每个世界从头排，不沿用上回看的那片)
        _list = _pendingId < 0;
        _regionId = _pendingId;
        _pendingId = -1;
        _listPage = 0;
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    private void Prepare()
    {
        _region = WildernessSystem.ById(_regionId);
        _zones = _neutral = _unowned = _untitled = _developing = _passable = _developed = 0;
        _devSum = 0f;
        _realms.Clear();
        _cities.Clear();
        _titles.Clear();
        _passages.Clear();
        if (_region == null) _list = true;
        else Tally(_region);
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    // 一片各块：归哪国(含碎块并进的，见 WildernessSystem.OwnerOf)、跟着哪座城、挂哪个法理、军队怎么走、开发到哪
    private void Tally(WildRegion region)
    {
        ZoneCalculator calc = World.world?.zone_calculator;
        if (calc == null) return;
        var realms = new Dictionary<Kingdom, int>();
        var cities = new Dictionary<City, int>();
        var titles = new Dictionary<KingdomTitle, int>();
        var passages = new Dictionary<string, int>();
        bool develops = WildernessDevelopmentSystem.Develops(region.Kind);
        foreach (int id in region.Zones)
        {
            TileZone zone = calc.getZoneByID(id);
            if (zone == null) continue;
            _zones++;
            if (WildernessSystem.IsNeutral(zone)) _neutral++;
            else if (WildernessSystem.OwnerOf(zone) is Kingdom owner && Alive(owner)) Add(realms, owner);
            else _unowned++;
            if (WildernessSystem.OriginOf(zone) is City origin && Alive(origin)) Add(cities, origin);
            if (WildernessSystem.TitleOf(zone) is KingdomTitle title) Add(titles, title);
            else _untitled++;
            if (WildernessPassage.TipKey(zone) is string passage) Add(passages, passage);
            if (!develops) continue;
            float dev = WildernessDevelopmentSystem.DevelopmentOf(zone);
            _developing++;
            _devSum += dev;
            if (dev >= WildernessDevelopmentSystem.Full) _developed++;
            else if (dev >= WildernessDevelopmentSystem.Half) _passable++;
        }
        _realms.AddRange(realms.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.id).Select(pair => (pair.Key, pair.Value)));
        _cities.AddRange(cities.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.id).Select(pair => (pair.Key, pair.Value)));
        _titles.AddRange(titles.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.id).Select(pair => (pair.Key, pair.Value)));
        _passages.AddRange(passages.OrderByDescending(pair => pair.Value).Select(pair => (pair.Key, pair.Value)));
    }

    private static void Add<TKey>(Dictionary<TKey, int> counts, TKey key)
    {
        counts.TryGetValue(key, out int count);
        counts[key] = count + 1;
    }

    private void Pick(WildRegion region)
    {
        _regionId = region.Id;
        _list = false;
        ClaimTargetMap.ForgetViews();
        Refresh();
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Prepare();
        WildRegion region = _region;
        int total = WildernessSystem.Regions.Count(each => each != null && each.Kind != WildKind.None);
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Nation = ShellArt.Nation(ShellRealm), Icon = KindIcon(region?.Kind ?? WildKind.None),
            Name = region == null ? LM.Get("wild_window") : WildernessSystem.DisplayName(region),
            Line = region == null ? string.Format(LM.Get("wild_window_list_count"), total) : $"{KindName(region.Kind)} · {OwnerSummary()}",
            Title = region == null ? null : WildernessSystem.DisplayName(region), Facts = region == null ? null : NamingNote(region),
            Open = region == null ? null : () => Locate(region)
        }, _list ? ListPage : RegionPage, new[]
        {
            new RailNavItem
            {
                Id = RegionPage, Label = LM.Get("wild_window_tab_region"), Icon = ShellArt.Icon("title"), Visible = region != null, Open = () =>
                {
                    _list = false;
                    Refresh();
                }
            },
            new RailNavItem
            {
                Id = ListPage, Label = LM.Get("wildw_list"), Icon = ShellArt.Icon("list"), Count = total.ToString(), Open = () =>
                {
                    _list = true;
                    Refresh();
                }
            }
        });
    }

    // 各类地貌的图标
    private static Sprite KindIcon(WildKind kind) => ShellArt.Icon(kind switch
    {
        WildKind.Desert => "sun", WildKind.Jungle => "bamboo", WildKind.Swamp => "water_wheel", WildKind.Lava => "furnace", _ => "peaks"
    });

    private static void Locate(WildRegion region)
    {
        TileZone center = region.Center ?? (region.Zones.Count > 0 ? World.world?.zone_calculator?.getZoneByID(region.Zones[0]) : null);
        WorldTile tile = center?.centerTile;
        if (tile == null || MoveCamera.instance == null) return;
        ScrollWindow.hideAllEvent();
        MoveCamera.instance.focusOn(tile.posV3);
    }

    // ───────── 页面 ─────────
    protected override void DrawPage(Pane page)
    {
        if (_list || _region == null) DrawList(page);
        else DrawRegion(page, _region);
    }

    private void DrawRegion(Pane page, WildRegion region)
    {
        var facts = new List<(string, string, Color32, string)> { ("title", Zones(_zones), ShellColors.Text, LM.Get("wild_window_kpi_zones")) };
        if (WorldMapScale.ZoneKm > 0f) facts.Add(("peaks", Area(_zones), ShellColors.Muted, LM.Get("wild_window_kpi_area")));
        if (_developing > 0) facts.Add(("farmland", $"{Mathf.FloorToInt(_devSum / _developing)}%", ShellColors.Green, LM.Get("wild_window_dev_average")));
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get("wild_window_locate"), false, () => Locate(region)) }, facts.ToArray());

        // 命名：框里是现在的名字(还没起名的空着、灰字写类型)；改了回车生效，留空恢复自动起名
        float left = Pane.TextWidth(LM.Get("wild_window_locate"), 15f) + 40f;
        page.Input(left, 0f, 220f, 30f, region.Name ?? "", KindName(region.Kind), text =>
        {
            string name = (text ?? "").Trim();
            bool same = name == (region.Name ?? "") && (region.CustomName || name.Length > 0);
            if (!same) WildernessSystem.Rename(region, name);
            Refresh();
        }, WildernessSystem.MaxNameLength);
        page.Square(left + 226f, 2f, "?", null, LM.Get("wild_window_rename_hint"));

        Pane map = page.WholeCard(0f, top, 626f, 498f, WildernessSystem.DisplayName(region), KindIcon(region.Kind), null);
        DrawMap(map, region);
        DrawRealms(page.WholeCard(638f, top, 360f, 214f, LM.Get("wild_window_card_realms"), "flag", string.Format(LM.Get("wild_window_realms_value"), _realms.Count)));
        DrawGround(page.WholeCard(638f, top + 226f, 360f, 272f, LM.Get("wildw_ground"), "farmland", null, true), region);
        float low = top + 510f, tall = 722f - low;
        DrawCities(page.WholeCard(0f, low, 493f, tall, LM.Get("wild_window_card_cities"), "city", _cities.Count.ToString()));
        DrawTitles(page.WholeCard(505f, low, 493f, tall, LM.Get("wild_tooltip_title_line"), "title", _titles.Count.ToString()));
    }

    // 本片提亮描金，归了哪国的那几块掺一点它的国色；别的无人区压暗，城照国旗色
    private void DrawMap(Pane card, WildRegion region)
    {
        ZoneCalculator calc = World.world?.zone_calculator;
        if (calc == null) return;
        LandMap.Place(card, 11f, 45f, 604f, 444f, "wild_region", region.Zones.Select(calc.getZoneByID), LM.Get("mini_map_zoom_hint"), (map, say) =>
        {
            int kingdoms = map.Kingdoms.Count, count = map.Width * map.Height, size = Config.CITY_ZONE_SIZE;
            var pixels = new Color32[count];
            var cell = new int[count];
            var tones = new Color32[kingdoms];
            for (int i = 0; i < kingdoms; i++) tones[i] = ShellMap.Tone(map.Kingdoms[i], false);
            var seen = new Dictionary<int, (Color32 color, int cell)>();
            Color32 bright = RealmMiniMap.Mix(WildernessOverlay.ColorOf(region), RealmMiniMap.White, 0.3f);
            TileZone At(int px, int py) => px < 0 ? null : calc.getZone((map.X0 + px * map.Step) / size, (map.Y0 + py * map.Step) / size);
            for (int at = 0; at < count; at++)
            {
                int owner = map.Owner[at];
                if (map.City[at] >= 0 && owner >= 0)
                {
                    pixels[at] = tones[owner];
                    cell[at] = owner;
                    continue;
                }
                bool water = owner == -2;
                pixels[at] = water ? RealmMiniMap.Water : RealmMiniMap.Wild;
                cell[at] = water ? -2 : -1;
                if (water || At(at % map.Width, at / map.Width) is not { } zone || zone.city != null) continue;
                if (!seen.TryGetValue(zone.id, out (Color32 color, int cell) paint))
                {
                    WildRegion part = WildernessSystem.RegionOf(zone);
                    paint = (RealmMiniMap.Wild, -1);
                    if (part != null && part.Kind != WildKind.None)
                    {
                        Color32 color = part == region ? bright : ShellColors.Shade(WildernessOverlay.ColorOf(part), 0.55f);
                        if (part == region && WildernessSystem.OwnerOf(zone) is Kingdom holder && Alive(holder))
                            color = RealmMiniMap.Mix(color, ShellArt.Nation(holder), 0.4f);
                        paint = (color, kingdoms + Mathf.Max(0, part.Id));
                    }
                    seen[zone.id] = paint;
                }
                pixels[at] = paint.color;
                cell[at] = paint.cell;
            }
            int own = kingdoms + Mathf.Max(0, region.Id);
            RealmMiniMap.Outline(map, pixels, cell, part => part == own, ShellColors.Gold);
            City CityAt(int px, int py)
            {
                int city = px < 0 ? -1 : map.City[py * map.Width + px];
                return city < 0 ? null : map.Cities[city];
            }
            WildRegion RegionAt(int px, int py) => At(px, py) is { city: null } zone && WildernessSystem.RegionOf(zone) is { } part && part.Kind != WildKind.None ? part : null;
            var frame = new ClaimTargetMap.Frame
            {
                Width = map.Width, Height = map.Height, Pixels = pixels,
                OnClick = (px, py) =>
                {
                    if (CityAt(px, py) is City city) CityOverviewWindow.Open(city);
                    else if (RegionAt(px, py) is { } part)
                    {
                        if (part != region) Pick(part);
                        else if (WildernessSystem.OwnerOf(At(px, py)) is Kingdom owner && Alive(owner)) KingdomOverviewWindow.Open(owner);
                    }
                },
                OnHover = (px, py) =>
                {
                    if (CityAt(px, py) is City city) say($"{city.GetCityName()} · {city.kingdom?.GetKingdomName()}");
                    else if (RegionAt(px, py) is { } part)
                        say(WildernessSystem.DisplayName(part) + (WildernessSystem.OwnerOf(At(px, py)) is Kingdom owner && Alive(owner) ? " · " + owner.GetKingdomName() : ""));
                    else say(null);
                }
            };
            ShellMap.PlantFlags(frame, map, _realms.Select(pair => pair.kingdom).ToList(), 8);
            return frame;
        });
    }

    // 分属：各国占几块，再列永久中立、无主的；点一国打开国情
    private void DrawRealms(Pane card)
    {
        var rows = new List<(Sprite icon, string name, int zones, Color32 color, UnityAction open)>();
        foreach ((Kingdom kingdom, int zones) in _realms)
            rows.Add((KingdomFlagSystem.FlagPicture(kingdom) ?? KingdomFlagSystem.BadgePicture(kingdom), kingdom.GetKingdomName(), zones, ShellArt.Nation(kingdom),
                () => KingdomOverviewWindow.Open(kingdom)));
        if (_neutral > 0) rows.Add((ShellArt.Icon("lock"), LM.Get("wild_tooltip_neutral"), _neutral, ShellColors.Cyan, null));
        if (_unowned > 0 || rows.Count == 0) rows.Add((ShellArt.Icon("whiteflag"), LM.Get("wild_window_unowned"), _unowned, ShellColors.Neutral, null));
        card.Pie(rows.Select(row => (Share(row.zones), row.color, (Sprite)null)).ToList(), 9f, 60f, 28);
        Pane list = card.Scroll(146f, 45f, 203f, 160f, rows.Count * 33f, "wild_realms");
        for (int i = 0; i < rows.Count; i++)
        {
            (Sprite icon, string name, int zones, Color32 color, UnityAction open) = rows[i];
            list.Fill(0f, i * 33f + 2f, 4f, 28f, color);
            list.Line(10f, i * 33f, list.W - 10f, icon, name, $"{Share(zones):P0}", null, $"{name} {Zones(zones)}", open);
        }
    }

    // 地力：军队在各块怎么走(有路、小径、丘陵、游牧能走、过不去)各占多少；雨林、大泽开发到哪；永久中立
    private void DrawGround(Pane card, WildRegion region)
    {
        int lines = Mathf.Max(1, _passages.Count) + (_developing > 0 ? 3 : 0);
        Pane list = card.Scroll(11f, 45f, 338f, 172f, lines * 30f, "wild_ground");
        float at = 0f;
        if (_passages.Count == 0)
        {
            list.Line(0f, at, list.W, "road_connect", LM.Get("wild_tooltip_passage"), LM.Get("wild_window_passage_open"), ShellColors.Green);
            at += 30f;
        }
        foreach ((string key, int zones) in _passages)
        {
            list.Meter(0f, at, list.W, "road_connect", LM.Get(key), Share(zones), ShellColors.Gold, $"{Share(zones):P0}", 150f, 44f, $"{LM.Get(key)} {Zones(zones)}");
            at += 30f;
        }
        if (_developing > 0)
        {
            float average = _devSum / _developing;
            list.Meter(0f, at, list.W, "farmland", LM.Get("wild_window_dev_average"), average / 100f, ShellColors.Green, $"{Mathf.FloorToInt(average)}%", 150f, 44f);
            list.Meter(0f, at + 30f, list.W, "axe", LM.Get("wild_window_dev_passable"), _passable / (float)_developing, ShellColors.Orange, _passable.ToString(), 150f, 44f);
            list.Meter(0f, at + 60f, list.W, "wheat", LM.Get("wild_window_dev_done"), _developed / (float)_developing, ShellColors.Gold, _developed.ToString(), 150f, 44f);
        }
        bool all = _zones > 0 && _neutral >= _zones;
        card.Button(LM.Get(all ? "wild_window_neutral_off" : "wild_window_neutral_on"), 11f, 226f, 338f, 36f, () =>
        {
            WildernessSystem.SetNeutral(region, !all);
            RealmMiniMap.Invalidate();
            Refresh();
        }, all);
    }

    // 辖属城池：行政上各块跟着哪座城(城归谁，它辖下的无人区就归谁，见 WildernessSystem.OriginOf)；点开城
    private void DrawCities(Pane card)
    {
        if (_cities.Count == 0)
        {
            card.Empty("city", LM.Get("label_none"));
            return;
        }
        const float step = 42f;
        Pane list = card.Scroll(11f, 45f, 471f, card.H - 54f, (_cities.Count + 1) / 2 * step, "wild_cities");
        float wide = (list.W - 8f) / 2f;
        for (int i = 0; i < _cities.Count; i++)
        {
            (City city, int zones) = _cities[i];
            Pane cell = list.Cell(i % 2 * (wide + 8f), i / 2 * step, wide, step - 5f);
            cell.Flag(city.kingdom, 6f, 5f, 36f);
            cell.Text(city.GetCityName(), 49f, 0f, wide - 120f, step - 5f);
            cell.Text(Zones(zones), wide - 74f, 0f, 66f, step - 5f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, wide, step - 5f, () => CityOverviewWindow.Open(city), city.GetCityName(), city.kingdom?.GetKingdomName());
        }
    }

    // 法理：挂了哪几个法理、各几块、法理归谁；没挂法理的块数单列
    private void DrawTitles(Pane card)
    {
        const float step = 42f;
        int rows = _titles.Count + (_untitled > 0 ? 1 : 0);
        if (rows == 0)
        {
            card.Empty("title", LM.Get("wild_tooltip_title_none"));
            return;
        }
        Pane list = card.Scroll(11f, 45f, 471f, card.H - 54f, rows * step, "wild_titles");
        for (int i = 0; i < _titles.Count; i++)
        {
            (KingdomTitle title, int zones) = _titles[i];
            Kingdom holder = TitleHolder(title);
            Pane cell = list.Cell(0f, i * step, list.W, step - 5f);
            if (holder != null) cell.Flag(holder, 6f, 5f, 36f);
            else cell.Icon("title", 10f, 4f, 28f, true);
            cell.Text(title.data?.name ?? "?", 49f, 0f, 160f, step - 5f);
            cell.Text(holder?.GetKingdomName() ?? LM.Get("wild_tooltip_holder_none"), 214f, 0f, list.W - 290f, step - 5f, holder != null ? ShellColors.Gold : ShellColors.Muted, 14f);
            cell.Text(Zones(zones), list.W - 74f, 0f, 66f, step - 5f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, list.W, step - 5f, () =>
            {
                EmpireCraft.Scripts.GameLibrary.EmpireCraftMetaTypeLibrary.selected_kingdomTitle = title;
                ScrollWindow.showWindow(nameof(KingdomTitleWindow));
            });
        }
        if (_untitled <= 0) return;
        Pane rest = list.Cell(0f, _titles.Count * step, list.W, step - 5f);
        rest.Text(LM.Get("wild_tooltip_title_none"), 49f, 0f, 200f, step - 5f, ShellColors.Muted);
        rest.Text(Zones(_untitled), list.W - 74f, 0f, 66f, step - 5f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
    }

    // 法理归谁：这一片里挂这个法理的随便哪块问一次(同一法理各块一样，见 WildernessSystem.HolderOf)
    private Kingdom TitleHolder(KingdomTitle title)
    {
        ZoneCalculator calc = World.world?.zone_calculator;
        if (calc == null || _region == null) return null;
        foreach (int id in _region.Zones)
        {
            TileZone zone = calc.getZoneByID(id);
            if (zone != null && WildernessSystem.TitleOf(zone) == title) return WildernessSystem.HolderOf(zone);
        }
        return null;
    }

    // 名册：类型筛选(只列这张图上有的类型) → 各片按大小排 → 翻页
    private void DrawList(Pane page)
    {
        List<WildRegion> all = WildernessSystem.Regions.Where(region => region != null && region.Kind != WildKind.None).ToList();
        if (all.Count == 0)
        {
            page.Empty("peaks", LM.Get("wild_window_list_empty"));
            page.Text(LM.Get("wild_window_list_empty_hint"), 200f, page.H / 2f + 46f, page.W - 400f, 60f, ShellColors.Muted, 14f, TextAnchor.UpperCenter, true);
            return;
        }
        var chips = new List<(string, bool, UnityAction)> { (LM.Get("wild_window_all"), _kind == WildKind.None, () => SetKind(WildKind.None)) };
        foreach (WildKind kind in all.Select(region => region.Kind).Distinct().OrderBy(kind => (int)kind))
            chips.Add((KindName(kind), _kind == kind, () => SetKind(kind)));
        List<WildRegion> listed = all.Where(region => _kind == WildKind.None || region.Kind == _kind)
            .OrderByDescending(region => region.Zones.Count).ThenBy(region => region.Id).ToList();
        float top = RealmShell.Head(page, chips.ToArray(), ("list", string.Format(LM.Get("wild_window_list_count"), listed.Count), ShellColors.Text, null));
        int pages = Mathf.Max(1, (listed.Count + ListPageSize - 1) / ListPageSize);
        _listPage = Mathf.Clamp(_listPage, 0, pages - 1);
        Pane card = page.WholeCard(0f, top, 998f, 722f - top, LM.Get("wild_window_tab_list"), "list", null);
        card.Pager(987f, 8f, _listPage, pages, to =>
        {
            _listPage = to;
            Refresh();
        });
        const float wide = (976f - 16f) / 3f, step = 63f;
        for (int i = 0; i < ListPageSize && _listPage * ListPageSize + i < listed.Count; i++)
        {
            WildRegion region = listed[_listPage * ListPageSize + i];
            bool on = region.Id == _regionId;
            Pane cell = card.Cell(11f + i % 3 * (wide + 8f), 45f + i / 3 * step, wide, step - 6f, on);
            cell.Fill(2f, 2f, 5f, step - 10f, WildernessOverlay.ColorOf(region));
            cell.Picture(KindIcon(region.Kind), 14f, 11f, 34f, 34f);
            cell.Text(WildernessSystem.DisplayName(region), 57f, 8f, wide - 130f, 21f, on ? ShellColors.Gold : ShellColors.Text);
            cell.Text($"{KindName(region.Kind)} · {OwnerSummary(region)}", 57f, 29f, wide - 130f, 20f, ShellColors.Muted, 14f);
            cell.Text(Zones(region.Zones.Count), wide - 76f, 0f, 68f, step - 6f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, wide, step - 6f, () => Pick(region));
        }
    }

    private void SetKind(WildKind kind)
    {
        _kind = kind;
        _listPage = 0;
        Refresh();
    }

    // ───────── 文字 ─────────
    private static string KindName(WildKind kind) => WildernessNaming.KindName(kind) ?? "";

    private float Share(int zones) => _zones <= 0 ? 0f : (float)zones / _zones;

    private static string Zones(int zones) => string.Format(LM.Get("wild_tooltip_zones_value"), zones);

    private static string Area(int zones) =>
        string.Format(LM.Get("wild_window_area_value"), UIHelper.ShortCount(zones * WorldMapScale.ZoneKm * WorldMapScale.ZoneKm));

    // 名字怎么来的：改过的、按哪个文化起的、附近还没有文明只标类型的
    private static string NamingNote(WildRegion region)
    {
        if (region.CustomName) return LM.Get("wild_window_named_custom");
        if (string.IsNullOrEmpty(region.Name)) return LM.Get("wild_window_named_none");
        if (string.IsNullOrEmpty(region.Culture)) return LM.Get("wild_window_named_auto");
        string culture = OnomasticsRule.ALL_CULTURE_TRANSLATE.ContainsKey(region.Culture) ? region.Culture.GetCultureTranslate() : region.Culture;
        return string.Format(LM.Get("wild_window_named_culture"), culture);
    }

    // 本片归属一句话：一国写国名，几国写"某国等 N 国"，没有国家的写永久中立或无主
    private string OwnerSummary() => Summary(_realms.Select(pair => pair.kingdom).ToList(), _neutral > 0 && _neutral >= _zones);

    private static string OwnerSummary(WildRegion region)
    {
        ZoneCalculator calc = World.world?.zone_calculator;
        if (calc == null) return "";
        var counts = new Dictionary<Kingdom, int>();
        int neutral = 0, zones = 0;
        foreach (int id in region.Zones)
        {
            TileZone zone = calc.getZoneByID(id);
            if (zone == null) continue;
            zones++;
            if (WildernessSystem.IsNeutral(zone)) neutral++;
            else if (WildernessSystem.OwnerOf(zone) is Kingdom owner && Alive(owner)) Add(counts, owner);
        }
        return Summary(counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.id).Select(pair => pair.Key).ToList(),
            zones > 0 && neutral >= zones);
    }

    private static string Summary(List<Kingdom> realms, bool neutral)
    {
        if (realms.Count == 0) return LM.Get(neutral ? "wild_tooltip_neutral" : "wild_window_unowned");
        if (realms.Count == 1) return realms[0].GetKingdomName();
        return string.Format(LM.Get("wild_window_realms_more"), realms[0].GetKingdomName(), realms.Count);
    }
}
