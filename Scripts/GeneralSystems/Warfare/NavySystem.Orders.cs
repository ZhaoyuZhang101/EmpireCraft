using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 舰队的手令与另行组建(军事页「海军」)：
//   · 手令指一座港城或一片海——自家(连同同一帝国)的港口去驻防，敌国的港口去封锁，海面去巡海、争制海。
//     一直管到撤令，或那座城既不是自家的也不是敌国的；组织度太低照旧先回港休整，缓过来接着奉令；
//   · 另行组建的舰队(FleetData.manual)：造价从国库一次付清，船按月在母港下水(港口被封锁就停)；
//     不按港口定额增减、不与同港的合并。常设的舰队移港、分舰、并舰以后也算这一类，原港照定额另建。
public static partial class NavySystem
{
    public enum Order { None, Guard, Blockade, Patrol }

    public static int ShipCost(bool warship, float tier) => NavyRules.Config.ShipCost(warship, tier);

    #region 手令

    // 这支舰队奉的令、要去的海区；作废的顺手清掉
    public static Order OrderOf(Kingdom kingdom, FleetData fleet, out City city, out SeaRegionSystem.Region region)
    {
        city = null;
        region = null;
        if (kingdom == null || fleet == null) return Order.None;
        if (fleet.order_city_id >= 0L)
        {
            Order order = Aim(kingdom, fleet, World.world.cities.get(fleet.order_city_id), out region);
            if (order != Order.None)
            {
                city = World.world.cities.get(fleet.order_city_id);
                return order;
            }
            fleet.order_city_id = -1L;
        }
        if (fleet.order_zone_id < 0) return Order.None;
        region = SeaRegionSystem.Of(CorpsSystem.ZoneById(fleet.order_zone_id));
        if (region != null) return Order.Patrol;
        fleet.order_zone_id = -1;
        return Order.None;
    }

    // 派去这座城算什么、停在哪片海区；去不了的返回 None
    public static Order Aim(Kingdom kingdom, FleetData fleet, City city, out SeaRegionSystem.Region region)
    {
        region = null;
        if (kingdom == null || fleet == null || city?.data == null || city.isRekt() || city.kingdom == null || !IsPort(city)) return Order.None;
        // 同一帝国里打起来的算敌国
        Order order = FrontSystem.Hostile(kingdom, city.kingdom) ? Order.Blockade
            : CorpsDirectOrders.Ours(kingdom, city.kingdom) ? Order.Guard : Order.None;
        if (order == Order.None) return order;
        region = Waters(fleet, city);
        return region == null ? Order.None : order;
    }

    // 城外的海区里这支舰队开得到的、最近的一片；隔着大陆的另一片海到不了
    private static SeaRegionSystem.Region Waters(FleetData fleet, City city)
    {
        SeaRegionSystem.Region current = SeaRegionSystem.Get(fleet.region_id) ?? HomeRegion(fleet);
        return SeaRegionSystem.RegionsAround(city).Where(region => current == null || region.Basin == current.Basin)
            .OrderBy(region => SeaRegionSystem.Distance(region, current)).FirstOrDefault();
    }

    public static bool OrderTo(Kingdom kingdom, FleetData fleet, City city)
    {
        if (Aim(kingdom, fleet, city, out _) == Order.None) return false;
        fleet.order_city_id = city.id;
        fleet.order_zone_id = -1;
        return true;
    }

    public static bool OrderTo(FleetData fleet, TileZone zone)
    {
        SeaRegionSystem.Region region = SeaRegionSystem.Of(zone), current = SeaRegionSystem.Get(fleet.region_id) ?? HomeRegion(fleet);
        if (region == null || current != null && region.Basin != current.Basin) return false;
        fleet.order_city_id = -1L;
        fleet.order_zone_id = zone.id;
        return true;
    }

    public static bool Ordered(FleetData fleet) => fleet != null && (fleet.order_city_id >= 0L || fleet.order_zone_id >= 0);

    // 撤令：交还朝廷派遣，先当回港算
    public static void ClearOrder(FleetData fleet)
    {
        if (fleet == null) return;
        fleet.order_city_id = -1L;
        fleet.order_zone_id = -1;
        if (fleet.task != "retreat") SendHome(fleet);
    }

    private static void SendHome(FleetData fleet)
    {
        fleet.task = "port";
        fleet.target_region_id = HomeRegion(fleet)?.Id ?? fleet.region_id;
    }

    private static HashSet<FleetData> ApplyOrders(Kingdom kingdom)
    {
        var ordered = new HashSet<FleetData>();
        foreach (FleetData fleet in Of(kingdom))
        {
            if (fleet.task == "retreat" || fleet.warships + fleet.transports <= 0) continue;
            Order order = OrderOf(kingdom, fleet, out _, out SeaRegionSystem.Region region);
            if (order == Order.None)
            {
                // 手令作废了(城易主、仗打完)：不再停在那里
                if (fleet.task is "guard" or "patrol") SendHome(fleet);
                continue;
            }
            fleet.task = order switch { Order.Guard => "guard", Order.Blockade => "blockade", _ => "patrol" };
            fleet.target_region_id = region.Id;
            ordered.Add(fleet);
        }
        return ordered;
    }

    #endregion

    #region 组建、移港、并舰、分舰、解散

    public static int ManualFleets(Kingdom kingdom) => Of(kingdom).Count(fleet => fleet.manual);

    public static int FleetLimit(Kingdom kingdom) => NavyRules.Config.Limit(Ports(kingdom).Count());

    public static int FleetCost(Kingdom kingdom, int warships, int transports) => NavyRules.Config.Cost(warships, transports, Tier(kingdom));

    // 不能在这座港口组建的原因(本地化键)，能建返回空
    public static string RaiseBlocker(Kingdom kingdom, City port)
    {
        if (!CorpsSystem.Enabled || kingdom?.data == null || kingdom.isRekt() || port?.data == null || port.isRekt() || port.kingdom != kingdom ||
            !IsPort(port) || SeaRegionSystem.RegionsAround(port).Count == 0) return "navy_raise_no_port";
        if (!NavyEra(kingdom)) return "navy_raise_era";
        if (ManualFleets(kingdom) >= FleetLimit(kingdom)) return "navy_raise_limit";
        return IsBlockaded(port) ? "navy_raise_blockaded" : null;
    }

    // 组建：先付清，船逐月下水。不成返回空，blocker 是原因
    public static FleetData RaiseFleet(Kingdom kingdom, City port, int warships, int transports, out string blocker)
    {
        NavyRules rules = NavyRules.Config;
        warships = Mathf.Clamp(warships, 0, rules.warships_max);
        transports = Mathf.Clamp(transports, 0, rules.transports_max);
        blocker = RaiseBlocker(kingdom, port) ?? (warships + transports <= 0 ? "navy_raise_empty" : null);
        if (blocker != null) return null;
        if (!TreasurySystem.TrySpend(kingdom, FleetCost(kingdom, warships, transports), TreasuryCategory.Military, discretionary: false))
        {
            blocker = "navy_raise_no_money";
            return null;
        }
        FleetData fleet = NewFleet(kingdom, port, SeaRegionSystem.RegionsAround(port).First());
        fleet.pending_warships = warships;
        fleet.pending_transports = transports;
        fleet.pending_tier = Tier(kingdom);
        FrontSystem.Log(kingdom, string.Format(LM.Get("navy_log_raised"), port.GetCityName(), Name(fleet)));
        return fleet;
    }

    // 现成的船编成一支舰队(受抚的海寇带来的船，见 PirateSystem)：不花钱、不等下水；不是港口返回空
    public static FleetData GrantFleet(Kingdom kingdom, City port, int warships, int transports = 0)
    {
        if (kingdom?.data == null || port?.data == null || warships + transports <= 0 || !IsPort(port)) return null;
        SeaRegionSystem.Region water = SeaRegionSystem.RegionsAround(port).FirstOrDefault();
        if (water == null) return null;
        FleetData fleet = NewFleet(kingdom, port, water);
        fleet.warships = warships;
        fleet.transports = transports;
        return fleet;
    }

    private static FleetData NewFleet(Kingdom kingdom, City port, SeaRegionSystem.Region water)
    {
        var fleet = new FleetData
        {
            id = OverallHelperFunc.IdGenerator.NextId(), serial = ++kingdom.GetOrCreate().fleet_serial, kingdom_id = kingdom.id,
            home_city_id = port.id, region_id = water.Id, target_region_id = water.Id, zone_id = water.Center?.id ?? -1, manual = true
        };
        Of(kingdom).Add(fleet);
        return fleet;
    }

    // 另行组建的舰队每月下水；船打光、也没有在造的就撤掉番号
    private static void Launch(Kingdom kingdom)
    {
        foreach (FleetData fleet in Of(kingdom).Where(fleet => fleet.manual).ToList())
        {
            City home = Home(fleet);
            if (fleet.pending_warships + fleet.pending_transports > 0 && home?.kingdom == kingdom && IsPort(home) && !IsBlockaded(home))
            {
                fleet.build_progress += NavyRules.Config.ships_per_month;
                while (fleet.build_progress >= 1f && fleet.pending_warships + fleet.pending_transports > 0)
                {
                    fleet.build_progress -= 1f;
                    if (NavyRules.WarshipNext(fleet.pending_warships, fleet.pending_transports))
                    {
                        fleet.pending_warships--;
                        fleet.warships++;
                    }
                    else
                    {
                        fleet.pending_transports--;
                        fleet.transports++;
                    }
                }
            }
            if (fleet.pending_warships + fleet.pending_transports <= 0) fleet.build_progress = 0f;
            if (fleet.warships + fleet.transports + fleet.pending_warships + fleet.pending_transports <= 0) Disband(kingdom, fleet);
        }
    }

    // 常设的舰队改成另行组建的一类，要不要占名额
    private static bool RoomFor(Kingdom kingdom, FleetData fleet) => fleet.manual || ManualFleets(kingdom) < FleetLimit(kingdom);

    // 不能移到那座港口的原因，能移返回空
    public static string RehomeBlocker(Kingdom kingdom, FleetData fleet, City port)
    {
        if (port?.data == null || port.isRekt() || port.kingdom != kingdom || !IsPort(port) || port.id == fleet.home_city_id ||
            Waters(fleet, port) == null) return "navy_rehome_invalid";
        return RoomFor(kingdom, fleet) ? null : "navy_raise_limit";
    }

    public static string Rehome(Kingdom kingdom, FleetData fleet, City port)
    {
        string blocker = RehomeBlocker(kingdom, fleet, port);
        if (blocker != null) return blocker;
        fleet.manual = true;
        fleet.home_city_id = port.id;
        if (fleet.task is "port" or "retreat") fleet.target_region_id = HomeRegion(fleet)?.Id ?? fleet.region_id;
        return null;
    }

    // 并得进来的那一支：在同一片海区，同一母港的优先，再是船多的
    public static FleetData FleetMergeTarget(Kingdom kingdom, FleetData fleet) => fleet == null || fleet.warships + fleet.transports <= 0 ? null
        : Of(kingdom).Where(other => other != fleet && other.region_id == fleet.region_id && other.warships + other.transports > 0)
            .OrderByDescending(other => other.home_city_id == fleet.home_city_id).ThenByDescending(other => other.warships).FirstOrDefault();

    // 把那一支并进这一支
    public static string MergeFleet(Kingdom kingdom, FleetData fleet)
    {
        FleetData other = FleetMergeTarget(kingdom, fleet);
        if (other == null) return "navy_merge_none";
        if (!other.manual && !RoomFor(kingdom, fleet)) return "navy_raise_limit";
        int mine = fleet.warships + fleet.transports, theirs = other.warships + other.transports;
        fleet.org = (fleet.org * mine + other.org * theirs) / (mine + theirs);
        fleet.warships += other.warships;
        fleet.transports += other.transports;
        if (other.pending_warships + other.pending_transports > 0)
            fleet.pending_tier = fleet.pending_warships + fleet.pending_transports > 0 ? Mathf.Min(fleet.pending_tier, other.pending_tier) : other.pending_tier;
        fleet.pending_warships += other.pending_warships;
        fleet.pending_transports += other.pending_transports;
        fleet.manual = true;
        Disband(kingdom, other);
        return null;
    }

    // 不能分舰的原因，能分返回空
    public static string SplitBlocker(Kingdom kingdom, FleetData fleet) =>
        fleet == null || fleet.warships < 2 || Home(fleet)?.kingdom != kingdom ? "navy_split_few"
        : ManualFleets(kingdom) >= FleetLimit(kingdom) ? "navy_raise_limit" : null;

    // 分出一半船另成一支
    public static FleetData SplitFleet(Kingdom kingdom, FleetData fleet)
    {
        if (SplitBlocker(kingdom, fleet) != null) return null;
        SeaRegionSystem.Region water = SeaRegionSystem.Get(fleet.region_id) ?? HomeRegion(fleet);
        if (water == null) return null;
        FleetData half = NewFleet(kingdom, Home(fleet), water);
        half.zone_id = fleet.zone_id;
        half.org = fleet.org;
        half.warships = fleet.warships / 2;
        half.transports = fleet.transports / 2;
        fleet.warships -= half.warships;
        fleet.transports -= half.transports;
        return half;
    }

    // 不能解散的原因：常设的照定额还会再建，打着海战的撤不下来
    public static string DisbandBlocker(FleetData fleet) => !fleet.manual ? "navy_disband_standing"
        : Battles.ContainsKey(fleet.region_id) ? "navy_disband_fighting" : null;

    // 解散：没下水的船退还造价
    public static bool DisbandFleet(Kingdom kingdom, FleetData fleet)
    {
        if (DisbandBlocker(fleet) != null) return false;
        int refund = NavyRules.Config.Cost(fleet.pending_warships, fleet.pending_transports, fleet.pending_tier);
        if (refund > 0) kingdom.AddMoney(refund, TreasuryCategory.Military);
        Disband(kingdom, fleet);
        return true;
    }

    // 同一母港的第几支：常设的是头一支，另建的依次往下排
    private static int Number(FleetData fleet, City home)
    {
        if (!fleet.manual || home?.kingdom == null) return 1;
        int number = 2;
        foreach (FleetData other in Of(home.kingdom))
            if (other.manual && other.home_city_id == home.id && other.id < fleet.id) number++;
        return number;
    }

    #endregion
}
