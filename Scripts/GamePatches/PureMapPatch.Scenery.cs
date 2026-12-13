using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 城市景观(用户 2026-12-08 "城市除了建筑也可以有景观"，四样都要：园林公园、水景、地标景观、郊野风景)。
// 景观各占一整块地(8×8 格)，挑定了记进城里(CityExtraData.scenery)，以后一直在那儿，城长大了也不挪：
//   · 古代：大城里一两处园林——华夏、日本是山水园(池、假山、亭、曲桥、回廊)，波斯、阿拉伯、印度是四分园(十字水渠、
//     中央水池、柏树)，其余是规整花园(绣花花坛、砾石路、喷泉)；城外有山的话山上一座寺塔(华夏日本印度是塔，西方是修道院，
//     其余是圆顶小祠)；
//   · 近代以后：新城区里按城大小一到四处公园(有水的地块优先，画成湖)，城大了有体育场，现代城市规划以后有电视塔，
//     现代国家都城的政府大楼旁边一处纪念碑广场；城外大城有机场、高尔夫球场；
//   · 古代的园林、寺塔到了近代照旧留着(新城区不往上开发)；
//   · 干道照样穿过公园(先画景观再画干道)；城外的景观只挑没有路、镇村、废墟的地块。
// 水景另画(DrawWaterfront)：城里临水的一圈是石砌驳岸(古代)、滨水步道和一行树(近代以后)；城门大街过水处架石拱桥；
// 华夏城门大街上立牌坊。
public partial class PureMapPatch
{
    private static readonly Color32 SceneWall = Rgb(236, 232, 222), SceneCoping = Rgb(84, 86, 92), SceneRock = Rgb(150, 146, 140),
        SceneRockDark = Rgb(112, 110, 108), SceneLawn = Rgb(150, 190, 112), SceneLawnDark = Rgb(132, 174, 98),
        SceneGravel = Rgb(222, 212, 186), SceneHedge = Rgb(70, 118, 62), ScenePillar = Rgb(170, 60, 50),
        SceneRoof = Rgb(72, 76, 84), SceneRoofLit = Rgb(104, 108, 116), SceneSand = Rgb(226, 206, 156),
        SceneSandstone = Rgb(204, 174, 132), SceneCypress = Rgb(52, 96, 56), SceneConcrete = Rgb(196, 196, 194),
        SceneConcreteDark = Rgb(150, 150, 152), SceneTrack = Rgb(190, 92, 72), ScenePitch = Rgb(104, 170, 84),
        ScenePitchLit = Rgb(122, 186, 98), SceneLine = Rgb(244, 244, 240), SceneAsphalt = Rgb(72, 74, 80),
        SceneGlass = Rgb(120, 150, 176), SceneShadow = Rgb(110, 110, 112), SceneFairway = Rgb(140, 198, 104),
        SceneRough = Rgb(102, 156, 80), SceneGreen = Rgb(160, 214, 120), SceneFlag = Rgb(220, 60, 50), SceneGold = Rgb(222, 184, 80),
        SceneStone = Rgb(186, 180, 168), SceneBrick = Rgb(160, 90, 70), SceneDirt = Rgb(190, 166, 124);

    #region 挑地方

    // 种类(存进存档，别改)；标注词库按同名的 kind 取名(Labels.csv)
    private const string SceneGarden = "garden", SceneHill = "hilltemple", ScenePark = "park", SceneStadium = "stadium",
        SceneTower = "tvtower", SceneMonument = "monument", SceneAirport = "airport", SceneGolf = "golf";

    // 古代园林按文化系分三种
    private static string GardenStyle(string family) => family switch
    {
        "huaxia" or "japan" => "landscape",
        "persia" or "arab" or "india" or "egypt" => "charbagh",
        _ => "formal"
    };

    private static void PickScenery(City city, CityPlan plan, CityExtension.CityExtraData extra, HashSet<int> reserved)
    {
        UrbanFabric.Geometry g = plan.fabric;
        if (g == null || g.Nomad || plan.tribal >= 0 || plan.centerZone < 0 || city.zones == null || Camp(plan.family)) return;
        extra.scenery ??= new Dictionary<int, string>();
        var zones = new Dictionary<int, TileZone>();
        foreach (TileZone zone in city.zones)
            if (zone != null)
                zones[zone.id] = zone;
        bool ready = PeakReady(city);
        // 地块不归本城了(割让、并给别城)就不画；读档完了才删记录
        if (ready)
            foreach (int id in extra.scenery.Keys.Where(id => !zones.ContainsKey(id)).ToList())
                extra.scenery.Remove(id);
        if (ready && (extra.scenery_at < 0d || Date.getYearsSince(extra.scenery_at) >= 1f) &&
            zones.TryGetValue(plan.centerZone, out TileZone center))
        {
            extra.scenery_at = World.world.getCurWorldTime();
            int built = plan.built.Count;
            int Count(string kind) => extra.scenery.Values.Count(value => value == kind);
            bool capital = city.isCapitalCity();
            void Want(string kind, int want, global::System.Func<TileZone, float> score)
            {
                for (int k = Count(kind); k < want; k++)
                {
                    TileZone best = null;
                    float bestScore = float.MaxValue;
                    foreach (TileZone zone in zones.Values)
                    {
                        if (zone.id == plan.centerZone || reserved.Contains(zone.id) || extra.scenery.ContainsKey(zone.id) ||
                            plan.forced.Contains(zone.id) || NearFactory(plan, zone)) continue;
                        float value = score(zone);
                        if (value >= float.MaxValue) continue;
                        // 景观之间隔开些
                        foreach (int other in extra.scenery.Keys)
                            if (zones.TryGetValue(other, out TileZone there) && Mathf.Abs(there.x - zone.x) + Mathf.Abs(there.y - zone.y) <= 1)
                                value += 3f;
                        value += Hash01(zone.id * 6151L + kind.GetHashCode()) * 0.8f;
                        if (value < bestScore)
                        {
                            best = zone;
                            bestScore = value;
                        }
                    }
                    if (best == null) break;
                    extra.scenery[best.id] = kind;
                }
            }
            float Ring(TileZone zone)
            {
                float zx = zone.x * Config.CITY_ZONE_SIZE + 4f, zy = zone.y * Config.CITY_ZONE_SIZE + 4f;
                float r = Mathf.Sqrt((zx - g.Cx) * (zx - g.Cx) + (zy - g.Cy) * (zy - g.Cy));
                return r / Mathf.Max(1f, UrbanFabric.EdgeOf(g, zx, zy));
            }
            (int water, int rough, int hill) Ground(TileZone zone)
            {
                int water = 0, rough = 0, hill = 0, size = Config.CITY_ZONE_SIZE;
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    WorldTile tile = World.world.GetTile(zone.x * size + x, zone.y * size + y);
                    if (tile?.Type == null) continue;
                    if (tile.Type.liquid) water++;
                    else if (tile.Type.mountains || tile.Type.rocks || tile.Type.block) rough++;
                    if (tile.main_type != null && tile.main_type.id is "hills" or "snow_hills") hill++;
                }
                return (water, rough, hill);
            }
            int Steps(TileZone zone) => Mathf.Abs(zone.x - center.x) + Mathf.Abs(zone.y - center.y);
            // 古代园林：建成地块里离城心一两块的地(大城两处)
            Want(SceneGarden, built >= 16 ? 2 : built >= 6 ? 1 : 0, zone =>
            {
                if (!plan.built.Contains(zone.id) || plan.landmark.Contains(zone.id)) return float.MaxValue;
                (int water, int rough, _) = Ground(zone);
                if (water > 40 || rough > 16) return float.MaxValue;
                return Mathf.Abs(Steps(zone) - 1.5f) - (water > 0 ? 0.6f : 0f);
            });
            // 城外山上的寺塔：没建成、没有路和镇村的山地块，离城越近越好
            Want(SceneHill, built >= 4 ? 1 : 0, zone =>
            {
                if (plan.built.Contains(zone.id) || !UrbanFabric.RuralFree(g, zone)) return float.MaxValue;
                (int water, int rough, int hill) = Ground(zone);
                if (hill + rough < 20 || water > 12 || rough > 40) return float.MaxValue;
                return Steps(zone) * 0.5f;
            });
            if (g.Modern)
            {
                // 公园：城区里外圈之间，有水的地块画成湖
                Want(ScenePark, g.Progress >= 0.8f && built >= 4 ? Mathf.Min(4, 1 + built / 12) : 0, zone =>
                {
                    float ring = Ring(zone);
                    if (ring > 0.85f || ring < 0.25f) return float.MaxValue;
                    (int water, int rough, _) = Ground(zone);
                    if (water > 40 || rough > 24) return float.MaxValue;
                    return Mathf.Abs(ring - 0.5f) * 2f - (water > 4 ? 1.2f : 0f);
                });
                // 体育场：城区外圈
                Want(SceneStadium, g.Progress >= 1.5f && (capital || built >= 10) ? 1 : 0, zone =>
                {
                    float ring = Ring(zone);
                    if (ring > 0.95f || ring < 0.45f) return float.MaxValue;
                    (int water, int rough, _) = Ground(zone);
                    return water > 0 || rough > 4 ? float.MaxValue : Mathf.Abs(ring - 0.75f) * 2f;
                });
                // 电视塔：现代城市规划以后，城区里头
                Want(SceneTower, g.Progress >= 2.2f && built >= 12 ? 1 : 0, zone =>
                {
                    float ring = Ring(zone);
                    if (ring > 0.7f) return float.MaxValue;
                    (int water, int rough, _) = Ground(zone);
                    return water > 8 || rough > 8 ? float.MaxValue : ring;
                });
                // 纪念碑广场：政府大楼旁边
                if (plan.government >= 0 && zones.TryGetValue(plan.government, out TileZone seat))
                    Want(SceneMonument, g.Progress >= 1f ? 1 : 0, zone =>
                    {
                        int steps = Mathf.Abs(zone.x - seat.x) + Mathf.Abs(zone.y - seat.y);
                        if (steps != 1 || plan.landmark.Contains(zone.id)) return float.MaxValue;
                        (int water, int rough, _) = Ground(zone);
                        return water > 4 || rough > 4 ? float.MaxValue : zone.y < seat.y ? 0f : 1f;
                    });
                // 城外：机场(大城、都城)、高尔夫球场；只挑平地、没有路和镇村的地块
                float Outside(TileZone zone, float beyond)
                {
                    if (plan.built.Contains(zone.id) || !UrbanFabric.RuralFree(g, zone)) return float.MaxValue;
                    float zx = zone.x * Config.CITY_ZONE_SIZE + 4f, zy = zone.y * Config.CITY_ZONE_SIZE + 4f;
                    float r = Mathf.Sqrt((zx - g.Cx) * (zx - g.Cx) + (zy - g.Cy) * (zy - g.Cy)), edge = UrbanFabric.EdgeOf(g, zx, zy);
                    if (r < edge + beyond) return float.MaxValue;
                    (int water, int rough, int hill) = Ground(zone);
                    if (water > 0 || rough > 0 || hill > 16) return float.MaxValue;
                    return (r - edge) / 8f;
                }
                Want(SceneAirport, g.Progress >= 2f && (capital || built >= 12) ? 1 : 0, zone => Outside(zone, 6f));
                Want(SceneGolf, g.Progress >= 2.5f && built >= 16 ? 1 : 0, zone => Outside(zone, 3f));
            }
        }
        foreach (KeyValuePair<int, string> pair in extra.scenery)
        {
            if (!zones.ContainsKey(pair.Key) || pair.Key == plan.government || plan.landmark.Contains(pair.Key)) continue;
            plan.scenery[pair.Key] = pair.Value;
            reserved.Add(pair.Key);
        }
    }

    private static bool NearFactory(CityPlan plan, TileZone zone)
    {
        int size = Config.CITY_ZONE_SIZE;
        foreach (Data.FactorySite site in plan.factories)
        {
            int half = 1 + site.size;
            if (site.x + half >= zone.x * size && site.x - half < zone.x * size + size &&
                site.y + half >= zone.y * size && site.y - half < zone.y * size + size) return true;
        }
        return false;
    }

    #endregion

    #region 粗图

    // 粗图(一格一像素)：一块地 8×8
    private static Color32 SceneryCoarse(string kind, Color32 color, int lx, int ly)
    {
        bool rim = lx == 0 || ly == 0 || lx == 7 || ly == 7;
        bool core = lx is >= 3 and <= 4 && ly is >= 3 and <= 4;
        Color32 pick = kind switch
        {
            SceneGarden => rim ? SceneWall : core ? PalaceWater : (lx + ly) % 3 == 0 ? TreeDark : Garden1,
            SceneHill => core ? SceneRoof : (lx * 3 + ly) % 4 == 0 ? TreeLight : TreeDark,
            ScenePark => lx is >= 1 and <= 3 && ly is >= 4 and <= 6 ? PalaceWater : (lx * 5 + ly * 3) % 7 == 0 ? TreeDark : SceneLawn,
            SceneStadium => Ellipse(lx, ly) switch { 0 => ScenePitch, 1 => SceneTrack, 2 => SceneConcrete, _ => SceneConcreteDark },
            SceneTower => core ? SceneConcreteDark : rim ? TreeDark : SceneConcrete,
            SceneMonument => lx is 3 or 4 && ly >= 1 && ly <= 5 ? PalaceWater : rim ? TreeDark : SceneGravel,
            SceneAirport => ly == 4 ? SceneAsphalt : ly is 1 or 2 ? SceneConcrete : ly == 0 && lx is >= 2 and <= 5 ? SceneGlass : SceneLawn,
            SceneGolf => (lx + ly * 2) % 5 == 0 ? SceneGreen : (lx * 3 + ly) % 7 == 0 ? TreeDark : SceneFairway,
            _ => color
        };
        return Lerp(color, pick, 0.88f);
    }

    private static readonly Color32 Garden1 = Rgb(160, 192, 124);

    private static int Ellipse(int lx, int ly)
    {
        float dx = (lx - 3.5f) / 3.6f, dy = (ly - 3.5f) / 2.9f, d = dx * dx + dy * dy;
        return d < 0.35f ? 0 : d < 0.65f ? 1 : d < 1.05f ? 2 : 3;
    }

    #endregion

    #region 精细图

    // 一块地的画笔：u 从地块西沿往东数，v 从南沿往北数；水面的格不画(湖、河照样留着)
    private sealed class ScenePen
    {
        public Canvas C;
        public int X0, Y0, N;
        public Color32 Tint;
        public float Share = 0.93f;

        public bool Land(int u, int v)
        {
            if (u < 0 || v < 0 || u >= N || v >= N || !C.In(X0 + u, Y0 + v)) return false;
            WorldTile tile = C.Tile(X0 + u, Y0 + v);
            return tile?.Type != null && !tile.Type.liquid;
        }

        public void Put(int u, int v, Color32 color, byte kind = KPlaza)
        {
            if (!Land(u, v)) return;
            C.Put(X0 + u, Y0 + v, Lerp(Tint, color, Share), kind);
        }

        public void Box(int u0, int v0, int u1, int v1, Color32 color, byte kind = KPlaza)
        {
            for (int v = v0; v <= v1; v++)
            for (int u = u0; u <= u1; u++)
                Put(u, v, color, kind);
        }

        public void Disc(float cu, float cv, float r, Color32 color, byte kind = KPlaza)
        {
            for (int v = Mathf.FloorToInt(cv - r); v <= Mathf.CeilToInt(cv + r); v++)
            for (int u = Mathf.FloorToInt(cu - r); u <= Mathf.CeilToInt(cu + r); u++)
                if ((u - cu) * (u - cu) + (v - cv) * (v - cv) <= r * r)
                    Put(u, v, color, kind);
        }

        public byte Kind(int u, int v) => C.Kind(X0 + u, Y0 + v);
    }

    private static void DrawScenery(Canvas c, CityPlan plan, DetailStyle style, Color32 tint, long seed)
    {
        if (plan.scenery.Count == 0) return;
        int size = Config.CITY_ZONE_SIZE, s = DetailScale, n = size * s;
        foreach (TileZone zone in c.City.zones)
        {
            if (zone == null || !plan.scenery.TryGetValue(zone.id, out string kind)) continue;
            var pen = new ScenePen { C = c, X0 = (zone.x * size - c.X0) * s, Y0 = (zone.y * size - c.Y0) * s, N = n, Tint = tint };
            long key = seed * 7919L + zone.id * 104729L;
            switch (kind)
            {
                case SceneGarden:
                    switch (GardenStyle(plan.family))
                    {
                        case "landscape": LandscapeGarden(pen, key, plan.family == "japan"); break;
                        case "charbagh": Charbagh(pen, key); break;
                        default: FormalGarden(pen, key); break;
                    }
                    break;
                case SceneHill: HillShrine(pen, key, plan.family); break;
                case ScenePark: CityPark(pen, key); break;
                case SceneStadium: StadiumLot(pen, key); break;
                case SceneTower: TowerPlaza(pen, key); break;
                case SceneMonument: MonumentSquare(pen, key); break;
                case SceneAirport: AirportLot(pen, key); break;
                case SceneGolf: GolfCourse(pen, key); break;
                default: continue;
            }
            c.Labels.Add(new DetailLabel
            {
                Tile = c.TileAt(pen.X0 + n / 2f, pen.Y0 + n / 2f), Icon = kind,
                Key = zone.id * 7907L + 29, Weight = n * n
            });
        }
    }

    // 不规则的一团(池塘、湖、沙坑)：r 在 base±wobble 之间随角度起伏
    private static bool Blob(float du, float dv, float radius, float wobble, long key)
    {
        float a = Mathf.Atan2(dv, du), d = Mathf.Sqrt(du * du + dv * dv);
        float edge = radius + wobble * (Mathf.Sin(a * 3f + key % 7) * 0.6f + Mathf.Sin(a * 5f + key % 11) * 0.4f);
        return d <= edge;
    }

    private static void Trees(ScenePen p, long key, int count, int u0, int v0, int u1, int v1, bool palms = false)
    {
        for (int t = 0; t < count; t++)
        {
            int u = u0 + (int)(DetailHash(key, t, 401) * (u1 - u0 + 1)), v = v0 + (int)(DetailHash(key, t, 402) * (v1 - v0 + 1));
            byte under = p.Kind(u, v);
            if (under is KBuilding or KWater or KAvenue) continue;
            bool big = DetailHash(key, t, 403) < 0.5f;
            p.Put(u, v, palms ? Palm : TreeDark, KGround);
            if (big)
            {
                if (p.Kind(u + 1, v) is not (KBuilding or KWater)) p.Put(u + 1, v, TreeLight, KGround);
                if (p.Kind(u, v + 1) is not (KBuilding or KWater)) p.Put(u, v + 1, TreeLight, KGround);
            }
        }
    }

    // 华夏、日本的山水园：粉墙黛瓦一圈、池塘居中偏西、池边湖石、池北一座亭、曲桥过池、西北两面回廊、南面厅堂、树
    private static void LandscapeGarden(ScenePen p, long key, bool japan)
    {
        int n = p.N;
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
            p.Put(u, v, u == 0 || v == 0 || u == n - 1 || v == n - 1 ? SceneCoping
                : u == 1 || v == 1 || u == n - 2 || v == n - 2 ? SceneWall
                : DetailHash(key, u, v) < 0.15f ? SceneLawnDark : Garden1, KGround);
        float cu = n * 0.45f, cv = n * 0.52f;
        // 池塘与驳岸湖石
        for (int v = 3; v < n - 3; v++)
        for (int u = 3; u < n - 3; u++)
        {
            float du = u - cu, dv = v - cv;
            if (Blob(du, dv, 8f, 2.4f, key)) p.Put(u, v, (u + 2 * v) % 9 == 0 ? PalaceWaterLit : PalaceWater, KWater);
            else if (Blob(du, dv, 9.3f, 2.4f, key) && DetailHash(key, u, v, 2) < 0.55f) p.Put(u, v, DetailHash(key, u, v, 3) < 0.5f ? SceneRock : SceneRockDark, KGround);
        }
        // 假山：东南、西北两处湖石堆
        foreach ((int au, int av) in new[] { (n - 8, 6), (6, n - 9) })
            for (int t = 0; t < 14; t++)
            {
                int u = au + (int)(DetailHash(key, au, t, 4) * 5) - 2, v = av + (int)(DetailHash(key, av, t, 5) * 4) - 2;
                if (p.Kind(u, v) != KWater) p.Put(u, v, t % 3 == 0 ? SceneRockDark : SceneRock, KBuilding);
            }
        // 日本：枯山水一片(白砂耙纹，几块石)
        if (japan)
        {
            for (int v = 4; v <= 9; v++)
            for (int u = n - 14; u <= n - 5; u++)
                if (p.Kind(u, v) != KBuilding) p.Put(u, v, v % 2 == 0 ? Rgb(232, 228, 214) : Rgb(214, 210, 196), KPlaza);
            p.Put(n - 11, 7, SceneRockDark, KBuilding);
            p.Put(n - 8, 6, SceneRockDark, KBuilding);
        }
        // 曲桥：从池南岸折两折到池心
        int bu = (int)cu - 1, bv = 3;
        for (int step = 0; bv < (int)cv; step++)
        {
            p.Put(bu, bv, SceneStone, KAvenue);
            p.Put(bu + 1, bv, SceneStone, KAvenue);
            bv++;
            if (step % 4 == 3) bu += step % 8 == 3 ? 2 : -2;
        }
        // 亭：池北岸，四角红柱、攒尖顶
        int pu = (int)cu, pv = (int)cv + 8;
        p.Box(pu - 2, pv - 2, pu + 2, pv + 2, SceneRoof, KBuilding);
        p.Box(pu - 1, pv - 1, pu + 1, pv + 1, SceneRoofLit, KBuilding);
        p.Put(pu, pv, SceneGold, KBuilding);
        foreach ((int du, int dv) in new[] { (-2, -2), (2, -2), (-2, 2), (2, 2) }) p.Put(pu + du, pv + dv, ScenePillar, KBuilding);
        // 回廊：西、北两面贴着墙
        for (int v = 3; v < n - 3; v++)
        {
            p.Put(2, v, SceneRoof, KBuilding);
            p.Put(3, v, v % 4 == 0 ? ScenePillar : SceneRoofLit, KBuilding);
        }
        for (int u = 3; u < n - 3; u++)
        {
            p.Put(u, n - 3, SceneRoof, KBuilding);
            p.Put(u, n - 4, u % 4 == 0 ? ScenePillar : SceneRoofLit, KBuilding);
        }
        // 厅堂：南面正中
        p.Box(n / 2 + 2, 3, n / 2 + 10, 7, SceneRoof, KBuilding);
        p.Box(n / 2 + 2, 5, n / 2 + 10, 5, SceneRoofLit, KBuilding);
        Trees(p, key, 22, 4, 4, n - 5, n - 6);
    }

    // 四分园：砂岩围墙，十字水渠把园子分四块，渠边步道、柏树，正中水池喷泉，北端一座凉殿；四块里是果树
    private static void Charbagh(ScenePen p, long key)
    {
        int n = p.N, mid = n / 2;
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
        {
            Color32 color = u <= 1 || v <= 1 || u >= n - 2 || v >= n - 2 ? SceneSandstone
                : (u % 4 == 2 && v % 4 == 2) ? TreeDark : (u + v) % 2 == 0 ? SceneLawn : SceneLawnDark;
            p.Put(u, v, color, KGround);
        }
        // 步道、水渠
        p.Box(mid - 3, 2, mid + 2, n - 3, SceneGravel, KPlaza);
        p.Box(2, mid - 3, n - 3, mid + 2, SceneGravel, KPlaza);
        p.Box(mid - 1, 2, mid, n - 3, PalaceWater, KWater);
        p.Box(2, mid - 1, n - 3, mid, PalaceWater, KWater);
        // 柏树夹渠
        for (int t = 4; t < n - 4; t += 3)
        {
            if (Mathf.Abs(t - mid) < 5) continue;
            p.Put(mid - 3, t, SceneCypress, KGround);
            p.Put(mid + 2, t, SceneCypress, KGround);
            p.Put(t, mid - 3, SceneCypress, KGround);
            p.Put(t, mid + 2, SceneCypress, KGround);
        }
        // 正中水池、喷泉
        p.Box(mid - 4, mid - 4, mid + 3, mid + 3, SceneSandstone, KPlaza);
        p.Box(mid - 3, mid - 3, mid + 2, mid + 2, PalaceWater, KWater);
        p.Box(mid - 1, mid - 1, mid, mid, SceneLine, KPlaza);
        // 北端凉殿(白石，正中小穹顶)
        p.Box(mid - 6, n - 8, mid + 5, n - 3, Rgb(236, 228, 212), KBuilding);
        p.Box(mid - 6, n - 8, mid + 5, n - 8, Rgb(196, 184, 164), KBuilding);
        p.Disc(mid - 0.5f, n - 5.5f, 2.2f, Rgb(120, 170, 190), KBuilding);
    }

    // 规整花园：一圈绿篱，十字和环形砾石路，四块绣花花坛，正中圆形喷泉，北面一排温室(橘园)
    private static void FormalGarden(ScenePen p, long key)
    {
        int n = p.N, mid = n / 2;
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
        {
            int du = u - mid, dv = v - mid;
            float d = Mathf.Sqrt((du + 0.5f) * (du + 0.5f) + (dv + 0.5f) * (dv + 0.5f));
            Color32 color;
            if (u <= 1 || v <= 1 || u >= n - 2 || v >= n - 2) color = SceneHedge;
            else if (Mathf.Abs(du + 0.5f) < 1.6f || Mathf.Abs(dv + 0.5f) < 1.6f || Mathf.Abs(d - 9f) < 0.9f) color = SceneGravel;
            else
            {
                // 绣花花坛：每块里两圈方框绿篱，中间一点花
                int qu = Mathf.Abs(du + 0.5f) > 0 ? (int)Mathf.Abs(du + 0.5f) : 0, qv = (int)Mathf.Abs(dv + 0.5f);
                bool box = qu % 5 == 3 || qv % 5 == 3;
                color = box ? SceneHedge : (qu + qv) % 7 == 0 ? Rgb(214, 120, 130) : SceneLawn;
            }
            p.Put(u, v, color, KGround);
        }
        p.Disc(mid - 0.5f, mid - 0.5f, 3.2f, SceneStone, KPlaza);
        p.Disc(mid - 0.5f, mid - 0.5f, 2.3f, PalaceWater, KWater);
        p.Box(mid - 1, mid - 1, mid, mid, SceneLine, KPlaza);
        // 北面橘园
        p.Box(5, n - 6, n - 6, n - 3, Rgb(226, 214, 190), KBuilding);
        for (int u = 6; u < n - 6; u += 2) p.Put(u, n - 5, SceneGlass, KBuilding);
    }

    // 山上的寺塔：满山树林，正中一座院落——华夏、日本、印度是塔(八角，一层层出檐)和佛殿，西方、罗马、维京是修道院
    // (十字形教堂、回廊院)，其余是圆顶小祠；一条土路弯弯曲曲下山
    private static void HillShrine(ScenePen p, long key, string family)
    {
        int n = p.N, mid = n / 2;
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
        {
            float r = DetailHash(key, u, v, 9);
            p.Put(u, v, r < 0.45f ? TreeDark : r < 0.75f ? TreeLight : Rgb(140, 170, 110), KGround);
        }
        // 下山的路：从院门往南弯到地块边
        for (int v = 0; v < mid - 6; v++)
        {
            int u = mid + Mathf.RoundToInt(Mathf.Sin(v * 0.45f + key % 5) * 3f);
            p.Put(u, v, SceneDirt, KPath);
            p.Put(u + 1, v, SceneDirt, KPath);
        }
        // 院子
        p.Box(mid - 8, mid - 6, mid + 7, mid + 8, SceneGravel, KPlaza);
        if (family is "huaxia" or "japan" or "india")
        {
            // 院墙(黄墙、灰瓦)
            for (int u = mid - 8; u <= mid + 7; u++)
            {
                p.Put(u, mid - 6, Rgb(214, 170, 90), KBuilding);
                p.Put(u, mid + 8, Rgb(214, 170, 90), KBuilding);
            }
            for (int v = mid - 6; v <= mid + 8; v++)
            {
                p.Put(mid - 8, v, Rgb(214, 170, 90), KBuilding);
                p.Put(mid + 7, v, Rgb(214, 170, 90), KBuilding);
            }
            p.Box(mid - 1, mid - 6, mid, mid - 6, SceneGravel, KPlaza);
            // 佛殿(北)
            p.Box(mid - 5, mid + 3, mid + 4, mid + 6, SceneRoof, KBuilding);
            p.Box(mid - 5, mid + 5, mid + 4, mid + 5, SceneRoofLit, KBuilding);
            // 塔(南，八角，一圈圈出檐)
            int tu = mid, tv = mid - 2;
            for (int v = -4; v <= 4; v++)
            for (int u = -4; u <= 4; u++)
            {
                int d = Mathf.Max(Mathf.Abs(u), Mathf.Abs(v));
                if (Mathf.Abs(u) + Mathf.Abs(v) > 6) continue;
                Color32 tone = d == 4 ? SceneRoof : d == 3 ? Rgb(222, 214, 196) : d == 2 ? SceneRoofLit : d == 1 ? Rgb(222, 214, 196) : SceneGold;
                p.Put(tu + u, tv + v, family == "india" && d % 2 == 1 ? Rgb(200, 130, 100) : tone, KBuilding);
            }
            // 塔影落东南
            for (int k = 5; k <= 8; k++) p.Put(tu + k, tv - k + 2, SceneShadow, KGround);
        }
        else if (family is "western" or "roma" or "viking")
        {
            // 修道院：东西向的十字形教堂，南边回廊院(中间一方草地、一口井)
            p.Box(mid - 7, mid + 2, mid + 6, mid + 5, SceneBrick, KBuilding);
            p.Box(mid - 7, mid + 3, mid + 6, mid + 3, Darker(SceneBrick, 1.2f), KBuilding);
            p.Box(mid + 1, mid, mid + 3, mid + 7, SceneBrick, KBuilding);
            p.Box(mid - 7, mid + 2, mid - 6, mid + 5, Rgb(120, 110, 100), KBuilding);
            p.Box(mid - 6, mid - 5, mid + 1, mid + 1, SceneRoof, KBuilding);
            p.Box(mid - 4, mid - 3, mid - 1, mid - 1, SceneLawn, KGround);
            p.Put(mid - 3, mid - 2, PalaceWater, KWater);
        }
        else
        {
            // 圆顶小祠
            p.Box(mid - 4, mid - 2, mid + 3, mid + 5, Rgb(230, 220, 200), KBuilding);
            p.Disc(mid - 0.5f, mid + 1.5f, 3f, Rgb(120, 168, 150), KBuilding);
            p.Put(mid, mid + 2, SceneGold, KBuilding);
        }
    }

    // 公园：草坪(修剪条纹)、成片的树、一汪湖(地块里本来有水就是那片水)、湖边船屋，绕湖的弯路，正中喷泉小广场，一角儿童游乐场
    private static void CityPark(ScenePen p, long key)
    {
        int n = p.N, mid = n / 2;
        bool water = false;
        for (int v = 0; v < n && !water; v++)
        for (int u = 0; u < n && !water; u++)
            if (!p.Land(u, v) && p.C.In(p.X0 + u, p.Y0 + v)) water = true;
        float lu = n * (0.3f + 0.15f * DetailHash(key, 1)), lv = n * (0.6f + 0.1f * DetailHash(key, 2));
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
        {
            float t = DetailNoise2(u, v, 5f, key);
            Color32 color = u == 0 || v == 0 || u == n - 1 || v == n - 1 ? SceneGravel
                : t > 0.62f ? TreeDark : t > 0.55f ? TreeLight : (u / 2 + v / 2) % 2 == 0 ? SceneLawn : SceneLawnDark;
            p.Put(u, v, color, KGround);
            if (!water && Blob(u - lu, v - lv, 6f, 1.8f, key)) p.Put(u, v, (u + v * 2) % 7 == 0 ? PalaceWaterLit : PalaceWater, KWater);
        }
        // 弯路：一圈椭圆、一条斜穿
        for (int a = 0; a < 160; a++)
        {
            float t = a / 160f * Mathf.PI * 2f;
            int u = Mathf.RoundToInt(mid + Mathf.Cos(t) * (n * 0.36f) + Mathf.Sin(t * 3f) * 1.2f);
            int v = Mathf.RoundToInt(mid + Mathf.Sin(t) * (n * 0.33f));
            if (p.Kind(u, v) != KWater) p.Put(u, v, SceneGravel, KPath);
        }
        for (int k = 1; k < n - 1; k++)
        {
            int v = k, u = Mathf.RoundToInt(k * 0.9f + Mathf.Sin(k * 0.2f) * 2f);
            if (p.Kind(u, v) != KWater) p.Put(u, v, SceneGravel, KPath);
        }
        // 喷泉小广场
        p.Disc(mid + 3.5f, mid - 4.5f, 3f, SceneGravel, KPlaza);
        p.Disc(mid + 3.5f, mid - 4.5f, 1.6f, PalaceWater, KPlaza);
        p.Put(mid + 3, mid - 5, SceneLine, KPlaza);
        // 游乐场(彩色几点)
        int gu = n - 7, gv = 3;
        p.Box(gu, gv, gu + 4, gv + 3, SceneSand, KPlaza);
        p.Put(gu + 1, gv + 1, Rgb(220, 70, 60), KBuilding);
        p.Put(gu + 3, gv + 2, Rgb(60, 120, 210), KBuilding);
        p.Put(gu + 2, gv + 3, Rgb(240, 200, 60), KBuilding);
        // 船屋
        if (!water) p.Box((int)lu + 5, (int)lv - 1, (int)lu + 7, (int)lv + 1, Rgb(180, 120, 90), KBuilding);
    }

    // 体育场：椭圆，外圈看台(灰顶、一圈雨棚阴影)，里面红色跑道、白分道线，正中绿茵场(条纹、中线、中圈)；四周停车场
    private static void StadiumLot(ScenePen p, long key)
    {
        int n = p.N;
        float cu = n / 2f - 0.5f, cv = n / 2f - 0.5f, a = n * 0.44f, b = n * 0.36f;
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
        {
            float du = (u - cu) / a, dv = (v - cv) / b, d = Mathf.Sqrt(du * du + dv * dv);
            Color32 color;
            byte kind = KPlaza;
            if (d > 1f) color = (u % 4 == 0 && v % 3 != 0) ? SceneLine : SceneAsphalt;
            else if (d > 0.84f)
            {
                color = d > 0.96f ? SceneConcreteDark : (int)(Mathf.Atan2(dv, du) * 12f) % 2 == 0 ? SceneConcrete : Rgb(208, 208, 206);
                kind = KBuilding;
            }
            else if (d > 0.8f) color = SceneShadow;
            else if (d > 0.66f) color = Mathf.Abs(d - 0.73f) < 0.012f || Mathf.Abs(d - 0.7f) < 0.012f ? SceneLine : SceneTrack;
            else
            {
                bool line = Mathf.Abs(u - cu) < 0.6f || Mathf.Abs(Mathf.Sqrt((u - cu) * (u - cu) + (v - cv) * (v - cv)) - 3f) < 0.5f ||
                            Mathf.Abs(Mathf.Abs(u - cu) - a * 0.5f) < 0.5f && Mathf.Abs(v - cv) < b * 0.42f ||
                            Mathf.Abs(Mathf.Abs(v - cv) - b * 0.42f) < 0.5f && Mathf.Abs(u - cu) < a * 0.5f;
                color = line ? SceneLine : (int)(u / 2) % 2 == 0 ? ScenePitch : ScenePitchLit;
            }
            p.Put(u, v, color, kind);
        }
    }

    // 电视塔：圆形广场、外圈一圈树，塔基一圈混凝土、塔身、观光球(深色玻璃)、塔尖；长长的影子落向东南
    private static void TowerPlaza(ScenePen p, long key)
    {
        int n = p.N, mid = n / 2;
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
        {
            float d = Mathf.Sqrt((u - mid + 0.5f) * (u - mid + 0.5f) + (v - mid + 0.5f) * (v - mid + 0.5f));
            Color32 color = d < n * 0.32f ? (int)d % 3 == 0 ? SceneConcrete : SceneGravel
                : d < n * 0.36f ? TreeDark : (u + v) % 2 == 0 ? SceneLawn : SceneLawnDark;
            p.Put(u, v, color, KPlaza);
        }
        // 影子(细长，东南)
        for (int k = 3; k <= n / 2 - 1; k++)
        {
            p.Put(mid + k, mid - k, SceneShadow, KPlaza);
            if (k > 8 && k < 12) p.Put(mid + k + 1, mid - k, SceneShadow, KPlaza);
        }
        p.Disc(mid - 0.5f, mid - 0.5f, 3.4f, SceneConcreteDark, KBuilding);
        p.Disc(mid - 0.5f, mid - 0.5f, 2.4f, Rgb(70, 86, 110), KBuilding);
        p.Disc(mid - 0.5f, mid - 0.5f, 1.2f, SceneConcrete, KBuilding);
        p.Put(mid - 1, mid, SceneLine, KBuilding);
        p.Put(mid, mid - 1, Rgb(220, 60, 50), KBuilding);
    }

    // 纪念碑广场：石板地，正中南北一长条倒影池，北端方尖碑(影子落东南)，两侧一行树，南面台阶
    private static void MonumentSquare(ScenePen p, long key)
    {
        int n = p.N, mid = n / 2;
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
            p.Put(u, v, u <= 1 || u >= n - 2 ? SceneLawn : (u + v) % 6 == 0 ? Rgb(200, 194, 182) : GovPaving, KPlaza);
        for (int v = 2; v < n - 2; v += 3)
        {
            p.Put(3, v, TreeDark, KGround);
            p.Put(n - 4, v, TreeDark, KGround);
        }
        p.Box(mid - 3, 3, mid + 2, n - 10, SceneStone, KPlaza);
        p.Box(mid - 2, 4, mid + 1, n - 11, PalaceWater, KWater);
        for (int v = 5; v < n - 11; v += 4) p.Put(mid - 1, v, PalaceWaterLit, KWater);
        // 方尖碑
        int ou = mid - 1, ov = n - 6;
        p.Box(ou - 2, ov - 2, ou + 3, ov + 3, SceneStone, KPlaza);
        for (int k = 1; k <= 7; k++) p.Put(ou + 1 + k, ov - k, SceneShadow, KPlaza);
        p.Box(ou, ov, ou + 1, ov + 1, SceneLine, KBuilding);
        p.Box(mid - 6, 0, mid + 5, 1, SceneStone, KPlaza);
    }

    // 机场：一条跑道(深灰、白色中线虚线、两头斑马线)，平行一条滑行道，联络道接到停机坪；停机坪上几架飞机；航站楼、塔台。
    // 跑道东西或南北走，种子定
    private static void AirportLot(ScenePen p, long key)
    {
        int n = p.N;
        bool vertical = DetailHash(key, 1) < 0.5f;
        void Put(int a, int b, Color32 color, byte kind = KPlaza)
        {
            if (vertical) p.Put(b, a, color, kind);
            else p.Put(a, b, color, kind);
        }
        for (int b = 0; b < n; b++)
        for (int a = 0; a < n; a++)
            Put(a, b, (a / 3 + b) % 2 == 0 ? SceneLawn : SceneLawnDark, KGround);
        // 跑道
        for (int a = 1; a < n - 1; a++)
        for (int b = 19; b <= 23; b++)
        {
            bool zebra = (a < 4 || a > n - 5) && b != 19 && b != 23 && b % 2 == 0;
            bool center = b == 21 && a % 4 < 2 && a > 4 && a < n - 5;
            Put(a, b, zebra || center ? SceneLine : SceneAsphalt);
        }
        // 滑行道、联络道
        for (int a = 3; a < n - 3; a++) Put(a, 15, Rgb(96, 98, 104));
        for (int b = 12; b <= 18; b++)
        {
            Put(4, b, Rgb(96, 98, 104));
            Put(n - 5, b, Rgb(96, 98, 104));
        }
        // 停机坪
        for (int a = 3; a < n - 3; a++)
        for (int b = 6; b <= 12; b++)
            Put(a, b, SceneConcrete);
        // 航站楼(玻璃顶，正面一排深色)与塔台
        for (int a = 6; a < n - 6; a++)
        for (int b = 1; b <= 4; b++)
            Put(a, b, b == 4 ? Rgb(84, 104, 126) : SceneGlass, KBuilding);
        Put(n - 5, 3, SceneConcreteDark, KBuilding);
        Put(n - 5, 4, Rgb(70, 86, 110), KBuilding);
        // 飞机：机身一竖、机翼一横、尾翼一小横
        for (int k = 0; k < 3; k++)
        {
            int a = 8 + k * 7, b = 8;
            if (DetailHash(key, k, 2) < 0.25f) continue;
            for (int t = 0; t < 5; t++) Put(a, b + t, SceneLine, KBuilding);
            for (int t = -2; t <= 2; t++) Put(a + t, b + 2, SceneLine, KBuilding);
            Put(a - 1, b + 4, SceneLine, KBuilding);
            Put(a + 1, b + 4, SceneLine, KBuilding);
        }
        // 跑道上一架滑跑的
        if (DetailHash(key, 3) < 0.5f)
        {
            int a = 8 + (int)(DetailHash(key, 4) * (n - 16));
            for (int t = 0; t < 5; t++) Put(a + t, 21, SceneLine, KBuilding);
            for (int t = -2; t <= 2; t++) Put(a + 2, 21 + t, SceneLine, KBuilding);
        }
        // 外圈一行树当围栏
        for (int a = 0; a < n; a += 3)
        {
            Put(a, n - 1, TreeDark, KGround);
            Put(a, 0, TreeDark, KGround);
        }
    }

    // 高尔夫球场：深绿的长草，两三条弯弯的浅绿球道，球道尽头果岭(亮绿、红旗)，沙坑，一方水塘，树丛；一角会所和停车场
    private static void GolfCourse(ScenePen p, long key)
    {
        int n = p.N;
        for (int v = 0; v < n; v++)
        for (int u = 0; u < n; u++)
        {
            float t = DetailNoise2(u, v, 4f, key + 3);
            p.Put(u, v, t > 0.68f ? TreeDark : t > 0.62f ? TreeLight : SceneRough, KGround);
        }
        for (int hole = 0; hole < 3; hole++)
        {
            float su = 4 + DetailHash(key, hole, 1) * (n - 8), sv = 3 + hole * 9f;
            float eu = 4 + DetailHash(key, hole, 2) * (n - 8), ev = sv + 6f;
            for (int k = 0; k <= 30; k++)
            {
                float t = k / 30f, u = Mathf.Lerp(su, eu, t) + Mathf.Sin(t * 3f + hole) * 3f, v = Mathf.Lerp(sv, ev, t);
                p.Disc(u, v, 1.8f, SceneFairway, KGround);
            }
            p.Disc(eu, ev, 2.4f, SceneGreen, KPlaza);
            p.Put(Mathf.RoundToInt(eu), Mathf.RoundToInt(ev), SceneFlag, KBuilding);
            // 沙坑
            float bu = eu + (DetailHash(key, hole, 3) < 0.5f ? -3.5f : 3.5f), bv = ev - 1f;
            for (int v = -2; v <= 2; v++)
            for (int u = -2; u <= 2; u++)
                if (Blob(u, v, 1.6f, 0.5f, key + hole)) p.Put(Mathf.RoundToInt(bu) + u, Mathf.RoundToInt(bv) + v, SceneSand, KPlaza);
        }
        // 水塘
        float pu = n * 0.75f, pv = n * 0.5f;
        for (int v = -5; v <= 5; v++)
        for (int u = -5; u <= 5; u++)
            if (Blob(u, v, 3.5f, 1f, key)) p.Put(Mathf.RoundToInt(pu) + u, Mathf.RoundToInt(pv) + v, PalaceWater, KWater);
        // 会所、停车场
        p.Box(1, n - 6, 7, n - 2, Rgb(226, 214, 196), KBuilding);
        p.Box(1, n - 6, 7, n - 6, Rgb(160, 110, 90), KBuilding);
        p.Box(9, n - 6, 14, n - 2, SceneAsphalt, KPlaza);
        for (int u = 10; u <= 14; u += 2) p.Put(u, n - 4, SceneLine, KPlaza);
    }

    #endregion

    #region 水岸、古桥、牌坊

    private static readonly Color32 Embankment = Rgb(178, 170, 152), EmbankmentDark = Rgb(146, 138, 122), Promenade = Rgb(214, 206, 188),
        PaifangRoof = Rgb(60, 92, 86), PaifangRed = Rgb(176, 58, 46), ArchBridge = Rgb(232, 210, 164), ArchBridgeRail = Rgb(126, 104, 72);

    private static readonly Color32 BankGrass = Rgb(86, 110, 66), BankMud = Rgb(112, 104, 76);

    // 草岸：从水边往里三格像素，地色由草、泥参差着过渡到街坊的地面；水岸拐角处补一角，岸线不再是一级一级的台阶
    private static void GrassBank(Canvas c, bool[] liquid, bool[] town, long seed)
    {
        int s = DetailScale;
        bool Wet(int px, int py) => c.In(px, py) && liquid[py / s * c.W + px / s];
        bool Town(int tx, int ty) => tx >= 0 && ty >= 0 && tx < c.W && ty < c.H && town[ty * c.W + tx];
        const int reach = 4;
        for (int ty = 0; ty < c.H; ty++)
        for (int tx = 0; tx < c.W; tx++)
        {
            if (liquid[ty * c.W + tx])
            {
                for (int k = 0; k < 4; k++)
                {
                    int dx = (k & 1) == 0 ? -1 : 1, dy = k < 2 ? -1 : 1;
                    if (!Town(tx + dx, ty) || !Town(tx, ty + dy)) continue;
                    int cx = tx * s + (dx < 0 ? 0 : s - 1), cy = ty * s + (dy < 0 ? 0 : s - 1);
                    for (int b = 0; b < 3; b++)
                    for (int a = 0; a + b < 3; a++)
                        c.Put(cx - dx * a, cy - dy * b, a + b == 2 ? BankMud : BankGrass, KWall);
                }
                continue;
            }
            if (!town[ty * c.W + tx]) continue;
            for (int sy = 0; sy < s; sy++)
            for (int sx = 0; sx < s; sx++)
            {
                int px = tx * s + sx, py = ty * s + sy;
                if (c.Kind(px, py) is not (KGround or KLot or KEmpty or KAlley)) continue;
                float best = reach + 1;
                for (int oy = -reach; oy <= reach; oy++)
                for (int ox = -reach; ox <= reach; ox++)
                {
                    float d2 = ox * ox + oy * oy;
                    if (d2 < best * best && Wet(px + ox, py + oy)) best = Mathf.Sqrt(d2);
                }
                float d = best + (DetailNoise2(px, py, 5f, seed + 610) - 0.5f) * 2.4f;
                if (best > reach || d > reach) continue;
                Color32 bank = best < 1.5f && DetailNoise2(px, py, 6f, seed + 611) > 0.55f ? BankMud : BankGrass;
                c.Put(px, py, Lerp(bank, c.Block, Mathf.Clamp01((d - 1f) / 3f)), KGround);
            }
        }
    }

    private static void DrawWaterfront(Canvas c, CityPlan plan, Color32 tint)
    {
        UrbanFabric.Geometry g = plan.fabric;
        bool modern = g != null && g.Modern;
        int s = DetailScale;
        bool Town(WorldTile tile) =>
            tile?.zone != null && tile.zone.city == c.City && !plan.scenery.ContainsKey(tile.zone.id) &&
            (Urban(tile, plan) || modern && UrbanFabric.ModernZone(g, tile.zone));
        // 逐格先查好是不是水、算不算城里(逐像素查格子太慢)
        var liquid = new bool[c.W * c.H];
        var town = new bool[c.W * c.H];
        for (int ty = 0; ty < c.H; ty++)
        for (int tx = 0; tx < c.W; tx++)
        {
            WorldTile tile = World.world.GetTile(c.X0 + tx, c.Y0 + ty);
            liquid[ty * c.W + tx] = tile?.Type != null && tile.Type.liquid;
            town[ty * c.W + tx] = !liquid[ty * c.W + tx] && Town(tile);
        }
        bool LiquidAt(int px, int py) => c.In(px, py) && liquid[py / s * c.W + px / s];
        // ① 驳岸：城里挨着水的一圈陆地像素
        var shore = new List<(int px, int py, int dx, int dy)>();
        for (int py = 0; py < c.PH; py++)
        for (int px = 0; px < c.PW; px++)
        {
            if (LiquidAt(px, py)) continue;
            byte k = c.Kind(px, py);
            if (k is KOff or KBuilding or KFixed or KAvenue or KWall or KCenter or KWater) continue;
            int dx = LiquidAt(px + 1, py) ? 1 : LiquidAt(px - 1, py) ? -1 : 0, dy = LiquidAt(px, py + 1) ? 1 : LiquidAt(px, py - 1) ? -1 : 0;
            if (dx == 0 && dy == 0) continue;
            if (!town[py / s * c.W + px / s]) continue;
            shore.Add((px, py, dx, dy));
        }
        // 古代的城：岸边是草滩、泥滩，不砌一圈石头描边
        if (!modern)
        {
            GrassBank(c, liquid, town, UrbanFabric.SeedOf(c.City));
            shore.Clear();
        }
        foreach ((int px, int py, int dx, int dy) in shore)
        {
            c.Put(px, py, (px + py) % 3 == 0 ? EmbankmentDark : Embankment, KWall);
            if (!modern) continue;
            // 近代：驳岸里面一条滨水步道，再里面隔几步一棵树
            int ix = px - dx, iy = py - dy;
            if (c.Kind(ix, iy) is KGround or KLot or KStreet or KAlley or KPlaza or KEmpty && !LiquidAt(ix, iy))
                c.Put(ix, iy, Promenade, KPlaza);
            int tx = px - 2 * dx, ty = py - 2 * dy;
            if ((px * 3 + py * 5) % 4 == 0 && c.Kind(tx, ty) is KGround or KLot or KEmpty && !LiquidAt(tx, ty))
                c.Put(tx, ty, TreeDark, KGround);
        }
        // ② 城门大街过水处架石拱桥(古代；近代的干道过河另有桥)：大街那一列/行上，两头都是本城的陆地、水面不过五格
        if (plan.gateX != int.MinValue)
        {
            ArchBridges(c, plan, true, plan.gateX - c.X0);
            ArchBridges(c, plan, false, plan.gateY - c.Y0);
        }
        // ③ 华夏城门大街上立牌坊：城心两条中线上、离城心五格处横跨大街
        if (plan.family == "huaxia" && plan.axis && plan.built.Count >= 3 && !modern)
            foreach ((int dx, int dy) in new[] { (0, 5), (0, -5), (5, 0), (-5, 0) })
                Paifang(c, plan.gateX + dx - c.X0, plan.gateY + dy - c.Y0, dx != 0);
    }

    private static void ArchBridges(Canvas c, CityPlan plan, bool vertical, int line)
    {
        int s = DetailScale, length = vertical ? c.H : c.W;
        if (line < 0 || line >= (vertical ? c.W : c.H)) return;
        WorldTile At(int t) => World.world.GetTile(c.X0 + (vertical ? line : t), c.Y0 + (vertical ? t : line));
        bool Ours(WorldTile tile) => tile?.Type != null && !tile.Type.liquid && tile.zone?.city == c.City && Urban(tile, plan);
        int t0 = 0;
        while (t0 < length)
        {
            WorldTile tile = At(t0);
            if (tile?.Type == null || !tile.Type.liquid)
            {
                t0++;
                continue;
            }
            int t1 = t0;
            while (t1 + 1 < length && At(t1 + 1)?.Type != null && At(t1 + 1).Type.liquid) t1++;
            if (t1 - t0 < 5 && OnArm(plan, vertical ? plan.gateX : c.X0 + t0, vertical ? c.Y0 + t0 : plan.gateY) && t0 > 0 && t1 + 1 < length && Ours(At(t0 - 1)) && Ours(At(t1 + 1)))
                for (int t = t0; t <= t1; t++)
                for (int a = 0; a < s; a++)
                for (int b = 0; b < s; b++)
                {
                    int px = vertical ? line * s + b : t * s + a, py = vertical ? t * s + a : line * s + b;
                    if (c.Kind(px, py) == KAvenue) continue;
                    bool rail = b == 0 || b == s - 1;
                    // 拱：桥面中段亮一点
                    float mid = ((t - t0) * s + a + 0.5f) / ((t1 - t0 + 1) * s);
                    Color32 deck = Darker(ArchBridge, 0.92f + 0.16f * Mathf.Sin(mid * Mathf.PI));
                    c.Put(px, py, rail ? ArchBridgeRail : deck, KAvenue);
                }
            t0 = t1 + 1;
        }
    }

    // 牌坊：俯看是横跨大街的一道顶(青绿琉璃)，两头、中间露出红柱
    private static void Paifang(Canvas c, int tx, int ty, bool vertical)
    {
        int s = DetailScale;
        if (tx < 0 || ty < 0 || tx >= c.W || ty >= c.H) return;
        int cx = tx * s + s / 2, cy = ty * s + s / 2;
        if (c.Kind(cx, cy) != KAvenue) return;
        for (int k = -s / 2 - 1; k <= s / 2; k++)
        {
            int px = vertical ? cx : cx + k, py = vertical ? cy + k : cy;
            bool post = k == -s / 2 - 1 || k == s / 2 || k == 0;
            c.Put(px, py, post ? PaifangRed : PaifangRoof, KAvenue);
            int qx = vertical ? cx + 1 : cx + k, qy = vertical ? cy + k : cy + 1;
            if (!post) c.Put(qx, qy, Darker(PaifangRoof, 1.25f), KAvenue);
        }
    }

    #endregion
}
