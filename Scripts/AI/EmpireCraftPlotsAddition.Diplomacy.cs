using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.AI;

// 君主的外交三谋(2026-12-02，谋划按人记第 7 期第 2 步；见 Docs/virtual-people-phase7-2026-12-01.md「7.2 谋划」)：
// 顶替原版照跑的三项(new_war 对独立国、attacker_stop_war、alliance_destroy)，并进模组谋划——按人记、天平发起、月推进，发起人不要求实体。
// 规则数值是模组自己的(意思与原版相近)，结果调国家级的现成入口：
//   · 宣战(kingdom_declare_war)：独立王国(不在帝国里、没有宗主)的君主谋划对外开战。国要不要打(原版 isWarNeeded)、挑谁打
//     (原版挑目标，经 WarTargetPatch 改成只挑近邻、先收法理、避开 WarGate.Forbidden 的关系，「禁止AI宣战」时挑不出)；
//     办满等大军陈兵边境(WarReadinessSystem.Hold，见 CityPopulationSystem.WarPlots)，再开一场原版普通战争
//     (开战总入口 WarReachPatch 再过远近与「禁止AI宣战」两道闸，开战目标由 WarGoalSystem 定)。
//     帝国、帝国成员、附庸、周室诸侯走模组的 empirecraft_war(EmpireCraftPlotsAddition)，不在这里。
//     两项开战在天平上太平时有"厉兵秣马"的推力、验条件不合不冷却(见 DecisionScale.DeclaresWar)，开战频率与原版 new_war 相近；
//   · 攻方议和(kingdom_offer_peace)：主攻方的君主在相持多年的仗里罢战议和——仗打满原版的年限(至少过最短战期)、攻方兵力两倍以上
//     却一年来两边都没新得城池。办成只给白和(原版攻方议和就是白和；审查 12-02"守方没答应的条款攻方可以单方面拿到")：
//     上议和台的仗签一纸两边都不出条件的和约(PeaceTable.SignDeal)，不走折中撮合，攻方占着的城不算筹码，占领随停战撤回；
//     不上台子的仗(叛乱、独立这类各有收场)直接以议和收场。与议和台分工：议和台每年替两国谈(两国都肯才签，谈不拢攻方可赔款罢兵)，
//     这一项是攻方不要对方点头、单方面收兵的那条路，所以什么也拿不到；
//     统一战争、法统内战、开国雄主之战、剧本点名的仗、全面战争照议和台的规矩打到底，劫掠抢够就退，都不由这里收场；
//   · 退盟(kingdom_leave_alliance)：独霸天下的同盟里，最强或次强之国的君主退出同盟；退后剩下的仍独霸天下(国力两倍于盟外)
//     就照原版整个解散，剩不足两国的也解散。
//     模组机制结的同盟(共主联盟、城邦同盟、反帝同盟……，见 ModAllianceService)与神力强制结成的不由这里退。
// 登记：ModClass 在 EmpireCraftPlotsAddition.init 之后调 Register(决议系统进世界后才接手定义)。
public static class DiplomacySchemes
{
    public const string DeclareWar = "kingdom_declare_war", OfferPeace = "kingdom_offer_peace", LeaveAlliance = "kingdom_leave_alliance";

    // 宣战：君主本人的门槛(原版：等级 3、武略 6、国家声望 50；资望档见 DecisionSystem.Standing)，无小人模式下免(见 RulerFit)
    internal const int WarStanding = 3, WarWarfare = 6, WarRealmRenown = 50;
    // 攻方议和：攻方兵力至少是守方的几倍(原版同)；仗要打满的年数取原版 SimGlobals.minimum_age_before_war_stop 与最短战期里大的
    private const float PeaceStrength = 2f;
    // 退盟：入盟与结盟都满这么多年(原版同)，同盟国力至少是盟外各国合计的几倍(原版同)
    private const int AllianceYears = 10;
    private const float AllianceDominance = 2f;

    public static void Register()
    {
        DecisionSystem.Define(AddPlot(new PlotAsset
        {
            id = DeclareWar,
            path_icon = "plots/icons/plot_new_war",
            group_id = DecisionSystem.Group,
            is_basic_plot = true,
            money_cost = 10,
            // 君主本人的门槛在条件里判(无小人模式免)，这里不设，免得天平先拦下
            min_warfare = 0,
            can_be_done_by_king = true,
            check_target_kingdom = true,
            requires_diplomacy = true
        }), Guarded(DeclareWar, new SchemeDef
        {
            Aims = WarAims,
            Possible = WarPossible,
            Forcible = ctx => Independent(ctx) is Kingdom realm && AimWar(ctx, realm),
            Begin = ctx => ctx.TargetKingdom != null || Independent(ctx) is Kingdom realm && AimWar(ctx, realm),
            Continue = WarContinues,
            Execute = DeclareWarNow
        }));
        DecisionSystem.Define(AddPlot(new PlotAsset
        {
            id = OfferPeace,
            path_icon = "plots/icons/plot_stop_war",
            group_id = DecisionSystem.Group,
            is_basic_plot = true,
            min_level = 2,
            money_cost = 20,
            can_be_done_by_king = true,
            check_target_war = true,
            requires_diplomacy = true
        }), Guarded(OfferPeace, new SchemeDef
        {
            Possible = ctx => AimPeace(ctx, stalled: true),
            // 上帝强令：不看相持，主攻方能收场的仗就行
            Forcible = ctx => AimPeace(ctx, stalled: false),
            Begin = ctx => ctx.TargetWar != null || AimPeace(ctx, stalled: false),
            Continue = ctx => ctx.RulesRealm && Stoppable(ctx.TargetWar, ctx.Realm),
            Execute = MakePeace
        }));
        DecisionSystem.Define(AddPlot(new PlotAsset
        {
            id = LeaveAlliance,
            path_icon = "plots/icons/plot_alliance_destroy",
            group_id = DecisionSystem.Group,
            is_basic_plot = true,
            min_level = 3,
            money_cost = 15,
            can_be_done_by_king = true,
            check_target_alliance = true,
            requires_diplomacy = true
        }), Guarded(LeaveAlliance, new SchemeDef
        {
            Possible = LeavePossible,
            // 上帝强令：不看是不是独霸天下
            Forcible = ctx => (ctx.TargetAlliance = Leavable(ctx)) != null,
            Begin = ctx => ctx.TargetAlliance != null || (ctx.TargetAlliance = Leavable(ctx)) != null,
            Continue = ctx => Leavable(ctx) is Alliance alliance && alliance == ctx.TargetAlliance,
            Execute = Leave
        }));
    }

    #region 宣战

    // 发起人是独立王国之主(帝国、帝国成员、附庸走 empirecraft_war)
    private static Kingdom Independent(SchemeContext ctx)
    {
#if EC_SERVER
        // 独立核心没有原版挑宣战对象(DiplomacyHelpers.getWarTarget 是占位)：独立王国由 empirecraft_war 接(原版宣战不可用的那一支)
        return null;
#else
        Kingdom realm = ctx.RulesRealm ? ctx.Realm : null;
        return realm != null && EmpireCraftPlotsAddition.UsesVanillaWarPlot(realm.IsEmpire(), realm.IsInEmpire(),
            FeudalVassalService.GetOverlord(realm) != null) ? realm : null;
#endif
    }

    private static bool WarPossible(SchemeContext ctx)
    {
        Kingdom realm = Independent(ctx);
        if (realm == null || DiplomacyLaws.WarBlocked || !RulerFit(ctx.Person, realm)) return false;
        if (!DiplomacyHelpers.isWarNeeded(realm) || Peaceable(ctx, realm) || AllyPlotting(realm)) return false;
        return AimWar(ctx, realm);
    }

    // 君主本人的门槛：无小人模式下能自己开战的国不看(君主多是从人口里新补的，武略等级几十年过不了，缘由见
    // EmpireCraftPlotsAddition.SkipsWarPlotRulerGate)；有小人时照原版看资望、武略、国家声望
    internal static bool SkipsRulerGate(PersonView person) =>
        person.Body != null ? EmpireCraftPlotsAddition.SkipsWarPlotRulerGate(person.Body) : CityPopulationSystem.AbstractPopulationEnabled;

    internal static bool RulerFit(PersonView person, Kingdom realm) =>
        SkipsRulerGate(person) || DecisionSystem.Standing(person) >= WarStanding && person.Stat("warfare") >= WarWarfare &&
        realm.getRenown() >= WarRealmRenown;

    // 好和平的君主与文化不打
    private static bool Peaceable(SchemeContext ctx, Kingdom realm)
    {
        Culture culture = ctx.Body != null ? ctx.Body.culture : realm.culture;
        return culture != null && culture.hasTrait("serenity_now") || ctx.Person.HasTrait("pacifist");
    }

    // 盟友的君主已在谋划开战：同盟一回只起一场
    private static bool AllyPlotting(Kingdom realm)
    {
        if (!realm.hasAlliance()) return false;
        foreach (Kingdom ally in realm.getAlliance().kingdoms_hashset)
        {
            PersonView king = ally == realm || ally == null ? default : ally.RulerPerson();
            if (king.Exists && (Schemes.Running(king, DeclareWar) || Schemes.Running(king, "empirecraft_war"))) return true;
        }
        return false;
    }

    // 能对谁宣战(亲自发起时点对象)：同 WarGate 的闸门，走得到的；强弱、好感由点的人自己掂量
    private static bool CanAimWar(Kingdom realm, Kingdom target) =>
        realm?.capital != null && target?.capital != null && target.hasCities() &&
        target.getAge() >= SimGlobals.m.minimum_kingdom_age_for_attack && realm.capital.reachableFrom(target.capital) &&
        WarGate.CanDeclare(realm, target);

    private static IEnumerable<Kingdom> WarAims(SchemeContext ctx)
    {
        Kingdom realm = Independent(ctx);
        if (realm == null) return Enumerable.Empty<Kingdom>();
        using ListPool<Kingdom> neutral = World.world.wars.getNeutralKingdoms(realm);
        return neutral.Where(target => CanAimWar(realm, target)).OrderBy(target => Kingdom.distanceBetweenKingdom(realm, target)).ToList();
    }

    private static bool AimWar(SchemeContext ctx, Kingdom realm)
    {
        if (ctx.TargetKingdom != null && CanAimWar(realm, ctx.TargetKingdom)) return true;
        Kingdom target = DiplomacyHelpers.getWarTarget(realm);
        if (target?.data == null) return false;
        ctx.TargetKingdom = target;
        return true;
    }

    // 谋划期间(动员、陈兵边境要几个月)结成同盟或不该打的关系(联姻、共事、统一战线……，见 WarGate.Forbidden)、国不再要打仗就作罢
    private static bool WarContinues(SchemeContext ctx)
    {
        Kingdom realm = Independent(ctx), target = ctx.TargetKingdom;
        if (realm == null || target?.data == null || !target.isAlive() || DiplomacyLaws.WarBlocked) return false;
        if (realm.hasAlliance() && realm.getAlliance() == target.getAlliance()) return false;
        return DiplomacyHelpers.isWarNeeded(realm) && !WarGate.Forbidden(realm, target);
    }

    private static bool DeclareWarNow(SchemeContext ctx)
    {
        Kingdom realm = Independent(ctx), target = ctx.TargetKingdom;
        if (realm == null || target?.data == null || !target.isAlive() || WarGate.Forbidden(realm, target) || World.world?.diplomacy == null)
            return false;
        return World.world.diplomacy.startWar(realm, target, WarTypeLibrary.normal) != null;
    }

    #endregion

    #region 攻方议和

    // 挑一场本国为主攻方、能收场的仗(stalled：还要相持)；守方记作目标国
    private static bool AimPeace(SchemeContext ctx, bool stalled)
    {
        Kingdom realm = ctx.RulesRealm ? ctx.Realm : null;
        if (realm == null || !realm.hasEnemies()) return false;
        foreach (War war in realm.getWars())
        {
            if (!Stoppable(war, realm) || stalled && !Stalled(war)) continue;
            ctx.TargetWar = war;
            ctx.TargetKingdom = war.main_defender;
            return true;
        }
        return false;
    }

    // 主攻方能出面议和的仗：本国是主攻方；征服、叛乱、起事之仗可以(同原版能以谋划收场的几类)，全面战争、挑拨之战不行；
    // 打到底的仗不在此列(同议和台 PeaceTable.Talks)；劫掠之战抢够就退，有自己的收场(见 NomadRaidSystem)
    private static bool Stoppable(War war, Kingdom realm)
    {
        if (war?.data == null || realm == null || !war.isAlive() || war.hasEnded() || war.main_attacker != realm) return false;
        WarTypeAsset type = war.getAsset();
        if (type == null || type.total_war || type == WarTypeLibrary.whisper_of_war) return false;
        if (war.GetEmpireWarType() == EmpireCraft.Scripts.Enums.EmpireWarType.劫掠) return false;
        if (war.GetOrCreate().scripted_war || war.isTotalWar()) return false;
        return !WarlordEraSystem.IsCivilWar(war) && !RulerTraitSystem.IsFounderUnificationWar(war) && !UnificationSystem.IsUnificationWar(war);
    }

    // 相持：仗打满年限，攻方兵力两倍以上，一年来(上回议和台谈过以来；还没谈过的按开战以来)两边都没新得城池
    private static bool Stalled(War war)
    {
        float years = Math.Max(WarPeaceRules.MinWarYears, SimGlobals.m?.minimum_age_before_war_stop ?? 0);
        if (WarSituation.WarYears(war) <= years) return false;
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        if (attacker?.data == null || defender?.data == null || attacker.isRekt() || defender.isRekt()) return false;
        // StrengthRatio(a, b) 给的是 b / a：这里是攻方比守方
        if (WarSituation.StrengthRatio(defender, attacker) < PeaceStrength) return false;
        return PeaceTermRules.Momentum(war, true, PeaceTermRules.LeverageOf(war, true)) <= 0 &&
               PeaceTermRules.Momentum(war, false, PeaceTermRules.LeverageOf(war, false)) <= 0;
    }

    // 白和收场(最短战期没满的照旧拦下，见 WarPeaceRules)：上议和台的仗签一纸空约——两边都不出条件，
    // 不经 PeaceTable.Conclude 的折中撮合(那里攻方占着的城算筹码)；不上台子的仗没有和约条款，直接以议和收场
    private static bool MakePeace(SchemeContext ctx)
    {
        War war = ctx.TargetWar;
        if (!ctx.RulesRealm || !Stoppable(war, ctx.Realm) || World.world?.wars == null) return false;
        if (PeaceTable.Usable(war)) return PeaceTable.SignDeal(war, new PeaceDeal(), null);
        World.world.wars.endWar(war, WarWinner.Peace);
        return war.hasEnded();
    }

    #endregion

    #region 退盟

    // 能退的同盟：本国之主、在盟里；神力强制结成的、模组机制结的(各有各的去留，见 ModAllianceService)不由这里退
    private static Alliance Leavable(SchemeContext ctx)
    {
        Kingdom realm = ctx.RulesRealm ? ctx.Realm : null;
        Alliance alliance = realm != null && realm.hasAlliance() ? realm.getAlliance() : null;
        return alliance != null && alliance.isAlive() && !alliance.isForcedType() && !ModAllianceService.IsModAlliance(alliance) ? alliance : null;
    }

    // 独霸天下的同盟(国力两倍于盟外各国合计、天下最强之国在盟里)，本国是天下最强或次强、不在打仗，入盟结盟都满十年
    private static bool LeavePossible(SchemeContext ctx)
    {
        Alliance alliance = Leavable(ctx);
        Kingdom realm = ctx.Realm;
        if (alliance == null || realm.hasEnemies() || !realm.isSupreme() && !realm.isSecondBest()) return false;
        if (Date.getYearsSince(alliance.data.timestamp_member_joined) < AllianceYears || alliance.getAge() < AllianceYears) return false;
        if (!alliance.kingdoms_hashset.Any(member => member != null && member.isSupreme()) || !Dominates(alliance)) return false;
        ctx.TargetAlliance = alliance;
        return true;
    }

    // 同盟国力至少是盟外各国合计的 AllianceDominance 倍(原版同)
    private static bool Dominates(Alliance alliance)
    {
        float outside = 0f;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom != null && kingdom.getAlliance() != alliance) outside += kingdom.power;
        return alliance.power >= outside * AllianceDominance;
    }

    private static bool Leave(SchemeContext ctx)
    {
        Alliance alliance = Leavable(ctx);
        Kingdom realm = ctx.Realm;
        if (alliance == null || alliance != ctx.TargetAlliance) return false;
        string name = alliance.name;
        alliance.leave(realm);
        if (realm.getAlliance() == alliance) return false;
        // 剩不足两国的、退后仍独霸天下的(照原版"解散同盟")就此解散
        if (alliance.isAlive() && (alliance.kingdoms_hashset.Count < 2 || Dominates(alliance))) World.world.alliances.dissolveAlliance(alliance);
        TranslateHelper.LogEventMessage(string.Format(LM.Get("kingdom_leave_alliance_history"), realm.GetKingdomName(), name), realm);
        return true;
    }

    #endregion

    #region 登记的公用件

    // 登记一项定义：同名的旧定义(还没删掉的)先拿掉，免得库里两份(原版 add 同名会报重复)
    internal static PlotAsset AddPlot(PlotAsset asset)
    {
        PlotsLibrary library = AssetManager.plots_library;
        if (library.dict.TryGetValue(asset.id, out PlotAsset old))
        {
            library.list.Remove(old);
            library.basic_plots.Remove(old);
            library.dict.Remove(asset.id);
        }
        return library.add(asset);
    }

    // 委托出错只记一笔、当作不成(原版谋划窗口经 PlotAsset 的桥直接调，见 DecisionSystem.Define)
    internal static SchemeDef Guarded(string id, SchemeDef def)
    {
        def.Possible = Guard(id, "条件", def.Possible);
        def.Forcible = Guard(id, "强令", def.Forcible);
        def.Begin = Guard(id, "发起", def.Begin);
        def.Continue = Guard(id, "复核", def.Continue);
        def.Execute = Guard(id, "施行", def.Execute);
        return def;
    }

    private static Func<SchemeContext, bool> Guard(string id, string stage, Func<SchemeContext, bool> body) =>
        body == null
            ? null
            : ctx =>
            {
                try
                {
                    return body(ctx);
                }
                catch (Exception exception)
                {
                    LogService.LogWarning($"[EmpireCraft][谋划] {id} {stage}出错: {exception.GetType().Name}: {exception.Message}");
                    return false;
                }
            };

    #endregion
}
