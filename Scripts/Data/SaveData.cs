using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;
using static EmpireCraft.Scripts.GameClassExtensions.ActorExtension;
using static EmpireCraft.Scripts.GameClassExtensions.KingdomExtension;
using static EmpireCraft.Scripts.GameClassExtensions.CityExtension;
using static EmpireCraft.Scripts.GameClassExtensions.ClanExtension;
using static EmpireCraft.Scripts.GameClassExtensions.WarExtension;
using static EmpireCraft.Scripts.GameClassExtensions.ReligionExtension;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;

public class SaveData
{
    public List<ActorExtraData> actorsExtraData = new List<ActorExtraData>();
    public List<KingdomExtraData> kingdomExtraData = new List<KingdomExtraData>();
    public List<CityExtraData> cityExtraData = new List<CityExtraData>();
    public List<ClanExtraData> clanExtraData = new List<ClanExtraData>();
    // 时代名著挂在原版书上的扩展(见 BookExtension)
    public List<BookExtension.BookExtraData> bookExtraData = new List<BookExtension.BookExtraData>();
    public List<WarExtraData> warExtraData = new List<WarExtraData>();
    public List<ReligionExtraData> religionExtraData = new List<ReligionExtraData>();
    public List<EmpireData> empireDatas = new List<EmpireData>();
    public List<EmpireCore> empireCoreDatas = new List<EmpireCore>();
    public List<KingdomTitleData> kingdomTitleDatas = new List<KingdomTitleData>();
    public Dictionary<long, string> cultureBindings = new Dictionary<long, string>();
    public Dictionary<string, CultureInstitutionState> cultureInstitutionStates = new Dictionary<string, CultureInstitutionState>();
    public Dictionary<string, CultureTechState> cultureTechStates = new Dictionary<string, CultureTechState>();
    // 名将名臣名册(见 FamousTalentSystem)
    public TalentSaveData famousTalents = new TalentSaveData();
    public List<string> yearNameSubspecies = new List<string>();
    public Dictionary<long, List<EmpireCraftHistory>> all_history;
    // 已亡帝国名录(见 FallenEmpireRecords)
    public List<FallenEmpireRecord> fallen_empires = new List<FallenEmpireRecord>();
    public Dictionary<string, double> culture_no_empire_since = new Dictionary<string, double>();
    public Dictionary<string, List<long>> feudal_empire_lineage = new Dictionary<string, List<long>>();
    public List<long> mod_alliance_ids = new List<long>();
    // 图层城墙(纯净地图把原版城墙转成的数据，格编号 → 城墙种类，见 MapWallSystem)
    public Dictionary<int, string> map_walls = new Dictionary<int, string>();
    // 神力画的路(格编号 → 等级、路况，见 RoadPaintSystem)
    public Dictionary<int, EmpireCraft.Scripts.GeneralSystems.PaintedRoad> painted_roads =
        new Dictionary<int, EmpireCraft.Scripts.GeneralSystems.PaintedRoad>();
    // 城郊的镇村(钉在地图上，见 RuralSettlementSystem)
    public List<RuralSettlement> rural_settlements = new List<RuralSettlement>();
    // 城堡(见 CastleSystem)；头一回铺开过了没有(旧档没有，读档后铺一次)
    public List<CastleData> castles = new List<CastleData>();
    public bool castles_seeded;
    // 工厂(钉在地图上，见 FactorySystem)
    public List<FactorySite> factories = new List<FactorySite>();
    // 无人区(连片的山脉、沙漠、冻土雪原、丛林、沼泽，见 WildernessSystem)：编号、类型、名字、起名的文化、地块与各块挂的法理；
    // 下一片的编号。旧档没有，读档后按地形划
    public List<EmpireCraft.Scripts.GeneralSystems.WildRegionData> wild_regions =
        new List<EmpireCraft.Scripts.GeneralSystems.WildRegionData>();
    public int wild_next_id = 1;
    // 雨林、大泽无人区的开发度(按地块)与朝廷的开发诏令(见 WildernessDevelopmentSystem)。旧档没有，从零开发
    public EmpireCraft.Scripts.GeneralSystems.WildDevelopmentData wild_development =
        new EmpireCraft.Scripts.GeneralSystems.WildDevelopmentData();
    // 开着无人区时交给别城的城地碎块(地块、原城、接收的城；关掉设置时还回原城，见 CityFragmentSystem)。旧档没有，没交过
    public List<EmpireCraft.Scripts.GeneralSystems.CityFragmentMove> city_fragment_moves =
        new List<EmpireCraft.Scripts.GeneralSystems.CityFragmentMove>();
    // 通路之约：两国交好的年数、有过友好时期的、议定的(见 RoadTreatySystem)
    public RoadTreatyData road_treaties = new RoadTreatyData();
    // 借道：主国许借道国借道，单向，有起止(见 MilitaryAccessSystem)。旧档没有，从无约起
    public MilitaryAccessData military_access = new MilitaryAccessData();
    // 世界格局：阵营、冷战、万国公会、制裁(见 WorldOrderSystem)。旧档没有，从无到有
    public WorldOrderData world_order = new WorldOrderData();
    // 公司与证券交易所(见 CompanySystem、StockMarketSystem)。旧档没有，从无到有
    public CompanyBook companies = new CompanyBook();
    // 在办的决议(见 DecisionSystem)
    // 内帑(见 PrivyPurse)
    public List<EmpireCraft.Scripts.GeneralSystems.PrivyPurseData> privy_purse = new List<EmpireCraft.Scripts.GeneralSystems.PrivyPurseData>();
    // 交给服务器核心接手过的局的编号(见 Terminal.CoreGameId)
    public string core_game_id;
    // 手机终端扮演的皇子(见 Terminal.TerminalHost.Prince)
    public List<EmpireCraft.Scripts.Terminal.GeneralRecord> terminal_generals = new List<EmpireCraft.Scripts.Terminal.GeneralRecord>();
    public List<EmpireCraft.Scripts.Terminal.AmbitionRecord> terminal_ambitions = new List<EmpireCraft.Scripts.Terminal.AmbitionRecord>();
    public List<EmpireCraft.Scripts.Terminal.PalaceRecord> terminal_palace = new List<EmpireCraft.Scripts.Terminal.PalaceRecord>();
    public List<EmpireCraft.Scripts.Terminal.RitesRecord> terminal_rites = new List<EmpireCraft.Scripts.Terminal.RitesRecord>();
    public List<EmpireCraft.Scripts.Terminal.GentryRecord> terminal_gentry = new List<EmpireCraft.Scripts.Terminal.GentryRecord>();
    // 手机终端扮演官员的进度(见 TerminalHost.Official)；旧存档没有这一项，读出来是空表
    public List<EmpireCraft.Scripts.Terminal.OfficialRecord> terminal_official = new List<EmpireCraft.Scripts.Terminal.OfficialRecord>();
    // 手机终端的身份玩法：故事、人情、家底(见 TerminalHost.Life)；旧存档没有这一项，读出来是空表
    public List<EmpireCraft.Scripts.Terminal.LifeRecord> terminal_lives = new List<EmpireCraft.Scripts.Terminal.LifeRecord>();
    // 手机外交的来使与情面(见 TerminalHost.Envoys)；旧档没有就是空账
    public EmpireCraft.Scripts.Terminal.EnvoyLedger terminal_envoys;
    // 手机制度与科技：排队的制度、观摩与求学的人(见 ReformBook)
    public EmpireCraft.Scripts.Terminal.ReformLedger terminal_reform;
    // 宗教施政：待异教宽严、劝化的城、教门声势、辩经(见 FaithAffairs)
    public EmpireCraft.Scripts.GeneralSystems.FaithLedger faith_affairs;
    public List<EmpireCraft.Scripts.Terminal.PrinceRecord> terminal_princes = new List<EmpireCraft.Scripts.Terminal.PrinceRecord>();
    // 史官写成的史书、列传(见 ScribeArchive)；旧存档没有这一项，读出来是空表
    // 战役档案(见 WarCampaigns)；旧存档没有就是空的
    public List<CampaignWar> campaign_wars = new List<CampaignWar>();
    public List<EmpireCraft.Scripts.GeneralSystems.ScribeDraft> scribe_drafts = new List<EmpireCraft.Scripts.GeneralSystems.ScribeDraft>();
    // 交给 AI 执政的国家(见 AiRulerBook)；旧存档没有就是一国也没有
    public List<EmpireCraft.Scripts.GeneralSystems.AiRulerSeat> ai_rulers;
    // 召见问对的旧录(见 AudienceBook)；旧存档没有就是空的
    public EmpireCraft.Scripts.GeneralSystems.AudienceLedger audiences;
    // 列国账(见 RealmLedger)；旧存档没有，读档后按现状补
    public RealmLedgerData realm_ledger;
    // 编年：世界上发过的消息(见 WorldChronicle)
    public List<EmpireCraft.Scripts.GeneralSystems.ChronicleEntry> world_chronicle = new List<EmpireCraft.Scripts.GeneralSystems.ChronicleEntry>();
    // 屏幕提示只看哪几国(见 WorldFeed)；旧存档没有就是报天下
    public EmpireCraft.Scripts.GeneralSystems.WorldFeedData world_feed;
    // 西方的商盟、佣兵、闭城自立的市(见 Merchants)；旧存档没有就是空的
    public MerchantWorld merchants;
    // 各文明的种姓册(见 CasteSystem)
    public CasteWorld castes;
    // 维京出海(见 VikingSystem)、修道院与大学(见 AbbeySystem，头一回铺开过了没有)
    public VikingWorld vikings;
    // 游牧转场(见 NomadCampSystem)
    public NomadCampWorld nomad_camps;
    // 蛮族迁徙与同盟军(见 WandererSystem)
    public WandererWorld wanderers;
    // 没有地盘的流军(见 StrayArmies)
    public StrayWorld strays;
    // 异端与宗教裁判(见 HeresySystem)
    public HeresyWorld heresies;
    public RenaissanceWorld renaissance;
    public List<AbbeyData> abbeys = new List<AbbeyData>();
    public bool abbeys_seeded;
    // 列强均势(见 PowerBalance)
    public PowerBalanceData powers;
    public List<EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionCase> decisions = new List<EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionCase>();
    // 本模组的世界法则(法则 id → 开关)：法则本身是跨存档的玩家选项，这里随存档记一份，读档时还原
    // (见 EmpireCraftWorldLawLibrary.Capture/Apply)。旧档没有，各法则按 default_state
    public Dictionary<string, bool> empirecraft_world_laws = new Dictionary<string, bool>();
    public bool switch_real_num = false;
    public bool switch_simple_nameplate = false;
    // 2026-12-15 起不用：帝国图层的「显示同盟」开关撤了(同盟在邦交图层看)，留着只为读旧档
    public bool switch_empire_show_alliance = false;
    public List<SpecificClan> specificClans = new List<SpecificClan>();
    // 人物表(见 People)：朝堂人物、虚拟族人、有身份的故人。旧档没有，读档后从实体与族谱补建
    public List<Person> people = new List<Person>();
    public Dictionary<long, OfficeObject>  officeObjects = new Dictionary<long, OfficeObject>();
    public int mod_version = 0;
    // 世界地图一块区块合多少公里(见 WorldMapScale；不是世界地图为 0)
    public float world_map_zone_km = 0f;
    // 世界地图的范围、大小、时代、开局年份与无人区的史实归属(见 WorldMapWilderness；不是世界地图为 null)
    public EmpireCraft.Scripts.GeneralSystems.WorldMap.WorldMapWildSave world_map_wild;
    // 自定剧本的剧情事件与剧本里的国、城、地区对上的编号、触发过的(见 ScenarioEventSystem；没有剧情事件为 null)
    public EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSave world_map_events;
    // 丝绸之路沿途各站对上的城(见 SilkRoadSystem；没有丝路为 null)
    public List<EmpireCraft.Scripts.GeneralSystems.WorldMap.SilkRouteSave> world_map_silk;
    // 剧本这一时代的长城(格坐标折线 [x0, y0, x1, y1, …])，行政区以它为界(见 FrontierWalls；没有长城为 null)
    public List<float[]> world_map_walls;
    // 剧本世界的日历，科技按年代封顶(见 TechCalendarRules；不是剧本开局的世界、旧档为 null)
    public EmpireCraft.Scripts.GeneralSystems.TechCalendarSave world_map_tech_calendar;
    // 时代锁定：科技至多到这一档时代，0 不锁(见 TechnologySystem.EraLock)
    public int era_lock_tier;
    // 纯净地图下旧版留下的朝堂实体已按 7.6 口径并回(见 CourtBodies)：有这个标记的档读档时不再转换、不再备份；旧档为假
    public bool court_bodies_converted;
    // 纯净地图下为办事落成的人的租约(单位编号 → 落成时刻，见 CourtBodies.Lease)；没有为 null
    public Dictionary<long, double> court_leases;
}
