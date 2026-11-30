using System;

namespace EmpireCraft.Scripts.HelperFunc;

// 保底借时的算式(见 SimulationFrameBudget.Grant、CityPopulationSystem.TickLineages)：排在最后的年结慢帧时永远轮不上预算，
// 每帧借一点保底时间给它们。纯算式，回归测试直接跑(Tests/LineageStarvation.Tests.ps1)
public static class FrameGrantRules
{
    // 族谱、世家年结借多少：上一帧的 1%，0.5~2 毫秒(7 帧时一帧 140 毫秒，借 1.4 毫秒；帧不慢时只借 0.5 毫秒)
    public const double LineageShare = 0.01d, LineageMin = 0.5d, LineageMax = 2d;

    public static double LineageGrant(double frameMilliseconds) =>
        Math.Max(LineageMin, Math.Min(LineageMax, Math.Max(0d, frameMilliseconds) * LineageShare));

    // 借了以后这一帧多给的额度：已用(used)之外还要能再用 milliseconds 毫秒；本来就有余量、或已借得更多的不减
    public static double Granted(double grant, double used, double milliseconds, double budget) =>
        Math.Max(grant, used + milliseconds - budget);

    // 这一帧借给谁：0 不借(两项都轮上了)，1 族谱，2 世家。族谱轮上了而世家没轮上就借给世家；两项都没轮上隔帧轮流
    public const int GrantNone = 0, GrantGenealogy = 1, GrantGentry = 2;

    public static int GrantTo(bool genealogyRan, bool gentryRan, bool gentryTurn) =>
        genealogyRan && gentryRan ? GrantNone : genealogyRan || gentryTurn ? GrantGentry : GrantGenealogy;
}
