using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 地图上点城的卡片(/api/city)：繁荣、政令、安定三条读数，人口、岁入(同上年比)、驻军、村镇厂区，主官与被参几回，
// 能办的事(营建、募兵、查账)。数在主线程备(同管理员看一国的数值)：手机先拿到 ready:false，隔一会儿再来取。
// 自家朝廷管得着的城才给细账，账目按政令清不清楚取整；管理员哪座城都看得清
public static partial class TerminalHost
{
    private const float CityCardSeconds = 3f;
    private const int MaxCityCardWant = 16;
    private static readonly ConcurrentDictionary<string, (Seat seat, long city)> CityCardWant = new();
    private static readonly ConcurrentDictionary<string, (string json, DateTime at)> CityCardCache = new();

    private static string CityCardKey(Seat seat, long city) => seat.Token + ":" + city;

    private static TerminalServer.Reply CityCardReply(Seat seat, string body)
    {
        if (!long.TryParse(Field(body, "id"), out long id)) return TerminalServer.Reply.Error(400, "bad_request");
        string key = CityCardKey(seat, id);
        bool known = CityCardCache.TryGetValue(key, out var cached);
        if (known && (DateTime.UtcNow - cached.at).TotalSeconds < CityCardSeconds) return TerminalServer.Reply.Json(cached.json);
        if (CityCardWant.Count < MaxCityCardWant) CityCardWant[key] = (seat, id);
        return TerminalServer.Reply.Json(known ? cached.json : "{\"ready\":false}");
    }

    // 主线程(见 RunTerrain)
    private static void RunCityCards()
    {
        if (CityCardWant.IsEmpty) return;
        if (CityCardCache.Count > 256) CityCardCache.Clear();
        foreach (string key in CityCardWant.Keys.ToList())
        {
            if (!CityCardWant.TryRemove(key, out var want)) continue;
            JObject json;
            try
            {
                json = CityCard(want.seat, want.city);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][终端] 备城卡出错: {exception.Message}");
                json = new JObject { ["ready"] = true, ["gone"] = true };
            }
            CityCardCache[key] = (json.ToString(Newtonsoft.Json.Formatting.None), DateTime.UtcNow);
        }
    }

    private static JObject CityCard(Seat seat, long id)
    {
        City city = World.world.cities.get(id);
        if (city?.data == null || city.isRekt()) return new JObject { ["ready"] = true, ["gone"] = true };
        bool god = AdminByToken.ContainsKey(seat.Token);
        Kingdom realm = seat.Realm;
        bool own = !god && realm != null && city.kingdom == realm;
        // 帝国之主管得着账的流官行政区的城也算朝廷的
        bool ruled = god || own || realm != null && AuditCities(seat).Contains(city);
        var json = new JObject { ["ready"] = true, ["id"] = id.ToString(), ["own"] = own, ["ruled"] = ruled };
        json["cap"] = city.kingdom?.capital == city;
        json["realm"] = AdminRealmName(city.kingdom);
        if (!ruled) return json;

        // 政令清不清楚：都城、管理员看得清；越远越糊
        float control = god || city == city.kingdom?.capital || !AdministrativeControlSystem.Known(city) ? 1f : AdministrativeControlSystem.Get(city);
        int clarity = god ? 0 : TerminalIntel.Clarity(control);
        json["clarity"] = clarity;

        float wealth = CityConstructionSystem.Wealth(city) * 100f, reach = AdministrativeControlSystem.Get(city) * 100f,
            calm = CityStabilitySystem.Effective(city);
        json["meters"] = new JArray
        {
            Meter("prosperity", wealth, "x_flourish", "g", clarity),
            Meter("reach", reach, "x_govern", "i", clarity),
            Meter("calm", calm, "k_trust", calm < 40f ? "b" : "o", clarity)
        };

        var figs = new JArray();
        figs.Add(new JArray("people", Vague(city.getPopulationPeople(), clarity), "k_people"));
        long income = YearIncome(city);
        var incomeFig = new JArray("income", Vague(income, clarity), "k_treasury");
        // 同上年岁计比：少了两成以上标红(奏报里"岁入见少"的那一档是两成五)
        if (!god && seat.CityIncome.TryGetValue(id, out long before) && before >= TaxFallFloor && clarity < 2)
        {
            double change = (income - before) / (double)before;
            if (Math.Abs(change) >= 0.1d) incomeFig.Add(Mathf.RoundToInt((float)change * 10f));
        }
        figs.Add(incomeFig);
        // 驻军：本国各军眼下在这座城辖地里的人数，加上城里的守兵
        float troops = CorpsSystem.VirtualGarrison(city);
        if (city.kingdom != null && city.zones != null)
        {
            var zones = new HashSet<int>(city.zones.Where(zone => zone != null).Select(zone => zone.id));
            foreach (CorpsData corps in CorpsSystem.Of(city.kingdom))
                if (corps != null && zones.Contains(corps.zone_id)) troops += corps.strength;
        }
        figs.Add(new JArray("garrison", clarity >= 2 ? "?" : CorpsSystem.ShortStrength(troops), "k_army"));
        figs.Add(new JArray("villages", RuralSettlementSystem.InCity(city).Count, "x_village"));
        figs.Add(new JArray("factories", FactorySystem.Count(city), "x_factory"));
        json["figs"] = figs;

        PersonView leader = city.LeaderPerson();
        if (leader.Exists && leader.Alive)
            json["leader"] = new JObject
            {
                ["name"] = leader.Name, ["age"] = leader.Age, ["hits"] = god ? 0 : Hits(seat, leader.Id),
                ["look"] = Look(leader, city.kingdom), ["pid"] = Pid(leader)
            };

        // 能办的事：营建、募兵只办本国的城；查账朝廷管得着的都行
        if (own)
        {
            json["build"] = true;
            string blocker = CorpsSystem.ManualBlocker(realm, city, true);
            var recruit = new JObject
            {
                ["size"] = CorpsSystem.ShortStrength(CorpsSystem.ManualSize(realm, city)),
                ["cost"] = MoneyDisplay.Format(CorpsSystem.ManualCost(realm, city))
            };
            if (blocker != null) recruit["off"] = LM.Get(blocker);
            json["recruit"] = recruit;
        }
        return json;
    }

    private static JObject Meter(string key, float value, string icon, string tone, int clarity)
    {
        var meter = new JObject { ["k"] = key, ["icon"] = icon, ["tone"] = tone };
        // 看不清的只给个大概档(十位)，再糊就不给数
        if (clarity == 0) meter["v"] = Mathf.RoundToInt(value);
        else if (clarity == 1) meter["v"] = Mathf.RoundToInt(value / 10f) * 10;
        else meter["v"] = -1;
        return meter;
    }

    private static JToken Vague(long value, int clarity) =>
        clarity == 0 ? value : clarity == 1 ? TerminalIntel.RoundSig(value, 2) : (JToken)"?";
}
