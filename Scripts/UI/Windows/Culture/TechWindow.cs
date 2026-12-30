using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 文明科技窗口(按文化，参考稿 Tasks/ui-mockups/full/a10.png)：
//   科技树 → 各分支一条横道、按时代分列，底下是正在研究的几项；右边是点中的那项
//   材料   → 已发现/未发现的材料，以及怎样发现
//   传播   → 本国采纳到哪、印刷通信、接触到的文化；科技点从哪来；别的模组接上没有
// 文字在 TechWindow.Text.cs
public partial class TechWindow : ShellWindow<TechWindow>, IShellRealm
{
    private const string Tree = "tree", Materials = "materials", Spread = "spread";
    private const string MaterialPrefix = "material:";
    private const float Top = 38f, Side = 264f;

    private static string _pendingCulture = "";
    // 从某个国家打开时显示这个国家(在帝国里就是帝国)的科技采纳情况
    private static Kingdom _pendingKingdom;

    private Kingdom _kingdom;
    private string _page = Tree, _culture = "", _selectedId = "", _material = "";
    private Pane _board, _detail;
    // 「重置科技」的二次确认：第一下记下文化与时刻
    private const float ResetConfirmSeconds = 5f;
    private static string _resetArmedCulture;
    private static float _resetArmedAt = -100f;

    public Kingdom ShellRealm => _kingdom?.data != null && !_kingdom.isRekt() ? _kingdom : null;

    public static void Open(string culture)
    {
        if (!CultureService.IsValidCulture(culture)) return;
        _pendingCulture = culture;
        _pendingKingdom = null;
        ScrollWindow.showWindow(nameof(TechWindow));
    }

    // 帝国：按帝国核心打开，采纳进度按整个帝国算(见 TechnologySystem.GetRealmState)
    public static void Open(Layer.Empire empire)
    {
        if (empire?.CoreKingdom == null || empire.isRekt()) return;
        Open(empire.CoreKingdom);
    }

    public static void Open(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.isRekt()) return;
        string culture = CultureService.GetRealmCulture(kingdom);
        if (!CultureService.IsValidCulture(culture)) return;
        _pendingCulture = culture;
        _pendingKingdom = kingdom;
        ScrollWindow.showWindow(nameof(TechWindow));
    }

    protected override void OnOpen()
    {
        if (!string.Equals(_culture, _pendingCulture, StringComparison.Ordinal)) _selectedId = _material = "";
        _culture = _pendingCulture;
        _kingdom = _pendingKingdom != null && !_pendingKingdom.isRekt() && CultureService.GetRealmCulture(_pendingKingdom) == _culture ? _pendingKingdom : null;
        _page = Tree;
    }

    protected override void DrawRail()
    {
        Kingdom realm = ShellRealm;
        if (realm != null) RealmNav.Draw(Shell, realm, RealmNav.Technology);
        else CultureNav.Draw(Shell, _culture, CultureNav.Tech);
    }

    private void Go(string page)
    {
        _page = page;
        Refresh();
    }

    protected override void DrawPage(Pane page)
    {
        TechnologySystem.EnsureLoaded();
        _board = page;
        _detail = null;
        if (!CultureService.IsValidCulture(_culture))
        {
            page.Empty("compass", LM.Get("label_none"));
            return;
        }
        CultureTechState state = TechnologySystem.GetState(_culture);
        page.Chips(0f, 0f, (LM.Get("tech_tab_tree"), _page == Tree, () => Go(Tree)), (LM.Get("tech_materials_title"), _page == Materials, () => Go(Materials)),
            (LM.Get("tech_tab_spread"), _page == Spread, () => Go(Spread)));
        DrawFacts(page, state);
        switch (_page)
        {
            case Materials: DrawMaterials(page, state); break;
            case Spread: DrawSpread(page, state); break;
            default: DrawTree(page, state); break;
        }
    }

    // 页首右边：文化、时代(悬停写下一时代差什么)、年产科技点、已研究几项
    private void DrawFacts(Pane page, CultureTechState state)
    {
        float right = page.W;
        void Fact(Sprite icon, string text, Color32 color, string title, string tip, UnityAction open = null)
        {
            float wide = Pane.TextWidth(text) + 33f;
            right -= wide;
            page.IconText(icon, text, right, 1f, color);
            page.Hit(right, 0f, wide, 30f, open, title, tip);
            right -= 12f;
        }
        TechEraConfig next = TechnologySystem.GetNextEra(_culture, out int have, out int need, out bool node);
        string era = TechnologySystem.GetEraName(_culture), ahead = next == null ? null : string.Format(LM.Get("tech_next_era"), LM.Get(next.key),
            string.Join(LM.Get("tech_next_era_or"), next.node.Select(TechnologySystem.GetTechName)), LM.Get(node ? "tech_next_era_done" : "tech_next_era_todo"), have, need);
        // 点开调时代锁定；锁着的换成锁的图标
        string held = TechnologySystem.EraLocked ? string.Format(LM.Get("tech_requires_era_lock"), TechnologySystem.EraNameOfTier(TechnologySystem.EraLockTier)) : LM.Get("era_lock_open");
        Fact(ShellArt.Icon(TechnologySystem.EraLocked ? "lock" : "calendar"), era, ShellColors.Orange, era, ahead == null ? held : ahead + "\n" + held, LawsWindow.OpenEraLock);
        float output = TechnologySystem.GetEraOutputMultiplier(_culture);
        Fact(ShellArt.Icon("bulb"), $"+{state.last_yearly_points:0.#}", TechnologySystem.IsStagnant(_culture) ? ShellColors.Red : ShellColors.Cyan, LM.Get("tech_stat_points"),
            string.Format(LM.Get("tech_points_per_year"), state.last_yearly_points.ToString("0.#"), (TechnologySystem.GetResearchBonus(_culture) * 100f).ToString("0")) +
            (output > 1.001f ? "\n" + string.Format(LM.Get("tech_era_output"), output.ToString("0.##")) : "") +
            (TechnologySystem.IsStagnant(_culture) ? "\n" + LM.Get("tech_stagnant").ColorString("#E05A4F") : ""));
        int techs = TechnologySystem.Techs.Count(), materials = TechnologySystem.Materials.Count();
        Fact(ShellArt.Icon("compass"), $"{state.researched_techs.Count}/{techs}", ShellColors.Text, LM.Get("tech_status_researched"),
            string.Format(LM.Get("tech_overview_counts"), state.researched_techs.Count, techs, state.discovered_materials.Count, materials));
        Fact(CultureIcons.Get(_culture), _culture.GetCultureTranslate(), ShellColors.Gold, _culture.GetCultureTranslate(), null);
    }

    // ───────── 科技树 ─────────
    private void DrawTree(Pane page, CultureTechState state)
    {
        const float legend = 30f, bottom = 168f, gap = 8f;
        float width = page.W - Side - gap, tall = page.H - Top - legend - bottom - gap;
        List<TechNodeConfig> active = TechnologySystem.GetResearchTargets(_culture);
        if (string.IsNullOrEmpty(_selectedId))
            _selectedId = active.FirstOrDefault()?.id ?? TechnologySystem.Techs.FirstOrDefault(tech => TechnologySystem.GetTechStatus(_culture, tech) == TechNodeStatus.Available)?.id ?? "";

        ShellTree.Legend(page, width, Top, (TreeState.Owned, LM.Get("tech_status_researched")), (TreeState.Doing, LM.Get("tech_status_researching")),
            (TreeState.Ready, LM.Get("tech_status_available")), (TreeState.Locked, LM.Get("tech_status_locked")));
        ShellTree tree = null;
        tree = ShellTree.Draw(page, 0f, Top + legend, width, tall, Lanes(), Tiers(), CurrentTier(), Nodes(state), _selectedId, id =>
        {
            _selectedId = id;
            DrawDetail();
        }, "tech:" + _culture);
        string home = LM.Get("institution_graph_reset");
        page.Button(home, 0f, Top, Pane.TextWidth(home, 14f) + 22f, 26f, () => tree?.Home(), true, true, null, null, 14f);

        DrawResearch(page.Card(0f, Top + legend + tall + gap, width, bottom, LM.Get("tech_card_research"), "bulb",
            $"{active.Count}/{TechnologySystem.GetResearchSlots(_culture)}"), state, active);
        DrawDetail();
    }

    // 材料一条道在最上，其余照科技分支的次序
    private static List<ShellTree.Lane> Lanes()
    {
        var branches = new List<string> { TechnologySystem.MaterialBranch };
        branches.AddRange(TechnologySystem.Config.branches.Where(branch => branch != TechnologySystem.MaterialBranch));
        return branches.Select(branch => new ShellTree.Lane
        {
            Id = branch, Name = branch == TechnologySystem.MaterialBranch ? LM.Get("tech_material_label") : TechnologySystem.GetBranchName(branch),
            Icon = NodeIcons.Branch(branch), Color = NodeIcons.BranchColor(branch)
        }).ToList();
    }

    // 列名：每个时代写在它头一级上，后头几级不重复写
    private static Dictionary<int, string> Tiers()
    {
        var names = new Dictionary<int, string>();
        string last = null;
        foreach (int tier in TechnologySystem.Techs.Select(tech => tech.tier).Concat(TechnologySystem.Materials.Select(material => material.tier)).Distinct().OrderBy(tier => tier))
        {
            string name = TechnologySystem.EraNameOfTier(tier);
            names[tier] = name == last ? "" : name;
            last = name;
        }
        return names;
    }

    // 虚线框住正在研究(没有就时代所在)的那一级
    private int CurrentTier() => TechnologySystem.GetResearchTargets(_culture).Select(tech => (int?)tech.tier).Min() ?? TechnologySystem.GetEraTier(_culture);

    private List<ShellTree.Node> Nodes(CultureTechState state)
    {
        var nodes = new List<ShellTree.Node>();
        foreach (TechMaterialConfig material in TechnologySystem.Materials)
        {
            TechNodeStatus status = TechnologySystem.GetMaterialStatus(_culture, material);
            string name = TechnologySystem.GetMaterialName(material.id);
            nodes.Add(new ShellTree.Node
            {
                Id = MaterialPrefix + material.id, Lane = TechnologySystem.MaterialBranch, Tier = material.tier, Name = name, Icon = MaterialIcon(material), State = StateOf(status),
                Title = name, Tip = GetStatusName(status).ColorString(GetStatusHex(status)) + "\n" + TechnologySystem.DescribeMaterialCondition(material) + "\n" + LM.Get($"tech_mat_{material.id}_desc"),
                Requires = material.requires_techs.ToList()
            });
        }
        foreach (TechNodeConfig tech in TechnologySystem.Techs)
        {
            TechNodeStatus status = TechnologySystem.GetTechStatus(_culture, tech);
            bool done = status == TechNodeStatus.Researched;
            // 研究中的，以及靠加速事件预存了进度的，都画进度条
            float stored = TechnologySystem.GetProgress(_culture, tech.id);
            (string title, string body) = BuildTechTooltip(tech, status);
            nodes.Add(new ShellTree.Node
            {
                Id = tech.id, Lane = tech.branch, Tier = tech.tier, Name = TechnologySystem.GetTechName(tech.id, _culture), Icon = NodeIcons.Tech(tech.id, tech.branch), State = StateOf(status),
                Progress = !done && (status == TechNodeStatus.Researching || stored > 0f) ? stored / Math.Max(1f, TechnologySystem.GetCost(_culture, tech)) : -1f,
                Mark = state.player_targets.Contains(tech.id) ? "★" : !done && state.boosted.Contains(tech.id) ? "✔" : null, Title = title, Tip = body,
                Requires = TechnologySystem.Requires(tech, _culture).Concat(tech.requires_materials.Select(id => MaterialPrefix + id)).ToList()
            });
        }
        return nodes;
    }

    private static Sprite MaterialIcon(TechMaterialConfig material) =>
        material.resources.Select(requirement => AssetManager.resources.get(requirement.id)?.getSpriteIcon()).FirstOrDefault(sprite => sprite != null) ?? ShellArt.Icon("ingots");

    // 正在研究的几项各一格(图标、名字、进度、还要几年)，底下是整片的开关：自动研究、交给朝廷挑、追赶先进、全部解锁、重置
    private void DrawResearch(Pane card, CultureTechState state, List<TechNodeConfig> active)
    {
        const float gap = 6f, tall = 62f;
        string target = !string.IsNullOrEmpty(state.player_target) && active.All(tech => tech.id != state.player_target)
            ? string.Format(LM.Get("tech_player_target_line"), TechnologySystem.GetTechName(state.player_target)) : null;
        if (active.Count == 0) card.Text(LM.Get("tech_no_research"), 0f, 0f, card.W, tall, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        int shown = Math.Min(active.Count, 5);
        float width = shown == 0 ? 0f : Mathf.Min(260f, (card.W - gap * (shown - 1)) / shown);
        for (int i = 0; i < shown; i++)
        {
            TechNodeConfig tech = active[i];
            float cost = TechnologySystem.GetCost(_culture, tech), done = TechnologySystem.GetProgress(_culture, tech.id);
            // 并行的每一项都拿全年科技点，缺物资打折，一项一年又有上限(见 TechPaceSystem.YearsLeft)
            int years = TechPaceSystem.YearsLeft(_culture, tech);
            string eta = years > 0 ? string.Format(LM.Get("tech_eta_years"), years) : LM.Get("tech_eta_unknown");
            Pane cell = card.Cell(i * (width + gap), 0f, width, tall, tech.id == _selectedId);
            string name = TechnologySystem.GetTechName(tech.id, _culture);
            cell.Picture(NodeIcons.Tech(tech.id, tech.branch), 6f, 8f, 34f, 34f);
            cell.Text(name, 46f, 6f, width - 50f, 22f, ShellColors.Text, 15f);
            cell.Text($"{done:0}/{cost:0} · {eta}", 46f, 27f, width - 50f, 20f, ShellColors.Muted, 13f);
            cell.Bar(6f, tall - 12f, width - 12f, 7f, (Mathf.Clamp01(done / Math.Max(1f, cost)), ShellColors.Green));
            string tip = $"{done:0}/{cost:0} · {eta}" + (TechPaceSystem.Note(_culture, tech) is string note ? "\n" + note.ColorString("#D9934A") : "") + (i == 0 && target != null ? "\n" + target.ColorString("#C9A7E8") : "");
            cell.Hit(0f, 0f, width, tall, () =>
            {
                _selectedId = tech.id;
                Refresh();
            }, name, tip);
        }

        string hint = string.Format(LM.Get("tech_parallel_hint"), TechnologySystem.GetResearchSlots(_culture));
        (string key, string text, string tip, UnityAction run)[] tools =
        {
            ("tech_auto_research", LM.Get(state.auto_research ? "tech_auto_research_on" : "tech_auto_research_off"), hint, () =>
            {
                TechnologySystem.SetAutoResearch(_culture, !state.auto_research);
                Refresh();
            }),
            ("tech_clear_target", LM.Get("tech_clear_target"), target, () =>
            {
                TechnologySystem.SetPlayerTarget(_culture, "");
                Refresh();
            }),
            ("tech_modernize", LM.Get("tech_modernize"), null, () =>
            {
                WorldTip.showNow(string.Format(LM.Get("tech_modernize_result"), TechnologySystem.ModernizeNow(_culture)), false, "top", 3f);
                Refresh();
            }),
            ("tech_force_all", LM.Get("tech_force_all"), null, () =>
            {
                TechnologySystem.ForceResearchAll(_culture);
                Refresh();
            }),
            ("tech_reset_culture", LM.Get("tech_reset_culture"), string.Format(LM.Get("tech_reset_culture_confirm"), _culture.GetCultureTranslate(), ResetConfirmSeconds), ResetCulture)
        };
        float wide = (card.W - gap * (tools.Length - 1)) / tools.Length, y = card.H - 32f;
        for (int i = 0; i < tools.Length; i++)
        {
            string description = LM.Has(tools[i].key + "_description") ? LM.Get(tools[i].key + "_description") : tools[i].tip;
            card.Button(tools[i].text, i * (wide + gap), y, wide, 32f, tools[i].run, i > 0 || !state.auto_research, true, tools[i].text, description, 14f);
        }
    }

    // 二次确认(用户 2026-11-07 "重置科技按钮也加上二次确认")：会撤制度、拆改建筑，第一下只提示，几秒内对同一文化再点一下才执行
    private void ResetCulture()
    {
        float now = Time.unscaledTime;
        string name = _culture.GetCultureTranslate();
        if (_resetArmedCulture != _culture || now - _resetArmedAt > ResetConfirmSeconds)
        {
            _resetArmedCulture = _culture;
            _resetArmedAt = now;
            WorldTip.showNow(string.Format(LM.Get("tech_reset_culture_confirm"), name, ResetConfirmSeconds), false, "top", ResetConfirmSeconds);
            return;
        }
        _resetArmedCulture = null;
        _resetArmedAt = -100f;
        // 同科技回退神力退回原始：制度、建筑一并处理，读档不反弹
        TechRollbackResult result = TechnologySystem.ResetCulture(_culture, _kingdom);
        WorldTip.showNow(result.techs > 0
            ? string.Format(LM.Get("tech_rollback_done"), name, TechnologySystem.EraName(result.to_era), TechnologySystem.EraName(result.from_era), result.techs, result.institutions, result.cities)
            : string.Format(LM.Get("tech_rollback_already"), name, result.institutions, result.cities), false, "top", 4f);
        _selectedId = "";
        Refresh();
    }

    // ───────── 右边：点中的科技或材料 ─────────
    private void DrawDetail()
    {
        if (_detail != null) Destroy(_detail.Object);
        _detail = _board.Sub(_board.W - Side, Top, Side, _board.H - Top, "Detail");
        string id = _page == Materials ? MaterialPrefix + _material : _selectedId;
        if (id.StartsWith(MaterialPrefix, StringComparison.Ordinal)) DrawMaterial(id.Substring(MaterialPrefix.Length));
        else if (TechnologySystem.TryGetTech(id, out TechNodeConfig tech)) DrawTech(tech);
        else
        {
            _detail.Style(ShellStyle.Card);
            _detail.Empty("compass", LM.Get("tech_select_hint"));
        }
    }

    private void DrawTech(TechNodeConfig tech)
    {
        TechNodeStatus status = TechnologySystem.GetTechStatus(_culture, tech);
        bool done = status == TechNodeStatus.Researched, target = TechnologySystem.GetState(_culture).player_targets.Contains(tech.id);
        float cost = TechnologySystem.GetCost(_culture, tech), stored = TechnologySystem.GetProgress(_culture, tech.id);
        List<(string id, string name, Sprite icon, bool held)> requires = done ? new List<(string, string, Sprite, bool)>() : TechnologySystem.Requires(tech, _culture)
            .Select(id => (id, TechnologySystem.GetTechName(id, _culture), NodeIcons.Tech(id, TechnologySystem.TryGetTech(id, out TechNodeConfig known) ? known.branch : ""),
                TechnologySystem.HasTech(_culture, id)))
            .Concat(tech.requires_materials.Select(id => (MaterialPrefix + id, TechnologySystem.GetMaterialName(id),
                TechnologySystem.TryGetMaterial(id, out TechMaterialConfig material) ? MaterialIcon(material) : ShellArt.Icon("ingots"), TechnologySystem.HasMaterial(_culture, id))))
            .Take(4).ToList();
        List<TechNodeConfig> leads = TechnologySystem.Techs.Where(next => TechnologySystem.Requires(next, _culture).Contains(tech.id)).OrderBy(next => next.tier).Take(6).ToList();
        float middle = (done ? 0f : 32f) + requires.Count * 30f + (leads.Count > 0 ? 64f : 0f);

        var actions = new List<NodeDetail.Action>();
        if (!done)
        {
            actions.Add(new NodeDetail.Action
            {
                Text = LM.Get("tech_invest"), Run = () =>
                {
                    if (!TechnologySystem.Invest(_culture, tech.id)) WorldTip.showNow(LM.Get("tech_invest_failed"), false, "top", 3f);
                    Refresh();
                }
            });
            actions.Add(new NodeDetail.Action
            {
                Text = (target ? "★ " : "") + LM.Get("tech_set_target"), Quiet = true, Run = () =>
                {
                    TechnologySystem.SetPlayerTarget(_culture, tech.id);
                    Refresh();
                }
            });
            actions.Add(new NodeDetail.Action
            {
                Text = LM.Get("tech_force_research"), Quiet = true, Run = () =>
                {
                    TechnologySystem.ForceResearch(_culture, tech.id);
                    Refresh();
                }
            });
        }
        else actions.Add(Revoke(() => TechnologySystem.ForceRevoke(_culture, tech.id)));

        NodeDetail.Draw(_detail, NodeIcons.Tech(tech.id, tech.branch), TechnologySystem.GetTechName(tech.id, _culture), TechnologySystem.GetBranchName(tech.branch) + " · " + GetStatusName(status),
            ColorOf(status), BuildTechTooltip(tech, status).body, null, actions, middle, middle <= 0f ? null : (card, top) =>
            {
                if (!done)
                {
                    card.Bar(0f, top + 4f, card.W - 96f, 10f, (Mathf.Clamp01(stored / Math.Max(1f, cost)), ShellColors.Green));
                    card.Text($"{stored:0}/{cost:0}", card.W - 92f, top - 4f, 92f, 24f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
                    top += 32f;
                }
                foreach ((string id, string name, Sprite icon, bool held) in requires)
                {
                    Pane row = card.Cell(0f, top, card.W, 28f);
                    row.Picture(icon, 4f, 1f, 26f, 26f);
                    row.Text(name, 36f, 0f, card.W - 62f, 28f, held ? ShellColors.Text : ShellColors.Muted, 15f);
                    row.Fill(card.W - 20f, 8f, 12f, 12f, held ? ShellColors.Green : ShellColors.Red);
                    row.Hit(0f, 0f, card.W, 28f, () => Pick(id));
                    top += 30f;
                }
                if (leads.Count == 0) return;
                card.Text(LM.Get("tech_leads_to"), 0f, top, card.W, 22f, ShellColors.Muted, 14f);
                for (int i = 0; i < leads.Count; i++)
                {
                    TechNodeConfig next = leads[i];
                    Pane slot = card.Sub(i * 40f, top + 24f, 36f, 36f, "Lead").Style(ShellStyle.Slot);
                    slot.Picture(NodeIcons.Tech(next.id, next.branch), 4f, 4f, 28f, 28f);
                    slot.Hit(0f, 0f, 36f, 36f, () => Pick(next.id), TechnologySystem.GetTechName(next.id, _culture), GetStatusName(TechnologySystem.GetTechStatus(_culture, next)));
                }
            });
    }

    private void Pick(string id)
    {
        _selectedId = id;
        _page = Tree;
        Refresh();
    }

    // 回退一项(连同后续技术)或遗忘一种材料
    private NodeDetail.Action Revoke(Func<int> run) => new()
    {
        Text = LM.Get("tech_force_revoke"), Quiet = true, Run = () =>
        {
            if (run() <= 0) WorldTip.showNow(LM.Get("tech_force_revoke_nothing"), false, "top", 3f);
            Refresh();
        }
    };

    private void DrawMaterial(string id)
    {
        if (!TechnologySystem.TryGetMaterial(id, out TechMaterialConfig material))
        {
            _detail.Style(ShellStyle.Card);
            _detail.Empty("ingots", LM.Get("tech_select_hint"));
            return;
        }
        TechNodeStatus status = TechnologySystem.GetMaterialStatus(_culture, material);
        List<TechNodeConfig> users = TechnologySystem.Techs.Where(tech => tech.requires_materials.Contains(id)).OrderBy(tech => tech.tier).ToList();
        string body = $"{LM.Get($"tech_mat_{id}_desc")}\n{TechnologySystem.DescribeMaterialCondition(material)}" +
                      (users.Count > 0 ? "\n" + string.Format(LM.Get("tech_material_used_by"), string.Join(LM.Get("list_separator"), users.Select(tech => TechnologySystem.GetTechName(tech.id)))) : "");
        var actions = new List<NodeDetail.Action>();
        if (!TechnologySystem.HasMaterial(_culture, id))
            actions.Add(new NodeDetail.Action
            {
                Text = LM.Get("tech_force_research"), Run = () =>
                {
                    TechnologySystem.ForceDiscover(_culture, id);
                    Refresh();
                }
            });
        else actions.Add(Revoke(() => TechnologySystem.ForceForget(_culture, id)));
        int shown = Math.Min(users.Count, 12);
        float middle = shown == 0 ? 0f : 24f + Mathf.Ceil(shown / 6f) * 40f;
        NodeDetail.Draw(_detail, MaterialIcon(material), TechnologySystem.GetMaterialName(id), LM.Get("tech_material_label") + " · " + GetStatusName(status), ColorOf(status), body, null, actions,
            middle, shown == 0 ? null : (card, top) =>
            {
                card.Text(LM.Get("tech_leads_to"), 0f, top, card.W, 22f, ShellColors.Muted, 14f);
                for (int i = 0; i < shown; i++)
                {
                    TechNodeConfig tech = users[i];
                    Pane slot = card.Sub(i % 6 * 40f, top + 24f + i / 6 * 40f, 36f, 36f, "Use").Style(ShellStyle.Slot);
                    slot.Picture(NodeIcons.Tech(tech.id, tech.branch), 4f, 4f, 28f, 28f);
                    slot.Hit(0f, 0f, 36f, 36f, () => Pick(tech.id), TechnologySystem.GetTechName(tech.id, _culture), GetStatusName(TechnologySystem.GetTechStatus(_culture, tech)));
                }
            });
    }

    // ───────── 材料 ─────────
    private void DrawMaterials(Pane page, CultureTechState state)
    {
        List<TechMaterialConfig> materials = TechnologySystem.Materials.OrderBy(material => material.tier).ToList();
        Pane card = page.Card(0f, Top, page.W - Side - 8f, page.H - Top, LM.Get("tech_materials_title"), "ingots", $"{state.discovered_materials.Count}/{materials.Count}");
        if (string.IsNullOrEmpty(_material)) _material = materials.FirstOrDefault()?.id ?? "";
        const int columns = 5;
        const float tall = 96f, gap = 8f;
        int rows = (materials.Count + columns - 1) / columns;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows * (tall + gap) - gap, "tech:materials");
        float width = (list.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < materials.Count; i++)
        {
            TechMaterialConfig material = materials[i];
            TechNodeStatus status = TechnologySystem.GetMaterialStatus(_culture, material);
            bool found = TechnologySystem.HasMaterial(_culture, material.id);
            list.Tile(i % columns * (width + gap), i / columns * (tall + gap), width, tall, MaterialIcon(material), TechnologySystem.GetMaterialName(material.id), GetStatusName(status),
                found ? ShellColors.Green : ShellColors.Muted, material.id == _material, true, () =>
                {
                    _material = material.id;
                    Refresh();
                }, TechnologySystem.DescribeMaterialCondition(material), 40f);
        }
        DrawDetail();
    }

    // ───────── 传播 ─────────
    private void DrawSpread(Pane page, CultureTechState state)
    {
        const float gap = 8f, high = 372f;
        float half = (page.W - gap) / 2f;
        DrawAdoption(page, state, half, high);
        DrawIncome(page.Card(half + gap, Top, half, high, LM.Get("tech_card_income"), "bulb", $"+{state.last_yearly_points:0.#}"), state);
        float y = Top + high + gap, rest = page.H - y;
        DrawContacts(page.Card(0f, y, half, rest, LM.Get("tech_card_contacts"), "envoy"));

        Pane more = page.Card(half + gap, y, half, rest, LM.Get("tech_card_more"), "compass");
        float at = 0f;
        // 末代的可重复研究(见 TechnologySystem.Repeat)
        if (state.repeat_levels is { Count: > 0 } || state.repeat_progress is { Count: > 0 })
        {
            string[] lines = TechnologySystem.RepeatLines;
            float cell = (more.W - gap * (lines.Length - 1)) / lines.Length;
            string[] icons = { "swords", "factory", "book", "houses" };
            for (int i = 0; i < lines.Length; i++)
                more.Stat(i * (cell + gap), 0f, cell, 52f, icons[i % icons.Length], LM.Get("tech_repeat_" + lines[i]), TechnologySystem.RepeatLevel(_culture, lines[i]).ToString(), ShellColors.Gold,
                    LM.Get("tech_repeat_label"));
            at = 60f;
        }
        // 别的模组接上没有
        (string name, bool on)[] mods =
        {
            ("M", TechnologySystem.ModernModDetected), ("B", TechnologySystem.ModernBoxDetected), ("W", TechnologySystem.WarBoxDetected)
        };
        string Found(int i) => LM.Get(mods[i].on ? "tech_compat_detected" : "tech_compat_missing").ColorString(mods[i].on ? "#9EF29E" : "#8A8F99");
        at += more.Paragraph(0f, at, more.W, string.Format(LM.Get("tech_compat_line"), Found(0), Found(1), Found(2)), ShellColors.Text, 14f) + 8f;
        more.Paragraph(0f, at, more.W, LM.Get("tech_compat_hint"), ShellColors.Muted, 13f);
    }

    // 文化发明、国家采纳：本国采纳了几成、还差哪几项；印刷与通信、直辖容量
    private void DrawAdoption(Pane page, CultureTechState state, float width, float height)
    {
        Kingdom realm = ShellRealm;
        Pane card = page.Card(0f, Top, width, height, LM.Get("tech_card_adoption"), "open_book", realm == null ? null : realm.GetEmpire()?.GetEmpireName() ?? realm.GetKingdomName());
        if (realm == null)
        {
            card.Empty("open_book", LM.Get("tech_adoption_no_realm"));
            return;
        }
        List<string> pending = state.researched_techs.Where(id => !TechnologySystem.RealmHasTech(realm, id)).OrderByDescending(id => TechnologySystem.GetRealmAdoption(realm, id)).ToList();
        int total = state.researched_techs.Count, adopted = total - pending.Count;
        float side = card.Pie(new List<(float, Color32, Sprite)>
        {
            (Mathf.Max(0.001f, adopted), ShellColors.Green, null), (Mathf.Max(0.001f, pending.Count), ShellColors.Blank, null)
        }, 0f, 0f, 30, 18, ShellArt.Icon("compass"));
        card.Text($"{adopted}/{total}", 0f, side - 2f, side, 24f, ShellColors.Green, 16f, TextAnchor.MiddleCenter);
        card.Hit(0f, 0f, side, side + 22f, null, LM.Get("tech_card_adoption"), string.Format(LM.Get("tech_realm_adoption"), realm.GetEmpire()?.GetEmpireName() ?? realm.GetKingdomName(), adopted, total));
        float left = side + 14f, room = card.W - left;
        string effects = string.Format(LM.Get("tech_media_effects"), LM.Get($"media_print_{MediaSystem.PrintLevel(realm)}"), LM.Get($"media_comm_{MediaSystem.CommLevel(realm)}"),
            LM.Get(MediaSystem.IsOpen(realm) ? "tech_media_open" : "tech_media_closed"));
        card.Line(left, 0f, room, "book", LM.Get("tech_stat_print"), LM.Get($"media_print_{MediaSystem.PrintLevel(realm)}"), null, effects);
        card.Line(left, 30f, room, "envoy", LM.Get("tech_stat_comm"), LM.Get($"media_comm_{MediaSystem.CommLevel(realm)}"), null, effects);
        card.Line(left, 60f, room, MediaSystem.IsOpen(realm) ? "keys" : "lock", LM.Get("tech_stat_speech"), LM.Get(MediaSystem.IsOpen(realm) ? "tech_media_open" : "tech_media_closed"),
            MediaSystem.IsOpen(realm) ? ShellColors.Green : ShellColors.Red, effects);
        // 直辖容量(治理科技、政体、君主决定，见 AdministrativeControlSystem)
        if (AdministrativeControlSystem.DescribeCapacity(realm) is { } capacity)
            card.Paragraph(left, 94f, room, LM.Get("admin_capacity") + LM.Get("punct_colon") + capacity, ShellColors.Muted, 13f);
        float y = side + 30f;
        if (pending.Count == 0)
        {
            card.Text(LM.Get("tech_adoption_all"), 0f, y, card.W, card.H - y, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        Pane list = card.Scroll(0f, y, card.W, card.H - y, pending.Count * 28f, "tech:adoption");
        for (int i = 0; i < pending.Count; i++)
        {
            string id = pending[i];
            float share = TechnologySystem.GetRealmAdoption(realm, id);
            TechnologySystem.TryGetTech(id, out TechNodeConfig tech);
            list.Meter(0f, i * 28f, list.W, NodeIcons.Tech(id, tech?.branch), TechnologySystem.GetTechName(id, _culture), share, ShellColors.Orange, $"{share * 100f:0}%", 130f, 44f, null, () => Pick(id));
        }
    }

    // 科技点从哪来：写书、读书、战争、学校、底子；储备与拨款
    private void DrawIncome(Pane card, CultureTechState state)
    {
        (string key, string icon)[] sources = { ("books_written", "brush"), ("books_read", "open_book"), ("war", "swords"), ("schools", "hall_seat"), ("basis", "people") };
        float Income(string key) => state.last_income != null && state.last_income.TryGetValue(key, out float value) ? value : 0f;
        float most = Mathf.Max(0.1f, sources.Max(source => Income(source.key))), y = 0f;
        foreach ((string key, string icon) in sources)
        {
            card.Meter(0f, y, card.W, icon, LM.Get("tech_income_" + key), Income(key) / most, ShellColors.Cyan, Income(key).ToString("0.#"), 80f, 56f);
            y += 30f;
        }
        y += 6f;
        card.Line(0f, y, card.W, "cash_coins", LM.Get("tech_stat_bank"), state.research_bank.ToString("0"));
        y += 30f;
        card.Line(0f, y, card.W, "money_bag", LM.Get("tech_stat_funding"), TechnologySystem.GetCultureTreasury(_culture).ToString(), state.last_unfunded > 0.5f ? ShellColors.Orange : null,
            string.Format(LM.Get("tech_funding_line"), TechnologySystem.Config.research.gold_per_point.ToString("0.#"), TechnologySystem.GetCultureTreasury(_culture)));
        y += 34f;
        if (state.last_unfunded > 0.5f) y += card.Paragraph(0f, y, card.W, LM.Get("tech_unfunded"), ShellColors.Orange, 14f);
        if (TechnologySystem.IsStagnant(_culture)) card.Paragraph(0f, y, card.W, LM.Get("tech_stagnant"), ShellColors.Red, 14f);
    }

    // 接触到的文化：它会而我不会的有几项(学过来便宜)，我会而它不会的有几项
    private void DrawContacts(Pane card)
    {
        List<string> contacts = TechnologySystem.GetContacts(_culture).Where(CultureService.IsValidCulture).ToList();
        if (contacts.Count == 0)
        {
            card.Empty("envoy", LM.Get("tech_no_contacts"));
            return;
        }
        var mine = new HashSet<string>(TechnologySystem.GetState(_culture).researched_techs);
        Pane list = card.Scroll(0f, 0f, card.W, card.H, contacts.Count * 36f, "tech:contacts");
        for (int i = 0; i < contacts.Count; i++)
        {
            string culture = contacts[i];
            List<string> theirs = TechnologySystem.GetState(culture).researched_techs;
            List<string> ahead = theirs.Where(id => !mine.Contains(id)).ToList();
            int behind = mine.Count(id => !theirs.Contains(id));
            Pane row = list.Sub(0f, i * 36f, list.W, 34f, "Contact");
            row.Picture(CultureIcons.Get(culture), 0f, 2f, 30f, 30f);
            row.Text(culture.GetCultureTranslate(), 38f, 0f, row.W - 250f, 34f);
            row.Text(TechnologySystem.GetEraName(culture), row.W - 206f, 0f, 90f, 34f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Text($"+{ahead.Count}", row.W - 104f, 0f, 48f, 34f, ShellColors.Green, 15f, TextAnchor.MiddleRight);
            row.Text($"−{behind}", row.W - 52f, 0f, 48f, 34f, ShellColors.Muted, 15f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, row.W, 34f, () => Open(culture), culture.GetCultureTranslate(), string.Format(LM.Get("tech_contact_tip"), ahead.Count, behind) +
                (ahead.Count == 0 ? "" : "\n" + string.Join(LM.Get("list_separator"), ahead.Take(8).Select(TechnologySystem.GetTechName))));
        }
    }
}
