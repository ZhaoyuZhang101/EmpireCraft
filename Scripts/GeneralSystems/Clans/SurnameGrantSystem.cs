using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 赐国姓(用户 2026-12-24 "赐姓机制没加""比如朱成功""还有后唐")：
//   · 华夏一系的君主制朝廷把皇室的姓赐给臣下：论功时的首功、次功将领(见 WarHonors)，来附的外族国君、本族的藩镇国君(每年)，
//     或在宗族窗口施加影响。都按机会，外族出身的、朝廷到了末世的更容易；世家看重自家郡望，不自动赐；
//   · 受赐的是一国之君、宗子，整支改姓；其余只本人这一房别为一支。本姓记在谱上(见 LineageBook)，档案仍写得出；
//     只是同姓，不是同宗：parent_clan_id 不动，不入继承；
//   · 赐姓那一朝亡了，受赐之家立国可接着打它的国号(见 RealmNamingSystem.SelectGrantedName)，起事可打它的旗号；也可能复本姓。
// 数在 GenealogyRules.json 的 register 一节。只在主线程
public static class SurnameGrantSystem
{
    private static GenealogyRules.Register Rules => GenealogyRules.Config.register;

    // 赐得出国姓的皇室；不赐姓的朝廷为空
    private static SpecificClan House(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() || core?.data == null || core.isRekt() ||
            !RegimeManager.IsMonarchy(core.GetRegime()?.type)) return null;
        string culture = CultureService.GetRealmCulture(core);
        // 姓氏未合一的时代，姓不拿来赐人
        if (InstitutionSystem.GetCultureLine(culture) != "Huaxia" || PrehistoricClanSystem.ShiForming(culture)) return null;
        SpecificClan house = empire.EmpireSpecificClan;
        return string.IsNullOrWhiteSpace(house?.name) || JapanCourt.IsHouse(house) ? null : house;
    }

    // 赐不了的缘由(文案键)；空 = 赐得
    public static string Blocked(Empire empire, SpecificClan clan)
    {
        SpecificClan house = House(empire);
        if (house == null) return "gentry_act_no_royal_surname";
        if (clan == null) return "gentry_act_no_candidate";
        if (SpecificClanManager.SameLineage(house, clan)) return "gentry_act_royal";
        if (clan.name == house.name) return "gentry_act_same_surname";
        if (LineageBook.GrantOf(clan) != null) return "gentry_act_surname_granted";
        if (JapanCourt.IsHouse(clan) || !string.IsNullOrEmpty(clan.sage_school) || ReignsElsewhere(clan, empire)) return "gentry_act_keeps_surname";
        return null;
    }

    // 别的帝国的皇室
    private static bool ReignsElsewhere(SpecificClan clan, Empire empire) =>
        ModClass.EMPIRE_MANAGER?.Any(other => other?.data != null && other != empire && !other.isRekt() && !other.IsArchived() &&
                                              SpecificClanManager.SameLineage(other.EmpireSpecificClan, clan)) == true;

    private static bool Foreign(PersonView person, Empire empire)
    {
        string culture = CultureService.GetPersonCulture(person);
        return CultureService.IsValidCulture(culture) && !SurnameInheritanceSystem.SameSphere(culture, CultureService.GetRealmCulture(empire.CoreKingdom));
    }

    // 论功(见 WarHonors.Reward)：grade 1 首功、2 次功
    public static bool ForMerit(Kingdom core, PersonView person, int grade)
    {
        Empire empire = core?.GetEmpire();
        if (empire?.data == null || empire.isRekt() || empire.CoreKingdom != core || person.Identity == null) return false;
        return UnityEngine.Random.value < Rules.GrantChance(grade, Foreign(person, empire), DynasticCycleSystem.InCrisis(empire)) &&
               !HighBorn(person) && Grant(empire, person, "surname_granted_merit");
    }

    private static bool HighBorn(PersonView person) => person.Identity?._specificClan?.gentry == true;

    // 每年(见 LineageBook.Yearly)：来附的外族国君、本族的藩镇国君，一朝一年至多赐一家
    public static void Yearly()
    {
        foreach (Empire empire in ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
        {
            if (House(empire) == null) continue;
            bool crisis = DynasticCycleSystem.InCrisis(empire);
            foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
            {
                if (kingdom?.data == null || kingdom.isRekt() || kingdom == empire.CoreKingdom || !kingdom.HasRulerPerson()) continue;
                bool member = kingdom.GetEmpire() == empire;
                if (!member && (kingdom.IsInEmpire() || kingdom.GetTakenAllianceEmpire() != empire)) continue;
                // 先掷再看是谁：绝大多数国家到这里就完了
                float roll = UnityEngine.Random.value;
                if (roll >= Rules.GrantRulerChance(true, crisis)) continue;
                PersonView ruler = kingdom.RulerPerson();
                bool foreign = Foreign(ruler, empire);
                // 本族的只赐境内藩镇，境外称藩的同文之国各有宗庙
                if (!foreign && (!member || roll >= Rules.GrantRulerChance(false, crisis)) || HighBorn(ruler)) continue;
                if (Grant(empire, ruler, foreign ? "surname_granted_ally" : "surname_granted_plain")) break;
            }
        }
    }

    // 对一家施加影响(见 GentrySystem.Acts)：整支赐姓
    public static bool GrantClan(Empire empire, SpecificClan clan)
    {
        PersonalClanIdentity head = clan == null ? null : ClanBranchSystem.GetChief(clan, ClanBranchSystem.LivingMembers(clan));
        return head != null && Blocked(empire, clan) == null && Rename(empire, clan, PersonView.Of(head), "surname_granted_plain");
    }

    public static bool Grant(Empire empire, PersonView person, string key)
    {
        PersonalClanIdentity who = person.Identity;
        SpecificClan clan = who?._specificClan;
        if (!person.Alive || who == null || !who.is_main || who.is_concubine || Blocked(empire, clan) != null) return false;
        // 一国之君、宗子整支改姓；族里另有人君临别国的，只改本人这一房，不牵连别国
        bool others = clan.LivingPeople.Any(kin => kin != null && kin.id != who.id && KingdomRulers.IsRuler(PersonView.Of(kin)));
        bool whole = !others && (person.IsKing || ClanBranchSystem.GetChief(clan, ClanBranchSystem.LivingMembers(clan))?.id == who.id);
        SpecificClan branch = whole ? clan : ClanBranchSystem.SplitHouse(clan, who, person.City, ClanBranchSystem.ReasonGrant);
        return branch != null && Rename(empire, branch, person, key);
    }

    private static bool Rename(Empire empire, SpecificClan branch, PersonView person, string key)
    {
        string surname = House(empire).name, before = branch.name, called = person.Name;
        LineageBook.NoteSurnameChange(branch, surname, LineageBook.Grant, CompanyRealm.Of(empire));
        SurnameInheritanceSystem.RenameClan(branch, surname);
        // 新姓立为本支的氏，档案上才显出新姓(同避祸改姓，见 LineageBook)
        if (branch.parent_clan_id >= 0) branch.shi = surname;
        SpecificClanManager.SyncAllVanillaClanNames();
        // {0} 原来的名字 {1} 朝廷 {2} 国姓 {3} 改姓以后的名字
        string text = string.Format(LM.Get(key), called, empire.GetEmpireName(), surname, PersonView.Of(person.Identity).Name);
        GentrySystem.NoteLineage(branch, "clan_history_lineage_granted", text);
        GentrySystem.MarkSurname(branch, empire);
        person.Note(text, major: true);
        EventRecorder.Record(empire, text, person);
        LogService.LogInfo($"[EmpireCraft][赐姓] {empire.GetEmpireName()} 赐{before}氏{called}姓{surname}({branch.LivingPeople.Count}人)");
        return true;
    }
}
