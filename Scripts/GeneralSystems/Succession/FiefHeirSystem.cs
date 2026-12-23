using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世子请封(用户 2026-12-23 "名分和请封一起做")。华夏一系帝国里世袭的封国：
//   · 国君到了年纪，每年有机会上表请立嗣子；朝廷照准就册为世子(同时钦定，继承法不再另排)；
//   · 朝廷也可能不准：封国对朝廷积怨深、正行推恩令的更容易驳回，天命衰微的朝廷不敢多驳。驳回的几年后再请，封国添一笔不满；
//   · 世子即位不必再议，直接受册(见 VassalInvestitureService.OnVassalSuccession)；
//   · 没册过世子国君就死了：仍按继承法接位，但推恩时多分出几城，也可能干脆除国、嗣子只留食邑(见 GraceEdictService)。
// 帝国外头的藩国(朝鲜一类、称藩的诸侯、立了朝堂的国公，见 VassalCourt)同样向所奉的朝廷请封(用户 2026-12-23 "要像中央请示")。
// 春秋以后周王室管不了诸侯，霸府时局里没立朝堂的镇也不听朝廷的，都不走这一套。数值在 GenealogyRules.json 的 fief_heir
public static class FiefHeirSystem
{
    private static GenealogyRules.FiefHeir Rules => GenealogyRules.Config.fief_heir;

    // 这个封国的嗣子要不要朝廷册封才算世子
    public static bool NeedsPatent(Empire empire, Kingdom fief) =>
        Applies(empire) && (RoyalStyle.IsFief(empire, fief) && !HegemonCourt.IsLord(fief) || VassalCourt.Petitions(empire, fief));

    private static bool Applies(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.CoreKingdom?.data == null || empire.CoreKingdom.isRekt() ||
            RepublicSystem.IsRepublic(empire) || ZhouEraSystem.RoyalReclaimBlocked(empire)) return false;
        string culture = CultureDoctrines.CultureOf(empire);
        return !string.IsNullOrEmpty(culture) && CultureDoctrines.IsHuaxia(culture);
    }

    public static bool Invested(Kingdom fief, PersonalClanIdentity person) =>
        person != null && fief?.data != null && fief.GetOrCreate().heir_invested_identity == person.id;

    public static void Yearly(Empire empire)
    {
        if (!Applies(empire)) return;
        foreach (Kingdom fief in empire.kingdoms_list.Concat(VassalCourt.VassalsOf(empire)).ToList())
        {
            try
            {
                if (NeedsPatent(empire, fief)) Petition(empire, fief);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][请封] 封国请立世子失败: {exception.Message}");
            }
        }
    }

    private static void Petition(Empire empire, Kingdom fief)
    {
        PersonView ruler = fief.RulerPerson();
        if (!ruler.Alive || fief.IsLocalRebelling() || fief.IsFactionRebelling()) return;
        KingdomExtension.KingdomExtraData data = fief.GetOrCreate();
        if (data.heir_invested_identity > 0)
        {
            PersonalClanIdentity held = SpecificClanManager.getPerson(data.heir_invested_identity);
            if (held?.is_alive == true && held.id != ruler.Identity?.id && fief.IsDesignatedHeir(held)) return;
            // 世子没了、即位了、被改立了：另请
            data.heir_invested_identity = -1L;
        }
        if (!HeirNamingSystem.MayName(fief)) return;
        double now = World.world.getCurWorldTime();
        int refusedYears = data.heir_refused_at < 0d || data.heir_refused_at > now ? int.MaxValue : Date.getYearsSince(data.heir_refused_at);
        if (!Rules.Asks(ruler.Age, refusedYears, UnityEngine.Random.value)) return;
        PersonView pick = Candidate(fief);
        if (!pick.Alive) return;

        Kingdom core = empire.CoreKingdom;
        int opinion = World.world.diplomacy?.getOpinion(fief, core)?.total ?? 0;
        // 席位亲自领着的皇帝：例行的请封照准，朝廷不替他驳
        if (!TerminalHost.HoldsAffair(empire) &&
            UnityEngine.Random.value < Rules.RefuseChance(opinion, GraceEdictService.IsActive(empire), empire.Mandate))
        {
            data.heir_refused_at = now;
            // 帝国外的藩国：不满记在离心上
            if (fief.GetEmpire() == empire) VassalReduction.Resent(empire, fief, Rules.refuse_resent);
            else data.leave_taken_alliance_preference = Math.Min(1f, data.leave_taken_alliance_preference + GenealogyRules.Config.vassal_court.refuse_leaving);
            Record(empire, fief, pick, "fief_heir_refused_history", fief.GetKingdomName(), ruler.Name, pick.Name);
            return;
        }
        fief.DesignateHeir(pick);
        fief.SetHeir(pick);
        data.heir_invested_identity = pick.Identity.id;
        data.heir_refused_at = -1d;
        string style = RoyalStyle.HeirOf(pick.Identity);
        if (string.IsNullOrEmpty(style)) style = LM.Get(fief.GetEmpire() == empire ? "royal_style_heir_fief" : "royal_style_heir_realm");
        Record(empire, fief, pick, "fief_heir_invested_history", fief.GetKingdomName(), ruler.Name, pick.Name, style);
        pick.Note(string.Format(LM.Get("bio_fief_heir_invested"), fief.GetKingdomName(), style), relatedActorId: ruler.Body?.id ?? -1L,
            relatedIdentityId: ruler.Identity?.id ?? -1L, major: true);
    }

    // 请立谁：国君自己定过的照他定的，没定过的照继承法；都要是亲生子嗣、过了年纪
    private static PersonView Candidate(Kingdom fief)
    {
        PersonView wanted = fief.HasDesignatedHeir() ? fief.DesignatedHeirPerson() : default;
        if (!wanted.Alive) wanted = fief.GetHeirPerson();
        long id = wanted.Alive ? wanted.Identity?.id ?? -1L : -1L;
        return id <= 0 ? default : EmpireCraftKingdomBehCheckHeir.HeirCandidatePeople(fief)
            .FirstOrDefault(person => person.Identity?.id == id && person.Age >= Rules.youngest);
    }

    // 新君即位：是不是受过册的世子。问过就销掉，新君的世子要另请
    public static bool Redeem(Kingdom fief, Actor heir)
    {
        KingdomExtension.KingdomExtraData data = fief.GetOrCreate();
        long id = data.heir_invested_identity;
        data.heir_invested_identity = -1L;
        return id > 0 && heir?.GetPersonalIdentity()?.id == id;
    }

    // 国君身故分封国时：生前定下的嗣子排在最前(以前一律长房承国，定过幼子的也白定)
    public static List<PersonalClanIdentity> HeirFirst(Kingdom fief, List<PersonalClanIdentity> sons)
    {
        PersonalClanIdentity named = fief.HasDesignatedHeir() ? fief.DesignatedHeirPerson().Identity : null;
        return named == null ? sons : sons.OrderByDescending(son => son.id == named.id).ToList();
    }

    // 国君身故时分出去几城：受过册的照常例，没册过的多分
    public static int Cuts(bool lacksPatent, int otherCities, int youngerSons) =>
        lacksPatent ? Rules.Cuts(otherCities, youngerSons) : GraceEdictRules.Cuts(otherCities, youngerSons);

    public static bool RollRevert() => UnityEngine.Random.value < Rules.revert;

    private static void Record(Empire empire, Kingdom fief, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        empire.RecordHistory(directContent: text, actorId: person.Body?.id ?? -1L, kingdomId: fief.id);
        // 一代一次的例行事，不上屏幕
        TranslateHelper.LogEventOnly(text, fief);
    }
}
