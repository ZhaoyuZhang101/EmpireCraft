using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 流寇与坐寇(用户 2026-12-22 "先做前三条"，转坐寇选"打下大城且兵强")：末世民变(苛政、地权、饥荒、教门)起来先是流寇，
//   · 不据地：至多据 roving_hold 座城，打下新城就把离大军最远的旧城弃掉(先搜走存粮)，城回近旁与它交战的官军；
//   · 以战养战：打下一座城抄走城库几成钱、几成存粮，裹挟几成百姓入伍；流窜时田赋只收几成；
//   · 被围就突围：据着的城全被围，每月有机会折损几成兵冲出去，转掠近旁守军单薄的城，先挑别的法理之地(跨省流窜)，被围的城弃掉；
//   · 坐寇：打下大城(都城、法理首府、户数在天下前一成)还握着、兵力到朝廷正规军四成，就据城称王、不再流窜
//     (以大城为都；国号照起事收场的规矩打完仗再定)；流窜满 roving_max_years 年也坐下来。坐定头几年仍只收几成税。
// 剧本点名的流寇(ScenarioEventSystem.Roving)照剧本走，这里不管。数值在 UprisingRules.json。只在主线程调用
public static class RovingBands
{
    private static UprisingRules Rules => UprisingRules.Config;

    private static double _at = -1d;
    private static object _world;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    #region 对外

    // 正在流窜的
    public static bool Roving(Kingdom kingdom)
    {
        if (!Alive(kingdom) || !kingdom.IsLocalRebelling()) return false;
        var data = kingdom.GetOrCreate();
        return data.roving_since >= 0d && data.roving_settled < 0d;
    }

    // 与这个帝国交战、正在流窜的(招抚看它，见 Pacification)：流寇与它的原主
    public static IEnumerable<(Kingdom band, Kingdom lord)> Against(Empire empire)
    {
        if (empire?.CoreKingdom == null || World.world?.wars == null) yield break;
        var seen = new HashSet<long>();
        foreach (War war in World.world.wars.ToList())
        {
            if (war?.data == null || war.hasEnded()) continue;
            Kingdom rebel = war.getMainAttacker();
            if (!Roving(rebel) || !seen.Add(rebel.id) || Lord(rebel) is not Kingdom lord) continue;
            if (lord.GetEmpire() == empire || FrontSystem.Realm(lord) == empire.CoreKingdom) yield return (rebel, lord);
        }
    }

    // 流寇的原主(不在流窜的为空)
    public static Kingdom LordOf(Kingdom band) => Roving(band) ? Lord(band) : null;

    // 据着的城全被围
    public static bool Besieged(Kingdom band) => Alive(band) && band.cities != null && band.cities.Count > 0 && band.cities.All(Besieged);

    // 还有兵(久不成事也不散，见 LateUprisings.Tidy)
    public static bool Armed(Kingdom kingdom) => CorpsSystem.Strength(kingdom, true) >= 1f;

    // 收税几成：流窜时、坐定后头几年(见 PopulationEconomySystem)
    public static float TaxFactor(City city)
    {
        Kingdom kingdom = city?.kingdom;
        if (!Alive(kingdom)) return 1f;
        var data = kingdom.GetOrCreate();
        if (data.roving_since < 0d) return 1f;
        int settled = data.roving_settled >= 0d && World.world.getCurWorldTime() >= data.roving_settled ? Date.getYearsSince(data.roving_settled) : -1;
        return Rules.TaxFactor(Roving(kingdom), settled);
    }

    // 城破(打城的一方还没接手，见 ScorchedEarthSystem.OnCityCaptured)：流寇抄掠、裹挟，记下打下的大城
    public static void OnCityCaptured(City city, Kingdom old, Kingdom captor)
    {
        if (!Alive(city) || !Alive(captor) || old == captor) return;
        if (!Roving(captor) && !(Lord(captor) is Kingdom lord && Mark(captor, lord))) return;
        try
        {
            TreasurySystem.TransferWarSpoils(city, captor, Rules.roving_sack_money);
            float food = MarketSystem.Stock(city, MarketSystem.Good.Food) * Rules.roving_sack_food;
            if (food >= 1f) PopulationEconomySystem.TakeFood(city, Mathf.FloorToInt(food));
            float pressed = Press(captor, city);
            var data = captor.GetOrCreate();
            bool big = Big(city);
            if (big) data.roving_big_city = city.data.id;
            LogService.LogInfo($"[EmpireCraft][流寇] {captor.data.name} 破 {city.data.name}{(big ? "(大城)" : "")}，裹挟 {pressed:0} 人");
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][流寇] {captor.data.name} 破城结算失败: {exception.Message}");
        }
    }

    #endregion

    #region 认流寇

    // 民间起义立的、正与原主交战的：答原主
    private static Kingdom Lord(Kingdom rebel)
    {
        if (!Alive(rebel) || !rebel.IsLocalRebelling()) return null;
        var cause = rebel.GetOrCreate().last_rebellion_cause;
        // 民间起事(含治河民夫，见 LateDynasty.Commoner)、哗变的戍卒(见 GarrisonMutiny)
        if (cause == null || !LateDynasty.Commoner(cause.reason_key) && cause.reason_key != "rebellion_reason_mutiny")
            return null;
        foreach (War war in rebel.getWars())
            if (war?.data != null && !war.hasEnded() && war.getMainAttacker() == rebel && Alive(war.getMainDefender()))
                return war.getMainDefender();
        return null;
    }

    // 头一回认作流寇：华夏一线的(按规则)、原主没进近代、不是剧本点名的
    private static bool Mark(Kingdom rebel, Kingdom lord)
    {
        var data = rebel.GetOrCreate();
        if (!Rules.roving_enabled || data.roving_since >= 0d || data.roving_settled >= 0d) return false;
        if (WorldMap.ScenarioEventSystem.Roving(rebel) || ModernStability.IsModern(lord)) return false;
        // 哗变的戍卒要往家走，哪一线都流窜
        if (Rules.roving_huaxia_only && data.mutiny_home_city_id < 0 && !RealmNamingSystem.IsHuaxia(rebel) && !RealmNamingSystem.IsHuaxia(lord)) return false;
        data.roving_since = World.world.getCurWorldTime();
        Note(lord, string.Format(LM.Get("roving_begin_history"), rebel.GetKingdomName()), rebel);
        return true;
    }

    // 都城、法理首府、户数在天下前几成的城(打城之前调：都城看的还是原主的都城)
    private static bool Big(City city)
    {
        bool capital = city.isCapitalCity() || city.GetTitle()?.title_capital == city;
        if (capital) return true;
        int own = CityPopulationSystem.Households(city), above = 0, total = 0;
        foreach (City other in World.world.cities.list)
        {
            if (!Alive(other)) continue;
            total++;
            if (CityPopulationSystem.Households(other) > own) above++;
        }
        return Rules.BigCity(false, above, total);
    }

    // 裹挟百姓入伍：补进最大的一支军(满编跟着放宽)；返回裹进来的人数
    private static float Press(Kingdom band, City city)
    {
        // 官军扰过的城，百姓更肯从贼(见 TroopConduct)
        float want = CityPopulationSystem.CivilianBackground(city) * Rules.roving_press * TroopConduct.PressFactor(city);
        CorpsData corps = Main(band);
        if (corps == null || want < 1f) return 0f;
        float full = corps.full;
        corps.full += want;
        float got = CorpsSystem.Enlist(band, corps, city, want);
        corps.full = full + got;
        return got;
    }

    private static CorpsData Main(Kingdom band) =>
        CorpsSystem.Of(band).Where(corps => corps.parent_id < 0).OrderByDescending(corps => corps.strength).FirstOrDefault();

    private static void Note(Kingdom lord, string text, Kingdom subject)
    {
        Empire empire = lord?.GetEmpire();
        if (empire != null) EventRecorder.Record(empire, text, subject.RulerPerson(), subject);
        else if (Alive(lord)) EventRecorder.Record(lord, text, subject.RulerPerson());
        LogService.LogInfo($"[EmpireCraft][流寇] {text}");
    }

    #endregion

    #region 每月

    public static void Tick()
    {
        if (World.world?.wars == null || !Rules.roving_enabled) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _at = -1d;
        }
        double now = World.world.getCurWorldTime();
        if (_at >= 0d && now >= _at && Date.getMonthsSince(_at) < 1) return;
        _at = now;
        var seen = new HashSet<long>();
        foreach (War war in World.world.wars.ToList())
        {
            if (war?.data == null || war.hasEnded()) continue;
            Kingdom rebel = war.getMainAttacker();
            if (!Alive(rebel) || !seen.Add(rebel.id) || Lord(rebel) is not Kingdom lord) continue;
            if (!Roving(rebel) && !Mark(rebel, lord)) continue;
            try { Month(rebel, lord); }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][流寇] {rebel.data.name} 月结失败: {exception.Message}");
            }
        }
    }

    private static void Month(Kingdom band, Kingdom lord)
    {
        var data = band.GetOrCreate();
        List<City> cities = band.cities?.Where(Alive).ToList() ?? new List<City>();
        if (cities.Count == 0) return;
        // 哗变的戍卒先往家乡打：到了家、走够了就成寻常流寇
        if (GarrisonMutiny.Home(band) is City home)
        {
            if (home.kingdom == band || GarrisonMutiny.Overdue(band))
            {
                GarrisonMutiny.Arrive(band);
                if (home.kingdom == band) Note(lord, string.Format(LM.Get("mutiny_home_history"), band.GetKingdomName(), home.GetCityName()), band);
            }
            else if (UnityEngine.Random.value < GarrisonMutiny.MarchChance && March(band, lord, cities, home)) return;
            else return;
        }
        else if (data.mutiny_home_city_id >= 0) GarrisonMutiny.Arrive(band);
        // 坐寇：握着打下的大城、兵强；或流窜够年头
        City big = data.roving_big_city >= 0 ? World.world.cities.get(data.roving_big_city) : null;
        bool holdsBig = Alive(big) && big.kingdom == band;
        Kingdom court = FrontSystem.Realm(lord) ?? lord;
        int years = World.world.getCurWorldTime() >= data.roving_since ? Date.getYearsSince(data.roving_since) : 0;
        if (Rules.Settles(holdsBig, CorpsSystem.Strength(band, true), CorpsSystem.Strength(court, false), years))
        {
            Settle(band, lord, holdsBig ? big : band.capital ?? cities[0]);
            return;
        }
        // 据着的城全被围：突围
        if (data.roving_breakouts < Rules.roving_breakouts && cities.All(Besieged) && UnityEngine.Random.value < Rules.roving_breakout_chance &&
            Breakout(band, lord, cities)) return;
        // 至多据几座城：弃离大军最远的；都城在弃的里头，先迁到大军近旁那座
        if (cities.Count <= Rules.roving_hold) return;
        TileZone camp = Main(band) is CorpsData main ? CorpsSystem.Zone(main) : null;
        Vector2 at = camp != null ? new Vector2(camp.x, camp.y) : cities[cities.Count - 1].city_center / 8f;
        List<City> order = cities.OrderBy(city => Vector2.Distance(at, city.city_center / 8f)).ToList();
        List<City> drop = order.Skip(Rules.roving_hold).ToList();
        if (band.capital == null || drop.Contains(band.capital)) band.setCapital(order[0]);
        foreach (City city in drop) Abandon(band, lord, city);
    }

    private static bool Besieged(City city) => FrontSystem.Besieged(CityPopulationSystem.Get(city));

    // 弃城：搜走存粮，城交给近旁与它交战的官军(四邻里城最多的一家)，没有就交原主
    private static void Abandon(Kingdom band, Kingdom lord, City city)
    {
        if (band.cities.Count <= 1) return;
        float food = MarketSystem.Stock(city, MarketSystem.Good.Food) * Rules.roving_strip_food;
        if (food >= 1f) PopulationEconomySystem.TakeFood(city, Mathf.FloorToInt(food));
        Kingdom to = Taker(band, lord, city);
        if (to == null) return;
        string name = city.data.name;
        city.joinAnotherKingdom(to, pCaptured: false, pRebellion: false);
        LogService.LogInfo($"[EmpireCraft][流寇] {band.data.name} 弃 {name}，城归 {to.data.name}");
    }

    private static Kingdom Taker(Kingdom band, Kingdom lord, City city)
    {
        Kingdom near = city.neighbours_cities?.Where(next => Alive(next) && next.kingdom != band && Alive(next.kingdom) && next.kingdom.isInWarWith(band))
            .GroupBy(next => next.kingdom).OrderByDescending(group => group.Count()).Select(group => group.Key).FirstOrDefault();
        return near ?? (Alive(lord) ? lord : null);
    }

    // 突围：冲向近旁守军单薄的城(先挑别的法理之地)，折损几成兵，被围的城弃掉
    private static bool Breakout(Kingdom band, Kingdom lord, List<City> cities)
    {
        float army = CorpsSystem.Strength(band, true);
        var titles = new HashSet<KingdomTitle>(cities.Select(city => city.GetTitle()).Where(title => title != null));
        City target = null;
        float best = float.MinValue;
        foreach (City city in cities)
        {
            if (city.neighbours_cities == null) continue;
            foreach (City next in city.neighbours_cities)
            {
                if (!Alive(next) || next.kingdom == band || !Alive(next.kingdom) || !next.kingdom.isInWarWith(band) || Besieged(next)) continue;
                float defenders = Defenders(next);
                if (!Rules.BreaksInto(defenders, army)) continue;
                float score = (next.GetTitle() is KingdomTitle title && !titles.Contains(title) ? 2f : 0f) - defenders / Mathf.Max(1f, army);
                if (score <= best) continue;
                best = score;
                target = next;
            }
        }
        if (target == null) return false;
        string from = cities[0].GetCityName(), to = target.GetCityName();
        if (!Move(band, lord, cities, target, Rules.roving_breakout_loss)) return false;
        band.GetOrCreate().roving_breakouts++;
        Note(lord, string.Format(LM.Get("roving_breakout_history"), band.GetKingdomName(), from, to), band);
        return true;
    }

    // 哗变的戍卒往家乡打：挑四邻里离家乡更近、守军单薄的城
    private static bool March(Kingdom band, Kingdom lord, List<City> cities, City home)
    {
        float army = CorpsSystem.Strength(band, true);
        Vector2 goal = home.city_center / 8f;
        float now = cities.Min(city => Vector2.Distance(goal, city.city_center / 8f));
        City target = null;
        float best = now;
        foreach (City city in cities)
        {
            if (city.neighbours_cities == null) continue;
            foreach (City next in city.neighbours_cities)
            {
                if (!Alive(next) || next.kingdom == band || !Alive(next.kingdom) || !next.kingdom.isInWarWith(band)) continue;
                float distance = next == home ? -1f : Vector2.Distance(goal, next.city_center / 8f);
                if (distance >= best || !Rules.BreaksInto(Defenders(next), army)) continue;
                best = distance;
                target = next;
            }
        }
        return target != null && Move(band, lord, cities, target, 0f);
    }

    // 弃了旧城转到新城：新城打下来，各军折几成兵、改驻新城往那边走，旧城弃掉
    private static bool Move(Kingdom band, Kingdom lord, List<City> cities, City target, float loss)
    {
        target.joinAnotherKingdom(band, pCaptured: true, pRebellion: true);
        if (target.kingdom != band) return false;
        foreach (CorpsData corps in CorpsSystem.Of(band).ToList())
        {
            if (loss > 0f) CorpsSystem.Casualties(corps, corps.strength * loss);
            corps.home_city_id = target.data.id;
            if (corps.task != "attack") corps.task = "retreat";
        }
        band.setCapital(target);
        foreach (City city in cities) Abandon(band, lord, city);
        return true;
    }

    // 守在这座城的兵：城主一家驻在城里各块地上的军
    private static float Defenders(City city)
    {
        var zones = new HashSet<int>(city.zones.Select(zone => zone.id));
        float total = 0f;
        foreach (CorpsData corps in CorpsSystem.Of(city.kingdom))
            if (corps.home_city_id == city.data.id || zones.Contains(corps.zone_id)) total += Mathf.Max(0f, corps.strength);
        return total;
    }

    // 据城称王：以大城为都，不再流窜
    private static void Settle(Kingdom band, Kingdom lord, City seat)
    {
        var data = band.GetOrCreate();
        data.roving_settled = World.world.getCurWorldTime();
        if (Alive(seat) && seat.kingdom == band && band.capital != seat) band.setCapital(seat);
        Note(lord, string.Format(LM.Get("roving_settled_history"), band.GetKingdomName(), seat?.GetCityName() ?? ""), band);
    }

    #endregion
}
