using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 派系的战和倾向(用户 2026-12-10 "朝堂的派系还是太固定了"，丙期"立场会变")：
// 每派一个倾向值(-100 主和 ~ 100 主战，存在 CourtFactionState.lean)，每年向"本色"靠拢两成，再叠上局势的冲击：
//   · 本色：学说/身份(兵家、军功主战，墨家、黄老主和……；固定派系按派系类型)，加首领的性情(嗜血 +25、温和 -25……)；
//   · 失地：主战的一派(本色 ≥15)每失一城 +6，要收复；其余各派每失一城 -6，厌战求和(都至多 30)；
//   · 得地：主战派每得一城 +3，其余 +4(胜则人人言兵，至多 15、20)；
//   · 久战：连着打仗满三年起，主战派以外每年再 -5×(年数-2)(至多 -25)。
// 倾向作用两处：上奏时挑哪件(兵事类议题的紧迫度 ×0.2~1.8，和事类反过来，见 ClaimAgendaSystem.Evaluate)、
// 廷议表态(兵事 +倾向/10、和事 -倾向/10，见 CourtIssues.Stance)。
public static class FactionStanceSystem
{
    private const float PullRate = 0.2f, CityShock = 6f, LossCap = 30f, HawkGainShock = 3f, OtherGainShock = 4f;
    private const float HawkLine = 15f, WarWeariness = 5f, WearinessCap = 25f, UrgencySwing = 0.8f, StanceSwing = 10f;
    public const float HawkShown = 20f;

    // 兵事：开战、收复、扩军、屯戍、劫掠
    private static readonly HashSet<TemporaryFactionType> Hawkish = new()
    {
        TemporaryFactionType.兴兵讨伐, TemporaryFactionType.谋求统一, TemporaryFactionType.对外扩张, TemporaryFactionType.整军经武,
        TemporaryFactionType.招募新军, TemporaryFactionType.扩张地盘, TemporaryFactionType.迫使朝贡, TemporaryFactionType.转军府,
        TemporaryFactionType.屯田实边, TemporaryFactionType.游牧扩张, TemporaryFactionType.劫掠, TemporaryFactionType.恢复圣地
    };

    // 和事：罢兵、岁币、割地、和亲、裁军省费、休养生息、通商
    private static readonly HashSet<TemporaryFactionType> Dovish = new()
    {
        TemporaryFactionType.罢兵议和, TemporaryFactionType.提供岁币, TemporaryFactionType.割让城池, TemporaryFactionType.和亲,
        TemporaryFactionType.撤销军府, TemporaryFactionType.裁省用度, TemporaryFactionType.大赦天下, TemporaryFactionType.开放互市,
        TemporaryFactionType.兴修水利, TemporaryFactionType.通商减税
    };

    private static readonly Dictionary<PartyIdeology, float> IdeologyLean = new()
    {
        [PartyIdeology.Strategists] = 40f, [PartyIdeology.MilitaryMerit] = 40f, [PartyIdeology.Legalism] = 15f,
        [PartyIdeology.ImperialPower] = 10f, [PartyIdeology.Eunuchs] = 5f, [PartyIdeology.GreatClans] = -10f,
        [PartyIdeology.ConsortKin] = -5f, [PartyIdeology.Confucianism] = -20f, [PartyIdeology.Diplomatists] = -15f,
        [PartyIdeology.HuangLao] = -30f, [PartyIdeology.Mohism] = -35f, [PartyIdeology.Agrarianism] = -20f
    };

    private static readonly Dictionary<FactionType, float> TypeLean = new()
    {
        [FactionType.攘夷] = 40f, [FactionType.僭主] = 25f, [FactionType.同化] = 25f, [FactionType.尊王] = 10f,
        [FactionType.中央] = 15f, [FactionType.原始] = 10f, [FactionType.革命] = 20f, [FactionType.共产] = 10f,
        [FactionType.宦官] = 5f, [FactionType.绥靖] = -30f, [FactionType.融入] = -15f, [FactionType.诸侯] = -5f,
        [FactionType.自治] = -10f, [FactionType.外戚] = -5f, [FactionType.共和] = -10f, [FactionType.民主] = -15f
    };

    private static readonly (string trait, float lean)[] TraitLean =
    {
        ("bloodlust", 25f), ("peaceful", -25f), ("ambitious", 10f), ("content", -10f), ("paranoid", 5f)
    };

    public static float Lean(FixedFaction faction)
    {
        // 只读，不替没有朝堂的(议会制)帝国建朝堂数据
        Dictionary<string, CourtFactionState> states = faction?.Empire?.data?.court?.factions;
        return states != null && states.TryGetValue(faction.GetID(), out CourtFactionState data) && data != null ? data.lean : 0f;
    }

    // 本色：学说或派系类型，加首领性情
    public static float Nature(FixedFaction faction)
    {
        if (faction == null) return 0f;
        float lean = faction.IsClique || faction.IsParty || faction.IdeologyChosen
            ? IdeologyLean.TryGetValue(faction.Ideology, out float byIdeology) ? byIdeology : 0f
            : TypeLean.TryGetValue(faction.Type, out float byType) ? byType : 0f;
        PersonView leader = faction.GetLeaderPerson();
        if (leader.Exists)
            foreach ((string trait, float value) in TraitLean)
                if (leader.HasTrait(trait)) lean += value;
        return Mathf.Clamp(lean, -100f, 100f);
    }

    // 每年(朝堂年结，见 CourtSystem.YearlyIfDue)
    public static void Yearly(Empire empire, CourtState state, List<FixedFaction> factions)
    {
        if (empire?.CoreKingdom == null || state == null || factions == null) return;
        int cities = empire.kingdoms_hashset?.Where(kingdom => kingdom != null && !kingdom.isRekt())
            .Sum(kingdom => kingdom.cities?.Count ?? 0) ?? 0;
        int delta = state.last_city_count < 0 ? 0 : cities - state.last_city_count;
        state.last_city_count = cities;
        state.war_years = CorpsSystem.IsAtWar(empire.CoreKingdom) ? state.war_years + 1 : 0;
        int lost = Mathf.Max(0, -delta), gained = Mathf.Max(0, delta);
        foreach (FixedFaction faction in factions)
        {
            CourtFactionState data = CourtSystem.FactionState(empire, faction);
            float nature = Nature(faction);
            if (!data.lean_seeded)
            {
                data.lean = nature;
                data.lean_seeded = true;
                continue;
            }
            bool hawk = nature >= HawkLine;
            float shock = 0f;
            if (lost > 0) shock += hawk ? Mathf.Min(LossCap, lost * CityShock) : -Mathf.Min(LossCap, lost * CityShock);
            if (gained > 0) shock += hawk ? Mathf.Min(15f, gained * HawkGainShock) : Mathf.Min(20f, gained * OtherGainShock);
            if (!hawk && state.war_years >= 3) shock -= Mathf.Min(WearinessCap, WarWeariness * (state.war_years - 2));
            data.lean = Mathf.Clamp(data.lean + (nature - data.lean) * PullRate + shock, -100f, 100f);
        }
    }

    // 议题是兵事(1)、和事(-1)还是都不是(0)
    public static int Kind(TemporaryFactionType issue) => Hawkish.Contains(issue) ? 1 : Dovish.Contains(issue) ? -1 : 0;

    // 上奏挑议题：兵事的紧迫度随主战倾向放大，和事反过来(×0.2~1.8)
    public static float AdjustUrgency(FixedFaction faction, TemporaryFactionType issue, float urgency)
    {
        int kind = Kind(issue);
        if (kind == 0 || urgency <= 0f) return urgency;
        return urgency * Mathf.Clamp(1f + kind * Lean(faction) / 100f * UrgencySwing, 0.2f, 1.8f);
    }

    // 廷议表态的倾向分(±10)
    public static float StanceTerm(FixedFaction faction, TemporaryFactionType issue)
    {
        int kind = Kind(issue);
        return kind == 0 ? 0f : kind * Lean(faction) / 100f * StanceSwing;
    }

    // 界面：主战 / 主和 / 持中 + 数值
    public static string Describe(FixedFaction faction, out string color)
    {
        float lean = Lean(faction);
        color = lean >= HawkShown ? "#E0704A" : lean <= -HawkShown ? "#7FC8A0" : "#C8C0A8";
        string key = lean >= HawkShown ? "faction_lean_hawk" : lean <= -HawkShown ? "faction_lean_dove" : "faction_lean_middle";
        return string.Format(NeoModLoader.General.LM.Get(key), Mathf.RoundToInt(Mathf.Abs(lean)));
    }
}
