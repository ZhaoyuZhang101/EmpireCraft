using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 门户(原著先取两广；数见 AosongRules)：老家以外、离登陆地 gateway_reach 地块以内的 gateway_count 块王国法理，宗主名下的在先，再看远近。
// 不认名字，随机地图、落在西方照样挑得出(宗主名下不够就取最近的外国法理)。挑定记下，不随疆界变。
// 门户还没拿下，别处先不打；gateway_wait 年碰不上打得动的门户，才放开去打别处，仍以门户在先。
public static partial class TransmigrantSystem
{
    // 还没拿下的门户：手里不足它 gateway_share 的城
    public static List<KingdomTitle> OpenGateways(Kingdom kingdom, TransmigrantState state)
    {
        if (state.gateways == null || state.gateways.Count == 0) PickGateways(kingdom, state);
        var open = new List<KingdomTitle>();
        if (state.gateways == null) return open;
        var ours = new HashSet<Kingdom>(NavalRealm(kingdom)) { kingdom };
        foreach (long id in state.gateways)
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER?.get(id);
            if (title?.data == null || title.isRekt()) continue;
            List<City> cities = title.getCities().Where(city => city?.data != null && !city.isRekt()).ToList();
            if (cities.Count > 0 && cities.Count(city => ours.Contains(city.kingdom)) < cities.Count * AosongRules.Config.gateway_share) open.Add(title);
        }
        return open;
    }

    private static void PickGateways(Kingdom kingdom, TransmigrantState state)
    {
        // 按当初的登陆地量，老家丢了、迁了都也不变
        City seat = World.world.cities.get(state.base_city_id) is City landed && landed.data != null && !landed.isRekt() ? landed : BaseCity(kingdom, state);
        if (seat == null) return;
        KingdomTitle home = seat.GetTitle();
        Empire lord = DisguiseLord(kingdom);
        Kingdom patron = Patron(kingdom);
        var near = new Dictionary<KingdomTitle, int>();
        var under = new HashSet<KingdomTitle>();
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt() || city.kingdom?.data == null || city.kingdom == kingdom || city.kingdom == patron) continue;
            // 在西方只取港口，不往内陆打
            if (state.western && !Coastal(city)) continue;
            KingdomTitle title = city.GetTitle();
            if (title?.data == null || title == home) continue;
            int distance = ZoneDistance(seat, city);
            if (distance > AosongRules.Config.gateway_reach) continue;
            if (lord != null && LordSide(lord, city.kingdom)) under.Add(title);
            if (!near.TryGetValue(title, out int had) || distance < had) near[title] = distance;
        }
        if (near.Count == 0) return;
        state.gateways = near.OrderByDescending(entry => under.Contains(entry.Key)).ThenBy(entry => entry.Value).ThenBy(entry => entry.Key.id).Take(Mathf.Max(0, AosongRules.Config.gateway_count)).Select(entry => entry.Key.id).ToList();
        state.gateway_year = Date.getCurrentYear();
        CampaignLog("门户定为 " + string.Join(" ", state.gateways.Select(id => ModClass.KINGDOM_TITLE_MANAGER.get(id).data.name)));
    }

    // 门户还开着、也没等过头：别处先不打
    private static bool HoldForGateways(TransmigrantState state, int open) =>
        open > 0 && Date.getCurrentYear() - state.gateway_year < AosongRules.Config.gateway_wait;

    // 能不能一仗争下整块门户：它的城在对方手里要最多，否则争法理会争到别处去
    private static bool MainlyHolds(Kingdom target, KingdomTitle gateway)
    {
        List<IGrouping<KingdomTitle, City>> groups = target.cities.Where(city => city?.data != null && !city.isRekt()).GroupBy(city => city.GetTitle()).ToList();
        int mine = groups.FirstOrDefault(group => group.Key == gateway)?.Count() ?? 0;
        return mine > 0 && groups.All(group => group.Key == null || group.Count() <= mine);
    }
}
