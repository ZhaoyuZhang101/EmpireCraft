using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 一个人身上的爵：直接封给本人的虚封(见 DirectPeerage)，或代代相传的——世家的世爵、以城为食邑的侯王。显示爵位的地方都经这里
public static class HeldPeerages
{
    public static string NameOf(PersonalClanIdentity person) =>
        person?.granted_title is { Length: > 0 } granted ? granted : GentrySystem.PeerageOf(person) is { Length: > 0 } house ? house : CityPeerageSystem.PeerageOf(person);

    // 虚封、世爵、食邑几样里高的那一等；都没有为无爵
    public static PeeragesLevel LevelOf(PersonalClanIdentity person)
    {
        PeeragesLevel house = GentrySystem.PeerageLevelOf(person);
        PeeragesLevel seat = CityPeerageSystem.Of(CityPeerageSystem.SeatOf(person))?.level ?? PeeragesLevel.peerages_6;
        PeeragesLevel best = house > seat ? house : seat, granted = DirectPeerage.LevelOf(person);
        return granted > best ? granted : best;
    }

    // 在这一朝已经封了王：宗室的王号(前朝宗室的旧号不算)、直接封的王、食邑到王的。封了王的不再另授公侯(用户 2026-12-24 "为什么同时是王和公")
    public static bool Crowned(PersonalClanIdentity person, Empire empire) =>
        person != null && (DirectPeerage.LevelOf(person) >= PeeragesLevel.peerages_2 ||
                           !string.IsNullOrWhiteSpace(person.prince_title) && person._specificClan != null && empire?.EmpireSpecificClan != null &&
                           SpecificClanManager.SameLineage(person._specificClan, empire.EmpireSpecificClan) ||
                           CityPeerageSystem.Of(CityPeerageSystem.SeatOf(person))?.level >= PeeragesLevel.peerages_2);

    // 封了王，受了虚封法理(湘王，见 Empire.AssignLegalPeerage)，或眼下是本朝封国的国君：恩赏的公侯轮不到他，原来有的收回(见 Empire.ProcessHonoraryPeerageInheritance)
    public static bool AboveHonorary(PersonView person, Empire empire) =>
        Crowned(person.Identity, empire) ||
        PersonExtras.Get(person.Id) is { virtual_enfeoff: true } extra && empire?.data != null && extra.virtual_enfeoff_empire_id == empire.data.id ||
        person.IsKing && RoyalStyle.IsFief(empire, KingdomRulers.RealmOf(person));
}
