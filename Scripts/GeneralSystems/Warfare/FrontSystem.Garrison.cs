using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 守军与援军、城墙与器械、溃退与追击(用户 2026-12-23 "战役逻辑能对上现实"，选五条一起做；数值在 BattleRules.json、SiegeRules.json)：
//   · 城外打输了，还站得住、离城近的退进城里守着，装不下的溃退；攻方先收城外的地，再打到城下；
//   · 打到城下时，城里装得下的是守军，装不下的在城外算援军：先和援军野战，援军退了才强攻、围困；
//   · 城防看城墙厚薄(城的规模)与毁了几成，攻方每月照器械往下毁；
//   · 溃退的被追上再折一截，胜方骑兵多、地势开阔折得重。
// 退守的军记在会战上(Engagement.Shut)，不存档：读档后按打到哪一步重新分
public static partial class FrontSystem
{
    private static float MatchFactor(CorpsData corps, string terrain) => BattleRules.Config.Match(CorpsArmSystem.Kind(corps), terrain);

    private static float Room(City city) => CityPopulationSystem.GetBackgroundTotal(city) * BattleRules.Config.garrison_room;

    private static float SeatDistance(City city, CorpsData corps)
    {
        TileZone seat = city.getTile()?.zone, zone = CorpsSystem.Zone(corps);
        return seat == null || zone == null ? float.MaxValue : CorpsSystem.ZoneDistance(zone, seat);
    }

    // 从 troops 里挑进得了城的：已经在城里的在先，再由近到远；装满为止，至少容得下一支
    private static HashSet<long> Fit(City city, IEnumerable<(Kingdom kingdom, CorpsData corps)> troops, HashSet<long> already)
    {
        var inside = new HashSet<long>();
        float room = Room(city), men = 0f;
        foreach (var entry in troops.Where(entry => already != null && already.Contains(entry.corps.id) || SeatDistance(city, entry.corps) <= BattleRules.Config.garrison_reach)
                     .OrderBy(entry => already != null && already.Contains(entry.corps.id) ? 0 : 1).ThenBy(entry => SeatDistance(city, entry.corps)).ThenBy(entry => entry.corps.id))
        {
            if (inside.Count > 0 && men + entry.corps.strength > room) continue;
            inside.Add(entry.corps.id);
            men += entry.corps.strength;
        }
        return inside;
    }

    // 这个月真打到的守方：没到城下时退守城里的不算；到了城下，城外有援军就只打援军，没有才打城里的
    private static List<(Kingdom kingdom, CorpsData corps)> Fighting(City city, List<(Kingdom kingdom, CorpsData corps)> present, bool atSeat,
        out bool relief, out float shutMen)
    {
        relief = false;
        shutMen = 0f;
        if (!BattleRules.Config.use_garrison || present.Count == 0) return present;
        HashSet<long> shut = Engagements.TryGetValue(city.id, out Engagement battle) ? battle.Shut : null;
        if (!atSeat && (shut == null || shut.Count == 0)) return present;
        HashSet<long> inside = atSeat ? Fit(city, present, shut) : shut;
        var outside = present.Where(entry => !inside.Contains(entry.corps.id)).ToList();
        if (atSeat && !outside.Any(entry => Stands(entry.corps))) return present;
        relief = atSeat;
        shutMen = present.Where(entry => inside.Contains(entry.corps.id)).Sum(entry => entry.corps.strength);
        return outside;
    }

    // 城外打输了：站得住、离城近的退进城里。城心已经不在自己人手里的退不进去
    private static HashSet<long> Withdraw(Engagement battle, City city, List<(Kingdom kingdom, CorpsData corps)> beaten)
    {
        battle.Shut.RemoveWhere(id => !battle.Members.ContainsKey(id));
        TileZone seat = city.getTile()?.zone;
        if (!BattleRules.Config.use_garrison || seat == null || !Friendly(city.kingdom, Controller(seat))) return null;
        float held = beaten.Count == 0 ? 0f : CorpsSystem.All().Where(entry => battle.Shut.Contains(entry.corps.id)).Sum(entry => entry.corps.strength);
        HashSet<long> inside = Fit(city, beaten.Where(entry => Stands(entry.corps) && entry.corps.pocket_months <= 0 && !CorpsAttachment.Attached(entry.corps)), null);
        // 城里已经有守军的，只再收装得下的
        if (held > 0f) inside.RemoveWhere(id => held + beaten.First(entry => entry.corps.id == id).corps.strength > Room(city));
        foreach (var entry in beaten)
        {
            if (!inside.Contains(entry.corps.id)) continue;
            battle.Shut.Add(entry.corps.id);
            entry.corps.task = "defend";
            entry.corps.target_zone_id = seat.id;
        }
        return inside;
    }

    // 守军都退进了城，会战还挂着，攻方不归每月分派管(见 AssignMonth)，占下脚边的地以后就站在那里不动：没有一块能推的地挨着它，
    // 士气月月往下掉，对着一座没人敢出来的城耗上一年半载，自己先撤了(登陆的军只占得住一两块滩头，最容易这样)。
    // 改派到这座城还能下手的地块去
    private static void Reposition(City city, Kingdom attacker, List<(Kingdom kingdom, CorpsData corps)> attackers)
    {
        List<TileZone> targets = TargetZones(attacker, city);
        if (targets.Count == 0) return;
        var load = new Dictionary<int, int>();
        foreach (var entry in attackers.OrderByDescending(entry => entry.corps.strength))
        {
            CorpsData corps = entry.corps;
            if (corps.embarked || corps.pocket_months > 0 || CorpsAttachment.Attached(corps)) continue;
            List<TileZone> open = targets.Where(zone => Walkable(entry.kingdom, corps, zone)).ToList();
            if (open.Count > 0) corps.target_zone_id = Spread(corps, open, load)?.id ?? corps.target_zone_id;
        }
    }

    // 溃退的被追上又折了多少人。被围的走不脱，另有规矩(见 EncirclementSystem)
    private static float Pursue(List<(Kingdom kingdom, CorpsData corps)> won, List<(Kingdom kingdom, CorpsData corps)> routed, string terrain,
        out float scattered)
    {
        float Riders(List<(Kingdom kingdom, CorpsData corps)> side) =>
            side.Where(entry => CorpsArmSystem.Kind(entry.corps) == "mounted").Sum(entry => entry.corps.strength);
        float share = BattleRules.Config.Chase(Riders(won), Riders(routed), routed.Sum(entry => entry.corps.strength), terrain), lost = 0f;
        scattered = 0f;
        if (share <= 0f) return 0f;
        foreach (var entry in routed)
        {
            if (entry.corps.pocket_months > 0) continue;
            float before = entry.corps.strength;
            scattered += CorpsSystem.BattleLosses(entry.kingdom, entry.corps, before * share, 0f, chased: true);
            CorpsSystem.AbandonWounded(entry.corps);
            lost += before - entry.corps.strength;
        }
        return lost;
    }

    private static CityPopulationData WallBook(City city) => CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Get(city) : null;

    public static float WallLeft(City city) => !SiegeRules.Config.use_walls || WallBook(city) is not { } data ? -1f : 1f - Mathf.Clamp01(data.wall_damage);

    private static float WallFactor(City city)
    {
        int tier = city.GetOrCreate().urban_tier;
        return SiegeRules.Config.Wall(tier < 0 ? EconomicCircleSystem.RegionTier(city) : tier, city.kingdom?.capital == city, WallBook(city)?.wall_damage ?? 0f);
    }

    // 攻方照手里最好的器械毁墙
    private static void Batter(City city, List<(Kingdom kingdom, CorpsData corps)> attackers)
    {
        if (!SiegeRules.Config.use_walls || WallBook(city) is not { } data) return;
        float best = 0f;
        foreach (var side in attackers.GroupBy(entry => entry.kingdom))
        {
            string culture = TechnologySystem.GetCultureOf(side.Key);
            bool known = !string.IsNullOrEmpty(culture) && TechnologySystem.IsActiveFor(culture);
            // 没有科技树的文化按有冲车云梯算
            best = Mathf.Max(best, SiegeRules.Config.Batter(!known || TechnologySystem.HasTech(culture, "masonry"), known && TechnologySystem.HasTech(culture, "mathematics"),
                side.Any(entry => CorpsArmSystem.Of(entry.corps) is CorpsArmSystem.Arm.Artillery or CorpsArmSystem.Arm.Tank or CorpsArmSystem.Arm.Bomber),
                side.Any(entry => CorpsArmSystem.Breaches(entry.corps))));
        }
        data.wall_damage = Mathf.Clamp01(data.wall_damage + best);
    }
}
