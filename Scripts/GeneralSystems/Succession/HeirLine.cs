using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 继承权(用户 2026-12-27"继承要清晰，还有国与国之间的联姻关系""每个人能详细的看到自己的继承权")：
// 一国的继位次序、今日传位归谁、一个人在各国排第几、两国之间谁娶了谁、一家君临几国。
// 只看，不落成人物、不写存档、不写日志；画页面时才算
public static class HeirLine
{
    // 次序排到第几位为止；一个人至多看几国
    public const int Depth = 24;
    private const int MaxRealms = 12, NearKin = 3, Contenders = 3;

    public sealed class Entry
    {
        public PersonView Person;
        public PersonalClanIdentity Identity;
        public int Rank;
        // 对现任(先君)的称谓
        public string Kin;
        // 他自己君临的别国；他的人在哪一国(与本国不是一国、一朝的才有)
        public Kingdom Reigns, Abroad;
        // 今日传位归他的国
        public List<Kingdom> Gains = new();
    }

    // 归长(主国)、不拆(凭血缘新得)、分得、独承
    public enum BequestKind { Main, Kept, Share, Sole }

    public enum Standing { Crown, Union, Contest, Next, Far, Barred }

    public sealed class Claim
    {
        public Kingdom Realm;
        // 0：不在次序里，或排得太远
        public int Rank;
        public Standing Standing;
        // 不在次序里的缘由(文案键后半截)
        public string Why;
        public List<PersonalClanIdentity> Ahead = new(), Chain = new();
    }

    public sealed class Couple
    {
        public PersonalClanIdentity Ours, Theirs;
        public Kingdom Realm;
    }

    // 某家君临的几国
    public sealed class House
    {
        public SpecificClan Clan;
        public PersonView Head;
        public List<Kingdom> Realms = new();
    }

    public static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    // 君位世袭的国
    public static bool Applies(Kingdom kingdom) =>
        Alive(kingdom) && kingdom.GetRegime() is { } regime && RegimeManager.IsMonarchy(regime.type) &&
        regime.GetLeaderSelectMethod() == LeaderSelectMethod.Succession && !PapacySystem.ElectsRuler(kingdom) && !TransmigrantSystem.IsTransmigrant(kingdom) &&
        !Compatibility.AncientWarfareCompatibility.OwnsObject(kingdom) && EmpireCraftKingdomBehCheckHeir.PredecessorOf(kingdom) != null;

    public static PersonalClanIdentity IdentityOf(PersonView person) => person.Identity ?? person.Body?.GetPersonalIdentity();

    // 分国时这一国归谁；不分的为空
    private static PersonalClanIdentity ShareOf(Kingdom kingdom) =>
        PersonalUnionService.Forecast(kingdom.RulerPerson()).FirstOrDefault(share => share.realm == kingdom).heir;

    // 一国的次序，至多 depth 人
    public static List<Entry> Of(Kingdom kingdom, int depth = Depth)
    {
        var line = new List<Entry>();
        if (!Applies(kingdom)) return line;
        PersonalClanIdentity ruler = EmpireCraftKingdomBehCheckHeir.PredecessorOf(kingdom);
        foreach (PersonView person in EmpireCraftKingdomBehCheckHeir.LineOf(kingdom, depth, ShareOf(kingdom)))
        {
            PersonalClanIdentity identity = IdentityOf(person);
            Kingdom reigns = KingdomRulers.RealmOf(person), home = reigns ?? KinRoster.KingdomOf(identity);
            line.Add(new Entry
            {
                Person = person, Identity = identity, Rank = line.Count + 1, Kin = LineageKinship.Term(ruler, identity), Reigns = reigns == kingdom ? null : reigns,
                Abroad = Foreign(kingdom, home) ? home : null
            });
        }
        return line;
    }

    private static bool Foreign(Kingdom kingdom, Kingdom other) =>
        Alive(other) && other != kingdom && (other.GetEmpire() == null || other.GetEmpire() != kingdom.GetEmpire()) && !KingdomRulers.IsRulerOf(kingdom.RulerPerson(), other);

    // 现任今日去世，名下各国归谁(本国在前)；没有人可立的国 heir 为空
    public static List<(Kingdom realm, PersonalClanIdentity heir, BequestKind kind)> Bequest(Kingdom kingdom)
    {
        var result = new List<(Kingdom, PersonalClanIdentity, BequestKind)>();
        PersonView ruler = kingdom.RulerPerson();
        List<(Kingdom realm, PersonalClanIdentity heir, bool kept)> shares = PersonalUnionService.Forecast(ruler);
        List<Kingdom> realms = ruler.Exists ? PersonalUnionService.GetRealms(ruler) : new List<Kingdom>();
        if (!realms.Contains(kingdom)) realms.Insert(0, kingdom);
        foreach (Kingdom realm in realms.OrderByDescending(realm => realm == kingdom))
        {
            int at = shares.FindIndex(share => share.realm == realm);
            if (at >= 0) result.Add((realm, shares[at].heir, at == 0 ? BequestKind.Main : shares[at].kept ? BequestKind.Kept : BequestKind.Share));
            else result.Add((realm, IdentityOf(EmpireCraftKingdomBehCheckHeir.LineOf(realm, 1).FirstOrDefault()), BequestKind.Sole));
        }
        return result;
    }

    // 子女、兄弟姊妹里不在次序中的，附缘由
    public static List<(PersonalClanIdentity person, string why)> Barred(Kingdom kingdom, ICollection<Entry> line)
    {
        PersonalClanIdentity ruler = EmpireCraftKingdomBehCheckHeir.PredecessorOf(kingdom);
        var listed = new HashSet<long>(line.Select(entry => entry.Identity.id));
        if (ruler == null || line.Count >= Depth) return new List<(PersonalClanIdentity, string)>();
        return SpecificClanManager.getChildren(ruler).Concat(SpecificClanManager.GetSiblingsWithRelation(ruler)).Select(pair => pair.Item2)
            .Where(person => person != null && person.is_alive && !person.is_concubine && person.id != ruler.id && listed.Add(person.id))
            .Select(person => (person, EmpireCraftKingdomBehCheckHeir.BarredWhy(kingdom, person))).ToList();
    }

    // 与哪几国的君主有血缘(同一位共同祖先，或同出一族)，附血缘怎么连上
    private static IEnumerable<(Kingdom realm, List<PersonalClanIdentity> chain)> Near(PersonalClanIdentity person)
    {
        PersonView view = PersonView.Of(person);
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Applies(kingdom) || KingdomRulers.IsRulerOf(view, kingdom)) continue;
            PersonalClanIdentity ruler = EmpireCraftKingdomBehCheckHeir.PredecessorOf(kingdom);
            List<PersonalClanIdentity> chain = LineageKinship.Chain(ruler, person);
            if (chain.Count > 1 || chain.Count == 0 && SpecificClanManager.SameLineage(ruler._specificClan, person._specificClan)) yield return (kingdom, chain);
        }
    }

    // 是不是哪一国君主的血亲、族人(只比家世，不排次序)
    public static bool HasBlood(PersonalClanIdentity person) => person is { is_alive: true } && World.world?.kingdoms != null && Near(person).Any();

    // 一个人在各国的继承权：得位的在前，其余按次序
    public static List<Claim> Claims(PersonalClanIdentity person)
    {
        var claims = new List<Claim>();
        if (person == null || !person.is_alive || World.world?.kingdoms == null) return claims;
        Kingdom own = KingdomRulers.RealmOf(PersonView.Of(person));
        List<(Kingdom realm, List<PersonalClanIdentity> chain)> near = Near(person).ToList();
        foreach ((Kingdom realm, List<PersonalClanIdentity> chain) in near.OrderBy(item => item.chain.Count == 0 ? int.MaxValue : item.chain.Count).ThenBy(item => item.realm.id).Take(MaxRealms))
        {
            List<Entry> line = Of(realm);
            int at = line.FindIndex(entry => entry.Identity.id == person.id);
            string why = at >= 0 || line.Count >= Depth ? null : EmpireCraftKingdomBehCheckHeir.BarredWhy(realm, person);
            // 排不进去的只留近亲：远房的各国都列出来没有意思
            if (at < 0 && (chain.Count == 0 || chain.Count > NearKin)) continue;
            claims.Add(new Claim
            {
                Realm = realm, Rank = at + 1, Why = why, Chain = chain, Ahead = line.Take(at).Select(entry => entry.Identity).ToList(),
                Standing = why != null ? Standing.Barred : at == 0 ? Standing.Crown
                    : at > 0 && at < Contenders && ThroneWarSystem.Applies(realm) || own != null && RoyalMarriageSystem.HasClaim(own, realm) ? Standing.Contest
                    : at > 0 && at < Contenders ? Standing.Next : Standing.Far
            });
        }
        claims = claims.OrderBy(claim => claim.Standing == Standing.Barred).ThenBy(claim => claim.Rank == 0 ? int.MaxValue : claim.Rank)
            .ThenByDescending(claim => claim.Realm.cities?.Count ?? 0).ToList();
        // 头一顶王冠是得位；自己已有一国的，或再往后的都是共主
        bool crowned = own != null;
        foreach (Claim claim in claims.Where(claim => claim.Standing == Standing.Crown))
        {
            if (crowned) claim.Standing = Standing.Union;
            crowned = true;
        }
        return claims;
    }

    // 王室与外国王室的夫妻：君主、子女、兄弟姊妹、孙辈；对方按生身的父系认是哪一国的王室
    public static List<Couple> Couples(Kingdom kingdom)
    {
        var couples = new List<Couple>();
        PersonalClanIdentity ruler = Alive(kingdom) ? EmpireCraftKingdomBehCheckHeir.PredecessorOf(kingdom) : null;
        if (ruler == null) return couples;
        List<(Kingdom realm, SpecificClan house)> houses = World.world.kingdoms.list.Where(realm => Alive(realm) && realm != kingdom && !KingdomRulers.IsRulerOf(kingdom.RulerPerson(), realm))
            .Select(realm => (realm, KingdomRulers.HouseOf(realm))).Where(item => item.Item2 != null && !SpecificClanManager.SameLineage(item.Item2, ruler._specificClan)).ToList();
        if (houses.Count == 0) return couples;
        var seen = new HashSet<long>();
        foreach (PersonalClanIdentity ours in new[] { ruler }.Concat(SpecificClanManager.getChildren(ruler).Concat(SpecificClanManager.GetSiblingsWithRelation(ruler))
                     .Concat(SpecificClanManager.GetGrandChildren(ruler)).Select(pair => pair.Item2)))
        {
            if (ours == null || !ours.is_alive || ours.lover.identity <= 0L || !seen.Add(ours.id)) continue;
            PersonalClanIdentity theirs = SpecificClanManager.getPerson(ours.lover.identity);
            if (theirs == null || !seen.Add(theirs.id)) continue;
            SpecificClan born = SpecificClanManager.getPerson(theirs.father)?._specificClan ?? theirs._specificClan;
            Kingdom reigns = KingdomRulers.RealmOf(PersonView.Of(theirs));
            Kingdom realm = houses.Where(item => item.realm == reigns || SpecificClanManager.SameLineage(item.house, born))
                .OrderByDescending(item => item.realm == reigns).ThenByDescending(item => RoyalMarriageSystem.PactLeft(kingdom, item.realm) > 0)
                .ThenBy(item => item.realm.id).FirstOrDefault().realm;
            if (realm != null) couples.Add(new Couple { Ours = ours, Theirs = theirs, Realm = realm });
        }
        return couples;
    }

    // 君主出自哪一家(帝国按本国)；一家君临几国，本家的在前
    public static List<House> Houses(IEnumerable<Kingdom> kingdoms)
    {
        var houses = new List<House>();
        foreach (Kingdom kingdom in kingdoms)
        {
            SpecificClan clan = KingdomRulers.HouseOf(kingdom);
            if (clan == null) continue;
            House house = houses.FirstOrDefault(item => SpecificClanManager.SameLineage(item.Clan, clan));
            if (house == null) houses.Add(house = new House { Clan = clan, Head = kingdom.RulerPerson() });
            house.Realms.Add(kingdom);
        }
        return houses;
    }

    // 与本国君主同出一家的各国(本国在内，同一位君主的在前)。华夏一朝之内的藩国不算两国
    public static List<Kingdom> FamilyRealms(Kingdom kingdom)
    {
        SpecificClan clan = KingdomRulers.HouseOf(kingdom);
        PersonView ruler = kingdom.RulerPerson();
        return World.world.kingdoms.list.Where(realm => Alive(realm) && (realm == kingdom || KingdomRulers.IsRulerOf(ruler, realm) ||
                clan != null && Foreign(kingdom, realm) && SpecificClanManager.SameLineage(clan, KingdomRulers.HouseOf(realm))))
            .OrderByDescending(realm => realm == kingdom).ThenByDescending(realm => KingdomRulers.IsRulerOf(ruler, realm)).ThenByDescending(realm => realm.cities?.Count ?? 0)
            .ThenBy(realm => realm.id).ToList();
    }
}
