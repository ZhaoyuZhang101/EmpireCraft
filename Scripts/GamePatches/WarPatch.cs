using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.AI.ActorAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.System;
using UnityEngine;
using static EmpireCraft.Scripts.GameClassExtensions.WarExtension;
using static UnityEngine.UI.CanvasScaler;

namespace EmpireCraft.Scripts.GamePatches;
public class WarPatch: GamePatch
{
    public ModDeclare declare { get; set; }

    // 同一 Kingdom 在同一场 War 里只排队一次开战动员。
    private static readonly Dictionary<War, HashSet<long>> _warMobilizedKingdoms = new();
    private static readonly HashSet<War> _expandingFeudalWars = new();
    public void Initialize()
    {
        // 战争窗口显示开战目标与战况(见 WarGoalSystem)
        new Harmony(nameof(AfterWarStats)).Patch(AccessTools.Method(typeof(WarWindow), "showStatsRows"),
            postfix: new HarmonyLib.HarmonyMethod(GetType(), nameof(AfterWarStats)));
        new Harmony(nameof(end_war)).Patch(
            AccessTools.Method(typeof(WarManager), nameof(WarManager.endWar)),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(end_war))
        );
        new Harmony(nameof(removeData)).Patch(
            AccessTools.Method(typeof(War), nameof(War.Dispose)),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(removeData))
        );
        new Harmony(nameof(update)).Patch(
            AccessTools.Method(typeof(War), nameof(War.update)),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(DropBrokenWar)) { priority = Priority.First },
            postfix: new HarmonyLib.HarmonyMethod(GetType(), nameof(update))
        );

        // V3：把分帧征兵、分帧出征、和平/战争都可运行的 Warrior 生育
        // 统一挂在 ArmyManager.update，而不是 War.update。
        new Harmony(nameof(army_update_population)).Patch(
            AccessTools.Method(typeof(ArmyManager), nameof(ArmyManager.update)),
            postfix: new HarmonyLib.HarmonyMethod(GetType(), nameof(army_update_population))
        );
        new Harmony(nameof(new_war)).Patch(
            AccessTools.Method(typeof(WarManager), nameof(WarManager.newWar)),
            postfix: new HarmonyLib.HarmonyMethod(GetType(), nameof(new_war))
        );
        // 战报：退出、亡于此战(见 WarChronicle)
        new Harmony(nameof(BeforeLeaveWar)).Patch(AccessTools.Method(typeof(War), nameof(War.leaveWar)),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(BeforeLeaveWar)));
        new Harmony(nameof(BeforeLostWar)).Patch(AccessTools.Method(typeof(War), nameof(War.lostWar)),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(BeforeLostWar)));
        new Harmony(nameof(join_war_side)).Patch(
            AccessTools.Method(typeof(War), nameof(War.joinAttackers), new[] { typeof(Kingdom) }),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(BeforeJoinAttackers)),
            postfix: new HarmonyLib.HarmonyMethod(GetType(), nameof(join_war_side))
        );
        new Harmony(nameof(join_war_side) + "_defenders").Patch(
            AccessTools.Method(typeof(War), nameof(War.joinDefenders), new[] { typeof(Kingdom) }),
            prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(BeforeJoinDefenders)),
            postfix: new HarmonyLib.HarmonyMethod(GetType(), nameof(join_war_side))
        );
#if !EC_SERVER
        // 结算期间(至多三个月)这场仗留在记录里：原版战争多于 20 场就清最早结束的，而结算页挂在战争窗口上(见 WarSettlement)
        if (AccessTools.Method(typeof(WarManager), "checkDeadObjects") is global::System.Reflection.MethodInfo dead)
            new Harmony(nameof(KeepSettlingWars)).Patch(dead,
                prefix: new HarmonyLib.HarmonyMethod(GetType(), nameof(KeepSettlingWars)),
                postfix: new HarmonyLib.HarmonyMethod(GetType(), nameof(ReleaseSettlingWars)));
#endif
        LogService.LogInfo("战争补丁加载成功");
    }

#if !EC_SERVER
    private static readonly List<War> _settlingKept = new();

    // 原版清理时不动收藏的战争：清理这一下把结算中的仗临时标成收藏，清完就摘掉(不改存档里的收藏)
    public static void KeepSettlingWars()
    {
        _settlingKept.Clear();
        IReadOnlyList<EmpireCraft.Scripts.Data.WarSettlementData> settling = EmpireCraft.Scripts.GeneralSystems.WarSettlement.All();
        if (settling.Count == 0 || World.world?.wars == null || World.world.wars.Count <= 20) return;
        foreach (EmpireCraft.Scripts.Data.WarSettlementData data in settling)
        {
            War war = World.world.wars.get(data.war_id);
            if (war?.data == null || war.data.favorite) continue;
            war.data.favorite = true;
            _settlingKept.Add(war);
        }
    }

    public static void ReleaseSettlingWars()
    {
        foreach (War war in _settlingKept)
            if (war?.data != null) war.data.favorite = false;
        _settlingKept.Clear();
    }
#endif
    
    private static readonly HashSet<long> _brokenWarsLogged = new();
    // 一方空了的战争头一回看到是什么时候
    private static readonly Dictionary<long, double> _emptySince = new();

    // 一方已经一国不剩。看存档里的名单：原版 removeFromWar 先从它里头摘人、再叫 endWar，运行时名单最后才重排
    private static bool SideGone(War war) => war?.data?.list_attackers != null && war.data.list_defenders != null &&
        !war.isTotalWar() && (war.data.list_attackers.Count == 0 || war.data.list_defenders.Count == 0);

    public static void BeforeLeaveWar(War __instance, Kingdom pKingdom)
    {
        if (__instance?.hasKingdom(pKingdom) == true) WarChronicle.Left(__instance, pKingdom);
    }

    public static void BeforeLostWar(War __instance, Kingdom pKingdom)
    {
        if (__instance?.hasKingdom(pKingdom) == true && !__instance.hasEnded()) WarChronicle.Fallen(__instance, pKingdom);
    }

    // 原版 War.update 默认主攻方、主守方都在：任何一方的王国查不到(比如开战时守方传了 null，
    // 或者王国在同一帧被革命/叛乱抹掉)就会在 main_defender.isAlive() 上崩，而且战争永远结束不了，每帧报一次。
    // 这种战争直接判和结束。
    public static bool DropBrokenWar(War __instance)
    {
        if (__instance?.data == null || __instance.hasEnded()) return true;
        if (__instance.getMainAttacker() != null &&
            (__instance.isTotalWar() || __instance.getMainDefender() != null &&
             __instance.getMainAttacker() != __instance.getMainDefender()))
        {
            if (!SideGone(__instance))
            {
                if (_emptySince.Count > 0) _emptySince.Remove(__instance.data.id);
                return true;
            }
            // 一方已经一国不剩：原版每次更新报一条"should never happen here"，仗永远不完。
            // 隔一段世界时间还是这样才收场，免得抢在正结算到一半的前头(结算里会连带更新战争)
            double now = World.world.getCurWorldTime();
            if (!_emptySince.TryGetValue(__instance.data.id, out double since)) _emptySince[__instance.data.id] = since = now;
            if (now == since) return false;
            _emptySince.Remove(__instance.data.id);
        }
        try
        {
            World.world.wars.endWar(__instance, WarWinner.Nobody);
        }
        catch (Exception exception)
        {
            if (_brokenWarsLogged.Add(__instance.data.id))
                LogService.LogWarning($"[EmpireCraft] 结束主攻/主守方缺失或相同的战争 {__instance.data.name} 失败: {exception.Message}");
            return false;
        }
        if (_brokenWarsLogged.Add(__instance.data.id))
            LogService.LogInfo($"[EmpireCraft] 战争 {__instance.data.name} 一方缺失、相同或全部退出，已自动结束");
        return false;
    }

    public static void update(War __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;
        if (__instance.getMainAttacker() == null) return; // 坏战争，前置已经处理
        // 旧档里攻守打反了的城市自立之仗：先理正(见 RebellionStartupService.RepairReversed)
        try { RebellionStartupService.RepairReversed(__instance); }
        catch (Exception) { /* 理不正只是名字和论处认错人，不能让原版 War.update 每帧报错 */ }
        // 叛乱：记下叛军眼下的首领，兵败后按律论处(见 LawEvents)
        LawEvents.TrackRebelLeader(__instance);

        try
        {
            EmpireCraft.Scripts.GeneralSystems.WarGoalSystem.Ensure(__instance);
            // 战争目标每年按当前战况重算一次，只升不降(见 WarGoalSystem.Review)
            EmpireCraft.Scripts.GeneralSystems.WarGoalSystem.Review(__instance);
            // 满最短战期后每年两国自己议一次和(见 PeaceTable)；谈成了这场仗就此结束
            EmpireCraft.Scripts.GeneralSystems.PeaceTable.Talks(__instance);
            if (__instance.hasEnded()) return;
            // 没有开战目标的仗(叛乱、独立、争位……)：开打头一回按类型起名、记宣战(有目标的在 Ensure 里做了)，记下守方京城
            // (叛乱攻下它即胜，见 WarObjective.RebelTarget)；读档前就在打的旧仗不补
            var extra = __instance.GetOrCreate();
            if (!extra.declared)
            {
                if (__instance.getAge() < 1)
                {
                    if (extra.war_goal_capital_id < 0 && __instance.main_defender?.capital?.data != null)
                        extra.war_goal_capital_id = __instance.main_defender.capital.id;
                    if (WarObjective.RebelWar(__instance)) WarObjective.RebelTarget(__instance);
                    WarCatalog.ApplyName(__instance);
                    WarChronicle.Declared(__instance);
                }
                extra.declared = true;
            }
        }
        catch (Exception exception)
        {
            if (_brokenWarsLogged.Add(__instance.data.id))
                LogService.LogWarning($"[EmpireCraft][战争目标] {__instance.data.name} 定目标、起名失败: {exception.Message}");
        }
        RecordWarDeclared(__instance);
        // 攻下主城池即拿到目标、叛乱攻下京城即胜(见 WarObjective)
        WarObjective.Check(__instance);
        if (__instance.hasEnded()) return;
        if (!EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.ContainedWar(__instance)) WorldWarSystem.TryEscalate(__instance);
        if (!__instance.hasEnded() && __instance.GetEmpireWarType() == EmpireWarType.索取法理)
        {
            KingdomTitle targetTitle = __instance.GetTitleTarget();
            if (__instance.IsMainDefenderEliminated() ||
                __instance.AreAllDeJureTitleZonesControlledByAttackers(targetTitle))
            {
                World.world.wars.endWar(__instance, WarWinner.Attackers);
                return;
            }
        }
        if (!__instance.hasEnded() && __instance.GetEmpireWarType() == EmpireWarType.不奉诏)
        {
            VassalInvestitureService.CheckDefianceWar(__instance);
            if (__instance.hasEnded()) return;
        }
        if (!__instance.hasEnded() && __instance.GetEmpireWarType() == EmpireWarType.去帝号 &&
            (__instance.IsMainDefenderEliminated() || __instance.HasLegitimacyOccupationThreshold()))
        {
            World.world.wars.endWar(__instance, WarWinner.Attackers);
            return;
        }
        // 同一法统内部的统一战争打到底，不受战争年限强制停战(见 WarlordEraSystem 统一进程)；
        // 开国雄主统一本帝国核心的战争同样打到底
        if (__instance.getDuration() > ModClass.WAR_END_YEAR && !WarlordEraSystem.IsCivilWar(__instance) &&
            !RulerTraitSystem.IsFounderUnificationWar(__instance))
        {
            // 双方君主议和(谋划按人认，见 DecisionSystem.Start)
            ForceStopWar(__instance.getMainAttacker().RulerPerson(), __instance);
            ForceStopWar(__instance.getMainDefender().RulerPerson(), __instance);
}
    }
    // 超期之仗点名君主议和：这场仗预先写进目标；他手上在办别的就顶掉(以前立牌子会把身上的牌子顶掉)；
    // 已在为议和办着或附议着的不再点名(附议进对方那件的，DecisionSystem.Start 返回那件，下回这里就跳过)
    // 君主按人点名(君主改纯数据的国里原版 king 留空，见 KingdomRulers)
    private static void ForceStopWar(PersonView person, War war)
    {
        if (war == null) return;
        if (!person.Alive || EmpireCraft.Scripts.GeneralSystems.Decisions.Schemes.Running(person, "force_stop_war") ||
            EmpireCraft.Scripts.GeneralSystems.Decisions.Schemes.Supports(person, "force_stop_war") != null) return;
        EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionSystem.Start(person, "force_stop_war", aim: ctx => ctx.TargetWar = war, replace: true);
    }

    public static void army_update_population(
        ArmyManager __instance,
        float pElapsed)
    {
        // 这三个函数内部都有限额/错峰，不会在同一帧处理全部人口。
        EmpireCraftActorCheckWarrior.ProcessArmyPopulationMaintenance();
        EmpireCraftActorCheckWarriorMove.ProcessQueuedMovementJobs();
    }

    public static void removeData(War __instance)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;

        _warMobilizedKingdoms.Remove(__instance);
        _expandingFeudalWars.Remove(__instance);
        if (__instance?.data != null) _emptySince.Remove(__instance.data.id);
        __instance.RemoveExtraData<War, WarExtraData>();
    }

    // 战争结束：一方的城市里清掉另一方(这场战争的对手)留下的占领；若城主与该占领者还有别的战争在打，保留
    // 幼主在位、权臣或太后辅政时打了胜仗(用户 2026-10-27 转玩家截图"七岁皇帝亲征把威权拉满""威权也应该涨权臣的")：
    // 名望归辅政者，权臣的挟制进度涨 RegentProgress(太后 DowagerProgress，至多 99，不凭一仗挟制朝廷)，正统加成减半。
    // 不是这种情形返回 false，照旧记给皇帝
    private const int RegentProgress = 5, DowagerProgress = 2;

    // 皇帝的名望按人记(君主改纯数据后皇帝多半没有实体，见 KingdomRulers)：有实体照原版 editRenown，没有的记在人物上
    private static void EmperorRenown(Empire empire, int amount)
    {
        PersonView emperor = empire.EmperorPerson;
        if (emperor.Body != null) emperor.Body.editRenown(amount);
        else if (emperor.Alive) emperor.AddRenown(amount);
    }

    private static bool RegencyGlory(Empire empire, int renown, int mandate)
    {
        if (empire?.data == null || !empire.data.powerful_minister_is_regent || !RulerQualitySystem.IsMinor(empire.EmperorPerson)) return false;
        // 辅政者按人认(纯净地图下多半没有实体：名望记在人物视图上)
        PersonView regent = CourtSystem.MinisterPerson(empire);
        if (!regent.Alive) return false;
        if (regent.Body != null) regent.Body.editRenown(renown);
        else regent.AddRenown(renown);
        int gain = empire.data.powerful_minister_is_empress_dowager ? DowagerProgress : RegentProgress;
        empire.data.powerful_minister_progress = Math.Min(99, Math.Max(empire.data.powerful_minister_progress, empire.data.powerful_minister_progress + gain));
        if (mandate > 0) empire.AddMandate(mandate / 2);
        return true;
    }

    private static void ClearOccupationAfterWar(War endedWar, List<Kingdom> owners, List<Kingdom> opponents)
    {
        foreach (Kingdom owner in owners)
        {
            if (owner?.cities == null || owner.isRekt()) continue;
            var cleared = new HashSet<Kingdom>(opponents.Where(opponent => opponent != null &&
                !StillAtWar(owner, opponent, endedWar)));
            if (cleared.Count == 0) continue;
            foreach (City city in owner.cities.ToList())
                city?.ClearOccupationBy(cleared.Contains);
        }
    }

    private static bool StillAtWar(Kingdom a, Kingdom b, War except) =>
        a.getWars().Any(war => war != null && war != except && !war.hasEnded() &&
                               (war.isAttacker(a) && war.isDefender(b) || war.isDefender(a) && war.isAttacker(b)));

    public static bool end_war(WarManager __instance, War pWar, WarWinner pWinner = WarWinner.Nobody)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(pWar)) return true;
        // 一方最后一国也退出了就没有仗可打，下面几条都不拦：拦下来人已经摘走，这场仗再也结束不了
        bool gone = SideGone(pWar);
        // 最短战期：开战不满三年不得议和(见 WarPeaceRules)。只拦议和，分胜负、一方亡国照旧；玩家强制停战不受此限
        if (!gone && pWinner == WarWinner.Peace && !EmpireCraft.Scripts.GeneralSystems.WarPeaceRules.MayNegotiate(pWar)) return false;
        SmoothBorders.RefreshWar(pWar);
        if (!gone && pWinner == WarWinner.Attackers && pWar.GetEmpireWarType() == EmpireWarType.索取法理 &&
            !pWar.IsMainDefenderEliminated() &&
            !pWar.AreAllDeJureTitleZonesControlledByAttackers(pWar.GetTitleTarget()))
        {
            return false;
        }
        if (!gone && pWinner == WarWinner.Attackers && pWar.GetEmpireWarType() == EmpireWarType.去帝号 &&
            !pWar.IsMainDefenderEliminated() && !pWar.HasLegitimacyOccupationThreshold())
        {
            return false;
        }
        TransmigrantSystem.OnWarEnded(pWar, pWinner);
        if (pWar.isAlive() && !pWar.hasEnded())
        {
            RecordWarDeclared(pWar);
            CaptureWarRoyalHouses(pWar);
            RememberDefeatedWarHouses(pWar, pWinner);
            RecordWarEnded(pWar, pWinner);
            WarChronicle.Ended(pWar, pWinner);
            // 战役档案收场(见 WarCampaigns)：要在割地之前
            WarCampaigns.OnWarEnded(pWar, pWinner);
            // 西方封建：附庸起兵的结局、宗主胜败与王权、俘君、弃权之约作废
            ClaimRenunciation.OnWarEnded(pWar);
            VassalLoyalty.OnWarEnded(pWar, pWinner);
            RoyalPower.OnWarEnded(pWar, pWinner);
            RoyalCaptivity.OnWarEnded(pWar, pWinner);
            // 王位之争：记下胜负，下个月收场(见 ThroneWarSystem.War)
            ThroneWarSystem.OnWarEnded(pWar, pWinner);
            // 贵族起兵：同上(见 EstatesSystem.League)
            EstatesSystem.OnWarEnded(pWar, pWinner);
            // 摄政起兵：同上(见 RegencySystem)
            RegencySystem.OnWarEnded(pWar, pWinner);
            ConfessionSystem.OnWarEnded(pWar, pWinner);
            CivicSystem.OnWarEnded(pWar, pWinner);
            AgrarianSystem.OnWarEnded(pWar, pWinner);
            ThemeSystem.OnWarEnded(pWar, pWinner);
            // 市镇闭城自立：同上(见 TownCharterSystem)；打久了的仗散下来的兵聚成佣兵团
            TownCharterSystem.OnWarEnded(pWar, pWinner);
            MercenarySystem.OnWarEnded(pWar);
            // 几家列强卷进来的大战：记下胜败，下个月开和会(见 PowerBalance)
            PowerBalance.OnWarEnded(pWar, pWinner);
            // 按开战目标结算和约(赔款、割地、吞并，见 WarGoalSystem)
            EmpireCraft.Scripts.GeneralSystems.WarGoalSystem.Settle(pWar, pWinner);
            // 凯旋受赏：胜方统帅记功，十万之师的赐爵、册为名将(见 WarCommandSystem.OnWarEnded)
            EmpireCraft.Scripts.GeneralSystems.WarCommandSystem.OnWarEnded(pWar, pWinner);
            // 圣战：圣地交接、教权与正统
            EmpireCraft.Scripts.GeneralSystems.PapacySystem.OnWarEnded(pWar, pWinner);
            // 帝国战争、执行禁令、宗教战争的结局
            EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.OnWarEnded(pWar, pWinner);
            // 分裂进程：中央打赢一仗(化解用)、争位之战的结局(见 SchismSystem)
            EmpireCraft.Scripts.GeneralSystems.SchismSystem.OnWarEnded(pWar, pWinner);
            // 争奉天子的仗打赢了，天子易手(见 HegemonCourt)
            EmpireCraft.Scripts.GeneralSystems.HegemonCourt.OnWarEnded(pWar, pWinner);
            // 劫掠之战收场：联盟散伙、盟主威望(见 NomadRaidSystem)
            EmpireCraft.Scripts.GeneralSystems.NomadRaidSystem.OnWarEnded(pWar, pWinner);
            // 游牧争草场收场：割争城或赔款(见 SteppeOrderSystem)
            EmpireCraft.Scripts.GeneralSystems.SteppeOrderSystem.OnWarEnded(pWar, pWinner);
            // 借了游牧兵的内战收场：记下借兵一方输赢，下个月结账(见 NomadHire)
            EmpireCraft.Scripts.GeneralSystems.NomadHire.OnWarEnded(pWar, pWinner);
            ReignRecordSystem.OnWarEnded(pWar, pWinner);
            // 统一战争的胜仗：积弊消、正统长(见 UnifyMerit)
            UnifyMerit.OnWarEnded(pWar, pWinner);
            // 战后：败方的代价、复员、战债、重建(见 PostwarSystem)
            PostwarSystem.OnWarEnded(pWar, pWinner);
            // 近代帝国：记下对外大胜、大败(见 ModernEmpires)
            ModernEmpires.OnWarEnded(pWar, pWinner);
            WorldWarSystem.Resolve(pWar, pWinner);
            World.world.game_stats.data.peacesMade++;
            World.world.map_stats.peacesMade++;
            pWar.setWinner(pWinner);
            __instance.warStateChanged();
            pWar.endForSides(pWinner);
            pWar.data.died_time = World.world.getCurWorldTime();
            FeudalVassalService.ResolveIndependenceWar(pWar, pWinner);

            // 不在 endWar 同一帧直接复员。
            // 延后由 ArmyManager.update 检查，避免战争关系尚未完全刷新。
            EmpireCraftActorCheckWarrior.RequestDemobilizationCheck();
            Kingdom aKingdom = null;
            Kingdom dKingdom = null;
            aKingdom = pWar.getMainAttacker();
            dKingdom = pWar.getMainDefender();
            // 正在筹备称帝的国家打了败仗，称帝即失败
            if (pWinner == WarWinner.Attackers)
                foreach (Kingdom loser in pWar._list_defenders.ToList()) EmpireFormationService.OnWarLost(loser);
            else if (pWinner == WarWinner.Defenders)
                foreach (Kingdom loser in pWar._list_attackers.ToList()) EmpireFormationService.OnWarLost(loser);
            // 只清掉这场战争的对手留下的占领；与城主还有别的仗在打的占领者保留进度
            ClearOccupationAfterWar(pWar, pWar._list_attackers.ToList(), pWar._list_defenders.ToList());
            ClearOccupationAfterWar(pWar, pWar._list_defenders.ToList(), pWar._list_attackers.ToList());
            if (pWinner == WarWinner.Attackers)
            {
                if (aKingdom.IsEmpire())
                {
                    Empire empire = aKingdom.GetEmpire();
                    // 幼主在位、权臣太后辅政：战功归辅政者(见 RegencyGlory)
                    if (!RegencyGlory(empire, 30, 10))
                    {
                        EmperorRenown(empire, 30);
                        empire.AddMandate(10);
                    }
                    empire.AddRenown(100);
                }
                if (dKingdom.IsEmpire())
                {
                    Empire empire = dKingdom.GetEmpire();
                    EmperorRenown(empire, -50);
                    empire.AddRenown(-50);
                }
            } else if (pWinner == WarWinner.Defenders)
            {
                if (dKingdom.IsEmpire())
                {
                    Empire empire = dKingdom.GetEmpire();
                    if (!RegencyGlory(empire, 30, 0)) EmperorRenown(empire, 30);
                    empire.AddRenown(30);
                }
                if (aKingdom.IsEmpire())
                {
                    Empire empire = aKingdom.GetEmpire();
                    EmperorRenown(empire, -50);
                    empire.AddRenown(-50);
                }
            }

            switch (pWar.GetEmpireWarType())
            {
                case EmpireWarType.获取帝国:
                    if (pWinner == WarWinner.Attackers)
                    {
                        Kingdom kingdom = pWar.getMainAttacker();
                        // 分封制王室失都不等于改朝(见 ZhouAllegiance)
                        // 日本的朝廷被打下来只是换一家幕府(见 JapanCourt)
                        if (kingdom != null && !JapanCourt.TakesOver(kingdom.GetEmpire(), kingdom) &&
                            !ZhouAllegiance.Survives(kingdom.GetEmpire(), kingdom))
                        {
                            kingdom.GetEmpire().ReplaceEmpire(kingdom);
                            // 按人记(得国的君主多半没有实体)
                            TranslateHelper.LogministerAqcuireEmpire(kingdom.RulerPerson(), kingdom.GetEmpire());
                        }
                        return false;
                    }
                    break;
                case EmpireWarType.派系叛乱:
                    Kingdom attacker = pWar.getMainAttacker();
                    // 在胜方替换帝国核心之前结算改革叛乱，否则原帝国和派系上下文会丢失。
                    InstitutionSystem.ResolveReformRebellion(pWar, pWinner);
                    InstitutionSystem.ResolveSocialRebellion(pWar, pWinner);
                    LandEconomySystem.ResolvePeasantLandRebellion(pWar, pWinner);
                    if (RepublicSystem.IsRevolutionWar(pWar))
                        RepublicSystem.ResolveRevolutionWar(pWar, pWinner);
                    else if (pWinner == WarWinner.Attackers && attacker != null)
                    {
                        // 先改回原名再接管帝国：接管时的迁都、换法理日志写真名，接管后起的国号也不被停战改回去
                        attacker.EndFactionRebelling(settle: false);
                        // 起兵的行省多半已因"反过本帝国"被请出帝国(见 KingdomExtension.CheckEmpire)，按起兵时记下的帝国接管；
                        // 以前直接取 attacker.GetEmpire() 为空，这里报空引用，后面响应者的临时国名也没改回(日志 WarPatch.cs:316)
                        Empire origin = attacker.GetEmpire() ?? attacker.RebellionOriginEmpire();
                        // 分封制：王室迁都、诸侯另推新王，诸侯不归攻下都城的人(见 ZhouAllegiance)
                        if (!JapanCourt.TakesOver(origin, attacker) && !ZhouAllegiance.Survives(origin, attacker)) origin?.ReplaceEmpire(attacker);
                    }
                    // 联省兵谏的响应者也有叛乱状态与临时国名，停战时一并清理。
                    foreach (Kingdom participant in pWar._list_attackers.ToList()) participant?.EndFactionRebelling();
                    break;
                case EmpireWarType.清君侧:
                    // 一派独大引发的清君侧(见 FactionPurgeSystem)；皇位空缺时的清君侧没有派系记录，照旧
                    FactionPurgeSystem.Resolve(pWar, pWinner);
                    break;
                case EmpireWarType.地方叛乱:
                case EmpireWarType.地方独立:
                    Kingdom attacker1 = pWar.getMainAttacker();
                    InstitutionSystem.ResolveSocialRebellion(pWar, pWinner);
                    LandEconomySystem.ResolvePeasantLandRebellion(pWar, pWinner);
                    RepublicSystem.ResolveRevolutionWar(pWar, pWinner);
                    RepublicSystem.ResolveCounterRevolution(pWar, pWinner);
                    attacker1.EndLocalRebelling();
                    break;
                case EmpireWarType.索取法理:
                    KingdomTitle title = pWar.GetTitleTarget();
                    if (pWinner == WarWinner.Attackers)
                    {
                        Kingdom kingdom = pWar.getMainAttacker();
                        Kingdom defeatedKingdom = pWar.getMainDefender();
                        if (kingdom != null && !kingdom.HasTakenAlliance() && pWar.IsMainDefenderEliminated())
                        {
                            List<long> defeatedTitleIds = pWar.GetOrCreate().defender_realm_title_ids ??
                                                          new List<long>();
                            if (defeatedTitleIds.Count == 0 && defeatedKingdom != null)
                                defeatedTitleIds = defeatedKingdom.GetRealmTitleIds().ToList();
                            // 西方封建制一法理一国：能另立的法理由获胜君主兼领，其余照旧并入
                            List<KingdomTitle> inherited = PersonalUnionService.InheritTitlesAsUnion(kingdom,
                                defeatedKingdom, defeatedTitleIds, out List<long> mergeTitleIds);
                            inherited.AddRange(kingdom.InheritRealmTitles(defeatedKingdom, mergeTitleIds));
                            if (inherited.Count > 0)
                            {
                                string notice = string.Format(LM.Get("title_all_inherited_notice"),
                                    kingdom.GetKingdomName(), pWar.GetOrCreate().defender_kingdom_name);
                                EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogEventMessage(notice, kingdom);
                                kingdom.GetEmpire()?.RecordHistory(directContent: notice,
                                    actorId: kingdom.RulerPerson().Id, kingdomId: kingdom.id);
                                kingdom.RulerPerson().Note(notice);
                            }
                        }
                        else if (title != null)
                        {
                            if (kingdom != null && !kingdom.HasTakenAlliance())
                            {
                                List<KingdomTitle> transferred = PersonalUnionService.InheritTitlesAsUnion(kingdom,
                                    defeatedKingdom, new[] { title.id }, out List<long> mergeTitleIds);
                                transferred.AddRange(kingdom.InheritRealmTitles(defeatedKingdom, mergeTitleIds));
                                if (transferred.Contains(title))
                                    TranslateHelper.LogKingTakeTitle(kingdom, title);
                            }
                        }
                        return false;
                    }
                    break;
                case EmpireWarType.去帝号:
                    ImperialLegitimacyChallengeService.ResolveWar(pWar, pWinner);
                    break;
                case EmpireWarType.不奉诏:
                    VassalInvestitureService.ResolveDefianceWar(pWar, pWinner);
                    break;
                case EmpireWarType.逼冕:
                    RealmNamingSystem.ResolveCoerceWar(pWar, pWinner);
                    break;
                case EmpireWarType.革命战争:
                    RevolutionExportSystem.ResolveWar(pWar, pWinner);
                    break;
            }
            // 叛乱兵败、不奉诏平定：落到朝廷手里的首领按律论处(各项结局结算完之后，见 LawEvents)
            LawEvents.OnWarEnded(pWar, pWinner);
            WorldLog.logWarEnded(pWar);
        }
        return false;
    }
    public static void AfterWarStats(WarWindow __instance)
    {
        try
        {
            War war = SelectedMetas.selected_war;
            string goal = EmpireCraft.Scripts.GeneralSystems.WarGoalSystem.Describe(war);
            if (goal != null)
            {
                bool switchable = EmpireCraft.Scripts.GeneralSystems.WarGoalSystem.Switchable(war);
                string hint = switchable ? NeoModLoader.General.LM.Get("war_goal_switch_hint") : "";
                KeyValueField row = __instance.showStatRow("war_goal", goal + hint, "#E8BC55", pIconPath: "iconWar");
                // 点一下换一个目标(行从对象池复用，原版每次显示都会清掉 on_click_value)
                if (switchable && row != null)
                    row.on_click_value = () =>
                    {
                        EmpireCraft.Scripts.GeneralSystems.WarGoalSystem.Next(war);
                        row.value.text = EmpireCraft.Scripts.GeneralSystems.WarGoalSystem.Describe(war) +
                                         NeoModLoader.General.LM.Get("war_goal_switch_hint");
                    };
            }
            // 双方战时统帅(见 WarCommandSystem)
            foreach ((string id, Kingdom side) in new[] { ("war_commander_attackers", war?.main_attacker),
                         ("war_commander_defenders", war?.main_defender) })
            {
                EmpireCraft.Scripts.GeneralSystems.PersonView commander = EmpireCraft.Scripts.GeneralSystems.WarCommandSystem.CommanderPerson(side);
                if (commander.Alive && war != null && !war.hasEnded())
                    __instance.showStatRow(id, $"{EmpireCraft.Scripts.GeneralSystems.WarCommandSystem.TitleOf(side)} {commander.Name}",
                        "#D9B36A", pIconPath: "iconWar");
            }
            // 双方粮草官与军粮(见 LogisticsSystem)
            foreach ((string qmId, string foodId, Kingdom side) in new[]
                     {
                         ("war_quartermaster_attackers", "war_rations_attackers", war?.main_attacker),
                         ("war_quartermaster_defenders", "war_rations_defenders", war?.main_defender)
                     })
            {
                if (war == null || war.hasEnded() || side?.data == null) continue;
                Actor quartermaster = EmpireCraft.Scripts.GeneralSystems.WarCommandSystem.Quartermaster(side);
                if (quartermaster != null)
                    __instance.showStatRow(qmId,
                        $"{EmpireCraft.Scripts.GeneralSystems.WarCommandSystem.QuartermasterTitleOf(side)} {quartermaster.getName()}",
                        "#D9B36A", pIconPath: "iconWar");
                var sideData = side.GetOrCreate();
                if (sideData.war_food_need > 0f)
                    __instance.showStatRow(foodId, string.Format(NeoModLoader.General.LM.Get("war_rations_format"),
                        sideData.war_food_need.ToString("0.#"), sideData.war_food_short.ToString("0.#")),
                        sideData.war_food_short > 0f ? "#E8584F" : "#9BD27A", pIconPath: "iconWar");
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][开战目标] 战争窗口显示失败: {exception.Message}");
        }
    }

    public static void new_war(War __result)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__result)) return;
        if (__result == null) return;

        WarSituation.RecordParticipant(__result, __result.main_attacker);
        WarSituation.RecordParticipant(__result, __result.main_defender);
        try
        {
            WarOpening.OnWarStarted(__result);
            // 诸侯私战只许两家对打：不拉兄弟之国、姻亲(见 HolyRomanSystem.ContainedWar)
            bool contained = EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.ContainedWar(__result);
            if (!contained) EmpirePartitionSystem.OnWarStarted(__result);
            // 施行祭祀的攻方战前先卜(见 RitesSystem)
            RitesSystem.OnWarDeclared(__result);
            if (!contained) RoyalMarriageSystem.OnWarStarted(__result);
            // 保护约：原帝国攻打被保护者时保护人加入守方(见 HolyRomanSystem.Decline)
            if (!contained) EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.OnWarStarted(__result);
            // 两边各自没收对方在本国的公司(见 CompanySystem.OnWarStarted)
            CompanySystem.OnWarStarted(__result);
            SmoothBorders.RefreshWar(__result);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][分裂] 兄弟之国、姻亲之国援助失败: {exception.Message}");
        }
        // 原版按模板用 kingdom.name 生成战争名，改用地图铭牌上的国名
        if (__result.data != null)
            __result.data.name = WorldLogNamePatch.UseDisplayNames(__result.data.name,
                __result.main_attacker, __result.main_defender);
        // 华夏诸国打穿越政体：剿髡(见 TransmigrantSystem.NameWar)
        TransmigrantSystem.NameWar(__result);
        ExpandFeudalWar(__result);
        RecordWarDeclared(__result);
        DetachHostileTributaries(__result);
        if (!EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.ContainedWar(__result))
            WorldWarSystem.TryEscalate(__result, force: true);

        // 只“排队”，这里不再同步扫描全国人口/军队。
        QueueWarSideMobilization(__result, __result._list_attackers);
        QueueWarSideMobilization(__result, __result._list_defenders);

        QueueKingdomMobilizationOnce(__result, __result.getMainAttacker());
        QueueKingdomMobilizationOnce(__result, __result.getMainDefender());

        Kingdom aKingdom = __result.getMainAttacker();
        Kingdom dKingdom = __result.getMainDefender();

        if (aKingdom != null && aKingdom.IsEmpire())
        {
            Empire empire = aKingdom.GetEmpire();
        }

        if (dKingdom != null && dKingdom.IsEmpire())
        {
            Empire empire = dKingdom.GetEmpire();
        }
    }

    public static bool BeforeJoinAttackers(War __instance, Kingdom pKingdom, ref bool __state)
    {
        return __state = CanJoinWarSide(__instance, pKingdom, attackers: true);
    }

    public static bool BeforeJoinDefenders(War __instance, Kingdom pKingdom, ref bool __state)
    {
        return __state = CanJoinWarSide(__instance, pKingdom, attackers: false);
    }

    public static bool CanJoinWarSide(War war, Kingdom kingdom, bool attackers)
    {
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(war)) return true;
        if (war?.data == null || kingdom?.data == null || kingdom.isRekt()) return false;
        // During creation the main defender is known before its first native join runs.
        if (attackers && !war.isTotalWar() && kingdom.id == war.data.main_defender ||
            !attackers && kingdom.id == war.data.main_attacker) return false;
        // Native joins only check the destination list; alliance auto-joining can otherwise
        // put one polity on both sides, even when feudal expansion itself filters correctly.
        var opposite = attackers ? war.data.list_defenders : war.data.list_attackers;
        // 不站到自己宗主、自己殖民地的对面(见 ColonySystem)
        if (ColonySystem.JoinsAgainstKin(war, kingdom, attackers)) return false;
        // 穿越政权伪装期间打某省，朝廷本部和别的省不掺和(见 TransmigrantSystem.DisguiseStaysOut)
        if (TransmigrantSystem.DisguiseStaysOut(war, kingdom)) return false;
        return opposite?.Contains(kingdom.id) != true;
    }

    // 同一个 Postfix 兼容 joinAttackers(Kingdom) / joinDefenders(Kingdom)。
    public static void join_war_side(War __instance, Kingdom pKingdom, bool __state)
    {
        if (!__state) return;
        if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(__instance)) return;

        WarSituation.RecordParticipant(__instance, pKingdom);
        WarChronicle.Joined(__instance, pKingdom);
        ExpandFeudalWar(__instance);
        CaptureWarRoyalHouses(__instance);
        DetachHostileTributaries(__instance);
        if (!EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.ContainedWar(__instance))
            WorldWarSystem.TryEscalate(__instance, force: true);

        QueueKingdomMobilizationOnce(__instance, pKingdom);
    }

    // 诸侯私战不扩封建附庸、共主领国(见 HolyRomanSystem.ContainedWar)
    private static void ExpandFeudalWar(War war)
    {
        if (war?.getAsset() != WarTypeLibrary.normal || EmpireCraft.Scripts.GeneralSystems.HolyRomanSystem.ContainedWar(war) ||
            !_expandingFeudalWars.Add(war)) return;
        try { FeudalVassalService.ExpandWar(war); }
        finally { _expandingFeudalWars.Remove(war); }
    }

    private static void QueueWarSideMobilization(
        War war,
        IEnumerable<Kingdom> side)
    {
        if (war == null || side == null)
            return;

        foreach (Kingdom kingdom in side)
        {
            QueueKingdomMobilizationOnce(war, kingdom);
        }
    }

    private static void QueueKingdomMobilizationOnce(
        War war,
        Kingdom kingdom)
    {
        if (war == null ||
            kingdom == null ||
            kingdom.isRekt())
        {
            return;
        }

        if (!_warMobilizedKingdoms.TryGetValue(
                war,
                out HashSet<long> mobilized))
        {
            mobilized = new HashSet<long>();
            _warMobilizedKingdoms[war] = mobilized;
        }

        if (!mobilized.Add(kingdom.id))
            return;

        // 1. 原有 Warrior 马上进入“分帧出征队列”。
        EmpireCraftActorCheckWarriorMove
            .QueueKingdomMobilizationOnWarStart(kingdom);

        // 2. 缺少的 Warrior 进入“分帧征兵队列”。
        // 每征出一个新兵，它会自动追加到上面的移动队列。
        EmpireCraftActorCheckWarrior
            .QueueWarStartFill(kingdom);
    }

    private static void CaptureWarRoyalHouses(War war)
    {
        if (war == null || war.getMainAttacker() == null || war.getMainDefender() == null) return;
        WarExtraData extra = war.GetOrCreate();
        extra.attacker_empire_houses ??= new List<DefeatedEmpireHouse>();
        extra.defender_empire_houses ??= new List<DefeatedEmpireHouse>();
        CaptureSideRoyalHouses(war._list_attackers, extra.attacker_empire_houses);
        CaptureSideRoyalHouses(war._list_defenders, extra.defender_empire_houses);
        extra.royal_houses_recorded = true;
    }

    private static void CaptureSideRoyalHouses(IEnumerable<Kingdom> side, List<DefeatedEmpireHouse> houses)
    {
        if (side == null) return;
        foreach (Kingdom kingdom in side)
        {
            Empire empire = kingdom?.GetEmpire();
            // A provincial war alone is not proof that its entire empire was defeated.
            if (empire == null || empire.CoreKingdom != kingdom || empire.IsArchived()) continue;
            long emperorId = empire.EmperorPerson.Id;
            long clanId = empire.EmpireSpecificClan?.id ?? -1L;
            if (houses.Any(h => h != null && h.empire_id == empire.id &&
                h.emperor_id == emperorId && h.royal_clan_id == clanId)) continue;
            houses.Add(new DefeatedEmpireHouse
            {
                empire_id = empire.id, emperor_id = emperorId, royal_clan_id = clanId
            });
        }
    }

    private static void RememberDefeatedWarHouses(War war, WarWinner winner)
    {
        if (winner != WarWinner.Attackers && winner != WarWinner.Defenders) return;
        WarExtraData extra = war.GetOrCreate();
        var winners = winner == WarWinner.Attackers ? extra.attacker_empire_houses : extra.defender_empire_houses;
        var defeated = winner == WarWinner.Attackers ? extra.defender_empire_houses : extra.attacker_empire_houses;
        var winningSide = winner == WarWinner.Attackers ? war._list_attackers : war._list_defenders;
        var winningIds = new HashSet<long>(winners.Where(h => h != null).Select(h => h.empire_id));
        foreach (long empireId in winningIds)
        {
            Empire empire = ModClass.EMPIRE_MANAGER.get(empireId);
            if (empire == null || empire.IsArchived() || empire.isRekt() ||
                !winningSide.Contains(empire.CoreKingdom)) continue;
            foreach (DefeatedEmpireHouse house in defeated)
            {
                if (house != null && !winningIds.Contains(house.empire_id) && WasSovereign(house))
                    empire.RememberDefeatedEmpireHouse(house);
            }
        }
    }

    // 打败的那一朝做过天下共主才记作安乐公人选：割据称帝、叛乱自立的不封(见 MandateLedger)
    private static bool WasSovereign(DefeatedEmpireHouse house)
    {
        Empire fallen = ModClass.EMPIRE_MANAGER.get(house.empire_id);
        return EmpireCraft.Scripts.GeneralSystems.TianxiaSystem.WasSovereign(
            new[] { fallen?.CoreKingdom?.id ?? -1L, fallen?.data?.last_core_kingdom_id ?? -1L },
            house.royal_clan_id > 0 ? SpecificClanManager.Get(house.royal_clan_id) : fallen?.EmpireSpecificClan);
    }

    private static void DetachHostileTributaries(War war)
    {
        if (war == null || war.hasEnded()) return;
        DetachTributariesOnSide(war._list_attackers, war._list_defenders);
        DetachTributariesOnSide(war._list_defenders, war._list_attackers);
    }

    private static void DetachTributariesOnSide(IEnumerable<Kingdom> tributarySide, IEnumerable<Kingdom> enemySide)
    {
        if (tributarySide == null || enemySide == null) return;
        foreach (Kingdom tributary in tributarySide)
        {
            if (tributary == null || tributary.isRekt() || !tributary.HasTakenAlliance()) continue;
            Empire overlord = tributary.GetTakenAllianceEmpire();
            if (overlord == null || overlord.IsArchived())
            {
                tributary.RemoveTakenAlliance();
                continue;
            }

            foreach (Kingdom enemy in enemySide)
            {
                if (enemy == null || enemy.isRekt()) continue;
                if (enemy == overlord.CoreKingdom || enemy.GetEmpire() == overlord)
                {
                    tributary.RemoveTakenAlliance();
                    break;
                }
            }
        }
    }

    private static void RecordWarDeclared(War war)
    {
        if (war == null || war.hasEnded()) return;
        WarExtraData extraData = war.GetOrCreate();
        if (!extraData.royal_houses_recorded) CaptureWarRoyalHouses(war);
        if (extraData.history_declaration_recorded) return;
        if (war.getMainAttacker() == null || war.getMainDefender() == null) return;

        extraData.history_declaration_recorded = true;
        RecordWarHistory(war, EmpireHistoryType.war_declared_history);
    }

    private static void RecordWarEnded(War war, WarWinner winner)
    {
        if (war == null) return;
        WarExtraData extraData = war.GetOrCreate();
        if (extraData.history_end_recorded) return;

        extraData.history_end_recorded = true;
        EmpireHistoryType historyType = winner switch
        {
            WarWinner.Attackers => EmpireHistoryType.war_ended_attacker_victory_history,
            WarWinner.Defenders => EmpireHistoryType.war_ended_defender_victory_history,
            _ => EmpireHistoryType.war_ended_peace_history
        };
        RecordWarHistory(war, historyType);
    }

    private static void RecordWarHistory(War war, EmpireHistoryType historyType)
    {
        Kingdom mainAttacker = war.getMainAttacker();
        Kingdom mainDefender = war.getMainDefender();
        if (mainAttacker == null || mainDefender == null) return;

        var recordInfo = new Dictionary<string, string>
        {
            ["attacker"] = GetPolityHistoryName(mainAttacker),
            ["defender"] = GetPolityHistoryName(mainDefender),
            ["type"] = GetWarHistoryType(war)
        };
        long attackerLeader = GetSideLeader(war._list_attackers, mainAttacker);
        long defenderLeader = GetSideLeader(war._list_defenders, mainDefender);
        var recordedEmpires = new HashSet<long>();
        RecordWarHistoryForSide(war._list_attackers, recordInfo, defenderLeader, mainDefender, historyType,
            recordedEmpires);
        RecordWarHistoryForSide(war._list_defenders, recordInfo, attackerLeader, mainAttacker, historyType,
            recordedEmpires);
    }

    private static void RecordWarHistoryForSide(IEnumerable<Kingdom> side, Dictionary<string, string> recordInfo,
        long enemyLeader, Kingdom enemyKingdom, EmpireHistoryType historyType, HashSet<long> recordedEmpires)
    {
        if (side == null) return;
        foreach (Kingdom kingdom in side)
        {
            if (kingdom == null || kingdom.isRekt()) continue;
            Empire empire = kingdom.GetEmpire();
            if (empire == null || empire.IsArchived() || empire.isRekt() || !recordedEmpires.Add(empire.id)) continue;
            empire.RecordHistory(historyType, recordInfo, actorId: enemyLeader,
                kingdomId: enemyKingdom?.id ?? -1L);
        }
    }

    // 史书记的"对方之主"(人物编号，没有为 -1)
    private static long GetSideLeader(IEnumerable<Kingdom> side, Kingdom preferredKingdom)
    {
        long preferredLeader = GetKingdomLeader(preferredKingdom);
        if (preferredLeader > 0) return preferredLeader;
        if (side == null) return -1L;
        foreach (Kingdom kingdom in side)
        {
            long leader = GetKingdomLeader(kingdom);
            if (leader > 0) return leader;
        }
        return -1L;
    }

    // 君主；无君时都城或任一城的城主(按人认：纯净地图下城主多是纯数据人，原版 City.leader 留空，见 CityLeaders)
    private static long GetKingdomLeader(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return -1L;
        PersonView ruler = kingdom.RulerPerson();
        if (ruler.Exists) return ruler.Id;
        PersonView leader = kingdom.capital.LeaderPerson();
        if (leader.Exists) return leader.Id;
        if (kingdom.cities == null) return -1L;
        foreach (City city in kingdom.cities)
        {
            leader = city.LeaderPerson();
            if (leader.Exists) return leader.Id;
        }
        return -1L;
    }

    private static string GetPolityHistoryName(Kingdom kingdom)
    {
        // 只有中央才用朝代名；成员国用自己的国名(以前成员国也写成朝代名，朝廷讨封国就成了"梁朝向梁朝宣战"，群友 2026-12-12)
        Empire empire = kingdom?.GetEmpire();
        string name = empire != null && empire.CoreKingdom == kingdom ? empire.GetEmpireFullName() : null;
        if (!string.IsNullOrWhiteSpace(name)) return name;
        name = kingdom?.GetKingdomFullName();
        return string.IsNullOrWhiteSpace(name) ? kingdom?.name ?? "" : name;
    }

    private static string GetWarHistoryType(War war)
    {
        EmpireWarType type = war.GetEmpireWarType();
        if (type != EmpireWarType.None)
        {
            string localizedType = LocalizedTextManager.getText(type.ToString());
            if (!string.IsNullOrWhiteSpace(localizedType) && localizedType != type.ToString()) return localizedType;
            return type.ToString();
        }

        return string.IsNullOrWhiteSpace(war.data?.name) ? LM.Get("war_kind_plain") : war.data.name;
    }
}
