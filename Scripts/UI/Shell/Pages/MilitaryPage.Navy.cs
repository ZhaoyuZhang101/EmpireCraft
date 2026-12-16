using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 军事页「海军」(见 NavySystem.Orders)：左上海图(港口、各舰队)，右上选中的舰队或新建舰队，底下各舰队一格。
// 调遣、移港都是先点按钮，再在海图上点地方
public sealed partial class MilitaryPage
{
    private enum NavyMode { View, Dispatch, Rehome, Raise }

    private NavyMode _navy;
    private long _fleet = -1L, _port = -1L;
    private int _fleetPage, _orderWar = 4, _orderTransport = 2;

    private void ResetNavy()
    {
        _navy = NavyMode.View;
        _fleet = _port = -1L;
        _fleetPage = 0;
    }

    private static int Ships(FleetData fleet) => fleet.warships + fleet.transports;
    private static int Pending(FleetData fleet) => fleet.pending_warships + fleet.pending_transports;

    private static string PendingText(FleetData fleet) =>
        Pending(fleet) > 0 ? TextOf("navy_pending", Pending(fleet), NavyRules.Config.Months(Pending(fleet))) : null;

    private List<(Kingdom kingdom, FleetData fleet)> Fleets() => _realms.SelectMany(kingdom => NavySystem.Of(kingdom).Select(fleet => (kingdom, fleet)))
        .Where(entry => Ships(entry.fleet) + Pending(entry.fleet) > 0).OrderByDescending(entry => entry.fleet.warships).ThenBy(entry => entry.fleet.id).ToList();

    private (string, string, Color32, string)[] NavyFacts()
    {
        List<(Kingdom kingdom, FleetData fleet)> fleets = Fleets();
        string rules = LM.Get("navy_rules_hint");
        if (_realms.Any(realm => TransmigrantSystem.NavalState(realm) != null)) rules += "\n" + LM.Get("navy_aosong_hint");
        int regions = SeaRegionSystem.All.Count(region => Ours(NavySystem.Controller(region)));
        string reach = _realms.Count > 0 ? Mathf.RoundToInt(StraitReach.Radius(_realms[0])).ToString() : "0";
        return new (string, string, Color32, string)[]
        {
            ("anchor", fleets.Sum(entry => entry.fleet.warships).ToString(), ShellColors.Text, LM.Get("mil_warships")),
            ("sailboat", fleets.Sum(entry => entry.fleet.transports).ToString(), ShellColors.Text, LM.Get("mil_transports")),
            ("flag", regions.ToString(), ShellColors.Gold, LM.Get("mil_sea_regions") + "\n" + rules),
            ("compass", reach, ShellColors.Cyan, LM.Get("mil_sea_reach") + "\n" + rules)
        };
    }

    private void DrawNavy(Pane page, float top)
    {
        const float upper = 408f, left = 626f;
        List<(Kingdom kingdom, FleetData fleet)> fleets = Fleets();
        (Kingdom kingdom, FleetData fleet) chosen = fleets.FirstOrDefault(entry => entry.fleet.id == _fleet);
        if (chosen.fleet == null && fleets.Count > 0)
        {
            chosen = fleets[0];
            if (_navy != NavyMode.Raise) _navy = NavyMode.View;
        }
        _fleet = chosen.fleet?.id ?? -1L;
        if (chosen.fleet == null && _navy != NavyMode.Raise) _navy = NavyMode.View;
        List<City> ports = _realms.SelectMany(NavySystem.Ports).ToList();
        var blocked = new HashSet<City>(ports.Where(NavySystem.IsBlockaded));
        if (_navy == NavyMode.Raise && ports.All(port => port.id != _port))
            _port = ports.OrderBy(port => NavySystem.RaiseBlocker(port.kingdom, port) == null ? 0 : 1).FirstOrDefault()?.id ?? -1L;
        string none = LM.Get(ports.Count == 0 ? "mil_no_ports" : "mil_no_fleets");

        DrawSeaChart(page.Card(0f, top, left, upper, LM.Get("navy_chart"), "anchor", ports.Count.ToString()), fleets, chosen.kingdom, chosen.fleet, blocked);
        float x = left + 8f, width = page.W - x;
        if (_navy == NavyMode.Raise) DrawRaiseFleet(page, x, top, width, upper, ports);
        else if (chosen.fleet == null) page.Card(x, top, width, upper, LM.Get("navy_card_title"), "sailboat").Empty("sailboat", none);
        else DrawChosenFleet(page, x, top, width, upper, chosen.kingdom, chosen.fleet);

        float y = top + upper + 8f;
        Pane card = page.Card(0f, y, page.W, page.H - y, LM.Get("navy_col_fleet"), "sailboat");
        int pages = Mathf.Max(1, Mathf.CeilToInt(fleets.Count / (float)PerPage));
        _fleetPage = Mathf.Clamp(_fleetPage, 0, pages - 1);
        // 标题行右边：新建舰队、翻页
        float right = page.W - 11f;
        right -= page.Pager(right, y + 7f, _fleetPage, pages, turn =>
        {
            _fleetPage = turn;
            _redraw();
        });
        if (pages > 1) right -= 10f;
        if (ports.Count > 0)
        {
            string raise = "+ " + LM.Get("navy_raise_title");
            float wide = Pane.TextWidth(raise, 15f) + 26f;
            page.Button(raise, right - wide, y + 7f, wide, 26f, () => Navy(_navy == NavyMode.Raise ? NavyMode.View : NavyMode.Raise),
                quiet: _navy != NavyMode.Raise, size: 15f);
        }
        if (fleets.Count == 0)
        {
            card.Empty("sailboat", none);
            return;
        }
        float cell = (card.W - 8f * (Columns - 1)) / Columns, tall = (card.H - 8f) / 2f;
        for (int i = 0; i < PerPage && _fleetPage * PerPage + i < fleets.Count; i++)
        {
            (Kingdom kingdom, FleetData fleet) = fleets[_fleetPage * PerPage + i];
            DrawFleet(card, i % Columns * (cell + 8f), i / Columns * (tall + 8f), cell, tall, kingdom, fleet);
        }
    }

    private void Navy(NavyMode mode)
    {
        _navy = mode;
        _redraw();
    }

    private void PickFleet(FleetData fleet)
    {
        _fleet = fleet.id;
        Navy(NavyMode.View);
    }

    // 奉着手令的写手令(where 连同去哪)，还没有船的写在造，其余写朝廷派的差事
    private static string FleetTask(Kingdom kingdom, FleetData fleet, bool where)
    {
        if (Ships(fleet) == 0) return LM.Get("navy_building");
        if (fleet.task == "retreat") return LM.Get("navy_task_retreat");
        NavySystem.Order order = NavySystem.OrderOf(kingdom, fleet, out City city, out _);
        if (order == NavySystem.Order.None) return LM.Get("navy_task_" + fleet.task);
        string text = LM.Get("corps_task_ordered") + LM.Get(order switch
        {
            NavySystem.Order.Guard => "navy_task_guard",
            NavySystem.Order.Blockade => "navy_task_blockade",
            _ => "navy_task_patrol"
        });
        return where && city != null ? text + " · " + city.GetCityName() : text;
    }

    private static Color32 FleetColor(FleetData fleet) => fleet.task switch
    {
        "retreat" => ShellColors.Red,
        "escort" or "blockade" => ShellColors.Orange,
        "patrol" or "guard" => ShellColors.Cyan,
        _ => ShellColors.Muted
    };

    // 海图：标港口(被封锁的画锁)、各舰队；等着点地方时舰队图标不接点，免得挡住港口和海面
    private void DrawSeaChart(Pane card, List<(Kingdom kingdom, FleetData fleet)> fleets, Kingdom realm, FleetData chosen, HashSet<City> blocked)
    {
        bool picking = _navy != NavyMode.View;
        var marks = new List<WarMap.Mark>();
        foreach ((Kingdom kingdom, FleetData fleet) in fleets.Where(entry => Ships(entry.fleet) > 0).OrderBy(entry => entry.fleet == chosen ? 1 : 0))
        {
            TileZone zone = CorpsSystem.ZoneById(fleet.zone_id) ?? SeaRegionSystem.Get(fleet.region_id)?.Center;
            if (!WarMap.TryTile(zone, out Vector2 at)) continue;
            FleetData pick = fleet;
            marks.Add(new WarMap.Mark
            {
                Tile = at, Picture = ShellArt.Icon("sailboat"), Size = fleet == chosen ? 48f : 32f, Action = picking ? null : () => PickFleet(pick),
                Text = picking ? null : NavySystem.Name(fleet) + " · " + fleet.warships + " + " + fleet.transports + " · " + FleetTask(kingdom, fleet, true)
            });
        }
        // 选中的舰队奉着手令：在要去的地方插一面令旗
        City goal = null;
        if (chosen != null && _navy != NavyMode.Raise &&
            NavySystem.OrderOf(realm, chosen, out goal, out SeaRegionSystem.Region water) != NavySystem.Order.None &&
            WarMap.TryTile(goal == null ? CorpsSystem.ZoneById(chosen.order_zone_id) : water.Center, out Vector2 flag))
            marks.Add(new WarMap.Mark
            {
                Tile = flag, Picture = ShellArt.Icon("edict"), Size = 32f, Text = picking ? null : NavySystem.Name(chosen) + " · " + FleetTask(realm, chosen, true)
            });
        City home = chosen == null ? null : NavySystem.Home(chosen);

        // 在等什么就只标什么：调遣标去得了的，移港标本国别的港，新建标自家的港
        Color32? Town(City city)
        {
            if (city.kingdom == null || !NavySystem.IsPort(city)) return null;
            switch (_navy)
            {
                case NavyMode.Dispatch:
                    NavySystem.Order order = NavySystem.Aim(realm, chosen, city, out _);
                    if (order == NavySystem.Order.None) return null;
                    return order == NavySystem.Order.Blockade ? ShellColors.Orange : ShellColors.Cream;
                case NavyMode.Rehome:
                    if (city.kingdom != realm || city == home) return null;
                    return ShellColors.Cream;
                case NavyMode.Raise:
                    if (!Ours(city.kingdom)) return null;
                    return city.id == _port ? ShellColors.Gold : ShellColors.Cream;
                default:
                    if (Ours(city.kingdom)) return ShellColors.Cream;
                    if (Foe(city.kingdom)) return ShellColors.Orange;
                    return null;
            }
        }

        WarMap.Draw(card, 0f, 0f, card.W, card.H, "military_navy", new WarMap.Look
        {
            Focus = _realms, Marks = marks, CityLines = picking, Town = Town,
            Legend = _navy switch
            {
                NavyMode.Dispatch => TextOf("navy_dispatch_hint", NavySystem.Name(chosen)),
                NavyMode.Rehome => TextOf("navy_rehome_hint", NavySystem.Name(chosen)),
                NavyMode.Raise => LM.Get("navy_raise_hint"),
                _ => ""
            },
            TownIcon = city => ShellArt.Icon(blocked.Contains(city) ? "lock" : "anchor"),
            KeyTown = city => city == home || city == goal || _navy == NavyMode.Raise && city.id == _port,
            PickCity = picking ? city => PickPort(realm, chosen, city) : null,
            PickSea = _navy == NavyMode.Dispatch ? zone => PickWater(realm, chosen, zone) : null,
            TellSea = zone => NavySystem.Controller(SeaRegionSystem.Of(zone)) is { } ruler ? LM.Get("navy_tip_control") + " · " + ruler.GetKingdomName() : null,
            Tone = kingdom => Ours(kingdom) ? ShellMap.Tone(kingdom, kingdom == _core) : Foe(kingdom) ? ShellColors.Shade(ShellColors.Against, 0.62f) : (Color32?)null,
            Ring = Ours, Tell = (kingdom, city) => kingdom.GetKingdomName() + (city == null ? "" : " · " + city.GetCityName())
        });
    }

    private void PickPort(Kingdom realm, FleetData fleet, City city)
    {
        if (city?.data == null || city.isRekt()) return;
        if (_navy == NavyMode.Raise)
        {
            if (!Ours(city.kingdom) || !NavySystem.IsPort(city)) return;
            _port = city.id;
            _redraw();
        }
        else if (_navy == NavyMode.Rehome)
        {
            string blocker = NavySystem.Rehome(realm, fleet, city);
            if (blocker != null)
            {
                Say(blocker);
                return;
            }
            WorldTip.showNow(TextOf("navy_rehomed", NavySystem.Name(fleet), city.GetCityName()), false, "top", 3f);
            Navy(NavyMode.View);
        }
        else Sent(realm, fleet, NavySystem.OrderTo(realm, fleet, city));
    }

    private void PickWater(Kingdom realm, FleetData fleet, TileZone zone) => Sent(realm, fleet, NavySystem.OrderTo(fleet, zone));

    private void Sent(Kingdom realm, FleetData fleet, bool done)
    {
        if (!done)
        {
            Say("navy_dispatch_invalid");
            return;
        }
        WorldTip.showNow(NavySystem.Name(fleet) + " · " + FleetTask(realm, fleet, true), false, "top", 3f);
        Navy(NavyMode.View);
    }

    private void DrawChosenFleet(Pane page, float x, float y, float width, float height, Kingdom kingdom, FleetData fleet)
    {
        Pane card = page.Card(x, y, width, height, NavySystem.Name(fleet), "sailboat", FleetTask(kingdom, fleet, false), true);
        card.Fill(0f, 0f, 84f, 84f, ShellColors.Hex(0x17262F));
        card.Outline(0f, 0f, 84f, 84f, ShellColors.Edge);
        card.Icon("sailboat", 14f, 14f, 56f);
        const float left = 98f;
        float room = card.W - left;
        card.Text(LM.Get(NavySystem.TierKey(kingdom)), left, 4f, room, 26f, ShellColors.Text, 18f);
        card.Text(TextOf("navy_tip_capacity", fleet.transports, CorpsSystem.ShortStrength(fleet.transports * NavySystem.ShipCapacity(kingdom))), left, 32f, room, 20f,
            ShellColors.Gold, 14f);
        card.Text(kingdom.GetKingdomName(), left, 54f, room, 20f, ShellColors.Muted, 14f);

        string Count(int afloat, int pending) => pending > 0 ? afloat + " +" + pending : afloat.ToString();
        float at = 98f, most = Mathf.Max(1f, Mathf.Max(fleet.warships + fleet.pending_warships, fleet.transports + fleet.pending_transports));
        card.Meter(0f, at, card.W, "anchor", LM.Get("mil_warships"), fleet.warships / most, ShellArt.Nation(kingdom),
            Count(fleet.warships, fleet.pending_warships), 62f, 62f, PendingText(fleet));
        card.Meter(0f, at += 30f, card.W, "sailboat", LM.Get("mil_transports"), fleet.transports / most, ShellColors.Cyan,
            Count(fleet.transports, fleet.pending_transports), 62f, 62f, PendingText(fleet));
        card.Meter(0f, at += 30f, card.W, "sun", LM.Get("corps_col_org"), fleet.org / 100f, OrgColor(fleet.org), Mathf.RoundToInt(fleet.org).ToString(), 62f, 62f);
        at += 36f;
        City home = NavySystem.Home(fleet);
        card.IconText("city", home?.GetCityName() ?? LM.Get("label_none"), 0f, at, ShellColors.Text, 15f, 120f);
        card.Hit(0f, at, 156f, 28f, home == null ? null : () => OpenCity(home), LM.Get("navy_home"));
        bool ordered = NavySystem.OrderOf(kingdom, fleet, out City goal, out _) != NavySystem.Order.None;
        if (ordered)
        {
            card.IconText("edict", goal?.GetCityName() ?? LM.Get("navy_task_patrol"), 168f, at, ShellColors.Gold, 15f, 130f);
            card.Hit(168f, at, card.W - 168f, 28f, null, FleetTask(kingdom, fleet, true));
        }

        // 底下两排：调遣、移港、并舰、定位 / 分舰、解散、撤令；blocker 是按不了的原因
        const float tall = 34f, gap = 6f;
        float quarter = (card.W - 3f * gap) / 4f, low = card.H - tall * 2f - gap;
        void Put(int slot, string key, UnityAction action, string blocker, string tip, bool lit = false) =>
            card.Button(LM.Get(key), slot % 4 * (quarter + gap), low + slot / 4 * (tall + gap), quarter, tall, action, !lit, blocker == null, LM.Get(key),
                blocker == null ? tip : LM.Get(blocker), 15f);
        string afloat = Ships(fleet) > 0 ? null : "navy_building";
        Put(0, "navy_dispatch", () => Navy(_navy == NavyMode.Dispatch ? NavyMode.View : NavyMode.Dispatch), afloat, LM.Get("navy_dispatch_tip"),
            _navy == NavyMode.Dispatch);
        Put(1, "navy_rehome", () => Navy(_navy == NavyMode.Rehome ? NavyMode.View : NavyMode.Rehome),
            NavySystem.Ports(kingdom).Any(port => port != home) ? null : "navy_rehome_none", LM.Get("navy_rehome_tip"), _navy == NavyMode.Rehome);
        FleetData other = NavySystem.FleetMergeTarget(kingdom, fleet);
        Put(2, "corps_merge", () => Done(NavySystem.MergeFleet(kingdom, fleet)), other == null ? "navy_merge_none" : null,
            other == null ? null : TextOf("navy_merge_tip", NavySystem.Name(other)));
        Put(3, "corps_locate", () =>
        {
            ScrollWindow.hideAllEvent();
            MoveCamera.instance?.focusOn(NavySystem.DrawPosition(fleet, out _));
        }, afloat, LM.Get("navy_locate_tip"));
        Put(4, "navy_split", () =>
        {
            FleetData half = NavySystem.SplitFleet(kingdom, fleet);
            if (half != null) _fleet = half.id;
            Done(half == null ? "mil_failed" : null);
        }, NavySystem.SplitBlocker(kingdom, fleet), LM.Get("navy_split_tip"));
        Put(5, "corps_manual_disband", () => Done(NavySystem.DisbandFleet(kingdom, fleet) ? null : "mil_failed"), NavySystem.DisbandBlocker(fleet),
            LM.Get("navy_disband_tip"));
        Put(6, "mil_recall", () =>
        {
            NavySystem.ClearOrder(fleet);
            Navy(NavyMode.View);
        }, ordered ? null : "navy_recall_none", LM.Get("mil_recall_tip"));
    }

    private void Done(string blocker)
    {
        if (blocker != null) Say(blocker);
        Navy(NavyMode.View);
    }

    // 新建舰队：选港口(清单或海图上点)、定船数、付钱开工
    private void DrawRaiseFleet(Pane page, float x, float y, float width, float height, List<City> ports)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("navy_raise_title"), "sailboat", null, true);
        page.Square(x + width - 37f, y + 8f, "×", () => Navy(NavyMode.View));
        City seat = ports.FirstOrDefault(port => port.id == _port);
        if (seat == null)
        {
            card.Empty("anchor", LM.Get("mil_no_ports"));
            return;
        }
        NavyRules rules = NavyRules.Config;
        const float step = 38f, listed = 114f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, listed, ports.Count * step, "military_raise_fleet");
        // 选中的排最前，其次是能建的
        List<(City port, string stop)> rows = ports.Select(port => (port, stop: NavySystem.RaiseBlocker(port.kingdom, port)))
            .OrderBy(row => row.port.id == _port ? 0 : row.stop == null ? 1 : 2).ToList();
        for (int i = 0; i < rows.Count; i++)
        {
            (City port, string stop) = rows[i];
            bool shut = stop == "navy_raise_blockaded";
            Pane row = list.Cell(0f, i * step, list.W, step - 4f, port.id == _port);
            row.Icon(shut ? "lock" : "anchor", 6f, 3f, dim: stop != null);
            row.Text(port.GetCityName(), 42f, 0f, 120f, row.H, stop == null ? ShellColors.Text : ShellColors.Locked);
            row.Text(shut ? LM.Get("navy_task_blockade") : port.kingdom == _core ? "" : port.kingdom.GetKingdomName(), 164f, 0f, row.W - 172f, row.H,
                shut ? ShellColors.Red : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            long id = port.id;
            row.Hit(0f, 0f, row.W, row.H, () =>
            {
                _port = id;
                _redraw();
            }, port.GetCityName(), stop == null ? null : LM.Get(stop));
        }

        Kingdom realm = seat.kingdom;
        float at = listed + 6f;
        void Count(string icon, string key, int value, int max, Action<int> set)
        {
            void Turn(float left, string mark, int next) => card.Square(left, at + 1f, mark, next < 0 || next > max ? null : () =>
            {
                set(next);
                _redraw();
            });
            card.IconText(icon, LM.Get(key), 0f, at, ShellColors.Text, 16f, 120f);
            Turn(card.W - 112f, "-", value - 1);
            card.Text(value.ToString(), card.W - 84f, at, 56f, 28f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
            Turn(card.W - 26f, "+", value + 1);
            at += 34f;
        }
        _orderWar = Mathf.Clamp(_orderWar, 0, rules.warships_max);
        _orderTransport = Mathf.Clamp(_orderTransport, 0, rules.transports_max);
        Count("anchor", "mil_warships", _orderWar, rules.warships_max, value => _orderWar = value);
        Count("sailboat", "mil_transports", _orderTransport, rules.transports_max, value => _orderTransport = value);

        int cost = NavySystem.FleetCost(realm, _orderWar, _orderTransport), money = Mathf.Max(0, realm.GetMoney());
        card.Line(0f, at, card.W, "cash_coins", LM.Get("navy_raise_cost"), MoneyDisplay.Format(cost) + " / " + MoneyDisplay.Format(money),
            cost > money ? ShellColors.Red : ShellColors.Gold, LM.Get("navy_raise_cost_tip"));
        card.Line(0f, at + 30f, card.W, "calendar", LM.Get("navy_raise_time"), TextOf("navy_raise_months", rules.Months(_orderWar + _orderTransport)));
        card.Line(0f, at + 60f, card.W, "banners", LM.Get("navy_raise_count"), NavySystem.ManualFleets(realm) + " / " + NavySystem.FleetLimit(realm), null,
            LM.Get("navy_raise_count_tip"));
        string blocker = NavySystem.RaiseBlocker(realm, seat) ??
                         (_orderWar + _orderTransport <= 0 ? "navy_raise_empty" : cost > money ? "navy_raise_no_money" : null);
        float half = (card.W - 6f) / 2f, low = card.H - 34f;
        card.Button(LM.Get("navy_raise_start"), 0f, low, half, 34f, () =>
        {
            FleetData raised = NavySystem.RaiseFleet(realm, seat, _orderWar, _orderTransport, out string failed);
            if (raised == null)
            {
                Say(failed);
                return;
            }
            WorldTip.showNow(TextOf("navy_log_raised", seat.GetCityName(), NavySystem.Name(raised)), false, "top", 3f);
            int index = Fleets().FindIndex(entry => entry.fleet == raised);
            if (index >= 0) _fleetPage = index / PerPage;
            PickFleet(raised);
        }, false, blocker == null, LM.Get("navy_raise_start"), LM.Get(blocker ?? "navy_raise_tip"), 15f);
        card.Button(LM.Get("navy_raise_cancel"), half + 6f, low, half, 34f, () => Navy(NavyMode.View), true, size: 15f);
    }

    private void DrawFleet(Pane card, float x, float y, float width, float height, Kingdom kingdom, FleetData fleet)
    {
        Pane cell = card.Cell(x, y, width, height, fleet.id == _fleet && _navy != NavyMode.Raise);
        cell.Flag(kingdom, 10f, (height - 34f) / 2f, 48f);
        const float left = 70f;
        float room = width - left - 10f, at = Mathf.Max(4f, (height - 76f) / 2f);
        string task = FleetTask(kingdom, fleet, false);
        float wide = Pane.TextWidth(task, 14f) + 4f;
        cell.Text(NavySystem.Name(fleet), left, at, room - wide - 4f, 24f, ShellColors.Gold);
        cell.Text(task, width - 10f - wide, at, wide, 24f, FleetColor(fleet), 14f, TextAnchor.MiddleRight);
        cell.IconText("anchor", fleet.warships.ToString(), left, at + 28f, ShellColors.Text, 15f, 34f);
        cell.IconText("sailboat", fleet.transports.ToString(), left + 68f, at + 28f, ShellColors.Muted, 15f, 34f);
        City home = NavySystem.Home(fleet);
        if (home != null) cell.Text(home.GetCityName(), width - 100f, at + 28f, 90f, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        cell.Bar(left, at + 62f, room, 10f, (fleet.org / 100f, OrgColor(fleet.org)));
        cell.Hit(0f, 0f, width, height, () => PickFleet(fleet), NavySystem.Name(fleet), string.Join("\n", new[]
        {
            kingdom.GetKingdomName() + " · " + LM.Get(NavySystem.TierKey(kingdom)),
            LM.Get("navy_col_ships") + " " + fleet.warships + " + " + fleet.transports,
            PendingText(fleet),
            LM.Get("corps_col_org") + " " + Mathf.RoundToInt(fleet.org),
            LM.Get("corps_col_task") + " " + FleetTask(kingdom, fleet, true)
        }.Where(line => line != null)));
    }
}
