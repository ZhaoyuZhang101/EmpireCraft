using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 一个人身上代代相传的爵：世家的世爵，或以城为食邑的侯、王。显示爵位的地方都经这里
public static class HeldPeerages
{
    public static string NameOf(PersonalClanIdentity person) =>
        GentrySystem.PeerageOf(person) is { Length: > 0 } house ? house : CityPeerageSystem.PeerageOf(person);
}
