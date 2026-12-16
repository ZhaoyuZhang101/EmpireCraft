using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一家写作接口的预设(都是 OpenAI 兼容格式)；地址、模型都能改
public sealed class ScribeProvider
{
    public string id = "", name = "", url = "", model = "";
    // 预设模型的单价(每百万 token 多少元，照官网高峰价)；0 = 不知道
    public float price_in, price_out;
    // 查余额的地址；没有的不显示
    public string balance = "";
    // 本机跑的：不用密钥
    public bool local;
}

// 要写的一篇：写谁、史料有哪些。只有真实记录，不掺推测
public sealed class ScribeSource
{
    // annals 一国通史、summary 一国总论、reign 一朝本纪、life 个人列传、world 天下大势
    public string Kind = "life";
    // 存稿用的编号(见 ScribeArchive)
    public string Key = "", Title = "";
    public readonly List<string> Basics = new(), Facts = new();
}

// 修史立传的规则(用户 2026-12-16 "能不能加一个ai朝代历史总结或者写传记的功能""尽量用文言文, 当然玩家可以选择传记风格")。
// 接口预设、文体、篇幅、嘱咐都在根目录 Scribe.json；这里只管拼嘱咐、认回话，不碰世界对象，也不联网
public sealed class ScribeRules
{
    public List<ScribeProvider> providers = new();
    public int connect_seconds = 60, idle_seconds = 120, max_facts = 140, max_fact_chars = 140, max_reply_chars = 20000;
    public float annals_scale = 1.6f;
    // 帝国至少历这么多年，灭亡时才另报一条请史官论定
    public int fall_notice_years = 20;
    public Dictionary<string, int> lengths = new();
    public Dictionary<string, string> styles = new(), languages = new(), tasks = new();
    public string system = "", length_line = "{0}", basics_head = "", facts_head = "";

    // ───────── 拼嘱咐 ─────────
    public string SystemText(string style, string language) =>
        string.Join("\n", new[] { system, Of(styles, style), Of(languages, language) }.Where(line => !string.IsNullOrEmpty(line)));

    public string UserText(ScribeSource source, string length)
    {
        var text = new StringBuilder();
        text.Append(string.Format(Of(tasks, source.Kind) ?? "{0}", source.Title));
        int target = lengths.TryGetValue(length ?? "", out int found) ? found : 600;
        if (source.Kind is "annals" or "world") target = (int)(target * annals_scale);
        text.Append(string.Format(length_line, target)).Append("\n\n");
        if (source.Basics.Count > 0)
        {
            text.Append(basics_head).Append('\n');
            foreach (string line in source.Basics) text.Append(Short(line)).Append('\n');
            text.Append('\n');
        }
        text.Append(facts_head).Append('\n');
        foreach (string line in Thin(source.Facts, max_facts)) text.Append("· ").Append(Short(line)).Append('\n');
        return text.ToString();
    }

    private static string Of(Dictionary<string, string> table, string key) =>
        table.TryGetValue(key ?? "", out string found) ? found : table.Values.FirstOrDefault();

    private string Short(string line)
    {
        line = Regex.Replace(line ?? "", @"\s+", " ").Trim();
        return line.Length <= max_fact_chars ? line : line.Substring(0, max_fact_chars) + "…";
    }

    // 史料太多时隔几条去一条，头尾留着
    public static List<T> Thin<T>(IReadOnlyList<T> lines, int most)
    {
        if (most <= 0) return new List<T>();
        if (most < 2 || lines.Count <= most) return lines.ToList();
        return Enumerable.Range(0, most).Select(i => lines[(int)((long)i * (lines.Count - 1) / (most - 1))]).ToList();
    }

    public static string Body(string model, string system, string user) => new JObject
    {
        ["model"] = model, ["stream"] = true,
        ["messages"] = new JArray
        {
            new JObject { ["role"] = "system", ["content"] = system },
            new JObject { ["role"] = "user", ["content"] = user }
        }
    }.ToString(Newtonsoft.Json.Formatting.None);

    // ───────── 地址 ─────────
    // 填到哪一级都行：末尾没有 chat/completions 的补上。不是网址的返回空
    public static Uri Endpoint(string url)
    {
        url = (url ?? "").Trim().TrimEnd('/');
        if (url.Length == 0) return null;
        if (url.IndexOf("://", StringComparison.Ordinal) < 0) url = "https://" + url;
        if (!url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) url += "/chat/completions";
        return Uri.TryCreate(url, UriKind.Absolute, out Uri found) && (found.Scheme == "https" || found.Scheme == "http") ? found : null;
    }

    // 明文的 http 只许走本机与内网：密钥不能裸着过公网
    public static bool Safe(Uri address)
    {
        if (address == null) return false;
        if (address.Scheme == "https" || address.IsLoopback) return true;
        if (!IPAddress.TryParse(address.Host, out IPAddress ip)) return false;
        byte[] part = ip.GetAddressBytes();
        return part.Length == 4 && (part[0] == 10 || part[0] == 192 && part[1] == 168 || part[0] == 172 && part[1] >= 16 && part[1] <= 31);
    }

    // ───────── 认回话 ─────────
    // 流式回话的一行：写出来的那几个字；末尾、空行、思考过程都返回空串。不是流式的整段回话也认
    public static string Delta(string line)
    {
        line = (line ?? "").Trim();
        if (line.StartsWith("data:", StringComparison.Ordinal)) line = line.Substring(5).Trim();
        if (line.Length == 0 || line[0] != '{') return "";
        try
        {
            JToken choice = (JObject.Parse(line)["choices"] as JArray)?.FirstOrDefault();
            return (string)(choice?["delta"]?["content"] ?? choice?["message"]?["content"]) ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }

    // 去掉思考过程、标题记号与粗体，段落收齐。写到一半的也能用
    public static string Clean(string text)
    {
        text = (text ?? "").Replace("\r", "");
        text = Regex.Replace(text, "<think>.*?(</think>|$)", "", RegexOptions.Singleline);
        text = Regex.Replace(text, "(?m)^```.*$", "").Replace("**", "").Replace("__", "");
        IEnumerable<string> lines = text.Split('\n').Select(line => Regex.Replace(line, @"^\s*(#{1,6}\s+|[-*•]\s+|>\s+)", "").Trim())
            .Where(line => line.Length > 0 && !Regex.IsMatch(line, @"^[-=*_]{3,}$"));
        return string.Join("\n", lines);
    }

    // 没写成的缘由：key 密钥不对、money 欠费、model 地址或模型不对、busy 太忙、refused 不收、server 那头出错
    public static string Failure(int status) => status switch
    {
        401 or 403 => "key", 402 => "money", 404 or 405 => "model", 429 => "busy", >= 500 => "server", _ => "refused"
    };

    // 密钥只露末四位
    public static string Mask(string key)
    {
        key = (key ?? "").Trim();
        return key.Length == 0 ? "" : "●●●●●●●● " + (key.Length >= 12 ? key.Substring(key.Length - 4) : "");
    }

    // 1.8 万
    public static string Count(long number, string wan) =>
        number < 10000 ? number.ToString() : (number / 10000d).ToString("0.#", CultureInfo.InvariantCulture) + wan;
}
