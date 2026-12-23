using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 商盟：三座以上受过特许、自立了的港市结盟，不限国家。盟城商路多赚两成，海寇不敢劫。
// 哪国扣盟城的货、攻打盟城，全盟断它的航，两边都少赚，赔了款才解禁；打起来的盟城由全盟凑钱守城。
// 最富的盟城开钱庄借钱给国王，赖账的话钱庄倒闭，十年没人肯借他
public static class TradeLeagueSystem
{
    private static MerchantRules Rules => Merchants.Rules;
    private static double Now => Merchants.Now;

    // 城 → 所在的盟(每月重算；换世界时随编号对不上自然失效)
    private static readonly Dictionary<long, TradeLeague> ByCity = new();
    private static MerchantWorld _indexed;

    private static void Index()
    {
        ByCity.Clear();
        _indexed = Merchants.Book;
        foreach (TradeLeague league in _indexed.leagues)
            foreach (long id in league.members) ByCity[id] = league;
    }

    public static TradeLeague Of(City city)
    {
        if (city?.data == null || Merchants.Book.leagues.Count == 0) return null;
        if (!ReferenceEquals(_indexed, Merchants.Book)) Index();
        return ByCity.TryGetValue(city.data.id, out TradeLeague league) ? league : null;
    }

    public static List<City> Members(TradeLeague league) => league.members.Select(Merchants.CityOf).Where(city => city != null).ToList();

    // 与这一国有关的盟：有本国的城在内的，其次禁着它的，再次最近的
    public static TradeLeague Near(Kingdom kingdom)
    {
        List<TradeLeague> all = Merchants.Book.leagues;
        return all.FirstOrDefault(league => Members(league).Any(city => city.kingdom == kingdom)) ?? all.FirstOrDefault(league => Ban(league, kingdom) != null) ??
            all.Where(league => Merchants.CityOf(league.head) != null)
                .OrderBy(league => kingdom.capital == null ? 0f : Merchants.Distance(kingdom.capital, Merchants.CityOf(league.head))).FirstOrDefault();
    }

    public static LeagueBan Ban(TradeLeague league, Kingdom kingdom) => kingdom?.data == null ? null : league?.bans.FirstOrDefault(ban => ban.realm == kingdom.id);

    #region 商路(TradeRouteSystem.Settle)

    public static float TradeFactor(City city) => Of(city) != null ? Rules.league_gain : 1f;

    // 这条商路断没断：盟城(和跟着禁运的国)与被禁的国之间不通航；少赚的记在账上
    public static bool Cut(City city, City partner, float value)
    {
        foreach (TradeLeague league in Merchants.Book.leagues)
            foreach (LeagueBan ban in league.bans)
            {
                bool own = city.kingdom.id == ban.realm;
                if (!own && partner.kingdom.id != ban.realm) continue;
                City other = own ? partner : city;
                bool member = Of(other) == league;
                if (!member && !ban.allies.Contains(other.kingdom.id)) continue;
                if (own) ban.lost_realm += value;
                else if (member) ban.lost_league += value;
                return true;
            }
        return false;
    }

    #endregion

    #region 结盟

    private static bool Eligible(City city) => Merchants.Alive(city) && Merchants.Western(city.kingdom) && NavySystem.IsPort(city) &&
        (TownCharterSystem.Charter(city) > MerchantRules.None || HolyRomanSystem.IsFreeCity(city.kingdom));

    private static float Reach => Rules.league_reach * Mathf.Max(MapBox.width, MapBox.height);

    public static void Monthly(int month)
    {
        if (month % 12 == 6) Gather();
        Index();
        foreach (TradeLeague league in Merchants.Book.leagues)
        {
            StepBans(league);
            Seizing(league);
            Defend(league);
        }
        StepLoans();
    }

    private static void Gather()
    {
        List<TradeLeague> leagues = Merchants.Book.leagues;
        foreach (TradeLeague league in leagues.ToList())
        {
            league.members.RemoveAll(id => !Eligible(Merchants.CityOf(id)));
            if (league.members.Count < Rules.league_min)
            {
                leagues.Remove(league);
                if (Merchants.CityOf(league.head) is { } seat) Merchants.Tell(seat.kingdom, "league_over_log", league.name);
                continue;
            }
            league.head = Members(league).OrderByDescending(Merchants.Cash).First().id;
        }
        Index();
        List<City> open = World.world.cities.list.Where(city => Eligible(city) && Of(city) == null).OrderByDescending(Merchants.Cash).ToList();
        // 近处的港入盟，一年一座
        foreach (TradeLeague league in leagues)
        {
            City head = Merchants.CityOf(league.head);
            if (league.members.Count >= Rules.league_most || open.FirstOrDefault(city => Merchants.Distance(city, head) <= Reach) is not { } fresh) continue;
            league.members.Add(fresh.id);
            open.Remove(fresh);
            Merchants.Tell(fresh.kingdom, "league_joined_log", fresh.GetCityName(), league.name);
        }
        if (leagues.Count >= Rules.leagues) return;
        foreach (City head in open)
        {
            List<City> members = open.Where(city => city == head || Merchants.Distance(city, head) <= Reach).OrderBy(city => Merchants.Distance(city, head)).Take(Rules.league_most).ToList();
            if (members.Count < Rules.league_min) continue;
            var league = new TradeLeague
            {
                id = OverallHelperFunc.IdGenerator.NextId(), name = string.Format(LM.Get("league_name"), head.GetCityName()), since = Now, head = head.id,
                members = members.Select(city => city.id).ToList()
            };
            leagues.Add(league);
            Merchants.Tell(head.kingdom, "league_formed_log", string.Join(LM.Get("list_separator"), members.Take(5).Select(city => city.GetCityName())), league.name);
            break;
        }
    }

    // 打起来的盟城：自成一国的钱不够雇兵，各盟城凑一份
    private static void Defend(TradeLeague league)
    {
        foreach (City city in Members(league))
        {
            Kingdom free = city.kingdom;
            if (!HolyRomanSystem.IsFreeCity(free) || !Merchants.Fighting(free) || MercenarySystem.HiredBy(free).Count > 0 || !MercenarySystem.AnyIdle()) continue;
            long raised = 0L;
            foreach (City giver in Members(league))
                if (giver != city) raised += Merchants.Take(giver, Merchants.Cash(giver) / 10L);
            if (raised > 0L) free.AddMoney(Merchants.Int(raised), TreasuryCategory.TownCharter);
            if (MercenarySystem.HireBest(free)) Merchants.Tell(free, "league_defend_log", league.name, city.GetCityName(), MoneyDisplay.Format(raised));
        }
    }

    #endregion

    #region 禁运

    private static bool Attacks(Kingdom kingdom, TradeLeague league) => Members(league).Any(city => HolyRomanSystem.IsFreeCity(city.kingdom) && city.kingdom.isInWarWith(kingdom));

    private static void Impose(TradeLeague league, Kingdom kingdom, string cause, long claim)
    {
        if (Ban(league, kingdom) != null) return;
        league.bans.Add(new LeagueBan { realm = kingdom.id, cause = cause, since = Now, claim = claim });
        Merchants.Tell(kingdom, "league_ban_log", league.name, kingdom.GetKingdomName(), LM.Get("league_cause_" + cause));
    }

    private static void StepBans(TradeLeague league)
    {
        // 攻打盟城的
        foreach (City city in Members(league))
        {
            if (!HolyRomanSystem.IsFreeCity(city.kingdom)) continue;
            foreach (War war in city.kingdom.getWars().ToList())
            {
                if (war?.data == null || war.hasEnded()) continue;
                Kingdom foe = war.isAttacker(city.kingdom) ? war.getMainDefender() : war.getMainAttacker();
                if (Merchants.Alive(foe) && foe != city.kingdom) Impose(league, foe, "attack", Rules.Claim(Math.Max(20L, Merchants.Cash(city) / 5L)));
            }
        }
        foreach (LeagueBan ban in league.bans.ToList())
        {
            Kingdom kingdom = Merchants.Realm(ban.realm);
            if (kingdom == null)
            {
                league.bans.Remove(ban);
                continue;
            }
            // 国王掂量：断航满一年，手头宽裕了就赔
            if (Date.getMonthsSince(ban.since) % 12 != 11 || !CanSettle(league, kingdom)) continue;
            if (UnityEngine.Random.value < (Merchants.Stance(kingdom) < 0 ? 0.25f : 0.6f)) Settle(league, kingdom);
        }
    }

    public static bool CanSettle(TradeLeague league, Kingdom kingdom) => Ban(league, kingdom) is { } ban && !Attacks(kingdom, league) &&
        kingdom.GetTreasuryBalance() >= ban.claim;

    // 赔款解禁
    public static bool Settle(TradeLeague league, Kingdom kingdom)
    {
        if (!CanSettle(league, kingdom)) return false;
        LeagueBan ban = Ban(league, kingdom);
        kingdom.SubMoney(Merchants.Int(ban.claim), TreasuryCategory.Diplomacy);
        List<City> members = Members(league);
        foreach (City city in members) Merchants.Give(city, ban.claim / members.Count);
        league.bans.Remove(ban);
        Merchants.Tell(kingdom, "league_settled_log", kingdom.GetKingdomName(), league.name, MoneyDisplay.Format(ban.claim));
        return true;
    }

    // 居中说和：少赔几成，一桩禁运只说和一回
    public static bool Mediate(TradeLeague league, LeagueBan ban)
    {
        if (league == null || ban == null || ban.mediated) return false;
        ban.mediated = true;
        ban.claim = Math.Max(1L, (long)(ban.claim * Rules.mediate_cut));
        if (Merchants.Realm(ban.realm) is { } kingdom && kingdom.GetTreasuryBalance() >= ban.claim * 2L) Settle(league, kingdom);
        return true;
    }

    // 一同禁运(再点一次撤回)
    public static bool Follow(LeagueBan ban, Kingdom kingdom)
    {
        if (ban == null || kingdom?.data == null || kingdom.id == ban.realm) return false;
        if (!ban.allies.Remove(kingdom.id)) ban.allies.Add(kingdom.id);
        return true;
    }

    public static bool CanSeize(TradeLeague league, Kingdom kingdom) => league != null && Merchants.Western(kingdom) && Ban(league, kingdom) == null &&
        kingdom.cities.Any(NavySystem.IsPort) && Members(league).Any(city => city.kingdom != kingdom);

    // 扣盟城的货：得一笔，换来全盟断航
    public static bool Seize(TradeLeague league, Kingdom kingdom)
    {
        if (!CanSeize(league, kingdom)) return false;
        long taken = Members(league).Where(city => city.kingdom != kingdom).Sum(city => Merchants.Take(city, (long)(Merchants.Cash(city) * Rules.seize_share)));
        if (taken <= 0L) return false;
        kingdom.AddMoney(Merchants.Int(taken), TreasuryCategory.ForcedLevy);
        Impose(league, kingdom, "seize", Rules.Claim(taken));
        return true;
    }

    // 没钱又昏暴的国王打起过路商船的主意
    private static void Seizing(TradeLeague league)
    {
        foreach (Kingdom kingdom in Members(league).Select(city => city.kingdom).Distinct().ToList())
            foreach (Kingdom near in Neighbours(kingdom))
                if (UnityEngine.Random.value < Rules.seize_chance && Merchants.Western(near) && !HolyRomanSystem.IsFreeCity(near) &&
                    near.GetTreasuryBalance() <= TreasurySystem.SafetyReserve(near) / 2L && Merchants.Stance(near) < 0) Seize(league, near);
    }

    // 盟城所在国，和与它通商的国
    private static IEnumerable<Kingdom> Neighbours(Kingdom kingdom) => kingdom.cities.Select(city => Merchants.CityOf(TradeRouteSystem.PartnerOf(city))?.kingdom)
        .Append(kingdom).Where(Merchants.Alive).Distinct().ToList();

    #endregion

    #region 钱庄

    private static bool Open(TradeLeague league) => league != null && (league.bank_closed < 0d || Now >= league.bank_closed);

    // 赖过账、还没满年头的
    public static bool Shunned(Kingdom kingdom) => Merchants.Book.defaults.TryGetValue(kingdom.id, out double at) && Date.getYearsSince(at) < Rules.shun_years;

    public static CityLoan Loan(Kingdom kingdom) => Merchants.Book.loans.FirstOrDefault(loan => loan.realm == kingdom.id);

    public static long Owed(CityLoan loan) => loan == null ? 0L : Rules.Owed(loan.principal, Date.getMonthsSince(loan.since) / 12d);

    // 一国同时只借一笔；倒闭的、禁着它的、它赖过账的不借
    public static long Room(TradeLeague league, Kingdom kingdom)
    {
        City head = Merchants.CityOf(league?.head ?? -1L);
        if (head == null || !Open(league) || !Merchants.Western(kingdom) || Shunned(kingdom) || Ban(league, kingdom) != null || Loan(kingdom) != null) return 0L;
        return Rules.Room(Merchants.Cash(head), StateDebtSystem.AnnualStableIncome(kingdom), RoyalPower.Of(kingdom), 0L);
    }

    public static bool Borrow(TradeLeague league, Kingdom kingdom)
    {
        long sum = Merchants.Take(Merchants.CityOf(league?.head ?? -1L), Room(league, kingdom));
        if (sum <= 0L) return false;
        kingdom.AddMoney(Merchants.Int(sum), TreasuryCategory.CityLoan);
        Merchants.Book.loans.Add(new CityLoan { league = league.id, realm = kingdom.id, principal = sum, since = Now, until = Now + Rules.loan_years * 60d });
        Merchants.Tell(kingdom, "league_loan_log", kingdom.GetKingdomName(), league.name, MoneyDisplay.Format(sum));
        return true;
    }

    public static bool CanRepay(Kingdom kingdom) => Loan(kingdom) is { } loan && kingdom.GetTreasuryBalance() >= Owed(loan);

    public static bool Repay(Kingdom kingdom)
    {
        if (!CanRepay(kingdom)) return false;
        CityLoan loan = Loan(kingdom);
        long owed = Owed(loan);
        kingdom.SubMoney(Merchants.Int(owed), TreasuryCategory.CityLoan);
        if (Merchants.Book.leagues.FirstOrDefault(league => league.id == loan.league) is { } lender) Merchants.Give(Merchants.CityOf(lender.head), owed);
        Merchants.Book.loans.Remove(loan);
        Merchants.Tell(kingdom, "league_repaid_log", kingdom.GetKingdomName(), MoneyDisplay.Format(owed));
        return true;
    }

    // 赖账：钱庄倒闭，十年没人肯借
    public static bool Default(Kingdom kingdom)
    {
        if (Loan(kingdom) is not { } loan) return false;
        Merchants.Book.loans.Remove(loan);
        Merchants.Book.defaults[kingdom.id] = Now;
        TradeLeague lender = Merchants.Book.leagues.FirstOrDefault(league => league.id == loan.league);
        if (lender != null) lender.bank_closed = Now + Rules.shun_years * 60d;
        Merchants.Tell(kingdom, "league_default_log", kingdom.GetKingdomName(), MoneyDisplay.Format(Owed(loan)), lender?.name ?? "");
        return true;
    }

    private static void StepLoans()
    {
        foreach (CityLoan loan in Merchants.Book.loans.ToList())
        {
            Kingdom kingdom = Merchants.Realm(loan.realm);
            if (kingdom == null)
            {
                Merchants.Book.loans.Remove(loan);
                continue;
            }
            long owed = Owed(loan), balance = kingdom.GetTreasuryBalance();
            if (Now < loan.until)
            {
                if (!Merchants.Fighting(kingdom) && balance >= owed + TreasurySystem.SafetyReserve(kingdom) * 3L) Repay(kingdom);
                continue;
            }
            // 到期了：昏暴的索性不还；还不起的宽限一年
            if (Merchants.Stance(kingdom) < 0 && UnityEngine.Random.value < 0.2f) Default(kingdom);
            else if (!Repay(kingdom) && Date.getMonthsSince(loan.until) >= 12) Default(kingdom);
        }
        if (Merchants.Book.leagues.Count == 0) return;
        // 打着仗、国库见底的国王来借
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Merchants.Western(kingdom) || Loan(kingdom) != null || !Merchants.Fighting(kingdom) ||
                kingdom.GetTreasuryBalance() > TreasurySystem.SafetyReserve(kingdom) || UnityEngine.Random.value >= Rules.loan_chance) continue;
            TradeLeague league = Merchants.Book.leagues.Where(Open).OrderByDescending(item => Room(item, kingdom)).FirstOrDefault();
            if (league != null && Room(league, kingdom) >= Rules.loan_least) Borrow(league, kingdom);
        }
    }

    #endregion
}
