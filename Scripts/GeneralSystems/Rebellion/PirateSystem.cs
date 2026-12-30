using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 海寇(用户 2026-12-22 "继续做剩下几条末年设定"，先选"真立海寇势力"，又改"海寇不立国但是有据点"，
// "这样子就可以模拟郑志龙集团了")：
//   · 起：王朝积弊深了，沿海流民、走私商人下海为寇，一个帝国一年有几成起一股(海禁时少)：挑一座离京远、控制力低、
//     不安定的沿海之城做巢穴，首领入谱；
//   · 不立国：据点的城还是原主的，只是税收不上来几成、安定扣；海寇在那里裹挟百姓、造船，人多了分出新据点(一股至多几处)；
//   · 劫掠：每几个月出海一回，劫据点附近、同在一片海或邻海的沿海之城(哪国的都劫)。那片海上有对方水师先打一仗，
//     截住了海寇折船折人；上了岸看城里官军多少，劫成了拿走钱、粮、人，那城几个月不安定；
//   · 剿：据点当强邻一样驻军(见 FrontSystem.CityThreat)，驻在据点的官军每月杀伤海寇，外海有水师就烧船；
//     人少到一定数据点就拔了，拔光了这股就散；
//   · 海禁(见 TempFac_海禁)：管若干年，海寇难起难长，沿海贸易也少，商人怨望；
//   · 招抚(见 TempFac_招抚海寇)：人多的带着同一国里的据点安插成一镇(抚饷、复叛照招抚流寇，见 Pacification)，
//     船成本镇水师，首领出任镇将；人少的船并进官军水师，人散。
// 据点记在城上(CityExtension)，各股的名单读档后从各城重建。算法的数在 LateDynastyRules.json 的 pirate 一节
public static class PirateSystem
{
    private const string Tag = "[EmpireCraft][海寇]";
    private static LateDynastyRules.PirateRules Rules => LateDynastyRules.Config.pirate;

    // 各股的据点(股号 = 起事那座城的编号)
    private static readonly Dictionary<long, List<long>> Bands = new();
    // 各股上回丢据点的时候(势穷看它；不随存档，读档后只看人数)
    private static readonly Dictionary<long, double> LostAt = new();
    private static MapBox _world;
    private static double _at = -1d;
    private static int _month;

    public static void ResetWorldState()
    {
        Bands.Clear();
        LostAt.Clear();
        _world = null;
        _at = -1d;
        _month = 0;
    }

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    private static double Now => World.world.getCurWorldTime();

    private static void EnsureWorld()
    {
        if (ReferenceEquals(_world, World.world)) return;
        _world = World.world;
        _at = -1d;
        Bands.Clear();
        LostAt.Clear();
        if (World.world?.cities?.list == null) return;
        foreach (City city in World.world.cities.list)
        {
            if (!Alive(city)) continue;
            long band = city.GetOrCreate().pirate_band;
            if (band < 0L) continue;
            if (!Bands.TryGetValue(band, out List<long> list)) Bands[band] = list = new List<long>();
            list.Add(city.data.id);
        }
    }

    #region 查

    public static bool IsBase(City city) => Rules.enabled && Alive(city) && city.GetOrCreate().pirate_band >= 0L;

    private static List<City> Bases(long band)
    {
        var list = new List<City>();
        if (!Bands.TryGetValue(band, out List<long> ids)) return list;
        foreach (long id in ids)
        {
            City city = World.world.cities.get(id);
            if (Alive(city) && city.GetOrCreate().pirate_band == band) list.Add(city);
        }
        return list;
    }

    private static (float men, int ships) Total(List<City> bases)
    {
        float men = 0f;
        int ships = 0;
        foreach (City city in bases)
        {
            var data = city.GetOrCreate();
            men += data.pirate_men;
            ships += data.pirate_ships;
        }
        return (men, ships);
    }

    private static City Main(List<City> bases) => bases.OrderByDescending(city => city.GetOrCreate().pirate_men).FirstOrDefault();

    private static PersonView Leader(City seat)
    {
        var data = seat.GetOrCreate();
        return data.pirate_leader < 0L && data.pirate_leader_actor < 0L ? default
            : PersonView.Of(data.pirate_leader_actor, data.pirate_leader);
    }

    private static string LeaderName(City seat)
    {
        PersonView leader = Leader(seat);
        return leader.Exists ? leader.Name : LM.Get("pirate_nameless");
    }

    // 据点有在这个帝国里的各股
    public static List<long> BandsIn(Empire empire)
    {
        var list = new List<long>();
        if (!Rules.enabled || empire?.data == null || World.world == null) return list;
        EnsureWorld();
        foreach (long band in Bands.Keys)
            if (Bases(band).Any(city => city.kingdom?.GetEmpire() == empire))
                list.Add(band);
        return list;
    }

    public static bool SeaBanned(Empire empire) =>
        empire?.data != null && World.world != null && empire.data.sea_ban_until >= 0d && Now < empire.data.sea_ban_until;

    private static bool Cornered(long band, float men) =>
        men < Rules.start_men || LostAt.TryGetValue(band, out double at) && Date.getYearsSince(at) < Rules.cornered_years;

    // 城里的官军：驻在城中各块的军，加不留实体的治安守兵
    internal static float TroopsAt(Kingdom kingdom, City city)
    {
        if (kingdom?.data == null || city?.zones == null) return 0f;
        float total = CorpsSystem.VirtualGarrison(city);
        var zones = new HashSet<int>(city.zones.Where(zone => zone != null).Select(zone => zone.id));
        foreach (CorpsData corps in CorpsSystem.Of(kingdom))
            if (corps != null && !corps.embarked && zones.Contains(corps.zone_id)) total += corps.strength;
        return total;
    }

    internal static HashSet<int> Waters(City city) => new(SeaRegionSystem.RegionsAround(city).Select(region => region.Id));

    // 这几国停在这几片海上的战船
    internal static int Warships(IEnumerable<Kingdom> navies, HashSet<int> waters)
    {
        int total = 0;
        foreach (Kingdom kingdom in navies)
            foreach (FleetData fleet in NavySystem.Of(kingdom))
                if (fleet != null && waters.Contains(fleet.region_id)) total += Math.Max(0, fleet.warships);
        return total;
    }

    private static void LoseWarships(IEnumerable<Kingdom> navies, HashSet<int> waters, int lost)
    {
        foreach (Kingdom kingdom in navies)
            foreach (FleetData fleet in NavySystem.Of(kingdom).Where(fleet => fleet != null && waters.Contains(fleet.region_id))
                         .OrderByDescending(fleet => fleet.warships))
            {
                if (lost <= 0) return;
                int cut = Math.Min(lost, fleet.warships);
                fleet.warships -= cut;
                lost -= cut;
            }
    }

    internal static List<Kingdom> Navies(Kingdom kingdom)
    {
        var list = new List<Kingdom>();
        if (kingdom?.data == null) return list;
        list.Add(kingdom);
        Kingdom core = kingdom.GetEmpire()?.CoreKingdom;
        if (core?.data != null && core != kingdom) list.Add(core);
        return list;
    }

    // 据点附近、同在一片海或邻海的沿海之城
    private static List<City> Near(City from)
    {
        var list = new List<City>();
        List<SeaRegionSystem.Region> around = SeaRegionSystem.RegionsAround(from);
        if (around.Count == 0) return list;
        var waters = new HashSet<int>();
        foreach (SeaRegionSystem.Region region in around)
        {
            waters.Add(region.Id);
            foreach (int next in region.Neighbours) waters.Add(next);
        }
        float reach = Rules.reach * Rules.reach;
        foreach (City city in World.world.cities.list)
        {
            if (!Alive(city) || city == from || city.kingdom?.data == null || !NavySystem.IsPort(city)) continue;
            if ((city.city_center - from.city_center).sqrMagnitude > reach) continue;
            if (SeaRegionSystem.RegionsAround(city).Any(region => waters.Contains(region.Id))) list.Add(city);
        }
        return list;
    }

    #endregion

    #region 对外

    // 据点那座城收不上来的税(见 LateDynasty.TaxFactor)
    public static float TaxFactor(City city, TreasuryCategory category) =>
        TaxErosionSystem.IsTax(category) && IsBase(city) ? 1f - Rules.base_tax : 1f;

    // 安定度另扣(见 LateDynasty.StabilityLoss)：据点，与刚被劫过的城
    public static float StabilityLoss(City city)
    {
        if (!Rules.enabled || !Alive(city) || World.world == null) return 0f;
        var data = city.GetOrCreate();
        float loss = data.pirate_band >= 0L ? Rules.base_stability : 0f;
        if (data.pirate_raided_at >= 0d && Now >= data.pirate_raided_at)
        {
            float months = Date.getMonthsSince(data.pirate_raided_at);
            if (months < Rules.raid_months_memory) loss += Rules.raid_stability * (1f - months / Rules.raid_months_memory);
        }
        return loss;
    }

    // 驻防看的威胁(见 FrontSystem.CityThreat)：本国的据点同强邻，刚被劫过的减半；都不是为 -1
    public static float Threat(Kingdom kingdom, City city)
    {
        if (!Rules.enabled || Bands.Count == 0 || !Alive(city) || city.kingdom != kingdom || World.world == null) return -1f;
        var data = city.GetOrCreate();
        if (data.pirate_band >= 0L) return Rules.threat;
        if (data.pirate_raided_at >= 0d && Now >= data.pirate_raided_at &&
            Date.getMonthsSince(data.pirate_raided_at) < Rules.raid_months_memory) return Rules.threat * 0.5f;
        return -1f;
    }

    // 海禁之国的贸易进项(见 ClaimPolicySystem.TradeIncomeFactor)
    public static float TradeFactor(Kingdom kingdom) => Rules.enabled && SeaBanned(kingdom?.GetEmpire()) ? 1f - Rules.ban_trade : 1f;

    // 朝堂议题的紧迫度(见 LateDynasty.Urgency)
    public static float BanUrgency(Empire empire)
    {
        if (!Rules.enabled || SeaBanned(empire)) return 0f;
        int bands = BandsIn(empire).Count;
        return bands > 0 ? 6f + bands * 4f : 0f;
    }

    public static float PacifyUrgency(Empire empire)
    {
        List<long> bands = BandsIn(empire);
        if (bands.Count == 0) return 0f;
        bool cornered = bands.Any(band => Cornered(band, Total(Bases(band)).men));
        return 6f + bands.Count * 3f + (cornered ? 4f : 0f);
    }

    #endregion

    #region 起

    // 每年(帝国年结，见 ConstitutionalEconomySystem)
    public static void Yearly(Empire empire)
    {
        if (!Rules.enabled || empire?.data == null || World.world == null || !DynasticCycleSystem.Applies(empire)) return;
        EnsureWorld();
        if (BandsIn(empire).Count >= Rules.max_bands) return;
        if (UnityEngine.Random.value >= Rules.RiseChance(DynasticCycleSystem.GetPressure(empire), SeaBanned(empire))) return;
        City seat = Nest(empire);
        if (seat != null) Rise(empire, seat);
    }

    // 巢穴：沿海、不是各国治所、离京远、控制力低、不安定的
    private static City Nest(Empire empire)
    {
        City capital = empire.CoreKingdom?.capital;
        City best = null;
        float bestScore = float.MinValue;
        foreach (Kingdom kingdom in empire.kingdoms_list ?? new List<Kingdom>())
        {
            if (kingdom?.cities == null) continue;
            foreach (City city in kingdom.cities)
            {
                if (!Alive(city) || city == kingdom.capital || IsBase(city) || !NavySystem.IsPort(city)) continue;
                float stability = CityStabilitySystem.State(city)?.stability ?? 50f;
                float score = 1f - AdministrativeControlSystem.Yield(city) + (100f - stability) / 100f +
                              UnityEngine.Random.Range(0f, 0.3f);
                if (capital != null) score += Mathf.Min(1f, (city.city_center - capital.city_center).magnitude / 200f);
                if (score <= bestScore) continue;
                bestScore = score;
                best = city;
            }
        }
        return best;
    }

    private static void Rise(Empire empire, City seat)
    {
        PersonalClanIdentity identity = PersonRecruit.Record(seat, PersonRecruit.Kind.Soldier);
        PersonView leader = identity == null ? default : PersonView.Of(identity);
        Mark(seat, seat.data.id, Rules.start_men, Rules.start_ships, identity?.id ?? -1L, leader.Exists ? leader.Id : -1L);
        string name = LeaderName(seat);
        string text = string.Format(LM.Get("pirate_rise_history"), name, seat.GetCityName());
        if (leader.Exists) FactionPeople.Bio(leader, text);
        Note(empire, text, leader, seat.kingdom, screen: true);
    }

    private static void Mark(City seat, long band, float men, int ships, long leader, long actor)
    {
        var data = seat.GetOrCreate();
        data.pirate_band = band;
        data.pirate_men = men;
        data.pirate_ships = ships;
        data.pirate_since = Now;
        data.pirate_leader = leader;
        data.pirate_leader_actor = actor;
        if (!Bands.TryGetValue(band, out List<long> list)) Bands[band] = list = new List<long>();
        if (!list.Contains(seat.data.id)) list.Add(seat.data.id);
    }

    private static void Clear(City seat, long band)
    {
        var data = seat.GetOrCreate();
        data.pirate_band = -1L;
        data.pirate_men = 0f;
        data.pirate_ships = 0;
        data.pirate_since = -1d;
        data.pirate_leader = -1L;
        data.pirate_leader_actor = -1L;
        if (Bands.TryGetValue(band, out List<long> list)) list.Remove(seat.data.id);
    }

    #endregion

    #region 每月

    public static void Tick()
    {
        if (!Rules.enabled || World.world?.cities?.list == null) return;
        EnsureWorld();
        double now = Now;
        if (_at >= 0d && now >= _at && Date.getMonthsSince(_at) < 1) return;
        _at = now;
        _month++;
        foreach (long band in Bands.Keys.ToList())
        {
            try
            {
                Month(band, now);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} 第 {band} 股月结失败: {exception.Message}");
            }
        }
    }

    private static void Month(long band, double now)
    {
        List<City> bases = Bases(band);
        if (bases.Count == 0)
        {
            Bands.Remove(band);
            LostAt.Remove(band);
            return;
        }
        foreach (City seat in bases.ToList())
        {
            var data = seat.GetOrCreate();
            bool banned = SeaBanned(seat.kingdom?.GetEmpire());
            data.pirate_men += Rules.Recruits(CityPopulationSystem.GetBackgroundTotal(seat), banned);
            if (!banned && data.pirate_ships < Rules.ShipRoom(data.pirate_men) && UnityEngine.Random.value < Rules.ship_build)
                data.pirate_ships++;
            // 剿：驻在据点的官军杀伤，外海的水师烧船
            float troops = TroopsAt(seat.kingdom, seat);
            if (troops > 0f) data.pirate_men -= Rules.Suppressed(troops);
            int warships = Warships(Navies(seat.kingdom), Waters(seat));
            if (warships > 0 && data.pirate_ships > 0 && UnityEngine.Random.value < Rules.InterceptOdds(warships, data.pirate_ships))
                data.pirate_ships = Math.Max(0, data.pirate_ships - Math.Max(1, Mathf.CeilToInt(data.pirate_ships * Rules.intercept_ships)));
            if (data.pirate_men >= Rules.clear_men) continue;
            string name = LeaderName(seat);
            Empire owner = seat.kingdom?.GetEmpire();
            Clear(seat, band);
            bases.Remove(seat);
            LostAt[band] = now;
            string key = bases.Count == 0 ? "pirate_dispersed_history" : "pirate_cleared_history";
            Note(owner, string.Format(LM.Get(key), name, seat.GetCityName()), default, seat.kingdom, screen: bases.Count == 0);
        }
        if (bases.Count == 0)
        {
            Bands.Remove(band);
            LostAt.Remove(band);
            return;
        }
        Spread(band, bases);
        int gap = Math.Max(1, Rules.raid_months);
        if ((_month + (int)(Math.Abs(band) % gap)) % gap == 0) Raid(bases, now);
    }

    // 人多了分出新据点
    private static void Spread(long band, List<City> bases)
    {
        if (bases.Count >= Rules.max_bases) return;
        City from = Main(bases);
        var data = from.GetOrCreate();
        if (data.pirate_men < Rules.split_men) return;
        float men = data.pirate_men * Rules.split_share;
        City target = Near(from).Where(city => !IsBase(city) && city != city.kingdom.capital && TroopsAt(city.kingdom, city) < men)
            .OrderBy(city => TroopsAt(city.kingdom, city)).ThenBy(city => (city.city_center - from.city_center).sqrMagnitude)
            .FirstOrDefault();
        if (target == null) return;
        int ships = (int)(data.pirate_ships * Rules.split_share);
        data.pirate_men -= men;
        data.pirate_ships -= ships;
        Mark(target, band, men, ships, data.pirate_leader, data.pirate_leader_actor);
        bases.Add(target);
        Note(target.kingdom?.GetEmpire(), string.Format(LM.Get("pirate_spread_history"), LeaderName(from), target.GetCityName()),
            default, target.kingdom);
    }

    // 出海劫掠：人最多的那处出船
    private static void Raid(List<City> bases, double now)
    {
        City from = Main(bases);
        var data = from.GetOrCreate();
        if (data.pirate_ships <= 0 || data.pirate_men <= 0f) return;
        List<City> targets = Near(from).Where(city => !IsBase(city) && TradeLeagueSystem.Of(city) == null)
            .OrderByDescending(city => city.GetMoney() + CityPopulationSystem.GetBackgroundTotal(city) * 0.1f).Take(3).ToList();
        if (targets.Count == 0) return;
        City target = targets[UnityEngine.Random.Range(0, targets.Count)];
        string name = LeaderName(from);
        // 那片海上有对方水师：先打一仗
        List<Kingdom> navies = Navies(target.kingdom);
        HashSet<int> waters = Waters(target);
        int warships = Warships(navies, waters);
        if (warships > 0 && UnityEngine.Random.value < Rules.InterceptOdds(warships, data.pirate_ships))
        {
            int lost = Math.Max(1, Mathf.CeilToInt(data.pirate_ships * Rules.intercept_ships));
            data.pirate_ships = Math.Max(0, data.pirate_ships - lost);
            data.pirate_men *= 1f - Rules.intercept_men;
            LoseWarships(navies, waters, Mathf.FloorToInt(warships * Rules.navy_loss));
            FrontSystem.Log(target.kingdom, string.Format(LM.Get("pirate_intercepted_log"), name, target.GetCityName(), lost));
            return;
        }
        float raiders = Mathf.Min(data.pirate_men, data.pirate_ships * Rules.men_per_ship);
        if (UnityEngine.Random.value >= Rules.RaidOdds(raiders, TroopsAt(target.kingdom, target)))
        {
            data.pirate_men -= raiders * Rules.repelled_loss;
            FrontSystem.Log(target.kingdom, string.Format(LM.Get("pirate_repelled_log"), name, target.GetCityName()));
            return;
        }
        int money = (int)(target.GetMoney() * Rules.loot_money);
        if (money > 0) target.SubMoney(money, TreasuryCategory.Other);
        int food = (int)(MarketSystem.Stock(target, MarketSystem.Good.Food) * Rules.loot_food);
        if (food > 0) PopulationEconomySystem.TakeFood(target, food);
        int people = ScorchedEarthSystem.Kill(target, Rules.loot_people);
        data.pirate_men += people * 0.5f;
        target.GetOrCreate().pirate_raided_at = now;
        string text = string.Format(LM.Get("pirate_raid_history"), name, target.GetCityName(), money, people);
        FrontSystem.Log(target.kingdom, text);
        Note(target.kingdom.GetEmpire(), text, default, target.kingdom);
    }

    #endregion

    #region 海禁与招抚

    // 海禁(见 TempFac_海禁)
    public static string Ban(Empire empire)
    {
        if (!Rules.enabled || empire?.data == null) return LM.Get("claim_outcome_海禁_none");
        empire.data.sea_ban_until = Now + Rules.ban_years * YearlyStagger.YearSeconds;
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Merchant, Rules.ban_grievance);
        Note(empire, string.Format(LM.Get("sea_ban_history"), Rules.ban_years), default, empire.CoreKingdom, screen: true);
        return string.Format(LM.Get("claim_outcome_海禁_done"), Rules.ban_years);
    }

    // 招抚(见 TempFac_招抚海寇)：挑人最多的一股；返回结果的一句话
    public static string Pacify(Empire empire)
    {
        List<long> bands = BandsIn(empire);
        if (bands.Count == 0) return LM.Get("claim_outcome_招抚海寇_none");
        long band = bands.OrderByDescending(id => Total(Bases(id)).men).First();
        List<City> bases = Bases(band);
        (float men, int ships) = Total(bases);
        City seat = Main(bases.Where(city => city.kingdom?.GetEmpire() == empire).ToList()) ?? Main(bases);
        PersonView head = Leader(seat);
        string name = LeaderName(seat);
        bool ambitious = head.Exists && (head.HasTrait("ambitious") || head.HasTrait("evil"));
        if (UnityEngine.Random.value >= Rules.AcceptChance(Cornered(band, men), ambitious))
            return string.Format(LM.Get("claim_outcome_招抚海寇_refused"), name);
        foreach (City city in bases) Clear(city, band);
        Bands.Remove(band);
        LostAt.Remove(band);
        if (Rules.Garrison(men) && head.Alive && seat.kingdom?.GetEmpire() == empire)
        {
            string done = Settle(empire, seat, bases.Where(city => city.kingdom == seat.kingdom).ToList(), head, name, men, ships);
            if (done != null) return done;
        }
        return Disband(empire, seat, name, men, ships);
    }

    // 人多的：带着同一国里的据点安插成一镇(同霸府另置一镇，见 HegemonCourt.Decree)，首领出任镇将，船成本镇水师
    private static string Settle(Empire empire, City seat, List<City> region, PersonView head, string name, float men, int ships)
    {
        Kingdom lord = seat.kingdom;
        Kingdom fresh = SecessionGate.Sanctioned(() =>
            KingdomFounding.Available(seat) ? empire.SetEnfeoff(seat, head) : KingdomFounding.Found(seat, head));
        if (fresh?.data == null)
        {
            LogService.LogWarning($"{Tag} {name} 受抚，{seat.GetCityName()}安插一镇没成，改编进官军");
            return null;
        }
        foreach (City city in region)
            if (city != seat && city.kingdom == lord) city.joinAnotherKingdom(fresh);
        fresh.setCapital(seat);
        fresh.SetFiedTimestamp(Now);
        empire.join(fresh, true, true);
        fresh.SetRegimeType(RegimeType.LvLing);
        fresh.LoadRegime();
        fresh.RemoveMainTitle();
        KingdomTitle title = seat.GetTitle();
        if (title?.data != null && title.FindMainTitleKingdom() == null && lord?.GetAdministrativeTitle() != title)
            fresh.SetAdministrativeTitle(title);
        SouthernGarrisonSystem.Convert(fresh);
        SouthernGarrisonSystem.Recolor(empire);
        World.world.zone_calculator?.dirtyAndClear();
        // 照受抚的流寇记着：抚饷、复叛(见 Pacification.Yearly)
        var data = fresh.GetOrCreate();
        data.pacified_at = Now;
        data.pacified_empire = empire.id;
        data.pacified_unpaid = 0;
        CorpsData corps = CorpsSystem.RaiseStanding(fresh, seat, men);
        if (corps != null && head.Alive) CorpsSystem.AssignGeneral(fresh, corps, head);
        NavySystem.GrantFleet(fresh, seat, ships);
        string text = string.Format(LM.Get("pirate_garrison_history"), name, seat.GetCityName(), fresh.GetKingdomName(),
            Mathf.RoundToInt(men), ships);
        if (head.Exists) FactionPeople.Bio(head, text);
        Note(empire, text, head, fresh, screen: true);
        return string.Format(LM.Get("claim_outcome_招抚海寇_garrison"), name, seat.GetCityName(), fresh.GetKingdomName());
    }

    // 人少的：船并进官军水师(就近的一支，没有就在最近的港口另编一支)，人散归乡里
    private static string Disband(Empire empire, City seat, string name, float men, int ships)
    {
        Kingdom core = empire.CoreKingdom;
        int merged = 0;
        if (core?.data != null && ships > 0)
        {
            FleetData fleet = NavySystem.Of(core).Where(item => item != null && item.warships + item.transports > 0)
                .OrderBy(item => Distance(World.world.cities.get(item.home_city_id), seat)).FirstOrDefault();
            if (fleet != null)
            {
                fleet.warships += ships;
                merged = ships;
            }
            else
            {
                City port = NavySystem.Ports(core).OrderBy(city => Distance(city, seat)).FirstOrDefault();
                if (port != null && NavySystem.GrantFleet(core, port, ships) != null) merged = ships;
            }
        }
        string text = string.Format(LM.Get("pirate_disband_history"), name, merged, Mathf.RoundToInt(men));
        Note(empire, text, default, core, screen: true);
        return string.Format(LM.Get("claim_outcome_招抚海寇_disband"), name, merged);
    }

    private static float Distance(City a, City b) =>
        !Alive(a) || !Alive(b) ? float.MaxValue : (a.city_center - b.city_center).sqrMagnitude;

    #endregion

    private static void Note(Empire empire, string text, PersonView person, Kingdom kingdom, bool screen = false)
    {
        if (empire != null) EventRecorder.Record(empire, text, person, kingdom);
        if (screen && kingdom != null) TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"{Tag} {text}");
    }
}
