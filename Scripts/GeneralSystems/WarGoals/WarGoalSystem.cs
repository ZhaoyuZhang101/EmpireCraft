using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 开战目标(战后分配的一部分，参照钢铁雄心：战时占领与最终归属分开)：国战开打时按形势定一个目标，议和时按目标结算——
//   · 吞并：攻方兵力两倍以上、与对方接壤、对方是小国(西欧封建只认三城以内，周制不吞并)；
//   · 割地(局部入侵)：接壤、兵力相当；
//   · 赔款：不接壤(跨海)或攻方兵力不如对方；
//   · 劫掠：原有的劫掠战争(洗劫第一座城即收兵，见 CityPatch)；
//   · 收复：对方手里有我方法理的城(宣称口径见 ClaimsTitle)，且接壤——优先于其他目标；
//   · 迫使附庸：攻方兵力两倍以上(周制一倍半)、对方不是帝国、吞不下；
//   · 改宗：圣战且两边宗教不同——对方连同各城改奉攻方的宗教；
//   · 通商：跨海打不下城、兵力够、两边都有港口，对方锁国或攻方兵力两倍以上——对方被迫开港，与攻方通商二十年(锁国也开)；
//   · 扶立：兵力一倍半以上、对方不是帝国，攻方对那国王位有血亲宣称或对方君主年幼——从对方宗室里另立一位成年人为君，
//     二十年内两国互不开战。(用户 2026-10-19 选"改宗、开港通商、扶立君主")
// 战争窗口里点"战争目标"一行可以轮换目标(劫掠除外)。
// 议和时按这场仗里双方各丢了多少城(含被对方占了一半以上地块的城)判胜负，相差不到一城就是白和——不赔不割：
//   攻方胜：赔款 → 对方赔款；割地 → 被攻方占了一半以上的城割给占领者；吞并 → 同割地，对方丢了一半城或都城时余下的城一并吞并；
//           收复 → 我方法理的城中占了一半以上的归还占领者，占了法理城的一半以上时全部归还；迫使附庸 → 对方成为攻方的附庸；
//   守方胜：攻方赔款(劫掠的不赔，打退就是)。
// 以前不论怎么收场都按"有胜负"处理，议和(原版最常见的结局)也让攻方赔款，几乎每场仗打完都赔款。
// 叛乱、独立、索取法理、去帝号这类有自己结局的战争不在此列，照旧各按各的规则。
public static class WarGoalSystem
{
    // 吞并：攻方兵力至少是对方几倍、对方城数不超过多少(或不超过攻方一半)
    internal const float AnnexStrength = 2f;
    internal const int AnnexSmallCities = 3;
    // 割地：攻方兵力至少是对方几成
    internal const float ConquestStrength = 0.8f;
    // 迫使附庸：攻方兵力至少是对方几倍。一倍半 → 两倍(用户 2026-10-21 选"封建能吞小国")：迫使附庸是死战目标(见 Excessive)，
    // 以前行分封的攻方兵力一倍半就定迫使附庸，本该只求割地的仗反把对方逼得困兽犹斗；一倍半到两倍之间改求割地
    private const float VassalStrength = 2f;
    // 扶立君主：攻方兵力至少是对方几倍(仍是一倍半，不随迫使附庸提到两倍——用户只定了迫使附庸的门槛)
    private const float InstallStrength = 1.5f;
    // 周制(华夏分封)的迫使附庸照旧一倍半：周室与诸侯有自己的兼并规则(见 ZhouEraSystem)，用户这次只放开西欧封建
    private const float ZhouVassalStrength = 1.5f;
    // 战争窗口里轮换的顺序(劫掠不参与)
    private static readonly WarGoal[] Cycle =
        { WarGoal.吞并, WarGoal.割地, WarGoal.收复, WarGoal.迫使附庸, WarGoal.保护国, WarGoal.租借, WarGoal.扶立, WarGoal.改宗, WarGoal.通商, WarGoal.赔款 };

    // 战争窗口上可供玩家点名的目标(同 Cycle，界面只读)
    public static IReadOnlyList<WarGoal> PlayerGoals => Cycle;
    // 扶立君主之后两国互不开战的年数
    private const int InstalledYears = 20;
    // 占了一座城一半以上的地块才算到手
    private const float HeldShare = 0.5f;
    // 每帧最多易主几座城(易主有原版开销)
    private const int CessionsPerFrame = 3;

    private static readonly HashSet<EmpireWarType> OwnEnding = new()
    {
        EmpireWarType.游牧扩张, EmpireWarType.迫使朝贡, EmpireWarType.藩王索取皇位, EmpireWarType.派系叛乱,
        EmpireWarType.地方叛乱, EmpireWarType.民族叛乱, EmpireWarType.宗教叛乱, EmpireWarType.地方独立,
        EmpireWarType.附庸独立, EmpireWarType.清君侧, EmpireWarType.索取法理, EmpireWarType.去帝号,
        EmpireWarType.帝国正统, EmpireWarType.不奉诏, EmpireWarType.获取帝国, EmpireWarType.征伐不服,
        EmpireWarType.私战, EmpireWarType.对立国王, EmpireWarType.草场之争, EmpireWarType.逼冕,
        EmpireWarType.王位之争, EmpireWarType.贵族起兵, EmpireWarType.市镇自立
    };

    private static readonly List<(long city, long to)> PendingCessions = new();
    // 和约割的城还在逐帧交割
    internal static bool Ceding => PendingCessions.Count > 0 || Pledges.Count > 0;
    // 认准原主的移交(开关迎降、请和割边城)：轮到时城已不归 from、成了都城、war(>= 0 才看)已经打完的作废
    private static readonly List<(long city, long from, long to, long war, Action done)> Pledges = new();
    private static readonly List<(long lord, long subject)> PendingVassals = new();
    // 统一战争(含共主平定之战)议和割让、吞并的城：易主时记作统一所得(不计代际侵占，见 AdministrativeControlSystem.GenerationConquests)。
    // 和约结算时仗还没结束，城却排在之后几帧才易主，那时已认不出是统一战争——以前只有战时攻下的城算统一所得(2026-11-07 用户选 B)
    private static readonly HashSet<long> UnificationCessions = new();

    public static void ResetWorldState()
    {
        PendingCessions.Clear();
        Pledges.Clear();
        PendingVassals.Clear();
        UnificationCessions.Clear();
        WarObjective.ResetWorldState();
        PeaceTable.ResetWorldState();
    }

    // 议和台管不管这场仗：有开战目标的国战(劫掠、叛乱、各有结局的仗不在此列，见 PeaceTable)
    internal static bool UsesPeaceTable(War war) => Applies(war) && war.GetEmpireWarType() != EmpireWarType.劫掠;

    private static bool Applies(War war) =>
        war?.data != null && war.getAsset() != WarTypeLibrary.rebellion && !OwnEnding.Contains(war.GetEmpireWarType());

    public static WarGoal Get(War war)
    {
        if (war?.data == null) return WarGoal.None;
        if (war.GetEmpireWarType() == EmpireWarType.劫掠) return WarGoal.劫掠;
        return Applies(war) ? war.GetOrCreate().war_goal : WarGoal.None;
    }

    // 别的系统开战时直接定了目标(天下统一、雄主统一、圣战、帝国禁令)：照样落到具体目标上、起名、记宣战
    // aim：点名的目标城；pick：夺城、争法理没点名时自动挑城(剧本没写城的仗不挑，要打到后面的事件，见 DiplomacyActions)
    public static void Preset(War war, WarGoal goal, City aim = null, bool pick = true)
    {
        if (war?.data == null) return;
        var data = war.GetOrCreate();
        data.war_goal = goal;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return;
        data.war_goal_capital_id = defender.capital?.data != null ? defender.capital.id : -1L;
        WarObjective.Refine(war, attacker, defender, WarSituation.StrengthRatio(defender, attacker), substitute: false, aim, pick);
        WarCatalog.ApplyName(war);
        WarChronicle.Declared(war);
    }

    // 判定战争目标(从 Ensure 抽出来，Review 每年重算时复用同一套算式)
    private static WarGoal Decide(War war, Kingdom attacker, Kingdom defender, float strength)
    {
        // 革命战争：攻下都城即胜，败国改建共和、附从战胜国(见 RevolutionExportSystem.ResolveWar)
        if (war.GetEmpireWarType() == EmpireWarType.革命战争) return WarGoal.迫使附庸;
        WarGoal goal;
        int theirs = WarSituation.SideCities(defender), ours = WarSituation.SideCities(attacker);
        // 只隔着无人区的也算接壤(走得通才开得了这一仗，见 WarReach)，不走跨海那套；
        // 同一块陆地上相距不远、陆路走得过去的(宣战闸的陆上一条，通达层算好后按陆路成本，见 WarReach.LandNearby)也按陆战定目标
        bool borders = attacker.IsNeighbourWith(defender) || WarReach.AcrossWild(attacker, defender) ||
                       WarReach.LandNearby(attacker, defender);
        RegimeType? regime = attacker.GetRegime()?.type;
        bool feudal = regime == RegimeType.Feudalism || regime == RegimeType.ZhouFeudalism;
        bool small = theirs <= AnnexSmallCities || theirs * 2 <= ours;
        // 西欧封建以前永不选吞并，打赢了只得附庸，核心永远只有几座城(用户 2026-10-21 选"封建能吞小国")：
        // 兵力两倍以上、对方三城以内的也吞并。别的政体的"小国"还含不到攻方一半大的；封建不含，城多的照旧收作附庸。
        // 周制照旧不吞并、一倍半就迫使附庸(只放开西欧)
        bool zhou = regime == RegimeType.ZhouFeudalism;
        bool annexable = zhou ? false : feudal ? theirs <= AnnexSmallCities : small;
        float vassalAt = zhou ? ZhouVassalStrength : VassalStrength;
        // 西方之国(统一战争以外)：只取宣称之地——法理宣称收那一块法理，血亲宣称打继承之战，异教割边城，别的只求赔款；
        // 不整国吞并、不逼为附庸(用户 2026-12-10 选"要宣称、只取宣称地"，见 WesternRealm)
        // 雄主不在此限(见 WesternRealm.ConquerorGoal)
        if (WesternRealm.Applies(attacker) && !UnificationSystem.IsUnificationWar(war))
        {
            WarGoal western = WesternRealm.Conqueror(attacker) ? WesternRealm.ConquerorGoal(attacker, defender, strength) : WesternRealm.GoalFor(attacker, defender, strength, WesternRealm.Takeable(attacker, defender.cities).Count > 0);
            if (war.GetEmpireWarType() == EmpireWarType.神圣 && Convertible(attacker, defender)) western = WarGoal.改宗;
            return western;
        }
        // 战国诸侯互伐：兵力够就以兼并(对方小)或割地为务，不再只求赔款
        if (borders && ZhouEraSystem.WarringRivals(attacker, defender) && Claimed(attacker, defender.cities).Count == 0)
            goal = strength >= ConquestStrength ? small ? WarGoal.吞并 : WarGoal.割地 : WarGoal.赔款;
        // 迫使附庸与吞并的兵力门槛现在都是两倍(以前行分封的一倍半就迫使附庸；周制照旧一倍半)：吞不下的、不是帝国的，迫其为附庸
        else goal = !borders ? OverseasGoal(attacker, defender, strength, small)
            : ClaimGoal(attacker, defender, strength >= AnnexStrength && annexable, theirs) is var claim && claim != WarGoal.None ? claim
            : strength >= AnnexStrength && annexable ? WarGoal.吞并
            : strength >= vassalAt && !defender.IsEmpire() ? WarGoal.迫使附庸
            : strength >= ConquestStrength ? WarGoal.割地
            : WarGoal.赔款;
        // 种姓文明里同等的王族打赢了不并其国：留其社稷，令其归附或割地(见 CasteSystem.Spare)
        goal = CasteSystem.Spare(attacker, defender, goal);
        // 扩张上限：已经过度扩张，或对方都城远在本国控制范围之外，或这一代人侵占的法理已满(统一战争不限，
        // 见 AdministrativeControlSystem.GenerationExhausted)，不谋土地，改为迫其称臣(帝国则求赔款)。
        // 统一战争(含共主平定天下的仗，用户 2026-11-07 选「平定之战算统一战争」，见 UnificationSystem.IsUnificationWar)
        // 不因过度扩张改称臣，只有路程太远、鞭长莫及的照旧改
        if (goal is WarGoal.吞并 or WarGoal.割地)
        {
            string generation = null;
            // 外族乘种姓文明诸邦分立入主的，只看够不够得着，不论这一代人侵占了多少(见 CasteSystem.Inviting)
            bool invited = CasteSystem.Inviting(attacker, defender) > 0f;
            if ((invited || UnificationSystem.ExpansionExempt(war, attacker)
                    ? AdministrativeControlSystem.OutOfReach(attacker, defender.capital)
                    : AdministrativeControlSystem.BeyondReach(attacker, defender.capital)) ||
                !invited && AdministrativeControlSystem.GenerationExhausted(war, attacker, out generation))
            {
                // 行封建附庸的，对方远在控制范围之外也收不成附庸(见 FeudalVassalService.TooFar)，只求赔款
                goal = defender.IsEmpire() || FeudalVassalService.TooFar(attacker, defender) ? WarGoal.赔款 : WarGoal.迫使附庸;
                if (generation != null)
                    LogService.LogInfo($"[EmpireCraft][扩张上限] {attacker.GetKingdomName()} 伐 {defender.GetKingdomName()}：{generation}，不谋土地");
            }
        }
        // 近代殖民列强对异族之国：不收作附庸，立为保护国(见 ColonySystem)
        if (goal == WarGoal.迫使附庸 && ColonySystem.ColonialPower(attacker) && !defender.IsEmpire() &&
            ColonySystem.DistantOverseas(attacker, defender) &&
            !CultureService.SameKin(CultureService.GetRealmCulture(attacker), CultureService.GetRealmCulture(defender)))
            goal = WarGoal.保护国;
        // 别国的附从(傀儡、属地、宗主国不在图上的剧本属地)不收作附庸、保护国：只求赔款(以前暹罗收英属马来亚作保护国)
        if (goal is WarGoal.迫使附庸 or WarGoal.保护国 && WarlordEraSystem.Dependent(defender)) goal = WarGoal.赔款;
        // 圣战且两边宗教不同：要对方改宗
        if (war.GetEmpireWarType() == EmpireWarType.神圣 && Convertible(attacker, defender)) goal = WarGoal.改宗;
        // 扶立君主：对那国王位有血亲宣称、或对方君主年幼，又找得到人扶立
        else if (goal is WarGoal.迫使附庸 or WarGoal.割地 && strength >= InstallStrength && !defender.IsEmpire() && !WarlordEraSystem.Dependent(defender) &&
                 (RoyalMarriageSystem.HasClaim(attacker, defender) || defender.HasRulerPerson() && !defender.RulerPerson().Adult) &&
                 HasInstallCandidate(defender))
            goal = WarGoal.扶立;
        return goal;
    }

    // 概况页的门槛格：为什么是这个目标、还差什么才能升到割地或吞并(用户 2026-11-09"外交需要透明，玩家需要清晰的外交过程以及合理性"；
    // 玩家 11-08"现在帝盒的战争系统对玩家而言已经完全变成混沌系统了""我这边显示战争胜利""但没有吞并敌国")。
    // 与 Decide 同一套算式：兵力比、接壤、双方城数
    public readonly struct GoalFacts
    {
        public readonly float strength;
        public readonly bool borders;
        public readonly int ours, theirs;
        // 目标怎么变：yearly 每年重算、locked 神力点名的不改、fixed 这类目标不随战况改
        public readonly string rule;

        public GoalFacts(float strength, bool borders, int ours, int theirs, string rule)
        {
            this.strength = strength;
            this.borders = borders;
            this.ours = ours;
            this.theirs = theirs;
            this.rule = rule;
        }

        public bool CanCede => borders && strength >= ConquestStrength;
        public bool CanAnnex => strength >= AnnexStrength;
        public bool SmallEnough => theirs <= AnnexSmallCities || theirs * 2 <= ours;
    }

    public static GoalFacts? Facts(War war)
    {
        if (war?.data == null) return null;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return null;
        var data = war.GetOrCreate();
        string rule = data.war_goal_locked ? "locked" : !Reviewable(Get(war)) ? "fixed" : "yearly";
        return new GoalFacts(WarSituation.StrengthRatio(defender, attacker),
            attacker.IsNeighbourWith(defender) || WarReach.AcrossWild(attacker, defender),
            WarSituation.SideCities(attacker), WarSituation.SideCities(defender), rule);
    }

    // 这些目标不随战况改：劫掠(抢够就退)、收复(有法理宣称)、改宗(圣战)、扶立(选定了人)
    private static bool Reviewable(WarGoal goal) =>
        goal is not (WarGoal.None or WarGoal.劫掠 or WarGoal.收复 or WarGoal.改宗 or WarGoal.扶立);

    // 由轻到重：赔款 < 通商 < 迫使附庸 < 割地 < 吞并。重算只升不降
    private static int Weight(WarGoal goal) => Coarse(goal) switch
    {
        WarGoal.吞并 => 4,
        WarGoal.割地 => 3,
        WarGoal.迫使附庸 => 2,
        WarGoal.保护国 => 2,
        WarGoal.通商 => 1,
        WarGoal.租借 => 1,
        _ => 0
    };

    // 战争目标每年重算一次(用户 2026-11-09 选"每年重算")。以前目标在开打那一刻定死再不更改：
    // 开战时兵力一点三倍，目标就是赔款；之后打了十年把对方打剩两座城，结算还是赔款——玩家反馈
    // "我这边显示战争胜利""但没有吞并敌国""割地都没有""就是赔款"，统一战争更是一开打就收岁币白和。
    // 现在按当前兵力比、占领、接壤重算，**只升不降**(打弱了不会反过来降级，省得越打越亏)。
    // 玩家在外交面板点名的目标(war_goal_locked)与剧本设定的仗不动。
    public static void Review(War war)
    {
        if (war?.data == null || war.hasEnded() || World.world == null) return;
        var data = war.GetOrCreate();
        if (data.war_goal_locked || !Reviewable(data.war_goal) || !Applies(war)) return;
        double now = World.world.getCurWorldTime();
        if (data.war_goal_reviewed_at >= 0d && now >= data.war_goal_reviewed_at &&
            Date.getYearsSince(data.war_goal_reviewed_at) < 1) return;
        data.war_goal_reviewed_at = now;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return;
        float strength = WarSituation.StrengthRatio(defender, attacker);
        WarGoal before = data.war_goal;
        WarGoal now_goal = Decide(war, attacker, defender, strength);
        if (!Reviewable(now_goal) || Weight(now_goal) <= Weight(before)) return;
        data.war_goal = now_goal;
        // 照 Refocus 的做法落到具体的城与法理、改战争名，但不再记一次"宣战"(那是开打时的事)
        WarObjective.Refine(war, attacker, defender, strength, substitute: false);
        if (data.goal_named) WarCatalog.ApplyName(war, force: true);
        LogService.LogInfo($"[EmpireCraft][战争目标] {attacker.GetKingdomName()} 伐 {defender.GetKingdomName()}：" +
                           $"战况有变，目标由 {before} 改为 {now_goal}(兵力比 {strength:F2})");
    }

    // 开打时定目标(WarPatch.update 每场仗第一次结算时调用)；读档后已定的不变
    public static void Ensure(War war)
    {
        if (war?.data == null || war.hasEnded()) return;
        var data = war.GetOrCreate();
        if (data.war_goal != WarGoal.None || !Applies(war)) return;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return;
        if (war.GetEmpireWarType() == EmpireWarType.劫掠)
        {
            data.war_goal = WarGoal.劫掠;
            return;
        }
        float strength = WarSituation.StrengthRatio(defender, attacker);
        data.war_goal = Decide(war, attacker, defender, strength);
        data.war_goal_capital_id = defender.capital?.data != null ? defender.capital.id : -1L;
        // 落到具体的城、法理上(夺城、侵略、争法理、争夺资源、继承、羁縻……见 WarObjective)，按目标起战争名
        WarObjective.Refine(war, attacker, defender, strength);
        WarCatalog.ApplyName(war);
        WarChronicle.Declared(war);
        TranslateHelper.LogEventMessage(string.Format(LM.Get("war_goal_declared"), attacker.GetKingdomName(),
            defender.GetKingdomName(), WarCatalog.GoalText(war)), attacker);
        // 开打即拜统帅(谋划开战时已拜的不变，见 WarCommandSystem)
        WarCommandSystem.MonthTick(FrontSystem.Realm(attacker));
        WarCommandSystem.MonthTick(FrontSystem.Realm(defender));
    }

    // 跨海：兵力两倍以上、战舰是对方一倍半以上、对方都城在舰种航程内，才谋割地(小国则吞并)，否则只求赔款
    private static WarGoal OverseasGoal(Kingdom attacker, Kingdom defender, float strength, bool small)
    {
        if (strength < AnnexStrength || defender.capital?.data == null) return OverseasFallback(attacker, defender, strength);
        int ours = NavySystem.Warships(attacker), theirs = NavySystem.Warships(defender);
        if (ours <= 0 || ours < theirs * 1.5f) return OverseasFallback(attacker, defender, strength);
        List<SeaRegionSystem.Region> route = NavySystem.LandingRoute(attacker, defender.capital);
        if (route == null || route.Count > NavySystem.MaxRange(attacker)) return OverseasFallback(attacker, defender, strength);
        return small ? WarGoal.吞并 : WarGoal.割地;
    }

    // 跨海打不下城：兵力够、两边都有港口，对方锁国或攻方兵力两倍以上的，逼对方开港通商；否则赔款
    // 近代殖民列强隔海打大国：吞不下、割不动，兵力两倍以上的租借一座港口城(见 ColonySystem.LeaseTarget)
    private static WarGoal OverseasFallback(Kingdom attacker, Kingdom defender, float strength) =>
        strength >= AnnexStrength && ColonySystem.ColonialPower(attacker) && ColonySystem.LeaseTarget(attacker, defender) != null
            ? WarGoal.租借
            : strength >= ConquestStrength && TradeRouteSystem.HasPort(attacker) && TradeRouteSystem.HasPort(defender) &&
        (TradeRouteSystem.Closed(defender) || strength >= AnnexStrength)
            ? WarGoal.通商
            : WarGoal.赔款;

    internal static bool Convertible(Kingdom attacker, Kingdom defender) =>
        ConvertBlocker(attacker, defender) == null;

    // 逼对方改奉为什么不行；null = 可以。已有成熟宗教之国，境内没有够多的人信，打赢了也逼不动；胜方还要明显更强(见 StateFaithRules)
    internal static string ConvertBlocker(Kingdom attacker, Kingdom defender)
    {
        if (attacker?.religion == null || defender?.data == null || defender.isRekt() || defender.religion == attacker.religion ||
            !CaliphateFaith.MayAdopt(defender, attacker.religion)) return "peace_reason_same_faith";
        Religion faith = attacker.religion;
        return StateFaithRules.Config.Imposable(ReligionConversionSystem.HomeShare(defender, faith), ReligionConversionSystem.Need(defender.religion, faith),
            ReligionConversionSystem.Cities(attacker), ReligionConversionSystem.Cities(defender)) ? null : "peace_reason_firm_faith";
    }

    // 改宗：对方国教、君主、都城改奉攻方的宗教；其余的城只当场改与该教同天下的(或无教的)，外天下的城改走国教推行
    // (此后四十年国教势能加倍，见 ReligionConversionSystem.RecentlyConverted；用户 2026-11-06 "古典时代全世界都信基督"，
    // 以前一场圣战整国连城改宗，不看天下)
    internal static bool Convert(Kingdom defender, Kingdom attacker)
    {
        if (!Convertible(attacker, defender)) return false;
        Religion faith = attacker.religion;
        Religion old = defender.religion;
        defender.setReligion(faith);
        RulerPersonText.SetReligion(defender.RulerPerson(), faith);
        if ((defender.GetEmpire()?.CoreKingdom ?? defender) == defender) defender.GetOrCreate().religion_converted_at = World.world.getCurWorldTime();
        int converted = 0, spared = 0;
        foreach (City city in defender.cities.ToList())
        {
            if (city?.data == null || city.isRekt() || city.religion == faith) continue;
            if (city != defender.capital && city.hasReligion() && !ReligionTenets.AtHome(faith, ReligionSphere.SphereOfCity(city)))
            {
                spared++;
                continue;
            }
            BackgroundReligionSystem.Convert(city, faith, city.religion);
            converted++;
        }
        ReligionDiagnostics.Add(ReligionDiagnostics.HolyWar, converted);
        ReligionDiagnostics.Add(ReligionDiagnostics.HolyWarSpared, spared);
        if (old != null) SyncretismSystem.NoteConversion(old, faith);
        TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_converted"), defender.GetKingdomName(),
            attacker.GetKingdomName(), faith.name), attacker);
        return true;
    }

    // 扶立：对方宗室里另一位成年人(不是现任君主)，威望最高的
    // realize：地图上没有时从对方宗室的虚拟族人里落成一位(真要扶立时)；只看有没有人用 HasInstallCandidate
    internal static Actor InstallCandidate(Kingdom defender, bool realize = false)
    {
        SpecificClan clan = RulerPersonText.ClanOf(defender.RulerPerson());
        bool Fit(Actor actor) => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() &&
                                 !actor.IsRulerPerson() && actor.kingdom == defender && actor.isUnitFitToRule();
        Actor pick = clan?.AllAliveMembers?.Where(Fit).OrderByDescending(actor => actor.data?.renown ?? 0).FirstOrDefault();
        return pick ?? (realize ? KinRoster.RealizeFirst(VirtualInstallCandidates(defender, clan).Concat(OtherHouses(defender, clan)), Fit, 2) : null);
    }

    // 向子天下问罪、王室无人可立的，另选别家立为藩王(见 SubTianxia)
    private static IEnumerable<PersonalClanIdentity> OtherHouses(Kingdom defender, SpecificClan royal) => SubTianxia.Chastised(defender)
        ? SpecificClanManager._specificClans.ToList().Where(clan => clan != null && clan != royal).SelectMany(clan => VirtualInstallCandidates(defender, clan))
        : Enumerable.Empty<PersonalClanIdentity>();

    // 对方宗室在本国的成年虚拟族人(纯净地图下宗室多不在地图上；以前只数地图上的，宗室在世也"无人可扶立")，年长的在前
    private static IEnumerable<PersonalClanIdentity> VirtualInstallCandidates(Kingdom defender, SpecificClan clan) =>
        clan == null ? Enumerable.Empty<PersonalClanIdentity>()
            : clan.LivingPeople.Where(person => person.age >= KinRoster.AdultAge && KinRoster.Available(person) &&
                                                !person.is_concubine && !person.disinherited && KinRoster.KingdomOf(person) == defender)
                .OrderByDescending(person => person.age).ThenBy(person => person.id);

    // 有没有人可扶立(连虚拟族人一起看，不落成)
    internal static bool HasInstallCandidate(Kingdom defender) => SubTianxia.Chastised(defender) ||
        InstallCandidate(defender) != null ||
        VirtualInstallCandidates(defender, RulerPersonText.ClanOf(defender.RulerPerson())).Any();

    // 继承之战兼领不成时退为扶立(见 WarObjective.SettleWin)
    internal static bool TryInstall(Kingdom attacker, Kingdom defender) =>
        attacker?.data != null && defender?.data != null && !defender.isRekt() && !defender.IsEmpire() && Install(attacker, defender);

    // 立附庸、称臣纳贡排进队列(羁縻、继承不成时的退路，见 WarObjective.SettleWin)
    internal static void QueueVassal(Kingdom lord, Kingdom subject)
    {
        if (lord?.data != null && subject?.data != null) PendingVassals.Add((lord.id, subject.id));
    }

    private static bool Install(Kingdom attacker, Kingdom defender)
    {
        // 地图上有人可扶立的先用；没有才从虚拟族人里落成一位，扶立不成的当场并回人口(2026-12-01 第 5 期)
        Actor candidate = InstallCandidate(defender);
        bool fresh = false;
        if (candidate == null)
        {
            candidate = InstallCandidate(defender, realize: true);
            fresh = candidate != null;
        }
        // 问罪的仗无人可立，旧王称藩了事(见 SubTianxia.Reinstate)
        if (candidate == null) return SubTianxia.Reinstate(attacker, defender);
        string formerName = defender.RulerPerson().Name;
        GraceEdictService.Crown(defender, candidate);
        if (!KingdomRulers.IsRulerOf(PersonView.Of(candidate), defender))
        {
            PersonRef.Release(candidate, fresh);
            return SubTianxia.Reinstate(attacker, defender);
        }
        SubTianxia.Reinstate(attacker, defender);
        var extra = defender.GetOrCreate();
        extra.installed_by_kingdom_id = attacker.id;
        extra.installed_at = World.world.getCurWorldTime();
        TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_installed"), attacker.GetKingdomName(),
            candidate.getName(), defender.GetKingdomName(), formerName), attacker);
        return true;
    }

    // 扶立之君：二十年内两国互不开战(见 WarGate、WarTargetPatch)
    public static bool Installed(Kingdom a, Kingdom b)
    {
        if (a?.data == null || b?.data == null || a == b || World.world == null) return false;
        return InstalledBy(a, b) || InstalledBy(b, a);
    }

    private static bool InstalledBy(Kingdom puppet, Kingdom patron)
    {
        var extra = puppet.GetOrCreate();
        return extra.installed_by_kingdom_id == patron.id && extra.installed_at >= 0d &&
               Date.getYearsSince(extra.installed_at) < InstalledYears;
    }

    // 窗口里能不能轮换目标：定了目标、还没打完、不是劫掠
    public static bool Switchable(War war)
    {
        WarGoal goal = Get(war);
        return goal != WarGoal.None && goal != WarGoal.劫掠 && war?.data != null && !war.hasEnded();
    }

    // 夺城、侵略、争法理、争夺资源都是割地落到具体上的，羁縻、继承是迫使附庸落到具体上的；轮换、重定目标时按大方向算
    internal static WarGoal Coarse(WarGoal goal) =>
        goal is WarGoal.夺城 or WarGoal.侵略 or WarGoal.争法理 or WarGoal.争夺资源 ? WarGoal.割地
        : goal is WarGoal.羁縻 or WarGoal.继承 ? WarGoal.迫使附庸 : goal;

    // 主攻主守换了一家(远战换成够得着的一家，见 WarReach)：目标按原来的大方向落到新的主攻主守之间，名字按目标起的跟着改
    public static void Refocus(War war)
    {
        Kingdom attacker = war?.main_attacker, defender = war?.main_defender;
        if (war?.data == null || attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return;
        var data = war.GetOrCreate();
        // 夺城仍是夺城，在新的对手那里另挑城(剧本的仗照旧按大方向)
        if (data.war_goal != WarGoal.夺城 || data.scripted_war) data.war_goal = Coarse(data.war_goal);
        WarObjective.Refine(war, attacker, defender, WarSituation.StrengthRatio(defender, attacker), substitute: false);
        if (data.goal_named) WarCatalog.ApplyName(war, force: true);
    }

    // 玩家在战争窗口点名战争目标(用户 2026-11-09"我希望现在这个界面玩家也能够修改战争目标议和条件之类的")。
    // 与 Next 同一套落地方式，只是目标由玩家指定，并打上 war_goal_locked——此后每年的重算(见 Review)不再改它。
    // 不要任何代价(用户 11-09 选"完全免费，只记一条史册")，也不受兵力、城数门槛限制：上帝视角有充分的裁定权，
    // 门槛只用来说明"AI 原本会怎么判"(见 Facts 与战争窗口概况页的门槛格)。
    public static bool SetByPlayer(War war, WarGoal goal)
    {
        if (!Switchable(war) || goal == WarGoal.None) return false;
        var data = war.GetOrCreate();
        WarGoal before = data.war_goal;
        if (Coarse(before) == goal) return false;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return false;
        data.war_goal = goal;
        data.war_goal_locked = true;
        if (data.war_goal_capital_id < 0 && defender.capital?.data != null)
            data.war_goal_capital_id = defender.capital.id;
        WarObjective.Refine(war, attacker, defender, WarSituation.StrengthRatio(defender, attacker), substitute: false);
        if (data.goal_named) WarCatalog.ApplyName(war, force: true);
        WarChronicle.Record(war, WarChronicle.Goal, string.Format(LM.Get("war_chronicle_arbitrate"),
            attacker.GetKingdomName(), defender.GetKingdomName(), Name(goal, attacker)));
        LogService.LogInfo($"[EmpireCraft][战争目标] 神力裁定：{attacker.GetKingdomName()} 伐 {defender.GetKingdomName()} 的目标" +
                           $"由 {before} 改为 {goal}");
        return true;
    }

    public static void Next(War war)
    {
        if (!Switchable(war)) return;
        var data = war.GetOrCreate();
        int index = Array.IndexOf(Cycle, Coarse(data.war_goal));
        data.war_goal = Cycle[(index + 1) % Cycle.Length];
        if (data.war_goal_capital_id < 0 && war.main_defender?.capital?.data != null)
            data.war_goal_capital_id = war.main_defender.capital.id;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return;
        WarObjective.Refine(war, attacker, defender, WarSituation.StrengthRatio(defender, attacker), substitute: false);
        // 名字是按目标起的才跟着改(圣战、禁令、革命这类专名不动)
        if (data.goal_named) WarCatalog.ApplyName(war, force: true);
    }

    // cities 里攻方一方(帝国按整个帝国算)有宣称的、不在攻方一方手里的城；挑宣战目标也按它先收法理(见 DeJureAgenda)
    internal static List<City> Claimed(Kingdom claimant, IEnumerable<City> cities)
    {
        // 西方之国的宣称只认血缘与旧领地：握都城、占过半、帝国法理都不算(见 WesternRealm.Claimed)
        if (WesternRealm.Applies(claimant)) return WesternRealm.Claimed(claimant, cities);
        var result = new List<City>();
        Kingdom realm = FrontSystem.Realm(claimant);
        if (cities == null || realm == null) return result;
        foreach (City city in cities)
        {
            if (city?.data == null || city.isRekt() || city.kingdom != null && FrontSystem.Realm(city.kingdom) == realm) continue;
            // 兼属：这座城兼属的王国法理、帝国法理在攻方一方，也算收复(见 DeJureShareSystem)
            if (DeJureShareSystem.ClaimedBy(city, realm))
            {
                result.Add(city);
                continue;
            }
            // 西方伯爵领：旧领主失地二十年内有宣称(见 WesternTitles)
            if (WesternTitles.CountyClaimedBy(city, realm))
            {
                result.Add(city);
                continue;
            }
            KingdomTitle title = city.GetTitle();
            if (title != null && !title.isRekt() && ClaimsTitle(realm, title)) result.Add(city);
        }
        return result;
    }

    // 宣称的城里本来就是自家的那些(见 CaptureRules)；西方之国的宣称只有血缘与旧领地，都算
    internal static List<City> Reclaimable(Kingdom claimant, IEnumerable<City> cities)
    {
        List<City> claimed = Claimed(claimant, cities);
        if (claimed.Count == 0 || WesternRealm.Applies(claimant)) return claimed;
        Kingdom realm = FrontSystem.Realm(claimant);
        var titles = new Dictionary<long, bool>();
        return claimed.Where(city =>
        {
            if (DeJureShareSystem.ClaimedBy(city, realm) || WesternTitles.CountyClaimedBy(city, realm)) return true;
            KingdomTitle title = city.GetTitle();
            if (title == null || title.isRekt()) return false;
            if (!titles.TryGetValue(title.id, out bool ours))
                titles[title.id] = ours = CaptureRules.Reclaims(HoldsTitle(realm, title) ? "dejure" : HuaxiaClaims.Source(realm, title, out _));
            return ours;
        }).ToList();
    }

    // 收复之仗战后要回的城；旧档里凭别的宣称定成收复的，照旧按全部宣称算
    internal static List<City> ReclaimTargets(Kingdom claimant, List<City> cities)
    {
        List<City> ours = Reclaimable(claimant, cities);
        return ours.Count > 0 ? ours : Claimed(claimant, cities);
    }

    private static WarGoal ClaimGoal(Kingdom attacker, Kingdom defender, bool annexable, int theirs) =>
        CaptureRules.Goal(Reclaimable(attacker, defender.cities).Count, Claimed(attacker, defender.cities).Count, annexable, theirs);

    // 这一方(帝国按整个帝国算)对这个王国法理有宣称(用户 2026-10-26 "感觉所有国家都没有按照法理扩张"，
    // 问答选"握都城或过半就宣称整个法理"；以前只认法理主国，全图多半法理没有主国，宣称几乎没有)：
    // 法理主国或持有人在这一方；以它为行政法理的省份在这一方；法理都城在这一方手里；这一方占着它过半的城
    public static bool ClaimsTitle(Kingdom realm, KingdomTitle title)
    {
        if (realm == null || title == null || title.isRekt()) return false;
        // 宣称账本：手添的算，手否的不算(见 TitleClaims)
        if (TitleClaims.Has(title, realm)) return true;
        if (TitleClaims.IsDenied(title, realm)) return false;
        return ClaimsTitleByRule(realm, title);
    }

    // 照规矩算的宣称(不看账本)：握着的，或华夏之国的故土、前朝旧疆、宗藩、一统(见 HuaxiaClaims)，或跟自家起家的法理同系的(见 TitleImportanceSystem)
    public static bool ClaimsTitleByRule(Kingdom realm, KingdomTitle title) =>
        HoldsTitle(realm, title) || HuaxiaClaims.Claims(realm, title) || TitleImportanceSystem.ClaimsKin(realm, title);

    // 这一方握着这块王国法理：法理主国或持有人、以它为行政法理的省份、法理都城在这一方，或占着过半的城
    public static bool HoldsTitle(Kingdom realm, KingdomTitle title)
    {
        if (realm == null || title == null || title.isRekt()) return false;
        Kingdom holder = title.main_kingdom ?? TitleHolders.OwnerRealm(title);
        if (holder?.data != null && !holder.isRekt() && FrontSystem.Realm(holder) == realm) return true;
        if (AdminHolder(title) is Kingdom admin && FrontSystem.Realm(admin) == realm) return true;
        City capital = title.title_capital;
        if (capital?.kingdom != null && !capital.isRekt() && FrontSystem.Realm(capital.kingdom) == realm) return true;
        int total = 0, ours = 0;
        foreach (City city in title.getCities())
        {
            if (city?.data == null || city.isRekt()) continue;
            total++;
            if (city.kingdom != null && FrontSystem.Realm(city.kingdom) == realm) ours++;
        }
        return ours * 2 > total;
    }

    // 以这个王国法理为行政法理的省份(一帧查一次表)
    private static int _adminFrame = -1;
    private static readonly Dictionary<long, Kingdom> AdminTitles = new();

    private static Kingdom AdminHolder(KingdomTitle title)
    {
        if (_adminFrame != UnityEngine.Time.frameCount)
        {
            _adminFrame = UnityEngine.Time.frameCount;
            AdminTitles.Clear();
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                if (kingdom?.data == null || kingdom.isRekt()) continue;
                long id = kingdom.GetOrCreate().AdministrativeTitle;
                if (id >= 0) AdminTitles[id] = kingdom;
            }
        }
        return AdminTitles.TryGetValue(title.id, out Kingdom found) ? found : null;
    }

    public static string Name(WarGoal goal) => LM.Get("war_goal_" + goal);

    // 不行封建附庸的攻方：迫使附庸称"迫使称臣"(战后对方称臣纳贡，见 Tick)
    public static string Name(WarGoal goal, Kingdom attacker) =>
        goal == WarGoal.迫使附庸 && attacker?.data != null && !FeudalVassalService.UsesFeudalVassals(attacker)
            ? LM.Get("war_goal_迫使称臣")
            : Name(goal);

    // 战争窗口：目标与战况(双方各已得几城)
    public static string Describe(War war)
    {
        WarGoal goal = Get(war);
        if (goal == WarGoal.None) return null;
        if (war.hasEnded()) return WarCatalog.GoalText(war);
        (int attackerGain, int defenderGain) = Gains(war);
        return string.Format(LM.Get("war_goal_standing"), WarCatalog.GoalText(war), attackerGain, defenderGain);
    }

    // 攻守双方在这场仗里各得几城：对方参战以来少了的城 + 己方占了一半以上地块的对方城市
    public static (int attackerGain, int defenderGain) Gains(War war)
    {
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        int defenderLost = Math.Max(0, WarSituation.CitiesLost(war, defender));
        int attackerLost = Math.Max(0, WarSituation.CitiesLost(war, attacker));
        return (defenderLost + HeldCities(war, war._list_defenders, war._list_attackers).Count,
            attackerLost + HeldCities(war, war._list_attackers, war._list_defenders).Count);
    }

    // owners 的城里被 occupiers 一方占了一半以上地块的：城 → 占得最多的那国
    internal static List<(City city, Kingdom holder)> HeldCities(War war, IEnumerable<Kingdom> owners, IEnumerable<Kingdom> occupiers)
    {
        var result = new List<(City, Kingdom)>();
        List<Kingdom> side = occupiers.Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).ToList();
        foreach (Kingdom owner in owners)
        {
            if (owner?.cities == null || owner.isRekt()) continue;
            foreach (City city in owner.cities)
            {
                if (city?.data == null || city.isRekt() || city.zones == null || city.zones.Count == 0) continue;
                int total = 0, best = 0;
                Kingdom holder = null;
                foreach (Kingdom kingdom in side)
                {
                    int count = city.GetOccupiedTileZoneCount(kingdom);
                    if (count <= 0) continue;
                    total += count;
                    if (count > best)
                    {
                        best = count;
                        holder = kingdom;
                    }
                }
                if (holder != null && total >= city.zones.Count * HeldShare) result.Add((city, holder));
            }
        }
        return result;
    }

    // 战争收尾时(WarPatch.end_war，清掉占领之前)：判胜负、按目标结算
    public static void Settle(War war, WarWinner winner)
    {
        // 部落之间破城求和已经了结(见 TribalWarSystem)
        if (TribalWarSystem.Settling(war)) return;
        // 剧本写的停战：条款由剧本自己的献城写定
        if (DiplomacyActions.ScenarioTruce) return;
        try
        {
            if (war?.data == null || winner == WarWinner.Nobody || winner == WarWinner.Merged || !Applies(war) &&
                war.GetEmpireWarType() != EmpireWarType.劫掠) return;
            Kingdom attacker = war.main_attacker, defender = war.main_defender;
            if (attacker?.data == null || defender?.data == null || attacker == defender) return;
            WarGoal goal = Get(war);
            if (goal == WarGoal.None) goal = WarGoal.赔款;
            (int attackerGain, int defenderGain) = Gains(war);
            bool attackersWon = winner == WarWinner.Attackers || winner == WarWinner.Peace && attackerGain >= defenderGain + 1;
            bool defendersWon = winner == WarWinner.Defenders || winner == WarWinner.Peace && defenderGain >= attackerGain + 1;
            // 议和(不分胜负)走议和台：神签的、两国自己谈成的照台上的条款；强制停战、罢兵、外交面板停战照目标开价后撮合出折中
            // (见 PeaceTable)。以前按"谁多得一城"套战争目标，多一城就全按目标拿，差一城就白和
            if (winner == WarWinner.Peace && UsesPeaceTable(war) && !attacker.isRekt() && !defender.isRekt())
            {
                PeaceTable.Conclude(war, attacker, defender);
                if (attackersWon) Modernize(war, defender, attacker, war._list_defenders, war._list_attackers);
                else if (defendersWon) Modernize(war, attacker, defender, war._list_attackers, war._list_defenders);
                return;
            }
            if (attackersWon)
            {
                if (defender.isRekt()) return;
                // 分出胜负的国战走战后结算：战胜各国按战功花点数，至多三个月了结(见 WarSettlement)；不走结算的照旧按目标结
                if (WarSettlement.Begin(war, true)) { }
                else if (!WarObjective.SettleWin(war, attacker, defender, goal))
                switch (goal)
                {
                    case WarGoal.赔款:
                        WarReparationsSystem.Impose(defender, attacker);
                        break;
                    case WarGoal.割地:
                        Cede(war, attacker, defender, annex: false);
                        break;
                    case WarGoal.吞并:
                        Cede(war, attacker, defender, annex: true);
                        break;
                    case WarGoal.收复:
                        Reclaim(war, attacker, defender);
                        break;
                    case WarGoal.迫使附庸:
                        // 帝国不会整个沦为附庸，退回赔款
                        if (defender.IsEmpire()) WarReparationsSystem.Impose(defender, attacker);
                        else PendingVassals.Add((attacker.id, defender.id));
                        break;
                    case WarGoal.保护国:
                    {
                        // 立为保护国(过几帧再做，不在原版结束战争的同一帧里改关系)；立不成退回赔款
                        Kingdom lord = attacker, ward = defender;
                        ColonySystem.Defer(() =>
                        {
                            if (!ColonySystem.MakeProtectorate(lord, ward)) WarReparationsSystem.Impose(ward, lord);
                        });
                        break;
                    }
                    case WarGoal.租借:
                    {
                        Kingdom lessee = attacker, lessor = defender;
                        List<City> leased = WarObjective.Targets(war, war.GetOrCreate()).Where(city => city.kingdom == defender).ToList();
                        ColonySystem.Defer(() =>
                        {
                            if (ColonySystem.Lease(lessee, lessor, leased) == null) WarReparationsSystem.Impose(lessor, lessee);
                        });
                        break;
                    }
                    case WarGoal.改宗:
                        if (!Convert(defender, attacker)) WarReparationsSystem.Impose(defender, attacker);
                        break;
                    case WarGoal.通商:
                        if (TradeRouteSystem.ImposeTreaty(defender, attacker))
                            TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_trade"), defender.GetKingdomName(),
                                attacker.GetKingdomName()), attacker);
                        else WarReparationsSystem.Impose(defender, attacker);
                        break;
                    case WarGoal.扶立:
                        // 藩国的朝堂可以问罪换君(见 SubTianxia.Punish)
                        if (defender.IsEmpire() && !SubTianxia.Chastised(defender) || !Install(attacker, defender)) WarReparationsSystem.Impose(defender, attacker);
                        break;
                }
            }
            else if (defendersWon)
            {
                if (attacker.isRekt()) { }
                else if (WarSettlement.Begin(war, false)) { }
                else if (goal != WarGoal.劫掠) WarReparationsSystem.Impose(attacker, defender);
            }
            if (attackersWon) Modernize(war, defender, attacker, war._list_defenders, war._list_attackers);
            else if (defendersWon) Modernize(war, attacker, defender, war._list_attackers, war._list_defenders);
            else if (!attacker.isRekt() && !defender.isRekt())
            {
                TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_white"), attacker.GetKingdomName(),
                    defender.GetKingdomName()), attacker);
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][开战目标] 议和结算失败: {exception.Message}");
        }
    }

    // 剧本点名的仗这么多年内不因欠饷收场：后面的事件还等着这场仗(清明之战开局半年就"各守旧土"，松锦之战就没了)，欠饷只逃散减员
    private const float ScriptedWarYears = 10f;

    // 发不出军饷的一方求和(见 CorpsSystem.SueForPeace)：攻方罢兵(判和，按双方所得结算，占不到便宜的反赔)；
    // 守方只要条件不过分就认输(按攻方的开战目标结算)。叛乱、独立、争位这类有自己收场的仗、全面战争不在此列。
    // 返回仗是不是真停了：不满三年(见 WarPeaceRules)等被拦下的不算求成，下个月再说
    public static bool TrySueForPeace(War war, Kingdom broke)
    {
        if (war?.data == null || war.hasEnded() || broke == null || war.isTotalWar()) return false;
        if (!Applies(war) && war.GetEmpireWarType() != EmpireWarType.劫掠) return false;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker == defender || EmpireCraft.Scripts.Terminal.TerminalHost.OpenHoldsPeace(war)) return false;
        // 开国雄主、天下统一的仗：欠饷只逃散减员，不罢兵(以前开战当月军饷掏空国库，三个月后攻方就"各守旧土")
        if (broke == attacker && RulerTraitSystem.IsFounderUnificationWar(war)) return false;
        if (war.GetOrCreate().scripted_war && WarSituation.WarYears(war) < ScriptedWarYears) return false;
        if (broke == attacker)
        {
            World.world.wars.endWar(war, WarWinner.Peace);
            return war.hasEnded();
        }
        // 本土帝国抵御异族入侵不求和(见 NativeDefenseSystem)
        if (broke != defender || Excessive(war, defender) || NativeDefenseSystem.Resisting(defender, attacker)) return false;
        World.world.wars.endWar(war, WarWinner.Attackers);
        return war.hasEnded();
    }

    // 守方认输的代价太大：要吞并、要逼成附庸(帝国不会整个沦为附庸，只赔款)、割地要拿走都城或一半以上的城。
    // 2026-10-21 核对(封建能吞小国)：按兵力定的吞并、迫使附庸现在都要攻方两倍以上，死战落在被两倍兵力压着的国家身上，照旧合理；
    // 行分封的攻方兵力一倍半到两倍之间改求割地，对方只在都城或半数城被占时才死战，不再一开打就困兽犹斗。
    // 没动的：扶立仍是一倍半；过度扩张改迫使附庸、战国诸侯兼并、跨海吞并照旧
    private static bool Excessive(War war, Kingdom defender)
    {
        WarGoal goal = Get(war);
        if (goal == WarGoal.吞并 || goal is WarGoal.迫使附庸 or WarGoal.扶立 or WarGoal.羁縻 or WarGoal.继承 && !defender.IsEmpire())
            return true;
        // 具体目标里含对方都城的，同割地拿走都城一样死战
        if (goal is WarGoal.夺城 or WarGoal.侵略 or WarGoal.争法理 or WarGoal.争夺资源 &&
            war.GetOrCreate().goal_city_ids?.Contains(defender.capital?.id ?? -1L) == true) return true;
        if (goal is not (WarGoal.割地 or WarGoal.夺城 or WarGoal.侵略 or WarGoal.争法理 or WarGoal.争夺资源)) return false;
        List<(City city, Kingdom holder)> held = HeldCities(war, new[] { defender }, war._list_attackers);
        int cities = defender.cities?.Count ?? 0;
        return held.Exists(entry => entry.city == defender.capital) || held.Count * 2 >= Math.Max(1, cities);
    }

    // 正被全面侵略：作为主守方的仗求不了和(对方条件过分，或是叛乱、独立、争位这类)，或在打全面战争，
    // 或是本土帝国(连同成员)抵御异族入侵。欠饷也困兽犹斗。
    // seriousOnly：叛乱只算威胁大的，叛军合起来不到本朝三分之一的城就不算(统一战争开战用，见 UnificationRules.GraveRevolt)
    public static bool FightingForSurvival(Kingdom kingdom, bool seriousOnly = false)
    {
        if (kingdom == null) return false;
        int rebels = 0;
        foreach (War war in kingdom.getWars())
        {
            if (war?.data == null || war.hasEnded() || !war.isDefender(kingdom)) continue;
            if (war.isTotalWar()) return true;
            // 本土帝国抵御异族入侵，倾国而战(见 NativeDefenseSystem)
            if (NativeDefenseSystem.Resisting(kingdom, war.main_attacker)) return true;
            if (war.main_defender != kingdom) continue;
            if (seriousOnly && IsRevolt(war))
            {
                rebels += war._list_attackers?.Sum(side => side?.cities?.Count ?? 0) ?? 0;
                continue;
            }
            if (!Applies(war) && war.GetEmpireWarType() != EmpireWarType.劫掠 || Excessive(war, kingdom)) return true;
        }
        return rebels > 0 && UnificationRules.GraveRevolt(RealmCities(kingdom), rebels);
    }

    // 各路叛乱、闹独立；清君侧、争位这类冲着朝廷本身来的不在内
    internal static bool IsRevolt(War war) =>
        war.getAsset() == WarTypeLibrary.rebellion || war.GetEmpireWarType() is EmpireWarType.派系叛乱 or EmpireWarType.地方叛乱 or
            EmpireWarType.民族叛乱 or EmpireWarType.宗教叛乱 or EmpireWarType.地方独立 or EmpireWarType.附庸独立;

    // 连同帝国各成员国的城数
    private static int RealmCities(Kingdom kingdom)
    {
        Empire empire = kingdom.GetEmpire();
        return empire?.CoreKingdom == kingdom && empire.kingdoms_list != null
            ? empire.kingdoms_list.Sum(member => member?.cities?.Count ?? 0)
            : kingdom.cities?.Count ?? 0;
    }

    // 被迫现代化：败方是帝国中央或独立君主国，战胜方是立宪、共和或现代国家时，按败方丢城多少决定是否被强行改造
    private static void Modernize(War war, Kingdom loser, Kingdom victor, IEnumerable<Kingdom> losers, IEnumerable<Kingdom> victors)
    {
        if (loser?.data == null || loser.isRekt()) return;
        Empire empire = loser.GetEmpire();
        if (empire?.CoreKingdom != loser) return;
        List<(City city, Kingdom holder)> held = HeldCities(war, new[] { loser }, victors);
        City capital = loser.capital;
        bool lostCapital = capital != null && held.Exists(entry => entry.city == capital);
        ConstitutionalEconomySystem.ImposeModernization(empire, victor, held.Count, lostCapital);
    }

    // 割让攻方占了一半以上的城；吞并且对方丢了一半城或都城时，主守方余下的城一并归主攻方(帝国核心不整体吞并，只割城)
    private static void Cede(War war, Kingdom attacker, Kingdom defender, bool annex)
    {
        int pending = PendingCessions.Count;
        CedeCities(war, attacker, defender, annex);
        if (!UnificationSystem.IsUnificationWar(war)) return;
        for (int i = pending; i < PendingCessions.Count; i++) UnificationCessions.Add(PendingCessions[i].city);
    }

    private static void CedeCities(War war, Kingdom attacker, Kingdom defender, bool annex)
    {
        List<(City city, Kingdom holder)> held = Contiguous(HeldCities(war, war._list_defenders, war._list_attackers), out int dropped);
        // 连不上的城退还原主，改求赔款(见 Contiguous)
        if (dropped > 0)
        {
            WarReparationsSystem.Impose(defender, attacker);
            LogService.LogInfo($"[EmpireCraft][割地连片] {attacker.GetKingdomName()} 占了 {defender.GetKingdomName()} 的 {dropped} 座城连不上本国，退还原主、改求赔款");
        }
        foreach ((City city, Kingdom holder) in held) PendingCessions.Add((city.id, holder.id));
        int ceded = held.Count;
        if (annex && (!defender.IsEmpire() || VassalCourt.IsCourt(defender.GetEmpire())))
        {
            Dictionary<long, int> initial = war.GetOrCreate().initial_cities;
            int before = initial != null && initial.TryGetValue(WarSituation.SideKey(defender), out int count) ? count : 0;
            int lost = Math.Max(0, WarSituation.CitiesLost(war, defender)) + held.Count;
            City capital = World.world.cities.get(war.GetOrCreate().war_goal_capital_id);
            bool capitalTaken = capital?.data != null && (capital.kingdom != defender || held.Any(entry => entry.city == capital));
            if (capitalTaken || before > 0 && lost * 2 >= before)
            {
                // 吞并也只收连片的(用户 2026-10-27 截图拜占庭的行省远在东方："他离拜占庭中间还隔了一个国家"——罗马吞并铁河公国，
                // 把铁河远在东方的三座城一并收进中央，又分成了行省)：连不上的、隔海又在控制范围之外的留给原主，原主在那里延续
                var queued = new HashSet<long>(held.Select(entry => entry.city.id));
                var rest = defender.cities.Where(city => city?.data != null && !city.isRekt() && !queued.Contains(city.id) &&
                                                         !(Overseas(attacker, city) && AdministrativeControlSystem.OutOfReach(attacker, city)))
                    .Select(city => (city, attacker)).ToList();
                foreach ((City city, Kingdom _) in Contiguous(held.Concat(rest).ToList(), out _).Where(entry => !queued.Contains(entry.city.id)))
                    if (queued.Add(city.id)) PendingCessions.Add((city.id, attacker.id));
                int kept = defender.cities.Count(city => city?.data != null && !queued.Contains(city.id));
                if (kept > 0)
                    LogService.LogInfo($"[EmpireCraft][吞并连片] {attacker.GetKingdomName()} 吞并 {defender.GetKingdomName()}，{kept} 座城连不上、留给原主");
                TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_annexed"), attacker.GetKingdomName(),
                    defender.GetKingdomName()), attacker);
                return;
            }
        }
        ceded += CompleteTitles(war, attacker, held);
        if (ceded > 0)
            TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_ceded"), attacker.GetKingdomName(),
                defender.GetKingdomName(), ceded), attacker);
    }

    // 割地只要连片的城(用户 2026-10-27 嫌版图太碎、问答选"割地只要连片的城")：占了的城挨着受让一方(按宗主、帝国中央算)
    // 本来的城、或挨着已经割过去的城，才割；不在受让一方都城那片陆地上的(跨海征服，够不够得着归水师辐射管)照割。
    // 连不上的(深入腹地、东一座西一座的)退还原主，由调用方改求赔款——以前占了哪座割哪座，和约一签就是一地飞地
    private static List<(City city, Kingdom holder)> Contiguous(List<(City city, Kingdom holder)> held, out int dropped)
    {
        var accepted = new List<(City city, Kingdom holder)>();
        var pending = new List<(City city, Kingdom holder)>(held);
        var taken = new Dictionary<Kingdom, HashSet<City>>();
        bool progress = true;
        while (progress && pending.Count > 0)
        {
            progress = false;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                (City city, Kingdom holder) = pending[i];
                Kingdom realm = EmpireCoreControl.Sovereign(holder) ?? holder;
                if (!taken.TryGetValue(realm, out HashSet<City> mine)) taken[realm] = mine = new HashSet<City>();
                if (!Joined(city, realm, mine)) continue;
                accepted.Add(pending[i]);
                mine.Add(city);
                pending.RemoveAt(i);
                progress = true;
            }
        }
        dropped = pending.Count;
        return accepted;
    }

    private static bool Overseas(Kingdom kingdom, City city)
    {
        Kingdom realm = EmpireCoreControl.Sovereign(kingdom) ?? kingdom;
        return realm?.capital?.getTile() is WorldTile seat && city.getTile() is WorldTile at && !at.isSameIsland(seat);
    }

    private static bool Joined(City city, Kingdom realm, HashSet<City> taken)
    {
        if (realm?.capital?.getTile() is WorldTile seat && city.getTile() is WorldTile at && !at.isSameIsland(seat)) return true;
        foreach (City next in (IEnumerable<City>)city.neighbours_cities ?? Array.Empty<City>())
        {
            if (next?.data == null || next.isRekt()) continue;
            if (taken.Contains(next) || next.kingdom != null && EmpireCoreControl.Sovereign(next.kingdom) == realm) return true;
        }
        return false;
    }

    // 割地把法理补完整(用户 2026-10-26 问答选"占了的照割，法理城优先")：割完以后攻方一方握着哪个王国法理的都城、或占了它过半的城，
    // 守方一方手里这个法理余下的城一并割给主攻方。返回多割了几座
    private static int CompleteTitles(War war, Kingdom attacker, List<(City city, Kingdom holder)> held)
    {
        Kingdom realm = FrontSystem.Realm(attacker);
        if (realm == null || held.Count == 0) return 0;
        var ceded = new HashSet<long>(held.Select(entry => entry.city.id));
        var defenders = new HashSet<Kingdom>(war._list_defenders.Where(kingdom => kingdom?.data != null));
        bool Ours(City city) => ceded.Contains(city.id) || city.kingdom != null && FrontSystem.Realm(city.kingdom) == realm;
        int added = 0;
        foreach (KingdomTitle title in held.Select(entry => entry.city.GetTitle()).Where(title => title != null && !title.isRekt())
                     .Distinct().ToList())
        {
            List<City> cities = title.getCities().Where(city => city?.data != null && !city.isRekt()).ToList();
            City capital = title.title_capital;
            bool claimed = capital?.data != null && !capital.isRekt() && Ours(capital) || cities.Count(Ours) * 2 > cities.Count;
            if (!claimed) continue;
            foreach (City city in cities)
            {
                if (Ours(city) || city.kingdom == null || !defenders.Contains(city.kingdom)) continue;
                ceded.Add(city.id);
                PendingCessions.Add((city.id, attacker.id));
                added++;
            }
        }
        return added;
    }

    // 收复：我方法理的城里占了一半以上的归还占领者；占了法理城的一半以上时全部归还主攻方。对方手里没有我方法理的城时按割地
    private static void Reclaim(War war, Kingdom attacker, Kingdom defender)
    {
        List<City> claimed = ReclaimTargets(attacker, war._list_defenders.Where(kingdom => kingdom?.cities != null)
            .SelectMany(kingdom => kingdom.cities).ToList());
        if (claimed.Count == 0)
        {
            Cede(war, attacker, defender, annex: false);
            return;
        }
        var claimedSet = new HashSet<City>(claimed);
        List<(City city, Kingdom holder)> held = HeldCities(war, war._list_defenders, war._list_attackers)
            .Where(entry => claimedSet.Contains(entry.city)).ToList();
        var queued = new HashSet<long>();
        foreach ((City city, Kingdom holder) in held)
            if (queued.Add(city.id)) PendingCessions.Add((city.id, holder.id));
        if (held.Count * 2 >= claimed.Count || war.GetOrCreate().goal_achieved)
            foreach (City city in claimed)
                if (queued.Add(city.id)) PendingCessions.Add((city.id, attacker.id));
        if (queued.Count > 0)
            TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_reclaimed"), attacker.GetKingdomName(),
                defender.GetKingdomName(), queued.Count), attacker);
    }

    // 一座城排进移交队列(诸侯私战收场割城、退城，见 HolyRomanSystem.Feuds)，逐帧易主
    // unification：统一战争里割得的城，记作统一所得(同 Cede)
    public static void QueueCession(City city, Kingdom to, bool unification = false)
    {
        if (city?.data == null || city.isRekt() || to?.data == null || to.isRekt() || city.kingdom == to) return;
        PendingCessions.Add((city.id, to.id));
        if (unification) UnificationCessions.Add(city.id);
    }

    // 认准原主的移交；同一座城只认头一个。done：真易了主才办(写史)
    public static bool PledgeCession(City city, Kingdom to, War war = null, Action done = null)
    {
        if (city?.data == null || city.isRekt() || city.kingdom?.data == null || to?.data == null || to.isRekt() || city.kingdom == to || Pledged(city)) return false;
        Pledges.Add((city.id, city.kingdom.id, to.id, war?.data?.id ?? -1L, done));
        return true;
    }

    // 已经排着要移交的
    public static bool Pledged(City city) => city != null && (Pledges.Any(entry => entry.city == city.id) || PendingCessions.Any(entry => entry.city == city.id));

    private static void HonorPledges()
    {
        int done = 0;
        while (Pledges.Count > 0 && done < CessionsPerFrame)
        {
            var pledge = Pledges[0];
            Pledges.RemoveAt(0);
            City city = World.world.cities.get(pledge.city);
            Kingdom to = World.world.kingdoms.get(pledge.to);
            if (city?.data == null || city.isRekt() || to?.data == null || to.isRekt() || city.kingdom?.id != pledge.from || city.isCapitalCity()) continue;
            if (pledge.war >= 0 && (World.world.wars.get(pledge.war) is not War war || war.data == null || war.hasEnded())) continue;
            try
            {
                HandOver(city, to, false);
                done++;
                if (city.kingdom == to) pledge.done?.Invoke();
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][开战目标] {city.data.name} 割让失败: {exception.Message}");
            }
        }
    }

    // 一座城当场易主
    private static void HandOver(City city, Kingdom to, bool unification)
    {
        Kingdom from = city.kingdom;
        bool capital = from?.data != null && from.capital == city;
        AdministrativeControlSystem.MarkConquered(city, to);
        if (unification) city.GetOrCreate().conquered_unification = true;
        city.joinAnotherKingdom(to);
        // 周室诸侯的都城在和约中割走，与攻破都城一样灭其国；割走王畿则攻者取而代之
        if (capital && city.kingdom == to && ZhouEraSystem.SphereOf(from) is Empire sphere)
            ZhouEraSystem.QueueCapitalTaken(city, from, to, sphere.CoreKingdom == from);
    }

    // 整国并入(见 UnificationSystem)：把一国所有的城排进移交队列，逐帧易主；返回排了几座
    public static int QueueAnnex(Kingdom from, Kingdom to)
    {
        // 高原之国设羁縻，不逐城并入(见 PlateauTributary)；设不成照旧并入
        if (!PlateauTributary.KeepsChiefs(to, from)) return QueueCities(from, to);
        WarObjective.QueueJimi(to, from, () => QueueCities(from, to));
        return from.cities.Count;
    }

    private static int QueueCities(Kingdom from, Kingdom to)
    {
        if (from?.cities == null || to?.data == null || to.isRekt() || from == to) return 0;
        int queued = 0;
        foreach (City city in from.cities.ToList())
        {
            if (city?.data == null || city.isRekt()) continue;
            PendingCessions.Add((city.id, to.id));
            queued++;
        }
        return queued;
    }

    // 战争结束后几帧内逐城易主、立附庸(不在原版结束战争的同一帧里改归属)
    public static void Tick()
    {
        // 战后结算按月推进(自己限频，见 WarSettlement)
        WarSettlement.Tick();
        if (World.world == null) return;
        WarObjective.Tick();
        while (PendingVassals.Count > 0)
        {
            (long lordId, long subjectId) = PendingVassals[0];
            PendingVassals.RemoveAt(0);
            Kingdom lord = World.world.kingdoms.get(lordId), subject = World.world.kingdoms.get(subjectId);
            if (lord?.data == null || subject?.data == null || lord.isRekt() || subject.isRekt()) continue;
            try
            {
                // 同一天下里不立附庸、不称臣：纳土归附(见 SubjectRules.Incorporate)，归不了的改赔款
                if (SubjectRules.SameTianxia(lord, subject))
                {
                    // 几场仗一起收尾，前头的已收满的，后头的只取赔款(见 CasteSystem.Sated)
                    if (!CasteSystem.Sated(lord, subject) && SubjectRules.Incorporate(lord, subject))
                        TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_incorporated"), subject.GetKingdomName(),
                            lord.GetEmpire()?.GetEmpireName() ?? lord.GetKingdomName()), lord);
                    else WarReparationsSystem.Impose(subject, lord);
                    continue;
                }
                // 称臣纳贡(用户 2026-10-19 选"朝贡双向与称臣和约")：不行封建附庸的胜者(华夏、游牧、阿拉伯……)不再得
                // 西方式附庸，改为对方向本帝国称臣纳贡；收不了朝贡的照旧赔款
                if (!FeudalVassalService.UsesFeudalVassals(lord))
                {
                    // 降部戍边：游牧政权败给施行了羁縻的帝国，整部内附为羁縻州(见 FrontierRelations)
                    if (FrontierRelations.SettleSurrenderedTribe(lord, subject)) { }
                    else if (TributaryRelations.Submit(lord, subject))
                    {
                        TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_tributary"), subject.GetKingdomName(),
                            lord.GetEmpire()?.GetEmpireName() ?? lord.GetKingdomName()), lord);
                        // 城下之盟：送质子(见 HostageSystem)
                        HostageSystem.Send(lord, subject);
                    }
                    else WarReparationsSystem.Impose(subject, lord);
                }
                // 鞭长莫及的不立封建附庸，改赔款(见 FeudalVassalService.TooFar)
                else if (FeudalVassalService.TooFar(lord, subject)) WarReparationsSystem.Impose(subject, lord);
                else if (FeudalVassalService.ForceBind(lord, subject))
                {
                    TranslateHelper.LogEventMessage(string.Format(LM.Get("war_peace_vassalized"), subject.GetKingdomName(),
                        lord.GetKingdomName()), lord);
                    HostageSystem.Send(lord, subject);
                }
                else WarReparationsSystem.Impose(subject, lord);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][开战目标] 立附庸失败: {exception.Message}");
            }
        }
        HonorPledges();
        if (PendingCessions.Count == 0) return;
        int done = 0;
        while (PendingCessions.Count > 0 && done < CessionsPerFrame)
        {
            (long cityId, long toId) = PendingCessions[0];
            PendingCessions.RemoveAt(0);
            bool unification = UnificationCessions.Remove(cityId);
            City city = World.world.cities.get(cityId);
            Kingdom to = World.world.kingdoms.get(toId);
            if (city?.data == null || city.isRekt() || to?.data == null || to.isRekt() || city.kingdom == to) continue;
            try
            {
                HandOver(city, to, unification);
                done++;
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][开战目标] {city.data.name} 割让失败: {exception.Message}");
            }
        }
    }
}
