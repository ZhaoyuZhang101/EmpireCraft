#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 发问时附上的国情：本国、诸国(各对它可行哪些事)、朝议、子嗣、前几回的决策与结果。句子的样子在 AiRuler.json 的 say 里
public static class AiRulerBrief
{
    private static AiRulerRules Rules => AiRulerBook.Rules;

    public static string Say(string key, params object[] args) =>
        Rules.say.TryGetValue(key, out string line) ? string.Format(line, args) : string.Join(" ", args);

    internal static string Plain(string text) => Regex.Replace(text ?? "", "<[^>]*>", "").Replace('\n', ' ').Trim();

    public static int Heart(Kingdom realm) => 100 - Mathf.RoundToInt(PopularGrievance.Index(realm));

    public static string YearText(Kingdom realm)
    {
        Empire empire = realm?.GetEmpire();
        if (empire != null && empire.HasYearName()) return Plain(empire.GetYearNameWithTime());
        return string.Format(LM.Get("ai_ruler_year"), Date.getCurrentYear());
    }

    public static string Text(AiRulerSeat seat, Kingdom self, string cause)
    {
        var text = new StringBuilder();
        void Section(string key, IEnumerable<string> lines)
        {
            string body = string.Join("\n", lines);
            if (body.Length > 0) text.Append(AiRulerRules.Of(Rules.heads, key)).Append('\n').Append(body).Append("\n\n");
        }
        Section("cause", new[] { cause, Say("limits", Rules.Most(seat.most), AiRuler.PurseOf(seat, self)) });
        PersonView ruler = self.RulerPerson();
        var own = new List<string>
        {
            Say("self", Plain(self.GetKingdomFullName()), YearText(self), Plain(DiplomacyLedger.Standing(self)), ruler.Alive ? ruler.Name : "—", ruler.Alive ? ruler.Age : 0,
                WarSituation.SideCities(self), WarSituation.SideWarriors(self), self.GetMoney(), TreasurySystem.Report(self)?.operating_balance ?? 0, Heart(self),
                AiRulerActs.TaxOf(self))
        };
        if (AiRulerWorks.Origins(self) is { Length: > 0 } origins) own.Add(origins);
        if (seat.Holds("reform") || seat.Holds("move"))
            own.Add(Say("authority", RulerDecrees.Authority(self), RulerDecrees.MoveCapitalAuthority, RulerDecrees.JingAuthority, RulerDecrees.ReformAuthority));
        if (seat.strategy.Length > 0) own.Add(Say("strategy", seat.strategy_era, seat.strategy));
        Section("self", own);
        Section("plan", new[] { AiRulerCourse.Brief(seat, self) });
        Section("others", Targets(self).Select(other => Line(seat, self, other)));
        // 有一件事要点城才列
        if (Rules.acts.Any(act => act.city && act.power != "move" && seat.Holds(act.power))) Section("cities", new[] { string.Join("；", Cities(self)) });
        Section("court", AiRulerCourt.Brief(seat, self).Select(Plain));
        Section("heirs", AiRulerCourt.BriefHeirs(seat, self));
        Section("past", seat.decisions.Skip(Math.Max(0, seat.decisions.Count - 4)).Select(past =>
            Say("past", past.era, past.title, past.deeds.Count == 0 ? Say("none") : string.Join("；", past.deeds.Select(deed =>
                Say("deed", deed.act, deed.target, deed.value, deed.gain.Length > 0 ? " " + deed.gain : "").Trim() + (deed.done ? Say("done") : Say("undone", deed.note.Length > 0 ? deed.note : Plain(LM.Get(deed.why)))))))));
        // 各事的说明随嘱咐发过了，这里只说眼下办得了哪些；没有别的话要说的并成一行
        var ready = Rules.acts.Where(act => !act.target && seat.Holds(act.power) && AiRulerActs.Why(seat, act, self, null, "") == null).Select(act =>
        {
            string now = AiRulerActs.Standing(act, self);
            return (act.id, more: (now.Length > 0 ? Say("now", now) : "") + (act.power == "name" ? AiRulerNames.Options(act.id, self) : AiRulerWorks.Options(act.id, self)));
        }).ToList();
        Section("acts", new[] { string.Join("、", ready.Where(act => act.more.Length == 0).Select(act => act.id)) }.Where(line => line.Length > 0)
            .Concat(ready.Where(act => act.more.Length > 0).Select(act => act.id + act.more)));
        return text.ToString().Trim();
    }

    // 可点的城：都城在前，再看边城、饥荒、人口
    private static IEnumerable<string> Cities(Kingdom self)
    {
        bool Border(City city) => city.neighbours_cities?.Any(near => near?.kingdom != null && near.kingdom != self && !near.kingdom.IsInSameEmpire(self)) == true;
        return (self.cities ?? new List<City>()).Where(city => city?.data != null && !city.isRekt())
            .Select(city => (city, border: Border(city), famine: FamineUnrestSystem.InFamine(city), people: CityPopulationSystem.GetTotal(city)))
            .OrderByDescending(item => item.city == self.capital).ThenByDescending(item => item.famine).ThenByDescending(item => item.people).Take(Rules.max_cities)
            .Select(item => Say("city", Plain(item.city.GetCityName()), "C" + item.city.data.id, Say("city_people", item.people),
                (item.city == self.capital ? Say("city_capital") : "") + (item.border ? Say("city_border") : "") + (item.famine ? Say("city_famine") : "")));
    }

    // 说得上话的国：在打的、接壤的、结盟的；四面无邻时取最强的几国
    public static List<Kingdom> Targets(Kingdom self)
    {
        var found = new HashSet<Kingdom>();
        foreach (War war in self.getWars())
            if (war?.data != null && !war.hasEnded())
            {
                found.Add(war.main_attacker);
                found.Add(war.main_defender);
            }
        var foes = new HashSet<Kingdom>(found);
        foreach (Kingdom near in DiplomacyLedger.NeighboursOf(self)) found.Add(DiplomacyLedger.TopOf(near));
        if (self.hasAlliance()) found.UnionWith(self.getAlliance().kingdoms_list);
        bool Fits(Kingdom other) => other?.data != null && !other.isRekt() && other.isCiv() && other != self && !self.IsInSameEmpire(other);
        if (!found.Any(Fits))
            found.UnionWith(DiplomacyLedger.Realms().Where(other => Fits(other) && DiplomacyLedger.TopOf(other) == other).OrderByDescending(WarSituation.Power).Take(4));
        return found.Where(Fits).OrderByDescending(foes.Contains).ThenByDescending(WarSituation.Power).Take(Rules.max_targets).ToList();
    }

    private static string Line(AiRulerSeat seat, Kingdom self, Kingdom other)
    {
        double own = Math.Max(1d, WarSituation.Power(self));
        War war = AiRulerActs.WarBetween(self, other);
        string ties = string.Join("、", DiplomacyLedger.Ties(self, other).Take(4).Select(tie => Plain(tie.text))),
            can = string.Join("、", Rules.acts.Where(act => act.target && AiRulerActs.Why(seat, act, self, other, "") == null).Select(act => act.id));
        return Say("other", Plain(other.GetKingdomFullName()), "K" + other.id, Plain(DiplomacyLedger.Standing(other)), WarSituation.SideCities(other),
                   WarSituation.SideWarriors(other), (WarSituation.Power(other) / own).ToString("0.0", CultureInfo.InvariantCulture), DiplomacyLedger.Opinion(other, self),
                   ties.Length == 0 ? Say("none") : ties, can.Length == 0 ? Say("none") : can) +
               (war == null ? "" : Say("war", WarSituation.WarYears(war).ToString("0.#", CultureInfo.InvariantCulture)));
    }
}
#endif
