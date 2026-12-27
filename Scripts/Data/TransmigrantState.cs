using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

// 穿越政体的国家记录(见 GeneralSystems.TransmigrantSystem)：降临、元老院席位、执委会主席任期、阶段、出版指导小组刊行过的书
public sealed class TransmigrantState
{
    public double landed_at = -1d;
    public int landed_year;
    // 落脚的城；附近有叫临高的城或村镇时为真(落脚的营地叫百仞)
    public long base_city_id = -1L;
    public bool starter_factory_founded;
    public bool lingao_native;
    // 元老院五百二十一席(席位固定，元老故去由子女一人继承，见 TransmigrantSystem.Succeed)
    public List<SenatorSeat> seats = new();
    // 执委会主席：席位号、当选时间、连任到第几届、上一位连任两届卸任的主席(隔一届才能再选)
    public int chairman_seat = -1;
    public double chairman_elected_at = -1d;
    public int chairman_terms;
    public int barred_seat = -1;
    // 上回提请换任主席是哪一年(一年至多表决一次，见 TransmigrantSystem.CallRecall)
    public int recall_year = -1;
    // 已宣布的阶段：1 降临·临时执委会，2 第一届执委会，3 共同纲领，4 大宋澳洲行在，5 元老院内阁，6 北伐功成(澳宋帝国)
    public int stage = 1;
    // 出版指导小组：下回刊行的时间、刊行过的技术
    public double next_publish_at = -1d;
    public List<string> released_techs = new();
    // 扩张：下回可以用兵的时间、开拓的新城数(见 TransmigrantSystem.Growth)
    public double next_campaign_at = -1d;
    public int towns_founded;
    // 伪装：名义上的宗主(帝国编号，-1 没有)、是否已撕破脸(见 TransmigrantSystem.Reveal)
    public long disguise_lord_id = -1L;
    public bool revealed;
    // 治安军已撤销番号并入国民军(只并一次，见 FormationSystem.MergeEarly)
    public bool security_merged;
    // 归化台账已建好(旧档读入后补一次，见 NaturalizationSystem)；培养重点(NaturalizationState，-1 按需)
    public bool naturalization_seeded;
    public int naturalization_focus = -1;
    // 归化容量的倍数(全体大会、全岛平定加大，见 TransmigrantSystem.Events)；看守内阁到哪一年(之前归化慢下来)
    public float naturalization_boost = 1f;
    public int caretaker_until = -1;
    // 原著节点事件：事件 → 发生的年份(-1 是旧档没赶上)
    public Dictionary<string, int> events;
    // 女仆状态委员会已设(生活秘书制度从这里起)；发动机行动到哪一年、运回多少人；霸王行动那场仗；海上霸权；大陆攻略已开始
    public bool maid_committee, sea_hegemony, mainland;
    public int engine_until_year = -1;
    public float engine_moved;
    public long overlord_war_id = -1L;
    // 流通券累计发了多少(见 TransmigrantSystem.Fiscal)
    public long scrip_issued;
    // 元老分派：各城、工场派够了几成(每年算，见 TransmigrantSystem.Postings)；生活秘书人数；技术漏出去几回
    public float district_cover = 1f, workshop_cover = 1f, secretaries;
    public int leaks;
    // 外派站(见 TransmigrantSystem.Stations)
    public List<AosongStation> stations = new();
    // 伪装期朝廷的疑心 0~100；来围剿的那场仗、哪一年来的(见 TransmigrantSystem.Siege)
    public float suspicion;
    public long siege_war_id = -1L;
    public int siege_year;
    // 募来整训的丁壮：城编号 → 人数，满一年编为合格军人(见 TransmigrantSystem.Recruit)
    public Dictionary<long, float> trainees;
    // 先要拿下的门户(王国法理编号)；上回挑定或去打门户是哪一年(见 TransmigrantSystem.Gateway)
    public List<long> gateways;
    public int gateway_year;
    // 落在西方(见 TransmigrantSystem.West)：发特许状的君主(王国编号)、今年买军火的国家、打退过列强讨伐。旧档一律按不在西方
    public bool western, powers_repelled;
    public long patron_id = -1L;
    public List<long> arms_clients;
}

// 外派站：设在哪座城、哪年设的、累计赚了多少
public sealed class AosongStation
{
    public long city_id = -1L;
    public int year;
    public long earned;
}

public sealed class SenatorSeat
{
    public int seat;
    public string surname = "";
    public string given = "";
    public bool male = true;
    // 按游戏年记的出生年
    public int birth_year;
    // 1 是原班穿越者，往下是继承席位的子孙
    public int generation = 1;
    // 落成了实体的元老(主席、驻县办主任、名臣名将)；-1 只在名册上
    public long actor_id = -1L;
    // 那位元老的族谱身份(2026-12-02 君主改纯数据：主席并回人口、再落成会换单位编号，席位照族谱身份跟上；旧档 -1，头一回查到时补记)
    public long identity_id = -1L;
    // 原著名册的行号(Scripts/Regimes/Configs/Transmigrant/Senators.csv)；-1 是自动起名的元老或继承人
    public int roster = -1;
}
