using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 冒名宗室、遗民复国(用户 2026-12-22 "继续做后面几条末年设定"，选了"冒名宗室、遗民复国")：
//   · 起事打出前朝旗号的(见 RealmNamingSystem.TryRaiseBanner)，为首的有几成自称前朝之后：真是那一族的血脉就是真宗室，不然是冒名；
//   · 前朝亡了几年到几十年里，遗民每年有机会在前朝故地起事复国：前朝的族人还有活着住在本朝境内的，几成由真宗室出面，
//     不然由人冒名；异族入主、本朝末世时更容易；起事的号称"复某军"(华夏一线，见 rebel_banner_army)；
//   · 真宗室号召力大，冒名的小一些；冒名的每年有机会被揭穿(前朝还有真血脉在世更容易)，揭穿了部众散去几成。
// 数在 LateDynastyRules.json 的 pretender 一节。年结(见 LateDynasty)，只在主线程
public static class PretenderSystem
{
    private static LateDynastyRules.PretenderRules Rules => LateDynastyRules.Config.pretender;

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    private static SpecificClan ClanById(long id) =>
        id < 0 ? null : SpecificClanManager._specificClans?.FirstOrDefault(clan => clan != null && clan.id == id);

    private static string DynastyName(SpecificClan clan) => EmpireCoreManager.NormalizeCoreName(clan?.empire_name ?? "");

    private static bool HeirAlive(SpecificClan clan) => clan != null && KinRoster.Lineage(clan).Any(person => person != null);

    // 打出前朝旗号起事(见 RealmNamingSystem.TryRaiseBanner)：为首的几成自称前朝之后
    public static void OnBanner(Kingdom rebels, Empire origin, SpecificClan clan)
    {
        if (!Rules.enabled || rebels?.data == null || clan == null || UnityEngine.Random.value >= Rules.claim) return;
        PersonView leader = rebels.RulerPerson();
        if (!leader.Exists) return;
        bool real = SpecificClanManager.SameLineage(FactionPeople.ClanOf(leader), clan);
        Mark(rebels, clan, real);
        string text = string.Format(LM.Get(real ? "pretender_real_history" : "pretender_claim_history"), leader.Name, DynastyName(clan));
        if (origin != null && !origin.isRekt()) EventRecorder.Record(origin, text, leader, rebels);
        else EventRecorder.Record(rebels, text, leader);
    }

    private static void Mark(Kingdom rebels, SpecificClan clan, bool real)
    {
        var data = rebels.GetOrCreate();
        data.pretender_clan_id = clan.id;
        data.pretender_real = real;
        data.pretender_exposed = false;
    }

    public static void Yearly(Empire empire)
    {
        if (!Rules.enabled || empire?.data == null || empire.CoreKingdom == null || !DynasticCycleSystem.Applies(empire)) return;
        Expose(empire);
        Rise(empire);
    }

    // 本朝境内最近亡的那一朝：亡了 years_min~years_max 年、名号没人在用、血脉没在别处当皇帝，故地有城在本朝手里
    private static (SpecificClan clan, EmpireCore core, int years) Fallen(Empire empire)
    {
        SpecificClan[] clans;
        try { clans = SpecificClanManager._specificClans.ToArray(); }
        catch { return (null, null, 0); }
        SpecificClan best = null;
        EmpireCore bestCore = null;
        foreach (SpecificClan clan in clans)
        {
            if (clan == null || !clan.HasHistoryEmpire() || clan.empire_fall_timestamp < 0d) continue;
            if (best != null && clan.empire_fall_timestamp <= best.empire_fall_timestamp) continue;
            int years = Date.getYearsSince(clan.empire_fall_timestamp);
            if (years < Rules.years_min || years > Rules.years_max) continue;
            if (SpecificClanManager.SameLineage(empire.EmpireSpecificClan, clan)) continue;
            string name = DynastyName(clan);
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name, empire.GetEmpireName(), StringComparison.Ordinal)) continue;
            EmpireCore core = RealmNamingSystem.AncestralCore(clan);
            if (core == null || !EmpireCoreManager.GetCities(core).Any(city => Alive(city) && city.kingdom?.GetEmpire() == empire)) continue;
            if (ModClass.EMPIRE_MANAGER.Any(other => other?.data != null && !other.isRekt() && !other.IsArchived() &&
                                                     SpecificClanManager.SameLineage(other.EmpireSpecificClan, clan))) continue;
            best = clan;
            bestCore = core;
        }
        return best == null ? (null, null, 0) : (best, bestCore, Date.getYearsSince(best.empire_fall_timestamp));
    }

    // 遗民复国
    private static void Rise(Empire empire)
    {
        (SpecificClan clan, EmpireCore core, int years) = Fallen(empire);
        if (clan == null) return;
        // 复这一朝的兵还在和本朝打着，不另起
        if (empire.CoreKingdom.getWars().Any(war => war?.main_attacker is Kingdom rebel && rebel.data != null && !rebel.isRekt() &&
                                                    rebel.GetOrCreate().pretender_clan_id == clan.id)) return;
        List<City> homeland = EmpireCoreManager.GetCities(core)
            .Where(city => Alive(city) && city.kingdom?.GetEmpire() == empire && city.kingdom.capital != city).ToList();
        if (homeland.Count == 0) return;
        City old = World.world.cities.get(clan.capital_city_id);
        City site = homeland.Contains(old) ? old : homeland.OrderByDescending(CityPopulationSystem.Households).First();
        bool foreign = ForeignLandSystem.IsForeign(site, empire);
        if (UnityEngine.Random.value >= Rules.RiseChance(years, foreign, DynasticCycleSystem.InCrisis(empire))) return;
        // 真宗室：前朝族人有成年的住在本朝境内，几成由他出面，就在他住的城起事
        PersonView heir = default;
        if (UnityEngine.Random.value < Rules.real_share)
            foreach (var person in KinRoster.Lineage(clan))
            {
                if (person == null || !KinRoster.Adult(person)) continue;
                City home = KinRoster.CityOf(person);
                if (!Alive(home) || home.kingdom?.GetEmpire() != empire || home.kingdom.capital == home) continue;
                PersonView view = PersonView.Of(person);
                if (!view.Alive || KingdomRulers.IsRuler(view)) continue;
                heir = view;
                site = home;
                break;
            }
        bool real = heir.Exists;
        // 避祸改了姓的真宗室出面，当场复本姓号召(见 LineageBook)
        if (real) LineageBook.Reclaim(heir.Identity?._specificClan);
        string dynasty = DynastyName(clan);
        Kingdom rebel = LateDynasty.Raise(site, heir, "rebellion_reason_restore",
            string.Format(LM.Get("pretender_rising_detail"), dynasty), real ? Rules.real_bonus : Rules.fake_bonus,
            real ? "pretender_rising_real_history" : "pretender_rising_history");
        if (rebel == null) return;
        Mark(rebel, clan, real);
        if (RealmNamingSystem.IsHuaxia(rebel))
        {
            var data = rebel.GetOrCreate();
            data.rebel_banner_name = dynasty;
            data.rebel_banner_core_id = core.id;
            data.rebel_banner_clan_id = clan.id;
            rebel.data.name = string.Format(LM.Get("rebel_banner_army"), dynasty).UseLocalizedNameSeparator();
        }
        LogService.LogInfo($"[EmpireCraft][复国] {empire.data.name} {site.GetCityName()} 起事复{dynasty}({(real ? "真宗室" : "冒名")})");
    }

    // 冒名的被揭穿：在和本朝打仗的叛军里找
    private static void Expose(Empire empire)
    {
        foreach (War war in empire.CoreKingdom.getWars().ToList())
        {
            Kingdom rebel = war?.main_attacker;
            if (rebel?.data == null || rebel.isRekt()) continue;
            var data = rebel.GetOrCreate();
            if (data.pretender_clan_id < 0 || data.pretender_real || data.pretender_exposed) continue;
            SpecificClan clan = ClanById(data.pretender_clan_id);
            // 前朝谱牒可考的更容易揭穿(见 LineageBook)
            if (UnityEngine.Random.value >= Rules.ExposeChance(HeirAlive(clan)) * LineageBook.PretenderFactor(clan)) continue;
            data.pretender_exposed = true;
            foreach (var corps in CorpsSystem.Of(rebel).ToList())
                CorpsSystem.Casualties(corps, corps.strength * Rules.expose_loss);
            PersonView leader = rebel.RulerPerson();
            EventRecorder.Record(empire, string.Format(LM.Get("pretender_exposed_history"), leader.Exists ? leader.Name : rebel.GetKingdomName(),
                DynastyName(clan)), leader, rebel);
        }
    }
}
