namespace EmpireCraft.Scripts.GeneralSystems;

// 筹备称帝的失败门槛(见 EmpireFormationService 的筹备期)。用户 2026-11-30 选"筹备放宽"：以前输一场仗就算兵败失威、
// 同文化有国强一点点就算被超越、失败冷却十年，欧洲各国年年打仗、屡筹屡败，百年下来几乎没人称帝。
// 纯算式，回归测试直接跑(Tests/LineageStarvation.Tests.ps1)
public static class EmpireFormationRules
{
    // 失败后几年内不再图帝业
    public const int FailureCooldownYears = 5;
    // 大败：比开筹时少了三成以上的城(丢都城另算)；别国强出两成才算被超越
    public const float DefeatCityLoss = 0.3f, SurpassMargin = 1.2f;

    // 旧档开筹时没记城数的照旧算大败
    public static bool MajorDefeat(int startCities, int cities) =>
        startCities <= 0 || cities <= startCities * (1f - DefeatCityLoss);
}
