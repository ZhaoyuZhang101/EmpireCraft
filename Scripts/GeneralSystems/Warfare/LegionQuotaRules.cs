using System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一支正规军满编多少人(用户 2026-12-16 "为什么三国剧本里面魏国打不过吴国"，选"三条一起改"的第一条)。
// 不成军的小军府并进都城，并来的兵额以前摊成"都城每个军团多少人"，却按战时只增不减的旧军团数去乘：都城这会儿分 1 个军团、
// 那支军战前留着 8 个，并来的六千六百人就算了八遍，满编五万两千多；十万人口的州按规矩至多征一万二，实际养了两万五。
//   · 并来的兵额按这支军这个月分到的军团数摊，各支合起来正好是并来的那些；
//   · 战时不缩编靠留着原来的满编(held)，不再拿旧军团数另算一份；全国满编超出人口养得出的，原来的满编按 overScale 收回来；
//   · 养不起、这个月又没分到军团的军(兵额缩了，人还在打仗)：照旧军团数按缩过的编制留着，
//     免得满编成 0、没人管它；但不超过原来的满编——兵额并成一两个军团时每个军团人多，再乘旧军团数又虚高起来。
public static class LegionQuotaRules
{
    // held 原来的满编；share 这个月分到几个军团；kept 战时留着的旧军团数；legionSize 每军团人数(不含并来的)；
    // merged 并进这座军镇的兵额，legions 这座军镇共几个军团；surplus 多出来还没并掉的兵从这支里扣多少；cut 这座军镇养不起、缩了编
    public static float Full(bool war, bool cut, float held, int share, int kept, float legionSize, float merged, int legions,
        float surplus, float overScale)
    {
        float full = Planned(share, legionSize, merged, legions);
        if (war) full = Math.Max(0f, full - surplus);
        if (!war) return full;
        if (cut) return share > 0 ? full : Math.Min(held * overScale, kept * legionSize);
        return Math.Max(held * overScale, full);
    }

    public static float Planned(int share, float legionSize, float merged, int legions) =>
        share <= 0 ? 0f : share * legionSize + (legions > 0 ? merged * share / legions : 0f);

    // 一支军现有的兵折合几个旧制军团(原版计兵数、国力、比兵力用)：缺员的按补到几成算。
    // 满编是"补到、裁到多少人为止"，不是这几个军团本来有多少人：养不起时每个军团缩到一人，或扣掉多出来还没并的兵只剩零点几，
    // 军里却还有上千人等着退伍。以前照样拿现有兵力除以满编，三十个军团的一支军折成四万多个，国力一年里涨上千倍；
    // 满编正好扣成 0 时又反过来，一千人的军当成没有兵。超编的兵不另成军团，满员就是原来那几个
    public static int Equivalent(int legions, float strength, float full)
    {
        if (strength <= 0f) return 0;
        return Math.Max(1, strength >= full ? legions : (int)Math.Round(legions * (strength / full)));
    }
}
