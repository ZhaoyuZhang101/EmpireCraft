using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一类实情怎么写给 AI、有哪几种说法(见根目录 Audience.json)
public sealed class AudienceFactKind
{
    public string kind = "", icon = "", note = "";
    // 说话人自己的私事：他没说的，才算隐瞒
    public bool own;
    public Dictionary<string, string> states = new();
}

// 一条实情：游戏里眼下真是什么样
public sealed class AudienceFact
{
    public string Id = "", State = "", Detail = "", Subject = "";
    // 这条实情是不是说话人自己的
    public bool Mine;
    public AudienceFactKind Kind;
}

// 话里的一条，照实情核过：1 属实、0 不实、2 隐瞒
public sealed class AudienceMark
{
    // Barred：问到了却谈不成的事
    public const int False = 0, True = 1, Hidden = 2, Barred = 3;
    public string icon = "", says = "", real = "";
    public int verdict;
}

// 一种条款(见 Audience.json 的 terms)：note 是写给 AI 的说法；war、peace 是交战时、平时谈不谈得；mutual 是两国都一样的
public sealed class AudienceTermKind
{
    public string id = "", icon = "", note = "";
    public bool war, peace, mutual;
    // 各档几年，空 = 一次办完；各档多少钱，按接济一次的几倍
    public List<int> years = new();
    public List<float> sizes = new();
    // 没有明码标价的：值来使一国全境的百分之几
    public float worth;
    // 一方屈居另一方之下的(称臣、内附)：肯不肯另看强弱与处境
    public bool submit;
    // 定了这一条，这几样就无从谈起；反过来也一样
    public List<string> bars = new();
    // 问话里提到这些字眼就是在问这一条(简、繁、英)
    public List<string> words = new();

    private static T At<T>(List<T> list, int size) => list.Count == 0 ? default : list[Math.Max(0, Math.Min(list.Count - 1, size - 1))];
    public int YearsOf(int size) => At(years, size);
    public float SizeOf(int size) => At(sizes, size);
    public int Most => Math.Max(1, Math.Max(years.Count, sizes.Count));
}

// 眼下能谈的一条。Ours 是受访国许的，两国都一样的也算在这边；Id 是给 AI 的编号
public sealed class AudienceOption
{
    public AudienceTermKind Kind;
    public string Id = "", Subject = "", Resource = "";
    public bool Ours;
    public long City = -1L;
    public string Key => Kind.id + ":" + (Ours ? 1 : 0) + ":" + (City >= 0L ? City.ToString() : Resource);
}

public sealed class AudienceReply
{
    public string Say = "", Mood = "";
    // 上天问话时君主表的态(obey 奉行、half 半从、reject 不从，空是没要他办事)与应允要办的事(见 AiRulerOmens.Heard)
    public string Heed = "", Charge = "";
    public bool Refused;
    public long Accuse = -1L;
    public readonly List<AudienceMark> Marks = new();
    public readonly List<string> Next = new();
    public readonly List<AudienceTermSay> Terms = new();
}

// 召见问对的规则(用户 2026-12-16)。数值、嘱咐、实情的说法都在根目录 Audience.json；
// 真假在这里照游戏给的实情核，不听 AI 自己说真说假；不碰世界对象，也不联网
public sealed class AudienceRules
{
    public int max_tokens = 3000, idle_seconds = 120, ask_chars = 60, say_chars = 110, mood_chars = 6, said_chars = 14, next_chars = 14, next_most = 3, marks_most = 4, charge_chars = 30, world_most = 6,
        keep_turns = 12, keep_people = 80, brief_turns = 4, named_most = 3, facts_most = 24, envoys_most = 4, crimes_most = 2;
    public int praise_favor = 5, praise_renown = 5, rebuke_favor = -8, rebuke_renown = -5, judge_gap_years = 1, press_favor = -3, believe_renown = 5,
        doubt_favor = -12, doubt_grievance = 15, both_favor = -5;
    public int aid_per_city = 15, aid_opinion = 20, decline_opinion = -6, feast_per_city = 2, feast_opinion = 4, opinion_most = 40, opinion_years = 20,
        envoy_gap_years = 3, ally_opinion = 30, pact_opinion = 10, access_opinion = 10;
    public float power_mark = 0.35f;
    // 成约：一方至多许几条、可割的城列几座、记几份约；意愿的几样比率；守约与背约的后果；恶到几分、强过几倍才敢背约
    public int terms_most = 4, clauses_most = 3, cities_most = 2, pacts_most = 60, unpaid_years = 2, power_bonus = 10, war_most = 60, pact_yearly = 3, pact_yearly_most = 30,
        breach_opinion = -40, breach_years = 10, trust_kept = 10, trust_broken = -25, wary_opinion = 25, renege_opinion = -60;
    // 称臣与内附：强一倍添多少、至多多少，四面受敌、国库空、都城法理属对方、同文同种、本已臣属各添多少；强过几倍才谈内附
    public int submit_power = 12, submit_power_most = 45, submit_beset = 15, submit_broke = 8, submit_core = 10, submit_kin = 6, submit_subject = 15;
    public float submit_ratio = 2f;
    // 回国请示：几个月回话、回话留几年、差多少以内肯还价、国主点过头的添多少
    public int consult_months = 2, reply_years = 2, counter_most = 30, approve_bonus = 10;
    public float worth_scale = 2f, offer_rate = 0.6f, cede_rate = 2f, later_rate = 0.7f, opinion_share = 4f, renege_ratio = 2.5f;
    public List<AudienceTermKind> terms = new();
    // 来意 → 条款
    public Dictionary<string, string> cores = new();
    // 各档的分界，从好到坏
    public List<float> money_years = new(), heart_marks = new(), corrupt_marks = new(), army_marks = new(), wealth_marks = new();
    public List<AudienceFactKind> facts = new();
    public Dictionary<string, string> languages = new(), heads = new(), scenes = new(), purposes = new(), candour = new(), say = new();
    // system_heaven：问的是交给 AI 执政的君主本人时添的(上天要他办事，他表态、应允，随后照办)
    public string system = "", system_terms = "", system_heaven = "";

    public string SystemText(string language, bool envoy = false, bool heaven = false) =>
        system + "\n" + (envoy ? system_terms + "\n" : "") + (heaven ? system_heaven + "\n" : "") + AiRulerRules.Of(languages, language);

    private static readonly string[] Heeds = { "obey", "half", "reject" };

    public string Say(string key, params object[] args) => say.TryGetValue(key, out string line) ? string.Format(line, args) : string.Join(" ", args);

    public AudienceFact Make(string kind, string state, string detail, string subject, bool mine)
    {
        AudienceFactKind found = facts.Find(item => item.kind == kind);
        return found == null || !found.states.ContainsKey(state) ? null
            : new AudienceFact { Kind = found, State = state, Detail = detail, Subject = subject, Mine = mine && found.own };
    }

    // 落在第几档：marks 从好到坏；up 为真时数越大越好
    public static int Step(double value, List<float> marks, bool up)
    {
        int at = 0;
        while (at < marks.Count && (up ? value < marks[at] : value > marks[at])) at++;
        return at;
    }

    public string FactLine(AudienceFact fact) => Say("fact", fact.Id, string.Format(fact.Kind.note, fact.Subject) + (fact.Mine ? Say("own") : ""),
        fact.Kind.states[fact.State], fact.Detail, string.Join(" ", fact.Kind.states.Select(state => state.Key + "=" + state.Value)));

    // ───────── 认回话 ─────────
    // 认不出来的返回空。编号对不上、说法不在清单里的不要：查不到实据就不标真假
    public AudienceReply Parse(string text, List<AudienceFact> known, string unsaid, List<AudienceOption> options = null)
    {
        JObject root = AiRulerRules.ObjectOf(text);
        if (root == null) return null;
        var reply = new AudienceReply
        {
            Say = AiRulerRules.Tidy(AiRulerRules.Word(root["say"]), say_chars).Trim('"', '“', '”', '「', '」'), Mood = AiRulerRules.Tidy(AiRulerRules.Word(root["mood"]), mood_chars),
            Refused = string.Equals(AiRulerRules.Word(root["refuse"]), "true", StringComparison.OrdinalIgnoreCase), Accuse = AiRulerRules.Number(AiRulerRules.Word(root["accuse"]))
        };
        if (reply.Say.Length == 0) return null;
        string heed = AiRulerRules.Word(root["heed"]).Trim();
        reply.Heed = Heeds.FirstOrDefault(word => string.Equals(word, heed, StringComparison.OrdinalIgnoreCase)) ?? "";
        // 不从的没有应允；奉行、半从却没写办什么的，算没要他办事
        reply.Charge = reply.Heed is "obey" or "half" ? AiRulerRules.Tidy(AiRulerRules.Word(root["charge"]), charge_chars) : "";
        if (reply.Heed != "reject" && reply.Charge.Length == 0) reply.Heed = "";
        AudienceFact Find(JToken token)
        {
            string id = AiRulerRules.Word(token).Trim();
            return known.Find(fact => string.Equals(fact.Id, id, StringComparison.OrdinalIgnoreCase));
        }
        var told = new HashSet<AudienceFact>();
        foreach (JToken item in root["claims"] as JArray ?? new JArray())
        {
            if (item is not JObject claim || reply.Marks.Count >= marks_most || Find(claim["fact"]) is not { } fact || told.Contains(fact)) continue;
            string state = AiRulerRules.Word(claim["state"]).Trim(), said = fact.Kind.states.Keys.FirstOrDefault(key => string.Equals(key, state, StringComparison.OrdinalIgnoreCase)) ??
                fact.Kind.states.FirstOrDefault(pair => pair.Value == state).Key;
            if (said == null) continue;
            told.Add(fact);
            string says = AiRulerRules.Tidy(AiRulerRules.Word(claim["says"]), said_chars);
            reply.Marks.Add(new AudienceMark
            {
                icon = fact.Kind.icon, says = says.Length > 0 ? says : fact.Detail, real = fact.Detail, verdict = said == fact.State ? AudienceMark.True : AudienceMark.False
            });
        }
        // 隐瞒只算他自己的私事：公事不提，未必是瞒
        foreach (JToken item in root["hide"] as JArray ?? new JArray())
            if (reply.Marks.Count < marks_most && Find(item) is { Mine: true } fact && told.Add(fact))
                reply.Marks.Add(new AudienceMark { icon = fact.Kind.icon, says = unsaid, real = fact.Detail, verdict = AudienceMark.Hidden });
        foreach (JToken item in root["next"] as JArray ?? new JArray())
        {
            string next = AiRulerRules.Tidy(AiRulerRules.Word(item), next_chars);
            if (next.Length > 0 && reply.Next.Count < next_most && !reply.Next.Contains(next)) reply.Next.Add(next);
        }
        foreach (JToken item in (options == null ? null : root["terms"]) as JArray ?? new JArray())
        {
            if (item is not JObject term || reply.Terms.Count >= terms_most) continue;
            string id = AiRulerRules.Word(term["term"]).Trim();
            AudienceOption option = options.Find(one => string.Equals(one.Id, id, StringComparison.OrdinalIgnoreCase));
            if (option == null || reply.Terms.Exists(old => old.key == option.Key)) continue;
            // 档位写坏了的按最低一档，不替他多许
            long size = AiRulerRules.Whole(term["size"], 1L);
            string stance = AiRulerRules.Word(term["stance"]).Trim();
            reply.Terms.Add(new AudienceTermSay
            {
                key = option.Key, refused = string.Equals(stance, "refuse", StringComparison.OrdinalIgnoreCase),
                // 对方白给的用不着请示
                asks = string.Equals(stance, "consult", StringComparison.OrdinalIgnoreCase) && (!option.Ours || option.Kind.mutual), size = (int)Math.Max(1L, Math.Min(option.Kind.Most, size))
            });
        }
        return reply;
    }

    // ───────── 成约 ─────────
    // 他这一答表了态的并进谈着的这一份：改口的照新的；一方许的条数有限，多了去掉最早谈的(来意那一条留着)
    // kept 是国主点过头的、正请示着的：列不下时先撤别的
    public List<AudienceTermSay> Merge(List<AudienceTermSay> draft, List<AudienceTermSay> said, List<AudienceOption> options, string core, List<string> kept = null)
    {
        List<AudienceTermSay> merged = draft.Select(old => new AudienceTermSay { key = old.key, refused = old.refused, on = old.on, size = old.size }).ToList();
        foreach (AudienceTermSay say in said)
        {
            AudienceTermSay old = merged.Find(item => item.key == say.key);
            if (old == null) merged.Add(new AudienceTermSay { key = say.key, refused = say.refused, size = say.size, on = !say.refused });
            else (old.on, old.refused, old.size) = (!say.refused && (old.on || old.refused), say.refused, say.refused ? old.size : say.size);
        }
        AudienceOption Of(AudienceTermSay say) => options.Find(option => option.Key == say.key);
        foreach (int side in new[] { 0, 1, 2 })
        {
            // 0 彼方许、1 此方许、2 不肯的
            List<AudienceTermSay> group = merged.Where(say => Of(say) is { } option && (say.refused ? 2 : option.Ours ? 1 : 0) == side && !(option.Ours && option.Kind.id == core)).ToList();
            int room = clauses_most - (side == 1 && merged.Exists(say => !say.refused && Of(say) is { Ours: true } option && option.Kind.id == core) ? 1 : 0);
            foreach (AudienceTermSay extra in group.OrderBy(say => kept?.Contains(say.key) == true).Take(Math.Max(0, group.Count - room))) merged.Remove(extra);
        }
        return merged;
    }

    private static bool Clash(AudienceTermKind one, AudienceTermKind other) => one.bars.Contains(other.id) || other.bars.Contains(one.id);

    // 定了 key 这一条，跟它不相容的都从约里拿下(还列着，点了可以换回来)
    public static void Prefer(List<AudienceTermSay> draft, List<AudienceOption> options, string key)
    {
        if (options.Find(option => option.Key == key) is not { } picked || draft.Find(say => say.key == key) is not { on: true, refused: false }) return;
        foreach (AudienceTermSay say in draft)
            if (say.key != key && options.Find(option => option.Key == say.key) is { } option && Clash(picked.Kind, option.Kind)) say.on = false;
    }

    // 国主点过头的、正请示着的：来使后来顺口许的别的条款挤不掉它，挤掉的是那些(用户 2026-12-17：内附已肯，被后许的借道挤出了约)
    public static void Hold(List<AudienceTermSay> draft, List<AudienceOption> options, List<string> kept)
    {
        foreach (string key in kept)
        {
            if (draft.Find(say => say.key == key) is not { refused: false } held) continue;
            held.on = true;
            Prefer(draft, options, key);
        }
    }

    // 问话里点到了哪几条
    public List<AudienceTermKind> Asked(string question) =>
        terms.Where(kind => kind.words.Exists(word => (question ?? "").IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();

    // 对方强过自己，一倍添一截，有封顶
    public int Awe(double ratio) => (int)Math.Round(Math.Min(submit_power_most, submit_power * Math.Log(Math.Max(1d, ratio), 2d)));

    // 到期的这一笔付不付得出：付得出记一年，付不出记欠着
    public bool Pay(AudienceClause clause, long money)
    {
        if (money < clause.money)
        {
            clause.missed++;
            return false;
        }
        clause.paid++;
        clause.missed = 0;
        return true;
    }

    private const double Year = 60d;

    // 从立约起满了几年
    public static int YearsIn(double at, double now) => (int)Math.Floor(Math.Max(0d, now - at) / Year + 0.0001d);

    // 岁币到 now 为止欠着几期：立约付头一期，往后每满一年一期
    public static int Owed(AudienceClause clause, double at, double now) => Math.Max(0, Math.Min(clause.years, 1 + YearsIn(at, now)) - clause.paid);

    // 岁币一共付了几成；没有岁币的算付清
    public static float PaidShare(AudiencePact pact)
    {
        int due = 0, paid = 0;
        foreach (AudienceClause clause in pact.clauses)
        {
            if (clause.id != "yearly") continue;
            due += clause.years;
            paid += Math.Min(clause.years, clause.paid);
        }
        return due == 0 ? 1f : paid / (float)due;
    }

    // 一份约添的好感：在行的年年添、有封顶；背了的扣一大笔按年淡去；了结的不再算
    public double PactOpinion(AudiencePact pact, double now)
    {
        if (pact.Active) return Math.Min(pact_yearly_most, pact_yearly * (1 + Math.Floor(Math.Max(0d, now - pact.at) / Year)));
        return pact.breaker < 0L ? 0d : breach_opinion * Math.Max(0d, 1d - (now - pact.over) / Year / Math.Max(1, breach_years));
    }

    // 信用：近年背过约的扣；没背过、有守满的(岁币没付清的不算)或守了一年以上的加
    public int Trust(IEnumerable<AudiencePact> pacts, long realm, double now)
    {
        bool good = false;
        foreach (AudiencePact pact in pacts)
        {
            if (pact.breaker == realm && now - pact.over < breach_years * Year) return trust_broken;
            good |= pact.kept && !pact.Defaulted(realm) || pact.Active && now - pact.at >= Year;
        }
        return good ? trust_kept : 0;
    }
}
