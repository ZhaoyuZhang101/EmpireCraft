using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.Terminal;

// 舆图镜头(/api/lens)：营建镜头按繁荣、军务镜头按驻军给各城着色，要每座城的几个数。
// 本国的城(连同帝国之主管得着账的流官行政区)一座一行：繁荣、安定、驻军、能不能就地募兵；看不清的城不给数(-1)。
// 管理员看全图各城。数在主线程备(同城卡)，手机先拿到 ready:false，隔一会儿再来取
public static partial class TerminalHost
{
    private const float LensSeconds = 4f;
    private const int MaxLensCities = 600;
    private static readonly ConcurrentDictionary<string, Seat> LensWant = new();
    private static readonly ConcurrentDictionary<string, (string json, DateTime at)> LensCache = new();

    private static TerminalServer.Reply LensReply(Seat seat)
    {
        bool known = LensCache.TryGetValue(seat.Token, out var cached);
        if (known && (DateTime.UtcNow - cached.at).TotalSeconds < LensSeconds) return TerminalServer.Reply.Json(cached.json);
        if (LensWant.Count < 32) LensWant[seat.Token] = seat;
        return TerminalServer.Reply.Json(known ? cached.json : "{\"ready\":false}");
    }

    // 主线程(见 RunTerrain)
    private static void RunLens()
    {
        if (LensWant.IsEmpty) return;
        if (LensCache.Count > 64) LensCache.Clear();
        foreach (string key in LensWant.Keys.ToList())
        {
            if (!LensWant.TryRemove(key, out Seat seat)) continue;
            JObject json;
            try
            {
                json = Lens(seat);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][终端] 备镜头出错: {exception.Message}");
                json = new JObject { ["ready"] = true, ["cities"] = new JArray() };
            }
            LensCache[key] = (json.ToString(Newtonsoft.Json.Formatting.None), DateTime.UtcNow);
        }
    }

    private static JObject Lens(Seat seat)
    {
        var rows = new JArray();
        var json = new JObject { ["ready"] = true, ["cities"] = rows };
        if (!WorldReady()) return json;
        bool god = AdminByToken.ContainsKey(seat.Token);
        Kingdom realm = seat.Realm;
        IEnumerable<City> cities;
        if (god) cities = World.world.cities;
        else if (realm?.data == null) return json;
        else cities = (realm.cities ?? new List<City>()).Concat(AuditCities(seat)).Distinct();

        // 各国军团眼下所在地块，按国一次查好
        var troopsAt = new Dictionary<Kingdom, Dictionary<int, float>>();
        foreach (City city in cities)
        {
            if (rows.Count >= MaxLensCities) break;
            if (city?.data == null || city.isRekt() || city.kingdom?.data == null) continue;
            bool own = !god && city.kingdom == realm;
            float control = god || city == city.kingdom.capital || !AdministrativeControlSystem.Known(city) ? 1f : AdministrativeControlSystem.Get(city);
            int clarity = god ? 0 : TerminalIntel.Clarity(control);
            var row = new JObject { ["id"] = city.getID().ToString() };
            if (clarity >= 2)
            {
                row["w"] = -1;
                rows.Add(row);
                continue;
            }
            row["w"] = Rough(CityConstructionSystem.Wealth(city) * 100f, clarity);
            row["s"] = Rough(CityStabilitySystem.Effective(city), clarity);

            if (!troopsAt.TryGetValue(city.kingdom, out var at))
            {
                at = new Dictionary<int, float>();
                foreach (CorpsData corps in CorpsSystem.Of(city.kingdom))
                    if (corps != null) at[corps.zone_id] = (at.TryGetValue(corps.zone_id, out float n) ? n : 0f) + corps.strength;
                troopsAt[city.kingdom] = at;
            }
            float troops = CorpsSystem.VirtualGarrison(city);
            if (city.zones != null)
                foreach (TileZone zone in city.zones)
                    if (zone != null && at.TryGetValue(zone.id, out float n)) troops += n;
            row["g"] = UnityEngine.Mathf.RoundToInt(troops);
            if (own) row["rec"] = CorpsSystem.ManualBlocker(realm, city, true) == null;
            rows.Add(row);
        }
        return json;
    }

    private static int Rough(float value, int clarity) =>
        clarity == 0 ? UnityEngine.Mathf.RoundToInt(value) : UnityEngine.Mathf.RoundToInt(value / 10f) * 10;
}
