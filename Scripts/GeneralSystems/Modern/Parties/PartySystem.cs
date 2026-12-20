using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;
using Random = UnityEngine.Random;

namespace EmpireCraft.Scripts.GeneralSystems;

// Legacy save compatibility for the old four-route selector. Governments now follow
// the ideology of their governing party; these groups no longer choose a regime.
public enum IdeologyRoute
{
    Conservative, // 保守：保守主义 → 教派民主主义
    Liberal,      // 自由：保守自由主义 → 资本主义 → 自由意志主义
    Center,       // 中间：社会自由主义 / 中间派 → 权威主义 → 法西斯主义
    Left,         // 左翼：社会民主主义 / 社会主义 → 共产主义 / 无政府主义
    Schools,      // 诸子百家(古代学说，见 IdeologyFamilies.IsSchool)
    Stances,      // 古代政治立场：皇权、门阀、外戚、宦官
    Primordial    // 上古：泛灵论
}

// 政党意识形态，按政治光谱(经济 左—右 × 权力 自由—极权)排布
public enum PartyIdeology
{
    Anarchism,              // 无政府主义        左·自由
    SocialDemocracy,        // 社会民主主义      中左·自由
    Libertarianism,         // 自由意志主义      中·极自由
    SocialLiberalism,       // 社会自由主义      中·自由
    Capitalism,             // 资本主义          右·自由
    ConservativeLiberalism, // 保守自由主义      中右·自由
    Centrism,               // 中间派
    Socialism,              // 社会主义          中左·威权
    Communism,              // 共产主义          极左·极权
    ReligiousDemocracy,     // 教派民主主义      中·威权
    Authoritarianism,       // 权威主义          中·极权
    Conservatism,           // 保守主义          中右·威权
    Fascism,                // 法西斯主义        极右·极权
    // ---- 古代理念(用户 2026-10-16："古代理念也要改革不能全是保守，需要细分……还有诸子百家等也是理念")；追加在末尾 ----
    // 诸子百家(只有华夏有，按科技陆续出现，见 TechTree.json 的 ideology:<理念>)
    Confucianism,           // 儒家      官僚、地主
    Legalism,               // 法家      官僚、军人
    HuangLao,               // 黄老      农民、国人
    Mohism,                 // 墨家      工匠、国人
    Agrarianism,            // 农家      农民、野人
    Strategists,            // 兵家      军人
    Diplomatists,           // 纵横家    商人、士
    YinYang,                // 阴阳家    巫祝(有了礼制，由巫祝之术分出)
    // 政治立场(皇权、门阀各文化都有；外戚、宦官只在朝堂里，不在民间流传)
    ImperialPower,          // 皇权      帝党
    GreatClans,             // 门阀      世族
    ConsortKin,             // 外戚      后党
    Eunuchs,                // 宦官      阉党
    // 泛灵论(玩家建议："搞个最早的理念，比如泛灵论、原始宗教之类的，然后后面再开始根据各自的文化进行分支")：
    // 各文化有文字以前人人信的上古信仰，有了文字就分化为本文化的学说、教门
    Animism,                // 泛灵论    农民、奴隶
    // 宗亲(玩家建议"宦官天然是天子派……宗室从天子派里拆出来"，用户 2026-10-17 定)：只在朝堂里，朝中为宗室派
    RoyalKin,               // 宗亲      宗室派
    // 军功(用户 2026-10-20 选"常设军功派")：统兵的将领、武职官员，只在朝堂里，朝中为军功派(律令制模板的武官派即是)
    MilitaryMerit           // 军功      军功派
}

// 政党。开放党禁(制度特性 party_politics)且议会已召开后：
//   · 改组：朝中每个未被取缔的派系改组为政党，原班人马全部转入，按派系原来的阶层倾向落到光谱上最近的理念；
//   · 政党仍是 FixedFaction(IsParty=true)：派系诉求、制度立场、中央占比、议席、组阁这些沿用派系的机制照常运转，
//     只是诉求清单换成本理念的诉求，阶层倾向由理念在光谱上的位置决定；
//   · 选举：议席按选票分配，选票 = 有选举权的各阶层人口 × 各党理念与该阶层立场的接近程度；
//     未推行普选(制度特性 universal_suffrage)前只有地主、商人、贵族、官僚有选举权；选后中央占比按议席比例重算；
//   · 每年：有声望的人可以为没有政党代表的理念建党；党员会流向离自己阶层立场更近的党；
//     同理念或光谱上很近的小党合并；大党内部理念分化时分裂；连续两届没有议席的党解散。
// 党名从文化配置 setting.Party.groups[理念] 指向的词库随机取；没配就用 Locales/Cultures/PartyNames/Party<理念>.csv。
public static class PartySystem
{
    public const string FeaturePartyPolitics = "party_politics";
    public const string FeatureUniversalSuffrage = "universal_suffrage";

    private const int MaxParties = 7;
    // 立新党的门槛(用户 2026-11-10"成立新党也得有门槛")：理念的民间份额 ≥ 10% + 每个已有的党 3%(五个党时要 25%)；
    // 自发立党每年机会 FoundChance，一国每 FoundCooldownYears 年至多立一个(神力立党不看冷却)
    private const float FoundChance = 0.35f;
    internal const float FoundSharePerParty = 0.03f;
    private const float FoundCooldownYears = 5f;

    internal static float FoundingShare(int parties) =>
        IdeologyPopulationSystem.PartyFoundingShare + FoundSharePerParty * Mathf.Max(0, parties);
    private const int FoundRecruits = 6;
    internal const float OppositionShare = 0.05f;
    private const float SwitchMargin = 25f;
    private const int MaxSwitchesPerYear = 5;
    private const float SwitchChance = 0.35f;
    // 弱势政党：议席与得票都不到一成二；理念相距 70 以内(如社会自由与保守自由、社会主义与共产主义)算相近
    private const float MergeSeatShare = 0.12f;
    private const float MergeDistance = 70f;
    private const float MergeBaseChance = 0.3f;
    private const float SplitSeatShare = 0.4f;
    private const float SplitChance = 0.1f;
    private const float SplitDistance = 60f;
    private const int DissolveAfterZeroSeatElections = 2;
    private const int MinimumParties = 2;
    private const int MinYearsBeforeMerge = 3;
    private const float OrganisationVotesPerMember = 0.3f;

    // 光谱坐标：x 经济(-100 左 ~ 100 右)，y 权力(100 自由 ~ -100 极权)
    private static readonly Dictionary<PartyIdeology, Vector2> IdeologyPositions = new()
    {
        { PartyIdeology.Anarchism, new Vector2(-80f, 85f) },
        { PartyIdeology.SocialDemocracy, new Vector2(-50f, 40f) },
        { PartyIdeology.Libertarianism, new Vector2(0f, 80f) },
        { PartyIdeology.SocialLiberalism, new Vector2(0f, 40f) },
        { PartyIdeology.Capitalism, new Vector2(75f, 70f) },
        { PartyIdeology.ConservativeLiberalism, new Vector2(50f, 35f) },
        { PartyIdeology.Centrism, new Vector2(0f, 0f) },
        { PartyIdeology.Socialism, new Vector2(-50f, -35f) },
        { PartyIdeology.Communism, new Vector2(-85f, -75f) },
        { PartyIdeology.ReligiousDemocracy, new Vector2(0f, -30f) },
        { PartyIdeology.Authoritarianism, new Vector2(0f, -70f) },
        { PartyIdeology.Conservatism, new Vector2(45f, -30f) },
        { PartyIdeology.Fascism, new Vector2(85f, -80f) },
        { PartyIdeology.Confucianism, new Vector2(30f, -35f) },
        { PartyIdeology.Legalism, new Vector2(10f, -75f) },
        { PartyIdeology.HuangLao, new Vector2(-30f, 30f) },
        { PartyIdeology.Mohism, new Vector2(-60f, 10f) },
        { PartyIdeology.Agrarianism, new Vector2(-55f, -10f) },
        { PartyIdeology.Strategists, new Vector2(25f, -60f) },
        { PartyIdeology.Diplomatists, new Vector2(55f, 50f) },
        { PartyIdeology.YinYang, new Vector2(-35f, -55f) },
        { PartyIdeology.ImperialPower, new Vector2(0f, -88f) },
        { PartyIdeology.GreatClans, new Vector2(60f, -50f) },
        { PartyIdeology.ConsortKin, new Vector2(45f, -68f) },
        { PartyIdeology.Eunuchs, new Vector2(-15f, -92f) },
        { PartyIdeology.Animism, new Vector2(-40f, -30f) },
        { PartyIdeology.RoyalKin, new Vector2(25f, -80f) },
        { PartyIdeology.MilitaryMerit, new Vector2(15f, -70f) }
    };

    // 各阶层在光谱上的立场
    private static readonly Dictionary<SocialClass, Vector2> ClassPositions = new()
    {
        { SocialClass.Labour, new Vector2(-70f, 20f) },
        { SocialClass.Peasant, new Vector2(-45f, -10f) },
        { SocialClass.Merchant, new Vector2(55f, 60f) },
        { SocialClass.Landlord, new Vector2(60f, -20f) },
        { SocialClass.Noble, new Vector2(50f, -55f) },
        { SocialClass.Army, new Vector2(20f, -65f) },
        { SocialClass.Officer, new Vector2(0f, -20f) },
        { SocialClass.Citizen, new Vector2(0f, 25f) },
        { SocialClass.Slave, new Vector2(-75f, -15f) },
        { SocialClass.SlaveOwner, new Vector2(70f, -60f) },
        { SocialClass.Guoren, new Vector2(-20f, -20f) },
        { SocialClass.Yeren, new Vector2(-50f, -15f) },
        { SocialClass.Banner, new Vector2(35f, -60f) },
        // 资本家要市场、要宪政保产权；知识分子偏进步、要言论自由
        { SocialClass.Capitalist, new Vector2(80f, 45f) },
        { SocialClass.Intellectual, new Vector2(-20f, 60f) }
    };

    // 政党沿用派系类型(制度立场、立宪态度按类型算)，理念 → 最接近的派系类型
    private static readonly Dictionary<PartyIdeology, FactionType> IdeologyFactionTypes = new()
    {
        { PartyIdeology.Anarchism, FactionType.革命 },
        { PartyIdeology.SocialDemocracy, FactionType.民主 },
        { PartyIdeology.Libertarianism, FactionType.自治 },
        { PartyIdeology.SocialLiberalism, FactionType.民主 },
        { PartyIdeology.Capitalism, FactionType.共和 },
        { PartyIdeology.ConservativeLiberalism, FactionType.共和 },
        { PartyIdeology.Centrism, FactionType.绥靖 },
        { PartyIdeology.Socialism, FactionType.革命 },
        { PartyIdeology.Communism, FactionType.共产 },
        { PartyIdeology.ReligiousDemocracy, FactionType.神权 },
        { PartyIdeology.Authoritarianism, FactionType.中央 },
        { PartyIdeology.Conservatism, FactionType.尊王 },
        { PartyIdeology.Fascism, FactionType.攘夷 },
        // 古代理念 → 派系类型(沿用各类型的诉求与阶层倾向)：儒家文官、法家中央、兵家武官、门阀诸侯、外戚血脉、阴阳神权……
        { PartyIdeology.Confucianism, FactionType.绥靖 },
        { PartyIdeology.Legalism, FactionType.中央 },
        { PartyIdeology.HuangLao, FactionType.民主 },
        { PartyIdeology.Mohism, FactionType.绥靖 },
        { PartyIdeology.Agrarianism, FactionType.民主 },
        { PartyIdeology.Strategists, FactionType.攘夷 },
        { PartyIdeology.Diplomatists, FactionType.自治 },
        { PartyIdeology.YinYang, FactionType.神权 },
        { PartyIdeology.ImperialPower, FactionType.尊王 },
        { PartyIdeology.GreatClans, FactionType.诸侯 },
        { PartyIdeology.ConsortKin, FactionType.外戚 },
        { PartyIdeology.Eunuchs, FactionType.宦官 },
        { PartyIdeology.Animism, FactionType.原始 },
        { PartyIdeology.RoyalKin, FactionType.血脉 },
        // 军功派沿用攘夷(武官派)的诉求：对外扩张、谋求统一、迫使朝贡……
        { PartyIdeology.MilitaryMerit, FactionType.攘夷 }
    };

    // 政党按理念的诉求清单(FactionEditor 手改政党理念时也用这一份)
    public static List<TemporaryFactionType> ClaimsOf(PartyIdeology ideology) =>
        IdeologyClaims.TryGetValue(ideology, out TemporaryFactionType[] claims) ? claims.ToList() : null;

    // 各理念的诉求：沿用原派系诉求，另加推行普选/土地改革。
    // 近代政党(用户 2026-11-24 第四批)：和亲、朝贡、削藩、营建宫室、开科取士这些古代议题换成现代议题——
    // 劳动立法、工会、福利增减、国有化与私有化、关税壁垒与自由贸易、救市纾困、反托拉斯、普及教育(各见 TempFac_ 同名类)
    private static readonly Dictionary<PartyIdeology, TemporaryFactionType[]> IdeologyClaims = new()
    {
        { PartyIdeology.Anarchism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.推行普选, TemporaryFactionType.自由信仰, TemporaryFactionType.降低赋税, TemporaryFactionType.渴望共和, TemporaryFactionType.罢兵议和, TemporaryFactionType.承认工会, TemporaryFactionType.劳动立法 } },
        { PartyIdeology.SocialDemocracy, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.提高福利, TemporaryFactionType.推行普选, TemporaryFactionType.开放移民, TemporaryFactionType.罢兵议和, TemporaryFactionType.劳动立法, TemporaryFactionType.承认工会, TemporaryFactionType.救市纾困, TemporaryFactionType.普及教育, TemporaryFactionType.反托拉斯 } },
        { PartyIdeology.Libertarianism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.降低赋税, TemporaryFactionType.自由信仰, TemporaryFactionType.开放移民, TemporaryFactionType.通商减税, TemporaryFactionType.自由贸易, TemporaryFactionType.私有化, TemporaryFactionType.削减福利 } },
        { PartyIdeology.SocialLiberalism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.推行普选, TemporaryFactionType.开放移民, TemporaryFactionType.自由信仰, TemporaryFactionType.罢兵议和, TemporaryFactionType.普及教育, TemporaryFactionType.反托拉斯, TemporaryFactionType.自由贸易, TemporaryFactionType.承认工会 } },
        { PartyIdeology.Capitalism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.降低赋税, TemporaryFactionType.拓展金融霸权, TemporaryFactionType.开放移民, TemporaryFactionType.通商减税, TemporaryFactionType.自由贸易, TemporaryFactionType.私有化, TemporaryFactionType.削减福利 } },
        { PartyIdeology.ConservativeLiberalism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.降低赋税, TemporaryFactionType.拓展金融霸权, TemporaryFactionType.自由信仰, TemporaryFactionType.通商减税, TemporaryFactionType.私有化, TemporaryFactionType.削减福利, TemporaryFactionType.自由贸易 } },
        { PartyIdeology.Centrism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.推行普选, TemporaryFactionType.谋求统一, TemporaryFactionType.增设官署, TemporaryFactionType.整顿吏治, TemporaryFactionType.普及教育, TemporaryFactionType.救市纾困, TemporaryFactionType.劳动立法 } },
        { PartyIdeology.Socialism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.土地改革, TemporaryFactionType.提高福利, TemporaryFactionType.提高赋税, TemporaryFactionType.推行普选, TemporaryFactionType.罢兵议和, TemporaryFactionType.国有化, TemporaryFactionType.劳动立法, TemporaryFactionType.承认工会, TemporaryFactionType.救市纾困, TemporaryFactionType.普及教育 } },
        { PartyIdeology.Communism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.土地改革, TemporaryFactionType.输出革命, TemporaryFactionType.扶持革命党, TemporaryFactionType.禁党, TemporaryFactionType.提高福利, TemporaryFactionType.整军经武, TemporaryFactionType.国有化, TemporaryFactionType.劳动立法 } },
        { PartyIdeology.ReligiousDemocracy, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.确立国教, TemporaryFactionType.提高福利, TemporaryFactionType.赈济灾荒, TemporaryFactionType.普及教育, TemporaryFactionType.关税壁垒 } },
        { PartyIdeology.Authoritarianism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.谋求统一, TemporaryFactionType.整军经武, TemporaryFactionType.修筑城防, TemporaryFactionType.增设官署, TemporaryFactionType.招募新军, TemporaryFactionType.取缔工会, TemporaryFactionType.关税壁垒, TemporaryFactionType.国有化 } },
        { PartyIdeology.Conservatism, new[] { TemporaryFactionType.复辟帝制, TemporaryFactionType.恢复世袭皇权, TemporaryFactionType.确立国教, TemporaryFactionType.清除移民, TemporaryFactionType.修筑城防, TemporaryFactionType.整军经武, TemporaryFactionType.关税壁垒, TemporaryFactionType.取缔工会, TemporaryFactionType.削减福利 } },
        { PartyIdeology.Fascism, new[] { TemporaryFactionType.建立共和, TemporaryFactionType.对外扩张, TemporaryFactionType.文化同化, TemporaryFactionType.清除移民, TemporaryFactionType.禁党, TemporaryFactionType.兴兵讨伐, TemporaryFactionType.整军经武, TemporaryFactionType.招募新军, TemporaryFactionType.取缔工会, TemporaryFactionType.关税壁垒, TemporaryFactionType.国有化 } },
        // 古代理念的诉求(朋党用，见 FixedFaction.IsClique)
        { PartyIdeology.Confucianism, new[] { TemporaryFactionType.开科取士, TemporaryFactionType.设置行政区, TemporaryFactionType.推行三省六部, TemporaryFactionType.设立内阁, TemporaryFactionType.降低赋税, TemporaryFactionType.赈济灾荒 } },
        { PartyIdeology.Legalism, new[] { TemporaryFactionType.削藩, TemporaryFactionType.夺取诸侯开战权, TemporaryFactionType.颁布帝国治安令, TemporaryFactionType.谋求统一, TemporaryFactionType.提高赋税, TemporaryFactionType.整顿吏治 } },
        { PartyIdeology.HuangLao, new[] { TemporaryFactionType.降低赋税, TemporaryFactionType.撤销军府, TemporaryFactionType.提供岁币, TemporaryFactionType.赈济灾荒 } },
        { PartyIdeology.Mohism, new[] { TemporaryFactionType.提供岁币, TemporaryFactionType.赈济灾荒, TemporaryFactionType.降低赋税, TemporaryFactionType.开科取士 } },
        { PartyIdeology.Agrarianism, new[] { TemporaryFactionType.降低赋税, TemporaryFactionType.赈济灾荒, TemporaryFactionType.土地改革 } },
        { PartyIdeology.Strategists, new[] { TemporaryFactionType.对外扩张, TemporaryFactionType.转军府, TemporaryFactionType.谋求统一, TemporaryFactionType.迫使朝贡 } },
        { PartyIdeology.Diplomatists, new[] { TemporaryFactionType.迫使朝贡, TemporaryFactionType.提供岁币, TemporaryFactionType.对外扩张 } },
        { PartyIdeology.YinYang, new[] { TemporaryFactionType.确立国教, TemporaryFactionType.神授君权, TemporaryFactionType.加强神权 } },
        { PartyIdeology.ImperialPower, new[] { TemporaryFactionType.削藩, TemporaryFactionType.恢复世袭皇权, TemporaryFactionType.谋求统一, TemporaryFactionType.颁布帝国治安令 } },
        { PartyIdeology.GreatClans, new[] { TemporaryFactionType.分封, TemporaryFactionType.确认诸侯特权, TemporaryFactionType.允许诸侯自由开战 } },
        { PartyIdeology.ConsortKin, new[] { TemporaryFactionType.册立储君, TemporaryFactionType.转世袭, TemporaryFactionType.神授君权 } },
        { PartyIdeology.Eunuchs, new[] { TemporaryFactionType.恢复世袭皇权, TemporaryFactionType.颁布帝国治安令, TemporaryFactionType.整顿吏治 } },
        { PartyIdeology.Animism, new[] { TemporaryFactionType.加强神权, TemporaryFactionType.扩张地盘, TemporaryFactionType.分封 } },
        { PartyIdeology.RoyalKin, new[] { TemporaryFactionType.分封, TemporaryFactionType.供养宗室, TemporaryFactionType.转世袭 } },
        { PartyIdeology.MilitaryMerit, new[] { TemporaryFactionType.对外扩张, TemporaryFactionType.谋求统一, TemporaryFactionType.屯田实边 } }
    };

    private static readonly SocialClass[] RestrictedFranchise =
        { SocialClass.Landlord, SocialClass.Merchant, SocialClass.Noble, SocialClass.Officer, SocialClass.Citizen };

    #region 查询

    // 开放党禁 + 本文化至少解锁了一种理念(理念由制度树"意识形态"车道的节点解锁)。
    // 不必等议会：没有议会时政党像派系一样按中央占比在朝中博弈，开了议会(立宪/共和)才按选举分议席。
    // 被战胜国强行改造的(见 ConstitutionalEconomySystem.ImposeModernization)不等制度，直接开放党禁。
    // 城市忠诚(地方政治)等每座城都要问一遍，逐个理念查科技、名著一次约 1 毫秒，城多时一帧上百毫秒：
    // 按帝国缓存 2 个游戏秒(制度、理念不会在这么短里变)
    public static bool IsActive(Empire empire)
    {
        if (TechnologySystem.PremodernLocked || empire?.CoreKingdom == null || empire.data == null) return false;
        double now = World.world?.getCurWorldTime() ?? 0d;
        if (ActiveCache.TryGetValue(empire.data.id, out var hit) && now >= hit.at && now - hit.at < ActiveCacheSeconds)
            return hit.active;
        bool active = (InstitutionSystem.GetFeature(empire, FeaturePartyPolitics) > 0f ||
                       ConstitutionalEconomySystem.IsForcedModernized(empire)) && AnyIdeologyUnlocked(empire);
        ActiveCache[empire.data.id] = (active, now);
        return active;
    }

    private const double ActiveCacheSeconds = 2d;
    private static readonly Dictionary<long, (bool active, double at)> ActiveCache = new();
    private static readonly PartyIdeology[] AllIdeologies = (PartyIdeology[])Enum.GetValues(typeof(PartyIdeology));

    // 有没有一种理念可组党(与 UnlockedIdeologies 非空同义；文化只取一次，碰到一个就停)
    private static bool AnyIdeologyUnlocked(Empire empire)
    {
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        string imposer = ConstitutionalEconomySystem.IsForcedModernized(empire) ? ConstitutionalEconomySystem.ForcedByCulture(empire) : "";
        foreach (PartyIdeology ideology in AllIdeologies)
        {
            if (IdeologyFamilies.IsAncient(ideology)) continue;
            if (IdeologyPopulationSystem.IsIdeaAvailable(culture, ideology) ||
                !string.IsNullOrEmpty(imposer) && IdeologyPopulationSystem.IsIdeaAvailable(imposer, ideology)) return true;
        }
        return false;
    }

    // 民间已接触到理念就能组织政党；理念制度由执政党推进，不能反过来作为建党的前提。
    public static bool IsIdeologyUnlocked(Empire empire, PartyIdeology ideology)
    {
        // 古代理念不组现代政党
        if (IdeologyFamilies.IsAncient(ideology)) return false;
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        if (IdeologyPopulationSystem.IsIdeaAvailable(culture, ideology)) return true;
        // 被迫现代化：战胜国带来的理念
        string imposer = ConstitutionalEconomySystem.IsForcedModernized(empire) ? ConstitutionalEconomySystem.ForcedByCulture(empire) : "";
        return !string.IsNullOrEmpty(imposer) && IdeologyPopulationSystem.IsIdeaAvailable(imposer, ideology);
    }

    #region 理念路线

    private static readonly Dictionary<PartyIdeology, IdeologyRoute> Routes = new()
    {
        { PartyIdeology.Conservatism, IdeologyRoute.Conservative },
        { PartyIdeology.ReligiousDemocracy, IdeologyRoute.Conservative },
        { PartyIdeology.ConservativeLiberalism, IdeologyRoute.Liberal },
        { PartyIdeology.Capitalism, IdeologyRoute.Liberal },
        { PartyIdeology.Libertarianism, IdeologyRoute.Liberal },
        { PartyIdeology.SocialLiberalism, IdeologyRoute.Center },
        { PartyIdeology.Centrism, IdeologyRoute.Center },
        { PartyIdeology.Authoritarianism, IdeologyRoute.Center },
        { PartyIdeology.Fascism, IdeologyRoute.Center },
        { PartyIdeology.SocialDemocracy, IdeologyRoute.Left },
        { PartyIdeology.Socialism, IdeologyRoute.Left },
        { PartyIdeology.Communism, IdeologyRoute.Left },
        { PartyIdeology.Anarchism, IdeologyRoute.Left },
        { PartyIdeology.Confucianism, IdeologyRoute.Schools },
        { PartyIdeology.Legalism, IdeologyRoute.Schools },
        { PartyIdeology.HuangLao, IdeologyRoute.Schools },
        { PartyIdeology.Mohism, IdeologyRoute.Schools },
        { PartyIdeology.Agrarianism, IdeologyRoute.Schools },
        { PartyIdeology.Strategists, IdeologyRoute.Schools },
        { PartyIdeology.Diplomatists, IdeologyRoute.Schools },
        { PartyIdeology.YinYang, IdeologyRoute.Schools },
        { PartyIdeology.ImperialPower, IdeologyRoute.Stances },
        { PartyIdeology.GreatClans, IdeologyRoute.Stances },
        { PartyIdeology.ConsortKin, IdeologyRoute.Stances },
        { PartyIdeology.Eunuchs, IdeologyRoute.Stances },
        { PartyIdeology.Animism, IdeologyRoute.Primordial },
        { PartyIdeology.RoyalKin, IdeologyRoute.Stances },
        { PartyIdeology.MilitaryMerit, IdeologyRoute.Stances }
    };

    public static IdeologyRoute RouteOf(PartyIdeology ideology) => Routes[ideology];

    // 理念对应的派系类型(政党、朋党都用)
    public static FactionType FactionTypeOf(PartyIdeology ideology) => IdeologyFactionTypes[ideology];

    // 理念在光谱上的坐标：x 经济(-100 左 ~ 100 右)，y 权力(100 自由 ~ -100 极权)
    public static Vector2 GetPosition(PartyIdeology ideology) => IdeologyPositions[ideology];

    public static Vector2 GetClassPosition(SocialClass socialClass) =>
        ClassPositions.TryGetValue(socialClass, out Vector2 position) ? position : Vector2.zero;

    // 限制选举下有选举权的阶层
    public static bool Enfranchised(SocialClass socialClass) => RestrictedFranchise.Contains(socialClass);

    // 纲领漂移得转向了另一种理念(见 PartyPlatformSystem)：党名不改，理念、派系类型、阶层亲近、诉求换成新理念的
    public static void Realign(Empire empire, FixedFaction party, PartyIdeology ideology)
    {
        // 有诉求正在走的等它走完再转(换诉求表会把进行中的那一条丢掉)
        if (party == null || !party.IsParty || party.Ideology == ideology || party.GetAnyTFactionRuns() != null) return;
        string name = party.Name;
        double founded = party.PartyFoundedAt;
        ConvertToParty(empire, party, ideology, name);
        party.PartyFoundedAt = founded;
    }

    public static string GetRouteName(IdeologyRoute route) => LM.Get($"ideology_route_{route}");

    // 开放党禁带来保守、中间理念；两种自由主义由启蒙与宪政科技带来。
    // 其余理念通过名著、外来传播或思想爆发进入民间；对应制度仍由执政党推动。
    public static readonly HashSet<PartyIdeology> BaseIdeologies = new()
    {
        PartyIdeology.Conservatism, PartyIdeology.Centrism
    };

    public static bool IsEnlightenmentIdeology(PartyIdeology ideology) =>
        ideology is PartyIdeology.ConservativeLiberalism or PartyIdeology.SocialLiberalism;

    public static bool IsResearched(string culture, PartyIdeology ideology) =>
        IsEnlightenmentIdeology(ideology) && TechnologySystem.HasTech(culture, TechnologyStateRules.Enlightenment) ||
        InstitutionSystem.GetFeature(culture, IdeologySpreadSystem.FeatureKey(ideology)) > 0f ||
        BaseIdeologies.Contains(ideology) && InstitutionSystem.GetFeature(culture, FeaturePartyPolitics) > 0f;

    public static bool HasResearchedRoute(string culture, IdeologyRoute route) =>
        Routes.Any(pair => pair.Value == route && IsResearched(culture, pair.Key));

    // 未手动选路线时优先让开放党禁后的改革派可用；保守路线仍可手动选择。
    public static IdeologyRoute? GetActiveRoute(string culture)
    {
        CultureInstitutionState state = InstitutionSystem.GetOrCreateCultureState(culture);
        if (state == null) return null;
        if (Enum.TryParse(state.active_ideology_route, out IdeologyRoute active)) return active;
        if (HasResearchedRoute(culture, IdeologyRoute.Liberal))
        {
            state.active_ideology_route = IdeologyRoute.Liberal.ToString();
            return IdeologyRoute.Liberal;
        }
        foreach (IdeologyRoute route in Enum.GetValues(typeof(IdeologyRoute)).Cast<IdeologyRoute>())
        {
            if (!HasResearchedRoute(culture, route)) continue;
            state.active_ideology_route = route.ToString();
            return route;
        }
        return null;
    }

    // The old route button must not rewrite parties or change a government by fiat.
    public static bool SwitchRoute(string culture, IdeologyRoute route)
    {
        return false;
    }

    #endregion

    public static HashSet<PartyIdeology> UnlockedIdeologies(Empire empire) =>
        new(Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>()
            .Where(ideology => IsIdeologyUnlocked(empire, ideology)));

    // 实际是否普选：宪法手定了选举权时按宪法(普选仍需本文化推行过普选制度)，否则按制度
    public static bool HasUniversalSuffrage(Empire empire) =>
        ConstitutionSystem.TryGetLockedSuffrage(empire, out Data.ConstitutionSuffrage suffrage)
            ? suffrage == Data.ConstitutionSuffrage.Universal && HasUniversalSuffragePolicy(empire)
            : HasUniversalSuffragePolicy(empire);

    // 本文化是否推行过普选制度(宪法能否规定普选的前提)
    public static bool HasUniversalSuffragePolicy(Empire empire) =>
        InstitutionSystem.GetFeature(empire, FeatureUniversalSuffrage) > 0f;

    public static string GetIdeologyName(PartyIdeology ideology) => LM.Get($"party_ideology_{ideology}");

    // 按文化取名：古代理念各文化线另有说法(西方的经院正统、阿拉伯的教法派……见 CultureDoctrines)，近代理念照旧
    public static string GetIdeologyName(PartyIdeology ideology, string culture) => CultureDoctrines.Name(ideology, culture);

    public static List<FixedFaction> GetParties(Empire empire) =>
        empire?.CoreKingdom?.GetRegime()?.GetPlayerFactions()
            ?.Where(faction => faction != null && faction.IsParty && !faction.Ban).ToList() ?? new List<FixedFaction>();

    public static FixedFaction GetGovernmentParty(Empire empire)
    {
        if (empire?.CoreKingdom == null) return null;
        string onePartyId = empire.data?.constitutional_economy?.one_party_id;
        if (!string.IsNullOrEmpty(onePartyId))
        {
            FixedFaction ruling = GetParties(empire).FirstOrDefault(candidate => candidate.GetID() == onePartyId);
            if (ruling != null) return ruling;
        }
        string primeMinisterParty = ParliamentSystem.HasParliament(empire)
            ? empire.data?.constitutional_economy?.prime_minister_faction_id : null;
        FixedFaction party = GetParties(empire).FirstOrDefault(candidate => candidate.GetID() == primeMinisterParty);
        if (party != null) return party;
        party = empire.CoreKingdom.GetRegime()?.GetDominateFaction();
        return party?.IsParty == true && !party.Ban ? party : null;
    }

    // 理念对某阶层的吸引力(-100~100)：两者在光谱上越近越高
    public static float GetAffinity(PartyIdeology ideology, SocialClass socialClass) =>
        Mathf.Clamp(100f - Vector2.Distance(IdeologyPositions[ideology], ClassPositions[socialClass]) * 0.9f,
            -100f, 100f);

    public static float IdeologyDistance(PartyIdeology a, PartyIdeology b) => Distance(a, b);

    private static float Distance(PartyIdeology a, PartyIdeology b) =>
        Vector2.Distance(IdeologyPositions[a], IdeologyPositions[b]);

    private static PartyIdeology NearestIdeology(Vector2 position, Func<PartyIdeology, bool> filter = null) =>
        IdeologyPositions.Where(pair => filter == null || filter(pair.Key))
            .OrderBy(pair => Vector2.Distance(pair.Value, position)).First().Key;

    private static SocialClass ClassOf(Actor actor) => actor.GetOrCreate().socialClass;

    // 一个人对一个党的亲近：按党的纲领位置(会随选民漂移)，理念六成、阶层利益四成(见 PartyPlatformSystem)
    private static float MemberAffinity(Actor actor, FixedFaction party) =>
        PartyPlatformSystem.VoterAffinity(IdeologyPopulationSystem.Get(actor), ClassOf(actor), party);

    // 同上，按人认(纯净地图下没有实体的党员、数据官员：立场、阶层见 PartyPeople)
    private static float MemberAffinity(PersonView person, FixedFaction party) =>
        person.Body != null ? MemberAffinity(person.Body, party)
            : PartyPlatformSystem.VoterAffinity(PartyPeople.IdeologyOf(person), PartyPeople.ClassOf(person), party);

    #endregion

    #region 年度更新(由 ParliamentSystem.Update 在议会存续时调用)

    public static void Update(Empire empire, ConstitutionalEconomyState state)
    {
        if (!IsActive(empire) || World.world == null) return;
        Regime regime = empire.CoreKingdom.GetRegime();
        // 旧存档：以前政党不进存档，读档后退回了模板派系，却还标着"已改组"——重新改组一次
        if (state.parties_reorganized && !regime.GetPlayerFactions().Any(faction => faction != null && faction.IsParty))
            state.parties_reorganized = false;
        if (!state.parties_reorganized)
        {
            IdeologyPopulationSystem.SeedNewPartyPolitics(empire);
            Reorganize(empire, regime);
            state.parties_reorganized = true;
            RepublicSystem.ApplyFoundingPartyRule(empire);
            state.last_party_update = World.world.getCurWorldTime();
            return;
        }
        if (RepublicSystem.IsTransitioning(empire) || RepublicSystem.HasActiveRevolutionWar(empire)) return;
        if (state.last_party_update >= 0d && Date.getYearsSince(state.last_party_update) < 1) return;
        state.last_party_update = World.world.getCurWorldTime();
        // 党产与执政表现、民调；党代会、两翼、党纪；党际好感与街头(用户 2026-11-10 "政党总感觉是空壳")
        PartyFinanceSystem.Yearly(empire);
        PartyInnerSystem.Yearly(empire);
        PartyRelations.Yearly(empire);

        // 一党制：不再有建党、流动、分合，只看执政党领袖有没有换人
        if (RepublicSystem.IsOneParty(empire))
        {
            // 统一战线：政协友党占比超过上限的(含旧存档)压回去，超出部分归领导党
            empire.CoreKingdom.ClampFactionRatio();
            RepublicSystem.UpdateHeadOfState(empire);
            return;
        }
        // 组党、拉人、党员流动按人认：纯净地图下数据官员与没有实体的党员也算(见 PartyPeople.Politicals)
        List<PersonView> citizens = PartyPeople.Politicals(empire, GetCitizens(empire));
        TryMerge(empire, regime, state);
        TryDissolveDefunct(empire, state);
        TryFoundParty(empire, regime, citizens);
        DriftMembers(empire, citizens);
        TrySplit(empire, regime, state);
        // 纲领往选民挪(见 PartyPlatformSystem)
        if (PublicOpinionSystem.HasCompetitiveElections(empire)) PartyPlatformSystem.Yearly(empire, GetParties(empire), citizens);
        // 各地另立(互保同盟)要等矛盾攒到成熟(见 RevolutionSystem)：以前平时每年也按一点机会凭空另立
        if (!RepublicSystem.TryMassPoliticsTransition(empire) && !RevolutionSystem.InTalks(empire) &&
            RevolutionSystem.Tension(empire) >= RevolutionSystem.RipeAt)
            RepublicSystem.TryRegionalRepublicCoalition(empire);
    }

    // 开放党禁：朝中派系改组为政党，原班人马随之转入
    private static void Reorganize(Empire empire, Regime regime)
    {
        var lines = new List<string>();
        Dictionary<PartyIdeology, int> population = IdeologyPopulationSystem.GetEmpireCounts(empire);
        int totalPopulation = population.Values.Sum();
        HashSet<PartyIdeology> supported = new(population
            .Where(pair => totalPopulation > 0 &&
                           pair.Value >= totalPopulation * IdeologyPopulationSystem.PartyFoundingShare)
            .Select(pair => pair.Key));
        HashSet<PartyIdeology> available = UnlockedIdeologies(empire);
        if (!available.Overlaps(supported))
            supported.Add(population.Where(pair => available.Contains(pair.Key))
                .OrderByDescending(pair => pair.Value).Select(pair => pair.Key)
                .DefaultIfEmpty(PartyIdeology.Conservatism).First());
        List<FixedFaction> factions = regime.GetPlayerFactions()
            .Where(faction => faction != null && !faction.Ban && !faction.IsParty).ToList();
        // 立国即一党专政的共和国(剧本开局的社会主义国家等)：旧派系不各自改组成政党。与立国理念最近的派系就是执政党，
        // 社会主义的统一战线另留中间派、社会主义、共产主义一路的友党，其余并入执政党
        // (以前照样各自改组，实测某社会主义国家开局改出了"保皇党→民政党""军国主义者→保守党"五个党)
        ConstitutionalEconomyState founding = empire.data.constitutional_economy;
        FixedFaction ruling = null;
        if (founding?.is_republic == true && string.IsNullOrWhiteSpace(founding.one_party_id) &&
            RepublicSystem.FoundsOneParty(founding.republic_ideology) && factions.Count > 0)
        {
            Vector2 target = GetPosition(founding.republic_ideology);
            ruling = factions.OrderBy(faction => Vector2.Distance(ReorganizePosition(faction), target))
                .ThenByDescending(faction => faction.CentralRatio).First();
            available.Add(founding.republic_ideology);
            supported.Add(founding.republic_ideology);
            factions.Remove(ruling);
            factions.Insert(0, ruling);
        }
        foreach (FixedFaction faction in factions)
        {
            PartyIdeology ideology = faction == ruling ? founding.republic_ideology
                : NearestIdeology(ReorganizePosition(faction), candidate => available.Contains(candidate) && supported.Contains(candidate));
            if (ruling != null && faction != ruling &&
                (ideology == founding.republic_ideology || !RepublicSystem.UnitedFrontAlly(founding.republic_ideology, ideology)))
            {
                Absorb(empire, regime, ruling, faction);
                continue;
            }
            string originName = faction.Name;
            ConvertToParty(empire, faction, ideology, NewPartyName(empire, ideology));
            faction.OriginFactionName = originName;
            lines.Add(string.Format(LM.Get("party_reorganized_entry"), originName, faction.Name,
                GetIdeologyName(ideology)));
        }
        if (lines.Count == 0) return;
        Record(empire, string.Format(LM.Get("party_reorganized_history"), string.Join(LM.Get("list_separator"), lines)), null);
    }

    // 改组时派系落在光谱上的位置：原来偏向哪些阶层，就落到这些阶层立场的加权中心附近
    private static Vector2 ReorganizePosition(FixedFaction faction)
    {
        FactionClassSystem.EnsureProfile(faction);
        return ClassCenter(faction) ?? Vector2.zero;
    }

    // 派系/政党代表的理念：政党就是它的理念；党禁前的派系按它偏向的阶层落到光谱上最近的理念(与开放党禁时改组的算法一致)
    public static PartyIdeology LeaningOf(FixedFaction faction)
    {
        if (faction == null) return PartyIdeology.Centrism;
        if (faction.IsParty || faction.IsClique || faction.IdeologyChosen) return faction.Ideology;
        if (faction.ClassAffinities == null || faction.ClassAffinities.Count == 0) FactionClassSystem.EnsureProfile(faction);
        // 这是供配色、政治距离等使用的近似立场，不是派系实际信奉的学说。
        // 诸子百家只用于华夏朋党朝堂；游牧等固定派系不能凭阶层坐标被推成黄老、农家、兵家。
        // 所在文化线没有的立场(西方没有宦官……见 CultureDoctrines)也不落上去
        bool schools = CliqueSystem.Applies(faction.Empire);
        string set = CultureDoctrines.SetOf(CultureDoctrines.CultureOf(faction));
        return NearestIdeology(ClassCenter(faction) ?? Vector2.zero,
            ideology => IdeologyFamilies.IsAncient(ideology) && (schools || !IdeologyFamilies.IsSchool(ideology)) &&
                        CultureDoctrines.Has(set, ideology));
    }

    // 派系偏向的各阶层立场的加权中心；没有偏向任何阶层时返回空
    public static Vector2? ClassCenter(FixedFaction faction)
    {
        if (faction?.ClassAffinities == null) return null;
        Vector2 weighted = Vector2.zero;
        float total = 0f;
        foreach (KeyValuePair<SocialClass, float> pair in faction.ClassAffinities.Where(pair => pair.Value > 0f))
        {
            if (!ClassPositions.TryGetValue(pair.Key, out Vector2 position)) continue;
            weighted += position * pair.Value;
            total += pair.Value;
        }
        return total > 0f ? weighted / total : null;
    }

    private static void ConvertToParty(Empire empire, FixedFaction faction, PartyIdeology ideology, string name)
    {
        faction.IsParty = true;
        faction.IsClique = false;
        faction.Ideology = ideology;
        faction.Name = name;
        faction.Type = IdeologyFactionTypes[ideology];
        faction.PartyFoundedAt = World.world.getCurWorldTime();
        faction.EmpireId = empire.getID();
        FactionClassSystem.EnsureProfile(faction);
        foreach (SocialClass socialClass in Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>())
            faction.ClassAffinities[socialClass] = GetAffinity(ideology, socialClass);
        // 诉求换成本理念的诉求
        faction.TemporaryFactionTypesRecord = IdeologyClaims[ideology].ToList();
        faction.TemporaryFactions = faction.ConvertToObjectFromFactionType();
        foreach (TemporaryFaction claim in faction.TemporaryFactions)
        {
            claim.Init(faction);
            claim.ShowAsPlot = false;
        }
        faction.FixMissedTemporaryFactions();
    }

    // A new party needs a real social base and an ideology already available to the culture.
    private static void TryFoundParty(Empire empire, Regime regime, List<PersonView> citizens)
    {
        List<FixedFaction> parties = GetParties(empire);
        // 有议会、没有党禁，却只有一个党：反对派很快结成，门槛只要 OppositionShare、不看冷却
        // (以前照样要等那个理念攒到一成三，实测某国一党独占议会五十年、届届 35/35 席)
        bool lonely = parties.Count == 1 && ParliamentSystem.HasParliament(empire) && !RepublicSystem.IsOneParty(empire);
        if (parties.Count >= MaxParties || !lonely && Random.value > FoundChance) return;
        ConstitutionalEconomyState state = empire.data?.constitutional_economy;
        if (!lonely && state != null && state.party_founded_at >= 0d && Date.getYearsSince(state.party_founded_at) < FoundCooldownYears) return;
        var represented = new HashSet<PartyIdeology>(parties.Select(party => party.Ideology));
        Dictionary<PartyIdeology, int> counts = IdeologyPopulationSystem.GetEmpireCounts(empire);
        int population = counts.Values.Sum();
        if (population == 0) return;
        float share = lonely ? OppositionShare : FoundingShare(parties.Count);
        PersonView founder = citizens
            .Where(person => !PartyPeople.LeadsFaction(person))
            .Where(person => !represented.Contains(PartyPeople.IdeologyOf(person)) &&
                             IsIdeologyUnlocked(empire, PartyPeople.IdeologyOf(person)) &&
                             counts.TryGetValue(PartyPeople.IdeologyOf(person), out int supporters) &&
                             supporters >= population * share)
            .OrderByDescending(person => person.Renown).FirstOrDefault();
        if (!founder.Exists && CityPopulationSystem.AbstractPopulationEnabled)
        {
            // 无小人模式：取支持率达到组党门槛、还没有政党代表的理念里支持者最多的一个，从京师推举发起人
            PartyIdeology? candidate = counts
                .Where(pair => !represented.Contains(pair.Key) && IsIdeologyUnlocked(empire, pair.Key) &&
                               pair.Value >= population * share)
                .OrderByDescending(pair => pair.Value).Select(pair => (PartyIdeology?)pair.Key).FirstOrDefault();
            if (candidate.HasValue) founder = FounderPerson(empire, candidate.Value);
        }
        if (!founder.Exists) return;
        PartyIdeology ideology = PartyPeople.IdeologyOf(founder);
        FixedFaction party = CreateParty(empire, regime, ideology, founder);
        if (state != null) state.party_founded_at = World.world.getCurWorldTime();
        Recruit(party, citizens, FoundRecruits +
            (InstitutionSystem.GetFeature(InstitutionSystem.GetPrimaryCulture(empire),
                IdeologyInstitutionPaths.StageFeature(ideology, 2)) > 0f ? 2 : 0));
        Record(empire, string.Format(LM.Get("party_founded_history"), founder.Name, party.Name,
            GetIdeologyName(ideology)), founder);
    }

    // 发起人按人认(纯净地图下可以没有实体)
    private static FixedFaction CreateParty(Empire empire, Regime regime, PartyIdeology ideology, PersonView founder)
    {
        var party = new FixedFaction
        {
            _id = Guid.NewGuid().ToString(),
            EmpireId = empire.getID(),
            Members = new List<long>(),
            TemporaryFactions = new List<TemporaryFaction>(),
            TemporaryFactionTypesRecord = new List<TemporaryFactionType>(),
            ClaimCatalogVersion = FixedFaction.CurrentClaimCatalogVersion,
            PartyFounderId = founder.Exists ? founder.Id : -1L
        };
        ConvertToParty(empire, party, ideology, NewPartyName(empire, ideology));
        regime.GetPlayerFactions().Add(party);
        empire.CoreKingdom.ReconcileFactionRatios(regime.GetPlayerFactions());
        if (founder.Exists)
        {
            FactionPeople.Join(founder, party);
            party.SetLeader(founder);
        }
        return party;
    }

    // 把立场离新党明显更近的人拉过来(按人认，纯净地图下没有实体的也拉)
    private static void Recruit(FixedFaction party, List<PersonView> citizens, int limit)
    {
        foreach (PersonView person in citizens.Where(person => FactionPeople.FactionOf(person) != party)
                     .OrderByDescending(person => person.Renown).ToList())
        {
            if (limit <= 0) break;
            FixedFaction current = FactionPeople.FactionOf(person);
            if (PartyPeople.IsLeader(current, person)) continue;
            float here = MemberAffinity(person, party);
            float there = current?.IsParty == true ? MemberAffinity(person, current) : -100f;
            if (here - there < SwitchMargin) continue;
            FactionPeople.Join(person, party);
            limit--;
        }
    }

    // 党员流向离自己阶层立场更近的党(党魁不走)
    private static void DriftMembers(Empire empire, List<PersonView> citizens)
    {
        List<FixedFaction> parties = GetParties(empire);
        if (parties.Count < 2) return;
        int switches = 0;
        foreach (PersonView person in citizens.OrderBy(_ => Random.value))
        {
            if (switches >= MaxSwitchesPerYear) break;
            FixedFaction current = FactionPeople.FactionOf(person);
            if (current == null || !current.IsParty || PartyPeople.IsLeader(current, person)) continue;
            FixedFaction best = parties.OrderByDescending(party => MemberAffinity(person, party)).First();
            if (best == current || MemberAffinity(person, best) - MemberAffinity(person, current) < SwitchMargin)
                continue;
            if (Random.value > SwitchChance) continue;
            FactionPeople.Join(person, best);
            switches++;
        }
    }

    // 同理念的党必定合并。弱势政党(议席与得票都不到一成二、成立满三年)每年有机会并入理念相近的较大政党：
    //   基础三成；得票比上届下滑 +两成；与对方同在执政联盟 +一成五；按行政区选举(小党被挤压) +一成；
    //   理念越远越难谈拢(每 10 点距离 -3%)。每年每国最多合并一次
    private static void TryMerge(Empire empire, Regime regime, ConstitutionalEconomyState state)
    {
        List<FixedFaction> parties = GetParties(empire);
        if (parties.Count <= MinimumParties) return;
        float ShareOf(FixedFaction party) => Share(empire, state, party);
        float VoteOf(FixedFaction party) =>
            state?.vote_shares != null && state.vote_shares.TryGetValue(party.GetID(), out float vote) ? vote : ShareOf(party);
        bool Declining(FixedFaction party) =>
            state?.previous_vote_shares != null &&
            state.previous_vote_shares.TryGetValue(party.GetID(), out float before) && VoteOf(party) < before - 0.01f;
        var coalition = new HashSet<string>(ParliamentSystem.GetCoalitionIds(empire));
        bool districts = HasUniversalSuffrage(empire);

        foreach (FixedFaction small in parties.OrderBy(ShareOf).ThenBy(party => party.Count))
        {
            if (PartyBanSystem.IsLeadingParty(empire, small)) continue;
            // 小党至少要存在几年才会被并掉，免得刚成立就被吞
            bool weak = ShareOf(small) < MergeSeatShare && VoteOf(small) < MergeSeatShare &&
                        small.PartyFoundedAt >= 0d && Date.getYearsSince(small.PartyFoundedAt) >= MinYearsBeforeMerge;
            FixedFaction target = parties
                .Where(other => other != small && !other.Ban &&
                                (ShareOf(other) > ShareOf(small) ||
                                 ShareOf(other) == ShareOf(small) && other.Count > small.Count))
                .Where(other => other.Ideology == small.Ideology ||
                                weak && Distance(other.Ideology, small.Ideology) <= MergeDistance)
                .OrderBy(other => Distance(other.Ideology, small.Ideology))
                .ThenByDescending(ShareOf).FirstOrDefault();
            if (target == null) continue;
            if (target.Ideology != small.Ideology)
            {
                float chance = MergeBaseChance + (Declining(small) ? 0.2f : 0f) +
                               (coalition.Contains(small.GetID()) && coalition.Contains(target.GetID()) ? 0.15f : 0f) +
                               (districts ? 0.1f : 0f) - Distance(target.Ideology, small.Ideology) / 330f;
                if (Random.value >= chance) continue;
            }
            bool governing = ParliamentSystem.IsGoverningFaction(empire, small.GetID());
            Absorb(empire, regime, target, small);
            // 并入的党原有的议席随人一起归到新党名下
            foreach (ParliamentSeat seat in state.parliament_seats.Where(seat => seat.faction_id == small.GetID()))
                seat.faction_id = target.GetID();
            empire.CoreKingdom.ClampFactionRatio();
            if (governing) ParliamentSystem.ReelectGovernment(empire);
            Record(empire, string.Format(LM.Get("party_merged_history"), small.Name, target.Name), target.GetLeaderPerson());
            return;
        }
    }

    // 名存实亡的政党自行解散(党员各投立场最近的党，见 DissolveParty)：
    //   · 党员走光了：当即解散；
    //   · 成立满三年、党员不足三人，或得票跌到 3% 以下且没有议席：每年四成机会解散。
    // 执政一方不解散；全国至少保留 MinimumParties 个政党；每年每国最多解散一个
    private const int DefunctMembers = 3;
    private const float DefunctVoteShare = 0.03f;
    private const float DefunctDissolveChance = 0.4f;

    private static void TryDissolveDefunct(Empire empire, ConstitutionalEconomyState state)
    {
        List<FixedFaction> parties = GetParties(empire);
        if (parties.Count <= MinimumParties) return;
        foreach (FixedFaction party in parties.OrderBy(party => party.Count).ToList())
        {
            if (party == null || party.Ban || ParliamentSystem.IsGoverningFaction(empire, party.GetID()) ||
                PartyBanSystem.IsLeadingParty(empire, party)) continue;
            float members = OrganizationSize(empire, party);
            bool settled = party.PartyFoundedAt >= 0d && Date.getYearsSince(party.PartyFoundedAt) >= MinYearsBeforeMerge;
            int seats = state?.parliament_seats?.Count(seat => seat.faction_id == party.GetID()) ?? 0;
            float vote = state?.vote_shares != null && state.vote_shares.TryGetValue(party.GetID(), out float share)
                ? share
                : 1f;
            bool empty = members < 1f;
            bool defunct = settled && (members < DefunctMembers || seats == 0 && vote < DefunctVoteShare);
            if (!empty && (!defunct || Random.value >= DefunctDissolveChance)) continue;
            if (DissolveParty(empire, party)) return;
        }
    }

    private static void Absorb(Empire empire, Regime regime, FixedFaction target, FixedFaction absorbed)
    {
        foreach (PersonView member in PartyPeople.LivingMembers(absorbed))
            FactionPeople.Join(member, target);
        Dictionary<FixedFaction, int> ratios = empire.CoreKingdom.GetOrCreate().FactionRatio;
        if (ratios != null && ratios.TryGetValue(absorbed, out int ratio))
            ratios[target] = (ratios.TryGetValue(target, out int current) ? current : 0) + ratio;
        RemoveParty(empire, regime, absorbed, target);
    }

    // 大党里有声望的人立场与党的理念相去太远 → 率众出走另组新党
    private static void TrySplit(Empire empire, Regime regime, ConstitutionalEconomyState state)
    {
        List<FixedFaction> parties = GetParties(empire);
        if (parties.Count >= MaxParties) return;
        FixedFaction big = parties.Where(party => Share(empire, state, party) >= SplitSeatShare)
            .OrderByDescending(party => Share(empire, state, party)).FirstOrDefault();
        if (big == null) return;
        // 党内一翼坐大、大选失利、党纪松弛都更易分裂；出走的多是那一翼的人(见 PartyInnerSystem)
        if (Random.value > SplitChance * PartyInnerSystem.SplitFactor(big)) return;
        PersonView rebel = PartyPeople.LivingMembers(big)
            .Where(person => !PartyPeople.IsLeader(big, person))
            .Where(person => PartyPeople.IdeologyOf(person) != big.Ideology &&
                             Distance(PartyPeople.IdeologyOf(person), big.Ideology) >= SplitDistance)
            .OrderByDescending(person => PartyPeople.IdeologyOf(person).ToString() == big.WingIdeology)
            .ThenByDescending(person => person.Renown).FirstOrDefault();
        if (!rebel.Exists) return;
        PartyIdeology ideology = PartyPeople.IdeologyOf(rebel);
        if (parties.Any(party => party.Ideology == ideology)) return;
        if (IdeologyPopulationSystem.GetEmpireShare(empire, ideology) <
            IdeologyPopulationSystem.PartyFoundingShare) return;
        FixedFaction party = CreateParty(empire, regime, ideology, rebel);
        // 带走党内立场离新党更近的人
        foreach (PersonView member in PartyPeople.LivingMembers(big).Where(person => !PartyPeople.IsLeader(big, person)))
        {
            if (MemberAffinity(member, party) > MemberAffinity(member, big)) FactionPeople.Join(member, party);
        }
        // 出走的议员带着议席走(跨党)，不留给原党补选
        bool governing = ParliamentSystem.IsGoverningFaction(empire, big.GetID());
        foreach (ParliamentSeat seat in state.parliament_seats.Where(seat => seat.faction_id == big.GetID() && seat.actor_id > 0))
            if (FactionPeople.FactionOf(PartyPeople.Person(seat.actor_id)) == party) seat.faction_id = party.GetID();
        // 执政党分裂：重新确认政府(多数可能已经不保，需要重新组阁)
        if (governing) ParliamentSystem.ReelectGovernment(empire);
        Record(empire, string.Format(LM.Get("party_split_history"), rebel.Name, big.Name, party.Name,
            GetIdeologyName(ideology)), rebel);
    }

    #endregion

    #region 玩家组党 / 解散(按现实逻辑：组党要有发起人和一批同道，解散后党员各投立场最近的党)

    internal const int PlayerMaxParties = 10;

    // The founder must share the ideology of the prospective party.
    // 按人认：纯净地图下数据官员、没有实体的党员也能发起组党
    private static PersonView FindFounder(Empire empire, PartyIdeology ideology) =>
        PartyPeople.Politicals(empire, GetCitizens(empire))
            .Where(person => !PartyPeople.LeadsFaction(person) && PartyPeople.IdeologyOf(person) == ideology)
            .OrderByDescending(person => person.Renown).FirstOrDefault();

    public static bool CanPlayerFound(Empire empire, PartyIdeology ideology, out string reason)
    {
        reason = "";
        if (!IsActive(empire)) { reason = "party_found_inactive"; return false; }
        if (RepublicSystem.IsOneParty(empire)) { reason = "party_found_one_party"; return false; }
        if (!IsIdeologyUnlocked(empire, ideology)) { reason = "party_found_locked"; return false; }
        if (IdeologyPopulationSystem.GetEmpireShare(empire, ideology) < FoundingShare(GetParties(empire).Count))
        { reason = "party_found_insufficient_support"; return false; }
        if (GetParties(empire).Count >= PlayerMaxParties) { reason = "party_found_too_many"; return false; }
        if (!FindFounder(empire, ideology).Exists && !CityPopulationSystem.AbstractPopulationEnabled)
        { reason = "party_found_no_founder"; return false; }
        return true;
    }

    public static FixedFaction PlayerFoundParty(Empire empire, PartyIdeology ideology)
    {
        if (!CanPlayerFound(empire, ideology, out _)) return null;
        PersonView founder = FindFounder(empire, ideology);
        if (!founder.Exists) founder = FounderPerson(empire, ideology);
        if (!founder.Exists) return null;
        Regime regime = empire.CoreKingdom.GetRegime();
        FixedFaction party = CreateParty(empire, regime, ideology, founder);
        Recruit(party, PartyPeople.Politicals(empire, GetCitizens(empire)), FoundRecruits +
            (InstitutionSystem.GetFeature(InstitutionSystem.GetPrimaryCulture(empire),
                IdeologyInstitutionPaths.StageFeature(ideology, 2)) > 0f ? 2 : 0));
        Record(empire, string.Format(LM.Get("party_founded_history"), founder.Name, party.Name,
            GetIdeologyName(ideology)), founder);
        return party;
    }

    // 剧本开局就有的政党(中国国民党、全联盟共产党、立宪政友会)：不看民间理念份额、党数上限，照剧本的名号与党魁立党；
    // 同理念的党已有就改名换党魁。党魁没写(或找不到)就照常推举
    public static FixedFaction ScenarioFoundParty(Empire empire, PartyIdeology ideology, Actor leader, string name)
    {
        Regime regime = empire?.CoreKingdom?.GetRegime();
        if (regime == null || IdeologyFamilies.IsAncient(ideology)) return null;
        FixedFaction party = GetParties(empire).FirstOrDefault(candidate => candidate.Ideology == ideology);
        if (party == null)
        {
            PersonView founder = leader != null ? PersonView.Of(leader) : FindFounder(empire, ideology);
            if (!founder.Exists) founder = FounderPerson(empire, ideology);
            party = CreateParty(empire, regime, ideology, founder);
            Recruit(party, PartyPeople.Politicals(empire, GetCitizens(empire)), FoundRecruits);
        }
        else if (leader != null && party.GetLeader() != leader)
        {
            leader.SetFaction(party);
            party.SetLeader(leader);
        }
        if (leader != null) IdeologyPopulationSystem.Set(leader, ideology);
        if (!string.IsNullOrWhiteSpace(name)) party.Name = name;
        return party;
    }

    // 理念相近的小党自由合并：双方都不超过两成(议席，没有议会看中央占比)、光谱距离在合并范围内
    private const float PlayerMergeMaxShare = 0.2f;

    public static FixedFaction FindMergePartner(Empire empire, FixedFaction party)
    {
        if (party == null || !party.IsParty || party.Ban || RepublicSystem.IsOneParty(empire)) return null;
        ConstitutionalEconomyState state = empire.data.constitutional_economy;
        if (Share(empire, state, party) > PlayerMergeMaxShare) return null;
        return GetParties(empire)
            .Where(other => other != party && Distance(other.Ideology, party.Ideology) <= MergeDistance &&
                            Share(empire, state, other) <= PlayerMergeMaxShare)
            .OrderBy(other => Distance(other.Ideology, party.Ideology))
            .ThenByDescending(other => Share(empire, state, other)).FirstOrDefault();
    }

    // 合并：小的并进大的(沿用大党党名)，党员、议席、中央占比随之转过去；涉及执政党时重新组阁
    public static bool MergeParties(Empire empire, FixedFaction party)
    {
        FixedFaction partner = FindMergePartner(empire, party);
        if (partner == null) return false;
        ConstitutionalEconomyState state = empire.data.constitutional_economy;
        bool partyLarger = Share(empire, state, party) > Share(empire, state, partner) ||
                           Share(empire, state, party) == Share(empire, state, partner) && party.Count >= partner.Count;
        FixedFaction target = partyLarger ? party : partner;
        FixedFaction absorbed = partyLarger ? partner : party;
        bool governing = state != null && (ParliamentSystem.IsGoverningFaction(empire, target.GetID()) ||
                                           ParliamentSystem.IsGoverningFaction(empire, absorbed.GetID()));
        string absorbedName = absorbed.Name;
        Absorb(empire, empire.CoreKingdom.GetRegime(), target, absorbed);
        if (state?.parliament_seats != null)
            foreach (ParliamentSeat seat in state.parliament_seats.Where(seat => seat.faction_id == absorbed.GetID()))
                seat.faction_id = target.GetID();
        empire.CoreKingdom.ClampFactionRatio();
        if (governing) ParliamentSystem.ReelectGovernment(empire);
        Record(empire, string.Format(LM.Get("party_merged_history"), absorbedName, target.Name), target.GetLeaderPerson());
        return true;
    }

    public static bool CanDissolve(Empire empire, FixedFaction party) =>
        party != null && party.IsParty && !party.Ban && GetParties(empire).Count(other => other != party) >= 1;

    // 自行解散：党员按阶层立场加入剩下的政党中最接近的一个(对所有党都没好感的就成无党派)，
    // 议员带着议席转党，原中央占比按转入人数分给接收的党；执政党解散则重新组阁
    public static bool DissolveParty(Empire empire, FixedFaction party)
    {
        if (!CanDissolve(empire, party)) return false;
        Regime regime = empire.CoreKingdom.GetRegime();
        List<FixedFaction> others = GetParties(empire).Where(other => other != party).ToList();
        var received = others.ToDictionary(other => other, _ => 0);
        var movedTo = new Dictionary<long, FixedFaction>();
        foreach (PersonView member in PartyPeople.LivingMembers(party))
        {
            SocialClass socialClass = PartyPeople.ClassOf(member);
            FixedFaction best = others.OrderByDescending(other => other.ClassAffinities[socialClass]).First();
            if (best.ClassAffinities[socialClass] < 0f)
            {
                party.RemoveMember(member.Id);
                FactionPeople.Leave(member);
                continue;
            }
            FactionPeople.Join(member, best);
            received[best]++;
            movedTo[member.Id] = best;
        }
        ConstitutionalEconomyState state = empire.data.constitutional_economy;
        bool wasGoverning = state != null && ParliamentSystem.IsGoverningFaction(empire, party.GetID());
        if (state?.parliament_seats != null)
            foreach (ParliamentSeat seat in state.parliament_seats.Where(seat => seat.faction_id == party.GetID()))
            {
                if (movedTo.TryGetValue(seat.actor_id, out FixedFaction target)) seat.faction_id = target.GetID();
                else seat.actor_id = -1L; // 成了无党派的议员：席位出缺，年度补选
            }
        Dictionary<FixedFaction, int> ratios = empire.CoreKingdom.GetOrCreate().FactionRatio;
        int total = received.Values.Sum();
        if (ratios != null && ratios.TryGetValue(party, out int ratio) && ratio > 0 && total > 0)
            foreach (KeyValuePair<FixedFaction, int> pair in received.Where(pair => pair.Value > 0))
                ratios[pair.Key] = (ratios.TryGetValue(pair.Key, out int current) ? current : 0) +
                                   Mathf.RoundToInt(ratio * (float)pair.Value / total);
        string partyName = party.Name;
        RemoveParty(empire, regime, party);
        empire.CoreKingdom.ClampFactionRatio();
        if (wasGoverning) ParliamentSystem.ReelectGovernment(empire);
        Record(empire, string.Format(LM.Get("party_self_dissolved_history"), partyName), null);
        return true;
    }

    #endregion

    #region 选举(由 ParliamentSystem 调用)

    // 各党得票：有选举权的各阶层人口按理念接近程度分票，再加一点党组织本身的动员力
    public static Dictionary<FixedFaction, float> CountVotes(Empire empire, List<FixedFaction> parties)
    {
        Dictionary<FixedFaction, float> votes = ApplyOpinionSwing(empire, CountVotes(parties, GetCitizens(empire),
            HasUniversalSuffrage(empire), InstitutionSystem.GetPrimaryCulture(empire), CityPopulationSystem.CitiesOf(empire.kingdoms_list)));
        // 全国得票：地方执政多的党多得(见 PartyFinanceSystem.ProvinceFactor；用户 2026-11-10 "政党总感觉是空壳")
        foreach (FixedFaction party in votes.Keys.ToList()) votes[party] *= PartyFinanceSystem.ProvinceFactor(empire, party);
        return votes;
    }

    // 一个行政区里各党的得票(地方选举、省级政治倾向)：只算住在本省的选民
    public static Dictionary<FixedFaction, float> CountProvinceVotes(Empire empire, Kingdom province,
        List<FixedFaction> parties)
    {
        List<Actor> voters = province?.units?.Where(actor => actor != null && !actor.isRekt() && actor.isAlive() &&
                                                            actor.isAdult() && !actor.IsEmperorPerson())
            .ToList() ?? new List<Actor>();
        return ApplyOpinionSwing(empire, CountVotes(parties, voters, HasUniversalSuffrage(empire),
            InstitutionSystem.GetPrimaryCulture(empire), CityPopulationSystem.CitiesOf(new[] { province })));
    }

    // 民意影响选票(见 PublicOpinionSystem)：民意越差执政党越丢票、百姓想要的理念越得票；外国压力撑腰的理念也多拿票
    private static Dictionary<FixedFaction, float> ApplyOpinionSwing(Empire empire,
        Dictionary<FixedFaction, float> votes)
    {
        int level = PublicOpinionSystem.GetLevel(empire);
        FixedFaction governing = GetGovernmentParty(empire);
        bool hasPreferred = PublicOpinionSystem.TryGetPreferred(empire, out PartyIdeology preferred);
        foreach (FixedFaction party in votes.Keys.ToList())
        {
            float factor = 1f;
            if (party == governing) factor *= 1f - 0.1f * level;
            if (hasPreferred && party.Ideology == preferred) factor *= 1f + 0.1f * level;
            factor *= 1f + Mathf.Min(0.2f, PublicOpinionSystem.GetPressure(empire, party.Ideology) / 100f);
            // 民族情绪高涨时，民族主义色彩浓的政党多拿票(见 NationalSentimentSystem)
            factor *= NationalSentimentSystem.VoteFactor(empire, party.Ideology);
            // 竞选花费、地方执政、执政表现(见 PartyFinanceSystem)
            factor *= PartyFinanceSystem.VoteFactor(empire, party);
            votes[party] *= factor;
        }
        return votes;
    }

    private static Dictionary<FixedFaction, float> CountVotes(List<FixedFaction> parties, List<Actor> citizens,
        bool universal, string culture, IEnumerable<City> cities = null)
    {
        var votes = parties.ToDictionary(party => party, _ => 0f);
        if (parties.Count == 0) return votes;
        AddBackgroundVotes(votes, parties, cities, universal);
        // 一票主投最近的党(见 PartyPlatformSystem.SplitVote)
        var affinity = new float[parties.Count];
        var share = new float[parties.Count];
        foreach (Actor citizen in citizens)
        {
            if (!universal && !RestrictedFranchise.Contains(ClassOf(citizen))) continue;
            for (int i = 0; i < parties.Count; i++) affinity[i] = MemberAffinity(citizen, parties[i]);
            PartyPlatformSystem.SplitVote(affinity, share, parties.Count);
            for (int i = 0; i < parties.Count; i++) votes[parties[i]] += share[i];
        }
        var voterIds = new HashSet<long>(citizens.Select(actor => actor.id));
        foreach (FixedFaction party in parties)
        {
            votes[party] += party.AllMembers.Count(actor => actor != null && voterIds.Contains(actor.id)) *
                            OrganisationVotesPerMember;
            if (InstitutionSystem.GetFeature(culture,
                    IdeologyInstitutionPaths.StageFeature(party.Ideology, 1)) > 0f)
                votes[party] *= IdeologyInstitutionPaths.GetProfile(party.Ideology).VoteMultiplier;
        }
        return votes;
    }

    // 无小人模式：背景人口也投票。每个人口组的成年人按本组的理念与阶层，用和实体选民一样的亲和度在各党间分票；
    // 限制选举时只有有选举权的阶层投票
    private const float BackgroundAdultShare = 0.7f;

    private static void AddBackgroundVotes(Dictionary<FixedFaction, float> votes, List<FixedFaction> parties,
        IEnumerable<City> cities, bool universal)
    {
        if (cities == null || !CityPopulationSystem.AbstractPopulationEnabled) return;
        var weights = new float[parties.Count];
        var affinity = new float[parties.Count];
        foreach (City city in cities)
        {
            Data.CityPopulationData data = CityPopulationSystem.Get(city);
            if (data?.groups == null) continue;
            foreach (Data.PopGroup group in data.groups)
            {
                float adults = group.Background * BackgroundAdultShare;
                if (adults <= 0f || !universal && !RestrictedFranchise.Contains(group.social_class)) continue;
                for (int i = 0; i < parties.Count; i++)
                    affinity[i] = PartyPlatformSystem.VoterAffinity(group.ideology, group.social_class, parties[i]);
                PartyPlatformSystem.SplitVote(affinity, weights, parties.Count);
                for (int i = 0; i < parties.Count; i++) votes[parties[i]] += adults * weights[i];
            }
        }
    }

    // ---- 政党组织规模(无小人模式) ----
    // 实体党员很少(只有名人)，按实体党员算，政党会被误判"名存实亡"、代表大会席位近乎随机。
    // 组织规模 = 实体党员 + 背景人口中本党理念支持者户数的 VirtualMemberShare(同理念的几个党平分)
    private const float VirtualMemberShare = 0.05f;

    public static float OrganizationSize(Empire empire, FixedFaction party)
    {
        // 党员按人认(纯净地图下连没有实体的)
        float members = PartyPeople.LivingMembers(party).Count;
        if (!CityPopulationSystem.AbstractPopulationEnabled || empire == null) return members;
        float supporters = 0f;
        foreach (City city in CityPopulationSystem.CitiesOf(empire.kingdoms_list))
        {
            Data.CityPopulationData data = CityPopulationSystem.Get(city);
            if (data?.groups == null) continue;
            float perSlot = CityPopulationSystem.PeoplePerSlot(city);
            foreach (Data.PopGroup group in data.groups)
                if (group.ideology == party.Ideology) supporters += group.Background * 0.7f / perSlot;
        }
        int sameIdeology = Math.Max(1, GetParties(empire).Count(other => other.Ideology == party.Ideology));
        return members + supporters * VirtualMemberShare / sameIdeology;
    }

    // 找不到实体发起人时(无小人模式)，从京师人口里推举一位该理念的读书人
    public static Actor SpawnFounder(Empire empire, PartyIdeology ideology)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled) return null;
        City capital = empire?.CoreKingdom?.capital;
        Actor founder = capital == null ? null : CityPopulationSystem.SpawnScholar(capital);
        if (founder != null) IdeologyPopulationSystem.Set(founder, ideology);
        return founder;
    }

    // 同上，按人：纯净地图下从京师背景人口记一位该理念的读书人入谱(不生成实体，见 PartyPeople.RecruitScholar)，
    // 别的无小人模式照 SpawnFounder
    public static PersonView FounderPerson(Empire empire, PartyIdeology ideology)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled) return default;
        if (PureMapMode.Enabled) return PartyPeople.RecruitScholar(empire?.CoreKingdom?.capital, ideology);
        return PersonView.Of(SpawnFounder(empire, ideology));
    }

    // 普选后按行政区选举：每个行政区(帝国内的一国)按人口分得议席(至少 1 席)，区内按得票用顿特法分给各党。
    // 返回每一席的 (政党, 行政区 id)。
    public static List<(FixedFaction party, long district)> AllocateDistrictSeats(Empire empire,
        List<FixedFaction> parties, int seats)
    {
        var result = new List<(FixedFaction, long)>();
        if (parties.Count == 0 || seats <= 0) return result;
        List<Actor> citizens = GetCitizens(empire);
        // 行政区人口：实体选民 + 背景人口(无小人模式)
        List<(Kingdom kingdom, List<Actor> voters, float population)> districts = empire.kingdoms_hashset
            .Where(kingdom => kingdom != null && !kingdom.isRekt())
            .Select(kingdom =>
            {
                List<Actor> voters = citizens.Where(actor => actor.kingdom == kingdom).ToList();
                float background = CityPopulationSystem.AbstractPopulationEnabled
                    ? CityPopulationSystem.CitiesOf(new[] { kingdom }).Sum(CityPopulationSystem.GetBackgroundTotal)
                    : 0f;
                return (kingdom, voters, population: voters.Count + background);
            })
            .Where(district => district.population > 0f)
            .OrderByDescending(district => district.population).ThenBy(district => district.kingdom.id).ToList();
        if (districts.Count == 0) return result;

        // 每区先给 1 席(区比席多时只给人口最多的那几个区)，剩下的按人口最大余额法分
        var districtSeats = districts.ToDictionary(district => district.kingdom, _ => 0);
        foreach (var district in districts.Take(seats)) districtSeats[district.kingdom] = 1;
        int remaining = seats - districtSeats.Values.Sum();
        if (remaining > 0)
        {
            float population = districts.Sum(district => district.population);
            var remainders = new List<(Kingdom kingdom, float remainder)>();
            int assigned = 0;
            foreach (var district in districts)
            {
                float quota = district.population / population * remaining;
                int whole = (int)Math.Floor(quota);
                districtSeats[district.kingdom] += whole;
                assigned += whole;
                remainders.Add((district.kingdom, quota - whole));
            }
            foreach (var item in remainders.OrderByDescending(item => item.remainder).Take(remaining - assigned))
                districtSeats[item.kingdom]++;
        }

        foreach (var district in districts)
        {
            int count = districtSeats[district.kingdom];
            if (count <= 0) continue;
            Dictionary<FixedFaction, float> votes = ApplyOpinionSwing(empire, CountVotes(parties, district.voters,
                true, InstitutionSystem.GetPrimaryCulture(empire), CityPopulationSystem.CitiesOf(new[] { district.kingdom })));
            foreach (FixedFaction party in parties) votes[party] *= PartyFinanceSystem.DistrictFactor(empire, party, district.kingdom.id);
            // 顿特法：每次把一席给"得票 / (已得席位 + 1)"最大的党
            var won = parties.ToDictionary(party => party, _ => 0);
            for (int i = 0; i < count; i++)
            {
                FixedFaction winner = parties.OrderByDescending(party => votes[party] / (won[party] + 1))
                    .ThenBy(party => party.GetID()).First();
                won[winner]++;
                result.Add((winner, district.kingdom.id));
            }
        }
        return result;
    }

    // 改制后的国号后缀：本文化给这个理念配的后缀词库 → 通用词库
    public static string PickCountrySuffix(Empire empire, PartyIdeology ideology)
    {
        // 国号后缀词库照风俗文化(旧制犹存不改口径，见 InstitutionSystem.GetCustomsCulture)
        List<string> pool = CountrySuffixPool(InstitutionSystem.GetCustomsCulture(empire), ideology);
        if (pool.Count == 0) return LM.Get("republic_default_suffix");
        // 跟政制结构走(用户 2026-12-20)：单一制不取联邦、合众国一类，联邦制取联邦一类，邦联取邦联(见 GovernmentForm)
        return GovernmentForm.FitSuffix(pool, GovernmentForm.SuffixStructure(empire, ideology), count => Random.Range(0, count)) ??
               pool[Random.Range(0, pool.Count)];
    }

    // 国号后缀词库：本文化 Party.suffix_groups 配的词库(可写"别的文化:词库名") → PartyNames/Suffix<理念>.csv
    public static List<string> CountrySuffixPool(string culture, PartyIdeology ideology) =>
        GetCultureNamePool(culture, ideology, party => party.suffix_groups, "Suffix");

    // 选后：中央占比按议席比例重算；连续两届没有议席的党解散
    public static void AfterElection(Empire empire, Dictionary<FixedFaction, int> allocation, int totalSeats)
    {
        Regime regime = empire.CoreKingdom.GetRegime();
        List<FixedFaction> parties = GetParties(empire);
        Dictionary<FixedFaction, int> ratios = empire.CoreKingdom.GetOrCreate().FactionRatio;
        if (ratios != null && totalSeats > 0)
        {
            foreach (FixedFaction party in parties)
                ratios[party] = Mathf.RoundToInt((allocation.TryGetValue(party, out int seats) ? seats : 0) * 100f / totalSeats);
            empire.CoreKingdom.ClampFactionRatio();
        }
        foreach (FixedFaction party in parties)
        {
            party.ZeroSeatElections = allocation.TryGetValue(party, out int seats) && seats > 0 ? 0 : party.ZeroSeatElections + 1;
            if (party.ZeroSeatElections < DissolveAfterZeroSeatElections || GetParties(empire).Count <= MinimumParties ||
                PartyBanSystem.IsLeadingParty(empire, party)) continue;
            Record(empire, string.Format(LM.Get("party_dissolved_history"), party.Name), null);
            RemoveParty(empire, regime, party);
        }
        // 丢了三成以上议席的党临时开党代会追责(见 PartyInnerSystem)
        PartyInnerSystem.AfterElection(empire, allocation, empire.data?.constitutional_economy?.previous_seat_counts);
    }

    #endregion

    #region 工具

    // 一党制下被解散的政党(见 PartyBanSystem.Close)：党员成为无党派，政党从格局中移除
    public static void DisbandParty(Empire empire, FixedFaction party)
    {
        Regime regime = empire?.CoreKingdom?.GetRegime();
        if (regime == null || party == null) return;
        RemoveParty(empire, regime, party);
    }

    // 剧本已立好各党(见 ScenarioModernPolitics.Settle)：政体模板里的派系(文官派、武官派、皇权派……)成员并进执政党、派系撤掉，
    // 记作已改组——以前头一回政党更新把它们改组成一串保守主义小党，还记一笔"党禁开放，朝中各派改组为政党"(用户 2026-11-10"为什么会开党禁")
    internal static void FoldScenarioFactions(Empire empire, FixedFaction ruling)
    {
        Regime regime = empire?.CoreKingdom?.GetRegime();
        ConstitutionalEconomyState state = empire?.data?.constitutional_economy;
        if (regime == null || state == null || ruling == null) return;
        if (!state.parties_reorganized) IdeologyPopulationSystem.SeedNewPartyPolitics(empire);
        foreach (FixedFaction faction in regime.GetPlayerFactions().Where(faction => faction != null && !faction.IsParty && faction != ruling).ToList())
        {
            List<PersonView> members = PartyPeople.LivingMembers(faction);
            RemoveParty(empire, regime, faction, ruling);
            foreach (PersonView member in members) FactionPeople.Join(member, ruling);
        }
        state.parties_reorganized = true;
        state.last_party_update = World.world.getCurWorldTime();
    }

    // successor：并入的目标党(一党制下领导党被并入时由它接任领导党)
    private static void RemoveParty(Empire empire, Regime regime, FixedFaction party, FixedFaction successor = null)
    {
        // 清掉党员身上记的党(没有实体的党员清扩展数据，见 ClearMemberFaction)
        foreach (long memberId in party.Members.ToList())
            party.ClearMemberFaction(memberId);
        party.Members.Clear();
        regime.GetPlayerFactions().Remove(party);
        empire.CoreKingdom.ReconcileFactionRatios(regime.GetPlayerFactions());
        PartyBanSystem.OnPartyRemoved(empire, party, successor);
    }

    private static List<Actor> GetCitizens(Empire empire) =>
        empire.getUnits().Where(actor => actor != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
                                         !actor.IsEmperorPerson()).ToList();

    // 政党实力占比(0~1)：有议会按议席，没有议会按中央占比
    private static float Share(Empire empire, ConstitutionalEconomyState state, FixedFaction party)
    {
        int total = state?.parliament_seats?.Count ?? 0;
        if (ParliamentSystem.HasParliament(empire) && total > 0)
            return state.parliament_seats.Count(seat => seat.faction_id == party.GetID()) / (float)total;
        return party.CentralRatio / 100f;
    }

    private static void Record(Empire empire, string content, Actor actor)
    {
        empire.RecordHistory(directContent: content, actorId: actor?.id ?? empire.EmperorPerson.Id,
            kingdomId: empire.CoreKingdom.id);
        actor?.RecordPersonalHistory(content, "party_politics");
        if (EventRecorder.ShowRoutine(empire)) TranslateHelper.LogEventMessage(content, empire.CoreKingdom);
    }

    // 同上，按人(没有实体的人记进族谱生平)
    private static void Record(Empire empire, string content, PersonView person)
    {
        if (person.Body != null)
        {
            Record(empire, content, person.Body);
            return;
        }
        bool known = person.Exists && person.Id > 0;
        empire.RecordHistory(directContent: content, actorId: known ? person.Id : empire.EmperorPerson.Id,
            kingdomId: empire.CoreKingdom.id);
        if (known) person.Note(content, "party_politics");
        if (EventRecorder.ShowRoutine(empire)) TranslateHelper.LogEventMessage(content, empire.CoreKingdom);
    }

    // 党名：本文化给这个理念配的词库 → 通用词库 → 理念名+党；已被占用的名字不重复用
    // 政党的默认名(派系详情"默认名"，见 FactionEditor)：本文化这一理念的党名库里取一个没用过的
    internal static string DefaultPartyName(Empire empire, PartyIdeology ideology) => NewPartyName(empire, ideology);

    private static string NewPartyName(Empire empire, PartyIdeology ideology)
    {
        var used = new HashSet<string>(empire.CoreKingdom.GetRegime().GetPlayerFactions()
            .Where(faction => faction != null).Select(faction => faction.Name));
        // 党名词库照风俗文化(见 InstitutionSystem.GetCustomsCulture)
        List<string> pool = GetNamePool(InstitutionSystem.GetCustomsCulture(empire), ideology);
        List<string> free = pool.Where(name => !used.Contains(name)).ToList();
        if (free.Count > 0) return free[Random.Range(0, free.Count)];
        string baseName = pool.Count > 0 ? pool[Random.Range(0, pool.Count)]
            : string.Format(LM.Get("party_name_fallback"), GetIdeologyName(ideology));
        string name = baseName;
        for (int i = 2; used.Contains(name) && i < 100; i++)
            name = string.Format(LM.Get("party_name_duplicate"), baseName, i);
        return name;
    }

    private static List<string> GetNamePool(string culture, PartyIdeology ideology)
    {
        string root = Path.Combine(ModClass._declare.FolderPath, "Locales", "Cultures");
        if (!string.IsNullOrEmpty(culture) &&
            OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out Setting setting) &&
            setting?.Party?.groups != null &&
            setting.Party.groups.TryGetValue(ideology.ToString(), out string group) &&
            !string.IsNullOrWhiteSpace(group))
        {
            List<string> names = ReadNames(Path.Combine(root, $"Culture_{culture}", $"{culture}{group}.csv"));
            if (names.Count > 0) return names;
        }
        return ReadNames(Path.Combine(root, "PartyNames", $"Party{ideology}.csv"));
    }

    // 按文化取某类理念称呼的词库：本文化 Party 配置里 select 指向的词库(可写"别的文化:词库名"引用别的文化)，
    // 没配或词库为空时用 PartyNames/<fallbackPrefix><理念>.csv
    public static List<string> GetCultureNamePool(string culture, PartyIdeology ideology,
        Func<PartySetting, Dictionary<string, string>> select, string fallbackPrefix)
    {
        string root = Path.Combine(ModClass._declare.FolderPath, "Locales", "Cultures");
        List<string> pool = new List<string>();
        if (!string.IsNullOrEmpty(culture) &&
            OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out Setting setting) && setting?.Party != null &&
            select(setting.Party) is Dictionary<string, string> groups &&
            groups.TryGetValue(ideology.ToString(), out string group))
            pool = GetCultureWordPool(culture, group);
        if (pool.Count == 0) pool = ReadNames(Path.Combine(root, "PartyNames", $"{fallbackPrefix}{ideology}.csv"));
        return pool;
    }

    // 文化包里某个词库的全部词条：词库名写"别的文化:词库名"时读那个文化文件夹里的词库
    public static List<string> GetCultureWordPool(string culture, string group)
    {
        if (string.IsNullOrWhiteSpace(culture) || string.IsNullOrWhiteSpace(group)) return new List<string>();
        string owner = culture;
        int split = group.IndexOf(':');
        if (split > 0)
        {
            owner = group.Substring(0, split).Trim();
            group = group.Substring(split + 1).Trim();
        }
        string root = Path.Combine(ModClass._declare.FolderPath, "Locales", "Cultures");
        return ReadNames(Path.Combine(root, $"Culture_{owner}", $"{owner}{group}.csv"));
    }

    private static List<string> ReadNames(string path)
    {
        if (!File.Exists(path)) return new List<string>();
        return (OnomasticsHelper.getKeysFromPath(path) ?? new List<string>())
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => LM.Get(key)).Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
    }

    #endregion
}
