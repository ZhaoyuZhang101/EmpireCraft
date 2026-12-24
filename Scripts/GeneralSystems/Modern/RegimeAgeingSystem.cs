using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 体制老化(用户 2026-12-24 "为什么一个政权能维持1400年"，定"两条一起改")：王朝积弊只管君主国，改了共和就再没有周期——
// 土崩瓦解、兵变改朝都不适用，革命形势又被一次次倒阁、大选泄掉。现代国家另有一本账，不套王朝积弊：
//   · 每年照年岁、腐败、合法性、亏空、萧条、街头抗争上涨，倒阁、败仗另加；修宪、让步只能延缓，减不到同岁数的底线以下；
//   · 满额后每年可能出事，共和国三条路：革命(见 RevolutionSystem)、军队夺权(见 JuntaSystem.Seize，不受寻常兵变的合法性门槛限制)、
//     各省自立(见 ProvincialCollapseSystem.RiseRepublic)；平定得了就再撑一阵，平定几场仍满额、或多年没人起事，召开制宪会议另立共和；
//   · 旧共和倒了就另立一届(Refound)：第几共和加一、年岁从头算、另颁宪法。寻常的短暂军管不算，夺权的军队还政、转成独裁时才算；
//   · 立宪君主国同样老化，满额后只走革命一路，改了共和就从头算。
// 数值在 ModernRules.json regime_ageing。
public static class RegimeAgeingSystem
{
    // 立宪君主国没有共和起始年，用这个数认"还是同一个体制"
    private const double MonarchyEpoch = -2d;

    public static RegimeAgeingRules R => ModernRules.Config.regime_ageing;

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    public static bool Applies(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        return state != null && World.world != null && empire.CoreKingdom != null && !empire.isRekt() && !empire.IsArchived() &&
               !empire.CoreKingdom.isRekt() && !TransmigrantSystem.Governs(empire) &&
               (state.is_republic ? !RepublicSystem.IsTransitioning(empire) : state.constitutional_monarchy);
    }

    public static float Get(Empire empire) => Applies(empire) ? State(empire).regime_ageing : 0f;
    public static bool Full(Empire empire) => Get(empire) >= 100f;
    public static bool Decrepit(Empire empire) => Get(empire) >= R.warn_at;

    // 第几共和(旧档没记的算第一)
    public static int Number(Empire empire) => Math.Max(1, State(empire)?.republic_number ?? 1);

    // 现行体制的年岁
    public static int Age(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || World.world == null) return 0;
        double since = state.is_republic ? state.republic_since : state.regime_since;
        return since < 0d || World.world.getCurWorldTime() < since ? 0 : Math.Max(0, Date.getYearsSince(since));
    }

    // 满额后今年轮到革命：RevolutionSystem 不再等别的火星
    public static bool RevolutionDue(Empire empire) => State(empire)?.regime_fall == (int)RegimeFall.Revolution && Full(empire);

    // 各省自立正在进行：ProvincialCollapseSystem 对共和国放行
    public static bool Collapsing(Empire empire) => State(empire)?.regime_fall == (int)RegimeFall.Provinces;

    #region 年结

    // 每年(ConstitutionalEconomySystem，先于革命形势)
    public static void Yearly(Empire empire, ConstitutionalEconomyState state)
    {
        try
        {
            if (!Applies(empire)) return;
            Settle(state);
            if (Busy(empire, state)) return;
            // 上一年走的那条路已经了结，又没有另立共和：作罢，重新来过
            state.regime_fall = (int)RegimeFall.None;
            int age = Age(empire);
            float before = state.regime_ageing;
            state.regime_ageing = Mathf.Clamp(before + RegimeAgeingLogic.Growth(R, new RegimeAgeingLogic.Year
            {
                Age = age,
                Legitimacy = empire.Legitimacy,
                Corruption = CorruptionSystem.GetRate(empire),
                Bankrupt = state.bankrupt_since >= 0d,
                Depression = EconomicCycleSystem.InCrisis(empire),
                Street = HarshRuleSystem.GetStreetStage(empire),
                AtWar = empire.CoreKingdom.hasEnemies()
            }), 0f, 100f);
            if (before < R.warn_at && state.regime_ageing >= R.warn_at)
                EventRecorder.RecordRoutine(empire, string.Format(LM.Get("regime_ageing_warn_history"), empire.GetEmpireFullName(), age));
            if (state.regime_ageing < 100f)
            {
                state.regime_full_since = -1d;
                return;
            }
            if (state.regime_full_since < 0d)
            {
                state.regime_full_since = World.world.getCurWorldTime();
                EventRecorder.Record(empire, string.Format(LM.Get("regime_ageing_full_history"), empire.GetEmpireFullName(), age));
            }
            Fall(empire, state);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][体制老化] 失败: {exception.Message}");
        }
    }

    // 换了体制(改共和、复辟、另立)就从头算；旧档第一次接上按年岁推
    private static void Settle(ConstitutionalEconomyState state)
    {
        double now = World.world.getCurWorldTime();
        double epoch = state.is_republic ? state.republic_since : MonarchyEpoch;
        if (state.is_republic && epoch < 0d) state.republic_since = epoch = now;
        if (state.regime_epoch == epoch) return;
        bool legacy = state.regime_epoch == -1d;
        state.regime_epoch = epoch;
        state.regime_since = state.is_republic ? epoch
            : legacy && state.constitution?.promulgated_at >= 0d ? state.constitution.promulgated_at : now;
        int age = now < state.regime_since ? 0 : Math.Max(0, Date.getYearsSince(state.regime_since));
        state.regime_ageing = legacy ? RegimeAgeingLogic.Legacy(R, age) : 0f;
        state.regime_full_since = -1d;
        state.regime_survivals = 0;
        state.regime_reform_at = -1d;
        state.regime_fall = (int)RegimeFall.None;
        // 旧档已是共和国的算第一共和；复辟以后又改共和的接着往下数
        if (state.is_republic) state.republic_number = legacy ? Math.Max(1, state.republic_number) : state.republic_number + 1;
    }

    // 革命战争、军管、各省自立还没收场：先等结果
    private static bool Busy(Empire empire, ConstitutionalEconomyState state) =>
        RepublicSystem.HasActiveRevolutionWar(empire) || JuntaSystem.Active(empire) || ProvincialCollapseSystem.Active(empire) ||
        RevolutionSystem.InTalks(empire);

    // 满额：今年出不出事、走哪条路。走不通的换一条
    private static void Fall(Empire empire, ConstitutionalEconomyState state)
    {
        if (state.is_republic && RegimeAgeingLogic.ConventionDue(R, Date.getYearsSince(state.regime_full_since), state.regime_survivals))
        {
            if (RepublicSystem.IsOneParty(empire)) PartyBanSystem.Open(empire, "party_ban_reopened_core_history");
            Refound(empire, "regime_refound_convention_history");
            return;
        }
        if (UnityEngine.Random.value >= R.crisis_chance) return;
        bool revolution = RevolutionSystem.Applies(empire), junta = state.is_republic, provinces = state.is_republic;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            RegimeFall fall = RegimeAgeingLogic.Pick(R, UnityEngine.Random.value, revolution, junta, provinces);
            if (fall == RegimeFall.None) return;
            state.regime_fall = (int)fall;
            bool started = fall switch
            {
                RegimeFall.Revolution => RevolutionSystem.Ripen(empire),
                RegimeFall.Junta => JuntaSystem.Seize(empire, R.junta_power),
                _ => ProvincialCollapseSystem.RiseRepublic(empire, R.provinces_min)
            };
            LogService.LogInfo($"[EmpireCraft][体制老化] {empire.GetEmpireName()} 立国{Age(empire)}年满额，{fall}{(started ? "" : "：起不了事")}");
            if (started) return;
            state.regime_fall = (int)RegimeFall.None;
            if (fall == RegimeFall.Revolution) revolution = false;
            else if (fall == RegimeFall.Junta) junta = false;
            else provinces = false;
        }
    }

    #endregion

    #region 各处报来的事

    // 倒阁(ParliamentSystem、PublicOpinionSystem)、败仗(PostwarSystem)
    public static void OnCabinetFall(Empire empire) => Wear(empire, R.cabinet_fall);
    public static void OnWarLost(Empire empire) => Wear(empire, R.war_lost);

    private static void Wear(Empire empire, float amount)
    {
        if (!Applies(empire)) return;
        ConstitutionalEconomyState state = State(empire);
        // 还没接上的旧档等年结先推出底数
        if (state.regime_epoch == -1d) return;
        state.regime_ageing = Mathf.Min(100f, state.regime_ageing + amount);
    }

    // 修宪(ConstitutionSystem)、向民意让步(RevolutionSystem)：延缓，隔几年才再算一次；已经满额的积重难返
    public static void OnReform(Empire empire)
    {
        if (!Applies(empire)) return;
        ConstitutionalEconomyState state = State(empire);
        double now = World.world.getCurWorldTime();
        if (state.regime_epoch == -1d || state.regime_ageing >= 100f ||
            state.regime_reform_at >= 0d && now >= state.regime_reform_at && Date.getYearsSince(state.regime_reform_at) < R.reform_gap_years) return;
        state.regime_reform_at = now;
        state.regime_ageing = RegimeAgeingLogic.Relieve(R, state.regime_ageing, Age(empire), R.reform_relief);
    }

    // 平定了革命、各省归复，或打成僵局各据一方：旧体制再撑一阵
    public static void OnSurvived(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || !state.is_republic || state.regime_ageing < 100f) return;
        state.regime_survivals++;
        state.regime_ageing = RegimeAgeingLogic.Survive(R, state.regime_ageing, state.regime_survivals);
        state.regime_full_since = -1d;
        state.regime_fall = (int)RegimeFall.None;
    }

    // 军管结束(还政于民、一人独揽)：是体制老化到头夺的权才算另立
    public static void OnJuntaEnded(Empire empire)
    {
        if (State(empire)?.regime_fall == (int)RegimeFall.Junta) Refound(empire, "regime_refound_junta_history");
    }

    // 旧共和告终，另立一届：第几共和加一，年岁、纪年从头算，旧宪法作废另颁(ConstitutionSystem 下次更新时颁)
    // byPeople：立国理念按当时的民心重定；革命、一党夺权那几条路已经自己定了
    public static void Refound(Empire empire, string historyKey, bool byPeople = true)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || !state.is_republic || World.world == null || empire.CoreKingdom == null || empire.IsArchived()) return;
        int years = Age(empire);
        double now = World.world.getCurWorldTime();
        if (byPeople && !RepublicSystem.IsOneParty(empire)) FoundingIdeologySystem.Reset(empire);
        state.republic_number = Number(empire) + 1;
        state.republic_since = state.regime_epoch = state.regime_since = now;
        state.regime_ageing = 0f;
        state.regime_full_since = -1d;
        state.regime_survivals = 0;
        state.regime_reform_at = -1d;
        state.regime_fall = (int)RegimeFall.None;
        state.constitution = null;
        state.ideology_fatigue = 0f;
        state.opinion_wave_elections = 0;
        state.revolution_tension = Mathf.Min(state.revolution_tension, 20f);
        if (!RepublicSystem.IsOneParty(empire)) state.last_parliament_election = -1d;
        empire.AddMandate(R.refound_mandate);
        GovernmentForm.Invalidate(empire);
        ModernLegitimacy.Invalidate(empire);
        EventRecorder.Record(empire, string.Format(LM.Get(historyKey), empire.GetEmpireFullName(), years, state.republic_number));
        LogService.LogInfo($"[EmpireCraft][体制老化] {empire.GetEmpireName()} 旧共和历{years}年告终，另立第{state.republic_number}共和({historyKey})");
    }

    #endregion
}
