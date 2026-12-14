using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 都城失陷后迁都再战(用户 2026-12-14：都城破了还握着过半的城就不举国投降，见 CityPatch.HoldsMajority)：
// 城易主之前当场另选新都，挑离敌境远的大城，中央自己的、没有外交自主的州里的都算，在州里的划归中央。
// 中央只剩都城这一座时也就不至于一座城都没有、帝国当场解散。只管外敌攻破的：叛军、本帝国内争位的照各自的规矩；周制王室另有一套(见 ZhouAllegiance)
public static class CapitalRetreat
{
    public static void Move(Empire empire, City lost, Kingdom winner)
    {
        try
        {
            Kingdom core = empire?.CoreKingdom;
            if (empire?.data == null || empire.isRekt() || core?.data == null || core.isRekt() || core.capital != lost || winner == null ||
                winner.GetEmpire() == empire || winner.HasRebelledAgainst(empire) || winner.IsFactionRebelling() || winner.IsLocalRebelling() ||
                ZhouEraSystem.Applies(empire)) return;
            City seat = Choose(empire, core, lost);
            if (seat == null) return;
            if (seat.kingdom != core) seat.joinAnotherKingdom(core);
            if (seat.kingdom != core) return;
            core.setCapital(seat);
            if (core.capital != seat) return;
            string text = string.Format(LM.Get("empire_capital_retreat_history"), lost.GetCityName(), winner.GetKingdomName(),
                empire.GetEmpireFullName(), seat.GetCityName());
            TranslateHelper.LogEventMessage(text, core);
            LogService.LogInfo($"[EmpireCraft][迁都再战] {text} 余城 {empire.countCities() - 1}");
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][迁都再战] 失败: {exception}");
        }
    }

    // 离敌境三座城开外就算后方，再远不加分
    private const int Rear = 3;

    private static City Choose(Empire empire, Kingdom core, City lost)
    {
        bool Alive(City city) => city?.data != null && !city.isRekt() && city != lost;
        bool Safe(City city) => Alive(city) && !(city.GetOrCreate().OccupiedStatus?.Count > 0) && !WartimeCustodySystem.InCustody(city);
        // 州只剩一座城的不拿，拿了那个州就没了
        List<City> pool = empire.kingdoms_list.Where(member => member != null && !member.isRekt() && member.cities != null && (member == core ||
                member.cities.Count > 1 && member.GetRegime()?.IsAllowDiplomacy() == false && !member.IsFactionRebelling() &&
                !member.IsLocalRebelling() && !member.isInWarWith(core)))
            .SelectMany(member => member.cities.Where(Safe)).ToList();
        if (pool.Count == 0) pool = core.cities.Where(Alive).ToList();
        Dictionary<City, int> depth = Depths(core, lost);
        HashSet<City> seats = MultiCapitalSystem.AuxiliaryCities(core).ToHashSet();
        // 先求安稳(离敌境远)，再看是不是陪京、人口多少。够不着的(隔海)排在前线那一档
        return pool.OrderByDescending(city => depth.TryGetValue(city, out int steps) ? steps : 1).ThenByDescending(seats.Contains)
            .ThenByDescending(city => CityPopulationSystem.GetTotal(city)).ThenBy(city => city.data.id).FirstOrDefault();
    }

    // 各城离敌境(交战各国的城，连同刚丢的都城)隔几座城，数到 Rear 为止
    private static Dictionary<City, int> Depths(Kingdom core, City lost)
    {
        var depth = new Dictionary<City, int> { [lost] = 0 };
        foreach (City city in World.world.cities)
            if (city?.data != null && !city.isRekt() && city.kingdom != null && city.kingdom != core && city.kingdom.isInWarWith(core)) depth[city] = 0;
        var queue = new Queue<City>(depth.Keys);
        while (queue.Count > 0)
        {
            City city = queue.Dequeue();
            int next = Math.Min(Rear, depth[city] + 1);
            foreach (City other in city.neighbours_cities)
            {
                if (other?.data == null || other.isRekt() || depth.ContainsKey(other)) continue;
                depth[other] = next;
                queue.Enqueue(other);
            }
        }
        return depth;
    }
}
