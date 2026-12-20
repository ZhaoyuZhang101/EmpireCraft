using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 市场机制(用户 2026-12-20 "以及市场机制"，选"两套合一并补效果")。
// 以前宪法「经济制度」(私有/混合/计划)只记在纸上，起作用的是产业归属(ModernPolicySystem.nationalization)，两套各走各的。现在合一：
//   · 计划经济 = 国有化、混合经济 = 官民并举、保护私有财产 = 私有化：修宪改经济制度即照办国有化或发卖，诉求改产业归属即修宪；
//     旧档年结对齐：手定过这一条的照条款办，其余条款跟着产业归属；
//   · 计划经济：不随行情起落(景气周期不管它)，工厂产值打折；每年按机会缺货，凭票配给，工农市民添怨气(打仗、受制裁时更易缺)；
//   · 自由市场：工厂产值高些，景气的好坏都放大(见 EconomicCycleSystem 的各项系数)；
//   · 战时统制：生死之战或世界大战打满年数，市场经济的国家临时统制——产值提一些、不随行情起落，仗打完几年解除。
// 数值在 ModernRules.json market_regime。
public static class MarketRegimeSystem
{
    private static MarketRegimeRules R => ModernRules.Config.market_regime;
    private static bool _applying;

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    public static ConstitutionEconomy EconomyOf(int nationalization) =>
        nationalization >= ModernPolicySystem.Nationalized ? ConstitutionEconomy.Planned
        : nationalization <= ModernPolicySystem.Privatized ? ConstitutionEconomy.PrivateProperty
        : ConstitutionEconomy.Mixed;

    public static int OwnershipOf(ConstitutionEconomy economy) => economy switch
    {
        ConstitutionEconomy.Planned => ModernPolicySystem.Nationalized,
        ConstitutionEconomy.PrivateProperty => ModernPolicySystem.Privatized,
        _ => ModernPolicySystem.Mixed
    };

    #region 两套合一

    // 经济制度条款改了(手定、议会修宪、新宪法)：产业归属一档一档挪过去，照国有化、发卖原样的后果
    public static void ApplyClause(Empire empire, ConstitutionEconomy economy)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || _applying) return;
        int target = OwnershipOf(economy);
        _applying = true;
        try
        {
            for (int step = 0; step < 3 && state.nationalization != target; step++)
                ModernPolicySystem.ShiftOwnership(empire, target > state.nationalization ? 1 : -1);
        }
        finally
        {
            _applying = false;
        }
    }

    // 产业归属由诉求、立国改了：条款跟着(记一次修宪)
    public static void OnOwnershipChanged(Empire empire, int nationalization)
    {
        if (_applying) return;
        ConstitutionSystem.SetEconomyByPolicy(empire, EconomyOf(nationalization));
    }

    // 旧档：两边对不上时，手定过条款的照条款办，不然条款跟产业归属
    private static void Align(Empire empire, ConstitutionalEconomyState state)
    {
        ConstitutionData constitution = ConstitutionSystem.Get(empire);
        if (constitution?.clauses == null || constitution.provisional || constitution.suspended) return;
        if (constitution.clauses.economy == EconomyOf(state.nationalization)) return;
        if (ConstitutionSystem.IsPlayerLocked(empire, ConstitutionSystem.ClauseEconomy)) ApplyClause(empire, constitution.clauses.economy);
        else ConstitutionSystem.SetEconomyByPolicy(empire, EconomyOf(state.nationalization));
    }

    #endregion

    #region 查询

    // 市场页：产值倍数、起落倍数等规则数
    public static MarketRegimeRules Rules => R;

    public static bool PlannedEconomy(ConstitutionalEconomyState state) => state?.nationalization >= ModernPolicySystem.Nationalized;

    public static bool WarControl(ConstitutionalEconomyState state)
    {
        if (state == null || state.war_control_since < 0d || PlannedEconomy(state)) return false;
        if (Date.getYearsSince(state.war_control_since) < R.war_years) return false;
        return state.war_control_ended < 0d || Date.getYearsSince(state.war_control_ended) < R.war_release_years;
    }

    // 不随行情起落：计划经济、战时统制
    public static bool Controlled(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        return PlannedEconomy(state) || WarControl(state);
    }

    private static bool FreeMarket(ConstitutionalEconomyState state) =>
        state?.nationalization <= ModernPolicySystem.Privatized && !WarControl(state);

    // 景气系数：自由市场的好坏都放大
    public static float Swing(ConstitutionalEconomyState state, float factor) =>
        FreeMarket(state) ? 1f + (factor - 1f) * R.free_swing : factor;

    // 工厂产值(见 FactorySystem.Produce，经 ModernPolicySystem.OutputFactor)
    public static float OutputFactor(City city)
    {
        Empire empire = city?.kingdom?.GetEmpire();
        ConstitutionalEconomyState state = empire != null ? State(empire) : null;
        if (state == null) return 1f;
        float factor = PlannedEconomy(state) ? R.planned_output : state.nationalization <= ModernPolicySystem.Privatized ? R.free_output : 1f;
        if (WarControl(state)) factor *= R.war_output;
        return factor * SanctionEffects.OutputFactor(empire);
    }

    #endregion

    // 每年(ConstitutionalEconomySystem 年结)：对齐两套、战时统制起止、计划经济缺货配给
    public static void Yearly(Empire empire, ConstitutionalEconomyState state)
    {
        if (empire?.CoreKingdom == null || state == null || World.world == null) return;
        Align(empire, state);
        double now = World.world.getCurWorldTime();
        Kingdom core = empire.CoreKingdom;
        bool survival = CorpsSystem.IsAtWar(core) && CorpsSystem.TotalWar(core) > 0f &&
                        (WarGoalSystem.FightingForSurvival(core) || WorldOrderSystem.InWorldWar(core));
        if (survival)
        {
            if (state.war_control_since < 0d || state.war_control_ended >= 0d && Date.getYearsSince(state.war_control_ended) >= R.war_release_years)
                state.war_control_since = now;
            state.war_control_ended = -1d;
        }
        else if (state.war_control_since >= 0d && state.war_control_ended < 0d) state.war_control_ended = now;
        else if (state.war_control_ended >= 0d && Date.getYearsSince(state.war_control_ended) >= R.war_release_years)
        {
            state.war_control_since = -1d;
            state.war_control_ended = -1d;
        }
        if (!PlannedEconomy(state) || !ModernPolicySystem.Industrial(empire)) return;
        float chance = R.shortage_chance * (1f + (CorpsSystem.IsAtWar(core) ? 0.5f : 0f) + (SanctionEffects.YearsSanctioned(empire) > 0 ? 0.5f : 0f));
        if (UnityEngine.Random.value >= chance) return;
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, R.ration_grievance);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Citizen, R.ration_grievance);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, R.ration_grievance * 0.6f);
        // 史书几年记一回
        if (state.last_ration >= 0d && now >= state.last_ration && Date.getYearsSince(state.last_ration) < 5) return;
        state.last_ration = now;
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get("market_ration_history"), empire.GetEmpireFullName()));
    }
}
