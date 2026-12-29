using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 兵种配伍(用户 2026-12-30)：一边步、弓、骑、炮搭配着打有加成，清一色的没有；各军再看克不克对面的编成。
// 与兵种合不合地形(BattleRules.Match)各算各的。溃兵扰民也记在这里
public static partial class FrontSystem
{
    private static Dictionary<string, float> MakeUp(IEnumerable<(Kingdom kingdom, CorpsData corps)> side) =>
        TroopRules.Shares(side.Select(entry => (CorpsArmSystem.Class(entry.corps), entry.corps.strength)));

    private static float PairFactor(CorpsData corps, float mix, Dictionary<string, float> foes) => mix * TroopRules.Config.Counter(CorpsArmSystem.Class(corps), foes);

    // 打散的兵一路抢掠：记作这座城遭了扰(见 TroopConduct)
    private static void Stragglers(City city, float scattered)
    {
        if (scattered < 1f || city?.data == null || city.isRekt()) return;
        TroopConduct.Rout(city, TroopRules.Config.Harm(scattered, CityPopulationSystem.CivilianBackground(city)));
    }
}
