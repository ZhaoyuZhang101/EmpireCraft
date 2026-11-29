using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 公司大事记的一条
public sealed class CompanyNote
{
    public double at = -1d;
    public string text = "";
}

// 一家公司(见 GeneralSystems.CompanySystem)：经营一片或几片厂区(FactorySite.company_id 指回来)，国籍看总部那座城眼下归谁
public sealed class CompanyData
{
    public int id;
    // 全名(带"股份有限公司""株式会社"这类后缀)与地图上标的简称
    public string name = "";
    public string short_name = "";
    // 主营门类(厂的 id，见 FactorySystem.Types)；起名时所在城的文化
    public string sector = "";
    public string culture = "";
    // 国企(国库出钱办的、收归国有的)；私企为 false
    public bool state;
    public long city_id = -1L;
    public double founded = -1d;
    // 东家的宗族(SpecificClan，-1 = 没有)与成立时记下的姓；所属财阀的宗族(-1 = 独立)
    public long clan_id = -1L;
    public string owner = "";
    public long group_clan_id = -1L;
    // 外资：控股的外国(帝国编号，-1 = 本国资本)与出面收购的那家外国公司
    public long foreign_empire_id = -1L;
    public int foreign_company_id;
    public double foreign_since = -1d;
    // 国家在这家私企里的股份(0~0.9，见 CompanySystem.BuyStake)：三成起外资买不走，五成起是国家控股
    public float state_share;
    // 声誉 0~100；资本(抽象的账，并购、熬过萧条靠它)；上一年的盈利、年产值、厂的档次合计
    public float reputation = 30f;
    public float capital;
    public float profit;
    public float value;
    public int scale;
    // 股市(见 StockMarketSystem)：是否上市、何时上的、股价(每家按一百股算)、近三十年的年末股价
    public bool listed;
    public double listed_at = -1d;
    public float price;
    public List<float> prices = new();
    // 大事记(只留最近八条)
    public List<CompanyNote> notes = new();
    // 企业形态(CompanyRules.forms 的 id：shop 商号、firm 公司、corp 有限公司、group 集团……；空 = 旧档还没定)；
    // 字号(名号里随改组留着的那一截)；改过名的不随改组换名
    public string form = "";
    public string head = "";
    public bool renamed;
    // 皇商(古代官府特许专营，见 CompanySystem 行会与皇商一段)：特许的时间(-1 = 没有)
    public double licensed_at = -1d;
    // 特许公司(东印度公司这类殖民地政权，见 CompanySystem 特许公司一段)：那个殖民地国的编号(-1 = 不是)；各家大股东(余下是散户)
    public long charter_kingdom_id = -1L;
    public List<CompanyHolder> holders = new();
    // 东家其人(族谱里的人 PersonalClanIdentity.id，-1 = 还没定)与名字(人没了也留着显示，见 CompanySystem 东家一段)
    public long owner_person_id = -1L;
    public string owner_name = "";
    // 靠山：攀上亲的朝中大臣(Actor.id，-1 = 没有)、名字、攀亲的时间(管 CompanyRules.capital.patron_years 年，见 CompanySystem 攀亲)
    public long patron_id = -1L;
    public string patron_name = "";
    public double patron_since = -1d;
    // 去年交的商税、分的红、接的军需订单(界面看)；上回捐纳助饷的时间
    public float tax_paid;
    public float dividend;
    public float war_orders;
    public double donated_at = -1d;
    // 承办这家官办厂的世家(官督商办，宗族编号，-1 = 没有)、接手的时间、去年拨给它的分成(见 CompanySystem.Contracts)
    public long contractor_clan_id = -1L;
    public double contract_since = -1d;
    public float contract_paid;
}

// 不在帝国里的王国(独立王国、部落、附庸、殖民地、军阀)的公司轻账(见 GeneralSystems.CompanyRealm)：
// 已经记过"把持行业"的行业、本国眼下的企业形态、各行业加价按规模加权的平均
public sealed class CompanyLedger
{
    public List<string> cartel_sectors = new();
    public string company_form = "";
    public float price_gouging;
}

// 一家大股东：宗族与几成股份
public sealed class CompanyHolder
{
    public long clan_id = -1L;
    public string owner = "";
    public float share;
}

// 一国的证券交易所：开业时间、股指(开业那年为 100)与近三十年的年末指数
public sealed class StockExchangeData
{
    // 开在哪个帝国；不在帝国里的王国开的记王国(见 CompanyRealm)
    public long empire_id = -1L;
    public long kingdom_id = -1L;
    public double since = -1d;
    public float index = 100f;
    public float base_cap;
    public List<float> history = new();
}

public sealed class CompanyBook
{
    public int next_id = 1;
    public List<CompanyData> companies = new();
    public List<StockExchangeData> exchanges = new();
}
