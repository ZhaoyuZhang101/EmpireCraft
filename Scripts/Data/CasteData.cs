using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 种姓册(见 CasteSystem)，随存档；旧档没有就是空的。一个文明一本，不按国分：键是文明(天下标识)
public sealed class CasteWorld
{
    public Dictionary<string, CasteOrder> orders = new();
}

public sealed class CasteOrder
{
    // 这个文明的城(主流文化)有几座、种姓规矩有多严(0~1)，年度快照
    public int cities;
    public float strict;
    // 废除种姓的时间、废除前有多严
    public double abolished_at = -1d;
    public float abolished_from;
    public int next_id;
    // 外族编成的新种姓，一族一个
    public List<CasteGroup> groups = new();
    // 正在这个文明里当政、还没编入的外族，键是来源文化
    public Dictionary<string, CasteArrival> arrivals = new();
    // 不按出身算的宗族：升了等的本地王族(等第)、归在某个新种姓名下的(GroupBase + 新种姓 id)
    public Dictionary<long, int> houses = new();
}

public sealed class CasteGroup
{
    public int id;
    public string culture = "";
    public int rank;
    public double since = -1d;
}

public sealed class CasteArrival
{
    // 当政几年、其中奉外教几年、失势几年；同本地王族联姻、大布施过几回；婆罗门认可到多少
    public int ruled, foreign_faith, gone, bonds;
    public float favor = -1f;
}
