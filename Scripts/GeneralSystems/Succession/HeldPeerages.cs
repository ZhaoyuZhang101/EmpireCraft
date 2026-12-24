using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems.Succession;

// 一个人身上的爵：直接封给本人的虚封(见 DirectPeerage)，或代代相传的——世家的世爵、以城为食邑的侯王。显示爵位的地方都经这里
public static class HeldPeerages
{
    public static string NameOf(PersonalClanIdentity person) =>
        !GentrySystem.HoldsSage(person) && OverHouse(person) is { Length: > 0 } over ? over
        : GentrySystem.PeerageOf(person) is { Length: > 0 } house ? house : CityPeerageSystem.PeerageOf(person);

    // 本人另有的、压过世爵的爵(用户 2026-12-25 "虚封的和实封的对不上""应该是统一的")：宗子已是晋王，世爵就写晋王，不再写宛国公；
    // 世爵照旧留在家里，由子孙承袭。先后同 ActorExtension.GetPeerageDisplayName：直接封的爵号、封国或本国君主、虚封法理、王号。
    // 世爵本身就是特旨封的(见 GentrySystem.Decree)，那就是他的爵，没有别的。没有为空
    public static string OverHouse(PersonalClanIdentity person)
    {
        if (person is not { is_alive: true }) return "";
        PersonView view = PersonView.Of(person);
        if (DecreedOf(person) is { Length: > 0 } decreed) return GentrySystem.HoldsDecreed(person) ? "" : decreed;
        if (RulerRank(view) is { Length: > 0 } ruler) return ruler;
        if (LegalTitle(view) is { Length: > 0 } legal) return legal;
        return PrinceTitle(person);
    }

    // 直接封的爵(见 DirectPeerage)，世爵上的、本人身上的都算：做了封国国君也照这个爵称呼(晋王治赵，是晋王)。
    // 自成一国、做了天子的不再用
    public static string DecreedOf(PersonalClanIdentity person)
    {
        if (DecreedLevel(person) == PeeragesLevel.peerages_6) return "";
        long granted = GentrySystem.DecreedEmpire(person) ?? person.granted_empire_id;
        if (KingdomRulers.RealmOf(PersonView.Of(person)) is { data: not null } realm && !realm.isRekt() && !realm.IsOfficialSeat() &&
            (realm.IsEmpire() || realm.GetEmpire()?.data?.id != granted)) return "";
        return person.granted_title is { Length: > 0 } title ? title : GentrySystem.PeerageOf(person);
    }

    public static PeeragesLevel DecreedLevel(PersonalClanIdentity person) =>
        person == null ? PeeragesLevel.peerages_6
        : person.granted_title is { Length: > 0 } ? DirectPeerage.LevelOf(person)
        : GentrySystem.HoldsDecreed(person) ? GentrySystem.PeerageLevelOf(person) : PeeragesLevel.peerages_6;

    // 世袭一国之君的称号；皇帝、派官治理的长官、推举的首脑没有
    private static string RulerRank(PersonView person)
    {
        Kingdom realm = KingdomRulers.RealmOf(person);
        if (realm?.data == null || realm.isRekt()) return "";
        if (realm.IsEmpire()) return VassalCourt.RulerPeerage(person) ?? "";
        if (realm.IsAdministrativeKingdomType() || realm.IsOfficialSeat() ||
            realm.GetRegime()?.GetLeaderSelectMethod() is not (LeaderSelectMethod.Succession or LeaderSelectMethod.Default)) return "";
        return realm.GetOffice()?.GetName(realm) ?? "";
    }

    // 虚封法理的爵号(晋王、湘国公)
    private static string LegalTitle(PersonView person)
    {
        if (PersonExtras.Get(person.Id) is not { virtual_enfeoff: true } extra || string.IsNullOrWhiteSpace(extra.virtual_enfeoff_peerage_key)) return "";
        if (ModClass.EMPIRE_MANAGER?.get(extra.virtual_enfeoff_empire_id) is not { data: not null } empire || empire.isRekt()) return "";
        string place = ModClass.KINGDOM_TITLE_MANAGER?.get(extra.virtual_enfeoff_title_id)?.data?.name;
        return string.IsNullOrWhiteSpace(place) ? "" : ActorExtension.JoinRealmRank(place, LM.Get(extra.virtual_enfeoff_peerage_key));
    }

    // 族谱上的王号；前朝皇族受了新朝世爵的，旧王号不再算
    public static string PrinceTitle(PersonalClanIdentity person) =>
        string.IsNullOrWhiteSpace(person?.prince_title) ||
        person.is_alive && GentrySystem.PeerageOf(person).Length > 0 && SpecificClanManager.LineageClans(person._specificClan).Any(clan => clan.HasHistoryEmpire())
            ? "" : person.prince_title;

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
        person != null && (DirectPeerage.LevelOf(person) >= PeeragesLevel.peerages_2 || GentrySystem.PeerageLevelOf(person) >= PeeragesLevel.peerages_2 ||
                           !string.IsNullOrWhiteSpace(person.prince_title) && person._specificClan != null && empire?.EmpireSpecificClan != null &&
                           SpecificClanManager.SameLineage(person._specificClan, empire.EmpireSpecificClan) ||
                           CityPeerageSystem.Of(CityPeerageSystem.SeatOf(person))?.level >= PeeragesLevel.peerages_2);

    // 封了王，受了虚封法理(湘王，见 Empire.AssignLegalPeerage)，或眼下是本朝封国的国君：恩赏的公侯轮不到他，原来有的收回(见 Empire.ProcessHonoraryPeerageInheritance)
    public static bool AboveHonorary(PersonView person, Empire empire) =>
        Crowned(person.Identity, empire) ||
        PersonExtras.Get(person.Id) is { virtual_enfeoff: true } extra && empire?.data != null && extra.virtual_enfeoff_empire_id == empire.data.id ||
        person.IsKing && RoyalStyle.IsFief(empire, KingdomRulers.RealmOf(person));
}
