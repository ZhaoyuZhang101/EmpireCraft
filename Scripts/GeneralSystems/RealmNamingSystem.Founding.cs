using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 选定国号(华夏，用户 2026-10-20 定，见方案"选定国号"一章)。帝国法理是大一号的王国法理(如晋之于韩赵魏)：
// 一片更大的地域名，由下面的王国法理组成；有人已用着它时，境内挑战的各家各用自家的王国法理名称帝。称帝时选号顺序——
//   ① 中兴沿用旧号(皇族接续，见 Empire.ReplaceEmpire)、复国用祖号(方位或"后"，见 SelectRestorationName)；
//   ② 帝国法理：据有它三分之二、占着它的首府(旧都)、它眼下无主且这个名字没人在用 → 用帝国法理名；几个都够格取主法理所在的那个；
//      名字已有人用、或它还归现存帝国 → 算挑战、僭越(建伪法理)，转③；挑战、去帝号战争、绝嗣裂土等非称帝剧情的不走这一步；
//   ③ 自家王国法理名：主法理，其次都城所在的王国法理(据点)；起义军打了前朝旗号的用前朝号；
//   ③' 先封王再受禅(用户 2026-11-10 "每次莫名其妙篡位的用的都是美号, 美号尽量留给游牧吧, 华夏有自己的规则"，问答选"先封王再受禅")：
//      自家的法理都是地名，或篡位的权臣手里没有封国，以籍贯(宗族郡望)、驻地为本，就近取一块不是地名的王国法理封为某王，
//      以封国为国号(曹魏、司马晋、刘宋、杨隋)。地名照旧不当国号(见 PlaceTitle)，找不到才用美号(见 EnfeoffedName)；
//   ④ 美号："大"加一个吉字，取本文化美号词库(没有就用华夏的)，本天下用过的跳过；有效国号是那一个字，"大"是前缀
//      (directPre "great"，用户 2026-10-27："国号不是大什么什么的，大应该为前缀""有效国号就应该是一个字")；
//   ⑤ 查重：本天下前朝(已亡帝国)用过的国号再用加"后"(世界法则「姓氏国号」开着时改加开国之君的姓，同姓用方位，方位也算不出加"后")；
//      同时并存的同名照同名相争(见 RealmNamingSystem.Contest)。
// 不论选哪个名都绑脚下的帝国法理(见 EmpireManager.NewEmpire)，帝国法理名第一次生成时定下，此后不改。
// 现代政体、原始部落不在此列(另有命名)。
public static partial class RealmNamingSystem
{
    public const int SourceGrandName = 5, SourceRebelBanner = 6, SourceUsurper = 7, SourceEnfeoffed = 9;

    // 起义军打前朝旗号的机会
    private const float RebelBannerChance = 0.3f;

    // 挑战称帝(去帝号战争，见 ImperialLegitimacyChallengeService.StartChallenge)：以自家王国法理名称帝，不走复国、帝国法理
    private static int _challengeFounding;

    public static void BeginChallengeFounding() => _challengeFounding++;
    public static void EndChallengeFounding() => _challengeFounding = Math.Max(0, _challengeFounding - 1);

    private static bool UsesFoundingRules(Kingdom kingdom)
    {
        RegimeType? type = kingdom?.GetRegime()?.type;
        return type != null && type != RegimeType.Modern && !RegimeManager.IsPrimitive(type);
    }

    // 华夏选号(Empire.SelectFoundingEmpireName → SelectFoundingName)
    private static EmpireFoundingNameChoice SelectHuaxiaName(Empire empire, Kingdom kingdom, EmpireCore riseCore,
        EmpireFormationRoute route)
    {
        if (!UsesFoundingRules(kingdom)) return null;
        EmpireCore lead = TianxiaSystem.LeadOf(kingdom.capital);
        bool proclaim = route != EmpireFormationRoute.None && _challengeFounding == 0;
        bool lineage = route is EmpireFormationRoute.Restoration or EmpireFormationRoute.Dominion or
            EmpireFormationRoute.Legitimacy or EmpireFormationRoute.Seal;
        // ① 复国：复国一类路线照旧；自立、霸权这些路线，国君出自亡国不满百年的前朝皇族、旧号没人在用，也打旧号
        if (proclaim && (lineage || OldDynastyHeir(RulerPersonText.ClanOf(kingdom.RulerPerson()), empire)))
        {
            EmpireFoundingNameChoice restored = SelectRestorationName(empire, kingdom, DominionCore(kingdom), riseCore);
            if (restored != null) return restored;
        }
        empire.data.name_blocked_core = "";
        empire.data.name_place_title = "";
        // ② 帝国法理：握着它的首府就用它的名字(用户 2026-11-08 "拿到帝国核心就能称帝"，不必据三分之二，也不论走哪条称帝路线)；
        //    别国已用这个名字为国号、它还归现存的帝国，就用自家发家的王国法理名(③)
        if (proclaim)
        {
            EmpireCore core = TitleNameCore(kingdom, empire);
            if (core != null)
            {
                string coreName = CoreName(core);
                empire.data.name_source = SourceEmpireTitle;
                empire.data.named_core_id = core.id;
                MarkReuse(empire, kingdom, coreName, lead);
                return new EmpireFoundingNameChoice(coreName, EmpireFoundingNameSource.DominionCore);
            }
            empire.data.name_blocked_core = CoreName(SeatCore(kingdom, empire));
        }
        // ③ 起义军打的前朝旗号
        if (_challengeFounding == 0 && SelectBannerName(empire, kingdom) is EmpireFoundingNameChoice banner) return banner;
        // ③ 自家王国法理名(地名起的王国法理不当帝国号)
        string own = OwnTitleName(kingdom, out string place);
        empire.data.name_place_title = place ?? "";
        if (!string.IsNullOrWhiteSpace(own))
        {
            empire.data.name_source = SourceKingdomTitle;
            MarkReuse(empire, kingdom, own, lead);
            return new EmpireFoundingNameChoice(own, EmpireFoundingNameSource.MainTitle);
        }
        // ③' 先封王再受禅：自家法理都是地名的，就近封一块古国式的王国法理
        string enfeoffed = EnfeoffedName(empire, BaseCities(kingdom.RulerPerson(), kingdom), kingdom.cities);
        if (!string.IsNullOrWhiteSpace(enfeoffed))
        {
            empire.data.name_source = SourceEnfeoffed;
            MarkReuse(empire, kingdom, enfeoffed, lead);
            LogService.LogInfo($"[EmpireCraft][选定国号] {kingdom.GetKingdomName()} 自家法理是地名，就近封于 {enfeoffed}");
            return new EmpireFoundingNameChoice(enfeoffed, EmpireFoundingNameSource.MainTitle);
        }
        // ④ 美号
        string grand = PickGrandName(CultureService.GetRealmCulture(kingdom), lead, kingdom.id, out string grandPrefix);
        if (string.IsNullOrWhiteSpace(grand)) return null;
        empire.data.name_source = SourceGrandName;
        empire.data.directPre = grandPrefix;
        LogService.LogInfo($"[EmpireCraft][选定国号] {kingdom.GetKingdomName()} 无王国法理可用，取美号 {grand}");
        return new EmpireFoundingNameChoice(grand, EmpireFoundingNameSource.GrandName);
    }

    // ② 够格的帝国法理：握着首府、无主、名字没别国在用、不是地名
    private static EmpireCore TitleNameCore(Kingdom kingdom, Empire founding)
    {
        EmpireCore core = SeatCore(kingdom, founding);
        return core != null && HolderOf(core, founding) == null && !EmpireCoreManager.IsClaimedByContest(core, founding) &&
               !NameInUse(CoreName(core), founding) && !IsPlaceName(CoreName(core))
            ? core
            : null;
    }

    // 握着首府的帝国法理(至少三城)：主法理所在的那个优先，其次据城多的
    public static EmpireCore SeatCore(Kingdom kingdom, Empire founding = null)
    {
        if (kingdom?.data == null || EmpireCoreControl.Sovereign(kingdom) != kingdom) return null;
        EmpireCore main = MainTitleCore(kingdom);
        EmpireCore best = null;
        int bestHeld = -1;
        foreach (EmpireCore core in EmpireCoreManager.EmpireCores.Values.ToList())
        {
            if (!IsFormalCore(core)) continue;
            (int held, int total) = Holding(core, kingdom);
            if (total < RealmNameRules.CoreNameMinCities) continue;
            City seat = EmpireCoreManager.GetRepresentativeCity(core);
            if (seat?.kingdom == null || EmpireCoreControl.Sovereign(seat.kingdom) != kingdom) continue;
            if (core == main) return core;
            if (held <= bestHeld) continue;
            best = core;
            bestHeld = held;
        }
        return best;
    }

    // 国君是不是前朝皇族的后人(分家往上找，见 RestorationHouse)、可以打旧号
    private static bool OldDynastyHeir(SpecificClan kingClan, Empire founding)
    {
        SpecificClan house = RestorationHouse(kingClan, founding);
        if (house == null) return false;
        double fall = house.empire_fall_timestamp;
        return RealmNameRules.TakesOldName(fall >= 0d, fall >= 0d ? Date.getYearsSince(fall) : 0,
            NameInUse(EmpireCoreManager.NormalizeCoreName(house.empire_name), founding));
    }

    // 这个名字眼下有现存帝国在用(不论前缀)
    private static bool NameInUse(string name, Empire except) =>
        !string.IsNullOrWhiteSpace(name) && ModClass.EMPIRE_MANAGER?.Any(other => other?.data != null && other != except &&
                                                                               !other.isRekt() && !other.IsArchived() &&
                                                                               other.CoreKingdom != null &&
                                                                               string.Equals(other.GetEmpireName(), name, StringComparison.Ordinal)) == true;

    // ③ 自家王国法理名：发家的主法理，其次都城所在的王国法理(据点)；照地名起的跳过，place 带回第一个跳过的
    private static string OwnTitleName(Kingdom kingdom, out string place)
    {
        place = null;
        foreach (KingdomTitle title in new[] { kingdom.GetMainTitle(), kingdom.capital?.GetTitle() })
        {
            string name = EmpireCoreManager.NormalizeCoreName(title?.data?.name);
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (!PlaceTitle(title)) return name;
            place ??= name;
        }
        return "";
    }

    // ④ 美号：本文化美号词库，没有就用华夏的；本天下用过的(现存、前朝)跳过。返回去掉前缀字的有效国号(大乾 → 乾)，
    // 前缀由 prefix 带回，调用方设成 directPre。词库、前缀可在文化规则里配(Setting.GrandName，政体编辑器"命名规则"页)：
    // 词库默认 GrandNames，前缀默认 great(大)，写 none 不加前缀；取义另放一个词库，key 是美号词条的 key 加 _meaning
    public const string GrandPrefix = "great", NoPrefix = "none", DefaultGrandGroup = "GrandNames";

    private static EmpireCraft.Scripts.Data.GrandNameSetting GrandSetting(string culture) =>
        !string.IsNullOrWhiteSpace(culture) && EmpireCraft.Scripts.Data.OnomasticsRule.ALL_CULTURE_RULE.TryGetValue(culture, out EmpireCraft.Scripts.Data.Setting setting)
            ? setting?.GrandName : null;

    // 美号词库的词条(key, 美号)：本文化的，没有就用华夏的；owner 是用上的那个文化(定前缀)
    private static List<(string key, string name)> GrandPool(string culture, out string owner)
    {
        string root = global::System.IO.Path.Combine(ModClass._declare.FolderPath, "Locales", "Cultures");
        foreach (string candidate in new[] { culture, HuaxiaLine })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            string group = GrandSetting(candidate)?.group?.Trim();
            if (string.IsNullOrWhiteSpace(group)) group = DefaultGrandGroup;
            // "别的文化:词库名"
            string fileOwner = candidate;
            int colon = group.IndexOf(':');
            if (colon > 0)
            {
                fileOwner = group.Substring(0, colon).Trim();
                group = group.Substring(colon + 1).Trim();
            }
            string path = global::System.IO.Path.Combine(root, $"Culture_{fileOwner}", $"{fileOwner}{group}.csv");
            if (!global::System.IO.File.Exists(path)) continue;
            var pool = new List<(string, string)>();
            foreach (string key in OnomasticsHelper.getKeysFromPath(path) ?? new List<string>())
            {
                if (string.IsNullOrWhiteSpace(key) || key.EndsWith("_meaning", StringComparison.Ordinal)) continue;
                string name = LM.Get(key)?.Trim();
                if (!string.IsNullOrWhiteSpace(name) && name != key) pool.Add((key, name));
            }
            if (pool.Count == 0) continue;
            owner = candidate;
            return pool;
        }
        owner = HuaxiaLine;
        return new List<(string, string)>();
    }

    // 这个文化的美号前缀：没配用 great，写 none 不加
    public static string GrandPrefixOf(string culture)
    {
        string prefix = GrandSetting(culture)?.prefix;
        if (prefix == null) return GrandPrefix;
        prefix = prefix.Trim();
        return prefix.Length == 0 || prefix.Equals(NoPrefix, StringComparison.OrdinalIgnoreCase) ? "" : prefix;
    }

    // 去掉前缀字的有效国号：词库里的词以前缀字(great → 大)开头的去掉那个字
    public static string GrandCore(string pooled, string prefix = GrandPrefix)
    {
        string name = pooled?.Trim() ?? "";
        if (string.IsNullOrEmpty(prefix)) return name;
        string text = LM.Get(prefix);
        if (string.IsNullOrWhiteSpace(text) || text == prefix) return name;
        return name.Length > text.Length && name.StartsWith(text, StringComparison.Ordinal) ? name.Substring(text.Length) : name;
    }

    public static string PickGrandName(string culture, EmpireCore lead, long seed, out string prefix)
    {
        List<(string key, string name)> pool = GrandPool(culture, out string owner);
        prefix = GrandPrefixOf(owner);
        if (pool.Count == 0) return "";
        var used = new HashSet<string>();
        foreach (string name in FallenDynasties(lead).Keys) used.Add(GrandCore(name, prefix));
        foreach (Empire empire in ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
            if (empire?.data != null && !empire.isRekt() && !empire.IsArchived()) used.Add(GrandCore(empire.GetEmpireName(), prefix));
        int start = (int)(Math.Abs(seed) % pool.Count);
        for (int i = 0; i < pool.Count; i++)
        {
            string name = GrandCore(pool[(start + i) % pool.Count].name, prefix);
            if (!string.IsNullOrWhiteSpace(name) && !used.Contains(name)) return name;
        }
        return "";
    }

    // 旧存档里国号整个记成"大某"的美号：改成去掉前缀字的有效国号、前缀照本文化美号前缀(读档时，见 DataManager)
    public static void NormalizeGrandName(Empire empire)
    {
        if (empire?.data == null || empire.CoreKingdom == null || empire.isRekt() || empire.IsArchived()) return;
        string name = empire.data.core_name?.Trim() ?? "";
        List<(string key, string name)> pool = GrandPool(CultureService.GetRealmCulture(empire.CoreKingdom), out string owner);
        string prefix = GrandPrefixOf(owner);
        string core = GrandCore(name, prefix);
        if (core == name || !pool.Any(entry => entry.name == name)) return;
        empire.data.directPre = prefix;
        empire.SetEmpireName(core, preserveEmpireType: true);
    }

    // 美号的取义(取义词库或语言文件里，key 是美号词条的 key 加 _meaning，如"取《易》'大哉乾元'之义")；没有返回空
    public static string GrandNameMeaning(string culture, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        List<(string key, string name)> pool = GrandPool(culture, out string owner);
        string prefix = GrandPrefixOf(owner);
        string core = GrandCore(name, prefix);
        foreach ((string key, string entry) in pool)
        {
            if (entry != name.Trim() && GrandCore(entry, prefix) != core) continue;
            string meaning = LM.Get(key + "_meaning");
            return string.IsNullOrWhiteSpace(meaning) || meaning == key + "_meaning" ? "" : meaning;
        }
        return "";
    }

    // 本天下前朝(已亡帝国)用过的国号 → (皇族的姓、那一朝的都城)。按天下各帝国法理记的历代帝国与史书取
    public static Dictionary<string, (string surname, City capital)> FallenDynasties(EmpireCore lead)
    {
        var result = new Dictionary<string, (string, City)>();
        if (lead == null || ModClass.EMPIRE_MANAGER == null) return result;
        foreach (EmpireCore core in TianxiaSystem.Members(lead))
        {
            City seat = core.GetCoreCapital() ?? EmpireCoreManager.GetRepresentativeCity(core);
            foreach (long id in core.empire_history_ids ?? new List<long>())
            {
                Empire living = ModClass.EMPIRE_MANAGER.get(id);
                if (living?.data != null && !living.isRekt() && !living.IsArchived()) continue;
                if (!ModClass.ALL_HISTORY_DATA.TryGetValue(id, out var histories) || histories == null) continue;
                foreach (EmpireCraftHistory history in histories)
                {
                    string name = EmpireCoreManager.NormalizeCoreName(history?.empire_name);
                    if (string.IsNullOrWhiteSpace(name) || result.ContainsKey(name)) continue;
                    result[name] = (history.royal_surname ?? "", seat);
                }
            }
        }
        return result;
    }

    // ⑤ 查重：前朝用过的国号再用冠方位(新都相对前朝都城)，同都、方位算不出才加"后"；
    // 世界法则「姓氏国号」开着时先冠开国之君的姓，与前朝同姓再按上面的方位、"后"走。
    // 已带前缀(复国的方位等)的不加
    private static void MarkReuse(Empire empire, Kingdom kingdom, string name, EmpireCore lead)
    {
        empire.data.directPre = "";
        if (lead == null || !FallenDynasties(lead).TryGetValue(name, out var former)) return;
        string prefix = ReusePrefix(kingdom, former);
        empire.data.directPre = prefix;
        empire.data.founding_prefix = prefix;
        LogService.LogInfo($"[EmpireCraft][选定国号] {kingdom.GetKingdomName()} 用 {name}，前朝用过，冠 {prefix}");
    }

    // 前朝用过的国号再用冠什么：
    //   · 世界法则「姓氏国号」开着、且与前朝不同姓：冠开国之君的姓(姓与名之间同方位前缀一样不空格)；
    //   · 其余一律先算方位(新都相对前朝都城，四方位)；同都、或方位算不出，才加"后"。
    // 以前法则没开(默认就没开)时直接返回"后"，方位压根不算，于是前朝用过的国号一律变成"后某"
    // (玩家 2026-11-07"能不能把这个后字去掉，改成东西也行")
    private static string ReusePrefix(Kingdom kingdom, (string surname, City capital) former)
    {
        if (EmpireCraftWorldLawLibrary.empirecraft_law_surname_dynasty?.isEnabled() == true)
        {
            string surname = RulerPersonText.ClanOf(kingdom.RulerPerson())?.name?.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(surname) && !string.Equals(surname, former.surname?.Trim(), StringComparison.Ordinal))
                return surname;
        }
        City mine = kingdom.capital;
        if (mine == null || former.capital == null || former.capital == mine) return RealmNameRules.Later;
        return RealmNameRules.Direction4(former.capital.city_center.x, former.capital.city_center.y,
            mine.city_center.x, mine.city_center.y) ?? RealmNameRules.Later;
    }

    // ③ 起义军：起事时打了前朝旗号的，称帝用前朝号；本天下有人在用同号按复国规则加方位或"后"
    private static EmpireFoundingNameChoice SelectBannerName(Empire empire, Kingdom kingdom)
    {
        var extra = kingdom.GetOrCreate();
        string banner = extra.rebel_banner_name?.Trim();
        if (string.IsNullOrWhiteSpace(banner)) return null;
        extra.rebel_banner_name = "";
        EmpireCore bannerCore = EmpireCoreManager.Get(extra.rebel_banner_core_id);
        extra.rebel_banner_core_id = -1L;
        string prefix = "";
        if (NameInUse(banner, empire))
        {
            City seat = bannerCore == null ? null : EmpireCoreManager.GetRepresentativeCity(bannerCore);
            EmpireCore here = kingdom.capital?.GetEmpireCore();
            prefix = here != null && here == bannerCore || seat == null || kingdom.capital == null
                ? RealmNameRules.Later
                : RealmNameRules.Direction4(seat.city_center.x, seat.city_center.y,
                    kingdom.capital.city_center.x, kingdom.capital.city_center.y) ?? RealmNameRules.Later;
        }
        empire.data.directPre = prefix;
        empire.data.founding_prefix = prefix;
        empire.data.name_source = SourceRebelBanner;
        LogService.LogInfo($"[EmpireCraft][选定国号] 起义军 {kingdom.GetKingdomName()} 打前朝旗号称帝，号 {banner}{(prefix.Length > 0 ? "，冠 " + prefix : "")}");
        return new EmpireFoundingNameChoice(banner, EmpireFoundingNameSource.RebelBanner);
    }

    // 起事(KingdomExtension.StartLocalRebelling，地方叛乱)：三成打前朝旗号，号称"复某军"
    public static void TryRaiseBanner(Kingdom rebels, Empire origin)
    {
        if (!Enabled || rebels?.data == null || rebels.HasMainTitle() || !IsHuaxia(rebels) || rebels.capital == null) return;
        if (UnityEngine.Random.value >= RebelBannerChance) return;
        (string name, long coreId) = FormerDynasty(TianxiaSystem.LeadOf(rebels.capital), origin);
        if (string.IsNullOrWhiteSpace(name)) return;
        var extra = rebels.GetOrCreate();
        extra.rebel_banner_name = name;
        extra.rebel_banner_core_id = coreId;
        rebels.data.name = string.Format(LM.Get("rebel_banner_army"), name).UseLocalizedNameSeparator();
        LogService.LogInfo($"[EmpireCraft][起义旗号] {rebels.capital.GetCityName()} 起事，号 {rebels.data.name}");
    }

    // 前朝：本天下当前在位王朝之前、已亡的那一朝(最近亡的)，名字与在位王朝不同、眼下没人在用
    private static (string name, long coreId) FormerDynasty(EmpireCore lead, Empire reigning)
    {
        if (lead == null || ModClass.EMPIRE_MANAGER == null) return ("", -1L);
        string current = reigning?.GetEmpireName() ?? "";
        SpecificClan best = null;
        EmpireCore bestCore = null;
        SpecificClan[] clans;
        try
        {
            clans = SpecificClanManager._specificClans.ToArray();
        }
        catch
        {
            return ("", -1L);
        }
        foreach (SpecificClan clan in clans)
        {
            if (clan == null || !clan.HasHistoryEmpire() || clan.empire_fall_timestamp < 0d) continue;
            if (best != null && clan.empire_fall_timestamp <= best.empire_fall_timestamp) continue;
            string name = EmpireCoreManager.NormalizeCoreName(clan.empire_name);
            if (string.IsNullOrWhiteSpace(name) || string.Equals(name, current, StringComparison.Ordinal) || NameInUse(name, null)) continue;
            EmpireCore core = AncestralCore(clan);
            if (core == null || TianxiaSystem.Lead(core) != lead) continue;
            if (ModClass.EMPIRE_MANAGER.Any(empire => empire?.data != null && !empire.isRekt() && !empire.IsArchived() &&
                                                      SpecificClanManager.SameLineage(empire.EmpireSpecificClan, clan))) continue;
            best = clan;
            bestCore = core;
        }
        return best == null ? ("", -1L) : (EmpireCoreManager.NormalizeCoreName(best.empire_name), bestCore?.id ?? -1L);
    }

    // 帝国内部改朝换代(权臣篡位、外戚代立、太后另立……，见 Empire.NewEmperor)：用篡位者的封国名(他持有的王国法理)，没有封国用美号；
    // 宗室复辟(篡位者的宗族建过帝国)沿用旧号，不走这里。返回 false = 不是华夏、照旧规则
    public static bool NameUsurper(Empire empire, Actor usurper)
    {
        if (!Enabled || empire?.data == null || empire.CoreKingdom == null || !IsHuaxia(empire) ||
            !UsesFoundingRules(empire.CoreKingdom)) return false;
        string before = empire.GetEmpireFullName();
        string fief = "";
        // 封国：他持有的王国法理(即位时接过来的京畿主法理、都城法理不算)
        KingdomTitle seatTitle = empire.CoreKingdom.GetMainTitle(), capitalTitle = empire.CoreKingdom.capital?.GetTitle();
        // 照地名起的封国不当帝国号，改用美号
        foreach (long titleId in usurper?.GetOwnedTitle()?.ToList() ?? new List<long>())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER?.get(titleId);
            if (title == null || title == seatTitle || title == capitalTitle || PlaceTitle(title)) continue;
            fief = EmpireCoreManager.NormalizeCoreName(title.data?.name);
            if (!string.IsNullOrWhiteSpace(fief)) break;
        }
        KingdomTitle home = usurper?.kingdom != null && usurper.kingdom != empire.CoreKingdom ? usurper.kingdom.GetMainTitle() : null;
        if (string.IsNullOrWhiteSpace(fief) && home != null && !PlaceTitle(home))
            fief = EmpireCoreManager.NormalizeCoreName(home.data?.name);
        empire.data.name_blocked_core = "";
        empire.data.name_place_title = "";
        EmpireCore lead = TianxiaSystem.Lead(EmpireCoreManager.Get(empire));
        empire.data.founding_prefix = "";
        // 先封王再受禅：手里没有能当国号的封国，以籍贯、驻地为本就近封一块(见 EnfeoffedName)
        if (string.IsNullOrWhiteSpace(fief) || string.Equals(fief, empire.GetEmpireName(), StringComparison.Ordinal))
            fief = EnfeoffedName(empire, BaseCities(usurper, empire.CoreKingdom), EmpireMembershipService.EnumerateCities(empire),
                empire.GetEmpireName());
        if (!string.IsNullOrWhiteSpace(fief) && !string.Equals(fief, empire.GetEmpireName(), StringComparison.Ordinal))
        {
            MarkReuse(empire, empire.CoreKingdom, fief, lead);
            empire.data.name_source = SourceUsurper;
        }
        else
        {
            fief = PickGrandName(CultureService.GetRealmCulture(empire.CoreKingdom), lead, usurper?.id ?? empire.id, out string grandPrefix);
            if (string.IsNullOrWhiteSpace(fief)) return false;
            empire.data.directPre = grandPrefix;
            empire.data.name_source = SourceGrandName;
        }
        empire.SetEmpireName(fief);
        EventRecorder.Record(empire, string.Format(LM.Get("realm_usurper_name_history"), usurper?.getName() ?? "", before,
            empire.GetEmpireFullName()));
        LogService.LogInfo($"[EmpireCraft][选定国号] {before} 改朝，{usurper?.getName()} 定号 {empire.GetEmpireFullName()}");
        return true;
    }

    // 先封王再受禅：以 bases(籍贯郡望、驻地)为本，先看它们自己的王国法理，再在 pool 的城里由近到远找；
    // 取不是地名、不是 avoid、眼下没有别国用作国号的第一块。找不到返回空(调用方再用美号)
    internal static string EnfeoffedName(Empire empire, List<City> bases, IEnumerable<City> pool, params string[] avoid)
    {
        List<City> origins = bases.Where(city => city?.data != null && !city.isRekt()).ToList();
        if (origins.Count == 0) return "";
        City anchor = origins[0];
        IEnumerable<City> nearby = (pool ?? Enumerable.Empty<City>()).Where(city => city?.data != null && !city.isRekt())
            .OrderBy(city => UnityEngine.Vector2.Distance(city.city_center, anchor.city_center));
        var seen = new HashSet<long>();
        foreach (City city in origins.Concat(nearby))
        {
            KingdomTitle title = city.GetTitle();
            if (title?.data == null || !seen.Add(title.id) || PlaceTitle(title)) continue;
            string name = EmpireCoreManager.NormalizeCoreName(title.data.name);
            if (string.IsNullOrWhiteSpace(name) || avoid.Any(other => string.Equals(other, name, StringComparison.Ordinal)) ||
                NameInUse(name, empire)) continue;
            return name;
        }
        return "";
    }

    // 籍贯与驻地：宗族郡望(世家的郡望之城，否则族人最早定居的城)、本人所在的城、本国都城
    private static List<City> BaseCities(Actor actor, Kingdom kingdom) => BaseCities(PersonView.Of(actor), kingdom);

    // 按人(君主没有实体的看族谱的宗族、记下的所在城)
    private static List<City> BaseCities(PersonView actor, Kingdom kingdom)
    {
        var result = new List<City>();
        SpecificClan clan = RulerPersonText.ClanOf(actor);
        if (clan != null)
        {
            long seat = clan.gentry_seat_city_id;
            if (seat < 0 && clan.city_settle_since != null && clan.city_settle_since.Count > 0)
                seat = clan.city_settle_since.OrderBy(pair => pair.Value).First().Key;
            if (seat >= 0 && World.world.cities.get(seat) is City home) result.Add(home);
        }
        if (actor.City != null) result.Add(actor.City);
        if (actor.Kingdom?.capital != null) result.Add(actor.Kingdom.capital);
        if (kingdom?.capital != null) result.Add(kingdom.capital);
        return result;
    }

    // 外族入主采纳中原制度(兼用、从俗，见 CompositeEmpireService.TryAdoptInstitutionalCultureName)：改用美号
    public static string ConquestGrandName(Empire empire, string institutionalCulture)
    {
        if (!Enabled || empire?.data == null || InstitutionSystem.GetCultureLine(institutionalCulture) != HuaxiaLine) return null;
        string grand = PickGrandName(institutionalCulture, TianxiaSystem.Lead(EmpireCoreManager.Get(empire)), empire.id, out string grandPrefix);
        if (string.IsNullOrWhiteSpace(grand)) return null;
        empire.data.directPre = grandPrefix;
        empire.data.name_source = SourceGrandName;
        return grand;
    }
}
