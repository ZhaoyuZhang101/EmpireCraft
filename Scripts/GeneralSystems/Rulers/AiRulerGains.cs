#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主不战而取(用户 2026-12-20 选「不战而取」)：
//   demand   索地：以兵威索一座接壤之城；它正吃紧、国力悬殊、或城属本国法理的给，不给就记下开战的由头(AiRulerBook.Swear)；
//   buy      买城：出钱买一座接壤之城，本国法理之城赎回打折；它缺钱或与本国交好才卖；
//   invest   册封：赐小国印绶纳为朝贡(帝国)或附庸(封建)，比责其朝贡宽：交好、国力胜过它即可；
//   frontier 拓边：一城向旁边的无人区开拓几块地(照无人区与高原、县址的规矩)；
//   migrate  移民实边：从人最多的腹地迁一批百姓到一城(纯净地图)。
// 城都经 WarGoalSystem.QueueCession 交割，分帧办；数目都在 AiRuler.json 的 reach
public static class AiRulerGains
{
    private const double Year = 60d;
    private static readonly HashSet<string> Ids = new() { "demand", "buy", "invest", "frontier", "migrate" };
    private static AiRulerReachRules Set => AiRulerBook.Rules.reach;
    private static double Now => World.world.getCurWorldTime();

    public static bool Owns(string id) => Ids.Contains(id);

    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    private static int Cities(Kingdom kingdom) => Math.Max(1, kingdom.cities?.Count ?? 1);

    private static double Ratio(Kingdom self, Kingdom target) => WarSituation.Power(self) / Math.Max(1d, WarSituation.Power(target));

    private static AiRulerFreedom Free(AiRulerSeat seat) => AiRulerBook.Rules.Freedom(seat.freedom);

    private static string Lately(AiRulerSeat seat, string key, int years) => AiRulerWorks.Lately(seat, key, years) ? "ai_ruler_why_lately" : null;

    // ───────── 索地、买城 ─────────
    // 对方挨着本国的城，不是都城
    private static IEnumerable<City> Bordering(Kingdom self, Kingdom target) =>
        (target.cities ?? new List<City>()).Where(city => Alive(city) && city != target.capital && city.neighbours_cities?.Any(near => near?.kingdom == self) == true);

    // 本国法理之城：那城的王国法理由本国握着
    public static bool Rightful(Kingdom self, City city) => city.GetTitle() is { } title && (title.main_kingdom == self || title.control_kingdom == self);

    // 点名的城，或挑一座：本国法理的在前，人少的在前
    public static City Pick(Kingdom self, Kingdom target, string value)
    {
        long id = AiRulerRules.Number(value);
        if (id >= 0L)
        {
            City named = World.world.cities.get(id);
            return Alive(named) && named.kingdom == target && Bordering(self, target).Contains(named) ? named : null;
        }
        return Bordering(self, target).OrderByDescending(city => Rightful(self, city)).ThenBy(CityPopulationSystem.GetTotal).FirstOrDefault();
    }

    // 肯给：它正跟别国打仗、国力悬殊、城本属本国法理、或很交好
    private static bool Yields(AiRulerSeat seat, Kingdom self, Kingdom target, City city) =>
        target.hasEnemies() || Ratio(self, target) >= Set.demand_power * 2f * Free(seat).power || Rightful(self, city) || DiplomacyLedger.Opinion(target, self) >= 50;

    public static int Price(Kingdom self, City city)
    {
        float price = Math.Max(Set.buy_least, CityPopulationSystem.GetTotal(city) * Set.buy_per_people);
        return (int)Math.Ceiling(Rightful(self, city) ? price * Set.redeem_share : price);
    }

    // 肯卖：缺钱(国库不到价钱三倍)或交好
    private static bool Sells(AiRulerSeat seat, Kingdom self, Kingdom target, int price) =>
        target.GetMoney() < price * 3 || DiplomacyLedger.Opinion(target, self) >= Set.buy_opinion + 30 + Free(seat).opinion;

    // ───────── 册封 ─────────
    private static Empire Own(Kingdom self) => self.IsEmpire() ? self.GetEmpire() : null;

    // 怎么封：tribute 纳为朝贡，vassal 封为附庸；空 = 按制封不得
    private static string InvestWay(Kingdom self, Kingdom target)
    {
        if (Own(self) is { } empire && TributaryRelations.InReach(target, empire) &&
            DiplomacyActions.Check(AiRulerActs.Diplomacy("tribute"), target, self) == null) return "tribute";
        if (FeudalVassalService.UsesFeudalVassals(self) && !FeudalVassalService.TooFar(self, target) && FeudalVassalService.CanBind(self, target)) return "vassal";
        return "";
    }

    private static bool Invested(Kingdom self, Kingdom target) =>
        Own(self) is { } empire && target.GetTakenAllianceEmpire() == empire || FeudalVassalService.GetOverlord(target) == self;

    // ───────── 拓边 ─────────
    private static bool Ground(TileZone zone) => zone.tiles != null && zone.tiles.Count() is var all and > 0 && zone.tiles.Count(tile => !tile.Type.liquid) * 2 >= all;

    // 一城旁边开拓得了的无人地：无主或本国的、不是化外之地、不翻高原外缘、县址许它领、多半是陆地
    private static bool Open(Kingdom self, City city, TileZone zone) =>
        zone != null && zone.city == null && !WildernessSystem.IsNeutral(zone) && (WildernessSystem.OwnerOf(zone) is not { } owner || owner == self) &&
        !WorldMapWilderness.IsFrontier(zone) && !PlateauSides.Differ(city, zone) && WildernessPlotSystem.MayTake(city, zone) && Ground(zone);

    public static List<TileZone> Frontier(Kingdom self, City city, int most)
    {
        if (city?.zones == null || CityExpansionPatch.AtLimit(city)) return new List<TileZone>();
        var seen = new HashSet<TileZone>(city.zones);
        var found = new List<TileZone>();
        foreach (TileZone own in city.zones)
            if (own?.neighbours != null)
                foreach (TileZone next in own.neighbours)
                    if (next != null && seen.Add(next) && Open(self, city, next)) found.Add(next);
        WorldTile center = city.getTile();
        return found.OrderBy(zone => center == null || zone.centerTile == null ? 0f : Toolbox.SquaredDistTile(center, zone.centerTile)).Take(most).ToList();
    }

    // ───────── 移民 ─────────
    // 迁出的腹地：本国百姓最多的城(不是要迁去的那座)，至少有迁出数的两倍
    public static City Source(Kingdom self, City to) =>
        (self.cities ?? new List<City>()).Where(city => Alive(city) && city != to && CityPopulationSystem.CivilianBackground(city) >= Set.migrate_least * 2)
        .OrderByDescending(CityPopulationSystem.CivilianBackground).FirstOrDefault();

    private static float Movers(City from) =>
        Math.Min(CityPopulationSystem.CivilianBackground(from) * 0.3f, Math.Max(Set.migrate_least, CityPopulationSystem.CivilianBackground(from) * Set.migrate_share));

    private static int MoveCost(float people) => Set.migrate_cost * (int)Math.Ceiling(people / 100f);

    // ───────── 办不成的缘由 ─────────
    public static string Why(AiRulerSeat seat, AiRulerAct act, Kingdom self, Kingdom target, string value, long pick)
    {
        switch (act.id)
        {
            case "demand":
            {
                if (self.isInWarWith(target)) return "ai_ruler_why_busy";
                if (Pick(self, target, value) == null) return "ai_ruler_why_city";
                if (Ratio(self, target) < Set.demand_power * Free(seat).power) return "ai_ruler_why_weak";
                return Lately(seat, "demand:" + target.id, Set.demand_gap_years);
            }
            case "buy":
            {
                if (self.isInWarWith(target)) return "ai_ruler_why_busy";
                City city = Pick(self, target, value);
                if (city == null) return "ai_ruler_why_city";
                if (DiplomacyLedger.Opinion(target, self) < Set.buy_opinion + Free(seat).opinion) return "ai_ruler_why_cold";
                int price = Price(self, city);
                if (!Sells(seat, self, target, price)) return "ai_ruler_why_refused";
                return Lately(seat, "buy:" + target.id, Set.buy_gap_years) ?? AiRulerActs.Short(self, price);
            }
            case "invest":
            {
                if (Invested(self, target)) return "diplomacy_reason_already";
                if (self.isInWarWith(target)) return "ai_ruler_why_busy";
                if (DiplomacyLedger.Opinion(target, self) < Set.invest_opinion + Free(seat).opinion) return "ai_ruler_why_cold";
                if (Ratio(self, target) < Set.invest_power * Free(seat).power) return "ai_ruler_why_weak";
                if (InvestWay(self, target).Length == 0) return "ai_ruler_why_vassal_rule";
                return AiRulerActs.Short(self, Set.invest_per_city * Cities(target));
            }
            case "frontier":
            {
                if (pick < 0L) return Frontierable(self).Any() ? null : "ai_ruler_why_land";
                City city = AiRulerWorks.CityOf(self, pick);
                if (city == null) return "ai_ruler_why_city";
                if (Frontier(self, city, 1).Count == 0) return "ai_ruler_why_land";
                return Lately(seat, "frontier:" + city.data.id, Set.frontier_gap_years) ?? AiRulerActs.Short(self, Set.frontier_cost);
            }
            case "migrate":
            {
                if (!CityPopulationSystem.AbstractPopulationEnabled) return "ai_ruler_why_pure";
                City to = pick < 0L ? self.cities?.FirstOrDefault(Alive) : AiRulerWorks.CityOf(self, pick);
                if (to == null) return "ai_ruler_why_city";
                City from = Source(self, to);
                if (from == null) return "ai_ruler_why_no_people";
                if (pick < 0L) return null;
                return Lately(seat, "migrate:" + to.data.id, Set.migrate_gap_years) ?? AiRulerActs.Short(self, MoveCost(Movers(from)));
            }
        }
        return "diplomacy_reason_invalid";
    }

    private static IEnumerable<City> Frontierable(Kingdom self) =>
        (self.cities ?? new List<City>()).Where(city => Alive(city) && Frontier(self, city, 1).Count > 0);

    // ───────── 去办 ─────────
    public static string Run(AiRulerSeat seat, AiRulerAct act, Kingdom self, Kingdom target, AiRulerDeed deed)
    {
        switch (act.id)
        {
            case "demand":
            {
                City city = Pick(self, target, deed.value);
                seat.last["demand:" + target.id] = Now;
                deed.to = city.GetCityName();
                deed.city = city.data.id;
                if (!Yields(seat, self, target, city))
                {
                    seat.rifts.Add(new AiRulerRift { a = self.id, b = target.id, at = Now, until = Now + Set.sow_years * Year, amount = -Set.demand_refused_opinion, kind = "demand" });
                    AiRulerBook.Swear(seat, target);
                    deed.gain = LM.Get("ai_ruler_gain_demand_refused");
                    return "ai_ruler_why_refused";
                }
                WarGoalSystem.QueueCession(city, self);
                return null;
            }
            case "buy":
            {
                City city = Pick(self, target, deed.value);
                int price = Price(self, city);
                self.SubMoney(price, TreasuryCategory.Diplomacy);
                target.AddMoney(price, TreasuryCategory.Diplomacy);
                seat.last["buy:" + target.id] = Now;
                WarGoalSystem.QueueCession(city, self);
                deed.to = city.GetCityName();
                deed.city = city.data.id;
                if (Rightful(self, city)) deed.gain = LM.Get("ai_ruler_gain_redeem");
                return null;
            }
            case "invest":
            {
                string way = InvestWay(self, target);
                if (way == "tribute") TributaryRelations.Submit(self, target);
                else FeudalVassalService.Bind(self, target);
                if (!Invested(self, target)) return "diplomacy_reason_failed";
                int cost = Set.invest_per_city * Cities(target);
                self.SubMoney(cost, TreasuryCategory.Diplomacy);
                target.AddMoney(cost, TreasuryCategory.Diplomacy);
                PersonView ruler = self.RulerPerson();
                if (ruler.Alive) ruler.AddRenown(Set.invest_renown);
                deed.to = LM.Get("ai_ruler_invest_" + way);
                return null;
            }
            case "frontier":
            {
                City city = AiRulerWorks.CityOf(self, deed.target_id);
                int got = 0;
                using (WildernessSystem.Settle())
                    foreach (TileZone zone in Frontier(self, city, Set.frontier_tiles))
                    {
                        if (zone.city != null) continue;
                        city.addZone(zone);
                        if (zone.city == city) got++;
                    }
                if (got == 0) return "ai_ruler_why_land";
                self.SubMoney(Set.frontier_cost, TreasuryCategory.Construction);
                seat.last["frontier:" + city.data.id] = Now;
                deed.to = string.Format(LM.Get("ai_ruler_gain_frontier"), got);
                return null;
            }
            case "migrate":
            {
                City to = AiRulerWorks.CityOf(self, deed.target_id), from = Source(self, to);
                float moved = CityPopulationSystem.TransferCivilianBackground(from, to, Movers(from));
                if (moved <= 0f) return "diplomacy_reason_failed";
                self.SubMoney(MoveCost(moved), TreasuryCategory.Construction);
                seat.last["migrate:" + to.data.id] = Now;
                deed.to = string.Format(LM.Get("ai_ruler_gain_migrate"), from.GetCityName(), (int)moved);
                return null;
            }
        }
        return "diplomacy_reason_invalid";
    }

    // ───────── 写进国情 ─────────
    public static string Options(AiRulerSeat seat, string id, Kingdom self)
    {
        int most = AiRulerBook.Rules.max_cities;
        string sep = LM.Get("list_separator");
        switch (id)
        {
            case "frontier":
            {
                string list = string.Join(sep, Frontierable(self).Where(city => !AiRulerWorks.Lately(seat, "frontier:" + city.data.id, Set.frontier_gap_years)).Take(most)
                    .Select(city => AiRulerBrief.Say("frontier_city", city.data.id, AiRulerBrief.Plain(city.GetCityName()), Frontier(self, city, Set.frontier_tiles).Count)));
                return (list.Length > 0 ? AiRulerBrief.Say("options", list) : "") + AiRulerBrief.Say("cost", Set.frontier_cost);
            }
            case "migrate":
            {
                City from = Source(self, null);
                if (from == null) return "";
                string list = string.Join(sep, (self.cities ?? new List<City>()).Where(city => Alive(city) && city != from &&
                                                                                              !AiRulerWorks.Lately(seat, "migrate:" + city.data.id, Set.migrate_gap_years))
                    .OrderBy(CityPopulationSystem.GetTotal).Take(most)
                    .Select(city => AiRulerBrief.Say("migrate_city", city.data.id, AiRulerBrief.Plain(city.GetCityName()), (int)CityPopulationSystem.GetTotal(city))));
                return (list.Length > 0 ? AiRulerBrief.Say("options", list) : "") + AiRulerBrief.Say("migrate_from", AiRulerBrief.Plain(from.GetCityName())) +
                       AiRulerBrief.Say("cost", MoveCost(Movers(from)));
            }
        }
        return "";
    }
}
#endif
