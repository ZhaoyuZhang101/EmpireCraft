using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 转移矛盾(用户 2026-12-24 "这样子一旦一个国家低到一定程度就会强行开战""历史上也是这样子的相当于矛盾转移")：
// 群雄割据时，一国积弊太深、或帝国正统太低(线在 UnifyMeritRules.json)，内里压不住了，就对天下里接壤的一家强行开统一战争，
// 靠打胜仗消积弊、长正统(见 UnifyMerit)。
//   · 不必够得上问鼎、称雄，国库空也打，停战年限也不守；欠饷、死战、手上已有外战、正集结别的仗的不打——那是送死；
//   · 同盟、姻亲、朝贡这些名分照旧守；挑国力最弱的一家，自己的国力不到对方几成的不碰；隔几年才能再来一次；
//   · 统一者、有得兼并的霸主本来月月开战，不另开，只是撑不住时不再等国库(见 Declare、DeclareSway)；
//   · 游牧另有以战养乱(见 NomadRaidSystem)；西方之国、部落、周制、依附于人的不打。
// 年结收尾时排队，一家一段(见 YearStepOnce)
public static partial class UnificationSystem
{
    private static readonly Queue<(Realm realm, Kingdom kingdom)> YearDivert = new();

    // 天下无主，或共主的朝廷已成霸府时局(号令不行)
    private static bool Lordless(EmpireCore lead) => TianxiaSystem.Holder(lead) is not { } holder || HegemonCourt.Active(holder.GetEmpire());

    // 转移矛盾开的统一战争：对方还是定策时那一家，还在同一个天下，天下还没有主
    private static bool IsDivertWar(War war, Kingdom attacker, Kingdom defender)
    {
        if (war.GetEmpireWarType() != EmpireWarType.统一) return false;
        Kingdom core = Sovereign(attacker), foe = Sovereign(defender);
        return Alive(core) && Alive(foe) && core.GetOrCreate().unify_merit is { } state && state.divert_target == foe.id &&
               SameRealm(core, foe) && Lordless(TianxiaSystem.LeadOf(core.capital));
    }

    private static bool MayDivert(Kingdom kingdom)
    {
        if (!Alive(kingdom) || Sovereign(kingdom) != kingdom || kingdom.GetOrCreate().unify_since >= 0d || IsNomad(kingdom) ||
            WesternRealm.NoHegemony(kingdom) || TribalFissionService.IsTribal(kingdom) || Exempt(kingdom) || WarlordEraSystem.Dependent(kingdom) ||
            SwayPrey.TryGetValue(kingdom.id, out List<Kingdom> prey) && prey.Count > 0) return false;
        UnifyMeritRules rules = UnifyMeritRules.Config;
        if (WarSituation.SideCities(kingdom) < rules.divert_cities) return false;
        double at = kingdom.GetOrCreate().unify_merit?.divert_at ?? -1d;
        if (at >= 0d && World.world.getCurWorldTime() >= at && Date.getYearsSince(at) < rules.divert_years) return false;
        return UnifyMerit.Pressed(kingdom);
    }

    private static void QueueDiversions(List<Realm> realms)
    {
        YearDivert.Clear();
        if (!UnifyMeritRules.Config.divert) return;
        foreach (Realm realm in realms)
        {
            if (!Lordless(realm.lead)) continue;
            foreach (Kingdom member in realm.members)
                if (realm.IsHome(member) && MayDivert(member)) YearDivert.Enqueue((realm, member));
        }
        // 手上转移矛盾的仗没有战线、久攻不下的罢兵(统一者、霸主月结里自己罢，见 EndIdleWars)
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
            if (Alive(kingdom) && kingdom.GetOrCreate().unify_merit is { divert_target: >= 0L } && kingdom.GetOrCreate().unify_since < 0d &&
                !Swaying(kingdom)) EndIdleWars(kingdom);
    }

    private static void Divert(Realm realm, Kingdom kingdom)
    {
        // 排着队的几帧里可能已经变了
        if (!MayDivert(kingdom)) return;
        if (CorpsSystem.Unpaid(kingdom) || WarMuster.Mustering(kingdom) || WarGoalSystem.FightingForSurvival(kingdom, seriousOnly: true) ||
            kingdom.getWars().Any(war => war?.data != null && !war.hasEnded() && !WarGoalSystem.IsRevolt(war))) return;
        double ours = WarSituation.Power(kingdom);
        foreach ((Kingdom target, double theirs) in Opponents(kingdom, realm).Where(rival => Alive(rival) && Sovereign(rival) == rival)
                     .Select(rival => (rival, WarSituation.Power(rival))).OrderBy(pair => pair.Item2).ToList())
        {
            if (!UnifyMeritRules.Config.Beatable(ours, theirs)) return;
            if (Shunned(kingdom, target) || !Borders(kingdom, target) || !SameRealm(kingdom, target) ||
                !WarGate.CanDeclare(kingdom, target, powerChecked: true, ignoreTruce: true)) continue;
            UnifyMeritState state = UnifyMerit.StateOf(kingdom);
            (double at, long before) = (state.divert_at, state.divert_target);
            // 先记下再开战：不集结的当场就开，开战那一刻就要认得这是统一战争
            state.divert_at = World.world.getCurWorldTime();
            state.divert_target = target.id;
            void Begun(War war)
            {
                war.SetEmpireWarType(EmpireWarType.统一);
                WarGoalSystem.Preset(war, CasteSystem.Spare(kingdom, target, WarGoal.吞并));
                Record(kingdom, "unify_divert_history", kingdom.GetKingdomName(), target.GetKingdomName());
            }
            if (!WarMuster.Declare(kingdom, target, EmpireWarType.统一, CasteSystem.Spare(kingdom, target, WarGoal.吞并), after: Begun, gate: WarMuster.Gate.Forced))
            {
                (state.divert_at, state.divert_target) = (at, before);
                continue;
            }
            Empire empire = kingdom.GetEmpire();
            LogService.LogInfo($"[EmpireCraft][转移矛盾] {realm.line}：{kingdom.GetKingdomName()} 积弊{(empire != null ? DynasticCycleSystem.GetPressure(empire) : RealmStrain.Of(kingdom)):0}" +
                               $"{(empire != null ? $"、正统{empire.Legitimacy}" : "")}，强行伐 {target.GetKingdomName()}(国力 {ours:0} 对 {theirs:0})");
            return;
        }
    }
}
