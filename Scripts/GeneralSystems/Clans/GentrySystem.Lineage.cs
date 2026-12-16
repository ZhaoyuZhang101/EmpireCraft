using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世家防绝嗣(用户 2026-10-27："世家几乎没什么存在感而且经常绝嗣"，问答选"防绝嗣：多子与过继")：
//   · 多子：世家族人生育按宗室与平民之间(见 GenealogyRules.json、VirtualGenealogySystem.Year)；
//   · 过继：每年结算门第时，世家在世族人里没有能承嗣的男丁(承嗣一方、AdoptAge 岁以下)，族里还有成年人，
//     就从同一世系的支脉过继一位年轻男丁为嗣(本支至少留一个)，没有支脉可过继就从族中远房记一位族子入谱
//     (无小人模式；有实体小人时照原版生育)；
//   · 支脉承嗣：本宗凋尽(族众不到二十、远支也补不上宗子，见 GentrySystem.Kin)，同一世系里在世族人最多的一支
//     承其门第(与本支的取高)、族众、积蓄、商号、世爵、郡望与列为世家的时间(支脉自己是不是豪族都行)，
//     史书记"某氏本宗凋尽，某支承其门第郡望"；没有支脉才是"世家遂绝"。
public static partial class GentrySystem
{
    private const int AdoptAge = 50, AdopterMinAge = 25;

    // 同一世系里别的支(不是皇族)，族人多的在前
    private static IEnumerable<SpecificClan> Kin(SpecificClan clan) =>
        SpecificClanManager.LineageClans(clan).Where(other => other != null && other != clan && !Ruling.Contains(other))
            .OrderByDescending(other => other.LivingPeople.Count);

    private static void TryAdopt(SpecificClan clan, List<PersonalClanIdentity> living)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled ||
            living.Any(person => person.is_main && person.IsHeirPriority() && person.age < AdoptAge)) return;
        PersonalClanIdentity adopter = living.Where(person => person.age >= AdopterMinAge)
            .OrderByDescending(person => person.IsHeirPriority()).ThenByDescending(person => person.age).FirstOrDefault();
        if (adopter == null) return;
        string from = null;
        PersonalClanIdentity heir = VirtualGenealogySystem.AdoptHeir(clan, adopter, Kin(clan));
        if (heir == null) return;
        if (heir.specific_clan_id == clan.id && heir.father > 0 && SpecificClanManager.getPerson(heir.father) is PersonalClanIdentity father &&
            father.specific_clan_id != clan.id)
            from = father._specificClan?.branch_label;
        string text = string.Format(LM.Get(string.IsNullOrEmpty(from) ? "gentry_adopt_history" : "gentry_adopt_branch_history"),
            JunWang(clan), adopter.name, heir.name, from ?? "");
        NoteClan(clan, "clan_history_gentry_adopt", text);
        LogService.LogInfo("[EmpireCraft][世家] " + text);
    }

    // 本宗凋尽：支脉承嗣；返回是否有支承了
    private static bool BranchSucceeds(SpecificClan clan)
    {
        SpecificClan heir = Kin(clan).FirstOrDefault(other => other.extinct_since < 0d && other.LivingPeople.Count > 0);
        if (heir == null) return false;
        string from = JunWang(clan);
        bool great = clan.gentry;
        heir.gentry_since = heir.gentry && heir.gentry_since >= 0d ? heir.gentry_since : clan.gentry_since;
        heir.gentry |= great;
        heir.gentry_local = !heir.gentry;
        heir.gentry_revision = clan.gentry_revision;
        heir.gentry_assessed = true;
        heir.gentry_pedigree = Mathf.Max(heir.gentry_pedigree, clan.gentry_pedigree);
        heir.gentry_seat_city_id = clan.gentry_seat_city_id;
        heir.gentry_patron_empire_id = clan.gentry_patron_empire_id;
        // 族众随门第归承嗣的一支(见 GentrySystem.Kin)
        heir.gentry_kin += clan.gentry_kin;
        clan.gentry_kin = 0f;
        clan.gentry = clan.gentry_local = false;
        HandEstate(clan, heir);
        string branch = string.IsNullOrWhiteSpace(heir.branch_label) ? LM.Get("gentry_branch_default") : heir.branch_label;
        string text = string.Format(LM.Get("gentry_branch_succession_history"), from, branch);
        if (great) Record(Seat(heir), text, force: true, clan: heir);
        NoteClan(heir, "clan_history_gentry_branch", text);
        NoteClan(clan, "clan_history_gentry_branch", text);
        return true;
    }
}
