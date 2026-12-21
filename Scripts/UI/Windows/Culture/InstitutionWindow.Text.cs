using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 制度窗口的文字：节点说明(悬停、详情共用)、君威明细、文明等级、立宪卡在哪一步
public partial class InstitutionWindow
{
    // 悬浮提示与右边详情卡同一份说明
    private (string title, string body) BuildNodeTooltip(InstitutionNodeView view)
    {
        bool foreign = InstitutionSystem.IsForeignNode(_culture, view.Node);

        string title = $"{InstitutionSystem.GetNodeName(view.Node, _culture)}  " +
                        $"{LM.Get("institution_advancement")} {view.Node.advancement}  ·  " +
                        $"{InstitutionTree.BranchName(view.Node.branch, _culture)}  ·  " +
                        $"{InstitutionTree.StatusName(view.Status)}";

        var lines = new List<string> { InstitutionSystem.GetNodeDescription(view.Node, _culture) };
        string techLine = TechnologySystem.DescribeInstitutionTechLine(_culture, view.Node);
        if (techLine != null) lines.Add(techLine.ColorString("#9EF2FF"));

        if (InstitutionDefinitionRegistry.TryGetNodeRegime(view.Node, out RegimeType nodeRegime))
        {
            bool isRoot = InstitutionDefinitionRegistry.GetRootNodes(view.Node.line).Contains(view.Node.id);
            string regimeName = CompositeEmpireService.GetRegimeName(nodeRegime);
            lines.Add((isRoot
                ? $"{LM.Get("institution_regime_initial")}: {regimeName}"
                : string.Format(LM.Get("institution_regime_after"), regimeName)).ColorString("#C9A7E8"));
        }

        List<string> unlockedSuccessionLaws = view.Node.effects_on_complete
            .Where(effect => effect.type == "unlock_succession_law")
            .Select(effect => Enum.TryParse(effect.value, true, out SuccessionLawType law)
                ? LM.Get($"option_succession_law{(int)law}")
                : null)
            .Where(name => !string.IsNullOrEmpty(name))
            .ToList();
        if (unlockedSuccessionLaws.Count > 0)
            lines.Add(string.Format(LM.Get("institution_unlocks_succession_law"),
                string.Join(LM.Get("list_separator"), unlockedSuccessionLaws)).ColorString("#C9A7E8"));

        // 这个节点给士兵发什么特质、特质具体加了多少属性——跟继承法解锁一样，不写在脸上
        // 玩家根本不知道研究这个到底换来了什么实际战斗力。
        List<string> grantedTraitLines = view.Node.effects_on_complete
            .Where(effect => effect.type == "grant_trait" && !string.IsNullOrWhiteSpace(effect.value))
            .Select(effect => FormatGrantedTrait(effect.value))
            .Where(text => !string.IsNullOrEmpty(text))
            .ToList();
        if (grantedTraitLines.Count > 0)
            lines.Add(string.Format(LM.Get("institution_grants_trait"),
                string.Join(LM.Get("list_separator"), grantedTraitLines)).ColorString("#D9934A"));

        // 平叛、边镇的调兵之法(见 SuppressionSystem)
        List<string> dispatch = EmpireCraft.Scripts.GeneralSystems.SuppressionSystem.Features.Where(view.Node.features.ContainsKey)
            .Select(feature => LM.Get("institution_feature_" + feature)).ToList();
        if (dispatch.Count > 0)
            lines.Add(string.Format(LM.Get("institution_unlocks_army"), string.Join(LM.Get("list_separator"), dispatch)).ColorString("#D9934A"));

        if (view.Node.politics.oppose_classes.Count > 0)
            lines.Add(string.Format(LM.Get("institution_long_term_harms"),
                string.Join(LM.Get("list_separator"), view.Node.politics.oppose_classes.Keys.Select(socialClass =>
                    LM.Get($"class_{socialClass}")))).ColorString("#D98C8C"));
        if (view.Node.politics.support_classes.Count > 0)
            lines.Add(string.Format(LM.Get("institution_long_term_benefits"),
                string.Join(LM.Get("list_separator"), view.Node.politics.support_classes.Keys.Select(socialClass =>
                    LM.Get($"class_{socialClass}")))).ColorString("#7DB86A"));

        if (foreign && view.Status != InstitutionNodeStatus.Absorbed)
        {
            lines.Add(
                $"{LM.Get("institution_absorbed_from").Replace("{0}", LM.Get(InstitutionDefinitionRegistry.GetLineNameKey(view.Node.line)))}  ·  " +
                $"{LM.Get("institution_exposure")} {view.Exposure:0}/{view.RequiredExposure:0}  ·  " +
                $"{LM.Get("institution_contact_years")} {view.ContactYears}/{view.RequiredContactYears}");
            lines.Add(LM.Get("institution_foreign_hint").ColorString("#B8C6CC"));
            double shelved = InstitutionSystem.ShelvedUntil(_culture, view.Node.id);
            if (shelved >= 0d)
                lines.Add(string.Format(LM.Get("institution_shelved_years"), Mathf.Max(1, Mathf.CeilToInt((float)(shelved - World.world.getCurWorldTime()) / 60f))).ColorString("#D9934A"));
            if (_realm != null && InstitutionSystem.AdoptionLocked(_realm.Core)) lines.Add(LM.Get("institution_adoption_locked").ColorString("#D9934A"));
            // 还没学到手的到此为止；学得到的接着看这一国的朝局
            if (_realm == null || _browsing || view.Status is InstitutionNodeStatus.ForeignLocked or InstitutionNodeStatus.ForeignContacting or InstitutionNodeStatus.ForeignShunned)
                return (title, string.Join("\n", lines));
        }

        if (view.Status is InstitutionNodeStatus.Enacted or InstitutionNodeStatus.Absorbed)
            return (title, string.Join("\n", lines));

        // 只看文化本身(浏览的文化眼下没有自主政权)：没有哪国的政治态势可算，只说缺什么、为什么锁着
        if (_realm == null)
        {
            string lacking = MissingRequirementLine(view.Node);
            if (lacking != null) lines.Add(lacking);
            else if (!string.IsNullOrEmpty(view.Reason)) lines.Add(LM.Get(view.Reason).ColorString("#B8B8B8"));
            return (title, string.Join("\n", lines));
        }

        // 制度本身是文化共有的(施行完成会同文化全体共享，见窗口顶部那句提示)，但只要还没
        // 施行完成，"支持/反对/是不是在改革中"这些数字算的都是当前查看的这一个帝国——
        // 同文化下如果还有其他帝国，它们各自的政治态势、甚至各自是否已经在推进同一个节点，
        // 都可能完全不一样，不会互相同步。这里把帝国名字钉在数字前面，切换帝国查看时
        // 才不会把"这个帝国的态势"误当成"整个文化的态势"。
        lines.Add(string.Format(LM.Get(_realm.IsEmpire ? "institution_empire_scope_note" : "institution_realm_scope_note"),
                _realm.Name).ColorString("#8D9690"));
        InstitutionReformEnvironment environment = InstitutionSystem.GetReformEnvironment(_realm, view.Node);
        lines.Add(FormatEnvironment(environment, "#B8C6CC"));
        // 王国比的是君威(见 RealmAuthority)，帝国比正统
        lines.Add($"{LM.Get("institution_support")} {view.Support.ToString("0").ColorString("#7DB86A")}%  ·  " +
                   $"{LM.Get("institution_opposition")} {view.Opposition.ToString("0").ColorString("#D98C8C")}%  ·  " +
                   $"{LM.Get("institution_minimum_years")} {environment.EffectiveMinimumYears}  ·  " +
                   $"{LM.Get(_realm.IsEmpire ? "institution_mandate_required" : "institution_authority_required")} " +
                   $"{view.Node.research.mandate_required}");

        // 支持/反对具体是哪个派系、哪个阶层——之前只报一个百分比看不出跟派系系统有什么关系，
        // 这里直接把节点配置里的 support_factions/oppose_factions(还有阶层)摊开显示。
        // FactionType 只是派系"类别"(尊王/诸侯/绥靖……)，不是玩家在这局游戏里实际见到的
        // 那个派系——同一类别在当前政体下已经有一个具体的 FixedFaction 了(比如"贵族寡头
        // 派")，能找到就显示它的真实名字，找不到(这个政体压根没配这个类别)才退回类别名。
        List<FixedFaction> playerFactions = _realm.Core?.GetRegime()?.GetPlayerFactions()
                                             ?? new List<FixedFaction>();
        // 同一类别有好几个派系(朋党)时把名字都列出来，贡献是它们的合计(见 GetFactionContribution)
        string factionLine = BuildWeightedGroupLine(view.Node.politics.support_factions,
            view.Node.politics.oppose_factions,
            faction =>
            {
                List<string> names = playerFactions.Where(f => f != null && f.Type == faction && !string.IsNullOrEmpty(f.Name))
                    .Select(f => f.Name).Distinct().ToList();
                return names.Count > 0 ? string.Join("/", names) : faction.ToString();
            },
            (faction, weight) => InstitutionSystem.GetFactionContribution(_realm, faction, weight));
        if (!string.IsNullOrEmpty(factionLine)) lines.Add(factionLine);
        Dictionary<SocialClass, float> classShares = InstitutionSystem.BuildClassShares(_realm);
        string classLine = BuildWeightedGroupLine(view.Node.politics.support_classes,
            view.Node.politics.oppose_classes, socialClass => LM.Get($"class_{socialClass}"),
            (socialClass, weight) => InstitutionSystem.GetClassContribution(_realm, socialClass, weight, classShares));
        if (!string.IsNullOrEmpty(classLine)) lines.Add(classLine);
        if (!string.IsNullOrEmpty(factionLine) || !string.IsNullOrEmpty(classLine))
            lines.Add(LM.Get("institution_contribution_hint").ColorString("#8D9690"));

        InstitutionReformState activeReform = _realm.State?.active_reform;
        if (activeReform != null && activeReform.node_id == view.Node.id)
        {
            FixedFaction sponsor = InstitutionSystem.GetReformSponsor(_realm, activeReform);
            string sponsorName = sponsor?.Name ?? LM.Get("institution_reform_origin_ruler");
            lines.Add(string.Format(LM.Get("institution_reform_sponsor"), sponsorName)
                .ColorString("#E8BC55"));
        }
        if (view.Node.politics.oppose_factions.Count > 0 || view.Node.politics.oppose_classes.Count > 0)
            lines.Add(string.Format(LM.Get("institution_rebellion_reason_preview"),
                InstitutionSystem.GetResistanceReason(view.Node)).ColorString("#D98C8C"));

        // "任一满足"的一组显示成"A或B"
        List<string> missing = foreign ? new List<string>() : InstitutionDefinitionRegistry
            .GetMissingPrerequisites(view.Node, required => InstitutionSystem.IsPrerequisiteHeld(_culture, required))
            .Select(group => string.Join(LM.Get("institution_requires_any_separator"), group.Select(required =>
                InstitutionSystem.GetNodeName(InstitutionDefinitionRegistry.Get(required), _culture))))
            .ToList();
        if (missing.Count > 0)
            lines.Add(string.Format(LM.Get("institution_missing_requires"),
                string.Join(LM.Get("list_separator"), missing)).ColorString("#D98C8C"));

        switch (view.Status)
        {
            case InstitutionNodeStatus.Forceable:
                lines.Add(LM.Get(view.Reason).ColorString("#D98C8C"));
                break;
            case InstitutionNodeStatus.Reforming:
                InstitutionReformState reform = _realm.State?.active_reform;
                if (reform != null)
                    lines.Add(
                        $"{GetStageName(reform.stage)}  {reform.progress:0.0}%  ·  {LM.Get("institution_radicalism")} {reform.radicalism:0}%"
                            .ColorString("#65D6C4"));
                break;
            default:
                if (missing.Count == 0 && !string.IsNullOrEmpty(view.Reason))
                    lines.Add(LM.Get(view.Reason).ColorString("#B8B8B8"));
                break;
        }

        return (title, string.Join("\n", lines));
    }

    // 缺哪些前置("任一满足"的一组显示成"A或B")；不缺返回空
    private string MissingRequirementLine(InstitutionNodeConfig node)
    {
        List<string> missing = InstitutionDefinitionRegistry
            .GetMissingPrerequisites(node, required => InstitutionSystem.IsPrerequisiteHeld(_culture, required))
            .Select(group => string.Join(LM.Get("institution_requires_any_separator"), group.Select(required =>
                InstitutionSystem.GetNodeName(InstitutionDefinitionRegistry.Get(required), _culture))))
            .ToList();
        return missing.Count == 0
            ? null
            : string.Format(LM.Get("institution_missing_requires"), string.Join(LM.Get("list_separator"), missing)).ColorString("#D98C8C");
    }

    // 把特质 id 换成"特质名(+伤害10 · +速度10)"这样能看懂的样子，直接读特质自己的
    // base_stats(跟 EmpireCraftActorTraitLibrary 里 lib.t.base_stats[...] 赋值的是同一份数据)，
    // 不用在这里重复抄一遍数值——数值改了这里自动跟着对。
    private static string FormatGrantedTrait(string traitId)
    {
        ActorTrait trait = AssetManager.traits?.get(traitId);
        string traitName = LM.Get(traitId);
        if (trait?.base_stats == null || !trait.base_stats.hasStats()) return traitName;
        string stats = string.Join(" · ", trait.base_stats.getList().Select(entry => $"+{StatLabel(entry.id)}{entry.value:0.#}"));
        return $"{traitName}({stats})";
    }

    private static string StatLabel(string statKey)
    {
        return statKey switch
        {
            "damage" => LM.Get("stat_damage"),
            "speed" => LM.Get("stat_speed"),
            "armor" => LM.Get("stat_armor"),
            "critical_chance" => LM.Get("stat_critical_chance"),
            "critical_damage_multiplier" => LM.Get("stat_critical_damage_multiplier"),
            _ => statKey
        };
    }

    // support/oppose_factions 和 support/oppose_classes 是同一种形状(Dictionary<T, float>)，
    // 拼成"支持: A+45.0 · B+12.0  反对: C+8.0"这一行的逻辑抽出来一份，两处共用。
    // 括号里的数不再是抽象的配置权重，而是按 CalculatePoliticalBalance 同一套公式单独算出来
    // 的"这一项实际贡献了多少分"，跟上面显示的支持度/反对度百分比是同一个刻度，直接能对上——
    // 比"权重×1.2"直观，缺点是多项加起来可能超过显示的 100% 上限(总分会被封顶，单项不会)。
    private static string BuildWeightedGroupLine<T>(Dictionary<T, float> support, Dictionary<T, float> oppose,
        Func<T, string> nameOf, Func<T, float, float> contributionOf)
    {
        string FormatGroup(Dictionary<T, float> group) => group == null || group.Count == 0
            ? ""
            : string.Join(" · ", group.Select(pair => (pair.Key, points: contributionOf(pair.Key, pair.Value))).Where(item => item.points >= 0.05f)
                .Select(item => $"{nameOf(item.Key)}{FormatContribution(item.points)}"));
        string supportText = FormatGroup(support);
        string opposeText = FormatGroup(oppose);
        if (string.IsNullOrEmpty(supportText) && string.IsNullOrEmpty(opposeText)) return "";
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(supportText))
            parts.Add($"{LM.Get("institution_support")}: {supportText}".ColorString("#7DB86A"));
        if (!string.IsNullOrEmpty(opposeText))
            parts.Add($"{LM.Get("institution_opposition")}: {opposeText}".ColorString("#D98C8C"));
        return string.Join("  ", parts);
    }

    public static string FormatContribution(float points) => (points >= 0 ? "+" : "") + points.ToString("0.0");

    // 改革环境一行：改革竞争按同文化政权(帝国 + 独立王国)数加速，这里报政权数
    private static string FormatEnvironment(InstitutionReformEnvironment environment, string calmHex)
    {
        string hex = environment.AdvancedBorderEmpires > 0 ? "#65D6C4" :
            environment.SameCultureRealms > 1 ? "#E8BC55" : calmHex;
        return string.Format(LM.Get("institution_reform_environment_realms"),
            environment.SameCultureCountries, environment.SameCultureRealms,
            environment.AdvancedBorderEmpires, environment.SpeedMultiplier,
            environment.EffectiveMinimumYears).ColorString(hex);
    }

    // 君威悬停明细：各项来源逐行列出(同正统明细的说法)
    private string BuildAuthorityTooltip()
    {
        List<(string key, int value)> items = RealmAuthority.Breakdown(_realm.Kingdom);
        var lines = items.Select(item =>
            $"{LM.Get(item.key)}  {(item.value >= 0 ? "+" : "")}{item.value}"
                .ColorString(item.value >= 0 ? "#B8C6CC" : "#D98C8C")).ToList();
        lines.Add(LM.Get("realm_authority_tip").ColorString("#8D9690"));
        return string.Join("\n", lines);
    }

    // 文明等级这一行的关键是把"综合先进度"这个数字变得有意义：标出离下一级还差多少，
    // 顺带返回一个 0~1 的进度给旁边的进度条用(已满级返回 1)。
    private (string text, float progress) BuildLevelLine(InstitutionCultureRanking ranking)
    {
        string level = $"{LM.Get("institution_civilization_level")} {ranking.LevelName.ColorString("#E8BC55")}";
        List<InstitutionCultureLevelConfig> levels = InstitutionDefinitionRegistry.Global.culture_levels
            .OrderBy(item => item.level).ToList();
        InstitutionCultureLevelConfig next = levels
            .FirstOrDefault(item => item.minimum_advancement > ranking.Advancement);
        if (next == null)
            return ($"{level}  ·  " + string.Format(LM.Get("institution_level_max"), ranking.Advancement), 1f);
        string nextName = LM.Get(next.name_key);
        if (string.IsNullOrWhiteSpace(nextName) || nextName == next.name_key)
            nextName = string.Format(LM.Get("institution_culture_level_format"), next.level);
        float progress = next.minimum_advancement > 0
            ? Mathf.Clamp01((float)ranking.Advancement / next.minimum_advancement)
            : 0f;
        return ($"{level}  ·  " + string.Format(LM.Get("institution_level_progress"),
            ranking.Advancement, next.minimum_advancement, nextName), progress);
    }

    // 立宪卡片数据块下面的几行说明(内阁、僵局、制宪进度、卡在哪一步)，先算出来好定卡片高度。
    private List<string> BuildConstitutionNotes(ConstitutionalEconomyView view, ConstitutionConfig config,
        ParliamentView parliament, out bool showStartButton)
    {
        var notes = new List<string>();
        showStartButton = false;
        CultureInstitutionState cultureConstitution = ConstitutionalEconomySystem.GetCultureConstitution(_empire);
        if (cultureConstitution?.constitutional_monarchy == true)
            notes.Add(string.Format(LM.Get("constitution_culture_pioneer_line"),
                cultureConstitution.constitutional_monarchy_pioneer_name).ColorString("#7DB86A"));
        if (!parliament.Exists && !view.constitutional)
        {
            // 还没有议会时，把"哪些派系算支持制宪"摊开：数字是按这些派系的中央占比加出来的
            List<FixedFaction> factions = _realm.Core?.GetRegime()?.GetPlayerFactions()
                ?.Where(faction => faction != null && !faction.Ban).ToList() ?? new List<FixedFaction>();
            string Names(bool pro) => string.Join(LM.Get("list_separator"), factions
                .Where(faction => ConstitutionalEconomySystem.IsConstitutionalist(faction, view.budding) == pro)
                .Select(faction => $"{faction.Name}{faction.CentralRatio:0}%"));
            string pro = Names(true), anti = Names(false);
            if (factions.Count > 0)
                notes.Add(string.Format(LM.Get("constitution_faction_stance_line"),
                    string.IsNullOrEmpty(pro) ? LM.Get("label_none") : pro,
                    string.IsNullOrEmpty(anti) ? LM.Get("label_none") : anti).ColorString("#B8C6CC"));
        }
        if (parliament.Exists)
        {
            string government = !parliament.PrimeMinisterPerson.Exists
                ? LM.Get("prime_minister_vacant")
                : string.Format(LM.Get("parliament_summary_line"), parliament.PrimeMinisterPerson.Name,
                    parliament.PrimeMinisterFaction?.Name ?? LM.Get("label_none"),
                    LM.Get($"parliament_government_{parliament.GovernmentType}"),
                    parliament.GovernmentSeats, parliament.TotalSeats);
            notes.Add(government.ColorString("#65D6C4"));
            if (view.parliamentary_support < config.support_threshold)
                notes.Add(LM.Get("constitution_deadlock").ColorString("#D98C8C"));
        }
        if (view.reforming)
        {
            int years = InstitutionSystem.GetReformEnvironment(_empire).EffectiveMinimumYears;
            notes.Add(string.Format(LM.Get("constitution_progress_line"),
                LM.Get($"constitution_stage_{view.reform_stage}"), view.reform_progress, years).ColorString("#65D6C4"));
            if (view.reform_stalled) notes.Add(LM.Get("constitution_stalled").ColorString("#D98C8C"));
        }
        else if (!view.constitutional && string.IsNullOrEmpty(view.blocker))
        {
            showStartButton = true;
        }
        else if (!view.constitutional)
        {
            string blocker = LM.Get(view.blocker);
            if (!string.IsNullOrEmpty(view.missing_institutions))
                blocker = string.Format(LM.Get("constitution_missing_nodes"), view.missing_institutions);
            else if (!string.IsNullOrEmpty(view.missing_techs))
                blocker = string.Format(LM.Get("constitution_missing_techs"), view.missing_techs);
            notes.Add(blocker.ColorString("#D98C8C"));
        }
        return notes;
    }

    private static string GetStageName(InstitutionReformStage stage)
    {
        return stage switch
        {
            InstitutionReformStage.Debate => LM.Get("institution_stage_Debate"),
            InstitutionReformStage.Legislation => LM.Get("institution_stage_Legislation"),
            InstitutionReformStage.Implementation => LM.Get("institution_stage_Implementation"),
            InstitutionReformStage.Consolidation => LM.Get("institution_stage_Consolidation"),
            _ => stage.ToString()
        };
    }
}
