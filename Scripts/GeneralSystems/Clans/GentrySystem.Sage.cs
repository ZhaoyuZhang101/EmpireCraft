using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 先师之后与衍圣公(用户 2026-12-22 "顺便把衍圣公这个设定加进去"，问答选"学说兴起时立先师")。史上孔氏嫡裔世袭封公，
// 历朝不论谁坐江山都照封，异族入主的也照封，号称天下第一家——"流水的皇帝、铁打的世家"最极端的一家：
//   · 先师：某家学说头一回在本文化流传时(见 AncientSchoolsSystem "某学兴于某城")，那座城里门第最高的人家的族长立为先师，
//     他那一族即先师之后(SpecificClan.sage_school)；旧存档里已兴起的学说，按信这一朝的世家里门第最高的补一家；
//   · 衍圣公：哪一家学说定于一尊，郡望所在的那一朝封它的先师之后为衍圣公，世袭罔替；不占世爵名额，门第有底(GentryHouseRules.SageFloor)；
//   · 易代照封：授爵的一朝亡了，郡望如今所在的一朝照原等次改封，异族入主也照封(见 Regrant → RebindSage)；不论罪夺爵；
//     宗子无后访求远支续封；族谱不销户(见 VirtualGenealogySystem)；
//   · 改尊别家(独尊官学换了一家)：旧正统先师之后的衍圣公降为常爵；
//   · 奉着衍圣公的一朝正统加一点(见 LineageBook.LegitimacyItems)；
//   · 剧本开局(汉以后已尊儒的)直接有曲阜孔氏(见 OpenSage)；
//   · 册封(用户 2026-12-24 "历朝册封孔家作为正统华夏的王朝作为一个事件")：新朝、换了皇族的一朝册封衍圣公，以承道统，天命加一点；
//   · 两宗(用户同日 "孔家决裂, 不愿从异族, 然后帝国直接强行立一个傀儡")：异族入主，宗子可能不受封——有华夏之朝可投的携家出奔、
//     在那边照封，没有的闭门不出；那一朝从族中另立一位，正统只加一点。两宗归了同一朝就并作一宗；
//   · 祭先师：几年一祭，衍圣公主祭，君主偶尔亲祭。
public static partial class GentrySystem
{
    // 谱牒(LineageBook)记家史、写家里的大事
    internal static void NoteLineage(SpecificClan clan, string key, string text, bool routine = false) => NoteClan(clan, key, text, routine);

    // 各家学说的先师之后(一年一更)
    private static readonly List<SpecificClan> SageCache = new();
    private static int _sageYear = int.MinValue;
    // 今年奉着衍圣公的帝国
    private static readonly Dictionary<long, int> SageHosts = new();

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

    public static bool HostsSage(Empire empire) => empire?.data != null && SageHosts.ContainsKey(empire.data.id);

    // 奉着衍圣公加的正统；奉自己另立的加得少
    public static int SageLegitimacy(Empire empire) => empire?.data != null && SageHosts.TryGetValue(empire.data.id, out int value) ? value : 0;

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
                                candidate.GetRootClan()?.royal_lineage != true && EmpireOf(Seat(candidate)) == empire &&
                                // 同源各支只奉一位先师：让爵归宗的、留在原籍的那一支不再另奉别家
                                !SpecificClanManager.LineageClans(candidate).Any(kin => !string.IsNullOrEmpty(kin.sage_school) || !string.IsNullOrEmpty(kin.sage_founder)))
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
            int hosts = 0;
            Reunite(realm);
            foreach (SpecificClan house in Sages().Where(IsSageHouse).ToList())
            {
                if (EmpireOf(Seat(house)) != empire || IsRoyal(house, realm)) continue;
                if (orthodox.Length > 0 && house.sage_school != orthodox)
                {
                    DemoteSage(realm, house);
                    continue;
                }
                ConfirmSage(realm, house);
                // 宗子出奔的，留下的是另立的那一位
                hosts = Math.Max(hosts, house.house.peerage.puppet ? GentryHouseRules.PuppetLegitimacy : GentryHouseRules.SageLegitimacy);
                HoldRite(realm, house);
            }
            if (orthodox.Length > 0 && SageOf(orthodox) is { } sage && !IsSageHouse(sage) && EmpireOf(Seat(sage)) == empire &&
                !IsRoyal(sage, realm) && GrantSage(realm, sage))
                hosts = GentryHouseRules.SageLegitimacy;
            if (hosts > 0) SageHosts[empire.data.id] = hosts;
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
        long royal = DynastyOf(realm);
        if (GrantedBy(peerage, realm))
        {
            // 旧档没记受的是哪一家之封，补上不算新封
            if (peerage.royal_clan < 0 || royal < 0) peerage.royal_clan = royal;
            if (peerage.royal_clan == royal) return;
        }
        bool foreign = Foreign(realm, Seat(clan));
        if (foreign && !peerage.puppet && !GrantedBy(peerage, realm) && UnityEngine.Random.value < GentryHouseRules.SageRefuseChance &&
            RefuseSage(realm, clan)) return;
        // 华夏之朝收回祖庭，另立的那一位照封，从此名正言顺
        if (!foreign) peerage.puppet = false;
        peerage.royal_clan = royal;
        peerage.last_rite = -1d;
        peerage.empire_id = realm.Empire?.data.id ?? -1L;
        peerage.kingdom_id = realm.Kingdom?.data.id ?? -1L;
        peerage.granted_at = World.world.getCurWorldTime();
        peerage.perpetual = true;
        if (Mark(clan, realm, "peerage") is { } bond) bond.peerage = PeerageName(clan);
        realm.Empire?.AddMandate(GentryHouseRules.SageInvestMandate);
        Announce(clan, string.Format(LM.Get("gentry_sage_invest"), realm.ShortName, JunWang(clan), HeadOf(clan)?.name ?? ""), herald: true);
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
            granted_at = World.world.getCurWorldTime(), perpetual = true, sage = true, royal_clan = DynastyOf(realm)
        };
        if (HeadOf(clan) is { } last && last.identity == holder.id)
        {
            last.peerage = PeerageName(clan);
            Ennoble(holder, clan.house.peerage);
        }
        else AddHead(clan, holder, HeirWay.Ennobled);
        PersonView.Of(holder).Note(string.Format(LM.Get("personal_history_peerage_granted"), realm.Name, PeerageName(clan)),
            "personal_history_peerage_granted", major: true);
        if (Mark(clan, realm, "peerage") is { } bond) bond.peerage = PeerageName(clan);
        Announce(clan, string.Format(LM.Get("gentry_peerage_sage_grant"), realm.Name, JunWang(clan), holder.name), herald: true);
        realm.Empire?.AddMandate(GentryHouseRules.SageInvestMandate);
        _sageYear = int.MinValue;
        return true;
    }

    // 剧本开局：立一家先师之后，世袭衍圣公。族人都只记在谱上；没开无小人模式的世界不立，照旧由世家里出
    public static void OpenSage(WorldMap.WorldMapSageHouse data, string school, City seat)
    {
        if (data == null || seat?.data == null || seat.isRekt() || !CityPopulationSystem.AbstractPopulationEnabled || !Huaxia(seat) ||
            !Enum.TryParse(school, out PartyIdeology ideology) || !IdeologyFamilies.IsSchool(ideology)) return;
        CompanyRealm realm = CompanyRealm.Of(seat);
        if (realm == null || !GrantsPeerage(realm)) return;
        double now = World.world.getCurWorldTime();
        string Name(string text) => WorldMap.WorldMapData.PickParts(text);
        var clan = new SpecificClan
        {
            _cache = new Dictionary<long, PersonalClanIdentity>(), id = OverallHelperFunc.IdGenerator.NextId(), name = Name(data.surname),
            custom_name = Name(data.name), established_timestamp = now, clan_sex_priority = SpecificClanType.MalePriority,
            color = ColorSelector.NextColor(), sage_school = ideology.ToString(), sage_founder = Name(data.sage)
        };
        clan.RecordAncestralCity(seat);
        SpecificClanManager.AddClan(clan);
        string culture = CultureService.GetMainCulture(seat);
        PersonalClanIdentity head = VirtualGenealogySystem.RecordPerson(clan, seat, culture, data.age, data.generation, name: Name(data.head));
        clan.founder = head.id;
        for (int age = data.age - 20; age > 0 && head.children.Count < 2; age -= 4)
            VirtualGenealogySystem.RecordPerson(clan, seat, culture, age, data.generation + 1, head);
        VirtualGenealogySystem.RecordPerson(clan, seat, culture, Math.Max(18, data.age - 6), data.generation);
        SeatSage(clan, seat, realm, head, data.puppet, HeirWay.Founder);
        LogService.LogInfo($"[EmpireCraft][世家] 剧本开局 {JunWang(clan)}{head.name}为{realm.ShortName}衍圣公，祖庭{seat.GetCityName()}{(data.puppet ? "，另立" : "")}");
    }

    // 一支先师之后落籍受封：列为世家，奉衍圣公之爵
    private static void SeatSage(SpecificClan clan, City seat, CompanyRealm realm, PersonalClanIdentity head, bool puppet, HeirWay way)
    {
        double now = World.world.getCurWorldTime();
        clan.gentry = true;
        clan.gentry_local = false;
        clan.gentry_revision = HouseRevision;
        clan.gentry_assessed = true;
        clan.gentry_pedigree = Mathf.Max(clan.gentry_pedigree, GentryHouseRules.SageFloor);
        clan.gentry_since = now;
        clan.gentry_seat_city_id = seat.data.id;
        clan.ancestral_city_id = seat.data.id;
        clan.gentry_noted_grade = Grade(clan.gentry_pedigree);
        clan.gentry_kin = Mathf.Max(clan.gentry_kin, KinCap(clan, seat) * SeedKin);
        clan.house = new GentryHouse
        {
            peerage = new HousePeerage
            {
                step = 1, first_step = 1, empire_id = realm.Empire?.data.id ?? -1L, kingdom_id = realm.Kingdom?.data.id ?? -1L, granted_at = now,
                perpetual = true, sage = true, puppet = puppet, royal_clan = DynastyOf(realm)
            }
        };
        AddHead(clan, head, way);
        _sageYear = int.MinValue;
    }

    #endregion

    #region 两宗、祭先师

    // 异族入主，宗子不受封：有华夏之朝可投的携家出奔、在那边照封，没有的闭门不出；这一朝从族中另立一位。返回成没成
    private static bool RefuseSage(CompanyRealm realm, SpecificClan clan)
    {
        City seat = Seat(clan);
        if (seat == null || SpecificClanManager.getPerson(HeadOf(clan)?.identity ?? -1L) is not { is_alive: true } head) return false;
        var family = new HashSet<long>(head.children) { head.id };
        PersonalClanIdentity stand = clan.LivingPeople.FirstOrDefault(person => !family.Contains(person.id) && CanLead(person)) ??
                                     (CityPopulationSystem.AbstractPopulationEnabled ? VirtualGenealogySystem.RecordKinsman(clan, seat) : null);
        if (stand == null) return false;
        string house = JunWang(clan), text;
        // 地图上有实体的人不搬，只有谱上的人出奔
        CompanyRealm haven = head.is_virtual ? Haven(realm, seat) : null;
        City refuge = haven?.Core?.capital;
        SpecificClan branch = refuge == null ? null : ClanBranchSystem.SplitRefuge(clan, clan.LivingPeople
            .Where(person => person.is_virtual && family.Contains(person.id)).ToList(), head, refuge);
        if (branch != null)
        {
            foreach (PersonalClanIdentity person in branch.LivingPeople.Where(person => person.is_virtual)) person.virtual_city_id = refuge.data.id;
            branch.sage_school = clan.sage_school;
            branch.sage_founder = clan.sage_founder;
            SeatSage(branch, refuge, haven, head, false, HeirWay.Direct);
            haven.Empire?.AddMandate(GentryHouseRules.SageInvestMandate);
            text = string.Format(LM.Get("gentry_sage_refuse_flee"), realm.ShortName, house, head.name, refuge.GetCityName(), haven.ShortName, stand.name);
            NoteClan(branch, "clan_history_gentry_sage", text);
            haven.Empire?.RecordHistory(directContent: text);
        }
        else text = string.Format(LM.Get("gentry_sage_refuse_hide"), realm.ShortName, house, head.name, stand.name);
        HousePeerage peerage = clan.house.peerage;
        peerage.puppet = true;
        peerage.empire_id = realm.Empire?.data.id ?? -1L;
        peerage.kingdom_id = realm.Kingdom?.data.id ?? -1L;
        peerage.royal_clan = DynastyOf(realm);
        peerage.granted_at = World.world.getCurWorldTime();
        peerage.last_rite = -1d;
        AddHead(clan, stand, HeirWay.Distant);
        realm.Empire?.AddMandate(GentryHouseRules.SageRefusedMandate);
        PersonView.Of(head).Note(text, "clan_history_gentry_sage", major: true);
        Announce(clan, text, herald: true);
        _sageYear = int.MinValue;
        return true;
    }

    // 可投的华夏之朝：封得了爵、不是异族的，城多的先
    private static CompanyRealm Haven(CompanyRealm from, City seat) => ModClass.EMPIRE_MANAGER == null ? null : ModClass.EMPIRE_MANAGER.ToList()
        .Select(CompanyRealm.Of).Where(realm => realm != null && realm.Empire != from.Empire && GrantsPeerage(realm) && !Foreign(realm, seat) &&
                                                realm.Core.capital?.data != null && Huaxia(realm.Core.capital))
        .OrderByDescending(realm => realm.Empire.countCities()).FirstOrDefault();

    // 两宗归了同一朝：华夏之朝以出奔的那一宗为大宗，异族之朝仍奉自己立的；另一宗让爵
    private static void Reunite(CompanyRealm realm)
    {
        foreach (IGrouping<string, SpecificClan> school in Sages().Where(clan => IsSageHouse(clan) && EmpireOf(Seat(clan)) == realm.Empire)
                     .GroupBy(clan => clan.sage_school).Where(group => group.Count() > 1).ToList())
        {
            List<SpecificClan> houses = school.OrderByDescending(clan => clan.house.peerage.puppet == Foreign(realm, Seat(clan)))
                .ThenBy(clan => clan.house.peerage.granted_at).ToList();
            foreach (SpecificClan yielding in houses.Skip(1))
            {
                EndPeerage(yielding, "merged");
                yielding.sage_school = "";
            }
            _sageYear = int.MinValue;
        }
    }

    // 祭先师：几年一祭，衍圣公主祭；君主偶尔亲祭
    private static void HoldRite(CompanyRealm realm, SpecificClan clan)
    {
        HousePeerage peerage = clan.house.peerage;
        if (peerage.last_rite >= 0d && Date.getYearsSince(peerage.last_rite) < GentryHouseRules.SageRiteYears) return;
        if (SpecificClanManager.getPerson(HeadOf(clan)?.identity ?? -1L) is not { is_alive: true } head) return;
        peerage.last_rite = World.world.getCurWorldTime();
        PersonView emperor = realm.Empire?.EmperorPerson ?? default;
        bool imperial = emperor.Alive && !peerage.puppet && UnityEngine.Random.value < GentryHouseRules.SageImperialRite;
        string text = imperial
            ? string.Format(LM.Get("gentry_sage_rite_imperial"), realm.ShortName, emperor.Name, SageTitle(clan), head.name)
            : string.Format(LM.Get("gentry_sage_rite"), realm.ShortName, head.name, SageTitle(clan));
        PersonView.Of(head).AddRenown(GentryHouseRules.SageRiteRenown);
        if (imperial)
        {
            realm.Empire.AddMandate(GentryHouseRules.SageRiteMandate);
            emperor.Note(text, "clan_history_gentry_sage");
        }
        NoteClan(clan, "clan_history_gentry_sage", text, routine: !imperial);
        if (imperial) Herald(clan, realm.Core, text);
        realm.Empire?.RecordHistory(directContent: text);
        LogService.LogInfo("[EmpireCraft][世家] " + text);
    }

    #endregion

    #region 改尊、移宗

    // 改尊别家：旧正统先师之后的衍圣公降为常爵(公爵，按郡望起封号，不再世袭罔替)
    private static void DemoteSage(CompanyRealm realm, SpecificClan clan)
    {
        HousePeerage peerage = clan.house.peerage;
        string before = PeerageName(clan);
        peerage.sage = false;
        peerage.puppet = false;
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
