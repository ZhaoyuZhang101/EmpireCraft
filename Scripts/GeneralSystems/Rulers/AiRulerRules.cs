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
    // 要点名一人：子嗣(族谱编号)、官员(人物编号)
    public bool person;
    // 要点一座城
    public bool city;
    // 能点一国，也能不点(决议里有的要对象国)
    public bool aim;
    // 一回能办几件：不同的城、不同的官职
    public bool many;
    // 自拟的名字：最多几个字，写的是 AiRulerRules 里那一项的名目；空 = 不是自拟的
    public string free = "";
    public bool Points => target || person || city;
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
    // 另立的方略；没写就是照旧
    public AiRulerPlan Plan;
}

// 方略里的一步：结好、取地、休养、练兵、安民，或别的。size 是要办到的数，start 是立方略那天的数(见 AiRulerCourse)
public sealed class AiRulerStep
{
    public string kind = "", text = "", name = "";
    public long target = -1L, size, start;
    public bool done;
}

// 管几年的方略(用户 2026-12-16 "感觉ai执政感觉影响力有限")：平时的行军、开战、花钱也照它走，见 AiRulerBook.Aims、Spares、Guards 与 AiRulerCourse
public sealed class AiRulerPlan
{
    public double at, until;
    public int years;
    public string era = "";
    public List<AiRulerStep> steps = new();
    // 先打的、几年不主动开战的、留兵提防的
    public List<long> first = new(), spare = new(), guard = new();
    // 每月盈余怎么分，合计一百
    public int army, build, relief, keep;
}

// 额度怎么算：本机的不花钱；知道单价的按元；不知道单价的按 token；充值的按余额
public enum AiBudgetKind { Free, Money, Tokens, Prepaid }

// AI 执政的规则(用户 2026-12-16 "可不可以只让他操作指定的国家""为什么不直接限制credit呢")。
// 数值、嘱咐、可办之事都在根目录 AiRuler.json；这里只管估花费、拼嘱咐、认回话，不碰世界对象，也不联网
public sealed class AiRulerRules
{
    public int most_realms = 3, max_acts = 5, acts_most = 8, spend = 3, spend_most = 8, interval_years = 1, interval_most = 10, extra_gap_months = 3, court_gap_months = 6, court_hold_months = 8, max_tokens = 6000, idle_seconds = 180,
        max_targets = 10, max_heirs = 8, max_proposals = 8, keep_decisions = 80, peace_hold_years = 4, tax_least = 1, tax_most = 60, tax_change = 10, gift_per_city = 20, gift_gap_years = 5, gift_opinion = 20,
        strategy_chars = 90, title_chars = 24, reason_chars = 320;
    // 城、可选之事、官职、人选一回至多列几条；立村筑关一回试几块地
    public int max_cities = 12, max_options = 10, max_offices = 8, max_officials = 10, fort_tries = 16, flourish_base = 40, flourish_gap_years = 2, settle_cost = 60, road_cost = 15,
        name_gap_years = 10, name_chars = 6, title_name_chars = 5, plan_years = 5, plan_most_years = 10, plan_steps = 5, step_chars = 8, friend_opinion = 40, pot_months = 36;
    // 国力是对方几倍才收得附庸、责得朝贡；先打之国在挑战线时加的分；提防之国算几分边患、留几成兵
    public float refit_per_man = 0.1f, relief_per_grain = 0.5f, flourish_per_building = 1.5f, vassal_power = 3f, tribute_power = 2f, aim_score = 0.6f, guard_threat = 3.5f, guard_share = 0.3f;
    public float budget_step = 1f, budget_most = 500f;
    public long token_budget_step = 200000, token_budget_most = 50000000;
    // ponder：思考选「自动」时，哪几种缘由才先想一遍；例行的直接答
    public List<string> powers = new(), powers_off = new(), propose_skip = new(), ponder = new();
    public List<AiRulerAct> acts = new();
    public Dictionary<string, string> persons = new(), languages = new(), heads = new(), causes = new(), say = new();
    public string system = "";

    public AiRulerAct Find(string id) => acts.Find(act => act.id == id);

    // 各国各年都一字不差：接口的缓存只认一样的开头，会变的数目全放到国情里去(见 AiRulerBrief)；各国不一样的性格放最后
    public string SystemText(string person, string language, string more = "") => string.Join("\n",
        new[] { system, Of(heads, "catalog") }.Concat(acts.Select(act => act.id + "：" + act.note)).Concat(new[] { more, Of(languages, language), Of(persons, person) }).Where(line => line.Length > 0));

    // 一回办几件、动用国库几成：旧档没记的照默认
    public int Most(int set) => set > 0 ? Math.Min(set, acts_most) : max_acts;
    public int Spend(int set) => set > 0 ? Math.Min(set, spend_most) : spend;

    private int Chars(AiRulerAct act) => act.free switch { "name_chars" => name_chars, "title_name_chars" => title_name_chars, _ => 0 };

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

    // 发出的里头命中缓存的照缓存价
    public static double Cost(long sent, long cached, long received, (double sent, double received) price, double cachedPrice) =>
        Cost(sent - cached, received, price.sent, price.received) + Cost(cached, 0L, cachedPrice, 0d);

    // 接口自己报的用量(没报的是 0)；cached 是发出去的里头命中缓存的
    public static (long sent, long received, long cached) Used(JToken usage)
    {
        if (usage is not JObject) return (0L, 0L, 0L);
        long sent = (long?)usage["prompt_tokens"] ?? 0L, cached = (long?)usage["prompt_cache_hit_tokens"] ?? (long?)(usage["prompt_tokens_details"] as JObject)?["cached_tokens"] ?? 0L;
        return (sent, (long?)usage["completion_tokens"] ?? 0L, Math.Max(0L, Math.Min(sent, cached)));
    }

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
    public static string Body(string model, string system, string user, int limit, string limitKey = "max_tokens", JObject extra = null) => ScribeRules.With(new JObject
    {
        ["model"] = model, ["stream"] = false, [limitKey] = limit,
        ["messages"] = new JArray
        {
            new JObject { ["role"] = "system", ["content"] = system },
            new JObject { ["role"] = "user", ["content"] = user }
        }
    }, extra).ToString(Newtonsoft.Json.Formatting.None);

    // 整段回话：正文与接口自己报的用量(见 Used)
    public static (string text, long sent, long received, long cached) Read(string body)
    {
        try
        {
            JObject root = JObject.Parse(body);
            string text = (string)(root["choices"] as JArray)?.FirstOrDefault()?["message"]?["content"] ?? "";
            (long sent, long received, long cached) = Used(root["usage"]);
            return (text, sent, received, cached);
        }
        catch (Exception)
        {
            return ("", 0L, 0L, 0L);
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
    public AiRulerReply Parse(string text, int most = 0)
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
                if (item is not JObject made || reply.Orders.Count >= Most(most)) continue;
                AiRulerAct act = Find(Word(made["act"]).Trim());
                if (act == null) continue;
                var order = new AiRulerOrder { Act = act.id, Target = act.Points || act.aim ? Number(Word(made["target"])) : -1L };
                order.Value = Word(act.goals.Count > 0 ? made["goal"] ?? made["value"] : made["value"]).Trim().TrimEnd('%');
                if (act.goals.Count > 0 && !act.goals.Contains(order.Value)) order.Value = act.goals[0];
                if (act.values.Count > 0)
                {
                    string fit = act.values.Find(value => string.Equals(value, order.Value, StringComparison.OrdinalIgnoreCase));
                    if (fit == null) continue;
                    order.Value = fit;
                }
                if (act.free.Length > 0 && (order.Value = CleanName(order.Value, Chars(act))).Length == 0) continue;
                if (act.Points && order.Target < 0 || reply.Orders.Exists(other => other.Act == order.Act && (!act.many && !act.target || other.Target == order.Target && (act.target || other.Value == order.Value)))) continue;
                reply.Orders.Add(order);
            }
            reply.Plan = PlanOf(root["plan"] as JObject);
            return reply;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static readonly string[] StepKinds = { "friend", "take", "rest", "arm", "calm" };

    // 方略：没有一步写得清楚的不算
    public AiRulerPlan PlanOf(JObject made)
    {
        if (made == null) return null;
        var plan = new AiRulerPlan { years = (int)Math.Max(1L, Math.Min(plan_most_years, Whole(made["years"], plan_years))) };
        foreach (JToken item in made["steps"] as JArray ?? new JArray())
        {
            if (item is not JObject line || plan.steps.Count >= plan_steps) continue;
            var step = new AiRulerStep { kind = Word(line["do"]).Trim(), text = Tidy(Word(line["text"]), step_chars), target = Number(Word(line["target"])), size = Math.Max(0L, Whole(line["size"], 0L)) };
            if (!StepKinds.Contains(step.kind)) step.kind = "other";
            // 结好、取地要有对象；别的至少要有名目
            if (step.kind is "friend" or "take" && step.target < 0L || step.kind == "other" && step.text.Length == 0) continue;
            plan.steps.Add(step);
        }
        if (plan.steps.Count == 0) return null;
        plan.first = Ids(made["first"]);
        plan.spare = Ids(made["spare"]).Where(id => !plan.first.Contains(id)).ToList();
        plan.guard = Ids(made["guard"]).Where(id => !plan.first.Contains(id)).ToList();
        int[] share = Shares(Whole(made["army"], 0L), Whole(made["build"], 0L), Whole(made["relief"], 0L), Whole(made["keep"], 0L));
        (plan.army, plan.build, plan.relief, plan.keep) = (share[0], share[1], share[2], share[3]);
        return plan;
    }

    private static List<long> Ids(JToken list) => (list as JArray ?? new JArray()).Select(item => Number(Word(item))).Where(id => id >= 0L).Distinct().Take(4).ToList();

    internal static long Whole(JToken token, long otherwise) =>
        double.TryParse(Word(token).Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && Math.Abs(value) < 1e12 ? (long)Math.Round(value) : otherwise;

    // 凑成一百：没写的、写乱的不算，都没写就全存着
    public static int[] Shares(params long[] parts)
    {
        double total = parts.Sum(part => (double)Math.Max(0L, part));
        var share = new int[parts.Length];
        if (total <= 0d)
        {
            share[parts.Length - 1] = 100;
            return share;
        }
        for (int i = 0; i < parts.Length; i++) share[i] = (int)Math.Floor(Math.Max(0L, parts[i]) * 100d / total);
        share[parts.Length - 1] += 100 - share.Sum();
        return share;
    }

    // 自拟的名字：只留文字、数字与名字里常见的几个符号；太长的、没有字的不要
    public static string CleanName(string text, int most)
    {
        text = Regex.Replace(Regex.Replace(text ?? "", "<[^>]*>", ""), @"[^\p{L}\p{M}\p{Nd} '’·\-]", "").Trim(' ', '-', '·', '\'', '’');
        text = Regex.Replace(text, @"\s+", " ");
        if (!text.Any(char.IsLetter)) return "";
        if (text.Count(letter => letter >= 0x2E80) * 2 < text.Length) most *= 4;
        return text.Length <= most ? text : "";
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
