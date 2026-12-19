using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.GeneralSystems;

// 帝国里各省之间孤悬的城(用户 2026-12-19 "很影响版图观感"；12-20 盛唐图上满是单城小圈)：
//   · 中央(京畿)里跟都城隔开的(宋金开局金的归德孤悬在河南路中间)：并进四周挨得最多的那个行政区；
//     京畿该留的(多京、京畿法理，见 Empire.GetProtectedDirectCityIds)不动；
//   · 别的行政区里整片被同一个行政区(或中央)围住、不靠海的(南雄州孤悬在江南西路里)：并进围住它的那个；
//   · 只有一两块地、被几个行政区夹着的(滁州夹在淮南西路、江南东路之间)：并进挨得最多的那个(块数见 ProvinceRules)；
//     再大的、靠海的不动。四周没有本国行政区的(海岛)不动。直隶不收也不拆。
// 开局一回(WorldMapScenario.FoldExclaves)和之后每年(InternalBoundarySystem)共用。连片按地块上下左右挨着算，同画省界一样
public static class ProvinceExclaves
{
    public static bool Member(Empire empire, Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && empire != null &&
        kingdom.GetEmpire() == empire && (kingdom == empire.CoreKingdom || kingdom.IsAdministrativeKingdomType() && !MultiCapitalSystem.IsZhili(kingdom));

    private static HashSet<City> Touching(City city)
    {
        var found = new HashSet<City>();
        foreach (TileZone zone in city.zones)
            foreach (TileZone next in zone.neighbours ?? Array.Empty<TileZone>())
                if (next?.city != null && next.city != city && !next.city.isRekt()) found.Add(next.city);
        return found;
    }

    private static bool Coastal(List<City> part) => part.Any(city => city.zones.Any(zone =>
        (zone.neighbours ?? Array.Empty<TileZone>()).Any(next => next != null && next.city == null && next.tiles_with_ground == 0)));

    // 并一遍。skip(城)：这片里有这样的城就整片不动(开局之后的前线、战时代管……)；allow(那片, 要并进的)：并之前最后一道判定；
    // 至多并 most 片，每并一片调 moved(原属, 那片, 并进的)。返回并过去的城数
    public static int Fold(Empire empire, HashSet<long> kept, int most = int.MaxValue, Func<City, bool> skip = null,
                           Func<List<City>, Kingdom, bool> allow = null, Action<Kingdom, List<City>, Kingdom> moved = null)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.capital == null || core.capital.isRekt() || World.world?.kingdoms == null || most <= 0) return 0;
        bool IsMember(Kingdom kingdom) => Member(empire, kingdom);
        List<Kingdom> members = World.world.kingdoms.list.Where(IsMember).ToList();
        // 各成员名下的城一次点齐(开局那回先刷新过城表)，并的时候跟着改：城表要等下一帧才刷新
        var held = new Dictionary<Kingdom, HashSet<City>>();
        foreach (Kingdom realm in members)
            held[realm] = new HashSet<City>((realm.cities ?? new List<City>()).Where(city => city?.data != null && !city.isRekt() && city.kingdom == realm));
        int tiny = ProvinceRules.Config.tiny_exclave_zones;
        int folds = 0, total = 0;
        foreach (Kingdom realm in members)
        {
            if (!held.TryGetValue(realm, out HashSet<City> mine) || mine.Count < 2) continue;
            var own = new HashSet<City>(mine);
            List<City> Part(City from)
            {
                var part = new List<City> { from };
                own.Remove(from);
                for (int i = 0; i < part.Count; i++)
                    foreach (City next in Touching(part[i]))
                        if (own.Remove(next)) part.Add(next);
                return part;
            }
            var parts = new List<List<City>>();
            while (own.Count > 0) parts.Add(Part(own.Contains(realm.capital) ? realm.capital : own.First()));
            List<City> main = parts.FirstOrDefault(part => part.Contains(realm.capital)) ?? parts.OrderByDescending(part => part.Count).First();
            foreach (List<City> part in parts)
            {
                if (part == main) continue;
                // 四周别家的地块按家数(挨得多的在前)
                List<Kingdom> around = part.SelectMany(city => city.zones).SelectMany(zone => zone.neighbours ?? Array.Empty<TileZone>())
                    .Where(next => next?.city != null && !next.city.isRekt() && next.city.kingdom != realm).GroupBy(next => next.city.kingdom)
                    .OrderByDescending(group => group.Count()).ThenBy(group => group.Key.id).Select(group => group.Key).ToList();
                Kingdom target;
                if (realm == core)
                {
                    if (part.Any(city => kept.Contains(city.id))) continue;
                    target = around.FirstOrDefault(kingdom => kingdom != core && IsMember(kingdom));
                }
                else if (Coastal(part)) continue;
                else if (around.Count == 1) target = IsMember(around[0]) ? around[0] : null;
                else target = part.Sum(city => city.zones.Count) <= tiny ? around.FirstOrDefault(IsMember) : null;
                if (target == null || skip != null && part.Any(skip) || allow != null && !allow(part, target)) continue;
                var gone = new List<City>();
                foreach (City city in part)
                {
                    city.joinAnotherKingdom(target);
                    if (city.kingdom != target) continue;
                    gone.Add(city);
                    mine.Remove(city);
                    if (!held.TryGetValue(target, out HashSet<City> theirs)) held[target] = theirs = new HashSet<City>();
                    theirs.Add(city);
                }
                if (gone.Count == 0) continue;
                total += gone.Count;
                moved?.Invoke(realm, gone, target);
                if (++folds >= most) return total;
            }
        }
        return total;
    }
}
