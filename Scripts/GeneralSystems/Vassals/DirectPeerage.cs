using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 直接封侯、封王(人物档案，用户 2026-12-23 定)。封号从本国的法理(王)、城(侯)里挑，也可以自己写。
//   · 虚封：只给本人一个爵号，记在族谱上(granted_title)，不传子孙，论罪削爵时夺去；
//   · 实封：封侯的以那座城为食邑(见 CityPeerageSystem)；封王的整块法理立为封国(见 EnfeoffmentHelper.GrantTitle)，
//     政体只许虚封、法理封不出去的，以法理首府为食邑。
public static class DirectPeerage
{
    public sealed class Choice
    {
        public string Place;
        public KingdomTitle Title;
        public City City;
        public int Cities;
        // 连封地能不能一起给；Realm：给的是整块法理，立为封国
        public bool Landed, Realm;
    }

    public static PeeragesLevel Level(bool king) => king ? PeeragesLevel.peerages_2 : PeeragesLevel.peerages_4;

    public static PeeragesLevel LevelOf(PersonalClanIdentity person) =>
        person?.granted_title is { Length: > 0 } && Enum.IsDefined(typeof(PeeragesLevel), person.granted_level)
            ? (PeeragesLevel)person.granted_level : PeeragesLevel.peerages_6;

    // 不能封的原因(本地化键)，能封返回空
    public static string Blocker(PersonView person) =>
        !person.Alive || person.Identity == null && person.Body == null ? "peerage_direct_dead"
        : person.IsKing ? "peerage_direct_ruler"
        : person.Kingdom?.data == null || person.Kingdom.isRekt() ? "peerage_direct_stateless" : null;

    // 爵称照本人所在国的文化写：侯、王、Marquess……
    public static string Suffix(PersonView person, bool king) =>
        TranslateHelper.PeerageName(GentrySystem.LineOf(person.Kingdom?.capital ?? person.City) + "_" + Level(king));

    public static string Name(PersonView person, bool king, string place) => ActorExtension.JoinRealmRank(Bare(place, Suffix(person, king)), Suffix(person, king));

    // 自己写的封号带着爵称的("冠军侯")去掉，免得叠成"冠军侯侯"
    public static string Bare(string typed, string suffix)
    {
        string text = typed?.Trim() ?? "", rank = suffix?.Trim() ?? "";
        return rank.Length > 0 && text.Length > rank.Length && text.EndsWith(rank, StringComparison.Ordinal) ? text.Substring(0, text.Length - rank.Length) : text;
    }

    public static List<Choice> Choices(PersonView person, bool king, int most)
    {
        var found = new List<Choice>();
        Kingdom own = person.Kingdom;
        if (own?.data == null) return found;
        Empire empire = own.GetEmpire();
        Kingdom core = empire?.CoreKingdom ?? own;
        List<City> cities = (empire?.kingdoms_list ?? new List<Kingdom> { own }).Where(realm => realm?.data != null && !realm.isRekt())
            .SelectMany(realm => realm.cities).Where(city => city?.data != null && !city.isRekt()).Distinct().ToList();
        if (king)
        {
            var fiefs = new HashSet<KingdomTitle>(empire == null ? new List<KingdomTitle>() : EnfeoffmentHelper.FindEnfeoffableTitles(empire));
            bool nominal = core.GetRegime()?.enfeoff_virtual_only == true;
            foreach (IGrouping<KingdomTitle, City> group in cities.Where(city => city.GetTitle() != null).GroupBy(city => city.GetTitle()))
            {
                bool realm = !nominal && fiefs.Contains(group.Key);
                City seat = group.Key.title_capital;
                found.Add(new Choice
                {
                    Place = group.Key.data.name, Title = group.Key, City = seat, Cities = group.Count(), Realm = realm, Landed = realm || Feeds(empire, seat)
                });
            }
        }
        if (found.Count == 0)
            found.AddRange(cities.Select(city => new Choice { Place = city.GetCityName(), City = city, Cities = 1, Landed = Feeds(empire, city) }));
        return found.OrderByDescending(choice => choice.Landed).ThenByDescending(choice => choice.Cities)
            .ThenByDescending(choice => choice.City?.getPopulationPeople() ?? 0).Take(most).ToList();
    }

    // 能做食邑的城：朝廷直辖或流官治下，不是都城
    private static bool Feeds(Empire empire, City city) =>
        empire?.CoreKingdom != null && city?.data != null && !city.isRekt() && city.kingdom?.GetEmpire() == empire && !EnfeoffmentHelper.IsRealmCapital(city) &&
        (city.kingdom == empire.CoreKingdom || city.kingdom.IsAdministrativeKingdomType());

    // 封爵。place：封号的地名部分(可以是自己写的)；choice 为空只能虚封。返回封号，没封成返回空
    public static string Grant(PersonView person, bool king, string place, Choice choice, bool landed)
    {
        if (Blocker(person) != null) return null;
        person.Body?.CheckSpecificClan(false);
        if (person.Body != null) person = PersonView.Of(person.Body);
        PersonalClanIdentity self = person.Identity;
        place = Bare(place, Suffix(person, king));
        if (self == null || place.Length == 0) return null;
        Empire empire = person.Kingdom.GetEmpire();
        string name = landed ? GrantLand(empire, person, king, place, choice) : Name(person, king, place);
        if (string.IsNullOrEmpty(name)) return null;
        if (landed)
        {
            // 封国、食邑自有爵称，原先的虚封并进去
            self.granted_title = "";
            self.granted_level = -1;
        }
        else
        {
            self.granted_title = name;
            self.granted_level = (int)Level(king);
            GentrySystem.SetLevel(self, Level(king), current => current != Level(king));
            // 原有王号的改封新号
            if (king && !string.IsNullOrWhiteSpace(self.prince_title)) self.prince_title = name;
            person.Note(string.Format(LM.Get("personal_history_peerage_granted"), empire?.GetEmpireFullName() ?? person.Kingdom.GetKingdomFullName(), name),
                "personal_history_peerage_granted", major: true);
        }
        LogService.LogInfo($"[EmpireCraft][封爵] {person.Name} 封{name}({(landed ? "实封" : "虚封")})");
        return name;
    }

    private static string GrantLand(Empire empire, PersonView person, bool king, string place, Choice choice)
    {
        if (empire == null || choice is not { Landed: true }) return null;
        if (king && choice.Realm)
        {
            if (!EnfeoffmentHelper.GrantTitle(empire, person, choice.Title, 0)) return null;
            Kingdom fief = choice.City?.kingdom;
            if (fief != null && fief != empire.CoreKingdom && place != choice.Place) RealmRename.Apply(fief, place);
            return Name(person, true, place);
        }
        return CityPeerageSystem.Grant(empire, choice.City, person, Level(king), place);
    }

    // 论罪削爵(见 CityPeerageSystem.OnSentenced)
    public static void Strip(PersonalClanIdentity person)
    {
        if (string.IsNullOrEmpty(person?.granted_title)) return;
        PeeragesLevel level = LevelOf(person);
        person.granted_title = "";
        person.granted_level = -1;
        GentrySystem.SetLevel(person, PeeragesLevel.peerages_6, current => current == level);
    }
}
