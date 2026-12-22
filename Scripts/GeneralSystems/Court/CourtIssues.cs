using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 议题：派系诉求在朝堂上就是议题。
//   · 公共议题：赋税、战和、取士这类国是，每个派系都可以上奏，也都有立场；
//   · 独特议题：派系类型自带的诉求(削藩、分封、确立国教……)，只有本派能上奏，其他派系照样表态；
//   · 直接行动：索取皇位这类挑战皇权的诉求不经朝议，照旧由派系直接发动。
// 立场 = Σ(本派对各阶层的亲和度 × 议题对该阶层的利弊) ＋ 本派清单上有此议题 ＋ 本派清单上有相反议题(减)；
// 华夏朋党另按利(阶级派系)或义(学说朋党)表态，见 CourtDoctrine。
public static class CourtIssues
{
    public static readonly TemporaryFactionType[] PublicIssues =
    {
        TemporaryFactionType.提高赋税, TemporaryFactionType.降低赋税, TemporaryFactionType.对外扩张,
        TemporaryFactionType.提供岁币, TemporaryFactionType.开科取士, TemporaryFactionType.册立储君,
        TemporaryFactionType.整顿吏治, TemporaryFactionType.赈济灾荒,
        // 战和与各为其利的议题(用户 2026-11-11 "增加更多的议题，比如开战，或者其他的符合利益的"，问答全选)
        TemporaryFactionType.兴兵讨伐, TemporaryFactionType.罢兵议和, TemporaryFactionType.整军经武, TemporaryFactionType.修筑城防,
        TemporaryFactionType.开放互市, TemporaryFactionType.通商减税, TemporaryFactionType.营建宫室, TemporaryFactionType.和亲,
        TemporaryFactionType.增设官署, TemporaryFactionType.招募新军,
        // 科举(群友 2026-11-22，见 KejuSystem)
        TemporaryFactionType.特开恩科, TemporaryFactionType.严查科场,
        // 末年诸事的对策(见 LateDynasty)：到了那一步才议得上
        TemporaryFactionType.限宗禄, TemporaryFactionType.整顿钱法, TemporaryFactionType.治河, TemporaryFactionType.裁驿裁兵,
        TemporaryFactionType.招抚流寇, TemporaryFactionType.撤矿监税使, TemporaryFactionType.海禁, TemporaryFactionType.招抚海寇
    };

    // 朋党朝廷里也是国是的议题(用户 2026-10-20 定)：谋求统一以前只有派系类型带它的几派(天子派、变法派、武官派)能上奏，
    // 朋党朝廷里这几派常被别的议题占着；世族、宗室、后党、清流本也略赞成统一，天下分裂时也该能上奏。
    // 别的朝廷不变：还是固定的两三派，游牧同化派当年特意去掉了它(见 FixedFaction.MigrateClaimCatalogV2)
    private static readonly TemporaryFactionType[] CliquePublicIssues = { TemporaryFactionType.谋求统一 };

    // 这一派能当公共议题上奏的(读档时补进各派清单，见 FixedFaction.FixMissedTemporaryFactions)
    public static IEnumerable<TemporaryFactionType> PublicIssuesFor(FixedFaction faction) =>
        // 朋党推广到各文化后(2026-12-10)，草原仍不给(游牧同化派当年特意去掉了统一)
        faction?.IsClique == true && CultureDoctrines.SetOf(CultureDoctrines.CultureOf(faction)) != "youmu"
            ? PublicIssues.Concat(CliquePublicIssues) : PublicIssues;

    private static readonly (TemporaryFactionType a, TemporaryFactionType b)[] Opposites =
    {
        (TemporaryFactionType.提高赋税, TemporaryFactionType.降低赋税),
        (TemporaryFactionType.削藩, TemporaryFactionType.分封),
        (TemporaryFactionType.削藩, TemporaryFactionType.确认诸侯特权),
        (TemporaryFactionType.夺取诸侯开战权, TemporaryFactionType.允许诸侯自由开战),
        (TemporaryFactionType.对外扩张, TemporaryFactionType.提供岁币),
        (TemporaryFactionType.对外扩张, TemporaryFactionType.割让城池),
        (TemporaryFactionType.迫使朝贡, TemporaryFactionType.提供岁币),
        (TemporaryFactionType.转军府, TemporaryFactionType.撤销军府),
        (TemporaryFactionType.开放移民, TemporaryFactionType.清除移民),
        (TemporaryFactionType.自由信仰, TemporaryFactionType.确立国教),
        (TemporaryFactionType.拓展金融霸权, TemporaryFactionType.缩减金融霸权),
        (TemporaryFactionType.恢复世袭皇权, TemporaryFactionType.颁布金玺诏书),
        (TemporaryFactionType.转世袭, TemporaryFactionType.强者继承法),
        (TemporaryFactionType.宗教同化, TemporaryFactionType.宗教融入),
        (TemporaryFactionType.文化同化, TemporaryFactionType.文化转化),
        (TemporaryFactionType.文化同化, TemporaryFactionType.制度融入),
        (TemporaryFactionType.设置行政区, TemporaryFactionType.分封),
        (TemporaryFactionType.设置行政区, TemporaryFactionType.确认诸侯特权),
        (TemporaryFactionType.转天朝制度, TemporaryFactionType.转周制),
        (TemporaryFactionType.推行三省六部, TemporaryFactionType.转周制),
        (TemporaryFactionType.建立共和, TemporaryFactionType.复辟帝制),
        (TemporaryFactionType.渴望共和, TemporaryFactionType.神授君权),
        (TemporaryFactionType.宗教同化, TemporaryFactionType.自由信仰),
        (TemporaryFactionType.加强神权, TemporaryFactionType.自由信仰),
        (TemporaryFactionType.削藩, TemporaryFactionType.允许诸侯自由开战),
        (TemporaryFactionType.颁布帝国治安令, TemporaryFactionType.确认诸侯特权),
        (TemporaryFactionType.颁布帝国治安令, TemporaryFactionType.允许诸侯自由开战),
        (TemporaryFactionType.争夺主教叙任权, TemporaryFactionType.划地给教廷),
        (TemporaryFactionType.输出革命, TemporaryFactionType.禁党),
        (TemporaryFactionType.开放党禁, TemporaryFactionType.禁党),
        (TemporaryFactionType.土地改革, TemporaryFactionType.分封),
        (TemporaryFactionType.劫掠, TemporaryFactionType.制度融入),
        (TemporaryFactionType.提高赋税, TemporaryFactionType.赈济灾荒),
        (TemporaryFactionType.诛宦官, TemporaryFactionType.宦官掌兵),
        (TemporaryFactionType.党锢, TemporaryFactionType.大赦天下),
        (TemporaryFactionType.封禅, TemporaryFactionType.裁省用度),
        (TemporaryFactionType.供养宗室, TemporaryFactionType.裁省用度),
        (TemporaryFactionType.供养宗室, TemporaryFactionType.限宗禄),
        (TemporaryFactionType.整军经武, TemporaryFactionType.裁驿裁兵),
        (TemporaryFactionType.招募新军, TemporaryFactionType.裁驿裁兵),
        // 主剿与主抚
        (TemporaryFactionType.整军经武, TemporaryFactionType.招抚流寇),
        (TemporaryFactionType.整军经武, TemporaryFactionType.招抚海寇),
        // 派与撤矿监税使；海禁与开海
        (TemporaryFactionType.派矿监税使, TemporaryFactionType.撤矿监税使),
        (TemporaryFactionType.开放互市, TemporaryFactionType.海禁),
        (TemporaryFactionType.通商减税, TemporaryFactionType.海禁),
        (TemporaryFactionType.兴兵讨伐, TemporaryFactionType.罢兵议和),
        (TemporaryFactionType.兴兵讨伐, TemporaryFactionType.和亲),
        (TemporaryFactionType.对外扩张, TemporaryFactionType.罢兵议和),
        (TemporaryFactionType.整军经武, TemporaryFactionType.裁省用度),
        (TemporaryFactionType.招募新军, TemporaryFactionType.裁省用度),
        (TemporaryFactionType.招募新军, TemporaryFactionType.罢兵议和),
        (TemporaryFactionType.营建宫室, TemporaryFactionType.裁省用度),
        (TemporaryFactionType.增设官署, TemporaryFactionType.裁省用度),
        (TemporaryFactionType.通商减税, TemporaryFactionType.重农抑商),
        // 现代议题(2026-11-24)
        (TemporaryFactionType.承认工会, TemporaryFactionType.取缔工会),
        (TemporaryFactionType.劳动立法, TemporaryFactionType.取缔工会),
        (TemporaryFactionType.国有化, TemporaryFactionType.私有化),
        (TemporaryFactionType.关税壁垒, TemporaryFactionType.自由贸易),
        (TemporaryFactionType.关税壁垒, TemporaryFactionType.开放互市),
        (TemporaryFactionType.提高福利, TemporaryFactionType.削减福利),
        (TemporaryFactionType.反托拉斯, TemporaryFactionType.拓展金融霸权)
    };

    public const float SupportThreshold = 5f;

    public static bool IsPublic(TemporaryFactionType issue) => Array.IndexOf(PublicIssues, issue) >= 0;

    public static bool IsPublic(FixedFaction faction, TemporaryFactionType issue) =>
        IsPublic(issue) || faction?.IsClique == true && Array.IndexOf(CliquePublicIssues, issue) >= 0;

    // 挑战皇权的诉求不经朝议
    public static bool IsDirectAction(TemporaryFactionType issue) => issue == TemporaryFactionType.索取皇位;

    public static IEnumerable<TemporaryFactionType> OppositesOf(TemporaryFactionType issue)
    {
        foreach ((TemporaryFactionType a, TemporaryFactionType b) in Opposites)
        {
            if (a == issue) yield return b;
            else if (b == issue) yield return a;
        }
    }

    // 本派系类型自带的诉求(配置清单)，不含公共议题与直接行动
    public static List<TemporaryFactionType> UniqueIssues(FixedFaction faction) =>
        (faction?.TemporaryFactionTypes ?? new List<TemporaryFactionType>())
        .Where(issue => !IsPublic(faction, issue) && !IsDirectAction(issue)).Distinct().ToList();

    private static bool Holds(FixedFaction faction, TemporaryFactionType issue) =>
        faction?.TemporaryFactionTypesRecord?.Contains(issue) == true ||
        faction?.TemporaryFactionTypes?.Contains(issue) == true;

    // 立场分(约 -30 ~ 30)：正为支持，负为反对
    public static float Stance(FixedFaction faction, TemporaryFactionType issue)
    {
        if (faction == null) return 0f;
        FactionClassSystem.EnsureProfile(faction);
        float score = 0f;
        foreach (KeyValuePair<SocialClass, float> pair in faction.ClassAffinities)
            score += pair.Value / 100f * FactionClassSystem.GetClaimClassEffect(issue, pair.Key);
        // 朋党：阶级派系按利、学说朋党按义(见 CourtDoctrine)，各阶层亲疏退居其次
        int? weigh = CourtDoctrine.Weigh(faction, issue);
        if (weigh != null) score = score * 0.5f + weigh.Value * 1.5f;
        if (Holds(faction, issue) && (!IsPublic(faction, issue) || faction.TemporaryFactionTypes?.Contains(issue) == true))
            score += 12f;
        if (OppositesOf(issue).Any(opposite => faction.TemporaryFactionTypes?.Contains(opposite) == true))
            score -= 12f;
        // 战和倾向：主战的赞成兵事、主和的赞成和事(见 FactionStanceSystem)
        score += FactionStanceSystem.StanceTerm(faction, issue);
        return Math.Max(-30f, Math.Min(30f, score));
    }

    // 立场的来由(诉求天平页逐项列出；用户 2026-11-11 "得写清楚为什么要这个议题谁同意谁不同意，是如何让他们同意的")：
    // 各阶层的利弊(本派对该阶层的亲疏 × 议题对该阶层的利弊；朋党按学说/利害表态时这部分折半)、学说/利害、本派诉求、
    // 与本派诉求相悖、针对的目标。各项加起来(夹在 ±30)就是 Stance；key 是语言键，arg 填进去
    public static List<(string key, string arg, float value)> Explain(FixedFaction faction, TemporaryFaction claim)
    {
        var parts = new List<(string key, string arg, float value)>();
        if (faction == null || claim == null) return parts;
        TemporaryFactionType issue = claim.type;
        FactionClassSystem.EnsureProfile(faction);
        int? weigh = CourtDoctrine.Weigh(faction, issue);
        float classScale = weigh != null ? 0.5f : 1f;
        foreach (KeyValuePair<SocialClass, float> pair in faction.ClassAffinities)
        {
            float value = pair.Value / 100f * FactionClassSystem.GetClaimClassEffect(issue, pair.Key) * classScale;
            if (Math.Abs(value) >= 0.5f)
                parts.Add((value > 0f ? "stance_part_class_gain" : "stance_part_class_loss", pair.Key.ToTranslate(), value));
        }
        if (weigh != null && weigh.Value != 0) parts.Add(("stance_part_doctrine", "", weigh.Value * 1.5f));
        if (Holds(faction, issue) && (!IsPublic(faction, issue) || faction.TemporaryFactionTypes?.Contains(issue) == true))
            parts.Add(("stance_part_own", "", 12f));
        foreach (TemporaryFactionType opposite in OppositesOf(issue).Where(opposite => faction.TemporaryFactionTypes?.Contains(opposite) == true).Take(1))
            parts.Add(("stance_part_opposite", EmpireCraft.Scripts.HelperFunc.TranslateHelper.GetTemporaryFactionClaimText(opposite), -12f));
        float lean = FactionStanceSystem.StanceTerm(faction, issue);
        if (Math.Abs(lean) >= 0.5f) parts.Add((lean > 0f ? "stance_part_lean_for" : "stance_part_lean_against", "", lean));
        float target = claim.TargetStance(faction);
        if (Math.Abs(target) >= 0.5f) parts.Add(("stance_part_target", "", target));
        return parts.OrderByDescending(part => Math.Abs(part.value)).ToList();
    }

    public static int StanceLevel(float score) =>
        score >= SupportThreshold ? 1 : score <= -SupportThreshold ? -1 : 0;

    public static int StanceLevel(FixedFaction faction, TemporaryFactionType issue) =>
        StanceLevel(Stance(faction, issue));

    // 带目标的立场：议题立场 ＋ 诉求针对的具体目标引起的立场(如册立储君立的是哪一派的皇子)
    public static float Stance(FixedFaction faction, TemporaryFaction claim) =>
        claim == null ? 0f : Math.Max(-30f, Math.Min(30f, Stance(faction, claim.type) + claim.TargetStance(faction)));

    public static int StanceLevel(FixedFaction faction, TemporaryFaction claim) =>
        StanceLevel(Stance(faction, claim));
}
