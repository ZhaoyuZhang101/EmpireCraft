using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 革命的夺权方式与国际连锁(用户 2026-12-20 "工人暴动造成的实质影响, 君主被推翻""经典的国际革命运动")。
// 以前君主国的革命只有两条路：在外省成立革命政府打内战，或者议会逼宫谈判逊位；工人运动只能当火星。现在点火的那一年：
//   · 首都起义：工潮、街头暴乱、血案、市面崩盘点的火，城里有工人和读书人撑着、组织够了的共和派直接在京城起事。
//     军中同情革命的多就倒戈，君主当场被推翻(处置见 RepublicSystem.ResolveRevolutionaryRoyalFate)；军队不倒戈就开枪，
//     血流成河，组织重创转入地下，形势反倒更紧；
//   · 进军夺权：右翼威权的党(法西斯、权威主义)在立了宪的君主国里不推翻君主，而是率众进京逼君主授权组阁，随即关闭党禁；
//     军中、朝中不买账就作罢，党被取缔；
//   · 国际连锁：一国革命成功，邻国与同一理念的革命运动受鼓舞(书报电讯越发达传得越快，见 MediaSystem.ContagionFactor)。
public static class RevolutionSeizure
{
    public const float CapitalOrgNeeded = 55f, UrbanBaseNeeded = 0.15f, IndustryBaseNeeded = 0.25f;
    public const float DefectionScale = 1.6f, DefectionCap = 0.85f;
    public const float MarchBase = 0.3f, MarchCap = 0.8f;
    public const float ContagionTension = 10f, ContagionOrg = 6f, ContagionShareFloor = 0.05f;

    private static readonly HashSet<string> UrbanSparks = new() { "strike", "riot", "massacre", "wave", "crash", "bankrupt" };

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    // 点火的那一年先试这两条路(RevolutionSystem.Ignite)；返回 true 表示已经了结(成或败)，不再走起兵、谈判
    public static bool TrySeize(Empire empire, ConstitutionalEconomyState state, PartyIdeology ideology, string spark)
    {
        if (empire?.CoreKingdom == null || state == null || RepublicSystem.IsRepublic(empire)) return false;
        FixedFaction party = string.IsNullOrEmpty(state.revolution_party_id) ? null
            : PartySystem.GetParties(empire).FirstOrDefault(candidate => candidate.GetID() == state.revolution_party_id);
        if (ideology is PartyIdeology.Fascism or PartyIdeology.Authoritarianism)
            return party != null && TryMarch(empire, state, party, ideology);
        if (!ModernizationRules.Republican(ideology) || !RepublicSystem.CanAbolish(empire)) return false;
        // 君主新近拒绝逊位、关上了谈判的门：什么事都能点起京城的火
        if (!UrbanSparks.Contains(spark) && !RevolutionSystem.RefusedRecently(empire) || state.revolution_org < CapitalOrgNeeded) return false;
        if (UrbanBase(empire) < UrbanBaseNeeded && IndustrializationSystem.Empire(empire) < IndustryBaseNeeded) return false;
        return CapitalUprising(empire, state, party, ideology, spark);
    }

    // 城里撑革命的人：工人与知识分子的占比
    private static float UrbanBase(Empire empire)
    {
        Dictionary<SocialClass, float> shares = InstitutionSystem.BuildClassShares(empire);
        return (shares.TryGetValue(SocialClass.Labour, out float labour) ? labour : 0f) +
               (shares.TryGetValue(SocialClass.Intellectual, out float intellectual) ? intellectual : 0f);
    }

    // 军队倒戈的机会：军中同情革命的占比放大；总罢工(城里断了粮、断了运)、新近的血案让士兵寒心
    public static float DefectionChance(float militaryShare, bool generalStrike, bool recentMassacre, bool atWar) =>
        Mathf.Min(DefectionCap, militaryShare * DefectionScale + (generalStrike ? 0.15f : 0f) +
                                (recentMassacre ? 0.1f : 0f) + (atWar ? 0.1f : 0f));

    private static bool CapitalUprising(Empire empire, ConstitutionalEconomyState state, FixedFaction party,
        PartyIdeology ideology, string spark)
    {
        Kingdom core = empire.CoreKingdom;
        string capital = core.capital?.GetCityName() ?? core.GetKingdomName();
        string country = empire.GetEmpireFullName();
        string movement = party?.Name ?? string.Format(LM.Get("revolution_society_name"), PartySystem.GetIdeologyName(ideology));
        bool massacre = state.revolution_massacre_at >= 0d && Date.getYearsSince(state.revolution_massacre_at) < 2;
        float chance = DefectionChance(IdeologyPopulationSystem.GetMilitaryShare(empire, ideology), state.general_strike,
            massacre, core.hasEnemies());
        if (Random.value < chance)
        {
            EventRecorder.Record(empire, string.Format(LM.Get("revolution_capital_uprising_history"), capital, movement, country));
            if (RepublicSystem.SeizeCapital(empire, party, ideology)) return true;
            return false;
        }
        // 军队开枪
        state.revolution_massacre_at = World.world.getCurWorldTime();
        state.revolution_org = Mathf.Max(5f, state.revolution_org - 25f);
        state.revolution_tension = Mathf.Min(100f, state.revolution_tension + 10f);
        state.revolution_underground = true;
        state.repression_years++;
        empire.AddMandate(-3);
        EventRecorder.Record(empire, string.Format(LM.Get("revolution_capital_crushed_history"), capital, movement, country));
        return true;
    }

    private static bool TryMarch(Empire empire, ConstitutionalEconomyState state, FixedFaction party, PartyIdeology ideology)
    {
        if (!ParliamentSystem.HasParliament(empire) || RepublicSystem.IsOneParty(empire) || party.Ban) return false;
        string country = empire.GetEmpireFullName();
        float chance = Mathf.Min(MarchCap, MarchBase + IdeologyPopulationSystem.GetMilitaryShare(empire, ideology) +
                                           (empire.Legitimacy < 40 ? 0.15f : 0f) + (state.general_strike ? 0.1f : 0f));
        if (Random.value < chance)
        {
            EventRecorder.Record(empire, string.Format(LM.Get("revolution_march_history"), party.Name, country));
            PartyBanSystem.Close(empire, party, null, "revolution_march_ban_history");
            state.revolution_tension = Mathf.Max(0f, state.revolution_tension - 25f);
            state.revolution_org *= 0.5f;
            state.revolution_stage = RevolutionSystem.Calm;
            ParliamentSystem.Update(empire);
            return true;
        }
        EventRecorder.Record(empire, string.Format(LM.Get("revolution_march_failed_history"), party.Name, country));
        party.BanFaction();
        RevolutionSystem.OnDefeat(empire, ideology);
        return true;
    }

    // 一国革命成功(RevolutionSystem.OnVictory)：邻国形势陡增，各国同一理念的革命运动受鼓舞
    public static void Spread(Empire source, PartyIdeology ideology)
    {
        if (source?.CoreKingdom == null) return;
        foreach (Empire other in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (other == null || other == source || other.CoreKingdom?.data == null || other.isRekt() || other.IsArchived()) continue;
            ConstitutionalEconomyState state = State(other);
            if (state == null || !RevolutionSystem.Applies(other)) continue;
            float factor = MediaSystem.ContagionFactor(source.CoreKingdom, other.CoreKingdom);
            bool near = source.IsNeighbourWith(other.CoreKingdom);
            float share = IdeologyPopulationSystem.GetEmpireShare(other, ideology);
            bool kindred = state.revolution_ideology == (int)ideology && state.revolution_stage >= RevolutionSystem.Undercurrent;
            if (!near && !kindred) continue;
            if (share < ContagionShareFloor && !kindred) continue;
            float tension = (near ? ContagionTension : ContagionTension * 0.4f) * factor * Mathf.Clamp01(share * 4f);
            state.revolution_tension = Mathf.Clamp(state.revolution_tension + tension, 0f, 100f);
            if (kindred) state.revolution_org = Mathf.Clamp(state.revolution_org + ContagionOrg * factor, 0f, 100f);
            if (tension >= 3f || kindred)
                EventRecorder.RecordRoutine(other, string.Format(LM.Get("revolution_contagion_history"),
                    other.GetEmpireFullName(), source.GetEmpireFullName(), PartySystem.GetIdeologyName(ideology)));
        }
    }

    // 外国扶持的分量：资助的一方与这里的革命同一家(见 IdeologyFamilies.DiplomaticDistance)全额，相近一半，相左不给
    public static float SupportFactor(Empire target, PartyIdeology sponsor)
    {
        ConstitutionalEconomyState state = State(target);
        if (state == null || !global::System.Enum.IsDefined(typeof(PartyIdeology), state.revolution_ideology)) return 0.5f;
        float distance = IdeologyFamilies.DiplomaticDistance(sponsor, (PartyIdeology)state.revolution_ideology);
        return distance <= 30f ? 1f : distance < 60f ? 0.5f : 0f;
    }
}
