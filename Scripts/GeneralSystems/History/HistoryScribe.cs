#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using EmpireCraft.Scripts.Diagnostics;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一家接口填的地址、模型、密钥
public sealed class ScribeAccount
{
    public string url = "", model = "", key = "";
    // 自己填的单价(每百万 token 多少元)；-1 = 没填，用预设的
    public float price_in = -1f, price_out = -1f;
}

// 史官的设置，单独存在 mods_config/EmpireCraft.scribe.json：
//   · 不放进模组设置文件——那份会拷给核心(见 CoreHost.CopyConfig)，密钥只留在本机这一个文件里；
//   · 密钥一家一把，换接口时不会把这家的发给那家；不进存档、不进日志、不随问题反馈上传
public sealed class ScribeSettings
{
    public string provider = "deepseek", style = "classical", length = "middle", language = "auto";
    // 召见问对单独挑的那家；空 = 随上面选中的
    public string audience_provider = "";
    // 自己配置那一路选的是哪家：从充值换回来时还用它
    public string own_provider = "";
    public Dictionary<string, ScribeAccount> accounts = new();
    // 用量：修史、立传篇数，发出、写回的字数
    public int annals, lives;
    public long sent, received;
    // 修史立传大约花了多少元(知道单价才记)
    public double scribe_cost;
    // AI 执政(见 AiRuler)：各国共用的总额度与已用。知道单价的按元，不知道的按 token
    public float ai_budget = 5f;
    public double ai_spent;
    public long ai_token_budget = 1000000, ai_tokens;
    public int ai_asks;
    public long ai_sent, ai_received;
    // 执政、问对一共花了多少元；其中问对的次数与花费。-1 = 旧设置里没记，从 ai_spent 接着算
    public double ai_cost = -1d, audience_cost;
    public int audience_asks;
    // 充值那一路(见 ScribeRelay)：余额、总额(元)、到期(Unix 秒)、订单尾号。余额 -1 = 没查过
    public double relay_left = -1d, relay_total;
    public long relay_until;
    public string relay_tail = "";

    private static ScribeSettings _current;
    private static string FilePath => Path.Combine(ModClass.ModsConfigFolder(), "EmpireCraft.scribe.json");

    public static ScribeSettings Current
    {
        get
        {
            if (_current != null) return _current;
            try
            {
                if (File.Exists(FilePath)) _current = JsonConvert.DeserializeObject<ScribeSettings>(File.ReadAllText(FilePath));
            }
            catch (Exception)
            {
                // 内容里有密钥，出错信息可能带上原文，不写进日志
                LogService.LogWarning("[EmpireCraft][史官] 设置读取失败，按没填过处理");
            }
            _current ??= new ScribeSettings();
            _current.accounts ??= new Dictionary<string, ScribeAccount>();
            if (_current.ai_cost < 0d) _current.ai_cost = _current.ai_spent;
            return _current;
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(ModClass.ModsConfigFolder());
            string fresh = FilePath + ".new";
            File.WriteAllText(fresh, JsonConvert.SerializeObject(Current, Formatting.Indented));
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(fresh, FilePath);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][史官] 设置没存成: {exception.GetType().Name}");
        }
    }

    [JsonIgnore] public ScribeProvider Provider => Listed(provider) ?? Own;

    // 单子上有、开着张的那家
    // 充值的要开通过才算选上：没开通却记着它的，照旧用自己配置的那家
    private ScribeProvider Listed(string id) => ScribeArchive.Rules.providers.Find(item => item.id == id &&
        (!item.relay || ScribeRelay.Open && !string.IsNullOrWhiteSpace(AccountOf(item).key)));

    // 自己配置那一路眼下的一家；那家没了(手机上不列本机的)用头一家
    [JsonIgnore] public ScribeProvider Own => (Listed(provider) is { relay: false } now ? now : Listed(own_provider)) ??
                                              ScribeArchive.Rules.providers.Find(item => !item.relay) ?? new ScribeProvider { id = "custom" };

    // 眼下选的这家；没改过的用预设
    [JsonIgnore] public ScribeAccount Account => AccountOf(Provider);

    public ScribeAccount AccountOf(ScribeProvider preset)
    {
        if (accounts.TryGetValue(preset.id, out ScribeAccount account) && account != null)
        {
            // 充值那一路的地址、模型随模组走，不留旧的
            if (preset.relay) (account.url, account.model) = (preset.url, preset.model);
            return account;
        }
        return accounts[preset.id] = new ScribeAccount { url = preset.url, model = preset.model };
    }

    // 这家的单价；不知道的返回空。预设单价只认预设的那个模型，换了模型要自己填
    public (double sent, double received)? PriceOf(ScribeProvider preset)
    {
        if (preset.local) return (0d, 0d);
        ScribeAccount account = AccountOf(preset);
        if (account.price_in >= 0f && account.price_out >= 0f) return (account.price_in, account.price_out);
        return preset.price_out > 0f && string.Equals(account.model?.Trim(), preset.model, StringComparison.OrdinalIgnoreCase)
            ? (preset.price_in, preset.price_out) : null;
    }

    // 填全了：地址、模型都有，联网的还要密钥(自填的可以不要)
    [JsonIgnore] public bool Ready => ReadyOf(Provider);

    // 该用哪一家：选中的；那家没填全就用填好了的头一家，都没有返回空。本机模型不用密钥，看着总是填好的，选中了才算
    [JsonIgnore] public ScribeProvider Chosen => Ready ? Provider : ScribeArchive.Rules.providers.Find(item => !item.local && ReadyOf(item));

    // 召见问对用哪一家：单独挑了、又填好了的就用它，不然照旧
    [JsonIgnore] public ScribeProvider ChosenForAudience =>
        ScribeArchive.Rules.providers.Find(item => item.id == audience_provider && ReadyOf(item)) ?? Chosen;

    public bool ReadyOf(ScribeProvider preset)
    {
        ScribeAccount account = AccountOf(preset);
        return ScribeRules.Endpoint(account.url) != null && !string.IsNullOrWhiteSpace(account.model) &&
               (preset.local || preset.id == "custom" || !string.IsNullOrWhiteSpace(account.key));
    }

    // 随游戏：简、繁之外都写英文
    [JsonIgnore] public string Language
    {
        get
        {
            if (language != "auto") return language;
            string game = LocalizedTextManager.instance?.language ?? "cz";
            return game is "cz" or "ch" ? game : "en";
        }
    }
}

// 在写的一篇
public sealed class ScribeJob
{
    public ScribeSource Source;
    public string Title = "", Style = "";
    public bool Test;
    internal int World;
    internal readonly StringBuilder Written = new();
    internal HttpWebRequest Request;
    internal volatile bool Cancelled, Done;
    internal string Failed;
    internal int Status;
    internal long Sent, SentTokens;
    internal (double sent, double received)? Price;
    internal bool Relay;
    private readonly Stopwatch _watch = Stopwatch.StartNew();

    public double Seconds => _watch.Elapsed.TotalSeconds;

    // 已写出来的
    public string Text
    {
        get
        {
            lock (Written) return Written.ToString();
        }
    }
}

// 史官执笔：把史料发给玩家自己填的写作接口，边写边收。
//   · 只在点了之后才发，一次一篇，绝不自己写；
//   · 联网在后台线程，收稿落在主线程(Tick)；换了世界、停笔的不落稿；
//   · 不跟着跳转走：密钥只交给填的那个地址。
public static class HistoryScribe
{
    public static ScribeJob Job { get; private set; }
    // 上一次没写成的：哪一篇、缘由(见 ScribeRules.Failure)、状态码
    public static string FailedKey { get; private set; }
    public static string FailedWhy { get; private set; }
    public static int FailedStatus { get; private set; }
    // 试接口的结果：null 没试过
    public static bool? TestPassed { get; private set; }
    public static double TestSeconds { get; private set; }
    // 开写、写完、没写成时加一，界面据此重画
    public static int Revision { get; private set; }

    public static bool Busy => Job != null;
    public static bool Testing => Job is { Test: true };
    public static bool Writing(string key) => Job is { Test: false } && Job.Source.Key == key;

    // ───────── 连着写几篇 ─────────
    // 排着队的：一篇写完接着下一篇，仍是一次一篇；轮到时才备史料
    private static readonly Queue<(string key, string title, Func<ScribeSource> source)> Waiting = new();
    private static int _waitingWorld;
    // 这一趟共几篇、轮到第几篇；没有成批在写是 0
    public static int BatchTotal { get; private set; }
    public static int BatchAt => BatchTotal == 0 ? 0 : BatchTotal - Waiting.Count;
    public static bool Queued(string key) => Waiting.Any(item => item.key == key);

    public static bool WriteAll(IEnumerable<(string key, string title, Func<ScribeSource> source)> chapters)
    {
        if (Busy || !ScribeSettings.Current.Ready) return false;
        EndBatch();
        foreach ((string key, string title, Func<ScribeSource> source) chapter in chapters) Waiting.Enqueue(chapter);
        BatchTotal = Waiting.Count;
        _waitingWorld = ScribeArchive.World;
        Next();
        return Busy;
    }

    private static void Next()
    {
        while (!Busy && Waiting.Count > 0 && _waitingWorld == ScribeArchive.World)
        {
            (string key, string title, Func<ScribeSource> make) = Waiting.Dequeue();
            if (ScribeArchive.Get(key) != null) continue;
            ScribeSource source = make();
            if (source.Facts.Count > 0 && !Write(source, title)) break;
        }
        if (!Busy) EndBatch();
    }

    private static void EndBatch()
    {
        Waiting.Clear();
        BatchTotal = 0;
    }

    public static bool Write(ScribeSource source, string title)
    {
        ScribeSettings settings = ScribeSettings.Current;
        ScribeRules rules = ScribeArchive.Rules;
        return Begin(new ScribeJob { Source = source, Title = title, Style = settings.style },
            rules.SystemText(settings.style, settings.Language), rules.UserText(source, settings.length));
    }

    // 试一试：让它回一个字
    public static void Test()
    {
        TestPassed = null;
        Begin(new ScribeJob { Test = true, Source = new ScribeSource { Key = "test" } }, "Reply with the single word OK.", "OK");
    }

    // 地址、密钥改过，上回试的不作数
    public static void ForgetTest()
    {
        if (Testing) Stop();
        TestPassed = null;
        ClearFailure();
    }

    // 别处(充值)变了，叫盯着的界面重画
    internal static void Touch() => Revision++;

    public static void ClearFailure()
    {
        FailedKey = FailedWhy = null;
        FailedStatus = 0;
    }

    private static bool Begin(ScribeJob job, string system, string user)
    {
        if (Busy || !ScribeSettings.Current.Ready) return false;
        ScribeAccount account = ScribeSettings.Current.Account;
        ClearFailure();
        job.World = ScribeArchive.World;
        job.Sent = system.Length + user.Length;
        job.SentTokens = AiRulerRules.Tokens(system) + AiRulerRules.Tokens(user);
        job.Price = ScribeSettings.Current.PriceOf(ScribeSettings.Current.Provider);
        job.Relay = ScribeSettings.Current.Provider.relay;
        Job = job;
        Revision++;
        Uri address = ScribeRules.Endpoint(account.url);
        if (!ScribeRules.Safe(address))
        {
            job.Failed = "unsafe";
            job.Done = true;
            return true;
        }
        string key = account.key?.Trim() ?? "", body = ScribeRules.Body(account.model.Trim(), system, user);
        ScribeRules rules = ScribeArchive.Rules;
        ThreadPool.QueueUserWorkItem(_ => Run(job, address, key, body, rules));
        return true;
    }

    // 停笔：写了一半的不留，旧稿还在
    public static void Stop()
    {
        ScribeJob job = Job;
        if (job == null) return;
        job.Cancelled = true;
        Job = null;
        EndBatch();
        Revision++;
        // 中止可能要等那头应声，不占主线程
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                job.Request?.Abort();
            }
            catch (Exception)
            {
                // 已经收完的中止不了，不要紧
            }
        });
    }

    // ───────── 后台 ─────────
    // 修史、AI 执政、查余额共用的发送规矩：不跟着跳转走(密钥只交给填的那个地址)、有时限
    internal static HttpWebRequest Prepare(Uri address, string key, int connectSeconds, int idleSeconds, string accept = "application/json")
    {
        EmpireCraftUpdateService.EnableTls12();
#pragma warning disable SYSLIB0014
        var request = (HttpWebRequest)WebRequest.Create(address);
#pragma warning restore SYSLIB0014
        request.Accept = accept;
        request.UserAgent = "EmpireCraft-Scribe/1.0";
        request.Timeout = connectSeconds * 1000;
        request.ReadWriteTimeout = idleSeconds * 1000;
        request.AllowAutoRedirect = false;
        request.KeepAlive = false;
        if (key.Length > 0) request.Headers["Authorization"] = "Bearer " + key;
        return request;
    }

    internal static void Send(HttpWebRequest request, string body)
    {
        request.Method = "POST";
        request.ContentType = "application/json; charset=utf-8";
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        request.ContentLength = bytes.Length;
        using Stream output = request.GetRequestStream();
        output.Write(bytes, 0, bytes.Length);
    }

    // 没办成的缘由(见 ScribeRules.Failure)与状态码
    internal static (string why, int status) Explain(Exception exception, int status = 0)
    {
        if (exception is not WebException web) return ("network", status);
        if (web.Response is not HttpWebResponse answer) return (web.Status == WebExceptionStatus.Timeout ? "timeout" : "network", status);
        status = (int)answer.StatusCode;
        answer.Close();
        return (ScribeRules.Failure(status), status);
    }

    private static void Run(ScribeJob job, Uri address, string key, string body, ScribeRules rules)
    {
        try
        {
            HttpWebRequest request = Prepare(address, key, rules.connect_seconds, rules.idle_seconds, "text/event-stream, application/json");
            job.Request = request;
            Send(request, body);
            if (job.Cancelled) return;
            using var response = (HttpWebResponse)request.GetResponse();
            job.Status = (int)response.StatusCode;
            if (job.Status >= 300)
            {
                job.Failed = "model";
                return;
            }
            using Stream input = response.GetResponseStream();
            using var reader = new StreamReader(input, Encoding.UTF8);
            string line;
            while (!job.Cancelled && (line = reader.ReadLine()) != null)
            {
                if (line.Trim() == "data: [DONE]") break;
                string piece = ScribeRules.Delta(line);
                if (piece.Length == 0) continue;
                lock (job.Written)
                {
                    job.Written.Append(piece);
                    if (job.Written.Length > rules.max_reply_chars) break;
                }
            }
            if (!job.Test && ScribeRules.Clean(job.Text).Length == 0) job.Failed = "empty";
        }
        catch (Exception exception)
        {
            (job.Failed, job.Status) = Explain(exception, job.Status);
            if (job.Relay && !job.Cancelled) job.Failed = ScribeRelay.Reason(job.Failed, key, rules.relay);
        }
        finally
        {
            job.Done = true;
        }
    }

    // ───────── 主线程收稿(见 ModClass.Update) ─────────
    public static void Tick()
    {
        ScribeRelay.Tick();
        ScribeJob job = Job;
        if (job == null) return;
        if (job.World != ScribeArchive.World)
        {
            Stop();
            return;
        }
        if (!job.Done) return;
        Job = null;
        Revision++;
        if (job.Test)
        {
            TestPassed = job.Failed == null;
            TestSeconds = job.Seconds;
        }
        if (job.Failed != null)
        {
            FailedKey = job.Source.Key;
            FailedWhy = job.Failed;
            FailedStatus = job.Status;
            if (job.Relay && job.Failed == "money") ScribeRelay.Empty();
            // 只记缘由与状态码：回话、地址里可能带着密钥
            LogService.LogInfo($"[EmpireCraft][史官] 没写成: {job.Failed} {job.Status}");
            // 只是这一篇不成的，接着写下一篇；密钥、余额、网络之类的，再写也是白费
            if (job.Failed is "empty" or "refused") Next();
            else EndBatch();
            return;
        }
        if (job.Test) return;
        string text = ScribeRules.Clean(job.Text);
        ScribeArchive.Put(new ScribeDraft
        {
            key = job.Source.Key, kind = job.Source.Kind, title = job.Title, text = text, style = job.Style, facts = job.Source.Facts.Count,
            written_at = global::World.world.getCurWorldTime()
        });
        ScribeSettings settings = ScribeSettings.Current;
        if (job.Source.Kind == "life") settings.lives++;
        else settings.annals++;
        settings.sent += job.Sent;
        settings.received += text.Length;
        if (job.Price is { } price)
        {
            double cost = AiRulerRules.Cost(job.SentTokens, AiRulerRules.Tokens(job.Text), price.sent, price.received);
            settings.scribe_cost += cost;
            if (job.Relay) ScribeRelay.Spend(cost);
        }
        ScribeSettings.Save();
        Next();
    }
}
#endif
