using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 封地沿革一条：lord 转为领主、taken 被夺、regained 领主收回、abolished 改设郡县
public class FiefEvent
{
    public string kind = "";
    public string who = "";
    public string from = "";
    public double at;
}

// 西方的爵级照史实分四层(用户 2026-12-10 "帝国称王国那真正的帝国是什么"，问答选"帝号凌驾几个王国""读档按新规矩归位")：
//   伯爵领 = 一座城；公爵领 = 王国法理；王国 = 帝国法理；帝国 = 凌驾几个王国的帝号。
//   · 封建制在一块帝国法理上建立的"帝国"其实是王国：全称后缀、国家类别都是王国，君主称国王、爵位按国王；
//     底下兼有两块王国法理的成员降称大公国(公爵封臣)，不再王下有王。
//   · 兼有两个王国(各握过半的城)称"诸王之王"(Rank 1)：开帝国议会，可赴教廷加冕；还是王国称呼。
//   · 兼有两个王国、且受了加冕(教廷或自行加冕的教派)，或握普世之名(罗马正统，见 RealmNamingSystem.Universal)，才称帝(Rank 2)；
//     「加冕称帝」神力立的帝国直接称帝，不查兼有几国、加冕与名额，也不因丢地降级(见 EmpireData.crowned_by_god)；
//     不奉教廷的封建国兼有两国即可称帝。西方至多 MaxEmperors 个帝号。称帝之后后继之君未加冕也照旧称帝；
//     诸王国丢到不足两个(又没有普世之名)满 GraceYears 年才复称王国。
//   · 伯爵领：一座城归同一国满 LordYears 年，这国就是它的领主；被别国夺去后 ClaimYears 年内旧领主对这座城有宣称，
//     可以为这一座城开战(并进 WarGoalSystem.Claimed，收复之仗只取这块)；夺城者占满 LordYears 年就成了新领主，旧宣称作废。
// 每年 WesternRealm.Monthly 结算一次；旧档没算过的第一次查到当场按现状定级(不等宽限)。
public static class WesternTitles
{
    public const int MaxEmperors = 2;
    public const int GraceYears = 10;
    public const int LordYears = 20, ClaimYears = 20;

    public const int RankKing = WesternRankRule.King, RankHighKing = WesternRankRule.HighKing, RankEmperor = WesternRankRule.Emperor;

    private static Dictionary<long, int> _coreTotals;
    private static double _totalsAt = -1d;

    public static void ResetWorldState()
    {
        _coreTotals = null;
        _totalsAt = -1d;
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;

    // 帝国核心行封建制(西方帝号规矩管得着的)
    public static bool FeudalCore(Kingdom core) =>
        Alive(core) && core.IsEmpire() && core.GetEmpire()?.CoreKingdom == core &&
        core.GetRegime()?.type == RegimeType.Feudalism;

    public static int Rank(Kingdom core)
    {
        if (!FeudalCore(core)) return RankEmperor;
        var data = core.GetOrCreate();
        // 读档途中城还没齐就不定级(下次再查)
        if (!data.west_rank_known && World.world.cities.list.Count > 0)
            Evaluate(core.GetEmpire(), World.world.getCurWorldTime(), initial: true);
        return data.west_rank;
    }

    // 封建制帝国只是王国(全称、类别、君主称呼都按王国)
    public static bool StyledAsKingdom(Kingdom core) => FeudalCore(core) && Rank(core) < RankEmperor;

    public static bool StyledAsKingdom(Empire empire) => empire != null && StyledAsKingdom(empire.CoreKingdom);

    // 新立的封建帝国开国：重新定级，不沿用这一国从前当帝国时记下的等级
    public static void OnFounded(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!FeudalCore(core)) return;
        var data = core.GetOrCreate();
        if (Granted(empire, data))
        {
            data.west_rank = RankEmperor;
            data.west_rank_known = true;
            data.west_rank_short_since = -1d;
            return;
        }
        data.west_rank_known = false;
    }

    // 不论兼有几国都称帝：剧本注定的，或神力加冕的
    private static bool Granted(Empire empire, KingdomExtension.KingdomExtraData data) =>
        data.west_destined_emperor || empire?.data?.crowned_by_god == true;

    // 「加冕称帝」神力点在只称王的封建帝国上：当场改称帝国；本来就称帝的返回 false
    public static bool CrownByGod(Empire empire)
    {
        if (empire?.data == null || !StyledAsKingdom(empire)) return false;
        empire.data.crowned_by_god = true;
        Reassess(empire);
        return true;
    }

    // 加冕之后当场重新定级，不等年结(见 PapacySystem.Crown、RealmNamingSystem.TryGrantUniversal)
    public static void Reassess(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!FeudalCore(core)) return;
        Rank(core);
        // 读档途中城还没齐：留给下一次查等级时定
        if (!core.GetOrCreate().west_rank_known) return;
        _coreTotals = null;
        Evaluate(empire, World.world.getCurWorldTime(), initial: false);
    }

    // 加冕了仍不称帝的缘由(教廷页加冕按钮用)；加冕即可称帝、本来就称帝的返回 null
    public static string CrownShortfall(Empire empire)
    {
        if (empire == null || !StyledAsKingdom(empire)) return null;
        int held = KingdomsHeld(empire, World.world.getCurWorldTime());
        int target = WesternRankRule.Target(held, true, RealmNamingSystem.HoldsUniversal(empire) || RealmNamingSystem.CrownBringsUniversal(empire),
            false, Rank(empire.CoreKingdom), EmperorCount(empire.CoreKingdom), MaxEmperors, out bool capped);
        if (target == RankEmperor) return null;
        return capped
            ? string.Format(LM.Get("west_crown_short_cap"), MaxEmperors)
            : string.Format(LM.Get("west_crown_short_few"), held, WesternRankRule.KingdomsNeeded);
    }

    // 剧本开局授过普世之名(见 WorldMapScenario.Hallow)：不再靠"注定称帝"撑着，往后照常定级
    public static void OnScenarioHallowed(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null) return;
        core.GetOrCreate().west_destined_emperor = false;
    }

    // 开国时是不是只称王(建国提示、史册开国条用)：帝国还没挂到开国之国上时，
    // 按定级规矩推：刚开国没有加冕、也不兼有两国，只有持普世之名且帝号没满才称帝
    public static bool FoundsAsKingdom(Empire empire, Kingdom founder)
    {
        if (founder?.GetRegime()?.type != RegimeType.Feudalism) return false;
        if (Granted(empire, founder.GetOrCreate())) return false;
        if (FeudalCore(founder) && founder.GetEmpire() == empire) return StyledAsKingdom(empire);
        bool universal = empire != null && RealmNamingSystem.HoldsUniversal(empire);
        return !universal || EmperorCount(founder) >= MaxEmperors;
    }

    // 这一国眼下称帝会不会只称王(筹备称帝的谋划名与说明用)：封建制国家开国没有加冕、不兼两国，都只称王
    public static bool WouldFoundAsKingdom(Kingdom kingdom) =>
        kingdom?.GetRegime()?.type == RegimeType.Feudalism && (!FeudalCore(kingdom) || StyledAsKingdom(kingdom));

    // 亡国那一刻是不是只称王(记进亡国记录，国史条目用)：中央国已被灭的按它留下的等级
    public static bool StyledAtFall(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null) return false;
        if (FeudalCore(core)) return StyledAsKingdom(core);
        var data = core.GetOrCreate();
        return core.GetRegime()?.type == RegimeType.Feudalism && data.west_rank_known && data.west_rank < RankEmperor;
    }

    // 称王说法的键：king 为真且有 key_king 就用它(建国、继位、同盟不服等文字里的"称帝"改"称王")
    public static string KingKey(string key, bool king) => king && LM.Has(key + "_king") ? key + "_king" : key;

    // 帝国议会只开在兼有几个王国的封建帝国(见 HolyRomanSystem.HasDiet)
    public static bool HoldsSeveralKingdoms(Empire empire) =>
        empire?.CoreKingdom == null || !FeudalCore(empire.CoreKingdom) || Rank(empire.CoreKingdom) >= RankHighKing;

    // 教廷加冕(见 PapacySystem 年结)：只给兼有几个王国的；不是封建制的照旧
    public static bool MayBeCrowned(Empire empire) => HoldsSeveralKingdoms(empire);

    // 这个人是不是"称王不称帝"的封建君主(帝国核心的国君)
    public static bool StyledKingPerson(Actor actor)
    {
        if (actor?.data == null) return false;
        Kingdom realm = KingdomRulers.Active ? KingdomRulers.RealmOf(actor) ?? actor.kingdom : actor.kingdom;
        return realm != null && StyledAsKingdom(realm);
    }

    // 国家类别(见 EmpireCraftKingdomBehCheckKingdomType.CalcKingdomType)：称王的核心按王国，它底下的王国降为大公国
    public static KingdomType AdjustKingdomType(Kingdom kingdom, KingdomType type)
    {
        if (type != KingdomType.Feudalism_empire && type != KingdomType.Feudalism_kingdom) return type;
        Empire empire = kingdom?.GetEmpire();
        if (empire?.CoreKingdom == null) return type;
        if (type == KingdomType.Feudalism_empire)
            return empire.CoreKingdom == kingdom && StyledAsKingdom(kingdom) ? KingdomType.Feudalism_kingdom : type;
        return empire.CoreKingdom != kingdom && StyledAsKingdom(empire.CoreKingdom) ? KingdomType.Feudalism_grand_duchy : type;
    }

    #region 兼有几个王国

    private static Dictionary<long, int> CoreTotals(double now)
    {
        if (_coreTotals != null && _totalsAt >= 0d && now >= _totalsAt && Date.getYearsSince(_totalsAt) < 1) return _coreTotals;
        var totals = new Dictionary<long, int>();
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            long core = city.GetEmpireCoreID();
            if (core < 0) continue;
            totals.TryGetValue(core, out int n);
            totals[core] = n + 1;
        }
        _coreTotals = totals;
        _totalsAt = now;
        return totals;
    }

    // 帝国(连成员国)各握过半城的帝国法理有几块
    public static int KingdomsHeld(Empire empire, double now)
    {
        if (empire?.kingdoms_list == null) return 0;
        Dictionary<long, int> totals = CoreTotals(now);
        var held = new Dictionary<long, int>();
        foreach (Kingdom kingdom in empire.kingdoms_list)
        {
            if (!Alive(kingdom)) continue;
            foreach (City city in kingdom.cities)
            {
                if (city?.data == null) continue;
                long core = city.GetEmpireCoreID();
                if (core < 0) continue;
                held.TryGetValue(core, out int n);
                held[core] = n + 1;
            }
        }
        int count = 0;
        foreach (var pair in held)
        {
            if (!totals.TryGetValue(pair.Key, out int total) || total <= 0) continue;
            // 过半且至少两座(整块只一座的握全)，不看首府
            if (DeJureOccupationRules.Occupies(pair.Value, total, false)) count++;
        }
        return count;
    }

    private static int EmperorCount(Kingdom except)
    {
        int n = 0;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            Kingdom core = empire?.CoreKingdom;
            if (core == except || !FeudalCore(core)) continue;
            var data = core.GetOrCreate();
            if (data.west_rank_known && data.west_rank >= RankEmperor) n++;
        }
        return n;
    }

    private static void Evaluate(Empire empire, double now, bool initial)
    {
        Kingdom core = empire?.CoreKingdom;
        if (!FeudalCore(core)) return;
        var data = core.GetOrCreate();
        int current = data.west_rank_known ? data.west_rank : RankKing;
        int held = KingdomsHeld(empire, now);
        bool universal = RealmNamingSystem.HoldsUniversal(empire);
        bool crowned = PapacySystem.IsCrowned(empire) || !PapacySystem.Applies(empire);

        int target = WesternRankRule.Target(held, crowned, universal, Granted(empire, data), current, EmperorCount(core), MaxEmperors, out bool capped);

        int next = current;
        if (initial || target > current)
        {
            next = target;
            data.west_rank_short_since = -1d;
        }
        else if (target < current)
        {
            if (data.west_rank_short_since < 0d) data.west_rank_short_since = now;
            else if (Date.getYearsSince(data.west_rank_short_since) >= GraceYears)
            {
                next = target;
                data.west_rank_short_since = -1d;
            }
        }
        else data.west_rank_short_since = -1d;

        bool changed = !data.west_rank_known || next != data.west_rank;
        int before = data.west_rank;
        data.west_rank = next;
        data.west_rank_known = true;
        if (!changed) return;
        // 全称后缀、类别下月按新等级重定
        if (empire.data != null) empire.data.empire_type_key = "";
        string name = empire.GetEmpireFullName();
        if (initial)
        {
            LogService.LogInfo($"[EmpireCraft][西方] {name} 兼有 {held} 国，定为{RankText(next)}");
            // 头一回定级不到帝国(多是更新后旧档里的"帝国"、或新立的封建帝国)：给一条提示说明为什么只称王，
            // 免得看着像皇帝没了、帝国散了(用户 2026-12-11 "改称王国时给一条事件提示，说明为什么降级")
            if (next < RankEmperor)
                Chronicle(empire, held < 2 ? "west_rank_king_few" : capped ? "west_rank_high_king_cap" : "west_rank_high_king_uncrowned",
                    name, held.ToString(), MaxEmperors.ToString());
            return;
        }
        LogService.LogInfo($"[EmpireCraft][西方] {name} 兼有 {held} 国，由{RankText(before)}改为{RankText(next)}");
        if (next == RankEmperor)
            Chronicle(empire, held >= WesternRankRule.KingdomsNeeded ? "west_emperor_proclaimed" : "west_emperor_granted", name, held.ToString());
        else if (before == RankEmperor)
            Chronicle(empire, "west_emperor_lapsed", name, held.ToString(), GraceYears.ToString());
    }

    private static string RankText(int rank) => rank switch
    {
        RankEmperor => "帝国",
        RankHighKing => "诸王之王",
        _ => "王国"
    };

    private static void Chronicle(Empire empire, string key, params string[] args)
    {
        try
        {
            string text = LM.Get(key);
            if (string.IsNullOrWhiteSpace(text) || text == key) return;
            TranslateHelper.LogEventMessage(string.Format(text, args), empire.CoreKingdom);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][西方] 帝号提示失败: {exception.Message}");
        }
    }

    #endregion

    #region 封地(西方伯爵领、周制采邑)

    public enum FiefKind { None, County, Caiyi }

    // 城直接所属的国行封建制是伯爵领、行周制分封是采邑(郡县制帝国底下分封的诸侯国照样有，郡国并行)；别的政体没有封地
    public static FiefKind KindOf(City city)
    {
        if (city?.data == null || city.isRekt() || !Alive(city.kingdom)) return FiefKind.None;
        return city.kingdom.GetRegime()?.type switch
        {
            RegimeType.Feudalism => FiefKind.County,
            RegimeType.ZhouFeudalism => FiefKind.Caiyi,
            _ => FiefKind.None
        };
    }

    public const int MaxFiefHistory = 12;
    public const string EventLord = "lord", EventTaken = "taken", EventRegained = "regained", EventAbolished = "abolished";

    private static void Note(CityExtension.CityExtraData data, string kind, string who, string from, double now)
    {
        data.county_history ??= new List<FiefEvent>();
        data.county_history.Insert(0, new FiefEvent { kind = kind, who = who ?? "", from = from ?? "", at = now });
        if (data.county_history.Count > MaxFiefHistory) data.county_history.RemoveRange(MaxFiefHistory, data.county_history.Count - MaxFiefHistory);
    }

    private static void YearlyCounties(double now)
    {
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            var data = city.GetOrCreate();
            if (KindOf(city) == FiefKind.None)
            {
                // 改设郡县(用户 2026-12-11 选"废封地、宣称作废")：领主与旧宣称一并取消，以后再行分封从头记起
                if (data.county_lord >= 0)
                {
                    Note(data, EventAbolished, Alive(city.kingdom) ? city.kingdom.GetKingdomName() : "", "", now);
                    data.county_lord = -1L;
                    data.county_owner = -1L;
                    data.county_owner_since = -1d;
                    data.county_lord_lost = -1d;
                }
                continue;
            }
            long owner = city.kingdom.getID();
            string ownerName = city.kingdom.GetKingdomName();
            if (data.county_lord < 0)
            {
                // 头一回见(或再行分封)：现在的主人就是领主
                data.county_lord = owner;
                data.county_owner = owner;
                data.county_owner_name = ownerName;
                data.county_owner_since = now;
                data.county_lord_lost = -1d;
                Note(data, EventLord, ownerName, "", now);
                continue;
            }
            if (data.county_owner != owner)
            {
                string loser = World.world.kingdoms.get(data.county_owner) is Kingdom before && Alive(before)
                    ? before.GetKingdomName() : data.county_owner_name;
                data.county_owner = owner;
                data.county_owner_since = now;
                if (data.county_lord == owner)
                {
                    data.county_lord_lost = -1d;
                    Note(data, EventRegained, ownerName, loser, now);
                }
                else
                {
                    if (data.county_lord_lost < 0d) data.county_lord_lost = now;
                    Note(data, EventTaken, ownerName, loser, now);
                }
            }
            data.county_owner_name = ownerName;
            if (data.county_lord != owner && Date.getYearsSince(data.county_owner_since) >= LordYears)
            {
                data.county_lord = owner;
                data.county_lord_lost = -1d;
                Note(data, EventLord, ownerName, "", now);
            }
        }
    }

    // 一块王国法理下的城多半是哪种封地(西方称公爵领、周制称封国，见法理窗口)；数目一并给出
    public static FiefKind TitleKind(KingdomTitle title, out int fiefs)
    {
        fiefs = 0;
        if (title?.city_list == null) return FiefKind.None;
        int county = 0, caiyi = 0;
        foreach (City city in title.city_list)
        {
            switch (KindOf(city))
            {
                case FiefKind.County: county++; break;
                case FiefKind.Caiyi: caiyi++; break;
            }
        }
        fiefs = county + caiyi;
        return fiefs == 0 ? FiefKind.None : county >= caiyi ? FiefKind.County : FiefKind.Caiyi;
    }

    // 封地名(城名 + 伯爵领/采邑)；不是封地的照城名
    public static string FiefName(City city) => KindOf(city) switch
    {
        FiefKind.County => city.GetCityName() + LM.Get("fief_county"),
        FiefKind.Caiyi => city.GetCityName() + LM.Get("fief_caiyi"),
        _ => city?.GetCityName() ?? ""
    };

    // 领主之国(活着的)
    public static Kingdom LordOf(City city)
    {
        if (KindOf(city) == FiefKind.None) return null;
        long id = city.GetOrCreate().county_lord;
        Kingdom lord = id < 0 ? null : World.world.kingdoms.get(id);
        return Alive(lord) ? lord : null;
    }

    // 旧领主还能为它开战的剩余年数(没有宣称为 -1)
    public static float ClaimYearsLeft(City city)
    {
        if (KindOf(city) == FiefKind.None) return -1f;
        var data = city.GetOrCreate();
        if (data.county_lord < 0 || data.county_lord == city.kingdom.getID() || data.county_lord_lost < 0d) return -1f;
        if (LordOf(city) == null) return -1f;
        float left = ClaimYears - Date.getYearsSince(data.county_lord_lost);
        return left > 0f ? left : -1f;
    }

    // 现主人占了几年(转正还差多少看 LordYears)
    public static float OwnerYears(City city)
    {
        var data = city.GetOrCreate();
        return data.county_owner_since < 0d ? 0f : Date.getYearsSince(data.county_owner_since);
    }

    // 旧领主(在攻方一方)对这块失去的封地还有宣称
    public static bool CountyClaimedBy(City city, Kingdom realm)
    {
        if (realm == null || ClaimYearsLeft(city) < 0f) return false;
        Kingdom lord = LordOf(city);
        return lord != null && FrontSystem.Realm(lord) == realm;
    }

    #endregion

    // WesternRealm.Monthly 每年调
    public static void Yearly()
    {
        double now = World.world.getCurWorldTime();
        _coreTotals = null;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            try
            {
                Evaluate(empire, now, initial: false);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][西方] 帝号结算失败: {exception.Message}");
            }
        }
        YearlyCounties(now);
    }
}
