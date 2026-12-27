using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 就近出兵与远征(用户 2026-12-23 "为什么还是会有这么远的移动"：奉诏的军不看远近，全帝国的军各自横穿整张图去打一座县城；
// "就算有也不应该先集结成一个大的军团再一起过去吗")。数值在根目录 ExpeditionRules.json。
//   · 每月按(帝国核心，敌方核心)把战线分成几路(相距不远的几座城算一路)，近处的军照常自己上；
//   · 一路的兵不到守军的几倍才往远处点名，由近到远，够数就停；凑不够每月往外扩一圈，先点到的在会合地等着。都城告急、举国总动员不限远近；
//   · 点到的先到离前线最近的一支的驻地会合(渡海的在港口)，到齐七成开拔，附编成一股走，到了前线再各自分派；
//   · 没点到名的远军不许去(见 Bars)，远处的军也不往已经够数的城上加(见 Surplus)。
// 叛乱归 SuppressionSystem 管；同一帝国里的内战、起义军、只在外头劫掠的、团练、奉手令的不受这里限制。
public static class ExpeditionSystem
{
    private const string Tag = "[EmpireCraft][远征]";

    // 一路：中心是哪座城
    private sealed class Theatre
    {
        public City City;
        public TileZone Zone;
        public Kingdom Foe;
        public bool Pressed;
        public float Held, Close, Coming;
        // 兵还没凑够、远处还有人可叫
        public bool Lacking;
    }

    private sealed class Realm
    {
        public Kingdom Core;
        public float Near;
        public readonly HashSet<long> Foes = new();
        public readonly List<Theatre> Theatres = new();
        public readonly List<(Kingdom kingdom, CorpsData corps)> Troops = new();
        public int Months;
    }

    private static readonly Dictionary<long, Realm> Realms = new();
    private static readonly Dictionary<long, ExpeditionArmy> ByCorps = new();
    // (帝国核心, 城) → 各支正去打它的军
    private static readonly Dictionary<(long, long), List<CorpsData>> Sent = new();

    private static ExpeditionRules Rules => ExpeditionRules.Config;

    public static void Reset()
    {
        Realms.Clear();
        ByCorps.Clear();
        Sent.Clear();
    }

    #region 读

    // 点了名的：驻地远在动员范围外也上阵
    public static bool Called(CorpsData corps) => corps != null && ByCorps.ContainsKey(corps.id);

    // 编在一股里的：不附编到别处，别的军也不来附编(渡海的各走各的，不算)
    public static bool InArmy(CorpsData corps) => corps != null && ByCorps.TryGetValue(corps.id, out ExpeditionArmy army) && !(army.sea && army.marching);

    // 点了名、大军还没开拔；编在一股大军里正往前走(见 FrontSystem.PoseOf)
    public static bool Gathering(CorpsData corps) => corps != null && ByCorps.TryGetValue(corps.id, out ExpeditionArmy army) && !army.marching;
    public static bool Marching(CorpsData corps) => corps != null && ByCorps.TryGetValue(corps.id, out ExpeditionArmy army) && army.marching && !army.sea && army.army.Count > 1;

    // 这一国有没有点了名的军(见 WarScopeSystem：诏令只下给真要出兵的成员)
    public static bool Summons(Kingdom kingdom) => ByCorps.Count > 0 && CorpsSystem.Of(kingdom).Any(Called);

    private static Realm Of(Kingdom kingdom) =>
        Realms.Count > 0 && FrontSystem.Realm(kingdom) is Kingdom core && Realms.TryGetValue(core.id, out Realm realm) ? realm : null;

    private static bool Exempt(Kingdom kingdom, CorpsData corps) =>
        corps.militia || corps.embarked || CorpsDirectOrders.Has(corps) || SuppressionSystem.Called(corps) || CorpsSystem.Insurgent(kingdom) || NomadRaidSystem.OnlyRaiding(kingdom);

    // 离这块地多远：驻地与眼下所在取近的
    private static float Distance(CorpsData corps, TileZone zone)
    {
        float distance = CorpsSystem.Zone(corps) is TileZone at ? CorpsSystem.ZoneDistance(at, zone) : float.MaxValue;
        return CorpsSystem.Home(corps)?.getTile()?.zone is TileZone home ? Mathf.Min(distance, CorpsSystem.ZoneDistance(home, zone)) : distance;
    }

    // 不许去这座城(打它或守它)：太远、又没点到名；点了名的只去点名的那一路，会合齐了才去
    public static bool Bars(Kingdom kingdom, CorpsData corps, City city)
    {
        if (city?.kingdom?.data == null || Of(kingdom) is not Realm realm || city.getTile()?.zone is not TileZone zone || Exempt(kingdom, corps)) return false;
        // 打的是这里不管的仗(叛乱、内战)
        if (FrontSystem.Hostile(kingdom, city.kingdom) && !realm.Foes.Contains(FrontSystem.Realm(city.kingdom).id)) return false;
        if (ByCorps.TryGetValue(corps.id, out ExpeditionArmy army))
            return !army.marching || World.world.cities.get(army.target)?.getTile()?.zone is not TileZone goal || CorpsSystem.ZoneDistance(goal, zone) > realm.Near;
        // 相距不远的几座城算一路(见 Divide)：对这一路算近处的军，这一路里哪座城都去得。以前只比到这座城的远近，挨着的两座敌城，
        // 军离近的那座算近处、不会被点名，要打稍远的那座又嫌太远，全军闲着，剩一座没几个兵的城几年打不下来
        return Distance(corps, zone) > realm.Near &&
               !realm.Theatres.Any(theatre => CorpsSystem.ZoneDistance(theatre.Zone, zone) <= realm.Near && Distance(corps, theatre.Zone) <= realm.Near);
    }

    // 就在哪一路的近处：不看动员范围也上阵(远征军到了前线解散以后靠这条留在前线)
    public static bool AtFront(Kingdom kingdom, CorpsData corps) =>
        Of(kingdom) is Realm realm && !Exempt(kingdom, corps) && CorpsSystem.Zone(corps) is TileZone at &&
        realm.Theatres.Any(theatre => CorpsSystem.ZoneDistance(at, theatre.Zone) <= realm.Near);

    // 远处的军不往已经够数的城上加。各成员国各自挑城，互不知道别家去了多少，得合着算。defense 这座城的守势
    public static bool Surplus(Kingdom kingdom, CorpsData corps, City city, float defense)
    {
        if (Of(kingdom) is not Realm realm || Called(corps) || Exempt(kingdom, corps) || !Sent.TryGetValue((realm.Core.id, city.data.id), out List<CorpsData> list)) return false;
        if (CorpsSystem.Zone(corps) is not TileZone at || city.getTile()?.zone is not TileZone zone || CorpsSystem.ZoneDistance(at, zone) <= Rules.far_zones) return false;
        return Rules.Filled(list.Where(other => other != corps).Sum(other => other.strength), defense);
    }

    // 开拔了、眼下没分到仗的：接着往前线走(渡海的在港口等船)。没有为空
    public static TileZone Goal(CorpsData corps)
    {
        if (corps == null || !ByCorps.TryGetValue(corps.id, out ExpeditionArmy army) || !army.marching) return null;
        return army.sea ? CorpsSystem.ZoneById(army.rally) : World.world.cities.get(army.target)?.getTile()?.zone;
    }

    // 还在会合的开往会合地，不参加这个月的分派；返回剩下的
    public static List<CorpsData> Rally(List<CorpsData> list)
    {
        if (ByCorps.Count == 0) return list;
        bool Gathers(CorpsData corps) => ByCorps.TryGetValue(corps.id, out ExpeditionArmy army) && !army.marching && corps.task != "retreat" &&
                                         corps.org > FrontSystem.RetreatOrg && corps.pocket_months <= 0;
        if (!list.Any(Gathers)) return list;
        foreach (CorpsData corps in list.Where(Gathers))
        {
            corps.task = "march";
            corps.sector_city_id = -1L;
            corps.entrench = 0f;
            corps.target_zone_id = ByCorps[corps.id].rally;
        }
        return list.Where(corps => !Gathers(corps)).ToList();
    }

    // 开拔了的合成一股(见 CorpsAttachment.Plan)
    public static void Bind(Func<long, CorpsData> find)
    {
        foreach (ExpeditionArmy army in ByCorps.Values.Distinct())
            if (army.marching && !army.sea) army.lead = CorpsAttachment.Merge(army.army.Select(find).Where(corps => corps != null && corps.strength >= 1f).ToList(), army.lead);
    }

    #endregion

    #region 每月：分路、点名、会合、开拔

    // 月初分派之前，在平叛点名之后(见 FrontSystem.BeginMonth)。pressure 各城上月受到的攻势
    public static void MonthTick(Dictionary<long, List<(Kingdom attacker, float strength)>> pressure)
    {
        Reset();
        if (World.world?.wars == null) return;
        using var timing = FrameProfiler.Measure("战线·就近出兵");
        foreach (War war in World.world.wars)
        {
            if (war?.data == null || !war.isAlive() || war.hasEnded() || SuppressionSystem.Handles(war)) continue;
            Kingdom a = FrontSystem.Realm(war.main_attacker), b = FrontSystem.Realm(war.main_defender);
            if (!Alive(a) || !Alive(b)) continue;
            foreach (Kingdom left in war.getAttackers().Where(Alive).Select(FrontSystem.Realm).Append(a).Distinct().ToList())
                foreach (Kingdom right in war.getDefenders().Where(Alive).Select(FrontSystem.Realm).Append(b).Distinct().ToList())
                {
                    if (left == right) continue;
                    Enter(left, right, war);
                    Enter(right, left, war);
                }
        }
        var troops = new Dictionary<long, List<(Kingdom kingdom, CorpsData corps)>>();
        foreach ((Kingdom kingdom, CorpsData corps) in CorpsSystem.All())
        {
            if (FrontSystem.Realm(kingdom) is not Kingdom core) continue;
            if (Realms.TryGetValue(core.id, out Realm realm)) realm.Troops.Add((kingdom, corps));
            if (corps.task != "attack" || corps.sector_city_id < 0 || corps.strength < 1f) continue;
            if (!Sent.TryGetValue((core.id, corps.sector_city_id), out List<CorpsData> list)) Sent[(core.id, corps.sector_city_id)] = list = new List<CorpsData>();
            list.Add(corps);
        }
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom?.data != null && !Realms.ContainsKey(kingdom.id) && kingdom.GetOrCreate().expeditions is { Count: > 0 }) kingdom.GetOrCreate().expeditions = null;
        foreach (Realm realm in Realms.Values.OrderBy(realm => realm.Core.id).ToList())
        {
            try
            {
                realm.Near = Rules.Near(Spread(realm));
                Divide(realm, pressure);
                Step(realm);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} {realm.Core.GetKingdomName()} 点兵出错：{exception}");
            }
        }
    }

    private static void Enter(Kingdom core, Kingdom foe, War war)
    {
        if (!Realms.TryGetValue(core.id, out Realm realm)) Realms[core.id] = realm = new Realm { Core = core };
        realm.Foes.Add(foe.id);
        realm.Months = Math.Max(realm.Months, Date.getMonthsSince(war.data.created_time));
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    private static IEnumerable<Kingdom> Members(Kingdom core) =>
        core.GetEmpire() is Empire empire && empire.CoreKingdom == core && empire.kingdoms_list != null ? empire.kingdoms_list.Where(Alive).Append(core).Distinct() : new[] { core };

    private static IEnumerable<City> Cities(Kingdom core) => Members(core).SelectMany(kingdom => kingdom.cities ?? Enumerable.Empty<City>()).Where(Alive);

    // 各城离都城平均多少地块
    private static float Spread(Realm realm)
    {
        TileZone seat = realm.Core.capital?.getTile()?.zone;
        return seat == null ? 0f : Cities(realm.Core).Select(city => city.getTile()?.zone).Where(zone => zone != null).Select(zone => CorpsSystem.ZoneDistance(seat, zone)).DefaultIfEmpty(0f).Average();
    }

    // 分路：挨着自家的敌城、正被打的自家城；一处也不挨着的敌方取离都城最近的一座。相距不远的并成一路，正被打的、敌军多的作中心
    private static void Divide(Realm realm, Dictionary<long, List<(Kingdom attacker, float strength)>> pressure)
    {
        var spots = new List<Theatre>();
        foreach (long id in realm.Foes)
        {
            Kingdom foe = World.world.kingdoms.get(id);
            if (!Alive(foe)) continue;
            List<City> hostile = Cities(foe).Where(city => city.getTile()?.zone != null && FrontSystem.Hostile(realm.Core, city.kingdom)).ToList();
            List<City> facing = hostile.Where(city => city.neighbours_cities != null && city.neighbours_cities.Any(other => Alive(other) && FrontSystem.Realm(other.kingdom) == realm.Core)).ToList();
            if (facing.Count == 0 && realm.Core.capital?.getTile()?.zone is TileZone seat)
                facing = hostile.OrderBy(city => CorpsSystem.ZoneDistance(city.getTile().zone, seat)).Take(1).ToList();
            List<(TileZone zone, float strength)> enemies = Members(foe).Where(member => FrontSystem.Hostile(realm.Core, member)).SelectMany(CorpsSystem.Of)
                .Where(corps => corps.strength >= 1f && CorpsSystem.Zone(corps) != null).Select(corps => (CorpsSystem.Zone(corps), corps.strength)).ToList();
            void Add(City city, bool pressed) => spots.Add(new Theatre { City = city, Zone = city.getTile().zone, Foe = foe, Pressed = pressed,
                Held = enemies.Where(enemy => CorpsSystem.ZoneDistance(enemy.zone, city.getTile().zone) <= realm.Near).Sum(enemy => enemy.strength) });
            foreach (City city in facing) Add(city, false);
            foreach (KeyValuePair<long, List<(Kingdom attacker, float strength)>> pair in pressure)
                if (World.world.cities.get(pair.Key) is City own && Alive(own) && own.getTile()?.zone != null && FrontSystem.Realm(own.kingdom) == realm.Core &&
                    pair.Value.Any(entry => Alive(entry.attacker) && FrontSystem.Realm(entry.attacker) == foe && entry.strength >= 1f)) Add(own, true);
        }
        foreach (Theatre spot in spots.OrderByDescending(spot => spot.Pressed).ThenByDescending(spot => spot.Held).ThenBy(spot => spot.City.data.id))
            if (!realm.Theatres.Any(theatre => theatre.Foe == spot.Foe && CorpsSystem.ZoneDistance(theatre.Zone, spot.Zone) <= realm.Near)) realm.Theatres.Add(spot);
    }

    // 都城告急：有地块被敌方占着，或正被打
    private static bool Urgent(Realm realm)
    {
        if (WarScopeSystem.Level(realm.Core) >= WarScopeSystem.Total) return true;
        City capital = realm.Core.capital;
        return Alive(capital) && (realm.Theatres.Any(theatre => theatre.Pressed && theatre.City == capital) ||
                                  capital.GetOrCreate().OccupiedStatus is Dictionary<long, List<int>> occupied && occupied.Any(pair => pair.Value?.Count > 0));
    }

    private static float Able(CorpsData corps) => corps.task == "retreat" || corps.org < FrontSystem.ReadyOrg ? 0f : corps.strength;

    // 能点名的：在营的正规军。团练守土、边镇常驻、地方军不出远门、奉手令的、不奉诏的、正在打仗的都不点；不听调遣的成员只管自家
    private static bool Fit(Realm realm, Kingdom kingdom, CorpsData corps, HashSet<long> distant) =>
        Able(corps) >= 1f && !Exempt(kingdom, corps) && !corps.vanguard && !corps.relief && corps.parent_id < 0 && (corps.order_id < 0 || CorpsSystem.IsBanner(corps)) &&
        corps.task != CorpsSystem.Homeward && corps.pocket_months <= 0 &&
        corps.task is not ("attack" or "defend") && !ByCorps.ContainsKey(corps.id) && !FormationSystem.LocalCommand(corps) && !BorderPostSystem.Posted(corps) &&
        !PalaceArmySystem.Refuses(corps) && !FrontSystem.InEngagement(corps) &&
        (kingdom == realm.Core || !kingdom.IsFactionRebelling() && !kingdom.IsLocalRebelling() && EmpirePeacePatch.Obeys(realm.Core.GetEmpire(), kingdom) &&
            !CommandAreaSystem.Refuses(kingdom) && !distant.Contains(kingdom.id));

    private static void Step(Realm realm)
    {
        ExpeditionRules rules = Rules;
        var data = realm.Core.GetOrCreate();
        double now = World.world.getCurWorldTime();
        var standing = new Dictionary<long, (Kingdom kingdom, CorpsData corps)>();
        foreach ((Kingdom kingdom, CorpsData corps) in realm.Troops)
            if (corps.strength >= 1f) standing[corps.id] = (kingdom, corps);
        bool urgent = Urgent(realm);
        List<ExpeditionArmy> armies = data.expeditions ??= new List<ExpeditionArmy>();
        foreach (ExpeditionArmy army in armies.ToList())
        {
            army.army.RemoveAll(id => !standing.TryGetValue(id, out var troop) || troop.corps.task == CorpsSystem.Homeward || ByCorps.ContainsKey(id) || CorpsDirectOrders.Has(troop.corps) || SuppressionSystem.Called(troop.corps) ||
                                      !army.marching && FrontSystem.InEngagement(troop.corps));
            Keep(realm, army, standing, now);
            if (army.army.Count == 0) armies.Remove(army);
            else foreach (long id in army.army) ByCorps[id] = army;
        }
        Dictionary<long, float> nearest = standing.Values.ToDictionary(troop => troop.corps.id,
            troop => realm.Theatres.Select(theatre => Distance(troop.corps, theatre.Zone)).DefaultIfEmpty(float.MaxValue).Min());
        HashSet<long> distant = realm.Core.GetEmpire() is Empire empire ? EmirateSystem.DistantProvinces(empire) ?? new HashSet<long>() : new HashSet<long>();
        List<(Kingdom kingdom, CorpsData corps)> free = standing.Values.Where(troop => nearest[troop.corps.id] > realm.Near && Fit(realm, troop.kingdom, troop.corps, distant)).ToList();
        // 中央留一支看家(只有一支的除外)
        if (!urgent && realm.Troops.Count(troop => troop.kingdom == realm.Core && !troop.corps.militia && troop.corps.strength >= 1f && !ByCorps.ContainsKey(troop.corps.id)) >= 2 &&
            free.Count(troop => troop.kingdom == realm.Core) == realm.Troops.Count(troop => troop.kingdom == realm.Core && !troop.corps.militia && troop.corps.strength >= 1f && !ByCorps.ContainsKey(troop.corps.id)))
        {
            CorpsData guard = free.Where(troop => troop.kingdom == realm.Core).OrderBy(troop => realm.Core.capital?.getTile()?.zone is TileZone seat ? Distance(troop.corps, seat) : 0f).ThenBy(troop => troop.corps.id).First().corps;
            free.RemoveAll(troop => troop.corps == guard);
        }
        foreach (Theatre theatre in realm.Theatres)
        {
            foreach (var troop in standing.Values)
                if (!troop.corps.militia && !ByCorps.ContainsKey(troop.corps.id) && Distance(troop.corps, theatre.Zone) <= realm.Near) theatre.Close += Able(troop.corps);
            foreach (ExpeditionArmy army in armies)
                if (World.world.cities.get(army.target)?.getTile()?.zone is TileZone goal && CorpsSystem.ZoneDistance(goal, theatre.Zone) <= realm.Near)
                    theatre.Coming += army.army.Sum(id => standing[id].corps.strength);
            float gap = rules.Gap(theatre.Held, theatre.Close, theatre.Coming);
            if (gap < 1f || free.Count == 0) continue;
            List<(Kingdom kingdom, CorpsData corps, float distance)> order = free.Select(troop => (troop.kingdom, troop.corps, distance: Distance(troop.corps, theatre.Zone)))
                .OrderBy(troop => troop.distance).ThenBy(troop => troop.corps.id).ToList();
            float whole = gap;
            float radius = rules.Radius(realm.Near, realm.Months, urgent, theatre.Close + theatre.Coming < 1f, order[0].distance);
            var called = new List<(Kingdom kingdom, CorpsData corps, bool sea)>();
            foreach ((Kingdom kingdom, CorpsData corps, float distance) in order)
            {
                // 决议出征的国不限远近
                if (gap < 1f) break;
                bool beyond = distance > radius && !WarScopeSystem.Dispatched(kingdom);
                if (!rules.Worth(corps.strength, whole) || !FormationSystem.WithinReach(corps, theatre.City) || CorpsSystem.Zone(corps) is not TileZone at) continue;
                bool sea = !CorpsSystem.SameLand(at, theatre.Zone);
                if (sea ? !FormationSystem.MayEmbark(corps) || NavySystem.TransportCapacity(kingdom) < 1f || CorpsSystem.EmbarkZone(kingdom, corps) == null
                        : !FrontSystem.Walkable(kingdom, corps, theatre.Zone)) continue;
                // 去得了、这个月还没轮到叫的：先点到的在会合地等一等
                if (beyond)
                {
                    theatre.Lacking = true;
                    break;
                }
                called.Add((kingdom, corps, sea));
                gap -= corps.strength;
            }
            foreach (var group in called.GroupBy(troop => troop.sea)) Join(realm, theatre, armies, group.Select(troop => (troop.kingdom, troop.corps)).ToList(), group.Key, now);
            free.RemoveAll(troop => ByCorps.ContainsKey(troop.corps.id));
        }
        foreach (ExpeditionArmy army in armies) Depart(realm, army, standing, now);
        armies.RemoveAll(army => army.army.Count == 0);
        if (armies.Count == 0) data.expeditions = null;
    }

    // 点到的并进这一路还没开拔的一支，没有就另起一支
    private static void Join(Realm realm, Theatre theatre, List<ExpeditionArmy> armies, List<(Kingdom kingdom, CorpsData corps)> called, bool sea, double now)
    {
        ExpeditionArmy army = armies.FirstOrDefault(other => !other.marching && other.sea == sea && World.world.cities.get(other.target)?.getTile()?.zone is TileZone goal &&
                                                             CorpsSystem.ZoneDistance(goal, theatre.Zone) <= realm.Near);
        bool fresh = army == null;
        if (fresh)
        {
            // 会合地：离前线最近的一支的驻地；渡海的是它上船的地方
            (Kingdom kingdom, CorpsData corps) first = called[0];
            TileZone at = CorpsSystem.Zone(first.corps), home = CorpsSystem.Home(first.corps)?.getTile()?.zone;
            TileZone rally = sea ? CorpsSystem.EmbarkZone(first.kingdom, first.corps) : home != null && CorpsSystem.SameLand(home, theatre.Zone) && FrontSystem.Walkable(first.kingdom, first.corps, home) ? home : at;
            armies.Add(army = new ExpeditionArmy { target = theatre.City.data.id, sea = sea, since = now, rally = (rally ?? at).id });
        }
        foreach ((Kingdom kingdom, CorpsData corps) in called)
        {
            army.army.Add(corps.id);
            ByCorps[corps.id] = army;
        }
        if (fresh && army.army.Count > 1)
            FrontSystem.Log(realm.Core, string.Format(LM.Get("corps_log_expedition_muster"), CorpsSystem.ZoneById(army.rally)?.city?.GetCityName() ?? realm.Core.GetKingdomName(), theatre.City.GetCityName()));
        LogService.LogInfo($"{Tag} {realm.Core.GetKingdomName()} 点{called.Count}支{called.Sum(troop => troop.corps.strength):0}人赴 {theatre.City.GetCityName()}" +
                           $"(敌{theatre.Held:0}，近处{theatre.Close:0}，在途{theatre.Coming:0}，近{realm.Near:0}块){(sea ? "，渡海" : "")}");
    }

    // 目标易手的改去近处的另一路；到了前线、走得太久、哪一路也不剩的解散
    private static void Keep(Realm realm, ExpeditionArmy army, Dictionary<long, (Kingdom kingdom, CorpsData corps)> standing, double now)
    {
        if (army.army.Count == 0) return;
        if (army.since < 0d || army.since > now) army.since = now;
        City target = World.world.cities.get(army.target);
        TileZone goal = Alive(target) ? target.getTile()?.zone : null;
        bool wanted = goal != null && (FrontSystem.Hostile(realm.Core, target.kingdom) || realm.Theatres.Any(theatre => CorpsSystem.ZoneDistance(theatre.Zone, goal) <= realm.Near));
        if (!wanted)
        {
            TileZone from = goal ?? CorpsSystem.Zone(standing[army.army[0]].corps);
            Theatre next = from == null ? null : realm.Theatres.Where(theatre => CorpsSystem.SameLand(from, theatre.Zone)).OrderBy(theatre => CorpsSystem.ZoneDistance(from, theatre.Zone)).FirstOrDefault();
            if (next == null || CorpsSystem.ZoneDistance(from, next.Zone) > realm.Near * 1.5f)
            {
                army.army.Clear();
                return;
            }
            army.target = next.City.data.id;
            goal = next.Zone;
        }
        if (!army.marching) return;
        float arrive = Mathf.Min(Rules.arrive_zones, realm.Near);
        bool There(long id) => CorpsSystem.Zone(standing[id].corps) is TileZone at && CorpsSystem.SameLand(at, goal) && CorpsSystem.ZoneDistance(at, goal) <= arrive;
        // 合成一股的看领头的；渡海的各到各的
        if (army.sea) army.army.RemoveAll(There);
        else if (There(standing.ContainsKey(army.lead) && army.army.Contains(army.lead) ? army.lead : army.army[0])) army.army.Clear();
        if (army.marched_at >= 0d && army.marched_at <= now && Date.getMonthsSince(army.marched_at) >= Rules.march_months) army.army.Clear();
    }

    private static void Depart(Realm realm, ExpeditionArmy army, Dictionary<long, (Kingdom kingdom, CorpsData corps)> standing, double now)
    {
        if (army.marching || army.army.Count == 0) return;
        TileZone rally = CorpsSystem.ZoneById(army.rally);
        bool Arrived(long id) => rally == null || CorpsSystem.Zone(standing[id].corps) is TileZone at && CorpsSystem.ZoneDistance(at, rally) <= Rules.muster_zones;
        float total = army.army.Sum(id => standing[id].corps.strength), arrived = army.army.Where(Arrived).Sum(id => standing[id].corps.strength);
        int months = Date.getMonthsSince(army.since);
        // 等满了一支也没到(都在溃退、路断了)：散了重点
        if (arrived < 1f && months >= Rules.muster_months)
        {
            foreach (long id in army.army) ByCorps.Remove(id);
            army.army.Clear();
            return;
        }
        bool lacking = World.world.cities.get(army.target)?.getTile()?.zone is TileZone goal &&
                       realm.Theatres.Any(theatre => theatre.Lacking && CorpsSystem.ZoneDistance(theatre.Zone, goal) <= realm.Near);
        if (!Rules.Departs(army.army.Count, arrived, total, months, lacking)) return;
        // 没赶到的退出，下回再点
        if (army.army.Count > 1)
            foreach (long id in army.army.Where(id => !Arrived(id)).ToList())
            {
                army.army.Remove(id);
                ByCorps.Remove(id);
            }
        army.marching = true;
        army.marched_at = now;
        // 会合齐了，拜一位主将统这一路(见 HostCommand)
        HostCommand.Form(realm.Core, army.army.Select(id => standing[id].corps), World.world.cities.get(army.target), false);
        string name = World.world.cities.get(army.target)?.GetCityName() ?? "";
        if (army.army.Count > 1) FrontSystem.Log(realm.Core, string.Format(LM.Get("corps_log_expedition_march"), Mathf.RoundToInt(arrived), name));
        LogService.LogInfo($"{Tag} {realm.Core.GetKingdomName()} 远征军开拔赴 {name}：{army.army.Count}支{(army.army.Count > 1 ? arrived : total):0}人，会合{months}个月");
    }

    #endregion
}
