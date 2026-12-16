using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 生平与列传(用户 2026-10-19 选"生平补全与列传")：
//   · 死因：怎么死、死在哪、死于谁手写进生平(以前一律"逝世")。模组里赐死、兵变、清君侧、遇刺这些先登记死因
//     (Kill / NoteDeath)，原版的刀兵、疾病、寿终按死亡类型与最后的攻击者写；被杀的是要人时，下手的人生平也记一笔；
//   · 大事：就任、离任、加入派系、赴考、颁年号、生子这些例行公事以外的都算大事(记录时打上 major)。
//     生平超过上限、族谱瘦身时先删例行的，大事留着——以前只留第一条和最后几条，一生的起落全被删光；
//   · 列传：帝王、有爵有官、名将名臣，或生平里大事够多的人，生平页顶上有一段自动成文的列传
//     (籍贯出身、父祖、名号、一生大事、死因、谥号、子女)。
public static class BiographySystem
{
    // 生平里至多保留的大事条数(超过时删最早的大事)；已故者、族谱瘦身时的上限
    public const int MaxMajor = 24, MaxDeceasedMajor = 8;
    private const int ListedMajor = 10;

    #region 例行与大事

    private static readonly string[] RoutineKeys =
    {
        "personal_history_office_started", "personal_history_office_reappointed", "personal_history_office_left",
        "personal_history_joined_faction", "personal_history_exam_city_attended", "personal_history_exam_province_attended",
        "personal_history_exam_empire_attended", "personal_history_new_year_name", "personal_history_child_born",
        "personal_history_joined_cabinet", "personal_history_war_commander_dismissed", "personal_history_born"
    };

    private static List<Regex> _routine;
    private static string _routineLanguage;

    // 例行公事：内容套得上上面这几条文本的格式
    public static bool IsRoutine(string content)
    {
        if (string.IsNullOrEmpty(content)) return true;
        string language = LM.Get("personal_history_office_started");
        if (_routine == null || _routineLanguage != language)
        {
            _routineLanguage = language;
            _routine = RoutineKeys.Select(key => LM.Get(key)).Where(text => !string.IsNullOrEmpty(text))
                .Select(text => new Regex("^" + Regex.Replace(Regex.Escape(text), @"\\\{\d+\}", ".*") + "$",
                    RegexOptions.Compiled)).ToList();
        }
        foreach (Regex pattern in _routine)
            if (pattern.IsMatch(content)) return true;
        return false;
    }

    // 超过 cap 条时：第一条(出生)、最近 tail 条、至多 majors 条大事留下，其余例行的、过早的大事删去
    public static int Trim(List<PersonalHistoryRecord> history, int cap, int tail, int majors)
    {
        if (history == null || history.Count <= cap) return 0;
        var keep = new bool[history.Count];
        keep[0] = true;
        int kept = 1;
        for (int i = history.Count - 1; i >= Math.Max(1, history.Count - tail); i--)
        {
            keep[i] = true;
            kept++;
        }
        int majorKept = 0;
        for (int i = history.Count - 1; i >= 1 && kept < cap && majorKept < majors; i--)
        {
            if (keep[i] || history[i]?.major != true) continue;
            keep[i] = true;
            kept++;
            majorKept++;
        }
        for (int i = history.Count - 1; i >= 1 && kept < cap; i--)
        {
            if (keep[i]) continue;
            keep[i] = true;
            kept++;
        }
        int before = history.Count;
        var result = new List<PersonalHistoryRecord>(kept);
        for (int i = 0; i < history.Count; i++)
            if (keep[i]) result.Add(history[i]);
        history.Clear();
        history.AddRange(result);
        return before - history.Count;
    }

    #endregion

    #region 死因

    private sealed class Pending
    {
        public string Text;
        public long Killer = -1L;
        // 下手的人的族谱身份(下手的人没有实体时按它认，见 PersonView)
        public long KillerIdentity = -1L;
        public bool Executed;
        // 死因的种类(没给的按有没有凶手、是不是伏诛定，见 DeathCause)
        public DeathKind? Kind;
    }

    private static readonly Dictionary<long, Pending> PendingDeaths = new();

    public static void ResetWorldState()
    {
        PendingDeaths.Clear();
        LifeEvents.ResetWorldState();
        LifeChronicle.ResetWorldState();
        ScribeArchive.ResetWorldState();
        AiRulerBook.ResetWorldState();
        AudienceBook.ResetWorldState();
        PersonDeath.ResetWorldState();
        KingdomRulers.ResetWorldState();
        CourtBodies.ResetWorldState();
    }

    // 登记死因(一个短语，如"为某所杀"；写进生平时补上享年)，下一次这个人死时写进生平；死的是要人时 killer 的生平也记一笔
    public static void NoteDeath(Actor victim, string causeText, Actor killer = null, bool executed = false)
    {
        if (victim?.data == null || string.IsNullOrEmpty(causeText)) return;
        Remember(victim, new Pending
        {
            Text = causeText, Killer = killer?.data != null ? killer.id : -1L,
            KillerIdentity = killer?.data != null ? killer.GetPersonalIdentity()?.id ?? -1L : -1L, Executed = executed
        });
    }

    // 同上，下手的人按人认(没有实体的复仇者、挂名统领的仇家)；kind 给定死因种类(战场上斩杀记战死)
    public static void NoteDeath(Actor victim, string causeText, PersonView killer, bool executed = false, DeathKind? kind = null)
    {
        if (victim?.data == null || string.IsNullOrEmpty(causeText)) return;
        Remember(victim, new Pending
        {
            Text = causeText, Killer = killer.Exists ? killer.Id : -1L, KillerIdentity = killer.Identity?.id ?? -1L,
            Executed = executed, Kind = kind
        });
    }

    private static void Remember(Actor victim, Pending pending)
    {
        PendingDeaths[victim.id] = pending;
        if (PendingDeaths.Count > 256) PendingDeaths.Remove(PendingDeaths.Keys.First());
    }

    // 登记死因后让他死
    public static void Kill(Actor victim, string causeText, Actor killer = null, bool executed = false, bool destroy = false,
        bool countDeath = true)
    {
        if (!Killable(victim, countDeath)) return;
        NoteDeath(victim, causeText, killer, executed);
        victim.die(destroy, AttackType.Other, countDeath, countDeath);
    }

    // 同上，下手的人按人认；kind 给定死因种类
    public static void Kill(Actor victim, string causeText, PersonView killer, bool executed = false, bool destroy = false,
        bool countDeath = true, DeathKind? kind = null)
    {
        if (!Killable(victim, countDeath)) return;
        NoteDeath(victim, causeText, killer, executed, kind);
        victim.die(destroy, AttackType.Other, countDeath, countDeath);
    }

    // 杀得死：在世；穿越政权的元老几乎杀不死(见 TransmigrantSystem.Shield)、剧本人物戏份没演完不死，挡下的不登记死因
    private static bool Killable(Actor victim, bool countDeath)
    {
        if (victim?.data == null || victim.isRekt() || !victim.isAlive()) return false;
        if (TransmigrantSystem.Shield(victim, AttackType.Other, countDeath)) return false;
        return !EmpireCraft.Scripts.GeneralSystems.WorldMap.ScenarioEventSystem.Shield(victim, countDeath);
    }

    public static bool WasExecuted(Actor actor) =>
        actor?.data != null && PendingDeaths.TryGetValue(actor.id, out Pending pending) && pending.Executed;

    // 死因(地图上的人身故，ActorPatch.Die 经 PersonDeath)：先看登记的(取走)，没有就按原版死因与最后的攻击者。
    // 给出写进生平的一句(withText 为假时不拼，没有族谱身份的人不写生平)、下手的人、死因种类、是不是伏诛
    public static string DeathCause(Actor actor, AttackType type, bool withText, out PersonView killer, out DeathKind kind,
        out bool executed)
    {
        killer = default;
        executed = false;
        int age = actor?.data == null ? 0 : Math.Max(0, (int)Math.Round((double)actor.getAge()));
        if (actor?.data != null && PendingDeaths.TryGetValue(actor.id, out Pending pending))
        {
            PendingDeaths.Remove(actor.id);
            killer = pending.Killer > 0 || pending.KillerIdentity > 0 ? PersonView.Of(pending.Killer, pending.KillerIdentity) : default;
            executed = pending.Executed;
            // 没给种类的：伏诛、死于人手；别的(夭折、坠马、宫闱意外……)同以前名将名臣记"病逝"
            kind = pending.Kind ?? (executed ? DeathKind.Executed : killer.Exists ? DeathKind.Killed : DeathKind.Illness);
            return withText ? string.Format(LM.Get("death_custom"), pending.Text, age) : null;
        }
        if (actor?.attackedBy is BaseSimObject by && !by.isRekt() && by.isActor() && by.a != actor &&
            type is AttackType.Weapon or AttackType.Explosion or AttackType.Fire or AttackType.Poison)
        {
            killer = PersonView.Of(by.a);
            // 同归于尽的(凶手也已倒下)：按族谱认
            if (!killer.Exists) killer = PersonView.Of(by.a.GetPersonalIdentity());
            kind = type is AttackType.Weapon or AttackType.Explosion ? DeathKind.Battle : DeathKind.Killed;
            return withText ? string.Format(LM.Get("death_killed"), Place(actor), Who(by.a), age) : null;
        }
        kind = type switch
        {
            AttackType.Age => DeathKind.Natural,
            AttackType.Weapon or AttackType.Explosion => DeathKind.Battle,
            _ => DeathKind.Illness
        };
        if (!withText) return null;
        string place = Place(actor);
        string key = type switch
        {
            AttackType.Age => "death_age",
            AttackType.Weapon or AttackType.Explosion => "death_battle",
            AttackType.Plague or AttackType.Infection or AttackType.Tumor or AttackType.AshFever => "death_illness",
            AttackType.Starvation => "death_starved",
            AttackType.Poison => "death_poison",
            AttackType.Fire or AttackType.Acid => "death_fire",
            AttackType.Drowning or AttackType.Water => "death_drowned",
            AttackType.Eaten => "death_eaten",
            _ => "death_other"
        };
        return string.Format(LM.Get(key), place, age);
    }

    private static string Place(Actor actor)
    {
        City city = actor?.current_tile?.zone_city ?? actor?.city;
        string name = city?.data != null && !city.isRekt() ? city.GetCityName() : "";
        return string.IsNullOrWhiteSpace(name) ? LM.Get("death_place_wild") : name;
    }

    private static string Who(Actor actor)
    {
        string name = actor?.getName() ?? "";
        string realm = actor?.kingdom?.data != null && actor.kingdom.isCiv() ? actor.kingdom.GetKingdomName() : "";
        return string.IsNullOrEmpty(realm) ? name : string.Format(LM.Get("death_killer_of"), realm, name);
    }

    // 要人：在位的君主、有官职、有爵位封号、名将名臣
    public static bool Notable(Actor actor) =>
        actor?.data != null && (actor.IsRulerPerson() || actor.IsOnOffice() || (actor.GetOwnedTitle()?.Count ?? 0) > 0 ||
                                FamousTalentSystem.IsFamous(actor) || actor.isCityLeader());

    // 死于人手(要人死了，下手的人记一笔、杀亲之仇、命案律法)：实体与族谱人同一处，见 PersonDeath.RecordKiller

    // 一句生平(大事)，人不在、没族谱身份的跳过
    public static void Note(Actor actor, string text, Actor related = null)
    {
        if (actor?.data == null || actor.isRekt() || string.IsNullOrEmpty(text) || actor.GetPersonalIdentity() == null) return;
        actor.RecordPersonalHistory(text, relatedActorId: related?.data != null ? related.id : -1L, major: true);
    }

    public static string Format(string key, params object[] args) => string.Format(LM.Get(key), args);

    #endregion

    #region 列传

    // 一段自动成文的列传；不够立传的返回空
    public static string Compose(PersonalClanIdentity person)
    {
        if (person == null) return "";
        // 连同在位时的大事(见 LifeChronicle)
        List<PersonalHistoryRecord> history = LifeChronicle.Of(person);
        List<PersonalHistoryRecord> majors = history.Where(record => record != null && record.major).OrderBy(record => record.timestamp).ToList();
        TalentRecord talent = FamousTalentSystem.OfActorId(person.actor_id);
        bool titled = person.ownedTitleNames?.Count > 0 || !string.IsNullOrWhiteSpace(person.PeeragesLevel) ||
                      !string.IsNullOrWhiteSpace(person.posthumous_name) || !string.IsNullOrWhiteSpace(person.prince_title);
        if (!titled && talent == null && majors.Count(record => !IsDeath(record)) < 3) return "";

        var text = new StringBuilder();
        string name = string.IsNullOrWhiteSpace(person.name) ? "?" : person.name;
        text.Append(string.IsNullOrWhiteSpace(person.birthplace)
            ? string.Format(LM.Get("biography_opening"), name)
            : string.Format(LM.Get("biography_opening_place"), name, person.birthplace));
        PersonalClanIdentity father = person.father > 0 ? SpecificClanManager.getPerson(person.father) : null;
        if (!string.IsNullOrWhiteSpace(father?.name)) text.Append(string.Format(LM.Get("biography_father"), father.name));
        text.Append(LM.Get("biography_period"));
        if (talent != null)
        {
            string title = FamousTalentSystem.TitleText(talent);
            text.Append(string.Format(LM.Get("biography_talent"), FamousTalentSystem.RankName(talent.rank),
                FamousTalentSystem.KindName(talent.kind), string.IsNullOrEmpty(title) ? "" : string.Format(LM.Get("biography_title"), title)));
        }
        List<PersonalHistoryRecord> deeds = majors.Where(record => !IsDeath(record)).ToList();
        // 少年、求学的一两件写在前头
        foreach (PersonalHistoryRecord record in history.Where(record => record?.event_key != null && (record.event_key.StartsWith("life_study", StringComparison.Ordinal) ||
                     record.event_key.StartsWith("life_youth", StringComparison.Ordinal))).OrderBy(record => record.timestamp).Take(2))
            text.Append(Sentence(record.content));
        foreach (PersonalHistoryRecord record in Highlights(deeds)) text.Append(Sentence(record.content));
        text.Append(PersonalTieSystem.Describe(person));
        text.Append(AmbitionSystem.Describe(person));
        PersonalHistoryRecord death = majors.LastOrDefault(IsDeath) ?? history.LastOrDefault(IsDeath);
        if (death != null) text.Append(Sentence(death.content));
        if (!string.IsNullOrWhiteSpace(person.posthumous_name))
            text.Append(string.Format(LM.Get("biography_posthumous"), person.posthumous_name));
        int sons = 0, daughters = 0;
        foreach (long id in person.children ?? new List<long>())
        {
            PersonalClanIdentity child = SpecificClanManager.getPerson(id);
            if (child == null) continue;
            if (child.sex == ActorSex.Male) sons++;
            else daughters++;
        }
        if (sons + daughters > 0) text.Append(string.Format(LM.Get("biography_children"), sons, daughters));
        return text.ToString();
    }

    // 大事太多时挑着写：即位改元、战事、疆域在前，其余按先后补；挑完仍按时序
    private static IEnumerable<PersonalHistoryRecord> Highlights(List<PersonalHistoryRecord> deeds)
    {
        if (deeds.Count <= ListedMajor) return deeds;
        int Weight(PersonalHistoryRecord record) => record.event_key switch
        {
            "reign_throne" => 5, "war_reign" or "war_capture" => 3, "reign_land" => 2, "reign_dipl" or "reign_inst" or "reign_person" => 1, _ => 4
        };
        return deeds.Select((record, index) => (record, index)).OrderByDescending(item => Weight(item.record)).ThenByDescending(item => item.index)
            .Take(ListedMajor).OrderBy(item => item.index).Select(item => item.record);
    }

    // 史书条目多半没有句末标点：补上
    private static string Sentence(string content)
    {
        string text = (content ?? "").Trim();
        return text.Length == 0 || "。！？；.!?;".IndexOf(text[text.Length - 1]) >= 0 ? text : text + LM.Get("biography_period");
    }

    private static bool IsDeath(PersonalHistoryRecord record) => record?.event_key == DeathKey;

    public const string DeathKey = "death";

    #endregion
}
