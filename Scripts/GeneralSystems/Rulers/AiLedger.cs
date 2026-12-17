using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一家接口的账：上回查到的余额，和那之后自己照单价记下、还没跟余额对过的花费
public sealed class AiTab
{
    // -1 = 没查过
    public double left = -1d;
    public double scribe, ruler, audience;
    // 密钥的末几位：换了密钥是另一本账
    public string tail = "";

    [JsonIgnore] public double Noted => scribe + ruler + audience;
}

// 对账的尺度(Scribe.json 的 settle)
public sealed class AiSettleRules
{
    // 记够这么多元才对：余额只写到分，数目太小对不准
    public double from = 0.05d;
    // 余额实际少的是自己记的几倍才算数。少于 low 多半是那头还没扣完，等下回一起对；多过 high 是这把密钥别处也在用
    public double low = 0.2d, high = 3d;
    // 用过之后隔多少秒才查一回；刚用完的先等 quiet 秒，让那头扣完
    public int seconds = 120, quiet = 15;

    // 余额少了 drop、自己记了 noted：moved 往后从这回的余额算起，ratio 记的那些照几成改
    public (bool moved, double ratio) Judge(double drop, double noted)
    {
        // 余额多了是充了值；自己没记却少了是别处用的
        if (drop < 0d || noted <= 0d) return (true, 1d);
        if (noted < from || drop < noted * low) return (false, 1d);
        return (true, drop > noted * high ? 1d : drop / noted);
    }
}

#if !EC_SERVER
// 花了多少以账上的真余额为准(用户 2026-12-17 "这个充的钱应该完全相同才对""官方的 deepseek 的 api 不是能直接看到余额嘛")：
//   · 每问一次先照单价记下，分在修史、执政、问对三样里；
//   · 过一阵查一回余额，实际少了多少，就把这一段记的照比例改成那么多。调价、节假日、没报用量的都这样找平；
//   · 充值那一路的余额由 ScribeRelay 查，自己配置的由这里查(只有给了查询地址的那几家)。没处查的只照单价算。
// 联网在后台，落账在主线程(Tick，由 HistoryScribe.Tick 叫)。密钥不进日志
public static class AiLedger
{
    // 查之前记到哪儿：查的工夫里又记下的留给下一回
    internal sealed class Mark
    {
        internal ScribeProvider Provider;
        internal AiTab Tab;
        internal double Scribe, Ruler, Audience;
    }

    private sealed class Work
    {
        public Mark Mark;
        public string Shown = "";
        // 元以外的只显示，不拿来对账
        public double? Left;
        public volatile bool Done;
    }

    private static readonly Dictionary<string, (string shown, DateTime at)> Asked = new();
    private static readonly HashSet<string> Stale = new();
    private static Work _work;
    private static DateTime _noted = DateTime.MinValue;

    private static AiSettleRules Rules => ScribeArchive.Rules.settle;
    public static bool Busy => _work != null;

    private static string KeyOf(ScribeProvider provider) => ScribeSettings.Current.AccountOf(provider).key?.Trim() ?? "";

    private static AiTab TabOf(ScribeProvider provider)
    {
        string key = KeyOf(provider), tail = key.Substring(Math.Max(0, key.Length - 6));
        var tabs = ScribeSettings.Current.tabs;
        if (tabs.TryGetValue(provider.id, out AiTab tab) && tab != null && tab.tail == tail) return tab;
        return tabs[provider.id] = new AiTab { tail = tail };
    }

    // 有没有处查余额。自己配置的：填的地址得和查余额的是同一家——地址改成了别家的，密钥不能发到这家来
    public static bool Checks(ScribeProvider provider) => provider.relay || provider.balance.Length > 0 && Uri.TryCreate(provider.balance, UriKind.Absolute, out Uri bank) &&
        ScribeRules.Endpoint(ScribeSettings.Current.AccountOf(provider).url) is { } home && string.Equals(home.Host, bank.Host, StringComparison.OrdinalIgnoreCase);

    // 要发问了：还不知道余额的先查一次，这一问的钱才对得上
    internal static void Opening(ScribeProvider provider)
    {
        if (!provider.relay && Checks(provider) && TabOf(provider).left < 0d) Stale.Add(provider.id);
    }

    // 照单价记下一笔
    internal static void Note(ScribeProvider provider, double scribe = 0d, double ruler = 0d, double audience = 0d)
    {
        if (provider == null || !Checks(provider) || scribe + ruler + audience <= 0d) return;
        AiTab tab = TabOf(provider);
        tab.scribe += scribe;
        tab.ruler += ruler;
        tab.audience += audience;
        if (provider.relay) return;
        Stale.Add(provider.id);
        _noted = DateTime.UtcNow;
    }

    // 刚用过的等一等；一直在用的，隔久了也查
    private static bool Waits(ScribeProvider provider) => TabOf(provider).left >= 0d && (DateTime.UtcNow - _noted).TotalSeconds < Rules.quiet &&
        Asked.TryGetValue(provider.id, out var last) && (DateTime.UtcNow - last.at).TotalSeconds < Rules.seconds * 3;

    internal static Mark Take(ScribeProvider provider)
    {
        AiTab tab = TabOf(provider);
        return new Mark { Provider = provider, Tab = tab, Scribe = tab.scribe, Ruler = tab.ruler, Audience = tab.audience };
    }

    // 查到余额 left 了：拿实际少的改自己记的
    internal static void Settle(Mark mark, double left)
    {
        // 查的工夫里换了密钥、重新计过数的不算
        if (mark == null || !ReferenceEquals(TabOf(mark.Provider), mark.Tab)) return;
        AiTab tab = mark.Tab;
        double more = 0d;
        if (tab.left >= 0d)
        {
            (bool moved, double ratio) = Rules.Judge(Math.Round(tab.left - left, 6), mark.Scribe + mark.Ruler + mark.Audience);
            if (!moved) return;
            more = ratio - 1d;
        }
        tab.left = left;
        tab.scribe -= mark.Scribe;
        tab.ruler -= mark.Ruler;
        tab.audience -= mark.Audience;
        if (more == 0d) return;
        ScribeSettings settings = ScribeSettings.Current;
        double asks = (mark.Ruler + mark.Audience) * more;
        settings.scribe_cost = Math.Max(0d, settings.scribe_cost + mark.Scribe * more);
        settings.ai_cost = Math.Max(0d, settings.ai_cost + asks);
        settings.audience_cost = Math.Max(0d, settings.audience_cost + mark.Audience * more);
        if (AiCall.KindOf(mark.Provider) == AiBudgetKind.Money) settings.ai_spent = Math.Max(0d, settings.ai_spent + asks);
    }

    // 2026-12-17 以前一律照高峰价记，空闲时段的多记了一倍。充值的头一回查到余额，拿中转记的总用量 used 把旧账改准，只改一回；
    // 自己配置的没处查以前花了多少，旧账不动
    internal static bool Mended => ScribeSettings.Current.ledger > 0;

    internal static void Mend(double used)
    {
        ScribeSettings settings = ScribeSettings.Current;
        if (Mended) return;
        settings.ledger = 1;
        // 也用过自己配置的：执政、问对里扣掉那一份，修史分不出是谁的，不动
        bool mixed = settings.ai_spent > 0d || settings.ai_tokens > 0L;
        double asks = settings.ai_cost - settings.ai_spent, noted = asks + (mixed ? 0d : settings.scribe_cost);
        // 旧账只会多记，至多一倍有余；别的多半是重新计过数、换过电脑，比不得
        double ratio = noted < Rules.from ? 1d : used / noted;
        if (ratio is < 0.4d or >= 1d) return;
        double fresh = settings.ai_spent + asks * ratio;
        if (settings.ai_cost > 0d) settings.audience_cost *= fresh / settings.ai_cost;
        settings.ai_cost = fresh;
        if (!mixed) settings.scribe_cost *= ratio;
    }

    // 重新计数：对了一半的也不要了
    internal static void Clear()
    {
        ScribeSettings.Current.tabs.Clear();
        ScribeSettings.Current.ledger = 1;
    }

    // ───────── 自己配置的那几家 ─────────
    // 账上余额怎么写：null = 没查过，"" = 没查到
    public static string Shown(ScribeProvider provider) => Asked.TryGetValue(provider.id, out var last) ? last.shown : null;

    public static void Forget(ScribeProvider provider) => Asked.Remove(provider.id);

    // gap：离上回不到这么多秒就不查
    public static void Refresh(ScribeProvider provider, int gap = 0)
    {
        string key = KeyOf(provider);
        if (Busy || provider.relay || !Checks(provider) || key.Length == 0 || Asked.TryGetValue(provider.id, out var last) && (DateTime.UtcNow - last.at).TotalSeconds < gap ||
            !Uri.TryCreate(provider.balance, UriKind.Absolute, out Uri address) || !ScribeRules.Safe(address)) return;
        Stale.Remove(provider.id);
        Asked[provider.id] = (Shown(provider), DateTime.UtcNow);
        Work work = _work = new Work { Mark = Take(provider) };
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                (work.Shown, work.Left) = Read(new ScribeWire { Address = address, Key = key }.Run());
            }
            catch (Exception)
            {
                // 查不到不要紧，界面写"没查到"，用过之后再查
            }
            finally
            {
                work.Done = true;
            }
        });
    }

    internal static (string shown, double? left) Read(string body)
    {
        if (JObject.Parse(body)["balance_infos"] is not JArray { Count: > 0 } infos) return ("", null);
        bool dollars = (string)infos[0]["currency"] == "USD";
        string total = AiRulerRules.Tidy((string)infos[0]["total_balance"], 16);
        return ((dollars ? "$ " : "¥ ") + total, !dollars && double.TryParse(total, NumberStyles.Float, CultureInfo.InvariantCulture, out double left) ? left : null);
    }

    internal static void Tick()
    {
        if (_work == null && Stale.Count > 0)
            foreach (ScribeProvider provider in ScribeArchive.Rules.providers)
            {
                if (!Stale.Contains(provider.id)) continue;
                // 密钥清掉了的不查
                if (KeyOf(provider).Length == 0) Stale.Remove(provider.id);
                else if (!Waits(provider)) Refresh(provider, Rules.seconds);
                if (Busy) break;
            }
        if (_work is not { Done: true } work) return;
        _work = null;
        string id = work.Mark.Provider.id;
        // 查的工夫里换了密钥：这个余额是别人的
        if (!ReferenceEquals(TabOf(work.Mark.Provider), work.Mark.Tab)) return;
        // 没查到的还写上回的
        if (work.Shown.Length > 0 || string.IsNullOrEmpty(Shown(work.Mark.Provider))) Asked[id] = (work.Shown, DateTime.UtcNow);
        if (work.Left is { } left)
        {
            Settle(work.Mark, left);
            ScribeSettings.Save();
        }
        HistoryScribe.Touch();
    }
}
#endif
