using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 无小人模式的国家移民：月度决策、局部搜索分帧续跑、提交只在主线程执行。
// 选址搜索：通达层开着时(用户 2026-11-06 同意"先信息类、再贸易迁徙"，见 ConnectivitySystem)不再按地块层数(8 层)，
//   按走过去的地形阻力(TerrainResistance.Step：平原 1、山 4、过河 +2、有路减半，政令过不去的无人区不走)做最短路，
//   预算 settle_budget(16)以内；离原城至少 settle_min_cost(官办 5、自发 2)；评分里的远近按成本扣。没开时照旧按层数。
public static class StateSettlementSystem
{
    private sealed class Search
    {
        public readonly Queue<(TileZone zone, int depth)> queue = new();
        public readonly HashSet<int> seen = new();
        // 按成本的最短路(见类头)：待走的地块与已知最低成本；weighted 为假时照旧按层数
        public readonly MinHeap<TileZone> open = new();
        public readonly Dictionary<int, float> best = new();
        public bool weighted;
        public readonly List<(TileZone zone, int score)> candidates = new();
        public readonly Dictionary<int, int> terrainScores = new();
        public SettlementSeaSearch sea;
        public readonly Dictionary<int, SettlementSeaSearch.Candidate> seaCandidates = new();
        public readonly Random random;

        public Search(int seed) { random = new Random(seed); }
    }

    private static readonly Dictionary<long, Search> Searches = new();
    private static readonly Queue<long> PendingSearches = new();
    public static bool CreatingCity { get; private set; }

    public static Kingdom FundingRealm(Kingdom owner)
    {
        if (owner == null || owner.isRekt()) return null;
        Kingdom core = owner.GetEmpire()?.CoreKingdom;
        return core != null && !core.isRekt() && !AncientWarfareCompatibility.Owns(core) &&
               owner.IsAdministrativeKingdomType() && !owner.HasMainTitle() ? core : owner;
    }

    private static StateSettlementData Data(Kingdom payer) =>
        payer.GetOrCreate().settlement ??= new StateSettlementData();

    private static IEnumerable<City> Cities(Kingdom payer)
    {
        foreach (City city in payer.cities)
            if (ValidCity(city) && city.kingdom == payer) yield return city;
        var members = payer.GetEmpire()?.kingdoms_list;
        if (members == null) yield break;
        foreach (Kingdom member in members)
        {
            if (member == null || member == payer || member.isRekt() || FundingRealm(member) != payer ||
                AncientWarfareCompatibility.Owns(member)) continue;
            foreach (City city in member.cities)
                if (ValidCity(city) && city.kingdom == member) yield return city;
        }
    }

    private static bool ValidCity(City city) => city?.data != null && !city.isRekt() &&
        !AncientWarfareCompatibility.OwnsObject(city) && city.getTile() != null;

    internal static IEnumerable<City> ExpansionCities(Kingdom payer)
    {
        Empire empire = payer.GetEmpire();
        if (empire == null || empire.CoreKingdom != payer)
        {
            foreach (City city in Cities(payer)) yield return city;
            yield break;
        }
        // 帝国主导时也等待已有封国的城市长满，不能只看核心就连续新建封国。
        foreach (Kingdom member in empire.kingdoms_list.Concat(new[] { payer }).Distinct())
        {
            if (member == null || member.isRekt() || member.GetEmpire() != empire || AncientWarfareCompatibility.Owns(member)) continue;
            foreach (City city in member.cities)
                if (ValidCity(city) && city.kingdom == member) yield return city;
        }
    }

    private static bool AllCitiesAtLimit(Kingdom payer) => ModClass.CITY_MAX_ZONES <= 0 ||
        ExpansionCities(payer).All(city => StateSettlementRules.AtZoneLimit(city.zones.Count, ModClass.CITY_MAX_ZONES));

    private static bool PopulationMode => CityPopulationSystem.AbstractPopulationEnabled && !ModClass.IS_CLEAR;
    private static bool Enabled => PopulationMode &&
        WorldLawLibrary.world_law_kingdom_expansion.isEnabled();

    // 建城人只给原版建城提供物种、文化的底子(不派人、不看人在哪)：源城城主的实体，没有就君主的实体。
    // 纯净地图下城主、君主多是没有实体的纯数据人(见 CityLeaders、KingdomRulers)，这里常是空的——
    // 所以挑源城、选址、筹备各步只问"有没有建城人"(HasFounder，按人认，不落成)，真要建城那一刻才 TakeFounder
    private static Actor FounderBody(Kingdom owner, City source)
    {
        Actor actor = source?.LeaderBody();
        if (actor == null || actor.isRekt() || !actor.isAlive() || actor.kingdom != owner) actor = owner?.RulerBody();
        return actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.kingdom == owner ? actor : null;
    }

    // 有没有建城人：有现成的实体，或者城主/君主是纯数据人(到时候从源城人口里落成一位随迁的)。
    // 以前这里只认实体，城主、君主都改纯数据以后两样都是空，各国就不再自己建新城了
    private static bool HasFounder(Kingdom owner, City source)
    {
        if (owner == null || source == null) return false;
        if (FounderBody(owner, source) != null) return true;
        return (CityLeaders.DataMode(source) || KingdomRulers.DataMode(owner)) &&
               (source.HasLeaderPerson() || owner.HasRulerPerson());
    }

    // 选址时拿谁的亚种核对"这种地貌能不能定居"(只有带地貌限制的亚种才分得出)：现成建城人的；没有就源城还在地图上的人的
    // (纯数据人不记亚种)；都取不到给空，不核对(同原版无城主时，见 CityExpansionPatch.SettlerSubspecies)。
    // 选址到建城始终用这一个口径，不拿建城那一刻落成的人的亚种再核，免得选好的地到头来又被否掉、周而复始
    private static Subspecies Settlers(Kingdom owner, City source)
    {
        Subspecies own = FounderBody(owner, source)?.subspecies;
        if (own != null) return own;
        try { return source?.getMainSubspecies(); }
        catch { return null; }
    }

    // 真要建城这一刻取一个实体：现成的直接用(how = 0)；没有就从源城人口里落成一位官员(how = 1，同神力建城
    // CityPlacementSystem.Found、殖民 ColonySystem.Arrive；原版建城只读他的物种、文化、名字，建完并回源城)，不惊动君主；
    // 实在落成不了才请君主出面(how = 2，落成在都城，建完回都城并回)。用完交给 ReleaseFounder
    private static Actor TakeFounder(Kingdom owner, City source, out int how)
    {
        how = 0;
        Actor actor = FounderBody(owner, source);
        if (actor != null || !HasFounder(owner, source)) return actor;
        bool Fits(Actor candidate) => candidate?.data != null && !candidate.isRekt() && candidate.isAlive() &&
                                      candidate.kingdom == owner && candidate.subspecies != null;
        if (CityPopulationSystem.AbstractPopulationEnabled)
        {
            actor = CityPopulationSystem.SpawnOfficial(source, owner);
            if (Fits(actor)) { how = 1; return actor; }
            if (actor?.data != null && !actor.isRekt()) CityPopulationSystem.DisbandIntoPopulation(actor, source);
        }
        actor = KingdomRulerSummon.Take(owner, Fits, out bool fresh);
        if (actor != null) how = fresh ? 2 : 0;
        return actor;
    }

    private static void ReleaseFounder(Actor actor, int how, Kingdom owner, City source)
    {
        if (how == 0 || actor?.data == null || actor.isRekt() || !actor.isAlive()) return;
        if (how == 1)
        {
            CityPopulationSystem.DisbandIntoPopulation(actor, source);
            return;
        }
        City capital = owner?.capital;
        if (capital?.data != null && !capital.isRekt() && actor.city != capital) actor.joinCity(capital);
        KingdomRulerSummon.Release(actor, true);
    }

    private static bool SafeCity(City city)
        => SafetyReason(city) == null;

    private static string SafetyReason(City city, bool spontaneous = false)
    {
        if (!ValidCity(city) || city.kingdom == null) return "unsafe";
        // 自发迁民正是为了离开饥荒、拥挤或战乱，不要求原居地先恢复安全与富足。
        if (spontaneous) return null;
        if (city.kingdom.hasEnemies() ||
            city.GetOrCreate().OccupiedStatus?.Count > 0) return "unsafe";
        if (city.units?.Any(actor => actor != null && !actor.isRekt() && actor.isAlive() &&
                actor.hasTrait("plague")) == true) return "unsafe";
        return CityPopulationSystem.GetGrowthFactors(city).Famine ? "famine" : null;
    }

    public static void Check(Kingdom owner)
    {
        if (!PopulationMode || owner == null || owner.isRekt() || owner.wild || AncientWarfareCompatibility.Owns(owner)) return;
        Kingdom payer = FundingRealm(owner);
        if (payer == null || payer.wild) return;
        StateSettlementData state = Data(payer);
        double now = World.world.getCurWorldTime();
        if (state.last_checked >= 0d && now >= state.last_checked && Date.getMonthsSince(state.last_checked) < 1) return;
        state.last_checked = now; // 行政区共用核心的项目和月度限额。
        StateSettlementProject project = state.project;
        if ((project == null || project.city < 0L && !project.committing) && CityResettlementSystem.Request(payer, state))
        {
            if (project != null) Cancel(payer, state, "resettling");
            ReserveForProject(state, 0);
            state.status = state.resettlement?.journey?.overseas == true ? "resettlement_sailing" : "resettling";
            return;
        }
        if (!Enabled)
        {
            if (project?.city >= 0L || project?.committing == true) Complete(payer, state);
            return;
        }
        // 未支付的官办计划让位给实际迁民；但已经选好地点、开始筹备的，只让位给逃荒、避战的难民
        // (住房拥挤、缺岗的迁民同样要筹备，顶掉官办计划只会让筹备从头再来)
        if (project == null || !project.spontaneous && project.city < 0L && !project.committing)
        {
            bool planning = project != null && project.zone >= 0;
            City source = Cities(payer).FirstOrDefault(city => SpontaneousCause(city) is string cause &&
                (!planning || cause == "famine" || cause == "war") &&
                CityPopulationSystem.CivilianBackground(city) >= 1f && HasFounder(city.kingdom, city));
            if (source != null)
            {
                // 未支付的官办计划让位给实际迁民；已创建的城市继续原有恢复流程。
                if (project != null) Cancel(payer, state, "changed");
                project = new StateSettlementProject { owner = source.kingdom.id, source = source.id,
                    spontaneous = true, cause = SpontaneousCause(source) };
                state.project = project;
                ReserveForProject(state, 0);
            }
        }
        if (project != null)
        {
            ReserveForProject(state, project.paid ? 0 : project.gold);
            Kingdom landOwner = World.world.kingdoms.get(project.owner);
            City source = World.world.cities.get(project.source);
            // 已经创建的项目必须完成记账，不能因为关闭法则或爆发战争留下免费城市。
            if (project.city >= 0L || project.committing) { Complete(payer, state); return; }
            if (!project.spontaneous && payer.hasEnemies()) { state.status = "unsafe"; return; }
            if (landOwner == null || landOwner.isRekt() || FundingRealm(landOwner) != payer ||
                !ValidCity(source) || source.kingdom != landOwner)
            { Cancel(payer, state, "changed"); return; }
            if (!project.spontaneous && !AllCitiesAtLimit(payer))
            { Cancel(payer, state, "expanding"); return; }
            string safety = SafetyReason(source, project.spontaneous);
            if (safety != null) { state.status = safety; return; }
            if (project.spontaneous && !Prepare(payer, project, source, null, out string migrationReason))
            { Cancel(payer, state, migrationReason); return; }
            if (project.zone < 0) { QueueSearch(payer, source); return; }
            TileZone target = World.world.zone_calculator.getZoneByID(project.zone);
            if (!HasFounder(landOwner, source)) { Cancel(payer, state, "land"); return; }
            if (!ValidSite(project, target, source, Settlers(landOwner, source), out string siteReason))
            { Cancel(payer, state, siteReason); return; }
            if (!Ready(project))
            { state.status = project.overseas ? "sailing" : "planning"; return; }
            if (!Prepare(payer, project, source, target, out string reason))
            {
                if (reason == "funds") ReserveForProject(state, project.gold);
                state.status = reason; return;
            }
            ReserveForProject(state, project.gold);
            Complete(payer, state);
            return;
        }
        if (payer.hasEnemies()) { state.status = "unsafe"; return; }
        City lastCity = World.world.cities.get(state.last_city);
        // 只等待本系统上次建立的城安置，不因别的旧城人少而锁死全国。
        if (ValidCity(lastCity) && (FundingRealm(lastCity.kingdom) == payer ||
                payer.GetEmpire() != null && lastCity.kingdom?.GetEmpire() == payer.GetEmpire()) &&
            (lastCity.getTotalFood() < CityPopulationSystem.Households(lastCity) ||
             lastCity.getPopulationMaximum() < CityPopulationSystem.GetTotal(lastCity)))
        { ReserveForProject(state, 0); state.status = "stabilizing"; return; }
        if (!AllCitiesAtLimit(payer))
        { ReserveForProject(state, 0); state.status = "expanding"; return; }
        if (state.last_completed >= 0d && (now < state.last_completed ||
            Date.getMonthsSince(state.last_completed) < ModClass.SETTLEMENT_COOLDOWN_MONTHS))
        { ReserveForProject(state, 0); state.status = "cooldown"; return; }
        List<City> cities = Cities(payer).ToList();
        List<City> sources = cities.Where(city => NeedsSettlement(city, payer, state))
            .OrderByDescending(city => city.zones.Count).ToList();
        state.status = "idle";
        if (sources.Count == 0) { ReserveForProject(state, 0); return; }
        int baseCost = StateSettlementRules.AdministrativeCost(cities.Count,
            ModClass.SETTLEMENT_BASE_GOLD, ModClass.SETTLEMENT_PER_CITY_GOLD);
        int previousReserve = state.reserved_project_gold;
        ReserveForProject(state, baseCost);
        state.reserved_project_gold = Math.Max(previousReserve, state.reserved_project_gold);
        if (!StateSettlementRules.CanPay(payer.GetMoney(), baseCost, ModClass.SETTLEMENT_RESERVE_GOLD))
        { state.status = "funds"; return; }
        foreach (City source in sources)
        {
            string safety = SafetyReason(source);
            if (safety != null) { state.status = safety; continue; }
            if (!HasFounder(source.kingdom, source)) { state.status = "ruler"; continue; }
            project = new StateSettlementProject { owner = source.kingdom.id, source = source.id };
            if (!Prepare(payer, project, source, null, out string reason))
            {
                if (reason == "funds") ReserveForProject(state, project.gold);
                state.status = reason; continue;
            }
            ReserveForProject(state, project.gold);
            state.project = project;
            state.status = "searching";
            QueueSearch(payer, source);
            return;
        }
    }

    private static void ReserveForProject(StateSettlementData state, int gold) => state.reserved_project_gold =
        Math.Max(0, gold);

    // 自动科研和升级只用余款；建城仍按完整报价复核和扣款。
    public static int DiscretionaryFunds(Kingdom kingdom)
        => (int)Math.Min(int.MaxValue, DiscretionaryBalance(kingdom));

    public static long DiscretionaryBalance(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return 0;
        long money = Math.Max(0L, kingdom.GetTreasuryBalance());
        if (!TreasurySystem.Enabled(kingdom)) return money;
        StateSettlementData state = kingdom.GetOrCreate().settlement;
        long reserve = TreasurySystem.SafetyReserve(kingdom);
        long projectReserve = Enabled && state?.project?.paid != true
            ? Math.Max(0L, state?.reserved_project_gold ?? 0) : 0;
        if (Enabled && (state == null || state.last_checked < 0d) && FundingRealm(kingdom) == kingdom && AllCitiesAtLimit(kingdom) && kingdom.cities.Any(city =>
                ValidCity(city) && StateSettlementRules.AtZoneLimit(city.zones.Count, ModClass.CITY_MAX_ZONES)))
            projectReserve = Math.Max(projectReserve, StateSettlementRules.AdministrativeCost(
                kingdom.cities.Count, ModClass.SETTLEMENT_BASE_GOLD, ModClass.SETTLEMENT_PER_CITY_GOLD));
        return TreasuryRules.AvailableBalance(money, reserve, projectReserve);
    }

    private static bool NeedsSettlement(City city, Kingdom payer, StateSettlementData state)
    {
        if (StateSettlementRules.AtZoneLimit(city.zones.Count, ModClass.CITY_MAX_ZONES)) return true;
        CityPopulationData population = CityPopulationSystem.Get(city);
        var growth = CityPopulationSystem.GetGrowthFactors(city, population);
        bool pressure = growth.Capacity <= 0f || growth.Total >= growth.Capacity * 0.9f ||
            population.last_workforce > 0f && population.last_jobs < population.last_workforce * 0.8f;
        if (pressure && (!city.canGrowZones() || !HasClaimableLand(city))) return true;
        // 区域上限关闭时仍允许富裕国家低频移民，至少间隔十年；有上限时先通过全城门槛。
        double since = state.last_completed >= 0d ? state.last_completed : city.data.created_time;
        return pressure && payer.GetMoney() >= Math.Max(2000L, (long)ModClass.SETTLEMENT_BASE_GOLD * 5L) &&
               Date.getMonthsSince(since) >= 120;
    }

    private static string SpontaneousCause(City city)
    {
        if (!ValidCity(city) || city.kingdom == null) return null;
        CityPopulationData population = CityPopulationSystem.Get(city);
        // 新聚落尚未开始经济结算时，零住房和零产出只是初始化状态。
        if (population.settlement_supplies != null && population.last_economy < 0d) return null;
        var growth = CityPopulationSystem.GetGrowthFactors(city, population);
        if (growth.Famine) return "famine";
        if (city.GetOrCreate().OccupiedStatus?.Count > 0) return "war";
        if (growth.Total > 0f && growth.Total >= growth.Capacity) return "housing";
        if (population.last_workforce > 0f && population.last_jobs < population.last_workforce * 0.8f)
            return "jobs";
        return null;
    }

    private static bool HasClaimableLand(City city)
    {
        if (!HasFounder(city.kingdom, city)) return false;
        Subspecies settlers = Settlers(city.kingdom, city);
        foreach (TileZone border in city.border_zones)
            foreach (TileZone zone in border.neighbours)
                if (zone?.city == null && zone?.centerTile != null && zone.tiles_with_ground > 0 &&
                    zone.canBeClaimedByCity(city) && (settlers == null || zone.checkCanSettleInThisBiomes(settlers)) &&
                    zone.centerTile.isSameIsland(city.getTile()) && zone.centerTile.reachableFrom(city.getTile())) return true;
        return false;
    }

    private static void QueueSearch(Kingdom payer, City source)
    {
        if (Searches.ContainsKey(payer.id)) return;
        var search = new Search(unchecked((int)(payer.id * 397L ^ source.id ^
            BitConverter.DoubleToInt64Bits(World.world.getCurWorldTime()))));
        search.weighted = ConnectivitySystem.Config.enabled;
        foreach (TileZone zone in source.border_zones)
        {
            if (zone == null) continue;
            if (search.weighted)
            {
                if (search.best.ContainsKey(zone.id)) continue;
                search.best[zone.id] = 0f;
                search.open.Push(0f, zone);
            }
            else if (search.seen.Add(zone.id)) search.queue.Enqueue((zone, 0));
        }
        Searches[payer.id] = search;
        StateSettlementProject project = Data(payer).project;
        Data(payer).status = project?.spontaneous == true ? "spontaneous_searching" : "searching";
        PendingSearches.Enqueue(payer.id);
    }

    // 调度器每帧推进一个国家，最多 8 个区域和 128 格海面；不调用原版整图 CityPlaceFinder.recalc。
    public static void Tick()
    {
        CityResettlementSystem.Tick();
        if (!Enabled || PendingSearches.Count == 0) return;
        long id = PendingSearches.Dequeue();
        Kingdom payer = World.world.kingdoms.get(id);
        if (payer == null || payer.isRekt()) { Searches.Remove(id); return; }
        StateSettlementData state = Data(payer);
        StateSettlementProject project = state.project;
        if (project == null) return;
        if (project.zone >= 0)
        {
            if (project.spontaneous)
            {
                if (!SimulationFrameBudget.HasTime) { PendingSearches.Enqueue(id); return; }
                // 还在筹备(或渡海)：等月度检查到期后提交
                if (!Ready(project)) { state.status = project.overseas ? "sailing" : "planning"; return; }
                Complete(payer, state);
            }
            return;
        }
        if (!Searches.TryGetValue(id, out Search search)) return;
        City source = World.world.cities.get(project.source);
        Kingdom owner = World.world.kingdoms.get(project.owner);
        if (!ValidCity(source) || source.kingdom != owner || FundingRealm(owner) != payer || !HasFounder(owner, source))
        { Cancel(payer, state, "changed"); return; }
        Subspecies settlers = Settlers(owner, source);
        if (!project.spontaneous && (payer.hasEnemies() || owner.hasEnemies()))
        { state.status = "unsafe"; PendingSearches.Enqueue(id); return; }
        // 建城人只提供原版物种/文化初始化上下文，不派人寻路，也不检查人物所在位置；选址只用得着亚种(可能取不到，见 Settlers)。
        state.status = search.sea != null ? "sea_searching" : project.spontaneous ? "spontaneous_searching" : "searching";
        if (search.weighted) WeightedSteps(search, source, settlers, project, payer);
        else
            for (int steps = 0; steps < 8 && search.queue.Count > 0 && SimulationFrameBudget.HasTime; steps++)
            {
                (TileZone zone, int depth) = search.queue.Dequeue();
                if (depth >= (project.spontaneous ? 2 : 5) && GoodSite(zone, source, settlers, project.spontaneous))
                    search.candidates.Add((zone, SiteScore(zone, depth, source, settlers, search)));
                if (depth >= 8) continue;
                foreach (TileZone neighbour in zone.neighbours)
                    if (neighbour?.centerTile != null && (neighbour.city == null || neighbour.city == source) &&
                        neighbour.centerTile.isSameIsland(source.getTile()) && search.seen.Add(neighbour.id))
                        search.queue.Enqueue((neighbour, depth + 1));
            }
        if (search.queue.Count > 0 || search.open.Count > 0 || !SimulationFrameBudget.HasTime)
        { PendingSearches.Enqueue(id); return; }
        // 搜完附近八层区域再比较；在最高分 95% 以上的地点中等概率随机选择。
        // 每帧只复核一个最终候选，搜索期间被占用的地点不会拖出整帧的大扫描。
        if (search.candidates.Count == 0 && search.sea == null)
        {
            // 同时只保留四个海面搜索，避免多国都遇到岛屿瓶颈时堆积大量格子队列。
            if (Searches.Values.Count(active => active.sea != null) >= 4)
            { state.status = "sea_searching"; PendingSearches.Enqueue(id); return; }
            search.sea = new SettlementSeaSearch(source, Cities(payer).OrderBy(city => city == source ? 0 : 1));
            search.terrainScores.Clear();
            state.status = "sea_searching";
            PendingSearches.Enqueue(id);
            return;
        }
        if (search.sea != null && !search.sea.Finished)
        {
            state.status = "sea_searching";
            search.sea.Advance(source);
            for (int steps = 0; steps < 8 && SimulationFrameBudget.HasTime; steps++)
            {
                SettlementSeaSearch.Landing landing = search.sea.NextLanding();
                if (landing == null) break;
                if (!GoodSite(landing.zone, source, settlers, project.spontaneous, landing.landfall, true)) continue;
                SettlementSeaSearch.Candidate candidate = search.sea.Accept(landing);
                search.seaCandidates[landing.zone.id] = candidate;
                search.candidates.Add((landing.zone, SiteScore(landing.zone, candidate.distance / 8 + landing.depth,
                    source, settlers, search, landing.landfall)));
            }
            if (!search.sea.Finished || !SimulationFrameBudget.HasTime)
            { PendingSearches.Enqueue(id); return; }
        }
        if (search.candidates.Count == 0) { Cancel(payer, state, search.sea?.unavailable ?? "land"); return; }
        int best = search.candidates.Max(candidate => candidate.score), chosen = -1, matches = 0;
        for (int i = 0; i < search.candidates.Count; i++)
            if (StateSettlementRules.NearBestSite(search.candidates[i].score, best) && search.random.Next(++matches) == 0)
                chosen = i;
        TileZone target = search.candidates[chosen].zone;
        if (search.seaCandidates.TryGetValue(target.id, out SettlementSeaSearch.Candidate seaCandidate))
            seaCandidate.Apply(project);
        if (!ValidSite(project, target, source, settlers, out _))
        { search.candidates.RemoveAt(chosen); PendingSearches.Enqueue(id); return; }
        project.zone = target.id;
        project.started = World.world.getCurWorldTime();
        state.status = project.overseas ? "sailing" : project.spontaneous ? "spontaneous_settling" : "planning";
        if (project.overseas)
        {
            if (!Prepare(payer, project, source, target, out string reason)) state.status = reason;
            ReserveForProject(state, project.gold);
        }
        Searches.Remove(id);
        // 自发迁民留到下一帧提交(逃荒、避战的不筹备，当即成行)，仍服从统一帧预算。
        if (project.spontaneous) PendingSearches.Enqueue(id);
    }

    // 按成本的选址搜索(见类头)：每帧至多 8 块
    private static void WeightedSteps(Search search, City source, Subspecies settlers, StateSettlementProject project, Kingdom payer)
    {
        ConnectivityConfig config = ConnectivitySystem.Config;
        float near = project.spontaneous ? config.settle_min_cost_spontaneous : config.settle_min_cost;
        for (int steps = 0; steps < 8 && search.open.Count > 0 && SimulationFrameBudget.HasTime; steps++)
        {
            (float cost, TileZone zone) = search.open.Pop();
            if (!search.seen.Add(zone.id)) continue;
            if (search.best.TryGetValue(zone.id, out float known) && cost > known) continue;
            if (cost >= near && GoodSite(zone, source, settlers, project.spontaneous))
                search.candidates.Add((zone, SiteScore(zone, (int)Math.Round(cost), source, settlers, search)));
            if (cost >= config.settle_budget) continue;
            foreach (TileZone neighbour in zone.neighbours ?? Array.Empty<TileZone>())
            {
                if (neighbour?.centerTile == null || neighbour.city != null && neighbour.city != source ||
                    search.seen.Contains(neighbour.id) || !neighbour.centerTile.isSameIsland(source.getTile())) continue;
                float step = TerrainResistance.Step(neighbour, payer);
                if (step < 0f) continue;
                float total = cost + step;
                if (search.best.TryGetValue(neighbour.id, out float old) && old <= total) continue;
                search.best[neighbour.id] = total;
                search.open.Push(total, neighbour);
            }
        }
    }

    private static int SiteScore(TileZone zone, int depth, City source, Subspecies settlers, Search search, WorldTile landOrigin = null)
    {
        int score = TerrainScore(zone, source, settlers, search, landOrigin);
        foreach (TileZone neighbour in zone.neighbours_all ?? zone.neighbours)
            score += TerrainScore(neighbour, source, settlers, search, landOrigin);
        return Math.Max(1, score - depth * 16);
    }

    private static int TerrainScore(TileZone zone, City source, Subspecies settlers, Search search, WorldTile landOrigin)
    {
        if (zone == null) return 0;
        WorldTile origin = landOrigin ?? source.getTile();
        if (zone.city != null || zone.centerTile == null || zone.tiles_with_ground <= 0 ||
            !zone.centerTile.isSameIsland(origin) || !zone.centerTile.reachableFrom(origin) ||
            settlers != null && !zone.checkCanSettleInThisBiomes(settlers)) return 0;
        if (search.terrainScores.TryGetValue(zone.id, out int score)) return score;
        int fields = 0;
        if (zone.tiles != null)
            foreach (WorldTile tile in zone.tiles)
                if (tile?.Type?.can_be_farm == true) fields++;
        // 周围能建设/耕作的土地优先，木石加分设上限，避免一片矿石压过安置条件。
        score = zone.tiles_with_ground + fields * 2 + (zone.canStartCityHere() ? 32 : 0) +
            Math.Min(12, zone.getHashset(BuildingList.Trees)?.Count ?? 0) * 3 +
            Math.Min(4, zone.getHashset(BuildingList.Minerals)?.Count ?? 0) * 8;
        search.terrainScores[zone.id] = score;
        return score;
    }

    // settlers：定居者的亚种，取不到为空(不核地貌，见 Settlers)；有没有建城人由调用方先用 HasFounder 判
    private static bool GoodSite(TileZone zone, City source, Subspecies settlers, bool spontaneous = false,
        WorldTile landOrigin = null, bool overseas = false)
    {
        WorldTile origin = landOrigin ?? source.getTile();
        if (zone?.centerTile == null || zone.city != null || !zone.canStartCityHere() ||
            settlers != null && !zone.checkCanSettleInThisBiomes(settlers) ||
            zone.centerTile.region?.island == null || !spontaneous && !overseas && zone.centerTile.region.island.getTileCount() < 300 ||
            !zone.centerTile.isSameIsland(origin) || !zone.centerTile.reachableFrom(origin)) return false;
        // 自发聚落可以靠近原居地，不沿用官办城市的四层留白。
        var queue = new Queue<(TileZone zone, int depth)>();
        var seen = new HashSet<int> { zone.id };
        queue.Enqueue((zone, 0));
        while (queue.Count > 0)
        {
            (TileZone near, int depth) = queue.Dequeue();
            if (near.city != null) return false;
            if (depth >= (spontaneous ? 1 : 4)) continue;
            foreach (TileZone neighbour in near.neighbours)
                if (neighbour != null && seen.Add(neighbour.id)) queue.Enqueue((neighbour, depth + 1));
        }
        return true;
    }

    private static bool ValidSite(StateSettlementProject project, TileZone target, City source, Subspecies settlers, out string reason)
    {
        WorldTile landfall = null;
        reason = "land";
        if (project.overseas && !SettlementSeaSearch.Validate(project, source, out landfall, out reason)) return false;
        reason = "land";
        return GoodSite(target, source, settlers, project.spontaneous, landfall, project.overseas);
    }

    // 建城筹备月数(模组设置)：官办建城与百姓因住房拥挤、缺少岗位自发迁出的聚落都要筹备；逃荒、避战的难民当即动身。
    // 以前自发聚落一律不筹备，而满城、缺岗时常有自发迁民，看起来就像筹备月数不生效
    private static int PreparationMonths(StateSettlementProject project) =>
        project.spontaneous && (project.cause == "famine" || project.cause == "war")
            ? 0
            : Math.Max(0, ModClass.SETTLEMENT_PREPARATION_MONTHS);

    private static bool Ready(StateSettlementProject project) => project.started >= 0d &&
        World.world.getCurWorldTime() >= project.started && Date.getMonthsSince(project.started) >=
        PreparationMonths(project) +
        (project.overseas ? SettlementSeaSearch.TravelMonths(project.sea_route?.Count ?? 0,
            World.world?.cities?.get(project.embarkation_city)) : 0);

    private static bool Prepare(Kingdom payer, StateSettlementProject project, City source, TileZone target, out string reason)
    {
        if (project.spontaneous) return PrepareSpontaneous(project, source, out reason);
        reason = "people";
        List<City> all = Cities(payer).ToList();
        List<City> donors = all.Where(city => city.kingdom == source.kingdom && SafeCity(city) &&
                city.getTile().isSameIsland(source.getTile()) && city.getTile().reachableFrom(source.getTile()))
            .OrderBy(city => city == source ? 0 : 1).ThenBy(city => city.id).ToList();
        project.migrants.Clear(); project.cargo.Clear(); project.granary_food = 0;
        int targetScale = CityPopulationSystem.PeoplePerSlot(source);
        float need = Math.Max(ModClass.SETTLEMENT_MIN_HOUSEHOLDS, ModClass.SETTLEMENT_TARGET_HOUSEHOLDS) * (float)targetScale;
        foreach (City donor in donors)
        {
            float people = Math.Min(need, StateSettlementRules.MigrantPeople(
                CityPopulationSystem.CivilianBackground(donor), CityPopulationSystem.PeoplePerSlot(donor),
                ModClass.SETTLEMENT_RETAIN_HOUSEHOLDS, ModClass.SETTLEMENT_MAX_MIGRATION_PERCENT));
            if (people <= 0f) continue;
            project.migrants.Add(new SettlementMigration { source = donor.id, people = people });
            need -= people;
            if (need <= 0f) break;
        }
        project.people = project.migrants.Sum(move => move.people);
        if (project.people + 0.01f < ModClass.SETTLEMENT_MIN_HOUSEHOLDS * (float)targetScale) return false;
        reason = "materials";
        if (!PlanCargo(project, donors, "wood", ModClass.SETTLEMENT_WOOD) ||
            !PlanCargo(project, donors, "stone", ModClass.SETTLEMENT_STONE)) return false;
        reason = "food";
        int food = (int)Math.Ceiling(project.people / targetScale * ModClass.SETTLEMENT_FOOD_YEARS);
        ResourceAsset[] foods = AssetManager.resources.list.Where(resource => resource.type == ResType.Food).ToArray();
        // 自主藩国不会使用帝国核心的粮仓。没有粮仓制度时直接用城市余粮。
        if (GranarySystem.Realm(payer) == payer && GranarySystem.Enabled(payer) && foods.Length > 0)
        {
            project.granary_food = Math.Min(food, (int)Math.Max(0f, payer.GetOrCreate().granary));
            project.granary_resource = foods[0].id;
            food -= project.granary_food;
        }
        foreach (City donor in donors)
        {
            // 原版食物缓存可能尚未反映本帧吃粮，保护线必须读取实际库存。
            int surplus = Math.Max(0, foods.Sum(resource => donor.getResourcesAmount(resource.id)) -
                CityPopulationSystem.Households(donor));
            foreach (ResourceAsset resource in foods)
            {
                int amount = Math.Min(food, Math.Min(surplus, donor.getResourcesAmount(resource.id)));
                if (amount <= 0) continue;
                AddCargo(project, donor, resource.id, amount);
                food -= amount; surplus -= amount;
            }
            if (food <= 0) break;
        }
        if (food > 0) return false;
        long cost = StateSettlementRules.AdministrativeCost(all.Count, ModClass.SETTLEMENT_BASE_GOLD,
            ModClass.SETTLEMENT_PER_CITY_GOLD) + (long)Math.Ceiling(project.cargo.Sum(cargo => (double)cargo.price)) +
            SettlementSeaSearch.TransportGold(project);
        project.gold = (int)Math.Min(int.MaxValue, cost);
        project.startup_gold = Math.Min(50, project.gold);
        var empire = payer.GetEmpire();
        var regime = payer.GetRegime();
        project.create_fief = empire != null && empire.CoreKingdom == payer &&
            regime?.type is RegimeType.ZhouFeudalism or RegimeType.Feudalism;
        project.empire = project.create_fief ? empire.id : -1L;
        project.fief_regime = project.create_fief ? (int)regime.type : -1;
        reason = "funds";
        return cost <= int.MaxValue && StateSettlementRules.CanPay(payer.GetMoney(), project.gold,
            (int)Math.Min(int.MaxValue, TreasurySystem.SafetyReserve(payer)));
    }

    private static bool PrepareSpontaneous(StateSettlementProject project, City source, out string reason)
    {
        reason = "people";
        float civilians = CityPopulationSystem.CivilianBackground(source);
        float people = (float)Math.Floor(Math.Min(civilians, Math.Max(1d, civilians * 0.1d)));
        if (people < 1f) return false;
        project.people = people;
        project.migrants.Clear();
        project.migrants.Add(new SettlementMigration { source = source.id, people = people });
        project.cargo.Clear();
        project.granary_food = 0;
        project.gold = project.startup_gold = 0;
        // 百姓只带现有行粮，不征用国库、国家粮仓或建材，也不生成启动物资。
        int food = (int)Math.Ceiling(people / CityPopulationSystem.PeoplePerSlot(source));
        float share = people / Math.Max(1f, CityPopulationSystem.GetTotal(source));
        foreach (ResourceAsset resource in AssetManager.resources.list)
        {
            if (resource.type != ResType.Food || food <= 0) continue;
            int amount = Math.Min(food, (int)Math.Floor(Math.Max(0, source.getResourcesAmount(resource.id)) * share));
            if (amount <= 0) continue;
            project.cargo.Add(new SettlementCargo { source = source.id, resource = resource.id, amount = amount });
            food -= amount;
        }
        // 自发聚落按原居地国家归属；后续沿用原有城邦与帝国分封规则。
        project.create_fief = false;
        project.empire = -1L;
        project.fief_regime = -1;
        reason = null;
        return true;
    }

    private static bool PlanCargo(StateSettlementProject project, List<City> donors, string resource, int need)
    {
        foreach (City donor in donors)
        {
            int amount = Math.Min(need, Math.Max(0, donor.getResourcesAmount(resource)));
            if (amount <= 0) continue;
            AddCargo(project, donor, resource, amount);
            need -= amount;
            if (need <= 0) return true;
        }
        return need <= 0;
    }

    private static void AddCargo(StateSettlementProject project, City donor, string resource, int amount)
    {
        var stock = CityPopulationSystem.Get(donor).public_stock;
        int publicAmount = stock != null && stock.TryGetValue(resource, out int have)
            ? Math.Min(amount, Math.Max(0, Math.Min(have, donor.getResourcesAmount(resource)))) : 0;
        project.cargo.Add(new SettlementCargo { source = donor.id, resource = resource, amount = amount,
            price = (amount - publicAmount) * Math.Max(0f, PopulationEconomySystem.UnitValue(donor, resource)) });
    }

    private static void Complete(Kingdom payer, StateSettlementData state)
    {
        StateSettlementProject project = state.project;
        TileZone target = World.world.zone_calculator.getZoneByID(project.zone);
        City source = World.world.cities.get(project.source);
        Kingdom owner = World.world.kingdoms.get(project.owner);
        City city = World.world.cities.get(project.city);
        try
        {
            if (city == null)
            {
                if (!Ready(project)) { state.status = project.overseas ? "sailing" : "planning"; return; }
                if (!project.spontaneous && !AllCitiesAtLimit(payer))
                { Cancel(payer, state, "expanding"); return; }
                // 异常恢复时重新报价；空地或来源易主则取消尚未支付的项目。
                if (!ValidCity(source) || source.kingdom != owner || FundingRealm(owner) != payer ||
                    SafetyReason(source, project.spontaneous) != null || !HasFounder(owner, source) ||
                    !ValidSite(project, target, source, Settlers(owner, source), out _) ||
                    !Prepare(payer, project, source, target, out _))
                { Cancel(payer, state, "changed"); return; }
                // 到这一刻才要建城人的实体(纯数据的城主、君主不为选址、筹备落成)。一时落成不了(人口见底、君主落成还在冷却)
                // 不取消，项目留着下一轮再试
                Actor actor = TakeFounder(owner, source, out int how);
                if (actor == null) { state.status = "ruler"; return; }
                project.committing = true;
                CreatingCity = true;
                try
                {
                    city = World.world.cities.buildNewCity(actor, target);
                    project.native_initialized = city != null;
                    if (city != null) FiscalDiagnostics.Count(project.overseas ? "跨海建城" : "官办建城");
                }
                finally
                {
                    CreatingCity = false;
                    ReleaseFounder(actor, how, owner, source);
                    // 原版建城在注册城市后可能抛错，保留该城 ID，下次只补完安置。
                    if (city == null && target.city?.kingdom == owner) city = target.city;
                    if (city != null) project.city = city.id;
                }
                if (city == null) { Cancel(payer, state, "land"); return; }
            }
            if (city.isRekt()) { Cancel(payer, state, "changed"); return; }
            CityPopulationData population = CityPopulationSystem.Get(city);
            population.settlement_supplies ??= new Dictionary<string, int>();
            if (project.spontaneous) population.spontaneous_settlement = true;
            if (!project.initialized)
            {
                // 原版建城中途抛过错的补完：这时才要建城人(同上)，取不到就照以前跳过
                if (!project.native_initialized)
                {
                    Actor actor = TakeFounder(owner, source, out int how);
                    if (actor != null)
                    {
                        try { city.setUnitMetas(actor); city.newCityEvent(actor); project.native_initialized = true; }
                        finally { ReleaseFounder(actor, how, owner, source); }
                    }
                }
                CultureService.SetCityMainCulture(city, CultureService.GetMainCulture(source));
                project.initialized = true;
            }
            if (!project.paid)
            {
                int startup = Math.Min(project.gold, project.startup_gold);
                payer.SubMoney(project.gold - startup, TreasuryCategory.Construction);
                payer.SubMoney(startup, TreasuryCategory.InternalTransfer);
                project.paid = true;
                // 官办建城征发民力筑城：记一笔工役，算大兴土木(自发移民不算，见 CorveeSystem)
                if (!project.spontaneous) CorveeSystem.Add(payer, CorveeSystem.NewCity, true);
            }
            ReserveForProject(state, 0);
            if (!project.startup_paid) { city.AddMoney(project.startup_gold, TreasuryCategory.InternalTransfer); project.startup_paid = true; }
            foreach (SettlementMigration move in project.migrants)
            {
                if (move.done) continue;
                City donor = World.world.cities.get(move.source);
                if (!ValidCity(donor) || donor.kingdom != owner || FundingRealm(owner) != payer ||
                    CityPopulationSystem.CivilianBackground(donor) + 0.01f < move.people)
                { state.status = "recovery"; return; }
                float moved = CityPopulationSystem.TransferCivilianBackground(donor, city, move.people);
                move.people -= moved;
                move.done = move.people < 0.01f;
                if (!move.done) { state.status = "recovery"; return; }
            }
            if (project.granary_food > 0 && !project.granary_taken)
            {
                if (payer.GetOrCreate().granary < project.granary_food) { state.status = "recovery"; return; }
                payer.GetOrCreate().granary -= project.granary_food;
                AddSupplies(population, project.granary_resource, project.granary_food);
                project.granary_taken = true;
            }
            foreach (SettlementCargo cargo in project.cargo)
            {
                if (cargo.delivered) continue;
                City donor = World.world.cities.get(cargo.source);
                if (!cargo.taken)
                {
                    int remaining = cargo.amount - cargo.in_transit;
                    if (project.spontaneous && ValidCity(donor) && donor.kingdom == owner)
                    {
                        // 恢复期间行粮被消耗也不能卡死迁民；已有启运数量仍按原日志交付。
                        remaining = Math.Min(remaining, Math.Max(0, donor.getResourcesAmount(cargo.resource)));
                        cargo.amount = cargo.in_transit + remaining;
                        if (cargo.amount == 0) { cargo.taken = cargo.delivered = true; continue; }
                    }
                    if (!ValidCity(donor) || donor.kingdom != owner || donor.getResourcesAmount(cargo.resource) < remaining)
                    { state.status = "recovery"; return; }
                    int before = donor.getResourcesAmount(cargo.resource);
                    try
                    {
                        using (PopulationEconomySystem.PrivateUse()) donor.takeResource(cargo.resource, remaining);
                    }
                    finally
                    {
                        // 原版/其它钩子只扣了部分货物或扣货后抛错时，也保存已经启运的实际数量。
                        int taken = Math.Max(0, Math.Min(remaining, before - donor.getResourcesAmount(cargo.resource)));
                        cargo.in_transit += taken;
                        cargo.taken = cargo.in_transit >= cargo.amount;
                        PopulationEconomySystem.TakePublicStock(donor, cargo.resource, taken);
                        CityPopulationSystem.Get(donor).public_paid += cargo.price * taken / cargo.amount;
                    }
                    if (!cargo.taken) { state.status = "recovery"; return; }
                }
                AddSupplies(population, cargo.resource, cargo.amount);
                PopulationEconomySystem.AddPublicStock(city, cargo.resource, cargo.amount);
                cargo.delivered = true;
            }
            if (!project.politics_done)
            {
                CityPopulationSystem.Census(city, population, keepBackground: true, preserveSmallGroups: true);
                CityPopulationSystem.EnsureLeader(city);
                CityPopulationSystem.Census(city, population, keepBackground: true, preserveSmallGroups: true);
                // 城邦、部落名下多出来的新城由城主分出去立国：城主还没补上(或不成年、不能立国)就等下一轮。
                // 城主按人认——纯净地图下是城官职上的纯数据人，原版 City.leader 一直空着，以前在这里一直回 recovery
                bool spins = (CityStateService.IsCityState(city.kingdom) || TribalFissionService.IsTribal(city.kingdom)) &&
                             city.kingdom.cities.Count > 1;
                if (spins && !CanFound(city.LeaderPerson()))
                { state.status = "recovery"; return; }
                if (project.create_fief)
                {
                    if (!FinishFief(payer, project, city)) { state.status = "recovery"; return; }
                }
                else
                {
                    // 城主本人出面分出新城邦、新部落：纯数据城主这时才落成，没分出去的并回人口
                    bool fresh = false;
                    Actor founder = spins ? CityLeaderSummon.Take(city, FoundsRealm, out fresh) : null;
                    try
                    {
                        CityStateService.OnCityBuilt(city, founder);
                        TribalFissionService.OnCityBuilt(city, founder);
                    }
                    finally
                    {
                        if (founder != null && !founder.IsRulerPerson()) CityLeaderSummon.Release(founder, fresh);
                    }
                }
                project.politics_done = true;
            }
            // 启动现有正常建设：资源由公共库存支付，仍遵守住房/风车规划和科技。
            CityPopulationSystem.InvalidateHouseholdCaches();
            city.updateCityStatus();
            CityConstructionSystem.StartSettlement(city);
            if (!project.spontaneous)
            {
                state.last_completed = World.world.getCurWorldTime();
                state.last_city = city.id;
            }
            state.project = null;
            state.status = project.spontaneous ? "spontaneous_done" : "cooldown";
            string historyKey = "state_settlement_" + (project.spontaneous ? "spontaneous_" : project.create_fief ? "fief_" : "") +
                (project.overseas ? "sea_history" : "history");
            string content = string.Format(LM.Get(historyKey), payer.GetKingdomName(),
                source?.GetCityName() ?? "?", (int)Math.Round(project.people), city.GetCityName(), project.gold,
                project.spontaneous ? LM.Get("state_settlement_cause_" + project.cause) : "");
            LogService.LogInfo(content);
            payer.GetEmpire()?.RecordHistory(directContent: content, kingdomId: payer.id);
        }
        catch (Exception error)
        {
            state.status = state.project == null ? project.spontaneous ? "spontaneous_done" : "cooldown" : "recovery";
            LogService.LogWarning($"[EmpireCraft] 国家建城项目待恢复({payer.id}): {error.Message}");
        }
    }

    // 城主能出面立国(同原版 isUnitFitToRule，再要成年)：有实体的照实体判；纯数据城主按族谱判，他的国就是所在城的国
    private static bool CanFound(PersonView leader) =>
        leader.Exists && leader.Alive && leader.Adult &&
        (leader.Body != null ? leader.Body.isUnitFitToRule() : leader.Kingdom?.isCiv() == true && !RealisticAgeSystem.Overdue(leader.Identity));

    private static bool FoundsRealm(Actor actor) => actor.isAdult() && actor.isUnitFitToRule();

    private static bool FinishFief(Kingdom payer, StateSettlementProject project, City city)
    {
        Empire empire = payer.GetEmpire();
        if (empire == null || empire.id != project.empire || empire.isRekt()) return false;
        Kingdom fief = World.world.kingdoms.get(project.fief);
        if (fief == null)
        {
            if (EnfeoffmentHelper.IsRealmCapital(city)) return false;
            // 封君是新城的城主本人：纯净地图下城主多是纯数据人(见 CityLeaders，原版 City.leader 空着，以前这里一直返回、
            // 项目每轮回 recovery 卡住)，按人立国不落成(见 KingdomFounding.Found)
            PersonView leader = city.LeaderPerson();
            if (!CanFound(leader) || leader.Body == null && KingdomRulers.IsRuler(leader)) return false;
            // 复用城市立国入口，只拆新建城市，不把旧法理下的其它城市一起划走。
            Kingdom previous = city.kingdom;
            // 新城立封国：受命立国，不许自立的闸放行(见 SecessionGate)
            try { fief = SecessionGate.Sanctioned(() => KingdomFounding.Found(city, leader, fit: FoundsRealm)); }
            finally
            {
                if (fief == null && city.kingdom != previous) fief = city.kingdom;
                if (fief != null) project.fief = fief.id;
            }
            if (fief == null) return false;

        }
        fief.SetRegimeType((RegimeType)project.fief_regime);
        fief.LoadRegime();
        var regime = fief.GetRegime();
        regime?.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
        regime?.SetAllowSupportCenterArmy(false);
        regime?.SetTaxLevel(TaxLevel.Low);
        regime?.SetAllowDiplomacy(true);
        regime?.SetAllowArmy(true);
        fief.SetFiedTimestamp(World.world.getCurWorldTime());
        empire.join(fief, pForce: true);
        fief.ReconcileMainTitle();
        return true;
    }

    private static void AddSupplies(CityPopulationData population, string resource, int amount)
    {
        population.settlement_supplies.TryGetValue(resource, out int have);
        population.settlement_supplies[resource] = have + amount;
    }

    private static void Cancel(Kingdom payer, StateSettlementData state, string reason)
    {
        Searches.Remove(payer.id);
        ReserveForProject(state, 0);
        state.project = null;
        state.status = reason;
    }

    public static bool AwaitingPopulation(City city) => CreatingCity || city?.kingdom != null &&
        FundingRealm(city.kingdom)?.GetOrCreate().settlement?.project is StateSettlementProject project &&
        project.city == city.id && project.migrants.Any(move => !move.done);

    public static string Status(Kingdom owner)
    {
        Kingdom payer = FundingRealm(owner);
        return LM.Get("state_settlement_" + (payer == null ? "idle" : Data(payer).status));
    }

    public static bool WantsPort(City city) => PopulationMode && ValidCity(city) &&
        (FundingRealm(city.kingdom)?.GetOrCreate().settlement?.status == "resettlement_port" ||
         Enabled && FundingRealm(city.kingdom)?.GetOrCreate().settlement?.status == "port") &&
        city.getBuildingOfType("type_docks", pCountOnlyFinished: false) == null;

    public static void ModeChanged(bool enabled)
    {
        CityResettlementSystem.ModeChanged(enabled);
        ResetWorldState();
        foreach (Kingdom kingdom in World.world.kingdoms.ToList())
        {
            StateSettlementData state = kingdom.GetOrCreate().settlement;
            if (state == null) continue;
            state.last_checked = World.world.getCurWorldTime();
            if (!enabled && state.project != null)
            {
                if (state.project.city < 0L) { state.project = null; state.status = "idle"; }
                else Complete(kingdom, state);
            }
        }
    }

    public static void ResetWorldState()
    {
        CityResettlementSystem.ResetWorldState();
        Searches.Clear(); PendingSearches.Clear(); CreatingCity = false;
    }
}
