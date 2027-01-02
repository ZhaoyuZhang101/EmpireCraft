using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 胜算拆账(只给界面看，不参与结算)：一仗里攻守两边的战力各由兵力、老兵、军械、统领、补给、地形、据守等乘出来。
// 每一项记攻方系数 ÷ 守方系数的对数，正的利攻、负的利守；各军的系数按兵力取平均，乘不齐的零头归到「其他」，
// 于是各项加起来正好等于攻方战力 ÷ 守方战力的对数。不碰世界对象，便于单测(见 FrontSystem.ResolveCity)
public sealed class BattleAccount
{
    public enum Factor { Men, Org, Veteran, Might, Arm, General, Supply, Tactics, Terrain, Match, Front, Wall, Landing, Dug, Fort, Famine, CityWall, Stratagem, Mix, Other, Drill }

    // 差不到这么多(约 3%)的不值一提
    private const float Slight = 0.03f;

    private readonly Dictionary<Factor, float> _edges = new();

    public void Note(Factor factor, float attack, float defend)
    {
        if (!(attack > 0f) || !(defend > 0f)) return;
        _edges[factor] = Edge(factor) + (float)Math.Log(attack / defend);
    }

    // 记完各项后收口：与两边实际战力对不上的归到「其他」。有一边没有战力的不成账
    public bool Close(float attack, float defend)
    {
        if (!(attack > 0f) || !(defend > 0f)) return false;
        _edges.Remove(Factor.Other);
        _edges[Factor.Other] = (float)Math.Log(attack / defend) - _edges.Values.Sum();
        return true;
    }

    public float Edge(Factor factor) => _edges.TryGetValue(factor, out float edge) ? edge : 0f;

    // 这一项让占便宜的一边强几成(24 = 强 24%)
    public int Percent(Factor factor) => (int)Math.Round((Math.Exp(Math.Abs(Edge(factor))) - 1d) * 100d);

    // 影响最大的几项，大的在前
    public List<Factor> Top(int count) => _edges.Where(entry => Math.Abs(entry.Value) >= Slight)
        .OrderByDescending(entry => Math.Abs(entry.Value)).ThenBy(entry => (int)entry.Key).Take(count).Select(entry => entry.Key).ToList();

    // 占便宜最多的几项里偏向攻方(attacking)或守方的；「其他」说不出名堂，不算
    public List<Factor> Reasons(bool attacking, int count) => Top(int.MaxValue)
        .Where(factor => factor != Factor.Other && Edge(factor) > 0f == attacking).Take(count).ToList();

    // 一边的几支军照上个月的掉法，几个月后全都撑不住(组织度到溃退线)；早就撑不住的不算，掉不动的为 -1
    public static int MonthsLeft(IEnumerable<(float before, float after)> troops, float line)
    {
        int longest = 0;
        foreach ((float before, float after) in troops)
        {
            if (after <= line) continue;
            float drop = before - after;
            if (drop <= 0.01f) return -1;
            longest = Math.Max(longest, (int)Math.Ceiling((after - line) / drop));
        }
        return longest;
    }
}

// 会战逐月的折损与胜算
public readonly struct BattleMonth
{
    public readonly float Attack, Defend, Ratio;

    public BattleMonth(float attack, float defend, float ratio)
    {
        Attack = attack;
        Defend = defend;
        Ratio = ratio;
    }
}
