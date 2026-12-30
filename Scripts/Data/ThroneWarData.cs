using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 一国的王位之争(见 ThroneWarSystem)，存在 KingdomExtraData.throne_war；没有争位的国为空
public sealed class ThroneWarState
{
    public const int Rally = 1, War = 2;

    public int stage = Rally;
    public double since = -1d, stage_since = -1d;
    // 先君(族谱身份)
    public long dead_identity = -1L;
    public string dead_name = "";
    // 坐着都城的那一家(族谱身份)：开头是照继承法该即位的人，开战前加冕；别家得位就换成他
    public long incumbent = -1L;
    public List<ThroneClaimant> claimants = new();
    public List<ThroneLord> lords = new();
    // 争位开始时本国的城与都城：定局时照它收回
    public List<long> cities = new();
    public long capital = -1L;
}

public sealed class ThroneClaimant
{
    public const int Direct = 0, Agnate = 1, Cognate = 2, Natural = 3;
    // 眼下如何：还在争、让位、赎买弃权、判其弃权、败、分国、得位、身故
    public const int Standing = 0, Yielded = 1, Bought = 2, Barred = 3, Beaten = 4, Parted = 5, Crowned = 6, Dead = 7;

    public long identity = -1L;
    public string name = "";
    public int kind;
    // 与先君隔几步血亲
    public int blood;
    public bool lawful, designated;
    // 本就君临的别国(没有 = -1)；开战后领着打的那一国(别国之君就是他本国)
    public long home = -1L;
    public long realm = -1L;
    public long war = -1L;
    // 开战时手里有争位之国几成的城
    public float start_held;
    public int state;
    // 押注他的邻国
    public List<long> backers = new();
    // 仗打完了、等着下个月收场的结果(-1 = 没有；WarWinner 的值)
    public int verdict = -1;
}

public sealed class ThroneLord
{
    public long city = -1L;
    public string want = "";
    // 各家应下他的要价(族谱身份)
    public List<long> offers = new();
    // 跟了谁(族谱身份；-1 = 未定)
    public long side = -1L;
}

// 了结的旧案
public sealed class ThroneWarRecord
{
    public double at = -1d;
    public string text = "";
}

// 起兵争位的国记着争的是哪一国：那国先亡了，他接着用它的国号
public sealed class ThroneBid
{
    public long target = -1L;
    public long identity = -1L;
    public long capital = -1L;
    public string name = "";
    public List<long> cities = new();
}
