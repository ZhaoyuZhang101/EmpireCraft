using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GodPowers;

public static class RemoveTitleButton
{
    public static void init()
    {
        PowerLibrary powerLib = AssetManager.powers;
        powerLib.add(new GodPower
        {
            id = "remove_title",
            name = "remove_title",
            click_action = title_remove_action
        });
    }

    private static bool title_remove_action(WorldTile pTile, string pPower)
    {
        if (!pTile.hasCity()) return PowerTip.Fail("power_need_city");
        City city = pTile.zone_city;
        if (!city.hasTitle()) return PowerTip.Fail("remove_title_none", city.GetCityName());
        var title = city.GetTitle();
        string titleName = title.data.name;
        title.removeCity(city, byPlayer: true);
        PowerTip.Say("remove_title_done", city.GetCityName(), titleName);
        return true;
    }
}
