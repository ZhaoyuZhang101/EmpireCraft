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
    public const int False = 0, True = 1, Hidden = 2;
    public string icon = "", says = "", real = "";
    public int verdict;
}

public sealed class AudienceReply
{
    public string Say = "", Mood = "";
    public bool Refused;
    public long Accuse = -1L;
    public readonly List<AudienceMark> Marks = new();
    public readonly List<string> Next = new();
}

// 召见问对的规则(用户 2026-12-16)。数值、嘱咐、实情的说法都在根目录 Audience.json；
// 真假在这里照游戏给的实情核，不听 AI 自己说真说假；不碰世界对象，也不联网
public sealed class AudienceRules
{
    public int max_tokens = 3000, idle_seconds = 120, ask_chars = 60, say_chars = 110, mood_chars = 6, said_chars = 14, next_chars = 14, next_most = 3, marks_most = 4,
        keep_turns = 12, keep_people = 80, brief_turns = 4, named_most = 3, facts_most = 24, envoys_most = 4;
    public int praise_favor = 5, praise_renown = 5, rebuke_favor = -8, rebuke_renown = -5, judge_gap_years = 1, press_favor = -3, believe_renown = 5,
        doubt_favor = -12, doubt_grievance = 15, both_favor = -5;
    public int aid_per_city = 15, aid_opinion = 20, decline_opinion = -6, feast_per_city = 2, feast_opinion = 4, opinion_most = 40, opinion_years = 20,
        envoy_gap_years = 3, ally_opinion = 30, pact_opinion = 10, access_opinion = 10;
    public float power_mark = 0.35f;
    // 各档的分界，从好到坏
    public List<float> money_years = new(), heart_marks = new(), corrupt_marks = new(), army_marks = new(), wealth_marks = new();
    public List<AudienceFactKind> facts = new();
    public Dictionary<string, string> languages = new(), heads = new(), scenes = new(), purposes = new(), candour = new(), say = new();
    public string system = "";

    public string SystemText(string language) => system + "\n" + AiRulerRules.Of(languages, language);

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
    public AudienceReply Parse(string text, List<AudienceFact> known, string unsaid)
    {
        JObject root = AiRulerRules.ObjectOf(text);
        if (root == null) return null;
        var reply = new AudienceReply
        {
            Say = AiRulerRules.Tidy(AiRulerRules.Word(root["say"]), say_chars).Trim('"', '“', '”', '「', '」'), Mood = AiRulerRules.Tidy(AiRulerRules.Word(root["mood"]), mood_chars),
            Refused = string.Equals(AiRulerRules.Word(root["refuse"]), "true", StringComparison.OrdinalIgnoreCase), Accuse = AiRulerRules.Number(AiRulerRules.Word(root["accuse"]))
        };
        if (reply.Say.Length == 0) return null;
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
        return reply;
    }
}
