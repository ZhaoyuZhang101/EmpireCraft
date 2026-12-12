using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using System.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.GodPowers;

public static class RemoveProvinceButton
{
    public static void init()
    {
        PowerLibrary powerLib = AssetManager.powers;
        powerLib.add(new GodPower
        {
            id = "remove_province",
            name = "remove_province",
            click_action = province_remove_action
        });
    }

    private static bool province_remove_action(WorldTile pTile, string pPower)
    {
        if (!pTile.hasCity()) return PowerTip.Fail("power_need_city");
        Kingdom kingdom = pTile.zone_city.kingdom;
        if (kingdom == null || kingdom.isRekt() || !kingdom.IsInEmpire() || kingdom.IsEmpire())
            return PowerTip.Fail("remove_province_not_member");
        Kingdom core = kingdom.GetEmpire().CoreKingdom;
        if (core == null || core.isRekt()) return PowerTip.Fail("remove_province_not_member");
        string name = kingdom.GetKingdomName();
        // 并城会改动 cities，先取一份；中央直辖在循环外定下，城并完本省就不在帝国里了
        foreach (City city in kingdom.cities.ToList())
            city.joinAnotherKingdom(core);
        PowerTip.Say("remove_province_done", name, core.GetKingdomName());
        return true;
    }
}
