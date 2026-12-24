using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 立国理念跟着时代走(用户 2026-12-24 "理念太固定了")：以前只有革命成功才换，共和国立国时定下什么就一直是什么。现在：
//   · 多党制里，另一派执政满 GoverningYears 年、同道明显多过立国理念的同道，就修宪改立国理念，两次至少隔 GapYears 年；
//   · 一党制里，改革派的领导人上台，立国理念的信众又不足三成，执政党改奉更温和的一家(仍是一党制的理念，见 OnReformLine)；
//   · 旧共和告终、另立一届时，按当时的民心重定(见 RegimeAgeingSystem.Refound)。
public static class FoundingIdeologySystem
{
    private const int GoverningYears = 8, GapYears = 20;
    private const float Lead = 0.08f, Near = 45f, OnePartyFaith = 0.3f;

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    // 每年(ConstitutionalEconomySystem，民意之后)
    public static void Yearly(Empire empire, ConstitutionalEconomyState state)
    {
        try
        {
            if (!Eligible(empire, state) || !PublicOpinionSystem.HasCompetitiveElections(empire) || !Rested(state)) return;
            FixedFaction party = PartySystem.GetGovernmentParty(empire);
            if (party?.IsParty != true || party.Ban || party.Ideology == state.republic_ideology || RepublicSystem.FoundsOneParty(party.Ideology) ||
                state.ruling_streak_party_id != party.GetID() || state.ruling_streak_since < 0d ||
                Date.getYearsSince(state.ruling_streak_since) < GoverningYears) return;
            Dictionary<PartyIdeology, int> counts = IdeologyPopulationSystem.GetEmpireCounts(empire);
            if (Kin(counts, party.Ideology) < Kin(counts, state.republic_ideology) + Lead) return;
            PartyIdeology before = state.republic_ideology;
            Change(empire, state, party.Ideology);
            EventRecorder.Record(empire, string.Format(LM.Get("founding_ideology_amended_history"), empire.GetEmpireFullName(), party.Name,
                PartySystem.GetIdeologyName(before), PartySystem.GetIdeologyName(party.Ideology)));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][立国理念] 失败: {exception.Message}");
        }
    }

    // 一党制里改革派领导人上台(IdeologyDynamicsSystem.UpdateLine)：信的人少了，执政党改奉更温和的一家
    public static void OnReformLine(Empire empire, PartyIdeology moderate)
    {
        ConstitutionalEconomyState state = State(empire);
        if (!Eligible(empire, state) || !RepublicSystem.IsOneParty(empire) || !RepublicSystem.FoundsOneParty(moderate) || !Rested(state)) return;
        FixedFaction party = PartySystem.GetGovernmentParty(empire);
        PartyIdeology before = state.republic_ideology;
        if (party == null || party.Ideology != before || IdeologyPopulationSystem.GetEmpireShare(empire, before) >= OnePartyFaith) return;
        PartySystem.Realign(empire, party, moderate);
        if (party.Ideology != moderate) return;
        Change(empire, state, moderate);
        EventRecorder.Record(empire, string.Format(LM.Get("founding_ideology_revised_history"), empire.GetEmpireFullName(), party.Name,
            PartySystem.GetIdeologyName(before), PartySystem.GetIdeologyName(moderate)));
    }

    // 另立共和：执政党的理念，没有政党的取信的人最多的近代理念。立宪开议会，不取一党专政的理念
    public static void Reset(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state?.is_republic != true) return;
        FixedFaction party = PartySystem.GetGovernmentParty(empire);
        PartyIdeology? chosen = party?.IsParty == true && !party.Ban && !RepublicSystem.FoundsOneParty(party.Ideology) ? party.Ideology
            : IdeologyPopulationSystem.GetEmpireCounts(empire)
                .Where(pair => !IdeologyFamilies.IsAncient(pair.Key) && !RepublicSystem.FoundsOneParty(pair.Key))
                .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).Select(pair => (PartyIdeology?)pair.Key).FirstOrDefault();
        if (chosen.HasValue) Change(empire, state, chosen.Value);
    }

    private static bool Eligible(Empire empire, ConstitutionalEconomyState state) => empire?.CoreKingdom != null && state?.is_republic == true &&
        !empire.isRekt() && !empire.IsArchived() && !RepublicSystem.IsTransitioning(empire) && !JuntaSystem.Active(empire) &&
        !TransmigrantSystem.Governs(empire) && state.constitution != null && !state.constitution.provisional &&
        // 亲手定下的立国理念不动
        !ConstitutionSystem.IsPlayerLocked(empire, ConstitutionSystem.ClauseFoundingIdeology);

    private static bool Rested(ConstitutionalEconomyState state) =>
        state.founding_changed_at < 0d || Date.getYearsSince(state.founding_changed_at) >= GapYears;

    private static void Change(Empire empire, ConstitutionalEconomyState state, PartyIdeology ideology)
    {
        state.founding_changed_at = World.world.getCurWorldTime();
        RepublicSystem.SetFoundingIdeology(empire, ideology);
        if (state.constitution?.clauses != null) state.constitution.clauses.founding_ideology = ideology;
        state.ideology_fatigue *= 0.5f;
        RegimeAgeingSystem.OnReform(empire);
    }

    // 与这一家相近的人占几成
    private static float Kin(Dictionary<PartyIdeology, int> counts, PartyIdeology ideology)
    {
        int total = counts.Values.Sum();
        return total == 0 ? 0f : counts.Where(pair => PartySystem.IdeologyDistance(pair.Key, ideology) <= Near).Sum(pair => pair.Value) / (float)total;
    }
}
