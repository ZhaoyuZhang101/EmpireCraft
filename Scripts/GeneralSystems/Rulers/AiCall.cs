#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Threading;

namespace EmpireCraft.Scripts.GeneralSystems;

// 问自己填的接口一次：发出、收话、记账(AI 执政、召见问对共用，花费算在同一份额度里)。
// 联网在后台线程；记账、额度只在主线程。只记缘由与状态码，回话、地址里可能带着密钥
public class AiCall
{
    public string Model = "";
    internal int World;
    internal ScribeWire Wire;
    // Posted：已经发出去了，断在半路也当花了钱算
    internal volatile bool Cancelled, Done, Posted;
    internal string Failed, Text = "", Finish = "";
    internal int Status;
    internal long Sent, Received, Cached, WorstSent, WorstReceived;
    internal (double sent, double received)? Price;
    internal double CachedPrice;
    internal AiBudgetKind Kind;
    private ScribeProvider _provider;
    // 召见问对的花费另记一笔
    internal virtual bool ForAudience => false;
    // 思考选「自动」时先略想一想再答(见 ScribeProvider.Thinking)
    internal virtual bool Ponders => false;
    // 几问可以同时在路上：额度只是被在途的占着时回 wait、等它们结了账再来，不当作用完
    internal virtual bool Waits => false;
    // 在途还没结账的(只在主线程碰)
    private static readonly List<AiCall> Flying = new();
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    public double Seconds => _watch.Elapsed.TotalSeconds;

    public static AiBudgetKind KindOf(ScribeProvider provider) =>
        provider.local ? AiBudgetKind.Free : provider.relay ? AiBudgetKind.Prepaid : ScribeSettings.Current.PriceOf(provider) != null ? AiBudgetKind.Money : AiBudgetKind.Tokens;

    // 剩下的额度够不够再问一次(照最多花的算)；同一份额度里在途的几问也照最多花的先占着
    private static bool Affords(ScribeProvider provider, long sent, int limit, List<AiCall> flying)
    {
        ScribeSettings settings = ScribeSettings.Current;
        (double sent, double received) price = settings.PriceOf(provider) ?? (0d, 0d);
        double cost = AiRulerRules.Cost(sent, limit, price.sent, price.received);
        long tokens = sent + limit;
        foreach (AiCall call in flying)
        {
            if (call.Price is { } paid) cost += AiRulerRules.Cost(call.WorstSent, call.WorstReceived, paid.sent, paid.received);
            tokens += call.WorstSent + call.WorstReceived;
        }
        return AiRulerRules.Affords(KindOf(provider), settings.ai_spent, provider.relay ? settings.relay_left : settings.ai_budget, settings.ai_tokens, settings.ai_token_budget, cost, tokens);
    }

    // 发出去；没发成的返回缘由：unset 没填全、unsafe 地址不加密、budget 额度不够、wait 等在途的结了账再来(见 Waits)
    internal string Launch(ScribeProvider provider, string system, string user, int limit, int idle)
    {
        ScribeSettings settings = ScribeSettings.Current;
        ScribeAccount account = settings.AccountOf(provider);
        Uri address = ScribeRules.Endpoint(account.url);
        if (!settings.ReadyOf(provider)) return "unset";
        if (!ScribeRules.Safe(address)) return "unsafe";
        Newtonsoft.Json.Linq.JObject plain = provider.plain, extra = provider.Thinking(settings.think, Ponders);
        // 想的也占回话的上限
        if (settings.think == "high" && extra != null && !ReferenceEquals(extra, plain)) limit = Math.Max(limit, ScribeArchive.Rules.deep_tokens);
        long sent = AiRulerRules.Tokens(system) + AiRulerRules.Tokens(user);
        AiBudgetKind kind = KindOf(provider);
        List<AiCall> flying = Waits ? Flying.FindAll(call => call.Kind == kind) : new List<AiCall>();
        if (!Affords(provider, sent, limit, flying)) return flying.Count > 0 ? "wait" : "budget";
        (Model, World, WorstSent, WorstReceived) = (account.model.Trim(), ScribeArchive.World, sent, limit);
        (Price, CachedPrice, Kind) = (settings.PriceOf(provider), settings.CachedPriceOf(provider), kind);
        _provider = provider;
        AiLedger.Opening(provider);
        Flying.Add(this);
        string key = account.key?.Trim() ?? "";
        ThreadPool.QueueUserWorkItem(_ => Run(address, key, system, user, limit, idle, extra, plain));
        return null;
    }

    private void Run(Uri address, string key, string system, string user, int limit, int idle,
        Newtonsoft.Json.Linq.JObject extra, Newtonsoft.Json.Linq.JObject plain)
    {
        try
        {
            Ask(address, key, system, user, limit, idle, extra);
            // 光想没答，字数就用完了：不让它想，再问一次
            if (Failed == "empty" && !Cancelled && plain != null && !ReferenceEquals(extra, plain))
            {
                Failed = null;
                Ask(address, key, system, user, limit, idle, plain);
            }
        }
        catch (Exception exception)
        {
            (Failed, Status) = ScribeWire.Explain(exception, Status);
            if (Kind == AiBudgetKind.Prepaid && !Cancelled) Failed = ScribeRelay.Reason(Failed, key, ScribeArchive.Rules.relay);
        }
        finally
        {
            Done = true;
        }
    }

    private void Ask(Uri address, string key, string system, string user, int limit, int idle, Newtonsoft.Json.Linq.JObject extra)
    {
        try
        {
            Post(address, key, AiRulerRules.Body(Model, system, user, limit, "max_tokens", extra), idle);
        }
        catch (Exception refused) when (!Cancelled && ScribeWire.StatusOf(refused) == 400)
        {
            (refused as WebException)?.Response?.Close();
            Post(address, key, AiRulerRules.Body(Model, system, user, limit, "max_completion_tokens", extra), idle);
        }
    }

    private void Post(Uri address, string key, string body, int idle)
    {
        // 不是边写边收，等整段回话，所以等回应的时限也放长
        Wire = new ScribeWire { Address = address, Key = key, Body = body, Connect = idle, Idle = idle, Posted = () => Posted = true };
        if (Cancelled) return;
        string reply = Wire.Run();
        Status = Wire.Status;
        if (Status >= 300)
        {
            Failed = "model";
            return;
        }
        (string text, long sent, long received, long cached) = AiRulerRules.Read(reply);
        Finish = AiRulerRules.Finish(reply);
        // 重问过的，两回都算钱
        (Text, Sent, Received, Cached) = (text, Sent + sent, Received + received, Cached + cached);
        if (Text.Trim().Length == 0) Failed = "empty";
    }

    // 回了话却认不出来：缘由记进日志。别的没办成的返回空
    internal string Trouble => Failed == null ? " " + AiRulerRules.Trouble(Text, Finish, Received) : "";

    // 停下：发出去了的照样记账。返回这一次的用量
    internal (long tokens, double cost) Abort()
    {
        Cancelled = true;
        (long, double) used = Charge();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                Wire?.Abort();
            }
            catch (Exception)
            {
                // 已经收完的中止不了，不要紧
            }
        });
        return used;
    }

    // 记账：接口报了用量的照报的记；发出去了没报的(停下、超时、断线)按最多的算；压根没办的(密钥错等)不记
    internal (long tokens, double cost) Charge()
    {
        Flying.Remove(this);
        if (Kind == AiBudgetKind.Prepaid && Failed == "money") ScribeRelay.Empty();
        bool reported = Sent + Received > 0;
        if (!reported && (!Posted || Failed is "key" or "money" or "model" or "busy" or "server" or "refused")) return (0L, 0d);
        long sent = reported ? Sent : WorstSent, received = reported ? Received : Text.Length > 0 ? AiRulerRules.Tokens(Text) : WorstReceived;
        ScribeSettings settings = ScribeSettings.Current;
        double cost = Price is { } price ? AiRulerRules.Cost(sent, Cached, received, price, CachedPrice) : 0d;
        settings.ai_cached += Cached;
        settings.ai_asks++;
        settings.ai_sent += sent;
        settings.ai_received += received;
        settings.ai_cost += cost;
        if (ForAudience)
        {
            settings.audience_asks++;
            settings.audience_cost += cost;
        }
        if (Kind == AiBudgetKind.Money) settings.ai_spent += cost;
        else if (Kind == AiBudgetKind.Prepaid) ScribeRelay.Spend(cost);
        else if (Kind == AiBudgetKind.Tokens) settings.ai_tokens += sent + received;
        AiLedger.Note(_provider, ruler: ForAudience ? 0d : cost, audience: ForAudience ? cost : 0d);
        ScribeSettings.Save();
        return (sent + received, cost);
    }
}
#endif
