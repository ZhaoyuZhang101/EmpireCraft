using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一个人的完整生平(用户 2026-12-16 "人物的历史记录还是太贫瘠了")：自己名下的记录，加上他在位时国史里的大事、史书上点了他名的事。
//   · 国史的事只在看的时候并进来，不另存一份，存档不涨；生平页、列传、修史都从这里取；
//   · 同一件事几种说法照 HistoryTwins 并成一条；接连换派的收成一条(旧档里攒下的也管)。
public static class LifeChronicle
{
    private static PersonalClanIdentity _who;
    private static double _at = -1d;
    private static int _own;
    private static List<PersonalHistoryRecord> _told;

    public static void ResetWorldState()
    {
        _who = null;
        _told = null;
    }

    public static List<PersonalHistoryRecord> Of(PersonalClanIdentity person)
    {
        if (person == null || World.world == null) return new List<PersonalHistoryRecord>();
        double now = World.world.getCurWorldTime();
        int own = person.personal_history?.Count ?? 0;
        if (_told != null && _who == person && _own == own && now >= _at && now - _at < 5d) return new List<PersonalHistoryRecord>(_told);
        _who = person;
        _own = own;
        _at = now;
        _told = Read(person);
        return new List<PersonalHistoryRecord>(_told);
    }

    // 他当君主的那几朝(帝国、王国、已亡的帝国)
    public static List<(NationAnnals annals, AnnalsReign reign)> Reigns(PersonalClanIdentity person)
    {
        var found = new List<(NationAnnals, AnnalsReign)>();
        void Look(NationAnnals annals)
        {
            foreach (AnnalsReign reign in annals?.Reigns ?? new List<AnnalsReign>())
                if (reign.Identity == person) found.Add((annals, reign));
        }
        if (person == null || World.world == null) return found;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
            if (empire?.data != null && Pages(empire).Any(page => Ruled(page, person))) Look(NationAnnals.Of(empire));
        foreach (FallenEmpireRecord record in FallenEmpireRecords.Records)
            if (record != null && ModClass.EMPIRE_MANAGER?.get(record.id) == null && FallenEmpireRecords.Histories(record).Any(page => Ruled(page, person)))
                Look(NationAnnals.Of(record));
        long id = person.actor_id;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt() || !kingdom.isCiv() || kingdom.IsEmpire()) continue;
            if (kingdom.RulerPerson().Identity == person || id > 0 && kingdom.data.past_rulers?.Any(entry => entry != null && entry.id == id) == true)
                Look(NationAnnals.Of(kingdom));
        }
        return found;
    }

    private static IEnumerable<EmpireCraftHistory> Pages(Empire empire) =>
        (empire.data.history ?? new List<EmpireCraftHistory>()).Concat(new[] { empire.data.currentHistory }).Where(page => page != null);

    // 旧史册没记族谱身份的按单位编号、名字认
    private static bool Ruled(EmpireCraftHistory page, PersonalClanIdentity person) =>
        page != null && (page.identity_id > 0 ? page.identity_id == person.id
            : page.id > 0 && page.id == person.actor_id || !string.IsNullOrEmpty(page.emperor) && page.emperor == person.name);

    private static List<PersonalHistoryRecord> Read(PersonalClanIdentity person)
    {
        List<PersonalHistoryRecord> own = FoldFactions((person.personal_history ?? new List<PersonalHistoryRecord>()).Where(record => record != null)
            .OrderBy(record => record.timestamp).ToList());
        var all = new List<PersonalHistoryRecord>(own);
        foreach ((NationAnnals annals, AnnalsReign reign) in Reigns(person))
            foreach (AnnalsEvent item in reign.Events)
                if (!string.IsNullOrWhiteSpace(item.Text)) all.Add(From(item.Time, item.Era + item.Month, item.Text, item.Kind, annals.Name));
        // 别人在位时史书上点了他名的事
        if (person.actor_id > 0)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
                foreach (EmpireCraftHistory page in empire?.data == null ? Enumerable.Empty<EmpireCraftHistory>() : Pages(empire))
                {
                    if (Ruled(page, person) || page.descriptions == null) continue;
                    foreach (HistoryDescription item in page.descriptions)
                        if (item != null && item.actor_id == person.actor_id && !string.IsNullOrWhiteSpace(item.description))
                            all.Add(From(item.timestamp, TerminalIntel.Strip(item.time ?? "").Trim(), TerminalIntel.Strip(item.description).Trim(),
                                NationAnnals.Person, page.empire_name));
                }
        if (all.Count == own.Count) return own;
        // 剧本前史没有时刻，排在最前
        all = all.Select((record, index) => (record, index)).OrderBy(item => item.record.timestamp < 0d ? -1d : item.record.timestamp)
            .ThenBy(item => item.index).Select(item => item.record).ToList();
        int[] into = NationAnnals.Twins.Fold(all.Select(record => (record.timestamp, record.content ?? "")).ToList());
        var told = new List<PersonalHistoryRecord>();
        var seen = new HashSet<(double, string)>();
        for (int i = 0; i < all.Count; i++)
            if (into[i] == i && seen.Add((Math.Round(all[i].timestamp), (all[i].content ?? "").Trim()))) told.Add(all[i]);
        return told;
    }

    private static PersonalHistoryRecord From(double time, string date, string text, string kind, string realm) => new()
    {
        timestamp = time >= 0d ? time : -1d, date = date, content = text, kingdom_name = realm ?? "", major = true,
        event_key = kind switch
        {
            NationAnnals.War => "war_reign", NationAnnals.Throne => "reign_throne", NationAnnals.Land => "reign_land",
            NationAnnals.Diplomacy => "reign_dipl", NationAnnals.Institution => "reign_inst", _ => "reign_person"
        }
    };

    private static string _joinedText, _joinedHead = "", _joinedTail = "";

    // 旧档里入派的记录没有键，按句式认
    private static bool IsJoin(PersonalHistoryRecord record)
    {
        if (record.event_key == LifeEvents.FactionKey) return true;
        string pattern = LM.Get("personal_history_joined_faction");
        if (_joinedText != pattern)
        {
            _joinedText = pattern;
            int hole = pattern.IndexOf("{0}", StringComparison.Ordinal);
            _joinedHead = hole < 0 ? pattern : pattern.Substring(0, hole);
            _joinedTail = hole < 0 ? "" : pattern.Substring(hole + 3);
        }
        return string.IsNullOrEmpty(record.event_key) && _joinedHead.Length + _joinedTail.Length > 0 && record.content != null &&
               record.content.StartsWith(_joinedHead, StringComparison.Ordinal) && record.content.EndsWith(_joinedTail, StringComparison.Ordinal);
    }

    private static List<PersonalHistoryRecord> FoldFactions(List<PersonalHistoryRecord> history)
    {
        List<int> joins = Enumerable.Range(0, history.Count).Where(i => IsJoin(history[i])).ToList();
        if (joins.Count < 2) return history;
        HashSet<int> drop = LifeEventRules.FoldJoins(joins.Select(i => (history[i].timestamp / 60d, history[i].content)).ToList(), LifeEvents.Rules.faction_merge_years);
        var gone = new HashSet<int>(drop.Select(at => joins[at]));
        return history.Where((_, i) => !gone.Contains(i)).ToList();
    }
}
