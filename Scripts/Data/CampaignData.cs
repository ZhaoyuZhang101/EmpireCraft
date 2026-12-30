using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 一场仗的战役档案(见 WarCampaigns)：战争对象清掉以后还在，随存档
public sealed class CampaignWar
{
    public long war = -1L;
    public string name = "";
    public long attacker = -1L, defender = -1L;
    public string attacker_name = "", defender_name = "";
    public double start, end = -1d;
    // 1 攻方胜、-1 守方胜、0 议和或还没打完
    public int winner;
    public List<Campaign> battles = new List<Campaign>();
    // 收场时从战报里摘下来的要事(战争对象清掉时战报跟着没了)
    public List<WarChronicleEntry> log;
    public bool ShouldSerializelog() => log != null && log.Count > 0;
}

// 一役：一座城下接连打的几个月
public sealed class Campaign
{
    public int no;
    public long city = -1L;
    public string city_name = "";
    public int x, y;
    // 这一役的攻守；forward：这一役的攻方是全战的攻方
    public long attacker = -1L, defender = -1L;
    public string attacker_name = "", defender_name = "";
    public bool forward = true;
    public double start, last, end = -1d;
    public string terrain = "";
    // 最近一次分出的胜负：1 攻方、-1 守方、0 相持
    public int verdict;
    // 打到过城下；城破了
    public bool siege, taken;
    public int months;
    // 头一个月、到场最多时的兵力，前后折损
    public int first_attack, first_defend, peak_attack, peak_defend, lost_attack, lost_defend;
    // 逐月的时间；太长的并成几个月一格(step)。小仗只留摘要，这两样为空
    public int step = 1;
    public List<double> at;
    public List<CampaignCorps> corps;
    public bool ShouldSerializeat() => at != null;
    public bool ShouldSerializecorps() => corps != null;
}

// 参战的一支军
public sealed class CampaignCorps
{
    // 团练、城主私兵合记一支，编号 -2
    public long id = -1L;
    public string name = "", general = "";
    public long general_id = -1L, general_identity = -1L, kingdom = -1L;
    public bool attacking;
    // 老练几等(见 CorpsVeterancy.Tier)；-1 不论
    public int veteran = -1;
    // 与 Campaign.at 对齐的到场兵力，没到是 0；打完剩多少、折了多少
    public List<int> men = new List<int>();
    public int left, lost;
}
