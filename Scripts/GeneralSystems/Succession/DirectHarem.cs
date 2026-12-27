using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 纳后宫(人物档案，用户 2026-12-23 定)：在位君主当场纳一位妃嫔，不必先有后宫的官位。
// 人选同任命窗口：与君主异性、适龄、没有别的在世配偶、不同宗、不是近亲；纳妃照族谱办(见 OfficeSelector.TakeConsort)
public static class DirectHarem
{
    // 不能纳的原因(本地化键)，能纳返回空
    public static string Blocker(PersonView lord) =>
        !OfficeSelector.HaremAllowed ? "harem_direct_law"
        : !lord.Alive || lord.Identity == null || !lord.IsKing || lord.Kingdom?.data == null ? "harem_direct_ruler"
        : !lord.Adult ? "harem_direct_young" : null;

    public static bool Fits(PersonView lord, PersonView bride)
    {
        PersonalClanIdentity self = lord.Identity, other = bride.Identity;
        return self != null && other != null && self.id != other.id && bride.Alive && bride.Adult && !bride.IsKing && !other.is_concubine &&
               bride.Age <= OfficeSelector.ConsortSeatAge && bride.Sex == OfficeSelector.ConsortSex(lord.Sex) && self.lover.identity != other.id &&
               other.IsFreeToMarry(self.id) && !KinshipRules.AreCloseKin(self, other) &&
               !(self._specificClan != null && SpecificClanManager.SameLineage(other._specificClan, self._specificClan));
    }

    // 民间选秀选出来的在最前，再是本国(帝国连成员国)地图上的人与各城大族里的族人，名望高的在前
    public static List<PersonView> Candidates(PersonView lord, int most)
    {
        var found = new List<PersonView>();
        if (Blocker(lord) != null) return found;
        Kingdom own = lord.Kingdom;
        List<Kingdom> realms = own.GetEmpire() is { } empire && empire.CoreKingdom == own ? empire.kingdoms_list.ToList() : new List<Kingdom>();
        if (!realms.Contains(own)) realms.Insert(0, own);
        var seen = new HashSet<long>();
        void Add(PersonView person)
        {
            if (person.Identity != null && seen.Add(person.Identity.id) && Fits(lord, person)) found.Add(person);
        }
        foreach (Kingdom realm in realms)
        {
            if (realm?.data == null || realm.isRekt()) continue;
            foreach (Actor actor in realm.units.ToList())
                if (actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.data.sex == OfficeSelector.ConsortSex(lord.Sex) && !actor.IsSkeleton())
                    Add(PersonView.Of(actor));
            foreach (City city in realm.cities.ToList())
            {
                if (city?.data == null || city.isRekt()) continue;
                foreach (SpecificClan clan in VirtualGenealogySystem.MagnatesOf(city))
                foreach (PersonalClanIdentity one in clan.LivingPeople.ToList())
                    if (KinRoster.Virtual(one)) Add(PersonView.Of(one));
            }
        }
        List<PersonView> called = MaidenSelection.Waiting(lord);
        var ids = new HashSet<long>(called.Select(person => person.Identity.id));
        return called.Concat(found.Where(person => !ids.Contains(person.Identity.id)).OrderByDescending(person => person.Renown).ThenBy(person => person.Age))
            .Take(most).ToList();
    }

    public static bool Take(PersonView lord, PersonView bride)
    {
        if (Blocker(lord) != null || !Fits(lord, bride)) return false;
        OfficeSelector.TakeConsort(lord, bride);
        if (lord.Body != null && bride.Body != null) bride.Body.lover = lord.Body;
        if (lord.City is not { } seat) return true;
        if (bride.Body == null) bride.MoveTo(seat);
        else if (bride.Body.city != seat) bride.Body.joinCity(seat);
        return true;
    }
}
