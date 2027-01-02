using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 谈着的一条：key 见 AudienceOption.Key；refused 是来使不肯，on 是加进这份约里
public sealed class AudienceTermSay
{
    public string key = "";
    public bool refused, on = true;
    // 第几档，1 最少
    public int size = 1;
    // 他说做不得主、要回国请示：只在收话那一刻用，不留在谈着的这一份里
    [Newtonsoft.Json.JsonIgnore] public bool asks;
}

// 约里的一条。ours：受访国许的；两国都一样的也记在受访国名下
public sealed class AudienceClause
{
    public string id = "", what = "";
    public bool ours;
    public int money, years;
    // 岁币：付了几年、接连几年到期没付、上回到期结算的时间
    public int paid, missed;
    public double last = -1d;
}

public sealed class AudiencePact
{
    // 受访国、来使国、背约之国(没有是 -1)
    public long host = -1L, from = -1L, breaker = -1L;
    public string host_name = "", from_name = "", name = "", era = "";
    // over：期满、背约、一方亡国的时间，小于 0 是在行；kept 是守到期满的，arrears 是期满时岁币没付清
    public double at, until, over = -1d;
    public bool kept, arrears;
    public List<AudienceClause> clauses = new();

    public bool Active => over < 0d;
    public bool Involves(long realm) => host == realm || from == realm;
    public long Other(long realm) => host == realm ? from : host;
    // 这一国的岁币到期满也没付清
    public bool Defaulted(long realm) => arrears && clauses.Exists(clause => clause.id == "yearly" && clause.paid < clause.years && (clause.ours ? host : from) == realm);
    public string NameOf(long realm) => host == realm ? host_name : from_name;
}

// 问对成约：立下的约怎么守、怎么算背、守与背各有什么后果。游戏与独立服务器都编——约随存档走，服务器那头照样按月履行。
// 约怎么谈成见 AudienceParley；数值在根目录 Audience.json。约在行时两国互不开战(见 WarGate.Forbidden)，
// 只有恶了对方、国力又远胜的才敢背约
public static class AudiencePacts
{
    private const double Year = 60d;
    private static double _lastScan = -1d;
    // 在行的几份：宣战的地方常问，战线段的后台线程也可能来问，整份换掉不就地改
    private static AudiencePact[] _active = Array.Empty<AudiencePact>();

    private static AudienceRules Rules => AudienceBook.Rules;
    private static double Now => World.world.getCurWorldTime();
    private static List<AudiencePact> All => AudienceBook.Pacts;

    private static Kingdom Realm(long id) => World.world?.kingdoms?.get(id) is { data: not null } realm && !realm.isRekt() ? realm : null;
    private static Kingdom Core(Kingdom realm) => realm?.GetEmpire()?.CoreKingdom ?? realm;

    internal static void Refresh()
    {
        _active = All.Where(pact => pact.Active).ToArray();
        _lastScan = -1d;
    }

    // 这一国历年的约，新的在前
    public static List<AudiencePact> Of(Kingdom realm) => realm == null ? new List<AudiencePact>() : All.Where(pact => pact.Involves(realm.id)).Reverse().ToList();

    public static void Add(AudiencePact pact)
    {
        All.Add(pact);
        // 太多时丢最早了结的
        while (All.Count > Rules.pacts_most && All.Find(old => !old.Active) is { } oldest) All.Remove(oldest);
        Refresh();
        AudienceBook.Touch();
    }

    // ───────── 约束 ─────────
    // 两国之间在行的约；帝国治下的照朝廷的约
    public static AudiencePact Between(Kingdom a, Kingdom b)
    {
        AudiencePact[] active = _active;
        if (active.Length == 0 || a == null || b == null) return null;
        long one = a.id, two = b.id, oneCore = Core(a).id, twoCore = Core(b).id;
        foreach (AudiencePact pact in active)
            if (pact.Active && (Joins(pact, one, two) || Joins(pact, oneCore, twoCore))) return pact;
        return null;
    }

    private static bool Joins(AudiencePact pact, long a, long b) => pact.host == a && pact.from == b || pact.host == b && pact.from == a;

    // attacker 因约不能打 target。恶极了、兵力又远胜的不在此限：它敢背约
    public static bool Binds(Kingdom attacker, Kingdom target)
    {
        if (_active.Length == 0 || Between(attacker, target) == null) return false;
        return DiplomacyLedger.Opinion(attacker, target) > Rules.renege_opinion || WarSituation.StrengthRatio(target, attacker) < Rules.renege_ratio;
    }

    // ───────── 后果 ─────────
    // 两国好感：在行的年年添，背约的扣一大笔、按年淡去
    public static int Opinion(long a, long b)
    {
        if (All.Count == 0) return 0;
        double sum = 0d, now = Now;
        foreach (AudiencePact pact in All)
            if (Joins(pact, a, b)) sum += Rules.PactOpinion(pact, now);
        return (int)Math.Round(sum);
    }

    // 一国的信用，算在别国肯不肯谈里：近年背过约的是负，守过约的是正
    public static int Trust(Kingdom realm) => realm == null ? 0 : Rules.Trust(All.Where(pact => pact.Involves(realm.id)), realm.id, Now);

    public static bool Faithless(Kingdom realm) => Trust(realm) < 0;

    // ───────── 每月履行 ─────────
    // 挂 WarReparationsSystem 的月度扫描
    public static void TryMonthlyScan()
    {
        if (_active.Length == 0 || World.world?.kingdoms == null) return;
        double now = Now;
        if (_lastScan >= 0d && now >= _lastScan && now - _lastScan < WorldPace.MonthSeconds) return;
        _lastScan = now;
        foreach (AudiencePact pact in _active) Watch(pact, now);
        if (!_active.Any(pact => !pact.Active)) return;
        Refresh();
        _lastScan = now;
        AudienceBook.Touch();
    }

    private static void Watch(AudiencePact pact, double now)
    {
        Kingdom host = Realm(pact.host), from = Realm(pact.from);
        if (host == null || from == null)
        {
            pact.over = now;
            return;
        }
        // 立约之后又开了仗：攻的一方背约
        War war = host.getWars().FirstOrDefault(item => item?.data != null && !item.hasEnded() && item.data.created_time > pact.at && item.isInWarWith(host, from));
        if (war != null)
        {
            Break(pact, war.isAttacker(host) ? host : from, war.isAttacker(host) ? from : host, "audience_log_broken", now);
            return;
        }
        foreach (AudienceClause clause in pact.clauses)
        {
            if (clause.id != "yearly") continue;
            Kingdom payer = clause.ours ? host : from, payee = clause.ours ? from : host;
            // 应付几期照立约那天数；往年欠的，库里有了钱哪个月都能补
            bool turn = AudienceRules.YearsIn(pact.at, now) > AudienceRules.YearsIn(pact.at, clause.last);
            int had = clause.paid;
            while (AudienceRules.Owed(clause, pact.at, now) > 0 && payer.GetTreasuryBalance() >= clause.money)
            {
                Rules.Pay(clause, clause.money);
                payer.SubMoney(clause.money, TreasuryCategory.Diplomacy);
                payee.AddMoney(clause.money, TreasuryCategory.Diplomacy);
            }
            if (!turn) continue;
            clause.last = now;
            // 又到一期，一期也没付出来：记一年欠，接连欠够了算背约。期满那天没有新的一期，不再记
            if (clause.paid > had || AudienceRules.YearsIn(pact.at, now) >= clause.years || AudienceRules.Owed(clause, pact.at, now) == 0 || Rules.Pay(clause, -1L) || clause.missed < Rules.unpaid_years) continue;
            Break(pact, payer, payee, "audience_log_unpaid", now);
            return;
        }
        if (now < pact.until) return;
        // 守到期满：攒下的好感并进两国情面，慢慢淡去。岁币没付清的，付了几成只得几成，欠的一方也不算守信
        float share = AudienceRules.PaidShare(pact);
        AudienceBook.Shift(host, from, (int)Math.Round(Rules.PactOpinion(pact, now) * share));
        pact.over = now;
        pact.kept = true;
        pact.arrears = share < 1f;
        TranslateHelper.LogEventOnly(string.Format(LM.Get(pact.arrears ? "audience_log_short" : "audience_log_kept"), pact.host_name, pact.from_name, pact.name), host);
    }

    private static void Break(AudiencePact pact, Kingdom breaker, Kingdom other, string key, double now)
    {
        pact.over = now;
        pact.breaker = breaker.id;
        Tell(string.Format(LM.Get(key), breaker.GetKingdomName(), other.GetKingdomName(), pact.name), breaker, other);
    }

    // 两国的史书各记一条，世界消息只发一条
    public static void Tell(string text, Kingdom one, Kingdom two)
    {
        TranslateHelper.LogEventMessage(text, one);
        if (two.IsEmpire()) two.GetEmpire().RecordHistory(directContent: text);
    }
}
