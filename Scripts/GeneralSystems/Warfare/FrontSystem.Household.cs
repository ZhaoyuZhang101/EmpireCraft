using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 城主的私兵守自己的城(见 RoyalPower.PrivateTroops、FeudalServiceRules)：平时扣着不给国王，敌军打到城下、或城里没有驻军时上墙。
// 死伤从私兵里出，慢慢再养回来
public static partial class FrontSystem
{
    // 这个月上墙的私兵(人数)。城外有援军在打、还没到城下的不出城
    private static float Household(City city, Kingdom attacker, bool atWalls)
    {
        if (!atWalls || !FeudalServiceRules.Config.guard || city?.kingdom == null || Friendly(attacker, city.kingdom)) return 0f;
        float men = RoyalPower.PrivateTroops(city);
        // 民心归附的不抵抗；丢了的地上招不到人
        return men < 1f || LandEconomySystem.WouldSurrenderTo(city, attacker, out _) ? 0f : men * HeldShare(city);
    }

    // 战后扣死伤，头一回上墙的记一笔。返回这个月死了多少
    private static float HouseholdLoses(City city, Kingdom attacker, float men, float loss)
    {
        if (men < 1f) return 0f;
        var data = city.GetOrCreate();
        data.fief_private = FeudalServiceRules.Config.GuardLeft(data.fief_private, loss);
        bool known = Battles.TryGetValue(city.id, out BattleView last) && last.attacker_id == attacker.id && last.household >= 1f;
        PersonView lord = city.LeaderPerson();
        if (!known && lord.Alive && men >= FeudalServiceRules.Config.guard_tell)
        {
            string text = string.Format(LM.Get("fief_guard_stands"), lord.Name, city.GetCityName(), CorpsSystem.ShortStrength(men));
            TranslateHelper.LogEventOnly(text, city.kingdom);
            LogService.LogInfo($"[EmpireCraft][私兵守城] {text}");
        }
        return men * Mathf.Clamp01(loss);
    }
}
