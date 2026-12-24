using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

public sealed class TradeDeliverySnapshot
{
    public City city;
    public long destination_city_id;
    public bool foreign_kingdom;
    public int gold_before;
    public double trade_timestamp;
}

public sealed class ConstitutionalEconomyView
{
    public int culture_years;
    public int merchant_households;
    public int total_households;
    public int merchant_cities;
    public int voyages;
    public int foreign_voyages;
    public int delivered_gold;
    public int budding_years;
    public bool budding;
    public bool constitutional;
    public bool reforming;
    public bool reform_stalled;
    public float reform_progress;
    public int reform_stage;
    public float parliamentary_support;
    public string blocker = "";
    public string missing_institutions = "";
    // 立宪还缺的科技(科技名，顿号隔开)
    public string missing_techs = "";
}

// 资本主义萌芽与君主立宪。
//
// 本系统不认识任何具体的文明、科技线、节点或政体：
//   · 立宪需要的制度基础 = constitution.required_features（可按线覆盖），由节点 features 提供；
//   · 是否君主制 = 政体 SystemConfig.json 的 is_monarchy；
//   · 派系对立宪的态度、各项门槛 = Settings.json 的 constitution。
public static class ConstitutionalEconomySystem
{
    private static ConstitutionConfig Config => InstitutionDefinitionRegistry.Global.constitution;

    private static ConstitutionalEconomyState Ensure(Empire empire)
    {
        if (empire?.data == null) return null;
        empire.data.constitutional_economy ??= new ConstitutionalEconomyState();
        ConstitutionalEconomyState state = empire.data.constitutional_economy;
        state.recent_trade ??= new List<CompletedTradeVoyage>();
        state.stable_culture ??= "";
        return state;
    }

    private static string GetLine(Empire empire) =>
        InstitutionSystem.GetCultureLine(InstitutionSystem.GetPrimaryCulture(empire));

    private static bool IsMonarchy(Empire empire) =>
        RegimeManager.IsMonarchy(empire?.CoreKingdom?.GetRegime()?.type);

    private static void Record(Empire empire, string key)
    {
        empire.RecordHistory(directContent: LM.Get(key),
            actorId: empire.EmperorPerson.Id, kingdomId: empire.CoreKingdom.id);
    }

    #region 海贸记录

    public static void RecordArrival(Actor boat)
    {
        if (boat == null || boat.isRekt() || boat.asset?.is_boat != true || World.world == null) return;
        City origin = boat.getHomeBuilding()?.city;
        City destination = boat.beh_building_target?.city;
        if (origin == null || destination == null || origin == destination ||
            origin.isRekt() || destination.isRekt()) return;
        ActorExtension.ActorExtraData data = boat.GetOrCreate();
        data.pending_trade_origin_city_id = origin.id;
        data.pending_trade_destination_city_id = destination.id;
        data.pending_trade_timestamp = World.world.getCurWorldTime();
        data.pending_trade_foreign_kingdom = origin.kingdom != destination.kingdom;
    }

    public static TradeDeliverySnapshot BeforeUnload(Actor boat)
    {
        if (boat?.asset?.is_boat != true || World.world == null) return null;
        ActorExtension.ActorExtraData data = boat.GetOrCreate();
        if (data.pending_trade_origin_city_id < 0 || data.pending_trade_timestamp < 0) return null;
        City home = boat.getHomeBuilding()?.city;
        if (home == null || home.isRekt() || home.id != data.pending_trade_origin_city_id ||
            boat.city != home) return null;
        return new TradeDeliverySnapshot
        {
            city = home,
            destination_city_id = data.pending_trade_destination_city_id,
            foreign_kingdom = data.pending_trade_foreign_kingdom,
            gold_before = home.getResourcesAmount("gold"),
            trade_timestamp = data.pending_trade_timestamp
        };
    }

    public static void AfterUnload(Actor boat, TradeDeliverySnapshot delivery)
    {
        if (boat == null || delivery?.city == null || World.world == null) return;
        ActorExtension.ActorExtraData data = boat.GetOrCreate();
        if (data.pending_trade_origin_city_id != delivery.city.id ||
            data.pending_trade_destination_city_id != delivery.destination_city_id ||
            data.pending_trade_timestamp != delivery.trade_timestamp) return;
        ClearPendingTrade(data);
        if (boat.kingdom != delivery.city.kingdom) return;
        int gold = Math.Min(Config.max_gold_per_voyage,
            Math.Max(0, delivery.city.getResourcesAmount("gold") - delivery.gold_before));
        if (gold <= 0) return;
        Empire empire = delivery.city.kingdom?.GetEmpire();
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || empire.IsArchived() || empire.isRekt()) return;
        state.recent_trade.Add(new CompletedTradeVoyage
        {
            timestamp = World.world.getCurWorldTime(),
            origin_city_id = delivery.city.id,
            destination_city_id = delivery.destination_city_id,
            foreign_kingdom = delivery.foreign_kingdom,
            delivered_gold = gold
        });
        PruneTrade(state);
    }

    // 船队账的商船回港卸货(纯净地图，见 BoatLedger)：同原版商船回港时记的那笔(见 AfterUnload)
    public static void RecordVoyage(City origin, City destination, bool foreign, int gold)
    {
        if (origin == null || destination == null || origin == destination || World.world == null || gold <= 0 ||
            origin.isRekt() || destination.isRekt()) return;
        Empire empire = origin.kingdom?.GetEmpire();
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || empire.IsArchived() || empire.isRekt()) return;
        state.recent_trade.Add(new CompletedTradeVoyage
        {
            timestamp = World.world.getCurWorldTime(),
            origin_city_id = origin.id,
            destination_city_id = destination.id,
            foreign_kingdom = foreign,
            delivered_gold = Math.Min(Config.max_gold_per_voyage, gold)
        });
        PruneTrade(state);
    }

    // 市场交换(无小人模式，见 MarketSystem)：记作一次商队往来，城市就业的"近期航运"、资本主义萌芽都会计入
    public static void RecordTrade(City origin, City destination, bool foreign, int gold)
    {
        if (origin == null || destination == null || World.world == null || gold <= 0) return;
        Empire empire = destination.kingdom?.GetEmpire() ?? origin.kingdom?.GetEmpire();
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || empire.IsArchived() || empire.isRekt()) return;
        double now = World.world.getCurWorldTime();
        // 同一对城市一个月只记一次
        foreach (CompletedTradeVoyage voyage in state.recent_trade)
            if (voyage.origin_city_id == origin.id && voyage.destination_city_id == destination.id &&
                Date.getMonthsSince(voyage.timestamp) < 1)
            {
                voyage.delivered_gold = Math.Min(Config.max_gold_per_voyage, voyage.delivered_gold + gold);
                return;
            }
        state.recent_trade.Add(new CompletedTradeVoyage
        {
            timestamp = now,
            origin_city_id = origin.id,
            destination_city_id = destination.id,
            foreign_kingdom = foreign,
            delivered_gold = Math.Min(Config.max_gold_per_voyage, gold)
        });
        PruneTrade(state);
    }

    private static void ClearPendingTrade(ActorExtension.ActorExtraData data)
    {
        data.pending_trade_origin_city_id = -1L;
        data.pending_trade_destination_city_id = -1L;
        data.pending_trade_timestamp = -1d;
        data.pending_trade_foreign_kingdom = false;
    }

    private static bool IsRecent(CompletedTradeVoyage voyage) =>
        voyage != null && voyage.timestamp >= 0 && Date.getYearsSince(voyage.timestamp) < Config.trade_window_years;

    private static void PruneTrade(ConstitutionalEconomyState state)
    {
        state.recent_trade.RemoveAll(voyage => !IsRecent(voyage));
    }

    #endregion

    // 一年约 60 秒世界时间(见 GoodsLedger.YearSeconds)
    private const double FirstYearSpreadSeconds = 60d;

    #region 年度更新（唯一会改动状态的入口）

    public static void Update(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() || World.world == null ||
            empire.CoreKingdom == null || empire.CoreKingdom.isRekt()) return;
        ConstitutionalEconomyState state = Ensure(empire);
        SyncCulture(empire, state);
        SyncRegime(empire, state);
        // 玩家随时可能在政体窗口切换国家制度：共和标记跟着实际政体走
        RepublicSystem.SyncWithRegime(empire);
        // 以前这里把"本文化废君以后才立的君主国"强改共和(RepublicSystem.TryModernizeLateMonarchy)；近代化改按国家各自走以后不再强改，
        // 君主国照本国的废君压力、退位、革命走(见 StateModernization)
        // 旧存档清理：已废除君主制的国家名下还挂着朝贡国(共和国不再接收新朝贡国，所以只会出现在旧存档里)
        if (RepublicSystem.IsRepublic(empire) && empire.taken_Kingdoms?.Count > 0)
            TributaryAbolitionService.OnMonarchyAbolished(empire);
        RepublicSystem.UpdateTransition(empire);
        RepublicSystem.EnsureIdeologyBureau(empire);
        RepublicSystem.EnsureHeadOfState(empire);
        // 现代国家的宪法：颁布/废止随国体与共和过渡阶段即时变化，条款同步每年一次
        ConstitutionSystem.Update(empire, state);
        // 分封制或时代未到的君主国：立宪作废(外力强加或上帝直接确立的除外)
        RevokeUnfitConstitution(empire, state);
        AdoptCultureConstitution(empire, state);
        // 开放党禁后：派系改组为政党、政党的年度分合(见 PartySystem)。不依赖议会，先于议会更新
        PartySystem.Update(empire, state);
        // 议会召开/改选/补选/解散。每次更新都检查，议会阶段一到立即召开，不必等年度结算
        ParliamentSystem.Update(empire);
        // 地方政治：省级政治倾向与地方选举(每年一次)
        ProvincialPoliticsSystem.Update(empire);
        // 党禁开关与选举制度(按帝国动态调整)；军阀时期(含帝国核心国号)
        PartyBanSystem.Update(empire);
        // 周制：春秋战国(每月结算一次，见 ZhouEraSystem)
        ZhouEraSystem.Update(empire);
        WarlordEraSystem.UpdateWorld();
        // 同名相争：新冒出同一帝国法理名、天下之名的当月改正(见 RealmNamingSystem.Contest)
        RealmNamingSystem.Monthly(empire);
        NationalSentimentSystem.UpdateWorld();
        // 土崩瓦解：各省响应(自带月度计时)
        ProvincialCollapseSystem.Monthly(empire);
        // 瓦解收束时帝国可能就此灭亡(见 ProvincialCollapseSystem.TryFall)
        if (empire.IsArchived()) return;
        // 新国家的年度结算错开一年里的随机时点：现代一下子建政的一大批国家不再挤在同一时刻结算(以前一到年底就卡)
        if (state.last_economy_update < 0)
            state.last_economy_update = World.world.getCurWorldTime() - UnityEngine.Random.value * FirstYearSpreadSeconds;
        if (Date.getYearsSince(state.last_economy_update) < 1) return;
        state.last_economy_update = World.world.getCurWorldTime();
        BeginYear(empire);
    }

    // 年结：照这个先后一项一项做。以前一个帝国到期那一帧全做完(性能日志"帝国·立宪与经济"峰值三百多毫秒、常见四五十)，
    // 现在排进队里分帧做(见 TickYears)，中途帝国亡了就不再往下做
    private static readonly (string label, Action<Empire, ConstitutionalEconomyState> run)[] YearSteps =
    {
        ("帝国·年结·PruneTrade", (empire, state) => PruneTrade(state)),
        // 与别的帝国同色(分裂/延续出来的帝国沿用了原色)时换色；旧存档也在这里修正
        ("帝国·年结·EmpireManager·EnsureDistinctColor", (empire, state) => EmpireManager.EnsureDistinctColor(empire)),
        // 央行利率、币制、通胀、信用、银行挤兑：先于景气(利率给景气加热降温，见 MonetarySystem)
        ("帝国·年结·Monetary", (empire, state) => MonetarySystem.Yearly(empire, state)),
        // WarBox 罢工：怨气、正统(所有国家)，并为民意计算统计罢工占比
        ("帝国·年结·PublicOpinion·ApplyStrikeEffects", (empire, state) => PublicOpinionSystem.ApplyStrikeEffects(empire, state)),
        // 市场机制：经济制度与产业归属对齐、战时统制起止、计划经济配给；先于景气(统制的不随行情，见 MarketRegimeSystem)
        ("帝国·年结·MarketRegime", (empire, state) => MarketRegimeSystem.Yearly(empire, state)),
        // 市面兴衰(景气、崩盘、萧条与对策)与工会工潮：先于苛政、革命形势、民意(见 EconomicCycleSystem、LabourSystem)
        ("帝国·年结·EconomicCycle", (empire, state) => EconomicCycleSystem.Update(empire, state)),
        ("帝国·年结·Labour", (empire, state) => LabourSystem.Update(empire, state)),
        // 贫富差距、资本家两派的角力(见 WealthGapSystem)
        ("帝国·年结·WealthGap", (empire, state) => WealthGapSystem.Yearly(empire, state)),
        // 度支按国库调税：连年亏空加赋一档、府库充盈而苛政重减赋一档(见 FiscalAdjustment)
        ("帝国·年结·FiscalAdjustment", (empire, state) => FiscalAdjustment.Yearly(empire)),
        // 受制裁的国库损失与民怨(见 SanctionEffects)
        ("帝国·年结·Sanctions", (empire, state) => SanctionEffects.Yearly(empire)),
        // 苛政：前现代官逼民反，现代街头抗争逐级升级(先于民意结算，抗争推高异见)
        ("帝国·年结·HarshRule", (empire, state) => HarshRuleSystem.Update(empire)),
        // 厌战、复员与抚恤、战债、重建：先于革命形势与民意(见 PostwarSystem)
        ("帝国·年结·Postwar", (empire, state) => PostwarSystem.Yearly(empire, state)),
        // 体制老化：共和国、立宪君主国的周期，满额后走革命、军队夺权、各省自立(先于革命形势，见 RegimeAgeingSystem)
        ("帝国·年结·RegimeAgeing", (empire, state) => RegimeAgeingSystem.Yearly(empire, state)),
        // 革命形势：矛盾积累、组织成长、当局应对、引爆与起事、革命之后(先于民意结算，见 RevolutionSystem)
        ("帝国·年结·Revolution", (empire, state) => RevolutionSystem.Update(empire, state)),
        ("帝国·年结·PublicOpinion", (empire, state) => PublicOpinionSystem.Update(empire, state)),
        // 国民教育：按宪法国体(立国理念)在国内扩散理念
        ("帝国·年结·IdeologyDynamics", (empire, state) => IdeologyDynamicsSystem.Update(empire, state)),
        // 时局牵动民心、立国理念跟着执政的改
        ("帝国·年结·IdeologyMood", (empire, state) => IdeologyMoodSystem.Yearly(empire, state)),
        ("帝国·年结·FoundingIdeology", (empire, state) => FoundingIdeologySystem.Yearly(empire, state)),
        ("帝国·年结·Restoration", (empire, state) => RestorationSystem.Update(empire, state)),
        ("帝国·年结·IdeologyEducation", (empire, state) => IdeologyEducationSystem.Update(empire)),
        ("帝国·年结·SpeechFreedom", (empire, state) => SpeechFreedomSystem.Update(empire)),
        // 记一笔今年的民心(总览「理念」页的十年漂移，见 IdeologyClimate)
        ("帝国·年结·IdeologyClimate", (empire, state) => IdeologyClimate.Record(empire, state)),
        ("帝国·年结·Republic·UpdateAbolitionPressure", (empire, state) => RepublicSystem.UpdateAbolitionPressure(empire)),
        ("帝国·年结·Republic·TryMandateCollapseCoalition", (empire, state) => RepublicSystem.TryMandateCollapseCoalition(empire)),
        ("帝国·年结·RebellionSnowball", (empire, state) => RebellionSnowballSystem.Update(empire)),
        // 内忧深重时一省首义；武官势大、正统低落时兵变
        ("帝国·年结·ProvincialCollapse", (empire, state) => ProvincialCollapseSystem.Yearly(empire)),
        ("帝国·年结·MilitaryCoup", (empire, state) => MilitaryCoupSystem.Yearly(empire)),
        // 共和国的兵变与军管(见 JuntaSystem)；革命国家输出革命(见 RevolutionExportSystem)
        ("帝国·年结·Junta", (empire, state) => JuntaSystem.Yearly(empire)),
        ("帝国·年结·RevolutionExport", (empire, state) => RevolutionExportSystem.Yearly(empire)),
        // 西方：教权、加冕、叙任权、什一税
        ("帝国·年结·Papacy", (empire, state) => PapacySystem.Yearly(empire)),
        // 天下之名：同号方位、普世之名、唯一合法政府国号、多京与直隶(见 RealmNamingSystem)
        ("帝国·年结·RealmNaming", (empire, state) => RealmNamingSystem.Yearly(empire)),
        // 伪法理转正：正统帝国已亡而据有正规核心过半
        ("帝国·年结·ImperialLegitimacyChallenge·TryLegitimizeFalseCore", (empire, state) => ImperialLegitimacyChallengeService.TryLegitimizeFalseCore(empire)),
        // 派系失衡：一派独大按其极端方向引发乱局(先于朝政积弊，见 FactionBalanceSystem)
        ("帝国·年结·FactionBalance", (empire, state) => FactionBalanceSystem.Yearly(empire)),
        // 幕府：天皇起兵倒幕、公家新政、南北朝分立与合一、战国(按三派占比，见 ShogunateDramaSystem)
        ("帝国·年结·ShogunateDrama", (empire, state) => ShogunateDramaSystem.Yearly(empire)),
        // 科举：恩科错过、舞弊案久拖不办(见 KejuSystem)
        ("帝国·年结·Keju", (empire, state) => KejuSystem.Yearly(empire)),
        // 朝政积弊滋生与后果
        ("帝国·年结·Malady", (empire, state) => MaladySystem.Yearly(empire)),
        // 末年诸事(见 LateDynasty)：宗禄、钱法、河工、戍卒哗变、谶语、遗民复国
        ("帝国·年结·RoyalStipend", (empire, state) => RoyalStipend.Yearly(empire)),
        ("帝国·年结·Coinage", (empire, state) => CoinageSystem.Yearly(empire)),
        ("帝国·年结·Dike", (empire, state) => DikeSystem.Yearly(empire)),
        ("帝国·年结·GarrisonMutiny", (empire, state) => GarrisonMutiny.Yearly(empire)),
        ("帝国·年结·Prophecy", (empire, state) => ProphecySystem.Yearly(empire)),
        ("帝国·年结·Pretender", (empire, state) => PretenderSystem.Yearly(empire)),
        // 受抚各镇的抚饷与复叛、律令制帝国的地方募兵与督抚坐大(见 Pacification、ProvincialLevy)
        ("帝国·年结·Pacification", (empire, state) => Pacification.Yearly(empire)),
        ("帝国·年结·CourtLevy", (empire, state) => ProvincialLevy.Court.Update(empire)),
        // 私盐、海寇起事、灾异之后的罪己与策免(见 SaltSmuggling、PirateSystem、PenanceSystem)
        ("帝国·年结·SaltSmuggling", (empire, state) => SaltSmuggling.Yearly(empire)),
        ("帝国·年结·Pirate", (empire, state) => PirateSystem.Yearly(empire)),
        ("帝国·年结·Penance", (empire, state) => PenanceSystem.Yearly(empire)),
        // 荒淫之君的宫廷开支；诛外戚
        ("帝国·年结·RulerQuality", (empire, state) => RulerQualitySystem.Yearly(empire)),
        ("帝国·年结·ConsortKin", (empire, state) => ConsortKinSystem.Yearly(empire)),
        // 禁军宫廷政变；后宫争储
        ("帝国·年结·PalaceArmy", (empire, state) => PalaceArmySystem.Yearly(empire)),
        ("帝国·年结·HaremSuccession", (empire, state) => HaremSuccessionSystem.Yearly(empire)),
        // 神圣罗马式选帝制：选立储君
        ("帝国·年结·HolyRoman", (empire, state) => HolyRomanSystem.Yearly(empire)),
        // 旧档修补：自治成员、军府税级为"无"(收不上税)的改回"低"；自由城市、主教领被误给的开战权收回
        ("帝国·年结·Treasury·RepairExemptTaxLevels", (empire, state) => TreasurySystem.RepairExemptTaxLevels(empire)),
        ("帝国·年结·CityState·RepairEstateAutonomy", (empire, state) => CityStateService.RepairEstateAutonomy(empire)),
        ("帝国·年结·EmpireBankruptcy", (empire, state) => EmpireBankruptcySystem.Update(empire, state)),
        ("帝国·年结·ModernTitleCentralization", (empire, state) => ModernTitleCentralization.Update(empire)),
        // 近代国家成员的自主度：直辖、地方实力派、割据，离开(见 ModernAutonomySystem)
        ("帝国·年结·ModernAutonomy", (empire, state) => ModernAutonomySystem.Yearly(empire)),
        ("帝国·年结·UpdateBudding", (empire, state) => UpdateBudding(empire, state)),
        ("帝国·年结·UpdateWelfare", (empire, state) => UpdateWelfare(empire, state)),
        ("帝国·年结·ClaimPolicy", (empire, state) => ClaimPolicySystem.UpdateYear(empire, state)),
        // 国民教育拨款；财阀与政治世家(见 ModernPolicySystem、ConglomerateSystem)
        ("帝国·年结·ModernPolicy", (empire, state) => ModernPolicySystem.UpdateYear(empire, state)),
        // 国家预算：军备、民生、实业三份，五年计划(见 NationalBudgetSystem)
        ("帝国·年结·NationalBudget", (empire, state) => NationalBudgetSystem.Yearly(empire, state)),
        // 公司的账、行业里的并购与哄抬、外资、股市(见 CompanySystem、StockMarketSystem)，先于财阀
        ("帝国·年结·Company", (empire, state) => CompanySystem.Update(empire, state)),
        ("帝国·年结·Conglomerate", (empire, state) => ConglomerateSystem.Update(empire, state)),
        ("帝国·年结·立宪", (empire, state) => AdvanceConstitution(empire, state)),
        // 政制沿革、国号跟结构(见 GovernmentForm)
        ("帝国·年结·GovernmentForm", (empire, state) => GovernmentForm.Yearly(empire))
    };

    // 每帧做 3 毫秒；排着的帝国多了放宽
    private static readonly EmpireStepQueue YearQueue = new("帝国·年结",
        YearSteps.Select(step => (step.label, (Action<Empire>)(empire => step.run(empire, Ensure(empire))))).ToArray(), 3d, 6d, 12);

    public static void ResetWorldState() => YearQueue.Clear();

    private static void BeginYear(Empire empire) => YearQueue.Begin(empire);

    // 每帧由战略调度调一次(见 EmpireStepQueue)
    public static void TickYears() => YearQueue.Tick();

    // 立宪改革推进、议会僵局、君主国自行发起立宪
    private static void AdvanceConstitution(Empire empire, ConstitutionalEconomyState state)
    {
        if (state.constitutional_reform_active) AdvanceReform(empire, state);
        if (state.constitutional_monarchy && GetParliamentarySupport(empire) < Config.support_threshold &&
            (state.last_deadlock_notice < 0 ||
             Date.getYearsSince(state.last_deadlock_notice) >= Config.deadlock_notice_years))
        {
            state.last_deadlock_notice = World.world.getCurWorldTime();
            Record(empire, "constitution_deadlock_history");
        }
        if (!state.constitutional_reform_active && !state.constitutional_monarchy &&
            InstitutionDefinitionRegistry.Global.ai_enabled &&
            (state.last_ai_constitution_attempt < 0 ||
             Date.getYearsSince(state.last_ai_constitution_attempt) >= Config.ai_attempt_interval_years))
        {
            state.last_ai_constitution_attempt = World.world.getCurWorldTime();
            // 示范效应与工业化都算进立宪的声势(见 ReformSupport)
            if (ReformSupport(empire) >= Config.ai_start_support)
                StartReform(empire);
        }
    }

    public static int GetWelfareAnnualCost(Empire empire, int level) =>
        empire?.CoreKingdom == null || level <= 0 ? 0 :
        Math.Max(5, (CityPopulationSystem.AbstractPopulationEnabled
            ? CityPopulationSystem.FiscalHouseholds(empire) : empire.CountPopulation()) / 100) * level;

    private static void UpdateWelfare(Empire empire, ConstitutionalEconomyState state)
    {
        int cost = GetWelfareAnnualCost(empire, state.welfare_level);
        // 萧条里当局紧缩：福利停发(见 EconomicCycleSystem)
        state.welfare_funded = cost > 0 && empire.CoreKingdom.GetMoney() >= cost && !EconomicCycleSystem.WelfareSuspended(empire);
        if (state.welfare_funded) empire.CoreKingdom.SubMoney(cost, TreasuryCategory.Welfare);
    }

    private static void UpdateBudding(Empire empire, ConstitutionalEconomyState state)
    {
        ConstitutionConfig config = Config;
        CountHouseholds(empire, out int households, out int merchants, out int merchantCities);
        bool viable = merchants >= config.minimum_merchant_households && households > 0 &&
                      // 留一点余量，避免 0.05f 这类比例的浮点误差把恰好达标的情况判成不达标
                      merchants + 0.001f >= households * config.minimum_merchant_ratio &&
                      (state.recent_trade.Count > 0 ||
                       merchants >= config.no_trade_merchant_households &&
                       merchantCities >= config.no_trade_merchant_cities) &&
                     // 资本主义萌芽也要有技术基础(科技树里配置，默认是印刷术)
                     TechnologySystem.CanCapitalistBud(InstitutionSystem.GetPrimaryCulture(empire));
        if (viable)
        {
            state.capitalist_decline_since = -1d;
            if (state.capitalist_candidate_since < 0)
                state.capitalist_candidate_since = World.world.getCurWorldTime();
            if (!state.capitalist_budding &&
                Date.getYearsSince(state.capitalist_candidate_since) >= config.budding_years)
            {
                state.capitalist_budding = true;
                Record(empire, "constitution_budding_history");
            }
        }
        else
        {
            state.capitalist_candidate_since = -1d;
            if (state.capitalist_budding_forced)
            {
                state.capitalist_decline_since = -1d;
                return;
            }
            if (state.capitalist_decline_since < 0)
                state.capitalist_decline_since = World.world.getCurWorldTime();
            if (Date.getYearsSince(state.capitalist_decline_since) >= config.budding_decline_years)
                state.capitalist_budding = false;
        }
    }

    // 主体文化变更（同化、归化、换朝）时由 CultureService 调用。走与年度同步相同的逻辑，
    // 所以进行中的立宪改革会被正确中止——而不是只把稳定计时器清零、让改革在新文化下继续。
    public static void ResetCultureStability(Empire empire)
    {
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || World.world == null || empire.CoreKingdom == null) return;
        SyncCulture(empire, state);
    }

    private static void SyncCulture(Empire empire, ConstitutionalEconomyState state)
    {
        string culture = CultureService.GetRealmCulture(empire.CoreKingdom);
        if (!CultureService.IsValidCulture(culture)) return;
        if (string.Equals(state.stable_culture, culture, StringComparison.Ordinal) &&
            state.stable_culture_since >= 0) return;
        // 第一次记录（新帝国/旧存档）不算"文化变更"
        bool changed = state.stable_culture_since >= 0;
        state.stable_culture = culture;
        state.stable_culture_since = World.world.getCurWorldTime();
        if (!changed || !state.constitutional_reform_active) return;
        CancelReform(state);
        // 议会随制宪一起中止；原内阁由内阁 AI 按原政体重新组建
        ParliamentSystem.Update(empire);
        Record(empire, "constitution_culture_changed_history");
    }

    private static void SyncRegime(Empire empire, ConstitutionalEconomyState state)
    {
        if (empire.CoreKingdom.GetRegime() == null || IsMonarchy(empire)) return;
        CancelReform(state);
        if (!state.constitutional_monarchy) return;
        state.constitutional_monarchy = false;
        Record(empire, "constitution_ended_history");
    }

    // 本文化是否已有国家立宪(首开的记在文化上)：同文化别国立宪的示范(见 StateModernization)，不再代办
    public static bool IsCultureConstitutional(Empire empire) =>
        empire != null && InstitutionSystem.GetOrCreateCultureState(InstitutionSystem.GetPrimaryCulture(empire))
            ?.constitutional_monarchy == true;

    public static CultureInstitutionState GetCultureConstitution(Empire empire) =>
        empire == null ? null : InstitutionSystem.GetOrCreateCultureState(InstitutionSystem.GetPrimaryCulture(empire));

    // 以前本文化已立宪时，同文化的君主国直接随之立宪(进行中的制宪就此结束)；近代化改按国家各自走以后(用户 2026-11-10
    // "全文明一同现代化的设定")，先立宪的只作示范(见 StateModernization.ConstitutionSupportBonus)，这里只给旧档补记本文化首开
    private static void AdoptCultureConstitution(Empire empire, ConstitutionalEconomyState state)
    {
        if (state.constitutional_monarchy && IsMonarchy(empire) && !IsCultureConstitutional(empire))
            MarkCultureConstitutional(empire);
    }

    private static void MarkCultureConstitutional(Empire empire)
    {
        CultureInstitutionState culture = GetCultureConstitution(empire);
        if (culture == null || culture.constitutional_monarchy) return;
        culture.constitutional_monarchy = true;
        culture.constitutional_monarchy_timestamp = World.world.getCurWorldTime();
        culture.constitutional_monarchy_pioneer_empire_id = empire.getID();
        culture.constitutional_monarchy_pioneer_name = empire.GetEmpireName();
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(
            string.Format(LM.Get("constitution_culture_established_log"), empire.GetEmpireName(),
                InstitutionSystem.GetPrimaryCulture(empire).GetCultureTranslate()), empire.CoreKingdom);
    }

    // 立宪须到火药时代，且不行分封制(诸侯各自为政，君权分在列国，无从由一部宪法统一限制)；
    // 同文化别国已立宪也一样：不够格的不随之立宪，已经立了的作废。
    // 例外：战败后被战胜国强行改造(见 ImposeModernization)，或上帝模式直接确立。
    public const int ConstitutionEraTier = 6;

    public static bool IsForcedModernized(Empire empire) => Ensure(empire)?.forced_modernization == true;

    public static string ForcedByCulture(Empire empire) => Ensure(empire)?.forced_by_culture ?? "";

    // 立宪的时代门槛：不够格返回原因(本地化键)，够格返回 null
    public static string EraBlocker(Empire empire)
    {
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || empire.CoreKingdom == null || state.forced_modernization || state.constitution_gate_exempt)
            return null;
        if (empire.CoreKingdom.GetRegime()?.type == RegimeType.ZhouFeudalism) return "constitution_requires_centralization";
        if (TechnologySystem.GetEraTier(InstitutionSystem.GetPrimaryCulture(empire)) < ConstitutionEraTier)
            return "constitution_requires_era";
        return null;
    }

    private static void RevokeUnfitConstitution(Empire empire, ConstitutionalEconomyState state)
    {
        string blocker = EraBlocker(empire);
        if (blocker == null || !IsMonarchy(empire)) return;
        CancelReform(state);
        if (!state.constitutional_monarchy) return;
        state.constitutional_monarchy = false;
        Record(empire, blocker == "constitution_requires_centralization"
            ? "constitution_revoked_feudal_history" : "constitution_revoked_era_history");
    }

    // 一党君主国的君主在革命压力下妥协、和平开放党禁时随之确立君主立宪(保王朝，见 PartyBanSystem.UpdateReopenPressure)。
    // 用户 2026-11-10：这是"君主妥协"自主路的立宪环节；受分封制与时代门槛限制(与随文化立宪一致)，
    // 不够格则只开放党禁、暂不立宪。
    public static bool ConcedeConstitutionalMonarchy(Empire empire)
    {
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || World.world == null || empire?.CoreKingdom == null ||
            state.constitutional_monarchy || !IsMonarchy(empire) ||
            !InstitutionDefinitionRegistry.IsConstitutionEnabled(GetLine(empire)) || EraBlocker(empire) != null ||
            TechnologySystem.EraLockBlocksModern) return false;
        CancelReform(state);
        state.constitutional_monarchy = true;
        MarkCultureConstitutional(empire);
        Record(empire, "constitution_monarch_concession_history");
        return true;
    }

    // 被迫现代化(如战败后被战胜国改造)：大败于立宪、共和或现代国家之手，丢了都城或四分之一以上的城，
    // 战胜国就强行替它开放党禁——不受分封制与时代门槛、核心繁荣门槛限制，也不算本文化首开立宪。
    // 用户 2026-11-10：这是三条路里的"外部战争强迫"，外力能让穷地方现代化。
    // 败方是君主国则连带确立君主立宪；败方是一党闭关的共和国则直接逼开多党。
    public static bool ImposeModernization(Empire loser, Kingdom victor, int lostCities, bool lostCapital)
    {
        ConstitutionalEconomyState state = Ensure(loser);
        if (state == null || World.world == null || loser.CoreKingdom == null || victor?.data == null || victor.isRekt())
            return false;
        // 时代锁在工业时代以前：战胜国也逼不出立宪、党禁
        if (TechnologySystem.EraLockBlocksModern) return false;
        bool monarchy = IsMonarchy(loser);
        // 君主国：还没立宪、没被迫改造过、本线支持立宪，才谈得上被逼立宪(连带开放党禁)。
        bool imposeMonarchy = monarchy && !state.constitutional_monarchy && !state.forced_modernization &&
                              InstitutionDefinitionRegistry.IsConstitutionEnabled(GetLine(loser));
        // 共和国：一党闭关的被逼开放党禁(多党)。
        bool forceOpenRepublic = !monarchy && PartySystem.IsActive(loser) && PartyBanSystem.IsClosed(loser);
        if (!imposeMonarchy && !forceOpenRepublic) return false;
        int cities = loser.CoreKingdom.cities?.Count ?? 0;
        if (!lostCapital && (lostCities <= 0 || lostCities * 4 < cities + lostCities)) return false;
        Empire master = victor.GetEmpire();
        Kingdom core = master?.CoreKingdom ?? victor;
        string culture = master != null ? InstitutionSystem.GetPrimaryCulture(master) : TechnologySystem.GetCultureOf(core);
        if (TechnologySystem.GetEraTier(culture) < ConstitutionEraTier) return false;
        // 战胜方须是先进国(立宪、共和或现代国家，即已有政党政治)
        bool modern = ModernStability.IsModern(core) ||
                      master != null && (HasConstitution(master) || RepublicSystem.IsRepublic(master));
        if (!modern) return false;
        string imposerName = master?.GetEmpireName() ?? core.GetKingdomName();
        CancelReform(state);
        if (imposeMonarchy)
        {
            state.constitutional_monarchy = true;
            state.forced_modernization = true;
            state.forced_by_name = imposerName;
            state.forced_by_culture = culture ?? "";
            state.forced_at = World.world.getCurWorldTime();
        }
        // 被迫开放党禁：一党闭关(君主国或共和国)的败方由战胜国逼开多党，绕过发展门槛。
        if (PartySystem.IsActive(loser) && PartyBanSystem.IsClosed(loser))
            PartyBanSystem.Open(loser, "party_ban_reopened_imposed_history");
        ParliamentSystem.Update(loser);
        if (imposeMonarchy)
        {
            loser.RecordHistory(directContent: string.Format(LM.Get("constitution_imposed_history"), imposerName),
                actorId: loser.EmperorPerson.Id, kingdomId: loser.CoreKingdom.id);
            EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(
                string.Format(LM.Get("constitution_imposed_log"), imposerName, loser.GetEmpireName()), loser.CoreKingdom);
        }
        return true;
    }

    private static void CancelReform(ConstitutionalEconomyState state)
    {
        state.constitutional_reform_active = false;
        state.constitutional_reform_progress = 0f;
        state.constitutional_reform_stage = 0;
    }

    #endregion

    // 无小人模式下背景人口折算户数时每户的人数
    private const int PeoplePerBackgroundHousehold = 4;

    private static void CountHouseholds(Empire empire, out int households, out int merchants,
        out int merchantCities)
    {
        var seen = new HashSet<string>();
        var merchantKeys = new HashSet<string>();
        float backgroundHouseholds = 0f;
        float backgroundMerchants = 0f;
        merchantCities = 0;
        foreach (City city in (empire.kingdoms_list ?? new List<Kingdom>())
                     .Where(kingdom => kingdom != null && !kingdom.isRekt())
                     .SelectMany(kingdom => kingdom.cities ?? Enumerable.Empty<City>())
                     .Where(city => city != null && !city.isRekt()))
        {
            bool foundMerchant = false;
            foreach (Actor actor in city.units ?? Enumerable.Empty<Actor>())
            {
                if (actor == null || actor.isRekt() || !actor.isAlive() || actor.city != city) continue;
                string key = actor.hasFamily() ? $"f:{actor.family.id}" : $"a:{actor.id}";
                seen.Add(key);
                if (!actor.GetOrCreate().is_economic_merchant) continue;
                merchantKeys.Add(key);
                foundMerchant = true;
            }
            // 无小人模式：背景人口按每户 PeoplePerBackgroundHousehold 人折算成户数，商人阶层折算成商户
            if (CityPopulationSystem.AbstractPopulationEnabled)
            {
                var background = new Dictionary<SocialClass, int>();
                CityPopulationSystem.AddBackgroundCounts(city, background, group => group.social_class);
                int people = 0;
                foreach (int count in background.Values) people += count;
                backgroundHouseholds += people / (float)PeoplePerBackgroundHousehold;
                if (background.TryGetValue(SocialClass.Merchant, out int traders) && traders > 0)
                {
                    backgroundMerchants += traders / (float)PeoplePerBackgroundHousehold;
                    if (!foundMerchant) merchantCities++;
                }
            }
            if (foundMerchant) merchantCities++;
        }
        households = seen.Count + UnityEngine.Mathf.RoundToInt(backgroundHouseholds);
        merchants = merchantKeys.Count + UnityEngine.Mathf.RoundToInt(backgroundMerchants);
    }

    #region 查询（只读，UI 可以随便调用）

    // 当前主体文化已经稳定了多少年。文化刚变、年度同步还没跑到时按 0 计。
    private static int GetStableCultureYears(Empire empire, ConstitutionalEconomyState state)
    {
        if (state == null || state.stable_culture_since < 0) return 0;
        string culture = CultureService.GetRealmCulture(empire.CoreKingdom);
        if (CultureService.IsValidCulture(culture) &&
            !string.Equals(state.stable_culture, culture, StringComparison.Ordinal)) return 0;
        return Math.Max(0, Date.getYearsSince(state.stable_culture_since));
    }

    // 立宪所需、而本文化尚未具备的制度特性
    public static List<string> GetMissingFeatures(Empire empire)
    {
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        return InstitutionDefinitionRegistry.GetConstitutionRequiredFeatures(GetLine(empire))
            .Where(feature => !InstitutionSystem.HasFeature(culture, feature)).ToList();
    }

    // 立宪所需、而本文化尚未研究的科技(科技树没启用时不限制)
    public static List<string> GetMissingTechs(Empire empire)
    {
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        if (!TechnologySystem.IsActiveFor(culture) || empire?.CoreKingdom == null) return new List<string>();
        // 本文化发明、本国也采纳了才算；旧制犹存的旧制所属文化发明的也算(见 TechnologySystem.RealmHasInstitutionTech)
        return TechnologySystem.RealmMissingInstitutionTechs(empire.CoreKingdom,
            InstitutionDefinitionRegistry.GetConstitutionRequiredTechs(GetLine(empire)));
    }

    // 缺失特性的显示文本：列出本线能提供该特性的节点名；本线没有的话显示特性本身的名称
    private static string DescribeMissingFeatures(Empire empire, List<string> missing)
    {
        string line = GetLine(empire);
        return string.Join(", ", missing.Select(feature =>
        {
            List<string> names = InstitutionDefinitionRegistry.GetForLine(line)
                .Where(node => node.features.ContainsKey(feature))
                .Select(InstitutionSystem.GetNodeName).ToList();
            if (names.Count > 0) return string.Join("/", names);
            string key = $"institution_feature_{feature}";
            string text = LM.Get(key);
            return string.IsNullOrWhiteSpace(text) || text == key ? feature : text;
        }));
    }

    public static ConstitutionalEconomyView GetView(Empire empire)
    {
        var view = new ConstitutionalEconomyView();
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || World.world == null || empire.CoreKingdom == null) return view;
        CountHouseholds(empire, out view.total_households, out view.merchant_households,
            out view.merchant_cities);
        foreach (CompletedTradeVoyage voyage in state.recent_trade.Where(IsRecent))
        {
            view.voyages++;
            if (voyage.foreign_kingdom) view.foreign_voyages++;
            view.delivered_gold += voyage.delivered_gold;
        }
        bool monarchy = IsMonarchy(empire);
        view.culture_years = GetStableCultureYears(empire, state);
        view.budding_years = state.capitalist_candidate_since < 0 ? 0 :
            Math.Max(0, Date.getYearsSince(state.capitalist_candidate_since));
        view.budding = state.capitalist_budding;
        view.constitutional = state.constitutional_monarchy && monarchy;
        view.reforming = state.constitutional_reform_active && monarchy;
        view.reform_progress = view.reforming ? state.constitutional_reform_progress : 0f;
        view.reform_stage = view.reforming ? state.constitutional_reform_stage : 0;
        view.parliamentary_support = GetParliamentarySupport(empire);
        view.reform_stalled = view.reforming &&
                              (!view.budding || view.parliamentary_support < Config.support_threshold);
        CanStartReform(empire, out view.blocker);
        if (view.blocker == "constitution_requires_institutions")
            view.missing_institutions = DescribeMissingFeatures(empire, GetMissingFeatures(empire));
        if (view.blocker == "constitution_requires_tech")
            view.missing_techs = string.Join(LM.Get("list_separator"),
                GetMissingTechs(empire).Select(TechnologySystem.GetTechName));
        return view;
    }

    public static bool CanStartReform(Empire empire, out string reason)
    {
        reason = "constitution_unavailable";
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || empire.CoreKingdom == null || World.world == null) return false;
        string line = GetLine(empire);
        if (!InstitutionDefinitionRegistry.IsConstitutionEnabled(line)) return false;
        if (state.constitutional_monarchy) { reason = "constitution_already_enacted"; return false; }
        if (IsMonarchy(empire) && EraBlocker(empire) is string blocker) { reason = blocker; return false; }
        // 时代锁在工业时代以前(见 TechnologySystem.EraLock)：不能新立宪；已立的照旧
        if (TechnologySystem.EraLockBlocksModern) { reason = "constitution_requires_era_lock"; return false; }
        if (state.constitutional_reform_active) { reason = "constitution_reforming"; return false; }
        if (!IsMonarchy(empire)) { reason = "constitution_requires_monarchy"; return false; }
        if (DynasticCycleSystem.TooDecayedToReform(empire)) { reason = "constitution_dynastic_decay"; return false; }
        if (empire.data.institution_state?.active_reform != null)
        { reason = "constitution_other_reform"; return false; }
        if (!state.capitalist_budding) { reason = "constitution_requires_budding"; return false; }
        if (GetStableCultureYears(empire, state) < Config.stable_culture_years ||
            state.stable_culture_since < 0)
        { reason = "constitution_requires_stability"; return false; }
        if (GetMissingFeatures(empire).Count > 0) { reason = "constitution_requires_institutions"; return false; }
        if (GetMissingTechs(empire).Count > 0) { reason = "constitution_requires_tech"; return false; }
        if (InstitutionDefinitionRegistry.IsConstitutionRequiringCompositeEmpire(line) &&
            !CompositeEmpireService.IsMultiethnic(empire))
        { reason = "constitution_requires_composite"; return false; }
        if (ReformSupport(empire) < Config.support_threshold)
        { reason = "constitution_requires_support"; return false; }
        reason = "";
        return true;
    }

    // 立宪的声势：议会(或朝中)站在宪制一边的占比，加上示范效应(同文化、邻国已立宪或共和，至多 20)，
    // 再加上工业化(工业化满格 +15：资本家、知识分子、工人都要宪政)。
    // 以前示范效应只从 AI 发起门槛 55 里扣，发起时又硬要求实际支持 50，示范最多省 5 分；工业化与立宪无关
    public const float IndustrialReformSupport = 15f;

    public static float ReformSupport(Empire empire) => Math.Min(100f, GetParliamentarySupport(empire) +
        StateModernization.ConstitutionSupportBonus(empire) + IndustrializationSystem.Empire(empire) * IndustrialReformSupport +
        MonarchStance(empire));

    // 君主自己的态度(开明专制、自上而下的改革)：明君 +10，暴君 -15
    public const float WiseMonarchReform = 10f, TyrantMonarchReform = -15f;

    public static float MonarchStance(Empire empire) => !IsMonarchy(empire) ? 0f : RulerQualitySystem.Of(empire) switch
    {
        RulerQualitySystem.Grade.Wise => WiseMonarchReform,
        RulerQualitySystem.Grade.Tyrant => TyrantMonarchReform,
        _ => 0f
    };

    #endregion

    // 上帝模式：跳过商人家庭/海贸/年限条件，直接出现资本主义萌芽。强制出现的萌芽带标记，
    // 之后即使商业条件不达标也不会消退(否则几年后又自己退回去，按钮等于白点)。
    public static bool ForceBudding(Empire empire)
    {
        ConstitutionalEconomyState state = Ensure(empire);
        if (state == null || World.world == null || state.capitalist_budding) return false;
        state.capitalist_budding = true;
        state.capitalist_budding_forced = true;
        state.capitalist_decline_since = -1d;
        Record(empire, "constitution_budding_history");
        return true;
    }

    // 上帝模式：跳过全部条件和制宪过程，直接确立君主立宪(同样记为本文化首开，同文化君主国随之立宪)
    public static bool CanForceConstitution(Empire empire)
    {
        ConstitutionalEconomyState state = Ensure(empire);
        return state != null && World.world != null && !state.constitutional_monarchy && IsMonarchy(empire) &&
               InstitutionDefinitionRegistry.IsConstitutionEnabled(GetLine(empire));
    }

    public static bool ForceConstitution(Empire empire)
    {
        if (!CanForceConstitution(empire)) return false;
        ConstitutionalEconomyState state = Ensure(empire);
        CancelReform(state);
        state.constitutional_monarchy = true;
        state.constitution_gate_exempt = true;
        MarkCultureConstitutional(empire);
        ParliamentSystem.Update(empire);
        Record(empire, "constitution_forced_history");
        return true;
    }

    // 剧本开局即是君主立宪(1937 的英、日、意)：同上帝模式直接确立，但不记"强行立宪"那一笔(开局前早就立了)
    public static bool EstablishScenarioConstitution(Empire empire)
    {
        if (!CanForceConstitution(empire)) return false;
        ConstitutionalEconomyState state = Ensure(empire);
        CancelReform(state);
        state.constitutional_monarchy = true;
        state.constitution_gate_exempt = true;
        MarkCultureConstitutional(empire);
        ParliamentSystem.Update(empire);
        return true;
    }

    public static bool StartReform(Empire empire)
    {
        if (!CanStartReform(empire, out _)) return false;
        ConstitutionalEconomyState state = Ensure(empire);
        state.constitutional_reform_active = true;
        state.constitutional_reform_started = World.world.getCurWorldTime();
        state.constitutional_reform_progress = 0f;
        state.constitutional_reform_stage = 0;
        Record(empire, "constitution_started_history");
        return true;
    }

    private static void AdvanceReform(Empire empire, ConstitutionalEconomyState state)
    {
        ConstitutionConfig config = Config;
        if (!IsMonarchy(empire))
        {
            CancelReform(state);
            return;
        }
        if (!state.capitalist_budding || ReformSupport(empire) < config.support_threshold) return;
        // 时代锁在工业时代以前：进行中的制宪停在原处，解锁后接着走
        if (TechnologySystem.EraLockBlocksModern) return;
        int minimumYears = InstitutionSystem.GetReformEnvironment(empire).EffectiveMinimumYears;
        state.constitutional_reform_progress = Math.Min(100f,
            state.constitutional_reform_progress + 100f / Math.Max(1, minimumYears));
        int stage = Math.Min(4, (int)(state.constitutional_reform_progress / 25f));
        if (stage > state.constitutional_reform_stage)
        {
            if (state.constitutional_reform_stage < 1 && stage >= 1)
            {
                empire.AddMandate(-config.start_mandate_cost);
                InstitutionEmpireState institution = empire.data.institution_state;
                if (institution != null)
                {
                    InstitutionStateNormalizer.Normalize(institution);
                    institution.class_grievances[SocialClass.Noble] = Math.Min(100f,
                        institution.class_grievances[SocialClass.Noble] + config.noble_grievance_on_start);
                    institution.class_grievance_causes[SocialClass.Noble] = "constitution";
                }
            }
            state.constitutional_reform_stage = stage;
            empire.RecordHistory(directContent: string.Format(LM.Get("constitution_stage_history"),
                    LM.Get($"constitution_stage_{stage}")),
                actorId: empire.EmperorPerson.Id, kingdomId: empire.CoreKingdom.id);
            ParliamentSystem.Update(empire);
        }
        if (state.constitutional_reform_progress < 100f ||
            Date.getYearsSince(state.constitutional_reform_started) < minimumYears) return;
        // 改制途中积弊入了危机线：改制作罢(见 DynasticCycleSystem.TooDecayedToReform)
        if (DynasticCycleSystem.TooDecayedToReform(empire))
        {
            CancelReform(state);
            return;
        }
        state.constitutional_reform_active = false;
        state.constitutional_monarchy = true;
        MarkCultureConstitutional(empire);
        ParliamentSystem.Update(empire);
        Record(empire, "constitution_enacted_history");
    }

    public static float GetParliamentarySupport(Empire empire)
    {
        List<FixedFaction> factions = empire?.CoreKingdom?.GetRegime()?.GetPlayerFactions()
            ?.Where(faction => faction != null && !faction.Ban).ToList();
        if (factions == null || factions.Count == 0) return 0f;
        bool budding = Ensure(empire)?.capitalist_budding == true;
        // 议会召开后按实际议席计票；议会召开前按各派系的中央占比估算
        ParliamentView parliament = ParliamentSystem.GetView(empire);
        if (parliament.Exists && parliament.TotalSeats > 0)
            return parliament.Seats.Count(seat => seat.Constitutionalist) * 100f / parliament.TotalSeats;
        float total = 0f;
        float support = 0f;
        foreach (FixedFaction faction in factions)
        {
            float seats = Math.Max(0f, faction.CentralRatio);
            total += seats;
            if (IsConstitutionalist(faction, budding)) support += seats;
        }
        return total <= 0f ? 0f : support / total * 100f;
    }

    public static bool CanChangeTax(Empire empire) =>
        !HasAssemblyTaxPower(empire) || GetParliamentarySupport(empire) >= Config.support_threshold;

    public static bool HasConstitution(Empire empire) =>
        Ensure(empire)?.constitutional_monarchy == true && IsMonarchy(empire);

    // 议会取得征税同意权
    public static bool HasAssemblyTaxPower(Empire empire) => ParliamentSystem.HasParliament(empire);

    // 派系是否站在宪制一边：决定议会支持率，也决定议会选举中宪政联盟的组成
    public static bool IsConstitutionalist(FixedFaction faction, bool budding)
    {
        ConstitutionConfig config = Config;
        FactionClassSystem.EnsureProfile(faction);
        float ideology = config.faction_stances.TryGetValue(faction.Type, out float stance) ? stance : 0f;
        float merchantAffinity = faction.ClassAffinities[SocialClass.Merchant];
        float marketPressure = budding && merchantAffinity >= 0f ? config.budding_merchant_bonus : 0f;
        return ideology + marketPressure + merchantAffinity * config.merchant_affinity_weight +
               faction.ClassFavor[SocialClass.Merchant] - config.support_baseline > 0f;
    }
}
