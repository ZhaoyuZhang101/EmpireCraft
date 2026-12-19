using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一问一答
public sealed class AudienceTurn
{
    public double at;
    // deal 是问完之后的处置(写给人看的字)；face 是当面对质的另一方
    public string era = "", ask = "", say = "", mood = "", deal = "", face = "";
    // 上天问交给 AI 执政的君主：他表的态与应允要办的事(见 AiRulerOmens.Heard)；别的问答为空
    public string heed = "", charge = "";
    public bool refused, pressed;
    public List<AudienceMark> marks = new();
    public List<string> next = new();
    // 他把事推到谁头上(族谱编号)
    public long accuse = -1L;
}

// 一个人历来的问答。按族谱编号认人，没有实体的人一样有
public sealed class AudienceRecord
{
    public long person = -1L;
    // 查得到实据的话里，几句真、几句假
    public int truths, lies;
    // 上回嘉许、申斥的时间
    public double judged = -1d;
    public double feasted = -1d;
    // 奉使在谈的这一份：替谁来、为什么来，谈到哪几条(见 AudienceParley)
    public string mission = "";
    public List<AudienceTermSay> terms = new();
    public List<AudienceTurn> turns = new();
}

// 来使遣人回国请示的一件事(见 AudienceConsults)
public sealed class AudienceConsult
{
    public const int Waiting = 0, Yes = 1, No = 2, More = 3;
    public long host = -1L, from = -1L, person = -1L;
    // what 是议的什么；note 是回话里的缘由，或另要的那一笔
    public string purpose = "", what = "", note = "";
    public List<string> asked = new();
    public List<AudienceTermSay> terms = new();
    public double at, due;
    public int state;
}

// 两国之间因来使攒下的情面
public sealed class AudienceTie
{
    public long a = -1L, b = -1L;
    public int value;
    public double at;
}

public sealed class AudienceLedger
{
    public List<AudienceRecord> people = new();
    public List<AudienceTie> ties = new();
    // 打发走的来使：受访国_来使国 → 时间
    public Dictionary<string, double> sent_home = new();
    // 历年之约，先立的在前(见 AudiencePacts)
    public List<AudiencePact> pacts = new();
    // 回国请示、还没了结的
    public List<AudienceConsult> consults = new();
}

// 召见问对的旧录，随存档。游戏与独立服务器都编：服务器那头没有人来问，原样带着。发问见 Audience
public static class AudienceBook
{
    private const double Year = 60d;
    private static AudienceLedger _data = new();
    private static AudienceRules _rules;

    public static int Revision { get; private set; }

    public static AudienceRules Rules
    {
        get
        {
            if (_rules != null) return _rules;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Audience.json");
                if (File.Exists(path)) _rules = JsonConvert.DeserializeObject<AudienceRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][召见] Audience.json 读取失败：{exception.Message}");
            }
            return _rules ??= new AudienceRules();
        }
    }

    public static void Touch() => Revision++;

    internal static List<AudiencePact> Pacts => _data.pacts;
    internal static List<AudienceConsult> Consults => _data.consults;

    public static AudienceConsult ConsultOf(Kingdom host, Kingdom from) =>
        _data.consults.Count == 0 || host == null || from == null ? null : _data.consults.Find(consult => consult.host == host.id && consult.from == from.id);

    public static AudienceRecord Of(long person) => _data.people.Find(record => record.person == person);

    public static AudienceRecord Open(long person)
    {
        AudienceRecord record = Of(person);
        if (record != null) return record;
        // 人太多时，丢最久没问过的
        if (_data.people.Count >= Rules.keep_people)
            _data.people.Remove(_data.people.OrderBy(old => old.turns.Count == 0 ? 0d : old.turns[old.turns.Count - 1].at).First());
        record = new AudienceRecord { person = person };
        _data.people.Add(record);
        return record;
    }

    public static void Add(long person, AudienceTurn turn)
    {
        AudienceRecord record = Open(person);
        record.truths += turn.marks.Count(mark => mark.verdict == AudienceMark.True);
        record.lies += turn.marks.Count(mark => mark.verdict == AudienceMark.False);
        record.turns.Add(turn);
        if (record.turns.Count > Rules.keep_turns) record.turns.RemoveRange(0, record.turns.Count - Rules.keep_turns);
        Touch();
    }

    // ───────── 来使 ─────────
    // 好感项 opinion_audience：来使受了什么待遇、两国的约守没守，双方都记着，随年月淡去
    public static int Opinion(Kingdom main, Kingdom target)
    {
        if (_data.ties.Count + _data.pacts.Count == 0 || main?.data == null || target?.data == null) return 0;
        AudienceTie tie = Tie(main.id, target.id);
        return (tie == null ? 0 : Value(tie)) + AudiencePacts.Opinion(main.id, target.id);
    }

    private static AudienceTie Tie(long a, long b) => _data.ties.Find(tie => tie.a == a && tie.b == b || tie.a == b && tie.b == a);

    private static int Value(AudienceTie tie) =>
        (int)Math.Round(tie.value * Math.Max(0d, 1d - (World.world.getCurWorldTime() - tie.at) / Year / Math.Max(1, Rules.opinion_years)));

    public static void Shift(Kingdom a, Kingdom b, int delta)
    {
        AudienceTie tie = Tie(a.id, b.id);
        if (tie == null) _data.ties.Add(tie = new AudienceTie { a = a.id, b = b.id });
        else tie.value = Value(tie);
        tie.value = Math.Max(-Rules.opinion_most, Math.Min(Rules.opinion_most, tie.value + delta));
        tie.at = World.world.getCurWorldTime();
        _data.ties.RemoveAll(old => old != tie && Value(old) == 0);
    }

    private static string Pair(Kingdom host, Kingdom from) => host.id + "_" + from.id;

    public static bool SentHome(Kingdom host, Kingdom from) => _data.sent_home.TryGetValue(Pair(host, from), out double at) &&
                                                                World.world.getCurWorldTime() - at < Rules.envoy_gap_years * Year;

    public static void SendHome(Kingdom host, Kingdom from)
    {
        double now = World.world.getCurWorldTime();
        foreach (string old in _data.sent_home.Where(pair => now - pair.Value >= Rules.envoy_gap_years * Year).Select(pair => pair.Key).ToList()) _data.sent_home.Remove(old);
        _data.sent_home[Pair(host, from)] = now;
        // 来使走了，请示的事也就了了
        _data.consults.RemoveAll(consult => consult.host == host.id && consult.from == from.id);
        Touch();
    }

    // ───────── 存档 ─────────
    public static void ResetWorldState()
    {
        _data = new AudienceLedger();
        AudiencePacts.Refresh();
        Touch();
    }

    public static AudienceLedger Save() => _data.people.Count + _data.ties.Count + _data.sent_home.Count + _data.pacts.Count + _data.consults.Count == 0 ? null : _data;

    public static void Load(AudienceLedger saved)
    {
        _data = saved ?? new AudienceLedger();
        _data.people = (_data.people ?? new List<AudienceRecord>()).Where(record => record is { person: >= 0 }).ToList();
        _data.ties = (_data.ties ?? new List<AudienceTie>()).Where(tie => tie != null).ToList();
        _data.sent_home ??= new Dictionary<string, double>();
        _data.pacts = (_data.pacts ?? new List<AudiencePact>()).Where(pact => pact != null).ToList();
        _data.consults = (_data.consults ?? new List<AudienceConsult>()).Where(consult => consult is { asked: not null, terms: not null }).ToList();
        foreach (AudienceConsult consult in _data.consults)
        {
            consult.terms = consult.terms.Where(say => say?.key != null).ToList();
            consult.asked = consult.asked.Where(key => key != null).ToList();
            consult.purpose ??= "";
            consult.what ??= "";
            consult.note ??= "";
        }
        foreach (AudiencePact pact in _data.pacts) pact.clauses = (pact.clauses ?? new List<AudienceClause>()).Where(clause => clause != null).ToList();
        foreach (AudienceRecord record in _data.people)
        {
            record.mission ??= "";
            record.terms = (record.terms ?? new List<AudienceTermSay>()).Where(say => say?.key != null).ToList();
            record.turns = (record.turns ?? new List<AudienceTurn>()).Where(turn => turn != null).ToList();
            foreach (AudienceTurn turn in record.turns)
            {
                turn.marks ??= new List<AudienceMark>();
                turn.next ??= new List<string>();
                turn.deal ??= "";
                turn.face ??= "";
            }
        }
        AudiencePacts.Refresh();
        Touch();
    }
}
