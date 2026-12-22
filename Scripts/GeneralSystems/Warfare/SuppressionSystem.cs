using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 平叛分级调兵(用户 2026-12-22 截图：两处叛地各占一角，全国十几处驻军都往那两头赶，箭头横穿整张图，帧数也掉。
// "地方叛乱仅由附近的驻军去处理，挡不住了邻近增援，最后才是中央军，中央军先征召、并成一个大图标，然后移动过去"
// "边军长期驻守，不会因为这种小叛乱出动，除非是大事""可以考虑用制度树来解锁")。数值在根目录 SuppressionRules.json。
//   · 四级：附近驻军 → 邻近增援 → 中央军 → 坐大。每级只派够用的兵，由近及远挑；没点到名的不许去打这伙叛军(见 Bars)，
//     只有叛军打到跟前时照常守城。以前中央一吃紧就诏令全体成员出征(WarScopeSystem.OrderMembers)，出征的军又不看远近；
//   · 中央军先到都城集结，到齐七成就开拔，路上附编成一股走(借 CorpsAttachment)，画成一块兵牌、只寻一条路；
//   · 边镇的军不点名。坐大了才从几个镇各分出几成人马入援(借 CorpsSystem.Detach)，本镇留大头，仗打完并回；统领跋扈的抽不动；
//   · 制度(InstitutionTrees 里节点的 features)：Reinforce 别的成员国也来增援，Army 中央军集结成一股，Posts 立边镇，Relief 边镇入援。
//     没有的也照样分级、只派够用的兵：邻近只出本国的，中央军各走各的，边军抽不动。近代国家都算有。
// 只管叛军打朝廷的仗(见 MusterSystem.IsRebellion)；有别的国家帮着叛军打的、叛地隔着海陆路谁也走不到的不管，照旧动员、登陆。
public static class SuppressionSystem
{
    public const string Reinforce = "local_reinforcement", Army = "field_army", Posts = "border_posts", Relief = "border_relief";
    public static readonly string[] Features = { Reinforce, Army, Posts, Relief };

    private const string Tag = "[EmpireCraft][平叛]";

    private sealed class Case
    {
        public SuppressionState State;
        public HashSet<long> Called;
        // 这一伙叛军的各国；正被他们打的各城
        public HashSet<long> Rebels, Hit;
        public City Capital;
        // 点了名的各支、叛军的各支、叛军的各城：分路去打(见 Crowded)
        public List<CorpsData> Force, Bands;
        public List<City> Seats;
        public float Average;
        // 离叛地多少地块以内算附近(见 SuppressionRules.Reach)
        public float Local;
    }

    private struct Troop
    {
        public Kingdom Kingdom;
        public CorpsData Corps;
        // 离叛地最近的一处多远，那一处在哪
        public float Distance;
        public TileZone Goal;
    }

    // (朝廷, 叛军) → 这场叛乱；军 → 点了它名的那场；只有叛军在打的城 → 多少地块以内的照常去守
    private static readonly Dictionary<(long, long), Case> Cases = new();
    private static readonly Dictionary<long, Case> ByCorps = new();
    private static readonly Dictionary<long, float> RebelOnly = new();

    private static SuppressionRules Rules => SuppressionRules.Config;

    public static void Reset()
    {
        Cases.Clear();
        ByCorps.Clear();
        RebelOnly.Clear();
    }

    #region 读

    // 有没有这一条制度
    public static bool Unlocked(Kingdom kingdom, string feature)
    {
        Kingdom core = FrontSystem.Realm(kingdom);
        if (core?.data == null) return false;
        if (ModernStability.IsModern(core)) return true;
        string culture = CultureService.GetInstitutionCulture(core);
        return CultureService.IsValidCulture(culture) && InstitutionSystem.HasFeature(culture, feature);
    }

    // 刚打下来、还有兵弹压着的城(见 EmpireCraftCityBehCheckJoinRebellion)
    public static bool Pacified(City city)
    {
        double at = city.GetOrCreate().conquered_at;
        return at >= 0d && World.world.getCurWorldTime() >= at && Date.getMonthsSince(at) < Rules.pacified_months;
    }

    // 这场叛乱归这里调兵：不再另诏成员出征(见 WarScopeSystem)。刚起事、这里还没轮到排的也先不诏
    public static bool Handles(War war)
    {
        if (war?.data == null) return false;
        return war.GetOrCreate().suppression is SuppressionState state ? !state.open : MusterSystem.IsRebellion(war) && Date.getMonthsSince(war.data.created_time) < 2;
    }

    // 点了名的：驻地远在动员范围外也上阵
    public static bool Called(CorpsData corps) => corps != null && ByCorps.ContainsKey(corps.id);

    // 集结成一股的大军：不再附编到别处，别的军也不来附编(见 CorpsAttachment)
    public static bool InArmy(CorpsData corps) => corps != null && ByCorps.TryGetValue(corps.id, out Case found) && found.State.army.Contains(corps.id);

    // 一支点了名去平叛、另一支没点(或各平各的)：不附编到一起，免得把没点名的带去、把点了名的带走(见 CorpsAttachment)
    public static bool Apart(CorpsData corps, CorpsData host) =>
        ByCorps.Count > 0 && (ByCorps.TryGetValue(corps.id, out Case mine) ? mine : null) != (ByCorps.TryGetValue(host.id, out Case theirs) ? theirs : null);

    // 这支军不许去打 foe：foe 是正平着的叛军，没点到它的名；或它点了名去平叛，foe 是别家。团练、奉手令的不管
    public static bool Bars(Kingdom kingdom, CorpsData corps, Kingdom foe)
    {
        if (Cases.Count == 0 || foe?.data == null || corps.militia || CorpsDirectOrders.Has(corps)) return false;
        if (ByCorps.TryGetValue(corps.id, out Case mine)) return !mine.Rebels.Contains(foe.id);
        Kingdom realm = FrontSystem.Realm(kingdom);
        return realm?.data != null && Cases.TryGetValue((realm.id, foe.id), out Case found) && !found.State.open && !found.Called.Contains(corps.id);
    }

    // 离得远的不赶去守这座城：只有叛军在打它、没点到这支军的名；或这支军点了名去平叛，打它的是别家(都城告急照去)
    public static bool BarsDefense(CorpsData corps, City city, TileZone anchor)
    {
        if (Cases.Count == 0 || corps.militia || CorpsDirectOrders.Has(corps)) return false;
        float reach;
        if (ByCorps.TryGetValue(corps.id, out Case mine))
        {
            if (mine.Hit.Contains(city.data.id) || city == mine.Capital) return false;
            reach = mine.Local;
        }
        else if (!RebelOnly.TryGetValue(city.data.id, out reach)) return false;
        return CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), anchor) > reach;
    }

    // 分路去打：点了名的已有够多的在打这座城，这支军该另挑一座(叛军只剩一座城的不分)。
    // 各成员国各自挑城，互不知道别人去了哪儿，全挤到最近的一座，叛军的别座没人管，打下这座又丢那座
    public static bool Crowded(CorpsData corps, City city)
    {
        if (Cases.Count == 0 || !ByCorps.TryGetValue(corps.id, out Case mine) || mine.Seats.Count < 2 || !mine.Rebels.Contains(city.kingdom?.id ?? -1L)) return false;
        long id = city.data.id;
        TileZone seat = city.getTile()?.zone;
        float sent = mine.Force.Where(other => other != corps && other.task == "attack" && other.sector_city_id == id).Sum(Able);
        if (sent < 1f) return false;
        float held = mine.Bands.Where(band => band.sector_city_id == id || CorpsSystem.ZoneDistance(CorpsSystem.Zone(band), seat) <= Rules.muster_zones).Sum(band => Mathf.Max(0f, band.strength));
        return Rules.Filled(sent, held, mine.Average);
    }

    // 近处开了会战也不去(见 FrontSystem.JoinEngagements)：没点到名的、点去别处的、正在集结的，家门口的除外
    public static bool BarsBattle(Kingdom kingdom, CorpsData corps, City city, TileZone site, bool attacking)
    {
        if (Cases.Count == 0) return false;
        ByCorps.TryGetValue(corps.id, out Case mine);
        if (attacking && mine != null && Crowded(corps, city)) return true;
        bool gathering = mine != null && mine.State.rally >= 0 && !mine.State.marching && mine.State.army.Contains(corps.id);
        if (!attacking && !gathering) return BarsDefense(corps, city, site);
        if (!gathering && !Bars(kingdom, corps, city.kingdom)) return false;
        float reach = mine?.Local ?? Cases[(FrontSystem.Realm(kingdom).id, city.kingdom.id)].Local;
        return CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), site) > reach;
    }

    #endregion

    #region 每月：升级、点名

    // 月初分派之前(见 FrontSystem.BeginMonth)。pressure 各城上月受到的攻势
    public static void MonthTick(Dictionary<long, List<(Kingdom attacker, float strength)>> pressure)
    {
        Reset();
        if (World.world?.wars == null) return;
        List<War> wars = null;
        foreach (War war in World.world.wars)
            if (war?.data != null && war.isAlive() && !war.hasEnded() && MusterSystem.IsRebellion(war)) (wars ??= new List<War>()).Add(war);
        if (wars == null) return;
        using var timing = FrameProfiler.Measure("战线·平叛调兵");
        var troops = new Dictionary<Kingdom, List<Troop>>();
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
        {
            Kingdom realm = FrontSystem.Realm(kingdom);
            if (realm == null) continue;
            if (!troops.TryGetValue(realm, out List<Troop> list)) troops[realm] = list = new List<Troop>();
            list.Add(new Troop { Kingdom = kingdom, Corps = corps });
        }
        // 先起的先挑兵：一支军只点一回名，不在几处叛地之间来回跑
        foreach (War war in wars.OrderBy(war => war.data.id))
        {
            try
            {
                Step(war, troops, pressure);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} {war.data.name} 调兵出错：{exception}");
            }
        }
        if (Cases.Count == 0) return;
        foreach (KeyValuePair<long, List<(Kingdom attacker, float strength)>> pair in pressure)
        {
            if (World.world.cities.get(pair.Key) is not City city || city.data == null || city.kingdom?.data == null) continue;
            Kingdom realm = FrontSystem.Realm(city.kingdom);
            bool others = false;
            float reach = -1f;
            foreach ((Kingdom attacker, float _) in pair.Value)
            {
                if (attacker?.data == null || !FrontSystem.Hostile(city.kingdom, attacker)) continue;
                if (Cases.TryGetValue((realm.id, attacker.id), out Case found)) reach = Mathf.Max(reach, found.Local);
                else others = true;
            }
            if (reach >= 0f && !others) RebelOnly[city.data.id] = reach;
        }
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    private static void Step(War war, Dictionary<Kingdom, List<Troop>> troops, Dictionary<long, List<(Kingdom attacker, float strength)>> pressure)
    {
        var data = war.GetOrCreate();
        Kingdom loyal = FrontSystem.Realm(war.main_defender);
        List<Kingdom> rebels = war.getAttackers().Where(Alive).Distinct().ToList();
        // 早就立了国的来帮叛军打：不是地方上的乱子了
        bool foreign = rebels.Any(kingdom => kingdom != war.main_attacker && kingdom.hasCities() && kingdom.data.created_time < war.data.created_time - WorldPace.YearSeconds);
        if (!Alive(loyal) || rebels.Count == 0 || foreign || !troops.TryGetValue(loyal, out List<Troop> all))
        {
            data.suppression = null;
            return;
        }
        // 同一伙叛军跟朝廷、跟成员国各开了一场：只调一份兵，跟着先开的那场
        if (Cases.TryGetValue((loyal.id, rebels[0].id), out Case same) && rebels.All(rebel => same.Rebels.Contains(rebel.id)))
        {
            data.suppression = same.State;
            return;
        }
        // 叛地：叛军的城、正被叛军打的城
        var goals = new List<TileZone>();
        var hits = new HashSet<long>();
        int cities = 0;
        foreach (Kingdom rebel in rebels)
            foreach (City city in rebel.cities ?? Enumerable.Empty<City>())
                if (Alive(city) && city.getTile()?.zone is TileZone zone)
                {
                    goals.Add(zone);
                    cities++;
                }
        foreach (KeyValuePair<long, List<(Kingdom attacker, float strength)>> pair in pressure)
            if (pair.Value.Any(entry => rebels.Contains(entry.attacker)) && World.world.cities.get(pair.Key) is City city && Alive(city) &&
                FrontSystem.Realm(city.kingdom) == loyal && city.getTile()?.zone is TileZone hit)
            {
                goals.Add(hit);
                hits.Add(pair.Key);
            }
        List<Troop> loyals = all.Where(troop => !rebels.Contains(troop.Kingdom) && rebels.Any(rebel => FrontSystem.Hostile(troop.Kingdom, rebel))).ToList();
        // 正规军里陆路去得了的、去不了(隔着海)的；去得了的里眼下腾得出手的
        List<Troop> placed = goals.Count == 0 ? new List<Troop>() : loyals.Where(troop => !troop.Corps.militia && troop.Corps.strength >= 1f).Select(troop => Near(troop, goals)).ToList();
        List<Troop> land = placed.Where(troop => troop.Goal != null).ToList();
        List<Troop> free = land.Where(troop => Fit(troop, rebels, pressure)).ToList();
        // 陆路谁也走不到：不归这里管
        if (land.Count == 0)
        {
            data.suppression = null;
            return;
        }
        double now = World.world.getCurWorldTime();
        SuppressionRules rules = Rules;
        SuppressionState state = data.suppression;
        bool fresh = state == null;
        if (fresh) data.suppression = state = new SuppressionState { since = now, cities = cities };
        if (state.since < 0d || state.since > now) state.since = now;
        // 朝廷还在仓促应战(见 MusterSystem)：不算打了几个月
        if (MusterSystem.Mustering(loyal, rebels[0])) state.since = now;
        bool reinforce = Unlocked(loyal, Reinforce);
        List<Kingdom> realm = loyals.Select(troop => troop.Kingdom).Append(loyal).Distinct().ToList();
        (float local, float neighbour) = rules.Reach(Spread(loyal, realm));
        bool Neighbour(Troop troop) => troop.Distance <= neighbour && (reinforce || troop.Kingdom == war.main_defender || troop.Distance <= local);
        float men = rebels.Sum(rebel => CorpsSystem.Of(rebel).Sum(corps => Mathf.Max(0f, corps.strength)));
        float near = free.Where(troop => troop.Distance <= local).Sum(troop => troop.Corps.strength);
        float far = free.Where(Neighbour).Sum(troop => troop.Corps.strength);
        int realmCities = realm.Sum(kingdom => kingdom.cities?.Count ?? 0);
        bool grown = rules.Grown(men, loyals.Sum(troop => Mathf.Max(0f, troop.Corps.strength)), near, cities, realmCities, CapitalPressed(loyal, rebels, local),
            state.stage == SuppressionRules.Central ? Date.getMonthsSince(state.since) : 0);
        int stage = rules.Next(state.stage, Date.getMonthsSince(state.since), near, far, men, cities > state.cities, grown);
        // 截断京师粮路的：不等一级级往上调，直接发中央大军打通(见 GrainRoute)
        bool grain = stage < SuppressionRules.Central && rebels.Any(rebel => GrainRoute.Cuts(loyal, rebel));
        if (grain) stage = SuppressionRules.Central;
        string name = rebels[0].GetKingdomName();
        if (fresh && stage == SuppressionRules.Local) FrontSystem.Log(loyal, string.Format(LM.Get("corps_log_suppress_local"), name));
        if (stage != state.stage)
        {
            LogService.LogInfo($"{Tag} {loyal.GetKingdomName()} 平 {name}：{state.stage} → {stage}(叛军{men:0}人{cities}城，附近{near:0}、邻近{far:0}人)");
            state.stage = stage;
            state.since = now;
            state.cities = cities;
            if (stage == SuppressionRules.Neighbour) FrontSystem.Log(loyal, string.Format(LM.Get("corps_log_suppress_neighbour"), name));
            if (grain) FrontSystem.Log(loyal, string.Format(LM.Get("corps_log_suppress_grain"), name));
            if (stage == SuppressionRules.Major) FrontSystem.Log(loyal, string.Format(LM.Get("corps_log_suppress_major"), name));
        }
        // 散了、换了主的除名
        var standing = new Dictionary<long, Troop>();
        foreach (Troop troop in loyals)
            if (troop.Corps.strength >= 1f) standing[troop.Corps.id] = troop;
        state.called.RemoveAll(id => !standing.ContainsKey(id) || ByCorps.ContainsKey(id) || Elsewhere(standing[id], rebels, pressure));
        state.army.RemoveAll(id => !standing.ContainsKey(id) || ByCorps.ContainsKey(id));
        float need = rules.Need(men, cities, land.Average(troop => troop.Corps.strength), stage);
        // 附近、邻近：由近及远，凑够为止
        float have = state.called.Sum(id => Able(standing[id].Corps));
        foreach (Troop troop in free.Where(troop => stage == SuppressionRules.Local ? troop.Distance <= local : Neighbour(troop))
                     .OrderBy(troop => troop.Distance).ThenBy(troop => troop.Corps.id))
        {
            if (have >= need) break;
            if (Taken(state, troop.Corps) || !Reachable(troop)) continue;
            state.called.Add(troop.Corps.id);
            have += troop.Corps.strength;
        }
        if (stage >= SuppressionRules.Central) Raise(war, state, loyal, name, free, standing, need, stage);
        state.open = stage >= SuppressionRules.Central && placed.Count > land.Count && land.Sum(troop => troop.Corps.strength) < need;
        var found = new Case { State = state, Called = new HashSet<long>(state.called), Local = local, Hit = hits, Rebels = new HashSet<long>(rebels.Select(rebel => rebel.id)), Capital = loyal.capital,
            Force = state.called.Concat(state.army).Where(standing.ContainsKey).Select(id => standing[id].Corps).ToList(), Bands = rebels.SelectMany(CorpsSystem.Of).ToList(),
            Seats = rebels.SelectMany(rebel => rebel.cities ?? Enumerable.Empty<City>()).Where(Alive).ToList(), Average = land.Average(troop => troop.Corps.strength) };
        if (state.rally < 0 || state.marching) found.Called.UnionWith(state.army);
        foreach (Kingdom rebel in rebels) Cases[(loyal.id, rebel.id)] = found;
        foreach (long id in state.called.Concat(state.army)) ByCorps[id] = found;
    }

    private static bool Taken(SuppressionState state, CorpsData corps) =>
        ByCorps.ContainsKey(corps.id) || state.called.Contains(corps.id) || state.army.Contains(corps.id);

    // 能点名的：在营的正规军。团练守土、边镇常驻、奉手令的、不奉诏的、正在打别家的都不点
    private static bool Fit(Troop troop, List<Kingdom> rebels, Dictionary<long, List<(Kingdom attacker, float strength)>> pressure) =>
        troop.Corps is var corps && Able(corps) >= 1f && !corps.militia && !corps.vanguard && corps.parent_id < 0 && !corps.embarked && corps.pocket_months <= 0 &&
        !BorderPostSystem.Posted(corps) && !PalaceArmySystem.Refuses(corps) && !CorpsDirectOrders.Has(corps) && !Elsewhere(troop, rebels, pressure);

    // 眼下上得了阵的兵力：打残了在休整的不算，免得名单上人够、实际没人去打
    private static float Able(CorpsData corps) => corps.task == "retreat" || corps.org < FrontSystem.ReadyOrg ? 0f : corps.strength;

    // 正在打别家(刚打下来、已归朝廷的城不算，不然打下一座就把人全换一遍)，或守着别家正在打的城
    private static bool Elsewhere(Troop troop, List<Kingdom> rebels, Dictionary<long, List<(Kingdom attacker, float strength)>> pressure)
    {
        CorpsData corps = troop.Corps;
        if (corps.task is not ("attack" or "defend") || World.world.cities.get(corps.sector_city_id) is not City city || !Alive(city)) return false;
        if (corps.task == "attack") return !rebels.Contains(city.kingdom) && FrontSystem.Hostile(troop.Kingdom, city.kingdom);
        return pressure.TryGetValue(city.data.id, out var entries) && entries.Any(entry => !rebels.Contains(entry.attacker) && FrontSystem.Hostile(city.kingdom, entry.attacker));
    }

    // 离哪处叛地最近；不在同一片陆地、军制不许走那么远的没有去处(Goal 为空)
    private static Troop Near(Troop troop, List<TileZone> goals)
    {
        TileZone at = CorpsSystem.Zone(troop.Corps);
        troop.Goal = null;
        troop.Distance = float.MaxValue;
        if (at == null) return troop;
        foreach (TileZone goal in goals)
        {
            float distance = CorpsSystem.ZoneDistance(at, goal);
            if (distance < troop.Distance && CorpsSystem.SameLand(at, goal)) (troop.Distance, troop.Goal) = (distance, goal);
        }
        if (troop.Goal?.city is City city && Alive(city) && !FormationSystem.WithinReach(troop.Corps, city)) troop.Goal = null;
        return troop;
    }

    private static bool Reachable(Troop troop) => FrontSystem.Walkable(troop.Kingdom, troop.Corps, troop.Goal);

    // 各城离都城平均多少地块
    private static float Spread(Kingdom loyal, List<Kingdom> realm)
    {
        TileZone seat = loyal.capital?.getTile()?.zone;
        float total = 0f;
        int count = 0;
        foreach (Kingdom kingdom in realm)
            foreach (City city in kingdom.cities ?? Enumerable.Empty<City>())
                if (seat != null && Alive(city) && city.getTile()?.zone is TileZone zone)
                {
                    total += CorpsSystem.ZoneDistance(seat, zone);
                    count++;
                }
        return count == 0 ? 0f : total / count;
    }

    // 都城告急：有地块被叛军占着，或叛军正在打都城
    private static bool CapitalPressed(Kingdom loyal, List<Kingdom> rebels, float local)
    {
        City capital = loyal.capital;
        if (!Alive(capital)) return false;
        Dictionary<long, List<int>> occupied = capital.GetOrCreate().OccupiedStatus;
        if (occupied != null && rebels.Any(rebel => occupied.TryGetValue(rebel.id, out List<int> zones) && zones?.Count > 0)) return true;
        TileZone seat = capital.getTile()?.zone;
        return seat != null && rebels.Any(rebel => CorpsSystem.Of(rebel).Any(corps => corps.task == "attack" && corps.sector_city_id == capital.data.id &&
            corps.strength >= Rules.least && CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), seat) <= local));
    }

    #endregion

    #region 大军：征召、集结、开拔

    private static void Raise(War war, SuppressionState state, Kingdom loyal, string name, List<Troop> free, Dictionary<long, Troop> standing, float need, int stage)
    {
        SuppressionRules rules = Rules;
        // 大军散了的从头征召、集结
        if (state.army.Count == 0) (state.rally, state.rally_since, state.lead, state.marching) = (-1, -1d, -1L, false);
        float have = state.army.Sum(id => Able(standing[id].Corps));
        // 中央的野战军：兵多的先上，留一支看家
        List<Troop> centre = free.Where(troop => troop.Kingdom == loyal && !FormationSystem.LocalCommand(troop.Corps) && !Taken(state, troop.Corps))
            .OrderBy(troop => FormationSystem.AttackRank(troop.Corps)).ThenByDescending(troop => troop.Corps.strength).ThenBy(troop => troop.Corps.id).ToList();
        int stay = stage >= SuppressionRules.Major || standing.Values.Any(troop => troop.Kingdom == loyal && !Taken(state, troop.Corps) && centre.All(entry => entry.Corps != troop.Corps)) ? 0 : 1;
        Pick(centre.Take(Math.Max(0, centre.Count - stay)));
        if (stage >= SuppressionRules.Major && Unlocked(loyal, Relief)) have += CallPosts(state, loyal, name, standing);
        // 中央军连同先到的还不够(中央常常只有看家的一支)：各成员国由近及远再抽
        if (stage >= SuppressionRules.Major || have + state.called.Sum(id => Able(standing[id].Corps)) < need)
            Pick(free.Where(troop => troop.Kingdom != loyal && !FormationSystem.LocalCommand(troop.Corps) && !Taken(state, troop.Corps)).OrderBy(troop => troop.Distance).ThenBy(troop => troop.Corps.id));
        void Pick(IEnumerable<Troop> pool)
        {
            foreach (Troop troop in pool)
            {
                if (have >= need) return;
                if (!Reachable(troop)) continue;
                state.army.Add(troop.Corps.id);
                have += troop.Corps.strength;
            }
        }
        if (state.army.Count == 0 || state.marching) return;
        double now = World.world.getCurWorldTime();
        if (state.rally_since < 0d)
        {
            state.rally_since = now;
            // 没有这套制度：各走各的
            if (!Unlocked(loyal, Army))
            {
                state.marching = true;
                return;
            }
            Troop lead = standing[state.army[0]];
            TileZone seat = loyal.capital?.getTile()?.zone;
            state.rally = (seat != null && CorpsSystem.SameLand(seat, lead.Goal) && FrontSystem.Walkable(loyal, lead.Corps, seat) ? seat : CorpsSystem.Zone(lead.Corps)).id;
            if (state.army.Count > 1) FrontSystem.Log(loyal, string.Format(LM.Get("corps_log_suppress_muster"), CorpsSystem.ZoneById(state.rally)?.city?.GetCityName() ?? loyal.GetKingdomName(), name));
        }
        TileZone rally = CorpsSystem.ZoneById(state.rally);
        float arrived = state.army.Select(id => standing[id].Corps).Where(corps => CorpsSystem.ZoneDistance(CorpsSystem.Zone(corps), rally) <= rules.muster_zones).Sum(corps => corps.strength);
        if (rally != null && !rules.Departs(state.army.Count, arrived, state.army.Sum(id => standing[id].Corps.strength), Date.getMonthsSince(state.rally_since))) return;
        state.marching = true;
        FrontSystem.Log(loyal, string.Format(LM.Get("corps_log_suppress_march"), Mathf.RoundToInt(have), name));
        LogService.LogInfo($"{Tag} {loyal.GetKingdomName()} 大军开拔讨 {name}：{state.army.Count}支{have:0}人，已到{arrived:0}人，集结{Date.getMonthsSince(state.rally_since)}个月");
    }

    // 从几个边镇各分出一部分人马，返回抽来多少人。镇城正受攻、统领跋扈的抽不动
    private static float CallPosts(SuppressionState state, Kingdom loyal, string name, Dictionary<long, Troop> standing)
    {
        SuppressionRules rules = Rules;
        float sent = 0f;
        int posts = 0;
        TileZone seat = loyal.capital?.getTile()?.zone;
        foreach (Troop post in standing.Values.Where(troop => BorderPostSystem.Posted(troop.Corps) && !BorderPostSystem.Refuses(troop.Corps) && troop.Corps.task == "reserve" &&
                                                              !state.relieved.Contains(troop.Corps.id) && !CorpsDirectOrders.Has(troop.Corps))
                     .OrderByDescending(troop => troop.Corps.strength).ThenBy(troop => troop.Corps.id).ToList())
        {
            if (state.relieved.Count >= rules.relief_most) break;
            float part = rules.Relief(post.Corps.strength);
            if (part < 1f || seat != null && !CorpsSystem.SameLand(CorpsSystem.Zone(post.Corps), seat)) continue;
            if (CorpsSystem.Detach(post.Kingdom, post.Corps, part) is not CorpsData detached) continue;
            detached.task = "march";
            detached.relief = true;
            state.relieved.Add(post.Corps.id);
            state.army.Add(detached.id);
            standing[detached.id] = new Troop { Kingdom = post.Kingdom, Corps = detached };
            sent += detached.strength;
            posts++;
        }
        if (posts == 0) return 0f;
        FrontSystem.Log(loyal, string.Format(LM.Get("corps_log_suppress_relief"), posts, Mathf.RoundToInt(sent)));
        LogService.LogInfo($"{Tag} {loyal.GetKingdomName()} 抽{posts}处边镇{sent:0}人入援，讨 {name}");
        return sent;
    }

    // 还在集结的开往集结地，不参加这个月的分派(也不当闲军派去别处)；边镇来入援的用不着了就回本镇。返回剩下的
    public static List<CorpsData> Rally(List<CorpsData> list)
    {
        if (ByCorps.Count == 0 && !list.Any(corps => corps.relief)) return list;
        List<CorpsData> rest = null;
        for (int i = 0; i < list.Count; i++)
        {
            CorpsData corps = list[i];
            bool gathering = corps.task != "retreat" && corps.org > FrontSystem.RetreatOrg && corps.pocket_months <= 0 &&
                             ByCorps.TryGetValue(corps.id, out Case found) && !found.State.marching && found.State.rally >= 0 && found.State.army.Contains(corps.id);
            CorpsData post = !gathering && corps.relief && corps.parent_id >= 0 && !Called(corps) && corps.task != "retreat" && !corps.embarked && corps.pocket_months <= 0
                ? list.FirstOrDefault(other => other.id == corps.parent_id) : null;
            if (!gathering && post == null)
            {
                rest?.Add(corps);
                continue;
            }
            rest ??= list.GetRange(0, i);
            if (post != null)
            {
                corps.task = "reserve";
                corps.sector_city_id = -1L;
                corps.target_zone_id = post.zone_id;
                continue;
            }
            corps.task = "march";
            corps.sector_city_id = -1L;
            corps.entrench = 0f;
            corps.target_zone_id = ByCorps[corps.id].State.rally;
        }
        return rest ?? list;
    }

    // 开拔了的并成一股：都附编到领头的一支(见 CorpsAttachment.Plan)，由它一支寻路、分派
    public static void Bind(Func<long, CorpsData> find)
    {
        foreach (Case found in Cases.Values.Distinct())
        {
            SuppressionState state = found.State;
            if (!state.marching || state.rally < 0 || state.army.Count == 0) continue;
            List<CorpsData> group = state.army.Select(find).Where(corps => corps != null && corps.strength >= 1f).ToList();
            bool Leads(CorpsData corps) => corps.task != "retreat" && corps.org > FrontSystem.RetreatOrg && !corps.embarked && corps.pocket_months <= 0 && corps.parent_id < 0;
            CorpsData lead = group.FirstOrDefault(corps => corps.id == state.lead && Leads(corps)) ??
                             group.Where(Leads).OrderByDescending(corps => corps.strength).ThenBy(corps => corps.id).FirstOrDefault();
            state.lead = lead?.id ?? -1L;
            foreach (CorpsData corps in group)
                corps.attached_to = lead != null && corps != lead && !corps.embarked && corps.pocket_months <= 0 && !FrontSystem.InEngagement(corps) &&
                                    CorpsSystem.SameLand(CorpsSystem.Zone(corps), CorpsSystem.Zone(lead)) ? lead.id : -1L;
        }
    }

    #endregion
}
