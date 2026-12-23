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
}
