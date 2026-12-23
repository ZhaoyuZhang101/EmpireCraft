using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 皇帝自己册立储君(用户 2026-12-16 "皇帝自己也可以册立啊")。以前只有派系上奏"册立储君"、宠妃争储、废太子才有钦定，
// 平常的皇帝一辈子不立，储君全按继承法算，身后还当"没有册立储君"闹诸王争位：
//   · 有皇子：皇帝到了年纪，每年有机会册立——多半就是按继承法该立的那位，明君更肯舍长立贤；
//   · 没有可继位的子嗣：年纪再大些，从宗室诸王里择亲近的立，日后有了子嗣再让位(见 EmpireCraftKingdomBehCheckHeir.DesignationPool)。
// 立过的不再重立，改立走废太子那几条。秘密立储、选帝、强者继承的不立；席位亲自领着的由他自己定；交给 AI 的，它没立就照常册立，立过的几年内不改。
// 年纪与机会在 GenealogyRules.json
public static class HeirNamingSystem
{
    public static void Yearly(Empire empire)
    {
        try
        {
            Kingdom core = empire?.CoreKingdom;
            PersonView emperor = empire == null ? default : empire.EmperorPerson;
            if (core?.data == null || core.isRekt() || !emperor.Alive || !Applies(empire, core)) return;
            if (core.HasDesignatedHeir() && core.DesignatedHeirPerson().Alive) return;
            GenealogyRules rules = GenealogyRules.Config;
            bool children = EmpireCraftKingdomBehCheckHeir.HeirCandidateCount(core) > 0;
            if (!rules.NamesHeir(emperor.Age, children, UnityEngine.Random.value)) return;
            List<PersonView> pool = EmpireCraftKingdomBehCheckHeir.DesignationPool(core).Where(person => person.Age >= rules.heir_youngest).ToList();
            PersonView pick = children ? Choose(core, emperor, pool, rules) : pool.FirstOrDefault();
            if (!pick.Alive) return;
            Name(core, emperor, pick);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][立储] 皇帝册立储君失败: {exception.Message}");
        }
    }

    // 册立(皇帝每年自己立的、谋划「立储」立的，见 PrinceStruggleSystem.Plots)：原先另有钦定的储君在世，算废储改立
    public static void Name(Kingdom core, PersonView ruler, PersonView pick)
    {
        PersonView before = core.HasDesignatedHeir() ? core.DesignatedHeirPerson() : default;
        bool deposes = before.Alive && before.Id != pick.Id;
        string key = deposes ? "prince_deposed_history" : EmpireCraftKingdomBehCheckHeir.HeirCandidateCount(core) > 0 ? "emperor_names_heir_history" : "emperor_names_kinsman_history";
        core.DesignateHeir(pick);
        core.SetHeir(pick);
        // 太子、世子照名分写；旁支入嗣、还没受朝廷册封的封国嗣子写"储君"(见 RoyalStyle)
        string style = RoyalStyle.HeirOf(pick.Identity);
        if (string.IsNullOrEmpty(style)) style = LM.Get("clan_profile_heir");
        string text = deposes ? string.Format(LM.Get(key), ruler.Name, before.Name, pick.Name) : string.Format(LM.Get(key), ruler.Name, pick.Name, style);
        Empire empire = core.GetEmpire();
        if (empire?.CoreKingdom == core)
        {
            empire.RecordHistory(directContent: text, actorId: ruler.Id, kingdomId: core.id);
            TranslateHelper.LogEventMessage(text, core);
        }
        else EventRecorder.Record(core, text, ruler);
        void Note(PersonView who, string line)
        {
            if (who.Identity != null) who.Note(line, relatedActorId: ruler.Body?.id ?? -1L, relatedIdentityId: ruler.Identity?.id ?? -1L, major: true);
        }
        if (deposes) Note(before, string.Format(LM.Get("bio_heir_deposed"), ruler.Name, pick.Name));
        Note(pick, string.Format(LM.Get("bio_named_heir"), ruler.Name, style));
    }

    private static bool Applies(Empire empire, Kingdom core) =>
        // 藩国的世子要向所奉的朝廷请封(见 FiefHeirSystem)，不自己册立
        MayName(core) && !VassalCourt.Petitions(VassalCourt.LordOf(core), core) && !TerminalHost.HoldsAffair(empire) && !AiRulerBook.Settled(core, "heir");

    // 这一国的储君能不能由国君册立：世袭的；秘密立储、选帝、强者继承的不行
    public static bool MayName(Kingdom core)
    {
        Regime regime = core.GetRegime();
        Empire empire = core.GetEmpire();
        return regime != null && regime.GetLeaderSelectMethod() == LeaderSelectMethod.Succession && core.GetSuccessionLaw() != SuccessionLawType.强者继承法 &&
               !LateImperialSystem.SecretSuccession(core) && !(empire?.CoreKingdom == core && HolyRomanSystem.HasDiet(empire)) && !PapacySystem.ElectsRuler(core) &&
               !TransmigrantSystem.IsTransmigrant(core);
    }

    // 按继承法该立的那位；立贤的机会掷中时，成年皇子里才具最高的
    private static PersonView Choose(Kingdom core, PersonView emperor, List<PersonView> pool, GenealogyRules rules)
    {
        if (UnityEngine.Random.value < (emperor.HasTrait(RulerQualitySystem.Wise) ? rules.heir_by_merit_wise : rules.heir_by_merit))
        {
            PersonView able = pool.Where(person => person.Adult).OrderByDescending(person => LateImperialSystem.Ability(person)).FirstOrDefault();
            if (able.Alive) return able;
        }
        PersonView lawful = core.GetHeirPerson();
        PersonView found = pool.FirstOrDefault(person => lawful.Identity != null && person.Identity?.id == lawful.Identity.id);
        // 该立的还太小：再等等
        return found;
    }
}
