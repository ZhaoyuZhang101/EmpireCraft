using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方的版图靠血缘合、靠宣称争(用户 2026-12-10："西方太容易统一""统一尽量按血缘来")。
// 查存档(盛唐世界 482 年)：西方 119 城七成三归两个封建帝国，近五十年易主六十一城，四十四座是天下统一战争打下的，
// 余下多是"实力两倍就开战、三城以内整国吞并"的寻常战争；靠联姻、入继合起来的一起也没有。问答定下：
//   · 西方不打天下统一战争：行封建制的(帝国按核心)不问鼎、不收拾残局，打着的统一中辍(见 UnificationSystem)；
//   · 开战要宣称：血亲宣称(RoyalMarriageSystem.HasClaim)、法理宣称(WarGoalSystem.Claimed)、异教之国三者有一，
//     没有宣称、实力再强也不开战；有血亲宣称的打继承之战(攻下都城兼领王位成共主)，有法理宣称的只收那一块法理里的城，
//     异教之国割接壤的一两座城；不再整国吞并、不再逼为附庸(见 WarGoalSystem.Decide、WarObjective.SetReclaim、WarSettlement.AutoClaim)；
//   · 恶名与反霸同盟：攻占别国的城记恶名，每年衰减；恶名到 CoalitionInfamy，够得着它的西方诸国结成反霸同盟——
//     它打同盟里的一国，其余出兵相援；它要向同盟里的国开战，实力得压过整个同盟；帝国议会对恶名重的皇帝开战多投反对；
//     恶名降到 DissolveInfamy 以下同盟散去；
//   · 共主日久合并：同奉一君满两代(或五十年)、同文化、接壤的几国，不必先行中央集权也能统合成一国
//     (见 EmpireCraftPlotsAddition.CanCombineKingdoms)；
//   · 共主因继承再分：文化不同的小邦，每逢共主更替有三分之一不奉新君、另立本国宗亲(见 EmpireCraftKingdomBehCheckHeir.ForeignRealm)；
//   · 女儿可继承(封建制本来就许)：议婚时西方王室更看重女储君、女王，好让子女兼承两国(见 RoyalMarriageSystem)。
// 2026-12-12 群友"西边大统一"，用户"法理要和血缘强绑定，通过联姻和血缘获得法理宣称去开战，偶尔会有雄主强行打一通
// 但也仅限一代人"，问答定下三条：
//   · 宣称只认血缘：握着法理都城、占了过半、在本帝国法理里都不再算宣称。对一座城有宣称只有两条路——本国君主与那座城的
//     主人(或它的宗主)之君是血亲(联姻生下的后代，见 RoyalMarriageSystem.HasClaim)，或那是失掉不满 ClaimYears 年的旧领地
//     (见 WesternTitles)。WarGoalSystem.Claimed 对西方之国改走 Claimed；
//   · 西方君主国都管：以前只管行封建制的，改了集权就放开、照常打统一战争。现在西方文化(制度线 Roma)的国只要还是
//     君主制都按这套；共和与近代之国不讲血缘，但也不问鼎天下(NoHegemony)；
//   · 雄主：十位君主里出一位(按人定，资质庸弱昏聩荒淫的、幼主不算)，在位时没有宣称也能开战、照常吞并割地；
//     他硬打下来的城记在城上(west_force_*)，他一死，这些城旧主还在的复归旧主，不在的各自复国(YearlyConquests)。
public static partial class WesternRealm
{
    // 攻占一座城记的恶名；收回本方法理的城减半
    public const float InfamyPerCity = 10f, ClaimedInfamyShare = 0.5f;
    // 恶名每年留下的份额(七年左右减半)
    public const float InfamyKeep = 0.9f;
    // 恶名到多少结成反霸同盟、降到多少散去；至少几国才结得成
    public const float CoalitionInfamy = 30f, DissolveInfamy = 12f;
    public const int CoalitionMinMembers = 2;
    // 开战要实力不弱于对方几成(有宣称时)
    public const float ClaimStrength = 0.8f;
    // 共主满几位君主、或多少年算日久
    public const int MatureReigns = 2, MatureYears = 50;
    // 文化不同的小邦每逢共主更替不奉新君的几率(按 1/RejectOneIn)
    public const int RejectOneIn = 3;

    private static int _months;
    private static readonly HashSet<long> JoinedWars = new();
    private static readonly HashSet<(long kingdom, long ruler)> RejectLogged = new();

    public static void ResetWorldState()
    {
        _months = 0;
        HuaxiaClaims.ClearCache();
        _conquerorEndedAt = -1d;
        _conquerorSeated = false;
        JoinedWars.Clear();
        ClaimOpinionCache.Clear();
        RejectLogged.Clear();
    }

    // 一家之主：附庸往上算到宗主，帝国成员算到帝国核心
    private static Kingdom Top(Kingdom kingdom) => EmpireCoreControl.Sovereign(kingdom) ?? kingdom;
    public static Kingdom TopOf(Kingdom kingdom) => Top(kingdom);

    // 血亲宣称：本家之君与那国(或它的宗主)之君是血亲
    public static bool BloodClaim(Kingdom top, Kingdom owner)
    {
        if (!Alive(top) || !Alive(owner)) return false;
        if (RoyalMarriageSystem.HasClaim(top, owner)) return true;
        Kingdom lord = Top(owner);
        return lord != null && lord != owner && lord != top && RoyalMarriageSystem.HasClaim(top, lord);
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    // 雄主：整个西方同时至多一位(用户 2026-12-12 "偶尔出现一个雄主就好了")。上一位身后要隔 conqueror_gap_years 年，
    // 之后每年 1/conqueror_chance_one_in 的机会从够格的君主(conqueror_one_in 位里一位，或开国雄主)里出一位，见 YearlyConquerorSeat；
    // 数值在 WesternRules.json，征战与身后见 WesternRealm.Conqueror.cs
    // 上一位雄主何时身后(国亡了记不到国上时用)
    private static double _conquerorEndedAt = -1d;
    // 上回年结时有没有雄主在位(他的国亡了、被并了，城上国上都记不到，靠它知道这一席刚空出来)
    private static bool _conquerorSeated;

    // 适用西方规矩：本国(帝国按核心、附庸按宗主)行封建制，或是西方文化的君主国(集权了也照旧按血缘)
    public static bool Applies(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return false;
        Kingdom top = Top(kingdom);
        RegimeType? type = top?.GetRegime()?.type;
        if (type == null) return false;
        if (type == RegimeType.Feudalism) return true;
        return RegimeManager.IsMonarchy(type) && !RepublicSystem.IsRepublic(top.GetEmpire()) && RealmNamingSystem.IsWestern(top);
    }

    // 不问鼎天下、不打统一战争：守西方规矩的，加上西方文化的共和与近代之国
    public static bool NoHegemony(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return false;
        return Applies(kingdom) || RealmNamingSystem.IsWestern(Top(kingdom));
    }

    // 君主按族谱身份认(落成、并回会换单位编号，族谱身份不变)；没有族谱身份的为 -1
    private static long RulerKey(Kingdom top)
    {
        PersonView ruler = top.RulerPerson();
        return ruler.Alive && ruler.Identity != null ? ruler.Identity.id : -1L;
    }

    // 雄主在位：守西方规矩的一家之主，眼下的君主就是点中的那位(见 YearlyConquerorSeat)
    public static bool Conqueror(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return false;
        Kingdom top = Top(kingdom);
        if (top == null) return false;
        long seated = top.GetOrCreate().west_conqueror_ruler;
        return seated >= 0 && seated == RulerKey(top) && Applies(top);
    }

    // 够格当雄主的：开国雄主(志在一统，见 WarlordEraSystem.FounderDrive)，或十里挑一、资质不坏的那位
    private static bool ConquerorCandidate(Kingdom top)
    {
        if (!Alive(top) || Top(top) != top || !Applies(top) || PapacySystem.ElectsRuler(top)) return false;
        long key = RulerKey(top);
        if (key < 0 || !Rules.InPrime(top.RulerPerson().Age)) return false;
        if (RulerTraitSystem.FounderReigns(top)) return true;
        if (!IsConquerorKey(key)) return false;
        return RulerQualitySystem.Of(top.RulerPerson()) is RulerQualitySystem.Grade.Average or RulerQualitySystem.Grade.Wise;
    }

    // 守西方规矩、却不是雄主的开国之君不兴"志在一统"之兵(WarlordEraSystem.FounderDrive 用)
    public static bool HoldsFounderBack(Kingdom kingdom) => Alive(kingdom) && Applies(kingdom) && !Conqueror(kingdom);

    // 每年：雄主一席。在位的那位换了君、身故、不再守西方规矩就空出来；空着且离上一位身后满 conqueror_gap_years 年，
    // 每年 1/conqueror_chance_one_in 的机会从够格、且有邻国打得动的里出一位(开国雄主在先，其次城多的)
    private static void YearlyConquerorSeat()
    {
        double now = World.world.getCurWorldTime();
        bool seated = false;
        double ended = _conquerorEndedAt;
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            var data = kingdom.GetOrCreate();
            if (data.west_conqueror_ruler >= 0)
            {
                // 同时只留一位：旧档或并国后多出来的也撤
                if (!seated && Conqueror(kingdom)) seated = true;
                else
                {
                    data.west_conqueror_ruler = -1L;
                    data.west_conqueror_ended = now;
                    FreeSatellites(kingdom, data.west_conqueror_since);
                    data.west_conqueror_since = -1d;
                }
            }
            if (data.west_conqueror_ended > ended) ended = data.west_conqueror_ended;
        }
        // 上回还在位、这回连国都找不到了(亡国、被并)：也从现在起算间隔
        if (!seated && _conquerorSeated) ended = now;
        _conquerorSeated = seated;
        _conquerorEndedAt = ended;
        if (seated) return;
        if (ended >= 0d && Date.getYearsSince(ended) < Rules.conqueror_gap_years) return;
        if (Randy.randomInt(0, Math.Max(1, Rules.conqueror_chance_one_in)) != 0) return;
        Kingdom chosen = World.world.kingdoms.list.Where(ConquerorCandidate)
            .OrderByDescending(RulerTraitSystem.FounderReigns).ThenByDescending(kingdom => kingdom.countCities()).FirstOrDefault(HasPrey);
        if (chosen == null) return;
        chosen.GetOrCreate().west_conqueror_ruler = RulerKey(chosen);
        chosen.GetOrCreate().west_conqueror_since = now;
        _conquerorSeated = true;
        string text = string.Format(LM.Get("west_conqueror_rises"), chosen.GetKingdomName(), chosen.RulerPerson().Name);
        chosen.GetEmpire()?.RecordHistory(directContent: text, kingdomId: chosen.id);
        TranslateHelper.LogEventMessage(text, chosen);
        LogService.LogInfo($"[EmpireCraft][西方] {chosen.GetKingdomName()} {chosen.RulerPerson().Name} 成为雄主");
    }

    private static bool IsConquerorKey(long key) =>
        (unchecked((ulong)key * 0x9E3779B97F4A7C15UL) >> 33) % (ulong)Math.Max(1, Rules.conqueror_one_in) == 0UL;

    // 西方之国的宣称(WarGoalSystem.Claimed 对西方之国走这里)：cities 里不在本方手里、本方有宣称的城——
    // 失掉不满二十年的旧领地，或城的主人(或它的宗主)之君与本国君主是血亲
    internal static List<City> Claimed(Kingdom claimant, IEnumerable<City> cities)
    {
        var result = new List<City>();
        Kingdom realm = FrontSystem.Realm(claimant);
        if (cities == null || realm == null) return result;
        Kingdom top = Top(claimant);
        var kin = new Dictionary<Kingdom, bool>();
        foreach (City city in cities)
        {
            if (city?.data == null || city.isRekt()) continue;
            Kingdom owner = city.kingdom;
            if (owner != null && FrontSystem.Realm(owner) == realm) continue;
            // 立约弃了权的年限内一概不算(见 ClaimRenunciation)
            if (ClaimRenunciation.Binds(claimant, owner)) continue;
            // 宣称账本：手添的算，手否的连血亲、旧领地都不算(见 TitleClaims)
            KingdomTitle title = city.GetTitle();
            if (title != null && !title.isRekt())
            {
                if (TitleClaims.Has(title, realm))
                {
                    result.Add(city);
                    continue;
                }
                if (top != null && TitleClaims.IsDenied(title, top)) continue;
            }
            if (WesternTitles.CountyClaimedBy(city, realm))
            {
                result.Add(city);
                continue;
            }
            if (!Alive(owner) || top == null) continue;
            if (!kin.TryGetValue(owner, out bool blood)) kin[owner] = blood = BloodClaim(top, owner);
            if (blood) result.Add(city);
        }
        return result;
    }

    #region 一代只取一块王国法理

    // 西方之国的君主在位期间只从别家手里取一块王国级法理：打下头一座城就定下是哪一块(KingdomExtraData.west_take_*)，
    // 此后这位君主开战挑目标、定收复之地、战后要价都只认这一块，换了君主重新算。
    // 不在此限：失掉不满二十年的旧领地、手添的宣称(见 TitleClaims)、不属哪块王国法理的城、雄主在位(TakeOnceBindsConqueror)。
    // 血亲继承(扶立兼领、外家入继)不是打下来的，不算。
    public const bool TakeOnceBindsConqueror = false;

    // 这位君主已经取过的那块王国法理(没取过为 -1)
    public static long TakenTitle(Kingdom kingdom)
    {
        Kingdom top = Alive(kingdom) ? Top(kingdom) : null;
        if (top == null) return -1L;
        var data = top.GetOrCreate();
        return data.west_take_title >= 0 && data.west_take_ruler == RulerKey(top) ? data.west_take_title : -1L;
    }

    // 这座城眼下还取不取得(只管西方之国；别的国一律放行)
    public static bool MayTake(Kingdom kingdom, City city)
    {
        if (city?.data == null || !Alive(kingdom) || !Applies(kingdom)) return true;
        long taken = TakenTitle(kingdom);
        if (taken < 0) return true;
        if (!TakeOnceBindsConqueror && Conqueror(kingdom)) return true;
        KingdomTitle title = city.GetTitle();
        if (title == null || title.isRekt() || title.id == taken) return true;
        Kingdom realm = FrontSystem.Realm(kingdom);
        return realm != null && (TitleClaims.Has(title, realm) || WesternTitles.CountyClaimedBy(city, realm));
    }

    // 整国收进来(君主兼领附庸、吞并附庸、议和纳土归附)也算取：这位君主已取过别的法理就不许，许了记在对方都城那块法理上。
    // 以前只管打下城：查理曼剧本里法兰克四十来年靠兼领附庸、议和纳土，从 23% 涨到 34%(用户 2026-12-13 截图"太容易大一统")
    public static bool MayTakeRealm(Kingdom taker, Kingdom subject)
    {
        if (!Alive(taker) || !Alive(subject) || !Applies(taker)) return true;
        if (!TakeOnceBindsConqueror && Conqueror(taker)) return true;
        long taken = TakenTitle(taker);
        return taken < 0 || subject.capital != null && subject.capital.GetTitle()?.id == taken &&
            subject.cities.All(city => city.GetTitle() == null || city.GetTitle().id == taken);
    }

    public static void NoteRealmTaken(Kingdom taker, Kingdom subject, City formerCapital)
    {
        if (!Alive(taker) || !Applies(taker) || formerCapital?.data == null) return;
        NoteTaken(Top(taker), formerCapital);
    }

    // 本方有宣称、眼下也取得的城
    public static List<City> Takeable(Kingdom claimant, IEnumerable<City> cities)
    {
        List<City> claimed = WarGoalSystem.Claimed(claimant, cities);
        if (TakenTitle(claimant) >= 0) claimed.RemoveAll(city => !MayTake(claimant, city));
        return claimed;
    }

    // 打下一座城时记账(OnConquered)：这位君主头一回取别家王国法理里的城，定下是这一块
    private static void NoteTaken(Kingdom taker, City city)
    {
        KingdomTitle title = city.GetTitle();
        if (title == null || title.isRekt() || TakenTitle(taker) >= 0) return;
        long ruler = RulerKey(taker);
        if (ruler < 0) return;
        Kingdom realm = FrontSystem.Realm(taker);
        // 收回旧领地不算取
        if (realm != null && WesternTitles.CountyClaimedBy(city, realm)) return;
        var data = taker.GetOrCreate();
        data.west_take_ruler = ruler;
        data.west_take_title = title.id;
        ClearOpinionCache();
        LogService.LogInfo($"[EmpireCraft][西方] {taker.GetKingdomName()} {taker.RulerPerson().Name} 本代取 {title.data?.name}(自 {city.kingdom?.GetKingdomName()})");
    }

    #endregion

    #region 宣称与开战

    // 法理宣称：对方手里有本方宣称、眼下也取得的城(西方的宣称只认血缘与旧领地，见 Claimed；一代只取一块，见 MayTake)
    public static bool HasDeJureClaim(Kingdom attacker, Kingdom target) =>
        Alive(attacker) && Alive(target) && Takeable(attacker, target.cities).Count > 0;

    // 异教之国
    public static bool Infidel(Kingdom attacker, Kingdom target) =>
        attacker.hasReligion() && target.hasReligion() && attacker.religion != target.religion;

    // 开战的由头：血亲宣称、法理宣称、异教，三者有一
    public static bool HasCasusBelli(Kingdom attacker, Kingdom target) =>
        RoyalMarriageSystem.HasClaim(attacker, target) || HasDeJureClaim(attacker, target) || Infidel(attacker, target);

    // 西方之国能不能向对方开战(FeudalVassalService.CanDeclareExternalWar 与原版挑目标都经这里)：
    // 要有由头、实力不弱于对方八成；对方在针对本国的反霸同盟里，实力还得压过整个同盟
    public static bool MayDeclare(Kingdom attacker, Kingdom target, double ours, double theirs)
    {
        // 和会约定的太平年月里列强互不开战(见 PowerBalance)；雄主不理会
        if (PowerBalance.Truce(attacker, target) && !Conqueror(attacker)) return false;
        if (!HasCasusBelli(attacker, target))
        {
            // 雄主在位：没有由头也打
            if (!Conqueror(attacker) || !Rules.Dares(ours, theirs)) return false;
            // 雄主也受一代一块之限时：对方手里得有那一块里的城
            if (TakeOnceBindsConqueror && TakenTitle(attacker) >= 0 && !target.cities.Any(city => MayTake(attacker, city))) return false;
        }
        else if (ours < theirs * ClaimStrength) return false;
        // 雄主不怕反霸同盟
        if (!Conqueror(attacker) && InCoalitionAgainst(target, attacker) && ours <= CoalitionPower(attacker)) return false;
        return true;
    }

    public static bool MayDeclare(Kingdom attacker, Kingdom target) =>
        MayDeclare(attacker, target, FeudalVassalService.GetWarPower(attacker, false), FeudalVassalService.GetWarPower(target, true));

    // 西方攻方的战争目标(统一战争、圣战改宗另算，见 WarGoalSystem.Decide)：
    // 法理宣称 → 收复(只收一块法理，见 WarObjective.SetReclaim)；血亲宣称 → 扶立(能兼领就升为继承之战)；
    // 异教之国、兵力够 → 割接壤的一两座城；别的只求赔款
    public static WarGoal GoalFor(Kingdom attacker, Kingdom defender, float strength, bool claimed)
    {
        // 血亲宣称在先(宣称的城里也含血亲之国的城，够格打继承之战的不降成只收一块)
        if (!defender.IsEmpire() && RoyalMarriageSystem.HasClaim(attacker, defender) && strength >= ClaimStrength) return WarGoal.扶立;
        if (claimed) return WarGoal.收复;
        if (Infidel(attacker, defender) && strength >= ClaimStrength) return WarGoal.割地;
        return WarGoal.赔款;
    }

    #endregion

    #region 恶名与反霸同盟

    public static float Infamy(Kingdom kingdom)
    {
        Kingdom top = Alive(kingdom) ? Top(kingdom) : null;
        return top == null ? 0f : top.GetOrCreate().west_infamy;
    }

    // 城易主之前调(AdministrativeControlSystem.MarkConquered)：西方之国从别家手里打下一座城，记恶名
    public static void OnConquered(City city, Kingdom receiver)
    {
        if (city?.data == null || PowerBalance.Sharing || !Alive(receiver) || !Applies(receiver)) return;
        Kingdom from = city.kingdom;
        if (!Alive(from)) return;
        Kingdom taker = Top(receiver), loser = Top(from);
        if (taker == null || taker == loser) return;
        // 平叛收回的不算
        if (taker.GetEmpire() is Empire empire && from.HasRebelledAgainst(empire)) return;
        float add = InfamyPerCity;
        bool claimed = WarGoalSystem.Claimed(taker, new[] { city }).Count > 0;
        if (claimed) add *= ClaimedInfamyShare;
        taker.GetOrCreate().west_infamy += add;
        NoteTaken(taker, city);
        // 雄主没有宣称硬打下来的城：记下是哪位君主、从谁手里打的，他身后要还(见 YearlyConquests)
        var mark = city.GetOrCreate();
        if (!claimed && Conqueror(taker))
        {
            mark.west_force_by = taker.id;
            mark.west_force_ruler = RulerKey(taker);
            mark.west_force_from = from.id;
        }
        else ClearForce(mark);
    }

    private static void ClearForce(CityExtension.CityExtraData mark)
    {
        mark.west_force_by = mark.west_force_ruler = mark.west_force_from = -1L;
    }

    // 每年：雄主身后，他没有宣称硬打下来的城旧主还在的复归旧主，不在的(连成片的一起)大片归部将、余下的各自复国；
    // 城已不在他那一家手里的销记
    private static void YearlyConquests()
    {
        Dictionary<Kingdom, List<City>> due = null;
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            var mark = city.GetOrCreate();
            if (mark.west_force_by < 0) continue;
            Kingdom taker = World.world.kingdoms.get(mark.west_force_by);
            if (!Alive(taker) || !Alive(city.kingdom) || Top(city.kingdom) != taker)
            {
                ClearForce(mark);
                continue;
            }
            if (RulerKey(taker) == mark.west_force_ruler) continue;
            due ??= new Dictionary<Kingdom, List<City>>();
            if (!due.TryGetValue(taker, out List<City> list)) due[taker] = list = new List<City>();
            list.Add(city);
        }
        if (due == null) return;
        foreach (var pair in due)
        {
            Kingdom taker = pair.Key;
            int returned = 0, restored = 0;
            var orphans = new List<City>();
            foreach (City city in pair.Value)
            {
                var mark = city.GetOrCreate();
                Kingdom former = World.world.kingdoms.get(mark.west_force_from);
                ClearForce(mark);
                if (city.kingdom?.capital == city) continue;
                if (Alive(former) && Top(former) != taker && FrontSystem.Realm(former) != FrontSystem.Realm(taker))
                {
                    city.joinAnotherKingdom(former);
                    if (city.kingdom == former) returned++;
                }
                else orphans.Add(city);
            }
            // 旧主不在了的：挨着的连成一片，由当地首领复国
            var seen = new HashSet<City>();
            Queue<PersonView> marshals = orphans.Count >= Rules.marshal_cities ? Marshals(taker) : new Queue<PersonView>();
            var partitioned = new List<string>();
            foreach (City seed in orphans)
            {
                if (!seen.Add(seed) || seed.isRekt() || !Alive(seed.kingdom) || Top(seed.kingdom) != taker) continue;
                var cluster = new List<City> { seed };
                for (int i = 0; i < cluster.Count; i++)
                    foreach (City next in (IEnumerable<City>)cluster[i].neighbours_cities ?? Array.Empty<City>())
                        if (next != null && orphans.Contains(next) && next.kingdom == seed.kingdom && seen.Add(next)) cluster.Add(next);
                // 大片的由一位部将据有称王(亚历山大身后诸将分国)；立不成的照旧交当地首领
                if (cluster.Count >= Rules.marshal_cities && marshals.Count > 0)
                {
                    PersonView marshal = marshals.Dequeue();
                    Kingdom successor = AdministrativeControlSystem.ReleaseToLocal(seed.kingdom, cluster, _ => "marshal", out _, marshal);
                    if (successor != null)
                    {
                        partitioned.Add(successor.RulerPerson().Name);
                        continue;
                    }
                }
                if (AdministrativeControlSystem.ReleaseToLocal(seed.kingdom, cluster, _ => "restore", out _) != null) restored += cluster.Count;
            }
            if (partitioned.Count > 0)
            {
                string divided = string.Format(LM.Get("west_conqueror_marshals"), taker.GetKingdomName(), string.Join(LM.Get("list_separator"), partitioned));
                TranslateHelper.LogEventMessage(divided, taker);
                EventRecorder.Record(taker, divided);
                LogService.LogInfo($"[EmpireCraft][西方] {taker.GetKingdomName()} 雄主身后，部将 {partitioned.Count} 人分地称王");
            }
            if (returned + restored == 0) continue;
            string text = string.Format(LM.Get("west_conqueror_died"), taker.GetKingdomName(), returned, restored);
            TranslateHelper.LogEventMessage(text, taker);
            EventRecorder.Record(taker, text);
            LogService.LogInfo($"[EmpireCraft][西方] {taker.GetKingdomName()} 雄主身后，强取之地 {returned} 城复归旧主、{restored} 城复国");
        }
    }

    // target 在针对 aggressor 的反霸同盟里
    public static bool InCoalitionAgainst(Kingdom target, Kingdom aggressor)
    {
        if (!Alive(target) || !Alive(aggressor)) return false;
        Kingdom top = Top(target), foe = Top(aggressor);
        return top != null && foe != null && top.GetOrCreate().west_coalition_against == foe.id;
    }

    public static List<Kingdom> CoalitionAgainst(Kingdom aggressor)
    {
        Kingdom foe = Alive(aggressor) ? Top(aggressor) : null;
        if (foe == null) return new List<Kingdom>();
        return World.world.kingdoms.list.Where(kingdom => Alive(kingdom) && kingdom.GetOrCreate().west_coalition_against == foe.id).ToList();
    }

    public static double CoalitionPower(Kingdom aggressor) =>
        CoalitionAgainst(aggressor).Sum(member => FeudalVassalService.GetWarPower(member, true));

    // 帝国议会对皇帝发起的仗多几分反对(见 HolyRomanSystem.Stance)：恶名越重越不肯，没有宣称的仗再减
    public static float DietReluctance(Kingdom core, Kingdom subject)
    {
        if (!Alive(core) || !Alive(subject) || !Applies(core)) return 0f;
        float score = Math.Min(0.6f, Infamy(core) / 80f);
        if (!HasCasusBelli(core, subject)) score += 0.3f;
        return score;
    }

    private static void YearlyInfamy()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            var data = kingdom.GetOrCreate();
            if (data.west_infamy > 0f)
            {
                data.west_infamy *= InfamyKeep;
                if (data.west_infamy < 0.5f) data.west_infamy = 0f;
            }
        }
        // 散去：针对的国没了、不再是一家之主，或恶名降下来了
        var targets = new Dictionary<long, List<Kingdom>>();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            long against = kingdom.GetOrCreate().west_coalition_against;
            if (against < 0) continue;
            if (!targets.TryGetValue(against, out List<Kingdom> list)) targets[against] = list = new List<Kingdom>();
            list.Add(kingdom);
        }
        foreach (var pair in targets)
        {
            Kingdom foe = World.world.kingdoms.get(pair.Key);
            bool keep = Alive(foe) && Top(foe) == foe && (foe.GetOrCreate().west_infamy >= DissolveInfamy || PowerBalance.Dominant(foe));
            if (keep)
            {
                // 自己成了它的附庸、同一帝国的，退出
                foreach (Kingdom member in pair.Value.Where(member => Top(member) != member || member.IsInSameEmpire(foe)))
                    member.GetOrCreate().west_coalition_against = -1L;
                continue;
            }
            foreach (Kingdom member in pair.Value) member.GetOrCreate().west_coalition_against = -1L;
            if (Alive(foe))
            {
                string text = string.Format(LM.Get("west_coalition_dissolved"), foe.GetKingdomName());
                TranslateHelper.LogEventMessage(text, foe);
                LogService.LogInfo($"[EmpireCraft][西方] 针对 {foe.GetKingdomName()} 的反霸同盟散去(恶名 {foe.GetOrCreate().west_infamy:0})");
            }
        }
        // 结成：恶名到了的西方一家之主，够得着它、跟它没有姻亲同盟这类关系、还没入别的同盟的西方诸国结盟
        foreach (Kingdom foe in World.world.kingdoms.list.ToList())
        {
            if (!Alive(foe) || Top(foe) != foe || !Applies(foe) || foe.GetOrCreate().west_infamy < CoalitionInfamy && !PowerBalance.Dominant(foe)) continue;
            // 只是独大、恶名没到的，只有别的列强联手
            bool peers = foe.GetOrCreate().west_infamy < CoalitionInfamy;
            List<Kingdom> existing = CoalitionAgainst(foe);
            List<Kingdom> joiners = World.world.kingdoms.list
                .Where(kingdom => Alive(kingdom) && kingdom != foe && Top(kingdom) == kingdom && Applies(kingdom) && (!peers || PowerBalance.Seated(kingdom)) &&
                                  kingdom.GetOrCreate().west_coalition_against < 0 && !kingdom.IsInSameEmpire(foe) &&
                                  !WarGate.Forbidden(kingdom, foe) && WarReach.Reachable(kingdom, foe))
                .ToList();
            if (existing.Count + joiners.Count < CoalitionMinMembers || joiners.Count == 0) continue;
            foreach (Kingdom member in joiners)
            {
                member.GetOrCreate().west_coalition_against = foe.id;
                member.GetOrCreate().west_coalition_since = World.world.getCurWorldTime();
            }
            if (existing.Count == 0)
            {
                string names = string.Join(LM.Get("list_separator"), joiners.Take(3).Select(member => member.GetKingdomName()));
                string text = string.Format(LM.Get("west_coalition_formed"), names, joiners.Count, foe.GetKingdomName());
                TranslateHelper.LogEventMessage(text, foe);
            }
            LogService.LogInfo($"[EmpireCraft][西方] {foe.GetKingdomName()} 恶名 {foe.GetOrCreate().west_infamy:0}，" +
                               $"反霸同盟新加入 {joiners.Count} 国，共 {existing.Count + joiners.Count} 国");
        }
    }

    // 每月：受反霸同盟针对的国攻打同盟里的一国，其余出兵相援(每场仗只拉一回)
    private static void MonthlyCoalitionAid()
    {
        var byFoe = new Dictionary<long, List<Kingdom>>();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            long against = kingdom.GetOrCreate().west_coalition_against;
            if (against < 0) continue;
            if (!byFoe.TryGetValue(against, out List<Kingdom> list)) byFoe[against] = list = new List<Kingdom>();
            list.Add(kingdom);
        }
        foreach (var pair in byFoe)
        {
            Kingdom foe = World.world.kingdoms.get(pair.Key);
            if (!Alive(foe)) continue;
            foreach (War war in foe.getWars().ToList())
            {
                if (war?.data == null || !war.isAlive() || war.hasEnded() || JoinedWars.Contains(war.data.id)) continue;
                if (!war.isAttacker(foe) || war.main_defender == null || !pair.Value.Contains(Top(war.main_defender))) continue;
                JoinedWars.Add(war.data.id);
                int joined = 0;
                foreach (Kingdom member in pair.Value)
                {
                    if (war.hasKingdom(member)) continue;
                    war.joinDefenders(member);
                    if (war.hasKingdom(member)) joined++;
                }
                if (joined == 0) continue;
                string text = string.Format(LM.Get("west_coalition_aid"), joined, war.main_defender.GetKingdomName(), foe.GetKingdomName());
                TranslateHelper.LogEventMessage(text, war.main_defender);
                LogService.LogInfo($"[EmpireCraft][西方] 反霸同盟 {joined} 国援助 {war.main_defender.GetKingdomName()} 抗击 {foe.GetKingdomName()}「{war.data.name}」");
            }
        }
    }

    #endregion

    #region 共主

    // 每年：同奉一君的几国记下从何时起、经历了几位共主。封建国王内部也算帝国，一样要记(王朝称帝看这个，见 WesternTitles.YearlyDynasties)
    private static void YearlyUnions()
    {
        double now = World.world.getCurWorldTime();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (!Alive(kingdom)) continue;
            var data = kingdom.GetOrCreate();
            PersonView ruler = kingdom.HasRulerPerson() ? kingdom.RulerPerson() : default;
            bool shared = ruler.Alive && PersonalUnionService.IsUnionRegime(kingdom) &&
                          PersonalUnionService.GetRealms(ruler).Count(realm => realm != kingdom && Alive(realm) &&
                                                                           PersonalUnionService.IsUnionRegime(realm)) > 0;
            if (!shared)
            {
                data.union_shared_since = -1d;
                data.union_shared_reigns = 0;
                data.union_shared_ruler = -1L;
                continue;
            }
            if (data.union_shared_since < 0d)
            {
                data.union_shared_since = now;
                data.union_shared_reigns = 1;
                data.union_shared_ruler = ruler.Id;
            }
            else if (data.union_shared_ruler != ruler.Id)
            {
                data.union_shared_reigns++;
                data.union_shared_ruler = ruler.Id;
            }
        }
    }

    // 共主日久：同奉一君满 MatureReigns 位或 MatureYears 年
    public static bool UnionMatured(Kingdom kingdom)
    {
        if (!Alive(kingdom) || kingdom.IsEmpire()) return false;
        var data = kingdom.GetOrCreate();
        return data.union_shared_since >= 0d &&
               (data.union_shared_reigns >= MatureReigns || Date.getYearsSince(data.union_shared_since) >= MatureYears);
    }

    // 统合封国(见 EmpireCraftPlotsAddition.CanCombineKingdoms)：没行中央集权的西方共主，几国都日久、同文化、彼此接壤才合得成一国
    public static bool UnionMayMerge(List<Kingdom> realms)
    {
        if (realms == null || realms.Count < 2 || realms.Any(realm => !Alive(realm) || !UnionMatured(realm) ||
                                                              realm.GetRegime()?.type != RegimeType.Feudalism)) return false;
        string culture = CultureService.GetRealmCulture(realms[0]);
        if (realms.Any(realm => CultureService.GetRealmCulture(realm) != culture)) return false;
        return realms.All(realm => realms.Any(other => other != realm && realm.IsNeighbourWith(other)));
    }

    // 共主因继承再分(见 EmpireCraftKingdomBehCheckHeir.ForeignRealm)：kingdom 要不要拒奉 realm 的君主为本国之君。
    // 两国都行封建、文化不同，kingdom 是较小的一国，按 (本国, 那位君主) 定下的三分之一拒奉——同一位君主每回问答案都一样
    public static bool UnionRejects(Kingdom kingdom, Kingdom realm)
    {
        if (!Alive(kingdom) || !Alive(realm) || kingdom == realm || kingdom.IsEmpire() || realm.IsEmpire()) return false;
        if (kingdom.GetRegime()?.type != RegimeType.Feudalism || realm.GetRegime()?.type != RegimeType.Feudalism) return false;
        if ((kingdom.cities?.Count ?? 0) > (realm.cities?.Count ?? 0)) return false;
        if (CultureService.GetRealmCulture(kingdom) == CultureService.GetRealmCulture(realm)) return false;
        PersonView ruler = realm.RulerPerson();
        if (!ruler.Exists) return false;
        ulong hash = unchecked((ulong)kingdom.id * 2654435761UL ^ (ulong)ruler.Id * 40503UL);
        if (hash % RejectOneIn != 0UL) return false;
        if (RejectLogged.Count > 2000) RejectLogged.Clear();
        if (RejectLogged.Add((kingdom.id, ruler.Id)))
            LogService.LogInfo($"[EmpireCraft][西方] {kingdom.GetKingdomName()} 不奉 {realm.GetKingdomName()} 之君 {ruler.Name} 为本国之君(文化不同)，另立本国宗亲");
        return true;
    }

    #endregion

    #region 身后分封

    // 每年：西方之国换了君主、先君是身故的，诸子分为封臣(用户 2026-12-12 "死后也会分封的，罗马系一直都很倾向于分封"，
    // 问答选"诸子分为封臣")。长子(即位的那位)承大位、都城和都城所在的那块法理；先君其余在世的儿子按长幼各得一块
    // 王国法理(本国直辖、不含都城的那几块，城多的在前)，立为世袭封臣留在国内；分出去的不过直辖的一半。
    // 兄弟叔侄之间是血亲，彼此有宣称(见 Claimed)，日后争位、绝嗣入继都从这里来。
    // 只管自成一家的；它底下的诸侯、附庸出缺另有分割继承(见 GraceEdictService、HolyRomanSystem.RollPartible)。
    // 2026-12-12 放宽(核心两局各约 170 次独立王国换君因不是帝国被跳过，够格的十几次里又大半因没有整块法理分不出)：
    //   · 独立王国也分：次子立国后做长兄的附庸(帝国形态的照旧作成员国)；
    //   · 有整块法理先分整块，没有就从都城以外的城里每子分一城(离都城远的在前)；直辖不足 MinPartitionCities 城的不分
    public const int MinPartitionCities = 3;
    private static void YearlySuccessions()
    {
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!Alive(kingdom)) continue;
            long key = RulerKey(kingdom);
            if (key < 0) continue;
            var data = kingdom.GetOrCreate();
            long before = data.west_ruler_key;
            if (before == key) continue;
            data.west_ruler_key = key;
            if (before <= 0 || Top(kingdom) != kingdom || !Applies(kingdom)) continue;
            try
            {
                Partition(kingdom, before, key);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][西方] {kingdom.GetKingdomName()} 身后分封失败: {exception.Message}");
            }
        }
    }

    private static void Partition(Kingdom kingdom, long lateKey, long heirKey)
    {
        PersonalClanIdentity late = SpecificClanManager.getPerson(lateKey);
        // 先君还在世(退位、被废)的不分
        if (late == null || late.is_alive) return;
        Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        if (empire != null && (empire.isRekt() || empire.CoreKingdom != kingdom)) return;
        // 轮位、共治、收养的不分国(见 WesternThrones)
        if (WesternThroneRules.Whole(WesternThrones.Of(kingdom))) return;
        // 别人的成员国不在这里分
        if (empire == null && kingdom.GetEmpire() != null) return;
        if (kingdom.capital == null || kingdom.cities.Count < MinPartitionCities || SecessionGate.Forbids()) return;
        Regime regime = kingdom.GetRegime();
        if (regime == null) return;
        List<PersonalClanIdentity> sons = SpecificClanManager.getChildren(late).Select(item => item.Item2)
            .Where(son => son != null && son.id != heirKey && son.is_alive && son.CanHeir() && !RealisticAgeSystem.Overdue(son) &&
                          !KingdomRulers.IsRuler(PersonView.Of(son)) &&
                          (empire != null ? KinRoster.KingdomOf(son)?.GetEmpire() == empire : KinRoster.KingdomOf(son) == kingdom))
            .Distinct().OrderBy(son => son.rank).ToList();
        if (sons.Count == 0) return;
        if (WesternThroneRules.Splits(WesternThrones.Of(kingdom)) && Divide(kingdom, empire, late, sons, regime)) return;
        long seatTitle = kingdom.capital.GetTitle()?.id ?? -1L;
        // 先君在位时取来的那块王国法理(见 MayTake)先分出去：一代打下一块，身后封给次子
        var extra = kingdom.GetOrCreate();
        long lateTaken = extra.west_take_ruler == lateKey ? extra.west_take_title : -1L;
        List<List<City>> blocks = kingdom.cities
            .Where(city => city?.data != null && !city.isRekt() && city != kingdom.capital && city.GetTitle() is { } title &&
                           !title.isRekt() && title.id != seatTitle)
            .GroupBy(city => city.GetTitle().id).Select(group => group.ToList())
            .OrderByDescending(block => block[0].GetTitle().id == lateTaken)
            .ThenByDescending(block => block.Count).ToList();
        // 整块之外：都城以外的城一城一份，离都城远的在前
        var whole = new HashSet<City>(blocks.SelectMany(block => block));
        UnityEngine.Vector2 center = kingdom.capital.city_center;
        blocks.AddRange(kingdom.cities
            .Where(city => city?.data != null && !city.isRekt() && city != kingdom.capital && !whole.Contains(city))
            .OrderByDescending(city => UnityEngine.Vector2.Distance(center, city.city_center)).Select(city => new List<City> { city }));
        if (blocks.Count == 0) return;
        int total = kingdom.cities.Count, given = 0;
        var granted = new List<string>();
        foreach (PersonalClanIdentity son in sons)
        {
            List<City> block = blocks.FirstOrDefault(item => (given + item.Count) * 2 <= total);
            if (block == null) break;
            blocks.Remove(block);
            City seat = block.FirstOrDefault(city => city.GetTitle()?.title_capital == city) ??
                        block.OrderByDescending(city => city.zones?.Count ?? 0).First();
            PersonView lord = PersonView.Of(son);
            Kingdom fief = SecessionGate.Sanctioned(() => KingdomFounding.Found(seat, lord));
            if (fief == null || fief.isRekt() || seat.kingdom != fief) continue;
            // 独立王国：次子做长兄的附庸；立不成(世界法则禁附庸等)就把城收回，不凭空多出独立之国
            if (empire == null && !FeudalVassalService.ForceBind(kingdom, fief))
            {
                seat.joinAnotherKingdom(kingdom);
                continue;
            }
            CityLeaders.CityOf(lord)?.removeLeader();
            foreach (City city in block)
                if (city != seat && city.kingdom == kingdom) city.joinAnotherKingdom(fief);
            foreach (City city in block)
            {
                var mark = city.GetOrCreate();
                mark.conquered_at = -1d;
                mark.conquered_by = -1L;
                ClearForce(mark);
            }
            fief.SetRegimeType(regime.type);
            fief.LoadRegime();
            fief.GetRegime()?.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
            fief.SetFiedTimestamp(World.world.getCurWorldTime());
            fief.GetOrCreate().west_ruler_key = son.id;
            empire?.join(fief, true, true);
            given += block.Count;
            granted.Add($"{son.name}({fief.GetKingdomName()})");
        }
        if (granted.Count == 0) return;
        PersonView heir = kingdom.RulerPerson();
        string text = string.Format(LM.Get("west_partition_history"), late.name, heir.Name, string.Join(LM.Get("list_separator"), granted));
        empire?.RecordHistory(directContent: text, kingdomId: kingdom.id);
        TranslateHelper.LogEventMessage(text, kingdom);
        LogService.LogInfo($"[EmpireCraft][西方] {kingdom.GetKingdomName()} {late.name} 身后分封：{string.Join("、", granted)}");
    }

    // 大国诸子分国(用户 2026-12-13 "西方分封的逻辑我完全没看出来"：封臣留在帝国里，图上颜色不变)：
    // 连诸侯在内握着 DivideTitles 块以上王国法理、DivideCities 城以上的，君主身故后按法理分成几份——长子留都城那一份和帝号，
    // 帝国只剩这一份；其余诸子各得一份、各自独立为君，那一份里的诸侯改做他的附庸。至多分 DivideShares 份；
    // 每份以一块有直辖城的法理起头(离都城、离别的份远的在前)，别的法理就近归份。兄弟是血亲，彼此有宣称，日后再争。
    public const int DivideTitles = 3, DivideCities = 6, DivideShares = 4;

    private static bool Divide(Kingdom kingdom, Empire empire, PersonalClanIdentity late, List<PersonalClanIdentity> sons, Regime regime)
    {
        List<Kingdom> members = empire?.kingdoms_list.Where(member => Alive(member) && member != kingdom && member.capital != null).ToList()
                                ?? new List<Kingdom>();
        List<City> direct = kingdom.cities.Where(city => city?.data != null && !city.isRekt()).ToList();
        List<City> all = direct.Concat(members.SelectMany(member => member.cities.Where(city => city?.data != null && !city.isRekt()))).ToList();
        long TitleOf(City city) => city.GetTitle() is { } title && !title.isRekt() ? title.id : -1L;
        long seatTitle = TitleOf(kingdom.capital);
        Dictionary<long, UnityEngine.Vector2> centers = all.Where(city => TitleOf(city) >= 0).GroupBy(TitleOf).ToDictionary(group => group.Key,
            group => new UnityEngine.Vector2(group.Average(city => city.city_center.x), group.Average(city => city.city_center.y)));
        if (seatTitle < 0 || centers.Count < DivideTitles || all.Count < DivideCities) return false;
        // 起头的法理：有直辖城、不是都城那块
        List<long> open = direct.Where(city => city != kingdom.capital).Select(TitleOf).Where(id => id >= 0 && id != seatTitle).Distinct().ToList();
        var seeds = new List<long> { seatTitle };
        int shares = Math.Min(DivideShares, sons.Count + 1);
        while (seeds.Count < shares && open.Count > 0)
        {
            long next = open.OrderByDescending(id => seeds.Min(seed => UnityEngine.Vector2.Distance(centers[id], centers[seed]))).First();
            open.Remove(next);
            seeds.Add(next);
        }
        if (seeds.Count < 2) return false;
        long ShareOf(City city)
        {
            long id = TitleOf(city);
            UnityEngine.Vector2 at = id >= 0 ? centers[id] : city.city_center;
            return seeds.Contains(id) ? id : seeds.OrderBy(seed => UnityEngine.Vector2.Distance(at, centers[seed])).First();
        }
        var parts = new List<string>();
        // 直辖城大致均分：每份先拿起头法理一带的城，不够数就近补(别人起头的那块不动)
        int target = Math.Max(1, direct.Count / seeds.Count);
        var dealt = new HashSet<City>();
        for (int index = 1; index < seeds.Count; index++)
        {
            long share = seeds[index];
            PersonalClanIdentity son = sons[index - 1];
            List<City> block = direct.Where(city => city != kingdom.capital && city.kingdom == kingdom && !dealt.Contains(city) &&
                                                    ShareOf(city) == share).ToList();
            if (block.Count == 0) continue;
            if (block.Count < target)
                block.AddRange(direct.Where(city => city != kingdom.capital && city.kingdom == kingdom && !dealt.Contains(city) &&
                                                    !block.Contains(city) && !seeds.Skip(1).Contains(TitleOf(city)))
                    .OrderBy(city => UnityEngine.Vector2.Distance(city.city_center, centers[share])).Take(target - block.Count).ToList());
            dealt.UnionWith(block);
            City seat = block.FirstOrDefault(city => city.GetTitle()?.title_capital == city) ??
                        block.OrderByDescending(city => city.zones?.Count ?? 0).First();
            PersonView lord = PersonView.Of(son);
            Kingdom realm = SecessionGate.Sanctioned(() => KingdomFounding.Found(seat, lord));
            if (realm == null || realm.isRekt() || seat.kingdom != realm) continue;
            CityLeaders.CityOf(lord)?.removeLeader();
            foreach (City city in block)
                if (city != seat && city.kingdom == kingdom) city.joinAnotherKingdom(realm);
            foreach (City city in block)
            {
                var mark = city.GetOrCreate();
                mark.conquered_at = -1d;
                mark.conquered_by = -1L;
                ClearForce(mark);
            }
            realm.SetRegimeType(regime.type);
            realm.LoadRegime();
            realm.GetRegime()?.SetLeaderSelectMethod(LeaderSelectMethod.Succession);
            realm.SetFiedTimestamp(World.world.getCurWorldTime());
            realm.GetOrCreate().west_ruler_key = son.id;
            // 这一份里的诸侯跟着走，改做他的附庸；绑不上的就此自立
            int followers = 0;
            foreach (Kingdom member in members.Where(member => Alive(member) && member.GetEmpire() == empire && ShareOf(member.capital) == share).ToList())
            {
                empire.leave(member, true, false);
                if (member.GetEmpire() == empire) continue;
                SecessionGate.Sanctioned(() => FeudalVassalService.ForceBind(realm, member));
                followers++;
            }
            parts.Add($"{son.name}({realm.GetKingdomName()}，{block.Count}城{(followers > 0 ? $"、诸侯{followers}" : "")})");
        }
        if (parts.Count == 0) return false;
        PersonView heir = kingdom.RulerPerson();
        string text = string.Format(LM.Get("west_division_history"), late.name, parts.Count + 1, heir.Name,
            string.Join(LM.Get("list_separator"), parts.Select(part => part.Substring(0, part.IndexOf('(')))));
        empire?.RecordHistory(directContent: text, kingdomId: kingdom.id);
        TranslateHelper.LogMajor(text, kingdom);
        LogService.LogInfo($"[EmpireCraft][西方] {kingdom.GetKingdomName()} {late.name} 身后分国：{string.Join("；", parts)}");
        return true;
    }

    #endregion

    #region 好感

    // 血亲之国(见 EmpireCraftOpinionAddition)：两国之君是血亲，彼此亲近；一方是另一方之君的宣称对象照样算亲
    public const int KinOpinion = 25, ClaimOpinion = -30;

    public static int KinOpinionOf(Kingdom main, Kingdom target)
    {
        if (!Alive(main) || !Alive(target) || main == target || !RoyalMarriageSystem.Applies(main) || !RoyalMarriageSystem.Applies(target)) return 0;
        return RoyalMarriageSystem.HasClaim(main, target) ? KinOpinion : 0;
    }

    // 被宣称：对方(守西方规矩的)对本国手里的地有宣称，本国提防它
    public static int ClaimOpinionOf(Kingdom main, Kingdom target)
    {
        if (!Alive(main) || !Alive(target) || main == target || main.IsInSameEmpire(target)) return 0;
        if (!Applies(target)) return 0;
        // 好感逐对国家反复算：同一对半分钟内用上次的结果
        var key = (main.id, target.id);
        float now = UnityEngine.Time.unscaledTime;
        if (ClaimOpinionCache.TryGetValue(key, out var cached) && now - cached.at < 30f && now >= cached.at) return cached.value;
        if (ClaimOpinionCache.Count > 4000) ClaimOpinionCache.Clear();
        int value = Claimed(target, main.cities).Count > 0 ? ClaimOpinion : 0;
        ClaimOpinionCache[key] = (value, now);
        return value;
    }

    private static readonly Dictionary<(long, long), (int value, float at)> ClaimOpinionCache = new();
    public static void ClearOpinionCache() => ClaimOpinionCache.Clear();

    #endregion

    // RoyalHouseSystem 每月调
    public static void Monthly()
    {
        if (World.world?.kingdoms == null) return;
        using var timing = FrameProfiler.Measure("西方·反霸与共主");
        try
        {
            MonthlyCoalitionAid();
            PowerBalance.Monthly();
            HuaxiaClaims.ClearCache();
            ++_months;
            MonthlyCampaign();
            ModernEmpires.Monthly();
            if (_months % 12 != 0) return;
            PowerBalance.Yearly();
            YearlyInfamy();
            YearlyUnions();
            YearlyConquerorSeat();
            YearlyConquests();
            WesternThrones.Yearly();
            YearlySuccessions();
            TitleClaims.Prune();
            WesternTitles.Yearly();
            WesternSpheres.Yearly();
            ModernEmpires.Yearly();
            HuaxiaClaims.Yearly();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][西方] 月结失败: {exception.Message}");
        }
    }
}
