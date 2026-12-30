using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 科技窗口的文字：一项科技的全文说明(悬停、详情共用)、卡在哪里
public partial class TechWindow
{
    private (string title, string body) BuildTechTooltip(TechNodeConfig tech, TechNodeStatus status)
    {
        string title = $"{TechnologySystem.GetTechName(tech.id, _culture).ColorString("#E8BC55")}  ·  " +
                       $"{TechnologySystem.GetBranchName(tech.branch)}  ·  " +
                       $"{GetStatusName(status).ColorString(GetStatusHex(status))}";
        var lines = new List<string> { TechnologySystem.GetTechDescription(tech.id, _culture) };
        float cost = TechnologySystem.GetCost(_culture, tech);
        string costLine = $"{LM.Get("tech_cost")} {cost:0}";
        float stored = TechnologySystem.GetProgress(_culture, tech.id);
        if (stored > 0f && status != TechNodeStatus.Researched) costLine += $"  ({LM.Get("tech_progress_stored")} {stored:0})";
        if (_kingdom != null && status == TechNodeStatus.Researched && !TechnologySystem.RealmHasTech(_kingdom, tech.id))
            costLine += "  " + string.Format(LM.Get("tech_realm_not_adopted"),
                (TechnologySystem.GetRealmAdoption(_kingdom, tech.id) * 100f).ToString("0")).ColorString("#D9934A");
        float size = TechnologySystem.GetSizeCostFactor(_culture) - 1f;
        if (size > 0.005f)
            costLine += "  " + string.Format(LM.Get("tech_cost_size"), (size * 100f).ToString("0")).ColorString("#D98C8C");
        int knowing = TechnologySystem.CountContactsKnowing(_culture, tech.id);
        if (knowing > 0)
            costLine += "  " + string.Format(LM.Get("tech_cost_diffusion"), knowing,
                (TechnologySystem.GetDiffusionDiscount(_culture, tech.id) * 100f).ToString("0")).ColorString("#9EF2FF");
        lines.Add(costLine);
        // 时代停留与历史关口(见 TechPaceSystem)、前置都齐却没动静的缘由
        lines.AddRange(TechPaceSystem.Reasons(_culture, tech).Select(reason => reason.ColorString("#D9934A")));
        if (TechPaceSystem.Note(_culture, tech) is string note) lines.Add(note.ColorString("#D9934A"));
        List<(LandmarkBookConfig book, float fraction)> bookBoosts = LandmarkBookSystem.BooksForTech(tech.id).ToList();
        if (bookBoosts.Count > 0 && status != TechNodeStatus.Researched)
        {
            List<string> known = TechnologySystem.GetState(_culture).known_books ?? new List<string>();
            lines.Add(LM.Get("tech_book_boosts") + string.Join("  ", bookBoosts.Select(pair =>
                Mark(known.Contains(pair.book.id)) + "《" + LandmarkBookSystem.GetTitle(pair.book.id, _culture) + "》+" +
                (pair.fraction * 100f).ToString("0") + "%")));
        }
        if (tech.boosts.Count > 0 && status != TechNodeStatus.Researched)
        {
            bool fired = TechnologySystem.GetState(_culture).boosted.Contains(tech.id);
            string boosts = string.Join(LM.Get("tech_or"), tech.boosts.Select(TechnologySystem.DescribeBoost));
            lines.Add((fired ? LM.Get("tech_boost_done") : LM.Get("tech_boost_pending")) + boosts);
        }
        var requires = TechnologySystem.Requires(tech, _culture)
            .Select(id => Mark(TechnologySystem.HasTech(_culture, id)) + TechnologySystem.GetTechName(id))
            .Concat(tech.requires_materials.Select(id =>
                Mark(TechnologySystem.HasMaterial(_culture, id)) + TechnologySystem.GetMaterialName(id)))
            .ToList();
        // 文化制度的约束：文明等级、需要推行的制度
        int needLevel = TechnologySystem.GetRequiredCultureLevel(tech.tier);
        if (TechnologySystem.Config.culture_level_max_tier.Count > 0)
            requires.Add(Mark(tech.tier <= TechnologySystem.GetMaxTierForCulture(_culture)) +
                         string.Format(LM.Get("tech_requires_culture_level"), needLevel));
        // 时代锁定(终端管理员定，见 TechnologySystem.EraLock)：锁定时代以后的才写
        if (TechnologySystem.BeyondEraLock(tech))
            requires.Add(Mark(false) + string.Format(LM.Get("tech_requires_era_lock"),
                TechnologySystem.EraNameOfTier(TechnologySystem.EraLockTier)));
        // 剧本世界的年代：只有这一档还没开放才写
        int? opens = TechnologySystem.TooEarly(tech) ? tech.open_year
            : tech.tier > TechnologySystem.CalendarMaxTier() ? TechnologySystem.CalendarOpenYear(tech.tier) : null;
        if (opens is int year)
            requires.Add(Mark(!TechnologySystem.BeyondCalendar(_culture, tech)) +
                         string.Format(LM.Get("tech_requires_calendar"), TechnologySystem.CalendarYearText(year),
                             TechnologySystem.CalendarYearText(TechnologySystem.CalendarYear())));
        requires.AddRange(tech.requires_institutions.Select(requirement =>
            Mark(TechnologySystem.IsInstitutionRequirementMet(_culture, requirement)) +
            TechnologySystem.DescribeFeature(new TechInstitutionLink
                { feature = requirement.feature, min_value = requirement.min_value }, _culture)));
        if (requires.Count > 0) lines.Add(LM.Get("tech_requires") + string.Join("  ", requires));
        // 还没满足时顺着前置往回找，列出真正卡住的地方：现在就能研究的前置科技、缺的材料(及发现条件)、文明等级与制度
        if (status == TechNodeStatus.Locked && MissingChain(tech) is string chain) lines.Add(chain);
        var unlocks = TechnologySystem.DescribeAvailableUnlocks(tech);
        // 以这项科技为专门前提的制度(同一个模板在各线的节点只列一次)
        List<string> institutions = TechnologySystem.InstitutionsRequiring(tech.id)
            .GroupBy(node => node.equivalence_key).Select(group => InstitutionSystem.GetNodeName(group.First(), _culture))
            .Distinct().ToList();
        if (institutions.Count > 0)
            unlocks.Add(string.Format(LM.Get("tech_enables_institution"), string.Join(LM.Get("list_separator"), institutions)).ColorString("#C9A7E8"));
        foreach ((TechInstitutionLink link, bool gate, float push) in TechnologySystem.GetInstitutionEffects(tech.id))
        {
            string feature = TechnologySystem.DescribeFeature(link, _culture);
            unlocks.Add(gate
                ? string.Format(LM.Get("tech_enables_institution"), feature).ColorString("#C9A7E8")
                : string.Format(LM.Get("tech_drives_institution"), feature, (push * 100f).ToString("0"))
                    .ColorString("#C9A7E8"));
        }
        if (tech.research_bonus > 0f)
            unlocks.Add(string.Format(LM.Get("tech_research_bonus"), (tech.research_bonus * 100f).ToString("0")));
        if (tech.housing_bonus > 0f)
            unlocks.Add(string.Format(LM.Get("tech_housing_bonus"), (tech.housing_bonus * 100f).ToString("0")));
        if (tech.mortality_cut > 0f)
            unlocks.Add(string.Format(LM.Get("tech_mortality_cut"), (tech.mortality_cut * 100f).ToString("0")));
        if (tech.birth_drop > 0f)
            unlocks.Add(string.Format(LM.Get("tech_birth_drop"), (tech.birth_drop * 100f).ToString("0")));
        if (tech.research_slots > 0)
            unlocks.Add(string.Format(LM.Get("tech_research_slots"), tech.research_slots));
        unlocks.AddRange(TechnologySystem.DescribeNaval(tech).Select(line => line.ColorString("#8FB8BC")));
        // 解锁内容并成一两行，详情框放得下(以前一项一行，长的科技溢出框外)
        if (unlocks.Count > 0) lines.Add(LM.Get("tech_unlocks") + string.Join(LM.Get("punct_semicolon"), unlocks));
        return (title, string.Join("\n", lines));
    }

    // 卡住这项科技的根源(只看没研究的前置链，至多列 6 项)
    private string MissingChain(TechNodeConfig tech)
    {
        var researchable = new List<string>();
        var materials = new List<string>();
        var blocked = new List<string>();
        var dated = new List<string>();
        var paced = new List<string>();
        var seen = new HashSet<string>();
        var queue = new Queue<TechNodeConfig>();
        queue.Enqueue(tech);
        while (queue.Count > 0 && seen.Count < 64)
        {
            TechNodeConfig current = queue.Dequeue();
            if (!seen.Add(current.id)) continue;
            foreach (string material in current.requires_materials)
            {
                if (TechnologySystem.HasMaterial(_culture, material) || materials.Contains(material)) continue;
                materials.Add(material);
            }
            if (current != tech && TechnologySystem.Requires(current, _culture).All(id => TechnologySystem.HasTech(_culture, id)))
            {
                if (TechnologySystem.ArePrerequisitesMet(_culture, current)) researchable.Add(TechnologySystem.GetTechName(current.id, _culture));
                else if (TechnologySystem.BeyondCalendar(_culture, current)) dated.Add(TechnologySystem.GetTechName(current.id));
                else if (TechPaceSystem.Reasons(_culture, current).FirstOrDefault() is string reason)
                    paced.Add(TechnologySystem.GetTechName(current.id, _culture) + LM.Get("punct_colon") + reason);
                else if (!TechnologySystem.AreCultureRequirementsMet(_culture, current))
                    blocked.Add(TechnologySystem.GetTechName(current.id));
            }
            foreach (string id in TechnologySystem.Requires(current, _culture))
                if (!TechnologySystem.HasTech(_culture, id) && TechnologySystem.TryGetTech(id, out TechNodeConfig next))
                    queue.Enqueue(next);
        }
        var parts = new List<string>();
        if (researchable.Count > 0)
            parts.Add(string.Format(LM.Get("tech_chain_researchable"), string.Join(LM.Get("list_separator"), researchable.Take(6))).ColorString("#9EF29E"));
        foreach (string id in materials.Take(3))
        {
            string condition = TechnologySystem.TryGetMaterial(id, out TechMaterialConfig material)
                ? TechnologySystem.DescribeMaterialCondition(material).Replace("\n", " ")
                : "";
            parts.Add(string.Format(LM.Get("tech_chain_material"), TechnologySystem.GetMaterialName(id), condition)
                .ColorString("#D9934A"));
        }
        parts.AddRange(paced.Take(3).Select(text => text.ColorString("#D9934A")));
        if (blocked.Count > 0)
            parts.Add(string.Format(LM.Get("tech_chain_blocked"), string.Join(LM.Get("list_separator"), blocked.Take(4))).ColorString("#FF8A7A"));
        if (dated.Count > 0)
            parts.Add(string.Format(LM.Get("tech_chain_calendar"), string.Join(LM.Get("list_separator"), dated.Take(4))).ColorString("#D9934A"));
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }

    private static string Mark(bool ok) => ok ? "✔".ColorString("#9EF29E") : "✘".ColorString("#FF8A7A");

    private static string GetStatusName(TechNodeStatus status) => LM.Get(status switch
    {
        TechNodeStatus.Researched => "tech_status_researched",
        TechNodeStatus.Researching => "tech_status_researching",
        TechNodeStatus.Available => "tech_status_available",
        TechNodeStatus.MaterialDiscovered => "tech_status_discovered",
        TechNodeStatus.MaterialUndiscovered => "tech_status_undiscovered",
        _ => "tech_status_locked"
    });

    private static TreeState StateOf(TechNodeStatus status) => status switch
    {
        TechNodeStatus.Researched or TechNodeStatus.MaterialDiscovered => TreeState.Owned,
        TechNodeStatus.Researching => TreeState.Doing,
        TechNodeStatus.Available => TreeState.Ready,
        _ => TreeState.Locked
    };

    private static Color32 ColorOf(TechNodeStatus status) => StateOf(status) is var state && state == TreeState.Locked ? ShellColors.Muted : ShellTree.ColorOf(state);

    private static string GetStatusHex(TechNodeStatus status) => "#" + ColorUtility.ToHtmlStringRGB(ColorOf(status));
}
