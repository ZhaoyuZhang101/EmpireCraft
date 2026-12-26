using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 藩国自有朝堂(用户 2026-12-23 "朝鲜还是有自己的完整的国家建制好点""相对独立的诸侯也可以走这一套，比如五代十国的吴越国"
// "霸府阶段封国公的都可以这么做""周朝战国也可以")：对内有完整的朝廷(底层是 Empire)，对外奉别人的正朔、称王不称帝。四种：
//   · 子天下之国(朝鲜、越南、琉球，见 SubTianxia)；
//   · 向本天下的共主称藩、自己另有一套朝堂的诸侯。与朝鲜不同：共主照样可以统一它，不派驻官，不赐天下名；不再称藩了可以称帝；
//   · 霸府时局里受封国公、王的镇(见 HegemonCourt.Serving)；
//   · 战国离开王畿的周诸侯(见 ZhouEraSystem.Detach)。
// 通用的规矩：
//   · 设朝堂：称藩而还没有朝堂的，城与人口够了自己设，不算称帝(见 Found)；
//   · 年号：自己不设，奉所属朝廷的年号。本天下的王朝被异族取代、亡了以后，一直沿用它末代的年号，改奉了新朝也不换，
//     直到又向一个本天下的王朝称藩；自己断了朝贡的不再用(见 Calendar)；
//   · 国号：受过赐号、有驻官或称藩久而忠顺的，全称改作"有明朝鲜国"(见 Bind)；
//   · 世子向所奉的朝廷请封(见 FiefHeirSystem)，国君隔几年入京述职(见 Audience)；
//   · 地图：国名、国界用赤铜色，国名上方写所奉朝廷的国号，君主标记用铁圈官帽。
// 数值在 GenealogyRules.json 的 vassal_court
public static class VassalCourt
{
    private static GenealogyRules.VassalCourts Rules => GenealogyRules.Config.vassal_court;

    private static bool Alive(Empire empire) => empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom?.data != null &&
                                                !empire.CoreKingdom.isRekt();

    // ───────── 身份 ─────────

    // 所奉的朝廷；不是藩国、没有宗主的为 null
    public static Empire LordOf(Kingdom kingdom)
    {
        Kingdom core = SubTianxia.Core(kingdom);
        if (core == null) return null;
        if (SubTianxia.Is(core)) return SubTianxia.StyledAsKing(core) ? SubTianxia.Suzerain(core)?.GetEmpire() : null;
        return HegemonCourt.ServedBy(core) ?? (ZhouEraSystem.IsDetachedVassal(core) ? ZhouEraSystem.SphereOf(core) : null) ?? Paramount(core);
    }

    // 向本天下受天命的王朝称藩的诸侯：那个王朝
    private static Empire Paramount(Kingdom core)
    {
        if (!core.HasTakenAlliance() || core.IsInEmpire() && !core.IsEmpire() || core.GetRegime()?.type != RegimeType.LvLing ||
            StateModernization.IsModernPower(core) || !RealmNamingSystem.IsHuaxia(core)) return null;
        Empire lord = core.GetTakenAllianceEmpire();
        return Alive(lord) && lord.CoreKingdom != core && SubTianxia.HoldsMain(lord.CoreKingdom, SubTianxia.TianxiaOf(core)) ? lord : null;
    }

    // 称王不称帝(立了朝廷的按中央)：宗主一时没了的，朝堂还在就还称王(见 Monthly 的称帝)
    public static bool StyledAsKing(Kingdom kingdom)
    {
        Kingdom core = SubTianxia.Core(kingdom);
        if (core == null) return false;
        if (SubTianxia.Is(core)) return SubTianxia.StyledAsKing(core);
        return core.IsEmpire() && core.GetOrCreate().vassal_court || LordOf(core) != null;
    }

    // 有自己朝堂的藩国：这个帝国其实是藩国的朝堂
    public static bool IsCourt(Empire empire) => empire?.data != null && StyledAsKing(empire.CoreKingdom);

    // 朝堂已立的诸侯可以接着(或再)向本天下受天命的王朝称藩(见 JapanCourt.MaySubmit)
    public static bool MaySubmit(Kingdom court, Empire suzerain) =>
        court?.data != null && court.IsEmpire() && court.GetOrCreate().vassal_court && Alive(suzerain) && suzerain.CoreKingdom != court &&
        SubTianxia.HoldsMain(suzerain.CoreKingdom, SubTianxia.TianxiaOf(court));

    // 官制、官名照所奉的朝廷(用户 2026-12-23 "官职也要符合时代""同步中央的制度就行"，见 CourtSystem.Stage)：那个朝廷；不是藩国、
    // 没有宗主的为 null。官名、铭牌、界线都要问，按中央缓存两秒
    public static Empire Model(Empire empire) => empire?.CoreKingdom == null ? null : Look(empire.CoreKingdom).lord;

    // StyledAsKing、Styled 的缓存版(两秒)，给每帧都问的画面与官名用
    public static bool Kingly(Kingdom kingdom) => Look(kingdom).king;

    public static bool Shown(Kingdom kingdom) => Look(kingdom).shown;

    private static readonly Dictionary<long, (float until, Kingdom of, Empire lord, bool king, bool shown)> Looks = new();

    private static (float until, Kingdom of, Empire lord, bool king, bool shown) Look(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return default;
        float now = UnityEngine.Time.unscaledTime;
        if (Looks.TryGetValue(kingdom.id, out var hit) && hit.until > now && ReferenceEquals(hit.of, kingdom)) return hit;
        if (Looks.Count > 4096) Looks.Clear();
        // 先占住：算的过程里又问到自己的，按还不是藩国答
        Looks[kingdom.id] = (now + 2f, kingdom, null, false, false);
        return Looks[kingdom.id] = (now + 2f, kingdom, LordOf(kingdom), StyledAsKing(kingdom), Styled(kingdom));
    }

    // 身份刚变(设朝堂、撤朝堂)：下次重算
    internal static void Refresh()
    {
        Looks.Clear();
        SubTianxia.ForgetNames();
    }

    // 地图上按藩国画(赤铜国名国界、铁圈官帽)：有朝堂的，和奉着哪个朝廷的
    public static bool Styled(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        if (HegemonCourt.RankOf(kingdom) >= HegemonRules.StageDuke) return true;
        Kingdom core = SubTianxia.Core(kingdom);
        return StyledAsKing(core) && (core.IsEmpire() || LordOf(core) != null);
    }

    // 国名上方的小字：所奉朝廷的国号(写法同 HegemonCourt.PlateTag)；没有为 null
    public static string Tag(Kingdom kingdom) =>
        LordOf(kingdom) is Empire lord
            ? OverallHelperFunc.JoinNameParts(OverallHelperFunc.LocalizeDirectPrefix(lord.data), lord.GetEmpireName())
            : HegemonCourt.PlateTag(kingdom);

    // 奉这个朝廷的各藩国(不含帝国成员)
    public static List<Kingdom> VassalsOf(Empire lord) => World.world?.kingdoms == null || !Alive(lord) ? new List<Kingdom>()
        : World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom != lord.CoreKingdom &&
                                                     SubTianxia.Core(kingdom) == kingdom && LordOf(kingdom) == lord).ToList();

    // 宗主与藩国(按中央；周室管不了的战国诸侯不算)：离心多少(0~1)，不是这层关系的为 -1。好感每月都算，走缓存
    private static float Bond(Kingdom one, Kingdom other)
    {
        float Under(Kingdom vassal, Kingdom lord) => Look(vassal).lord?.CoreKingdom == lord && SubTianxia.Core(vassal) == vassal && !ZhouEraSystem.IsDetachedVassal(vassal)
            ? UnityEngine.Mathf.Clamp01(vassal.GetOrCreate().leave_taken_alliance_preference) : -1f;
        if (one?.data == null || other?.data == null || one == other) return -1f;
        float leaving = Under(one, other);
        return leaving >= 0f ? leaving : Under(other, one);
    }

    // 是宗主与藩国：不算两个皇帝相争(见 GreatPowerDiplomacy.EmperorRivalry)
    public static bool Tied(Kingdom one, Kingdom other) => Bond(one, other) >= 0f;

    // 宗藩之谊：两边互有的好感，藩国越离心越薄(用户 2026-12-24 "这个关系也不对")
    public static int TieOpinion(Kingdom one, Kingdom other) => Rules.Tie(Bond(one, other));

    // 要向 lord 请立世子的藩国：周室管不了战国诸侯
    public static bool Petitions(Empire lord, Kingdom kingdom) =>
        lord != null && kingdom?.data != null && SubTianxia.Core(kingdom) == kingdom && LordOf(kingdom) == lord && !ZhouEraSystem.IsDetachedVassal(kingdom);

    // ───────── 每月 ─────────

    // 王国 AI 每月一查(见 SubTianxia.Monthly)
    public static void Monthly(Kingdom kingdom)
    {
        try
        {
            KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
            DynastyNaming.KeepStateOffices(kingdom);
            if (kingdom.IsInEmpire() && !kingdom.IsEmpire())
            {
                Forget(data);
                HegemonCourt.OpenCourt(kingdom);
                return;
            }
            if (HegemonCourt.Unserve(kingdom)) return;
            Empire lord = LordOf(kingdom);
            if (lord == null && data.era_lord == -1L && string.IsNullOrEmpty(data.era_name) && !kingdom.IsEmpire()) return;
            bool king = StyledAsKing(kingdom);
            if (kingdom.IsEmpire() && data.vassal_court && lord == null && Proclaim(kingdom, data)) return;
            Calendar(data, lord, king);
            Bind(kingdom, data, lord);
            if (!king) return;
            if (kingdom.IsEmpire()) Plain(kingdom.GetEmpire());
            else if (lord != null) Found(kingdom, data, lord);
            if (lord != null) Audience(kingdom, data, lord);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][藩国] {kingdom?.data?.name} 每月结算失败: {exception.Message}");
        }
    }

    // 称藩而没有朝堂的自己设：不算称帝，不引来不服的同盟
    private static void Found(Kingdom kingdom, KingdomExtension.KingdomExtraData data, Empire lord)
    {
        if (!Roomy(kingdom) || UnityEngine.Random.value >= Rules.found_chance || kingdom.hasEnemies() ||
            !kingdom.HasRulerPerson() || !kingdom.HasMainTitle() || !kingdom.hasCapital() || kingdom.IsLocalRebelling() || kingdom.IsFactionRebelling() ||
            TribalFissionService.IsTribal(kingdom) || !EmpireFormationService.HasImperialRule(kingdom)) return;
        Open(kingdom, data, lord);
    }

    // 城与人口够设朝堂的
    internal static bool Roomy(Kingdom kingdom) => Rules.Roomy(kingdom.cities?.Count ?? 0, EmpireFormationService.Population(kingdom));

    // 立起朝堂(底层是帝国)：国号照旧，不走称帝那一套
    internal static bool Open(Kingdom kingdom, KingdomExtension.KingdomExtraData data, Empire lord)
    {
        if (GameLibrary.EmpireCraftWorldLawLibrary.empirecraft_law_ban_empire.isEnabled() || ModClass.EMPIRE_MANAGER == null) return false;
        if (kingdom.hasAlliance()) kingdom.getAlliance().leave(kingdom);
        string name = kingdom.GetKingdomName();
        bool before = data.vassal_court;
        KingdomType rank = data.kingdomType;
        if (!SubTianxia.Is(kingdom)) data.vassal_court = true;
        Empire court = null;
        Empire.ScriptedFoundingName = name;
        try
        {
            court = ModClass.EMPIRE_MANAGER.NewEmpire(kingdom, allowCultureRival: true, suppressFoundingLog: true);
        }
        finally
        {
            Empire.ScriptedFoundingName = null;
        }
        if (court == null)
        {
            data.vassal_court = before;
            return false;
        }
        // 霸府里受封的国公、王：国号是天子所赐，记下来，日后朝廷没了也不自己改
        if (data.served_empire >= 0) court.data.granted_name = court.GetEmpireName();
        Refresh();
        data.court_rank = ZhouEraSystem.IsDetachedVassal(kingdom) ? rank.ToString() : "";
        Plain(court);
        EventRecorder.Record(court, string.Format(LM.Get("vassal_court_open_history"), name, lord?.GetEmpireName() ?? ""), logKingdom: kingdom);
        LogService.LogInfo($"[EmpireCraft][藩国] {name} 奉 {lord?.GetEmpireName()} 正朔，自设朝堂");
        return true;
    }

    // 藩国的朝堂不设年号；君主在史书里记作国王
    internal static void Plain(Empire court)
    {
        if (court?.data == null) return;
        if (!court.data.year_name_on_by_player && (court.data.has_year_name || !string.IsNullOrEmpty(court.data.year_name)))
        {
            court.data.has_year_name = false;
            court.data.year_name = "";
            court.data.empire_type_key = "";
        }
        if (court.data.currentHistory != null) court.data.currentHistory.styled_king = true;
        KingWording.Repair(court);
        SettlePeerage(court);
    }

    // 藩国君主的爵位(用户 2026-12-24 "爵位不是天子""藩王的")：底层虽是帝国，国公记作公、其余记作王，不记天子。
    // 旧档里已故各朝的族谱快照一并改一次
    internal static PeeragesLevel RulerLevel(Kingdom core) =>
        HegemonCourt.RankOf(core) == HegemonRules.StageDuke ? PeeragesLevel.peerages_3 : PeeragesLevel.peerages_2;

    private static void SettlePeerage(Empire court)
    {
        PeeragesLevel level = RulerLevel(court.CoreKingdom);
        Rank(court.EmperorPerson.Identity, level);
        if (court.data.king_ranked) return;
        court.data.king_ranked = true;
        foreach (EmpireCraftHistory reign in court.data.history ?? new List<EmpireCraftHistory>())
            if (reign != null && reign.styled_king && reign.identity_id > 0) Rank(EmpireCraft.Scripts.System.SpecificClanManager.getPerson(reign.identity_id), level);
    }

    private static void Rank(EmpireCraft.Scripts.System.PersonalClanIdentity person, PeeragesLevel level)
    {
        if (person != null) GentrySystem.SetLevel(person, level, current => current == PeeragesLevel.peerages_0);
    }

    // 在位的藩国君主爵位怎么写：同官称("南国公""吴越国王")；不是藩国朝堂的君主为 null
    public static string RulerPeerage(PersonView person)
    {
        Kingdom realm = KingdomRulers.RealmOf(person);
        if (realm?.data == null || !realm.IsEmpire() || !StyledAsKing(realm)) return null;
        string title = realm.GetOffice()?.GetName(realm);
        return string.IsNullOrWhiteSpace(title)
            ? ActorExtension.JoinRealmRank(realm.GetKingdomName(), TranslateHelper.GetPeerageTranslate(RulerLevel(realm)))
            : title;
    }

    // 不再有宗主的诸侯：近代的随即改制，其余隔一阵自己称帝
    private static bool Proclaim(Kingdom kingdom, KingdomExtension.KingdomExtraData data)
    {
        bool modern = StateModernization.IsModernPower(kingdom) || kingdom.GetRegime()?.type == RegimeType.Modern;
        // 乱世里国势撑不起帝号的接着称王(见 ThroneClaims)
        if (!modern && (UnityEngine.Random.value >= Rules.proclaim_chance || ThroneClaims.Short(kingdom) ||
                        // 入了主的照主天下的规矩：共主的朝廷还立着，不称帝(见 SubTianxia.Standing)
                        SubTianxia.Entered(kingdom) && EmpireFormationService.StandingCourt(kingdom) != null)) return false;
        Empire empire = kingdom.GetEmpire();
        string before = empire.GetEmpireFullName();
        data.vassal_court = false;
        // 身份变了先清缓存，不然国号后缀照旧取成"国"
        Refresh();
        Forget(data);
        empire.data.empire_type_key = "";
        if (empire.data.currentHistory != null) empire.data.currentHistory.styled_king = false;
        if (empire.EmperorPerson.Identity is { } sovereign) GentrySystem.SetLevel(sovereign, PeeragesLevel.peerages_0, _ => true);
        if (modern) return true;
        // 国号还是子天下法理的，照主天下的法理另定(见 SubTianxia.NameBarred)
        RealmNamingSystem.TryRetitlePlaceName(empire);
        empire.AdoptCourtNames();
        EventRecorder.Record(empire, string.Format(LM.Get("vassal_court_proclaim_history"), before, empire.GetEmpireFullName()), logKingdom: kingdom);
        return true;
    }

    // 去帝号称王(乱世里国势撑不住帝号，见 ThroneClaims)：朝廷照旧，不奉谁的正朔；做大了再称帝(见上)
    internal static bool Humble(Kingdom kingdom)
    {
        if (kingdom?.data == null || !kingdom.IsEmpire() || StyledAsKing(kingdom) || kingdom.GetEmpire() is not Empire empire) return false;
        string before = empire.GetEmpireFullName();
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        data.vassal_court = true;
        data.court_rank = "";
        empire.data.empire_type_key = "";
        ImperialLegitimacyChallengeService.EndRivalry(empire);
        Refresh();
        Plain(empire);
        EventRecorder.Record(empire, string.Format(LM.Get("throne_lapse_history"), before, empire.GetEmpireFullName()), logKingdom: kingdom);
        return true;
    }

    // 撤朝堂：各道的城并回本国，再撤帝国。按接续撤，国还在，不算亡国
    internal static void Fold(Kingdom kingdom)
    {
        if (kingdom?.data == null || !kingdom.IsEmpire() || kingdom.GetEmpire() is not Empire court) return;
        foreach (Kingdom member in court.kingdoms_list.ToList())
        {
            if (member?.data == null || member.isRekt() || member == kingdom || member.GetEmpire() != court ||
                member.IsLocalRebelling() || member.IsFactionRebelling() || JimiSystem.IsJimiAdministration(member)) continue;
            foreach (City city in member.cities.ToList())
                if (city?.data != null && !city.isRekt()) city.joinAnotherKingdom(kingdom);
        }
        EmpireManager.HandBackRealmTech(court);
        ModClass.EMPIRE_MANAGER.dissolveEmpire(court, continued: true);
        kingdom.GetOrCreate().vassal_court = false;
        kingdom.GetOrCreate().court_rank = "";
        Refresh();
    }

    // ───────── 年号与国号 ─────────

    private static void Forget(KingdomExtension.KingdomExtraData data)
    {
        data.era_name = "";
        data.era_since = -1d;
        data.era_lord = -1L;
        data.era_foreign = false;
        data.bound_to = "";
    }

    // 奉谁的年号(见类头)
    private static void Calendar(KingdomExtension.KingdomExtraData data, Empire lord, bool king)
    {
        if (!king)
        {
            Forget(data);
            return;
        }
        bool held = !string.IsNullOrEmpty(data.era_name), foreign = lord != null && DynastyOrigin.Foreign(lord);
        if (lord != null && lord.HasYearName() && (!foreign || !held || data.era_foreign))
        {
            data.era_name = lord.data.year_name;
            data.era_since = lord.YearNameSince;
            data.era_lord = lord.id;
            data.era_foreign = foreign;
            return;
        }
        if (!held || data.era_lord < 0) return;
        Empire source = ModClass.EMPIRE_MANAGER?.get(data.era_lord);
        bool stands = Alive(source) && !DynastyOrigin.Foreign(source);
        // 自己断了朝贡、改投别家的不再用；异族王朝的年号不留
        if (stands && lord != source || data.era_foreign && lord == null) Forget(data);
        // 所奉的王朝亡了、换成异族坐了天下：停在末代的年号上
        else if (!stands) data.era_lord = -1L;
    }

    // 所奉的年号纪年("崇祯十二年")；没有为空
    public static string YearText(Kingdom kingdom)
    {
        Kingdom core = SubTianxia.Core(kingdom);
        KingdomExtension.KingdomExtraData data = core?.GetOrCreate();
        return data == null || string.IsNullOrEmpty(data.era_name) || data.era_since < 0d ? ""
            : OverallHelperFunc.JoinNameParts(data.era_name, Date.getYearsSince(data.era_since) + 1 + LM.Get("Year"));
    }

    // 这一国记事用的年份：帝国的照帝国，没有的照所奉的年号
    public static string YearOf(Kingdom kingdom) => kingdom?.GetEmpire() is Empire empire ? empire.GetYearNameWithTime() : YearText(kingdom);

    // "有明朝鲜国"：受过赐号、有驻官的，或称藩久而忠顺的；离心了、换了宗主去掉。宗主亡于异族的，同年号一起留着
    private static void Bind(Kingdom kingdom, KingdomExtension.KingdomExtraData data, Empire lord)
    {
        string bound = data.bound_to ?? "";
        if (SubTianxia.BestowedName(kingdom).Length == 0) bound = "";
        else if (lord != null && !DynastyOrigin.Foreign(lord))
        {
            bool loyal = SubTianxia.Commanded(kingdom) ||
                         Rules.Bound(bound.Length > 0, kingdom.TakenAllianceYears(), data.leave_taken_alliance_preference);
            bound = loyal ? lord.GetEmpireName() ?? "" : "";
        }
        else if (string.IsNullOrEmpty(data.era_name) || data.era_foreign) bound = "";
        if (bound == (data.bound_to ?? "")) return;
        bool gained = bound.Length > 0 && string.IsNullOrEmpty(data.bound_to);
        data.bound_to = bound;
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(kingdom);
        if (gained)
            EventRecorder.Record(lord, string.Format(LM.Get("vassal_court_bound_history"), kingdom.GetKingdomName(), lord.GetEmpireName(),
                kingdom.GetKingdomFullName()), logKingdom: kingdom);
    }

    // 全称里用的国名："有明朝鲜"；没有尊称就是本名
    public static string FormalName(Kingdom kingdom, string name)
    {
        string bound = kingdom?.data == null || kingdom.isRekt() ? "" : kingdom.GetOrCreate().bound_to;
        return string.IsNullOrEmpty(bound) || string.IsNullOrEmpty(name) || SubTianxia.BestowedName(kingdom).Length == 0
            ? name : string.Format(LM.Get("vassal_court_bound_name"), bound, name);
    }

    // ───────── 入京述职 ─────────

    // 国君入朝：隔几年一次，有驻官的更勤。两边史书都记，离心减轻。霸府的国公、战国诸侯不去
    private static void Audience(Kingdom kingdom, KingdomExtension.KingdomExtraData data, Empire lord)
    {
        if (!kingdom.HasTakenAlliance() || lord.CoreKingdom.capital?.data == null || kingdom.hasEnemies() || lord.CoreKingdom.hasEnemies()) return;
        double now = World.world.getCurWorldTime();
        int years = data.audience_at < 0d || data.audience_at > now ? int.MaxValue : Date.getYearsSince(data.audience_at);
        PersonView ruler = kingdom.RulerPerson();
        if (!ruler.Alive || !ruler.Adult || !lord.EmperorPerson.Alive ||
            !Rules.Attends(years, SubTianxia.Commanded(kingdom), UnityEngine.Random.value)) return;
        data.audience_at = now;
        data.leave_taken_alliance_preference = Math.Max(0f, data.leave_taken_alliance_preference - Rules.audience_ease);
        string text = string.Format(LM.Get("vassal_court_audience_history"), kingdom.GetKingdomName(), ruler.Name, lord.GetEmpireName(),
            lord.CoreKingdom.capital.GetCityName());
        EventRecorder.Record(lord, text, logKingdom: kingdom);
        if (kingdom.IsEmpire())
        {
            Empire court = kingdom.GetEmpire();
            EventRecorder.Record(court, text, ruler, kingdom);
            EmperorTourSystem.GoAudience(court, lord.CoreKingdom.capital);
        }
        FactionPeople.Bio(ruler, text, default);
    }
}
