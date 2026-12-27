using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 外派站(原著的广州站、雷州站，数见 AosongRules)：第一届执委会起在船到得了的外国大城设站，越往后越多。
//   · 贸易：每年从当地民间存款里赚走一点，记公营贸易；
//   · 公营贸易：本国出口赚的钱，元老院也分一份(见 StateTrade)；
//   · 招人：当地来投奔的人更多，募兵不受远近限制；
//   · 情报：对那一国用兵，不必有那么大的兵力优势；
//   · 收买：站设在宗主名下的，每年花钱打点，压住朝廷的疑心。
// 与当地开战、城没了或成了本国的，站就撤。
public static partial class TransmigrantSystem
{
    public static City StationCity(AosongStation station) =>
        World.world?.cities?.get(station?.city_id ?? -1L) is City city && city.data != null && !city.isRekt() ? city : null;

    private static bool HasStation(TransmigrantState state, City city) =>
        city?.data != null && state?.stations != null && state.stations.Any(station => station.city_id == city.id);

    private static bool Stationed(TransmigrantState state, Kingdom kingdom) =>
        kingdom != null && state?.stations != null && state.stations.Any(station => StationCity(station)?.kingdom == kingdom);

    private static void RunStations(Kingdom kingdom, TransmigrantState state, int year)
    {
        state.stations ??= new List<AosongStation>();
        AosongRules rules = AosongRules.Config;
        List<City> homes = EngineHomes(kingdom);
        foreach (AosongStation station in state.stations.ToList())
        {
            City city = StationCity(station);
            if (city?.kingdom != null && !homes.Contains(city) && !city.kingdom.IsInSameEmpire(kingdom) && !city.kingdom.isEnemy(kingdom)) continue;
            state.stations.Remove(station);
            if (city?.kingdom != null && city.kingdom.isEnemy(kingdom))
                TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_station_closed_history"), kingdom.GetKingdomFullName(), city.GetCityName()), kingdom);
        }
        OpenStation(kingdom, state, homes, year);
        foreach (AosongStation station in state.stations)
        {
            City city = StationCity(station);
            CityPopulationData data = CityPopulationSystem.Get(city);
            if (data == null) continue;
            int profit = Mathf.FloorToInt(rules.StationProfit(PopulationEconomySystem.Savings(city, data)));
            if (profit <= 0) continue;
            PopulationEconomySystem.AddSavings(city, data, -profit);
            kingdom.AddMoney(profit, TreasuryCategory.PublicTrade);
            station.earned += profit;
        }
    }

    // 公营贸易：出口收入先进了民间，元老院从里面分 trade_state_share；一城至多出存款的 trade_savings_max
    private static void StateTrade(Kingdom kingdom)
    {
        AosongRules rules = AosongRules.Config;
        CommodityMarketSystem.Market market = CommodityMarketSystem.MarketOf(kingdom);
        if (market == null) return;
        long profit = 0L;
        foreach (Kingdom realm in NavalRealm(kingdom))
        {
            float due = market.memberExports.TryGetValue(realm.id, out float exports) ? exports * rules.trade_state_share : 0f;
            foreach (City city in realm.cities)
            {
                if (due < 1f) break;
                CityPopulationData data = CityPopulationSystem.Get(city);
                if (data == null || city.isRekt()) continue;
                int take = Mathf.FloorToInt(Mathf.Min(due, PopulationEconomySystem.Savings(city, data) * rules.trade_savings_max));
                if (take <= 0) continue;
                PopulationEconomySystem.AddSavings(city, data, -take);
                due -= take;
                profit += take;
            }
        }
        if (profit > 0L) kingdom.AddMoney((int)Math.Min(int.MaxValue, profit), TreasuryCategory.PublicEnterprise);
    }

    // 一年至多新设一处：宗主名下的大城在先，再看人口
    private static void OpenStation(Kingdom kingdom, TransmigrantState state, List<City> homes, int year)
    {
        AosongRules rules = AosongRules.Config;
        if (state.stations.Count >= rules.StationCap(state.stage) || homes.Count == 0 ||
            kingdom.GetMoney() < rules.station_cost * 2 || CorpsSystem.Unpaid(kingdom)) return;
        Empire lord = DisguiseLord(kingdom);
        City best = null;
        float bestScore = 0f;
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt() || city.kingdom?.data == null || city.kingdom == kingdom || homes.Contains(city) ||
                city.kingdom.isEnemy(kingdom) || city.kingdom.IsInSameEmpire(kingdom) || HasStation(state, city)) continue;
            float score = CityPopulationSystem.GetTotal(city) * (lord != null && LordSide(lord, city.kingdom) || state.western && Watchful(city.kingdom) ? 2f : 1f);
            if (score <= bestScore || Nearest(homes, city, out int distance) == null || distance > SeaTradeReach) continue;
            bestScore = score;
            best = city;
        }
        if (best == null) return;
        kingdom.SubMoney(rules.station_cost, TreasuryCategory.Diplomacy);
        state.stations.Add(new AosongStation { city_id = best.id, year = year });
        TranslateHelper.LogEventOnly(string.Format(LM.Get("transmigrant_station_history"), kingdom.GetKingdomFullName(), best.GetCityName(),
            best.kingdom.GetKingdomName()), kingdom);
    }
}
