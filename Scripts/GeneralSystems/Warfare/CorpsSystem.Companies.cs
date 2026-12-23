using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 雇来的佣兵团(见 MercenarySystem)：在雇主名下是一支军，order_id 与 company_id 都记团号——自己发饷、不随本国动员与复员、
// 不投敌的各处照骑士团的军一样跳过；兵员来源跟着团走，不还给雇主
public static partial class CorpsSystem
{
    public static CorpsData CompanyCorps(Kingdom host, long company) => host?.data == null ? null : Of(host).Find(corps => corps.company_id == company);

    public static CorpsData RaiseCompany(Kingdom host, City home, MercenaryCompany company, PersonView captain)
    {
        if (!Enabled || host?.data == null || home?.data == null || company.men < 1f) return null;
        var corps = new CorpsData
        {
            id = HelperFunc.OverallHelperFunc.IdGenerator.NextId(), serial = NextSerial(host), kingdom_id = host.id, home_city_id = home.id,
            legions = Mathf.Max(1, Mathf.RoundToInt(company.men / CityPopulationSystem.PeoplePerLegion)), full = company.full, strength = company.men,
            post = (int)CityPopulationSystem.PostOf(home, CityPopulationSystem.DoctrineOf(host)), zone_id = home.getTile()?.zone?.id ?? -1,
            raised_at = World.world.getCurWorldTime(), order_id = company.id, company_id = company.id, custom_name = company.name, arm = company.arm,
            population = company.population, veterancy = 20f + company.fame * 10f
        };
        Of(host).Add(corps);
        if (captain.Exists)
        {
            if (captain.Body == null && captain.City != home) captain.MoveTo(home);
            AssignGeneral(host, corps, captain);
        }
        RebuildIndex();
        return corps;
    }

    // 离开雇主：军撤编，人和兵员来源都归团里
    public static void ReleaseCompany(Kingdom host, CorpsData corps)
    {
        if (host?.data == null || corps == null) return;
        FrontSystem.LeaveEngagement(corps);
        RemoveGeneral(corps);
        ReleaseNamed(corps);
        Of(host).Remove(corps);
        corps.population = new List<LegionPopulationContribution>();
        RebuildIndex();
    }

    // 团长夺了城：佣兵就是新国的兵
    public static void SettleCompany(CorpsData corps)
    {
        if (corps == null) return;
        corps.order_id = corps.company_id = -1L;
        corps.manual = true;
    }

    // 从一座城招人进团，来源随团记着；返回招到的
    public static float Muster(City from, List<LegionPopulationContribution> into, float amount)
    {
        float taken = 0f;
        for (int attempt = 0; taken < amount && attempt < 12; attempt++)
        {
            PopGroup group = CityPopulationSystem.DrawBackground(from, candidate => SlaverySystem.CanRecruit(candidate, false));
            if (group == null) break;
            float got = CityPopulationSystem.RemoveBackground(group, amount - taken);
            if (got <= 0f) break;
            LegionPopulationRules.Add(into, from.id, group, got);
            taken += got;
        }
        CityPopulationSystem.InvalidateHouseholdCaches();
        return taken;
    }

    // 散伙：人落户在这座城
    public static void Settle(City city, List<LegionPopulationContribution> men)
    {
        foreach (LegionPopulationContribution origin in men)
            if (origin != null && origin.size > 0f)
                CityPopulationSystem.AddBackground(city, origin.social_class == SocialClass.Army ? SocialClass.Peasant : origin.social_class,
                    origin.culture, origin.species, origin.ideology, origin.size);
        men.Clear();
        CityPopulationSystem.InvalidateHouseholdCaches();
    }
}
