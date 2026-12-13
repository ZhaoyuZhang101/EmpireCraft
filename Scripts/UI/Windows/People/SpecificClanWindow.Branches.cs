using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 支派(原支派窗口并进来，用户 2026-10-19 要"族谱分支系统，能查看这一支姓氏是怎么一步步传承下来的")：
//   支派树(始祖宗族往下各支，按分出先后，缩进表示层级，右边在世人数，绝嗣的置灰；点一支看它) →
//   选中那支的主指标(开支祖、世代、在世、族人) → 源流(出自哪一支、谁的儿子、哪年因何分出；从本支再分出去的各支) →
//   宗子世系(一世开支祖到当代宗子逐代的名字、生卒、最高名号，哪一代分出了哪一支)。
// 宗子世系从当代族长(没有就取本支辈分最低的男丁，整支绝嗣取最后一代)顺着父亲往上追到开支祖；
// 族谱瘦身删去的先人追不上时，开支祖与断处之间标"中间失传"。
public partial class SpecificClanWindow
{
    private const int MaxDepthIndent = 6, MaxLineRows = 60;

    // 支派页选中的支；空 = 当前宗族
    private SpecificClan _branch;
    private SpecificClan _root;
    // 支派树：按 DFS 顺序的(支, 层级)
    private readonly List<(SpecificClan clan, int depth)> _tree = new();
    private readonly Dictionary<long, List<SpecificClan>> _children = new();
    private readonly Dictionary<long, int> _branchLiving = new();
    private List<PersonalClanIdentity> _line = new();
    private bool _lineBroken;

    private SpecificClan Selected => _branch ?? _sc;

    // 左栏菜单上的支数：本宗往下一共几支(含本宗)
    private int BranchCount()
    {
        SpecificClan root = _sc?.GetRootClan();
        return root == null ? 0 : SpecificClanManager._specificClans.Count(clan => clan != null && clan.GetRootClan() == root);
    }

    private void PrepareBranches()
    {
        _tree.Clear();
        _children.Clear();
        _branchLiving.Clear();
        _line = new List<PersonalClanIdentity>();
        _lineBroken = false;
        if (Selected == null) return;
        _root = Selected.GetRootClan();
        foreach (SpecificClan clan in SpecificClanManager._specificClans.ToList())
        {
            if (clan == null || clan.parent_clan_id < 0 || clan.GetRootClan() != _root) continue;
            if (!_children.TryGetValue(clan.parent_clan_id, out List<SpecificClan> list))
                _children[clan.parent_clan_id] = list = new List<SpecificClan>();
            list.Add(clan);
        }
        foreach (List<SpecificClan> list in _children.Values)
            list.Sort((a, b) => a.established_timestamp.CompareTo(b.established_timestamp));
        Walk(_root, 0, new HashSet<long>());
        _line = MainLine(Selected, out _lineBroken);
    }

    private void Walk(SpecificClan clan, int depth, HashSet<long> seen)
    {
        if (clan == null || !seen.Add(clan.id)) return;
        _tree.Add((clan, depth));
        _branchLiving[clan.id] = clan.LivingPeople.Count;
        if (!_children.TryGetValue(clan.id, out List<SpecificClan> list)) return;
        foreach (SpecificClan child in list) Walk(child, depth + 1, seen);
    }

    // 宗子世系：从当代宗子往上追父亲到开支祖
    private static List<PersonalClanIdentity> MainLine(SpecificClan clan, out bool broken)
    {
        broken = false;
        var line = new List<PersonalClanIdentity>();
        PersonalClanIdentity founder = SpecificClanManager.getPerson(clan.founder);
        PersonalClanIdentity end = Heir(clan);
        var seen = new HashSet<long>();
        for (PersonalClanIdentity person = end; person != null && seen.Add(person.id) && line.Count < 400;)
        {
            line.Add(person);
            if (founder != null && person.id == founder.id) break;
            PersonalClanIdentity father = person.father > 0 ? SpecificClanManager.getPerson(person.father) : null;
            if (father == null || father.specific_clan_id != clan.id && (founder == null || father.id != founder.id)) break;
            person = father;
        }
        line.Reverse();
        if (founder != null && (line.Count == 0 || line[0].id != founder.id))
        {
            broken = line.Count > 0;
            line.Insert(0, founder);
        }
        return line;
    }

    // 当代宗子：在世的原版族长；没有就取辈分最低的在世男丁(年长的先)；整支绝嗣取辈分最低、最后去世的人
    internal static PersonalClanIdentity Heir(SpecificClan clan)
    {
        List<PersonalClanIdentity> living = clan.LivingPeople;
        PersonalClanIdentity chief = living.Select(person => person._actor?.clan?.getChief())
            .Where(actor => actor != null && !actor.isRekt() && actor.GetSpecificClan() == clan)
            .Select(actor => actor.GetPersonalIdentity()).FirstOrDefault(person => person != null);
        if (chief != null) return chief;
        PersonalClanIdentity male = living.Where(person => person.sex == ActorSex.Male && !person.is_concubine)
            .OrderByDescending(person => person.generation).ThenByDescending(person => person.age).FirstOrDefault();
        if (male != null) return male;
        return living.Where(person => !person.is_concubine).OrderByDescending(person => person.age).FirstOrDefault() ??
               clan.SnapshotPeople().Where(person => person != null && !person.is_concubine)
                   .OrderByDescending(person => person.generation).ThenByDescending(person => person.deathday ?? "")
                   .FirstOrDefault();
    }

    // 支名：始祖宗族写"本宗"，分支写分支称号
    private static string BranchName(SpecificClan clan) =>
        clan.parent_clan_id < 0 || string.IsNullOrWhiteSpace(clan.branch_label)
            ? string.Format(LM.Get("clan_lineage_main"), clan.name)
            : clan.branch_label;

    private static string Reason(SpecificClan clan) =>
        string.IsNullOrEmpty(clan.branch_reason) ? "" : LM.Get("clan_branch_reason_" + clan.branch_reason);

    private void SelectBranch(SpecificClan clan)
    {
        _branch = clan == _sc ? null : clan;
        Pane.ForgetScroll("clan_line");
        Pane.ForgetScroll("clan_links");
        Refresh();
    }

    private void DrawBranches(Pane page)
    {
        SpecificClan selected = Selected;
        RealmShell.Head(page, new (string, bool, UnityAction)[] { (_root?.SurnameLine() ?? _sc.name, true, null) },
            ("houses", _tree.Count.ToString(), ShellColors.Gold, string.Format(LM.Get("clan_lineage_rail_summary"), _tree.Count, _branchLiving.Values.Sum())),
            ("people", UIHelper.ShortCount(_branchLiving.Values.Sum()), ShellColors.Green, LM.Get("clan_lineage_living")));

        // 支派树：缩进表示层级，绝嗣的灰着
        const float left = 330f, step = 48f;
        Pane card = page.Card(0f, Top, left, BodyH, LM.Get("clan_lineage_branches"), "houses");
        Pane tree = card.Scroll(0f, 0f, card.W + 6f, card.H, _tree.Count * step, "clan_branches");
        for (int i = 0; i < _tree.Count; i++)
        {
            (SpecificClan clan, int depth) = _tree[i];
            int count = _branchLiving.TryGetValue(clan.id, out int alive) ? alive : 0;
            float indent = Mathf.Min(depth, MaxDepthIndent) * 18f, y = i * step;
            if (depth > 0)
            {
                tree.Fill(indent - 10f, y - 4f, 2f, step / 2f + 2f, ShellColors.Rule);
                tree.Fill(indent - 10f, y + step / 2f - 4f, 10f, 2f, ShellColors.Rule);
            }
            Pane row = tree.Cell(indent, y, tree.W - indent, step - 6f, clan == selected);
            string origin = depth == 0 ? LM.Get("clan_lineage_root") : Reason(clan);
            string people = count > 0 ? count.ToString() : LM.Get("clan_branch_extinct");
            row.Text(BranchName(clan), 8f, 2f, row.W - 66f, 20f, clan == _sc ? ShellColors.Gold : count > 0 ? ShellColors.Text : ShellColors.Muted, 15f);
            row.Text(origin + " · " + Year(clan.established_timestamp), 8f, 21f, row.W - 66f, 18f, ShellColors.Muted, 13f);
            row.Text(people, row.W - 60f, 0f, 52f, row.H, count > 0 ? ShellColors.Green : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, row.W, row.H, () => SelectBranch(clan), BranchName(clan), origin + " · " + Year(clan.established_timestamp));
        }

        const float x = left + Gap;
        float width = page.W - x;
        PersonalClanIdentity founder = SpecificClanManager.getPerson(selected.founder);
        int living = _branchLiving.TryGetValue(selected.id, out int n) ? n : selected.LivingPeople.Count;
        int generations = _line.Count == 0 ? 0 : LineGeneration(_line[_line.Count - 1], founder, _line.Count);
        float cell = (width - 3f * Gap) / 4f;
        page.Stat(x, Top, cell, 56f, "staff", LM.Get("clan_lineage_founder"), founder?.name ?? "?", ShellColors.Gold,
            action: founder == null ? null : () => Focus(founder, Page.Biography));
        page.Stat(x + cell + Gap, Top, cell, 56f, "bamboo", LM.Get("clan_lineage_generations"), generations.ToString(), ShellColors.Cyan);
        page.Stat(x + 2f * (cell + Gap), Top, cell, 56f, "people", LM.Get("clan_lineage_living"), living.ToString(), living > 0 ? ShellColors.Green : ShellColors.Red);
        page.Stat(x + 3f * (cell + Gap), Top, cell, 56f, "tablet", LM.Get("clan_lineage_members"), selected.SnapshotPeople().Length.ToString(), ShellColors.Text);

        const float origins = 196f, below = Top + 64f;
        DrawOrigin(page.Card(x, below, width, origins, selected.GetDisplayName(), "gentry"), selected, founder);
        DrawMainLine(page.Card(x, below + origins + Gap, width, BodyH - 64f - origins - Gap, LM.Get("clan_lineage_main_line"), "tablet",
            _line.Count == 0 ? null : string.Format(LM.Get("clan_lineage_generations_value"), _line.Count)), selected, founder);
    }

    // 源流：一句出处，下面一排是上一支与从本支分出去的各支
    private void DrawOrigin(Pane card, SpecificClan selected, PersonalClanIdentity founder)
    {
        SpecificClan parent = selected.parent_clan_id >= 0 ? SpecificClanManager.Get(selected.parent_clan_id) : null;
        PersonalClanIdentity father = founder?.father > 0 ? SpecificClanManager.getPerson(founder.father) : null;
        string text = selected.parent_clan_id < 0
            ? string.Format(LM.Get("clan_lineage_origin_root"), Year(selected.established_timestamp), founder?.name ?? "?")
            : string.Format(LM.Get("clan_lineage_origin_branch"), parent != null ? BranchName(parent) : "?", Year(selected.established_timestamp),
                Reason(selected), founder?.name ?? "?", father != null ? string.Format(LM.Get("clan_lineage_son_of"), father.name) : "");
        PersonalClanIdentity heir = selected != _sc ? Heir(selected) : null;
        float wide = heir == null ? card.W : card.W - 130f;
        card.Text(text, 0f, 0f, wide, 42f, ShellColors.Text, 15f, TextAnchor.UpperLeft, true);
        if (heir != null) card.Button(LM.Get("clan_branch_open"), card.W - 120f, 2f, 120f, 32f, () => Focus(heir, Page.Overview), quiet: true, size: 15f);

        var links = new List<(string icon, SpecificClan clan, string note, Color32 color)>();
        if (parent != null) links.Add(("houses", parent, LM.Get("clan_lineage_parent"), ShellColors.Cyan));
        if (_children.TryGetValue(selected.id, out List<SpecificClan> subs))
            foreach (SpecificClan sub in subs)
            {
                int count = _branchLiving.TryGetValue(sub.id, out int alive) ? alive : 0;
                links.Add(("bamboo", sub, string.Format(LM.Get("clan_lineage_sub_detail"), Year(sub.established_timestamp), Reason(sub),
                    SpecificClanManager.getPerson(sub.founder)?.name ?? "?", count), count > 0 ? ShellColors.Text : ShellColors.Muted));
            }
        if (links.Count == 0)
        {
            card.Text(LM.Get("clan_lineage_no_branch"), 0f, 48f, card.W, 30f, ShellColors.Muted, 14f);
            return;
        }
        const float step = 34f;
        Pane list = card.Scroll(0f, 46f, card.W + 6f, card.H - 46f, Mathf.Ceil(links.Count / 2f) * step, "clan_links");
        float width = (list.W - 6f) / 2f;
        for (int i = 0; i < links.Count; i++)
        {
            (string icon, SpecificClan clan, string note, Color32 color) = links[i];
            Pane row = list.Cell(i % 2 * (width + 6f), i / 2 * step, width, step - 4f);
            row.Icon(icon, 5f, 3f, 24f);
            row.Text(BranchName(clan), 34f, 0f, 116f, row.H, color, 15f);
            row.Text(note, 154f, 0f, width - 160f, row.H, ShellColors.Muted, 13f);
            row.Hit(0f, 0f, width, row.H, () => SelectBranch(clan), BranchName(clan), note);
        }
    }

    // 宗子世系：一世开支祖到当代逐代一行，哪一代分出了哪一支挂在那一代下面
    private void DrawMainLine(Pane card, SpecificClan selected, PersonalClanIdentity founder)
    {
        if (_line.Count == 0)
        {
            card.Empty("tablet", LM.Get("clan_lineage_no_line"));
            return;
        }
        // 从本支分出去的各支，按开支祖的父亲挂在世系上
        var splits = new Dictionary<long, List<SpecificClan>>();
        if (_children.TryGetValue(selected.id, out List<SpecificClan> subs))
            foreach (SpecificClan sub in subs)
            {
                PersonalClanIdentity subFounder = SpecificClanManager.getPerson(sub.founder);
                if (subFounder == null || subFounder.father <= 0) continue;
                if (!splits.TryGetValue(subFounder.father, out List<SpecificClan> list)) splits[subFounder.father] = list = new List<SpecificClan>();
                list.Add(sub);
            }
        // (第几个, 人, 分出的支)：人与支都空的是断处
        var rows = new List<(int order, PersonalClanIdentity person, SpecificClan branch)>();
        int skipped = Mathf.Max(0, _line.Count - MaxLineRows);
        for (int i = 0; i < _line.Count; i++)
        {
            if (i > 0 && i <= skipped) continue;
            if (i == 1 && _lineBroken || skipped > 0 && i == skipped + 1) rows.Add((0, null, null));
            rows.Add((i + 1, _line[i], null));
            if (splits.TryGetValue(_line[i].id, out List<SpecificClan> branches))
                foreach (SpecificClan branch in branches) rows.Add((0, null, branch));
        }
        const float tall = 58f, low = 32f;
        Pane body = card.Scroll(0f, 0f, card.W + 6f, card.H, rows.Sum(row => row.person != null ? tall : low), "clan_line");
        float y = 0f;
        foreach ((int order, PersonalClanIdentity person, SpecificClan branch) in rows)
        {
            if (person != null)
            {
                GeneralSystems.PersonView view = GeneralSystems.PersonView.Of(person);
                Pane row = body.Cell(0f, y, body.W, tall - 6f, person == _identity);
                row.Avatar(view, 6f, 4f, 44f, ShellPeople.Faction(view, Realm));
                row.Text(string.Format(LM.Get("clan_lineage_generation"), LineGeneration(person, founder, order), person.name), 58f, 5f, 220f, 22f,
                    person.is_alive ? ShellColors.Gold : ShellColors.Text, 16f);
                row.Text(LineDetail(person), 58f, 27f, row.W - 260f, 20f, ShellColors.Muted, 14f);
                // 名将名臣、科名在行尾用特质格(见 BadgeTraits)，名号里不再写科名
                row.Traits(BadgeTraits(person, view), row.W - 196f, 9f, 190f, 34f, 1);
                row.Hit(0f, 0f, row.W - 200f, row.H, () => Focus(person, Page.Biography), person.name, LineDetail(person));
                y += tall;
                continue;
            }
            if (branch == null) body.Text("… " + LM.Get("clan_lineage_gap"), 58f, y, 300f, low - 4f, ShellColors.Muted, 14f);
            else
            {
                string note = string.Format(LM.Get("clan_lineage_split_here"), SpecificClanManager.getPerson(branch.founder)?.name ?? "?",
                    Year(branch.established_timestamp), Reason(branch));
                body.Icon("bamboo", 58f, y, 26f);
                body.Text(BranchName(branch), 90f, y, 130f, low - 4f, ShellColors.Cyan, 15f);
                body.Text(note, 224f, y, body.W - 228f, low - 4f, ShellColors.Muted, 14f);
                body.Hit(58f, y, body.W - 58f, low - 4f, () => SelectBranch(branch), BranchName(branch), note);
            }
            y += low;
        }
    }

    // 第几世：有辈分记录按与开支祖的辈分差，没有按世系里的序号
    private static int LineGeneration(PersonalClanIdentity person, PersonalClanIdentity founder, int fallback) =>
        founder != null && person.generation > 0 && founder.generation > 0 && person.generation >= founder.generation
            ? person.generation - founder.generation + 1
            : fallback;

    // 生卒 · 最高名号(谥号、王号、封号、爵位、官职，取最先有的；功名改在行尾画特质格)
    private static string LineDetail(PersonalClanIdentity person)
    {
        string rank = new[]
        {
            person.posthumous_name, person.prince_title, person.ownedTitleNames?.FirstOrDefault(),
            UIHelper.LocalizeOrRaw(person.PeeragesLevel), person.fullOfficeName, person.officeName
        }.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        return string.IsNullOrEmpty(rank) ? Life(person) : Life(person) + " · " + rank;
    }
}
