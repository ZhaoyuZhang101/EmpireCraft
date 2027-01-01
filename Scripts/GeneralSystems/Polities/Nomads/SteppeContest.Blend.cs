using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 胡汉交融：
//   · 部众内附：草原日子难过，挨着的定居帝国又稳当，一部分人(或整部，要施行羁縻)迁入边城安置；
//   · 蕃将：边城胡人多了，本朝从里头记一位将领，统挨着的一支军；
//   · 杂居：互市的两边边城每年互迁少许人(见 FrontierRelations.Market)；
//   · 改姓：治下的胡人氏族改汉姓，见 CultureReformSystem.SinicizeSettlers。
public static partial class SteppeContest
{
    private static IEnumerable<(City home, City away)> Edge(Kingdom a, Func<Kingdom, bool> other) =>
        a.cities.Where(city => city?.data != null && !city.isRekt() && city.neighbours_cities != null)
            .SelectMany(city => city.neighbours_cities.Where(next => next?.data != null && !next.isRekt() && Alive(next.kingdom) && other(next.kingdom))
                .Select(next => (city, next)));

    private static void TrySettle(Kingdom tribe, SteppeState state)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || !Steppe(tribe) || tribe.hasEnemies() || state.pressure < Rules.settle_pressure ||
            tribe.IsInEmpire() || tribe.IsEmpire() || UnityEngine.Random.value >= Rules.settle_chance) return;
        (City home, City away) = Edge(tribe, kingdom => kingdom.GetEmpire() is Empire host && NomadSouth.Settled(host) && !DynasticCycleSystem.InCrisis(host) &&
                                                        host.Legitimacy >= Rules.settle_legit && !tribe.isInWarWith(host.CoreKingdom))
            .OrderByDescending(pair => pair.away.kingdom.GetEmpire().Legitimacy).FirstOrDefault();
        if (away == null) return;
        Empire lord = away.kingdom.GetEmpire();
        if (tribe.cities.Count <= Rules.settle_cities && UnityEngine.Random.value < Rules.settle_whole &&
            FrontierRelations.SettleSurrenderedTribe(lord.CoreKingdom, tribe)) return;
        float moved = CityPopulationSystem.TransferCivilianBackground(home, away, CityPopulationSystem.CivilianBackground(home) * Rules.settle_people);
        if (moved < 1f) return;
        Chronicle(string.Format(LM.Get("steppe_settle_history"), tribe.GetKingdomName(), UnityEngine.Mathf.RoundToInt(moved), lord.GetEmpireName(), away.GetCityName()),
            away.kingdom, tribe);
        LogService.LogInfo($"{LogTag} 内附：{tribe.GetKingdomName()} {moved:0}人入{lord.GetEmpireName()}的{away.GetCityName()}(压力{state.pressure:0})");
    }

    // 城里游牧出身的人口占几成；最大的一群
    public static float NomadShare(City city, out PopGroup largest)
    {
        largest = null;
        List<PopGroup> groups = CityPopulationSystem.Get(city)?.groups;
        if (groups == null) return 0f;
        float all = 0f, nomads = 0f;
        foreach (PopGroup group in groups)
        {
            if (group == null || group.Background <= 0f) continue;
            all += group.Background;
            if (!group.culture.IsNomadCulture()) continue;
            nomads += group.Background;
            if (largest == null || group.Background > largest.Background) largest = group;
        }
        return all > 0f ? nomads / all : 0f;
    }

    private static void EnlistChiefs(Empire empire)
    {
        if (!CorpsSystem.Enabled || UnityEngine.Random.value >= Rules.general_chance) return;
        List<Kingdom> members = empire.kingdoms_list.Where(member => Alive(member) && !FrontierRelations.IsNomadRealm(member)).ToList();
        if (members.Sum(member => CorpsSystem.Of(member).Count(corps => Nomadic(CorpsSystem.GeneralView(corps)))) >= Rules.general_most) return;
        foreach (Kingdom member in members.OrderBy(_ => UnityEngine.Random.value))
            foreach (City city in member.cities)
            {
                if (NomadShare(city, out PopGroup folk) < Rules.general_share || folk == null || folk.Background < 1f) continue;
                CorpsData corps = CorpsSystem.Of(member).Where(other => !other.militia && !other.vanguard && other.parent_id < 0 && other.order_id < 0 && other.company_id < 0L &&
                                                                       Replaceable(CorpsSystem.GeneralView(other)))
                    .OrderBy(other => other.home_city_id == city.id ? 0 : 1).ThenByDescending(other => other.strength).FirstOrDefault();
                if (corps == null) continue;
                PersonView chief = PersonView.Of(PersonRecruit.Record(city, PersonRecruit.Kind.Soldier, folk));
                if (!chief.Alive || !CorpsSystem.AssignGeneral(member, corps, chief)) continue;
                chief.Note(string.Format(LM.Get("bio_steppe_general"), empire.GetEmpireName()));
                EventRecorder.Record(empire, string.Format(LM.Get("steppe_general_history"), city.GetCityName(), chief.Name, empire.GetEmpireName()), chief, member);
                LogService.LogInfo($"{LogTag} 蕃将：{empire.GetEmpireName()} 用{chief.Name}({folk.culture})统{CorpsSystem.Name(corps)}");
                return;
            }
    }

    // 换得下来的统领：空缺，或不是名将、不是宗室国君
    private static bool Replaceable(PersonView general) =>
        !general.Exists || !general.IsKing && !general.IsCityLeader && !FamousTalentSystem.IsFamous(general) && !Nomadic(general);

    private static bool Nomadic(PersonView person) => person.Identity?.culture.IsNomadCulture() == true;

    // 互市的两边各挑一对挨着的城，互迁少许人
    public static void Mingle(Kingdom a, Kingdom b)
    {
        if (!CityPopulationSystem.AbstractPopulationEnabled || !Alive(a) || !Alive(b)) return;
        Empire ours = a.GetEmpire(), theirs = b.GetEmpire();
        (City home, City away) = (ours != null && ours.CoreKingdom == a ? ours.kingdoms_list.ToList() : new List<Kingdom> { a }).Where(Alive)
            .SelectMany(member => Edge(member, other => other == b || theirs != null && other.GetEmpire() == theirs)).FirstOrDefault();
        if (home == null || away == null) return;
        // 两边一样多，按人少的一边算
        float amount = UnityEngine.Mathf.Min(CityPopulationSystem.CivilianBackground(home), CityPopulationSystem.CivilianBackground(away)) * Rules.market_mingle;
        if (amount < 1f) return;
        CityPopulationSystem.TransferCivilianBackground(home, away, amount);
        CityPopulationSystem.TransferCivilianBackground(away, home, amount);
    }
}
