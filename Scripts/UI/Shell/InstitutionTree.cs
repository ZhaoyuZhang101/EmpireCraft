using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 制度树的画法(制度窗口、文化窗口、理念窗口共用)：制度节点 → 横树的车道与节点；颜色、状态名、分支名只此一份
public static class InstitutionTree
{
    private const string Foreign = "foreign";
    private static readonly string[] Order = { "administration", "finance", "military", "society", "production", "ideology" };

    public static TreeState StateOf(InstitutionNodeStatus status) => status switch
    {
        InstitutionNodeStatus.Enacted or InstitutionNodeStatus.Absorbed => TreeState.Owned,
        InstitutionNodeStatus.Available => TreeState.Ready,
        InstitutionNodeStatus.Reforming => TreeState.Doing,
        InstitutionNodeStatus.Forceable => TreeState.Forceable,
        InstitutionNodeStatus.ForeignContacting or InstitutionNodeStatus.ForeignReady => TreeState.Foreign,
        InstitutionNodeStatus.Superseded or InstitutionNodeStatus.ForeignShunned => TreeState.Retired,
        _ => TreeState.Locked
    };

    // 字的颜色：已施行的写绿比金边看得清，其余同树上的边框
    public static Color32 ColorOf(InstitutionNodeStatus status) => status switch
    {
        InstitutionNodeStatus.Enacted => ShellColors.Gold,
        InstitutionNodeStatus.Absorbed => ShellColors.Gold,
        InstitutionNodeStatus.Locked or InstitutionNodeStatus.ForeignLocked => ShellColors.Muted,
        _ => ShellTree.ColorOf(StateOf(status))
    };

    // plain：只看文化本身(没有哪国的态势)，「可以推动」说成「可研究」
    public static string StatusName(InstitutionNodeStatus status, bool plain = false) => LM.Get(status switch
    {
        InstitutionNodeStatus.Enacted => "institution_status_enacted",
        InstitutionNodeStatus.Absorbed => "institution_status_absorbed",
        InstitutionNodeStatus.Reforming => "institution_status_reforming",
        InstitutionNodeStatus.Available => plain ? "culture_window_status_researchable" : "institution_status_available",
        InstitutionNodeStatus.Forceable => "institution_status_force_available",
        InstitutionNodeStatus.ForeignLocked => "institution_status_foreign_locked",
        InstitutionNodeStatus.ForeignContacting => "institution_status_foreign_contacting",
        InstitutionNodeStatus.ForeignReady => "institution_status_foreign_ready",
        InstitutionNodeStatus.ForeignShunned => "institution_status_foreign_shunned",
        InstitutionNodeStatus.Superseded => "institution_status_superseded",
        _ => "institution_status_locked"
    });

    // 理念分支按这棵树的文化叫(古代学说各文化线另有说法，见 CultureDoctrines)
    public static string BranchName(string branch, string culture = null)
    {
        if (IdeologyInstitutionPaths.TryGetIdeology(branch, out PartyIdeology ideology)) return PartySystem.GetIdeologyName(ideology, culture);
        string key = $"institution_branch_{branch}", value = LM.Get(key);
        return string.IsNullOrWhiteSpace(value) || value == key ? branch : value;
    }

    public static Sprite BranchIcon(string branch, string culture = null) =>
        IdeologyInstitutionPaths.TryGetIdeology(branch, out PartyIdeology ideology) ? ShellArt.Emblem(ideology, culture) : NodeIcons.Branch(branch);

    public static Color32 BranchColor(string branch) =>
        IdeologyInstitutionPaths.TryGetIdeology(branch, out PartyIdeology ideology) ? (Color32)UIHelper.IdeologyColor(ideology) : NodeIcons.BranchColor(branch);

    public static Sprite IconOf(InstitutionNodeView view) =>
        IdeologyInstitutionPaths.TryGetIdeology(view.Node.branch, out PartyIdeology ideology)
            ? ShellArt.Emblem(ideology, view.Culture)
            : NodeIcons.Institution(view.Node.id, view.Node.branch);

    public static bool IsForeign(InstitutionNodeView view) => view.Status is InstitutionNodeStatus.ForeignLocked
        or InstitutionNodeStatus.ForeignContacting or InstitutionNodeStatus.ForeignReady or InstitutionNodeStatus.ForeignShunned;

    public static ShellTree Draw(Pane pane, float x, float y, float width, float height, IEnumerable<InstitutionNodeView> line, IEnumerable<InstitutionNodeView> foreign,
        string culture, int current, string selected, Action<string> pick, Func<InstitutionNodeView, (string title, string body)> tell, string keep,
        Func<InstitutionNodeView, float> progress = null)
    {
        var nodes = new List<ShellTree.Node>();
        void Add(InstitutionNodeView view, string lane)
        {
            (string title, string body) = tell(view);
            nodes.Add(new ShellTree.Node
            {
                Id = view.Node.id, Lane = lane, Tier = view.Node.advancement, Name = InstitutionSystem.GetNodeName(view.Node, culture), Title = title, Tip = body,
                Icon = IconOf(view), State = StateOf(view.Status), Progress = progress?.Invoke(view) ?? (view.Status is InstitutionNodeStatus.ForeignContacting
                    ? view.Exposure / Mathf.Max(1f, view.RequiredExposure) : -1f),
                Requires = InstitutionDefinitionRegistry.GetAllPrerequisites(view.Node).ToList()
            });
        }
        foreach (InstitutionNodeView view in line) Add(view, view.Node.branch);
        var own = new HashSet<string>(nodes.Select(node => node.Id), StringComparer.Ordinal);
        foreach (InstitutionNodeView view in foreign)
            if (own.Add(view.Node.id)) Add(view, Foreign);

        List<ShellTree.Lane> lanes = nodes.Select(node => node.Lane).Distinct()
            .OrderBy(branch => branch == Foreign ? 1000 : Array.IndexOf(Order, branch) is var at && at >= 0 ? at : 100)
            .ThenBy(branch => branch, StringComparer.Ordinal)
            .Select(branch => new ShellTree.Lane
            {
                Id = branch, Name = branch == Foreign ? LM.Get("institution_legend_foreign") : BranchName(branch, culture), Icon = BranchIcon(branch, culture),
                Color = BranchColor(branch), Tip = branch == Foreign ? LM.Get("institution_foreign_hint") : null
            }).ToList();
        Dictionary<int, string> tiers = nodes.Select(node => node.Tier).Distinct().ToDictionary(tier => tier, tier => string.Format(LM.Get("shell_tree_tier"), tier));
        return ShellTree.Draw(pane, x, y, width, height, lanes, tiers, current, nodes, selected, pick, keep);
    }

    public static void Legend(Pane pane, float right, float y, bool realm)
    {
        var items = new List<(TreeState, string)> { (TreeState.Owned, LM.Get("institution_legend_enacted")), (TreeState.Ready, LM.Get("institution_legend_available")) };
        if (realm)
        {
            items.Add((TreeState.Doing, LM.Get("institution_status_reforming")));
            items.Add((TreeState.Forceable, LM.Get("institution_legend_forceable")));
        }
        items.Add((TreeState.Foreign, LM.Get("institution_legend_foreign")));
        items.Add((TreeState.Retired, LM.Get("institution_legend_superseded")));
        items.Add((TreeState.Locked, LM.Get("institution_legend_locked")));
        ShellTree.Legend(pane, right, y, items.ToArray());
    }

    // 「‹ 理念 ›」：换树上画哪条理念车道；点名字看这个理念。右缘对齐 right，返回占的宽
    public static float IdeologyPicker(Pane pane, float right, float y, PartyIdeology ideology, string culture, Action<PartyIdeology> turn, string tip = null)
    {
        PartyIdeology[] values = Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>().ToArray();
        PartyIdeology Next(int step) => values[(Array.IndexOf(values, ideology) + step + values.Length) % values.Length];
        const float width = 206f;
        float left = right - width;
        pane.Square(left, y + 2f, "‹", () => turn(Next(-1)));
        pane.Picture(ShellArt.Emblem(ideology, culture), left + 30f, y + 1f, 28f, 28f);
        pane.Text(PartySystem.GetIdeologyName(ideology, culture), left + 61f, y, width - 91f, 30f, ShellColors.Text, 15f);
        pane.Hit(left + 28f, y, width - 56f, 30f, () => Windows.IdeologyInfoWindow.Open(ideology), PartySystem.GetIdeologyName(ideology, culture), tip);
        pane.Square(right - 26f, y + 2f, "›", () => turn(Next(1)));
        return width;
    }

    // 进来先看哪个：在改的、能推的、头一个
    public static string FirstOf(IReadOnlyList<InstitutionNodeView> views) =>
        (views.FirstOrDefault(view => view.Status == InstitutionNodeStatus.Reforming) ?? views.FirstOrDefault(view => view.Status == InstitutionNodeStatus.Available) ??
         views.FirstOrDefault())?.Node.id ?? "";
}

// 树右边那张详情卡(制度、科技共用)：图标与名字、中间一块自己画的(支持反对、进度)、说明可滚、底下几个钮
public static class NodeDetail
{
    public struct Action
    {
        public string Text, Tip;
        public UnityAction Run;
        public bool Quiet, Off;
    }

    public static void Draw(Pane host, Sprite icon, string name, string line, Color32 color, string body, string keep, IReadOnlyList<Action> actions,
        float middle = 0f, Action<Pane, float> paint = null)
    {
        Pane card = host.Card(0f, 0f, host.W, host.H, null, (Sprite)null, null, true);
        Pane slot = card.Sub(0f, 0f, 60f, 60f, "Slot").Style(ShellStyle.Slot);
        slot.Outline(0f, 0f, 60f, 60f, color, 3f);
        slot.Picture(icon, 9f, 9f, 42f, 42f);
        card.Text(name, 70f, 4f, card.W - 70f, 26f, ShellColors.Text, 18f);
        card.Text(line, 70f, 32f, card.W - 70f, 22f, color, 14f);
        float top = 70f;
        if (paint != null)
        {
            paint(card, top);
            top += middle + 8f;
        }
        const float tall = 34f;
        float foot = actions.Count * (tall + 6f), room = card.H - top - foot - 4f;
        string text = body?.Trim();
        if (!string.IsNullOrEmpty(text) && room > 24f)
        {
            float need = ShellText.HeightOf(text, card.W - 14f);
            Pane list = card.Scroll(0f, top, card.W, room, need, keep);
            list.Paragraph(0f, 0f, card.W - 14f, text);
        }
        float at = card.H - foot + 6f;
        foreach (Action action in actions)
        {
            card.Button(action.Text, 0f, at, card.W, tall, action.Run, action.Quiet, !action.Off, action.Tip == null ? null : action.Text, action.Tip, 15f);
            at += tall + 6f;
        }
    }
}
