#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主亲自调兵(用户 2026-12-20 选「亲自调兵」)：以前开战后仗怎么打全归战线的现有规则，方略只给"先打谁"一个偏好。
//   attack 主攻：全国出征之军集中打一座敌城(军令，CorpsCommandSystem)；
//   hold   固守：本国一城留六成可战之兵(军令)；
//   order  手令：点一支军开去一城，本国的城驻守、敌城攻打(CorpsDirectOrders)。
// 军令、手令原本不存档，AI 下的记在席位里，读档后每月照旧挂回去；城下了、仗打完了、过了几年就作罢。
// 神力也下了军令的(另有一城)，让着神力，不再挂回
public static class AiRulerArmy
{
    private const double Year = 60d;
    private static readonly HashSet<string> Ids = new() { "attack", "hold", "order" };
    private static AiRulerReachRules Set => AiRulerBook.Rules.reach;

    public static bool Owns(string id) => Ids.Contains(id);

    private static City CityOf(long id)
    {
        City city = id < 0L ? null : World.world.cities.get(id);
        return city?.data == null || city.isRekt() || city.kingdom?.data == null ? null : city;
    }

    private static bool Foe(Kingdom self, City city) => city?.kingdom != null && city.kingdom != self && self.isInWarWith(city.kingdom);

    // 可攻的敌城：与本国城相邻的交战之国的城，守军少的、离都城近的在前；先打之国的排更前
    public static List<City> FrontCities(Kingdom self, int most)
    {
        if (!self.hasEnemies()) return new List<City>();
        var found = new HashSet<City>();
        foreach (City own in self.cities ?? new List<City>())
            if (own?.neighbours_cities != null)
                foreach (City near in own.neighbours_cities)
                    if (near?.data != null && !near.isRekt() && Foe(self, near)) found.Add(near);
        WorldTile home = self.capital?.getTile();
        return found.OrderByDescending(city => AiRulerBook.Aims(self, city.kingdom)).ThenBy(Garrison)
            .ThenBy(city => home == null || city.getTile() == null ? 0f : Toolbox.SquaredDistTile(home, city.getTile())).Take(most).ToList();
    }

    // 可守的本国城：挨着敌城的边城与都城
    public static List<City> HoldCities(Kingdom self, int most)
    {
        if (!self.hasEnemies()) return new List<City>();
        return (self.cities ?? new List<City>()).Where(city => city?.data != null && !city.isRekt() &&
                                                              (city == self.capital || city.neighbours_cities?.Any(near => Foe(self, near)) == true))
            .OrderByDescending(city => city == self.capital).ThenByDescending(city => city.neighbours_cities.Count(near => Foe(self, near))).Take(most).ToList();
    }

    // 城里城外的守军：那一国派在这一段的军
    private static float Garrison(City city) =>
        CorpsSystem.Of(city.kingdom).Where(corps => corps.sector_city_id == city.data.id || corps.home_city_id == city.data.id).Sum(corps => corps.strength);

    // 可调的军：不是乡勇、没在海上的
    public static List<CorpsData> Ready(Kingdom self) =>
        CorpsSystem.Of(self).Where(corps => !corps.militia && !corps.embarked && corps.strength >= 1f).OrderByDescending(corps => corps.strength).ToList();

    private static CorpsData CorpsOf(Kingdom self, long id) => id < 0L ? null : CorpsSystem.Of(self).Find(corps => corps.id == id);

    private static string Where(CorpsData corps) =>
        CityOf(corps.sector_city_id >= 0L ? corps.sector_city_id : corps.home_city_id)?.GetCityName() ?? "—";

    // ───────── 办不成的缘由 ─────────
    public static string Why(AiRulerSeat seat, AiRulerAct act, Kingdom self, string value, long pick)
    {
        if (!self.hasEnemies()) return "ai_ruler_why_no_war";
        switch (act.id)
        {
            case "attack":
                if (pick < 0L) return FrontCities(self, 1).Count > 0 ? null : "ai_ruler_why_no_front";
                return Foe(self, CityOf(pick)) ? null : "ai_ruler_why_not_foe_city";
            case "hold":
                if (pick < 0L) return null;
                return CityOf(pick) is { } own && own.kingdom == self ? null : "ai_ruler_why_city";
            case "order":
                if (Ready(self).Count == 0) return "ai_ruler_why_no_corps";
                if (pick < 0L) return null;
                City city = CityOf(pick);
                if (city == null || city.kingdom != self && !Foe(self, city)) return "ai_ruler_why_city";
                return CorpsOf(self, AiRulerRules.Number(value)) is { militia: false } ? null : "ai_ruler_why_no_corps";
        }
        return "diplomacy_reason_invalid";
    }

    // ───────── 去办 ─────────
    public static string Run(AiRulerSeat seat, AiRulerAct act, Kingdom self, AiRulerDeed deed)
    {
        City city = CityOf(deed.target_id);
        double now = World.world.getCurWorldTime();
        switch (act.id)
        {
            case "attack":
                deed.city = city.data.id;
                deed.target = city.GetCityName();
                deed.to = city.kingdom.GetKingdomName();
                if (CorpsCommandSystem.AttackCity(self) != city) CorpsCommandSystem.Command(self, city);
                if (CorpsCommandSystem.AttackCity(self) != city) return "diplomacy_reason_failed";
                (seat.attack_city, seat.orders_at) = (city.data.id, now);
                return null;
            case "hold":
                deed.city = city.data.id;
                deed.target = city.GetCityName();
                if (CorpsCommandSystem.HoldCity(self) != city) CorpsCommandSystem.Command(self, city);
                if (CorpsCommandSystem.HoldCity(self) != city) return "diplomacy_reason_failed";
                (seat.hold_city, seat.orders_at) = (city.data.id, now);
                return null;
            case "order":
                CorpsData corps = CorpsOf(self, AiRulerRules.Number(deed.value));
                deed.city = city.data.id;
                deed.target = CorpsSystem.Name(corps) + " › " + city.GetCityName();
                deed.to = city.kingdom == self ? LM.Get("ai_ruler_order_stay") : LM.Get("ai_ruler_order_strike");
                CorpsDirectOrders.Set(corps, city);
                seat.corps_orders[corps.id] = city.data.id;
                seat.orders_at = now;
                return null;
        }
        return "diplomacy_reason_invalid";
    }

    // ───────── 每月 ─────────
    // 读档后军令、手令都没了：照席位里记的挂回去；作废的清掉
    public static void Month(AiRulerSeat seat, Kingdom self)
    {
        if (seat.attack_city < 0L && seat.hold_city < 0L && seat.corps_orders.Count == 0) return;
        bool stale = !seat.Holds("war") || seat.orders_at >= 0d && World.world.getCurWorldTime() - seat.orders_at > Set.order_years * Year;
        if (seat.attack_city >= 0L)
        {
            City city = CityOf(seat.attack_city), now = CorpsCommandSystem.AttackCity(self);
            if (stale || !Foe(self, city) || now != null && now != city) seat.attack_city = -1L;
            else if (now == null) CorpsCommandSystem.Command(self, city);
        }
        if (seat.hold_city >= 0L)
        {
            City city = CityOf(seat.hold_city), now = CorpsCommandSystem.HoldCity(self);
            if (stale || city?.kingdom != self || !self.hasEnemies() || now != null && now != city) seat.hold_city = -1L;
            else if (now == null) CorpsCommandSystem.Command(self, city);
        }
        foreach ((long id, long at) in seat.corps_orders.ToList())
        {
            CorpsData corps = CorpsOf(self, id);
            City city = CityOf(at);
            if (stale || corps == null || city == null || city.kingdom != self && !Foe(self, city))
            {
                if (corps != null && CorpsDirectOrders.Target(self, corps)?.data?.id == at) CorpsDirectOrders.Clear(corps);
                seat.corps_orders.Remove(id);
            }
            else if (!CorpsDirectOrders.Has(corps)) CorpsDirectOrders.Set(corps, city);
        }
    }

    // ───────── 写进国情 ─────────
    public static string Options(AiRulerSeat seat, string id, Kingdom self)
    {
        int most = Set.front_cities;
        IEnumerable<string> items = id switch
        {
            "attack" => FrontCities(self, most).Select(city => AiRulerBrief.Say("front_city", city.data.id, AiRulerBrief.Plain(city.GetCityName()),
                AiRulerBrief.Plain(city.kingdom.GetKingdomName()), CorpsSystem.ShortStrength(Garrison(city)))),
            "hold" => HoldCities(self, most).Select(city => AiRulerBrief.Say("hold_city", city.data.id, AiRulerBrief.Plain(city.GetCityName()))),
            "order" => Ready(self).Take(Set.corps_listed).Select(corps => AiRulerBrief.Say("corps", corps.id, AiRulerBrief.Plain(CorpsSystem.Name(corps)),
                CorpsSystem.ShortStrength(corps.strength), AiRulerBrief.Plain(Where(corps)))),
            _ => Enumerable.Empty<string>()
        };
        string list = string.Join(LM.Get("list_separator"), items);
        string now = Standing(seat, self);
        return (list.Length > 0 ? AiRulerBrief.Say("options", list) : "") + (now.Length > 0 ? AiRulerBrief.Say("now", now) : "");
    }

    // 眼下奉着的军令(给 AI 看，也给地图、执政页用)
    public static string Standing(AiRulerSeat seat, Kingdom self)
    {
        var parts = new List<string>();
        if (CityOf(seat.attack_city) is { } attack) parts.Add(LM.Get("ai_ruler_act_attack") + " " + AiRulerBrief.Plain(attack.GetCityName()));
        if (CityOf(seat.hold_city) is { } hold) parts.Add(LM.Get("ai_ruler_act_hold") + " " + AiRulerBrief.Plain(hold.GetCityName()));
        if (seat.corps_orders.Count > 0) parts.Add(LM.Get("ai_ruler_act_order") + " " + seat.corps_orders.Count);
        return string.Join(LM.Get("list_separator"), parts);
    }
}
#endif
