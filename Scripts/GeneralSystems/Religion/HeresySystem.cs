using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 异端与宗教裁判(用户 2026-12-30 选定)：有教廷的教会里，时不时冒出一支不服教廷的异端。它不是另一个宗教，
// 各城照旧奉原来的教会，只记信众占几成(见 HeresyMovement)。
//   · 多半起于大学、特许市镇、闹大疫、离圣地远的城；教权越低、教会分裂时越容易，再一城一城传给邻城；
//   · 各国(帝国按中央)自拿主意：设宗教裁判——年年压下去，罚没入库，城里不安、大学出人少，信徒外逃把异端带去邻国，逼急了举事；
//     或是庇护——异端长得快，教权受损，日久遭绝罚、招来讨伐异端的圣战；信仰自由的国家两样都不做；
//   · 圣战打赢，异端大半瓦解，庇护者改设宗教裁判；
//   · 传得久、占城多的，催着宗教改革提早到来，改革者多半就出在这些城，改革一起它们跟着改奉(见 PapacySystem.TrySpark)。
// 数值在 HeresyRules.json。每年一次，跟着宗教年结(ReligiousTension)分帧做，只在主线程
public static class HeresySystem
{
    private static HeresyRules Rules => HeresyRules.Config;
    public static HeresyWorld Book { get; private set; } = new();

    public static void Load(HeresyWorld saved) => Book = saved ?? new HeresyWorld();
    public static HeresyWorld Save() => Book.movements.Count == 0 && Book.realms.Count == 0 ? null : Book;
    public static void ResetWorldState() => Book = new HeresyWorld();

    #region 查询

    private static double Now => World.world.getCurWorldTime();
    private static float Since(double at) => at < 0d || at > Now ? at < 0d ? 1000f : 0f : Date.getYearsSince(at);

    public static IEnumerable<HeresyMovement> Active(Religion religion) => religion?.data == null
        ? Enumerable.Empty<HeresyMovement>()
        : Book.movements.Where(movement => movement.end == HeresyMovement.Active && movement.religion_id == religion.data.id);

    // 城里最盛的一支、几成
    public static (HeresyMovement movement, float strength) In(City city)
    {
        HeresyMovement best = null;
        float most = 0f;
        if (!Rules.enabled || city?.data == null) return (null, 0f);
        foreach (HeresyMovement movement in Book.movements)
        {
            if (movement.end != HeresyMovement.Active || !movement.cities.TryGetValue(city.data.id, out float strength) || strength <= most) continue;
            best = movement;
            most = strength;
        }
        return (best, most);
    }

    public static int Stance(Kingdom kingdom) => Rules.enabled && PapacySystem.Realm(kingdom) is { } realm && Book.realms.TryGetValue(realm.id, out HeresyRealm state)
        ? state.stance : HeresyRealm.None;

    // 一国(帝国按全体成员)的城平均有几成人信异端
    public static float Share(Kingdom realm)
    {
        if (Book.movements.Count == 0 || realm?.data == null) return 0f;
        List<City> cities = ReligiousPersecution.Cities(realm);
        return cities.Count == 0 ? 0f : cities.Sum(city => In(city).strength) / cities.Count;
    }

    // 城的安定度另扣(见 LateDynasty.StabilityLoss)
    public static float StabilityLoss(City city)
    {
        if (Book.movements.Count == 0) return 0f;
        float strength = In(city).strength;
        return strength <= 0f ? 0f : Rules.Unrest(strength, Stance(city.kingdom) == HeresyRealm.Trial);
    }

    // 大学出人(见 AbbeySystem)：设了宗教裁判的国家，学者噤声
    public static float ScholarFactor(City city) => Book.realms.Count > 0 && Stance(city?.kingdom) == HeresyRealm.Trial ? Rules.scholar : 1f;

    // 悬停、教廷页：哪一支、几成
    public static string Text(City city)
    {
        (HeresyMovement movement, float strength) = In(city);
        return movement == null ? null : string.Format(LM.Get("heresy_city_value"), movement.name, Mathf.Max(1, Mathf.RoundToInt(strength * 100f)));
    }

    #endregion

    #region 接宗教改革

    public static bool Ripe(Religion religion) => Rules.enabled && Active(religion).Any(movement => Rules.Ripe(Since(movement.began_at), movement.cities.Count));
    public static float SparkWeight(City city) => Rules.SparkWeight(In(city).strength);
    // alone：没有别的缘由，单凭异端催出来的
    public static float SparkBoost(Religion religion, bool alone) => alone ? Rules.spark_early : Ripe(religion) ? Rules.spark_boost : 1f;

    // 改革者立了新教会：异端盛的城跟着改奉，起于其中的那一支就此并入
    public static void OnReformed(Religion old, Religion church, City seat)
    {
        if (!Rules.enabled || old?.data == null || church?.data == null) return;
        foreach (HeresyMovement movement in Active(old).ToList())
        {
            City holy = PapacySystem.HolyCity(old);
            List<City> ready = movement.cities.Where(pair => pair.Value >= Rules.convert_from).OrderByDescending(pair => pair.Value)
                .Select(pair => Merchants.CityOf(pair.Key))
                .Where(city => city != null && city != holy && city.religion == old && PapacySystem.ReformableRealm(city.kingdom)).Take(Rules.convert_most).ToList();
            if (ready.Count == 0 && !movement.cities.ContainsKey(seat.data.id)) continue;
            foreach (City city in ready) BackgroundReligionSystem.Convert(city, church, old);
            End(movement, HeresyMovement.Reformed);
            Tell(seat.kingdom, old, ReligionChronicle.KindSchism, "heresy_reformed_log", movement.name, church.name, ready.Count);
        }
    }

    #endregion

    #region 圣战

    // 讨伐庇护异端的国家(见 PapacySystem.FindTarget)
    public static Kingdom CrusadeTarget(Religion religion, float authority)
    {
        if (!Rules.enabled || !Active(religion).Any()) return null;
        foreach (KeyValuePair<long, HeresyRealm> pair in Book.realms)
        {
            if (pair.Value.stance != HeresyRealm.Shelter || Merchants.Realm(pair.Key) is not { } realm || realm.religion != religion || PapacySystem.Realm(realm) != realm) continue;
            if (Rules.Crusades(Since(pair.Value.since), Share(realm), authority)) return realm;
        }
        return null;
    }

    // 讨伐异端的圣战打完：攻方赢了，守方与攻方境内的异端大半瓦解，庇护者改设宗教裁判
    public static void OnCrusadeEnded(Religion religion, Kingdom target, IEnumerable<Kingdom> attackers, bool won)
    {
        if (!Rules.enabled || !won || target == null || !Book.realms.TryGetValue(target.id, out HeresyRealm state) || state.stance != HeresyRealm.Shelter) return;
        var held = new HashSet<Kingdom>(attackers.Where(Merchants.Alive).Select(PapacySystem.Realm)) { target };
        foreach (HeresyMovement movement in Active(religion))
            foreach (long id in movement.cities.Keys.ToList())
                if (Merchants.CityOf(id) is { } city && held.Contains(PapacySystem.Realm(city.kingdom))) movement.cities[id] *= Rules.crusade_left;
        if (!Merchants.Alive(target)) Book.realms.Remove(target.id);
        else Set(target, HeresyRealm.Trial, "heresy_crushed_log", target.GetKingdomName());
    }

    #endregion

    #region 每年

    public static void YearlyPass()
    {
        if (!Rules.enabled || World.world?.religions == null) return;
        foreach (Religion religion in World.world.religions.ToList())
        {
            if (!Applies(religion)) continue;
            Prune(religion);
            Rise(religion);
            foreach (HeresyMovement movement in Active(religion).ToList()) Step(religion, movement);
        }
        // 教会没了教廷、不再是本土正教的，这一支不再单论
        foreach (HeresyMovement movement in Book.movements.Where(movement => movement.end == HeresyMovement.Active).ToList())
            if (!Applies(World.world.religions.get(movement.religion_id))) End(movement, HeresyMovement.Stamped);
        Book.movements.RemoveAll(movement => movement.end != HeresyMovement.Active && Since(movement.ended_at) > Rules.rise_gap * 2);
        foreach (long id in Book.realms.Keys.ToList())
            if (Merchants.Realm(id) is not { } realm || PapacySystem.Realm(realm) != realm) Book.realms.Remove(id);
        foreach (Kingdom realm in Touched()) Decide(realm);
    }

    private static bool Applies(Religion religion) => religion?.data != null && !religion.isRekt() && ReligionFaith.IsPapal(religion) &&
        ReligionSphere.IsNative(religion) && !ReligionSphere.IsLocalChurch(religion) && PapacySystem.Papacy(religion) != null;

    // 有异端的，与先前拿过主意的
    private static List<Kingdom> Touched() => Book.movements.Where(movement => movement.end == HeresyMovement.Active).SelectMany(movement => movement.cities.Keys)
        .Select(id => PapacySystem.Realm(Merchants.CityOf(id)?.kingdom)).Concat(Book.realms.Keys.Select(Merchants.Realm))
        .Where(realm => Merchants.Alive(realm) && realm.hasReligion()).Distinct().ToList();

    // 城没了、改奉了别的教会的，不再算
    private static void Prune(Religion religion)
    {
        foreach (HeresyMovement movement in Active(religion))
            foreach (long id in movement.cities.Keys.ToList())
                if (Merchants.CityOf(id) is not { } city || city.kingdom.wild || city.religion != religion) movement.cities.Remove(id);
    }

    private static void Rise(Religion religion)
    {
        double last = Book.movements.Where(movement => movement.religion_id == religion.data.id).Select(movement => movement.began_at).DefaultIfEmpty(-1d).Max();
        if (!Rules.Rises(PapacySystem.Authority(religion), PapacySystem.ActiveSchism(religion) != null, Active(religion).Count(), Since(last), UnityEngine.Random.value)) return;
        City holy = PapacySystem.HolyCity(religion), best = null;
        float size = Mathf.Max(1f, Mathf.Max(MapBox.width, MapBox.height)), most = 0f;
        foreach (City city in World.world.cities.list)
        {
            if (!Merchants.Alive(city) || city.kingdom.wild || city.religion != religion || city == holy || In(city).movement != null || !PapacySystem.ReformableRealm(city.kingdom)) continue;
            float far = holy == null ? 0f : Merchants.Distance(city, holy) / size * 2f;
            float appeal = Rules.Appeal(city.CountLivingPopulation(), AbbeySystem.School(city) != null, TownCharterSystem.Charter(city) != MerchantRules.None,
                city.GetOrCreate().plague > 0f, far) * UnityEngine.Random.Range(0.5f, 1.5f);
            if (appeal <= most) continue;
            best = city;
            most = appeal;
        }
        if (best != null) Found(religion, best);
    }

    private static HeresyMovement Found(Religion religion, City city)
    {
        var movement = new HeresyMovement
        {
            id = Book.next_id++, name = string.Format(LM.Get("heresy_name"), city.GetCityName()), religion_id = religion.data.id, city_id = city.data.id, began_at = Now
        };
        movement.cities[city.data.id] = Rules.seed;
        Book.movements.Add(movement);
        Tell(city.kingdom, religion, ReligionChronicle.KindSchism, "heresy_rose_log", city.GetCityName(), movement.name, religion.name);
        return movement;
    }

    private static void Step(Religion religion, HeresyMovement movement)
    {
        float authority = PapacySystem.Authority(religion);
        var around = new Dictionary<City, float>();
        foreach (long id in movement.cities.Keys.ToList())
        {
            City city = Merchants.CityOf(id);
            if (city == null) continue;
            float strength = movement.cities[id];
            int stance = Stance(city.kingdom);
            float next = Rules.Next(strength, authority, AbbeySystem.School(city) != null, stance, stance == HeresyRealm.Trial ? Reach(city.kingdom) : 0f);
            if (next <= 0f) movement.cities.Remove(id);
            else movement.cities[id] = next;
            if (stance == HeresyRealm.Trial && Try(movement, religion, city, strength)) continue;
            foreach (City near in city.neighbours_cities ?? new HashSet<City>())
            {
                if (!Merchants.Alive(near) || near.kingdom.wild || near.religion != religion || movement.cities.ContainsKey(near.data.id)) continue;
                around.TryGetValue(near, out float sum);
                around[near] = sum + strength;
            }
        }
        City holy = PapacySystem.HolyCity(religion);
        int spread = 0;
        foreach (KeyValuePair<City, float> pair in around.OrderBy(_ => UnityEngine.Random.value))
        {
            if (spread >= Rules.cities_per_year) break;
            if (pair.Key == holy || !Rules.Spreads(pair.Value, Stance(pair.Key.kingdom), UnityEngine.Random.value)) continue;
            movement.cities[pair.Key.data.id] = Rules.seed;
            spread++;
        }
        if (movement.cities.Count > 0) return;
        End(movement, HeresyMovement.Stamped);
        Tell(Merchants.CityOf(movement.city_id)?.kingdom, religion, ReligionChronicle.KindSchism, "heresy_gone_log", movement.name);
    }

    private static float Reach(Kingdom kingdom)
    {
        Kingdom realm = PapacySystem.Realm(kingdom);
        return Rules.Reach(RoyalPower.Applies(realm) ? RoyalPower.Of(realm) : 70f);
    }

    // 宗教裁判在这座城审一年：罚没、外逃、逼急了举事；举了事的返回 true
    private static bool Try(HeresyMovement movement, Religion religion, City city, float strength)
    {
        Kingdom realm = PapacySystem.Realm(city.kingdom);
        long fine = Merchants.Take(city, Mathf.CeilToInt(CityPopulationSystem.FiscalHouseholds(city) * strength * Rules.seize_household));
        if (fine > 0L) realm.AddMoney(Merchants.Int(fine), TreasuryCategory.RecoveredFunds);
        if (Rules.Revolts(strength, UnityEngine.Random.value) && ReligiousTension.CanRevolt(city) && !Terminal.TerminalHost.Governs(city.kingdom))
        {
            string name = city.GetCityName();
            if (ReligiousTension.StartRevolt(city, "rebellion_reason_religion", movement.name, string.Format(LM.Get("religious_revolt_kingdom_name"), name),
                    string.Format(LM.Get("religious_revolt_war_name"), name), string.Format(LM.Get("heresy_revolt_history"), name, movement.name)))
            {
                Set(city.kingdom, HeresyRealm.Shelter, "heresy_revolt_log", movement.name, name, realm.GetKingdomName());
                return true;
            }
        }
        if (strength < Rules.flee_from) return false;
        City refuge = city.neighbours_cities?.Where(near => Merchants.Alive(near) && !near.kingdom.wild && near.religion == religion && PapacySystem.Realm(near.kingdom) != realm &&
                                                            Stance(near.kingdom) != HeresyRealm.Trial && !near.kingdom.isInWarWith(city.kingdom))
            .OrderByDescending(near => Stance(near.kingdom) == HeresyRealm.Shelter).FirstOrDefault();
        if (refuge == null || refuge == PapacySystem.HolyCity(religion)) return false;
        float moved = CityPopulationSystem.TransferCivilianBackground(city, refuge, CityPopulationSystem.CivilianBackground(city) * Rules.flee_share * strength);
        if (moved < 1f || movement.cities.ContainsKey(refuge.data.id)) return false;
        movement.cities[refuge.data.id] = Rules.seed;
        LogService.LogInfo($"[EmpireCraft][异端] {movement.name} 逃 {moved:0} 人，从 {city.GetCityName()} 到 {refuge.GetCityName()}");
        return false;
    }

    // 一国拿什么主意
    private static void Decide(Kingdom realm)
    {
        Religion religion = realm.religion;
        Book.realms.TryGetValue(realm.id, out HeresyRealm state);
        // 国教改了、行信仰自由的：都不管
        if (!Applies(religion) || ReligiousTension.FreeBelief(realm))
        {
            if (state != null) Book.realms.Remove(realm.id);
            return;
        }
        float share = Share(realm), authority = PapacySystem.Authority(religion);
        if (state != null && share > 0f) state.seen_at = Now;
        int stance = state?.stance ?? HeresyRealm.None;
        if (stance == HeresyRealm.Shelter) Scorned(realm, religion, state, authority);
        if (state != null && state.decreed_at >= 0d && Since(state.decreed_at) < Rules.decree_years) return;
        // 下旨撤掉的过了年限，重新照常拿主意
        if (state != null && stance == HeresyRealm.None) Book.realms.Remove(realm.id);
        if (stance != HeresyRealm.None && share <= 0f)
        {
            if (Rules.Closes(Since(state.seen_at >= 0d ? state.seen_at : state.since)))
                Set(realm, HeresyRealm.None, stance == HeresyRealm.Trial ? "heresy_closed_log" : null, realm.GetKingdomName());
            return;
        }
        if (stance == HeresyRealm.Trial) return;
        PersonView king = realm.RulerPerson();
        bool pious = king.Exists && (king.HasTrait("pious") || king.HasTrait("religious") || king.HasTrait("devout") || king.HasTrait("cleric"));
        bool see = PapacySystem.Realm(PapacySystem.Papacy(religion)) == realm, quarrel = Quarrel(realm);
        if (stance == HeresyRealm.None && !see && Rules.Shelters(share, pious, quarrel, UnityEngine.Random.value))
            Set(realm, HeresyRealm.Shelter, "heresy_shelter_log", realm.GetKingdomName(), Main(realm)?.name ?? "");
        // 正庇护着的，换了虔诚的君主才回头
        else if ((stance == HeresyRealm.None || pious) && Rules.Opens(share, authority, pious, see, quarrel, UnityEngine.Random.value))
            Set(realm, HeresyRealm.Trial, "heresy_trial_log", realm.GetKingdomName(), Main(realm)?.name ?? "");
    }

    private static bool Quarrel(Kingdom realm) => realm.GetEmpire() is { } empire && PapacySystem.Applies(empire) && (PapacySystem.IsExcommunicated(empire) || PapacySystem.InContest(empire));

    private static HeresyMovement Main(Kingdom realm) => ReligiousPersecution.Cities(realm).Select(In).Where(found => found.movement != null)
        .GroupBy(found => found.movement).OrderByDescending(group => group.Sum(found => found.strength)).FirstOrDefault()?.Key;

    // 庇护异端的：教权受损，日久遭绝罚
    private static void Scorned(Kingdom realm, Religion religion, HeresyRealm state, float authority)
    {
        PapacySystem.AddAuthority(religion, -Rules.shelter_authority);
        Empire empire = realm.GetEmpire();
        if (empire == null || !PapacySystem.Applies(empire) || PapacySystem.ReligionOf(empire) != religion || PapacySystem.IsExcommunicated(empire) || PapacySystem.IsHolySee(empire)) return;
        if (Rules.Bans(Since(state.since), authority, UnityEngine.Random.value)) PapacySystem.Excommunicate(empire, PapacySystem.State(empire), "papal_ban_reason_heresy");
    }

    private static void Set(Kingdom realm, int stance, string key, params object[] args)
    {
        realm = PapacySystem.Realm(realm);
        if (stance == HeresyRealm.None) Book.realms.Remove(realm.id);
        else Book.realms[realm.id] = new HeresyRealm { stance = stance, since = Now, seen_at = Now };
        if (key != null) Tell(realm, realm.religion, ReligionChronicle.KindConversion, key, args);
    }

    private static void End(HeresyMovement movement, int end)
    {
        movement.end = end;
        movement.ended_at = Now;
        movement.cities.Clear();
    }

    private static void Tell(Kingdom realm, Religion religion, int kind, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        if (realm != null) TranslateHelper.LogEventMessage(text, realm);
        if (religion != null) ReligionChronicle.Record(religion, kind, text);
        LogService.LogInfo($"[EmpireCraft][异端] {text}");
    }

    #endregion

    #region 下旨

    // 教廷页"设宗教裁判/撤宗教裁判"：做不成的缘由(文案键)，能做为空
    public static string DecreeBlocker(Kingdom realm) => !Rules.enabled ? "heresy_blocked_off" : !Applies(realm?.religion) ? "heresy_blocked_faith"
        : ReligiousTension.FreeBelief(realm) ? "heresy_blocked_free" : null;

    public static bool Decree(Kingdom realm)
    {
        if (DecreeBlocker(realm) != null) return false;
        bool lift = Stance(realm) == HeresyRealm.Trial;
        Set(realm, lift ? HeresyRealm.None : HeresyRealm.Trial, lift ? "heresy_closed_log" : "heresy_opened_log", realm.GetKingdomName());
        // 撤了的也记着，免得转年又自己设起来
        if (lift) Book.realms[realm.id] = new HeresyRealm { since = Now, seen_at = Now };
        Book.realms[realm.id].decreed_at = Now;
        return true;
    }

    #endregion
}
