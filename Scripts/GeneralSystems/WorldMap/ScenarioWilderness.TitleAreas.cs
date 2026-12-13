using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems.WorldMap;

// 剧本编辑器预览里的"对照法理范围归位"(开局见 WorldMapScenario.AlignTitleAreas，规矩照那边，改了那边这里和网页版
// RegimeEditor/scenario-preview.js 的 titlePlan 也要改)：
//   · 地块在哪个地区的范围里(WorldMapTitleAreas)就归这个地区的城：本国在这里有城的归本国最近的，没有的归这个地区里最近的；
//     刷的、历史范围、州府治所分的地块只在本国的城之间换；城心那块不动，城心两块以内不划给别国；边墙、高原外缘那一侧的城排在后面；
//   · 州府治所开局各立一座城(见 WorldMapScenario.AddSeatCities)，这里一并算上：图上仍记在本行政区最近的剧本城名下，
//     法理按治所所在的地区另记(见 TitleAt)；
//   · 一座城也没有的地区开局补一座小城、领整个地区(见 AddEmptyAreas)，这里记作补小国；
//   · 铺不到的地先照开局收拾补空小国(见 WorldMapScenario.AbsorbEnclosedFillers)：落在某国写明据有的地区里的归那国，只挨着一国的并进那国，
//     零碎的随走得到的最近的城，近代的全图分给剧本国；剩下的才是补小国；
//   · 无人区照同一份范围挂，极北等范围外的随陆上最近的范围；归在那个地区有城的国家，挨着补空小国、没有哪国写明据有的归补的小国；
//   · 整份另写城与地区的剧本、导入地图没有这份范围，只收拾补空小国；照原图分地的都不管。
public static partial class ScenarioWilderness
{
    private const int SeatGuard = 2, MinAreaZones = 4, MinFillerZones = 8, AreaMargin = 8;
    private const float SeatMerge = 0.3f, SeatSeatMerge = 0.12f, SameNameDegrees = 1f;

    // 一座城：剧本的(下标同 Seats)，再是州府治所
    private sealed class Unit
    {
        public int X, Y, Zone, Division = -1;
        public string Region, Owner;
        public WorldMapPolity Polity;
        public bool Claimant, Home;
        public byte Side;
    }

    // 一个地区里一组城在这一带各走得到哪些地块(只在地区四周一圈里走)
    private sealed class Reach
    {
        public List<int> Units;
        public int X0, Y0, W, H;
        public int[] Near;
    }

    private sealed class TitlePlan
    {
        public Layout Layout;
        public int Revision;
        // 全图分给剧本国(见 WorldMapEra.FullPartition)
        public bool Whole;
        // Area 去掉了剧本自带法理写到的地区，Ground 为全份
        public string[] Area, Ground;
        public readonly List<Unit> Units = new();
        public readonly Dictionary<string, List<int>> ByRegion = new();
        public readonly Dictionary<string, (int x0, int y0, int x1, int y1)> Boxes = new();
        public readonly Dictionary<(string, string), Reach> Reaches = new();
        public readonly Dictionary<(WorldMapPolity, int), List<int>> Members = new();
        public readonly HashSet<WorldMapPolity> Anchored = new();
        public readonly Dictionary<string, List<int>> Claimants = new();
        public List<FrontierWalls.Line> Lines;
        public bool[] Walls;
        // 各地区有几块城领得了的地
        public Dictionary<string, int> Settled;
        // 各块地走得到的最近的城
        public int[] Nearest;
        public int[] Outer;
    }

    private static TitlePlan _plan;
    // 各块地落在哪个地区的范围里：只看网格，多边形判断慢，留着
    private static string[] _areas;
    private static (float west, float bottom, float side, int w, int h) _areasKey;
    // 预览里有主的地块，法理与所归的城不同的另记(州府治所)
    private static string[] _landTitle;

    // 这块有主的地挂哪块王国法理；与所归的城一样为 null
    public static string TitleAt(int zone) => _landTitle != null && zone >= 0 && zone < _landTitle.Length ? _landTitle[zone] : null;

    private static string[] Areas(Layout layout)
    {
        var key = (layout.West, layout.Bottom, layout.ZoneDegrees, layout.W, layout.H);
        if (_areas != null && _areasKey == key) return _areas;
        var areas = new string[layout.W * layout.H];
        float tile = layout.ZoneDegrees / 8f;
        for (int z = 0; z < areas.Length; z++)
            if (layout.Land[z] >= 6)
                areas[z] = WorldMapTitleAreas.Zone(layout.West + (z % layout.W * 8 + 4) * tile, layout.Bottom + (z / layout.W * 8 + 4) * tile,
                    layout.ZoneDegrees);
        _areasKey = key;
        return _areas = areas;
    }

    // 城、国家、行政区没变就留着；不对照的剧本为 null
    private static TitlePlan PlanTitles(Layout layout, WorldMapEra era)
    {
        if (era == null || era.exact || layout?.Cost == null || layout.Seats.Count == 0) return null;
        if (_plan != null && _plan.Layout == layout && _plan.Revision == ScenarioEditing.StructureRevision) return _plan;
        var plan = new TitlePlan { Layout = layout, Revision = ScenarioEditing.StructureRevision, Whole = era.FullPartition(),
            Area = era.OwnWorld || era.map != null ? new string[layout.W * layout.H] : Areas(layout) };
        plan.Ground = plan.Area;
        // 剧本自带法理写到的地区不对照
        if (era.titles is { Count: > 0 })
        {
            var titled = new HashSet<string>(era.titles.Where(title => title?.cities != null).SelectMany(title => title.cities));
            var regions = new HashSet<string>(ScenarioEditing.Cities.Where(city => titled.Contains(city.id)).Select(city => city.region));
            if (regions.Count > 0) plan.Area = plan.Area.Select(region => region != null && regions.Contains(region) ? null : region).ToArray();
        }
        var cities = new Dictionary<string, WorldMapCity>();
        foreach (WorldMapCity city in ScenarioEditing.Cities)
            if (city?.id != null && !cities.ContainsKey(city.id)) cities[city.id] = city;
        var placed = new List<(float lon, float lat, bool seat)>();
        var own = new Dictionary<WorldMapPolity, List<WorldMapCity>>();
        for (int i = 0; i < layout.Seats.Count; i++)
        {
            WorldMapCity city = cities[layout.Seats[i]];
            WorldMapPolity polity = ScenarioEditing.OwnerOf(city);
            Vector2Int at = layout.SeatTile[i];
            plan.Units.Add(new Unit
            {
                X = at.x, Y = at.y, Zone = layout.SeatZone[i], Region = city.region ?? "", Polity = polity,
                Owner = polity == null ? "c:" + city.id : "p:" + polity.id, Division = polity == null ? -1 : ScenarioEditing.DivisionOf(polity, city.id)
            });
            placed.Add((city.lon, city.lat, false));
            if (polity != null) (own.TryGetValue(polity, out List<WorldMapCity> list) ? list : own[polity] = new List<WorldMapCity>()).Add(city);
        }
        AddSeatUnits(plan, era, placed, own);
        foreach (Unit unit in plan.Units)
        {
            unit.Side = AlpineSide(layout, unit.Zone);
            unit.Claimant = unit.Polity?.regions?.Contains(unit.Region) == true;
            unit.Home = unit.Polity is { empire: false } && cities.TryGetValue(unit.Polity.capital ?? "", out WorldMapCity capital) &&
                        capital.region == unit.Region;
        }
        for (int i = 0; i < plan.Units.Count; i++)
            (plan.ByRegion.TryGetValue(plan.Units[i].Region, out List<int> list) ? list : plan.ByRegion[plan.Units[i].Region] = new List<int>()).Add(i);
        for (int z = 0; z < plan.Area.Length; z++)
        {
            if (plan.Area[z] is not string region) continue;
            int x = z % layout.W, y = z / layout.W;
            plan.Boxes[region] = plan.Boxes.TryGetValue(region, out var box)
                ? (Mathf.Min(box.x0, x), Mathf.Min(box.y0, y), Mathf.Max(box.x1, x + 1), Mathf.Max(box.y1, y + 1)) : (x, y, x + 1, y + 1);
        }
        plan.Lines = FrontierWalls.Build(WorldMapScenario.WallLines(era, layout.Frame, layout.Size));
        plan.Walls = WallZones(layout, era);
        return _plan = plan;
    }

    // 州府治所开局立的城(取舍同 WorldMapScenario.AddSeatCities)
    private static void AddSeatUnits(TitlePlan plan, WorldMapEra era, List<(float lon, float lat, bool seat)> placed,
        Dictionary<WorldMapPolity, List<WorldMapCity>> own)
    {
        Layout layout = plan.Layout;
        float tile = layout.ZoneDegrees / 8f;
        static float Distance(float lonA, float latA, float lonB, float latB)
        {
            float dx = (lonA - lonB) * Mathf.Cos((latA + latB) * 0.5f * Mathf.Deg2Rad), dy = latA - latB;
            return dx * dx + dy * dy;
        }
        foreach (WorldMapPolity polity in era.polities)
            for (int division = -1; division < (polity.divisions?.Count ?? 0); division++)
            {
                List<float[]> points = ScenarioEditing.SeatsOf(polity, division);
                if (points is not { Count: > 0 } || !own.TryGetValue(polity, out List<WorldMapCity> cities)) continue;
                plan.Anchored.Add(polity);
                if (layout.SizeIndex == 0) continue;
                foreach (float[] point in points)
                {
                    if (point == null || point.Length < 2) continue;
                    float lon = point[0], lat = point[1];
                    if (!WorldMapData.SeatName(era.id, lon, lat, out string zh, out _)) continue;
                    int tx = Mathf.FloorToInt((lon - layout.West) / tile), ty = Mathf.FloorToInt((lat - layout.Bottom) / tile);
                    if (tx < 4 || ty < 4 || tx >= layout.W * 8 - 4 || ty >= layout.H * 8 - 4) continue;
                    if (cities.Any(city => city.zh == zh && Distance(city.lon, city.lat, lon, lat) < SameNameDegrees * SameNameDegrees)) continue;
                    bool capital = division >= 0 && polity.divisions[division].capital is { Length: >= 2 } home && Distance(home[0], home[1], lon, lat) < 0.0004f;
                    if (placed.Any(city =>
                        {
                            float merge = city.seat || capital ? SeatSeatMerge : SeatMerge;
                            return Distance(city.lon, city.lat, lon, lat) < merge * merge;
                        })) continue;
                    string region = WorldMapTitleAreas.At(lon, lat);
                    int zone = ty / 8 * layout.W + tx / 8;
                    if (region == null || plan.Area[zone] == null)
                        region = cities.OrderBy(city => Distance(city.lon, city.lat, lon, lat)).First().region;
                    plan.Units.Add(new Unit { X = tx, Y = ty, Zone = zone, Region = region ?? "", Polity = polity, Owner = "p:" + polity.id, Division = division });
                    placed.Add((lon, lat, true));
                }
            }
    }

    // 这国某行政区的城(连同治所立的)；一座也没有的归京畿
    private static List<int> UnitsOf(TitlePlan plan, WorldMapPolity polity, int division)
    {
        if (plan.Members.TryGetValue((polity, division), out List<int> members)) return members;
        members = Enumerable.Range(0, plan.Units.Count).Where(i => plan.Units[i].Polity == polity && plan.Units[i].Division == division).ToList();
        if (members.Count == 0 && division >= 0) members = UnitsOf(plan, polity, -1);
        return plan.Members[(polity, division)] = members;
    }

    private static List<int> PolitySeats(TitlePlan plan, WorldMapPolity polity) =>
        Enumerable.Range(0, plan.Layout.Seats.Count).Where(i => plan.Units[i].Polity == polity).ToList();

    private static int NearestUnit(TitlePlan plan, IEnumerable<int> units, int tx, int ty, Func<Unit, bool> match = null)
    {
        int best = -1;
        long nearest = long.MaxValue;
        foreach (int index in units)
        {
            Unit unit = plan.Units[index];
            if (match != null && !match(unit)) continue;
            long dx = unit.X - tx, dy = unit.Y - ty, distance = dx * dx + dy * dy;
            if (distance >= nearest) continue;
            nearest = distance;
            best = index;
        }
        return best;
    }

    private static bool Walled(TitlePlan plan, Unit unit, int z) => plan.Lines.Count > 0 &&
        FrontierWalls.Behind(plan.Lines, new Vector2(unit.X, unit.Y), new Vector2(z % plan.Layout.W * 8 + 4, z / plan.Layout.W * 8 + 4));

    // 这块地归这个地区的哪座城(owner 为只看这一国的)；没有为 -1。land 为真先照陆路走得到的最近的
    private static int PickUnit(TitlePlan plan, string region, string owner, int z, bool land)
    {
        if (!plan.Reaches.TryGetValue((region, owner), out Reach reach)) plan.Reaches[(region, owner)] = reach = new Reach { Units = UnitsIn(plan, region, owner) };
        if (reach.Units.Count == 0) return -1;
        Layout layout = plan.Layout;
        byte side = AlpineSide(layout, z);
        if (land)
        {
            if (reach.Near == null) Walk(plan, region, reach);
            int x = z % layout.W - reach.X0, y = z / layout.W - reach.Y0, near = reach.Near[y * reach.W + x];
            if (near >= 0 && !AcrossRim(plan.Units[near].Side, side) && !Walled(plan, plan.Units[near], z)) return near;
        }
        int tx = z % layout.W * 8 + 4, ty = z / layout.W * 8 + 4;
        int best = NearestUnit(plan, reach.Units, tx, ty, unit => !AcrossRim(unit.Side, side) && !Walled(plan, unit, z));
        if (best < 0) best = NearestUnit(plan, reach.Units, tx, ty, unit => !Walled(plan, unit, z));
        return best >= 0 ? best : NearestUnit(plan, reach.Units, tx, ty, unit => unit.Home);
    }

    private static List<int> UnitsIn(TitlePlan plan, string region, string owner)
    {
        if (!plan.ByRegion.TryGetValue(region, out List<int> all)) return new List<int>();
        if (owner != null) return all.Where(index => plan.Units[index].Owner == owner).ToList();
        // 归别国时，先给剧本写明据有这个地区的国家
        List<int> claimants = all.Where(index => plan.Units[index].Claimant).ToList();
        return claimants.Count > 0 ? claimants : all;
    }

    // 从这几座城按地形代价往外走，走到这个地区四周一圈为止
    private static void Walk(TitlePlan plan, string region, Reach reach)
    {
        Layout layout = plan.Layout;
        var box = plan.Boxes[region];
        int x0 = Mathf.Max(0, box.x0 - AreaMargin), y0 = Mathf.Max(0, box.y0 - AreaMargin);
        int x1 = Mathf.Min(layout.W, box.x1 + AreaMargin), y1 = Mathf.Min(layout.H, box.y1 + AreaMargin);
        reach.X0 = x0;
        reach.Y0 = y0;
        reach.W = x1 - x0;
        reach.H = y1 - y0;
        reach.Near = NearestWithin(plan, reach.Units, x0, y0, reach.W, reach.H);
    }

    // 一块范围里各块地走得到的最近的城(Units 的下标，走不到为负)
    private static int[] NearestWithin(TitlePlan plan, List<int> units, int x0, int y0, int width, int height)
    {
        Layout layout = plan.Layout;
        int n = width * height;
        var owner = new int[n];
        var cost = new int[n];
        var wild = new bool[n];
        var wall = new bool[n];
        for (int i = 0; i < n; i++)
        {
            int z = (i / width + y0) * layout.W + i % width + x0;
            owner[i] = ScenarioPreviewRules.Unclaimed;
            cost[i] = layout.Cost[z];
            wild[i] = layout.Region[z] >= 0;
            wall[i] = plan.Walls[z];
        }
        var budget = new int[plan.Units.Count];
        var cap = new int[plan.Units.Count];
        foreach (int index in units)
        {
            budget[index] = (width + height) * MassifCost;
            cap[index] = int.MaxValue;
            int x = plan.Units[index].Zone % layout.W - x0, y = plan.Units[index].Zone / layout.W - y0;
            if (x >= 0 && y >= 0 && x < width && y < height && owner[y * width + x] < 0) owner[y * width + x] = index;
        }
        ScenarioPreviewRules.Spread(width, height, owner, cost, wild, wall, budget, cap);
        return owner;
    }

    // 写明据有这个地区的国家里离这块地最近的城；没有哪国写明为 -1
    private static int ClaimantUnit(TitlePlan plan, string region, int z)
    {
        if (region == null) return -1;
        if (!plan.Claimants.TryGetValue(region, out List<int> units))
            plan.Claimants[region] = units = Enumerable.Range(0, plan.Units.Count).Where(i => plan.Units[i].Polity?.regions?.Contains(region) == true).ToList();
        return NearestUnit(plan, units, z % plan.Layout.W * 8 + 4, z / plan.Layout.W * 8 + 4);
    }

    // 补空小国：归哪国的改成那国的城，title 记它落在的地区
    private static void SettleFillers(TitlePlan plan, int[] owner, string[] title)
    {
        Layout layout = plan.Layout;
        plan.Nearest ??= NearestWithin(plan, Enumerable.Range(0, plan.Units.Count).ToList(), 0, 0, layout.W, layout.H);
        void Give(int z, int unit)
        {
            owner[z] = unit;
            if (plan.Area[z] != null) title[z] = plan.Area[z];
        }
        for (int z = 0; z < owner.Length; z++)
        {
            if (owner[z] != ScenarioPreviewRules.Filler) continue;
            int near = plan.Nearest[z], unit = ClaimantUnit(plan, plan.Area[z] ?? (near >= 0 ? plan.Units[near].Region : null), z);
            if (unit < 0 && plan.Whole)
                unit = near >= 0 ? near : NearestUnit(plan, Enumerable.Range(0, plan.Units.Count), z % layout.W * 8 + 4, z / layout.W * 8 + 4);
            if (unit >= 0) Give(z, unit);
        }
        // 剩下的按连成的片看
        var piece = new Dictionary<int, int>();
        var pieces = new List<List<int>>();
        var neighbours = new Dictionary<string, HashSet<string>>();
        for (int start = 0; start < owner.Length; start++)
        {
            if (owner[start] != ScenarioPreviewRules.Filler || piece.ContainsKey(start)) continue;
            var zones = new List<int> { start };
            var around = new HashSet<string>();
            piece[start] = pieces.Count;
            for (int k = 0; k < zones.Count; k++)
            {
                int x = zones[k] % layout.W, y = zones[k] / layout.W;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0 || x + dx < 0 || y + dy < 0 || x + dx >= layout.W || y + dy >= layout.H) continue;
                    int next = (y + dy) * layout.W + x + dx;
                    if (owner[next] >= 0) around.Add(plan.Units[owner[next]].Owner);
                    else if (dx * dy == 0 && owner[next] == ScenarioPreviewRules.Filler && !piece.ContainsKey(next))
                    {
                        piece[next] = pieces.Count;
                        zones.Add(next);
                    }
                }
            }
            if (zones.Count >= MinFillerZones) neighbours["f:" + pieces.Count] = around;
            pieces.Add(zones);
        }
        Dictionary<string, string> absorbed = ScenarioFillerRules.Absorptions(neighbours);
        for (int i = 0; i < pieces.Count; i++)
        {
            bool small = pieces[i].Count < MinFillerZones;
            if (!absorbed.TryGetValue("f:" + i, out string target) && !small) continue;
            List<int> units = target == null ? null : Enumerable.Range(0, plan.Units.Count).Where(k => plan.Units[k].Owner == target).ToList();
            foreach (int z in pieces[i])
            {
                int unit = small ? plan.Nearest[z] : NearestUnit(plan, units, z % layout.W * 8 + 4, z / layout.W * 8 + 4);
                if (unit < 0) continue;
                if (small) owner[z] = unit;
                else Give(z, unit);
            }
        }
    }

    // owner：往外铺完的归属(Units 的下标、Filler、Unclaimed)；fixedZones 为历史范围分的、刷的
    private static void AlignAreas(TitlePlan plan, int[] owner, bool[] fixedZones, string[] title)
    {
        Layout layout = plan.Layout;
        int n = owner.Length;
        var seat = new bool[n];
        foreach (Unit unit in plan.Units) seat[unit.Zone] = true;
        var fillers = new Dictionary<string, int>();
        var empty = new Dictionary<string, (int zones, int owned)>();
        for (int z = 0; z < n; z++)
        {
            if (plan.Area[z] is not string region || layout.Region[z] >= 0 || owner[z] == ScenarioPreviewRules.Unclaimed) continue;
            if (owner[z] == ScenarioPreviewRules.Filler) fillers[region] = fillers.TryGetValue(region, out int count) ? count + 1 : 1;
            if (plan.ByRegion.ContainsKey(region)) continue;
            empty.TryGetValue(region, out (int zones, int owned) tally);
            empty[region] = (tally.zones + 1, tally.owned + (owner[z] >= 0 ? 1 : 0));
        }
        // 没有城的地区：开局补不补一座城
        var filled = new HashSet<string>();
        foreach (KeyValuePair<string, (int zones, int owned)> pair in empty)
            if (pair.Value.owned == 0 || fillers.TryGetValue(pair.Key, out int count) && count >= MinFillerZones ||
                pair.Value.zones >= MinAreaZones && pair.Value.owned * 2 <= pair.Value.zones) filled.Add(pair.Key);
        for (int z = 0; z < n; z++)
        {
            int holder = owner[z];
            if (holder == ScenarioPreviewRules.Unclaimed || layout.Region[z] >= 0 || seat[z] || plan.Area[z] is not string region) continue;
            Unit current = holder >= 0 ? plan.Units[holder] : null;
            if ((title[z] ?? current?.Region) == region) continue;
            bool settled = fixedZones[z] || current?.Polity != null && plan.Anchored.Contains(current.Polity);
            bool free = !settled && (current == null || Mathf.Max(Mathf.Abs(current.X / 8 - z % layout.W), Mathf.Abs(current.Y / 8 - z / layout.W)) > SeatGuard);
            if (!plan.ByRegion.ContainsKey(region))
            {
                // 补的城落在哪国写明的地区里就归那国
                if (!free || !filled.Contains(region)) continue;
                int claimant = ClaimantUnit(plan, region, z);
                owner[z] = claimant >= 0 ? claimant : ScenarioPreviewRules.Filler;
                title[z] = claimant >= 0 ? region : null;
                continue;
            }
            // 成片的空地补的小城就在这个地区里，照旧
            if (current == null && fillers[region] >= MinFillerZones) continue;
            int target = current == null ? -1 : PickUnit(plan, region, current.Owner, z, true);
            if (target < 0 && free) target = PickUnit(plan, region, null, z, true);
            if (target < 0) continue;
            owner[z] = target;
            title[z] = null;
        }
    }

    // 范围外的陆地离哪块范围里的地最近(四邻走，走不到为 -1)
    private static int[] Outer(TitlePlan plan)
    {
        if (plan.Outer != null) return plan.Outer;
        Layout layout = plan.Layout;
        int n = plan.Area.Length;
        var from = new int[n];
        var queue = new Queue<int>();
        for (int z = 0; z < n; z++)
        {
            from[z] = plan.Ground[z] == null ? -1 : z;
            if (from[z] >= 0) queue.Enqueue(z);
        }
        while (queue.Count > 0)
        {
            int z = queue.Dequeue();
            for (int d = 0; d < 4; d++)
            {
                int next = Neighbour(z, d, layout.W, layout.H);
                if (next < 0 || from[next] >= 0 || layout.Land[next] == 0) continue;
                from[next] = from[z];
                queue.Enqueue(next);
            }
        }
        return plan.Outer = from;
    }

    // 无人区照范围挂哪块法理、归谁：原来推算归哪国的先看那国在这个地区的城。这个地区没有城、开局会补一座的，归写明据有它的那国，
    // 没有哪国写明的归补的小国("f")；范围外的、补不了城的为 false
    private static bool WildTitle(TitlePlan plan, int z, string before, out string region, out string owner, out bool claimed)
    {
        owner = null;
        claimed = false;
        // 范围外的(极北)随陆上最近的范围
        if (plan.Ground[z] == null)
        {
            // 近代没有补的小国，先看离得最近的城是哪国的
            if (before == null && plan.Whole)
                before = plan.Units[NearestUnit(plan, Enumerable.Range(0, plan.Units.Count), z % plan.Layout.W * 8 + 4, z / plan.Layout.W * 8 + 4)].Owner;
            if (Outer(plan)[z] >= 0) z = Outer(plan)[z];
        }
        // 剧本自带的法理图上仍按地区显示，这里照全份
        region = plan.Ground[z];
        if (region == null) return false;
        if (plan.ByRegion.ContainsKey(region))
        {
            int index = before == null ? -1 : PickUnit(plan, region, before, z, false);
            if (index < 0) index = PickUnit(plan, region, null, z, false);
            if (index < 0) return false;
            owner = plan.Units[index].Owner;
            claimed = plan.Units[index].Claimant;
            return true;
        }
        if (plan.Settled == null)
        {
            plan.Settled = new Dictionary<string, int>();
            for (int i = 0; i < plan.Area.Length; i++)
                if (plan.Ground[i] is string id && plan.Layout.Region[i] < 0 && plan.Layout.Cost[i] != 0)
                    plan.Settled[id] = plan.Settled.TryGetValue(id, out int count) ? count + 1 : 1;
        }
        if (!plan.Settled.TryGetValue(region, out int zones) || zones < MinAreaZones) return false;
        int claimant = ClaimantUnit(plan, region, z);
        owner = claimant >= 0 ? plan.Units[claimant].Owner : "f";
        claimed = claimant >= 0;
        return true;
    }
}
