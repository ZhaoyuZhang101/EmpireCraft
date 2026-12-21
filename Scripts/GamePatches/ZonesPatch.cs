using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GamePatches;
using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GameClassExtensions;

public class ZonesPatch:GamePatch
{
    // Prevent a malformed original-game zone from failing the same city every AI tick.
    private static readonly HashSet<City> _invalidZoneClaimCities = new();

    public ModDeclare declare { get; set; }
    public void Initialize()
    {
        new Harmony(nameof(GetCurrentMapBorderMode)).Patch(
            AccessTools.Method(typeof(Zones), nameof(Zones.getCurrentMapBorderMode)),
            prefix: new HarmonyMethod(GetType(), nameof(GetCurrentMapBorderMode))
        );

        new Harmony(nameof(CanBeClaimedByCityPrefix)).Patch(
            AccessTools.Method(typeof(TileZone), nameof(TileZone.canBeClaimedByCity)),
            prefix: new HarmonyMethod(GetType(), nameof(CanBeClaimedByCityPrefix)),
            finalizer: new HarmonyMethod(GetType(), nameof(CanBeClaimedByCityFinalizer))
        );
    }
    
    public static bool GetCurrentMapBorderMode(bool pCheckOnlyOption, ref MetaType __result)
    {
        if (Zones.showCultureZones(pCheckOnlyOption))
        {
            __result = MetaType.Culture;
            return false;
        }
        if (Zones.showKingdomZones(pCheckOnlyOption))
        {
            __result = MetaType.Kingdom;
            return false;
        }
        if (Zones.showClanZones(pCheckOnlyOption))
        {
            __result = MetaType.Clan;
            return false;
        }
        if (Zones.showAllianceZones(pCheckOnlyOption))
        {
            __result = MetaType.Alliance;
            return false;
        }
        if (Zones.showCityZones(pCheckOnlyOption))
        {
            __result = MetaType.City;
            return false;
        }
        if (Zones.showSpeciesZones(pCheckOnlyOption))
        {
            __result = MetaType.Subspecies;
            return false;
        }
        if (Zones.showFamiliesZones(pCheckOnlyOption))
        {
            __result = MetaType.Family;
            return false;
        }
        if (Zones.showLanguagesZones(pCheckOnlyOption))
        {
            __result = MetaType.Language;
            return false;
        }
        if (Zones.showReligionZones(pCheckOnlyOption))
        {
            __result = MetaType.Religion;
            return false;
        }
        if (Zones.showArmyZones(pCheckOnlyOption))
        {
            __result = MetaType.Army;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.empire.isActive(pCheckOnlyOption))
        {
            __result = MetaTypeExtension.Empire;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.kingdomTitle.isActive(pCheckOnlyOption))
        {
            __result = MetaTypeExtension.KingdomTitle;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.ideology?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Ideology;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.nation?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Nation;
            return false;
        }
        // 财富图层用自己的铭牌(只写城市国库数额，见 EmpireCraftNamePlateLibrary plate_wealth)
        if (EmpireCraftMetaTypeLibrary.wealth?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Wealth;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.mineral?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Mineral;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.edification?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Edification;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.governance?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Governance;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.cityView?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.CityView;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.tianxia?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Tianxia;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.market?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Market;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.fief?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Fief;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.gentry?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Gentry;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.aiRealm?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.AiRealm;
            return false;
        }
        if (EmpireCraftMetaTypeLibrary.socialClass?.isActive(pCheckOnlyOption) == true)
        {
            __result = MetaTypeExtension.Class;
            return false;
        }
        __result = MetaType.City;
        return false;
    }

    public static bool CanBeClaimedByCityPrefix(TileZone __instance, City pCity, ref bool __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pCity)) return true;
        if (!CityExpansionPatch.CanClaimZone(pCity, __instance))
        {
            __result = false;
            return false;
        }
        if (pCity != null && !_invalidZoneClaimCities.Contains(pCity))
            return true;

        __result = false;
        return false;
    }

    public static Exception CanBeClaimedByCityFinalizer(City pCity, Exception __exception, ref bool __result)
    {
        if (!(__exception is NullReferenceException))
            return __exception;

        if (pCity != null)
            _invalidZoneClaimCities.Add(pCity);

        __result = false;
        return null;
    }
}
