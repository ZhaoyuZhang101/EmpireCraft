using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems.WorldMap;

// 按所选时代在地球地图上摆城建国，并按本模组规则落好文化、科技、制度、王国法理(一地区一法理)、帝国法理、天下：
// 1. 分城(与 Tools/WorldMap/check_eras.py 一致)：国家点名的城先归它，其余归"认领了该地区、都城最近"的国家，谁都不认领的各自独立；
// 2. 各文化先定科技档与制度节点(新建国家按文化定政体，所以要在建国之前)；
// 3. 逐国建城：都城由开国之君立国，其余城由同国族人建城；城心若是纯沙漠改成绿洲，免得成了住不了人的荒地；
// 4. 地区立王国法理、时代给的帝国核心挂上法理，再称帝、附庸入帝国、周室入战国，最后排天下、补科技首扫
public static class WorldMapScenario
{
    // 开局摆城时为真：新城不按部落分迁、城邦殖民分出去(见 CityPatch.CityBuilt)
    public static bool Building { get; private set; }

    private static readonly int[] Households = { 12, 12, 7, 4 };
    // 开局人口：本地区当年的史载人口(见 WorldMapData.RegionPopulation)按城的等级分给本地区各城，
    // 再按 PeopleScale 折成游戏里的人数(一城装不下一州一府的人)，限在 MinPeople~MaxPeople；没有史料的地区照旧按等级给几户
    private const float PeopleScale = 100f, MinPeople = 300f, MaxPeople = 60000f;
    private static readonly float[] RankWeight = { 3f, 2f, 1.2f, 0.8f };
    private static readonly Dictionary<string, float> _regionWeight = new();
    // 开局要按人口盖房、补粮的城(进世界后分帧做，见 TickDevelop)
    private static readonly Queue<(City city, float people)> _develop = new();
    // 分城时从都城往外算地形代价的上限(区块代价，平原一块算 1)
    private const float CostLimit = 600f;
    // 开局辖地：按城的等级能铺多远(地形代价)、最多几块(再受模组设置的每城上限)
    internal static readonly float[] TerritoryBudget = { 9f, 9f, 7f, 5f };
    internal static readonly int[] TerritoryCap = { 40, 40, 28, 16 };

    private sealed class PlannedCity
    {
        public WorldMapCity data;
        public WorldMapRegion region;
        // 本时代的城市等级(时代文件可另给，如 1628 年的莫斯科、维也纳)
        public int rank;
        public string name;
        public string culture;
        // 单设的原版物种(剧本 species 表，或补空城随最近剧本城)；空的随所在国家，再照文化(见 CitySpecies)
        public string species;
        public Vector2Int tile;
        public PlannedPolity owner;
        public City city;
        // 补空立的随机小国：没有史料，城名国名按本地文化随机起
        public bool random;
        // 补空城落在哪个剧本地区：走得到的最近剧本城所在的地区(region 是补空自己起的，不在任何一国的 r 里，见 ClaimingPolity)；
        // homeOwner 是那座剧本城的主人(全图分给剧本国时，没人认领的地区归它，见 PartitionFillers)
        public WorldMapRegion home;
        public PlannedPolity homeOwner;
        // 城心那块地；建城时原版顺手领的一圈退过了没有(见 ReleaseFoundingRings)
        public TileZone seat;
        public bool ringReleased;
        // 州府治所建的城(见 AddSeatCities)：属本国哪个行政区(-1 都城直辖)；剧本城为 NotSeat，照 era 文件的城单
        public int seatDivision = NotSeat;
        public bool IsSeat => seatDivision != NotSeat;
        // 县级治所建的城(见 AddCountyCities)：只在原位或贴邻一块地落脚，落不下就不建
        public bool county;
    }

    private const int NotSeat = int.MinValue;

    private sealed class PlannedPolity
    {
        public WorldMapPolity data;
        public string name;
        public string culture;
        // 单设的原版物种(剧本国家的 species、独立城与部落圈单设的)：君主、宗室、名人与本国没单设的城都用它；空的照文化(见 RulerSpecies)
        public string species;
        public PlannedCity capital;
        public readonly List<PlannedCity> cities = new();
        public Kingdom kingdom;
        public Empire empire;
        // 开局生成了实体的宗室后妃(无小人模式下只有事件点了名的，见 CreateKin)
        public readonly List<(Actor actor, WorldMapPerson person)> kin = new();
        // 记成族谱人的宗室后妃(没有实体，见 RecordKin)
        public readonly List<(PersonalClanIdentity identity, WorldMapPerson person)> virtualKin = new();
        // 开国之君与 kin 按剧本序号排的人(没造成的为空)：后妃的丈夫、子女的生母、娘家按序号找。
        // kinByIndex 是生成了实体的，kinRecords 是记成族谱人的，同一序号至多一边有
        public Actor founder;
        public readonly List<Actor> kinByIndex = new();
        public readonly List<PersonalClanIdentity> kinRecords = new();
        // 名将名臣：生成了实体的 actor 有、identity 为空；记成族谱人的 identity 有、actor 为空(见 CreateFamous)
        public readonly List<(Actor actor, PersonalClanIdentity identity, WorldMapFamous person)> famous = new();
        // 原始部落圈里立的部落(进世界后改原始政体，见 MakeTribes)
        public bool tribe;
        // 按共用省界自动设的行政区(见 SharedDivisions)；剧本自己写了 divisions 的不设
        public readonly List<WorldMapDivision> autoDivisions = new();
    }

    private static WorldMapEra _era;
    // 这张图的经纬框与区块数(长城、关隘按经纬度落格，见 WorldMapWalls)
    private static WorldMapFrame _frame;
    private static Vector2Int _size;
    private static int _sizeIndex;
    private static int _fillerStart;
    private static List<PlannedCity> _cities = new();
    private static List<PlannedPolity> _polities = new();
    // 开局即流亡的国家(见 BuildExiles)：建好后并入 _polities
    private static readonly List<PlannedPolity> _exiles = new();
    private static readonly Dictionary<string, Subspecies> _subspecies = new();
    private static readonly HashSet<TileZone> _usedZones = new();

    public static void Schedule(WorldMapFrame frame, Vector2Int size, int sizeIndex, WorldMapEra era,
        Action<Action, string, bool> step)
    {
        step(SetupLaws, "World Map: Plan", false);
        step(() => Plan(frame, size, sizeIndex, era), "World Map: Plan", false);
        step(SetupCultures, "World Map: Cultures", false);
        step(() => BuildBatch(0), "World Map: Realms", false);
        step(() => SettleRealms(0), "World Map: Settle", false);
        step(SpreadTerritory, "World Map: Territory", false);
        step(PlanFillers, "World Map: Fill", false);
        step(() => BuildBatch(_fillerStart), "World Map: Fill", false);
        step(() => SettleRealms(_fillerStart), "World Map: Fill", false);
        step(FillTerritory, "World Map: Territory", false);
        step(AbsorbEnclosedFillers, "World Map: Fill", false);
        step(AlignTitleAreas, "World Map: Fill", false);
        step(ConformSharedBorders, "World Map: Fill", false);
        step(MendFragments, "World Map: Fill", false);
        step(BuildTitles, "World Map: De Jure", false);
        step(BuildEmpires, "World Map: Empires", false);
        step(Finish, "World Map: Tianxia", false);
    }

    #region 分城

    private static void Plan(WorldMapFrame frame, Vector2Int size, int sizeIndex, WorldMapEra era)
    {
        _era = era;
        _onStage = ScenarioEventSystem.PlotNames(era);
        // 开局铺设就要按开着无人区算(见 WorldMapEra.own_wilderness)
        WorldMapWilderness.SetOwnWild(era?.own_wilderness == true);
        _frame = frame;
        _size = size;
        frame.Bounds(size, out _, out float degreesPerTile);
        WorldMapScale.SetFromFrame(degreesPerTile);
        _regionWeight.Clear();
        _develop.Clear();
        _sizeIndex = sizeIndex;
        _fillerStart = 0;
        // 这一时代的长城、边墙作开局的农牧分界(见 WorldMapZones.SetWalls)
        WorldMapZones.SetWalls(WallLines(era, frame, size));
        _wallLines = null;
        _defaultAdministrativeCities.Clear();
        _cityTerrainReach.Clear();
        _wildAnchors.Clear();
        _fillerSites.Clear();
        _frontier.Clear();
        WorldMapZones.SetClosed(null);
        _paintedZones.Clear();
        _anchoredZones.Clear();
        _cities = new List<PlannedCity>();
        _polities = new List<PlannedPolity>();
        _subspecies.Clear();
        _usedZones.Clear();
        int width = size.x * 64, height = size.y * 64;
        var byId = new Dictionary<string, PlannedCity>();
        foreach (WorldMapCity data in WorldMapData.Cities)
        {
            WorldMapRegion region = WorldMapData.Region(data.region);
            int rank = era.RankOf(data);
            if (region == null || !data.ActiveIn(era.year) || sizeIndex == 0 && rank > 2) continue;
            Vector2Int tile = EarthTerrain.TileOf(frame, size, data.lon, data.lat);
            if (tile.x < 4 || tile.y < 4 || tile.x >= width - 4 || tile.y >= height - 4) continue;
            var planned = new PlannedCity
            {
                data = data, region = region, rank = rank, name = data.NameIn(era.year), tile = tile,
                culture = era.RegionCulture(region),
                species = era.species != null && era.species.TryGetValue(data.id, out string own) ? KnownSpecies(own) : null
            };
            _cities.Add(planned);
            byId[data.id] = planned;
        }
        var allData = WorldMapData.Cities.GroupBy(city => city.id).ToDictionary(group => group.Key, group => group.First());
        var polityById = new Dictionary<string, PlannedPolity>();
        _exiles.Clear();
        foreach (WorldMapPolity data in era.polities)
        {
            var polity = new PlannedPolity { data = data, name = data.Name, species = KnownSpecies(data.species) };
            // 开局即流亡的(大韩民国临时政府)：不占城、不认领地区，各国建好后再立在东道国都城外(见 BuildExiles)
            if (!string.IsNullOrEmpty(data.exile))
            {
                polity.culture = CultureService.IsValidCulture(data.culture) ? data.culture : null;
                _exiles.Add(polity);
                continue;
            }
            _polities.Add(polity);
            polityById[data.id] = polity;
            foreach (string id in data.cities.Append(data.capital))
                if (id != null && byId.TryGetValue(id, out PlannedCity city) && city.owner == null)
                {
                    city.owner = polity;
                    polity.cities.Add(city);
                }
        }
        // 同一地区几国都认领的，按地形代价归最近的都城(翻山、过漠、跨海都更远)；全都走不到才按直线
        WorldMapZones.Build();
        var costs = new Dictionary<PlannedPolity, float[]>();
        foreach (PlannedCity city in _cities.Where(city => city.owner == null))
        {
            // 点名独立的城：地区被哪国认领也不归它
            if (era.independent?.Contains(city.data.id) == true) continue;
            PlannedPolity best = null;
            float bestCost = float.PositiveInfinity, bestDistance = float.MaxValue;
            int target = WorldMapZones.IndexOf(city.tile);
            foreach (PlannedPolity polity in _polities)
            {
                if (!polity.data.regions.Contains(city.region.id) ||
                    !allData.TryGetValue(polity.data.capital ?? "", out WorldMapCity seat)) continue;
                if (!costs.TryGetValue(polity, out float[] cost))
                {
                    int source = WorldMapZones.IndexOf(EarthTerrain.TileOf(frame, size, seat.lon, seat.lat));
                    costs[polity] = cost = WorldMapZones.CostFrom(source, CostLimit);
                }
                float distance = Distance(city.data, seat);
                if (cost[target] < bestCost || float.IsInfinity(bestCost) && float.IsInfinity(cost[target]) && distance < bestDistance)
                {
                    bestCost = cost[target];
                    bestDistance = distance;
                    best = polity;
                }
            }
            if (best == null) continue;
            city.owner = best;
            best.cities.Add(city);
        }
        // 谁都不认领的城各自独立，以城名为国名
        foreach (PlannedCity city in _cities.Where(city => city.owner == null))
        {
            var polity = new PlannedPolity { name = city.name, culture = city.culture, species = city.species };
            polity.cities.Add(city);
            city.owner = polity;
            _polities.Add(polity);
        }
        foreach (PlannedPolity polity in _polities)
        {
            polity.capital = polity.data != null && byId.TryGetValue(polity.data.capital ?? "", out PlannedCity seat) &&
                             seat.owner == polity
                ? seat
                : polity.cities.OrderBy(city => city.rank).FirstOrDefault();
            polity.culture ??= CultureService.IsValidCulture(polity.data?.culture) ? polity.data.culture : polity.capital?.culture;
            // 都城排第一个建
            if (polity.capital != null)
            {
                polity.cities.Remove(polity.capital);
                polity.cities.Insert(0, polity.capital);
            }
        }
        _polities.RemoveAll(polity => polity.capital == null);
        MarkTitledRegions(era);
        int seats = AddSeatCities(era, frame, size, sizeIndex);
        int counties = AddCountyCities(era, frame, size, sizeIndex);
        LogService.LogInfo($"[EmpireCraft][世界地图] {era.id}：{_cities.Count} 城(州府治所 {seats}，县 {counties})，{_polities.Count} 国");
    }

    // 州府治所建城(用户 2026-12-11 "之前不是让你用详尽的历史地图和数据去一比一的刻画城市吗"，转群友"洛阳干到长江边上了""郑州干到晋阳去了"
    // "幽州一路打到辽东半岛""整个台湾都算福州"：宋金剧本中国本部只有 68 座剧本城，一座城分到四五个州的地)：
    // era 文件里各国、各行政区的治所锚点(见 Tools/WorldMap/anchors_source.py)，对得上州府名的(seat_names.json，属县、边缘县没有名字)，
    // 离剧本城 SeatMergeDegrees 以外的各建一座三等城，用当年的州府名，归本国、本行政区；文化、地区随本国最近的剧本城。
    // 小图一块地一百多 km，装不下，不建。建城排在各国剧本城之后，选址不占剧本城史实位置那块地(见 _reservedZones)
    private const float SeatMergeDegrees = 0.3f;
    private const float SeatSeatMergeDegrees = 0.12f, SeatRenameDegrees = 1f;
    private const int SeatRank = 3;
    // 剧本城史实位置所在的地块(区块坐标)：州府城选址避开，名城不被先建的州府城挤走
    private static readonly HashSet<Vector2Int> _reservedZones = new();

    private static int AddSeatCities(WorldMapEra era, WorldMapFrame frame, Vector2Int size, int sizeIndex)
    {
        _reservedZones.Clear();
        foreach (PlannedCity city in _cities.Where(city => !city.random)) _reservedZones.Add(new Vector2Int(city.tile.x / 8, city.tile.y / 8));
        if (sizeIndex == 0) return 0;
        int width = size.x * 64, height = size.y * 64, added = 0;
        float merge = SeatMergeDegrees * SeatMergeDegrees, seatMerge = SeatSeatMergeDegrees * SeatSeatMergeDegrees;
        var taken = new HashSet<string>();
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data != null).ToList())
        {
            List<PlannedCity> own = polity.cities.Where(city => city.data != null).ToList();
            if (own.Count == 0) continue;
            void Add(List<float[]> seats, int division)
            {
                if (seats == null) return;
                foreach (float[] seat in seats)
                {
                    if (seat == null || seat.Length < 2) continue;
                    float lon = seat[0], lat = seat[1];
                    if (!WorldMapData.SeatName(era.id, lon, lat, out string zh, out string tw, out string en, out string es, out string ko)) continue;
                    string id = $"seat:{polity.data.id}:{lon.ToString("0.00", global::System.Globalization.CultureInfo.InvariantCulture)},{lat.ToString("0.00", global::System.Globalization.CultureInfo.InvariantCulture)}";
                    if (!taken.Add(id)) continue;
                    Vector2Int tile = EarthTerrain.TileOf(frame, size, lon, lat);
                    if (tile.x < 4 || tile.y < 4 || tile.x >= width - 4 || tile.y >= height - 4) continue;
                    // 本国同名的剧本城就是这个州府，挪到治所(宋金剧本把郑州放在新郑，金郑州治管城)
                    PlannedCity same = own.FirstOrDefault(city => !city.IsSeat && (city.name == zh || city.data.zh == zh) &&
                                                                  Distance(city.data.lon, city.data.lat, lon, lat) < SeatRenameDegrees * SeatRenameDegrees);
                    if (same != null)
                    {
                        if (same.city == null && Distance(same.data.lon, same.data.lat, lon, lat) >= merge)
                        {
                            _reservedZones.Remove(new Vector2Int(same.tile.x / 8, same.tile.y / 8));
                            same.tile = tile;
                            _reservedZones.Add(new Vector2Int(tile.x / 8, tile.y / 8));
                        }
                        continue;
                    }
                    // 剧本城附近的治所就是那座城；州府城之间只合并几乎重合的(均州离光化军才二十多公里，也是两个州)
                    // 行政区治所(WorldMapDivision.capital)照建，除非有城几乎就在那里(金凤翔路治凤翔府，剧本只在二十多公里外的宝鸡有陈仓)
                    WorldMapDivision owned = division >= 0 ? polity.data.divisions[division] : null;
                    bool capital = owned?.capital is { Length: >= 2 } && Distance(owned.capital[0], owned.capital[1], lon, lat) < 0.0004f;
                    if (_cities.Any(city => Distance(city.data.lon, city.data.lat, lon, lat) < (city.IsSeat || capital ? seatMerge : merge))) continue;
                    PlannedCity near = own.OrderBy(city => Distance(city.data.lon, city.data.lat, lon, lat)).First();
                    // 地区照它落在哪块范围里(南宋楚州在淮泗，不随扬州算淮南)，范围外的随最近的剧本城
                    WorldMapRegion local = UsesTitleAreas ? WorldMapData.Region(WorldMapTitleAreas.At(lon, lat) ?? "") : null;
                    if (local != null && _eraTitled.Contains(local.id)) local = null;
                    WorldMapRegion region = local ?? near.region;
                    // 英文是拼音，西语照抄，韩语照繁体转读音(seat_names.json 后三栏；旧数据没有，英文用简体)
                    var data = new WorldMapCity { id = id, zh = zh, tw = tw, en = en, es = es, ko = ko, lon = lon, lat = lat, region = region.id, rank = SeatRank };
                    var planned = new PlannedCity
                    {
                        data = data, region = region, rank = SeatRank, name = WorldMapData.Pick(zh, tw, en, es, ko), tile = tile,
                        culture = near.culture, species = near.species, owner = polity, seatDivision = division
                    };
                    _cities.Add(planned);
                    polity.cities.Add(planned);
                    added++;
                }
            }
            Add(polity.data.seats, -1);
            for (int d = 0; d < (polity.data.divisions?.Count ?? 0); d++) Add(polity.data.divisions[d].seats, d);
        }
        return added;
    }

    // 县级治所建城(用户 2026-12-15 转群友"大幅的不应该更细节呢"：大图史实城和中图一样多，多出的只是补空小国；问答定"华夏各朝都补，只摆望县紧县")：
    // WorldMaps/county_seats.json 里本时代的大县(见 Tools/WorldMap/county_seats_source.py)，只在大图建。离已有的城 CountyMergeDegrees 以内的不建，
    // 和别的城同一块地、或原位连同贴邻一块都占了的也不建(不往外挤，挤开了就不在史实位置)。归最近那座剧本城或州府城的国家、行政区，文化、地区随它
    private const int CountySizeIndex = 2;
    private const float CountyMergeDegrees = 0.15f, CountyReachDegrees = 1.5f;
    private static readonly HashSet<Vector2Int> _cityZones = new();

    private static int AddCountyCities(WorldMapEra era, WorldMapFrame frame, Vector2Int size, int sizeIndex)
    {
        _cityZones.Clear();
        if (sizeIndex < CountySizeIndex) return 0;
        List<WorldMapCounty> counties = WorldMapData.Counties(era);
        if (counties.Count == 0) return 0;
        int width = size.x * 64, height = size.y * 64, added = 0;
        foreach (PlannedCity city in _cities) _cityZones.Add(new Vector2Int(city.tile.x / 8, city.tile.y / 8));
        float merge = CountyMergeDegrees * CountyMergeDegrees, reach = CountyReachDegrees * CountyReachDegrees;
        List<PlannedCity> parents = _cities.Where(city => !city.random && city.owner?.data != null).ToList();
        foreach (WorldMapCounty county in counties)
        {
            Vector2Int tile = EarthTerrain.TileOf(frame, size, county.lon, county.lat);
            if (tile.x < 4 || tile.y < 4 || tile.x >= width - 4 || tile.y >= height - 4) continue;
            var zone = new Vector2Int(tile.x / 8, tile.y / 8);
            if (_cityZones.Contains(zone)) continue;
            if (_cities.Any(city => Distance(city.data.lon, city.data.lat, county.lon, county.lat) < merge)) continue;
            PlannedCity near = null;
            float best = reach;
            foreach (PlannedCity city in parents)
            {
                float d = Distance(city.data.lon, city.data.lat, county.lon, county.lat);
                if (d >= best) continue;
                best = d;
                near = city;
            }
            if (near == null) continue;
            PlannedPolity polity = near.owner;
            WorldMapRegion local = UsesTitleAreas ? WorldMapData.Region(WorldMapTitleAreas.At(county.lon, county.lat) ?? "") : null;
            if (local != null && _eraTitled.Contains(local.id)) local = null;
            WorldMapRegion region = local ?? near.region;
            string id = $"county:{county.lon.ToString("0.00", global::System.Globalization.CultureInfo.InvariantCulture)},{county.lat.ToString("0.00", global::System.Globalization.CultureInfo.InvariantCulture)}";
            string en = string.IsNullOrEmpty(county.en) ? county.zh : county.en;
            var data = new WorldMapCity
            {
                id = id, zh = county.zh, tw = county.tw, en = en, es = county.es, ko = county.ko, lon = county.lon, lat = county.lat, region = region.id, rank = SeatRank
            };
            var planned = new PlannedCity
            {
                data = data, region = region, rank = SeatRank, name = county.Name, tile = tile,
                culture = near.culture, species = near.species, owner = polity, seatDivision = DivisionOf(polity, near), county = true
            };
            _cities.Add(planned);
            polity.cities.Add(planned);
            _cityZones.Add(zone);
            added++;
        }
        return added;
    }

    private static float Distance(float lonA, float latA, float lonB, float latB)
    {
        float lat = (latA + latB) * 0.5f * Mathf.Deg2Rad;
        float dx = (lonA - lonB) * Mathf.Cos(lat);
        float dy = latA - latB;
        return dx * dx + dy * dy;
    }

    private static float Distance(WorldMapCity a, WorldMapCity b)
    {
        float lat = (a.lat + b.lat) * 0.5f * Mathf.Deg2Rad;
        float dx = (a.lon - b.lon) * Mathf.Cos(lat);
        float dy = a.lat - b.lat;
        return dx * dx + dy * dy;
    }

    #endregion

    #region 文化：科技档与制度

    // 新世界不走读档，上一个世界的文化科技、制度状态还在：先清空，再按本时代给
    private static void SetupCultures()
    {
        InstitutionSystem.ResetWorldState();
        TechnologySystem.ResetWorldState();
        // 原始部落圈的文化(上古的班图、纳塔尔的祖鲁……)这一时代可能没有剧本城，部落要到补空时才立(见 PlanTribes)：
        // 照样按本时代给科技、制度，不然这些部落一项科技都没有
        var cultures = new HashSet<string>(_cities.Select(city => city.culture)
            .Concat(_polities.Select(polity => polity.culture))
            .Concat((_era.tribes ?? new List<WorldMapTribes>()).Where(area => area != null).Select(area => area.culture))
            .Where(CultureService.IsValidCulture));
        List<TechNodeConfig> techs = TechnologySystem.Techs.ToList();
        foreach (string culture in cultures)
        {
            try
            {
                int tier = _era.TechTier(culture);
                var skip = new HashSet<string>(_era.SkippedTechs(culture));
                foreach (TechNodeConfig tech in techs.Where(tech => tech.tier <= tier && !skip.Contains(tech.id)))
                    TechnologySystem.ForceResearch(culture, tech.id);
                foreach (string id in _era.ExtraTechs(culture)) TechnologySystem.ForceResearch(culture, id);
                foreach (string node in _era.Institutions(culture)) InstitutionSystem.ForceEnactNode(culture, node);
                AncientSchoolsSystem.OpenOrthodox(culture, _era.orthodox);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] {culture} 定科技制度失败: {exception.Message}");
            }
        }
        TechnologySystem.BeginCalendar(_era.year, cultures.Count == 0 ? 0 : cultures.Max(key => _era.TechTier(key)));
    }

    #endregion

    #region 建城建国

    // 每步建 8 国，没建完就把下一批插在本步之后(加载中再加的步骤排在当前步骤后面)，加载画面不至于卡住一大帧
    private const int PolitiesPerStep = 8;

    private static void BuildBatch(int start)
    {
        int end = Mathf.Min(start + PolitiesPerStep, _polities.Count);
        for (int i = start; i < end; i++) BuildPolity(i);
        if (end >= _polities.Count) return;
        SmoothLoader.add(delegate
        {
            try
            {
                BuildBatch(end);
            }
            catch (Exception exception)
            {
                LogService.LogError($"[EmpireCraft][世界地图] 建国失败: {exception}");
            }
        }, "World Map: Realms");
    }

    private static void BuildPolity(int index)
    {
        if (index >= _polities.Count) return;
        PlannedPolity polity = _polities[index];
        Building = true;
        try
        {
            Actor founder = null;
            WorldMapPerson ruler = polity.data?.ruler;
            foreach (PlannedCity planned in polity.cities)
            {
                TileZone zone = planned.county ? CountyZone(planned.tile) : FindZone(planned.tile, planned.random && !polity.tribe, !planned.random, planned.IsSeat);
                if (zone == null) continue;
                _usedZones.Add(zone);
                MakeOasis(zone);
                MakeValley(zone);
                WorldTile tile = LandTile(zone);
                string species = polity.kingdom == null ? RulerSpecies(polity) : CitySpecies(planned, polity);
                Actor actor = Spawn(species, tile);
                if (actor == null) continue;
                if (polity.kingdom == null)
                {
                    // 开国之君：剧本写了照剧本(姓名、年龄、性别)，没写的按本国文化起名，一律男主(剧本里的女主除外)
                    SetSexAge(actor, ruler, true);
                    // 搭局多在载入途中(原版 setKing 照跑，读完档再转纯数据)；不在载入途中的(独立核心……)君主的就任推迟到
                    // 立国出身记好、首城建好、姓名家族定好之后(见 KingdomRulers.NewCivRealm)，不然政体在 modern_origin 写下之前就定了
                    polity.kingdom = KingdomRulers.NewCivRealm(actor, null, false);
                    // 剧本的国家照本文化定政体(本文化已废君的一立国就是现代政体，见 StateModernization)
                    polity.kingdom.GetOrCreate().modern_origin = 1;
                    planned.city = World.world.cities.buildFirstCivilizationCity(actor);
                    // 先换成本国文化、按本国模板起名，再建家族：家族名取这人的姓，起名前没换文化就成了种族默认的西式姓
                    PrepareName(actor, polity.culture);
                    // 剧本没写姓、前史里本朝有家族名的，姓就取家族名(不留模板起的姓，免得人与王室宗族对不上)
                    string house = ruler?.fam == null ? HouseOf(polity.data) : null;
                    ApplyNames(actor, ruler?.fam ?? (string.IsNullOrEmpty(house) ? null : house), ruler?.giv);
                    actor.createDefaultCultureAndLanguageAndClan(planned.city.name);
                    if (ruler?.fam == "")
                    {
                        // 没有姓的君主(保加利亚、回鹘……)：本人不带姓，家族叫前史里的家族名(杜洛、药罗葛)；
                        // 以前家族按造人时模板起的姓叫，人和家族对不上
                        actor.GetModName().familyName = "";
                        NameClan(actor.clan, HouseOf(polity.data));
                    }
                    // 剧本没写姓的：姓取自家族(郁久闾氏的郁久闾)
                    else if (string.IsNullOrEmpty(actor.GetModName().familyName) && actor.clan != null)
                        actor.GetModName().familyName = actor.clan.GetMemberSurname();
                    polity.kingdom.setUnitMetas(actor);
                    planned.city.setUnitMetas(actor);
                    actor.GetModName().SetName(actor);
                    SyncEarlyRecord(actor);
                    KingdomRulers.CompleteFounding(polity.kingdom, planned.city);
                    founder = actor;
                    // 都城单设了别的种族：君主照国家的，城里另落一户本城种族的百姓
                    if (planned.species != null && planned.species != actor.asset?.id) SettleNative(planned, polity, founder, tile);
                }
                else
                {
                    actor.joinKingdom(polity.kingdom);
                    if (founder?.language != null) actor.setLanguage(founder.language);
                    if (founder?.religion != null) actor.setReligion(founder.religion);
                    planned.city = World.world.cities.buildNewCity(actor, zone);
                    actor.joinCity(planned.city);
                    PrepareName(actor, planned.culture);
                    planned.city.setUnitMetas(actor);
                    actor.GetModName().SetName(actor);
                }
                planned.city.GetOrCreate().placed_by_hand = true;
                planned.seat = zone;
            }
            if (polity.kingdom != null && polity.capital?.city != null) polity.kingdom.setCapital(polity.capital.city);
            polity.founder = founder;
            if (founder != null && polity.capital?.city != null && polity.data?.kin?.Count > 0) CreateKin(polity, founder);
            if (founder != null && polity.capital?.city != null && polity.data?.famous?.Count > 0) CreateFamous(polity, founder);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][世界地图] 建国 {polity.name} 失败: {exception}");
        }
        finally
        {
            Building = false;
        }
    }

    // 宗室：剧本里的储君、兄弟、子孙生在都城，同一家族，子孙认父(君主或 kin 里 of 指的那位)；
    // 后妃也生在都城，不入皇族，按娘家另立一家(同 kin 里 in 指的那位一家；house 指别国君主家的，收尾时再并过去，见 Marry)
    // 流亡政府(seat 为空)：人生在元首身边，只入国不入城(见 BuildExiles)
    // 无小人模式(2026-12-01 第 6 期，用户定"剧本开局只给要用的人生成实体")：事件没点名的储君、子女宗室、后妃不生成实体，
    // 直接记成族谱人(见 RecordKin)，住在 home(都城；流亡政府是待收复的旧城)；夫妻、妾室收尾时按族谱记(见 Marry)，
    // 妃嫔进妃位时才落成(见 SeatConsorts)。事件点了名、戏还没演完的照旧生成实体、留在地图上(见 ScenarioEventSystem.IsScripted)
    private static void CreateKin(PlannedPolity polity, Actor founder, City home = null)
    {
        City seat = polity.capital?.city;
        home ??= seat;
        string surname = founder.GetModName().familyName;
        List<Actor> made = polity.kinByIndex;
        List<PersonalClanIdentity> records = polity.kinRecords;
        made.Clear();
        records.Clear();
        PersonalClanIdentity self = null;
        if (Recording && home != null)
        {
            founder.CheckSpecificClan(false);
            self = founder.GetPersonalIdentity();
            if (self?._specificClan == null) self = null;
        }
        foreach (WorldMapPerson person in polity.data.kin)
        {
            Actor actor = null;
            PersonalClanIdentity record = null;
            try
            {
                if (self != null && !OnStage(person.fam, person.giv))
                {
                    record = RecordKin(polity, self, person, surname, home);
                    if (record != null && person.heir && !person.Spouse) polity.kingdom.SetHeir(record);
                    continue;
                }
                actor = Spawn(RulerSpecies(polity), seat?.getTile() ?? founder.current_tile);
                if (actor != null && person.Spouse)
                {
                    SetSexAge(actor, person, false);
                    actor.joinKingdom(polity.kingdom);
                    if (seat != null) actor.joinCity(seat);
                    PrepareName(actor, polity.culture);
                    ApplyNames(actor, person.fam, person.giv);
                    Actor kin = person.sameHouse >= 0 && person.sameHouse < made.Count ? made[person.sameHouse] : null;
                    if (kin?.clan != null) actor.setClan(kin.clan);
                    else Household(actor, person.fam, person.giv);
                    if (person.fam == "") actor.GetModName().familyName = "";
                    actor.GetModName().SetName(actor);
                    // 娘家那位记成了族谱人(没有实体)：族谱上入她那一家
                    if (kin == null && KinRecord(polity, person.sameHouse)?._specificClan is SpecificClan house) JoinHouse(actor, house);
                }
                else if (actor != null)
                {
                    SetSexAge(actor, person, false);
                    actor.joinKingdom(polity.kingdom);
                    if (seat != null) actor.joinCity(seat);
                    PrepareName(actor, polity.culture);
                    if (founder.clan != null) actor.setClan(founder.clan);
                    ApplyNames(actor, person.fam ?? surname, person.giv);
                    // 君主没有姓的，宗室也不带模板起的姓(以前同一家族里各姓各的)
                    if (person.fam == "" || person.fam == null && string.IsNullOrEmpty(surname)) actor.GetModName().familyName = "";
                    if (person.ChildOfLine)
                    {
                        Actor parent = person.of >= 0 && person.of < made.Count ? made[person.of] : founder;
                        if (parent != null) actor.setParent1(parent);
                        // 父亲记成了族谱人(没有实体)：族谱上认父
                        else if (KinRecord(polity, person.of) is PersonalClanIdentity father)
                        {
                            actor.CheckSpecificClan(false);
                            PersonalClanIdentity own = actor.GetPersonalIdentity();
                            LinkParent(own, father);
                            if (own != null) own.generation = father.generation + 1;
                        }
                    }
                    actor.GetModName().SetName(actor);
                    if (person.heir) polity.kingdom.SetHeir(actor);
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] {polity.name} 宗室 {person.giv} 失败: {exception.Message}");
            }
            finally
            {
                made.Add(actor);
                records.Add(record);
                if (actor != null) polity.kin.Add((actor, person));
                if (record != null) polity.virtualKin.Add((record, person));
            }
        }
    }

    // 无小人模式开局记成族谱人(不生成实体)：君主才有实体(连同事件点了名的人)，其余的人要用时再落成
    private static bool Recording => CityPopulationSystem.AbstractPopulationEnabled;

    // 剧本事件结果里点了名的人(见 ScenarioEventSystem.PlotNames)：开局生成实体、戏没演完前留在地图上
    private static HashSet<string> _onStage = new();

    private static bool OnStage(string family, string given) =>
        _onStage.Count > 0 && ScenarioEventSystem.NameKeys(family, given).Any(_onStage.Contains);

    // 序号上的那位记成的族谱人(没有、或是生成了实体的为空)
    private static PersonalClanIdentity KinRecord(PlannedPolity polity, int index) =>
        index >= 0 && index < polity.kinRecords.Count ? polity.kinRecords[index] : null;

    // 序号上的那位的族谱身份(生成了实体的当场入谱)
    private static PersonalClanIdentity KinPerson(PlannedPolity polity, int index)
    {
        if (KinRecord(polity, index) is PersonalClanIdentity record) return record;
        Actor actor = index >= 0 && index < polity.kinByIndex.Count ? polity.kinByIndex[index] : null;
        if (actor?.data == null || actor.isRekt()) return null;
        actor.CheckSpecificClan(false);
        return actor.GetPersonalIdentity();
    }

    // 记一位宗室或后妃入谱(没有实体的虚拟族人)：照剧本记姓名、性别、岁数(没写的按亲属的岁数推)，住在 home。
    // 宗室入君主的宗族，子孙认父(君主或 of 指的那位)，辈分按亲属排(前史定了今上辈分后整体挪，见 AlignRecordedKin)；
    // 后妃按娘家另立一家(同 in 指的那位一家)，夫妻、妾室收尾时记(见 Marry)
    private static PersonalClanIdentity RecordKin(PlannedPolity polity, PersonalClanIdentity self, WorldMapPerson person, string surname,
        City home)
    {
        string culture = CultureService.IsValidCulture(polity.culture) ? polity.culture : self.culture;
        string species = RulerSpecies(polity);
        ActorSex sex = person.Female ? ActorSex.Female : ActorSex.Male;
        string given = WorldMapData.PickParts(person.giv);
        if (person.Spouse)
        {
            PersonalClanIdentity husband = (person.of >= 0 ? KinPerson(polity, person.of) : null) ?? self;
            string family = WorldMapData.PickParts(person.fam);
            SpecificClan house = KinPerson(polity, person.sameHouse)?._specificClan ??
                                 NewHouse(string.IsNullOrEmpty(family) ? given : family, culture, home);
            int years = person.age >= 0 ? person.age : Mathf.Max(KinRoster.AdultAge, husband.age - Randy.randomInt(0, 8));
            PersonalClanIdentity consort = RecordFigure(house, culture, species, sex, years, family, given, home, husband.generation, false);
            if (house.founder <= 0) house.founder = consort.id;
            return consort;
        }
        // 姓：写了的照写(空串是无姓)，没写随君主
        string own = person.fam == null ? surname ?? "" : WorldMapData.PickParts(person.fam);
        PersonalClanIdentity parent = !person.ChildOfLine ? null
            : person.of >= 0 && person.of < polity.kinRecords.Count ? KinPerson(polity, person.of) : self;
        int generation = parent != null ? parent.generation + 1 : self.generation + KinGeneration(person.rel);
        int age = person.age >= 0 ? person.age : DefaultAge(person, parent ?? self);
        PersonalClanIdentity record = RecordFigure(self._specificClan, culture, species, sex, age, own, given, home, generation, true);
        if (parent != null) LinkParent(record, parent);
        return record;
    }

    // 不是子孙的宗室比君主高低几辈
    private static int KinGeneration(string rel) => rel switch
    {
        "nephew" or "niece" => 1,
        "uncle" or "aunt" => -1,
        _ => 0
    };

    // 剧本没写岁数的：子孙比父母小二三十岁，兄弟姐妹与君主相仿，其余按成年人
    private static int DefaultAge(WorldMapPerson person, PersonalClanIdentity anchor)
    {
        int age = Mathf.Max(0, anchor?.age ?? 30);
        if (person.ChildOfLine || person.rel is "nephew" or "niece") return Mathf.Max(0, age - Randy.randomInt(20, 31));
        if (person.rel is "brother" or "sister" or "cousin") return Mathf.Max(0, age + Randy.randomInt(-8, 9));
        return Mathf.Max(KinRoster.AdultAge, age);
    }

    // 名将名臣记成族谱人(没有实体，见 CreateFamous)：各自一家，家族名就是剧本的姓(没姓的以名为家名)；后妃的娘家人入她那一家
    private static PersonalClanIdentity RecordFamous(PlannedPolity polity, WorldMapFamous person, City home)
    {
        string culture = CultureService.IsValidCulture(polity.culture) ? polity.culture
            : polity.founder?.GetPersonalIdentity()?.culture ?? "";
        WorldMapPerson shape = person.AsPerson();
        string family = WorldMapData.PickParts(person.fam), given = WorldMapData.PickParts(person.giv);
        PersonalClanIdentity kin = KinPerson(polity, person.sameHouse);
        SpecificClan house = kin?._specificClan ?? NewHouse(string.IsNullOrEmpty(family) ? given : family, culture, home);
        int years = person.age >= 0 ? person.age : Randy.randomInt(28, 46);
        PersonalClanIdentity record = RecordFigure(house, culture, RulerSpecies(polity), shape.Female ? ActorSex.Female : ActorSex.Male, years,
            family, given, home, kin?.generation ?? 1, true);
        if (house.founder <= 0) house.founder = record.id;
        return record;
    }

    // 入谱一人：在世、虚拟(地图上没有实体，落成时在 home 生成)，姓名照给的(没给名的按文化起)，姓名先后照文化。
    // 人物编号从原版编号池取(同挂名统领新入谱的人，见 People.NewId)：名册、开局寿数保底(PersonExtras)都按它认
    private static PersonalClanIdentity RecordFigure(SpecificClan clan, string culture, string species, ActorSex sex, int years,
        string surname, string given, City home, int generation, bool main)
    {
        double now = World.world.getCurWorldTime();
        long id = OverallHelperFunc.IdGenerator.NextId();
        if (string.IsNullOrWhiteSpace(given)) given = GivenName(id, culture, sex);
        years = Mathf.Max(0, years);
        // 出生时刻(族谱年纪按它算，见 PersonalClanIdentity.birth_time)
        double born = VirtualGenealogySystem.BornAgo(now, years, UnityEngine.Random.Range(0, 12) * 5d);
        bool invert = OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture ?? "", out var rule) && rule?.Unit?.is_invert == true;
        var person = new PersonalClanIdentity
        {
            id = id,
            specific_clan_id = clan.id,
            actor_id = People.NewId(),
            is_alive = true,
            is_virtual = true,
            virtual_since = now,
            virtual_city_id = home?.data?.id ?? -1L,
            recordedAge = years,
            birthday = Date.getDate(born),
            birth_time = born,
            sex = sex,
            species = species,
            culture = culture ?? "",
            generation = generation,
            is_main = main,
            given_name = given ?? "",
            surname = surname ?? "",
            birthplace = home?.GetCityName() ?? ""
        };
        person.name = string.IsNullOrWhiteSpace(surname) ? given
            : OverallHelperFunc.JoinPersonName(surname, given, invert, rule);
        clan.Upsert(person);
        SpecificClanManager._globalPersonLookup[person.id] = person;
        SpecificClanManager._actorToPersonLookup[person.actor_id] = person;
        return person;
    }

    // 按文化起一个名(取末段；字表偶尔起出空名，换个种子再起)
    private static string GivenName(long id, string culture, ActorSex sex)
    {
        string given = "";
        for (int attempt = 0; attempt < 5 && string.IsNullOrWhiteSpace(given); attempt++)
        {
            string generated = CultureService.GenerateCulturalName(MetaType.Unit, id + attempt, culture, sex);
            string[] parts = (generated ?? "").SplitNameParts();
            given = parts.Length > 0 ? parts[parts.Length - 1] : generated ?? "";
        }
        return given;
    }

    // 新立一家(后妃的娘家、名将名臣)：只有族谱宗族，原版氏族等有人落成时再立(见 SpecificClanManager.SyncVanillaClan)
    private static SpecificClan NewHouse(string name, string culture, City home)
    {
        Culture native = CultureService.IsValidCulture(culture) ? CultureService.GetNativeCultureObject(culture) : null;
        var clan = new SpecificClan
        {
            _cache = new Dictionary<long, PersonalClanIdentity>(),
            id = OverallHelperFunc.IdGenerator.NextId(),
            name = name ?? "",
            established_timestamp = World.world.getCurWorldTime(),
            clan_sex_priority = native != null && native.hasTrait("matriarchy") && !native.hasTrait("patriarchy")
                ? SpecificClanType.FemalePriority : SpecificClanType.MalePriority,
            color = ColorSelector.NextColor()
        };
        if (home?.data != null) clan.RecordAncestralCity(home);
        SpecificClanManager.AddClan(clan);
        return clan;
    }

    // 族谱上认父母(不动辈分；setParent 要实体，没有实体的子女用这个)
    private static void LinkParent(PersonalClanIdentity child, PersonalClanIdentity parent)
    {
        if (child == null || parent == null || child.id == parent.id) return;
        if (parent.sex == ActorSex.Male) child.father = parent.id;
        else child.mother = parent.id;
        parent.children ??= new List<long>();
        if (!parent.children.Contains(child.id)) parent.children.Add(child.id);
        child.rank = parent.children.Count;
    }

    // 有实体的人族谱上挪进那一家(原版氏族跟着走，见 SpecificClanManager.MoveToClan)
    private static void JoinHouse(Actor actor, SpecificClan house)
    {
        actor.CheckSpecificClan(false);
        PersonalClanIdentity own = actor.GetPersonalIdentity();
        if (own != null && own._specificClan != house) SpecificClanManager.MoveToClan(own, house);
    }

    // 按族谱纳妾(同 PersonalClanIdentity.setLover 的妾室一支，有一方没有实体时用)：妾的配偶记丈夫，丈夫的妾室名单记她
    private static void TakeConcubine(PersonalClanIdentity lord, PersonalClanIdentity consort)
    {
        if (lord == null || consort == null || lord.id == consort.id || !consort.IsFreeToMarry(lord.id)) return;
        consort.lover = (lord.specific_clan_id, lord.id);
        consort.is_main = false;
        consort.is_concubine = true;
        lord.is_main = true;
        lord.concubines ??= new List<(long specific_clan, long identity)>();
        if (!lord.concubines.Contains((consort.specific_clan_id, consort.id))) lord.concubines.Add((consort.specific_clan_id, consort.id));
    }

    // 前史给今上排了辈分、认了父亲(见 WorldMapHistory.Genealogy，只管有实体的族人)：记成族谱人的宗室跟着整体挪辈分，
    // 兄弟姐妹认同一位父亲
    private static void AlignRecordedKin(PlannedPolity polity, int before)
    {
        PersonalClanIdentity me = polity.founder?.GetPersonalIdentity();
        if (me == null || polity.virtualKin.Count == 0) return;
        int shift = me.generation - before;
        PersonalClanIdentity dad = me.father > 0 ? SpecificClanManager.getPerson(me.father) : null;
        foreach ((PersonalClanIdentity person, WorldMapPerson data) in polity.virtualKin)
        {
            if (person == null || data.Spouse) continue;
            person.generation += shift;
            if (dad != null && (data.rel is "brother" or "sister") && person.father <= 0 && person.mother <= 0) LinkParent(person, dad);
        }
    }

    // 后妃的娘家：另立一家，家族名就是她的姓(没有姓的以名为家名，同名臣)
    private static void Household(Actor actor, string fam, string giv)
    {
        string family = WorldMapData.PickParts(fam);
        if (string.IsNullOrEmpty(family)) actor.GetModName().familyName = "";
        World.world.clans.newClan(actor, true);
        NameClan(actor.clan, string.IsNullOrEmpty(family) ? WorldMapData.PickParts(giv) : family);
        if (string.IsNullOrEmpty(family)) actor.GetModName().familyName = "";
    }

    // 后妃(收尾、各国都建好之后)：正妻与丈夫结为夫妻(君主的配偶就是皇后、王后，皇后位、外戚按她算)，妃嫔记为丈夫的妾室，
    // 子女接上生母(后宫争储按生母算宠妃，见 HaremSuccessionSystem)；娘家是别国君主家的并入那一族(德川和子入江户德川)。
    // 先给丈夫立好宗族身份：子女按宗法随父入皇族，不随母。
    // 有一方记成了族谱人(没有实体，见 RecordKin)的按族谱记夫妻(VirtualGenealogySystem.Wed)、妾室(TakeConcubine)、生母
    private static void Marry(List<PlannedPolity> polities)
    {
        var kings = polities.Where(polity => polity.data != null && polity.founder?.data != null && !polity.founder.isRekt())
            .GroupBy(polity => polity.data.id).ToDictionary(group => group.Key, group => group.First().founder);
        foreach (PlannedPolity polity in polities.Where(polity => polity.founder != null && polity.kinByIndex.Count > 0))
        {
            List<WorldMapPerson> people = polity.data.kin;
            List<Actor> made = polity.kinByIndex;
            Actor At(int index) => index >= 0 && index < made.Count && made[index]?.data != null && !made[index].isRekt() ? made[index] : null;
            PersonalClanIdentity Record(int index) => KinRecord(polity, index) is { is_alive: true } record ? record : null;
            // 有实体的按实体入谱取族谱身份，没有的取记下的
            PersonalClanIdentity PersonOf(Actor actor, int index)
            {
                if (actor == null) return Record(index);
                actor.CheckSpecificClan(false);
                return actor.GetPersonalIdentity();
            }
            for (int i = 0; i < people.Count && i < made.Count; i++)
            {
                WorldMapPerson person = people[i];
                Actor actor = At(i);
                if (!person.Spouse || actor == null && Record(i) == null) continue;
                // 世界法则关了后宫：剧本妃嫔不记妾室(正妻照旧)，生母照认(2026-12-08 用户：世界法则不生效)
                if (person.rel != "wife" && !OfficeSelector.HaremAllowed) continue;
                try
                {
                    Actor husband = person.of >= 0 ? At(person.of) : polity.founder;
                    if (husband?.data == null || husband.isRekt()) husband = null;
                    if (actor == null || husband == null)
                    {
                        PersonalClanIdentity lord = PersonOf(husband, person.of), own = PersonOf(actor, i);
                        if (lord == null || own == null) continue;
                        if (!string.IsNullOrEmpty(person.house) && kings.TryGetValue(person.house, out Actor house) && house?.data != null)
                        {
                            house.CheckSpecificClan(false);
                            if (house.GetSpecificClan() is SpecificClan home && own._specificClan != home)
                            {
                                if (actor != null && house.clan != null) actor.setClan(house.clan);
                                SpecificClanManager.MoveToClan(own, home);
                            }
                        }
                        if (person.rel == "wife") VirtualGenealogySystem.Wed(lord, own, recordHistory: false);
                        else TakeConcubine(lord, own);
                        continue;
                    }
                    if (!string.IsNullOrEmpty(person.house) && kings.TryGetValue(person.house, out Actor king) && king.clan != null &&
                        actor.clan != king.clan)
                    {
                        king.CheckSpecificClan(false);
                        actor.setClan(king.clan);
                        PersonalClanIdentity own = actor.GetPersonalIdentity();
                        if (own != null && king.GetSpecificClan() is SpecificClan home) SpecificClanManager.MoveToClan(own, home);
                    }
                    husband.CheckSpecificClan(false);
                    actor.CheckSpecificClan(false);
                    PersonalClanIdentity identity = husband.GetPersonalIdentity();
                    // 开局前就成的婚：族谱照记夫妻、妾室，个人经历里不记一条开局那年的"成婚""纳妾"
                    if (person.rel == "wife")
                    {
                        if (husband.lover != null && husband.lover != actor) continue;
                        identity?.setLover(actor, recordHistory: false);
                        husband.becomeLoversWith(actor);
                    }
                    else
                    {
                        identity?.setLover(actor, isCus: true, recordHistory: false);
                        actor.lover = husband;
                    }
                }
                catch (Exception exception)
                {
                    LogService.LogWarning($"[EmpireCraft][世界地图] {polity.name} 后妃 {person.giv} 失败: {exception.Message}");
                }
            }
            for (int i = 0; i < people.Count && i < made.Count; i++)
            {
                int m = people[i].mother;
                if (m < 0 || m >= people.Count || !people[m].Spouse) continue;
                Actor child = At(i), mother = At(m);
                try
                {
                    if (child == null || mother == null)
                    {
                        // 有一方记成了族谱人：族谱上认生母
                        PersonalClanIdentity kid = PersonOf(child, i), mom = PersonOf(mother, m);
                        if (kid != null && mom != null && kid.mother <= 0) LinkParent(kid, mom);
                        continue;
                    }
                    child.setParent2(mother);
                    PersonalClanIdentity identity = child.GetPersonalIdentity(), parent = mother.GetPersonalIdentity();
                    if (identity != null && parent != null && identity.mother <= 0) identity.setParent(parent, false);
                }
                catch (Exception exception)
                {
                    LogService.LogWarning($"[EmpireCraft][世界地图] {polity.name} {people[i].giv} 认生母失败: {exception.Message}");
                }
            }
        }
    }

    // 妃嫔进后宫(进世界后，帝国的后宫官职设好了)：剧本的妃嫔依次坐进空着的妃位(皇后位按君主配偶自选)。
    // 年过三十五的不坐(后宫照例另选年轻的，坐进去也当场被换)。
    // 记成族谱人的妃嫔(没有实体)坐进妃位时才落成，没坐上的并回人口；坐不进的照旧只在族谱上(进不了妃位的后妃不生成实体)
    private static void SeatConsorts(Empire empire, List<(Actor actor, PersonalClanIdentity identity)> consorts)
    {
        // 世界法则关了后宫：妃位不坐人(2026-12-08 用户：世界法则不生效)
        if (!OfficeSelector.HaremAllowed) return;
        CenterOffice center = empire?.data?.centerOffice;
        if (center?.Harems == null) return;
        var free = center.Harems.Where(id => OfficeManager.Offices.TryGetValue(id, out OfficeObject office) && office.officeType != 13 &&
                                             office.GetActor() == null).ToList();
        foreach ((Actor body, PersonalClanIdentity identity) in consorts)
        {
            if (free.Count == 0) return;
            PersonView consort = body?.data != null && !body.isRekt() && body.isAlive() ? PersonView.Of(body) : PersonView.Of(identity);
            if (!consort.Alive || consort.Age > 35 || consort.Kingdom?.GetEmpire() != empire ||
                consort.Body != null && consort.Body.IsOnOffice()) continue;
            if (!OfficeManager.Offices.TryGetValue(free[0], out OfficeObject office)) continue;
            Actor actor = consort.Body;
            bool fresh = false;
            if (actor == null)
            {
                if (!consort.Virtual) continue;
                actor = PersonRef.Take(consort.Identity, taken => taken.getAge() <= 35 && taken.kingdom?.GetEmpire() == empire &&
                                                                  !taken.IsOnOffice(), out fresh);
                if (actor == null) continue;
            }
            free.RemoveAt(0);
            try
            {
                office.SetActor(actor);
            }
            finally
            {
                // 没坐上(或任职出错)的：为此刚落成的并回人口
                if (office.GetActor() != actor) PersonRef.Release(actor, fresh);
            }
        }
    }

    // 名将名臣：生在都城、照剧本起名(各自一家，不入宗室)；进世界后再任官、统兵、坐镇(见 SeatFamous)。
    // 无小人模式下事件没点名的不生成实体，记成族谱人(见 RecordFamous)，任官统兵时才落成；records 为假(流亡政府)照旧全生成实体
    private static void CreateFamous(PlannedPolity polity, Actor founder, bool records = true)
    {
        City seat = polity.capital?.city;
        bool recording = records && Recording && seat != null;
        foreach (WorldMapFamous person in polity.data.famous)
        {
            try
            {
                if (recording && !OnStage(person.fam, person.giv))
                {
                    PersonalClanIdentity record = RecordFamous(polity, person, seat);
                    if (record != null) polity.famous.Add((null, record, person));
                    continue;
                }
                Actor actor = Spawn(RulerSpecies(polity), seat?.getTile() ?? founder.current_tile);
                if (actor == null) continue;
                SetSexAge(actor, person.AsPerson(), false);
                actor.joinKingdom(polity.kingdom);
                if (seat != null) actor.joinCity(seat);
                PrepareName(actor, polity.culture);
                ApplyNames(actor, person.fam, person.giv);
                // 当场立家族，家族名就是剧本的姓(诸葛亮入诸葛氏)：以前等任官时才立，没姓的(扬古利)被安上模板起的家族名与姓
                string family = WorldMapData.PickParts(person.fam);
                if (string.IsNullOrEmpty(family)) actor.GetModName().familyName = "";
                // 后妃的娘家人(杨国忠之于杨贵妃)：入她那一家，外戚才连得上(见 ConsortKinSystem)
                Actor house = person.sameHouse >= 0 && person.sameHouse < polity.kinByIndex.Count ? polity.kinByIndex[person.sameHouse] : null;
                if (house?.clan != null) actor.setClan(house.clan);
                if (actor.clan == null) World.world.clans.newClan(actor, true);
                if (string.IsNullOrEmpty(family))
                {
                    actor.GetModName().familyName = "";
                    NameClan(actor.clan, WorldMapData.PickParts(person.giv));
                }
                actor.GetModName().SetName(actor);
                // 那位后妃记成了族谱人(没有实体)：族谱上入她那一家
                if (house == null && KinRecord(polity, person.sameHouse)?._specificClan is SpecificClan home) JoinHouse(actor, home);
                polity.famous.Add((actor, null, person));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] {polity.name} 名人 {person.giv} 失败: {exception.Message}");
            }
        }
    }

    // 进世界后(各国有城、有军、有官署了)：名臣任中枢要职，名将统一支军或坐镇一城，并记成名将名臣(照剧本的良才、名、国柱)。
    // 开局记成族谱人的(没有实体)：先看用不用得上实体——中枢有空缺的官位、坐镇的城、统领实体(开关开着)、首相(本国跑近代政治)
    // 才落成去任职；用不上的(不任官、纯净地图下的名将——由军团按名册挑作挂名统领，见 CorpsSystem.PickFamous——、没有空缺的)
    // 不落成，按族谱身份直接记进名册(FamousTalentSystem.Bestow(PersonView))。落成了又没任上的当场并回人口(名册照记，见 OnActorDied)
    private static void SeatFamous(Kingdom kingdom, Empire empire, List<(Actor actor, PersonalClanIdentity identity, WorldMapFamous person)> people,
        bool modern)
    {
        CenterOffice center = empire?.data?.centerOffice;
        var used = new HashSet<long>();
        bool OfficeFree(long id) => !used.Contains(id) && OfficeManager.Offices.TryGetValue(id, out OfficeObject office) &&
                                    office.GetActor() == null;
        FamousTalentSystem.Quiet = true;
        try
        {
            foreach ((Actor body, PersonalClanIdentity identity, WorldMapFamous person) in people)
            {
                Actor actor = body?.data != null && !body.isRekt() && body.isAlive() ? body : null;
                if (actor == null && (identity == null || !identity.is_alive)) continue;
                TalentKind kind = person.kind == "general" ? TalentKind.General : TalentKind.Minister;
                int grants = Mathf.Clamp(person.rank, 0, 2) + 1;
                // 职分：官位、统哪支军、坐镇哪座城、首相
                OfficeObject office = null;
                long officeId = -1L;
                CorpsData corps = null;
                City city = null;
                bool premier = false;
                switch (person.post)
                {
                    case "chief":
                    case "core":
                    case "div":
                    {
                        List<long> pool = person.post == "div" ? center?.Divisions : center?.CoreOffices;
                        long id = pool == null ? -1L
                            : person.post == "chief" && pool.Count > 0 && OfficeFree(pool[0]) ? pool[0]
                            : pool.FirstOrDefault(OfficeFree);
                        if (pool != null && pool.Contains(id) && OfficeManager.Offices.TryGetValue(id, out OfficeObject found))
                        {
                            office = found;
                            officeId = id;
                        }
                        break;
                    }
                    case "general":
                        corps = CorpsSystem.Of(kingdom).Where(entry => !CorpsSystem.HasGeneral(entry) && !entry.militia && entry.order_id < 0)
                            .OrderByDescending(entry => entry.strength).FirstOrDefault();
                        break;
                    case "none":
                        break;
                    case "pm":
                        premier = modern;
                        break;
                    default:
                        city = _famousCities.TryGetValue(person.post, out City seat) && seat?.data != null && !seat.isRekt() && seat.kingdom != null
                            ? seat : null;
                        break;
                }
                // 纯净地图：城主是城官职上的纯数据人(见 CityLeaders)，坐镇哪座城按人任城官职，不落成
                bool dataSeat = city != null && CityLeaders.DataMode(city);
                bool fresh = false;
                if (actor == null && (office != null || city != null && !dataSeat || premier || corps != null && !CorpsSystem.NamedGenerals))
                    actor = PersonRef.Take(identity, taken => taken.isAlive(), out fresh);
                if (actor == null)
                {
                    PersonView view = PersonView.Of(identity);
                    for (int i = 0; i < grants; i++) FamousTalentSystem.Bestow(view, kind);
                    if (dataSeat && view.Virtual) CityLeaders.Seat(city)?.SetPerson(view);
                    continue;
                }
                bool keep = premier;
                try
                {
                    for (int i = 0; i < grants; i++) FamousTalentSystem.Bestow(actor, kind);
                    if (office != null)
                    {
                        office.SetActor(actor);
                        used.Add(officeId);
                        keep = office.GetActor() == actor;
                    }
                    // 挂名统领按族谱身份记，人不必留在地图上；统领实体要留着
                    else if (corps != null) keep = CorpsSystem.AssignGeneral(kingdom, corps, actor) && !CorpsSystem.NamedGenerals;
                    else if (city != null)
                    {
                        if (actor.kingdom != city.kingdom) actor.joinKingdom(city.kingdom);
                        actor.joinCity(city);
                        (dataSeat ? CityLeaders.Seat(city) : city.GetOffice())?.SetActor(actor);
                        // 城主按人认(纯净地图下 setLeader 就是任城官职、原版 City.leader 空着，见 CityLeaders)
                        if (CityLeaders.CityOf(actor) != city) city.setLeader(actor, true);
                        keep = CityLeaders.CityOf(actor) == city;
                    }
                }
                catch (Exception exception)
                {
                    LogService.LogWarning($"[EmpireCraft][世界地图] 名人 {actor.getName()} 任职失败: {exception.Message}");
                }
                finally
                {
                    if (!keep) PersonRef.Release(actor, fresh);
                }
            }
        }
        finally
        {
            FamousTalentSystem.Quiet = false;
        }
    }

    // 开局国祚、王朝积弊、六弊没写时的默认(剧本编辑器积弊卡上的灰字也用这几个，见 ScenarioEditing.DeclineDefault)：
    //   国祚——前史里本朝第一位君主即位到开局年，没挂前史为 0(新开国)；前史里一个朝代跨了几个王室的(拜占庭、神圣罗马、
    //   东汉接西汉)，剧本另给"age"：现王室立了多少年；积弊——同岁数最少该有的；六弊——积弊托着的底(见 MaladySystem.FloorOf)
    public static int HistoryAge(WorldMapPolity data, WorldMapEra era)
    {
        WorldMapDynasty dynasty = string.IsNullOrEmpty(data?.dynasty) ? null
            : WorldMapData.Dynasties?.FirstOrDefault(item => item.id == data.dynasty && item.rulers.Count > 0);
        return dynasty == null || era == null ? 0 : Math.Max(0, era.year - dynasty.rulers.Min(reign => reign.a));
    }

    public static int StartingAge(WorldMapPolity data, WorldMapEra era) =>
        data?.decline != null && data.decline.TryGetValue("age", out float set) ? Math.Max(0, Mathf.RoundToInt(set)) : HistoryAge(data, era);

    public static float StartingStrain(WorldMapPolity data, WorldMapEra era) =>
        Mathf.Clamp(data?.decline != null && data.decline.TryGetValue("strain", out float set) ? set
            : DynasticCycleRules.AgeFloor(StartingAge(data, era)), 0f, 100f);

    // 老王朝(前史里开国早于开局年)：国祚接着算(dynastic_age_offset)，不算新开国、没有开国气象；王朝积弊取剧本给的，
    // 没给照同岁数最少该有的；六弊取剧本给的，没给的补到积弊对应的底线
    private static void ApplyDecline(List<PlannedPolity> polities)
    {
        foreach (PlannedPolity polity in polities)
        {
            Empire empire = polity.empire;
            if (empire?.data == null || empire.isRekt() || !DynasticCycleSystem.Applies(empire)) continue;
            var decline = polity.data.decline ?? new Dictionary<string, float>();
            int age = StartingAge(polity.data, _era);
            if (age <= 0 && decline.Count == 0) continue;
            ConstitutionalEconomyState state = empire.data.constitutional_economy ??= new ConstitutionalEconomyState();
            double now = World.world.getCurWorldTime();
            state.dynastic_since = now;
            state.dynastic_age_offset = age;
            state.last_dynastic_update = now;
            if (age > Empire.FounderGraceYears) empire.data.inherited_decline = true;
            state.dynastic_strain = Mathf.Clamp(Mathf.Max(state.dynastic_strain, StartingStrain(polity.data, _era)), 0f, 100f);
            // 剧本明写的积弊低于同岁数补底线(编辑器里填了国祚又填了低积弊)：照剧本的算，补底线让出差额，不再每年补回去
            state.dynastic_floor_relief = decline.ContainsKey("strain")
                ? Mathf.Max(0f, DynasticCycleRules.AgeFloor(age) - state.dynastic_strain) : 0f;
            empire.data.maladies ??= new Dictionary<string, float>();
            float floor = MaladySystem.Floor(empire);
            foreach (string key in MaladySystem.All)
            {
                float value = decline.TryGetValue(key, out float set) ? set : floor;
                empire.data.maladies[key] = Mathf.Clamp(Mathf.Max(MaladySystem.Get(empire, key), value), 0f, 100f);
            }
            MonarchyLegitimacy.Invalidate(empire);
            LogService.LogInfo($"[EmpireCraft][世界地图] {empire.GetEmpireFullName()} 国祚 {age} 年，王朝积弊 {state.dynastic_strain:0}，" +
                               $"六弊均 {MaladySystem.Average(empire):0}");
        }
    }

    private static void ApplyRelations(List<WorldMapRelation> relations, Dictionary<string, Kingdom> realms)
    {
        int done = 0;
        foreach (WorldMapRelation relation in relations)
        {
            if (!realms.TryGetValue(relation.a ?? "", out Kingdom a) || !realms.TryGetValue(relation.b ?? "", out Kingdom b) ||
                a?.data == null || b?.data == null || a.isRekt() || b.isRekt())
            {
                LogService.LogInfo($"[EmpireCraft][世界地图] 开局外交 {relation.a}→{relation.b} {relation.kind}：国不在");
                continue;
            }
            WarGoal goal = Enum.TryParse(relation.goal ?? "", out WarGoal parsed) ? parsed : WarGoal.夺城;
            City target = string.IsNullOrEmpty(relation.city) ? null
                : _cities.FirstOrDefault(city => city.data.id == relation.city && city.city != null && !city.city.isRekt())?.city;
            string reason = DiplomacyActions.ApplyScenario(relation.kind, a, b, goal, relation.value, target);
            if (reason == null) done++;
            // 剧本定下的朝贡：若干年内不因国力坐大脱离(见 KingdomExtension.StartToTaken)
            if (reason == null)
            {
                if (relation.kind == "tribute") a.GetOrCreate().scripted_tribute_at = World.world.getCurWorldTime();
            }
            else LogService.LogInfo($"[EmpireCraft][世界地图] 开局外交 {a.GetKingdomName()}→{b.GetKingdomName()} {relation.kind} 没成：{reason}");
        }
        LogService.LogInfo($"[EmpireCraft][世界地图] 开局外交：{done}/{relations.Count} 条");
    }

    // 开局国库：兵是当场补满的，钱却几乎没有(开局半年全世界国库合计才两千多)，头一个月军饷就发不出，连欠三个月攻方就罢兵。
    // 排在开局外交之后，在打仗的按战时军饷算
    private const int OpeningWarChestMonths = 24;

    private static void SeedTreasuries()
    {
        long total = 0L;
        foreach (Kingdom kingdom in World.world.kingdoms.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom.isNeutral()) continue;
            long bill = CorpsSystem.MonthlyBill(kingdom);
            if (bill <= 0L) continue;
            int grant = (int)Math.Min(int.MaxValue, bill * OpeningWarChestMonths);
            kingdom.AddMoney(grant, TreasuryCategory.Other);
            total += grant;
        }
        LogService.LogInfo($"[EmpireCraft][世界地图] 开局国库：共给 {total}，够各国 {OpeningWarChestMonths} 个月军饷");
    }

    // 名人坐镇的城(城 id → 城)：收尾时清掉剧本的城表前记下
    private static readonly Dictionary<string, City> _famousCities = new();

    private static void SetSexAge(Actor actor, WorldMapPerson person, bool monarch)
    {
        if (person != null && person.Female) actor.data.sex = ActorSex.Female;
        else if (monarch || person != null) actor.data.sex = ActorSex.Male;
        int age = person != null && person.age >= 0 ? person.age : monarch ? Randy.randomInt(28, 50) : -1;
        if (age >= 0) actor.data.age_overgrowth = age;
    }

    // 换成本国文化(没有就以此人为创立者新建，套本国起名模板)，清掉造人时按种族起的名，按本国模板重起
    private static void PrepareName(Actor actor, string culture)
    {
        Culture native = NativeCulture(culture, actor);
        Name name = actor.GetModName();
        if (name == null) return;
        name.firstName = null;
        name.familyName = null;
        NameEarlyClan(actor, native, culture);
        if (native != null && actor.culture != native) actor.setCulture(native);
        actor.initializeActorName();
        // 中文界面：原版按种族起的名(兽人的"Zoko Bak")混进来就成了"Zoko Bak乌吉斯古楞"，拉丁字母的名、姓都不要，
        // 名按本国文化重起，姓随后取自家族(见 BuildPolity)
        if (WorldMapData.ChineseUi)
        {
            if (Latin(name.familyName)) name.familyName = null;
            if (Latin(name.firstName)) name.firstName = null;
        }
        if (!name.hasFirstName(actor) && native != null)
        {
            string first = CulturePatch.GetOnomasticDataSafe(native, MetaType.Unit)
                ?.generateName(actor.isSexMale() ? ActorSex.Male : ActorSex.Female);
            if (!string.IsNullOrEmpty(first)) actor.SetFirstName(first.UseLocalizedNameSeparator());
        }
    }

    // 载入途中立国，原版 setKing 一建国就跑了即位入口，当场给开国之君立了族——那时他还没换本国文化，族名是按种族起的
    // (核心里是"#3"这样的占位名)，换文化时又拿这族名当了他的姓(2026-12-12 核心跑宋金局，近百个宗族叫"#编号")。
    // 换文化之前先把族名按本国文化起好；剧本写了姓、家族名的随后照剧本改
    private static void NameEarlyClan(Actor actor, Culture native, string culture)
    {
        if (native == null || actor.clan?.data == null) return;
        string surname = PrehistoricClanSystem.AncientNaming(culture) ? PrehistoricClanSystem.PickAncientSurname(culture) : null;
        if (string.IsNullOrEmpty(surname))
            surname = TemplateNameRepair.SurnameOf(CultureService.GenerateNativeName(native, MetaType.Clan, actor.clan.getID()), culture);
        if (string.IsNullOrEmpty(surname)) return;
        SpecificClan specific = actor.clan.GetSpecificClan();
        if (specific != null) specific.name = surname;
        NameClan(actor.clan, surname);
    }

    // 同上，族谱身份也是起名之前就立了的：照定好的姓名重记(没有姓的君主，SetName 不动族谱上的名字，族谱里就还是原先的名)
    private static void SyncEarlyRecord(Actor actor)
    {
        PersonalClanIdentity identity = actor.GetPersonalIdentity();
        if (identity == null) return;
        identity.recordAllInfo();
        identity.name = actor.getName();
    }

    private static bool Latin(string text) => !string.IsNullOrEmpty(text) && text.Any(c => c < 128 && char.IsLetter(c));

    // 这一国王室的家族名：剧本写的姓，没写取前史里本朝的家族名(杜洛、药罗葛)
    internal static string HouseOf(WorldMapPolity polity)
    {
        string family = WorldMapData.PickParts(polity?.ruler?.fam);
        if (!string.IsNullOrEmpty(family) || string.IsNullOrEmpty(polity?.dynasty)) return family;
        return WorldMapData.PickParts(WorldMapData.Dynasties.FirstOrDefault(dynasty => dynasty.id == polity.dynasty)?.fam);
    }

    // 原版氏族改叫这个家族名(某某氏/家)；宗族另由 WorldMapHistory.NameHouse 改
    private static void NameClan(Clan clan, string house)
    {
        if (clan?.data == null || string.IsNullOrWhiteSpace(house)) return;
        clan.data.name = OverallHelperFunc.JoinNameParts(house, NeoModLoader.General.LM.Get("Clan"));
    }

    private static void ApplyNames(Actor actor, string family, string given)
    {
        Name name = actor.GetModName();
        if (name == null) return;
        if (!string.IsNullOrEmpty(family)) name.familyName = WorldMapData.PickParts(family);
        if (!string.IsNullOrEmpty(given)) name.firstName = WorldMapData.PickParts(given);
    }

    private static Culture NativeCulture(string culture, Actor founder)
    {
        if (!CultureService.IsValidCulture(culture)) return null;
        Culture native = CultureService.GetNativeCultureObject(culture);
        if (native != null || founder?.city == null) return native;
        native = World.world.cultures.newCulture(founder, true);
        if (native != null) CulturePatch.insertCultureTemplate(native, culture);
        return native;
    }

    // 目标格所在区块附近找一块空地：先找四周都还没城的，再退一步只要本区块空着。
    // 平地优先(用户 2026-10-29："为什么城市会建造在山上")：以前丘陵、雪丘也算能建的地，又在找到的第一圈就停，
    // 克什米尔谷地这类被山夹着的城常落在山坡上；现在在找到的那一圈再往外看两圈，按平地多少、山多少、离史实位置多远挑
    // 剧本写了的城(不是补空的随机城)要贴着史实位置(用户 2026-12-11 "剧本模式的城市位置和历史根本对不上"，
    // 核心开十字军大图：克里特的坎迪亚偏 333 km，锡诺普、哥本哈根、底比斯、马尔萨拉、阿卡都偏一百多 km；小图耶路撒冷偏三百多 km)：
    //   · 不要求四邻没有城(黎凡特、意大利、希腊史实上城距只有几十 km，小图一块地就一百多 km，隔一块放就只能往外挤)，本块空着就行；
    //   · 偏一块扣 ScriptedStepCost 分，平地、山地只在原位附近一块地里左右取舍(城心一带的山坡另由 MakeValley 平成台地)；
    //   · 陆地 ScriptedMinLand 格就够、城心那格不必是陆地(海港、岛城不再被推进内陆、推到别的岛上；落脚格见 LandTile)
    private const int MinFlat = 16;
    private const int ScriptedStepCost = 150, ScriptedMinLand = 16;

    private static TileZone FindZone(Vector2Int tile, bool filler = false, bool scripted = false, bool seat = false)
    {
        int zx = tile.x / 8, zy = tile.y / 8;
        for (int pass = 0; pass < 2; pass++)
        {
            int limit = pass == 0 ? 3 : 6;
            TileZone best = null;
            int bestScore = int.MinValue, stopAt = int.MaxValue;
            for (int radius = 0; radius <= limit && radius <= stopAt; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                for (int dy = -radius; dy <= radius; dy++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != radius) continue;
                    TileZone zone = ZoneAt(zx + dx, zy + dy);
                    if (zone == null || zone.city != null || _usedZones.Contains(zone)) continue;
                    if (seat && _reservedZones.Contains(new Vector2Int(zx + dx, zy + dy))) continue;
                    if (filler && !_fillerSites.Contains(WorldMapZones.IndexOf(zone))) continue;
                    if (pass == 0 && !scripted && zone.neighbours_all.Any(near => near.city != null)) continue;
                    int land = 0, flat = 0, rough = 0;
                    foreach (WorldTile t in zone.tiles)
                    {
                        if (Buildable(t))
                        {
                            land++;
                            if (Flat(t)) flat++;
                        }
                        else if (t?.Type != null && (t.Type.mountains || t.Type.summit)) rough++;
                    }
                    int steps = Mathf.Abs(dx) + Mathf.Abs(dy);
                    int score;
                    if (scripted)
                    {
                        if (land < ScriptedMinLand) continue;
                        score = flat + land - rough - steps * ScriptedStepCost - (flat < MinFlat ? 60 : 0);
                    }
                    else
                    {
                        if (land < 32 || !Buildable(zone.centerTile)) continue;
                        score = flat * 3 + land - rough * 2 - steps * 30 - (flat < MinFlat ? 120 : 0);
                    }
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = zone;
                    }
                }
                if (best != null && stopAt == int.MaxValue) stopAt = radius + 1;
            }
            if (best != null) return best;
        }
        return null;
    }

    // 县城落脚：原位那块地，不行就贴邻一圈里陆地最多的一块；别的城计划落的地块(_cityZones 里不是自己的)、已用的都不占
    private static TileZone CountyZone(Vector2Int tile)
    {
        int zx = tile.x / 8, zy = tile.y / 8;
        TileZone best = null;
        int bestScore = int.MinValue;
        for (int dx = -1; dx <= 1; dx++)
        for (int dy = -1; dy <= 1; dy++)
        {
            TileZone zone = ZoneAt(zx + dx, zy + dy);
            if (zone == null || zone.city != null || _usedZones.Contains(zone)) continue;
            bool home = dx == 0 && dy == 0;
            if (!home && (_cityZones.Contains(new Vector2Int(zx + dx, zy + dy)) || _reservedZones.Contains(new Vector2Int(zx + dx, zy + dy)))) continue;
            int land = 0, flat = 0;
            foreach (WorldTile t in zone.tiles)
            {
                if (!Buildable(t)) continue;
                land++;
                if (Flat(t)) flat++;
            }
            if (land < ScriptedMinLand) continue;
            int score = flat + land - (home ? 0 : ScriptedStepCost);
            if (score <= bestScore) continue;
            bestScore = score;
            best = zone;
        }
        return best;
    }

    // 平地：能建、不是丘陵雪丘碎石
    private static bool Flat(WorldTile tile) =>
        Buildable(tile) && !tile.Type.rocks && tile.Type.id != "hills" && tile.Type.id != "snow_hills" && tile.main_type?.id != "hills";

    // 城心一带仍是山坡(四面是山的谷地城)：城心四五格内的山、丘陵平成河谷台地，城建在平地上
    private static void MakeValley(TileZone zone)
    {
        WorldTile center = zone?.centerTile;
        if (center == null || zone.tiles.Count(Flat) >= MinFlat * 2) return;
        TopTileType grass = AssetManager.top_tiles.get("grass_high") ?? AssetManager.top_tiles.get("grass_low");
        if (grass == null) return;
        for (int dx = -6; dx <= 6; dx++)
        for (int dy = -6; dy <= 6; dy++)
        {
            float r = 4.2f + 0.9f * Mathf.Sin(dx * 1.7f + dy * 0.9f);
            if (dx * dx + dy * dy > r * r) continue;
            // 城挨着地图边的会伸出图外：用查边界的 GetTile(以前越界抛错，这一国就建了一半)
            WorldTile tile = World.world.GetTile(center.x + dx, center.y + dy);
            TileTypeBase type = tile?.Type;
            if (type == null || type.liquid || type.lava || Flat(tile)) continue;
            if (!(type.mountains || type.summit || type.rocks || type.id == "hills" || type.id == "snow_hills")) continue;
            tile.setTileTypes("soil_high", grass);
            tile.Height = tile.Type.height_min;
        }
    }

    private static TileZone ZoneAt(int zx, int zy)
    {
        int x = zx * 8 + 4, y = zy * 8 + 4;
        if (x < 0 || y < 0 || x >= MapBox.width || y >= MapBox.height) return null;
        return World.world.GetTileSimple(x, y)?.zone;
    }

    private static bool Buildable(WorldTile tile)
    {
        TileTypeBase type = tile?.Type;
        return type != null && type.ground && !type.liquid && !type.mountains && !type.summit && !type.lava;
    }

    private static WorldTile LandTile(TileZone zone) =>
        Buildable(zone.centerTile) ? zone.centerTile : zone.tiles.FirstOrDefault(Buildable) ?? zone.centerTile;

    // 城心那一块若是纯沙漠(麦加、敦煌、帕尔米拉这类绿洲城)，改成草地：整块全是沙漠的地方本模组按住不了人的荒地算
    private static void MakeOasis(TileZone zone)
    {
        TopTileType grass = AssetManager.top_tiles.get("grass_low");
        foreach (WorldTile tile in zone.tiles)
        {
            if (tile?.Type == null || tile.Type.liquid) continue;
            string biome = tile.Type.biome_id;
            // 只改荒漠，沙滩留着(沙地是沙滩，不算荒漠，见 WildernessSystem.ComputeMarks)
            if (biome != "biome_desert") continue;
            if (tile.Type.mountains || tile.Type.rocks) continue;
            tile.setTileTypes("soil_low", grass);
            tile.Height = tile.Type.height_min;
        }
    }

    // 按文化定的原版物种：这文化配对的物种里头一个装着的，没有就是人类(配对见 ConfigData.speciesCulturePair)。
    // 剧本单设了物种的不走这里(见 RulerSpecies、CitySpecies)；编辑器显示"随文化"时也照它
    internal static string SpeciesFor(string culture)
    {
        try
        {
            if (ConfigData.speciesCulturePair.TryGetValue("human", out string human) && human == culture) return "human";
            foreach (KeyValuePair<string, string> pair in ConfigData.speciesCulturePair)
                if (pair.Value == culture && AssetManager.actor_library.get(pair.Key) != null &&
                    // 夏人只在装了古战三(连同夏人种族)时才算华夏，见 AncientWarfareCompatibility
                    (pair.Key != EmpireCraft.Scripts.Compatibility.AncientWarfareRules.XiaSpecies ||
                     EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Loaded))
                    return pair.Key;
        }
        catch
        {
            // 取不到配对就用人类
        }
        return "human";
    }

    // 剧本写的物种装着、是文明物种才认，否则当没写(照文化定)：模组物种卸了的剧本照旧能开
    internal static string KnownSpecies(string species) =>
        !string.IsNullOrEmpty(species) && AssetManager.actor_library.has(species) && AssetManager.actor_library.get(species).civ ? species : null;

    // 君主、宗室、名人的物种：国家单设的，没设照本国文化
    private static string RulerSpecies(PlannedPolity polity) => polity.species ?? SpeciesFor(polity.culture);

    // 都城以外各城头一位百姓的物种：城单设的，再随国家单设的，都没设照这座城的文化(以前就是这样)
    private static string CitySpecies(PlannedCity planned, PlannedPolity polity) => planned.species ?? polity.species ?? SpeciesFor(planned.culture);

    // 都城单设的种族与君主不同：城里落一户本城种族的百姓(入国入城、照本城文化起名)，原版的城才有这个种族的人；
    // 无小人模式下背景人口另按本城种族记(见 SettleRealms)
    private static void SettleNative(PlannedCity planned, PlannedPolity polity, Actor founder, WorldTile tile)
    {
        Actor native = Spawn(planned.species, tile);
        if (native == null) return;
        native.joinKingdom(polity.kingdom);
        if (founder.language != null) native.setLanguage(founder.language);
        if (founder.religion != null) native.setReligion(founder.religion);
        native.joinCity(planned.city);
        PrepareName(native, planned.culture);
        native.GetModName().SetName(native);
    }

    private static Actor Spawn(string species, WorldTile tile)
    {
        _subspecies.TryGetValue(species, out Subspecies subspecies);
        if (subspecies != null && subspecies.isRekt()) subspecies = null;
        Actor actor = World.world.units.createNewUnit(species, tile, false, 0f, subspecies, null, false, true, false, true);
        if (actor == null) return species == "human" ? null : Spawn("human", tile);
        if (actor.subspecies != null) _subspecies[species] = actor.subspecies;
        return actor;
    }

    #endregion

    #region 定名、文化、人口

    private static float TargetPeople(PlannedCity planned, City city)
    {
        float fallback = Households[Mathf.Clamp(planned.rank, 0, 3)] * CityPopulationSystem.PeoplePerSlot(city);
        string region = planned.region?.id ?? planned.data?.region;
        float real = WorldMapData.RegionPopulation(region, _era.year);
        if (real <= 0f) return fallback;
        if (_regionWeight.Count == 0)
            foreach (PlannedCity other in _cities)
            {
                string key = other.region?.id ?? other.data?.region;
                if (key == null) continue;
                _regionWeight.TryGetValue(key, out float sum);
                _regionWeight[key] = sum + RankWeight[Mathf.Clamp(other.rank, 0, 3)];
            }
        float total = _regionWeight.TryGetValue(region, out float weight) && weight > 0f ? weight : 1f;
        return Mathf.Clamp(real * RankWeight[Mathf.Clamp(planned.rank, 0, 3)] / total / PeopleScale, MinPeople, MaxPeople);
    }

    private static void SettleRealms(int start)
    {
        foreach (PlannedPolity polity in _polities.Skip(start))
        {
            if (polity.kingdom == null || polity.kingdom.isRekt()) continue;
            foreach (PlannedCity planned in polity.cities.Where(planned => planned.city != null && !planned.city.isRekt()))
            {
                try
                {
                    City city = planned.city;
                    if (planned.random) RandomNames(planned, polity);
                    // 先定文化再定名：易俗会按新文化的起名模板给城另起一个名(见 CultureService.ApplyCulturalCityRename)，
                    // 以前先写史实城名再易俗，安条克、伊斯法罕、佛罗伦萨这些城开局就成了"马利基""安努沙加尔""圣伯多禄"
                    // (用户 2026-12-11 "剧本模式的城市位置和历史根本对不上"，核心开十字军大图 214 城里 64 城叫错)
                    if (CultureService.IsValidCulture(planned.culture)) CultureService.ForceCityCulture(city, planned.culture);
                    city.data.name = planned.name;
                    city.data.custom_name = true;
                    var extra = city.GetOrCreate();
                    extra.core_name = planned.name;
                    extra.core_name_source = planned.name;
                    // 记成本文化下的城名：以后易俗再改回本文化时恢复的是史实名，不是易俗时起的随机名
                    if (CultureService.IsValidCulture(planned.culture)) CultureService.RecordCityCulturalName(city, planned.culture, planned.name);
                    if (CityPopulationSystem.AbstractPopulationEnabled)
                    {
                        float people = TargetPeople(planned, city);
                        float missing = people - CityPopulationSystem.GetTotal(city);
                        if (missing > 0f)
                            CityPopulationSystem.AddBackground(city, SocialClass.Peasant, planned.culture ?? "",
                                planned.species ?? polity.species ?? city.LeaderBody()?.asset?.id ?? SpeciesFor(planned.culture),
                                IdeologyPopulationSystem.GetDominant(city), missing);
                        _develop.Enqueue((city, people));
                    }
                }
                catch (Exception exception)
                {
                    LogService.LogWarning($"[EmpireCraft][世界地图] 城 {planned.name} 定文化失败: {exception.Message}");
                }
            }
            try
            {
                if (CultureService.IsValidCulture(polity.culture))
                    CultureService.SetRealmCulture(polity.kingdom, polity.culture, true, false);
                // 国名走模组的命名(国名 + 类别后缀)；以前写成自定义国名，后缀(王国、朝、帝国)全没了
                polity.kingdom.SetKingdomName(polity.name);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] 国 {polity.name} 定文化失败: {exception.Message}");
            }
        }
    }

    // 随机小国：城名、国名按本地文化的起名模板起；一国自成一个王国法理(地区名记都城名，法理名记国名)
    // 补空小国的名字不许撞上剧本里的真地名、真国名(用户 2026-10-29 "有些位置是不对的"：华夏起名模板里有"朝鲜""夏"这类古国名，
    // 补在黑龙江、中亚的小国就叫了朝鲜、夏，看着像剧本把朝鲜、西夏摆错了地方)；撞上就重起，起几次都撞就用原版起的名
    private static HashSet<string> _reservedNames;

    private static HashSet<string> ReservedNames()
    {
        if (_reservedNames != null) return _reservedNames;
        var names = new HashSet<string>();
        void Add(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            foreach (string part in text.Split('|')) if (!string.IsNullOrWhiteSpace(part)) names.Add(part.Trim());
        }
        foreach (WorldMapRegion region in WorldMapData.Regions)
        {
            Add(region.zh); Add(region.tw); Add(region.title);
        }
        foreach (WorldMapCity city in WorldMapData.Cities)
        {
            Add(city.zh); Add(city.tw);
            foreach (string alt in city.alt ?? new List<string>()) Add(alt.Substring(alt.IndexOf('|') + 1));
        }
        foreach (WorldMapCore core in WorldMapData.Cores) { Add(core.zh); Add(core.tw); }
        foreach (WorldMapEra era in WorldMapData.Eras)
            foreach (WorldMapPolity polity in era.polities) { Add(polity.zh); Add(polity.tw); }
        foreach (WorldMapDynasty dynasty in WorldMapData.Dynasties) { Add(dynasty.zh); Add(dynasty.tw); Add(dynasty.full); }
        return _reservedNames = names;
    }

    private static string FreshName(Culture native, MetaType type)
    {
        string name = null;
        for (int i = 0; i < 8; i++)
        {
            name = Generate(native, type);
            if (string.IsNullOrWhiteSpace(name) || !ReservedNames().Contains(name.Trim())) return name;
        }
        return null;
    }

    private static void RandomNames(PlannedCity planned, PlannedPolity polity)
    {
        Culture native = NativeCulture(planned.culture, null) ?? planned.city.getCulture();
        string city = FreshName(native, MetaType.City);
        planned.name = string.IsNullOrWhiteSpace(city) ? planned.city.data.name : city;
        if (planned != polity.capital) return;
        string kingdom = FreshName(native, MetaType.Kingdom);
        polity.name = string.IsNullOrWhiteSpace(kingdom) ? planned.name : kingdom;
        // 剧本的地区各国共用，只给补空时现起的那块起名
        if (planned.region.id != planned.data.id) return;
        planned.region.zh = planned.region.tw = planned.region.en = planned.name;
        planned.region.title = polity.name;
    }

    private static string Generate(Culture culture, MetaType type)
    {
        try
        {
            return culture == null ? null : CulturePatch.GetOnomasticDataSafe(culture, type)?.generateName().UseLocalizedNameSeparator();
        }
        catch
        {
            return null;
        }
    }

    #endregion

    #region 补空、铺满

    // 补空：开局辖地铺完后，离谁都远(地形代价 GapCost 以上)的宜居空地补立随机小城，文化取最近地区的(按本时代摆了城的地区中心)；
    // 相近的同文化小城合成一国(至多 CitiesPerFiller 座，一国一个王国法理)，不至于冒出几百个一城小国。
    // 一城地块有上限(模组设置，默认 50)，所以间距不能太大，否则大片冻土、草原、沙漠铺不满
    // 用户 2026-10-28 "能不能像这样至少把地图填满""没有历史的可以用随机的只要文化符合那个地域就行"
    private const float GapCost = 5f;
    private static readonly int[] MaxFillers = { 60, 160, 240 };
    private const int CitiesPerFiller = 4;
    private const int FillerJoinTiles = 80;
    private const int MinFillerZones = 8;
    private static readonly HashSet<int> _fillerSites = new();
    // 化外之地(地块编号)：哪块法理范围都不在的陆地(北纬 56 度以北的远东、极北……)。用户 2026-12-15 "金朝还是大清北边为什么都会有这么大片
    // 的多余的土地""如果没有就设置为无人区""不挂任何法理和城市""直到近代才开发，至少在国界的体系建立之后才会有"：以前这里照样补城，
    // 补的城按走得到的最近剧本城算成落在满洲，整片并给了金、清。现在不补城、铺满时谁都不领、无人区不挂州府锚点，进世界设成中立无人区，
    // 挨着的国家进了近代才放开(见 WorldMapWilderness.SetFrontier)。全图分给剧本国的时代(近代以后)照旧分完
    private static readonly HashSet<int> _frontier = new();
    private const int MinFrontierZones = 12;

    private static void MarkFrontier()
    {
        _frontier.Clear();
        WorldMapZones.SetClosed(null);
        if (!UsesTitleAreas || _era.FullPartition()) return;
        // 只算陆地，而且要连成一大片(MinFrontierZones 块以上)：海岸、小岛上范围没画到的零碎地块照旧分给走得到的最近的城
        var open = new Dictionary<int, TileZone>();
        for (int i = 0; i < WorldMapZones.Width * WorldMapZones.Height; i++)
            if (WorldMapZones.Zone(i) is TileZone zone && zone.city == null && WorldMapZones.HasLand(i) && DrawnAreaAt(i) == null) open[zone.id] = zone;
        var piece = new List<int>();
        var stack = new Stack<TileZone>();
        while (open.Count > 0)
        {
            KeyValuePair<int, TileZone> start = open.First();
            open.Remove(start.Key);
            stack.Push(start.Value);
            piece.Clear();
            while (stack.Count > 0)
            {
                TileZone zone = stack.Pop();
                piece.Add(zone.id);
                foreach (TileZone next in zone.neighbours_all ?? global::System.Array.Empty<TileZone>())
                    if (next != null && open.Remove(next.id)) stack.Push(next);
            }
            if (piece.Count >= MinFrontierZones) _frontier.UnionWith(piece);
        }
        WorldMapZones.SetClosed(_frontier);
    }

    // 地都分完了：只挨着一家的补空小国并进那一国(规则见 ScenarioFillerRules)。排在立法理之前，城直接算那国最近的城所在的地区，
    // 不留下一块只属于小国的法理；预设里被大国包着的"桂国""代国"这类飞地就没有了
    private static void AbsorbEnclosedFillers()
    {
        if (_era?.exact == true) return;
        List<PlannedPolity> fillers = _polities.Where(polity => polity.capital?.random == true && !polity.tribe && polity.kingdom?.data != null).ToList();
        if (fillers.Count == 0) return;
        if (_era.FullPartition())
        {
            PartitionFillers(fillers);
            return;
        }
        // 落在剧本写明某国据有的地区(r)里的补空小国归那一国(用户 2026-11-08 明清鼎革：满洲、漠南补空立了正黄旗、镶白旗、额苏里这些
        // 小汗国，开局就各自独立、分帐、飞地自立，清只剩几座城)。一个地区有几国都写了的，归离得最近的那国
        int claimed = 0;
        foreach (PlannedPolity filler in fillers.ToList())
        {
            PlannedPolity owner = ClaimingPolity(filler);
            if (owner == null) continue;
            Guard($"补空小国 {filler.name} 归 {owner.name}(剧本写明的地区)", () =>
            {
                MergeFiller(filler, owner);
                claimed++;
            });
            fillers.Remove(filler);
        }
        if (claimed > 0) LogService.LogInfo($"[EmpireCraft][世界地图] 补空小国落在别国写明的地区里，并入 {claimed} 个");
        if (fillers.Count == 0) return;
        var byKingdom = new Dictionary<Kingdom, PlannedPolity>();
        foreach (PlannedPolity polity in _polities)
            if (polity.kingdom?.data != null) byKingdom[polity.kingdom] = polity;
        var neighbours = new Dictionary<PlannedPolity, HashSet<PlannedPolity>>();
        foreach (PlannedPolity filler in fillers)
        {
            var around = new HashSet<PlannedPolity>();
            foreach (PlannedCity planned in filler.cities)
            {
                if (planned.city?.zones == null) continue;
                foreach (TileZone zone in planned.city.zones)
                    foreach (TileZone next in zone.neighbours_all ?? global::System.Array.Empty<TileZone>())
                    {
                        Kingdom other = next?.city?.kingdom;
                        if (other != null && other != filler.kingdom && byKingdom.TryGetValue(other, out PlannedPolity polity)) around.Add(polity);
                    }
            }
            neighbours[filler] = around;
        }
        int merged = 0;
        foreach (KeyValuePair<PlannedPolity, PlannedPolity> pair in ScenarioFillerRules.Absorptions(neighbours))
            Guard($"补空小国 {pair.Key.name} 并入 {pair.Value.name}", () =>
            {
                MergeFiller(pair.Key, pair.Value);
                merged++;
            });
        World.world.zone_calculator?.setDrawnZonesDirty();
        LogService.LogInfo($"[EmpireCraft][世界地图] 补空小国并入大国 {merged} 个");
    }

    // 全图分给剧本国(钢三式，见 WorldMapEra.FullPartition)：补空的城不成国，一座一座并：认领它所在地区的国(几国都认领的取剧本城离它最近的)，
    // 没人认领的归走得到的最近剧本城的主人，再没有就归剧本城离它直线最近的那国。距离只按剧本写明的城算，免得并进来的补空城一路连过去
    private static void PartitionFillers(List<PlannedPolity> fillers)
    {
        var seats = _polities.Where(polity => polity.capital?.random != true && !polity.tribe && polity.kingdom?.data != null)
            .Select(polity => (polity, tiles: polity.cities.Where(city => !city.random).Select(city => city.tile).ToList()))
            .Where(entry => entry.tiles.Count > 0)
            .ToDictionary(entry => entry.polity, entry => entry.tiles);
        if (seats.Count == 0) return;
        float Distance(PlannedPolity polity, Vector2Int tile) => seats[polity].Min(seat => (seat - tile).sqrMagnitude);
        int moved = 0, byRegion = 0;
        foreach (PlannedPolity filler in fillers)
        {
            foreach (PlannedCity planned in filler.cities.ToList())
            {
                string region = (planned.home ?? planned.region)?.id;
                PlannedPolity target = seats.Keys.Where(polity => region != null && polity.data?.regions?.Contains(region) == true)
                    .OrderBy(polity => Distance(polity, planned.tile)).FirstOrDefault();
                if (target != null) byRegion++;
                else if (planned.homeOwner != null && seats.ContainsKey(planned.homeOwner)) target = planned.homeOwner;
                else target = seats.Keys.OrderBy(polity => Distance(polity, planned.tile)).First();
                PlannedPolity owner = target;
                Guard($"补空城 {planned.name} 归 {owner.name}", () =>
                {
                    if (MoveFillerCity(planned, owner)) moved++;
                });
            }
            RemoveFiller(filler);
        }
        World.world.zone_calculator?.setDrawnZonesDirty();
        LogService.LogInfo($"[EmpireCraft][世界地图] 全图分给剧本国：补空 {fillers.Count} 国 {moved} 城一城一城并入(按地区认领 {byRegion} 城)");
    }

    // 补空小国的城过半落在哪一国写明据有的地区里：那一国(几国都写了取离得最近的；部落、补空小国不算)
    private static PlannedPolity ClaimingPolity(PlannedPolity filler)
    {
        // 补空城自己的 region 是补空时现起的(filler_N)，按它落在的剧本地区(home)算
        List<PlannedCity> cities = filler.cities.Where(city => (city?.home ?? city?.region) != null).ToList();
        if (cities.Count == 0) return null;
        var votes = new Dictionary<PlannedPolity, int>();
        foreach (PlannedCity planned in cities)
        {
            string region = (planned.home ?? planned.region).id;
            PlannedPolity best = null;
            float bestDistance = float.MaxValue;
            foreach (PlannedPolity polity in _polities)
            {
                if (polity == filler || polity.tribe || polity.capital?.random == true || polity.kingdom?.data == null ||
                    polity.data?.regions == null || !polity.data.regions.Contains(region) || polity.cities.Count == 0) continue;
                float distance = polity.cities.Min(city => (city.tile - planned.tile).sqrMagnitude);
                if (distance >= bestDistance) continue;
                best = polity;
                bestDistance = distance;
            }
            if (best != null) votes[best] = votes.TryGetValue(best, out int count) ? count + 1 : 1;
        }
        KeyValuePair<PlannedPolity, int> top = votes.OrderByDescending(pair => pair.Value).FirstOrDefault();
        return top.Key != null && top.Value * 2 > cities.Count ? top.Key : null;
    }

    private static void MergeFiller(PlannedPolity filler, PlannedPolity target)
    {
        foreach (PlannedCity planned in filler.cities.ToList()) MoveFillerCity(planned, target);
        RemoveFiller(filler);
    }

    // 补空城并进 target：地区算那国离它最近的剧本城所在的地区(立法理时不留只属于小国的一块)
    private static bool MoveFillerCity(PlannedCity planned, PlannedPolity target)
    {
        if (planned.city == null || planned.city.isRekt()) return false;
        PlannedCity near = target.cities.Where(city => !city.random).OrderBy(city => (city.tile - planned.tile).sqrMagnitude).FirstOrDefault() ??
                           target.cities.OrderBy(city => (city.tile - planned.tile).sqrMagnitude).FirstOrDefault();
        if (near == null) return false;
        // 落在法理范围里的照范围，范围外的随那国最近的城
        WorldMapRegion local = AreaRegion(WorldMapZones.IndexOf(planned.tile));
        planned.region = local ?? near.region;
        planned.data.region = planned.region.id;
        planned.owner = target;
        planned.random = false;
        planned.city.joinAnotherKingdom(target.kingdom);
        target.cities.Add(planned);
        return true;
    }

    private static void RemoveFiller(PlannedPolity filler)
    {
        Kingdom gone = filler.kingdom;
        filler.cities.Clear();
        _polities.Remove(filler);
        // 国家没有城、没有人就由原版移除
        if (gone?.units != null)
            foreach (Actor unit in gone.units.ToList())
                if (unit?.data != null && !unit.isRekt() && unit.isAlive()) unit.die(true, AttackType.Other, false, false);
    }

    // 无人区划完：地块全成了碎片的补空小国不立国，能并给挨着的城的地并过去，并不了的留空(规则见 ScenarioFillerRules)
    private static void DissolveShatteredFillers(List<Kingdom> fillers)
    {
        int zonesWide = MapBox.width / 8, gone = 0;
        foreach (Kingdom kingdom in fillers)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.cities == null || kingdom.cities.Count == 0) continue;
            List<TileZone> zones = kingdom.cities.Where(city => city?.zones != null).SelectMany(city => city.zones).ToList();
            if (!ScenarioFillerRules.Shattered(zones.Select(zone => zone.id), zonesWide)) continue;
            List<KingdomTitle> titles = kingdom.cities.Select(city => city.GetTitle()).Where(title => title != null).Distinct().ToList();
            foreach (City city in kingdom.cities.ToList()) CityDissolution.Dissolve(city, wipeKingdom: true);
            foreach (KingdomTitle title in titles)
                if (!title.isRekt() && !title.getCities().Any(city => city?.data != null && !city.isRekt())) ModClass.KINGDOM_TITLE_MANAGER.dissolveTitle(title);
            using (CityExpansionPatch.Manual())
                foreach (TileZone zone in zones)
                {
                    if (zone.city != null) continue;
                    City next = zone.neighbours_all?.Select(other => other?.city).FirstOrDefault(city => city?.data != null && !city.isRekt());
                    next?.addZone(zone);
                }
            gone++;
        }
        if (gone == 0) return;
        WildernessSystem.RequestReattach();
        World.world.zone_calculator?.setDrawnZonesDirty();
        LogService.LogInfo($"[EmpireCraft][世界地图] 被切碎的补空小国不立国 {gone} 个");
    }

    private static void PlanFillers()
    {
        _fillerStart = _polities.Count;
        // 照原图分地(从当前世界导入的剧本)：原图的国家都写进剧本了，不补小国；编辑器里画了部落圈的照立，开局只占城心一块地
        if (_era?.exact == true)
        {
            if (_era.tribes is not { Count: > 0 }) return;
            TerrainSystem.ResetWorldState();
            WorldMapZones.Build();
            PlanTribes();
            return;
        }
        // 地形缓存按区块编号存，可能还是上一个世界的(城心改成绿洲也没刷新)，先清掉再判荒地
        TerrainSystem.ResetWorldState();
        WorldMapZones.Build();
        _fillerSites.Clear();
        _fillerSites.UnionWith(WorldMapZones.FillerSites(MinFillerZones));
        MarkFrontier();
        PlanTribes();
        var centers = _cities.Where(city => city.city != null && !city.random && CultureService.IsValidCulture(city.culture))
            .GroupBy(city => city.region.id)
            .Select(group => (culture: group.First().culture, region: group.First().region, x: (float)group.Average(city => city.tile.x),
                y: (float)group.Average(city => city.tile.y)))
            .ToList();
        if (centers.Count == 0) return;
        // 文化先取走得到的最近的剧本城(按地形代价、不过边墙：长城外的取草原那边的)，走不到的才按直线取最近的地区
        List<PlannedCity> anchors = _cities.Where(city => city.city != null && !city.random && CultureService.IsValidCulture(city.culture)).ToList();
        int[] reach = WorldMapZones.NearestOf(anchors.Select(city => WorldMapZones.IndexOf(city.tile)).ToList());
        // 原始部落圈里不另补小国(圈里只有部落)，补空时离部落也要够远
        bool Open(int index)
        {
            TileZone zone = WorldMapZones.Zone(index);
            return zone?.centerTile != null && !_usedZones.Contains(zone) && !_tribeArea.Contains(index) && !_frontier.Contains(zone.id) &&
                   Buildable(zone.centerTile) &&
                   zone.tiles.Count(Buildable) >= 32 && BarrenLandSystem.KindOf(zone) == BarrenLandSystem.None &&
                   !WorldMapWalls.OnPlanned(zone);
        }
        List<int> gaps = WorldMapZones.Gaps(GapCost, MaxFillers[Mathf.Clamp(_sizeIndex, 0, MaxFillers.Length - 1)],
            index => _fillerSites.Contains(index) && Open(index), _tribeSeeds);
        AddEmptyAreas(gaps, anchors, Open);
        var fillers = new List<PlannedPolity>();
        foreach (int index in gaps)
        {
            TileZone zone = WorldMapZones.Zone(index);
            var tile = new Vector2Int(zone.centerTile.x, zone.centerTile.y);
            int from = index >= 0 && index < reach.Length ? reach[index] : -1;
            var nearest = centers.OrderBy(center => (center.x - tile.x) * (center.x - tile.x) + (center.y - tile.y) * (center.y - tile.y)).First();
            string culture = from >= 0 ? anchors[from].culture : nearest.culture;
            WorldMapRegion home = from >= 0 ? anchors[from].region : nearest.region;
            PlannedPolity homeOwner = from >= 0 ? anchors[from].owner : null;
            // 落在哪个地区的范围里就归那块法理(法理名照当时的地名)，文化也随当地的剧本城、没有就随那个地区；范围外的照旧自成一块
            WorldMapRegion local = AreaRegion(index);
            if (local != null)
            {
                PlannedCity native = anchors.Where(city => city.region.id == local.id).OrderBy(city => (city.tile - tile).sqrMagnitude).FirstOrDefault();
                string custom = native?.culture ?? _era.RegionCulture(local);
                if (CultureService.IsValidCulture(custom)) culture = custom;
            }
            // 种族随走得到的最近剧本城单设的(城的，再国家的)；都没设照文化，同以前
            string species = from >= 0 ? anchors[from].species ?? anchors[from].owner?.species : null;
            PlannedPolity polity = fillers.Where(other => other.culture == culture && other.species == species && other.cities.Count < CitiesPerFiller &&
                                                          (other.capital.tile - tile).sqrMagnitude <= FillerJoinTiles * FillerJoinTiles)
                .OrderBy(other => (other.capital.tile - tile).sqrMagnitude).FirstOrDefault();
            string id = "filler_" + _cities.Count(city => city.random);
            var planned = new PlannedCity
            {
                data = new WorldMapCity { id = id, region = (local ?? polity?.capital.region)?.id ?? id, rank = 3 }, rank = 3,
                region = local ?? polity?.capital.region ?? new WorldMapRegion { id = id, culture = culture },
                tile = tile, culture = culture, species = species, random = true, home = local ?? home, homeOwner = homeOwner
            };
            if (polity == null)
            {
                polity = new PlannedPolity { culture = culture, species = species, capital = planned };
                fillers.Add(polity);
                _polities.Add(polity);
            }
            planned.owner = polity;
            polity.cities.Add(planned);
            _cities.Add(planned);
        }
        LogService.LogInfo($"[EmpireCraft][世界地图] 补空立了 {fillers.Count} 国 {gaps.Count} 城");
    }

    // 原始部落圈(剧本编辑器「部落」工具)：圈里挑能建城的空地(离别的城至少 TribeSpacing 块)，各立一个那种文化的部落，
    // 照补空小国一起建；进世界后改原始政体(华夏一系为华夏原始政体，见 MakeTribes)。count 为 0 时按圈里空地多少定(每 25 块一个，1~12)
    private const int TribeSpacing = 3;
    private static readonly HashSet<int> _tribeArea = new();
    private static readonly List<int> _tribeSeeds = new();

    private static void PlanTribes()
    {
        _tribeArea.Clear();
        _tribeSeeds.Clear();
        if (_era?.tribes == null || _era.tribes.Count == 0 || _frame == null) return;
        _frame.Bounds(_size, out float bottom, out float degrees);
        int zw = MapBox.width / 8, zh = MapBox.height / 8;
        var taken = _cities.Select(city => city.tile).ToList();
        int made = 0;
        foreach (WorldMapTribes area in _era.tribes)
        {
            if (area?.at == null || area.at.Length < 2 || area.radius <= 0f || !CultureService.IsValidCulture(area.culture)) continue;
            var candidates = new List<(TileZone zone, Vector2Int tile)>();
            for (int zy = 0; zy < zh; zy++)
            for (int zx = 0; zx < zw; zx++)
            {
                var tile = new Vector2Int(zx * 8 + 4, zy * 8 + 4);
                float lon = _frame.west + tile.x * degrees, lat = bottom + tile.y * degrees;
                float dx = (lon - area.at[0]) * Mathf.Cos(lat * Mathf.Deg2Rad), dy = lat - area.at[1];
                if (dx * dx + dy * dy > area.radius * area.radius) continue;
                TileZone zone = ZoneAt(zx, zy);
                if (zone != null) _tribeArea.Add(WorldMapZones.IndexOf(zone));
                if (zone?.centerTile == null || zone.city != null || _usedZones.Contains(zone) || !Buildable(zone.centerTile) ||
                    zone.tiles.Count(Buildable) < 32) continue;
                candidates.Add((zone, tile));
            }
            int want = area.count > 0 ? area.count : Mathf.Clamp(Mathf.RoundToInt(candidates.Count / 25f), 1, 12);
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = Randy.randomInt(0, i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }
            int placed = 0;
            foreach ((TileZone zone, Vector2Int tile) in candidates)
            {
                if (placed >= want) break;
                if (taken.Any(other => (other - tile).sqrMagnitude < TribeSpacing * 8 * TribeSpacing * 8)) continue;
                string id = "tribe_" + made;
                WorldMapRegion region = AreaRegion(WorldMapZones.IndexOf(zone)) ?? new WorldMapRegion { id = id, culture = area.culture };
                var planned = new PlannedCity
                {
                    data = new WorldMapCity { id = id, region = region.id, rank = 3 }, rank = 3, region = region, tile = tile,
                    culture = area.culture, random = true
                };
                var polity = new PlannedPolity { culture = area.culture, species = KnownSpecies(area.species), capital = planned, tribe = true };
                planned.owner = polity;
                polity.cities.Add(planned);
                _cities.Add(planned);
                _polities.Add(polity);
                _usedZones.Add(zone);
                _tribeSeeds.Add(WorldMapZones.IndexOf(zone));
                taken.Add(tile);
                placed++;
                made++;
            }
        }
        if (made > 0) LogService.LogInfo($"[EmpireCraft][世界地图] 原始部落圈立了 {made} 个部落");
    }

    // 部落改原始政体(华夏一系为华夏原始政体)
    private static void MakeTribes(List<Kingdom> kingdoms)
    {
        foreach (Kingdom kingdom in kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            string culture = CultureService.GetRealmCulture(kingdom);
            kingdom.SetRegimeType(InstitutionSystem.GetCultureLine(culture) == "Huaxia" ? RegimeType.HuaxiaOrigin : RegimeType.Origin);
            kingdom.LoadRegime();
            EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        }
    }

    // 剧本编辑器刷的地块归属(见 ScenarioCells)：刷了的地块先归那国(或那块王国法理)离它最近的城，铺辖地时别家不再领；
    // "c:城编号" 直接归那座城(从当前世界导入的剧本照原图写的，见 ScenarioWorldExport)。归城的这些地块记进 PaintedCityZones，
    // 头一回划无人区时留给城(见 WildernessSystem.Regroup)，原图城的地不被划走
    internal static readonly HashSet<int> PaintedCityZones = new();

    // 照原图归城的地块此刻归哪座城
    private static Dictionary<int, long> PaintedCityOwners()
    {
        var owners = new Dictionary<int, long>();
        List<TileZone> zones = World.world?.zone_calculator?.zones;
        if (zones == null) return owners;
        foreach (TileZone zone in zones)
            if (zone != null && PaintedCityZones.Contains(zone.id) && zone.city?.data != null) owners[zone.id] = zone.city.data.id;
        return owners;
    }

    private static int PaintTerritory()
    {
        Dictionary<int, string> paint = ScenarioCells.ToMap(_era?.paint);
        if (paint.Count == 0 || _frame == null) return 0;
        _frame.Bounds(_size, out float bottom, out float degrees);
        var byPolity = new Dictionary<string, List<PlannedCity>>();
        var byRegion = new Dictionary<string, List<PlannedCity>>();
        var byCity = new Dictionary<string, List<PlannedCity>>();
        PaintedCityZones.Clear();
        foreach (PlannedCity city in _cities.Where(city => city.city != null && !city.city.isRekt()))
        {
            if (!string.IsNullOrEmpty(city.data?.id)) byCity[city.data.id] = new List<PlannedCity> { city };
            if (city.owner?.data != null)
                (byPolity.TryGetValue(city.owner.data.id, out var list) ? list : byPolity[city.owner.data.id] = new List<PlannedCity>()).Add(city);
            (byRegion.TryGetValue(city.region.id, out var members) ? members : byRegion[city.region.id] = new List<PlannedCity>()).Add(city);
        }
        int zw = MapBox.width / 8, zh = MapBox.height / 8, claimed = 0;
        var owner = new PlannedCity[zw * zh];
        var exact = new bool[zw * zh];
        for (int zy = 0; zy < zh; zy++)
        for (int zx = 0; zx < zw; zx++)
        {
            var tile = new Vector2Int(zx * 8 + 4, zy * 8 + 4);
            if (!ScenarioBrush.ZoneValue(paint, _frame.west + tile.x * degrees, bottom + tile.y * degrees, degrees * 8f, ScenarioCells.LandStep,
                    ScenarioBrush.NotExact, out string key) || key.Length < 3) continue;
            bool exactCity = key.StartsWith("c:");
            List<PlannedCity> owners = key.StartsWith("p:") ? byPolity.TryGetValue(key.Substring(2), out var p) ? p : null
                : key.StartsWith("r:") ? byRegion.TryGetValue(key.Substring(2), out var r) ? r : null
                : exactCity ? byCity.TryGetValue(key.Substring(2), out var c) ? c : null : null;
            TileZone zone = ZoneAt(zx, zy);
            // 照原图归城的地块：水面多的(原图里城也领着的港湾)也归它
            if (owners == null || owners.Count == 0 || zone?.centerTile == null || zone.city != null ||
                !exactCity && zone.centerTile.Type?.liquid == true) continue;
            owner[zy * zw + zx] = owners.OrderBy(city => (city.tile - tile).sqrMagnitude).First();
            exact[zy * zw + zx] = exactCity;
        }
        SoftenPaint(owner, zw, zh, ScenarioCells.LandStep / (degrees * 8f));
        for (int zy = 0; zy < zh; zy++)
        for (int zx = 0; zx < zw; zx++)
        {
            PlannedCity city = owner[zy * zw + zx];
            if (city == null) continue;
            TileZone zone = ZoneAt(zx, zy);
            city.city.addZone(zone);
            _paintedZones.Add(zone.id);
            if (exact[zy * zw + zx]) PaintedCityZones.Add(zone.id);
            claimed++;
        }
        if (claimed > 0) LogService.LogInfo($"[EmpireCraft][世界地图] 剧本刷的地块归属 {claimed} 块");
        return claimed;
    }

    // 地块归属按 0.2° 的格子记，比例尺大的图一格盖好几块地，城界成了整块整块的方格，平滑国界只管一块地的范围，只能把方格的角磨圆
    // (群友 2026-11-04 截图"变成这种稍微圆弧的方块了，正常情况下应该是斜线才对")。一格盖不止一块地时，边界上的地块归周围最多的那座城，
    // 方格的台阶就磨成斜线；没刷的地块(空、水面)不算也不占。图的比例尺够细、一格不到 1.25 块地的不动
    private const int SoftenPasses = 2, SoftenMaxRadius = 4;

    private static void SoftenPaint(PlannedCity[] owner, int zw, int zh, float zonesPerCell)
    {
        if (zonesPerCell < 1.25f) return;
        int radius = Mathf.Clamp(Mathf.CeilToInt(zonesPerCell), 1, SoftenMaxRadius);
        var counts = new Dictionary<PlannedCity, int>();
        for (int pass = 0; pass < SoftenPasses; pass++)
        {
            var next = (PlannedCity[])owner.Clone();
            for (int zy = 0; zy < zh; zy++)
            for (int zx = 0; zx < zw; zx++)
            {
                PlannedCity self = owner[zy * zw + zx];
                if (self == null) continue;
                counts.Clear();
                for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int x = zx + dx, y = zy + dy;
                    if (x < 0 || y < 0 || x >= zw || y >= zh || dx * dx + dy * dy > radius * radius) continue;
                    PlannedCity around = owner[y * zw + x];
                    if (around != null) counts[around] = counts.TryGetValue(around, out int count) ? count + 1 : 1;
                }
                if (counts.Count < 2) continue;
                PlannedCity best = self;
                int most = counts[self];
                foreach (KeyValuePair<PlannedCity, int> pair in counts)
                    if (pair.Value > most)
                    {
                        most = pair.Value;
                        best = pair.Key;
                    }
                next[zy * zw + zx] = best;
            }
            Array.Copy(next, owner, owner.Length);
        }
    }

    // 补的小国先按小城的预算铺自己的辖地，再把剩下有陆地的区块(山麓、沿海零碎地块)分给走得到的最近的城，
    // 大山腹地与整块的荒漠、冻土留空，进世界后划成无人区(见 WorldMapZones.FillAll、WildernessSystem)。
    // 不看每城地块上限(用户 2026-11-04 "所有地盘都是规定好的""也没有什么扩张的机会")：剧本开局就定好地盘，之后领土扩张法则也关着(见 SetupLaws)，
    // 以前周围的城都满了上限(铺满时 1.5 倍)，补空的小国也用完了名额，草原上成片的地块留空、再没有人来领
    private static void FillTerritory()
    {
        using CityExpansionPatch.ManualScope manual = CityExpansionPatch.Manual();
        // 照原图分地(从当前世界导入的剧本)：刷的地块以外不再铺满，照常判无人区
        if (_era?.exact == true)
        {
            // 原图没挂法理的无人区照旧不挂：不按州府锚点给无人区定默认归属
            _wildAnchors.Clear();
            return;
        }
        // 补空的小国刚立好：同样退回建城时领的一圈，从城心往外铺
        ReleaseFoundingRings();
        var seeds = _cities.Where(planned => planned.random && planned.city != null && !planned.city.isRekt())
            .Select(planned => (planned.city, TerritoryBudget[3], TerritoryCap[3]))
            .ToList();
        int claimed = 0;
        if (seeds.Count > 0)
        {
            WorldMapZones.Build();
            WorldMapZones.Fill(seeds, (city, zone) =>
            {
                city.addZone(zone);
                claimed++;
            });
        }
        WorldMapZones.Build();
        claimed += WorldMapZones.FillAll((city, zone) => city.addZone(zone));
        World.world.zone_calculator?.setDrawnZonesDirty();
        LogService.LogInfo($"[EmpireCraft][世界地图] 铺满又分了 {claimed} 块");
        AnchorWilderness();
        _cityTerrainReach.Clear();
    }

    #endregion

    // 建城时原版顺手领的一圈退回去，只留城心那块(用户 2026-11-08 "欧洲的领土也好直啊"，问答选"开局铺地加起伏")：
    // City.newCity 把城心连同四周八块一起领下(3×3)，城密的地方(欧洲补空的小国隔三块就是一座)这些方块先把平原铺满了，
    // 后面按地形代价、每块地代价互不相干(TerritoryGrain)的铺辖地、铺满已经无地可分，开局版图就是一格格方块，城界横平竖直。
    // 退掉以后从城心往外铺，城界顺着地势弯；剧本刷的、历史行政范围先分，也不再被邻城的方块挡住。
    // 照原图分地的(exact)只按刷的分，不退。剧本编辑器的预览本来就从城心往外铺(见 ScenarioPreviewRules)，退了以后开局与预览更一致
    private static void ReleaseFoundingRings()
    {
        if (_era?.exact == true) return;
        int released = 0;
        foreach (PlannedCity planned in _cities)
        {
            if (planned.ringReleased || planned.city == null || planned.city.isRekt() || planned.seat == null) continue;
            planned.ringReleased = true;
            if (planned.seat.city != planned.city) continue;
            foreach (TileZone zone in planned.city.zones.ToList())
            {
                if (zone == planned.seat) continue;
                planned.city.removeZone(zone);
                if (zone.city == null) released++;
            }
        }
        if (released > 0) LogService.LogInfo($"[EmpireCraft][世界地图] 退回建城时领的一圈 {released} 块");
    }

    // 开局辖地：各城按地形代价同时往外铺，国界停在山脊、大漠、海峡上(见 WorldMapZones.Fill)
    // 开局定下的长城走向(化简成格坐标折线，见 WorldMapWalls.Plan)：铺辖地、分行政区都按它分两边，随存档(见 FrontierWalls)
    private static List<List<Vector2>> _wallLines;

    private static void SpreadTerritory()
    {
        using CityExpansionPatch.ManualScope manual = CityExpansionPatch.Manual();
        // 城都立好了：先把长城的走向定下(沿山脊、河谷弯折，不在两点之间拉直线；用户 10-30 "长城也不要这么直，要自然一点")，
        // 之后铺辖地、补空、铺满、分行政区都照这条实际走向分两边，进世界后也照它铺墙
        if (_era?.walls is { Count: > 0 })
        {
            _wallLines = WorldMapWalls.Plan(_era, _frame, _size);
            WorldMapZones.SetWalls(_wallLines);
        }
        ReleaseFoundingRings();
        var seeds = _cities.Where(planned => planned.city != null && !planned.city.isRekt())
            .Select(planned => (planned.city, TerritoryBudget[Mathf.Clamp(planned.rank, 0, 3)],
                TerritoryCap[Mathf.Clamp(planned.rank, 0, 3)]))
            .ToList();
        // 剧本编辑器刷的地块先归刷给的那国或那块法理
        int claimed = PaintTerritory();
        // 照原图分地(从当前世界导入的剧本)：只按刷的分，不再往外铺
        if (_era?.exact == true)
        {
            World.world.zone_calculator?.setDrawnZonesDirty();
            LogService.LogInfo($"[EmpireCraft][世界地图] 照原图分地 {claimed} 块");
            return;
        }
        // 建城时改过地块(绿洲、平出河谷)：按现在的地形重算区块代价
        WorldMapZones.Build();
        // 补了州府治所锚点的国家先按锚点分好各行政区的地
        claimed += PaintAdministrativeDefaults();
        claimed += AnchorTerritory();
        WorldMapZones.Fill(seeds, (city, zone) =>
        {
            city.addZone(zone);
            claimed++;
        });
        World.world.zone_calculator?.setDrawnZonesDirty();
        LogService.LogInfo($"[EmpireCraft][世界地图] 开局辖地铺了 {claimed} 块");
    }

    // 州府治所锚点(用户 10-30 "同一时代下你的行政区划的位置和形状不符合历史"，选"补州府治所锚点"，"网上多对比对比已有的各个时代的
    // 行政区划图")：剧本给国家的各行政区与都城直辖那一块补了当年州府治所的经纬度(divisions[].seats、polities[].seats，
    // 见 Tools/WorldMap/anchors_source.py)。铺辖地前所有的城连同这些锚点一起按地形代价分地(不过边墙、交界要有路口，见
    // WorldMapZones.Partition)：分给有锚点的国家某个行政区的地块，归那个行政区里离它最近的城(没有城的归都城一块)——行政区的位置、
    // 形状照当年的州府走，不再由区里寥寥几座城的远近决定；别的国家的城也一起分，锚点不越过它们的城抢地。没补锚点的国家照旧按城铺。
    // 治所沿用原有预算；历史范围通过默认地块赋值，不通过改变自动分区的预算塑形。
    internal const float SeatBudget = 7f;

    // 锚点分地的标签：有锚点的国家每个行政区一个(都城直辖记作 -1 号)，别的国家整国一个；各标签的城
    private sealed class AnchorPlan
    {
        public readonly List<PlannedPolity> anchored = new();
        public readonly HashSet<PlannedPolity> set = new();
        public readonly List<(PlannedPolity polity, int division)> groups = new();
        public readonly Dictionary<(PlannedPolity, int), int> labels = new();
        public readonly List<(int index, int label, float budget)> seeds = new();
        public readonly List<(int index, int label)> roots = new();
        public readonly Dictionary<int, List<PlannedCity>> members = new();

        public int LabelOf(PlannedPolity polity, int division)
        {
            if (labels.TryGetValue((polity, division), out int label)) return label;
            labels[(polity, division)] = label = groups.Count;
            groups.Add((polity, division));
            return label;
        }

        // 分给这个标签的地块归哪几座城(没有城的归都城)；不是有锚点的国家的标签为 null
        public List<PlannedCity> CitiesOf(int label)
        {
            if (label < 0 || label >= groups.Count || !set.Contains(groups[label].polity)) return null;
            if (members.TryGetValue(label, out List<PlannedCity> cities) && cities.Count > 0) return cities;
            PlannedCity capital = groups[label].polity.capital;
            return capital?.city != null && !capital.city.isRekt() ? members[label] = new List<PlannedCity> { capital } : null;
        }
    }

    // 所有的城连同锚点作起点；城、锚点各能走多远
    private static AnchorPlan PlanAnchors(Func<PlannedCity, float> cityBudget, float seatBudget)
    {
        var plan = new AnchorPlan();
        plan.anchored.AddRange(_polities.Where(polity => polity.data != null && polity.cities.Any(city => city.city != null) &&
                                                         (polity.data.seats is { Count: > 0 } ||
                                                          polity.data.divisions?.Any(division => division.seats is { Count: > 0 }) == true)));
        if (plan.anchored.Count == 0 || _frame == null) return null;
        foreach (PlannedPolity polity in plan.anchored) plan.set.Add(polity);
        foreach (PlannedCity city in _cities.Where(city => city.city != null && !city.city.isRekt()))
        {
            int division = city.owner != null && plan.set.Contains(city.owner) ? DivisionOf(city.owner, city) : -2;
            int index = WorldMapZones.IndexOf(Seat(city)), label = plan.LabelOf(city.owner, division);
            plan.seeds.Add((index, label, cityBudget(city)));
            plan.roots.Add((index, label));
        }
        foreach (PlannedPolity polity in plan.anchored)
        {
            AddSeats(plan.seeds, polity.data.seats, plan.LabelOf(polity, -1), seatBudget);
            for (int d = 0; d < (polity.data.divisions?.Count ?? 0); d++)
                AddSeats(plan.seeds, polity.data.divisions[d].seats, plan.LabelOf(polity, d), seatBudget);
        }
        // 各行政区的城(都城直辖：都城与不属于任何行政区的城)
        foreach (PlannedPolity polity in plan.anchored)
            foreach (PlannedCity city in polity.cities.Where(city => city.city != null && !city.city.isRekt()))
            {
                int label = plan.LabelOf(polity, DivisionOf(polity, city));
                (plan.members.TryGetValue(label, out var list) ? list : plan.members[label] = new List<PlannedCity>()).Add(city);
            }
        return plan;
    }

    // 同行政区内按可定居陆路的地形距离分给城市；不可达的地不跨山、跨海硬挂给直线最近的城市。
    // 无人区的行政锚点沿用原有距离规则；明确历史范围可用它记录虚拟行政归属，不强迫城市收地。
    private static readonly Dictionary<string, int[]> _cityTerrainReach = new();

    private static PlannedCity NearestOf(List<PlannedCity> cities, TileZone zone, int index, bool terrain = true)
    {
        if (terrain)
        {
            List<PlannedCity> available = cities.Where(city => !WorldMapZones.Behind(Seat(city), index)).ToList();
            if (available.Count == 0) return null;
            string key = string.Join(",", available.Select(city => city.city.id));
            if (!_cityTerrainReach.TryGetValue(key, out int[] owners))
            {
                // 大型自定剧本可能有许多不同的城群／墙侧组合，限制临时整图缓存的份数。
                if (_cityTerrainReach.Count >= 64) _cityTerrainReach.Clear();
                _cityTerrainReach[key] = owners = WorldMapZones.NearestOf(available.Select(city => WorldMapZones.IndexOf(Seat(city))).ToList(), true);
            }
            if (index < 0 || index >= owners.Length || owners[index] < 0 || owners[index] >= available.Count) return null;
            return available[owners[index]];
        }
        var at = new Vector2Int(zone.centerTile.x, zone.centerTile.y);
        return cities.Where(city => !WorldMapZones.Behind(Seat(city), index)).OrderBy(city => (city.tile - at).sqrMagnitude).FirstOrDefault();
    }

    private static Vector2Int Seat(PlannedCity city)
    {
        WorldTile tile = city.city?.getTile();
        return tile == null ? city.tile : new Vector2Int(tile.x, tile.y);
    }

    // 锚点分给某行政区、可那个行政区的城都在长城那边的地块(用户 10-30 "这个行政区都跨长城了"：盛唐关内道墙南的延、庆、鄜、坊诸州锚点
    // 分到的地，道里只有墙北的丰州、灵州，以前一股脑归了灵州，行政区跨过秦长城伸到长安北面)：归本国在墙这一侧、按地形走得到的最近的城
    // (这些地块离本国各城另走一遍，见 WorldMapZones.Partition)；墙这一侧本国也没有城的不归，留给铺辖地、铺满
    private const float StrayBudget = 60f;
    // 零散地块至多离城这么多块地(区块)
    private const int StrayReach = 4;

    private static Dictionary<int, PlannedCity> SameSide(AnchorPlan plan, int[] owner, List<int> stray, bool wild)
    {
        var result = new Dictionary<int, PlannedCity>();
        foreach (IGrouping<PlannedPolity, int> group in stray.GroupBy(index => plan.groups[owner[index]].polity))
        {
            List<PlannedCity> cities = group.Key.cities.Where(city => city.city != null && !city.city.isRekt()).ToList();
            if (cities.Count == 0) continue;
            int[] near = WorldMapZones.Partition(cities.Select((city, n) => (WorldMapZones.IndexOf(city.tile), n, StrayBudget)).ToList(), wild);
            foreach (int index in group)
            {
                int n = near[index];
                if (n >= 0 && !WorldMapZones.Behind(Seat(cities[n]), index)) result[index] = cities[n];
            }
        }
        return result;
    }

    private static int AnchorTerritory()
    {
        AnchorPlan plan = PlanAnchors(city => TerritoryBudget[Mathf.Clamp(city.rank, 0, 3)], SeatBudget);
        if (plan == null) return 0;
        int[] owner = WorldMapZones.RootedPartition(plan.seeds, plan.roots);
        int claimed = 0;
        var stray = new List<int>();
        // 剧本名城先守住城周一圈(本行政区的地)：州府治所建了城以后(见 AddSeatCities)，城心落在河流、台地边上的名城按地形走出门就吃亏，
        // 宋金太原、襄阳四周全被旁边的州城分走，只剩城心一块
        var ring = new Dictionary<int, PlannedCity>();
        foreach (PlannedCity city in _cities.Where(city => !city.IsSeat && !city.random && city.city != null && !city.city.isRekt() &&
                                                           city.owner != null && plan.set.Contains(city.owner)))
        {
            Vector2Int seat = Seat(city);
            int label = plan.LabelOf(city.owner, DivisionOf(city.owner, city));
            int zx = seat.x / 8, zy = seat.y / 8;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int i = WorldMapZones.IndexOf(new Vector2Int((zx + dx) * 8 + 4, (zy + dy) * 8 + 4));
                if (i < 0 || i >= owner.Length || owner[i] != label || ring.ContainsKey(i) || !WorldMapZones.SettledLand(i) ||
                    WorldMapZones.Behind(seat, i)) continue;
                ring[i] = city;
            }
        }
        for (int i = 0; i < owner.Length; i++)
        {
            List<PlannedCity> cities = plan.CitiesOf(owner[i]);
            TileZone zone = WorldMapZones.Zone(i);
            if (cities == null || zone?.centerTile == null || zone.city != null) continue;
            PlannedCity city = ring.TryGetValue(i, out PlannedCity guard) ? guard : NearestOf(cities, zone, i);
            if (city == null) { stray.Add(i); continue; }
            city.city.addZone(zone);
            _anchoredZones.Add(zone.id);
            claimed++;
        }
        foreach (KeyValuePair<int, PlannedCity> pair in SameSide(plan, owner, stray, false))
        {
            TileZone zone = WorldMapZones.Zone(pair.Key);
            if (zone == null || zone.city != null) continue;
            // 离那座城太远的不硬塞(宋金陈仓分到兰州北面 490 km 外的两块飞地)：留给铺辖地、铺满归挨着的城
            Vector2Int from = Seat(pair.Value);
            if (Mathf.Max(Mathf.Abs(zone.x - from.x / 8), Mathf.Abs(zone.y - from.y / 8)) > StrayReach) continue;
            pair.Value.city.addZone(zone);
            claimed++;
        }
        LogService.LogInfo($"[EmpireCraft][世界地图] 州府治所锚点：{plan.anchored.Count} 国，分了 {claimed} 块");
        return claimed;
    }

    // 直接读取历史范围作为开局地块默认值；不参与平滑采样、不修改通用距离权重。
    private static readonly Dictionary<int, PlannedCity> _defaultAdministrativeCities = new();

    private static int PaintAdministrativeDefaults()
    {
        int count = WorldMapZones.Width * WorldMapZones.Height;
        _frame.Bounds(_size, out float bottom, out float degrees);
        int shapes = 0, claimed = 0;
        var existingCities = _cities.Where(city => city.city != null && !city.city.isRekt())
            .GroupBy(city => city.city).ToDictionary(group => group.Key, group => group.First());
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data != null))
        for (int division = -1; division < (polity.data.divisions?.Count ?? 0); division++)
        {
            WorldMapDivision data = division >= 0 ? polity.data.divisions[division] : null;
            string name = data == null ? "_core" : (data.name ?? "").Split('|')[0];
            List<PlannedCity> cities = polity.cities.Where(city => city.city != null && !city.city.isRekt() &&
                DivisionOf(polity, city) == division).ToList();
            if (cities.Count == 0) continue;
            var polygons = new List<List<List<float[]>>>();
            var custom = data == null ? polity.data.boundary : data.boundary;
            if (custom != null) polygons.AddRange(custom);
            else foreach (WorldMapAdministrativeBoundary area in WorldMapAdministrativeBoundaries.For(_era, polity.data.id, name))
                polygons.AddRange(area.polygons);
            if (!AdministrativeBoundaryRules.Bounds(polygons, out float west, out float south, out float east, out float north)) continue;
            shapes++;
            for (int i = 0; i < count; i++)
            {
                if (_defaultAdministrativeCities.ContainsKey(i)) continue;
                float lon = _frame.west + (i % WorldMapZones.Width * 8 + 4) * degrees;
                float lat = bottom + (i / WorldMapZones.Width * 8 + 4) * degrees;
                if (lon < west || lon > east || lat < south || lat > north) continue;
                if (!AdministrativeBoundaryRules.Contains(polygons, lon, lat)) continue;
                TileZone zone = WorldMapZones.Zone(i);
                if (zone?.centerTile == null || zone.tiles_with_ground < 16) continue;
                if (zone.city != null)
                {
                    // 手绘地块、已有城心优先于默认值。
                    if (existingCities.TryGetValue(zone.city, out PlannedCity existing)) _defaultAdministrativeCities[i] = existing;
                    continue;
                }
                PlannedCity reachable = NearestOf(cities, zone, i);
                PlannedCity nearest = reachable ?? NearestOf(cities, zone, i, false);
                if (nearest?.city?.data == null) continue;
                _defaultAdministrativeCities[i] = nearest;
                if (reachable != null && WorldMapZones.SettledLand(i))
                {
                    nearest.city.addZone(zone);
                    if (zone.city == nearest.city) claimed++;
                }
            }
        }
        LogService.LogInfo($"[EmpireCraft][世界地图] 默认历史地块：{shapes} 份范围，{_defaultAdministrativeCities.Count} 块(城市辖地 {claimed} 块)");
        return claimed;
    }

    // 没有明确默认数据的区域沿用原有锚点挂接，默认历史范围在最后覆盖推算结果。
    private static readonly Dictionary<int, long> _wildAnchors = new();
    private const float WildSeatBudget = 24f;

    private static void AnchorWilderness()
    {
        _wildAnchors.Clear();
        AnchorPlan plan = PlanAnchors(_ => WildSeatBudget, WildSeatBudget);
        if (plan != null)
        {
            int[] owner = WorldMapZones.RootedPartition(plan.seeds, plan.roots, true);
            var stray = new List<int>();
            for (int i = 0; i < owner.Length; i++)
            {
                List<PlannedCity> cities = plan.CitiesOf(owner[i]);
                TileZone zone = WorldMapZones.Zone(i);
                if (cities == null || zone?.centerTile == null || zone.city != null && !WorldMapZones.Rough(i)) continue;
                PlannedCity nearest = NearestOf(cities, zone, i, false);
                if (nearest == null) stray.Add(i);
                else if (nearest.city?.data != null) _wildAnchors[zone.id] = nearest.city.data.id;
            }
            foreach (KeyValuePair<int, PlannedCity> pair in SameSide(plan, owner, stray, true))
                if (pair.Value.city?.data != null && WorldMapZones.Zone(pair.Key) is TileZone zone) _wildAnchors[zone.id] = pair.Value.city.data.id;
        }
        foreach (KeyValuePair<int, PlannedCity> pair in _defaultAdministrativeCities)
            if (pair.Value.city?.data != null && WorldMapZones.Zone(pair.Key) is TileZone zone)
                _wildAnchors[zone.id] = pair.Value.city.data.id;
        // 化外之地不挂州府
        foreach (int id in _frontier) _wildAnchors.Remove(id);
        LogService.LogInfo($"[EmpireCraft][世界地图] 无人区默认归属：{_wildAnchors.Count} 块");
    }

    private static void AddSeats(List<(int index, int label, float budget)> seeds, List<float[]> seats, int label, float budget)
    {
        if (seats == null) return;
        foreach (float[] seat in seats)
        {
            if (seat == null || seat.Length < 2) continue;
            // 范围外的锚点不要(IndexOf 会把它夹到地图边上)
            Vector2Int tile = EarthTerrain.TileOf(_frame, _size, seat[0], seat[1]);
            if (tile.x < 0 || tile.y < 0 || tile.x >= MapBox.width || tile.y >= MapBox.height) continue;
            seeds.Add((WorldMapZones.IndexOf(tile), label, budget));
        }
    }

    // 城属于这个国家的第几个行政区(都城与不在任何行政区的城为 -1)
    // 共用省界(近代剧本：中国现行省级区划、苏联 1983 年州一级，见 Tools/WorldMap/modern_administration_source.py；
    // 用户 2026-11-10"剧本地图的行政区划请严格遵照这个来"，问答定"省界为硬边界，省内按城分")：补空的城都并进各国之后，
    // 每一省(州)里的地只归这一省里的城(哪一国的都算)，省内照离哪座城近分；省里一座城都没有的不动；城心所在的那块不挪。
    // 港澳这样的小区划：城心那块留着，以前铺给它们的广东地块回到广东的城。随后按省设行政区(见 SharedDivisions)
    private static void ConformSharedBorders()
    {
        foreach (PlannedPolity polity in _polities) polity.autoDivisions.Clear();
        if (_era == null || _era.exact) return;
        List<WorldMapAdministrativeBoundary> areas = WorldMapAdministrativeBoundaries.Shared(_era);
        if (areas.Count == 0) return;
        _frame.Bounds(_size, out float bottom, out float degrees);
        var bounds = new List<(WorldMapAdministrativeBoundary area, float west, float south, float east, float north)>();
        foreach (WorldMapAdministrativeBoundary area in areas)
            if (AdministrativeBoundaryRules.Bounds(area.polygons, out float west, out float south, out float east, out float north))
                bounds.Add((area, west, south, east, north));
        var areaOf = new Dictionary<PlannedCity, WorldMapAdministrativeBoundary>();
        foreach (PlannedCity planned in _cities)
        {
            if (planned.city?.data == null || planned.city.isRekt() || planned.owner == null || planned.owner.tribe) continue;
            (float lon, float lat) = LonLatOf(planned, bottom, degrees);
            foreach ((WorldMapAdministrativeBoundary area, float west, float south, float east, float north) in bounds)
                if (lon >= west && lon <= east && lat >= south && lat <= north && AdministrativeBoundaryRules.Contains(area.polygons, lon, lat))
                {
                    areaOf[planned] = area;
                    break;
                }
        }
        int count = WorldMapZones.Width * WorldMapZones.Height, moved = 0;
        using (CityExpansionPatch.Manual())
            foreach ((WorldMapAdministrativeBoundary area, float west, float south, float east, float north) in bounds)
            {
                List<PlannedCity> inside = areaOf.Where(entry => entry.Value == area).Select(entry => entry.Key).ToList();
                if (inside.Count == 0) continue;
                var own = new HashSet<City>(inside.Select(city => city.city));
                for (int i = 0; i < count; i++)
                {
                    float lon = _frame.west + (i % WorldMapZones.Width * 8 + 4) * degrees;
                    float lat = bottom + (i / WorldMapZones.Width * 8 + 4) * degrees;
                    if (lon < west || lon > east || lat < south || lat > north || !AdministrativeBoundaryRules.Contains(area.polygons, lon, lat))
                        continue;
                    TileZone zone = WorldMapZones.Zone(i);
                    if (zone?.centerTile == null || zone.tiles_with_ground < 16) continue;
                    City holder = zone.city;
                    if (holder != null && (own.Contains(holder) || holder.getTile()?.zone == zone)) continue;
                    if (holder == null && !WorldMapZones.SettledLand(i)) continue;
                    PlannedCity target = NearestOf(inside, zone, i) ?? NearestOf(inside, zone, i, false);
                    if (target?.city == null) continue;
                    target.city.addZone(zone);
                    if (zone.city == target.city) moved++;
                }
            }
        int divisions = SharedDivisions(areaOf);
        World.world.zone_calculator?.setDrawnZonesDirty();
        LogService.LogInfo($"[EmpireCraft][世界地图] 共用省界：{bounds.Count} 块，{areaOf.Count} 城落在界内，地块归位 {moved} 块，按省设行政区 {divisions} 个");
    }

    // 收拢城的零碎地块(规则见 ScenarioFragments)：几道铺地工序都做完、立法理之前。照原图分地的剧本不动
    private static void MendFragments()
    {
        if (_era?.exact == true || WorldMapZones.Width <= 0) return;
        int w = WorldMapZones.Width, h = WorldMapZones.Height;
        var owner = new int[w * h];
        var cities = new List<City>();
        var index = new Dictionary<City, int>();
        for (int i = 0; i < owner.Length; i++)
        {
            TileZone zone = WorldMapZones.Zone(i);
            City city = zone?.city;
            if (city?.data == null || city.isRekt())
            {
                owner[i] = zone != null && zone.tiles_with_ground > 0 ? ScenarioFragments.Unowned : ScenarioFragments.Water;
                continue;
            }
            if (!index.TryGetValue(city, out int at))
            {
                index[city] = at = cities.Count;
                cities.Add(city);
            }
            owner[i] = at;
        }
        var planned = new Dictionary<City, PlannedCity>();
        foreach (PlannedCity city in _cities)
            if (city.city != null && !planned.ContainsKey(city.city)) planned[city.city] = city;
        int Seat(int at) => WorldMapZones.IndexOf(cities[at].getTile()?.zone);
        bool Locked(int i) => WorldMapZones.Zone(i) is TileZone zone && (_paintedZones.Contains(zone.id) || PaintedCityZones.Contains(zone.id));
        // 同国 100、同国同行政区再 50、同一地区(王国法理) 20：都压过挨着的边数
        int Bonus(int from, int to)
        {
            if (!planned.TryGetValue(cities[from], out PlannedCity a) || !planned.TryGetValue(cities[to], out PlannedCity b)) return 0;
            int score = a.region != null && a.region == b.region ? 20 : 0;
            if (a.owner == null || a.owner != b.owner) return score;
            return score + 100 + (DivisionOf(a.owner, a) == DivisionOf(b.owner, b) ? 50 : 0);
        }
        List<(int zone, int from)> changed = ScenarioFragments.Mend(owner, w, h, Seat, Locked, Bonus);
        if (changed.Count == 0) return;
        int given = 0, released = 0, refused = 0;
        using (CityExpansionPatch.Manual())
            foreach ((int i, int from) in changed)
            {
                TileZone zone = WorldMapZones.Zone(i);
                if (zone == null) continue;
                if (owner[i] >= 0)
                {
                    cities[owner[i]].addZone(zone);
                    if (zone.city == cities[owner[i]]) given++;
                    else if (refused++ < 5) LogService.LogInfo($"[EmpireCraft][世界地图] 收拢零碎地块 ({zone.x},{zone.y}) {zone.city?.GetCityName()} → {cities[owner[i]].GetCityName()} 没交出去");
                }
                else if (zone.city != null)
                {
                    zone.city.removeZone(zone);
                    if (zone.city == null) released++;
                }
            }
        World.world.zone_calculator?.setDrawnZonesDirty();
        LogService.LogInfo($"[EmpireCraft][世界地图] 收拢城的零碎地块：改动 {changed.Count} 块，并给邻城 {given} 块，放回无主 {released} 块，没交出去 {refused} 块");
    }

    // 城在哪儿(判它落在哪一省)：剧本城照经纬度(港澳的城心在图上挪到了旁边的陆地，也还算港澳)，补空的城照城心那格
    private static (float lon, float lat) LonLatOf(PlannedCity planned, float bottom, float degrees)
    {
        if (planned.data != null && (planned.data.lon != 0f || planned.data.lat != 0f)) return (planned.data.lon, planned.data.lat);
        Vector2Int tile = Seat(planned);
        return (_frame.west + (tile.x + 0.5f) * degrees, bottom + (tile.y + 0.5f) * degrees);
    }

    // 都城落在共用省界里的帝国(中华民国、伪满、苏联……)：都城那一省是京畿，别的有本国城的省(州)各设一个行政区，名称照省名
    // (江苏省、克拉斯诺亚尔斯克边疆区)；只按同一片(中国、苏联)的省界设，日本这类都城在界外的不设；剧本自己写了 divisions 的照剧本
    private static int SharedDivisions(Dictionary<PlannedCity, WorldMapAdministrativeBoundary> areaOf)
    {
        int made = 0;
        foreach (PlannedPolity polity in _polities)
        {
            if (polity.data == null || !polity.data.empire || polity.tribe || polity.kingdom?.data == null || polity.data.divisions?.Count > 0) continue;
            PlannedCity seat = polity.cities.FirstOrDefault(city => city.city != null && city.city == polity.kingdom.capital) ?? polity.capital;
            if (seat == null || !areaOf.TryGetValue(seat, out WorldMapAdministrativeBoundary home)) continue;
            foreach (IGrouping<WorldMapAdministrativeBoundary, PlannedCity> group in polity.cities
                         .Where(city => areaOf.TryGetValue(city, out WorldMapAdministrativeBoundary area) && area != home && area.realm == home.realm)
                         .GroupBy(city => areaOf[city]))
            {
                polity.autoDivisions.Add(new WorldMapDivision
                {
                    name = group.Key.division, cities = group.Select(city => city.data.id).ToList(), boundary = group.Key.polygons
                });
                made++;
            }
        }
        return made;
    }

    #region 法理范围

    // 剧本刷的、州府锚点分的地块：归属是剧本定好的，对照法理范围时不改国家
    private static readonly HashSet<int> _paintedZones = new(), _anchoredZones = new();
    // 剧本自带法理(WorldMapEra.titles)写到的城原来所在的地区：那一带照剧本自己的法理，不对照范围
    private static readonly HashSet<string> _eraTitled = new();

    // 整份另写城与地区的剧本(编辑器改过地区归属的)、照原图分地的不对照
    private static bool UsesTitleAreas => _era != null && !_era.exact && !_era.OwnWorld && !EarthTerrain.Imported;

    private static void MarkTitledRegions(WorldMapEra era)
    {
        _eraTitled.Clear();
        if (era?.titles is not { Count: > 0 }) return;
        var titled = new HashSet<string>(era.titles.Where(title => title?.cities != null).SelectMany(title => title.cities));
        foreach (WorldMapCity city in WorldMapData.Cities)
            if (titled.Contains(city.id)) _eraTitled.Add(city.region);
    }

    // 剧本城近旁(城心两块以内)：不因法理范围划给别国，免得小国(纳瓦拉、的黎波里)只剩城心一块
    private const int SeatGuard = 2;

    private static bool NearSeat(PlannedCity city, int index)
    {
        Vector2Int seat = Seat(city);
        return Mathf.Max(Mathf.Abs(seat.x / 8 - index % WorldMapZones.Width), Mathf.Abs(seat.y / 8 - index / WorldMapZones.Width)) <= SeatGuard;
    }

    private static string AreaAt(int index)
    {
        string region = DrawnAreaAt(index);
        return region == null || _eraTitled.Contains(region) ? null : region;
    }

    // 这块地落在哪个画了的法理范围里(这一时代另立法理的地区也算)；范围之外为 null
    private static string DrawnAreaAt(int index)
    {
        if (!UsesTitleAreas || index < 0 || _frame == null) return null;
        _frame.Bounds(_size, out float bottom, out float degrees);
        return WorldMapTitleAreas.Zone(_frame.west + (index % WorldMapZones.Width * 8 + 4) * degrees,
            bottom + (index / WorldMapZones.Width * 8 + 4) * degrees, degrees * 8f);
    }

    private static WorldMapRegion AreaRegion(int index) => AreaAt(index) is string id ? WorldMapData.Region(id) : null;

    // 法理范围里大半没人领、一座城也没有的地区(1624 年以前的台湾……)补一座城，免得整块并给海对岸、山那边的法理
    private const int MinAreaZones = 4;

    private static void AddEmptyAreas(List<int> gaps, List<PlannedCity> anchors, Func<int, bool> site)
    {
        if (!UsesTitleAreas) return;
        var taken = new HashSet<string>(_cities.Select(city => city.region?.id).Where(id => id != null));
        foreach (int index in gaps) if (AreaAt(index) is string id) taken.Add(id);
        var lands = new Dictionary<string, List<int>>();
        for (int i = 0; i < WorldMapZones.Width * WorldMapZones.Height; i++)
            if (WorldMapZones.SettledLand(i) && AreaAt(i) is string id && !taken.Contains(id))
                (lands.TryGetValue(id, out List<int> list) ? list : lands[id] = new List<int>()).Add(i);
        var added = new List<string>();
        int[] walk = WorldMapZones.NearestOf(anchors.Select(city => WorldMapZones.IndexOf(city.tile)).ToList(), true);
        foreach (KeyValuePair<string, List<int>> pair in lands)
        {
            // 陆上哪座剧本城都走不到的(海岛)，被隔海铺过去也照补；陆上连着的，大半有主就随那些城
            bool island = pair.Value.All(i => walk[i] < 0);
            if (!island && pair.Value.Count < MinAreaZones || !island && pair.Value.Count(i => WorldMapZones.Zone(i)?.city != null) * 2 > pair.Value.Count ||
                pair.Value.Any(i => _tribeArea.Contains(i))) continue;
            List<int> sites = pair.Value.Where(i => WorldMapZones.Zone(i)?.city == null && site(i)).ToList();
            if (sites.Count == 0) continue;
            // 雨林、山地一类补空本不落城的地方，这里放行(见 BuildPolity 的落位)
            _fillerSites.UnionWith(sites);
            float x = (float)pair.Value.Average(i => i % WorldMapZones.Width), y = (float)pair.Value.Average(i => i / WorldMapZones.Width);
            gaps.Add(sites.OrderBy(i => (i % WorldMapZones.Width - x) * (i % WorldMapZones.Width - x) +
                                        (i / WorldMapZones.Width - y) * (i / WorldMapZones.Width - y)).First());
            added.Add(pair.Key);
        }
        if (added.Count > 0) LogService.LogInfo($"[EmpireCraft][世界地图] 没有城的法理范围补城：{string.Join("、", added)}");
    }

    // 法理范围各时代一套，不照当时的省改(用户 2026-12-13 "只需要一套法理就可以模拟整个历史时代")：
    // 省由几块法理拼，开局的省记进法理亲疏(见 TitleAffinitySystem.SeedProvinces)，以后改划照它
    // 各块地对照法理范围归位：范围里有城的地区，地块归这个地区的城——本国在这里有城的归本国最近的那座，没有的归这个地区里最近的；
    // 剧本刷的、历史行政范围、州府锚点分的地块只在本国的城之间换。城心那块不动，长城那一侧的城不领这一侧的地，高原外缘那一侧的排在后面。
    // 无人区的默认归属也照范围挂(见 _wildAnchors)。一座城都没有的地区照旧
    private static void AlignTitleAreas()
    {
        if (!UsesTitleAreas) return;
        var byRegion = _cities.Where(city => city.city?.data != null && !city.city.isRekt() && city.owner != null)
            .GroupBy(city => city.region.id).ToDictionary(group => group.Key, group => group.ToList());
        var planned = new Dictionary<City, PlannedCity>();
        foreach (PlannedCity city in byRegion.Values.SelectMany(list => list)) planned[city.city] = city;
        var reaches = new Dictionary<(string, PlannedPolity), (List<PlannedCity> cities, int[] near)>();
        PlannedCity Pick(string region, PlannedPolity polity, int index, bool land)
        {
            if (!reaches.TryGetValue((region, polity), out var entry))
            {
                // 归别国时，先给剧本写明据有这个地区的国家(漠南归契丹，不归在边上设府的唐)
                List<PlannedCity> claimants = byRegion[region].Where(city => city.owner.data?.regions?.Contains(region) == true).ToList();
                entry.cities = polity == null ? claimants.Count > 0 ? claimants : byRegion[region] : byRegion[region].Where(city => city.owner == polity).ToList();
                entry.near = entry.cities.Count == 0 ? null
                    : WorldMapZones.NearestOf(entry.cities.Select(city => WorldMapZones.IndexOf(Seat(city))).ToList(), true);
                reaches[(region, polity)] = entry;
            }
            if (entry.near == null) return null;
            if (land && entry.near[index] >= 0 && !WorldMapZones.Behind(Seat(entry.cities[entry.near[index]]), index)) return entry.cities[entry.near[index]];
            var at = new Vector2Int(index % WorldMapZones.Width * 8 + 4, index / WorldMapZones.Width * 8 + 4);
            // 先取高原外缘、边墙这一侧的；都在那一侧的(漠南诸城多在高原坡下)只避开边墙：法理照史实，不按外缘切(见 PlateauSides)
            return entry.cities.Where(city => !WorldMapZones.Behind(Seat(city), index)).OrderBy(city => (Seat(city) - at).sqrMagnitude).FirstOrDefault() ??
                   entry.cities.Where(city => !WorldMapZones.Walled(Seat(city), index)).OrderBy(city => (Seat(city) - at).sqrMagnitude).FirstOrDefault() ??
                   // 都在墙那侧：只有国都就在这个地区的国家(契丹之于漠南)跨得过去
                   entry.cities.Where(city => city.owner.capital?.region == city.region && city.owner.data?.empire == false)
                       .OrderBy(city => (Seat(city) - at).sqrMagnitude).FirstOrDefault();
        }
        int count = WorldMapZones.Width * WorldMapZones.Height, inside = 0, moved = 0, wild = 0;
        using (CityExpansionPatch.Manual())
            for (int i = 0; i < count; i++)
            {
                TileZone zone = WorldMapZones.Zone(i);
                if (zone?.centerTile == null || zone.tiles_with_ground < 6 || AreaAt(i) is not string region || !byRegion.ContainsKey(region)) continue;
                inside++;
                City holder = zone.city;
                PlannedCity current = holder != null && planned.TryGetValue(holder, out PlannedCity found) ? found : null;
                bool settled = _paintedZones.Contains(zone.id) || _anchoredZones.Contains(zone.id) || _defaultAdministrativeCities.ContainsKey(i);
                // 部落圈、城心那块不动
                bool seat = holder != null && holder.getTile()?.zone == zone;
                if (!seat && current?.region?.id != region && !(current?.owner?.tribe == true) && (holder != null || WorldMapZones.SettledLand(i)))
                {
                    PlannedCity target = current?.owner == null ? null : Pick(region, current.owner, i, true);
                    if (target == null && !settled && !(current is { random: false } && NearSeat(current, i))) target = Pick(region, null, i, true);
                    if (target?.city != null && target.city != holder)
                    {
                        target.city.addZone(zone);
                        if (zone.city == target.city) moved++;
                    }
                }
                if (zone.city != null && !WorldMapZones.Rough(i)) continue;
                // 无人区：原来的默认归属(州府锚点、历史范围)是哪国的，还跟那国在这个地区的城
                City anchored = _wildAnchors.TryGetValue(zone.id, out long id) ? World.world.cities.get(id) : null;
                PlannedCity before = anchored != null && planned.TryGetValue(anchored, out PlannedCity known) ? known : null;
                if (before?.region?.id == region) continue;
                PlannedCity wildTarget = before?.owner == null ? null : Pick(region, before.owner, i, false);
                if (wildTarget == null && (before == null || !_defaultAdministrativeCities.ContainsKey(i))) wildTarget = Pick(region, null, i, false);
                if (wildTarget?.city?.data == null) continue;
                _wildAnchors[zone.id] = wildTarget.city.data.id;
                wild++;
            }
        World.world.zone_calculator?.setDrawnZonesDirty();
        LogService.LogInfo($"[EmpireCraft][世界地图] 对照法理范围：{inside} 块，归位 {moved} 块，无人区改挂 {wild} 块");
    }

    #endregion

    private static int DivisionOf(PlannedPolity polity, PlannedCity city)
    {
        List<WorldMapDivision> divisions = polity?.data?.divisions;
        if (divisions == null || city?.data == null || polity.capital == city) return -1;
        if (city.IsSeat) return city.seatDivision;
        for (int d = 0; d < divisions.Count; d++)
            if (divisions[d].cities?.Contains(city.data.id) == true) return d;
        return -1;
    }

    #region 王国法理与帝国法理

    private static readonly Dictionary<string, KingdomTitle> _titleByRegion = new();
    private static readonly List<(string region, KingdomTitle title)> _ownTitles = new();

    // 都城不是地区法理首府的剧本国家(神罗里的巴伐利亚、萨克森，意大利的萨伏依、热那亚……)：没有法理就按都城城名起国号
    // (慕尼黑国、德累斯顿国)。以都城连同本国在这个地区的城另立一块王国法理、叫国名，这些城兼属原地区的法理(争议法理)
    private static void OwnTitles()
    {
        _ownTitles.Clear();
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data != null && !polity.data.empire && polity.kingdom != null &&
                                                                  polity.capital?.city != null && !polity.capital.city.isRekt()))
        {
            if (polity.kingdom.GetMainTitle() != null || IsFanzhen(polity)) continue;
            City capital = polity.capital.city;
            KingdomTitle regional = _titleByRegion.TryGetValue(polity.capital.region.id, out KingdomTitle found) ? found : null;
            KingdomTitle own = ModClass.KINGDOM_TITLE_MANAGER.newKingdomTitle(capital);
            if (own == null) continue;
            foreach (PlannedCity city in polity.cities.Where(city => city != polity.capital && city.city != null &&
                                                                     city.region == polity.capital.region))
                own.addCity(city.city);
            own.data.name = polity.name;
            own.data.province_name = polity.capital.region.Name;
            if (CultureService.IsValidCulture(polity.culture)) CultureService.SetTitleCulture(own, polity.culture, true, false);
            if (polity.kingdom.HasRulerPerson())
            {
                // 头衔按人记(见 TitleHolders)：君主没有实体也记到他名下
                TitleHolders.Grant(polity.kingdom.RulerPerson(), own);
                polity.kingdom.SetMainTitle(own);
            }
            if (regional != null && !regional.isRekt())
                foreach (City city in own.getCities().ToList())
                    DeJureShareSystem.ShareTitle(city, regional, true);
            _ownTitles.Add((polity.capital.region.id, own));
        }
    }
    private static readonly Dictionary<string, EmpireCore> _coreById = new();
    private static readonly Dictionary<string, EmpireCore> _coreByRegion = new();
    private static readonly List<(WorldMapCore data, EmpireCore core)> _cores = new();

    // 一地区一王国法理：法理名是国名(华夏单字，如关中=雍、巴蜀=蜀)，地区名记作省份名；首府取地区内的都城(没有就取最大的城)，
    // 归首府所在国的君主。之后城的兼属(历史上两属的城另算进邻区法理)、帝国法理(时代文件另写的优先，其余用通用的)、
    // 法理兼收(争议法理)
    // 剧本自带的王国法理(WorldMapEra.titles；1937 照玩家的帝盒法理地图，用户 2026-11-10"主要是法理划分")：
    // 写明本属的城改归这一块(地区换成这块法理，名照法理名、省份名照它的 zh)；没写明的城(补空并进来的、剧本新加的)，
    // 原来所在的地区有城改归了别处的，跟走同一原地区里最近的那座的法理；兼属的城立完法理后挂上(_eraShares)
    private static readonly HashSet<string> _eraTitleIds = new();
    private static readonly List<(string city, string title)> _eraShares = new();

    private static void ApplyEraTitles()
    {
        _eraTitleIds.Clear();
        _eraShares.Clear();
        if (_era?.titles == null || _era.titles.Count == 0) return;
        var regionOf = new Dictionary<string, WorldMapRegion>();
        foreach (WorldMapTitle data in _era.titles)
        {
            if (string.IsNullOrEmpty(data?.id) || data.cities == null || data.cities.Count == 0) continue;
            var region = new WorldMapRegion
            {
                id = data.id, zh = data.zh, tw = data.tw, en = data.en, es = data.es, ko = data.ko, title = data.title, capital = data.capital
            };
            _eraTitleIds.Add(data.id);
            foreach (string id in data.cities) regionOf.TryAdd(id, region);
            foreach (string id in data.share ?? new List<string>()) _eraShares.Add((id, data.id));
        }
        List<PlannedCity> live = _cities.Where(city => city.city != null && !city.city.isRekt() && city.data != null).ToList();
        var moved = new Dictionary<string, List<PlannedCity>>();
        foreach (PlannedCity planned in live)
        {
            if (!regionOf.TryGetValue(planned.data.id, out WorldMapRegion region)) continue;
            string original = planned.region?.id ?? planned.data.region ?? "";
            if (string.IsNullOrEmpty(region.culture)) region.culture = planned.region?.culture ?? planned.culture;
            if (!moved.TryGetValue(original, out List<PlannedCity> list)) moved[original] = list = new List<PlannedCity>();
            list.Add(planned);
            planned.region = region;
        }
        int followed = 0;
        foreach (PlannedCity planned in live)
        {
            if (regionOf.ContainsKey(planned.data.id) || planned.region == null || !moved.TryGetValue(planned.region.id, out List<PlannedCity> list)) continue;
            planned.region = list.OrderBy(city => (city.tile - planned.tile).sqrMagnitude).First().region;
            followed++;
        }
        LogService.LogInfo($"[EmpireCraft][世界地图] 剧本自带法理：{_eraTitleIds.Count} 块，写明 {moved.Values.Sum(list => list.Count)} 城，跟走 {followed} 城，兼属 {_eraShares.Count} 处");
    }

    // 独立的教廷之国的都城(与 PapacySystem.SeatPapalStates 立成教宗国的是同一国)
    private static bool IsPapalSee(PlannedCity city) =>
        city.data != null && string.IsNullOrEmpty(city.owner?.data?.overlord) &&
        WorldMapReligion.IsPapalSeat(city.data.id, city.data.region, city.owner?.data?.faith, _era.year);

    private static void BuildTitles()
    {
        _titleByRegion.Clear();
        _coreById.Clear();
        _coreByRegion.Clear();
        _cores.Clear();
        if (ModClass.KINGDOM_TITLE_MANAGER == null) return;
        ApplyEraTitles();
        foreach (IGrouping<string, PlannedCity> group in _cities.Where(city => city.city != null && !city.city.isRekt())
                     .GroupBy(city => city.region.id))
        {
            try
            {
                // 法理首都：剧本定了的(剧本编辑器)，再是地区里的国都，再是最大的城
                string chosen = group.First().region.capital;
                // 别国在这个地区的城更多的小国，都城不当地区法理的首府(安条克不代表整个叙利亚)，它另立自己的法理(见 OwnTitles)
                List<PlannedCity> written = group.Where(city => !city.random).ToList();
                // 教廷也另立：教宗国是教会之国的名号，不是一块地的名，拿它当地区法理名，封在佛罗伦萨的也叫教宗国
                bool Corner(PlannedCity city) => city.owner?.data != null && !city.owner.data.empire && city.owner.capital == city &&
                                                 (IsPapalSee(city) || written.Where(other => other.owner != null).GroupBy(other => other.owner)
                                                     .Any(other => other.Count() > written.Count(own => own.owner == city.owner)));
                PlannedCity seat = (string.IsNullOrEmpty(chosen) ? null : group.FirstOrDefault(city => city.data.id == chosen)) ??
                                   written.Where(city => city.owner?.capital == city && !Corner(city)).OrderBy(city => city.rank).FirstOrDefault() ??
                                   group.OrderBy(city => city.random ? 2 : Corner(city) ? 1 : 0).ThenBy(city => city.rank).First();
                KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.newKingdomTitle(seat.city);
                if (title == null) continue;
                foreach (PlannedCity city in group.Where(city => city != seat)) title.addCity(city.city);
                // 剧本国家(不是帝国)以都城所在地区的王国法理为主法理时，法理叫国名(东吁、阿瑜陀耶、朝鲜……)：
                // 国名照主法理定(见 EmpireCraftKingdomBehCheckKingdomType)，不然显示成地区法理名(骠国、堕罗钵底、辰韩)
                // 藩镇不算：它不是一国，地区法理照旧叫地区法理名(河北叫赵，不叫魏博)
                PlannedPolity realm = seat.owner;
                // 剧本自带的王国法理照它的名(陕、晋……)，不改叫都城在那儿的剧本国名(太原绥靖公署)
                title.data.name = realm?.data != null && !realm.data.empire && realm.capital == seat && !IsFanzhen(realm) &&
                                  !_eraTitleIds.Contains(seat.region.id)
                    ? realm.name
                    : seat.region.TitleIn(_era.year);
                title.data.province_name = seat.region.Name;
                title.data.caste_outer = seat.region.caste_outer;
                if (CultureService.IsValidCulture(seat.culture)) CultureService.SetTitleCulture(title, seat.culture, true, false);
                CultureNames.Seed(title, seat.region.culture, seat.region.TitleIn(_era.year), WorldMapData.CultureNamesIn(seat.region.names, _era.year),
                    keep: title.data.name != seat.region.TitleIn(_era.year));
                Kingdom kingdom = seat.city.kingdom;
                if (kingdom != null && kingdom.HasRulerPerson())
                {
                    TitleHolders.Grant(kingdom.RulerPerson(), title);
                    if (kingdom.capital != null && group.Any(city => city.city == kingdom.capital)) kingdom.SetMainTitle(title);
                }
                _titleByRegion[group.Key] = title;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] 地区 {group.Key} 立法理失败: {exception.Message}");
            }
        }
        foreach (PlannedCity planned in _cities.Where(city => city.city != null && city.data.share.Count > 0))
            foreach (string region in planned.data.share)
                if (_titleByRegion.TryGetValue(region, out KingdomTitle shared))
                    Guard($"城 {planned.name} 兼属 {region}", () => DeJureShareSystem.ShareTitle(planned.city, shared, true));
        // 剧本自带法理的兼属(甘兼河西、川兼汉中、冀兼冀南……)
        foreach ((string cityId, string titleId) in _eraShares)
        {
            PlannedCity planned = _cities.FirstOrDefault(city => city.data?.id == cityId && city.city != null && !city.city.isRekt());
            if (planned != null && _titleByRegion.TryGetValue(titleId, out KingdomTitle shared) && planned.city.GetTitle() != shared)
                Guard($"城 {planned.name} 兼属 {titleId}", () => DeJureShareSystem.ShareTitle(planned.city, shared, true));
        }
        Guard("封国法理", OwnTitles);

        var taken = new HashSet<string>();
        foreach (WorldMapCore data in _era.cores.Concat(WorldMapData.Cores))
        {
            List<string> regions = data.regions.Where(id => !taken.Contains(id) && _titleByRegion.ContainsKey(id)).ToList();
            if (regions.Count == 0) continue;
            try
            {
                List<KingdomTitle> titles = regions.Select(id => _titleByRegion[id]).ToList();
                List<PlannedCity> members = _cities.Where(city => city.city != null && regions.Contains(city.region.id)).ToList();
                // 首府可以在兼收的地区里(蜀都西安，楚、越都南京：割据一方的称了帝，据有古都就迁过去)；
                // 这时打头的王国法理仍是本地的(写在最前的那个地区)，国号、名色认它(见 EmpireCoreManager.GetHomeCity)
                PlannedCity shared = members.Any(city => city.data.id == data.capital) ? null : _cities.FirstOrDefault(city =>
                    city.city != null && !city.city.isRekt() && city.data.id == data.capital && data.share.Contains(city.region.id));
                PlannedCity seat = members.FirstOrDefault(city => city.data.id == data.capital) ??
                                   members.Where(city => shared == null || city.region.id == regions[0]).OrderBy(city => city.rank).FirstOrDefault();
                KingdomTitle first = seat != null && _titleByRegion.TryGetValue(seat.region.id, out KingdomTitle own) ? own : titles[0];
                EmpireCore core = EmpireCoreManager.CreateCoreFromTitle(first);
                if (core == null) continue;
                foreach (KingdomTitle title in titles.Where(title => title != first)) EmpireCoreManager.AddTitleToCore(core, title);
                core.name = data.NameIn(_era.year);
                if (data.sub is int tier)
                {
                    core.sub_tianxia_name = core.name;
                    core.sub_tianxia_tier = tier;
                }
                // 帝国法理的文化取本时代辖下城的主流文化(同一块地，罗马时代的西班牙是罗马文化，十字军时代南边是阿拉伯)，天下按它归属
                string culture = members.GroupBy(city => city.culture).OrderByDescending(g => g.Count()).Select(g => g.Key)
                    .FirstOrDefault(CultureService.IsValidCulture) ?? data.culture;
                if (CultureService.IsValidCulture(culture)) core.default_culture = culture;
                CultureNames.Seed(core, data.culture, data.NameIn(_era.year), WorldMapData.CultureNamesIn(data.names, _era.year));
                if ((shared ?? seat)?.city is City capital) core.SetCoreCapital(capital);
                // 还没有哪朝坐过：称帝建国的随后照实际都城改(见 AnchorCapital)
                core.capital_unseated = true;
                _coreById[data.id] = core;
                _cores.Add((data, core));
                foreach (string region in regions)
                {
                    taken.Add(region);
                    _coreByRegion[region] = core;
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] 帝国法理 {data.id} 失败: {exception.Message}");
            }
        }
        // 补空小国的王国法理归最近的剧本地区的帝国法理(西伯利亚归蒙古、非洲腹地归苏丹、僧祇……)，天下也就跟着那边：
        // 以前一个也不归，天下图层上整片是"游牧(未立核心)""埃及(未立核心)"
        // 按走得到的最近(地形代价、不过边墙：长城外的归草原那边的帝国法理)，走不到的按直线
        var anchors = _cities.Where(city => !city.random && city.city != null && _coreByRegion.ContainsKey(city.region.id)).ToList();
        int[] reach = anchors.Count == 0 ? new int[0] : WorldMapZones.NearestOf(anchors.Select(city => WorldMapZones.IndexOf(city.tile)).ToList());
        foreach (IGrouping<string, PlannedCity> filler in _cities.Where(city => city.random && city.city != null).GroupBy(city => city.region.id))
        {
            // 补空的城落在剧本地区里的，那块法理已经随地区入了帝国法理
            if (_coreByRegion.ContainsKey(filler.Key)) continue;
            if (!_titleByRegion.TryGetValue(filler.Key, out KingdomTitle title) || anchors.Count == 0) continue;
            Vector2Int at = filler.First().tile;
            int index = WorldMapZones.IndexOf(at);
            PlannedCity nearest = index >= 0 && index < reach.Length && reach[index] >= 0
                ? anchors[reach[index]]
                : anchors.OrderBy(city => (city.tile - at).sqrMagnitude).First();
            if ((nearest.tile - at).magnitude > FillerCoreTiles) continue;
            EmpireCore near = _coreByRegion[nearest.region.id];
            Guard($"补空法理 {title.data.name} 入帝国法理", () => EmpireCoreManager.AddTitleToCore(near, title));
        }
        // 封国自立的法理也归所在地区的帝国法理
        foreach ((string region, KingdomTitle title) in _ownTitles)
            if (_coreByRegion.TryGetValue(region, out EmpireCore owner))
                Guard($"封国法理 {title.data.name} 入帝国法理", () => EmpireCoreManager.AddTitleToCore(owner, title));
        // 争议法理：帝国法理兼收邻区的王国法理(漢兼收雍、秦兼收梁与蜀、德意志兼收伦巴第……)
        foreach ((WorldMapCore data, EmpireCore core) in _cores)
            foreach (string region in data.share)
                if (_titleByRegion.TryGetValue(region, out KingdomTitle title) &&
                    (!_coreByRegion.TryGetValue(region, out EmpireCore owner) || owner != core))
                    Guard($"{data.id} 兼收 {region}", () => DeJureShareSystem.ShareCore(title, core, true));
    }

    // 补空小国离最近的剧本城多远以内才归那边的帝国法理(格)
    private const float FillerCoreTiles = 420f;

    // 这一时代的长城、边墙(格坐标的折线；也给旧档补算，见 WorldMapWilderness.ScenarioWalls)
    internal static List<List<Vector2>> WallLines(WorldMapEra era, WorldMapFrame frame, Vector2Int size)
    {
        var lines = new List<List<Vector2>>();
        foreach (WorldMapWall wall in era?.walls ?? new List<WorldMapWall>())
        {
            List<Vector2> line = (wall?.pts ?? new List<float[]>()).Where(point => point != null && point.Length >= 2)
                .Select(point => (Vector2)EarthTerrain.TileOf(frame, size, point[0], point[1])).ToList();
            if (line.Count >= 2) lines.Add(line);
        }
        return lines;
    }

    private static void Guard(string what, Func<bool> action) => Guard(what, () => { action(); });

    private static void Guard(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][世界地图] {what} 失败: {exception}");
        }
    }

    #endregion

    #region 称帝、附庸、周室

    private static void BuildEmpires()
    {
        // 建国时的城还没进各国城表：立八旗要数开局手里的城(以前清立八旗时"0 城"，一座旗下旧地都没记上)
        RefreshCityLists();
        var byId = _polities.Where(polity => polity.data != null).ToDictionary(polity => polity.data.id, polity => polity);
        // 不称帝的剧本国家也照 modern 定政体(君主国记为剧本君主国、国号锁定)，称帝的在下面称帝前后做
        foreach (PlannedPolity polity in byId.Values.Where(polity => !polity.data.empire && polity.data.modern != null &&
                                                                     polity.kingdom?.data != null && !polity.kingdom.isRekt()))
            Guard($"{polity.name} 政体", () =>
            {
                ScenarioModernPolitics.BeforeEmpire(polity.kingdom, polity.data);
                ScenarioModernPolitics.AfterEmpire(polity.kingdom, null, polity.data, polity.name);
            });
        foreach (PlannedPolity polity in byId.Values.Where(polity => polity.data.empire))
        {
            if (polity.kingdom == null || polity.kingdom.isRekt() || ModClass.EMPIRE_MANAGER == null) continue;
            try
            {
                // 近代：剧本写了共和的先改现代政体，写了君主国、立宪的记为剧本君主国(见 ScenarioModernPolitics)
                ScenarioModernPolitics.BeforeEmpire(polity.kingdom, polity.data);
                // 挂都城所在的帝国法理(蜀汉挂蜀、孙吴挂吴、宋挂吴、明挂吴)；时代文件点名的优先
                if (!_coreById.TryGetValue(polity.data.core ?? "", out EmpireCore core) && polity.capital != null)
                    _coreByRegion.TryGetValue(polity.capital.region.id, out core);
                Empire.ScriptedFoundingName = polity.name;
                // 神圣罗马开局即称帝(得普世之名在载入之后，见 Hallow)：建国就按帝国写
                if (polity.data.holy) polity.kingdom.GetOrCreate().west_destined_emperor = true;
                try { polity.empire = ModClass.EMPIRE_MANAGER.NewEmpire(polity.kingdom, false, true, false, null, true, core); }
                finally { Empire.ScriptedFoundingName = null; }
                if (polity.empire == null) continue;
                // 美号(明)：加"大"前缀，国号不当帝国法理名；别的是剧本定下的国号(帝国界面标"剧本所定")
                polity.empire.data.name_source = polity.data.grand ? RealmNamingSystem.SourceGrandName : RealmNamingSystem.SourceScenario;
                if (polity.data.grand) polity.empire.data.directPre = RealmNamingSystem.GrandPrefix;
                polity.empire.SetEmpireName(polity.name);
                polity.kingdom.SetKingdomName(polity.name);
                if (polity.data.banner) BannerSystem.Establish(polity.kingdom, polity.empire);
                else if (CultureService.IsValidCulture(polity.data.court))
                    CompositeEmpireService.EstablishCourt(polity.empire, CultureService.GetRealmCulture(polity.kingdom), polity.data.court);
                // 共和国开局即已制宪、立宪国立宪、国号锁定
                ScenarioModernPolitics.AfterEmpire(polity.kingdom, polity.empire, polity.data, polity.name);
                // 元首的实际职位(委员长、总书记、元首、国王……)，记下定下时是不是共和国(见 RepublicSystem.CustomHeadTitle)
                if (!string.IsNullOrWhiteSpace(polity.data.title) && polity.empire?.data != null)
                {
                    polity.empire.data.head_title = polity.data.title;
                    polity.empire.data.head_title_republic = RepublicSystem.IsRepublic(polity.empire);
                    if (polity.empire.data.currentHistory is { is_republic: true } term)
                        term.office_title = RepublicSystem.GetHeadOfStateTitle(polity.empire);
                }
                // 君主称谓样式(奥斯曼称帝国、苏丹)：国号后缀按样式重取(见 DynastyNaming.TitleStyle)
                if (!string.IsNullOrWhiteSpace(polity.data.style) && polity.empire?.data != null)
                {
                    polity.empire.data.title_style = polity.data.style.Trim().ToLowerInvariant();
                    polity.empire.data.empire_type_key = "";
                }
                AnchorCapital(polity);
                // 华夏年号：开局即是年号的第几年(一年 60 秒)
                if (!string.IsNullOrEmpty(polity.data.eraName))
                {
                    polity.empire.data.has_year_name = true;
                    polity.empire.data.year_name = WorldMapData.PickParts(polity.data.eraName);
                    polity.empire.data.newEmperor_timestamp = World.world.getCurWorldTime() - Mathf.Max(0, polity.data.eraYear - 1) * 60d;
                    // 称帝那一刻就开了这位君主的在位记录，记的是随手起的年号：崇祯帝驾崩后帝王表上写着"建福"，
                    // 起头几条记事写成"由检 1年"。照剧本年号改过来
                    EmpireCraftHistory reign = polity.empire.data.currentHistory;
                    if (reign != null)
                    {
                        reign.year_name = polity.empire.data.year_name;
                        string time = polity.empire.GetYearNameWithTime();
                        foreach (HistoryDescription line in reign.descriptions ?? new List<HistoryDescription>())
                            if (line != null) line.time = time;
                    }
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] {polity.name} 称帝失败: {exception.Message}");
            }
        }
        foreach (PlannedPolity polity in byId.Values.Where(polity => !string.IsNullOrEmpty(polity.data.overlord)))
        {
            if (polity.kingdom == null || polity.kingdom.isRekt() || !byId.TryGetValue(polity.data.overlord, out PlannedPolity lord) ||
                lord.empire == null || lord.empire.isRekt()) continue;
            try
            {
                lord.empire.join(polity.kingdom, true, true);
                polity.kingdom.SetKingdomName(polity.name);
                if (IsFanzhen(polity)) MakeFanzhen(polity, lord);
                // 现代国家底下的地方实力派(民国的晋绥、桂系)：留兵、留财政、留名号(见 ScenarioModernPolitics)
                else if (polity.data.autonomy && lord.kingdom.GetRegime()?.type is RegimeType.Modern or RegimeType.Republic)
                    ScenarioModernPolitics.MakeWarlordMember(polity.kingdom, polity.data, polity.name);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] {polity.name} 入 {lord.name} 失败: {exception.Message}");
            }
        }
        // 周室开局在西周、春秋：西周从开局起算开国保护期(王室强盛，诸侯不得擅自开战)；春秋诸侯仍在帝国里互相征伐，
        // 剧本点名的霸主主盟、点名的大国已僭越称王
        foreach (PlannedPolity royal in byId.Values.Where(polity => polity.data.zhou is "western" or "spring" && polity.empire != null))
        {
            try
            {
                if (!ZhouEraSystem.Applies(royal.empire)) continue;
                ZhouEraState state = ZhouEraSystem.State(royal.empire);
                state.era = ZhouEraSystem.WesternZhou;
                state.era_since = World.world.getCurWorldTime();
                if (royal.data.zhou != "spring") continue;
                List<PlannedPolity> lords = byId.Values
                    .Where(polity => polity.data.overlord == royal.data.id && polity.kingdom != null && !polity.kingdom.isRekt()).ToList();
                ZhouEraSystem.EnterSpring(royal.empire, state, lords.FirstOrDefault(polity => polity.data.hegemon && !polity.data.king)?.kingdom);
                foreach (PlannedPolity vassal in lords.Where(polity => polity.data.king))
                {
                    ZhouEraSystem.ProclaimKing(royal.empire, state, vassal.kingdom, false);
                    vassal.kingdom.SetKingdomName(vassal.name);
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] 周室开局定阶段失败: {exception.Message}");
            }
        }
        // 周室：诸侯先入宗法分封的周室，再把阶段推到战国(诸侯脱离、自行其是)，七国称王
        foreach (PlannedPolity royal in byId.Values.Where(polity => polity.data.zhou == "warring" && polity.empire != null))
        {
            try
            {
                if (!ZhouEraSystem.Applies(royal.empire)) continue;
                ZhouEraState state = ZhouEraSystem.State(royal.empire);
                state.era = ZhouEraSystem.Spring;
                ZhouEraSystem.EnterWarring(royal.empire, state);
                foreach (PlannedPolity vassal in byId.Values.Where(polity => polity.data.overlord == royal.data.id && polity.data.king))
                {
                    if (vassal.kingdom == null || vassal.kingdom.isRekt()) continue;
                    ZhouEraSystem.ProclaimKing(royal.empire, state, vassal.kingdom, false);
                    vassal.kingdom.SetKingdomName(vassal.name);
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] 周室入战国失败: {exception.Message}");
            }
        }
    }

    // 藩镇：律令制帝国底下的剧本节度使(唐末河朔三镇：卢龙、魏博、成德)。用户 2026-11-10 转来群友反馈"为了凑卢龙和魏博
    // 把河北拆成两块分别叫河北和河北"：以前没法理的封国按都城另立一块王国法理、省名照地区，河北劈成两块同名的。
    // 藩镇不是一国：不另立法理、不拿镇名当法理名，河北仍是一块；称呼照剧本镇名(见 MakeFanzhen)
    private static bool IsFanzhen(PlannedPolity polity)
    {
        if (polity?.data == null || polity.data.empire || polity.data.king || string.IsNullOrEmpty(polity.data.overlord)) return false;
        PlannedPolity lord = _polities.FirstOrDefault(other => other.data?.id == polity.data.overlord);
        if (lord?.data == null || !lord.data.empire || !string.IsNullOrEmpty(lord.data.zhou)) return false;
        RegimeType? regime = lord.kingdom?.GetRegime()?.type;
        if (regime == null && InstitutionSystem.TryResolveCultureRegime(lord.culture, out RegimeType resolved)) regime = resolved;
        return regime == RegimeType.LvLing;
    }

    // 开局即是世袭藩镇：先照"转军府"改成军府(自主外交、拥兵、自收自支)，再改父死子继——世袭以后照旧是军府、不改封国
    // (同南明诸镇，见 SouthernGarrisonSystem.Enfeoff)。名字记作行政区名(魏博军、成德军、卢龙军)，离了这个帝国照自己握的法理改名
    // (见 KingdomExtension.AdministrativeFront)
    private static void MakeFanzhen(PlannedPolity polity, PlannedPolity lord)
    {
        Kingdom kingdom = polity.kingdom;
        Regime regime = kingdom?.GetRegime();
        if (regime == null || regime.type != RegimeType.LvLing || lord.empire == null) return;
        WorldMapPolity data = polity.data;
        KingdomExtension.KingdomExtraData extra = kingdom.GetOrCreate();
        extra.admin_name = Parts(data.zh, string.IsNullOrEmpty(data.en) ? data.zh : data.en, string.IsNullOrEmpty(data.tw) ? data.zh : data.tw,
            data.es, data.ko);
        extra.admin_back = "";
        extra.admin_empire = lord.empire.id;
        regime.SetAllowDiplomacy(true);
        regime.SetAllowArmy(true);
        regime.SetLeaderSelectMethod(LeaderSelectMethod.Exam);
        TreasurySystem.EnsureCollectsTax(regime);
        EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        if (kingdom.GetKingdomType() != KingdomType.LvLing_jiedushi)
        {
            LogService.LogWarning($"[EmpireCraft][世界地图] {polity.name} 没改成藩镇({kingdom.GetKingdomType()})");
            return;
        }
        regime.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
        EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        LogService.LogInfo($"[EmpireCraft][世界地图] {polity.name} 开局为 {lord.name} 的世袭藩镇：{kingdom.GetKingdomName()}");
    }

    // 剧本定下的入主(用户 10-29 "剧本里面让后金入关后走中华体制百分百叫大清")：记在本国上，据有那座城(北京)即算入关，
    // 采纳华夏制度走兼用，国号照剧本(见 CompositeEmpireService.ScriptedConquestName)
    private static void ScriptConquests()
    {
        foreach (PlannedPolity polity in _polities)
        {
            if (polity.kingdom?.data == null || string.IsNullOrEmpty(polity.data?.conquest)) continue;
            City seat = _cities.FirstOrDefault(city => city.data.id == polity.data.conquestCity)?.city;
            var extra = polity.kingdom.GetOrCreate();
            extra.scripted_conquest_name = WorldMapData.PickParts(polity.data.conquest);
            extra.scripted_conquest_city_id = seat?.data != null && !seat.isRekt() ? seat.data.id : -1L;
            LogService.LogInfo($"[EmpireCraft][世界地图] {polity.name} 入主国号 {extra.scripted_conquest_name}，据 {seat?.GetCityName() ?? "无"} 即入关");
        }
    }

    // 帝国法理记的都城(EmpireCore.CoreCapital，"还于旧都"、多京以它为京师)照开局实际的都城——等于开局之前已经迁过都
    // (明成祖迁北京)；剧本另记旧都的(明的南京)记成留都，多京时作陪京(见 MultiCapitalSystem.CandidateCapitals)
    private static void AnchorCapital(PlannedPolity polity)
    {
        EmpireCore core = EmpireCoreManager.Get(polity.empire);
        City capital = polity.kingdom.capital;
        if (core == null || capital == null || capital.isRekt()) return;
        City old = _cities.FirstOrDefault(city => city.data.id == polity.data.oldCapital)?.city;
        core.former_capital = old != null && !old.isRekt() && old != capital ? old.id : -1L;
        // 剧本的两京：多京不看据不据有天下一半(见 MultiCapitalSystem.Eligible)
        polity.empire.data.scripted_jing = core.former_capital >= 0;
        core.SetCoreCapital(capital);
    }

    // 开局的君主、储君加长保底寿数；年轻皇帝族里没人的补子嗣，免得开局几年就寿终、绝嗣裂土(见 RealisticAgeSystem.OnScenarioStart)
    private static void SettleRulers()
    {
        foreach (PlannedPolity polity in _polities)
        {
            if (polity.founder?.data == null || polity.founder.isRekt()) continue;
            RealisticAgeSystem.OnScenarioStart(polity.founder);
            foreach ((Actor actor, WorldMapPerson person) in polity.kin)
                if (person.heir) RealisticAgeSystem.OnScenarioStart(actor);
            // 记成族谱人的储君(没有实体)：保底记在族谱人身上，虚拟族人寿终检查照它(见 RealisticAgeSystem.IsVirtualAgeDeathDue)
            foreach ((PersonalClanIdentity identity, WorldMapPerson person) in polity.virtualKin)
                if (person.heir && !person.Spouse) RealisticAgeSystem.OnScenarioStart(identity);
            if (polity.empire != null) VirtualGenealogySystem.EnsureYoungRulerHouse(polity.founder);
            // 剧本点名的雄主(用户 2026-11-08 "清怎么没有开国雄主特质")：中途开局的今上不算开国(见 WorldMapHistory.NotFounder)，
            // 皇太极这样的照样给开国雄主
            // 剧本写了资质的君主(暴君、昏君、明君……)：给对应的资质特质，别的资质特质去掉
            string quality = polity.data?.quality switch
            {
                "wise" => RulerQualitySystem.Wise, "weak" => RulerQualitySystem.Weak, "fatuous" => RulerQualitySystem.Fatuous,
                "dissolute" => RulerQualitySystem.Dissolute, "tyrant" => RulerQualitySystem.Tyrant, _ => null
            };
            if (quality != null)
            {
                foreach (string other in new[] { RulerQualitySystem.Wise, RulerQualitySystem.Weak, RulerQualitySystem.Fatuous,
                             RulerQualitySystem.Dissolute, RulerQualitySystem.Tyrant })
                    if (other != quality && polity.founder.hasTrait(other)) polity.founder.removeTrait(other);
                if (!polity.founder.hasTrait(quality)) polity.founder.addTrait(quality);
            }
            if (polity.data?.hero == true && polity.empire != null && !polity.founder.hasTrait(RulerTraitSystem.Founder))
            {
                polity.founder.addTrait(RulerTraitSystem.Founder);
                LogService.LogInfo($"[EmpireCraft][世界地图] {polity.name} 的 {polity.founder.getName()} 是剧本点名的雄主，授开国雄主");
            }
        }
    }

    private static void RefreshLists()
    {
        foreach (BaseSystemManager manager in new BaseSystemManager[]
                 {
                     World.world.kingdoms, World.world.cities, World.world.cultures, World.world.religions, World.world.clans,
                     World.world.wars, World.world.alliances, World.world.armies
                 })
            manager?.checkLists();
        ModClass.EMPIRE_MANAGER?.checkLists();
        ModClass.KINGDOM_TITLE_MANAGER?.checkLists();
    }

    private static void Finish()
    {
        Guard("开局流亡的国家", BuildExiles);
        // 各类名册(cities.list、kingdoms.list……)原版要等世界跑起来的那一帧才重建，加载时还是空的：城、国都立好了，先照原版重建一遍，
        // 下面各项开局安排才数得到城与国
        Guard("重建名册", RefreshLists);
        Guard("法理更新", () => ModClass.KINGDOM_TITLE_MANAGER?.update(-1f));
        Guard("入主国号", ScriptConquests);
        Guard("城的帝国法理", () => { EmpireCoreManager.ReconcileCityCores(); });
        Guard("后妃", () => Marry(_polities));
        Guard("前史", () =>
        {
            // 前史只给有实体的族人排辈分、认父亲：记成族谱人的宗室随后跟着今上挪(见 AlignRecordedKin)
            var generations = _polities.Where(polity => polity.virtualKin.Count > 0 && polity.founder?.GetPersonalIdentity() != null)
                .ToDictionary(polity => polity, polity => polity.founder.GetPersonalIdentity().generation);
            WorldMapHistory.Apply(_era, _polities.Select(polity => new WorldMapHistory.Realm
            {
                data = polity.data, kingdom = polity.kingdom, empire = polity.empire, kin = polity.kin.ToList()
            }).ToList(), _coreByRegion);
            foreach (KeyValuePair<PlannedPolity, int> pair in generations) AlignRecordedKin(pair.Key, pair.Value);
        });
        Guard("开局君主", SettleRulers);
        Guard("宗教", () => WorldMapReligion.Apply(_era.year,
            _cities.Where(planned => planned.city != null).Select(planned => new WorldMapReligion.Place
            {
                id = planned.data.id, region = planned.region?.id ?? planned.data.region, rank = planned.rank, city = planned.city,
                faith = _polities.FirstOrDefault(polity => polity.capital == planned && polity.data != null)?.data.faith
            }).ToList(),
            _polities.Where(polity => polity.kingdom != null).Select(polity => (polity.kingdom, polity.capital?.city, polity.empire)).ToList()));
        Guard("天下", ArrangeTianxia);
        Guard("科技首扫", TechnologySystem.TryYearlyScan);
        Guard("帝国归属核对", () => VerifyEmpires("收尾"));
        Guard("进世界后的安排", QueueAfterLoad);
        // 无人区的真实地名与史实归属：记下范围、大小、时代与各政权都城(进世界划区时起名、挂法理，见 WorldMapWilderness)
        // 导入地图不是地球，无人区不按地球地理起名(照常走 WildernessNaming)
        if (!EarthTerrain.Imported)
        Guard("无人区地名与归属", () => WorldMapWilderness.Begin(_frame, _size, _era, _polities
            .Where(polity => polity.data != null && polity.capital?.city != null && !polity.capital.city.isRekt())
            .GroupBy(polity => polity.data.id).ToDictionary(group => group.Key, group => group.First().capital.city), _titleByRegion));
        if (!EarthTerrain.Imported) Guard("无人区的行政区", () => WorldMapWilderness.SetAnchors(_wildAnchors,
            _defaultAdministrativeCities.Keys.Select(index => WorldMapZones.Zone(index)?.id ?? -1).Where(id => id >= 0)));
        if (!EarthTerrain.Imported) Guard("化外之地", () => WorldMapWilderness.SetFrontier(_frontier));
        // 长城随存档留着：之后设行政区、重组行政区都以它为界(见 FrontierWalls)
        Guard("长城为界", () => FrontierWalls.Set(_wallLines ?? WallLines(_era, _frame, _size)));
        // 剧情事件：记下剧本里的国、城、地区各对上了哪个国家、城、王国法理，剧本人物的名字对上了哪个人(见 ScenarioEventSystem)
        // 剧本编辑器刷在无人区上的归属与永久中立区(导入地图也算，见 WorldMapWilderness.BeginPaint)
        Guard("无人区刷的归属", () => WorldMapWilderness.BeginPaint(_era, _frame, _size, _polities
                .Where(polity => polity.data != null && polity.capital?.city != null && !polity.capital.city.isRekt())
                .GroupBy(polity => polity.data.id).ToDictionary(group => group.Key, group => group.First().capital.city),
            _titleByRegion.Where(pair => pair.Value != null && !pair.Value.isRekt()).ToDictionary(pair => pair.Key, pair => pair.Value)));
        // 照原图分地的剧本：归城的地块记下，城还领着就不划成无人区(见 WorldMapWilderness.Keep)
        // 本剧本开了无人区的不留：城的形状不变，地形够无人区的转成这座城的法理无人区(见 WorldMapEra.own_wilderness)
        Guard("照原图归城的地块", () =>
        {
            bool own = _era?.own_wilderness == true;
            WorldMapWilderness.SetOwnWild(own);
            WorldMapWilderness.SetCityClaims(own && _era.exact ? PaintedCityOwners() : null);
            WorldMapWilderness.Keep(_era?.exact == true && !own ? PaintedCityZones : null);
        });
        Guard("剧情事件", () =>
        {
            // 剧本人物按名字对上单位编号(开局有实体的)与族谱身份(人人都有)；等事件起事的人(不任官的名人)同样两样都记
            (Dictionary<string, long> actors, Dictionary<string, long> identities) people = ScenarioPeople();
            var reserved = _polities.SelectMany(polity => polity.famous).Where(entry => entry.person.post == "none").ToList();
            ScenarioEventSystem.Begin(_era,
                _polities.Where(polity => polity.data != null && polity.kingdom?.data != null)
                    .GroupBy(polity => polity.data.id).ToDictionary(group => group.Key, group => group.First().kingdom.data.id),
                _cities.Where(city => city.city?.data != null).GroupBy(city => city.data.id)
                    .ToDictionary(group => group.Key, group => group.First().city.data.id),
                _titleByRegion.Where(pair => pair.Value?.data != null).ToDictionary(pair => pair.Key, pair => pair.Value.data.id),
                people.actors,
                reserved.Where(entry => entry.actor?.data != null && !entry.actor.isRekt()).Select(entry => entry.actor.data.id).ToList(),
                people.identities,
                reserved.Select(entry => FigureOf(entry.actor, entry.identity)?.id ?? -1L).Where(id => id > 0).ToList());
        });
        LogService.LogInfo($"[EmpireCraft][世界地图] {_era?.id} 摆好：{World.world.kingdoms.Count()} 国，{World.world.cities.Count()} 城");
        _cities = new List<PlannedCity>();
        _polities = new List<PlannedPolity>();
        _titleByRegion.Clear();
        _coreById.Clear();
        _coreByRegion.Clear();
        _cores.Clear();
        _usedZones.Clear();
        _subspecies.Clear();
        _fillerSites.Clear();
    }

    // 开局即流亡的国家(用户 2026-11-10 "流亡政府机制"；大韩民国临时政府寄居中华民国)：各国建好之后，
    // 元首与宗室、名人生在东道国都城外，只入国不入城；r 认领的地区里的城记作待收复(落到东道国、盟国、与占领者交战的国家手里就交还)，
    // 占领者取占着这些城最多的一方(见 ExileGovernmentSystem)
    private static void BuildExiles()
    {
        foreach (PlannedPolity polity in _exiles)
        {
            PlannedPolity host = _polities.FirstOrDefault(other => other.data?.id == polity.data.exile && other.kingdom?.data != null &&
                                                                   !other.kingdom.isRekt());
            City seat = host?.kingdom?.capital;
            if (seat == null || seat.isRekt())
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] {polity.name} 的东道国 {polity.data.exile} 不在，不立");
                continue;
            }
            polity.culture ??= host.culture;
            WorldMapPerson ruler = polity.data.ruler;
            Actor founder = Spawn(RulerSpecies(polity), seat.getTile());
            if (founder == null) continue;
            SetSexAge(founder, ruler, true);
            // 元首的就任推迟到立国出身记好、姓名家族定好之后(同 BuildPolity，见 KingdomRulers.NewCivRealm)
            polity.kingdom = KingdomRulers.NewCivRealm(founder, null, false);
            polity.kingdom.GetOrCreate().modern_origin = 1;
            PrepareName(founder, polity.culture);
            string house = ruler?.fam == null ? HouseOf(polity.data) : null;
            ApplyNames(founder, ruler?.fam ?? (string.IsNullOrEmpty(house) ? null : house), ruler?.giv);
            founder.createDefaultCultureAndLanguageAndClan(polity.name);
            // 写明没有姓的(fam 为空：斯大林、凯末尔这类全名写在名里的)：不再从随手起的家族补个姓(以前成了"斯大林伊里因夫")
            if (ruler?.fam == "") founder.GetModName().familyName = "";
            else if (string.IsNullOrEmpty(founder.GetModName().familyName) && founder.clan != null)
                founder.GetModName().familyName = founder.clan.GetMemberSurname();
            polity.kingdom.setUnitMetas(founder);
            founder.GetModName().SetName(founder);
            SyncEarlyRecord(founder);
            // 流亡的国没有城：不定都，只就任
            KingdomRulers.CompleteFounding(polity.kingdom, null);
            polity.founder = founder;
            polity.kingdom.SetKingdomName(polity.name);
            polity.kingdom.SetCustomCountryName(polity.name);
            if (!string.IsNullOrWhiteSpace(polity.data.abbr)) polity.kingdom.GetOrCreate().country_abbrev = polity.data.abbr;
            var claims = _cities.Where(city => city.city?.data != null && !city.city.isRekt() &&
                                               polity.data.regions.Contains(city.region?.id ?? city.data.region)).Select(city => city.city).ToList();
            // 元首要实体；宗亲(第 5 期流亡政府的做法)记成族谱人，族谱上住在待收复的旧城(本国都城那座，没有取头一座)，
            // 算跟着流亡政府，元首死了按族谱接班、即位时才落成(见 ExileGovernmentSystem.Succeed)。没有待收复的城照旧生成实体
            City home = claims.FirstOrDefault(city => _cities.Any(planned => planned.city == city && planned.data.id == polity.data.capital)) ??
                        claims.FirstOrDefault();
            if (polity.data.kin?.Count > 0) CreateKin(polity, founder, home);
            // 名人照旧生成实体(随元首住东道国都城外、只入国不入城)
            if (polity.data.famous?.Count > 0) CreateFamous(polity, founder, records: false);
            ScenarioModernPolitics.BeforeEmpire(polity.kingdom, polity.data);
            Kingdom enemy = claims.Where(city => city.kingdom != null).GroupBy(city => city.kingdom.GetEmpire()?.CoreKingdom ?? city.kingdom)
                .OrderByDescending(group => group.Count()).FirstOrDefault()?.Key;
            ExileGovernmentSystem.Begin(polity.kingdom, host.kingdom, enemy, claims.Select(city => city.data.id), null, quiet: true);
            _polities.Add(polity);
            LogService.LogInfo($"[EmpireCraft][世界地图] {polity.name} 开局流亡 {host.name}，待收复 {claims.Count} 城，占领者 {enemy?.GetKingdomName() ?? "无"}");
        }
        _exiles.Clear();
    }

    // 剧本人物的名字 → 单位编号、族谱身份(君主、宗室后妃、名将名臣；同名的先到先得)：
    // 族谱身份人人都有(开局记成族谱人的也有)，单位编号只有开局生成了实体的
    private static (Dictionary<string, long> actors, Dictionary<string, long> identities) ScenarioPeople()
    {
        var actors = new Dictionary<string, long>();
        var identities = new Dictionary<string, long>();
        var taken = new HashSet<string>();
        void Add(Actor actor, PersonalClanIdentity identity, string family, string given)
        {
            if (actor?.data == null || actor.isRekt()) actor = null;
            identity = FigureOf(actor, identity);
            if (actor == null && identity == null) return;
            foreach (string key in ScenarioEventSystem.NameKeys(family, given))
            {
                if (!taken.Add(key)) continue;
                if (actor != null) actors[key] = actor.data.id;
                if (identity != null) identities[key] = identity.id;
            }
        }
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data != null))
        {
            if (polity.data.ruler != null) Add(polity.founder, null, polity.data.ruler.fam, polity.data.ruler.giv);
            for (int i = 0; i < (polity.data.kin?.Count ?? 0) && i < polity.kinByIndex.Count; i++)
                Add(polity.kinByIndex[i], KinRecord(polity, i), polity.data.kin[i].fam, polity.data.kin[i].giv);
            foreach ((Actor actor, PersonalClanIdentity identity, WorldMapFamous person) in polity.famous)
                Add(actor, identity, person.fam, person.giv);
        }
        return (actors, identities);
    }

    // 剧本人物的族谱身份：记成族谱人的就是记下的；生成了实体的按实体入谱(没入谱的当场入谱)
    private static PersonalClanIdentity FigureOf(Actor actor, PersonalClanIdentity identity)
    {
        if (identity != null) return identity;
        if (actor?.data == null || actor.isRekt()) return null;
        actor.CheckSpecificClan(false);
        return actor.GetPersonalIdentity();
    }

    // 剧本的帝国：核心王国的帝国编号得还指着它(出过开局一个月明的核心国不再归明、帝国被当成空壳解散的事)
    private static readonly List<(Kingdom kingdom, Empire empire)> _scenarioEmpires = new();

    private static void VerifyEmpires(string when)
    {
        if (when == "收尾")
        {
            _scenarioEmpires.Clear();
            _scenarioEmpires.AddRange(_polities.Where(polity => polity.empire != null && polity.kingdom != null)
                .Select(polity => (polity.kingdom, polity.empire)));
        }
        foreach ((Kingdom kingdom, Empire empire) in _scenarioEmpires)
        {
            if (kingdom == null || kingdom.isRekt() || empire?.data == null || empire.isRekt() || empire.IsArchived()) continue;
            if (kingdom.GetEmpireID() == empire.id && empire.CoreKingdom == kingdom && kingdom.GetOrCreate().isEmpire) continue;
            LogService.LogWarning($"[EmpireCraft][世界地图]({when}) {empire.GetEmpireName()} 的核心国归属不对：" +
                                  $"帝国编号 {kingdom.GetEmpireID()}(应为 {empire.id})，核心国 {empire.CoreKingdom?.data?.name}，" +
                                  $"中央标记 {kingdom.GetOrCreate().isEmpire}；已改回");
            kingdom.SetEmpireID(empire.id);
            kingdom.GetOrCreate().isEmpire = true;
            empire.TryRepairState("world map");
        }
    }

    #region 进世界之后

    // 进了世界再做的(加载途中屏幕提示、军团这些还没就绪，出过错把后面的收尾全打断)：
    // 行政区、多京、神圣之名、殖民地、穿越者降临。加载界面看到加载走完时执行(见 WorldMapGenerator.MarkDone)
    private static readonly List<(string what, Action action)> _afterLoad = new();
    private static object _afterLoadWorld;

    // 剧本国 id → 国家(进世界后的安排用，如租借地的出租国)
    private static readonly Dictionary<string, Kingdom> _scenarioRealms = new();

    // 剧本 era 文件写明的行政区 → 所属国家 id(进世界后设行政区时 _polities 已清空，排队时先记下，见 DivisionParts)
    private static readonly Dictionary<WorldMapDivision, string> _scriptedDivisions = new();

    // 祖庭四度以内最近的城(小地图上城少，衢州要算到临安)；图上没有这一带的为空
    private const float SageSeatReach = 4f;

    private static City SageSeat(WorldMapSageHouse sage)
    {
        float Away(PlannedCity city) => Mathf.Abs(city.data.lon - sage.x) + Mathf.Abs(city.data.lat - sage.y);
        PlannedCity near = _cities.Where(city => city.data != null && city.city?.data != null && !city.city.isRekt() && !city.random)
            .OrderBy(Away).FirstOrDefault();
        return near == null || Away(near) > SageSeatReach ? null : near.city;
    }

    private static void QueueAfterLoad()
    {
        _afterLoad.Clear();
        _scenarioRealms.Clear();
        _scriptedDivisions.Clear();
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data?.divisions != null))
        {
            foreach (WorldMapDivision division in polity.data.divisions.Where(division => division != null))
                _scriptedDivisions[division] = polity.data.id ?? "";
            // 行政区多半叫"某某路"的(宋、金)按宋制称路(见 KingdomExtraData.circuit_lu)
            int lu = polity.data.divisions.Count(division => (division?.name ?? "").Split('|')[0].EndsWith("路"));
            if (polity.kingdom?.data != null && lu > 0 && lu * 2 >= polity.data.divisions.Count) polity.kingdom.GetOrCreate().circuit_lu = true;
        }
        foreach (PlannedPolity polity in _polities.Where(polity => !string.IsNullOrEmpty(polity.data?.id) && polity.kingdom?.data != null))
            _scenarioRealms[polity.data.id] = polity.kingdom;
        _afterLoadWorld = World.world;
        _afterLoadQueued = true;
        _afterLoadQueuedAt = Time.realtimeSinceStartup;
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data != null && polity.kingdom != null))
        {
            PlannedPolity p = polity;
            // 国号简称(以前只有流亡政府那一路记了，大日本帝国的属地成了"大属台湾")、主权国家
            if (p.kingdom.data != null)
            {
                if (!string.IsNullOrWhiteSpace(p.data.abbr)) p.kingdom.GetOrCreate().country_abbrev = p.data.abbr;
                if (p.data.modern?.sovereign == true) p.kingdom.GetOrCreate().scenario_sovereign = true;
            }
            // 州府治所建的城(见 AddSeatCities)不在 era 文件的城单里，按记下的行政区并进去
            List<(WorldMapDivision data, List<City> cities)> divisions = p.data.divisions.Concat(p.autoDivisions)
                .Select((division, d) => (division, SeatFirst(division, CitiesOf(division.cities).Concat(p.cities
                    .Where(city => city.IsSeat && city.seatDivision == d && city.city != null && !city.city.isRekt())
                    .Select(city => city.city)).ToList())))
                .Where(entry => entry.Item2.Count > 0).ToList();
            if (divisions.Count > 0 && p.empire != null)
                _afterLoad.Add(($"{p.name} 行政区", () =>
                {
                    Divide(p.empire, divisions);
                    if (!_divided) Reorganize(p.empire);
                    // 剧本写的分道一个没设成(城已被别处划走)也照样并孤城：以前只在设成了才并，满图单城小圈留着
                    FoldExclaves(p.empire);
                }));
            foreach (WorldMapColony colony in p.data.colonies)
            {
                WorldMapColony c = colony;
                List<City> cities = CitiesOf(c.cities);
                if (cities.Count > 0) _afterLoad.Add(($"{p.name} 殖民地 {c.Name}", () => FoundColony(p.kingdom, c, cities)));
            }
            // 自成一国的殖民地(英属印度、朝鲜总督府)：宗主国在图上就挂过去
            PlannedPolity metropole = string.IsNullOrEmpty(p.data.colonyOf) ? null
                : _polities.FirstOrDefault(other => other.data?.id == p.data.colonyOf && other.kingdom != null);
            // 挂上宗主之前先当别国的附从：进世界头一趟军阀年度扫描在这之前，香港、澳门会被本天下的政府当地方武装并走
            if (metropole != null && p.kingdom.data != null) p.kingdom.GetOrCreate().scenario_dependent = true;
            if (metropole != null) _afterLoad.Add(($"{p.name} 归 {metropole.name}", () => AnnexColony(p, metropole)));
            // 宗主国不在图上(东亚半幅的葡属澳门、英属香港)：照旧自成一国，只是不当本天下的地方武装
            else if (!string.IsNullOrEmpty(p.data.colonyOf) && p.kingdom.data != null)
            {
                p.kingdom.GetOrCreate().scenario_dependent = true;
                p.kingdom.GetOrCreate().scenario_place = PlaceOf(p.data) ?? "";
            }
            if (!string.IsNullOrEmpty(p.data.casteOrigin) && _era != null)
            {
                int years = _era.year - p.data.casteSince;
                _afterLoad.Add(($"{p.name} 种姓", () => CasteSystem.Enter(p.kingdom, p.data.casteOrigin, years)));
            }
            // 幕府：将军家的君主就任征夷大将军(天皇是宗主帝国的君主；开国之君在位本来不立幕府，剧本照史当场立)
            if (p.data.shogun) _afterLoad.Add(($"{p.name} 征夷大将军", () => Shogunate(p)));
            if (p.data.holy && p.empire != null)
            {
                EmpireCore lead = _tianxiaLeads.TryGetValue("Roma", out EmpireCore roma) ? roma
                    : TianxiaSystem.Lead(EmpireCoreManager.Get(p.empire));
                _afterLoad.Add(($"{p.name} 神圣之名", () => Hallow(p.empire, lead)));
            }
        }
        // 别的帝国(剧本没写行政区的)按王国法理设行政区，走帝国自己的行政区重组(见 AdministrationReorganizationSystem)
        var explicitDivisions = new HashSet<Empire>(_polities.Where(polity => polity.empire != null &&
                                                                              (polity.data?.divisions.Count > 0 || polity.autoDivisions.Count > 0))
            .Select(polity => polity.empire));
        foreach ((Kingdom _, Empire empire) in _scenarioEmpires)
        {
            Empire e = empire;
            if (!explicitDivisions.Contains(e)) _afterLoad.Add(("行政区重组", () => Reorganize(e)));
            _afterLoad.Add(("多京", () => MultiCapitalSystem.Yearly(e)));
        }
        if (!string.IsNullOrEmpty(_era?.transmigrant))
        {
            City site = _cities.FirstOrDefault(city => city.data.id == _era.transmigrant && city.city != null && !city.city.isRekt())?.city;
            if (site != null) _afterLoad.Add(("穿越者降临", () => LandTransmigrants(site)));
        }
        _afterLoad.Add(("帝国归属核对", () => VerifyEmpires("进世界")));
        // 先师之后(曲阜孔氏)：祖庭落在最近的那座城
        foreach (WorldMapSageHouse sage in _era?.sages ?? new List<WorldMapSageHouse>())
        {
            City seat = SageSeat(sage);
            string school = _era.orthodox;
            if (seat != null) _afterLoad.Add(("先师之后", () => GentrySystem.OpenSage(sage, school, seat)));
        }
        // 名将名臣：在开局兵力之后(统兵要有军可统)
        _famousCities.Clear();
        foreach (PlannedPolity polity in _polities.Where(polity => polity.famous.Count > 0 && polity.kingdom != null))
        {
            foreach ((Actor _, PersonalClanIdentity _, WorldMapFamous person) in polity.famous)
            {
                City city = CitiesOf(new[] { person.post }).FirstOrDefault();
                if (city != null) _famousCities[person.post] = city;
            }
        }
        // 原始部落圈里立的部落：改原始政体
        List<Kingdom> tribes = _polities.Where(polity => polity.tribe && polity.kingdom?.data != null).Select(polity => polity.kingdom).ToList();
        if (tribes.Count > 0) _afterLoad.Add(("原始部落", () => MakeTribes(tribes)));
        // 长城与关隘：先铺墙后筑关(关城压着城墙的那格成关门，见 WorldMapWalls)
        if (_era != null && (_era.walls.Count > 0 || _era.passes.Count > 0))
        {
            WorldMapEra wallEra = _era;
            WorldMapFrame wallFrame = _frame;
            Vector2Int wallSize = _size;
            _afterLoad.Add(("长城关隘", () => WorldMapWalls.Build(wallEra, wallFrame, wallSize)));
        }
        // 丝绸之路：长城关隘之后修(城墙只从关门过)，沿途各站对上城(见 SilkRoadSystem)
        if (_era?.silk is { Count: > 0 } && !EarthTerrain.Imported)
        {
            WorldMapEra silkEra = _era;
            WorldMapFrame silkFrame = _frame;
            Vector2Int silkSize = _size;
            _afterLoad.Add(("丝绸之路", () => SilkRoadSystem.Build(silkEra, silkFrame, silkSize)));
        }
        // 王朝积弊：老王朝国祚照史实接着算，积弊、六弊照时代给(用户 10-29 "这个是明末, 明朝过于强了点, 这个弊政都是0")。
        // 放在开局兵力之前：武备废弛压兵源
        var declining = _polities.Where(polity => polity.data != null && polity.empire != null).ToList();
        if (declining.Count > 0) _afterLoad.Add(("王朝积弊", () => ApplyDecline(declining)));
        // 八旗多元制当场编旗：禁旅八旗只收旗人，开局兵力之前要有人可补
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data?.banner == true && polity.empire != null))
        {
            PlannedPolity p = polity;
            _afterLoad.Add(($"{p.name} 编旗", () => BannerSystem.SettleAll(p.empire)));
        }
        // 开局就在帝国里的行政区、封国不算新附：新附十年内不起事(见 RebellionRules.LocalGraceYears)，以前明朝各布政使司开局算刚并入，
        // 整个崇祯末年一场民变都没有(用户 2026-11-08 "农民起义这么少")。记成宽限期刚满
        _afterLoad.Add(("开局成员不算新附", () =>
        {
            double settled = World.world.getCurWorldTime() - (RebellionRules.LocalGraceYears + 1) * 60d;
            foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
                if (kingdom?.data != null && !kingdom.isRekt() && kingdom.GetEmpire() is Empire empire && empire.CoreKingdom != kingdom)
                    kingdom.SetFiedTimestamp(settled);
        }));
        // 开局兵力：各国照本国军制当场编军、补满(以前要等每月一成成补员，开局各国一兵没有)。人口照史料给了，兵也就照人口、军制有多有少
        _afterLoad.Add(("开局兵力", () =>
        {
            int realms = 0;
            float men = 0f;
            foreach (Kingdom kingdom in World.world.kingdoms.ToList())
            {
                if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild || kingdom.isNeutral()) continue;
                men += CorpsSystem.Prefill(kingdom, reset: true);
                realms++;
            }
            LogService.LogInfo($"[EmpireCraft][世界地图] 开局兵力：{realms} 国共 {men:0} 人");
        }));
        foreach (PlannedPolity polity in _polities.Where(polity => polity.famous.Count > 0 && polity.kingdom != null))
        {
            PlannedPolity p = polity;
            var people = p.famous.ToList();
            // 本国跑近代政治(见下)才要首相留在地图上
            bool modern = p.data?.modern != null && p.empire != null;
            _afterLoad.Add(($"{p.name} 名将名臣", () => SeatFamous(p.kingdom, p.empire, people, modern)));
        }
        // 近代政治：立党、一党专政、首相(名将名臣就位之后；首相是名人里 post 写 pm 的，见 ScenarioModernPolitics)。
        // 剧本人物按族谱身份找：党魁要实体，没有实体的这时落成，没当上党魁、也没任官的并回人口
        Dictionary<string, long> named = ScenarioPeople().identities;
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data?.modern != null && polity.empire != null && polity.kingdom != null))
        {
            PlannedPolity p = polity;
            (Actor actor, PersonalClanIdentity identity, WorldMapFamous person) chief = p.famous.FirstOrDefault(entry => entry.person.post == "pm");
            _afterLoad.Add(($"{p.name} 近代政治", () =>
            {
                var taken = new List<Actor>();
                Actor Named(string name)
                {
                    if (string.IsNullOrWhiteSpace(name) || !named.TryGetValue(name.Trim(), out long id)) return null;
                    Actor actor = PersonRef.Take(SpecificClanManager.getPerson(id), body => body.isAlive(), out bool fresh);
                    if (fresh) taken.Add(actor);
                    return actor;
                }
                // 首相名将名臣就位时已落成、留在地图上(见 SeatFamous)；开局记成族谱人、为当首相才落成的(identity 有)没当上就并回
                PersonalClanIdentity pmPerson = FigureOf(chief.actor, chief.identity);
                Actor pm = chief.actor?.data != null && !chief.actor.isRekt() && chief.actor.isAlive() ? chief.actor
                    : pmPerson != null ? PersonView.Of(pmPerson).Body : null;
                if (pm != null && chief.identity != null && !taken.Contains(pm)) taken.Add(pm);
                try
                {
                    ScenarioModernPolitics.Settle(p.kingdom, p.empire, p.data, pm, Named);
                }
                finally
                {
                    Actor premier = ParliamentSystem.GetPrimeMinister(p.empire);
                    foreach (Actor actor in taken)
                        if (actor?.data != null && !actor.isRekt() && actor.isAlive() && actor != premier && actor.GetFaction() == null &&
                            !actor.IsOnOffice())
                            PersonRef.Release(actor, true);
                }
            }));
        }
        // 君主的妃嫔进后宫妃位(皇后位按君主配偶自选)：记成族谱人的坐进妃位时才落成(见 SeatConsorts)
        foreach (PlannedPolity polity in _polities.Where(polity => polity.empire != null && polity.data?.kin != null))
        {
            Empire e = polity.empire;
            var consorts = new List<(Actor actor, PersonalClanIdentity identity)>();
            for (int i = 0; i < polity.data.kin.Count && i < polity.kinByIndex.Count; i++)
            {
                WorldMapPerson person = polity.data.kin[i];
                if (person.rel != "consort" || person.of >= 0) continue;
                if (polity.kinByIndex[i] != null || KinRecord(polity, i) != null) consorts.Add((polity.kinByIndex[i], KinRecord(polity, i)));
            }
            if (consorts.Count > 0) _afterLoad.Add(($"{polity.name} 后宫", () => SeatConsorts(e, consorts)));
        }
        // 开局外交(照史实：在打的仗、朝贡圈、和亲、同盟、旧谊宿怨)：称帝、宗藩、殖民、编军都做完之后逐条套，走外交界面同一套判定
        var realms = _polities.Where(polity => polity.data != null && polity.kingdom != null)
            .GroupBy(polity => polity.data.id).ToDictionary(group => group.Key, group => group.First().kingdom);
        var relations = _era?.relations?.ToList() ?? new List<WorldMapRelation>();
        // 教廷所在立为教宗国，骑士团与骑士团国各就各位(宗教立好之后，见 PapacySystem.OrderStates)
        _afterLoad.Add(("教宗国", PapacySystem.SeatPapalStates));
        foreach (PlannedPolity polity in _polities.Where(polity => polity.data != null && polity.kingdom != null &&
                                                                   (polity.data.knights || polity.data.orders?.Count > 0)))
        {
            PlannedPolity seat = polity;
            List<string> hosted = polity.data.orders ?? new List<string>();
            _afterLoad.Add(($"{seat.name} 骑士团", () =>
            {
                if (seat.data.knights) PapacySystem.SeatScenarioOrder(seat.kingdom, seat.data.Name, own: true);
                foreach (string order in hosted) PapacySystem.SeatScenarioOrder(seat.kingdom, WorldMapData.PickParts(order), own: false);
            }));
        }
        if (relations.Count > 0) _afterLoad.Add(("开局外交", () => ApplyRelations(relations, realms)));
        WorldMapEra opening = _era;
        if (opening?.blocs is { Count: > 0 } || opening?.league is { Count: > 0 })
            _afterLoad.Add(("开局阵营", () => WorldOrderSystem.SeedScenario(opening, realms)));
        _afterLoad.Add(("开局国库", SeedTreasuries));
        // 商品市场当场结算一轮：市场图层、外交界面的市场页一进世界就有数
        _afterLoad.Add(("市场开市", CommodityMarketSystem.SettleNow));
        // 开局铺好相邻城之间的干道(路网规划算完后修通，见 RoadBuildingSystem.SeedAtScenarioStart)
        _afterLoad.Add(("开局干道", RoadBuildingSystem.SeedAtScenarioStart));
        _afterLoad.Add(("保存剧本默认领土", () => WorldMapWilderness.CaptureTerritory(World.world?.cities)));
        _afterLoad.Add(("保存历史范围归属", () =>
        {
            foreach (KeyValuePair<int, PlannedCity> pair in _defaultAdministrativeCities)
            {
                TileZone zone = WorldMapZones.Zone(pair.Key);
                City city = pair.Value.city;
                if (zone?.city == null && city?.data != null && !city.isRekt())
                    WorldMapWilderness.RememberTerritory(zone, city.GetTitle(), city, false);
            }
        }));
        // 雨林大泽开发度按时代(用户 10-29 "沼泽雨林什么的开发度也要在剧本模式里面体现出来, 比如春秋战国到漢南方都没怎么开发的")：
        // 当年没开出来的地改回丛林沼泽，当场划一次无人区再设开发度，所以排在最后(见 WorldMapDevelopment)
        if (_era != null)
        {
            WorldMapEra devEra = _era;
            WorldMapFrame devFrame = _frame;
            Vector2Int devSize = _size;
            _afterLoad.Add(("雨林大泽开发度", () => WorldMapDevelopment.Apply(devEra, devFrame, devSize)));
        }
        _afterLoad.Add(("无人区归属", WildernessSystem.EnsureBuilt));
        List<Kingdom> fillerKingdoms = _polities.Where(polity => polity.capital?.random == true && !polity.tribe && polity.kingdom != null)
            .Select(polity => polity.kingdom).ToList();
        if (fillerKingdoms.Count > 0) _afterLoad.Add(("碎片补空小国", () => DissolveShatteredFillers(fillerKingdoms)));
        // 城记的帝国法理按法理对齐(收尾时对过一回，设行政区、重组这些进世界的安排之后各城记的核心又空了，帝国法理图层开局头一年
        // 画成王国法理的颜色，等天下大势年结才对上——用户 10-30 "我的帝国核心层级好像也消失了""只有文字""图层还是王国的")
        _afterLoad.Add(("城的帝国法理", () => EmpireCoreManager.ReconcileCityCores()));
        _afterLoad.Add(("法理亲疏", TitleAffinitySystem.SeedProvinces));
        // Finish 随后会清空 _cities；延迟回调必须持有独立快照，不能执行时再读临时城表。
        List<City> administrativeCities = _cities.Where(city => city.owner?.data?.divisions is { Count: > 0 } || city.owner?.autoDivisions.Count > 0)
            .Select(city => city.city).Where(city => city != null).ToList();
        _afterLoad.Add(("保存剧本行政辖境", () => WorldMapWilderness.CaptureAdministration(administrativeCities)));
    }

    // 用户 2026-10-29 "日本幕府的天皇去哪儿了""天皇不应该是万世一系的吗"：以前德川家光直接坐了日本的君位，天皇家没生出来
    private static void Shogunate(PlannedPolity polity)
    {
        Empire empire = polity.kingdom?.GetEmpire();
        // 将军是成员国(江户)的君主：纯净地图下君主是纯数据人(RulerBody 恒空，以前日本开局幕府立不起来)，就任这一刻落成，办完并回
        bool fresh = false;
        Actor shogun = polity.kingdom == null ? null : KingdomRulerSummon.Take(polity.kingdom, null, out fresh);
        bool done = empire != null && shogun != null && MilitaryRegency.Appoint(empire, shogun);
        if (shogun != null) KingdomRulerSummon.Release(shogun, fresh);
        if (done) return;
        LogService.LogInfo($"[EmpireCraft][世界地图] {polity.name} 就任将军没成：帝国 {empire?.GetEmpireName() ?? "无"}，" +
                           $"政体 {empire?.CoreKingdom?.GetRegime()?.type}，君主 {shogun?.getName() ?? "无"}");
    }

    // 开局按人口盖房(繁荣)：人口越多的城盖得越多、民居升得越高(到本文化科技许可的一级为止)，住房装不下的另给容量(同神力"增加人口")；
    // 再给一年口粮，免得一开局就闹饥荒。一帧只做几毫秒(四五百座城一次做完要卡好几秒)
    private const float PeoplePerFlourish = 8000f, DevelopMilliseconds = 6f;
    private const int MaxFlourish = 6;

    private static void TickDevelop()
    {
        if (_develop.Count == 0) return;
        var watch = global::System.Diagnostics.Stopwatch.StartNew();
        while (_develop.Count > 0 && watch.Elapsed.TotalMilliseconds < DevelopMilliseconds)
        {
            (City city, float people) = _develop.Dequeue();
            if (city?.data == null || city.isRekt()) continue;
            try
            {
                int rounds = Mathf.Clamp(Mathf.CeilToInt(people / PeoplePerFlourish), 1, MaxFlourish);
                for (int i = 0; i < rounds; i++) CityConstructionSystem.Flourish(city);
                CityPopulationData data = city.GetOrCreate().population;
                if (data == null) continue;
                float housing = Mathf.Max(0f, city.getPopulationMaximum() - CityPopulationSystem.BrushCapacity(city));
                data.brush_capacity = Mathf.Max(data.brush_capacity, CityPopulationSystem.GetTotal(city) - housing);
                float households = CityPopulationSystem.GetTotal(city) / Mathf.Max(1, CityPopulationSystem.PeoplePerSlot(city));
                if (households >= 1f) PopulationEconomySystem.Deposit(city, data, "wheat", households, income: false, made: false);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][世界地图] {city.data?.name} 开局发展失败: {exception.Message}");
            }
        }
    }

    // 加载走完时原版还没重排各国的城、各城的人(王国的城表、城里的人要过一两帧才有)，这时划行政区一座城也划不出、
    // 一个可任官的人也没有，存续检查也会把帝国当成空城(试玩日志：大明"直辖留 0 城""城里可任官的人 0")。
    // 所以加载走完只是记下，等进了世界、剧本各帝国的中央都有城了再做(最多等 20 秒)，由战略调度每帧问一次
    private static bool _afterLoadArmed;
    private static bool _grainPrepared;
    private static float _afterLoadArmedAt;
    private const float AfterLoadWaitSeconds = 20f;

    // 剧本摆好(QueueAfterLoad)到加载界面看到加载走完(MarkDone → RunAfterLoad)之间也算没做完：生成流程收尾的镜头那一步就复位了
    // WorldMapGenerator.Generating，加载走完到加载界面来叫的这一两帧里，无人区(WildernessSystem.Tick 等它)会抢在进世界安排之前划区；
    // 加载界面出了岔子不来叫的，过 QueuedWaitSeconds 也不再等
    private static bool _afterLoadQueued;
    private static float _afterLoadQueuedAt;
    private const float QueuedWaitSeconds = 60f;

    // 加载界面揭开前要等的进世界安排还没做完(见 WorldMapLoadingScreen)
    public static bool AfterLoadPending => _afterLoadArmed || _afterLoadQueued && ReferenceEquals(_afterLoadWorld, World.world) &&
        Time.realtimeSinceStartup - _afterLoadQueuedAt < QueuedWaitSeconds;

    internal static int AfterLoadRemaining => _develop.Count + _afterLoad.Count;

    public static void RunAfterLoad()
    {
        _afterLoadQueued = false;
        if (_afterLoad.Count == 0) return;
        _afterLoadArmed = true;
        _grainPrepared = false;
        _afterLoadArmedAt = Time.realtimeSinceStartup;
    }

    public static void TickAfterLoad()
    {
        if (!_afterLoadArmed) return;
        if (!ReferenceEquals(_afterLoadWorld, World.world))
        {
            _afterLoadArmed = false;
            _afterLoad.Clear();
            _develop.Clear();
            return;
        }
        bool ready = _scenarioEmpires.All(entry => entry.kingdom == null || entry.kingdom.isRekt() || entry.kingdom.cities?.Count > 0);
        if (!ready && Time.realtimeSinceStartup - _afterLoadArmedAt < AfterLoadWaitSeconds) return;
        // 先把各城的房盖好、粮补上，再划行政区、编军
        if (_develop.Count > 0)
        {
            if (!_grainPrepared)
            {
                // 人口上限先按各地产粮定好，盖完房才知道还差多少容量
                _grainPrepared = true;
                Guard("按粮食定人口", LandGrainSystem.Prepare);
            }
            TickDevelop();
            return;
        }
        _afterLoadArmed = false;
        List<(string what, Action action)> actions = _afterLoad.ToList();
        _afterLoad.Clear();
        foreach ((string what, Action action) in actions)
        {
            RefreshCityLists();
            Guard(what, action);
        }
    }

    // 原版各国的城表(kingdom.cities)只打脏标记、下一帧才重建，进世界后的安排却都在同一帧里跑：划行政区、并城以后城表不变，
    // 后面的步骤看到的还是旧的。以前开局兵力把整个明朝的兵都编进了京师那一国(六万多人，北直隶本该不到五千)，
    // 罗马、奥斯曼的中央也一样，开战后满编只增不减，一直养着；每步之前照原版的办法重建一次
    private static void RefreshCityLists()
    {
        KingdomManager kingdoms = World.world?.kingdoms;
        if (kingdoms == null) return;
        kingdoms.setDirtyCities();
        kingdoms.beginChecksCities();
    }

    // 剧本给了治所(WorldMapDivision.capital)：本区离它最近的城(SeatCapitalDegrees 以内)排第一，设行政区时当治所(见 Divide)
    private const float SeatCapitalDegrees = 0.35f;

    private static List<City> SeatFirst(WorldMapDivision division, List<City> cities)
    {
        if (division?.capital == null || division.capital.Length < 2 || cities.Count == 0) return cities;
        // 按城实际落的格子比：同名挪到治所的剧本城(唐蒲州剧本放在安邑，见 AddSeatCities)经纬度还是旧的
        Vector2Int at = EarthTerrain.TileOf(_frame, _size, division.capital[0], division.capital[1]);
        _frame.Bounds(_size, out _, out float degrees);
        float reach = SeatCapitalDegrees / Mathf.Max(degrees, 0.0001f);
        // 照这个治所建的州府城优先(金凤翔府城落位被挤开一格，格子上反倒是陈仓近)
        PlannedCity best = _cities.FirstOrDefault(city => city.IsSeat && city.city != null && cities.Contains(city.city) &&
                                                          Distance(city.data.lon, city.data.lat, division.capital[0], division.capital[1]) < 0.0004f)
                           ?? _cities.Where(city => city.city != null && cities.Contains(city.city))
            .OrderBy(city => (Seat(city) - at).sqrMagnitude).FirstOrDefault();
        if (best == null || (Seat(best) - at).magnitude > reach) return cities;
        cities.Remove(best.city);
        cities.Insert(0, best.city);
        return cities;
    }

    private static List<City> CitiesOf(IEnumerable<string> ids)
    {
        // 照城单的顺序(行政区排第一的是治所，见 Divide)
        List<string> order = (ids ?? Enumerable.Empty<string>()).ToList();
        var wanted = new HashSet<string>(order);
        return _cities.Where(city => wanted.Contains(city.data.id) && city.city != null && !city.city.isRekt())
            .OrderBy(city => order.IndexOf(city.data.id)).Select(city => city.city).ToList();
    }

    // 行政区：核心王国直辖的城按剧本划省(明两京十三布政使司；陪京那一省多京时改为直隶，见 MultiCapitalSystem.Zhili)
    private static bool _divided;

    private static void Divide(Empire empire, List<(WorldMapDivision data, List<City> cities)> divisions)
    {
        _divided = false;
        if (empire?.CoreKingdom == null || empire.isRekt()) return;
        var titled = new HashSet<KingdomTitle>();
        foreach ((WorldMapDivision data, List<City> cities) in divisions)
        {
            List<City> all = cities.Where(city => city.kingdom == empire.CoreKingdom && city != empire.CoreKingdom.capital).ToList();
            if (all.Count == 0) continue;
            // 明确的历史辖境优先；只有没有范围数据的推算行政区才按边墙分设。
            string polity = _scriptedDivisions.TryGetValue(data, out string owner) ? owner
                : _polities.FirstOrDefault(item => item.empire == empire)?.data?.id ?? "";
            List<List<City>> parts = DivisionParts(polity, data, all);
            if (parts.Count > 1)
                LogService.LogInfo($"[EmpireCraft][世界地图] {empire.GetEmpireName()} {data.Name} 隔着长城分设 {parts.Count} 区：" +
                                   string.Join("；", parts.Select(part => string.Join(NeoModLoader.General.LM.Get("list_separator"), part.Select(city => city.GetCityName())))));
            KingdomTitle shared = null;
            for (int part = 0; part < parts.Count; part++)
            {
                List<City> region = parts[part];
                // 行政区要有人主政(城主或城里的人)：无小人模式下城里多半只有背景人口，先补城主
                foreach (City city in region) CityPopulationSystem.EnsureLeader(city);
                KingdomTitle title = region[0].GetTitle();
                if (title == null || title.isRekt() || title != shared && !titled.Add(title)) title = null;
                if (part == 0) shared = title;
                // 剧本城单排第一的城当治所(剧本照路治排在头一个：金河南路开封、京兆府路京兆、河北西路真定)；给了治所坐标的按坐标挑(见 SeatFirst)。
                // 以前按法理首府、战略价值挑，宋金十几路落错：金河南路治洛阳、京兆府路治丹州、宋江南东路治宣州(用户 2026-12-11 "优先省会")
                City seat = region.Contains(cities[0]) ? cities[0] : null;
                Kingdom province = empire.EstablishAdministrativeDivision(region, title, true, seat);
                if (province == null)
                {
                    HashSet<long> kept = empire.GetProtectedDirectCityIds();
                    LogService.LogWarning($"[EmpireCraft][世界地图] {empire.GetEmpireName()} 设 {data.Name} 没成：{region.Count} 城，" +
                                          $"京畿留着的 {region.Count(city => kept.Contains(city.id))} 城，战时 {empire.HasTerritorialWar()}，" +
                                          $"政体 {empire.CoreKingdom.GetRegime()?.type}，城里可任官的人 {region.Sum(city => city.units?.Count(unit => unit != null && unit.isAlive() && unit.isAdult() && !unit.isKing()) ?? 0)}，" +
                                          $"有城主的城 {region.Count(city => city.HasLeaderPerson())}");
                    continue;
                }
                _divided = true;
                // 隔墙另设的那片照治所城起名(不叫剧本的道名、不当都护府)
                if (part > 0) continue;
                // 都护府、长史府(用户 10-30 "我安西都护府哪儿去了""把他作为一个汉化的行政区，独立后可以恢复自己的法理名字")：
                // 汉化的行政区——记下汉地的地名(安西)与这个帝国，有外交权、按羁縻管理，类型是都护府，国名照"地名 + 都护府"由政区类型起；
                // 离了这个帝国照自己的法理改名(见 KingdomExtension.AdministrativeFront)。以前把整个名硬写成国名，叛去后成了
                // "安西都护府苏丹国"。别的行政区照常按法理名加类型起名(明的南直隶、各布政使司)
                if (Protectorate(data.name))
                {
                    (string place, string back) = SplitProtectorate(data.name);
                    KingdomExtension.KingdomExtraData extra = province.GetOrCreate();
                    extra.admin_name = place;
                    extra.admin_back = back;
                    extra.admin_empire = empire.id;
                    extra.jimi_mode = (int)JimiMode.Jimi;
                    province.GetRegime()?.SetAllowDiplomacy(true);
                    EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(province);
                }
                else
                {
                    // 保存剧本行政名，不能下一轮按王国法理把河南改回中原、陕西改回关中。
                    KingdomExtension.KingdomExtraData extra = province.GetOrCreate();
                    extra.admin_name = data.name;
                    extra.admin_back = "";
                    extra.admin_empire = empire.id;
                    // 律令制的道、路、省：地名加政区类型的后缀，同游戏里自己设的道(见 DynastyNaming.CircuitPlace)；别的政体照剧本写的全名
                    if (province.AdministrativeFront(province.GetKingdomType(), out _, out _))
                        EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(province);
                    else province.SetKingdomName(data.Name);
                }
            }
        }
    }

    // 剧本列明的行政区里跟本区隔开的城(用户 2026-12-19 "很影响版图观感")：开局并一遍，规矩见 ProvinceExclaves(之后每年还有 InternalBoundarySystem 接着并)
    private static void FoldExclaves(Empire empire)
    {
        if (empire?.CoreKingdom?.capital == null || empire.CoreKingdom.capital.isRekt()) return;
        RefreshCityLists();
        int moved = ProvinceExclaves.Fold(empire, empire.GetProtectedDirectCityIds(), moved: (from, part, to) =>
            LogService.LogInfo($"[EmpireCraft][世界地图] {empire.GetEmpireName()} {from.data.name} 孤悬的 {string.Join("、", part.Select(city => city.GetCityName()))} 并进 {to.data.name}"));
        if (moved > 0) RefreshCityLists();
    }

    // 山西本有大同，明确的历史辖境不能因为一道边墙自动另立“大同省”。
    // 剧本 era 文件写明的行政区就是当年的建置，一律不拆(用户 2026-12-11 "优先省会"：以前没有边界数据的照拆，明山西拆出"代北省"、
    // 陕西拆出"宁夏后卫省"、唐关内道拆出"鄜州道"、魏雍州凉州各拆两半)；按共用省界推算的行政区(autoDivisions)仍隔墙分设。
    private static List<List<City>> DivisionParts(string polity, WorldMapDivision data, List<City> cities)
    {
        bool scripted = _scriptedDivisions.ContainsKey(data);
        bool bounded = scripted || data.boundary is { Count: > 0 } ||
            WorldMapAdministrativeBoundaries.For(_era, polity, (data.name ?? "").Split('|')[0]).Count > 0;
        if (bounded) return new List<List<City>> { cities };
        // 只按长城分，不按台地分(用户 2026-12-11 "优先省会"：金京兆府路隔着黄土台地边缘拆成"关中""京兆府路"两省，路名给了陕北那块、
        // 治所成了绥德州)；治所(排第一的城)那一组排第一，接着用本路的名，别的组按城数
        List<List<City>> parts = FrontierWalls.Split(cities, plateau: false);
        return parts.Take(1).Concat(parts.Skip(1).OrderByDescending(part => part.Count)).ToList();
    }

    // 都护府、长史府、都督府这类统辖羁縻州的(照中文名)
    private static bool Protectorate(string name)
    {
        string zh = (name ?? "").Split('|')[0];
        return zh.EndsWith("都护府") || zh.EndsWith("长史府") || zh.EndsWith("都督府");
    }

    // "安西都护府|Anxi Protectorate|安西都護府" → 地名"安西|Anxi|安西"；后缀是都护府的照政区类型起(空串)，
    // 长史府、都督府另记("长史府|Protectorate|長史府")。西语地名照英文去掉后缀的(拼音专名)，韩语去掉 도호부、장사부、도독부
    private static (string place, string back) SplitProtectorate(string name)
    {
        string[] parts = (name ?? "").Split('|');
        string zh = parts[0], en = parts.Length > 1 ? parts[1] : zh, tw = parts.Length > 2 ? parts[2] : zh;
        string ko = parts.Length > 4 ? parts[4] : "";
        string suffix = zh.Length > 3 ? zh.Substring(zh.Length - 3) : "";
        string Cut(string text, params string[] tails)
        {
            foreach (string tail in tails)
                if (text.EndsWith(tail) && text.Length > tail.Length) return text.Substring(0, text.Length - tail.Length).Trim();
            return text.Trim();
        }
        string enPlace = Cut(en, " Protectorate", " Chief Clerk", " Commandery");
        string place = Parts(Cut(zh, "都护府", "长史府", "都督府"), enPlace, Cut(tw, "都護府", "長史府", "都督府"),
            ko.Length > 0 ? enPlace : null, ko.Length > 0 ? Cut(ko, "도호부", "장사부", "도독부") : null);
        string back = suffix switch
        {
            "长史府" => "长史府|Protectorate|長史府|Protectorado|장사부",
            "都督府" => "都督府|Governorate|都督府|Gobernación|도독부",
            _ => ""
        };
        return (place, back);
    }

    // 剧本没写行政区的帝国：核心王国直辖的城按王国法理划出去(同行政区重组，见 AdministrationReorganizationSystem；
    // 重组要正统八十以上、不在打仗，开局的帝国多半够不上)，京畿(都城与主法理)留在直辖；行政区还是封国照各政体的规矩
    private static void Reorganize(Empire empire)
    {
        if (empire?.CoreKingdom == null || empire.isRekt() || empire.IsArchived()) return;
        Kingdom core = empire.CoreKingdom;
        HashSet<long> kept = empire.GetProtectedDirectCityIds();
        int made = 0;
        foreach (IGrouping<KingdomTitle, City> group in core.cities.ToList()
                     .Where(city => city != null && !city.isRekt() && city != core.capital && !kept.Contains(city.id) && city.hasTitle())
                     .GroupBy(city => city.GetTitle()).Where(group => group.Key != null && !group.Key.isRekt()).ToList())
        {
            foreach (City city in group) CityPopulationSystem.EnsureLeader(city);
            // 法理里隔着长城的城分设(见 FrontierWalls)：法理首府那片在前，别的几片是行政区就共用法理，是封国就不带法理
            List<List<City>> parts = FrontierWalls.Split(group.OrderBy(city => city == group.Key.title_capital ? 0 : 1));
            for (int part = 0; part < parts.Count; part++)
                if (empire.EstablishTerritorialDivision(parts[part], group.Key, part > 0) != null) made++;
        }
        LogService.LogInfo($"[EmpireCraft][世界地图] {empire.GetEmpireName()} 按王国法理划出 {made} 块(行政区或封国)，直辖留 {core.cities.Count} 城");
    }

    // 自成一国的殖民地设为宗主国的属地：类型照 dependency，国号"某属某地"(地名照 place，不写的从国名"某属"后面取)；
    // 派总督的属地，剧本写了总督的仍由他当总督
    private static void AnnexColony(PlannedPolity colony, PlannedPolity metropole)
    {
        Kingdom kingdom = colony.kingdom;
        if (kingdom?.data == null || kingdom.isRekt() || metropole.kingdom?.data == null || metropole.kingdom.isRekt() ||
            ColonySystem.IsColony(kingdom)) return;
        kingdom.GetOrCreate().scenario_dependent = false;
        Actor governor = colony.data.ruler != null ? colony.founder : null;
        int kind = DependencyKind(colony.data);
        Kingdom lessor = kind == ColonyState.Lease
            ? _scenarioRealms.TryGetValue(colony.data.lessor ?? "", out Kingdom found) ? found : null
            : null;
        ColonySystem.Annex(metropole.kingdom, kingdom, kind, PlaceOf(colony.data), lessor, colony.data.leaseYears);
        if (governor?.data != null && !governor.isRekt() && governor.isAlive() && governor.kingdom == kingdom && ColonySystem.HasGovernor(kind) &&
            ColonySystem.Of(kingdom) is { } state)
        {
            TransmigrantSystem.InstallRuler(kingdom, governor);
            state.governor_id = governor.data.id;
        }
    }

    private static int DependencyKind(WorldMapPolity data) => (data.dependency ?? "").Trim().ToLowerInvariant() switch
    {
        "company" => ColonyState.Company,
        "protectorate" => ColonyState.Protectorate,
        "dominion" => ColonyState.Dominion,
        "mandate" => ColonyState.Mandate,
        "lease" => ColonyState.Lease,
        _ => data.company ? ColonyState.Company : ColonyState.Governorate
    };

    // 地名：剧本写了 place 照它；国名是"某属某地"的取"某属"后面那段(简体、英文、繁体各取各的)
    private static string PlaceOf(WorldMapPolity data)
    {
        if (!string.IsNullOrWhiteSpace(data.place)) return data.place;
        static string Strip(string name) => !string.IsNullOrEmpty(name) && name.Length > 2 && (name[1] == '属' || name[1] == '屬') ? name.Substring(2) : name;
        return Parts(Strip(data.zh), data.en, Strip(string.IsNullOrEmpty(data.tw) ? data.zh : data.tw), data.es, data.ko);
    }

    // "简体|英文|繁体"，写了西语或韩语的再接"|西语|韩语"(没写的那段留空，取名时西语用英文、韩语用繁体)
    private static string Parts(string zh, string en, string tw, string es, string ko) =>
        string.IsNullOrEmpty(es) && string.IsNullOrEmpty(ko) ? $"{zh}|{en}|{tw}" : $"{zh}|{en}|{tw}|{es}|{ko}";

    private static void FoundColony(Kingdom metropole, WorldMapColony data, List<City> cities)
    {
        List<City> held = cities.Where(city => city.kingdom == metropole).ToList();
        if (held.Count == 0 || metropole.isRekt()) return;
        ColonySystem.Establish(metropole, held, data.company, data.Name);
    }

    // 神圣罗马：开局即持所在联合天下(罗马)的普世之名，再授神圣(教廷在就由教宗加冕，不在就自行加冕，见 PapacySystem.GrantHoly)
    private static void Hallow(Empire empire, EmpireCore lead)
    {
        // 金玺诏书以后开局的先改选帝制(见 HolyRomanSystem.GoldenBullAtStart)
        HolyRomanSystem.GoldenBullAtStart(empire, _era?.year ?? 0);
        if (empire?.data == null || empire.isRekt() || lead == null) return;
        RealmNamingSystem.GrantUniversalAtStart(empire, lead);
        PapacySystem.GrantHoly(empire, crownFirst: true);
        WesternTitles.OnScenarioHallowed(empire);
    }

    #endregion

    // 临高剧本：穿越者在剧本指定的城(临高)旁降临，走穿越降临权能同一套(见 TransmigrantSystem.Land)
    private static void LandTransmigrants(City site)
    {
        WorldTile tile = site?.getTile();
        if (tile == null) return;
        string error = TransmigrantSystem.Land(tile, out Kingdom _);
        if (error != null) LogService.LogWarning($"[EmpireCraft][世界地图] 穿越者没能降临: {NeoModLoader.General.LM.Get(error)}");
    }

    // 天下：剧本的帝国法理按分组(cities.json 的 tx)并成联合天下——华夏七法理同属中华、游牧诸法理同属草原、
    // 阿拉伯波斯埃及同属阿拉伯、拉丁欧洲同属罗马、斯拉夫诸法理同属斯拉夫……；以据城最多的法理作主，按剧本给名；
    // 锁定(年度自动并分不再动它，见 TianxiaSystem.AutoArrange)。另写了 tianxia 的(西域兼属中华与阿拉伯)兼属所写的天下。
    // 中华与草原只在长城一线兼属(用户 10-29 "中华和草原的天下重叠也太大了")：漠南(晋兼收)、河套、辽东、河西、河湟(秦兼收)
    // 两边的帝国法理都算，漠北、准噶尔、满洲、卫藏不再整块挂进中华
    private static readonly Dictionary<string, EmpireCore> _tianxiaLeads = new();

    private static void ArrangeTianxia()
    {
        _tianxiaLeads.Clear();
        foreach (IGrouping<string, (WorldMapCore data, EmpireCore core)> group in _cores
                     .Where(entry => entry.core != null && !string.IsNullOrEmpty(entry.data.group)).GroupBy(entry => entry.data.group))
        {
            EmpireCore lead = group.Select(entry => entry.core)
                .OrderBy(core => SubTianxia.Native(core)).ThenByDescending(core => EmpireCoreManager.GetCities(core).Count).ThenBy(core => core.id).First();
            Guard($"天下 {group.Key}", () =>
            {
                if (TianxiaSystem.Lead(lead) != lead) TianxiaSystem.Leave(lead);
                foreach ((WorldMapCore _, EmpireCore core) in group)
                    if (core != lead && TianxiaSystem.Lead(core) != lead)
                    {
                        if (TianxiaSystem.Lead(core) != core) TianxiaSystem.Leave(core);
                        TianxiaSystem.Join(core, lead);
                    }
                lead.tianxia_locked = true;
            });
            if (WorldMapData.TianxiaNames.TryGetValue(group.Key, out string name)) TianxiaSystem.Rename(lead, WorldMapData.PickParts(name));
            _tianxiaLeads[group.Key] = lead;
        }
        foreach ((WorldMapCore data, EmpireCore core) in _cores)
            foreach (string id in data.tianxia)
                if (_tianxiaLeads.TryGetValue(id, out EmpireCore target) && TianxiaSystem.Lead(core) != target)
                    Guard($"{data.id} 兼属天下 {id}", () => DeJureShareSystem.ShareTianxia(core, target, true));
    }

    // 世界地图开局的世界法则：简化铭牌、城市不毁、地块固定(关原版边界侵蚀与领土扩张，开局按地形铺好的辖地不再变)
    private static void SetupLaws()
    {
        SetLaw("empirecraft_law_simplify_nameplates", true);
        SetLaw("empirecraft_law_prevent_city_destroy", true);
        SetLaw("world_law_border_stealing", false);
        SetLaw("world_law_kingdom_expansion", false);
    }

    private static void SetLaw(string id, bool value)
    {
        WorldLaws laws = World.world.world_laws;
        if (laws?.dict == null || !laws.dict.TryGetValue(id, out PlayerOptionData option)) return;
        option.boolVal = value;
        laws.updateCaches();
    }

    #endregion
}
