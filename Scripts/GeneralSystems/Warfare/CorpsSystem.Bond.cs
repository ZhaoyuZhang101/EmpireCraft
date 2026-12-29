using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 兵将相习(用户 2026-12-30)：以前统领只看武略，换谁都当月见效。现在每支军记着与现任统领相处得多熟(0～100)——
//   · 平时慢慢涨，一起打仗涨得快；没有统领的往下落；
//   · 战力随它乘在统领的才能上(见 FrontSystem.GeneralFactor)：刚换的将使不动兵，带久了如臂使指；
//   · 换将只留旧的几成，新统领武略高的军中先服他几分，所以名将临阵接手照样划算(见 CorpsSystem.Deploy)；
//   · 更戍法之下将不专兵，涨不上去(见 SongStatecraft)；
//   · 太熟了兵只认将：名将更招猜忌，也更有本钱自立(见 ThroneSuspicion)。
// 禁军、边镇另有自己的忠诚、跋扈，照旧。数值在 TroopRules.json
public static partial class CorpsSystem
{
    private static int Warfare(CorpsData corps) => GeneralView(corps) is { Alive: true } general ? general.Stat("warfare") : 0;

    // 眼下的相习；这个月刚换了统领、还没到月结的，按新统领算
    public static float Bond(CorpsData corps)
    {
        if (corps == null) return 0f;
        long general = GeneralKey(corps);
        if (corps.bond < 0f) return TroopRules.Config.bond_new;
        return general < 0L || general == corps.bond_general || corps.bond_general < 0L ? corps.bond : TroopRules.Config.Start(corps.bond, Warfare(corps));
    }

    public static float BondFactor(CorpsData corps) => HasGeneral(corps) ? TroopRules.Config.Bond(Bond(corps)) : 1f;

    private static void TendBonds(Kingdom kingdom)
    {
        TroopRules rules = TroopRules.Config;
        if (!rules.use_bond) return;
        Empire empire = kingdom.GetEmpire();
        bool rotated = empire != null && SongStatecraft.RotatesCommanders(empire);
        foreach (CorpsData corps in Of(kingdom))
        {
            long general = GeneralKey(corps);
            corps.bond = rules.Grow(Bond(corps), general >= 0L, FrontSystem.EngagedLastMonth(corps), rotated);
            // 出缺时还记着旧统领：官复原职的不算换将
            if (general >= 0L) corps.bond_general = general;
        }
    }
}
