using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 维京出海(见 VikingSystem)，随存档
public sealed class VikingWorld
{
    public int next_id = 1;
    public List<LongshipFleet> fleets = new();
    // 各国被抢怕了几分、买了几年平安
    public Dictionary<long, VikingVictim> victims = new();
    // 抢成过的：哪座城、哪一年
    public List<VikingSack> sacks = new();
    // 落脚立国的：哪一国、哪一年
    public Dictionary<long, double> settled = new();
}

// 一队长船：path 是航路(一格一格的 x、y 连着存，头是港口、尾是要抢的城外)
public sealed class LongshipFleet
{
    public const int Out = 0, Home = 1, Winter = 2;

    public int id;
    public long kingdom_id = -1L, from_id = -1L, target_id = -1L;
    public int ships, state;
    public float men;
    public List<int> path = new();
    // 走到第几段(月初)、哪时候记的；越冬过了几个月
    public float at;
    public double at_time;
    public int months;
    public int money, food;

    public bool ShouldSerializemonths() => months > 0;
    public bool ShouldSerializemoney() => money > 0;
    public bool ShouldSerializefood() => food > 0;
}

public sealed class VikingVictim
{
    public float fear;
    // 每年交给谁、一年多少、交到什么时候
    public long paid_to = -1L;
    public int toll;
    public double paid_until = -1d;
}

public sealed class VikingSack
{
    public long city_id, kingdom_id;
    public double at;
    // 有没有修道院一起遭劫(画火用)
    public bool abbey;
}
