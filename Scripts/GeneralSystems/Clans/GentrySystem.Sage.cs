using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 先师之后与衍圣公(用户 2026-12-22 "顺便把衍圣公这个设定加进去"，问答选"学说兴起时立先师")。史上孔氏嫡裔世袭封公，
// 历朝不论谁坐江山都照封，异族入主的也照封，号称天下第一家——"流水的皇帝、铁打的世家"最极端的一家：
//   · 先师：某家学说头一回在本文化流传时(见 AncientSchoolsSystem "某学兴于某城")，那座城里门第最高的人家的族长立为先师，
//     他那一族即先师之后(SpecificClan.sage_school)；旧存档里已兴起的学说，按信这一朝的世家里门第最高的补一家；
//   · 衍圣公：哪一家学说定于一尊，郡望所在的那一朝封它的先师之后为衍圣公，世袭罔替；不占世爵名额，门第有底(GentryHouseRules.SageFloor)；
//   · 易代照封：授爵的一朝亡了，郡望如今所在的一朝照原等次改封，异族入主也照封(见 Regrant → RebindSage)；不论罪夺爵；
//     宗子无后访求远支续封；族谱不销户(见 VirtualGenealogySystem)；
//   · 改尊别家(独尊官学换了一家)：旧正统先师之后的衍圣公降为常爵；
//   · 奉着衍圣公的一朝正统加一点(见 LineageBook.LegitimacyItems)。
public static partial class GentrySystem
{
    // 谱牒(LineageBook)记家史、写家里的大事
    internal static void NoteLineage(SpecificClan clan, string key, string text, bool routine = false) => NoteClan(clan, key, text, routine);

    // 各家学说的先师之后(一年一更)
    private static readonly List<SpecificClan> SageCache = new();
    private static int _sageYear = int.MinValue;
    // 今年奉着衍圣公的帝国
    private static readonly HashSet<long> SageHosts = new();

    public static List<SpecificClan> Sages()
    {
        int year = Date.getCurrentYear();
        if (_sageYear != year)
        {
            _sageYear = year;
            SageCache.Clear();
            SageCache.AddRange(SpecificClanManager._specificClans.Where(clan => clan != null && !string.IsNullOrEmpty(clan.sage_school)));
        }
        return SageCache;
    }

    public static SpecificClan SageOf(string school) =>
        string.IsNullOrEmpty(school) ? null : Sages().FirstOrDefault(clan => clan.sage_school == school);

    public static bool IsSageHouse(SpecificClan clan) => HoldsPeerage(clan) && clan.house.peerage.sage;

    public static bool HostsSage(Empire empire) => empire?.data != null && SageHosts.Contains(empire.data.id);

    // "先师某人"；先师名字没记下的(旧档补的)写"某学先师"
    public static string SageTitle(SpecificClan clan)
    {
        if (clan == null) return "";
        if (!string.IsNullOrEmpty(clan.sage_founder)) return string.Format(LM.Get("gentry_sage_named"), clan.sage_founder);
        return string.Format(LM.Get("gentry_sage_school"), SchoolName(clan.sage_school));
    }

    private static string SchoolName(string school) =>
        Enum.TryParse(school, out PartyIdeology ideology) ? PartySystem.GetIdeologyName(ideology) : school ?? "";

    #region 先师

    // 学说兴起(backfill：旧档里早已兴起、还没有先师之后的)：city 是兴起的那座城。只在世家、豪族里挑，
    // 还没有大族的(开局之初)等以后有了再按 backfill 补
    public static void FoundSage(Empire empire, PartyIdeology school, City city, bool backfill)
    {
        string key = school.ToString();
        if (empire?.data == null || SageOf(key) != null) return;
        SpecificClan clan = SpecificClanManager._specificClans
            .Where(candidate => candidate != null && (candidate.gentry || candidate.gentry_local) && candidate.Count > 0 &&
                                string.IsNullOrEmpty(candidate.sage_school) && !Ruling.Contains(candidate) &&
                                candidate.GetRootClan()?.royal_lineage != true && EmpireOf(Seat(candidate)) == empire)
            .Select(candidate => (clan: candidate, seat: Seat(candidate))).ToList()
            // 兴起的那座城的人家；郡望城里信这家学说的；世家先于豪族；门第高的
            .OrderByDescending(pair => city != null && pair.seat == city)
            .ThenByDescending(pair => pair.seat != null && IdeologyPopulationSystem.GetCityShare(pair.seat, school) > 0f)
            .ThenByDescending(pair => pair.clan.gentry).ThenByDescending(pair => pair.clan.gentry_pedigree)
            .Select(pair => pair.clan).FirstOrDefault();
        if (clan == null) return;
        PersonalClanIdentity founder = clan.LivingPeople.Where(person => person != null && person.is_main && !person.is_concubine)
            .OrderBy(person => person.generation).ThenByDescending(person => person.age).FirstOrDefault();
        if (founder == null) return;
        clan.sage_school = key;
        clan.sage_founder = backfill ? "" : founder.name;
        _sageYear = int.MinValue;
        string text = backfill
            ? string.Format(LM.Get("gentry_sage_backfill"), JunWang(clan), SchoolName(key))
            : string.Format(LM.Get("gentry_sage_founded"), founder.name, SchoolName(key), (city ?? Seat(clan))?.GetCityName() ?? "");
        NoteClan(clan, "clan_history_gentry_sage", text);
        if (!backfill) PersonView.Of(founder).Note(text, "clan_history_gentry_sage", major: true);
        EventRecorder.Record(empire, text, PersonView.Of(founder));
    }

    #endregion

    #region 衍圣公

    // 每年各帝国(世家年结，见 FinishPass)：确认、改封、改尊别家降爵，正统的先师之后还没封的封衍圣公
    private static void TendSages()
    {
        SageHosts.Clear();
        if (ModClass.EMPIRE_MANAGER == null || Sages().Count == 0) return;
        // 先师之后的名分和衍圣公的爵分在了同源两支上(旧档；世家换支时只挪了爵)：名分归到持爵的那一支
        foreach (SpecificClan sage in Sages().Where(clan => !IsSageHouse(clan)).ToList())
            if (SpecificClanManager.LineageClans(sage).FirstOrDefault(clan => clan != sage && IsSageHouse(clan) && string.IsNullOrEmpty(clan.sage_school)) is { } holder)
                MoveSage(sage, holder);
        foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList())
        {
            CompanyRealm realm = CompanyRealm.Of(empire);
            if (realm == null || !GrantsPeerage(realm)) continue;
            // 正统只有华夏一线有(见 AncientSchoolsSystem)；异族入主的不另立、不降，只照封
            string orthodox = AncientSchoolsSystem.Orthodox(realm.Culture)?.ToString() ?? "";
            bool hosts = false;
            foreach (SpecificClan house in Sages().Where(IsSageHouse).ToList())
            {
                if (EmpireOf(Seat(house)) != empire || IsRoyal(house, realm)) continue;
                if (orthodox.Length > 0 && house.sage_school != orthodox)
                {
                    DemoteSage(realm, house);
                    continue;
                }
                if (house.house.peerage.empire_id != empire.data.id) ConfirmSage(realm, house);
                hosts = true;
            }
            if (orthodox.Length > 0 && SageOf(orthodox) is { } sage && !IsSageHouse(sage) && EmpireOf(Seat(sage)) == empire &&
                !IsRoyal(sage, realm) && GrantSage(realm, sage))
                hosts = true;
            if (hosts) SageHosts.Add(empire.data.id);
        }
    }

    // 授爵的一朝亡了(见 Regrant)：郡望所在的一朝封得了爵就照原等次改封；封不了的爵照存，等下一朝来封。永不作废
    private static bool RebindSage(SpecificClan clan)
    {
        CompanyRealm realm = RealmOf(clan);
        if (realm != null && GrantsPeerage(realm) && !IsRoyal(clan, realm)) ConfirmSage(realm, clan);
        return true;
    }

    private static void ConfirmSage(CompanyRealm realm, SpecificClan clan)
    {
        HousePeerage peerage = clan.house.peerage;
        if (GrantedBy(peerage, realm)) return;
        peerage.empire_id = realm.Empire?.data.id ?? -1L;
        peerage.kingdom_id = realm.Kingdom?.data.id ?? -1L;
        peerage.granted_at = World.world.getCurWorldTime();
        peerage.perpetual = true;
        if (Mark(clan, realm, "peerage") is { } bond) bond.peerage = PeerageName(clan);
        Announce(clan, string.Format(LM.Get("gentry_peerage_sage_confirm"), realm.ShortName, JunWang(clan)), herald: true);
    }

    private static bool GrantSage(CompanyRealm realm, SpecificClan clan)
    {
        PersonalClanIdentity holder = SpecificClanManager.getPerson(HeadOf(clan)?.identity ?? -1L) is { is_alive: true } head ? head
            : clan.LivingPeople.FirstOrDefault(CanLead) ??
              (CityPopulationSystem.AbstractPopulationEnabled ? VirtualGenealogySystem.RecordKinsman(clan, Seat(clan)) : null);
        if (holder == null) return false;
        clan.extinct_since = -1d;
        clan.house ??= new GentryHouse();
        clan.house.peerage = new HousePeerage
        {
            step = 1, first_step = 1, place = "", empire_id = realm.Empire?.data.id ?? -1L, kingdom_id = realm.Kingdom?.data.id ?? -1L,
            granted_at = World.world.getCurWorldTime(), perpetual = true, sage = true
        };
        if (HeadOf(clan) is { } last && last.identity == holder.id)
        {
            last.peerage = PeerageName(clan);
            Ennoble(holder, 1);
        }
        else AddHead(clan, holder, HeirWay.Ennobled);
        PersonView.Of(holder).Note(string.Format(LM.Get("personal_history_peerage_granted"), realm.Name, PeerageName(clan)),
            "personal_history_peerage_granted", major: true);
        if (Mark(clan, realm, "peerage") is { } bond) bond.peerage = PeerageName(clan);
        Announce(clan, string.Format(LM.Get("gentry_peerage_sage_grant"), realm.Name, JunWang(clan), holder.name), herald: true);
        _sageYear = int.MinValue;
        return true;
    }

    // 改尊别家：旧正统先师之后的衍圣公降为常爵(公爵，按郡望起封号，不再世袭罔替)
    private static void DemoteSage(CompanyRealm realm, SpecificClan clan)
    {
        HousePeerage peerage = clan.house.peerage;
        string before = PeerageName(clan);
        peerage.sage = false;
        peerage.perpetual = false;
        peerage.place = Seat(clan)?.GetCityName() ?? "";
        FitPlace(clan, realm);
        if (HeadOf(clan) is { } head) head.peerage = PeerageName(clan);
        Announce(clan, string.Format(LM.Get("gentry_peerage_sage_demoted"), realm.ShortName, JunWang(clan), before, PeerageName(clan)));
    }

    // 先师之后的名分移到同源另一支(世家换支、本宗凋尽由支脉承嗣，见 MoveHouse)
    private static void MoveSage(SpecificClan from, SpecificClan to)
    {
        if (from == null || to == null || from == to || string.IsNullOrEmpty(from.sage_school) || !string.IsNullOrEmpty(to.sage_school)) return;
        to.sage_school = from.sage_school;
        to.sage_founder = from.sage_founder;
        from.sage_school = "";
        from.sage_founder = "";
        _sageYear = int.MinValue;
    }

    // 宗子无后(见 TendHouse)：访求远支续封
    private static PersonalClanIdentity SageKinsman(SpecificClan clan) =>
        IsSageHouse(clan) && CityPopulationSystem.AbstractPopulationEnabled ? VirtualGenealogySystem.RecordKinsman(clan, Seat(clan)) : null;

    #endregion
}
