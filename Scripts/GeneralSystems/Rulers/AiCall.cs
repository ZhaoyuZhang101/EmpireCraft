#if !EC_SERVER
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace EmpireCraft.Scripts.GeneralSystems;

// 问自己填的接口一次：发出、收话、记账(AI 执政、召见问对共用，花费算在同一份额度里)。
// 联网在后台线程；记账、额度只在主线程。只记缘由与状态码，回话、地址里可能带着密钥
public class AiCall
{
    public string Model = "";
    internal int World;
    internal HttpWebRequest Request;
    // Posted：已经发出去了，断在半路也当花了钱算
    internal volatile bool Cancelled, Done, Posted;
    internal string Failed, Text = "";
    internal int Status;
    internal long Sent, Received, WorstSent, WorstReceived;
    internal (double sent, double received)? Price;
    internal AiBudgetKind Kind;
    // 召见问对的花费另记一笔
    internal virtual bool ForAudience => false;
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    public double Seconds => _watch.Elapsed.TotalSeconds;

    public static AiBudgetKind KindOf(ScribeProvider provider) =>
        provider.local ? AiBudgetKind.Free : provider.relay ? AiBudgetKind.Prepaid : ScribeSettings.Current.PriceOf(provider) != null ? AiBudgetKind.Money : AiBudgetKind.Tokens;

    // 剩下的额度够不够再问一次(照最多花的算)
    private static bool Affords(ScribeProvider provider, long sent, int limit)
    {
        ScribeSettings settings = ScribeSettings.Current;
        (double sent, double received) price = settings.PriceOf(provider) ?? (0d, 0d);
        return AiRulerRules.Affords(KindOf(provider), settings.ai_spent, provider.relay ? settings.relay_left : settings.ai_budget, settings.ai_tokens, settings.ai_token_budget,
            AiRulerRules.Cost(sent, limit, price.sent, price.received), sent + limit);
    }

    // 发出去；没发成的返回缘由：unset 没填全、unsafe 地址不加密、budget 额度不够
    internal string Launch(ScribeProvider provider, string system, string user, int limit, int idle)
    {
        ScribeSettings settings = ScribeSettings.Current;
        ScribeAccount account = settings.AccountOf(provider);
        Uri address = ScribeRules.Endpoint(account.url);
        if (!settings.ReadyOf(provider)) return "unset";
        if (!ScribeRules.Safe(address)) return "unsafe";
        long sent = AiRulerRules.Tokens(system) + AiRulerRules.Tokens(user);
        if (!Affords(provider, sent, limit)) return "budget";
        (Model, World, WorstSent, WorstReceived) = (account.model.Trim(), ScribeArchive.World, sent, limit);
        (Price, Kind) = (settings.PriceOf(provider), KindOf(provider));
        string key = account.key?.Trim() ?? "";
        ThreadPool.QueueUserWorkItem(_ => Run(address, key, system, user, limit, idle));
        return null;
    }

    private void Run(Uri address, string key, string system, string user, int limit, int idle)
    {
        try
        {
            try
            {
                Post(address, key, AiRulerRules.Body(Model, system, user, limit), idle);
            }
            catch (WebException refused) when (!Cancelled && refused.Response is HttpWebResponse { StatusCode: HttpStatusCode.BadRequest })
            {
                refused.Response.Close();
                Post(address, key, AiRulerRules.Body(Model, system, user, limit, "max_completion_tokens"), idle);
            }
        }
        catch (Exception exception)
        {
            (Failed, Status) = HistoryScribe.Explain(exception, Status);
            if (Kind == AiBudgetKind.Prepaid && !Cancelled) Failed = ScribeRelay.Reason(Failed, key, ScribeArchive.Rules.relay);
        }
        finally
        {
            Done = true;
        }
    }

    private void Post(Uri address, string key, string body, int idle)
    {
        // 不是边写边收，等整段回话，所以等回应的时限也放长
        HttpWebRequest request = HistoryScribe.Prepare(address, key, idle, idle);
        Request = request;
        if (Cancelled) return;
        HistoryScribe.Send(request, body);
        Posted = true;
        using var response = (HttpWebResponse)request.GetResponse();
        Status = (int)response.StatusCode;
        if (Status >= 300)
        {
            Failed = "model";
            return;
        }
        using var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8);
        (Text, Sent, Received) = AiRulerRules.Read(reader.ReadToEnd());
        if (Text.Trim().Length == 0) Failed = "empty";
    }

    // 停下：发出去了的照样记账。返回这一次的用量
    internal (long tokens, double cost) Abort()
    {
        Cancelled = true;
        (long, double) used = Charge();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                Request?.Abort();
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
        if (Kind == AiBudgetKind.Prepaid && Failed == "money") ScribeRelay.Empty();
        bool reported = Sent + Received > 0;
        if (!reported && (!Posted || Failed is "key" or "money" or "model" or "busy" or "server" or "refused")) return (0L, 0d);
        long sent = reported ? Sent : WorstSent, received = reported ? Received : Text.Length > 0 ? AiRulerRules.Tokens(Text) : WorstReceived;
        ScribeSettings settings = ScribeSettings.Current;
        double cost = Price is { } price ? AiRulerRules.Cost(sent, received, price.sent, price.received) : 0d;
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
        ScribeSettings.Save();
        return (sent + received, cost);
    }
}
#endif
