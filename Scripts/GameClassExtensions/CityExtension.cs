using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General.UI.Prefabs;
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;
using UnityEngine;

namespace EmpireCraft.Scripts.GameClassExtensions;

public static class CityExtension
{
    // 正统自动扩张最低门槛
    private const int OccupySpreadMinMandate = 80;

    // 基础要求：进攻方正统 - 防守方正统 至少达到这个值才会开始明显扩张
    private const int OccupySpreadMinMandateDiff = 20;

    // 每次占领后最多自动扩张多少层，防止一次性扩太多影响性能
    private const int OccupySpreadMaxDepth = 2;

    // 每次触发最多自动占领多少个 zone
    private const int OccupySpreadMaxZonesPerTrigger = 5;

    // 同族加成，异族惩罚
    private const int OccupySpreadSameCultureBonus = 10;
    private const int OccupySpreadDifferentCulturePenalty = 15;
    private const int OccupySpreadKingDeadMandateBonus = 25;
    private const int OccupationCaptureLordPerformanceReward = 100;
    private const int OccupationCaptureKingPerformanceReward = 200;
    private const int OccupationCaptureEmperorPerformanceReward = 300;
    private const float OccupationCaptureLordChance = 0.20f;
    private const float OccupationCaptureKingChance = 0.35f;
    private const float OccupationCaptureEmperorChance = 0.50f;
    private const float OccupationCaptureKingReleaseChance = 0.50f;
    // Temporary isolation guard: capture resolution must never run while testing
    // the war-start crash. Occupation progress remains enabled.
    private const bool EnableOccupationCaptureEvents = false;
    // Ruler-death occupation settlement is deterministic and independent from the
    // random capture-event path above. Keep a separate runtime switch so disabling
    // capture events does not silently disable the 70% death settlement as well.
    private static readonly bool EnableRulerDeathAnnexation = true;
    // 统治者战死触发的即时兼并：一旦城主/国王本人真正阵亡（而非仅仅被俘获释放），
    // 只要城市（或首都）被所有敌对政权合计占领到这个比例，就直接判定
    // 全境易主给占领地块最多的一方，不再要求 GetRequiredFinishedCaptureRate() 的动态门槛
    // （通常 50%~95%）——毕竟统治者已经死了，守城的核心已经没有了。
    private const float RulerDeathAnnexationThreshold = 0.70f;
    // 首都占领达标后国王阵亡：这个概率下整个王国直接并入主要占领方；
    // 剩余概率则是"王国瓦解"——首都仍然归主要占领方，但王国内其余各城市
    // 按各自实际已经被谁占领来分别易主，完全没被触碰过的城市保留在原王国，
    // 交由既有的继承人机制处理。
    private const float KingDeathWholeKingdomSurrenderChance = 0.5f;
    public class CityExtraData: ExtraDataBase
    {
        // 八旗多元制(见 BannerSystem)：开局就在旗下的旧地、满城、旗地占城中土地几成
        public bool banner_home;
        public bool manchu_city;
        public float banner_land;
        // 族群等第(见 EthnicRankSystem)：四等人定制时已在这个帝国(按核心记)治下的城，城里属地文化之民算汉人，否则算南人
        public long rank_early_core = -1L;
        // 改土归流的时间(见 LateImperialSystem)：土司旧地十年里渐渐服帖
        public double tusi_reformed_at = -1d;
        // 关闭军团统领实体时，WarBox 载具只记在城里的账面上(见 WarBoxVehicles)
        public int virtual_vehicles;
        // 行政控制力(见 AdministrativeControlSystem)：-1 = 还没算过；离治所几块地，陆路不通的飞地按直线折算
        public float admin_control = -1f;
        public int admin_distance;
        public bool admin_exclave;
        public bool admin_overseas;
        // 最近一次被打下(或割让)的时间和当时的接收政权(帝国按核心王国记)。远方新征服之地管不到时转为间接统治(见 AdministrativeControlSystem)
        public double conquered_at = -1d;
        // 难民涌入的时间(见 MigrationRelations；五年内稳定度少一截)
        public double refugees_at = -1d;
        // 遭宗教迫害的时间(见 ReligiousPersecution；十年内稳定度少一截)
        public double persecuted_at = -1d;
        // 水土(见 ShuiTuSystem)：不服旱地水土的定居政权(帝国按核心，自成一体的成员按本国)占着这座旱地城的起始时间与政权；
        // -1 = 没在计(旧档没有这两项，从第一次结算起算)
        public double shuitu_since = -1d;
        public long shuitu_owner = -1L;
        public long conquered_by = -1L;
        // 西方雄主没有宣称硬打下来的城(见 WesternRealm.YearlyConquests)：哪一家打的、哪位君主(族谱身份)、从谁手里；-1 = 不是
        public long west_force_by = -1L;
        // 希腊帝国的帝都与它所奉之教(见 WesternTitles.MarkSeat)：据有它才称帝
        public bool west_imperial_seat;
        public long west_imperial_faith = -1L;
        public long west_force_ruler = -1L;
        public long west_force_from = -1L;
        // 西方伯爵领(见 WesternTitles)：领主之国、眼下主人与何时归它、领主何时失去它(-1 = 在领主手里)
        public long county_lord = -1L;
        public long county_owner = -1L;
        public double county_owner_since = -1d;
        public double county_lord_lost = -1d;
        public string county_owner_name = "";
        // 伯爵领城主的私兵占比(0–0.6，见 RoyalPower)；被哪座城的领主夺了去；正跟哪座城私战、是不是挑起的、何时起(见 FiefFeud)
        public float fief_private;
        public long fief_over = -1L;
        public long fief_feud = -1L;
        public bool fief_feud_lead;
        public double fief_feud_at = -1d;
        // 国王征召时的表态：1 应召、2 交钱免役、3 抗命、4 带自己的旗号应召(见 FeudalService)
        public int fief_service;
        // 王位之争里国王应下的特许(tax 减税、church 教会免税，见 ThroneWarSystem.CharterFactor)：哪一国给的、到何时
        public string throne_charter = "";
        public long throne_charter_by = -1L;
        public double throne_charter_until = -1d;
        // 城主在等级会议里算哪一级(0 贵族、1 教士、2 市民；-1 = 没有，见 EstatesSystem.Classify)；国王拉拢过、到何时为止不入贵族联盟
        public int estate = -1;
        public double estate_courted = -1d;
        // 西方市镇的特许状与自立之势(见 TownCharterSystem)；空 = 没求过
        public EmpireCraft.Scripts.Data.TownState town;
        // 大教堂供的圣物(见 RelicSystem)
        public EmpireCraft.Scripts.Data.RelicState relic;
        // 公民权几等(见 CivicSystem)；赛会在这里办(见 PolisSystem)
        public EmpireCraft.Scripts.Data.CivicTown civic;
        // 军区有多深(0～100，见 ThemeSystem)
        public float theme;
        // 上回遭私掠船或海盗抢是何时(见 PrivateerSystem)
        public double privateer_raided_at = -1d;
        // 上回被游牧破城掠归是何时(见 SteppeContest.OnCityTaken)
        public double steppe_plundered_at = -1d;
        public bool ShouldSerializesteppe_plundered_at() => steppe_plundered_at >= 0d;
        public bool ShouldSerializeprivateer_raided_at() => privateer_raided_at >= 0d;
        public EmpireCraft.Scripts.Data.FestivalState festival;
        // 王室法官审几分的案(见 JusticeSystem)
        public float crown_court;
        public bool ShouldSerializecrown_court() => crown_court > 0f;
        // 封地沿革(新的在前，至多 WesternTitles.MaxFiefHistory 条)
        public List<EmpireCraft.Scripts.GeneralSystems.FiefEvent> county_history;
        // 以这座城为食邑的爵位(见 CityPeerageSystem)；没有为空
        public EmpireCraft.Scripts.Data.CityPeerage peerage;
        public bool ShouldSerializepeerage() => peerage != null;
        // 那次是在统一战争里打下的(不算"一代人侵占"的数，见 AdministrativeControlSystem.GenerationConquests)
        public bool conquered_unification;
        // 那次是同一帝国的成员之间夺的(藩镇火并，不算"一代人侵占"的数，见 AdministrativeControlSystem.MarkConquered)
        public bool conquered_in_empire;
        // 那次是从反叛本帝国的叛军手里收复的(不算"一代人侵占"，根源没消也不放作羁縻都司，见 AdministrativeControlSystem.RootCauseResolved)
        public bool recaptured_from_rebels;
        // 异族之地(见 ForeignLandSystem)：归这个帝国(按中央记)的时间与帝国中央；-1 = 不是异族之地
        public double foreign_since = -1d;
        public long foreign_realm = -1L;
        public string kingdom_names = "";
        public long title_id = -1L;
        public long empire_core_id = -1L;
        // 兼属的王国法理(见 DeJureShareSystem)；年度扫描上次看到的本城王国法理(看换没换)；
        // 旧存档的争议地带宣称(读档时折成兼属后清空)
        public List<EmpireCraft.Scripts.GeneralSystems.DeJureShare> shared_titles;
        public long dejure_last_title = -1L;
        public List<EmpireCraft.Scripts.GeneralSystems.ContestClaim> contested_claims;
        public bool ShouldSerializeshared_titles() => shared_titles != null && shared_titles.Count > 0;
        public bool ShouldSerializedejure_last_title() => dejure_last_title >= 0;
        public bool ShouldSerializecontested_claims() => contested_claims != null && contested_claims.Count > 0;
        public List<long> exam_pass_person = new List<long>();
        public int MAX_POPULATION = 100;
        public bool MAX_POPULATION_LIMIT = false;
        public double last_tax_timestamp = -1L;
        public long Money = 0;
        public TreasuryData treasury;
        public CityStabilityData stability;
        public string tax_sharing_relationship;
        public int tax_city_carry, tax_central_carry, tax_corruption_carry;
        [JsonIgnore]
        public TextInput limitationNumber { get; set; }

        public double corruption_rate = 0.0f;
        // 屠城之恨(见 MassacreSystem)：哪国军队屠戮了本城平民、死难人数、最后一次屠戮的时间
        public long massacre_by_kingdom_id = -1L;
        // 城市风格(纯净地图平面图，见 CityStyleSystem)：定型的文化系、改建的目标文化系与开工时间
        public string map_style = "";
        public string map_style_target = "";
        public double map_style_since = -1d;
        // 游牧城旧档改正过一次(见 CityStyleSystem.Established)
        public bool map_style_nomad_checked;
        // 城貌是在城貌小窗口里手动选定的(见 CityStyleSystem.SetByHand)：改建决议、旧档改正、水土改从游牧都不再改它；
        // 游牧营地手动定的画法：0 按地形(旱地毡帐、别处冬营地)，1 一直是毡帐营地，2 一直是冬营地
        public bool map_style_by_hand;
        public int map_style_camp;
        // 本城在非原始政体下画过城池(见 PureMapPatch.Layout)：以后易主给原始政体的部落也照旧画城池，不改画原始聚落
        public bool map_settled;
        // 水土改从游牧交给游牧首领的城(见 ShuiTuSystem.TurnNomad)：城池建筑、城貌照旧，之后 AI 新添的村镇按游牧规矩(毡帐、只在旱地)
        public bool nomad_settlers;
        // 宫城(都城地标，见 PureMapPatch.Layout)：画着宫城时的主人；易主后宫城留着(palace_kept)，手动营的宫城也一直留着
        public long palace_owner = -1L;
        public bool palace_kept;
        // 现代国家城里的宫城(古迹，见 PureMapPatch.Government)：0 还没定，1 保留，2 拆了(以后不再画宫城)
        public int heritage_state;
        // 城市景观占的地块(地块编号 → 种类，见 PureMapPatch.Scenery)：挑定了就一直在那儿，不随城长大挪地方
        public Dictionary<int, string> scenery = new Dictionary<int, string>();
        // 上回挑景观地块的时候(一年挑一回，挑不到合适的地方也不每回重找)
        public double scenery_at = -1d;
        // 城市平面图画到过的最高时代进度、住宅代数、现代规划进度(见 UrbanFabric.Build、PureMapPatch.PlanFor)：
        // 易主给科技落后的国家、易俗，已建起的楼不退回去
        public float urban_peak_progress;
        public int urban_peak_housing;
        public float urban_peak_modern;
        // 从本城通往 id 更大的邻城的路(见 RoadBuildingSystem)
        public List<RoadLink> road_links;
        // 连荒了几年(见 FamineUnrestSystem)
        public int famine_years;
        // 灾年(见 DisasterSystem)：受灾等级(0 没灾，1 小、2 中、3 大)、减产到什么时候、灾名；旧档没有这几项，按没灾
        public int disaster_level;
        public double disaster_until = -1d;
        public string disaster_kind = "";
        public bool ShouldSerializedisaster_level() => disaster_level > 0;
        public bool ShouldSerializedisaster_until() => disaster_level > 0;
        public bool ShouldSerializedisaster_kind() => disaster_level > 0;
        // 大疫(见 EpidemicSystem)：疫势(0 = 没疫)、起疫几个月、疫过以后到什么时候不再染；旧档没有，按没疫
        public float plague;
        public int plague_months;
        public double plague_immune_until = -1d;
        public bool ShouldSerializeplague() => plague > 0f;
        public bool ShouldSerializeplague_months() => plague > 0f;
        public bool ShouldSerializeplague_immune_until() => plague_immune_until >= 0d;
        // 种姓(见 CasteSystem)：仆役的怨气、反种姓教团占几成
        public float caste_anger, caste_sect;
        public bool ShouldSerializecaste_anger() => caste_anger > 0f;
        public bool ShouldSerializecaste_sect() => caste_sect > 0f;
        // 农奴(见 SerfdomSystem)：占几成、算过没有、怨气、人手缺多少、历次减租收紧攒下的、上回拿主意；旧档没有，头一年按应有之数补
        public float serf_share, serf_anger, serf_short, serf_bond;
        public bool serf_known;
        public double serf_decided_at = -1d;
        public bool ShouldSerializeserf_share() => serf_share > 0f;
        public bool ShouldSerializeserf_anger() => serf_anger > 0f;
        public bool ShouldSerializeserf_short() => serf_short > 0f;
        public bool ShouldSerializeserf_bond() => serf_bond != 0f;
        public bool ShouldSerializeserf_known() => serf_known;
        public bool ShouldSerializeserf_decided_at() => serf_decided_at >= 0d;
        // 官军扰民(见 TroopConduct)：上回扰得多凶(0~1)、那时候；旧档没有，按没扰过
        public float troop_abuse;
        public double troop_abuse_at = -1d;
        public bool ShouldSerializetroop_abuse() => troop_abuse > 0f;
        public bool ShouldSerializetroop_abuse_at() => troop_abuse > 0f;
        // 矿监税使激起罢市(见 MiningCommissioners)：罢到什么时候；旧档没有，按没罢
        public double mine_strike_until = -1d;
        public bool ShouldSerializemine_strike_until() => mine_strike_until >= 0d;
        // 海寇据点(见 PirateSystem)：哪一股(-1 不是据点)、这处的人与船、据了多久、首领(族谱身份与地图上的人)；
        // 上回被海寇劫掠的时候；旧档没有，按没有海寇
        public long pirate_band = -1L;
        public float pirate_men;
        public int pirate_ships;
        public double pirate_since = -1d;
        public long pirate_leader = -1L, pirate_leader_actor = -1L;
        public double pirate_raided_at = -1d;
        public bool ShouldSerializepirate_band() => pirate_band >= 0L;
        public bool ShouldSerializepirate_men() => pirate_band >= 0L;
        public bool ShouldSerializepirate_ships() => pirate_band >= 0L;
        public bool ShouldSerializepirate_since() => pirate_band >= 0L;
        public bool ShouldSerializepirate_leader() => pirate_band >= 0L;
        public bool ShouldSerializepirate_leader_actor() => pirate_band >= 0L;
        public bool ShouldSerializepirate_raided_at() => pirate_raided_at >= 0d;
        // 前朝故地(见 LoyalistSystem)：哪一朝的皇族(宗族 id)、亡于何时；旧档没有，按没有
        public long loyalist_clan = -1L;
        public double loyalist_since = -1d;
        public bool ShouldSerializeloyalist_clan() => loyalist_clan >= 0L;
        public bool ShouldSerializeloyalist_since() => loyalist_clan >= 0L;
        // 城市肌理(纯净地图，见 UrbanFabric)：格局的随机种子(0 = 用城的编号)、工业化那时的旧城半径
        public long urban_seed;
        // 营建页「建城」手动建的(见 CityPlacementSystem)：部落、城邦的"一城"规矩不把它分出去
        public bool placed_by_hand;
        public float urban_old_radius;
        // 城郊档位(见 EconomicCircleSystem.RegionTier；-1 = 还没定)与上次升降的时间
        public int urban_tier = -1;
        public double urban_tier_at = -1d;
        // 手动规划(城池全图里玩家改的平面图画法，见 CityPlanEditing、PureMapPatch.ApplyManual)：只改画法，不改领地与原版建筑；
        // 城市以后长大、改建不覆盖，交还规矩才清掉。旧档没有这几项，都是自动：
        // 并入、划出城区的地块(地块 id)；宫城地块(-1 自动)；城墙、护城河、中轴(-1 自动，0 关，1 开)；
        // 中轴交点(格坐标，int.MinValue 为自动，四门跟着交点走)；坊市疏密(0 自动，1 密，2 疏)；布局种子偏移(0 不偏，见 UrbanFabric.SeedOf)
        public List<int> plan_zones_in;
        public List<int> plan_zones_out;
        public int plan_palace_zone = -1;
        public int plan_walls = -1, plan_moat = -1, plan_axis = -1;
        public int plan_axis_x = int.MinValue, plan_axis_y = int.MinValue;
        public int plan_blocks;
        public long plan_seed_offset;
        public bool ShouldSerializeplan_zones_in() => plan_zones_in != null && plan_zones_in.Count > 0;
        public bool ShouldSerializeplan_zones_out() => plan_zones_out != null && plan_zones_out.Count > 0;
        public bool ShouldSerializeplan_palace_zone() => plan_palace_zone >= 0;
        public bool ShouldSerializeplan_walls() => plan_walls >= 0;
        public bool ShouldSerializeplan_moat() => plan_moat >= 0;
        public bool ShouldSerializeplan_axis() => plan_axis >= 0;
        public bool ShouldSerializeplan_axis_x() => plan_axis_x != int.MinValue;
        public bool ShouldSerializeplan_axis_y() => plan_axis_x != int.MinValue;
        public bool ShouldSerializeplan_blocks() => plan_blocks != 0;
        public bool ShouldSerializeplan_seed_offset() => plan_seed_offset != 0L;
        // 手动城区(见 CityZoningSystem；用户 2026-10-28 "要实际改变实际领地的……修建的建筑都会改变实际人口也会影响城市功能的")：
        // 城里能盖房的地块(地块 id)。null 为自动(旧档没有)；在城池全图里头一回改规划时按当时画成城区的地块记下，
        // 之后城长大不自己扩城区，原版建筑只盖在这些地块上，交还规矩才清掉。改了它的同时上面的并入、划出两项不再起作用
        public List<int> plan_urban;
        public bool ShouldSerializeplan_urban() => plan_urban != null;
        // 城池全图真筑的城墙(见 CityPlanWorks.SyncWalls；用户 2026-10-28 "城墙变真的")：编辑器筑下的图层城墙格(格编号，拆时只拆这些)、
        // 城门格(城墙上的关门，本方与友邦放行)、这一圈的指纹(0 没筑)。旧档没有这几项，都是空的
        public List<int> plan_wall_tiles;
        public List<int> plan_gate_tiles;
        public int plan_wall_key;
        public bool ShouldSerializeplan_wall_tiles() => plan_wall_tiles != null && plan_wall_tiles.Count > 0;
        public bool ShouldSerializeplan_gate_tiles() => plan_gate_tiles != null && plan_gate_tiles.Count > 0;
        public bool ShouldSerializeplan_wall_key() => plan_wall_key != 0;
        public int massacre_victims;
        public double massacre_last = -1d;
        // 战时中央代管(见 WartimeCustodySystem)：打下本城的成员国、原属国、所在战争；-1 = 不在代管中
        // 开局就与本土隔断的，记那时的国(见 RealmContinuity)
        public long opening_exclave_of = -1L;
        public long custody_capturer_id = -1L, custody_enemy_id = -1L, custody_war_id = -1L;
        // 国库出资兴建的官营产业建筑(见 EnterpriseSystem)
        public List<long> public_enterprise_ids = new List<long>();
        public bool massacre_noticed;
        // 播报过屠城的国家 → 播报时间：同一国在同一城 MemoryYears 年内只播报一次(几国轮番烧杀时不会刷屏)
        public Dictionary<long, double> massacre_announced = new Dictionary<long, double>();
        // 上次因苛政爆发民变的时间(见 HarshRuleSystem)
        public double last_harsh_uprising = -1d;
        // 规划农田区(区块 id，见 FarmlandSystem)
        public List<int> farm_zones = new List<int>();
        // 退耕的区块(区块 id)：AI 不再自动划为农田、风车周围也不再开田，直到重新手动规划
        public List<int> retired_farm_zones = new List<int>();
        public long personalIdentityId = -1L;
        public bool is_choosing_heir = false;
        // 记住的城心(见 CityCenterPatch)：-1 = 还没定
        public int center_tile_x = -1, center_tile_y = -1;
        [JsonIgnore]
        public SimpleButton limitToggle { get; set; }
        public CityType cityType { get; set; }
        public string core_name = "";
        public string core_name_source = "";
        public long office_id { get; set; } = -1L;
        public int cached_warriors = 0;
        public int cached_population = 0;
        public double last_cached_timestamp = -1L;
        public int city_value = 0;
        public float city_value_distance_to_core = 0f;
        public bool city_value_isolated = false;
        public double last_city_value_timestamp = -1L;
        public double last_army_check_ts = -1L;
        public double last_law_scan_ts = -1L;
        // Multiple EmpireCraft cultures may coexist. Values are percentages normalized to 100.
        public Dictionary<string, float> culture_shares = new Dictionary<string, float>();
        // Last yearly population-pressure update. Resident composition nudges ideological
        // influence over time; it is not itself the city's official culture distribution.
        public double last_culture_share_sync_timestamp = -1d;
        // 城市"官方"的主流文化。不再随 culture_shares 的占比波动而自动实时切换，
        // 只有城主发起并执行"改变城市主流文化"决议后才会更新（见 CultureService.SetCityMainCulture）。
        public string main_culture = "";
        // 挑战文化必须持续满足人口优势若干年，才能由城主正式承认为城市主流文化。
        // 候选变化或优势消失时会重置计时；时间戳随存档保存。
        public string culture_shift_candidate = "";
        public double culture_shift_candidate_since = -1d;
        // 异文化占领只建立统治压力，不会立即替换官方文化或城市名。目标文化影响力达到
        // 转换门槛并完成稳定期后，才可通过城市文化转换谋划正式落地。
        public string occupation_pressure_culture = "";
        // 第一次异文化占领前的本土官方文化。若同文化国家日后收复城市，会解锁一次
        // 强制文化复原决议；完成后清除这段待恢复状态。
        public string restoration_culture = "";
        public bool culture_restoration_available = false;
        // 每种文化在这座城市上出现过的名字：key 是文化 key，value 是该文化下这座城市曾经/正在
        // 使用的名字。一旦某个文化记录过名字就永久保留，只有玩家在法理界面手动删除才会清除；
        // 不会被文化转变逻辑自动覆盖或清空（见 CultureService.ResolveCulturalCityName）。
        public Dictionary<string, string> name_history = new Dictionary<string, string>();
        // 帝国直辖城市的文化同化任务。目标文化和发布任务时的帝国均作为快照保存，
        // 避免帝国改换主文化后进行中的任务突然改变方向。
        public bool cultural_assimilation_duty = false;
        public long cultural_assimilation_empire_id = -1L;
        public string cultural_assimilation_target_culture = "";
        public double cultural_assimilation_started_timestamp = -1d;
        // 每座城市最多每年被同化 Plot 推动一次；行政区任务也复用该城市级冷却。
        public double last_cultural_assimilation_push_timestamp = -1d;
        // 私有土地份额只在土地交易开放后生效。key 为家庭或无家庭人物的稳定标识。
        public Dictionary<string, float> household_land_shares = new Dictionary<string, float>();
        public Dictionary<string, long> household_land_representatives = new Dictionary<string, long>();
        public double last_land_economy_timestamp = -1d;
        public double last_urban_employment_timestamp = -1d;
        public double last_land_rebellion_timestamp = -1d;
        public bool land_redistribution_pending = false;
        // 开国均田：已为哪个帝国的哪一朝(帝国id:开国君主id)平均过地权，见 LandEconomySystem.TryFoundingLandReform
        public string land_reform_key = "";
        // 占领区年度扩散的计时(见 TryYearlyOccupationSpread)；-1 表示城里当前没有占领区
        public double last_occupation_spread_timestamp = -1d;
        [JsonConverter(typeof(OccupiedStatusConverter))]
        public Dictionary<long, List<int>> OccupiedStatus = new();
        [JsonIgnore]
        public Dictionary<int, long> OccupiedZoneOwners = new();
        [JsonIgnore]
        public long occupation_revision;
        // 民族情绪 0~100(见 NationalSentimentSystem)：受异族统治、外敌入侵时上升，否则回落
        public float national_sentiment;
        // 城市人口数据层：按阶层/文化/物种/理念分组的居民人数(见 CityPopulationSystem)
        public CityPopulationData population = new CityPopulationData();
        // 建筑台账(见 CityLedger)：纯净地图下民居、仓库、市集等只记账、不落成原版建筑；null = 没有
        public CityWorks works;
        public bool ShouldSerializeworks() => works != null && (works.lots.Count > 0 || works.building != null);
        // 船队账(见 BoatLedger)：纯净地图下港口的商船、渔船只记几艘，不生成原版船；null = 没有
        public PortBoats boats;
        public bool ShouldSerializeboats() => boats != null && boats.Total > 0;
    }
    
    private static int GetZoneId(TileZone zone)
    {
        return zone?.id ?? -1;
    }
    // 地块占领模式(所有时期)：被占的地块守方迟迟不夺回，占领区每年向四周扩散一层——
    // 每个仍在交战的占领者，其每块占领地向相邻的本城地块各扩一块(规则同正统扩张：须连着己方前线、不抢友军)。
    // 城里出现占领区时开始计时，满一年结算一次；全城被占即按正常流程完成占领。
    public static void TryYearlyOccupationSpread(this City city)
    {
        if (!EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_switch_occupy_mode.isEnabled())
            return;
        // 虚拟部队(军团)模式：战线只随军团一格一格推进，占领区不自行扩散(见 FrontSystem)
        if (EmpireCraft.Scripts.GeneralSystems.CorpsSystem.Enabled) return;
        if (city?.data == null || city.isRekt() || city.kingdom == null || city.kingdom.isRekt()) return;
        CityExtraData data = city.GetOrCreate();
        if (data.OccupiedStatus == null || data.OccupiedStatus.All(pair => pair.Value == null || pair.Value.Count == 0))
        {
            data.last_occupation_spread_timestamp = -1d;
            return;
        }
        double now = World.world.getCurWorldTime();
        if (data.last_occupation_spread_timestamp < 0d)
        {
            data.last_occupation_spread_timestamp = EmpireCraft.Scripts.HelperFunc.YearlyStagger.Initial(now);
            return;
        }
        if (Date.getYearsSince(data.last_occupation_spread_timestamp) < 1) return;
        data.last_occupation_spread_timestamp = EmpireCraft.Scripts.HelperFunc.YearlyStagger.Next(now);

        Kingdom owner = city.kingdom;
        foreach (KeyValuePair<long, List<int>> pair in data.OccupiedStatus.ToList())
        {
            Kingdom occupier = World.world.kingdoms.get(pair.Key);
            if (occupier == null || occupier.isRekt() || !occupier.isInWarWith(owner) || pair.Value == null) continue;
            List<TileZone> held = pair.Value.Select(GetZoneById).Where(zone => zone != null).ToList();
            foreach (TileZone zone in held)
            {
                if (zone.neighbours_all == null) continue;
                foreach (TileZone neighbour in zone.neighbours_all)
                {
                    if (city.IsValidAutoSpreadOccupyZone(occupier, neighbour))
                        city.AddOccupiedTileZoneByMandateSpread(occupier, neighbour);
                }
            }
            city.CheckFinishedCapture(occupier);
            if (city.isRekt() || city.kingdom != owner) return;
        }
    }

    private static TileZone GetZoneById(int zoneId)
    {
        if (zoneId < 0 || World.world?.zone_calculator == null)
        {
            return null;
        }

        return World.world.zone_calculator.getZoneByID(zoneId);
    }
    private static Dictionary<int, long> GetOccupiedZoneOwnerMap(this City city)
    {
        if (city == null)
        {
            return null;
        }

        CityExtraData data = city.GetOrCreate();
        data.OccupiedZoneOwners ??= new Dictionary<int, long>();

        if (data.OccupiedZoneOwners.Count == 0 && data.OccupiedStatus != null && data.OccupiedStatus.Count > 0)
        {
            foreach (var pair in data.OccupiedStatus)
            {
                if (pair.Key == null || pair.Value == null)
                {
                    continue;
                }

                for (int i = 0; i < pair.Value.Count; i++)
                {
                    int zoneId = pair.Value[i];
                    if (zoneId < 0)
                    {
                        continue;
                    }

                    data.OccupiedZoneOwners[zoneId] = pair.Key;
                }
            }
        }

        return data.OccupiedZoneOwners;
    }
    public static void TrySpreadOccupiedZonesByMandate(this City city, Kingdom occupier, TileZone startZone)
    {
        if (city == null || occupier == null || startZone == null)
        {
            return;
        }

        if (occupier.isRekt() || occupier.isNeutral())
        {
            return;
        }

        if (city.kingdom == null || city.kingdom == occupier)
        {
            return;
        }

        // 虚拟部队(军团)模式：不连片扩张，也不整城归降(民心归附只是不派团练抵抗，见 FrontSystem.Militia)
        if (EmpireCraft.Scripts.GeneralSystems.CorpsSystem.Enabled) return;

        Kingdom defender = city.kingdom;
        bool defenderKingDead = city.IsOccupationKingDeathAdvantage(defender);

        if (!occupier.isInWarWith(defender))
        {
            return;
        }

        // 地块占领模式下的攻城加速(普通模式见 CaptureSpeedPatch)：
        // 民心归附(本城土地兼并严重、来攻者兼并轻得多，见 LandEconomySystem.WouldSurrenderTo)：占下第一块地就开城归降
        if (LandEconomySystem.WouldSurrenderTo(city, occupier, out float landless))
        {
            string cityName = city.GetCityName();
            city.ForceOccupyAllRemainingZones(occupier);
            TranslateHelper.LogEventMessage(string.Format(LM.Get("land_surrender_event"), cityName,
                landless * 100f, occupier.GetKingdomName()), occupier);
            return;
        }
        // 开国气象期间的帝国：每占一块地，顺势再拿下相邻的地块(与下面的正统扩张叠加)
        if (occupier.GetEmpire()?.InFoundingGrace == true)
            city.SpreadOccupation(occupier, startZone, 1, FoundingSpreadLimit);

        Empire occupierEmpire = occupier.GetEmpire();
        Empire defenderEmpire = defender.GetEmpire();

        int occupierMandate = GetOccupationSpreadMandate(occupier, occupierEmpire);
        int defenderMandate = GetOccupationSpreadMandate(defender, defenderEmpire);

        // 进攻方正统不到 80，不触发自动扩张
        if (occupierMandate < OccupySpreadMinMandate && !defenderKingDead)
        {
            return;
        }

        int effectiveDiff = city.GetEffectiveOccupySpreadMandateDiff(occupier, defender);

        // 差距不够，不自动延伸
        if (effectiveDiff < OccupySpreadMinMandateDiff)
        {
            return;
        }

        int spreadDepth = city.GetOccupySpreadDepthByMandateDiff(effectiveDiff);
        int spreadLimit = city.GetOccupySpreadLimitByMandateDiff(effectiveDiff);

        if (spreadDepth <= 0 || spreadLimit <= 0)
        {
            return;
        }

        city.SpreadOccupation(occupier, startZone, spreadDepth, spreadLimit);
    }

    private const int FoundingSpreadLimit = 2;

    // 从 startZone 向外按层扩张占领，最多 spreadDepth 层、spreadLimit 块
    private static void SpreadOccupation(this City city, Kingdom occupier, TileZone startZone, int spreadDepth,
        int spreadLimit)
    {
        HashSet<TileZone> visited = new HashSet<TileZone>();
        Queue<(TileZone zone, int depth)> queue = new Queue<(TileZone zone, int depth)>();

        visited.Add(startZone);
        queue.Enqueue((startZone, 0));

        int spreadCount = 0;

        while (queue.Count > 0)
        {
            var item = queue.Dequeue();
            TileZone currentZone = item.zone;
            int currentDepth = item.depth;

            if (currentZone == null || currentDepth >= spreadDepth)
            {
                continue;
            }

            if (currentZone.neighbours_all == null)
            {
                continue;
            }

            foreach (TileZone neighbour in currentZone.neighbours_all)
            {
                if (neighbour == null)
                {
                    continue;
                }

                if (!visited.Add(neighbour))
                {
                    continue;
                }

                if (!city.IsValidAutoSpreadOccupyZone(occupier, neighbour))
                {
                    continue;
                }

                bool occupied = city.AddOccupiedTileZoneByMandateSpread(occupier, neighbour);

                if (!occupied)
                {
                    continue;
                }

                spreadCount++;

                if (spreadCount >= spreadLimit)
                {
                    return;
                }

                queue.Enqueue((neighbour, currentDepth + 1));
            }
        }
    }
    // 占领扩散用的天命：帝国用帝国天命；阶层起义的叛军以所代表阶层的怨气(民心)作为天命，
    // 其余不属于帝国的国家为 0。
    private static int GetOccupationSpreadMandate(Kingdom kingdom, Empire empire)
    {
        if (empire != null) return empire.Mandate;
        return InstitutionSystem.TryGetSocialRebelMandate(kingdom, out int mandate) ? mandate : 0;
    }

    private static int GetEffectiveOccupySpreadMandateDiff(this City city, Kingdom occupier, Kingdom defender)
    {
        if (city == null || occupier == null || defender == null)
        {
            return 0;
        }

        Empire occupierEmpire = occupier.GetEmpire();
        Empire defenderEmpire = defender.GetEmpire();

        int occupierMandate = GetOccupationSpreadMandate(occupier, occupierEmpire);
        int defenderMandate = GetOccupationSpreadMandate(defender, defenderEmpire);

        int diff = occupierMandate - defenderMandate;

        bool sameCulture = false;

        try
        {
            sameCulture =
                occupier.GetEmpireCraftCulture() != null &&
                occupier.GetEmpireCraftCulture() == defender.GetEmpireCraftCulture();
        }
        catch
        {
            sameCulture = false;
        }

        if (sameCulture)
        {
            diff += OccupySpreadSameCultureBonus;
        }
        else
        {
            diff -= OccupySpreadDifferentCulturePenalty;
        }

        if (city.IsOccupationKingDeathAdvantage(defender))
        {
            diff += OccupySpreadKingDeadMandateBonus;
        }

        return diff;
    }
    private static bool IsOccupationKingDeathAdvantage(this City city, Kingdom defender)
    {
        if (city == null || defender == null)
        {
            return false;
        }

        // 君位空着(按人认：没有实体的君主也算在位，见 KingdomRulers)
        return !defender.HasRulerPerson();
    }
    private static int GetOccupySpreadDepthByMandateDiff(this City city, int effectiveDiff)
    {
        if (effectiveDiff < OccupySpreadMinMandateDiff)
        {
            return 0;
        }

        if (effectiveDiff >= 70)
        {
            return 3;
        }

        if (effectiveDiff >= 45)
        {
            return 2;
        }

        return 1;
    }

    private static int GetOccupySpreadLimitByMandateDiff(this City city, int effectiveDiff)
    {
        if (effectiveDiff < OccupySpreadMinMandateDiff)
        {
            return 0;
        }

        if (effectiveDiff >= 70)
        {
            return 8;
        }

        if (effectiveDiff >= 45)
        {
            return 5;
        }

        return 3;
    }
    private static bool IsValidAutoSpreadOccupyZone(this City city, Kingdom occupier, TileZone zone)
    {
        if (city == null || occupier == null || zone == null)
        {
            return false;
        }

        if (zone.world_edge)
        {
            return false;
        }

        if (zone.city != city)
        {
            return false;
        }

        if (city.kingdom == null)
        {
            return false;
        }

        if (!occupier.isInWarWith(city.kingdom))
        {
            return false;
        }

        Kingdom currentOccupier = city.GetTileZoneOccupier(zone);

        // 已经是自己占领，不需要重复扩张
        if (currentOccupier == occupier)
        {
            return false;
        }

        // 友军已经占领，不抢友军占领区
        if (currentOccupier != null && occupier.isInWarOnSameSide(currentOccupier))
        {
            return false;
        }

        if (!city.CanOccupyZoneFromFriendlyEdge(occupier, zone))
        {
            return false;
        }

        return true;
    }
    private static bool CanOccupyZoneFromFriendlyEdge(this City city, Kingdom occupier, TileZone zone)
    {
        if (city == null || occupier == null || zone == null)
        {
            return false;
        }

        if (zone.neighbours_all == null || zone.neighbours_all.Count() == 0)
        {
            return false;
        }

        for (int i = 0; i < zone.neighbours_all.Count(); i++)
        {
            TileZone neighbour = zone.neighbours_all[i];

            if (neighbour == null || neighbour.world_edge)
            {
                continue;
            }

            City neighbourCity = neighbour.city;
            if (neighbourCity == null || neighbourCity.isRekt())
            {
                continue;
            }

            Kingdom neighbourOccupier = neighbourCity.GetTileZoneOccupier(neighbour);
            if (neighbourOccupier != null && KingdomFrontLineHelper.IsFriendlyKingdom(occupier, neighbourOccupier))
            {
                return true;
            }

            Kingdom neighbourOwner = neighbourCity.kingdom;
            if (neighbourOccupier == null && neighbourOwner != null && KingdomFrontLineHelper.IsFriendlyKingdom(occupier, neighbourOwner))
            {
                return true;
            }
        }

        return false;
    }
    private static bool AddOccupiedTileZoneByMandateSpread(this City city, Kingdom occupier, TileZone tileZone)
    {
        if (city == null || occupier == null || tileZone == null)
        {
            return false;
        }

        if (occupier.isRekt())
        {
            return false;
        }

        if (!city.CanOccupyZoneFromFriendlyEdge(occupier, tileZone))
        {
            return false;
        }

        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;

        if (occupiedStatus == null)
        {
            return false;
        }

        Kingdom currentOccupier = city.GetTileZoneOccupier(tileZone);

        if (currentOccupier != null)
        {
            if (currentOccupier == occupier)
            {
                return false;
            }

            if (occupier.isInWarOnSameSide(currentOccupier))
            {
                return false;
            }

            city.RemoveOccupiedTileZone(currentOccupier, tileZone);
        }

        if (!occupiedStatus.ContainsKey(occupier.id))
        {
            occupiedStatus[occupier.id] = new List<int>();
        }

        List<int> zones = occupiedStatus[occupier.id];

        if (zones == null)
        {
            zones = new List<int>();
            occupiedStatus[occupier.id] = zones;
        }

        int tileZoneId = GetZoneId(tileZone);
        if (tileZoneId < 0 || zones.Contains(tileZoneId))
        {
            return false;
        }

        zones.Add(tileZoneId);
        city.GetOccupiedZoneOwnerMap()[tileZoneId] = occupier.id;
        OccupationReadIndex.Invalidate(city, tileZone);
        if (city.TryTriggerOccupationCaptureEvent(occupier, tileZone, zoneOccupationMode:true))
        {
            return true;
        }

        return true;
    }
    // landing：登陆(与敌国不接壤时的第一块滩头，见 FrontSystem)，不要求与己方控制区相连
    public static bool AddOccupiedTileZone(this City city, Kingdom occupier, TileZone tileZone, Actor capturer = null,
        bool landing = false)
    {
        var occupierId = occupier?.id??-1L;
        if (city == null || occupier == null || tileZone == null)
        {
            return false;
        }

        if (occupier.isRekt())
        {
            return false;
        }

        if (!landing && !city.CanOccupyZoneFromFriendlyEdge(occupier, tileZone))
        {
            return false;
        }

        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;

        if (occupiedStatus == null)
        {
            return false;
        }

        Kingdom currentOccupier = city.GetTileZoneOccupier(tileZone);

        if (currentOccupier != null)
        {
            // 已经是自己占领，不重复添加
            if (currentOccupier == occupier)
            {
                return false;
            }

            // 原版已有判断：如果双方在同一场战争中属于同一边，不转移
            if (occupier.isInWarOnSameSide(currentOccupier))
            {
                return false;
            }

            // 不是同一边，说明可以抢占/转移
            city.RemoveOccupiedTileZone(currentOccupier, tileZone);
        }

        if (!occupiedStatus.ContainsKey(occupierId))
        {
            occupiedStatus[occupierId] = new List<int>();
        }

        List<int> zones = occupiedStatus[occupierId];

        if (zones == null)
        {
            zones = new List<int>();
            occupiedStatus[occupierId] = zones;
        }

        int tileZoneId = GetZoneId(tileZone);
        if (tileZoneId < 0 || zones.Contains(tileZoneId))
        {
            return false;
        }

        zones.Add(tileZoneId);
        city.GetOccupiedZoneOwnerMap()[tileZoneId] = occupierId;
        OccupationReadIndex.Invalidate(city, tileZone);
        // 地上的镇村可能毁于兵火(见 RuralSettlementSystem)
        RuralSettlementSystem.OnZoneOccupied(city, occupier, tileZone);

        // 高正统占领自动扩张：只在手动/士兵占领成功后触发(望风归附的地不毁镇村)
        bool sparing = RuralSettlementSystem.Sparing;
        RuralSettlementSystem.Sparing = true;
        try
        {
            city.TrySpreadOccupiedZonesByMandate(occupier, tileZone);
        }
        finally
        {
            RuralSettlementSystem.Sparing = sparing;
        }

        // 主城池(城区那片)落入敌手：整个行政区投降，余下地块连同各村镇一并归占领方(见 FrontSystem.OnZoneTaken)
        EmpireCraft.Scripts.GeneralSystems.FrontSystem.OnZoneTaken(city, occupier, tileZone);

        // 检查是否完成占领
        city.CheckFinishedCapture(occupier);

        return true;
    }
    public static bool RemoveOccupiedTileZone(this City city, Kingdom occupier, TileZone tileZone)
    {
        var occupierId = occupier?.id??-1L;
        if (city == null || occupier == null || tileZone == null)
        {
            return false;
        }

        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;

        if (occupiedStatus == null)
        {
            return false;
        }

        if (!occupiedStatus.TryGetValue(occupierId, out var zones))
        {
            return false;
        }

        if (zones == null)
        {
            occupiedStatus.Remove(occupierId);
            OccupationReadIndex.Invalidate(city);
            return false;
        }

        int tileZoneId = GetZoneId(tileZone);
        bool removed = tileZoneId >= 0 && zones.Remove(tileZoneId);
        Dictionary<int, long> ownerMap = city.GetOccupiedZoneOwnerMap();
        if (tileZoneId >= 0 && ownerMap != null && ownerMap.TryGetValue(tileZoneId, out var currentOwner) && currentOwner == occupierId)
        {
            ownerMap.Remove(tileZoneId);
        }

        if (zones.Count == 0)
        {
            occupiedStatus.Remove(occupierId);
        }
        OccupationReadIndex.Invalidate(city, tileZone);
        return removed;
    }
    public static bool TransferOccupiedTileZone(this City city, Kingdom toKingdom, TileZone tileZone)
    {
        if (city == null || toKingdom == null || tileZone == null)
        {
            return false;
        }

        if (toKingdom.isRekt() || toKingdom.isNeutral())
        {
            return false;
        }

        Kingdom currentOccupier = city.GetTileZoneOccupier(tileZone);

        if (currentOccupier == null)
        {
            bool added = city.AddOccupiedTileZone(toKingdom, tileZone);
            
            return added;
        }

        if (currentOccupier == toKingdom)
        {
            return false;
        }

        if (toKingdom.isInWarOnSameSide(currentOccupier))
        {
            return false;
        }

        city.RemoveOccupiedTileZone(currentOccupier, tileZone);

        bool transferred = city.AddOccupiedTileZone(toKingdom, tileZone);

        return transferred;
    }
    public static Dictionary<Kingdom, List<TileZone>> GetOccupiedStatus(this City city)
    {
        if (city == null)
        {
            return null;
        }

        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;
        Dictionary<Kingdom, List<TileZone>> result = new Dictionary<Kingdom, List<TileZone>>();

        if (occupiedStatus == null)
        {
            return result;
        }

        foreach (var pair in occupiedStatus)
        {
            var kingdom = World.world.kingdoms.get(pair.Key);
            if (kingdom == null || pair.Value == null)
            {
                continue;
            }

            List<TileZone> zones = new List<TileZone>();
            for (int i = 0; i < pair.Value.Count; i++)
            {
                TileZone zone = GetZoneById(pair.Value[i]);
                if (zone != null)
                {
                    zones.Add(zone);
                }
            }

            result[kingdom] = zones;
        }

        return result;
    }
    public static bool RemoveOccupiedTileZoneFromAll(this City city, TileZone tileZone)
    {
        if (city == null || tileZone == null)
        {
            return false;
        }

        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;
        Dictionary<int, long> ownerMap = city.GetOccupiedZoneOwnerMap();

        if (occupiedStatus == null || occupiedStatus.Count == 0)
        {
            return false;
        }

        int tileZoneId = GetZoneId(tileZone);
        if (tileZoneId >= 0 && ownerMap != null && ownerMap.TryGetValue(tileZoneId, out var directOwner))
        {
            return city.RemoveOccupiedTileZone(World.world.kingdoms.get(directOwner), tileZone);
        }

        bool removedAny = false;

        List<long> emptyKingdoms = new List<long>();

        foreach (var pair in occupiedStatus)
        {
            List<int> zones = pair.Value;

            if (zones == null)
            {
                emptyKingdoms.Add(pair.Key);
                continue;
            }

            if (tileZoneId >= 0 && zones.Remove(tileZoneId))
            {
                removedAny = true;
            }

            if (zones.Count == 0)
            {
                emptyKingdoms.Add(pair.Key);
            }
        }

        foreach (long kingdom in emptyKingdoms)
        {
            occupiedStatus.Remove(kingdom);
        }

        if (removedAny)
        {
            if (tileZoneId >= 0)
            {
                ownerMap?.Remove(tileZoneId);
            }
        }

        OccupationReadIndex.Invalidate(city, tileZone);

        return removedAny;
    }
    public static Kingdom GetTileZoneOccupier(this City city, TileZone tileZone)
    {
        if (city == null || tileZone == null)
        {
            return null;
        }

        Dictionary<int, long> ownerMap = city.GetOccupiedZoneOwnerMap();
        if (ownerMap == null || ownerMap.Count == 0)
        {
            return null;
        }

        int tileZoneId = GetZoneId(tileZone);
        if (tileZoneId < 0)
        {
            return null;
        }

        ownerMap.TryGetValue(tileZoneId, out var occupier);
        return World.world.kingdoms.get(occupier);
    }
    public static bool IsTileZoneOccupied(this City city, TileZone tileZone)
    {
        return city.GetTileZoneOccupier(tileZone) != null;
    }
    // 这座城有没有被谁占着的地块(没有时 GetTileZoneOccupier 对它的每块地都是 null，平滑国界的重画指纹据此跳过逐块查)
    internal static bool HasOccupiedZones(this City city)
    {
        Dictionary<int, long> ownerMap = city.GetOccupiedZoneOwnerMap();
        return ownerMap != null && ownerMap.Count > 0;
    }
    public static int GetOccupiedTileZoneCount(this City city, Kingdom occupier)
    {
        if (city == null || occupier == null)
        {
            return 0;
        }

        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;

        if (occupiedStatus == null)
        {
            return 0;
        }

        if (!occupiedStatus.TryGetValue(occupier?.id??-1L, out var zones))
        {
            return 0;
        }

        if (zones == null)
        {
            return 0;
        }

        return zones.Count;
    }
    public static bool CheckFinishedCapture(this City city, Kingdom occupier)
    {
        return city.CheckFinishedCapture();
    }
    public static float GetOccupiedTileZoneRate(this City city, Kingdom occupier)
    {
        if (city == null || occupier == null)
        {
            return 0f;
        }

        if (city.zones == null || city.zones.Count == 0)
        {
            return 0f;
        }

        int occupiedCount = city.GetOccupiedTileZoneCount(occupier);

        return (float)occupiedCount / city.zones.Count;
    }
    public static Kingdom GetFinishedCaptureWinner(this City city)
    {
        if (city == null)
        {
            return null;
        }

        Kingdom originKingdom = city.kingdom;

        if (originKingdom == null || originKingdom.isRekt())
        {
            return null;
        }

        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;

        if (occupiedStatus == null || occupiedStatus.Count == 0)
        {
            return null;
        }

        int validZoneCount = city.GetValidCityZoneCount();

        if (validZoneCount <= 0)
        {
            return null;
        }

        Dictionary<Kingdom, int> validOccupiedCountMap = new Dictionary<Kingdom, int>();
        Dictionary<int, long> ownerMap = city.GetOccupiedZoneOwnerMap();
        int allEnemyOccupiedCount = 0;

        foreach (var pair in occupiedStatus)
        {
            Kingdom occupier = World.world.kingdoms.get(pair.Key);
            List<int> zones = pair.Value;

            if (occupier == null || zones == null || zones.Count == 0)
            {
                continue;
            }

            if (occupier.isRekt() || occupier.isNeutral())
            {
                continue;
            }

            if (occupier == originKingdom)
            {
                continue;
            }

            // 两国可能在另一场仗里同阵营，眼下彼此交战时仍算敌对占领。
            if (occupier.isInWarOnSameSide(originKingdom) && !FrontSystem.Hostile(occupier, originKingdom))
            {
                continue;
            }

            int count = 0;

            for (int i = 0; i < zones.Count; i++)
            {
                TileZone zone = GetZoneById(zones[i]);

                if (!city.IsValidCaptureZone(zone))
                {
                    continue;
                }

                int zoneId = GetZoneId(zone);
                if (ownerMap != null && zoneId >= 0 && ownerMap.TryGetValue(zoneId, out var currentOwner) && currentOwner != pair.Key)
                {
                    continue;
                }

                count++;
                allEnemyOccupiedCount++;
            }

            if (count > 0)
            {
                validOccupiedCountMap[occupier] = count;
            }
        }

        if (validOccupiedCountMap.Count == 0)
        {
            return null;
        }

        Kingdom bestOccupier = null;
        int bestCount = 0;

        foreach (var pair in validOccupiedCountMap)
        {
            Kingdom occupier = pair.Key;
            int count = pair.Value;

            if (bestOccupier == null || count > bestCount)
            {
                bestOccupier = occupier;
                bestCount = count;
                continue;
            }

            if (count == bestCount)
            {
                // 平手时，用正统值更高的国家获得优先权
                int currentMandate = occupier.GetEmpire()?.Mandate ?? 0;
                int bestMandate = bestOccupier.GetEmpire()?.Mandate ?? 0;

                if (currentMandate > bestMandate)
                {
                    bestOccupier = occupier;
                    bestCount = count;
                }
            }
        }

        if (bestOccupier == null)
        {
            return null;
        }

        float occupiedRateByAllEnemies = (float)allEnemyOccupiedCount / validZoneCount;
        float requiredRate = city.GetRequiredFinishedCaptureRate(bestOccupier);

        if (occupiedRateByAllEnemies >= requiredRate)
        {
            return bestOccupier;
        }

        return null;
    }
    public static bool IsFullyOccupiedBy(this City city, Kingdom occupier)
    {
        if (city == null || occupier == null)
        {
            return false;
        }

        Kingdom winner = city.GetFinishedCaptureWinner();

        return winner == occupier;
    }

    public static int GetValidCityZoneCount(this City city)
    {
        if (city == null || city.zones == null || city.zones.Count == 0)
        {
            return 0;
        }

        int count = 0;

        for (int i = 0; i < city.zones.Count; i++)
        {
            TileZone zone = city.zones[i];

            if (!city.IsValidCaptureZone(zone))
            {
                continue;
            }

            count++;
        }

        return count;
    }

    public static bool IsValidCaptureZone(this City city, TileZone zone)
    {
        if (city == null || zone == null)
        {
            return false;
        }

        if (zone.world_edge)
        {
            return false;
        }

        if (zone.city != city)
        {
            return false;
        }

        return true;
    }

    public static float GetRequiredFinishedCaptureRate(this City city, Kingdom occupier)
    {
        if (city == null || occupier == null)
        {
            return 1.0f;
        }

        Kingdom originKingdom = city.kingdom;

        if (originKingdom == null)
        {
            return 1.0f;
        }

        Empire originEmpire = originKingdom.GetEmpire();
        Empire captureEmpire = occupier.GetEmpire();

        int originMandate = originEmpire?.Mandate ?? 0;
        int captureMandate = captureEmpire?.Mandate ?? 0;

        bool sameCulture = false;

        try
        {
            sameCulture =
                originKingdom.GetEmpireCraftCulture() != null &&
                originKingdom.GetEmpireCraftCulture() == occupier.GetEmpireCraftCulture();
        }
        catch
        {
            sameCulture = false;
        }

        // 基础值：默认需要 80% 土地被敌对势力占领
        float requiredRate = 0.80f;

        // 正统差距：进攻方正统越高，越容易完成占领；防守方正统越高，越难完成占领
        int mandateDiff = captureMandate - originMandate;

        // 每 1 点正统差距影响 0.5%，最多影响 15%
        float mandateModifier = Mathf.Clamp(mandateDiff * 0.005f, -0.15f, 0.15f);

        requiredRate -= mandateModifier;

        // 同族更容易接管，异族更难接管
        if (sameCulture)
        {
            requiredRate -= 0.10f;
        }
        else
        {
            requiredRate += 0.10f;
        }

        // 最低 50%，最高 95%
        requiredRate = Mathf.Clamp(requiredRate, 0.50f, 0.95f);

        return requiredRate;
    }
    
    public static bool CheckFinishedCapture(this City city)
    {
        if (city == null)
        {
            return false;
        }

        Kingdom winner = city.GetFinishedCaptureWinner();

        if (winner == null)
        {
            return false;
        }

        if (city.kingdom == winner)
        {
            return false;
        }

        city.finishCapture(winner);
        city.ClearOccupiedStatus();

        return true;
    }
    private static float GetOccupationCaptureChance(this Actor victim)
    {
        if (victim == null) return 0f;
        // 皇帝、国君按人认(君主改纯数据的国里落成的君主实体 isKing() 是假，见 KingdomRulerChecks)
        if (victim.IsEmperorPerson()) return OccupationCaptureEmperorChance;
        if (victim.IsRulerPerson()) return OccupationCaptureKingChance;
        // 城主按城官职认(纯净地图下城主落成的实体原版 isCityLeader 为假，见 CityLeaderChecks)
        if (victim.IsCityLeaderPerson()) return OccupationCaptureLordChance;
        return 0f;
    }

    private static Actor FindOccupationCaptureTarget(this City city, TileZone zone, bool zoneOccupationMode)
    {
        if (city == null || city.kingdom == null)
        {
            return null;
        }

        // 皇帝、国君眼下有实体才站得到地块上(没有实体的君主捉不到，见报告)
        Actor emperor = city.kingdom.GetEmpire()?.EmperorBody;
        if (emperor != null && !emperor.isRekt() && emperor.isAlive())
        {
            if (!zoneOccupationMode || emperor.current_tile?.zone == zone)
            {
                return emperor;
            }
        }

        Actor king = city.kingdom.RulerBody();
        if (king != null && !king.isRekt() && king.isAlive())
        {
            if (!zoneOccupationMode || king.current_tile?.zone == zone)
            {
                return king;
            }
        }

        // 城主有实体的看他站在哪块地；纯净地图下城主多是没有实体的纯数据人(见 CityLeaders)，另由 TryCaptureDataLord 办
        Actor leader = city.LeaderBody();
        if (leader != null && !leader.isRekt() && leader.isAlive())
        {
            if (!zoneOccupationMode || leader.current_tile?.zone == zone)
            {
                return leader;
            }
        }

        return null;
    }

    private static void ApplyOccupationCaptureRewards(this City city, Actor capturer, Actor victim)
    {
        if (capturer == null || capturer.isRekt() || victim == null || victim.isRekt())
        {
            return;
        }

        int performanceReward = victim.IsEmperorPerson()
            ? OccupationCaptureEmperorPerformanceReward
            : (victim.IsRulerPerson() ? OccupationCaptureKingPerformanceReward : OccupationCaptureLordPerformanceReward);

        if (capturer.GetIdentity() != null)
        {
            capturer.GetIdentity().TotalPerformance += performanceReward;
        }

        int capturedInfluence = victim.data?.renown ?? 0;
        if (capturer.data != null && capturedInfluence > 0)
        {
            capturer.data.renown += capturedInfluence;
            victim.data.renown = 0;
        }
    }

    private static void ForceOccupyAllRemainingZones(this City city, Kingdom occupier)
    {
        if (city == null || occupier == null || city.zones == null)
        {
            return;
        }
        OccupationReadIndex.Invalidate(city);
        var occupierId = occupier?.id??-1L;
        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;
        if (!occupiedStatus.ContainsKey(occupierId))
        {
            occupiedStatus[occupierId] = new List<int>();
        }

        List<int> occupierZones = occupiedStatus[occupierId];
        for (int i = 0; i < city.zones.Count; i++)
        {
            TileZone currentZone = city.zones[i];
            if (!city.IsValidCaptureZone(currentZone))
            {
                continue;
            }

            Kingdom currentOccupier = city.GetTileZoneOccupier(currentZone);
            if (currentOccupier != null && currentOccupier != occupier)
            {
                city.RemoveOccupiedTileZone(currentOccupier, currentZone);
            }

            int currentZoneId = GetZoneId(currentZone);
            if (currentZoneId < 0)
            {
                continue;
            }

            if (!occupierZones.Contains(currentZoneId))
            {
                occupierZones.Add(currentZoneId);
            }

            city.GetOccupiedZoneOwnerMap()[currentZoneId] = occupierId;
        }
    }

    private static void ForceKingdomSurrenderTo(this Kingdom defeated, Kingdom occupier, City capturedCity)
    {
        if (defeated == null || occupier == null || defeated.isRekt() || defeated == occupier)
        {
            return;
        }

        List<City> citySnapshot = new List<City>(defeated.cities);
        if (capturedCity != null && capturedCity.kingdom == defeated)
        {
            capturedCity.finishCapture(occupier);
        }

        for (int i = 0; i < citySnapshot.Count; i++)
        {
            City targetCity = citySnapshot[i];
            if (targetCity == null || targetCity.isRekt() || targetCity.kingdom != defeated)
            {
                continue;
            }

            targetCity.joinAnotherKingdom(occupier, true);
        }
    }

    public static bool TryTriggerOccupationCaptureEvent(this City city, Kingdom occupier, TileZone zone = null, Actor capturer = null, bool zoneOccupationMode = false)
    {
        if (!EnableOccupationCaptureEvents)
        {
            return false;
        }

        // Only a concrete occupied battle zone can produce a capture event.
        if (city == null || occupier == null || zone == null || city.kingdom == null || city.kingdom == occupier)
        {
            return false;
        }

        Actor victim = city.FindOccupationCaptureTarget(zone, zoneOccupationMode);
        // 没有实体的皇帝、国君(君主改纯数据的国)：当他坐镇都城城心，掷中了才请他本人出面(落成)，照下面实体君主的办法办，
        // 办完并回——没被废掉的他照旧是君主(见 TakeDataRulerForCapture)
        bool summoned = false, rolled = false;
        if (victim == null)
        {
            victim = city.TakeDataRulerForCapture(occupier, zone, zoneOccupationMode, out summoned);
            if (victim == null) return city.TryCaptureDataLord(occupier, zone, capturer, zoneOccupationMode);
            rolled = true;
        }
        try
        {
            return city.ResolveOccupationCapture(occupier, victim, capturer, zoneOccupationMode, rolled);
        }
        finally
        {
            if (summoned && victim.data != null && !victim.isRekt() && victim.isAlive()) KingdomRulerSummon.Release(victim, true);
        }
    }

    // 捉没有实体的皇帝、国君：只在他的都城、敌军占到城心那块地时(同纯数据城主，见 TryCaptureDataLord)，几率同实体的皇帝、国君。
    // 掷中才落成；fresh 为真表示实体是为这一回刚落成的
    private static Actor TakeDataRulerForCapture(this City city, Kingdom occupier, TileZone zone, bool zoneOccupationMode, out bool fresh)
    {
        fresh = false;
        Kingdom realm = city.kingdom;
        if (!KingdomRulers.DataMode(realm) || realm == occupier || realm.capital != city) return null;
        if (zoneOccupationMode && zone != city.getTile()?.zone) return null;
        if (!realm.RulerPerson().Virtual) return null;
        float chance = realm.GetEmpire()?.CoreKingdom == realm ? OccupationCaptureEmperorChance : OccupationCaptureKingChance;
        if (UnityEngine.Random.value > chance) return null;
        return KingdomRulerSummon.Take(realm, null, out fresh);
    }

    // rolled：几率已经掷过(没有实体的君主先掷后落成)
    private static bool ResolveOccupationCapture(this City city, Kingdom occupier, Actor victim, Actor capturer, bool zoneOccupationMode, bool rolled)
    {
        if (victim.kingdom == null || victim.kingdom == occupier)
        {
            return false;
        }

        float chance = victim.GetOccupationCaptureChance();
        if (!rolled && (chance <= 0f || UnityEngine.Random.value > chance))
        {
            return false;
        }

        Actor captureActor = capturer;
        if (captureActor == null || captureActor.isRekt() || captureActor.kingdom != occupier)
        {
            captureActor = occupier.RulerBody();
        }

        city.ApplyOccupationCaptureRewards(captureActor, victim);

        if (victim.IsEmperorPerson())
        {
            victim.GetEmpire()?.AddMandate(-3000);
            if (zoneOccupationMode)
            {
                city.ForceOccupyAllRemainingZones(occupier);
                city.CheckFinishedCapture();
            }
            else
            {
                city.finishCapture(occupier);
            }

            TranslateHelper.LogOccupationCaptureEvent(captureActor, victim, "occupation_capture_result_emperor", occupier.GetEmpire());
            return true;
        }

        if (victim.IsRulerPerson())
        {
            Kingdom victimKingdom = KingdomRulers.RealmOf(victim) ?? victim.kingdom;
            if (victimKingdom == null || victimKingdom.isRekt()) return false;
            War activeWar = null;
            War typedWar = null;
            foreach (War war in occupier.getWars())
            {
                if (war == null || !war.isAlive())
                {
                    continue;
                }

                bool occupierParticipates = war._list_attackers.Contains(occupier) || war._list_defenders.Contains(occupier);
                bool victimParticipates = war._list_attackers.Contains(victimKingdom) || war._list_defenders.Contains(victimKingdom);
                if (!occupierParticipates || !victimParticipates)
                {
                    continue;
                }

                activeWar ??= war;
                if (war.GetEmpireWarType() != EmpireWarType.None)
                {
                    typedWar = war;
                    break;
                }
            }

            if (typedWar != null)
            {
                typedWar.lostWar(victimKingdom);
                if (occupier.GetEmpire()?.CoreKingdom?.GetRegime()?.enable_auto_honorary_peerages == true)
                {
                    captureActor.GrantHonoraryPeerage(occupier.GetEmpire(), "tang_honorary_zhongyi_hou");
                }
                TranslateHelper.LogOccupationCaptureEvent(captureActor, victim, "occupation_capture_result_king_war_released", occupier.GetEmpire());
                return true;
            }

            if (activeWar != null)
            {
                activeWar.lostWar(victimKingdom);
                if (occupier.GetEmpire()?.CoreKingdom?.GetRegime()?.enable_auto_honorary_peerages == true)
                {
                    captureActor.GrantHonoraryPeerage(occupier.GetEmpire(), "tang_honorary_zhongyi_hou");
                }
            }

            if (UnityEngine.Random.value <= OccupationCaptureKingReleaseChance)
            {
                TranslateHelper.LogOccupationCaptureEvent(captureActor, victim, "occupation_capture_result_king_released", occupier.GetEmpire());
                return true;
            }

            if (zoneOccupationMode)
            {
                city.ForceOccupyAllRemainingZones(occupier);
                city.CheckFinishedCapture();
            }
            else
            {
                city.finishCapture(occupier);
            }

            TranslateHelper.LogOccupationCaptureEvent(captureActor, victim, "occupation_capture_result_king_city", occupier.GetEmpire());
            return true;
        }

        if (victim.IsCityLeaderPerson())
        {
            if (zoneOccupationMode)
            {
                city.ForceOccupyAllRemainingZones(occupier);
                city.CheckFinishedCapture();
            }
            else
            {
                city.finishCapture(occupier);
            }

            TranslateHelper.LogOccupationCaptureEvent(captureActor, victim, "occupation_capture_result_lord", occupier.GetEmpire());
            return true;
        }

        return false;
    }

    // 君主身故兼并的日志：有实体的照 TranslateHelper.LogOccupationCaptureEvent；没有实体的君主按名字记
    private static void LogRulerDeathAnnexation(Actor announcer, Actor deceased, string deceasedName, Kingdom realm, string resultKey, Empire empire)
    {
        if (deceased != null)
        {
            TranslateHelper.LogOccupationCaptureEvent(announcer, deceased, resultKey, empire);
            return;
        }
        string capturerName = TranslateHelper.GetActorFullLogName(announcer);
        if (string.IsNullOrWhiteSpace(capturerName)) capturerName = announcer?.getName() ?? "";
        new WorldLogMessage(EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLogLibrary.occupation_capture_event_log,
            capturerName, deceasedName ?? "", LM.Get(resultKey))
        {
            color_special1 = announcer?.getColor()._color_text ?? Toolbox.color_log_good,
            color_special2 = realm?.getColor()._color_text ?? Toolbox.color_log_warning,
            color_special3 = realm?.getColor()._color_text ?? Toolbox.color_log_warning
        }.RecordIntoEmpire(empire);
    }

    // 捉纯数据城主(纯净地图)：城主是城官职上没有实体的人(见 CityLeaders)，站不到哪块地上——当他坐镇城心(以前的城主实体
    // 就任时走到城心)，敌军占到城心那块地才可能被捉，几率、赏罚同实体城主：捉人者记政绩、夺其名望，整城失守
    private static bool TryCaptureDataLord(this City city, Kingdom occupier, TileZone zone, Actor capturer, bool zoneOccupationMode)
    {
        if (!CityLeaders.DataMode(city)) return false;
        PersonView lord = city.LeaderPerson();
        if (!lord.Exists || !lord.Alive || lord.Body != null || lord.Kingdom == null || lord.Kingdom == occupier) return false;
        if (zoneOccupationMode && zone != city.getTile()?.zone) return false;
        if (UnityEngine.Random.value > OccupationCaptureLordChance) return false;

        Actor captureActor = capturer;
        if (captureActor == null || captureActor.isRekt() || captureActor.kingdom != occupier)
        {
            captureActor = occupier.RulerBody();
        }

        if (captureActor != null && !captureActor.isRekt())
        {
            if (captureActor.GetIdentity() != null)
            {
                captureActor.GetIdentity().TotalPerformance += OccupationCaptureLordPerformanceReward;
            }

            int capturedInfluence = lord.Renown;
            if (captureActor.data != null && capturedInfluence > 0)
            {
                captureActor.data.renown += capturedInfluence;
                lord.AddRenown(-capturedInfluence);
            }
        }

        Kingdom lordKingdom = lord.Kingdom;
        if (zoneOccupationMode)
        {
            city.ForceOccupyAllRemainingZones(occupier);
            city.CheckFinishedCapture();
        }
        else
        {
            city.finishCapture(occupier);
        }

        // 同 TranslateHelper.LogOccupationCaptureEvent，被捉的人按名字记(官名 + 人名)
        string capturerName = TranslateHelper.GetActorFullLogName(captureActor);
        if (string.IsNullOrWhiteSpace(capturerName)) capturerName = captureActor?.getName() ?? "";
        string officeName = city.GetOffice()?.GetOfficeName(city);
        string template = LM.Get("log_actor_full_name_format");
        string victimName = string.IsNullOrWhiteSpace(officeName) ? lord.Name
            : string.IsNullOrWhiteSpace(template) || template == "log_actor_full_name_format" ? officeName + " " + lord.Name
            : template.Replace("$office$", officeName).Replace("$actor$", lord.Name);
        string resultText = LM.Get("occupation_capture_result_lord");
        new WorldLogMessage(EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLogLibrary.occupation_capture_event_log,
            capturerName, victimName, resultText)
        {
            color_special1 = captureActor?.getColor()._color_text ?? Toolbox.color_log_good,
            color_special2 = lordKingdom?.getColor()._color_text ?? Toolbox.color_log_warning,
            color_special3 = lordKingdom?.getColor()._color_text ?? Toolbox.color_log_warning
        }.RecordIntoEmpire(occupier.GetEmpire());
        return true;
    }

    // 与 GetFinishedCaptureWinner 内部选取逻辑保持一致（同一敌对阵营不算敌对占领、
    // 按单一占领方实际占据的合法 zone 数量决出赢家、并列时按正统值优先），唯一区别是
    // 这里把"综合所有敌对势力加起来的占领率"直接返回给调用方比较，而不是内置固定用
    // GetRequiredFinishedCaptureRate() 的动态门槛——调用方（统治者死亡兼并逻辑）需要
    // 用一个独立于那套动态门槛的固定阈值。如果以后修改了 GetFinishedCaptureWinner 的
    // 选取算法，这里也要同步更新。
    private static bool TryFindDominantHostileOccupier(this City city, out Kingdom occupier, out float combinedOccupiedRate)
    {
        occupier = null;
        combinedOccupiedRate = 0f;

        if (city == null || city.isRekt())
        {
            return false;
        }

        Kingdom originKingdom = city.kingdom;
        if (originKingdom == null || originKingdom.isRekt())
        {
            return false;
        }

        Dictionary<long, List<int>> occupiedStatus = city.GetOrCreate().OccupiedStatus;
        if (occupiedStatus == null || occupiedStatus.Count == 0)
        {
            return false;
        }

        int validZoneCount = city.GetValidCityZoneCount();
        if (validZoneCount <= 0)
        {
            return false;
        }

        Dictionary<Kingdom, int> validOccupiedCountMap = new Dictionary<Kingdom, int>();
        Dictionary<int, long> ownerMap = city.GetOccupiedZoneOwnerMap();
        int allEnemyOccupiedCount = 0;

        foreach (var pair in occupiedStatus)
        {
            Kingdom candidate = World.world.kingdoms.get(pair.Key);
            List<int> zones = pair.Value;

            if (candidate == null || zones == null || zones.Count == 0)
            {
                continue;
            }

            if (candidate.isRekt() || candidate.isNeutral())
            {
                continue;
            }

            if (candidate == originKingdom)
            {
                continue;
            }

            // 如果和原城市国家在同一战争阵营，不算敌对占领
            if (candidate.isInWarOnSameSide(originKingdom))
            {
                continue;
            }

            int count = 0;

            for (int i = 0; i < zones.Count; i++)
            {
                TileZone zone = GetZoneById(zones[i]);

                if (!city.IsValidCaptureZone(zone))
                {
                    continue;
                }

                int zoneId = GetZoneId(zone);
                if (ownerMap != null && zoneId >= 0 && ownerMap.TryGetValue(zoneId, out var currentOwner) && currentOwner != pair.Key)
                {
                    continue;
                }

                count++;
                allEnemyOccupiedCount++;
            }

            if (count > 0)
            {
                validOccupiedCountMap[candidate] = count;
            }
        }

        if (validOccupiedCountMap.Count == 0)
        {
            return false;
        }

        Kingdom bestOccupier = null;
        int bestCount = 0;

        foreach (var pair in validOccupiedCountMap)
        {
            Kingdom candidate = pair.Key;
            int count = pair.Value;

            if (bestOccupier == null || count > bestCount)
            {
                bestOccupier = candidate;
                bestCount = count;
                continue;
            }

            if (count == bestCount)
            {
                int currentMandate = candidate.GetEmpire()?.Mandate ?? 0;
                int bestMandate = bestOccupier.GetEmpire()?.Mandate ?? 0;

                if (currentMandate > bestMandate)
                {
                    bestOccupier = candidate;
                    bestCount = count;
                }
            }
        }

        if (bestOccupier == null)
        {
            return false;
        }

        occupier = bestOccupier;
        combinedOccupiedRate = (float)allEnemyOccupiedCount / validZoneCount;
        return true;
    }

    // Phase 17："都占领地块百分之七十了如果当地(城市)统治者死了就直接全占领"——
    // 普通城市（非首都，或者无王王国的首都，因为那种情况下城主本身就是最高统治者，
    // 走这条分支而不是下面的国王分支）的城主真正阵亡时，如果城市已经被单一敌对
    // 政权合计占领到 70% 以上，直接判定整城归于占领地块最多的一方，不再等占领率追上动态门槛或等下一次
    // 随机的"占领捕获事件"来结算。
    // ledCity：他做城主的城，身故收尾之前先记下(纯净地图下城主是城官职的任上者，原版 isCityLeader 认不出，身故入口卸任后
    // 也查不到了，见 ActorPatch.DieOnce)；没给的照原版城主实体认。没有实体的城主身故走下面按城的那一版(见 PersonDeath.Settle)
    public static void TryResolveCityLeaderDeathAnnexation(this Actor deceased, City ledCity = null)
    {
        if (!EnableRulerDeathAnnexation)
        {
            return;
        }

        if (deceased == null)
        {
            return;
        }

        City city = ledCity ?? (deceased.isCityLeader() ? deceased.city : null);
        city.TryResolveLeaderDeathAnnexation(deceased.getName(), deceased);
    }

    // 同上，按城办(纯净地图下没有实体的城主身故，由人物身故入口 PersonDeath.Settle 调；deceased 为空时日志按名字记)
    public static void TryResolveLeaderDeathAnnexation(this City city, string deceasedName, Actor deceased = null)
    {
        if (!EnableRulerDeathAnnexation)
        {
            return;
        }

        if (city == null || city.isRekt())
        {
            return;
        }

        Kingdom kingdom = city.kingdom;
        if (kingdom == null || kingdom.isRekt())
        {
            return;
        }

        // 有王的王国里，首都由国王代表，走 TryResolveKingDeathAnnexation 那条分支。
        if (kingdom.capital == city && kingdom.HasRulerPerson())
        {
            return;
        }

        if (!city.TryFindDominantHostileOccupier(out Kingdom occupier, out float occupiedRate))
        {
            return;
        }

        if (occupiedRate < RulerDeathAnnexationThreshold)
        {
            return;
        }

        if (!occupier.isInWarWith(kingdom))
        {
            return;
        }

        Actor announcer = occupier.RulerBody() ?? occupier.GetEmpire()?.EmperorBody;
        city.ForceOccupyAllRemainingZones(occupier);
        city.finishCapture(occupier);
        city.ClearOccupiedStatus();
        LogRulerDeathAnnexation(announcer, deceased, deceasedName, kingdom, "occupation_capture_result_lord_death_annexation",
            occupier.GetEmpire());
    }

    // Phase 17："首都的话就判断国王死亡,国王死亡就王国或者分裂(概率)全境占领"——
    // 首都已经被敌对政权合计占领到 70% 以上时，国王真正阵亡就直接结算：按概率
    // 要么整个王国直接并入主要占领方，要么王国瓦解——首都归主要占领方，其余
    // 各城市按各自实际已经被谁占领来分别易主，完全没被触碰过的城市保留在原
    // 王国，交由既有的继承人机制处理。若两国间存在专门类型的战争（比如"去帝号"
    // 或"索取法理"），则让位给那套战争自己的胜负结算逻辑，避免重复易主。
    public static void TryResolveKingDeathAnnexation(this Actor deceased)
    {
        if (!EnableRulerDeathAnnexation)
        {
            return;
        }

        if (deceased == null)
        {
            return;
        }

        // 原版 king 照旧。君主改纯数据的国里身故的君主实体(为办事落成的、留在地图上的)：这时君位已经出缺
        // (ActorPatch.DieOnce 先办 KingdomRulers.Died)，按"刚离位的那位"认回他的国(Leaving 记的 last_ruler_identity_id)。
        // 没有实体的君主身故不经这里，由 TryResolveRulerDeathAnnexation(国, 名字) 办
        Kingdom kingdom = deceased.isKing() ? deceased.kingdom : null;
        if (kingdom != null && kingdom.king != deceased) kingdom = null;
        // 只认这一回身故入口里确实按君主身故办了的(KingdomRulers.Died 记下)。以前按"该国眼下空位且上一位君主是他"认，
        // 被废后在世的旧君日后死去、该国又恰好空着，会被当成君主身故
        if (kingdom == null && KingdomRulers.Active) kingdom = KingdomRulers.TakeDemisedRealm(deceased);
        kingdom.TryResolveRulerDeathAnnexation(deceased.getName(), deceased);
    }

    // 同上，按国办(君主改纯数据的国里没有实体的君主身故，由身故入口调；deceased 为空时日志按名字记)
    public static void TryResolveRulerDeathAnnexation(this Kingdom kingdom, string deceasedName, Actor deceased = null)
    {
        if (!EnableRulerDeathAnnexation || kingdom == null || kingdom.isRekt())
        {
            return;
        }

        City capital = kingdom.capital;
        if (capital == null || capital.isRekt())
        {
            return;
        }

        if (!capital.TryFindDominantHostileOccupier(out Kingdom occupier, out float occupiedRate))
        {
            return;
        }

        if (occupiedRate < RulerDeathAnnexationThreshold)
        {
            return;
        }

        if (!occupier.isInWarWith(kingdom))
        {
            return;
        }

        War typedWar = null;
        War activeWar = null;
        foreach (War war in occupier.getWars())
        {
            if (war == null || !war.isAlive())
            {
                continue;
            }

            bool occupierParticipates = war._list_attackers.Contains(occupier) || war._list_defenders.Contains(occupier);
            bool kingdomParticipates = war._list_attackers.Contains(kingdom) || war._list_defenders.Contains(kingdom);
            if (!occupierParticipates || !kingdomParticipates)
            {
                continue;
            }

            activeWar ??= war;
            if (war.GetEmpireWarType() != EmpireWarType.None)
            {
                typedWar = war;
                break;
            }
        }

        // 专门类型的战争（去帝号/索取法理等）自己有一套胜负结算逻辑，别抢它的活。
        if (typedWar != null)
        {
            return;
        }

        Actor announcer = occupier.RulerBody() ?? occupier.GetEmpire()?.EmperorBody;
        capital.ForceOccupyAllRemainingZones(occupier);

        // Snapshot every city's current winner before any capture or war-ending
        // callback can clear OccupiedStatus. The 70% capital threshold intentionally
        // combines all hostile occupation, while each city still goes to its own
        // largest occupier during a collapse.
        List<City> kingdomCities = kingdom.cities != null
            ? new List<City>(kingdom.cities)
            : new List<City>();
        Dictionary<City, Kingdom> occupiedCityWinners = new Dictionary<City, Kingdom>();
        foreach (City otherCity in kingdomCities)
        {
            if (otherCity == null || otherCity.isRekt() || otherCity == capital || otherCity.kingdom != kingdom)
            {
                continue;
            }

            if (otherCity.TryFindDominantHostileOccupier(out Kingdom otherOccupier, out float _) &&
                otherOccupier.isInWarWith(kingdom))
            {
                occupiedCityWinners[otherCity] = otherOccupier;
            }
        }

        if (UnityEngine.Random.value <= KingDeathWholeKingdomSurrenderChance)
        {
            // 整体投降：王国全境（含首都）直接并入主要占领方。
            kingdom.ForceKingdomSurrenderTo(occupier, capital);
            capital.ClearOccupiedStatus();
            LogRulerDeathAnnexation(announcer, deceased, deceasedName, kingdom, "occupation_capture_result_king_death_kingdom_surrender", occupier.GetEmpire());
        }
        else
        {
            // 王国瓦解：首都并入主要占领方；国王一死，其余各城市但凡已经被
            // 某个敌对国家实际占领（无论占了多少），也一并就地易主给各自的
            // 占领者——不再单独要求达到 70% 门槛，因为中枢已经垮了。未被占领
            // 的城市除新首都外各自独立，确保“王国瓦解”真的改变政治版图。
            capital.joinAnotherKingdom(occupier, true);
            capital.ClearOccupiedStatus();

            HashSet<City> transferredOccupiedCities = new HashSet<City>();
            foreach (var pair in occupiedCityWinners)
            {
                City otherCity = pair.Key;
                Kingdom otherOccupier = pair.Value;
                if (otherCity == null || otherCity.isRekt() || otherCity == capital || otherCity.kingdom != kingdom)
                {
                    continue;
                }

                if (otherOccupier == null || otherOccupier.isRekt())
                {
                    continue;
                }

                otherCity.ForceOccupyAllRemainingZones(otherOccupier);
                otherCity.joinAnotherKingdom(otherOccupier, true);
                otherCity.ClearOccupiedStatus();
                transferredOccupiedCities.Add(otherCity);
            }

            City successorCapital = kingdom.isRekt() ? null : kingdom.capital;
            foreach (City otherCity in kingdomCities)
            {
                if (otherCity == null || otherCity.isRekt() || otherCity == capital ||
                    otherCity == successorCapital || otherCity.kingdom != kingdom ||
                    transferredOccupiedCities.Contains(otherCity))
                {
                    continue;
                }

                // 各城由城主本人立国(纯净地图下城主多是纯数据人，见 CityLeaders，按人立国不落成，见 KingdomFounding.Found)，
                // 没有城主取城里随便一位
                PersonView collapseLeader = EmpireCraft.Scripts.GeneralSystems.KingdomFounding.Leader(otherCity);
                if (collapseLeader.Body != null && !collapseLeader.Body.CanFoundCivKingdom()) collapseLeader = default;
                if (!collapseLeader.Exists)
                {
                    Actor local = otherCity.units?.FirstOrDefault(actor => actor != null && !actor.isRekt());
                    if (local != null) collapseLeader = PersonView.Of(local);
                }

                // 一个人都没有：君主改纯数据的世界里照样各自成国(由城主这个人或记一位新人出面，见 KingdomFounding)；
                // 没启用的照旧跳过
                if (!collapseLeader.Exists && !EmpireCraft.Scripts.GeneralSystems.KingdomFounding.Available(otherCity))
                {
                    continue;
                }

                // 打着的仗里国君死在被占的都城、王国瓦解：照原规矩收尾，不许自立的闸放行(见 SecessionGate)
                EmpireCraft.Scripts.GeneralSystems.SecessionGate.Sanctioned(() =>
                    EmpireCraft.Scripts.GeneralSystems.KingdomFounding.Found(otherCity, collapseLeader, rebellion: false, fellApart: true));
                otherCity.ClearOccupiedStatus();
            }

            LogRulerDeathAnnexation(announcer, deceased, deceasedName, kingdom, "occupation_capture_result_king_death_kingdom_split", occupier.GetEmpire());
        }

        // End the relevant ordinary war only after all occupation-dependent
        // transfers have finished; WarPatch clears occupation data on war end.
        if (activeWar != null && activeWar.isAlive())
        {
            activeWar.lostWar(kingdom);
        }
    }

    // 只清除指定国家留下的占领(区块占领与原版占领进度)，其他国家的占领保留。
    // 战争结束时用：A 与 C 停战，不能把 B 正在攻占 A 城的进度一并清掉
    public static void ClearOccupationBy(this City city, Func<Kingdom, bool> occupier)
    {
        if (city == null || occupier == null) return;
        OccupationReadIndex.Invalidate(city);
        CityExtraData data = city.GetOrCreate();
        if (data.OccupiedStatus != null && data.OccupiedStatus.Count > 0)
        {
            foreach (long id in data.OccupiedStatus.Keys.ToList())
            {
                Kingdom kingdom = World.world.kingdoms.get(id);
                if (kingdom != null && !occupier(kingdom)) continue;
                data.OccupiedStatus.Remove(id);
                if (data.OccupiedZoneOwners == null) continue;
                foreach (int zone in data.OccupiedZoneOwners.Where(pair => pair.Value == id).Select(pair => pair.Key).ToList())
                    data.OccupiedZoneOwners.Remove(zone);
            }
        }
        try
        {
            foreach (Kingdom kingdom in city._capturing_units.Keys.ToList())
                if (kingdom != null && occupier(kingdom)) city._capturing_units.Remove(kingdom);
            if (city.being_captured_by != null && occupier(city.being_captured_by)) city.clearCapture();
        }
        catch
        {
            // Ignore vanilla capture cleanup failures here.
        }
    }

    public static void ClearOccupiedStatus(this City city)
    {
        if (city == null)
        {
            return;
        }
        OccupationReadIndex.Invalidate(city);

        try
        {
            city.clearCapture();
        }
        catch
        {
            // Ignore vanilla capture visual cleanup failures here.
        }

        CityExtraData data = city.GetOrCreate();
        if (data.OccupiedStatus == null || data.OccupiedStatus.Count == 0)
        {
            data.OccupiedZoneOwners?.Clear();
            return;
        }
        data.OccupiedStatus = new Dictionary<long, List<int>>();
        data.OccupiedZoneOwners?.Clear();
    }
    public static EmpireCore GetEmpireCore(this City c)
    {
        EmpireCoreManager.EmpireCores.TryGetValue(c.GetEmpireCoreID(), out EmpireCore core);
        return core;
    }
    public static void AddCorruptionRate(this City city, double addition)
    {
        if (city == null || addition == 0) return;
        addition = RulerTraitSystem.ScaleCorruptionGain(city.kingdom, addition);
        double current = city.GetCorruptionRate();
        if ((current >= 1.0f && addition > 0) || (current <= 0.0f && addition < 0))
        {
            return;
        }

        // 越烂涨得越慢(见 CorruptionTuning)
        city.SetCorruptionRate(current + CorruptionTuning.Config.Damp(current, addition));
    }

    public static bool HasBeenCombined(this City city)
    {
        return city.buildings.Any(b => b.asset.id.Contains("city_"));
    }
    public static void InitialRegime(this City city)
    {
        if (!city.hasKingdom()) return;
        if (city.kingdom.GetRegime()==null) return;
        CityType cityType = EmpireCraftKingdomBehCheckKingdomType.CalcCityType(city.kingdom);
        city.SetCityType(cityType);
        BureauSetting citySetting = null;
        var bc = city.kingdom.GetRegime().bureau_config;
        if (bc != null && bc.cities != null)
        {
            bc.cities.TryGetValue(cityType, out citySetting);
        }
        if (citySetting == null)
        {
            citySetting = new BureauSetting
            {
                type = 0,
                pre = "",
                description = "",
                powers = new List<OfficerPowerType>(),
                merit = 0,
                honorary = 0,
                select_from_local = false,
                leader_select_method = LeaderSelectMethod.Default,
                require_traits = new List<string>(),
                condition = new List<string>(),
                city_type = cityType
            };
        }
        // 纯净地图：城主是旧城官职上的人(多是纯数据人，见 CityLeaders)，新设官职前先记下，改制后挂回新官职
        // (以前只挂回原版城主实体，改一次制丢一批纯数据城主)
        PersonView sitting = CityLeaders.DataMode(city) && !city.hasLeader() ? city.LeaderPerson() : default;
        OfficeObject officeObject2 = new OfficeObject();
        officeObject2.InitialOffice(citySetting);
        officeObject2.regimeType = city.kingdom.GetRegime().type;
        officeObject2.meta_object = city;
        officeObject2.is_local = true;
        if (city.hasLeader())
        {
            officeObject2.SetActor(city.leader);
        }
        else if (sitting.Exists)
        {
            officeObject2.SetPerson(sitting);
        }
        city.SetOffice(officeObject2);
    }
    public static double GetCorruptionRate(this City city)
    {
        return city.GetOrCreate().corruption_rate;
    }

    public static void SetCorruptionRate(this City city, Double value)
    {
        if (city == null) return;
        city.GetOrCreate().corruption_rate = Math.Max(0.0, Math.Min(1.0, value));
    }
    public static void SetCityType(this City c, CityType type)
    {
        // Preserve the core name while the previous type still identifies its suffix.
        if (c?.data != null) c.EnsureCityCoreName();
        c.GetOrCreate().cityType = type;
    }
    public static double GetLastTaxTime(this City k)
    {
        return k.GetOrCreate().last_tax_timestamp;
    }
    public static void RecordTaxTime(this City k)
    {
        k.GetOrCreate().last_tax_timestamp = World.world.getCurWorldTime();
    }

    public static bool IsLawScanDue(this City city, float years = 1f)
    {
        if (city == null) return false;
        double value = city.GetOrCreate().last_law_scan_ts;
        if (value < 0) return true;
        return Date.getYearsSince(value) >= years;
    }

    public static void RecordLawScan(this City city)
    {
        if (city == null) return;
        city.GetOrCreate().last_law_scan_ts = World.world.getCurWorldTime();
    }

    public static bool IsNeedToSubmitTax(this City k)
    {
        if (!k.hasKingdom()) return false;
        return Date.getYearsSince(k.GetLastTaxTime()) >= 1;
    }
    
    public static int GetMoney(this City c)
    {
        return TreasuryRules.QuoteBalance(c.GetTreasuryBalance());
    }

    public static long GetTreasuryBalance(this City c) => c.GetOrCreate().Money;

    public static CityValueSnapshot GetCityStrategicValue(this City city)
    {
        if (city == null || city.isRekt() || city.kingdom == null) return default;
        CityExtraData data = city.GetOrCreate();
        if (data.last_city_value_timestamp >= 0 && World.world != null &&
            Date.getYearsSince(data.last_city_value_timestamp) < 1)
        {
            return new CityValueSnapshot
            {
                Total = data.city_value,
                IsIsolated = data.city_value_isolated,
                DistanceToCore = data.city_value_distance_to_core
            };
        }

        Kingdom kingdom = city.kingdom;
        GetCityValueContext(kingdom, out Vector2 qualityCenter, out float coreRadius);
        Vector2 cityPosition = GetCityValuePosition(city);
        Vector2 capitalPosition = GetCityValuePosition(kingdom.capital);
        float distanceToCore = Mathf.Min(Vector2.Distance(cityPosition, capitalPosition),
            Vector2.Distance(cityPosition, qualityCenter));
        CityValueSnapshot value = CityValueRules.Evaluate(city.countUnits(), city.GetMoney(), distanceToCore,
            coreRadius, !city.IsConnectedToKingdomCapital());
        data.city_value = value.Total;
        data.city_value_distance_to_core = value.DistanceToCore;
        data.city_value_isolated = value.IsIsolated;
        data.last_city_value_timestamp = World.world?.getCurWorldTime() ?? -1L;
        return value;
    }

    public static void InvalidateCityStrategicValue(this City city)
    {
        if (city == null) return;
        city.GetOrCreate().last_city_value_timestamp = -1L;
    }

    public static void InvalidateCityValueContext(this Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return;
        kingdom.GetOrCreate().last_city_value_context_timestamp = -1L;
    }

    public static bool IsConnectedToKingdomCapital(this City city)
    {
        Kingdom kingdom = city?.kingdom;
        City capital = kingdom?.capital;
        if (city == null || capital == null || kingdom == null) return false;
        if (city == capital) return true;
        if (city.neighbours_cities == null) return false;

        var visited = new HashSet<long> { city.id };
        var queue = new Queue<City>();
        queue.Enqueue(city);
        while (queue.Count > 0)
        {
            City current = queue.Dequeue();
            if (current == capital) return true;
            if (current?.neighbours_cities == null) continue;
            foreach (City neighbour in current.neighbours_cities)
            {
                if (neighbour == null || neighbour.isRekt() || neighbour.kingdom != kingdom ||
                    !visited.Add(neighbour.id)) continue;
                queue.Enqueue(neighbour);
            }
        }
        return false;
    }

    private static void GetCityValueContext(Kingdom kingdom, out Vector2 qualityCenter, out float coreRadius)
    {
        var data = kingdom.GetOrCreate();
        if (data.last_city_value_context_timestamp >= 0 && World.world != null &&
            Date.getYearsSince(data.last_city_value_context_timestamp) < 1)
        {
            qualityCenter = data.city_value_quality_center;
            coreRadius = data.city_value_core_radius;
            return;
        }

        Vector2 total = Vector2.zero;
        float totalWeight = 0f;
        foreach (City candidate in kingdom.cities)
        {
            if (candidate == null || candidate.isRekt()) continue;
            float weight = 1f + Mathf.Sqrt(Mathf.Max(0, candidate.countUnits())) +
                           Mathf.Sqrt(Mathf.Max(0, candidate.GetMoney())) * 0.25f;
            total += GetCityValuePosition(candidate) * weight;
            totalWeight += weight;
        }
        qualityCenter = totalWeight > 0f ? total / totalWeight : GetCityValuePosition(kingdom.capital);

        float weightedDistance = 0f;
        foreach (City candidate in kingdom.cities)
        {
            if (candidate == null || candidate.isRekt()) continue;
            float weight = 1f + Mathf.Sqrt(Mathf.Max(0, candidate.countUnits())) +
                           Mathf.Sqrt(Mathf.Max(0, candidate.GetMoney())) * 0.25f;
            weightedDistance += Vector2.Distance(GetCityValuePosition(candidate), qualityCenter) * weight;
        }
        coreRadius = Mathf.Max(24f, totalWeight > 0f ? weightedDistance / totalWeight : 24f);
        data.city_value_quality_center = qualityCenter;
        data.city_value_core_radius = coreRadius;
        data.last_city_value_context_timestamp = World.world?.getCurWorldTime() ?? -1L;
    }

    private static Vector2 GetCityValuePosition(City city)
    {
        return city?.getTile()?.posV ?? Vector2.zero;
    }

    public static void AddMoney(this City c, int money)
        => AddMoney(c, money, TreasuryCategory.Other);
    public static void AddMoney(this City c, int money, TreasuryCategory category)
    {
        long change = TreasuryRules.ChangeBalance(ref c.GetOrCreate().Money, money);
        TreasurySystem.Record(c, change, category);
    }

    public static void SubMoney(this City c, int money)
        => SubMoney(c, money, TreasuryCategory.Other);
    public static void SubMoney(this City c, int money, TreasuryCategory category)
    {
        long change = TreasuryRules.ChangeBalance(ref c.GetOrCreate().Money, -(long)money);
        TreasurySystem.Record(c, change, category);
    }

    public static CityType GetCityType(this City c)
    {
        return c.GetOrCreate().cityType;
    }
    public static void SetOffice(this City c, OfficeObject off)
    {
        OfficeManager.Remove(c.GetOfficeID());
        c.GetOrCreate().office_id = off.OfficeID;
        if (off.actor_id <= 0) CityPopulationSystem.LeaderLeft(c);
    }

    public static OfficeObject GetOffice(this City c)
    {
        return OfficeManager.Offices.TryGetValue(c.GetOrCreate().office_id, out OfficeObject office) ? office : null;
    }

    public static long GetOfficeID(this City c)
    {
        return c.GetOrCreate().office_id;
    }
    public static CityExtraData GetOrCreate(this City a, bool isSave=false)
    {
        var ed = a.GetOrCreate< City, CityExtraData>(isSave);
        return ed;
    }

    public static int CountLivingPopulation(this City city)
    {
        if (city == null) return 0;
        if (city.units == null)
        {
            return CityPopulationSystem.BackgroundCount(city);
        }

        int count = 0;
        for (int i = 0; i < city.units.Count; i++)
        {
            Actor actor = city.units[i];
            if (actor == null || actor.isRekt()) continue;
            if (!actor.isAlive()) continue;
            // 载具不是人，不计人口
            if (CityPopulationSystem.IsVehicle(actor)) continue;
            count++;
        }

        // 无小人模式：没有实体单位的背景人口也是城里的居民
        return count + CityPopulationSystem.BackgroundCount(city);
    }

    public static int CountLivingWarriors(this City city)
    {
        if (city == null || city.units == null)
        {
            return 0;
        }

        int count = 0;
        for (int i = 0; i < city.units.Count; i++)
        {
            Actor actor = city.units[i];
            if (actor == null || actor.isRekt()) continue;
            if (!actor.isAlive()) continue;
            if (!actor.isWarrior()) continue;
            count++;
        }

        return count;
    }

    public static bool IsBorderCity(this City city)
    {
        return city != null && city.neighbours_kingdoms != null && city.neighbours_kingdoms.Count > 0;
    }

    public static City FindExileCity(this Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt() || kingdom.cities == null || kingdom.cities.Count <= 0)
        {
            return null;
        }

        City borderEmptyCity = null;
        City leastPopulatedCity = null;
        int leastPopulation = int.MaxValue;

        for (int i = 0; i < kingdom.cities.Count; i++)
        {
            City city = kingdom.cities[i];
            if (city == null || city.isRekt()) continue;

            int population = city.CountLivingPopulation();
            if (population <= 0 && city.IsBorderCity())
            {
                borderEmptyCity = city;
                break;
            }

            if (population < leastPopulation)
            {
                leastPopulation = population;
                leastPopulatedCity = city;
            }
        }

        if (borderEmptyCity != null)
        {
            return borderEmptyCity;
        }

        if (leastPopulatedCity != null)
        {
            return leastPopulatedCity;
        }

        return kingdom.capital;
    }

    public static void StartChoosingHeir(this City c)
    {
        c.GetOrCreate().is_choosing_heir = true;
    }

    public static bool IsChoosingHeir(this City c)
    {
        return c.GetOrCreate().is_choosing_heir;
    }

    public static void EndChoosingHeir(this City c)
    {
        c.GetOrCreate().is_choosing_heir = false;
    }
    public static PersonalClanIdentity GetPersonalIdentity(this City a)
    {
        return SpecificClanManager.getPerson(a.GetOrCreate().personalIdentityId);
    }

    public static void SetPersonalIdentity(this City a, PersonalClanIdentity personalId)
    {
        a.GetOrCreate().personalIdentityId = personalId?.id??-1L;
    }
    public static void SetLimitInput(this City c, TextInput input)
    {
        var ed = c.GetOrCreate();
        ed.limitationNumber = input;
    }

    public static TextInput GetLimitInput(this City c)
    {
        var ed = c.GetOrCreate();
        return ed.limitationNumber;
    }

    public static bool HasReachedPlayerPopLimit(this City c)
    {
        if (c == null) return true;
        var ed = c.GetOrCreate();
        if (ed == null) return true;
        // 玩家设的人口上限管的是出生和迁入，按"户"(和单位个数同一量级)比较
        int population = CityPopulationSystem.AbstractPopulationEnabled
            ? CityPopulationSystem.Households(c) : c.getPopulationPeople();
        if (population > ed.MAX_POPULATION && ed.MAX_POPULATION_LIMIT)
        {
            return true;
        }
        return false;
    }

    public static void SetLimitToggle(this City c, SimpleButton limitToggle)
    {
        var ed = c.GetOrCreate();
        ed.limitToggle = limitToggle;
    }

    public static SimpleButton GetLimitToggle(this City c)
    {
        var ed = c.GetOrCreate();
        return ed.limitToggle;
    }

    public static int GetMaxPopulation(this City c)
    {
        var ed = c.GetOrCreate();
        return ed.MAX_POPULATION;
    }
    public static void SetMaxPopulation(this City c, int value)
    {
        var ed = c.GetOrCreate();
        ed.MAX_POPULATION = value;
    }
    public static void OpenMaxPopulationLimit(this City c)
    {
        var ed = c.GetOrCreate();
        ed.MAX_POPULATION_LIMIT = true;
    }
    public static bool GetMaxPopulationLimitStats(this City c)
    {
        var ed = c.GetOrCreate();
        return ed.MAX_POPULATION_LIMIT;
    }
    public static void CloseMaxPopulationLimit(this City c)
    {
        var ed = c.GetOrCreate();
        ed.MAX_POPULATION_LIMIT = false;
    }
    public static List<long> GetExamPassPersonIDs(this City c)
    {
        if (GetOrCreate(c).exam_pass_person== null)
        {
            GetOrCreate(c).exam_pass_person = new List<long> {0};
        }
        return GetOrCreate(c).exam_pass_person;
    }
 
    public static long GetEmpireCoreID(this  City a)
    {
        return GetOrCreate(a).empire_core_id;
    }

    public static void SetEmpireCore(this City a, EmpireCore core)
    {
        GetOrCreate(a).empire_core_id = core?.id ?? -1L;
    }

    public static bool hasTitle(this City c)
    {
        if (c == null) return false;
        return c.GetTitle() != null;
    }
    
    public static void Clear()
    {
        ExtensionManager<City, CityExtraData>.Clear();
    }

    public static long GetTitleID(this City c)
    {
        if (c == null) return -1;
        return GetOrCreate(c).title_id;
    }

    public static void SetTitleID(this City c, long id)
    {
        GetOrCreate(c).title_id = id;
        TitleAffinitySystem.Touch();
    }

    public static KingdomTitle GetTitle(this City c)
    {
        var ed = GetOrCreate(c);
        if (ed == null) return null;
        // 查不到法理时只返回 null，不清掉城市记的法理编号：读档过程中法理管理器还没载入完，
        // 此时清掉会被存进存档，下次读档这座城就被移出法理。法理真正解散时由 Dissolve 统一清除
        return ed.title_id == -1L ? null : ModClass.KINGDOM_TITLE_MANAGER?.get(ed.title_id);
    }
    

    public static void SetTitle(this City c, KingdomTitle title)
    {
        var ed = GetOrCreate(c);
        ed.title_id = title.getID();
        TitleAffinitySystem.Touch();
    }

    public static void RemoveTitle(this City c)
    {
        GetOrCreate(c).title_id = -1L;
        TitleAffinitySystem.Touch();
    }

    public static string EnsureCityCoreName(this City city)
    {
        if (city?.data == null) return null;
        CityExtraData data = city.GetOrCreate();
        if (!string.IsNullOrWhiteSpace(data.core_name))
        {
            if (string.IsNullOrEmpty(data.core_name_source))
            {
                data.core_name_source = city.data.name ?? "";
                return data.core_name;
            }
            if (string.Equals(data.core_name_source, city.data.name ?? "", StringComparison.Ordinal))
                return data.core_name;
        }

        string fullName = city.data.name;
        if (string.IsNullOrEmpty(fullName)) return null;
        string[] nameParts = fullName.SplitNameParts();
        string result = null;

        string citySuffix = "";
        // The saved type belongs to the previous naming pass. Keep it for stripping
        // the old suffix when a government changes or the capital moves.
        try { citySuffix = LM.Get(city.GetCityType().ToString()); }
        catch { }
        if (nameParts.Length <= 1)
        {
            string strippedName = OverallHelperFunc.StripLocalizedTypeSuffix(fullName, citySuffix);
            if (string.Equals(strippedName, fullName.Trim(), StringComparison.Ordinal))
                strippedName = OverallHelperFunc.StripLocalizedTypeSuffix(fullName, LM.Get(city.GetCitySuffixKey()));
            if (!string.Equals(strippedName, fullName.Trim(), StringComparison.Ordinal)) result = strippedName;
        }

        try
        {
            if (result == null && ConfigData.speciesCulturePair.TryGetValue(city.getSpecies(), out var culture))
            {
                if (OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out Setting setting))
                {
                    if (nameParts.Length - 1 >= setting.City.name_pos)
                    {
                        result = nameParts[setting.City.name_pos];
                    }
                }
            }
        }
        catch
        {
            result = null;
        }
        result ??= nameParts[0];
        if (string.IsNullOrWhiteSpace(result))
        {
            return fullName;
        }

        try
        {
            if (city.hasKingdom())
            {
                string currentSuffix = LM.Get(city.GetCitySuffixKey());
                string suffixToRemove = !string.IsNullOrWhiteSpace(citySuffix) &&
                    result.Length > citySuffix.Length && result.EndsWith(citySuffix, StringComparison.Ordinal)
                    ? citySuffix : currentSuffix;
                if (!string.IsNullOrWhiteSpace(suffixToRemove) &&
                    result.Length > suffixToRemove.Length &&
                    result.EndsWith(suffixToRemove, StringComparison.Ordinal))
                {
                    result = result.Substring(0, result.Length - suffixToRemove.Length);
                }
            }
        }
        catch
        {
        }

        if (!string.IsNullOrWhiteSpace(result))
        {
            try
            {
                data.core_name = result.Trim();
                data.core_name_source = city.data.name ?? "";
            }
            catch { }
        }
        return string.IsNullOrWhiteSpace(result) ? fullName : result;
    }

    public static string GetCityName(this City city)
    {
        if (city?.data == null) return null;
        return city.EnsureCityCoreName();
    }

    public static string GetCityFullName(this City city)
    {
        if (city?.data == null) return "";
        string coreName = city.EnsureCityCoreName();
        if (string.IsNullOrWhiteSpace(coreName)) return city.data.name ?? "";
        string typeName = "";
        try { typeName = LM.Get(city.GetCitySuffixKey()); }
        catch { }
        return OverallHelperFunc.FormatCityFullName(coreName, typeName);
    }

    public static string GetCitySuffixKey(this City city)
    {
        // 华夏朝代演进：周制称邑，郡县称郡(见 DynastyNaming)
        string dynasty = EmpireCraft.Scripts.GeneralSystems.DynastyNaming.CitySuffixKey(city);
        if (dynasty != null) return dynasty;
        Kingdom kingdom = city?.kingdom;
        BureauSetting setting = EmpireCraftKingdomBehCheckKingdomType.GetCityNamingSetting(kingdom);
        if (setting != null)
        {
            string culture = setting.city_suffix_keys_by_culture?.Count > 0 ||
                             setting.capital_city_suffix_keys_by_culture?.Count > 0
                ? CultureService.GetRealmCulture(kingdom) ?? "" : "";
            if (kingdom.capital == city)
            {
                if (setting.capital_city_suffix_keys_by_culture?.TryGetValue(culture, out string capitalSuffix) == true &&
                    !string.IsNullOrWhiteSpace(capitalSuffix)) return capitalSuffix;
                if (!string.IsNullOrWhiteSpace(setting.capital_city_suffix_key)) return setting.capital_city_suffix_key;
            }
            if (setting.city_suffix_keys_by_culture?.TryGetValue(culture, out string citySuffix) == true &&
                !string.IsNullOrWhiteSpace(citySuffix)) return citySuffix;
            if (!string.IsNullOrWhiteSpace(setting.city_suffix_key)) return CultureCityKey(kingdom, setting.city_suffix_key);
            return CultureCityKey(kingdom, setting.city_type.ToString());
        }
        return CultureCityKey(kingdom, city.GetCityType().ToString());
    }

    // 文化专属称谓(阿兹特克的城不称帐……见 DynastyNaming.CultureVariant)
    private static string CultureCityKey(Kingdom kingdom, string key) =>
        EmpireCraft.Scripts.GeneralSystems.DynastyNaming.CultureVariant(kingdom, key) ?? key;

    public static void RefreshCityDisplayName(this City city)
    {
        if (city?.data == null) return;
        string coreName = city.EnsureCityCoreName();
        if (string.IsNullOrWhiteSpace(coreName)) return;
        city.data.name = OverallHelperFunc.FormatCityFullName(coreName, LM.Get(city.GetCitySuffixKey()));
        // Generated display names must not be mistaken for a new player-supplied core name.
        city.GetOrCreate().core_name_source = city.data.name;
    }

    public static string GetKingdomNames(this City city)
    {
        return GetOrCreate(city).kingdom_names;
    }
    public static void SetKingdomNames(this City city, string value)
    {
        GetOrCreate(city).id = city.getID();
        GetOrCreate(city).kingdom_names = value;
    }

    public static Empire GetEmpire(this City city)
    {
        if (city == null) return null;
        if (city.kingdom == null) return null;
        return ModClass.EMPIRE_MANAGER.get(city.kingdom.GetEmpireID());
    }
    
    public static void AddKingdomName(this City city, string kingdomName)
    {
        if (!GetOrCreate(city).kingdom_names.Contains(kingdomName))
        {
            GetOrCreate(city).kingdom_names = String.Join("\u200A", GetOrCreate(city).kingdom_names,kingdomName);
        }
    }
    public static string SelectKingdomName(this City city)
    {
        if (city == null) return "";
        var names = (GetOrCreate(city).kingdom_names ?? "")
            .SplitNameParts()
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
        return names.Count > 0 ? names.GetRandom() : "";
    }

    public static bool HasKingdomName(this City city) 
    {
        if (city == null) return false;
        return !string.IsNullOrWhiteSpace(SelectKingdomName(city));
    }

}
