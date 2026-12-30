using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 列强均势(见 PowerBalance)，随存档
public sealed class PowerBalanceData
{
    // 眼下的各席(从强到弱)、独大的那一国(-1 = 没有)
    public List<long> seats = new();
    public long dominant = -1L;
    // 上一家独大的是谁、最后一年独大是什么时候(打输的时候多半已掉下来了，和会上仍按独大算)
    public long last_dominant = -1L;
    public double last_dominant_at = -1d;
    // 和会：签字的各国、互不开战到什么时候；打完还没开的(战胜、战败的各席)
    public List<long> signed = new();
    public double truce_until = -1d;
    public List<long> winners = new(), losers = new();
    // 上回被瓜分的时间
    public Dictionary<long, double> partitioned = new();
}
