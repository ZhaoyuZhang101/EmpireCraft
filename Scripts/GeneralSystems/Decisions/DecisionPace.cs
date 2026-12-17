using System;

namespace EmpireCraft.Scripts.GeneralSystems.Decisions;

// 决议跟得上世界流速的算式(2026-12-17，见 WorldPace)：验条件按每帧毫秒限量，世界走得快时一个月只有几帧，想发起的人议不完。
// 以前照样每月把到时候的人全收进名单，拖过两个月的整批作废、下回再想又是半年后——越快议成的越少，x50 一年四百来人只议到五十个，
// 部落挨着一个也轮不上。现在收多少看议得完多少，收不下的留着下个月先收；轮到了才过秤，读数也是新的
public static class DecisionPace
{
    // 拖了这么多个月的才算过时(国情早变了)，放回去重新过秤，不丢掉
    public const int StaleMonths = 6;
    // 名单积压着时，至多攒这么多个月的活；没积压时也只比上个月议完的多收一倍半(议得完就逐月涨上去)：
    // 收不下的人都攒在外头，一松口全收进来又是一大批作废。再慢也收 MinIntake 个，头一个月还不知道快慢，收 FirstIntake 个
    public const double BacklogMonths = 2d, GrowMonths = 2.5d;
    public const int MinIntake = 8, FirstIntake = 64;
    // 君主先议：同样到了时候，按早到这么多个月排(城主、族长不会一直轮不上)
    public const double RulerLeadMonths = 6d;
    // 一回推进至多补几个月的
    public const int MaxCatchUpMonths = 12;

    // 这个月收几个人进名单。backlog 名单里还没议的；behind 最前头的拖过了半个月
    public static int Intake(int backlog, bool behind, double decidedPerMonth)
    {
        int room = behind ? (int)Math.Ceiling(decidedPerMonth * BacklogMonths)
            : decidedPerMonth <= 0d ? FirstIntake : (int)Math.Ceiling(decidedPerMonth * GrowMonths) + MinIntake;
        return Math.Max(MinIntake, room - backlog);
    }

    // 一个月议完多少人(滑动平均)
    public static double Rate(double rate, int decided, double months) =>
        months <= 0d ? rate : rate <= 0d ? decided / months : rate + (decided / months - rate) * 0.5d;

    // 到了时候才推进的一件：这一回该算几个月的进度(next = 该推的时刻，晚了几个月就补几个月)
    public static int Months(double now, double next, double month) =>
        month <= 0d || now <= next ? 1 : Math.Min(MaxCatchUpMonths, 1 + (int)((now - next) / month));

    // 下一回推进的时刻：照原来的日子往后排，零头不丢(以前从推的那一刻重算一个月，一帧走小半个月时十二个月的事要办十七八个月)
    public static double Next(double now, double next, double month, int months)
    {
        double at = next + months * month;
        return at > now && at <= now + month ? at : now + month;
    }
}
