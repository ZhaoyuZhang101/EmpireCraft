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
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 没有地盘的流军(用户 2027-01-02 "允许无地军人的存在""兵败的军人不一定要有根据地""或者哗变的")：
//   · 来处：欠饷兵变又没城可据的正规军(见 RegularArmy.Unrest)；国亡时不肯降的残部(最后一座城被打下的当口)；
//   · 走动：奔附近守军单薄、有钱的城，打进去抢一把再走；胜算够的就占下来，首领称王立国；
//   · 渡海：这片陆地上没有占得住的城，就从近处的港口夺船出海，去对岸、海岛上找；
//   · 官府剿抚：走到谁的地界，谁每季拿一回主意——附近官军够就剿，出得起安家钱就抚。受抚的编进官军，首领接着带，怨气还留着几分，再欠饷又要反；
//   · 首领自己拿主意(用户同日 "有的将领是亡国才这样的思故国，决策就是是复国为目标")：思故国的专找仇家的城打，占下来迎立旧王族、用回旧国号，
//     仇家来招也不受；有野心的占地称王；只图财的抢了就走，不占城；求安身的少抢多受抚；
//   · 断了钱粮就一月月散；人太少、流窜太久也散，兵落户在近处。
// 走路与蛮族迁徙共用(见 NomadCampSystem.Migration)，地图上也画在那一层(见 NomadCampMarkers)。数在 StrayArmyRules.json。只在主线程
public static class StrayArmies
{
    private const string Tag = "[EmpireCraft][流军]";
    public static StrayArmyRules Rules => StrayArmyRules.Config;
    public static StrayWorld Book { get; private set; } = new();
    private static double Now => World.world.getCurWorldTime();

    public static void Load(StrayWorld saved)
    {
        Book = saved ?? new StrayWorld();
        Book.armies ??= new List<StrayArmy>();
        Book.armies.RemoveAll(army => army?.corps?.population == null || army.march == null);
    }

    public static StrayWorld Save() => Book.armies.Count > 0 ? Book : null;
    public static void ResetWorldState() => Book = new StrayWorld();

    public static PersonView Leader(StrayArmy army) => PersonView.Of(SpecificClanManager.getPerson(army.leader));
    public static StrayArmyRules.Goal GoalOf(StrayArmy army) => (StrayArmyRules.Goal)army.goal;
    public static StrayArmy Of(NomadCamp march) => Book.armies.Find(army => army.march == march);
    public static bool AtSea(StrayArmy army) => army.sea_from >= 0 && army.march.at >= army.sea_from && army.march.at < army.march.path.Count - 1.5f;
    public static float Power(StrayArmy army) => army.corps.strength * RegularArmy.CombatFactor(army.corps);

    #region 来处

    // 离营出走；loot 走时抢到手的钱。走不成返回 null，军还在原处
    public static StrayArmy Leave(Kingdom kingdom, CorpsData corps, bool mutiny, long loot, Kingdom captor = null)
    {
        if (!Rules.enabled || corps == null || corps.embarked || corps.strength < Rules.fewest || Book.armies.Count >= Rules.armies_most ||
            CorpsSystem.Zone(corps) is not { } zone || AncientWarfareCompatibility.Owns(kingdom)) return null;
        var army = new StrayArmy
        {
            id = OverallHelperFunc.IdGenerator.NextId(), name = CorpsSystem.Name(corps), corps = corps, mutiny = mutiny, purse = loot, since = Now,
            captor_id = captor?.id ?? -1L, house = (kingdom.RulerPerson() is { Exists: true } ruler ? FactionPeople.ClanOf(ruler) : null)?.id ?? -1L, former_core = kingdom.EnsureKingdomCoreName(),
            former_id = kingdom.id, former = kingdom.GetKingdomName(), culture = CultureService.GetRealmCulture(kingdom)
        };
        PersonView leader = CorpsSystem.Uproot(kingdom, corps);
        if (leader.Identity != null && !KingdomRulers.IsRuler(leader)) army.leader = leader.Identity.id;
        corps.grudge = 0f;
        // 行省、军镇不是一国，丢光了也谈不上复国
        bool realm = captor != null && !(kingdom.IsInEmpire() && !kingdom.IsEmpire() && kingdom.IsAdministrativeKingdomType());
        army.goal = (int)Rules.Aim(realm, Ambitious(leader), leader.Exists && (leader.HasTrait("honest") || leader.HasTrait("content")),
            UnityEngine.Random.value, UnityEngine.Random.value);
        // 刚在这座城闹过的，不回头再打
        if (mutiny && zone.city?.data != null) army.last_city = zone.city.data.id;
        army.march = new NomadCamp { kingdom_id = -1L, zone = zone.id, at_time = Now };
        Book.armies.Add(army);
        return army;
    }

    // 一国最后一座城被打下(见 CityPatch.joinAnotherKingdom，还没易手)：成建制的残部合成一支，不肯降
    public static void OnCityCaptured(City city, Kingdom old, Kingdom captor)
    {
        if (!Rules.enabled || !Merchants.Alive(old) || !Merchants.Alive(captor) || old.cities.Any(other => other != city && Merchants.Alive(other) && other.kingdom == old) ||
            HegemonCourt.IsLodgedCourt(old) || Book.armies.Count >= Rules.armies_most) return;
        List<CorpsData> left = CorpsSystem.Of(old).Where(corps => corps.order_id < 0 && !corps.militia && !corps.levied && !corps.embarked && corps.strength >= 1f).OrderByDescending(corps => corps.strength).ToList();
        float men = left.Sum(corps => corps.strength);
        if (men * Rules.fall_share < Rules.fewest)
        {
            LogService.LogInfo($"{Tag} {old.GetKingdomName()} 亡，成建制的只剩 {men:0} 人，不成军");
            return;
        }
        try
        {
            CorpsData main = left[0];
            foreach (CorpsData corps in left.Skip(1)) CorpsSystem.Gather(main, corps);
            CorpsSystem.Demobilize(old, main, main.strength * (1f - Rules.fall_share));
            if (Leave(old, main, false, 0L, captor) is not { } army) return;
            Tell(captor, GoalOf(army) == StrayArmyRules.Goal.Restore ? "stray_fall_restore_log" : "stray_fall_log", army, army.former, Who(army), Men(army));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} {old.data.name} 残部出走失败: {exception}");
        }
    }

    #endregion

    #region 每月

    public static void Monthly()
    {
        if (World.world == null || Book.armies.Count == 0 || !CityPopulationSystem.AbstractPopulationEnabled) return;
        int month = Date.getCurrentMonth();
        foreach (StrayArmy army in Book.armies.ToList())
        {
            try
            {
                if (!Step(army, month)) Book.armies.Remove(army);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{Tag} {army.name} 结算失败: {exception}");
            }
        }
    }

    // 走一个月；散了、编进别国、立了国返回 false
    private static bool Step(StrayArmy army, int month)
    {
        if (!Rules.enabled || army.corps.strength < Rules.fewest || Now >= army.since && Date.getYearsSince(army.since) >= Rules.years_most) return Scatter(army);
        Upkeep(army);
        TileZone here = CorpsSystem.ZoneById(army.march.zone);
        if (!AtSea(army) && (army.id + month) % Rules.answer_months == 0 && here?.city is { } city && Merchants.Alive(city.kingdom) && !Answer(army, city)) return false;
        if (army.corps.strength < Rules.fewest) return Scatter(army);
        if (army.march.trek == null)
        {
            if (here != null) Aim(army, here);
            return true;
        }
        return !NomadCampSystem.Advance(army.march) || Arrive(army);
    }

    private static void Upkeep(StrayArmy army)
    {
        long cost = Math.Max(1L, (long)(army.corps.strength * Rules.keep));
        if (army.purse >= cost)
        {
            army.purse -= cost;
            army.hungry = 0;
            Merchants.Give(CorpsSystem.ZoneById(army.march.zone)?.city, cost);
            return;
        }
        army.hungry++;
        Lose(army, Rules.hungry_loss);
    }

    private static void Lose(StrayArmy army, float share) => CorpsSystem.Casualties(army.corps, army.corps.strength * Mathf.Clamp01(share));

    private static City Nearest(TileZone zone) => zone == null ? null : World.world.cities.list
        .Where(city => Merchants.Alive(city) && !city.kingdom.wild && city.getTile()?.zone != null).OrderBy(city => NomadCampSystem.Far(city.getTile().zone, zone)).FirstOrDefault();

    private static bool Scatter(StrayArmy army)
    {
        City city = CorpsSystem.ZoneById(army.march.zone)?.city is { } at && Merchants.Alive(at) ? at : Nearest(CorpsSystem.ZoneById(army.march.zone));
        if (city == null) return false;
        CorpsSystem.Settle(city, army.corps.population);
        Merchants.Give(city, army.purse);
        Tell(city.kingdom, "stray_scatter_log", army, army.name, city.GetCityName());
        return false;
    }

    #endregion

    #region 去处

    private static bool MayFound => !SecessionGate.Forbids();

    // 只图财的不占城
    private static bool Settles(StrayArmy army) => MayFound && GoalOf(army) != StrayArmyRules.Goal.Loot;

    // 灭了故国的那家，连同它的帝国
    private static bool Foe(StrayArmy army, Kingdom kingdom) => Merchants.Realm(army.captor_id) is { } captor && (kingdom == captor || kingdom.IsInSameEmpire(captor));

    // 都城不占(除非那国只这一座城)
    private static bool Seizable(City city) => MayFound && KingdomFounding.Available(city) &&
        (city != city.kingdom.capital || city.kingdom.cities.Count <= 1 && !city.kingdom.IsInEmpire());

    private static bool Target(StrayArmy army, City city) => Merchants.Alive(city) && !city.kingdom.isNeutral() && city.data.id != army.last_city &&
        city.getTile()?.zone != null && !AncientWarfareCompatibility.Owns(city.kingdom);

    private static float Guard(City city) => PirateSystem.TroopsAt(city.kingdom, city) +
        CastleSystem.InCity(city).Where(castle => castle.ruined_at < 0d).Sum(castle => CastleRules.Config.Garrison(castle.level));

    private static float Appeal(StrayArmy army, City city, float odds, int steps) => Rules.Appeal(odds, city.GetMoney() + Merchants.Cash(city),
        city.kingdom.cities.Count <= 3, Settles(army) && Seizable(city), army.hungry > 0, steps, GoalOf(army), Foe(army, city.kingdom)) * UnityEngine.Random.Range(0.7f, 1.3f);

    private static void Aim(StrayArmy army, TileZone here)
    {
        NomadCampSystem.Flood(here, Rules.reach, _ => false, out Dictionary<TileZone, int> far, out Dictionary<TileZone, TileZone> came);
        float power = Power(army), best = 0f;
        City pick = null, port = null;
        int portSteps = int.MaxValue;
        bool foothold = false;
        foreach (City city in World.world.cities.list)
        {
            if (!Merchants.Alive(city) || city.getTile()?.zone is not { } heart || !far.TryGetValue(heart, out int steps)) continue;
            if (steps < portSteps && NavySystem.IsPort(city))
            {
                port = city;
                portSteps = steps;
            }
            if (!Target(army, city)) continue;
            float odds = Rules.Odds(power, Guard(city)), appeal = Appeal(army, city, odds, steps);
            foothold |= odds >= Rules.settle_odds && Seizable(city);
            if (appeal <= best) continue;
            best = appeal;
            pick = city;
        }
        // 岸上没有站得住脚的地方，夺船出海
        if (!foothold && Settles(army) && port != null && Sail(army, here, port, came, power)) return;
        if (pick == null)
        {
            army.last_city = -1L;
            return;
        }
        Depart(army, pick, NomadCampSystem.Route(came, pick.getTile().zone), -1);
    }

    private static bool Sail(StrayArmy army, TileZone here, City port, Dictionary<TileZone, TileZone> came, float power)
    {
        TileZone quay = port.getTile().zone;
        var choices = new List<(City city, float appeal)>();
        foreach (City city in World.world.cities.list)
        {
            if (!Target(army, city) || !Seizable(city) || city.getTile().zone is not { } heart || CorpsSystem.SameLand(quay, heart)) continue;
            float away = CorpsSystem.ZoneDistance(quay, heart), odds = Rules.Odds(power, Guard(city));
            if (away <= Rules.sea_reach && odds >= Rules.settle_odds) choices.Add((city, Appeal(army, city, odds, (int)away)));
        }
        foreach ((City city, _) in choices.OrderByDescending(choice => choice.appeal).Take(3))
        {
            List<TileZone> sea = RoadNetwork.SeaPath(quay, city.getTile().zone, port, city);
            if (sea == null || sea.Count < 2) continue;
            List<int> path = NomadCampSystem.Route(came, quay);
            int from = path.Count;
            path.AddRange(sea.Select(zone => zone.id).Where((id, index) => index > 0 || id != quay.id));
            Depart(army, city, path, from);
            Tell(port.kingdom, "stray_sail_log", army, army.name, port.GetCityName(), city.GetCityName());
            return true;
        }
        return false;
    }

    private static void Depart(StrayArmy army, City goal, List<int> path, int seaFrom)
    {
        army.sea_from = seaFrom;
        army.march.path = path;
        army.march.at = 0f;
        army.march.at_time = Now;
        army.march.trek = new NomadTrek { city_id = goal.data.id, zone_id = goal.getTile().zone.id, men = army.corps.strength, speed = Rules.speed };
    }

    private static void Halt(StrayArmy army)
    {
        army.march.trek = null;
        army.march.path = new List<int>();
        army.march.at = 0f;
        army.sea_from = -1;
    }

    private static bool Arrive(StrayArmy army)
    {
        City city = Merchants.CityOf(army.march.trek.city_id);
        Halt(army);
        if (city == null || !Target(army, city)) return true;
        army.last_city = city.data.id;
        Kingdom owner = city.kingdom;
        float odds = Rules.Odds(Power(army), Guard(city));
        if (UnityEngine.Random.value >= odds)
        {
            Lose(army, Rules.repelled_loss);
            Tell(owner, "stray_repelled_log", army, army.name, city.GetCityName());
            return true;
        }
        if (odds >= Rules.settle_odds && Settles(army) && Seizable(city) && Found(army, city)) return false;
        long taken = Merchants.Take(city, (long)(Merchants.Cash(city) * Rules.loot_share));
        int coffer = Mathf.FloorToInt(Mathf.Max(0, city.GetMoney()) * Rules.loot_share);
        if (coffer > 0) city.SubMoney(coffer, TreasuryCategory.Other);
        army.purse += taken + coffer;
        TroopConduct.Rout(city, Rules.loot_abuse);
        Tell(owner, "stray_loot_log", army, army.name, city.GetCityName(), MoneyDisplay.Format(taken + coffer));
        return true;
    }

    // 占地为王
    private static bool Found(StrayArmy army, City city)
    {
        Kingdom owner = city.kingdom;
        string lost = owner.GetKingdomName(), name = army.name;
        PersonView general = Leader(army), leader = general;
        // 图复国的迎立旧王族；宗室一个不剩，将领自己打着旧国号立国
        bool restore = GoalOf(army) == StrayArmyRules.Goal.Restore;
        if (restore && army.house >= 0L && RighteousEmperor.Heir(SpecificClanManager.Get(army.house)) is { Exists: true } heir) leader = heir;
        if (!leader.Alive || KingdomRulers.IsRuler(leader))
        {
            PersonalClanIdentity next = PersonRecruit.Record(city, PersonRecruit.Kind.Soldier);
            if (next == null) return false;
            army.leader = next.id;
            leader = PersonView.Of(next);
        }
        if (leader.Body == null) leader.MoveTo(city);
        // 只有这一座城的小国：守军就地遣散
        if (owner.cities.Count <= 1)
            foreach (CorpsData corps in CorpsSystem.Of(owner).ToList()) CorpsSystem.Dismiss(owner, corps);
        Kingdom fresh = KingdomFounding.Found(city, leader);
        if (!Merchants.Alive(fresh) || fresh == owner) return false;
        if (fresh.IsInEmpire()) fresh.GetEmpire().leave(fresh, true, true);
        if (CultureService.IsValidCulture(army.culture) && !CultureService.IsFixedDeJureCultureEnabled())
        {
            CultureService.SetRealmCulture(fresh, army.culture, updatePoliticalSystem: true);
            NameCultureRepair.RepairKingdom(fresh);
        }
        else CultureService.ApplyLocalCulture(fresh, city);
        fresh.ClearAdministrativeTitle();
        fresh.SetKingdomType(KingdomType.default_country_post);
        fresh.GetRegime()?.SetAllowDiplomacy(true);
        fresh.GetRegime()?.SetAllowArmy(true);
        if (restore && !string.IsNullOrWhiteSpace(army.former_core))
        {
            fresh.SetKingdomCoreName(army.former_core, army.former_core);
            fresh.SetCustomCountryName(army.former_core);
        }
        fresh.AddMoney(Merchants.Int(army.purse), TreasuryCategory.Other);
        CorpsSystem.Adopt(fresh, army.corps, city, general.Exists && general.Id != leader.Id ? general : default);
        PersonView king = fresh.RulerPerson() is { Exists: true } head ? head : leader;
        Tell(fresh, restore ? "stray_restore_log" : "stray_found_log", king, name, king.Name, city.GetCityName(), restore ? fresh.GetKingdomName() : lost);
        // 与灭国的仇家势不两立：只看名分，不比国力
        if (restore && Merchants.Realm(army.captor_id) is { } foe && foe != fresh && WarGate.CanDeclare(fresh, foe, powerChecked: true))
            DiplomacyHelpers.wars.newWar(fresh, FrontSystem.Realm(foe) ?? foe, WarTypeLibrary.normal);
        return true;
    }

    #endregion

    #region 剿与抚

    private static bool Ambitious(PersonView person) => person.Exists && (person.HasTrait("ambitious") || person.HasTrait("evil"));

    // 附近赶得到的官军
    private static List<CorpsData> Troops(Kingdom kingdom, TileZone zone) => CorpsSystem.Of(kingdom).Where(corps => !corps.embarked && corps.strength >= 1f &&
        CorpsSystem.Zone(corps) is { } at && CorpsSystem.ZoneDistance(at, zone) <= Rules.near_zones).ToList();

    // 地界上的官府拿一回主意；受抚、剿灭返回 false
    private static bool Answer(StrayArmy army, City city)
    {
        Kingdom kingdom = city.kingdom;
        TileZone zone = CorpsSystem.ZoneById(army.march.zone);
        List<CorpsData> troops = Troops(kingdom, zone);
        float force = troops.Sum(corps => corps.strength * RegularArmy.CombatFactor(corps)), power = Power(army);
        int bounty = Mathf.CeilToInt(army.corps.strength * Rules.amnesty_bounty);
        bool canPay = kingdom.capital != null && kingdom.GetMoney() >= bounty * 2 && CorpsSystem.PaysWell(kingdom);
        switch (Rules.Decide(force, power, canPay, CorpsSystem.IsAtWar(kingdom), UnityEngine.Random.value))
        {
            case StrayArmyRules.Answer.Amnesty:
                PersonView leader = Leader(army);
                if (!Rules.Accepts(army.hungry > 0, Ambitious(leader), GoalOf(army), Foe(army, kingdom), UnityEngine.Random.value))
                {
                    Tell(kingdom, "stray_refuse_log", army, kingdom.GetKingdomName(), army.name);
                    return true;
                }
                kingdom.SubMoney(bounty, TreasuryCategory.Military);
                Merchants.Give(city, bounty + army.purse);
                int men = Men(army);
                army.corps.grudge = army.corps.regular ? Rules.amnesty_grudge : 0f;
                CorpsSystem.Adopt(kingdom, army.corps, city, leader);
                Tell(kingdom, "stray_amnesty_log", army, kingdom.GetKingdomName(), army.name, men, MoneyDisplay.Format(bounty));
                return false;
            case StrayArmyRules.Answer.Fight:
                (float stray, float court) = Rules.Clash(force, power);
                Lose(army, stray);
                foreach (CorpsData corps in troops) CorpsSystem.Casualties(corps, corps.strength * court);
                bool gone = army.corps.strength < Rules.fewest;
                Tell(kingdom, gone ? "stray_crush_log" : "stray_fight_log", army, kingdom.GetKingdomName(), army.name, city.GetCityName(), Men(army));
                if (!gone) return true;
                CorpsSystem.Settle(city, army.corps.population);
                Merchants.Give(city, army.purse);
                return false;
            default: return true;
        }
    }

    #endregion

    private static int Men(StrayArmy army) => Mathf.RoundToInt(army.corps.strength);
    private static string Who(StrayArmy army) => Leader(army) is { Exists: true } leader ? leader.Name : army.name;

    private static void Tell(Kingdom realm, string key, StrayArmy army, params object[] args) => Tell(realm, key, Leader(army), args);

    private static void Tell(Kingdom realm, string key, PersonView person, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        if (realm.GetEmpire() is { } empire && !empire.isRekt()) EventRecorder.Record(empire, text, person, realm);
        else EventRecorder.Record(realm, text, person);
        FrontSystem.Log(realm, text);
        TranslateHelper.LogEventMessage(text, realm);
        LogService.LogInfo($"{Tag} {text}");
    }
}
