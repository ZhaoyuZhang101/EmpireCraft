using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 旧档：派官治理的省、道长官以前随所辖法理得国公，离任后爵位还留在身上，法理爵位名册上又早换了人。
// 每个帝国查一次(年结，见 EmpireCraftEmpireBehCheckMandate)。只收当过流官长官、又找不出别的来路的公：
// 受过册封或承袭、有虚封荣衔、有世爵食邑、名下有法理、本人是诸侯、出身皇族的都不动
public static class GovernorPeerageCleanup
{
    public static void Once(Empire empire)
    {
        if (empire?.data == null || empire.data.governor_peerage_cleaned) return;
        empire.data.governor_peerage_cleaned = true;
        HashSet<string> ranks = GovernorRanks(empire);
        if (ranks.Count == 0) return;
        string[] granted = { Fixed("personal_history_peerage_granted"), Fixed("personal_history_peerage_inherited") };
        int revoked = 0;
        foreach (PersonalClanIdentity person in SpecificClanManager._globalPersonLookup.Values.ToList())
        {
            if (person is not { is_alive: true }) continue;
            PersonView view = PersonView.Of(person);
            if (view.GetPeeragesLevel() != PeeragesLevel.peerages_3 || FactionPeople.EmpireOf(view) != empire) continue;
            if (!Governed(person, ranks) || Entitled(empire, person, view, granted)) continue;
            PeeragesLevel own = HeldPeerages.LevelOf(person);
            GentrySystem.SetLevel(person, own, level => level == PeeragesLevel.peerages_3);
            if (own == PeeragesLevel.peerages_6 && person.ambition == AmbitionSystem.Peerage) person.ambition_done = false;
            revoked++;
        }
        if (revoked > 0) LogService.LogInfo($"[EmpireCraft][爵位] {empire.GetEmpireFullName()} 收回历任流官身上的国公 {revoked} 人");
    }

    // 本朝派官治理的行政区长官的官名(布政使、按察使……)；同名也用在世袭封国、军府上的不算，分不清是哪一种
    private static HashSet<string> GovernorRanks(Empire empire)
    {
        var appointed = new HashSet<string>();
        var hereditary = new HashSet<string>();
        foreach (Kingdom kingdom in empire.kingdoms_list)
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.GetOffice() is not { } office) continue;
            string rank = LM.Get(DynastyNaming.RankKey(office.regimeType, office.officeType, kingdom));
            if (string.IsNullOrWhiteSpace(rank)) continue;
            // 封建制的国君爵位另按国家类别定(见 WesternPeerageRules)
            bool seat = kingdom.IsOfficialSeat() && kingdom.GetRegime()?.type != RegimeType.Feudalism;
            (seat ? appointed : hereditary).Add(rank);
        }
        appointed.ExceptWith(hereditary);
        return appointed;
    }

    // 族谱记的官名、生平里的就任离任(官名在句尾)有一处对得上
    private static bool Governed(PersonalClanIdentity person, HashSet<string> ranks)
    {
        if (ranks.Any(rank => person.fullOfficeName?.TrimEnd().EndsWith(rank) == true)) return true;
        if (person.personal_history == null) return false;
        string[] terms = { "personal_history_office_started", "personal_history_office_reappointed", "personal_history_office_left" };
        foreach (string term in terms)
        {
            string template = LM.Get(term);
            int at = template?.IndexOf("{0}") ?? -1;
            if (at < 0) continue;
            string before = template.Substring(0, at), after = template.Substring(at + 3);
            foreach (PersonalHistoryRecord record in person.personal_history)
                if (record?.content is { } text && text.StartsWith(before) && ranks.Any(rank => text.EndsWith(rank + after))) return true;
        }
        return false;
    }

    private static bool Entitled(Empire empire, PersonalClanIdentity person, PersonView view, string[] granted)
    {
        if (HeldPeerages.LevelOf(person) >= PeeragesLevel.peerages_3 || !string.IsNullOrWhiteSpace(person.prince_title)) return true;
        if (FactionPeople.IsLord(view) || FactionPeople.HasFief(view) && !KingdomRulers.RealmOf(view).IsOfficialSeat()) return true;
        if (PersonExtras.Get(view.Id) is { } extra && (extra.virtual_enfeoff || !string.IsNullOrEmpty(extra.honorary_peerage_key))) return true;
        if (empire.EmpireSpecificClan != null && person._specificClan != null && SpecificClanManager.SameLineage(person._specificClan, empire.EmpireSpecificClan)) return true;
        return person.personal_history?.Any(record => record != null &&
            (record.event_key is "personal_history_peerage_granted" or "personal_history_peerage_inherited" ||
             granted.Any(part => part.Length > 0 && record.content?.Contains(part) == true))) == true;
    }

    // 文本模板里 {0} 与 {1} 之间的固定部分("册封，获授"、"，前任为")，没记事件名的册封、承袭靠它认
    private static string Fixed(string key)
    {
        string template = LM.Get(key) ?? "";
        int start = template.IndexOf("{0}"), end = template.IndexOf("{1}");
        return start < 0 || end < start + 3 ? "" : template.Substring(start + 3, end - start - 3).Trim();
    }
}
