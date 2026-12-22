using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 漕运(京师粮路，用户 2026-12-22 选"律令制帝国都算"、断漕的后果四项全做)：
//   · 京师除了自己吃，还得养百官宫廷：每年漕额 = 朝廷所在之城的户数 × court_share + 听命中央的城数 × per_city，
//     一个月至多调粮区余粮的 max_draw(太平年间也不掏空各地)；
//   · 每月先吃京城自己的余粮，不够的从听命中央的余粮城(存粮超过户数 × cushion 的)沿路运来：自京城往外找路(ZoneSurvey)，
//     本朝直辖与无主之地照走，割据军府的地多走 garrison_toll 倍、每经一镇截留 skim，叛军、交战之国、外国的地走不通；
//     近的先运，一城一个月至多运漕额的 ship_share(一条路运力有限)、出它余粮的 city_draw，路上按路程折损；
//   · 运不够先开京仓(国家粮仓)，再吃京城的存粮(留够户数 × keep)；还缺的是京师缺粮(hunger 0~1，按月平滑)。
//   后果：
//   · 禁军忠诚目标降 hunger × palace_loyalty(见 PalaceArmySystem)：饿着的禁军不奉诏，低了就政变；
//   · 断了路的城(走得到、只是被叛军或交战之国隔开)粮赋交不进京仓，京仓的赈济也送不过去(见 GranarySystem)；
//   · 截断粮路的叛军，平叛直接按中央大军一级调兵(见 SuppressionSystem)；
//   · 连着 forage_months 个月缺粮 forage_hunger 以上，天子带朝廷沿路去存粮最多的直辖大城就食(见 EmperorTourSystem.GoForage)，
//     在那里吃那里的粮；京师粮路能运到漕额的 return_share、连着 return_months 个月(或住满 forage_years 年)再回銮。
// 只管律令制、没进近代的帝国；霸府时局里天子由霸府养，不管。随帝国每月的更新跑(Empire.update)，自己按月限频。只在主线程调用。
// 找粮路分帧走(以前到期那一帧走两三遍，大的帝国一遍三五十毫秒)：走粮路的那几帧里截路名单、缺粮都沿用上个月的，走完那一帧结账
public static class GrainRoute
{
    private static GrainRouteRules Rules => GrainRouteRules.Config;

    private enum Standing { Open, Direct, Garrison, Blocked }

    // 这个月断了路的城、截断粮路的国(按帝国)；不存档，读档后头一个月重算
    private static readonly Dictionary<long, HashSet<long>> Cut = new();
    private static readonly Dictionary<long, List<long>> Cutters = new();
    private static object _world;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    public static bool Applies(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        return Rules.enabled && empire?.data != null && Alive(core) && Alive(core.capital) && !empire.IsArchived() &&
               core.GetRegime()?.type == RegimeType.LvLing && !ModernStability.IsModern(core) && !HegemonCourt.Active(empire) &&
               (empire.cities_list?.Count ?? 0) >= Rules.min_cities;
    }

    #region 对外

    // 这座城眼下与京城断了路(交不进京仓、也领不到赈济)
    public static bool Severed(City city)
    {
        Empire empire = city?.kingdom?.GetEmpire();
        return empire != null && Cut.TryGetValue(empire.id, out HashSet<long> cut) && cut.Contains(city.data.id);
    }

    // 禁军忠诚目标扣多少(见 PalaceArmySystem.LoyaltyTarget)
    public static float PalaceHunger(Empire empire) =>
        empire?.data == null || !Applies(empire) ? 0f : Mathf.Clamp01(empire.data.grain_hunger) * Rules.palace_loyalty;

    // 这一伙叛军(或交战之国)截着京师的粮路(见 SuppressionSystem)
    public static bool Cuts(Kingdom loyal, Kingdom rebel)
    {
        Empire empire = loyal?.GetEmpire();
        return empire != null && rebel != null && Cutters.TryGetValue(empire.id, out List<long> ids) && ids.Contains(rebel.id);
    }

    // 就食在外：京师粮路通了、住够了就回銮(见 EmperorTourSystem.CheckStay)
    public static bool MayReturn(Empire empire)
    {
        var data = empire?.data;
        if (data == null || !Applies(empire)) return true;
        // 就食之城丢了
        if (!(World.world.cities.get(data.tour_city) is City city && Alive(city) && city.kingdom?.GetEmpire() == empire)) return true;
        if (data.tour_since >= 0d && Date.getYearsSince(data.tour_since) >= Rules.forage_years) return true;
        return data.grain_return_months >= Rules.return_months;
    }

    // 就食路上走哪条路：只走粮能走的地(本朝、无主、割据军府)，走不通照军团的寻路
    internal static List<int> PathFor(Empire empire, TileZone from, TileZone to)
    {
        var memo = new Dictionary<Kingdom, Standing>();
        ZoneSurvey survey = Walk(empire, from, memo, false, to);
        // 就食路线当场走完
        while (survey.Step(int.MaxValue))
        {
        }
        return survey.Path(to) ?? CorpsSystem.PathFor(from, to);
    }

    // 说法：华夏一线叫漕运，别的叫粮运
    public static string Word(Empire empire) =>
        LM.Get(empire?.CoreKingdom != null && RealmNamingSystem.IsHuaxia(empire.CoreKingdom) ? "grain_route_word_huaxia" : "grain_route_word");

    // 皇帝标记悬停：运不够时写到京几成、京仓还能撑几个月；运得足的为空
    public static string Text(Empire empire)
    {
        var data = empire?.data;
        if (data == null || !Applies(empire) || data.grain_supply < 0f || data.grain_supply >= 0.95f && data.grain_hunger < Rules.restore_line) return null;
        int share = Mathf.RoundToInt(Mathf.Clamp01(data.grain_supply) * 100f);
        if (data.grain_hunger >= Rules.restore_line) return string.Format(LM.Get("grain_route_tip_hungry"), share);
        return data.grain_reserve_months >= 0f
            ? string.Format(LM.Get("grain_route_tip_reserve"), share, Mathf.Max(1, Mathf.FloorToInt(data.grain_reserve_months)))
            : string.Format(LM.Get("grain_route_tip_short"), share);
    }

    public static bool Hungry(Empire empire) => empire?.data != null && empire.data.grain_hunger >= Rules.restore_line;

    public static void ResetWorldState()
    {
        Cut.Clear();
        Cutters.Clear();
        Jobs.Clear();
        Walks.Cancel();
    }

    #endregion

    #region 每月

    public static void Update(Empire empire)
    {
        if (empire?.data == null || World.world == null) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            ResetWorldState();
        }
        var data = empire.data;
        // 上一回的粮路还在分帧走：走完再起下一回(到时按隔了几个月结算)
        if (Queued(empire)) return;
        double now = World.world.getCurWorldTime();
        if (data.grain_at >= 0d && now >= data.grain_at && Date.getMonthsSince(data.grain_at) < 1) return;
        int months = data.grain_at < 0d || now < data.grain_at ? 1 : Mathf.Clamp(Date.getMonthsSince(data.grain_at), 1, 3);
        double previous = data.grain_at;
        data.grain_at = now;
        if (!Applies(empire))
        {
            Clear(empire);
            return;
        }
        try { Month(empire, months, previous); }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][漕运] {empire.data.name} 结算失败: {exception.Message}");
        }
    }

    private static void Clear(Empire empire)
    {
        var data = empire.data;
        data.grain_hunger = 0f;
        data.grain_hunger_months = 0;
        data.grain_return_months = 0;
        data.grain_supply = -1f;
        data.grain_reserve_months = -1f;
        data.grain_cut = false;
        Cut.Remove(empire.id);
        Cutters.Remove(empire.id);
    }

    // 一座城一个月能出多少粮(运到之前)
    private readonly struct Source
    {
        public readonly City City;
        public readonly TileZone Zone;
        public readonly float Surplus;

        public Source(City city, TileZone zone, float surplus)
        {
            City = city;
            Zone = zone;
            Surplus = surplus;
        }
    }

    // 一个帝国这一回的漕运：先分段走粮路(朝廷所在之城、京城、打通了的路)，走完那一帧结账
    private enum Leg { Home, Capital, Open }

    private sealed class MonthJob
    {
        public Empire empire;
        public Kingdom core;
        public City capital, seat;
        public TileZone palace;
        public int months;
        public double previousAt;
        // 这一回各国的地算什么(StandOf)：走粮路的几帧里照这一份，结账前另行复核源城
        public readonly Dictionary<Kingdom, Standing> memo = new();
        public List<(City city, TileZone zone, Standing standing)> cities;
        public HashSet<int> targets;
        public ZoneSurvey survey, fromCapital, open;
        public List<(City city, TileZone zone)> lost;
        public Leg leg;
    }

    private static readonly List<MonthJob> Jobs = new();
    private static readonly YearlySlices Walks = new("漕运·粮路");
    // 走粮路每走这么多块看一次时限
    private const int WalkChunk = 64;

    // 这个帝国上一回的粮路还在分帧走(每帧随帝国更新问一遍，不另分配)
    private static bool Queued(Empire empire)
    {
        if (!Walks.Running) return false;
        foreach (MonthJob job in Jobs)
            if (job.empire == empire) return true;
        return false;
    }

    private static void Month(Empire empire, int months, double previousAt)
    {
        Kingdom core = empire.CoreKingdom;
        City capital = core.capital, seat = Seat(empire);
        TileZone home = seat.getTile()?.zone, palace = capital.getTile()?.zone;
        if (home == null || palace == null) return;
        var job = new MonthJob { empire = empire, core = core, capital = capital, seat = seat, palace = palace, months = months, previousAt = previousAt };
        var memo = job.memo;
        // 帝国各城(作乱的不算)：找路走到这些城就停，不把整片地都走一遍
        var cities = new List<(City city, TileZone zone, Standing standing)>();
        foreach (City city in empire.cities_list)
        {
            if (!Alive(city) || city.getTile()?.zone is not TileZone zone) continue;
            Standing standing = StandOf(empire, city.kingdom, memo);
            if (standing != Standing.Blocked) cities.Add((city, zone, standing));
        }
        var targets = new HashSet<int>(cities.Select(entry => entry.zone.id));
        job.cities = cities;
        job.targets = targets;
        job.survey = Walk(empire, home, memo, false, targets: targets);
        // 排队分帧走(独立核心照旧当场走完、当场结账)；队里剩下的是读档、换世界作废了的
        if (!Walks.Running) Jobs.Clear();
        Jobs.Add(job);
        if (!Walks.Running) Walks.Start(null, StepJobs);
    }

    // 排着的逐个往下走；做满一段的时限还有剩下的返回 true
    private static bool StepJobs()
    {
        while (Jobs.Count > 0)
        {
            MonthJob job = Jobs[0];
            bool more = false;
            try
            {
                more = Step(job);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][漕运] {job.empire?.data?.name} 结算失败: {exception.Message}");
            }
            if (more) return true;
            Jobs.RemoveAt(0);
            if (YearlySlices.StepDue()) return Jobs.Count > 0;
        }
        return false;
    }

    // 一回往下走：走满一段的时限还没走完返回 true；中途帝国亡了的丢掉
    private static bool Step(MonthJob job)
    {
        Empire empire = job.empire;
        if (empire?.data == null || !empire.isAlive() || empire.IsArchived()) return false;
        while (true)
            switch (job.leg)
            {
                case Leg.Home:
                    if (Advance(job.survey)) return true;
                    job.fromCapital = job.seat == job.capital ? job.survey : Walk(empire, job.palace, job.memo, false, targets: job.targets);
                    job.leg = Leg.Capital;
                    break;
                case Leg.Capital:
                    if (Advance(job.fromCapital)) return true;
                    // 京城走不到的城：打通了(交战、作乱的地也当能走)走不走得到、是谁截的(见 Mark)
                    job.lost = job.cities.Where(entry => !job.fromCapital.Reaches(entry.zone)).Select(entry => (entry.city, entry.zone)).ToList();
                    if (job.lost.Count > 0) job.open = Walk(empire, job.palace, job.memo, true, targets: job.lost.Select(entry => entry.zone.id).ToList());
                    job.leg = Leg.Open;
                    break;
                default:
                    if (job.open != null && Advance(job.open)) return true;
                    Settle(job);
                    return false;
            }
    }

    // 往下走一段；做满一段的时限还没走完返回 true
    private static bool Advance(ZoneSurvey survey)
    {
        while (survey.Step(WalkChunk))
            if (YearlySlices.StepDue()) return true;
        return false;
    }

    // 结账(以前 Month 的后半截)：截路名单(Mark)也在这一帧换，作罢的不换
    private static void Settle(MonthJob job)
    {
        Empire empire = job.empire;
        var data = empire.data;
        int months = job.months;
        Kingdom core = job.core;
        City capital = job.capital, seat = job.seat;
        // 走粮路的几帧里不再管漕运、京城失陷、迁都、起驾就食的：这一回作罢，下回照隔了几个月重算
        if (!Applies(empire) || empire.CoreKingdom != core || core.capital != capital || Seat(empire) != seat)
        {
            data.grain_at = job.previousAt;
            return;
        }
        var memo = job.memo;
        ZoneSurvey survey = job.survey, fromCapital = job.fromCapital;
        // 粮区：听命中央的城；朝廷所在之城自己的余粮另算。
        // 走粮路的几帧里没了、易主、作乱的城不算(粮是沿路从源城扣的，城没了不能再扣)
        var fresh = new Dictionary<Kingdom, Standing>();
        var sources = new List<Source>();
        int direct = 0;
        float total = 0f;
        foreach ((City city, TileZone zone, Standing standing) in job.cities)
        {
            if (standing != Standing.Direct) continue;
            if (!Alive(city) || city.kingdom?.GetEmpire() != empire || StandOf(empire, city.kingdom, fresh) != Standing.Direct) continue;
            direct++;
            float surplus = Surplus(city, Rules.cushion);
            if (city == seat || surplus < 1f) continue;
            total += surplus;
            sources.Add(new Source(city, zone, surplus));
        }
        Mark(empire, job.open, job.lost);
        float seatHouseholds = CityPopulationSystem.Households(seat);
        float need = Mathf.Min(Rules.Quota(seatHouseholds, direct) / 12f * months, (total + Surplus(seat, Rules.cushion)) * Rules.max_draw * months);
        if (need < 1f)
        {
            data.grain_hunger = Rules.Smooth(data.grain_hunger, 0f, months);
            data.grain_supply = 1f;
            data.grain_reserve_months = -1f;
            data.grain_hunger_months = 0;
            data.grain_return_months += months;
            Chronicle(empire, seat);
            return;
        }
        // 京城自己的余粮先吃(不用运)，再从近处运
        float remaining = need - Take(seat, Mathf.Min(need, Surplus(seat, Rules.cushion)));
        remaining -= Ship(empire, survey, sources, memo, remaining, need);
        float fed = need - remaining;
        // 京仓(国家粮仓在京城)，再吃京城的存粮
        if (remaining >= 1f && seat == capital) remaining -= GranarySystem.Withdraw(core, remaining);
        if (remaining >= 1f) remaining -= Take(seat, Mathf.Min(remaining, Surplus(seat, Rules.keep)));
        data.grain_hunger = Rules.Smooth(data.grain_hunger, Mathf.Clamp01(remaining / need), months);
        data.grain_supply = Mathf.Clamp01(fed / need);
        // 京仓与京城存粮还够补几个月的缺口
        float gap = (need - fed) / months;
        float banked = (seat == capital ? GranarySystem.Stock(core) : 0f) + Surplus(seat, Rules.keep);
        data.grain_reserve_months = gap >= 1f ? banked / gap : -1f;
        data.grain_hunger_months = data.grain_hunger >= Rules.forage_hunger ? data.grain_hunger_months + months : 0;
        // 就食在外：看京师那边的粮路能不能运足
        data.grain_return_months = seat == capital ? 0
            : Capacity(empire, fromCapital, sources.Where(source => source.City != capital).ToList(), memo, need) >= need * Rules.return_share
                ? data.grain_return_months + months : 0;
        Chronicle(empire, seat);
        if (seat == capital) Forage(empire, survey, sources, memo, need / months);
    }

    // 朝廷在哪座城吃饭：就食到了地方的在那里，别的在京城
    private static City Seat(Empire empire)
    {
        var data = empire.data;
        if (data.tour_kind == EmperorTourSystem.Forage && !data.tour_returning && data.tour_arrived >= 0d &&
            World.world.cities.get(data.tour_city) is City city && Alive(city) && city.kingdom?.GetEmpire() == empire) return city;
        return empire.CoreKingdom.capital;
    }

    // 存粮超过户数 × line 的部分
    private static float Surplus(City city, float line) =>
        Mathf.Max(0f, MarketSystem.Stock(city, MarketSystem.Good.Food) - CityPopulationSystem.Households(city) * line);

    private static float Take(City city, float amount) =>
        amount < 1f ? 0f : PopulationEconomySystem.TakeFood(city, Mathf.FloorToInt(amount));

    // 从各城沿路运粮，近的先运；返回运到的
    private static float Ship(Empire empire, ZoneSurvey survey, List<Source> sources, Dictionary<Kingdom, Standing> memo, float want, float need)
    {
        float delivered = 0f;
        foreach (Source source in sources.Where(source => survey.Reaches(source.Zone)).OrderBy(source => survey.To(source.Zone)))
        {
            if (want - delivered < 1f) break;
            float arrive = Rules.Arrive(survey.To(source.Zone), Garrisons(empire, survey, source.Zone, memo));
            float send = Mathf.Min((want - delivered) / arrive, Mathf.Min(need * Rules.ship_share / arrive, source.Surplus * Rules.city_draw));
            delivered += Take(source.City, send) * arrive;
        }
        return delivered;
    }

    // 这条粮路一个月能运到多少(不动粮，回銮用)
    private static float Capacity(Empire empire, ZoneSurvey survey, List<Source> sources, Dictionary<Kingdom, Standing> memo, float need)
    {
        float total = 0f;
        foreach (Source source in sources)
        {
            if (!survey.Reaches(source.Zone)) continue;
            float arrive = Rules.Arrive(survey.To(source.Zone), Garrisons(empire, survey, source.Zone, memo));
            total += Mathf.Min(need * Rules.ship_share, source.Surplus * Rules.city_draw * arrive);
        }
        return total;
    }

    #endregion

    #region 路

    // 一国的地对这个朝廷算什么：无主、直辖、割据军府、走不通(叛军、交战之国、外国)
    private static Standing StandOf(Empire empire, Kingdom owner, Dictionary<Kingdom, Standing> memo)
    {
        if (owner?.data == null || owner.wild || owner.isNeutral()) return Standing.Open;
        if (memo.TryGetValue(owner, out Standing known)) return known;
        Kingdom core = empire.CoreKingdom;
        Standing result = owner.GetEmpire() != empire || owner.IsLocalRebelling() || owner.IsFactionRebelling() || owner != core && FrontSystem.Hostile(core, owner)
            ? Standing.Blocked
            : owner == core || EmpirePeacePatch.Obeys(empire, owner) ? Standing.Direct : Standing.Garrison;
        memo[owner] = result;
        return result;
    }

    // 隔断粮路的：交战之国、本朝作乱的成员(外国不算，那是本来就不走的地)
    private static bool AtWar(Empire empire, Kingdom owner)
    {
        if (owner?.data == null || owner.wild || owner.isNeutral() || owner.isRekt()) return false;
        Kingdom core = empire.CoreKingdom;
        return owner != core && FrontSystem.Hostile(core, owner) ||
               owner.GetEmpire() == empire && (owner.IsLocalRebelling() || owner.IsFactionRebelling());
    }

    // 自 from 往外找粮能走的路(只起步，分段走见 Advance)；throughWar 时交战、作乱的地也当能走(看是谁截的路)
    private static ZoneSurvey Walk(Empire empire, TileZone from, Dictionary<Kingdom, Standing> memo, bool throughWar, TileZone goal = null,
        ICollection<int> targets = null) =>
        ZoneSurvey.Begin(from, empire.CoreKingdom, zone =>
        {
            Kingdom owner = FrontSystem.Controller(zone);
            return StandOf(empire, owner, memo) switch
            {
                Standing.Open or Standing.Direct => 1f,
                Standing.Garrison => Rules.garrison_toll,
                _ => throughWar && AtWar(empire, owner) ? 1f : 0f
            };
        }, Rules.reach, Rules.Rough, goal, targets);

    // 路上经过几家割据军府
    private static int Garrisons(Empire empire, ZoneSurvey survey, TileZone to, Dictionary<Kingdom, Standing> memo)
    {
        List<int> path = survey.Path(to);
        if (path == null) return 0;
        HashSet<Kingdom> seen = null;
        foreach (int id in path)
            if (CorpsSystem.ZoneById(id) is TileZone zone && FrontSystem.Controller(zone) is Kingdom owner &&
                StandOf(empire, owner, memo) == Standing.Garrison)
                (seen ??= new HashSet<Kingdom>()).Add(owner);
        return seen?.Count ?? 0;
    }

    // 断了路的城(打通了走得到的)、是谁截的；open 是打通了从京城走的路(没有走不到的城时为空)
    private static void Mark(Empire empire, ZoneSurvey open, List<(City city, TileZone zone)> lost)
    {
        if (lost.Count == 0)
        {
            Cut.Remove(empire.id);
            Cutters.Remove(empire.id);
            return;
        }
        var cut = new HashSet<long>();
        var blockers = new Dictionary<long, int>();
        foreach ((City city, TileZone zone) in lost)
        {
            List<int> path = open.Path(zone);
            if (path == null) continue;
            cut.Add(city.data.id);
            foreach (int id in path)
                if (CorpsSystem.ZoneById(id) is TileZone step && FrontSystem.Controller(step) is Kingdom owner && AtWar(empire, owner))
                    blockers[owner.id] = blockers.TryGetValue(owner.id, out int count) ? count + 1 : 1;
        }
        Cut[empire.id] = cut;
        Cutters[empire.id] = blockers.OrderByDescending(pair => pair.Value).Select(pair => pair.Key).ToList();
    }

    #endregion

    #region 史书与就食

    private static void Chronicle(Empire empire, City seat)
    {
        var data = empire.data;
        string word = Word(empire);
        if (!data.grain_cut && data.grain_hunger >= Rules.cut_line)
        {
            data.grain_cut = true;
            List<string> names = (Cutters.TryGetValue(empire.id, out List<long> ids) ? ids : new List<long>())
                .Select(id => World.world.kingdoms.get(id)).Where(Alive).Take(2).Select(kingdom => kingdom.GetKingdomName()).ToList();
            string text = names.Count > 0
                ? string.Format(LM.Get("grain_route_cut_history"), string.Join(LM.Get("list_separator"), names), word, seat.GetCityName())
                : string.Format(LM.Get("grain_route_short_history"), word, seat.GetCityName());
            EventRecorder.Record(empire, text, empire.EmperorPerson, empire.CoreKingdom);
            LogService.LogInfo($"[EmpireCraft][漕运] {empire.data.name}：{text}");
        }
        else if (data.grain_cut && data.grain_hunger < Rules.restore_line)
        {
            data.grain_cut = false;
            EventRecorder.Record(empire, string.Format(LM.Get("grain_route_restored_history"), word, seat.GetCityName()), empire.EmperorPerson, empire.CoreKingdom);
        }
    }

    // 京仓见底、京师连月缺粮：天子带朝廷去存粮最多、走得到的直辖大城就食
    private static void Forage(Empire empire, ZoneSurvey survey, List<Source> sources, Dictionary<Kingdom, Standing> memo, float monthly)
    {
        var data = empire.data;
        if (data.grain_hunger_months < Rules.forage_months || !string.IsNullOrEmpty(data.tour_kind) || HegemonCourt.Held(empire)) return;
        PersonView emperor = empire.EmperorPerson;
        if (!emperor.Alive || RulerQualitySystem.IsMinor(emperor)) return;
        City best = null;
        float most = monthly * Rules.forage_stock_months;
        foreach (Source source in sources)
        {
            if (!survey.Reaches(source.Zone) || survey.To(source.Zone) > Rules.forage_reach || source.Surplus <= most) continue;
            most = source.Surplus;
            best = source.City;
        }
        if (best == null || !EmperorTourSystem.GoForage(empire, best)) return;
        data.grain_hunger_months = 0;
        data.grain_return_months = 0;
        LogService.LogInfo($"[EmpireCraft][漕运] {empire.data.name} 天子就食 {best.GetCityName()}(余粮 {most:0}，每月要 {monthly:0})");
    }

    #endregion
}
