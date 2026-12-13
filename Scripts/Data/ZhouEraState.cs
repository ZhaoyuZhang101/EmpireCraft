using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 周制的天下大势(见 ZhouEraSystem)：西周 → 春秋 → 战国 → 统一
public sealed class ZhouEraState
{
    // 0 西周 / 1 春秋 / 2 战国 / 3 统一
    public int era;
    public double era_since = -1d;
    // 天子王畿所在(东迁判断用)
    public long royal_capital_id = -1L;
    // 霸主(春秋)：诸侯纳贡、霸主调停诸侯战争、率诸侯攘夷勤王
    public long hegemon_id = -1L;
    public double hegemon_since = -1d;
    public int conferences;
    // 称王的诸侯(春秋僭越、战国相王)、推行变法的诸侯
    public List<long> kings = new();
    public List<long> reforms = new();
    // 合纵所抗之国与合纵各国；连横依附所抗之国的弱国
    public long coalition_target = -1L;
    public List<long> coalition = new();
    public List<long> horizontal = new();
    // 今年没向霸主纳贡的诸侯(不朝)
    public List<long> defiant = new();
    // 东迁的时间(-1 = 未东迁)
    public double eastward_at = -1d;
    // 春秋开始时的诸侯数、已灭之国数、是否发生过权臣瓜分大国
    public int vassals_at_spring;
    public int annexed;
    public bool partitioned;
    public double last_year = -1d;
    public double last_month = -1d;
    public List<CourtLogEntry> log = new();
    // 受胙的诸侯(国 id → 赐胙的时间)；天子上回兴师讨伐夷狄的时间(见 ZhouEraSystem.GrantZuo、CallToRepel)
    public Dictionary<long, double> zuo = new();
    public double repel_called_at = -1d;
    // 本文化第一次进宗法分封时按资历选定为唯一王室的时间(-1 = 不是这样定的，旧档或别的途径改的周制；
    // 见 TribalFissionService.SettleRoyalHouse、ZhouEraSystem.RealmOfCulture)
    public double royal_settled_at = -1d;
    // 出奔在外的公子、失位之君(见 ZhouSuccession)；争立的王子(族谱身份，-1 = 没有)与起事的时间
    public List<ZhouExile> exiles = new();
    public long royal_rival_id = -1L;
    public double royal_rival_since = -1d;
    // 诸侯摄政(国人暴动、天子出奔，见 ZhouSuccession.Regency)：摄政之国、出奔的天子(族谱身份)、何时起；-1 = 没有
    public long regent_kingdom = -1L;
    public long regent_king = -1L;
    public double regent_since = -1d;
    // 王畿各城；逐王的国、他是不是诸侯出身(待时代下移)、何时、上回议勤王、失去的都城；上回诸侯献城(见 ZhouAllegiance)
    public List<long> royal_domain = new();
    public long usurper_id = -1L;
    public bool usurper_vassal;
    public double usurped_at = -1d;
    public double rallied_at = -1d;
    public long lost_capital_id = -1L;
    public double refuge_at = -1d;
}

// 出奔之人：族谱身份、本国、寄居之国、何时出奔
public sealed class ZhouExile
{
    public long person;
    public long home;
    public long host;
    public double since;
}
