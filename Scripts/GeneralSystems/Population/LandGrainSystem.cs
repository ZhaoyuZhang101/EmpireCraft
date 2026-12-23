using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 按粮食定人口：以前人口上限只看一城有多少块宜居地，山间零碎的地和大平原养的人一样多，地块多的边远地方几百年后就反超了平原。
// 现在一座城的上限乘上"一块宜居地税后留下多少粮 ÷ 全天下平均"：
//   粮 = 各地块按地形的产量 × 连片平原，掺上开局时的人烟底子(CityPopulationData.founding_people，剧本给的，没有的图只看地形)，
//   再 × 农具(FarmlandSystem.Productivity)，扣掉交国家粮仓的那几成；
//   富裕的加成仍在民居上限里(见 NoCommonersPatch)。数在 LandGrainRules.json。
// 每年分帧算一轮，倍数记在城上(CityPopulationData.land_grain)慢慢挪；开局、新建的城直接到位。
public static class LandGrainSystem
{
    // 平原连不连片按 4×4 块地一格粗看，取自己连同四周共九格；一帧算几座城
    private const int Block = 4, PerFrame = 4;
    // 建城不到这么多年的直接到位
    private const int FreshYears = 3;

    private static readonly Queue<City> Pending = new();
    private static readonly List<(City city, float grain, float livable, float tools, float levied)> Done = new();
    private static readonly Dictionary<int, (float flat, int total)> Blocks = new();
    private static MapBox _world;
    private static int _year = int.MinValue;
    private static float _mean;

    private static bool Active => LandGrainRules.Config.enabled && CityPopulationSystem.AbstractPopulationEnabled;

    // 人口上限的倍数
    public static float Factor(City city)
    {
        if (city?.data == null || !Active) return 1f;
        float value = city.GetOrCreate().population?.land_grain ?? 0f;
        return value > 0f ? value : 1f;
    }

    // 一格地产多少粮；flat：算几格平地(看连不连片)
    public static float Tile(WorldTile tile, out float flat)
    {
        flat = 0f;
        TileTypeBase type = tile?.Type, main = tile?.main_type;
        if (type == null) return 0f;
        LandGrainRules rules = LandGrainRules.Config;
        if (PlateauTerrain.IsPlateau(main))
        {
            if (ReferenceEquals(main, PlateauTerrain.Alpine)) return 0f;
            if (ReferenceEquals(main, PlateauTerrain.Steppe)) return rules.steppe;
            flat = 1f;
            return rules.loess;
        }
        // 路、田、墙铺在上面的看底下的地面
        int kinds = LandKinds.Of(type) | (main == null ? 0 : LandKinds.Of(main) & LandKinds.Rough);
        if ((kinds & (LandKinds.Water | LandKinds.Lava | LandKinds.Infernal | LandKinds.Sand)) != 0) return 0f;
        if ((kinds & LandKinds.Rough) != 0)
            return type.mountains || type.summit || main != null && (main.mountains || main.summit) ? 0f : rules.hills;
        bool lowland = main?.id == "soil_low";
        float soil;
        switch (type.biome_id)
        {
            case "biome_desert":
            case "biome_wasteland": return 0f;
            case "biome_permafrost": return rules.frozen;
            case "biome_swamp": return rules.swamp;
            case "biome_jungle": return rules.jungle;
            case "biome_savanna": soil = rules.savanna; break;
            default: soil = lowland ? rules.low : main?.id == "soil_high" ? rules.high : 0f; break;
        }
        flat = soil <= 0f ? 0f : lowland ? 1f : main?.id == "soil_high" ? rules.high_flat : 0f;
        return soil;
    }

    // 剧本开局盖房、定容量之前先算好(见 WorldMapScenario.TickDevelop)
    public static void Prepare()
    {
        if (!Active || World.world?.cities == null) return;
        Begin();
        // 剧本摆好的人口就是这座城的底子
        foreach (City city in Pending)
        {
            if (city?.data == null || city.GetOrCreate().population is not { } data) continue;
            data.founding_people = CityPopulationSystem.GetTotal(city);
            data.land_grain = 0f;
        }
        while (Pending.Count > 0) Measure(Pending.Dequeue());
        Finish();
    }

    public static void Tick()
    {
        if (!Active || World.world?.cities == null) return;
        if (!ReferenceEquals(_world, World.world))
        {
            Pending.Clear();
            Done.Clear();
            _mean = 0f;
            Begin();
        }
        else if (Pending.Count == 0 && Date.getCurrentYear() != _year) Begin();
        if (Pending.Count == 0) return;
        for (int i = 0; i < PerFrame && Pending.Count > 0; i++) Measure(Pending.Dequeue());
        if (Pending.Count == 0) Finish();
    }

    private static void Begin()
    {
        _world = World.world;
        _year = Date.getCurrentYear();
        Pending.Clear();
        Done.Clear();
        Blocks.Clear();
        foreach (City city in World.world.cities.list) Pending.Enqueue(city);
    }

    private static void Measure(City city)
    {
        if (city?.data == null || city.isRekt() || city.zones == null || city.kingdom == null || city.kingdom.wild) return;
        float livable = TerrainSystem.CityLivability(city);
        if (livable <= 0f) return;
        LandGrainRules rules = LandGrainRules.Config;
        float grain = 0f;
        foreach (TileZone zone in city.zones)
            if (zone != null) grain += TerrainSystem.Grain(zone).grain * rules.Plain(PlainAround(zone));
        CityPopulationData data = city.GetOrCreate().population;
        // 旧存档没记开局人口：剧本开局时另给的容量就是当时住房装不下的人，差不多就是开局人口
        if (data != null && data.founding_people < 0f)
            data.founding_people = Date.getYearsSince(city.data.created_time) < FreshYears ? 0f : Mathf.Max(0f, data.brush_capacity);
        Done.Add((city, grain, livable, FarmlandSystem.Productivity(city), GranarySystem.LevyRate(city)));
    }

    private static float PlainAround(TileZone zone)
    {
        int bx = zone.x / Block, by = zone.y / Block, total = 0;
        float flat = 0f;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (bx + dx < 0 || by + dy < 0) continue;
                (float blockFlat, int blockTotal) = BlockAt(bx + dx, by + dy);
                flat += blockFlat;
                total += blockTotal;
            }
        return total == 0 ? 0f : flat / total;
    }

    private static (float flat, int total) BlockAt(int bx, int by)
    {
        int key = by * 65536 + bx;
        if (Blocks.TryGetValue(key, out var hit)) return hit;
        int total = 0;
        float flat = 0f;
        for (int y = by * Block; y < (by + 1) * Block; y++)
            for (int x = bx * Block; x < (bx + 1) * Block; x++)
            {
                TileZone zone = World.world.zone_calculator.getZone(x, y);
                if (zone?.tiles == null) continue;
                flat += TerrainSystem.Grain(zone).flat;
                total += zone.tiles.Length;
            }
        return Blocks[key] = (flat, total);
    }

    private static float Founding(City city) => city?.data == null ? 0f : city.GetOrCreate().population?.founding_people ?? 0f;

    private static void Finish()
    {
        LandGrainRules rules = LandGrainRules.Config;
        // 有开局人口的城平均一块宜居地住多少人
        float founders = 0f, settled = 0f;
        foreach (var entry in Done)
        {
            float people = Founding(entry.city);
            if (people <= 0f) continue;
            founders += people;
            settled += entry.livable;
        }
        var weights = new List<(float yield, float weight)>(Done.Count);
        foreach (var entry in Done)
        {
            float people = Founding(entry.city);
            float crowd = founders <= 0f ? -1f : people <= 0f ? 1f : people / entry.livable * settled / founders;
            weights.Add((rules.Yield(entry.grain, entry.livable, crowd, entry.tools, entry.levied), entry.livable));
        }
        _mean = rules.Mean(weights);
        int count = 0;
        float least = float.MaxValue, most = 0f;
        for (int i = 0; i < Done.Count; i++)
        {
            City city = Done[i].city;
            if (_mean <= 0f || city?.data == null || city.isRekt()) continue;
            CityPopulationData data = city.GetOrCreate().population;
            if (data == null) continue;
            float target = rules.Factor(weights[i].yield, _mean);
            if (data.land_grain <= 0f)
                data.land_grain = Date.getYearsSince(city.data.created_time) < FreshYears ? target : rules.Step(1f, target);
            else data.land_grain = rules.Step(data.land_grain, target);
            count++;
            least = Mathf.Min(least, data.land_grain);
            most = Mathf.Max(most, data.land_grain);
        }
        if (count > 0)
            LogService.LogInfo($"[EmpireCraft][粮食人口] {count} 城，每块宜居地平均产粮 {_mean:0.###}，人口上限倍数 {least:0.##}～{most:0.##}");
        Done.Clear();
        Blocks.Clear();
    }
}
