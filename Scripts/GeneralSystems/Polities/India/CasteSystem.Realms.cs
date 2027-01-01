using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 邦国与种姓：婆罗门认不认这家王族，低等王族改称上一等，大国散成诸邦
public static partial class CasteSystem
{
    public static void YearlyRealm(Kingdom kingdom)
    {
        if (!Rules.enabled || !Alive(kingdom)) return;
        try
        {
            if (OrderOf(kingdom) is not { } order)
            {
                // 都城在外、占着这个文明一大片地的外族王朝，同样压不住诸邦
                if (Occupied(kingdom) is { strict: > 0f } held) Split(kingdom, held);
                return;
            }
            if (kingdom.HasRulerPerson() && order.strict > 0f) Court(kingdom, order);
            YearlyCities(kingdom);
            // 东南亚各国自己合多大都行，占了印度本土的照外来王朝算
            CasteOrder land = Outer(kingdom) ? Occupied(kingdom) : order;
            if (land is { strict: > 0f }) Split(kingdom, land);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][种姓] {kingdom.data.name} 结算失败: {exception}");
        }
    }

    private static void Court(Kingdom kingdom, CasteOrder order)
    {
        var data = kingdom.GetOrCreate();
        PersonView ruler = kingdom.RulerPerson();
        int rank = RankOf(order, ruler.Identity, RulerCulture(kingdom), kingdom.religion, out CasteGroup group);
        bool foreign = kingdom.religion != null && ReligionFaith.IsExclusive(kingdom.religion);
        bool home = kingdom.religion != null && ReligionFaith.Of(kingdom.religion) == ReligionFaith.OfCulture(CultureService.GetMainCulture(kingdom.capital, initialize: false));
        // 奉外教的不布施
        bool gift = !foreign && data.caste_favor < Rules.gift_below && Gift(kingdom);
        // 没编入的外族，当政久了、结了亲，渐渐被认
        CasteArrival arrival = rank == CasteRules.Outsider && !foreign ? ArrivalOf(order, RulerCulture(kingdom)) : null;
        data.caste_favor = Rules.Favor(data.caste_favor, Mathf.Min(100f, Rules.FavorTarget(rank, home, foreign, gift) + (arrival == null ? 0f : Rules.Settled(arrival.ruled, arrival.bonds))));
        int risen = Rules.Rise(rank, data.caste_favor, UnityEngine.Random.value);
        long house = ruler.Identity?.specific_clan_id ?? -1L;
        if (risen == rank || house <= 0L) return;
        if (group != null)
        {
            // 新种姓的一家当政受了认可，全种姓跟着抬一等
            string before = GroupName(group);
            group.rank = risen;
            Tell(kingdom, "caste_group_rise_log", before, GroupName(group));
            return;
        }
        // 降了等的(母家低)只是本人，族里原来的等第不高才要改
        if (HouseRank(order, house, null, null, out _) <= risen) return;
        order.houses[house] = risen;
        Tell(kingdom, "caste_house_rise_log", kingdom.GetKingdomName(), ruler.Identity._specificClan?.name ?? ruler.Name, RankName(risen));
    }

    private static bool Gift(Kingdom kingdom)
    {
        int cost = Mathf.Max(Rules.gift_least, Mathf.RoundToInt(kingdom.GetMoney() * Rules.gift_share));
        return TreasurySystem.TrySpend(kingdom, cost, TreasuryCategory.Rites);
    }

    #region 散成诸邦

    // 外族王朝占得最多的那个种姓文明，不到 split_cities 城的不算
    private static CasteOrder Occupied(Kingdom kingdom)
    {
        if (Book.orders.Count == 0 || kingdom.GetEmpire() is { } empire && empire.CoreKingdom != kingdom) return null;
        return Book.orders.Values.OrderByDescending(order => Held(kingdom, order)).FirstOrDefault(order => Held(kingdom, order) >= Rules.split_cities);
    }

    private static void Split(Kingdom kingdom, CasteOrder order)
    {
        Empire empire = kingdom.GetEmpire();
        if (empire != null && empire.CoreKingdom != kingdom) return;
        var data = kingdom.GetOrCreate();
        double now = World.world.getCurWorldTime();
        // 占得过了认可(外族凭兵马)撑得起的份额：散得又快又勤，直到撑得住
        bool over = Full(kingdom, order, 0);
        if (data.caste_split_at >= 0d && now >= data.caste_split_at && Date.getYearsSince(data.caste_split_at) < (over ? 1 : Rules.split_gap_years)) return;
        List<Kingdom> realms = empire?.kingdoms_list.Where(Alive).ToList() ?? new List<Kingdom> { kingdom };
        if (!realms.Contains(kingdom)) realms.Add(kingdom);
        int held = realms.Sum(realm => realm.cities.Count(city => HeartOf(city) == order));
        int legitimacy = empire?.Legitimacy ?? Mathf.RoundToInt(Mathf.Max(0f, data.caste_favor));
        int rank = RankIn(kingdom, order, out CasteGroup group);
        bool otherCaste = rank >= CasteRules.Apart || group != null;
        float chance = Rules.SplitChance(order.cities > 0 ? held / (float)order.cities : 0f, held, Mathf.Max(0f, data.caste_favor), legitimacy, otherCaste, order.strict) + (over ? Rules.split_over * order.strict : 0f);
        // 雄主在位压得住几分；没有雄主的，刚一统的气象里也不散
        if (RulerTraitSystem.FounderReigns(kingdom)) chance *= Rules.hero_hold;
        else if (!(over && Away(kingdom, order)) && UnificationSystem.InGrace(kingdom)) return;
        if (chance <= 0f || UnityEngine.Random.value >= chance) return;
        if (empire != null && (ProvincialCollapseSystem.Active(empire) || SchismSystem.Active(empire))) return;
        if (SecessionGate.Forbids("诸邦自立", kingdom.GetKingdomName())) return;
        // 先是别的种姓、国力大的成员国，没有就放归一片直辖地
        string realmName = empire?.GetEmpireName() ?? kingdom.GetKingdomName();
        foreach (Kingdom member in realms.Where(realm => realm != kingdom && HeartOf(realm) == order && realm.HasRulerPerson())
                     .OrderByDescending(realm => CasteRules.Gap(rank, RulerRank(realm, out _))).ThenByDescending(WarSituation.Power).ToList())
        {
            if (!RebellionSystem.CanAttempt(member) || member.isInWarWith(kingdom) || MembershipCooldown.ManualJoinActive(member)) continue;
            string caste = Caste(member);
            if (!Leave(empire, member, legitimacy)) continue;
            data.caste_split_at = now;
            Tell(kingdom, "caste_member_leaves_log", realmName, caste, member.GetKingdomName());
            return;
        }
        // 最远的那片没有立得起国的首领，就看次远的
        Kingdom local = null;
        foreach (List<City> land in Regions(kingdom, order).Take(3))
        {
            local = AdministrativeControlSystem.ReleaseToLocal(kingdom, land, _ => "independent", out _);
            if (local != null) break;
        }
        if (local == null) return;
        data.caste_split_at = now;
        // 外族王朝留在当地的族人立的国，仍在那个种姓里
        long house = local.RulerPerson().Identity?.specific_clan_id ?? -1L;
        if (group != null && house > 0L && UnityEngine.Random.value < Rules.heir_house) order.houses[house] = GroupBase + group.id;
        Tell(kingdom, "caste_member_leaves_log", realmName, Caste(local), local.GetKingdomName());
    }

    private static string Caste(Kingdom kingdom)
    {
        int rank = RulerRank(kingdom, out CasteGroup group);
        return group != null ? GroupName(group) : RankName(rank);
    }

    private static bool Leave(Empire empire, Kingdom member, int legitimacy)
    {
        if (legitimacy < Rules.war_mandate) return NomadCycleSystem.DeclareIndependence(member, empire, "rebellion_reason_caste_realm");
        member.FinishedSelfPlot();
        empire.leave(member, true, false);
        if (member.IsInEmpire()) return false;
        EmpireLaw.EmpireLawSystem.NoteSecession(member);
        EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(member);
        return true;
    }

    // 各王国法理的地(京畿不算)，离都城远的在前，每片至多直辖城的 release_share
    private static IEnumerable<List<City>> Regions(Kingdom kingdom, CasteOrder order)
    {
        City seat = kingdom.capital;
        KingdomTitle home = seat?.GetTitle();
        if (seat?.city_center == null) return Enumerable.Empty<List<City>>();
        int most = Mathf.FloorToInt(kingdom.cities.Count * Rules.release_share);
        if (most < 1) return Enumerable.Empty<List<City>>();
        return kingdom.cities.Where(city => Alive(city) && city != seat && HeartOf(city) == order && (home == null || city.GetTitle() != home))
            .GroupBy(city => city.GetTitle()?.id ?? -city.id)
            .OrderByDescending(cities => cities.Average(city => Vector2.Distance(city.city_center, seat.city_center)))
            .Select(cities => cities.OrderByDescending(city => city.CountLivingPopulation()).ThenBy(city => city.id).Take(most).ToList()).ToList();
    }

    #endregion
}
