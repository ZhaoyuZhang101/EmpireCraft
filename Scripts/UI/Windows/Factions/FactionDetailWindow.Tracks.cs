using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 派系窗口「制度」「科技」两页：改革线与革新线和朝议并行(每国各同时一项)，不占奏议位。
// 制度三签：推行本派倾向的节点、回退本派反对的制度、各节点立场(点一项改倾向)
public partial class FactionDetailWindow
{
    private int _instTab;

    private InstitutionRealm CurrentRealm()
    {
        Empire empire = CurrentEmpire;
        if (empire?.CoreKingdom != null && !empire.isRekt()) return InstitutionRealm.Of(empire);
        return _kingdom != null && !_kingdom.isRekt() ? InstitutionRealm.Of(_kingdom) : null;
    }

    // 改革线上眼下是什么：空着，或"推行/回退某制 进度 · 某派倡议"
    private static string TrackText(InstitutionRealm realm)
    {
        InstitutionReformState reform = realm?.State?.active_reform;
        if (reform == null) return LM.Get("faction_inst_track_idle");
        FixedFaction sponsor = InstitutionSystem.GetReformSponsor(realm, reform);
        return string.Format(LM.Get("faction_inst_track_value"), InstitutionSystem.ReformName(reform, realm.Culture), Mathf.RoundToInt(reform.progress),
            sponsor?.Name ?? LM.Get("institution_reform_origin_ruler"));
    }

    // 一项推行/回退的读数：支持、反对、发起所需、祖制阻力，常规能否发起、能否强推、发不起的缘由
    private sealed class InstEval
    {
        public InstitutionNodeConfig Node;
        public bool Revert;
        public float Support, Opposition, Needed, Tradition;
        public bool Normal, Forced;
        public string Reason = "";
    }

    private static InstEval Evaluate(InstitutionRealm realm, InstitutionNodeConfig node, bool revert, Dictionary<SocialClass, float> shares)
    {
        var eval = new InstEval { Node = node, Revert = revert };
        if (realm == null || node == null) return eval;
        if (revert)
        {
            InstitutionSystem.RevertBalanceView view = InstitutionSystem.RevertBalance(realm, node, shares);
            (eval.Support, eval.Opposition, eval.Needed, eval.Tradition) = (view.Support, view.Opposition, view.Needed, view.Tradition);
            eval.Normal = InstitutionSystem.CanStartRevert(realm, node, out eval.Reason, false, view);
            eval.Forced = !eval.Normal && InstitutionSystem.CanStartRevert(realm, node, out _, true, view);
        }
        else
        {
            InstitutionPoliticalBalance balance = InstitutionSystem.CalculatePoliticalBalance(realm, node, shares);
            (eval.Support, eval.Opposition, eval.Needed) = (balance.Support, balance.Opposition, balance.Opposition);
            eval.Normal = InstitutionSystem.CanStartReform(realm, node, out eval.Reason, false, balance);
            eval.Forced = !eval.Normal && InstitutionSystem.CanStartReform(realm, node, out _, true, balance);
        }
        return eval;
    }

    private static (string text, Color32 color) InstState(InstitutionRealm realm, InstEval eval)
    {
        InstitutionReformState active = realm.State?.active_reform;
        if (active != null && active.node_id == eval.Node.id && active.revert == eval.Revert)
            return (string.Format(LM.Get(eval.Revert ? "faction_inst_state_reverting" : "faction_inst_state_reforming"), Mathf.RoundToInt(active.progress)), ShellColors.Cyan);
        if (active != null) return (LM.Get("faction_inst_state_busy"), ShellColors.Muted);
        if (eval.Normal) return (LM.Get("faction_inst_state_ready"), ShellColors.Gold);
        if (eval.Revert) return (LM.Get("faction_inst_state_resisted"), ShellColors.Orange);
        return (LM.Get(eval.Forced ? "faction_inst_state_forceable" : "faction_inst_state_blocked"), ShellColors.Orange);
    }

    private void DrawInstitution(Pane page)
    {
        InstitutionRealm realm = CurrentRealm();
        float top = Head(page, new[] { 0, 1, 2 }.Select(tab => (LM.Get("faction_inst_tab_" + tab), tab == _instTab, (UnityAction)(() =>
        {
            _instTab = tab;
            Refresh();
        }))).ToArray());
        if (realm == null)
        {
            page.Card(0f, top, page.W, page.H - top).Empty("bamboo", LM.Get("label_none"));
            return;
        }
        if (_instTab == 2) DrawStances(page, top, realm);
        else DrawInstitutionDetail(page, top, realm, _instTab == 1);
    }

    // ───────── 制度、科技共用的版面 ─────────
    // 上：图标、名字、状态、几格数；中：三环、为何要它、谁得谁失；下：赞成的、反对的、处置
    private sealed class Track
    {
        public Sprite Icon;
        public string Name, State, Reason, Line, Description;
        public Color32 StateColor;
        public (string icon, string label, string value, Color32 color)[] Metrics;
        public string ScaleTitle, ScaleTip;
        public (float value, Color32 color, string name, string text, string tip)[] Rings;
        public List<Row> Why, Classes, For, Against;
        public string ForTotal, AgainstTotal;
        public (string text, bool on, UnityAction action) Pin;
        public List<(string text, bool quiet, bool open, UnityAction action)> Buttons;
        public string Rule;
        public List<Row> Past;
    }

    private void DrawTrack(Pane page, float top, Track track)
    {
        const float upper = 150f, middle = 222f;
        float third = (page.W - 16f) / 3f, y = top + upper + 8f, low = y + middle + 8f, rest = page.H - low;
        Pane card = page.Card(0f, top, page.W, upper, track.Name, track.Icon, track.State, true);
        float width = (card.W - 6f * (track.Metrics.Length - 1)) / track.Metrics.Length;
        for (int i = 0; i < track.Metrics.Length; i++)
            card.Stat(i * (width + 6f), 0f, width, 52f, track.Metrics[i].icon, track.Metrics[i].label, track.Metrics[i].value, track.Metrics[i].color);
        card.Text(track.Reason ?? track.Line, 0f, 60f, card.W, 26f, track.Reason != null ? ShellColors.Orange : ShellColors.Muted, 14f);
        card.Hit(0f, 60f, card.W, 26f, null, track.Name, (track.Reason == null ? "" : track.Line + "\n") + track.Description);

        Pane scale = page.Card(0f, y, third, middle, track.ScaleTitle, "sentencing");
        scale.Hit(0f, -40f, scale.W, 34f, null, track.ScaleTitle, track.ScaleTip);
        float gap = (scale.W - 300f) / 2f;
        for (int i = 0; i < track.Rings.Length; i++)
            Ring(scale, i * (100f + gap), 14f, track.Rings[i].value, track.Rings[i].color, track.Rings[i].name, track.Rings[i].text, track.Rings[i].tip);
        Rows(page.Card(third + 8f, y, third, middle, LM.Get("faction_card_claim_why"), "bulb"), "track_why", track.Why, LM.Get("stance_reason_indifferent"));
        Rows(page.Card(2f * (third + 8f), y, third, middle, LM.Get("faction_card_claim_interests"), "houses"), "track_classes", track.Classes, LM.Get("faction_claim_no_interests"));

        Rows(page.Card(0f, low, third, rest, LM.Get("faction_inst_side_for"), "flag", track.ForTotal), "track_for", track.For, LM.Get("label_none"));
        Rows(page.Card(third + 8f, low, third, rest, LM.Get("faction_inst_side_against"), "broken_chain", track.AgainstTotal), "track_against", track.Against, LM.Get("label_none"));
        Pane act = page.Card(2f * (third + 8f), low, third, rest, LM.Get("faction_card_claim_actions"), "seal");
        act.Line(0f, 0f, act.W - 52f, "token", track.Pin.text, "");
        act.Toggle(act.W - 46f, 3f, track.Pin.on, track.Pin.action, track.Pin.text);
        int lines = (track.Buttons.Count + 1) / 2;
        float buttons = act.H - lines * 40f + 4f, half = (act.W - 6f) / 2f;
        for (int i = 0; i < track.Buttons.Count; i++)
        {
            bool wide = i == track.Buttons.Count - 1 && i % 2 == 0;
            act.Button(track.Buttons[i].text, i % 2 * (half + 6f), buttons + i / 2 * 40f, wide ? act.W : half, 36f, track.Buttons[i].action, track.Buttons[i].quiet, track.Buttons[i].open, size: 15f);
        }
        if (track.Past != null) Rows(act, "track_past", track.Past, LM.Get("faction_tech_history_none"), 36f, buttons - 44f);
        else if (track.Rule != null) act.Text(track.Rule, 0f, 38f, act.W, buttons - 46f, ShellColors.Orange, 14f, TextAnchor.UpperLeft, true);
        if (track.Rule != null && track.Past != null) act.Hit(0f, -40f, act.W, 34f, null, LM.Get("faction_card_claim_actions"), track.Rule);
    }

    // ───────── 制度：推行、回退 ─────────
    private void DrawInstitutionDetail(Pane page, float top, InstitutionRealm realm, bool revert)
    {
        string culture = realm.Culture;
        InstitutionNodeConfig node = revert ? InstitutionSystem.RevertTarget(realm, _faction) : InstitutionSystem.PreferredNode(realm, _faction);
        if (node == null)
        {
            Pane none = page.Card(0f, top, page.W, page.H - top);
            none.Empty("bamboo", LM.Get(revert ? "faction_inst_revert_none" : "faction_inst_push_none"));
            none.Text(LM.Get(revert ? "faction_inst_revert_none_hint" : "faction_inst_push_none_hint"), 100f, none.H / 2f + 48f, none.W - 200f, 60f, ShellColors.Locked, 14f,
                TextAnchor.UpperCenter, true);
            return;
        }
        // 阶层构成要扫全人口：这一页只扫一遍
        Dictionary<SocialClass, float> shares = InstitutionSystem.BuildClassShares(realm);
        InstEval eval = Evaluate(realm, node, revert, shares);
        (string state, Color32 color) = InstState(realm, eval);
        float weight = revert ? node.politics.oppose_factions[_faction.Type] : node.politics.support_factions[_faction.Type];
        int years = InstitutionSystem.GetReformEnvironment(realm, node).EffectiveMinimumYears;
        if (revert) years = Math.Max(2, years * 2);
        bool pinned = revert ? _faction.RevertInstitution == node.id : _faction.PreferredInstitution == node.id, enough = eval.Support >= eval.Needed;

        var why = new List<Row>
        {
            new() { Icon = ShellArt.Icon("sentencing"), Label = LM.Get(revert ? "faction_inst_why_oppose" : "faction_inst_why_support"), Value = $"{weight:0.##}", Color = Good(!revert) },
            new() { Icon = ShellArt.Icon("token"), Label = LM.Get("faction_inst_why_source"), Value = LM.Get(pinned ? "faction_inst_pinned" : "faction_inst_auto"), Color = ShellColors.Text }
        };
        if (revert)
        {
            why.Add(new Row { Icon = ShellArt.Icon("ding"), Label = LM.Get("faction_inst_why_tradition"), Value = $"+{eval.Tradition:0}", Color = ShellColors.Red });
            why.Add(new Row { Icon = ShellArt.Icon("people"), Label = LM.Get("faction_inst_why_supporters"), Value = "×1.5", Color = ShellColors.Red });
        }

        // 支持的一方 | 反对的一方：各阶层、各派系各出了多少(与天平同一套算法)，算不进具体哪家的(时代潮流、世家、祖制)单列
        var nodeFor = new List<(Sprite icon, string name, float value)>();
        var nodeAgainst = new List<(Sprite icon, string name, float value)>();
        foreach (KeyValuePair<SocialClass, float> pair in node.politics.support_classes)
            nodeFor.Add((ShellArt.Icon(IssueArt.Icon(pair.Key)), pair.Key.ToTranslate(), InstitutionSystem.GetClassContribution(realm, pair.Key, pair.Value, shares)));
        foreach (KeyValuePair<SocialClass, float> pair in node.politics.oppose_classes)
            nodeAgainst.Add((ShellArt.Icon(IssueArt.Icon(pair.Key)), pair.Key.ToTranslate(), InstitutionSystem.GetClassContribution(realm, pair.Key, pair.Value, shares)));
        Kingdom core = realm.Core;
        foreach (FixedFaction faction in core?.GetRegime()?.GetPlayerFactions() ?? new List<FixedFaction>())
        {
            if (faction == null) continue;
            float share = core.GetFactionRatioValue(faction) / 100f;
            if (node.politics.support_factions.TryGetValue(faction.Type, out float plus)) nodeFor.Add((ShellArt.Emblem(faction, core), faction.Name, share * plus * 100f));
            if (node.politics.oppose_factions.TryGetValue(faction.Type, out float minus)) nodeAgainst.Add((ShellArt.Emblem(faction, core), faction.Name, share * minus * 100f));
        }
        List<(Sprite icon, string name, float value)> pro = revert ? nodeAgainst : nodeFor;
        List<(Sprite icon, string name, float value)> con = revert ? nodeFor.Select(item => (item.icon, item.name, item.value * 1.5f)).ToList() : nodeAgainst;
        Sprite old = ShellArt.Icon("ding"), tide = ShellArt.Icon("water_wheel");
        if (revert && eval.Tradition > 0f) con.Add((old, LM.Get("faction_inst_tradition_row"), eval.Tradition));
        float restPro = eval.Support - pro.Sum(item => item.value), restCon = eval.Opposition - con.Sum(item => item.value);
        if (restPro >= 0.5f) pro.Add((tide, LM.Get(revert ? "faction_inst_rest" : "faction_inst_trend_row"), restPro));
        if (restCon >= 0.5f) con.Add((tide, LM.Get(revert ? "faction_inst_trend_row" : "faction_inst_rest"), restCon));
        List<Row> Side(List<(Sprite icon, string name, float value)> list, Color32 tone, float total) => list.Where(item => item.value >= 0.05f).OrderByDescending(item => item.value)
            .Select(item => new Row { Icon = item.icon, Label = item.name, Value = $"{item.value:0.#}", Share = item.value / Mathf.Max(1f, total), Color = tone }).ToList();

        var buttons = new List<(string, bool, bool, UnityAction)>
        {
            (LM.Get("faction_inst_change_lean"), true, true, () =>
            {
                _instTab = 2;
                Refresh();
            }),
            (LM.Get(revert ? eval.Forced ? "faction_inst_start_revert_force" : "faction_inst_start_revert" : eval.Forced ? "faction_inst_start_push_force" : "faction_inst_start_push"),
                false, eval.Normal || eval.Forced, () =>
                {
                    bool started = revert ? InstitutionSystem.StartRevert(realm, node.id, eval.Forced, _faction.GetID())
                        : InstitutionSystem.StartReform(realm, node.id, eval.Forced, _faction.GetID());
                    if (started) Refresh();
                })
        };
        InstitutionReformState active = realm.State?.active_reform;
        if (active != null && active.node_id == node.id && active.revert == revert)
        {
            buttons.Add((LM.Get("faction_force_progress"), true, true, () =>
            {
                InstitutionSystem.GodAdvanceReform(realm, InstitutionSystem.GodReformStep, false);
                Refresh();
            }));
            buttons.Add((LM.Get(revert ? "faction_force_revert_finish" : "faction_force_reform_finish"), false, true, () =>
            {
                InstitutionSystem.GodAdvanceReform(realm, 0f, true);
                Refresh();
            }));
        }
        DrawTrack(page, top, new Track
        {
            Icon = NodeIcons.Institution(node.id, node.branch), Name = string.Format(LM.Get(revert ? "faction_inst_revert_name" : "faction_inst_push_name"), InstitutionSystem.GetNodeName(node, culture)),
            State = state, StateColor = color, Reason = active != null || eval.Normal || string.IsNullOrEmpty(eval.Reason) ? null : LM.Has(eval.Reason) ? LM.Get(eval.Reason) : eval.Reason,
            Line = LM.Get("faction_inst_track") + " · " + TrackText(realm), Description = InstitutionSystem.GetNodeDescription(node, culture),
            Metrics = new[]
            {
                ("sentencing", LM.Get("faction_inst_weight"), $"{weight:0.##}", ShellColors.Gold), ("people", LM.Get("faction_inst_balance"), $"{eval.Support:0} / {eval.Opposition:0}", Good(enough)),
                ("token", LM.Get("faction_inst_needed"), $"{eval.Needed:0}", ShellColors.Text), ("calendar", LM.Get("faction_inst_years"), string.Format(LM.Get("faction_inst_years_value"), years), ShellColors.Text)
            },
            ScaleTitle = LM.Get(revert ? "faction_card_inst_scale_revert" : "faction_card_inst_scale"), ScaleTip = LM.Get(revert ? "faction_inst_scale_hint_revert" : "faction_inst_scale_hint"),
            Rings = new[]
            {
                (eval.Support / 100f, ShellColors.For, LM.Get("faction_inst_gate_support"), $"{eval.Support:0}", (string)null),
                (eval.Opposition / 100f, ShellColors.Against, LM.Get("faction_inst_gate_opposition"), $"{eval.Opposition:0}", revert ? string.Format(LM.Get("faction_inst_gate_tradition"), eval.Tradition) : null),
                (eval.Needed <= 0f ? 1f : Mathf.Clamp01(eval.Support / eval.Needed), enough ? ShellColors.For : ShellColors.RingOn, LM.Get("faction_inst_gate_rule"), $"{eval.Needed:0}",
                    LM.Get(revert ? "faction_inst_rule_revert" : "faction_inst_rule_push"))
            },
            Why = why, Classes = ClassRows(node.politics.support_classes.Select(pair => (pair.Key, revert ? -pair.Value : pair.Value))
                .Concat(node.politics.oppose_classes.Select(pair => (pair.Key, revert ? pair.Value : -pair.Value))), 1f),
            For = Side(pro, ShellColors.For, eval.Support), Against = Side(con, ShellColors.Against, eval.Opposition), ForTotal = $"{eval.Support:0}", AgainstTotal = $"{eval.Opposition:0}",
            Pin = (LM.Get(revert ? "faction_inst_pin_revert" : "faction_inst_pin_push"), pinned, () =>
            {
                if (revert) _faction.RevertInstitution = pinned ? "" : node.id;
                else _faction.PreferredInstitution = pinned ? "" : node.id;
                Refresh();
            }),
            Buttons = buttons, Rule = revert ? LM.Get("faction_inst_revert_warning") : null
        });
    }

    // ───────── 制度：各节点立场 ─────────
    // 支持一栏点一项定为本派倾向(再点取消)；反对一栏点已施行、可回退的一项定为回退目标
    private void DrawStances(Pane page, float top, InstitutionRealm realm)
    {
        Empire empire = CurrentEmpire;
        string culture = realm.Culture;
        (List<InstitutionNodeConfig> supports, List<InstitutionNodeConfig> opposes) = InstitutionSystem.GetFactionInstitutionStance(culture, _faction.Type);
        Dictionary<string, InstitutionNodeView> views = empire == null ? new Dictionary<string, InstitutionNodeView>()
            : InstitutionSystem.BuildLineView(empire).ToDictionary(view => view.Node.id, view => view);
        InstitutionNodeConfig preferred = InstitutionSystem.PreferredNode(realm, _faction), target = InstitutionSystem.RevertTarget(realm, _faction);
        InstitutionReformState active = realm.State?.active_reform;
        const float upper = 128f;
        Pane lean = page.Card(0f, top, 490f, upper, LM.Get("faction_card_inst_lean"), "token");
        string Named(InstitutionNodeConfig node, bool pinned) => node == null ? LM.Get("label_none")
            : InstitutionSystem.GetNodeName(node, culture) + " · " + LM.Get(pinned ? "faction_inst_pinned" : "faction_inst_auto");
        lean.Line(0f, 2f, lean.W, "flag", LM.Get("faction_inst_lean_push"), Named(preferred, preferred != null && _faction.PreferredInstitution == preferred.id), preferred == null ? ShellColors.Muted : ShellColors.Gold);
        lean.Line(0f, 36f, lean.W, "broken_chain", LM.Get("faction_inst_lean_revert"), Named(target, target != null && _faction.RevertInstitution == target.id), target == null ? ShellColors.Muted : ShellColors.Red);
        lean.Hit(0f, -40f, lean.W, 34f, null, LM.Get("faction_card_inst_lean"), LM.Get("faction_inst_lean_hint"));
        Pane reform = page.Card(498f, top, page.W - 498f, upper, LM.Get("faction_card_reform"), "bamboo", active == null ? null : InstitutionSystem.ReformName(active, culture));
        if (active == null) reform.Text(LM.Get("faction_inst_track_idle"), 0f, 0f, reform.W, reform.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
        else
        {
            InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(active.node_id);
            string role = LM.Get(InstitutionSystem.GetReformSponsor(realm, active) == _faction ? "institution_faction_role_sponsor"
                : node?.politics.support_factions.ContainsKey(_faction.Type) == true ? "institution_faction_role_supporter"
                : node?.politics.oppose_factions.ContainsKey(_faction.Type) == true ? "institution_faction_role_opponent" : "institution_faction_role_neutral");
            float width = (reform.W - 12f) / 3f, tall = Mathf.Min(58f, reform.H);
            reform.Stat(0f, 6f, width, tall, "party_affairs", LM.Get("faction_reform_role"), role, ShellColors.Gold);
            reform.Stat(width + 6f, 6f, width, tall, "calendar", LM.Get("faction_reform_progress"), $"{active.progress:0.#}%", ShellColors.Cyan);
            reform.Stat(2f * (width + 6f), 6f, width, tall, "heat_flag", LM.Get("faction_reform_radical"), $"{active.radicalism:0}%", ShellColors.Orange);
        }
        float low = top + upper + 8f, half = (page.W - 8f) / 2f;
        StanceColumn(page.Card(0f, low, half, page.H - low, LM.Get("institution_faction_supports"), "flag", (supports?.Count ?? 0).ToString()), supports, views, false, preferred, target, culture);
        StanceColumn(page.Card(half + 8f, low, half, page.H - low, LM.Get("institution_faction_opposes"), "broken_chain", (opposes?.Count ?? 0).ToString()), opposes, views, true, preferred, target, culture);
    }

    private void StanceColumn(Pane card, List<InstitutionNodeConfig> nodes, Dictionary<string, InstitutionNodeView> views, bool opposes, InstitutionNodeConfig preferred,
        InstitutionNodeConfig target, string culture)
    {
        nodes ??= new List<InstitutionNodeConfig>();
        if (nodes.Count == 0)
        {
            card.Empty("bamboo", LM.Get("institution_faction_no_stance"));
            return;
        }
        const float step = 42f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, nodes.Count * step, "faction_stances:" + opposes);
        for (int i = 0; i < nodes.Count; i++)
        {
            InstitutionNodeConfig node = nodes[i];
            InstitutionNodeStatus status = views.TryGetValue(node.id, out InstitutionNodeView view) ? view.Status : InstitutionNodeStatus.Locked;
            string value = LM.Get(status switch
            {
                InstitutionNodeStatus.Enacted => "institution_status_enacted",
                InstitutionNodeStatus.Reforming => "institution_status_reforming",
                InstitutionNodeStatus.Available => "institution_status_available",
                InstitutionNodeStatus.Forceable => "institution_status_force_available",
                InstitutionNodeStatus.Superseded => "institution_status_superseded",
                _ => "institution_status_locked"
            });
            Color32 color = status == InstitutionNodeStatus.Enacted ? ShellColors.Green : status == InstitutionNodeStatus.Reforming ? ShellColors.Cyan
                : status is InstitutionNodeStatus.Available or InstitutionNodeStatus.Forceable ? ShellColors.Gold : ShellColors.Muted;
            UnityAction action = null;
            bool marked = false;
            if (!opposes && status is not (InstitutionNodeStatus.Enacted or InstitutionNodeStatus.Absorbed or InstitutionNodeStatus.Superseded))
            {
                marked = node == preferred;
                if (marked) (value, color) = (LM.Get("faction_inst_mark_push"), ShellColors.Gold);
                action = () =>
                {
                    _faction.PreferredInstitution = _faction.PreferredInstitution == node.id ? "" : node.id;
                    Refresh();
                };
            }
            else if (opposes && InstitutionSystem.IsRevertable(culture, node, out _))
            {
                marked = node == target;
                if (marked) (value, color) = (LM.Get("faction_inst_mark_revert"), ShellColors.Red);
                action = () =>
                {
                    _faction.RevertInstitution = _faction.RevertInstitution == node.id ? "" : node.id;
                    Refresh();
                };
            }
            Pane row = list.Cell(0f, i * step, list.W, step - 6f, marked);
            row.Picture(NodeIcons.Institution(node.id, node.branch), 6f, 4f, 28f, 28f, action == null && status != InstitutionNodeStatus.Enacted);
            row.Text(InstitutionSystem.GetNodeName(node, view?.Culture ?? culture), 42f, 0f, list.W - 180f, step - 6f);
            row.Text(value, list.W - 134f, 0f, 126f, step - 6f, color, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, list.W, step - 6f, action, InstitutionSystem.GetNodeName(node, view?.Culture ?? culture), InstitutionSystem.GetNodeDescription(node, culture));
        }
    }

    // ───────── 科技革新(见 TechDriveSystem) ─────────
    // 革新线上眼下是什么：空着，或"某科技 进度 · 某派倡议 · 第几年"
    private static string DriveText(Empire empire)
    {
        TechDriveState drive = empire?.data?.tech_drive;
        if (drive == null) return LM.Get("faction_tech_track_idle");
        string culture = TechDriveSystem.CultureOf(empire);
        return string.Format(LM.Get("faction_tech_track_value"), TechnologySystem.GetTechName(drive.tech_id, culture), Mathf.RoundToInt(TechPercent(culture, drive.tech_id)), drive.sponsor_name,
            Math.Max(1, Date.getYearsSince(drive.started) + 1));
    }

    private static float TechPercent(string culture, string techId)
    {
        if (culture == null || !TechnologySystem.TryGetTech(techId, out TechNodeConfig tech)) return 0f;
        float cost = TechnologySystem.GetCost(culture, tech);
        return cost <= 0f ? 0f : Mathf.Clamp01(TechnologySystem.GetProgress(culture, tech.id) / cost) * 100f;
    }

    // 本派眼下要讲的那一项：本派倡议、正在办的；否则本派倾向的
    private TechNodeConfig TechFor(Empire empire)
    {
        TechDriveState drive = empire?.data?.tech_drive;
        if (drive != null && drive.sponsor_faction_id == _faction.GetID() && TechnologySystem.TryGetTech(drive.tech_id, out TechNodeConfig running)) return running;
        return TechDriveSystem.PreferredTech(empire, _faction);
    }

    private static (string text, Color32 color) TechState(Empire empire, TechNodeConfig tech, string blocker)
    {
        TechDriveState drive = empire.data.tech_drive;
        if (drive != null && drive.tech_id == tech.id)
            return (string.Format(LM.Get("faction_tech_state_running"), Mathf.RoundToInt(TechPercent(TechDriveSystem.CultureOf(empire), tech.id))), ShellColors.Cyan);
        if (drive != null) return (LM.Get("faction_tech_state_busy"), ShellColors.Muted);
        return blocker switch
        {
            null => (LM.Get("faction_inst_state_ready"), ShellColors.Gold),
            "tech_drive_opposed" => (LM.Get("faction_tech_state_opposed"), ShellColors.Orange),
            "tech_drive_no_funds" => (LM.Get("faction_tech_state_no_funds"), ShellColors.Orange),
            _ => (LM.Get("faction_inst_state_blocked"), ShellColors.Orange)
        };
    }

    private static bool TechTrackOn(Empire empire)
    {
        string culture = TechDriveSystem.CultureOf(empire);
        return culture != null && TechnologySystem.IsActiveFor(culture);
    }

    private static List<Row> TechPast(Empire empire, string sponsor = null)
    {
        string culture = TechDriveSystem.CultureOf(empire);
        return (empire?.data?.tech_drive_history ?? new List<TechDriveRecord>()).Where(record => sponsor == null || record.sponsor_name == sponsor).Select(record => new Row
        {
            Icon = NodeIcons.Tech(record.tech_id, TechnologySystem.TryGetTech(record.tech_id, out TechNodeConfig tech) ? tech.branch : null),
            Label = TechnologySystem.GetTechName(record.tech_id, culture), Value = LM.Get("faction_tech_outcome_" + record.outcome), Tip = record.sponsor_name,
            Color = record.outcome == "done" ? ShellColors.Green : record.outcome == "stopped" ? ShellColors.Muted : ShellColors.Red
        }).ToList();
    }

    private void DrawTech(Pane page)
    {
        Empire empire = CurrentEmpire;
        float top = Head(page);
        TechNodeConfig tech = empire?.CoreKingdom == null || !TechTrackOn(empire) ? null : TechFor(empire);
        if (tech == null)
        {
            Pane none = page.Card(0f, top, 650f, page.H - top);
            none.Empty("compass", LM.Get("faction_tech_none"));
            none.Text(LM.Get("faction_tech_none_hint"), 60f, none.H / 2f + 48f, none.W - 120f, 60f, ShellColors.Locked, 14f, TextAnchor.UpperCenter, true);
            Rows(page.Card(658f, top, page.W - 658f, page.H - top, LM.Get("faction_card_tech_history"), "tablet"), "track_past", empire == null ? new List<Row>() : TechPast(empire),
                LM.Get("faction_tech_history_none"));
            return;
        }
        string culture = TechDriveSystem.CultureOf(empire);
        TechDriveSystem.DriveOutlook outlook = TechDriveSystem.Outlook(empire, tech.id, _faction);
        string blocker = TechDriveSystem.CannotStart(empire, _faction, tech.id, false, outlook);
        (string state, Color32 color) = TechState(empire, tech, blocker);
        bool running = empire.data.tech_drive?.tech_id == tech.id, backed = outlook.Support >= outlook.Opposition, funded = outlook.Funds >= outlook.YearlyCost;
        float stance = TechDriveSystem.Stance(empire, _faction, tech.id);
        List<(string key, string arg, float value)> parts = TechDriveSystem.Explain(empire, _faction, tech.id);
        if (_faction.PreferredTech == tech.id) parts.Insert(0, ("faction_tech_part_pinned", "", 0f));

        string Reason(FixedFaction faction, float value)
        {
            if (faction == _faction) return LM.Get("faction_tech_cause_sponsor");
            (string key, string arg, float value) main = TechDriveSystem.Explain(empire, faction, tech.id)
                .FirstOrDefault(part => Math.Sign(part.value) == Math.Sign(value) || Mathf.Abs(value) < TechDriveSystem.StanceThreshold);
            return main.key == null ? LM.Get("stance_reason_indifferent") : ClaimScalePanel.PartLabel(main);
        }
        // 观望的列在反对一栏后面
        List<Row> Side(bool pro) => outlook.Stances.Where(item => item.stance >= TechDriveSystem.StanceThreshold == pro)
            .OrderByDescending(item => pro || item.stance <= -TechDriveSystem.StanceThreshold).ThenByDescending(item => item.ratio).Select(item => new Row
            {
                Icon = ShellArt.Emblem(item.faction, _kingdom), Label = $"{item.faction.Name}  {Reason(item.faction, item.stance)}", Value = item.ratio + "%",
                Color = pro ? ShellColors.Green : item.stance <= -TechDriveSystem.StanceThreshold ? ShellColors.Red : ShellColors.Muted,
                Tip = $"{Signed(item.stance)} · {Reason(item.faction, item.stance)}"
            }).ToList();

        var buttons = new List<(string, bool, bool, UnityAction)>();
        if (empire.data.tech_drive != null)
            buttons.Add((LM.Get("faction_tech_stop"), true, true, () =>
            {
                TechDriveSystem.Stop(empire, "stopped");
                Refresh();
            }));
        else
        {
            bool forced = blocker == "tech_drive_opposed";
            buttons.Add((LM.Get(forced ? "faction_tech_start_force" : "faction_tech_start"), false, blocker == null || forced, () =>
            {
                if (TechDriveSystem.Start(empire, _faction, tech.id, forced)) Refresh();
            }));
        }
        if (running)
        {
            buttons.Add((LM.Get("faction_force_progress"), true, true, () =>
            {
                TechDriveSystem.GodAdvance(empire, TechDriveSystem.GodStep, false);
                Refresh();
            }));
            buttons.Add((LM.Get("faction_force_tech_finish"), false, true, () =>
            {
                TechDriveSystem.GodAdvance(empire, 0f, true);
                Refresh();
            }));
        }
        bool pinned = _faction.PreferredTech == tech.id;
        DrawTrack(page, top, new Track
        {
            Icon = NodeIcons.Tech(tech.id, tech.branch), Name = string.Format(LM.Get("faction_tech_name"), TechnologySystem.GetTechName(tech.id, culture)), State = state, StateColor = color,
            Reason = blocker == null || empire.data.tech_drive != null ? null : LM.Has(blocker) ? LM.Get(blocker) : blocker, Line = LM.Get("faction_tech_track") + " · " + DriveText(empire),
            Description = $"{TechnologySystem.GetBranchName(tech.branch)} · {LM.Get("faction_tech_category_" + TechDriveSystem.Category(tech.id))} · T{tech.tier}\n{TechnologySystem.GetTechDescription(tech.id, culture)}",
            Metrics = new[]
            {
                ("token", LM.Get("faction_claim_stance"), Signed(stance), stance >= TechDriveSystem.StanceThreshold ? ShellColors.Green : stance <= -TechDriveSystem.StanceThreshold ? ShellColors.Red : ShellColors.Muted),
                ("people", LM.Get("faction_tech_balance"), $"{outlook.Support:0}% / {outlook.Opposition:0}%", Good(backed)),
                ("cash_coins", LM.Get("faction_tech_yearly"), $"{outlook.YearlyCost} / {outlook.Funds}", funded ? ShellColors.Text : ShellColors.Red),
                ("calendar", LM.Get("faction_claim_progress"), $"{TechPercent(culture, tech.id):0}%", running ? ShellColors.Cyan : ShellColors.Text)
            },
            ScaleTitle = LM.Get("faction_card_tech_scale"), ScaleTip = LM.Get("faction_tech_scale_hint"),
            Rings = new[]
            {
                (outlook.Support / 100f, ShellColors.For, LM.Get("faction_tech_gate_support"), $"{outlook.Support:0}%", (string)null),
                (outlook.Opposition / 100f, ShellColors.Against, LM.Get("faction_tech_gate_opposition"), $"{outlook.Opposition:0}%", null),
                (outlook.YearlyCost <= 0 ? 1f : Mathf.Clamp01(outlook.Funds / (float)outlook.YearlyCost), funded ? ShellColors.For : ShellColors.RingOn, LM.Get("faction_tech_gate_funds"),
                    UIHelper.ShortCount((int)outlook.Funds), string.Format(LM.Get("faction_tech_gate_funds_rule"), outlook.YearlyCost))
            },
            Why = parts.Select(part => new Row
            {
                Label = ClaimScalePanel.PartLabel(part), Value = part.key == "faction_tech_part_pinned" ? "★" : Signed(part.value),
                Color = part.key == "faction_tech_part_pinned" ? ShellColors.Gold : Good(part.value >= 0f)
            }).ToList(),
            Classes = ClassRows(TechDriveSystem.ClassEffects(tech.id).Select(pair => (pair.Key, pair.Value)), 1f), For = Side(true), Against = Side(false),
            ForTotal = $"{outlook.Support:0}%", AgainstTotal = $"{outlook.Opposition:0}%",
            Pin = (LM.Get("faction_inst_pin_push"), pinned, () =>
            {
                _faction.PreferredTech = pinned ? "" : tech.id;
                Refresh();
            }),
            Buttons = buttons, Rule = string.Format(LM.Get("faction_tech_rules"), TechDriveSystem.MaxYears), Past = TechPast(empire)
        });
    }
}
