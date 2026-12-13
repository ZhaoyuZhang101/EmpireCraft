using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方贵族的等级与声望底子(用户 2026-12-13 "西方的世家应该是贵族""是基于爵位的""落魄的贵族也是贵族，只要他还有封地")。
// 只有算术，规矩见 GentrySystem.Nobility
public static class NobilityRules
{
    // 爵级：0 无，1 失地贵族(血统还在、封地没了)，2 骑士(有田产或替主君当差，没有封国)，3 伯爵，4 边疆伯爵(侯)，5 公爵，6 王
    public const int None = 0, Landless = 1, Knight = 2, Count = 3, Margrave = 4, Duke = 5, King = 6;

    // 上得了台面的贵族：有封地、或失地不满三代的；骑士是末等贵族，不入世家贵族之列
    public static bool IsPeer(int title) => title != None && title != Knight;

    // 家道再败，有爵就不低于这个数；田产、家资、联姻等原来的门第只另加一点
    private static readonly float[] Floors = { 0f, 32f, 34f, 45f, 58f, 70f, 80f };
    private const float BonusShare = 0.15f, BonusMax = 12f;
    // 没有爵位的再富也只是乡绅
    public const float UntitledCap = 38f;
    // 田产家声到这个数就养得起甲马，跌破后一个数才不算骑士
    public const float KnightEstate = 18f, KnightKeeps = 12f;
    // 封地空缺两年以内(城主身故、新主未定)不算丢；丢了以后三代(90 年)还认作贵族
    public const int VacancyYears = 2, LandlessYears = 90;

    public static float Floor(int title) => Floors[Math.Max(None, Math.Min(King, title))];

    public static float Target(int title, float pedigree) =>
        title <= None ? Math.Min(UntitledCap, pedigree) : Floor(title) + Math.Min(BonusMax, pedigree * BonusShare);

    // 这一年的爵级：held = 眼下族中最高的爵，before = 上一年的，lostYears = 没有封地多少年
    public static int Next(int held, int before, float lostYears)
    {
        if (held > Knight) return held;
        if (before > Knight) return lostYears < VacancyYears ? before : Landless;
        if (before == Landless && lostYears < LandlessYears) return Landless;
        // 骑士没有失地一说：效力、田产都没了就不是了
        return held;
    }

    // 世爵等次(见 GentryHouseRules：公 1~2、侯 3~4、伯 5~6)折成爵级
    public static int OfStep(int step) => step <= 2 ? Duke : step <= 4 ? Margrave : Count;
}
