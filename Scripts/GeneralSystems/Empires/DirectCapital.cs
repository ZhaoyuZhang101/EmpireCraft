using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 自选都城：帝国境内点哪座城，都城当场迁到哪座，不看权威、不立决议、不征工役(要走朝议的见 Decisions/RulerDecrees)。
//   · 中央直辖的城都能去；成员国的城先划归中央再迁，做法同还于旧都(见 CoreCapitalRestorationSystem)；
//   · 不归帝国的王国只在本国的城里挑；
//   · 去不了的：被占着、在代管里的城，成员只剩的那一座城，正与中央交战或起事的成员的城；
//     霸府时局里诸镇的城朝廷要不来；朝廷寄居在别人那里、名下没有城的，没有都可迁。
public static class DirectCapital
{
    private static bool Alive(Kingdom realm) => realm?.data != null && !realm.isRekt() && !realm.wild;

    // 这座城归谁的朝廷定都：帝国里的归中央，别的归本国
    public static Kingdom CourtOf(City city)
    {
        Kingdom owner = city?.kingdom;
        if (!Alive(owner)) return null;
        Kingdom core = Realm(owner)?.CoreKingdom;
        return Alive(core) ? core : owner;
    }

    private static Empire Realm(Kingdom kingdom)
    {
        Empire empire = kingdom?.GetEmpire();
        return empire?.data == null || empire.isRekt() || empire.IsArchived() ? null : empire;
    }

    public static bool CanMove(Kingdom realm, City city)
    {
        if (!Alive(realm) || realm.capital == null || city?.data == null || city.isRekt() || city == realm.capital) return false;
        if (city.GetOrCreate().OccupiedStatus?.Count > 0 || WartimeCustodySystem.InCustody(city)) return false;
        Kingdom owner = city.kingdom;
        if (owner == realm) return true;
        Empire empire = Realm(realm);
        if (empire == null || empire.CoreKingdom != realm || !Alive(owner) || Realm(owner) != empire) return false;
        return owner.cities.Count > 1 && !HegemonCourt.Figurehead(empire) &&
               !owner.isInWarWith(realm) && !owner.IsFactionRebelling() && !owner.IsLocalRebelling();
    }

    // 能去的城：中央直辖的在前，人口多的在前
    public static List<City> Seats(Kingdom realm)
    {
        Empire empire = Realm(realm);
        IEnumerable<Kingdom> realms = empire != null && empire.CoreKingdom == realm ? empire.kingdoms_list.Where(Alive) : new[] { realm };
        return realms.SelectMany(kingdom => kingdom.cities).Where(city => CanMove(realm, city)).Distinct()
            .OrderBy(city => city.kingdom == realm ? 0 : 1).ThenByDescending(city => city.getPopulationPeople()).ThenBy(city => city.data.id).ToList();
    }

    public static bool Move(Kingdom realm, City city)
    {
        if (!CanMove(realm, city)) return false;
        Kingdom owner = city.kingdom;
        if (owner != realm)
        {
            city.joinAnotherKingdom(realm);
            if (city.kingdom != realm) return false;
        }
        City old = realm.capital;
        Empire court = Realm(realm);
        if (court != null && court.CoreKingdom != realm) court = null;
        if (!Settle(realm, court, city)) return false;
        string line = string.Format(LM.Get("empire_move_capital_history"), court != null ? court.GetEmpireFullName() : realm.GetKingdomName(), city.GetCityName());
        if (court != null) EventRecorder.Record(court, line);
        else EventRecorder.Record(realm, line);
        LogService.LogInfo($"[EmpireCraft][迁都] {realm.GetKingdomName()} 迁都 {city.GetCityName()}(旧都 {old?.GetCityName()}，原属 {owner.GetKingdomName()})");
        return true;
    }

    // 迁都落定(奉诏迁都也走这里)：京师记录、旧都记作前都、锚定、行政区随都城走。court 只在 realm 是帝国中央时给
    internal static bool Settle(Kingdom realm, Empire court, City target)
    {
        City old = realm.capital;
        EmpireCore core = court == null ? null : EmpireCoreManager.Get(court);
        if (core != null)
        {
            // 帝国中央：京师的记录跟着改(不改的话下个月"还于旧都"又迁回去)，旧都记作前都(多京里排头一个陪京)
            if (old != null && old != target) core.former_capital = old.data.id;
            else if (core.former_capital == target.data.id) core.former_capital = -1L;
            core.SetCoreCapital(target);
        }
        realm.GetOrCreate().decreed_capital = target.data.id;
        realm.setCapital(target);
        if (realm.capital != target) return false;
        if (court != null)
        {
            CoreCapitalRestorationSystem.AlignAdministration(court, realm, target);
            MultiCapitalSystem.Yearly(court);
        }
        AdministrativeControlSystem.Refresh(realm);
        PureMapPatch.Redraw(target);
        if (old != null) PureMapPatch.Redraw(old);
        return true;
    }
}
