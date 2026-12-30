using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 要人的人生小事：少年求学、师友交游、为官赈灾修渠、将军练兵、晚年养病……每年轮一遍君主、朝官、城主、统领、有爵的人与君主的少年子女，
// 按 LifeEvents.json 抽一件记进生平。另管几处把已发生的事记到本人名下：战场胜败、奏议准驳、入派、遗言。
//   · 只管要人，分帧做；一生、一年各有上限，免得存档膨胀；
//   · 键以 life_ 开头的算小事(不占大事的名额，见 BiographySystem)，瘦身时先删。
public static class LifeEvents
{
    public const string Prefix = "life_", FactionKey = "faction_joined", FileName = "LifeEvents.json";
    private const double Year = 60d;

    private static readonly YearlySlices Slices = new("人生事件");
    private static double _last = -1d;
    private static int _told;
    private static LifeEventRules _rules;

    public static LifeEventRules Rules
    {
        get
        {
            if (_rules != null) return _rules;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _rules = JsonConvert.DeserializeObject<LifeEventRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][人生事件] {FileName} 读取失败：{exception.Message}");
            }
            return _rules ??= new LifeEventRules();
        }
    }

    public static bool IsMinor(string key) => key != null && key.StartsWith(Prefix, StringComparison.Ordinal);

    public static void ResetWorldState()
    {
        Slices.Cancel();
        _last = -1d;
    }

    // ───────── 年度 ─────────
    public static void TryYearlyScan()
    {
        if (World.world == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_last >= 0d && now >= _last && now - _last < Year) return;
        bool first = _last < 0d;
        _last = now;
        // 读档、开局头一年不结，错开别的年结
        if (first) return;
        _told = 0;
        Slices.StartEach(People, Live, Math.Max(1, Rules.people_per_step));
    }

    private static List<PersonView> People()
    {
        var seen = new HashSet<long>();
        var people = new List<PersonView>();
        void Add(PersonView person)
        {
            if (person.Exists && person.Alive && person.Identity != null && seen.Add(person.Identity.id)) people.Add(person);
        }
        foreach (Kingdom kingdom in World.world.kingdoms.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt() || !kingdom.isCiv()) continue;
            PersonView ruler = kingdom.RulerPerson();
            Add(ruler);
            int children = 0;
            foreach (long id in ruler.Identity?.children ?? new List<long>())
            {
                PersonalClanIdentity child = SpecificClanManager.getPerson(id);
                if (child?.is_alive != true || child.age < 6 || child.age > Rules.youth_age) continue;
                Add(PersonView.Of(child));
                if (++children >= Rules.ruler_children) break;
            }
        }
        foreach (OfficeObject office in OfficeManager.Offices.Values.ToList())
            if (office != null && office.actor_id > 0) Add(office.GetHolder());
        foreach ((Kingdom _, CorpsData corps) in CorpsSystem.All().ToList()) Add(CorpsSystem.GeneralView(corps));
        foreach (TalentRecord talent in FamousTalentSystem.Alive().ToList()) Add(FamousTalentSystem.ViewOf(talent));
        return people;
    }

    private static void Live(PersonView listed)
    {
        // 名单是开轮时点的，隔着帧做：按族谱身份重认一遍
        PersonView person = PersonView.Of(listed.Identity);
        if (_told >= Rules.max_per_year || !person.Alive || person.Identity == null) return;
        bool youth = person.Age <= Rules.youth_age;
        if (UnityEngine.Random.value >= (youth ? Rules.youth_chance : Rules.yearly_chance)) return;
        List<PersonalHistoryRecord> history = person.Identity.personal_history;
        if (history != null && history.Count(record => IsMinor(record?.event_key)) >= Rules.max_per_life) return;
        LifeEventConfig chosen = Rules.Pick(SituationOf(person, youth), UnityEngine.Random.value);
        if (chosen != null) Tell(person, chosen);
    }

    private static LifeSituation SituationOf(PersonView person, bool youth)
    {
        City city = person.City;
        var who = new LifeSituation
        {
            Age = person.Age, Era = FactorySystem.EraOf(city), Intelligence = person.Stat("intelligence"), Stewardship = person.Stat("stewardship"),
            Warfare = person.Stat("warfare"), HasTrait = person.HasTrait, Famine = FamineUnrestSystem.InFamine(city),
            War = person.Kingdom != null && CorpsSystem.IsAtWar(person.Kingdom),
            YearsSince = id =>
            {
                PersonalHistoryRecord past = person.Identity.personal_history?.LastOrDefault(record => record?.event_key == Prefix + id);
                return past == null ? -1d : Math.Max(0d, (World.world.getCurWorldTime() - past.timestamp) / Year);
            }
        };
        if (youth) who.Roles.Add("youth");
        if (person.IsKing) who.Roles.Add("ruler");
        else if (person.IsCityLeader) who.Roles.Add("city");
        else if (person.InOffice) who.Roles.Add("court");
        if (CorpsSystem.IsGeneral(person)) who.Roles.Add("general");
        if (person.Identity.ownedTitleNames?.Count > 0 || !string.IsNullOrWhiteSpace(person.Identity.PeeragesLevel)) who.Roles.Add("noble");
        return who;
    }

    private static void Tell(PersonView person, LifeEventConfig chosen)
    {
        City city = person.City;
        string place = city?.data != null ? city.GetCityName() : person.Identity.birthplace;
        if (string.IsNullOrWhiteSpace(place)) return;
        PersonView companion = default;
        if (!string.IsNullOrEmpty(chosen.companion))
        {
            companion = Companion(person, chosen.companion);
            if (!companion.Exists) return;
        }
        if (chosen.writes)
        {
            // 书真写成了才记(城里要有藏书的地方)
            Book book = LibrarySystem.WriteBy(person, city);
            if (book == null) return;
            Put(person, chosen.id, string.Format(LM.Get("lifeev_" + chosen.id), place, book.name), default);
        }
        else Put(person, chosen.id, string.Format(LM.Get("lifeev_" + chosen.id), place, companion.Exists ? companion.Name : ""), companion);
        if (companion.Exists && !string.IsNullOrEmpty(chosen.companion_id))
            Put(companion, chosen.companion_id, string.Format(LM.Get("lifeev_" + chosen.companion_id), place, person.Name), person);
        if (chosen.renown != 0) person.AddRenown(chosen.renown);
        if (chosen.money != 0 && person.Money + chosen.money >= 0) person.AddMoney(chosen.money);
        _told++;
    }

    private static void Put(PersonView person, string id, string text, PersonView related) =>
        person.Note(text, Prefix + id, related.Exists ? related.Id : -1L, related.Identity?.id ?? -1L);

    // 同行的人从本国的朝官、城主、统领里找
    private static PersonView Companion(PersonView person, string kind)
    {
        Kingdom kingdom = person.Kingdom;
        if (kingdom == null) return default;
        if (kind == "ruler")
        {
            PersonView ruler = kingdom.RulerPerson();
            return ruler.Alive && ruler.Identity != null && ruler.Identity != person.Identity ? ruler : default;
        }
        if (kind == "child")
        {
            foreach (long id in person.Identity.children ?? new List<long>())
                if (SpecificClanManager.getPerson(id) is { is_alive: true } child && child.age is >= 6 and <= 20) return PersonView.Of(child);
            return default;
        }
        int age = person.Age;
        var near = new List<PersonView>();
        Empire empire = kingdom.GetEmpire();
        IEnumerable<PersonView> circle = empire != null && !empire.isRekt() ? Colleagues(empire)
            : kingdom.getCities().Select(city => city.LeaderPerson());
        foreach (PersonView listed in circle)
        {
            // 名单隔着帧用，落成过的人可能已经并回：按族谱身份重认
            PersonView other = PersonView.Of(listed.Identity);
            if (!other.Alive || other.Identity == null || other.Identity == person.Identity) continue;
            int gap = other.Age - age;
            if (kind == "elder" ? gap >= 15 : kind == "younger" ? gap <= -8 && other.Age >= 18 : Math.Abs(gap) <= 10) near.Add(other);
        }
        return near.Count == 0 ? default : near[UnityEngine.Random.Range(0, near.Count)];
    }

    private static Empire _circleOf;
    private static double _circleAt = -1d;
    private static List<PersonView> _circle;

    // 一国的朝官一年里常要找好几回，同一时刻的收齐一次
    private static List<PersonView> Colleagues(Empire empire)
    {
        double now = World.world.getCurWorldTime();
        if (_circle != null && _circleOf == empire && Math.Abs(_circleAt - now) < 5d) return _circle;
        _circleOf = empire;
        _circleAt = now;
        return _circle = FactionPeople.OfficeHolders(empire);
    }

    // ───────── 已发生的事记到本人名下 ─────────
    // 战场胜败：capture 克城、defend 守住、underdog 以寡破众、defeat 兵败。同一种隔几年才再记(克城每座都记)
    public static void Battle(PersonView general, string place, string deed, float men = 0f, float foes = 0f)
    {
        if (!general.Alive || general.Identity == null || string.IsNullOrWhiteSpace(place)) return;
        string key = deed == "capture" ? "war_capture" : Prefix + "war_" + deed;
        // 以寡击众的写明多少人对多少人
        string text = string.Format(LM.Get("lifeev_war_" + deed), place, CorpsSystem.ShortStrength(men), CorpsSystem.ShortStrength(foes));
        List<PersonalHistoryRecord> history = general.Identity.personal_history;
        double now = World.world.getCurWorldTime();
        for (int i = (history?.Count ?? 0) - 1; i >= 0; i--)
        {
            PersonalHistoryRecord past = history[i];
            if (past == null) continue;
            if (now - past.timestamp >= Rules.battle_gap_years * Year) break;
            if (past.event_key == key && (deed != "capture" || past.content == text)) return;
        }
        general.Note(text, key);
    }

    // 奏议收场：领头上奏的那位记一笔
    public static void Memorial(PersonView proposer, string issue, bool done)
    {
        if (!proposer.Alive || proposer.Identity == null || string.IsNullOrWhiteSpace(issue)) return;
        proposer.Note(string.Format(LM.Get(done ? "lifeev_memorial_done" : "lifeev_memorial_rejected"), issue),
            done ? "office_memorial" : Prefix + "office_memorial");
    }

    // 入派：几年里接连换派的只留最后一次，换回原来那派的不另记
    public static void JoinedFaction(PersonView person, string faction)
    {
        if (person.Identity == null) return;
        string text = string.Format(LM.Get("personal_history_joined_faction"), faction);
        List<PersonalHistoryRecord> history = person.Identity.personal_history;
        if (history != null)
        {
            double now = World.world.getCurWorldTime();
            for (int i = history.Count - 1; i >= 0; i--)
            {
                PersonalHistoryRecord past = history[i];
                if (past?.event_key != FactionKey) continue;
                if (past.content == text) return;
                if (now - past.timestamp >= Rules.faction_merge_years * Year) break;
                history.RemoveAt(i);
            }
        }
        person.Note(text, FactionKey);
    }

    // 遗言：病故、寿终的要人临终一句，写在死讯前头
    public static void LastWords(PersonView person, int age)
    {
        if (person.Identity == null || age < Rules.old_age || UnityEngine.Random.value >= Rules.last_words_chance) return;
        person.Note(LM.Get("lifeev_last_words_" + UnityEngine.Random.Range(1, Math.Max(2, Rules.last_words + 1))), Prefix + "last_words");
    }
}
