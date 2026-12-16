using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 城市窗口的营建(建筑 / 城貌 / 规划)、村镇、地名三页。村镇、厂区选中那一处的卡见 SettlementWindow、FactoryWindow
public partial class CityOverviewWindow
{
    // ───────── 营建 ─────────
    private void DrawBuild(Pane page, City city)
    {
        _tab = Mathf.Clamp(_tab, 0, 1);
        float top = Head(page, city, new (string, bool, UnityAction)[]
        {
            (LM.Get("cityw_build_works"), _tab == 0, () => Turn(Build)),
            (LM.Get("city_style_window_styles"), _tab == 1, () => Turn(Build, 1)),
            (LM.Get("city_plan_ui_row_plan"), false, () =>
            {
                if (PureMapMode.Enabled) OpenPlan(city);
                else Say(LM.Get("city_plan_need_pure_map"));
            })
        });
        if (_tab == 1) DrawStyles(page, city, top);
        else DrawWorks(page, city, top);
    }

    private void DrawWorks(Pane page, City city, float top)
    {
        bool editable = CityPlanEditing.Editable(city, out string reason);
        (bool walls, bool moat, bool axis, int _, int _, int palaceZone, int _) = CityPlanEditing.State(city);
        (int zones, int slots, int houses, int housesMax) = editable ? CityPlanEditing.Capacity(city)
            : (city.zones?.Count ?? 0, 0, city.countBuildingsType("type_house", false), city.status?.houses_max ?? 0);
        List<RuralSettlement> rural = RuralSettlementSystem.InCity(city);
        int forts = rural.Count(site => site.fort), towns = rural.Count(site => !site.fort && site.town), villages = rural.Count - forts - towns;
        List<FactorySite> works = FactorySystem.InCity(city);
        int plants = works.Sum(site => site.units.Count), room = works.Sum(site => FactorySystem.Capacity(site.size));
        int ruins = CityConstructionSystem.CountRuins(city);
        int cleared = CityConstructionSystem.LastRuinsCleared.TryGetValue(city, out int last) ? last : 0;

        Pane card = page.WholeCard(0f, top, 626f, 684f, LM.Get("cityw_build_works"), "wall");
        const float wide = (604f - 3f * 8f) / 4f, tall = 156f;
        int index = 0;
        Pane Cell()
        {
            Pane cell = card.Cell(11f + index % 4 * (wide + 8f), 45f + index / 4 * (tall + 8f), wide, tall);
            index++;
            return cell;
        }
        void Switch(string icon, string key, bool on, Func<City, string> flip)
        {
            Pane cell = Cell();
            cell.Icon(icon, (wide - 56f) / 2f, 14f, 56f, !on);
            cell.Text(LM.Get(key), 4f, 76f, wide - 8f, 22f, on ? ShellColors.Text : ShellColors.Locked, 16f, TextAnchor.MiddleCenter);
            cell.Toggle((wide - 44f) / 2f, 110f, on, editable ? () =>
            {
                Say(flip(city));
                Refresh();
            } : null, LM.Get(key), editable ? "" : reason);
        }
        void Amount(string icon, string label, string value, float share, UnityAction action, string tip = "")
        {
            Pane cell = Cell();
            cell.Icon(icon, (wide - 56f) / 2f, 14f, 56f);
            cell.Text(label, 4f, 76f, wide - 8f, 22f, ShellColors.Text, 16f, TextAnchor.MiddleCenter);
            if (share >= 0f) cell.Bar(14f, 106f, wide - 28f, 10f, (share, ShellColors.Gold));
            cell.Text(value, 4f, 122f, wide - 8f, 22f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, wide, tall, action, label, tip);
        }
        UnityAction toSites = () => Turn(Villages);
        Amount("palace", LM.Get("city_plan_part_palace"), LM.Get(palaceZone >= 0 ? "cityw_yes" : "cityw_no"), -1f, () =>
        {
            Say(CityPlacementSystem.BuildPalace(city.getTile()));
            Refresh();
        }, LM.Get("build_palace_description"));
        Switch("wall", "city_plan_part_walls", walls, CityPlanEditing.ToggleWalls);
        Switch("water_wheel", "city_plan_part_moat", moat, CityPlanEditing.ToggleMoat);
        Switch("road_connect", "city_plan_part_axis", axis, CityPlanEditing.ToggleAxis);
        Amount("houses", LM.Get("city_plan_kind_house"), $"{houses} / {housesMax}", housesMax > 0 ? houses / (float)housesMax : 0f, () => Turn(People),
            string.Format(LM.Get("city_window_houses"), houses, housesMax, Mathf.RoundToInt(CityConstructionSystem.Wealth(city) * 100f)));
        Amount("city", LM.Get("city_plan_ui_tool_zone"), slots > 0 ? $"{zones} · {slots}" : zones.ToString(), -1f, editable ? () => OpenPlan(city) : null,
            slots > 0 ? string.Format(LM.Get("city_plan_ui_capacity"), zones, slots, houses, housesMax) : "");
        Amount("bamboo", LM.Get("settlement_kind_village"), villages.ToString(), -1f, toSites);
        Amount("market", LM.Get("settlement_kind_town"), towns.ToString(), -1f, toSites);
        Amount("tower", LM.Get("settlement_kind_fort"), forts.ToString(), -1f, toSites);
        Amount("factory", LM.Get("cityw_factories"), $"{plants} / {room}", room > 0 ? plants / (float)room : 0f, toSites);
        int roads = Roads(city).Count(road => road.link is { grade: > 0 });
        Amount("flag", LM.Get("cityw_roads"), roads.ToString(), -1f, null);
        Amount("broken_chain", LM.Get("city_ruins"), ruins.ToString(), -1f, null, string.Format(LM.Get("city_ruins_format"), ruins, cleared));

        float wealth = CityConstructionSystem.Wealth(city);
        // 富庶度能拉：点在哪就定到哪(5% 一档)；拉过的多一个「×」，点了回到城市自身的
        float bonus = CityConstructionSystem.WealthBonus(city);
        card.Icon("ingots", 11f, 544f);
        card.Text(LM.Get("cityw_wealth"), 44f, 544f, 56f, 28f, ShellColors.Text, 15f);
        card.Hit(11f, 544f, 89f, 28f, null, LM.Get("cityw_wealth"), string.Format(LM.Get("cityw_wealth_tip"),
            $"{CityConstructionSystem.WealthBreakdown(city).Own:P0}"));
        card.Slider(104f, 547f, 420f, wealth, 20, share =>
        {
            CityConstructionSystem.SetWealth(city, share);
            Refresh();
        });
        card.Text($"{wealth:P0}", 528f, 544f, 54f, 28f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
        if (Mathf.Abs(bonus) > 0.001f)
            card.Square(589f, 545f, "×", () =>
            {
                CityConstructionSystem.ResetWealth(city);
                Refresh();
            }, LM.Get("cityw_wealth_reset"));
        if (editable) card.Text(CityPlanEditing.Summary(city), 11f, 580f, 604f, 40f, ShellColors.Muted, 15f, TextAnchor.UpperLeft, true);
        const float half = (604f - 8f) / 2f;
        card.Button(LM.Get("city_flourish"), 11f, 632f, half, 38f, () =>
        {
            (int built, int upgraded) = CityConstructionSystem.Flourish(city);
            Say(built + upgraded == 0 ? LM.Get("city_flourish_full") : string.Format(LM.Get("city_flourish_done"), built, upgraded));
            Refresh();
        }, false, true, LM.Get("city_flourish"), LM.Get("cityw_flourish_tip"));
        card.Button(LM.Get("city_plan_ui_open"), 19f + half, 632f, half, 38f, () => OpenPlan(city), true, editable, LM.Get("city_plan_ui_open"), reason ?? "");

        DrawRoads(page.WholeCard(638f, top, 360f, 366f, LM.Get("cityw_roads"), "road_connect"), city);

        Pane look = page.WholeCard(638f, top + 378f, 360f, 306f, LM.Get("city_style_window_styles"), "brush");
        string option = StyleNow(city);
        const float cellWide = (338f - 16f) / 3f, cellTall = 120f;
        string[] shown = new[] { option }.Concat(CityStyleSystem.ManualStyles.Where(style => style != option)).Where(style => !string.IsNullOrEmpty(style)).Take(5).ToArray();
        for (int i = 0; i < shown.Length; i++)
        {
            string style = shown[i];
            look.Tile(11f + i % 3 * (cellWide + 8f), 45f + i / 3 * (cellTall + 8f), cellWide, cellTall, StyleIcon(style), CityStyleSystem.StyleName(style), null, null,
                style == option, true, () => ChangeStyle(city, style));
        }
        look.Tile(11f + 2f * (cellWide + 8f), 45f + cellTall + 8f, cellWide, cellTall, "list", LM.Get("cityw_more"), null, null, false, true, () => Turn(Build, 1));
    }

    // 官道：通着的和规划得出的邻城
    private static List<(City other, RoadLink link, bool planned)> Roads(City city)
    {
        long id = city.data.id;
        var found = new Dictionary<long, (RoadLink link, bool planned)>();
        foreach (KeyValuePair<(long, long), RoadLink> pair in RoadBuildingSystem.All)
            if (pair.Key.Item1 == id || pair.Key.Item2 == id) found[pair.Key.Item1 == id ? pair.Key.Item2 : pair.Key.Item1] = (pair.Value, false);
        foreach ((long, long) key in RoadNetwork.Plans.Keys)
        {
            if (key.Item1 != id && key.Item2 != id) continue;
            long other = key.Item1 == id ? key.Item2 : key.Item1;
            found.TryGetValue(other, out (RoadLink link, bool planned) old);
            found[other] = (old.link, true);
        }
        return found.Select(pair => (other: World.world.cities.get(pair.Key), pair.Value.link, pair.Value.planned))
            .Where(road => road.other?.data != null && !road.other.isRekt())
            .OrderByDescending(road => road.link?.grade ?? 0).ThenBy(road => road.other.kingdom == city.kingdom ? 0 : 1).ToList();
    }

    private void DrawRoads(Pane card, City city)
    {
        List<(City other, RoadLink link, bool planned)> roads = Roads(city);
        if (roads.Count == 0)
        {
            card.Empty("road_connect", LM.Get("cityw_no_roads"));
            return;
        }
        const float step = 50f;
        Pane list = card.Scroll(11f, 45f, 338f, card.H - 54f, roads.Count * step, "city_roads");
        for (int i = 0; i < roads.Count; i++)
        {
            (City other, RoadLink link, bool planned) = roads[i];
            Pane row = list.Cell(0f, i * step, list.W, step - 5f);
            int grade = link?.grade ?? 0;
            row.Flag(other.kingdom, 6f, 9f, 34f);
            row.Text(other.name, 47f, 3f, list.W - 175f, 20f, ShellColors.Text, 15f);
            row.Text(link is { building: > 0 } ? string.Format(LM.Get("cityw_road_building"), GradeName(link.building)) : GradeName(grade), 47f, 22f, list.W - 175f, 18f,
                grade > 0 ? ShellColors.Gold : ShellColors.Muted, 13f);
            if (grade > 0) row.Bar(list.W - 124f, 30f, 46f, 8f, (link.condition, link.condition >= 0.6f ? ShellColors.Green : ShellColors.Orange));
            if (grade > 0) row.Text($"{link.condition:P0}", list.W - 124f, 6f, 46f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            bool worn = grade > 0 && link.condition < 0.995f;
            row.Hit(0f, 0f, list.W - 130f, step - 5f, () => Visit(other), other.name, other.kingdom?.GetKingdomName() ?? "");
            row.Button(LM.Get(worn ? "cityw_road_mend" : "cityw_road_extend"), list.W - 70f, 7f, 64f, 31f, () =>
            {
                if (worn)
                {
                    link.condition = 1f;
                    RoadNetwork.MarkDirty();
                }
                else Connect(city, other);
                Refresh();
            }, true, worn || planned, LM.Get(worn ? "cityw_road_mend" : "cityw_road_extend"), LM.Get(worn ? "cityw_road_mend_tip" : "cityw_road_extend_tip"), 14f);
        }
    }

    // 立即修通(加修)到邻城的干道，等级按两头科技
    private static void Connect(City city, City other)
    {
        int length = RoadBuildingSystem.ConnectByPower(city, other, out int built);
        Say(length < 0 ? string.Format(LM.Get("road_connect_none"), city.name, other.name)
            : built == 0 ? string.Format(LM.Get("road_connect_already"), city.name, other.name)
            : string.Format(LM.Get("road_connect_done"), city.name, other.name, built, length));
    }

    private static string GradeName(int grade) => LM.Get("cityw_road_" + Mathf.Clamp(grade, 0, RoadBuildingSystem.MaxGrade));

    // ── 城貌
    private static string StyleNow(City city) =>
        CityStyleSystem.OptionOf(city, PureMapMode.Enabled && CityStyleSystem.Established(city) == "nomad" && PureMapPatch.WinterCamp(city));

    internal static Sprite StyleIcon(string style) => style switch
    {
        "" => ShellArt.Icon("city"),
        RuralSettlementSystem.YurtStyle => CultureIcons.Get("Youmu"),
        "nomad" or CityStyleSystem.WinterCamp => CultureIcons.Get("Youmu"),
        "persia" => CultureIcons.Get("Persepolis"),
        "woodland" => CultureIcons.Get("Ojibwe"),
        _ => CultureIcons.Get(char.ToUpperInvariant(style[0]) + style.Substring(1))
    };

    private void ChangeStyle(City city, string style)
    {
        CityStyleSystem.SetByHand(city, style);
        Refresh();
    }

    private void DrawStyles(Pane page, City city, float top)
    {
        string option = StyleNow(city), family = CityStyleSystem.Established(city);
        (string target, float progress) = CityStyleSystem.Rebuild(city);
        bool byHand = city.GetOrCreate().map_style_by_hand;
        Pane now = page.WholeCard(0f, top, 300f, 684f, LM.Get("city_style_window_styles"), "brush", null, true);
        now.Picture(StyleIcon(option), 94f, 60f, 112f, 112f);
        now.Text(CityStyleSystem.StyleName(option), 11f, 182f, 278f, 28f, ShellColors.Gold, 20f, TextAnchor.MiddleCenter);
        now.Text(LM.Get(byHand ? "cityw_style_hand" : "cityw_style_culture"), 11f, 212f, 278f, 24f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        now.Line(11f, 256f, 278f, "calligraphy", LM.Get("cityw_style_of_culture"), CityStyleSystem.StyleName(CityStyleSystem.CurrentFamily(city)));
        if (target != null)
            now.Meter(11f, 290f, 278f, "axe", CityStyleSystem.StyleName(target), progress, ShellColors.Orange, $"{progress:P0}", 80f, 48f,
                string.Format(LM.Get("city_style_rebuilding"), CityStyleSystem.StyleName(target), Mathf.RoundToInt(progress * 100f)));
        string effect = family switch { "nomad" => "city_style_effect_nomad", "woodland" => "city_style_effect_dirt_road", _ => "city_style_effect_none" };
        now.Text(LM.Get(effect), 11f, 334f, 278f, 90f, ShellColors.Text, 15f, TextAnchor.UpperLeft, true);
        if (!PureMapMode.Enabled) now.Text(LM.Get("city_style_need_pure_map"), 11f, 430f, 278f, 60f, ShellColors.Orange, 15f, TextAnchor.UpperLeft, true);
        now.Button(LM.Get("city_style_follow"), 11f, 632f, 278f, 38f, () =>
        {
            CityStyleSystem.FollowCulture(city);
            Refresh();
        }, true, byHand, LM.Get("city_style_follow"), LM.Get("city_style_window_hint"));

        string[] styles = CityStyleSystem.ManualStyles;
        const int columns = 4;
        Pane all = page.WholeCard(312f, top, 686f, 684f, LM.Get("cityw_style_choose"), "banners");
        int rows = (styles.Length + columns - 1) / columns;
        float wide = (664f - (columns - 1) * 8f) / columns, tall = (630f - (rows - 1) * 8f) / rows;
        for (int i = 0; i < styles.Length; i++)
        {
            string style = styles[i];
            all.Tile(11f + i % columns * (wide + 8f), 45f + i / columns * (tall + 8f), wide, tall, StyleIcon(style), CityStyleSystem.StyleName(style), null, null,
                style == option, true, () => ChangeStyle(city, style), null, 84f);
        }
    }

    // ───────── 村镇 ─────────
    private void Pick(string site)
    {
        _site = site;
        FactoryWindow.Adding = false;
        if (_page == Villages)
        {
            Refresh();
            return;
        }
        _page = Villages;
        _tab = _turn = 0;
        Refresh();
    }

    private static int SiteId(string site, char kind) => site is { Length: > 1 } && site[0] == kind && int.TryParse(site.Substring(1), out int id) ? id : -1;

    private static Sprite SiteIcon(RuralSettlement site) => ShellArt.Icon(site.fort ? "tower" : !site.town ? "houses" : site.walled ? "wall" : "market");

    private static Sprite SiteIcon(FactorySite site) =>
        site.units.OrderByDescending(FactorySystem.ValueOf).FirstOrDefault() is { } unit && FactoryWindow.IconOf(unit.type) is { } icon && icon != null
            ? icon : ShellArt.Icon("factory");

    private void DrawVillages(Pane page, City city)
    {
        if (city == null)
        {
            DrawSite(page, 299f, 38f, null);
            return;
        }
        float top = Head(page, city);
        List<RuralSettlement> rural = RuralSettlementSystem.InCity(city).OrderByDescending(site => site.fort ? -1 : RuralSettlementSystem.Tier(site)).ToList();
        List<FactorySite> works = FactorySystem.InCity(city);
        if (_site == null || SiteId(_site, 's') is var s and >= 0 && RuralSettlementSystem.ById(s) == null ||
            SiteId(_site, 'f') is var f and >= 0 && FactorySystem.ById(f) == null)
            _site = rural.Count > 0 ? "s" + rural[0].id : works.Count > 0 ? "f" + works[0].id : null;

        var marks = new List<LandMark>();
        foreach (RuralSettlement site in rural)
        {
            string key = "s" + site.id;
            marks.Add(new LandMark
            {
                X = site.x, Y = site.y, Icon = SiteIcon(site), On = _site == key, Pick = () => Pick(key),
                Tell = $"{RuralSettlementSystem.Label(site)} · {RuralSettlementSystem.TierName(site)}"
            });
        }
        foreach (FactorySite site in works)
        {
            string key = "f" + site.id;
            marks.Add(new LandMark
            {
                X = site.x, Y = site.y, Icon = SiteIcon(site), On = _site == key, Pick = () => Pick(key),
                Tell = $"{FactorySystem.Label(site)} · {LM.Get("factory_size_" + site.size)}"
            });
        }
        if (city.getTile() is { } seat) marks.Add(new LandMark { X = seat.x, Y = seat.y, Icon = ShellArt.Icon("city"), Tell = city.name });
        Pane map = page.WholeCard(0f, top, 586f, 438f, LM.Get("cityw_reach"), "city");
        LandMap.Town(map, 11f, 45f, 564f, 384f, "city_reach", city, LM.Get("mini_map_zoom_hint"), marks, Visit);

        DrawSite(page, 598f, top, city);

        float low = top + 450f, tall = 722f - low;
        Pane all = page.WholeCard(0f, low, 998f, tall, LM.Get("cityw_everywhere"), "list", null);
        int count = rural.Count + works.Count;
        if (count == 0)
        {
            all.Empty("houses", LM.Get(PureMapMode.Enabled ? "city_window_trades_none" : "settlement_need_pure_map"));
            return;
        }
        const int perPage = 9;
        int pages = (count + perPage - 1) / perPage;
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        all.Pager(987f, 8f, _turn, pages, to => { _turn = to; Refresh(); });
        const float wide = (976f - 16f) / 3f, step = 59f;
        for (int i = 0; i < perPage && _turn * perPage + i < count; i++)
        {
            int at = _turn * perPage + i;
            string key, name, kind, amount;
            Sprite icon;
            bool ruined = false;
            if (at < rural.Count)
            {
                RuralSettlement site = rural[at];
                int trade = LivelihoodSystem.Of(site);
                ruined = site.ruined_at >= 0d;
                (key, name, icon) = ("s" + site.id, RuralSettlementSystem.Label(site), SiteIcon(site));
                kind = RuralSettlementSystem.TierName(site) + (trade >= 0 ? " · " + LivelihoodSystem.Name(trade) : "");
                amount = site.fort ? $"+{(RuralSettlementSystem.Tier(site) + 1) * 30}%" : Count(RuralSettlementSystem.PeopleOf(site, city));
            }
            else
            {
                FactorySite site = works[at - rural.Count];
                (key, name, icon) = ("f" + site.id, FactorySystem.Label(site), SiteIcon(site));
                kind = $"{LM.Get("factory_size_" + site.size)} · {LM.Get(site.state ? "enterprise_state" : "enterprise_private")}";
                amount = Money(site.units.Sum(FactorySystem.ValueOf));
            }
            Pane cell = all.Cell(11f + i % 3 * (wide + 8f), 45f + i / 3 * (step + 2f), wide, step, _site == key);
            cell.Picture(icon, 9f, 9f, 42f, 42f, ruined);
            cell.Text(name, 60f, 9f, wide - 150f, 21f, _site == key ? ShellColors.Gold : ShellColors.Text, 16f);
            cell.Text(kind, 60f, 30f, wide - 130f, 20f, ShellColors.Muted, 14f);
            cell.Text(ruined ? LM.Get("city_ruins") : amount, wide - 92f, 0f, 84f, step, ruined ? ShellColors.Orange : ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, wide, step, () => Pick(key));
        }
    }

    private void DrawSite(Pane page, float x, float y, City city)
    {
        Pane card = page.WholeCard(x, y, 400f, 438f, null, (string)null, null, true);
        if (RuralSettlementSystem.ById(SiteId(_site, 's')) is { } rural) SettlementWindow.Draw(card, rural, Refresh);
        else if (FactorySystem.ById(SiteId(_site, 'f')) is { } works) FactoryWindow.Draw(card, works, Refresh);
        else card.Empty("houses", LM.Get(_site == null ? "cityw_pick_site" : _site[0] == 'f' ? "factory_none" : "settlement_none"));
    }

    // ───────── 地名 ─────────
    private void DrawNames(Pane page, City city)
    {
        float top = Head(page, city);
        Dictionary<string, string> history = city.GetOrCreate().name_history;
        string main = CultureService.GetMainCulture(city);
        bool mainValid = CultureService.IsValidCulture(main);
        // 主流文化还没有记录的，先把现名记下，文化来回切换时才找得回来
        if (mainValid && (history == null || !history.ContainsKey(main)) && !string.IsNullOrWhiteSpace(city.data.name))
        {
            CultureService.RecordCityCulturalName(city, main, city.data.name);
            history = city.GetOrCreate().name_history;
        }

        // 曾用名：后改的在前，现名描金、可改
        Pane past = page.WholeCard(0f, top, 650f, 362f, LM.Get("cityw_past_names"), "tablet");
        List<NameEntry> names = city.data.past_names == null ? new List<NameEntry>() : city.data.past_names.AsEnumerable().Reverse().ToList();
        if (names.Count > 0 && names[0].name == city.data.name) names.RemoveAt(0);
        Pane own = past.Cell(11f, 45f, 628f, 54f, true);
        own.Icon("tablet", 12f, 13f);
        own.Input(50f, 12f, 260f, 30f, city.data.name, null, text =>
        {
            Rename(city, text);
            Refresh();
        });
        own.Text(LM.Get("cityw_name_now"), 324f, 0f, 120f, 54f, ShellColors.Gold, 15f);
        own.Text(mainValid ? main.GetCultureTranslate() : "", 440f, 0f, 178f, 54f, ShellColors.Muted, 15f, TextAnchor.MiddleRight);
        Pane list = past.Scroll(11f, 105f, 628f, 248f, names.Count * 46f, "city_names");
        if (names.Count == 0) list.Text(LM.Get("cityw_never_renamed"), 0f, 0f, list.W, 80f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        for (int i = 0; i < names.Count; i++)
        {
            NameEntry entry = names[i];
            Pane row = list.Cell(0f, i * 46f, list.W, 41f);
            row.Icon("tablet", 12f, 6f, 28f, true);
            row.Text(entry.name, 50f, 0f, 250f, 41f);
            row.Text(entry.custom ? LM.Get("wild_window_named_custom") : "", 310f, 0f, 110f, 41f, ShellColors.Muted, 14f);
            row.Text(Date.getDate(entry.timestamp), list.W - 226f, 0f, 120f, 41f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Button(LM.Get("cityw_use_name"), list.W - 96f, 5f, 90f, 31f, () =>
            {
                Rename(city, entry.name);
                Refresh();
            }, true, true, null, null, 14f);
        }

        // 历任守臣
        float low = top + 374f;
        Pane rulers = page.WholeCard(0f, low, 650f, 722f - low, LM.Get("cityw_past_rulers"), "diet");
        List<LeaderEntry> leaders = city.data.past_rulers == null ? new List<LeaderEntry>() : city.data.past_rulers.AsEnumerable().Reverse().ToList();
        if (leaders.Count == 0) rulers.Empty("diet", LM.Get("label_none"));
        else
        {
            const float step = 58f, wide = 303f;
            Pane people = rulers.Scroll(11f, 45f, 628f, rulers.H - 54f, (leaders.Count + 1) / 2 * step, "city_rulers");
            for (int i = 0; i < leaders.Count; i++)
            {
                LeaderEntry entry = leaders[i];
                PersonView person = PersonView.Of(entry.id, -1L);
                bool serving = i == 0 && entry.timestamp_end < entry.timestamp_ago;
                string end = serving ? LM.Get("cityw_until_now") : Date.getDate(entry.timestamp_end);
                people.Person(i % 2 * (wide + 6f), i / 2 * step, wide, step - 5f, person, entry.name, $"{Date.getDate(entry.timestamp_ago)} - {end}", null, serving,
                    null, city.kingdom);
            }
        }

        // 各文化的叫法：改主流文化的，城名跟着改；没成主流的先起好名，等成了主流自动用上
        Dictionary<string, float> shares = CultureService.GetCityCultureShares(city) ?? new Dictionary<string, float>();
        List<string> cultures = (history?.Keys ?? Enumerable.Empty<string>()).Concat(shares.Where(pair => pair.Value > 0.01f).Select(pair => pair.Key))
            .Concat(_added).Append(main).Where(CultureService.IsValidCulture).Distinct()
            .OrderByDescending(culture => culture == main).ThenByDescending(culture => shares.TryGetValue(culture, out float share) ? share : 0f)
            .ThenBy(culture => culture.GetCultureTranslate()).ToList();
        Pane calls = page.WholeCard(662f, top, 336f, 684f, LM.Get("cityw_calls"), "calligraphy");
        Pane lines = calls.Scroll(11f, 45f, 314f, 430f, cultures.Count * 60f, "city_calls");
        for (int i = 0; i < cultures.Count; i++)
        {
            string culture = cultures[i];
            bool current = culture == main;
            shares.TryGetValue(culture, out float share);
            string name = history != null && history.TryGetValue(culture, out string historic) ? historic : "";
            Pane row = lines.Cell(0f, i * 60f, lines.W, 55f, current);
            row.Picture(CultureIcons.Get(culture), 8f, 13f, 28f, 28f);
            row.Text(culture.GetCultureTranslate(), 43f, 7f, 78f, 21f, current ? ShellColors.Gold : ShellColors.Text, 15f);
            row.Text($"{share:0.#}%", 43f, 28f, 78f, 18f, ShellColors.Muted, 13f);
            row.Hit(0f, 0f, 120f, 55f, null, culture.GetCultureTranslate(),
                $"{LM.Get("city_name_history_culture_share")} {share:0.#}%" + (current ? "" : "\n" + LM.Get("city_name_history_not_mainstream_culture")));
            row.Input(124f, 12f, lines.W - 124f - 38f, 30f, name, LM.Get("cityw_no_name"), text =>
            {
                if (string.IsNullOrWhiteSpace(text) || text == name) return;
                if (current) Rename(city, text);
                else CultureService.RecordCityCulturalName(city, culture, text.Trim());
                Refresh();
            });
            row.Square(lines.W - 32f, 14f, "×", () =>
            {
                CultureService.RemoveCityCulturalName(city, culture);
                _added.Remove(culture);
                Refresh();
            }, LM.Get("cityw_forget_name"));
        }
        List<string> more = CultureService.CultureKeys.Where(culture => !cultures.Contains(culture)).ToList();
        calls.Text(LM.Get("city_name_history_add_culture"), 11f, 484f, 314f, 24f, ShellColors.Muted, 15f);
        const int perRow = 6;
        const float cell = (300f - (perRow - 1) * 6f) / perRow;
        Pane picks = calls.Scroll(11f, 512f, 314f, 160f, (more.Count + perRow - 1) / perRow * (cell + 6f), "city_calls_more");
        for (int i = 0; i < more.Count; i++)
        {
            string culture = more[i];
            Pane slot = picks.Cell(i % perRow * (cell + 6f), i / perRow * (cell + 6f), cell, cell);
            slot.Picture(CultureIcons.Get(culture), (cell - 28f) / 2f, (cell - 28f) / 2f, 28f, 28f);
            slot.Hit(0f, 0f, cell, cell, () =>
            {
                _added.Add(culture);
                Refresh();
            }, culture.GetCultureTranslate());
        }
    }

    // 改城名：主流文化的叫法跟着记；原版窗口改名时会同步的几处旧账(宗教、文化、氏族、语言、家族、书籍里记的城名)一样同步
    internal static void Rename(City city, string name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name == city.data.name) return;
        string main = CultureService.GetMainCulture(city, false);
        if (CultureService.IsValidCulture(main)) CultureService.RecordCityCulturalName(city, main, name);
        city.setName(name);
        city.data.custom_name = true;
        long id = city.getID();
        foreach (Religion religion in World.world.religions)
            if (!religion.isRekt() && religion.data.creator_city_id == id) religion.data.creator_city_name = name;
        foreach (Culture culture in World.world.cultures)
            if (!culture.isRekt() && culture.data.creator_city_id == id) culture.data.creator_city_name = name;
        foreach (Clan clan in World.world.clans)
            if (!clan.isRekt() && clan.data.founder_city_id == id) clan.data.founder_city_name = name;
        foreach (Language language in World.world.languages)
            if (!language.isRekt() && language.data.creator_city_id == id) language.data.creator_city_name = name;
        foreach (Family family in World.world.families)
            if (!family.isRekt() && family.data.founder_city_id == id) family.data.founder_city_name = name;
        foreach (Book book in World.world.books)
            if (!book.isRekt() && book.data.author_city_id == id) book.data.author_city_name = name;
    }
}
