using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 从一座城的背景人口里记一位新人入谱(2026-12-01 朝堂人物纯数据化第 7 期)：不生成实体，也不从人口里扣
// (他本来就算在这座城的人口里，同虚拟族人)。纯净地图下补官、补宦官、补兵都走这里，代替从人口生成实体(SpawnOfficial 一类)。
// 写法同挂名统领的新兵(CorpsSystem.Generals.RecordRecruit)：
//   · 种族文化照这座城的背景人口取样(读书人优先官僚、市民、商人、贵族、地主人家，见 CityPopulationSystem.DrawScholarGroup)；
//   · 先从当地在谱的人家里找现成的人，找不到的多半记作某家没上谱的族人，再不然自立一户；都接上父祖(见 FamilyRoots)；
//   · 人物编号从原版编号池取(People.NewId)，官身、名册、派系都按它认；生平记一笔出身(event_key = RecruitKey)。
public static class PersonRecruit
{
    public enum Kind
    {
        Scholar,
        Soldier,
        Eunuch
    }

    public const string RecruitKey = "person_recruit";

    // group：指定从哪组背景人口出(科举照应考的那组，种族、文化与考分一致，见 ExamSystem)；不给、给的不够一人的照出身抽
    // alone：不从现成人家里找、也不补先人(要编进别家的宗室远支)
    public static PersonalClanIdentity Record(City home, Kind kind, PopGroup group = null, bool alone = false)
    {
        if (home?.data == null || home.isRekt() || World.world == null) return null;
        if (group == null || group.Background < 1f || string.IsNullOrEmpty(group.species)) group = Draw(home, kind);
        if (group == null || string.IsNullOrEmpty(group.species)) return null;
        string culture = group.culture ?? "";
        (int min, int max) = Ages(kind);
        if (!alone && FamilyRoots.Pick(home, kind, group, min, max) is PersonalClanIdentity kin) return Enlist(kin, home, kind, group);
        long id = OverallHelperFunc.IdGenerator.NextId();
        SpecificClan house = alone ? null : FamilyRoots.Join(home, kind, group);
        // 跟着谱上辈分最晚的一位取姓
        PersonalClanIdentity elder = house?.SnapshotPeople().Where(member => member != null && member.is_main)
            .OrderByDescending(member => member.generation).FirstOrDefault();
        if (elder == null) house = null;
        long clanId = house?.id ?? OverallHelperFunc.IdGenerator.NextId();
        if (!Name(home, culture, id, clanId, out string given, out string surname)) return null;
        if (house != null)
        {
            string kinName = SurnameInheritanceSystem.SurnameOf(elder);
            surname = !string.IsNullOrWhiteSpace(kinName) ? kinName : house.name;
        }
        double now = World.world.getCurWorldTime();
        int years = UnityEngine.Random.Range(min, max + 1);
        // 出生时刻(族谱年纪按它算，见 PersonalClanIdentity.birth_time)
        double born = VirtualGenealogySystem.BornAgo(now, years, UnityEngine.Random.Range(0, 12) * 5d);
        bool invert = OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out var rule) && rule?.Unit?.is_invert == true;
        var person = new PersonalClanIdentity
        {
            id = id,
            specific_clan_id = clanId,
            actor_id = People.NewId(),
            is_alive = true,
            is_virtual = true,
            virtual_since = now,
            virtual_city_id = home.data.id,
            recordedAge = years,
            birthday = Date.getDate(born),
            birth_time = born,
            sex = ActorSex.Male,
            species = group.species,
            culture = culture,
            generation = house != null ? elder.generation : 1 + GenealogyRules.Config.new_house_ancestors,
            is_main = true,
            given_name = given,
            surname = surname ?? "",
            birthplace = home.GetCityName() ?? ""
        };
        person.name = string.IsNullOrWhiteSpace(surname) ? given
            : invert ? OverallHelperFunc.JoinNameParts(given, surname) : OverallHelperFunc.JoinNameParts(surname, given);
        SpecificClan clan = house;
        if (clan == null)
        {
            clan = new SpecificClan
            {
                _cache = new Dictionary<long, PersonalClanIdentity>(),
                id = clanId,
                name = string.IsNullOrWhiteSpace(surname) ? given : surname,
                established_timestamp = now,
                clan_sex_priority = SpecificClanType.MalePriority,
                color = ColorSelector.NextColor(),
                founder = person.id
            };
            clan.RecordAncestralCity(home);
            SpecificClanManager.AddClan(clan);
        }
        clan.Upsert(person);
        SpecificClanManager._globalPersonLookup[person.id] = person;
        if (!alone)
        {
            FamilyRoots.Link(clan, person, GenealogyRules.Config.new_house_ancestors);
            // 新立的人家以补记的先人为始祖
            if (house == null)
                for (PersonalClanIdentity up = SpecificClanManager.getPerson(person.father); up != null; up = SpecificClanManager.getPerson(up.father))
                    clan.founder = up.id;
        }
        return Enlist(person, home, kind, group);
    }

    // 出仕：给人物编号、人物表条目、阶层立场、心性特质，生平记一笔出身
    private static PersonalClanIdentity Enlist(PersonalClanIdentity person, City home, Kind kind, PopGroup group)
    {
        // 谱上生的人没有人物编号(只有单位与在朝的人才有)
        if (person.actor_id <= 0) person.actor_id = People.NewId();
        SpecificClanManager._actorToPersonLookup[person.actor_id] = person;
        if (string.IsNullOrEmpty(person.birthplace)) person.birthplace = home.GetCityName() ?? "";
        // 出身的阶层、立场记进扩展数据(派系、政党按它认人，见 PartyPeople.ClassOf、FactionPeople.Ideology)；
        // 人物表条目立刻建好，按原版出生时的掷法记一两个心性特质(贪婪、野心……，宠臣、志向、入派看它)
        ActorExtension.ActorExtraData extra = PersonExtras.GetOrCreate(person.actor_id);
        extra.personal_identity = person.id;
        extra.socialClass = group.social_class;
        extra.personal_ideology = group.ideology.ToString();
        extra.ideology_axes = IdeologyPopulationSystem.Scatter(CityPopulationSystem.GroupPoint(group)).Stored().ToArray();
        if (People.Track(person) is EmpireCraft.Scripts.Data.Person record && (record.traits == null || record.traits.Count == 0)) RollTemper(record);
        PersonView.Of(person).Note(string.Format(LM.Get(BioKey(kind)), home.GetCityName()), RecruitKey);
        return person;
    }

    // 心性特质(原版"mind"一组：贪婪、野心、知足、诚实、多疑、狡诈……)：同原版出生时的掷法按 rate_birth 加权，抽一两个，相克的不同时有
    private const string TemperGroup = "mind";
    private static List<ActorTrait> _tempers;

    private static void RollTemper(EmpireCraft.Scripts.Data.Person record)
    {
        _tempers ??= AssetManager.traits?.list?.Where(trait => trait != null && trait.group_id == TemperGroup && trait.rate_birth > 0)
            .ToList();
        if (_tempers == null || _tempers.Count == 0) return;
        record.traits ??= new List<string>();
        int count = UnityEngine.Random.value < 0.5f ? 1 : 2;
        for (int i = 0; i < count; i++)
        {
            List<ActorTrait> open = _tempers.Where(trait => !record.traits.Contains(trait.id) &&
                                                             (trait.opposite_list == null ||
                                                              !trait.opposite_list.Any(record.traits.Contains))).ToList();
            int total = open.Sum(trait => trait.rate_birth);
            if (total <= 0) return;
            int roll = UnityEngine.Random.Range(0, total);
            foreach (ActorTrait trait in open)
            {
                if ((roll -= trait.rate_birth) >= 0) continue;
                record.traits.Add(trait.id);
                break;
            }
        }
    }

    private static PopGroup Draw(City home, Kind kind) => kind switch
    {
        Kind.Scholar => CityPopulationSystem.DrawScholarGroup(home),
        Kind.Soldier => CityPopulationSystem.DrawBackground(home, candidate => candidate.Background >= 1f &&
                                                                             SlaverySystem.CanRecruit(candidate) &&
                                                                             !string.IsNullOrEmpty(candidate.species)),
        _ => CityPopulationSystem.DrawBackground(home, candidate => candidate.Background >= 1f &&
                                                                  !string.IsNullOrEmpty(candidate.species))
    };

    private static (int min, int max) Ages(Kind kind) => kind switch
    {
        Kind.Scholar => (22, 45),
        Kind.Soldier => (24, 40),
        _ => (18, 40)
    };

    private static string BioKey(Kind kind) => kind switch
    {
        Kind.Scholar => "bio_person_recruit_scholar",
        Kind.Soldier => "bio_corps_recruit",
        _ => "bio_person_recruit_eunuch"
    };

    // 名照族谱添丁的起法(按文化字表起，取末段)，姓照本文化新立氏族的起法(取氏族名里姓的那段)
    private static bool Name(City home, string culture, long id, long clanId, out string given, out string surname)
    {
        given = "";
        surname = "";
        for (int attempt = 0; attempt < 5 && string.IsNullOrWhiteSpace(given); attempt++)
        {
            string generated = CultureService.GenerateCulturalName(MetaType.Unit, id + attempt, culture, ActorSex.Male) ??
                               Borrowed(home, MetaType.Unit, id + attempt, ActorSex.Male);
            string[] parts = (generated ?? "").SplitNameParts();
            given = parts.Length > 0 ? parts[parts.Length - 1] : "";
        }
        if (string.IsNullOrWhiteSpace(given)) return false;
        string clanName = CultureService.GenerateCulturalName(MetaType.Clan, clanId, culture) ??
                          Borrowed(home, MetaType.Clan, clanId, ActorSex.None);
        string[] clanParts = (clanName ?? "").SplitNameParts();
        if (clanParts.Length > 0)
        {
            int pos = OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out var rule) && rule?.Clan != null &&
                      rule.Clan.name_pos >= 0 && rule.Clan.name_pos < clanParts.Length ? rule.Clan.name_pos : 0;
            surname = clanParts[pos];
        }
        return true;
    }

    // 本文化一个人都不在地图上时借城主、君主的文化起名(城主要有实体：纯净地图下城主多是纯数据人，见 CityLeaders，就借君主的)
    private static string Borrowed(City home, MetaType type, long id, ActorSex sex)
    {
        Actor template = home.LeaderBody() ?? home.kingdom?.RulerBody();
        // 城主、君主也没有实体(纯数据人)：借这座城、这个国的原版文化对象的字表起
        if (template?.data == null || template.isRekt())
            return CultureService.GenerateNativeName(home.culture, type, id, sex) ??
                   CultureService.GenerateNativeName(home.kingdom?.culture, type, id, sex);
        try
        {
            string generated = template.generateName(type, id, sex);
            return string.IsNullOrWhiteSpace(generated) ? null : generated;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
