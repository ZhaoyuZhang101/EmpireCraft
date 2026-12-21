using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 施政纲领(用户 2026-12-20 "理念和政党还是政府的融合性不够好")：以前执政党能改的只有宪法议程一条一条地提，
// 税按国库自动调、军备按国力和阵营定、福利只靠朝议诉求，换谁上台国家都差不多。现在执政党上台带一套纲领，
// 按它的纲领坐标(见 PartyPlatformSystem.Platform、IdeologyAxes：E 公平市场、P 民主威权)定：
//   · 福利：越靠公平越想多发(E ≤ -30 三档、≤ 0 两档、≤ 40 一档、再靠市场不发)，库银够两年才加；
//   · 税赋：左翼加赋办事(自动加赋的上限高一成、减赋要苛政 80 以上)，右翼减税(库银够一年半、苛政四成就减，见 FiscalAdjustment)；
//   · 军备：威权一路(P ≥ 50)多要一档，民主一路(P ≤ -50)少要一档(见 NationalProgramSystem.Wanted)；
//   · 换了执政党，福利每年往新纲领挪一档，政策就跟着回摆；朝议诉求照旧能改，纲领每年往回拉。
// 有政党政治、执政党才动；上台那年记一笔纲领。数值都是模组自己的规则。
public static class GovernmentProgramSystem
{
    private const float WelfareReserveYears = 2f;

    private static ConstitutionalEconomyState State(Empire empire) => empire?.data?.constitutional_economy;

    private static FixedFaction Governing(Empire empire) =>
        empire?.data != null && PartySystem.IsActive(empire) ? PartySystem.GetGovernmentParty(empire) : null;

    internal static IdeologyPoint? Position(Empire empire) =>
        Governing(empire) is { } party ? party.IsParty ? PartyPlatformSystem.Platform(party) : PartySystem.GetPosition(PartySystem.LeaningOf(party)) : null;

    // 福利想要几档(没有执政党为 -1：不管)
    public static int WelfareTarget(Empire empire)
    {
        if (Position(empire) is not { } at) return -1;
        return at.E <= -30f ? 3 : at.E <= 0f ? 2 : at.E <= 40f ? 1 : 0;
    }

    // 税赋取向：1 加赋办事，-1 减税，0 照国库
    public static int TaxLean(Empire empire)
    {
        if (Position(empire) is not { } at) return 0;
        return at.E <= -30f ? 1 : at.E >= 40f ? -1 : 0;
    }

    // 军备多要还是少要一档
    public static int ArmsBias(Empire empire)
    {
        if (Position(empire) is not { } at) return 0;
        return at.P >= 50f ? 1 : at.P <= -50f ? -1 : 0;
    }

    // 每年(PartyFinanceSystem.Yearly)：福利往纲领挪一档；换了执政党记一笔纲领
    public static void Yearly(Empire empire)
    {
        ConstitutionalEconomyState state = State(empire);
        FixedFaction party = Governing(empire);
        if (state == null || party == null || empire.CoreKingdom == null) return;
        int target = WelfareTarget(empire);
        if (target >= 0 && target != state.welfare_level)
        {
            int next = state.welfare_level + (target > state.welfare_level ? 1 : -1);
            bool affordable = next < state.welfare_level ||
                              empire.CoreKingdom.GetMoney() >= ConstitutionalEconomySystem.GetWelfareAnnualCost(empire, next) * WelfareReserveYears;
            if (affordable && !EconomicCycleSystem.WelfareSuspended(empire)) state.welfare_level = Mathf.Clamp(next, 0, 3);
        }
        if (party.GoverningSince < 0d || party.ProgramAnnouncedAt >= party.GoverningSince) return;
        party.ProgramAnnouncedAt = World.world.getCurWorldTime();
        Announce(empire, party, target);
    }

    private static void Announce(Empire empire, FixedFaction party, int welfare)
    {
        var items = new List<string>();
        if (welfare >= 0) items.Add(string.Format(LM.Get("government_program_welfare"), welfare));
        int tax = TaxLean(empire);
        if (tax != 0) items.Add(LM.Get(tax > 0 ? "government_program_tax_raise" : "government_program_tax_cut"));
        int arms = ArmsBias(empire);
        if (arms != 0) items.Add(LM.Get(arms > 0 ? "government_program_arms_up" : "government_program_arms_down"));
        if (items.Count == 0) return;
        EventRecorder.RecordRoutine(empire, string.Format(LM.Get("government_program_history"), empire.GetEmpireFullName(), party.Name,
            string.Join(LM.Get("list_separator"), items)));
    }
}
