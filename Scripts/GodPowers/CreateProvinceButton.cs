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
        if (pTile.hasCity())
        {
            if (pTile.zone_city.kingdom.IsEmpire())
            {
                City city = pTile.zone_city;
                Empire empire = city.kingdom.GetEmpire();
                // 省长：城主本人(纯净地图下城主多是纯数据人，见 CityLeaders，这时才落成)，没有就城里随便一位；
                // 一个人都没有就不设(以前城主为空、城里又没实体时原版 GetRandom 越界抛异常)
                Actor governor = CityLeaderSummon.Take(city, actor => actor.CanFoundCivKingdom(), out bool fresh);
                if (governor == null && city.units?.Count > 0) governor = city.units.GetRandom();
                // 一个实体都没有：君主改纯数据的世界里照样设(不要实体的建国，见 KingdomFounding)，没启用的不设
                if (governor == null && !KingdomFounding.Available(city)) return false;
                // 神力设省：不许自立的闸放行(见 SecessionGate)
                Kingdom kingdom = SecessionGate.Sanctioned(() => city.makeOwnKingdom(governor));
                if (kingdom != null)
                {
                    // 神力设的省：十五年内不因离心自行离开(见 MembershipCooldown)
                    MembershipCooldown.ByGod(() => empire.join(kingdom, pForce: true));
                }
                else if (governor != null) CityLeaderSummon.Release(governor, fresh);
                return false;
            }
        }
        return true;
    }
}
