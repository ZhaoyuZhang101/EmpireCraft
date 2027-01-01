using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 后勤补给(每月，CorpsSystem 月度结算里逐国调用，先于休整与补员)：
//   · 补给线(0~1)：从军所在的地块往后方找一条运粮的路，到最近的己方(含友军)城为止，沿途每块地折损一点——
//     有路的地块折损小(路越好越小)，路外大，山地、丛林、沼泽、沙漠、雪原的路外再加重；己方控制区折损最小、无主地次之；
//     敌军控制的地块只有阵地前沿两块能穿过；本国过不去的无人区(见 WildernessPassage，用户 2026-10-29)不经过，有路的、
//     惯走的照走，军困在无人区里的(区域刚划出来时)可以经无人区运出去；
//     找不到这样的路(被围、孤军深入、后路被截断)就是补给线被切断，补给为 0；
//     海外靠海路：补给线可以到这片陆地上本国船到得了的岸边(己方控制、无主地或军脚下的海滩，从海上卸粮，见 SeaLanding)，
//     最多七成五，超出舰种航程只剩四成；岸外海区都被敌方制海截断、或走不到岸边为 0；在船上八成；
//     粮草官按治事加成(每点 +1%，最多 +20%，被围的不加)；就地征粮期间在敌境的军 +35%；
//   · 军粮：各军按人头每月吃粮(每户每年 1.25 份，与百姓同一尺度；粮草官按治事省一些)，
//     就地征粮期间在敌城的军先从所在敌城征(那座城每月掉稳定)；其余就近调粮——先从离这支军最近的几座本国城
//     口粮线(每户一份)以上的余粮里调，再从全国各城的余粮里调，还不够向各城征发(见 RationRules)，最后才开国家粮仓；
//     粮道断了的军调不到。调不够的先吃随军带的粮，带的吃完了才按缺口口粮不足；
//   · 效果：战力 × (0.35 + 0.65×补给)(见 FrontSystem)，补给线被切断战力只剩三成五(随军粮吃完以前按五成补给算)；补给不到五成组织度不恢复反而下降，
//     也补不上兵(见 CorpsSystem)；补给线被切断、恢复时记入纪事；
//     交战时口粮不足、或补给不到三成又没有随军粮就减员，每月至多 8%(按缺多少)；太平时缺粮只掉组织度；
//   · 就地征粮是统帅的决议(见 PlotAsset war_forage)：交战中缺粮、或三分之一以上的军在敌境时，统帅发起，为期半年。
public static partial class LogisticsSystem
{
    private const float RationPerHouseholdYear = 1.25f;
    // 就近调粮的城数
    private const int NearbyGranaries = 3;
    // 补给线：敌占的阵地前沿能穿过几块；最多找多远、展开几块
    private const int FrontlineDepth = 2, MaxSupplyDepth = 30, MaxSupplySearch = 1500;
    // 每块地的折损：己方控制区、无主地、敌占前沿；有路时按路的等级再减，山地等路外再加重
    private const float FriendlyLoss = 0.04f, NeutralLoss = 0.1f, EnemyLoss = 0.25f, RoadShare = 0.3f, RoughLoss = 1.5f;
    private const float OverseasCap = 0.75f, OutOfRange = 0.4f, AtSea = 0.8f;
    private const float ForageBonus = 0.35f;
    public const int ForageMonths = 6;
    private const float ForageStability = 4f;
    public const string ForagePlot = "war_forage";
    // 原版一个月是 5 个世界秒(见 Date.getMonthsSince)
    private const double SecondsPerMonth = 5d;

    // 战力：补给满时不打折，补给线被切断时只剩三成五
    public static float AttackFactor(CorpsData corps) => 0.35f + 0.65f * RationRules.Config.Fighting(corps?.supply ?? 1f, corps != null && corps.larder > 0f);

    public static bool Foraging(Kingdom kingdom)
    {
        Kingdom realm = FrontSystem.Realm(kingdom);
        double until = realm?.data == null ? -1d : realm.GetOrCreate().forage_until;
        return until > 0d && World.world != null && World.world.getCurWorldTime() < until;
    }

    // 一国一月的补给结算里：各控制方与本国的关系(友、敌、都不是、许本国借道)只判一次；同一块地、同样走不走海路的补给线只找一次
    // (几支军常挤在同一块地上)。都只在这一国这一次结算里有效。许借道的地运粮按本方的地折损，但不是粮源(见 MilitaryAccessSystem)
    private const sbyte RelationFriendly = 1, RelationHostile = 2, RelationNeither = 3, RelationAccess = 4;
    private static readonly Dictionary<long, sbyte> Relations = new();
    private static readonly Dictionary<int, float> SupplyByZone = new();

    private static sbyte Relation(Kingdom kingdom, Kingdom other)
    {
        if (other == null) return RelationNeither;
        if (Relations.TryGetValue(other.id, out sbyte known)) return known;
        sbyte relation = FrontSystem.Friendly(kingdom, other) ? RelationFriendly
            : FrontSystem.Hostile(kingdom, other) ? RelationHostile
            : MilitaryAccessSystem.Grants(other, kingdom) ? RelationAccess : RelationNeither;
        Relations[other.id] = relation;
        return relation;
    }

    // months：降频时一回结几个月(见 CorpsSystem.DueMonths)——补给线找一次，被围、粮耗、损耗按月补跑
    public static void MonthTick(Kingdom kingdom, int months = 1)
    {
        List<CorpsData> list = CorpsSystem.Of(kingdom);
        if (list.Count == 0) return;
        bool foraging = Foraging(kingdom);
        float bonus = WarCommandSystem.QuartermasterSupply(kingdom);
        Relations.Clear();
        SupplyByZone.Clear();
        // 各步分开计时(性能诊断日志"军团·后勤"单次峰值两百多毫秒，看是哪一步)
        using (FrameProfiler.Measure("后勤·补给线"))
            foreach (CorpsData corps in list)
            {
                float supply = Supply(kingdom, corps, foraging);
                bool wasCut = corps.supply <= 0f;
                corps.supply = supply <= 0f ? 0f : Mathf.Min(1f, supply + bonus);
                // 被围的军另有军报(见 EncirclementSystem)
                if (wasCut != corps.supply <= 0f && !corps.embarked && corps.pocket_months <= 0)
                    FrontSystem.Log(kingdom, string.Format(LM.Get(wasCut ? "corps_log_supply_restored" : "corps_log_supply_cut"),
                        CorpsSystem.Name(corps)));
            }
        Relations.Clear();
        SupplyByZone.Clear();
        for (int month = 0; month < Math.Max(1, months); month++)
        {
            using (FrameProfiler.Measure("后勤·被围")) EncirclementSystem.Monthly(kingdom, list);
            using (FrameProfiler.Measure("后勤·调粮")) Feed(kingdom, list, foraging);
            using (FrameProfiler.Measure("后勤·损耗")) Attrition(kingdom, list);
        }
        // 官军扰民：驻扎、路过的本国之城(见 TroopConduct)
        using (FrameProfiler.Measure("后勤·扰民")) TroopConduct.Month(kingdom, list, months);
        if (FrontSystem.Realm(kingdom) == kingdom) TryForage(kingdom);
    }

    private static float Supply(Kingdom kingdom, CorpsData corps, bool foraging)
    {
        if (corps.embarked) return AtSea;
        TileZone zone = CorpsSystem.Zone(corps);
        if (zone == null) return 1f;
        // 海外：补给走海路，从这片陆地上本国船到得了的岸边卸粮(见 SupplyLine、SeaLanding.Reachable)。
        // 以前看军脚下那座城临不临海，海外的军一进内陆城的地块就算断了补给(玩家反馈"殖民地要等陆地连上了才打得动")
        City home = CorpsSystem.Home(corps);
        Dictionary<int, int> sea = null;
        if (home != null && !CorpsSystem.SameLand(zone, home.getTile()?.zone)) sea = SeaLanding.Reachable(kingdom);
        // 补给线只看起点与走不走海路(海路、航程每国一样)
        int key = zone.id * 2 + (sea != null ? 1 : 0);
        if (!SupplyByZone.TryGetValue(key, out float supply))
        {
            supply = SupplyLine(kingdom, zone, sea, NavySystem.MaxRange(kingdom));
            SupplyByZone[key] = supply;
        }
        Kingdom controller = FrontSystem.Controller(zone);
        if (foraging && supply > 0f && controller != null && Relation(kingdom, controller) == RelationHostile)
            supply = Mathf.Min(1f, supply + ForageBonus);
        return supply;
    }

    // 补给线最短路的工作数组(按地块编号，记趟次不清空)与堆：以前每找一次新建三个字典、集合和一个列表
    private static int _pass, _closedCount;
    private static int[] _seen = new int[0], _closed = new int[0], _steps = new int[0];
    private static float[] _cost = new float[0];
    // 画粮道时才记：各块地从哪块过来、粮从哪块起运；看断在哪里时敌军占着的地也照走(见 LogisticsSystem.Route)
    private static int[] _from = new int[0];
    private static bool _tracing, _throughEnemy;
    private static TileZone _origin;
    private static readonly List<(float key, TileZone zone)> Open = new();

    private static void BeginPass()
    {
        int size = World.world?.zone_calculator?.zones?.Count ?? 0;
        if (_seen.Length < size) Grow(size);
        _closedCount = 0;
        Open.Clear();
        if (++_pass < int.MaxValue) return;
        Array.Clear(_seen, 0, _seen.Length);
        Array.Clear(_closed, 0, _closed.Length);
        _pass = 1;
    }

    private static void Grow(int size)
    {
        Array.Resize(ref _seen, size);
        Array.Resize(ref _closed, size);
        Array.Resize(ref _steps, size);
        Array.Resize(ref _cost, size);
        Array.Resize(ref _from, size);
    }

    private static void Reach(TileZone zone, float cost, int steps)
    {
        if (zone.id >= _seen.Length) Grow(zone.id + 1);
        _seen[zone.id] = _pass;
        _cost[zone.id] = cost;
        _steps[zone.id] = steps;
    }

    private static bool Closed(TileZone zone) => zone.id < _closed.Length && _closed[zone.id] == _pass;

    // 补给线：从军所在的地块往后方找折损最小的运粮路线，到最近的己方(含友军)城为止(海外还可以到沿岸，按海路封顶)；
    // 返回沿途剩下的几成，找不到为 0(被切断)。按每块折损取对数做最短路。
    // 海外(sea 不为空：本国的船能到的海区 → 航线经过几个海区)：卸粮的岸边要是己方控制、无主地，或军脚下的那片海滩，
    // 外面的海区本国的船到得了；航线在舰种航程内七成五，超出只剩四成
    private static float SupplyLine(Kingdom kingdom, TileZone start, Dictionary<int, int> sea, int range)
    {
        float Source(TileZone zone)
        {
            City city = zone.city;
            if (city?.data != null && !city.isRekt() && city.getTile()?.zone == zone &&
                Relation(kingdom, city.kingdom) == RelationFriendly)
                return 1f;
            if (sea == null || sea.Count == 0) return 0f;
            if (zone != start && FrontSystem.Controller(zone) is Kingdom holder && Relation(kingdom, holder) != RelationFriendly)
                return 0f;
            // 岸外的海区(同 SeaLanding.Waters，不另建列表)
            if (SeaRegionSystem.IsSea(zone)) return 0f;
            int hops = int.MaxValue;
            foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
                if (SeaRegionSystem.Of(next) is { } region && sea.TryGetValue(region.Id, out int count) && count < hops)
                    hops = count;
            return hops == int.MaxValue ? 0f : hops <= range ? OverseasCap : OutOfRange;
        }
        float here = Source(start);
        _origin = here > 0f ? start : null;
        if (here >= 1f) return 1f;
        // 无人区：本国过不去的不进；起点就在里面的可以在无人区里接着走，好运出去
        bool wild = WildernessPassage.Active;
        int way = WildernessPassage.Way(kingdom);
        BeginPass();
        Reach(start, 0f, 0);
        Open.Add((0f, start));
        float best = here;
        while (Open.Count > 0 && _closedCount < MaxSupplySearch)
        {
            (float key, TileZone zone) = (Open[0].key, CorpsSystem.PopMin(Open));
            // 再往外走剩下的不会比已找到的多
            if (Mathf.Exp(-key) <= best) break;
            if (Closed(zone)) continue;
            if (zone.id >= _closed.Length) Grow(zone.id + 1);
            _closed[zone.id] = _pass;
            _closedCount++;
            int depth = _steps[zone.id];
            if (zone != start)
            {
                float source = Source(zone);
                if (source > 0f)
                {
                    float brought = Mathf.Exp(-key) * source;
                    if (brought > best) _origin = zone;
                    best = Mathf.Max(best, brought);
                    continue;
                }
            }
            if (depth >= MaxSupplyDepth) continue;
            foreach (TileZone next in zone.neighbours_all ?? Array.Empty<TileZone>())
            {
                if (next == null || Closed(next) || SeaRegionSystem.IsSea(next) || TerrainSystem.Impassable(next) ||
                    !TerrainSystem.Crossable(zone, next)) continue;
                if (wild && !WildernessPassage.Open(next, way) && WildernessPassage.Open(zone, way)) continue;
                float loss = Loss(kingdom, next, depth + 1);
                if (loss >= 1f) continue;
                float total = key - Mathf.Log(1f - loss);
                if (next.id < _seen.Length && _seen[next.id] == _pass && _cost[next.id] <= total) continue;
                Reach(next, total, depth + 1);
                if (_tracing) _from[next.id] = zone.id;
                CorpsSystem.PushHeap(Open, (total, next));
            }
        }
        Open.Clear();
        return best;
    }

    // 运粮经过这块地折损几成；敌占的地块只有阵地前沿几块能穿过(否则返回 1，走不通)
    private static float Loss(Kingdom kingdom, TileZone zone, int depth)
    {
        Kingdom controller = FrontSystem.Controller(zone);
        float loss;
        sbyte relation = Relation(kingdom, controller);
        if (controller == null) loss = NeutralLoss;
        else if (relation is RelationFriendly or RelationAccess) loss = FriendlyLoss;
        else if (relation == RelationHostile)
        {
            if (depth > FrontlineDepth && !_throughEnemy) return 1f;
            loss = EnemyLoss;
        }
        else loss = NeutralLoss;
        // 没拿下的城堡出来截粮：路外路上都一样(见 CastleSystem)
        float raid = CastleSystem.SupplyLoss(kingdom, zone);
        int grade = RoadNetwork.RoadGrade(zone);
        if (grade > 0) return loss * RoadShare * (1.25f - 0.15f * grade) + raid;
        bool rough = TerrainSystem.Of(zone) is FrontTerrain.Mountain or FrontTerrain.Jungle or FrontTerrain.Swamp or
            FrontTerrain.Desert or FrontTerrain.Snow or FrontTerrain.Plateau;
        return Mathf.Min(0.9f, (rough ? loss * RoughLoss : loss) + raid);
    }

    private static float Ration(CorpsData corps)
    {
        int perSlot = CityPopulationSystem.PeoplePerSlot(CorpsSystem.Home(corps));
        return Mathf.Max(0f, corps.strength) / Mathf.Max(1, perSlot) * RationPerHouseholdYear / 12f;
    }

    private static void Feed(Kingdom kingdom, List<CorpsData> list, bool foraging)
    {
        float saving = WarCommandSystem.QuartermasterSaving(kingdom);
        RationRules rules = RationRules.Config;
        bool war = CorpsSystem.IsAtWar(kingdom);
        float total = 0f, remaining = 0f;
        // meal：这个月自己吃的；want：连补随军粮一共要的；need：就地征、就近调过以后还缺的
        var pending = new List<(CorpsData corps, float need, float want, float meal)>();
        foreach (CorpsData corps in list)
        {
            // 边镇屯田，口粮自给一部分(见 BorderPostSystem)
            float need = Ration(corps) * (1f - saving) * BorderPostSystem.RationFactor(corps);
            total += need;
            corps.rations = 1f;
            if (corps.larder < 0f) corps.larder = rules.larder_months;
            if (need <= 0f) continue;
            float meal = need;
            // 就地征粮：在敌城的军先从所在城征
            City city = foraging && !corps.embarked ? CorpsSystem.Zone(corps)?.city : null;
            if (city?.data != null && !city.isRekt() && FrontSystem.Hostile(kingdom, city.kingdom))
            {
                int taken = PopulationEconomySystem.TakeFood(city, Mathf.CeilToInt(need));
                if (taken > 0)
                {
                    CityStabilityData state = CityStabilitySystem.State(city);
                    if (state != null) state.stability = Mathf.Max(0f, state.stability - ForageStability);
                }
                need = Mathf.Max(0f, need - taken);
            }
            if (need <= 0f) continue;
            // 粮道断了，家里的粮运不过去：吃随军带的
            if (rules.use_larder && corps.supply <= 0f && !corps.embarked)
            {
                corps.rations = rules.Eat(1f - need / meal, ref corps.larder);
                continue;
            }
            // 顺带补随军粮
            float refill = meal * rules.Refill(corps.larder);
            need += refill;
            // 就地征到的也算在里面，不然在敌城吃了一半的军，家里补足了另一半仍算挨饿
            float want = meal + refill;
            // 就近调粮：离这支军最近的几座本国城的余粮
            TileZone at = CorpsSystem.Zone(corps);
            if (at != null && kingdom.cities != null)
                foreach (City near in CorpsSystem.NearestCities(kingdom, at, NearbyGranaries))
                {
                    float surplus = near.getTotalFood() - CityPopulationSystem.Households(near);
                    if (surplus < 1f) continue;
                    need -= PopulationEconomySystem.TakeFood(near, Mathf.FloorToInt(Mathf.Min(surplus, need)));
                    if (need < 1f) break;
                }
            // 不足一份的零头照旧算调到了
            if (need < 1f)
            {
                corps.larder += rules.Refill(corps.larder);
                continue;
            }
            pending.Add((corps, need, want, meal));
            remaining += need;
        }
        float supplied = 0f;
        // 先调各城余粮，还不够才开国家粮仓(以前反过来，军粮把粮仓吃空，赈灾、供京师都没有粮)
        if (remaining > 0f && kingdom.cities != null)
        {
            foreach (City city in kingdom.cities.Where(city => city?.data != null && !city.isRekt())
                         .OrderByDescending(city => city.getTotalFood() - CityPopulationSystem.Households(city)).ToList())
            {
                float surplus = city.getTotalFood() - CityPopulationSystem.Households(city);
                if (surplus < 1f) break;
                // 按整份调，末了不足一份的也调一份
                supplied += PopulationEconomySystem.TakeFood(city, Mathf.Min(Mathf.FloorToInt(surplus), Mathf.CeilToInt(remaining - supplied)));
                if (supplied >= remaining) break;
            }
        }
        // 各城存粮常年是 0(一入库就吃掉)：向各城征发，下回收成里实扣(见 PopulationEconomySystem.EatFood)
        if (supplied < remaining && rules.use_levy) supplied += Levy(kingdom, remaining - supplied, rules, war);
        // 国家粮仓只动保底以外的，生死存亡之战不留(见 GranarySystem.Spare)
        if (supplied < remaining && GranarySystem.Stock(kingdom) > 0f && GranarySystem.Enabled(kingdom))
            supplied += GranarySystem.Withdraw(kingdom, Mathf.Min(remaining - supplied, GranarySystem.Spare(kingdom, CorpsSystem.AllOut(kingdom))));
        float ratio = remaining <= 0f ? 1f : Mathf.Clamp01(supplied / remaining);
        foreach ((CorpsData corps, float need, float want, float meal) in pending)
        {
            // 调到的先吃，吃饱有余的补随军粮
            float got = want - need * (1f - ratio);
            float eaten = Mathf.Min(meal, got);
            if (rules.use_larder) corps.larder = Mathf.Min(rules.larder_months, corps.larder + (got - eaten) / meal);
            corps.rations = rules.Eat(eaten / meal, ref corps.larder);
        }
        var kingdomData = kingdom.GetOrCreate();
        kingdomData.war_food_need = total;
        kingdomData.war_food_short = Mathf.Max(0f, remaining - supplied);
    }

    // 向本国各城征军粮，按各城征得出的比例摊；返回征到多少
    private static readonly List<(CityPopulationData data, float most)> LevyRoom = new();

    private static float Levy(Kingdom kingdom, float need, RationRules rules, bool war)
    {
        if (need <= 0f || kingdom.cities == null) return 0f;
        bool allOut = war && CorpsSystem.AllOut(kingdom);
        LevyRoom.Clear();
        float room = 0f;
        foreach (City city in kingdom.cities)
        {
            if (city?.data == null || city.isRekt() || CityPopulationSystem.Get(city) is not { } data) continue;
            float most = rules.CityLevy(data.last_food_eaten, data.last_food_shortage, FrontSystem.SiegeRelief(city), war, allOut);
            // 欠着没扣的(几个月才结算一次)至多攒到两年的征额
            most = Mathf.Min(most, data.last_food_eaten * rules.LevyShare(war, allOut) * 2f - data.army_grain);
            if (most <= 0f) continue;
            LevyRoom.Add((data, most));
            room += most;
        }
        if (room <= 0f) return 0f;
        float share = Mathf.Min(1f, need / room);
        foreach ((CityPopulationData data, float most) in LevyRoom) data.army_grain += most * share;
        LevyRoom.Clear();
        return room * share;
    }

    private static void Attrition(Kingdom kingdom, List<CorpsData> list)
    {
        bool war = CorpsSystem.IsAtWar(kingdom);
        int starving = 0, exposed = 0;
        float frozen = 0f;
        WarWeather.Kind worst = WarWeather.Kind.Clear;
        foreach (CorpsData corps in list)
        {
            // 时令：严冬、雨季、酷暑在外打仗冻馁、染疫、缺水(见 WarWeather)
            float weather = war ? WarWeather.AttritionRate(kingdom, corps) : 0f;
            if (weather > 0f)
            {
                float dead = corps.strength * weather;
                CorpsSystem.Casualties(corps, dead);
                frozen += dead;
                exposed++;
                if (CorpsSystem.Zone(corps) is TileZone at) worst = WarWeather.KindOf(TerrainSystem.Of(at));
            }
            // 外来的军队在高寒高原上进攻(见 PlateauTributary)
            if (war && corps.task == "attack" && !corps.embarked)
                corps.org = Mathf.Max(0f, corps.org - PlateauTributary.OrgLoss(kingdom, CorpsSystem.Zone(corps)));
            RationRules rules = RationRules.Config;
            float severity = rules.Severity(corps.rations, corps.supply, corps.larder > 0f);
            // 骑士团的军宗教狂热，缺粮断供只受一半的损耗
            if (corps.order_id >= 0 && !CorpsSystem.IsBanner(corps)) severity *= 0.5f;
            if (severity <= 0.01f) continue;
            corps.org = Mathf.Max(0f, corps.org - rules.starve_org * severity);
            if (!war) continue;
            CorpsSystem.Casualties(corps, corps.strength * rules.starve_loss * severity);
            starving++;
        }
        if (starving > 0) FrontSystem.Log(kingdom, string.Format(LM.Get("corps_log_attrition"), starving));
        if (exposed > 0)
        {
            string text = string.Format(LM.Get("corps_log_weather"), exposed, WarWeather.Name(worst), CorpsSystem.ShortStrength(frozen));
            FrontSystem.Log(kingdom, text);
            // 冻死饿死的人多了才进战争纪事，一年至多一条
            if (frozen >= WeatherChronicleMen && (!WeatherChronicled.TryGetValue(kingdom.id, out int year) || year != Date.getCurrentYear()))
            {
                WeatherChronicled[kingdom.id] = Date.getCurrentYear();
                WarChronicle.RecordFor(kingdom, WarChronicle.Commander, text);
            }
        }
    }

    private const float WeatherChronicleMen = 500f;
    private static readonly Dictionary<long, int> WeatherChronicled = new();

    // 交战中缺粮、或三分之一以上能上阵的军在敌境时，统帅发起"就地征粮"
    private static void TryForage(Kingdom realm)
    {
        if (Foraging(realm) || !realm.hasEnemies()) return;
        // 统帅按人认(御驾亲征的君主可以没有实体)
        PersonView commander = WarCommandSystem.CommanderPerson(realm);
        if (!commander.Alive || Decisions.Schemes.Busy(commander)) return;
        if (!ForageWanted(realm)) return;
        // 统帅点名发起(谋划按人认，不付花费)。强令：战时统帅从全国挑(见 WarCommandSystem)，可以无官无族、不沾定义允许的身份，
        // 不强令就发不起；这样发起的只看换没换国(见 DecisionSystem.StillFit)
        Decisions.DecisionSystem.Start(commander, ForagePlot, forced: true);
    }

    private static bool ForageWanted(Kingdom realm)
    {
        if (realm.GetOrCreate().war_food_short > 0f) return true;
        List<CorpsData> list = CorpsSystem.Of(realm);
        if (list.Count == 0) return false;
        int abroad = list.Count(corps => CorpsSystem.Zone(corps) is TileZone zone &&
                                         FrontSystem.Controller(zone) is Kingdom controller && FrontSystem.Hostile(realm, controller));
        return abroad * 3 >= list.Count;
    }

    // 决议(谋划按人认，见 EmpireCraftPlotsAddition)：发起人须是本国统帅(按记下的统帅编号认，同 WarCommandSystem.Commander)，
    // 本国在打仗、还没在征粮。kingdom 为发起人的国
    public static bool CanForage(PersonView person, Kingdom kingdom, bool needy)
    {
        Kingdom realm = FrontSystem.Realm(kingdom);
        if (!person.Alive || realm?.data == null || realm.isRekt() || realm.GetOrCreate().war_commander_id != person.Id ||
            !realm.hasEnemies() || Foraging(realm)) return false;
        return !needy || ForageWanted(realm);
    }

    public static bool Forage(PersonView person, Kingdom kingdom)
    {
        if (!CanForage(person, kingdom, needy: false)) return false;
        Kingdom realm = FrontSystem.Realm(kingdom);
        realm.GetOrCreate().forage_until = World.world.getCurWorldTime() + ForageMonths * SecondsPerMonth;
        TranslateHelper.LogEventMessage(string.Format(LM.Get("war_forage_ordered"), realm.GetKingdomName(),
            WarCommandSystem.TitleOf(realm), person.Name), realm);
        return true;
    }
}
