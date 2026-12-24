using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 直接封爵(人物档案，用户 2026-12-23 定)：伯、侯、公、王四级。封号与封地各选各的(用户 2026-12-25 "哪怕我给他封晋, 给他赵国的地也是完全可行的")：
//   · 封号认一块法理(公、王)或一座城(伯、侯)，也可以是自创的名号(见 PeerageShelf)；一块法理只封一个人；
//   · 封地可给可不给。给的是整块法理的立为封国(见 EnfeoffmentHelper.GrantTitle)，封不出去的、给一座城的作食邑(见 CityPeerageSystem)；
//   · 有没有地，爵都是同一个爵，都传子孙："唯一的区别就是一个有地一个没有地"。
// 爵记在哪：一家的宗子记在世爵上(见 GentrySystem.Decree)；皇族、别人家的族人等记在本人身上(granted_*)，由这里每年传下去；
// 只有食邑、不归世爵的，记在城上
public static class DirectPeerage
{
    public static PeeragesLevel[] Ranks => PeerageShelf.Ranks;

    public sealed class Choice
    {
        public string Place;
        // 整块法理；伯、侯按城选的为空
        public KingdomTitle Title;
        public City City;
        public int Cities;
        // 地能不能给出去；Realm：给的是整块法理，立为封国
        public bool Landed, Realm;
        // 这个封号已经封给了谁
        public PersonalClanIdentity Taken;
        public string Key => Title != null ? "t" + Title.id : "c" + City.id;
    }

    // 封号认法理(公、王)还是认城(伯、侯)
    public static bool ByTitle(PeeragesLevel level) => level >= PeeragesLevel.peerages_3;

    public static PeeragesLevel LevelOf(PersonalClanIdentity person) =>
        person?.granted_title is { Length: > 0 } && Enum.IsDefined(typeof(PeeragesLevel), person.granted_level)
            ? (PeeragesLevel)person.granted_level : PeeragesLevel.peerages_6;

    // 不能封的原因(本地化键)，能封返回空
    public static string Blocker(PersonView person) =>
        !person.Alive || person.Identity == null && person.Body == null ? "peerage_direct_dead"
        : person.IsKing ? "peerage_direct_ruler"
        : person.Kingdom?.data == null || person.Kingdom.isRekt() ? "peerage_direct_stateless" : null;

    // 爵称照本人所在国的文化写：侯、王、Marquess……
    public static string Suffix(PersonView person, PeeragesLevel level) =>
        TranslateHelper.PeerageName(GentrySystem.LineOf(person.Kingdom?.capital ?? person.City) + "_" + level);

    public static string Name(PersonView person, PeeragesLevel level, string place) => ActorExtension.JoinRealmRank(place, Suffix(person, level));

    // 自己写的封号带着爵称的("冠军侯")去掉，免得叠成"冠军侯侯"
    public static string Bare(string typed, string suffix)
    {
        string text = typed?.Trim() ?? "", rank = suffix?.Trim() ?? "";
        return rank.Length > 0 && text.Length > rank.Length && text.EndsWith(rank, StringComparison.Ordinal) ? text.Substring(0, text.Length - rank.Length) : text;
    }

    // 写的名号带着爵称的，爵级照它("冠军侯" → 冠军、侯)；不带的返回 false
    public static bool Parse(PersonView person, string typed, out string place, out PeeragesLevel level)
    {
        string text = typed?.Trim() ?? "";
        foreach (PeeragesLevel rank in Ranks)
        {
            string bare = Bare(text, Suffix(person, rank));
            if (bare.Length == text.Length) continue;
            // "晋国公"的国字是爵称带的
            if (bare.Length == 2 && Name(person, rank, bare.Substring(0, 1)) == text) bare = bare.Substring(0, 1);
            (place, level) = (bare, rank);
            return true;
        }
        (place, level) = (text, PeeragesLevel.peerages_6);
        return false;
    }

    // 本朝能挑的法理或城：封号、封地都从这里选
    public static List<Choice> Choices(PersonView person, PeeragesLevel level)
    {
        var found = new List<Choice>();
        Kingdom own = person.Kingdom;
        if (own?.data == null) return found;
        Empire empire = own.GetEmpire();
        Kingdom core = empire?.CoreKingdom ?? own;
        List<City> cities = (empire?.kingdoms_list ?? new List<Kingdom> { own }).Where(realm => realm?.data != null && !realm.isRekt())
            .SelectMany(realm => realm.cities).Where(city => city?.data != null && !city.isRekt()).Distinct().ToList();
        if (ByTitle(level))
        {
            var fiefs = new HashSet<KingdomTitle>(empire == null ? new List<KingdomTitle>() : EnfeoffmentHelper.FindEnfeoffableTitles(empire));
            bool nominal = core.GetRegime()?.enfeoff_virtual_only == true;
            foreach (IGrouping<KingdomTitle, City> group in cities.Where(city => city.GetTitle() is { data: not null }).GroupBy(city => city.GetTitle()))
            {
                bool realm = !nominal && fiefs.Contains(group.Key);
                City seat = group.Key.title_capital;
                PersonalClanIdentity taken = Occupant(empire, group.Key);
                found.Add(new Choice
                {
                    Place = group.Key.data.name, Title = group.Key, City = seat, Cities = group.Count(), Realm = realm, Landed = realm || Feeds(empire, seat, person),
                    Taken = taken != null && taken != person.Identity ? taken : null
                });
            }
        }
        if (found.Count == 0)
            found.AddRange(cities.Select(city => new Choice { Place = city.GetCityName(), City = city, Cities = 1, Landed = Feeds(empire, city, person) }));
        return found.OrderBy(choice => choice.Taken != null).ThenByDescending(choice => choice.Landed).ThenByDescending(choice => choice.Cities)
            .ThenByDescending(choice => choice.City?.getPopulationPeople() ?? 0).ToList();
    }

    // 能做食邑的城：朝廷直辖或流官治下，不是都城，没有封着别人
    private static bool Feeds(Empire empire, City city, PersonView person) =>
        empire?.CoreKingdom != null && city?.data != null && !city.isRekt() && city.kingdom?.GetEmpire() == empire && !EnfeoffmentHelper.IsRealmCapital(city) &&
        (city.kingdom == empire.CoreKingdom || city.kingdom.IsAdministrativeKingdomType()) &&
        (CityPeerageSystem.Of(city) is not { } peerage || peerage.holder == person.Identity?.id);

    #region 封号归谁

    private static Dictionary<long, PersonalClanIdentity> _claims;
    private static long _claimsOf;
    private static double _claimsAt;
    // 爵记在本人身上、还没传下去的人
    private static List<PersonalClanIdentity> _grantees;

    public static void ResetWorldState()
    {
        _claims = null;
        _grantees = null;
    }

    private static List<PersonalClanIdentity> Grantees => _grantees ??= SpecificClanManager._specificClans.Where(clan => clan != null)
        .SelectMany(clan => clan.SnapshotPeople()).Where(person => person != null && !string.IsNullOrEmpty(person.granted_title) && !person.granted_passed)
        .Distinct().ToList();

    // 本朝哪块法理封出去了、封给了谁(世爵、本人身上的、食邑)
    private static Dictionary<long, PersonalClanIdentity> Claims(Empire empire)
    {
        double now = World.world.getCurWorldTime();
        if (_claims != null && _claimsOf == empire.data.id && _claimsAt == now) return _claims;
        var claims = new Dictionary<long, PersonalClanIdentity>();
        void Put(long title, PersonalClanIdentity holder)
        {
            if (title >= 0 && holder != null) claims[title] = holder;
        }
        foreach (City city in CityPeerageSystem.SeatsIn(empire))
            Put(CityPeerageSystem.Of(city).title_id, SpecificClanManager.getPerson(CityPeerageSystem.Of(city).holder));
        foreach (PersonalClanIdentity person in Grantees)
            if (person.granted_empire_id == empire.data.id) Put(person.granted_title_id, person);
        foreach ((long title, PersonalClanIdentity holder) in GentrySystem.TitleClaims(empire)) Put(title, holder);
        (_claims, _claimsOf, _claimsAt) = (claims, empire.data.id, now);
        return claims;
    }

    // 这块法理作封号封给了谁；没有为空
    public static PersonalClanIdentity Claimant(Empire empire, KingdomTitle title) =>
        empire?.data != null && title != null && Claims(empire).TryGetValue(title.id, out PersonalClanIdentity holder) ? holder : null;

    // 本朝封给本人身上的(品爵页列用)
    public static List<PersonalClanIdentity> GranteesIn(Empire empire) =>
        Grantees.Where(person => person.is_alive && person.granted_empire_id == empire.data.id).ToList();

    // 连朝廷按法理虚封的、据地称号的封国国君一起算
    private static PersonalClanIdentity Occupant(Empire empire, KingdomTitle title)
    {
        if (empire?.data == null) return null;
        if (Claimant(empire, title) is { } claimant) return claimant;
        if (empire.GetLegalPeerageHolder(title) is { } holder && !holder.isRekt()) return holder.GetPersonalIdentity();
        Kingdom landed = empire.GetLandedLegalTitleKingdom(title);
        if (landed?.data == null || landed.isRekt() || landed == empire.CoreKingdom || landed.IsOfficialSeat()) return null;
        PersonalClanIdentity lord = landed.RulerPerson().Identity;
        // 有这块地、封号却是别的(晋王治赵)：赵的名号还空着
        return lord == null || HeldPeerages.DecreedOf(lord).Length > 0 ? null : lord;
    }

    #endregion

    // 封爵。place：封号的地名部分；style：自创的整个名号(非空时照写)；title：封号认的法理；land 为空 = 虚封。返回封号，没封成返回空
    public static string Grant(PersonView person, PeeragesLevel level, string place, string style, KingdomTitle title, Choice land)
    {
        if (Blocker(person) != null || Array.IndexOf(Ranks, level) < 0) return null;
        person.Body?.CheckSpecificClan(false);
        if (person.Body != null) person = PersonView.Of(person.Body);
        PersonalClanIdentity self = person.Identity;
        style = style?.Trim() ?? "";
        place = place?.Trim() ?? "";
        if (self == null || style.Length == 0 && place.Length == 0) return null;
        Empire empire = person.Kingdom.GetEmpire();
        CompanyRealm realm = CompanyRealm.Of(person.Kingdom);
        if (title != null && Occupant(empire, title) is { } taken && taken != self) return null;
        string name = style.Length > 0 ? style : Name(person, level, place);
        long titleId = title?.id ?? -1L;
        City seat = CityPeerageSystem.SeatOf(self);
        if (land != null)
        {
            if (empire == null || !land.Landed) return null;
            if (land.Realm)
            {
                if (!EnfeoffmentHelper.GrantTitle(empire, person, land.Title, 0, name)) return null;
                if (seat != null) CityPeerageSystem.Vacate(seat);
                seat = null;
                Kingdom fief = land.City?.kingdom;
                if (style.Length == 0 && fief != null && fief != empire.CoreKingdom && place != land.Place) RealmRename.Apply(fief, place);
            }
            else if (seat == land.City) CityPeerageSystem.Restyle(seat, level, place, style, titleId);
            else
            {
                if (seat != null) CityPeerageSystem.Vacate(seat);
                seat = land.City;
                CityPeerageSystem.Grant(empire, seat, person, level, place, null, style, titleId);
            }
        }
        // 只改封号的，原有的食邑照旧
        else if (seat != null) CityPeerageSystem.Restyle(seat, level, place, style, titleId);
        ClearLegal(empire, person);
        Clear(self);
        bool house = GentrySystem.Decree(self, realm, level, place, style, titleId);
        if (house) self.prince_title = "";
        else
        {
            if (seat == null) Hold(self, name, level, titleId, empire);
            // 宗室的王号跟着改；降到公侯的没有王号
            if (level < PeeragesLevel.peerages_2) self.prince_title = "";
            else if (!string.IsNullOrWhiteSpace(self.prince_title)) self.prince_title = name;
            GentrySystem.SetLevel(self, level, current => current != level);
        }
        if (land == null)
            person.Note(string.Format(LM.Get("personal_history_peerage_granted"), empire?.GetEmpireFullName() ?? person.Kingdom.GetKingdomFullName(), name),
                "personal_history_peerage_granted", major: true);
        _claims = null;
        LogService.LogInfo($"[EmpireCraft][封爵] {person.Name} 封{name}({(land != null ? "封地 " + land.Place : "没有封地")}，{(house ? "世爵" : seat != null ? "食邑" : "本人")})");
        return name;
    }

    private static void Hold(PersonalClanIdentity person, string name, PeeragesLevel level, long titleId, Empire empire)
    {
        person.granted_title = name;
        person.granted_level = (int)level;
        person.granted_title_id = titleId;
        person.granted_empire_id = empire?.data.id ?? -1L;
        person.granted_passed = false;
        if (!Grantees.Contains(person)) Grantees.Add(person);
    }

    private static void Clear(PersonalClanIdentity person)
    {
        person.granted_title = "";
        person.granted_level = -1;
        person.granted_title_id = person.granted_empire_id = -1L;
        person.granted_passed = false;
        _grantees?.Remove(person);
        _claims = null;
    }

    // 原先朝廷按法理虚封的并进新封的爵，那块法理空出来
    private static void ClearLegal(Empire empire, PersonView person)
    {
        ActorExtension.ActorExtraData extra = person.Body != null ? person.Body.GetOrCreate() : PersonExtras.Get(person.Id);
        if (extra is not { virtual_enfeoff: true }) return;
        long title = extra.virtual_enfeoff_title_id;
        extra.virtual_enfeoff = false;
        extra.virtual_enfeoff_empire_id = -1L;
        extra.virtual_enfeoff_title_id = -1L;
        extra.virtual_enfeoff_peerage_key = "";
        if (empire?.data?.legal_peerage_holders?.TryGetValue(title, out long holder) != true || holder != person.Id) return;
        empire.data.legal_peerage_holders.Remove(title);
        empire.data.legal_peerage_holder_identities?.Remove(title);
        empire.data.legal_peerage_types?.Remove(title);
    }

    // 论罪削爵(见 CityPeerageSystem.OnSentenced)
    public static void Strip(PersonalClanIdentity person)
    {
        if (string.IsNullOrEmpty(person?.granted_title)) return;
        PeeragesLevel level = LevelOf(person);
        Clear(person);
        GentrySystem.SetLevel(person, PeeragesLevel.peerages_6, current => current == level);
    }

    // 连着封国的爵：先君的子女里已经继了本朝封国的那一个
    public static PersonalClanIdentity LandedHeir(Empire empire, PersonalClanIdentity holder)
    {
        if (empire?.data == null || holder == null) return null;
        return KinRoster.Children(holder).FirstOrDefault(child =>
            KingdomRulers.RealmOf(PersonView.Of(child)) is { data: not null } realm && !realm.isRekt() && realm != empire.CoreKingdom &&
            realm.GetEmpire() == empire && !realm.IsOfficialSeat());
    }

    #region 承袭、旧档

    // 每年一轮(见 RoyalHouseSystem)：记在本人身上的爵传给子孙
    public static void Yearly()
    {
        try
        {
            Mend();
            foreach (PersonalClanIdentity person in Grantees.ToList()) Tend(person);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][封爵] 年结失败: {exception.Message}\n{exception.StackTrace}");
        }
    }

    private static void Tend(PersonalClanIdentity person)
    {
        Empire empire = person.granted_empire_id < 0 ? null : ModClass.EMPIRE_MANAGER?.get(person.granted_empire_id);
        bool lost = person.granted_empire_id >= 0 && (empire?.data == null || empire.isRekt() || empire.IsArchived());
        if (person.is_alive)
        {
            // 做了天子、自成一国的，旧爵并入
            if (KingdomRulers.RealmOf(PersonView.Of(person)) is { } realm && person.granted_empire_id >= 0 &&
                (realm == empire?.CoreKingdom || realm.GetEmpire() != empire)) Clear(person);
            return;
        }
        PersonalClanIdentity heir = lost || person._specificClan == null ? null
            : LandedHeir(empire, person) ?? (empire != null ? new FiefLine(empire, person).FindHeir(person, out _)
                : new LivingKinLine(person._specificClan, 0).FindHeir(person, out _));
        // 子孙眼下不在本国也算有后，爵位先空着
        if (heir == null && !lost && person._specificClan != null && !LivingKinLine.Extinct(person, 0)) return;
        person.granted_passed = true;
        Grantees.Remove(person);
        _claims = null;
        // 嗣子自己已有同等以上的爵：不叠
        PeeragesLevel level = LevelOf(person);
        if (heir == null || HeldPeerages.DecreedLevel(heir) >= level) return;
        Hold(heir, person.granted_title, level, person.granted_title_id, empire);
        if (level >= PeeragesLevel.peerages_2 && !string.IsNullOrWhiteSpace(person.prince_title)) heir.prince_title = person.granted_title;
        GentrySystem.SetLevel(heir, level, current => current < level);
        PersonView.Of(heir).Note(string.Format(LM.Get("personal_history_peerage_inherited"), person.granted_title, person.name),
            "personal_history_peerage_inherited", relatedIdentityId: person.id, major: true);
    }

    // 旧档：以前虚封的只有一个名字，补上认的法理；是一家宗子的并进世爵
    public static void Mend()
    {
        foreach (PersonalClanIdentity person in Grantees.Where(person => person.is_alive && person.granted_empire_id < 0).ToList())
        {
            PersonView view = PersonView.Of(person);
            Kingdom home = view.Kingdom;
            if (home?.data == null || home.isRekt()) continue;
            Empire empire = home.GetEmpire();
            PeeragesLevel level = LevelOf(person);
            string name = person.granted_title, style = "";
            if (!Parse(view, name, out string place, out PeeragesLevel read) || read != level) (style, place) = (name, "");
            KingdomTitle title = style.Length > 0 || !ByTitle(level) ? null
                : Choices(view, level).FirstOrDefault(choice => choice.Title != null && choice.Taken == null && choice.Place == place)?.Title;
            bool house = !view.IsKing && GentrySystem.Decree(person, CompanyRealm.Of(home), level, place, style, title?.id ?? -1L, announce: false);
            if (house) Clear(person);
            else if (empire?.data != null) Hold(person, name, level, title?.id ?? -1L, empire);
            _claims = null;
            if (house || empire != null) LogService.LogInfo($"[EmpireCraft][封爵] 旧档补正：{person.name} {name}，{(house ? "并入世爵" : "记在本人")}，法理 {title?.data?.name ?? "无"}");
        }
    }

    #endregion
}
