using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主能办的一件事(见根目录 AiRuler.json)
public sealed class AiRulerAct
{
    public string id = "", power = "", note = "";
    // 要点名一国
    public bool target;
    // 要点名一位子嗣(族谱编号)
    public bool person;
    // 对方对本国的好感至少多少才答应；不写就是不问对方
    public int? opinion;
    public List<string> goals = new(), values = new();
}

// 回话里要办的一件事
public sealed class AiRulerOrder
{
    public string Act = "", Value = "";
    public long Target = -1L;
}

public sealed class AiRulerReply
{
    public string Strategy = "", Title = "", Reason = "";
    public readonly List<AiRulerOrder> Orders = new();
}

// 额度怎么算：本机的不花钱；知道单价的按元；不知道单价的按 token；充值的按余额
public enum AiBudgetKind { Free, Money, Tokens, Prepaid }

// AI 执政的规则(用户 2026-12-16 "可不可以只让他操作指定的国家""为什么不直接限制credit呢")。
// 数值、嘱咐、可办之事都在根目录 AiRuler.json；这里只管估花费、拼嘱咐、认回话，不碰世界对象，也不联网
public sealed class AiRulerRules
{
    public int most_realms = 3, max_acts = 3, interval_years = 1, interval_most = 10, extra_gap_months = 3, court_gap_months = 6, court_hold_months = 8, max_tokens = 6000, idle_seconds = 180,
        max_targets = 10, max_heirs = 8, max_proposals = 8, keep_decisions = 80, peace_hold_years = 4, tax_least = 1, tax_most = 60, tax_change = 10, gift_per_city = 20, gift_gap_years = 5, gift_opinion = 20,
        strategy_chars = 90, title_chars = 24, reason_chars = 320;
    public float budget_step = 1f, budget_most = 500f;
    public long token_budget_step = 200000, token_budget_most = 50000000;
    public List<string> powers = new(), propose_skip = new();
    public List<AiRulerAct> acts = new();
    public Dictionary<string, string> persons = new(), languages = new(), heads = new(), causes = new(), say = new();
    public string system = "";

    public AiRulerAct Find(string id) => acts.Find(act => act.id == id);

    // system 里有 JSON 的花括号，不能走 string.Format
    public string SystemText(string person, string language) => string.Join("\n",
        system.Replace("{0}", max_acts.ToString(CultureInfo.InvariantCulture)), Of(persons, person), Of(languages, language));

    public static string Of(Dictionary<string, string> table, string key) =>
        table.TryGetValue(key ?? "", out string found) ? found : table.Values.FirstOrDefault() ?? "";

    // ───────── 花费 ─────────
    // 往多里估：中日韩文一字一个 token，别的三个字符一个
    public static long Tokens(string text)
    {
        long wide = 0, narrow = 0;
        foreach (char letter in text ?? "")
            if (letter >= 0x2E80) wide++;
            else narrow++;
        return wide + (narrow + 2) / 3;
    }

    // 单价：每百万 token 多少元
    public static double Cost(long sent, long received, double priceIn, double priceOut) => (sent * priceIn + received * priceOut) / 1e6d;

    // 再问一次最多花这么多，够不够：剩下的要够最坏的情形，免得花过头
    public static bool Affords(AiBudgetKind kind, double spent, double budget, long spentTokens, long tokenBudget, double worst, long worstTokens) => kind switch
    {
        AiBudgetKind.Money => spent + worst <= budget + 1e-9,
        AiBudgetKind.Tokens => spentTokens + worstTokens <= tokenBudget,
        // 余额没查过(负数)的先问着，中转自己会拦
        AiBudgetKind.Prepaid => budget < 0d || worst <= budget + 1e-9,
        _ => true
    };

    // ───────── 发问与回话 ─────────
    // limitKey：多数接口叫 max_tokens，有的新模型只认 max_completion_tokens(回 400 时换一个再试)
    public static string Body(string model, string system, string user, int limit, string limitKey = "max_tokens") => new JObject
    {
        ["model"] = model, ["stream"] = false, [limitKey] = limit,
        ["messages"] = new JArray
        {
            new JObject { ["role"] = "system", ["content"] = system },
            new JObject { ["role"] = "user", ["content"] = user }
        }
    }.ToString(Newtonsoft.Json.Formatting.None);

    // 整段回话：正文与接口自己报的用量(没报的是 0)
    public static (string text, long sent, long received) Read(string body)
    {
        try
        {
            JObject root = JObject.Parse(body);
            string text = (string)(root["choices"] as JArray)?.FirstOrDefault()?["message"]?["content"] ?? "";
            JToken usage = root["usage"];
            return (text, (long?)usage?["prompt_tokens"] ?? 0L, (long?)usage?["completion_tokens"] ?? 0L);
        }
        catch (Exception)
        {
            return ("", 0L, 0L);
        }
    }

    // 回话里那个 JSON 对象(有的模型会先写一段思量、或包上代码框)；没有返回空
    internal static JObject ObjectOf(string text)
    {
        text = Regex.Replace(text ?? "", "<think>.*?(</think>|$)", "", RegexOptions.Singleline);
        int from = text.IndexOf('{'), to = text.LastIndexOf('}');
        if (from < 0 || to <= from) return null;
        try
        {
            return JObject.Parse(text.Substring(from, to - from + 1));
        }
        catch (Exception)
        {
            return null;
        }
    }

    // 认不出来的返回空。只认清单里有、没重复的事；多出来的不要
    public AiRulerReply Parse(string text)
    {
        JObject root = ObjectOf(text);
        if (root == null) return null;
        try
        {
            var reply = new AiRulerReply
            {
                Strategy = Tidy(Word(root["strategy"]), strategy_chars), Title = Tidy(Word(root["title"]), title_chars), Reason = Tidy(Word(root["reason"]), reason_chars)
            };
            if (reply.Strategy.Length + reply.Title.Length + reply.Reason.Length == 0) return null;
            foreach (JToken item in root["acts"] as JArray ?? new JArray())
            {
                if (item is not JObject made || reply.Orders.Count >= max_acts) continue;
                AiRulerAct act = Find(Word(made["act"]).Trim());
                if (act == null) continue;
                var order = new AiRulerOrder { Act = act.id, Target = act.target || act.person ? Number(Word(made["target"])) : -1L };
                order.Value = Word(act.goals.Count > 0 ? made["goal"] ?? made["value"] : made["value"]).Trim().TrimEnd('%');
                if (act.goals.Count > 0 && !act.goals.Contains(order.Value)) order.Value = act.goals[0];
                if (act.values.Count > 0)
                {
                    string fit = act.values.Find(value => string.Equals(value, order.Value, StringComparison.OrdinalIgnoreCase));
                    if (fit == null) continue;
                    order.Value = fit;
                }
                if ((act.target || act.person) && order.Target < 0 || reply.Orders.Exists(other => other.Act == order.Act && other.Target == order.Target)) continue;
                reply.Orders.Add(order);
            }
            return reply;
        }
        catch (Exception)
        {
            return null;
        }
    }

    internal static string Word(JToken token) => token is JValue value ? Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? "" : "";

    internal static long Number(string text)
    {
        Match found = Regex.Match(text ?? "", @"\d+");
        return found.Success && long.TryParse(found.Value, out long id) ? id : -1L;
    }

    // 写给人看的字：去掉富文本标签的尖括号与换行，太长的截短
    public static string Tidy(string text, int most)
    {
        text = Regex.Replace(text ?? "", "[<>]", "");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        // 英文一个词好几个字母，放宽
        if (text.Length > 0 && text.Count(letter => letter >= 0x2E80) * 4 < text.Length) most *= 3;
        return text.Length <= most ? text : text.Substring(0, most) + "…";
    }

    // 税率一次至多挪几个百分点，不出上下限
    public int TaxTo(int now, int wanted) =>
        Math.Max(tax_least, Math.Min(tax_most, Math.Max(now - tax_change, Math.Min(now + tax_change, wanted))));
}
