using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 存亡关头：一方丢城过多或失了都城、又远不是对手时，国主自己选——誓死一战、割地求和、称臣、举国归附。
// 请降不受三年战期限制(见 WarPeaceRules)，对方肯不肯照议和台的天平；割地不收就称臣，称臣不收就归附。
// 各国每年掂量一回(见 PeaceTable.Talks)；战争归 AI 管的由它自己定(见 AiRulerActs)。
// 军阀内战、剧本定下的仗各有各的收场，不归这里
public static class SurrenderSystem
{
    private static SurrenderRules Rules => SurrenderRules.Config;

    // 正在请降：最短战期不拦
    internal static bool Yielding { get; private set; }

    private static Kingdom FoeOf(War war, Kingdom self) => war.main_attacker == self ? war.main_defender : war.main_defender == self ? war.main_attacker : null;

    // 这场仗打成什么样：丢了几成的城、都城在不在、敌方国力几倍于己
    public static (bool dire, float lost, bool capital, float ratio) Plight(War war, Kingdom self)
    {
        if (!PeaceTable.Usable(war) || FoeOf(war, self) is not { } foe) return default;
        bool defending = war.main_defender == self;
        (int attackerGain, int defenderGain) = WarGoalSystem.Gains(war);
        int theirs = defending ? attackerGain : defenderGain, ours = defending ? defenderGain : attackerGain;
        int before = WarSituation.SideCities(self) + Math.Max(0, WarSituation.CitiesLost(war, self));
        float lost = before <= 0 ? 0f : Math.Min(1f, theirs / (float)before), ratio = (float)(WarSituation.Power(foe) / Math.Max(1d, WarSituation.Power(self)));
        City seat = defending ? World.world.cities.get(war.GetOrCreate().war_goal_capital_id) : null;
        bool capital = seat?.data != null && (seat.kingdom != self && seat.kingdom?.IsInSameEmpire(self) != true || WarObjective.Held(war, seat));
        return (Rules.Dire(lost, capital, ratio, theirs, ours), lost, capital, ratio);
    }

    // 眼下最要命的一场仗；没有为空
    public static War Peril(Kingdom self) => self.getWars().Where(war => war?.data != null && !war.hasEnded() && (war.main_attacker == self || war.main_defender == self) && Plight(war, self).dire)
        .OrderByDescending(war => Plight(war, self).lost).FirstOrDefault();

    // ───────── 各条路走不走得通(本地化键；空 = 走得通) ─────────
    public static string Why(War war, Kingdom self, string way)
    {
        if (!PeaceTable.Usable(war) || FoeOf(war, self) is not { } foe) return "ai_ruler_why_table";
        if (way == SurrenderRules.Stand) return Standing(self) ? "ai_ruler_why_same" : null;
        if (!Plight(war, self).dire) return "surrender_why_firm";
        if (way == SurrenderRules.Cede) return Barred(war, self, way);
        // 帝国的成员、同一天子治下的，去留不由自己
        if (self.GetEmpire() is { } court && !court.isRekt() && court.CoreKingdom != self || self.IsInSameEmpire(foe)) return "surrender_why_member";
        if (way == SurrenderRules.Submit) return PeaceTable.Unavailable(war, Vassal(war, self)) ?? Barred(war, self, way);
        // 种姓文明里合到头的，收不下整国(见 CasteSystem.Sated)
        if (CasteSystem.Sated(foe, self)) return "surrender_why_caste";
        return WesternRealm.MayTakeRealm(foe, self) ? null : "surrender_why_realm";
    }

    private static PeaceTerm Vassal(War war, Kingdom self) => new() { kind = PeaceTermKind.Vassal, by_attacker = war.main_attacker == self };

    private static string Barred(War war, Kingdom self, string way)
    {
        PeaceDeal deal = Deal(war, self, way);
        return deal.terms.Count == 0 ? "surrender_why_land" : Takes(war, self, way, deal, PeaceTable.Basis(war)) ? null : "ai_ruler_why_refused";
    }

    // 对方肯不肯收
    private static bool Takes(War war, Kingdom self, string way, PeaceDeal deal, PeaceBasis basis)
    {
        (PeaceOpinion attacker, PeaceOpinion defender) = PeaceTable.Evaluate(war, deal, basis);
        PeaceOpinion winner = war.main_attacker == self ? defender : attacker;
        return Rules.Takes(way, winner.Total, winner.gain, war.main_attacker == self ? basis.attackerRealm : basis.defenderRealm);
    }

    // 割已经落到敌手的城，另赔一笔；称臣的连城带名分一起交。对方嫌少就加赔、再让靠近的城，到它肯收或让到头为止
    private static PeaceDeal Deal(War war, Kingdom self, string way)
    {
        var deal = new PeaceDeal();
        bool attacking = war.main_attacker == self;
        if (way == SurrenderRules.Submit) deal.terms.Add(Vassal(war, self));
        foreach ((City city, Kingdom _) in WarGoalSystem.HeldCities(war, attacking ? war._list_attackers : war._list_defenders, attacking ? war._list_defenders : war._list_attackers))
            if (city.kingdom == self && city != self.capital) deal.terms.Add(new PeaceTerm { kind = PeaceTermKind.City, by_attacker = attacking, city_id = city.data.id });
        var pay = new PeaceTerm { kind = PeaceTermKind.Indemnity, by_attacker = attacking, tier = PeaceTermRules.StandardIndemnity };
        if (PeaceTable.Unavailable(war, pay) != null) pay = null;
        if (way == SurrenderRules.Cede && pay != null) deal.terms.Add(pay);
        PeaceBasis basis = PeaceTable.Basis(war);
        if (Takes(war, self, way, deal, basis)) return deal;
        if (pay != null)
        {
            deal.terms.Remove(pay);
            deal.terms.Add(new PeaceTerm { kind = PeaceTermKind.Indemnity, by_attacker = attacking, tier = PeaceTermRules.IndemnityTiers.Length - 1 });
        }
        int most = Math.Max(1, (int)(self.cities.Count * Rules.cede_most));
        foreach ((PeaceTerm term, string reason) in PeaceTable.Options(war, attacking, true))
        {
            if (most <= 0 || Takes(war, self, way, deal, basis)) break;
            if (term.kind != PeaceTermKind.City || reason != null || term.city_id == (self.capital?.data?.id ?? -1L) || deal.terms.Exists(had => had.Key == term.Key)) continue;
            deal.terms.Add(term);
            most--;
        }
        return deal;
    }

    // 照这条路请降；谈成了返回空，terms 是条款
    public static string Offer(War war, Kingdom self, string way, out string terms)
    {
        terms = "";
        string why = Why(war, self, way);
        if (why != null) return why;
        Kingdom foe = FoeOf(war, self);
        string name = self.GetKingdomFullName(), lord = foe.GetKingdomFullName();
        Yielding = true;
        try
        {
            if (way == SurrenderRules.Yield)
            {
                if (!PeaceTable.SignDeal(war, new PeaceDeal(), null)) return "diplomacy_reason_failed";
                bool joined = self.IsEmpire() ? CityPatch.SurrenderEmpire(self.GetEmpire(), foe) : SubjectRules.Incorporate(foe, self);
                if (!joined) return "diplomacy_reason_failed";
            }
            else
            {
                PeaceDeal deal = Deal(war, self, way);
                terms = PeaceTable.Summary(war, deal);
                // 肯不肯收上面已按认输算过，不再照寻常议和掂量一遍
                if (!PeaceTable.SignDeal(war, deal, null)) return "ai_ruler_why_refused";
            }
        }
        finally
        {
            Yielding = false;
        }
        Tell(foe, string.Format(LM.Get("surrender_log_" + way), name, lord));
        LogService.LogInfo($"[EmpireCraft][请降] {name} → {lord}：{way} {terms}");
        return null;
    }

    private static void Tell(Kingdom realm, string text) => EventRecorder.Record(realm, text);

    // ───────── 死战 ─────────
    // 誓死一战的几年里不请降，迫降也不从
    public static bool Standing(Kingdom self) => self?.data != null && self.getWars().Any(war => war?.data != null && !war.hasEnded() &&
        war.GetOrCreate().last_stand is { } sworn && sworn.TryGetValue(self.id, out double until) && World.world.getCurWorldTime() < until);

    // 城中丁壮登城、各军归营整补；返回动员了几座城
    public static int MakeStand(War war, Kingdom self)
    {
        (war.GetOrCreate().last_stand ??= new Dictionary<long, double>())[self.id] = World.world.getCurWorldTime() + Rules.stand_years * 60d;
        int raised = 0;
        if (CorpsSystem.Enabled)
        {
            foreach (City city in self.cities.Where(city => city?.data != null && !city.isRekt() && !WarObjective.Held(war, city)).OrderByDescending(city => city == self.capital)
                         .ThenByDescending(city => CityPopulationSystem.GetTotal(city)).Take(Rules.stand_cities).ToList())
                if (CorpsSystem.RaiseMilitia(city, 1, Rules.stand_levy) > 0) raised++;
            foreach (EmpireCraft.Scripts.Data.CorpsData corps in CorpsSystem.Of(self)) corps.org = 100f;
        }
        Tell(self, string.Format(LM.Get("surrender_log_stand"), self.GetKingdomFullName(), FoeOf(war, self).GetKingdomFullName()));
        return raised;
    }

    // ───────── 求援 ─────────
    // 交好的国肯来助守的；请来了返回真
    public static string AidWhy(Kingdom self, Kingdom friend)
    {
        War war = self.getWars().FirstOrDefault(item => item?.data != null && !item.hasEnded() && item.main_defender == self && item.main_attacker?.data != null && !item.main_attacker.isRekt());
        if (war == null) return "surrender_why_defend";
        Kingdom foe = war.main_attacker;
        if (friend == foe || war._list_attackers.Contains(friend) || war._list_defenders.Contains(friend)) return "surrender_why_joined";
        if (WarSituation.TooBusyForWar(friend) || CorpsSystem.CannotFundWar(friend)) return "surrender_why_spent";
        return WarGate.CanDeclare(friend, foe) && WarReach.Reachable(friend, foe) ? null : "surrender_why_far";
    }

    public static bool CallAid(Kingdom self, Kingdom friend)
    {
        if (AidWhy(self, friend) != null || WorldOrderSystem.JoinDefence(friend, self) is not { } foe) return false;
        Tell(self, string.Format(LM.Get("surrender_log_aid"), friend.GetKingdomFullName(), self.GetKingdomFullName(), foe.GetKingdomFullName()));
        return true;
    }

    // ───────── 各国自己掂量 ─────────
    // 每场仗每年一回；了结了返回真
    public static bool Yearly(War war)
    {
        if (!PeaceTable.Usable(war) || war.GetOrCreate().scripted_war || WarlordEraSystem.IsCivilWar(war)) return false;
        return Consider(war, war.main_defender) || Consider(war, war.main_attacker);
    }

    private static bool Consider(War war, Kingdom self)
    {
        try
        {
            if (Standing(self) || AiRulerBook.HoldsSurrender(war, self)) return false;
            (bool dire, float lost, bool capital, float ratio) = Plight(war, self);
            if (!dire) return false;
            Kingdom foe = FoeOf(war, self);
            // 统一天下的仗打到底：丢了大半才降，降就是归附
            bool final = war.isTotalWar() || RulerTraitSystem.IsFounderUnificationWar(war) || UnificationSystem.IsUnificationWar(war);
            if (final && lost < Rules.deep_share) return false;
            PersonView ruler = self.RulerPerson();
            RulerQualitySystem.Grade grade = RulerQualitySystem.Of(ruler);
            float will = Rules.Will(lost, capital, ratio, self.IsEmpire() ? Math.Max(0, Math.Min(100, self.GetEmpire().Mandate)) / 100f : 0.5f,
                CultureService.GetRealmCulture(self) != CultureService.GetRealmCulture(foe), grade is RulerQualitySystem.Grade.Wise or RulerQualitySystem.Grade.Tyrant,
                grade is RulerQualitySystem.Grade.Weak or RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute, RulerQualitySystem.IsMinor(ruler));
            string way = Rules.Choose(will, UnityEngine.Random.value, lost);
            if (way.Length == 0) return false;
            LogService.LogInfo($"[EmpireCraft][存亡] {self.GetKingdomName()} 对 {foe.GetKingdomName()}：失城 {lost:P0}{(capital ? "、失都" : "")}，敌强 {ratio:0.#} 倍，意在 {way}");
            if (way == SurrenderRules.Stand)
            {
                MakeStand(war, self);
                return false;
            }
            foreach (string next in SurrenderRules.From(final ? SurrenderRules.Yield : way))
            {
                string why = Offer(war, self, next, out _);
                if (why == null) return true;
                LogService.LogInfo($"[EmpireCraft][存亡] {self.GetKingdomName()} {next} 没成：{why}");
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][请降] {self?.GetKingdomName()} 出错: {exception}");
        }
        return false;
    }
}
