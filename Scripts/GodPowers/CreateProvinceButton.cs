using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GodPowers;

public static class CreateProvinceButton
{
    public static void init()
    {
        PowerLibrary powerLib = AssetManager.powers;
        powerLib.add(new GodPower
        {
            id = "create_province",
            name = "create_province",
            click_action = province_create_action
        });
    }

    private static bool province_create_action(WorldTile pTile, string pPower)
    {
        if (!pTile.hasCity()) return PowerTip.Fail("power_need_city");
        if (pTile.zone_city.kingdom?.IsEmpire() != true) return PowerTip.Fail("create_province_need_core");
        City city = pTile.zone_city;
        Empire empire = city.kingdom.GetEmpire();
        // 省长：城主本人(纯净地图下城主多是纯数据人，见 CityLeaders，按人立国不落成)，没有就城里随便一位；
        // 一个人都没有就不设(以前城主为空、城里又没实体时原版 GetRandom 越界抛异常)
        PersonView governor = KingdomFounding.Leader(city);
        if (governor.Body != null && !governor.Body.CanFoundCivKingdom()) governor = default;
        if (!governor.Exists && city.units?.Count > 0) governor = PersonView.Of(city.units.GetRandom());
        // 一个人都没有：君主改纯数据的世界里照样设(由 KingdomFounding 记一位新人出面)，没启用的不设
        if (!governor.Exists && !KingdomFounding.Available(city)) return PowerTip.Fail("create_province_failed", city.GetCityName());
        // 神力设省：不许自立的闸放行(见 SecessionGate)
        Kingdom kingdom = SecessionGate.Sanctioned(() => KingdomFounding.Found(city, governor));
        if (kingdom != null)
        {
            // 神力设的省：十五年内不因离心自行离开(见 MembershipCooldown)
            MembershipCooldown.ByGod(() => empire.join(kingdom, pForce: true));
            PowerTip.Say("create_province_done", city.GetCityName());
        }
        else PowerTip.Say("create_province_failed", city.GetCityName());
        return false;
    }
}
