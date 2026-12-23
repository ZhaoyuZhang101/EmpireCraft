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
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 武家执政(用户 2026-10-19 选"改用权臣机制")：幕府的征夷大将军、阿拉伯施行"苏丹官僚"后的苏丹都不坐君位——
//   · 天皇、哈里发照旧在位，成为傀儡(见 Empire 的权臣：is_been_controlled)；将军、苏丹以权臣掌实权，朝议由他批
//     (见 CourtSystem.Decider)，不走篡位那一套(权臣谋位只给律令制)；
//   · 人选：不属皇族一系、领地最大的成员国君主(苏丹国、镇守府优先)，没有就取朝中最高的武官；
//   · 承袭：死了由他家族里辈分最高的成年人接任(将军、关白只立男子，用户 2026-12-22 定)；本家无人可承，由同一世系的分支入继
//     (如纪州入继宗家)，入继的人过继回本家、承本家之姓；整个世系都无人可承才另择一家(以前本家一无人就另择一家，分出去的支脉不算)；
//   · 幕府会倒(用户 2026-10-21 选"幕府会倒、应仁之乱")，但只在出大事时换一家(用户 2026-12-22 选"只在出大事时换家")：
//     将军被清君侧(FactionPurgeSystem)、天皇反杀(EmpirePartitionSystem)拉下马，另择一家(原将军家一系除外，别家都不够格才仍由本家)；
//     应仁之乱争位得胜(Usurp)、朝廷被别家打下(JapanCourt)也换家。将军家换了一家，王朝积弊重新起算(DynasticCycleSystem.OnDynastyChanged)。
//     以前将军更替时正统 < 40 或积弊平均 ≥ 60 也另择一家，平稳承袭就换了姓，不合史实(足利后期威信扫地，将军仍是足利家人当傀儡)；
//     衰弱的将军家照旧世袭，乱子交给下面的应仁之乱；
//   · 应仁之乱(同上)：将军更替时积弊平均 ≥ OninMalady 或正统 < OninLegitimacy，新将军家以外的藩各按
//     OninBaseSplit + OninMaladySplit×积弊平均/100 的机会离心(见 Onin)；
//     归大分裂冷却管(见 UpheavalGuard，用户 2026-10-21 选)：上次大分裂 15 年内、土崩瓦解收束期内、已有分裂进程时不判，
//     一次选出的藩至多帝国三分之一的城；
//     分裂进程(用户 2026-10-21 选，见 SchismSystem)：选出的藩不再当月举兵自立，先预警 12~36 个月、再割据 6~24 个月，
//     然后其中最强的一家举兵争将军之位(争位者胜即由他家执政，见 Usurp)；相持五年才各自为政，进入战国，再由人重新统一；
//   · 将军、苏丹本人的国随土崩瓦解或拥兵自立离开了帝国(GetPowerfulMinister 因此为空，人还活着)：按被拉下马另择一家，
//     当月不判应仁之乱、苏丹更替之乱(用户 2026-10-21 选；以前当成寻常承袭，紧接着再判一场乱，同一个月里接连碎两回)；
//   · 开国之君在位(开国雄主登基头 15 年、统一战争与开国气象里)不立幕府，开国之后才有将军(用户 2026-10-21 定
//     "开国之君在位期间不立幕府"；以前一统一就被最大的家臣立为幕府)；
//   · 苏丹不受以上三条影响(苏丹更替之乱见 NomadCycleSystem)；
//   · 收场：离开幕府政体(明治维新大政奉还)、离开阿拉伯政体时不再有将军、苏丹。
// 以前将军、苏丹直接坐上君位、执政宗族换成他家，天皇、哈里发只记个名字——旧档读进来按新做法改回(见 Migrate)。
public static class MilitaryRegency
{
    // Kampaku：日本的朝廷没有幕府时，天皇主祭祀、关白执政(用户 2026-12-16，见 JapanCourt)；在关白家承袭，不判倒幕、应仁之乱
    public const int None = 0, Shogun = 1, Sultan = 2, Kampaku = 3;
    // 应仁之乱：门槛、每藩机会。正统门槛 60(用户 2026-10-21 选"幕府会倒、应仁之乱")→ 50(同日玩家反馈"帝国容易突然碎一地"，
    // 用户选回调：判定就在将军更替之后，60 落在幕府正统的正常区间，平常的将军更替也常中)
    private const int OninLegitimacy = 50;
    private const float OninMalady = 50f, OninBaseSplit = 0.1f, OninMaladySplit = 0.4f;
    // 应仁之乱的起因(旧时诸藩当场举兵自立用；改走分裂进程后诸藩不再当场开战，键与译文留着)
    public const string OninReason = "rebellion_reason_onin";
    private const string NewHouseKey = "bakufu_new_house_history";
    // 将军家一世系绝嗣、另择一家(不是被拉下马)
    private const string HeirlessHouseKey = "bakufu_heirless_house_history";
    // 各帝国上次检查的时间(不存档)
    private static readonly Dictionary<long, double> LastCheck = new();
    private static object _world;

    public static bool Active(Empire empire) => empire?.data != null && empire.data.military_regency != None;

    public static int KindOf(Empire empire) => empire?.data?.military_regency ?? None;

    // 天皇之下的执政(将军、关白)：挟制是常态，朝政看执政者
    public static bool UnderTenno(Empire empire) => KindOf(empire) is Shogun or Kampaku;

    public static Actor Regent(Empire empire) => Active(empire) ? empire.GetPowerfulMinister() : null;

    // 在任的将军、关白、苏丹(族谱身份)：宗族分家不把他们分出去(见 ClanBranchSystem)。以前在任的将军也会"别子为祖"等分出一支，
    // 人物的氏族当场变了，执政家却还记着原宗族，下一任从原宗族里挑，将军自己的儿子接不了班(用户 2026-12-22)
    public static HashSet<long> SittingRegents()
    {
        var result = new HashSet<long>();
        if (ModClass.EMPIRE_MANAGER == null) return result;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            if (empire?.data == null || empire.IsArchived() || !Active(empire)) continue;
            PersonalClanIdentity identity = empire.GetPowerfulMinisterPerson().Identity;
            if (identity != null) result.Add(identity.id);
        }
        return result;
    }

    // 该不该有将军/苏丹：幕府政体，或施行了苏丹官僚的阿拉伯政体
    private static int Wanted(Empire empire)
    {
        RegimeType? regime = empire?.CoreKingdom?.GetRegime()?.type;
        // 剧本定下的近代君主国(伊朗沙阿、伊拉克、埃及……)：不立苏丹、将军(1937 剧本开局"哈里发礼萨·巴列维退为象征")
        if (empire?.CoreKingdom != null && empire.CoreKingdom.GetOrCreate().scenario_monarchy) return None;
        // 天皇倒幕成功、亲政期间不立将军(见 ShogunateDramaSystem)
        if (regime == RegimeType.Bakufu) return JapanCourt.DirectRule(empire) ? None : Shogun;
        if (JapanCourt.WantsKampaku(empire)) return Kampaku;
        if (regime == RegimeType.Arabic && InstitutionSystem.HasFeature(empire, InstitutionFeatures.Sultanate)) return Sultan;
        return None;
    }

    public static string TitleKey(Empire empire) => KindOf(empire) switch
    {
        Shogun => "bakufu_shogun_title",
        Kampaku => "kampaku_title",
        _ => "sultanate_regent_title"
    };

    // 对外的领导人：幕府在时是将军(天皇是世袭的尊位，皇位、皇室、继承都不归这里管)，其余就是国君
    public static PersonView LeaderOf(Kingdom kingdom) => LeadingShogun(kingdom) is { Alive: true } shogun ? shogun : kingdom.RulerPerson();

    // 对外领导人的称呼：将军当家写将军，其余照给的写
    public static string LeaderTitle(Kingdom kingdom, string otherwise) =>
        LeadingShogun(kingdom).Alive ? LM.Get("bakufu_shogun_title") : otherwise;

    // 奉天皇的朝廷所在国、有将军当家的，返回将军；别的返回空
    public static PersonView LeadingShogun(Kingdom kingdom)
    {
        Empire empire = kingdom?.data == null || !kingdom.IsEmpire() ? null : kingdom.GetEmpire();
        return empire != null && empire.CoreKingdom == kingdom && KindOf(empire) == Shogun ? empire.GetPowerfulMinisterPerson() : default;
    }

    // 立即检查一次(开幕、施行苏丹官僚时)
    public static void Refresh(Empire empire)
    {
        if (empire?.data == null) return;
        LastCheck.Remove(empire.id);
        Maintain(empire);
    }

    // 帝国每次更新调用(幕府、阿拉伯政体)；每月才真正检查一次
    public static void Maintain(Empire empire)
    {
        if (empire?.data == null || empire.CoreKingdom == null || World.world == null) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            LastCheck.Clear();
        }
        if (Active(empire)) Assert(empire);
        double now = World.world.getCurWorldTime();
        if (LastCheck.TryGetValue(empire.id, out double last) && now >= last && Date.getMonthsSince(last) < 1) return;
        LastCheck[empire.id] = now;
        int wanted = Wanted(empire);
        if (wanted == None)
        {
            if (Active(empire)) Dissolve(empire, null);
            else if (empire.data.powerful_minister_id > 0) empire.ResetPowerfulMinister();
            return;
        }
        if (empire.data.court_clan_id >= 0) Migrate(empire);
        // 律令改幕府、幕府改律令：原来的执政退下，另立
        if (Active(empire) && KindOf(empire) != wanted) Dissolve(empire, null);
        if (!Active(empire))
        {
            // 开国之君在位不立幕府、关白，等开国之后(见文件头)
            if (wanted != Sultan && (RulerTraitSystem.FounderShield(empire.CoreKingdom) ||
                                     UnificationSystem.InGrace(empire.CoreKingdom))) return;
            Establish(empire, wanted);
            return;
        }
        // 将军被别处的清算拉下马(清君侧、天皇反杀都会把权臣重置，powerful_minister_id 清掉；病死、老死不清)：
        // 将军家随之失势，另择一家。
        // 将军、苏丹本人还活着，是他的国随土崩瓦解或拥兵自立离开了帝国(GetPowerfulMinister 只认帝国里的人)：同样按被拉下马另择一家，
        // 当月不判应仁之乱、苏丹更替之乱(见文件头)
        if (Regent(empire) == null)
        {
            bool departed = Departed(empire);
            Succeed(empire, ousted: departed || KindOf(empire) == Shogun && empire.data.powerful_minister_id <= 0, departed: departed);
        }
    }

    // 执政者本人还活着，却已不在帝国里(他的国离开了帝国)
    private static bool Departed(Empire empire)
    {
        long id = empire.data.powerful_minister_id;
        if (id <= 0) return false;
        Actor former = World.world.units.get(id);
        return former?.data != null && !former.isRekt() && former.isAlive() && former.kingdom != null &&
               former.kingdom.GetEmpire() != empire;
    }

    // 将军、苏丹在任：保持挟制(别处的清算、换代会把挟制解开)
    private static void Assert(Empire empire)
    {
        Actor regent = empire.GetPowerfulMinister();
        if (regent == null) return;
        var data = empire.data;
        data.is_been_controlled = true;
        data.powerful_minister_progress = 100;
        if (data.powerful_minister_stage < Empire.PowerfulMinisterStageDominant)
            data.powerful_minister_stage = Empire.PowerfulMinisterStageDominant;
        data.powerful_minister_emperor_id = empire.EmperorPerson.Id;
    }

    private static void Install(Empire empire, Actor regent, int kind)
    {
        empire.ResetPowerfulMinister();
        var data = empire.data;
        double now = World.world.getCurWorldTime();
        data.military_regency = kind;
        data.regent_clan_id = regent.GetSpecificClan()?.id ?? -1L;
        data.powerful_minister_id = regent.getID();
        data.powerful_minister_stage_timestamp = now;
        data.last_powerful_minister_timestamp = now;
        Assert(empire);
        // 国号后面括着幕府之名(见 JapanCourt)
        if (kind == Sultan) return;
        PrehistoricClanSystem.RefreshShownSurname(regent);
        JapanCourt.RefreshName(empire);
    }

    // 打下朝廷、或让位给天皇的君主执政(见 JapanCourt)。kind 不给的按政体定
    public static bool InstallVictor(Empire empire, Actor lord, int kind = None)
    {
        if (empire?.data == null || empire.CoreKingdom == null || World.world == null) return false;
        if (kind == None) kind = Wanted(empire);
        if (kind == None || !Eligible(empire, lord)) return false;
        Install(empire, lord, kind);
        LastCheck[empire.id] = World.world.getCurWorldTime();
        return true;
    }

    // 剧本开局就有的将军、苏丹(世界地图临高剧本的德川家光)：指定此人当场就任，不看开国之君在位(见 WorldMapScenario.Shogunate)
    public static bool Appoint(Empire empire, Actor regent)
    {
        if (empire?.data == null || empire.CoreKingdom == null || World.world == null) return false;
        int kind = Wanted(empire);
        if (kind == None || !Eligible(empire, regent)) return false;
        if (Active(empire) && Regent(empire) == regent) return true;
        if (!Establish(empire, kind, regent)) return false;
        LastCheck[empire.id] = World.world.getCurWorldTime();
        return true;
    }

    // 武家拥立的一朝(幕府的南北朝，见 ShogunateDramaSystem)：当场立将军，不看开国之君在位
    public static bool EstablishNow(Empire empire)
    {
        if (empire?.data == null || empire.CoreKingdom == null || World.world == null) return false;
        if (Active(empire)) return true;
        int kind = Wanted(empire);
        if (kind == None || !Establish(empire, kind)) return false;
        LastCheck[empire.id] = World.world.getCurWorldTime();
        return true;
    }

    private static bool Establish(Empire empire, int kind, Actor chosen = null)
    {
        // 先看有没有皇帝再挑人：Pick 会把人选(成员国君主)落成，帝位空着的月份白落成一回、等那国王位检查再并回
        PersonView emperor = empire.EmperorPerson;
        if (!emperor.Exists) return false;
        // 朝中已有权臣的，关白就是他
        if (kind == Kampaku && chosen == null && Eligible(empire, empire.GetPowerfulMinister())) chosen = empire.GetPowerfulMinister();
        Actor regent = chosen ?? Pick(empire, kind);
        if (regent == null) return false;
        Install(empire, regent, kind);
        string culture = CultureService.GetRealmCulture(empire.CoreKingdom);
        string key = kind switch
        {
            Shogun => "bakufu_established_history",
            Kampaku => "kampaku_established_history",
            _ => "sultanate_established_history"
        };
        Record(empire, string.Format(LM.Get(DynastyNaming.CultureVariant(key, culture) ?? key), empire.GetEmpireName(),
            regent.getName(), emperor.Name));
        return true;
    }

    // 承袭：家族里辈分最高的成年人(将军、关白只立男子)；本家无人可承由同一世系的分支入继，世系都绝了另择一家。
    // 将军(幕府会倒，见文件头)：被拉下马(ousted)另择一家；别家都不够格才仍由本家。正统、积弊再低也照常承袭(用户 2026-12-22)。
    // departed：执政者本人的国离开了帝国——将军、苏丹都另择一家(原家一系除外)，当月不判应仁之乱、苏丹更替之乱
    private static void Succeed(Empire empire, bool ousted = false, bool departed = false)
    {
        int kind = KindOf(empire);
        SpecificClan clan = SpecificClanManager.Get(empire.data.regent_clan_id);
        // 换代前的积弊、正统(换了一家王朝积弊要重算，应仁之乱按换代前的看)
        float average = MaladySystem.Average(empire);
        int legitimacy = empire.Legitimacy;
        bool fallen = clan != null && (departed || kind == Shogun && ousted);
        Actor heir = (fallen ? Pick(empire, kind, clan) : null) ?? HeirFromLineage(empire, clan) ?? Pick(empire, kind);
        if (heir == null)
        {
            empire.ResetPowerfulMinister();
            return;
        }
        // 分支入继：过继回本家、改承本家之姓(如纪州入继宗家)，将军家与幕府名照旧。
        // 日本的分支按封地另立苗字，不过继的话幕府名会跟着改成分支的苗字，看着像换了一家
        if (clan != null && heir.GetSpecificClan() is SpecificClan from && from != clan && SpecificClanManager.SameLineage(from, clan))
            AdoptIntoHouse(heir, clan);
        Install(empire, heir, kind);
        // 将军家换了一家(世系绝了另择的也算；分支入继的仍是本家)
        bool newHouse = kind == Shogun && clan != null && !SpecificClanManager.SameLineage(heir.GetSpecificClan(), clan);
        string key = !newHouse ? "military_regency_succession" : ousted ? NewHouseKey : HeirlessHouseKey;
        if (!LM.Has(key)) key = "military_regency_succession";
        Record(empire, string.Format(LM.Get(key), heir.getName(), LM.Get(TitleKey(empire)), empire.GetEmpireName()));
        if (departed)
            LogService.LogInfo($"[EmpireCraft][武家执政] {empire.GetEmpireName()} 原{LM.Get(TitleKey(empire))}的国已离开帝国，按被拉下马另择一家，" +
                               $"{heir.getName()} 继任，当月不判{(kind == Sultan ? "苏丹更替之乱" : "应仁之乱")}");
        // 苏丹更替：积弊深重或正统低落时世袭的埃米尔可能举兵自立(见 NomadCycleSystem 的哈里发更替之乱)
        if (kind == Sultan)
        {
            if (!departed) NomadCycleSystem.OnSultanSucceeded(empire, heir);
        }
        else if (kind == Shogun)
        {
            if (!departed) Onin(empire, heir, average, legitimacy);
            // 新的将军家另开幕府：王朝积弊、朝政积弊、派系失衡重新起算(同改朝换代)
            if (newHouse)
            {
                DynasticCycleSystem.OnDynastyChanged(empire, false);
                LogService.LogInfo($"[EmpireCraft][武家执政] {empire.GetEmpireName()} 将军家易主({(ousted ? "被拉下马" : "一世系无人可承")}，" +
                                   $"积弊均{average:0}，正统{legitimacy})，{heir.getName()} 另开幕府，王朝积弊重新起算");
            }
        }
    }

    // 执政家的承袭人：先本家，再同一世系的各支(始祖宗族在先，按分出先后)；都没有为空
    private static Actor HeirFromLineage(Empire empire, SpecificClan clan)
    {
        if (clan == null) return null;
        Actor heir = HeirFrom(empire, clan);
        if (heir != null) return heir;
        foreach (SpecificClan branch in SpecificClanManager.LineageClans(clan))
        {
            if (branch == null || branch == clan) continue;
            heir = HeirFrom(empire, branch);
            if (heir != null) return heir;
        }
        return null;
    }

    // 一个宗族里的承袭人：地图上的族人先，男子、辈分高、年长的在前；
    // 族人多是虚拟族人(纯净地图下)：照同样的先后落成一位，以前地图上没有就当绝了、另择一家开幕府
    private static Actor HeirFrom(Empire empire, SpecificClan clan)
    {
        bool maleOnly = MaleOnly(empire);
        return clan.AllAliveMembers?
                   .Where(actor => Eligible(empire, actor))
                   .OrderByDescending(actor => actor.isSexMale())
                   .ThenBy(actor => actor.GetPersonalIdentity()?.generation ?? int.MaxValue)
                   .ThenByDescending(actor => actor.getAge()).FirstOrDefault() ??
               KinRoster.RealizeFirst(clan.LivingPeople
                   .Where(person => person.age >= KinRoster.AdultAge && !person.is_concubine && KinRoster.Available(person) &&
                                    (!maleOnly || person.sex == ActorSex.Male) && KinRoster.KingdomOf(person)?.GetEmpire() == empire)
                   .OrderByDescending(person => person.sex == ActorSex.Male).ThenBy(person => person.generation)
                   .ThenByDescending(person => person.age), actor => Eligible(empire, actor), 2);
    }

    // 入继的人挪进本家宗族、随本家的姓(只挪他本人，族谱身份不变)
    private static void AdoptIntoHouse(Actor heir, SpecificClan house)
    {
        PersonalClanIdentity identity = heir.GetPersonalIdentity();
        if (identity == null) return;
        string branch = identity._specificClan?.GetDisplayName();
        SpecificClanManager.MoveToClan(identity, house);
        SurnameInheritanceSystem.EnforceClanSurname(identity);
        LogService.LogInfo($"[EmpireCraft][武家执政] {heir.getName()} 自{branch}入继{house.GetDisplayName()}");
    }

    // 将军、关白只立男子(史上无女将军、女关白)；苏丹照旧。还没立的按该立哪种看
    private static bool MaleOnly(Empire empire) => (Active(empire) ? KindOf(empire) : Wanted(empire)) is Shogun or Kampaku;

    // 应仁之乱(见文件头)：新将军的藩与同族、天领、羁縻不反；开国雄主、开国气象里不发生(RebellionSystem.CanAttempt)
    private static void Onin(Empire empire, Actor shogun, float average, int legitimacy)
    {
        try
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || World.world == null) return;
            if (average < OninMalady && legitimacy >= OninLegitimacy) return;
            // 大分裂冷却里、土崩瓦解收束期内不判(见 UpheavalGuard)
            if (UpheavalGuard.Blocked(empire, out string why))
            {
                LogService.LogInfo($"[EmpireCraft][应仁之乱] {empire.GetEmpireName()} 将军更替(新将军{shogun.getName()}，积弊均{average:0}，" +
                                   $"正统{legitimacy})，{why}，不判应仁之乱");
                return;
            }
            float chance = OninBaseSplit + OninMaladySplit * average / 100f;
            // 一次选出的城至多帝国总城数的三分之一；按成员次序逐个选，下一藩放不下就停
            var budget = new UpheavalGuard.Budget(empire, UpheavalGuard.CapShare);
            var unstable = new List<Kingdom>();
            foreach (Kingdom member in empire.kingdoms_list?.ToList() ?? new List<Kingdom>())
            {
                if (!RestiveHan(empire, member, shogun) || UnityEngine.Random.value >= chance) continue;
                int cities = member.cities.Count;
                if (!budget.Fits(cities)) break;
                unstable.Add(member);
                budget.Take(cities);
            }
            string detail = $"新将军{shogun.getName()}，积弊均{average:0}，正统{legitimacy}，每藩机会 {chance:0.00}" +
                            $"{(budget.Capped ? $"，已到上限 {budget.Cap}/{budget.Total} 城" : "")}";
            if (unstable.Count == 0)
            {
                LogService.LogInfo($"[EmpireCraft][应仁之乱] {empire.GetEmpireName()} 将军更替({detail})，无藩离心");
                return;
            }
            // 分裂进程(用户 2026-10-21 选，见 SchismSystem)：以前选中的藩当月举兵自立(地方独立)；现在先列为不稳之藩、进入预警，
            // 割据之后由其中最强的一家举兵争将军之位(应仁之乱的争位之战)，相持五年才各自为政(战国)
            SchismSystem.Begin(empire, SchismSystem.Onin, unstable, OninLegitimacy, OninMalady, shogun, detail);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][应仁之乱] 结算失败: {exception.Message}");
        }
    }

    // 会趁将军更替自立的藩：有君主、有城、没在叛乱、没与朝廷开战的成员；天领(幕府直辖)、羁縻、新将军自己的藩与同族不反
    private static bool RestiveHan(Empire empire, Kingdom member, Actor shogun)
    {
        if (member?.data == null || member.isRekt() || member == empire.CoreKingdom || member.GetEmpire() != empire ||
            !member.HasRulerPerson() || member.capital == null || member.cities == null || member.cities.Count == 0 ||
            member.IsFactionRebelling() || member.IsLocalRebelling() || member.isInWarWith(empire.CoreKingdom) ||
            !RebellionSystem.CanAttempt(member)) return false;
        if (member.GetKingdomType() == KingdomType.Bakufu_tenryo || JimiSystem.IsJimiAdministration(member) ||
            JimiSystem.IsJimiRegion(member, empire)) return false;
        if (shogun?.data == null) return true;
        SpecificClan clan = shogun.GetSpecificClan();
        return !KingdomRulers.IsRulerOf(PersonView.Of(shogun), member) && member != shogun.kingdom &&
               (clan == null || !SpecificClanManager.SameLineage(RulerPersonText.ClanOf(member.RulerPerson()), clan));
    }

    // 够不够格执政(分裂进程挑争位者用，见 SchismSystem.PickClaimant)：有将军、苏丹的帝国里，不属皇族一系的成年人
    public static bool CanTakeOver(Empire empire, Actor actor) => Active(empire) && Eligible(empire, actor);

    // 按人判(成员国君主多半没有实体，见 KingdomRulers)
    public static bool CanTakeOver(Empire empire, PersonView person) => Active(empire) && Eligible(empire, person);

    // 分裂进程的争位之战里争位者得胜(见 SchismSystem，用户 2026-10-21 选"争位内战代替集体出走")：争位者一家取代原执政家，
    // 成为将军家、苏丹家——照被拉下马另择一家的写法(Install；将军家换了一家另开幕府，王朝积弊重新起算，见 Succeed)。
    // 史书由 SchismSystem 记争位的结局；不判应仁之乱、苏丹更替之乱(进程收场时已记大分裂冷却)
    public static bool Usurp(Empire empire, Actor claimant)
    {
        if (!Active(empire) || !Eligible(empire, claimant)) return false;
        int kind = KindOf(empire);
        SpecificClan former = SpecificClanManager.Get(empire.data.regent_clan_id);
        Actor previous = Regent(empire);
        Install(empire, claimant, kind);
        bool newHouse = former == null || !SpecificClanManager.SameLineage(claimant.GetSpecificClan(), former);
        if (kind == Shogun && newHouse) DynasticCycleSystem.OnDynastyChanged(empire, false);
        LogService.LogInfo($"[EmpireCraft][武家执政] {empire.GetEmpireName()} 争位得胜：{claimant.getName()}({claimant.kingdom?.GetKingdomName()})" +
                           $"取代{previous?.getName() ?? "原执政"}为{LM.Get(TitleKey(empire))}" +
                           $"{(kind == Shogun && newHouse ? "，另开幕府，王朝积弊重新起算" : "")}");
        return true;
    }

    // 收场：大政奉还(幕府)、不再有苏丹(阿拉伯)
    public static void Dissolve(Empire empire, string historyKey)
    {
        if (!Active(empire)) return;
        Actor regent = Regent(empire);
        bool tenno = UnderTenno(empire);
        empire.data.military_regency = None;
        empire.data.regent_clan_id = -1L;
        empire.ResetPowerfulMinister();
        if (tenno) JapanCourt.RefreshName(empire);
        if (historyKey != null && regent != null && empire.HasEmperorPerson())
            Record(empire, string.Format(LM.Get(historyKey), empire.GetEmpireName(), regent.getName(), empire.EmperorPerson.Name));
    }

    private static bool Eligible(Empire empire, Actor actor) =>
        actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() && !(actor.IsEmperorPerson() && actor.kingdom == empire.CoreKingdom) &&
        actor.kingdom?.GetEmpire() == empire && (actor.isSexMale() || !MaleOnly(empire)) &&
        !SpecificClanManager.SameLineage(actor.GetSpecificClan(), empire.EmpireSpecificClan);

    // 人选：不属皇族一系、领地最大的成员国君主(苏丹国、镇守府优先)；没有就取朝中最高的武官。
    // formerHouse：将军家易主时不再选原将军家一系(见 Succeed)
    // 同 Eligible(Actor)，按人判(没有实体的成员国君主：所在的帝国按他君临的国认)
    private static bool Eligible(Empire empire, PersonView person)
    {
        if (person.Body != null) return Eligible(empire, person.Body);
        if (!person.Alive || !person.Adult || person.Sex != ActorSex.Male && MaleOnly(empire)) return false;
        Kingdom realm = KingdomRulers.RealmOf(person) ?? person.Kingdom;
        return realm != null && realm != empire.CoreKingdom && realm.GetEmpire() == empire &&
               !SpecificClanManager.SameLineage(RulerPersonText.ClanOf(person), empire.EmpireSpecificClan);
    }

    private static Actor Pick(Empire empire, int kind, SpecificClan formerHouse = null)
    {
        bool Fresh(Actor actor) => formerHouse == null || !SpecificClanManager.SameLineage(actor.GetSpecificClan(), formerHouse);
        bool FreshHouse(PersonView person) =>
            formerHouse == null || !SpecificClanManager.SameLineage(EmpireCraft.Scripts.Regimes.FactionPeople.ClanOf(person), formerHouse);
        // 关白出自公卿：先从中枢大臣里挑(多是纯数据，挑定了才落成)，朝中没有合适的才轮到诸藩
        if (kind == Kampaku)
            foreach (PersonView minister in empire.CentralMinisters().Where(FreshHouse).Take(5))
            {
                if (minister.Sex != ActorSex.Male) continue;
                Actor noble = minister.Body ?? PersonRef.Take(minister.Identity, actor => Eligible(empire, actor), out _);
                if (Eligible(empire, noble)) return noble;
            }
        // 成员国君主按人挑(君主改纯数据后多半没有实体，见 KingdomRulers)；将军、苏丹记作权臣，要他本人在地图上
        // (权臣留在地图上，见 PersonRef.Keeps)——挑定了才请他出面
        Kingdom house = empire.kingdoms_list?
            .Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom != empire.CoreKingdom && Eligible(empire, kingdom.RulerPerson()) &&
                              FreshHouse(kingdom.RulerPerson()))
            .OrderByDescending(kingdom => kingdom.GetKingdomType() ==
                                          (kind == Sultan ? KingdomType.Arabic_sultanate : KingdomType.LvLing_jiedushi))
            .ThenByDescending(kingdom => kingdom.cities?.Count ?? 0)
            .FirstOrDefault();
        Actor lord = house == null ? null : KingdomRulerSummon.Take(house, actor => Eligible(empire, actor), out _);
        if (lord != null) return lord;
        return empire.CoreKingdom.units?
            .Where(actor => Eligible(empire, actor) && Fresh(actor) && actor.HasOfficeIdentity() &&
                            actor.GetIdentity()?.officialLevel is >= 9 and <= 12)
            .OrderBy(actor => actor.GetIdentity().officialLevel).ThenByDescending(actor => actor.data?.renown ?? 0)
            .FirstOrDefault();
    }

    // 旧档：将军坐在君位上、天皇家记在 court_clan_id——请天皇家复位，坐着君位的将军改为权臣
    private static void Migrate(Empire empire)
    {
        var data = empire.data;
        SpecificClan court = SpecificClanManager.Get(data.court_clan_id);
        // 坐着君位的将军要本人出面(复位后改立为权臣)：读档转换已把君主并回成纯数据，这时才落成(见 KingdomRulerSummon)。
        // 以前只取眼下的实体，纯净地图下恒为空，不请天皇复位却照样把天皇家的记录清掉，将军永远留在皇位上。
        // 天皇家还在、将军一时请不出来的(君位正空着、没处落)不清记录，留到下个月再试
        bool freshShogun = false;
        Actor shogun = court == null ? null : KingdomRulerSummon.Take(empire, null, out freshShogun);
        if (court != null && shogun?.data == null) return;
        // 请天皇复位：这时才落成(天皇家没有了就不落成)，复位不成的当场并回人口(见 BakufuSystem.TakeEmperor)
        bool fresh = false;
        Actor emperor = court != null ? BakufuSystem.TakeEmperor(empire, out fresh) : null;
        data.court_clan_id = -1L;
        data.court_emperor_id = -1L;
        if (court == null || emperor?.data == null || emperor == shogun)
        {
            if (emperor != shogun) PersonRef.Release(emperor, fresh);
            KingdomRulerSummon.Release(shogun, freshShogun);
            return;
        }
        Kingdom core = empire.CoreKingdom;
        // 先把皇室记回天皇家再请他复位：万世一系(ConstitutionalSuccessionSystem.ThroneBound)只许皇室一系坐皇位，
        // 皇室还记着将军家时天皇会被挡下
        long shogunHouse = data.empire_specific_clan;
        data.empire_specific_clan = court.id;
        core.GetOffice().meta_object = core;
        core.GetOffice().SetActor(emperor);
        if (!KingdomRulers.IsRulerOf(PersonView.Of(emperor), core))
        {
            data.empire_specific_clan = shogunHouse;
            PersonRef.Release(emperor, fresh);
            KingdomRulerSummon.Release(shogun, freshShogun);
            return;
        }
        // 立为权臣的留在地图上(见 PersonRef.Keeps)；不够格的，为这件事落成的并回人口
        if (Eligible(empire, shogun)) Install(empire, shogun, Wanted(empire) == None ? Shogun : Wanted(empire));
        else KingdomRulerSummon.Release(shogun, freshShogun);
        LogService.LogInfo($"[EmpireCraft][武家执政] {empire.GetEmpireName()} 旧档迁移：{emperor.getName()} 复位，{shogun.getName()} 为权臣");
    }

    private static void Record(Empire empire, string content)
    {
        LogService.LogInfo($"[EmpireCraft][武家执政] {content}");
        empire.RecordHistory(directContent: content, kingdomId: empire.CoreKingdom.id);
        TranslateHelper.LogEventMessage(content, empire.CoreKingdom);
    }
}
