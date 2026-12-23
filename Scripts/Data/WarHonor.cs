using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 集结成一路的大军(见 HostCommand)：主将是谁、统哪几支军、去打哪里。记在帝国核心国(没有帝国的就是本国)上随存档走
public sealed class HostArmy
{
    public long marshal_identity = -1L;
    public long marshal_actor = -1L;
    // 官名的本地化键
    public string title = "";
    public List<long> corps = new();
    public long target = -1L;
    public double since = -1d;
}

// 一场仗里一位将领的功与过(见 WarHonors)。打仗时记在战争上，收场后按国转成待论功的案
public sealed class WarHonor
{
    public long identity = -1L;
    public long actor = -1L;
    // 替哪一国(帝国核心国)打的
    public long realm = -1L;
    // 当时统哪支军；统帅、不带军的主将为 -1
    public long corps = -1L;
    public float merit;
    public float fault;
    public bool marshal;
    public bool supreme;
}

// 收了场、还没论功的一场仗：下个月结算(见 WarHonors.MonthTick)
public sealed class WarHonorCase
{
    public string foe = "";
    // 1 赢、0 议和、-1 输
    public int won;
    // 收场时全国在军的兵
    public float host;
    public string supreme_title = "";
    public List<WarHonor> honors = new();
}
