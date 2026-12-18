using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using NeoModLoader.services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 充值这一路的数目(Scribe.json 的 relay)
public sealed class RelayRules
{
    // 凭订单号领密钥的地址、查余额的地址、充值页
    public string redeem = "", usage = "", shop = "";
    // 支持模组开发的几成、收款平台抽的几成；sample 是界面上举例的数目
    public float support = 0.01f, channel = 0.06f, sample = 10f;
    // 中转那头一元合多少额度
    public double quota_per_yuan = 500000d;
    // 余额少于这么多元算将尽；密钥被拒时余额也少于它，就当是用尽了
    public double low = 1d;
    // 用过之后隔多少秒才对一回账：中转那头限着次数，查得太勤一概不理(429)
    public int recheck_seconds = 120;
    // 刚付的款爱发电要一阵才入账(中转回 pending)：隔多少秒自动再贴、连头一回至多贴几回
    public int pending_seconds = 30, pending_tries = 10;
    // 各做一次大约几元，用来估还能做多少
    public double per_scribe = 0.028d, per_ruler = 0.07d, per_audience = 0.02d;

    // 订单号全是数字。全角数字当半角，看不见的格式字符去掉；整段去掉空格、横线就是一串数字的照收，
    // 夹着别的字(「订单号：」、连下单时间几行一起复制)的取头一串够长的数字；找不到的返回空
    public static string Order(string text)
    {
        var plain = new StringBuilder();
        foreach (char letter in text ?? "")
        {
            if (letter is >= '０' and <= '９') plain.Append((char)('0' + (letter - '０')));
            else if (char.GetUnicodeCategory(letter) != UnicodeCategory.Format) plain.Append(letter);
        }
        string all = plain.ToString(), order = new(all.Where(letter => !char.IsWhiteSpace(letter) && letter != '-').ToArray());
        if (IsOrder(order)) return order;
        for (int at = 0; at < all.Length;)
        {
            int end = at;
            while (end < all.Length && all[end] is >= '0' and <= '9') end++;
            if (end > at && IsOrder(all.Substring(at, end - at))) return all.Substring(at, end - at);
            at = Math.Max(end, at + 1);
        }
        return "";
    }

    private static bool IsOrder(string order) => order.Length is >= 16 and <= 40 && order.All(letter => letter is >= '0' and <= '9');

    // 中转查过不办时说的缘由(relay_service.py 回的 error) → 界面上的说法，即 relay_failed_ 后面那截
    public static string Refusal(string said)
    {
        string error;
        try
        {
            error = (string)JObject.Parse(said ?? "")["error"] ?? "";
        }
        catch (Exception)
        {
            error = "";
        }
        return error switch
        {
            // 早先的中转把早于开通的也叫 order：这头已核过是一串数字，那头还说不是，就是太早
            "order" or "early" => "order_early",
            "unpaid" => "order_unpaid",
            "pending" => "order_pending",
            "other plan" => "order_plan",
            "nothing paid" or "too little" => "order_free",
            _ => "order"
        };
    }

    // 余额回话；认不出的返回空
    public RelayBalance Read(string text)
    {
        try
        {
            if (JObject.Parse(text ?? "")["data"] is not JObject data || data["total_available"] == null || quota_per_yuan <= 0d) return null;
            return new RelayBalance
            {
                Left = Math.Max(0d, (double)data["total_available"] / quota_per_yuan),
                Total = Math.Max(0d, (double?)data["total_granted"] / quota_per_yuan ?? 0d), Until = (long?)data["expires_at"] ?? 0L
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    // 领密钥的回话；没有的返回空
    public static string Key(string text)
    {
        try
        {
            return ((string)JObject.Parse(text ?? "")["key"])?.Trim() ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    // 余额写到分：只舍不入，用掉半分也看得出少了
    public static double Shown(double left) => Math.Floor(left * 100d + 1e-6) / 100d;

    // 还能做几次，往整里说
    public static int Times(double left, double each)
    {
        if (each <= 0d || left <= 0d) return 0;
        int times = (int)Math.Min(1000000d, left / each);
        return times >= 100 ? times / 10 * 10 : times;
    }
}

public sealed class RelayBalance
{
    public double Left, Total;
    // 到期的时刻(Unix 秒)；0 = 不到期
    public long Until;
    public bool Expired => Until > 0 && Until <= DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}

#if !EC_SERVER
// 充值：在收款平台付款后贴上订单号，中转核实了发回一把限额的密钥，往后与自己填的密钥一样用。
//   · 同一笔订单只加一次额度，重贴拿回同一把，换电脑也能用；已有密钥时连它一起送去，新额度并进去；
//   · 余额以中转报的为准，两次查询之间照用量先扣着；
//   · 联网在后台，落账在主线程(Tick，由 HistoryScribe.Tick 叫)。订单号、密钥不进日志
public static class ScribeRelay
{
    private sealed class Work
    {
        public string Order = "", Key = "", Failed;
        public int Status;
        public RelayBalance Balance;
        public AiLedger.Mark Mark;
        // 密钥领到手了：往后余额没查着，也算开通
        public bool Claimed;
        public volatile bool Done;
    }

    private const int Timeout = 20;
    private static Work _work;
    private static DateTime _asked = DateTime.MinValue;

    public static RelayRules Rules => ScribeArchive.Rules.relay;
    // 没填地址的就是没开张，界面上不出现
    public static ScribeProvider Provider => ScribeArchive.Rules.providers.Find(item => item.relay && ScribeRules.Endpoint(item.url) != null);
    public static bool Open => Provider != null;
    public static bool Busy => _work != null;
    public static bool Redeeming => _work is { Order.Length: > 0 };
    // 没办成的缘由：order 开头的是订单号不对(说法见 relay_failed_*，order_format 是这头就认不出)，其余见 ScribeRules.Failure
    public static string Failed { get; private set; }
    public static int FailedStatus { get; private set; }
    public static bool OrderFailed => Failed != null && Failed.StartsWith("order", StringComparison.Ordinal);
    // 开通(领到密钥)过几回：界面凭它知道核对办成了，翻到余额那一面
    public static int Claims { get; private set; }
    // 爱发电还没入账、等着到点自动再贴的单号；空 = 没有。重新贴单号就作罢
    private static string _pending = "";
    private static int _pendingTries;
    private static DateTime _pendingAt;
    public static bool Waiting => _pending.Length > 0;

    public static ScribeAccount Account => ScribeSettings.Current.AccountOf(Provider);

    public static void Forget()
    {
        Failed = null;
        FailedStatus = 0;
    }

    // 凭订单号开通；写得不像订单号的不发
    public static bool Redeem(string text)
    {
        if (Busy || !Open) return false;
        Forget();
        _pending = "";
        string order = RelayRules.Order(text);
        if (order.Length == 0)
        {
            Failed = "order_format";
            HistoryScribe.Touch();
            return false;
        }
        Start(new Work { Order = order, Key = Account.key?.Trim() ?? "" });
        return true;
    }

    // 查余额。gap：离上回不到这么多秒就不查
    public static void Refresh(int gap = 0)
    {
        if (Busy || !Open || string.IsNullOrWhiteSpace(Account.key) || (DateTime.UtcNow - _asked).TotalSeconds < gap) return;
        Forget();
        Start(new Work { Key = Account.key.Trim() });
    }

    private static void Start(Work work)
    {
        _work = work;
        _asked = DateTime.UtcNow;
        HistoryScribe.Touch();
        RelayRules rules = Rules;
        work.Mark = AiLedger.Take(Provider);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (work.Order.Length > 0)
                {
                    work.Key = Claim(rules, work.Order, work.Key);
                    work.Claimed = true;
                }
                work.Balance = Ask(rules, work.Key);
                if (work.Balance == null && work.Order.Length == 0) work.Failed = "server";
            }
            catch (Exception exception)
            {
                (work.Failed, work.Status) = ScribeWire.Explain(exception);
            }
            finally
            {
                work.Done = true;
            }
        });
    }

    private static Uri Address(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri address) && ScribeRules.Safe(address)) return address;
        throw new WebException("unsafe", WebExceptionStatus.ConnectFailure);
    }

    private static string Claim(RelayRules rules, string order, string key)
    {
        string body = new JObject { ["order"] = order, ["key"] = key }.ToString(Formatting.None);
        var wire = new ScribeWire { Address = Address(rules.redeem), Body = body, Connect = Timeout, Idle = Timeout };
        string made;
        try
        {
            made = RelayRules.Key(wire.Run());
        }
        catch (Exception exception) when (ScribeWire.StatusOf(exception) is 400 or 404)
        {
            // 404 是中转查过不办，照它说的缘由；400 是这头发得不对，不怪订单号
            int status = ScribeWire.StatusOf(exception);
            (exception as WebException)?.Response?.Close();
            throw new ScribeWireException(status == 404 ? RelayRules.Refusal(wire.Said) : "server", status);
        }
        return made.Length > 0 ? made : throw new InvalidDataException("no key");
    }

    private static RelayBalance Ask(RelayRules rules, string key) =>
        rules.Read(new ScribeWire { Address = Address(rules.usage), Key = key, Connect = Timeout, Idle = Timeout }.Run());

    // 额度用尽时中转多半报"密钥不对"：再查一次余额，分清是用尽了还是真不对。在后台线程里叫
    internal static string Reason(string why, string key, RelayRules rules)
    {
        if (why is not ("key" or "refused" or "busy")) return why;
        try
        {
            return Ask(rules, key) is { } balance && (balance.Expired || balance.Left < rules.low) ? "money" : why;
        }
        catch (Exception)
        {
            return why;
        }
    }

    // 用了这么多元：先从余额里扣着，随后向中转对账
    internal static void Spend(double cost)
    {
        ScribeSettings settings = ScribeSettings.Current;
        if (settings.relay_left >= 0d) settings.relay_left = Math.Max(0d, settings.relay_left - cost);
        _stale = true;
    }

    // 中转说用尽了
    internal static void Empty()
    {
        ScribeSettings.Current.relay_left = 0d;
        _stale = true;
    }

    private static bool _stale;
    // 旧账还没改准的，开了游戏就查一回
    private static bool _mend = true;

    internal static void Tick()
    {
        if (_mend && Open)
        {
            _mend = false;
            if (!AiLedger.Mended && !string.IsNullOrWhiteSpace(Account.key)) _stale = true;
        }
        if (_stale && !Busy && Open && (DateTime.UtcNow - _asked).TotalSeconds >= Rules.recheck_seconds)
        {
            _stale = false;
            Refresh();
        }
        if (_pending.Length > 0 && !Busy && Open && DateTime.UtcNow >= _pendingAt)
            Start(new Work { Order = _pending, Key = Account.key?.Trim() ?? "" });
        if (_work is not { Done: true } work) return;
        _work = null;
        // 爱发电还没入账：过一阵自动再贴；贴了这么多回还没有，多半号码不对。等着的时候查得太勤也接着等
        if (work.Order.Length > 0 && !work.Claimed && (work.Failed == "order_pending" || work.Failed == "busy" && work.Order == _pending))
        {
            if (work.Order != _pending) (_pending, _pendingTries) = (work.Order, 0);
            if (++_pendingTries >= Rules.pending_tries) (_pending, work.Failed) = ("", "order");
            else (_pendingAt, work.Failed) = (DateTime.UtcNow.AddSeconds(Math.Max(0, Rules.pending_seconds)), "order_pending");
        }
        else if (work.Order.Length > 0) _pending = "";
        ScribeSettings settings = ScribeSettings.Current;
        // 只是查得勤了：余额照自己扣的算着，不当出错，过一阵再查
        bool waits = work.Failed == "busy" && (work.Claimed || work.Order.Length == 0 && settings.relay_left >= 0d);
        if (waits) _stale = true;
        Failed = waits ? null : work.Failed;
        FailedStatus = waits ? 0 : work.Status;
        if (work.Claimed)
        {
            // 换回自己配置时还用原来那家
            if (!settings.Provider.relay) settings.own_provider = settings.Provider.id;
            Account.key = work.Key;
            settings.relay_tail = work.Order.Substring(work.Order.Length - 4);
            settings.relay_left = -1d;
            settings.provider = Provider.id;
            Claims++;
        }
        // 查的工夫里换过密钥的不落
        if (work.Balance is { } balance && work.Key == Account.key?.Trim())
        {
            (settings.relay_left, settings.relay_total, settings.relay_until) = (balance.Expired ? 0d : balance.Left, balance.Total, balance.Until);
            if (balance.Total > 0d) AiLedger.Mend(balance.Total - balance.Left);
            if (!balance.Expired) AiLedger.Settle(work.Mark, balance.Left);
        }
        if (Failed != null) LogService.LogInfo($"[EmpireCraft][充值] 没办成: {Failed} {FailedStatus}");
        ScribeSettings.Save();
        HistoryScribe.Touch();
    }

    public static string Until(long at) => at <= 0 ? "" : DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
#endif
