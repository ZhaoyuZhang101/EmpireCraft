using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 军功授爵(见 WarHonors)：首功的将领，本人持着世爵的晋一等；世家子弟而本家无爵的封伯。不占平时授爵的名额
public static partial class GentrySystem
{
    internal static bool RewardMerit(Kingdom core, PersonalClanIdentity person)
    {
        CompanyRealm realm = CompanyRealm.Of(core);
        if (person == null || !GrantsPeerage(realm)) return false;
        // 本人已另有王爵、封国的，不再封晋公侯
        if (HeldPeerages.OverHouse(person).Length > 0) return false;
        if (PeeredHouse(person) is { } held)
        {
            // 衍圣公不论军功；已是上公的到顶了
            if (held.house.peerage.sage || held.house.peerage.step <= GentryHouseRules.StepsPerRank) return false;
            PromotePeerage(realm, held, person);
            return true;
        }
        SpecificClan clan = person._specificClan;
        if (clan?.house == null || HoldsPeerage(clan) || Ruling.Contains(clan) || HeadOf(clan)?.identity != person.id && !CanLead(person)) return false;
        Invest(realm, clan, person, GentryHouseRules.StepLow - 1, false, "gentry_peerage_merit", Seat(clan)?.GetCityName() ?? "", herald: true);
        return true;
    }

    // 败军之将论死、下狱的夺去世爵；罪止其身的(衍圣公)不夺
    internal static void ForfeitPeerage(PersonalClanIdentity person)
    {
        if (PeeredHouse(person) is { } clan && !clan.house.peerage.sage) EndPeerage(clan, "crime");
    }
}
