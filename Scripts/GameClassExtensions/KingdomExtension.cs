using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Compatibility;
using HarmonyLib;
using NCMS.Extensions;
using UnityEngine;
using Random = System.Random;

namespace EmpireCraft.Scripts.GameClassExtensions;

public class TemporaryPushProgress
{
    // 地方推诉求花的名望：按月扣，每月 2、一年 24。以前每月整扣 50(常量名写着每年，实际每月扣，一年 600)，推满 100 点
    // 要二十到一百个月，名望改身份年入(君主一年二十到一百)后根本推不动(用户 2026-11-10 "名望开销也可以调整")
    public const int InfluenceCostPerMonth = 2;
    public const int InfluenceCostPerYear = InfluenceCostPerMonth * 12;
    public const int SupportBaseMoneyCost = 50;
    public bool StartedToPushTf = false;
    public TemporaryFactionType TfType = TemporaryFactionType.供养宗室;
    public int Progress = 0;
    public long pusher = -1L;
    // 推动者的族谱身份(2026-12-02 君主改纯数据：推动的国君多半没有实体，落成、并回会换人物编号，照族谱身份跟上；旧档 -1)
    public long pusher_identity = -1L;
    public List<(double date, long actor, int duration)> Supporters = new  List<(double, long, int)>();
    public double StartTimestamp = -1L;
    public TemporaryFaction PendingClaim;
    public static int CalcPolicyProgressAdd(double p, int currentProgress)
    {
        int add;

        if (p < 200) add = 1;
        else if (p < 400) add = 2;
        else if (p < 700) add = 3;
        else if (p < 1000) add = 4;
        else add = 5;

        // 接近封顶时减速，防止后期涨太快
        if (currentProgress >= 90) add = Math.Min(add, 1);
        else if (currentProgress >= 75) add = Math.Min(add, 2);
        else if (currentProgress >= 60) add = Math.Min(add, 3);

        return add;
    }
    /// <summary>
    /// 获取发起人
    /// </summary>
    /// <returns></returns>
    public Actor GetPusher()
    {
        return GetPusherPerson().Body;
    }

    // 推动者这个人(成员国的国君，多半没有实体，见 KingdomRulers)：名望、政绩、派系都按人读
    public PersonView GetPusherPerson()
    {
        if (pusher <= 0 && pusher_identity <= 0) return default;
        PersonView person = PersonView.Of(pusher, pusher_identity);
        if (!person.Alive) return default;
        if (person.Identity != null && person.Identity.id > 0) pusher_identity = person.Identity.id;
        if (person.Id > 0) pusher = person.Id;
        return person;
    }

    // 推动者的国：他君临的那个成员国
    private static Kingdom RealmOf(PersonView person) => KingdomRulers.RealmOf(person);

    private static FixedFaction FactionOf(PersonView person) =>
        person.Body != null ? person.Body.GetFaction() : FactionPeople.FactionOf(person, RealmOf(person)?.GetEmpire());
    /// <summary>
    /// 为当前诉求添加支持者
    /// </summary>
    /// <param name="supporter">支持者</param>
    /// <param name="duration">持续时间/年</param>
    public void AddSupporter(Actor supporter, int duration)
    {
        if (supporter == null || supporter.isRekt() || duration <= 0 || supporter.id == pusher) return;
        Supporters ??= new List<(double date, long actor, int duration)>();
        if (Supporters.Any(s => s.actor == supporter.id)) return;
        this.Supporters.Add((World.world.getCurWorldTime(), supporter.id, duration));
    }
    public bool HasSupporter(Actor supporter)
    {
        return supporter != null && Supporters.Any(s => s.actor == supporter.id);
    }
    public void Stop()
    {
        StartedToPushTf = false;
        Progress = 0;
        pusher = -1L;
        pusher_identity = -1L;
        StartTimestamp = -1L;
        Supporters?.Clear();
        PendingClaim = null;
    }
    /// <summary>
    /// 开始推动
    /// </summary>
    /// <param name="pActor"></param>
    public void StartToPush(Actor pActor, TemporaryFactionType tfType) => StartToPush(PersonView.Of(pActor), tfType);

    public void StartToPush(PersonView person, TemporaryFactionType tfType)
    {
        if (StartedToPushTf || !IsLocalPusher(person)) return;
        Kingdom realm = RealmOf(person);
        var faction = FactionOf(person);
        var template = faction?.TemporaryFactions?.Find(tf => tf != null && tf.type == tfType);
        if (faction == null || faction.Ban || template == null || !template.Active || !template.canBePushByLocal ||
            template.CountDown > 0 || template.IsStarted()) return;
        var request = template.Clone(faction);
        request.SetEmpire(realm.GetEmpire());
        request.SetKingdom(realm);
        request.pusherType = MetaType.Kingdom;
        if (!request.CheckLocalCondition(realm) || !request.CheckTarget()) return;
        PendingClaim = request;
        Supporters = new List<(double date, long actor, int duration)>();
        pusher = person.Id;
        pusher_identity = person.Identity?.id ?? -1L;
        TfType = tfType;
        StartTimestamp = World.world.getCurWorldTime();
        StartedToPushTf = true;
        Progress = 0;
    }
    /// <summary>
    /// 推动诉求
    /// </summary>
    /// <param name="pActor"></param>
    public void Push(Actor pActor)
    {
        if (pActor?.id == pusher) PushOneMonths();
    }
    public int ConsumeInfluenceAndCalcAdd(Actor actor) => ConsumeInfluenceAndCalcAdd(PersonView.Of(actor));

    // 按人扣名望(没有实体的国君扣族谱里记的名望，见 PersonView.AddRenown)
    public int ConsumeInfluenceAndCalcAdd(PersonView person)
    {
        if (!person.Alive || person.Renown < InfluenceCostPerMonth) return 0;
        person.AddRenown(-InfluenceCostPerMonth);
        return CalcPolicyProgressAdd(person.GetIdentity()?.TotalPerformance ?? 0, Progress);
    }

    public int PushOneMonths()
    {
        if (!StartedToPushTf) return 0;
        if (!ValidateRequest()) { Stop(); return 0; }
        if (Progress >= 100) { Execute(); return 0; }
        if (StartTimestamp >= 0 && Date.getMonthsSince(StartTimestamp) < 1) return 0;
        int totalAdd = 0;
        PersonView pusherPerson = GetPusherPerson();
        totalAdd += ConsumeInfluenceAndCalcAdd(pusherPerson);
        Empire pusherEmpire = RealmOf(pusherPerson)?.GetEmpire();
        FixedFaction pusherFaction = FactionOf(pusherPerson);

        Supporters ??= new List<(double date, long actor, int duration)>();
        for (int i = Supporters.Count - 1; i >= 0; i--)
        {
            var record = Supporters[i];
            // 支持者按人认(纯净地图下落成办事的人租约过了就并回人口，并回后照旧算数，见 CourtBodies)
            PersonView supporter = PersonView.Of(record.actor, -1L);
            if (!supporter.Exists || !supporter.Alive || record.duration <= 0 ||
                supporter.Kingdom?.GetEmpire() != pusherEmpire ||
                FactionOf(supporter) != pusherFaction || supporter.Id == pusher)
            {
                Supporters.RemoveAt(i);
                continue;
            }

            // duration is in years; the contribution itself is monthly.
            if (Date.getYearsSince(record.date) >= record.duration)
            {
                Supporters.RemoveAt(i);
                continue;
            }
            if (Date.getMonthsSince(record.date) < 1 || Progress + totalAdd >= 100) continue;
            totalAdd += ConsumeInfluenceAndCalcAdd(supporter);
        }

        Progress = Math.Min(100, Progress + totalAdd);
        StartTimestamp = World.world.getCurWorldTime();
        if (Progress >= 100)
        {
            Execute();
        }
        return totalAdd;
    }

    public void Execute()
    {
        if (!StartedToPushTf || Progress < 100) return;
        if (!ValidateRequest()) { Stop(); return; }
        PersonView pPusher = GetPusherPerson();
        Kingdom kingdom = RealmOf(pPusher);
        var faction = FactionOf(pPusher);
        var claim = faction.TemporaryFactions.Find(tf => tf != null && tf.type == TfType);
        var empire = kingdom.GetEmpire();
        if (empire.RunningTemporaryFaction?.IsStarted() == true || claim.IsStarted() || claim.CountDown > 0) return;
        var factions = empire.CoreKingdom?.GetRegime()?.GetPlayerFactions();
        if (factions == null || factions.Any(f => f?.TemporaryFactions?.Any(tf => tf?.IsStarted() == true) == true)) return;
        if (claim.ShowAsPlot && EmpireCraft.Scripts.GeneralSystems.Decisions.Schemes.Busy(empire.EmperorPerson)) return;
        claim.SetEmpire(empire);
        claim.SetKingdom(kingdom);
        claim.pusherType = MetaType.Kingdom;
        claim.TargetID = PendingClaim.TargetID;
        claim.TargetType = PendingClaim.TargetType;
        claim.Start();
        if (claim.IsStarted()) Stop();
    }

    // 诉求天平页(用户 2026-11-10 "推动诉求也要加天平页面")：推动者这个月能加几点(按政绩分档，近满减速)、
    // 名望够不够付这个月、照眼下的名望还要几个月推满(不计以后的年入；推不满时 months = -1)
    public (int add, int performance, bool affordable, int months) Outlook()
    {
        PersonView actor = GetPusherPerson();
        if (!StartedToPushTf || !actor.Alive) return (0, 0, false, -1);
        double performance = actor.GetIdentity()?.TotalPerformance ?? 0;
        int add = CalcPolicyProgressAdd(performance, Progress);
        int had = actor.Renown;
        int renown = had, progress = Progress, months = 0;
        while (progress < 100 && months < 1200)
        {
            if (renown < InfluenceCostPerMonth) { months = -1; break; }
            renown -= InfluenceCostPerMonth;
            progress += CalcPolicyProgressAdd(performance, progress);
            months++;
        }
        return (add, (int)performance, had >= InfluenceCostPerMonth, months);
    }

    public static bool IsLocalPusher(Actor actor) => actor != null && !actor.isRekt() && IsLocalPusher(PersonView.Of(actor));

    public static bool IsLocalPusher(PersonView person)
    {
        if (!person.Alive) return false;
        // 成员国的国君按人认(君主改纯数据的国里君主多半没有实体，见 KingdomRulers)
        var kingdom = KingdomRulers.RealmOf(person);
        var empire = kingdom?.GetEmpire();
        return empire != null && !empire.isRekt() && kingdom != empire.CoreKingdom &&
            !kingdom.isInWarWith(empire.CoreKingdom);
    }

    private bool ValidateRequest()
    {
        PersonView actor = GetPusherPerson();
        if (!IsLocalPusher(actor) || PendingClaim == null || PendingClaim.type != TfType) return false;
        Kingdom realm = RealmOf(actor);
        var faction = FactionOf(actor);
        var template = faction?.TemporaryFactions?.Find(tf => tf != null && tf.type == TfType);
        if (faction == null || faction.Ban || template == null || !template.Active || !template.canBePushByLocal ||
            PendingClaim.factionID != faction.GetID() || PendingClaim.EmpireID != realm.GetEmpire().id ||
            PendingClaim.KingdomID != realm.id) return false;
        return PendingClaim.CheckLocalContinue(realm) && PendingClaim.CheckContinue() && PendingClaim.CheckTarget();
    }

    public static void TrySubmitReadyRequests(Empire empire)
    {
        foreach (var request in empire.kingdoms_list.Where(k => k != null && !k.isRekt() && k != empire.CoreKingdom)
            .Select(k => k.GetOrCreate().PushProgress).Where(p => p != null && p.StartedToPushTf && p.Progress >= 100)
            .OrderBy(p => p.StartTimestamp).ThenBy(p => p.pusher).ToList())
        {
            request.Execute();
            if (empire.RunningTemporaryFaction?.IsStarted() == true) return;
        }
    }

    public override string ToString ()
    {
        var text = $"\n正在推进: {TfType.ToString()} | 进度: {Progress.ToString()}%";
        if (StartedToPushTf) return text;
        return "";
    }
}
public static class KingdomExtension
{
    public static readonly SemaphoreSlim _sem = new SemaphoreSlim(Environment.ProcessorCount);
    public class KingdomExtraData: ExtraDataBase
    {
        // 不在帝国里的国家对本文化科技的采纳(见 TechnologySystem.RealmHasTech)
        public EmpireCraft.Scripts.Data.RealmTechState realm_tech;
        // 独立王国/部落自己推的制度改革(简化朝堂，见 InstitutionRealm)；没推过为空，用到时补全(InstitutionSystem.EnsureRealmState)
        public EmpireCraft.Scripts.Data.InstitutionEmpireState institution_state;
        // 不在帝国里的王国的公司轻账(见 CompanyRealm)；没有商号、公司时为空
        public EmpireCraft.Scripts.Data.CompanyLedger company_ledger;
        public long EmpireID = -1L;
        public double TimestampEmpire = -1L;
        public double TimestampBeFeifed = -1L;
        // 上次遭劫掠的时间(五年内不再遭劫，见 TempFac_劫掠)
        public double raided_at = -1d;
        // 上次诸子分帐的时间(见 NomadAppanageSystem)
        public double nomad_split_at = -1d;
        // 草原压力、盟主威望、岁币互市的记录(见 NomadRaidSystem)；没有劫掠传统的国家为空
        public EmpireCraft.Scripts.Data.SteppeState steppe;
        // 穿越政体(见 TransmigrantSystem)：元老院席位、执委会主席任期、阶段与出版指导小组；别的国家为空
        public EmpireCraft.Scripts.Data.TransmigrantState transmigrant;
        public bool ShouldSerializetransmigrant() => transmigrant != null;
        // 国旗的王朝、五德与错开号(见 KingdomFlagSystem)；没挂过生成旗的国家为空
        public EmpireCraft.Scripts.Data.FlagState flag_state;
        public bool ShouldSerializeflag_state() => flag_state != null;
        // 历年城数，变了才记(国史页画曲线用，见 NationAnnals.YearlyMarks)
        public List<EmpireCraft.Scripts.Data.CityMark> city_marks;
        public bool ShouldSerializecity_marks() => city_marks is { Count: > 0 };
        // 殖民地(见 ColonySystem)：宗主国、总督府还是特许公司、总督、离心；不是殖民地的为空
        public EmpireCraft.Scripts.Data.ColonyState colony;
        public bool ShouldSerializecolony() => colony != null;
        // 宗主国下回派殖民船的时间、在途殖民船的目的地块与抵达时间(见 ColonySystem.Voyage)
        public double colonial_voyage_at = -1d;
        public int colonial_voyage_zone = -1;
        public double colonial_voyage_arrive = -1d;
        // 关税同盟：并入了哪个大国的市场(见 CommodityMarketSystem)；-1 没有
        public long market_union_leader_id = -1L;
        // 通商政策(市场领衔国定，TradePolicy 的序号，见 CommodityMarketSystem)、上次定政策的时间(AI 每二十年看一次)
        public int market_policy;
        public double market_policy_at = -1d;
        // 国号合不合本国文化已经核对过(见 NameCultureRepair)：只在立国、或旧档头一次核对，以后文化变了国号也不改
        public bool name_culture_checked;
        // 外交界面的好感修正(神力所为，见 DiplomacyActions)：对方国家编号 → 修正值
        public Dictionary<long, int> god_opinion;
        public bool ShouldSerializegod_opinion() => god_opinion != null && god_opinion.Count > 0;
        // 剧本开局的旧谊、宿怨(见 DiplomacyActions.ApplyScenario)：对方国家编号 → 修正值，从开局起六十年内淡去
        public Dictionary<long, int> history_opinion;
        public bool ShouldSerializehistory_opinion() => history_opinion != null && history_opinion.Count > 0;
        public double history_opinion_at = -1d;
        // 水土(见 ShuiTuSystem)：游牧离草的起始时间(-1 = 不在离草；旧档没有这项，从第一次结算起算)、已记入史书的离草档位、
        // 不服水土的旱地城已记入史书的最高档位、上次走出路的时间
        public double shuitu_offgrass_since = -1d;
        public int shuitu_offgrass_tier;
        public int shuitu_unfit_tier;
        public double shuitu_outlet_at = -1d;
        // 改从游牧分出来的游牧成员、附庸(宗主更替逢乱时易散)：分出来的时间；-1 = 不是
        public double shuitu_nomadized_at = -1d;
        // 水土出路改的政体(封建化、本族定居、整国游牧化)：记下以免制度同步按文化改回去；-1 = 没改过
        public int shuitu_regime = -1;
        // 按新规矩(附近有游牧)整国游牧化的：读档改回只管没有这个记号的旧档国家(见 ShuiTuSystem.RevertUnfounded)
        public bool shuitu_nomad_justified;
        // 埃米尔世袭(或以世袭成员身份第一次被看到)的时间：世袭满十五年才可能割据(见 EmirateSystem)；-1 = 不是世袭的埃米尔
        public double emirate_hereditary_at = -1d;
        // 分裂进程里割据(见 SchismSystem，用户 2026-10-21 选"先割据后独立")：割据起始时间与所属帝国；-1 = 没割据。
        // 割据的成员仍在帝国里、地图颜色不变，但不向中央缴税、不随征、不奉诏；进程化解或收场时清掉
        // 近代国家成员的自主度(见 ModernAutonomySystem)：-1 还没定档，0 直辖、1 地方实力派、2 割据；
        // years 连着过线的年数(往上正、往下负)，score 去年的离心，since 定这一档的时刻
        public int autonomy_tier = -1;
        public int autonomy_years;
        public float autonomy_score;
        public double autonomy_since = -1d;
        // 邦联成员自有军队(见 ConfederationSystem)：邦联时给直辖成员开了兵，不再是邦联时收回
        public bool confederal_armed;
        public double schism_breakaway_at = -1d;
        public long schism_breakaway_empire_id = -1L;
        // 去留冷却(见 MembershipCooldown)：神力从哪个帝国、哪位宗主放出，何时；神力拉入哪个帝国、归哪位宗主，何时；
        // 最近一次离开的帝国与时间(不论何因)。-1 = 没有
        public long manual_release_empire_id = -1L;
        public long manual_release_lord_id = -1L;
        public double manual_release_at = -1d;
        public long manual_join_empire_id = -1L;
        public long manual_join_lord_id = -1L;
        public double manual_join_at = -1d;
        public long left_empire_id = -1L;
        // 本国(帝国连同成员)见过的最多城数：丢了一半算被逼得没退路(见 ScenarioEventSystem.Desperate)
        public int peak_realm_cities;
        // 剧本定下的朝贡从什么时候起(见 StartToTaken：ScriptedTributeYears 年内不因国力坐大脱离)
        public double scripted_tribute_at = -1d;
        // 奉表归附进了这个帝国(顺、西归南明，见 ScenarioEventSystem.Submit)：在这个帝国里不再用原来的国号，按都城称呼
        public long submitted_empire_id = -1L;
        // 傀儡国(见 PuppetStateSystem)：主国编号、立为傀儡的时间；-1 = 不是傀儡
        public long puppet_master_id = -1L;
        public double puppet_since = -1d;
        // 傀儡政权奉行的理念(PartyIdeology 的名字)：跟着主国执政党走(见 PuppetStateSystem.MasterIdeology)
        public string puppet_ideology = "";
        // 流亡政府(见 ExileGovernmentSystem)：东道国、流亡起始、占领者；待收复的旧城(城编号)；
        // 还都的时间(exile_returned_at，还都后的收复期内盟友打回来的旧城照样交还)
        public long exile_host_id = -1L;
        public double exile_since = -1d;
        public long exile_enemy_id = -1L;
        public List<long> exile_city_ids;
        public double exile_returned_at = -1d;
        // 剧本定下的君主国(英、意、泰、伪满……)与傀儡：共和革命的机会减半(见 StateModernization.RevolutionChance)
        public bool scenario_monarchy;
        // 剧本的地方实力派(民国的晋绥、桂系……)：现代国家的成员却保留军队与财政，行政改划不拆它的地盘(见 ScenarioModernPolitics)
        public bool scenario_autonomy;
        // 剧本写明的属地、宗主国不在图上(东亚半幅里的葡属澳门、英属香港……)：不算本天下的地方武装(见 WarlordEraSystem.Dependent)
        public bool scenario_dependent;
        // 剧本写明的主权国家(1950 的朝鲜半岛两国、东欧诸国)：都城虽在别国的天下里，也不算那个天下的地方武装，
        // 不随"统一""易帜"并进去(见 WarlordEraSystem.IsLocalHolder)
        public bool scenario_sovereign;
        // 这样的属地在剧本里的地名("简体|英文|繁体")：独立后用它起名(见 ColonySystem.ReleaseAbsent)
        public string scenario_place = "";
        // 帝国核心：行政区称"路"(宋、金。用户 2026-12-11 "宋朝是路，唐朝是道")。三省六部阶段的地方称谓照宋制改：路、京畿路、转运使、知县、知府
        // (见 DynastyNaming.NamingStage)；剧本开局按本国行政区名设(见 WorldMapScenario.QueueAfterLoad)
        public bool circuit_lu;
        // 剧本给的简称("简体|英文|繁体")：属地国号"某属某地"的那个"某"(见 ColonySystem.Abbrev)
        public string country_abbrev;
        // 立国出身(见 StateModernization)：1 从共和国分出、共和派起事或剧本按文化立(本文化已废君就能一立国即现代政体)；
        // 2 从君主国割据自立；0 旧档或别的途径立的(照本文化的君主政体)
        public int modern_origin;
        // 近代立国(见 StateModernization.MarkFounding/OnLeftEmpire)：从现代政体分出，或起事、离开时母国已是近代国家——
        // 不照本文化的君主政体立成公国、伯爵领、苏丹国，立成现代国家。剧本搭局不记；旧档为 false
        public bool modern_founding;
        // 明君开明新政(见 StateModernization.TryRevolution)：推行新政的君主编号，一朝只推一次；旧档为 0
        public long enlightened_reform_ruler;
        // 独立君主国的立宪阶梯(见 StateModernization.TryRevolution)：0 专制、1 钦定宪法(君主仍握大权)、2 责任内阁；旧档 0
        public int kingdom_constitution;
        // 独立君主国的共和风潮(见 StateModernization.TryRevolution)：逐年积累 0~100；风潮已起、提示过了
        public float revolution_tension;
        public bool revolution_warned;
        // 革命打成僵局后自立的那一块(见 RevolutionSystem.OnPeace)：组建政府时算革命建立的政府
        public bool revolutionary_seat;
        public double left_empire_at = -1d;
        // 和约(见 WarGoalSystem)：被迫开港与谁通商、从何时起(二十年)；被谁扶立为君、何时(二十年内两国互不开战)
        public long trade_treaty_partner_id = -1L;
        public double trade_treaty_at = -1d;
        public long installed_by_kingdom_id = -1L;
        public double installed_at = -1d;
        // 宗教(见 ReligionConversionSystem、ReligiousPersecution)：君主率国皈依的时间、上次迫害或驱逐异教的时间
        public double religion_converted_at = -1d;
        public double persecution_at = -1d;
        public long HeirID = -1L;
        // 储君的族谱身份编号(2026-12-01 立储不落成)：储君按人认，可以是地图上没有实体的族谱人(虚拟族人)，即位时才落成。
        // 有实体的储君两样都记；旧档只有 HeirID，读储君时补上(见 GetHeirPerson)
        public long heir_identity = -1L;
        // 上次记入日志的接班人(族谱身份编号)：同一人反复复查不再重复记"已选定接班人"
        public long logged_heir_identity = -1L;
        // 军团(见 CorpsSystem)与番号计数
        public List<EmpireCraft.Scripts.Data.CorpsData> corps;
        public int corps_serial;
        // 各编号范围用到的最大番号(见 FormationSystem)：单调递增，部队解散了号也不重用
        public Dictionary<string, int> formation_serials;
        // 舰队(见 NavySystem)与番号计数
        public List<EmpireCraft.Scripts.Data.FleetData> fleets;
        public int fleet_serial;
        // 钦定储君(见册立储君)：仍在世、可继位、还是先君子嗣时越过继承法次序
        public long designated_heir_id = -1L;
        // 钦定储君的族谱身份编号：没有实体的族谱人也能钦定(秘密立储按才具暗定，见 LateImperialSystem)；读写走 DesignateHeir 等
        public long designated_heir_identity = -1L;
        // 封国受朝廷册封的世子(族谱身份编号，-1 = 没有)、上次请封被驳回的时间(见 FiefHeirSystem)
        public long heir_invested_identity = -1L;
        public double heir_refused_at = -1d;
        // 剧本点名的继承名单(见 ScenarioEventSystem 的 heir)：优先于继承法，头一位还能继位的就是储君。
        // 2026-12-01 第 6 期起按族谱身份记(scripted_heir_identities，名单上的人可以是没有实体的族谱人，即位时才落成)；
        // scripted_heirs 留作单位编号表：名单上眼下在地图上的人(见 SyncScriptedHeirs)，旧档只有它(读名单时按单位编号认回族谱身份)，
        // Layer/Empire.cs、PartialEnfeoffment 照旧按它认
        public List<long> scripted_heirs;
        public List<long> scripted_heir_identities;
        // 天下朝贡(见 TianxiaSystem.Tribute)：仰慕哪个天下的共主而来朝(主核心编号)；-1 = 不是
        public long tianxia_tributary_lead = -1L;
        // 子天下之国已改称帝国(近代，或成了主天下以外国家的从属，见 SubTianxia)：此后照华夏称谓，不再称王、不再来朝
        public bool sub_tianxia_imperial;
        // 已入主哪个主天下(天下标识，空 = 没有)；是按地设的子天下出身；本土的主法理(见 SubTianxia.Standing)
        public string sub_tianxia_entered = "";
        public bool sub_tianxia_by_land;
        public long sub_tianxia_home = -1L;
        // 主天下的朝廷上回定都在哪片帝国法理：日后播迁到按地设的子天下(蜀汉退守滇池)仍是主天下的一家；-1 = 没记
        public long sub_tianxia_main_seat = -1L;
        // 扶它称帝、脱离朝贡的列强与从何时起(见 SubTianxia.Severance)；-1 = 没有
        public long sub_tianxia_sponsor = -1L;
        public double sub_tianxia_sponsored_at = -1d;
        // 主天下正统王朝赐的国号(五种语言一串)与受赐的宗族，君主换了别家收回(见 SubTianxia.Bestow)；空 = 没有
        public string bestowed_name = "";
        public long bestowed_clan = -1L;
        // 子天下之国不肯向主天下的共主称臣；正被哪一国问罪；宗主派驻掌兵的官(人物编号)。见 SubTianxia
        public bool defiant;
        public long chastised_by = -1L;
        public long resident_id = -1L;
        // 藩国自有朝堂(见 VassalCourt)：这一国的帝国是藩国的朝堂(子天下之国不记)；霸府时局里所奉的朝廷(-1 = 没有另立朝堂)；
        // 所奉的年号、从哪年算起、出自哪个朝廷(-1 = 那个朝廷没了，沿用末代年号)、是不是异族王朝的；"有某"尊称里的朝号；上次入京述职
        public bool vassal_court;
        // 战国诸侯立朝堂时的爵位(国家类别名，见 ZhouEraSystem.PeerageOffice)
        // 诸侯出身的国家用哪一国的官名(见 DynastyNaming.KeepStateOffices)；空＝不分国别
        public string state_offices = "";
        public string court_rank = "";
        public long served_empire = -1L;
        public string era_name = "";
        public double era_since = -1d;
        public long era_lord = -1L;
        public bool era_foreign;
        public string bound_to = "";
        public double audience_at = -1d;
        // 下一位君主怎么继的位(废立、兵变、争位，见 PrinceStruggleSystem.Note)：新君即位时写进纪年
        public string succession_note = "";
        public long succession_note_actor = -1L;
        // 同上，按族谱身份记(没有实体的储君即位落成后单位编号换了，按身份认)
        public long succession_note_identity = -1L;
        // 正在闹大饥荒(三成以上的城连荒两年，见 FamineUnrestSystem)
        public bool great_famine;
        // 灾年轮次(见 DisasterSystem；按政权，帝国记在核心王国)：上次判定、上次中灾以上、上次大灾、上次作为政权被看到的时间；
        // -1 = 还没计(旧档、新国从第一次看到时起算，不补灾)
        public double disaster_last_roll = -1d;
        public double disaster_last_mid = -1d;
        public double disaster_last_major = -1d;
        public double disaster_seen = -1d;
        // 饥民军(见 LandEconomySystem.StartFamineRebellion)：接壤的连荒城可以入伙
        public bool is_famine_rebellion;
        // 自定义地图色(#RRGGBB，空为原版颜色，见 CustomColorSystem)
        public string custom_color = "";
        public int Level = 2;
        [JsonIgnore]
        public Regime regime;
        public RegimeType regimeType;
        public bool regime_manually_selected;
        // 政体对象不进存档(性能考虑)，读档时按模板重建；但派系/政党是游戏中逐渐形成的(改组、组党、改名、
        // 党员归属、议席与执政联盟都按派系 id 记录)，单独存一份，读档重建政体时还原(见 LoadRegime)
        public List<FixedFaction> saved_factions;
        public RegimeType saved_factions_regime;
        // 政体选项(外交权、兵权、选官方式、税级、供养中央军……)也随王国一起存，读档重建政体时还原(见 LoadRegime)。
        // 以前不存，读一次档全部回到模板默认：律令制默认有外交权、科举选任，州郡、封国全被判成军府
        public Dictionary<string, int> saved_regime_options;
        public RegimeType saved_regime_options_type;
        // 存的税级是哪一种编号：0 旧四级，Regime.TaxScaleVersion 七级(见 TaxLevel)
        public int saved_tax_scale;
        // 本国自定的基础税率(0.01~1，见 KingdomTax)；-1 = 没定过，照帝国的或默认
        public float own_tax_rate = -1f;
        // 野战军饷按月开票的尾数(见 CorpsSystem.PayUpkeep)
        public double corps_upkeep_carry;
        // 战时多出来的军饷的月结尾数(见 CorpsSystem.PayUpkeep，记"战争开支")
        public double corps_war_carry;
        // 关押着的降兵；待降兵的名声 -100~100(见 CorpsSystem.Prisoners)
        public List<PrisonerLot> prisoners;
        public float captive_fame;
        public bool ShouldSerializeprisoners() => prisoners is { Count: > 0 };
        public bool ShouldSerializecaptive_fame() => captive_fame != 0f;
        // 军令(见 CorpsCommandSystem)：集中固守的本国城、集中攻打的敌城；-1 = 没有
        public long command_hold_city = -1L, command_attack_city = -1L;
        public bool ShouldSerializecommand_hold_city() => command_hold_city >= 0;
        public bool ShouldSerializecommand_attack_city() => command_attack_city >= 0;
        // 就近动员(见 WarScopeSystem)：吃紧升级(0 就近、1 扩大、2 举国)、连续没吃紧的月数、为哪几场仗出征
        public int war_mobilization_level;
        public int war_calm_months;
        // 战事吃紧了几个月(吃紧加一、缓和减一，见 WarScopeSystem.MonthTick)
        public int war_pressure_months;
        // 攻不动：打出去的仗的战果(本国城数 ×1000 + 占着的敌方地块数)到过的最高数、连续几个月没再创新高(见 WarScopeSystem.Stalled)
        public int war_gain_peak;
        public int war_stall_months;
        public List<long> expedition_wars;
        // 从远处点来、合成一股的各支远征军(只记在帝国核心国上，见 ExpeditionSystem)
        public List<EmpireCraft.Scripts.Data.ExpeditionArmy> expeditions;
        // 集结成一路、拜了主将的各支大军(见 HostCommand)；收了场还没论功的仗(见 WarHonors)。都只记在帝国核心国上
        public List<EmpireCraft.Scripts.Data.HostArmy> war_hosts;
        public List<EmpireCraft.Scripts.Data.WarHonorCase> war_honor_cases;
        // 出师先集结(见 WarMuster)：朝议定下要打的国、哪天定的、仗的名目与目标(开战时照此定)、集结的兵不够看已扩大范围
        public long muster_target_id = -1L;
        public double muster_since = -1d;
        public int muster_war_type = -1;
        public int muster_goal = -1;
        public bool muster_goal_locked;
        public bool muster_announce;
        public bool muster_wide;
        // 开战后的善后由发起的那一处自己做(见 WarMuster.Declare 的 after)；集结期间每月按哪道闸看还打不打(WarMuster.Gate)；不许不战而降
        public bool muster_custom;
        public int muster_gate;
        public bool muster_no_deter;
        // 定策时已经在同几国交战(这以后多出来的才算被打上门)
        public int muster_foes;
        // 战后结算(见 WarSettlement)：这一国打输了、还没了结的仗
        public List<EmpireCraft.Scripts.Data.WarSettlementData> settlements;
        // 察觉邻国大军集结、预先设防的时间(见 CityPopulationSystem.Alert、FrontSystem.Forewarned)
        public double forewarned_at = -1d;
        // 质子(见 HostageSystem)：送去为质的人、在哪一国为质、哪年送的、质子回国即位的时间
        public long hostage_actor_id = -1L;
        // 质子的族谱身份编号(2026-12-01 质子按人认)：送质不落成，没有实体的储君、子女也能入质；人并回人口照样在质。
        // 旧档只记了单位编号(hostage_actor_id)，读质子时按编号认回补上(见 HostageSystem.Hostage)
        public long hostage_identity = -1L;
        public long hostage_holder_id = -1L;
        public double hostage_since = -1d;
        public double hostage_crowned_at = -1d;
        // 战时统帅(见 WarCommandSystem)：人与官名的本地化键(拜将时按时代、文化、战争性质定下)
        public long war_commander_id = -1L;
        public string war_commander_title = "";
        // 粮草官、就地征粮截止时间、上月军粮需求与缺口(见 LogisticsSystem)
        // 战国时离开帝国的周诸侯：所属周室(帝国 id，见 ZhouEraSystem.SphereOf)
        public long zhou_sphere_id = -1L;
        // 原始政体的部落奉谁为共主(部落联盟帝国 id，帝国之外的独立之国，见 TribalFissionService.OverlordOf)
        public long tribal_overlord_id = -1L;
        // 奉这个共主为共主的时间(共事年数定爵，见 TribalFissionService.Enfeoff)；-1 = 旧档，按读档后第一次看到时算
        public double tribal_submitted_at = -1d;
        // 并入周室时按资历定下的爵位(KingdomType 名，见 ZhouEraSystem.SeniorPeerage)；空 = 照政体配置
        public string tribal_peerage = "";
        // 年度会盟(见 TribalAssemblySystem)：共主上次会盟的时间、会过几次；共事部落的记录对应哪个共主、上次来朝的时间、
        // 连续不朝的次数(两次以上为不臣)
        public double tribal_assembly_held_at = -1d;
        public int tribal_assembly_count;
        public long tribal_assembly_lord_id = -1L;
        public double tribal_attended_at = -1d;
        public int tribal_missed_assemblies;
        public long war_quartermaster_id = -1L;
        public string war_quartermaster_title = "";
        public double forage_until = -1d;
        // 上次结算行政控制力的时间(见 AdministrativeControlSystem)
        public double admin_pass_at = -1d;
        // 直辖容量与过度扩张(见 AdministrativeControlSystem)：直辖城数、容量、超出比例(0 = 未超，1 = 超出一倍及以上)
        public int admin_direct_cities;
        public int admin_capacity;
        public float admin_overextension;
        // 西方帝国成员国的党派：0 无 / 1 教皇党 / 2 皇帝党(见 PapacySystem)
        public int papal_party;
        // 帝国的特殊成员：0 普通诸侯 / 1 帝国自由城市 / 2 教会诸侯(主教领)(见 HolyRomanSystem.Members)
        public int hre_estate;
        // 行省阶段归太子的第二直隶：属于哪个帝国(-1 = 不是，见 MultiCapitalSystem)
        public long zhili_empire_id = -1L;
        // 奉诏迁都定下的都城(君主亲自发起的决议，见 RulerDecrees)：都城还是这座城时，主封号同步不把它迁回封号首府
        public long decreed_capital = -1L;
        // 随保护同盟离开封建制帝国：保护人、保护约起始(三十年)、离开的帝国(见 HolyRomanSystem.Decline)
        public long hre_protector_id = -1L;
        public double hre_protected_at = -1d;
        public long hre_protected_from_id = -1L;
        // 上月军饷欠发的比例、禁军不奉诏是否已记(见 PalaceArmySystem)
        public float corps_pay_shortfall;
        // 连着几个月军饷欠发(欠一成半以上)；见 CorpsSystem.PayUpkeep
        public int corps_unpaid_months;
        public bool palace_refusal_logged;
        public float war_food_need;
        public float war_food_short;
        public KingdomType kingdomType = KingdomType.default_country_post;
        public string core_name = "";
        public string core_name_source = "";
        // Player-facing overrides are kept separate so clearing them restores automatic naming.
        public string custom_country_name = "";
        public string custom_country_prefix = "";
        public string custom_country_suffix = "";
        // 简称：地图铭牌和平时提到的国名，全称仍是国号加后缀(澳宋：全称大宋澳洲行在，简称澳宋帝国)；改国号时清掉
        public string custom_country_short_name = "";
        // 改制共和后按执政理念取的国号后缀(玩家自定义命名优先)
        public string ideology_country_suffix = "";
        // 国号后缀已按现行文化词库核对过(词库更新后，旧国号不在新词库里的重新挑一次)
        public int ideology_suffix_pool_version;
        // 未组建政府的华夏系势力的称呼：按哪个理念抽的(-1 = 还没抽)、抽中历史名称池的第几个(-1 = 用理念通称)
        public int non_government_label_ideology = -1;
        public int non_government_label_pick = -1;
        // 临时政府称呼同理：按哪个理念抽的、抽中词库第几个
        public int provisional_label_ideology = -1;
        public int provisional_label_pick = -1;
        // Stable EmpireCraft culture key selected from the founder/ruler's current Culture.
        public string realm_culture = "";
        // 旧制犹存(见 LegacyInstitutionSystem)：改从文明等级更低的文化后仍沿用的制度所属文化；空 = 与国家文化相同(旧档没有这项，照空)
        public string institution_culture = "";
        // 这份旧制是主动易俗时留下的(作罢时进世界日志)；法理同化等自然改俗留下的只记史书
        public bool institution_culture_by_reform;
        // 王族：存档只记宗族 ID，运行时按 ID 取族谱里的那一个(见 GetSpecificClan)。
        // 以前整个宗族对象(含全部族人与生平)随王国再存一遍，存档里每个王国一份副本、读档后还与族谱脱节
        public long kingdom_specific_clan_id = -1L;
        [JsonIgnore] public SpecificClan kingdomSpecificClan;
        // 旧存档：读进来的整个宗族对象只取 ID
        [JsonProperty("kingdomSpecificClan")]
        private SpecificClan LegacyKingdomSpecificClan
        {
            set { if (value != null && kingdom_specific_clan_id < 0) kingdom_specific_clan_id = value.id; }
        }
        public long Money = 0;
        public TreasuryData treasury;
        public int tax_corruption_carry;
        public StateSettlementData settlement;
        // 国家粮仓(见 GranarySystem)：存粮与上次结算损耗的时间
        public float granary;
        public double granary_last_spoil = -1d;
        public long CenterArmID = -1L;
        [JsonIgnore]
        public Task<(Actor, string)> CalcTask;
        //拥有法理
        public long MainTitle = -1L;
        // Prevent the same automatic de jure-capital correction from flooding history.
        public long last_logged_title_capital_title = -1L;
        public long last_logged_title_capital_city = -1L;
        //王国已经确立的法理随王位继承，不依赖现任国王的个人继承关系。
        public List<long> RealmTitles = new List<long>();
        //国家创建时的随机名称；失去或尚未取得法理时恢复使用。
        public string initial_random_name = "";
        //律令制行政区受托管理的法理范围，不代表头衔所有权。
        public long AdministrativeTitle = -1L;
        // 本行政区的文化同化任务。目标文化与发布任务时的帝国作为快照保存；
        // 旧档若只有 bool 标记，CultureService 会按当前帝国文化自动迁移。
        public bool cultural_assimilation_duty = false;
        public long cultural_assimilation_empire_id = -1L;
        public string cultural_assimilation_target_culture = "";
        public double cultural_assimilation_started_timestamp = -1d;
        //想要索取的法理
        public List<long> WantedTitle = new List<long>();
        public int IndependentValue = 50;
        public bool is_need_to_choose_heir = false;
        public double corruption_rate = 0.0f;
        // 弃核(见 NuclearDoctrineSystem)：迫于大国压力放弃核武器、停止相关研究；正被制裁
        public bool nuclear_renounced;
        public double nuclear_renounced_at = -1d;
        public bool nuclear_sanctioned;
        // 独立王国的苛政(见 HarshRuleSystem；帝国成员按帝国结算)
        public float harsh_burden;
        public string harsh_main_cause = "";
        // 独立王国的积弊(见 RealmStrain)：-1 还没结算过(旧档)；从哪年起算、上次结算、满额是什么时候、当时的君主是哪个宗族
        public float realm_strain = -1f;
        public double realm_strain_since = -1d, realm_strain_at = -1d, realm_strain_full_at = -1d;
        public long realm_strain_house = -1L;
        // 独立王国的徭役与大兴土木(见 CorveeSystem；帝国成员记在帝国)：工役累计、其中的大工程、上次结算衰减的时间
        public float corvee_load;
        public float grand_works;
        public double corvee_updated = -1d;
        public double last_exam_timestamp = -1L;
        public bool isFactionRebelling = false;
        public bool isLocalRebelling = false;
        // 最近一次在「不奉诏」战争中抗诏得胜的时间，此后三十年封国自主更高。
        public double investiture_defiance_victory_timestamp = -1d;
        // 称帝筹备：所走的正统路线、开始时间、开始时同文化比自己强的国家数(用于判定"被超过")。
        public EmpireFormationRoute empire_formation_route = EmpireFormationRoute.None;
        public double empire_formation_started_timestamp = -1d;
        // 天下大势(见 UnificationSystem)：开始统一战争的时间、统一完成的时间(-1 没有)
        public double unify_since = -1d;
        public double unified_at = -1d;
        // 统一战争的胜仗今年记了多少(见 UnifyMerit)；没打过为空
        public EmpireCraft.Scripts.Data.UnifyMeritState unify_merit;
        public bool ShouldSerializeunify_merit() => unify_merit != null;
        // 争的是哪个天下、统一的是哪个天下(空：旧档，见 UnificationSystem.AdoptRealms)；占比上回有进展时是多少、哪一年
        public string unify_realm = "";
        public string unified_realm = "";
        public float unify_mark;
        public double unify_mark_at = -1d;
        // 区域霸业(见 UnificationSystem.Hegemony)：称雄一方起于何时(-1 不是霸主)、在哪个天下、霸域里的法理
        public double sway_since = -1d;
        public string sway_realm = "";
        public List<long> sway_titles;
        public bool ShouldSerializesway_titles() => sway_titles?.Count > 0;
        // 剧本定下的入主(世界地图后金入关称大清，见 CompositeEmpireService.ScriptedConquestName)：入主华夏时的国号、据有即算入关的城
        public string scripted_conquest_name = "";
        // 汉化的行政区名(剧本的都护府：安西、北庭……，"简体|英文|繁体"；用户 10-30 "把他作为一个汉化的行政区，独立后可以恢复
        // 自己的法理名字")：还是 admin_empire 这个帝国的律令制行政区时，国名照"这个名 + 政区类型"(都护府；admin_back 不为空时用它，
        // 如长史府)；离了这个帝国就照都城所在的王国法理起名(见 AdministrativeFront、EmpireLeave)，请降复服回来仍用它
        public string admin_name = "";
        public string admin_back = "";
        public long admin_empire = -1L;
        public long scripted_conquest_city_id = -1L;
        // 这一回是同一家第二次统一(以前统一过，见 UnificationSystem.GraceYearsOf)：开国气象只给 RepeatGraceYears 年
        public bool unify_repeat;
        // 分封制下的小乱(见 PettyRebellion)：原主国家与起事时间(-1 不是)
        public long petty_rebel_origin = -1L;
        public double petty_rebel_since = -1d;
        public int empire_formation_stronger_rivals = 0;
        // 筹备开始时的城数与都城(兵败失威只算丢了都城或三成以上的城，见 EmpireFormationService.OnWarLost)
        public int empire_formation_start_cities = 0;
        public long empire_formation_start_capital = -1L;
        // 最近一次称帝失败的时间(五年冷却)与最近一次大败的时间(筹备期间大败即失败)。
        public double empire_formation_failed_timestamp = -1d;
        public double empire_formation_lost_war_timestamp = -1d;
        // 对某个新帝国称帝不服而记仇：好感下降量随时间在二十年内线性恢复。
        public long proclamation_grudge_empire_id = -1L;
        public double proclamation_grudge_timestamp = -1d;
        public int proclamation_grudge_strength = 0;
        // 封国国王去世时记下其个人身份(原版会先清空国王)，推恩令据此找到他的儿子们。
        public long last_king_identity_id = -1L;
        // 行省为主也有封授的封地(附庸王国、亲王封地、行省制汗国的兀鲁思，见 PartialEnfeoffment)：附庸王国、亲王封地国王绝嗣就并为行省/辖区
        public bool partial_grant;
        // 上一任君主的族谱身份(所有王国都记，无小人模式下从虚拟族谱里找继承人用)
        public long last_ruler_identity_id = -1L;
        // 本封国历代国君已用过的谥字(尽量不重复)
        public List<string> posthumous_used = new List<string>();
        // 战争赔款(见 WarReparationsSystem)：败方按月付给胜方
        public List<EmpireCraft.Scripts.Data.WarReparation> war_reparations = new List<EmpireCraft.Scripts.Data.WarReparation>();
        // 岁供(争夺资源之战的和约，见 ResourceTributeSystem)
        public List<EmpireCraft.Scripts.Data.ResourceTribute> resource_tributes = new List<EmpireCraft.Scripts.Data.ResourceTribute>();
        // 国债(见 StateDebtSystem)：各笔借款、最近一次违约时间
        public List<EmpireCraft.Scripts.Data.StateBond> state_bonds = new List<EmpireCraft.Scripts.Data.StateBond>();
        public double state_debt_default_at = -1d;
        // 本国士兵数的历史峰值：只有"曾经有过军队、后来打光"的国家才会兵力崩溃、望风归降。
        public int peak_warriors = 0;
        // 共主联盟：城邦共主去世后，入盟城邦跟随盟主城邦(这个 id)的新君主；
        // 封建共主去世后，按长幼分给这个王国的继承人(分割继承)。
        public long union_leader_kingdom_id = -1L;
        public long union_partition_heir_id = -1L;
        // 共主继承人按族谱身份记(2026-12-01 第 5 期)：君主去世时只记人、不落成，即位那一刻才落成复核(见 PersonalUnionService)；
        // 旧档与即位检查只记了单位编号的照单位编号认
        public long union_partition_heir_identity = -1L;
        // 记下继承人的那位先君(族谱身份)：记下的继承人即位时落成复核不过，按他的子女长幼顺延
        public long union_heir_parent_identity = -1L;
        // 凭血缘新得这一国的共主(族谱身份)：他身后头一回传位不拆，随长子女；上一回是随哪位共主身故一并传下来的(那就不算新得)
        public long union_blood_ruler = -1L;
        public long union_passed_from = -1L;
        // 西方恶名(攻占别国的城累加、每年衰减)与反霸同盟(本国加入的、针对哪国，何时)，见 WesternRealm
        public float west_infamy;
        // 上回年度结算见到的君主(族谱身份；见 WesternRealm.YearlySuccessions，看换没换君)
        public long west_ruler_key = -1L;
        // 西方各文化的传位(见 WesternThrones)：上回照本家规矩定的继承法、别处改过(从此不动)；眼下的君主与他何时即位；
        // 哪位先君的空位问过了；不改国号入主的君主；僭称皇帝的一国：争的哪一国、哪座都城、哪场仗、起事时的城
        public int west_law = -1;
        public bool west_own_law;
        public long west_throne_ruler = -1L;
        public double west_throne_since = -1d;
        public long west_vacancy_checked = -1L, west_seated = -1L;
        public long west_claim_of = -1L, west_claim_seat = -1L, west_claim_war = -1L;
        public List<long> west_claim_cities;
        // 西方雄主一席(见 WesternRealm.YearlyConquerorSeat)：点中的君主(族谱身份；-1 = 不是)、本国上一位雄主何时身后
        public long west_conqueror_ruler = -1L;
        public double west_conqueror_ended = -1d;
        // 这位雄主何时起的(他在位时收服的附庸，身后脱离)
        public double west_conqueror_since = -1d;
        // 西方一代只取一块王国法理(见 WesternRealm.MayTake)：哪位君主(族谱身份)、取的哪一块；-1 = 还没取
        public long west_take_ruler = -1L;
        public long west_take_title = -1L;
        // 分封制之国上回年度结算见到的君主(族谱身份；见 ZhouSuccession.Yearly，看换没换君)
        public long zhou_ruler_key = -1L;
        // 华夏之国握过的王国法理(法理 id → 最后一回握着的时间；见 HuaxiaClaims，故土之名)
        public Dictionary<long, double> held_titles;
        public long west_coalition_against = -1L;
        public double west_coalition_since = -1d;
        // 共主日久(见 WesternRealm)：本国与别国同奉一君从何时起、经历了几位共主、上一位共主
        public double union_shared_since = -1d;
        public int union_shared_reigns;
        public long union_shared_ruler = -1L;
        // 西方帝号等级(见 WesternTitles)：0 王国、1 诸王之王、2 帝国；算过没有；不足现等级从何时起(满宽限才降)
        public int west_rank;
        public bool west_rank_known;
        // 剧本开局即持普世之名的(神圣罗马，见 WorldMapScenario.Hallow)：建国就定为帝国，得名后清掉
        public bool west_destined_emperor;
        // 王朝称帝、雄主自行加冕、何时称的帝(-1 = 开局就是或不知道)，见 WesternTitles
        public bool west_dynastic, west_self_crowned;
        public double west_emperor_since = -1d;
        // 最近一次对外大胜、大败(见 ModernEmpires.OnWarEnded；-1 = 没有)
        public double foreign_victory_at = -1d, major_defeat_at = -1d;
        public double west_rank_short_since = -1d;
        // 日耳曼人东迁本国已经记过一笔(见 WesternSpheres)
        public bool west_settlers_came;
        // 婆罗门认可(没算过为 -1)、上回散出一邦、上回大布施(见 CasteSystem)
        public float caste_favor = -1f;
        public double caste_split_at = -1d, caste_endow_at = -1d;
        public bool ShouldSerializecaste_favor() => caste_favor >= 0f;
        public bool ShouldSerializecaste_split_at() => caste_split_at >= 0d;
        public bool ShouldSerializecaste_endow_at() => caste_endow_at >= 0d;
        // 农奴逃进市镇报过没有、上回农奴起事(见 SerfdomSystem)
        public bool serf_fled;
        public double serf_rose_at = -1d;
        // 姻亲之国(见 RoyalMarriageSystem)：对方国家 id → 联姻时间，二十年内互不开战
        public Dictionary<long, double> marriage_pacts = new();
        // 婚姻官司；本家女子被判婚姻无效，记恨哪国、何时(见 WedlockSystem)
        public EmpireCraft.Scripts.Data.WedlockCase wedlock;
        public Dictionary<long, double> wedlock_grievance;
        // 西方王国的摄政(见 RegencySystem)
        public EmpireCraft.Scripts.Data.RegencyState regency;
        // 罗马一系的公民权、凯旋、竞技(见 CivicSystem)；希腊城邦的盟会、内争、母邦(见 PolisSystem)
        public EmpireCraft.Scripts.Data.CivicState civic;
        public EmpireCraft.Scripts.Data.PolisState polis;
        // 罗马一系的大地产、公地改革、老兵与奴隶(见 AgrarianSystem)
        public EmpireCraft.Scripts.Data.AgrarianState agrarian;
        // 东罗马的军区与圣像之争(见 ThemeSystem)
        public EmpireCraft.Scripts.Data.ThemeState themes;
        // 私掠船与争商路的对手(见 PrivateerSystem)
        public EmpireCraft.Scripts.Data.PrivateerState privateers;
        // 国内新旧两派教会的对立(见 ConfessionSystem)
        public EmpireCraft.Scripts.Data.ConfessionState confession;
        // 通行全国的法典、正在编的(见 JusticeSystem)
        public EmpireCraft.Scripts.Data.LawCode law_code;
        public EmpireCraft.Scripts.Data.LawDraft law_draft;
        // 被俘待赎的贵族；上回办比武的时间，与哪几国因比武亲近(见 ChivalrySystem)
        public List<EmpireCraft.Scripts.Data.NobleCaptive> noble_captives;
        public double tourney_at = -1d;
        public Dictionary<long, double> tourney_ties;
        // 国王去朝圣、上回动身的时间；朝圣路断了没有；头一回寻圣物过了没有(见 RelicSystem)
        public EmpireCraft.Scripts.Data.PilgrimTrip pilgrimage;
        public double pilgrim_at = -1d;
        public bool pilgrim_road_cut, relic_sought;
        // 移民的积怨(见 MigrationRelations)：哪国(帝国按核心)抽走本国人口、往本国驱逐人口，何时
        public Dictionary<long, double> migration_drained = new();
        public Dictionary<long, double> migration_expelled = new();
        public long union_city_state_heir_id = -1L;
        public long union_city_state_heir_identity = -1L;
        public bool union_city_state_local_succession;
        public long union_alliance_leader_kingdom_id = -1L;
        public long feudal_overlord_kingdom_id = -1L;
        // Preserve the player's current independent color across vassalage and save/load.
        public int feudal_independent_color_id = -1;
        // 军阀时期易帜归附的时间：此后 FeudalVassalService.DefectorLoyaltyYears 年内不得发动独立战争
        public double feudal_defected_at = -1d;
        public int feudal_vassal_level;
        public int feudal_vassal_progress;
        // 成为附庸的时间(旧档第一次查到时补记)、宗主上次吞并失败的时间(见 FeudalVassalService.CanAnnex)
        public double feudal_vassal_since = -1d;
        public double feudal_annex_failed_at = -1d;
        public double feudal_last_control_timestamp = -1d;
        // 附庸离心(见 VassalLoyalty)：离心 0–100；宗主立特许约的时间；上回行礼时的宗主之君、本国之君(族谱身份)；
        // 最近脱离的宗主与时间；改投而来的原是谁家的附庸
        public float vassal_grudge;
        public double vassal_charter_at = -1d;
        public long vassal_homage_lord = -1L, vassal_homage_self = -1L;
        public long vassal_left_lord = -1L;
        public double vassal_left_at = -1d;
        public long vassal_switched_from = -1L;
        // 封建王国的王权 0–100(见 RoyalPower；-1 = 没算过)、上回有大领主自成一国的时间
        public float royal_power = -1f;
        public double royal_split_at = -1d;
        // 封臣服役(见 FeudalService)：到哪一步、过了几个月、眼下征得到几成兵；随宗主出征、有人打上门、圣战或雄主亲征
        public int service_phase, service_months;
        public float service_share = 1f;
        public bool service_follows, service_threat, service_cause;
        // 弃权之约(对方国 id → 到期时间，见 ClaimRenunciation)
        public Dictionary<long, double> renounced_claims;
        // 王位之争(见 ThroneWarSystem)：正争着的、了结的旧案、为哪位先君掂量过(族谱身份)、上回了结的时间；本国之君正领兵去争的别国王位
        public EmpireCraft.Scripts.Data.ThroneWarState throne_war;
        public List<EmpireCraft.Scripts.Data.ThroneWarRecord> throne_war_records;
        public long throne_war_checked = -1L;
        public double throne_war_ended = -1d;
        public EmpireCraft.Scripts.Data.ThroneBid throne_bid;
        // 等级会议(见 EstatesSystem)：会、约章、贵族联盟；本国是贵族起兵时自立的，记着逼的是哪一国
        public EmpireCraft.Scripts.Data.EstatesState estates;
        public EmpireCraft.Scripts.Data.ThroneBid estates_bid;
        // 君主被俘(见 RoyalCaptivity)：在哪国手里、是哪位君主(族谱身份)、何时被俘、赎金应付与已付
        public long captive_holder = -1L;
        public long captive_ruler = -1L;
        public double captive_since = -1d;
        public long ransom_due, ransom_paid;
        // 土地制度属于政权本身，不依赖其是否加入或建立帝国。
        public bool private_land_market_open = false;
        public bool fugitive_household_law_enacted = false;
        // 剧本开局定下的朝廷(见 CompositeEmpireService.EstablishCourt)：只记在帝国核心上
        public bool fixed_court;
        // 八旗多元制(见 BannerSystem)：只记在帝国核心上
        public bool banner_regime;
        public float banner_vigor = 100f;
        public double banner_vigor_at = -1d;
        public double banner_city_at = -1d;
        public bool banner_fugitive_law;
        public int banner_stipend;
        // 上回八旗年结(发旗饷、典卖旗地、怨气、联姻、闯关东)的时间
        public double banner_year_at = -1d;
        public int banner_unpaid_years;
        // 入关三政(见 BannerSystem.Conquest)：入关(都城移进属地之城)的时间、圈了几次、永停圈地、剃发易服的时间、放宽逃人法
        public double banner_entered_at = -1d;
        public int banner_enclosures;
        public bool banner_enclosure_stopped;
        public double banner_queue_at = -1d;
        public bool banner_law_relaxed;
        // 封禁(见 BannerSystem.Frontier)：龙兴之地弛禁以后闯关东
        public bool banner_seal_lifted;
        // 八旗生计与勇营(见 BannerSystem.Livelihood)：旗缺与上次核缺、汉军出旗、上次办团练；成员国(行省)办过勇营、督抚拥兵自重
        public float banner_quota;
        public double banner_quota_at = -1d;
        public bool banner_hanjun_released;
        public double banner_militia_at = -1d;
        public bool banner_yongying;
        public bool banner_autonomous;
        // 清代朝制(见 LateImperialSystem)：秘密立储上次暗定储君、改土归流上次改设流官(记在帝国核心上)
        public double secret_heir_at = -1d;
        public double tusi_reform_at = -1d;
        // 宋制(见 SongStatecraft)：交子会子上次进钞引之利(记在帝国核心上)
        public double paper_money_at = -1d;
        // 藩属自危(见 VassalReduction.Alarm)：朝廷把别的藩属改设成行政区，这一国对朝廷添的不满(正数)、哪年添的、是哪个帝国
        public int vassal_alarm;
        public double vassal_alarm_at = -1d;
        public long vassal_alarm_empire = -1L;
        public bool is_peasant_revolutionary_government = false;
        public bool is_peasant_land_rebellion = false;
        public long peasant_land_rebellion_war_id = -1L;
        public long peasant_land_rebellion_origin_kingdom_id = -1L;
        // Persist every empire this polity has rebelled against; ending a war must not permit re-entry.
        public List<long> rebellion_origin_empire_ids = new List<long>();
        // 起义军打的前朝旗号("复某军")：前朝号与那一朝的帝国法理，称帝时用(见 RealmNamingSystem.Founding)
        public string rebel_banner_name = "";
        // 打完仗独立了、没有王国法理的叛军以首领为号("某某部"，见 FactionRebelNaming.BandName)；最近一位首领时的叫法，君位空着时用
        public bool rebel_band;
        public string rebel_band_name = "";
        public long rebel_banner_core_id = -1L;
        // 旗号所奉的前朝宗族；异族王朝解体时自立的(见 ForeignCollapse)：自立的时候(-1 不是)、原来的朝廷
        public long rebel_banner_clan_id = -1L;
        public double shattered_at = -1d;
        public long shattered_realm = -1L;
        // 这一局里共立了的义帝(见 RighteousEmperor)：奉不奉他，他在一天都没有名分称帝
        public long shattered_righteous = -1L;
        // 流寇(见 RovingBands)：起流的时候(-1 不是)、据城坐定的时候(-1 还没坐定)、突围过几回、打下的大城
        public double roving_since = -1d;
        public double roving_settled = -1d;
        public int roving_breakouts;
        public long roving_big_city = -1L;
        // 哗变的戍卒(见 GarrisonMutiny)：家乡那座城(-1 不是)、哗变的时候
        public long mutiny_home_city_id = -1L;
        public double mutiny_at = -1d;
        // 打前朝宗室旗号(见 PretenderSystem)：前朝宗族(-1 不是)、真宗室还是冒名、揭穿了没有
        public long pretender_clan_id = -1L;
        public bool pretender_real;
        public bool pretender_exposed;
        // 受抚的流寇安插成的一镇(见 Pacification)：受抚的时候(-1 不是)、受抚于哪个帝国、连着几年没领足抚饷
        public double pacified_at = -1d;
        public long pacified_empire = -1L;
        public int pacified_unpaid;
        public RebellionCauseData last_rebellion_cause;
        public double last_stability_release = -1d;
        // 地方叛乱自动吸纳政权时可再接收的城市数。
        public int rebellion_auto_expand_remaining = -1;
        public int rebellion_origin_city_value = -1;
        public bool rebellion_origin_city_isolated = false;
        public double last_rebellion_exclave_disengagement_roll = -1L;
        public bool isNeedToMaintainGoodOpinion = false;
        public double last_tax_timestamp = -1L;
        public ExclaveMaintenanceData exclave_maintenance;
        public double last_office_exam_timestamp = -1L;
        public double corruption_timestamp = -1L;
        public EmpireHeirLawType HeirLaw = EmpireHeirLawType.eldest_child;
        public EmpireHeirLawType DefaultHeirLaw = EmpireHeirLawType.eldest_child;
        //玩家/派系可见的继承法,决定 HeirLaw 级联的起点与特殊继承行为
        public SuccessionLawType SuccessionLaw = SuccessionLawType.嫡长子继承法;
        public string faction_rebel_original_name = "";
        // 起兵时定下的称呼：读档照用，不再重算(叛乱期间核心名缓存与起兵前取的名号可能不同，重算会变名)
        public string faction_rebel_display = "";
        public LawType main_crime = default;
        public bool main_crime_recorded;
        public long main_crime_actor_id = -1L;
        // 本国的执法记录：卷宗、在押者、上次大赦、近年处决(见 EmpireLawSystem.Records)；没判过案的国家为空
        public EmpireCraft.Scripts.GeneralSystems.EmpireLaw.LawRealmState law_state;
        public bool ShouldSerializelaw_state() => law_state != null;
        public TemporaryPushProgress PushProgress = new TemporaryPushProgress()
        {
            StartedToPushTf = false,
            Progress = 0
        };
        public double last_system_change_timestamp = -1L;
        //上一次加入岁币联盟的时间
        public double last_given_alliance_timestamp = -1L;
        //上一次加入朝贡国的时间
        public double last_taken_alliance_timestamp = -1L;
        public double last_kingdom_status_ts = -1L;
        // 羁縻规划(见 JimiSystem)：0 自动(按文化/种族) 1 羁縻 2 直辖
        public int jimi_mode;
        // 霸府时局(见 HegemonCourt)：天子给的爵(2 国公、3 王)；篡位后脱离帝国、没封过王的仍称军
        public int hegemon_rank;
        // 上回看到的节度使是谁(见 RulerKeys.Of)：换了人，继任的要请朝廷授节(见 HegemonCourt.Decree)
        public long hegemon_head_id = -1L;
        // 霸府时局里这一镇拿赋税的几成供奉朝廷(百分数，见 HegemonCourt.Upkeep)
        public int hegemon_tribute;
        public bool hegemon_exile;
        // 读档查过"本朝法理里的羁縻改回直辖"没有(见 ShuiTuSystem.RestoreHomelandJimi)；神力、交当地首领设的羁縻一并记上，不再改回
        public bool jimi_homeland_checked;
        public double last_tf_check_ts = -1L;
        public double last_plots_check_ts = -1L;
        public double last_cabinet_check_ts = -1L;
        public double last_religion_check_ts = -1L;
        [JsonIgnore]
        public List<War> cached_wars = new List<War>();
        public double last_wars_ts = -1L;

        public int selfChangeRegimePlotsCountDown = 0;
        //岁币国
        public long given_empire = -1L;
        //宗主国
        public long taken_empire = -1L;
        //上一次朝贡时间
        public double last_taken_time = -1d;
        //退出朝贡国倾向
        public float leave_taken_alliance_preference = 0.0f;
        public Dictionary<long, int> local_claim_failed_opinion = new Dictionary<long, int>();
        public long office_id = -1L;
        public bool isEmpire = false;
        public int cached_warriors = 0;
        public int cached_population = 0;
        public double last_cached_timestamp = -1L;
        public int annual_power_population = 0;
        public int annual_power_military = 0;
        public int annual_power_economy = 0;
        public double annual_power_index = 0d;
        public double last_national_power_timestamp = -1L;
        [JsonIgnore]
        public Vector2 city_value_quality_center;
        [JsonIgnore]
        public float city_value_core_radius = 24f;
        [JsonIgnore]
        public double last_city_value_context_timestamp = -1L;
        public double last_faction_ratio_growth_timestamp = -1L;
        public Dictionary<string, float> faction_ratio_growth_progress = new Dictionary<string, float>();
        
        [JsonConverter(typeof(FactionRatioConverter))]
        public Dictionary<FixedFaction, int> FactionRatio = new Dictionary<FixedFaction, int>();
    }
    public static LawType GetMainCrime(this Kingdom kingdom)
    {
        return kingdom.GetOrCreate().main_crime;
    }
    public static Dictionary<FixedFaction, int> GetFactionRatio(this Kingdom kingdom)
    {
        if (kingdom.isRekt())
        {
            return null;
        }

        return kingdom.GetOrCreate().FactionRatio;
    }
    public static void RemoveFactionRatio(this Kingdom kingdom)
    {
        kingdom.GetOrCreate().FactionRatio.Clear();
    }

    public static void ReconcileFactionRatios(this Kingdom kingdom, IEnumerable<FixedFaction> factions)
    {
        if (kingdom == null || kingdom.isRekt() || factions == null) return;
        KingdomExtraData data = kingdom.GetOrCreate();
        Dictionary<FixedFaction, int> current = data.FactionRatio ?? new Dictionary<FixedFaction, int>();
        var reconciled = new Dictionary<FixedFaction, int>();
        var used = new HashSet<FixedFaction>();

        foreach (FixedFaction faction in factions.Where(faction => faction != null))
        {
            FixedFaction source = current.Keys.FirstOrDefault(candidate => candidate == faction);
            source ??= current.Keys.FirstOrDefault(candidate => candidate != null && !used.Contains(candidate) &&
                candidate.GetID() == faction.GetID());
            source ??= current.Keys.FirstOrDefault(candidate => candidate != null && !used.Contains(candidate) &&
                candidate.Type == faction.Type && candidate.Name == faction.Name);
            reconciled[faction] = source == null ? 0 : Mathf.Max(0, current[source]);
            if (source != null) used.Add(source);
        }

        data.FactionRatio = reconciled;
        kingdom.ClampFactionRatio();
    }

    // 派系首领名望到这么多，派系份额增长到满速(以前 1000；名望开销按身份年入的新名望重定(用户 2026-11-10 "名望开销也可以调整"；稳态皇帝八九百、一品大员五百上下、封君五百、五品一两百)，首领多是大员，六百上下)
    public const float FactionLeaderInfluenceForMaximumGrowth = 600f;
    public const int MaximumAnnualFactionRatioGrowth = 3;

    public static float CalculateAnnualFactionRatioGrowth(int leaderInfluence, float classPower = 0f)
    {
        float normalizedInfluence = Mathf.Clamp01(Mathf.Max(0, leaderInfluence) /
                                                   FactionLeaderInfluenceForMaximumGrowth);
        // 人物领袖和抽象社会基础都能让派系增长；没有官员领袖时，阶层本体仍可形成政治力量。
        return 0.25f + normalizedInfluence + Mathf.Clamp01(classPower / 50f) * 1.5f;
    }

    /// <summary>
    /// 结算直隶派系的年度自然竞争。小数增长会跨年累积，满额后沿用统一占比接口挤压其他派系。
    /// </summary>
    public static bool ApplyAnnualFactionLeaderGrowth(this Kingdom kingdom, IEnumerable<FixedFaction> factions)
    {
        if (kingdom == null || kingdom.isRekt() || factions == null) return false;
        KingdomExtraData data = kingdom.GetOrCreate();
        double now = World.world.getCurWorldTime();
        if (data.last_faction_ratio_growth_timestamp < 0)
        {
            data.last_faction_ratio_growth_timestamp = now;
            return false;
        }
        if (Date.getYearsSince(data.last_faction_ratio_growth_timestamp) < 1) return false;
        data.last_faction_ratio_growth_timestamp = now;

        List<FixedFaction> configuredFactions = factions
            .Where(faction => faction != null)
            .ToList();
        // 不在帝国里的独立王国(简化朝堂)按本国人口算阶层支持(以前传空帝国，什么都不算)
        Empire owner = kingdom.GetEmpire();
        if (owner != null) FactionClassSystem.UpdateEmpire(owner, configuredFactions);
        else FactionClassSystem.UpdateRealm(InstitutionRealm.Of(kingdom), configuredFactions);
        // 朝堂(不开议会、没有政党)：占比向实力应得靠拢，不再人人都涨(见 FactionStrengthSystem)
        if (owner != null && FactionStrengthSystem.Applies(owner))
        {
            kingdom.ReconcileFactionRatios(configuredFactions);
            data.faction_ratio_growth_progress?.Clear();
            return FactionStrengthSystem.Pull(kingdom, owner, configuredFactions);
        }
        List<(FixedFaction faction, Actor leader, int influence)> activeFactions = configuredFactions
            .Where(faction => !faction.Ban)
            .Select(faction => (faction, leader: faction.GetLeader(),
                // 首领名望按人物视图读(纯净地图下首领可以没有实体)
                influence: Mathf.Max(0, faction.GetLeaderPerson().Renown)))
            .OrderBy(entry => entry.influence)
            .ThenBy(entry => entry.faction.GetID())
            .ToList();
        if (activeFactions.Count == 0) return false;

        kingdom.ReconcileFactionRatios(configuredFactions);
        data.faction_ratio_growth_progress ??= new Dictionary<string, float>();
        var activeIds = new HashSet<string>(activeFactions.Select(entry => entry.faction.GetID()));
        foreach (string staleId in data.faction_ratio_growth_progress.Keys
                     .Where(id => !activeIds.Contains(id)).ToList())
        {
            data.faction_ratio_growth_progress.Remove(staleId);
        }

        bool changed = false;
        foreach (var entry in activeFactions)
        {
            string factionId = entry.faction.GetID();
            data.faction_ratio_growth_progress.TryGetValue(factionId, out float carriedGrowth);
            float accumulatedGrowth = carriedGrowth +
                                      CalculateAnnualFactionRatioGrowth(entry.influence, entry.faction.ClassPower);
            int increase = Mathf.Min(MaximumAnnualFactionRatioGrowth, Mathf.FloorToInt(accumulatedGrowth));
            data.faction_ratio_growth_progress[factionId] = accumulatedGrowth - increase;
            if (increase > 0 && kingdom.TryIncreaseFactionRatio(entry.faction, increase)) changed = true;
        }
        return changed;
    }
    /// <summary>
    /// 增加派系占比
    /// </summary>
    /// <param name="kingdom">王国</param>
    /// <param name="faction">派系</param>
    /// <param name="increaseRatio">增长的数值</param>
    /// <returns>是否执行成功</returns>
   public static bool TryIncreaseFactionRatio(this Kingdom kingdom, FixedFaction faction, int increaseRatio)
    {
        if (kingdom == null || faction == null)
        {
            return false;
        }

        if (increaseRatio <= 0)
        {
            return false;
        }

        KingdomExtraData data = kingdom.GetOrCreate();
        Dictionary<FixedFaction, int> ratios = data.FactionRatio;

        if (ratios == null)
        {
            return false;
        }

        if (!ratios.ContainsKey(faction))
        {
            ratios[faction] = 0;
        }

        kingdom.ClampFactionRatio();

        int currentTotal = kingdom.GetFactionRatioTotal();

        // 如果总数还没满 100，就先直接加
        int freeSpace = 100 - currentTotal;

        if (freeSpace >= increaseRatio)
        {
            ratios[faction] += increaseRatio;
            kingdom.ClampFactionRatio();
            return true;
        }

        // 需要增加的数值中，有一部分可以直接加入，剩下的是溢出值
        int overflow = increaseRatio - freeSpace;

        // 其他派系需要承担这个 overflow
        int otherTotal = 0;

        foreach (var pair in ratios)
        {
            if (!EqualityComparer<FixedFaction>.Default.Equals(pair.Key, faction))
            {
                otherTotal += pair.Value;
            }
        }

        // 其他派系不够扣，说明不能完整增加
        if (otherTotal < overflow)
        {
            return false;
        }

        // 先把目标派系增加完整 increaseRatio
        ratios[faction] += increaseRatio;

        int remainingDecrease = overflow;

        List<FixedFaction> otherFactions = ratios.Keys
            .Where(f => !EqualityComparer<FixedFaction>.Default.Equals(f, faction))
            .ToList();

        Dictionary<FixedFaction, int> decreaseMap = new Dictionary<FixedFaction, int>();

        foreach (FixedFaction otherFaction in otherFactions)
        {
            int value = ratios[otherFaction];

            if (value <= 0)
            {
                decreaseMap[otherFaction] = 0;
                continue;
            }

            int decrease = Mathf.FloorToInt((float)value / otherTotal * overflow);

            if (decrease > value)
            {
                decrease = value;
            }

            decreaseMap[otherFaction] = decrease;
            remainingDecrease -= decrease;
        }

        // 补足因为 FloorToInt 少扣的部分
        while (remainingDecrease > 0)
        {
            FixedFaction maxFaction = null;
            int maxValue = -1;

            foreach (FixedFaction otherFaction in otherFactions)
            {
                int afterDecreaseValue = ratios[otherFaction] - decreaseMap[otherFaction];

                if (afterDecreaseValue > maxValue)
                {
                    maxValue = afterDecreaseValue;
                    maxFaction = otherFaction;
                }
            }

            if (maxFaction == null || maxValue <= 0)
            {
                return false;
            }

            decreaseMap[maxFaction]++;
            remainingDecrease--;
        }

        foreach (var pair in decreaseMap)
        {
            ratios[pair.Key] -= pair.Value;

            if (ratios[pair.Key] < 0)
            {
                ratios[pair.Key] = 0;
            }
        }

        kingdom.ClampFactionRatio();

        return true;
    }
    public static void ClampFactionRatio(this Kingdom kingdom)
    {
        if (kingdom == null)
        {
            return;
        }

        Dictionary<FixedFaction, int> ratios = kingdom.GetOrCreate().FactionRatio;

        if (ratios == null || ratios.Count == 0)
        {
            return;
        }

        List<FixedFaction> keys = ratios.Keys.ToList();

        foreach (FixedFaction faction in keys)
        {
            ratios[faction] = Mathf.Clamp(ratios[faction], 0, 100);
        }

        // 统一战线下的政协友党每党最多 5%，超出部分归领导党(所有调整占比的地方最后都经过这里)
        PartyBanSystem.CapConsultativeRatios(kingdom, ratios);

        int total = kingdom.GetFactionRatioTotal();

        if (total <= 100)
        {
            return;
        }

        int overflow = total - 100;

        // 如果因为外部代码直接设置导致超过 100，
        // 就从当前最高的派系开始扣，直到总和回到 100
        while (overflow > 0)
        {
            FixedFaction maxFaction = null;
            int maxValue = -1;

            foreach (var pair in ratios)
            {
                if (pair.Value > maxValue)
                {
                    maxValue = pair.Value;
                    maxFaction = pair.Key;
                }
            }

            if (maxFaction == null || maxValue <= 0)
            {
                break;
            }

            ratios[maxFaction]--;
            overflow--;
        }
    }
    public static int GetFactionRatioTotal(this Kingdom kingdom)
    {
        if (kingdom == null)
        {
            return 0;
        }

        Dictionary<FixedFaction, int> ratios = kingdom.GetOrCreate().FactionRatio;

        if (ratios == null || ratios.Count == 0)
        {
            return 0;
        }

        int total = 0;

        foreach (var pair in ratios)
        {
            total += Mathf.Max(0, pair.Value);
        }

        return total;
    }
    public static string FactionRatioToString(this Kingdom kingdom)
    {
        if (kingdom == null)
        {
            return "";
        }

        Dictionary<FixedFaction, int> ratios = kingdom.GetOrCreate().FactionRatio;

        if (ratios == null || ratios.Count == 0)
        {
            return "";
        }

        kingdom.ClampFactionRatio();

        string result = "";

        foreach (var pair in ratios.OrderByDescending(p => p.Value))
        {
            FixedFaction faction = pair.Key;
            int ratio = pair.Value;

            if (faction == null)
            {
                continue;
            }

            if (ratio <= 0)
            {
                continue;
            }

            if (result != "")
            {
                result += "\n";
            }

            result += $"{faction.Name}: {ratio}%";
        }

        return result;
    }
    public static int GetFactionRatioValue(this Kingdom kingdom, FixedFaction faction)
    {
        if (kingdom == null || faction == null)
        {
            return 0;
        }

        Dictionary<FixedFaction, int> ratios = kingdom.GetOrCreate().FactionRatio;

        if (ratios == null || !ratios.ContainsKey(faction))
        {
            return 0;
        }

        kingdom.ClampFactionRatio();

        return ratios[faction];
    }
    public static FixedFaction GetHighestFactionRatio(this Kingdom kingdom)
    {
        if (kingdom == null)
        {
            return null;
        }

        Dictionary<FixedFaction, int> ratios = kingdom.GetOrCreate().FactionRatio;

        if (ratios == null || ratios.Count == 0)
        {
            return null;
        }

        kingdom.ClampFactionRatio();

        FixedFaction highestFaction = null;
        int highestRatio = int.MinValue;

        foreach (var pair in ratios)
        {
            if (pair.Value > highestRatio)
            {
                highestRatio = pair.Value;
                highestFaction = pair.Key;
            }
        }

        return highestFaction;
    }
    public static void SetMainCrime(this Kingdom kingdom, LawType type)
    {
        kingdom.GetOrCreate().main_crime = type;
        kingdom.GetOrCreate().main_crime_recorded = true;
        kingdom.GetOrCreate().main_crime_actor_id = kingdom.RulerPerson().Id;
    }

    public static void StartMaintainGoodOpinion(this Kingdom kingdom)
    {
        kingdom.GetOrCreate().isNeedToMaintainGoodOpinion = true;
    }

    public static void EndMaintainGoodOpinion(this Kingdom kingdom)
    {
        kingdom.GetOrCreate().isNeedToMaintainGoodOpinion = false;
    }
    public static bool IsNeedToMaintainGoodOpinion(this Kingdom kingdom)
    {
        return kingdom.GetOrCreate().isNeedToMaintainGoodOpinion;
    }
    public static Law GetLawFromMainCrime(this Kingdom kingdom)
    {
        if (!kingdom.IsInEmpire()) return null;
        if (!kingdom.HasMainCrime()) return null;
        var type = kingdom.GetMainCrime();
        var empire = kingdom.GetEmpire();
        if (!empire?.CoreKingdom?.GetRegime()?.HasLaw(type) ?? true) return null;
        if (!EmpireLawSystem.Laws.TryGetValue(type, out var law)) return null;
        return law;
    }
    public static bool HasMainCrime(this Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        // 罪魁按人认(没有实体的国君也背得起罪名，见 KingdomRulers)
        PersonView ruler = kingdom.RulerPerson();
        return ruler.Exists &&
               (data.main_crime_actor_id < 0 || data.main_crime_actor_id == ruler.Id) &&
               (data.main_crime_recorded || data.main_crime != default);
    }
    public static void RemoveMainCrime(this Kingdom kingdom)
    {
        kingdom.GetOrCreate().main_crime = default;
        kingdom.GetOrCreate().main_crime_recorded = false;
        kingdom.GetOrCreate().main_crime_actor_id = -1L;
    }
    public static void EndProgress(this Kingdom k)
    {
        if (k == null || !k.HasRulerPerson()) return;
        var progressObject = k.GetOrCreate().PushProgress;
        progressObject?.Stop();
    }
    public static void PushProgress(this Kingdom k, TemporaryFactionType? type = null)
    {
        // 推动者按人认(成员国的国君多半没有实体)：名望扣在这个人身上(见 TemporaryPushProgress.GetPusherPerson)
        PersonView ruler = k.RulerPerson();
        if (!ruler.Alive) return;
        var progressObject = k.GetOrCreate().PushProgress ??= new TemporaryPushProgress();
        if (!TemporaryPushProgress.IsLocalPusher(ruler)) { progressObject.Stop(); return; }
        if (!progressObject.StartedToPushTf && ruler.Renown >= TemporaryPushProgress.InfluenceCostPerYear)
        {
            if (type.HasValue) progressObject.StartToPush(ruler, type.Value);
            else
            {
                var claims = (ruler.Body != null ? ruler.Body.GetFaction() : FactionPeople.FactionOf(ruler, k.GetEmpire()))
                    ?.TemporaryFactions?.Where(tf => tf != null && tf.Active &&
                    tf.canBePushByLocal && tf.CountDown <= 0 && !tf.IsStarted()).ToList();
                if (claims != null)
                {
                    claims.Shuffle();
                    foreach (var claim in claims)
                    {
                        progressObject.StartToPush(ruler, claim.type);
                        if (progressObject.StartedToPushTf) break;
                    }
                }
            }
        }
        progressObject.PushOneMonths();
    }
    public static void SystemChange(this Kingdom kingdom)
    {
        kingdom.GetOrCreate().last_system_change_timestamp = World.world.getCurWorldTime();
    }

    public static int GetSystemChangeYear(this Kingdom kingdom)
    {
        return Date.getYearsSince(kingdom.GetOrCreate().last_system_change_timestamp);
    }

    public static void CacheData(this Kingdom kingdom)
    {
        var ed = kingdom.GetOrCreate();
        if (ed.last_cached_timestamp <= 0 || Date.getYearsSince(ed.last_cached_timestamp) >= 1)
        {
            ed.last_cached_timestamp = -1L;
            ed.cached_population = kingdom.getPopulationPeople();
            ed.cached_warriors = kingdom.countTotalWarriors();
            ed.last_cached_timestamp = World.world.getCurWorldTime();
        }
    }

    public static void RefreshNationalPower(this Kingdom kingdom, bool force = false)
    {
        if (kingdom == null || kingdom.isRekt()) return;
        KingdomExtraData data = kingdom.GetOrCreate();
        if (!force && data.last_national_power_timestamp > 0 &&
            Date.getYearsSince(data.last_national_power_timestamp) < 1)
        {
            return;
        }

        // 按户计：无小人模式下真实人数可达几百万，直接相加会让人口压过军力和经济
        data.annual_power_population = Math.Max(0, CityPopulationSystem.AbstractPopulationEnabled
            ? CityPopulationSystem.Households(kingdom)
            : kingdom.getPopulationPeople());
        // 无小人模式：太平时只留少数将领，军力按战时能动员的兵力算
        data.annual_power_military = Math.Max(0, Math.Max(kingdom.countTotalWarriors(),
            CityPopulationSystem.WarPotential(kingdom)));
        data.annual_power_economy = Math.Max(0, kingdom.GetMoney());
        data.annual_power_index = NationalPowerRules.Calculate(data.annual_power_population,
            data.annual_power_military, data.annual_power_economy);
        data.last_national_power_timestamp = World.world.getCurWorldTime();
    }

    public static double GetNationalPower(this Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return 0d;
        kingdom.RefreshNationalPower();
        return kingdom.GetOrCreate().annual_power_index;
    }

    public static string GetNationalPowerBreakdown(this Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return "0 / 0 / 0";
        kingdom.RefreshNationalPower();
        KingdomExtraData data = kingdom.GetOrCreate();
        return $"{data.annual_power_population} / {data.annual_power_military} / {data.annual_power_economy}";
    }
    public static void FinishedSelfPlot(this Kingdom kingdom, int years = 10)
    {
        kingdom.GetOrCreate().selfChangeRegimePlotsCountDown = years;
    }
    public static void CountingFinishedSelfPlot(this Kingdom kingdom)
    {
        if (kingdom.GetOrCreate().selfChangeRegimePlotsCountDown > 0)
        {
            kingdom.GetOrCreate().selfChangeRegimePlotsCountDown -= 1;  
        }
    }

    public static string GetEmpireCraftCulture(this Kingdom kingdom, bool allowTranslate = false)
    {
        string culture = CultureService.GetRealmCulture(kingdom);
        if (string.IsNullOrWhiteSpace(culture)) return null;
        return allowTranslate ? culture.GetCultureTranslate() : culture;
    }

    public static bool HasSameEmpireCraftCulture(this Kingdom kingdom, Kingdom target)
    {
        if (kingdom?.GetEmpireCraftCulture()==null||target?.GetEmpireCraftCulture()==null) return false;
        return kingdom.GetEmpireCraftCulture() == target.GetEmpireCraftCulture();
    }
    public static bool IsCountingSelfPlot(this Kingdom kingdom)
    {
        return kingdom.GetOrCreate().selfChangeRegimePlotsCountDown > 0;
    }
    public static void StartCorrupting(this Kingdom kingdom)
    {
        kingdom.GetOrCreate().corruption_timestamp = World.world.getCurWorldTime();
    }
    public static bool IsStartCorrupting(this Kingdom kingdom)
    {
        return kingdom.GetOrCreate().corruption_timestamp > 0;
    }

    public static void EndCorrupting(this Kingdom kingdom)
    {
        kingdom.GetOrCreate().corruption_timestamp = -1L;
    }

    public static int GetCorruptionTime(this Kingdom kingdom)
    {
        if (kingdom.GetOrCreate().corruption_timestamp < 0)
        {
            return -1;
        }
        return Date.getYearsSince(kingdom.GetOrCreate().corruption_timestamp);
    }
    public static void AddCorruptionRate(this Kingdom kingdom, double addition)
    {
        if (kingdom == null || addition == 0) return;
        addition = RulerTraitSystem.ScaleCorruptionGain(kingdom, addition);
        double current = kingdom.GetCorruptionRate();
        if ((current >= 1.0f && addition > 0) || (current <= 0.0f && addition < 0))
        {
            return;
        }

        // 越烂涨得越慢(见 CorruptionTuning)
        kingdom.SetCorruptionRate(current + CorruptionTuning.Config.Damp(current, addition));
    }

    public static double GetCorruptionRate(this Kingdom kingdom)
    {
        return kingdom.GetOrCreate().corruption_rate;
    }
    

    public static void SetCorruptionRate(this Kingdom kingdom, Double value)
    {
        if (kingdom == null) return;
        kingdom.GetOrCreate().corruption_rate = Math.Max(0.0, Math.Min(1.0, value));
    }
    public static void SetHeirLaw(this Kingdom k, EmpireHeirLawType type)
    {
        k.GetOrCreate().HeirLaw = type;
    }

    public static void SetDefaultHeirLaw(this Kingdom k, EmpireHeirLawType type)
    {
        k.GetOrCreate().DefaultHeirLaw = type;
    }
    public static EmpireHeirLawType GetHeirLaw(this Kingdom k)
    {
        return k.GetOrCreate().HeirLaw;
    }
    public static EmpireHeirLawType GetDefaultHeirLaw(this Kingdom k)
    {
        return k.GetOrCreate().DefaultHeirLaw;
    }

    //继承法(玩家可见)决定 HeirLaw 级联的起点,强者继承法不走级联,由 CheckHeir 单独处理
    public static EmpireHeirLawType ResolveHeirLawStart(SuccessionLawType law)
    {
        switch (law)
        {
            case SuccessionLawType.幼子继承法:
                return EmpireHeirLawType.smallest_child;
            case SuccessionLawType.兄终弟及:
                return EmpireHeirLawType.siblings;
            case SuccessionLawType.嫡长子继承法:
            case SuccessionLawType.分割继承法:
            case SuccessionLawType.强者继承法:
            default:
                return EmpireHeirLawType.eldest_child;
        }
    }

    public static SuccessionLawType GetSuccessionLaw(this Kingdom k)
    {
        return k.GetOrCreate().SuccessionLaw;
    }

    public static void SetSuccessionLaw(this Kingdom k, SuccessionLawType law)
    {
        KingdomExtraData data = k.GetOrCreate();
        data.SuccessionLaw = law;
        EmpireHeirLawType heirLawStart = ResolveHeirLawStart(law);
        data.DefaultHeirLaw = heirLawStart;
        data.HeirLaw = heirLawStart;
    }

    public static void GoToNextHeirLaw(this Kingdom k)
    {
        switch (k.GetOrCreate().HeirLaw)
        {
            case EmpireHeirLawType.eldest_child:
                k.SetHeirLaw(EmpireHeirLawType.siblings);
                break;
            case EmpireHeirLawType.siblings:
                k.SetHeirLaw(EmpireHeirLawType.grand_child_generation);
                break;
            case EmpireHeirLawType.grand_child_generation:
                k.SetHeirLaw(EmpireHeirLawType.random);
                break;
            case EmpireHeirLawType.random:
                k.SetHeirLaw(!k.IsEmpire() ? EmpireHeirLawType.officer : k.GetOrCreate().DefaultHeirLaw);
                break;
            case EmpireHeirLawType.officer:
                k.SetHeirLaw(k.GetOrCreate().DefaultHeirLaw);
                break;
            case EmpireHeirLawType.smallest_child:
                k.SetHeirLaw(EmpireHeirLawType.siblings);
                break;
        }
    }

    public static void RecoverToDefaultHeir(this Kingdom k)
    {
        k.SetHeirLaw(k.GetDefaultHeirLaw());
    }
    public static bool IsNeedToTaken(this Kingdom k)
    {
        return Date.getYearsSince(k.GetOrCreate().last_taken_time) >= (TreasurySystem.Enabled(k) ? 1 : 2) && k.HasTakenAlliance();
    }

    private const int ScriptedTributeYears = 30;

    private static bool ScriptedTribute(Kingdom k)
    {
        double at = k.GetOrCreate().scripted_tribute_at;
        return at >= 0d && World.world != null && World.world.getCurWorldTime() >= at && Date.getYearsSince(at) < ScriptedTributeYears;
    }

    public static void StartToTaken(this Kingdom k)
    {
        Empire empire = k.GetTakenAllianceEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived()) return;
        var core = empire.CoreKingdom;
        if (core == null || core.isRekt()) return;
        if (AncientWarfareCompatibility.Owns(k) || AncientWarfareCompatibility.Owns(core)) return;
        bool fiscal = TreasurySystem.Enabled(k);
        if (fiscal && !k.IsNeedToTaken()) return;
        if (fiscal) k.GetOrCreate().last_taken_time = World.world.getCurWorldTime();
        // 贡金按人口(无小人模式按户，和单位个数同一量级)
        bool abstracted = CityPopulationSystem.AbstractPopulationEnabled;
        int population = abstracted ? CityPopulationSystem.Households(k) : k.units?.Count ?? 0;
        var value = population / 2;
        if (fiscal) value = Math.Min(value, Math.Max(0, k.GetMoney()));
        k.SubMoney(value, TreasuryCategory.Tribute);
        core.AddMoney(value, TreasuryCategory.Tribute);
        // 厚往薄来：宗主回赐、得正统(见 TributaryRelations)
        TributaryRelations.AfterTribute(k, empire, value);
        if (k.GetMoney()<=0)
        {
            if (population / 3 > (abstracted ? CityPopulationSystem.Households(empire) : empire.getUnits().Count()))
            {
                k.GetOrCreate().leave_taken_alliance_preference += 0.05f * CoTitleSystem.LeaveFactor(k, empire);
            }
        }

        // 朝贡国坐大：国力过宗主一半后退出倾向每年 +10%；国力压过宗主则立即脱离(不引来讨伐)。
        // 剧本定下的朝贡 ScriptedTributeYears 年内不算(用户 2026-11-08 明清鼎革：丙子之役后的朝鲜人口比清多，
        // 开局第一年就脱离清、改向明朝贡，再应明的号召打清)
        if (ScriptedTribute(k)) return;
        // 兵权在宗主派的驻官手里，脱离不了(见 SubTianxia)
        if (EmpireCraft.Scripts.GeneralSystems.SubTianxia.Commanded(k)) return;
        double tributaryPower = k.GetNationalPower();
        double overlordPower = empire.GetNationalPower();
        if (overlordPower > 0d && tributaryPower > overlordPower)
        {
            k.RemoveTakenAlliance();
            EmpireCraft.Scripts.GeneralSystems.SubTianxia.Defy(k, core);
            return;
        }
        if (overlordPower > 0d && tributaryPower > overlordPower * 0.5d)
            k.GetOrCreate().leave_taken_alliance_preference += 0.1f * CoTitleSystem.LeaveFactor(k, empire);

        if (!(k.GetOrCreate().leave_taken_alliance_preference >= 1.0)) return;
        k.RemoveTakenAlliance();
        // 子天下之国断了朝贡是不臣，共主按年议讨伐，只另立藩王(见 SubTianxia.Willing)
        if (EmpireCraft.Scripts.GeneralSystems.SubTianxia.IsFief(k))
        {
            EmpireCraft.Scripts.GeneralSystems.SubTianxia.Defy(k, core);
            return;
        }
        Random random = new Random();
        var possibility = random.NextDouble();
        if (core.GetMoney() <= 0) return;
        if (!empire.CanStartPunitiveWar(k)) return;
        if (!(possibility < 0.2f)) return;
        // 先集结再开战(见 WarMuster)
        EmpireCraft.Scripts.GeneralSystems.WarMuster.Declare(core, k, EmpireWarType.伐不臣, announce: false,
            gate: EmpireCraft.Scripts.GeneralSystems.WarMuster.Gate.Law);
    }

    public static bool CanStartPunitiveWar(this Empire empire, Kingdom target, float minimumAdvantage = 1.2f)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(target) ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(empire)) return false;
        Kingdom core = empire?.CoreKingdom;
        if (empire == null || empire.isRekt() || empire.IsArchived() || core?.data == null ||
            core.isRekt() || target?.data == null || target.isRekt() || core == target)
        {
            return false;
        }

        if (target.IsInEmpire() && target.GetEmpire() == empire) return false;
        if (HasAnyActiveEmpireWar(empire) || HasAnyActiveDefenderWar(target, empire))
        {
            return false;
        }

        long attackerStrength = CountCurrentEmpireWarriors(empire);
        long defenderStrength = CountEffectiveDefenderWarriors(target, empire);
        if (attackerStrength <= 0 || defenderStrength <= 0) return false;
        return attackerStrength >= Math.Ceiling(defenderStrength * Math.Max(1f, minimumAdvantage));
    }

    private static bool HasAnyActiveEmpireWar(Empire empire)
    {
        if (World.world?.wars == null || empire?.kingdoms_list == null) return true;
        for (int i = 0; i < empire.kingdoms_list.Count; i++)
        {
            Kingdom member = empire.kingdoms_list[i];
            if (member?.data != null && !member.isRekt() && World.world.wars.hasWars(member)) return true;
        }
        return false;
    }

    private static long CountCurrentEmpireWarriors(Empire empire)
    {
        long total = 0;
        if (empire?.kingdoms_list == null) return total;
        for (int i = 0; i < empire.kingdoms_list.Count; i++)
        {
            Kingdom member = empire.kingdoms_list[i];
            if (member?.data == null || member.isRekt()) continue;
            total += Math.Max(0, member.countTotalWarriors());
        }
        return total;
    }

    private static long CountEffectiveDefenderWarriors(Kingdom target, Empire attackingEmpire)
    {
        long strength = Math.Max(0, target.countTotalWarriors());
        if (target.hasAlliance())
        {
            Alliance alliance = target.getAlliance();
            if (alliance != null) strength = Math.Max(strength, alliance.countWarriors());
        }

        if (target.IsInEmpire())
        {
            Empire targetEmpire = target.GetEmpire();
            if (targetEmpire != null && targetEmpire != attackingEmpire && !targetEmpire.isRekt() && !targetEmpire.IsArchived())
            {
                strength = Math.Max(strength, CountCurrentEmpireWarriors(targetEmpire));
            }
        }

        return strength;
    }

    private static bool HasAnyActiveDefenderWar(Kingdom target, Empire attackingEmpire)
    {
        if (World.world?.wars == null || target == null) return true;
        if (World.world.wars.hasWars(target)) return true;
        if (target.hasAlliance())
        {
            Alliance alliance = target.getAlliance();
            if (alliance != null && World.world.wars.hasWars(alliance)) return true;
        }

        if (target.IsInEmpire())
        {
            Empire targetEmpire = target.GetEmpire();
            if (targetEmpire != null && targetEmpire != attackingEmpire && HasAnyActiveEmpireWar(targetEmpire)) return true;
        }
        return false;
    }
    /// <summary>
    /// 获取当前国家退出朝贡联盟的倾向
    /// </summary>
    /// <param name="k"></param>
    public static float GetLeaveTakenAlliancePreference(this Kingdom k)
    {
        return k.GetOrCreate().leave_taken_alliance_preference;
    }
    public static void AddLocalClaimFailedOpinion(this Kingdom kingdom, Empire empire, int stack = 1)
    {
        if (kingdom == null || kingdom.isRekt() || empire == null || empire.IsArchived()) return;
        var data = kingdom.GetOrCreate();
        if (data.local_claim_failed_opinion == null)
        {
            data.local_claim_failed_opinion = new Dictionary<long, int>();
        }

        long empireId = empire.getID();
        if (!data.local_claim_failed_opinion.ContainsKey(empireId))
        {
            data.local_claim_failed_opinion[empireId] = 0;
        }

        data.local_claim_failed_opinion[empireId] += Math.Max(1, stack);
    }

    public static int GetLocalClaimFailedOpinion(this Kingdom kingdom, Empire empire)
    {
        if (kingdom == null || empire == null) return 0;
        var data = kingdom.GetOrCreate();
        if (data?.local_claim_failed_opinion == null) return 0;
        return data.local_claim_failed_opinion.TryGetValue(empire.getID(), out var value) ? value : 0;
    }
    public static void JoinGivenAlliance(this Kingdom k, Empire empire)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(k) ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(empire)) return;
        // 换一家出钱的：原来那家的名单、岁额一并勾掉，不然两边各记各的
        if (k.GetGivenAllianceEmpire() is Empire former && former != empire) k.RemoveGivenAlliance();
        k.GetOrCreate().last_given_alliance_timestamp = World.world.getCurWorldTime();
        k.GetOrCreate().given_empire = empire.id;
        if (!empire.given_Kingdoms.Contains(k)) empire.given_Kingdoms.Add(k);
    }
    public static void RemoveGivenAlliance(this Kingdom k)
    {
        Empire empire = k.GetGivenAllianceEmpire();
        if (empire != null)
        {
            empire.given_Kingdoms.Remove(k);
            empire.data.given_annual_quotes?.Remove(k.id);
        }
        k.GetOrCreate().given_empire = -1L;
    }
    public static bool NeedToRemoveGivenAlliance(this Kingdom k)
    {
        Empire empire = k.GetGivenAllianceEmpire();
        if (empire == null) return true;
        // 归了别人的帝国就不再收；自成汗国的大汗照收(以前一概解除，汗国的岁币下一次检查就没了)
        if (k.IsInEmpire())
        {
            Empire own = k.GetEmpire();
            if (own == null || own == empire || own.CoreKingdom != k || !EmpireCraft.Scripts.GeneralSystems.NomadRaidSystem.IsNomad(k)) return true;
        }

        if (Date.getYearsSince(k.GetOrCreate().last_given_alliance_timestamp) > 20)
        {
            return true;
        }
        return false;
    }

    private const int TributarySwitchYears = 20;

    public static void JoinTakenAlliance(this Kingdom k, Empire empire, bool pForce = false)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(k) ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(empire)) return;
        if (k == null || empire == null || empire.IsArchived())
        {
            return;
        }
        // 世界法则「禁止AI朝贡」：新称臣纳贡一律在这里兜底(以前只拦 TributaryRelations.Submit，谋划投靠、游牧称臣、
        // 攻下都城迫使朝贡、称帝时盟友称臣、埃米尔分离等都绕过去；用户 2026-12-08"世界法则不生效")。神力、外交面板、剧本放行
        if (DiplomacyLaws.TributeBlocked && !DiplomacyLaws.Scenario) return;
        // Force may bypass diplomatic/de-jure eligibility after a tribute war, but a rebel
        // polity can never return to its original empire even as a tributary.
        if (k.HasRebelledAgainst(empire) || !RealmDiplomacySystem.CanChooseOverlord(k)) return;
        // 神力放出的国保护期内原帝国收不得朝贡(战后称臣、危急除外)；自己离开不到十年的不自愿回来称臣(见 MembershipCooldown)
        if (MembershipCooldown.BlocksTributary(k, empire, pForce)) return;
        // 没施行朝贡体系类制度的帝国一律不收朝贡国(强制也不行)；西方帝国没有朝贡(见 TributaryRelations.IsWestern)
        if (!FeudalConquestService.HasTributeInstitution(empire) || TributaryRelations.IsWestern(empire)) return;
        // 战国的周诸侯仍奉王室，不做任何帝国的朝贡国(强制也不行)
        if (ZhouEraSystem.IsDetachedVassal(k)) return;
        // 废除君主制后朝贡体系随之废除，改用附庸国(见 TributaryAbolitionService)
        if (RepublicSystem.IsRepublic(empire)) return;
        if (!pForce && (!empire.CanAcceptVoluntarySubmission() ||
            !k.CanVoluntarilyBecomeTributaryOf(empire) ||
            !empire.MeetsTributaryPowerThreshold(k))) return;
        // 宗主链(见 SubjectChain)：这个帝国的中央正从属于这一国的，不向它称臣纳贡；打下来的让中央先翻身，解不开就不立
        if (empire.CoreKingdom is Kingdom suzerain && SubjectChain.Under(suzerain, k) &&
            (!pForce || !SubjectChain.Overturn(suzerain, k))) return;

        if (k.GetOrCreate().feudal_overlord_kingdom_id >= 0)
            FeudalVassalService.Break(k, restoreOriginalColor: true);

        Empire previousEmpire = k.GetTakenAllianceEmpire();
        bool alreadyJoined = previousEmpire == empire && (empire.taken_Kingdoms?.Contains(k) ?? false);
        if (alreadyJoined) return;
        // 不能随意改投：自愿改换宗主须在原宗主处满二十年(战争迫使不受限)
        double since = k.GetOrCreate().last_taken_alliance_timestamp;
        if (!pForce && previousEmpire != null && previousEmpire != empire && since >= 0d &&
            Date.getYearsSince(since) < TributarySwitchYears) return;
        if (previousEmpire != null && previousEmpire != empire)
        {
            k.RemoveTakenAlliance();
        }

        k.GetOrCreate().last_taken_alliance_timestamp = World.world.getCurWorldTime();
        k.GetOrCreate().taken_empire = empire.id;
        k.GetOrCreate().leave_taken_alliance_preference = 0.0f;
        empire.taken_Kingdoms ??= new List<Kingdom>();
        if (!empire.taken_Kingdoms.Contains(k))
        {
            empire.taken_Kingdoms.Add(k);
            // Tributary status is diplomatic, not an annexation. Keeping the native color avoids
            // scattered imperial-colored enclaves on the normal kingdom map; only the border takes the suzerain's color.
            k.RestoreOriginalKingdomColor();
            if (empire.CoreKingdom != null) VassalColorService.Apply(k, empire.CoreKingdom);
        }
        empire.RecordHistory(EmpireHistoryType.join_taken_alliance_history, new Dictionary<string, string>
        {
            ["kingdom"] = k.GetKingdomFullName(),
            ["empire"] = empire.GetEmpireFullName()
        }, kingdomId: k.id);
        JapanCourt.OnInvested(k, empire);
    }

    public static bool CanVoluntarilyBecomeTributaryOf(this Kingdom kingdom, Empire empire)
    {
        if (kingdom == null || kingdom.isRekt() || empire == null || empire.IsArchived() || empire.isRekt())
            return false;
        if (!RealmDiplomacySystem.CanChooseOverlord(kingdom)) return false;
        if (MembershipCooldown.BlocksVoluntary(kingdom, empire)) return false;
        // 不向自己的下家称臣(见 SubjectChain)
        if (empire.CoreKingdom is Kingdom suzerain && SubjectChain.Under(suzerain, kingdom)) return false;
        KingdomTitle mainTitle = kingdom.GetMainTitle();
        if (mainTitle == null)
            return EmpireSubmissionRules.CanVoluntarilyBecomeTributary(false, false);
        EmpireCore overlordCore = EmpireCoreManager.Get(empire);
        bool belongsToOverlordCore = overlordCore != null &&
                                     EmpireCoreManager.ContainsTitle(overlordCore, mainTitle) &&
                                     // 高原之国法理在本帝国里的也只称臣(见 PlateauTributary)
                                     !PlateauTributary.Applies(empire.CoreKingdom, kingdom);
        return EmpireSubmissionRules.CanVoluntarilyBecomeTributary(true, belongsToOverlordCore);
    }

    public static void RemoveTakenAlliance(this Kingdom k, bool recordHistory = true)
    {
        Empire empire = k.GetTakenAllianceEmpire();
        if (empire != null)
        {
            empire.taken_Kingdoms.Remove(k);
        }
        k.GetOrCreate().taken_empire = -1L;
        if (!k.isRekt()) k.RestoreOriginalKingdomColor();
        if (recordHistory && empire != null && !empire.IsArchived() && !empire.isRekt())
        {
            empire.RecordHistory(EmpireHistoryType.leave_taken_alliance_history, new Dictionary<string, string>
            {
                ["kingdom"] = k.GetKingdomFullName(),
                ["empire"] = empire.GetEmpireFullName()
            }, kingdomId: k.id);
        }
    }
    public static bool NeedToRemoveTakenAlliance(this Kingdom k)
    {
        if (!k.HasTakenAlliance()) return false;
        Empire empire = k.GetTakenAllianceEmpire();
        // 西方帝国名下的朝贡国解除(见 TributaryRelations.IsWestern)；与宗主直辖之地道远不通满十年的断了(见 TributaryRelations.DriftedAway)
        return empire == null || k.IsInEmpire() && !JapanCourt.MaySubmit(k, empire) || !RealmDiplomacySystem.CanChooseOverlord(k) || TributaryRelations.IsWestern(empire) ||
               TributaryRelations.DriftedAway(k, empire);
    }

    // updateColor is used by older releases when a tributary joins. Restore the persistent
    // pre-existing kingdom color rather than generating a new random one when it leaves.
    public static void RestoreOriginalKingdomColor(this Kingdom kingdom)
    {
        KingdomColorService.Restore(kingdom);
    }
    public static bool HasGivenAlliance(this Kingdom k)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(k)) return false;
        return k.GetOrCreate().given_empire != -1L;
    }
    // 向现在这位宗主称藩几年；没有宗主为 0
    public static int TakenAllianceYears(this Kingdom kingdom)
    {
        double since = kingdom?.data == null || !kingdom.HasTakenAlliance() ? -1d : kingdom.GetOrCreate().last_taken_alliance_timestamp;
        return since < 0d || since > World.world.getCurWorldTime() ? 0 : Date.getYearsSince(since);
    }

    public static bool HasTakenAlliance(this Kingdom k)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(k)) return false;
        return k.GetOrCreate().taken_empire != -1L;
    }
    public static Empire GetGivenAllianceEmpire(this Kingdom k)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(k)) return null;
        return ModClass.EMPIRE_MANAGER.get(k.GetOrCreate().given_empire);
    }
    public static Empire GetTakenAllianceEmpire(this Kingdom k)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(k)) return null;
        return ModClass.EMPIRE_MANAGER.get(k.GetOrCreate().taken_empire);
    }

    public static void SetCenterArmy(this Kingdom k, Army army)
    {
        army.name = $"{k?.GetEmpire()?.GetEmpireName()}-{k?.GetKingdomName()}驻军";
        k.GetOrCreate().CenterArmID = army.getID();
    }

    // 派系起兵：以统兵者官爵相称(见 FactionRebelNaming；以前改成派系名，几个响应的行省同叫"世族"分不清)，
    // 战争按首领与家数起名(见 CourtSystem)；原名记在 faction_rebel_original_name，停战改回。称呼按起兵前的名号算(先取、再记叛乱)
    public static void StartFactionRebelling(this Kingdom k, FixedFaction faction)
    {
        if (k?.data == null) return;
        // 世界法则「禁止叛乱」：兜底，没走 RebellionSystem.CanAttempt 的调用方也挡住
        if (EmpireCraft.Scripts.GeneralSystems.RebellionSystem.RebellionsBanned()) return;
        k.RememberRebellionOrigin(k.GetEmpire());
        var extra = k.GetOrCreate();
        if (string.IsNullOrWhiteSpace(extra.faction_rebel_original_name))
            extra.faction_rebel_original_name = k.data.name ?? k.name ?? "";
        k.data.name = extra.faction_rebel_display = EmpireCraft.Scripts.GeneralSystems.FactionRebelNaming.RebelName(k);
        extra.isFactionRebelling = true;
    }

    // 读档：以前叛乱期间改成派系名的(还在叛乱)改称统兵者官爵；不在叛乱却还记着原名的改回原名
    public static void NormalizeFactionRebelName(this Kingdom k)
    {
        if (k?.data == null) return;
        var extra = k.GetOrCreate();
        if (extra.isLocalRebelling) k.data.name = EmpireCraft.Scripts.GeneralSystems.FactionRebelNaming.Renew(k.data.name);
        string original = extra.faction_rebel_original_name;
        if (string.IsNullOrWhiteSpace(original)) return;
        if (extra.isFactionRebelling)
        {
            if (string.IsNullOrWhiteSpace(extra.faction_rebel_display))
                extra.faction_rebel_display = EmpireCraft.Scripts.GeneralSystems.FactionRebelNaming.RebelName(k);
            // 脱离帝国时被按法理改了名的(岭南节度使成了"交国")：核心名也照起兵前的改回，史书、战报里才不再称"交"
            else if (k.data.name != extra.faction_rebel_display)
                k.SetKingdomCoreName(ExtractKingdomFront(k, original));
            k.data.name = extra.faction_rebel_display;
            return;
        }
        k.data.name = original;
        extra.faction_rebel_original_name = "";
        extra.faction_rebel_display = "";
    }

    // settle：打完还在帝国外头的当场按自己的法理立国；要接管帝国的不必(国号由接管那一步定，见 WarPatch)
    public static void EndFactionRebelling(this Kingdom k, bool settle = true)
    {
        bool risen = k.GetOrCreate().isFactionRebelling;
        k.GetOrCreate().isFactionRebelling = false;
        if (!string.IsNullOrWhiteSpace(k.GetOrCreate().faction_rebel_original_name) && k.data != null)
        {
            k.data.name = k.GetOrCreate().faction_rebel_original_name;
        }
        k.GetOrCreate().faction_rebel_original_name = "";
        k.GetOrCreate().faction_rebel_display = "";
        if (risen && settle) SettleAfterRising(k);
    }

    // 起事了结：起事的名号只管到打完仗(见 SetKingdomName)，还在帝国外头的这时按法理定国号、类别；在帝国里的照平时定期改名
    private static void SettleAfterRising(Kingdom k)
    {
        if (k?.data == null || k.isRekt() || k.IsInEmpire() || k.IsFactionRebelling() || k.IsLocalRebelling()) return;
        RenameAfterLeaving(k);
    }

    public static void ClearRebellionStatus(this Kingdom k)
    {
        k.EndFactionRebelling();
        k.EndLocalRebelling();
    }

    public static bool IsFactionRebelling(this Kingdom k)
    {
        return k.GetOrCreate().isFactionRebelling;
    }

    // official：据城自立的州县长官的官称(见 FactionRebelNaming.CityOfficialName)；成员国君长不用传，照本国官爵
    public static bool StartLocalRebelling(this Kingdom kingdom, EmpireWarType warType, string pre = "", string official = null)
    {
        if (kingdom?.data == null) return false;
        // 世界法则「禁止叛乱」：兜底，没走 RebellionSystem.CanAttempt 的调用方也挡住
        if (EmpireCraft.Scripts.GeneralSystems.RebellionSystem.RebellionsBanned()) return false;
        // 开国雄主登基头 15 年：帝国境内不发生叛乱
        if (RulerTraitSystem.FounderShield(kingdom)) return false;
        kingdom.RememberRebellionOrigin(kingdom.GetEmpire());
        switch (warType)
        {
            case EmpireWarType.藩王索取皇位:
                if (!kingdom.IsInEmpire()) return false;
                Empire empire = kingdom.GetEmpire();
                if (empire == null) return false;
                if (kingdom.IsEmpire()) return false;
                if (!kingdom.HasRulerPerson()) return false;
                if (!SpecificClanManager.SameLineage(kingdom.RulerPerson().Identity?._specificClan, empire.EmpireSpecificClan))
                {
                    var preKing = kingdom.units.Find(a=>SpecificClanManager.SameLineage(a.GetSpecificClan(), empire.EmpireSpecificClan));
                    // 纯净地图下宗室多是虚拟族人：本国地图上没有就从皇族世系里落成一位在本国的成年人(以前直接作罢)。
                    // 真起兵才落成：没有法理可号召(下面起不了兵)的先作罢，免得落成了又用不上
                    if (preKing == null && !kingdom.HasMainTitle() && kingdom.capital?.hasTitle() != true) return false;
                    preKing ??= EmpireCraft.Scripts.GeneralSystems.KinRoster.RealizeAdultKin(empire.EmpireSpecificClan,
                        realm => realm == kingdom, a => a.isAlive() && !a.IsRulerPerson() && a.isAdult() && a.kingdom == kingdom);
                    if (preKing==null) return false;
                    KingdomRulers.Appoint(kingdom, preKing);
                }
                if (!kingdom.HasMainTitle())
                {
                    if (kingdom.capital.hasTitle())
                    {
                        // 头衔按人(见 TitleHolders)：国君没有实体也记到他名下
                        TitleHolders.Grant(kingdom.RulerPerson(), kingdom.capital.GetTitle());
                        kingdom.RulerBody()?.SetMainTitle(kingdom.capital.GetTitle());
                        kingdom.SetMainTitle(kingdom.capital.GetTitle());
                        empire.SynchronizeLandedLegalTitles(kingdom);
                    }
                }

                if (!kingdom.HasMainTitle()) return false;
                    
                kingdom.ClearRebellionStatus();
                kingdom.GetRegime().SetAllowArmy(true);
                kingdom.GetRegime().SetAllowSupportCenterArmy(false);
                kingdom.GetRegime().SetLeaderSelectMethod(LeaderSelectMethod.Succession);
                kingdom.getWars().ForEach(w=>DiplomacyHelpers.wars.endWar(w));
                kingdom.data.name = EmpireCraft.Scripts.GeneralSystems.FactionRebelNaming.PrinceName(kingdom.GetMainTitle().name);
                break;
            default:
                // 成员国君长带着官爵起兵：以本国官爵相称(同派系起兵，见 FactionRebelNaming)，核心名照旧。要在离开帝国之前调
                if (string.IsNullOrWhiteSpace(official) && kingdom.IsInEmpire() && !kingdom.IsEmpire())
                {
                    kingdom.data.name = EmpireCraft.Scripts.GeneralSystems.FactionRebelNaming.RebelName(kingdom);
                    break;
                }
                // 新起事的叛军(由城市另立、没有自己的法理)：原版建国时给的是随机国名，改用起事城市的名字，
                // 并记为核心名——之后改称"某城农民军"、或打赢后转为地方武装，前缀都是这座城
                string front = pre;
                if (string.IsNullOrEmpty(front) && !kingdom.HasMainTitle()) front = kingdom.capital?.GetCityName();
                if (!string.IsNullOrWhiteSpace(front) && !kingdom.HasMainTitle()) kingdom.SetKingdomCoreName(front);
                if (string.IsNullOrEmpty(front)) front = kingdom.GetKingdomName();
                if (!string.IsNullOrWhiteSpace(official))
                {
                    kingdom.data.name = official;
                    break;
                }
                kingdom.data.name = EmpireCraft.Scripts.GeneralSystems.FactionRebelNaming.CommonerName(front);
                // 华夏地方起事：三成打前朝旗号，号称"复某军"(见 RealmNamingSystem.Founding)
                if (warType == EmpireWarType.地方叛乱) EmpireCraft.Scripts.GeneralSystems.RealmNamingSystem.TryRaiseBanner(kingdom, kingdom.GetEmpire());
                break;
        }
        var extraData = kingdom.GetOrCreate();
        if (extraData.rebellion_origin_city_value < 0 && kingdom.capital != null)
        {
            kingdom.SetRebellionOriginCityValue(kingdom.capital.GetCityStrategicValue());
        }
        extraData.isLocalRebelling = true;
        if (warType == EmpireWarType.地方叛乱)
        {
            // 叛军规模由其领袖的既有城市容量决定，避免战时无限扩张。
            extraData.rebellion_auto_expand_remaining = Mathf.CeilToInt(kingdom.getMaxCities() * 1.5f);
        }
        else
        {
            extraData.rebellion_auto_expand_remaining = -1;
        }
        return true;
    }

    public static void EndLocalRebelling(this Kingdom k)
    {
        var extraData = k.GetOrCreate();
        bool settle = extraData.isLocalRebelling && k.data != null && k.HasMainTitle();
        // 无主法理的叛军起义结束：都城在法理内就用城名，否则恢复随机国名。
        if (extraData.isLocalRebelling && k.data != null && !k.HasMainTitle())
        {
            string name = k.GetUntitledKingdomName();
            if (string.IsNullOrWhiteSpace(name)) name = extraData.core_name;
            if (!string.IsNullOrWhiteSpace(name)) k.SetKingdomCoreName(name, name);
            // 打完仗独立了的叛军，没有王国法理就不称国，以首领为号(带官身起兵的这时也一样)
            extraData.rebel_band = !k.isRekt() && !k.IsInEmpire();
        }
        extraData.isLocalRebelling = false;
        extraData.rebellion_auto_expand_remaining = -1;
        extraData.rebellion_origin_city_value = -1;
        extraData.rebellion_origin_city_isolated = false;
        extraData.last_rebellion_exclave_disengagement_roll = -1L;
        if (settle) SettleAfterRising(k);
    }

    public static bool IsLocalRebelling(this Kingdom k)
    {
        return k.GetOrCreate().isLocalRebelling;
    }

    public static void SetRebellionOriginCityValue(this Kingdom kingdom, CityValueSnapshot value)
    {
        if (kingdom == null || kingdom.isRekt()) return;
        KingdomExtraData data = kingdom.GetOrCreate();
        data.rebellion_origin_city_value = value.Total;
        data.rebellion_origin_city_isolated = value.IsIsolated;
        data.last_rebellion_exclave_disengagement_roll = -1L;
    }

    public static void RememberRebellionOrigin(this Kingdom kingdom, Empire empire)
    {
        if (kingdom == null || empire == null || empire.IsArchived() || empire.isRekt()) return;
        var data = kingdom.GetOrCreate();
        data.rebellion_origin_empire_ids ??= new List<long>();
        long empireId = empire.getID();
        if (empireId >= 0 && !data.rebellion_origin_empire_ids.Contains(empireId))
        {
            data.rebellion_origin_empire_ids.Add(empireId);
        }
    }

    // 和解：易帜归附、合并政府、正统转移等强制并入时清掉对该帝国的反叛记录，
    // 否则成员检查(CheckEmpire)会以"曾反叛"为由把刚并入的成员再踢出去
    public static void ForgiveRebellionAgainst(this Kingdom kingdom, Empire empire)
    {
        if (kingdom == null || empire == null) return;
        kingdom.GetOrCreate().rebellion_origin_empire_ids?.Remove(empire.getID());
    }

    // 最近一次起兵所反的、还在的帝国(派系起兵打赢后按它接管，见 WarPatch)
    public static Empire RebellionOriginEmpire(this Kingdom kingdom)
    {
        List<long> ids = kingdom?.GetOrCreate().rebellion_origin_empire_ids;
        if (ids == null || ModClass.EMPIRE_MANAGER == null) return null;
        for (int i = ids.Count - 1; i >= 0; i--)
            if (ModClass.EMPIRE_MANAGER.get(ids[i]) is Empire empire && !empire.isRekt() && !empire.IsArchived()) return empire;
        return null;
    }

    public static bool HasRebelledAgainst(this Kingdom kingdom, Empire empire)
    {
        if (kingdom == null || empire == null) return false;
        return EmpireSubmissionRules.IsOriginalRebellionEmpire(
            kingdom.GetOrCreate().rebellion_origin_empire_ids, empire.getID());
    }

    public static void SetKingdomName(this Kingdom k, string kindomName, bool afterIndependence = false)
    {
        // 战争中不改名只针对独立国家(防止叛军/交战方名号乱跳)；帝国内的行政区常被动卷入帝国战争，
        // 军阀加入政府后若恰在战时，旧名"某系军阀"会因此永远洗不掉(类别已是省、铭牌还是军阀)
        // 起事的名号(岭南节度使、某城起义军)从起兵管到打完仗，脱离帝国那一刻也不换(用户 2026-12-21 截图岭南节度使起兵后铭牌成了"交国"：
        // 一起兵就被请出帝国，当场按法理改了名)；打完仗再定国号(见 SettleAfterRising)
        if (k.IsFactionRebelling() || k.IsLocalRebelling()) return;
        if (afterIndependence || k.getWars().Count() <= 0 || k.IsInEmpire())
        {
            k.RememberInitialRandomKingdomName();
            k.data.name = kindomName.UseLocalizedNameSeparator();
            string coreName = ExtractKingdomFront(k, k.data.name);
            if (!string.IsNullOrWhiteSpace(coreName)) k.SetKingdomCoreName(coreName, k.data.name);
        }
    }

    public static void SetKingdomCoreName(this Kingdom kingdom, string coreName, string storedFullName = null)
    {
        if (kingdom?.data == null || string.IsNullOrWhiteSpace(coreName)) return;
        KingdomExtraData data = kingdom.GetOrCreate();
        data.core_name = coreName.Trim();
        if (storedFullName != null) kingdom.data.name = storedFullName.UseLocalizedNameSeparator();
        data.core_name_source = kingdom.data.name ?? "";
    }

    public static void RememberInitialRandomKingdomName(this Kingdom kingdom, string name = null,
        bool overwrite = false)
    {
        if (kingdom?.data == null ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return;
        KingdomExtraData data = kingdom.GetOrCreate();
        if (!overwrite && !string.IsNullOrWhiteSpace(data.initial_random_name)) return;
        string candidate = ExtractKingdomFront(kingdom, name ?? kingdom.data.name);
        if (!overwrite)
        {
            string capitalName = kingdom.hasCapital() && kingdom.capital != null && !kingdom.capital.isRekt()
                ? kingdom.capital.GetCityName()
                : null;
            string titleName = kingdom.GetMainTitle()?.data?.name;
            string capitalTitleName = kingdom.GetCapitalDeJureTitleName();
            string administrativeName = kingdom.GetAdministrativeProvinceName();
            if (string.Equals(candidate, capitalName, StringComparison.Ordinal) ||
                string.Equals(candidate, titleName, StringComparison.Ordinal) ||
                string.Equals(candidate, capitalTitleName, StringComparison.Ordinal) ||
                string.Equals(candidate, administrativeName, StringComparison.Ordinal)) return;
        }
        if (!string.IsNullOrWhiteSpace(candidate)) data.initial_random_name = candidate;
    }

    public static string GetInitialRandomKingdomName(this Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        KingdomExtraData data = kingdom.GetOrCreate();
        if (!string.IsNullOrWhiteSpace(data.initial_random_name)) return data.initial_random_name;

        string candidate = ExtractKingdomFront(kingdom, kingdom.data.name);
        string capitalName = kingdom.hasCapital() && kingdom.capital != null && !kingdom.capital.isRekt()
            ? kingdom.capital.GetCityName()
            : null;
        string titleName = kingdom.GetMainTitle()?.data?.name;
        string capitalTitleName = kingdom.GetCapitalDeJureTitleName();
        string administrativeName = kingdom.GetAdministrativeProvinceName();
        bool currentNameIsPolitical = string.IsNullOrWhiteSpace(candidate) ||
                                      string.Equals(candidate, capitalName, StringComparison.Ordinal) ||
                                      string.Equals(candidate, titleName, StringComparison.Ordinal) ||
                                      string.Equals(candidate, capitalTitleName, StringComparison.Ordinal) ||
                                      string.Equals(candidate, administrativeName, StringComparison.Ordinal);
        if (currentNameIsPolitical)
        {
            try
            {
                candidate = kingdom.culture?.getOnomasticData(MetaType.Kingdom)?.generateName();
            }
            catch
            {
                candidate = null;
            }
        }

        if (string.IsNullOrWhiteSpace(candidate)) candidate = ExtractKingdomFront(kingdom, kingdom.data.name);
        data.initial_random_name = candidate ?? "";
        return data.initial_random_name;
    }

    public static string GetCapitalDeJureTitleName(this Kingdom kingdom)
    {
        KingdomTitle title = kingdom.GetCapitalDeJureTitle();
        return title == null || string.IsNullOrWhiteSpace(title.data?.name)
            ? null
            : title.data.name;
    }

    public static KingdomTitle GetCapitalDeJureTitle(this Kingdom kingdom)
    {
        if (kingdom == null || !kingdom.hasCapital() || kingdom.capital == null ||
            kingdom.capital.isRekt() || !kingdom.capital.hasTitle()) return null;
        KingdomTitle title = kingdom.capital.GetTitle();
        return title == null || title.isRekt() ? null : title;
    }

    // 没有法理的现代势力的称号前缀：自定义国名 → 都城名 → 文化国名
    public static string GetModernUntitledFront(this Kingdom kingdom)
    {
        string custom = kingdom.GetCustomCountryName();
        return !string.IsNullOrWhiteSpace(custom) ? custom : kingdom.GetCapitalPlaceName();
    }

    // 无主法理的普通政权：都城位于法理内用都城名；都城没有法理则沿用随机国名。
    public static string GetUntitledKingdomName(this Kingdom kingdom)
    {
        KingdomTitle capitalTitle = kingdom.GetCapitalDeJureTitle();
        if (capitalTitle != null)
        {
            string capitalName = kingdom.capital.GetCityName();
            if (!string.IsNullOrWhiteSpace(capitalName)) return capitalName;
        }
        return kingdom.GetInitialRandomKingdomName();
    }

    // 以都城为名(叛军、现代无名号势力、军阀)：都城名，没有都城才用文化国名
    public static string GetCapitalPlaceName(this Kingdom kingdom)
    {
        string capitalName = kingdom?.capital != null && !kingdom.capital.isRekt() ? kingdom.capital.GetCityName() : "";
        return !string.IsNullOrWhiteSpace(capitalName) ? capitalName : kingdom.GetInitialRandomKingdomName();
    }

    private static string ExtractKingdomFront(Kingdom kingdom, string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return "";
        if (OverallHelperFunc.TryExtractEnglishPrefixedCountryName(fullName, out string prefixedName))
            return prefixedName;

        string typeName = "";
        try { typeName = kingdom.GetKingdomTypeSuffixText(); }
        catch { }
        string strippedName = OverallHelperFunc.StripLocalizedTypeSuffix(fullName, typeName);
        if (!string.Equals(strippedName, fullName.Trim(), StringComparison.Ordinal))
            return strippedName.UseLocalizedNameSeparator();

        string[] parts = fullName.SplitNameParts();
        return parts.Length == 0 ? "" : parts[0].Trim();
    }

    public static Army GetCenterArmy(this Kingdom k)
    {
        var res = World.world.armies.get(k.GetOrCreate().CenterArmID);
        if (res.isRekt())
        {
            k.RemoveCenterArmy();
            return null;
        } 
        return res;
    }

    public static void RemoveCenterArmy(this Kingdom k)
    {
        k.GetOrCreate().CenterArmID = -1L;
    }
    public static int GetMoney(this Kingdom k)
    {
        if (k.isRekt()) return 0;
        return TreasuryRules.QuoteBalance(k.GetTreasuryBalance());
    }
    public static long GetTreasuryBalance(this Kingdom k) => k.isRekt() ? 0L : k.GetOrCreate().Money;
    public static void AddMoney(this Kingdom k, int money)
        => AddMoney(k, money, TreasuryCategory.Other);
    public static void AddMoney(this Kingdom k, int money, TreasuryCategory category)
    {
        long change = TreasuryRules.ChangeBalance(ref k.GetOrCreate().Money, money);
        TreasurySystem.Record(k, change, category);
    }
    public static void SubMoney(this Kingdom k, int money)
        => SubMoney(k, money, TreasuryCategory.Other);
    public static void SubMoney(this Kingdom k, int money, TreasuryCategory category)
    {
        long before = k.GetOrCreate().Money;
        long change = TreasuryRules.ChangeBalance(ref k.GetOrCreate().Money, -(long)money);
        TreasurySystem.Record(k, change, category);
        FiscalDiagnostics.LargeDrain(k, before, money, category);
    }
    
    public static double GetLastTaxTime(this Kingdom k)
    {
        return k.GetOrCreate().last_tax_timestamp;
    }
    public static void RecordTaxTime(this Kingdom k)
    {
        k.GetOrCreate().last_tax_timestamp = World.world.getCurWorldTime();
    }

    public static bool IsNeedToSubmitTax(this Kingdom k)
    {
        if (!k.IsInEmpire() || k.IsEmpire()) return false;
        return Date.getYearsSince(k.GetLastTaxTime()) >= 1;
    }
    // 游牧政体收税打对折(用户 2026-10-20 定)：逐水草迁徙，户口不定，按户按田计征收不上来，汗庭的钱更多靠劫掠、
    // 岁币与朝贡。本国向百姓收的各项税(人头、田赋、商税、背景人口纳税)都走这里，所以只在这里乘一次；税级也只给
    // "无/低"两档(见 Regime.MaxTaxLevel)。汗国分封是游牧本族定居后的分封形态，同样打折。
    // 制度文化施行了包税制(特性 nomad_tax_farming)的，税区包给商人代征，折扣减轻到七成五；税级仍只有"无/低"。
    // 只罚真游牧(见 IsTrueNomad；用户 2026-10-21 选"阿兹特克、奥吉布瓦不再吃游牧的亏")：阿兹特克、林地部族挂在游牧制度线上，
    // 青铜以后锁在游牧政体，却不逐水草而居，照定居收税、能用到"中"档；征服王朝从俗改了定居政体的本来就不算。
    // 水土"整国游牧化"改行游牧政体的定居文化国(shuitu_regime)是真的逐水草而居了，照旧算游牧(见 IsTrueNomad)
    public const float NomadTaxFactor = 0.5f;
    public const float NomadTaxFarmingFactor = 0.75f;

    public static bool IsNomadTaxRegime(RegimeType type) => type is RegimeType.YouMu or RegimeType.NomadFeudalism;

    // 真游牧：政体是游牧(游牧、汗国分封)且国家文化带 nomad 特性，两个都满足才算(用户 2026-10-21 定)；
    // 水土出路"整国游牧化"改行游牧政体的定居文化国也算(以前按政体判就算，用户这次只点了阿兹特克、奥吉布瓦)。
    // 收税打折、税级只到"低"(Regime.MaxTaxLevel)、行政低控制(AdministrativeControlSystem)、统一要雄主(UnificationSystem)、
    // 换汗分兀鲁思(EnfeoffmentHelper)都按它判。
    // type 给的是要判的政体：换政体时新政体还没装到国家上(见 LoadRegime 里先 ClampTaxLevel 再 SetRegime)，不能读 GetRegime
    public static bool IsTrueNomad(Kingdom k, RegimeType type) =>
        IsNomadTaxRegime(type) && k != null &&
        (CultureService.GetRealmCulture(k).IsNomadCulture() || k.GetOrCreate().shuitu_regime == (int)RegimeType.YouMu);

    public static bool IsTrueNomad(Kingdom k) => k?.GetRegime() is Regime regime && IsTrueNomad(k, regime.type);

    public static float NomadTaxFactorOf(Kingdom k) =>
        InstitutionSystem.HasFeature(InstitutionRealm.Of(k)?.Culture, InstitutionFeatures.NomadTaxFarming)
            ? NomadTaxFarmingFactor
            : NomadTaxFactor;

    public static double GetTaxRate(this Kingdom k)
    {
        float baseTax = KingdomTax.BaseRate(k);

        var regime = k?.GetRegime();
        if (regime != null)
        {
            float rate;
            switch (regime.GetTaxLevel())
            {
                case TaxLevel.None:
                    rate = 0.0f;
                    break;
                case TaxLevel.VeryLow:
                    rate = baseTax * 0.5f;
                    break;
                case TaxLevel.Low:
                    rate = baseTax;
                    break;
                case TaxLevel.LowMedium:
                    rate = baseTax + 0.1f;
                    break;
                case TaxLevel.Medium:
                    rate = baseTax + 0.2f;
                    break;
                case TaxLevel.MediumHigh:
                    rate = baseTax + 0.3f;
                    break;
                case TaxLevel.High:
                    rate = baseTax + 0.4f;
                    break;
                default:
                    rate = baseTax;
                    break;
            }
            // 基础税率能调到十成，加上税级不能超过全部收入
            rate = Math.Min(1f, rate);
            return IsTrueNomad(k, regime.type) ? rate * NomadTaxFactorOf(k) : rate;
        }
        return baseTax;
    }
    
    /// <summary>
    /// 政区类型后缀文本——现在"都护府"（KingdomType.LvLing_duhufu）是政体引擎按
    /// culture_mismatch 条件真实判定/切换出来的国家类型（见
    /// EmpireCraftKingdomBehCheckKingdomType.CalcKingdomType 和
    /// Regimes/Configs/LvLing/SystemConfig.json），不再是"军+文化不一致"的派生显示层，
    /// 所以这里只需要直接按 KingdomType 查表，不用再特判。
    /// 名称生成（GetKingdomFullName）和反向解析（ExtractKingdomFront/EnsureKingdomCoreName）
    /// 都要用这同一个方法，否则会互相认不出对方生成的后缀。
    /// </summary>
    public static string GetKingdomTypeSuffixText(this Kingdom kingdom)
    {
        // 汉化的行政区另定的类型后缀(长史府，见 AdministrativeFront)
        if (kingdom.AdministrativeFront(kingdom.GetKingdomType(), out _, out string aliasBack) && aliasBack != null) return aliasBack;
        // 华夏王朝的旧都失陷期间，暂驻的都城称"行在"(如南宋临安)：核心王国的直隶类别改称行在
        if (EmpireCraft.Scripts.GeneralSystems.CapitalLossNamingSystem.IsTemporaryCapital(kingdom))
            return LM.Get("kingdom_type_xingzai");
        return LM.Get(EmpireCraft.Scripts.GeneralSystems.DynastyNaming.KingdomTypeKey(kingdom, kingdom.GetKingdomType()));
    }

    // 界面上显示的国家类别(文本键)。现代政体的默认类别是"直辖市(首都)"，那是政府核心国的类别；
    // 尚未组建政府的现代势力(某系军阀、工农革命军……)显示为"地方武装"。只影响显示，不改动实际类别与国名后缀
    public static string GetKingdomTypeDisplayKey(this Kingdom kingdom)
    {
        // 傀儡(伪满这样的帝国也是)显示"傀儡政权"，不显示"帝国"(见 PuppetStateSystem)
        if (EmpireCraft.Scripts.GeneralSystems.PuppetStateSystem.IsPuppet(kingdom)) return "kingdom_type_puppet";
        // 称了帝又成了属地、朝贡国、附庸的：显示"从属之国"，不显示"帝国"(见 EmpireFormationService.StyledAsSubject)
        if (EmpireCraft.Scripts.GeneralSystems.EmpireFormationService.StyledAsSubject(kingdom)) return "kingdom_type_subject";
        if (EmpireCraft.Scripts.GeneralSystems.WarlordEraSystem.TryGetNonGovernmentKingdomName(kingdom, out _))
            return "kingdom_type_armed_force";
        return EmpireCraft.Scripts.GeneralSystems.DynastyNaming.KingdomTypeKey(kingdom, kingdom.GetKingdomType());
    }

    public static void SetKingdomType(this Kingdom k, KingdomType type)
    {
        k.GetOrCreate().kingdomType = type;
    }

    public static KingdomType GetKingdomType(this Kingdom k)
    {
        var data = k.GetOrCreate();
        var regime = k.GetRegime();
        // 枚举的 0 是哈里发国。旧档漏字段或改制后尚未同步时，显示当前政体的真实类别。
        if (regime?.bureau_config?.kingdoms != null &&
            !regime.bureau_config.kingdoms.ContainsKey(data.kingdomType))
            return EmpireCraftKingdomBehCheckKingdomType.CalcKingdomType(k);
        return data.kingdomType;
    }
    public static void SetOffice(this Kingdom k, OfficeObject office)
    {
        var res = OfficeManager.Remove(k.GetOfficeID());
        k.GetOrCreate().office_id = office.OfficeID;
    }
    public static OfficeObject GetOffice(this Kingdom k)
    {
        return OfficeManager.Offices.TryGetValue(k.GetOrCreate().office_id, out var office) ? office : null;
    }
    
    public static long GetOfficeID(this Kingdom k)
    {
        return k.GetOrCreate().office_id;
    }

    public static SpecificClan GetSpecificClan(this Kingdom kingdom)
    {
        var data = kingdom.GetOrCreate();
        if (data.kingdom_specific_clan_id < 0) return null;
        if (data.kingdomSpecificClan == null || data.kingdomSpecificClan.id != data.kingdom_specific_clan_id)
            data.kingdomSpecificClan = SpecificClanManager.Get(data.kingdom_specific_clan_id);
        return data.kingdomSpecificClan;
    }

    public static void UpdateExamTime(this Kingdom k)
    { 
        k.GetOrCreate().last_exam_timestamp = World.world.getCurWorldTime();
    }

    public static void UpdateOfficeExamTime(this Kingdom k)
    { 
        k.GetOrCreate().last_office_exam_timestamp = World.world.getCurWorldTime();
    }
    public static bool IsNeedToExam(this Kingdom k)
    {
        var time = k.GetOrCreate().last_exam_timestamp;
        if (time <= 0) 
        {
            return true;
        }

        if (Date.getYearsSince(time)>=4)
        {
            return true;
        }
        return false;
    }
    public static bool IsNeedToOfficeExam(this Kingdom k)
    {
        var exam_time = k.GetOrCreate().last_exam_timestamp;
        var office_exam_time = k.GetOrCreate().last_office_exam_timestamp;
        if (exam_time <= 0) return true;
        if (Date.getYearsSince(office_exam_time)>=1)
        {
            return true;
        }
        return false;
    }
    public static void SetSpecificClan(this Kingdom kingdom, SpecificClan sc)
    {
        var data = kingdom.GetOrCreate();
        data.kingdomSpecificClan = sc;
        data.kingdom_specific_clan_id = sc?.id ?? -1L;
    }
    public static Regime GetRegime(this Kingdom k)
    {
        if (k?.data == null || k.isRekt()) return null;
        var ed = k.GetOrCreate();
        if (ed == null) return null;
        var reg = ed.regime;
        if (reg == null)
        {
            k.LoadRegime();
            reg = ed.regime;
        }
        return reg;
    }
    public static void SetRegimeType(this Kingdom k, RegimeType type)
    {
        if (k?.data == null || k.isRekt()) return;
        k.GetOrCreate().regimeType = type;
        k.GetOrCreate().regime_manually_selected = false;
    }
    public static void SetRegime(this Kingdom k, Regime regime)
    {
        if (k?.data == null || k.isRekt()) return;
        k.GetOrCreate().regime = regime;
    }

    public static void LoadRegime(this Kingdom k)
    {
        if (k?.data == null || k.isRekt()) return;
        var ed = k.GetOrCreate();
        var type = ed.regimeType;
        Regime baseRegime = null;
        if (RegimeManager.regimes != null)
        {
            RegimeManager.regimes.TryGetValue(type, out baseRegime);
            if (baseRegime == null)
            {
                RegimeManager.regimes.TryGetValue(RegimeType.Feudalism, out baseRegime);
            }
        }
        Regime regime = baseRegime?.Clone(k);
        // 读档后第一次建政体：还原存档里的派系与政党(只用一次；之后改换政体照常按新政体的模板重建)
        if (regime != null && ed.saved_factions != null)
        {
            if (ed.saved_factions_regime == type && ed.saved_factions.Count > 0)
                regime.PlayerFactions = ed.saved_factions.Where(f => f != null).ToList();
            ed.saved_factions = null;
        }
        // regime 每次读档都会从模板重新 Clone,option_succession_law 的当前选择要从持久化的
        // KingdomExtraData.SuccessionLaw 同步回来,否则玩家选的继承法会在读档后被模板默认值覆盖。
        if (regime?.options != null && regime.options.TryGetValue("option_succession_law", out int[] successionLawOption) && successionLawOption.Length > 0)
        {
            successionLawOption[0] = (int)ed.SuccessionLaw;
        }
        // 读档后第一次建政体：还原存档里的政体选项(只用一次，之后改换政体照常按新政体的模板重建)
        if (regime?.options != null && ed.saved_regime_options != null)
        {
            if (ed.saved_regime_options_type == type)
                foreach (var pair in ed.saved_regime_options)
                    if (pair.Key != "option_succession_law" && regime.options.TryGetValue(pair.Key, out int[] option) &&
                        option != null && option.Length > 0)
                        option[0] = pair.Key == "option_tax_level" && ed.saved_tax_scale < Regime.TaxScaleVersion
                            ? Regime.UpgradeTaxLevelIndex(pair.Value)
                            : pair.Value;
            ed.saved_regime_options = null;
        }
        // 旧档里游牧政体的税级可能是中、高(那时游牧也给四档)，读档压回可选的最高档：真游牧"低"，
        // 阿兹特克、林地这类非游牧文化的游牧政体"中"(见 Regime.MaxTaxLevel)
        if (regime != null && regime.ClampTaxLevel())
            NeoModLoader.services.LogService.LogInfo($"[EmpireCraft][税级] {k.name} 的{regime.type}政体税级超出可选档，已降为{regime.GetTaxLevel()}");
        k.SetRegime(regime);
        if (k.IsEmpire()) k.EnsureHereditaryThrone();
        if (k.IsEmpire())
        {
            var empire = k.GetEmpire();
            if (empire != null)
            {
                if (empire.data.centerOffice == null)
                {
                    empire.data.centerOffice = new CenterOffice();
                    var core = empire.CoreKingdom ?? k;
                    empire.data.centerOffice.Init(core);
                }
            }
        }
        var factions = regime?.GetPlayerFactions();
        if (factions != null)
        {
            factions.ForEach(f =>
            {
                f.EmpireId = k.IsEmpire() ? k.GetEmpireID() : -1L;
                f.FixMissedTemporaryFactions();
                if (f.TemporaryFactions != null)
                {
                    f.TemporaryFactions.ForEach(tf => tf.Init(f));
                }
            });
            if (k.IsEmpire()) k.ReconcileFactionRatios(factions);
        }
    }

    // 换政体、重载政体模板时保住帝国成员原来的地位(外交权、选任方式)：律令制模板默认有外交权、科举选任，
    // 不保留的话州郡一重载就被判成军府(有外交权、不世袭)，封国改成科举也成了军府。
    // 只管换成华夏君主制(律令制、周制)的情形；封建化等别的改制照模板来。返回是否保留了原地位
    public static bool LoadRegimeKeepingRole(this Kingdom k)
    {
        if (k?.data == null || k.isRekt()) return false;
        KingdomExtraData data = k.GetOrCreate();
        Regime old = data.regime;
        // 哪些政体保留成员原地位读政体配置(keep_member_roles)：律令制、周制
        bool keep = old != null && k.IsInEmpire() && !k.IsEmpire() && RegimeManager.IsMonarchy(old.type) &&
                    RegimeManager.GetTemplate(data.regimeType)?.keep_member_roles == true;
        bool diplomacy = old?.IsAllowDiplomacy() ?? false;
        LeaderSelectMethod method = old?.GetLeaderSelectMethod() ?? LeaderSelectMethod.Default;
        k.LoadRegime();
        if (!keep) return false;
        Regime loaded = k.GetRegime();
        if (loaded == null) return false;
        loaded.SetAllowDiplomacy(diplomacy);
        if (method != LeaderSelectMethod.Default) loaded.SetLeaderSelectMethod(method);
        return true;
    }

    // 帝国核心的君主世袭：律令制模板的"科举选任"是给州郡长官的，周制改律令制等重载政体模板时核心也被套上，
    // 皇帝驾崩后就跳过宗室继承、像选官一样从官员里挑人(常常挑到外姓、孩子)，一代换一个姓。君主制政体本身
    // 规定世袭的，核心的选任方式是科举时改回世袭。
    // 核心所属的国家类别在政体配置里写明世袭的(律令中央、原始封建直辖领……)，选举、举能也改回世袭：
    // 模板默认选项不是世袭的政体(原始封建制模板是"选举"，又不算君主制)，改制后到国家类别重新同步之间君主一死，
    // 储君就被跳过、从官员里另选(群友 2026-11-08"太子不即位的bug又出现了")。选帝制、禅让推举照旧不动
    private static readonly HashSet<long> RepairedThrones = new();
    public static void EnsureHereditaryThrone(this Kingdom k)
    {
        Regime regime = k?.GetRegime();
        if (regime?.options == null || regime.leader_select_method != LeaderSelectMethod.Succession) return;
        LeaderSelectMethod current = regime.GetLeaderSelectMethod();
        if (current == LeaderSelectMethod.Succession) return;
        bool examOnMonarchy = current == LeaderSelectMethod.Exam && RegimeManager.IsMonarchy(regime.type);
        if (!examOnMonarchy && !CategoryDeclaresSuccession(k, regime)) return;
        Empire empire = k.GetEmpire();
        if (empire != null && (HolyRomanSystem.IsElective(empire) || ShanrangSystem.Elective(empire))) return;
        regime.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
        if (RepairedThrones.Add(k.id))
            NeoModLoader.services.LogService.LogInfo(
                $"[EmpireCraft][继承] {k.name} 的君主选任方式被误设为{current switch { LeaderSelectMethod.Exam => "科举", LeaderSelectMethod.Vote => "选举", LeaderSelectMethod.Army => "举能", _ => current.ToString() }}，已改回世袭");
    }

    // 本国当前的国家类别在政体配置里写明世袭(没写的按枚举默认值也是世袭；写 Default 的不算)
    private static bool CategoryDeclaresSuccession(Kingdom k, Regime regime) =>
        regime.bureau_config?.kingdoms != null &&
        regime.bureau_config.kingdoms.TryGetValue(k.GetKingdomType(), out BureauSetting setting) &&
        setting?.leader_select_method == LeaderSelectMethod.Succession;

    // 旧存档(没存过政体选项)：读档时政体已按模板重建，州郡、封国被判成了军府。按封号还原：
    // 有自己封号的成员是世袭封国，只有行政区封号的是朝廷任命的州郡；羁縻地另有规则不动
    public static void RepairLegacyRegimeRole(this Kingdom k)
    {
        if (k?.data == null || k.isRekt()) return;
        KingdomExtraData data = k.GetOrCreate();
        if (data.isEmpire || data.EmpireID < 0 || data.jimi_mode != 0) return;
        Regime regime = k.GetRegime();
        if (regime == null || !RegimeManager.IsMonarchy(regime.type)) return;
        if (data.MainTitle > 0)
        {
            regime.SetAllowDiplomacy(true);
            regime.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
        }
        else if (data.AdministrativeTitle > 0)
        {
            regime.SetAllowDiplomacy(false);
            regime.SetLeaderSelectMethod(LeaderSelectMethod.Exam);
        }
    }

    public static void InitialRegime(this Kingdom k)
    {
        if (k?.data == null || k.isRekt()) return;
        // 旧制犹存的照旧制所属文化(见 LegacyInstitutionSystem)
        var culture = CultureService.GetInstitutionCulture(k);
        // 初始政体由该文化所属科技线的**一级制度**决定（华夏开局是周制，律令要等郡县官僚
        // 研究出来），线里没声明才退回 CultureRule.jsonc 里的 setting.regime。
        RegimeType regimeType = InstitutionSystem.TryResolveCultureRegime(culture, out RegimeType resolvedRegime)
            ? resolvedRegime
            : OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out Setting setting)
                ? setting.regime
                : RegimeType.Feudalism;
        // 本文化已废君不等于这一国就是共和国：照立国出身定(见 StateModernization)
        regimeType = StateModernization.AdjustFounding(k, culture, regimeType);
        regimeType = InstitutionSystem.AdjustForMonarchyEmpire(k, regimeType);
        // 改制共和的帝国：保留现在的政体，只重建官职——否则一丢官职就被按文化重置回君主制
        if (RepublicSystem.IsRegimeLocked(k) || k.GetOrCreate().regime_manually_selected) regimeType = k.GetOrCreate().regimeType;
        bool manuallySelected = k.GetOrCreate().regime_manually_selected;
        k.SetRegimeType(regimeType);
        k.GetOrCreate().regime_manually_selected = manuallySelected;
        // 官职丢失重建时帝国成员保留原地位(州郡仍是州郡)，只有新国家才默认有外交权
        bool keptRole = k.LoadRegimeKeepingRole();
        var regime = k.GetRegime();
        if (regime == null) return;
        if (!keptRole) regime.SetAllowDiplomacy(true);
        var type = EmpireCraftKingdomBehCheckKingdomType.CalcKingdomType(k);
        BureauSetting set = null;
        if (regime?.bureau_config?.kingdoms != null)
        {
            regime.bureau_config.kingdoms.TryGetValue(type, out set);
        }
        if (set == null)
        {
            set = new BureauSetting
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
                city_type = CityType.Feudalism_city
            };
        }
        OfficeObject officeObject = new OfficeObject();
        officeObject.InitialOffice(set);
        officeObject.regimeType = regime.type;
        officeObject.meta_object = k;
        officeObject.is_local = true;
        k.SetOffice(officeObject);
        foreach (var city in k.cities)
        {
            city.InitialRegime();
        }
    }
    public static int GetIndependentValue(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        return ed?.IndependentValue ?? 100;
    }

    public static List<Actor> AllGongshi(this Kingdom k)
    {
        return k.units.FindAll(a => a.hasTrait("gongshi"));
    }
    public static bool CalcHeirFinished(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        return ed.CalcTask == null;
    }

    public static void SetCalcHeirTask(this Kingdom k, Task<(Actor, string)> calcTask)
    {
        var ed = k.GetOrCreate();
        ed.CalcTask = calcTask;
    }

    public static Task<(Actor pActor, string relation)> GetCalcHeirTask(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        return ed.CalcTask;
    }
    public static void RemoveCalcHeirStatus(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        ed.CalcTask = null;
    }
    public static void SetIndependentValue(this Kingdom k, int value)
    {
        var ed = k.GetOrCreate();
        ed.IndependentValue = value;
    }

    public static void AddIndependentValue(this Kingdom k, int addition)
    {
        var ed = k.GetOrCreate();
        ed.IndependentValue += addition;
        if (ed.IndependentValue < 0)
        {
            ed.IndependentValue = 0;
        } else if (ed.IndependentValue > 100)
        {
            ed.IndependentValue = 100;
        }
    }

    // 共和国的核心国没有储君：元首由选举产生
    private static bool IsRepublicCore(Kingdom k) =>
        k != null && k.IsEmpire() && RepublicSystem.IsRepublic(k.GetEmpire());

    // 储君(2026-12-01 立储不落成)：按族谱身份认人，可以是地图上没有实体的族谱人(虚拟族人)，即位时才落成。
    //   · GetHeir：储君的实体，没有实体(虚拟族人)、没有储君都为空——要实体才能干的事用它；
    //   · GetHeirPerson：储君的人物视图，虚拟储君也读得到名字、年岁、身份——读名字、判身份、算砝码、界面显示用它；
    //   · HasHeir：有储君(虚拟储君也算)。
    // 族谱身份记着的人落成、换了单位编号，人还是那个人；没有族谱身份的(官员入继)、旧档只记了单位编号的照单位编号
    private static Actor LiveHeirBody(Kingdom k, Actor actor) =>
        actor != null && actor != k.king && (!KingdomRulers.DataMode(k) || actor != k.RulerBody()) && !actor.isRekt() && actor.isAlive() && actor.isUnitFitToRule() ? actor : null;

    public static Actor GetHeir(this Kingdom k)
    {
        if (k?.data == null || World.world?.units == null) return null;
        var ed = k.GetOrCreate();
        if (IsRepublicCore(k)) return null;
        if (ed.heir_identity > 0)
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(ed.heir_identity);
            if (person != null) return person.is_alive && !person.is_virtual ? LiveHeirBody(k, person._actor) : null;
        }
        return LiveHeirBody(k, World.world.units.get(ed.HeirID));
    }

    public static PersonView GetHeirPerson(this Kingdom k)
    {
        if (k?.data == null || World.world?.units == null || IsRepublicCore(k)) return default;
        var ed = k.GetOrCreate();
        if (ed.heir_identity > 0)
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(ed.heir_identity);
            if (person != null)
            {
                // 族谱在世：有实体的照实体判(同以前)；虚拟族人在世即算(即位落成时照实体复核，见 EmpireCraftKingdomBehCheckHeir)
                if (KinRoster.Virtual(person)) return PersonView.Of(person);
                Actor body = person.is_alive && !person.is_virtual ? LiveHeirBody(k, person._actor) : null;
                return body != null ? PersonView.Of(body) : default;
            }
        }
        Actor heir = LiveHeirBody(k, World.world.units.get(ed.HeirID));
        if (heir == null)
        {
            // 旧档只记了单位编号、人后来并回了人口：按旧编号认回族谱身份(虚拟族人照族谱算储君)，记下族谱身份
            // heir_identity 为 0：这个旧编号认过、认不回(以前每次读储君都重查一遍)
            if (ed.heir_identity >= 0 || ed.HeirID < 0) return default;
            PersonView old = PersonView.Of(ed.HeirID, -1L);
            if (!KinRoster.Virtual(old.Identity))
            {
                ed.heir_identity = 0;
                return default;
            }
            ed.heir_identity = old.Identity.id;
            return PersonView.Of(old.Identity);
        }
        // 旧档只记了单位编号：补上族谱身份
        if (ed.heir_identity <= 0) ed.heir_identity = heir.GetPersonalIdentity()?.id ?? -1L;
        return PersonView.Of(heir);
    }

    public static void RemoveHeir(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        ed.HeirID = -1L;
        ed.heir_identity = -1L;
        // 储位变了：老死判定的储君索引作废(见 RealisticAgeSystem.HeirKingdomOf)
        RealisticAgeSystem.OnHeirChanged();
    }
    public static bool HasHeir(this Kingdom k)
    {
        return k.GetHeirPerson().Alive;
    }

    // 这个人是不是本国储君(有实体的比实体，族谱人比族谱身份)
    public static bool IsHeir(this Kingdom k, Actor actor) => actor != null && k?.GetHeir() == actor;

    public static bool IsHeir(this Kingdom k, PersonalClanIdentity person) =>
        person != null && k != null && k.GetHeirPerson().Identity?.id == person.id;

    #region 钦定储君(册立储君、秘密立储、后宫干储、废太子)：按人记，没有实体的族谱人也能钦定

    public static bool HasDesignatedHeir(this Kingdom k)
    {
        var ed = k?.GetOrCreate();
        return ed != null && (ed.designated_heir_id >= 0 || ed.designated_heir_identity > 0);
    }

    // 钦定的那个人(人物视图)；人没了为 default(记号留着，由继承检查作废，见 EmpireCraftKingdomBehCheckHeir.DesignatedHeir)
    public static PersonView DesignatedHeirPerson(this Kingdom k)
    {
        var ed = k?.GetOrCreate();
        if (ed == null) return default;
        if (ed.designated_heir_identity > 0)
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(ed.designated_heir_identity);
            if (person != null) return PersonView.Of(person);
        }
        if (ed.designated_heir_id < 0 || World.world?.units == null) return default;
        // 旧档只记了单位编号：按编号认人(人后来并回了人口的认回族谱身份)，记下族谱身份
        PersonView view = PersonView.Of(ed.designated_heir_id, -1L);
        if (view.Identity != null && view.Alive) ed.designated_heir_identity = view.Identity.id;
        return view;
    }

    public static void DesignateHeir(this Kingdom k, Actor actor)
    {
        var ed = k.GetOrCreate();
        ed.designated_heir_id = actor?.data != null ? actor.getID() : -1L;
        ed.designated_heir_identity = actor?.GetPersonalIdentity()?.id ?? -1L;
    }

    public static void DesignateHeir(this Kingdom k, PersonView person)
    {
        if (person.Body != null)
        {
            k.DesignateHeir(person.Body);
            return;
        }
        var ed = k.GetOrCreate();
        ed.designated_heir_id = -1L;
        ed.designated_heir_identity = person.Identity?.id ?? -1L;
    }

    public static void ClearDesignatedHeir(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        ed.designated_heir_id = -1L;
        ed.designated_heir_identity = -1L;
    }

    public static bool IsDesignatedHeir(this Kingdom k, Actor actor)
    {
        if (actor?.data == null || k == null) return false;
        var ed = k.GetOrCreate();
        if (ed.designated_heir_id >= 0 && ed.designated_heir_id == actor.getID()) return true;
        return ed.designated_heir_identity > 0 && actor.GetPersonalIdentity()?.id == ed.designated_heir_identity;
    }

    public static bool IsDesignatedHeir(this Kingdom k, PersonalClanIdentity person)
    {
        if (person == null || k == null) return false;
        var ed = k.GetOrCreate();
        if (ed.designated_heir_identity > 0) return ed.designated_heir_identity == person.id;
        return ed.designated_heir_id >= 0 && person.is_alive && !person.is_virtual && person.actor_id == ed.designated_heir_id;
    }

    #endregion

    public static OfficeObject[] GetAllOffices(this Kingdom k)
    {
        OfficeObject[] officeObjects = Array.Empty<OfficeObject>();
        foreach (var c in k.cities)
        {
            OfficeObject o = c.GetOffice();
            officeObjects.AddItem(o);
        }

        OfficeObject kingObject = k.GetOffice();
        officeObjects.AddItem(kingObject);
        return officeObjects;
    }


    public static void SetHeir(this Kingdom k, Actor pActor)
    {
        var ed = k.GetOrCreate();
        // 储位变了：老死判定的储君索引作废(见 RealisticAgeSystem.HeirKingdomOf)
        RealisticAgeSystem.OnHeirChanged();
        if (IsRepublicCore(k) || pActor?.data == null)
        {
            ed.HeirID = -1L;
            ed.heir_identity = -1L;
            return;
        }
        ed.HeirID = pActor.getID();
        ed.heir_identity = pActor.GetPersonalIdentity()?.id ?? -1L;
    }

    // 立族谱人为储君：在地图上的照实体记；虚拟族人只记族谱身份，不落成(即位时才落成)
    public static void SetHeir(this Kingdom k, PersonalClanIdentity person)
    {
        if (person == null || !person.is_alive)
        {
            k.RemoveHeir();
            return;
        }
        if (KinRoster.OnMap(person))
        {
            k.SetHeir(person._actor);
            return;
        }
        var ed = k.GetOrCreate();
        ed.HeirID = -1L;
        ed.heir_identity = IsRepublicCore(k) ? -1L : person.id;
        RealisticAgeSystem.OnHeirChanged();
    }

    public static void SetHeir(this Kingdom k, PersonView person)
    {
        if (person.Body != null) k.SetHeir(person.Body);
        else k.SetHeir(person.Identity);
    }

    #region 剧本继承名单(见 ScenarioEventSystem 的 heir、EmpireCraftKingdomBehCheckHeir.ScriptedHeir)：按族谱身份记

    // 名单(族谱身份，按次序)。旧档只记了单位编号(scripted_heirs)：按单位编号认回族谱身份补上(人后来并回了人口的也认得)
    public static List<long> ScriptedHeirIdentities(this Kingdom k)
    {
        var ed = k?.data == null ? null : k.GetOrCreate();
        if (ed == null) return null;
        // 认过一回就不再认(一个都没认回也记下空名单；以前空名单当没迁过，每次都重认)
        if (ed.scripted_heir_identities != null || ed.scripted_heirs == null || ed.scripted_heirs.Count == 0)
            return ed.scripted_heir_identities;
        var people = new List<long>();
        foreach (long actorId in ed.scripted_heirs)
        {
            Actor actor = World.world?.units?.get(actorId);
            if (actor?.data != null && !actor.isRekt() && actor.isAlive()) actor.CheckSpecificClan(false);
            PersonalClanIdentity person = actor?.data != null && !actor.isRekt() ? actor.GetPersonalIdentity() : null;
            person ??= PersonRef.Person(actorId, -1L);
            if (person != null && !people.Contains(person.id)) people.Add(person.id);
        }
        ed.scripted_heir_identities = people;
        return people;
    }

    // 上名单：没写城的立为储君，排最前；写了城的是候补，排最后(见 ScenarioPlotRules.AddHeir)；没有实体的族谱人照样记
    public static void AddScriptedHeir(this Kingdom k, PersonView person, bool reserve)
    {
        if (k?.data == null || !person.Alive) return;
        person.Body?.CheckSpecificClan(false);
        PersonalClanIdentity identity = person.Body?.GetPersonalIdentity() ?? person.Identity;
        if (identity == null) return;
        List<long> people = k.ScriptedHeirIdentities() ?? (k.GetOrCreate().scripted_heir_identities = new List<long>());
        EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioPlotRules.AddHeir(people, identity.id, reserve);
        k.SyncScriptedHeirs();
    }

    // 单位编号表跟着名单走：名单上眼下在地图上的人(没有实体的族谱人不在里面，落成后下一回核对时补上)
    public static void SyncScriptedHeirs(this Kingdom k)
    {
        var ed = k?.data == null ? null : k.GetOrCreate();
        List<long> people = ed?.scripted_heir_identities;
        if (people == null) return;
        ed.scripted_heirs ??= new List<long>();
        ed.scripted_heirs.Clear();
        foreach (long id in people)
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(id);
            if (KinRoster.OnMap(person) && !ed.scripted_heirs.Contains(person.actor_id)) ed.scripted_heirs.Add(person.actor_id);
        }
    }

    // 这个人在不在剧本继承名单上(按族谱身份；没有族谱身份的照单位编号)。给按单位编号认人的地方换用(Layer/Empire.cs 封国人选等)
    public static bool IsScriptedHeir(this Kingdom k, PersonalClanIdentity person)
    {
        var ed = person == null || k?.data == null ? null : k.GetOrCreate();
        if (ed == null || ed.scripted_heir_identities is not { Count: > 0 } && ed.scripted_heirs is not { Count: > 0 }) return false;
        return k.ScriptedHeirIdentities()?.Contains(person.id) == true;
    }

    // 按实体问(封国人选对城里的人逐个问)：名单空着直接答不是；身份按族谱的单位编号表取，不给普通人建扩展数据
    public static bool IsScriptedHeir(this Kingdom k, Actor actor)
    {
        if (actor?.data == null || k?.data == null) return false;
        var ed = k.GetOrCreate();
        if (ed.scripted_heir_identities is not { Count: > 0 } && ed.scripted_heirs is not { Count: > 0 }) return false;
        if (ed.scripted_heirs?.Contains(actor.id) == true) return true;
        if (!SpecificClanManager._actorToPersonLookup.TryGetValue(actor.id, out PersonalClanIdentity person) || person == null ||
            person.actor_id != actor.id) return false;
        return k.ScriptedHeirIdentities()?.Contains(person.id) == true;
    }

    #endregion

    public static bool IsIndependent(this Kingdom kingdom)
    {
        var ed = kingdom.GetOrCreate();
        return ed.IndependentValue >= 100;
    }

    public static void StartToChooseHeir(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        ed.is_need_to_choose_heir = !IsRepublicCore(k);
    }

    public static bool IsNeedToChooseHeir(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        return ed.is_need_to_choose_heir;
    }
    
    public static void ChooseHeirFinished(this Kingdom k)
    {
        var ed = k.GetOrCreate();
        ed.is_need_to_choose_heir = false;
    }
    public static bool CanBeTaken(this Kingdom kingdom)
    {
        var ed = kingdom.GetOrCreate();
        return ed.IndependentValue <= 0;
    }

    public static bool IsTitleWithinRealm(this Kingdom kingdom, KingdomTitle title)
    {
        if (kingdom == null || kingdom.isRekt() || title == null || title.isRekt() ||
            title.data == null || title.city_list == null || title.city_list.Count == 0 ||
            kingdom.cities == null) return false;
        if (title.main_kingdom == kingdom || kingdom.GetOrCreate().MainTitle == title.id) return true;
        int validCities = title.city_list.Count(city => city != null && !city.isRekt());
        if (validCities == 0) return false;
        int controlledCities = title.city_list.Count(city => city != null && !city.isRekt() &&
                                                        city.kingdom == kingdom);
        return controlledCities >= Math.Ceiling(validCities * title.data.title_controlled_rate);
    }

    public static List<long> GetRealmTitleIds(this Kingdom kingdom)
    {
        if (kingdom == null) return new List<long>();
        KingdomExtraData data = kingdom.GetOrCreate();
        data.RealmTitles ??= new List<long>();
        data.RealmTitles.RemoveAll(id =>
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(id);
            return title == null || title.isRekt();
        });
        if (data.MainTitle > 0 && !data.RealmTitles.Contains(data.MainTitle) &&
            ModClass.KINGDOM_TITLE_MANAGER.get(data.MainTitle) != null)
        {
            data.RealmTitles.Insert(0, data.MainTitle);
        }
        return data.RealmTitles;
    }

    /// <summary>
    /// Cities inside de jure titles legally held by this realm do not consume the ruler's
    /// ordinary city capacity. Only cities the kingdom currently controls are exempt, and
    /// the ruler must still hold the title; stale title ids therefore grant no capacity.
    /// </summary>
    public static int CountDeJureCapacityExemptCities(this Kingdom kingdom)
    {
        if (kingdom?.cities == null || kingdom.isRekt()) return 0;
        // 君主纯数据的国(见 KingdomRulers)：头衔按人认(TitleHolders)，国君没有实体照样免额
        if (KingdomRulers.DataMode(kingdom) && kingdom.king == null)
        {
            PersonView person = kingdom.RulerPerson();
            if (!person.Exists) return 0;
            List<long> listed = kingdom.GetRealmTitleIds();
            if (listed.Count == 0) return 0;
            HashSet<long> held = new HashSet<long>();
            foreach (long titleId in listed)
            {
                KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
                if (title?.data != null && !title.isRekt() && TitleHolders.Owns(person, title)) held.Add(titleId);
            }
            if (held.Count == 0) return 0;
            int exempt = 0;
            foreach (City city in kingdom.cities)
            {
                if (city?.data == null || city.isRekt() || city.kingdom != kingdom || !city.hasTitle()) continue;
                KingdomTitle title = city.GetTitle();
                if (title?.data != null && !title.isRekt() && held.Contains(title.id)) exempt++;
            }
            return exempt;
        }
        if (!kingdom.hasKing()) return 0;

        HashSet<long> realmTitleIds = new HashSet<long>(kingdom.GetRealmTitleIds());
        List<long> rulerTitleIds = kingdom.king.GetOwnedTitle();
        if (realmTitleIds.Count == 0 || rulerTitleIds == null || rulerTitleIds.Count == 0) return 0;
        HashSet<long> rulerTitles = new HashSet<long>(rulerTitleIds);
        HashSet<long> exemptCityIds = new HashSet<long>();

        foreach (City city in kingdom.cities)
        {
            if (city?.data == null || city.isRekt() || city.kingdom != kingdom || !city.hasTitle()) continue;
            KingdomTitle title = city.GetTitle();
            if (title?.data == null || title.isRekt()) continue;
            if (!realmTitleIds.Contains(title.id) || !rulerTitles.Contains(title.id)) continue;
            if (title.owner != null && title.owner != kingdom.king) continue;
            exemptCityIds.Add(city.id);
        }

        return exemptCityIds.Count;
    }

    public static bool RegisterRealmTitle(this Kingdom kingdom, KingdomTitle title)
    {
        if (!kingdom.IsTitleWithinRealm(title)) return false;
        List<long> titles = kingdom.GetRealmTitleIds();
        if (titles.Contains(title.id)) return false;
        titles.Add(title.id);
        TitleHolders.Touch();
        return true;
    }

    public static bool UnregisterRealmTitle(this Kingdom kingdom, KingdomTitle title)
    {
        if (kingdom == null || title == null || !kingdom.GetRealmTitleIds().Remove(title.id)) return false;
        TitleHolders.Touch();
        return true;
    }

    public static void SyncRealmTitlesFromRuler(this Kingdom kingdom, Actor ruler = null)
    {
        if (kingdom == null || kingdom.isRekt()) return;
        ruler ??= kingdom.hasKing() ? kingdom.king : null;
        // 君主纯数据的国：按人取名下的头衔(国君没有实体也对得上，见 TitleHolders)
        if (ruler == null && KingdomRulers.DataMode(kingdom))
        {
            PersonView person = kingdom.RulerPerson();
            if (!person.Exists) return;
            foreach (long titleId in TitleHolders.Titles(person).ToList())
            {
                KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
                if (kingdom.IsTitleWithinRealm(title)) kingdom.RegisterRealmTitle(title);
            }
            return;
        }
        if (ruler == null || ruler.kingdom != kingdom) return;
        foreach (long titleId in (ruler.GetOwnedTitle() ?? new List<long>()).ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
            if (kingdom.IsTitleWithinRealm(title)) kingdom.RegisterRealmTitle(title);
        }
    }

    public static void TransferRealmTitlesToRuler(this Kingdom kingdom, Actor ruler)
    {
        if (kingdom == null || kingdom.isRekt() || ruler == null || ruler.isRekt() ||
            ruler.kingdom != kingdom) return;
        List<long> realmTitles = kingdom.GetRealmTitleIds();
        foreach (long titleId in realmTitles.ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
            if (title == null || title.isRekt())
            {
                realmTitles.Remove(titleId);
                continue;
            }
            if (title.owner != null && title.owner != ruler)
            {
                title.owner.GetOwnedTitle()?.Remove(title.id);
            }
            ruler.AddOwnedTitle(title);
            title.owner = ruler;
        }

        KingdomTitle mainTitle = ModClass.KINGDOM_TITLE_MANAGER.get(kingdom.GetOrCreate().MainTitle);
        if (mainTitle != null && ruler.GetOwnedTitle()?.Contains(mainTitle.id) == true)
        {
            ruler.SetMainTitle(mainTitle);
        }
    }

    public static void SetMainTitle(this Kingdom k, KingdomTitle title)
    {
        if (k == null || title == null || title.isRekt()) return;
        // 霸府时局里的军府不得自取王国法理，等朝廷册封(见 HegemonCourt.TitleNeedsGrant)；受封的那块照常
        if (k.GetOrCreate().MainTitle != title.id && HegemonCourt.TitleNeedsGrant(k)) return;
        // 现代国家的成员国不持有王国法理：改为受托管理，法理本身归中央元首
        if (ModernTitleCentralization.BlocksMemberMainTitle(k))
        {
            k.SetAdministrativeTitle(title);
            return;
        }
        // 城邦不能建立法理
        if (CityStateService.IsCityState(k)) return;
        if (title.title_capital == null || title.title_capital.isRekt()) return;
        var extraData = k.GetOrCreate();
        var current = ModClass.KINGDOM_TITLE_MANAGER.get(extraData.MainTitle);
        if (current == title)
        {
            KingdomTitle delegatedTitle = ModClass.KINGDOM_TITLE_MANAGER.get(extraData.AdministrativeTitle);
            delegatedTitle?.EndJurisdiction(k, KingdomTitle.JurisdictionAdministration);
            extraData.AdministrativeTitle = -1L;
            if (title.main_kingdom == null)
            {
                title.main_kingdom = k;
            }
            k.GetOrCreate().MainTitle = title.getID();
            k.RegisterRealmTitle(title);
            title.RecordJurisdiction(k, KingdomTitle.JurisdictionHolder);
            delegatedTitle.RefreshAdministrativeDivisionNames();
            return;
        }
        if (current != null && current != title)
        {
            current.EndJurisdiction(k, KingdomTitle.JurisdictionHolder);
            if (current.main_kingdom == k) current.main_kingdom = null;
        }
        if (title.main_kingdom != null && title.main_kingdom != k)
        {
            // 共主兼领(同一位君主)：按人比
            PersonView ownRuler = k.RulerPerson(), holderRuler = title.main_kingdom.RulerPerson();
            if (ownRuler.Exists && holderRuler.Exists && ownRuler.Id > 0 && ownRuler.Id == holderRuler.Id)
            {
                return;
            }
            title.main_kingdom.RemoveMainTitle();
        }
        //正式取得法理后，行政授权关系即被实际头衔所有权取代。
        KingdomTitle delegated = ModClass.KINGDOM_TITLE_MANAGER.get(extraData.AdministrativeTitle);
        delegated?.EndJurisdiction(k, KingdomTitle.JurisdictionAdministration);
        extraData.AdministrativeTitle = -1L;
        TranslateHelper.LogKingdomChangeMainTitle(k, title);
        title.main_kingdom = k;
        k.GetOrCreate().MainTitle = title.getID();
        k.RegisterRealmTitle(title);
        title.RecordJurisdiction(k, KingdomTitle.JurisdictionHolder);
        delegated.RefreshAdministrativeDivisionNames();
    }

    public static void ClearAdministrativeTitle(this Kingdom kingdom)
    {
        if (kingdom == null) return;
        var extra = kingdom.GetOrCreate();
        var previous = ModClass.KINGDOM_TITLE_MANAGER.get(extra.AdministrativeTitle);
        previous?.EndJurisdiction(kingdom, KingdomTitle.JurisdictionAdministration);
        extra.AdministrativeTitle = -1L;
        previous?.RefreshAdministrativeDivisionNames();
    }

    public static void SetAdministrativeTitle(this Kingdom kingdom, KingdomTitle title)
    {
        if (kingdom == null || title == null || title.isRekt()) return;
        if (kingdom.GetMainTitle() != null) return;
        var extraData = kingdom.GetOrCreate();
        KingdomTitle previous = ModClass.KINGDOM_TITLE_MANAGER.get(extraData.AdministrativeTitle);
        if (previous != null && previous != title)
            previous.EndJurisdiction(kingdom, KingdomTitle.JurisdictionAdministration);
        extraData.AdministrativeTitle = title.id;
        title.RecordJurisdiction(kingdom, KingdomTitle.JurisdictionAdministration);
        // Newly created divisions have not calculated their administrative kingdom type yet.
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        if (previous != title) previous.RefreshAdministrativeDivisionNames();
        title.RefreshAdministrativeDivisionNames();
    }

    public static KingdomTitle GetAdministrativeTitle(this Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return null;
        var extraData = kingdom.GetOrCreate();
        KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(extraData.AdministrativeTitle);
        bool isAdministrative = kingdom.IsAdministrativeKingdomType() && kingdom.GetMainTitle() == null;
        if (!isAdministrative)
        {
            title?.EndJurisdiction(kingdom, KingdomTitle.JurisdictionAdministration);
            extraData.AdministrativeTitle = -1L;
            return null;
        }

        bool HasManagedTerritory(KingdomTitle candidate) => candidate != null && !candidate.isRekt() &&
            candidate.city_list != null && kingdom.cities != null && candidate.city_list.Any(kingdom.cities.Contains);
        if (HasManagedTerritory(title)) return title;
        title?.EndJurisdiction(kingdom, KingdomTitle.JurisdictionAdministration);

        //旧存档没有授权字段时，可由行政首府所属法理恢复一次。
        title = kingdom.hasCapital() && kingdom.capital != null && kingdom.capital.hasTitle()
            ? kingdom.capital.GetTitle()
            : null;
        if (!HasManagedTerritory(title))
        {
            title?.EndJurisdiction(kingdom, KingdomTitle.JurisdictionAdministration);
            extraData.AdministrativeTitle = -1L;
            return null;
        }
        extraData.AdministrativeTitle = title.id;
        title.RecordJurisdiction(kingdom, KingdomTitle.JurisdictionAdministration);
        return title;
    }

    // 律令制的道/节度使(军)/都护府，以及郡国并行下分封制的郡、西式的总督区/教区，都是受托管理法理的行政区
    public static bool IsAdministrativeKingdomType(this Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return false;
        // 现代国家的省、州、自治州：法理归中央，自己受托管理(见 ModernTitleCentralization)
        if (ModernTitleCentralization.IsModernDivisionType(kingdom)) return true;
        KingdomType kingdomType = kingdom.GetKingdomType();
        return (kingdom.GetRegime()?.type == RegimeType.LvLing &&
                (kingdomType == KingdomType.LvLing_province ||
                 kingdomType == KingdomType.LvLing_jiedushi ||
                 kingdomType == KingdomType.LvLing_duhufu)) ||
               kingdomType == KingdomType.ZhouFeudalism_jun ||
               kingdomType == KingdomType.Feudalism_intendancy ||
               kingdomType == KingdomType.Feudalism_diocese ||
               kingdomType == KingdomType.YouMu_province ||
               kingdomType == KingdomType.ClassicalRepublic_province ||
               kingdomType == KingdomType.Bakufu_tenryo ||
               kingdomType == KingdomType.LvLing_zhili ||
               kingdomType == KingdomType.Transmigrant_region;
    }

    // 朝廷派官治理的行政区(省、道、州……)：长官是流官，只领官职，不随所辖法理得爵。
    // 世袭的行政区(传子的军府)不算，口径同 ActorExtension.HereditaryRealmRank
    public static bool IsOfficialSeat(this Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.IsEmpire() || !kingdom.IsInEmpire() ||
            !kingdom.IsAdministrativeKingdomType()) return false;
        LeaderSelectMethod? method = kingdom.GetRegime()?.GetLeaderSelectMethod();
        return method.HasValue && method != LeaderSelectMethod.Succession && method != LeaderSelectMethod.Default;
    }

    public static string GetAdministrativeProvinceName(this Kingdom kingdom)
    {
        KingdomTitle title = kingdom.GetAdministrativeTitle();
        if (title == null)
        {
            // 行政区自己握有一块法理(例如由王国转成的军府)时不算"受托管理"，拿不到托管法理——
            // 但它仍然是行政区，名字要用这块法理的省份名，而不是法理名本身(否则"江"法理的军府就叫"江军")。
            KingdomTitle ownTitle = kingdom.IsAdministrativeKingdomType() ? kingdom.GetMainTitle() : null;
            return ownTitle == null || ownTitle.isRekt() ? null : ProvinceFront(kingdom, ownTitle);
        }
        if (!kingdom.CanUseAdministrativeProvinceName(title)) return null;
        return ProvinceFront(kingdom, title);
    }

    // 郡县制的"州"另有州名，取法理首府城名头一个字(见 PrefectureNaming)；道、路、省照省份名
    private static string ProvinceFront(Kingdom kingdom, KingdomTitle title) =>
        kingdom.IsPrefecture() && PrefectureNaming.NameOf(title) is { Length: > 0 } name ? name : GetProvinceName(title);

    public static bool IsPrefecture(this Kingdom kingdom) =>
        kingdom.GetOrCreate().kingdomType == KingdomType.LvLing_province &&
        EmpireCraft.Scripts.GeneralSystems.DynastyNaming.KingdomTypeKey(kingdom, KingdomType.LvLing_province) == "dynasty_province_han";

    // 法理对应的省份名(法理上记录的省份名，没有则用法理首府城名)
    public static string GetTitleProvinceName(this KingdomTitle title) => GetProvinceName(title);

    private static string GetProvinceName(KingdomTitle title)
    {
        if (!string.IsNullOrWhiteSpace(title?.data?.province_name)) return title.data.province_name;
        return title?.title_capital != null && !title.title_capital.isRekt()
            ? title.title_capital.GetCityName()
            : null;
    }

    public static bool CanUseAdministrativeProvinceName(this Kingdom kingdom, KingdomTitle title = null)
    {
        if (kingdom == null || kingdom.isRekt()) return false;
        title ??= kingdom.GetAdministrativeTitle();
        if (title == null || title.isRekt()) return false;

        List<Kingdom> administrations = KingdomTitleRelationResolver.FindCurrentAdministrations(title);
        long capitalControllerId = title.title_capital?.kingdom?.id ?? -1L;
        long holderId = AdministrativeDivisionNameRules.SelectProvinceNameHolder(capitalControllerId,
            administrations.Select(administration => administration.id));
        return holderId == kingdom.id;
    }

    public static void RefreshAdministrativeDivisionNames(this KingdomTitle title)
    {
        if (title == null || title.isRekt()) return;
        foreach (Kingdom administration in KingdomTitleRelationResolver.FindCurrentAdministrations(title))
        {
            EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(administration);
        }
    }

    public static void RemoveMainTitle(this Kingdom k)
    {
        KingdomTitle kt = ModClass.KINGDOM_TITLE_MANAGER.get(k.GetOrCreate().MainTitle);
        if (kt != null)
        {
            kt.EndJurisdiction(k, KingdomTitle.JurisdictionHolder);
            kt.main_kingdom = null;
        }
        KingdomExtraData data = k.GetOrCreate();
        data.MainTitle = -1L;
        data.last_logged_title_capital_title = -1L;
        data.last_logged_title_capital_city = -1L;
    }
    
    public static KingdomTitle GetMainTitle(this Kingdom k)
    {
        if (k == null) return null;
        if (GetOrCreate(k) == null) return null;
        KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(GetOrCreate(k).MainTitle);
        if (title == null || title.isRekt() || title.title_capital == null || title.title_capital.isRekt())
        {
            title?.EndJurisdiction(k, KingdomTitle.JurisdictionHolder);
            k.GetOrCreate().MainTitle = -1L;
            return null;
        }

        if (title.main_kingdom != null && title.main_kingdom != k)
        {
            title.EndJurisdiction(k, KingdomTitle.JurisdictionHolder);
            k.GetOrCreate().MainTitle = -1L;
            return null;
        }

        if (title.main_kingdom == null)
        {
            title.main_kingdom = k;
        }

        // The realm owns its established main title. Succession changes the
        // personal holder, while relocation or loss of the de jure capital does
        // not silently erase the realm's title and name.
        // 只读查询不用原版 hasKing()：它见君主已死会当场 removeKing，把这里变成继承入口
        // (继承途中取国名又查回来就停不下来，见 KingdomPatch.emperor_left)
        Actor ruler = k.king != null && k.king.isAlive() ? k.king : null;
        if (ruler != null && title.owner != ruler)
        {
            title.owner?.GetOwnedTitle()?.Remove(title.id);
            ruler.AddOwnedTitle(title);
            title.owner = ruler;
        }
        k.RegisterRealmTitle(title);
        title.RecordJurisdiction(k, KingdomTitle.JurisdictionHolder);

        return title;
    }

    public static bool HasMainTitle(this Kingdom k)
    {
        return k.GetMainTitle() != null;
    }

    public static bool IsDeJureTitleAcquisitionBlocked(this Kingdom kingdom, Empire titleEmpire = null)
    {
        if (kingdom == null || kingdom.isRekt() || HegemonCourt.TitleNeedsGrant(kingdom)) return true;
        Empire empire = titleEmpire ?? kingdom.GetEmpire();
        if (empire == null || kingdom.GetEmpire() != empire) return false;
        KingdomType kingdomType = kingdom.GetKingdomType();
        // 郡与律令制的道同样按行政区对待
        bool isLvLing = empire.CoreKingdom?.GetRegime()?.type == RegimeType.LvLing ||
                        kingdomType == KingdomType.ZhouFeudalism_jun ||
                        kingdomType == KingdomType.Feudalism_intendancy ||
                        kingdomType == KingdomType.Feudalism_diocese ||
                        kingdomType == KingdomType.YouMu_province;
        bool isProvinceOrMilitary = kingdomType == KingdomType.LvLing_province ||
                                    kingdomType == KingdomType.LvLing_jiedushi ||
                                    kingdomType == KingdomType.LvLing_duhufu ||
                                    kingdomType == KingdomType.ZhouFeudalism_jun ||
                                    kingdomType == KingdomType.Feudalism_intendancy ||
                                    kingdomType == KingdomType.Feudalism_diocese ||
                                    kingdomType == KingdomType.YouMu_province;
        return DeJureTitleBindingRules.IsAdministrativeAcquisitionBlocked(isLvLing,
            isProvinceOrMilitary, empire.Mandate);
    }

    public static bool CanPursueDeJureTitle(this Kingdom kingdom, Empire titleEmpire = null)
    {
        if (kingdom == null || kingdom.isRekt()) return false;
        // Tributaries may only receive an imperial-core title through the petition plot.
        if (kingdom.HasTakenAlliance()) return false;
        Empire empire = titleEmpire ?? kingdom.GetEmpire();
        if (kingdom.IsDeJureTitleAcquisitionBlocked(empire)) return false;
        if (empire?.CoreKingdom == kingdom) return true;
        if (kingdom.GetRegime()?.IsAllowDiplomacy() == true) return true;
        if (empire == null || kingdom.GetEmpire() != empire ||
            empire.CoreKingdom?.GetRegime()?.type != RegimeType.LvLing) return false;
        KingdomType kingdomType = kingdom.GetKingdomType();
        bool isProvinceOrMilitary = kingdomType == KingdomType.LvLing_province ||
                                    kingdomType == KingdomType.LvLing_jiedushi ||
                                    kingdomType == KingdomType.LvLing_duhufu;
        return isProvinceOrMilitary && empire.Mandate <= DeJureTitleBindingRules.WeakMandateThreshold;
    }

    public static bool ReconcileMainTitle(this Kingdom kingdom,
        IEnumerable<KingdomTitle> newlyAcquiredTitles = null)
    {
        // 头衔按人(见 TitleHolders)：国君没有实体也核
        if (kingdom == null || kingdom.isRekt() || !kingdom.HasRulerPerson() || !kingdom.hasCapital() || HegemonCourt.TitleNeedsGrant(kingdom)) return false;
        KingdomExtraData kingdomData = kingdom.GetOrCreate();
        List<long> ownedTitleIds = TitleHolders.Titles(kingdom.RulerPerson());
        KingdomTitle storedTitle = ModClass.KINGDOM_TITLE_MANAGER.get(kingdomData.MainTitle);

        bool IsStoredTitleUsable(KingdomTitle title)
        {
            return title != null && !title.isRekt() && title.title_capital != null &&
                   !title.title_capital.isRekt() &&
                   (title.main_kingdom == null || title.main_kingdom == kingdom);
        }

        bool IsNewTitleUsable(KingdomTitle title)
        {
            return title != null && !title.isRekt() && title.title_capital != null &&
                   !title.title_capital.isRekt() && title.title_capital.kingdom == kingdom &&
                   kingdom.cities.Contains(title.title_capital) &&
                   (title.main_kingdom == null || title.main_kingdom == kingdom) &&
                   TitleHolders.RulerHoldsOrListed(kingdom, title, ownedTitleIds);
        }

        // An established realm title has priority over later capital changes.
        // New titles are considered only when the realm has never had one or its
        // recorded title was explicitly dissolved/transferred.
        KingdomTitle preferred = IsStoredTitleUsable(storedTitle) ? storedTitle : null;
        if (preferred == null)
        {
            preferred = kingdom.GetCapitalMainTitleCandidate();
            if (!IsNewTitleUsable(preferred)) preferred = null;
        }
        if (preferred == null && newlyAcquiredTitles != null)
            preferred = newlyAcquiredTitles.FirstOrDefault(IsNewTitleUsable);
        if (preferred == null)
            preferred = ownedTitleIds.Select(ModClass.KINGDOM_TITLE_MANAGER.get).FirstOrDefault(IsNewTitleUsable);
        if (preferred == null)
        {
            if (storedTitle != null)
            {
                storedTitle.EndJurisdiction(kingdom, KingdomTitle.JurisdictionHolder);
                if (storedTitle.main_kingdom == kingdom) storedTitle.main_kingdom = null;
            }
            bool cleared = kingdomData.MainTitle != -1L;
            kingdomData.MainTitle = -1L;
            kingdomData.last_logged_title_capital_title = -1L;
            kingdomData.last_logged_title_capital_city = -1L;
            return cleared;
        }

        bool controlsTitleCapital = preferred.title_capital.kingdom == kingdom &&
                                    kingdom.cities.Contains(preferred.title_capital);
        // 还于旧都后的首都锚定(见 CoreCapitalRestorationSystem.IsAnchored)：主封号照常设置，只是不动首都
        bool capitalChanged = controlsTitleCapital && kingdom.capital != preferred.title_capital &&
                              !CoreCapitalRestorationSystem.IsAnchored(kingdom);
        bool titleChanged = storedTitle != preferred || storedTitle?.main_kingdom != kingdom;
        if (!capitalChanged && !titleChanged)
        {
            kingdom.GetEmpire()?.SynchronizeLandedLegalTitles(kingdom);
            return false;
        }

        if (capitalChanged)
        {
            kingdom.setCapital(preferred.title_capital);
            if (kingdom.capital != preferred.title_capital) return false;
        }

        kingdom.SetMainTitle(preferred);
        if (kingdom.GetMainTitle() != preferred) return false;
        kingdom.GetEmpire()?.SynchronizeLandedLegalTitles(kingdom);
        if (capitalChanged &&
            (kingdomData.last_logged_title_capital_title != preferred.id ||
             kingdomData.last_logged_title_capital_city != preferred.title_capital.id))
        {
            kingdomData.last_logged_title_capital_title = preferred.id;
            kingdomData.last_logged_title_capital_city = preferred.title_capital.id;
            TranslateHelper.LogKingdomChangeCapitalToTitle(kingdom, preferred);
        }
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        return true;
    }

    public static bool TrySetPreferredMainTitle(this Kingdom k, KingdomTitle title)
    {
        if (k == null || title == null || title.isRekt()) return false;
        if (title.title_capital == null || title.title_capital.isRekt()) return false;
        if (k.capital == null || k.capital.isRekt() || title.title_capital != k.capital) return false;

        var current = k.GetMainTitle();
        bool shouldReplace = current == null;

        if (!shouldReplace && current != title)
        {
            bool currentInvalid = current.title_capital == null || current.title_capital.isRekt();
            shouldReplace = currentInvalid;
        }

        if (!shouldReplace) return false;

        k.SetMainTitle(title);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(k);
        return true;
    }

    public static KingdomTitle GetCapitalMainTitleCandidate(this Kingdom kingdom)
    {
        if (kingdom == null || !kingdom.HasRulerPerson() || !kingdom.hasCapital()) return null;
        if (!kingdom.capital.hasTitle()) return null;
        var title = kingdom.capital.GetTitle();
        if (title == null || title.isRekt()) return null;
        if (!TitleHolders.RulerHoldsOrListed(kingdom, title, null)) return null;
        return title;
    }

    public static bool CanDeclareDeJureTitleWar(this Kingdom claimant, Kingdom holder,
        KingdomTitle title)
    {
        if (claimant == null || holder == null || title == null || claimant == holder ||
            claimant.isRekt() || holder.isRekt() || !claimant.HasRulerPerson() || !holder.HasRulerPerson() ||
            title.isRekt() || title.data == null || title.title_capital == null ||
            title.title_capital.isRekt() || title.title_capital.kingdom != claimant ||
            title.FindMainTitleKingdom() != holder ||
            title.FindRealmTitleHolder() != holder) return false;

        (int controlled, int total) = claimant.CountOwnedDeJureTitleZones(title);
        return DeJureTitleClaimRules.ControlsRequiredShare(controlled, total) &&
               FeudalVassalService.CanDeclareExternalWar(claimant, holder);
    }

    public static Kingdom FindRealmTitleHolder(this KingdomTitle title)
    {
        if (title == null || title.isRekt()) return null;
        if (title.main_kingdom != null && !title.main_kingdom.isRekt() &&
            title.main_kingdom.GetRealmTitleIds().Contains(title.id))
        {
            return title.main_kingdom;
        }

        // 主人是哪国之君(按人认，见 TitleHolders)
        Kingdom ownerKingdom = KingdomRulers.RealmOf(TitleHolders.Owner(title));
        if (ownerKingdom != null && !ownerKingdom.isRekt() && ownerKingdom.GetRealmTitleIds().Contains(title.id))
        {
            return ownerKingdom;
        }

        return World.world?.kingdoms?.list?.FirstOrDefault(kingdom => kingdom != null &&
            !kingdom.isRekt() && kingdom.GetRealmTitleIds().Contains(title.id));
    }

    public static Kingdom FindMainTitleKingdom(this KingdomTitle title)
    {
        if (title == null || title.isRekt()) return null;
        if (title.main_kingdom != null && !title.main_kingdom.isRekt() &&
            title.main_kingdom.GetOrCreate().MainTitle == title.id)
        {
            return title.main_kingdom;
        }

        return World.world?.kingdoms?.list?.FirstOrDefault(kingdom => kingdom != null &&
            !kingdom.isRekt() && kingdom.GetOrCreate().MainTitle == title.id);
    }

    private static bool HoldsAnyCity(Kingdom kingdom, KingdomTitle title)
    {
        foreach (City city in title.getCities())
            if (city != null && city.kingdom == kingdom) return true;
        return false;
    }

    public static bool CanAcquireDeJureTitleWithoutWar(this Kingdom kingdom,
        KingdomTitle title)
    {
        if (kingdom == null || kingdom.isRekt() || title?.data == null || title.isRekt()) return false;
        // 首府不在手里、一座城也不占的肯定取不了，先排除(君主取头衔时全图法理逐块问，别每块都数一遍地块)
        if (title.title_capital?.kingdom != kingdom && !HoldsAnyCity(kingdom, title)) return false;
        if (!kingdom.HasRulerPerson() || title.FindMainTitleKingdom() != null || HegemonCourt.TitleNeedsGrant(kingdom)) return false;

        // An imperial title with no local main realm is still owned, not vacant.
        if (kingdom.IsDeJureTitleHeldBySovereign(title)) return false;

        bool controlsTitleCapital = title.title_capital != null &&
                                    !title.title_capital.isRekt() &&
                                    title.title_capital.kingdom == kingdom;
        (int controlled, int total) = kingdom.CountOwnedDeJureTitleZones(title);
        return DeJureTitleClaimRules.CanAcquireWithoutWar(controlsTitleCapital,
            controlled, total);
    }

    public static bool IsDeJureTitleHeldBySovereign(this Kingdom kingdom, KingdomTitle title)
    {
        Empire empire = kingdom?.GetEmpire();
        if (empire == null || title == null || kingdom == empire.CoreKingdom) return false;
        // 皇帝按人认(没有实体也算，见 KingdomRulers / TitleHolders)
        PersonView emperor = empire.EmperorPerson;
        return emperor.Exists && emperor.Alive && !KingdomRulers.IsRulerOf(emperor, kingdom) &&
               TitleHolders.Owns(emperor, title);
    }

    public static (int controlled, int total) CountOwnedDeJureTitleZones(this Kingdom kingdom,
        KingdomTitle title)
    {
        if (kingdom == null || title == null || title.isRekt()) return (0, 0);
        int controlled = 0;
        int total = 0;
        HashSet<int> seenZones = new HashSet<int>();
        foreach (City city in title.getCities())
        {
            if (city == null || city.isRekt() || city.zones == null) continue;
            foreach (TileZone zone in city.zones)
            {
                if (zone == null || zone.world_edge || zone.city != city || !seenZones.Add(zone.id)) continue;
                total++;
                if (city.kingdom == kingdom) controlled++;
            }
        }
        return (controlled, total);
    }

    public static List<KingdomTitle> InheritRealmTitles(this Kingdom successor,
        Kingdom defeated, IEnumerable<long> titleIds)
    {
        List<KingdomTitle> inherited = new List<KingdomTitle>();
        if (successor == null || successor.isRekt() || !successor.HasRulerPerson() || titleIds == null)
            return inherited;
        PersonView heir = successor.RulerPerson();

        List<long> successorTitles = successor.GetRealmTitleIds();
        List<long> defeatedTitles = defeated != null && !defeated.isRekt()
            ? defeated.GetRealmTitleIds()
            : null;
        foreach (long titleId in titleIds.Distinct().ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(titleId);
            if (title == null || title.isRekt()) continue;
            title.owner?.GetOwnedTitle()?.Remove(title.id);
            if (defeated != null && defeated.GetOrCreate().MainTitle == title.id)
            {
                defeated.RemoveMainTitle();
            }
            defeatedTitles?.Remove(title.id);
            title.EndJurisdiction(defeated, KingdomTitle.JurisdictionHolder);
            if (title.main_kingdom == defeated) title.main_kingdom = null;
            Kingdom staleMainKingdom = title.main_kingdom;
            if (staleMainKingdom != null && staleMainKingdom != successor)
            {
                if (staleMainKingdom.GetOrCreate().MainTitle == title.id)
                    staleMainKingdom.RemoveMainTitle();
                else
                    staleMainKingdom.UnregisterRealmTitle(title);
                title.EndJurisdiction(staleMainKingdom, KingdomTitle.JurisdictionHolder);
                title.main_kingdom = null;
            }
            // 记到胜者国君名下(没有实体的按人记，见 TitleHolders)
            TitleHolders.Grant(heir, title);
            if (!successorTitles.Contains(title.id)) successorTitles.Add(title.id);
            TitleHolders.Touch();
            inherited.Add(title);
        }

        successor.ReconcileMainTitle(inherited);
        successor.GetEmpire()?.SynchronizeLandedLegalTitles(successor);
        return inherited;
    }

    public static KingdomTitle GetAncestralMainTitleCandidate(this Kingdom kingdom)
    {
        if (kingdom == null || !kingdom.HasRulerPerson()) return null;
        PersonView ruler = kingdom.RulerPerson();
        var clan = ruler.Body != null ? ruler.Body.GetSpecificClan() : ruler.Identity?._specificClan;
        var city = clan?.GetAncestralCity();
        if (city == null || city.isRekt() || !city.hasTitle()) return null;
        var title = city.GetTitle();
        if (title == null || title.isRekt()) return null;
        if (!TitleHolders.RulerHoldsOrListed(kingdom, title, null)) return null;
        return title;
    }

    public static bool CanBecomeEmpire(this Kingdom k)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.BlocksEmpireFormation(k)) return false;
        if (!k.HasRulerPerson()) return false;
        if (k.IsInEmpire()) return false;
        if (k.isRekt() || k.IsEmpire()) return false;
        string culture = CultureService.GetRealmCulture(k);
        if (!CultureService.IsValidCulture(culture) ||
            !k.IsStrongestEmpireCandidateOfCulture()) return false;
        if (EmpireFormationService.Population(k) < EmpireFormationService.MinimumPopulation) return false;

        EmpireCore riseCore = EmpireCoreManager.GetRiseCandidateCore(k);
        if (riseCore != null)
        {
            int controlledCount = EmpireCoreManager.GetControlledCoreTitleCount(riseCore, k);
            int requiredCount = EmpireCoreManager.GetRequiredRiseTitleCount(riseCore);
            if (controlledCount < requiredCount)
            {
                return false;
            }

            KingdomTitle capitalTitle = k.capital?.GetTitle();
            if (capitalTitle != null && EmpireCoreManager.ContainsTitle(riseCore, capitalTitle))
            {
                List<City> coreCities = EmpireCoreManager.GetCities(riseCore);
                int totalCityCount = coreCities.Count(c => c != null && !c.isRekt());
                if (totalCityCount <= 0)
                {
                    return false;
                }

                int controlledCityCount = coreCities.Count(c => c != null && !c.isRekt() && c.kingdom == k);
                int requiredCityCount = (int)Math.Ceiling(totalCityCount / 2f);
                if (controlledCityCount < requiredCityCount)
                {
                    return false;
                }
            }

            return true;
        }

        return true;
    }

    public static bool IsStrongestEmpireCandidateOfCulture(this Kingdom k)
    {
        if (!IsEligibleEmpireCultureCandidate(k)) return false;
        string culture = CultureService.GetRealmCulture(k);
        if (!CultureService.IsValidCulture(culture)) return false;
        HashSet<Kingdom> bloc = EmpireFormationService.GetBlocMembers(k).ToHashSet();
        return !World.world.kingdoms.Any(other =>
            other != k && !bloc.Contains(other) &&
            IsEligibleEmpireCultureCandidate(other) &&
            string.Equals(CultureService.GetRealmCulture(other), culture, StringComparison.Ordinal) &&
            IsStrongerEmpireCandidate(other, k));
    }

    // 有君主、君主是本国的人(有实体的看实体所在的国；没有实体的君主就是本国国官职的任上者)
    private static bool RulerAtHome(Kingdom kingdom)
    {
        PersonView ruler = kingdom.RulerPerson();
        return ruler.Exists && (ruler.Body == null || ruler.Body.kingdom == kingdom);
    }

    private static bool IsEligibleEmpireCultureCandidate(Kingdom kingdom)
    {
        return kingdom != null && RulerAtHome(kingdom) &&
               EmpireFormationService.MeetsBaseRequirements(kingdom) &&
               !EmpireFormationService.IsInFailureCooldown(kingdom);
    }

    internal static bool IsStrongerEmpireCandidate(Kingdom candidate, Kingdom incumbent)
    {
        double candidatePower = EmpireFormationService.GetBlocPower(candidate);
        double incumbentPower = EmpireFormationService.GetBlocPower(incumbent);
        if (Math.Abs(candidatePower - incumbentPower) > 0.0001d)
            return candidatePower > incumbentPower;

        int candidatePopulation = EmpireFormationService.GetBlocMembers(candidate).Sum(member => member.getPopulationPeople());
        int incumbentPopulation = EmpireFormationService.GetBlocMembers(incumbent).Sum(member => member.getPopulationPeople());
        if (candidatePopulation != incumbentPopulation)
            return candidatePopulation > incumbentPopulation;

        int candidateMilitary = EmpireFormationService.GetBlocMembers(candidate).Sum(member => member.countTotalWarriors());
        int incumbentMilitary = EmpireFormationService.GetBlocMembers(incumbent).Sum(member => member.countTotalWarriors());
        if (candidateMilitary != incumbentMilitary)
            return candidateMilitary > incumbentMilitary;

        return candidate.id < incumbent.id;
    }
    public static KingdomExtraData GetOrCreate(this Kingdom a, bool isSave = false)
    {
        var ed = a.GetOrCreate<Kingdom, KingdomExtraData>(isSave);
        return ed;
    }

    public static double GetFiedTimestamp(this Kingdom k)
    {
        return GetOrCreate(k).TimestampBeFeifed;
    }

    public static void SetFiedTimestamp(this Kingdom k, double v)
    {
        GetOrCreate(k).TimestampBeFeifed = v;
    }

    public static string EnsureKingdomCoreName(this Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return kingdom.data.name ?? "";
        bool rekt = kingdom.isRekt();
        if (!rekt)
        {
            KingdomExtraData data = kingdom.GetOrCreate();
            if (!string.IsNullOrWhiteSpace(data.core_name))
            {
                if (string.IsNullOrEmpty(data.core_name_source))
                {
                    data.core_name_source = kingdom.data.name ?? "";
                    return data.core_name;
                }
                if (string.Equals(data.core_name_source, kingdom.data.name ?? "", StringComparison.Ordinal) ||
                    kingdom.IsFactionRebelling() || kingdom.IsLocalRebelling()) return data.core_name;
            }
        }

        string coreName = "";
        try
        {
            coreName = ExtractKingdomFront(kingdom, kingdom.data.name);
            if (!rekt && !string.IsNullOrWhiteSpace(coreName))
            {
                string suffix = kingdom.GetKingdomTypeSuffixText();
                if (!string.IsNullOrWhiteSpace(suffix) && string.Equals(coreName, suffix, StringComparison.Ordinal))
                {
                    coreName = "";
                }
            }

            if (string.IsNullOrWhiteSpace(coreName))
            {
                if (rekt) return kingdom.data.name?.Trim() ?? "";
                coreName = GetKingdomFrontFallback(kingdom);
            }
        }
        catch
        {
            coreName = "";
        }

        if (string.IsNullOrWhiteSpace(coreName)) coreName = kingdom.data.name?.Trim() ?? "";
        if (!rekt && !string.IsNullOrWhiteSpace(coreName))
        {
            try { kingdom.SetKingdomCoreName(coreName); } catch { }
        }
        return coreName;
    }

    public static bool HasCustomCountryNaming(this Kingdom kingdom)
    {
        if (kingdom?.data == null ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return false;
        KingdomExtraData data = kingdom.GetOrCreate();
        return !string.IsNullOrWhiteSpace(data.custom_country_name) ||
               !string.IsNullOrWhiteSpace(data.custom_country_prefix) ||
               !string.IsNullOrWhiteSpace(data.custom_country_suffix);
    }

    public static string GetCustomCountryName(this Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        return kingdom.GetOrCreate().custom_country_name?.Trim() ?? "";
    }

    public static string GetCustomCountrySuffix(this Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        return kingdom.GetOrCreate().custom_country_suffix?.Trim() ?? "";
    }

    // 没设简称的，取前缀和国号。
    public static string GetCustomCountryShortName(this Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        KingdomExtraData data = kingdom.GetOrCreate();
        string shortName = data.custom_country_short_name?.Trim();
        if (!string.IsNullOrWhiteSpace(shortName)) return shortName;
        string name = kingdom.GetCustomCountryName();
        // 国名带君主称号、国家已改行共和的(见 RepublicNameSuffix)：简称剥掉称号
        if (GovernmentFormLogic.MonarchTitle(name) != null && !string.IsNullOrEmpty(kingdom.RepublicNameSuffix())) name = GovernmentFormLogic.StripMonarchTitle(name);
        return data.custom_country_prefix + name;
    }

    // 剧本把君主称号写进了国名(「比利时王国」，冷战剧本跑出共和国还叫「沙特阿拉伯王国」)：
    // 这国的帝国已是共和国时给执政理念的国号后缀，没有的现挑一个记下(同 Empire.GetBaseEmpireFullName)；不是共和国给空
    public static string RepublicNameSuffix(this Kingdom kingdom)
    {
        Empire empire = kingdom?.data == null ? null : kingdom.GetEmpire();
        if (empire?.data == null || empire.CoreKingdom != kingdom || !RepublicSystem.IsRepublic(empire)) return "";
        KingdomExtraData data = kingdom.GetOrCreate();
        if (string.IsNullOrWhiteSpace(data.ideology_country_suffix))
            data.ideology_country_suffix = PartySystem.PickCountrySuffix(empire, IdeologyFamilies.StateIdeology(empire));
        return data.ideology_country_suffix ?? "";
    }

    // 全称用前缀、国号和后缀；没有自定义国号时沿用 front。
    public static string GetCustomCountryFullName(this Kingdom kingdom, string front)
    {
        string name = kingdom.GetCustomCountryName();
        string prefix = kingdom?.data != null ? kingdom.GetOrCreate().custom_country_prefix : "";
        string body = prefix + (!string.IsNullOrWhiteSpace(name) ? name : front);
        string suffix = kingdom.GetCustomCountrySuffix();
        // 国名带君主称号、已改行共和的接执政理念的国号后缀，称号由下面的国体字样合并剥掉(见 RepublicNameSuffix)
        if (string.IsNullOrWhiteSpace(suffix) && GovernmentFormLogic.MonarchTitle(body) != null)
            suffix = GovernmentFormLogic.RepublicTail(body, suffix, true, kingdom.RepublicNameSuffix());
        // 国名已带国体字样的不叠(见 OverallHelperFunc.MergeStateSuffix)
        OverallHelperFunc.MergeStateSuffix(ref body, ref suffix);
        return OverallHelperFunc.JoinNameParts(body, suffix);
    }

    public static void SetCustomCountryName(this Kingdom kingdom, string value) => SetCustomCountryName(kingdom, value, "");

    public static void SetCustomCountryName(this Kingdom kingdom, string value, string prefix)
    {
        if (kingdom?.data == null ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return;
        KingdomExtraData data = kingdom.GetOrCreate();
        data.custom_country_name = value ?? "";
        data.custom_country_prefix = prefix ?? "";
        data.custom_country_short_name = "";
    }

    public static void SetCustomCountryShortName(this Kingdom kingdom, string value)
    {
        if (kingdom?.data == null ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return;
        kingdom.GetOrCreate().custom_country_short_name = value ?? "";
    }

    public static void SetCustomCountrySuffix(this Kingdom kingdom, string value)
    {
        if (kingdom?.data == null ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return;
        kingdom.GetOrCreate().custom_country_suffix = value ?? "";
    }

    public static string GetAutomaticKingdomName(this Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return kingdom.data.name ?? "";
        // 受赐的国号(见 SubTianxia.Bestow)；起兵期间照旧顶着起事的名号
        if (!kingdom.IsFactionRebelling() && !kingdom.IsLocalRebelling() &&
            EmpireCraft.Scripts.GeneralSystems.SubTianxia.BestowedName(kingdom) is { Length: > 0 } bestowed) return bestowed;
        string band = EmpireCraft.Scripts.GeneralSystems.FactionRebelNaming.BandName(kingdom);
        if (band.Length > 0) return band;
        // 旧档和交战中的政权可能缓存着旧核心名；显示时按现都城的法理状态解析，不等和平后同步。
        if (!kingdom.isRekt() && !kingdom.IsEmpire() && !kingdom.HasMainTitle() &&
            !kingdom.IsFactionRebelling() && !kingdom.IsLocalRebelling())
        {
            string name = GetKingdomFrontFallback(kingdom);
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        string coreName = kingdom.EnsureKingdomCoreName();
        // 成员国与朝代同名(燕朝底下的燕国)：改以都城为名(北平国)；独立了、或朝代改名不再叫这个，自然恢复原名
        // (用户 2026-10-27 截图燕朝分出"燕国"："可以给他改名，使用省份名称加国，除非他独立或者改朝换代不用燕为朝代名称了")
        if (!kingdom.isRekt() && !kingdom.IsEmpire() && kingdom.capital != null && !string.IsNullOrWhiteSpace(coreName) &&
            kingdom.GetEmpire() is Empire empire && !empire.isRekt() && !empire.IsArchived() &&
            string.Equals(coreName, empire.GetEmpireName(), StringComparison.Ordinal))
        {
            string place = kingdom.capital.GetCityName();
            if (!string.IsNullOrWhiteSpace(place) && !string.Equals(place, coreName, StringComparison.Ordinal)) return place;
        }
        // 奉表归附的(用户 2026-11-08 "这个归顺之后的西和顺是个什么鬼")：在归附的帝国里撤了原来的国号，按都城称呼；
        // 离了这个帝国自然恢复原名
        if (!kingdom.isRekt() && !kingdom.IsEmpire() && kingdom.capital != null &&
            kingdom.GetEmpire() is Empire host && host.id == kingdom.GetOrCreate().submitted_empire_id)
        {
            string seat = kingdom.capital.GetCityName();
            if (!string.IsNullOrWhiteSpace(seat)) return seat;
        }
        return coreName;
    }

    public static string GetKingdomName(this Kingdom kingdom)
    {
        // CoreSystemObject.name dereferences data directly, but disposed kingdoms keep a
        // non-null object reference after their data has been cleared.
        if (kingdom?.data == null) return "";
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return kingdom.data.name ?? "";
        string customName = kingdom.GetCustomCountryShortName();
        return !string.IsNullOrWhiteSpace(customName) ? customName : kingdom.GetAutomaticKingdomName();
    }

    public static string GetKingdomFullName(this Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        try
        {
            if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return kingdom.data.name ?? "";
            if (kingdom.HasCustomCountryNaming())
            {
                return kingdom.GetCustomCountryFullName(kingdom.GetKingdomName());
            }
            // 现代核心王国就是该政府本身。统一走 Empire 的完整名称，保证临时政府在
            // 王国提示框、地图铭牌和政府列表中都使用同一套理念命名。
            if (kingdom.IsEmpire() && kingdom.GetRegime()?.type == RegimeType.Modern)
            {
                Empire government = kingdom.GetEmpire();
                if (government != null && !government.IsArchived() && !government.isRekt())
                    return government.GetEmpireFullName();
            }
            string band = EmpireCraft.Scripts.GeneralSystems.FactionRebelNaming.BandName(kingdom);
            if (band.Length > 0) return band;
            // 废了国王、护国公当政的(见 EstatesSystem.Showdown)
            if (EmpireCraft.Scripts.GeneralSystems.EstatesSystem.Commonwealth(kingdom))
                return string.Format(LM.Get("estates_commonwealth_name"), kingdom.GetKingdomName());
            // 尚未组建正常政府的现代势力统一按理念命名；有法理也不会一律显示成军阀。
            if (WarlordEraSystem.TryGetNonGovernmentKingdomName(kingdom, out string armedName)) return armedName;
            string ideologySuffix = kingdom.GetOrCreate().ideology_country_suffix;
            // 没有法理的现代势力("某某人民革命军"等)：前缀用都城名，不用原版建国时随机起的国名
            if (!kingdom.isRekt() && kingdom.GetRegime()?.type == RegimeType.Modern &&
                !kingdom.HasMainTitle() && !string.IsNullOrWhiteSpace(ideologySuffix))
                return OverallHelperFunc.JoinNameParts(kingdom.GetModernUntitledFront(), ideologySuffix);
            if (!kingdom.isRekt() && (kingdom.IsFactionRebelling() || kingdom.IsLocalRebelling()))
            {
                string rebelName = kingdom.data.name?.UseLocalizedNameSeparator() ?? "";
                // 旧存档里没有法理的叛军：名号前缀可能还是原版随机国名，显示时换成都城名
                string randomName = kingdom.HasMainTitle() ? "" : kingdom.GetInitialRandomKingdomName();
                string capitalName = kingdom.capital?.GetCityName();
                if (!string.IsNullOrWhiteSpace(randomName) && !string.IsNullOrWhiteSpace(capitalName) &&
                    randomName != capitalName && rebelName.StartsWith(randomName, StringComparison.Ordinal))
                    rebelName = capitalName + rebelName.Substring(randomName.Length);
                return rebelName;
            }
            if (!string.IsNullOrWhiteSpace(ideologySuffix))
            {
                // 国名已带国体字样的不叠(见 OverallHelperFunc.MergeStateSuffix)
                string body = kingdom.GetKingdomName(), tail = ideologySuffix;
                OverallHelperFunc.MergeStateSuffix(ref body, ref tail);
                return OverallHelperFunc.JoinNameParts(body, tail);
            }
            string coreName = kingdom.GetAutomaticKingdomName();
            if (string.IsNullOrWhiteSpace(coreName)) return kingdom.data.name ?? "";
            if (kingdom.isRekt()) return coreName;
            string typeName = kingdom.GetKingdomTypeSuffixText();
            OverallHelperFunc.MergeStateSuffix(ref coreName, ref typeName);
            return OverallHelperFunc.FormatKingdomFullName(coreName, typeName, kingdom.GetEmpireCraftCulture());
        }
        catch
        {
            return kingdom.data.name?.UseLocalizedNameSeparator() ?? "";
        }
    }

    private static string GetKingdomFrontFallback(Kingdom kingdom)
    {
        if (kingdom?.data == null) return "";
        // 汉化的行政区名、离了那个帝国后自己的法理名(见 AdministrativeFront)
        if (kingdom.AdministrativeFront(kingdom.GetKingdomType(), out string aliasFront, out _)) return aliasFront;
        // 第二直隶以京名为号(见 MultiCapitalSystem.Zhili)
        string zhiliFront = EmpireCraft.Scripts.GeneralSystems.MultiCapitalSystem.ZhiliFront(kingdom);
        if (!string.IsNullOrWhiteSpace(zhiliFront)) return zhiliFront;
        string administrativeName = kingdom.GetAdministrativeProvinceName();
        if (!string.IsNullOrWhiteSpace(administrativeName))
        {
            return administrativeName;
        }
        var title = kingdom.GetMainTitle();
        if (!string.IsNullOrWhiteSpace(title?.data?.name))
        {
            return title.data.name;
        }

        return kingdom.GetUntitledKingdomName();
    }

    // 汉化的行政区名(见 KingdomExtraData.admin_name)：还是 admin_empire 这个帝国的律令制行政区(都护府、羁縻州、军府、道)时，
    // 名是 admin_name、类型后缀是 admin_back(为空照政区类型)；离了这个帝国、自己又没有王国法理时，名照都城所在的王国法理
    // (恢复自己的法理名字：安西都护府叛去成了龟兹国，不再是"安西都护府苏丹国")。不适用返回 false
    // 还是军府、都护府的，换了朝廷、脱离了帝国也照原来的地名；改奉别的朝廷的道照法理的省份名。都不用王国法理名
    // (用户 2026-12-18 截图江南西道改奉东唐后成了"赣军"："只要还是节度使就没办法用王国法理""只能用省份")
    public static bool AdministrativeFront(this Kingdom kingdom, KingdomType type, out string front, out string back)
    {
        front = back = null;
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.IsEmpire()) return false;
        KingdomExtraData data = kingdom.GetOrCreate();
        if (string.IsNullOrWhiteSpace(data.admin_name)) return false;
        Empire empire = kingdom.GetEmpire();
        if (empire != null && empire.id == data.admin_empire || type is KingdomType.LvLing_jiedushi or KingdomType.LvLing_duhufu)
        {
            if (type is not (KingdomType.LvLing_duhufu or KingdomType.LvLing_jimizhou or KingdomType.LvLing_jiedushi or
                KingdomType.LvLing_province)) return false;
            // 剧本写的全名带着"道""路"(岭南道)，只取地名，类别照政区类型的后缀(见 DynastyNaming.CircuitPlace)；旧存档里记的也一样
            front = EmpireCraft.Scripts.GeneralSystems.DynastyNaming.CircuitPlace(
                EmpireCraft.Scripts.GeneralSystems.WorldMap.WorldMapData.PickParts(data.admin_name));
            if (type == KingdomType.LvLing_duhufu && !string.IsNullOrWhiteSpace(data.admin_back))
                back = EmpireCraft.Scripts.GeneralSystems.WorldMap.WorldMapData.PickParts(data.admin_back);
            return !string.IsNullOrWhiteSpace(front);
        }
        if (type == KingdomType.LvLing_province || kingdom.HasMainTitle()) return false;
        front = kingdom.capital != null && !kingdom.capital.isRekt() ? kingdom.capital.GetTitle()?.data?.name : null;
        return !string.IsNullOrWhiteSpace(front);
    }

    // 行政区脱离帝国时立即按新政权的类型和法理改名，正在交战也要换掉旧政区名。
    private static void RenameAfterLeaving(Kingdom kingdom)
    {
        try
        {
            // 起兵的军府、道还是原来的官职，只是朝廷不再派人来接任：传子
            Regime regime = kingdom.GetRegime();
            if (EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.IsRisenOffice(kingdom, regime))
                regime.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
            EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom, afterIndependence: true);
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft] 行政区 {kingdom?.id} 离开帝国后改名失败: {exception.Message}");
        }
    }

    public static bool IsInSameEmpire(this Kingdom kingdom, Kingdom pKingdomTaget)
    {
        if (kingdom == null || pKingdomTaget == null) return false;
        if (!kingdom.IsInEmpire() || !pKingdomTaget.IsInEmpire()) return false;
        // 霸府时局里立了自己朝堂的国公，与同奉一个朝廷的仍是一家(见 HegemonCourt.CourtOf)
        return kingdom.GetEmpireID() == pKingdomTaget.GetEmpireID() ||
               HegemonCourt.CourtOf(kingdom) is Empire court && court == HegemonCourt.CourtOf(pKingdomTaget);
    }

    public static void SetEmpireID(this Kingdom kingdom, long value)
    {
        if (kingdom == null) return;
        KingdomExtraData extra = GetOrCreate(kingdom);
        if (extra.EmpireID == value) return;
        // 帝国的中央(核心王国)被改挂、摘掉帝国编号：记下调用处(出过开局明朝核心国被摘、帝国当空壳解散的事，见 EmpireLossDiagnostics)
        if (extra.isEmpire && extra.EmpireID > 0) EmpireCraft.Scripts.Diagnostics.EmpireLossDiagnostics.OnCoreMoved(kingdom, extra.EmpireID, value);
        extra.EmpireID = value;
        if (ModClass.EMPIRE_MANAGER != null) ModClass.EMPIRE_MANAGER._dirty_cities = true;
        World.world?.zone_calculator?.dirtyAndClear();
    }
    public static long GetEmpireID(this Kingdom kingdom)
    {
        if (kingdom == null) return -1L;
        return GetOrCreate(kingdom).EmpireID;
    }    
    public static Empire GetEmpire(this Kingdom kingdom)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return null;
        if (ModClass.EMPIRE_MANAGER == null) return null;
        if (kingdom == null) return null;
        Empire empire = ModClass.EMPIRE_MANAGER.get(kingdom.GetEmpireID());
        return EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(empire?.CoreKingdom) ? null : empire;
    }

    public static void CheckEmpire(this Kingdom kingdom)
    {
        if (!kingdom.IsInEmpire()) return;
        var emp = kingdom.GetEmpire();
        if (emp == null || emp.isRekt() || emp.IsArchived())
        {
            kingdom.EmpireLeave();
            return;
        }
        if (kingdom.HasRebelledAgainst(emp))
        {
            emp.leave(kingdom);
            return;
        }
        if (kingdom == emp.CoreKingdom)
        {
            kingdom.GetOrCreate().isEmpire = true;
        }
    }
    public static void SetTimestampEmpire(this Kingdom kingdom, double value)
    {
        GetOrCreate(kingdom).TimestampEmpire = value;
    }
    public static double GetTimestampEmpire(this Kingdom kingdom)
    {
        return GetOrCreate(kingdom).TimestampEmpire;
    }

    public static List<Empire> GetEmpiresCanBeJoined(this Kingdom kingdom)
    {
        List<Empire> empires = new List<Empire>();
        if (kingdom == null || kingdom.IsInEmpire() || !RealmDiplomacySystem.CanChooseOverlord(kingdom)) return empires;
        if (ModClass.EMPIRE_MANAGER == null) return empires;
        if (!ModClass.EMPIRE_MANAGER.Any()) return empires;
        foreach(City city in kingdom.cities)
        {
            foreach(Kingdom k in city.neighbours_kingdoms)
            {
                if (k != kingdom)
                {
                    if (k.IsInEmpire())
                    {
                        Empire empire = k.GetEmpire();
                        if (empire != null)
                        {
                            if (empire.canJoin(kingdom) && !empires.Contains(empire))
                                empires.Add(empire);
                        }
                    }
                }
            }
        }
        return empires;
    }
    public static void EmpireJoin(this Kingdom kingdom, Empire pEmpire)
    {
        if (kingdom == null || pEmpire == null || kingdom.HasRebelledAgainst(pEmpire)) return;
        kingdom.SetEmpireID(pEmpire.data.id);
        GetOrCreate(kingdom).TimestampEmpire = World.world.getCurWorldTime();
    }

    public static bool IsEmpire(this Kingdom kingdom)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return false;
        if (kingdom == null) return false;
        if (kingdom.data == null) return false;
        var ed = GetOrCreate(kingdom);
        if (ed == null) return false;
        if (!ed.isEmpire) return false;

        var empire = kingdom.GetEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived() || empire.CoreKingdom == null || empire.CoreKingdom != kingdom)
        {
            ed.isEmpire = false;
            return false;
        }

        return true;
    }

    public static void EmpireLeave (this Kingdom kingdom, bool isLeave = true)
    {
        if (kingdom==null) return;
        KingdomExtraData data = GetOrCreate(kingdom);
        if (data == null) return;
        bool rename = !kingdom.isRekt() && data.EmpireID >= 0 && !data.isEmpire &&
                      (kingdom.IsAdministrativeKingdomType() || !string.IsNullOrWhiteSpace(data.admin_name));
        kingdom.RestoreOriginalKingdomColor();
        kingdom.SetEmpireID(-1L);
        data.isEmpire = false;
        if (rename) RenameAfterLeaving(kingdom);
    }
    public static int GetLevel(this Kingdom kingdom)
    {
        return GetOrCreate(kingdom).Level;
    }

    public static List<KingdomTitle> GetControlledTitles(this Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return new List<KingdomTitle>();
        kingdom.SyncRealmTitlesFromRuler();
        return kingdom.GetRealmTitleIds()
            .Select(ModClass.KINGDOM_TITLE_MANAGER.get)
            .Where(title => title != null && !title.isRekt())
            .Distinct()
            .ToList();
    }
    public static bool HasAnyControlledTitle(this Kingdom kingdom)
    {
        return kingdom.GetControlledTitle().Any();
    }

    public static List<KingdomTitle> GetControlledTitle(this Kingdom kingdom)
    {
        List<KingdomTitle> controlledTitles = new List<KingdomTitle>();
        // 本国的城收一份集合，逐块法理数(以前每块法理各拿全国的城建一张表求交集)
        var own = new HashSet<City>(kingdom.cities);
        var common = new HashSet<City>();
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            var titleCities = title.city_list;
            common.Clear();
            foreach (City city in titleCities)
                if (own.Contains(city)) common.Add(city);
            int commonCount = common.Count;
            if (commonCount >= Math.Ceiling(titleCities.Count * title.data.title_controlled_rate))
            {
                controlledTitles.Add(title);
            }
        }
        return controlledTitles;
    }

    public static Kingdom FindClosestKingdom(this Kingdom kingdom)
    {
        if (kingdom == null || kingdom.cities == null || kingdom.cities.Count == 0)
        {
            return null;
        }

        Kingdom closestKingdom = null;
        int closestDistanceSqr = int.MaxValue;

        foreach (Kingdom otherKingdom in World.world.kingdoms)
        {
            if (otherKingdom == null)
            {
                continue;
            }

            if (otherKingdom == kingdom)
            {
                continue;
            }

            if (otherKingdom.isRekt())
            {
                continue;
            }

            if (otherKingdom.cities == null || otherKingdom.cities.Count == 0)
            {
                continue;
            }

            foreach (City city in kingdom.cities)
            {
                if (city == null || city._city_tile == null)
                {
                    continue;
                }

                Vector2Int cityPos = city._city_tile.pos;

                foreach (City otherCity in otherKingdom.cities)
                {
                    if (otherCity == null || otherCity._city_tile == null)
                    {
                        continue;
                    }

                    Vector2Int otherPos = otherCity._city_tile.pos;

                    int dx = cityPos.x - otherPos.x;
                    int dy = cityPos.y - otherPos.y;

                    int distanceSqr = dx * dx + dy * dy;

                    if (distanceSqr < closestDistanceSqr)
                    {
                        closestDistanceSqr = distanceSqr;
                        closestKingdom = otherKingdom;
                    }
                }
            }
        }

        return closestKingdom;
    }

    // IsNeighbourWith 为真的全部国家(口径同它：帝国核心看全帝国的城)：要逐国问的先收一遍，别每国扫一遍城
    public static HashSet<Kingdom> NeighbourRealms(this Kingdom kingdom)
    {
        var result = new HashSet<Kingdom>();
        void Collect(Kingdom realm)
        {
            if (realm?.cities == null) return;
            foreach (City city in realm.cities)
                if (city?.neighbours_kingdoms != null)
                    foreach (Kingdom next in city.neighbours_kingdoms)
                        if (next != null) result.Add(next);
        }
        if (kingdom == null) return result;
        if (!kingdom.IsEmpire())
        {
            Collect(kingdom);
            return result;
        }
        Empire empire = kingdom.GetEmpire();
        if (empire == null || empire.isRekt() || empire.IsArchived()) return result;
        foreach (Kingdom member in empire.kingdoms_list) Collect(member);
        return result;
    }

    public static bool IsNeighbourWith(this Kingdom kingdom, Kingdom target)
    {
        if (kingdom == null || target == null) return false;
        if(kingdom.IsEmpire())
        {
            Empire empire = kingdom.GetEmpire();
            if (empire == null || empire.isRekt() || empire.IsArchived()) return false;
            return empire.IsNeighbourWith(target);
        }
        var cities = kingdom.cities;
        if (cities == null || cities.Count == 0) return false;
        foreach(City city in cities)
        {
            if (city == null) continue;
            var neighbours = city.neighbours_kingdoms;
            if (neighbours == null) continue;
            if (neighbours.Contains(target))
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsBorder(this Kingdom kingdom)
    {
        if(kingdom.IsEmpire()) return false;
        foreach(City city in kingdom.cities)
        {
            if (city.neighbours_kingdoms.Count > 0)
            {
                foreach(Kingdom kingdom2 in city.neighbours_kingdoms)
                {
                    if (!kingdom2.IsInSameEmpire(kingdom))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public static void SetLevel(this Kingdom kingdom, int value)
    {

        GetOrCreate(kingdom).Level = value;
    }    

    public static bool IsInEmpire(this Kingdom kingdom)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return false;
        if (kingdom == null || kingdom.isRekt()) return false;
        var ed = kingdom.GetOrCreate();
        if (ed == null) return false;
        var id = ed.EmpireID;
        if (id == -1L) return false;
        if (ModClass.EMPIRE_MANAGER == null) return false;
        var emp = ModClass.EMPIRE_MANAGER.get(id);
        return emp != null && !emp.IsArchived() && !emp.isRekt() &&
            !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(emp.CoreKingdom);
    }
    public static void EndWarWith(this Kingdom kingdom, Kingdom kingdom2)
    {
        var wars = kingdom.GetWarsCached(false);
        for (int i = 0; i < wars.Count; i++)
        {
            var w = wars[i];
            var attackers = w.getAttackers().ToArray();
            var defenders = w.getDefenders().ToArray();
            bool has = false;
            for (int a = 0; a < attackers.Length; a++) { if (attackers[a] == kingdom2) { has = true; break; } }
            if (!has)
            {
                for (int d = 0; d < defenders.Length; d++) { if (defenders[d] == kingdom2) { has = true; break; } }
            }
            if (has) w.lostWar(kingdom2);
        }
    }

    public static List<War> GetWarsCached(this Kingdom kingdom, bool pRandom = false)
    {
        if (kingdom == null || kingdom.isRekt()) return new List<War>();
        var ed = GetOrCreate(kingdom);
        if (ed == null) return kingdom.getWars(pRandom).ToList();
        if (ed.last_wars_ts > 0 && Date.getMonthsSince(ed.last_wars_ts) < 1 && ed.cached_wars != null)
        {
            return ed.cached_wars;
        }
        var warsEnum = kingdom.getWars(pRandom);
        List<War> list;
        if (warsEnum is List<War> lw)
        {
            list = lw;
        }
        else
        {
            list = warsEnum.ToList();
        }
        ed.cached_wars = list;
        ed.last_wars_ts = World.world.getCurWorldTime();
        return list;
    }
}
