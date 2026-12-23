using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 王权与城主私兵的算术(不碰游戏对象)。王权 0–100：
//   · 底子看国王自己的地盘：都城户数占全国几成；城越多越难管；
//   · 君主贤愚、幼主、被俘；集权制度；国库空不空；打赢打输另加一笔。
// 王权到 Firm 以上，城主没有私兵；越低，各城城主截留的兵越多，离都城远、控制力低的更多。
public static class RoyalPowerRules
{
    public const float Firm = 70f, FeudBelow = 40f, SplitBelow = 30f, OrderAt = 55f, RecoverAt = 60f;
    public const float YearlyStep = 4f, Defeat = 12f, Victory = 8f;
    public const float MaxPrivate = 0.6f, PrivateStep = 0.06f;
    // 城主截留的税按私兵的几成算；私兵人数 = 城中人口 × PrivatePerHead × 私兵占比
    public const float TaxShare = 0.5f, PrivatePerHead = 0.05f;

    // quality：明君 +15，庸主 0，昏君、幼主 −15，被俘 −30
    public static float Target(float capitalShare, int cities, float quality, bool centralized, bool broke, float pact = 0f)
    {
        float power = 40f + Math.Max(0f, Math.Min(1f, capitalShare)) * 45f;
        power -= Math.Min(25f, Math.Max(0, cities - 3) * 2.5f);
        power += quality;
        if (centralized) power += 20f;
        if (broke) power -= 10f;
        // 等级会议让出去的权、走上的路(见 EstatesSystem.PowerShift)
        power += pact;
        return Math.Max(0f, Math.Min(100f, power));
    }

    public static float Step(float current, float target, float step) =>
        current < target ? Math.Min(target, current + step) : Math.Max(target, current - step);

    // control：城的行政控制力 0–1
    public static float PrivateShare(float royalPower, float control)
    {
        if (royalPower >= Firm) return 0f;
        float share = (Firm - royalPower) / Firm * 0.7f + (1f - Math.Max(0f, Math.Min(1f, control))) * 0.25f;
        return Math.Max(0f, Math.Min(MaxPrivate, share));
    }

    // 三档说法：号令通行、领主截留、名义奉王
    public static int Grade(float power) => power >= OrderAt ? 0 : power >= SplitBelow ? 1 : 2;
}
