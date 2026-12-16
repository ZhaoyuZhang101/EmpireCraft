using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 办的一件事与结果。why 是没办成的缘由(本地化键)
public sealed class AiRulerDeed
{
    public string act = "", value = "", target = "", from = "", to = "", why = "";
    public long target_id = -1L;
    public bool done;
}

// 一次决策：当时的国力一并记下，好看后来涨落
public sealed class AiRulerDecision
{
    public double at;
    public int year;
    public string era = "", cause = "", title = "", reason = "", model = "";
    public List<AiRulerDeed> deeds = new();
    public int cities, army, heart;
    public long money;
}

// 一国交给 AI 的账，随存档
public sealed class AiRulerSeat
{
    public long kingdom = -1L;
    public string name = "", person = "hero", provider = "";
    public List<string> powers = new();
    public int interval = 1;
    // 收回了的留着历年决策；stopped 是收回的缘由(budget 额度用完，空 = 自己收回)
    public bool active = true;
    public string stopped = "";
    // 等着加问的事(见 AiRuler.Watch)与相关的名字
    public string pending = "", pending_name = "";
    // 看过了的奏议(见 AiRulerBook.HoldsMemorial)
    public string court_seen = "";
    public double affair_seen = -1d;
    public double since, next_at, asked_at = -1d;
    public string strategy = "", strategy_era = "";
    public double strategy_at = -1d;
    // 上回没问成的缘由(见 ScribeRules.Failure)；空 = 正常
    public string failed = "";
    public int failed_status;
    // 看出换君主、丢都城、被宣战用的底账
    public long ruler = -1L, capital = -1L;
    public List<long> wars = new();
    // 许它开战的对象与到哪天为止(集结要几个月，开战时凭此放行)
    public long sworn = -1L;
    public double sworn_until = -1d;
    public Dictionary<long, double> gifts = new();
    public List<AiRulerDecision> decisions = new();
    public int asks;
    public long tokens;
    public double cost;

    public bool Holds(string power) => powers.Contains(power);
}

// 交给 AI 执政的国家名册。游戏与独立服务器都编：服务器那头没有 AI 来问，存档原样带着，各国照现有规则走(见 Reserves)。
// 发问、执行见 AiRuler
public static class AiRulerBook
{
    private static List<AiRulerSeat> _seats = new();
    private static AiRulerRules _rules;

    public static int Revision { get; private set; }
    public static IReadOnlyList<AiRulerSeat> Seats => _seats;

    public static AiRulerRules Rules
    {
        get
        {
            if (_rules != null) return _rules;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "AiRuler.json");
                if (File.Exists(path)) _rules = JsonConvert.DeserializeObject<AiRulerRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][AI执政] AiRuler.json 读取失败：{exception.Message}");
            }
            return _rules ??= new AiRulerRules();
        }
    }

    public static void Touch() => Revision++;

    // 名册只有几条，逐条看
    public static AiRulerSeat Of(Kingdom kingdom)
    {
        if (_seats.Count == 0 || kingdom?.data == null) return null;
        foreach (AiRulerSeat seat in _seats)
            if (seat.kingdom == kingdom.id) return seat;
        return null;
    }

    public static Kingdom RealmOf(AiRulerSeat seat)
    {
        Kingdom kingdom = World.world?.kingdoms?.get(seat.kingdom);
        return kingdom?.data == null || kingdom.isRekt() ? null : kingdom;
    }

    public static void Add(AiRulerSeat seat)
    {
        _seats.RemoveAll(old => old.kingdom == seat.kingdom);
        _seats.Add(seat);
        Touch();
    }

    public static void Remove(AiRulerSeat seat)
    {
        if (_seats.Remove(seat)) Touch();
    }

    // 这一项由 AI 拿主意，现有规则让开。没有回话时让回现有规则
    public static bool Reserves(Kingdom kingdom, string power)
    {
#if EC_SERVER
        return false;
#else
        AiRulerSeat seat = Of(kingdom);
        return seat is { active: true } && seat.failed.Length == 0 && seat.Holds(power);
#endif
    }

    // AI 自己问"能不能打"时，不拿下面那道闸拦自己
    [ThreadStatic] private static int _free;

    public static bool Freely(Func<bool> ask)
    {
        _free++;
        try { return ask(); }
        finally { _free--; }
    }

    // AI 管着战争的国，别的系统替它定的外战不算数，只打它自己点过头的。
    // 起兵内乱由开战总入口先行放行(见 WarReach.LawForbids)；剧本、神力照旧
    public static bool Forbids(Kingdom attacker, Kingdom target)
    {
        if (_seats.Count == 0 || _free > 0 || !Reserves(attacker, "war")) return false;
        if (MembershipCooldown.GodActing || DiplomacyLaws.Forced || DiplomacyLaws.Scenario) return false;
        AiRulerSeat seat = Of(attacker);
        // 朝议也归它管的，准了的诉求正在施行，里头开的仗算数
        if (seat.Holds("court") && ClaimRunning(attacker)) return false;
        return target == null || seat.sworn != target.id || World.world.getCurWorldTime() > seat.sworn_until;
    }

    private static bool ClaimRunning(Kingdom kingdom) =>
        kingdom.IsEmpire() && kingdom.GetEmpire()?.RunningTemporaryFaction?.IsStarted() == true;

    // 集结那道口(WarMuster.Declare)：不许的当场退回；准了的诉求开的仗记下对象，集结完诉求多半已办结，届时凭此放行
    public static bool Refuses(Kingdom attacker, Kingdom target)
    {
        if (_seats.Count == 0) return false;
        if (Forbids(attacker, target)) return true;
        if (target != null && Reserves(attacker, "war") && ClaimRunning(attacker)) Swear(Of(attacker), target);
        return false;
    }

    public static void Swear(AiRulerSeat seat, Kingdom target)
    {
        seat.sworn = target.id;
        seat.sworn_until = World.world.getCurWorldTime() + 180d;
    }

    // 廷议已毕该批红了(CourtSystem.Decide)：朝议归 AI 管的先等它看过，过了 court_hold_months 没等到就由朝廷自决
    public static bool HoldsMemorial(Empire empire, CourtMemorial memorial)
    {
        if (_seats.Count == 0 || !Reserves(empire?.CoreKingdom, "court") || memorial.decision == "approve") return false;
        AiRulerSeat seat = Of(empire.CoreKingdom);
        if (seat.court_seen == Mark(memorial) || CourtSystem.DeciderPerson(empire).role != "emperor" ||
            Date.getMonthsSince(memorial.stage_time) > Rules.court_hold_months) return false;
        if (seat.pending.Length == 0)
        {
            seat.pending = "court";
            seat.pending_name = CourtSystem.IssueName(memorial.claim, empire);
        }
        return true;
    }

    // 丁忧、死谏这类待决之事(QingyiSystem.Tick)：同样先等它看过；到期前轮不到再问的，不等
    public static bool HoldsAffair(Empire empire, CourtAffair affair)
    {
        if (_seats.Count == 0 || !Reserves(empire?.CoreKingdom, "court")) return false;
        AiRulerSeat seat = Of(empire.CoreKingdom);
        if (seat.affair_seen == affair.since || CourtSystem.DeciderPerson(empire).role != "emperor") return false;
        double month = Date.getMonthTime(), wait = seat.asked_at < 0d ? 0d : Rules.court_gap_months - (World.world.getCurWorldTime() - seat.asked_at) / month;
        if (wait >= QingyiSystem.AffairMonths - Date.getMonthsSince(affair.since)) return false;
        if (seat.pending.Length == 0)
        {
            seat.pending = "court";
            seat.pending_name = affair.name;
        }
        return true;
    }

    private static string Mark(CourtMemorial memorial) => memorial.claim + "@" + (long)memorial.proposed;

    public static void Seen(AiRulerSeat seat, Kingdom realm)
    {
        if (!realm.IsEmpire() || CourtSystem.State(realm.GetEmpire()) is not { } state) return;
        if (state.memorial != null) seat.court_seen = Mark(state.memorial);
        if (state.affair != null) seat.affair_seen = state.affair.since;
    }

    // AI 管着外交的国，开战头几年的和谈由它提；过了年限照旧按局势议和，免得仗打不完
    public static bool HoldsPeace(War war) => _seats.Count > 0 && war?.data != null &&
        (Reserves(war.main_attacker, "diplomacy") || Reserves(war.main_defender, "diplomacy")) &&
        WarSituation.WarYears(war) < Rules.peace_hold_years;

    // 遣使馈赠攒下的好感，双方都有，随年月淡去(好感项 opinion_ai_gift)
    public static int GiftOpinion(Kingdom main, Kingdom target)
    {
        if (_seats.Count == 0) return 0;
        return Math.Max(Gift(main, target), Gift(target, main));
    }

    private static int Gift(Kingdom giver, Kingdom taker)
    {
        AiRulerSeat seat = Of(giver);
        if (seat == null || taker?.data == null || !seat.gifts.TryGetValue(taker.id, out double at)) return 0;
        double years = (World.world.getCurWorldTime() - at) / 60d, whole = Math.Max(1, Rules.gift_gap_years * 2);
        return (int)Math.Round(Rules.gift_opinion * Math.Max(0d, 1d - years / whole));
    }

    // ───────── 存档 ─────────
    public static void ResetWorldState()
    {
        _seats = new List<AiRulerSeat>();
        Touch();
    }

    public static List<AiRulerSeat> Save() => _seats.Count == 0 ? null : _seats.ToList();

    public static void Load(List<AiRulerSeat> seats)
    {
        _seats = (seats ?? new List<AiRulerSeat>()).Where(seat => seat != null && seat.kingdom >= 0).ToList();
        foreach (AiRulerSeat seat in _seats)
        {
            seat.powers ??= new List<string>();
            seat.wars ??= new List<long>();
            seat.gifts ??= new Dictionary<long, double>();
            seat.decisions ??= new List<AiRulerDecision>();
            seat.failed ??= "";
            seat.strategy ??= "";
            seat.stopped ??= "";
            seat.pending ??= "";
            seat.pending_name ??= "";
        }
        Touch();
    }
}
