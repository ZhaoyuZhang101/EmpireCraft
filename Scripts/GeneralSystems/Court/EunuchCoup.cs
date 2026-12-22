using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 宦官掌禁军(用户 2026-12-22 "继续做剩下几条末年设定")：
//   · 统着最大一支禁军的是宦官，就算宦官掌禁军(宦官掌兵的议题让阉党首领去统，见 TempFac_宦官掌兵)；
//   · 定策：先帝驾崩议立新君，宦官掌禁军的由他定策(排在太后之后、权臣之前)，偏立年幼的(见 SuccessionCouncilSystem)；
//   · 先下手：外朝奏请诛宦官、君主准了，宦官有几成抢先动手(禁军对他忠心、君主昏弱或年幼更容易)：杀了领头上奏的那一派首领，
//     再有几成废了成年的君主，改立宗室里最年幼的(见 TempFac_诛宦官)。
// 算法的数在 LateDynastyRules.json 的 eunuch 一节
public static class EunuchCoup
{
    private const string Tag = "[EmpireCraft][宦官定策]";
    private static LateDynastyRules.EunuchRules Rules => LateDynastyRules.Config.eunuch;

    // 掌着禁军的宦官(没有为空)与他统的那支禁军
    public static PersonView Commander(Empire empire, out CorpsData corps)
    {
        corps = null;
        Kingdom core = empire?.CoreKingdom;
        if (!Rules.enabled || core?.data == null || core.isRekt()) return default;
        CorpsData biggest = PalaceArmySystem.Palace(core).OrderByDescending(item => item.strength).FirstOrDefault();
        if (biggest == null) return default;
        PersonView general = CorpsSystem.GeneralView(biggest);
        if (!general.Alive || !CliqueSystem.IsEunuch(general)) return default;
        corps = biggest;
        return general;
    }

    public static PersonView Commander(Empire empire) => Commander(empire, out _);

    // 宦官定策：年幼的人选加几分(见 SuccessionCouncilSystem.Decide)
    public static float YoungBonus => Rules.young_bonus;

    // 诛宦官准奏之时(见 TempFac_诛宦官)：宦官抢先动手了返回结果的一句话，没动手返回空
    public static string StrikeFirst(Empire empire, FixedFaction proposer)
    {
        PersonView eunuch = Commander(empire, out CorpsData corps);
        if (!eunuch.Alive || corps == null) return null;
        Kingdom core = empire.CoreKingdom;
        PersonView emperor = empire.EmperorPerson;
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(emperor);
        bool weak = grade is RulerQualitySystem.Grade.Weak or RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Minor;
        if (UnityEngine.Random.value >= Rules.StrikeChance(corps.loyalty >= Rules.loyal_line, weak)) return null;
        // 领头上奏的那一派首领遇害
        PersonView victim = proposer?.GetLeaderPerson() ?? default;
        string victimName = victim.Alive ? victim.Name : proposer?.Name ?? LM.Get("label_none");
        if (victim.Alive && !KingdomRulers.IsRulerOf(victim, core))
            FactionPeople.Execute(victim, BiographySystem.Format("death_cause_eunuch_strike", eunuch.Name), eunuch);
        if (proposer != null) CourtSystem.AdjustFaction(empire, proposer, "capital", -20f);
        // 再有几成废立：君主在位又成年的才废
        Actor former = emperor.Body;
        Actor successor = emperor.Alive && emperor.Adult && grade != RulerQualitySystem.Grade.Minor &&
                          UnityEngine.Random.value < Rules.depose ? YoungestKin(empire, former) : null;
        if (successor == null)
        {
            string text = string.Format(LM.Get("eunuch_strike_history"), eunuch.Name, victimName);
            Note(empire, text, eunuch);
            return string.Format(LM.Get("claim_outcome_诛宦官_struck"), eunuch.Name, victimName);
        }
        string formerName = emperor.Name;
        PrinceStruggleSystem.Note(core, successor, PrinceStruggleSystem.NotePalaceCoup);
        KingdomRulers.Vacate(core);
        OfficeObject office = KingdomRulers.Seat(core);
        if (office != null) office.SetActor(successor);
        else KingdomRulers.Appoint(core, successor);
        string deposed = string.Format(LM.Get("eunuch_depose_history"), eunuch.Name, victimName, formerName, successor.getName());
        empire.RecordHistory(directContent: deposed, actorId: successor.id, kingdomId: core.id);
        emperor.Note(deposed, relatedActorId: successor.id);
        successor.RecordPersonalHistory(deposed, relatedActorId: emperor.Id);
        TranslateHelper.LogEventMessage(deposed, core);
        LogService.LogInfo($"{Tag} {deposed}");
        return string.Format(LM.Get("claim_outcome_诛宦官_deposed"), eunuch.Name, victimName, formerName, successor.getName());
    }

    // 改立宗室里最年幼的(四岁以上)；地图上没有就从皇族世系里落成一位成年的
    private static Actor YoungestKin(Empire empire, Actor former)
    {
        Kingdom core = empire.CoreKingdom;
        bool Fit(Actor actor) => actor?.data != null && actor != former && actor.isAlive() && !actor.isRekt() && actor.getAge() >= 4 &&
                                 !actor.IsRulerPerson() && actor.kingdom?.GetEmpire() == empire &&
                                 !EmpireCraftKingdomBehCheckHeir.BarredBySex(core, actor);
        return empire.EmpireSpecificClan?.AllAliveMembers?.Where(Fit).OrderBy(actor => actor.getAge()).FirstOrDefault() ??
               KinRoster.RealizeAdultKin(empire.EmpireSpecificClan, kingdom => kingdom?.GetEmpire() == empire,
                   actor => Fit(actor) && actor.isAdult());
    }

    private static void Note(Empire empire, string text, PersonView person)
    {
        EventRecorder.Record(empire, text, person, empire.CoreKingdom);
        TranslateHelper.LogEventMessage(text, empire.CoreKingdom);
        LogService.LogInfo($"{Tag} {text}");
    }
}
