using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GodPowers;

public static class AddProvinceButton
{
    public static void init()
    {
        PowerLibrary powerLib = AssetManager.powers;
        powerLib.add(new GodPower
        {
            id = "add_province",
            name = "add_province",
            click_action = add_create_action
        });
    }

    private static bool add_create_action(WorldTile pTile, string pPower)
    {
        City city = pTile.zone.city;
        if (city.isRekt() || city.isNeutral()) return PowerTip.Fail("power_need_city");
        if (ConfigData.selected_cityA == null)
        {
            ConfigData.selected_cityA = city;
            PowerTip.Say("add_province_first", city.GetCityName());
            return false;
        }
        if (ConfigData.selected_cityA == city)
        {
            ActionLibrary.showWhisperTip("city_cancelled");
            ConfigData.selected_cityA = null;
            ConfigData.selected_cityB = null;
            return false;
        }
        if (ConfigData.selected_cityA.kingdom == city.kingdom)
        {
            ActionLibrary.showWhisperTip("city_cancelled");
            ConfigData.selected_cityA = null;
            ConfigData.selected_cityB = null;
            return false;
        }
        if (ConfigData.selected_cityB == null)
        {
            ConfigData.selected_cityB = city;
        }
        if (ConfigData.selected_cityB == ConfigData.selected_cityA)
        {
            return false;
        }
        if (ConfigData.selected_cityA.hasKingdom())
        {
            if (ConfigData.selected_cityB.hasKingdom())
            {
                ConfigData.selected_cityA.joinAnotherKingdom(ConfigData.selected_cityB.kingdom);
                PowerTip.Say("add_province_done", ConfigData.selected_cityA.GetCityName(), ConfigData.selected_cityB.kingdom.GetKingdomName());
            }
        }
        ConfigData.selected_cityA = null;
        ConfigData.selected_cityB = null;
        World.world.zone_calculator.dirtyAndClear();
        return true;
    }
}
