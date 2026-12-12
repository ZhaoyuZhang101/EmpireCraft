using System;
using System.Collections.Generic;
using System.Diagnostics;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 像素舆图的城郭与道路(用户 2026-12-11 "地图要不还是世界盒子的像素风然后把城市和道路也搬过来""或者做成可以切换的")：
// 地貌那一份之外，每个取样格再给一个"城郭色号"(0 是没有)，色号对的是另一张小调色板 urb。手机在像素画法里把它盖在地貌上，
// 立体画法不用。
//   · 纯净地图：城的平面图(同游戏里城市平面图层，PureMapPatch.PlanZone，一格一个颜色、带不透明度)按地块缓存，
//     平面图指纹没变的地块不重算；修通的路(RoadNetwork 的路格)照游戏里路网图层各级的颜色盖在上面；
//   · 不是纯净地图：原版的路格、城里的建筑格(房子不画树)。
// 色号同地貌一样接着上回的排(补发时没变的格照旧号认颜色)；满了就近归到已有的颜色。
// 头一回进图要算全图城池的平面图：每回至多花 UrbanBudgetMs，没算到的地块先空着，记下 _urbanPending，下一回早点重取
public static partial class TerminalHost
{
    private const int UrbanBudgetMs = 60, UrbanMaxColors = 240;
    // 游戏里路网图层各级路的颜色(同 UI/Components/Map/RoadOverlay.Grades；核心里没有那个界面类，照抄一份)
    private static readonly Color32[] UrbanRoadGrades =
    {
        new(0, 0, 0, 0), new(238, 232, 220, 170), new(255, 255, 255, 215), new(255, 240, 170, 235),
        new(255, 216, 110, 245), new(255, 176, 70, 250)
    };
    private static readonly Color32 UrbanHouse = new(150, 104, 78, 255);
    private static readonly Dictionary<int, (int stamp, Color32[] pixels)> UrbanZones = new();
    private static bool _urbanPending;
    // 平面图预热：没建过的城排队，每帧至多花 UrbanWarmMs 建(一座几十毫秒，至少建一座)；排空了让山川重取一遍
    private const int UrbanWarmMs = 12;
    private static readonly Queue<City> UrbanQueue = new();
    private static readonly HashSet<long> UrbanQueued = new();
    private static bool _urbanWarmed;

    private static void UrbanWarm()
    {
        if (UrbanQueue.Count == 0) return;
        var clock = Stopwatch.StartNew();
        while (UrbanQueue.Count > 0 && clock.ElapsedMilliseconds < UrbanWarmMs)
        {
            City city = UrbanQueue.Dequeue();
            try
            {
                if (city?.data != null && !city.isRekt()) PureMapPatch.PlanStampOf(city);
            }
            catch (Exception)
            {
                // 这座城一时建不成：下回山川重取时再排
            }
            if (city?.data != null) UrbanQueued.Remove(city.data.id);
        }
        if (UrbanQueue.Count == 0) _urbanWarmed = true;
    }

    private sealed class UrbanPass
    {
        public readonly List<int> Palette = new();
        public readonly Dictionary<int, byte> At = new();
        // 只计画平面图花的工夫(整遍扫山川本身要几百毫秒，不算在里面)
        public readonly Stopwatch Clock = new();
        // 这一回各城的平面图指纹(0 是还没建)
        public readonly Dictionary<long, int> Stamps = new();
        public bool Out;
    }

    private static UrbanPass UrbanBegin(List<int> previous)
    {
        var pass = new UrbanPass();
        // 0 号留给"没有"
        pass.Palette.Add(-1);
        if (previous != null)
            for (int i = 1; i < previous.Count; i++)
            {
                pass.Palette.Add(previous[i]);
                pass.At[previous[i]] = (byte)i;
            }
        _urbanPending = false;
        _urbanWarmed = false;
        return pass;
    }

    // 这一格的城郭色号；ground 是它的地貌颜色(平面图、路都带不透明度，按它合成)
    private static byte UrbanAt(UrbanPass pass, WorldTile tile, Color32 ground)
    {
        // 带不透明度发(同游戏里城市平面图、路网层盖在国色上，手机按这一格的国色合成；见 G3FS 的像素画法)
        if (tile?.Type == null) return 0;
        Color32 color = new(0, 0, 0, 0);
        if (PureMapMode.Enabled)
        {
            if (UrbanPlanPixel(pass, tile) is Color32 plan && plan.a > 0) color = plan;
        }
        else if (tile.Type.road) color = tile.getColor();
        else if (tile.building?.asset != null && tile.building.asset.building_type == BuildingType.Building_Civ) color = UrbanHouse;
        if (tile.data != null && RoadNetwork.RoadTileGrades.TryGetValue(tile.data.tile_id, out int grade) && grade > 0)
            color = Over(color, UrbanRoadGrades[Mathf.Clamp(grade, 1, UrbanRoadGrades.Length - 1)]);
        return color.a > 2 ? UrbanIndex(pass, color) : (byte)0;
    }

    // src 盖在 dst 上(两个都带不透明度)
    private static Color32 Over(Color32 dst, Color32 src)
    {
        float sa = src.a / 255f, da = dst.a / 255f, oa = sa + da * (1f - sa);
        if (oa <= 0f) return new Color32(0, 0, 0, 0);
        byte Mix(byte s, byte d) => (byte)Mathf.Clamp(Mathf.RoundToInt((s * sa + d * da * (1f - sa)) / oa), 0, 255);
        return new Color32(Mix(src.r, dst.r), Mix(src.g, dst.g), Mix(src.b, dst.b), (byte)Mathf.RoundToInt(oa * 255f));
    }

    private static Color32? UrbanPlanPixel(UrbanPass pass, WorldTile tile)
    {
        TileZone zone = tile.zone;
        City city = zone?.city;
        if (city?.data == null || city.isRekt() || zone.tiles == null) return null;
        int size = Config.CITY_ZONE_SIZE;
        long cityId = city.data.id;
        if (!pass.Stamps.TryGetValue(cityId, out int stamp))
        {
            try
            {
                // 平面图没建过的城现建一份也算进这一回的工夫里，超了就先不建(建一座要几十毫秒)
                stamp = PureMapPatch.PlanStampIfBuilt(city);
                // 没建过平面图的城排进预热(见 UrbanWarm)：一座要几十毫秒，不在这一遍里建
                if (stamp == 0 && UrbanQueued.Add(cityId))
                {
                    UrbanQueue.Enqueue(city);
                    _urbanPending = true;
                }
            }
            catch (Exception)
            {
                stamp = 0;
            }
            pass.Stamps[cityId] = stamp;
        }
        if (stamp == 0) return UrbanZones.TryGetValue(zone.id, out var old) && old.pixels != null ? UrbanPixel(old.pixels, tile, zone, size) : null;
        if (!UrbanZones.TryGetValue(zone.id, out var cached) || cached.stamp != stamp || cached.pixels == null)
        {
            if (pass.Out || pass.Clock.ElapsedMilliseconds > UrbanBudgetMs)
            {
                // 这一回的工夫用完了：旧的(平面图变过)先凑合，没有的空着，下一回再算
                pass.Out = true;
                _urbanPending = true;
                if (cached.pixels == null) return null;
            }
            else
            {
                pass.Clock.Start();
                var pixels = new Color32[size * size];
                int ox = zone.x * size, oy = zone.y * size;
                try
                {
                    PureMapPatch.PlanZone(zone, false, (at, c) =>
                    {
                        int lx = at.x - ox, ly = at.y - oy;
                        if (lx >= 0 && ly >= 0 && lx < size && ly < size) pixels[ly * size + lx] = c;
                    });
                }
                catch (Exception)
                {
                    // 平面图一时画不成：这块先空着
                }
                pass.Clock.Stop();
                cached = (stamp, pixels);
                if (UrbanZones.Count > 60000) UrbanZones.Clear();
                UrbanZones[zone.id] = cached;
            }
        }
        return UrbanPixel(cached.pixels, tile, zone, size);
    }

    private static Color32? UrbanPixel(Color32[] pixels, WorldTile tile, TileZone zone, int size)
    {
        int x = tile.x - zone.x * size, y = tile.y - zone.y * size;
        return x >= 0 && y >= 0 && x < size && y < size ? pixels[y * size + x] : null;
    }

    private static byte UrbanIndex(UrbanPass pass, Color32 color)
    {
        // 不透明度只分 16 档(颜色号有限)
        int alpha = Mathf.Min(127, (color.a >> 4) * 8 + 4);
        int key = alpha << 24 | color.r << 16 | color.g << 8 | color.b;
        if (pass.At.TryGetValue(key, out byte index)) return index;
        if (pass.Palette.Count < UrbanMaxColors)
        {
            index = (byte)pass.Palette.Count;
            pass.Palette.Add(key);
        }
        else
        {
            // 满了：就近归到已有的颜色
            int best = int.MaxValue;
            index = 1;
            for (int i = 1; i < pass.Palette.Count; i++)
            {
                int other = pass.Palette[i], dr = (other >> 16 & 255) - color.r, dg = (other >> 8 & 255) - color.g, db = (other & 255) - color.b,
                    da = (other >> 24 & 127) * 2 - color.a;
                int distance = dr * dr * 3 + dg * dg * 4 + db * db * 2 + da * da * 3;
                if (distance >= best) continue;
                best = distance;
                index = (byte)i;
            }
        }
        pass.At[key] = index;
        return index;
    }

    private static void ResetUrban()
    {
        UrbanZones.Clear();
        UrbanQueue.Clear();
        UrbanQueued.Clear();
        ResetCityDetail();
        _urbanPending = false;
        _urbanWarmed = false;
    }
}
