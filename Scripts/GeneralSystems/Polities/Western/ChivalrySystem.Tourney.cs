using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 比武：太平、国库宽裕的国王办，花的钱留在都城；本国伯爵、统领、储君与邻国交好的骑士下场，国王年轻也可能亲自上马。
// 夺魁的、办会的得名望；来客之国与主家几年里亲近些(议婚更容易成)；偶尔有人落马负伤或送命
public static partial class ChivalrySystem
{
    public static void TourneyYear(Kingdom kingdom)
    {
        if (Terminal.TerminalHost.Governs(kingdom) || TourneyBlocker(kingdom) != null) return;
        PersonView ruler = kingdom.RulerPerson();
        bool keen = ruler.Age <= Rules.ruler_until || ruler.HasTrait("ambitious");
        if (UnityEngine.Random.value < Rules.tourney_chance * (keen ? Rules.tourney_keen : 1f)) HoldTourney(kingdom);
    }

    public static int TourneyCost(Kingdom kingdom) => Rules.TourneyCost(StateDebtSystem.AnnualStableIncome(kingdom));

    // 办不成的缘由(文案键)，能办为空
    public static string TourneyBlocker(Kingdom kingdom)
    {
        if (!Applies(kingdom) || kingdom.capital == null) return "tourney_blocked_realm";
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Alive || KingdomRulers.RealmOf(ruler) != kingdom || RulerQualitySystem.IsMinor(ruler) || RoyalCaptivity.IsCaptive(kingdom) || RelicSystem.Trip(kingdom) != null) return "tourney_blocked_ruler";
        if (kingdom.getWars().Any(war => war != null && !war.hasEnded())) return "tourney_blocked_war";
        double last = kingdom.GetOrCreate().tourney_at;
        if (last >= 0d && Date.getYearsSince(last) < Rules.tourney_years) return "tourney_blocked_recent";
        if (kingdom.GetMoney() < (long)TourneyCost(kingdom) * Rules.tourney_reserve) return "tourney_blocked_money";
        return Riders(kingdom).Count < Rules.least_knights ? "tourney_blocked_knights" : null;
    }

    private static bool Rides(PersonView person) => person.Alive && person.Male && person.Identity != null && !Held(person.Identity) &&
        !EmpireLaw.EmpireLawSystem.IsImprisoned(person.Identity) && !person.IsKing && Rules.Rides(person.Age, false);

    private static IEnumerable<PersonView> Knights(Kingdom kingdom, int most) => kingdom.cities.Where(Alive).Select(city => city.LeaderPerson())
        .Concat(CorpsSystem.Of(kingdom).Select(CorpsSystem.GeneralView)).Append(kingdom.GetHeirPerson()).Where(Rides)
        .GroupBy(person => person.Identity.id).Select(group => group.First()).OrderByDescending(person => person.Renown).ThenBy(person => person.Identity.id).Take(most);

    // 下场的人(国王另算)：本国的，和邻近、没跟主家交恶的几国来客
    public static List<(PersonView person, Kingdom from)> Riders(Kingdom kingdom)
    {
        List<(PersonView person, Kingdom from)> riders = Knights(kingdom, Rules.own_knights).Select(person => (person, kingdom)).ToList();
        foreach (Kingdom other in World.world.kingdoms.list.Where(other => other != kingdom && Applies(other) && !other.isEnemy(kingdom) && RoyalMarriageSystem.Nearby(kingdom, other))
                     .Select(other => (other, opinion: World.world.diplomacy?.getOpinion(other, kingdom)?.total ?? 0)).Where(item => item.opinion >= 0)
                     .OrderByDescending(item => item.opinion).ThenBy(item => item.other.id).Take(Rules.guest_realms).Select(item => item.other).ToList())
            riders.AddRange(Knights(other, Rules.guest_knights).Where(person => riders.All(rider => rider.person.Identity.id != person.Identity.id)).Select(person => (person, other)).ToList());
        return riders;
    }

    public static bool HoldTourney(Kingdom kingdom)
    {
        if (TourneyBlocker(kingdom) != null) return false;
        PersonView ruler = kingdom.RulerPerson();
        List<(PersonView person, Kingdom from)> riders = Riders(kingdom);
        int cost = TourneyCost(kingdom);
        kingdom.SubMoney(cost, TreasuryCategory.Gift);
        kingdom.capital.AddMoney(cost);
        kingdom.GetOrCreate().tourney_at = Now;
        ruler.AddRenown(Rules.host_renown);
        foreach (Kingdom guest in riders.Select(rider => rider.from).Where(from => from != kingdom).Distinct().ToList())
        {
            (guest.GetOrCreate().tourney_ties ??= new Dictionary<long, double>())[kingdom.id] = Now;
            (kingdom.GetOrCreate().tourney_ties ??= new Dictionary<long, double>())[guest.id] = Now;
        }
        if (ruler.Male && ruler.Identity != null && Rules.Rides(ruler.Age, true) && UnityEngine.Random.value < Rules.ruler_rides) riders.Add((ruler, kingdom));
        List<(PersonView person, Kingdom from)> ranked = riders
            .OrderByDescending(rider => Rules.Prowess(rider.person.Stat("warfare"), rider.person.Renown, rider.person.Age, UnityEngine.Random.value)).ToList();
        (PersonView champion, Kingdom from) = ranked[0];
        champion.AddRenown(Rules.champion_renown);
        Tell(kingdom, champion, "tourney_held", ruler.Name, kingdom.capital.GetCityName(), ranked.Count, from.GetKingdomName(), champion.Name);
        if (UnityEngine.Random.value < Rules.accident) Fall(kingdom, champion, ranked[UnityEngine.Random.Range(1, ranked.Count)].person);
        return true;
    }

    private static void Fall(Kingdom kingdom, PersonView champion, PersonView person)
    {
        string place = kingdom.capital.GetCityName();
        if (UnityEngine.Random.value >= Rules.accident_death)
        {
            Tell(kingdom, person, "tourney_injured", place, person.Name);
            return;
        }
        Tell(kingdom, person, "tourney_killed", place, person.Name, champion.Name);
        FactionPeople.Execute(person, string.Format(LM.Get("death_cause_tourney"), place), default(PersonView));
    }

    // 来客与主家几年里亲近(见 EmpireCraftOpinionAddition)：main 对 target
    public static int Opinion(Kingdom main, Kingdom target) => main?.data != null && target != null && main.GetOrCreate().tourney_ties is { Count: > 0 } book &&
        book.TryGetValue(target.id, out double at) && at <= Now && Date.getYearsSince(at) < Rules.tie_years ? Rules.tie_opinion : 0;
}
