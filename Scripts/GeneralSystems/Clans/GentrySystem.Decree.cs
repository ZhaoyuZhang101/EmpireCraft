using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 特旨封爵(见 DirectPeerage，用户 2026-12-25 "实封的和虚封的要相同""唯一的区别就是一个有地一个没有地")：封给一家的宗子，
// 世爵本身就改成这个爵——宛国公封了晋王，世爵就是晋王，认晋的法理，随宗子承袭、不降等。家里还没有宗子或世爵的，由受封的人立起来。
// 皇族、衍圣公、世爵在别人手里的族人、女子不走这里，封在本人身上(见 DirectPeerage)。
public static partial class GentrySystem
{
    // 返回 false = 不归世爵管，由调用方记在本人身上
    internal static bool Decree(PersonalClanIdentity person, CompanyRealm realm, PeeragesLevel level, string place, string style, long titleId, bool announce = true)
    {
        SpecificClan clan = person?._specificClan;
        if (clan == null || realm?.Core == null || !person.CanHeir() || person.is_concubine) return false;
        IndexHouses(force: true);
        if (Heads.TryGetValue(person.id, out long led) && SpecificClanManager.Get(led) is { } own) clan = own;
        else if (GreatHouse(clan) is { } great) clan = great;
        // 刚读档时在位各家还没点过，先点一遍：做着皇帝的家不另有世爵(见 CheckPeerage)
        BuildRuling();
        if (Ruling.Contains(clan) || IsRoyal(clan, realm) || IsSageHouse(clan)) return false;
        bool head = HeadOf(clan)?.identity == person.id;
        if (HoldsPeerage(clan) && !head && SpecificClanManager.getPerson(HeadOf(clan)?.identity ?? -1L) is { is_alive: true }) return false;
        if (clan.house == null)
        {
            clan.house = new GentryHouse();
            RecordAncestors(clan);
            head = HeadOf(clan)?.identity == person.id;
        }
        int step = level >= PeeragesLevel.peerages_3 ? 1 : level == PeeragesLevel.peerages_4 ? 3 : 5;
        clan.house.peerage = new HousePeerage
        {
            king = level >= PeeragesLevel.peerages_2, decreed = true, perpetual = true, step = step, first_step = step,
            place = place, style = style ?? "", title_id = titleId,
            // 国公的封号是国名，降到侯伯换回郡望(见 FitPlace)
            county = level >= PeeragesLevel.peerages_3 && LineOf(clan) == "Huaxia" ? Seat(clan)?.GetCityName() ?? place : "",
            empire_id = realm.Empire?.data.id ?? -1L, kingdom_id = realm.Kingdom?.data.id ?? -1L, granted_at = World.world.getCurWorldTime()
        };
        string name = PeerageName(clan);
        if (head) HeadOf(clan).peerage = name;
        else AddHead(clan, person, HeirWay.Ennobled);
        SetLevel(person, level, current => current != level);
        if (Mark(clan, realm, "peerage") is { } bond) bond.peerage = name;
        if (announce) Announce(clan, string.Format(LM.Get("gentry_peerage_grant"), realm.Name, JunWang(clan), person.name, name));
        return true;
    }

    // 这个人持着特旨封的世爵
    internal static bool HoldsDecreed(PersonalClanIdentity person) => PeeredHouse(person)?.house.peerage.decreed == true;

    internal static long? DecreedEmpire(PersonalClanIdentity person) => HoldsDecreed(person) ? PeeredHouse(person).house.peerage.empire_id : null;

    // 本朝世爵认着的法理与持爵人
    internal static IEnumerable<(long title, PersonalClanIdentity holder)> TitleClaims(Empire empire)
    {
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
            if (HoldsPeerage(clan) && clan.house.peerage.title_id >= 0 && (clan.house.peerage.king || clan.house.peerage.step <= 2) && clan.house.peerage.empire_id == empire.data.id)
                yield return (clan.house.peerage.title_id, SpecificClanManager.getPerson(HeadOf(clan)?.identity ?? -1L));
    }

    // 持着特旨封的世爵的人身故，宗子之位已经传给了谁；还没传为空
    internal static PersonalClanIdentity DecreedSuccessor(PersonalClanIdentity holder)
    {
        SpecificClan clan = holder?._specificClan == null ? null : GreatHouse(holder._specificClan) ?? holder._specificClan;
        List<HouseHead> heads = clan?.house?.heads;
        if (heads == null || heads.Count < 2 || !HoldsPeerage(clan) || !clan.house.peerage.decreed || heads[heads.Count - 2].identity != holder.id) return null;
        return SpecificClanManager.getPerson(heads[heads.Count - 1].identity) is { is_alive: true } heir ? heir : null;
    }
}
