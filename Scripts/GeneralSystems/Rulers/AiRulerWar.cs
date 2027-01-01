#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 执政打仗时的规矩(群友 2026-12-20"战期间基本就直接躺地上睡着，因为太喜欢做无用操作了，所以打不过原生 AI"；
// 查 12-17 存档：同一国连求和 7 回都被拒、打着仗照样馈赠营建、税从 25 减到 20、国库见底、城从 33 丢到 9)：
//   · 财政护栏：打着仗时馈赠、营建、赈济、资助、买城这类不花在兵上的先停，国库留够几个月开销才放开；不减税(民心太低的除外)；
//     方略里每月分给营建、赈济、存库的钱都转去养兵(见 AiRulerCourse.Month)；
//   · 求和学乖：被拒了记下，同一国要过一阵、或又丢了城才再求；国情里写明眼下议和能成什么、谈不拢时对方最接近的要价；
//   · 战局一节：每场仗的对手、打了几年、失城几成、兵力之比、议和行情、主攻固守；
//   · 失城得城等临时加议只讲战事(见 AiRulerBrief.Text)。
// 打到存亡关头放手给原生的议和、请降在 AiRulerBook.LetsGo
public static class AiRulerWar
{
    private static AiRulerWarRules Rules => AiRulerBook.Rules.war;

    // 打着仗：是哪场没打完的仗的一方
    public static bool Footing(Kingdom self) => self?.data != null && self.getWars().Any(war => war?.data != null && !war.hasEnded());

    public static List<War> Wars(Kingdom self) =>
        self.getWars().Where(war => war?.data != null && !war.hasEnded()).OrderByDescending(war => war.main_attacker == self || war.main_defender == self).ToList();

    // 对面为首的
    public static Kingdom FoeOf(War war, Kingdom self) =>
        war.main_attacker == self ? war.main_defender : war.main_defender == self ? war.main_attacker : war.isAttacker(self) ? war.main_defender : war.main_attacker;

    // 国库要留多少：近来每月开销 × 几个月
    public static long Reserve(Kingdom self)
    {
        TreasuryReport books = TreasurySystem.Report(self);
        return books == null ? Rules.reserve_least : Rules.Reserve(books.expense, books.months);
    }

    // 打着仗时办不成的缘由；不在打仗、或不归这里管的返回 null
    public static string Guard(AiRulerAct act, Kingdom self, string value)
    {
        if (!Footing(self)) return null;
        int? wanted = int.TryParse((value ?? "").Trim().TrimEnd('%'), out int rate) ? rate : null;
        bool spends = Rules.purse_acts.Contains(act.id);
        return Rules.Blocks(act.id, self.GetMoney(), spends ? Reserve(self) : 0L, AiRulerActs.TaxOf(self), wanted, act.id == "tax" ? AiRulerBrief.Heart(self) : 0);
    }

    // ───────── 求和 ─────────
    // 刚被拒过：过一阵、或又丢了城(局势变了)才再求
    public static string PeaceWhy(AiRulerSeat seat, Kingdom self, Kingdom target) =>
        Rules.Barred(seat.last, target.id, World.world.getCurWorldTime(), HelperFunc.WorldPace.MonthSeconds, WarSituation.SideCities(self)) ? "ai_ruler_why_refused_lately" : null;

    public static void Refused(AiRulerSeat seat, Kingdom self, Kingdom target) =>
        AiRulerWarRules.Refused(seat.last, target.id, World.world.getCurWorldTime(), WarSituation.SideCities(self));

    public static void Made(AiRulerSeat seat, Kingdom target) => AiRulerWarRules.Made(seat.last, target.id);

    // 与这一国议和眼下能成什么：成得了写条件；谈不拢写撮合停下处(对方最接近的要价)
    public static string Terms(War war)
    {
        if (!PeaceTable.Usable(war)) return "";
        if (!WarPeaceRules.MayNegotiate(war)) return AiRulerBrief.Say("war_terms_soon");
        var deal = new PeaceDeal();
        bool ok = PeaceTable.MediateDeal(war, deal);
        string terms = deal.terms.Count == 0 ? AiRulerBrief.Say("none") : AiRulerBrief.Plain(PeaceTable.Summary(war, deal));
        return AiRulerBrief.Say(ok ? "war_terms_ok" : "war_terms_no", terms);
    }

    // ───────── 国情里的战局一节 ─────────
    public static IEnumerable<string> Brief(AiRulerSeat seat, Kingdom self)
    {
        List<War> wars = Wars(self);
        if (wars.Count == 0) yield break;
        foreach (War war in wars.Take(4))
        {
            Kingdom foe = FoeOf(war, self);
            if (foe?.data == null) continue;
            bool main = war.main_attacker == self || war.main_defender == self;
            string refused = PeaceWhy(seat, self, foe) != null ? AiRulerBrief.Say("war_refused") : "";
            // 这场仗里本方城数的增减(-1 是旧档没记)
            int lost = WarSituation.CitiesLost(war, self);
            string cities = lost > 0 ? AiRulerBrief.Say("war_lost", lost) : lost < -1 ? AiRulerBrief.Say("war_gained", -lost) : "";
            yield return AiRulerBrief.Say("war_line", AiRulerBrief.Plain(foe.GetKingdomFullName()), foe.id,
                AiRulerBrief.Say(war.isAttacker(self) ? "war_attacking" : "war_defending"), WarSituation.WarYears(war).ToString("0.#", global::System.Globalization.CultureInfo.InvariantCulture),
                cities, WarSituation.StrengthRatio(self, foe).ToString("0.##", global::System.Globalization.CultureInfo.InvariantCulture),
                main ? Terms(war) + refused : AiRulerBrief.Say("war_joined"));
            foreach (string line in WarAnnals.Dispatches(war, Rules.reports)) yield return AiRulerBrief.Plain(line);
        }
        if (AiRulerArmy.Standing(seat, self) is { Length: > 0 } orders) yield return orders;
        long reserve = Reserve(self);
        yield return AiRulerBrief.Say("war_purse", Rules.reserve_months, reserve, self.GetMoney() >= reserve ? AiRulerBrief.Say("war_purse_ok") : AiRulerBrief.Say("war_purse_low"));
    }

    // 和平时也保留最近的战果。来使只谈两国之间的战争，交战时优先回顾眼下的对手。
    internal static IEnumerable<string> History(Kingdom self, Kingdom envoy = null, bool includeLive = false)
    {
        List<War> wars = envoy == null ? Wars(self) : WarChronicle.Between(self, envoy).ToList();
        var opponents = envoy == null ? wars.Select(w => FoeOf(w, self)).Where(k => k?.data != null).Select(k => k.id).ToList()
            : new List<long> { envoy.id };
        foreach (string line in WarAnnals.Previous(self.id, opponents.Count == 0 ? null : opponents, double.PositiveInfinity, Rules.previous))
            yield return AiRulerBrief.Plain(line);
        if (includeLive)
            foreach (War war in wars.Take(2))
                foreach (string line in WarAnnals.Dispatches(war, Rules.reports)) yield return AiRulerBrief.Plain(line);
    }

    // 这回只讲战事：打着仗、起因(键)是失城得城这几样
    public static bool Short(Kingdom self, string key) => !string.IsNullOrEmpty(key) && Rules.causes.Contains(key) && Footing(self);
}
#endif
