using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 开盘模式的令：规则许可的当场就办，不看国力与君主的意思。对方也有人领着的(结盟、议和、停战约、称臣、约战)要他答应。
// 办不成的回一个缘由(at_war 正在交战、far 够不着……)，网页照它出字，也照它把按钮变灰
public static partial class TerminalHost
{
    // 停战约：两国 → 到哪个月为止
    private static readonly Dictionary<(long, long), int> OpenTruces = new();

    private static bool InTruce(Kingdom a, Kingdom b) => OpenTruces.TryGetValue(PactKey(a, b), out int until) && MonthNow() < until;

    private static void SetTruce(Kingdom a, Kingdom b, int years)
    {
        OpenTruces[PactKey(a, b)] = MonthNow() + years * 12;
        Truce(a, b);
    }

    // 开战总入口与 WarGate 来问：有人领着的国，仗由他定，别的系统不替它开；立了盟约、停战约的互相不打。
    // 起兵、内乱由总入口先行放行(见 WarReach.LawForbids)
    public static bool OpenForbids(Kingdom attacker, Kingdom target)
    {
        if (!_openRan || attacker?.data == null || MembershipCooldown.GodActing) return false;
        if (OpenHolders.ContainsKey(attacker.id)) return true;
        return target?.data != null && (Allied(attacker, target) || InTruce(attacker, target));
    }

    private static bool OpenAllied(Kingdom a, Kingdom b) => Allied(a, b) || DiplomacyLedger.Allied(a, b);

    // 藩王与朝廷：打不得、盟不得，只能起兵
    private static bool OwnCourt(Kingdom a, Kingdom b) => a.IsInSameEmpire(b) && (a.GetEmpire()?.CoreKingdom == a || b.GetEmpire()?.CoreKingdom == b);

    // 上一遍看天下时记下的敌对(见 SeeWars)，加上刚开的
    private static bool AtWar(Kingdom a, Kingdom b) => a.isInWarWith(b) || _openFoesNow.Contains(OpenPair(a.id, b.id));

    private static bool Near(Kingdom a, Kingdom b) => WarReach.Reachable(a, b) || ConnectivitySystem.CanContact(a, b) == true;

    // ───────── 能不能办 ─────────
    private static string WarBlock(Kingdom realm, Kingdom other, bool? reach = null) =>
        AtWar(realm, other) ? "at_war" : OpenAllied(realm, other) ? "allied" : InTruce(realm, other) ? "truce" : realm.IsInSameEmpire(other) ? "inside"
        : reach ?? WarReach.Reachable(realm, other) ? null : "far";

    private static string AllyBlock(Kingdom realm, Kingdom other, bool? near = null)
    {
        if (OpenAllied(realm, other)) return "allied";
        if (AtWar(realm, other)) return "at_war";
        if (OwnCourt(realm, other)) return "inside";
        int most = OpenModeRules.Config.allies_max;
        if (OpenAllies(realm).Count() >= most) return "full";
        if (OpenAllies(other).Count() >= most) return "their_full";
        return near ?? Near(realm, other) ? null : "far";
    }

    private static string TruceBlock(Kingdom realm, Kingdom other, int opinion) =>
        AtWar(realm, other) ? "at_war" : OpenAllied(realm, other) ? "allied" : InTruce(realm, other) ? "truce"
        : !OpenHolders.ContainsKey(other.id) && opinion < OpenModeRules.Config.truce_floor ? "cold" : null;

    private static string GiftBlock(Kingdom realm, Kingdom other) =>
        AtWar(realm, other) ? "at_war" : realm.GetMoney() < GreetCost(realm) ? "money" : null;

    private static string SubmitBlock(Kingdom realm, Kingdom other, float ratio)
    {
        if (AtWar(realm, other)) return "at_war";
        if (FeudalVassalService.GetOverlord(other) == realm) return "ours";
        if (other.IsEmpire() || other.IsInEmpire() || FeudalVassalService.IsInChain(realm, other)) return "rank";
        return !OpenHolders.ContainsKey(other.id) && ratio < OpenModeRules.Config.submit_ratio ? "weak" : null;
    }

    private static int SowCost(Kingdom realm) => OpenModeRules.Config.sow_cost * CityCount(realm);

    // 离间它同谁：盟友里挑，没有盟友的挑同它最好的邻国
    private static Kingdom SowMark(Kingdom realm, Kingdom other)
    {
        Kingdom ally = OpenAllies(other).FirstOrDefault(found => found != realm);
        return ally ?? OpenInfos.Take(24).Select(info => info.Realm).Where(found => found != realm && found != other && found?.data != null && !found.isRekt() && !found.isInWarWith(other))
            .OrderByDescending(found => DiplomacyLedger.Opinion(other, found)).FirstOrDefault();
    }

    private static string SowBlock(Seat seat, Kingdom realm, Kingdom other) =>
        seat.Open.Sown.TryGetValue(other.id, out int until) && MonthNow() < until ? "rest" : realm.GetMoney() < SowCost(realm) ? "money" : null;

    // 约他一起打：本国正同谁打着、他够得着、又不是他的盟友
    private static War CallWar(Kingdom realm, Kingdom other, long arg)
    {
        foreach (War war in OpenWarsWith(realm))
        {
            if (war.hasKingdom(other)) continue;
            Kingdom foe = OpenHead(OnAttack(war, realm) ? war.main_defender : war.main_attacker);
            if (foe?.data == null || foe == other || arg >= 0 && foe.id != arg) continue;
            if (OpenAllied(other, foe) || InTruce(other, foe) || other.IsInSameEmpire(foe) || !WarReach.Reachable(other, foe)) continue;
            return war;
        }
        return null;
    }

    private static string CallBlock(Kingdom realm, Kingdom other, int opinion) =>
        AtWar(realm, other) ? "at_war" : OpenWarsWith(realm).Count == 0 ? "no_war" : CallWar(realm, other, -1L) == null ? "far"
        : !OpenHolders.ContainsKey(other.id) && !OpenAllied(realm, other) && opinion < OpenModeRules.Config.call_floor ? "cold" : null;

    private static string RiseBlock(Kingdom realm)
    {
        Empire empire = realm.GetEmpire();
        if (empire?.CoreKingdom == null || empire.CoreKingdom == realm) return "no_court";
        if (realm.isInWarWith(empire.CoreKingdom)) return "at_war";
        return SecessionGate.Forbids() ? "law" : null;
    }

    // 只写办不了的：w 开战 a 结盟 t 停战约 g 送钱 s 令称臣 d 离间 c 约战 r 起兵
    private static JObject OpenRelations(Seat seat, Kingdom realm)
    {
        var all = new JObject();
        foreach ((long id, string _, int _) in _openShot?.Rows ?? Array.Empty<(long, string, int)>())
        {
            Kingdom other = LiveRealm(id);
            if (other == null || other == realm) continue;
            all[id.ToString()] = OpenRelation(seat, realm, other);
        }
        return all;
    }

    private static JObject OpenRelation(Seat seat, Kingdom realm, Kingdom other)
    {
        int opinion = DiplomacyLedger.Opinion(other, realm);
        bool reach = WarReach.Reachable(realm, other), near = reach || ConnectivitySystem.CanContact(realm, other) == true;
        float mine = OpenInfoOf.TryGetValue(realm.id, out OpenInfo own) ? (float)own.Army : 1f, theirs = OpenInfoOf.TryGetValue(other.id, out OpenInfo info) ? (float)info.Army : 1f;
        var row = new JObject { ["o"] = opinion };
        void Put(string key, string why)
        {
            if (why != null) row[key] = why;
        }
        Put("w", WarBlock(realm, other, reach));
        Put("a", AllyBlock(realm, other, near));
        Put("t", TruceBlock(realm, other, opinion));
        Put("g", GiftBlock(realm, other));
        Put("s", SubmitBlock(realm, other, mine / Mathf.Max(1f, theirs)));
        Put("d", SowBlock(seat, realm, other));
        Put("c", CallBlock(realm, other, opinion));
        if (realm.GetEmpire()?.CoreKingdom == other) Put("r", RiseBlock(realm));
        return row;
    }

    // ───────── 下令 ─────────
    private static void OpenOrder(Seat seat, string act, long target, long arg)
    {
        if (!OpenOn || !WorldReady() || !SeatByToken.ContainsKey(seat.Token)) return;
        if (act == "take")
        {
            OpenTake(seat, target);
            return;
        }
        Kingdom realm = OpenRealmOf(seat);
        if (realm == null) return;
        if (act == "answer")
        {
            OpenAnswer(seat, realm, (int)target, arg == 1L);
            return;
        }
        Kingdom other = LiveRealm(target);
        if (other == null || other == realm)
        {
            OpenNote(seat, "x_gone", false);
            return;
        }
        string why;
        try
        {
            why = OpenDo(seat, realm, other, act, arg, false);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][开盘] {OpenName(realm)} 的令没办成({act}): {exception}");
            why = "fail";
        }
        if (why != null) OpenNote(seat, "x_" + why, false, OpenName(other));
        Refresh(realm, other);
    }

    // 两国之间的事变了：两边手机上的按钮、天下的大势都快些跟上
    private static void Refresh(Kingdom realm, Kingdom other)
    {
        foreach (Kingdom each in new[] { realm, other })
            if (each?.data != null && OpenHolders.TryGetValue(each.id, out Seat seat))
            {
                seat.Open.NextRel = seat.NextState = 0f;
                // 对方那一格当场改好，不等轮到
                Kingdom facing = each == realm ? other : realm;
                if (seat.Open.Rel == null || facing?.data == null || facing.isRekt() || each.isRekt()) continue;
                seat.Open.Rel[facing.id.ToString()] = OpenRelation(seat, each, facing);
                PublishRelations(seat);
            }
        _openNext = 0f;
    }

    private static void OpenTake(Seat seat, long target)
    {
        if (seat.Open.Realm >= 0) return;
        Kingdom realm = OpenHead(LiveRealm(target));
        // 刚进来、还没轮到排队的那一秒：当场补排
        int place = OpenLine.IndexOf(seat);
        if (place < 0)
        {
            OpenLine.Add(seat);
            place = OpenLine.Count - 1;
        }
        if (realm == null || !OpenEligible(realm)) OpenNote(seat, "x_gone", false);
        else if (OpenHolders.ContainsKey(realm.id)) OpenNote(seat, "x_taken", false, OpenName(realm));
        else if (!OpenModeRules.MayPick(place, OpenInfos.Count(info => info.Listed && !OpenHolders.ContainsKey(info.Id)), OpenHolders.Count, OpenModeRules.Config.players)) OpenNote(seat, "x_line", false);
        else
        {
            OpenLine.Remove(seat);
            TakeRealm(seat, realm);
            OpenNote(seat, "took", true, OpenName(realm));
        }
    }

    // agreed：对方点过头了(或正是对方来应的)，不再问
    private static string OpenDo(Seat seat, Kingdom realm, Kingdom other, string act, long arg, bool agreed)
    {
        OpenHolders.TryGetValue(other.id, out Seat host);
        OpenModeConfig rules = OpenModeRules.Config;
        switch (act)
        {
            case "war":
                return WarBlock(realm, other) ?? OpenDeclare(seat, realm, other);
            case "rise":
                return realm.GetEmpire()?.CoreKingdom != other ? "no_court" : RiseBlock(realm) ?? OpenRise(seat, realm, other);
            case "ally":
            {
                string why = AllyBlock(realm, other);
                if (why != null) return why;
                if (host != null && !agreed) return OpenSend(seat, host, realm, act);
                Bind(realm, other);
                OpenNews("ally", realm, other);
                OpenNote(seat, "allied", true, OpenName(other));
                return null;
            }
            case "unally":
                if (!OpenAllied(realm, other)) return "not_allied";
                Unbind(realm, other);
                if (DiplomacyLedger.Allied(realm, other)) DiplomacyActions.Do(OpenAct("leave_alliance"), realm, other, DiplomacyActions.Goals[0]);
                EnvoyBook.Shift(realm, other, rules.sow_grudge);
                OpenNews("unally", realm, other);
                OpenNote(seat, "unallied", true, OpenName(other));
                if (host != null) OpenNote(host, "betrayed", false, OpenName(realm));
                return null;
            case "peace":
                return OpenPeace(seat, host, realm, other, agreed);
            case "truce":
            {
                string why = TruceBlock(realm, other, DiplomacyLedger.Opinion(other, realm));
                if (why != null) return why;
                if (host != null && !agreed) return OpenSend(seat, host, realm, act);
                SetTruce(realm, other, rules.truce_years);
                OpenNews("truce", realm, other, rules.truce_years);
                OpenNote(seat, "truced", true, OpenName(other), rules.truce_years.ToString());
                return null;
            }
            case "gift":
            {
                string why = GiftBlock(realm, other);
                if (why != null) return why;
                if (Greet(realm, other) != null) return "fail";
                OpenNote(seat, "gifted", true, OpenName(other));
                if (host != null) OpenNote(host, "got_gift", true, OpenName(realm));
                return null;
            }
            case "submit":
            {
                string why = SubmitBlock(realm, other, ArmyRatio(realm, other));
                if (why != null) return why;
                if (host != null && !agreed) return OpenSend(seat, host, realm, act);
                if (!MembershipCooldown.ByGod(() => FeudalVassalService.ForceBind(realm, other))) return "fail";
                OpenNews("submit", realm, other);
                OpenNote(seat, "submitted", true, OpenName(other));
                return null;
            }
            case "sow":
                return OpenSow(seat, realm, other);
            case "call":
            {
                string why = CallBlock(realm, other, DiplomacyLedger.Opinion(other, realm));
                if (why != null) return why;
                War war = CallWar(realm, other, arg);
                if (war == null) return "far";
                Kingdom foe = OpenHead(OnAttack(war, realm) ? war.main_defender : war.main_attacker);
                if (host != null && !agreed) return OpenSend(seat, host, realm, act, foe.id);
                if (OnAttack(war, realm)) war.joinAttackers(other);
                else war.joinDefenders(other);
                if (!war.hasKingdom(other)) return "fail";
                OpenNews("join", other, foe);
                OpenNote(seat, "joined", true, OpenName(other), OpenName(foe));
                return null;
            }
        }
        return "fail";
    }

    private static DiplomacyActions.Action OpenAct(string name) => DiplomacyActions.Groups.SelectMany(group => group.actions).First(action => action.key == "diplomacy_act_" + name);

    private static string OpenDeclare(Seat seat, Kingdom realm, Kingdom other)
    {
        // 宗属先断：附庸打宗主、宗主打附庸、朝贡两头
        if (FeudalVassalService.GetOverlord(realm) == other) FeudalVassalService.Break(realm);
        else if (FeudalVassalService.GetOverlord(other) == realm) FeudalVassalService.Break(other);
        if (realm.GetTakenAllianceEmpire() is { } paid && paid == other.GetEmpire()) realm.RemoveTakenAlliance();
        else if (other.GetTakenAllianceEmpire() is { } taken && taken == realm.GetEmpire()) other.RemoveTakenAlliance();
        // 只剩一两座城的直接吞并，别的一城一城打
        WarGoal goal = other.cities.Count <= 2 ? WarGoal.吞并 : WarGoal.夺城;
        if (DiplomacyActions.Do(OpenAct("declare"), realm, other, goal) != null) return "fail";
        War war = WarBetween(realm, other);
        if (war == null) return "fail";
        SeeWar(war);
        OpenNote(seat, "warred", true, OpenName(other));
        if (OpenHolders.TryGetValue(other.id, out Seat foe)) OpenNote(foe, "attacked", false, OpenName(realm));
        // 盟友随征：电脑管的够得着就来，有人领着的问一声。守方的盟友由盟约拉进来(见 Defend)
        foreach (Kingdom ally in OpenAllies(realm).ToList())
        {
            if (war.hasKingdom(ally) || OpenAllied(ally, other) || InTruce(ally, other) || ally.IsInSameEmpire(other) || !WarReach.Reachable(ally, other)) continue;
            if (OpenHolders.TryGetValue(ally.id, out Seat host)) OpenSend(seat, host, realm, "call", other.id, false);
            else war.joinAttackers(ally);
        }
        return null;
    }

    // 藩王起兵：出帝国、同朝廷开战(同受抚复叛的次序，见 Pacification)
    private static string OpenRise(Seat seat, Kingdom realm, Kingdom court)
    {
        Empire empire = realm.GetEmpire();
        RebellionCauseData cause = RebellionSystem.Capture(court, realm.capital, "rebellion_reason_secession");
        War war = null;
        if (!MembershipCooldown.ByGod(() => realm.StartLocalRebelling(EmpireWarType.地方独立))) return "not_yet";
        MembershipCooldown.ByGod(() =>
        {
            empire.leave(realm);
            realm.GetRegime()?.SetAllowDiplomacy(true);
            realm.GetRegime()?.SetAllowArmy(true);
            war = World.world.wars.newWar(realm, court, WarTypeLibrary.normal);
            war?.SetEmpireWarType(EmpireWarType.地方独立);
        });
        if (war == null)
        {
            realm.EndLocalRebelling();
            OpenNote(seat, "left", true, OpenName(court));
            return null;
        }
        RebellionSystem.Record(realm, war, cause);
        // 这一仗单报起兵，不再报一条开战
        OpenFights[war.data.id] = new OpenWar { Attacker = realm.id, Defender = court.id };
        OpenNews("rise", realm, court);
        OpenNote(seat, "risen", true, OpenName(court));
        if (OpenHolders.TryGetValue(court.id, out Seat foe)) OpenNote(foe, "attacked", false, OpenName(realm));
        return null;
    }

    private static string OpenPeace(Seat seat, Seat host, Kingdom realm, Kingdom other, bool agreed)
    {
        War war = OpenWarsWith(realm).Where(found => Camp(other).Any(each => OnAttack(found, realm) ? found.isDefender(each) : found.isAttacker(each)))
            .OrderByDescending(found => LeadsWar(found, realm) && LeadsWar(found, other) ? 2 : LeadsWar(found, realm) ? 1 : 0).FirstOrDefault();
        if (war == null) return "no_war";
        // 随别人出征的：自己退出来就是
        if (!LeadsWar(war, realm))
        {
            foreach (Kingdom each in Camp(realm).Where(war.hasKingdom).ToList()) war.leaveWar(each);
            OpenNote(seat, "quit", true, OpenName(other));
            return null;
        }
        // 对方只是帮手：同它的主将谈
        Kingdom chief = OpenHead(OnAttack(war, realm) ? war.main_defender : war.main_attacker);
        if (chief != null && chief != other)
        {
            other = chief;
            OpenHolders.TryGetValue(other.id, out host);
        }
        if (host != null && !agreed) return OpenSend(seat, host, realm, "peace");
        if (PeaceTable.Usable(war))
        {
            // 两边都点了头的不再看台上的估价
            PeaceTable.Mediate(war);
            if (!PeaceTable.Sign(war, agreed)) return "refused";
        }
        else
        {
            if (!agreed && Date.getMonthsSince(war.data.created_time) < OpenModeRules.Config.peace_months) return "refused";
            MembershipCooldown.ByGod(() => World.world.wars.endWar(war, WarWinner.Peace));
        }
        if (!war.hasEnded()) return "refused";
        _openFoesNow.Remove(OpenPair(realm.id, other.id));
        if (!realm.isRekt() && !other.isRekt()) SetTruce(realm, other, 1);
        OpenNote(seat, "peaced", true, OpenName(other));
        return null;
    }

    private static string OpenSow(Seat seat, Kingdom realm, Kingdom other)
    {
        string why = SowBlock(seat, realm, other);
        if (why != null) return why;
        Kingdom mark = SowMark(realm, other);
        if (mark == null) return "no_mark";
        OpenModeConfig rules = OpenModeRules.Config;
        realm.AddMoney(-SowCost(realm), TreasuryCategory.Diplomacy);
        seat.Open.Sown[other.id] = MonthNow() + rules.sow_months;
        if (UnityEngine.Random.value >= rules.sow_odds)
        {
            // 败露：记恨本国
            EnvoyBook.Shift(realm, other, rules.sow_grudge);
            OpenNote(seat, "sow_bad", false, OpenName(other));
            return null;
        }
        EnvoyBook.Shift(other, mark, rules.sow_grudge * 2);
        // 两头都没人领着的盟约当场散了；有人领着的只伤和气
        bool broke = Allied(other, mark) && !OpenHolders.ContainsKey(other.id) && !OpenHolders.ContainsKey(mark.id);
        if (broke)
        {
            Unbind(other, mark);
            OpenNews("unally", other, mark);
        }
        OpenNote(seat, broke ? "sow_broke" : "sow_good", true, OpenName(other), OpenName(mark));
        return null;
    }

    // ───────── 问与答 ─────────
    private static string OpenSend(Seat from, Seat host, Kingdom realm, string kind, long arg = -1L, bool told = true)
    {
        if (host.Open.Asks.Any(ask => ask.From == from.Token && ask.Kind == kind)) return told ? "asked" : null;
        host.Open.Asks.Add(new OpenAsk { Id = ++_openId, From = from.Token, Kind = kind, Realm = realm.id, Arg = arg, Until = Time.realtimeSinceStartup + OpenModeRules.Config.ask_seconds });
        if (host.Open.Asks.Count > 8) host.Open.Asks.RemoveAt(0);
        host.NextState = 0f;
        if (told) OpenNote(from, "sent", true, SeatLabel(host));
        return null;
    }

    private static void OpenAnswer(Seat seat, Kingdom realm, int id, bool yes)
    {
        OpenAsk ask = seat.Open.Asks.FirstOrDefault(found => found.Id == id);
        if (ask == null) return;
        seat.Open.Asks.Remove(ask);
        seat.NextState = 0f;
        Kingdom sender = LiveRealm(ask.Realm);
        if (sender == null || !SeatByToken.TryGetValue(ask.From, out Seat from) || from.Open.Realm != ask.Realm)
        {
            OpenNote(seat, "x_gone", false);
            return;
        }
        if (!yes)
        {
            OpenNote(from, "declined", false, OpenName(realm), ask.Kind);
            return;
        }
        string why;
        try
        {
            why = OpenDo(from, sender, realm, ask.Kind, ask.Arg, true);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][开盘] 应允后没办成({ask.Kind}): {exception}");
            why = "fail";
        }
        if (why != null)
        {
            OpenNote(from, "x_" + why, false, OpenName(realm));
            OpenNote(seat, "x_" + why, false, OpenName(sender));
        }
        else OpenNote(seat, "agreed", true, OpenName(sender), ask.Kind);
        Refresh(sender, realm);
    }
}
