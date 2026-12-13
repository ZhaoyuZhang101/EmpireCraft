using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems.WorldMap;

// 各地区(王国法理)的范围(WorldMaps/title_areas.json，由 Tools/WorldMap/title_areas_source.py 照现代行政区拼出来)：
// 用户 2026-12-13 "剧本法理还是和网上下载的真实地图做个叠加对比""不然真的很偏""直接把现代地图拿来叠加""然后去查历史名称就好了"。
// 以前法理的形状全靠各城按地形往外铺，城少的地方一座城领走半个中南半岛(河内领到泰国，占婆领到湄公河口)。
// 现在开局地块对照这份范围归位(见 WorldMapScenario.AlignTitleAreas)，名称按年代取(见 WorldMapRegion.TitleIn)
internal static class WorldMapTitleAreas
{
    private sealed class Area
    {
        public string region = "";
        public List<List<List<float[]>>> polygons = new();
        [JsonIgnore] public float west, south, east, north;
    }

    private sealed class FileData { public List<Area> areas = new(); }

    private static List<Area> _areas;

    private static List<Area> Areas
    {
        get
        {
            if (_areas != null) return _areas;
            _areas = new List<Area>();
            try
            {
                string path = Path.Combine(WorldMapData.Folder, "title_areas.json");
                if (File.Exists(path))
                    foreach (Area area in JsonConvert.DeserializeObject<FileData>(File.ReadAllText(path))?.areas ?? new List<Area>())
                        if (!string.IsNullOrEmpty(area?.region) &&
                            AdministrativeBoundaryRules.Bounds(area.polygons, out area.west, out area.south, out area.east, out area.north))
                            _areas.Add(area);
            }
            catch (Exception e) { LogService.LogWarning($"[EmpireCraft][世界地图] 法理范围读不出来: {e.Message}"); }
            return _areas;
        }
    }

    // 这一点在哪个地区的范围里(海上、没画范围的地方为 null)
    public static string At(float lon, float lat)
    {
        foreach (Area area in Areas)
            if (lon >= area.west && lon <= area.east && lat >= area.south && lat <= area.north &&
                AdministrativeBoundaryRules.Contains(area.polygons, lon, lat)) return area.region;
        return null;
    }

    // 一块地(中心 lon、lat，边长 side 度)算哪个地区：中心在范围里照中心，落在海上、缝里的(海岸、小岛)看四角与四边中点里最多的
    public static string Zone(float lon, float lat, float side)
    {
        if (At(lon, lat) is string center) return center;
        var votes = new Dictionary<string, int>();
        string best = null;
        float step = side * 0.4f;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0 || At(lon + dx * step, lat + dy * step) is not string region) continue;
            votes[region] = votes.TryGetValue(region, out int count) ? count + 1 : 1;
            if (best == null || votes[region] > votes[best]) best = region;
        }
        return best;
    }
}
