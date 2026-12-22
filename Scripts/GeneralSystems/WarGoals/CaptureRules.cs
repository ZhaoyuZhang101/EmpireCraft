using EmpireCraft.Scripts.Enums;

namespace EmpireCraft.Scripts.GeneralSystems;

// 有宣称的仗算收复还是夺城(用户 2026-12-23 "夺城战怎么这么少了")。以前见着宣称就定收复，夺城几乎轮不到：
//   · 收复：本来就是自家的——握着的法理、故土、前朝旧疆、宗室叛离之地、兼属、西方伯爵领旧地；宣称的城一并要回；
//   · 夺城：只凭一统、同系法理、手添的宣称去要——一仗只要一两座。
// 只剩一两座城、兵力又压得住的小国照旧整国吞并。算法只认数，不碰世界对象
public static class CaptureRules
{
    // 一仗至多要几座城
    public const int MaxTargets = 2;

    // 来由的叫法同 TitleClaims.Entry.source
    public static bool Reclaims(string source) => source is "dejure" or "homeland" or "former" or "clan" or "lost";

    // 有宣称时的目标；没有宣称为 None(照兵力另定)
    public static WarGoal Goal(int reclaimable, int claimed, bool annexable, int theirs) =>
        reclaimable > 0 ? WarGoal.收复
        : claimed <= 0 ? WarGoal.None
        : annexable && theirs <= MaxTargets ? WarGoal.吞并
        : WarGoal.夺城;
}
