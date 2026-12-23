using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 佣兵团：大战后遣散的兵、贫瘠山地的青壮聚成团，全图至多几团，各有团长、所长、名声。打仗的国家竞价，价高者得，雇半年或一年。
// 雇来的是一支真军(见 CorpsSystem.Companies)，月月收钱；欠一月出工不出力，两月就地劫掠，三月倒戈，四月团长夺城自立，
// 名声好的不倒戈，散伙走人。没人雇的向附近的城要买路钱，久了落户。施行中央集权、绝对王权的国不雇，也不再出佣兵
public static class MercenarySystem
{
    private static MerchantRules Rules => Merchants.Rules;
    private static double Now => Merchants.Now;
    private static List<MercenaryCompany> All => Merchants.Book.companies;

    private const int HalfYear = 6, Year = 12;
    // 兵力掉到这么点就散了
    private const float Fewest = 80f;

    public static MercenaryCompany Find(long id) => id < 0L ? null : All.FirstOrDefault(company => company.id == id);
    public static List<MercenaryCompany> Idle() => All.Where(company => company.employer < 0L).ToList();
    public static bool AnyIdle() => All.Any(company => company.employer < 0L);
    public static List<MercenaryCompany> HiredBy(Kingdom kingdom) => kingdom?.data == null ? new List<MercenaryCompany>()
        : All.Where(company => company.employer == kingdom.id).ToList();

    public static PersonView Captain(MercenaryCompany company) => PersonView.Of(SpecificClanManager.getPerson(company.captain));

    // 眼下的价：名声越大越贵
    public static long Price(MercenaryCompany company) => Rules.Price(company.men, company.fame);

    // 战力(FrontSystem)：骑士团的军照骑士团的算
    public static float Factor(CorpsData corps) => corps.company_id < 0L ? PapacySystem.OrderFactor(corps)
        : Find(corps.company_id) is { } company ? Rules.Power(company.owed) : 1f;

    // 有了自己的常备军：中央集权君主制、绝对王权
    private static bool Standing(Kingdom kingdom)
    {
        string culture = CultureService.GetRealmCulture(kingdom);
        return InstitutionSystem.IsEnacted(culture, EstatesSystem.NodeCentral) || InstitutionSystem.IsEnacted(culture, "western_absolutism") ||
            EstatesSystem.Of(kingdom) is { active: true, road: EstatesRules.Absolute };
    }

    public static bool CanHire(Kingdom kingdom) => Merchants.Western(kingdom) && !Standing(kingdom) && HiredBy(kingdom).Count < Rules.company_each;

    // 驻在哪座城：军在雇主的城里就是那座，不然是它的驻地
    public static City Station(MercenaryCompany company)
    {
        Kingdom employer = Merchants.Realm(company.employer);
        if (employer == null) return Merchants.CityOf(company.city);
        CorpsData corps = CorpsSystem.CompanyCorps(employer, company.id);
        City at = CorpsSystem.Zone(corps)?.city;
        return Merchants.Alive(at) && at.kingdom == employer ? at : CorpsSystem.Home(corps) is { } home && home.kingdom == employer ? home : employer.capital;
    }

    #region 成团

    public static void OnWarEnded(War war)
    {
        if (war?.data == null || WarSituation.WarYears(war) < Rules.company_war_years || All.Count >= Rules.companies) return;
        Kingdom[] sides = { war.getMainAttacker(), war.getMainDefender() };
        List<Kingdom> homes = sides.Where(side => Merchants.Western(side) && !Standing(side)).ToList();
        if (homes.Count == 0 || UnityEngine.Random.value >= Rules.company_war_chance) return;
        Kingdom home = homes[UnityEngine.Random.Range(0, homes.Count)];
        // 收场这一刻城的归属还在变，下个月才成团
        _pending.Add(home.id);
    }

    private static readonly List<long> _pending = new();

    private static void Gather(int month)
    {
        foreach (long id in _pending)
            if (Merchants.Realm(id) is { } home && home.cities.Where(Musters).ToList() is { Count: > 0 } towns) Form(towns.GetRandom());
        _pending.Clear();
        if (month % 12 != 9 || All.Count >= Rules.companies / 2 || UnityEngine.Random.value >= Rules.company_poor_chance) return;
        // 山地穷城的青壮
        List<City> poor = World.world.cities.list.Where(city => Merchants.Alive(city) && Merchants.Western(city.kingdom) && !Standing(city.kingdom) &&
            CityConstructionSystem.Wealth(city) < 0.35f && Musters(city) && Rough(city)).ToList();
        if (poor.Count > 0) Form(poor[UnityEngine.Random.Range(0, poor.Count)]);
    }

    // 人够不够凑一团
    private static bool Musters(City city) => Rules.Strength(CityPopulationSystem.GetBackgroundTotal(city)) >= Rules.company_min;

    private static bool Rough(City city) => city.zones.Count > 0 && city.zones.Count(TerrainSystem.Mountainous) >= city.zones.Count * 0.1f;

    // 在这座城成团
    public static MercenaryCompany Form(City city)
    {
        if (!Merchants.Alive(city) || All.Count >= Rules.companies) return null;
        int men = Rules.Strength(CityPopulationSystem.GetBackgroundTotal(city));
        if (men < Rules.company_min) return null;
        var recruit = PersonRecruit.Record(city, PersonRecruit.Kind.Soldier);
        if (recruit == null) return null;
        string[] names = LM.Get("merc_names").Split('|');
        List<string> free = names.Where(name => All.All(company => company.name != name)).ToList();
        CorpsArmSystem.Arm[] arms = { CorpsArmSystem.Arm.Infantry, CorpsArmSystem.Arm.Archer, CorpsArmSystem.Arm.Cavalry };
        var made = new MercenaryCompany
        {
            id = OverallHelperFunc.IdGenerator.NextId(), name = free.Count == 0 ? names[0] : free.GetRandom(), captain = recruit.id, city = city.id,
            arm = (int)arms.GetRandom(), fame = UnityEngine.Random.Range(2, 5), since = Now, idle_since = Now
        };
        made.men = CorpsSystem.Muster(city, made.population, men);
        made.full = made.men;
        if (made.men < Fewest)
        {
            CorpsSystem.Settle(city, made.population);
            return null;
        }
        All.Add(made);
        Merchants.Tell(city.kingdom, "merc_formed_log", Captain(made).Name, city.GetCityName(), made.name);
        return made;
    }

    private static void Disband(MercenaryCompany company, string key)
    {
        City city = Merchants.CityOf(company.city);
        if (city != null)
        {
            CorpsSystem.Settle(city, company.population);
            Merchants.Give(city, company.purse);
            Merchants.Tell(city.kingdom, key, company.name, city.GetCityName());
        }
        All.Remove(company);
    }

    #endregion

    #region 雇

    // 雇下：先付头一个月
    public static bool Hire(MercenaryCompany company, Kingdom kingdom, int months, long price)
    {
        if (company == null || company.employer >= 0L || !CanHire(kingdom) || kingdom.GetTreasuryBalance() < price) return false;
        City home = Post(kingdom, Merchants.CityOf(company.city));
        PersonView captain = Lead(company, home);
        CorpsData corps = CorpsSystem.RaiseCompany(kingdom, home, company, captain);
        if (corps == null) return false;
        company.employer = kingdom.id;
        company.price = price;
        company.hired_at = Now;
        company.until = Now + months * 5d;
        company.owed = company.fought = 0;
        company.lost = 0f;
        company.pays.Clear();
        company.bids.Clear();
        company.bid_at = company.idle_since = -1d;
        Pay(company, kingdom);
        Merchants.Tell(kingdom, "merc_hired_log", kingdom.GetKingdomName(), company.name, MoneyDisplay.Format(price));
        return true;
    }

    // 驻哪座城：离它来路最近的本国城
    private static City Post(Kingdom kingdom, City from) => from == null ? kingdom.capital
        : kingdom.cities.Where(Merchants.Alive).OrderBy(city => Merchants.Distance(city, from)).FirstOrDefault() ?? kingdom.capital;

    // 团长；故去了就从驻地另推一位
    private static PersonView Lead(MercenaryCompany company, City city)
    {
        PersonView captain = Captain(company);
        if (captain.Exists && captain.Alive || city == null || PersonRecruit.Record(city, PersonRecruit.Kind.Soldier) is not { } next) return captain;
        company.captain = next.id;
        return PersonView.Of(next);
    }

    // 加价抢雇要出多少
    public static long Outbid(MercenaryCompany company) => (long)Math.Ceiling(Math.Max(Price(company), company.bids.Count == 0 ? 0L : company.bids.Max(bid => bid.price)) *
        (company.bids.Count == 0 ? 1f : Rules.outbid));

    // 雇得起的里头兵最多的一团，雇一年
    public static bool HireBest(Kingdom kingdom)
    {
        if (!CanHire(kingdom)) return false;
        MercenaryCompany pick = Idle().Where(company => kingdom.GetTreasuryBalance() >= Outbid(company) * 3L).OrderByDescending(company => company.men).FirstOrDefault();
        return pick != null && Hire(pick, kingdom, Year, Outbid(pick));
    }

    // 各国出价：打着仗、付得起头几个月的；第二个月价高者得
    private static void Market()
    {
        List<MercenaryCompany> idle = Idle();
        if (idle.Count == 0) return;
        List<Kingdom> buyers = World.world.kingdoms.list.Where(kingdom => CanHire(kingdom) && Merchants.Fighting(kingdom)).ToList();
        foreach (MercenaryCompany company in idle)
        {
            company.bids.RemoveAll(bid => Merchants.Realm(bid.realm) is not { } kingdom || !buyers.Contains(kingdom) || kingdom.GetTreasuryBalance() < bid.price * 2L);
            if (company.bids.Count == 0) company.bid_at = -1d;
            else if (Date.getMonthsSince(company.bid_at) >= 1)
            {
                foreach (MercenaryBid bid in company.bids.OrderByDescending(item => item.price).ToList())
                    if (Hire(company, Merchants.Realm(bid.realm), UnityEngine.Random.value < 0.5f ? HalfYear : Year, bid.price)) break;
                if (company.employer >= 0L) continue;
                company.bids.Clear();
                company.bid_at = -1d;
            }
            long price = Price(company);
            foreach (Kingdom kingdom in buyers)
            {
                if (company.bids.Any(bid => bid.realm == kingdom.id)) continue;
                long balance = kingdom.GetTreasuryBalance(), reserve = TreasurySystem.SafetyReserve(kingdom);
                if (!MerchantRules.Affords(balance, reserve, price, Rules.afford_months) || UnityEngine.Random.value >= 0.35f) continue;
                // 手头越宽越肯加价
                long most = (balance - reserve / 2L) / Rules.afford_months, bid = Math.Min(most, (long)(price * UnityEngine.Random.Range(1f, 1.5f)));
                company.bids.Add(new MercenaryBid { realm = kingdom.id, price = Math.Max(price, bid) });
                if (company.bid_at < 0d) company.bid_at = Now;
            }
        }
    }

    // 敌国暗中出的价：和雇主打着仗、养得起的
    public static (Kingdom foe, long price) Tempter(MercenaryCompany company)
    {
        Kingdom employer = Merchants.Realm(company.employer);
        if (employer == null) return default;
        long price = Price(company);
        Kingdom foe = World.world.kingdoms.list.Where(kingdom => kingdom != employer && CanHire(kingdom) && kingdom.isInWarWith(employer) &&
            kingdom.GetTreasuryBalance() >= price * 3L).OrderByDescending(kingdom => kingdom.GetTreasuryBalance()).FirstOrDefault();
        return foe == null ? default : (foe, price);
    }

    #endregion

    #region 每月

    public static void Monthly(int month)
    {
        Gather(month);
        foreach (MercenaryCompany company in All.ToList())
        {
            if (company.employer >= 0L) Serve(company);
            else Wander(company, month);
        }
        Market();
    }

    private static void Serve(MercenaryCompany company)
    {
        Kingdom employer = Merchants.Realm(company.employer);
        if (employer == null)
        {
            // 雇主亡了：人还在，另找主顾
            company.city = Merchants.CityOf(company.city)?.id ?? World.world.cities.list.Where(city => Merchants.Alive(city) && Merchants.Western(city.kingdom)).Select(city => city.id)
                .DefaultIfEmpty(-1L).First();
            Unhire(company);
            return;
        }
        CorpsData corps = CorpsSystem.CompanyCorps(employer, company.id);
        if (corps == null || corps.strength < Fewest)
        {
            if (corps != null) Merchants.Tell(employer, "merc_wiped_log", company.name);
            if (corps != null) CorpsSystem.Disband(employer, corps);
            All.Remove(company);
            return;
        }
        company.lost += Mathf.Max(0f, company.men - corps.strength);
        company.men = corps.strength;
        company.population = corps.population;
        if (FrontSystem.EngagedLastMonth(corps)) company.fought++;
        City station = Station(company);
        if (station != null) company.city = station.id;
        if (Now >= company.until)
        {
            Expire(company, employer);
            return;
        }
        if (Pay(company, employer)) return;
        switch (Rules.Step(company.owed, company.fame))
        {
            case MerchantRules.Slack: Merchants.Tell(employer, "merc_slack_log", employer.GetKingdomName(), company.name); break;
            case MerchantRules.Loot: Plunder(company, employer, station); break;
            case MerchantRules.Defect:
                if (Tempter(company) is { foe: { } foe } offer) Turn(company, employer, foe, offer.price);
                break;
            case MerchantRules.Seize: SeizeCity(company, employer, station); break;
            case MerchantRules.Leave:
                Merchants.Tell(employer, "merc_left_log", company.name, employer.GetKingdomName());
                Dismiss(company);
                break;
        }
    }

    // 发一个月的钱；发不出记一个月欠
    private static bool Pay(MercenaryCompany company, Kingdom employer)
    {
        bool paid = employer.GetTreasuryBalance() >= company.price;
        if (paid)
        {
            employer.SubMoney(Merchants.Int(company.price), TreasuryCategory.Mercenary);
            Pocket(company, employer, company.price);
            company.owed = 0;
        }
        else company.owed++;
        company.pays.Add(paid ? 1 : 0);
        if (company.pays.Count > Year) company.pays.RemoveAt(0);
        return paid;
    }

    // 三成留在团里，其余花在驻地
    private static void Pocket(MercenaryCompany company, Kingdom employer, long sum)
    {
        long kept = sum * 3L / 10L;
        company.purse += kept;
        EnterpriseSystem.ReturnToLocal(Station(company) ?? employer.capital, Merchants.Int(sum - kept));
    }

    private static void Expire(MercenaryCompany company, Kingdom employer)
    {
        if (company.owed == 0 && company.fought >= 3) company.fame = Math.Min(5, company.fame + 1);
        // 仗还在打、出得起，就续
        if (Merchants.Fighting(employer) && !Standing(employer) && company.owed == 0 &&
            MerchantRules.Affords(employer.GetTreasuryBalance(), TreasurySystem.SafetyReserve(employer), Price(company), HalfYear))
        {
            Renew(company);
            return;
        }
        Merchants.Tell(employer, "merc_expired_log", company.name, employer.GetKingdomName());
        Dismiss(company);
    }

    // 续约半年，按眼下的价
    public static bool Renew(MercenaryCompany company)
    {
        if (company == null || company.employer < 0L || company.owed > 0) return false;
        company.price = Price(company);
        company.until = Math.Max(company.until, Now) + HalfYear * 5d;
        company.fought = 0;
        company.lost = 0f;
        return true;
    }

    public static long Arrears(MercenaryCompany company) => company.price * company.owed;

    public static bool PayArrears(MercenaryCompany company)
    {
        Kingdom employer = Merchants.Realm(company?.employer ?? -1L);
        if (employer == null || company.owed <= 0) return false;
        long sum = Arrears(company);
        if (employer.GetTreasuryBalance() < sum) return false;
        employer.SubMoney(Merchants.Int(sum), TreasuryCategory.Mercenary);
        Pocket(company, employer, sum);
        for (int i = company.pays.Count - 1, left = company.owed; i >= 0 && left > 0; i--, left--) company.pays[i] = 1;
        company.owed = 0;
        return true;
    }

    // 遣散：就地待雇
    public static bool Dismiss(MercenaryCompany company)
    {
        Kingdom employer = Merchants.Realm(company?.employer ?? -1L);
        if (employer == null) return false;
        City station = Station(company);
        if (station != null) company.city = station.id;
        CorpsSystem.ReleaseCompany(employer, CorpsSystem.CompanyCorps(employer, company.id));
        Unhire(company);
        return true;
    }

    private static void Unhire(MercenaryCompany company)
    {
        company.employer = -1L;
        company.until = company.hired_at = -1d;
        company.owed = 0;
        company.pays.Clear();
        company.idle_since = Now;
    }

    // 就地劫掠
    private static void Plunder(MercenaryCompany company, Kingdom employer, City city)
    {
        if (city == null) return;
        long taken = Merchants.Take(city, (long)(Merchants.Cash(city) * Rules.loot_share));
        company.purse += taken;
        Merchants.Tell(employer, "merc_loot_log", company.name, city.GetCityName(), MoneyDisplay.Format(taken));
    }

    // 倒戈：带着兵投到敌国名下
    private static void Turn(MercenaryCompany company, Kingdom from, Kingdom to, long price)
    {
        Dismiss(company);
        company.fame = Math.Max(1, company.fame - 1);
        Merchants.Tell(from, "merc_turned_log", company.name, from.GetKingdomName(), to.GetKingdomName());
        Hire(company, to, Year, price);
    }

    // 团长夺了驻地自立；都城夺不动，换最近的一座
    private static void SeizeCity(MercenaryCompany company, Kingdom employer, City station)
    {
        City city = station != null && station != employer.capital ? station : station == null ? null
            : employer.cities.Where(item => Merchants.Alive(item) && item != employer.capital).OrderBy(item => Merchants.Distance(item, station)).FirstOrDefault();
        string culture = CultureService.GetRealmCulture(employer), former = employer.GetKingdomName();
        CorpsData corps = CorpsSystem.CompanyCorps(employer, company.id);
        PersonView captain = Lead(company, city);
        if (city != null && captain.Exists)
        {
            if (captain.Body == null) captain.MoveTo(city);
            CorpsSystem.ReleaseCompany(employer, corps);
            Kingdom realm = KingdomFounding.Found(city, captain);
            if (Merchants.Alive(realm) && realm != employer)
            {
                CultureService.SetRealmCulture(realm, culture, allowLegacyInstitutions: false);
                realm.AddMoney(Merchants.Int(company.purse), TreasuryCategory.Other);
                CorpsSystem.SettleCompany(CorpsSystem.RaiseCompany(realm, city, company, default));
                All.Remove(company);
                Merchants.Tell(realm, "merc_seized_log", company.name, captain.Name, city.GetCityName(), former);
                return;
            }
            // 立不成(不许自立的法则开着)：带人走
            company.city = city.id;
            Unhire(company);
        }
        else Dismiss(company);
        Merchants.Tell(employer, "merc_left_log", company.name, former);
    }

    // 被围歼、俘虏(CorpsSystem.CaptureCorps)：雇兵不替人守节，折一半人，就地待雇
    public static bool Captured(Kingdom from, CorpsData corps, Kingdom captor)
    {
        if (Find(corps.company_id) is not { } company) return false;
        CorpsSystem.Casualties(corps, corps.strength * 0.5f);
        company.men = corps.strength;
        company.population = corps.population;
        company.fame = Math.Max(1, company.fame - 1);
        CorpsSystem.ReleaseCompany(from, corps);
        if (captor?.capital != null) company.city = captor.capital.id;
        Unhire(company);
        return true;
    }

    // 没人雇：吃老本；吃完了向附近的城要买路钱；久了落户
    private static void Wander(MercenaryCompany company, int month)
    {
        City city = Merchants.CityOf(company.city);
        if (city == null)
        {
            All.Remove(company);
            return;
        }
        if (Date.getYearsSince(company.idle_since) >= Rules.idle_years || company.men < Fewest)
        {
            Disband(company, "merc_settled_log");
            return;
        }
        Lead(company, city);
        // 缺的人慢慢补
        if (company.men < company.full * 0.95f && CityPopulationSystem.GetBackgroundTotal(city) > company.full * 4f)
            company.men += CorpsSystem.Muster(city, company.population, company.full * 0.03f);
        long keep = Math.Max(1L, (long)(company.men * 0.01f));
        if (company.purse >= keep)
        {
            company.purse -= keep;
            Merchants.Give(city, keep);
            return;
        }
        if ((company.id + month) % Rules.toll_months != 0) return;
        long toll = Merchants.Take(city, (long)(Merchants.Cash(city) * Rules.toll_share));
        company.purse += toll;
        if (toll > 0L) FrontSystem.Log(city.kingdom, string.Format(LM.Get("merc_toll_log"), company.name, city.GetCityName(), MoneyDisplay.Format(toll)));
    }

    #endregion
}
