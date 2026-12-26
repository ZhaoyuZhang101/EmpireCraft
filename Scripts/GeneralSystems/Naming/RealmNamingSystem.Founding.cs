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
//   ①' 受前朝赐国姓的，那一朝亡后接着打它的国号(见 SelectGrantedName)；
//   ② 帝国法理：握着它的首府、或占着它过半的城，名字眼下没有别的帝国在用 → 用帝国法理名，它名义上还归正统王朝也一样
//      (用户 2026-12-19 选"先帝国法理再起家法理"：以前要它无主，正统王朝在位时占着整个楚也叫荆、都城洪州的称会稽)；
//      几个都够格时主法理所在的优先，其次握首府的、据城多的；它还归现存帝国的照旧算僭越(建伪法理)；挑战称帝、裂土称帝也走这一步；
//   ③ 自家王国法理名：起家的那块(主法理，没有就都城所在，即"称帝法理")；那块是地名、或名字已有人用，才轮到手里跟它同系的各块里
//      最重要的那块(见 TitleImportanceSystem)；再没有合用的照旧主法理、都城所在的王国法理(据点)；起义军打了前朝旗号的用前朝号；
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
    public const int SourceGrandName = 5, SourceRebelBanner = 6, SourceUsurper = 7, SourceEnfeoffed = 9, SourceAncestral = 10, SourceGranted = 12;

    // 攀附同姓前代(用户 2026-12-12 "也可以攀附历史国家如果姓氏相同""就像成国改汉，还有南汉一样")：
    // 刘渊、刘知远、刘䶮称汉，李昪称唐，皆以同姓自托前代之胄、以系人心。本天下亡了的同姓王朝六成攀附(再用加方位，南汉、后唐)；
    // 没有的，照历代同姓国号表(Culture_Huaxia/HuaxiaAncestralDynasties.csv)三成五攀附
    private const float AncestralFallenChance = 0.6f, AncestralHistoricChance = 0.35f;
    // 立国后改号攀附(李寿改成为汉、刘䶮改越为汉)：每年这个机会
    private const float AncestralRenameChance = 0.03f;

    // 起义军打前朝旗号的机会
    private const float RebelBannerChance = 0.3f;
    // 前朝旗号只打统治过起事之地的(红巾军在中原复宋、绿林在关东复汉)，打哪一朝、念到什么时候见 FormerDynasties：
    // 以前打的是本天下最近亡的那一朝，不论远近，关中起事打出江南吴国的旗号(用户 2026-12-12 转群友"这么远""这个姓从没称帝过")

    // 挑战称帝(去帝号战争，见 ImperialLegitimacyChallengeService.StartChallenge)：不走复国、攀附同姓；帝国法理照②，够格就用它的名
    private static int _challengeFounding;

    public static void BeginChallengeFounding() => _challengeFounding++;
    public static void EndChallengeFounding() => _challengeFounding = Math.Max(0, _challengeFounding - 1);

    // 天下裂土、强藩据地称帝(见 InterregnumSystem.TryFracture；用户 2026-12-12 转群友"权臣篡位后分裂，国号不对""为什么称帝没有用法理")：
    // 照称帝的规矩先看②帝国法理(据有哪片地方的帝国法理首府就用它的名，如据荆州称楚)；原是行政区的，州名、道名
    // (荆州、广州、幽州)是地名不当国号，转③'就近封一块古国式的王国法理。以前不走②，拿行政区名当了国号，满地"荆州朝""广州朝"
    private static int _fractureFounding;
    // 改掉地名国号时重走定号(见 TryRetitlePlaceName)
    private static int _retitling;
    private static string _fractureRegionName;

    public static void BeginFractureFounding(string regionName)
    {
        _fractureFounding++;
        _fractureRegionName = EmpireCoreManager.NormalizeCoreName(regionName);
    }

    public static void EndFractureFounding()
    {
        _fractureFounding = Math.Max(0, _fractureFounding - 1);
        if (_fractureFounding == 0) _fractureRegionName = null;
    }

    // 改国号(用户 2026-12-12 "而是用的城市名称""就算临时称帝了名字不对后续也可以改国号")：华夏帝国的国号是城名、州名这类地名的
    // (旧存档里裂土称帝的"荆州朝""广州朝"，或别的路子漏进来的)，每年一检(见 CapitalLossNamingSystem.TryYearlyScan)，
    // 照称帝选号重取：②握着首府的帝国法理名 → ③自家不是地名的王国法理名 → ③'就近受封 → ④美号；
    // 剧本定的、玩家自定的、持普世之名的不动。自家伪法理也叫这个地名的，法理名跟着改
    public static bool TryRetitlePlaceName(Empire empire)
    {
        if (!Enabled || empire?.data == null || empire.isRekt() || empire.IsArchived()) return false;
        Kingdom kingdom = empire.CoreKingdom;
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.capital == null || !IsHuaxia(empire) || !UsesFoundingRules(kingdom))
            return false;
        if (kingdom.HasCustomCountryNaming() || empire.data.name_source == SourceScenario || HoldsUniversal(empire)) return false;
        // 宗主赐的国号(朝鲜)不改：显示的一直是赐号，改了也白改，每年还记一笔
        if (SubTianxia.BestowedName(kingdom).Length > 0) return false;
        // 奉着别人的正朔、国号是天子所赐的，不自己改
        if (GrantedName(empire, kingdom)) return false;
        // 名号交给 AI 的由它自己议，不替它改(见 Council)
        if (AiRulerBook.Reserves(kingdom, "name")) return false;
        // 冠着失都方位、或让过号的不改(改号会清掉方位，收复旧都时又按旧前缀还原，见 CapitalLossNamingSystem、Contest.Yield)
        if (empire.data.capital_loss_prefix_applied || empire.data.title_claim_yielded) return false;
        string old = EmpireCoreManager.NormalizeCoreName(empire.GetEmpireName());
        if (string.IsNullOrWhiteSpace(old)) return false;
        // 用着子天下法理之名的也改(见 SubTianxia.NameBarred)
        bool barred = SubTianxia.NameBarred(old, kingdom);
        if (!barred && !IsPlaceName(old)) return false;
        string oldFull = empire.GetEmpireFullName();
        // 按称帝定号的同一套顺序重取(帝国法理 → 攀附同姓 → 自家王国法理 → 就近受封 → 美号)，只是不走复国、前朝旗号
        int oldSource = empire.data.name_source;
        long oldCore = empire.data.named_core_id;
        string oldPre = empire.data.directPre, oldPlace = empire.data.name_place_title,
            oldBlocked = empire.data.name_blocked_core, oldSurname = empire.data.ancestral_surname;
        _retitling++;
        EmpireFoundingNameChoice choice;
        try { choice = SelectHuaxiaName(empire, kingdom, null, EmpireFormationRoute.None); }
        finally { _retitling--; }
        string name = choice?.Name;
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, old, StringComparison.Ordinal) || IsPlaceName(name) || SubTianxia.NameBarred(name, kingdom))
        {
            empire.data.name_source = oldSource;
            empire.data.named_core_id = oldCore;
            empire.data.directPre = oldPre;
            empire.data.name_place_title = oldPlace;
            empire.data.name_blocked_core = oldBlocked;
            empire.data.ancestral_surname = oldSurname;
            return false;
        }
        if (!barred) empire.data.name_place_title = old;
        empire.SetEmpireName(name, preserveEmpireType: true);
        // 自家的伪法理(裂土、挑战称帝另立的)也叫这个地名的，跟着改
        EmpireCore own = EmpireCoreManager.Get(empire);
        if (own != null && own.false_core_against_empire_id > 0 &&
            string.Equals(EmpireCoreManager.NormalizeCoreName(own.name), old, StringComparison.Ordinal) && !CoreNameTaken(name))
            own.name = name;
        string text = string.Format(LM.Get(barred ? "realm_retitle_sub_history" : "realm_retitle_place_history"), oldFull, empire.GetEmpireFullName());
        EventRecorder.Record(empire, text);
        LogService.LogInfo($"[EmpireCraft][改国号] {text}");
        return true;
    }

    // 君主的姓：照族谱记的姓(见 SurnameInheritanceSystem.SurnameOf)
    private static string Surname(PersonView ruler) => SurnameInheritanceSystem.SurnameOf(ruler.Identity)?.Trim() ?? "";

    // 历代同姓国号表里这个姓能攀附的国号("刘|汉"、"萧|梁/齐"，按当前语言)。
    // 并列的用 / 隔开：加载器按逗号切列，格里有逗号整份表就读不进来
    private static List<string> HistoricAncestralNames(string surname)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(surname) || ModClass._declare == null) return result;
        string path = global::System.IO.Path.Combine(ModClass._declare.FolderPath, "Locales", "Cultures", "Culture_Huaxia",
            "HuaxiaAncestralDynasties.csv");
        if (!global::System.IO.File.Exists(path)) return result;
        foreach (string key in OnomasticsHelper.getKeysFromPath(path) ?? new List<string>())
        {
            string entry = LM.Get(key);
            int bar = entry?.IndexOf('|') ?? -1;
            if (bar <= 0) continue;
            if (!entry.Substring(0, bar).Split('/').Any(part => string.Equals(part.Trim(), surname, StringComparison.Ordinal))) continue;
            result.AddRange(entry.Substring(bar + 1).Split('/').Select(part => part.Trim()).Where(part => part.Length > 0));
        }
        return result;
    }

    // 能攀附的同姓前代国号：本天下亡了的同姓王朝优先，其次历代同姓国号；眼下有人用的、地名不算
    private static string AncestralName(string surname, EmpireCore lead, Empire except, out bool fallen)
    {
        fallen = false;
        if (string.IsNullOrWhiteSpace(surname)) return null;
        foreach (var pair in FallenDynasties(lead))
        {
            if (!string.Equals(EmpireCoreManager.NormalizeCoreName(pair.Value.surname), surname, StringComparison.Ordinal)) continue;
            if (NameInUse(pair.Key, except) || IsPlaceName(pair.Key)) continue;
            fallen = true;
            return pair.Key;
        }
        return HistoricAncestralNames(surname).FirstOrDefault(name => !NameInUse(name, except) && !IsPlaceName(name));
    }

    private static EmpireFoundingNameChoice SelectAncestralName(Empire empire, Kingdom kingdom, EmpireCore lead)
    {
        string surname = Surname(kingdom.RulerPerson());
        string name = AncestralName(surname, lead, empire, out bool fallen);
        if (string.IsNullOrWhiteSpace(name) ||
            UnityEngine.Random.value >= (fallen ? AncestralFallenChance : AncestralHistoricChance)) return null;
        empire.data.name_source = SourceAncestral;
        empire.data.ancestral_surname = surname;
        MarkReuse(empire, kingdom, name, lead);
        LogService.LogInfo($"[EmpireCraft][选定国号] {kingdom.GetKingdomName()} {surname}氏攀附同姓前代，号 {name}");
        return new EmpireFoundingNameChoice(name, EmpireFoundingNameSource.Ancestral, surname);
    }

    // 受前朝赐国姓的，那一朝亡了，以它的国号立国(用户 2026-12-24 "还有后唐")：名字眼下没人在用才行，再用照例冠方位或"后"；
    // 自家本就是亡国皇族的走①复国，挑战称帝、改地名国号的不走
    private static EmpireFoundingNameChoice SelectGrantedName(Empire empire, Kingdom kingdom, EmpireFormationRoute route)
    {
        if (route == EmpireFormationRoute.None && _fractureFounding == 0 || _challengeFounding > 0 || _retitling > 0 || kingdom.capital == null ||
            !UsesFoundingRules(kingdom)) return null;
        SpecificClan clan = RulerPersonText.ClanOf(kingdom.RulerPerson());
        string name = LineageBook.GrantedDynasty(clan);
        if (name == null || NameInUse(name, empire) || IsPlaceName(name) || OldDynastyHeir(clan, empire) ||
            UnityEngine.Random.value >= GenealogyRules.Config.register.grant_name) return null;
        empire.data.name_blocked_core = empire.data.name_place_title = "";
        empire.data.name_source = SourceGranted;
        empire.data.ancestral_surname = clan.name;
        MarkReuse(empire, kingdom, name, TianxiaSystem.LeadOf(kingdom.capital));
        LogService.LogInfo($"[EmpireCraft][选定国号] {kingdom.GetKingdomName()} 受前朝赐姓{clan.name}，仍号 {name}");
        return new EmpireFoundingNameChoice(name, EmpireFoundingNameSource.GrantedSurname, clan.name);
    }

    // 国号不由自己定的：还奉着一个朝廷(霸府国公、称藩的诸侯，见 VassalCourt.LordOf)，或国号就是当初天子所赐的那个
    private static bool GrantedName(Empire empire, Kingdom kingdom) =>
        VassalCourt.LordOf(kingdom) != null ||
        !string.IsNullOrEmpty(empire.data.granted_name) && string.Equals(empire.data.granted_name, empire.GetEmpireName(), StringComparison.Ordinal);

    // 立国后改号攀附同姓前代(李寿改成为汉、刘䶮改越为汉)：发家法理名、美号起的号才改；
    // 受封之国的号(先封王再受禅、篡位者的封国、天子所赐)不改(用户 2026-12-24 "他本来就是晋国公还是天子封的怎么能自己随意改国号")，剧本定的、玩家自定、复国承祖号、据帝国法理为号、持普世之名的不改。每年一检(见 CapitalLossNamingSystem.TryYearlyScan)
    public static bool TryAncestralRename(Empire empire)
    {
        if (!Enabled || empire?.data == null || empire.isRekt() || empire.IsArchived()) return false;
        Kingdom kingdom = empire.CoreKingdom;
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.capital == null || !IsHuaxia(empire) || !UsesFoundingRules(kingdom))
            return false;
        int source = empire.data.name_source;
        if (source != SourceKingdomTitle && source != SourceGrandName || GrantedName(empire, kingdom)) return false;
        if (kingdom.HasCustomCountryNaming() || HoldsUniversal(empire) || AiRulerBook.Reserves(kingdom, "name")) return false;
        if (empire.data.capital_loss_prefix_applied || empire.data.title_claim_yielded) return false;
        if (UnityEngine.Random.value >= AncestralRenameChance) return false;
        EmpireCore lead = TianxiaSystem.LeadOf(kingdom.capital);
        string surname = Surname(kingdom.RulerPerson());
        string name = AncestralName(surname, lead, empire, out _);
        string old = EmpireCoreManager.NormalizeCoreName(empire.GetEmpireName());
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, old, StringComparison.Ordinal)) return false;
        string oldFull = empire.GetEmpireFullName();
        empire.data.name_source = SourceAncestral;
        empire.data.ancestral_surname = surname;
        empire.data.named_core_id = -1L;
        MarkReuse(empire, kingdom, name, lead);
        empire.SetEmpireName(name, preserveEmpireType: true);
        string text = string.Format(LM.Get("realm_ancestral_rename_history"), kingdom.RulerPerson().Name, surname, name, oldFull,
            empire.GetEmpireFullName());
        EventRecorder.Record(empire, text);
        LogService.LogInfo($"[EmpireCraft][改国号] {text}");
        return true;
    }

    private static bool FractureRegionName(string name) =>
        _fractureFounding > 0 && !string.IsNullOrWhiteSpace(_fractureRegionName) &&
        string.Equals(EmpireCoreManager.NormalizeCoreName(name), _fractureRegionName, StringComparison.Ordinal);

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
        bool proclaim = (route != EmpireFormationRoute.None || _fractureFounding > 0 || _retitling > 0) && _challengeFounding == 0;
        bool lineage = route is EmpireFormationRoute.Restoration or EmpireFormationRoute.Dominion or
            EmpireFormationRoute.Legitimacy or EmpireFormationRoute.Seal;
        // ① 复国：复国一类路线照旧；自立、霸权这些路线，国君出自亡国不满百年的前朝皇族、旧号没人在用，也打旧号
        if (proclaim && _retitling == 0 && (lineage || OldDynastyHeir(RulerPersonText.ClanOf(kingdom.RulerPerson()), empire)))
        {
            EmpireFoundingNameChoice restored = SelectRestorationName(empire, kingdom, DominionCore(kingdom), riseCore);
            if (restored != null) return restored;
        }
        empire.data.name_blocked_core = "";
        empire.data.name_place_title = "";
        // ② 帝国法理：握着它的首府(用户 2026-11-08 "拿到帝国核心就能称帝")或占着它过半的城就用它的名字，不论走哪条称帝路线，
        //    挑战称帝也一样(用户 2026-12-19)；别国已用这个名字为国号，就用自家发家的王国法理名(③)
        if (proclaim || _challengeFounding > 0)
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
            // 只因是上一朝旧号而让开的，不算被别国占着
            string first = CoreName(NameCores(kingdom).FirstOrDefault());
            empire.data.name_blocked_core = StaleFor(kingdom, first) && !NameInUse(first, empire) ? "" : first;
        }
        // ②' 攀附同姓前代
        if (proclaim && SelectAncestralName(empire, kingdom, lead) is EmpireFoundingNameChoice ancestral) return ancestral;
        // ③ 起义军打的前朝旗号
        if (_challengeFounding == 0 && _retitling == 0 && SelectBannerName(empire, kingdom) is EmpireFoundingNameChoice banner) return banner;
        // ③ 自家王国法理名(地名起的王国法理不当帝国号)
        string own = OwnTitleName(kingdom, empire, out string place);
        empire.data.name_place_title = place ?? "";
        if (!string.IsNullOrWhiteSpace(own))
        {
            empire.data.name_source = SourceKingdomTitle;
            MarkReuse(empire, kingdom, own, lead);
            return new EmpireFoundingNameChoice(own, EmpireFoundingNameSource.MainTitle);
        }
        // 减分的上一朝旧号：自家没有别的可用，才轮到它(冠方位或"后")
        EmpireCore stale = proclaim || _challengeFounding > 0
            ? NameCores(kingdom).FirstOrDefault(core => StaleFor(kingdom, CoreName(core)) && NameFree(core, empire)) : null;
        if (stale != null)
        {
            string staleName = CoreName(stale);
            empire.data.name_source = SourceEmpireTitle;
            empire.data.named_core_id = stale.id;
            MarkReuse(empire, kingdom, staleName, lead);
            return new EmpireFoundingNameChoice(staleName, EmpireFoundingNameSource.DominionCore);
        }
        // ③' 先封王再受禅：自家法理都是地名的，就近封一块古国式的王国法理
        string enfeoffed = EnfeoffedName(empire, BaseCities(kingdom.RulerPerson(), kingdom), kingdom.cities);
        if (!string.IsNullOrWhiteSpace(enfeoffed))
        {
            empire.data.name_source = SourceEnfeoffed;
            MarkReuse(empire, kingdom, enfeoffed, lead);
            LogService.LogInfo($"[EmpireCraft][选定国号] {kingdom.GetKingdomName()} 自家法理是地名，就近封于 {enfeoffed}");
            return new EmpireFoundingNameChoice(enfeoffed, EmpireFoundingNameSource.Enfeoffed);
        }
        // ④ 美号
        string grand = PickGrandName(CultureService.GetRealmCulture(kingdom), lead, kingdom.id, out string grandPrefix);
        if (string.IsNullOrWhiteSpace(grand)) return null;
        empire.data.name_source = SourceGrandName;
        empire.data.directPre = grandPrefix;
        LogService.LogInfo($"[EmpireCraft][选定国号] {kingdom.GetKingdomName()} 无王国法理可用，取美号 {grand}");
        return new EmpireFoundingNameChoice(grand, EmpireFoundingNameSource.GrandName);
    }

    // ② 够格的帝国法理：握着首府或占着过半的城、名字没别国在用、不是地名。眼下归不归别的帝国不管(用户 2026-12-19
    // "先帝国法理再起家法理"：以前要它无主，正统王朝在位时谁都够不上，占着整个楚的称帝叫了荆)
    private static EmpireCore TitleNameCore(Kingdom kingdom, Empire founding) =>
        NameCores(kingdom).FirstOrDefault(core => NameFree(core, founding) && !StaleFor(kingdom, CoreName(core)));

    private static bool NameFree(EmpireCore core, Empire founding) => !NameInUse(CoreName(core), founding) && !IsPlaceName(CoreName(core));

    // 这个名字是本天下上一个大一统王朝(天命名录最后一代)的国号，国君又跟那一朝非亲非故(见 RealmNameRules.StaleName)。
    // 同宗的、同姓的不算；打前朝宗室旗号的另走 ③ 前朝旗号
    private static bool StaleFor(Kingdom kingdom, string name)
    {
        MandateRecord last = TianxiaSystem.LeadOf(kingdom?.capital)?.mandate_history?.LastOrDefault(record => record != null);
        if (last == null) return false;
        PersonView ruler = kingdom.RulerPerson();
        SpecificClan clan = RulerPersonText.ClanOf(ruler), root = clan?.GetRootClan() ?? clan;
        string surname = Surname(ruler), dynasty = EmpireCoreManager.NormalizeCoreName(last.dynasty);
        bool kin = root != null && last.house_ids?.Contains(root.id) == true ||
                   !string.IsNullOrWhiteSpace(dynasty) && (dynasty == surname || dynasty == EmpireCoreManager.NormalizeCoreName(clan?.name));
        return RealmNameRules.StaleName(name, EmpireCoreManager.NormalizeCoreName(last.kingdom_name), kin);
    }

    // 本国(连同附庸)握着首府、或占着过半城的正式帝国法理(至少三城)：主法理所在的在前，其次握首府的、据城多的。
    // 首府看本地的(见 EmpireCoreManager.GetHomeCity)：几家共一座古都，只占西安的不能号蜀
    public static List<EmpireCore> NameCores(Kingdom kingdom)
    {
        var found = new List<(EmpireCore core, bool main, bool seat, int held)>();
        if (kingdom?.data == null || kingdom.isRekt() || EmpireCoreControl.Sovereign(kingdom) != kingdom) return new List<EmpireCore>();
        EmpireCore main = MainTitleCore(kingdom);
        foreach (EmpireCore core in EmpireCoreManager.EmpireCores.Values.ToList())
        {
            if (!IsFormalCore(core)) continue;
            (int held, int total) = Holding(core, kingdom);
            if (total < RealmNameRules.CoreNameMinCities || held <= 0) continue;
            City seat = EmpireCoreManager.GetHomeCity(core);
            bool seated = seat?.kingdom != null && EmpireCoreControl.Sovereign(seat.kingdom) == kingdom;
            if (!seated && !RealmNameRules.HoldsMajority(held, total)) continue;
            found.Add((core, core == main, seated, held));
        }
        return found.OrderByDescending(item => item.main).ThenByDescending(item => item.seat).ThenByDescending(item => item.held)
            .ThenBy(item => item.core.id).Select(item => item.core).ToList();
    }

    // 这块王国法理上面够格当国号的帝国法理(韩赵魏之上的晋)：据有它首府的称帝就用它的名字，同系打头的那块是退路。
    // 只看法理本身，不管眼下归谁、名字有没有别国在用(界面用，见 KingdomTitleWindow 的排位)
    public static EmpireCore NameCore(KingdomTitle title)
    {
        EmpireCore core = title == null ? null : EmpireCoreManager.LawfulCoreOf(title);
        return IsFormalCore(core) && EmpireCoreControl.GetHolders(core).total >= RealmNameRules.CoreNameMinCities && !IsPlaceName(CoreName(core)) ? core : null;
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
            City seat = EmpireCoreManager.GetHomeCity(core);
            if (seat?.kingdom == null || EmpireCoreControl.Sovereign(seat.kingdom) != kingdom) continue;
            if (core == main) return core;
            if (held <= bestHeld) continue;
            best = core;
            bestHeld = held;
        }
        return best;
    }

    // 国君是不是前朝皇族的后人(分家往上找，见 RestorationHouse)、可以打旧号
    internal static bool OldDynastyHeir(SpecificClan kingClan, Empire founding)
    {
        SpecificClan house = RestorationHouse(kingClan, founding);
        if (house == null) return false;
        double fall = house.empire_fall_timestamp;
        return RealmNameRules.TakesOldName(fall >= 0d, fall >= 0d ? Date.getYearsSince(fall) : 0,
            NameInUse(EmpireCoreManager.NormalizeCoreName(house.empire_name), founding));
    }

    // 这个名字眼下有现存帝国在用(不论前缀)
    // 这一回立国不许用的国号：盟主弑义帝、受禅自立，不能再号前朝(见 RighteousEmperor.Seize)
    internal static string BarredName;

    internal static bool NameInUse(string name, Empire except) =>
        Barred(name) || NameHeld(name, except) || SubTianxia.NameBarred(name, except?.CoreKingdom);

    private static bool Barred(string name) => !string.IsNullOrWhiteSpace(BarredName) && string.Equals(name, BarredName, StringComparison.Ordinal);

    private static bool NameHeld(string name, Empire except) =>
        !string.IsNullOrWhiteSpace(name) && ModClass.EMPIRE_MANAGER?.Any(other => other?.data != null && other != except &&
                                                                               !other.isRekt() && !other.IsArchived() &&
                                                                               other.CoreKingdom != null &&
                                                                               string.Equals(other.GetEmpireName(), name, StringComparison.Ordinal)) == true;

    // ③ 自家王国法理名：起家的那块(称帝法理：主法理，没有就都城所在)；它是地名、名字别国已在用的，轮到手里同系各块按重要度排的下一块
    // (用户 2026-12-19：以前直接取同系最重要的，都城洪州、起家于赣的称了会稽)。都不合用再看主法理、都城所在的王国法理(据点)，
    // 照地名起的跳过，place 带回第一个跳过的。上一朝的旧号跳过(见 StaleFor)；本可以帝国法理为号、只因它是上一朝旧号才让开的，
    // 改取手里同系各块里最重要的(用户 2026-12-24 "或者隔壁有没有更重要的")
    private static string OwnTitleName(Kingdom kingdom, Empire founding, out string place)
    {
        place = null;
        KingdomTitle origin = TitleImportanceSystem.Origin(kingdom);
        bool yielded = NameCores(kingdom).Any(core => NameFree(core, founding) && StaleFor(kingdom, CoreName(core)));
        foreach (KingdomTitle title in TitleImportanceSystem.HeldKin(kingdom).OrderByDescending(title => !yielded && title == origin))
        {
            string name = EmpireCoreManager.NormalizeCoreName(title.data.name);
            if (!string.IsNullOrWhiteSpace(name) && !PlaceTitle(title) && !FractureRegionName(name) && !NameInUse(name, founding) && !StaleFor(kingdom, name)) return name;
        }
        foreach (KingdomTitle title in new[] { kingdom.GetMainTitle(), kingdom.capital?.GetTitle() })
        {
            string name = EmpireCoreManager.NormalizeCoreName(title?.data?.name);
            if (string.IsNullOrWhiteSpace(name)) continue;
            if (StaleFor(kingdom, name)) continue;
            if (!PlaceTitle(title) && !FractureRegionName(name) && !Barred(name) && !SubTianxia.NameBarred(name, kingdom)) return name;
            if (PlaceTitle(title) || FractureRegionName(name)) place ??= name;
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
        DropNomadGrand(empire, name);
        List<(string key, string name)> pool = GrandPool(CultureService.GetRealmCulture(empire.CoreKingdom), out string owner);
        string prefix = GrandPrefixOf(owner);
        string core = GrandCore(name, prefix);
        if (core == name || !pool.Any(entry => entry.name == name)) return;
        empire.data.directPre = prefix;
        empire.SetEmpireName(core, preserveEmpireType: true);
    }

    // 旧存档：游牧汗国立国时一律加的"大"去掉(见 RealmNameRules.StrayNomadGrand)，失都、让号时记下的原前缀一并去掉
    private static void DropNomadGrand(Empire empire, string name)
    {
        EmpireData data = empire.data;
        bool nomad = empire.CoreKingdom.GetRegime()?.type == RegimeType.YouMu, grandName = data.name_source == SourceGrandName;
        if (RealmNameRules.StrayNomadGrand(nomad, data.capital_loss_previous_prefix == GrandPrefix, grandName)) data.capital_loss_previous_prefix = "";
        if (RealmNameRules.StrayNomadGrand(nomad, data.title_claim_prev_prefix == GrandPrefix, grandName)) data.title_claim_prev_prefix = "";
        if (!RealmNameRules.StrayNomadGrand(nomad, data.directPre == GrandPrefix, grandName)) return;
        data.directPre = "";
        if (name.Length > 0) empire.SetEmpireName(name, preserveEmpireType: true);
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
            City seat = core.GetSeatedCapital() ?? EmpireCoreManager.GetHomeCity(core);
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

    // ③ 起义军：打前朝旗号、为首的又以前朝宗室自居的(真宗室，或冒名还没被揭穿，见 PretenderSystem.Claims)，称帝用前朝号；
    // 本天下有人在用同号按复国规则加方位或"后"。只拿前朝当号召的，得了天下另立国号(用户 2026-12-23 "复宋不是说真的就复宋,
    // 除非他打着前朝宗室的旗号"：红巾军奉宋，朱元璋建的是明)
    private static EmpireFoundingNameChoice SelectBannerName(Empire empire, Kingdom kingdom)
    {
        var extra = kingdom.GetOrCreate();
        string banner = extra.rebel_banner_name?.Trim();
        if (string.IsNullOrWhiteSpace(banner)) return null;
        extra.rebel_banner_name = "";
        EmpireCore bannerCore = EmpireCoreManager.Get(extra.rebel_banner_core_id);
        extra.rebel_banner_core_id = -1L;
        if (!PretenderSystem.Claims(kingdom))
        {
            LogService.LogInfo($"[EmpireCraft][选定国号] 起义军 {kingdom.GetKingdomName()} 只拿{banner}当号召，不是前朝宗室，另立国号");
            return null;
        }
        if (SubTianxia.NameBarred(banner, kingdom)) return null;
        string prefix = "";
        if (NameInUse(banner, empire))
        {
            City seat = bannerCore == null ? null : bannerCore.GetSeatedCapital() ?? EmpireCoreManager.GetHomeCity(bannerCore);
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
        if (UnityEngine.Random.value < RebelBannerChance) RaiseBanner(rebels, origin, claim: true);
    }

    // 打前朝旗号。claim：为首的或自称前朝之后；异族王朝解体时自立的各国不自称，留着共立宗室(见 RighteousEmperor)
    internal static void RaiseBanner(Kingdom rebels, Empire origin, bool claim)
    {
        if (!Enabled || rebels?.data == null || !IsHuaxia(rebels) || rebels.capital == null) return;
        (string name, long coreId, SpecificClan clan) = FormerDynasty(TianxiaSystem.LeadOf(rebels.capital), origin, rebels.capital);
        if (string.IsNullOrWhiteSpace(name)) return;
        var extra = rebels.GetOrCreate();
        extra.rebel_banner_name = name;
        extra.rebel_banner_core_id = coreId;
        extra.rebel_banner_clan_id = clan?.id ?? -1L;
        // 有自己封国名的不改名
        if (!rebels.HasMainTitle()) rebels.data.name = string.Format(LM.Get("rebel_banner_army"), name).UseLocalizedNameSeparator();
        LogService.LogInfo($"[EmpireCraft][起义旗号] {rebels.capital.GetCityName()} 起事，号 {rebels.data.name}");
        // 为首的或自称前朝之后(见 PretenderSystem)
        if (claim) PretenderSystem.OnBanner(rebels, origin, clan);
    }

    // 前朝：本天下里起事那座城的人还念着的一朝(见 FormerDynasties)，名字与在位王朝不同、眼下没人在用
    private static (string name, long coreId, SpecificClan clan) FormerDynasty(EmpireCore lead, Empire reigning, City place)
    {
        if (lead == null || ModClass.EMPIRE_MANAGER == null) return ("", -1L, null);
        // 反异族王朝的，不会去复另一个异族王朝
        FormerDynasties.Former former = FormerDynasties.Heaviest(reigning, core => TianxiaSystem.Lead(core) == lead &&
                                                                 (place == null || EmpireCoreManager.GetCities(core).Contains(place)),
                                                                 nativeOnly: DynastyOrigin.Foreign(reigning));
        return former == null ? ("", -1L, null) : (former.Name, former.Core.id, former.Clan);
    }

    // 帝国内部改朝换代(权臣篡位、外戚代立、太后另立……，见 Empire.NewEmperor)：用篡位者的封国名(他持有的王国法理)，没有封国用美号；
    // 宗室复辟(篡位者的宗族建过帝国)沿用旧号，不走这里。返回 false = 不是华夏、照旧规则。
    // 中央移交给篡位者自己那一国的(霸府受禅，见 HegemonCourt.Usurp)：那一国的主法理就是他受封的国(封吴王的称吴)，排在最前——
    // 以前当成"接过来的京畿主法理"跳过，改取他受加封的别块法理(用户 2026-12-20 "本来是越封的吴王……不应该是吴朝才是最正统的吗"：
    // 吴王受越禅，取了加封的晋，晋前朝用过再冠方位，成了东晋)
    public static bool NameUsurper(Empire empire, Actor usurper)
    {
        if (!Enabled || empire?.data == null || empire.CoreKingdom == null || !IsHuaxia(empire) ||
            !UsesFoundingRules(empire.CoreKingdom)) return false;
        string before = empire.GetEmpireFullName();
        string fief = "";
        // 封国：他持有的王国法理(即位时接过来的京畿主法理、都城法理不算)
        KingdomTitle seatTitle = empire.CoreKingdom.GetMainTitle(), capitalTitle = empire.CoreKingdom.capital?.GetTitle();
        if (empire.CoreTransferredTo == empire.CoreKingdom && seatTitle?.data != null && !seatTitle.isRekt() && !PlaceTitle(seatTitle))
            fief = EmpireCoreManager.NormalizeCoreName(seatTitle.data.name);
        // 照地名起的封国不当帝国号，改用美号
        foreach (long titleId in string.IsNullOrWhiteSpace(fief) ? usurper?.GetOwnedTitle()?.ToList() ?? new List<long>() : new List<long>())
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
