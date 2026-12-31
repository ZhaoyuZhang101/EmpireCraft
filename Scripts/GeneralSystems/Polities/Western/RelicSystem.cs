using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 圣物与朝圣(用户 2027-01-01 选定)，只在奉普世教会的西方封建诸国：
//   · 名城的大教堂供着圣物，名声越大朝圣的越多，城库和民间都有进项；圣物可以买来、战胜夺来、被海寇劫走，
//     也可能是假的，揭穿了名声扫地；改了新教的国家会把它焚毁；
//   · 圣地在异教之国手里：对方不与本国交恶，朝圣路就通着，圣战不容易号召；路断的国多了，教权再低也号召得动(PapacySystem.FindTarget)；
//   · 国王可以亲自去朝圣：离国期间王权低落，路上可能病故、被仇家扣下；平安回来名望、王权都涨，或许带回圣物。
// 数值在 RelicRules.json。朝圣按月，其余按年(RoyalHouseSystem)，只在主线程
public static class RelicSystem
{
    public const int Kinds = 8;

    private static RelicRules Rules => RelicRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static float Roll => UnityEngine.Random.value;

    public static RelicState Of(City city) => city?.data == null ? null : city.GetOrCreate().relic;

    // 供圣物、去朝圣的国
    public static bool Applies(Kingdom kingdom) => Rules.enabled && Merchants.Western(kingdom) && kingdom.hasReligion() &&
                                                   ReligionFaith.IsPapal(kingdom.religion) && !PapacySystem.IsProtestant(kingdom.religion);

    #region 每年

    public static void Yearly(Kingdom kingdom)
    {
        if (!Rules.enabled || !Merchants.Alive(kingdom)) return;
        try
        {
            bool applies = Applies(kingdom);
            foreach (City city in kingdom.cities.ToList())
                if (Of(city) is { } relic) Keep(kingdom, city, relic, applies);
            if (!applies) return;
            Acquire(kingdom);
            Road(kingdom);
            if (!Terminal.TerminalHost.Governs(kingdom) && Roll < Rules.trip_chance) Depart(kingdom);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][圣物] {kingdom.data.name} 年结失败: {exception}");
        }
    }

    // 供着的一年：朝圣者带来的钱、名声、被揭穿、被焚
    private static void Keep(Kingdom kingdom, City city, RelicState relic, bool applies)
    {
        if (!applies)
        {
            if (!kingdom.hasReligion() || !PapacySystem.IsProtestant(kingdom.religion) || Roll >= Rules.burn) return;
            city.GetOrCreate().relic = null;
            Tell(kingdom, "relic_burned", city.GetCityName(), Name(relic));
            return;
        }
        city.AddMoney(Rules.Income(relic.fame), TreasuryCategory.Tithe);
        Merchants.Give(city, Rules.TownIncome(relic.fame));
        if (relic.exposed) return;
        relic.fame = Math.Min(100f, relic.fame + Rules.fame_yearly);
        if (!relic.fake || Roll >= Rules.expose) return;
        relic.exposed = true;
        relic.fame = Rules.fame_exposed;
        Tell(kingdom, "relic_exposed", city.GetCityName(), Name(relic));
    }

    // 都城没有真东西的：先看有没有人肯卖，再看自家寻不寻得着
    private static void Acquire(Kingdom kingdom)
    {
        City seat = kingdom.capital;
        bool first = !kingdom.GetOrCreate().relic_sought;
        kingdom.GetOrCreate().relic_sought = true;
        // 一两座城的小国没有供得起圣物的大教堂
        if (Of(seat) is { exposed: false } || kingdom.cities.Count < Rules.least_cities) return;
        if (Roll < (first ? Rules.seed_chance : Rules.find_chance))
        {
            Place(kingdom, seat, "relic_found");
            return;
        }
        if (Roll >= Rules.buy_chance) return;
        foreach (Kingdom seller in World.world.kingdoms.list.ToList())
        {
            if (seller == kingdom || !Applies(seller) || seller.isEnemy(kingdom) || seller.GetMoney() >= kingdom.GetMoney()) continue;
            City home = seller.cities.FirstOrDefault(city => city != seller.capital && Of(city) is { exposed: false });
            if (home == null || kingdom.GetMoney() < (long)Rules.Price(Of(home).fame) * Rules.buy_reserve) continue;
            Buy(kingdom, seller, home);
            return;
        }
    }

    private static void Place(Kingdom kingdom, City city, string key)
    {
        var relic = new RelicState { kind = UnityEngine.Random.Range(0, Kinds), fame = Rules.Fame(Roll), since = Now, fake = Roll < Rules.fake };
        city.GetOrCreate().relic = relic;
        Tell(kingdom, key, city.GetCityName(), Name(relic));
    }

    private static void Buy(Kingdom kingdom, Kingdom seller, City home)
    {
        RelicState relic = Of(home);
        int price = Rules.Price(relic.fame);
        kingdom.SubMoney(price, TreasuryCategory.Tithe);
        seller.AddMoney(price, TreasuryCategory.Tithe);
        home.GetOrCreate().relic = null;
        relic.since = Now;
        kingdom.capital.GetOrCreate().relic = relic;
        Tell(kingdom, "relic_bought", kingdom.GetKingdomName(), home.GetCityName(), Name(relic), MoneyDisplay.Format(price));
    }

    #endregion

    #region 夺走

    // 城被打下(CityPatch，城还在原主手里)：同教的胜者把圣物请回自己的都城
    public static void OnCityTaken(City city, Kingdom taker, Kingdom loser)
    {
        if (Of(city) is not { } relic || loser == null || taker == loser || !Applies(taker)) return;
        City seat = taker.capital;
        if (!Merchants.Alive(seat) || seat == city || Of(seat) is { exposed: false } || WesternRealm.TopOf(taker) == WesternRealm.TopOf(loser)) return;
        city.GetOrCreate().relic = null;
        relic.since = Now;
        seat.GetOrCreate().relic = relic;
        Tell(taker, "relic_looted", taker.GetKingdomName(), city.GetCityName(), Name(relic), seat.GetCityName());
    }

    // 海寇洗劫(VikingSystem.Sack)：金匣熔了，圣物不知去向
    public static void Sacked(City city)
    {
        if (Of(city) is not { } relic || Roll >= Rules.sack_loss) return;
        city.GetOrCreate().relic = null;
        Tell(city.kingdom, "relic_lost", city.GetCityName(), Name(relic));
    }

    #endregion

    #region 朝圣路

    // 这一国去圣地的路断了没有：圣地在异教手里，对方正与本国交战或交恶
    private static bool Cut(Kingdom kingdom, City holy)
    {
        Kingdom holder = holy?.kingdom;
        if (!Merchants.Alive(holder) || holder == kingdom || ReligionSphere.Root(holder.religion) == ReligionSphere.Root(kingdom.religion)) return false;
        return holder.isEnemy(kingdom) || DiplomacyLedger.Opinion(holder, kingdom) < Rules.cut_opinion + (kingdom.GetOrCreate().pilgrim_road_cut ? Rules.cut_ease : 0);
    }

    private static void Road(Kingdom kingdom)
    {
        City holy = PapacySystem.CrusadeCity(kingdom.religion);
        var data = kingdom.GetOrCreate();
        bool cut = Cut(kingdom, holy);
        if (cut != data.pilgrim_road_cut)
        {
            // 一国断了不声张，同教诸国断了一多半(或又通了)才传开
            bool before = RoadCut(kingdom.religion);
            data.pilgrim_road_cut = cut;
            bool after = RoadCut(kingdom.religion);
            if (after != before && holy != null) Tell(kingdom, after ? "pilgrim_road_cut" : "pilgrim_road_open", kingdom.religion.name, holy.GetCityName());
        }
        if (!cut && holy != null && Merchants.Alive(holy.kingdom) && holy.kingdom != kingdom) holy.kingdom.AddMoney(Rules.holy_income, TreasuryCategory.Tithe);
    }

    // 奉这一教的国里，路断了的够不够多(圣战的由头)
    public static bool RoadCut(Religion religion)
    {
        if (!Rules.enabled) return false;
        int all = 0, cut = 0;
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (kingdom.religion != religion || !Applies(kingdom)) continue;
            all++;
            if (kingdom.GetOrCreate().pilgrim_road_cut) cut++;
        }
        return all > 0 && cut >= all * Rules.cut_share;
    }

    #endregion

    #region 国王朝圣

    public static PilgrimTrip Trip(Kingdom kingdom) => kingdom?.data == null ? null : kingdom.GetOrCreate().pilgrimage is { } trip && kingdom.RulerPerson().Identity?.id == trip.ruler ? trip : null;
    public static float PowerShift(Kingdom kingdom) => Trip(kingdom) != null ? Rules.trip_power : 0f;
    public static int TripCost(Kingdom kingdom) => Rules.TripCost(StateDebtSystem.AnnualStableIncome(kingdom));

    // 去哪里：圣地的路通着就去圣地，不然去教廷所在的城，再不然去别国圣物最有名的城
    public static (City city, bool holy) Goal(Kingdom kingdom)
    {
        City holy = PapacySystem.CrusadeCity(kingdom.religion);
        if (Merchants.Alive(holy) && holy.kingdom != kingdom && !Cut(kingdom, holy)) return (holy, true);
        City see = PapacySystem.SeeCity(kingdom.religion);
        if (Merchants.Alive(see) && see.kingdom != kingdom && !see.kingdom.isEnemy(kingdom)) return (see, false);
        return (World.world.kingdoms.list.Where(other => other != kingdom && Applies(other) && !other.isEnemy(kingdom)).SelectMany(other => other.cities)
            .Where(city => Of(city) != null).OrderByDescending(city => Of(city).fame).ThenBy(city => city.id).FirstOrDefault(), false);
    }

    // 去不成的缘由(文案键)，能去为空
    public static string TripBlocker(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return "pilgrim_blocked_realm";
        if (Trip(kingdom) != null) return "pilgrim_blocked_away";
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Alive || ruler.Identity == null || KingdomRulers.RealmOf(ruler) != kingdom || ruler.Age < Rules.trip_from || ruler.Age > Rules.trip_until ||
            RoyalCaptivity.IsCaptive(kingdom)) return "pilgrim_blocked_ruler";
        if (Merchants.Fighting(kingdom)) return "pilgrim_blocked_war";
        double last = kingdom.GetOrCreate().pilgrim_at;
        if (last >= 0d && Date.getYearsSince(last) < Rules.trip_gap) return "pilgrim_blocked_recent";
        if (kingdom.GetMoney() < (long)TripCost(kingdom) * Rules.trip_reserve) return "pilgrim_blocked_money";
        return Goal(kingdom).city == null ? "pilgrim_blocked_goal" : null;
    }

    public static bool Depart(Kingdom kingdom)
    {
        if (TripBlocker(kingdom) != null) return false;
        (City city, bool holy) = Goal(kingdom);
        PersonView ruler = kingdom.RulerPerson();
        int cost = TripCost(kingdom);
        kingdom.SubMoney(cost, TreasuryCategory.Tithe);
        city.AddMoney(cost, TreasuryCategory.Tithe);
        var data = kingdom.GetOrCreate();
        data.pilgrim_at = Now;
        data.pilgrimage = new PilgrimTrip { ruler = ruler.Identity.id, city = city.id, since = Now, months = Rules.Months(Merchants.Distance(kingdom.capital, city)), holy = holy };
        Tell(kingdom, "pilgrim_left", ruler.Name, city.GetCityName(), data.pilgrimage.months);
        return true;
    }

    public static void Monthly()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Merchants.Alive(kingdom) || kingdom.GetOrCreate().pilgrimage is not { } trip) continue;
            try
            {
                if (Trip(kingdom) == null) kingdom.GetOrCreate().pilgrimage = null;
                else Step(kingdom, trip);
            }
            catch (Exception exception)
            {
                kingdom.GetOrCreate().pilgrimage = null;
                LogService.LogWarning($"[EmpireCraft][圣物] {kingdom.data.name} 朝圣结算失败: {exception}");
            }
        }
    }

    private static void Step(Kingdom kingdom, PilgrimTrip trip)
    {
        var data = kingdom.GetOrCreate();
        PersonView ruler = kingdom.RulerPerson();
        string place = Merchants.CityOf(trip.city)?.GetCityName() ?? "";
        // 国里打起来了：半路折返
        if (Merchants.Fighting(kingdom))
        {
            data.pilgrimage = null;
            Tell(kingdom, "pilgrim_hurried", ruler.Name);
            return;
        }
        if (Date.getMonthsSince(trip.since) < trip.months) return;
        data.pilgrimage = null;
        if (Roll < Rules.Death(trip.months, ruler.Age))
        {
            Tell(kingdom, "pilgrim_died", ruler.Name, place);
            FactionPeople.Execute(ruler, string.Format(LM.Get("death_cause_pilgrim"), place), default(PersonView));
            return;
        }
        if (Roll < Rules.trip_captive && Foe(kingdom) is { } foe && RoyalCaptivity.Seize(kingdom, foe)) return;
        ruler.AddRenown(Rules.trip_renown);
        RoyalPower.Shift(kingdom, Rules.trip_gain);
        PapacySystem.AddAuthority(kingdom.religion, Rules.trip_authority);
        Tell(kingdom, "pilgrim_back", ruler.Name, place);
        if (trip.holy && Of(kingdom.capital) is not { exposed: false } && Roll < Rules.trip_relic) Place(kingdom, kingdom.capital, "relic_brought");
    }

    // 路上会扣人的仇家：交恶最深的西方封建国
    private static Kingdom Foe(Kingdom kingdom) => World.world.kingdoms.list.Where(other => other != kingdom && Applies(other))
        .Select(other => (other, opinion: DiplomacyLedger.Opinion(other, kingdom))).Where(item => item.opinion < Rules.cut_opinion)
        .OrderBy(item => item.opinion).ThenBy(item => item.other.id).Select(item => item.other).FirstOrDefault();

    #endregion

    #region 界面

    public static string Name(RelicState relic) => LM.Get("relic_kind_" + Math.Max(0, Math.Min(Kinds - 1, relic.kind)));

    public static string Text(City city) => Of(city) is not { } relic ? null
        : string.Format(LM.Get(relic.exposed ? "relic_text_exposed" : "relic_text"), Name(relic), (int)Math.Round(relic.fame), Rules.Income(relic.fame));

    public static string TripText(Kingdom kingdom) => Trip(kingdom) is not { } trip ? null
        : string.Format(LM.Get("pilgrim_status"), Merchants.CityOf(trip.city)?.GetCityName() ?? "", Math.Max(1, trip.months - Date.getMonthsSince(trip.since)));

    private static void Tell(Kingdom kingdom, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"[EmpireCraft][圣物] {kingdom.GetKingdomName()}：{text}");
    }

    #endregion
}
