using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 人从哪一家来(用户 2026-12-16："多半都是虚空人""起义军都是独一党，我甚至看不到他的祖先是谁")。
// 以前补官、募兵、民变推首领都凭空记一位没有父亲的人、多半自成一户；过继的族子、远支入谱的宗子也不写生父。现在：
//   · 先从当地在谱的人家里找现成的人(Pick)：读书出仕多出自世家豪族，农人起事不找当道的大族，败落的旧族两头都有份；
//   · 找不到的多半记作当地某家没上谱的族人(Join)，再不然才自立一户；
//   · 不管哪一种都接上父祖(Link)：谱上有年纪合适的就认他作父，隔了代的补记中间几代，新立的人家补记两代先人。
// 各城有哪些人家、哪些人可用，随族谱年结顺手收一遍(见 VirtualGenealogySystem.Year)，用的时候再逐个核对
public static class FamilyRoots
{
    private sealed class Index
    {
        // 城编号 → 可用的成年人；城编号 → 在那里安家的宗族(连同谱上已没有在世族人的)
        public readonly Dictionary<long, List<long>> People = new();
        public readonly Dictionary<long, HashSet<long>> Families = new();
    }

    private static Index _ready, _building;
    private static object _world;
    private const int AdultFrom = 16, AdultTo = 50;
    // 一座城至多看这么多家、这么多人
    private const int MaxTries = 48;
    // 从一族里认父亲至多往回看这么多人
    private const int MaxElders = 60;

    public static void ResetWorldState()
    {
        _ready = _building = null;
        _world = null;
    }

    #region 各城的人家

    internal static void BeginRound() => _building = new Index();

    internal static void Note(SpecificClan clan, PersonalClanIdentity person, int age) => Note(_building, clan, person, age);

    private static void Note(Index index, SpecificClan clan, PersonalClanIdentity person, int age)
    {
        if (index == null || person.virtual_city_id <= 0) return;
        Add(index.Families, person.virtual_city_id, clan.id);
        if (age < AdultFrom || age > AdultTo || person.sex != ActorSex.Male || person.is_concubine) return;
        if (!index.People.TryGetValue(person.virtual_city_id, out List<long> list)) index.People[person.virtual_city_id] = list = new List<long>();
        list.Add(person.id);
    }

    internal static void EndRound()
    {
        if (_building == null) return;
        NoteSeats(_building);
        _ready = _building;
        _building = null;
        _world = ModClass.EMPIRE_MANAGER;
    }

    // 郡望、祖籍所在的城也算那家的地方：族人散尽的旧族从这里再出人
    private static void NoteSeats(Index index)
    {
        foreach (SpecificClan clan in SpecificClanManager._specificClans)
        {
            if (clan == null) continue;
            long city = clan.gentry_seat_city_id > 0 ? clan.gentry_seat_city_id : clan.ancestral_city_id;
            if (city > 0) Add(index.Families, city, clan.id);
        }
    }

    private static void Add(Dictionary<long, HashSet<long>> map, long city, long clan)
    {
        if (!map.TryGetValue(city, out HashSet<long> set)) map[city] = set = new HashSet<long>();
        set.Add(clan);
    }

    private static Index Ready()
    {
        // 读档时世界对象不换，帝国管理器换新的：拿它认是不是换了世界
        if (_ready != null && ReferenceEquals(_world, ModClass.EMPIRE_MANAGER)) return _ready;
        var index = new Index();
        foreach (PersonalClanIdentity person in SpecificClanManager._globalPersonLookup.Values)
            if (person != null && person.is_alive && person.is_virtual && person._specificClan is SpecificClan clan)
                Note(index, clan, person, person.age);
        NoteSeats(index);
        _world = ModClass.EMPIRE_MANAGER;
        return _ready = index;
    }

    // 列过世家豪族、如今败落了的旧族
    public static bool Fallen(SpecificClan clan) =>
        clan != null && !GentrySystem.IsLanded(clan) && (clan.gentry_since >= 0d || clan.house?.heads.Count > 0);

    private static float Weight(SpecificClan clan, bool humble)
    {
        GenealogyRules rules = GenealogyRules.Config;
        if (Fallen(clan)) return rules.weight_fallen;
        if (!GentrySystem.IsLanded(clan)) return rules.weight_common;
        // 农人起事、募兵、选宦官不找当道的大族
        return humble ? 0f : clan.gentry ? rules.weight_great : rules.weight_local;
    }

    private static SpecificClan Draw(List<(SpecificClan clan, float weight)> pool)
    {
        float total = pool.Sum(item => item.weight);
        if (total <= 0f) return null;
        float roll = UnityEngine.Random.value * total;
        foreach ((SpecificClan clan, float weight) in pool)
            if ((roll -= weight) < 0f) return clan;
        return pool[pool.Count - 1].clan;
    }

    private static List<long> Sample(IReadOnlyCollection<long> all)
    {
        List<long> list = all.ToList();
        if (list.Count <= MaxTries) return list;
        // 不全看：打乱着取前面几十个
        for (int i = 0; i < MaxTries; i++)
        {
            int other = UnityEngine.Random.Range(i, list.Count);
            (list[i], list[other]) = (list[other], list[i]);
        }
        return list.GetRange(0, MaxTries);
    }

    #endregion

    #region 挑人

    // 从当地在谱的人家里找一位合适的；没有返回空
    public static PersonalClanIdentity Pick(City home, PersonRecruit.Kind kind, PopGroup group, int from, int to)
    {
        GenealogyRules rules = GenealogyRules.Config;
        float chance = kind switch
        {
            PersonRecruit.Kind.Scholar => rules.scholar_kin,
            PersonRecruit.Kind.Soldier => rules.soldier_kin,
            _ => rules.eunuch_kin
        };
        if (UnityEngine.Random.value >= chance || !Ready().People.TryGetValue(home.data.id, out List<long> ids)) return null;
        bool humble = Humble(kind, group), eunuch = kind == PersonRecruit.Kind.Eunuch;
        var fit = new List<PersonalClanIdentity>();
        foreach (long id in Sample(ids))
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(id);
            if (person != null && Free(person, home, group, from, to) && (!eunuch || person.children.Count == 0)) fit.Add(person);
        }
        if (fit.Count == 0) return null;
        SpecificClan clan = Draw(fit.GroupBy(person => person._specificClan).Select(house => (house.Key, Weight(house.Key, humble))).ToList());
        return clan == null ? null : fit.Where(person => person._specificClan == clan).OrderByDescending(person => person.virtual_renown).First();
    }

    private static bool Humble(PersonRecruit.Kind kind, PopGroup group) =>
        kind != PersonRecruit.Kind.Scholar || group.social_class.IsPeasantry();

    // 闲着的：在世、没有实体、没在任上也没别的名分，不是皇族王族，没坐牢、没被禁锢、不在丁忧致仕
    private static bool Free(PersonalClanIdentity person, City home, PopGroup group, int from, int to)
    {
        if (!person.is_alive || !person.is_virtual || person.virtual_city_id != home.data.id || person.sex != ActorSex.Male ||
            person.is_concubine || person.disinherited || person.stripped_royal || person.retired || person.virtual_immortal ||
            person.law_imprisonment != null || person.banned_office_empires?.Count > 0 || person.banned_office_kingdoms?.Count > 0 ||
            person.mourning_until > World.world.getCurWorldTime() || person.species != group.species ||
            (person.culture ?? "") != (group.culture ?? "")) return false;
        int age = person.age;
        if (age < from || age > to || !string.IsNullOrEmpty(person.officeName) || !string.IsNullOrEmpty(person.prince_title)) return false;
        SpecificClan clan = person._specificClan;
        if (clan == null || VirtualGenealogySystem.RankOf(clan) == GenealogyRules.Rank.Royal) return false;
        if (person._actor != null) return false;
        return !PersonDeath.Serving(person) && !KingdomRulers.IsRuler(PersonView.Of(person));
    }

    // 记作当地哪一家没上谱的族人；没有合适的返回空(自立一户)
    public static SpecificClan Join(City home, PersonRecruit.Kind kind, PopGroup group)
    {
        if (UnityEngine.Random.value >= GenealogyRules.Config.join_family ||
            !Ready().Families.TryGetValue(home.data.id, out HashSet<long> ids)) return null;
        bool humble = Humble(kind, group);
        var pool = new List<(SpecificClan, float)>();
        foreach (long id in Sample(ids))
        {
            SpecificClan clan = SpecificClanManager.Get(id);
            if (clan == null) continue;
            GenealogyRules.Rank rank = VirtualGenealogySystem.RankOf(clan);
            // 始祖、亡国的皇族王族另有名分，不随便认；一家在谱的人满了也不再添
            if (rank == GenealogyRules.Rank.Royal || clan.royal_lineage || clan.HasHistoryEmpire() ||
                clan.Count >= GenealogyRules.Config.Of(rank).alive) continue;
            PersonalClanIdentity kin = SpecificClanManager.getPerson(clan.founder) ?? clan.SnapshotPeople().FirstOrDefault();
            if (kin == null || kin.species != group.species || (kin.culture ?? "") != (group.culture ?? "")) continue;
            float weight = Weight(clan, humble);
            if (weight > 0f) pool.Add((clan, weight));
        }
        return Draw(pool);
    }

    #endregion

    #region 接父祖

    // 给谱上没有父亲的人接上父祖：同族里有年纪合适的认作父，隔了代的补记中间几代，都没有就只补父辈。
    // ancestors：新立的人家补记几代先人
    public static void Link(SpecificClan clan, PersonalClanIdentity person, int ancestors = 0)
    {
        if (clan == null || person == null || person.father > 0 || person.mother > 0) return;
        try
        {
            GenealogyRules rules = GenealogyRules.Config;
            double now = World.world.getCurWorldTime();
            double born = Born(person, now);
            if (double.IsNaN(born)) return;
            PersonalClanIdentity nearest = null;
            double nearestBorn = double.NaN;
            var fathers = new List<PersonalClanIdentity>();
            foreach (PersonalClanIdentity elder in clan.SnapshotPeople().Where(other => other != null && other.id != person.id && other.is_main &&
                         !other.is_concubine && other.IsHeirPriority()).OrderByDescending(other => other.id).Take(MaxElders))
            {
                double at = Born(elder, now);
                if (double.IsNaN(at)) continue;
                if (rules.CanFather(at / 60d, Died(elder), born / 60d) && !Childbound(elder)) fathers.Add(elder);
                if (at / 60d + rules.parent_min <= born / 60d && (nearest == null || at > nearestBorn))
                {
                    nearest = elder;
                    nearestBorn = at;
                }
            }
            // 子女少的在前：不让一人名下忽然多出一堆儿子
            PersonalClanIdentity father = fathers.OrderBy(elder => elder.children.Count).ThenBy(elder => elder.id).FirstOrDefault();
            if (father != null)
            {
                Bind(father, person);
                return;
            }
            List<double> between = nearest == null ? null : rules.Between(nearestBorn / 60d, born / 60d);
            PersonalClanIdentity above = between == null ? null : nearest;
            if (between == null)
            {
                // 谱牒失考：只补父辈几代，不硬接那位隔得太久的先人
                int count = Math.Max(1, ancestors);
                between = new List<double>();
                for (int i = count; i >= 1; i--) between.Add(born / 60d - rules.generation_years * i);
            }
            foreach (double year in between)
            {
                PersonalClanIdentity elder = Elder(clan, person, above, year * 60d, now);
                if (above != null) Bind(above, elder);
                above = elder;
            }
            if (above != null) Bind(above, person);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][族谱] 接父祖失败({person.name}): {exception.Message}");
        }
    }

    // 西方在位的君主有几个孩子是清楚的，来历不明的族人不认到他名下：下面认父先挑子女少的，
    // 无子的国王会凭空多出儿子，绝嗣、外家入继都轮不上
    private static bool Childbound(PersonalClanIdentity elder) =>
        elder.is_alive && KingdomRulers.RealmOf(PersonView.Of(elder)) is Kingdom realm && WesternRealm.Applies(realm);

    // 补记一位已故的先人(只有姓名、生卒)
    private static PersonalClanIdentity Elder(SpecificClan clan, PersonalClanIdentity descendant, PersonalClanIdentity above, double born, double now)
    {
        long id = OverallHelperFunc.IdGenerator.NextId();
        int years = Math.Max(GenealogyRules.Config.parent_min + 14,
            RealisticAgeSystem.NaturalDeathAge(id, RealisticAgeSystem.MeanDeathAge(descendant.culture)));
        double died = Math.Min(now - 60d, born + years * 60d);
        var elder = new PersonalClanIdentity
        {
            id = id,
            specific_clan_id = clan.id,
            actor_id = -1L,
            is_alive = false,
            death_history_recorded = true,
            recordedAge = Math.Max(0, (int)((died - born) / 60d)),
            birthday = Date.getDate(born),
            deathday = Date.getDate(died),
            sex = clan.isMalePriority() ? ActorSex.Male : ActorSex.Female,
            species = descendant.species,
            culture = descendant.culture,
            generation = above != null ? above.generation + 1 : Math.Max(1, descendant.generation - 1),
            birthplace = descendant.birthplace,
            is_main = true
        };
        elder.name = VirtualGenealogySystem.ChildName(clan, elder, above ?? descendant);
        clan.Upsert(elder);
        SpecificClanManager._globalPersonLookup[elder.id] = elder;
        return elder;
    }

    private static void Bind(PersonalClanIdentity parent, PersonalClanIdentity child)
    {
        if (parent.isMale()) child.father = parent.id;
        else child.mother = parent.id;
        child.generation = parent.generation + 1;
        if (!parent.children.Contains(child.id)) parent.children.Add(child.id);
    }

    private static double Born(PersonalClanIdentity person, double now) => VirtualGenealogySystem.BornTime(person, now);

    // 卒年(带小数)；在世、或只是销户(人还在，族谱上到此为止)的为空；卒日认不出的当早已不在
    private static double? Died(PersonalClanIdentity person)
    {
        if (person.is_alive) return null;
        string last = person.personal_history?.LastOrDefault(record => record?.event_key == BiographySystem.DeathKey)?.content;
        if (!string.IsNullOrEmpty(last) && (last == LM.Get("virtual_person_clan_dormant") || last == LM.Get("virtual_person_clan_dispersed"))) return null;
        return HistoryDateFormatter.TryParseTime(person.deathday, out double died) ? died / 60d : double.MinValue;
    }

    #endregion
}
