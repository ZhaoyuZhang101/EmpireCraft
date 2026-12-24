using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 大族与王朝(用户 2026-12-13 "他们和王朝的关系以及历史上他们做了什么这些玩家都要能看到才能代入，然后他们也可以影响这些世家")：
//   · 朝：帝国，或不在帝国里的独立王国(战国的秦、赵，用户 2026-12-13 定，见 CompanyRealm)。王国没有中枢，出仕看城守；
//   · 每家与每一朝各记一份往来(SpecificClan.bonds)：起止、历任中枢、后妃、抄没、世爵、恩怨；
//   · 恩义(算式见 GentryBondRules)定亲附、中立、离心。以前全帝国的大族共用一个朝廷关系，抄了这家、封了那家看不出分别；
//   · 离心的据城自守、出资助人起兵的机会加倍，亲附的减半；
//   · 家史分大事与门第流水，各留各的上限(以前合留 40 条，年年的流水把大事挤没了)；拥立、起兵、自立上屏，点开就是那一家。
public static partial class GentrySystem
{
    private const string TrendKey = "clan_history_gentry_trend";

    #region 恩怨

    // 各种恩怨的分量(文案键 gentry_bond_<键>)
    private static readonly Dictionary<string, float> MarkWeights = new()
    {
        ["founding"] = 25f, ["enthroned"] = 20f, ["consort"] = 20f, ["peerage"] = 15f, ["surnamed"] = 20f, ["exile"] = 10f, ["endowed"] = 10f,
        ["appointed"] = 8f, ["retained"] = 15f, ["register_up"] = 5f, ["register_down"] = -10f, ["idle"] = -15f, ["old_realm"] = -25f, ["stripped"] = -12f, ["demoted"] = -15f,
        ["seized"] = -30f, ["backed_rebel"] = -30f, ["autonomy"] = -40f
    };

    private static readonly Dictionary<(long clan, long realm), (double at, float value)> Regards = new();

    // 君主家：帝国的皇族，王国看在位君主的宗族
    private static SpecificClan RoyalHouse(CompanyRealm realm) =>
        realm == null ? null : realm.IsEmpire ? realm.Empire.EmpireSpecificClan : SpecificClanManager.Get(realm.RoyalClan);

    private static long DynastyOf(CompanyRealm realm) =>
        RegimeManager.IsMonarchy(realm.Core?.GetRegime()?.type) ? RoyalHouse(realm)?.GetRootClan()?.id ?? -1L : -1L;

    // 本国的君主家：不算与自家王朝的往来
    public static bool IsRoyal(SpecificClan clan, CompanyRealm realm) =>
        clan != null && realm != null && DynastyOf(realm) is var dynasty && dynasty >= 0 && clan.GetRootClan()?.id == dynasty;

    private static bool Covers(GentryBond bond, CompanyRealm realm)
    {
        // 还没归过帝国的那一份按王国认：那一国称了帝，照样是它
        bool same = bond.empire_id >= 0 ? realm.IsEmpire && bond.empire_id == realm.Empire.data.id
            : bond.kingdom_id >= 0 && bond.kingdom_id == realm.Core?.data?.id;
        if (!same) return false;
        // 王国的君主家换得勤(部落、推举的国)，只认国不认家；帝国换了皇族才另算一朝
        if (!realm.IsEmpire) return true;
        long dynasty = DynastyOf(realm);
        return dynasty < 0 || bond.ruling_clan < 0 || bond.ruling_clan == dynasty;
    }

    public static GentryBond CurrentBond(SpecificClan clan) => clan?.bonds?.FirstOrDefault(bond => bond.Active);

    public static GentryBond BondWith(SpecificClan clan, CompanyRealm realm) =>
        realm == null ? null : clan?.bonds?.LastOrDefault(bond => Covers(bond, realm));

    // 归到这一朝：别朝的往来就此收尾；从前在这一朝待过的接着记
    private static GentryBond OpenBond(SpecificClan clan, CompanyRealm realm)
    {
        double now = World.world.getCurWorldTime();
        GentryBond bond = BondWith(clan, realm);
        if (bond == null)
        {
            // 头一份往来从立族或立国算起(旧档、新起的大族)，以后改投的从当下算起
            double since = clan.bonds == null ? Math.Max(clan.established_timestamp, realm.IsEmpire ? realm.Empire.data.timestamp_established_time : realm.Core.data.created_time) : now;
            clan.bonds ??= new List<GentryBond>();
            clan.bonds.Add(bond = new GentryBond { since = Math.Min(now, Math.Max(0d, since)) });
            if (clan.bonds.Count > GentryBondRules.BondCap) clan.bonds.RemoveAt(0);
        }
        foreach (GentryBond other in clan.bonds)
            if (other != bond && other.Active) other.until = now;
        bond.until = -1d;
        if (realm.IsEmpire) bond.empire_id = realm.Empire.data.id;
        else bond.kingdom_id = realm.Core.data.id;
        if (bond.ruling_clan < 0 || !realm.IsEmpire) bond.ruling_clan = DynastyOf(realm);
        bond.name = realm.ShortName;
        return bond;
    }

    // 每年(Assess)：看郡望现在归哪一朝，记下出仕的人与所持世爵
    private static void TendBond(SpecificClan clan, City seat)
    {
        if (!IsLanded(clan) && clan.bonds == null) return;
        CompanyRealm realm = CompanyRealm.Of(seat);
        if (realm == null || IsRoyal(clan, realm))
        {
            if (CurrentBond(clan) is { } last) last.until = World.world.getCurWorldTime();
            return;
        }
        bool newcomer = BondWith(clan, realm) == null;
        GentryBond former = CurrentBond(clan), bond = OpenBond(clan, realm);
        // 受过前朝恩遇的(出过仕、出过后妃、有世爵)头一回归新朝，同一家君主的不算换朝：
        // 易代照用(用户 2026-12-22)——同一文化圈的新朝照用前朝旧族，记"新朝照用"；以前一律记"前朝旧恩"(念旧离心)，
        // 一换朝代世家就同新朝疏远。异族入主的才念旧，在前朝就离心的不念
        if (newcomer && former != null && former != bond && (former.ruling_clan < 0 || former.ruling_clan != bond.ruling_clan) &&
            (former.court.Count > 0 || former.consorts > 0 || former.peerage != ""))
        {
            if (!Foreign(realm, seat)) Retain(clan, realm, former);
            else if (GentryBondRules.Stance(Regard(former)) >= 0) Mark(clan, realm, "old_realm");
        }
        // 一代人没人出仕：久不见用，一代记一回
        if (IdleYears(clan) >= GentryHouseRules.IdleGrace &&
            bond.marks.All(mark => mark.key != "idle" || MarkYears(mark, World.world.getCurWorldTime()) >= GentryHouseRules.IdleGrace))
            Mark(clan, realm, "idle");
        foreach ((PersonView person, string _) in SeatsOf(realm, clan))
            if (person.Identity is { } identity && bond.court.Count < GentryBondRules.CourtCap && !bond.court.Contains(identity.id))
                bond.court.Add(identity.id);
        if (HoldsPeerage(clan) && GrantedBy(clan.house.peerage, realm)) bond.peerage = StandingPeerage(clan);
    }

    // 异族入主：这一朝的文化与郡望之城不是同一文化圈
    private static bool Foreign(CompanyRealm realm, City seat)
    {
        string own = LineOf(seat), theirs;
        try
        {
            theirs = InstitutionSystem.GetCultureLine(realm.Culture) ?? "";
        }
        catch
        {
            return false;
        }
        return own != "" && theirs != "" && own != theirs;
    }

    // 这一年里被新朝照用的旧族(年结记进那一朝的史书)
    private static readonly Dictionary<long, (CompanyRealm realm, string former, List<SpecificClan> clans)> RetainedNews = new();

    private static void Retain(SpecificClan clan, CompanyRealm realm, GentryBond former)
    {
        Mark(clan, realm, "retained");
        // 帝国换了皇族、国号没改的(禅代、篡位)，不写"本仕某朝"
        bool renamed = !string.IsNullOrEmpty(former.name) && former.name != realm.ShortName;
        NoteClan(clan, "clan_history_gentry_retained", string.Format(LM.Get(renamed ? "gentry_retained_clan" : "gentry_retained_clan_same"),
            JunWang(clan), former.name, realm.ShortName));
        if (!clan.gentry) return;
        if (!RetainedNews.TryGetValue(realm.Key, out var news)) RetainedNews[realm.Key] = news = (realm, former.name, new List<SpecificClan>());
        news.clans.Add(clan);
    }

    // 年结(FinishPass)：新朝照用了几家世家，记一笔
    private static void RecordRetained()
    {
        foreach ((CompanyRealm realm, string former, List<SpecificClan> clans) in RetainedNews.Values)
        {
            if (!realm.IsAlive || clans.Count == 0) continue;
            List<SpecificClan> ranked = clans.OrderByDescending(clan => clan.gentry_pedigree).ToList();
            string names = string.Join(LM.Get("list_separator"), ranked.Take(3).Select(JunWang));
            Record(Seat(ranked[0]), string.Format(LM.Get("gentry_retained_history"), realm.ShortName, former, names, clans.Count), clan: ranked[0]);
        }
        RetainedNews.Clear();
    }

    // 记一笔恩怨；同一种的并到一起，从当下重新淡
    // 受赐国姓的恩义(见 SurnameGrantSystem)
    internal static void MarkSurname(SpecificClan clan, Empire empire) => Mark(clan, empire, "surnamed");

    private static GentryBond Mark(SpecificClan clan, Empire empire, string key) => Mark(clan, CompanyRealm.Of(empire), key);

    private static GentryBond Mark(SpecificClan clan, CompanyRealm realm, string key)
    {
        if (clan == null || realm == null || !IsLanded(clan) && clan.bonds == null) return null;
        // 从前待过的旧朝只在旧账上添一笔，不改眼下的归属
        GentryBond bond = BondWith(clan, realm) ?? OpenBond(clan, realm);
        double now = World.world.getCurWorldTime();
        float weight = MarkWeights[key];
        BondMark mark = bond.marks.FirstOrDefault(found => found.key == key);
        if (mark == null)
        {
            bond.marks.Add(new BondMark { key = key, value = weight, at = now });
            if (bond.marks.Count > GentryBondRules.MarkCap) bond.marks.RemoveAt(0);
        }
        else
        {
            mark.value = GentryBondRules.Stack(Faded(mark, now), weight);
            mark.at = now;
        }
        Regards.Remove((clan.id, realm.Key));
        return bond;
    }

    private static float Faded(BondMark mark, double now) => GentryBondRules.Fade(mark.value, MarkYears(mark, now));

    public static int MarkYears(BondMark mark, double now) => now <= mark.at ? 0 : Mathf.FloorToInt((float)(now - mark.at) / 60f);

    // 还没淡尽的恩怨，分量大的在前(已收尾的旧朝按离开那年算)
    public static List<(BondMark mark, float value)> LiveMarks(GentryBond bond)
    {
        if (bond == null) return new List<(BondMark, float)>();
        double now = bond.Active ? World.world.getCurWorldTime() : bond.until;
        return bond.marks.Select(mark => (mark, value: Faded(mark, now))).Where(entry => Mathf.Abs(entry.value) >= 0.5f)
            .OrderByDescending(entry => Mathf.Abs(entry.value)).ToList();
    }

    // 恩义 -100~100(一月一算)
    public static float Regard(SpecificClan clan, CompanyRealm realm)
    {
        if (clan == null || realm == null) return 0f;
        double now = World.world.getCurWorldTime();
        var key = (clan.id, realm.Key);
        if (Regards.TryGetValue(key, out var cached) && now >= cached.at && Date.getMonthsSince(cached.at) < 1) return cached.value;
        float value = IsRoyal(clan, realm) ? 100f
            : GentryBondRules.Regard(Favor(realm), InOffice(clan), LiveMarks(BondWith(clan, realm)).Sum(entry => entry.value));
        if (Regards.Count > 4096) Regards.Clear();
        Regards[key] = (now, value);
        return value;
    }

    // 已收尾的那一朝：离开时的恩义(只剩恩怨可算)
    public static float Regard(GentryBond bond) => GentryBondRules.Regard(0f, 0, LiveMarks(bond).Sum(entry => entry.value));

    // 立场：1 亲附、0 中立、-1 离心
    public static int Stance(SpecificClan clan, CompanyRealm realm) => GentryBondRules.Stance(Regard(clan, realm));

    // 那一刻在哪一朝：帝国对得上的优先，再取最近开始的
    public static GentryBond BondAt(SpecificClan clan, double time, long empireId = -1L) =>
        clan?.bonds?.Where(bond => time >= bond.since && (bond.Active || time <= bond.until))
            .OrderByDescending(bond => empireId >= 0 && bond.empire_id == empireId).ThenByDescending(bond => bond.since).FirstOrDefault();

    // 郡望归哪一朝：帝国或独立王国
    public static CompanyRealm RealmOf(SpecificClan clan) => CompanyRealm.Of(Seat(clan));

    // 那份往来说的是哪一朝；国没了为空
    public static CompanyRealm RealmOf(GentryBond bond) => bond == null ? null
        : bond.empire_id >= 0 ? CompanyRealm.Of(ModClass.EMPIRE_MANAGER?.get(bond.empire_id))
        : CompanyRealm.Of(World.world.kingdoms?.get(bond.kingdom_id));

    #endregion

    #region 左右着什么

    // 本族出仕的人与官：帝国看中枢，王国看城守(世家同源各支合算，豪族只算本支)
    public static List<(PersonView person, string office)> SeatsOf(CompanyRealm realm, SpecificClan clan)
    {
        if (realm == null || clan == null) return new List<(PersonView, string)>();
        CourtPicture picture = Picture(realm);
        return picture.byClan.TryGetValue(clan.id, out var held) || picture.byLocal.TryGetValue(clan.id, out held)
            ? held : new List<(PersonView, string)>();
    }

    // 一座城因为大族少收的税、多出的守备(城市窗口、世家图层悬停)
    public static List<(string label, string value)> CitySway(City city)
    {
        var lines = new List<(string, string)>();
        int tax = Mathf.RoundToInt((1f - TaxFactor(city)) * 100f), defence = Mathf.RoundToInt((FortressFactor(city) - 1f) * 100f);
        if (tax > 0) lines.Add((LM.Get("city_gentry_tax"), $"−{tax}%"));
        if (defence > 0) lines.Add((LM.Get("city_gentry_defence"), $"+{defence}%"));
        return lines;
    }

    // 这一家给触动大族之利的改革添多少反对(合计见 ReformLean)
    public static float ReformResistance(SpecificClan clan) =>
        clan is { gentry: true } ? Mathf.Min(LeanOpposeCap, Influence(clan) / LeanPer * LeanOppose) : 0f;

    // 郡望在各城的大族，世家在前、势力大的在前(一月一算：图层每帧要用)
    private static readonly Dictionary<long, List<SpecificClan>> Seated = new();
    private static readonly List<SpecificClan> NoClans = new();
    private static double _seatedAt = -1d;

    public static List<SpecificClan> LeadingIn(City city)
    {
        double now = World.world.getCurWorldTime();
        if (_seatedAt < 0d || now < _seatedAt || Date.getMonthsSince(_seatedAt) >= 1)
        {
            _seatedAt = now;
            Seated.Clear();
            foreach (SpecificClan clan in SpecificClanManager._specificClans)
            {
                if (!IsLanded(clan) || clan.Count <= 0 || clan.gentry_seat_city_id < 0) continue;
                if (!Seated.TryGetValue(clan.gentry_seat_city_id, out var list)) Seated[clan.gentry_seat_city_id] = list = new List<SpecificClan>();
                list.Add(clan);
            }
            foreach (List<SpecificClan> list in Seated.Values)
                list.Sort((a, b) => a.gentry != b.gentry ? (a.gentry ? -1 : 1) : Influence(b).CompareTo(Influence(a)));
        }
        return city?.data != null && Seated.TryGetValue(city.data.id, out var found) ? found : NoClans;
    }

    #endregion

    #region 家史

    // 宗族大事记一条(宗族窗口家族往事用)；routine = 年年的门第流水，另计上限、不算大事
    private static void NoteClan(SpecificClan clan, string key, string content, bool routine = false)
    {
        clan.clan_history ??= new List<PersonalHistoryRecord>();
        double now = World.world.getCurWorldTime();
        clan.clan_history.Add(new PersonalHistoryRecord
        {
            timestamp = now, date = Date.getDate(now), content = content, event_key = key, major = !routine,
            empire_id = CurrentBond(clan)?.empire_id ?? RealmOf(clan)?.Empire?.data?.id ?? -1L
        });
        TrimHistory(clan, !routine, routine ? GentryBondRules.TrendCap : clan.gentry ? GentryBondRules.DeedCap : GentryBondRules.LocalDeedCap);
    }

    private static void TrimHistory(SpecificClan clan, bool major, int cap)
    {
        int extra = clan.clan_history.Count(record => record.major == major) - cap;
        for (int i = 0; extra > 0 && i < clan.clan_history.Count;)
        {
            if (clan.clan_history[i].major != major)
            {
                i++;
                continue;
            }
            clan.clan_history.RemoveAt(i);
            extra--;
        }
    }

    // 算得上做过的事：不含门第流水(旧档的流水也标着大事，按旧键认)
    public static bool IsDeed(PersonalHistoryRecord record) => record is { major: true } && record.event_key != "clan_history_gentry_cause";

    // 兴衰缘由(帝国世家页"近年兴衰"用)：门第流水与当场涨落的事
    public static bool IsCause(PersonalHistoryRecord record) => record?.event_key is { } key &&
        (key == TrendKey || key == "clan_history_gentry_cause" || key.StartsWith("gentry_cause_", StringComparison.Ordinal));

    // 换了支挂名、支脉承嗣：与各朝的往来、家史大事一并带过去
    private static void MovePast(SpecificClan from, SpecificClan to)
    {
        if (from.bonds != null && (to.bonds == null || to.bonds.Count < from.bonds.Count))
        {
            to.bonds = from.bonds;
            from.bonds = null;
        }
        if (from.clan_history == null) return;
        to.clan_history = from.clan_history.Where(IsDeed).Concat(to.clan_history ?? new List<PersonalHistoryRecord>())
            .GroupBy(record => (record.timestamp, record.content)).Select(group => group.First()).OrderBy(record => record.timestamp).ToList();
        TrimHistory(to, true, GentryBondRules.DeedCap);
    }

    // 上屏、进那一国的史书，点开看这一家(见 ScreenFeedPatch.OpenClan)
    private static void Herald(SpecificClan clan, Kingdom realm, string content)
    {
        ScreenFeedPatch.PendingClan = clan?.id ?? -1L;
        try
        {
            TranslateHelper.LogEventMessage(content, realm);
        }
        finally
        {
            ScreenFeedPatch.PendingClan = -1L;
        }
    }

    #endregion
}
