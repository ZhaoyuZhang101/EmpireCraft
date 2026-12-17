using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 手机宗教的教廷(哈里发座)、圣战两屏(参考稿 phone-faith.png ⑥⑦)。规矩见 PapacySystem.Affairs；
// 请冕、悔罪、绝罚、骑士团沿用教廷页的谕令(见 TerminalHost.Papacy)
public static partial class TerminalHost
{
    // 本教的圣战正等着本国答话：在集结或开打了，本国没领兵、没加入、没答应
    private static bool AskedToCrusade(Kingdom realm)
    {
        if (!HasSeeTab(realm) || !string.IsNullOrEmpty(FaithAffairs.Peek(realm)?.pledge) || FaithAffairs.Waiting(realm, "pay") > 0) return false;
        (Kingdom leader, Kingdom target, War war) = CrusadeNow(realm.religion);
        return target != null && leader != realm && FaithAffairs.Realm(target) != realm && (war == null || !war.hasKingdom(realm));
    }

    private static (Kingdom leader, Kingdom target, War war) CrusadeNow(Religion religion)
    {
        War war = PapacySystem.ActiveCrusade(religion);
        if (war != null && Standing(war.main_attacker) && Standing(war.main_defender)) return (war.main_attacker, war.main_defender, war);
        (Kingdom leader, Kingdom target) = PapacySystem.CrusadeMuster(religion);
        return (leader, target, null);
    }

    private static string SeeOff(Kingdom realm, string code, string wait = null)
    {
        if (code == null) return null;
        string own = "tfa_off_" + code, text = LM.Get(own);
        return string.IsNullOrEmpty(text) || text == own ? LM.Get("terminal_papal_" + code) : FaithOff(realm, code, wait);
    }

    // ───────── ⑥ 教廷 ─────────
    private static JObject SeeJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        Religion religion = realm.religion;
        if (!HasSeeTab(realm)) return new JObject { ["off"] = LM.Get("tfa_off_nosee") };
        FaithAffairsConfig rules = FaithAffairsRules.Config;
        bool caliphal = ReligionFaith.IsCaliphal(religion);
        Kingdom see = PapacySystem.Papacy(religion);
        Empire empire = FaithAffairs.OwnEmpire(realm);
        bool own = see != null && FaithAffairs.Realm(see) == realm;
        PersonView pope = PapacySystem.PopePerson(religion);
        string bar = FaithBar(seat);
        int opinion = see == null || own ? 0 : DiplomacyLedger.Opinion(see, realm);
        string mood = see == null ? "gone" : own ? "own" : empire != null && PapacySystem.IsExcommunicated(empire) ? "ban" : opinion < 0 ? "cold" : "warm";
        JObject who = see == null ? HeadJson(realm, religion) : PersonOf(pope, see, FaithWords("see_title", religion), caliphal ? "king" : "pope", "pope");
        // 教廷落在世俗国里的，教宗仍照教宗穿戴
        if (!caliphal && see != null) who["look"] = LookText(true, pope.Exists ? Math.Max(16, pope.Age) : 62, "pope", see);
        var json = new JObject
        {
            ["who"] = who, ["say"] = FaithWords("say_see_" + mood, religion), ["mood"] = LM.Get("tfa_mood_see_" + mood),
            ["own"] = own, ["gone"] = see == null, ["op"] = opinion, ["seat"] = PapacySystem.SeeCity(religion)?.GetCityName() ?? "",
            ["authority"] = Mathf.RoundToInt(PapacySystem.Authority(religion)), ["crown"] = empire == null ? -1 : Mathf.RoundToInt(empire.Legitimacy)
        };
        var cells = new JArray();
        var acts = new JArray();
        void Cell(string icon, string name, string value, string kind) => cells.Add(new JObject { ["i"] = icon, ["n"] = name, ["v"] = value, ["k"] = kind });
        JObject Act(string id, string icon, string name, string off)
        {
            JObject act = FaithAct(id, icon, name, bar ?? off);
            acts.Add(act);
            return act;
        }
        bool western = empire != null && PapacySystem.Applies(empire);
        if (empire != null && (western || PapacySystem.AppliesCaliphal(empire)) && !own)
        {
            PapalRelationState state = PapacySystem.State(empire);
            bool crowned = PapacySystem.IsCrowned(empire), banned = PapacySystem.IsExcommunicated(empire);
            Cell("crown", banned ? LM.Get("papacy_ban") : FaithWords(crowned ? "cell_crowned" : "cell_uncrowned", religion), banned ? LM.Get(state.excommunication_reason) : "", banned ? "bad" : crowned ? "" : "no");
            int tithe = PapacySystem.TitheDue(empire);
            bool kept = FaithAffairs.WithholdsTithe(realm);
            if (western)
            {
                bool contest = PapacySystem.InContest(empire);
                Cell("token", LM.Get("tfa_cell_invest"), LM.Get(contest ? "tfa_invest_contest" : "tfa_invest_" + PapacySystem.Investiture(empire)), contest ? "in" : "");
            }
            Cell("cash_coins", FaithWords("cell_tithe", religion), kept ? LM.Get("tfa_tithe_kept") : tithe > 0 ? DipF("tfa_tithe_pay", MoneyDisplay.Format(tithe)) : LM.Get("tfa_tithe_free"), kept ? "in" : "");
            if (western && banned)
            {
                JObject act = Act("papal_penance", "crown", LM.Get("tfa_e_penance"), null);
                act["money"] = -Math.Min(Math.Max(0L, (long)realm.GetMoney()), (long)(StateDebtSystem.AnnualStableIncome(realm) * 0.5f));
                act["fx"] = "penance";
            }
            else if (western && !crowned)
            {
                string off = PapacySystem.CrownBlocker(empire) is { } blocked ? string.Format(LM.Get(blocked), empire.GetEmpireFullName())
                    : HolyRomanSystem.Romzug(empire) == HolyRomanSystem.RomzugTravelling ? LM.Get("terminal_papal_travelling") : null;
                Act("papal_crown", "crown", LM.Get("tfa_e_crown"), off)["fx"] = "crown";
            }
            if (western)
            {
                string yield = PapacySystem.SeatYieldBlocker(empire);
                if (yield == null)
                {
                    JObject act = Act("yield", "token", LM.Get("tfa_e_yield"), null);
                    act["op"] = state.investiture_won ? rules.yield_goodwill : rules.yield_goodwill / 2;
                    act["mandate"] = state.investiture_won ? rules.yield_mandate : 0;
                }
                else if (PapacySystem.SeatContestBlocker(empire) is not "crown" and var contest)
                {
                    JObject act = Act("contest", "token", LM.Get("tfa_e_contest"), SeeOff(realm, contest));
                    act["op"] = -rules.seize_goodwill;
                    act["fx"] = "ban";
                }
            }
            if (tithe > 0 || kept)
            {
                JObject act = Act("tithe", "cash_coins", FaithWords(kept ? "e_tithe_pay" : "e_tithe", religion), SeeOff(realm, PapacySystem.SeatTitheBlocker(empire)));
                act["on"] = kept;
                act["money"] = kept ? -tithe : tithe;
                act["yearly"] = true;
                if (!kept) act["fx"] = western ? "ban" : "cold";
            }
        }
        if (!own)
        {
            JObject act = Act("rival", "people", FaithWords("e_rival", religion), SeeOff(realm, PapacySystem.SeatRivalBlocker(realm), "rival"));
            act["odds"] = Mathf.RoundToInt(PapacySystem.SeatRivalOdds(realm) * 100f);
            act["fx"] = "split";
        }
        else if (PapacySystem.PopeOf(realm) is { } asPope)
        {
            // 教廷就在本国：绝罚赦免、创立骑士团照教廷页的谕令
            foreach (Empire target in PapacySystem.SeatBannable(asPope).Take(3))
            {
                bool banned = PapacySystem.IsExcommunicated(target);
                JObject act = Act("papal_ban", "sentencing", DipF(banned ? "tfa_e_pardon" : "tfa_e_ban", TerminalIntel.Strip(target.GetEmpireFullName())), null);
                act["target"] = target.data.id.ToString();
            }
            if (ReligionFaith.FoundsOrders(asPope)) Act("papal_order", "banners", LM.Get("tfa_e_order"), SeeOff(realm, PapacySystem.SeatOrderBlocker(asPope)));
        }
        json["cells"] = cells;
        json["acts"] = acts;
        (Kingdom _, Kingdom foe, War war) = CrusadeNow(religion);
        json["war"] = foe == null ? LM.Get("tfa_war_none") : DipF(war == null ? "tfa_war_muster" : "tfa_war_on", DipName(foe));
        return json;
    }

    // ───────── ⑦ 圣战 ─────────
    private static float CrusadeMen(Kingdom kingdom) => DiplomacyLedger.StrengthOf(kingdom, true).army;

    // 领兵的还是孩子：由替他统军的老将出面
    private static JObject WarFace(PersonView marshal, Kingdom front, string title)
    {
        JObject who = PersonOf(marshal.Exists && marshal.Age < 16 ? default : marshal, front, title, "general", "crusade");
        if ((string)who["name"] == "") who["name"] = PersonView.InventName(CultureService.GetRealmCulture(front), front.id * 17 + Date.getCurrentYear() / 25);
        return who;
    }

    private static JObject CrusadeJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        Religion religion = realm.religion;
        if (!HasSeeTab(realm)) return new JObject { ["off"] = LM.Get("tfa_off_nosee") };
        FaithAffairsConfig rules = FaithAffairsRules.Config;
        (Kingdom leader, Kingdom target, War war) = CrusadeNow(religion);
        string bar = FaithBar(seat);
        int stage = war != null ? 2 : target != null ? 1 : 0, kind = war?.GetOrCreate().crusade_kind ?? 0;
        double now = World.world.getCurWorldTime(), cooldown = religion.GetOrCreate().CrusadeCooldownUntil - now, wait = PapacySystem.CrusadeReadyAt(religion) - now;
        Kingdom caller = PapacySystem.CrusadeCaller(religion);
        // 打完头一年：分封
        int shown = stage == 0 && cooldown > 14d * 60d ? 3 : stage;
        // 还没号召的，先看看该讨伐谁
        if (stage == 0) (target, kind) = PapacySystem.CrusadeAim(religion);
        else if (war == null && PapacySystem.CrusadeAim(religion) is var aim && aim.target == target) kind = aim.kind;
        Kingdom front = leader ?? caller;
        PersonView marshal = front == null ? default : front.RulerPerson();
        var json = new JObject
        {
            ["stages"] = new JArray(Enumerable.Range(0, 4).Select(i => FaithWords("war_" + i, religion))), ["stage"] = shown, ["rest"] = wait > 0d ? Mathf.CeilToInt((float)(wait / 60d)) : 0,
            ["who"] = front == null ? HeadJson(realm, religion) : WarFace(marshal, front, LM.Get(stage == 0 ? "tfa_war_caller" : "tfa_war_leader")),
            ["say"] = FaithWords("say_war_" + (shown == 0 && target == null ? "none" : shown.ToString()), religion), ["mood"] = LM.Get("tfa_mood_war_" + shown)
        };
        string pledge = FaithAffairs.Peek(realm)?.pledge ?? "";
        bool joined = war != null && war.hasKingdom(realm), leading = leader == realm;
        json["mine"] = leading ? "leading" : joined ? "joined" : pledge;
        if (target != null && front != null)
        {
            // 肯来的：开打了的照已经在场的，没开打的照各国几率
            var roll = war != null
                ? war._list_attackers.Where(kingdom => Standing(kingdom) && kingdom != front).Select(kingdom => (kingdom, chance: 1f)).ToList()
                : PapacySystem.CrusadeRoll(religion, front, target).Where(item => item.kingdom != realm).ToList();
            float ours = CrusadeMen(front), theirs = CrusadeMen(target);
            foreach ((Kingdom kingdom, float chance) in roll) ours += CrusadeMen(kingdom) * chance;
            bool mine = front != realm && war == null && pledge.Length > 0;
            if (mine) ours += CrusadeMen(realm);
            if (war != null) theirs = war._list_defenders.Where(Standing).Sum(CrusadeMen);
            City holy = kind == PapacySystem.CrusadeHolyLand ? PapacySystem.CrusadeCity(religion) : null;
            json["target"] = WithFlag(new JObject { ["id"] = target.id.ToString(), ["n"] = DipName(target), ["why"] = holy != null ? DipF("tfa_aim_1", holy.GetCityName()) : LM.Get("tfa_aim_" + kind) }, target);
            json["ours"] = Mathf.RoundToInt(ours);
            json["theirs"] = Mathf.RoundToInt(theirs);
            json["odds"] = Mathf.RoundToInt(Mathf.Clamp(ours / Mathf.Max(1f, ours + theirs), 0.03f, 0.97f) * 100f);
            json["leader"] = DipName(front);
            json["allies"] = new JArray(roll.OrderByDescending(item => item.chance * CrusadeMen(item.kingdom)).Take(8).Select(item => WithFlag(new JObject
            {
                ["n"] = DipName(item.kingdom), ["men"] = Mathf.RoundToInt(CrusadeMen(item.kingdom)), ["v"] = Mathf.RoundToInt(item.chance * 100f)
            }, item.kingdom)));
        }
        if (stage == 0)
        {
            string blocked = PapacySystem.SeatCallBlocker(realm);
            json["call"] = new JObject
            {
                ["off"] = bar ?? SeeOff(realm, blocked, "call"), ["money"] = caller == null ? 0 : -PapacySystem.CallCost(realm), ["odds"] = Mathf.RoundToInt(PapacySystem.CallOdds(realm) * 100f),
                ["n"] = FaithWords(caller != null && FaithAffairs.Realm(caller) == realm ? "call_self" : "call_ask", religion)
            };
            return json;
        }
        if (leading || joined) return json;
        JObject Act(string id, string icon, string off)
        {
            JObject act = FaithAct(id, icon, LM.Get("tfa_p_" + id), bar ?? off);
            act["on"] = pledge == id;
            return act;
        }
        string no = FaithAffairs.Realm(target) == realm ? SeeOff(realm, "no_target") : realm.isInWarWith(leader) ? SeeOff(realm, "at_war")
            : realm.GetEmpire() is { } empire && PapacySystem.IsExcommunicated(empire) || PapacySystem.FollowsAntipope(realm) ? SeeOff(realm, "banned") : null;
        JObject lead = Act("lead", "crown", no), general = Act("general", "banners", no);
        JObject pay = Act("pay", "cash_coins", no ?? (FaithAffairs.Waiting(realm, "pay") > 0 ? FaithOff(realm, "wait", "pay") : realm.GetMoney() < PapacySystem.PayCost(realm) ? FaithOff(realm, "poor") : null));
        bool court = FaithAffairs.OwnEmpire(realm) != null;
        lead["mandate"] = court ? rules.lead_mandate : 0;
        lead["fx"] = "away";
        general["mandate"] = court ? rules.general_mandate : 0;
        lead["men"] = general["men"] = Mathf.RoundToInt(CrusadeMen(realm));
        pay["money"] = -PapacySystem.PayCost(realm);
        pay["op"] = rules.pay_goodwill;
        json["acts"] = new JArray(lead, general, pay);
        return json;
    }

    // 教廷、圣战的令
    private static bool SeeDecree(Seat seat, string what, string target, string choice)
    {
        Kingdom realm = seat.Realm;
        if (what is not ("yield" or "contest" or "tithe" or "rival" or "call" or "pledge")) return false;
        Religion religion = realm.religion;
        Empire empire = FaithAffairs.OwnEmpire(realm);
        void Tell(string off, string wait, string done, bool ok = true) => DipNote(seat, off != null ? SeeOff(realm, off, wait) : FaithWords(done, religion), off == null && ok);
        switch (what)
        {
            case "yield":
                Tell(PapacySystem.SeatYield(empire), null, "r_yield");
                break;
            case "contest":
                Tell(PapacySystem.SeatContest(empire), null, "r_contest");
                break;
            case "tithe":
                bool kept = FaithAffairs.WithholdsTithe(realm);
                Tell(PapacySystem.SeatTithe(empire), null, kept ? "r_tithe_pay" : "r_tithe");
                break;
            case "rival":
            {
                (string off, bool won) = PapacySystem.SeatRival(realm);
                Tell(off, "rival", won ? "r_rival_won" : "r_rival_lost", won);
                break;
            }
            case "call":
            {
                (string off, bool won) = PapacySystem.SeatCall(realm);
                Tell(off, "call", won ? "r_call_won" : "r_call_lost", won);
                break;
            }
            default:
                string before = FaithAffairs.Peek(realm)?.pledge ?? "";
                Tell(PapacySystem.SeatPledge(realm, target), target, before == target ? "r_pledge_stop" : "r_pledge_" + target);
                break;
        }
        seat.NextState = 0f;
        return true;
    }
}
