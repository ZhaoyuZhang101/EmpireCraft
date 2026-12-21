#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 在问的一次
public sealed class AiRulerAsk : AiCall
{
    // 大事才先想一遍：想的字也照写回的价算，比答的多出几倍
    internal bool Grave;
    internal override bool Ponders => Grave;
    internal override bool Waits => true;
    public AiRulerSeat Seat;
    public string Cause = "", About = "", Provider = "";
    // 在路上时，同一家接口还答着别国的
    internal bool Shared;
}

// AI 执政：把指定的国家交给自己填的接口来当君主(用户 2026-12-16)。
//   · 只管交给它的国；到了年头问一次，被宣战、换君主、丢都城、有奏议等批时加问；
//   · 各国各问各的，不等别国答完；本机跑的、同时问两国就嫌忙的接口，一次只问一国(见 Crowded)；
//   · 只能从清单里挑(见 AiRuler.json)，办之前照游戏规则核过(见 AiRulerActs)；
//   · 花费有总额度，再问一次可能超出的就不问、自动收回；
//   · 联网在后台线程，回话落在主线程；没有回话的让回现有规则(见 AiRulerBook.Reserves)，明年再问；换了世界、停下的不照办。
public static class AiRuler
{
    private const double Year = 60d;
    private static int _month = -1;
    // 还有没有到了时候没问的：到了新的一月、有一国答完了，就再看一遍
    private static bool _due;
    // 在问的，一国至多一问
    private static readonly List<AiRulerAsk> Asks = new();

    public static bool Busy => Asks.Count > 0;
    public static AiRulerAsk AskOf(AiRulerSeat seat) => Asks.Find(ask => ask.Seat == seat);
    public static bool Thinking(AiRulerSeat seat) => AskOf(seat) != null;
    private static AiRulerRules Rules => AiRulerBook.Rules;

    // ───────── 交出与收回 ─────────
    public static int Serving => AiRulerBook.Seats.Count(seat => seat.active);

    public static AiRulerSeat Entrust(Kingdom realm, AiRulerSeat terms)
    {
        double now = World.world.getCurWorldTime();
        AiRulerSeat seat = AiRulerBook.Of(realm) ?? new AiRulerSeat { kingdom = realm.id, active = false };
        if (!seat.active && Serving >= Rules.most_realms) return null;
        (seat.person, seat.provider, seat.powers, seat.interval, seat.most, seat.spend, seat.freedom, seat.detail) =
            (terms.person, terms.provider, terms.powers.ToList(), terms.interval, terms.most, terms.spend, terms.freedom, terms.detail);
        (seat.mark_asks, seat.mark_cost, seat.mark_tokens) = (seat.asks, seat.cost, seat.tokens);
        (seat.mind, seat.council, seat.omens, seat.edicts, seat.story, seat.retinue) = (terms.mind, terms.council, terms.omens, terms.edicts, terms.story, terms.retinue);
        seat.name = realm.GetKingdomName();
        seat.active = true;
        seat.stopped = seat.failed = "";
        seat.since = seat.next_at = now;
        seat.asked_at = -1d;
        seat.pending = "start";
        Remember(seat, realm);
        AiRulerBook.Add(seat);
        _month = -1;
        LogService.LogInfo($"[EmpireCraft][AI执政] {seat.name} 交给 AI");
        return seat;
    }

    // 收回：往后照现有规则走，历年决策留着看
    public static void Recall(AiRulerSeat seat, string why = "")
    {
        Stop(seat);
        seat.active = false;
        seat.stopped = why;
        seat.pending = seat.pending_name = "";
        seat.sworn = -1L;
        AiRulerBook.Touch();
    }

    public static void RecallAll()
    {
        foreach (AiRulerSeat seat in AiRulerBook.Seats.Where(seat => seat.active).ToList()) Recall(seat);
    }

    // 眼下就问(没有回话时再问一次)
    public static void AskNow(AiRulerSeat seat)
    {
        if (!seat.active || Thinking(seat)) return;
        (string cause, string about) = seat.pending.Length > 0 ? (seat.pending, seat.pending_name) : ("asked", "");
        if (Crowded(seat) || !Begin(seat, cause, about)) Queue(seat, cause, about);
    }

    // 眼下问不了的排着，前头的答完了就轮到它
    private static void Queue(AiRulerSeat seat, string cause, string about)
    {
        if (seat.pending.Length == 0) Pend(seat, cause, about);
        seat.asked_at = -1d;
        AiRulerBook.Touch();
    }

    // 它那家接口一次只答得了一问，眼下正答着别国的
    private static bool Crowded(AiRulerSeat seat) =>
        ProviderOf(seat) is var provider && HistoryScribe.OneByOne(provider) && Asks.Exists(ask => ask.Provider == provider.id);

    // ───────── 额度 ─────────
    public static ScribeProvider ProviderOf(AiRulerSeat seat) =>
        ScribeArchive.Rules.providers.Find(item => item.id == seat?.provider) ?? ScribeSettings.Current.Provider;

    public static AiBudgetKind KindOf(ScribeProvider provider) => AiCall.KindOf(provider);

    // 修史、执政、问对一起从头数
    public static void ResetUsage()
    {
        ScribeSettings settings = ScribeSettings.Current;
        settings.ai_spent = settings.ai_cost = settings.audience_cost = settings.scribe_cost = 0d;
        settings.ai_tokens = settings.ai_sent = settings.ai_received = settings.ai_cached = settings.sent = settings.received = 0L;
        settings.ai_asks = settings.audience_asks = settings.annals = settings.lives = 0;
        AiLedger.Clear();
        ScribeSettings.Save();
        AiRulerBook.Touch();
    }

    // ───────── 每帧 ─────────
    public static void Tick()
    {
        UI.Components.EdictHerald.Update();
        UI.Components.AiRulerMap.Tick();
        UI.Components.AiRealmPanel.Tick();
        AiRulerOmens.Hook();
        Collect();
        AiRulerAudience.Tick();
        if (AiRulerBook.Seats.Count == 0 || World.world?.kingdoms == null || BackgroundSave.Busy) return;
        int month = (int)(World.world.getCurWorldTime() / HelperFunc.WorldPace.MonthSeconds);
        if (month != _month) Month(month);
        if (_due) Next();
    }

    private static void Month(int month)
    {
        _month = month;
        _due = true;
        foreach (AiRulerSeat seat in AiRulerBook.Seats.ToList())
        {
            Kingdom realm = AiRulerBook.RealmOf(seat);
            if (realm == null)
            {
                Stop(seat);
                AiRulerBook.Remove(seat);
                continue;
            }
            if (!seat.active) continue;
            // 生气：先记这一月的事(要看上月的战事、城池，在 Watch 记新的之前)
            AiRulerLife.Month(seat, realm);
            Watch(seat, realm);
            // 失城、得城、罢兵、盟国被攻也另议，放手那挡半年一议；AI 下的军令读档后照旧挂上(见 AiRulerReach)
            AiRulerReach.Month(seat, realm);
            AiRulerCourse.Month(seat, realm);
            AiRulerTally.Month(seat, realm);
        }
    }

    // 到了时候的各问各的，一帧发一国(写国情要把这一国走一遍)。加问的先问，再按到期先后
    private static void Next()
    {
        double now = World.world.getCurWorldTime();
        AiRulerSeat next = AiRulerBook.Seats.Where(seat => seat.active && !Thinking(seat) && (Urgent(seat, now) || now >= seat.next_at) && !Crowded(seat) && AiRulerBook.RealmOf(seat) != null)
            .OrderByDescending(seat => seat.pending.Length > 0).ThenBy(seat => seat.next_at).FirstOrDefault();
        if (next == null)
        {
            _due = false;
            return;
        }
        (string cause, string about) = next.pending.Length > 0 ? (next.pending, next.pending_name) : ("year", "");
        if (Begin(next, cause, about)) return;
        // 额度被在途的占着：等一国答完再看
        Queue(next, cause, about);
        _due = false;
    }

    private static bool Urgent(AiRulerSeat seat, double now) => seat.pending.Length > 0 && (seat.asked_at < 0d ||
        now - seat.asked_at >= (seat.pending switch { "court" => Rules.court_gap_months, "charge" => Rules.lively.talk_gap_months, _ => Rules.extra_gap_months }) * HelperFunc.WorldPace.MonthSeconds);

    // 换君主、丢都城、被宣战；奏议等批由朝议那头记(见 AiRulerBook.HoldsMemorial)
    private static void Watch(AiRulerSeat seat, Kingdom realm)
    {
        long oldRuler = seat.ruler, oldCapital = seat.capital;
        List<long> oldWars = seat.wars;
        Remember(seat, realm);
        PersonView ruler = realm.RulerPerson();
        if (oldRuler >= 0 && ruler.Alive && ruler.Id != oldRuler) Pend(seat, "throne", ruler.Name);
        if (oldCapital >= 0 && seat.capital != oldCapital)
        {
            City lost = World.world.cities.get(oldCapital);
            if (lost?.data == null || lost.isRekt() || lost.kingdom != realm) Pend(seat, "capital", lost?.data != null ? lost.GetCityName() : "");
        }
        // 建号称帝(以前称的、还没议过的也算)：当下议定国号，先前改过名号的年限不作数；没问成的隔一年再议
        if (seat.pending.Length == 0 && seat.Holds("name") && realm.IsEmpire() && realm.GetEmpire().data.id is var founded && founded != seat.named &&
            !(seat.last.TryGetValue("founded", out double asked) && World.world.getCurWorldTime() - asked < Year))
        {
            seat.last["founded"] = World.world.getCurWorldTime();
            seat.last.Remove("realm_name");
            Pend(seat, "founded", realm.GetKingdomFullName());
        }
        foreach (War war in realm.getWars())
            if (war?.data != null && !war.hasEnded() && war.main_defender == realm && war.main_attacker?.data != null && !oldWars.Contains(war.data.id))
                Pend(seat, "attacked", war.main_attacker.GetKingdomName());
        // 存亡关头：死战、求和还是归附，当下就问；同一场仗隔几年才再问
        if ((seat.Holds("war") || seat.Holds("diplomacy")) && SurrenderSystem.Peril(realm) is { } peril &&
            !(seat.last.TryGetValue("peril" + peril.data.id, out double at) && World.world.getCurWorldTime() - at < Rules.peril_gap_years * Year))
        {
            seat.last["peril" + peril.data.id] = World.world.getCurWorldTime();
            Pend(seat, "peril", (peril.main_attacker == realm ? peril.main_defender : peril.main_attacker).GetKingdomName());
        }
    }

    internal static void Pend(AiRulerSeat seat, string cause, string name)
    {
        seat.pending = cause;
        seat.pending_name = name ?? "";
    }

    private static void Remember(AiRulerSeat seat, Kingdom realm)
    {
        PersonView ruler = realm.RulerPerson();
        if (ruler.Alive && ruler.Id >= 0) seat.ruler = ruler.Id;
        seat.capital = realm.capital?.data?.id ?? seat.capital;
        seat.wars = realm.getWars().Where(war => war?.data != null && !war.hasEnded()).Select(war => war.data.id).ToList();
    }

    // ───────── 发问 ─────────
    // 额度被在途的几问占着、要等等的返回假
    private static bool Begin(AiRulerSeat seat, string cause, string about)
    {
        Kingdom realm = AiRulerBook.RealmOf(seat);
        if (realm == null) return true;
        double now = World.world.getCurWorldTime();
        seat.asked_at = now;
        seat.next_at = cause is "year" or "start" ? now + Math.Max(1, seat.interval) * Year
            : Math.Max(seat.next_at, now + Rules.extra_gap_months * HelperFunc.WorldPace.MonthSeconds);
        seat.pending = seat.pending_name = "";
        ScribeProvider provider = ProviderOf(seat);
        AiRulerLife.Prepare(seat, realm);
        string system = Rules.SystemText(seat.person, ScribeSettings.Current.Language, AiRulerNames.FlagParts() + "\n" + AiRulerLife.System),
            user = AiRulerBrief.Text(seat, realm, string.Format(AiRulerRules.Of(Rules.causes, cause), about), cause);
        var ask = new AiRulerAsk { Seat = seat, Cause = cause, About = about, Provider = provider.id, Grave = Rules.ponder.Contains(cause) || !AiRulerCourse.Running(seat.plan) };
        string refused = ask.Launch(provider, system, user, Rules.Detail(seat.detail).tokens, Rules.idle_seconds);
        if (refused == "wait") return false;
        if (refused == "budget")
        {
            // 用完了：同样要花钱的这几国都收回
            AiBudgetKind kind = KindOf(provider);
            foreach (AiRulerSeat other in AiRulerBook.Seats.Where(other => other.active && KindOf(ProviderOf(other)) == kind).ToList()) Recall(other, "budget");
            EventRecorder.Record(null, LM.Get("ai_ruler_budget_out"), default(PersonView), realm);
            return true;
        }
        if (refused != null)
        {
            Fail(seat, refused, 0);
            return true;
        }
        foreach (AiRulerAsk other in Asks.Where(other => other.Provider == ask.Provider)) other.Shared = ask.Shared = true;
        Asks.Add(ask);
        AiRulerBook.Touch();
        return true;
    }

    // 停下这一国在问的：这回不办，到时再问
    public static void Stop(AiRulerSeat seat)
    {
        AiRulerAsk ask = AskOf(seat);
        if (ask == null) return;
        Asks.Remove(ask);
        _due = true;
        Charge(seat, ask.Abort());
        AiRulerBook.Touch();
    }

    // 一回至多动用国库几成
    internal static long PurseOf(AiRulerSeat seat, Kingdom realm) => Math.Max(0L, (long)realm.GetMoney()) * Rules.Spend(seat.spend) / 10L;

    // ───────── 收话 ─────────
    private static void Collect()
    {
        // 一帧收一国：照办要动世界
        while (Asks.Find(ask => ask.World != ScribeArchive.World) is { } stale) Stop(stale.Seat);
        if (Asks.Count == 0 || BackgroundSave.Busy || Asks.Find(one => one.Done) is not { } ask) return;
        Asks.Remove(ask);
        _due = true;
        AiRulerSeat seat = ask.Seat;
        (long tokens, double cost) used = ask.Charge();
        Charge(seat, used);
        if (ask.Failed == "busy" && ask.Shared && seat.active)
        {
            // 不是它坏了，是同时问得多了：往后这家一次问一国，这一问重新排上
            HistoryScribe.TakeTurns(ask.Provider);
            Queue(seat, ask.Cause, ask.About);
            return;
        }
        Kingdom realm = AiRulerBook.RealmOf(seat);
        if (realm == null || !seat.active) return;
        AiRulerReply reply = ask.Failed == null ? Rules.Parse(ask.Text, seat.most, seat.detail) : null;
        if (reply == null)
        {
            Fail(seat, ask.Failed ?? "garbled", ask.Status, ask.Trouble);
            return;
        }
        seat.failed = "";
        seat.failed_status = 0;
        if (ask.Cause == "founded" && realm.IsEmpire()) seat.named = realm.GetEmpire().data.id;
        double now = World.world.getCurWorldTime();
        string era = AiRulerBrief.YearText(realm);
        if (reply.Strategy.Length > 0 && reply.Strategy != seat.strategy) (seat.strategy, seat.strategy_era, seat.strategy_at) = (reply.Strategy, era, now);
        if (reply.Plan != null) AiRulerCourse.Adopt(seat, realm, reply.Plan);
        var made = new AiRulerDecision
        {
            at = now, year = Date.getCurrentYear(), era = era, cause = ask.Cause, title = reply.Title, reason = reply.Reason, model = ask.Model,
            situation = AiRulerBrief.Situation(realm), cities = WarSituation.SideCities(realm), army = WarSituation.SideWarriors(realm), money = realm.GetMoney(), heart = AiRulerBrief.Heart(realm),
            sent = ask.Sent, cached = ask.Cached, received = ask.Received, cost = used.cost
        };
        // 眼下等批的这件它看过了：没批的交还朝廷自决
        AiRulerBook.Seen(seat, realm);
        AiRulerActs.Purse = PurseOf(seat, realm);
        // 办不成的不占件数，由后头备着的补上；举国归附了就到此为止
        foreach (AiRulerOrder order in reply.Orders)
        {
            if (made.deeds.Count(deed => deed.done) >= Rules.Most(seat.most) || AiRulerBook.RealmOf(seat) == null) break;
            made.deeds.Add(AiRulerActs.Do(seat, order, realm));
        }
        AiRulerActs.Purse = null;
        AiRulerWorks.TellPosts(realm, made.deeds);
        AiRulerLife.Apply(seat, realm, ask.Cause, reply, made);
        seat.decisions.Add(made);
        seat.made = Math.Max(seat.made + 1, seat.decisions.Count);
        if (seat.decisions.Count > Rules.keep_decisions) seat.decisions.RemoveRange(0, seat.decisions.Count - Rules.keep_decisions);
        if (made.title.Length > 0 && made.deeds.Exists(deed => deed.done))
            EventRecorder.Record(realm.IsEmpire() ? realm.GetEmpire() : null, string.Format(LM.Get("ai_ruler_history"), realm.GetKingdomFullName(), made.title),
                default(PersonView), realm);
        AiRulerBook.Touch();
    }

    // 换挡：一回几件、动用几成跟着放权走，之后仍可单独调
    public static void Regear(AiRulerSeat seat, int freedom, int detail)
    {
        if (freedom != AiRulerRules.Level(seat.freedom, Rules.freedoms.Count)) (seat.most, seat.spend) = (Rules.Freedom(freedom).acts, Rules.Freedom(freedom).spend);
        (seat.freedom, seat.detail) = (freedom, detail);
        (seat.mark_asks, seat.mark_cost, seat.mark_tokens) = (seat.asks, seat.cost, seat.tokens);
    }

    // 一问约花多少：问过几回的照它自己的平均，刚换挡、没问过的照这一挡大约的收发量估。不花钱的两样都是 0
    public static (double cost, long tokens) Each(AiRulerSeat seat)
    {
        ScribeProvider provider = ProviderOf(seat);
        int asks = seat.asks - seat.mark_asks;
        if (KindOf(provider) == AiBudgetKind.Free) return (0d, 0L);
        if (asks >= 3) return ((seat.cost - seat.mark_cost) / asks, (seat.tokens - seat.mark_tokens) / asks);
        AiRulerDetail detail = Rules.Detail(seat.detail);
        int summon = Rules.Freedom(seat.freedom).summon;
        long start = AiRulerRules.Tokens(Rules.SystemText(seat.person, ScribeSettings.Current.Language, "")), reads = detail.reads + summon * Rules.summon_reads, writes = detail.writes + summon * Rules.summon_writes;
        (double sent, double received) price = ScribeSettings.Current.PriceOf(provider) ?? (0d, 0d);
        return (AiRulerRules.Cost(reads, writes, price.sent, price.received) + AiRulerRules.Cost(start, 0L, ScribeSettings.Current.CachedPriceOf(provider), 0d), start + reads + writes);
    }

    private static void Fail(AiRulerSeat seat, string why, int status, string trouble = "")
    {
        seat.failed = why;
        seat.failed_status = status;
        AiRulerBook.Touch();
        // 只记缘由与状态码：回话、地址里可能带着密钥
        LogService.LogInfo($"[EmpireCraft][AI执政] {seat.name} 没有回话: {why} {status}{trouble}");
    }

    private static void Charge(AiRulerSeat seat, (long tokens, double cost) used)
    {
        if (used.tokens == 0L) return;
        seat.asks++;
        seat.tokens += used.tokens;
        seat.cost += used.cost;
    }
}
#endif
