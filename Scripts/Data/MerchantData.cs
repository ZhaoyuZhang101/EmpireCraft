using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 市镇的特许状与自立之势(存在城上，见 TownCharterSystem)
public sealed class TownState
{
    // 0 没有、1 市集之权、2 市政自理、3 自由之城
    public int charter;
    public double since = -1d;
    // 每年缴的定额
    public long due;
    // 正在求的那一档(0 = 没在求)、何时开口、国王加过价没有
    public int want;
    public double asked_at = -1d;
    public bool raised;
    public double answered_at = -1d;
    // 被回绝、被强征几回；自立之势 0～100
    public int refused, forced;
    public float autonomy;
    // 行会(见 GuildSystem)；空 = 没有市政可争
    public GuildState guild;
}

// 闭城自立的市：打的是哪一仗、胜负
public sealed class TownRevolt
{
    public long city = -1L, crown = -1L, realm = -1L, war = -1L;
    public double since = -1d;
    public int verdict = -1;
}

// 商盟对一国的禁运
public sealed class LeagueBan
{
    public long realm = -1L;
    // seize 扣货、attack 攻打盟城
    public string cause = "";
    public double since = -1d;
    public long claim;
    public bool mediated;
    // 跟着一同禁运的国家
    public List<long> allies = new();
    // 断航到现在，两边各少赚多少
    public double lost_league, lost_realm;
}

public sealed class TradeLeague
{
    public long id = -1L;
    public string name = "";
    public double since = -1d;
    // 最富的一座是盟首，钱庄开在那里
    public long head = -1L;
    public List<long> members = new();
    public List<LeagueBan> bans = new();
    // 钱庄倒闭到何时
    public double bank_closed = -1d;
}

public sealed class CityLoan
{
    public long league = -1L, realm = -1L, principal;
    public double since = -1d, until = -1d;
}

public sealed class MercenaryBid
{
    public long realm = -1L, price;
}

public sealed class MercenaryCompany
{
    public long id = -1L;
    public string name = "";
    // 团长的族谱身份
    public long captain = -1L;
    public float men, full;
    // 兵种(CorpsArmSystem.Arm)；名声 1～5
    public int arm, fame = 3;
    public double since = -1d, idle_since = -1d;
    // 没人雇时落脚的城；手里的钱
    public long city = -1L, purse;
    // 雇主、每月价、到何时；连着欠了几个月、逐月发没发(1 发、0 欠)
    public long employer = -1L, price;
    public double hired_at = -1d, until = -1d;
    public int owed;
    public List<int> pays = new();
    // 这份合约里打了几个月仗、折了多少人
    public int fought;
    public float lost;
    // 待雇时各国的出价，头一家开口的时候
    public List<MercenaryBid> bids = new();
    public double bid_at = -1d;
    public List<LegionPopulationContribution> population = new();
}

// 西方的商业城市与雇佣兵：跟着世界存一份
public sealed class MerchantWorld
{
    public List<TownRevolt> revolts = new();
    public List<TradeLeague> leagues = new();
    public List<CityLoan> loans = new();
    // 赖过账的国 → 何时
    public Dictionary<long, double> defaults = new();
    public List<MercenaryCompany> companies = new();
}
