using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册里一家世家的世系表要列的人(用户 2026-12-24 "世家世系表和他们的官职呢")：历代宗子在前，其次在本朝做过官的族人
public sealed class BookHouse
{
    public sealed class Member
    {
        // 族谱上清掉了的宗子为空，只剩名字
        public PersonalClanIdentity Person;
        public string Name = "", Mark = "", Office = "";
        public bool Head;
    }

    public string Name = "";
    public readonly List<Member> Members = new();
    // 导出时的田产：城、占那座城田地的百分之几、在那座城排第几
    public readonly List<(string city, float share, int rank)> Lands = new();
    public float Land;
}

// 仿《新唐书·宰相世系表》：本朝的大族，按出仕的人多少、门第高低取前几家(规则 epub_clans)。读世界对象，只在主线程调
public static class BookHouses
{
    // 一家至多几代宗子、几位官员(近的、任过中枢的优先)
    private const int Heads = 8, Officials = 12, Estates = 16;

    public static List<BookHouse> Of(NationAnnals annals)
    {
        var houses = new List<BookHouse>();
        int cap = ScribeArchive.Rules.epub_clans;
        if (annals == null || cap <= 0) return houses;
        long kingdom = annals.Kingdom?.data?.id ?? -1L;
        CompanyRealm realm = annals.Kingdom?.data != null && !annals.Kingdom.isRekt() ? CompanyRealm.Of(annals.Kingdom) : null;
        var royal = new HashSet<long>(annals.Reigns.Select(reign => reign.Identity?._specificClan?.GetRootClan()?.id ?? -1L).Where(id => id >= 0));
        var names = new HashSet<string>(annals.Reigns.Where(reign => !string.IsNullOrWhiteSpace(reign.Identity?.kingdomName)).Select(reign => reign.Identity.kingdomName));
        var ranked = new List<(SpecificClan clan, List<PersonalClanIdentity> officials, float score)>();
        foreach (SpecificClan clan in SpecificClanManager._specificClans.ToList())
        {
            if (clan == null || !clan.gentry && !(clan.house?.heads.Count > 0) || royal.Contains(clan.GetRootClan()?.id ?? clan.id)) continue;
            List<GentryBond> bonds = clan.bonds?.Where(bond => annals.EmpireId >= 0 ? bond.empire_id == annals.EmpireId : bond.empire_id < 0 && bond.kingdom_id == kingdom).ToList() ?? new List<GentryBond>();
            if (bonds.Count == 0 && (realm == null || GentrySystem.RealmOf(clan)?.Key != realm.Key)) continue;
            var court = new HashSet<long>(bonds.SelectMany(bond => bond.court));
            List<PersonalClanIdentity> officials = SpecificClanManager.LineageClans(clan)
                .Where(branch => branch == clan || GentrySystem.GreatHouse(branch) == clan).SelectMany(branch => branch.SnapshotPeople())
                .Where(person => person != null && (court.Contains(person.id) || !string.IsNullOrWhiteSpace(person.officeName) && names.Contains(person.kingdomName ?? "")))
                .GroupBy(person => person.id).Select(group => group.First())
                .OrderByDescending(person => court.Contains(person.id)).ThenByDescending(LineageTree.Birth).ToList();
            int heads = clan.house?.heads.Count ?? 0;
            if (heads + officials.Count < 2) continue;
            ranked.Add((clan, officials, officials.Count * 3f + court.Count * 3f + clan.gentry_pedigree * 0.3f + (clan.gentry ? 10f : 0f)));
        }
        foreach ((SpecificClan clan, List<PersonalClanIdentity> officials, float _) in ranked.OrderByDescending(item => item.score).ThenBy(item => item.clan.id).Take(cap))
        {
            var house = new BookHouse { Name = GentrySystem.JunWang(clan) };
            // 正在任上的照现任官职写
            var seats = new Dictionary<long, string>();
            if (realm != null)
                foreach ((PersonView person, string office) in GentrySystem.SeatsOf(realm, clan))
                    if (person.Identity != null && !string.IsNullOrWhiteSpace(office)) seats[person.Identity.id] = office;
            string Office(PersonalClanIdentity person) => person == null ? "" : seats.TryGetValue(person.id, out string office) ? office : person.officeName ?? "";
            var listed = new HashSet<long>();
            List<HouseHead> heads = clan.house?.heads ?? new List<HouseHead>();
            for (int i = global::System.Math.Max(0, heads.Count - Heads); i < heads.Count; i++)
            {
                PersonalClanIdentity person = SpecificClanManager.getPerson(heads[i].identity);
                if (person != null && !listed.Add(person.id)) continue;
                house.Members.Add(new BookHouse.Member
                {
                    Person = person, Head = true, Name = person?.name ?? heads[i].name, Office = Office(person),
                    Mark = !string.IsNullOrEmpty(heads[i].peerage) ? heads[i].peerage : string.Format(LM.Get("epub_clan_head"), LineageTree.Numeral(i + 1))
                });
            }
            foreach (PersonalClanIdentity person in officials.Where(person => !listed.Contains(person.id)).Take(Officials).OrderBy(LineageTree.Birth))
                house.Members.Add(new BookHouse.Member { Person = person, Name = person.name, Mark = person.granted_title ?? "", Office = Office(person) });
            // 田产没有逐年的账，只有眼下的；已亡的朝代不写
            if (realm != null)
            {
                List<ClanLandHoldingView> held = LandEconomySystem.GetSpecificClanHoldings(clan);
                house.Land = held.Sum(item => item.Share);
                house.Lands.AddRange(held.Take(Estates).Select(item => (item.CityName, item.Share, item.Rank)));
            }
            houses.Add(house);
        }
        return houses;
    }
}
