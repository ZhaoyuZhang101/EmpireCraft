#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
}

// 史官的设置，单独存在 mods_config/EmpireCraft.scribe.json：
//   · 不放进模组设置文件——那份会拷给核心(见 CoreHost.CopyConfig)，密钥只留在本机这一个文件里；
//   · 密钥一家一把，换接口时不会把这家的发给那家；不进存档、不进日志、不随问题反馈上传
public sealed class ScribeSettings
{
    public string provider = "deepseek", style = "classical", length = "middle", language = "auto";
    public Dictionary<string, ScribeAccount> accounts = new();
    // 用量：修史、立传篇数，发出、写回的字数
    public int annals, lives;
    public long sent, received;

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

    [JsonIgnore] public ScribeProvider Provider => ScribeArchive.Rules.providers.Find(item => item.id == provider) ?? new ScribeProvider { id = "custom" };

    // 眼下选的这家；没改过的用预设
    [JsonIgnore] public ScribeAccount Account
    {
        get
        {
            ScribeProvider preset = Provider;
            if (accounts.TryGetValue(preset.id, out ScribeAccount account) && account != null) return account;
            return accounts[preset.id] = new ScribeAccount { url = preset.url, model = preset.model };
        }
    }

    // 填全了：地址、模型都有，联网的还要密钥(自填的可以不要)
    [JsonIgnore] public bool Ready => ScribeRules.Endpoint(Account.url) != null && !string.IsNullOrWhiteSpace(Account.model) &&
                                      (Provider.local || Provider.id == "custom" || !string.IsNullOrWhiteSpace(Account.key));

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
    internal long Sent;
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
    private static void Run(ScribeJob job, Uri address, string key, string body, ScribeRules rules)
    {
        try
        {
            EmpireCraftUpdateService.EnableTls12();
#pragma warning disable SYSLIB0014
            var request = (HttpWebRequest)WebRequest.Create(address);
#pragma warning restore SYSLIB0014
            job.Request = request;
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            request.Accept = "text/event-stream, application/json";
            request.UserAgent = "EmpireCraft-Scribe/1.0";
            request.Timeout = rules.connect_seconds * 1000;
            request.ReadWriteTimeout = rules.idle_seconds * 1000;
            request.AllowAutoRedirect = false;
            request.KeepAlive = false;
            if (key.Length > 0) request.Headers["Authorization"] = "Bearer " + key;
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            request.ContentLength = bytes.Length;
            using (Stream output = request.GetRequestStream()) output.Write(bytes, 0, bytes.Length);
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
        catch (WebException exception)
        {
            if (exception.Response is HttpWebResponse answer)
            {
                job.Status = (int)answer.StatusCode;
                job.Failed = ScribeRules.Failure(job.Status);
                answer.Close();
            }
            else job.Failed = exception.Status == WebExceptionStatus.Timeout ? "timeout" : "network";
        }
        catch (Exception)
        {
            job.Failed = "network";
        }
        finally
        {
            job.Done = true;
        }
    }

    // ───────── 主线程收稿(见 ModClass.Update) ─────────
    public static void Tick()
    {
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
            // 只记缘由与状态码：回话、地址里可能带着密钥
            LogService.LogInfo($"[EmpireCraft][史官] 没写成: {job.Failed} {job.Status}");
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
}
#endif
