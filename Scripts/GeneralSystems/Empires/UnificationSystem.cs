using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 天下大势(历史周期律，用户 2026-10-14 定)：
// 天下 = 帝国核心(或玩家并成的联合天下，见 TianxiaSystem)的法理城市，至少五座(用户 2026-10-17："一个帝国法理一个天下，
// 玩家也可以设置多个帝国法理的联合天下")；还没有帝国核心的地方 = 同一天下标识的文化(见 LineOf)里连成一片的城
// (领地接壤，或同一块陆地上相距不远)，隔着别的文化、隔得远的是另一个天下。
// 一家 = 一个独立国家连同它的附庸；帝国连同各成员国、附庸算一家。都城在这片里的才是天下的一家
// (用户 2026-10-15："到处都是统一战争，有的甚至跨文化跨地域打")：别的文化的国家占着几座城，不算天下的人，不是统一的对象。
//   · 乱世：天下至少八座城、三家以上，没有哪家占到四成——群雄互伐，饥荒、民变照常；
//   · 统一战争：一家占到四成，或国力是第二名的两倍(且至少占 8%)——天命所归，目标二十年内打完：
//       - 久乱思治(华夏起头，2026-11-17 起没有统一倾向的定居文化也算、游牧不算，见 Bars；用户 2026-10-27："华夏几乎没有统一过"，问答选"久乱思治"：汉正统 41 城分在十四五家，最大的一家才一成五，
//         乱了两百多年没人够得上门槛)：从上一位坐稳了的共主(受天命满 SteadyMandateYears 年)失命算起，乱世满 LongChaosYears 年后，
//         门槛在 ChaosEaseYears 年里逐年降到占一成五、或占 8% 以上且国力天下第一(用户 2026-11-08 选"15 年起降，35 年到底"：
//         华夏两三代人就该重归一统，以前 30 年起降、80 年到底降到两成/1.3 倍，73 城 45 家的天下乱了六十多年才有人问鼎)；
//       - 前朝(失了这个天下天命的，或宗族的帝国亡了的)失命、亡国后 FormerLockYears 年内
//         不能马上再问鼎，中兴之主在位除外(用户 2026-10-21 选"乱世最短时长""华夏有真乱世"：以前失命当年残部占三成就
//         重启统一、统一期间又受开国气象庇护，乱世往往不到十年)；
//       - 统一者每月挑接壤(或隔海相望)的一家开战(目标吞并)，同时至多打两场；有统一倾向的(华夏)随占地加场：
//         占到三成三场、过半四场(用户 2026-11-08 选"开打场数随占地增加")。不必休战，不受三十年强制停战；
//         天下里的别家都够不着、手上也没有统一战争，连着三年就算统一了能统一的(要占到五成，不到就算统一受阻)；
//       - 一时算不进天下(都城刚被攻破、据地又不到四分之一)、帝国换了中央，都不当场作废：统一跟着帝国走(见 CarryOver)，
//         连着 UntrackedYears 年算不进天下才中辍(玩家 2026-11-08 日志：韩统一第 8 年京师洛阳一度失守，统一被无声清掉、从第 1 年重来)；
//         朝廷里的易代(权臣篡位、兵变禅让)接着统一，见 OnDynastyChanged；
//       - 兵败如山倒(用户 2026-10-19："不要整个国家一次性把土地判过去，至少做成战线快速推进")：对方正规军打到剩不到
//         满编一成半，又丢了都城或三分之一的城，仗打久了国内稳定度很差(各城平均不到 25，久战疲敝逐年压低)，
//         连着两个月没缓过来——战线崩溃、推进快一倍，城仍一座座打(见 FrontCollapse)；
//         以前是举国吞并，另有"不到统一者一成就算打光"，小国一仗没打就整国并入；
//       - 望风归附(用户 2026-10-14："兵力没有达到绝对碾压之前、主力还没打完就望风而降")：只剩一两座城的小国，正与统一者交战、
//         统一者正规军是它五倍以上、它的主力确已被打垮(正规军剩不到满编三成)，才每年有几率举国归附，统一十年后几率加倍
//         (以前不交战的也算，"不到统一者十分之一"也算打垮)；有统一倾向的统一者据有过半以后，接壤的一两城小国
//         正规军不到它五分之一的，不交战也照这个几率举国归附(用户 2026-11-08 选"大势已去的小国归附")；
//       - 战线推进加快一半，十年后加倍；有统一倾向的(华夏)快一倍、十年后三倍(用户 2026-11-08 选"推进再快一些"，见 PushFactor)；
//       - 统一者处在开国气象里(见 InGrace)：积弊不涨、不起事、不分裂；
//   · 统一完成(占到九成，或天下再没有别的独立势力)：开国气象延续三十年(同一家第二次统一只有十年)；之后积弊按王朝年岁慢慢沉积(见 MaladySystem.Pace)，
//     末世崩溃，天下重回乱世，再出新的统一者。一个王朝只统一一次(改朝换代才能再来，见 OnDynastyChanged)；
//   · 收拾残局(用户 2026-10-27 问"为什么迟迟不打燕国"，选"共主平定残余")：统一完成后天下里还剩的接壤独立之国，
//     受了天命的共主每年有机会先索称臣纳贡、不从就兴师平定(见 Pacify)——以前统一一完就不再起统一战争，
//     皇帝本人又多过不了原版开战谋划的门槛(无小人模式)，朝堂扩张要中央一场仗都没有，残余之国一留就是几十年。
//     2026-11-07 用户再定(群友"帝国不会主动出击统一天下")：天下里自己的朝贡国也打(A)；平定之战算统一战争(B)；
//     动荡期(据有五成到七成五)有统一倾向的共主按月挑一家(C)。详见 Pacify；
//   · 天命已失、统一中辍：地盘跌到 6% 以下，或不到两成、而且已不是天下国力最强的一家；天下里有别家的地盘比统一者还大；
//     或打满三十年还没统一(玩家日志 2026-10-16：有的统一战争打了一百七十多年，一直处在开国气象里，不起事、不分裂)——
//     打满三十年时地盘过半算统一了(能统一的都统一了)，不到一半就中辍。有统一倾向的(华夏)据有过半的满三十年不收束，
//     接着打到九成或再也够不着别家，至多打满 PressOnYears 年才收束(用户 2026-11-08："华夏核心区还没统一呢"，选"满 30 年不收手")。
// 半壁江山(用户 2026-12-15 "为什么现在永远都只有半壁江山"，选"五处一起改"，判定与数值都在 UnificationRules)：
//   · 大势已成(有统一倾向、占三成以上、国力是别家最强者两倍以上)的不受上面两个年限，打到统一或二十年没有进展；
//   · 大势已成的占到三成五，一两城的小国就开始不战而归附(以前要过半)；没有像样的对手了归附更快；
//   · 叛军占不到本朝三分之一的城，不算死战，照开统一战争(见 WarGoalSystem.FightingForSurvival 的 seriousOnly)；
//   · 一国跨着两个天下的，统一、开国气象记明是哪个天下的(unify_realm、unified_realm)：一时只争一个，都城所在的优先——
//     以前两个天下共用一份，后算的盖掉先算的，对照局里燕在中原挂着统一之名，几十年只打草原的部落；
//   · 接着修(用户 2026-12-15 选"接着修"，对照局查出的两个卡点)：没有战线的统一战争不占场数、拖久了罢兵(见 EndIdleWars)；
//     久乱无主的门槛再降一程(见 StrongBars)，国库空也能问鼎、只是开不了仗(见 BlockOf)；
//   · 统一后的开国气象到期后逐年消退(见 Unrest)，不再一夜之间撤光。
// 游牧难一统(用户 2026-10-20："游牧应该很难大一统"，"只要出现雄主快速统一，只要一死就会开始动荡")：游牧政权
// (游牧政体、汗国分封，且本国是游牧文化，帝国按核心，见 IsNomad)——
//   · 只有开国雄主(或中兴雄主，见 RulerTraitSystem.FounderReigns)在位才能发动统一战争；发动时记下这位雄主(EmpireData.nomad_hero_id)，
//     在位时照上面的规矩打，推进加成、望风归附、兵败如山倒都不变；不是帝国的游牧国没有雄主，要先称汗；
//   · 雄主不在位了(身故、被废)：统一没打完的当场中辍——打着的统一战争照中辍的规矩改名(游牧扩张/帝国扩张，见 Halt)，
//     兵败如山倒作罢；继任者不是雄主就不能再发动；
//   · 统一后的开国气象只到"雄主不在位"与"统一后满 NomadGraceYears 年"两者较早的那时(别的政体照旧 GraceYears 年)；
//   · 雄主之后第一次汗位更替必乱：不看积弊、正统(见 TakeHeroTurmoil、NomadCycleSystem.OnKhanSucceeded)，之后照常。
// 问鼎按占城、国力从大到小逐家核对(见 PickContender)：前朝冷却、开国气象只挡它自己，不冻结全天下；对手国力按除它以外的各家算。
// 文化的统一倾向(见 UnificationDrive)放宽久乱之后的门槛，开打以后加场数、加推进、过半不收束、小国归附；开战闸门、军饷都不绕。
// 上面说的"接壤"(问鼎够不够得着别家、统一者挑谁开战、连着三年够不着、共主收拾残局)都按法理相连且走得通算，只隔着走得通的
// 无人区也算(2026-11-07 群友"然后还是老问题，帝国不会主动出击统一天下"，见 Borders；以前只认原版邻城，隔着无人区的各家
// 统一者不打、共主不平定，三年后统一草草收束)。共主收拾残局掷中了却一家也动不了时记"[天下诊断] ... 收拾残局无从下手"(见 DiagnosePacify)。
// 周室分封(ZhouEraSystem)的天下另有一套春秋战国，不在这里管。
public static partial class UnificationSystem
{
    private const float ContenderShare = 0.4f, PowerLead = 2f, PowerLeadMinShare = 0.08f, UnifiedShare = 0.9f,
        LostShare = 0.2f, CollapsedShare = 0.06f;
    // 两家就可以争(南北对峙、分治的两朝也要能统一，以前要三家，两强对峙永远不打统一战)
    // 同时至多两场统一战争(用户 2026-10-27 嫌"统一战争太多了"，以前四场)
    private const int GraceYears = 30, MaxWars = 2, LateYears = 10, MinCities = 8, MinContenders = 2;
    // 有统一倾向的统一者占到这么多加一场、再占到这么多再加一场(见 MaxWarsOf)
    private const float ThirdWarShare = 0.3f, FourthWarShare = 0.5f;
    // 统一战争最多打这么多年；到期地盘过半算统一了，不到就中辍
    private const int MaxUnifyYears = 30;
    private const float LateUnifiedShare = 0.5f;
    // 有统一倾向的据有过半，满 MaxUnifyYears 年不收束、接着打，至多打满这么多年
    private const int PressOnYears = 50;
    // 统一者连着这么多年算不进任何天下(都城刚丢、据地不到四分之一……)才中辍
    private const int UntrackedYears = 2;
    // 同一文化圈的两座城领地接壤，或同在一块陆地上、城心相距不过这么多格，就连成一片
    private const int LinkTiles = 48;
    // 望风归附：只剩一两座城、正在交战、兵力被碾压(正规军不到统一者五分之一)、主力已垮(剩不到满编三成)
    private const float CrushRatio = 0.2f, BrokenShare = 0.3f;
    private const int SubmitMaxCities = 2;
    // 战线推进：统一者打天下里的别家；有统一倾向的按倾向加到 DrivePushBonus/DriveLatePushBonus
    private const float PushBonus = 1.5f, LatePushBonus = 2f, DrivePushBonus = 2f, DriveLatePushBonus = 3f;
    // 游牧难一统：统一后的开国气象至多这么多年(雄主先不在位就更早散)；"无雄主不能统一"的日志每家这么多年一行
    private const int NomadGraceYears = 10, NoHeroLogYears = 10;

    private static object _world;
    private static double _lastMonth = -1d, _lastYear = -1d;
    // 统一者连着几年够不着天下里的任何一家(也没在打)
    private static readonly Dictionary<long, int> Stalled = new();
    private const int StallYears = 3;
    // 连着三年够不着别家时，要占到这么多才算统一完成，不到就是统一受阻
    private const float StallUnifiedShare = 0.5f;
    // 同一家第二次统一的开国气象(年)
    private const int RepeatGraceYears = 10;
    // 久乱思治(华夏)：乱世满这么多年起门槛逐年降，再过这么多年降到底；一时得而复失(受天命不满 SteadyMandateYears 年)的不算坐稳。
    // 降到底时国力倍数是 1：占 PowerLeadMinShare 以上、国力天下第一就够格
    private const float LongChaosYears = 15f, ChaosEaseYears = 20f, EasedContenderShare = 0.15f, EasedPowerLead = 1f,
        SteadyMandateYears = 10f;
    // 前朝失命、亡国后多少年内不能再问鼎：华夏也用同一冷却，避免旧朝独占优势却额外空等二十年。
    private const int FormerLockYears = 20;
    // 上次年度统计的天下：统一者 → 它天下里的别家(按都城距离排好)
    private static readonly Dictionary<long, List<Kingdom>> Rivals = new();
    // 年结分天下逐段重排对手表、收拾残局表的那几帧(见 YearStep)：年结以外问的照去年的表(排到一半的表缺着还没排到的统一者)，
    // 年结自己照旧用正在排的；排完(见 YearEnd)清空
    private static Dictionary<long, List<Kingdom>> _lastRivals;
    private static Dictionary<long, Realm> _lastPacifying;
    private static bool _yearStepping;
    private static Dictionary<long, List<Kingdom>> RivalsSeen => _lastRivals != null && !_yearStepping ? _lastRivals : Rivals;
    private static Dictionary<long, Realm> PacifyingSeen => _lastPacifying != null && !_yearStepping ? _lastPacifying : Pacifying;
    // 上次年度统计时统一者据有天下几成(按占地加场，见 MaxWarsOf)
    private static readonly Dictionary<long, float> Shares = new();
    // 统一者连着几年算不进任何天下(见 Yearly 末尾)
    private static readonly Dictionary<long, int> Untracked = new();
    // 诊断限频：游牧无雄主不能统一(国 → 上回记的时间)；统一满十年开国气象到期(国 → 记过的那次统一时间)
    private static readonly Dictionary<long, double> NoHeroLogged = new();
    private static readonly Dictionary<long, double> GraceEndLogged = new();
    // 问鼎诊断限频：天下 → 上回记的各家卡点与时间(卡点变了才记，没变的至多 ContestLogYears 年一行)
    private static readonly Dictionary<string, (string sign, double at)> ContestLogged = new();
    private const int ContestLogYears = 10, ContestLogTop = 4;

    public static void ResetWorldState()
    {
        _world = null;
        _lastMonth = _lastYear = -1d;
        FrontCollapse.ResetWorldState();
        Stalled.Clear();
        Rivals.Clear();
        Shares.Clear();
        Idle.Clear();
        Ongoing.Clear();
        FrontSeen.Clear();
        LowWater.Clear();
        ShunnedAt.Clear();
        Untracked.Clear();
        Pacifying.Clear();
        NoHeroLogged.Clear();
        GraceEndLogged.Clear();
        ContestLogged.Clear();
        YearSlices.Cancel();
        MonthSlices.Cancel();
        MonthQueue.Clear();
        YearPacify.Clear();
        _lastRivals = null;
        _lastPacifying = null;
        _yearRealms = null;
        _yearTracked = null;
        _monthBegun = false;
        _warming = null;
        Adjacency.Clear();
        ResetSway();
    }

    #region 查询

    private static Kingdom Sovereign(Kingdom kingdom) => EmpireCoreControl.Sovereign(kingdom);

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    // 正在统一天下
    public static bool Unifying(Kingdom kingdom)
    {
        Kingdom sovereign = Sovereign(kingdom);
        return Alive(sovereign) && sovereign.GetOrCreate().unify_since >= 0d;
    }

    // 统一后的人心散了几成：0 还在开国气象里，1 已散尽(或本来就没有)；气象到期后 FadeYears 年里逐年加回来。
    // 游牧不渐退：雄主身后必乱(见文件头游牧难一统)
    public static float Unrest(Kingdom kingdom)
    {
        if (InGrace(kingdom)) return 0f;
        Kingdom sovereign = Sovereign(kingdom);
        if (!Alive(sovereign) || World.world == null) return 1f;
        double unified = sovereign.GetOrCreate().unified_at;
        if (unified < 0d || World.world.getCurWorldTime() < unified) return 1f;
        float unrest = UnificationRules.Unrest(Date.getYearsSince(unified) - GraceYearsOf(sovereign));
        return unrest >= 1f || IsNomad(sovereign) || !KeepsMandate(sovereign) ? 1f : unrest;
    }

    // 这一年起不起得了事：开国气象里不起；气象渐退的几年，越往后起事的年份越多
    public static bool Settled(Kingdom kingdom)
    {
        float unrest = Unrest(kingdom);
        if (unrest >= 1f) return false;
        return unrest <= 0f ||
               UnificationRules.QuietYear(Sovereign(kingdom).id, Date.getYear(World.world.getCurWorldTime()), unrest);
    }

    // 统一后的开国气象就是受天命的治世开头(用户 2026-10-19 选"以天命为准")：天命丢了气象就散了——
    // 以前统一"完成"却没受天命，天下显示乱世，开国气象却还在
    private static bool KeepsMandate(Kingdom sovereign) =>
        TianxiaSystem.LeadOf(sovereign.capital) == null || TianxiaSystem.MandateOf(sovereign) != null;

    // 统一战争打了几年
    private static int UnifyYears(Kingdom sovereign)
    {
        double since = sovereign.GetOrCreate().unify_since;
        return since >= 0d ? Date.getYearsSince(since) : 0;
    }

    // 开国气象还剩几年(天下窗口显示)；统一战争期间或没有开国气象时为 -1
    public static int GraceYearsLeft(Kingdom kingdom)
    {
        if (!InGrace(kingdom)) return -1;
        Kingdom sovereign = Sovereign(kingdom);
        var data = sovereign.GetOrCreate();
        int years = GraceYearsOf(sovereign);
        return data.unified_at < 0d ? -1 : Math.Max(0, years - Date.getYearsSince(data.unified_at));
    }

    // 统一后的开国气象有几年：游牧 NomadGraceYears；同一家第二次统一 RepeatGraceYears(用户 2026-10-21 选"华夏有真乱世")；其余 GraceYears
    private static int GraceYearsOf(Kingdom sovereign) =>
        IsNomad(sovereign) ? NomadGraceYears : CasteSystem.NeedsHero(sovereign) ? CasteRules.Config.grace_years : sovereign.GetOrCreate().unify_repeat ? RepeatGraceYears : GraceYears;

    // 开国气象：统一战争期间、统一后三十年(见 Empire.InFoundingGrace、RebellionSystem.CanAttempt)；
    // 游牧政权只在记下的雄主在位时有，统一后至多 NomadGraceYears 年(见文件头游牧难一统)
    public static bool InGrace(Kingdom kingdom)
    {
        Kingdom sovereign = Sovereign(kingdom);
        if (!Alive(sovereign) || World.world == null) return false;
        var data = sovereign.GetOrCreate();
        if (data.unify_since < 0d && data.unified_at < 0d) return false;
        bool nomad = IsNomad(sovereign);
        if (nomad && !HeroReigns(sovereign)) return false;
        if (data.unify_since >= 0d) return true;
        if (World.world.getCurWorldTime() < data.unified_at ||
            Date.getYearsSince(data.unified_at) >= GraceYearsOf(sovereign)) return false;
        return KeepsMandate(sovereign);
    }

    // 统一者与天下里别家的仗，不论谁先动手(不受三十年强制停战、攻方议和；把对方正规军打光就举国吞并)。
    // 共主兴师平定天下里别家的仗也算(用户 2026-11-07 选「平定之战算统一战争」：Pacify 开的、记作统一的仗，见 Pacifies)。
    // 统一者跟天下以外的国家(别的文化、别处)打的是寻常战争
    public static bool IsUnificationWar(War war)
    {
        if (war?.data == null || war.hasEnded()) return false;
        Kingdom attacker = war.getMainAttacker(), defender = war.getMainDefender();
        return Contends(attacker, defender) || Contends(defender, attacker) ||
               war.GetEmpireWarType() == EmpireWarType.统一 && Pacifies(attacker, defender) ||
               // 区域霸主的兼并之战(见 UnificationSystem.Hegemony)
               IsSwayWar(war, attacker) ||
               // 积弊深、正统低的国转移矛盾开的(见 UnificationSystem.Diversion)
               IsDivertWar(war, attacker, defender);
    }

    // holder 是天下共主，它收拾残局的天下里有 rival 这一家(年度结算记下，见 Pacify；失了天命、天下散了就不算，
    // 年底照统一中辍的规矩改名，见 RetagStaleWars)
    private static bool Pacifies(Kingdom holder, Kingdom rival)
    {
        Kingdom sovereign = Sovereign(holder), foe = Sovereign(rival);
        if (!Alive(sovereign) || !Alive(foe) || sovereign == foe) return false;
        foreach (Realm realm in PacifyingSeen.Values)
            if (realm.lead.mandate_kingdom_id == sovereign.id && realm.members.Contains(foe)) return true;
        return false;
    }

    // unifier 正在统一的天下里有 rival 这一家
    public static bool Contends(Kingdom unifier, Kingdom rival)
    {
        Kingdom sovereign = Sovereign(unifier), foe = Sovereign(rival);
        return Alive(sovereign) && Alive(foe) && sovereign != foe && sovereign.GetOrCreate().unify_since >= 0d &&
               RivalsSeen.TryGetValue(sovereign.id, out List<Kingdom> rivals) && rivals.Contains(foe);
    }

    // 同一个天下(用户 2026-10-19 选"统一按帝国核心")：都城都在帝国核心的天下里就比天下；都不在就照旧按文化圈；
    // 外族据有这个天下四分之一以上的城也算天下一家(都城在草原也算，用户选"可受天命、本族可光复"，见 Tally)
    public static bool SameRealm(Kingdom a, Kingdom b)
    {
        if (!Alive(a) || !Alive(b) || SubTianxia.Apart(a, b)) return false;
        EmpireCore la = TianxiaSystem.LeadOf(a.capital), lb = TianxiaSystem.LeadOf(b.capital);
        if (la != null && la == lb) return true;
        if (la != null && HoldsShare(b, la) || lb != null && HoldsShare(a, lb)) return true;
        return la == null && lb == null && SameSphere(a, b);
    }

    // 外族算天下一家要据有几成
    private const float ForeignMemberShare = 0.25f;

    private static bool HoldsShare(Kingdom kingdom, EmpireCore lead)
    {
        List<City> cities = TianxiaSystem.Cities(lead);
        if (cities.Count == 0) return false;
        Kingdom sovereign = Sovereign(kingdom);
        int held = cities.Count(city => city?.kingdom != null && Sovereign(city.kingdom) == sovereign);
        return held >= cities.Count * ForeignMemberShare;
    }

    // 同一文化圈(本国文化的天下标识相同，见 LineOf)
    public static bool SameSphere(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null) return false;
        string line = LineOf(CultureService.GetRealmCulture(a));
        return line != null && line == LineOf(CultureService.GetRealmCulture(b));
    }

    // 战线推进：统一者打天下里的别家快一半，统一十年后加倍；有统一倾向的(华夏)按倾向加到快一倍、十年后三倍
    public static float PushFactor(Kingdom side, Kingdom opponent)
    {
        Kingdom sovereign = Sovereign(side), foe = Sovereign(opponent);
        if (!Alive(sovereign) || !Alive(foe) || sovereign == foe) return 1f;
        // 区域霸主兼并霸域里的各家也快几成(见 UnificationSystem.Hegemony)
        if (sovereign.GetOrCreate().unify_since < 0d) return SwayPush(sovereign, foe);
        float drive = Mathf.Clamp01(UnificationDrive.Of(sovereign));
        return UnifyYears(sovereign) >= LateYears
            ? Mathf.Lerp(LatePushBonus, DriveLatePushBonus, drive)
            : Mathf.Lerp(PushBonus, DrivePushBonus, drive);
    }

    // 同时可打几场统一战争：两场；有统一倾向的占到三成三场、过半四场
    private static int MaxWarsOf(Kingdom unifier)
    {
        if (UnificationDrive.Of(unifier) <= 0f || !Shares.TryGetValue(unifier.id, out float share)) return MaxWars;
        return MaxWars + (share >= ThirdWarShare ? 1 : 0) + (share >= FourthWarShare ? 1 : 0);
    }

    // 有统一倾向、据有过半的统一者满了 MaxUnifyYears 年还接着打(至多 PressOnYears 年)
    private static bool PressesOn(Kingdom unifier, float share) =>
        UnificationDrive.Of(unifier) > 0f && share >= LateUnifiedShare && UnifyYears(unifier) < PressOnYears;

    // 改朝换代：新王朝可以再统一一次；但本国仍受着天命(篡位、内禅接手的是现成的天下)时不清——
    // 以前篡了共主的人马上又算统一者、再得三十年开国气象(连保留积弊的权臣篡位也是)。
    // withinCourt：朝廷里的易代(权臣篡位、外戚代立、兵变禅让……，见 DynasticCycleSystem.Transition)——
    // 统一战争打到一半的接着打(北周到隋、后周到宋那样，新朝接过的是现成的大业)，以前一换姓就作废、从头问鼎
    public static void OnDynastyChanged(Empire empire, bool withinCourt = false)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!Alive(core) || TianxiaSystem.MandateOf(core) != null) return;
        var data = core.GetOrCreate();
        if (withinCourt && data.unify_since >= 0d)
        {
            LogService.LogInfo($"[EmpireCraft][天下大势] {core.GetKingdomName()} 朝中易代，统一战争接着打(第{UnifyYears(core)}年)");
            return;
        }
        data.unify_since = -1d;
        data.unified_at = -1d;
        data.unify_repeat = false;
    }

    // 前朝不能马上再问鼎：失了这个天下天命的那一国，或君主宗族的帝国亡了不久的，FormerLockYears 年内
    // 不发动统一战争；中兴之主(含中兴雄主)在位不在此限
    // 问鼎的门槛(占比、国力是第二名的几倍)：久乱思治逐年降(见文件头)。
    // 有统一倾向的(华夏)按倾向降；没有统一倾向的定居文化也照样降到底(用户 2026-11-17 选"定居文化也久乱思治"：
    // 独立核心长跑一百多年，阿拉伯 94 城 59 家、天竺 84 城 25 家，最大的一家不到一成，乱了三百多年没人够得上四成的门槛)；
    // 游牧不降，照旧要雄主在位(游牧难一统)。只放宽门槛：加场、推进、过半不收束、小国归附仍只给有统一倾向的
    // 2026-11-22 玩家反馈"罗马系国家太容易大一统"：罗马天下一个就合了六个文化，门槛降到底(一成五，或八成国力第一)谁都够得上。
    // 没有统一倾向的定居文化只降七成：到底时占两成二，或占 8% 且国力是第二名的一倍三
    private const float SettledChaosEase = 0.7f;
    // 封建附庸的城算在宗主名下(EmpireCoreControl.Sovereign)，可只有行西式封建附庸的收得了附庸，别的文明打赢了只得朝贡、
    // 不算占比——同一份反馈的头一条原因：攻下一国都城收为附庸，整国的城都算进问鼎的占比。问鼎门槛里附庸的城打对折
    private const float VassalDiscount = 0.5f;

    // 统一战争不受过度扩张、一代人侵占上限管(见 WarGoalSystem.Decide、AdministrativeControlSystem.GenerationExhausted)——
    // 行西式封建附庸、又没有统一倾向的不在此列(同一份反馈)：它过度扩张了照旧只能收附庸，附庸也算进天下，只是慢
    public static bool ExpansionExempt(War war, Kingdom attacker) =>
        IsUnificationWar(war) &&
        !(FeudalVassalService.UsesFeudalVassals(attacker) && UnificationDrive.Of(Sovereign(attacker) ?? attacker) <= 0f);

    private static (float share, float lead) Bars(Realm realm, Kingdom top)
    {
        float drive = Mathf.Max(UnificationDrive.Of(top), IsNomad(top) ? 0f : SettledChaosEase);
        // 没有帝国法理的天下里，部落还没到争天下的时候
        if (drive <= 0f || realm.lead == null && TribalFissionService.IsTribal(top)) return (ContenderShare, PowerLead);
        float ease = drive * Mathf.Clamp01((ChaosYears(realm) - LongChaosYears) / ChaosEaseYears);
        return (Mathf.Lerp(ContenderShare, EasedContenderShare, ease), Mathf.Lerp(PowerLead, EasedPowerLead, ease));
    }

    // 占地少、国力强那条路的门槛(平时占 PowerLeadMinShare 以上、国力够倍数)：久乱无主再降一程(见 UnificationRules.LeaderlessBars)
    private static (float share, float lead) StrongBars(Realm realm, Kingdom top, float leadBar) =>
        IsNomad(top) || realm.lead == null && TribalFissionService.IsTribal(top)
            ? (PowerLeadMinShare, leadBar)
            : UnificationRules.LeaderlessBars(ChaosYears(realm), UnificationDrive.Of(top), PowerLeadMinShare, leadBar);

    // 乱了几年：从上一位坐稳了的共主失命算起；从没有过坐稳的共主就从天下(帝国法理)立起算；天命有主时为 0。
    // 还没有帝国法理的天下从这片最老的城建起算：城的建造时间本来就随存档，不靠连片编号，读档、换主都不重置
    private static float ChaosYears(Realm realm)
    {
        EmpireCore lead = realm.lead;
        if (World.world == null) return 0f;
        if (lead == null)
        {
            double oldest = double.MaxValue;
            foreach (City city in realm.cities)
                if (city?.data != null && city.data.created_time < oldest) oldest = city.data.created_time;
            return oldest >= World.world.getCurWorldTime() ? 0f : Date.getYearsSince(oldest);
        }
        double since = -1d;
        foreach (MandateRecord record in lead.mandate_history ?? new List<MandateRecord>())
        {
            if (record.lost_at < 0d) return 0f;
            if (record.claimed_at >= 0d && Date.getYearsSince(record.claimed_at) - Date.getYearsSince(record.lost_at) >= SteadyMandateYears)
                since = Math.Max(since, record.lost_at);
        }
        if (since < 0d) since = lead.create_timestamp;
        double now = World.world.getCurWorldTime();
        return since < 0d || now < since ? 0f : Date.getYearsSince(since);
    }

    private static bool FormerLocked(Realm realm, Kingdom top)
    {
        if (!Alive(top) || World.world == null) return false;
        if (RulerTraitSystem.ReignedBy(top, RulerTraitSystem.Restorer) || RulerTraitSystem.ReignedBy(top, RulerTraitSystem.GreatRestorer))
            return false;
        int lockYears = FormerLockYears;
        double now = World.world.getCurWorldTime();
        bool Recent(double at) => at >= 0d && now >= at && Date.getYearsSince(at) < lockYears;
        if (realm.lead != null && realm.lead.mandate_former_kingdom_id == top.id && Recent(realm.lead.mandate_lost_at)) return true;
        SpecificClan clan = RulerPersonText.ClanOf(top.RulerPerson());
        return clan != null && Recent(clan.empire_fall_timestamp);
    }

    #endregion

    #region 游牧难一统

    // 游牧政权：真游牧(游牧政体、汗国分封，且本国文化真是游牧或水土整国游牧化，见 KingdomExtension.IsTrueNomad；
    // sovereign 是一家之主，帝国按核心)。文化这一条是用户 2026-10-21 选的：以前只看政体，阿兹特克、奥吉布瓦这类挂在
    // 游牧线、并不游牧的文化也吃到"雄主在位才能统一、开国气象 10 年、雄主身后必乱"；征服王朝从俗改了政体的照旧不算
    private static bool IsNomad(Kingdom sovereign) =>
        Alive(sovereign) && EmpireCraft.Scripts.GameClassExtensions.KingdomExtension.IsTrueNomad(sovereign);

    // 记雄主的地方：统一者是帝国(核心)时它的帝国数据；不是帝国就没有雄主可记
    private static EmpireData HeroState(Kingdom sovereign)
    {
        Empire empire = sovereign?.GetEmpire();
        return empire?.data != null && !empire.isRekt() && empire.CoreKingdom == sovereign ? empire.data : null;
    }

    // 记下的雄主还在位：仍是这个帝国的君主，仍是开国雄主或中兴雄主
    private static bool HeroReigns(Kingdom sovereign)
    {
        EmpireData state = HeroState(sovereign);
        if (state == null || state.nomad_hero_id < 0L) return false;
        PersonView emperor = sovereign.GetEmpire().EmperorPerson;
        return emperor.Alive && emperor.Id == state.nomad_hero_id && RulerTraitSystem.FounderReigns(sovereign);
    }

    // 发动统一战争时记下在位的雄主；袭掠成名的雄主也记(见 NomadRaidSystem.Hero，用户 2026-10-21 选"游牧雄主死后真分裂")。
    // 开国的大汗同日也记过，玩家随即反馈"帝国容易突然碎一地"，用户选回调后不再记(见 NomadCycleSystem.RememberHero)
    internal static void RememberHero(Kingdom sovereign)
    {
        EmpireData state = HeroState(sovereign);
        PersonView hero = sovereign.GetEmpire() is Empire realm ? realm.EmperorPerson : default;
        if (state == null || !hero.Alive) return;
        state.nomad_hero_id = hero.Id;
        state.nomad_hero_name = hero.Name ?? "";
    }

    // 记下的雄主不在位了：统一没打完的当场中辍，统一后还在开国气象里的气象就此散了；
    // 留下"雄主之后第一次换汗必乱"(见 TakeHeroTurmoil)
    private static void HeroFell(Empire empire)
    {
        EmpireData state = empire.data;
        Kingdom core = empire.CoreKingdom;
        string hero = state.nomad_hero_name ?? "";
        state.nomad_hero_id = -1L;
        if (!Alive(core) || World.world == null) return;
        double now = World.world.getCurWorldTime();
        state.nomad_hero_fell_at = now;
        var data = core.GetOrCreate();
        string name = core.GetKingdomName();
        if (data.unify_since >= 0d)
        {
            int years = UnifyYears(core);
            Halt(core);
            Record(core, "unify_hero_fell_history", name, hero);
            LogService.LogInfo($"[EmpireCraft][天下大势] {name} 失了雄主{hero}(统一战争第{years}年)，统一中辍，打着的统一战争改名");
            return;
        }
        if (data.unified_at >= 0d && now >= data.unified_at && Date.getYearsSince(data.unified_at) < NomadGraceYears)
        {
            Record(core, "unify_hero_grace_end_history", name, hero);
            LogService.LogInfo($"[EmpireCraft][天下大势] {name} 失了雄主{hero}，统一后第{Date.getYearsSince(data.unified_at)}年开国气象结束");
            return;
        }
        LogService.LogInfo($"[EmpireCraft][天下大势] {name} 失了雄主{hero}({(data.unified_at >= 0d ? "统一后开国气象已过" : "统一未成")})，下回换汗必乱");
    }

    // 统一中辍：不再算统一者；它打着的统一战争照年度清理的规矩改名(见 RetagStaleWars)，兵败如山倒作罢。
    // 只动它自己发动的仗——年度结算中途别家的对手表还没重建，不能整个世界一起改
    private static void Halt(Kingdom unifier)
    {
        unifier.GetOrCreate().unify_since = -1d;
        Stalled.Remove(unifier.id);
        Rivals.Remove(unifier.id);
        FrontCollapse.Release(unifier);
        foreach (War war in unifier.getWars().ToList())
        {
            if (war?.data == null || war.hasEnded() || war.GetEmpireWarType() != EmpireWarType.统一 ||
                Sovereign(war.getMainAttacker()) != unifier) continue;
            Retag(war);
        }
    }

    // 游牧统一者没有雄主在位了就中辍，返回 true(见文件头游牧难一统)：记下的雄主不在位按 HeroFell 收场；
    // 旧档里打着统一战争却没记下雄主的，雄主在位就补记，不在就中辍
    private static bool HeroLost(Kingdom unifier)
    {
        // 种姓文明(见 CasteSystem)：没有雄主在位，诸邦合不拢
        if (CasteSystem.NeedsHero(unifier) && !IsNomad(unifier))
        {
            bool full = CasteSystem.Full(unifier);
            if (RulerTraitSystem.FounderReigns(unifier) && !full) return false;
            if (full)
            {
                Halt(unifier);
                LogService.LogInfo($"[EmpireCraft][天下大势] {unifier.GetKingdomName()} 种姓文明里合到头了，统一收手");
                return true;
            }
            int spent = UnifyYears(unifier);
            Halt(unifier);
            Record(unifier, "caste_unify_halt_history", unifier.GetKingdomName());
            LogService.LogInfo($"[EmpireCraft][天下大势] {unifier.GetKingdomName()} 种姓文明无雄主在位(统一战争第{spent}年)，统一中辍");
            return true;
        }
        if (!IsNomad(unifier)) return false;
        EmpireData state = HeroState(unifier);
        if (state != null && state.nomad_hero_id >= 0L)
        {
            if (HeroReigns(unifier)) return false;
            HeroFell(unifier.GetEmpire());
            return true;
        }
        if (state != null && RulerTraitSystem.FounderReigns(unifier))
        {
            RememberHero(unifier);
            return false;
        }
        int years = UnifyYears(unifier);
        Halt(unifier);
        Record(unifier, "unify_no_hero_history", unifier.GetKingdomName());
        LogService.LogInfo($"[EmpireCraft][天下大势] {unifier.GetKingdomName()} 游牧无雄主在位(统一战争第{years}年)，统一中辍");
        return true;
    }

    // 每月：各帝国记下的游牧雄主还在不在位，不在了按 HeroFell 收场；统一满十年雄主还在位的，开国气象到期记一行日志
    private static void WatchHeroes()
    {
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.data.nomad_hero_id < 0L) continue;
            Kingdom core = empire.CoreKingdom;
            if (!Alive(core)) continue;
            // 不再是游牧政权(改制、入主后汉化)：照别的政体的规矩，记下的雄主作罢
            if (!IsNomad(core))
            {
                empire.data.nomad_hero_id = -1L;
                continue;
            }
            if (!HeroReigns(core))
            {
                HeroFell(empire);
                continue;
            }
            var data = core.GetOrCreate();
            if (data.unify_since >= 0d || data.unified_at < 0d || World.world.getCurWorldTime() < data.unified_at ||
                Date.getYearsSince(data.unified_at) < NomadGraceYears ||
                GraceEndLogged.TryGetValue(core.id, out double logged) && logged == data.unified_at) continue;
            GraceEndLogged[core.id] = data.unified_at;
            LogService.LogInfo($"[EmpireCraft][天下大势] {core.GetKingdomName()} 统一满{NomadGraceYears}年，开国气象结束(雄主{empire.data.nomad_hero_name}仍在位)");
        }
    }

    // 新汗即位时问(见 NomadCycleSystem.OnKhanSucceeded)：是不是雄主之后第一次汗位更替。记下的雄主这才不在位的先按 HeroFell 收场
    // (统一中辍、气象散)；问过就清掉，之后的汗位更替照常。hero 是那位雄主的名字
    // 这次换汗是不是雄主之后第一次(只看不改记录)：Empire.CompleteSuccession 据此先分兀鲁思、再判汗位更替之乱
    public static bool HeroTurmoilPending(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || World.world == null) return false;
        EmpireData state = empire.data;
        Kingdom core = empire.CoreKingdom;
        if (!Alive(core) || !IsNomad(core)) return false;
        return state.nomad_hero_fell_at >= 0d || state.nomad_hero_id >= 0L && !HeroReigns(core);
    }

    public static bool TakeHeroTurmoil(Empire empire, out string hero)
    {
        hero = "";
        if (empire?.data == null || empire.isRekt() || World.world == null) return false;
        EmpireData state = empire.data;
        if (state.nomad_hero_id < 0L && state.nomad_hero_fell_at < 0d) return false;
        Kingdom core = empire.CoreKingdom;
        // 不再是游牧政权：照别的政体的规矩
        if (!Alive(core) || !IsNomad(core))
        {
            state.nomad_hero_id = -1L;
            state.nomad_hero_fell_at = -1d;
            return false;
        }
        if (state.nomad_hero_id >= 0L && !HeroReigns(core)) HeroFell(empire);
        if (state.nomad_hero_fell_at < 0d) return false;
        state.nomad_hero_fell_at = -1d;
        hero = state.nomad_hero_name ?? "";
        return true;
    }

    // 游牧无雄主在位、本可发动统一战争的(诊断，每家 NoHeroLogYears 年一行)
    private static void LogNoHero(Kingdom top, Realm realm, float share)
    {
        double now = World.world.getCurWorldTime();
        if (NoHeroLogged.TryGetValue(top.id, out double at) && now >= at && Date.getYearsSince(at) < NoHeroLogYears) return;
        NoHeroLogged[top.id] = now;
        LogService.LogInfo($"[EmpireCraft][天下大势] {realm.line}：{top.GetKingdomName()} 据有{share:P0}，无雄主在位，不能发动统一战争");
    }

    #endregion

    #region 天下

    // 文化圈：按城市实际的文化分，不按制度线——制度线是借用的科技树，一条线下有好几种文化
    // (游牧线有游牧、阿兹特克、奥吉布瓦，罗马线有维京、斯拉夫、法兰克……)。玩家反馈 2026-10-17：
    // 汗国把周围一城一国的别的文化当成同一个天下打统一战争——跨文化的扩张走游牧扩张、寻常战争。
    // 文化配置里标了同一天下标识的(华夏、中国、山海都标 Huaxia)合在一起
    private static string LineOf(string culture)
    {
        if (string.IsNullOrEmpty(culture)) return null;
        try
        {
            return culture.GetTianxiaId();
        }
        catch
        {
            return culture;
        }
    }

    private static object IslandOf(WorldTile tile) => tile?.region?.island;

    // 天下(一个文化圈里连成一片的城)：各家占的城；members = 都城在这片里的各家(天下的人)
    private sealed class Realm
    {
        public string line;
        // 按天下(帝国核心)划的：主核心；按文化连片的为空
        public EmpireCore lead;
        public int total;
        public readonly Dictionary<Kingdom, int> held = new();
        // held 里经封建附庸算到宗主名下的那部分(问鼎门槛里打折，见 VassalDiscount)
        public readonly Dictionary<Kingdom, int> vassalHeld = new();
        public readonly HashSet<City> cities = new();
        public readonly HashSet<Kingdom> members = new();

        // 年结分到多帧，清点之后亡了的国、没了的城剔掉：照旧问它们会空引用，后面几步整年都结不成。
        // 没了的对象算不出原来的散列，不逐个删，挑出还在的重装
        public void DropDead()
        {
            Keep(held);
            Keep(vassalHeld);
            List<Kingdom> alive = members.Where(Alive).ToList();
            if (alive.Count < members.Count)
            {
                members.Clear();
                members.UnionWith(alive);
            }
            List<City> standing = cities.Where(city => city?.data != null && !city.isRekt()).ToList();
            if (standing.Count == cities.Count) return;
            cities.Clear();
            cities.UnionWith(standing);
        }

        private static void Keep(Dictionary<Kingdom, int> table)
        {
            List<KeyValuePair<Kingdom, int>> alive = table.Where(entry => Alive(entry.Key)).ToList();
            if (alive.Count == table.Count) return;
            table.Clear();
            foreach (KeyValuePair<Kingdom, int> entry in alive) table[entry.Key] = entry.Value;
        }

        // 存档里记统一战争争的是哪个天下
        public string Key => lead != null ? $"core:{lead.id}" : $"line:{line}";
        public bool IsHome(Kingdom kingdom) => kingdom.capital != null && cities.Contains(kingdom.capital);
        public bool UnifiedBy(Kingdom kingdom) => kingdom.GetOrCreate().unify_since >= 0d && kingdom.GetOrCreate().unify_realm == Key;
    }

    // 旧档、天下并分之后：统一战争记的天下不在了，改记都城所在的那个，都城不在哪个天下里就记占城最多的
    private static void AdoptRealms(List<Realm> realms)
    {
        var keys = new HashSet<string>(realms.Select(realm => realm.Key));
        foreach (Kingdom holder in realms.SelectMany(realm => realm.members).Distinct().ToList())
        {
            var data = holder.GetOrCreate();
            if (data.unify_since < 0d || keys.Contains(data.unify_realm ?? "")) continue;
            data.unify_realm = realms.Where(realm => realm.members.Contains(holder))
                .OrderByDescending(realm => realm.IsHome(holder)).ThenByDescending(realm => realm.held[holder]).First().Key;
        }
    }

    // 统一完成或收束：从这时起算开国气象
    private static void Settle(Kingdom unifier, Realm realm, double now)
    {
        var data = unifier.GetOrCreate();
        data.unify_since = -1d;
        data.unified_at = now;
        data.unified_realm = realm.Key;
    }

    // 占比涨了 ProgressStep 才算有进展，连着 StallYears 年没有就收场
    private static bool Advancing(Kingdom unifier, float share, double now)
    {
        var data = unifier.GetOrCreate();
        if (data.unify_mark_at < data.unify_since || data.unify_mark_at > now || UnificationRules.Progressed(share, data.unify_mark))
        {
            data.unify_mark = share;
            data.unify_mark_at = now;
        }
        return Date.getYearsSince(data.unify_mark_at) < UnificationRules.StallYears;
    }

    // 天下(见 TianxiaSystem)：有帝国核心的城按核心所在的天下归拢(法理，不论文化、不论连不连片)；
    // 还没有帝国核心的城照旧按文化连片
    private const int MinCoreCities = 5;

    // 还没有帝国核心、按文化连片的天下(天下图层上显示，见 TianxiaMap)：每年结算时记下，城 → 第几片
    private static readonly Dictionary<long, int> UncoredOf = new();
    private static readonly List<List<City>> Uncored = new();
    private static object _uncoredWorld;
    // 每年重算一次就加一(图层按它清掉缓存的称呼)
    public static int UncoredVersion { get; private set; }

    public static List<City> UncoredRealmOf(City city)
    {
        if (city?.data == null || !ReferenceEquals(_uncoredWorld, World.world) ||
            !UncoredOf.TryGetValue(city.data.id, out int index)) return null;
        return Uncored[index];
    }

    public static IEnumerable<List<City>> UncoredRealms() =>
        ReferenceEquals(_uncoredWorld, World.world) ? Uncored : Enumerable.Empty<List<City>>();

    // 零星城(用户 2026-10-19 选"并入相邻天下"；玩家："这两个城市死活算不进天下里面")：法理不在任何帝国核心、
    // 同一文化圈里又连不成八城一片的城，以前两头不算——不在核心的天下里，也凑不成"未立核心"的天下。
    // 现在算进与它接壤(没有就同一块陆地上相近)的同一文化圈天下：计入天下城数、图层着色、统一战争；法理不动。每年结算时重算
    private static readonly Dictionary<long, long> OrphanOf = new();
    private static object _orphanWorld;

    public static EmpireCore OrphanLeadOf(City city)
    {
        if (city?.data == null || OrphanOf.Count == 0 || !ReferenceEquals(_orphanWorld, World.world) ||
            !OrphanOf.TryGetValue(city.data.id, out long leadId)) return null;
        EmpireCore lead = EmpireCoreManager.Get(leadId);
        return lead != null && TianxiaSystem.Lead(lead) == lead ? lead : null;
    }

    // 一片零星城该并进哪个天下：同一文化圈的天下里，与这片接壤的城最多的；都不接壤就看同一块陆地上相近的
    private static EmpireCore NeighbourLead(List<City> group, string line, Dictionary<EmpireCore, List<City>> byLead)
    {
        var score = new Dictionary<EmpireCore, int>();
        foreach (City city in group)
            foreach (City next in city.neighbours_cities ?? new HashSet<City>())
            {
                EmpireCore lead = TianxiaSystem.CoreLeadOf(next);
                if (lead == null || !byLead.ContainsKey(lead) || !SameLine(lead, line)) continue;
                score.TryGetValue(lead, out int count);
                score[lead] = count + 1;
            }
        if (score.Count == 0)
            foreach (KeyValuePair<EmpireCore, List<City>> pair in byLead)
            {
                if (!SameLine(pair.Key, line)) continue;
                int links = group.Sum(city => pair.Value.Count(other => Linked(city, other)));
                if (links > 0) score[pair.Key] = links;
            }
        return score.Count == 0 ? null : score.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.id).First().Key;
    }

    private static bool SameLine(EmpireCore lead, string line) =>
        TianxiaSystem.Members(lead).Any(core => LineOf(core.default_culture) == line);

    private static void RememberUncored(List<Realm> realms)
    {
        UncoredOf.Clear();
        Uncored.Clear();
        _uncoredWorld = World.world;
        UncoredVersion++;
        foreach (Realm realm in realms)
        {
            if (realm.lead != null) continue;
            var cities = realm.cities.ToList();
            foreach (City city in cities)
                if (city?.data != null) UncoredOf[city.data.id] = Uncored.Count;
            Uncored.Add(cities);
        }
    }

    private static List<Realm> Survey()
    {
        var byLine = new Dictionary<string, List<City>>();
        var byLead = new Dictionary<EmpireCore, List<City>>();
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt() || city.kingdom == null || city.kingdom.wild) continue;
            EmpireCore lead = TianxiaSystem.CoreLeadOf(city);
            if (lead != null)
            {
                if (!byLead.TryGetValue(lead, out List<City> cored)) byLead[lead] = cored = new List<City>();
                cored.Add(city);
                continue;
            }
            if (IslandOf(city.getTile()) == null) continue;
            string line = LineOf(CultureService.GetMainCulture(city, false));
            if (line == null) continue;
            if (!byLine.TryGetValue(line, out List<City> list)) byLine[line] = list = new List<City>();
            list.Add(city);
        }
        var realms = new List<Realm>();
        var uncored = new List<Realm>();
        var queue = new Queue<City>();
        foreach (KeyValuePair<string, List<City>> pair in byLine)
        {
            // 同一条线的城按接壤、相近连成一片一片
            var remaining = new List<City>(pair.Value);
            while (remaining.Count > 0)
            {
                var realm = new Realm { line = pair.Key };
                City start = remaining[remaining.Count - 1];
                remaining.RemoveAt(remaining.Count - 1);
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    City city = queue.Dequeue();
                    realm.cities.Add(city);
                    for (int i = remaining.Count - 1; i >= 0; i--)
                    {
                        if (!Linked(city, remaining[i])) continue;
                        queue.Enqueue(remaining[i]);
                        remaining[i] = remaining[remaining.Count - 1];
                        remaining.RemoveAt(remaining.Count - 1);
                    }
                }
                uncored.Add(realm);
            }
        }
        // 连不成八城一片的零星城并进相邻的同一文化圈天下(见 OrphanLeadOf)
        OrphanOf.Clear();
        _orphanWorld = World.world;
        foreach (Realm realm in uncored)
        {
            if (realm.cities.Count >= MinCities) continue;
            List<City> group = realm.cities.ToList();
            EmpireCore target = NeighbourLead(group, realm.line, byLead);
            if (target == null) continue;
            byLead[target].AddRange(group);
            foreach (City city in group) OrphanOf[city.data.id] = target.id;
        }
        foreach (KeyValuePair<EmpireCore, List<City>> pair in byLead)
        {
            var realm = new Realm { line = TianxiaSystem.Name(pair.Key), lead = pair.Key };
            foreach (City city in pair.Value) realm.cities.Add(city);
            Tally(realm);
            // 太小的天下不打统一战争，天命照样结算
            if (pair.Value.Count >= MinCoreCities) realms.Add(realm);
            else TianxiaSystem.Settle(realm.lead, realm.held, realm.total, realm.line);
        }
        foreach (Realm realm in uncored)
        {
            if (realm.cities.Count < MinCities) continue;
            Tally(realm);
            realms.Add(realm);
        }
        if (OrphanOf.Count > 0) LogService.LogInfo($"[EmpireCraft][天下大势] {OrphanOf.Count} 座零星城并入相邻天下");
        return realms;
    }

    private static void Tally(Realm realm)
    {
        realm.total = realm.cities.Count;
        // 子天下的外藩、远藩(朝鲜、越南，见 SubTianxia)：占的城不算进这个天下，它也不是天下的一家，统一战争不打它
        string id = realm.lead != null ? TianxiaSystem.TianxiaId(realm.lead) : realm.line;
        var apart = new Dictionary<Kingdom, bool>();
        foreach (City city in realm.cities)
        {
            Kingdom holder = Sovereign(city.kingdom);
            if (!Alive(holder)) continue;
            if (!apart.TryGetValue(holder, out bool sub)) apart[holder] = sub = SubTianxia.Outside(holder, id);
            if (sub)
            {
                realm.total--;
                continue;
            }
            realm.held.TryGetValue(holder, out int count);
            realm.held[holder] = count + 1;
            if (FeudalVassalService.GetOverlord(city.kingdom) == null) continue;
            realm.vassalHeld.TryGetValue(holder, out int vassal);
            realm.vassalHeld[holder] = vassal + 1;
        }
        // 天下一家：都城在这片天下里的，连同据有四分之一以上的外族(都城在草原也算——外族入主可受天命，本族可光复)
        foreach (KeyValuePair<Kingdom, int> pair in realm.held)
            if (pair.Key.capital != null && realm.cities.Contains(pair.Key.capital) ||
                realm.lead != null && pair.Value >= realm.total * ForeignMemberShare) realm.members.Add(pair.Key);
    }

    // 两座城连成一片：领地接壤，或同一块陆地上城心相距不远
    private static bool Linked(City a, City b)
    {
        // 不跨海(用户："跨大陆跨海洋就算了")：隔海接壤的也不连
        WorldTile ta = a.getTile(), tb = b.getTile();
        if (ta == null || tb == null || IslandOf(ta) != IslandOf(tb)) return false;
        if (a.neighbours_cities != null && a.neighbours_cities.Contains(b)) return true;
        return Toolbox.SquaredDistTile(ta, tb) <= LinkTiles * LinkTiles;
    }

    // 这一家是这个天下的人(都城在这片里)：只有它们能做统一者、是统一的对象
    private static bool Belongs(Kingdom sovereign, Realm realm) => Alive(sovereign) && realm.members.Contains(sovereign);

    // 两家接壤：法理相连且走得通(邻城地块相接、或只隔着无人区，两边军队走得到一起，见 WarReach.WalkableNeighbours)，或隔海相望(见 StraitReach)。
    // 接壤按家现查(见 NeighboursOf)：问到哪一家才量那一家的城，半个月内照用，不逐帧重建；各处都先核对两家还在不在，半个月里易手的几座城下个月就认得。
    // 2026-11-07 群友"然后还是老问题，帝国不会主动出击统一天下"：以前只认原版邻城(地块真正相接)。10-29 起连片的山脉沙漠划成无人区、
    // 不归任何城，隔着它的两座城不再是原版邻城(三国剧本 90 年存档：法理相邻却不接壤的城 429 对)；11-04 开战闸与 AI 挑目标已改成
    // "法理相连且走得通才算邻国"(见 WarReach)，这里漏了——隔着无人区的天下各家：问鼎时算"够不着别家"、统一者不对它们宣战、
    // 连着三年"够不着"就把统一草草收束(过半的还受天命、得三十年开国气象)、共主收拾残局也不去平定。
    // 真接壤却走不通的(隔着过不去的高山)同样不算，同 11-04 的定案；没开无人区时与原版邻城一样
    private static readonly Dictionary<Kingdom, (double at, HashSet<Kingdom> near)> Adjacency = new();
    private const double AdjacencyKeep = 2.5d;

    private static bool Borders(Kingdom sovereign, Kingdom rival) =>
        NeighboursOf(sovereign).Contains(rival) || StraitReach.Across(sovereign, rival);

    // 一家(按宗主算，见 Sovereign)走得通的邻家：只量这一家连同附庸、帝国成员的城。
    // 以前头一问就把全图各家的接壤一起建好，大图一次五六十毫秒，年结、月结赶上的那一帧就卡住；问到的只是几家统一者、共主、霸主。
    // 月结里统一者开战要问的那一份提前分段量好(见 WarmNeighbours)，这里多半是现成的
    private static HashSet<Kingdom> NeighboursOf(Kingdom own)
    {
        if (own == null) return new HashSet<Kingdom>();
        if (FreshNeighbours(own, out HashSet<Kingdom> hit)) return hit;
        using var measure = FrameProfiler.Measure("天下大势·接壤表");
        foreach (bool _ in MeasureNeighbours(own, sliced: false)) { }
        return Adjacency[own].near;
    }

    private static bool FreshNeighbours(Kingdom own, out HashSet<Kingdom> near)
    {
        double now = World.world.getCurWorldTime();
        near = Adjacency.TryGetValue(own, out var hit) && now >= hit.at && now - hit.at < AdjacencyKeep ? hit.near : null;
        return near != null;
    }

    // 量一家的接壤，量完记进表(时刻按量完那一刻)。sliced：分几段量，量完一座本家的城看一回时限，到了就停(返回 true)，
    // 城的名单开头点好(中途亡了的城照样跳过)
    private static IEnumerable<bool> MeasureNeighbours(Kingdom own, bool sliced)
    {
        var near = new HashSet<Kingdom>();
        // 每座城只认一次宗主(同一国的城都一样)
        var sovereigns = new Dictionary<Kingdom, Kingdom>();
        Kingdom SovereignOf(Kingdom kingdom)
        {
            if (!sovereigns.TryGetValue(kingdom, out Kingdom sovereign)) sovereigns[kingdom] = sovereign = Sovereign(kingdom);
            return sovereign;
        }
        foreach (City city in sliced ? World.world.cities.list.ToList() : World.world.cities.list)
        {
            if (city?.data == null || city.isRekt() || city.kingdom == null || SovereignOf(city.kingdom) != own) continue;
            foreach (City next in WarReach.WalkableNeighbours(city))
            {
                if (next?.kingdom == null || next.isRekt()) continue;
                Kingdom other = SovereignOf(next.kingdom);
                if (other == null || other == own) continue;
                near.Add(other);
            }
            if (sliced && YearlySlices.StepDue()) yield return true;
        }
        double now = World.world.getCurWorldTime();
        // 过了期的顺手清掉(亡了的国不留在表里)
        foreach (Kingdom stale in Adjacency.Where(pair => now < pair.Value.at || now - pair.Value.at >= AdjacencyKeep).Select(pair => pair.Key).ToList())
            Adjacency.Remove(stale);
        Adjacency[own] = (now, near);
    }

    // 月结里分段量着的那一份接壤(见 WarmNeighbours)
    private static IEnumerator<bool> _warming;

    // 统一者开战前(见 Declare)先把接壤分段量好：大国一次十几毫秒(明清 12-22 实测)，以前就挤在开战那一段里现量。
    // 这个月开不了战的不量：没有打得着的对手、统一战争满了(按全部统一战争数，比 Declare 宽)、欠饷、打不起、正在集结；
    // 这几道闸只看不改。放宽了的那几家到开战时照旧现量
    private static void WarmNeighbours(Kingdom unifier)
    {
        if (!Campaigning(unifier) || !Rivals.TryGetValue(unifier.id, out List<Kingdom> rivals) ||
            !rivals.Any(rival => Alive(rival) && Sovereign(rival) == rival && !unifier.isInWarWith(rival) && !Shunned(unifier, rival)) ||
            unifier.getWars().Count(IsUnificationWar) >= MaxWarsOf(unifier) || CorpsSystem.Unpaid(unifier) ||
            CorpsSystem.CannotFundWar(unifier) || WarMuster.Mustering(unifier) || FreshNeighbours(unifier, out _)) return;
        _warming = MeasureNeighbours(unifier, sliced: true).GetEnumerator();
    }

    private static bool Exempt(Kingdom sovereign) => ZhouEraSystem.SphereOf(sovereign) != null;

    #endregion

    #region 结算

    // 每帧(EmpireCraftStrategicScheduler)；按世界时间每月、每年各做一次
    public static void Tick()
    {
        MapBox world = World.world;
        if (world?.cities == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, world))
        {
            ResetWorldState();
            _world = world;
        }
        double now = world.getCurWorldTime();
        try
        {
            if (_lastYear < 0d || now < _lastYear || Date.getYearsSince(_lastYear) >= 1)
            {
                _lastYear = now;
                MonthSlices.Drain();
                YearSlices.Start(() => _yearStep = 0, YearStep);
                if (YearSlices.Running) return;
            }
            // 年结没做完，月结等着(照旧先年后月：月结要看年结排出的对手)
            if (YearSlices.Running)
            {
                YearSlices.Pump();
                return;
            }
            // 年结中途出错作罢的：别处不再照去年的表问
            _lastRivals = null;
            _lastPacifying = null;
            if (_lastMonth < 0d || now < _lastMonth || Date.getMonthsSince(_lastMonth) >= 1)
            {
                _lastMonth = now;
                MonthSlices.Start(() => _monthBegun = false, MonthStep);
            }
            else if (MonthSlices.Running) MonthSlices.Pump();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][天下大势] 结算失败: {exception.Message}");
        }
    }

    // 年结、月结分到多帧(2026-12-15 明清鼎革，这一项一顿一秒上下)：会开战、归附、并国，由 Tick 自己推进(见 YearlySlices)
    private static readonly YearlySlices YearSlices = new("天下大势·年结", selfPumped: true);
    private static readonly YearlySlices MonthSlices = new("天下大势·月结", selfPumped: true);
    private static int _yearStep;

    // 年结一步一帧：法理对齐、天下并分、清点；各天下的统一结算逐个天下分段，做满一段的时限就停(见 SettleRealm)；收尾(收拾残局掷骰、
    // 区域霸业、算不进天下的统一者，见 YearEnd)；收拾残局掷中了的共主挑目标、开战排在后面，逐家挨着看，自己分段(见 StepPacify)。
    // 对手表、收拾残局表清了重排，排完之前年结以外问的照去年的表(见 RivalsSeen)：以前因此清点到统一结算整步不拆，一段十几到上百毫秒
    private static bool YearStep()
    {
        _yearStepping = true;
        try
        {
            return YearStepOnce();
        }
        finally
        {
            _yearStepping = false;
        }
    }

    private static bool YearStepOnce()
    {
        switch (_yearStep)
        {
            case 0:
                // 先把城记的核心按法理对齐，天下才认得全(见 EmpireCoreManager.ReconcileCityCores)
                using (FrameProfiler.Measure("天下大势·法理对齐")) EmpireCoreManager.ReconcileCityCores();
                _yearStep++;
                return true;
            case 1:
                // 天下自动并分(按文化配置的天下标识，见 TianxiaSystem.AutoArrange)
                using (FrameProfiler.Measure("天下大势·自动并分")) TianxiaSystem.AutoArrange();
                _yearStep++;
                return true;
            case 2:
                YearBegin();
                _yearStep++;
                return true;
            case 3:
                using (FrameProfiler.Measure("天下大势·统一结算"))
                    while (_yearRealm < _yearRealms.Count)
                    {
                        Realm realm = _yearRealms[_yearRealm++];
                        realm.DropDead();
                        SettleRealm(realm);
                        if (YearlySlices.StepDue()) return true;
                    }
                _yearStep++;
                return true;
            case 4:
                YearEnd();
                _yearStep++;
                return true;
            case 5:
                if (YearPacify.Count > 0)
                {
                    using (FrameProfiler.Measure("天下大势·收拾残局"))
                        if (!StepPacify(YearPacify.Peek(), sliced: true)) YearPacify.Dequeue();
                    return true;
                }
                _yearStep++;
                return true;
            case 6:
                if (YearDivert.Count > 0)
                {
                    using (FrameProfiler.Measure("天下大势·转移矛盾"))
                    {
                        (Realm realm, Kingdom kingdom) = YearDivert.Dequeue();
                        Divert(realm, kingdom);
                    }
                    return true;
                }
                _yearStep++;
                return true;
            default:
                // 称帝、开战卡在哪一关(诊断，只记日志，自己再分帧)
                FormationDiagnostics.Yearly();
                return false;
        }
    }

    // 年结这一年的天下(清点时排好)、统一结算轮到第几个、今年算进了天下的统一者、清点的时刻
    private static List<Realm> _yearRealms;
    private static int _yearRealm;
    private static HashSet<Kingdom> _yearTracked;
    private static double _yearNow;

    // 清点：结掉上年带过来的，排好今年的天下；对手表、收拾残局表清了重排，去年的留一份(见 RivalsSeen；今年一时算不进天下的统一者照旧按它打，见 YearEnd)
    private static void YearBegin()
    {
        CarryOver();
        _lastRivals = new Dictionary<long, List<Kingdom>>(Rivals);
        _lastPacifying = new Dictionary<long, Realm>(Pacifying);
        Rivals.Clear();
        Pacifying.Clear();
        YearPacify.Clear();
        _yearNow = World.world.getCurWorldTime();
        using (FrameProfiler.Measure("天下大势·清点")) _yearRealms = Survey();
        RememberUncored(_yearRealms);
        using (FrameProfiler.Measure("天下大势·诊断")) Diagnose(_yearRealms);
        _yearTracked = new HashSet<Kingdom>();
        _yearRealm = 0;
        AdoptRealms(_yearRealms);
    }

    // 一个天下的统一结算(一段做几个天下，见 YearStep)
    private static void SettleRealm(Realm realm)
    {
        // 天命：据有天下七成五受天命，跌破一半失天命(天下无主，朝廷不解体)
        if (realm.lead != null) TianxiaSystem.Settle(realm.lead, realm.held, realm.total, realm.line);
        // 隔了几帧才轮到的天下：这期间亡了的不算
        List<Kingdom> powers = realm.members.Where(Alive).ToList();
        Kingdom unifier = powers.FirstOrDefault(realm.UnifiedBy);
        if (unifier != null)
        {
            // 游牧统一者没了雄主：统一中辍(见文件头游牧难一统)
            if (HeroLost(unifier)) return;
            // 西方封建之国不打统一战争(见 WesternRealm)：旧档里打着的就此中辍，打着的统一战争改名
            if (WesternRealm.NoHegemony(unifier))
            {
                Halt(unifier);
                Record(unifier, "unify_lost_history", unifier.GetKingdomName());
                LogService.LogInfo($"[EmpireCraft][天下大势] {realm.line}：{unifier.GetKingdomName()} 是西方之国，西方不打统一战争，统一中辍");
                return;
            }
            // 旧档里定居之国正争着草原的同样中辍
            if (SteppeContest.Outsider(realm.lead, unifier))
            {
                Halt(unifier);
                LogService.LogInfo($"[EmpireCraft][天下大势] {realm.line}：{unifier.GetKingdomName()} 是定居之国，不争草原，统一中辍");
                return;
            }
            _yearTracked.Add(unifier);
            Untracked.Remove(unifier.id);
            float share = realm.held[unifier] / (float)realm.total;
            Shares[unifier.id] = share;
            bool alone = powers.All(holder => holder == unifier || Exempt(holder));
            var data = unifier.GetOrCreate();
            if (share >= UnifiedShare || alone)
            {
                Settle(unifier, realm, _yearNow);
                Record(unifier, "unify_done_history", unifier.GetKingdomName());
                if (realm.lead != null) TianxiaSystem.Grant(realm.lead, unifier, realm.held[unifier], realm.total, realm.line);
                return;
            }
            double strongest = powers.Where(holder => holder != unifier)
                .Select(holder => WarSituation.Power(holder)).DefaultIfEmpty(0d).Max();
            bool commanding = UnificationRules.Commanding(UnificationDrive.Of(unifier), share, WarSituation.Power(unifier), strongest);
            bool advancing = Advancing(unifier, share, _yearNow);
            bool pressOn = PressesOn(unifier, share) || commanding && advancing;
            if (UnifyYears(unifier) >= MaxUnifyYears && share >= LateUnifiedShare && !pressOn)
            {
                Settle(unifier, realm, _yearNow);
                // 打满期限据有过半：这一轮统一战争收束，不写成天下已归一家
                Record(unifier, "unify_settled_history", unifier.GetKingdomName());
                if (realm.lead != null) TianxiaSystem.Grant(realm.lead, unifier, realm.held[unifier], realm.total, realm.line);
                return;
            }
            bool overtaken = UnificationRules.Overtaken(realm.held[unifier],
                powers.Where(holder => holder != unifier).Select(holder => realm.held[holder]).DefaultIfEmpty(0).Max());
            (_, float leadBar) = Bars(realm, unifier);
            (float floor, float strongLead) = StrongBars(realm, unifier, leadBar);
            if (share < Mathf.Min(CollapsedShare, floor * 0.75f) ||
                share < LostShare && UnificationRules.Faltering(WarSituation.Power(unifier), strongest, strongLead) || overtaken ||
                UnifyYears(unifier) >= MaxUnifyYears && !pressOn)
            {
                data.unify_since = -1d;
                Record(unifier, "unify_lost_history", unifier.GetKingdomName());
                return;
            }
            Rivals[unifier.id] = Opponents(unifier, realm);
            // 够不着天下里的别家、也没在打(中间隔着别的文化的国家)：连着三年就算统一了能统一的
            bool engaged = Rivals[unifier.id].Any(rival => unifier.isInWarWith(rival) || Borders(unifier, rival));
            Stalled.TryGetValue(unifier.id, out int stalled);
            Stalled[unifier.id] = stalled = engaged ? 0 : stalled + 1;
            if (stalled >= StallYears)
            {
                Stalled.Remove(unifier.id);
                Rivals.Remove(unifier.id);
                data.unify_since = -1d;
                // 够不着的只是一小半：统一受阻，不算统一完成、不受天命(以前三年停滞就算统一，占三成也给三十年开国气象)
                if (share < StallUnifiedShare)
                {
                    Record(unifier, "unify_stall_history", unifier.GetKingdomName());
                    return;
                }
                Settle(unifier, realm, _yearNow);
                Record(unifier, "unify_settled_history", unifier.GetKingdomName());
                if (realm.lead != null) TianxiaSystem.Grant(realm.lead, unifier, realm.held[unifier], realm.total, realm.line);
                return;
            }
            Submissions(unifier, realm, share, commanding);
            return;
        }
        // 乱世(两家以上)：逐家看有没有天命所归的
        Kingdom top = PickContender(realm, powers.Where(holder => !Exempt(holder) && !WarlordEraSystem.Dependent(holder) && !SubTianxia.Is(holder)).ToList());
        if (top == null) return;
        float topShare = realm.held[top] / (float)realm.total;
        // 游牧政权只有雄主在位才能发动统一战争，发动时记下这位雄主(见文件头游牧难一统)
        bool nomad = IsNomad(top);
        var topData = top.GetOrCreate();
        // 以前统一过(改朝换代会清掉，见 OnDynastyChanged)：这是同一家第二次统一
        topData.unify_repeat = topData.unified_at >= 0d;
        topData.unify_since = _yearNow;
        // 正争着别的天下、都城所在的天下轮到它了：改争这一个(见 BlockOf)
        topData.unify_realm = realm.Key;
        topData.unify_mark = topShare;
        topData.unify_mark_at = _yearNow;
        Stalled.Remove(top.id);
        _yearTracked.Add(top);
        Untracked.Remove(top.id);
        Shares[top.id] = topShare;
        if (nomad)
        {
            RememberHero(top);
            LogService.LogInfo($"[EmpireCraft][天下大势] {realm.line}：游牧 {top.GetKingdomName()} 雄主{HeroState(top)?.nomad_hero_name}在位，发动统一战争");
        }
        Record(top, "unify_start_history", top.GetKingdomName(), $"{topShare:P0}");
        Rivals[top.id] = Opponents(top, realm);
    }

    // 收尾：收拾残局掷骰、区域霸业、算不进天下的统一者
    private static void YearEnd()
    {
        List<Realm> realms = _yearRealms;
        foreach (Realm realm in realms) realm.DropDead();
        // 收拾残局：受了天命的共主平定天下里剩下的接壤独立之国(见 Pacify；这里只记下、掷骰，挑目标、开战在后面几段)
        using (FrameProfiler.Measure("天下大势·收拾残局"))
            foreach (Realm realm in realms)
                Pacify(realm);
        // 区域霸业：各天下清点霸主(见 UnificationSystem.Hegemony)
        Hegemony(realms);
        // 积弊深、正统低的国转移矛盾：先排队，下一步逐家开战(见 UnificationSystem.Diversion)
        QueueDiversions(realms);
        // 对手表、收拾残局表排完了：别处起照今年的问
        Dictionary<long, List<Kingdom>> lastRivals = _lastRivals ?? new Dictionary<long, List<Kingdom>>();
        _lastRivals = null;
        _lastPacifying = null;
        // 天下散了(都城不在任何一片天下里、天下不到八座城)的统一者：连着 UntrackedYears 年算不进天下才中辍，不再算在统一战争里。
        // 头一年照去年的对手表接着打——都城刚被攻破、据地又不到四分之一时一时算不进天下(玩家 2026-11-08 日志：韩统一第 8 年
        // 京师洛阳失守，当年就被无声清掉，打着的统一战争改名，次年从第 1 年重来)
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom) || _yearTracked.Contains(kingdom)) continue;
            var data = kingdom.GetOrCreate();
            if (data.unify_since < 0d) continue;
            Untracked.TryGetValue(kingdom.id, out int misses);
            misses++;
            if (misses < UntrackedYears && Sovereign(kingdom) == kingdom)
            {
                Untracked[kingdom.id] = misses;
                if (lastRivals.TryGetValue(kingdom.id, out List<Kingdom> rivals))
                    Rivals[kingdom.id] = rivals.Where(Alive).ToList();
                LogService.LogInfo($"[EmpireCraft][天下大势] {kingdom.GetKingdomName()} 今年算不进天下(都城{(kingdom.capital == null ? "失守" : "在天下之外")})，" +
                                   $"统一战争第{UnifyYears(kingdom)}年照旧打");
                continue;
            }
            Untracked.Remove(kingdom.id);
            Shares.Remove(kingdom.id);
            data.unify_since = -1d;
            LogService.LogInfo($"[EmpireCraft][天下大势] {kingdom.GetKingdomName()} 连着{misses}年算不进天下，统一中辍");
        }
        RetagStaleWars();
        _yearRealms = null;
        _yearTracked = null;
    }

    // 问鼎挡在哪一关(诊断照它写，见 DiagnoseContest)
    private enum ContestBlock
    {
        None, FormerLocked, Grace, Mandate, Threshold, Barred, NoHero, CannotAct, NoRival, Western, Elsewhere, Steppe
    }

    private static string ContestLabel(ContestBlock block) => block switch
    {
        ContestBlock.None => "可问鼎",
        ContestBlock.FormerLocked => "前朝冷却",
        ContestBlock.Grace => "开国气象",
        ContestBlock.Mandate => "已受天命",
        ContestBlock.Threshold => "未到门槛",
        ContestBlock.Barred => "天命有主",
        ContestBlock.NoHero => "游牧无雄主",
        ContestBlock.CannotAct => "正在死战",
        ContestBlock.NoRival => "够不着别家",
        ContestBlock.Western => "西方不争天下",
        ContestBlock.Elsewhere => "正争别的天下",
        ContestBlock.Steppe => "定居之国不争草原",
        _ => block.ToString()
    };

    // 问鼎：按占城、国力从大到小逐家核对，挑第一家够格又打得动的，一个天下一年至多一家。
    // 以前只看占城第一的一家，它在冷却里、够不上门槛，别家再合格也轮不到
    private static Kingdom PickContender(Realm realm, List<Kingdom> contenders)
    {
        if (contenders.Count < MinContenders) return null;
        var power = new Dictionary<Kingdom, double>();
        foreach (Kingdom holder in contenders) power[holder] = WarSituation.Power(holder);
        List<Kingdom> ranked = contenders.OrderByDescending(holder => realm.held[holder])
            .ThenByDescending(holder => power[holder]).ThenBy(holder => holder.id).ToList();
        var seen = new List<(Kingdom kingdom, ContestBlock block)>();
        Kingdom picked = null;
        foreach (Kingdom candidate in ranked)
        {
            ContestBlock block = BlockOf(realm, candidate, ranked, power);
            seen.Add((candidate, block));
            if (block != ContestBlock.None) continue;
            picked = candidate;
            break;
        }
        DiagnoseContest(realm, seen, ranked, power);
        return picked;
    }

    private static ContestBlock BlockOf(Realm realm, Kingdom candidate, List<Kingdom> ranked, Dictionary<Kingdom, double> power)
    {
        // 前朝失命、亡国后若干年内不能马上再问鼎(见文件头)：只挡它自己
        // 西方封建之国不问鼎：版图靠继承、共主与宣称之战慢慢合(用户 2026-12-10 选"西方不打统一战争"，见 WesternRealm)
        if (WesternRealm.NoHegemony(candidate)) return ContestBlock.Western;
        // 定居之国不统一草原：草原由草原自己的雄主来合，中原对它是和亲、互市、出塞(见 SteppeContest)。
        // 以前中原一统后顺手占到草原一成半就接着问鼎草原，十年里把可萨、突骑施一路吞光(2027-01-01 盛唐试跑)
        if (SteppeContest.Outsider(realm.lead, candidate)) return ContestBlock.Steppe;
        if (FormerLocked(realm, candidate)) return ContestBlock.FormerLocked;
        // 还在开国气象里的统一者不再起统一战；气象过了，旧王朝(崩了以后的残部)也能重新问鼎——以前"统一过"的标记永远不清，
        // 残部仍是最大一家时谁都发不起统一战，天下永远乱世
        // 统一的是别的天下(草原)，不妨碍它接着争这一个(中原)；正争着别的天下的，只有都城所在的天下才改争
        var claim = candidate.GetOrCreate();
        if (claim.unify_since >= 0d)
        {
            if (!realm.IsHome(candidate)) return ContestBlock.Elsewhere;
        }
        else if ((string.IsNullOrEmpty(claim.unified_realm) || claim.unified_realm == realm.Key) && InGrace(candidate)) return ContestBlock.Grace;
        // 已受这个天下天命的不再起统一战(它就是天下共主)
        if (TianxiaSystem.HoldsMandate(candidate, realm.lead)) return ContestBlock.Mandate;
        // 附庸的城在问鼎门槛里只算一半(见 VassalDiscount)；统一算不算完成照旧全算
        realm.vassalHeld.TryGetValue(candidate, out int vassalCities);
        float share = (realm.held[candidate] - vassalCities * VassalDiscount) / realm.total;
        double strongest = 0d;
        foreach (Kingdom other in ranked)
            if (other != candidate && power[other] > strongest) strongest = power[other];
        (float shareBar, float leadBar) = Bars(realm, candidate);
        (float strongShare, float strongLead) = StrongBars(realm, candidate, leadBar);
        if (share < shareBar && (share < strongShare || power[candidate] < strongest * strongLead)) return ContestBlock.Threshold;
        // 天下有主(治世、动荡)：别家不能问鼎，只有乱世才有统一战争(见 TianxiaSystem 天命周期)
        if (realm.lead != null && TianxiaSystem.BarsContender(realm.lead, candidate)) return ContestBlock.Barred;
        if ((IsNomad(candidate) || CasteSystem.NeedsHero(candidate)) && !RulerTraitSystem.FounderReigns(candidate) || CasteSystem.Full(candidate))
        {
            LogNoHero(candidate, realm, share);
            return ContestBlock.NoHero;
        }
        // 正在死战的这一年先不发动。国库空、欠饷的照样问鼎，只是开不了仗(见 Declare)，缓过来再打——2026-12-15 对照局：
        // 占两成、国力是第二名两倍的大国因国库空年年问不了鼎，得不到开国气象，民变四起，二十年里散得只剩半成
        if (WarGoalSystem.FightingForSurvival(candidate, seriousOnly: true)) return ContestBlock.CannotAct;
        // 谁也够不着(隔着别的文化)就发动不了；据有过半的照旧走"统一了能统一的"(见 StallYears)
        if (share < StallUnifiedShare && !ranked.Any(other => other != candidate && Borders(candidate, other))) return ContestBlock.NoRival;
        return ContestBlock.None;
    }

    // 诊断：这个天下乱世里各家卡在哪。卡点变了才记，没变的 ContestLogYears 年一行
    private static void DiagnoseContest(Realm realm, List<(Kingdom kingdom, ContestBlock block)> seen, List<Kingdom> ranked,
        Dictionary<Kingdom, double> power)
    {
        string key = $"{realm.line}#{ranked[0].id}";
        string sign = string.Join(",", seen.Take(ContestLogTop).Select(entry => $"{entry.kingdom.id}:{entry.block}"));
        double now = World.world.getCurWorldTime();
        if (ContestLogged.TryGetValue(key, out var last) && last.sign == sign && now >= last.at && Date.getYearsSince(last.at) < ContestLogYears)
            return;
        ContestLogged[key] = (sign, now);
        var parts = new List<string>();
        foreach ((Kingdom kingdom, ContestBlock block) in seen.Take(ContestLogTop))
        {
            (float shareBar, float leadBar) = Bars(realm, kingdom);
            (float strongShare, float strongLead) = StrongBars(realm, kingdom, leadBar);
            double strongest = ranked.Where(other => other != kingdom).Select(other => power[other]).DefaultIfEmpty(0d).Max();
            string ratio = strongest > 0d ? $"{power[kingdom] / strongest:0.0}" : "-";
            string extra = block == ContestBlock.FormerLocked ? $"余{FormerYearsLeft(realm, kingdom)}年" : "";
            parts.Add($"{kingdom.GetKingdomName()} 占{realm.held[kingdom] / (float)realm.total:P0}/{shareBar:P0} 国力比{ratio}/{strongLead:0.0}(占{strongShare:P0}起) " +
                      $"倾向{UnificationDrive.Of(kingdom):0.#} {ContestLabel(block)}{extra}");
        }
        LogService.LogInfo($"[EmpireCraft][天下诊断] {realm.line} {realm.total}城 {ranked.Count}家 乱世{ChaosYears(realm):0}年：{string.Join("；", parts)}");
    }

    private static int FormerYearsLeft(Realm realm, Kingdom kingdom)
    {
        double last = -1d;
        if (realm.lead != null && realm.lead.mandate_former_kingdom_id == kingdom.id) last = realm.lead.mandate_lost_at;
        SpecificClan clan = RulerPersonText.ClanOf(kingdom.RulerPerson());
        if (clan != null) last = Math.Max(last, clan.empire_fall_timestamp);
        return last < 0d ? 0 : Mathf.Max(0, FormerLockYears - Date.getYearsSince(last));
    }

    // 已不在同一天下的"统一战争"(旧存档跨文化开的、天下散了的)改名：游牧政权为游牧扩张，别的为帝国扩张
    private static void RetagStaleWars()
    {
        foreach (War war in World.world.wars.list.ToList())
        {
            if (war?.data == null || war.hasEnded() || war.GetEmpireWarType() != EmpireWarType.统一 || IsUnificationWar(war))
                continue;
            Retag(war);
        }
    }

    private static void Retag(War war)
    {
        Kingdom attacker = war.getMainAttacker();
        if (attacker == null) return;
        bool nomad = attacker.GetRegime()?.type == EmpireCraft.Scripts.Regimes.RegimeType.YouMu;
        war.SetEmpireWarType(nomad ? EmpireWarType.游牧扩张 : EmpireWarType.帝国扩张);
    }

    // 天下里的别家(都城在这片里的独立国家、别的帝国)，按都城离统一者都城远近排
    private static List<Kingdom> Opponents(Kingdom unifier, Realm realm)
    {
        WorldTile home = unifier.capital?.getTile();
        // 已称臣的高原之国不打(见 PlateauTributary)
        return realm.members.Where(holder => holder != unifier && !Exempt(holder) && !PlateauTributary.Spared(unifier, holder))
            .OrderBy(holder => home == null || holder.capital?.getTile() == null ? float.MaxValue
                : Toolbox.SquaredDistTile(home, holder.capital.getTile()))
            .ToList();
    }

    // 望风归附：只剩一两座城、正与统一者交战、兵力被碾压、主力确已被打垮的，每年有几率举国归附，统一十年后几率加倍
    // (帝国不归附，要打)。有统一倾向的统一者据有过半，或大势已成且占到三成五(用户 2026-12-15 选，见 UnificationRules.Sweeping)：
    // 接壤的一两城小国，正规军不到它五分之一的，不交战也照这个几率归附(用户 2026-11-08 选"大势已去的小国归附")
    private static void Submissions(Kingdom unifier, Realm realm, float share, bool commanding)
    {
        if (!Rivals.TryGetValue(unifier.id, out List<Kingdom> rivals)) return;
        float ours = Army(unifier).strength;
        if (ours <= 0f) return;
        bool late = UnifyYears(unifier) >= LateYears;
        bool sweeping = UnificationRules.Sweeping(UnificationDrive.Of(unifier), share, commanding);
        float chance = UnificationRules.SubmitChance(late, realm.held[unifier],
            realm.members.Where(holder => holder != unifier).Select(holder => realm.held[holder]).DefaultIfEmpty(0).Max());
        foreach (Kingdom rival in rivals.ToList())
        {
            if (!Alive(rival) || Sovereign(rival) != rival || rival.IsEmpire() || (rival.cities?.Count ?? 0) > SubmitMaxCities) continue;
            bool atWar = unifier.isInWarWith(rival);
            if (!atWar && (!sweeping || !Borders(unifier, rival) ||
                           EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(rival))) continue;
            (float strength, float full) = Army(rival);
            if (strength > ours * CrushRatio) continue;
            if (atWar && (full <= 0f || strength > full * BrokenShare)) continue;
            if (UnityEngine.Random.value >= chance) continue;
            // 高原之国不战只称臣，不举国并入
            if (!atWar && PlateauTributary.SubmitsInstead(unifier, rival)) continue;
            if (!atWar)
                LogService.LogInfo($"[EmpireCraft][天下大势] {rival.GetKingdomName()} 见 {unifier.GetKingdomName()} 据有天下{share:P0}，不战而归附");
            Annex(unifier, rival, null, "unify_submit_history");
        }
    }

    // 收拾残局：受了这个天下天命的共主(帝国，不在统一战争里，不是周室一系)，每年 PacifyChance 的机会对天下里剩下的一家动手——
    // 接壤(法理相连且走得通，隔着走得通的无人区也算，见 Borders；或隔海相望)、都城在这片天下里、不是它的岁币之国、附庸，过得了开战闸门(停战、联姻、扶立……见 WarGate)、
    // 够得着(见 WarReach)的，离共主都城近的先：
    //   · 先索称臣纳贡：对方不是帝国、不是已在向它朝贡的、国力不到共主的 PacifyYieldShare，按国力悬殊有机会称臣(至多 PacifyYieldChance，
    //     见 TributaryRelations.Submit；共主没有朝贡制度的收不成，照样开战)；
    //   · 不从就兴师平定：养得起兵、不在死战、手上不到两场仗(见 WarSituation.TooBusyForWar，不论什么仗，比统一战争的 MaxWars 场还严)；
    //     目标照常由 WarGoalSystem 按强弱定(小国吞并，都城鞭长莫及、隔着天堑的改为迫其称臣，见 AdministrativeControlSystem.OutOfReach)。
    // 每年至多动一家。
    // 2026-11-07 群友"然后还是老问题，帝国不会主动出击统一天下"，用户定(以前共主打一两仗就不再出击：天下里的小国多半先称臣、
    // 朝贡国又"两头都不打"，平定之战还受代际侵占上限与过度扩张所限，打下来也只得迫其称臣)：
    //   · A「共主可以打朝贡国」：天下里自己的朝贡国可以兴师平定(只这一对不受"朝贡两头都不打"，别家、原版谋划、朝堂照旧不打，
    //     见 WarGate.Forbidden)，不再先索称臣；开战即罢朝贡，不留半截(见 TributaryRelations.Renounce)。
    //     称臣未满停战年限(3 年)的先不打——称臣如同停战，免得这个月索得称臣、下个月就兴师；都城鞭长莫及的也不打——
    //     打下来仍只是迫其称臣，年年白打(见 TributaryBlock)。统一战争中的统一者每月宣战本来就不看朝贡(见 Declare)，同样开战即罢朝贡；
    //   · B「平定之战算统一战争」：兴师平定记作统一战争(EmpireWarType.统一，见 IsUnificationWar)——不受代际侵占上限、
    //     不因过度扩张改迫其称臣(只有路程鞭长莫及的照旧改，见 WarGoalSystem.Ensure)，打下、和约割得的城记作统一所得，
    //     打到底(不受战争年限强制停战、欠饷不罢兵，见 RulerTraitSystem.IsFounderUnificationWar)；共主失了天命，年底改名帝国扩张(见 RetagStaleWars)；
    //   · C「动荡期按月挑」：共主据有天下五成到七成五(怀玺者六成，同天命动摇的占比口径)、本国文化有统一倾向的，不再每年掷骰，
    //     照统一战争的规矩每月挑一家(见 PacifyMonthly、Monthly)；其余照旧每年掷。
    private const float PacifyChance = 0.35f, PacifyYieldShare = 0.35f, PacifyYieldChance = 0.5f;
    // 称臣如同停战：自己的朝贡国称臣未满这么多年不打(同开战闸的停战年限，本模组把原版 minimum_years_between_wars 定为 3，
    // 见 EmpireCraftPlotsAddition)
    private const int TributaryTruceYears = 3;
    // 共主这一年收拾残局的天下：主核心 → 年度结算清点的那一片(B 认平定之战、C 每月挑目标都看它)
    private static readonly Dictionary<long, Realm> Pacifying = new();

    private static void Pacify(Realm realm)
    {
        if (realm.lead == null) return;
        Kingdom holder = realm.members.FirstOrDefault(member => TianxiaSystem.HoldsMandate(member, realm.lead));
        Empire empire = Pacifier(realm, holder);
        if (empire == null) return;
        // 不论这一年掷不掷中都记下：打着的平定之战才认得出是统一战争(B)
        Pacifying[realm.lead.id] = realm;
        // 动荡期按月挑(C)：这一年交给每月结算
        if (PacifyMonthly(holder, realm.lead)) return;
        if (UnityEngine.Random.value >= UnificationDrive.PacifyChance(holder, PacifyChance)) return;
        // 挑目标、开战排到年结后面几段，逐家挨着看(见 YearStep)：以前当场挑，大天下一回几毫秒到几十毫秒，都压在结算那一帧
        YearPacify.Enqueue(new PacifyJob(realm, holder, empire, monthly: false));
    }

    // 这一年掷中了、排着挑目标的共主(年结第四步逐家做，见 YearStep)
    private static readonly Queue<PacifyJob> YearPacify = new();

    // 一回收拾残局：按离都城远近排好的天下各家，挑到哪一家了
    private sealed class PacifyJob
    {
        public readonly Realm realm;
        public readonly Kingdom holder;
        public readonly Empire empire;
        public readonly bool monthly;
        public List<Kingdom> order;
        public int cursor;
        public string dynasty;
        public double ours;
        // 年结里挨家挑之前先分段量好共主的接壤(见 StepPacify)
        public IEnumerator<bool> warming;
        public bool warmed;

        public PacifyJob(Realm realm, Kingdom holder, Empire empire, bool monthly)
        {
            this.realm = realm;
            this.holder = holder;
            this.empire = empire;
            this.monthly = monthly;
        }
    }

    // 收拾残局的共主所在的帝国：受着这个天下的天命、自成一家的帝国，不在统一战争里，不是周室一系、不归古战争模组管；不够格为空
    private static Empire Pacifier(Realm realm, Kingdom holder)
    {
        if (!Alive(holder) || realm.lead.mandate_kingdom_id != holder.id || Sovereign(holder) != holder ||
            holder.GetOrCreate().unify_since >= 0d || Exempt(holder) || WesternRealm.NoHegemony(holder) ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(holder)) return null;
        Empire empire = holder.GetEmpire();
        return empire == null || empire.isRekt() || empire.IsArchived() ? null : empire;
    }

    // 动荡期按月挑(C)：共主据有天下五成(守得住天命)到受命的占比(七成五，怀玺者六成，同 TianxiaSystem 天命动摇的占比口径)，
    // 本国文化有统一倾向(见 UnificationDrive)。占比按天下窗口的口径现算(TianxiaSystem.Holdings)，年中打下几城就跟着变
    private static bool PacifyMonthly(Kingdom holder, EmpireCore lead)
    {
        if (UnificationDrive.Of(holder) <= 0f) return false;
        (Dictionary<Kingdom, int> held, int total) = TianxiaSystem.Holdings(lead);
        if (total <= 0 || !held.TryGetValue(holder, out int ours)) return false;
        float share = ours / (float)total;
        float claim = ImperialSealSystem.Holds(holder) ? TianxiaSystem.SealClaimShare : TianxiaSystem.ClaimShare;
        return share >= TianxiaSystem.KeepShare && share < claim;
    }

    // 动一家(每年掷中一次；动荡期每月一次)：挑得出的离都城最近的一家，先索称臣、不从就兴师；这一家开不了仗(开战那一下
    // 被别的规矩挡回来)不挡下一家；一家也没动成记诊断
    private static void PacifyOne(Realm realm, Kingdom holder, Empire empire, bool monthly)
    {
        var job = new PacifyJob(realm, holder, empire, monthly);
        while (StepPacify(job, sliced: false)) { }
    }

    // 挑一段，还要接着挑返回 true。按离都城远近挨家看，轮到才查够不够格(开战闸、走不走得到)，先后同以前一口气挑；
    // sliced 时一段做满时限就停、下一帧接着挑(年结里，见 YearStep)
    private static bool StepPacify(PacifyJob job, bool sliced)
    {
        Kingdom holder = job.holder;
        if (job.order == null)
        {
            // 手上已有两场仗(不论什么仗，统一、平定之战至多 MaxWars 场自然在内)、正在死战、打不起：这一回作罢
            if (WarSituation.TooBusyForWar(holder) || CorpsSystem.CannotFundWar(holder)) return false;
            WorldTile home = holder.capital?.getTile();
            job.dynasty = job.empire.GetEmpireName();
            job.ours = WarSituation.Power(holder);
            job.order = job.realm.members
                .OrderBy(member => home == null || member?.capital?.getTile() == null ? float.MaxValue
                    : Toolbox.SquaredDistTile(home, member.capital.getTile())).ToList();
        }
        // 隔了几帧接着挑：这期间失了天命、不再自成一家、手上的仗满了、打不起的，这一回作罢
        else if (Pacifier(job.realm, holder) != job.empire || WarSituation.TooBusyForWar(holder) || CorpsSystem.CannotFundWar(holder))
            return false;
        // 挨家问走不走得通(Borders)要共主的接壤表，大存档现量一次十几毫秒(12-22 实测)：年结里先分段量好
        if (sliced && !job.warmed)
        {
            if (job.warming == null && !FreshNeighbours(holder, out _))
                job.warming = MeasureNeighbours(holder, sliced: true).GetEnumerator();
            if (job.warming != null)
            {
                using (FrameProfiler.Measure("天下大势·接壤表"))
                    if (job.warming.MoveNext()) return true;
                job.warming = null;
            }
            job.warmed = true;
        }
        while (job.cursor < job.order.Count)
        {
            Kingdom member = job.order[job.cursor++];
            if (PacifyCandidate(job, member) && PacifyMove(job, member)) return false;
            if (sliced && YearlySlices.StepDue()) return true;
        }
        DiagnosePacify(job.realm, holder, job.empire, job.dynasty);
        return false;
    }

    // 天下里这一家打得打不得(开战闸、走不走得到、朝贡国暂不打的)
    private static bool PacifyCandidate(PacifyJob job, Kingdom member)
    {
        Kingdom holder = job.holder;
        return member != holder && Alive(member) && Sovereign(member) == member && !Exempt(member) &&
               !holder.isInWarWith(member) && Borders(holder, member) &&
               !EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(member) &&
               WarGate.CanDeclare(holder, member, ownTributary: true) && WarReach.Reachable(holder, member) &&
               TributaryBlock(holder, member, job.empire) == null;
    }

    // 对这一家动手：索称臣或兴师。动成了(称臣，或集结开战)返回 true；开不了仗(开战那一下被别的规矩挡回来)不挡下一家
    private static bool PacifyMove(PacifyJob job, Kingdom target)
    {
        Realm realm = job.realm;
        Kingdom holder = job.holder;
        Empire empire = job.empire;
        string dynasty = job.dynasty;
        string mode = job.monthly ? "，动荡期按月" : "";
        string name = target.GetKingdomName();
        double theirs = WarSituation.Power(target);
        float ratio = job.ours > 0d ? (float)(theirs / job.ours) : 1f;
        // 已在向共主朝贡的不再索称臣，直接兴师(A)
        bool tributary = target.GetTakenAllianceEmpire() == empire;
        if (!tributary && !target.IsEmpire() && ratio < PacifyYieldShare &&
            UnityEngine.Random.value < PacifyYieldChance * (1f - ratio / PacifyYieldShare) &&
            TributaryRelations.Submit(holder, target))
        {
            LogService.LogInfo($"[EmpireCraft][天下大势] {realm.line}：{name} 慑于共主 {dynasty}(国力 {ratio:P0}{mode})，称臣纳贡");
            Record(holder, "unify_pacify_tribute_history", name, dynasty);
            return true;
        }
        // 先集结再开战(见 WarMuster)：下面的善后留到真开战那一刻
        void Begun(War war)
        {
            // 平定之战算统一战争(B)：不受代际侵占上限、不因过度扩张改称臣，打下的城记作统一所得
            war.SetEmpireWarType(EmpireWarType.统一);
            if (target.GetTakenAllianceEmpire() == empire)
            {
                TributaryRelations.Renounce(target, empire);
                LogService.LogInfo($"[EmpireCraft][天下大势] {realm.line}：共主 {dynasty} 罢朝贡国 {name} 的朝贡，兴师平定(国力 {ratio:P0}{mode})");
                Record(holder, "unify_pacify_tributary_history", dynasty, name);
                return;
            }
            LogService.LogInfo($"[EmpireCraft][天下大势] {realm.line}：共主 {dynasty} 兴师平定 {name}(国力 {ratio:P0}{mode})");
            Record(holder, "unify_pacify_war_history", dynasty, name);
        }
        return WarMuster.Declare(holder, target, EmpireWarType.统一, after: Begun, gate: WarMuster.Gate.OwnTributary);
    }

    // 共主自己的朝贡国暂且不打的缘由(A)：称臣未满停战年限(称臣如同停战)；都城鞭长莫及(打下来仍只是迫其称臣)。
    // 不是它的朝贡国、或可以打的为空
    private static string TributaryBlock(Kingdom holder, Kingdom member, Empire empire)
    {
        if (member.GetTakenAllianceEmpire() != empire) return null;
        if (PlateauTributary.Spared(holder, member)) return "朝贡国(高原受封之国，不打)";
        double since = member.GetOrCreate().last_taken_alliance_timestamp;
        if (since >= 0d && World.world.getCurWorldTime() >= since && Date.getYearsSince(since) < TributaryTruceYears)
            return $"朝贡国(称臣未满{TributaryTruceYears}年)";
        return AdministrativeControlSystem.OutOfReach(holder, member.capital) ? "朝贡国(都城鞭长莫及，打下也只称臣)" : null;
    }

    // 诊断(2026-11-07 群友"帝国不会主动出击统一天下")：共主这一回该收拾残局(每年掷中，或动荡期每月)，天下里却一家也没动成(也没在打)——各家卡在哪。
    // 自己的朝贡国不再一律算"开战闸不打"(A)，只记称臣未满三年、都城鞭长莫及的。卡点变了才记，没变的 ContestLogYears 年一行(同问鼎诊断)；只记日志
    private static void DiagnosePacify(Realm realm, Kingdom holder, Empire empire, string dynasty)
    {
        var parts = new List<string>();
        int rest = 0;
        foreach (Kingdom member in realm.members)
        {
            if (member == holder || !Alive(member) || Sovereign(member) != member || Exempt(member)) continue;
            // 正与天下里的一家交战(平定之战还在打)：不算无从下手
            if (holder.isInWarWith(member)) return;
            string why = !Borders(holder, member) ? "不接壤或走不通"
                : TributaryBlock(holder, member, empire) is string tributary ? tributary
                : !WarGate.CanDeclare(holder, member, ownTributary: true) ? "开战闸(停战、姻亲、盟约、国力不足两倍……)"
                : !WarReach.Reachable(holder, member) ? "够不着"
                : "宣战被拦";
            if (parts.Count < ContestLogTop) parts.Add($"{member.GetKingdomName()} {why}");
            else rest++;
        }
        if (parts.Count == 0) return;
        string key = $"{realm.line}#pacify";
        string sign = string.Join(",", parts);
        double now = World.world.getCurWorldTime();
        if (ContestLogged.TryGetValue(key, out var last) && last.sign == sign && now >= last.at && Date.getYearsSince(last.at) < ContestLogYears)
            return;
        ContestLogged[key] = (sign, now);
        LogService.LogInfo($"[EmpireCraft][天下诊断] {realm.line} 共主 {dynasty} 收拾残局无从下手：{string.Join("；", parts)}" +
                           (rest > 0 ? $"(另 {rest} 家)" : ""));
    }

    // 一家的正规军(帝国连同各成员国)：现有兵力与满编；没有军团制时按士兵与历来最多的士兵
    private static (float strength, float full) Army(Kingdom sovereign)
    {
        IEnumerable<Kingdom> members = sovereign.GetEmpire()?.kingdoms_list?.Where(Alive) ?? new[] { sovereign };
        if (CorpsSystem.Enabled)
        {
            var regular = members.SelectMany(member => CorpsSystem.Of(member)).Where(corps => !corps.militia && corps.order_id < 0).ToList();
            return (regular.Sum(corps => Mathf.Max(0f, corps.strength)), regular.Sum(corps => Mathf.Max(0f, corps.full)));
        }
        return (members.Sum(member => member.countTotalWarriors()), members.Sum(member => member.GetOrCreate().peak_warriors));
    }

    // 帝国换了中央(中央灭亡或丢光城池改立别国、继承人带着封国入继……)：统一战争与统一后的开国气象记在旧中央上，
    // 跟着挪到新中央。以前留在旧中央，新中央不算统一者，年底被当成"天下散了"无声清掉
    private static void CarryOver()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            var data = kingdom.GetOrCreate();
            if (data.unify_since < 0d && data.unified_at < 0d) continue;
            Kingdom sovereign = Sovereign(kingdom);
            if (!Alive(sovereign) || sovereign == kingdom) continue;
            Empire empire = kingdom.GetEmpire();
            if (empire == null || empire.isRekt() || empire != sovereign.GetEmpire() || empire.CoreKingdom != sovereign) continue;
            var target = sovereign.GetOrCreate();
            if (data.unify_since >= 0d && target.unify_since < 0d)
            {
                target.unify_since = data.unify_since;
                target.unify_realm = data.unify_realm;
                target.unify_mark = data.unify_mark;
                target.unify_mark_at = data.unify_mark_at;
                target.unify_repeat = data.unify_repeat;
                if (Rivals.TryGetValue(kingdom.id, out List<Kingdom> rivals)) Rivals[sovereign.id] = rivals;
                if (Shares.TryGetValue(kingdom.id, out float share)) Shares[sovereign.id] = share;
                LogService.LogInfo($"[EmpireCraft][天下大势] {empire.GetEmpireName()} 改立中央 {sovereign.GetKingdomName()}，" +
                                   $"统一战争接着打(第{UnifyYears(sovereign)}年)");
            }
            else if (data.unify_since < 0d && data.unified_at >= 0d && target.unify_since < 0d && target.unified_at < 0d)
            {
                target.unified_at = data.unified_at;
                target.unified_realm = data.unified_realm;
                target.unify_repeat = data.unify_repeat;
            }
            data.unify_since = -1d;
            data.unified_at = -1d;
            Rivals.Remove(kingdom.id);
            Shares.Remove(kingdom.id);
        }
    }

    // 月结还没做的几段：一家统一者一段，一个等着收拾残局的天下一段
    private static readonly Queue<Action> MonthQueue = new();
    private static bool _monthBegun;

    private static bool MonthStep()
    {
        if (!_monthBegun)
        {
            _monthBegun = true;
            MonthQueue.Clear();
            _warming = null;
            using (FrameProfiler.Measure("天下大势·月初清理")) MonthBegin();
        }
        else if (_warming != null)
        {
            try
            {
                using (FrameProfiler.Measure("天下大势·接壤表"))
                    if (!_warming.MoveNext()) _warming = null;
            }
            catch (Exception exception)
            {
                _warming = null;
                LogService.LogWarning($"[EmpireCraft][天下大势] 量接壤失败: {exception.Message}");
            }
        }
        else if (MonthQueue.Count > 0)
        {
            Action next = MonthQueue.Dequeue();
            try
            {
                next();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][天下大势] 月结失败: {exception.Message}");
            }
        }
        if (_warming != null || MonthQueue.Count > 0) return true;
        _monthBegun = false;
        return false;
    }

    private static void MonthBegin()
    {
        CarryOver();
        FrontCollapse.Prune();
        // 游牧雄主还在不在位(见文件头游牧难一统)
        WatchHeroes();
        foreach (Kingdom unifier in World.world.kingdoms.list.Where(Campaigning).ToList())
        {
            MonthQueue.Enqueue(() => WarmNeighbours(unifier));
            MonthQueue.Enqueue(() => MonthUnifier(unifier));
        }
        // 区域霸主各自开兼并之战(见 UnificationSystem.Hegemony)
        foreach (Kingdom hegemon in World.world.kingdoms.list.Where(Swaying).ToList())
            MonthQueue.Enqueue(() =>
            {
                using var measure = FrameProfiler.Measure("天下大势·霸主开战");
                MonthHegemon(hegemon);
            });
        // 动荡期有统一倾向的共主按月收拾残局(用户 2026-11-07 选 C「动荡期按月挑」，见 PacifyMonthly)：天下按年度结算记下的那一片
        foreach (Realm realm in Pacifying.Values.ToList())
            MonthQueue.Enqueue(() =>
            {
                using var measure = FrameProfiler.Measure("天下大势·月度收拾残局");
                Kingdom holder = TianxiaSystem.Holder(realm.lead);
                Empire empire = Pacifier(realm, holder);
                if (empire != null && PacifyMonthly(holder, realm.lead)) PacifyOne(realm, holder, empire, monthly: true);
            });
    }

    private static bool Campaigning(Kingdom kingdom) =>
        Alive(kingdom) && kingdom.GetOrCreate().unify_since >= 0d && Sovereign(kingdom) == kingdom;

    private static void MonthUnifier(Kingdom unifier)
    {
        // 排着队的几帧里可能已经亡了、中辍了
        if (!Campaigning(unifier) || HeroLost(unifier)) return;
        // 正规军打垮、又丢了都城或三分之一的城：兵败如山倒(见 FrontCollapse)
        using (FrameProfiler.Measure("天下大势·兵败核对"))
            foreach (War war in unifier.getWars().ToList())
            {
                if (war?.data == null || war.hasEnded() || !IsUnificationWar(war)) continue;
                Kingdom attacker = Sovereign(war.getMainAttacker());
                Kingdom foe = attacker == unifier ? Sovereign(war.getMainDefender()) : attacker;
                if (!Alive(foe) || foe == unifier) continue;
                FrontCollapse.Check(unifier, foe, war);
            }
        EndIdleWars(unifier);
        using (FrameProfiler.Measure("天下大势·统一开战")) Declare(unifier);
    }

    // 没有战线的统一战争(战争 → 上次有战线的时间)：对方只剩够不着的城、借的道断了。两边军队碰不上，判和的规矩(见 WarReach)又只看
    // 直线远近、当它够得着，一挂几十年。读档后从头数
    private static readonly Dictionary<long, double> FrontSeen = new();
    // 这样罢兵的，几年内不再伐(统一者, 对方)
    private static readonly Dictionary<(long, long), double> ShunnedAt = new();

    private static int IdleMonths(War war)
    {
        double now = World.world.getCurWorldTime();
        Kingdom attacker = war.getMainAttacker(), defender = war.getMainDefender();
        if (!CorpsSystem.Enabled || FrontSystem.HasFront(attacker, defender) ||
            !FrontSeen.TryGetValue(war.data.id, out double at) || now < at)
        {
            FrontSeen[war.data.id] = now;
            return 0;
        }
        return Date.getMonthsSince(at);
    }

    // 各场统一战争里对方最少时剩几座城、是哪年哪月的事(战争 id → )：再少一座才算有进展。读档后从头数
    private static readonly Dictionary<long, (int cities, double at)> LowWater = new();

    private static int StallMonths(Kingdom unifier, War war)
    {
        double now = World.world.getCurWorldTime();
        int cities = WarSituation.SideCities(war.isAttacker(unifier) ? war.getMainDefender() : war.getMainAttacker());
        if (!LowWater.TryGetValue(war.data.id, out var low) || now < low.at || cities < low.cities)
        {
            LowWater[war.data.id] = (cities, now);
            return 0;
        }
        return Date.getMonthsSince(low.at);
    }

    private static bool Shunned(Kingdom unifier, Kingdom rival) =>
        ShunnedAt.TryGetValue((unifier.id, rival.id), out double at) && World.world.getCurWorldTime() >= at &&
        Date.getYearsSince(at) < UnificationRules.ShunYears;

    private static void EndIdleWars(Kingdom unifier)
    {
        foreach (War war in unifier.getWars().ToList())
        {
            if (war?.data == null || war.hasEnded() || !IsUnificationWar(war)) continue;
            int idle = IdleMonths(war), stalled = StallMonths(unifier, war);
            if (!UnificationRules.Hopeless(idle, stalled)) continue;
            Kingdom foe = war.isAttacker(unifier) ? war.getMainDefender() : war.getMainAttacker();
            World.world.wars.endWar(war, WarWinner.Peace);
            if (!war.hasEnded()) continue;
            FrontSeen.Remove(war.data?.id ?? -1L);
            LowWater.Remove(war.data?.id ?? -1L);
            if (foe != null) ShunnedAt[(unifier.id, Sovereign(foe)?.id ?? foe.id)] = World.world.getCurWorldTime();
            LogService.LogInfo($"[EmpireCraft][天下大势] {unifier.GetKingdomName()} 与 {foe?.GetKingdomName()} {(idle >= UnificationRules.IdleEndMonths ? $"连着{idle}个月没有战线" : $"打了{stalled}个月没再下一城")}，罢兵");
        }
    }

    // 正跟几家劲敌打着，合计几城(不论什么仗、谁先动的手；见 UnificationRules.TwoFronts)
    // ownOnly：只算自己开的仗
    private static int EngagedCities(Kingdom unifier, int ours, bool ownOnly = false)
    {
        int cities = 0;
        var counted = new HashSet<Kingdom>();
        foreach (War war in unifier.getWars())
        {
            if (war?.data == null || war.hasEnded() || ownOnly && !war.isAttacker(unifier)) continue;
            Kingdom foe = Sovereign(war.isAttacker(unifier) ? war.getMainDefender() : war.getMainAttacker());
            if (!Alive(foe) || foe == unifier || !UnificationRules.MajorFoe(ours, WarSituation.SideCities(foe))) continue;
            if (UnificationRules.HoldsSlot(IdleMonths(war), StallMonths(unifier, war)) && counted.Add(foe)) cities += WarSituation.SideCities(foe);
        }
        return cities;
    }

    // 开战：手上的统一战争不到两场(有统一倾向的随占地加场，见 MaxWarsOf)、养得起兵，就挑接壤(或隔海相望)的一家开战(目标吞并；两面作战吃不消的不挑，见 UnificationRules.TwoFronts)，
    // 每月至多一场；不隔着别国远征。战争名按目标起(某某灭某国之战)，"统一天下"只作标签(见 WarCatalog)。
    // 不看停战、朝贡：天下里自己的朝贡国本来就打(用户 2026-11-07 选「共主可以打朝贡国」时核对过，同共主平定)，开战即罢朝贡、不留半截
    private static void Declare(Kingdom unifier)
    {
        if (!Rivals.TryGetValue(unifier.id, out List<Kingdom> rivals) || rivals.Count == 0)
        {
            CountIdle(unifier, "无对手");
            return;
        }
        List<War> ongoing = unifier.getWars().Where(IsUnificationWar).ToList();
        Ongoing[unifier.id] = ongoing;
        // 没有战线、久攻不下的不占场数(见 EndIdleWars)
        int wars = ongoing.Count(war => UnificationRules.HoldsSlot(IdleMonths(war), StallMonths(unifier, war)));
        string held = wars >= MaxWarsOf(unifier) ? "场数满"
            : CorpsSystem.Unpaid(unifier) ? "欠饷"
            : CorpsSystem.CannotFundWar(unifier) && !UnifyMerit.Pressed(unifier) ? "国库空"
            : WarGoalSystem.FightingForSurvival(unifier, seriousOnly: true) ? "死战"
            : WarMuster.Mustering(unifier) ? "集结中" : null;
        if (held != null)
        {
            CountIdle(unifier, held);
            return;
        }
        // 共事本部落联盟的部落不打(见 TribalFissionService.Bound)
        List<Kingdom> open = rivals.Where(rival => Alive(rival) && Sovereign(rival) == rival && !unifier.isInWarWith(rival) && !Shunned(unifier, rival) &&
                                                   !TribalFissionService.Bound(unifier, rival)).ToList();
        int ours = WarSituation.SideCities(unifier), engaged = EngagedCities(unifier, ours);
        bool waits = open.RemoveAll(rival => UnificationRules.TwoFronts(ours, engaged, WarSituation.SideCities(rival))) > 0;
        // 一家开不了仗(开战那一下被别的规矩挡回来)就试下一家，不每月卡在同一家上
        Empire own = unifier.GetEmpire();
        foreach (Kingdom target in open.Where(rival => Borders(unifier, rival)))
        {
            // 先集结再开战(见 WarMuster)：下面的善后留到真开战那一刻
            void Begun(War war)
            {
                war.SetEmpireWarType(EmpireWarType.统一);
                WarGoalSystem.Preset(war, CasteSystem.Spare(unifier, target, WarGoal.吞并));
                if (own != null && target.GetTakenAllianceEmpire() == own) TributaryRelations.Renounce(target, own);
            }
            if (!WarMuster.Declare(unifier, target, EmpireWarType.统一, CasteSystem.Spare(unifier, target, WarGoal.吞并), after: Begun, gate: WarMuster.Gate.Law)) continue;
            CountIdle(unifier, "定策");
            return;
        }
        CountIdle(unifier, open.Any(rival => Borders(unifier, rival)) ? "宣战被拦" : waits ? "先打一家" : "没有接壤的");
    }

    // 诊断：统一者这一年各月开战卡在哪(几个月)，跟着年度那一行记出来(见 Diagnose)
    private static readonly Dictionary<long, Dictionary<string, int>> Idle = new();
    // 上次月结时手上的统一战争(年结先清对手表，到写日志时已认不出哪几场是)
    private static readonly Dictionary<long, List<War>> Ongoing = new();

    private static void CountIdle(Kingdom unifier, string why)
    {
        if (!Idle.TryGetValue(unifier.id, out Dictionary<string, int> months)) Idle[unifier.id] = months = new Dictionary<string, int>();
        months.TryGetValue(why, out int count);
        months[why] = count + 1;
    }

    private static string IdleText(Kingdom unifier)
    {
        if (!Idle.TryGetValue(unifier.id, out Dictionary<string, int> months)) return "";
        Idle.Remove(unifier.id);
        // 手上这几场打了几年、对方还剩几城：一场僵住的仗会一直占着场数
        string wars = !Ongoing.TryGetValue(unifier.id, out List<War> ongoing) ? "" : string.Join(" ", ongoing.Where(war => war?.data != null && !war.hasEnded()).Select(war =>
        {
            Kingdom foe = Sovereign(war.isAttacker(unifier) ? war.getMainDefender() : war.getMainAttacker());
            return $"{(war.isAttacker(unifier) ? "伐" : "御")}{foe?.GetKingdomName()}{WarSituation.WarYears(war):0}年/{WarSituation.SideCities(foe)}城";
        }));
        return $"(各月开战：{string.Join(" ", months.OrderByDescending(pair => pair.Value).Select(pair => $"{pair.Key}{pair.Value}"))}；{wars})";
    }

    // 举国并入统一者：结束两家的战争，对方(帝国连同各成员国)所有的城逐帧移交
    private static void Annex(Kingdom unifier, Kingdom foe, War war, string historyKey)
    {
        string name = foe.GetKingdomName();
        foreach (War between in foe.getWars().ToList())
        {
            if (between?.data == null || between.hasEnded()) continue;
            bool against = between.isAttacker(unifier) && between.isDefender(foe) || between.isAttacker(foe) && between.isDefender(unifier);
            if (!against) continue;
            World.world.wars.endWar(between, between.isAttacker(unifier) ? WarWinner.Attackers : WarWinner.Defenders);
        }
        // 部落之间不吞并：赔款，施行了部落联合的纳为共事部落(见 TribalWarSystem)
        if (TribalFissionService.IsTribal(foe) && TribalFissionService.IsTribal(unifier))
        {
            TribalWarSystem.Concede(foe, unifier);
            return;
        }
        IEnumerable<Kingdom> members = foe.GetEmpire()?.kingdoms_list?.Where(Alive).ToList() ?? (IEnumerable<Kingdom>)new[] { foe };
        int cities = members.Sum(member => WarGoalSystem.QueueAnnex(member, unifier));
        if (cities > 0) Record(unifier, historyKey, name, unifier.GetKingdomName());
    }

    // 每年一行诊断(看周期律对不对)：各天下的阶段、前三家占比、统一者第几年；各王朝的年岁、积弊、弊病、正统、开国气象
    private static void Diagnose(List<Realm> realms)
    {
        foreach (Realm realm in realms.OrderByDescending(realm => realm.total).Take(4))
        {
            var top = realm.held.OrderByDescending(pair => pair.Value).Take(3)
                .Select(pair => $"{pair.Key.GetKingdomName()} {pair.Value / (float)realm.total:P0}");
            Kingdom unifier = realm.members.FirstOrDefault(realm.UnifiedBy);
            string phase = unifier != null ? $"统一战争 {unifier.GetKingdomName()} 第{UnifyYears(unifier)}年{IdleText(unifier)}"
                : realm.members.Any(holder => holder.GetOrCreate().unify_since < 0d && realm.IsHome(holder) && InGrace(holder)) ? "治世(开国气象)" : "乱世/常态";
            LogService.LogInfo($"[EmpireCraft][天下大势] {realm.line} {realm.total}城 {realm.members.Count}家(另有外家{realm.held.Count - realm.members.Count})：{phase}；{string.Join("、", top)}");
        }
        var dynasties = World.world.kingdoms.list.Select(kingdom => kingdom?.GetEmpire()).Where(empire => empire != null &&
                !empire.isRekt() && !empire.IsArchived() && empire.data != null).Distinct()
            .Select(empire => $"{empire.GetEmpireName()} {DynasticCycleSystem.GetAge(empire)}年 积弊{DynasticCycleSystem.GetPressure(empire):0} " +
                              $"弊病{MaladySystem.Average(empire):0} 正统{empire.Legitimacy}{(empire.InFoundingGrace ? " 开国气象" : "")}")
            .ToList();
        if (dynasties.Count > 0) LogService.LogInfo($"[EmpireCraft][王朝周期] {string.Join("；", dynasties)}");
    }

    private static void Record(Kingdom kingdom, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        Empire empire = kingdom.GetEmpire();
        if (empire != null && !empire.isRekt()) EventRecorder.Record(empire, text, null, kingdom);
        else EventRecorder.Record(kingdom, text);
        TranslateHelper.LogEventMessage(text, kingdom);
    }

    #endregion
}
