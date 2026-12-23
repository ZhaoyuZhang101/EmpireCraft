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

    // 本天下的共主朝廷还镇得住四方：在它境内起事、脱离出来的只能称王(用户 2026-12-24 "应该最起码等中央进入军阀割据了才可以称帝吧")。
    // warlords：进了藩镇割据；broken：土崩瓦解中，或南渡偏安；canSplit：这朝会不会走到藩镇割据(律令制的本族王朝才会)，
    // 不会的(异族王朝等)以天下已不太平为准；peace：天下太平
    // 自己已据有天下几成城(HegemonRules.proclaim_share，三分之一)的不必等(同日 "达到天下的1/3就可以自立了")：own 本国的城，all 天下的城
    public static bool CourtStands(bool reigning, bool warlords, bool broken, bool canSplit, bool peace, int own, int all, float share) =>
        reigning && !warlords && !broken && (canSplit || peace) && (all <= 0 || own < all * share);

    // 乱世里一家的国势(见 ThroneClaims)：占天下几成城与几成国力的平均；都城在天下之外的(power 为负)只算城
    public static float ThroneWeight(int cities, int all, double power, double total)
    {
        float land = all <= 0 ? 0f : cities / (float)all;
        return power < 0d || total <= 0d ? land : (land + (float)(power / total)) / 2f;
    }

    // 帝号要多少国势：最强一家的 ratio 倍，不低于 floor。最强的一家涨，门槛跟着涨
    public static float ThroneBar(float top, float ratio, float floor) => global::System.Math.Max(top * ratio, floor);

    // 已称帝的去帝号的机会：国势还有门槛的 keep 倍就立得住；再往下落得越远机会越大，至多 most
    public static float LapseChance(float own, float bar, float keep, float most)
    {
        float hold = bar * keep;
        return hold <= 0f || own >= hold ? 0f : most * (1f - own / hold);
    }
}
