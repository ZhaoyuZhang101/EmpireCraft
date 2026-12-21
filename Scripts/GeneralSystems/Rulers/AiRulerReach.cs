#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主左右天下大势的几样(用户 2026-12-20"ai能影响世界格局还是太有限了"，四样都选)：
//   调兵(AiRulerArmy)：主攻、固守、手令，战局照它的部署打；
//   纵横(AiRulerStatecraft)：离间、煽动、资助、合纵、调停；
//   不战而取(AiRulerGains)：索地、买城赎城、册封、拓边、移民实边；
//   遇事即议：失城、得城、罢兵、盟国被攻当下另议，放手那挡一年两议(见 Watch)。
// 跟别的事一样先照游戏规则核过再办，数目在 AiRuler.json 的 reach
public static class AiRulerReach
{
    private const double Year = 60d;
    private static AiRulerReachRules Set => AiRulerBook.Rules.reach;

    public static bool Owns(string id) => AiRulerArmy.Owns(id) || AiRulerStatecraft.Owns(id) || AiRulerGains.Owns(id);

    public static string Why(AiRulerSeat seat, AiRulerAct act, Kingdom self, Kingdom target, string value, long pick) =>
        AiRulerArmy.Owns(act.id) ? AiRulerArmy.Why(seat, act, self, value, pick)
        : AiRulerStatecraft.Owns(act.id) ? AiRulerStatecraft.Why(seat, act, self, target, value)
        : AiRulerGains.Why(seat, act, self, target, value, pick);

    public static string Run(AiRulerSeat seat, AiRulerAct act, Kingdom self, Kingdom target, AiRulerDeed deed) =>
        AiRulerArmy.Owns(act.id) ? AiRulerArmy.Run(seat, act, self, deed)
        : AiRulerStatecraft.Owns(act.id) ? AiRulerStatecraft.Run(seat, act, self, target, deed)
        : AiRulerGains.Run(seat, act, self, target, deed);

    // 不点国的几件附在可行之事后头的名单
    public static string Options(AiRulerSeat seat, string id, Kingdom self) =>
        AiRulerArmy.Owns(id) ? AiRulerArmy.Options(seat, id, self) : AiRulerGains.Owns(id) ? AiRulerGains.Options(seat, id, self) : "";

    // 执政页的图标与字；不是这几件的为空
    public static string Icon(string act) => act switch
    {
        "attack" => "swords", "hold" => "shield", "order" => "flag", "sow" => "broken_chain", "incite" => "fire", "back" => "money_bag", "league" => "banners",
        "mediate" => "hands", "demand" => "flag", "buy" => "cash_coins", "invest" => "imperial_seal", "frontier" => "peaks", "migrate" => "people", _ => null
    };

    public static string Text(AiRulerDeed deed) => !Owns(deed.act) ? null : deed.to.Length > 0 ? deed.target + " · " + deed.to : deed.target;

    // ───────── 每月 ─────────
    public static void Month(AiRulerSeat seat, Kingdom self)
    {
        AiRulerArmy.Month(seat, self);
        AiRulerStatecraft.Month(seat, self);
        Watch(seat, self);
    }

    // 失城、得城、罢兵、盟国被攻：没有更要紧的事等着问时另议一回(隔几月才再问见 AiRuler.Urgent)；
    // 放手那挡一年例行两议。头一回只记底账
    private static void Watch(AiRulerSeat seat, Kingdom self)
    {
        var held = (self.cities ?? new List<City>()).Where(city => city?.data != null).Select(city => city.data.id).ToList();
        var wars = self.getWars().Where(war => war?.data != null && !war.hasEnded()).Select(war => war.data.id).ToList();
        var allyWars = new List<long>();
        string allyName = "";
        foreach (Kingdom friend in Friends(self))
            foreach (War war in friend.getWars())
                if (war?.data != null && !war.hasEnded() && war.main_defender == friend && war.main_attacker != self && !war._list_defenders.Contains(self))
                {
                    allyWars.Add(war.data.id);
                    if (allyName.Length == 0 && !seat.reach_ally_wars.Contains(war.data.id)) allyName = friend.GetKingdomName();
                }
        bool first = seat.reach_cities.Count == 0 && seat.reach_wars.Count == 0;
        if (!first && seat.pending.Length == 0 && seat.failed.Length == 0)
        {
            bool fights = seat.Holds("war") || seat.Holds("diplomacy");
            City lost = seat.reach_cities.Where(id => !held.Contains(id)).Select(id => World.world.cities.get(id))
                .FirstOrDefault(city => city?.data != null && !city.isRekt() && city.kingdom != null && city.kingdom != self && !city.kingdom.IsInSameEmpire(self));
            List<City> won = held.Where(id => !seat.reach_cities.Contains(id)).Select(id => World.world.cities.get(id)).Where(city => city?.data != null).ToList();
            bool ended = seat.reach_wars.Any(id => !wars.Contains(id));
            if (fights && lost != null) AiRuler.Pend(seat, "city_lost", lost.GetCityName());
            else if (fights && won.Count >= Set.won_least) AiRuler.Pend(seat, "city_won", string.Join(NeoModLoader.General.LM.Get("list_separator"), won.Take(3).Select(city => city.GetCityName())));
            else if (fights && ended) AiRuler.Pend(seat, "war_over", "");
            else if (fights && allyName.Length > 0) AiRuler.Pend(seat, "ally_attacked", allyName);
            else if (Midyear(seat)) AiRuler.Pend(seat, "midyear", "");
        }
        (seat.reach_cities, seat.reach_wars, seat.reach_ally_wars) = (held, wars, allyWars);
    }

    // 盟国与附庸、朝贡国：被人打了要不要救
    private static IEnumerable<Kingdom> Friends(Kingdom self)
    {
        if (self.hasAlliance())
            foreach (Kingdom ally in self.getAlliance().kingdoms_list)
                if (ally?.data != null && ally != self && !ally.isRekt()) yield return ally;
        foreach (Kingdom other in DiplomacyLedger.NeighboursOf(self))
            if (other?.data != null && !other.isRekt() && FeudalVassalService.GetOverlord(other) == self) yield return other;
    }

    // 放手那挡：一年例行几回，到了半程、离上回又够几月就再议
    private static bool Midyear(AiRulerSeat seat)
    {
        int councils = AiRulerBook.Rules.Freedom(seat.freedom).councils;
        if (councils <= 1 || seat.asked_at < 0d) return false;
        double now = World.world.getCurWorldTime(), gap = Math.Max(1, seat.interval) * Year / councils;
        return now - seat.asked_at >= Math.Max(gap, Set.midyear_months * HelperFunc.WorldPace.MonthSeconds) && seat.next_at - now > Set.midyear_months * HelperFunc.WorldPace.MonthSeconds * 0.5d;
    }
}
#endif
