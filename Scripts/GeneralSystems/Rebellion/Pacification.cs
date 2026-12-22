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

// 招抚流寇、受抚复叛(用户 2026-12-22 "还有什么符合历史的末年设定能加"，"先做前三条"；安置选"按强弱分"，复叛四样全要)：
//   · 招抚(见 TempFac_招抚流寇)：流寇势穷(据着的城全被围，或兵不到朝廷正规军几成)时朝堂才议得上；肯不肯受抚看处境与首领。
//     受抚就停战：兵强的(兵到朝廷几成、或据着两座城以上)带着原部和所据之城归入帝国，安插成一镇(世袭军府，首领做节度使)；
//     兵弱的城还原主，兵编进官军，首领统领这支军；
//   · 抚饷：安插的一镇每年照兵数从朝廷国库领，给不足算欠；
//   · 复叛：安插的一镇头一年不叛，此后每年有机会——欠了抚饷的那年另加，首领有野心、朝廷势衰(天命跌破三十或京师被围)各翻倍；
//     削藩点到它、朝廷裁驿裁兵时当场看叛不叛。复叛就出帝国、与朝廷开战，带走官给的粮械(各军组织度、补给满)，照旧流窜；
//     满 settle_years 年没叛就当寻常军府。打散编进官军的不另记(欠饷照旧可能投敌，见 CorpsSystem)。
// 数在 LateDynastyRules.json 的 pacify 一节。年结(见 LateDynasty)，只在主线程
public static class Pacification
{
    private static LateDynastyRules.PacifyRules Rules => LateDynastyRules.Config.pacify;
    private const string Tag = "[EmpireCraft][招抚]";

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    private static float YearsSince(double at) =>
        at < 0d || World.world.getCurWorldTime() < at ? 0f : (float)Date.getYearsSince(at);

    private static bool Ambitious(PersonView person) =>
        person.Exists && (person.HasTrait("ambitious") || person.HasTrait("evil"));

    #region 对外

    // 势穷、与本帝国交战的流寇：兵多的在前
    public static List<Kingdom> Cornered(Empire empire)
    {
        var list = new List<Kingdom>();
        if (!Rules.enabled || empire?.CoreKingdom == null || World.world?.wars == null) return list;
        float court = CorpsSystem.Strength(empire.CoreKingdom, false);
        foreach ((Kingdom band, _) in RovingBands.Against(empire))
            if (Rules.Plight(RovingBands.Besieged(band), CorpsSystem.Strength(band, true), court)) list.Add(band);
        return list.OrderByDescending(band => CorpsSystem.Strength(band, true)).ToList();
    }

    // 朝堂议题的紧迫度(见 LateDynasty.Urgency)
    public static float Urgency(Empire empire) => Cornered(empire) is { Count: > 0 } list ? 8f + list.Count * 4f : 0f;

    // 受抚安插的一镇
    public static bool Pacified(Kingdom kingdom) => Alive(kingdom) && kingdom.GetOrCreate().pacified_at >= 0d;

    // 招抚(见 TempFac_招抚流寇)：挑兵最多的一股势穷的流寇；返回结果的一句话
    public static string Offer(Empire empire)
    {
        List<Kingdom> bands = Cornered(empire);
        if (bands.Count == 0) return LM.Get("claim_outcome_招抚流寇_none");
        Kingdom band = bands[0], core = empire.CoreKingdom;
        Kingdom lord = RovingBands.LordOf(band);
        if (!Alive(lord)) lord = core;
        PersonView head = band.RulerPerson();
        string name = band.GetKingdomName();
        if (UnityEngine.Random.value >= Rules.AcceptChance(RovingBands.Besieged(band), Ambitious(head)))
        {
            Note(empire, string.Format(LM.Get("pacify_refused_history"), name, head.Exists ? head.Name : name), head, band);
            return string.Format(LM.Get("claim_outcome_招抚流寇_refused"), name);
        }
        float men = CorpsSystem.Strength(band, true), court = CorpsSystem.Strength(core, false);
        int cities = band.cities?.Count(Alive) ?? 0;
        try
        {
            return Rules.Garrison(men, court, cities) ? Settle(empire, band, head, men) : Disband(empire, band, lord, head, men);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{Tag} {name} 受抚结算失败: {exception.Message}");
            return LM.Get("claim_outcome_招抚流寇_none");
        }
    }

    // 削藩点到它(见 TempFac_削藩)：当场看叛不叛；叛了返回 true(削藩作罢)
    public static bool OnCurbed(Kingdom kingdom)
    {
        if (!Rules.enabled || !Pacified(kingdom) || kingdom.GetEmpire() is not Empire empire) return false;
        return UnityEngine.Random.value < Rules.relapse_curbed && Relapse(empire, kingdom, "curbed");
    }

    // 裁驿裁兵(见 GarrisonMutiny.Cut)：各镇当场看叛不叛
    public static void OnCut(Empire empire)
    {
        if (!Rules.enabled || empire?.kingdoms_list == null) return;
        foreach (Kingdom member in empire.kingdoms_list.ToList())
            if (Pacified(member) && UnityEngine.Random.value < Rules.relapse_cut) Relapse(empire, member, "cut");
    }

    #endregion

    #region 受抚

    // 停掉它与本帝国各家的仗
    private static void EndWars(Kingdom band, Empire empire)
    {
        foreach (War war in band.getWars().ToList())
        {
            if (war?.data == null || war.hasEnded()) continue;
            Kingdom other = war.isAttacker(band) ? war.getMainDefender() : war.getMainAttacker();
            if (other == null || other.GetEmpire() == empire || FrontSystem.Realm(other) == empire.CoreKingdom)
                World.world.wars.endWar(war, WarWinner.Peace);
        }
    }

    // 兵强的：带着原部和所据之城归入帝国，安插成一镇(同霸府另置一镇，见 HegemonCourt.Decree)
    private static string Settle(Empire empire, Kingdom band, PersonView head, float men)
    {
        string name = band.GetKingdomName();
        City seat = Alive(band.capital) ? band.capital : band.cities.FirstOrDefault(Alive);
        if (seat == null) return LM.Get("claim_outcome_招抚流寇_none");
        EndWars(band, empire);
        if (!Alive(band)) return LM.Get("claim_outcome_招抚流寇_none");
        empire.join(band, pForce: true, pLegitimacyTransfer: true);
        if (band.GetEmpire() != empire)
        {
            LogService.LogWarning($"{Tag} {name} 受抚没能并入 {empire.GetEmpireName()}");
            return LM.Get("claim_outcome_招抚流寇_none");
        }
        band.SetFiedTimestamp(World.world.getCurWorldTime());
        band.SetRegimeType(RegimeType.LvLing);
        band.LoadRegime();
        SouthernGarrisonSystem.Convert(band);
        SouthernGarrisonSystem.Recolor(empire);
        World.world.zone_calculator?.dirtyAndClear();
        var data = band.GetOrCreate();
        Forget(data);
        data.pacified_at = World.world.getCurWorldTime();
        data.pacified_empire = empire.id;
        ClearRoving(data);
        string leader = head.Exists ? head.Name : name;
        Note(empire, string.Format(LM.Get("pacify_garrison_history"), name, leader, band.GetKingdomName(), seat.GetCityName(),
            UnityEngine.Mathf.RoundToInt(men)), head, band);
        return string.Format(LM.Get("claim_outcome_招抚流寇_garrison"), name, seat.GetCityName(), band.GetKingdomName());
    }

    // 兵弱的：城还原主，兵编进官军(照官军的兵额养)，首领统领这支军
    private static string Disband(Empire empire, Kingdom band, Kingdom lord, PersonView head, float men)
    {
        string name = band.GetKingdomName();
        EndWars(band, empire);
        if (!Alive(band)) return LM.Get("claim_outcome_招抚流寇_none");
        List<CorpsData> corps = CorpsSystem.Of(band).Where(item => item != null && item.strength >= 1f)
            .OrderByDescending(item => item.strength).ToList();
        foreach (CorpsData item in corps)
        {
            CorpsSystem.CaptureCorps(band, item, lord);
            item.manual = false;
        }
        foreach (City city in band.cities.Where(Alive).ToList()) city.joinAnotherKingdom(lord);
        bool led = corps.Count > 0 && head.Alive && CorpsSystem.AssignGeneral(lord, corps[0], head);
        int count = UnityEngine.Mathf.RoundToInt(men);
        string text = led
            ? string.Format(LM.Get("pacify_disband_history"), name, count, lord.GetKingdomName(), head.Name)
            : string.Format(LM.Get("pacify_disband_nohead_history"), name, count, lord.GetKingdomName());
        Note(empire, text, head, lord);
        return led
            ? string.Format(LM.Get("claim_outcome_招抚流寇_disband"), name, count, head.Name)
            : string.Format(LM.Get("claim_outcome_招抚流寇_disband_nohead"), name, count);
    }

    private static void ClearRoving(KingdomExtension.KingdomExtraData data)
    {
        data.roving_since = -1d;
        data.roving_settled = -1d;
        data.roving_breakouts = 0;
        data.roving_big_city = -1L;
        data.mutiny_home_city_id = -1L;
    }

    private static void Forget(KingdomExtension.KingdomExtraData data)
    {
        data.pacified_at = -1d;
        data.pacified_empire = -1L;
        data.pacified_unpaid = 0;
    }

    private static void Note(Empire empire, string text, PersonView person, Kingdom kingdom)
    {
        EventRecorder.Record(empire, text, person, kingdom);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"{Tag} {text}");
    }

    #endregion

    #region 抚饷与复叛

    // 朝廷势衰：天命跌破线，或京师被围
    private static bool Weak(Empire empire)
    {
        if (empire.Mandate < Rules.relapse_mandate) return true;
        City capital = empire.CoreKingdom?.capital;
        return Alive(capital) && FrontSystem.Besieged(CityPopulationSystem.Get(capital));
    }

    public static void Yearly(Empire empire)
    {
        if (!Rules.enabled || empire?.CoreKingdom == null || empire.kingdoms_list == null) return;
        Kingdom core = empire.CoreKingdom;
        bool weak = Weak(empire), relapsed = false;
        foreach (Kingdom member in empire.kingdoms_list.ToList())
        {
            if (!Pacified(member) || member == core) continue;
            var data = member.GetOrCreate();
            float years = YearsSince(data.pacified_at);
            if (data.pacified_empire != empire.id || years >= Rules.settle_years)
            {
                Forget(data);
                continue;
            }
            // 抚饷：朝廷国库照兵数给，给不足算欠
            int due = Rules.Pay(CorpsSystem.Strength(member, true));
            bool paid = due <= 0 || TreasurySystem.TrySpend(core, due, TreasuryCategory.Military, discretionary: false);
            if (paid && due > 0) member.AddMoney(due, TreasuryCategory.InternalTransfer);
            data.pacified_unpaid = paid ? 0 : data.pacified_unpaid + 1;
            bool ambitious = Ambitious(member.RulerPerson());
            float chance = Rules.RelapseChance(years, !paid, ambitious, weak);
            // 一个帝国一年至多叛一起(别的镇抚饷照发)
            if (relapsed || chance <= 0f || UnityEngine.Random.value >= chance) continue;
            relapsed = Relapse(empire, member, !paid ? "unpaid" : weak ? "weak" : ambitious ? "ambition" : "plain");
        }
    }

    // 复叛：照起事的规矩(以本国官爵相称)出帝国、与朝廷开战，起因照它当初起事的缘由；带走官给的粮械，照旧流窜(见 RovingBands)
    private static bool Relapse(Empire empire, Kingdom member, string why)
    {
        Kingdom core = empire.CoreKingdom;
        if (!Alive(member) || member == core || !Alive(member.capital) || !member.HasRulerPerson() || core == null ||
            !RebellionSystem.CanAttempt(member) || SecessionGate.Forbids("受抚复叛", member.GetKingdomName())) return false;
        var data = member.GetOrCreate();
        string reason = data.last_rebellion_cause?.reason_key;
        if (string.IsNullOrEmpty(reason) || !LateDynasty.Commoner(reason) && reason != "rebellion_reason_mutiny")
            reason = "rebellion_reason_harsh_rule";
        string detail = LM.Get("pacify_relapse_" + why);
        string before = member.GetKingdomName();
        RebellionCauseData cause = RebellionSystem.Capture(core, member.capital, reason, detail);
        // 以本国官爵相称：要在离开帝国之前起事(见 KingdomExtension.StartLocalRebelling)
        if (!member.StartLocalRebelling(EmpireWarType.地方独立)) return false;
        empire.leave(member);
        member.GetRegime()?.SetAllowDiplomacy(true);
        member.GetRegime()?.SetAllowArmy(true);
        War war = DiplomacyHelpers.wars.newWar(member, core, WarTypeLibrary.normal);
        war?.SetEmpireWarType(EmpireWarType.地方独立);
        RebellionSystem.Record(member, war, cause);
        Forget(data);
        ClearRoving(data);
        foreach (CorpsData corps in CorpsSystem.Of(member))
        {
            corps.org = 100f;
            corps.supply = 1f;
        }
        PersonView head = member.RulerPerson();
        Note(empire, string.Format(LM.Get("pacify_relapse_history"), before, head.Exists ? head.Name : before, detail), head, member);
        return true;
    }

    #endregion
}
