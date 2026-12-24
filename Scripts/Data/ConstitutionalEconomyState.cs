using System.Collections.Generic;

namespace EmpireCraft.Scripts.Data;

public sealed class CompletedTradeVoyage
{
    public double timestamp;
    public long origin_city_id;
    public long destination_city_id;
    public bool foreign_kingdom;
    public int delivered_gold;
}

// 一件议会表决过的诉求(见 ParliamentBillSystem)：谁提的、各党怎么投、结局
// (outcome：running 施行中 / completed 办成 / aborted 中途作罢 / rejected 否决 / failed 通过了却没能施行)
public sealed class ParliamentBillRecord
{
    public string claim = "";
    public string sponsor = "";
    public string sponsor_name = "";
    public double proposed = -1d;
    public double closed = -1d;
    public int yes, no, abstain;
    public bool passed;
    // 执政一方提的(有党纪)
    public bool government;
    public string outcome = "";
    // 党 id → 投票(1 赞成 / 0 弃权 / -1 反对)、席位、当时的党名
    public Dictionary<string, int> votes = new();
    public Dictionary<string, int> seats = new();
    public Dictionary<string, string> names = new();
}

// 议会的一个议席：属于哪个派系、由谁出任。actor_id < 0 表示空缺（该派系没有合适人选）。
public sealed class ParliamentSeat
{
    public string faction_id = "";
    public long actor_id = -1L;
    // 普选后的选区(行政区所在国 id)；-1 表示全国统一分配
    public long district_kingdom_id = -1L;
}

// 一个行政区的地方政治(见 ProvincialPoliticsSystem)
public sealed class ProvincePolitics
{
    // 地方选举选出的执政党(省长所属政党)；空 = 还没办过地方选举
    public string governing_party_id = "";
    // 各党在本省的支持率(0~1)：地方选举时记一次，玩家资助/打压后即时重算
    public Dictionary<string, float> vote_shares = new();
    public double last_election = -1d;
    // 玩家资助(+)/打压(-)对各党本省得票的影响(-0.5~0.5)，逐年回落
    public Dictionary<string, float> influence = new();
}

// 执政党的跨届施政议程：修改一条宪法条款，需要在议会里攒够票数(见 ParliamentSystem.UpdateAgenda)
public sealed class GovernmentAgenda
{
    public string clause = "";
    public string target = "";
    // 推动议程的政党；换届后新政府主张一致就接手，否则废止
    public string party_id = "";
    public float progress;
    public double started_at = -1d;
    // 上一次结算时的支持议席占比与修宪门槛(界面显示用)
    public float support;
    public float threshold;
    public bool stalled;
    // 开始卡在二读(票数不够)的时间；-1 表示没有卡住
    public double stalled_since = -1d;
}

// 一个外国对本国施加的理念压力(民意系统每年重算，只用于显示和转化)
// 某一年的民心(见 IdeologyClimate.Record)：全国人口在四根轴上的重心、各理念占几成
public sealed class IdeologyYear
{
    public double at = -1d;
    public float[] axes;
    public Dictionary<string, float> shares = new();
}

public sealed class IdeologyPressureSource
{
    public long empire_id = -1L;
    public string empire_name = "";
    public EmpireCraft.Scripts.GeneralSystems.PartyIdeology ideology;
    public float amount;
}

// 一家财阀(见 ConglomerateSystem)：哪个宗族、字号、起家的时间与城、占本国工业的份额(0~1)、出钱扶持的政党
// 政制沿革的一笔(见 GovernmentForm)：哪年起、是哪一种(GovernmentForm 的主名键)
public sealed class GovernmentFormRecord
{
    public double since = -1d;
    public string form = "";
}

public sealed class ConglomerateData
{
    public long clan_id = -1L;
    public string name = "";
    public double since = -1d;
    public long city_id = -1L;
    public float share;
    public string party_id = "";
}

public sealed class ConstitutionalEconomyState
{
    // —— 央行币制、战后、国家预算(见 MacroEconomyState) ——
    public MacroEconomyState macro = new();

    // —— 民意与理念压力(见 PublicOpinionSystem) ——
    // 0 满意 / 1 异见 / 2 抵制 / 3 革命浪潮
    public int opinion_level;
    public int opinion_wave_years;
    // 革命浪潮中已经为顺应民意举行过几次提前大选；选举仍未让民意所向的政党上台时转为现代革命
    public int opinion_wave_elections;
    // 去年是否处于全国总罢工(罢工城市 ≥30%)；用于只在总罢工开始时记一次史书
    public bool general_strike;
    // 今年 WarBox 示威/罢工城市占全国城市的比例(年度结算时统计，民意计算读取)
    public float strike_share;
    public float demonstration_share;
    // 意识形态演变(见 IdeologyDynamicsSystem)：
    // 疲劳度 0~100(宣传越久越空洞)；经济趋势(近十年繁荣度变化，金融危机记为衰退)；
    // 上次检查时的元首(换人即路线之争)、现行路线；每年的全国繁荣度(最多 11 年)；看到的宪法序号(换宪法即重置疲劳)
    public float ideology_fatigue;
    public float economic_trend;
    public bool economic_crisis;
    public long ideology_line_head_id = -1L;
    public string ideology_line = "";
    public List<float> prosperity_history = new();
    // 近十年的民心(最多 11 年，旧档从空开始记，见 IdeologyClimate)
    public List<IdeologyYear> ideology_years = new();
    public int ideology_constitution_number;
    // 言论压力 -100~100：正 = 要求放开言论，负 = 要求收紧；越过 ±50 言论自由改一档后归零(见 IdeologyDynamicsSystem)
    public float speech_pressure;
    // 思想解放期开始时间(-1 = 没有)；被压抑的思想 0~100(高压下不信立国理念、又不敢说的人积累，遇事爆发)；
    // 上一年的言论自由(改为宽松即开启解放期)
    public double liberation_started = -1d;
    public bool liberation_announced_end = true;
    public float suppressed_thought;
    public string last_speech = "";
    // 复辟帝制(见 RestorationSystem)：0 = 无，1 = 筹备(筹安会、劝进)，2 = 已称帝；
    // 阶段开始时间、发起复辟的元首、现任元首上台时间、上次复辟失败的时间(冷却用)
    public int restoration_stage;
    public double restoration_started = -1d;
    public long restoration_head_id = -1L;
    public long tenure_head_id = -1L;
    public double tenure_since = -1d;
    public double restoration_failed_at = -1d;
    public float opinion_support;
    public float opinion_dissent;
    // 顺应民意(见 PublicOpinionSystem.AcceptPreferred)：让步换来的异见减免(逐年消退)与上次让步的时间。旧档 0 / -1
    public float opinion_concession;
    public double opinion_accepted_at = -1d;
    // 诉求立下的国策(见 ClaimPolicySystem)：移民 -1 驱逐 / 0 常态 / 1 开放；金融 -1 缩减 / 0 常态 / 1 霸权
    public int migration_policy;
    public int finance_policy;
    public string opinion_preferred = "";
    public List<IdeologyPressureSource> ideology_pressure = new();
    public string stable_culture = "";
    public double stable_culture_since = -1d;
    public double last_economy_update = -1d;
    public double last_ai_constitution_attempt = -1d;
    public double capitalist_candidate_since = -1d;
    public double capitalist_decline_since = -1d;
    public bool capitalist_budding;
    // 上帝模式强制催生的萌芽：条件不足时也不会消退
    public bool capitalist_budding_forced;
    public List<CompletedTradeVoyage> recent_trade = new();
    // —— 政党(开放党禁后，见 PartySystem) ——
    public bool parties_reorganized;
    public double last_party_update = -1d;
    // Annual social spending requires a researched party program and a funded treasury.
    public int welfare_level;
    public bool welfare_funded;
    // —— 共和(见 RepublicSystem) ——
    public bool is_republic;
    // 剧本定死的旗号(PartyIdeology 的序号，-1 = 没定)：君主国、君主立宪没有立国理念，以前旗号跟着执政党走，
    // 一换届世界阵营就跟着变色(见 WarlordEraSystem.GovernmentIdeology)。只在不是共和国时管用
    public int flag_ideology = -1;
    public EmpireCraft.Scripts.GeneralSystems.PartyIdeology republic_ideology;
    public double republic_since = -1d;
    // —— 体制老化(见 RegimeAgeingSystem) ——
    // 老化 0~100；记的是哪个体制(共和起始年，立宪君主国 -2，旧档 -1 = 还没接上)与它的起点；第几共和(旧档 0)；
    // 满额的时间、平定过几场、上回改革减老化的时间；满额后正走哪条路(RegimeFall)
    public float regime_ageing;
    public double regime_epoch = -1d;
    public double regime_since = -1d;
    public int republic_number;
    public double regime_full_since = -1d;
    public int regime_survivals;
    public double regime_reform_at = -1d;
    public int regime_fall;
    // —— 时局与立国理念(见 IdeologyMoodSystem、FoundingIdeologySystem) ——
    // 各种时局眼下多深(0~1)；上回改立国理念的时间
    public Dictionary<string, float> ideology_moods = new();
    public double founding_changed_at = -1d;
    // —— 贫富差距(见 WealthGapSystem) ——
    // 差距 0~100；资本家里肯让步的占几成(-1 = 还没算过)；两派上回争出结果的时间；是否已记过"悬殊"
    public float wealth_gap;
    public float capital_moderates = -1f;
    public double capital_contest_at = -1d;
    public bool wealth_gap_high;
    // 0 = legacy/unset, 1 = common era, 2 = republic era.
    public int republic_calendar_mode;
    // 0 = stable, 1 = provisional government, 2 = constitution drafting.
    public int republic_transition_stage;
    public double republic_transition_started = -1d;
    public bool republic_first_election_pending;
    // 一党制时的执政党 id；空表示多党制
    public string one_party_id = "";
    // —— 党禁与选举制度(见 PartyBanSystem) ——
    // 统一战线：党禁关闭时仍合法存在、参加选举的友党(执政党除外)
    public List<string> allied_party_ids = new();
    // true = 民主集中制(代表大会逐级推选)，false = 普选
    public bool democratic_centralism;
    // 党禁关闭期间积累的重开压力(0~100)，满了重新开放党禁
    public float party_ban_reopen_pressure;
    public double party_ban_since = -1d;
    public double last_party_ban_check = -1d;
    // 上回自发立新党的时间：每 PartySystem.FoundCooldownYears 年至多立一个(见 PartySystem.TryFoundParty)
    public double party_founded_at = -1d;
    // 独裁度计算用：当前执政党连续执政的起点
    public string ruling_streak_party_id = "";
    public double ruling_streak_since = -1d;
    // 已按哪个帝国核心改用核心名作国号(-1 = 未改)
    public long named_after_core_id = -1L;
    // 华夏唯一合法政府以天下基名为国号(见 RealmNamingSystem.Modern)：所据天下的主核心(-1 = 未用)
    public long named_after_tianxia_lead_id = -1L;
    // 废君压力(见 RepublicSystem.UpdateAbolitionPressure)：已能废除君主制却迟迟不废、非保守派占优时逐年加剧
    public float abolition_pressure;
    public double abolition_pressure_since = -1d;
    // 国库亏空(帝国核心国库 <0)开始的时间(-1 = 没有亏空)，见 EmpireBankruptcySystem
    public double bankrupt_since = -1d;
    // 革命建立的政府(地方互保同盟打赢后建国等)：军阀时期里即使不是中央也保留正常国家地位
    public bool revolutionary_government;
    // —— 革命形势(见 RevolutionSystem) ——
    // 矛盾积累、革命组织(0~100)；领头的党(空 = 秘密结社)与纲领；阶段：0 平静 1 暗流 2 成熟 3 起事
    public float revolution_tension;
    public float revolution_org;
    public string revolution_party_id = "";
    public int revolution_ideology = -1;
    public int revolution_stage;
    // 形势最大的成因(界面显示)；今年点火的那件事(语言键后缀，空 = 没有)与时间；血案的时间
    public string revolution_cause = "";
    public string revolution_spark = "";
    public double revolution_spark_at = -1d;
    public double revolution_massacre_at = -1d;
    // 当局最近一次应对："repress" / "concede"
    public string revolution_response = "";
    public double revolution_response_at = -1d;
    public bool revolution_response_by_player;
    // 起事失败后余党转入地下；这场革命战争里外国已有几家下场
    public bool revolution_underground;
    public int revolution_interventions;
    // 逊位谈判(和平改制先谈一年)：开始时间、逼宫的党、路数("mass" 凭选票 / "coup" 握有军队)
    public double abdication_talks_since = -1d;
    public string abdication_party_id = "";
    public string abdication_route = "";
    // 君主上一次拒绝逊位的时间(见 RevolutionSystem.ResolveTalks)：五年里不再谈，组织够了就起兵；旧档 -1
    public double abdication_refused_at = -1d;
    // 革命后流亡在外的废君与他投奔的国家(见 RepublicSystem.ResolveRevolutionaryRoyalFate)；旧档 -1
    public long exiled_monarch_id = -1L;
    public long exiled_monarch_refuge = -1L;
    // 革命之后：成功的时间；阶段 1 激进 2 回摆 4 落幕；激进程度(0~100)；清洗过几回；领着革命的人；上一次旧党反扑
    public double post_revolution_since = -1d;
    public int post_revolution_phase;
    public float post_revolution_radical;
    public int post_revolution_purges;
    public long post_revolution_leader_id = -1L;
    public double post_revolution_counter_at = -1d;
    // 正式建政的时间(见 WarlordEraSystem.Formalize)：军阀时期的临时政府立足几年后各自制宪转正，照旧争夺中央；-1 = 还没有
    public double formal_government_at = -1d;
    // —— 经济周期(见 EconomicCycleSystem)：工业时代起市面有兴衰 ——
    // 阶段：0 不随行情(前工业、统制经济) 1 复苏 2 繁荣 3 过热 4 恐慌 5 萧条；景气热度 0~100；进这一阶段的时间
    public int cycle_phase;
    public float cycle_heat;
    public double cycle_phase_since = -1d;
    // 这场萧条还要几年；起因("bubble" 泡沫破灭 / "contagion" 外来 / "tariff" 关税战 / "war" 战后)与传来的国家；历次危机数、上一次的时间
    public int cycle_depression_years;
    public string cycle_cause = "";
    public long cycle_contagion_from = -1L;
    public int cycle_crises;
    public double cycle_last_crisis = -1d;
    // 当局的对策："" 还没定 / "laissez" 听其自然 / "stimulus" 兴办工程 / "austerity" 紧缩 / "tariff" 高筑关税；何时定的、是否亲自拍板
    public string cycle_response = "";
    public double cycle_response_at = -1d;
    public bool cycle_response_by_player;
    // —— 劳工(见 LabourSystem) ——
    // 工会声势 0~100；工会的地位：-1 取缔 / 0 默许 / 1 合法；劳动立法 0~2 档；谈下来的工钱 0~3 档
    public float union_strength;
    public int union_status;
    public int labour_law;
    public int wage_level;
    // 工潮：0 没有 / 1 罢工潮 / 2 总罢工；开始的时间；上一场的结局("concede" 让步 / "repress" 弹压 / "fade" 自行散去)与时间；是否亲自拍板
    public int strike_stage;
    public double strike_since = -1d;
    public string strike_outcome = "";
    public double strike_resolved_at = -1d;
    public bool strike_response_by_player;
    // —— 产业与教育(现代议题立下的国策，见 ModernPolicySystem) ——
    // 产业归属：-1 私有化 / 0 官民并举 / 1 国有化；国民教育 0~2 档与是否拨得出钱
    public int nationalization;
    // 社会主义、共产主义立国的国家建政即国有化，只办一回(之后改不改看国策，见 ModernPolicySystem.EnsureFounding)
    public bool founding_nationalized;
    // 战时统制(见 MarketRegimeSystem)：生死之战打起来的时刻、打完的时刻；上回凭票配给的时刻
    public double war_control_since = -1d;
    public double war_control_ended = -1d;
    public double last_ration = -1d;
    public int education_level;
    public bool education_funded;
    // 军备、航天、空军三项国策(见 NationalProgramSystem)。旧档空，用到时补
    public List<NationalProgram> programs = new();
    // —— 公司(见 CompanySystem) ——
    // 各行业垄断加价按规模加权的平均(负 = 在打价格战)；已经记过"把持行业、哄抬市价"的行业
    public float price_gouging;
    public List<string> cartel_sectors = new();
    // 外国资本在本国关键行业里控着几成(帝国编号 → 份额)；没收过哪国的产业、何时(帝国编号 → 时间)
    public Dictionary<long, float> foreign_control = new();
    public Dictionary<long, double> seizures = new();
    // 本国眼下的企业形态(CompanyRules.forms 的 id，空 = 还没定)：进到新的一档那年记一笔(商号改称公司、颁行公司法……)
    public string company_form = "";
    // 上一回政商丑闻、上一回国库出手救财阀的时间
    public double scandal_at = -1d;
    public double bailout_at = -1d;
    // —— 财阀与政治世家(见 ConglomerateSystem) ——
    public List<ConglomerateData> conglomerates = new();
    public double antitrust_at = -1d;
    // 宗族出过几位政府首脑(宗族 id → 人数)、已经记过的首脑(同一人再任不重记，只留最近四十位)；已称得上政治世家的宗族
    public Dictionary<long, int> house_terms = new();
    public List<long> house_counted = new();
    public List<long> political_houses = new();
    // —— 宪法(见 ConstitutionSystem)——现代国家的现行宪法/临时约法；非立宪君主制为 null
    public ConstitutionData constitution;
    // 本国颁布过几部正式宪法(临时约法不计)，新宪法按此编号
    public int constitution_count;
    public long deposed_royal_clan_id = -1L;
    public int previous_regime = -1;
    // 当前中央机构是按哪个理念建的(空 = 政体默认机构)；与执政理念不符时重建
    public string bureau_ideology = "";
    public bool constitutional_reform_active;
    public double constitutional_reform_started = -1d;
    public float constitutional_reform_progress;
    public int constitutional_reform_stage;
    public bool constitutional_monarchy;
    // 战败后被战胜国强行改造(见 ConstitutionalEconomySystem.ImposeModernization)：立宪不受分封制与时代门槛限制，
    // 并开放党禁，战胜国文化里已有的理念也可以组党
    public bool forced_modernization;
    public string forced_by_name = "";
    public string forced_by_culture = "";
    public double forced_at = -1d;
    // 上帝模式直接确立的立宪同样不受门槛限制
    public bool constitution_gate_exempt;
    // 土崩瓦解(见 ProvincialCollapseSystem)：首义时间(-1 = 没在瓦解)、月度计时、上次结束时间、近代模式、
    // 近代模式下的革命战争、首义时帝国的城数、已独立的省
    public double collapse_started_at = -1d;
    public double collapse_month_at = -1d;
    public double collapse_ended_at = -1d;
    public bool collapse_modern;
    public long collapse_war_id = -1L;
    public int collapse_origin_cities;
    public List<long> collapse_risen = new();
    // 兵变(见 MilitaryCoupSystem)：上次兵变时间
    public double last_coup_at = -1d;
    // —— 军管(见 JuntaSystem)：宪法中止期间主政的将领，第一位是主席；一位 = 军政府，几位 = 军人集团；空 = 不是军管 ——
    public List<long> junta_member_ids = new();
    public double junta_since = -1d;
    public double junta_chair_since = -1d;
    // 拥戴政变的党(还政大选时占先)
    public string junta_backer_id = "";
    // 建立共和的来路：0 = 旧档不知道，1 = 革命(革命政府)，2 = 和平转型(临时政府)
    public int republic_origin;
    // 政制沿革(见 GovernmentForm)：每次变了记一笔，至多十二笔
    public List<GovernmentFormRecord> government_forms = new();
    public double last_deadlock_notice = -1d;

    // —— 议会（制宪进入议会阶段后出现，取代原有内阁）——
    public List<ParliamentSeat> parliament_seats = new();
    // 第几届议会；每次全面改选 +1
    public int parliament_term;
    public double last_parliament_election = -1d;
    // 上一次实际举行大选的时间(last_parliament_election 会被置 -1 表示"请求改选"，这里不会)，用于提前大选的冷却
    public double last_general_election_held = -1d;
    // 共和国：每人以执政党领袖身份赢得大选、出任总理的届数(宪法"最多 N 届"条款据此限任)
    public Dictionary<long, int> head_terms = new();
    public double last_parliament_by_election = -1d;
    // 议会选出的总理大臣
    public long prime_minister_id = -1L;
    public string prime_minister_faction_id = "";
    // majority 单一派系过半 / coalition 宪政联盟过半 / minority 少数派政府
    public string government_type = "";
    // 执政一方（单一派系或联盟）掌握的议席数
    public int government_seats;
    // 执政联盟的全部成员(含总理所属派系)；多数/少数派政府只有一个
    public List<string> coalition_faction_ids = new();
    // 本届与上届各派系议席、得票占比(议席图的涨跌箭头)
    public Dictionary<string, int> previous_seat_counts = new();
    public Dictionary<string, float> vote_shares = new();
    public Dictionary<string, float> previous_vote_shares = new();
    // 本届政府组成的时间、上次不信任投票的时间、上次年度政局结算的时间
    public double government_formed_at = -1d;
    public double last_no_confidence = -1d;
    public double last_government_review = -1d;
    // 政党分肥制下换了执政党的时间：之后两年官员大换血，宪政合法性下降(见 ModernLegitimacy)
    public double spoils_turnover_at = -1d;
    public GovernmentAgenda government_agenda;
    // 议会表决过的诉求(新的在前，见 ParliamentBillSystem)与政府被否决一案后再提案的时间。旧档空 / -1
    public List<ParliamentBillRecord> parliament_bills = new();
    public double next_bill_at = -1d;
    // 执政表现(0~100，见 PartyFinanceSystem)与它记的是哪一党的政府(换了首相党就从 55 重来)、今年的加减项。旧档 -1 / 空
    public float government_approval = -1f;
    public string government_approval_party = "";
    public Dictionary<string, float> government_approval_parts = new();
    public double last_party_street = -1d;
    // 在野党示威、罢工给街头抗争加的压(见 PartyRelations.Street)
    public float party_street_pressure;
    // —— 地方政治(见 ProvincialPoliticsSystem)——键为行政区(帝国内的国家)id
    public Dictionary<long, ProvincePolitics> provinces = new();
    // 地方选举在哪一届议会的中期办过(每届一次)
    public int last_local_election_term = -1;
    public double last_local_review = -1d;
    // 连续几次地方选举在野党控制了六成以上的行政区(满两次推动改行联邦制)
    public int local_opposition_streak;
    // —— 苛政与民怨(见 HarshRuleSystem)——
    // 王朝积弊：前现代按年累积/整顿，现代与过渡政体不适用。保存年标记防止读档重复结算。
    public double dynastic_since = -1d;
    // 进这个世界以前王朝已立国的年数(世界地图剧本按史实给，见 WorldMapScenario.ApplyDecline)；改朝换代归零
    public int dynastic_age_offset;
    public double last_dynastic_update = -1d;
    public double last_dynastic_uprising_attempt = -1d;
    public float dynastic_strain;
    public bool dynastic_crisis_announced;
    // 帝国主页直接把积弊调到同岁数补底线以下时差了多少(见 DynasticCycleSystem.SetPressure)：补底线照减，免得每年又补回去；
    // 调回补底线以上、改朝换代(清空、减半)归零。旧档 0
    public float dynastic_floor_relief;
    // 王朝积弊满额(用户 2026-10-26，见 DynasticCycleSystem)：到满额的时间(-1 = 未满额；积弊只在改朝换代时降回去才清)；
    // 满额后第一场民变的时间(-1 = 还没起)与那时本帝国原有的城数(连同本朝民变已占去的；律令制群雄割据的五成线，见 ProvincialCollapseSystem)。旧档 -1 / 0
    public double dynastic_saturated_since = -1d;
    public double saturated_uprising_at = -1d;
    public int saturated_origin_cities;
    // 分裂出这座朝廷的时间(-1 = 不是分裂出来的)：承接旧朝年岁，成长环境另按这个算(见 DynasticCycleSystem.CourtAge)
    public double court_split_at = -1d;
    // 上一回诸王之乱的时间(-1 = 没闹过，见 PrinceStruggleSystem.YearlyPrinces)。旧档 -1
    public double princes_rose_at = -1d;
    // 君主早逝、皇位更迭频繁(用户 2026-10-26)：记下的在位君主、他的即位时间与即位时的年纪；本朝近 20 年各次换君的时间。
    // 旧档 -1：头一次年度结算按当今补记(见 DynasticCycleSystem.TrackRuler)
    public long reign_ruler_id = -1L;
    public double reign_ruler_since = -1d;
    public int reign_ruler_start_age = -1;
    public List<double> recent_successions = new();
    // 封国/城市腐败按户加权的年度快照；中央腐败仍实时读取原值。-1 兼容旧档。
    public double local_corruption_snapshot = -1d;
    public double last_corruption_snapshot = -1d;
    public double last_anticorruption_campaign = -1d;
    public double last_anticorruption_check = -1d;
    public int harsh_corruption_burden = -1;
    public float harsh_other_burden = -1f;
    public float harsh_burden;
    public string harsh_main_cause = "";
    // 徭役与大兴土木(见 CorveeSystem)：工役累计、其中的大工程、上次结算衰减的时间。旧档 0 / -1
    public float corvee_load;
    public float grand_works;
    public double corvee_updated = -1d;
    // 现代国家的街头抗争：0 平静 / 1 游行示威 / 2 冲突 / 3 大规模暴乱；暴乱持续年数、连续镇压年数
    public int street_unrest_stage;
    public int street_unrest_years;
    // 街头抗争各类消息上回记史的时间：同一类几年内只记一条(见 HarshRuleSystem.Note)
    public Dictionary<string, double> street_noted;
    public int repression_years;
    public double last_repression = -1d;
    // 上一次回应街头抗争的时间与方式(repress / concede)、是否玩家亲自拍板
    public double last_street_response = -1d;
    public string last_street_response_kind = "";
    public bool last_street_response_by_player;
}
