using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 派系：概况(首领、地位、与各派、主张、信从)、诉求、成员、基础(各阶层)、制度、科技、派务/党务、往事、设定(理念、名字、所需特质、存档)。
// 本文件是外壳、左栏、概况与设定；诉求在 .Claims，制度与科技在 .Tracks，其余各页在 .Pages
public partial class FactionDetailWindow : ShellWindow<FactionDetailWindow>, IShellRealm
{
    private const string Overview = "overview", Claims = "claims", Members = "members", Base = "base", Institution = "institution", Tech = "tech",
        Affairs = "affairs", Past = "past", Setup = "setup";

    private string _page = Overview;
    private FixedFaction _faction;
    private Kingdom _kingdom;
    private bool _intoRegime;

    public Kingdom ShellRealm => _kingdom;

    private Empire CurrentEmpire => _faction?.Empire ?? _kingdom?.GetEmpire();

    protected override void OnOpen()
    {
        _kingdom = SelectedMetas.selected_kingdom;
        _faction = ConfigData.CURRENT_SELECTED_FACTION;
        _page = Overview;
        _claim = null;
        _claimTab = 0;
        _publicIssues = _addingClaim = false;
        _instTab = 0;
        _turn = 0;
        _memberId = -1L;
        _search = "";
        _recruits = null;
        _faction?.Update();
    }

    private void Go(string page)
    {
        _page = page;
        _turn = 0;
        Refresh();
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        if (_faction == null)
        {
            Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("party_affairs"), Nation = ShellArt.DefaultNation, Name = LM.Get("label_none") },
                "", Array.Empty<RailNavItem>());
            return;
        }
        Empire empire = CurrentEmpire;
        ClaimScalePanel.Use(empire);
        RailNavItem Nav(string id, string key, string icon, string count = null, bool visible = true) => new()
            { Id = id, Label = LM.Get(key), Icon = ShellArt.Icon(icon), Count = count, Open = () => Go(id), Visible = visible };
        bool living = _kingdom?.data != null && !_kingdom.isRekt();
        string culture = FactionEditor.CultureOf(_kingdom);
        // 古代学说按本朝堂的文化线叫(西方是经院正统、骑士派……见 CultureDoctrines)
        string stance = IdeologyFamilies.HasExplicitIdeology(_faction) ? PartySystem.GetIdeologyName(PartySystem.LeaningOf(_faction), culture)
            : IdeologyFamilies.FactionLeaning(_faction, culture);
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Emblem(_faction, _kingdom), Nation = ShellArt.Nation(_kingdom), Name = _faction.Name, Line = stance,
            Foot = !living ? null : new List<(Sprite, string, UnityAction, string)>
            {
                (KingdomFlagSystem.FlagPicture(_kingdom) ?? KingdomFlagSystem.BadgePicture(_kingdom), _kingdom.GetKingdomName(), () => KingdomOverviewWindow.Open(_kingdom), null)
            }
        }, _page, new[]
        {
            Nav(Overview, "faction_nav_overview", "party_affairs"), Nav(Claims, "faction_nav_claims", "edict", (_faction.TemporaryFactions?.Count ?? 0).ToString()),
            Nav(Members, "faction_nav_members", "people", _faction.Count.ToString()), Nav(Base, "faction_nav_base", "houses", null, empire != null),
            Nav(Institution, "faction_nav_institution", "bamboo", null, CurrentRealm() != null),
            Nav(Tech, "faction_nav_tech", "compass", null, empire?.CoreKingdom != null && TechTrackOn(empire)),
            Nav(Affairs, _faction.IsParty ? "party_affairs_title" : "faction_affairs_title", _faction.IsParty ? "diet" : "envoy", null, empire != null),
            Nav(Past, "faction_nav_past", "tablet"), Nav(Setup, "faction_nav_setup", "brush")
        });
    }

    protected override void DrawPage(Pane page)
    {
        if (_faction == null)
        {
            page.Empty("party_affairs", LM.Get("label_none"));
            return;
        }
        ClaimScalePanel.Use(CurrentEmpire);
        switch (_page)
        {
            case Claims: DrawClaims(page); break;
            case Members: DrawMembers(page); break;
            case Base: DrawBase(page); break;
            case Institution: DrawInstitution(page); break;
            case Tech: DrawTech(page); break;
            case Affairs: DrawAffairs(page); break;
            case Past: DrawPast(page); break;
            case Setup: DrawSetup(page); break;
            default: DrawOverview(page); break;
        }
    }

    private static readonly (string, bool, UnityAction)[] NoChips = Array.Empty<(string, bool, UnityAction)>();

    private float Head(Pane page, (string, bool, UnityAction)[] chips = null) => RealmShell.Head(page, chips ?? NoChips,
        ("people", string.Format(LM.Get("faction_members_count"), _faction.Count), ShellColors.Text, LM.Get("label_member_count")),
        ("crown", _faction.CentralRatio + "%", ShellColors.Gold, LM.Get("label_central_ratio")));

    // ───────── 各页共用的小件 ─────────
    private struct Row
    {
        public Sprite Icon;
        public string Label, Value, Note, Tip;
        public Color32 Color;
        // 有值时画一条两头的秤杆(-1~1)
        public float? Lean;
        // 有值时画一条占比条(0~1)
        public float? Share;
        public UnityAction Action;
    }

    // 一列「图标 名目 (条) …… 数」，超出就滚；没有就写 none
    private static void Rows(Pane card, string keep, IReadOnlyList<Row> rows, string none, float y = 0f, float height = -1f, float labelWidth = 0f)
    {
        const float step = 32f;
        if (height < 0f) height = card.H - y;
        if (rows.Count == 0)
        {
            card.Text(none, 0f, y, card.W, Mathf.Min(height, 60f), ShellColors.Muted, 15f, TextAnchor.MiddleCenter, true);
            return;
        }
        Pane list = card.Scroll(0f, y, card.W, height, rows.Count * step, keep);
        for (int i = 0; i < rows.Count; i++)
        {
            Row row = rows[i];
            float at = i * step, left = row.Icon != null ? 33f : 0f, room = list.W - left;
            if (row.Icon != null) list.Picture(row.Icon, 0f, at + 1f, 28f, 28f);
            bool bar = row.Lean.HasValue || row.Share.HasValue;
            float wide = string.IsNullOrEmpty(row.Value) ? 0f : Mathf.Min(room * 0.6f, Pane.TextWidth(row.Value, 15f) + 6f);
            if (bar) wide = Mathf.Max(wide, 46f);
            float label = !bar ? room - wide - 4f : labelWidth > 0f ? labelWidth : room * 0.46f;
            list.Text(row.Label, left, at, label, 30f, ShellColors.Text, 15f);
            float from = left + label + 6f, length = list.W - wide - 6f - from;
            if (row.Lean.HasValue && length > 20f) list.Balance(from, at + 10f, length, 10f, Mathf.Clamp(row.Lean.Value, -1f, 1f), ShellColors.For, ShellColors.Against);
            if (row.Share.HasValue && length > 20f) list.Bar(from, at + 10f, length, 10f, (Mathf.Clamp01(row.Share.Value), row.Color));
            if (wide > 0f) list.Text(row.Value, list.W - wide, at, wide, 30f, bar && row.Share.HasValue ? ShellColors.Text : row.Color, 15f, TextAnchor.MiddleRight);
            if (row.Action != null || !string.IsNullOrEmpty(row.Tip)) list.Hit(0f, at, list.W, 30f, row.Action, row.Label, row.Tip);
        }
    }

    // 圆环：几成、正中写数、下面写名目；边长 100，连名目高 120
    private static void Ring(Pane pane, float x, float y, float value, Color32 color, string name, string text, string tip = null)
    {
        const int radius = 22;
        const float side = (2 * radius + 6) * 2f;
        float share = Mathf.Clamp01(value);
        pane.Pie(new List<(float, Color32, Sprite)> { (Mathf.Max(0.0001f, share), color, null), (Mathf.Max(0.0001f, 1f - share), ShellColors.Trough, null) }, x, y, radius, 15);
        pane.Text(text, x, y, side, side, ShellColors.Text, 17f, TextAnchor.MiddleCenter);
        pane.Text(name, x - 8f, y + side, side + 16f, 20f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
        pane.Hit(x, y, side, side + 20f, null, name, tip);
    }

    private static string Signed(float value) => value >= 0f ? $"+{value:0.#}" : $"{value:0.#}";
    private static string Percent(float share) => $"{Mathf.RoundToInt(share * 100f)}%";
    private static Color32 Good(bool good) => good ? ShellColors.Green : ShellColors.Red;
    private static Color32 ChanceText(float chance) => chance >= 0.6f ? ShellColors.Green : chance >= 0.3f ? ShellColors.Gold : ShellColors.Red;
    private static Color32 ChanceRing(float chance) => chance >= 0.6f ? ShellColors.For : chance >= 0.3f ? ShellColors.RingOn : ShellColors.Against;

    private List<FixedFaction> Rivals()
    {
        Empire empire = CurrentEmpire;
        List<FixedFaction> all = empire != null ? CourtSystem.Factions(empire) : FactionEditor.Current(_kingdom);
        if (all == null || all.Count == 0) all = FactionEditor.Current(_kingdom) ?? new List<FixedFaction>();
        return all.Where(other => other != null && !other.Ban && other != _faction).ToList();
    }

    // 两派在各议题上的立场合不合(-1 处处相反 ~ 1 处处相同)
    private static float Agreement(FixedFaction a, FixedFaction b, List<TemporaryFactionType> issues)
    {
        float product = 0f, left = 0f, right = 0f;
        foreach (TemporaryFactionType issue in issues)
        {
            float mine = CourtIssues.Stance(a, issue), theirs = CourtIssues.Stance(b, issue);
            product += mine * theirs;
            left += mine * mine;
            right += theirs * theirs;
        }
        return left <= 0f || right <= 0f ? 0f : Mathf.Clamp(product / Mathf.Sqrt(left * right), -1f, 1f);
    }

    // ───────── 概况 ─────────
    private void DrawOverview(Pane page)
    {
        Empire empire = CurrentEmpire;
        bool court = empire != null && CourtSystem.Applies(empire);
        CourtFactionState data = court ? CourtSystem.FactionState(empire, _faction) : null;
        float top = Head(page), upper = 362f, low = top + upper + 8f, rest = page.H - low;

        // 首领
        Pane lead = page.Card(0f, top, 360f, upper, LM.Get("faction_leader"), "minister", null, true);
        PersonView leader = _faction.GetLeaderPerson();
        lead.Avatar(leader, 0f, 0f, 104f, _faction, leader.Exists ? () => ShellPeople.Open(leader) : () => Go(Members), _kingdom);
        lead.Text(leader.Exists ? leader.Name : LM.Get("office_vacant"), 118f, 4f, lead.W - 118f, 28f, leader.Exists ? ShellColors.Text : ShellColors.Orange, 20f);
        if (leader.Exists)
        {
            lead.Text(leader.GetOffice()?.GetOfficeName() ?? "", 118f, 32f, lead.W - 118f, 22f, ShellColors.Gold);
            lead.Text(ShellPeople.Peerage(leader), 118f, 54f, lead.W - 118f, 20f, ShellColors.Purple, 14f);
            lead.Text(ShellPeople.Rank(leader), 118f, 74f, lead.W - 118f, 20f, ShellColors.Muted, 14f);
        }
        float half = (lead.W - 6f) / 2f, cellTop = 114f, cell = (lead.H - cellTop - 42f - 6f) / 2f;
        (string icon, string label, string value, Color32 color, string tip)[] stats = data != null
            ? new[]
            {
                ("sun", CourtCustoms.Text("court_col_favor", empire), $"{data.favor:0}", data.favor >= 60f ? ShellColors.Green : data.favor <= 30f ? ShellColors.Red : ShellColors.Text, (string)null),
                ("heat_flag", CourtCustoms.Text("court_col_grievance", empire), $"{data.grievance:0}", data.grievance >= 60f ? ShellColors.Red : data.grievance >= 30f ? ShellColors.Orange : ShellColors.Green,
                    CourtSystem.IsBoycotting(data) ? CourtCustoms.Text("court_boycotting", empire) : null),
                ("ingots", CourtCustoms.Text("court_col_capital", empire), $"{data.capital:0}", ShellColors.Gold, null),
                ("swords", LM.Get("faction_rail_lean"), FactionStanceSystem.Describe(_faction, out string leanColor), Html(leanColor), null)
            }
            : new[]
            {
                ("people", LM.Get("label_member_count"), _faction.Count.ToString(), ShellColors.Text, (string)null),
                ("houses", LM.Get("faction_rail_class_power"), $"{_faction.ClassPower:0.#}%", ShellColors.Cyan, null),
                ("money_bag", LM.Get("party_affairs_funds_now"), $"{_faction.PartyFunds:0}", ShellColors.Gold, null),
                ("sentencing", LM.Get("party_affairs_discipline"), $"{_faction.Discipline:0}", ShellColors.Text, null)
            };
        for (int i = 0; i < 4; i++)
            lead.Stat(i % 2 * (half + 6f), cellTop + i / 2 * (cell + 6f), half, cell, stats[i].icon, stats[i].label, stats[i].value, stats[i].color, stats[i].tip);
        float foot = lead.H - 34f, quarter = (lead.W - 18f) / 4f;
        lead.Button(LM.Get("court_page_view"), 0f, foot, quarter, 34f, () => ShellPeople.Open(leader), true, leader.Exists);
        lead.Button(LM.Get("faction_swap_leader"), quarter + 6f, foot, quarter, 34f, () => Go(Members), true);
        void Favor(float delta)
        {
            CourtSystem.AdjustFaction(empire, _faction, "favor", delta);
            Refresh();
        }
        lead.Button(LM.Get("faction_reward"), 2f * (quarter + 6f), foot, quarter, 34f, () => Favor(10f), true, data != null, LM.Get("faction_reward"),
            CourtCustoms.Text("faction_affairs_favor_up", empire));
        lead.Button(LM.Get("faction_rebuke"), 3f * (quarter + 6f), foot, quarter, 34f, () => Favor(-10f), false, data != null, LM.Get("faction_rebuke"),
            CourtCustoms.Text("faction_affairs_favor_down", empire));

        // 地位：占中枢几成，实力各从哪来
        Pane rank = page.Card(368f, top, page.W - 368f, upper, LM.Get("faction_standing"), "hu", _faction.CentralRatio + "%");
        List<FixedFaction> rivals = Rivals();
        var slices = new List<(float, Color32, Sprite)> { (Mathf.Max(0.01f, _faction.CentralRatio), ShellArt.ColorOf(_faction), ShellArt.Emblem(_faction, _kingdom)) };
        slices.AddRange(rivals.Where(other => other.CentralRatio > 0).OrderByDescending(other => other.CentralRatio)
            .Select(other => ((float)other.CentralRatio, ShellColors.Shade(ShellArt.ColorOf(other), 0.45f), (Sprite)null)));
        float free = 100f - slices.Sum(slice => slice.Item1);
        if (free > 0.5f) slices.Add((free, ShellColors.Blank, null));
        rank.Pie(slices, 0f, 4f, 48);
        float right = 220f, room = rank.W - right;
        var strengths = new List<Row>();
        if (FactionStrengthSystem.TryGet(_faction, out FactionStrengthSystem.Breakdown strength))
        {
            Color32 color = ShellArt.ColorOf(_faction);
            strengths.Add(new Row { Icon = ShellArt.Icon("hu"), Label = LM.Get("faction_part_office"), Share = strength.Office / 100f, Value = $"{strength.Office:0}%", Color = color });
            strengths.Add(new Row { Icon = ShellArt.Icon("shield"), Label = LM.Get("faction_part_renown"), Share = strength.Renown / 100f, Value = $"{strength.Renown:0}%", Color = color });
            strengths.Add(new Row { Icon = ShellArt.Icon("houses"), Label = LM.Get("faction_part_class"), Share = strength.Class / 100f, Value = $"{strength.Class:0}%", Color = color });
            strengths.Add(new Row { Icon = ShellArt.Icon("crown"), Label = LM.Get("faction_rail_strength_target"), Share = strength.Target / 100f, Value = strength.Target + "%", Color = ShellColors.RingOn,
                Tip = string.Format(LM.Get("faction_strength_breakdown"), strength.Target, strength.Office, strength.Renown, strength.Class, strength.Favor) });
        }
        else strengths.Add(new Row { Icon = ShellArt.Icon("houses"), Label = LM.Get("faction_rail_class_power"), Share = _faction.ClassPower / 100f, Value = $"{_faction.ClassPower:0.#}%", Color = ShellArt.ColorOf(_faction) });
        Pane parts = rank.Sub(right, 30f, room, 150f);
        Rows(parts, null, strengths, "", labelWidth: 76f);
        rank.Fill(0f, 214f, rank.W, 2f, ShellColors.Rule);
        List<float> polls = _faction.PollHistory ?? new List<float>();
        if (_faction.IsParty && polls.Count > 1) rank.Curve(0f, 224f, rank.W, rank.H - 224f, polls, ShellArt.ColorOf(_faction));
        else
        {
            // 朝堂派系没有民调：各派占比一排
            var board = rivals.Append(_faction).OrderByDescending(other => other.CentralRatio).Take(8).ToList();
            float column = rank.W / Mathf.Max(1, board.Count), tall = rank.H - 224f - 44f, most = Mathf.Max(1, board.Max(other => other.CentralRatio));
            for (int i = 0; i < board.Count; i++)
            {
                FixedFaction other = board[i];
                float height = Mathf.Max(2f, tall * other.CentralRatio / most), at = i * column + column / 2f;
                rank.Fill(at - 14f, 224f + tall - height, 28f, height, other == _faction ? ShellArt.ColorOf(other) : ShellColors.Shade(ShellArt.ColorOf(other), 0.6f));
                rank.Picture(ShellArt.Emblem(other, _kingdom), at - 14f, 224f + tall + 4f, 28f, 28f);
                rank.Hit(i * column, 224f, column, rank.H - 224f, other == _faction ? null : () => UIHelper.OpenFactionDetail(other, _kingdom), other.Name, other.CentralRatio + "%");
            }
        }

        // 与各派：政党看党际好感，朝堂派系看各议题合不合
        Pane others = page.Card(0f, low, 360f, rest, LM.Get("faction_with_others"), "envoy", rivals.Count.ToString());
        List<TemporaryFactionType> issues = _faction.IsParty ? null : CourtIssues.UniqueIssues(_faction).Concat(CourtIssues.PublicIssuesFor(_faction)).Distinct().ToList();
        Rows(others, "faction_others", rivals.Select(other =>
        {
            float bond = _faction.IsParty ? PartyRelations.Relation(_faction, other) / 100f : Agreement(_faction, other, issues);
            string tip = LM.Get(_faction.IsParty ? "party_affairs_relations" : "faction_agreement_tip");
            if (data != null && data.ally == other.GetID()) tip += "\n" + CourtCustoms.Text("faction_affairs_ally", empire);
            return new Row
            {
                Icon = ShellArt.Emblem(other, _kingdom), Label = other.Name, Lean = bond, Value = Mathf.RoundToInt(bond * 100f).ToString("+0;-0;0"),
                Color = bond > 0.05f ? ShellColors.Green : bond < -0.05f ? ShellColors.Red : ShellColors.Muted, Tip = tip, Action = () => UIHelper.OpenFactionDetail(other, _kingdom)
            };
        }).OrderByDescending(row => row.Lean).ToList(), LM.Get("label_none"), labelWidth: 96f);

        // 主张：排在最前的四条诉求
        List<ClaimEntry> entries = ClaimEntries(empire);
        Pane wants = page.Card(368f, low, 430f, rest, LM.Get("faction_nav_claims"), "edict", entries.Count.ToString());
        CourtState state = court ? CourtSystem.State(empire) : null;
        if (entries.Count == 0) wants.Empty("edict", LM.Get("faction_claims_none"));
        float wide = (wants.W - 18f) / 4f;
        for (int i = 0; i < Mathf.Min(4, entries.Count); i++)
        {
            TemporaryFaction claim = entries[i].Claim;
            (string line, Color32 color) = (entries[i].State(this, empire, state).text, entries[i].State(this, empire, state).color);
            if (state != null)
            {
                float chance = Outlook(empire, state, claim).Chance;
                (line, color) = (Percent(chance), ChanceText(chance));
            }
            wants.Tile(i * (wide + 6f), 0f, wide, wants.H, IssueArt.Icon(claim.type), TranslateHelper.GetTemporaryFactionClaimText(claim.type, empire), line, color, false, true, () =>
            {
                _claim = claim.type;
                _publicIssues = CourtIssues.IsPublic(_faction, claim.type);
                Go(Claims);
            });
        }

        // 信从：出力最多的阶层
        Pane faith = page.Card(806f, low, page.W - 806f, rest, LM.Get("faction_nav_base"), "houses");
        Rows(faith, "faction_faith", (_faction.ClassSupport ?? new Dictionary<SocialClass, float>()).OrderByDescending(pair => pair.Value).Take(8).Where(pair => pair.Value > 0f)
            .Select(pair => new Row { Icon = ShellArt.Icon(IssueArt.Icon(pair.Key)), Label = pair.Key.ToTranslate(), Value = $"{pair.Value:0}%", Color = ShellColors.Text, Action = empire == null ? null : () => Go(Base) })
            .ToList(), LM.Get("label_none"));
    }

    private static Color32 Html(string html) => ColorUtility.TryParseHtmlString(html, out Color color) ? color : ShellColors.Text;

    // ───────── 设定：理念、名字、所需特质、存档 ─────────
    private void DrawSetup(Pane page)
    {
        float top = Head(page), height = page.H - top;
        // 本朝堂能选的理念各一格(古代：本文化线的学说，按科技出现；政党时代：已传入的近代理念)；不能选的置灰、悬停看原因。
        // 改了按新理念重设诉求与阶层亲疏(见 FactionEditor.ChangeIdeology)
        var options = FactionEditor.Options(_kingdom, _faction);
        bool modern = options.Count > 0 && !IdeologyFamilies.IsAncient(options[0].ideology);
        Pane card = page.Card(0f, top, 650f, height, LM.Get(modern ? "faction_ideology_modern" : "faction_ideology_ancient"), "open_book",
            modern ? null : LM.Get("faction_ideology_modern_short"));
        card.Hit(0f, -40f, card.W, 34f, null, LM.Get("faction_ideology_pick"), LM.Get("faction_ideology_pick_note") + (modern ? "" : "\n" + LM.Get("faction_ideology_modern_later")));
        const int columns = 5;
        const float tall = 104f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (options.Count + columns - 1) / columns * tall, "faction_ideologies");
        float width = (list.W - 6f * (columns - 1)) / columns;
        string culture = FactionEditor.CultureOf(_kingdom);
        PartyIdeology current = PartySystem.LeaningOf(_faction);
        for (int i = 0; i < options.Count; i++)
        {
            (PartyIdeology ideology, string reason) = options[i];
            string name = PartySystem.GetIdeologyName(ideology, culture);
            list.Tile(i % columns * (width + 6f), i / columns * tall, width, tall - 6f, ShellArt.Emblem(ideology, culture), name, on: ideology == current, enabled: reason == null,
                action: ideology == current ? null : () => PickIdeology(ideology, name), body: reason == null ? DoctrineTip(ideology, culture) : LM.Get(reason), iconSize: 52f);
        }

        const float x = 658f;
        float side = page.W - x;
        Pane naming = page.Card(x, top, side, 140f, LM.Get("faction_naming_label"), "brush", null, true);
        naming.Input(0f, 0f, naming.W, 34f, _faction.Name, null, ChangeFactionName);
        float third = (naming.W - 12f) / 3f;
        (int mode, string key)[] modes =
        {
            (FactionEditor.NameCustom, "faction_naming_custom"), (FactionEditor.NameDefault, "faction_naming_default"), (FactionEditor.NameLeader, "faction_naming_leader")
        };
        for (int i = 0; i < modes.Length; i++)
        {
            (int mode, string key) = modes[i];
            naming.Button(LM.Get(key), i * (third + 6f), 44f, third, 32f, () =>
            {
                FactionEditor.SetNameMode(_kingdom, _faction, mode);
                if (mode == FactionEditor.NameLeader && FactionEditor.LeaderName(_faction) == null) WorldTip.showNow(LM.Get("faction_naming_no_leader"), false, "top", 2.5f);
                AfterFactionChanged();
            }, _faction.NameMode != mode, true, LM.Get(key), LM.Get(key + "_description"));
        }

        // 所需特质：点 × 去掉，＋ 另选
        float middle = height - 148f - 188f;
        List<string> traits = _faction.RequiredTraits ?? new List<string>();
        Pane need = page.Card(x, top + 148f, side, middle, LM.Get("faction_required_traits"), "bulb", traits.Count.ToString());
        Pane grid = need.Scroll(0f, 0f, need.W, need.H - 42f, (traits.Count + 2) / 3 * 78f, "faction_traits");
        float box = (grid.W - 12f) / 3f;
        for (int i = 0; i < traits.Count; i++)
        {
            string id = traits[i];
            ActorTrait trait = AssetManager.traits.get(id);
            if (trait == null) continue;
            Pane cell = grid.Cell(i % 3 * (box + 6f), i / 3 * 78f, box, 72f);
            cell.Picture(SpriteTextureLoader.getSprite(trait.path_icon), (box - 36f) / 2f, 7f, 36f, 36f);
            cell.Text(trait.getTranslatedName(), 2f, 46f, box - 4f, 20f, ShellColors.Text, 13f, TextAnchor.MiddleCenter);
            cell.Square(box - 28f, 2f, "×", () =>
            {
                _faction.RequiredTraits.Remove(id);
                Refresh();
            });
        }
        float pair = (need.W - 6f) / 2f;
        need.Button(LM.Get("faction_trait_add"), 0f, need.H - 34f, pair, 34f, () => ScrollWindow.showWindow(nameof(TraitsSelectWindow)));
        need.Button(LM.Get("faction_trait_recover"), pair + 6f, need.H - 34f, pair, 34f, () =>
        {
            _faction.RecoverTrait();
            Refresh();
        }, true, true, LM.Get("recover_trait"), LM.Get("recover_trait_description"));

        Pane store = page.Card(x, page.H - 180f, side, 180f, LM.Get("save_faction_setting"), "list");
        store.Line(0f, 0f, store.W - 52f, "seal", LM.Get("save_into_current_title"), "");
        store.Toggle(store.W - 46f, 3f, _intoRegime, () =>
        {
            _intoRegime = !_intoRegime;
            Refresh();
        }, LM.Get("save_into_current_title"), LM.Get("save_into_current_title_description"));
        store.Button(LM.Get("faction_store"), 0f, store.H - 74f, store.W, 34f, SaveToLibrary, false, true, LM.Get("save_faction"), LM.Get("save_faction_description"));
        store.Button(LM.Get("recover_tfaction"), 0f, store.H - 34f, store.W, 34f, () =>
        {
            _faction.TemporaryFactionTypesRecord = _faction.IsParty && _faction.TemporaryFactionTypesRecord != null
                ? _faction.TemporaryFactionTypesRecord
                : new List<TemporaryFactionType>(_faction.TemporaryFactionTypes ?? new List<TemporaryFactionType>());
            _faction.TemporaryFactions = _faction.ConvertToObjectFromFactionType();
            Go(Claims);
        }, true, true, LM.Get("recover_tfaction"), LM.Get("recover_tfaction_description"));
    }

    private void SaveToLibrary()
    {
        FactionManager.Config.PlayerFactions.Add(_faction.DeepClone());
        if (_intoRegime && _kingdom?.GetRegime() is { } regime)
            FactionManager.Config.PlayerRegimeFactions[regime.type] = regime.GetPlayerFactions().Select(faction => faction.DeepClone()).ToList();
        ActionLibrary.showWhisperTip(FactionManager.Save() ? "save_success" : "save_failed");
    }

    private void PickIdeology(PartyIdeology ideology, string name)
    {
        if (!FactionEditor.ChangeIdeology(_kingdom, _faction, ideology, out string why))
        {
            if (why != null) WorldTip.showNow(LM.Get(why), false, "top", 2.5f);
            return;
        }
        WorldTip.showNow(string.Format(LM.Get("faction_ideology_changed"), _faction.Name, name), false, "top", 2.5f);
        _claim = null;
        AfterFactionChanged();
    }

    // 改名：空的不改；手改了名字，起名方式记为自定，以后不再自动改(见 FactionEditor)
    private void ChangeFactionName(string value)
    {
        string name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name == _faction.Name) return;
        FactionEditor.Rename(_faction, name);
        AfterFactionChanged();
    }

    // 理念、名字改了：帝国主页的派系格局跟着换
    private void AfterFactionChanged()
    {
        UIHelper.RefreshFactionSpace(_kingdom);
        Refresh();
    }

    // 悬停一格理念：本文化的说法("属骑士派")与说明
    internal static string DoctrineTip(PartyIdeology ideology, string culture)
    {
        string leaning = IdeologyFamilies.FactionLeaning(ideology, culture);
        string description = IdeologyFamilies.IsAncient(ideology) ? CultureDoctrines.Description(ideology, culture) : "";
        return string.IsNullOrEmpty(description) ? leaning : $"{leaning}\n{description}";
    }
}
