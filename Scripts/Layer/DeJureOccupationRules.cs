using System;

namespace EmpireCraft.Scripts.Layer;

// 实占一块法理：握着其中至少 MinCities 座城(整块不足这个数的要握全)，并且握着它的首府、或握的城占到 share。
// 用在两处：国家爵号按名下头衔与实占法理取大(政体配置的 realm_titles 条件，见 EmpireCraftKingdomBehCheckKingdomType)；
// "诸王之王"数兼有几个王国(不看首府、按过半，见 WesternTitles.KingdomsHeld)
public static class DeJureOccupationRules
{
    public const int MinCities = 2;
    public const double DefaultShare = 0.5;

    public static bool Occupies(int held, int total, bool holdsCapital, double share = DefaultShare)
    {
        if (held <= 0 || total <= 0) return false;
        if (held < Math.Min(MinCities, total)) return false;
        return holdsCapital || held >= Math.Ceiling(total * share);
    }

    // 打下来还没取到头衔的地也算数：头衔仍要靠取头衔、法理战争拿，叫法跟着地盘走
    public static int RankTitles(int heldTitles, int occupiedTitles) => Math.Max(heldTitles, occupiedTitles);
}
