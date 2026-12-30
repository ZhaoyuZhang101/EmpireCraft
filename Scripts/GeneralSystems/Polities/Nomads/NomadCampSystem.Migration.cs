using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 举国迁徙(月氏、乌孙、匈奴西迁那样)：草原压力大又被强邻压着，熬上几年，国小走得动，就举族离开旧地。
//   · 去处：陆路走得到、草场好、离强邻远、打得下的城，或者空着的好草地；
//   · 牙帐带着车队一块块走过去；路上旧地还是本国的，亡了国就作罢；
//   · 到了夺下一城立都(空地就立新营)，再占邻近几座，占不够的在近旁空草场分营；旧地留给没走的老弱，自成一个弱小的留部，另留一处废营；
//   · 打不下就转去别处，几回都不成便回来。整城换主，城界不动
public static partial class NomadCampSystem
{
    // 分营离新都城至多几块
    private const int SplitReach = 14;

    private static void Consider(Kingdom realm, NomadCamp camp)
    {
        if (IsRemnant(realm)) return;
        SteppeState steppe = NomadRaidSystem.State(realm);
        double ours = Math.Max(1d, WarSituation.Power(realm));
        Kingdom rival = Rival(realm);
        float ratio = rival == null ? 0f : (float)(WarSituation.Power(rival) / ours), grass = Grass(camp);
        float before = camp.strain;
        camp.strain = Rules.Strain(camp.strain, steppe.pressure_at >= 0d ? steppe.pressure : 0f, ratio, grass);
        // 别的部还挂在帐下的汗国不走，走的是一国一部
        // 今年缓过来了的不走
        if (rival == null || camp.strain <= before || realm.GetEmpire() is { } empire && empire.kingdoms_list.Count > 1) return;
        float since = camp.trek_at < 0d || Now < camp.trek_at ? float.MaxValue : Date.getYearsSince(camp.trek_at);
        if (!Rules.Leaves(camp.strain, realm.cities.Count, since, UnityEngine.Random.value) || DiplomacyLaws.WarBlocked || SecessionGate.Forbids()) return;
        var trek = new NomadTrek { rival_id = rival.id, men = CorpsSystem.Strength(realm, militia: false) * Rules.trek_men };
        if (trek.men < 1f || !Aim(realm, camp, trek)) return;
        camp.trek = trek;
        camp.flocks.Clear();
        Tell(realm, "nomad_trek_leave_history", realm.GetKingdomName(), rival.GetKingdomName(), Goal(trek));
        LogService.LogInfo($"{LogTag} {realm.GetKingdomName()} 举国迁徙：压力 {steppe.pressure:0}，{rival.GetKingdomName()} 国力 {ratio:0.0} 倍，草 {grass:P0}，" +
                           $"{realm.cities.Count} 城 {trek.men:0} 兵，去 {Goal(trek)}，{camp.path.Count} 块");
    }

    // 接壤的、国力最强的别家
    private static Kingdom Rival(Kingdom realm)
    {
        Kingdom best = null;
        double power = 0d;
        foreach (Kingdom other in realm.cities.Where(city => city?.neighbours_kingdoms != null).SelectMany(city => city.neighbours_kingdoms).Select(FrontSystem.Realm).Distinct())
        {
            if (!Merchants.Alive(other) || other == realm || Alliance.isSame(other.getAlliance(), realm.getAlliance())) continue;
            double might = WarSituation.Power(other);
            if (might <= power) continue;
            power = might;
            best = other;
        }
        return best;
    }

    // 至少迁出牙帐那一圈去
    private static float Least(NomadCamp camp) => Mathf.Max(Rules.trek_least, camp.circle);

    private static string Goal(NomadTrek trek) => Merchants.CityOf(trek.city_id) is { } city ? city.GetCityName() : LM.Get("nomad_trek_open_land");

    // 从眼下的地方挑去处、定路；没有去处返回 false
    private static bool Aim(Kingdom realm, NomadCamp camp, NomadTrek trek)
    {
        if (CorpsSystem.ZoneById(camp.zone) is not { } from) return false;
        Kingdom rival = Merchants.Realm(trek.rival_id);
        TileZone threat = rival?.capital?.getTile()?.zone;
        // 不穿强邻的国境
        Flood(from, Rules.trek_reach, zone => rival != null && zone.city?.kingdom is { } lord && FrontSystem.Realm(lord) == rival,
            out Dictionary<TileZone, int> far, out Dictionary<TileZone, TileZone> came);
        float Away(TileZone zone) => threat == null ? 0f : Mathf.Clamp((Far(zone, threat) - Far(from, threat)) / Rules.trek_reach, -1f, 1f);
        float Pasture(TileZone center) => Around(center, 3).Average(Fodder);
        TileZone goal = null;
        City prize = null;
        float best = 0f;
        foreach (City city in World.world.cities.list)
        {
            if (!Merchants.Alive(city) || city.kingdom.wild || city.getTile()?.zone is not { } heart || !far.TryGetValue(heart, out int steps) || steps < Least(camp)) continue;
            if (Away(heart) <= 0f || !Open(realm, city.kingdom, rival)) continue;
            float pasture = Pasture(heart);
            if (pasture < Rules.trek_pasture) continue;
            float score = Rules.Lure(Rules.Goal(pasture, Rules.Odds(trek.men, Guard(city)), Away(heart), steps, false), IsRemnant(city.kingdom));
            if (score <= best) continue;
            best = score;
            prize = city;
            goal = heart;
        }
        foreach (KeyValuePair<TileZone, int> pair in far)
        {
            TileZone zone = pair.Key;
            // 隔四块看一处就够
            if (zone.x % 4 != 0 || zone.y % 4 != 0 || pair.Value < Least(camp) || Away(zone) <= 0f || !Vacant(zone)) continue;
            float score = Rules.Goal(Pasture(zone), 1f, Away(zone), pair.Value, true);
            if (score <= best) continue;
            best = score;
            prize = null;
            goal = zone;
        }
        if (goal == null) return false;
        trek.city_id = prize?.data.id ?? -1L;
        trek.zone_id = goal.id;
        camp.path = Route(came, goal);
        camp.at = 0f;
        camp.at_time = Now;
        return true;
    }

    #region 走路与搬家(蛮族迁徙也用，见 WandererSystem)

    // 一圈圈往外找走得到的地，barred 的不进；far 走几块，came 从哪一块来
    internal static void Flood(TileZone from, int reach, Func<TileZone, bool> barred, out Dictionary<TileZone, int> far, out Dictionary<TileZone, TileZone> came)
    {
        far = new Dictionary<TileZone, int> { [from] = 0 };
        came = new Dictionary<TileZone, TileZone> { [from] = null };
        var queue = new Queue<TileZone>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            TileZone zone = queue.Dequeue();
            if (far[zone] >= reach) continue;
            foreach (TileZone next in zone.neighbours ?? Array.Empty<TileZone>())
            {
                if (next == null || far.ContainsKey(next) || !Ground(next) || !TerrainSystem.Crossable(zone, next) || barred(next)) continue;
                far[next] = far[zone] + 1;
                came[next] = zone;
                queue.Enqueue(next);
            }
        }
    }

    internal static List<int> Route(Dictionary<TileZone, TileZone> came, TileZone goal)
    {
        var path = new List<int>();
        for (TileZone zone = goal; zone != null; zone = came[zone]) path.Add(zone.id);
        path.Reverse();
        return path;
    }

    private static float Pace(NomadTrek trek) => trek.speed > 0f ? trek.speed : Rules.trek_speed;

    // 往前走一个月；到头了返回 true
    internal static bool Advance(NomadCamp camp)
    {
        int last = camp.path.Count - 1;
        camp.at = Mathf.Min(last, camp.at + Pace(camp.trek));
        camp.at_time = Now;
        if (last >= 0) camp.zone = camp.path[Mathf.Clamp((int)camp.at, 0, last)];
        return camp.at >= last;
    }

    // 旧城的人和牲畜搬几成到新城
    internal static void Carry(City from, City to, float people, float herd)
    {
        CityPopulationSystem.TransferBackground(from, to, people);
        if (CityPopulationSystem.Get(from) is not { } left || CityPopulationSystem.Get(to) is not { } here) return;
        here.herd += left.herd * herd;
        left.herd *= 1f - herd;
    }

    internal static void MoveCorps(Kingdom realm, City seat)
    {
        if (seat.getTile()?.zone is not { } ground) return;
        foreach (CorpsData corps in CorpsSystem.Of(realm))
        {
            if (corps == null || corps.embarked) continue;
            FrontSystem.LeaveEngagement(corps);
            corps.home_city_id = seat.data.id;
            corps.zone_id = corps.target_zone_id = ground.id;
            corps.sector_city_id = -1L;
            corps.task = "reserve";
        }
    }

    // 旧地留下一支自己过：头一座城自成一国，其余归它；立不成返回空(蛮族迁徙也用)
    internal static Kingdom LeaveKin(Kingdom from, List<City> cities, string culture)
    {
        if (cities.Count == 0 || !KingdomFounding.Available(cities[0])) return null;
        Kingdom kin = SecessionGate.Sanctioned(() => KingdomFounding.Found(cities[0], default));
        if (kin?.data == null || kin == from) return null;
        CultureService.SetRealmCulture(kin, culture, updatePoliticalSystem: true);
        foreach (City city in cities.Skip(1)) city.joinAnotherKingdom(kin);
        return kin;
    }

    #endregion

    #region 留部

    // 刚被大队丢下的一部：这些年不主动开战(见 WarGate、WarReach、WarTargetPatch)
    public static bool IsRemnant(Kingdom kingdom) => kingdom?.data != null && Book.remnants.Count > 0 && Book.remnants.ContainsKey(kingdom.id);

    // 旧地里人最多的一座连同挨着的自成一部，立成的从 old 里划掉
    private static Kingdom Remain(Kingdom realm, string name, List<City> old)
    {
        City seed = old.Where(city => !Settled(city)).OrderByDescending(CityPopulationSystem.GetBackgroundTotal).FirstOrDefault();
        if (seed == null) return null;
        List<City> kept = NomadAppanageSystem.Cluster(realm, seed, realm.capital, Rules.remnant_cities, city => old.Contains(city) && !Settled(city));
        Kingdom remnant = LeaveKin(realm, kept, CultureService.GetRealmCulture(realm));
        if (remnant == null) return null;
        if (realm.GetRegime()?.type is { } regime && remnant.GetRegime()?.type != regime)
        {
            remnant.SetRegimeType(regime);
            remnant.LoadRegime();
        }
        EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(remnant);
        string called = string.Format(LM.Get("nomad_remnant_name"), name);
        remnant.SetCustomCountryName(called);
        Book.remnants[remnant.id] = new NomadRemnant { at = Now, name = called };
        foreach (City city in kept) old.Remove(city);
        Ruin(seed);
        Tell(remnant, "nomad_remnant_history", name, remnant.GetKingdomName());
        return remnant;
    }

    // 亡了的、归了别家的、缓过来的不再算留部
    private static void AgeRemnants()
    {
        foreach (KeyValuePair<long, NomadRemnant> pair in Book.remnants.ToList())
        {
            Kingdom kingdom = World.world.kingdoms.get(pair.Key);
            bool alive = Merchants.Alive(kingdom);
            if (alive && pair.Value != null && FrontSystem.Realm(kingdom) == kingdom && Now >= pair.Value.at && Rules.Remains(Date.getYearsSince(pair.Value.at))) continue;
            Book.remnants.Remove(pair.Key);
            if (alive && pair.Value != null && kingdom.GetCustomCountryName() == pair.Value.name) kingdom.SetCustomCountryName("");
        }
    }

    #endregion

    // 四周五块内没有城的平地
    private static bool Vacant(TileZone zone) => zone.city == null && Ground(zone) && !TerrainSystem.Mountainous(zone) && Around(zone, 5).All(other => other.city == null);

    private static bool Fair(Kingdom realm, Kingdom target) =>
        !Alliance.isSame(realm.getAlliance(), target.getAlliance()) && !Compatibility.AncientWarfareCompatibility.Owns(target) && WarGate.CanDeclare(realm, target, raid: true);

    // 夺得它家的城：不是自家、不是强邻，国力也不比本国强太多
    private static bool Open(Kingdom realm, Kingdom target, Kingdom rival)
    {
        Kingdom lord = FrontSystem.Realm(target);
        return lord != null && lord != realm && lord != rival && !target.wild && Fair(realm, target) && WarSituation.Power(lord) <= WarSituation.Power(realm) * Rules.trek_foe;
    }

    private static float Guard(City city) => PirateSystem.TroopsAt(city.kingdom, city);

    // 走一个月
    private static void Trek(Kingdom realm, NomadCamp camp)
    {
        NomadTrek trek = camp.trek;
        if (!Advance(camp)) return;
        City prize = Merchants.CityOf(trek.city_id);
        bool open = trek.city_id < 0L;
        if (open)
        {
            TileZone land = CorpsSystem.ZoneById(trek.zone_id);
            City camped = land != null && Vacant(land) && realm.capital != null ? CityPlacementSystem.Found(land, realm, realm.capital, null, out _) : null;
            if (camped?.data != null && camped.kingdom == realm)
            {
                Arrive(realm, camp, camped, null);
                return;
            }
        }
        else if (prize != null && FrontSystem.Realm(prize.kingdom) != realm && Fair(realm, prize.kingdom))
        {
            float guard = Guard(prize);
            if (UnityEngine.Random.value < Rules.Odds(trek.men, guard))
            {
                Kingdom loser = prize.kingdom;
                if (Take(realm, prize))
                {
                    Arrive(realm, camp, prize, loser);
                    return;
                }
            }
            else
            {
                trek.men *= 1f - Rules.trek_loss;
                foreach (CorpsData corps in CorpsSystem.Of(realm).ToList()) CorpsSystem.Casualties(corps, corps.strength * Rules.trek_loss * Rules.trek_men);
                LogService.LogInfo($"{LogTag} {realm.GetKingdomName()} 攻 {prize.GetCityName()} 不下(守 {guard:0})，余 {trek.men:0} 人");
            }
        }
        if (++trek.tries < Rules.trek_tries && Aim(realm, camp, trek)) return;
        // 走投无路，回旧地
        camp.trek = null;
        camp.trek_at = Now;
        camp.strain = 0f;
        camp.season = 0;
        TileZone home = realm.capital?.getTile()?.zone;
        if (home != null) Depart(realm, camp, home.id);
        Tell(realm, "nomad_trek_back_history", realm.GetKingdomName());
    }

    private static bool Take(Kingdom realm, City city)
    {
        AdministrativeControlSystem.MarkConquered(city, realm);
        city.joinAnotherKingdom(realm, true);
        return city.data != null && !city.isRekt() && city.kingdom == realm;
    }

    // 落脚：立都、占邻近几座，人畜军队搬过来，旧地让出去
    private static void Arrive(Kingdom realm, NomadCamp camp, City seat, Kingdom loser)
    {
        NomadTrek trek = camp.trek;
        string name = realm.GetKingdomName();
        List<City> old = realm.cities.Where(city => city != seat && city?.data != null && !city.isRekt()).ToList();
        var fresh = new List<City> { seat };
        Kingdom rival = Merchants.Realm(trek.rival_id);
        // 先占原主剩下的，再占四邻弱国的
        if (loser != null)
            foreach (City city in (seat.neighbours_cities ?? Enumerable.Empty<City>()).Where(city => Merchants.Alive(city) && !old.Contains(city) && Open(realm, city.kingdom, rival))
                         .OrderBy(city => city.kingdom == loser ? 0 : 1).ThenBy(Guard).ToList())
            {
                if (fresh.Count > Rules.Takes(old.Count)) break;
                if (Guard(city) < trek.men * 0.5f && Take(realm, city)) fresh.Add(city);
            }
        // 占不到那么多的，就近在空草场上分营
        if (seat.getTile()?.zone is { } around)
            foreach (TileZone zone in Around(around, SplitReach).Where(zone => Far(around, zone) >= 6f && zone.city == null).OrderBy(zone => Far(around, zone)).ToList())
            {
                if (fresh.Count > Rules.Takes(old.Count)) break;
                if (Vacant(zone) && Fodder(zone) >= Rules.trek_pasture && CityPlacementSystem.Found(zone, realm, realm.capital, null, out _) is { } split && split.kingdom == realm) fresh.Add(split);
            }
        Empire empire = realm.GetEmpire();
        if (!DirectCapital.Settle(realm, empire?.CoreKingdom == realm ? empire : null, seat)) realm.setCapital(seat);
        TileZone ground = seat.getTile()?.zone;
        for (int i = 0; i < old.Count; i++)
        {
            Carry(old[i], fresh[i % fresh.Count], Rules.trek_people, Rules.trek_herd);
        }
        MoveCorps(realm, seat);
        int ceded = 0, waste = 0;
        // 没走的老弱守着旧都一带，自成一个小部；不挨着的、定居百姓的城归邻国
        Kingdom remnant = Remain(realm, name, old);
        // 「城市永不毁灭」开着(默认)就不撤城：都归挨着的邻国，一座交出去后面的也就挨着了；四面都没有邻国的仍是本国的
        bool keep = GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_prevent_city_destroy?.isEnabled() != false;
        for (bool again = true; again;)
        {
            again = false;
            foreach (City city in old.ToList())
            {
                if (!keep && !Settled(city) || AnyHeir(city, realm) is not { } keeper) continue;
                old.Remove(city);
                Ruin(city);
                city.joinAnotherKingdom(keeper);
                ceded++;
                again = true;
            }
        }
        if (!keep)
            foreach (City city in old)
            {
                Ruin(city);
                if (CityDissolution.Dissolve(city) == null) waste++;
            }
        // 人走名随：不改叫新地方的名字(每月会按法理重拼国名，见 RealmRename)
        if (realm.GetEmpire() == null && string.IsNullOrEmpty(realm.GetCustomCountryName())) realm.SetCustomCountryName(name);
        camp.trek = null;
        camp.trek_at = Now;
        camp.strain = 0f;
        camp.season = Rules.Season(Date.getCurrentMonth());
        camp.winter = camp.summer = -1;
        int site = Choose(realm, camp.season);
        if (site < 0) site = ground?.id ?? -1;
        if (camp.season == NomadCampRules.Winter) camp.winter = site;
        else camp.summer = site;
        Pitch(realm, camp, site);
        if (loser != null) Tell(realm, "nomad_trek_take_history", realm.GetKingdomName(), loser.GetKingdomName(), seat.GetCityName());
        else Tell(realm, "nomad_trek_found_history", realm.GetKingdomName(), seat.GetCityName());
        LogService.LogInfo($"{LogTag} {realm.GetKingdomName()} 迁到 {seat.GetCityName()}：得 {fresh.Count} 城，旧地{(remnant == null ? "" : $"留给 {remnant.GetKingdomName()} {remnant.cities.Count}、")}交出 {ceded}、荒废 {waste}，今有 {realm.cities.Count} 城");
    }

    private static Kingdom AnyHeir(City city, Kingdom realm) =>
        city.neighbours_cities?.Select(other => other?.kingdom).FirstOrDefault(owner => Merchants.Alive(owner) && owner != realm);

    // 定居百姓的城不撤，归邻国
    private static bool Settled(City city) => !OnomasticsRule.IsNomadCulture(CultureService.GetMainCulture(city, initialize: false));

    private static void Ruin(City city)
    {
        if (city.getTile()?.zone is { } zone) Book.ruins.Add(new NomadRuin { zone = zone.id, at = Now, name = city.GetCityName() });
    }
}
