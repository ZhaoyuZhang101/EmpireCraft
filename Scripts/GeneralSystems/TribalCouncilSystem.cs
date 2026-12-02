using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 诸部议事会(用户 2026-10-22 "华夏的部落联合参考古典共和制度"；问答选：诸部议事会推举共主、终身任、
// 原「部落联合」节点改为设立议事会、家天下以后保留为贵族议政)。仿古典共和的元老院(见 SenateSystem)：
//   · 设立：华夏原始政体的部落联盟施行「诸部议事」(节点 huaxia_tribal_alliance)以后；部落联合本身开局就能结成(见 TribalWarSystem)；
//   · 席位：共主之部与共事它的各部按人口各出 1~4 席(同元老院)；首领居首席，其余先留任上届仍属本部的，再按贵族、威望补足；
//   · 推举：共主崩或年老让位时由议事会投票(见 ShanrangSystem)——每位议事投本部参选的首领，本部的人选远不如最贤者(分数不到七成)
//     或本部没人参选的投最贤者；得票最多者为共主，票同比禅让的分数。终身任，没有定期改选；
//   · 施行家天下以后不再推举、父子相传，议事会照旧设着，作贵族议政；进到周制分封(换了政体)时解散。
// 名单记在帝国数据 tribal_council(不占内阁名单)。每月随禅让一起维护(见 TribalFissionService.EnforceOneCity)。
public static class TribalCouncilSystem
{
    public const string Node = "huaxia_tribal_alliance";
    private const float LoyaltyShare = 0.7f;

    // 设着议事会：华夏原始政体的部落联盟，施行过「诸部议事」(被家天下取代以后也算)
    public static bool Active(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || !DynastyNaming.HuaxiaOriginEmpire(empire)) return false;
        string culture = CultureService.GetInstitutionCulture(empire.CoreKingdom);
        return InstitutionSystem.IsEnacted(culture, Node) || InstitutionSystem.IsSuperseded(culture, Node);
    }

    // 出议事的各部：共主之部在前，再是帝国里的、共事它的各部
    public static List<Kingdom> Tribes(Empire empire)
    {
        var result = new List<Kingdom>();
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null || core.isRekt()) return result;
        result.Add(core);
        foreach (Kingdom tribe in empire.kingdoms_list.Concat(TribalFissionService.VassalsOf(empire)))
            if (tribe?.data != null && !tribe.isRekt() && !result.Contains(tribe)) result.Add(tribe);
        return result;
    }

    // 议事按人认(2026-12-02 君主改纯数据：各部首领多半没有实体，纯净地图下部里也没有小人)：名单记人物编号
    public static List<PersonView> MemberPeople(Empire empire) =>
        (empire?.data?.tribal_council ?? new List<long>()).Where(id => id > 0).Select(id => PersonView.Of(id, -1L))
        .Where(person => person.Alive).ToList();

    // 有实体的议事(界面旧接口；要全体的用 MemberPeople)
    public static List<Actor> Members(Empire empire) =>
        MemberPeople(empire).Where(person => person.Body != null).Select(person => person.Body).ToList();

    public static void Monthly()
    {
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived()) continue;
            try
            {
                Maintain(empire);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][诸部议事] {empire.GetEmpireName()} 议事会维护失败: {exception.Message}");
            }
        }
    }

    // 议事的人换了单位编号(落成、并回，见 Empire.OnEmperorRekeyed)：名单按编号记，跟到新编号。
    // 不跟的话下个月重建时新编号不在旧名单里，同一位首领会再记一遍"入议事会"的生平
    public static void Rekeyed(Empire empire, long before, long now)
    {
        List<long> council = empire?.data?.tribal_council;
        if (council == null || before <= 0 || now <= 0 || before == now) return;
        int index = council.IndexOf(before);
        if (index < 0) return;
        if (council.Contains(now)) council.RemoveAt(index);
        else council[index] = now;
    }

    public static void Maintain(Empire empire)
    {
        if (!Active(empire))
        {
            if (empire.data.tribal_council != null) empire.data.tribal_council = null;
            return;
        }
        List<long> previous = empire.data.tribal_council ?? new List<long>();
        var used = new HashSet<long>();
        var council = new List<long>();
        foreach (Kingdom tribe in Tribes(empire))
        {
            int seats = SenateSystem.SeatsFor(tribe);
            int taken = 0;
            // 首领居首，留任的其次，再是地图上的人，最后是本部各城的城主(纯数据人，见 CityLeaders)
            void Take(PersonView person, Kingdom home)
            {
                if (taken >= seats || home != tribe || !Eligible(person) || person.Id <= 0 || !used.Add(person.Id)) return;
                council.Add(person.Id);
                taken++;
            }
            PersonView chief = tribe.RulerPerson();
            if (chief.Exists) Take(chief, tribe);
            foreach (long id in previous)
            {
                if (taken >= seats) break;
                PersonView former = id > 0 ? PersonView.Of(id, -1L) : default;
                if (former.Alive) Take(former, HolyRomanSystem.RealmOfPrince(former));
            }
            if (taken < seats && tribe.units != null)
                foreach (Actor actor in tribe.units.ToList().Where(actor => Eligible(PersonView.Of(actor)))
                             .OrderByDescending(actor => actor.GetOrCreate().socialClass == SocialClass.Noble)
                             .ThenByDescending(actor => actor.renown))
                {
                    if (taken >= seats) break;
                    Take(PersonView.Of(actor), actor.kingdom);
                }
            if (taken < seats)
                foreach (PersonView leader in tribe.cities.ToList().Select(city => city.LeaderPerson())
                             .Where(leader => leader.Virtual).OrderByDescending(leader => leader.Renown))
                {
                    if (taken >= seats) break;
                    Take(leader, tribe);
                }
        }
        empire.data.tribal_council = council;
        var before = new HashSet<long>(previous);
        foreach (long id in council.Where(id => !before.Contains(id)))
            PersonView.Of(id, -1L).Note(LM.Get("personal_history_joined_tribal_council"));
    }

    // 有实体的照旧另查不是战争机器、不是骷髅(没有实体的是族谱里的常人)
    private static bool Eligible(PersonView person) =>
        person.Alive && person.Adult && (person.Body == null || !person.Body.IsWarMachine() && !person.Body.IsSkeleton());

    // 推举计票：每位议事投本部参选的首领(本部几位参选的投分数最高的)；本部的人选不到最贤者分数七成、或本部没人参选的投最贤者。
    // 得票多的在前，票同比禅让的分数
    // 按人计票(议事、候选都可以没有实体)
    public static List<(PersonView person, Kingdom tribe, int votes)> TallyPeople(Empire empire,
        List<(PersonView person, Kingdom tribe)> candidates)
    {
        var result = new List<(PersonView person, Kingdom tribe, int votes)>();
        if (candidates == null || candidates.Count == 0) return result;
        var scored = candidates.Where(candidate => candidate.person.Alive && candidate.person.Id > 0)
            .Select(candidate => (candidate.person, candidate.tribe, score: ShanrangSystem.Score(candidate.person, candidate.tribe)))
            .GroupBy(candidate => candidate.person.Id).Select(group => group.First())
            .OrderByDescending(candidate => candidate.score).ToList();
        if (scored.Count == 0) return result;
        var votes = scored.ToDictionary(candidate => candidate.person.Id, _ => 0);
        var best = scored[0];
        foreach (PersonView member in MemberPeople(empire))
        {
            Kingdom home = HolyRomanSystem.RealmOfPrince(member);
            int own = scored.FindIndex(candidate => candidate.tribe == home);
            long pick = own >= 0 && scored[own].score >= best.score * LoyaltyShare ? scored[own].person.Id : best.person.Id;
            votes[pick]++;
        }
        return scored.Select(candidate => (candidate.person, candidate.tribe, votes[candidate.person.Id]))
            .OrderByDescending(candidate => candidate.Item3)
            .ThenByDescending(candidate => ShanrangSystem.Score(candidate.person, candidate.tribe)).ToList();
    }

    // 旧接口(只列有实体的候选，票照全体议事计)：界面改读 TallyPeople 之前留着
    public static List<(Actor actor, Kingdom tribe, int votes)> Tally(Empire empire, List<(Actor actor, Kingdom tribe)> candidates) =>
        TallyPeople(empire, (candidates ?? new List<(Actor actor, Kingdom tribe)>())
                .Select(candidate => (PersonView.Of(candidate.actor), candidate.tribe)).ToList())
            .Where(entry => entry.person.Body != null).Select(entry => (entry.person.Body, entry.tribe, entry.votes)).ToList();
}
