using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

public static partial class CorpsSystem
{
    // 军事页「换将」可挑的人：名将、武官、带过兵的、宗室；资格同自己挑人时一样(见 Eligible、Banned)，武略高的在先
    public static List<PersonView> Candidates(Kingdom kingdom, int most)
    {
        var pool = new Dictionary<long, PersonView>();
        if (kingdom?.data == null || kingdom.isRekt()) return new List<PersonView>();
        Empire empire = kingdom.GetEmpire();
        long heir = kingdom.GetHeirPerson().Identity?.id ?? -1L;
        HostageCache.Clear();
        EnsureFormerScan();
        void Consider(PersonView person)
        {
            // 挂名只认本国人(见 AssignGeneral)，别国的名将这里不列
            if (person.Identity != null && !pool.ContainsKey(person.Identity.id) && Eligible(kingdom, person, false, heir)) pool[person.Identity.id] = person;
        }
        foreach (TalentRecord record in FamousTalentSystem.Alive().ToList())
            if (record.kind == TalentKind.General && record.kingdom_id == kingdom.id) Consider(FamousTalentSystem.ViewOf(record));
        foreach (OfficeObject office in OfficeManager.Offices.Values.ToList())
            if (office?.peerageType == PeerageType.Military && office.actor_id >= 0) Consider(office.GetHolder());
        foreach (long id in FormerGenerals.ToList())
            if (SpecificClanManager.getPerson(id) is { is_alive: true } person) Consider(PersonView.Of(person));
        if (kingdom.RulerPerson().Identity?._specificClan is SpecificClan royal)
            foreach (PersonalClanIdentity person in KinRoster.Lineage(royal).ToList())
                if (person is { is_concubine: false } && (person.sex == ActorSex.Male || !royal.isMalePriority())) Consider(PersonView.Of(person));
        // 禁锢要沿族谱往上查几代，排好序再逐个查
        return pool.Values.OrderByDescending(person => person.Stat("warfare") + (MilitaryOfficer(person) ? 3 : 0))
            .ThenByDescending(person => person.Renown).Where(person => !Banned(kingdom, person)).Take(most).ToList();
    }
}
