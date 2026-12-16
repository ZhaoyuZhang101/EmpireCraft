using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 统一战争的几条判定(纯计算，回归测试直接编这一份，见 tests/UnificationMomentum.Tests.ps1)。
// 用户 2026-12-15 "为什么现在永远都只有半壁江山"，选"五处一起改"。那一局越朝三轮统一战争：两轮打满三十年停在四成多作废、
// 气象一撤就掉十来个点；第三轮打到八成，开国气象一到期，二十五年里掉回三成八：
//   · 大势已成(Commanding)：有统一倾向、占到三成、国力是别家最强者两倍以上的，不受三十年限期，一直打到统一或 StallYears 年没有进展；
//   · 传檄而定(Sweeping、SubmitChance)：大势已成且占到三成五，周边一两城的小国就开始不战而归附(以前要过半)，没有像样的对手了归附更快；
//   · 癣疥之疾(GraveRevolt)：叛军占的城不到本朝三分之一的，不算生死存亡，照样能开新的统一战争(以前一座城的教门之乱能挡十几年)；
//   · 气象渐退(Unrest、QuietYear)：统一后的开国气象到期后，再过 FadeYears 年人心才散尽——积弊滋生、起事的年份都是逐年加回来；
//   · 僵仗让位(IdleWarMonths)：没有战线的统一战争不占场数，拖久了罢兵(对照局里两场这样的仗挡了二十年，楚两成一动不动)；
//   · 一时无主(LeaderlessBars)：乱了三十五年还没人够得上门槛，占地与国力的要求继续降，总有一家站得出来(对照局里一百多家空耗一百年)；
//   · 城数过多的忠诚惩罚封顶(CityCountPenalty)：原版每多一座城 −25、没有底，大一统的帝国一城能到 −500。
public static class UnificationRules
{
    public const float CommandShare = 0.3f, CommandLead = 2f, SweepShare = 0.35f, HalfShare = 0.5f;
    // 大势已成的，占比这么多年没再涨 ProgressStep 就收场(有的统一战争打过一百七十多年)
    public const int StallYears = 20;
    public const float ProgressStep = 0.03f;
    // 本朝的城是别家最大一家这么多倍以上：没有像样的对手
    private const int UnrivalledTimes = 5;
    private const float SubmitBase = 0.1f, SubmitCap = 0.35f, UnrivalledFactor = 1.5f;
    private const int GraveRevoltShare = 3;
    // 一时无主：乱世门槛降到底(UnificationSystem 的 15+20 年)以后还没人够得上的，再过 LeaderlessEaseYears 年，
    // 占地、国力两条一起降到这么低(只给有统一倾向的)——占地最多的一家往往不是国力第一的那家，两条谁都够不全
    public const float LeaderlessAfterYears = 35f, LeaderlessEaseYears = 15f, LeaderlessShare = 0.05f, LeaderlessLead = 0.7f;
    // 问鼎之后国力被别家反超：差到问鼎门槛的这么多倍以下才算大势已去，免得刚够门槛的来年就作废
    private const float FalterSlack = 0.75f;
    // 占地被反超：别家多出这么多倍才算换了主角
    private const float OvertakenTimes = 1.25f;
    // 统一战争没有战线(够不着、隔着别国)连着这么多个月，就不占场数；再拖到 IdleEndMonths 个月就罢兵，ShunYears 年内不再伐它
    public const int IdleWarMonths = 6, IdleEndMonths = 40, ShunYears = 5;

    // 有战线却久无进展(对方的城连着这么多个月一座没少)，也让出场数；拖到 StallEndMonths 个月罢兵
    public const int StallWarMonths = 48, StallEndMonths = 120;

    // 先打一家(用户 2026-12-16 选，起因是三国剧本魏国伐汉没完又伐吴、两面受敌)：对方的城有本方一成就是劲敌(一两城的小国不算)；
    // 手上的劲敌连同新目标合起来超过本方城数的 TwoFrontShare，就不另开统一战争。久攻不下、没有战线的(见 HoldsSlot)不算，免得僵仗挡住统一。
    // 不能一有劲敌就不开：战国那样十来家并立，家家都有一成，对照局里七十五年最强一国平均只占到三成九(旧规矩五成九)
    public const float MajorShare = 0.1f, TwoFrontShare = 0.5f;

    public static bool MajorFoe(int ours, int theirs) => theirs > 0 && theirs >= ours * MajorShare;

    // engaged：正打着的劲敌合计几城；target：新目标几城
    public static bool TwoFronts(int ours, int engaged, int target) => engaged > 0 && engaged + target > ours * TwoFrontShare;

    public static bool HoldsSlot(int idleMonths, int stallMonths) => idleMonths < IdleWarMonths && stallMonths < StallWarMonths;

    public static bool Hopeless(int idleMonths, int stallMonths) => idleMonths >= IdleEndMonths || stallMonths >= StallEndMonths;
    public const int FadeYears = 15, CityPenaltyFloor = -60;

    public static bool Commanding(float drive, float share, double ours, double strongest) =>
        drive > 0f && share >= CommandShare && ours >= strongest * CommandLead;

    // 久乱无主时占 minShare 以上那条路的门槛：minShare、lead 是平时的，drive 是统一倾向
    public static (float share, float lead) LeaderlessBars(float chaosYears, float drive, float minShare, float lead)
    {
        float ease = Math.Max(0f, Math.Min(1f, (chaosYears - LeaderlessAfterYears) / LeaderlessEaseYears)) * Math.Max(0f, Math.Min(1f, drive));
        return (minShare + (Math.Min(minShare, LeaderlessShare) - minShare) * ease, lead + (Math.Min(lead, LeaderlessLead) - lead) * ease);
    }

    // 占不到两成的统一者是不是国力已经撑不住了
    public static bool Faltering(double ours, double strongest, float leadBar) => ours < strongest * Math.Min(1f, leadBar) * FalterSlack;

    public static bool Overtaken(int ours, int largestRival) => largestRival > ours * OvertakenTimes;

    public static bool Progressed(float share, float mark) => share >= mark + ProgressStep;

    public static bool Sweeping(float drive, float share, bool commanding) =>
        drive > 0f && (share >= HalfShare || commanding && share >= SweepShare);

    public static float SubmitChance(bool late, int ours, int largestRival) =>
        Math.Min(SubmitCap, SubmitBase * (late ? 2f : 1f) * (ours >= largestRival * UnrivalledTimes ? UnrivalledFactor : 1f));

    public static bool GraveRevolt(int ours, int rebels) => rebels > 0 && rebels * GraveRevoltShare >= ours;

    // 开国气象到期 yearsPast 年后，人心散了几成(0 还在气象里，1 散尽)
    public static float Unrest(int yearsPast) =>
        yearsPast < 0 ? 0f : yearsPast >= FadeYears ? 1f : (yearsPast + 1f) / (FadeYears + 1f);

    // 人心散了 unrest 成时，这一国这一年是不是太平年(不起事)。同一国同一年答案不变，各处起事分几步问也不会前后不一
    public static bool QuietYear(long kingdomId, int year, float unrest)
    {
        if (unrest >= 1f) return false;
        if (unrest <= 0f) return true;
        unchecked
        {
            ulong mixed = ((ulong)kingdomId * 0x9E3779B97F4A7C15UL) ^ ((ulong)year * 0xC2B2AE3D27D4EB4FUL);
            mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9UL;
            mixed ^= mixed >> 31;
            return mixed % 1000UL >= unrest * 1000f;
        }
    }

    public static int CityCountPenalty(int value) => Math.Max(CityPenaltyFloor, value);
}
