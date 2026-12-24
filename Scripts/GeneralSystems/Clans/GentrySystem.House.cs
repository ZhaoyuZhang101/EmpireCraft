using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世家宗子(用户 2026-12-12 "世家也需要专门的世系表")：一家一位宗子，代代承袭都记下来，世系表(GentryLineageWindow)照着画。
// 世爵由宗子持有，跟着同一条线传，不另找嗣。找嗣的步骤见 HereditaryLine、GentryHeadLine
public static partial class GentrySystem
{
    // 头一回立谱：从眼下的族长往上补记几代先人
    private const int RecordedAncestors = 12;

    public static HouseHead HeadOf(SpecificClan clan) => clan?.house?.heads.LastOrDefault();

    // 每年一轮：先办承袭，再授爵、绍封
    private static void TendHouses()
    {
        IndexHouses(force: true);
        try
        {
            foreach (SpecificClan clan in SpecificClanManager._specificClans.Where(KeepsHouse).ToList()) TendHouse(clan);
            if (ModClass.EMPIRE_MANAGER != null)
                foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList()) GrantPeerage(empire);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][世家] 宗子、世爵结算失败: {exception.Message}\n{exception.StackTrace}");
        }
        IndexHouses(force: true);
    }

    // 世家立谱；退为豪族、或还持着世爵的，谱接着记
    private static bool KeepsHouse(SpecificClan clan) =>
        clan != null && (clan.gentry || clan.house != null && (clan.gentry_local || HoldsPeerage(clan)));

    private static void TendHouse(SpecificClan clan)
    {
        if (!CheckPeerage(clan)) return;
        clan.house ??= new GentryHouse();
        HouseHead last = HeadOf(clan);
        if (last == null)
        {
            RecordAncestors(clan);
            return;
        }
        PersonalClanIdentity holder = SpecificClanManager.getPerson(last.identity);
        if (holder != null && holder.is_alive)
        {
            if (HoldsPeerage(clan))
            {
                Ennoble(holder, clan.house.peerage);
                // 世系表、身后追记照他实际的爵写
                last.peerage = StandingPeerage(clan);
            }
            return;
        }
        HeirWay way = HeirWay.Direct;
        // 特旨封的爵连着封国的：谁继了封国谁承爵
        PersonalClanIdentity heir = HoldsPeerage(clan) && clan.house.peerage.decreed ? DirectPeerage.LandedHeir(PeerageEmpire(clan), holder) : null;
        heir ??= new GentryHeadLine(clan, Kin(clan).ToList()).FindHeir(holder, out way);
        // 衍圣公宗子无后：访求远支续封(见 GentrySystem.Sage)
        if (heir == null && SageKinsman(clan) is { } kinsman)
        {
            heir = kinsman;
            way = HeirWay.Distant;
        }
        if (heir == null)
        {
            if (HoldsPeerage(clan)) EndPeerage(clan, "extinct");
            return;
        }
        if (HoldsPeerage(clan)) PassPeerage(clan, way);
        AddHead(clan, heir, way);
        NoteSuccession(clan, last, heir, way);
    }

    private static void NoteSuccession(SpecificClan clan, HouseHead last, PersonalClanIdentity heir, HeirWay way)
    {
        string text = string.Format(LM.Get("gentry_head_" + way.ToString().ToLowerInvariant()), JunWang(clan), last.name, heir.name);
        if (HoldsPeerage(clan))
        {
            text += string.Format(LM.Get("gentry_head_peerage"), PeerageName(clan));
            PersonView.Of(heir).Note(string.Format(LM.Get("personal_history_peerage_inherited"), PeerageName(clan), last.name),
                "personal_history_peerage_inherited", relatedIdentityId: last.identity, major: true);
            // 子孙循例承袭只记家史，旁支入继才上国史
            if (way != HeirWay.Direct) PeerageEmpire(clan)?.RecordHistory(directContent: text);
        }
        NoteClan(clan, "clan_history_gentry_head", text);
    }

    private static void AddHead(SpecificClan clan, PersonalClanIdentity person, HeirWay way)
    {
        bool peer = HoldsPeerage(clan);
        clan.house.heads.Add(new HouseHead
        {
            identity = person.id, name = person.name, way = way, since = World.world.getCurWorldTime(),
            peerage = peer ? PeerageName(clan) : ""
        });
        Heads[person.id] = clan.id;
        if (peer) Ennoble(person, clan.house.peerage);
    }

    private static void RecordAncestors(SpecificClan clan)
    {
        PersonalClanIdentity chief = ClanBranchSystem.GetChief(clan, clan.LivingPeople);
        if (!CanLead(chief)) return;
        var line = new List<PersonalClanIdentity>();
        for (PersonalClanIdentity person = HereditaryLine.LineParent(chief);
             person != null && line.Count < RecordedAncestors && !line.Contains(person);
             person = HereditaryLine.LineParent(person)) line.Add(person);
        line.Reverse();
        foreach (PersonalClanIdentity person in line)
            clan.house.heads.Add(new HouseHead
            {
                identity = person.id, name = person.name, way = clan.house.heads.Count == 0 ? HeirWay.Founder : HeirWay.Direct
            });
        AddHead(clan, chief, line.Count == 0 ? HeirWay.Founder : HeirWay.Direct);
    }

    // 可以当宗子的：在世的本宗男丁(母系的宗族取女)，不是妾、没被褫夺继承、不在帝系、不是君主、没当别家的宗子
    public static bool CanLead(PersonalClanIdentity person) =>
        person != null && person.CanHeir() && !person.is_concubine && (KinRoster.OnMap(person) || KinRoster.Virtual(person)) &&
        !Ruling.Contains(person._specificClan) && !KingdomRulers.IsRuler(PersonView.Of(person)) && !Heads.ContainsKey(person.id);

    // 谱上没有男丁而族众还在：补记一位远支入谱(族众总数不变)
    public static PersonalClanIdentity RecordHead(SpecificClan clan)
    {
        City seat = Seat(clan);
        if (seat == null || clan.gentry_kin < KinRevive || !CityPopulationSystem.AbstractPopulationEnabled) return null;
        PersonalClanIdentity person = VirtualGenealogySystem.RecordKinsman(clan, seat);
        if (person != null) clan.extinct_since = -1d;
        return person;
    }

    // 世家之名换到别的支、本宗凋尽由支脉承嗣：历代宗子、世爵整份移交；先师之后的名分跟着走，衍圣公压过别的世爵
    private static void MoveHouse(SpecificClan from, SpecificClan to)
    {
        if (from?.house == null) return;
        // 两宗各有衍圣公的，各管各的(见 GentrySystem.Sage)
        if (IsSageHouse(from) && IsSageHouse(to)) return;
        MovePast(from, to);
        if (to.house == null) to.house = from.house;
        else if (from.house.peerage != null && (!HoldsPeerage(to) || IsSageHouse(from) && !IsSageHouse(to))) to.house.peerage = from.house.peerage;
        from.house = null;
        MoveSage(from, to);
    }
}
