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
// 立过的不再重立，改立走废太子那几条。秘密立储、选帝、强者继承的不立；席位亲自领着的、把立嗣交给 AI 的由他们自己定。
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
            core.DesignateHeir(pick);
            core.SetHeir(pick);
            string text = string.Format(LM.Get(children ? "emperor_names_heir_history" : "emperor_names_kinsman_history"), emperor.Name, pick.Name);
            empire.RecordHistory(directContent: text, actorId: emperor.Id, kingdomId: core.id);
            TranslateHelper.LogEventMessage(text, core);
            if (pick.Identity != null)
                pick.Note(string.Format(LM.Get("bio_named_heir"), emperor.Name), relatedActorId: emperor.Body?.id ?? -1L,
                    relatedIdentityId: emperor.Identity?.id ?? -1L, major: true);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][立储] 皇帝册立储君失败: {exception.Message}");
        }
    }

    private static bool Applies(Empire empire, Kingdom core)
    {
        Regime regime = core.GetRegime();
        return regime != null && regime.GetLeaderSelectMethod() == LeaderSelectMethod.Succession && core.GetSuccessionLaw() != SuccessionLawType.强者继承法 &&
               !LateImperialSystem.SecretSuccession(core) && !HolyRomanSystem.HasDiet(empire) && !PapacySystem.ElectsRuler(core) &&
               !TransmigrantSystem.IsTransmigrant(core) && !TerminalHost.HoldsAffair(empire) && !AiRulerBook.Reserves(core, "heir");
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
