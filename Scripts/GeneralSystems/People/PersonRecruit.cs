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
//   · 同城同出身的人家在世不到 HouseMax 人的记进那一家(同姓同辈)，不然自立一家；出仕前不添丁(is_main 为假)，免得族谱越滚越大；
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
    private const int HouseMax = 4;

    // 每种出身、每座城最近一户(城编号 → 宗族编号)
    private static readonly Dictionary<(Kind, long), long> Houses = new();

    public static void ResetWorldState() => Houses.Clear();

    // 读档后认回的人家(挂名统领从族谱生平里认出兵出身的人家，见 CorpsSystem.EnsureFormerScan)
    public static void RememberHouse(Kind kind, long cityId, long clanId)
    {
        if (cityId > 0 && clanId > 0) Houses[(kind, cityId)] = clanId;
    }

    // group：指定从哪组背景人口出(科举照应考的那组，种族、文化与考分一致，见 ExamSystem)；不给、给的不够一人的照出身抽
    public static PersonalClanIdentity Record(City home, Kind kind, PopGroup group = null)
    {
        if (home?.data == null || home.isRekt() || World.world == null) return null;
        if (group == null || group.Background < 1f || string.IsNullOrEmpty(group.species)) group = Draw(home, kind);
        if (group == null || string.IsNullOrEmpty(group.species)) return null;
        string culture = group.culture ?? "";
        long id = OverallHelperFunc.IdGenerator.NextId();
        SpecificClan house = Houses.TryGetValue((kind, home.data.id), out long houseId) ? SpecificClanManager.Get(houseId) : null;
        PersonalClanIdentity elder = house?.SnapshotPeople().Where(member => member != null && member.culture == culture)
            .OrderBy(member => member.generation).FirstOrDefault();
        if (house == null || elder == null || house.LivingPeople.Count >= HouseMax) house = null;
        long clanId = house?.id ?? OverallHelperFunc.IdGenerator.NextId();
        if (!Name(home, culture, id, clanId, out string given, out string surname)) return null;
        if (house != null)
        {
            string kinName = SurnameInheritanceSystem.SurnameOf(elder);
            surname = !string.IsNullOrWhiteSpace(kinName) ? kinName : house.name;
        }
        double now = World.world.getCurWorldTime();
        (int min, int max) = Ages(kind);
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
            generation = house != null ? elder.generation : 1,
            is_main = false,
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
            Houses[(kind, home.data.id)] = clan.id;
        }
        clan.Upsert(person);
        SpecificClanManager._globalPersonLookup[person.id] = person;
        SpecificClanManager._actorToPersonLookup[person.actor_id] = person;
        // 出身的阶层、立场记进扩展数据(派系、政党按它认人，见 PartyPeople.ClassOf、FactionPeople.Ideology)；
        // 人物表条目立刻建好，按原版出生时的掷法记一两个心性特质(贪婪、野心……，宠臣、志向、入派看它)
        ActorExtension.ActorExtraData extra = PersonExtras.GetOrCreate(person.actor_id);
        extra.personal_identity = person.id;
        extra.socialClass = group.social_class;
        extra.personal_ideology = group.ideology.ToString();
        if (People.Track(person) is EmpireCraft.Scripts.Data.Person record) RollTemper(record);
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
