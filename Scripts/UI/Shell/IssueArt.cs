using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;

namespace EmpireCraft.Scripts.UI.Shell;

// 诉求、阶层在新界面里用哪个外壳图标；没单列的诉求按主战/主和归到剑与使节，其余是一道诏书
public static class IssueArt
{
    public static string Icon(TemporaryFactionType type) => type switch
    {
        TemporaryFactionType.转军府 or TemporaryFactionType.撤销军府 or TemporaryFactionType.宦官掌兵 => "banners",
        TemporaryFactionType.整军经武 or TemporaryFactionType.招募新军 => "helmet",
        TemporaryFactionType.扩张地盘 or TemporaryFactionType.收回地盘 or TemporaryFactionType.设置行政区 => "title",
        TemporaryFactionType.对外扩张 or TemporaryFactionType.兴兵讨伐 or TemporaryFactionType.谋求统一 or TemporaryFactionType.游牧扩张
            or TemporaryFactionType.劫掠 or TemporaryFactionType.恢复圣地 => "swords",
        TemporaryFactionType.提供岁币 => "ingots",
        TemporaryFactionType.割让城池 or TemporaryFactionType.罢兵议和 => "whiteflag",
        TemporaryFactionType.和亲 => "houses",
        TemporaryFactionType.迫使朝贡 => "envoy",
        TemporaryFactionType.索取皇位 or TemporaryFactionType.恢复世袭皇权 or TemporaryFactionType.复辟帝制 or TemporaryFactionType.神授君权
            or TemporaryFactionType.逼冕 or TemporaryFactionType.颁布金玺诏书 => "crown",
        TemporaryFactionType.册立储君 or TemporaryFactionType.太后临朝 or TemporaryFactionType.封赏后族 => "phoenix",
        TemporaryFactionType.开科取士 or TemporaryFactionType.特开恩科 or TemporaryFactionType.严查科场 => "brush",
        TemporaryFactionType.普及教育 or TemporaryFactionType.独尊官学 or TemporaryFactionType.修氏族志 => "open_book",
        TemporaryFactionType.削藩 or TemporaryFactionType.颁布帝国治安令 or TemporaryFactionType.夺取诸侯开战权 or TemporaryFactionType.地方官叛乱 => "broken_chain",
        TemporaryFactionType.分封 or TemporaryFactionType.转世袭 or TemporaryFactionType.确认诸侯特权 or TemporaryFactionType.允许诸侯自由开战
            or TemporaryFactionType.供养宗室 or TemporaryFactionType.限宗禄 => "gentry",
        TemporaryFactionType.降低赋税 or TemporaryFactionType.提高赋税 or TemporaryFactionType.裁省用度 or TemporaryFactionType.国有化
            or TemporaryFactionType.私有化 or TemporaryFactionType.拓展金融霸权 or TemporaryFactionType.缩减金融霸权 => "cash_coins",
        TemporaryFactionType.提高福利 or TemporaryFactionType.削减福利 or TemporaryFactionType.赈济灾荒 or TemporaryFactionType.救市纾困 => "wheat",
        TemporaryFactionType.土地改革 or TemporaryFactionType.屯田实边 or TemporaryFactionType.重农抑商 or TemporaryFactionType.抑豪强 => "farmland",
        TemporaryFactionType.兴修水利 or TemporaryFactionType.治河 => "water_wheel",
        TemporaryFactionType.整顿钱法 => "ingots",
        TemporaryFactionType.裁驿裁兵 => "road_connect",
        TemporaryFactionType.招抚流寇 => "whiteflag",
        TemporaryFactionType.招抚海寇 => "whiteflag",
        TemporaryFactionType.派矿监税使 or TemporaryFactionType.撤矿监税使 => "ingots",
        TemporaryFactionType.海禁 => "wall",
        TemporaryFactionType.盐铁专营 => "salt_pile",
        TemporaryFactionType.开放互市 or TemporaryFactionType.通商减税 or TemporaryFactionType.自由贸易 or TemporaryFactionType.关税壁垒 => "market",
        TemporaryFactionType.劳动立法 or TemporaryFactionType.承认工会 or TemporaryFactionType.取缔工会 or TemporaryFactionType.反托拉斯 => "factory",
        TemporaryFactionType.加强神权 or TemporaryFactionType.自由信仰 or TemporaryFactionType.确立国教 or TemporaryFactionType.宗教同化
            or TemporaryFactionType.宗教融入 or TemporaryFactionType.划地给教廷 or TemporaryFactionType.争夺主教叙任权 => "temple",
        TemporaryFactionType.封禅 or TemporaryFactionType.转周制 => "ding",
        TemporaryFactionType.营建宫室 => "palace",
        TemporaryFactionType.修筑城防 => "wall",
        TemporaryFactionType.推行三省六部 or TemporaryFactionType.设立内阁 or TemporaryFactionType.增设官署 or TemporaryFactionType.转天朝制度 => "governance",
        TemporaryFactionType.整顿吏治 or TemporaryFactionType.国_打击贪腐 or TemporaryFactionType.重定律令 => "sentencing",
        TemporaryFactionType.大赦天下 => "keys",
        TemporaryFactionType.诛宦官 or TemporaryFactionType.党锢 or TemporaryFactionType.禁党 or TemporaryFactionType.清除移民 => "axe",
        TemporaryFactionType.建立共和 or TemporaryFactionType.渴望共和 or TemporaryFactionType.推行普选 or TemporaryFactionType.开放党禁 => "diet",
        TemporaryFactionType.输出革命 or TemporaryFactionType.扶持革命党 => "flag",
        TemporaryFactionType.文化转化 or TemporaryFactionType.文化同化 or TemporaryFactionType.制度融入 or TemporaryFactionType.开放移民
            or TemporaryFactionType.国语骑射 or TemporaryFactionType.游牧化 => "people",
        TemporaryFactionType.强者继承法 => "sword",
        _ => FactionStanceSystem.Kind(type) switch { 1 => "swords", -1 => "envoy", _ => "edict" }
    };

    public static string Icon(SocialClass social) => social switch
    {
        SocialClass.Labour => "factory",
        SocialClass.Peasant => "farmland",
        SocialClass.Merchant => "market",
        SocialClass.Army => "helmet",
        SocialClass.Officer => "hu",
        SocialClass.Noble => "crown",
        SocialClass.Landlord => "houses",
        SocialClass.Citizen => "city",
        SocialClass.Slave => "chain",
        SocialClass.SlaveOwner => "staff",
        SocialClass.Guoren => "shield",
        SocialClass.Yeren => "peaks",
        SocialClass.Banner => "banners",
        SocialClass.Capitalist => "money_bag",
        SocialClass.Intellectual => "open_book",
        _ => "people"
    };
}
