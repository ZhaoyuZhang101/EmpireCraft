#if !EC_SERVER
using System;
using System.Globalization;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主能办的事：每件先照游戏现有规则核过(Why，空 = 办得成)，再走现成的入口去办(Do)。
// 法则、停战年限、够不够得着、对方肯不肯，跟别国一样受约束，没有特权。朝议、立嗣见 AiRulerCourt
public static class AiRulerActs
{
    private const double Year = 60d;

    private static AiRulerRules Rules => AiRulerBook.Rules;
    private static Empire Own(Kingdom self) => self.IsEmpire() ? self.GetEmpire() : null;

    public static int TaxOf(Kingdom self) => (int)Math.Round(KingdomTax.BaseRate(self) * 100f);

    // 管得着自己的税率：独立之国，或帝国的中央
    private static bool TaxOwner(Kingdom self) => KingdomTax.Realm(self) == null || KingdomTax.Realm(self).CoreKingdom == self;

    public static War WarBetween(Kingdom self, Kingdom other)
    {
        foreach (War war in self.getWars())
            if (war?.data != null && !war.hasEnded() &&
                (war.main_attacker == self && war.main_defender == other || war.main_attacker == other && war.main_defender == self)) return war;
        return null;
    }

    internal static DiplomacyActions.Action Diplomacy(string id)
    {
        foreach (DiplomacyActions.Group group in DiplomacyActions.Groups)
            foreach (DiplomacyActions.Action action in group.actions)
                if (action.key == "diplomacy_act_" + id) return action;
        return null;
    }

    // 这一回还能花多少；空 = 不限(不在办事的时候)
    internal static long? Purse;

    // 花得起：国库里有，且没超出这一回的限额
    internal static string Short(Kingdom self, long cost) =>
        self.GetMoney() < cost ? "statecraft_reason_no_money" : Purse is { } left && left < cost ? "ai_ruler_why_purse" : null;

    // 练兵、赈济、营建、改制、迁都，与决议、科技、任免(见 AiRulerWorks)
    private static bool IsWork(AiRulerAct act) =>
        act.power is "drill" or "relief" or "build" or "reform" or "move" || act.id is "cleanse" or "scheme" or "research" or "appoint" or "dismiss" or "chief";

    private static int GiftCost(Kingdom target) => Rules.gift_per_city * Math.Max(1, target.cities?.Count ?? 1);

    // 办不成的缘由(本地化键)；value 为空时只看这件事眼下能不能办
    public static string Why(AiRulerSeat seat, AiRulerAct act, Kingdom self, Kingdom target, string value, long person = -1L)
    {
        if (!seat.Holds(act.power)) return "ai_ruler_why_power";
        if (act.target && (target?.data == null || target.isRekt() || target == self)) return "diplomacy_reason_invalid";
        if (act.city && person >= 0L && AiRulerWorks.CityOf(self, person) == null) return "ai_ruler_why_city";
        AiRulerFreedom free = Rules.Freedom(seat.freedom);
        if (act.opinion is { } least && DiplomacyLedger.Opinion(target, self) < least + free.opinion) return "ai_ruler_why_cold";
        // 打着仗：不花在兵上的先停、不减税、没用的不办(见 AiRulerWar)
        if (AiRulerWar.Guard(act, self, value) is { } wartime) return wartime;
        switch (act.id)
        {
            case "declare":
                if (DiplomacyLaws.WarBlocked) return "ai_ruler_why_law";
                string reason = DiplomacyActions.Check(Diplomacy("declare"), self, target) ?? DiplomacyActions.Warn(Diplomacy("declare"), self, target);
                if (reason != null) return reason;
                if (WarSituation.TooBusyForWar(self)) return "ai_ruler_why_busy";
                return AiRulerBook.Freely(() => WarGate.CanDeclare(self, target)) ? null : "diplomacy_reason_forbidden";
            case "peace":
                War war = WarBetween(self, target);
                if (war == null) return "diplomacy_reason_not_at_war";
                if (!PeaceTable.Usable(war)) return "ai_ruler_why_table";
                if (!WarPeaceRules.MayNegotiate(war)) return "ai_ruler_why_soon";
                // 刚被拒过的不再去求，等局势变了(又丢了城)或过了一阵
                return AiRulerWar.PeaceWhy(seat, self, target);
            case "ally": return DiplomacyLaws.AllianceBlocked ? "ai_ruler_why_law" : DiplomacyActions.Check(Diplomacy(act.id), self, target);
            case "stand":
                return SurrenderSystem.Peril(self) is { } last ? SurrenderSystem.Why(last, self, SurrenderRules.Stand) : "surrender_why_firm";
            case "yield":
                if (WarBetween(self, target) is not { } lost) return "diplomacy_reason_not_at_war";
                if (!string.IsNullOrEmpty(value)) return SurrenderSystem.Why(lost, self, value);
                return act.values.Select(way => SurrenderSystem.Why(lost, self, way)).OrderBy(barred => barred != null).First();
            case "aid": return SurrenderSystem.AidWhy(self, target);
            case "leave_alliance": return self.hasAlliance() ? null : "diplomacy_reason_no_alliance";
            case "marry": return DiplomacyLaws.MarriageBlocked ? "ai_ruler_why_law" : DiplomacyActions.Check(Diplomacy(act.id), self, target);
            case "pact": return DiplomacyLaws.PactBlocked ? "ai_ruler_why_law" : DiplomacyActions.Check(Diplomacy(act.id), self, target);
            case "access_long":
            case "access_short":
                return MilitaryAccessSystem.Find(target, self) != null ? "diplomacy_reason_already" : DiplomacyActions.Check(Diplomacy(act.id), self, target) ?? Afar(act.id, self, target);
            case "gift":
                if (self.isInWarWith(target)) return "diplomacy_reason_at_war";
                if (seat.gifts.TryGetValue(target.id, out double at) && World.world.getCurWorldTime() - at < Rules.gift_gap_years * Year) return "ai_ruler_why_gifted";
                return self.GetMoney() < GiftCost(target) * 2 ? "statecraft_reason_no_money" : Short(self, GiftCost(target));
            case "tribute":
                // 比对方还强的，没有称臣的道理
                return WarSituation.Power(target) <= WarSituation.Power(self) ? "ai_ruler_why_strong" : DiplomacyActions.Check(Diplomacy("tribute"), self, target) ?? Afar(act.id, self, target);
            case "take_tribute":
                if (Own(self) == null) return "diplomacy_reason_not_empire";
                if (WarSituation.Power(self) < WarSituation.Power(target) * Rules.tribute_power * free.power) return "ai_ruler_why_weak";
                return DiplomacyActions.Check(Diplomacy("tribute"), target, self) ?? Afar(act.id, self, target);
            case "vassalize":
                if (WarSituation.Power(self) < WarSituation.Power(target) * Rules.vassal_power * free.power) return "ai_ruler_why_weak";
                return DiplomacyActions.Check(Diplomacy(act.id), self, target) ?? Afar(act.id, self, target);
            case "protect": return DiplomacyActions.Check(Diplomacy(act.id), self, target) ?? Afar(act.id, self, target);
            // 附庸的控制与吞并照封建附庸原有的条件(名望、年限、国力、控制度)
            case "control_vassal":
                if (FeudalVassalService.GetOverlord(target) != self) return "diplomacy_reason_no_vassal";
                return FeudalVassalService.CanIncreaseControl(self, target) ? null : "ai_ruler_why_not_yet";
            case "annex_vassal":
                if (FeudalVassalService.GetOverlord(target) != self) return "diplomacy_reason_no_vassal";
                return FeudalVassalService.CanAnnex(self, target) ? null : "ai_ruler_why_not_yet";
            case "end_tribute":
            case "release_vassal":
            case "union_in":
            case "trade_war":
            case "trade_peace": return DiplomacyActions.Check(Diplomacy(act.id), self, target);
            case "tax":
                if (!TaxOwner(self) || !KingdomTax.Allowed(self)) return "fiscal_tax_locked";
                if (string.IsNullOrEmpty(value)) return null;
                if (!Rate(value, out int wanted)) return "diplomacy_reason_invalid";
                return Rules.TaxTo(TaxOf(self), wanted, free.tax) == TaxOf(self) ? "ai_ruler_why_same" : null;
            case "rule":
            case "affair":
            case "propose": return AiRulerCourt.Why(act.id, self, value);
            case "heir": return AiRulerCourt.HeirWhy(self, person);
            case "summon": return AiRulerAudience.Why(seat, self, person);
        }
        if (act.power == "name") return AiRulerNames.Why(seat, act.id, self, value, person);
        if (AiRulerHands.Owns(act.id)) return AiRulerHands.Why(seat, act.id, self, value, person);
        // 调兵、纵横、不战而取(见 AiRulerReach)
        if (AiRulerReach.Owns(act.id)) return AiRulerReach.Why(seat, act, self, target, value, person);
        if (IsWork(act)) return AiRulerWorks.Why(seat, act.id, self, value, person);
        return PolicyWhy(act.id, self, value);
    }

    // 远近：收附庸、责其朝贡、称臣、保护、借道要够得着对方，照各自原有的规则(神力外交不拦，AI 执政要守)
    //   附庸照和平归附(FeudalVassalService.CanBind：行封建附庸、陆上挨着宗主一系、在控制范围内)；
    //   朝贡要宗主直辖之地挨着(TributaryRelations.InReach)；保护、借道要两边够得着(WarReach.Reachable)
    internal static string Afar(string id, Kingdom self, Kingdom target)
    {
        switch (id)
        {
            case "vassalize":
                if (FeudalVassalService.UsesFeudalVassals(self) && FeudalVassalService.TooFar(self, target)) return "ai_ruler_why_far";
                return FeudalVassalService.CanBind(self, target) ? null : "ai_ruler_why_vassal_rule";
            case "take_tribute": return TributaryRelations.InReach(target, Own(self)) ? null : "ai_ruler_why_far";
            case "tribute": return TributaryRelations.InReach(self, target.GetEmpire()) ? null : "ai_ruler_why_far";
            case "protect":
            case "access_long":
            case "access_short": return WarReach.Reachable(self, target) ? null : "ai_ruler_why_far";
        }
        return null;
    }

    private static bool Rate(string value, out int rate)
    {
        bool read = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double wanted) && wanted is >= 0d and <= 100d;
        rate = read ? (int)Math.Round(wanted) : 0;
        return read;
    }

    private static string PolicyWhy(string id, Kingdom self, string value)
    {
        if (id == "trade")
        {
            Kingdom leader = CommodityMarketSystem.MarketOf(self)?.leader;
            if (leader != null && leader != self) return "ai_ruler_why_market";
            if (string.IsNullOrEmpty(value)) return null;
            if (!Enum.TryParse(value, true, out TradePolicy policy)) return "diplomacy_reason_invalid";
            return CommodityMarketSystem.PolicyOf(self) == policy ? "ai_ruler_why_same" : CommodityMarketSystem.CanSetPolicy(self, policy);
        }
        Empire empire = Own(self);
        ConstitutionalEconomyState state = empire?.data?.constitutional_economy;
        if (state == null || id is not ("migration" or "finance") && !ModernPolicySystem.Industrial(empire)) return "ai_ruler_why_era";
        // 劳动立法、国民教育只能一档档往上
        bool ladder = id is "labour" or "education";
        int now = Now(id, state);
        if (ladder && now >= (id == "labour" ? LabourSystem.MaxLabourLaw : ModernPolicySystem.MaxEducation)) return "ai_ruler_why_same";
        if (string.IsNullOrEmpty(value)) return null;
        if (!int.TryParse(value, out int level)) return "diplomacy_reason_invalid";
        return ladder && level <= now || level == now ? "ai_ruler_why_same" : null;
    }

    private static int Now(string id, ConstitutionalEconomyState state) => id switch
    {
        "migration" => state.migration_policy, "finance" => state.finance_policy, "own" => state.nationalization, "union" => state.union_status,
        "labour" => state.labour_law, _ => state.education_level
    };

    // 税与国策眼下是哪一档，给人看的字；别的事为空
    public static string Standing(AiRulerAct act, Kingdom self)
    {
        if (act.id == "tax") return TaxOf(self) + "%";
        if (act.power != "policy") return "";
        if (act.id == "trade") return CommodityMarketSystem.PolicyName(CommodityMarketSystem.PolicyOf(self));
        return Own(self)?.data?.constitutional_economy is { } state ? Level(act.id, Now(act.id, state)) : "";
    }

    private static string Level(string id, int level) => id switch
    {
        "migration" => ClaimPolicySystem.MigrationPolicyText(level), "finance" => ClaimPolicySystem.FinancePolicyText(level),
        "own" => ModernPolicySystem.NationalizationName(level), "union" => LabourSystem.UnionStatusName(level), _ => level.ToString()
    };

    // 照办，成没成、为什么都记下
    public static AiRulerDeed Do(AiRulerSeat seat, AiRulerOrder order, Kingdom self)
    {
        AiRulerAct act = Rules.Find(order.Act);
        Kingdom target = act.target ? World.world.kingdoms.get(order.Target) : null;
        var deed = new AiRulerDeed
        {
            act = act.id, value = order.Value, target_id = order.Target, reason = order.Why,
            target = target?.data != null ? target.GetKingdomName() : AiRulerHands.Owns(act.id) ? AiRulerHands.Title(act.id, self, order.Value, order.Target)
                : act.city ? AiRulerWorks.CityOf(self, order.Target)?.GetCityName() ?? ""
                : act.id is "heir" or "summon" ? AiRulerCourt.NameOf(order.Target) : act.person ? AiRulerWorks.PersonName(order.Target)
                : IsWork(act) ? AiRulerWorks.Title(act.id, self, order.Value) : AiRulerCourt.About(act.id, self, order.Value)
        };
        long money = self.GetMoney();
        try
        {
            string before = act.target ? "" : Standing(act, self);
            deed.from = before;
            deed.why = Why(seat, act, self, target, order.Value, order.Target) ?? Run(seat, act, self, target, deed) ?? "";
            deed.done = deed.why.Length == 0;
            if (deed.done && before.Length > 0) deed.to = Standing(act, self);
        }
        catch (Exception exception)
        {
            deed.why = "diplomacy_reason_failed";
            deed.done = false;
            LogService.LogWarning($"[EmpireCraft][AI执政] {self.GetKingdomName()} 办 {act.id} 出错: {exception}");
        }
        deed.spent = Math.Max(0L, money - self.GetMoney());
        if (Purse is { } left) Purse = Math.Max(0L, left - deed.spent);
        double now = World.world.getCurWorldTime();
        if (deed.done) seat.last["did:" + act.power] = now;
        else
        {
            deed.note = AiRulerWorks.Note(act.id, deed.why, self, order.Value);
            // 花得起却没办成的，几年内不再列给它，免得年年空跑
            if (act.power is "drill" or "relief" or "build" && deed.why is not ("ai_ruler_why_purse" or "statecraft_reason_no_money" or "ai_ruler_why_lately"))
                seat.last[AiRulerWorks.DudKey(act.id, order.Target)] = now;
        }
        AiRulerTally.Open(deed, self);
        return deed;
    }

    private static string Run(AiRulerSeat seat, AiRulerAct act, Kingdom self, Kingdom target, AiRulerDeed deed)
    {
        switch (act.id)
        {
            case "declare":
                if (!Enum.TryParse(deed.value, out WarGoal goal)) goal = WarGoal.夺城;
                // 集结要几个月，开战那一刻凭这个放行(见 AiRulerBook.Forbids)
                AiRulerBook.Swear(seat, target);
                if (WarMuster.Declare(self, target, EmpireWarType.None, goal, locked: true)) return null;
                seat.sworn = -1L;
                return "diplomacy_reason_failed";
            case "peace":
                War war = WarBetween(self, target);
                var deal = new PeaceDeal();
                // 签了仗就没了：条件先记下
                string terms = PeaceTable.MediateDeal(war, deal) ? PeaceTable.Summary(war, deal) : null;
                if (terms == null || !PeaceTable.SignDeal(war, deal, target))
                {
                    AiRulerWar.Refused(seat, self, target);
                    return "ai_ruler_why_refused";
                }
                AiRulerWar.Made(seat, target);
                deed.to = terms;
                return null;
            case "stand":
                deed.gain = string.Format(LM.Get("ai_ruler_gain_levy"), SurrenderSystem.MakeStand(SurrenderSystem.Peril(self), self));
                return null;
            case "yield":
                string refused = SurrenderSystem.Offer(WarBetween(self, target), self, deed.value, out string given);
                deed.to = given;
                return refused;
            case "aid": return SurrenderSystem.CallAid(self, target) ? null : "diplomacy_reason_failed";
            case "leave_alliance":
                Kingdom ally = self.getAlliance().kingdoms_list.FirstOrDefault(member => member != self && member?.data != null && !member.isRekt());
                return DiplomacyActions.Do(Diplomacy(act.id), self, ally, WarGoal.None);
            case "gift":
                int cost = GiftCost(target);
                self.SubMoney(cost, TreasuryCategory.Diplomacy);
                target.AddMoney(cost, TreasuryCategory.Diplomacy);
                seat.gifts[target.id] = World.world.getCurWorldTime();
                deed.to = cost.ToString();
                return null;
            case "tax":
                int rate = TaxOf(self);
                Rate(deed.value, out int wanted);
                KingdomTax.Step(self, Rules.TaxTo(rate, wanted, Rules.Freedom(seat.freedom).tax) - rate);
                return TaxOf(self) == rate ? "fiscal_tax_locked" : null;
            case "trade": return CommodityMarketSystem.SetPolicy(self, (TradePolicy)Enum.Parse(typeof(TradePolicy), deed.value, true));
            case "rule":
            case "affair":
            case "propose": return AiRulerCourt.Run(act.id, self, deed);
            case "heir": return AiRulerCourt.RunHeir(self, deed);
            case "summon": return AiRulerAudience.Summon(seat, self, deed);
            // 责其朝贡：称臣的是对方
            case "take_tribute": return DiplomacyActions.Do(Diplomacy("tribute"), target, self, WarGoal.None);
            case "control_vassal": return FeudalVassalService.IncreaseControl(self, target) ? null : "diplomacy_reason_failed";
            case "annex_vassal": return FeudalVassalService.Annex(self, target) ? null : "ai_ruler_why_annex_failed";
        }
        if (act.power == "name") return AiRulerNames.Run(seat, act.id, self, deed);
        if (AiRulerHands.Owns(act.id)) return AiRulerHands.Run(seat, act.id, self, deed);
        if (AiRulerReach.Owns(act.id)) return AiRulerReach.Run(seat, act, self, target, deed);
        if (IsWork(act)) return AiRulerWorks.Run(seat, act.id, self, deed);
        return act.power == "policy" ? Policy(act.id, Own(self), int.Parse(deed.value)) : DiplomacyActions.Do(Diplomacy(act.id), self, target, WarGoal.None);
    }

    private static string Policy(string id, Empire empire, int level)
    {
        ConstitutionalEconomyState state = empire.data.constitutional_economy;
        int before = Now(id, state);
        switch (id)
        {
            case "migration": ClaimPolicySystem.SetMigrationPolicy(empire, level); break;
            case "finance": ClaimPolicySystem.SetFinancePolicy(empire, level); break;
            case "own":
                for (int guard = 0; guard < 2 && state.nationalization != level; guard++)
                    ModernPolicySystem.ShiftOwnership(empire, level > state.nationalization ? 1 : -1);
                break;
            case "union": LabourSystem.SetUnionStatus(empire, level); break;
            case "labour":
                for (int guard = 0; guard < 3 && state.labour_law < level; guard++) LabourSystem.RaiseLabourLaw(empire);
                break;
            case "education":
                for (int guard = 0; guard < 3 && state.education_level < level; guard++) ModernPolicySystem.RaiseEducation(empire);
                break;
        }
        return Now(id, state) == before ? "diplomacy_reason_failed" : null;
    }
}
#endif
