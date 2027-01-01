using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 种姓(用户 2026-12-31 选定；2027-01-01 定"种姓绑定文明，不要一国一个种姓")：文化带 caste 特性的文明共用一本种姓册
// (按天下标识，见 CasteWorld)，各邦王族只是其中某个种姓的一家，同一个种姓可以有许多邦。
//   · 四等：祭司、武士、农商、仆役；本地宗族生来属哪一等是定的，母家低的子女降一等；
//   · 外族在这个文明里当政四十五年(前后几次入主累计)，全族编成一个新种姓：受婆罗门认可的算武士，奉外教的在四等之外自成一群，
//     失势留下的归农商、仆役；同族再来并入旧的，不另添(见 CasteSystem.Newcomers)；
//   · 邦国：王族的等第与婆罗门认不认，定一邦的正统、安定；低等王族受认可久了改称上一等；大国压不住就散成诸邦(见 CasteSystem.Realms)；
//   · 城：官职将领先尽上等，改行难、研究慢；仆役怨气重了兴起反种姓的教团，改宗、起事(见 CasteSystem.Cities)；
//   · 近代立法废除，几十年淡尽；
//   · 东南亚印度化诸国(用户 2027-01-01 定"东南亚分开")：同在这本册子里，婆罗门认不认照算，但种姓松，不算本土的城，
//     合国上限、散成诸邦、留其社稷、外族窥伺都不管它(见 Outer、HeartOf)。
// 统一要雄主(UnificationSystem.BlockOf)、外族来攻守军打折(NativeDefenseSystem.CombatFactor)。
// 数值在 CasteRules.json。每年一次，跟着宗室年结分帧做，只在主线程
public static partial class CasteSystem
{
    public const string Trait = "caste", Feature = "caste_order", AbolishedFeature = "caste_abolished";
    // 宗族归在某个新种姓名下时的记号：GroupBase + 新种姓 id
    private const int GroupBase = 100;

    private static CasteRules Rules => CasteRules.Config;
    public static CasteWorld Book { get; private set; } = new();

    public static void Load(CasteWorld saved) => Book = saved ?? new CasteWorld();
    public static CasteWorld Save() => Book.orders.Count == 0 ? null : Book;
    public static void ResetWorldState() => Book = new CasteWorld();

    #region 文明

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt() && Alive(city.kingdom);

    // 这个文化所属的种姓文明；不是为空
    public static string Civ(string culture) =>
        Rules.enabled && CultureService.IsValidCulture(culture) && culture.HasPoliticalTrait(Trait) ? culture.GetTianxiaId() : null;

    public static CasteOrder OrderOf(string culture) => Civ(culture) is { } civ && Book.orders.TryGetValue(civ, out CasteOrder order) ? order : null;
    public static CasteOrder OrderOf(City city) => city?.data == null ? null : OrderOf(CultureService.GetMainCulture(city, initialize: false));
    // 一国按都城在哪个文明里算：外族入主照样在这本册子上
    public static CasteOrder OrderOf(Kingdom kingdom) => OrderOf(kingdom?.capital);

    public static float Strict(City city) => OrderOf(city) is { } order ? Rules.CityStrict(order.strict, city.GetOrCreate().caste_sect) * (Outer(city) ? Rules.outer : 1f) : 0f;

    // 印度化而不在印度本土的地(东南亚)：记在王国法理上
    public static bool Outer(City city) => city?.GetTitle()?.data?.caste_outer == true;
    public static bool Outer(Kingdom kingdom) => Outer(kingdom?.capital);

    // 只认本土：合国上限、散成诸邦、外族入主都按这个算
    private static CasteOrder HeartOf(City city) => Outer(city) ? null : OrderOf(city);
    private static CasteOrder HeartOf(Kingdom kingdom) => HeartOf(kingdom?.capital);

    // 旧存档的法理没记过：地区名和世界地图上标了的对得上就记上
    public static void MarkLands()
    {
        if (!Rules.enabled || ModClass.KINGDOM_TITLE_MANAGER == null || !WorldMapData.EnsureLoaded()) return;
        var names = new HashSet<string>(WorldMapData.BuiltinRegions.Where(region => region.caste_outer)
            .SelectMany(region => new[] { region.zh, region.tw, region.en, region.es, region.ko }).Where(name => !string.IsNullOrEmpty(name)));
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
            if (title?.data != null && !title.isRekt() && !string.IsNullOrEmpty(title.data.province_name) && names.Contains(title.data.province_name)) title.data.caste_outer = true;
    }

    #endregion

    #region 王族

    // 一人的等第；group 是所属的新种姓(没有为空)。外族没编入的是外人
    private static int RankOf(CasteOrder order, PersonalClanIdentity person, string culture, Religion faith, out CasteGroup group)
    {
        int rank = HouseRank(order, person?.specific_clan_id ?? -1L, culture, faith, out group);
        if (rank >= CasteRules.Servant || person == null || person.mother <= 0L) return rank;
        PersonalClanIdentity mother = SpecificClanManager.getPerson(person.mother);
        if (mother == null || mother.specific_clan_id <= 0L || mother.specific_clan_id == person.specific_clan_id) return rank;
        return CasteRules.Child(rank, HouseRank(order, mother.specific_clan_id, string.IsNullOrEmpty(mother.culture) ? culture : mother.culture, null, out _));
    }

    private static int HouseRank(CasteOrder order, long house, string culture, Religion faith, out CasteGroup group)
    {
        group = null;
        bool listed = order.houses.TryGetValue(house, out int mark);
        if (listed && mark >= GroupBase) group = order.groups.FirstOrDefault(entry => entry.id == mark - GroupBase);
        if (group != null) return group.rank;
        if (CultureService.IsValidCulture(culture) && OrderOf(culture) != order)
        {
            group = GroupOf(order, culture, faith == null ? null : ReligionFaith.IsExclusive(faith));
            return group?.rank ?? CasteRules.Outsider;
        }
        // 本地王族改奉外教的，不在四等里
        if (faith != null && ReligionFaith.IsExclusive(faith)) return CasteRules.Apart;
        return listed && mark < GroupBase ? mark : Rules.Birth(house);
    }

    // 一族编成的新种姓。apart：只要奉外教、自成一群的那一支(真)，或只要编进四等的那一支(假)；同一族先后来的，奉不奉外教各是一支
    private static CasteGroup GroupOf(CasteOrder order, string culture, bool? apart = null) =>
        order.groups.FirstOrDefault(entry => (apart == null || entry.rank == CasteRules.Apart == apart) && (entry.culture == culture || CultureService.SameKin(entry.culture, culture)));

    // 王族的出身文化：按君主本人，没记的按本国
    private static string RulerCulture(Kingdom kingdom)
    {
        string own = kingdom.RulerPerson().Identity?.culture;
        return CultureService.IsValidCulture(own) ? own : CultureService.GetRealmCulture(kingdom);
    }

    // 一国王族的等第；不在种姓文明里、没有君主的为 -1
    public static int RulerRank(Kingdom kingdom, out CasteGroup group)
    {
        group = null;
        if (OrderOf(kingdom) is not { } order || !kingdom.HasRulerPerson()) return -1;
        return RankOf(order, kingdom.RulerPerson().Identity, RulerCulture(kingdom), kingdom.religion, out group);
    }

    // 婆罗门认可(0~100)；没算过为 -1
    public static float Favor(Kingdom kingdom) => kingdom?.data == null ? -1f : kingdom.GetOrCreate().caste_favor;

    // 帝国正统(见 MonarchyLegitimacy)
    public static (string key, int value) LegitimacyItem(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        int value = OrderOf(core) is { } order ? Rules.Mandate(Favor(core), order.strict) : 0;
        return (value >= 0 ? "mandate_caste_blessed" : "mandate_caste_scorned", value);
    }

    #endregion

    #region 叫法

    public static string RankName(int rank) => LM.Get("caste_rank_" + Mathf.Clamp(rank, 0, CasteRules.Outsider));
    public static string GroupName(CasteGroup group) => string.Format(LM.Get("caste_group_" + group.rank), group.culture.GetCultureTranslate());

    // 国家窗口：王族哪个种姓、认可多少
    public static (string text, string hex) RealmText(Kingdom kingdom)
    {
        int rank = RulerRank(kingdom, out CasteGroup group);
        float favor = Favor(kingdom);
        if (rank < 0 || favor < 0f || OrderOf(kingdom).strict <= 0f) return (null, null);
        return (string.Format(LM.Get("caste_realm_value"), group != null ? GroupName(group) : RankName(rank), Mathf.RoundToInt(favor)),
            favor >= 60f ? "#E8BC55" : favor < 40f ? "#E66B66" : "#B8C6CC");
    }

    public static (string text, string hex) CityText(City city)
    {
        float strict = Strict(city);
        if (strict < 0.05f) return (null, null);
        var data = city.GetOrCreate();
        int grade = CasteRules.Grade(data.caste_anger);
        string text = LM.Get("caste_mood_" + grade);
        if (data.caste_sect >= 0.05f) text = string.Format(LM.Get("caste_city_sect"), text, Mathf.RoundToInt(data.caste_sect * 100f));
        return (text, grade == 2 ? "#E66B66" : grade == 1 ? "#D9934A" : "#7DB86A");
    }

    // 悬停：整个文明的种姓册——四等、历来编入的新种姓、正在当政还没编入的外族
    public static string Ledger(CasteOrder order)
    {
        if (order == null) return "";
        var lines = new List<string>
        {
            string.Join(" · ", Enumerable.Range(0, 4).Select(RankName))
        };
        foreach (CasteGroup group in order.groups.OrderBy(entry => entry.rank).ThenBy(entry => entry.since))
            lines.Add(string.Format(LM.Get("caste_ledger_group"), GroupName(group), Mathf.Max(0, Date.getYearsSince(group.since))));
        foreach (KeyValuePair<string, CasteArrival> pair in order.arrivals.Where(pair => pair.Value.gone == 0))
            lines.Add(string.Format(LM.Get("caste_ledger_arrival"), pair.Key.GetCultureTranslate(), pair.Value.ruled, Mathf.RoundToInt(Mathf.Max(0f, pair.Value.favor))));
        if (order.abolished_at >= 0d) lines.Add(LM.Get("caste_ledger_abolished"));
        return string.Join("\n", lines);
    }

    private static void Tell(Kingdom realm, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, realm);
        if (realm.GetEmpire() is { } empire && empire.CoreKingdom == realm) empire.RecordHistory(directContent: text, kingdomId: realm.id);
        LogService.LogInfo($"[EmpireCraft][种姓] {text}");
    }

    #endregion

    #region 官职、婚配

    // 这一次选官要不要先尽上等
    public static bool Favors(Kingdom kingdom) => OrderOf(kingdom) is { strict: > 0f } && UnityEngine.Random.value < Rules.office * Strict(kingdom.capital);

    // 祭司、武士，或与王族同一个新种姓
    public static bool Upper(Kingdom kingdom, PersonView person)
    {
        if (OrderOf(kingdom) is not { strict: > 0f } order || person.Identity is not { specific_clan_id: > 0L } identity) return false;
        if (RankOf(order, identity, identity.culture, null, out CasteGroup group) <= CasteRules.Warrior) return true;
        return group != null && RulerRank(kingdom, out CasteGroup royal) >= 0 && royal == group;
    }

    // 将领从武士里出(见 CorpsSystem.EnsureGeneral)
    public static bool WarriorsLead(City home) => Strict(home) > 0f && UnityEngine.Random.value < Rules.office * Strict(home);
    public static bool IsWarrior(PopGroup group) => group.social_class is SocialClass.Army or SocialClass.Noble or SocialClass.Landlord;

    // 议婚看种姓(见 RoyalMarriageSystem)
    public static float MarriageScore(Kingdom a, Kingdom b)
    {
        CasteOrder order = OrderOf(a) ?? OrderOf(b);
        if (order == null || order.strict <= 0f) return 0f;
        return Rules.MarryScore(CasteRules.Gap(RankIn(order, a), RankIn(order, b)), order.strict);
    }

    private static int RankIn(CasteOrder order, Kingdom kingdom) =>
        RankOf(order, kingdom.RulerPerson().Identity, RulerCulture(kingdom), kingdom.religion, out _);

    // 跨等成婚：上等的一方损名望，君主自己成婚的还失婆罗门的认可
    public static void OnWed(Kingdom home, PersonView royal, bool royalRules, Kingdom other, PersonView partner, bool partnerRules)
    {
        CasteOrder order = OrderOf(home) ?? OrderOf(other);
        if (order == null || order.strict <= 0f || !royal.Exists || !partner.Exists) return;
        int a = RankOf(order, royal.Identity, royal.Identity?.culture, home.religion, out _), b = RankOf(order, partner.Identity, partner.Identity?.culture, other.religion, out _);
        // 没编入的外族娶了、嫁了本地王族，在这个文明里就有了亲
        if ((a == CasteRules.Outsider) != (b == CasteRules.Outsider)) Bond(order, a == CasteRules.Outsider ? royal.Identity?.culture : partner.Identity?.culture);
        int gap = CasteRules.Gap(a, b);
        if (gap == 0) return;
        (Kingdom realm, PersonView person, bool rules) = a < b ? (home, royal, royalRules) : (other, partner, partnerRules);
        person.AddRenown(-Mathf.RoundToInt(Rules.marry_renown * gap * order.strict));
        var data = realm.GetOrCreate();
        if (rules && data.caste_favor >= 0f) data.caste_favor = Mathf.Max(0f, data.caste_favor - Rules.marry_favor * gap * order.strict);
    }

    #endregion

    #region 大布施(王位页的按钮)

    // 都城在种姓文明里、种姓还没废的
    public static bool CanPatronize(Kingdom kingdom) => Alive(kingdom) && OrderOf(kingdom) is { strict: > 0f };
    public static int EndowCost(Kingdom kingdom) => Rules.EndowCost(StateDebtSystem.AnnualStableIncome(kingdom));

    // 办不成的缘由(文案键)，能办为空
    public static string EndowBlocker(Kingdom kingdom)
    {
        if (!CanPatronize(kingdom) || !kingdom.HasRulerPerson()) return "caste_endow_blocked_ruler";
        if (ReligionFaith.IsExclusive(kingdom.religion)) return "caste_endow_blocked_faith";
        double last = kingdom.GetOrCreate().caste_endow_at;
        if (last >= 0d && World.world.getCurWorldTime() >= last && Date.getYearsSince(last) < Rules.endow_years) return "caste_endow_blocked_recent";
        return StateSettlementSystem.DiscretionaryFunds(kingdom) < EndowCost(kingdom) ? "tourney_blocked_money" : null;
    }

    public static bool Endow(Kingdom kingdom)
    {
        if (EndowBlocker(kingdom) != null || !TreasurySystem.TrySpend(kingdom, EndowCost(kingdom), TreasuryCategory.Rites)) return false;
        CasteOrder order = OrderOf(kingdom);
        var data = kingdom.GetOrCreate();
        data.caste_endow_at = World.world.getCurWorldTime();
        data.caste_favor = Mathf.Min(100f, Mathf.Max(0f, data.caste_favor) + Rules.endow_favor);
        if (RulerRank(kingdom, out _) == CasteRules.Outsider) Bond(order, RulerCulture(kingdom));
        Tell(kingdom, "caste_endow_log", kingdom.RulerPerson().Name, kingdom.GetKingdomName());
        return true;
    }

    private static CasteArrival ArrivalOf(CasteOrder order, string culture) => !CultureService.IsValidCulture(culture) ? null
        : order.arrivals.FirstOrDefault(pair => CultureService.SameKin(pair.Key, culture)).Value;

    private static void Bond(CasteOrder order, string culture)
    {
        if (ArrivalOf(order, culture) is { } arrival) arrival.bonds++;
    }

    #endregion

    #region 统一与攻守

    // 种姓文明的国家，没有雄主在位统不起来
    public static bool NeedsHero(Kingdom kingdom) => Alive(kingdom) && HeartOf(kingdom) is { strict: > 0f };

    // 诸邦互伐讲"法胜"：对方也是武士以上、或与我同一个种姓的王族，打败了留其社稷，令其归附；帝国吞不下，只割地。
    // 低种姓的、没编入的王族不受此保；外族来打不讲这一套
    public static WarGoal Spare(Kingdom attacker, Kingdom defender, WarGoal goal)
    {
        if (goal is not (WarGoal.吞并 or WarGoal.迫使附庸 or WarGoal.割地) || !Alive(attacker) || !Alive(defender) ||
            HeartOf(defender) is not { strict: > 0f } order || OrderOf(attacker) != order) return goal;
        if (Full(attacker, order, defender.cities.Count)) return WarGoal.赔款;
        if (goal != WarGoal.吞并) return goal;
        int ours = RulerRank(attacker, out CasteGroup mine), theirs = RulerRank(defender, out CasteGroup other);
        if (!Rules.Spares(ours, theirs, mine != null && mine == other, defender.cities.Count)) return goal;
        return attacker.IsEmpire() && !defender.IsEmpire() ? WarGoal.迫使附庸 : defender.cities.Count >= Rules.spare_cede ? WarGoal.割地 : WarGoal.赔款;
    }

    // 外族来攻这个文明的城：守军各顾各邦(见 NativeDefenseSystem)
    public static float InvadedFactor(Kingdom side, Kingdom foe, City city)
    {
        if (HeartOf(city) is not { strict: > 0f } order || !Alive(foe)) return 1f;
        string attacker = CultureService.GetRealmCulture(foe), holder = CultureService.GetRealmCulture(side);
        return CultureService.IsValidCulture(attacker) && OrderOf(attacker) != order && OrderOf(holder) == order ? Rules.InvadedFactor(order.strict) : 1f;
    }

    // 开国雄主一统之兵：同时几场、每年几成机会；占到认可撑得起的份额就收手
    public static (int wars, float chance) FounderDrive(Kingdom kingdom) =>
        HeartOf(kingdom) is { cities: > 0 } order && !Full(kingdom, order, 0) ? (Rules.founder_wars, Rules.founder_chance) : (0, 0f);

    // 已经合到头了
    public static bool Full(Kingdom kingdom) => Alive(kingdom) && HeartOf(kingdom) is { strict: > 0f, cities: > 0 } order && Full(kingdom, order, 1);

    // 都城不在这个文明里的外族王朝，一概算化外
    private static int RankIn(Kingdom kingdom, CasteOrder order, out CasteGroup group)
    {
        group = null;
        return OrderOf(kingdom) == order ? RulerRank(kingdom, out group) : CasteRules.Outsider;
    }

    // 都城在外、遥领这个文明的；近代列强不受此限(殖民另有一套)
    private static bool Away(Kingdom core, CasteOrder order) => HeartOf(core) != order && !StateModernization.IsModernPower(core);

    // 这一家再添 more 城，就过了认可撑得起的份额(帝国看它的核心国)
    private static bool Full(Kingdom kingdom, CasteOrder order, int more)
    {
        Kingdom core = kingdom.GetEmpire()?.CoreKingdom ?? kingdom;
        // 外族、奉外教的王朝凭的是兵马，不看婆罗门认不认；散起来照样比别人快(见 Split)
        float most = Away(core, order) ? Rules.hold_away : RankIn(core, order, out _) >= CasteRules.Apart ? Rules.hold_force
            : Rules.HoldShare(core.GetOrCreate().caste_favor, RulerTraitSystem.FounderReigns(core));
        return Held(kingdom, order) + more > order.cities * most;
    }

    // 合到头了，不再伐本文明各邦、也不去收外族占着的这个文明的城(见 WarGate)；内战、平叛不走这里。
    // 外族打多大的邦都行，只是自己占满了就停(见 Away)，不然一路吞下去，散都散不赢
    public static bool Sated(Kingdom attacker, Kingdom target)
    {
        if (!Alive(attacker) || !Alive(target) || Book.orders.Count == 0) return false;
        CasteOrder order = OrderOf(attacker) ?? target.cities.Select(HeartOf).FirstOrDefault(found => found != null);
        if (order is not { strict: > 0f, cities: > 0 }) return false;
        int more = target.cities.Count(city => HeartOf(city) == order);
        return more > 0 && Full(attacker, order, OrderOf(attacker) == order ? more : 1);
    }

    // 这一家(帝国连各成员国)占着这个文明的几城
    private static int Held(Kingdom kingdom, CasteOrder order) =>
        (kingdom.GetEmpire()?.kingdoms_list.Where(Alive) ?? new[] { kingdom }).Sum(realm => realm.cities.Count(city => HeartOf(city) == order));

    // 种姓文明里不成一统的邦
    public static bool Divided(Kingdom kingdom) => HeartOf(kingdom) is { strict: > 0f, cities: > 0 } order &&
                                                   (kingdom.GetEmpire()?.CoreKingdom ?? kingdom).cities.Count < order.cities * Rules.invite_share;

    // 外族看这里的邦有几分可乘之机(见 WarOpening)
    public static float Inviting(Kingdom attacker, Kingdom target)
    {
        if (!Alive(attacker) || !Alive(target) || !Divided(target)) return 0f;
        CasteOrder order = OrderOf(target);
        if (Full(attacker, order, 1)) return 0f;
        string culture = CultureService.GetRealmCulture(attacker);
        return CultureService.IsValidCulture(culture) && OrderOf(culture) != order ? Rules.invite * order.strict : 0f;
    }

    // 外族编入了种姓，治下这个文明的地不再是异族之地(见 ForeignLandSystem.IsForeign)
    public static bool Naturalized(string ruling, string cityCulture) =>
        OrderOf(cityCulture) is { } order && GroupOf(order, ruling, false) != null;

    #endregion
}
