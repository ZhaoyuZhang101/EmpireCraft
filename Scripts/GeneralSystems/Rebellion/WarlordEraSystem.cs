using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 军阀时期：现代政体第一次统一某个天下(控制 70% 以上城市)之后，这个天下再分裂出来的政权不是正常国家。
// 以天下为单位(用户 2026-10-29 "军阀什么的和唯一中央政府也只看天下，现在不看帝国核心了")：统一、分裂、中央、临时政府、
// 易帜归附、内战、组建政府的名额都按天下(TianxiaSystem.Lead)算，时期状态记在天下的主核心上；没并进联合天下的帝国核心
// 自成一个天下，和以前一样。古代开国雄主的归附、讨伐仍按帝国核心(见 IsCoreHolder)。
// 配置了 strong_unification 政治特质的文化更严格：进入现代政体后、第一次统一之前就已是军阀时期，
// 统一者才得到"统一"记录和正式国号。华夏默认配置该特质，其他文化也可在 CultureRule.jsonc 中启用。
//
// "正常国家"指组建了政府(帝国层对象；现代不叫称帝，叫组建政府)的政权。同一个天下里，每种理念可以有
// 一个代表它的政府(如中华天下里同时有代表资本主义与共产主义的两个政府)：
//   · 组建：同一理念的势力里实力最强的才能组建政府，已有政府代表该理念时别的同理念势力不能再组建(CanFormGovernment)；
//   · 中央：各理念代表政府里实力最强的，是正常国家；华夏以天下名加正式后缀为国号(如中华民国，见 RealmNamingSystem.Modern)，
//     其他文化以帝国核心名；
//   · 其他理念的代表政府：同样是正常国家，以"省份名 + 本理念的临时政府称呼"为国号，享有正常国家的全部机制。
//     强统一文化的中央照旧是正常国家；其他文化多个政府对峙时，中央也只是临时政府；
//   · 同一理念的第二个政府：较弱的撤销政府、退回地方武装(革命建立的政府除外，见 DemoteWarlordGovernments)；
//   · 各理念的代表政府对同理念、未组建政府的势力有吸引力，它们会易帜归附成为附庸(AttractSameIdeology)；
//   · 与中央理念截然不同(光谱距离 ≥ 90)的异见势力也可联合另立政府并向中央开战(TryFormCoalition)；
//   · 地方武装：其余尚未组建政府的现代势力，不论有无法理都按理念命名(中间派军阀、社会主义人民武装等)。
//     法理只提供日后组建政府的资格，不会把所有地方势力强行显示成军阀。
//   · 再次统一(70%)结束军阀时期；分裂满模组设置里的年数(默认 200，0 = 永远不分家)后承认分治，各国恢复正常国号。
//   · 正式建政：临时政府立足几年后各自制宪转正(名分与争夺分开，见 Formalize)，照旧争夺中央；
//     各政府都转了正又多年不动干戈的，互相承认、提前分治(见 TryRecognizeStandoff)。
// 每年全图扫描一次，结果缓存成"帝国 → 身份"，国号查询只查缓存。
public static partial class WarlordEraSystem
{
    private enum Role { Central, Provisional, Formal, Warlord }

    private const float UnifyShare = 0.7f;
    internal const float OppositeIdeologyDistance = 90f;
    private const float CoalitionStrengthShare = 0.6f;
    private const float SoloRivalShare = 0.5f;
    private const float CoalitionChance = 0.2f;
    // 同理念势力每年易帜归附的最高概率(中央相对实力越强越接近这个值)，调低以免中央不战而统一
    private const float AttractionChance = 0.15f;
    // 异理念势力归附中央的最高概率：同理念的三分之一，一城的地方武装平均二十年左右才易帜
    private const float CrossIdeologyAttractionChance = 0.05f;

    private static readonly Dictionary<long, (EmpireCore core, Role role)> Roles = new();
    private static object _world;
    private static double _lastScan = -1d;

    public const string StrongUnificationTrait = "strong_unification";

    public static bool HasStrongUnification(string culture) =>
        culture.HasPoliticalTrait(StrongUnificationTrait);

    // 势力所在的天下(按都城)
    public static EmpireCore RealmOf(Kingdom kingdom) => kingdom?.capital == null ? null : TianxiaSystem.LeadOf(kingdom.capital);

    // 天下眼下记着的中央政府(没有返回 null)
    public static Empire CentralOf(EmpireCore lead) => lead == null ? null : GetLiving(TianxiaSystem.Lead(lead)?.central_empire_id ?? -1L);

    private static (Dictionary<Kingdom, int> held, int total) RealmHolders(EmpireCore lead) => TianxiaSystem.Holdings(lead);

    // 天下的名号(临时政府以法统自居、诊断与史册)：华夏现代用天下之名，其余用主核心名
    private static string RealmName(Empire empire, EmpireCore lead) =>
        RealmNamingSystem.ModernRealmName(empire, lead) ?? RealmNamingSystem.NationalName(lead) ??
        EmpireCoreNamingSystem.GetCoreBaseName(lead);

    #region 国号

    // 该政府眼下是否为军阀时期的临时政府(与 DecorateName 的判定一致)
    public static bool IsProvisionalGovernment(Empire empire)
    {
        if (empire?.data == null || empire.CoreKingdom == null) return false;
        if (ReferenceEquals(_world, World.world) && Roles.TryGetValue(empire.id, out var entry))
            return entry.role == Role.Provisional;
        return ChildOfOpenContest(empire, out _) && !Formalized(empire);
    }

    // 正式建政(用户 2026-11-24 "很多临时政府迟迟不成立正式政府")：名分与争夺分开。
    // 以前临时政府要占到天下七成、或分裂满设置里的年数(默认二百年)才转正，几十上百年一直叫"某某临时政府"、施行临时约法；
    // 没有争夺可言的天下(非强统一文化第一次统一之前、已承认分治之后)连这两条路都不走，同一天下里后组建的政府永远转不了正。
    // 现在：
    //   · 没有争夺可言的天下里，后组建的政府不算临时政府(子核心只是技术记录)；
    //   · 争夺中的临时政府立足满 ProvisionalYears 年、眼下不在内战里(满 ProvisionalMaxYears 年不论)，各自制宪、颁布正式宪法，
    //     以"天下名 + 本理念的国号后缀"为号(后缀与中央相同的括注都城)，照旧与别家争夺中央；
    //   · 没人争的中央本就是正式政府，日后有人另立也不倒回临时政府。
    private const int ProvisionalYears = 5, ProvisionalMaxYears = 12;
    // 各理念的代表政府都已正式建政、彼此 StandoffYears 年不动干戈：互相承认，分治成为定局
    // (不必等满设置里的年数；设置为 0 = 永远不分家时不走这条)
    private const int StandoffYears = 40;

    private static bool Formalized(Empire empire) => empire?.data?.constitutional_economy?.formal_government_at >= 0d;

    // 这个天下眼下有没有"争夺中央"可言(与 UpdateRealm 进军阀时期的口径一致)
    private static bool ContestOpen(EmpireCore lead) =>
        lead != null && !lead.split_recognized &&
        (lead.modern_unified_at >= 0d || HasStrongUnification(lead.default_culture));

    // 自己的子核心仍挂在争夺中的正规核心下(不在 Roles 缓存里的政府按这个判：附庸政府的城并入宗主统计、年度扫描还没轮到)
    private static bool ChildOfOpenContest(Empire empire, out EmpireCore lead)
    {
        EmpireCore ownCore = EmpireCoreManager.Get(empire);
        EmpireCore parent = ownCore?.warlord_parent_core_id > 0 ? EmpireCoreManager.Get(ownCore.warlord_parent_core_id) : null;
        lead = parent == null ? null : TianxiaSystem.Lead(parent) ?? parent;
        return ContestOpen(lead);
    }

    // 已正式建政、仍与别家争夺中央的政府：天下名 + 本理念的国号后缀；后缀与中央相同的括注都城
    private static string FormalName(Empire empire, EmpireCore core, string baseName)
    {
        string name = CentralStyleName(empire, core, baseName);
        Empire central = CentralOf(core);
        if (central == null || central == empire || central.CoreKingdom == null) return name;
        string own = empire.CoreKingdom.GetOrCreate().ideology_country_suffix ?? "";
        string theirs = central.CoreKingdom.GetOrCreate().ideology_country_suffix ?? "";
        if (!string.Equals(own, theirs, StringComparison.Ordinal)) return name;
        City seat = empire.CoreKingdom.capital;
        string capital = seat?.EnsureCityCoreName();
        if (string.IsNullOrWhiteSpace(capital)) capital = seat?.GetCityName();
        return string.IsNullOrWhiteSpace(capital) ? name : string.Format(LM.Get("provisional_seat_suffix"), name, capital);
    }

    public static string DecorateName(Empire empire, string baseName)
    {
        if (empire?.data == null || empire.CoreKingdom == null ||
            empire.CoreKingdom.HasCustomCountryNaming()) return baseName;
        if (ReferenceEquals(_world, World.world) && Roles.TryGetValue(empire.id, out var entry))
        {
            string centralName = CentralStyleName(empire, entry.core, baseName);
            return entry.role switch
            {
                Role.Central => centralName,
                Role.Provisional => ProvisionalGovernmentName(empire, entry.core),
                Role.Formal => FormalName(empire, entry.core, baseName),
                _ => WarlordEmpireName(empire, entry.core, baseName)
            };
        }

        // 附庸政府的城市会被控制权统计并入最上层宗主，因此它可能不出现在 Roles 缓存里；
        // 只要自己的临时核心仍挂在争夺中的正规核心下，就仍应显示理念临时政府名称(已正式建政的用正式国号)。
        if (!ChildOfOpenContest(empire, out EmpireCore lead)) return baseName;
        return Formalized(empire) ? FormalName(empire, lead, baseName) : ProvisionalGovernmentName(empire, lead);
    }

    // 所有尚未组建政府的现代独立势力统一走理念地方武装词表；有无法理只影响建政资格。
    public static bool TryGetNonGovernmentKingdomName(Kingdom kingdom, out string name)
    {
        name = "";
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.GetRegime()?.type != RegimeType.Modern ||
            kingdom.IsEmpire() || kingdom.IsInEmpire() || kingdom.GetAdministrativeTitle() != null || Dependent(kingdom)) return false;
        // 正在造反的(农民军、起义军、某某叛乱)用自己的叛军名号，打赢独立之后才按军阀称呼
        if (kingdom.IsFactionRebelling() || kingdom.IsLocalRebelling()) return false;
        // 名号用王国法理：自己的主法理 → 都城所在的法理(没有别的政权以它为主法理时) → 都城名。
        // 本文化废除君主制之后，王国称号不再沿用，改用该法理的省份名——偏保守的与军阀除外
        string front = UsesProvinceName(kingdom) ? ProvinceFront(kingdom) : "";
        if (string.IsNullOrWhiteSpace(front)) front = TitleName(kingdom);
        if (string.IsNullOrWhiteSpace(front)) front = CapitalTitleName(kingdom);
        if (string.IsNullOrWhiteSpace(front)) front = kingdom.GetCapitalPlaceName();
        if (string.IsNullOrWhiteSpace(front)) front = kingdom.capital?.GetCityName() ?? kingdom.data.name ?? "";
        // 称呼按文化包(Party.untitled_groups)：如华夏的中间派等为"{0}系军阀"，其余为工农红军、护法军……；没配用默认称呼
        name = ModernStateFormationSystem.FormatLabel(front, ModernStateFormationSystem.GetNonGovernmentLabel(kingdom));
        return true;
    }

    // 废除君主制之后改用省份名的势力：本文化已废除君主制，且其理念倾向统一——
    // 主张单一制(见 ConstitutionTemplates.json)，也不是保守派、军阀(保守主义、保守自由主义、中间派、资本主义)。
    // 不倾向统一的(联邦派、军阀、保守派)照旧用王国称号
    private static bool UsesProvinceName(Kingdom kingdom)
    {
        if (TechnologySystem.PremodernLocked) return false;
        string culture = CultureService.GetRealmCulture(kingdom);
        if (InstitutionSystem.GetFeature(culture, RepublicSystem.FeatureAbolishMonarchy) <= 0f) return false;
        PartyIdeology ideology = ModernStateFormationSystem.NonGovernmentIdeology(kingdom);
        if (ideology is PartyIdeology.Conservatism or PartyIdeology.ConservativeLiberalism or
            PartyIdeology.Centrism or PartyIdeology.Capitalism) return false;
        return ConstitutionSystem.IdeologyPrefersUnitary(ideology);
    }

    // 主法理(或都城所在法理)的省份名
    private static string ProvinceFront(Kingdom kingdom)
    {
        KingdomTitle title = kingdom.GetMainTitle() ?? kingdom.GetCapitalDeJureTitle();
        return title == null ? "" : title.GetTitleProvinceName()?.Trim() ?? "";
    }

    // 都城所在的王国法理名；该法理已是别的政权的主法理时不用(免得两个政权同叫"蜀系军阀")
    private static string CapitalTitleName(Kingdom kingdom)
    {
        KingdomTitle title = kingdom.GetCapitalDeJureTitle();
        if (title == null) return "";
        Kingdom holder = title.main_kingdom;
        if (holder != null && !holder.isRekt() && holder != kingdom && holder.GetMainTitle() == title) return "";
        return title.data?.name?.Trim().Trim(ModClass.NARROW_SPACE.ToCharArray()).Trim() ?? "";
    }

    // 已组建政府、但在军阀时期里只算军阀的政权(比如被超过的前中央)
    // 已组建政府、但在军阀时期里只算军阀的政权：保留自己的国号(华夏的这类政府会被撤销，见 DemoteWarlordGovernments)
    private static string WarlordEmpireName(Empire empire, EmpireCore core, string baseName) => baseName;

    // 临时政府命名："名号 + 理念临时政府称呼"(如 江西自治临时政府)。名号随地盘分三档(ProvisionalSeat)：
    //   · 只据一省：省份名(王国法理的省份名，没有法理才用都城名)；
    //   · 跨两省以上：方位名(按所据城市的重心相对整个法统疆域中心，见 RegionName)，如 华北、西法兰克；
    //   · 据有法统过半城市：以法统的国号自居，如 中华。
    //   · 称呼按立国理念(组建政府时定下，只有革命才会改)取，不随执政党轮替而变；
    //   · 华夏只有另立的第二个中央是临时政府，其他文化对峙时双方都是临时政府(见 DecorateName)。
    private static string ProvisionalGovernmentName(Empire empire, EmpireCore core)
    {
        string seat = ProvisionalSeat(empire, core, out bool national);
        ConstitutionalEconomyState state = empire.data?.constitutional_economy;
        PartyIdeology? founding = state != null && state.is_republic ? state.republic_ideology : null;
        string label = ModernStateFormationSystem.GetProvisionalGovernmentLabel(empire.CoreKingdom, founding);
        string name = string.IsNullOrWhiteSpace(label)
            ? string.Format(LM.Get("warlord_era_huaxia_provisional_name"), seat)
            : ModernStateFormationSystem.FormatLabel(seat, label);
        // 以国号自居的临时政府在括号里注明都城(如 中华民国临时政府（南京）)，以区分同称一国的几个政府；迁都随之改
        City seatCity = empire.CoreKingdom.capital;
        string capital = seatCity?.EnsureCityCoreName();   // 不带"市"等类别字
        if (string.IsNullOrWhiteSpace(capital)) capital = seatCity?.GetCityName();
        return national && !string.IsNullOrWhiteSpace(capital)
            ? string.Format(LM.Get("provisional_seat_suffix"), name, capital)
            : name;
    }

    private const float NationalShare = 0.5f;
    private const float CentralRadius = 0.25f;

    private static string ProvisionalSeat(Empire empire, EmpireCore core, out bool national)
    {
        national = false;
        string province = ProvinceFront(empire.CoreKingdom);
        if (string.IsNullOrWhiteSpace(province)) province = empire.CoreKingdom.capital?.GetCityName();
        if (string.IsNullOrWhiteSpace(province)) province = empire.EnsureEmpireCoreName();

        EmpireCore lawful = TianxiaSystem.Lead(core) ?? core;
        if (lawful == null) return province;
        var own = new HashSet<City>(empire.AllCities().Where(city => city != null && !city.isRekt()));
        int provinces = own.Select(city => city.GetTitle())
            .Where(title => title != null && !title.isRekt() && title.title_capital != null &&
                            own.Contains(title.title_capital))
            .Distinct().Count();
        if (provinces < 2) return province;

        // 法统 = 整个天下的城
        List<City> coreCities = TianxiaSystem.Cities(lawful).Where(city => city != null && !city.isRekt()).ToList();
        // 华夏以天下名自居；天下里已有政府以天下名为号(唯一合法政府，见 RealmNamingSystem.Modern)的也称天下名
        string coreName = RealmName(empire, lawful);
        if (coreCities.Count == 0 || string.IsNullOrWhiteSpace(coreName)) return province;
        if (coreCities.Count(own.Contains) >= coreCities.Count * NationalShare)
        {
            national = true;
            return coreName;
        }
        string region = RegionName(own, coreCities, coreName, CultureService.GetRealmCulture(empire.CoreKingdom));
        return string.IsNullOrWhiteSpace(region) ? province : region;
    }

    // 方位名：所据城市重心相对法统疆域中心的方位(八方，离中心不到疆域半径 CentralRadius 算"中")。
    // 用词先查 provisional_region_<方位>_<文化>，没有就用通用的 provisional_region_<方位>；
    // 通用写法是"方位 + 法统名"(西法兰克、北罗马、东日本)，华夏/现代中国/山海经用专名(华北、西南……)，{0} 代入法统名。
    // 只按文化查、不按制度线：日本在华夏制度线上，但不该叫"华北"。
    private static string RegionName(IEnumerable<City> own, List<City> coreCities, string coreName, string culture)
    {
        Vector2 center = Centroid(coreCities);
        Vector2 offset = Centroid(own) - center;
        float radius = coreCities.Average(city => (city.city_center - center).magnitude);
        string dir;
        if (radius <= 0f || offset.magnitude < radius * CentralRadius) dir = "c";
        else
        {
            float angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
            string[] sectors = { "e", "ne", "n", "nw", "w", "sw", "s", "se" };
            dir = sectors[(Mathf.RoundToInt(angle / 45f) % 8 + 8) % 8];
        }
        string key = "provisional_region_" + dir;
        foreach (string candidate in new[] { key + "_" + culture, key })
        {
            if (candidate.EndsWith("_") || !LocalizedTextManager.stringExists(candidate)) continue;
            return LM.Get(candidate).Replace("{0}", coreName);
        }
        return "";
    }

    private static Vector2 Centroid(IEnumerable<City> cities)
    {
        Vector2 sum = Vector2.zero;
        int count = 0;
        foreach (City city in cities)
        {
            sum += city.city_center;
            count++;
        }
        return count > 0 ? sum / count : Vector2.zero;
    }

    private static string TitleName(Kingdom kingdom) =>
        kingdom?.GetMainTitle()?.data?.name?.Trim().Trim(ModClass.NARROW_SPACE.ToCharArray()).Trim() ?? "";

    // 中央的国号：华夏用天下名(不再依赖帝国法理，见 RealmNamingSystem.ModernRealmName)，其余用帝国核心名；
    // 后缀照旧按执政理念(强统一文化另见 DecorateName)
    private static string CentralStyleName(Empire empire, EmpireCore core, string baseName)
    {
        string coreName = RealmNamingSystem.ModernRealmName(empire, core) ?? RealmNamingSystem.ModernBaseName(empire) ??
                          EmpireCoreNamingSystem.GetCoreBaseName(core);
        if (string.IsNullOrWhiteSpace(coreName)) return baseName;
        var coreData = empire.CoreKingdom.GetOrCreate();
        // 没经过改制(比如直接组建政府、旧存档)的共和国没有后缀，只剩光秃秃的核心名：按执政理念补一个并记住
        if (string.IsNullOrWhiteSpace(coreData.ideology_country_suffix) && RepublicSystem.IsRepublic(empire))
            coreData.ideology_country_suffix = PartySystem.PickCountrySuffix(empire, IdeologyFamilies.StateIdeology(empire));
        string suffix = coreData.ideology_country_suffix;
        if (!string.IsNullOrWhiteSpace(suffix)) return OverallHelperFunc.JoinNameParts(coreName, suffix);
        // 君主制的中央沿用自己的国号样式(如某帝国)，只把名号换成核心名
        string own = empire.EnsureEmpireCoreName();
        return !string.IsNullOrWhiteSpace(own) && baseName.StartsWith(own, StringComparison.Ordinal) &&
               baseName.Length > own.Length
            ? coreName + baseName.Substring(own.Length)
            : baseName;
    }

    // 军阀用自己的名号；自己的名号就是核心名时改用都城名(免得和中央同名)
    private static string WarlordBaseName(Empire empire, EmpireCore core)
    {
        string own = empire.EnsureEmpireCoreName();
        string coreName = EmpireCoreNamingSystem.GetCoreBaseName(core);
        if (string.IsNullOrWhiteSpace(own) || string.Equals(own, coreName, StringComparison.Ordinal) ||
            string.Equals(own, RealmNamingSystem.NationalName(core), StringComparison.Ordinal) ||
            string.Equals(own, RealmNamingSystem.TianxiaBaseName(core), StringComparison.Ordinal))
            own = empire.CoreKingdom.capital?.GetCityName() ?? own;
        return own;
    }

    #endregion

    #region 组建政府的资格(强统一文化)

    // 现代政权能否组建政府(所有文化)：都城不在任何天下里、天下已承认分治、控制天下 70% 以上(统一)，
    // 或者它是天下里同一理念的势力里实力最强的、且还没有别的政府代表这一理念。
    public static bool CanFormGovernment(Kingdom kingdom)
    {
        if (kingdom == null) return true;
        // 有法理的附庸国仍可拥有自己的现代政府；组建政府不会解除宗属关系。
        if (FeudalVassalService.GetOverlord(kingdom) != null) return true;
        EmpireCore core = RealmOf(kingdom);
        if (core == null || core.split_recognized) return true;
        (Dictionary<Kingdom, int> held, int total) = RealmHolders(core);
        if (total == 0) return true;
        if (!held.TryGetValue(kingdom, out int own) || own == 0) return false;
        if (own >= total * UnifyShare) return true;
        PartyIdeology ideology = HolderIdeology(kingdom);
        List<Kingdom> holders = RankLocalHolders(core, held).Select(pair => pair.Key).ToList();
        // 已有政府代表这一理念
        if (holders.Any(holder => holder != kingdom && Government(holder) is Empire government &&
                                  GovernmentIdeology(government) == ideology)) return false;
        // 同一理念的势力里实力最强的才能代表这一理念组建政府。只比真能组建的(有君主、有主法理)：
        // 以前最强的那家没有法理(多是政府解散后散出来的省州)也算在内，它组建不了，同理念的别家也都轮不上，
        // 整个天下一个政府也没有
        return holders.FirstOrDefault(holder => Government(holder) == null &&
                                                holder.GetRegime()?.type == RegimeType.Modern &&
                                                CouldFormGovernment(holder) &&
                                                HolderIdeology(holder) == ideology) == kingdom;
    }

    // 组建政府的先决条件(见 ModernStateFormationSystem.TryUpdate、FormGovernment)
    private static bool CouldFormGovernment(Kingdom holder) =>
        holder.HasRulerPerson() && holder.HasMainTitle() &&
        !Compatibility.AncientWarfareCompatibility.BlocksEmpireFormation(holder);

    // 政府代表的理念：剧本给君主国定死的旗号 → 宪法规定的立国理念 → 共和国的建国理念 → 执政理念
    public static PartyIdeology GovernmentIdeology(Empire government)
    {
        ConstitutionalEconomyState pinned = government?.data?.constitutional_economy;
        if (pinned != null && !pinned.is_republic && pinned.flag_ideology >= 0 &&
            Enum.IsDefined(typeof(PartyIdeology), pinned.flag_ideology)) return (PartyIdeology)pinned.flag_ideology;
        ConstitutionClauses clauses = ConstitutionSystem.GetClauses(government);
        if (clauses != null) return clauses.founding_ideology;
        ConstitutionalEconomyState state = government?.data?.constitutional_economy;
        return state != null && state.is_republic ? state.republic_ideology : IdeologyFamilies.StateIdeology(government);
    }

    // 势力代表的理念：已组建政府的按政府，未组建的按它将来组建政府时的理念
    private static PartyIdeology HolderIdeology(Kingdom holder) =>
        Government(holder) is Empire government
            ? GovernmentIdeology(government)
            : ModernStateFormationSystem.ResolveGovernmentIdeology(holder);


    #endregion

    #region 年度扫描

    // 年度扫描分帧：到期时把全部核心排进队列，之后每帧最多处理 SliceBudgetMs 毫秒，剩下的下一帧接着做
    // (以前一次性遍历全部核心，大地图上单次可达 100 多毫秒，造成每年一次的大顿挫)。
    // force 时(加冕、文化现代化等需要立即生效的场合)仍一次做完
    private const double SliceBudgetMs = 4d;
    private static readonly Queue<long> PendingCores = new();
    private static int _sliceFrame = -1;

    public static void UpdateWorld(bool force = false)
    {
        if (World.world == null || EmpireCoreManager.EmpireCores == null) return;
        double now = World.world.getCurWorldTime();
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _lastScan = -1d;
            Roles.Clear();
            PendingCores.Clear();
            FounderPassAt.Clear();
        }
        bool due = force || _lastScan < 0d || now < _lastScan || Date.getYearsSince(_lastScan) >= 1;
        if (due)
        {
            _lastScan = now;
            Roles.Clear();
            // 进行中的战争：战争名里残留的原始国名(旧存档、开战后才改称的政权)换成铭牌国名
            foreach (War war in World.world.wars.list.ToList())
            {
                if (war?.data == null || war.hasEnded()) continue;
                war.data.name = EmpireCraft.Scripts.GamePatches.WorldLogNamePatch.UseDisplayNames(war.data.name,
                    war.main_attacker, war.main_defender);
            }
            PendingCores.Clear();
            foreach (long id in EmpireCoreManager.EmpireCores.Keys.ToList()) PendingCores.Enqueue(id);
        }
        if (PendingCores.Count == 0) return;
        // 同一帧只处理一次切片(本方法每帧会被多个帝国的更新调用)
        if (!force && Time.frameCount == _sliceFrame) return;
        _sliceFrame = Time.frameCount;
        using var timing = new PerfTimer("军阀时期年度扫描");
        using var frameWork = EmpireCraft.Scripts.HelperFunc.SimulationFrameBudget.Measure();
        var watch = global::System.Diagnostics.Stopwatch.StartNew();
        while (PendingCores.Count > 0 && (force || watch.Elapsed.TotalMilliseconds < SliceBudgetMs &&
               EmpireCraft.Scripts.HelperFunc.SimulationFrameBudget.HasTime))
        {
            long id = PendingCores.Dequeue();
            if (!EmpireCoreManager.EmpireCores.TryGetValue(id, out EmpireCore core)) continue;
            try
            {
                UpdateCore(core, now);
            }
            catch (Exception exception)
            {
                NeoModLoader.services.LogService.LogWarning($"[EmpireCraft] 军阀时期更新失败: {exception.Message}");
            }
        }
    }



    private static Empire Government(Kingdom holder) =>
        holder != null && holder.IsEmpire() ? holder.GetEmpire() : null;

    private static void UpdateCore(EmpireCore core, double now)
    {
        if (core == null || !EmpireCoreManager.EmpireCores.TryGetValue(core.id, out EmpireCore registered) ||
            !ReferenceEquals(core, registered)) return;
        if (core.warlord_parent_core_id > 0)
        {
            if (EmpireCoreManager.Get(core.warlord_parent_core_id) != null)
            {
                RepairMisclassifiedModernProvisional(core);
                return;
            }
            EmpireCoreManager.DropRecordsHeldElsewhere(core);
            core.warlord_parent_core_id = -1L;
        }
        // 游戏高速运行时一年可能短于控制权缓存的现实五秒；年度结算必须读取即时状态。
        EmpireCoreControl.Invalidate(core);
        (Dictionary<Kingdom, int> coreHeld, int coreTotal) = EmpireCoreControl.GetHolders(core);
        // 开国雄主统一天下(古代王朝，仍按帝国核心)：控制核心过半后接壤的割据政权望风归附；每年主动兴兵讨伐接壤的割据政权
        if (coreTotal > 0 && coreHeld.Count > 0 && FounderPassDue(core, now))
        {
            FounderBandwagon(core, coreHeld, coreTotal);
            FounderDrive(core, coreHeld);
        }
        // 现代的军阀时期按天下算：只在天下的主核心上算一次
        if (TianxiaSystem.Lead(core) == core) UpdateRealm(core, now);
    }

    // 以前按帝国核心记的军阀时期(旧档)：并进同一天下的其他核心记着的统一、分裂、中央并到主核心上，原处清掉
    private static void InheritMemberEra(EmpireCore lead)
    {
        foreach (EmpireCore member in MembersOf(lead))
        {
            if (member == lead) continue;
            if (member.modern_unified_at >= 0d &&
                (lead.modern_unified_at < 0d || member.modern_unified_at < lead.modern_unified_at))
                lead.modern_unified_at = member.modern_unified_at;
            if (member.fragmented_since >= 0d && !member.split_recognized && lead.fragmented_since < 0d && !lead.split_recognized)
                lead.fragmented_since = member.fragmented_since;
            if (lead.central_empire_id <= 0 && member.central_empire_id > 0) lead.central_empire_id = member.central_empire_id;
            if (lead.rival_central_empire_id <= 0 && member.rival_central_empire_id > 0)
                lead.rival_central_empire_id = member.rival_central_empire_id;
            if (member.fragmented_since >= 0d || member.central_empire_id > 0 || member.rival_central_empire_id > 0)
                ResetEra(member);
        }
    }

    private static void UpdateRealm(EmpireCore core, double now)
    {
        InheritMemberEra(core);
        (Dictionary<Kingdom, int> held, int total) = RealmHolders(core);
        if (total == 0 || held.Count == 0) return;
        List<KeyValuePair<Kingdom, int>> localHolders = RankLocalHolders(core, held).ToList();
        if (localHolders.Count == 0) return;
        Kingdom strongest = localHolders[0].Key;
        float share = held[strongest] / (float)total;
        bool strongUnification = HasStrongUnification(core.default_culture);

        // 统一：现代政体控制天下 70% 以上
        if (share >= UnifyShare && strongest.GetRegime()?.type == RegimeType.Modern)
        {
            Empire government = EnsureUnifierGovernment(strongest);
            if (government != null)
            {
                CompleteUnification(core, held, strongest, government, now, strongUnification);
                AbsorbLeftovers(core, government);
            }
            return;
        }
        // 军阀时期的范围：统一过又分裂的天下(所有文化)；强统一文化在第一次统一前进入现代政体即开始争夺中央
        bool preUnification = strongUnification && core.modern_unified_at < 0d &&
                               localHolders.Any(pair => pair.Key.GetRegime()?.type == RegimeType.Modern);
        // 已承认分治：之后组建的政府照样会挂上子核心关系(见 ModernStateFormationSystem.FormGovernment)，每年解一次
        if (core.split_recognized)
        {
            ReleaseProvisionalCores(core);
            return;
        }
        if (core.modern_unified_at < 0d && !preUnification) return;

        if (core.fragmented_since < 0d)
        {
            core.fragmented_since = now;
            EventRecorder.Record(strongest, string.Format(LM.Get(preUnification
                ? "warlord_era_huaxia_contest_history" : "warlord_era_began_history"),
                TianxiaSystem.Name(core)));
        }
        // 冻结法理只管法理不被销毁、帝国法理不吸收王国法理，与承认分治无关(以前冻结法理时永不承认分治，而它默认开着)
        if (ModClass.WARLORD_ERA_YEARS > 0 &&
            Date.getYearsSince(core.fragmented_since) >= ModClass.WARLORD_ERA_YEARS)
        {
            EventRecorder.Record(strongest, string.Format(LM.Get("warlord_era_split_recognized_history"),
                TianxiaSystem.Name(core), ModClass.WARLORD_ERA_YEARS));
            ReleaseProvisionalCores(core);
            ResetEra(core);
            core.split_recognized = true;
            return;
        }

        Empire central = ResolveCentral(core, held, out Empire rival);
        // 本天下的政府(都城不在本天下的是外国，只是占了几座城，不算本天下的政权)
        int Strength(Empire government) =>
            government?.CoreKingdom != null && held.TryGetValue(government.CoreKingdom, out int count) ? count : 0;
        List<Empire> governments = held.Keys.Select(Government)
            .Where(government => government != null &&
                                 (government == central || government == rival || IsLocalHolder(core, government.CoreKingdom)))
            .Distinct().ToList();
        // 每种理念一个代表政府：同理念里实力最强的
        HashSet<Empire> representatives = governments.GroupBy(GovernmentIdeology)
            .Select(group => group.OrderByDescending(Strength).ThenBy(government => government.id).First())
            .ToHashSet();
        if (central == null || !representatives.Contains(central))
            central = representatives.OrderByDescending(Strength).ThenBy(government => government.id).FirstOrDefault();
        // 只有中央一家时，与它截然对立的异见势力可以联合另立政府
        if (representatives.Count <= 1 && central != null)
        {
            Empire coalition = TryFormCoalition(core, held, central);
            if (coalition != null)
            {
                governments.Add(coalition);
                if (representatives.All(government => GovernmentIdeology(government) != GovernmentIdeology(coalition)))
                    representatives.Add(coalition);
            }
        }
        if (rival == null || !representatives.Contains(rival) || rival == central)
            rival = representatives.Where(government => government != central)
                .OrderByDescending(Strength).ThenBy(government => government.id).FirstOrDefault();
        core.central_empire_id = central?.id ?? -1L;
        core.rival_central_empire_id = rival?.id ?? -1L;
        bool contested = representatives.Count > 1;
        foreach (Empire government in governments)
        {
            // 强统一文化：中央始终是正常国家，其他理念的代表政府是临时政府；其他文化多个政府对峙时中央也是临时政府。
            // 已正式建政的不再是临时政府(见 Formalize)
            bool formal = Formalized(government);
            Role role = government == central
                ? contested && !strongUnification && !formal ? Role.Provisional : Role.Central
                : representatives.Contains(government) ? formal ? Role.Formal : Role.Provisional : Role.Warlord;
            Roles[government.id] = (core, role);
        }
        Formalize(core, governments, central, now);
        if (TryRecognizeStandoff(core, representatives, strongest, now)) return;
        DemoteWarlordGovernments(core, held, strongUnification);
        SettleWarlordFeuds(core, central);
        LogCore(core, held, total, central, representatives.Count);
        foreach (Empire representative in representatives)
            if (!representative.isRekt() && !representative.IsArchived())
                AttractSameIdeology(core, held, representative);
        if (central != null) AttractOtherIdeologies(core, held, central);
        UpdateUnification(core, held, total, central, representatives);
    }

    // 临时政府转正(见 Formalized 上的说明)
    private static void Formalize(EmpireCore core, List<Empire> governments, Empire central, double now)
    {
        // 附庸政府等不在本轮名单里、但子核心挂在本天下的，一并看
        List<Empire> all = governments.Concat(ModClass.EMPIRE_MANAGER.Where(other =>
            other?.data != null && !other.isRekt() && !other.IsArchived() && other.CoreKingdom != null &&
            EmpireCoreManager.Get(other) is EmpireCore own && own.warlord_parent_core_id > 0 &&
            TianxiaSystem.Lead(own) == core)).Distinct().ToList();
        foreach (Empire government in all)
        {
            ConstitutionalEconomyState state = government?.data?.constitutional_economy;
            if (state == null || state.formal_government_at >= 0d || government.isRekt() || government.IsArchived() ||
                government.CoreKingdom == null || RepublicSystem.IsTransitioning(government)) continue;
            bool listed = Roles.TryGetValue(government.id, out var entry);
            Role role = listed ? entry.role : Role.Provisional;
            if (role == Role.Warlord) continue;
            // 没人争的中央本就是正式政府：只记一笔，不上史册
            if (role == Role.Central)
            {
                state.formal_government_at = now;
                continue;
            }
            int years = Date.getYearsSince(government.data.created_time);
            if (years < ProvisionalYears ||
                years < ProvisionalMaxYears && government.CoreKingdom.getWars()?.Any(IsCivilWar) == true) continue;
            string before = government.GetEmpireFullName();
            state.formal_government_at = now;
            if (listed) Roles[government.id] = (core, government == central ? Role.Central : Role.Formal);
            // 国号没变的(自定国号等)不说"是为某某"
            string after = government.GetEmpireFullName();
            EventRecorder.Record(government, string.Equals(before, after, StringComparison.Ordinal)
                ? string.Format(LM.Get("warlord_era_formalized_same_history"), before, TianxiaSystem.Name(core))
                : string.Format(LM.Get("warlord_era_formalized_history"), before, after, TianxiaSystem.Name(core)));
        }
    }

    // 相持成定局：各理念的代表政府都已正式建政，彼此 StandoffYears 年没有内战，互相承认
    private static bool TryRecognizeStandoff(EmpireCore core, HashSet<Empire> representatives, Kingdom strongest, double now)
    {
        bool quiet = representatives.Count > 1 && representatives.All(Formalized) &&
                     !representatives.Any(government => government.CoreKingdom?.getWars()?.Any(IsCivilWar) == true);
        if (!quiet)
        {
            core.standoff_since = -1d;
            return false;
        }
        if (core.standoff_since < 0d || now < core.standoff_since)
        {
            core.standoff_since = now;
            return false;
        }
        if (ModClass.WARLORD_ERA_YEARS <= 0 || Date.getYearsSince(core.standoff_since) < StandoffYears) return false;
        EventRecorder.Record(strongest, string.Format(LM.Get("warlord_era_standoff_recognized_history"),
            TianxiaSystem.Name(core), StandoffYears));
        ReleaseProvisionalCores(core);
        ResetEra(core);
        core.split_recognized = true;
        foreach (long id in Roles.Where(pair => pair.Value.core == core).Select(pair => pair.Key).ToList()) Roles.Remove(id);
        return true;
    }

    // 统一(控制七成)之后，核心里剩下的地方武装照样会易帜归附(同理念吸引、异理念吸引、大势所趋)。
    // 以前统一一完成就不再管，剩下的军阀永远割据。与中央交战的不收，大势所趋也不收正在造反的(叛乱照旧打出结果)
    private static void AbsorbLeftovers(EmpireCore core, Empire government)
    {
        if (government == null || government.isRekt() || government.IsArchived()) return;
        EmpireCoreControl.Invalidate(core);
        (Dictionary<Kingdom, int> held, int total) = RealmHolders(core);
        if (total == 0) return;
        AttractSameIdeology(core, held, government);
        AttractOtherIdeologies(core, held, government);
        Bandwagon(core, held, total, government, leftoversOnly: true);
    }

    // 地方武装之间的混战(双方都不是中央)打满 FeudYears 年还分不出胜负就各自罢兵——统一靠中央，不靠无休止的内耗。
    // 核心里还没有中央政府时不强令罢兵：这时只能靠地方武装互相兼并聚起来，四年一停战谁也吞不下谁
    private const float FeudYears = 4f;

    private static void SettleWarlordFeuds(EmpireCore core, Empire central)
    {
        if (central == null) return;
        Kingdom centralKingdom = central.CoreKingdom;
        foreach (War war in World.world.wars.list.ToList())
        {
            if (war == null || war.hasEnded() || war.getAge() < FeudYears) continue;
            Kingdom attacker = war.getMainAttacker(), defender = war.getMainDefender();
            if (attacker == null || defender == null || attacker == centralKingdom || defender == centralKingdom) continue;
            if (!IsLocalHolder(core, attacker) || !IsLocalHolder(core, defender)) continue;
            // 开国雄主的统一之战打到底，不算地方混战
            if (RulerTraitSystem.IsFounderUnificationWar(war)) continue;
            World.world.wars.endWar(war, WarWinner.Peace);
        }
    }

    // 诊断：每年每个军阀时期的核心记一行(中央占多少、几个政府、几个地方武装、几场内战)
    private static void LogCore(EmpireCore core, Dictionary<Kingdom, int> held, int total, Empire central, int governments)
    {
        int centralHeld = central?.CoreKingdom != null && held.TryGetValue(central.CoreKingdom, out int count) ? count : 0;
        int locals = held.Keys.Count(holder => IsLocalHolder(core, holder) && Government(holder) == null);
        int wars = World.world.wars.list.Count(war => war != null && !war.hasEnded() && IsCivilWar(war));
        NeoModLoader.services.LogService.LogInfo(
            $"[EmpireCraft][军阀] {TianxiaSystem.Name(core)}：中央{central?.GetBaseEmpireFullName() ?? "无"}占 " +
            $"{centralHeld}/{total} 城({(total > 0 ? centralHeld * 100 / total : 0)}%)，政府 {governments}，地方武装 {locals}，内战 {wars}");
    }

    private static IOrderedEnumerable<KeyValuePair<Kingdom, int>> RankLocalHolders(
        EmpireCore core, Dictionary<Kingdom, int> held) => held
        .Where(pair => IsLocalHolder(core, pair.Key))
        .OrderByDescending(pair => pair.Value)
        .ThenByDescending(pair => pair.Key.cities?.Count ?? 0)
        .ThenBy(pair => pair.Key.id);

    // 天下里的势力：都城在这个天下(按法理所属的核心，零星城并入相邻天下)，或主法理在这个天下的某个核心里
    private static bool IsLocalHolder(EmpireCore lead, Kingdom holder)
    {
        if (lead == null || holder == null || holder.isRekt() || Dependent(holder) || Sovereign(holder)) return false;
        if (holder.capital != null && TianxiaSystem.LeadOf(holder.capital) == lead) return true;
        KingdomTitle title = holder.GetMainTitle();
        return title != null && MembersOf(lead).Any(member => EmpireCoreManager.ContainsTitle(member, title));
    }

    // 别国的附从：傀儡、属地(连同宗主国不在图上的剧本属地)、流亡政府。不是这个天下自己的势力——不算地方武装、不争中央、
    // 不被易帜归附、不当统一战争的目标(1937 剧本开局冀东、葡属澳门被叫成"某某系军阀")
    // 剧本写明的主权国家(见 KingdomExtraData.scenario_sovereign)
    internal static bool Sovereign(Kingdom kingdom) => kingdom?.data != null && kingdom.GetOrCreate().scenario_sovereign;

    internal static bool Dependent(Kingdom kingdom) =>
        kingdom?.data != null && (PuppetStateSystem.IsPuppet(kingdom) || ColonySystem.IsColony(kingdom) ||
                                  ExileGovernmentSystem.IsExiled(kingdom) || kingdom.GetOrCreate().scenario_dependent);

    // 帝国核心里的势力(古代开国雄主的归附、讨伐仍按帝国核心)。兼属进来的也算(用户 2026-11-28 转群友"开国雄主的帝国法理宣战有点问题，
    // 我给他们搞上兼属了，可是还不对法理小国宣战")：都城兼属本法理、或本国的王国法理兼属本法理的(见 DeJureShareSystem)。
    // 以前只认都城本来的帝国法理与本法理自己的法理单，核心城数里算了兼属的城，挑讨伐目标时又把它们的主人筛掉了
    private static bool IsCoreHolder(EmpireCore core, Kingdom holder)
    {
        if (core == null || holder == null || holder.isRekt()) return false;
        if (holder.capital?.GetEmpireCore() == core) return true;
        KingdomTitle title = holder.GetMainTitle();
        if (title != null && EmpireCoreManager.ContainsTitle(core, title)) return true;
        if (!DeJureShareSystem.Any) return false;
        if (holder.capital != null && DeJureShareSystem.CoresOf(holder.capital).Contains(core)) return true;
        return title != null && !title.isRekt() && DeJureShareSystem.SharedCores(title).Contains(core);
    }

    // 天下的各核心(一帧内缓存：判本天下势力时每家都要问一遍)
    private static readonly Dictionary<long, List<EmpireCore>> MemberCache = new();
    private static int _memberFrame = -1;

    private static List<EmpireCore> MembersOf(EmpireCore lead)
    {
        if (_memberFrame != Time.frameCount)
        {
            _memberFrame = Time.frameCount;
            MemberCache.Clear();
        }
        if (!MemberCache.TryGetValue(lead.id, out List<EmpireCore> members))
            MemberCache[lead.id] = members = TianxiaSystem.Members(lead);
        return members;
    }

    private static Empire EnsureUnifierGovernment(Kingdom winner)
    {
        Empire government = Government(winner);
        if (government != null) return government;
        return ModernStateFormationSystem.TryClaimSeatTitle(winner) ? ModernStateFormationSystem.FormGovernment(winner) : null;
    }

    // 修复短期错误版本留下的存档：现代临时政府曾同时被写入父核心关系和伪核心标记。
    // 真正的僭越者会带有正统对手记录，绝不能在这里被洗成普通临时政府。
    private static void RepairMisclassifiedModernProvisional(EmpireCore core)
    {
        if (core?.false_core_against_empire_id <= 0) return;
        List<Empire> governments = EmpireCoreManager.GetEmpires(core)
            .Where(empire => empire != null && !empire.IsArchived()).ToList();
        if (governments.Count == 0 || governments.Any(empire =>
                empire.data?.legitimacy_rivalry_recognized == true ||
                empire.data?.legitimacy_challenger == true ||
                empire.CoreKingdom?.GetRegime()?.type != RegimeType.Modern)) return;
        core.false_core_against_empire_id = -1L;
    }

    private static void CompleteUnification(EmpireCore core, Dictionary<Kingdom, int> held, Kingdom winner,
        Empire government, double now, bool strongUnification)
    {
        bool firstUnification = core.modern_unified_at < 0d;
        bool endingContest = firstUnification || core.fragmented_since >= 0d ||
                             core.central_empire_id > 0 || core.rival_central_empire_id > 0 ||
                             TianxiaSystem.Lead(EmpireCoreManager.Get(government)) != core;
        if (endingContest)
        {
            var defeated = held.Keys.Where(holder => IsLocalHolder(core, holder))
                .Select(Government).Where(empire => empire != null && empire != government)
                .Concat(new[] { GetLiving(core.central_empire_id), GetLiving(core.rival_central_empire_id) })
                .Where(empire => empire != null && empire != government).Distinct().ToList();
            foreach (Empire loser in defeated) DissolveContestingGovernment(loser, core);

            // 只撤销本天下的临时子核心；统一者若已据有另一个正式核心(天下里别的成员核心、或兼任别处的中央政府)，
            // 那是它自己的法理疆域，不能因为统一了这里就把那个核心整个销毁。
            EmpireCore provisionalCore = EmpireCoreManager.Get(government);
            bool ownsOtherRealCore = provisionalCore != null && provisionalCore != core &&
                                     provisionalCore.warlord_parent_core_id <= 0 &&
                                     provisionalCore.false_core_against_empire_id <= 0 &&
                                     provisionalCore.titlesRecord is { Count: > 0 };
            if (!ownsOtherRealCore)
            {
                if (provisionalCore != null && provisionalCore != core)
                    EmpireCoreManager.DestroyEmpireCore(provisionalCore);
                EmpireCoreManager.RebindEmpire(government, core);
            }
            EmpireCoreControl.Invalidate(core);
        }

        if (firstUnification)
        {
            core.modern_unified_at = now;
            if (strongUnification)
                EventRecorder.Record(winner, string.Format(LM.Get("warlord_era_huaxia_unified_history"),
                    HolderName(winner), TianxiaSystem.Name(core)));
        }
        // 华夏以天下之名为号(见 RealmNamingSystem.ClaimModernRealmName)，其余文化以帝国法理名为号
        if (!RealmNamingSystem.ClaimModernRealmName(government))
            EmpireCoreNamingSystem.TryApplyCoreName(government, EmpireCoreManager.Get(government) ?? core);
        if (core.fragmented_since >= 0d)
            EventRecorder.Record(winner, string.Format(LM.Get("warlord_era_reunified_history"),
                HolderName(winner), TianxiaSystem.Name(core)));
        ReleaseProvisionalCores(core);
        ResetEra(core);
    }

    // keepBloc：撤销政府是这一家退回地方武装，不是把它拆散——以前 dissolveEmpire 让各省州各自独立，
    // 一个政府散成一地没有法理的"某某自治军"，再也聚不起来。其余省州改作原中央王国的附庸，仍是同一股势力
    // (控制权照旧算在它名下，它日后建政或归附时一并带上，见 ModernStateFormationSystem.TryMergeIntoOverlordGovernment)。
    // 联合另立政府失败时成员本是各自独立的军阀，散回原样(keepBloc = false)
    private static void DissolveContestingGovernment(Empire government, EmpireCore contestedCore, bool keepBloc = true)
    {
        if (government == null || government.IsArchived()) return;
        Roles.Remove(government.id);
        Kingdom head = government.CoreKingdom;
        List<Kingdom> members = keepBloc && head != null
            ? government.kingdoms_list?.Where(member => member != null && member != head && !member.isRekt()).ToList()
            : null;
        EmpireCore ownCore = EmpireCoreManager.Get(government);
        if (ownCore != null && ownCore != contestedCore &&
            (ownCore.warlord_parent_core_id > 0 && TianxiaSystem.Lead(ownCore) == contestedCore ||
             government.id == contestedCore.rival_central_empire_id))
            EmpireCoreManager.DestroyEmpireCore(ownCore);
        ModClass.EMPIRE_MANAGER?.dissolveEmpire(government);
        if (members == null || head.isRekt()) return;
        foreach (Kingdom member in members)
            if (!member.isRekt() && !member.IsInEmpire() && FeudalVassalService.GetOverlord(member) == null)
                FeudalVassalService.ForceBind(head, member);
    }

    private static void ReleaseProvisionalCores(EmpireCore parent)
    {
        foreach (EmpireCore child in EmpireCoreManager.EmpireCores.Values
                     .Where(candidate => candidate?.warlord_parent_core_id > 0 && TianxiaSystem.Lead(candidate) == parent).ToList())
        {
            EmpireCoreManager.DropRecordsHeldElsewhere(child);
            child.warlord_parent_core_id = -1L;
        }
    }

    // 军阀不是正常国家，只有各理念的代表政府(中央与其他理念的政府)和革命建立的政府才享有正常国家地位。
    // 已组建政府却只落得军阀身份的(同一理念里较弱的第二个政府、被超过的前中央)撤销政府，退回理念对应的地方武装。
    private static void DemoteWarlordGovernments(EmpireCore core, Dictionary<Kingdom, int> held,
        bool strongUnification)
    {
        foreach (Kingdom holder in held.Keys.ToList())
        {
            Empire government = Government(holder);
            if (government == null || !Roles.TryGetValue(government.id, out var entry) || entry.role != Role.Warlord ||
                 government.data?.constitutional_economy?.revolutionary_government == true) continue;
            // 只撤销现代组建的政府：强统一文化的天下一有现代势力就开始争夺中央，同天下里较弱的古代王朝(帝国)
            // 也会被算成"同理念的第二个政府"整个解散，州郡散成一地没有法理的小国
            if (government.CoreKingdom?.GetRegime()?.type != RegimeType.Modern) continue;
            string name = government.GetBaseEmpireFullName();
            DissolveContestingGovernment(government, core);
            if (holder.isRekt()) continue;
            EventRecorder.Record(holder, string.Format(LM.Get("warlord_era_demoted_history"), name,
                TianxiaSystem.Name(core), holder.GetKingdomFullName()));
        }
    }

    // 各理念的代表政府对同一理念、尚未组建政府的地方武装有吸引力：
    // 每年按代表政府的相对实力有一定概率易帜归附，成为它的附庸(附庸的城市计入代表政府，推动统一)
    private static void AttractSameIdeology(EmpireCore core, Dictionary<Kingdom, int> held, Empire central)
    {
        Kingdom centralKingdom = central.CoreKingdom;
        if (centralKingdom == null || !held.TryGetValue(centralKingdom, out int centralHeld)) return;
        PartyIdeology ideology = GovernmentIdeology(central);
        foreach (Kingdom holder in held.Keys.ToList())
        {
            if (holder == centralKingdom || !IsLocalHolder(core, holder) || Government(holder) != null ||
                holder.IsInEmpire() || FeudalVassalService.GetOverlord(holder) != null ||
                holder.GetRegime()?.type != RegimeType.Modern || !holder.HasRulerPerson() ||
                holder.isEnemy(centralKingdom) || HolderIdeology(holder) != ideology) continue;
            float chance = AttractionChance * centralHeld / (centralHeld + held[holder]);
            if (UnityEngine.Random.value >= chance || !AbsorbDefector(central, holder)) continue;
            EmpireCoreControl.Invalidate(core);
            EventRecorder.Record(centralKingdom, string.Format(LM.Get("warlord_era_attracted_history"),
                holder.GetKingdomFullName(), PartySystem.GetIdeologyName(ideology), central.GetBaseEmpireFullName()));
        }
    }

    // 理念不同的地方武装也可能易帜归附中央，只是慢得多(同理念的三分之一)：以前只吸引同理念的，
    // 本理念没有政府的地方武装除非被打下来，永远割据。与中央理念截然对立的(光谱距离 ≥ 90)不归附，
    // 它们只会联合另立政府(TryFormCoalition)
    private static void AttractOtherIdeologies(EmpireCore core, Dictionary<Kingdom, int> held, Empire central)
    {
        Kingdom centralKingdom = central?.CoreKingdom;
        if (centralKingdom == null || central.isRekt() || central.IsArchived() ||
            !held.TryGetValue(centralKingdom, out int centralHeld)) return;
        PartyIdeology ideology = GovernmentIdeology(central);
        PartyIdeology centralStance = IdeologyFamilies.StateIdeology(centralKingdom);
        foreach (Kingdom holder in held.Keys.ToList())
        {
            if (holder == centralKingdom || !IsLocalHolder(core, holder) || Government(holder) != null ||
                holder.IsInEmpire() || FeudalVassalService.GetOverlord(holder) != null ||
                holder.GetRegime()?.type != RegimeType.Modern || !holder.HasRulerPerson() ||
                holder.isEnemy(centralKingdom) || HolderIdeology(holder) == ideology ||
                PartySystem.IdeologyDistance(IdeologyFamilies.StateIdeology(holder), centralStance) >= OppositeIdeologyDistance)
                continue;
            float chance = CrossIdeologyAttractionChance * centralHeld / (centralHeld + held[holder]);
            if (UnityEngine.Random.value >= chance) continue;
            string name = holder.GetKingdomFullName();
            if (!AbsorbDefector(central, holder)) continue;
            EmpireCoreControl.Invalidate(core);
            EventRecorder.Record(centralKingdom, string.Format(LM.Get("warlord_era_cross_attracted_history"),
                name, central.GetBaseEmpireFullName()));
        }
    }

    // 已有两个中央政府时维持对峙，直到一方被逐出天下；否则已组建政府的政权里实力最强的是中央
    private static Empire ResolveCentral(EmpireCore core, Dictionary<Kingdom, int> held, out Empire rival)
    {
        rival = null;
        Empire strongest = RankLocalHolders(core, held).Where(pair => Government(pair.Key) != null)
            .OrderByDescending(pair => pair.Value).Select(pair => Government(pair.Key)).FirstOrDefault();
        Empire previous = GetLiving(core.central_empire_id);
        Empire challenger = GetLiving(core.rival_central_empire_id);
        if (previous == null && strongest != challenger) previous = strongest;
        bool challengerHolds = challenger != null && Holds(held, challenger);
        bool previousHolds = previous != null && Holds(held, previous);
        if (challengerHolds && previousHolds && previous != challenger)
        {
            rival = challenger;
            return previous;
        }
        if (challengerHolds)
        {
            // 原中央已被逐出，但临时政府未控制 80% 时仍是临时政府，不能提前取得正式国号。
            if (previous != null && !previousHolds)
            {
                EventRecorder.Record(challenger.CoreKingdom, string.Format(LM.Get("warlord_era_incumbent_expelled_history"),
                    challenger.GetBaseEmpireFullName(), previous.GetBaseEmpireFullName()));
                DissolveContestingGovernment(previous, core);
            }
            rival = challenger;
            return null;
        }
        if (previousHolds)
        {
            if (challenger != null)
            {
                EventRecorder.Record(previous.CoreKingdom, string.Format(LM.Get("warlord_era_rival_defeated_history"),
                    previous.GetBaseEmpireFullName(), challenger.GetBaseEmpireFullName()));
                DissolveContestingGovernment(challenger, core);
            }
            core.rival_alliance_id = -1L;
            return previous;
        }
        foreach (Empire defeated in new[] { previous, challenger }
                     .Where(empire => empire != null && !Holds(held, empire)).Distinct())
            DissolveContestingGovernment(defeated, core);
        core.rival_alliance_id = -1L;
        return strongest;
    }

    private static bool Holds(Dictionary<Kingdom, int> held, Empire empire) =>
        empire?.CoreKingdom != null && held.ContainsKey(empire.CoreKingdom);

    // 与中央理念截然不同的势力另立中央，组建政府(临时政府)并向中央开战：
    //   · 联合：两家以上异见军阀结盟，合计控制中央 60% 以上的核心城市(北洋时期的国民革命政府)；
    //   · 独立：一家异见势力自身就有中央一半以上的核心城市，不必结盟(国共内战中的共产党政权)。
    private static Empire TryFormCoalition(EmpireCore core, Dictionary<Kingdom, int> held, Empire central)
    {
        Kingdom centralKingdom = central.CoreKingdom;
        // 民族统一战线期间不另立政府、不打内战
        if (NationalSentimentSystem.InUnitedFront(core)) return null;
        if (centralKingdom == null || !held.ContainsKey(centralKingdom) ||
            UnityEngine.Random.value >= CoalitionChance) return null;
        PartyIdeology centralIdeology = IdeologyFamilies.StateIdeology(centralKingdom);
        List<Kingdom> members = held.Keys.Where(holder => holder != centralKingdom &&
                IsLocalHolder(core, holder) && holder.HasRulerPerson() && !holder.hasAlliance() &&
                Government(holder) == null && !holder.IsInEmpire() && !CorpsSystem.CannotFundWar(holder) &&
                FeudalVassalService.GetOverlord(holder) == null &&
                holder.GetRegime()?.type == RegimeType.Modern &&
                PartySystem.IdeologyDistance(IdeologyFamilies.StateIdeology(holder), centralIdeology) >= OppositeIdeologyDistance)
            .OrderByDescending(holder => held[holder]).ToList();
        int centralHeld = held[centralKingdom];
        bool coalition = members.Count >= 2 && members.Sum(holder => held[holder]) >= centralHeld * CoalitionStrengthShare;
        Kingdom solo = members.FirstOrDefault(holder => held[holder] >= centralHeld * SoloRivalShare &&
                                                        HasGovernmentTitle(holder));
        if (!coalition && solo == null) return null;
        if (!coalition) members = new List<Kingdom> { solo };

        Kingdom leaderKingdom = members.FirstOrDefault(HasGovernmentTitle);
        if (leaderKingdom == null) return null;
        members.Remove(leaderKingdom);
        members.Insert(0, leaderKingdom);
        Dictionary<long, string> memberNames = members.ToDictionary(member => member.id, HolderName);
        // 够不着中央的先不组建：以前组建了、开战被远战闸拦下又解散，下回再来一遍，史书里白记"组建政府"
        if (FindActiveWar(leaderKingdom, centralKingdom) == null &&
            !WarReach.MayDeclare(leaderKingdom, centralKingdom, WarTypeLibrary.normal)) return null;
        Empire leader = ModernStateFormationSystem.FormGovernment(leaderKingdom);
        if (leader == null) return null;
        EmpireCore provisionalCore = EmpireCoreManager.Get(leader);
        if (provisionalCore != null && provisionalCore != core)
        {
            provisionalCore.warlord_parent_core_id = core.id;
            EmpireCoreManager.RestoreParentCities(provisionalCore);
        }

        if (coalition)
        {
            var joined = new List<Kingdom> { leaderKingdom };
            foreach (Kingdom member in members.Skip(1))
            {
                leader.join(member, pRecalc: false, pForce: true, pLegitimacyTransfer: true);
                if (member.GetEmpire() == leader) joined.Add(member);
            }
            leader.recalculate();
            members = joined;
            if (members.Count < 2)
            {
                DissolveContestingGovernment(leader, core, keepBloc: false);
                return null;
            }
        }

        War war = FindActiveWar(leaderKingdom, centralKingdom) ??
                  World.world.diplomacy.startWar(leaderKingdom, centralKingdom, WarTypeLibrary.normal);
        if (war == null)
        {
            DissolveContestingGovernment(leader, core, keepBloc: false);
            return null;
        }
        core.rival_alliance_id = -1L;
        foreach (Kingdom member in members.Skip(1))
            if (!war.hasKingdom(member)) war.joinAttackers(member);
        EmpireCoreControl.Invalidate(core);
        string ideology = PartySystem.GetIdeologyName(IdeologyFamilies.StateIdeology(leaderKingdom));
        bool strongUnification = HasStrongUnification(core.default_culture);
        EventRecorder.Record(leaderKingdom, members.Count >= 2
            ? string.Format(LM.Get(strongUnification
                    ? "warlord_era_strong_coalition_history" : "warlord_era_coalition_history"),
                string.Join(LM.Get("list_separator"), members.Select(member => memberNames[member.id])), ideology,
                central.GetBaseEmpireFullName())
            : string.Format(LM.Get(strongUnification
                    ? "warlord_era_strong_solo_rival_history" : "warlord_era_solo_rival_history"),
                HolderName(leaderKingdom), ideology, central.GetBaseEmpireFullName()));
        return leader;
    }

    private static bool HasGovernmentTitle(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt() || !kingdom.HasRulerPerson()) return false;
        return ModernStateFormationSystem.TryClaimSeatTitle(kingdom);
    }

    private static War FindActiveWar(Kingdom first, Kingdom second) => first?.getWars()
        ?.FirstOrDefault(war => war != null && war.isAlive() && !war.hasEnded() && war.hasKingdom(second));


    #endregion

    private static string HolderName(Kingdom holder) =>
        Government(holder)?.GetBaseEmpireFullName() ?? holder.GetKingdomFullName();

    private static Empire GetLiving(long id)
    {
        Empire empire = id > 0 ? ModClass.EMPIRE_MANAGER?.get(id) : null;
        return empire != null && !empire.isRekt() && !empire.IsArchived() ? empire : null;
    }

    private static void ResetEra(EmpireCore core)
    {
        core.fragmented_since = -1d;
        core.split_recognized = false;
        core.central_empire_id = -1L;
        core.rival_central_empire_id = -1L;
        core.rival_alliance_id = -1L;
        core.standoff_since = -1d;
    }

}
