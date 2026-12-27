using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方帝号定级的算式(见 WesternTitles)，不碰世界对象，测试直接跑这一份
public static class WesternRankRule
{
    public const int King = 0, HighKing = 1, Emperor = 2;
    // 称帝要兼有的王国数
    public const int KingdomsNeeded = 2;

    // held 兼有的王国数；crowned 受过加冕或无须加冕；universal 握普世之名；granted 注定称帝或神力加冕；
    // current 现在的等级；others 西方别家的帝号数，满 cap 个就暂称诸王之王(神力加冕、已经称帝的不受限)
    public static int Target(int held, bool crowned, bool universal, bool granted, int current, int others, int cap, out bool capped)
    {
        capped = false;
        if (granted) return Emperor;
        int target = universal ? Emperor
            : held < KingdomsNeeded ? King
            : crowned || current >= Emperor ? Emperor : HighKing;
        capped = target == Emperor && current < Emperor && others >= cap;
        return capped ? HighKing : target;
    }
}
