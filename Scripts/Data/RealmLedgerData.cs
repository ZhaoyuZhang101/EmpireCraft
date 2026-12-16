using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 列国账(见 RealmLedger)：国从哪里来、到哪里去，与哪一国有过什么名分。随模组存档；旧档没有，读档后按编年与现状补
public sealed class RealmLedgerData
{
    public int next = 1;
    public List<RealmEntry> realms = new();
    public List<RealmTie> ties = new();
}

// 一国(改朝换代的另起一条)
public sealed class RealmEntry
{
    public int n;
    // 王国编号；补记的已亡帝国没有，为 -1
    public long realm = -1L;
    // 做过哪些帝国的中央
    public List<long> empires;
    public string name = "";
    // 帝国名(没有冠头尾的那一段)与皇室：改朝换代按它们认
    public string dynasty;
    public long house = -1L;
    public double from, to = -1d;
    // 从哪一国出来的(n；没有为 0)、缘由(RealmLedger.Causes)
    public int mother;
    public string cause = "";
    // 开国之君：族谱身份与名字
    public long founder = -1L;
    public string founder_name;
    // 怎么没的(RealmLedger.Ends)、亡于哪一国(n)；补记的只有国名
    public string end;
    public int ender;
    public string ender_name;
    public long capital = -1L;
    public int peak;
    public FlagEntry flag;
    // 称帝的年份；没称过为 -1
    public double empire_at = -1d;
    // 极盛时的城(帝国才记)与哪一年记的；亡时这些城落在哪几国手里
    public List<long> land;
    public double land_at = -1d;
    public List<RealmShare> heirs;

    public bool ShouldSerializeempires() => empires is { Count: > 0 };
    public bool ShouldSerializedynasty() => !string.IsNullOrEmpty(dynasty);
    public bool ShouldSerializehouse() => house > 0;
    public bool ShouldSerializeto() => to >= 0d;
    public bool ShouldSerializemother() => mother > 0;
    public bool ShouldSerializecause() => !string.IsNullOrEmpty(cause);
    public bool ShouldSerializefounder() => founder > 0;
    public bool ShouldSerializefounder_name() => !string.IsNullOrEmpty(founder_name);
    public bool ShouldSerializeend() => !string.IsNullOrEmpty(end);
    public bool ShouldSerializeender() => ender > 0;
    public bool ShouldSerializeender_name() => !string.IsNullOrEmpty(ender_name);
    public bool ShouldSerializeempire_at() => empire_at >= 0d;
    public bool ShouldSerializeland() => land is { Count: > 0 };
    public bool ShouldSerializeland_at() => land_at >= 0d;
    public bool ShouldSerializeheirs() => heirs is { Count: > 0 };
    public bool ShouldSerializeflag() => flag != null;
}

public sealed class RealmShare
{
    public int n, cities;
}

// 两国之间的一段名分：上家、下家(交战的不分上下)
public sealed class RealmTie
{
    public int a, b;
    public string kind = "";
    public double from, to = -1d;
    public string end;
    public bool ShouldSerializeto() => to >= 0d;
    public bool ShouldSerializeend() => !string.IsNullOrEmpty(end);
}
