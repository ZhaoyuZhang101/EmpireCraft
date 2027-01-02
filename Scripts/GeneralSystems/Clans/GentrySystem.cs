using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 世家(用户 2026-10-16："我可能还需要一个世家系统"；选了门第郡望、仕途垄断、庄园部曲、兴衰站队四样，只给华夏)。
// 第一步——门第与郡望：
//   · 每年给每个在世的华夏宗族(在位皇帝的宗室除外)算一回"门第"目标(0~100)：
//       族人做官(在任官员每人 6，城主 4，诸侯王 12；虚拟族人记着官职的 3)、爵位与领有的头衔(每个 5，荣誉爵位 6，藩王 6)，
//       这两项合计至多 60；先世官爵(过世族人做过官、有爵位头衔、封过王的，每远一代打七折，至多 20，见 Ancestry)；
//       郡望之城的田产(5×√份数，至多 15)；名望最高的三人(每 30 名望 1，至多 10)；
//       族大(2×√谱上在世族人至多 10，与 5×lg 族众取大，至多 15——百人 10、千人 15，见 GentrySystem.Kin)；
//       年深(立族每 15 年 1，至多 10)；与世家、宗室联姻(每对 2，至多 8)；
//     门第向目标靠拢——升得快(每年一成五)、跌得慢(每年半成)：家道中落要好些年；
//   · 门第到三十列为世家，跌到二十二以下不再是世家；七十以上甲等、五十五乙等、四十丙等，其余丁等；
//   · 郡望：田产最多的城，没有田产按祖籍，再没有按族人最多的城；称"某城某氏"；
//   · 头一次算(旧存档、新开局)直接到位、不记史；此后列为世家、门第衰微记入郡望所在帝国的史册(每国每年至多三条)。
// 第二步——仕途垄断：
//   · 官缺由世家子弟补上的机会：施行九品中正 七成五，施行察举 四成，二者都没有(世卿世禄) 两成五，施行科举以后靠恩荫三成五(科举那一支补官也先过一遍世家，见 OfficeSelector)；
//     再乘在册世家的声势(势力合计，0.6~1.3 倍，至多九成五，见 GentrySystem.Kin)；
//     从本帝国郡望在册的世家里按势力挑一家，取那家在本国的成年族人(实体优先，没有就把虚拟族人落成实体)；
//   · 九品中正期间门第固化：门第跌得慢一半。
// 第三步——庄园部曲：
//   · 荫户：世家在城里的田产荫庇佃户，那座城的税少收(每家：占地份额 × 2 × 门第/100；郡望之城再与族众每人三口佃客取大)，
//     一城至多少收两成五，施行均田以后减半；荫户也不服兵役(见 CorpsSystem 的兵源)；
//   · 部曲：郡望之城有敌军占地或交战时，世家聚部曲成一支义军守城(族众每人一个半，抽本城可出丁口的百分之二到三十)，
//     三年至多一次，仗打完就散；
//   · 据城自守：甲、乙等世家的郡望不是国都，所在国正在打仗、朝廷衰弱(法统二十以下或皇位空缺)，每年百分之四的机会
//     由族中名望最高的人据城自立；天下裂土时，郡望在京畿的甲等世家各有一半机会据城自守(见 InterregnumSystem)。
// 第四步——兴衰与站队：
//   · 择主：两朝并立、天下裂土时，世家依附郡望所在的那一朝；附的世家门第合计每 40 得法统 1(至多 10)，
//     史册记"某氏、某氏等若干家附某朝"(见 ChooseSides)；
//   · 篡位：篡位者出自世家，诸世家多附之(法统 +5)；起于寒门，甲乙等世家耻之(每家 -2，至多 -8)；
//   · 皇权压门阀：帝党、文官可请"修氏族志"(以当朝官爵重定门第：族中有人在朝的升、没人出仕的降，法统 +3，三十年一次)；
//     法家、帝党可请"抑豪强"(抄没门第最高三家一半田产、家财入国库，这几家门第 -10，贵族地主怨、农民喜，二十年一次)。
// 宗族成千上万，按帧分批算(见 Tick)。
public static partial class GentrySystem
{
    public const float EnterAt = 30f, LeaveAt = 22f;
    public const string NineRankNode = "huaxia_nine_rank", RecommendationNode = "huaxia_recommendation",
        ExamNode = "huaxia_examination_officialdom";
    private const float NineRankMonopoly = 0.75f, RecommendationMonopoly = 0.4f, HereditaryMonopoly = 0.25f, ExamYinMonopoly = 0.35f;
    // 别的文明的名门把持官位的机会：西方封建贵族、日本家格、游牧贵种重，阿拉伯望族轻；近代以后都不再优先
    private static readonly Dictionary<string, float> LineMonopoly = new()
        { ["Roma"] = 0.45f, ["Japan"] = 0.55f, ["Arabic"] = 0.3f, ["Youmu"] = 0.5f, ["Origins"] = 0.25f };
    public const int ModernEra = 7;
    private const int CandidateClans = 12, CandidateTries = 3;
    private const float ShelterPerShare = 2f, ShelterCap = 0.25f, RetainerMin = 0.02f, RetainerMax = 0.3f,
        AutonomyChance = 0.04f, FractureAutonomyChance = 0.5f;
    private const int RetainerCooldownYears = 3, AutonomyMandate = 20, FractureAutonomyMax = 2;
    public const string EqualFieldNode = "huaxia_land_equalization";
    private const float RiseRate = 0.15f, FallRate = 0.05f;
    private const int MaxRecordsPerEmpire = 3;

    private static readonly FrameBudgetQueue<long> Queue = new(1.5d, Assess, "世家门第");
    private static double _lastPass = -1d;
    private static readonly Dictionary<long, (float share, long city)> Land = new();
    private static readonly HashSet<SpecificClan> Ruling = new();
    private static readonly Dictionary<long, int> Recorded = new();
    // 各城被世家荫庇的份额(上一轮结算时算)；在册世家(上一轮)
    private static readonly Dictionary<long, float> Sheltered = new();
    private static readonly List<long> GentryIds = new();
    private static double _lastMonth = -1d;

    public static void ResetWorldState()
    {
        Queue.Cancel();
        _lastPass = -1d;
        _lastMonth = -1d;
        Sheltered.Clear();
        GentryIds.Clear();
        Land.Clear();
        Ruling.Clear();
        Recorded.Clear();
        Registry.Clear();
        RetainedNews.Clear();
        LineageBook.ResetWorldState();
        Facts.Clear();
        Regards.Clear();
        Seated.Clear();
        _seatedAt = -1d;
        ResetHouses();
        _noblesQuiet = true;
    }

    #region 查询

    public static bool IsGentry(SpecificClan clan) => clan != null && clan.gentry;

    // 世家子弟：同源支脉的也算(见 GreatHouse)
    public static bool IsGentry(Actor actor) => OfHouse(actor?.GetSpecificClan());

    public static float Pedigree(SpecificClan clan) => clan?.gentry_pedigree ?? 0f;

    // 门第等第：1 甲、2 乙、3 丙、4 丁
    public static int Grade(float pedigree) => pedigree >= 70f ? 1 : pedigree >= 55f ? 2 : pedigree >= 40f ? 3 : 4;

    public static string GradeName(SpecificClan clan) => clan?.noble_title > NobilityRules.None ? NobleName(clan.noble_title) : Term("gentry_grade_" + Grade(Pedigree(clan)), clan);

    public static City Seat(SpecificClan clan)
    {
        long id = clan?.gentry_seat_city_id ?? -1L;
        City city = id > 0 ? World.world.cities.get(id) : null;
        return city?.data == null || city.isRekt() ? null : city;
    }

    // 郡望："某城某氏"(西方"某城的某家族"、日本"某城某家"……各文明的叫法见 Term)
    public static string JunWang(SpecificClan clan)
    {
        if (clan == null) return "";
        // 宗族窗口手改过称呼的照改的(见 ClanRename)
        if (!string.IsNullOrWhiteSpace(clan.custom_name)) return clan.custom_name;
        string surname = !string.IsNullOrEmpty(clan.shi) ? clan.shi.TrimEnd('氏') : clan.name ?? "";
        City seat = Seat(clan);
        return string.Format(Term("gentry_junwang", clan), seat?.GetCityName() ?? "", surname);
    }

    // 各文明各有一套大家族(用户 2026-11-29 问答选"各文明各有一套")：华夏世家、西方名门、日本名家、阿拉伯望族、游牧贵种……
    // 规矩相同(门第、郡望、仕途、田产商号、兴衰)，叫法按郡望所在文化的制度系取：有"键_系"的用它(roma、japan、arabic、youmu、origins)，
    // 没有的用华夏的(不带后缀)。奥宋穿越政权自有一套，不立世家
    public static readonly HashSet<string> Lines = new() { "Huaxia", "Roma", "Japan", "Arabic", "Youmu", "Origins" };

    public static string LineOf(City city)
    {
        if (city == null) return "";
        try
        {
            return InstitutionSystem.GetCultureLine(CultureService.GetMainCulture(city, initialize: false)) ?? "";
        }
        catch
        {
            return "";
        }
    }

    public static string LineOf(SpecificClan clan) => LineOf(Seat(clan));

    public static string Term(string key, string line)
    {
        if (string.IsNullOrEmpty(line) || line == "Huaxia") return LM.Get(key);
        string variant = key + "_" + line.ToLowerInvariant();
        return LM.Has(variant) ? LM.Get(variant) : LM.Get(key);
    }

    public static string Term(string key, SpecificClan clan) => Term(key, LineOf(clan));

    public static string Term(string key, Empire empire) =>
        Term(key, empire?.CoreKingdom == null ? "" : InstitutionSystem.GetCultureLine(CultureService.GetInstitutionCulture(empire.CoreKingdom)) ?? "");

    // 本国任官只用男子(父系)或女子(母系)；现代、共和不分
    private static ActorSex? OfficeSex(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.GetRegime()?.type is EmpireCraft.Scripts.Regimes.RegimeType.Modern or EmpireCraft.Scripts.Regimes.RegimeType.Republic) return null;
        string culture = CultureService.GetRealmCulture(kingdom);
        if (string.IsNullOrEmpty(culture) || !EmpireCraft.Scripts.Data.OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out var setting) || setting?.traits == null)
            return null;
        if (setting.traits.Contains("patriarchy")) return ActorSex.Male;
        if (setting.traits.Contains("matriarchy")) return ActorSex.Female;
        return null;
    }

    // 郡望在这座城的世家与豪族(公司挑东家用，见 CompanySystem.PickOwner)
    public static List<SpecificClan> SeatedIn(City city)
    {
        if (city?.data == null) return new List<SpecificClan>();
        long id = city.data.id;
        return SpecificClanManager._specificClans.Where(clan => IsLanded(clan) && clan.Count > 0 && clan.gentry_seat_city_id == id).ToList();
    }

    // 郡望在本帝国的世家，门第从高到低
    public static List<SpecificClan> Of(Empire empire)
    {
        if (empire?.data == null) return new List<SpecificClan>();
        return SpecificClanManager._specificClans
            .Where(clan => clan != null && clan.gentry && clan.Count > 0 && EmpireOf(Seat(clan)) == empire)
            .OrderByDescending(clan => clan.gentry_pedigree).ToList();
    }

    // 只认帝国(中枢、选官、正统这些帝国朝廷的事用)；独立王国也算的见 RealmOf
    private static Empire EmpireOf(City city)
    {
        Kingdom kingdom = city?.kingdom;
        if (kingdom == null || kingdom.isRekt()) return null;
        return kingdom.IsEmpire() || kingdom.IsInEmpire() ? kingdom.GetEmpire() : null;
    }

    // 立得起大家族的文明(见 Lines)
    private static bool Eligible(City city) => city != null && Lines.Contains(LineOf(city));

    private static bool Huaxia(City city) => city != null && LineOf(city) == "Huaxia";

    #endregion

    #region 仕途

    // 官缺由世家子弟补上的机会
    public static float Monopoly(Kingdom kingdom)
    {
        // 选官之制照制度文化(旧制犹存的照旧制，见 LegacyInstitutionSystem)
        string culture = CultureService.GetInstitutionCulture(kingdom);
        if (!CultureService.IsValidCulture(culture)) return 0f;
        string line;
        try
        {
            line = InstitutionSystem.GetCultureLine(culture);
        }
        catch
        {
            return 0f;
        }
        // 别的文明：名门贵种世袭把持官位，近代(工业时代)以后不再优先
        if (line != "Huaxia")
            return !Lines.Contains(line) || TechnologySystem.GetEraTier(culture) >= ModernEra ? 0f
                : LineMonopoly.TryGetValue(line, out float share) ? share : HereditaryMonopoly;
        // 开了科举：世家仍靠恩荫(父祖为官，子孙补官)、家学占着一部分官位(用户 2026-11-29 "世家对朝堂影响不大"：
        // 以前科举一开就是 0，盛唐剧本里中枢一个世家子弟都没有)
        // 殿试糊名：弥封誊录，恩荫、家学占的那部分再打折(见 SongStatecraft)
        if (InstitutionSystem.IsEnacted(culture, ExamNode)) return ExamYinMonopoly * SongStatecraft.GentryMonopolyFactor(culture);
        if (InstitutionSystem.IsEnacted(culture, NineRankNode)) return NineRankMonopoly;
        return InstitutionSystem.IsEnacted(culture, RecommendationNode) ? RecommendationMonopoly : HereditaryMonopoly;
    }

    private static readonly Dictionary<long, (double at, List<long> clans)> Registry = new();

    // 郡望在这一朝的世家，门第从高到低：帝国同 Of(Empire)；独立王国是郡望在本国的
    private static List<SpecificClan> Of(CompanyRealm realm)
    {
        if (realm == null) return new List<SpecificClan>();
        if (realm.IsEmpire) return Of(realm.Empire);
        long key = realm.Key;
        return SpecificClanManager._specificClans
            .Where(clan => clan != null && clan.gentry && clan.Count > 0 && CompanyRealm.Of(Seat(clan))?.Key == key)
            .OrderByDescending(clan => clan.gentry_pedigree).ToList();
    }

    // 本帝国郡望在册的世家(门第从高到低，一年一更)
    // 补官的候选人家：本帝国门第最高的十二家世家，加上"官宦之家"——郡望在本帝国、门第 15 以上还没列为世家的，
    // 和族中有人正在中枢做官的(用户 2026-11-29 "直接加强"：以前只在列为世家的几家里挑，中枢三年一轮换、年年挑新人，
    // 没有哪家能连着几代做官，官爵、先世两项攒不起来，盛唐剧本几十年后境内只剩零到八家世家)。一年一更
    // 割据的独立王国也用世家(用户 2026-12-22 "门第生官"：以前只认帝国，乱世里各国的世家做不了官，几代无人出仕就除了名)
    private static List<SpecificClan> Registered(CompanyRealm realm)
    {
        double now = World.world.getCurWorldTime();
        if (!Registry.TryGetValue(realm.Key, out var cached) || now < cached.at || Date.getYearsSince(cached.at) >= 1)
        {
            var ids = Of(realm).Take(CandidateClans).Select(clan => clan.id).ToList();
            ids.AddRange(Rising(realm).Where(clan => !ids.Contains(clan.id)).Take(RisingClans).Select(clan => clan.id));
            cached = (now, ids);
            if (Registry.Count > 512) Registry.Clear();
            Registry[realm.Key] = cached;
        }
        return cached.clans.Select(SpecificClanManager.Get).Where(clan => clan != null && clan.Count > 0 &&
                                                                         (clan.gentry || clan.gentry_pedigree >= RisingFrom ||
                                                                          realm.IsEmpire && CourtHolder(realm.Empire, clan)))
            .ToList();
    }

    public const float RisingFrom = 15f;
    private const int RisingClans = 8;

    // 官宦之家：郡望在本帝国、门第 15 以上还没列为世家的，与族中有人正在中枢做官的，门第从高到低
    private static IEnumerable<SpecificClan> Rising(CompanyRealm realm)
    {
        Empire empire = realm.Empire;
        var court = empire == null ? new HashSet<long>() : new HashSet<long>(CourtSystem.CoreOfficeObjects(empire).Concat(CourtSystem.DivisionOfficeObjects(empire))
            .Select(office => office?.GetHolder().Identity?._specificClan?.id ?? -1L).Where(id => id >= 0));
        long key = realm.Key;
        return SpecificClanManager._specificClans.Where(clan => clan != null && !clan.gentry && clan.Count > 0 &&
                                                                (court.Contains(clan.id) ||
                                                                 clan.gentry_pedigree >= RisingFrom &&
                                                                 (empire != null ? EmpireOf(Seat(clan)) == empire : CompanyRealm.Of(Seat(clan))?.Key == key)))
            .OrderByDescending(clan => clan.gentry_pedigree);
    }

    private static bool CourtHolder(Empire empire, SpecificClan clan) =>
        CourtSystem.CoreOfficeObjects(empire).Concat(CourtSystem.DivisionOfficeObjects(empire))
            .Any(office => office != null && office.GetHolder().Identity?._specificClan == clan);

    // 官缺补人(OfficeSelector.Select)：按机会挑一位世家子弟，没挑上返回空。
    // throne：补的是君位。独立王国的君位照旧不从世家里挑(只放宽了官位)，帝国成员国照旧
    public static Actor Candidate(Kingdom kingdom, Func<Actor, bool> fit, bool throne = false)
    {
        CompanyRealm realm = CompanyRealm.Of(kingdom);
        float monopoly = Monopoly(kingdom);
        if (realm == null || monopoly <= 0f || throne && !realm.IsEmpire) return null;
        bool exam = Examined(kingdom);
        List<SpecificClan> clans = Draw(realm, Registered(realm), monopoly, exam);
        if (clans == null) return null;
        for (int attempt = 0; attempt < CandidateTries; attempt++)
        {
            SpecificClan clan = Weighted(realm, clans, exam);
            Actor member = Member(clan, kingdom, fit);
            if (member == null) continue;
            if (realm.IsEmpire) ShiftFavor(realm.Empire, FavorAppoint);
            return member;
        }
        return null;
    }

    // 这一回补不补世家、在哪几家里挑：常例按机会(选官之制 × 声势)；没挑上而本朝有前朝旧臣之家的，
    // 再按 RetainChance 在旧臣之家里挑(易代照用，见 Retained；开了科举减半)。不补返回空
    private static List<SpecificClan> Draw(CompanyRealm realm, List<SpecificClan> clans, float monopoly, bool exam)
    {
        if (clans.Count == 0) return null;
        if (UnityEngine.Random.value < Mathf.Min(MonopolyMax, monopoly * Sway(clans))) return clans;
        List<SpecificClan> old = clans.Where(clan => Retained(clan, realm)).ToList();
        return old.Count > 0 && UnityEngine.Random.value < GentryHouseRules.RetainChanceFor(exam) ? old : null;
    }

    // 这一国的选官之制开了科举(照制度文化，同 Monopoly)
    private static bool Examined(Kingdom kingdom)
    {
        string culture = CultureService.GetInstitutionCulture(kingdom);
        return CultureService.IsValidCulture(culture) && InstitutionSystem.IsEnacted(culture, ExamNode);
    }

    // 前朝旧臣之家：在别的一朝(另一个帝国、王国，或本帝国换皇族以前)出过仕、出过后妃或受过世爵，归本朝不满二十年。
    // 史上禅代、易姓，新朝多照用旧族(琅琊王氏历东晋、宋、齐、梁、陈代代居宰辅)
    public static bool Retained(SpecificClan clan, CompanyRealm realm)
    {
        if (clan?.bonds == null || realm == null) return false;
        double now = World.world.getCurWorldTime();
        Data.GentryBond bond = BondWith(clan, realm);
        // 在本朝待满二十年的不再算新附
        if (bond != null && bond.since >= 0d && now >= bond.since && !GentryHouseRules.Retaining(Date.getYearsSince(bond.since))) return false;
        foreach (Data.GentryBond other in clan.bonds)
        {
            if (other == bond || other.court.Count == 0 && other.consorts == 0 && string.IsNullOrEmpty(other.peerage)) continue;
            // 旧朝那一份还没收尾(国刚亡、年结还没走到)，或收尾不满二十年
            if (other.Active || other.until >= 0d && now >= other.until && GentryHouseRules.Retaining(Date.getYearsSince(other.until))) return true;
        }
        return false;
    }

    // 在中枢做过官的族人(各朝往来里记着的)：补官先用他们，新朝照用的是前朝那几位旧臣本人
    private static HashSet<long> Veterans(SpecificClan clan) =>
        clan.bonds == null ? new HashSet<long>() : new HashSet<long>(clan.bonds.SelectMany(bond => bond.court));

    private const float MonopolyMax = 0.95f, SwayBase = 0.6f, SwayPer = 1000f, SwayMax = 1.3f;

    // 在册世家的声势：势力合计每 1000 加一倍(0.6~1.3 倍)，世家又少又小的补官机会少
    private static float Sway(List<SpecificClan> clans) => Mathf.Clamp(SwayBase + Influence(clans) / SwayPer, SwayBase, SwayMax);

    // 按势力的平方挑一家(门第高、族众多的大族多中；官宦之家没列为世家、势力按门第算，至少 1，免得一家都挑不上)。
    // 门第生官：族中眼下无人在任的世家加重(起家)，前朝旧臣之家在新朝头二十年加重(照用)，见 GentryHouseRules.PickWeight
    private static SpecificClan Weighted(CompanyRealm realm, List<SpecificClan> clans, bool exam)
    {
        float Weight(SpecificClan clan) => GentryHouseRules.PickWeight(Influence(clan), clan.gentry && IdleYears(clan) > 0f, Retained(clan, realm), exam);
        float total = clans.Sum(Weight);
        float roll = UnityEngine.Random.value * total;
        foreach (SpecificClan clan in clans)
            if ((roll -= Weight(clan)) <= 0f) return clan;
        return clans[clans.Count - 1];
    }

    // 那家在本国的成年族人：实体优先，没有就把虚拟族人落成实体
    // 族中可补官的人：本国的优先，没有就从本帝国别的成员国挑一位入京为官(郡望多在各州郡，族人不在京畿；
    // 以前只认本国的，世家几乎补不进中枢)。实体人优先，没有就把虚拟族人落成实体。
    // 虚拟族人按族谱先筛(成年、不是妾、不在押、没被禁锢)，这就补官才落成，落成后照这个官位复核(fit)，
    // 不合格的当场并回人口、换下一位，合格的才入京(以前落成后先入京再复核，不合格的留在京城)
    private static Actor Member(SpecificClan clan, Kingdom kingdom, Func<Actor, bool> fit)
    {
        Empire empire = kingdom?.GetEmpire();
        bool InRealm(Kingdom other) => other != null && (other == kingdom || empire != null && other.GetEmpire() == empire);
        // 任官的性别规矩(父系只用男子、母系只用女子，见 OfficeSelector.IsPreferredOfficeCandidate)：以前随手挑一位落成实体，
        // 挑到女子就过不了，补官常常落空
        ActorSex? wanted = OfficeSex(kingdom);
        PersonalClanIdentity candidate = null, local = null;
        Actor distant = null;
        long empireId = empire?.data != null ? empire.data.id : -1L;
        HashSet<long> veterans = Veterans(clan);
        foreach (PersonalClanIdentity person in clan.LivingPeople.Where(person => wanted == null || person.sex == wanted)
                     .OrderByDescending(person => veterans.Contains(person.id)).ThenBy(_ => UnityEngine.Random.value))
        {
            if (!person.is_virtual)
            {
                Actor actor = person._actor;
                if (actor?.data == null || actor.isRekt() || !actor.isAlive() || !actor.isAdult() || !InRealm(actor.kingdom) ||
                    actor.IsOnOffice() || actor.IsRulerPerson() || actor.isCityLeader()) continue;
                if (actor.kingdom == kingdom)
                {
                    if (fit(actor)) return actor;
                }
                else if (distant == null) distant = actor;
                continue;
            }
            // 在任的纯数据官员(纯净地图)不挖来试落成：落成后官位跟走、没用上退回又得重来
            if (person.age < 18 || !KinRoster.Available(person) || person.is_concubine ||
                EmpireLaw.EmpireLawSystem.IsImprisoned(person) || OfficeBans.Banned(person, empireId, kingdom: false) ||
                PersonView.Of(person).InOffice) continue;
            Kingdom home = World.world.cities.get(person.virtual_city_id)?.kingdom;
            if (home == kingdom) local ??= person;
            else if (InRealm(home)) candidate ??= person;
        }
        Actor chosen = distant ?? KinRoster.RealizeFirst(new[] { local, candidate }.Where(person => person != null), fit, 2);
        if (chosen?.data == null || chosen.isRekt() || !chosen.isAlive()) return null;
        // 入京为官
        if (chosen.kingdom != kingdom)
        {
            chosen.joinKingdom(kingdom);
            if (kingdom.capital != null && chosen.city != kingdom.capital) chosen.joinCity(kingdom.capital);
        }
        return fit(chosen) ? chosen : null;
    }

    // 官缺补人(按人，2026-12-01 第 7 期：纯净地图下非君主、非城主的官员是纯数据，见 OfficeSelector.SelectPerson)：
    // 机会与挑哪一家同 Candidate；族人里地图上的照实体判，没有实体的按族谱判(fit 按人物视图)，不落成。
    // 选中别国的族人入京为官：没有实体的改记住在京城
    public static PersonView CandidatePerson(Kingdom kingdom, Func<PersonView, bool> fit, bool throne = false)
    {
        CompanyRealm realm = CompanyRealm.Of(kingdom);
        float monopoly = Monopoly(kingdom);
        if (realm == null || monopoly <= 0f || throne && !realm.IsEmpire) return default;
        bool exam = Examined(kingdom);
        List<SpecificClan> clans = Draw(realm, Registered(realm), monopoly, exam);
        if (clans == null) return default;
        for (int attempt = 0; attempt < CandidateTries; attempt++)
        {
            PersonView member = MemberPerson(Weighted(realm, clans, exam), kingdom, fit);
            if (!member.Exists) continue;
            if (realm.IsEmpire) ShiftFavor(realm.Empire, FavorAppoint);
            return member;
        }
        return default;
    }

    private static PersonView MemberPerson(SpecificClan clan, Kingdom kingdom, Func<PersonView, bool> fit)
    {
        Empire empire = kingdom?.GetEmpire();
        bool InRealm(Kingdom other) => other != null && (other == kingdom || empire != null && other.GetEmpire() == empire);
        ActorSex? wanted = OfficeSex(kingdom);
        PersonView distant = default;
        HashSet<long> veterans = Veterans(clan);
        foreach (PersonalClanIdentity identity in clan.LivingPeople.Where(person => wanted == null || person.sex == wanted)
                     .OrderByDescending(person => veterans.Contains(person.id)).ThenBy(_ => UnityEngine.Random.value))
        {
            if (identity.is_concubine) continue;
            PersonView person = PersonView.Of(identity);
            if (!person.Alive || person.InOffice || !person.Adult || person.IsKing || person.IsCityLeader) continue;
            Kingdom home = person.Kingdom;
            if (!InRealm(home)) continue;
            // 外地的族人先按官位门槛筛(门槛按官位所在的国判，不看人在哪)，合格的头一位留作后备
            if (home != kingdom)
            {
                if (!distant.Exists && fit(person)) distant = person;
                continue;
            }
            if (fit(person)) return person;
        }
        if (!distant.Exists) return default;
        // 入京为官
        if (distant.Body != null)
        {
            distant.Body.joinKingdom(kingdom);
            if (kingdom.capital != null && distant.Body.city != kingdom.capital) distant.Body.joinCity(kingdom.capital);
        }
        else if (kingdom.capital != null) distant.MoveTo(kingdom.capital);
        return distant;
    }

    #endregion

    #region 庄园部曲

    private static float ShelterShare(City city)
    {
        if (city?.data == null || !Sheltered.TryGetValue(city.data.id, out float share) || share <= 0f) return 0f;
        share = Mathf.Min(ShelterCap, share);
        string culture = CultureService.GetMainCulture(city, initialize: false);
        return CultureService.IsValidCulture(culture) && InstitutionSystem.IsEnacted(culture, EqualFieldNode) ? share * 0.5f : share;
    }

    // 荫户少收的税(乘在税率上，见 PopulationEconomySystem.PayTaxes)
    public static float TaxFactor(City city) => 1f - ShelterShare(city);

    // 荫户不服兵役(见 CorpsSystem)
    public static float ShelteredPeople(City city) => CityPopulationSystem.GetBackgroundTotal(city) * ShelterShare(city);

    // 每月：郡望之城告急，世家聚部曲守城
    private static void Monthly()
    {
        double now = World.world.getCurWorldTime();
        if (_lastMonth >= 0d && now >= _lastMonth && Date.getMonthsSince(_lastMonth) < 1) return;
        _lastMonth = now;
        if (!CorpsSystem.Enabled) return;
        // 同城几家合成一条消息
        var mustered = new Dictionary<City, List<(SpecificClan clan, int raised)>>();
        foreach (long id in GentryIds)
        {
            SpecificClan clan = SpecificClanManager.Get(id);
            City seat = Seat(clan);
            if (!IsLanded(clan) || seat?.kingdom == null || !Threatened(seat)) continue;
            if (clan.gentry_retainers_at >= 0d && now >= clan.gentry_retainers_at &&
                Date.getYearsSince(clan.gentry_retainers_at) < RetainerCooldownYears) continue;
            float before = CityPopulationSystem.GetBackgroundTotal(seat);
            float share = RetainerShare(clan, before);
            // 同城几家世家各聚各的部曲，加在本城义军上(用户 2026-12-11 转群友"一堆 0 部曲家族找存在"：以前第二家起只补足到
            // 头一家的规模，一个人也没加，照样记"聚部曲 0 人")；真没聚起人的不记、不算冷却
            if (CorpsSystem.RaiseMilitia(seat, 1, share, additive: true) <= 0) continue;
            int raised = Mathf.Max(0, Mathf.RoundToInt(before - CityPopulationSystem.GetBackgroundTotal(seat)));
            if (raised <= 0) continue;
            clan.gentry_retainers_at = now;
            if (!mustered.TryGetValue(seat, out var list)) mustered[seat] = list = new List<(SpecificClan clan, int raised)>();
            list.Add((clan, raised));
            if (raised >= MusterNoteMen && clan.clan_history?.Any(record => record.event_key == "gentry_cause_retainers" &&
                    Date.getYearsSince(record.timestamp) < MusterNoteYears) != true)
                NoteClan(clan, "gentry_cause_retainers", string.Format(LM.Get("gentry_retainers_history"), JunWang(clan), raised, seat.GetCityName(), Standing(clan)));
        }
        foreach (KeyValuePair<City, List<(SpecificClan clan, int raised)>> pair in mustered)
        {
            SpecificClan first = pair.Value.OrderByDescending(entry => entry.raised).First().clan;
            int total = pair.Value.Sum(entry => entry.raised);
            if (!NoteMuster(pair.Key, total)) continue;
            Record(pair.Key, pair.Value.Count == 1
                ? string.Format(LM.Get("gentry_retainers_history"), JunWang(first), total, pair.Key.GetCityName(), Standing(first))
                : string.Format(LM.Get("gentry_retainers_many_history"), JunWang(first), total, pair.Key.GetCityName(), Standing(first),
                    pair.Value.Count), force: true, clan: first);
        }
    }

    private static bool Threatened(City city)
    {
        if (FrontSystem.Battles.Values.Any(battle => battle.city_id == city.data.id)) return true;
        Dictionary<int, long> occupied = ScorchedEarthSystem.OccupiedZones(city);
        return occupied != null && occupied.Values.Any(owner => World.world.kingdoms.get(owner) is Kingdom enemy &&
                                                                 enemy.isEnemy(city.kingdom));
    }

    // 据城自守：族中名望最高的人(实体优先，没有把郡望之城的虚拟族人落成实体)据郡望之城自立
    private static bool Autonomy(SpecificClan clan, City seat, string key)
    {
        // 不许自立(见 SecessionGate)：立国前先动了城主，在这里先问
        if (SecessionGate.Forbids()) return false;
        if (seat?.kingdom == null || seat.kingdom.capital == seat) return false;
        Kingdom former = seat.kingdom;
        CompanyRealm lost = CompanyRealm.Of(seat);
        List<PersonalClanIdentity> living = clan.LivingPeople;
        Actor head = living.Where(person => !person.is_virtual).Select(person => person._actor)
            .Where(actor => actor?.data != null && !actor.isRekt() && actor.isAlive() && actor.isAdult() && actor.city == seat &&
                            !actor.IsRulerPerson())
            .OrderByDescending(actor => actor.renown).FirstOrDefault();
        // 地图上没有就由郡望之城的虚拟族人出面(这就起事)：纯数据君主的世界里按人立国不落成；
        // 别的照旧落成，复核不过、自立不成的当场并回人口(见 KingdomFounding.Found)
        PersonView chief = head != null ? PersonView.Of(head) : default;
        if (!chief.Exists)
        {
            PersonalClanIdentity kinsman = living.FirstOrDefault(person => KinRoster.Available(person) && person.age >= 18 &&
                                                                           person.virtual_city_id == seat.data.id &&
                                                                           !KingdomRulers.IsRuler(PersonView.Of(person)));
            if (kinsman != null) chief = PersonView.Of(kinsman);
        }
        if (!chief.Exists || KingdomRulers.IsRuler(chief)) return false;
        // 族长是别城的城主(纯净地图下纯数据城主也认，见 CityLeaders)：先卸那边
        City led = CityLeaders.CityOf(chief);
        if (led != null && led != seat) led.removeLeader();
        Kingdom own = KingdomFounding.Found(seat, chief,
            fit: actor => actor.isAlive() && actor.isAdult() && !actor.IsRulerPerson());
        if (own == null) return false;
        // 这时城已不属原朝：史书、提示都归原朝
        string text = string.Format(LM.Get(key), JunWang(clan), seat.GetCityName(), former.GetKingdomName());
        Mark(clan, lost, "autonomy");
        NoteClan(clan, "gentry_cause_autonomy", text);
        LogService.LogInfo("[EmpireCraft][世家] " + text);
        Herald(clan, lost?.Core ?? former, text);
        return true;
    }

    // 乱世里的强宗：每年(Assess)。筑了坞堡的丙等也算强宗、机会加倍；离心的机会再加倍，亲附的减半
    private static void TryAutonomy(SpecificClan clan, City seat)
    {
        bool fortress = HasFortress(seat);
        if (Grade(clan.gentry_pedigree) > (fortress ? 3 : 2) || seat?.kingdom == null || seat.kingdom.capital == seat ||
            !seat.kingdom.hasEnemies())
            return;
        Empire realm = EmpireOf(seat);
        bool weak = realm == null ? !seat.kingdom.HasRulerPerson()
            : realm.Mandate <= AutonomyMandate || !realm.HasEmperorPerson();
        float chance = AutonomyChance * (fortress ? 2f : 1f) * GentryBondRules.RevoltFactor(Stance(clan, RealmOf(clan)));
        if (!weak || UnityEngine.Random.value >= chance) return;
        Autonomy(clan, seat, "gentry_autonomy_history");
    }

    // 天下裂土(InterregnumSystem.TryFracture)：郡望在京畿的甲等世家各有一半机会据城自守
    public static void OnFracture(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core == null) return;
        int count = 0;
        foreach (SpecificClan clan in Of(empire).Where(clan => Grade(clan.gentry_pedigree) == 1).ToList())
        {
            if (count >= FractureAutonomyMax) break;
            City seat = Seat(clan);
            if (seat?.kingdom != core || UnityEngine.Random.value >= FractureAutonomyChance) continue;
            if (Autonomy(clan, seat, "gentry_fracture_autonomy_history")) count++;
        }
    }

    #endregion

    #region 兴衰与站队

    private const int RegisterYears = 30, CurbYears = 20, CurbClans = 3, CurbMoneyPerClan = 150, SidesMandatePer = 60,
        SidesMandateMax = 15, UsurperGentryMandate = 5, UsurperDisdainPer = 2, UsurperDisdainMax = 8;

    // 两朝并立、天下裂土：世家依附郡望所在的那一朝(势力合计每 60 得法统 1，至多 15)
    public static void ChooseSides(IEnumerable<Empire> realms)
    {
        foreach (Empire realm in realms.Where(realm => realm?.data != null && !realm.isRekt()).Distinct().ToList())
        {
            List<SpecificClan> clans = Of(realm);
            if (clans.Count == 0) continue;
            foreach (SpecificClan clan in clans) clan.gentry_patron_empire_id = realm.data.id;
            int bonus = Mathf.Min(SidesMandateMax, Mathf.RoundToInt(Influence(clans) / SidesMandatePer));
            if (bonus > 0) realm.AddMandate(bonus);
            string names = string.Join(LM.Get("list_separator"), clans.Take(2).Select(JunWang));
            string content = string.Format(Term("gentry_sides_history", realm), names, clans.Count, realm.GetEmpireFullName());
            LogService.LogInfo("[EmpireCraft][世家] " + content);
            realm.RecordHistory(directContent: content);
        }
    }

    // 篡位(Empire.NewEmperor)：出自世家的诸世家多附之，起于寒门的诸世家耻之
    public static void OnUsurpation(Empire empire, Actor usurper)
    {
        if (empire?.data == null || usurper?.data == null) return;
        SpecificClan clan = usurper.GetSpecificClan();
        string content;
        if (clan != null && clan.gentry)
        {
            empire.AddMandate(UsurperGentryMandate);
            ShiftFavor(empire, FavorGentryUsurper);
            content = string.Format(Term("gentry_usurper_history", empire), JunWang(clan), usurper.getName());
        }
        else
        {
            int proud = Of(empire).Count(other => Grade(other.gentry_pedigree) <= 2);
            if (proud == 0) return;
            empire.AddMandate(-Mathf.Min(UsurperDisdainMax, proud * UsurperDisdainPer));
            ShiftFavor(empire, FavorUpstart);
            content = string.Format(Term("gentry_upstart_history", empire), usurper.getName());
        }
        LogService.LogInfo("[EmpireCraft][世家] " + content);
        empire.RecordHistory(directContent: content, actorId: usurper.id);
    }

    private static bool Due(double at, int years) =>
        at < 0d || World.world.getCurWorldTime() < at || Date.getYearsSince(at) >= years;

    // 族人在任(在任官员、城主)：地图上的照实体(同以前)；纯净地图下官员(7.1)、城主(7.4)多是没有实体的纯数据人，按人物视图认
    // (纯数据城主任着城官职，在任里就有他，见 CityLeaders)。以前只认实体，纯净地图下修谱、改革阻力里出仕的族人一个也不算
    private static bool Serving(PersonalClanIdentity person)
    {
        if (person == null) return false;
        if (!person.is_virtual)
            return person._actor?.data != null && !person._actor.isRekt() &&
                   (person._actor.IsOnOffice() || person._actor.isCityLeader());
        PersonView view = PersonView.Of(person);
        return view.Virtual && view.InOffice;
    }

    // 纯数据的在任官员、城主在哪(门第里"京城的算一人、外地的半人")：城官职看那座城，别的官职看所属国的都城(中枢官是朝廷的都城)
    private static City Post(PersonView person)
    {
        Regimes.OfficeObject office = person.Virtual ? person.CurrentOffice : null;
        if (office == null) return null;
        if (office.meta_object is City city) return city.data != null && !city.isRekt() ? city : null;
        return Regimes.FactionPeople.KingdomOf(person)?.capital;
    }

    public static bool CanReviseRegister(Empire empire) =>
        empire?.data != null && Due(empire.data.gentry_register_at, RegisterYears) && Of(empire).Count >= 3;

    // 修氏族志：族中有人在朝的世家门第上升(每人 5，至多 15)，没人出仕的降 15；返回升、降的家数
    public static (int raised, int lowered) ReviseRegister(Empire empire)
    {
        if (empire?.data == null) return (0, 0);
        empire.data.gentry_register_at = World.world.getCurWorldTime();
        int raised = 0, lowered = 0;
        foreach (SpecificClan clan in Of(empire))
        {
            int office = clan.LivingPeople.Count(Serving);
            if (office > 0)
            {
                clan.gentry_pedigree = Mathf.Min(100f, clan.gentry_pedigree + 5f * Mathf.Min(3, office));
                Mark(clan, empire, "register_up");
                raised++;
            }
            else
            {
                clan.gentry_pedigree = Mathf.Max(0f, clan.gentry_pedigree - 15f);
                Mark(clan, empire, "register_down");
                lowered++;
            }
        }
        empire.AddMandate(3);
        ShiftFavor(empire, raised * 2f - lowered * 3f);
        empire.RecordHistory(directContent: string.Format(LM.Get("gentry_register_history"), empire.GetEmpireFullName(), raised, lowered));
        return (raised, lowered);
    }

    public static bool CanCurbMagnates(Empire empire) =>
        empire?.data != null && Due(empire.data.gentry_curbed_at, CurbYears) &&
        Of(empire).Any(clan => Grade(clan.gentry_pedigree) <= 2);

    // 抑豪强：门第最高三家的田产减半(空出的田归民田)、家财入国库(每家 150，族众每人再 0.5)、门第 -10、族众折三成；
    // 返回家数、入库钱数
    public static (int clans, int money) CurbMagnates(Empire empire)
    {
        if (empire?.data == null || empire.CoreKingdom == null) return (0, 0);
        empire.data.gentry_curbed_at = World.world.getCurWorldTime();
        List<SpecificClan> targets = Of(empire).Take(CurbClans).ToList();
        int money = targets.Sum(clan => SeizeEstate(clan, CompanyRealm.Of(empire)));
        if (money > 0) empire.CoreKingdom.AddMoney(money, TreasuryCategory.RecoveredFunds);
        ShiftFavor(empire, FavorCurb);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Noble, 6f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Landlord, 6f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, -4f);
        if (targets.Count > 0)
            empire.RecordHistory(directContent: string.Format(LM.Get("gentry_curb_history"), empire.GetEmpireFullName(),
                string.Join(LM.Get("list_separator"), targets.Select(JunWang))));
        return (targets.Count, money);
    }

    // 与这一朝的皇家沾亲：本就是皇族，本朝出过后妃，或赐过国姓(入主的朝廷抄家时下不去手，见 SteppeContest.Plunder)
    public static bool KinTied(SpecificClan clan, Empire empire)
    {
        CompanyRealm realm = CompanyRealm.Of(empire);
        return IsRoyal(clan, realm) || BondWith(clan, realm) is { } bond && (bond.consorts > 0 || bond.marks.Any(mark => mark.key is "consort" or "surnamed"));
    }

    // 历代优礼的先师之后：当着衍圣公的，和同奉那一位先师的别支(南北两宗只有一支受封)。别家学派的先师之后没有世爵，不算
    public static bool OfSage(SpecificClan clan) => clan != null && (IsSageHouse(clan) || !string.IsNullOrEmpty(clan.sage_founder) &&
        SpecificClanManager._specificClans.Any(other => other != null && other.sage_founder == clan.sage_founder && IsSageHouse(other)));

    // 这一朝抄过这家几回
    public static int Seizures(SpecificClan clan, Empire empire) => BondWith(clan, CompanyRealm.Of(empire))?.seizures ?? 0;

    // 入主的朝廷抄没一家：恩怨、门第同抑豪强，朝廷与世家的关系、各阶级的怨只按一家算；返回抄出的钱
    public static int SeizeHouse(SpecificClan clan, Empire empire)
    {
        int money = SeizeEstate(clan, CompanyRealm.Of(empire));
        ShiftFavor(empire, FavorCurb / CurbClans);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Noble, 2f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Landlord, 2f);
        ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, -1.5f);
        return money;
    }

    // 抄没一家：田产减半、族众折三成、积蓄抄一半、承办的官办厂收回，门第 -10(牵连依附的派系，见 Jolt)；返回该入国库的钱
    private static int SeizeEstate(SpecificClan clan, CompanyRealm realm)
    {
        string key = $"s:{clan.id}";
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            Dictionary<string, float> shares = city.GetOrCreate().household_land_shares;
            if (shares != null && shares.TryGetValue(key, out float share) && share > 0f) shares[key] = share * 0.5f;
        }
        int money = CurbMoneyPerClan + Mathf.RoundToInt(clan.gentry_kin * KinCurbMoney);
        clan.gentry_kin *= 1f - KinCurbLoss;
        int seizedPurse = Mathf.FloorToInt(Mathf.Max(0f, clan.gentry_purse) * 0.5f);
        clan.gentry_purse -= seizedPurse;
        CompanySystem.RevokeContracts(clan.id);
        if (Mark(clan, realm, "seized") is { } bond) bond.seizures++;
        Jolt(clan, "gentry_cause_curbed", -10f, realm.ShortName);
        return money + seizedPurse;
    }

    #endregion

    #region 每年分批结算

    // 每帧(CityPopulationSystem 里跟着虚拟族谱一起推进)：一年一轮
    public static void Tick()
    {
        if (World.world == null) return;
        Monthly();
        // 谱牒(修谱、复姓、攀附)跟着世家年结分帧做(见 LineageBook)
        LineageBook.Tick();
        if (Queue.Active)
        {
            if (Queue.Tick()) FinishPass();
            return;
        }
        double now = World.world.getCurWorldTime();
        if (_lastPass >= 0d && now >= _lastPass && Date.getYearsSince(_lastPass) < 1) return;
        if (SpecificClanManager._specificClans.Count == 0) return;
        _lastPass = now;
        GentryIds.Clear();
        GentryIds.AddRange(SpecificClanManager._specificClans.Where(IsLanded).Select(clan => clan.id));
        BuildLand();
        BuildRuling();
        SeedScenario();
        Recorded.Clear();
        Facts.Clear();
        BuildFortresses();
        YearlyCourt();
        // 天下最富的几家跨国联姻(见 GentrySystem.Commerce)
        Intermarry();
        // 已绝嗣的世家也要评：本宗凋尽由支脉承嗣或除名(以前只排没绝的宗族，绝了的世家一直挂在名录上，
        // 玩家 10-30 反馈"经常 0 族人挂空在榜上")
        Queue.Start(SpecificClanManager._specificClans.Where(clan => clan != null && (clan.extinct_since < 0d || IsLanded(clan)))
            .Select(clan => clan.id).ToList());
        if (Queue.Tick()) FinishPass();
    }

    // 各族门第都评完：合起同源各支定世家(见 GentrySystem.Grades)，再办宗子承袭与世爵(见 GentrySystem.House、GentrySystem.Peerage)
    private static void FinishPass()
    {
        RankHouses();
        _noblesQuiet = false;
        TendHouses();
        // 新朝照用了哪几家旧族(见 GentrySystem.Bonds)
        RecordRetained();
        // 衍圣公：确认、易代照封、改尊别家降爵(见 GentrySystem.Sage)
        TendSages();
        // 修谱、复姓、攀附、开国假托(见 LineageBook)
        LineageBook.Yearly();
    }

    // 各宗族的私田：合计占地(按城的分数加总)、占地最多的城
    private static void BuildLand()
    {
        Land.Clear();
        Sheltered.Clear();
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            Dictionary<string, float> shares = city.GetOrCreate().household_land_shares;
            if (shares == null) continue;
            foreach (KeyValuePair<string, float> pair in shares)
            {
                if (pair.Value <= 0f || !pair.Key.StartsWith("s:", StringComparison.Ordinal) ||
                    !long.TryParse(pair.Key.Substring(2), out long clanId)) continue;
                // 荫户：世家在这座城的田产(份额是百分数)
                SpecificClan owner = SpecificClanManager.Get(clanId);
                if (IsLanded(owner))
                {
                    Sheltered.TryGetValue(city.data.id, out float sheltered);
                    Sheltered[city.data.id] = sheltered + pair.Value / 100f * ShelterPerShare * owner.gentry_pedigree / 100f;
                }
                Land.TryGetValue(clanId, out var held);
                float best = held.city > 0 && World.world.cities.get(held.city) is City bestCity &&
                             bestCity.GetOrCreate().household_land_shares.TryGetValue(pair.Key, out float bestShare)
                    ? bestShare : 0f;
                Land[clanId] = (held.share + pair.Value, pair.Value > best ? city.data.id : held.city);
            }
        }
        // 郡望之城再按族众荫庇佃客：比田产算出来的多就补上差额(见 GentrySystem.Kin 的 ShelterOf)
        foreach (long id in GentryIds)
        {
            SpecificClan clan = SpecificClanManager.Get(id);
            City seat = IsLanded(clan) && clan.gentry_kin > 0f ? Seat(clan) : null;
            if (seat == null) continue;
            float people = CityPopulationSystem.GetBackgroundTotal(seat);
            float extra = ShelterOf(clan, seat, people) - SeatLand(clan, seat) / 100f * ShelterPerShare * clan.gentry_pedigree / 100f;
            if (extra <= 0f) continue;
            Sheltered.TryGetValue(seat.data.id, out float sheltered);
            Sheltered[seat.data.id] = sheltered + extra;
        }
    }

    // 在位皇帝的宗室(连同分出去的各支)：是皇族，不算世家
    private static void BuildRuling()
    {
        Ruling.Clear();
        if (ModClass.EMPIRE_MANAGER == null) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            if (empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.EmpireSpecificClan == null) continue;
            foreach (SpecificClan clan in SpecificClanManager.LineageClans(empire.EmpireSpecificClan)) Ruling.Add(clan);
        }
    }

    private static void Assess(long id)
    {
        SpecificClan clan = SpecificClanManager.Get(id);
        if (clan == null) return;
        List<PersonalClanIdentity> living = clan.LivingPeople;
        City seat = living.Count == 0 ? null : FindSeat(clan, living);
        if (living.Count == 0 || Ruling.Contains(clan) || !Eligible(seat))
        {
            if (IsLanded(clan) && living.Count == 0)
            {
                // 族众还在：族中远支记一人入谱为宗子(见 GentrySystem.Kin)
                if (Revive(clan)) return;
                // 旧档里早已绝嗣、一直没除名的：悄悄除名，不再补记史书
                if (clan.extinct_since >= 0d && World.world.getCurWorldTime() >= clan.extinct_since &&
                    Date.getYearsSince(clan.extinct_since) >= 2) clan.gentry = clan.gentry_local = false;
                // 本宗凋尽：最大的一支承嗣，门第、郡望归之(见 GentrySystem.Lineage)
                else if (!BranchSucceeds(clan)) Decline(clan, extinct: true);
            }
            else clan.gentry = clan.gentry_local = false;
            UpdateKin(clan, null, living.Count);
            return;
        }
        // 无男丁可承：从支脉或族中过继一人(见 GentrySystem.Lineage)
        if (IsLanded(clan)) TryAdopt(clan, living);
        clan.gentry_seat_city_id = seat.data.id;
        Observe(clan, living);
        float target = Target(clan, living, seat, out float[] parts);
        // 西方贵族：声望看爵位，别的只加一点(见 GentrySystem.Nobility)
        bool nobility = IsNobility(clan);
        if (nobility)
        {
            TendNobility(clan, target);
            target = NobilityRules.Target(clan.noble_title, target);
        }
        if (!clan.gentry_assessed)
        {
            // 头一次直接到位、不记史
            clan.gentry_assessed = true;
            clan.gentry_pedigree = target;
            clan.gentry_parts = parts.ToList();
            clan.gentry_local = target >= EnterAt;
            clan.gentry_revision = HouseRevision;
            NoteTrend(clan);
            UpdateKin(clan, seat, living.Count);
            return;
        }
        // 分项哪一样涨落最多，记成兴衰缘由(见 GentrySystem.Commerce)
        NoteCause(clan, parts);
        float pedigree = clan.gentry_pedigree;
        // 九品中正：门第固化，跌得慢一半
        float fall = FallRate * (InstitutionSystem.IsEnacted(CultureService.GetMainCulture(seat, initialize: false), NineRankNode) ? 0.5f : 1f);
        // 门第固化：列为世家越久跌得越慢(见 GentryHouseRules.FallFactor)
        if (clan.gentry) fall *= GentryHouseRules.FallFactor(GreatYears(clan));
        pedigree += (target - pedigree) * (target > pedigree ? RiseRate : fall);
        if (nobility) pedigree = Mathf.Max(pedigree, NobilityRules.Floor(clan.noble_title));
        // 衍圣公：天下第一家，门第有底(见 GentrySystem.Sage)
        if (IsSageHouse(clan)) pedigree = Mathf.Max(pedigree, GentryHouseRules.SageFloor);
        clan.gentry_pedigree = Mathf.Clamp(pedigree, 0f, 100f);
        NoteTrend(clan);
        if (!IsLanded(clan) && clan.gentry_pedigree >= EnterAt)
        {
            // 先是一方豪族；够不够世家等各族评完再合起同源各支来定(见 RankHouses)
            clan.gentry_local = true;
            clan.gentry_revision = HouseRevision;
            NoteClan(clan, "clan_history_gentry_rise", string.Format(Term("gentry_local_rise", clan), JunWang(clan)));
        }
        else if (IsLanded(clan) && clan.gentry_pedigree < LeaveAt) Decline(clan, extinct: false);
        else if (clan.gentry && !nobility) NoteGrade(clan);
        // 族众长落、兼并郡望的田(见 GentrySystem.Kin)
        UpdateKin(clan, seat, living.Count);
        TendBond(clan, seat);
        if (IsLanded(clan))
        {
            Annex(clan, seat);
            // 庄园收租、开作坊商号、置田(见 GentrySystem.Commerce)
            Estate(clan, seat);
            TryRelief(clan, seat);
            TryAutonomy(clan, seat);
        }
    }

    private static void Decline(SpecificClan clan, bool extinct)
    {
        string name = JunWang(clan);
        if (!clan.gentry)
        {
            // 豪族没落只记家史，不上国史
            clan.gentry_local = false;
            NoteClan(clan, "clan_history_gentry_decline", string.Format(Term(extinct ? "gentry_local_extinct" : "gentry_local_decline", clan), name));
            return;
        }
        // 衰落牵连所依附的派系(见 GentrySystem.Politics)
        if (!extinct) Implicate(clan);
        City seat = Seat(clan);
        clan.gentry = false;
        string text = string.Format(Term(extinct ? "gentry_extinct_history" : "gentry_decline_history", clan), name);
        Record(seat, text);
        NoteClan(clan, "clan_history_gentry_decline", text);
    }

    private const int TrendYears = 80;
    // 门第走势只给世家与够得着世家的(门第 20 以上)记，跌到 20 以下再记一笔就停，免得每个寒门都存八十年
    public const float TrendFloor = 20f;
    private const float GradeMargin = 2f;

    // 门第换了等(离分界 2 分以上才算，回落、被括户抑豪强压下去的也在这里记)
    private static void NoteGrade(SpecificClan clan)
    {
        float pedigree = clan.gentry_pedigree;
        int grade = Grade(pedigree);
        if (Grade(pedigree + GradeMargin) != grade || Grade(pedigree - GradeMargin) != grade) return;
        int noted = clan.gentry_noted_grade;
        clan.gentry_noted_grade = grade;
        if (noted <= 0 || noted == grade) return;
        NoteClan(clan, "clan_history_gentry_grade", string.Format(LM.Get(grade < noted ? "clan_history_grade_up" : "clan_history_grade_down"),
            JunWang(clan), GradeName(clan)));
    }

    // 门第走势记一笔：同一年只留一笔(读档重算、补算时覆盖)
    private static void NoteTrend(SpecificClan clan)
    {
        int year = Date.getCurrentYear();
        int value = Mathf.RoundToInt(clan.gentry_pedigree);
        int last = (clan.pedigree_years?.Count ?? 0) - 1;
        bool recording = last >= 0 && clan.pedigree_years[last] >= year - 1;
        if (!clan.gentry && clan.gentry_pedigree < TrendFloor && !recording) return;
        clan.pedigree_years ??= new List<int>();
        clan.pedigree_values ??= new List<int>();
        if (clan.pedigree_values.Count != clan.pedigree_years.Count)
        {
            clan.pedigree_years.Clear();
            clan.pedigree_values.Clear();
            last = -1;
        }
        if (last >= 0 && clan.pedigree_years[last] == year)
        {
            clan.pedigree_values[last] = value;
            return;
        }
        clan.pedigree_years.Add(year);
        clan.pedigree_values.Add(value);
        while (clan.pedigree_years.Count > TrendYears)
        {
            clan.pedigree_years.RemoveAt(0);
            clan.pedigree_values.RemoveAt(0);
        }
    }

    // 郡望：南渡寄居的城(见 GentrySystem.Commerce)；田产最多的城；没有田产按祖籍；再没有按族人最多的城
    private static City FindSeat(SpecificClan clan, List<PersonalClanIdentity> living)
    {
        if (Exile(clan) is { } refuge) return refuge;
        if (Land.TryGetValue(clan.id, out var held) && World.world.cities.get(held.city) is City landed && landed.data != null &&
            !landed.isRekt()) return landed;
        City ancestral = clan.ancestral_city_id > 0 ? World.world.cities.get(clan.ancestral_city_id) : null;
        if (ancestral?.data != null && !ancestral.isRekt()) return ancestral;
        long cityId = living.Select(person => PersonView.Of(person).City?.data?.id ?? -1L)
            .Where(cityIdOf => cityIdOf > 0).GroupBy(cityIdOf => cityIdOf).OrderByDescending(group => group.Count())
            .Select(group => group.Key).FirstOrDefault();
        City common = cityId > 0 ? World.world.cities.get(cityId) : null;
        return common?.data != null && !common.isRekt() ? common : null;
    }

    // 门第目标与分项(官爵、先世、田产、名望、族大、年深、联姻、家资，顺序见 Part*)
    private static float Target(SpecificClan clan, List<PersonalClanIdentity> living, City seat, out float[] parts)
    {
        parts = new float[Parts];
        float office = 0f, marriage = 0f;
        var renown = new List<int>();
        foreach (PersonalClanIdentity person in living)
        {
            Actor actor = person.is_virtual ? null : person._actor;
            if (actor?.data != null && !actor.isRekt() && actor.isAlive())
            {
                if (actor.IsRulerPerson()) office += 12f;
                else if (actor.IsOnOffice()) office += 6f;
                else if (actor.isCityLeader()) office += 4f;
                if (actor.HasHonoraryPeerage()) office += 6f;
                office += 5f * (actor.GetOwnedTitle()?.Count ?? 0);
                renown.Add(actor.renown);
            }
            else
            {
                // 纯数据的君主(见 KingdomRulers)同实体的君主；纯数据的在任官员、城主(纯净地图)同实体的在任官；谱上只记着官名的(多是退职的)照旧
                if (KingdomRulers.Active && PersonView.Of(person).IsKing) office += 12f;
                else if (Serving(person)) office += 6f;
                else if (!string.IsNullOrEmpty(person.officeName)) office += 3f;
                office += 5f * (person.ownedTitleNames?.Count ?? 0);
            }
            if (!string.IsNullOrEmpty(person.prince_title)) office += 6f;
            SpecificClan spouse = person.lover.identity > 0 ? SpecificClanManager.getPerson(person.lover.identity)?._specificClan : null;
            if (spouse != null && spouse != clan && (spouse.gentry || Ruling.Contains(spouse))) marriage += 2f;
        }
        // 世爵(见 GentrySystem.Peerage)：王 14、公 12 ~ 伯 2
        if (HoldsPeerage(clan)) office += 2f * (GentryHouseRules.StepLow + (clan.house.peerage.king ? 2 : 1) - clan.house.peerage.step);
        parts[PartOffice] = Mathf.Min(GentryHouseRules.OfficeCap, office);
        // 几代无人出仕：先世官爵、族大两项逐年减(见 GentrySystem.Grades)
        float fade = GentryHouseRules.Fade(IdleYears(clan));
        // 修谱攀附同姓名门的，先世官爵加一截(见 LineageBook.AttachBonus)
        parts[PartAncestry] = Mathf.Min(GentryHouseRules.AncestryCap, Ancestry(clan, living) * fade + LineageBook.AttachBonus(clan));
        // 田产、族大开方算：一族多是几个人、一两份地(玩家 10-30 存档：在世宗族九成五不到五人)，照人头、份数算到不了顶
        if (Land.TryGetValue(clan.id, out var held)) parts[PartLand] = Mathf.Min(15f, 5f * Mathf.Sqrt(held.share));
        parts[PartRenown] = Mathf.Min(10f, renown.OrderByDescending(value => value).Take(3).Sum() / 30f);
        // 族大：谱上在世的(小族)与族众(大族，百人 10、千人 15)取大
        parts[PartSize] = Mathf.Min(SizeCap, Mathf.Max(Mathf.Min(10f, 2f * Mathf.Sqrt(living.Count)),
            5f * Mathf.Log10(Mathf.Max(1f, clan.gentry_kin)))) * fade;
        // 年深：开局就有的宗族(剧本里的官员、开局的部落首领)立族时间是 0，以前不算，存档里最老的几家世家吃了亏。
        // 同源各支按始祖立族算(分出去的支脉也是旧族)，按对数长、千年到顶(见 GentryHouseRules.AgePoints)
        parts[PartAge] = GentryHouseRules.AgePoints(Mathf.Max(YearsOf(clan), YearsOf(clan.SurnameRoot())));
        parts[PartMarriage] = Mathf.Min(8f, marriage);
        // 家资：本族名下商号、公司的身价(见 GentrySystem.Commerce)；近代以后田产折半、家资加重(地主世家没落，有实业的转财阀)
        bool modern = Modern(seat);
        parts[PartWealth] = GentryRules.WealthPoints(Wealth(clan), modern);
        if (modern) parts[PartLand] *= 0.5f;
        return Mathf.Clamp(parts.Sum(), 0f, 100f);
    }

    private const float AncestorOffice = 5f, AncestorTitle = 3f, AncestorFade = 0.7f, AncestryCap = GentryHouseRules.AncestryCap, SizeCap = 15f;

    // 先世官爵(累世公卿)：过世的族人做过官、有爵位(每人 5)、头衔(每个 3)、封过王(5)，离在世族人最晚一代每远一代打七折，
    // 至多 AncestryCap。只是本人做官的寒门没有这一项；几代人接连做官，才够得上世家(玩家 10-30 反馈"世家根本起不来")
    private static float Ancestry(SpecificClan clan, List<PersonalClanIdentity> living)
    {
        int latest = living.Max(person => person.generation);
        float score = 0f;
        foreach (PersonalClanIdentity person in clan.SnapshotPeople())
        {
            if (person == null || person.is_alive) continue;
            // 爵位快照无爵的也写着"文化_peerages_6"，不能按有没有字判
            bool titled = !string.IsNullOrEmpty(person.officeName) ||
                          EmpireLaw.EmpireLawSystem.SnapshotPeerage(person.PeeragesLevel) != Enums.PeeragesLevel.peerages_6;
            float points = (titled ? AncestorOffice : 0f) +
                           AncestorTitle * (person.ownedTitleNames?.Count ?? 0) +
                           (string.IsNullOrEmpty(person.prince_title) ? 0f : AncestorOffice);
            if (points <= 0f) continue;
            score += points * Mathf.Pow(AncestorFade, Mathf.Max(0, latest - person.generation - 1));
            if (score >= AncestryCap) return AncestryCap;
        }
        return score;
    }

    private static void Record(City seat, string content, bool force = false, SpecificClan clan = null)
    {
        LogService.LogInfo("[EmpireCraft][世家] " + content);
        Empire empire = EmpireOf(seat);
        if (empire == null)
        {
            // 独立王国没有史书，要紧的照样上世界日志(上不上屏看是不是大国)
            if (force) Herald(clan, seat?.kingdom, content);
            return;
        }
        Recorded.TryGetValue(empire.data.id, out int count);
        if (!force && count >= MaxRecordsPerEmpire) return;
        Recorded[empire.data.id] = count + 1;
        empire.RecordHistory(directContent: content);
        if (force) Herald(clan, seat?.kingdom, content);
    }

    #endregion
}
