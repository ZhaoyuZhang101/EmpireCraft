using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 一国的等级会议(见 EstatesSystem)，存在 KingdomExtraData.estates；没开过会、没立过约的国为空
public sealed class EstatesState
{
    // 眼下管不管得着(入了帝国、改了政体的停着，约章留着)
    public bool active = true;
    // 正开着的会；没开 = 空
    public EstatesSession session;
    public double last_at = -1d;
    // 上回见到的国君(族谱身份)：换了人才算新王即位
    public long ruler = -1L;
    public List<EstatesClause> clauses = new();
    // 强征过几回、没退还的强征之款
    public int forced;
    public long owed;
    // 贵族联盟的声势 0～100；起兵后领头的国与那场仗、开战时手里几成的城、打完了等着收场的结果(-1 = 没有)
    public float league;
    public long realm = -1L, war = -1L;
    public float start_held;
    public int verdict = -1;
    // 起兵时本国的城与都城：收场照它收回
    public List<long> cities = new();
    public long capital = -1L;
    public string leader = "";
    // 内战胜负留下的倾向(正 = 王权占上风)；走上哪条路：-1 议会王权、0 共治、1 绝对王权
    public float sway;
    public int road;
    // 正主动出兵在外(每月记一次，征兵时用)
    public bool abroad;
    public List<ThroneWarRecord> records = new();
    // 强征、强行散会过几回还没了断；眼下起兵的是不是议会、领兵的人(族谱身份)
    public int defied;
    public bool parliament;
    public long leader_id = -1L;
    // 废了国王、护国公当政；从何时起；旧王室还能迎回的人(族谱身份，先后为序)
    public bool commonwealth;
    public double commonwealth_at = -1d;
    public List<long> royals = new();
    // 贵族被养在宫廷里的程度(0～100)
    public float court;
    // 养成过、还没散
    public bool courtly;
}

public sealed class EstatesSession
{
    // 为什么开会：war 军费、debt 亏空、crown 新王即位、regular 约定之期
    public string cause = "";
    public double since = -1d;
    public long ask, base_ask;
    // 吩咐再议几个月(这几个月国王不自己拿主意)
    public int hold;
    public List<EstatesStand> stands = new();
}

public sealed class EstatesStand
{
    public int estate;
    public int seats;
    // 占多大一份(出钱照它分)
    public float weight;
    public List<string> wants = new();
    public bool granted, haggled;
}

// 立下的约
public sealed class EstatesClause
{
    public string key = "";
    public int estate;
    public double since = -1d;
    // 到何时为止(-1 = 长久)
    public double until = -1d;
    // 违过几回
    public int broken;
}
