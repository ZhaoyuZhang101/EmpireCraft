using System.Collections.Generic;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 朝堂按文化线分说法与规则(用户 2026-12-11 "为什么大多数国家的朝堂都是和华夏一样的""比如印度""连说明和一些机制都和华夏一样"，
// 问答定"说法加规则")。谱系同学说(CultureDoctrines.SetOf)，近代政体(共和、近代政体，见 ModernWording)另算一套：
//   · 说法：文字键按 <键>_<文化> → <键>_<谱系> → <键>_other(非华夏通用) → <键>(华夏原文) 依次找，近代是 <键>_modern → _other → 原键；
//   · 规则(数值是我定的，用户没逐条定)：
//     华夏  每季朝会；准、驳、留中、交部议(半年)；压：申饬、罢官、抄家、赐死
//     罗马  御前会议；交议半年；贵族有封地、不经审判不能杀：抄家换成褫夺封地(只收五成，别派更怕开先例)，赐死换成放逐
//     阿拉伯 迪万；交法官议四个月；抄没(穆萨达拉)是常事：收九成、别派不当回事、半年就能再抄
//     印度  王廷议事；交婆罗门议半年；收回采邑(六成)；不杀，放逐
//     游牧  忽里勒台一年一回；没有部院可交议；拂逆多数要多付一半的怨望；夺其部众(资本掉得多)
//     日本  评定；交奉行议半年；减封(五成)；命其切腹(体面，一派怨望 +20、别派只 +2)
//     阿兹特克(班图、祖鲁同) 议事会；交祭司占卜三个月；其余照华夏
//     林地部族 议事篝火半年一回；没有交议；首领不能抄家杀人：压只有申饬、罢免、逐出部落
//     澳宋  执委会；交部门研究三个月；按章办事：压只有通报批评、撤职、开除
//     近代  内阁会议；交委员会研究；没收财产；清洗
// 清议一块(用户 2026-12-12 "清议那块也按文化换说法"，问答定"开放各文化，只开对得上的")：公论各文化都有，叫法各异；
//   丁忧只华夏、日本(服丧)；力谏伏阙、编年史、密报除游牧和部族外都有；异端案(文字狱)不给印度；致仕各文化都有。
// 游牧入主而朝廷用汉制的(兼用、从俗，见 CompositeEmpireService)朝堂照华夏。
public sealed class CourtCustom
{
    public int SessionMonths = 3;
    // 交议几个月后再上；0 = 没有交议这一项
    public int ReferMonths = 6;
    public string[] Press = { "rebuke", "dismiss", "seize", "death" };
    public float SeizeShare = 0.8f, SeizeCapital = 15f, SeizeOthers = 2f;
    public int SeizeMonths = 12;
    public float DeathGrievance = 30f, DeathOthers = 5f;
    // 拂逆殿上多数(驳了多数赞成的、准了多数反对的)时怨望的倍数
    public float Overrule = 1f;
    // 清议里开哪几项：mourning 丁忧、remon 死谏伏阙、diary 起居注、wenziyu 文字狱、elders 致仕起复、mizhe 密折；空 = 没有清议
    public string[] Qingyi = CourtCustoms.QingyiAll;
}

public static class CourtCustoms
{
    public const string Modern = "modern";

    public static readonly string[] QingyiAll = { "mourning", "remon", "diary", "wenziyu", "elders", "mizhe" };
    private static readonly string[] QingyiCourtly = { "remon", "diary", "wenziyu", "elders", "mizhe" };
    private static readonly string[] QingyiElders = { "elders" };

    private static readonly CourtCustom Default = new();

    private static readonly Dictionary<string, CourtCustom> Table = new()
    {
        ["roma"] = new() { Press = new[] { "rebuke", "dismiss", "seize", "exile" }, SeizeShare = 0.5f, SeizeOthers = 4f, Qingyi = QingyiCourtly },
        ["arabic"] = new() { ReferMonths = 4, SeizeShare = 0.9f, SeizeOthers = 0f, SeizeMonths = 6, Qingyi = QingyiCourtly },
        ["india"] = new() { Press = new[] { "rebuke", "dismiss", "seize", "exile" }, SeizeShare = 0.6f, Qingyi = new[] { "remon", "diary", "elders", "mizhe" } },
        ["youmu"] = new() { SessionMonths = 12, ReferMonths = 0, SeizeCapital = 25f, Overrule = 1.5f, Qingyi = QingyiElders },
        ["japan"] = new() { SeizeShare = 0.5f, DeathGrievance = 20f, DeathOthers = 2f },
        ["aztec"] = new() { ReferMonths = 3, Qingyi = QingyiElders },
        ["ojibwe"] = new() { SessionMonths = 6, ReferMonths = 0, Press = new[] { "rebuke", "dismiss", "exile" }, Qingyi = QingyiElders },
        ["aosong"] = new() { ReferMonths = 3, Press = new[] { "rebuke", "dismiss", "exile" }, Qingyi = QingyiElders },
        [Modern] = new() { ReferMonths = 4, Qingyi = new string[0] }
    };

    // 朝堂按哪一套：近代政体单算，其余按学说谱系
    public static string Flavor(Empire empire)
    {
        if (empire?.data == null) return CultureDoctrines.Huaxia;
        if (ModernWording.Applies(empire)) return Modern;
        if (HanCourt(empire)) return CultureDoctrines.Huaxia;
        return CultureDoctrines.SetOf(CultureDoctrines.CultureOf(empire));
    }

    // 游牧入主而朝廷用汉制的(兼用、从俗)
    public static bool HanCourt(Empire empire) =>
        CompositeEmpireService.IsComposite(empire) && CompositeEmpireService.GetRoute(empire) != CompositeEmpireService.RouteDual &&
        InstitutionSystem.GetCultureLine(CompositeEmpireService.GetCourtCulture(empire) ?? "") == "Huaxia";

    public static CourtCustom Of(Empire empire) => Table.TryGetValue(Flavor(empire), out CourtCustom custom) ? custom : Default;

    public static bool HasRefer(Empire empire) => Of(empire).ReferMonths > 0;

    public static string Key(string baseKey, Empire empire)
    {
        if (string.IsNullOrEmpty(baseKey) || empire?.data == null) return baseKey;
        string flavor = Flavor(empire);
        if (flavor == CultureDoctrines.Huaxia && HanCourt(empire)) return baseKey;
        if (flavor != Modern) return CultureDoctrines.Key(baseKey, CultureDoctrines.CultureOf(empire));
        if (LM.Has(baseKey + "_" + Modern)) return baseKey + "_" + Modern;
        return LM.Has(baseKey + "_other") ? baseKey + "_other" : baseKey;
    }

    public static string Text(string baseKey, Empire empire) =>
        KingWording.Of(empire, LM.Get(Key(baseKey, empire))); // 藩国的朝堂称王(见 KingWording)

    // 只有本文化另有说法时才给(手机页面自带华夏原文，只把要换的发过去)
    public static string Variant(string baseKey, Empire empire)
    {
        string key = Key(baseKey, empire);
        return key != baseKey && LM.Has(key) ? LM.Get(key) : null;
    }
}
