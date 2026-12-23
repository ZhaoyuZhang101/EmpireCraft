using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一统之功(用户 2026-12-24 "这种割据的情况下积弊和正统是可以通过统一战争的胜仗消除和增长的")。
// 王朝积弊平时只涨不降(见 DynasticCycleSystem)，割据之世另开这一条路：统一战争(连同开国雄主之战、区域霸主的兼并)里打胜仗，
// 积弊消、正统长——会战得胜、破城随打随记，一年有上限；打赢整场仗另记一笔，对手越大记得越多。攻守两边谁赢记谁的。
//   · 记在作主的那一国：帝国消王朝积弊、加正统；没归入帝国的国家只消自己的积弊(见 RealmStrain)；
//   · 消到同岁数补底线以下的，补底线跟着让，不会每年又补回去；
//   · 平叛、边境之争、对外用兵不算。
// 数在根目录 UnifyMeritRules.json。只在主线程调用
public static class UnifyMerit
{
    private static bool Counts(War war) => war?.data != null && !war.hasEnded() &&
        (war.GetEmpireWarType() == EmpireWarType.统一 || RulerTraitSystem.IsFounderUnificationWar(war));

    // 两国之间算数的那场仗：本国没直接参战的，看各自的中央
    private static bool Fighting(Kingdom winner, Kingdom loser, Kingdom core, Kingdom foe)
    {
        foreach (Kingdom ours in new[] { winner, core })
            foreach (Kingdom theirs in new[] { loser, foe })
                if (Counts(WarSituation.FindWar(ours, theirs))) return true;
        return false;
    }

    // 会战见了分晓(FrontSystem.ResolveCity)；相持的月份不来
    public static void OnBattle(Kingdom winner, Kingdom loser)
    {
        UnifyMeritRules rules = UnifyMeritRules.Config;
        Record(winner, loser, rules.battle_strain, rules.battle_mandate);
    }

    // 城打下来易主(CityPatch.FinishedCaptureCore)；capital：是败方的都城
    public static void OnCityTaken(Kingdom taker, Kingdom from, bool capital)
    {
        UnifyMeritRules rules = UnifyMeritRules.Config;
        float factor = capital ? Math.Max(1f, rules.capital_factor) : 1f;
        Record(taker, from, rules.city_strain * factor, rules.city_mandate * factor);
    }

    private static void Record(Kingdom winner, Kingdom loser, float strain, float mandate)
    {
        try
        {
            if (winner?.data == null || loser?.data == null || winner == loser) return;
            Kingdom core = EmpireCoreControl.Sovereign(winner), foe = EmpireCoreControl.Sovereign(loser);
            if (core?.data == null || core == foe || !Fighting(winner, loser, core, foe)) return;
            UnifyMeritRules rules = UnifyMeritRules.Config;
            UnifyMeritState state = StateOf(core);
            strain = UnifyMeritRules.Allow(strain, state.strain, rules.year_strain);
            mandate = UnifyMeritRules.Allow(mandate, state.mandate, rules.year_mandate);
            state.strain += strain;
            state.mandate += mandate;
            Apply(core, state, strain, mandate);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][一统之功] 记功失败: {exception.Message}");
        }
    }

    // 整场仗打完(WarPatch.end_war，判胜负之后、标记结束之前)
    public static void OnWarEnded(War war, WarWinner winner)
    {
        if (winner != WarWinner.Attackers && winner != WarWinner.Defenders || !Counts(war)) return;
        try
        {
            bool attackers = winner == WarWinner.Attackers;
            Kingdom victor = attackers ? war.getMainAttacker() : war.getMainDefender(), foe = attackers ? war.getMainDefender() : war.getMainAttacker();
            Kingdom core = EmpireCoreControl.Sovereign(victor);
            if (core?.data == null) return;
            (int own, int enemy) = WarSituation.InitialCities(war, attackers);
            (float strain, float mandate) = UnifyMeritRules.Config.Victory(enemy, own);
            float before = StrainOf(core);
            Apply(core, StateOf(core), strain, mandate);
            string loser = foe?.data != null ? foe.GetKingdomName() : attackers ? war.GetOrCreate().defender_kingdom_name : "";
            float eased = before - StrainOf(core);
            LogService.LogInfo($"[EmpireCraft][一统之功] {core.GetKingdomName()} 战胜 {loser}(开战时 {own} 城对 {enemy} 城)：积弊 -{eased:0.0}，正统 +{mandate:0.0}");
            if (string.IsNullOrEmpty(loser) || eased < 0.5f) return;
            string text = string.Format(LM.Get("unify_merit_history"), core.GetKingdomName(), loser);
            if (EmpireOf(core) is { } empire) EventRecorder.Record(empire, text);
            else EventRecorder.Record(core, text);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][一统之功] 战后记功失败: {exception.Message}");
        }
    }

    private static Empire EmpireOf(Kingdom core) => core.GetEmpire() is { } empire && empire.data != null && !empire.isRekt() && !empire.IsArchived() ? empire : null;

    private static float StrainOf(Kingdom core) => EmpireOf(core) is { } empire ? DynasticCycleSystem.GetPressure(empire) : RealmStrain.Of(core);

    // 内里撑不住了：积弊太深，或帝国正统太低——只剩打胜仗这条出路(见 UnificationSystem.Diversion)
    public static bool Pressed(Kingdom core)
    {
        if (core?.data == null || core.isRekt()) return false;
        Empire empire = EmpireOf(core);
        if (empire != null && !DynasticCycleSystem.Applies(empire)) return false;
        return UnifyMeritRules.Config.Pressed(StrainOf(core), empire?.Legitimacy ?? 100);
    }

    internal static UnifyMeritState StateOf(Kingdom core)
    {
        UnifyMeritState state = core.GetOrCreate().unify_merit ??= new UnifyMeritState();
        int year = Date.getCurrentYear();
        if (state.year == year) return state;
        state.year = year;
        state.strain = state.mandate = 0f;
        return state;
    }

    private static void Apply(Kingdom core, UnifyMeritState state, float strain, float mandate)
    {
        if (EmpireOf(core) is not { } empire)
        {
            RealmStrain.Relieve(core, strain);
            return;
        }
        DynasticCycleSystem.Relieve(empire, strain);
        int whole = UnifyMeritRules.Whole(ref state.carry, mandate);
        if (whole > 0) empire.AddMandate(whole);
    }
}
