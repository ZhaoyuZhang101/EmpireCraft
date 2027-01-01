using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 帝国分裂为两朝(东西或南北，按两朝都城的相对方位)：
//   ① 遗诏分治(东西罗马式)：只有罗马一线的帝国才有(用户 2026-12-17 "一般这是罗马才有的""怎么会出现在华夏，华夏只有
//      东西魏那种分裂自立"；以前华夏、日本也照样诏分天下)。疆域辽阔的大帝国，年过五十的皇帝有两个以上成年儿子时，可能诏分天下为二——
//      储君留守京城这一半，另一子在另一半的大城(受封的皇子优先用自己的封国)称帝。两朝同一国号加方位、同一宗室，
//      起初是兄弟之国：互不征伐，一方遭外敌攻打另一方出兵相助；四十年后(或一方被外姓篡夺)情谊渐疏，互争正统，
//      强的一方可以发动统一之战，胜者并吞另一朝；一方皇族绝嗣，群臣可以迎立另一朝的皇帝兼承大统，天下复归一统。
//   ② 权臣分立(东西魏式)：权臣挟制皇帝，远方另有手握重兵、不与权臣同派的强藩——或皇帝不堪挟制出奔强藩、
//      权臣在京城另立宗室；或强藩在自己的地盘拥立一位宗室。两朝同一国号加方位，各由权臣把持，互争正统、开战。
//   ③ 宗室另立(篡位后)：外姓篡位时，先朝宗室有一定可能(看原来的法统)在离篡位者都城最远的那一半起兵称帝，
//      延续旧国号加方位；已经叛离篡位者的宗室诸王归附。互争正统、开战。下个月起事。
//      先朝的王朝积弊、六弊按篡位前的减半承接，王朝年岁从头算(用户 2026-10-26 改朝换代三档，见 DynasticCycleSystem)；
//      ①② 两朝同一王朝，积弊、六弊、王朝年岁原样承接。
//      归大分裂冷却管(见 UpheavalGuard，用户 2026-10-21 选)：上次大分裂 15 年内、土崩瓦解收束期内不另立；
//      一次至多带走篡位帝国三分之一的城(见 Trim)。
// 划分：以两朝都城为两极，成员国按自己的都城离哪边近整国划走，京畿(核心王国)的城逐城划分。
// 玩家反馈(2026-10-16)："并立的概率调低点，下调大概一半""并立之后很容易分不清""分裂出来的那个就全靠他一个人，
//   按理来说会有一部分宗室追随他……很容易断代，然后直接被吞并"：三种分立的概率都减半；另一朝换一个和原朝相差最大的颜色；
//   宗室随新君而去(见 Followers)——新君的妻妾子孙全随行，兄弟一家各一半，留在原朝京城的宗室三成投奔，
//   在新朝疆域里的宗室本就归新朝。
// 玩家反馈："小皇帝跑路了就自己找出来一个皇叔……那个皇叔也是乖乖的把大权拱手相让""小皇帝跑到地方了以后也会立刻找一个
//   有能力的大臣让他当权臣""做成皇帝成年以后再出奔吧""出奔弄三种随机结果：成功跑路(并立)、反杀权臣(还政)、被废黜"：
//   · 皇帝年满二十才谋出奔；出奔三种结局(见 FleeOutcome)：成功出奔两朝并立、反杀权臣亲政、事泄被废(宗室无人可立就天下散伙)；
//   · 出奔成功，强藩起初只是辅政(控制三成)，庸弱昏聩之君才一来就被挟制；
//   · 权臣立的傀儡先挑京城里现成的宗室，再挑年幼的(五到十五岁)，不再随手从族谱里拉出一位成年皇叔。
public static class EmpirePartitionSystem
{
    public const string KindWill = "will", KindMinister = "minister", KindRestoration = "restoration";
    private const int AmityYears = 40, CooldownYears = 30, WillMinCities = 14, WillMinAge = 50, PendingMonths = 1;
    private const float WillBaseChance = 0.01f, MinisterChance = 0.06f, WillSpanShare = 0.3f, StrongmanDistanceShare = 0.3f,
        StrongmanMightShare = 0.15f;

    // 篡位后待起事的先朝宗室(帝国 id → 先朝宗族、旧国号、篡位时间、篡位前先朝的积弊家底)
    private static readonly Dictionary<long, (long clan, string name, double at, DynasticCycleSystem.Legacy legacy)> Restorations = new();

    #region 查询

    // 世界法则「禁止帝国」开着：分治、分立、另立都会另起一个帝国，一概不走(用户 2026-12-08 "世界法则不生效")
    private static bool BanEmpire => EmpireCraft.Scripts.GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled();

    public static Empire Twin(Empire empire)
    {
        long id = empire?.data?.partition_twin_id ?? -1L;
        if (id <= 0 || ModClass.EMPIRE_MANAGER == null) return null;
        Empire twin = ModClass.EMPIRE_MANAGER.get(id);
        return twin?.data == null || twin.isRekt() || twin.IsArchived() || twin.data.partition_twin_id != empire.data.id ? null : twin;
    }

    private static Empire RealmOf(Kingdom kingdom) =>
        kingdom == null ? null : kingdom.IsEmpire() || kingdom.IsInEmpire() ? kingdom.GetEmpire() : null;

    // 兄弟之国(遗诏分治后的四十年)：两朝之间不开战
    public static bool InAmity(Kingdom first, Kingdom second)
    {
        Empire a = RealmOf(first), b = RealmOf(second);
        return a != null && b != null && a != b && a.data.partition_amity && Twin(a) == b;
    }

    // 天命阶段的分裂倍数：治世 ×0.25、动荡 ×1、乱世(天下无主；都城不在任何天下里也记为乱世) ×1.5
    private static float PhaseFactor(Kingdom core) => TianxiaSystem.PhaseOf(core) switch
    {
        TianxiaSystem.Peace => 0.25f,
        TianxiaSystem.Chaos => 1.5f,
        _ => 1f
    };

    private static bool Eligible(Empire empire)
    {
        if (BanEmpire) return false;
        Kingdom core = empire?.CoreKingdom;
        // 元首制(古典共和施行元首制，元首家传)同君主制可分治(用户 2026-10-20 定"罗马元首制也会分裂")，倍数读古典共和配置(×1)
        if (core == null || core.isRekt() || core.capital == null ||
            !SuccessionCouncilSystem.Applies(core) && !empire.IsPrincipate()) return false;
        // 穿越政权不分东西两朝(元老院一个，见 TransmigrantSystem.Governs)
        if (TransmigrantSystem.Governs(empire)) return false;
        // 开国气象(统一战争期间、统一后三十年)不分治、不分立(见 UnificationSystem)
        if (UnificationSystem.InGrace(core)) return false;
        if (Twin(empire) != null) return false;
        // 霸府时局里另立宗室由 HegemonCourt 定
        if (HegemonCourt.Figurehead(empire)) return false;
        double since = empire.data.partition_time;
        return since < 0d || Date.getYearsSince(since) >= CooldownYears;
    }

    private static float Span(IEnumerable<City> cities, out bool horizontal)
    {
        float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
        foreach (City city in cities)
        {
            if (city?.data == null) continue;
            Vector2 at = city.city_center;
            minX = Mathf.Min(minX, at.x);
            maxX = Mathf.Max(maxX, at.x);
            minY = Mathf.Min(minY, at.y);
            maxY = Mathf.Max(maxY, at.y);
        }
        horizontal = maxX - minX >= maxY - minY;
        return minX > maxX ? 0f : Mathf.Max(maxX - minX, maxY - minY);
    }

    private static List<City> Cities(Empire empire) =>
        empire.kingdoms_list.Where(kingdom => kingdom != null && !kingdom.isRekt())
            .SelectMany(kingdom => kingdom.cities ?? new List<City>())
            .Where(city => city?.data != null && !city.isRekt()).Distinct().ToList();

    private static float Might(Kingdom kingdom) =>
        kingdom == null || kingdom.isRekt() ? 0f
            : kingdom.countTotalWarriors() + (kingdom.cities ?? new List<City>()).Sum(city => CorpsSystem.EquivalentAt(city));

    // 两朝都城的相对方位：东西相距远就分东西，南北相距远就分南北
    private static string Side(Vector2 seat, Vector2 capital)
    {
        float dx = seat.x - capital.x, dy = seat.y - capital.y;
        if (Mathf.Abs(dx) >= Mathf.Abs(dy)) return dx > 0f ? "Eastern" : "Western";
        return dy > 0f ? "Northern" : "Southern";
    }

    private static string Opposite(string side) => side switch
    {
        "Eastern" => "Western",
        "Western" => "Eastern",
        "Northern" => "Southern",
        _ => "Northern"
    };

    #endregion

    #region 划分

    private sealed class Plan
    {
        public List<Kingdom> Members = new();
        public List<City> CoreCities = new();
        public int Moved, Total;
        public float Share => Total <= 0 ? 0f : (float)Moved / Total;
    }

    // 以京城、新都为两极：离新都近的成员国整国划走，京畿的城逐城划分
    private static Plan Divide(Empire source, City capital, City seat)
    {
        var plan = new Plan();
        Kingdom core = source.CoreKingdom;
        Vector2 a = capital.city_center, b = seat.city_center;
        bool Nearer(City city) => city != null && (city == seat ||
                                                   (city.city_center - b).sqrMagnitude < (city.city_center - a).sqrMagnitude);
        foreach (Kingdom kingdom in source.kingdoms_list.ToList())
        {
            if (kingdom == null || kingdom.isRekt() || kingdom == core) continue;
            int count = kingdom.cities?.Count ?? 0;
            plan.Total += count;
            City anchor = kingdom.capital ?? kingdom.cities?.FirstOrDefault();
            if (anchor == null || !Nearer(anchor)) continue;
            plan.Members.Add(kingdom);
            plan.Moved += count;
        }
        foreach (City city in core.cities?.ToList() ?? new List<City>())
        {
            if (city?.data == null || city.isRekt()) continue;
            plan.Total++;
            if (city == capital || !Nearer(city)) continue;
            plan.CoreCities.Add(city);
            plan.Moved++;
        }
        if (seat.kingdom != null && seat.kingdom != core && !plan.Members.Contains(seat.kingdom)) plan.Moved++;
        return plan;
    }

    // 新都：离京城最远的那一部分城里最大的(地块最多)，且划分后新朝占的比例在给定范围内
    private static City FarSeat(Empire source, Vector2 from, float minShare, float maxShare, out Plan plan)
    {
        plan = null;
        City capital = source.CoreKingdom.capital;
        List<City> cities = Cities(source).Where(city => city != capital).ToList();
        if (cities.Count < 3) return null;
        foreach (City seat in cities.OrderByDescending(city => (city.city_center - from).sqrMagnitude)
                     .Take(Mathf.Max(3, cities.Count / 2))
                     .OrderByDescending(city => city.zones?.Count ?? 0))
        {
            Plan candidate = Divide(source, capital, seat);
            if (candidate.Share < minShare || candidate.Share > maxShare) continue;
            plan = candidate;
            return seat;
        }
        return null;
    }

    #endregion

    #region 分立

    // 在 seat 立 ruler 为另一朝皇帝；ownKingdom 不为空时(受封皇子、宗室诸王)以他自己的王国为新朝核心
    private static Empire Split(Empire source, Actor ruler, City seat, Plan plan, string kind, string note,
        string dynastyName, bool renameSource, Kingdom ownKingdom = null)
    {
        Kingdom sourceCore = source.CoreKingdom;
        City capital = HegemonCourt.SeatOf(source);
        if (ruler?.data == null || ruler.isRekt() || !ruler.isAlive() || seat?.data == null || capital == null) return null;
        // 禁止帝国：兜底，各处发起前已先问过(见 BanEmpire)
        if (BanEmpire) return null;
        // 不许自立(见 SecessionGate)：分立先动了君主、城主，在这里先问
        if (SecessionGate.Forbids("东西分立", source.GetEmpireFullName())) return null;
        string side = Side(seat.city_center, capital.city_center);
        Kingdom newCore;
        if (ownKingdom != null)
        {
            newCore = ownKingdom;
            plan.Members.Remove(newCore);
            if (newCore.IsInEmpire()) newCore.GetEmpire()?.leave(newCore, isLeave: false);
        }
        else
        {
            // 原来是别国君主、城主的先卸下
            // (君主按人认：纯数据君主落成的实体 isKing 是假，见 KingdomRulers)
            Kingdom formerRealm = KingdomRulers.RealmOf(ruler);
            if (formerRealm != null) KingdomRulers.Vacate(formerRealm);
            CityLeaderSummon.StepDown(ruler);
            ruler.removeFromArmy();
            // 新都所在的成员国：新都那座城自立为新朝核心，其余的城仍按划分随成员国走
            plan.CoreCities.Remove(seat);
            newCore = seat.makeOwnKingdom(ruler);
            if (newCore == null) return null;
            newCore.setCapital(seat);
            ruler.joinCity(seat);
        }
        newCore.SetRegimeType(sourceCore.GetOrCreate().regimeType);
        newCore.LoadRegime();
        newCore.SetSuccessionLaw(sourceCore.GetSuccessionLaw());
        PrinceStruggleSystem.Note(newCore, ruler, note);
        // 国号：同一国号，各加方位。新朝从立国那一刻就用它(见 Empire.ScriptedFoundingName)：以前先按选号规则起个名、立完才改回，
        // 开国记载、新君即位、宗族记的祖上帝国都写成那个一闪而过的名字——唐室在岭南另立东唐，宗族记成"越"，后人复国打的是越号
        string name = string.IsNullOrWhiteSpace(dynastyName) ? source.data.core_name : dynastyName;
        SpecificClan house = ruler.GetSpecificClan();
        var ancestral = AncestralRecord(house);
        Empire twin;
        Empire.ScriptedFoundingName = name;
        try
        {
            twin = ModClass.EMPIRE_MANAGER.NewEmpire(newCore, isSplit: true, allowCultureRival: true, forceNewCore: true,
                suppressFoundingLog: true);
        }
        finally { Empire.ScriptedFoundingName = null; }
        if (twin?.data == null)
        {
            LogService.LogWarning($"[EmpireCraft][分裂] {source.GetEmpireFullName()} 分立失败：{newCore.name} 未能称帝");
            return null;
        }
        // 一片地一个帝国法理：分立的一朝另立的法理只是与原朝并立时的伪法理(见 RealmNamingSystem.MarkProvisionalCore)
        RealmNamingSystem.MarkProvisionalCore(twin, source);
        Inherit(source, twin, ruler);
        foreach (Kingdom kingdom in plan.Members)
            if (kingdom != null && !kingdom.isRekt() && kingdom.GetEmpire() == source)
                twin.join(kingdom, pRecalc: false, pForce: true, pLegitimacyTransfer: true);
        foreach (City city in plan.CoreCities)
            if (city?.data != null && !city.isRekt() && city.kingdom == sourceCore) city.joinAnotherKingdom(newCore);
        twin.data.directPre = side;
        twin.SetEmpireName(name);
        KeepAncestralRecord(house, ancestral, twin.GetEmpireName());
        if (renameSource)
        {
            source.data.directPre = Opposite(side);
            source.SetEmpireName(source.data.core_name);
        }
        double now = World.world.getCurWorldTime();
        twin.data.partition_twin_id = source.data.id;
        source.data.partition_twin_id = twin.data.id;
        twin.data.partition_kind = source.data.partition_kind = kind;
        twin.data.partition_time = source.data.partition_time = now;
        twin.data.partition_claimant = true;
        source.data.partition_claimant = false;
        DistinctColor(source, twin);
        Followers(source, twin, ruler, seat);
        // 世家择主(见 GentrySystem)
        GentrySystem.ChooseSides(new[] { source, twin });
        twin.recalculate();
        source.recalculate();
        World.world.zone_calculator?.dirtyAndClear();
        return twin;
    }

    // 新君宗族记的祖上帝国(见 SpecificClan.RecordHistoryEmpire)，立国前先记下
    private static (string name, long core, long city, float x, float y) AncestralRecord(SpecificClan clan) =>
        clan == null ? default
            : (clan.empire_name, clan.history_empire_core_id, clan.capital_city_id, clan.capital_city_pos_x, clan.capital_city_pos_y);

    // 立国时宗族改记了这一朝；原来记的就是同一国号的，分立不算另开一朝，照旧记原朝(复国按原朝都城定方位、认原朝的帝国法理)。
    // 另立新号的、原来没记的，就记这一朝
    private static void KeepAncestralRecord(SpecificClan clan, (string name, long core, long city, float x, float y) kept, string dynasty)
    {
        if (clan == null || string.IsNullOrWhiteSpace(kept.name) ||
            EmpireCoreManager.NormalizeCoreName(kept.name) != EmpireCoreManager.NormalizeCoreName(dynasty)) return;
        clan.empire_name = kept.name;
        clan.history_empire_core_id = kept.core;
        clan.capital_city_id = kept.city;
        clan.capital_city_pos_x = kept.x;
        clan.capital_city_pos_y = kept.y;
    }

    // 另一朝换一个和原朝相差最大的颜色(以前新朝多半沿用受封王国的颜色，跟原朝同一色系，地图上分不清)
    private static void DistinctColor(Empire source, Empire twin)
    {
        try
        {
            List<ColorAsset> colors = AssetManager.kingdom_colors_library?.list;
            ColorAsset own = source.getColor();
            Kingdom core = twin.CoreKingdom;
            if (colors == null || colors.Count == 0 || own == null || core == null) return;
            Color main = own.getColorMain();
            var taken = new HashSet<ColorAsset>(ModClass.EMPIRE_MANAGER.Where(empire => empire?.data != null && empire != twin &&
                !empire.isRekt()).Select(empire => empire.getColor()).Where(color => color != null));
            float Distance(ColorAsset color)
            {
                Color other = color.getColorMain();
                float gap = Mathf.Abs(other.r - main.r) + Mathf.Abs(other.g - main.g) + Mathf.Abs(other.b - main.b);
                // 黑灰白没有色相，诸镇取不出同一色系(见 KingdomColorService.ApplyFamily)，排到最后
                return KingdomColorService.Hued(other) ? gap : gap - 10f;
            }
            ColorAsset best = colors.Where(color => color != null && !taken.Contains(color)).OrderByDescending(Distance)
                .FirstOrDefault() ?? colors.Where(color => color != null).OrderByDescending(Distance).First();
            core.updateColor(best);
            twin.updateColor(best);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][分裂] 换色失败: {exception.Message}");
        }
    }

    private const float SiblingFollowShare = 0.5f, CourtFollowShare = 0.3f;

    // 宗室随新君而去：妻妾子孙全随行，兄弟一家各一半，留在原朝京城的宗室三成；在新朝疆域里的本就归新朝
    private static void Followers(Empire source, Empire twin, Actor ruler, City seat)
    {
        PersonalClanIdentity self = ruler?.GetPersonalIdentity();
        SpecificClan clan = ruler?.GetSpecificClan() ?? source.EmpireSpecificClan;
        if (self == null || clan == null || seat?.data == null) return;
        Kingdom newCore = twin.CoreKingdom;
        City court = source.CoreKingdom?.capital;
        var family = new HashSet<long>();
        void AddLine(PersonalClanIdentity person, int depth)
        {
            if (person == null || depth > 3 || !family.Add(person.id)) return;
            foreach (long child in person.children ?? new List<long>()) AddLine(SpecificClanManager.getPerson(child), depth + 1);
        }
        AddLine(self, 0);
        if (self.lover.identity > 0) family.Add(self.lover.identity);
        foreach ((long _, long concubine) in self.concubines ?? new List<(long, long)>()) family.Add(concubine);
        int moved = 0;
        foreach (PersonalClanIdentity person in clan.SnapshotPeople())
        {
            if (person == null || !person.is_alive || person.id == self.id) continue;
            Actor actor = person.is_virtual ? null : person._actor;
            // 君主、城主、在任官不随迁；纯净地图下城主、官员多是没有实体的数据人，按扩展数据记的在任认(城主之位就是城官职，见 CityLeaders)
            if (actor != null ? actor.IsRulerPerson() || actor.IsEmperorPerson() || CityLeaders.CityOf(actor) != null || actor.IsOnOffice()
                    : PersonView.Of(person).InOffice) continue;
            bool sibling = self.father > 0 && person.father == self.father || self.mother > 0 && person.mother == self.mother;
            long cityId = actor?.city?.data?.id ?? person.virtual_city_id;
            bool atCourt = court?.data != null && cityId == court.data.id;
            bool follows = family.Contains(person.id) ||
                           sibling && UnityEngine.Random.value < SiblingFollowShare ||
                           atCourt && UnityEngine.Random.value < CourtFollowShare;
            if (!follows) continue;
            if (sibling)
                foreach (long child in person.children ?? new List<long>()) family.Add(child);
            if (actor != null)
            {
                actor.joinCity(seat);
                actor.setKingdom(newCore);
            }
            else person.virtual_city_id = seat.data.id;
            moved++;
        }
        if (moved <= 0) return;
        string text = string.Format(LM.Get("partition_followers_history"), moved, ruler.getName(), seat.GetCityName());
        twin.RecordHistory(directContent: text, actorId: ruler.id);
        LogService.LogInfo("[EmpireCraft][分裂] " + text);
    }

    // 新朝承袭：史书、王号序数、制度、税率、国教、开国之君、法统
    private static void Inherit(Empire source, Empire twin, Actor ruler)
    {
        twin.data.history.InsertRange(0, source.data.history ?? new List<EmpireCraftHistory>());
        twin.data.regnal_records.InsertRange(0, source.data.regnal_records ?? new List<RegnalRecord>());
        RegnalNameService.OnEmperorCrowned(twin, ruler, recompute: true);
        // 开国之君编号与族谱身份一起承袭(分立新君即位时记成了本朝开国之君，这里改回原朝的)
        twin.SetDynastyFounder(source.data.dynasty_founder_actor_id, source.data.dynasty_founder_identity_id);
        twin.SetFounder(source.data.founder_actor_id, source.data.founder_identity_id);
        twin.RepairFoundingEmperorMarker();
        twin.data.founder_actor_name = source.data.founder_actor_name;
        twin.data.western_ordinal = source.data.western_ordinal;
        twin.data.TaxRate = source.data.TaxRate;
        twin.data.Religion = source.data.Religion;
        twin.data.pre_caliphate_faith = source.data.pre_caliphate_faith;
        twin.data.title_style = source.data.title_style;
        twin.data.heir_type = source.data.heir_type;
        twin.data.long_posthumous = source.data.long_posthumous;
        twin.data.show_long_posthumous = source.data.show_long_posthumous;
        twin.data.ruling_culture = source.data.ruling_culture;
        twin.data.institutional_culture = source.data.institutional_culture;
        // 征服王朝分出来的新朝照旧是征服王朝(以前只抄两个文化，新朝融合阶段为"无"，复合帝国的一切都不生效)
        twin.data.conquest_founder_culture = source.data.conquest_founder_culture;
        twin.data.external_identity_culture = source.data.external_identity_culture;
        DynastyOrigin.Copy(source, twin);
        twin.data.military_tradition = source.data.military_tradition;
        twin.data.composite_integration = source.data.composite_integration;
        twin.data.composite_integration_stage = source.data.composite_integration_stage;
        twin.data.composite_route = source.data.composite_route;
        twin.data.nativist_revival_at = source.data.nativist_revival_at;
        twin.data.central_plains_legitimacy = source.data.central_plains_legitimacy;
        twin.data.ruling_tradition_legitimacy = source.data.ruling_tradition_legitimacy;
        twin.data.composite_identity_adopted_timestamp = source.data.composite_identity_adopted_timestamp;
        twin.data.Mandate = Mathf.Max(30, source.data.Mandate - 15);
        try
        {
            twin.data.institution_state = Clone(source.data.institution_state) ?? twin.data.institution_state;
            twin.data.constitutional_economy = Clone(source.data.constitutional_economy) ?? twin.data.constitutional_economy;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][分裂] 承袭制度失败: {exception.Message}");
        }
        // 王朝积弊随制度整份抄来(王朝年岁、满额照旧)；六弊以前不带，补上(改朝换代三档之"保留"，用户 2026-10-26)。
        // 宗室另立的一朝另按篡位前的家底减半(见 Restore)；新朝的换君、满额民变记录从头记
        DynasticCycleSystem.Inherit(twin, DynasticCycleSystem.Capture(source), DynasticCycleSystem.Transition.Keep);
    }

    private static T Clone<T>(T value) where T : class =>
        value == null ? null : JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));

    private static void Publish(Empire first, Empire second, string text, Actor actor) =>
        PublishAs(first, second, text, actor?.id ?? -1L);

    // 按人记(纯数据皇帝没有实体，见 KingdomRulers)
    private static void Publish(Empire first, Empire second, string text, PersonView person) =>
        PublishAs(first, second, text, person.Exists ? person.Id : -1L);

    private static void PublishAs(Empire first, Empire second, string text, long actorId)
    {
        first?.RecordHistory(directContent: text, actorId: actorId);
        second?.RecordHistory(directContent: text, actorId: actorId);
        TranslateHelper.LogEventMessage(text, (first ?? second)?.CoreKingdom);
    }

    #endregion

    #region ④ 大汗东西分立、哈里发并立

    // 汗国大过汗庭管得到的(用户 2026-10-27 截图匈奴汗国横跨大半张图："游牧也太大了, 就没有什么法理控制上限吗"，
    // 问答选"换汗即东西分裂")：草原法理本身就大，汗国多半在自己的法理里，法理上限卡不住。新汗即位时(见 NomadCycleSystem.OnKhanSucceeded)，
    // 汗国的城(成员国按都城整国算，汗庭直辖的逐城算)有 KhanSplitShare 以上在汗庭(本国都城，不借成员都城)的控制范围之外，
    // 就按东西(或南北)分为两个汗国——像突厥东西分立、蒙古四大汗国：远方那一半由那边最大的兀鲁思之主称汗(没有就由宗室)，
    // 同一国号各加方位，兄弟之国四十年不互攻(同遗诏分治)。分出去的那一半占三成到六成；分治冷却、大分裂冷却里不分。
    // 哈里发并立(同日用户嫌"哈里发国也莫名其妙的大"，问答选"两样都做")：新哈里发即位(见 NomadCycleSystem.OnCaliphSucceeded)
    // 照同样的条件分，远方那一半由那边最大的埃米尔(苏丹)另立为哈里发——像后倭马亚、法蒂玛：以他自己的国号立国(宗室另立的才沿用原号加方位)，
    // 原朝不改名；两个哈里发互争正统，不是兄弟之国；开国气象里也照分
    private const float KhanSplitShare = 0.25f, KhanSplitMin = 0.3f, KhanSplitMax = 0.6f;
    private const int KhanSplitMinCities = 12, ScatterChunkCities = 4;

    // 汗国大过汗庭管得到的：草原碎成一地，不再分东西两个汗国(用户 2026-11-18 "理论上游牧是碎一地而不是东西南北分裂"
    // "现状是罗马没有游牧却有就很奇怪"，问答选"都改碎裂")。条件照旧(KhanSplitMinCities 城以上、KhanSplitShare 以上的城在汗庭
    // 控制范围之外、分立冷却与大分裂冷却)；汗庭管不到的兀鲁思各自为汗(同汗国崩解，见 NomadCycleSystem.Scatters)，
    // 汗庭直辖里管不到的城按连成一片交给当地首领各自立国；一次至多带走一半城(UpheavalGuard.HeroCapShare)，汗庭留着、不改名
    public static bool KhanateSplit(Empire empire) => NomadCycleSystem.IsKhanate(empire) && KhanateScatter(empire);

    private static bool KhanateScatter(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived() || World.world == null) return false;
        Kingdom core = empire.CoreKingdom;
        City capital = core?.capital;
        PersonView khan = empire.EmperorPerson;
        if (capital == null || !khan.Exists) return false;
        double since = empire.data.partition_time;
        if (since >= 0d && Date.getYearsSince(since) < CooldownYears || UpheavalGuard.Blocked(empire, out _)) return false;
        int total = 0, far = 0;
        var remote = new List<Kingdom>();
        var farCore = new HashSet<City>();
        foreach (Kingdom kingdom in empire.kingdoms_list.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.cities == null) continue;
            if (kingdom == core)
            {
                foreach (City city in core.cities.ToList())
                {
                    total++;
                    if (city == capital || !AdministrativeControlSystem.BeyondCourt(core, city)) continue;
                    far++;
                    farCore.Add(city);
                }
                continue;
            }
            total += kingdom.cities.Count;
            if (kingdom.capital == null || !AdministrativeControlSystem.BeyondCourt(core, kingdom.capital)) continue;
            far += kingdom.cities.Count;
            remote.Add(kingdom);
        }
        if (total < KhanSplitMinCities || far < total * KhanSplitShare) return false;
        // 坐稳了中原的朝廷散得少，直辖的汉地不放(见 SteppeContest.Rooted)
        bool rooted = SteppeContest.Rooted(empire);
        if (rooted) farCore.RemoveWhere(SteppeContest.Governed);
        var budget = new UpheavalGuard.Budget(empire, rooted ? SteppeContestRules.Config.root_scatter : UpheavalGuard.HeroCapShare);
        var gone = new List<Kingdom>();
        foreach (Kingdom member in remote.OrderByDescending(member => member.cities.Count))
        {
            if (!NomadCycleSystem.Scatters(empire, member)) continue;
            int cities = member.cities.Count;
            if (!budget.Fits(cities)) break;
            member.FinishedSelfPlot();
            empire.leave(member, true, false);
            if (member.IsInEmpire()) continue;
            EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.NoteSecession(member);
            EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(member);
            gone.Add(member);
            budget.Take(cities);
        }
        // 汗庭直辖里管不到的城：从离汗庭最远的起，挨着的至多 ScatterChunkCities 座一片，交给当地首领各自为汗
        // (以前整片连着的算一块，常比一次的上限还大，整片作罢，管不到的城一座没走)
        RegimeType? regime = core.GetRegime()?.type;
        Vector2 court = capital.city_center;
        while (farCore.Count > 0 && !budget.Capped)
        {
            City seed = farCore.OrderByDescending(city => (city.city_center - court).sqrMagnitude).First();
            var cluster = new List<City> { seed };
            farCore.Remove(seed);
            for (int i = 0; i < cluster.Count && cluster.Count < ScatterChunkCities; i++)
                foreach (City next in cluster[i].neighbours_cities?.ToList() ?? new List<City>())
                {
                    if (cluster.Count >= ScatterChunkCities) break;
                    if (next != null && farCore.Remove(next)) cluster.Add(next);
                }
            cluster = cluster.Where(city => city?.data != null && !city.isRekt() && city.kingdom == core).ToList();
            if (cluster.Count == 0) continue;
            if (!budget.Fits(cluster.Count)) continue;
            Kingdom local = AdministrativeControlSystem.ReleaseToLocal(core, cluster, _ => "independent", out _);
            if (local == null) continue;
            if (regime.HasValue && local.GetRegime()?.type != regime.Value)
            {
                local.SetRegimeType(regime.Value);
                local.LoadRegime();
            }
            EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(local);
            gone.Add(local);
            budget.Take(cluster.Count);
        }
        if (gone.Count == 0) return false;
        empire.data.partition_time = World.world.getCurWorldTime();
        int remaining = UpheavalGuard.Cities(empire), taken = gone.Sum(kingdom => kingdom.cities?.Count ?? 0);
        UpheavalGuard.Mark(empire, "汗国四分五裂", detail: $"走 {gone.Count} 部 {taken} 城，剩 {remaining}/{total} 城");
        string realm = empire.GetEmpireName();
        string names = string.Join(LM.Get("schism_name_separator"), gone.Take(4).Select(kingdom => kingdom.GetKingdomName()));
        if (gone.Count > 4) names = string.Format(LM.Get("khanate_collapse_more"), names, gone.Count);
        string content = string.Format(LM.Get("khanate_collapse_history"), realm, khan.Name, names, remaining);
        empire.RecordHistory(directContent: content);
        EmpireCraft.Scripts.HelperFunc.TranslateHelper.LogMajor(content, core);
        LogService.LogInfo($"[EmpireCraft][汗国四分五裂] {realm} 新汗{khan.Name}即位，{far}/{total} 城在汗庭控制范围之外，" +
                           $"{string.Join(LM.Get("list_separator"), gone.Select(kingdom => $"{kingdom.GetKingdomName()}({kingdom.cities?.Count ?? 0}城)"))}各自为汗，汗庭剩 {remaining} 城");
        return true;
    }

    public static bool CaliphateSplit(Empire empire) => EmirateSystem.Applies(empire) && CourtSplit(empire, rival: true);

    private static bool CourtSplit(Empire empire, bool rival)
    {
        if (BanEmpire || empire?.data == null || empire.isRekt() || empire.IsArchived() || Twin(empire) != null) return false;
        Kingdom core = empire.CoreKingdom;
        City capital = core?.capital;
        PersonView khan = empire.EmperorPerson;
        if (capital == null || !khan.Exists) return false;
        double since = empire.data.partition_time;
        if (since >= 0d && Date.getYearsSince(since) < CooldownYears || UpheavalGuard.Blocked(empire, out _)) return false;
        int total = 0, far = 0;
        var remote = new List<Kingdom>();
        foreach (Kingdom kingdom in empire.kingdoms_list.ToList())
        {
            if (kingdom?.data == null || kingdom.isRekt() || kingdom.cities == null) continue;
            if (kingdom == core)
            {
                foreach (City city in core.cities.ToList())
                {
                    total++;
                    if (city != capital && AdministrativeControlSystem.BeyondCourt(core, city)) far++;
                }
                continue;
            }
            total += kingdom.cities.Count;
            if (kingdom.capital == null || !AdministrativeControlSystem.BeyondCourt(core, kingdom.capital)) continue;
            far += kingdom.cities.Count;
            remote.Add(kingdom);
        }
        if (total < KhanSplitMinCities || far < total * KhanSplitShare) return false;
        Actor ruler = null;
        City seat = null;
        Plan plan = null;
        Kingdom ownKingdom = null;
        bool fresh = false;
        // 远方最大的兀鲁思之主(埃米尔、苏丹)就地称汗(另立哈里发)；架空哈里发的苏丹本人不在此列
        Kingdom regentSeat = rival ? MilitaryRegency.Regent(empire)?.kingdom : null;
        foreach (Kingdom member in remote.OrderByDescending(member => member.cities.Count).ThenByDescending(Might))
        {
            PersonView lordPerson = member.RulerPerson();
            if (!lordPerson.Alive || !lordPerson.Adult || member == regentSeat || member.IsFactionRebelling() ||
                member.IsLocalRebelling()) continue;
            Plan candidate = Divide(empire, capital, member.capital);
            if (candidate.Share < KhanSplitMin || candidate.Share > KhanSplitMax) continue;
            // 就地称汗要他本人出面：纯数据君主这时才落成(见 KingdomRulerSummon)，分立不成照 fresh 并回
            Actor lord = KingdomRulerSummon.Take(member, null, out fresh);
            if (lord == null) continue;
            (ruler, seat, plan, ownKingdom) = (lord, member.capital, candidate, member);
            break;
        }
        if (ruler == null)
        {
            seat = FarSeat(empire, capital.city_center, KhanSplitMin, KhanSplitMax, out plan);
            ruler = seat == null ? null : PickRoyal(empire, khan, preferYoung: false, out fresh);
        }
        if (ruler == null || seat == null || plan == null) return false;
        string khanName = khan.Name, seatName = seat.GetCityName();
        // 另立的哈里发以自己的国号立国，原朝不改名
        string ownName = rival ? ownKingdom?.EnsureKingdomCoreName() : null;
        bool renamed = !string.IsNullOrWhiteSpace(ownName);
        int before = UpheavalGuard.Cities(empire);
        Empire twin = Split(empire, ruler, seat, plan, rival ? KindMinister : KindWill, PrinceStruggleSystem.NotePartition,
            renamed ? ownName : empire.data.core_name, renameSource: !rival, ownKingdom);
        if (twin == null)
        {
            PersonRef.Release(ruler, fresh);
            return false;
        }
        // 另立哈里发记在自立的埃米尔身上(量刑天平的叛逆砝码)；汗国东西分立是兄弟之国，不记
        if (rival && ownKingdom != null) EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.NoteDefiance(ruler, true);
        if (renamed)
        {
            twin.data.directPre = "";
            twin.SetEmpireName(ownName);
        }
        int moved = before - UpheavalGuard.Cities(empire);
        if (rival)
        {
            empire.data.partition_amity = twin.data.partition_amity = false;
            ImperialLegitimacyChallengeService.DeclareDynasticRivals(twin, empire, war: false);
            UpheavalGuard.Mark(empire, "哈里发并立", detail: $"分走 {moved} 城");
        }
        else
        {
            empire.data.partition_amity = twin.data.partition_amity = true;
            UpheavalGuard.Mark(empire, "大汗东西分立", detail: $"分走 {moved} 城");
        }
        Publish(empire, twin, string.Format(LM.Get(rival ? DynastyNaming.CultureVariant(empire.CoreKingdom, "partition_caliphate_history") ?? "partition_caliphate_history" : "partition_khanate_history"), khanName,
            ruler.getName(), seatName, empire.GetEmpireFullName(), twin.GetEmpireFullName()), khan);
        LogService.LogInfo($"[EmpireCraft][{(rival ? "哈里发并立" : "大汗分立")}] {empire.GetEmpireFullName()} 新君{khanName}即位，" +
                           $"{far}/{total} 城在都城控制范围之外，{ruler.getName()} 据 {seatName} 另立为 {twin.GetEmpireFullName()}(分走 {moved} 城)");
        return true;
    }

    #endregion

    #region 每年、每月(RoyalHouseSystem.Tick)

    public static void Yearly(Empire empire)
    {
        if (empire?.data == null || empire.isRekt() || empire.IsArchived()) return;
        Empire twin = Twin(empire);
        if (twin == null)
        {
            if (empire.data.partition_twin_id > 0)
            {
                empire.data.partition_twin_id = -1L;
                empire.data.partition_amity = false;
            }
        }
        else if (empire.data.partition_amity) CheckAmity(empire, twin);
        TryWill(empire);
        TryMinister(empire);
    }

    public static void Monthly()
    {
        if (Restorations.Count == 0 || World.world == null) return;
        foreach (var pair in Restorations.ToList())
        {
            if (Date.getMonthsSince(pair.Value.at) < PendingMonths) continue;
            Restorations.Remove(pair.Key);
            try
            {
                Restore(ModClass.EMPIRE_MANAGER?.get(pair.Key), pair.Value.clan, pair.Value.name, pair.Value.legacy);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][分裂] 宗室另立失败: {exception}");
            }
        }
    }

    #endregion

    #region ① 遗诏分治

    // 皇帝在世时诏分天下是罗马一线的做法；华夏等只有权臣分立、宗室另立(见 TryMinister、Restore)，游牧碎裂、哈里发并立另有自己的
    private static bool PartitionsByWill(Empire empire) => RealmNamingSystem.IsWestern(empire.CoreKingdom);

    private static void TryWill(Empire empire)
    {
        if (!Eligible(empire) || !PartitionsByWill(empire)) return;
        // 皇帝按人认(纯数据皇帝没有实体，见 KingdomRulers)
        PersonView emperor = empire.EmperorPerson;
        Kingdom core = empire.CoreKingdom;
        if (!emperor.Alive || !emperor.Adult || emperor.Age < WillMinAge ||
            empire.data.is_been_controlled) return;
        List<City> cities = Cities(empire);
        if (cities.Count < WillMinCities) return;
        float span = Span(cities, out _);
        float mapSize = Mathf.Max(MapBox.width, MapBox.height);
        if (mapSize <= 0f || span < mapSize * WillSpanShare) return;
        bool allowFemale = PersonalUnionService.AllowsFemaleSuccession(core);
        bool Fit(Actor child) => child?.data != null && !child.isRekt() && child.isAlive() && child.isAdult() &&
                                 (allowFemale || child.isSexMale()) && !child.IsEmperorPerson() && RealmOf(child.kingdom) == empire;
        // 皇子连族谱里的虚拟族人一起数(纯净地图下皇子多不在地图上；以前只数地图上的儿子，几乎永远凑不够两个，
        // 罗马这样的大帝国从没遗诏分治过)。虚拟皇子按族谱判(成年、所在的城属本帝国)、不落成，
        // 掷中了只落成真去另立的那一位(2026-12-01 第 5 期：以前掷中就全部落成，不到两人直接返回，用不上的都留在地图上)
        PersonalClanIdentity emperorIdentity = emperor.Identity;
        List<PersonalClanIdentity> virtualSons = emperorIdentity == null ? new List<PersonalClanIdentity>()
            : SpecificClanManager.getChildren(emperorIdentity).Select(pair => pair.Item2)
                .Where(person => person != null && person.is_alive && person.is_virtual &&
                                 (person._actor == null || person._actor.isRekt()) && person.age >= 18 &&
                                 (allowFemale || person.sex == ActorSex.Male) && !RealisticAgeSystem.Overdue(person) &&
                                 RealmOf(KinRoster.KingdomOf(person)) == empire)
                .Distinct().ToList();
        // 地图上的皇子：皇帝有实体的照原版亲子；没有实体的看族谱上有实体的子女
        IEnumerable<Actor> onMap = emperor.Body != null ? emperor.Body.getChildren(false) ?? Enumerable.Empty<Actor>()
            : emperorIdentity == null ? Enumerable.Empty<Actor>()
            : SpecificClanManager.getChildren(emperorIdentity).Select(pair => pair.Item2)
                .Where(person => person != null && person.is_alive && !person.is_virtual).Select(person => person._actor).Distinct();
        List<Actor> sons = onMap.Where(Fit).ToList();
        if (sons.Count + virtualSons.Count < 2) return;
        // 游牧不遗诏分治(用户 2026-11-18 "理论上游牧是碎一地而不是东西南北分裂")：汗国碎裂见 KhanateSplit
        if (NomadCycleSystem.IsKhanate(empire)) return;
        float chance = WillBaseChance;
        // 各政体的倍数读政体配置(partition_chance_factor)：律令 ×0.5、游牧 ×1.25(大汗死时已按兀鲁思分封，
        // 见 EnfeoffmentHelper.UlusPartition)、封建 ×1.5，其余 ×1
        chance *= RegimeManager.GetTemplate(core.GetRegime()?.type)?.partition_chance_factor ?? 1f;
        if (cities.Count >= 24) chance *= 1.5f;
        if (span >= mapSize * 0.45f) chance *= 1.5f;
        // 分裂集中在动荡、末世(用户 2026-10-17 选"以天命为准"：治世少分)
        chance *= PhaseFactor(core);
        // 积弊越重越容易分(六弊平均 50 时翻倍)；元首制没有权臣分立、绝嗣裂土那几条出路，分治再加一倍
        // (玩家反馈 2026-11-22 "罗马系国家太容易大一统"：罗马这样的大帝国几乎不分)
        chance *= 1f + MaladySystem.Average(empire) / 50f;
        if (empire.IsPrincipate()) chance *= 2f;
        chance *= RulerQualitySystem.Of(emperor) switch
        {
            RulerQualitySystem.Grade.Wise => 0.5f,
            RulerQualitySystem.Grade.Weak or RulerQualitySystem.Grade.Fatuous => 1.5f,
            _ => 1f
        };
        if (UnityEngine.Random.value >= chance) return;
        // 储君按人认(立储不落成，没有实体的也算)：不分出去，遗诏里写他的名字；没有储君的以年长的皇子为嗣(连虚拟皇子一起比)
        PersonView heir = core.GetHeirPerson();
        if (!heir.Alive)
            heir = sons.Select(PersonView.Of).Concat(virtualSons.Select(PersonView.Of)).OrderByDescending(son => son.Age).First();
        bool IsHeir(PersonView son) => heir.Identity != null && son.Identity != null ? son.Identity.id == heir.Identity.id
            : heir.Body != null && son.Body == heir.Body;

        City capital = core.capital;
        Actor ruler = null;
        City seat = null;
        Plan plan = null;
        Kingdom ownKingdom = null;
        bool fresh = false;
        // 受封在远方的皇子以自己的封国称帝(封国之君按人认：纯数据君主这时才落成，见 KingdomRulerSummon)
        foreach (PersonView son in sons.Select(PersonView.Of).Concat(virtualSons.Select(PersonView.Of)).Where(son => !IsHeir(son))
                     .OrderByDescending(son => son.Renown))
        {
            Kingdom fief = KingdomRulers.RealmOf(son);
            if (fief?.capital == null || fief.GetEmpire() != empire || fief == core) continue;
            Plan candidate = Divide(empire, capital, fief.capital);
            if (candidate.Share < 0.25f || candidate.Share > 0.6f) continue;
            Actor lord = son.Body ?? KingdomRulerSummon.Take(fief, Fit, out fresh);
            if (lord == null) continue;
            (ruler, seat, plan, ownKingdom) = (lord, fief.capital, candidate, fief);
            break;
        }
        if (ruler == null)
        {
            // 出镇远方：先定落脚的城，再按名望挑皇子；挑中的是虚拟族人这才落成复核，不合格的当场并回人口、换下一位
            seat = FarSeat(empire, capital.city_center, 0.25f, 0.6f, out plan);
            if (seat == null || plan == null) return;
            int tries = 0;
            foreach (PersonView son in sons.Where(son => !son.IsRulerPerson()).Select(PersonView.Of)
                         .Concat(virtualSons.Select(PersonView.Of)).Where(son => !IsHeir(son) && !son.IsKing)
                         .OrderByDescending(son => son.Renown))
            {
                if (son.Body != null)
                {
                    ruler = son.Body;
                    break;
                }
                if (tries++ >= 3) continue;
                ruler = PersonRef.Take(son.Identity, Fit, out fresh);
                if (ruler != null) break;
            }
        }
        if (ruler == null || seat == null || plan == null) return;
        string emperorName = emperor.Name, heirName = heir.Name, seatName = seat.GetCityName();
        Empire twin = Split(empire, ruler, seat, plan, KindWill, PrinceStruggleSystem.NotePartition, empire.data.core_name,
            renameSource: true, ownKingdom);
        if (twin == null)
        {
            PersonRef.Release(ruler, fresh);
            return;
        }
        empire.data.partition_amity = twin.data.partition_amity = true;
        Publish(empire, twin, string.Format(LM.Get("partition_will_history"), emperorName, heirName, ruler.getName(), seatName,
            empire.GetEmpireFullName(), twin.GetEmpireFullName()), emperor);
    }

    // 兄弟之国到期(四十年)，或一方已被外姓篡夺：情谊渐疏，互争正统
    private static void CheckAmity(Empire empire, Empire twin)
    {
        bool expired = empire.data.partition_time >= 0d && Date.getYearsSince(empire.data.partition_time) >= AmityYears;
        bool sameHouse = SpecificClanManager.SameLineage(empire.EmpireSpecificClan, twin.EmpireSpecificClan);
        if (!expired && sameHouse) return;
        empire.data.partition_amity = twin.data.partition_amity = false;
        Empire claimant = empire.data.partition_claimant ? empire : twin;
        Empire incumbent = claimant == empire ? twin : empire;
        ImperialLegitimacyChallengeService.DeclareDynasticRivals(claimant, incumbent, war: false);
        Publish(empire, twin, string.Format(LM.Get("partition_amity_end_history"), empire.GetEmpireFullName(),
            twin.GetEmpireFullName()), null);
    }

    // 兄弟之国遭外敌攻打：另一朝出兵相助(WarPatch.new_war)
    public static void OnWarStarted(War war)
    {
        Kingdom defender = war?.main_defender, attacker = war?.main_attacker;
        Empire realm = RealmOf(defender);
        if (realm == null || !realm.data.partition_amity) return;
        Empire twin = Twin(realm);
        Kingdom ally = twin?.CoreKingdom;
        if (ally == null || ally.isRekt() || RealmOf(attacker) == twin || RealmOf(attacker) == realm ||
            war.hasKingdom(ally) || ally.isInWarWith(attacker)) return;
        war.joinDefenders(ally);
        string text = string.Format(LM.Get("partition_aid_history"), twin.GetEmpireFullName(), realm.GetEmpireFullName());
        twin.RecordHistory(directContent: text);
        TranslateHelper.LogEventOnly(text, ally);
    }

    #endregion

    #region ② 权臣分立

    private static void TryMinister(Empire empire)
    {
        if (!Eligible(empire)) return;
        // 皇帝按人认(纯数据皇帝没有实体，真要出奔另立时才落成，见 KingdomRulers、KingdomRulerSummon)
        PersonView emperor = empire.EmperorPerson;
        // 权臣按人认(纯净地图下多半没有实体；反杀、废立不落成，宗室无人可立要他据京称帝时才落成，见 Depose)
        PersonView minister = CourtSystem.MinisterPerson(empire);
        Kingdom core = empire.CoreKingdom;
        if (!emperor.Alive || !minister.Alive ||
            !empire.data.is_been_controlled && empire.data.powerful_minister_progress < 50) return;
        List<City> cities = Cities(empire);
        if (cities.Count < 8) return;
        float span = Span(cities, out _);
        float total = empire.kingdoms_list.Sum(Might);
        City capital = core.capital;
        FixedFaction ministerFaction = FactionPeople.FactionOf(minister);
        // 强藩：远方、兵多(或带兵的统帅、节度使、都护、世袭的埃米尔)、不与权臣同派的成员国君主；
        // 苏丹挟制哈里发时，远方世袭的埃米尔也会拥立宗室另立一朝(见 EmirateSystem)
        // (成员国君主按人认，纯数据君主没有实体也算)
        bool Strong(Kingdom kingdom)
        {
            if (kingdom == null || kingdom.isRekt() || kingdom == core || kingdom.capital == null) return false;
            PersonView lord = kingdom.RulerPerson();
            if (!lord.Alive || !lord.Adult || lord.Id == minister.Id ||
                ministerFaction != null && FactionPeople.FactionOf(lord, empire) == ministerFaction) return false;
            return Vector2.Distance(kingdom.capital.city_center, capital.city_center) >= span * StrongmanDistanceShare &&
                   (Might(kingdom) >= total * StrongmanMightShare || CorpsSystem.IsGeneral(lord) ||
                    kingdom.GetKingdomType() is KingdomType.LvLing_jiedushi or KingdomType.LvLing_duhufu ||
                    EmirateSystem.IsHereditaryEmir(empire, kingdom));
        }
        Kingdom bastion = empire.kingdoms_list.Where(Strong).OrderByDescending(Might).FirstOrDefault();
        if (bastion == null || UnityEngine.Random.value >= MinisterChance * PhaseFactor(core)) return;
        Plan plan = Divide(empire, capital, bastion.capital);
        if (plan.Share < 0.15f || plan.Share > 0.7f) return;
        PersonView strongman = bastion.RulerPerson();
        City seat = bastion.capital;
        bool flee = emperor.Age >= FleeMinAge && UnityEngine.Random.value < 0.5f;
        if (flee)
        {
            switch (FleeOutcome(empire, emperor))
            {
                case Flee.Counter:
                    Counter(empire, emperor, minister);
                    return;
                case Flee.Deposed:
                    Depose(empire, emperor, minister);
                    return;
            }
            // 皇帝出奔：权臣先在京城另立宗室幼主，皇帝在强藩处另立朝廷
            Actor puppet = PickRoyal(empire, emperor, preferYoung: true, out _);
            if (puppet != null)
            {
                string emperorName = emperor.Name;
                bool pliable = RulerQualitySystem.Of(emperor) is RulerQualitySystem.Grade.Weak or RulerQualitySystem.Grade.Fatuous;
                // 皇帝本人出奔另立：纯数据皇帝趁还在位这时落成(离了位就认不出了)，另立不成并回人口
                Actor fled = KingdomRulerSummon.Take(empire, null, out bool fledFresh);
                if (fled == null) return;
                KingdomRulers.Vacate(core);
                Install(empire, puppet, PrinceStruggleSystem.NoteEnthroned);
                Empire twin = Split(empire, fled, seat, plan, KindMinister, PrinceStruggleSystem.NoteFled,
                    empire.data.core_name, renameSource: true);
                if (twin == null) PersonRef.Release(fled, fledFresh);
                if (twin != null)
                {
                    AfterMinisterSplit(empire, twin, strongman, fled, pliable ? ControlledProgress : HostProgress);
                    Publish(empire, twin, string.Format(LM.Get("partition_flee_history"), emperorName, minister.Name,
                        seat.GetCityName(), strongman.Name, puppet.getName(), empire.GetEmpireFullName(),
                        twin.GetEmpireFullName()), fled);
                }
                return;
            }
        }
        // 强藩拥立：在自己的地盘立一位宗室为帝
        Actor royal = PickRoyal(empire, emperor, preferYoung: true, out bool royalFresh);
        if (royal == null) return;
        Empire rival = Split(empire, royal, seat, plan, KindMinister, PrinceStruggleSystem.NoteRaised,
            empire.data.core_name, renameSource: true);
        if (rival == null)
        {
            PersonRef.Release(royal, royalFresh);
            return;
        }
        // 强藩拥立另立朝廷记在强藩之主身上(量刑天平的叛逆砝码)；迎皇帝出奔的不记
        // (纯数据君主没有实体，直接记在族谱身份上，同 NoteDefiance)
        EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.NoteDefiance(strongman, true);
        AfterMinisterSplit(empire, rival, strongman, royal, ControlledProgress);
        Publish(empire, rival, string.Format(LM.Get("partition_raise_history"), strongman.Name, seat.GetCityName(),
            royal.getName(), minister.Name, empire.GetEmpireFullName(), rival.GetEmpireFullName()), royal);
    }

    // 强藩把持新朝(权臣)；两朝互争正统、开战
    private const int FleeMinAge = 20, ControlledProgress = 75, HostProgress = 30;

    private enum Flee { Escaped, Counter, Deposed }

    // 出奔的结局：成功出奔四成、反杀权臣三成、事泄被废三成；明君更能反杀，庸弱昏聩更易被废，权臣挟制已深的更易被废
    private static Flee FleeOutcome(Empire empire, PersonView emperor)
    {
        float escaped = 0.4f, counter = 0.3f, deposed = 0.3f;
        switch (RulerQualitySystem.Of(emperor))
        {
            case RulerQualitySystem.Grade.Wise:
                counter += 0.2f;
                break;
            case RulerQualitySystem.Grade.Weak:
            case RulerQualitySystem.Grade.Fatuous:
                deposed += 0.2f;
                counter = Mathf.Max(0.05f, counter - 0.15f);
                break;
        }
        if (empire.data.is_been_controlled) deposed += 0.1f;
        float roll = UnityEngine.Random.value * (escaped + counter + deposed);
        return roll < escaped ? Flee.Escaped : roll < escaped + counter ? Flee.Counter : Flee.Deposed;
    }

    // 反杀：皇帝与近臣谋诛权臣，抄没家产，亲政
    private static void Counter(Empire empire, PersonView emperor, PersonView minister)
    {
        Kingdom core = empire.CoreKingdom;
        string ministerName = minister.Name;
        int fortune = FactionPeople.Confiscate(minister);
        if (fortune > 0) core.AddMoney(fortune, TreasuryCategory.RecoveredFunds);
        empire.ResetPowerfulMinister();
        empire.AddMandate(5);
        string text = string.Format(LM.Get("partition_counter_history"), emperor.Name, ministerName);
        emperor.Note(text, relatedActorId: minister.Id);
        minister.Note(text, relatedActorId: emperor.Id);
        FactionPeople.Execute(minister, BiographySystem.Format("death_cause_executed_by", emperor.Name), emperor,
            destroy: true, countDeath: false);
        empire.RecordHistory(directContent: text, actorId: emperor.Id);
        TranslateHelper.LogEventMessage(text, core);
    }

    // 事泄被废：权臣废帝，另立宗室幼主；宗室无人可立就天下散伙(见 InterregnumSystem)
    private static void Depose(Empire empire, PersonView emperor, PersonView minister)
    {
        Kingdom core = empire.CoreKingdom;
        string emperorName = emperor.Name, ministerName = minister.Name;
        Actor puppet = PickRoyal(empire, emperor, preferYoung: true, out _);
        // 宗室一个可立的都没有：先从远支记一位宗亲入谱再挑(同继承，见 EmpireCraftKingdomBehCheckHeir.EnsureKinsman)
        if (puppet == null && emperor.Identity != null)
        {
            EmpireCraftKingdomBehCheckHeir.EnsureKinsman(core, emperor.Identity, force: true);
            puppet = PickRoyal(empire, emperor, preferYoung: true, out _);
        }
        if (puppet == null)
        {
            // 宗室无人可立：权臣据京称帝，这时才落成(见 Empire.TakePowerfulMinister)
            Actor seizer = minister.Body ?? empire.TakePowerfulMinister();
            if (seizer != null)
                InterregnumSystem.TryFracture(empire, emperor.Identity, seizer,
                    string.Format(LM.Get("interregnum_deposed_opening"), emperorName, ministerName));
            return;
        }
        KingdomRulers.Vacate(core);
        Install(empire, puppet, PrinceStruggleSystem.NoteEnthroned);
        empire.data.powerful_minister_progress = Mathf.Max(empire.data.powerful_minister_progress, ControlledProgress);
        empire.data.powerful_minister_emperor_id = puppet.id;
        empire.data.is_been_controlled = true;
        string text = string.Format(LM.Get("partition_deposed_history"), emperorName, ministerName, puppet.getName());
        emperor.Note(text, relatedActorId: minister.Id);
        puppet.RecordPersonalHistory(text, relatedActorId: minister.Id);
        empire.RecordHistory(directContent: text, actorId: puppet.id);
        TranslateHelper.LogEventMessage(text, core);
    }

    // 霸府时局(见 HegemonCourt)：patron 奉一位宗室为帝，members 随入那一朝；宗室取自 source 眼下的皇家。不割城给天子
    // (用户 2026-12-18 "不分割城, 直接让天子坐镇自己的首都")：立国要有一座城，借一座(有别的城就不动都城)，立好当场还给 patron，
    // 新天子坐镇他的都城(见 HegemonCourt.ReturnSeat)。另一朝还在、宗室无人可立的返回空
    public static Empire RaiseRoyal(Empire source, Kingdom patron, List<Kingdom> members, bool renameSource, out Actor royal)
    {
        royal = null;
        if (BanEmpire || HegemonCourt.SeatOf(source) == null || Twin(source) != null || patron?.capital?.data == null) return null;
        City throne = patron.capital;
        City seat = patron.cities.Where(city => city?.data != null && !city.isRekt() && city != throne)
            .OrderByDescending(city => city.getPopulationPeople()).FirstOrDefault() ?? throne;
        royal = PickRoyal(source, source.EmperorPerson, preferYoung: true, out bool fresh);
        if (royal == null) return null;
        Empire twin = Split(source, royal, seat, new Plan { Members = members.Where(member => member != source.CoreKingdom).Distinct().ToList() },
            KindMinister, PrinceStruggleSystem.NoteRaised, source.data.core_name, renameSource);
        HegemonCourt.ReturnSeat(twin, patron, seat, throne);
        if (twin == null) PersonRef.Release(royal, fresh);
        else EmpireCraft.Scripts.GeneralSystems.EmpireLaw.EmpireLawSystem.NoteDefiance(patron.RulerPerson(), true);
        return twin;
    }

    // 谋诛当权军府事泄：废帝、另立幼主；宗室无人可立就作罢(天下不因此散伙，见 HegemonCourt)
    public static bool DeposeFor(Empire empire, PersonView minister)
    {
        PersonView emperor = empire.EmperorPerson;
        if (emperor.Identity == null) return false;
        Actor puppet = PickRoyal(empire, emperor, preferYoung: true, out bool fresh);
        if (puppet == null) return false;
        PersonRef.Release(puppet, fresh);
        Depose(empire, emperor, minister);
        return true;
    }

    private static void AfterMinisterSplit(Empire source, Empire twin, PersonView strongman, Actor ruler, int control)
    {
        if (strongman.Alive)
        {
            twin.data.powerful_minister_id = strongman.Id;
            twin.data.powerful_minister_progress = control;
            twin.data.powerful_minister_emperor_id = ruler?.id ?? -1L;
            twin.data.last_powerful_minister_timestamp = World.world.getCurWorldTime();
            twin.data.is_been_controlled = control >= ControlledProgress;
        }
        ImperialLegitimacyChallengeService.DeclareDynasticRivals(twin, source, war: true);
    }

    // 宗室里挑一位(权臣、强藩要立的多是年少的)，从族谱落成实体。fresh 为真是为这件事刚落成的虚拟族人——
    // 另立没成(Split 失败)要当场并回人口(见 PersonRef.Release)
    private static Actor PickRoyal(Empire empire, PersonView emperor, bool preferYoung, out bool fresh)
    {
        fresh = false;
        PersonalClanIdentity parent = emperor.Identity;
        if (parent == null) return null;
        var pool = EmpireCraftKingdomBehCheckHeir.CollateralPool(empire.CoreKingdom, parent);
        // 先挑京城里现成的宗室(实体)，再挑年幼的；不随手从族谱里拉出一位成年皇叔
        IEnumerable<PersonalClanIdentity> ordered = (preferYoung
                ? pool.OrderByDescending(item => !item.person.is_virtual && item.person._actor?.data != null &&
                                                 item.person._actor.city == empire.CoreKingdom.capital)
                    .ThenByDescending(item => item.person.age >= 5 && item.person.age < 16)
                    .ThenBy(item => item.kinship).ThenBy(item => Mathf.Abs(item.person.age - 10))
                : pool.OrderBy(item => item.kinship).ThenByDescending(item => item.person.age >= 18).ThenByDescending(item => item.person.age))
            .Select(item => item.person);
        Actor reigning = emperor.Body;
        return RealizeTracked(ordered, actor => actor?.data != null && actor.isAlive() && actor != reigning &&
                                               actor.GetPersonalIdentity() != parent && !actor.IsRulerPerson(), out fresh);
    }

    // 按顺序落成第一个合格的(VirtualGenealogySystem.RealizeFirst，不合格的当场并回人口)；fresh 为真表示挑中的原是虚拟族人
    private static Actor RealizeTracked(IEnumerable<PersonalClanIdentity> people, Func<Actor, bool> accept, out bool fresh)
    {
        List<PersonalClanIdentity> list = people.ToList();
        var virtualIds = new HashSet<long>(list.Where(person => person != null && person.is_virtual).Select(person => person.id));
        Actor actor = VirtualGenealogySystem.RealizeFirst(list, accept);
        fresh = actor != null && virtualIds.Contains(actor.GetPersonalIdentity()?.id ?? -1L);
        return actor;
    }

    private static void Install(Empire empire, Actor successor, string note)
    {
        Kingdom core = empire.CoreKingdom;
        PrinceStruggleSystem.Note(core, successor, note);
        CityLeaderSummon.StepDown(successor);
        successor.removeFromArmy();
        OfficeObject office = core.GetOffice();
        if (office != null)
        {
            office.meta_object = core;
            office.SetActor(successor);
        }
        if (!KingdomRulers.IsRulerOf(PersonView.Of(successor), core)) KingdomRulers.Appoint(core, successor);
    }

    #endregion

    #region ③ 宗室另立(篡位后)

    // 外姓篡位时由 Empire.NewEmperor 调用：按原来的法统定先朝宗室起兵的可能，下个月起事
    public static void QueueRestoration(Empire empire, SpecificClan previousClan, string previousName, int mandate,
        bool ministerUsurpation)
    {
        if (empire?.data == null || previousClan == null || World.world == null) return;
        if (TransmigrantSystem.Governs(empire)) return;
        // 权臣篡位减半。同日曾改为与外姓篡位同等(用户 2026-10-21 选"华夏有真乱世"：东晋、南明式的宗室另立)，
        // 玩家随即反馈"帝国容易突然碎一地"，用户选回调：恢复减半
        float chance = Mathf.Clamp01((mandate - 30f) / 60f) * 0.425f * (ministerUsurpation ? 0.5f : 1f);
        if (UnityEngine.Random.value >= chance) return;
        // 篡位前先朝的积弊家底(这时篡位者还没按改朝换代清掉)：另立的一朝按"减半"承接(用户 2026-10-26)
        Restorations[empire.data.id] = (previousClan.id, previousName ?? "", World.world.getCurWorldTime(),
            DynasticCycleSystem.Capture(empire));
    }

    private static void Restore(Empire usurper, long clanId, string oldName, DynasticCycleSystem.Legacy legacy)
    {
        if (BanEmpire || usurper?.data == null || usurper.isRekt() || usurper.IsArchived() || Twin(usurper) != null) return;
        Kingdom core = usurper.CoreKingdom;
        if (UnificationSystem.InGrace(core)) return;
        // 大分裂冷却里、土崩瓦解收束期内不另立(见 UpheavalGuard，用户 2026-10-21 选)：这一回作罢，不再顺延
        if (UpheavalGuard.Blocked(usurper, out string why))
        {
            LogService.LogInfo($"[EmpireCraft][分裂] {usurper.GetEmpireFullName()} 先朝宗室本当另立，{why}，作罢");
            return;
        }
        City capital = core?.capital;
        SpecificClan clan = SpecificClanManager.Get(clanId);
        if (capital == null || clan == null || SpecificClanManager.SameLineage(usurper.EmpireSpecificClan, clan)) return;
        // 宗室诸王按人认(纯数据君主没有实体，看族谱上的宗族，见 KingdomRulers)
        bool Royal(PersonView person) => person.Alive && SpecificClanManager.SameLineage(FactionPeople.ClanOf(person), clan);
        // 已经叛离篡位者的宗室诸王：最强的一位以自己的王国称帝，其余归附
        List<Kingdom> princes = World.world.kingdoms.list
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom.capital != null && !kingdom.IsEmpire() &&
                              !kingdom.IsInEmpire() && Royal(kingdom.RulerPerson()))
            .ToList();
        Kingdom leader = princes.OrderByDescending(Might).FirstOrDefault();
        Actor claimant;
        City seat;
        Plan plan;
        bool fresh = false;
        if (leader != null)
        {
            // 要他本人出面称帝：纯数据君主这时才落成(见 KingdomRulerSummon)
            claimant = KingdomRulerSummon.Take(leader, null, out fresh);
            seat = leader.capital;
            plan = Divide(usurper, capital, seat);
            if (plan.Share > 0.5f) plan = new Plan();
        }
        else
        {
            seat = FarSeat(usurper, capital.city_center, 0.15f, 0.5f, out plan);
            EmpireCraftHistory lastReign = usurper.data.history?.LastOrDefault(history =>
                history != null && history.id > 0 && history.royal_surname == clan.name);
            PersonalClanIdentity last = lastReign == null ? null
                : SpecificClanManager._actorToPersonLookup.TryGetValue(lastReign.id, out var identity) ? identity : null;
            IEnumerable<PersonalClanIdentity> pool = last != null
                ? EmpireCraftKingdomBehCheckHeir.CollateralPool(core, last).OrderBy(item => item.kinship)
                    .ThenByDescending(item => item.person.age >= 18).ThenByDescending(item => item.person.age)
                    .Select(item => item.person)
                : clan.SnapshotPeople().Where(person => person != null && person.is_alive && !RealisticAgeSystem.Overdue(person))
                    .OrderByDescending(person => person.age >= 18).ThenByDescending(person => person.age);
            claimant = seat == null ? null : RealizeTracked(pool,
                actor => actor?.data != null && actor.isAlive() && !actor.IsRulerPerson() && actor.isAdult(), out fresh);
        }
        if (claimant == null || seat == null || plan == null)
        {
            PersonRef.Release(claimant, fresh);
            return;
        }
        // 一次至多带走篡位帝国总城数的三分之一(见 Trim)
        int before = UpheavalGuard.Cities(usurper);
        var budget = new UpheavalGuard.Budget(usurper, UpheavalGuard.CapShare);
        if (!Trim(plan, seat, leader, budget))
        {
            LogService.LogInfo($"[EmpireCraft][分裂] {usurper.GetEmpireFullName()} 先朝宗室另立：新都{seat.GetCityName()}已超出一次带走的上限" +
                               $"({budget.Cap}/{budget.Total} 城)，作罢");
            PersonRef.Release(claimant, fresh);
            return;
        }
        string name = string.IsNullOrWhiteSpace(oldName) ? clan.name : oldName;
        Empire loyal = Split(usurper, claimant, seat, plan, KindRestoration, PrinceStruggleSystem.NoteRestoration, name,
            renameSource: false, ownKingdom: leader);
        if (loyal == null)
        {
            PersonRef.Release(claimant, fresh);
            return;
        }
        // 宗室另立(东晋、南宋式)：先朝的王朝积弊、六弊减半，王朝年岁从头算(改朝换代三档之"减半"，用户 2026-10-26)。
        // 以前整份抄走篡位者的(外姓篡位时已清过、权臣篡位时原样)，六弊不带
        if (legacy != null) DynasticCycleSystem.Inherit(loyal, legacy, DynasticCycleSystem.Transition.Halve);
        // 篡位的帝国真丢了城才记为大分裂(宗室诸王都已在帝国外、只是自立称帝的不算)
        if (UpheavalGuard.Cities(usurper) < before) UpheavalGuard.Mark(usurper, "宗室另立", budget);
        foreach (Kingdom prince in princes)
            if (prince != leader && !prince.isRekt() && !prince.IsInEmpire())
                loyal.join(prince, pForce: true, pLegitimacyTransfer: true);
        ImperialLegitimacyChallengeService.DeclareDynasticRivals(loyal, usurper, war: true);
        Publish(usurper, loyal, string.Format(LM.Get("partition_restoration_history"), usurper.EmperorPerson.Name,
            claimant.getName(), seat.GetCityName(), name, loyal.GetEmpireFullName()), claimant);
    }

    // 宗室另立一次带走的城不超过篡位帝国总城数(含成员)的三分之一(见 UpheavalGuard，用户 2026-10-21 选)：
    // 照划分的远近，离新都近的先走(成员国整国、京畿逐城)，下一处放进来就超过上限时就停。
    // 新都本是帝国的城(不是叛离在外的宗室诸王自带的国)时先算它一座；它都放不下就不另立(返回 false)
    private static bool Trim(Plan plan, City seat, Kingdom ownKingdom, UpheavalGuard.Budget budget)
    {
        Vector2 at = seat.city_center;
        if (ownKingdom == null)
        {
            if (!budget.Fits(1)) return false;
            budget.Take(1);
        }
        var parts = new List<(float distance, Kingdom member, City city, int count)>();
        foreach (Kingdom member in plan.Members)
        {
            if (member == null || member.isRekt()) continue;
            City anchor = member.capital ?? member.cities?.FirstOrDefault();
            // 新都所在的成员国：新都那座上面已算过
            int count = (member.cities?.Count ?? 0) - (ownKingdom == null && seat.kingdom == member ? 1 : 0);
            parts.Add((anchor == null ? 0f : (anchor.city_center - at).sqrMagnitude, member, null, Mathf.Max(0, count)));
        }
        foreach (City city in plan.CoreCities)
            if (city?.data != null && city != seat) parts.Add(((city.city_center - at).sqrMagnitude, null, city, 1));
        var members = new List<Kingdom>();
        var coreCities = new List<City>();
        foreach (var part in parts.OrderBy(item => item.distance))
        {
            if (!budget.Fits(part.count)) break;
            budget.Take(part.count);
            if (part.member != null) members.Add(part.member);
            else coreCities.Add(part.city);
        }
        plan.Members = members;
        plan.CoreCities = coreCities;
        return true;
    }

    #endregion

    #region 武家另立(幕府的南北朝)

    public const string KindShogunate = "shogunate";

    // 武士拥立皇族另一位、在离京城远的一头另立一朝(见 ShogunateDramaSystem)：万世一系的帝国不走遗诏分治、权臣分立
    // 那几条(见 Eligible)，这里单开一个口。两朝按都城的相对方位各加方位，立即交战。成了返回新的一朝
    public static Empire SplitRivalCourt(Empire source)
    {
        if (BanEmpire || source?.data == null || source.isRekt() || source.IsArchived() || Twin(source) != null) return null;
        City capital = source.CoreKingdom?.capital;
        PersonView emperor = source.EmperorPerson;
        if (capital == null || !emperor.Exists) return null;
        City seat = FarSeat(source, capital.city_center, 0.25f, 0.6f, out Plan plan);
        bool fresh = false;
        Actor royal = seat == null ? null : PickRoyal(source, emperor, preferYoung: true, out fresh);
        if (royal == null) return null;
        Empire twin = Split(source, royal, seat, plan, KindShogunate, PrinceStruggleSystem.NoteRaised, source.data.core_name,
            renameSource: true);
        if (twin == null)
        {
            PersonRef.Release(royal, fresh);
            return null;
        }
        ImperialLegitimacyChallengeService.DeclareDynasticRivals(twin, source, war: true);
        return twin;
    }

    #endregion

    #region 复归一统

    // 一朝皇族绝嗣、群臣迎立另一朝的皇帝兼承大统(SuccessionCouncilSystem)：并入另一朝
    public static bool CanUnite(Empire vacant, out Empire heir)
    {
        heir = Twin(vacant);
        return heir != null && heir.HasEmperorPerson() &&
               SpecificClanManager.SameLineage(heir.EmpireSpecificClan, vacant.EmpireSpecificClan);
    }

    // historyKey：记史的文案(参数同 partition_reunite_history：{0} 承统的君主、{1} 并入的一朝、{2} 合一后的国号)；
    // major：不论哪国都上屏(幕府说和、南北朝合一，见 ShogunateDramaSystem)
    public static bool Reunite(Empire vacant, Empire heir, string historyKey = "partition_reunite_history", bool major = false)
    {
        if (vacant?.data == null || heir?.data == null || heir.isRekt() || heir.IsArchived()) return false;
        string vacantName = vacant.GetEmpireFullName();
        Kingdom oldCore = vacant.CoreKingdom;
        foreach (Kingdom kingdom in vacant.kingdoms_list.ToList())
            if (kingdom != null && kingdom != oldCore && !kingdom.isRekt())
                heir.join(kingdom, pRecalc: false, pForce: true, pLegitimacyTransfer: true);
        List<City> cities = oldCore?.cities?.ToList() ?? new List<City>();
        if (!vacant.IsArchived()) ModClass.EMPIRE_MANAGER.dissolveEmpire(vacant);
        foreach (City city in cities)
            if (city?.data != null && !city.isRekt() && heir.CoreKingdom != null) city.joinAnotherKingdom(heir.CoreKingdom);
        heir.data.partition_twin_id = -1L;
        heir.data.partition_amity = false;
        heir.data.directPre = "";
        heir.SetEmpireName(heir.data.core_name);
        heir.recalculate();
        string text = string.Format(LM.Get(historyKey), heir.EmperorPerson.Name, vacantName,
            heir.GetEmpireFullName());
        heir.RecordHistory(directContent: text, actorId: heir.EmperorPerson.Id);
        if (major) TranslateHelper.LogMajor(text, heir.CoreKingdom);
        else TranslateHelper.LogEventOnly(text, heir.CoreKingdom);
        World.world.zone_calculator?.dirtyAndClear();
        return true;
    }

    #endregion
}
