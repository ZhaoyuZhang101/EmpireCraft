using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 古典共和的元老院(施行「元老院」制度后)。元老名单记在帝国的内阁名单里，和封建选帝侯团同一套：
// 执政官出缺时由 OfficeSelector.RankElectiveCandidates 把元老当选举人，按派系计票。
//   · 席位：每个成员城邦按人口分 1~4 席(不到 1 万 1 席，1 万起 2 席，10 万起 3 席，100 万以上 4 席)；
//   · 人选：城邦之主固定居首席，其余席位先留任上届仍属本城邦的元老，再按贵族优先、威望高低补足；
//   · 没有元老院的古典共和不设元老，名单清空(首领按兵力最强者接任)。
// 由帝国的内阁检查行为定期调用。
public static class SenateSystem
{
    public static int SeatsFor(Kingdom state)
    {
        long population = Math.Max(1L, state?.getPopulationPeople() ?? 1);
        return Mathf.Clamp((int)Math.Floor(Math.Log10(population)) - 2, 1, 4);
    }

    public static void Maintain(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null || empire.data == null) return;
        empire.data.CabinetMembers ??= new List<long>();
        if (!CityStateService.HasSenate(empire))
        {
            if (empire.data.CabinetMembers.Count > 0) empire.data.CabinetMembers.Clear();
            return;
        }
        List<long> previous = empire.data.CabinetMembers.ToList();
        var used = new HashSet<long>();
        var senators = new List<long>();
        foreach (Kingdom state in empire.kingdoms_list
                     .Where(kingdom => kingdom != null && !kingdom.isRekt() && kingdom != core)
                     .OrderByDescending(kingdom => kingdom.countTotalWarriors()).ToList())
        {
            int seats = SeatsFor(state);
            // 元老按人认(2026-12-02 君主改纯数据：城邦之主多半没有实体，纯净地图下城里也没有小人)：席位记人物编号，
            // 城邦之主居首，留任的旧元老其次，再是地图上的人，最后是本邦各城的城主(纯数据人，见 CityLeaders)
            var chosen = new List<PersonView>();
            void Take(PersonView person, Kingdom home)
            {
                if (chosen.Count < seats && home == state && Eligible(person, core) && person.Id > 0 && used.Add(person.Id))
                    chosen.Add(person);
            }
            PersonView lord = state.RulerPerson();
            if (lord.Exists) Take(lord, state);
            foreach (long id in previous)
            {
                PersonView former = id > 0 ? PersonView.Of(id, -1L) : default;
                if (former.Alive) Take(former, HolyRomanSystem.RealmOfPrince(former));
            }
            if (chosen.Count < seats && state.units != null)
                foreach (Actor actor in state.units.ToList()
                             .Where(actor => Eligible(PersonView.Of(actor), core))
                             .OrderByDescending(actor => actor.GetOrCreate().socialClass == SocialClass.Noble)
                             .ThenByDescending(actor => actor.renown))
                    Take(PersonView.Of(actor), actor.kingdom);
            if (chosen.Count < seats)
                foreach (PersonView leader in state.cities.ToList().Select(city => city.LeaderPerson())
                             .Where(leader => leader.Virtual).OrderByDescending(leader => leader.Renown))
                    Take(leader, state);
            senators.AddRange(chosen.Select(person => person.Id));
        }
        empire.data.CabinetMembers = senators;
        var before = new HashSet<long>(previous);
        foreach (long id in senators.Where(id => !before.Contains(id)))
            PersonView.Of(id, -1L).Note(LM.Get("personal_history_became_senator"));
    }

    // 有实体的照旧另查不是战争机器、不是骷髅(没有实体的是族谱里的常人)
    private static bool Eligible(PersonView person, Kingdom core) =>
        person.Alive && person.Adult && person.CanServeOffice(core) &&
        (person.Body == null || !person.Body.IsWarMachine() && !person.Body.IsSkeleton());
}
