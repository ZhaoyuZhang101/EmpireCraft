#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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
    // 先思考再答的深浅：auto 自动、off 不想、low 略想、high 深想(见 ScribeProvider.Thinking)。想得越深花得越多
    public string think = "auto";
    // 汉字多的书怎么排：vertical 竖排(从右往左一列一列)，horizontal 横排(从左往右一行一行)。旧设置没有这一项，照竖排
    public string layout = "vertical";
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
    public long ai_sent, ai_received, ai_cached;
    // 执政、问对一共花了多少元；其中问对的次数与花费。-1 = 旧设置里没记，从 ai_spent 接着算
    public double ai_cost = -1d, audience_cost;
    public int audience_asks;
    // 充值那一路(见 ScribeRelay)：余额、总额(元)、到期(Unix 秒)、订单尾号。余额 -1 = 没查过
    // AI 执政的生气七样总开关、诏书与故事卡弹窗开关(用户 2026-12-19"需要给玩家一个开关""弹窗加个开关让他不显示")
    public bool ai_lively = true, ai_popups = true;
    // 地图上画 AI 执政之国的方略箭头、军令箭头、落点标记、国书往来(见 AiRulerMap，用户 2026-12-20"在地图上也显示不出来")
    public bool ai_map_plan = true, ai_map_orders = true, ai_map_marks = true, ai_map_letters;
    public double relay_left = -1d, relay_total;
    public long relay_until;
    public string relay_tail = "";
    // 各家接口的账，拿真余额对(见 AiLedger)
    public Dictionary<string, AiTab> tabs = new();
    // 0 = 旧账，一律照高峰价记的(见 AiLedger.Mend)
    public int ledger;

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
            _current ??= new ScribeSettings { ledger = 1 };
            _current.accounts ??= new Dictionary<string, ScribeAccount>();
            _current.tabs ??= new Dictionary<string, AiTab>();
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

    // 眼下的时刻(测试里换成定好的)
    internal static Func<DateTime> Clock = () => DateTime.UtcNow;

    // 分时计价的，这会儿照预设单价的几成
    private static double Share(ScribeProvider preset) => preset.calm is > 0f and < 1f && !ScribeArchive.Rules.Rush(Clock()) ? preset.calm : 1d;

    // 这家眼下的单价；不知道的返回空。预设单价只认预设的那个模型，换了模型要自己填；自己填了的不分时段
    public (double sent, double received)? PriceOf(ScribeProvider preset)
    {
        if (preset.local) return (0d, 0d);
        ScribeAccount account = AccountOf(preset);
        if (account.price_in >= 0f && account.price_out >= 0f) return (account.price_in, account.price_out);
        return preset.price_out > 0f && string.Equals(account.model?.Trim(), preset.model, StringComparison.OrdinalIgnoreCase)
            ? (preset.price_in * Share(preset), preset.price_out * Share(preset)) : null;
    }

    // 命中缓存的单价：自己填了单价的、预设里没有的，都照发出的算
    public double CachedPriceOf(ScribeProvider preset) =>
        AccountOf(preset).price_in < 0f && preset.price_cached > 0f && PriceOf(preset) != null ? preset.price_cached * Share(preset) : PriceOf(preset)?.sent ?? 0d;

    // 写一篇大约花多少元；不知道单价、要先思考的(想多少说不准)返回空
    [JsonIgnore] public double? PieceCost => think is "low" or "high" && Provider.plain != null || PriceOf(Provider) is not { } price ? null
        : AiRulerRules.Cost(ScribeArchive.Rules.piece_sent, ScribeArchive.Rules.piece_received, price.sent, price.received);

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

    // 随游戏：简、繁、韩之外都写英文
    [JsonIgnore] public string Language
    {
        get
        {
            if (language != "auto") return language;
            string game = LocalizedTextManager.instance?.language ?? "cz";
            return game is "cz" or "ch" or "ko" ? game : "en";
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
    internal ScribeWire Wire;
    internal volatile bool Cancelled, Done;
    internal string Failed;
    internal int Status;
    internal long Sent, SentTokens;
    // 接口自己报的用量；没报的是 0
    internal long UsedSent, UsedReceived, UsedCached;
    internal (double sent, double received)? Price;
    internal double CachedPrice;
    internal bool Relay;
    internal string Provider = "";
    // 一键撰写里的；写着的时候同一家接口手上还有别的篇
    internal bool Batch, Shared;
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
//   · 只在点了之后才发，绝不自己写；几篇可以同时写，各写各的、各收各的；
//   · 本机跑的、同时写几篇就嫌忙(429)的接口，一篇写完再写下一篇；
//   · 联网在后台线程，收稿落在主线程(Tick)；换了世界、停笔的不落稿；
//   · 不跟着跳转走：密钥只交给填的那个地址。
public static class HistoryScribe
{
    public const string TestKey = "test";
    // 在写的
    private static readonly List<ScribeJob> Jobs = new();
    // 没写成的：哪一篇 → 缘由(见 ScribeRules.Failure)、状态码
    private static readonly Dictionary<string, (string why, int status)> Failures = new();
    // 同时写几篇就嫌忙的接口，这一局里改成一次一篇
    private static readonly HashSet<string> Single = new();
    // 试接口的结果：null 没试过
    public static bool? TestPassed { get; private set; }
    public static double TestSeconds { get; private set; }
    // 开写、写完、没写成时加一，界面据此重画
    public static int Revision { get; private set; }

    // 还有在写的、排着的
    public static bool Busy => Jobs.Count + Waiting.Count > 0;
    public static ScribeJob JobOf(string key) => Jobs.Find(job => job.Source.Key == key);
    public static bool Writing(string key) => JobOf(key) != null;
    public static bool Testing => Writing(TestKey);
    public static (string why, int status)? FailureOf(string key) => Failures.TryGetValue(key, out var found) ? found : null;

    // 这家接口一次只答得了一问
    internal static bool OneByOne(ScribeProvider provider) => provider.local || Single.Contains(provider.id);

    // 同时问几件它嫌忙：往后一件一件来
    internal static void TakeTurns(string provider)
    {
        if (Single.Add(provider)) LogService.LogInfo($"[EmpireCraft][史官] {provider} 一次只答一问，改成轮着来");
    }

    private static bool Room(int lanes) => Jobs.Count < (OneByOne(ScribeSettings.Current.Provider) ? 1 : Math.Max(1, lanes));

    // 这一篇眼下动不了笔的缘由(语言键)；能写的是 null
    public static string WhyNot(string key) => !ScribeSettings.Current.Ready ? "scribe_unset" : Queued(key) ? "scribe_queued"
        : Writing(key) || !Room(ScribeArchive.Rules.most_lanes) ? "scribe_busy" : null;

    // ───────── 一键撰写 ─────────
    // 排着的：手上空出来就接着写，轮到时才备史料
    private static readonly LinkedList<(string key, string title, Func<ScribeSource> source, bool batch)> Waiting = new();
    private static int _waitingWorld;
    public static bool Queued(string key) => Waiting.Any(item => item.key == key);
    // 这一趟正写着几篇、还排着几篇
    public static int BatchNow => Jobs.Count(job => job.Batch);
    public static int BatchLeft => Waiting.Count(item => item.batch);
    public static bool Batching => BatchNow + BatchLeft > 0;

    public static bool WriteAll(IEnumerable<(string key, string title, Func<ScribeSource> source)> chapters)
    {
        if (Batching || !ScribeSettings.Current.Ready) return false;
        foreach ((string key, string title, Func<ScribeSource> source) in chapters)
            if (!Writing(key) && !Queued(key)) Waiting.AddLast((key, title, source, true));
        _waitingWorld = ScribeArchive.World;
        Next();
        return Batching;
    }

    // 一帧动笔一篇(备史料要翻一遍国史)
    private static void Next()
    {
        while (Waiting.Count > 0 && Room(ScribeArchive.Rules.lanes))
        {
            (string key, string title, Func<ScribeSource> make, bool batch) = Waiting.First.Value;
            Waiting.RemoveFirst();
            Revision++;
            if (batch && ScribeArchive.Get(key) != null) continue;
            ScribeSource source = make();
            if (source.Facts.Count == 0) continue;
            if (!Write(source, title, batch)) Waiting.Clear();
            return;
        }
    }

    public static bool Write(ScribeSource source, string title) => WhyNot(source.Key) == null && Write(source, title, false);

    private static bool Write(ScribeSource source, string title, bool batch)
    {
        ScribeSettings settings = ScribeSettings.Current;
        ScribeRules rules = ScribeArchive.Rules;
        return Begin(new ScribeJob { Source = source, Title = title, Style = settings.style, Batch = batch },
            rules.SystemText(settings.style, settings.Language), rules.UserText(source, settings.length));
    }

    // 试一试：让它回一个字
    public static void Test()
    {
        TestPassed = null;
        Begin(new ScribeJob { Test = true, Source = new ScribeSource { Key = TestKey } }, "Reply with the single word OK.", "OK");
    }

    // 地址、密钥改过，上回试的、没写成的都不作数
    public static void ForgetTest()
    {
        Stop(TestKey);
        TestPassed = null;
        Failures.Clear();
    }

    // 别处(充值)变了，叫盯着的界面重画
    internal static void Touch() => Revision++;

    public static void ClearFailure(string key) => Failures.Remove(key);

    private static bool Begin(ScribeJob job, string system, string user)
    {
        if (Writing(job.Source.Key) || !ScribeSettings.Current.Ready) return false;
        ScribeAccount account = ScribeSettings.Current.Account;
        ClearFailure(job.Source.Key);
        job.World = ScribeArchive.World;
        job.Sent = system.Length + user.Length;
        job.SentTokens = AiRulerRules.Tokens(system) + AiRulerRules.Tokens(user);
        (job.Price, job.CachedPrice) = (ScribeSettings.Current.PriceOf(ScribeSettings.Current.Provider), ScribeSettings.Current.CachedPriceOf(ScribeSettings.Current.Provider));
        job.Relay = ScribeSettings.Current.Provider.relay;
        job.Provider = ScribeSettings.Current.Provider.id;
        foreach (ScribeJob other in Jobs.Where(other => other.Provider == job.Provider)) other.Shared = job.Shared = true;
        Jobs.Add(job);
        Revision++;
        Uri address = ScribeRules.Endpoint(account.url);
        if (!ScribeRules.Safe(address))
        {
            job.Failed = "unsafe";
            job.Done = true;
            return true;
        }
        AiLedger.Opening(ScribeSettings.Current.Provider);
        string key = account.key?.Trim() ?? "", body = ScribeRules.Body(account.model.Trim(), system, user, ScribeSettings.Current.Provider.Thinking(ScribeSettings.Current.think, false));
        ScribeRules rules = ScribeArchive.Rules;
        ThreadPool.QueueUserWorkItem(_ => Run(job, address, key, body, rules));
        return true;
    }

    // 停笔：只停这一篇。写了一半的不留，旧稿还在
    public static void Stop(string key) => Stop(JobOf(key));

    // 一键撰写的全停下，排着的也不写了
    public static void StopBatch()
    {
        Waiting.Clear();
        foreach (ScribeJob job in Jobs.FindAll(job => job.Batch)) Stop(job);
        Revision++;
    }

    private static void Stop(ScribeJob job)
    {
        if (job == null) return;
        job.Cancelled = true;
        Jobs.Remove(job);
        Revision++;
        // 中止可能要等那头应声，不占主线程
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                job.Wire?.Abort();
            }
            catch (Exception)
            {
                // 已经收完的中止不了，不要紧
            }
        });
    }

    // ───────── 后台 ─────────
    private static void Run(ScribeJob job, Uri address, string key, string body, ScribeRules rules)
    {
        try
        {
            job.Wire = new ScribeWire
            {
                Address = address, Key = key, Body = body, Connect = rules.connect_seconds, Idle = rules.idle_seconds, Accept = "text/event-stream, application/json", Line = line =>
                {
                    if (line.Trim() == "data: [DONE]") return true;
                    if (ScribeRules.Usage(line) is { received: > 0L } used) (job.UsedSent, job.UsedReceived, job.UsedCached) = used;
                    string piece = ScribeRules.Delta(line);
                    if (piece.Length == 0) return false;
                    lock (job.Written)
                    {
                        job.Written.Append(piece);
                        return job.Written.Length > rules.max_reply_chars;
                    }
                }
            };
            if (job.Cancelled) return;
            job.Wire.Run();
            job.Status = job.Wire.Status;
            if (job.Status >= 300)
            {
                job.Failed = "model";
                return;
            }
            if (!job.Test && ScribeRules.Clean(job.Text).Length == 0) job.Failed = "empty";
        }
        catch (Exception exception)
        {
            (job.Failed, job.Status) = ScribeWire.Explain(exception, job.Status);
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
        ScribePhone.Tick();
        ScribeRelay.Tick();
        AiLedger.Tick();
        if (!Busy) return;
        // 换了世界的一概不要
        if (_waitingWorld != ScribeArchive.World) Waiting.Clear();
        foreach (ScribeJob job in Jobs.FindAll(job => job.World != ScribeArchive.World)) Stop(job);
        foreach (ScribeJob job in Jobs.FindAll(job => job.Done)) Collect(job);
        Next();
    }

    private static void Collect(ScribeJob job)
    {
        Jobs.Remove(job);
        Revision++;
        Charge(job);
        if (job.Test)
        {
            TestPassed = job.Failed == null;
            TestSeconds = job.Seconds;
        }
        if (job.Failed == "busy" && job.Shared && !job.Test)
        {
            // 不是写不成，是同时写得多了：排回去，等手上的写完
            TakeTurns(job.Provider);
            Waiting.AddFirst((job.Source.Key, job.Title, () => job.Source, job.Batch));
            _waitingWorld = job.World;
            return;
        }
        if (job.Failed != null)
        {
            Failures[job.Source.Key] = (job.Failed, job.Status);
            if (job.Relay && job.Failed == "money") ScribeRelay.Empty();
            // 只记缘由与状态码：回话、地址里可能带着密钥
            LogService.LogInfo($"[EmpireCraft][史官] 没写成: {job.Failed} {job.Status}");
            // 只是这一篇不成的，接着写下一篇；密钥、余额、网络之类的，再写也是白费
            if (!job.Test && job.Failed is not ("empty" or "refused")) Waiting.Clear();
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
        ScribeSettings.Save();
    }

    // 记账：照接口报的用量，没报的按字数估。没写成但接口报了用量的也花了钱
    private static void Charge(ScribeJob job)
    {
        bool reported = job.UsedReceived > 0L;
        if (job.Price is not { } price || !reported && (job.Test || job.Failed != null)) return;
        double cost = reported ? AiRulerRules.Cost(job.UsedSent, job.UsedCached, job.UsedReceived, price, job.CachedPrice)
            : AiRulerRules.Cost(job.SentTokens, AiRulerRules.Tokens(job.Text), price.sent, price.received);
        ScribeSettings.Current.scribe_cost += cost;
        if (job.Relay) ScribeRelay.Spend(cost);
        AiLedger.Note(ScribeArchive.Rules.providers.Find(item => item.id == job.Provider), scribe: cost);
        ScribeSettings.Save();
    }
}
#endif
