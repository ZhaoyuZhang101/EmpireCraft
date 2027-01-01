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
    // 预设模型的单价(每百万 token 多少元，分时的照高峰价)；0 = 不知道
    public float price_in, price_out;
    // 不在高峰时段的打几折(见 ScribeRules.Rush)；1 = 不分时段
    public float calm = 1f;
    // 命中缓存的那些发出多少钱；0 = 不知道，照 price_in 算
    public float price_cached;
    // 查余额的地址；没有的不显示
    public string balance = "";
    // 申请密钥的网页；没有的不显示按钮
    public string keys = "";
    // 本机跑的：不用密钥
    public bool local;
    // 充值用的中转(见 ScribeRelay)
    public bool relay;
    // 随请求附带的参数。有的模型默认先思考再答，思考的字看不见却照样算钱：
    // plain 不想、ponder 略想、deep 深想；空 = 不附带，照接口的默认
    public JObject plain, ponder, deep;

    // 照设置里选的深浅(见 ScribeSettings.think)取附带的参数；自动：执政略想，修史、问对不想
    public JObject Thinking(string depth, bool ruling) => (depth == "auto" ? ruling ? "low" : "off" : depth) switch
    {
        "low" => ponder ?? plain, "high" => deep ?? plain, _ => plain
    };
}

// 要写的一篇：写谁、史料有哪些。只有真实记录，不掺推测
public sealed class ScribeSource
{
    // annals 一国通史、summary 一国总论、reign 一朝本纪、life 个人列传、world 天下大势、war 一场仗的始末、campaign 一役
    public string Kind = "life";
    // 存稿用的编号(见 ScribeArchive)
    public string Key = "", Title = "";
    // Context：旁证，同时的天下、邦交、亲属(见 ScribeContext)
    public readonly List<string> Basics = new(), Context = new(), Facts = new();
    // 按事类归拢的：第几条史料前头冠个什么名目(见 ScribeRules.groups)
    public readonly Dictionary<int, string> Heads = new();
}

// 一条史料的轻重从哪儿看
public sealed class ScribeFact
{
    // 同 NationAnnals 的类别
    public string Kind = "", Text = "";
    // 得失几座城；生平里记作大事的 Major
    public int Cities;
    // 说的是传主、君主本人
    public bool Major, Hero;
}

// 修史立传的规则(用户 2026-12-16 "能不能加一个ai朝代历史总结或者写传记的功能""尽量用文言文, 当然玩家可以选择传记风格")。
// 接口预设、文体、篇幅、嘱咐都在根目录 Scribe.json；这里只管拼嘱咐、认回话，不碰世界对象，也不联网
public sealed class ScribeRules
{
    // 篇末论赞的开头：书页用朱笔、书册另起一段标红
    public static readonly string[] Remarks = { "史臣曰", "史官曰", "太史公曰", "贊曰", "赞曰" };
    // 书册收几篇世家、几篇列传
    public int epub_houses = 30, epub_lives = 60, epub_clans = 8;
    // 历朝疆域图几幅；大事年表、兵志典章志的记事、一朝编年、一人生平各至多几条；其余各表至多几行
    public int epub_maps = 60, epub_events = 30, epub_told = 14, epub_reign_events = 60, epub_records = 80, epub_rows = 120;

    public List<ScribeProvider> providers = new();
    public RelayRules relay = new();
    public AiSettleRules settle = new();
    // DeepSeek 分时计价：周一至周五这几段是高峰，其余半价。rush_zone 是那头的时区(北京)。
    // 法定节假日也算空闲，日子年年不同，不列，由对账找平(见 AiLedger)
    public int rush_zone = 8;
    public List<int[]> rush_hours = new();
    public int connect_seconds = 60, idle_seconds = 120, max_facts = 140, max_fact_chars = 140, max_reply_chars = 20000;
    // 一键撰写时几篇同时写；手上至多几篇(余出来的留给单独动笔的)
    public int lanes = 4, most_lanes = 6;
    // 深想时回话的上限放宽到这么多 token；一篇大约发出、写回多少 token(估花费用)
    public int deep_tokens = 12000, piece_sent = 5000, piece_received = 1800;
    public float annals_scale = 1.6f;
    // 帝国至少历这么多年，灭亡时才另报一条请史官论定
    public int fall_notice_years = 20;
    // 本纪、列传至多用几条史料：多了只会逐条转述(用户 2026-12-16 "这怎么全是流水账")
    public int reign_facts = 60, life_facts = 60;
    // 旁证(见 ScribeContext)：总条数；并立的国、同时的大事、亲属、名臣名将各几条
    public int max_context = 70, context_realms = 8, context_events = 14, context_kin = 16, context_talents = 10, context_wars = 4;
    // 立传写进去的特质至多几个
    public int life_traits = 12;
    // 各类事本来多重；要事、琐事的字眼各加减多少
    public Dictionary<string, int> weights = new();
    public Dictionary<string, string> groups = new();
    public List<string> weighty = new(), trifles = new();
    public int weighty_bonus = 3, trifle_cost = 6, hero_bonus = 3;
    // 例行的句式(各地民变宣战之类)至多留几条，别把大事挤掉
    public Dictionary<string, int> repeats = new();
    public Dictionary<string, int> lengths = new();
    public Dictionary<string, string> styles = new(), languages = new(), tasks = new();
    public string system = "", length_line = "{0}", basics_head = "", context_head = "", facts_head = "";

    // ───────── 拼嘱咐 ─────────
    public string SystemText(string style, string language) =>
        string.Join("\n", new[] { system, Of(styles, style), Of(languages, language) }.Where(line => !string.IsNullOrEmpty(line)));

    public string UserText(ScribeSource source, string length)
    {
        var text = new StringBuilder();
        text.Append(string.Format(Of(tasks, source.Kind) ?? "{0}", source.Title));
        int target = lengths.TryGetValue(length ?? "", out int found) ? found : 600;
        if (source.Kind is "annals" or "world" or "war") target = (int)(target * annals_scale);
        text.Append(string.Format(length_line, target)).Append("\n\n");
        if (source.Basics.Count > 0)
        {
            text.Append(basics_head).Append('\n');
            foreach (string line in source.Basics) text.Append(Short(line)).Append('\n');
            text.Append('\n');
        }
        if (source.Context.Count > 0)
        {
            text.Append(context_head).Append('\n');
            foreach (string line in Thin(source.Context, max_context)) text.Append(Short(line)).Append('\n');
            text.Append('\n');
        }
        text.Append(facts_head).Append('\n');
        // 抽减过的对不上原来的条数，不冠名目
        bool whole = source.Facts.Count <= max_facts;
        List<string> facts = Thin(source.Facts, max_facts);
        for (int i = 0; i < facts.Count; i++)
        {
            if (whole && source.Heads.TryGetValue(i, out string head)) text.Append("〔").Append(Of(groups, head)).Append("〕\n");
            text.Append("· ").Append(Short(facts[i])).Append('\n');
        }
        return text.ToString();
    }

    // ───────── 史料轻重 ─────────
    // 改朝换代、君主亲为、得失城池的重；捐纳、占卜之类的琐事，翻来覆去同一个句式的例行公事，都往后排
    public List<int> Weigh(IReadOnlyList<ScribeFact> facts)
    {
        List<int> found = facts.Select(fact => (weights.TryGetValue(fact.Kind ?? "", out int own) ? own : 1) + Math.Min(2, fact.Cities) + (fact.Major ? 2 : 0) +
            (fact.Hero ? hero_bonus : 0) + (Has(fact.Text, weighty) ? weighty_bonus : 0) - (Has(fact.Text, trifles) ? trifle_cost : 0)).ToList();
        foreach (KeyValuePair<string, int> repeat in repeats)
        {
            List<int> same = Enumerable.Range(0, facts.Count).Where(i => Has(facts[i].Text, new List<string> { repeat.Key })).ToList();
            if (same.Count <= repeat.Value) continue;
            var kept = new HashSet<int>(Pick(same.Select(i => found[i]).ToList(), repeat.Value, repeat.Value).Select(at => same[at]));
            foreach (int i in same)
                if (!kept.Contains(i)) found[i] -= trifle_cost;
        }
        return found;
    }

    private static bool Has(string text, List<string> words) => words.Any(word => (text ?? "").IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);

    // 取最要紧的 most 条，仍按先后。一样重的取不完时前后匀着取；琐事只在史料实在少时才用
    public static List<int> Pick(IReadOnlyList<int> weights, int most, int least = 12)
    {
        var picked = new List<int>();
        foreach (IGrouping<int, int> level in Enumerable.Range(0, weights.Count).GroupBy(i => weights[i]).OrderByDescending(level => level.Key))
        {
            int room = (level.Key > 0 ? most : Math.Min(most, least)) - picked.Count;
            if (room <= 0) break;
            picked.AddRange(Thin(level.ToList(), room));
        }
        picked.Sort();
        return picked;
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

    public static string Body(string model, string system, string user, JObject extra = null)
    {
        var body = new JObject
        {
            ["model"] = model, ["stream"] = true,
            ["messages"] = new JArray
            {
                new JObject { ["role"] = "system", ["content"] = system },
                new JObject { ["role"] = "user", ["content"] = user }
            }
        };
        // 认得附带参数的接口，也叫它在末尾报真实用量
        if (extra != null) body["stream_options"] = new JObject { ["include_usage"] = true };
        return With(body, extra).ToString(Newtonsoft.Json.Formatting.None);
    }

    internal static JObject With(JObject body, JObject extra)
    {
        if (extra != null) body.Merge(extra);
        return body;
    }

    public bool Rush(DateTime utc)
    {
        DateTime there = utc.AddHours(rush_zone);
        double hour = there.TimeOfDay.TotalHours;
        return there.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && rush_hours.Exists(part => part is { Length: 2 } && hour >= part[0] && hour < part[1]);
    }

    // 流式回话里报的用量(多在最后一行)；这一行没报的是 0
    public static (long sent, long received, long cached) Usage(string line)
    {
        line = (line ?? "").Trim();
        if (line.IndexOf("\"usage\"", StringComparison.Ordinal) < 0) return (0L, 0L, 0L);
        if (line.StartsWith("data:", StringComparison.Ordinal)) line = line.Substring(5).Trim();
        try
        {
            return AiRulerRules.Used(JObject.Parse(line)["usage"]);
        }
        catch (Exception)
        {
            return (0L, 0L, 0L);
        }
    }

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
