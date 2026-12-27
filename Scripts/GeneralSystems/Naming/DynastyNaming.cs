using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 华夏朝代演进下的行政区划与地方官称谓(阶段见 CourtSystem.Stage)，依历代实制：
//   周制：京畿就是本国，写本国国名；城称"邑"，长官邑宰；
//   郡县(秦汉魏晋)：京畿为"司州"；地方行政区为"州"，长官刺史；城称"郡"，长官太守；
//           军府长官都督(都督诸州军事)，都护府长官都护；羁縻地为"属国"，长官属国都尉；
//           禁军与镇戍：羽林中郎将、都尉、校尉、障尉；
//   三省六部(隋唐)：京畿为"京畿道"；地方为"道"，长官观察使；城称"县"，长官县令，府城府尹；
//           军府节度使、都护府都护、羁縻州刺史；禁军与镇戍沿用羽林大将军、都督、镇将、戍主；
//     宋制(剧本里的宋、金，或施行了"分路监司")：京畿为"京畿路"；地方为"路"，长官转运使；城长官知县，府城知府；
//   内阁(明)：京畿为"直隶省"；地方为"省"(承宣布政使司)，长官布政使；城称"县"，长官知县，府城知府；
//           军府长官总兵(镇守总兵官)，都护府改为"都司"、长官都指挥使；羁縻地为"宣慰司"，长官宣慰使；
//           禁军与镇戍：京营提督、都指挥使、参将、守备。
// 只改称谓(国名后缀、城名后缀、官名、地图标签)，不改国家类别与官职本身。
public static class DynastyNaming
{
    // 名称每帧都可能要用，阶段按帝国缓存两秒
    private static readonly Dictionary<long, (float until, HuaxiaCourtStage stage)> Cache = new();

    public static HuaxiaCourtStage StageOf(Empire empire)
    {
        if (empire == null || empire.isRekt()) return HuaxiaCourtStage.None;
        float now = Time.unscaledTime;
        if (Cache.TryGetValue(empire.id, out var hit) && hit.until > now) return hit.stage;
        HuaxiaCourtStage stage = CourtSystem.Stage(empire);
        Cache[empire.id] = (now + 2f, stage);
        return stage;
    }

    public static HuaxiaCourtStage StageOf(Kingdom kingdom)
    {
        if (kingdom?.data == null) return HuaxiaCourtStage.None;
        if (kingdom.IsInEmpire()) return StageOf(kingdom.GetEmpire());
        // 起兵脱离了帝国的军府、道，仗没打完还顶着原来的官职：官名照所反的那一朝
        return EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckKingdomType.IsRisenOffice(kingdom, kingdom.GetRegime())
            ? StageOf(kingdom.RebellionOriginEmpire()) : HuaxiaCourtStage.None;
    }

    // 国家类别后缀的文本键：律令制的直隶(京畿)与行政区按阶段改称
    // 华夏原始阶段(母系氏族至家天下，用原始政体)：称谓换成本土的部落联盟、邦、方国、共主、方伯、巫祝、族长，城称邑
    public static bool HuaxiaOrigin(Kingdom kingdom) =>
        kingdom?.data != null && !kingdom.isRekt() && (kingdom.GetRegime()?.type == RegimeType.HuaxiaOrigin ||
        kingdom.GetRegime()?.type == RegimeType.Origin && InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(kingdom)) == "Huaxia");

    // 华夏原始政体的部落联盟(见 RegimeType.HuaxiaOrigin)：称呼换成共主——皇帝→共主、皇室→共主氏族、帝国首府→共主都邑、
    // 索取皇位→争为共主(用户 2026-10-16 选"称呼改成共主")；有 "_huaxia_origin" 译文的键才换
    public static bool HuaxiaOriginEmpire(Empire empire) =>
        empire?.CoreKingdom?.GetRegime()?.type == RegimeType.HuaxiaOrigin;

    // 穿越政权(元老院选主席)：在位主席、历任主席(见 TransmigrantSystem.Governs)
    public static string Term(Empire empire, string key)
    {
        // 剧本定下的元首职位(满洲国皇帝照旧，英国国王、伊朗沙阿)：调用处都按文本键取，这里登记一个本帝国的键(见 RepublicSystem.CustomHeadTitle)
        if (key == "emperor" && RepublicSystem.CustomHeadTitle(empire) is string custom)
        {
            string customKey = "head_title_custom_" + empire.id;
            if (!LM.Has(customKey) || LM.Get(customKey) != custom) LM.AddToCurrentLocale(customKey, custom);
            return customKey;
        }
        // 藩国是王室(见 VassalCourt)
        if (key == "empire_clan" && VassalCourt.IsCourt(empire)) return "vassal_court_house";
        return TransmigrantSystem.Governs(empire) && LM.Has(key + "_transmigrant") ? key + "_transmigrant"
            : HuaxiaOriginEmpire(empire) && LM.Has(key + "_huaxia_origin") ? key + "_huaxia_origin" : key;
    }

    // 制度线专属称谓：日本线的国家类别、官名在文本键后加 "_japan"(天皇、国司、大名、国……见各政体 OfficialType.csv)
    public static string LineSuffix(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return null;
        // 游牧、阿拉伯只在原始阶段另有称谓(部落、首领、谢赫……见 Origin/OfficialType.csv)，没有译文的键照旧用政体原名
        return InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(kingdom)) switch
        {
            "Japan" => "_japan",
            "Youmu" => "_youmu",
            "Arabic" => "_arabic",
            _ => null
        };
    }

    // 文化专属称谓(用户 2026-10-19 选"加文化特性与节点过滤")：同一条制度线里个别文化另有叫法——印度走原始封建一线(以前走阿拉伯线)，
    // 不称至高王国、至高王，称帝国、大君(OriginFeudalism/OfficialType.csv 的 _india)；阿兹特克、林地部族不称大可汗、斡里朵。
    // 有 "<键>_<文化小写>" 译文的先用(见各政体 OfficialType.csv、制度节点名)；与制度线同名的文化(华夏、罗马、游牧、日本)用的就是
    // 线本身的称谓，不另找
    private static readonly Dictionary<string, string> CultureSuffixes = new();

    public static string CultureVariant(string key, string culture)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(culture)) return null;
        if (!CultureSuffixes.TryGetValue(culture, out string suffix))
        {
            suffix = string.Equals(InstitutionSystem.GetCultureLine(culture), culture, global::System.StringComparison.OrdinalIgnoreCase)
                ? ""
                : "_" + culture.ToLowerInvariant();
            CultureSuffixes[culture] = suffix;
        }
        if (suffix.Length == 0) return null;
        string variant = key + suffix;
        return LM.Has(variant) ? variant : null;
    }

    public static string CultureVariant(Kingdom kingdom, string key)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return null;
        // 剧本开局奉别教的古帝国，奉伊斯兰之前不称哈里发国、哈里发(见 CaliphateFaith)
        if (CaliphateFaith.PreIslamic(kingdom) && LM.Has(key + CaliphateFaith.PreIslamicSuffix)) return key + CaliphateFaith.PreIslamicSuffix;
        // 剧本定下的称谓样式(奥斯曼称帝国、苏丹，萨法维称沙阿，见 EmpireData.title_style)
        if (TitleStyle(kingdom) is string style && LM.Has(key + style)) return key + style;
        // 子天下之国改称帝国以后(见 SubTianxia)：不再用本文化称王的称谓，照华夏本来的(朝廷称帝国)
        if (SubTianxia.Imperial(kingdom)) return LM.Has(key + SubTianxia.ImperialSuffix) ? key + SubTianxia.ImperialSuffix : null;
        // 入了主、不再称王的照主天下的称谓(称朝)
        if (SubTianxia.Entered(kingdom) && !VassalCourt.Kingly(kingdom)) return null;
        string variant = CultureVariant(key, CultureService.GetRealmCulture(kingdom));
        // 藩国(见 VassalCourt)、法理台按地设的子天下，本文化没有专属称谓的：称王的通用称谓(国、国王、王后)
        if (variant == null && LM.Has(key + SubTianxia.KingSuffix) && VassalCourt.Kingly(kingdom)) variant = key + SubTianxia.KingSuffix;
        return variant;
    }

    // 多元帝国称帝国(见 MultiethnicTitleRules)：本称不是帝国的君主制各线——哈里发国、汗国、至高王国、日本的朝廷；
    // 华夏(本族或朝廷照华夏制度，称朝)、共和、原始部落、幕府、穿越、殖民、公司不在此列，封建制本来就称帝国
    public const string MultiethnicEmpireKey = "multiethnic_empire";

    private static bool MultiethnicRegime(RegimeType? type) =>
        type is RegimeType.Arabic or RegimeType.YouMu or RegimeType.NomadFeudalism or RegimeType.OriginFeudalism or RegimeType.LvLing;

    // 帝国年度结算(RealmNamingSystem.Yearly)：重定多元称帝国的记号，改了就重取国号后缀
    public static void YearlyMultiethnic(Empire empire)
    {
        if (empire?.data == null || empire.CoreKingdom == null || empire.CoreKingdom.isRekt()) return;
        bool was = empire.data.multiethnic_title, next = false;
        if (MultiethnicEligible(empire))
        {
            (int total, int foreign) = CompositeEmpireService.ForeignCities(empire);
            next = MultiethnicTitleRules.Styled(was,
                empire.data.composite_integration_stage >= CompositeEmpireIntegrationStage.CompositeEmpire, total, foreign);
        }
        if (next == was) return;
        empire.data.multiethnic_title = next;
        empire.data.empire_type_key = "";
    }

    private static bool MultiethnicEligible(Empire empire)
    {
        Kingdom core = empire.CoreKingdom;
        if (!MultiethnicRegime(core.GetRegime()?.type) || RepublicSystem.IsRepublic(empire)) return false;
        if (InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(core)) == "Huaxia") return false;
        string court = InstitutionSystem.GetPrimaryCulture(empire);
        return !CultureService.IsValidCulture(court) || InstitutionSystem.GetCultureLine(court) != "Huaxia";
    }

    // 这个国家是称帝国的多元帝国的中央(政体改了的等年度结算重定，这里先按政体拦)
    public static bool MultiethnicStyled(Kingdom core)
    {
        Empire empire = core?.GetEmpire();
        return empire?.data?.multiethnic_title == true && empire.CoreKingdom == core && MultiethnicRegime(core.GetRegime()?.type);
    }

    // 帝国中央的称谓样式后缀("_sultan")；成员与没定样式的为 null(称号只有中央有)
    public static string TitleStyle(Kingdom kingdom)
    {
        Empire empire = kingdom?.GetEmpire();
        string style = empire?.data?.title_style;
        return string.IsNullOrWhiteSpace(style) || empire.CoreKingdom != kingdom ? null : "_" + style;
    }

    // 帝国名按部落、部落联盟称的原始政体：华夏，连同从部落起步的游牧、阿拉伯
    public static bool TribalNaming(Kingdom kingdom)
    {
        if (HuaxiaOrigin(kingdom)) return true;
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.GetRegime()?.type != RegimeType.Origin) return false;
        return InstitutionSystem.GetCultureLine(CultureService.GetRealmCulture(kingdom)) is "Youmu" or "Arabic";
    }

    // 帝国名的类别：有共事的部落称部落联盟(见 TribalFissionService.Incorporate)，共事的部落都散了只称部落；进入家天下后称"朝"(夏、商)。
    // 10-26 起单个部落不再是帝国(只是国，国名后缀"部落"见 Origin/OfficialType.csv)，帝国只剩部落联盟；
    // 共事的部落取按月缓存的反查表(见 TribalFissionService.VassalsOf)，帝号每年重取一回也不再扫全部王国
    public static string HuaxiaOriginEmpireKey(Kingdom core) =>
        TribalFissionService.VassalsOf(core?.GetEmpire()).Count == 0 ? "Origin_empire_huaxia_tribe"
        : InstitutionSystem.IsEnacted(CultureService.GetRealmCulture(core), "huaxia_hereditary_kingship")
            ? "Origin_empire_huaxia_dynasty"
            : "Origin_empire_huaxia";

    // 兀鲁思只称汗国里宗王的封地(术赤兀鲁思、察合台兀鲁思；用户 2026-12-24 "兀鲁思这种后缀也感觉很泛滥""参考历史")：
    // 汗国本身称汗国，依附来的外姓部落照旧
    private const string UlusKey = "YouMu_kingdom_ulus";

    private static bool IsUlus(Kingdom kingdom)
    {
        Empire empire = kingdom?.data == null || kingdom.isRekt() ? null : kingdom.GetEmpire();
        return empire?.CoreKingdom != null && empire.CoreKingdom != kingdom && SplitsUluses(empire) &&
               kingdom.GetSpecificClan() is SpecificClan house && SpecificClanManager.SameLineage(house, empire.EmpireSpecificClan);
    }

    // 真游牧的汗国才分兀鲁思(见 EnfeoffmentHelper.UlusPartition)
    private static bool SplitsUluses(Empire empire) =>
        empire.CoreKingdom.GetRegime()?.type == RegimeType.YouMu && KingdomExtension.IsTrueNomad(empire.CoreKingdom);

    public static string KingdomTypeKey(Kingdom kingdom, KingdomType type)
    {
        // 穿越政体的大区：共同纲领以前叫特区(见 TransmigrantSystem.IsZone)
        if (type == KingdomType.Transmigrant_region && TransmigrantSystem.IsZone(kingdom)) return "Transmigrant_region_zone";
        // 元首制：核心改称帝国(见 Empire.IsPrincipate)
        if (type == KingdomType.ClassicalRepublic_centre && kingdom?.GetEmpire() is Empire principate &&
            principate.CoreKingdom == kingdom && principate.IsPrincipate() && LM.Has(type + "_principate"))
            return CultureVariant(kingdom, type + "_principate") ?? type + "_principate";
        // 多元帝国：国号后缀照中央的类别取的各线(阿拉伯、游牧)，中央自己的类别也称帝国(见 MultiethnicStyled)
        if (MultiethnicStyled(kingdom) && kingdom.GetRegime()?.centre_empire_separate == false) return MultiethnicEmpireKey;
        if (CultureVariant(kingdom, type.ToString()) is string cultureKey) return cultureKey;
        if (type == KingdomType.YouMu_kingdom && IsUlus(kingdom)) return UlusKey;
        if (LineSuffix(kingdom) is string lineSuffix && LM.Has(type + lineSuffix)) return type + lineSuffix;
        if (type is KingdomType.Origin_centre or KingdomType.Origin_kingdom && HuaxiaOrigin(kingdom) &&
            LM.Has(type + "_huaxia"))
            return type + "_huaxia";
        string key = type switch
        {
            KingdomType.LvLing_centre => "dynasty_capital",
            KingdomType.LvLing_province => "dynasty_province",
            KingdomType.LvLing_jimizhou => "dynasty_jimi",
            KingdomType.LvLing_duhufu => "dynasty_duhufu",
            KingdomType.LvLing_zhili => "dynasty_zhili",
            _ => null
        };
        if (key == null) return type.ToString();
        return StagedKey(key, kingdom) ?? type.ToString();
    }

    // 宋制：三省六部阶段里行政区称"路"的帝国(宋、金，见 KingdomExtraData.circuit_lu)，称谓先找 "_song" 的，没有的照唐
    // (用户 2026-12-11 "宋朝是路，唐朝是道"：以前宋金各路显示成"两浙西路 道")
    private const string SongStage = "song";

    // 施行了"分路监司"的帝国也称路(用户 2026-12-22 "行政区的路也可以加上"，见 SongStatecraft)
    private static bool CircuitLu(Kingdom kingdom)
    {
        Empire empire = kingdom?.data != null && kingdom.IsInEmpire() ? kingdom.GetEmpire() : null;
        // 藩国照所奉的朝廷(见 VassalCourt.Model)
        empire = VassalCourt.Model(empire) ?? empire;
        Kingdom core = empire?.CoreKingdom ?? kingdom;
        return core?.data != null && core.GetOrCreate().circuit_lu || CircuitInstitution(empire);
    }

    // 同阶段一样按帝国缓存两秒
    private static readonly Dictionary<long, (float until, bool lu)> CircuitCache = new();

    private static bool CircuitInstitution(Empire empire)
    {
        if (empire == null || empire.isRekt()) return false;
        float now = Time.unscaledTime;
        if (CircuitCache.TryGetValue(empire.id, out var hit) && hit.until > now) return hit.lu;
        bool lu = SongStatecraft.Circuits(empire);
        CircuitCache[empire.id] = (now + 2f, lu);
        return lu;
    }

    // 行政区名里现成的类别字：剧本写的是全名("岭南道""两浙西路")，用时只取地名，类别交给政区类型的后缀
    // (用户 2026-12-18 截图满图"岭南道军"："剧本里面为什么不用我的道一级的制度""明明有现成的后缀")：
    // 设道时仍是"岭南道"，改了军府是"岭南军"，往后改了省是"岭南省"。"州"字不去：幽州军、凉州军本来就这么叫
    private static readonly string[] CircuitKeys = { "dynasty_province_tang", "dynasty_province_song", "dynasty_province_ming" };

    public static string CircuitPlace(string name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return name;
        foreach (string key in CircuitKeys)
        {
            string tail = LM.Get(key);
            if (!string.IsNullOrEmpty(tail) && name.Length > tail.Length && name.EndsWith(tail, global::System.StringComparison.Ordinal))
                return name.Substring(0, name.Length - tail.Length).TrimEnd();
        }
        return name;
    }

    private static string StagedKey(string key, Kingdom kingdom)
    {
        HuaxiaCourtStage stageOf = StageOf(kingdom);
        string stage = StageSuffix(stageOf);
        if (stage == null) return null;
        if (stageOf == HuaxiaCourtStage.Tang && CircuitLu(kingdom) && LM.Has($"{key}_{SongStage}")) return $"{key}_{SongStage}";
        return LM.Has($"{key}_{stage}") ? $"{key}_{stage}" : null;
    }

    private static string StageSuffix(HuaxiaCourtStage stage) => stage switch
    {
        HuaxiaCourtStage.Zhou => "zhou",
        HuaxiaCourtStage.Han => "han",
        HuaxiaCourtStage.Tang => "tang",
        HuaxiaCourtStage.Ming => "ming",
        _ => null
    };

    // 藩国朝堂里官名、官署名的文本键(用户 2026-12-23 "官职也要符合时代""同步中央的制度就行")：按所奉朝廷眼下的官制分档，
    // 先找"键_文化_阶段"(汉制 han、唐宋制 tang、明制 ming)，再找"键_文化"，再是通用的藩国叫法；都没有的为 null，照中央的叫法
    public static string VassalKey(string key, Kingdom owner)
    {
        if (string.IsNullOrEmpty(key) || owner?.data == null || owner.isRekt() || !VassalCourt.Kingly(owner)) return null;
        string stage = StageSuffix(StageOf(owner)), culture = SubTianxia.Core(owner) is Kingdom core ? CultureService.GetRealmCulture(core) : null;
        string local = string.IsNullOrEmpty(culture) ? key : $"{key}_{culture.ToLowerInvariant()}";
        if (local != key)
        {
            if (stage != null && LM.Has($"{local}_{stage}")) return $"{local}_{stage}";
            if (LM.Has(local)) return local;
        }
        // 自己没有一套官名的(吴越、国公这类)：比朝廷降一等，六部称曹、三省称府，用王府长史司(用户 2026-12-24 "这个是藩王规格的朝堂吗")
        string plain = key + SubTianxia.KingSuffix;
        if (stage != null && LM.Has($"{plain}_{stage}") && !OwnOffices(culture, stage)) return $"{plain}_{stage}";
        return LM.Has(plain) ? plain : null;
    }

    // 这种文化有没有配自己的藩国官名(朝鲜、越南、琉球、日本)：看节度使那一档
    private static bool OwnOffices(string culture, string stage)
    {
        if (string.IsNullOrEmpty(culture)) return false;
        string probe = $"LvLing_officiallevel_6_{culture.ToLowerInvariant()}";
        return LM.Has(probe) || LM.Has($"{probe}_{stage}");
    }

    // 春秋、战国诸侯的官名、官署名(用户 2026-12-23 "春秋战国时期的诸侯的官制不大一样")：不照王室的太师、太傅、太保。先找
    // "键_国别_时代"、"键_国别"(楚的令尹、秦的大良造、晋的中军将……哪国用哪套见 ZhouRules.json 的 state_offices)，再找"键_时代"；
    // 不是周室诸侯、西周的为 null。周室直辖的郡、王畿照旧
    public static string StateKey(string key, Kingdom owner)
    {
        if (string.IsNullOrEmpty(key) || SubTianxia.Core(owner) is not Kingdom core) return null;
        // 在周室里的诸侯自己就是一国；立了朝堂的连同它的郡按中央
        if (core.GetEmpire() is Empire own && own.CoreKingdom == core && ZhouEraSystem.Applies(own))
        {
            if (owner == core || owner.GetKingdomType() == KingdomType.ZhouFeudalism_jun)
            {
                // 诸侯代周称王天下、仍行分封的：接着用本国那一套(周室自己没有记号)
                string kept = core.GetOrCreate().state_offices;
                return string.IsNullOrEmpty(kept) ? null : LM.Has($"{key}_{kept}_warring") ? $"{key}_{kept}_warring" : LM.Has($"{key}_{kept}") ? $"{key}_{kept}" : null;
            }
            core = owner;
        }
        if (ZhouEraSystem.SphereOf(core) is not Empire sphere || sphere.CoreKingdom == core) return null;
        int era = ZhouEraSystem.Era(sphere);
        if (era is not (ZhouEraSystem.Spring or ZhouEraSystem.Warring)) return null;
        string stage = era == ZhouEraSystem.Spring ? "spring" : "warring", state = ZhouRules.Config.OfficeStyle(core.GetKingdomName());
        if (state != null)
        {
            if (LM.Has($"{key}_{state}_{stage}")) return $"{key}_{state}_{stage}";
            if (LM.Has($"{key}_{state}")) return $"{key}_{state}";
        }
        return LM.Has($"{key}_{stage}") ? $"{key}_{stage}" : null;
    }

    // 诸侯出身的朝廷改行郡县、称了帝，官名仍沿用本国的(用户 2026-12-23 "秦制, 齐制, 楚制都各不相同, 他们称帝后呢")：秦是丞相、国尉、奉常，
    // 楚仍是令尹、上柱国，齐仍是相国、大司马。只在汉制这一档；改行三省、内阁以后照新制(记号随即清掉，见 KeepStateOffices)
    public static string DynasticStateKey(string key, Kingdom owner)
    {
        if (SubTianxia.Core(owner) is not Kingdom core) return null;
        string kept = core.GetOrCreate().state_offices;
        return !string.IsNullOrEmpty(kept) && LM.Has($"{key}_{kept}_state") && StageOf(owner) == HuaxiaCourtStage.Han ? $"{key}_{kept}_state" : null;
    }

    // 每月(见 VassalCourt.Monthly)：周室的诸侯记下自己用的是哪一国的官名；进了三省、内阁制的清掉
    public static void KeepStateOffices(Kingdom kingdom)
    {
        KingdomExtension.KingdomExtraData data = kingdom.GetOrCreate();
        if (ZhouEraSystem.SphereOf(kingdom) is Empire sphere)
        {
            if (sphere.CoreKingdom != kingdom && ZhouRules.Config.OfficeStyle(kingdom.GetKingdomName()) is string style) data.state_offices = style;
        }
        else if (!string.IsNullOrEmpty(data.state_offices) && StageOf(kingdom) is (HuaxiaCourtStage.Tang or HuaxiaCourtStage.Ming)) data.state_offices = "";
    }

    // 官署名的文本键(六部、三省、都察院……见各政体 SystemConfig.json 的 pre)
    public static string OfficeKey(string pre, NanoObject meta)
    {
        if (string.IsNullOrEmpty(pre)) return pre;
        Kingdom owner = meta switch { Kingdom k => k, City town => town.kingdom, Army army => army.getKingdom(), _ => null };
        return owner == null ? pre : StateKey(pre, owner) ?? VassalKey(pre, owner) ?? pre;
    }

    // 官名(品级)的文本键：地方官、军府、禁军镇戍按阶段改称；没有对应的历代称谓时用政体原名
    public static string RankKey(RegimeType regime, int officeType, NanoObject meta)
    {
        string key = $"{regime}_officiallevel_{officeType}";
        Kingdom owner = meta switch { Kingdom k => k, City town => town.kingdom, Army army => army.getKingdom(), _ => null };
        // 霸府时局里受封国公的镇：是国不是王爵(见 HegemonCourt.Bestow)
        if (regime == RegimeType.LvLing && officeType == 5 && meta is Kingdom lord && HegemonCourt.RankOf(lord) == HegemonRules.StageDuke)
            return "tang_peerage_guogong";
        // 国公自立了朝堂的：君主仍是国公，正室称夫人(见 VassalCourt)
        if (regime == RegimeType.LvLing && officeType is (0 or 13) && owner?.IsEmpire() == true && HegemonCourt.RankOf(owner) == HegemonRules.StageDuke)
            return officeType == 0 ? "tang_peerage_guogong" : "ZhouFeudalism_officiallevel_15";
        // 战国诸侯自立了朝堂的：国君照原来的爵位，称了王的称王
        if (regime == RegimeType.ZhouFeudalism && officeType == 0 && owner?.IsEmpire() == true && ZhouEraSystem.IsDetachedVassal(owner))
            return ZhouEraSystem.IsKing(owner) ? "ZhouFeudalism_officiallevel_wang" : "ZhouFeudalism_officiallevel_" + ZhouEraSystem.PeerageOffice(owner);
        // 八旗多元制的官名(议政王大臣、总督、都统……)，没配的照律令(见 BannerSystem)
        if (regime == RegimeType.LvLing && LM.Has($"Banner_officiallevel_{officeType}") && BannerSystem.Practices(owner))
            return $"Banner_officiallevel_{officeType}";
        // 穿越政体的大区区长：共同纲领以前是特区区长
        if (officeType == 4 && regime == RegimeType.Transmigrant && TransmigrantSystem.IsZone(owner) && LM.Has(key + "_zone"))
            return key + "_zone";
        // 穿越政体废执委会改元老院内阁以后，首领称元老院主席(见 TransmigrantSystem)
        if (officeType == 0 && regime == RegimeType.Transmigrant && TransmigrantSystem.StageOf(owner) >= 5 && LM.Has(key + "_cabinet"))
            return key + "_cabinet";
        // 元首制：帝国核心的首领称元首(见 Empire.IsPrincipate)
        if (officeType == 0 && regime == RegimeType.ClassicalRepublic && owner?.GetEmpire() is Empire ownerEmpire &&
            ownerEmpire.CoreKingdom == owner && ownerEmpire.IsPrincipate() && LM.Has(key + "_principate")) key += "_principate";
        if (regime == RegimeType.ZhouFeudalism && (officeType <= 4 || officeType == 9 && meta is City) && StateKey(key, owner) is string stateKey) return stateKey;
        if (regime == RegimeType.LvLing && officeType is (8 or >= 23) && (officeType != 8 || meta is City) && DynasticStateKey(key, owner) is string dynasticKey) return dynasticKey;
        if (regime is (RegimeType.LvLing or RegimeType.ZhouFeudalism) && VassalKey(key, owner) is string vassalKey) return vassalKey;
        // 斯拉夫的皇帝称沙皇；希腊没有帝都的称专制君主(见 WesternTitles)
        if (officeType == 0 && regime == RegimeType.Feudalism && WesternTitles.FeudalCore(owner) &&
            WesternTitles.CrownWord(owner) is string crownWord) return crownWord;
        if (CultureVariant(owner, key) is string cultureKey) return cultureKey;
        if (LineSuffix(owner) is string lineSuffix && LM.Has(key + lineSuffix)) return key + lineSuffix;
        if (regime == RegimeType.Origin)
            return owner != null && HuaxiaOrigin(owner) && LM.Has(key + "_huaxia") ? key + "_huaxia" : key;
        if (regime == RegimeType.ZhouFeudalism)
        {
            // 春秋僭越、战国相王：诸侯国君改称王
            if (officeType is >= 5 and <= 8 && meta is Kingdom realm && ZhouEraSystem.IsKing(realm) &&
                realm.GetKingdomType() != KingdomType.ZhouFeudalism_jun)
                return "ZhouFeudalism_officiallevel_wang";
            return officeType == 9 && meta is City && LM.Has(key + "_zhou") ? key + "_zhou" : key;
        }
        if (regime != RegimeType.LvLing || officeType < 6 || officeType > 12) return key;
        City city = meta as City;
        Kingdom kingdom = meta switch
        {
            Kingdom realm => realm,
            City town => town.kingdom,
            Army army => army.getKingdom(),
            _ => null
        };
        HuaxiaCourtStage stageOf = StageOf(kingdom);
        string stage = StageSuffix(stageOf);
        if (stage == null) return key;
        KingdomType realmType = kingdom?.GetKingdomType() ?? KingdomType.default_country_post;
        // 宋制(行政区称路)：有 "_song" 称谓的先用(转运使、知县、知府)；都护府、羁縻州照唐
        if (stageOf == HuaxiaCourtStage.Tang && CircuitLu(kingdom) &&
            realmType != KingdomType.LvLing_duhufu && realmType != KingdomType.LvLing_jimizhou)
        {
            string song = officeType == 8 && city != null && city.kingdom?.capital == city &&
                          city.GetCitySuffixKey() == "city_suffix_prefecture"
                ? $"{key}_fu_{SongStage}"
                : $"{key}_{SongStage}";
            if (LM.Has(song)) return song;
        }
        string variant = officeType switch
        {
            6 when realmType == KingdomType.LvLing_duhufu => $"{key}_duhufu_{stage}",
            8 when city == null && realmType == KingdomType.LvLing_jimizhou => $"{key}_jimi_{stage}",
            8 when city != null && realmType == KingdomType.LvLing_jimizhou => null,
            8 when city != null && city.kingdom?.capital == city && city.GetCitySuffixKey() == "city_suffix_prefecture" =>
                $"{key}_fu_{stage}",
            _ => $"{key}_{stage}"
        };
        return variant != null && LM.Has(variant) ? variant : key;
    }

    // 城名后缀的文本键；不按朝代改称时返回 null
    public static string CitySuffixKey(City city)
    {
        Kingdom kingdom = city?.kingdom;
        Regime regime = kingdom?.GetRegime();
        if (regime == null) return null;
        if (regime.type == RegimeType.ZhouFeudalism || HuaxiaOrigin(kingdom)) return "city_suffix_yi";
        // 穿越政体元老院内阁以后：都城与经济重镇设特别市(见 TransmigrantSystem.SpecialCity)
        if (regime.type == RegimeType.Transmigrant && TransmigrantSystem.SpecialCity(city)) return "city_suffix_special_city";
        if (regime.type == RegimeType.LvLing && kingdom.GetKingdomType() != KingdomType.LvLing_jimizhou &&
            StageOf(kingdom) == HuaxiaCourtStage.Han) return "city_suffix_commandery";
        return null;
    }

    // 帝国展开时京畿那一块的地图标签：郡县以后写司州/京畿道/直隶省；周制返回空串(写本国国名)；
    // 没有朝代演进的返回 null(照旧写首都城名)
    public static string CapitalRegionLabel(Kingdom core)
    {
        HuaxiaCourtStage stage = StageOf(core);
        if (stage == HuaxiaCourtStage.Zhou) return "";
        string key = StagedKey("dynasty_capital", core);
        return key != null ? LM.Get(key) : null;
    }
}
