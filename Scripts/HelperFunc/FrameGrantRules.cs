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

    // 族谱年结照期限走：一轮要在 PaceDeadlineYears 年里办完，这一帧该给的毫秒 = 余下的活 ÷ 离期限还剩几帧。
    // 2026-12-17 盛唐 236 年(五百城、八到十三帧)：以前只靠上面那一点借时，同瘦身、世家轮下来每帧不到 0.6 毫秒，一年的活(抄一万多人、
    // 办一千来笔生死)要四五百毫秒，供不上；一轮隔了几年又要补办几年的生死，活成倍地涨，一轮比一轮久——隔 1、2、5、14、26 年，
    // 末一轮隔 57 年、六十多年还没办完，到了天年的人一直没人收(见 RealisticAgeSystem.Overdue)。
    // 现在活多、帧少时自己加上去，平常一帧不到一毫秒。封顶是上一帧的 PaceShare；已经误了期限(上一轮拖过了年，
    // 或这一轮过了期限)的放宽到 PaceLateShare，把欠下的赶完
    public const double PaceDeadlineYears = 0.8d, PaceShare = 0.05d, PaceLateShare = 0.12d, PaceFloor = 2d;

    // workMilliseconds 余下的活；yearsSpent 这一轮走了几年；elapsedYears 离上一轮几年；yearsPerFrame 一帧过多少年(量不出来为 0)
    public static double LineagePace(double workMilliseconds, double yearsSpent, int elapsedYears, double yearsPerFrame, double frameMilliseconds)
    {
        if (workMilliseconds <= 0d) return 0d;
        bool late = elapsedYears > 1 || yearsSpent >= PaceDeadlineYears;
        double frames = yearsPerFrame > 0d ? Math.Max(1d, (PaceDeadlineYears - yearsSpent) / yearsPerFrame) : double.PositiveInfinity;
        double cap = Math.Max(PaceFloor, Math.Max(0d, frameMilliseconds) * (late ? PaceLateShare : PaceShare));
        return Math.Min(cap, workMilliseconds / frames);
    }
}
