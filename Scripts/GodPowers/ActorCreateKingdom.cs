using EmpireCraft.Scripts.GameClassExtensions;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace EmpireCraft.Scripts.GodPowers;

public static class ActorCreateKingdom
{
    public static void init()
    {
        PowerLibrary powerLib = AssetManager.powers;
        powerLib.add(new GodPower
        {
            id = "actor_create_kingdom",
            name = "actor_create_kingdom",
            click_action = kingdom_create_action
        });
    }

    private static bool kingdom_create_action(WorldTile pTile, string pPower)
    {
        Actor actor = null;
        actor = ((pTile != null) ? getActorFromTile(pTile) : World.world.getActorNearCursor());
        if (actor == null)
            // 纯净地图不画小人，没处可点：指到「建城」
            return PowerTip.Fail(EmpireCraft.Scripts.GeneralSystems.PureMapMode.Enabled
                ? "actor_create_kingdom_pure_map" : "actor_create_kingdom_no_actor");
        // 就任推迟到首城建好、定了都城之后(见 KingdomRulers.NewCivRealm)：点到的是别国在位之君的，那边先出缺、改当新国之君，
        // 不算兼领；没启用纯数据君主的国照旧当场就任
        Kingdom obj = EmpireCraft.Scripts.GeneralSystems.KingdomRulers.NewCivRealm(actor);
        City city = World.world.cities.buildFirstCivilizationCity(actor);
        EmpireCraft.Scripts.GeneralSystems.KingdomRulers.CompleteFounding(obj, city);

        actor.createDefaultCultureAndLanguageAndClan(city.name);
        obj.setUnitMetas(actor);
        city.setUnitMetas(actor);
        PowerTip.Say("actor_create_kingdom_done", city.GetCityName());
        return true;
    }

    public static Actor getActorFromTile(WorldTile pTile = null)
    {
        if (pTile == null)
        {
            return null;
        }
        Actor result = null;
        float num = float.MaxValue;
        List<Actor> simpleList = World.world.units.getSimpleList();
        for (int i = 0; i < simpleList.Count; i++)
        {
            Actor actor = simpleList[i];
            if (actor.isAlive() && actor.asset.can_be_inspected && !actor.isInsideSomething())
            {
                float num2 = Toolbox.DistTile(actor.current_tile, pTile);
                if (!(num2 > 3f) && num2 < num)
                {
                    result = actor;
                    num = num2;
                }
            }
        }
        return result;
    }
}
