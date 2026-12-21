using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 手机外交的近代四页：条约、危机、公会、情报(参考稿 phone-diplomacy.png ⑤~⑧)。规则全在 GeneralSystems/Diplomacy/Modern，
// 这里只把它们摆给手机、替席位发令；本国是自主的近代国家才有。有了电报，这些事当场办
public static partial class TerminalHost
{
    private const int MaxPicks = 24, MaxSeats = 60;

    private static Empire ModernOf(Kingdom kingdom) =>
        kingdom?.GetEmpire() is { } empire && empire.CoreKingdom == kingdom && WorldOrderSystem.Sovereign(empire) ? empire : null;

    private static string StateName(Empire empire) => empire?.CoreKingdom == null ? "" : DipName(empire.CoreKingdom);

    // 知道的近代国家：大国、邻国在前
    private static List<Empire> ModernKnown(Seat seat, Empire own)
    {
        HashSet<Kingdom> near = DiplomacyLedger.NeighboursOf(own.CoreKingdom);
        return WorldOrderSystem.Sovereigns().Where(state => state != own && seat.Known.Contains(state.CoreKingdom.id))
            .OrderByDescending(WorldOrderSystem.IsGreatPower).ThenByDescending(state => near.Contains(state.CoreKingdom)).ThenByDescending(state => state.GetNationalPower()).Take(MaxPicks).ToList();
    }

    private static JObject StateRow(Empire state) => WithFlag(new JObject { ["id"] = state.CoreKingdom.id.ToString(), ["name"] = StateName(state) }, state.CoreKingdom);

    private static JArray Picks(IEnumerable<Empire> states) => new(states.Where(state => state?.CoreKingdom != null).Select(StateRow));

    // 说话的人：朝中口才最好的一位；没有官的用无名使节
    private static JObject SpokesJson(Kingdom realm, string titleKey)
    {
        PersonView person = (realm.GetEmpire() is { } empire && CourtSystem.Applies(empire) ? CourtSystem.CouncilPeople(empire) : CourtSystem.CoreOfficeHolders(realm))
            .Where(found => found.Alive && found.Adult && found.Identity != null && !found.IsKing).Take(12).OrderByDescending(Tongue).FirstOrDefault();
        return new JObject
        {
            ["name"] = person.Exists ? person.Name : "", ["title"] = EnvoyWords(titleKey, ModernCourt(realm)), ["kin"] = person.Identity?.id.ToString() ?? titleKey + realm.id,
            ["look"] = person.Exists ? Look(person, realm) : LookText(true, 44, "minister", realm)
        };
    }

    private static JObject Deed(string id, string reason, string sub = null)
    {
        var deed = new JObject { ["id"] = id, ["name"] = LM.Get("tdip_m_" + id), ["sub"] = sub ?? "" };
        if (reason != null) deed["off"] = Words(reason);
        return deed;
    }

    private static JObject ModernPage(Seat seat, string[] parts, Kingdom picked)
    {
        Empire own = ModernOf(seat.Realm);
        if (own == null) return null;
        Empire other = ModernOf(picked);
        return parts[0] switch
        {
            "treaty" => TreatyJson(seat, own, other), "crisis" => CrisisJson(seat, own), "league" => LeagueJson(own, parts.Length > 1 ? parts[1] : null),
            "motion" => MoveJson(seat, own, other), "intel" => IntelJson(seat, own, other), _ => null
        };
    }

    // ───────── 条约 ─────────
    private static JObject TreatyJson(Seat seat, Empire own, Empire other)
    {
        List<Empire> states = ModernKnown(seat, own);
        other ??= states.FirstOrDefault();
        var json = new JObject { ["picks"] = Picks(states) };
        if (other == null) return json;
        int level = EnvoySystem.Level(own, other);
        json["id"] = other.CoreKingdom.id.ToString();
        json["name"] = StateName(other);
        json["op"] = DiplomacyLedger.Opinion(other.CoreKingdom, own.CoreKingdom);
        json["level"] = level;
        json["levels"] = new JArray(Enumerable.Range(0, 5).Select(step => (object)EnvoySystem.LevelName(step)).ToArray());
        json["who"] = SpokesJson(other.CoreKingdom, "envoy_level_" + Mathf.Clamp(level, 1, 3));
        json["agree"] = TreatySystem.AgreeAt;
        var kinds = new JArray();
        int best = -1, bestWill = int.MinValue;
        for (int kind = 0; kind < TreatySystem.Kinds; kind++)
        {
            TreatyData held = TreatySystem.Find(own, other, kind);
            int will = TreatySystem.Will(kind, own, other);
            string off = held != null ? null : TreatySystem.CanPropose(kind, own, other);
            var row = new JObject
            {
                ["kind"] = kind, ["name"] = TreatySystem.KindName(kind), ["tip"] = LM.Get("treaty_" + kind + "_tip"), ["will"] = will,
                ["parts"] = new JArray(TreatySystem.Weigh(kind, own, other).Select(part => new JObject { ["n"] = LM.Get(part.key), ["v"] = part.value }))
            };
            if (held != null)
            {
                row["left"] = TreatySystem.YearsLeft(held);
                if (TreatySystem.CanDenounce(kind, own, other) is string fast) row["fast"] = Words(fast);
            }
            else if (off != null) row["off"] = Words(off);
            else if (will > bestWill) (best, bestWill) = (kind, will);
            kinds.Add(row);
        }
        json["treaties"] = kinds;
        json["say"] = level == EnvoySystem.Severed ? LM.Get("tdip_m_say_severed")
            : best < 0 ? LM.Get("tdip_m_say_none") : DipF(bestWill >= TreatySystem.AgreeAt ? "tdip_m_say_willing" : "tdip_m_say_short", TreatySystem.KindName(best));
        // 加价：每一档添多少意愿、花多少
        int plain = TreatySystem.Will(TreatySystem.Trade, own, other);
        json["prices"] = new JArray(Enumerable.Range(0, TreatySystem.PriceMax + 1).Select(price => new JObject
        {
            ["cost"] = price == 0 ? 0 : TreatySystem.PriceOf(own, price), ["will"] = price == 0 ? 0 : TreatySystem.Will(TreatySystem.Trade, own, other, price) - plain
        }));
        json["money"] = own.CoreKingdom.GetMoney();
        bool known = EnvoySystem.Recognises(own, other), sanctioning = WorldOrderSystem.SanctionBy(own, other) != null;
        var deeds = new JArray
        {
            Deed("raise", EnvoySystem.CanRaise(own, other)), Deed("recall", EnvoySystem.CanRecall(own, other)), Deed("sever", EnvoySystem.CanSever(own, other)),
            known ? Deed("withdraw", EnvoySystem.CanWithdraw(own, other)) : Deed("recognise", EnvoySystem.CanRecognise(own, other)),
            Deed("challenge", CrisisSystem.CanBegin(own, other)), sanctioning ? Deed("lift", null) : Deed("sanction", WorldOrderSystem.CanSanction(own, other))
        };
        for (int kind = 0; kind < 3; kind++)
        {
            bool given = kind < 2 && ForeignAidSystem.Find(own, other, kind) != null;
            deeds.Add(given ? Deed("stop" + kind, null) : Deed("aid" + kind, ForeignAidSystem.CanGive(own, other, kind), ForeignAidSystem.AmountOf(own, kind).ToString()));
        }
        if (WorldOrderSystem.ColdWarBetween(own.CoreKingdom, other.CoreKingdom) != null) deeds.Add(Deed("summit", WorldOrderSystem.CanSummit(own, other)));
        json["deeds"] = deeds;
        return WithFlag(json, other.CoreKingdom);
    }

    // ───────── 危机 ─────────
    private static string CrisisTitle(CrisisData crisis) =>
        DipF("embassy_crisis_of", crisis.kind == CrisisSystem.Territory && !string.IsNullOrEmpty(crisis.stake) ? crisis.stake : CrisisSystem.KindName(crisis.kind));

    private static JObject CrisisRow(CrisisData crisis, Empire own) => new()
    {
        ["name"] = CrisisTitle(crisis), ["sub"] = TerminalIntel.Strip(crisis.name_a) + " · " + TerminalIntel.Strip(crisis.name_b),
        ["right"] = crisis.outcome == CrisisSystem.Open ? CrisisSystem.StageName(crisis.stage) : CrisisSystem.OutcomeName(crisis, own)
    };

    private static JObject CrisisJson(Seat seat, Empire own)
    {
        CrisisData crisis = CrisisSystem.Involving(own);
        var json = new JObject
        {
            ["others"] = new JArray(CrisisSystem.Active.Where(found => found != crisis).Concat(CrisisSystem.Past).Take(10).Select(found => CrisisRow(found, own)))
        };
        if (crisis == null)
        {
            // 眼下没有自家的危机：能向谁发难
            json["targets"] = new JArray(ModernKnown(seat, own).Where(state => CrisisSystem.CanBegin(own, state) == null)
                .OrderBy(state => DiplomacyLedger.Opinion(state.CoreKingdom, own.CoreKingdom)).Take(5).Select(state =>
                {
                    JObject row = StateRow(state);
                    row["op"] = DiplomacyLedger.Opinion(state.CoreKingdom, own.CoreKingdom);
                    return row;
                }));
            return json;
        }
        bool first = crisis.a == own.id;
        Empire other = ModernDiplomacySystem.Living(first ? crisis.b : crisis.a);
        if (other?.CoreKingdom == null) return json;
        double mine = own.GetNationalPower(), theirs = other.GetNationalPower();
        double ours = Math.Max(0d, CrisisSystem.Side(own) - mine), behind = Math.Max(0d, CrisisSystem.Side(other) - theirs), all = Math.Max(1d, mine + theirs + ours + behind);
        int Part(double value) => (int)Math.Round(value / all * 100d);
        string turn = CrisisSystem.CanAct(crisis, own);
        Empire helper = CrisisSystem.Mediator(crisis);
        json["item"] = new JObject
        {
            ["id"] = crisis.id, ["name"] = CrisisTitle(crisis), ["stage"] = crisis.stage, ["left"] = CrisisSystem.MonthsLeft(crisis),
            ["stages"] = new JArray(Enumerable.Range(0, 5).Select(step => (object)CrisisSystem.StageName(step)).ToArray()), ["turn"] = turn == null,
            ["other"] = RealmRow(seat, other.CoreKingdom), ["me"] = new JObject { ["look"] = Look(seat.Who, seat.Realm), ["kin"] = seat.Who.Identity?.id.ToString() ?? "me" },
            ["say"] = LM.Get(turn == null ? "tdip_k_say_" + Mathf.Clamp(crisis.stage, 0, 4) : "tdip_k_wait"), ["mood"] = LM.Get("tdip_k_mood_" + Mathf.Clamp(crisis.stage, 0, 4)),
            ["power"] = new JArray(Part(mine), Part(ours), Part(theirs), Part(behind)), ["allies"] = Picks(CrisisSystem.Allies(own).Take(4)), ["foes"] = Picks(CrisisSystem.Allies(other).Take(4)),
            ["odds"] = Mathf.RoundToInt(CrisisSystem.YieldChance(crisis, !first) * 100f),
            ["deeds"] = new JArray(
                Deed("hold", turn), Deed("yield", turn), Deed("mediate", CrisisSystem.CanMediate(crisis), StateName(helper)),
                Deed("hotline", CrisisSystem.CanHotline(own, other), CrisisSystem.HotlineCost(own).ToString()))
        };
        return json;
    }

    // ───────── 公会 ─────────
    private static JObject LeagueJson(Empire own, string picked)
    {
        var json = new JObject { ["member"] = WorldOrderSystem.IsLeagueMember(own), ["league"] = WorldOrderSystem.League != null };
        json["past"] = new JArray(WorldOrderSystem.PastMotions.Take(10).Select(old => new JObject
        {
            ["name"] = TerminalIntel.Strip(WorldOrderSystem.MotionText(old)), ["sub"] = TerminalIntel.Strip(old.name_proposer ?? ""),
            ["right"] = LM.Get("embassy_motion_" + old.outcome), ["ok"] = old.outcome == WorldOrderSystem.Passed
        }));
        if (WorldOrderSystem.League == null) return json;
        List<Empire> seats = WorldOrderSystem.PermanentSeats();
        List<Empire> members = WorldOrderSystem.League.members.Select(ModernDiplomacySystem.Living).Where(state => state?.CoreKingdom != null).Take(MaxSeats).ToList();
        List<MotionData> open = WorldOrderSystem.OpenMotions.ToList();
        MotionData motion = open.FirstOrDefault(found => found.id.ToString() == picked) ?? open.FirstOrDefault();
        int Vote(Empire state) => motion != null && motion.votes.TryGetValue(state.id, out int vote) ? vote : 0;
        json["motions"] = new JArray(open.Select(found => new JObject { ["id"] = found.id.ToString(), ["name"] = WorldOrderSystem.MotionName(found.kind) }));
        json["seats"] = new JArray(members.OrderByDescending(Vote).Select(state => new JObject { ["vote"] = Vote(state), ["perm"] = seats.Contains(state), ["me"] = state == own }));
        json["perms"] = new JArray(seats.Where(state => state?.CoreKingdom != null).Select(state =>
        {
            JObject row = StateRow(state);
            row["vote"] = Vote(state);
            row["me"] = state == own;
            return row;
        }));
        if (motion == null) return json;
        Empire proposer = ModernDiplomacySystem.Living(motion.proposer);
        int yes = WorldOrderSystem.Count(motion, 1), no = WorldOrderSystem.Count(motion, -1), cost = WorldOrderSystem.CanvassCost(own);
        json["item"] = new JObject
        {
            ["id"] = motion.id.ToString(), ["name"] = TerminalIntel.Strip(WorldOrderSystem.MotionText(motion)), ["tip"] = LM.Get("motion_" + motion.kind + "_tip"),
            ["by"] = proposer == null ? TerminalIntel.Strip(motion.name_proposer ?? "") : StateName(proposer), ["yes"] = yes, ["no"] = no, ["idle"] = WorldOrderSystem.Count(motion, 0),
            ["line"] = Mathf.RoundToInt(WorldOrderSystem.Majority * 100f),
            ["left"] = Mathf.Max(0, Mathf.CeilToInt((float)((motion.due - ModernDiplomacySystem.Now) / HelperFunc.WorldPace.MonthSeconds))),
            ["veto"] = StateName(WorldOrderSystem.VetoBy(motion)), ["canVeto"] = WorldOrderSystem.CanVeto(motion.kind),
            ["mine"] = Vote(own), ["cost"] = cost, ["poor"] = own.CoreKingdom.GetMoney() < cost
        };
        return json;
    }

    // 另提一案：以哪国为题、提哪一类、估摸几成赞成
    private static JObject MoveJson(Seat seat, Empire own, Empire other)
    {
        List<Empire> states = ModernKnown(seat, own);
        other ??= states.FirstOrDefault();
        var json = new JObject { ["picks"] = Picks(states) };
        if (other == null) return json;
        json["id"] = other.CoreKingdom.id.ToString();
        json["name"] = StateName(other);
        json["line"] = Mathf.RoundToInt(WorldOrderSystem.Majority * 100f);
        var kinds = new JArray();
        for (int kind = 0; kind < WorldOrderSystem.MotionKinds; kind++)
        {
            (Empire target, Empire against) = WorldOrderSystem.Arrange(kind, own, other);
            string reason = WorldOrderSystem.CanMove(kind, own, target, against);
            var row = new JObject { ["kind"] = kind, ["tip"] = LM.Get("motion_" + kind + "_tip"), ["name"] = reason == null ? DipF("motion_" + kind + "_text", StateName(target), StateName(against)) : WorldOrderSystem.MotionName(kind) };
            if (reason != null) row["off"] = Words(reason);
            else row["odds"] = Mathf.RoundToInt(WorldOrderSystem.Forecast(kind, own, target, against) * 100f);
            kinds.Add(row);
        }
        json["kinds"] = kinds;
        return WithFlag(json, other.CoreKingdom);
    }

    // ───────── 情报 ─────────
    private static JObject IntelJson(Seat seat, Empire own, Empire picked)
    {
        List<StationData> held = IntelSystem.Of(own).Where(station => ModernDiplomacySystem.Living(station.target)?.CoreKingdom != null).OrderByDescending(station => station.depth).ToList();
        List<Empire> states = ModernKnown(seat, own);
        if (picked == null && held.Count > 0) picked = ModernDiplomacySystem.Living(held[0].target);
        var json = new JObject { ["who"] = SpokesJson(own.CoreKingdom, "tdip_i_chief"), ["open"] = IntelSystem.StationCost(own) };
        json["stations"] = new JArray(held.Select(station =>
        {
            Empire state = ModernDiplomacySystem.Living(station.target);
            JObject row = StateRow(state);
            row["depth"] = Mathf.RoundToInt(station.depth);
            row["on"] = state == picked;
            row["busy"] = station.op < 0 ? "" : IntelSystem.OpName(station.op) + " · " + DipF("tdip_left_months", IntelSystem.MonthsLeft(station));
            return row;
        }));
        json["sites"] = new JArray(states.Where(state => IntelSystem.Station(own, state) == null).Select(state =>
        {
            JObject row = StateRow(state);
            if (IntelSystem.CanOpen(own, state) is string off) row["off"] = Words(off);
            return row;
        }));
        json["spies"] = new JArray(IntelSystem.Known(own).Select(station => ModernDiplomacySystem.Living(station.owner)).Where(state => state?.CoreKingdom != null)
            .Select(state => (object)StateName(state)).ToArray());
        StationData mine = picked == null ? null : IntelSystem.Station(own, picked);
        json["say"] = LM.Get(mine == null ? "tdip_i_say_none" : mine.op >= 0 ? "tdip_i_say_busy"
            : Enumerable.Range(0, IntelSystem.Kinds).All(kind => mine.depth < IntelSystem.Need(kind)) ? "tdip_i_say_shallow" : "tdip_i_say_ready");
        if (mine == null) return json;
        json["id"] = picked.CoreKingdom.id.ToString();
        json["name"] = StateName(picked);
        json["ops"] = new JArray(Enumerable.Range(0, IntelSystem.Kinds).Select(kind =>
        {
            var row = new JObject
            {
                ["kind"] = kind, ["name"] = IntelSystem.OpName(kind), ["tip"] = LM.Get("intel_op_" + kind + "_tip"), ["cost"] = IntelSystem.OpCost(own, kind),
                ["win"] = Mathf.RoundToInt(IntelSystem.Chance(mine, kind) * 100f), ["blow"] = Mathf.RoundToInt(IntelSystem.Exposure(mine, kind) * 100f)
            };
            if (IntelSystem.CanRun(own, picked, kind) is string off) row["off"] = Words(off);
            return row;
        }));
        return json;
    }

    // ───────── 发令 ─────────
    private static void ModernDecree(Seat seat, string what, long number, string choice)
    {
        Empire own = ModernOf(seat.Realm);
        if (own == null) return;
        Kingdom realm = World.world.kingdoms.get(number);
        Empire other = realm != null && seat.Known.Contains(number) ? ModernOf(realm) : null;
        string[] args = (choice ?? "").Split(':');
        int Arg(int at) => args.Length > at && int.TryParse(args[at], out int value) ? value : 0;
        MotionData motion = WorldOrderSystem.OpenMotions.FirstOrDefault(found => found.id == number);
        CrisisData crisis = CrisisSystem.Involving(own);
        // 对象没了(亡国、议案已决、危机已了)就此作罢
        if (what is "vote" or "canvass" ? motion == null : what is "hold" or "yield" or "mediate" ? crisis == null : what != "hotline" && other == null)
        {
            DipNote(seat, LM.Get("terminal_fail_gone"), false);
            return;
        }
        string reason, name = LM.Get("tdip_m_" + what);
        switch (what)
        {
            case "raise": reason = EnvoySystem.Raise(own, other); break;
            case "recall": reason = EnvoySystem.Recall(own, other); break;
            case "sever": reason = EnvoySystem.Sever(own, other); break;
            case "recognise": reason = EnvoySystem.Recognise(own, other); break;
            case "withdraw": reason = EnvoySystem.Withdraw(own, other); break;
            case "challenge": reason = CrisisSystem.Begin(own, other); break;
            case "sanction": reason = WorldOrderSystem.ImposeSanction(own, other); break;
            case "lift": reason = WorldOrderSystem.LiftSanction(own, other); break;
            case "summit": reason = WorldOrderSystem.Summit(own, other); break;
            case "aid0": case "aid1": case "aid2": reason = ForeignAidSystem.Give(own, other, what[3] - '0'); break;
            case "stop0": case "stop1": reason = ForeignAidSystem.Stop(own, other, what[4] - '0'); break;
            case "sign":
                name = TreatySystem.KindName(Arg(0));
                reason = TreatySystem.Propose(Arg(0), own, other, Mathf.Clamp(Arg(1), 0, TreatySystem.PriceMax));
                break;
            case "tear":
                name += " · " + TreatySystem.KindName(Arg(0));
                reason = TreatySystem.Denounce(Arg(0), own, other);
                break;
            case "hold": reason = CrisisSystem.Hold(crisis, own); break;
            case "yield": reason = CrisisSystem.Yield(crisis, own); break;
            case "mediate": reason = CrisisSystem.Mediate(crisis); break;
            case "hotline": reason = CrisisSystem.SetHotline(own, crisis == null ? other : ModernDiplomacySystem.Living(crisis.a == own.id ? crisis.b : crisis.a)); break;
            case "vote": reason = WorldOrderSystem.Vote(motion, own, Mathf.Clamp(Arg(0), -1, 1)); break;
            case "canvass": reason = WorldOrderSystem.Canvass(motion, own, Arg(0) < 0 ? -1 : 1); break;
            case "move":
                if (Arg(0) < 0 || Arg(0) >= WorldOrderSystem.MotionKinds) return;
                (Empire target, Empire against) = WorldOrderSystem.Arrange(Arg(0), own, other);
                name += " · " + WorldOrderSystem.MotionName(Arg(0));
                reason = WorldOrderSystem.Move(Arg(0), own, target, against);
                break;
            case "station": reason = IntelSystem.Open(own, other); break;
            case "leave": reason = IntelSystem.Close(own, other); break;
            case "run":
                if (Arg(0) < 0 || Arg(0) >= IntelSystem.Kinds) return;
                name = IntelSystem.OpName(Arg(0));
                reason = IntelSystem.Run(own, other, Arg(0));
                break;
            default: return;
        }
        DipNote(seat, reason == null ? DipF("tdip_done", name) : DipF("tdip_failed", name, Words(reason)), reason == null);
    }
}
