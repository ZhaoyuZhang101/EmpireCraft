using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 三项国策：军备、航天、空军，各 0~3 档(用户 2026-12-13)。每年先拨款，拨得出才算数：
//   · 军备：平时多征兵、多拨军费，火力多几分——与阵营的军备竞赛(BlocData.arms_level)相加；
//   · 航天：定了档才往下走(见 SpaceRaceSystem)，档越高走得越快；
//   · 空军：制空的力量按档加成(见 AirPowerSystem)。
// 档由国情页亲自定，或由当局每年斟酌一档：大国、入了阵营的搞航天，冷战越紧军备越高，库里吃紧就往回收；亲自定过的十年内当局不动。
// 数值在 ModernRules.json 的 programs 一节
public static class NationalProgramSystem
{
    public const int Arms = 0, Space = 1, Air = 2, Kinds = 3, MaxLevel = 3;
    public const string AviationTech = "aviation";

    private static ProgramRules R => ModernRules.Programs;
    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    public static bool Applies(Empire empire) =>
        empire?.CoreKingdom?.data != null && !empire.isRekt() && State(empire) != null && StateModernization.IsModernPower(empire.CoreKingdom);

    private static NationalProgram Get(Empire empire, int kind)
    {
        ConstitutionalEconomyState state = State(empire);
        if (state == null || kind < 0 || kind >= Kinds) return null;
        state.programs ??= new List<NationalProgram>();
        while (state.programs.Count < Kinds) state.programs.Add(new NationalProgram());
        return state.programs[kind] ??= new NationalProgram();
    }

    public static int Level(Empire empire, int kind) => Get(empire, kind)?.level ?? 0;

    // 今年真拨了款的档：没拨出来算 0
    public static int Funded(Empire empire, int kind) => Get(empire, kind) is { funded: true } program ? program.level : 0;

    // 拨不出款、没有效果：刚定的档要到年底才拨款，不算
    public static bool Short(Empire empire, int kind) => Get(empire, kind) is { level: > 0, funded: false } program &&
        (program.set_at < 0d || Date.getYearsSince(program.set_at) >= 1 || empire.CoreKingdom.GetMoney() < CostOf(empire, kind, program.level));

    private static Empire Realm(Kingdom kingdom) => kingdom?.GetEmpire();

    public static float ArmsPool(Kingdom kingdom) => Funded(Realm(kingdom), Arms) * R.arms_pool;
    // 国家预算的军备比重另加减(见 NationalBudgetSystem.ArmsShift)；机械化部队缺油打折(见 NationalBudgetSystem.FuelFactor)
    public static float ArmsBudget(Kingdom kingdom) => Funded(Realm(kingdom), Arms) * R.arms_budget + NationalBudgetSystem.ArmsShift(kingdom);
    public static float FireFactor(Kingdom kingdom) => (1f + Funded(Realm(kingdom), Arms) * R.arms_fire) * NationalBudgetSystem.FuelFactor(kingdom);
    public static float AirFactor(Kingdom kingdom) => 1f + Funded(Realm(kingdom), Air) * R.air_power;
    public static float SpaceProgress(Empire empire) => ModernRules.At(R.space_progress, Funded(empire, Space));

    public static int CostOf(Empire empire, int kind, int level) =>
        ModernRules.Cost(empire, ModernRules.At(kind switch { Arms => R.arms_cost, Space => R.space_cost, _ => R.air_cost }, level));

    // 这一档够不够得上科技：返回不能的原因(语言键)，能则 null
    public static string Blocked(Empire empire, int kind, int level)
    {
        if (!Applies(empire)) return "program_reason_not_modern";
        if (level < 0 || level > MaxLevel) return "program_reason_limit";
        if (level == 0) return null;
        // 军控条约期内，军备不过限(见 TreatySystem)
        if (kind == Arms && level > TreatySystem.ArmsCap && level > Level(empire, Arms) && TreatySystem.ArmsLimited(empire)) return "program_reason_treaty";
        string culture = InstitutionSystem.GetPrimaryCulture(empire);
        if (kind == Space && !TechnologySystem.HasTech(culture, SpaceRaceSystem.RocketTech)) return "program_reason_rocket";
        if (kind == Air && !TechnologySystem.HasTech(culture, AviationTech)) return "program_reason_aircraft";
        return null;
    }

    // 亲自定档：办不成返回原因键
    public static string Set(Empire empire, int kind, int level)
    {
        string reason = Blocked(empire, kind, level);
        if (reason != null) return reason;
        NationalProgram program = Get(empire, kind);
        if (program == null) return "program_reason_not_modern";
        Change(empire, kind, program, level);
        program.by_player = true;
        program.set_at = World.world.getCurWorldTime();
        return null;
    }

    private static void Change(Empire empire, int kind, NationalProgram program, int level)
    {
        if (program.level == level) return;
        bool up = level > program.level;
        program.level = level;
        if (level == 0) program.funded = false;
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get(up ? "program_raised_history" : "program_cut_history"), empire.GetEmpireFullName(),
            LM.Get("program_" + kind), level));
    }

    // 每年(WorldOrderSystem.Scan)，先于制空权与航天
    internal static void Yearly(List<Empire> states, List<Empire> greats)
    {
        foreach (Empire empire in states)
        {
            if (State(empire) == null) continue;
            for (int kind = 0; kind < Kinds; kind++)
            {
                NationalProgram program = Get(empire, kind);
                bool held = program.by_player && program.set_at >= 0d && Date.getYearsSince(program.set_at) < R.hold_years;
                if (!held)
                {
                    program.by_player = false;
                    int wanted = Wanted(empire, kind, greats.Contains(empire));
                    if (kind == Arms && TreatySystem.ArmsLimited(empire)) wanted = Mathf.Min(wanted, TreatySystem.ArmsCap);
                    int step = program.level + Math.Sign(wanted - program.level);
                    if (step > program.level && (Blocked(empire, kind, step) != null ||
                                                 empire.CoreKingdom.GetMoney() < CostOf(empire, kind, step) * R.reserve_years)) step = program.level;
                    Change(empire, kind, program, step);
                }
                int cost = CostOf(empire, kind, program.level);
                program.funded = program.level > 0 && empire.CoreKingdom.GetMoney() >= cost;
                if (program.funded) empire.CoreKingdom.SubMoney(cost, kind == Space ? TreasuryCategory.Research : TreasuryCategory.Military);
            }
        }
    }

    // 当局想要几档
    private static int Wanted(Empire empire, int kind, bool great)
    {
        Kingdom core = empire.CoreKingdom;
        if (State(empire).bankrupt_since >= 0d) return 0;
        BlocData bloc = WorldOrderSystem.BlocOf(empire);
        ColdWarData war = bloc == null ? null : WorldOrderSystem.ColdWars.FirstOrDefault(item => item.a == bloc.id || item.b == bloc.id);
        bool slump = EconomicCycleSystem.InCrisis(empire), tense = war != null && war.tension >= WorldOrderSystem.IronCurtainAt;
        int wanted = kind switch
        {
            Space => great ? tense ? 3 : war != null ? 2 : 1 : bloc != null ? 1 : 0,
            Air => great ? tense || core.hasEnemies() ? 2 : 1 : core.hasEnemies() || tense ? 1 : 0,
            _ => tense ? great ? 2 : 1 : great && war != null || core.hasEnemies() ? 1 : 0
        };
        // 执政党的施政纲领：威权一路多要一档军备，自由一路少要一档(见 GovernmentProgramSystem)
        if (kind == Arms) wanted += GovernmentProgramSystem.ArmsBias(empire);
        return Mathf.Clamp(slump ? wanted - 1 : wanted, 0, MaxLevel);
    }
}
