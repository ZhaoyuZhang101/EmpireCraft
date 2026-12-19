#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主纵横捭阖(用户 2026-12-20 选「纵横捭阖」)：
//   sow     离间：两国之间散布流言，好感大跌(AiRulerBook.RiftOpinion 渐淡)，同盟的或至解盟；
//   incite  煽动：资助敌国最不安定之城的豪强，那城安定大跌，本就不稳的当即起事(ReligiousTension.StartRevolt)；或被看破，两国交恶；
//   back    资助：给正在打仗的国送钱，多半是叛军、流亡之君、被强敌压着的弱国；
//   league  合纵：约交好的诸国加入本国正在打的仗(各自照开战的规矩核过)；
//   mediate 调停：撮合别国的仗议和(照议和台，双方都肯才成)，君主得名望、两国念好。
// 数目都在 AiRuler.json 的 reach
public static class AiRulerStatecraft
{
    private const double Year = 60d;
    private static readonly HashSet<string> Ids = new() { "sow", "incite", "back", "league", "mediate" };
    private static AiRulerReachRules Set => AiRulerBook.Rules.reach;
    private static double Now => World.world.getCurWorldTime();

    public static bool Owns(string id) => Ids.Contains(id);

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static int Cities(Kingdom kingdom) => Math.Max(1, kingdom.cities?.Count ?? 1);

    private static string Lately(AiRulerSeat seat, string key, int years) => AiRulerWorks.Lately(seat, key, years) ? "ai_ruler_why_lately" : null;

    private static void Rift(AiRulerSeat seat, Kingdom a, Kingdom b, int amount, int years, string kind) =>
        seat.rifts.Add(new AiRulerRift { a = a.id, b = b.id, at = Now, until = Now + Math.Max(1, years) * Year, amount = amount, kind = kind });

    // ───────── 离间 ─────────
    // 另一国：点名的，或与它最亲的邻国、盟友
    public static Kingdom Partner(Kingdom self, Kingdom target, string value)
    {
        long id = AiRulerRules.Number(value);
        if (id >= 0L)
        {
            Kingdom named = World.world.kingdoms.get(id);
            return Alive(named) && named != self && named != target ? named : null;
        }
        IEnumerable<Kingdom> near = DiplomacyLedger.NeighboursOf(target);
        if (target.hasAlliance()) near = near.Concat(target.getAlliance().kingdoms_list);
        return near.Where(other => Alive(other) && other != self && other != target && !other.IsInSameEmpire(target)).Distinct()
            .OrderByDescending(other => DiplomacyLedger.Opinion(target, other)).FirstOrDefault();
    }

    private static int SowCost(Kingdom a, Kingdom b) => Set.sow_per_city * (Cities(a) + Cities(b));

    private static string PairKey(Kingdom a, Kingdom b) => "sow:" + Math.Min(a.id, b.id) + ":" + Math.Max(a.id, b.id);

    // ───────── 煽动 ─────────
    // 最不安定的城：不是都城，挨着本国的在前
    public static City Weakest(Kingdom self, Kingdom target) =>
        (target.cities ?? new List<City>()).Where(city => city?.data != null && !city.isRekt() && city != target.capital)
        .OrderByDescending(city => city.neighbours_cities?.Any(near => near?.kingdom == self) == true).ThenBy(CityStabilitySystem.Effective).FirstOrDefault();

    // ───────── 资助 ─────────
    private static int BackAmount(Kingdom self)
    {
        int amount = Math.Max(Set.back_least, (int)(self.GetMoney() * Set.back_share));
        if (AiRulerActs.Purse is { } left) amount = (int)Math.Min(amount, left);
        return Math.Min(amount, self.GetMoney());
    }

    // ───────── 合纵 ─────────
    public static War WarWith(Kingdom self, Kingdom target) => self.getWars().FirstOrDefault(war => war?.data != null && !war.hasEnded() &&
        (war.isAttacker(self) && war.isDefender(target) || war.isDefender(self) && war.isAttacker(target)));

    // 肯来的：交好、够得着、没在忙别的仗、照开战的规矩打得了它
    private static IEnumerable<Kingdom> Joiners(AiRulerSeat seat, Kingdom self, Kingdom target, War war)
    {
        int least = Set.league_opinion + AiRulerBook.Rules.Freedom(seat.freedom).opinion;
        bool attacking = war.isAttacker(self);
        var seen = new HashSet<Kingdom>();
        IEnumerable<Kingdom> pool = DiplomacyLedger.NeighboursOf(target).Concat(DiplomacyLedger.NeighboursOf(self));
        if (self.hasAlliance()) pool = pool.Concat(self.getAlliance().kingdoms_list);
        foreach (Kingdom other in pool)
        {
            if (!Alive(other) || other == self || other == target || !seen.Add(other) || war.hasKingdom(other)) continue;
            if (DiplomacyLedger.Opinion(other, self) < least || other.isInWarWith(self)) continue;
            if (WorldOrderSystem.MutuallyDeterred(other, target) || EmpirePeacePatch.HasLeft(other, war, joiningAttackers: attacking)) continue;
            if (WarSituation.TooBusyForWar(other) || CorpsSystem.CannotFundWar(other)) continue;
            if (!WarGate.CanDeclare(other, target) || !WarReach.Reachable(other, target)) continue;
            yield return other;
        }
    }

    // ───────── 调停 ─────────
    public static War Mediable(Kingdom self, Kingdom target) => target.getWars().FirstOrDefault(war => war?.data != null && !war.hasEnded() &&
        (war.main_attacker == target || war.main_defender == target) && !war.hasKingdom(self) && PeaceTable.Usable(war) && WarPeaceRules.MayNegotiate(war));

    // ───────── 办不成的缘由 ─────────
    public static string Why(AiRulerSeat seat, AiRulerAct act, Kingdom self, Kingdom target, string value)
    {
        switch (act.id)
        {
            case "sow":
                Kingdom other = Partner(self, target, value);
                if (other == null) return "ai_ruler_why_no_pair";
                return Lately(seat, PairKey(target, other), Set.sow_gap_years) ?? AiRulerActs.Short(self, SowCost(target, other));
            case "incite":
                if (Weakest(self, target) == null) return "ai_ruler_why_city";
                return Lately(seat, "incite:" + target.id, Set.incite_gap_years) ?? AiRulerActs.Short(self, Set.incite_per_city * Cities(target));
            case "back":
                if (self.isInWarWith(target)) return "diplomacy_reason_at_war";
                if (!target.hasEnemies()) return "ai_ruler_why_peaceful";
                if (Lately(seat, "back:" + target.id, Set.back_gap_years) is { } soon) return soon;
                return BackAmount(self) < Set.back_least ? AiRulerActs.Short(self, Set.back_least) ?? "ai_ruler_why_purse" : null;
            case "league":
                War war = WarWith(self, target);
                if (war == null) return "diplomacy_reason_not_at_war";
                return Joiners(seat, self, target, war).Any() ? null : "ai_ruler_why_no_league";
            case "mediate":
                if (Mediable(self, target) == null) return "ai_ruler_why_no_mediate";
                return Lately(seat, "mediate:" + target.id, Set.mediate_gap_years);
        }
        return "diplomacy_reason_invalid";
    }

    // ───────── 去办 ─────────
    public static string Run(AiRulerSeat seat, AiRulerAct act, Kingdom self, Kingdom target, AiRulerDeed deed)
    {
        switch (act.id)
        {
            case "sow":
            {
                Kingdom other = Partner(self, target, deed.value);
                self.SubMoney(SowCost(target, other), TreasuryCategory.Diplomacy);
                Rift(seat, target, other, -Set.sow_opinion, Set.sow_years, "sow");
                seat.last[PairKey(target, other)] = Now;
                deed.to = other.GetKingdomName();
                if (target.hasAlliance() && target.getAlliance() == other.getAlliance() && UnityEngine.Random.value < Set.sow_break &&
                    DiplomacyActions.Do(AiRulerActs.Diplomacy("leave_alliance"), target, other, WarGoal.None) == null)
                    deed.gain = string.Format(LM.Get("ai_ruler_gain_sow_break"), target.GetKingdomName(), other.GetKingdomName());
                return null;
            }
            case "incite":
            {
                City city = Weakest(self, target);
                self.SubMoney(Set.incite_per_city * Cities(target), TreasuryCategory.Diplomacy);
                seat.last["incite:" + target.id] = Now;
                if (CityStabilitySystem.State(city) is { } state) state.stability = Mathf.Clamp(state.stability - Set.incite_drop, 0f, 100f);
                string name = city.GetCityName();
                deed.to = name;
                deed.city = city.data.id;
                var gains = new List<string>();
                if (ReligiousTension.CanRevolt(city))
                {
                    string history = string.Format(LM.Get("ai_ruler_incite_history"), name, self.GetKingdomName());
                    if (ReligiousTension.StartRevolt(city, "rebellion_reason_incite", history, string.Format(LM.Get("rite_revolt_kingdom_name"), name),
                            string.Format(LM.Get("rite_revolt_war_name"), name), history))
                        gains.Add(string.Format(LM.Get("ai_ruler_gain_incite_rose"), name));
                }
                if (UnityEngine.Random.value < Set.incite_caught)
                {
                    Rift(seat, self, target, -Set.incite_caught_opinion, Set.sow_years, "incite");
                    gains.Add(LM.Get("ai_ruler_gain_incite_caught"));
                }
                deed.gain = string.Join(LM.Get("list_separator"), gains);
                return null;
            }
            case "back":
            {
                int amount = BackAmount(self);
                self.SubMoney(amount, TreasuryCategory.Diplomacy);
                target.AddMoney(amount, TreasuryCategory.Diplomacy);
                seat.last["back:" + target.id] = Now;
                Rift(seat, self, target, Set.back_opinion, Set.sow_years, "back");
                deed.to = amount.ToString();
                return null;
            }
            case "league":
            {
                War war = WarWith(self, target);
                bool attacking = war.isAttacker(self);
                var joined = new List<string>();
                foreach (Kingdom other in Joiners(seat, self, target, war).Take(Set.league_most).ToList())
                {
                    if (attacking) war.joinAttackers(other);
                    else war.joinDefenders(other);
                    if (war.hasKingdom(other)) joined.Add(other.GetKingdomName());
                }
                if (joined.Count == 0) return "ai_ruler_why_no_league";
                deed.to = string.Join(LM.Get("list_separator"), joined);
                return null;
            }
            case "mediate":
            {
                War war = Mediable(self, target);
                Kingdom other = war.main_attacker == target ? war.main_defender : war.main_attacker;
                seat.last["mediate:" + target.id] = Now;
                var deal = new PeaceDeal();
                if (!PeaceTable.MediateDeal(war, deal)) return "ai_ruler_why_refused";
                if (!PeaceTable.SignDeal(war, deal, null)) return "diplomacy_reason_failed";
                PersonView ruler = self.RulerPerson();
                if (ruler.Alive) ruler.AddRenown(Set.mediate_renown);
                Rift(seat, self, target, Set.mediate_opinion, Set.sow_years, "mediate");
                if (Alive(other)) Rift(seat, self, other, Set.mediate_opinion, Set.sow_years, "mediate");
                deed.to = Alive(other) ? other.GetKingdomName() : "";
                return null;
            }
        }
        return "diplomacy_reason_invalid";
    }

    // 过了期的好恶清掉
    public static void Month(AiRulerSeat seat, Kingdom self)
    {
        if (seat.rifts.Count > 0) seat.rifts.RemoveAll(rift => Now >= rift.until);
    }
}
#endif
