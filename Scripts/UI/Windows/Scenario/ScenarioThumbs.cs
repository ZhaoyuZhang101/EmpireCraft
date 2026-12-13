using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 剧本的小地图(世界地图窗口)：地形取稀了的地表网格，各国从自己的城往外在陆地上铺开、按剧本编辑器里那套颜色着色。
// 只看个大概，不是开局的实际国界；自定剧本存过预览图的直接用预览图。画好的留着
public static class ScenarioThumbs
{
    private const int Stride = 3;
    // 一座城往外至多铺这么多度，再远是无人之地
    private const float Reach = 5f;

    private static Color32[] _terrain;
    private static bool[] _land;
    private static int _cols, _rows;
    private static float _lon0, _lat0, _step;
    private static readonly Dictionary<string, Sprite> Drawn = new();

    // 重读过自定剧本的列表：它们画好的作废(预设不会变)
    public static void Forget()
    {
        foreach (string key in Drawn.Keys.Where(key => key.StartsWith("custom/")).ToList())
        {
            if (Drawn[key] != null)
            {
                Object.Destroy(Drawn[key].texture);
                Object.Destroy(Drawn[key]);
            }
            Drawn.Remove(key);
        }
    }

    private static bool Terrain()
    {
        if (_terrain != null) return true;
        // 正用着导入的地图时取不到地球的网格，等换回来再画
        return !EarthTerrain.Imported && EarthTerrain.Preview(Stride, out _terrain, out _land, out _cols, out _rows, out _lon0, out _lat0, out _step);
    }

    // 剧本里有名有姓的国家所在的那一块，width×height 格
    public static Sprite Of(WorldMapEra era, int width, int height)
    {
        string key = $"{era.id}|{width}x{height}";
        if (Drawn.TryGetValue(key, out Sprite done) && done != null) return done;
        if (era.Custom && Saved(era) is Sprite saved) return Drawn[key] = saved;
        if (WorldMapImporter.Uses(era) || !Terrain()) return null;
        Dictionary<WorldMapCity, WorldMapPolity> owners = Owners(era);
        if (owners.Count == 0) return null;
        // 去掉两头各百分之三的零星远地，免得一座孤城把图拉得太宽
        List<float> lon = owners.Keys.Select(city => city.lon).OrderBy(value => value).ToList(), lat = owners.Keys.Select(city => city.lat).OrderBy(value => value).ToList();
        int skip = lon.Count * 3 / 100;
        float west = lon[skip] - 4f, east = lon[lon.Count - 1 - skip] + 4f, south = lat[skip] - 4f, north = lat[lat.Count - 1 - skip] + 4f;
        float degrees = Mathf.Max((east - west) / width, (north - south) / height);
        return Drawn[key] = Draw(owners, (west + east) / 2f - degrees * width / 2f, (south + north) / 2f - degrees * height / 2f, degrees, width, height, null);
    }

    // 剧本放进某个地图范围里的样子；宽 width 格，高按范围来
    public static Sprite In(WorldMapEra era, WorldMapFrame frame, Vector2Int size, int width)
    {
        if (frame == null || size.x <= 0 || size.y <= 0) return null;
        if (WorldMapImporter.Uses(era)) return Of(era, width, width * size.y / size.x);
        string key = $"{era.id}|{frame.id}|{size.x}x{size.y}|{width}";
        if (Drawn.TryGetValue(key, out Sprite done) && done != null) return done;
        if (!Terrain()) return null;
        frame.Bounds(size, out float bottom, out float tile);
        return Drawn[key] = Draw(Owners(era), frame.west, bottom, tile * size.x * 64f / width, width, Mathf.Max(1, width * size.y / size.x), frame);
    }

    private static Sprite Saved(WorldMapEra era)
    {
        string path = Path.Combine(era.folder, "preview.png");
        if (!File.Exists(path)) return null;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        if (ImageConversion.LoadImage(texture, File.ReadAllBytes(path))) return Wrap(texture);
        Object.Destroy(texture);
        return null;
    }

    private static Sprite Wrap(Texture2D texture) =>
        Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 1f);

    // 哪座城归哪国：先看点名的，再看认领了所在地区的，几国都认领的归最近的都城(同 ScenarioEditing.OwnerOf)；没主的不列
    private static Dictionary<WorldMapCity, WorldMapPolity> Owners(WorldMapEra era)
    {
        var owners = new Dictionary<WorldMapCity, WorldMapPolity>();
        Dictionary<string, WorldMapCity> cities = (era.OwnWorld ? era.cities : WorldMapData.BuiltinCities).Where(city => city.ActiveIn(era.year))
            .GroupBy(city => city.id).ToDictionary(group => group.Key, group => group.First());
        foreach (WorldMapPolity polity in era.polities)
            foreach (string id in (polity.cities ?? new List<string>()).Append(polity.capital))
                if (!string.IsNullOrEmpty(id) && cities.TryGetValue(id, out WorldMapCity city) && !owners.ContainsKey(city))
                    owners[city] = polity;
        var claims = new Dictionary<string, List<(WorldMapPolity polity, WorldMapCity seat)>>();
        foreach (WorldMapPolity polity in era.polities)
        {
            if (polity.regions == null || !cities.TryGetValue(polity.capital ?? "", out WorldMapCity seat)) continue;
            foreach (string region in polity.regions)
            {
                if (!claims.TryGetValue(region, out var list)) claims[region] = list = new List<(WorldMapPolity, WorldMapCity)>();
                list.Add((polity, seat));
            }
        }
        foreach (WorldMapCity city in cities.Values)
        {
            if (owners.ContainsKey(city) || !claims.TryGetValue(city.region ?? "", out var list) || era.independent?.Contains(city.id) == true) continue;
            float Far(WorldMapCity seat) => (city.lon - seat.lon) * (city.lon - seat.lon) + (city.lat - seat.lat) * (city.lat - seat.lat);
            owners[city] = list.OrderBy(item => Far(item.seat)).First().polity;
        }
        return owners;
    }

    private static Sprite Draw(Dictionary<WorldMapCity, WorldMapPolity> owners, float west, float bottom, float degrees, int width, int height, WorldMapFrame frame)
    {
        var pixels = new Color32[width * height];
        var land = new bool[pixels.Length];
        var owner = new int[pixels.Length];
        var sea = new Color32(24, 38, 48, 255);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int at = y * width + x;
            owner[at] = -1;
            float lon = west + (x + 0.5f) * degrees, lat = bottom + (y + 0.5f) * degrees;
            int px = Mathf.FloorToInt((lon - _lon0) / _step), py = Mathf.FloorToInt((lat - _lat0) / _step);
            bool inside = px >= 0 && py >= 0 && px < _cols && py < _rows && (frame == null || !frame.Cuts(lon, lat));
            land[at] = inside && _land[py * _cols + px];
            pixels[at] = land[at] ? Color32.Lerp(_terrain[py * _cols + px], new Color32(40, 42, 34, 255), 0.55f) : sea;
        }

        // 从各城往外一圈一圈铺，四邻、八邻轮着来，铺出来近圆；海过不去
        var colors = new List<Color32>();
        var index = new Dictionary<WorldMapPolity, int>();
        var edge = new List<int>();
        foreach (KeyValuePair<WorldMapCity, WorldMapPolity> pair in owners)
        {
            int x = Mathf.FloorToInt((pair.Key.lon - west) / degrees), y = Mathf.FloorToInt((pair.Key.lat - bottom) / degrees);
            if (x < 0 || y < 0 || x >= width || y >= height || owner[y * width + x] >= 0) continue;
            if (!index.TryGetValue(pair.Value, out int slot))
            {
                index[pair.Value] = slot = colors.Count;
                colors.Add(ScenarioEditing.ColorOf(pair.Value));
            }
            owner[y * width + x] = slot;
            edge.Add(y * width + x);
        }
        int rounds = Mathf.CeilToInt(Reach / degrees);
        for (int round = 0; round < rounds && edge.Count > 0; round++)
        {
            var next = new List<int>();
            foreach (int at in edge)
            {
                int x = at % width, y = at / width;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0 || round % 2 == 0 && dx != 0 && dy != 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    int to = ny * width + nx;
                    if (!land[to] || owner[to] >= 0) continue;
                    owner[to] = owner[at];
                    next.Add(to);
                }
            }
            edge = next;
        }
        for (int at = 0; at < pixels.Length; at++)
        {
            if (owner[at] < 0 || !land[at]) continue;
            bool border = at % width + 1 < width && land[at + 1] && owner[at + 1] != owner[at] ||
                          at + width < pixels.Length && land[at + width] && owner[at + width] != owner[at];
            Color32 tone = Color32.Lerp(pixels[at], colors[owner[at]], 0.68f);
            pixels[at] = border ? Color32.Lerp(tone, new Color32(18, 18, 14, 255), 0.55f) : tone;
        }
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(pixels);
        texture.Apply(false);
        return Wrap(texture);
    }
}
