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

    // 男女(以前国情里从不写，AI 不知道自己这位君主是男是女)
    public static string SexOf(PersonView person) => Say(person.Male ? "male" : "female");

    internal static string Plain(string text) => Regex.Replace(text ?? "", "<[^>]*>", "").Replace('\n', ' ').Trim();

    public static int Heart(Kingdom realm) => 100 - Mathf.RoundToInt(PopularGrievance.Index(realm));

    public static string YearText(Kingdom realm)
    {
        Empire empire = realm?.GetEmpire();
        if (VassalCourt.YearText(realm) is { Length: > 0 } served) return Plain(served);
        if (empire != null && empire.HasYearName()) return Plain(empire.GetYearNameWithTime());
        return string.Format(LM.Get("ai_ruler_year"), Date.getCurrentYear());
    }

    // 排法(用户 2026-12-20 选「形势段重排提缓存」「战时简报」)：
    //   · 不常变的在前(国号、君主、方略一句、按整段取的前事)，每回都变的数目、缘由、可行之事在后：前后两回发的开头一样，接口那头的缓存才命中；
    //   · 打着仗先讲战局；失城得城这几样起因的临时加议只讲战事(诸国、城池少列，朝议子嗣等不列，只列和战调兵的事)
    // cause = 缘由那一句，why = 起因(city_lost 等)
    public static string Text(AiRulerSeat seat, Kingdom self, string cause, string why = null)
    {
        var text = new StringBuilder();
        void Section(string key, IEnumerable<string> lines)
        {
            string body = string.Join("\n", lines);
            if (body.Length > 0) text.Append(AiRulerRules.Of(Rules.heads, key)).Append('\n').Append(body).Append("\n\n");
        }
        AiRulerDetail detail = Rules.Detail(seat.detail);
        AiRulerWarRules wartime = Rules.war;
        bool war = AiRulerWar.Footing(self), brief = AiRulerWar.Short(self, why);
        bool Listed(AiRulerAct act) => !brief || wartime.acts.Contains(act.id);
        PersonView ruler = self.RulerPerson();
        var who = new List<string> { Say("self_id", Plain(self.GetKingdomFullName()), Plain(DiplomacyLedger.Standing(self)), ruler.Alive ? ruler.Name : "—", ruler.Alive ? SexOf(ruler) : "—") };
        if (seat.strategy.Length > 0) who.Add(Say("strategy", seat.strategy_era, seat.strategy));
        Section("self", who);
        // 前事按整段取(以前每回往后挪一条，开头回回不同)
        int from = AiRulerRules.PastFrom(seat.made, seat.decisions.Count, brief ? wartime.past : detail.past);
        Section("past", seat.decisions.Skip(from).Select(past =>
            Say("past", past.era, past.title, past.deeds.Count == 0 ? Say("none") : string.Join("；", past.deeds.Select(deed =>
                Say("deed", deed.act, deed.target, deed.value, deed.gain.Length > 0 ? " " + deed.gain : "").Trim() + (deed.done ? Say("done") + (deed.later.Length > 0 ? Say("track", deed.later) : "") : Say("undone", deed.note.Length > 0 ? deed.note : Plain(LM.Get(deed.why)))))))));
        if (!brief)
        {
            Section("heirs", AiRulerCourt.BriefHeirs(seat, self));
            Section("people", AiRulerHands.Brief(seat, self));
            Section("court", AiRulerCourt.Brief(seat, self).Select(Plain));
            foreach ((string key, IEnumerable<string> lines) in AiRulerLife.Sections(seat, self)) Section(key, lines);
        }
        Section("plan", new[] { AiRulerCourse.Brief(seat, self) });
        Section("history", AiRulerWar.History(self));
        if (war) Section("war", AiRulerWar.Brief(seat, self));
        Section("others", Targets(self, brief ? wartime.targets : detail.targets).Select(other => Line(seat, self, other, Listed)));
        // 有一件事要点城才列
        if (Rules.acts.Any(act => act.city && act.power != "move" && seat.Holds(act.power) && Listed(act)))
            Section("cities", new[] { string.Join("；", Cities(self, brief ? wartime.cities : detail.cities)) });
        Section("now", Now(seat, self, ruler));
        Section("cause", new[] { cause, Say("limits", Rules.Most(seat.most), AiRuler.PurseOf(seat, self)) + detail.note });
        // 各事的说明随嘱咐发过了，这里只说眼下办得了哪些；没有别的话要说的并成一行。打着仗和战调兵的在前
        var ready = Rules.acts.Where(act => !act.target && seat.Holds(act.power) && Listed(act) && AiRulerActs.Why(seat, act, self, null, "") == null)
            .OrderByDescending(act => war && wartime.acts.Contains(act.id)).Select(act =>
            {
                string now = AiRulerActs.Standing(act, self);
                return (act.id, more: (now.Length > 0 ? Say("now", now) : "") + (act.power == "name" ? AiRulerNames.Options(act.id, self)
                    : AiRulerHands.Owns(act.id) ? AiRulerHands.Options(seat, act.id, self) : AiRulerWorks.Options(seat, act.id, self)));
            }).ToList();
        Section("acts", new[] { string.Join(LM.Get("list_separator"), ready.Where(act => act.more.Length == 0).Select(act => act.id)) }.Where(line => line.Length > 0)
            .Concat(ready.Where(act => act.more.Length > 0).Select(act => act.id + act.more)));
        return text.ToString().Trim();
    }

    // 每回都变的：年月、城兵钱粮、民心税率、病因、账目、存亡、威权
    private static IEnumerable<string> Now(AiRulerSeat seat, Kingdom self, PersonView ruler)
    {
        yield return Say("self_now", YearText(self), ruler.Alive ? ruler.Age : 0, WarSituation.SideCities(self), WarSituation.SideWarriors(self), self.GetMoney(),
            TreasurySystem.Report(self)?.operating_balance ?? 0, Heart(self), AiRulerActs.TaxOf(self));
        // 病因：民心、国库为什么往下走，好对症下药
        List<(string name, int weight)> ills = Ills(self);
        if (ills.Count > 0) yield return Say("ills", string.Join(LM.Get("list_separator"), ills.Select(ill => Say("ill", ill.name, ill.weight))));
        if (TreasurySystem.Report(self) is { } books) yield return Say("books", books.income, books.expense, TopExpense(self).name, Graft(self));
        if (SurrenderSystem.Peril(self) is { } last)
        {
            (bool _, float lost, bool seized, float ratio) = SurrenderSystem.Plight(last, self);
            Kingdom foe = last.main_attacker == self ? last.main_defender : last.main_attacker;
            yield return Say("peril", Plain(foe.GetKingdomFullName()), foe.id, Mathf.RoundToInt(lost * 100f), seized ? Say("peril_capital") : "", ratio.ToString("0.#", CultureInfo.InvariantCulture),
                string.Join(LM.Get("list_separator"), (Rules.Find("yield")?.values ?? new List<string>()).Where(way => SurrenderSystem.Why(last, self, way) == null).DefaultIfEmpty(Say("none"))));
        }
        if (AiRulerWorks.Origins(self) is { Length: > 0 } origins) yield return origins;
        if (seat.Holds("reform") || seat.Holds("move"))
            yield return Say("authority", RulerDecrees.Authority(self), RulerDecrees.MoveCapitalAuthority, RulerDecrees.JingAuthority, RulerDecrees.ReformAuthority);
    }

    // 民心低因哪几样，最重的在前
    public static List<(string name, int weight)> Ills(Kingdom self)
    {
        List<(string key, int value)> found = self.IsInEmpire() ? HarshRuleSystem.Breakdown(self.GetEmpire()) : HarshRuleSystem.Breakdown(self);
        return found.Where(ill => ill.value > 0).OrderByDescending(ill => ill.value).Take(3).Select(ill => (Plain(LM.Get(ill.key)), ill.value)).ToList();
    }

    public static (string name, long amount) TopExpense(Kingdom self)
    {
        var top = TreasurySystem.Report(self)?.expense_sources?.OrderByDescending(item => item.Value).FirstOrDefault();
        return top is { Key: not null } item && item.Value > 0 ? (Plain(LM.Get("fiscal_source_" + item.Key)), (long)item.Value) : ("—", 0L);
    }

    public static int Graft(Kingdom self) => Mathf.RoundToInt((float)(self.IsEmpire() ? CorruptionSystem.GetRate(self.GetEmpire()) : CorruptionSystem.GetRate(self)) * 100f);

    // 办事那一刻的形势，记进执政记录
    public static string Situation(Kingdom self)
    {
        var lines = new List<string>();
        void Add(string key, params object[] args) => lines.Add(string.Format(LM.Get("ai_ruler_then_" + key), args));
        foreach (War war in self.getWars().Where(war => war?.data != null && !war.hasEnded() && (war.main_attacker == self || war.main_defender == self)).Take(2))
        {
            Kingdom foe = war.main_attacker == self ? war.main_defender : war.main_attacker;
            if (foe?.data != null) Add("war", foe.GetKingdomName(), WarSituation.WarYears(war).ToString("0.#", CultureInfo.InvariantCulture));
        }
        List<(string name, int weight)> ills = Ills(self);
        Add("heart", Heart(self), ills.Count == 0 ? "—" : string.Join(LM.Get("list_separator"), ills.Select(ill => ill.name)));
        if (TreasurySystem.Report(self) is { } books) Add(books.operating_balance < 0L ? "poor" : "rich", self.GetMoney(), Math.Abs(books.operating_balance));
        Add("rule", AiRulerActs.TaxOf(self), Graft(self));
        if (Targets(self, 4).OrderByDescending(WarSituation.Power).FirstOrDefault() is { } near)
            Add("near", near.GetKingdomName(), (WarSituation.Power(near) / Math.Max(1d, WarSituation.Power(self))).ToString("0.#", CultureInfo.InvariantCulture));
        return Plain(string.Join(LM.Get("ai_ruler_then_comma"), lines));
    }

    private static bool Border(Kingdom self, City city) => city.neighbours_cities?.Any(near => near?.kingdom != null && near.kingdom != self && !near.kingdom.IsInSameEmpire(self)) == true;

    // 可点的城：都城在前，再看饥荒、人口
    public static List<City> Listed(Kingdom self, int most) => (self.cities ?? new List<City>()).Where(city => city?.data != null && !city.isRekt())
        .Select(city => (city, famine: FamineUnrestSystem.InFamine(city), people: CityPopulationSystem.GetTotal(city)))
        .OrderByDescending(item => item.city == self.capital).ThenByDescending(item => item.famine).ThenByDescending(item => item.people).Take(most).Select(item => item.city).ToList();

    private static IEnumerable<string> Cities(Kingdom self, int most)
    {
        return Listed(self, most).Select(city => (city, border: Border(self, city), famine: FamineUnrestSystem.InFamine(city), people: CityPopulationSystem.GetTotal(city)))
            .Select(item => Say("city", Plain(item.city.GetCityName()), "C" + item.city.data.id, Say("city_people", item.people),
                (item.city == self.capital ? Say("city_capital") : "") + (item.border ? Say("city_border") : "") + (item.famine ? Say("city_famine") : "")));
    }

    // 远近与方位：接壤、隔海、隔无人区、不接壤但够得着、够不着；方位按两国都城(以前国情里没有，AI 不知谁挨着谁，隔着几国也要收附庸)
    public static string Where(Kingdom self, Kingdom other)
    {
        var ours = new List<Kingdom> { self };
        string how = self.IsNeighbourWith(other) ? "near_border"
            : StraitReach.Across(self, other) || StraitReach.Across(other, self) ? "near_sea"
            : WarReach.TouchingFrom(ours, other) ? "near_wild"
            : WarReach.Reachable(self, other) ? "near_reach" : "near_far";
        return Say(how) + Bearing(self.capital?.getTile(), other.capital?.getTile());
    }

    // 对方都城在本国都城的哪一面(地图上方为北)
    private static string Bearing(WorldTile from, WorldTile to)
    {
        if (from == null || to == null) return "";
        int dx = to.x - from.x, dy = to.y - from.y;
        if (Math.Abs(dx) + Math.Abs(dy) < 8) return "";
        string ns = Math.Abs(dy) * 2 < Math.Abs(dx) ? "" : dy > 0 ? "n" : "s", ew = Math.Abs(dx) * 2 < Math.Abs(dy) ? "" : dx > 0 ? "e" : "w";
        return Say("bearing", Say("dir_" + ns + ew));
    }

    // 说得上话的国：在打的、接壤的、结盟的；四面无邻时取最强的几国
    public static List<Kingdom> Targets(Kingdom self, int most = 0)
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
        return found.Where(Fits).OrderByDescending(foes.Contains).ThenByDescending(WarSituation.Power).Take(most > 0 ? most : Rules.max_targets).ToList();
    }

    private static string Line(AiRulerSeat seat, Kingdom self, Kingdom other, Func<AiRulerAct, bool> listed)
    {
        double own = Math.Max(1d, WarSituation.Power(self));
        War war = AiRulerActs.WarBetween(self, other);
        string ties = string.Join(LM.Get("list_separator"), DiplomacyLedger.Ties(self, other).Take(4).Select(tie => Plain(tie.text))),
            can = string.Join(LM.Get("list_separator"), Rules.acts.Where(act => act.target && listed(act) && AiRulerActs.Why(seat, act, self, other, "") == null).Select(act => act.id));
        return Say("other", Plain(other.GetKingdomFullName()), "K" + other.id, Plain(DiplomacyLedger.Standing(other)), WarSituation.SideCities(other),
                   WarSituation.SideWarriors(other), (WarSituation.Power(other) / own).ToString("0.0", CultureInfo.InvariantCulture), DiplomacyLedger.Opinion(other, self),
                   ties.Length == 0 ? Say("none") : ties, can.Length == 0 ? Say("none") : can, Where(self, other)) +
               (war == null ? "" : Say("war", WarSituation.WarYears(war).ToString("0.#", CultureInfo.InvariantCulture)));
    }
}
#endif
