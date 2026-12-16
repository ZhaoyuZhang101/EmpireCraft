using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 料理国事：地图压格(军务、诸道共用)与军务页。战局 → 挑将 → 打法 → 发令
public static partial class TerminalHost
{
    private const int FieldReach = 20, FieldPicks = 5, FieldRows = 8;

    // 一块地方压成网页画得出的格子：who 给每块地一个编号(负数不画)。runs 是 [行, 起点, 长, 编号]…，行从上往下
    private static (int wide, int high, JArray runs) GridRuns(int x0, int y0, int x1, int y1, int step, IEnumerable<(int x, int y, int who)> zones)
    {
        int wide = (x1 - x0) / step + 3, high = (y1 - y0) / step + 3;
        var grid = new int[wide * high];
        foreach ((int x, int y, int who) in zones)
            if (who >= 0 && x >= x0 && x <= x1 && y >= y0 && y <= y1) grid[(high - 2 - (y - y0) / step) * wide + (x - x0) / step + 1] = who + 1;
        var runs = new JArray();
        for (int y = 0; y < high; y++)
            for (int x = 0; x < wide;)
            {
                int who = grid[y * wide + x], from = x;
                while (x < wide && grid[y * wide + x] == who) x++;
                if (who <= 0) continue;
                runs.Add(y);
                runs.Add(from);
                runs.Add(x - from);
                runs.Add(who - 1);
            }
        return (wide, high, runs);
    }

    // 打法的叫法：守城叫固守、驰援，攻城叫稳攻、急攻
    private static string TacticName(string tactic, bool attacking) => LM.Get("tst_tac_" + tactic + (attacking ? "_atk" : ""));

    private static bool OurSide(Kingdom realm, Kingdom kingdom) => kingdom != null && FrontSystem.Realm(kingdom) == FrontSystem.Realm(realm);

    private static bool Fighting(CorpsData corps) => corps.task is "attack" or "defend";

    // 守不住的城：我方守、战况已过六成
    private static City FrontLosing(Kingdom realm)
    {
        foreach (FrontSystem.BattleView battle in FrontSystem.Battles.Values)
        {
            if (battle.ratio < 0.6f || !OurSide(realm, World.world.kingdoms.get(battle.defender_id))) continue;
            City city = World.world.cities.get(battle.city_id);
            if (city?.data != null && !city.isRekt()) return city;
        }
        return null;
    }

    private static List<(City city, FrontSystem.BattleView battle, bool attacking)> OurBattles(Seat seat)
    {
        var list = new List<(City city, FrontSystem.BattleView battle, bool attacking)>();
        foreach (FrontSystem.BattleView battle in FrontSystem.Battles.Values)
        {
            City city = World.world.cities.get(battle.city_id);
            if (city?.data == null || city.isRekt()) continue;
            bool attacking = OurSide(seat.Realm, World.world.kingdoms.get(battle.attacker_id));
            if (attacking || OurSide(seat.Realm, World.world.kingdoms.get(battle.defender_id))) list.Add((city, battle, attacking));
        }
        return list.OrderByDescending(entry => entry.battle.attack + entry.battle.defend).ToList();
    }

    // pick：看哪座城的战局；who：派哪一军
    private static JObject FieldJson(Seat seat, string pick, string who)
    {
        Kingdom realm = seat.Realm;
        var battles = OurBattles(seat);
        List<CorpsData> corps = CorpsSystem.Of(realm).Where(item => item.strength >= 1f && CorpsSystem.Zone(item) != null).ToList();
        var json = new JObject
        {
            ["wars"] = Wars(seat).Count, ["men"] = corps.Sum(item => Mathf.RoundToInt(item.strength)), ["corps"] = corps.Count,
            ["unpaid"] = CorpsSystem.Unpaid(realm), ["bill"] = CorpsSystem.MonthlyBill(realm), ["refit"] = RefitJson(seat)
        };
        var writs = new JArray();
        foreach (Writ writ in seat.Writs.Where(writ => !writ.Quiet)) writs.Add(new JObject { ["text"] = writ.Text, ["left"] = Math.Max(0, writ.Due - MonthNow()) });
        json["writs"] = writs;

        // 看哪里：正在打的在前，再是敌国离得近的城
        List<City> places = battles.Select(entry => entry.city).ToList();
        City capital = realm.capital ?? realm.cities?.FirstOrDefault();
        if (places.Count < FieldPicks && realm.hasEnemies() && capital?.getTile()?.zone is { } heart)
        {
            IEnumerable<City> enemies = realm.getWars().Where(war => war?.data != null && !war.hasEnded())
                .Select(war => war.isAttacker(realm) ? war.main_defender : war.main_attacker).Where(foe => Standing(foe) && !Unnoticed(seat, foe)).Distinct().SelectMany(LiveCities);
            places.AddRange(enemies.Where(city => !places.Contains(city) && city.getTile()?.zone != null)
                .OrderBy(city => corps.Count == 0 ? CorpsSystem.ZoneDistance(city.getTile().zone, heart) : corps.Min(item => CorpsSystem.ZoneDistance(CorpsSystem.Zone(item), city.getTile().zone)))
                .Take(FieldPicks - places.Count).ToList());
        }
        City chosen = places.FirstOrDefault(city => city.data.id.ToString() == pick) ?? places.FirstOrDefault();
        TileZone goal = chosen?.getTile()?.zone;
        var rows = new JArray();
        if (goal == null)
        {
            foreach (CorpsData item in corps.OrderByDescending(item => item.strength).Take(FieldRows)) rows.Add(CorpsRow(seat, item));
            json["rows"] = rows;
            return Spoken(json, CourtMinister(seat, OfficerPowerType.军事, "tst_t_war", "general"), "calm", LM.Get(corps.Count == 0 ? "tst_say_noarmy" : "tst_say_peace"));
        }
        (City _, FrontSystem.BattleView battle, bool attacking) = battles.FirstOrDefault(entry => entry.city == chosen);
        bool ours = battle != null ? !attacking : OurSide(realm, chosen.kingdom);
        json["pick"] = chosen.data.id.ToString();
        var spots = new JArray();
        foreach (City city in places.Take(FieldPicks))
            spots.Add(new JObject { ["id"] = city.data.id.ToString(), ["n"] = city.GetCityName(), ["ours"] = OurSide(realm, city.kingdom), ["hot"] = battles.Any(entry => entry.city == city) });
        json["places"] = spots;
        json["map"] = FieldMap(seat, chosen, corps);

        // 战况
        float own = battle == null ? 0f : attacking ? battle.attack : battle.defend, foe = battle == null ? Garrison(chosen) : attacking ? battle.defend : battle.attack;
        Kingdom enemy = battle != null ? World.world.kingdoms.get(attacking ? battle.defender_id : battle.attacker_id) : chosen.kingdom;
        json["state"] = new JObject
        {
            ["own"] = Mathf.RoundToInt(own), ["foe"] = Mathf.RoundToInt(foe), ["odds"] = battle == null ? -1 : Mathf.RoundToInt(StateAffairsRules.Odds(own, foe) * 100f),
            ["attack"] = !ours, ["name"] = chosen.GetCityName(), ["enemy"] = DipName(enemy)
        };

        // 挑将：已在阵前的最先，其余先到的在前，战力弱的往后让(满战力比零战力约抵一年路程)
        float top = Mathf.Max(1f, corps.Select(FrontSystem.Effective).DefaultIfEmpty(1f).Max());
        bool There(CorpsData item) => item.sector_city_id == chosen.data.id && Fighting(item);
        float Wait(CorpsData item) => WritMonths(seat, item) + CorpsSystem.MarchMonths(item, goal) - FrontSystem.Effective(item) / top * 12f;
        List<CorpsData> able = corps.Where(item => item.order_id < 0).OrderByDescending(There).ThenBy(Wait).Take(FieldPicks).ToList();
        CorpsData led = able.FirstOrDefault(item => item.id.ToString() == who) ?? able.FirstOrDefault();
        float best = able.Count == 0 ? 1f : Mathf.Max(1f, able.Max(FrontSystem.Effective));
        foreach (CorpsData item in able)
        {
            JObject row = CorpsRow(seat, item);
            row["power"] = Mathf.RoundToInt(FrontSystem.Effective(item) / best * 100f);
            row["months"] = WritMonths(seat, item) + CorpsSystem.MarchMonths(item, goal);
            row["there"] = There(item);
            rows.Add(row);
        }
        json["rows"] = rows;
        json["led"] = led?.id.ToString();
        if (led == null) return json;
        bool inside = battle != null && led.sector_city_id == chosen.data.id && Fighting(led);
        float fresh = FrontSystem.Effective(led) * FrontSystem.Firepower(realm, led);
        var tactics = new JArray();
        foreach (KeyValuePair<string, TacticRule> pair in StateAffairsRules.Config.tactics)
        {
            TacticRule rule = pair.Value;
            // 已在阵中的按它自己那一份换算，援军的添上去
            float mine = Mathf.Max(0f, own - (inside ? fresh * CorpsTactics.Power(led, !ours) : 0f)) + fresh * (ours ? rule.defend : rule.attack);
            tactics.Add(new JObject
            {
                ["id"] = pair.Key, ["odds"] = Mathf.RoundToInt(StateAffairsRules.Odds(mine, foe) * 100f), ["own"] = Mathf.RoundToInt((rule.own_loss - 1f) * 100f),
                ["foe"] = Mathf.RoundToInt((rule.foe_loss - 1f) * 100f), ["haste"] = rule.haste, ["rout"] = Mathf.RoundToInt(rule.rout * 100f)
            });
        }
        json["tactics"] = tactics;
        return json;
    }

    // 补员：缺多少兵、多少钱
    private static JObject RefitJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        RefitRule rule = StateAffairsRules.Config.refit;
        float missing = CorpsSystem.Of(realm).Where(item => !item.militia && item.order_id < 0).Sum(item => Mathf.Max(0f, item.full - item.strength));
        int price = StateAffairsRules.RefitPrice(rule, missing), wait = AffairsWait(seat, "refit", rule.wait_months);
        return new JObject
        {
            ["missing"] = Mathf.RoundToInt(missing), ["cost"] = price,
            ["off"] = wait > 0 ? DipF("tst_wait", wait) : missing < 1f ? LM.Get("tst_full") : CorpsSystem.Unpaid(realm) ? LM.Get("tst_unpaid") : price > realm.GetMoney() ? LM.Get("tst_poor") : null
        };
    }

    // 敌城眼下有多少守兵：城里驻的各军(没有的按守城的兵)
    private static float Garrison(City city)
    {
        float held = CorpsSystem.Of(city.kingdom).Where(item => item.sector_city_id == city.data.id || CorpsSystem.Zone(item)?.city == city).Sum(FrontSystem.Effective);
        return held > 0f ? held : city.countWarriors() * 0.5f;
    }

    private static JObject CorpsRow(Seat seat, CorpsData corps)
    {
        PersonView general = CorpsSystem.GeneralView(corps);
        string tactic = CorpsTactics.Of(corps);
        City goal = CorpsDirectOrders.Target(seat.Realm, corps);
        return new JObject
        {
            ["id"] = corps.id.ToString(), ["n"] = TerminalIntel.Strip(CorpsSystem.Name(corps)), ["general"] = general.Exists ? general.Name : "",
            ["look"] = general.Exists ? Look(general, seat.Realm) : LookText(true, 38, "general", seat.Realm), ["kin"] = general.Identity?.id.ToString() ?? "corps" + corps.id,
            ["men"] = Mathf.RoundToInt(corps.strength), ["full"] = Mathf.RoundToInt(corps.full), ["org"] = Mathf.RoundToInt(corps.org), ["task"] = MilTask(seat.Realm, corps),
            ["busy"] = Fighting(corps), ["order"] = goal == null ? null : goal.GetCityName() + (tactic == null ? "" : " · " + TacticName(tactic, !OurSide(seat.Realm, goal.kingdom)))
        };
    }

    // 战场一角：以那座城为中心，各国的地各一色，双方的军各是一块牌子
    private static JObject FieldMap(Seat seat, City city, List<CorpsData> own)
    {
        Kingdom realm = seat.Realm;
        TileZone center = city.getTile().zone;
        int x0 = Math.Max(0, center.x - FieldReach), x1 = center.x + FieldReach, y0 = Math.Max(0, center.y - FieldReach / 2 - 2), y1 = center.y + FieldReach / 2 + 2;
        var realms = new List<Kingdom>();
        var cells = new List<(int x, int y, int who)>();
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                TileZone zone = World.world.zone_calculator.getZone(x, y);
                if (zone?.centerTile == null) continue;
                Kingdom holder = zone.city?.data == null ? null : FrontSystem.Controller(zone) ?? zone.city.kingdom;
                if (holder == null || Unnoticed(seat, holder) && !OurSide(realm, holder))
                {
                    if (zone.centerTile.Type.ground) cells.Add((x, y, 0));
                    continue;
                }
                int index = realms.IndexOf(holder);
                if (index < 0)
                {
                    index = realms.Count;
                    realms.Add(holder);
                }
                cells.Add((x, y, index + 1));
            }
        (int wide, int high, JArray runs) = GridRuns(x0, y0, x1, y1, 1, cells);
        float X(TileZone zone) => zone.x - x0 + 1.5f;
        float Y(TileZone zone) => high - 1.5f - (zone.y - y0);
        bool Inside(TileZone zone) => zone != null && zone.x >= x0 && zone.x <= x1 && zone.y >= y0 && zone.y <= y1;
        JObject Mark(CorpsData corps, bool foe)
        {
            TileZone zone = CorpsSystem.Zone(corps), target = FrontSystem.TargetZone(corps);
            var mark = new JObject { ["id"] = corps.id.ToString(), ["x"] = X(zone), ["y"] = Y(zone), ["men"] = Mathf.RoundToInt(corps.strength), ["foe"] = foe };
            if (target != null && target != zone && CorpsSystem.ZoneDistance(zone, target) >= 2f)
            {
                mark["tx"] = X(target);
                mark["ty"] = Y(target);
            }
            return mark;
        }
        var marks = new JArray();
        foreach (CorpsData corps in own.Where(corps => Inside(CorpsSystem.Zone(corps))).OrderByDescending(corps => corps.strength).Take(6)) marks.Add(Mark(corps, false));
        foreach (CorpsData corps in realms.Where(other => !OurSide(realm, other) && realm.isInWarWith(other)).SelectMany(CorpsSystem.Of)
                     .Where(corps => corps.strength >= 1f && Inside(CorpsSystem.Zone(corps))).OrderByDescending(corps => corps.strength).Take(6))
            marks.Add(Mark(corps, true));
        var towns = new JArray();
        foreach (City town in realms.SelectMany(LiveCities).Where(town => Inside(town.getTile()?.zone)).OrderByDescending(town => town == city).ThenByDescending(town => town.zones?.Count ?? 0).Take(9))
            towns.Add(new JObject { ["id"] = town.data.id.ToString(), ["n"] = town.GetCityName(), ["x"] = X(town.getTile().zone), ["y"] = Y(town.getTile().zone), ["cap"] = town == town.kingdom.capital });
        var sides = new JArray { new JObject { ["side"] = "wild" } };
        foreach (Kingdom other in realms) sides.Add(new JObject { ["n"] = DipName(other), ["side"] = OurSide(realm, other) ? "own" : realm.isInWarWith(other) ? "foe" : "other" });
        return new JObject { ["w"] = wide, ["h"] = high, ["runs"] = runs, ["marks"] = marks, ["cities"] = towns, ["realms"] = sides };
    }
}
