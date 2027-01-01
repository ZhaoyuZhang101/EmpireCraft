using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方几种文化之间的关系，数值见 WesternSphereRules：
//   · 东西教会：希腊、斯拉夫偏向皇帝兼管的正教会，罗马、日耳曼、法兰克、维京偏向教廷(分裂、随从在 ReligionSchismSystem，
//     平日改宗在 ReligionConversionSystem)。只是偏向，挨着教廷诸国的斯拉夫国照样可以奉教廷；
//   · 罗马正统：东边握罗马名号的(见 WesternTitles.InRomeLine)与西边握普世之名的互不承认，好感大减；
//   · 向东拓殖：日耳曼城的平民迁往相邻的斯拉夫城。本国境内的一直迁，斯拉夫君主招徕的迁到三成为止；
//     迁去的人带着自己的文化，城里文化照人口慢慢变(见 CultureService.ApplyPopulationPressure)。
public static class WesternSpheres
{
    private const string Settler = "Germanic", Local = "Slavonic";
    private static WesternSphereRules Rules => WesternSphereRules.Config;

    public static int Lean(Kingdom kingdom) => WesternSphereRules.Lean(CultureService.GetRealmCulture(kingdom));

    public static float ChurchPull(Kingdom realm, Religion candidate) => candidate?.data == null
        ? 1f
        : Rules.ChurchPull(Lean(realm), candidate.GetOrCreate().Caesaropapist, ReligionFaith.IsPapal(candidate));

    #region 罗马正统

    private static Empire Reigning(Kingdom core) =>
        core?.GetEmpire() is { } empire && empire.data != null && empire.CoreKingdom == core && !WesternTitles.StyledAsKingdom(empire) ? empire : null;

    internal static bool EastRome(Empire empire) => empire != null && Lean(empire.CoreKingdom) > 0 && WesternTitles.InRomeLine(empire);
    private static bool WestRome(Empire empire) => empire != null && Lean(empire.CoreKingdom) < 0 && RealmNamingSystem.HoldsUniversal(empire);

    public static int RomeOpinion(Kingdom main, Kingdom target)
    {
        Empire own = Reigning(main), other = own == null ? null : Reigning(target);
        if (other == null || own == other) return 0;
        return Rules.Rivalry(EastRome(own), WestRome(own), EastRome(other), WestRome(other), DiplomacyLedger.Allied(main, target));
    }

    // 东边握罗马名号的与西边的普世皇帝同用一个名：各称各的，不照"同名相争"逼谁改名(见 RealmNamingSystem.Contest)
    public static bool RomeTwin(Empire empire, string name) =>
        EastRome(Reigning(empire?.CoreKingdom)) && ModClass.EMPIRE_MANAGER.Any(other => other != empire && other?.data != null && !other.isRekt() &&
            !other.IsArchived() && string.Equals(other.GetEmpireName(), name, StringComparison.Ordinal) && WestRome(Reigning(other.CoreKingdom)));

    // 两位罗马皇帝头一回并立，各记一笔
    private static void YearlyRome()
    {
        List<Empire> empires = ModClass.EMPIRE_MANAGER.Where(empire => empire?.data != null && !empire.isRekt() && !empire.IsArchived()).ToList();
        Empire west = empires.FirstOrDefault(empire => WestRome(Reigning(empire.CoreKingdom)));
        if (west == null) return;
        foreach (Empire east in empires)
        {
            if (!EastRome(Reigning(east.CoreKingdom)) || east.data.west_rome_rival == west.data.id) continue;
            east.data.west_rome_rival = west.data.id;
            string text = string.Format(LM.Get("west_two_romes"), east.GetEmpireFullName(), east.CoreKingdom.capital?.GetCityName() ?? "",
                west.GetEmpireFullName(), west.CoreKingdom.capital?.GetCityName() ?? "");
            east.RecordHistory(directContent: text, kingdomId: east.CoreKingdom.id);
            west.RecordHistory(directContent: text, kingdomId: west.CoreKingdom.id);
            TranslateHelper.LogEventMessage(text, east.CoreKingdom);
        }
    }

    #endregion

    #region 向东拓殖

    private static bool Alive(City city) => city?.data != null && !city.isRekt() && city.kingdom?.data != null && !city.kingdom.isRekt() && !city.kingdom.wild;

    private static Kingdom Realm(Kingdom kingdom) => kingdom?.GetEmpire()?.CoreKingdom ?? kingdom;

    private static void YearlySettlement()
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled) return;
        foreach (City city in World.world.cities.list.ToList())
        {
            if (!Alive(city) || city.neighbours_cities == null || CultureService.GetMainCulture(city, initialize: false) != Local) continue;
            Kingdom realm = Realm(city.kingdom);
            if (StateModernization.IsModernPower(realm)) continue;
            City source = null;
            float best = 0f;
            bool own = false;
            foreach (City near in city.neighbours_cities)
            {
                if (!Alive(near) || CultureService.GetMainCulture(near, initialize: false) != Settler) continue;
                Kingdom from = Realm(near.kingdom);
                bool same = from == realm;
                if (own && !same || !same && from.isInWarWith(realm)) continue;
                float people = CityPopulationSystem.CivilianBackground(near);
                if (same == own && people <= best) continue;
                source = near;
                best = people;
                own = same;
            }
            // 日耳曼人治下的斯拉夫城一直迁；斯拉夫君主招徕的不进都城，迁到三成为止
            bool ruled = own && CultureService.GetRealmCulture(realm) == Settler;
            if (source == null || !ruled && city.kingdom.capital == city) continue;
            if (UnityEngine.Random.value >= (ruled ? Rules.settle_own_yearly : Rules.settle_invited_yearly)) continue;
            float moving = Rules.Settlers(ruled, best, CityPopulationSystem.GetTotal(city), CultureService.GetCultureShare(city, Settler));
            if (moving < 1f || CityPopulationSystem.TransferCivilianBackground(source, city, moving) <= 0f) continue;
            var data = realm.GetOrCreate();
            if (data.west_settlers_came) continue;
            data.west_settlers_came = true;
            string text = string.Format(LM.Get(own ? "west_settlers_ruled" : "west_settlers_invited"), realm.GetKingdomName(), source.GetCityName(), city.GetCityName());
            TranslateHelper.LogEventMessage(text, realm);
            LogService.LogInfo($"[EmpireCraft][西方] 向东拓殖：{text}");
        }
    }

    #endregion

    public static void Yearly()
    {
        YearlyRome();
        YearlySettlement();
    }
}
