using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 围城耗粮(用户 2026-12-16"围城不能加消耗粮食吗")：以前的断粮开城(MarketSystem.CheckSiegeSurrender)几乎碰不上——
// 被围的城照样收庄稼、国家粮仓照样往里调粮，各城的月结又常隔一年多才轮到，孤城能守二三十年。
//   · 每月有敌军攻打的城算被围：头一个月按仓里的存粮折成够吃几个月，之后逐月耗。围得越紧(城外的地丢得越多，
//     或四邻没有自己人的城)、守军越多，耗得越快；仓里的粮跟着真的减少；
//   · 被围时城外丢掉的地收不上庄稼，围死了粮仓的粮也运不进来；
//   · 粮尽：百姓挨饿，守军掉组织度、逃散，守城战力逐月减弱，久了开城投降；
//   · 解围满几个月，城里重新备粮。
// 数值在根目录 SiegeRules.json。只在按数据结算人口的模式里有(城里有存粮账)
public static partial class FrontSystem
{
    // 城正被围着：最近几个月里有敌军来攻
    public static bool Besieged(CityPopulationData data)
    {
        if (data == null || data.siege_at < 0d || World.world == null) return false;
        double now = World.world.getCurWorldTime();
        return now >= data.siege_at && WarMonthsSince(data.siege_at) < SiegeRules.Config.lift_months;
    }

    // 被围的城收得上几成庄稼：只剩自己还占着的地
    public static float SiegeHarvest(City city, CityPopulationData data) => Besieged(data) ? HeldShare(city) : 1f;

    // 被围的城还运得进几成粮
    public static float SiegeRelief(City city)
    {
        CityPopulationData data = CityPopulationSystem.Get(city);
        return Besieged(data) ? 1f - SiegeTightness(city) : 1f;
    }

    private static float SiegeTightness(City city)
    {
        bool linked = city.neighbours_cities != null && city.neighbours_cities.Any(next =>
            next?.data != null && next != city && !next.isRekt() && next.kingdom != null && Friendly(city.kingdom, next.kingdom));
        float tight = SiegeRules.Config.Tightness(1f - HeldShare(city), !linked, NavySystem.IsPort(city) && !NavySystem.IsBlockaded(city));
        // 攻方围困着(见 FrontSystem.Engagements)：城外的路大半断了
        return Investing.TryGetValue(city.id, out bool invest) && invest ? Mathf.Max(tight, SiegeRules.Config.invest_tightness) : tight;
    }

    private static float SiegeDefence(City city)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled) return 1f;
        CityPopulationData data = CityPopulationSystem.Get(city);
        return Besieged(data) ? SiegeRules.Config.Defence(data.siege_famine_months) : 1f;
    }

    // 界面用：被围几个月、还能撑多久
    public static string SiegeText(CityPopulationData data) =>
        !Besieged(data) ? null
        : data.siege_famine_months > 0 ? string.Format(LM.Get("city_market_siege_famine"), data.siege_famine_months)
        : string.Format(LM.Get("city_siege_stores"), Mathf.Max(1, data.siege_months), Mathf.CeilToInt(data.siege_stores));

    // 这个月有敌军在攻打这座城(见 ResolveCity)：耗粮、粮尽、开城。返回真 = 城已开门投降，不用再打
    private static bool SiegeMonth(City city, Kingdom attacker, List<(Kingdom kingdom, CorpsData corps)> holders, double now)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || city?.kingdom == null || city.kingdom.wild) return false;
        CityPopulationData data = CityPopulationSystem.Get(city);
        if (data == null) return false;
        SiegeRules rules = SiegeRules.Config;
        Kingdom owner = city.kingdom;
        float need = CityPopulationSystem.Households(city) / 12f;
        if (!Besieged(data))
        {
            data.wall_damage = data.siege_at < 0d || now < data.siege_at ? 0f : Mathf.Max(0f, data.wall_damage - rules.wall_repair * WarMonthsSince(data.siege_at));
            data.siege_months = 0;
            data.siege_famine_months = 0;
            data.siege_stores = rules.Stores(MarketSystem.Stock(city, MarketSystem.Good.Food), need);
        }
        data.siege_at = now;
        data.siege_months++;
        float burn = rules.Burn(SiegeTightness(city), holders.Sum(entry => entry.corps.strength), CityPopulationSystem.GetBackgroundTotal(city));
        data.siege_stores = Mathf.Max(0f, data.siege_stores - burn);
        PopulationEconomySystem.TakeFood(city, Mathf.FloorToInt(need * burn));
        if (data.siege_stores > 0f) return false;

        data.siege_famine_months++;
        if (data.siege_famine_months == 1)
        {
            Log(owner, string.Format(LM.Get("corps_log_siege_starve"), city.GetCityName()));
            LogService.LogInfo($"[EmpireCraft][围城] {city.GetCityName()}({owner.GetKingdomName()}) 被 {attacker.GetKingdomName()} 围了{data.siege_months}个月，粮尽");
        }
        // 百姓挨饿：记成口粮只够一半，饥荒的减员、民变照现有的规矩走(见 CityPopulationSystem.GetGrowthFactors)
        float yearly = need * 12f;
        data.last_food_eaten = Mathf.Min(data.last_food_eaten, yearly * 0.5f);
        data.last_food_shortage = Mathf.Max(data.last_food_shortage, yearly * 0.5f);
        foreach (var entry in holders)
        {
            CorpsSystem.Casualties(entry.corps, entry.corps.strength * rules.starve_desert);
            entry.corps.org = Mathf.Max(0f, entry.corps.org - rules.starve_org);
        }
        if (UnityEngine.Random.value >= rules.YieldChance(data.siege_famine_months)) return false;
        string name = city.GetCityName();
        Surrender(city, attacker, owner);
        if (city.kingdom == owner) return false;
        LogService.LogInfo($"[EmpireCraft][围城] {name} 粮尽{data.siege_famine_months}个月，开城降 {city.kingdom.GetKingdomName()}");
        data.siege_at = -1d;
        data.siege_months = data.siege_famine_months = 0;
        TranslateHelper.LogEventOnly(string.Format(LM.Get("siege_famine_surrender"), name, city.kingdom.GetKingdomName()), city.kingdom);
        return true;
    }
}
