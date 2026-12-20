using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 输出革命(用户 2026-12-20 "还有输出革命呢"，选"持续输出+革命战争+反革命同盟")。
// 以前只有党纲诉求「输出革命」施行时结算一次(见 ClaimPolicySystem.ExportRevolution)、革命战争里同理念国家助战(见 RevolutionSystem.Intervene)。
// 现在革命政府、以及革命理念(社会主义一系、法西斯)一党执政立国不满 zeal_years 年的国家，把输出革命当常年国策：
//   · 资助：每年挑一个挨着的、理念相去甚远的邻国(君主国在先)，国库出钱给它的革命组织添力、工农添怨气；
//   · 志愿军：邻国正打革命战争、革命一方理念与本国相近时，按机会出兵助革命一方；
//   · 革命战争：兵力占优时按机会讨伐挨着的君主国，攻下都城即胜，败国推翻君主、照本国理念建立共和(见 ResolveWar)；
//   · 反革命同盟：革命战争打起来时，挨着两边、没在打仗的君主国按机会加入守方。
// 数值在 ModernRules.json revolution_export。
public static class RevolutionExportSystem
{
    private static RevolutionExportRules R => ModernRules.Config.revolution_export;
    private const float FarIdeology = 60f;

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    // 输出革命的国家
    public static bool Exports(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || !state.is_republic || empire.CoreKingdom == null || empire.isRekt() || empire.IsArchived() ||
            JuntaSystem.Active(empire) || WarlordEraSystem.Dependent(empire.CoreKingdom)) return false;
        if (GovernmentForm.Of(empire).Transition == GovTransition.Revolutionary) return true;
        PartyIdeology ideology = state.republic_ideology;
        bool zealous = IdeologyFamilies.IsSocialist(ideology) || ideology == PartyIdeology.Fascism;
        return zealous && RepublicSystem.IsOneParty(empire) && state.republic_since >= 0d &&
               Date.getYearsSince(state.republic_since) < R.zeal_years;
    }

    // 党纲诉求「输出革命」的冷却年数：常年输出的国家短，热忱过了的长(以前不设冷却，同一国两百年里一年半一提)
    public static int ClaimCooldown(Empire empire) =>
        empire != null && Exports(empire) ? Math.Max(1, R.claim_cooldown) : Math.Max(1, R.claim_cooldown_late);

    private static bool Monarchy(Empire empire) =>
        !RepublicSystem.IsRepublic(empire) && RegimeManager.IsMonarchy(empire.CoreKingdom?.GetRegime()?.type);

    private static IEnumerable<Empire> Neighbours(Empire empire) =>
        ModClass.EMPIRE_MANAGER.Where(other => other != null && other != empire && other.CoreKingdom?.data != null && !other.isRekt() &&
                                               !other.IsArchived() && !other.CoreKingdom.isRekt() && empire.IsNeighbourWith(other.CoreKingdom));

    // 每年(ConstitutionalEconomySystem 年结)
    public static void Yearly(Empire empire)
    {
        try
        {
            if (!Exports(empire)) return;
            ConstitutionalEconomyState state = State(empire);
            PartyIdeology ideology = state.republic_ideology;
            List<Empire> neighbours = Neighbours(empire).ToList();
            if (neighbours.Count == 0) return;
            Fund(empire, ideology, neighbours);
            Volunteer(empire, ideology, neighbours);
            Crusade(empire, neighbours);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][输出革命] 失败: {exception.Message}");
        }
    }

    // 资助对象：挨着的、理念相去甚远的邻国(君主国在先，革命组织弱的先)
    private static IEnumerable<Empire> FundCandidates(PartyIdeology ideology, IEnumerable<Empire> neighbours) => neighbours
        .Where(other => RevolutionSystem.Applies(other) &&
                        (Monarchy(other) || PartySystem.IdeologyDistance(IdeologyFamilies.StateIdeology(other), ideology) >= FarIdeology))
        .OrderByDescending(other => Monarchy(other) ? 1 : 0)
        .ThenBy(other => RevolutionSystem.Organization(other));

    private static void Fund(Empire empire, PartyIdeology ideology, List<Empire> neighbours)
    {
        Empire target = FundCandidates(ideology, neighbours).FirstOrDefault();
        if (target == null) return;
        int cost = ModernRules.Cost(empire, R.fund_cost);
        Kingdom core = empire.CoreKingdom;
        if (StateSettlementSystem.DiscretionaryFunds(core) < cost) return;
        core.SubMoney(cost, TreasuryCategory.Diplomacy);
        RevolutionSystem.ForeignSupport(target, R.fund_org, ideology);
        ClaimPolicySystem.AddGrievance(target, SocialClass.Labour, R.fund_grievance);
        ClaimPolicySystem.AddGrievance(target, SocialClass.Peasant, R.fund_grievance);
    }

    private static void Volunteer(Empire empire, PartyIdeology ideology, List<Empire> neighbours)
    {
        Kingdom core = empire.CoreKingdom;
        if (core.getWars().Any(war => war != null && !war.hasEnded())) return;
        foreach (Empire other in neighbours)
        {
            War war = RevolutionSystem.CurrentWar(other);
            if (war == null || war.hasKingdom(core)) continue;
            PartyIdeology cause = war.GetOrCreate().republic_revolution_ideology;
            if (PartySystem.IdeologyDistance(cause, ideology) > 30f || UnityEngine.Random.value >= R.volunteer_chance) continue;
            war.joinAttackers(core);
            if (!war.hasKingdom(core)) continue;
            EventRecorder.Record(other, string.Format(LM.Get("revolution_export_volunteer_history"), empire.GetEmpireFullName(),
                other.GetEmpireFullName()));
            return;
        }
    }

    private static void Crusade(Empire empire, List<Empire> neighbours)
    {
        Kingdom core = empire.CoreKingdom;
        if (UnityEngine.Random.value >= R.war_chance || core.getWars().Any(war => war != null && !war.hasEnded())) return;
        Empire target = neighbours.Where(other => CrusadeOk(empire, other)).OrderBy(other => other.GetNationalPower()).FirstOrDefault();
        if (target == null) return;
        War war = DiplomacyHelpers.wars.newWar(core, target.CoreKingdom, WarTypeLibrary.normal);
        if (war == null) return;
        war.SetEmpireWarType(EmpireWarType.革命战争);
        EventRecorder.Record(empire, string.Format(LM.Get("revolution_export_war_history"), empire.GetEmpireFullName(),
            target.GetEmpireFullName()), empire.EmperorPerson);
        // 反革命同盟：挨着两边、没在打仗的君主国
        foreach (Empire guardian in Guardians(empire, target).ToList())
        {
            if (UnityEngine.Random.value >= R.league_chance) continue;
            war.joinDefenders(guardian.CoreKingdom);
            if (!war.hasKingdom(guardian.CoreKingdom)) continue;
            EventRecorder.Record(guardian, string.Format(LM.Get("revolution_export_league_history"), guardian.GetEmpireFullName(),
                target.GetEmpireFullName(), empire.GetEmpireFullName()));
        }
    }

    // 可讨伐：挨着的君主国，本文化能废君主、没在交战、兵力够、够得着且法则不禁
    private static bool CrusadeOk(Empire empire, Empire other)
    {
        Kingdom core = empire.CoreKingdom;
        return Monarchy(other) && RevolutionSystem.Applies(other) && !core.isInWarWith(other.CoreKingdom) &&
               other.GetNationalPower() * R.war_power <= empire.GetNationalPower() &&
               WarReach.MayDeclare(core, other.CoreKingdom, WarTypeLibrary.normal) &&
               !WarReach.LawForbids(core, other.CoreKingdom, WarTypeLibrary.normal);
    }

    // 反革命同盟的候选：挨着两边任一边、没在打仗、不是别国附从的君主国
    private static IEnumerable<Empire> Guardians(Empire empire, Empire target) => ModClass.EMPIRE_MANAGER.Where(guardian =>
        guardian != null && guardian != empire && guardian != target && guardian.CoreKingdom?.data != null && !guardian.isRekt() &&
        !guardian.IsArchived() && Monarchy(guardian) && !WarlordEraSystem.Dependent(guardian.CoreKingdom) &&
        !guardian.CoreKingdom.getWars().Any(active => active != null && !active.hasEnded()) &&
        (empire.IsNeighbourWith(guardian.CoreKingdom) || target.IsNeighbourWith(guardian.CoreKingdom)));

    #region 界面(外交·革命页)

    public static RevolutionExportRules Rules => R;

    // 革命热忱还剩几年；革命政府不看年数(-1)，不输出的是 0
    public static int ZealYearsLeft(Empire empire)
    {
        if (!Exports(empire)) return 0;
        ConstitutionalEconomyState state = State(empire);
        if (GovernmentForm.Of(empire).Transition == GovTransition.Revolutionary || state.republic_since < 0d) return -1;
        return Math.Max(0, R.zeal_years - (int)Date.getYearsSince(state.republic_since));
    }

    public static int FundCost(Empire empire) => ModernRules.Cost(empire, R.fund_cost);

    // 有革命形势可言的邻国，革命组织强的在前
    public static List<Empire> RevolutionNeighbours(Empire empire) =>
        empire?.CoreKingdom == null ? new List<Empire>()
            : Neighbours(empire).Where(RevolutionSystem.Applies).OrderByDescending(RevolutionSystem.Organization).ToList();

    public static Empire NextFundTarget(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        return state == null || empire.CoreKingdom == null ? null : FundCandidates(state.republic_ideology, Neighbours(empire)).FirstOrDefault();
    }

    // 本国派了志愿军的那场革命战争的所在国
    public static Empire VolunteeringIn(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null) return null;
        return Neighbours(empire).FirstOrDefault(other => RevolutionSystem.CurrentWar(other) is { } war && war.hasKingdom(core));
    }

    // 讨伐对象：先挑够条件的，没有就挑最接近的君主国，好把差在哪一条摆出来
    public static Empire CrusadeTarget(Empire empire)
    {
        if (empire?.CoreKingdom == null) return null;
        List<Empire> neighbours = Neighbours(empire).Where(other => Monarchy(other) && RevolutionSystem.Applies(other)).ToList();
        return neighbours.Where(other => CrusadeOk(empire, other)).OrderBy(other => other.GetNationalPower()).FirstOrDefault()
               ?? neighbours.OrderBy(other => other.GetNationalPower()).FirstOrDefault();
    }

    // 讨伐的几条：兵力比、够得着且法则不禁、眼下没在打仗
    public static (float ratio, bool power, bool reach, bool peace) CrusadeChecks(Empire empire, Empire target)
    {
        if (empire?.CoreKingdom == null || target?.CoreKingdom == null) return default;
        Kingdom core = empire.CoreKingdom;
        float ratio = (float)(empire.GetNationalPower() / Math.Max(1d, target.GetNationalPower()));
        bool reach = WarReach.MayDeclare(core, target.CoreKingdom, WarTypeLibrary.normal) &&
                     !WarReach.LawForbids(core, target.CoreKingdom, WarTypeLibrary.normal);
        bool peace = !core.getWars().Any(war => war != null && !war.hasEnded());
        return (ratio, ratio >= R.war_power, reach, peace);
    }

    public static List<Empire> LeagueCandidates(Empire empire, Empire target) =>
        empire == null || target == null ? new List<Empire>() : Guardians(empire, target).OrderByDescending(other => other.GetNationalPower()).ToList();

    // 挨着本国、正在输出革命的邻国(君主国看谁会来资助、讨伐自己)
    public static List<Empire> ExportersNear(Empire empire) =>
        empire?.CoreKingdom == null ? new List<Empire>() : Neighbours(empire).Where(Exports).OrderByDescending(other => other.GetNationalPower()).ToList();

    public static bool IsMonarchy(Empire empire) => empire?.CoreKingdom != null && Monarchy(empire);

    #endregion

    // 革命战争收场(见 WarPatch)：攻方胜，败国推翻君主、照攻方理念建立共和
    public static void ResolveWar(War war, WarWinner winner)
    {
        if (winner != WarWinner.Attackers) return;
        Empire victor = war?.getMainAttacker()?.GetEmpire();
        Empire loser = war?.getMainDefender()?.GetEmpire();
        // 战后附从(迫使附庸)可能先结算，这里不看是否附从，只看本文化能不能废君主
        if (victor?.data == null || loser?.data == null || loser.isRekt() || loser.IsArchived() || !Monarchy(loser) ||
            !RepublicSystem.CanAbolish(loser)) return;
        PartyIdeology ideology = State(victor)?.republic_ideology ?? IdeologyFamilies.StateIdeology(victor);
        RepublicSystem.EstablishByLiberation(loser, ideology);
    }
}
