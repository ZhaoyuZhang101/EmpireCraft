using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 城里的种姓：仆役的怨气、反种姓的教团、改宗与起事；改行难、研究慢
public static partial class CasteSystem
{
    // 安定度(见 CityStabilitySystem.LocalPressures)：平时更稳，怨气重了、婆罗门不认君主就扣
    public static float StabilityShift(City city)
    {
        float strict = Strict(city);
        if (strict <= 0f) return 0f;
        float favor = Favor(city.kingdom);
        return Rules.Stability(strict, city.GetOrCreate().caste_anger, favor < 0f ? 50f : favor);
    }

    public static float DriftFactor(City city) => 1f - Rules.drift * Strict(city);
    public static float OutputFactor(City city) => 1f - Rules.output * Strict(city);
    public static float ResearchLoss(List<City> cities) => cities == null || cities.Count == 0 ? 0f : Rules.research * cities.Sum(Strict) / cities.Count;

    private static void YearlyCities(Kingdom kingdom)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled) return;
        float favor = Favor(kingdom), burden = HarshRuleSystem.GetRealmBurden(kingdom);
        foreach (City city in kingdom.cities.ToList())
        {
            if (!Alive(city) || city.kingdom != kingdom) continue;
            var data = city.GetOrCreate();
            if (OrderOf(city) is not { } order)
            {
                data.caste_anger = data.caste_sect = 0f;
                continue;
            }
            Dictionary<SocialClass, float> classes = CityPopulationSystem.GetClassCounts(city);
            float total = Mathf.Max(1f, classes.Values.Sum());
            float Share(params SocialClass[] kinds) => kinds.Sum(kind => classes.TryGetValue(kind, out float count) ? count : 0f) / total;
            float strict = Rules.CityStrict(order.strict, data.caste_sect);
            data.caste_anger = Rules.Anger(data.caste_anger, Rules.AngerTarget(Share(SocialClass.Labour, SocialClass.Slave),
                Share(SocialClass.Peasant, SocialClass.Merchant, SocialClass.Citizen), strict, burden, favor < 0f ? 50f : favor, data.caste_sect));
            bool had = data.caste_sect >= 0.05f;
            data.caste_sect = strict <= 0f ? 0f : Rules.Sect(data.caste_sect, data.caste_anger);
            if (!had && data.caste_sect >= 0.05f) LogService.LogInfo($"[EmpireCraft][种姓] {city.data.name} 兴起不分种姓的教团");
            if (data.caste_sect >= Rules.convert_at) Convert(city, data);
            else if (data.caste_anger >= Rules.rise_at && UnityEngine.Random.value < Rules.riot_chance &&
                     LandEconomySystem.StartCasteRebellion(city, Rules.riot_fervor) != null) data.caste_anger = Rules.riot_left;
        }
    }

    // 众人改奉邻近的别的宗教；四邻没有别教就仍在本教里，另成一派
    private static void Convert(City city, CityExtension.CityExtraData data)
    {
        Religion old = city.religion;
        Religion next = city.neighbours_cities?.Where(near => Alive(near) && near.religion?.data != null && near.religion != old)
            .GroupBy(near => near.religion).OrderByDescending(near => near.Count()).ThenBy(near => near.Key.id).FirstOrDefault()?.Key;
        data.caste_sect = Rules.convert_left;
        data.caste_anger = Mathf.Max(0f, data.caste_anger - Rules.convert_calm);
        if (next == null || old == null)
        {
            Tell(city.kingdom, "caste_sect_log", city.GetCityName());
            return;
        }
        BackgroundReligionSystem.Convert(city, next, old);
        Tell(city.kingdom, "caste_convert_log", city.GetCityName(), next.name);
    }
}
