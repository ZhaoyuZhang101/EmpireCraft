#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.GameClassExtensions;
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

    private static string Plain(string text) => Regex.Replace(text ?? "", "<[^>]*>", "").Replace('\n', ' ').Trim();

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
        Section("cause", new[] { cause });
        PersonView ruler = self.RulerPerson();
        var own = new List<string>
        {
            Say("self", Plain(self.GetKingdomFullName()), YearText(self), Plain(DiplomacyLedger.Standing(self)), ruler.Alive ? ruler.Name : "—", ruler.Alive ? ruler.Age : 0,
                WarSituation.SideCities(self), WarSituation.SideWarriors(self), self.GetMoney(), TreasurySystem.Report(self)?.operating_balance ?? 0, Heart(self),
                AiRulerActs.TaxOf(self))
        };
        if (seat.strategy.Length > 0) own.Add(Say("strategy", seat.strategy_era, seat.strategy));
        Section("self", own);
        Section("others", Targets(self).Select(other => Line(seat, self, other)));
        Section("court", AiRulerCourt.Brief(seat, self).Select(Plain));
        Section("heirs", AiRulerCourt.BriefHeirs(seat, self));
        Section("past", seat.decisions.Skip(Math.Max(0, seat.decisions.Count - 4)).Select(past =>
            Say("past", past.era, past.title, past.deeds.Count == 0 ? Say("none") : string.Join("；", past.deeds.Select(deed =>
                Say("deed", deed.act, deed.target, deed.value).Trim() + (deed.done ? Say("done") : Say("undone", Plain(LM.Get(deed.why)))))))));
        Section("acts", Rules.acts.Where(act => seat.Holds(act.power) && (act.target || AiRulerActs.Why(seat, act, self, null, "") == null)).Select(act =>
        {
            string now = act.target ? "" : AiRulerActs.Standing(act, self);
            return act.id + "：" + act.note + (now.Length > 0 ? Say("now", now) : "");
        }));
        return text.ToString().Trim();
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
