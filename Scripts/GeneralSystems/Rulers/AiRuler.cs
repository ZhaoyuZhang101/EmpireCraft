#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 在问的一次
public sealed class AiRulerAsk
{
    public AiRulerSeat Seat;
    public string Cause = "", Model = "";
    internal int World;
    internal HttpWebRequest Request;
    // Posted：已经发出去了，断在半路也当花了钱算
    internal volatile bool Cancelled, Done, Posted;
    internal string Failed, Text = "";
    internal int Status;
    internal long Sent, Received, WorstSent, WorstReceived;
    internal (double sent, double received)? Price;
    internal AiBudgetKind Kind;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    public double Seconds => _watch.Elapsed.TotalSeconds;
}

// AI 执政：把指定的国家交给自己填的接口来当君主(用户 2026-12-16)。
//   · 只管交给它的国；到了年头问一次，被宣战、换君主、丢都城、有奏议等批时加问，同一时候只问一国；
//   · 只能从清单里挑(见 AiRuler.json)，办之前照游戏规则核过(见 AiRulerActs)；
//   · 花费有总额度，再问一次可能超出的就不问、自动收回；
//   · 联网在后台线程，回话落在主线程；没有回话的让回现有规则(见 AiRulerBook.Reserves)，明年再问；换了世界、停下的不照办。
public static class AiRuler
{
    private const double Year = 60d;
    private static int _month = -1;

    public static AiRulerAsk Ask { get; private set; }
    public static bool Thinking(AiRulerSeat seat) => Ask != null && Ask.Seat == seat;
    private static AiRulerRules Rules => AiRulerBook.Rules;

    // ───────── 交出与收回 ─────────
    public static int Serving => AiRulerBook.Seats.Count(seat => seat.active);

    public static AiRulerSeat Entrust(Kingdom realm, AiRulerSeat terms)
    {
        double now = World.world.getCurWorldTime();
        AiRulerSeat seat = AiRulerBook.Of(realm) ?? new AiRulerSeat { kingdom = realm.id, active = false };
        if (!seat.active && Serving >= Rules.most_realms) return null;
        (seat.person, seat.provider, seat.powers, seat.interval) = (terms.person, terms.provider, terms.powers.ToList(), terms.interval);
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
        if (Thinking(seat)) Stop();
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
        if (seat.active && Ask == null) Begin(seat, "asked", "");
    }

    // ───────── 额度 ─────────
    public static ScribeProvider ProviderOf(AiRulerSeat seat) =>
        ScribeArchive.Rules.providers.Find(item => item.id == seat?.provider) ?? ScribeSettings.Current.Provider;

    public static AiBudgetKind KindOf(ScribeProvider provider) =>
        provider.local ? AiBudgetKind.Free : ScribeSettings.Current.PriceOf(provider) != null ? AiBudgetKind.Money : AiBudgetKind.Tokens;

    private static bool Affords(ScribeProvider provider, long sent)
    {
        ScribeSettings settings = ScribeSettings.Current;
        (double sent, double received) price = settings.PriceOf(provider) ?? (0d, 0d);
        return AiRulerRules.Affords(KindOf(provider), settings.ai_spent, settings.ai_budget, settings.ai_tokens, settings.ai_token_budget,
            AiRulerRules.Cost(sent, Rules.max_tokens, price.sent, price.received), sent + Rules.max_tokens);
    }

    public static void ResetUsage()
    {
        ScribeSettings settings = ScribeSettings.Current;
        settings.ai_spent = 0d;
        settings.ai_tokens = settings.ai_sent = settings.ai_received = 0L;
        settings.ai_asks = 0;
        ScribeSettings.Save();
        AiRulerBook.Touch();
    }

    // ───────── 每帧 ─────────
    public static void Tick()
    {
        if (Ask != null) Collect();
        if (AiRulerBook.Seats.Count == 0 || World.world?.kingdoms == null || BackgroundSave.Busy) return;
        int month = (int)(World.world.getCurWorldTime() / Date.getMonthTime());
        if (month == _month) return;
        _month = month;
        foreach (AiRulerSeat seat in AiRulerBook.Seats.ToList())
        {
            Kingdom realm = AiRulerBook.RealmOf(seat);
            if (realm == null)
            {
                if (Thinking(seat)) Stop();
                AiRulerBook.Remove(seat);
                continue;
            }
            if (seat.active) Watch(seat, realm);
        }
        if (Ask != null) return;
        // 加问的先问，再按到期先后
        double now = World.world.getCurWorldTime();
        AiRulerSeat next = AiRulerBook.Seats.Where(seat => seat.active && (Urgent(seat, now) || now >= seat.next_at))
            .OrderByDescending(seat => seat.pending.Length > 0).ThenBy(seat => seat.next_at).FirstOrDefault();
        if (next != null) Begin(next, next.pending.Length > 0 ? next.pending : "year", next.pending_name);
    }

    private static bool Urgent(AiRulerSeat seat, double now) => seat.pending.Length > 0 && (seat.asked_at < 0d ||
        now - seat.asked_at >= (seat.pending == "court" ? Rules.court_gap_months : Rules.extra_gap_months) * Date.getMonthTime());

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
        foreach (War war in realm.getWars())
            if (war?.data != null && !war.hasEnded() && war.main_defender == realm && war.main_attacker?.data != null && !oldWars.Contains(war.data.id))
                Pend(seat, "attacked", war.main_attacker.GetKingdomName());
    }

    private static void Pend(AiRulerSeat seat, string cause, string name)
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
    private static void Begin(AiRulerSeat seat, string cause, string about)
    {
        Kingdom realm = AiRulerBook.RealmOf(seat);
        if (realm == null) return;
        double now = World.world.getCurWorldTime();
        seat.asked_at = now;
        seat.next_at = cause is "year" or "start" ? now + Math.Max(1, seat.interval) * Year
            : Math.Max(seat.next_at, now + Rules.extra_gap_months * Date.getMonthTime());
        seat.pending = seat.pending_name = "";
        ScribeSettings settings = ScribeSettings.Current;
        ScribeProvider provider = ProviderOf(seat);
        ScribeAccount account = settings.AccountOf(provider);
        Uri address = ScribeRules.Endpoint(account.url);
        if (!settings.ReadyOf(provider) || !ScribeRules.Safe(address))
        {
            Fail(seat, settings.ReadyOf(provider) ? "unsafe" : "unset", 0);
            return;
        }
        string system = Rules.SystemText(seat.person, settings.Language),
            user = AiRulerBrief.Text(seat, realm, string.Format(AiRulerRules.Of(Rules.causes, cause), about));
        long sent = AiRulerRules.Tokens(system) + AiRulerRules.Tokens(user);
        if (!Affords(provider, sent))
        {
            // 用完了：同样要花钱的这几国都收回
            AiBudgetKind kind = KindOf(provider);
            foreach (AiRulerSeat other in AiRulerBook.Seats.Where(other => other.active && KindOf(ProviderOf(other)) == kind).ToList()) Recall(other, "budget");
            EventRecorder.Record(null, LM.Get("ai_ruler_budget_out"), default(PersonView), realm);
            return;
        }
        var ask = new AiRulerAsk
        {
            Seat = seat, Cause = cause, Model = account.model.Trim(), World = ScribeArchive.World, WorstSent = sent, WorstReceived = Rules.max_tokens,
            Price = settings.PriceOf(provider), Kind = KindOf(provider)
        };
        string key = account.key?.Trim() ?? "";
        int limit = Rules.max_tokens, idle = Rules.idle_seconds;
        Ask = ask;
        AiRulerBook.Touch();
        ThreadPool.QueueUserWorkItem(_ => Run(ask, address, key, system, user, limit, idle));
    }

    // 停下：这回不办，到时再问
    public static void Stop()
    {
        AiRulerAsk ask = Ask;
        if (ask == null) return;
        ask.Cancelled = true;
        Ask = null;
        Charge(ask);
        AiRulerBook.Touch();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                ask.Request?.Abort();
            }
            catch (Exception)
            {
                // 已经收完的中止不了，不要紧
            }
        });
    }

    private static void Run(AiRulerAsk ask, Uri address, string key, string system, string user, int limit, int idle)
    {
        try
        {
            try
            {
                Post(ask, address, key, AiRulerRules.Body(ask.Model, system, user, limit), idle);
            }
            catch (WebException refused) when (!ask.Cancelled && refused.Response is HttpWebResponse { StatusCode: HttpStatusCode.BadRequest })
            {
                refused.Response.Close();
                Post(ask, address, key, AiRulerRules.Body(ask.Model, system, user, limit, "max_completion_tokens"), idle);
            }
        }
        catch (Exception exception)
        {
            (ask.Failed, ask.Status) = HistoryScribe.Explain(exception, ask.Status);
        }
        finally
        {
            ask.Done = true;
        }
    }

    private static void Post(AiRulerAsk ask, Uri address, string key, string body, int idle)
    {
        // 不是边写边收，等整段回话，所以等回应的时限也放长
        HttpWebRequest request = HistoryScribe.Prepare(address, key, idle, idle);
        ask.Request = request;
        if (ask.Cancelled) return;
        HistoryScribe.Send(request, body);
        ask.Posted = true;
        using var response = (HttpWebResponse)request.GetResponse();
        ask.Status = (int)response.StatusCode;
        if (ask.Status >= 300)
        {
            ask.Failed = "model";
            return;
        }
        using var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8);
        (ask.Text, ask.Sent, ask.Received) = AiRulerRules.Read(reader.ReadToEnd());
        if (ask.Text.Trim().Length == 0) ask.Failed = "empty";
    }

    // ───────── 收话 ─────────
    private static void Collect()
    {
        AiRulerAsk ask = Ask;
        if (ask.World != ScribeArchive.World)
        {
            Stop();
            return;
        }
        if (!ask.Done || BackgroundSave.Busy) return;
        Ask = null;
        Charge(ask);
        AiRulerSeat seat = ask.Seat;
        Kingdom realm = AiRulerBook.RealmOf(seat);
        if (realm == null || !seat.active) return;
        AiRulerReply reply = ask.Failed == null ? Rules.Parse(ask.Text) : null;
        if (reply == null)
        {
            Fail(seat, ask.Failed ?? "garbled", ask.Status);
            return;
        }
        seat.failed = "";
        seat.failed_status = 0;
        double now = World.world.getCurWorldTime();
        string era = AiRulerBrief.YearText(realm);
        if (reply.Strategy.Length > 0 && reply.Strategy != seat.strategy) (seat.strategy, seat.strategy_era, seat.strategy_at) = (reply.Strategy, era, now);
        var made = new AiRulerDecision
        {
            at = now, year = Date.getCurrentYear(), era = era, cause = ask.Cause, title = reply.Title, reason = reply.Reason, model = ask.Model,
            cities = WarSituation.SideCities(realm), army = WarSituation.SideWarriors(realm), money = realm.GetMoney(), heart = AiRulerBrief.Heart(realm)
        };
        // 眼下等批的这件它看过了：没批的交还朝廷自决
        AiRulerBook.Seen(seat, realm);
        foreach (AiRulerOrder order in reply.Orders) made.deeds.Add(AiRulerActs.Do(seat, order, realm));
        seat.decisions.Add(made);
        if (seat.decisions.Count > Rules.keep_decisions) seat.decisions.RemoveRange(0, seat.decisions.Count - Rules.keep_decisions);
        if (made.title.Length > 0 && made.deeds.Exists(deed => deed.done))
            EventRecorder.Record(realm.IsEmpire() ? realm.GetEmpire() : null, string.Format(LM.Get("ai_ruler_history"), realm.GetKingdomFullName(), made.title),
                default(PersonView), realm);
        AiRulerBook.Touch();
    }

    private static void Fail(AiRulerSeat seat, string why, int status)
    {
        seat.failed = why;
        seat.failed_status = status;
        AiRulerBook.Touch();
        // 只记缘由与状态码：回话、地址里可能带着密钥
        LogService.LogInfo($"[EmpireCraft][AI执政] {seat.name} 没有回话: {why} {status}");
    }

    // 记账：接口报了用量的照报的记；发出去了没报的(停下、超时、断线)按最多的算；压根没办的(密钥错等)不记
    private static void Charge(AiRulerAsk ask)
    {
        bool reported = ask.Sent + ask.Received > 0;
        if (!reported && (!ask.Posted || ask.Failed is "key" or "money" or "model" or "busy" or "server" or "refused")) return;
        long sent = reported ? ask.Sent : ask.WorstSent,
            received = reported ? ask.Received : ask.Text.Length > 0 ? AiRulerRules.Tokens(ask.Text) : ask.WorstReceived;
        ScribeSettings settings = ScribeSettings.Current;
        double cost = ask.Price is { } price ? AiRulerRules.Cost(sent, received, price.sent, price.received) : 0d;
        settings.ai_asks++;
        settings.ai_sent += sent;
        settings.ai_received += received;
        if (ask.Kind == AiBudgetKind.Money) settings.ai_spent += cost;
        else if (ask.Kind == AiBudgetKind.Tokens) settings.ai_tokens += sent + received;
        ask.Seat.asks++;
        ask.Seat.tokens += sent + received;
        ask.Seat.cost += cost;
        ScribeSettings.Save();
    }

    // ───────── 余额 ─────────
    // 接口账上的真实余额：只有给了查询地址的才有，点了才查。null = 没查过，"" = 没查到
    public static string Balance { get; private set; }
    public static bool BalanceBusy { get; private set; }

    public static void ForgetBalance() => Balance = null;

    public static void CheckBalance()
    {
        ScribeProvider provider = ScribeSettings.Current.Provider;
        string key = ScribeSettings.Current.AccountOf(provider).key?.Trim() ?? "";
        if (BalanceBusy || provider.balance.Length == 0 || key.Length == 0 || !Uri.TryCreate(provider.balance, UriKind.Absolute, out Uri address) ||
            !ScribeRules.Safe(address)) return;
        BalanceBusy = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string found = "";
            try
            {
                using var response = (HttpWebResponse)HistoryScribe.Prepare(address, key, 20, 20).GetResponse();
                using var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8);
                if (JObject.Parse(reader.ReadToEnd())["balance_infos"] is JArray { Count: > 0 } infos)
                    found = ((string)infos[0]["currency"] == "USD" ? "$ " : "¥ ") + AiRulerRules.Tidy((string)infos[0]["total_balance"], 16);
            }
            catch (Exception)
            {
                // 查不到不要紧，界面写"没查到"
            }
            Balance = found;
            BalanceBusy = false;
        });
    }
}
#endif
