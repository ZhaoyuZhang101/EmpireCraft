using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 帝国主页的"朝局"：当前奏议(五步进度、廷议条、批红者与预估、神力批红按钮) + 各派形势(势力/圣眷/怨望/资本/今年动作) + 朝局纪事
public static class CourtPanel
{
    // 这回画的是哪一国：文字按本朝文化(见 CourtCustoms)——近代照 "<键>_modern"(议案、审议、元首裁决……)，
    // 非华夏的照各文化线或 "<键>_other"(议案、议事、君主裁决、恩宠、不满……)
    [ThreadStatic] private static Empire _words;

    private static string L(string key) => CourtCustoms.Text(key, _words);

    private static readonly Color Pending = new(0.36f, 0.38f, 0.33f);

    public static void Render(AutoVertLayoutGroup parent, Empire empire, float width, Action refresh)
    {
        _words = empire;
        if (parent == null || !CourtSystem.Applies(empire)) return;
        CourtState state = CourtSystem.State(empire);
        List<FixedFaction> factions = CourtSystem.Factions(empire);
        RenderSuccession(parent, empire, state, factions, width, refresh);
        RenderQingyi(parent, empire, state, width, refresh);
        RenderMemorial(parent, empire, state, factions, width, refresh);
        RenderFactions(parent, empire, state, factions, width);
    }

    private static Color FactionColor(FixedFaction faction)
    {
        Color color = faction == null ? Pending : UIHelper.IdeologyColor(PartySystem.LeaningOf(faction));
        color.a = 1f;
        return color;
    }

    #region 议立新君

    // 皇位空缺、群臣议立期间：人选(立亲/立长/立贤/立幼或劝进)、各派拥立与廷议支持、定策者，每位人选一个钦定按钮
    private static void RenderSuccession(AutoVertLayoutGroup parent, Empire empire, CourtState state,
        List<FixedFaction> factions, float width, Action refresh)
    {
        CourtSuccession council = state.succession;
        if (council == null || council.gave_up || council.stage < 0 || council.candidates == null) return;
        float inner = width - 12f;
        string header = string.Format(L(council.outsider ? "court_succession_header_acclaim" : "court_succession_header"),
            L("court_succession_stage_" + council.stage));
        var card = parent.BeginCard(width, L("court_succession_title"), "#E05A4F", header, "ui/icons/iconKings");
        for (int i = 0; i < council.candidates.Count; i++)
        {
            CourtSuccessionCandidate candidate = council.candidates[i];
            bool chosen = council.stage >= 2 && council.chosen == i;
            var row = card.BeginHoriGroup(new Vector2(inner, 12f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
            string name = SuccessionCouncilSystem.Describe(candidate);
            if (chosen) name = name.ColorString("#F3C34A");
            float textWidth = council.stage < 2 ? inner - 40f : inner;
            SimpleText text = row.AddTextIntoHoriLayout(name, true, TextAnchor.MiddleLeft, new Vector2(textWidth, 12f));
            text.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(text);
            if (council.stage < 2)
            {
                int index = i;
                row.AddButtonIntoHoriLayout($"court_succession_god_{i}", L("court_succession_god"), () =>
                {
                    if (SuccessionCouncilSystem.GodChoose(empire, index)) refresh?.Invoke();
                }, size: new Vector2(36f, 11f));
            }
            if (council.stage < 1) continue;
            var backers = factions.Where(faction => council.backing.TryGetValue(faction.GetID(), out int backed) && backed == i)
                .Select(faction => faction.Name.ColorString(pColor: FactionColor(faction))).ToList();
            // 大家族的拥立(见 GentrySystem.BackSuccession)
            if (council.backing.TryGetValue(GentrySystem.GentryBackerKey, out int gentryBacked) && gentryBacked == i)
                backers.Add(GentrySystem.Term("empire_gentry", empire).ColorString("#F3C34A"));
            string line = backers.Count == 0 ? L("court_succession_nobody")
                : string.Format(L("court_succession_backers"), string.Join("、", backers),
                    Mathf.RoundToInt(SuccessionCouncilSystem.Support(council, i)));
            AddLine(card, inner, "    " + line.ColorString("#C8C2B4"), 6);
        }
        (PersonView decider, string role) = council.stage >= 2
            ? (default(PersonView), council.decider_role)
            : SuccessionCouncilSystem.Decider(empire);
        string deciderName = council.stage >= 2 ? council.decider : decider.Name;
        AddLine(card, inner, string.Format(L("court_succession_decider"),
            L("court_succession_decider_" + role), deciderName).ColorString("#8FA0A8"), 6);
    }

    #endregion

    #region 当前奏议

    // 清议(见 QingyiSystem)：士林舆论、待定夺的丁忧死谏(神力代皇帝定)、守制中的官员
    private static void RenderQingyi(AutoVertLayoutGroup parent, Empire empire, CourtState state, float width, Action refresh)
    {
        if (!QingyiSystem.Applies(empire)) return;
        float inner = width - 12f;
        float value = QingyiSystem.Get(empire);
        string levelKey = QingyiSystem.LevelKey(value);
        string hex = value >= 70f ? "#65D66E" : value <= 30f ? "#E05A4F" : "#C8C2B4";
        var card = parent.BeginCard(width, string.Format(CourtCustoms.Text("court_qingyi_title", empire), Mathf.RoundToInt(value)), "#F3C34A",
            CourtCustoms.Text(levelKey, empire).ColorString(hex), "ui/icons/iconBooks");
        var row = card.BeginHoriGroup(new Vector2(inner, 9f), TextAnchor.MiddleLeft, 2, new RectOffset(0, 0, 0, 0));
        Meter(row, inner, value, value >= 70f ? new Color(0.4f, 0.84f, 0.43f) : value <= 30f ? new Color(0.88f, 0.35f, 0.31f)
            : new Color(0.78f, 0.76f, 0.7f));
        SimpleText hint = AddLine(card, inner, CourtCustoms.Text("court_qingyi_hint", empire).ColorString("#8FA0A8"), 6);
        UIHelper.AttachTextTooltip(hint.gameObject, $"court_qingyi_{empire.id}", CourtCustoms.Text("court_qingyi_name", empire), CourtCustoms.Text("court_qingyi_desc", empire));

        CourtAffair affair = state.affair;
        if (affair != null)
        {
            AddLine(card, inner, QingyiSystem.Describe(empire, affair).ColorString("#F3C34A"), 6);
            int left = Mathf.Max(0, QingyiSystem.AffairMonths - Date.getMonthsSince(affair.since));
            AddLine(card, inner, string.Format(CourtCustoms.Text("court_affair_left", empire), left).ColorString("#8FA0A8"), 6);
            var buttons = card.BeginHoriGroup(new Vector2(inner, 13f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
            foreach (string option in QingyiSystem.OptionsOf(affair))
            {
                string label = CourtCustoms.Text("court_affair_o_" + option, empire);
                int cost = QingyiSystem.Cost(empire, option);
                if (cost > 0) label += $" {cost}";
                buttons.AddButtonIntoHoriLayout($"court_affair_{option}", label, () =>
                {
                    if (QingyiSystem.Resolve(empire, option, false) != null) refresh?.Invoke();
                }, size: new Vector2(44f, 12f));
            }
        }

        // 起居注：本朝记下的过失(没删改的计入谥法)
        List<CourtDiaryEntry> diary = state.diary?.Where(entry => entry != null && !entry.struck).ToList() ?? new List<CourtDiaryEntry>();
        if (diary.Count > 0)
        {
            int faults = QingyiSystem.Faults(empire);
            SimpleText diaryLine = AddLine(card, inner, string.Format(CourtCustoms.Text("court_diary_line", empire), faults)
                .ColorString(faults >= 4 ? "#E05A4F" : "#C8C2B4"), 6);
            UIHelper.AttachTextTooltip(diaryLine.gameObject, $"court_diary_{empire.id}", CourtCustoms.Text("court_diary_title", empire),
                string.Join("\n", diary.Take(8).Select(entry => entry.text)) + "\n\n" + CourtCustoms.Text("court_diary_hint", empire));
        }
        if (state.chill_until > 0d && (World.world?.getCurWorldTime() ?? 0d) < state.chill_until)
            AddLine(card, inner, CourtCustoms.Text("court_chill_line", empire).ColorString("#E05A4F"), 6);
        if (state.mizhe) AddLine(card, inner, CourtCustoms.Text("court_mizhe_line", empire).ColorString("#E0B85A"), 6);
        // 致仕在籍的老臣
        List<CourtRetiree> retirees = state.retirees?.Where(retiree => retiree != null && PersonView.Of(retiree.actor, retiree.kin).Alive).ToList();
        if (retirees is { Count: > 0 })
        {
            SimpleText line = AddLine(card, inner, string.Format(CourtCustoms.Text("court_retiree_line", empire), retirees.Count).ColorString("#C8C2B4"), 6);
            UIHelper.AttachTextTooltip(line.gameObject, $"court_retirees_{empire.id}", CourtCustoms.Text("court_retiree_title", empire),
                string.Join("\n", retirees.Take(10).Select(retiree => string.Format(CourtCustoms.Text("court_retiree_item", empire), retiree.name, retiree.office,
                    CourtSystem.FindFaction(empire, retiree.faction)?.Name ?? "—"))));
        }

        if (state.mourners == null || state.mourners.Count == 0) return;
        double now = World.world?.getCurWorldTime() ?? 0d;
        string names = string.Join("、", state.mourners.Where(m => m != null).Take(6).Select(m =>
            string.Format(CourtCustoms.Text("court_mourner_item", empire), m.name, Mathf.Max(0, Mathf.CeilToInt((float)((m.until - now) / 5d))))));
        AddLine(card, inner, string.Format(CourtCustoms.Text("court_mourners", empire), names).ColorString("#C8C2B4"), 6);
    }

    private static void RenderMemorial(AutoVertLayoutGroup parent, Empire empire, CourtState state,
        List<FixedFaction> factions, float width, Action refresh)
    {
        float inner = width - 12f;
        CourtMemorial memorial = state.memorial;
        FixedFaction proposer = CourtSystem.FindFaction(empire, memorial?.proposer);
        string title = memorial == null ? L("court_title")
            : string.Format(L("court_memorial_title"), CourtSystem.IssueName(memorial.claim, empire));
        string header = memorial == null ? L("court_no_memorial")
            : string.Format(L("court_memorial_header"), proposer?.Name ?? "", L("court_status_" + memorial.stage));
        // 施行经费(见 ClaimTuning)：准奏施行时从国库支出
        var memorialClaim = memorial == null ? null : CourtSystem.FindClaim(empire, memorial);
        int cost = memorialClaim == null ? 0 : memorialClaim.BudgetPaid ? memorialClaim.PaidBudget : memorialClaim.Budget;
        if (cost > 0) header += " · " + string.Format(L("court_memorial_cost"), cost);
        var card = parent.BeginCard(width, title, "#F3C34A", header, "ui/icons/iconKingdom");

        // 五步进度
        var steps = card.BeginHoriGroup(new Vector2(inner, 11f), TextAnchor.MiddleLeft, 2, new RectOffset(0, 0, 0, 0));
        int current = memorial == null ? -1 : memorial.stage switch { 0 => 1, 1 => 2, 2 or 3 => 3, _ => 4 };
        float stepWidth = (inner - 2f * 4f) / 5f;
        for (int i = 0; i < 5; i++)
        {
            string hex = current < 0 ? "#5C6153" : i < current ? "#65D66E" : i == current ? "#F3C34A" : "#5C6153";
            string text = $"{i + 1}. {L(CourtSystem.StageKey(empire, i))}";
            SimpleText step = steps.AddTextIntoHoriLayout(text.ColorString(hex), false, TextAnchor.MiddleCenter,
                new Vector2(stepWidth, 11f));
            step.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        }

        if (memorial != null && memorial.stances.Count > 0) RenderDebate(card, empire, memorial, factions, inner);
        else if (memorial != null)
            AddLine(card, inner, L("court_debate_pending").ColorString("#8FA0A8"), 6);

        RenderDecider(card, empire, state, memorial, proposer, inner, refresh);

        SimpleText hint = AddLine(card, inner, L("court_how_hint").ColorString("#8FA0A8"), 6);
        UIHelper.AttachTextTooltip(hint.gameObject, $"court_how_{empire.id}", L("court_title"),
            string.Format(L("court_how_body"), CourtSystem.ProposalCost, CourtSystem.DebateThreshold));
    }

    private static void RenderDebate(AutoVertLayoutGroup card, Empire empire, CourtMemorial memorial,
        List<FixedFaction> factions, float inner)
    {
        var known = factions.Where(faction => memorial.stances.ContainsKey(faction.GetID())).ToList();
        float Weight(FixedFaction faction) => memorial.weights.TryGetValue(faction.GetID(), out float weight) ? weight : 0f;
        int Stance(FixedFaction faction) => memorial.stances[faction.GetID()];
        var segments = new List<(Color color, int seats)>();
        segments.AddRange(known.Where(faction => Stance(faction) > 0)
            .Select(faction => (FactionColor(faction), Mathf.RoundToInt(Weight(faction) * 10f))));
        int neutral = Mathf.RoundToInt(known.Where(faction => Stance(faction) == 0).Sum(Weight) * 10f);
        if (neutral > 0) segments.Add((Pending, neutral));
        segments.AddRange(known.Where(faction => Stance(faction) < 0)
            .Select(faction => (Color.Lerp(FactionColor(faction), new Color(0.85f, 0.25f, 0.2f), 0.55f),
                Mathf.RoundToInt(Weight(faction) * 10f))));
        string support = memorial.support < 0f ? "—" : memorial.support.ToString("0");
        AddLine(card, inner, string.Format(L("court_debate_label"), support, CourtSystem.DebateThreshold)
            .ColorString("#8FA0A8"), 6);
        if (segments.Sum(item => item.seats) > 0)
            LegislatureCharts.CreateControlBar(card.transform, new Vector2(inner, 8f), segments, majorityLine: false);
        string Names(int stance) => string.Join("、", known.Where(faction => Stance(faction) == stance)
            .Select(faction => faction.Name.ColorString(pColor: FactionColor(faction))));
        string sides = $"{L("court_stance_support")}：{Names(1)}";
        string opposed = Names(-1);
        if (!string.IsNullOrEmpty(opposed)) sides += $"  {L("court_stance_oppose")}：{opposed}";
        string neutralNames = Names(0);
        if (!string.IsNullOrEmpty(neutralNames)) sides += $"  {L("court_stance_neutral")}：{neutralNames}";
        AddLine(card, inner, sides, 6);
    }

    private static void RenderDecider(AutoVertLayoutGroup card, Empire empire, CourtState state, CourtMemorial memorial,
        FixedFaction proposer, float inner, Action refresh)
    {
        // 批红者按人认(纯净地图下权臣、议程官多半没有实体)：有实体的照原控件，没有的头像照人物表画
        (PersonView decider, string role) = CourtSystem.DeciderPerson(empire);
        var row = card.BeginHoriGroup(new Vector2(inner, 32f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        row.transform.localPosition = Vector3.zero;
        row.AddPersonViewIntoHoriLayout(decider.Alive ? decider : default);
        float textWidth = inner - 34f;
        var text = row.BeginVertGroup(new Vector2(textWidth, 30f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        text.transform.localPosition = Vector3.zero;
        // 穿越政权的首领是执委会主席(元老院主席)，不是皇帝
        string roleName = role == "emperor" && GeneralSystems.TransmigrantSystem.Governs(empire)
            ? L(GeneralSystems.DynastyNaming.RankKey(Regimes.RegimeType.Transmigrant, 0, empire.CoreKingdom))
            : role == "emperor"
            ? L(decider.Alive && decider.Sex == ActorSex.Female ? "actor_emperor_G" : "actor_emperor_B")
            : L("court_decider_" + role);
        string name = decider.Alive ? decider.Name : L("label_none");
        AddLine(text, textWidth, $"{roleName.ColorString("#FFCC00")} {name}", 7);
        string strategy = string.IsNullOrEmpty(state.strategy) ? "" : L("court_strategy_" + state.strategy);
        string target = CourtSystem.FindFaction(empire, state.strategy_target)?.Name;
        if (!string.IsNullOrEmpty(target)) strategy += $"({target})";
        // 权臣、太后代批时显示的是辅政者的权势(挟制进度)，不是皇帝的威权
        bool regency = role == "minister" && decider.Alive && CourtSystem.MinisterPerson(empire).Id == decider.Id;
        SimpleText strategyLine = AddLine(text, textWidth, string.Format(L(regency ? "court_decider_line_minister" : "court_decider_line"),
            strategy, regency ? empire.data.powerful_minister_progress : empire.Legitimacy).ColorString("#C8C2B4"), 6);
        if (!string.IsNullOrEmpty(state.strategy))
            UIHelper.AttachTextTooltip(strategyLine.gameObject, $"court_strategy_{empire.id}",
                L("court_strategy_" + state.strategy), L("court_strategy_desc_" + state.strategy));
        if (memorial != null && memorial.stage is 2 or 3 && proposer != null &&
            Enum.TryParse(memorial.claim, out Regimes.TemporaryFactions.TemporaryFactionType issue))
        {
            float chance = CourtSystem.ApprovalChance(empire, memorial, issue, proposer);
            AddLine(text, textWidth, string.Format(L("court_assent_estimate"), Mathf.RoundToInt(chance * 100f))
                .ColorString("#65D66E"), 6);
        }

        if (memorial == null || memorial.stage >= 4) return;
        var buttons = card.BeginHoriGroup(new Vector2(inner, 13f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        void Button(string decision)
        {
            buttons.AddButtonIntoHoriLayout($"court_god_{decision}", L("court_god_" + decision), () =>
            {
                if (CourtSystem.GodDecide(empire, decision)) refresh?.Invoke();
            }, size: new Vector2(36f, 12f));
        }
        Button("approve");
        Button("reject");
        Button("shelve");
    }

    #endregion

    #region 各派形势与纪事

    private static void RenderFactions(AutoVertLayoutGroup parent, Empire empire, CourtState state,
        List<FixedFaction> factions, float width)
    {
        float inner = width - 12f;
        var card = parent.BeginCard(width, L("court_factions_title"), "#F3C34A",
            L("court_factions_header"), "ui/icons/iconFamily");
        if (state.crisis_years > 0)
            AddLine(card, inner, string.Format(L("court_crisis_status"), state.crisis_years,
                Mathf.RoundToInt(CourtSystem.BoycottShare(empire))).ColorString("#E05A4F"), 6);
        // 门阀：中枢几席出自大家族、把持度(见 GentrySystem.Politics)
        GentrySystem.CourtPicture gentry = GentrySystem.Picture(empire);
        if (gentry.gentrySeats > 0)
        {
            int level = GentrySystem.GripLevel(empire);
            SimpleText gripLine = AddLine(card, inner, string.Format(LM.Get("court_gentry_status"), GentrySystem.Term("empire_gentry", empire),
                gentry.gentrySeats, gentry.seats, Mathf.RoundToInt(GentrySystem.Grip(empire) * 100f), LM.Get("gentry_grip_" + level))
                .ColorString(level == 2 ? "#E05A4F" : level == 1 ? "#E9A85B" : "#8FA0A8"), 6);
            UIHelper.AttachTextTooltip(gripLine.gameObject, "court_gentry_" + empire.data.id, LM.Get("gentry_court_title"), LM.Get("gentry_court_hint"));
        }
        float[] columns = { 58f, 28f, 54f, 54f, 26f };
        float actionWidth = inner - columns.Sum() - 2f * columns.Length;
        var head = card.BeginHoriGroup(new Vector2(inner, 9f), TextAnchor.MiddleLeft, 2, new RectOffset(0, 0, 0, 0));
        string[] titles = { "court_col_faction", "court_col_power", "court_col_favor", "court_col_grievance",
            "court_col_capital", "court_col_action" };
        for (int i = 0; i < titles.Length; i++)
            head.AddTextIntoHoriLayout(L(titles[i]).ColorString("#8FA0A8"), true, TextAnchor.MiddleLeft,
                new Vector2(i < columns.Length ? columns[i] : actionWidth, 9f)).UseFixedFontSize(6, HorizontalWrapMode.Overflow);

        foreach (FixedFaction faction in factions.OrderByDescending(faction => faction.CentralRatio))
        {
            CourtFactionState data = CourtSystem.FactionState(empire, faction);
            var row = card.BeginHoriGroup(new Vector2(inner, 11f), TextAnchor.MiddleLeft, 2, new RectOffset(0, 0, 0, 0));
            string name = faction.Name.ColorString(pColor: FactionColor(faction));
            if (CourtSystem.IsBoycotting(data)) name += L("court_boycotting").ColorString("#E05A4F");
            SimpleText nameText = row.AddTextIntoHoriLayout(name, true, TextAnchor.MiddleLeft, new Vector2(columns[0], 11f));
            nameText.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(nameText);
            AttachFactionTip(nameText.gameObject, empire, faction, data);
            row.AddTextIntoHoriLayout($"{faction.CentralRatio}%", true, TextAnchor.MiddleLeft, new Vector2(columns[1], 11f))
                .UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            Meter(row, columns[2], data.favor, new Color(0.95f, 0.76f, 0.29f));
            Meter(row, columns[3], data.grievance, new Color(0.88f, 0.35f, 0.31f));
            row.AddTextIntoHoriLayout($"{data.capital:0}", true, TextAnchor.MiddleLeft, new Vector2(columns[4], 11f))
                .UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            string action = string.IsNullOrEmpty(data.last_action) ? "—" : L("court_action_" + data.last_action);
            if (!string.IsNullOrEmpty(data.last_action_detail)) action += $" {data.last_action_detail}";
            SimpleText actionText = row.AddTextIntoHoriLayout(action.ColorString("#C8C2B4"), true, TextAnchor.MiddleLeft,
                new Vector2(actionWidth, 11f));
            actionText.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(actionText);
        }

        if (state.log.Count == 0) return;
        AddLine(card, inner, "", 4);
        AddLine(card, inner, L("court_log_title").ColorString("#8FA0A8"), 6);
        foreach (CourtLogEntry entry in state.log.Take(6))
        {
            string when = Date.getYearsSince(entry.time) <= 0 ? L("court_log_this_year")
                : string.Format(L("court_log_years_ago"), Date.getYearsSince(entry.time));
            AddLine(card, inner, $"{when.ColorString("#8FA0A8")} {entry.text.ColorString("#C8C2B4")}", 6);
        }
    }

    private static void Meter(AutoHoriLayoutGroup row, float width, float value, Color color)
    {
        UIHelper.AddShareBar(row.transform, new Vector2(width - 20f, 3f), Mathf.Clamp01(value / 100f), color);
        row.AddTextIntoHoriLayout($"{value:0}", true, TextAnchor.MiddleLeft, new Vector2(18f, 11f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
    }

    // 悬停派系名：独特议题、对当前奏议的立场、盟友、在议事会的席位
    private static void AttachFactionTip(GameObject target, Empire empire, FixedFaction faction, CourtFactionState data)
    {
        var lines = new List<string>();
        List<Regimes.TemporaryFactions.TemporaryFactionType> unique = CourtIssues.UniqueIssues(faction);
        if (unique.Count > 0)
            lines.Add($"{L("court_unique_issues")}：{string.Join("、", unique.Select(CourtSystem.IssueName))}");
        lines.Add($"{L("court_public_issues")}：" + string.Join("、", CourtIssues.PublicIssuesFor(faction).Select(issue =>
            $"{CourtSystem.IssueName(issue, empire)}{StanceMark(CourtIssues.StanceLevel(faction, issue))}")));
        FixedFaction ally = CourtSystem.FindFaction(empire, data.ally);
        if (ally != null) lines.Add(string.Format(L("court_ally_mark"), ally.Name));
        int seats = CourtSystem.Seats(empire, faction);
        if (seats > 0) lines.Add(string.Format(L("court_council_seats"), seats));
        UIHelper.AttachTextTooltip(target, $"court_faction_{faction.GetID()}", faction.Name, string.Join("\n", lines));
    }

    public static string StanceMark(int stance) => stance > 0 ? L("court_mark_support").ColorString("#65D66E")
        : stance < 0 ? L("court_mark_oppose").ColorString("#E05A4F")
        : L("court_mark_neutral").ColorString("#8FA0A8");

    #endregion

    private static SimpleText AddLine(AutoVertLayoutGroup card, float width, string text, int fontSize)
    {
        SimpleText line = card.AddTextIntoVertLayout(text, true, TextAnchor.MiddleLeft, new Vector2(width, fontSize + 3f));
        line.UseFixedFontSize(fontSize, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(line);
        return line;
    }
}
