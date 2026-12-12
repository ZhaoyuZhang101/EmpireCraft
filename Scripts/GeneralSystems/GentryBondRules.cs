using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 大族与王朝恩义的算式(见 GentrySystem.Bonds)：只有算术，回归测试 Tests/GentryBonds.Tests.ps1 直接编它
public static class GentryBondRules
{
    public const float FadeYears = 50f, StanceLine = 30f, OfficePoint = 10f, OfficeCap = 30f, FavorShare = 0.5f;
    public const int MarkCap = 16, BondCap = 12, CourtCap = 40;
    // 家史：大事世家留 160 条、豪族 60 条；年年的门第流水另计 40 条
    public const int DeedCap = 160, LocalDeedCap = 60, TrendCap = 40;

    // 旧恩旧怨五十年淡尽
    public static float Fade(float value, float years) => value * Math.Max(0f, 1f - Math.Max(0f, years) / FadeYears);

    // 同一种恩怨叠在一起：至多算到两回的分量
    public static float Stack(float faded, float added)
    {
        float cap = Math.Abs(added) * 2f;
        return Math.Max(-cap, Math.Min(cap, faded + added));
    }

    public static float OfficePoints(int serving) => Math.Min(OfficeCap, Math.Max(0, serving) * OfficePoint);

    // 恩义 = 朝廷待大族的底色折半 + 族中在任的人 + 记着的恩怨
    public static float Regard(float favor, int serving, float marks) =>
        Math.Max(-100f, Math.Min(100f, favor * FavorShare + OfficePoints(serving) + marks));

    // 1 亲附、0 中立、-1 离心
    public static int Stance(float regard) => regard >= StanceLine ? 1 : regard <= -StanceLine ? -1 : 0;

    // 据城自守、出资助人起兵的机会：离心加倍，亲附减半
    public static float RevoltFactor(int stance) => stance < 0 ? 2f : stance > 0 ? 0.5f : 1f;
}
