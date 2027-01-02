using EmpireCraft.Scripts.Data;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 没有地盘的流军(见 StrayArmies)：整支军从本国名下摘出来，以后再编进别国
public static partial class CorpsSystem
{
    // 离营出走：返回原来的统领。人、操练、老兵都留在 corps 里
    internal static PersonView Uproot(Kingdom kingdom, CorpsData corps)
    {
        PersonView leader = GeneralView(corps);
        corps.custom_name = Name(corps);
        DischargeWounded(kingdom, corps);
        CorpsDirectOrders.Clear(corps);
        FrontSystem.LeaveEngagement(corps);
        RemoveGeneral(corps);
        ReleaseNamed(corps);
        Of(kingdom).Remove(corps);
        Paths.Remove(corps.id);
        Unbanner(corps);
        corps.kingdom_id = corps.parent_id = corps.attached_to = corps.sector_city_id = corps.border_city_id = -1L;
        corps.extra_posts = null;
        corps.absorbed = corps.held_legions = 0;
        corps.fixed_size = corps.embarked = corps.levied = false;
        corps.pocket_months = 0;
        corps.pay_short = 0f;
        RebuildIndex();
        return leader;
    }

    // 两支并成一支(国亡时残部合在一处)
    internal static void Gather(CorpsData into, CorpsData from)
    {
        float total = into.strength + from.strength;
        if (total <= 0f) return;
        into.drill = RegularArmy.Rules.Blend(RegularArmy.Drill(into), into.strength, RegularArmy.Drill(from), from.strength);
        into.veterancy = (into.veterancy * into.strength + from.veterancy * from.strength) / total;
        into.regular |= from.regular;
        into.strength = total;
        into.population.AddRange(from.population);
        from.population.Clear();
        from.strength = 0f;
    }

    // 编进一国，驻在 home，原首领接着统领；按常设的军养
    internal static void Adopt(Kingdom kingdom, CorpsData corps, City home, PersonView leader)
    {
        string former = corps.custom_name;
        corps.custom_name = null;
        corps.kingdom_id = kingdom.id;
        corps.home_city_id = home.data.id;
        corps.zone_id = corps.target_zone_id = home.getTile()?.zone?.id ?? corps.zone_id;
        corps.task = "reserve";
        corps.manual = true;
        corps.full = corps.strength;
        corps.quota = corps.regular ? corps.full : 0f;
        corps.org = Mathf.Max(corps.org, 50f);
        corps.supply = 1f;
        corps.field_months = 0;
        Of(kingdom).Add(corps);
        FormationSystem.Reassign(kingdom, corps, former);
        FormationSystem.Outsiders(kingdom, corps);
        RebuildIndex();
        if (!leader.Alive || KingdomRulers.IsRuler(leader)) return;
        if (leader.Body == null && leader.City != home) leader.MoveTo(home);
        AssignGeneral(kingdom, corps, leader);
    }
}
