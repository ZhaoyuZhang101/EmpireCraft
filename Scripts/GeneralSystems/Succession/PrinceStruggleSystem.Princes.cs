using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 诸王之乱(用户 2026-12-23 举"八王之乱"，选"立了储君也可能乱")：以前只在没册立储君就驾崩时才争，三份存档四百来位君主里几家并起的只见一次。
// 现在新君即位头几年里，每年看一回：新君年幼、资质差或受制于权臣外戚，就藩诸王又有两家以上够强、合起来的国力够得着朝廷几成，
// 就有机会并起争位——最强的两家必起，余下的各掷一次，至多八家；同一朝闹过一回隔些年再说。
// 打起来之后同原来的诸王之乱(各打一场，谁攻下京城谁即位)；草原那边算进中原有隙，打得越久隙越大(见 NomadSouth.PrincesWarYears)。
// 数在 LateDynastyRules.json 的 princes 一节
public static partial class PrinceStruggleSystem
{
    private static LateDynastyRules.PrincesRules PrinceRules => LateDynastyRules.Config.princes;

    // 每年(见 RoyalHouseSystem.EmpireYear)
    public static void YearlyPrinces(Empire empire)
    {
        LateDynastyRules.PrincesRules rules = PrinceRules;
        Kingdom core = empire?.CoreKingdom;
        var state = empire?.data?.constitutional_economy;
        if (!rules.enabled || core?.data == null || state == null || empire.kingdoms_list == null) return;
        PersonView emperor = empire.EmperorPerson;
        double now = World.world.getCurWorldTime(), since = empire.data.newEmperor_timestamp;
        if (!emperor.Alive || since < 0d || now < since || !rules.Fresh(Date.getYearsSince(since))) return;
        if (state.princes_rose_at >= 0d && now >= state.princes_rose_at && Date.getYearsSince(state.princes_rose_at) < rules.cooldown_years) return;
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(emperor);
        bool controlled = empire.data.is_been_controlled && !MilitaryRegency.Active(empire);
        float weakness = rules.Weakness(grade == RulerQualitySystem.Grade.Minor, grade == RulerQualitySystem.Grade.Weak,
            grade is RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute or RulerQualitySystem.Grade.Tyrant, controlled);
        if (weakness <= 0f || UnityEngine.Random.value >= rules.Chance(weakness)) return;
        // 君位不世袭的不争；周制春秋战国诸侯另有规则(见 ZhouEraSystem)；已经在打内战的不再添一场
        if (!EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKing.NeedSuccession(core) ||
            ZhouEraSystem.RoyalReclaimBlocked(empire) || RebellionSystem.RebellionsBanned() || NomadSouth.InCivilWar(empire)) return;
        List<(PersonView prince, Kingdom fief)> princes = StrongPrinces(empire, emperor);
        if (!rules.Strong(princes.Count, princes.Sum(item => item.fief.GetNationalPower()), core.GetNationalPower())) return;
        string cause = grade == RulerQualitySystem.Grade.Minor ? "princes_strife_minor_history"
            : controlled ? "princes_strife_controlled_history" : "princes_strife_unfit_history";
        if (RiseOfPrinces(empire, emperor, princes, rules.join_chance, rules.least, cause) > 0) state.princes_rose_at = now;
    }

    // 宗室里就藩为王、实力不弱于新君几成的，强的在前。
    // 就藩之王按成员国的君主认(君主改纯数据后多没有实体，不在宗族的在世实体名单里，以前从那张名单里筛，
    // 纯净地图下一位也筛不到，诸王之乱永远起不来，见 KingdomRulers)：起兵的是他的国，名字、实力按人读，不必落成。
    // 共主兼领的只按主位那一国算一回
    private static List<(PersonView prince, Kingdom fief)> StrongPrinces(Empire empire, PersonView emperor)
    {
        Kingdom core = empire.CoreKingdom;
        SpecificClan clan = empire.EmpireSpecificClan ?? FactionPeople.ClanOf(emperor);
        if (core?.data == null || clan == null || empire.kingdoms_list == null) return new List<(PersonView, Kingdom)>();
        float emperorStrength = Mathf.Max(1f, PersonStrength(emperor)) / (emperor.Adult ? 1f : 1.5f);
        long emperorIdentity = emperor.Identity?.id ?? -1L;
        return empire.kingdoms_list.ToList()
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != core && kingdom.GetEmpire() == empire)
            .Select(kingdom => (prince: kingdom.RulerPerson(), fief: kingdom))
            .Where(item => item.prince.Alive && item.prince.Adult && (emperor.Body == null || item.prince.Body != emperor.Body) &&
                           (item.prince.Identity == null || item.prince.Identity.id != emperorIdentity) &&
                           KingdomRulers.RealmOf(item.prince) == item.fief && FactionPeople.ClanOf(item.prince) == clan &&
                           PersonStrength(item.prince) >= emperorStrength * PrinceRules.rise_ratio)
            .OrderByDescending(item => PersonStrength(item.prince)).Take(PrinceRules.most).ToList();
    }
}
