namespace EmpireCraft.Scripts.GeneralSystems;

// 多元帝国称帝国(用户 2026-11-30 问奥斯曼、埃塞俄比亚该不该称哈里发国时定："那就按多元算""多元的除了华夏都是帝国")：
// 完成整合的复合帝国，或治下异族之城占到四分之一(同 CompositeEmpireService.IsMultiethnic)，国号后缀不再按本族称
// 哈里发国、汗国、至高王国、朝廷，一律称帝国；华夏(本族或朝廷照华夏制度)照旧称朝。已称帝国的跌破六分之一才改回，
// 免得在门槛上年年改来改去。纯算式，回归测试直接跑(Tests/LineageStarvation.Tests.ps1)；接线见 DynastyNaming.YearlyMultiethnic
public static class MultiethnicTitleRules
{
    public const float EnterShare = 0.25f, LeaveShare = 1f / 6f;

    public static bool Styled(bool was, bool integrated, int total, int foreign) =>
        integrated || total > 0 && foreign >= total * (was ? LeaveShare : EnterShare);
}
