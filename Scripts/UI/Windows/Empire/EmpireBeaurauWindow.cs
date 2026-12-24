using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.UI.Windows;

// 官署单独一扇窗：朝堂、地方、后宫、品爵(见 CourtPage)与会议(见 BodiesPage)，同帝国窗口的「官署」页一套画法
public class EmpireBeaurauWindow : ShellWindow<EmpireBeaurauWindow>, IShellRealm
{
    private Empire _empire;
    private CourtPage _court;
    private BodiesPage _bodies;

    public Kingdom ShellRealm => _empire?.CoreKingdom;

    protected override void OnInit()
    {
        _bodies = new BodiesPage(Refresh);
        _court = new CourtPage(Refresh, () => HasBodies(_empire), () => _bodies.Draw(Shell, _empire, _court.Chips(_empire.data.centerOffice?.Harems?.Count > 0)));
    }

    protected override void OnOpen()
    {
        _empire = EmpireCraftMetaTypeLibrary.selected_empire;
        _court.Reset();
    }

    private bool Ready => _empire?.data != null && !_empire.isRekt() && _empire.CoreKingdom?.data != null;

    protected override void DrawRail()
    {
        if (Ready) RealmNav.Draw(Shell, _empire.CoreKingdom, "empire_bureau");
        else Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("palace"), Nation = ShellArt.DefaultNation, Name = LM.Get("empire_page_bureau") }, "", Array.Empty<RailNavItem>());
    }

    protected override void DrawPage(Pane page)
    {
        if (Ready) _court.Draw(Shell, _empire.CoreKingdom);
        else page.Empty("palace", LM.Get("label_none"));
    }

    // 有没有专门机构可看(议会、内阁、诸侯会议、八旗、四等人)：没有的官署窗口不列「会议」
    public static bool HasBodies(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null) return false;
        return ParliamentSystem.HasParliament(empire) || BannerSystem.Organized(core) ||
               EthnicRankSystem.SchemeOf(empire) != EthnicRankRules.Scheme.None ||
               core.GetRegime()?.type is RegimeType.Feudalism or RegimeType.LvLing or RegimeType.ClassicalRepublic
                   or RegimeType.Transmigrant or RegimeType.ZhouFeudalism ||
               core.GetRegime()?.type == RegimeType.HuaxiaOrigin && TribalCouncilSystem.Active(empire);
    }

    // 有爵的人与虚悬的爵位(官署「品爵」页)：法理封地、荣衔、以城为食邑的侯王、世家的世爵(衍圣公在内，排在最前)
    public readonly struct PeerageEntry
    {
        public readonly string Key, Title;
        public readonly PersonView Holder;

        public PeerageEntry(string key, string title, PersonView holder)
        {
            Key = key;
            Title = title;
            Holder = holder;
        }
    }

    public static List<PeerageEntry> PeeragesOf(Empire empire)
    {
        var result = new List<PeerageEntry>();
        if (empire?.CoreKingdom == null) return result;
        Regime regime = empire.CoreKingdom.GetRegime();
        if (regime?.enfeoff_virtual_only == true)
        {
            foreach (KingdomTitle title in EmpireCoreManager.GetTitles(EmpireCoreManager.Get(empire))
                         .Where(t => t != null && !t.isRekt() && !string.Equals(t.data.name, empire.GetEmpireName(), StringComparison.Ordinal))
                         .OrderBy(t => t.data.name))
            {
                Kingdom landed = empire.GetLandedLegalTitleKingdom(title);
                Actor body = empire.GetLegalPeerageHolder(title);
                PersonView holder = body != null ? PersonView.Of(body)
                    : landed != null ? KingdomRulers.RulerPerson(landed) : default;
                // 省、道这类派官治理的，法理在长官任上代管，没有人受封
                if (landed.IsOfficialSeat() && holder.GetPeeragesLevel() != EmpireCraft.Scripts.Enums.PeeragesLevel.peerages_2) holder = default;
                // 名号封给了谁写谁；地在他手里、名号却是别处的，这一行空着
                if (DirectPeerage.Claimant(empire, title) is { } claimant)
                {
                    result.Add(new PeerageEntry("t" + title.id, HeldPeerages.NameOf(claimant) is { Length: > 0 } styled ? styled : title.data.name, PersonView.Of(claimant)));
                    continue;
                }
                if (HeldPeerages.DecreedOf(holder.Identity).Length > 0) holder = default;
                SpecificClan clan = holder.Identity?._specificClan;
                bool royal = clan != null && SpecificClanManager.SameLineage(clan, empire.EmpireSpecificClan) ||
                             landed?.GetTakenAllianceEmpire() == empire;
                string key = empire.data.legal_peerage_types?.TryGetValue(title.id, out string saved) == true ? saved
                    : landed != null && holder.Exists ? DeJureTitleBindingRules.GetLandedPeerageKey(royal)
                    : body?.GetOrCreate().virtual_enfeoff_peerage_key;
                result.Add(new PeerageEntry("t" + title.id, holder.Exists && !string.IsNullOrWhiteSpace(key)
                    ? FormatVirtualPeerageName(title.data.name, LM.Get(key)) : title.data.name, holder));
            }
            List<Actor> units = empire.getUnits().Where(a => a != null && !a.isRekt() && a.HasHonoraryPeerage(empire)).ToList();
            foreach (string peerage in regime.virtual_honorary_peerages ?? new List<string>())
            {
                Actor body = units.FirstOrDefault(a => a.GetOrCreate().honorary_peerage_key == peerage);
                result.Add(new PeerageEntry("h" + peerage, LM.Get(peerage),
                    body != null ? PersonView.Of(body) : HonoraryDataHolder(empire, peerage)));
            }
        }
        bool Listed(PersonalClanIdentity person) => person != null && result.Any(listed => listed.Holder.Exists && listed.Holder.Identity == person);
        foreach (PersonalClanIdentity person in DirectPeerage.GranteesIn(empire))
            if (!Listed(person)) result.Add(new PeerageEntry("p" + person.id, person.granted_title, PersonView.Of(person)));
        foreach (City city in CityPeerageSystem.SeatsIn(empire)
                     .OrderByDescending(city => CityPeerageSystem.Of(city).level).ThenBy(city => city.id))
        {
            var peerage = CityPeerageSystem.Of(city);
            if (peerage.title_id >= 0 && Listed(SpecificClanManager.getPerson(peerage.holder))) continue;
            result.Add(new PeerageEntry("c" + city.id, CityPeerageSystem.Name(peerage, city),
                PersonView.Of(SpecificClanManager.getPerson(peerage.holder))));
        }
        int front = 0;
        foreach ((SpecificClan clan, PersonalClanIdentity holder) in GentrySystem.PeeragesIn(empire))
        {
            // 持爵人的王爵、封国上面已经列了，不再另列公侯
            if ((GentrySystem.OverPeerage(clan).Length > 0 || GentrySystem.HoldsDecreed(holder)) && Listed(holder)) continue;
            var entry = new PeerageEntry("g" + clan.id, GentrySystem.StandingPeerage(clan), holder == null ? default : PersonView.Of(holder));
            if (GentrySystem.IsSageHouse(clan)) result.Insert(front++, entry);
            else result.Add(entry);
        }
        return result;
    }

    private static PersonView HonoraryDataHolder(Empire empire, string peerage)
    {
        if (empire.data.honorary_peerage_holders == null ||
            !empire.data.honorary_peerage_holders.TryGetValue(peerage, out long id) || id <= 0) return default;
        PersonView person = PersonView.Of(id, -1L);
        return person.Virtual && person.OfficeExtras()?.honorary_peerage_key == peerage ? person : default;
    }

    private static string FormatVirtualPeerageName(string fief, string peerage)
    {
        if (fief.Length == 1 && (peerage == "公" || peerage == "侯")) fief += "国";
        return fief + peerage;
    }
}
