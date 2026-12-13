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
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 宪法(见 ConstitutionSystem)：左边一条一行，几选一的小签直接改，手定的条款挂锁、点锁交还制度；
// 右边各党几分、思想与路线的读数、选中的那一条(各党主张、说明)、修宪记录。「修宪」签看全部记录
public sealed partial class ConstitutionPage
{
    private static readonly Dictionary<string, string> Icons = new()
    {
        [ConstitutionSystem.ClauseFormOfState] = "palace", [ConstitutionSystem.ClauseFoundingIdeology] = "flag", [ConstitutionSystem.ClauseIdeologyIntensity] = "heat_flag",
        [ConstitutionSystem.ClauseSpeech] = "open_book", [ConstitutionSystem.ClauseNation] = "people", [ConstitutionSystem.ClausePowerCenter] = "crown",
        [ConstitutionSystem.ClauseHeadSelection] = "minister", [ConstitutionSystem.ClauseSuffrage] = "hu", [ConstitutionSystem.ClausePartySystem] = "party_affairs",
        [ConstitutionSystem.ClauseCivilService] = "brush", [ConstitutionSystem.ClauseFarmland] = "farmland", [ConstitutionSystem.ClauseGrain] = "wheat",
        [ConstitutionSystem.ClauseTerritory] = "banners", [ConstitutionSystem.ClauseEconomy] = "factory", [ConstitutionSystem.ClauseReligion] = "temple",
        [ConstitutionSystem.ClauseEmergency] = "axe", [ConstitutionSystem.ClauseAmendment] = "edict", [ConstitutionSystem.ClauseTermYears] = "calendar",
        [ConstitutionSystem.ClauseMaxTerms] = "lock"
    };

    // 有长说明的条款
    private static readonly HashSet<string> Hinted = new()
    {
        ConstitutionSystem.ClauseIdeologyIntensity, ConstitutionSystem.ClauseSpeech, ConstitutionSystem.ClauseNation, ConstitutionSystem.ClauseCivilService,
        ConstitutionSystem.ClauseFarmland, ConstitutionSystem.ClauseGrain
    };

    private readonly Action _redraw;
    private Empire _empire;
    private ConstitutionData _constitution;
    private string _clause = ConstitutionSystem.ClauseFormOfState;
    private bool _records;

    public ConstitutionPage(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _records = false;
        _clause = ConstitutionSystem.ClauseFormOfState;
    }

    private static string L(string key) => LM.Get(key);
    private static string Head(string text, params char[] marks) => text.Split(marks)[0];
    private static string Name(string row) => Head(LM.Get("constitution_clause_" + row), '（', '(');
    private static string Short(string row, string value) => Head(ConstitutionSystem.ValueText(row, value), '：', ':');

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _empire = realm.GetEmpire();
        _constitution = ConstitutionSystem.Get(_empire);
        Pane page = shell.OpenPage();
        if (_constitution == null)
        {
            float at = RealmShell.Head(page, null);
            page.Card(0f, at, page.W, page.H - at, L("empire_constitution"), "seal").Empty("seal", L("constitution_none"));
            return;
        }
        ConstitutionalEconomyState dynamics = _empire.data.constitutional_economy;
        float sentiment = NationalSentimentSystem.GetEmpire(_empire), fatigue = dynamics?.ideology_fatigue ?? 0f;
        int years = Mathf.Max(0, Date.getYearsSince(_constitution.promulgated_at));
        void Turn(bool records)
        {
            _records = records;
            _redraw();
        }
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
            {
                (L("constitution_tab_clauses"), !_records, () => Turn(false)), (L("constitution_by_player"), _records, () => Turn(true))
            },
            ("calendar", $"{years}", ShellColors.Text, string.Format(L(_constitution.provisional ? "constitution_age_provisional" : "constitution_age"), years, _constitution.number)),
            ("people", $"{sentiment:0}%", PageBits.Worry(sentiment), L("national_sentiment")), ("flag", $"{fatigue:0}%", PageBits.Worry(fatigue), L("ideology_fatigue")));
        if (_records)
        {
            DrawRecords(page.Card(0f, top, page.W, page.H - top, $"《{_constitution.name}》", "tablet", (_constitution.amendments?.Count ?? 0).ToString()), int.MaxValue, 2);
            return;
        }
        const float left = SceneParts.StageWidth, gap = 8f;
        float x = left + gap, right = page.W - x, height = page.H - top, third = 178f, second = 256f, first = height - third - second - 2f * gap;
        DrawCharter(page, top, height);
        DrawMood(page.Card(x, top, right, first, L("constitution_section_dynamics"), "diet"), dynamics, sentiment, fatigue);
        DrawClause(page, x, top + first + gap, right, second);
        DrawRecords(page.Card(x, page.H - third, right, third, L("constitution_section_amendments"), "tablet", (_constitution.amendments?.Count ?? 0).ToString()), 12, 1);
    }

    // ───────── 条款 ─────────
    private void Choose(string row)
    {
        _clause = row;
        _redraw();
    }

    private void Amend(string row, string value)
    {
        _clause = row;
        ConstitutionSystem.SetByPlayer(_empire, row, value);
        _redraw();
    }

    private void DrawClauses(Pane card)
    {
        const float tall = 44f, gap = 5f;
        string[] rows = ConstitutionSystem.EditableRows;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows.Length * (tall + gap), "constitution_clauses");
        for (int i = 0; i < rows.Length; i++)
        {
            string row = rows[i], value = ConstitutionSystem.CurrentValue(_constitution.clauses, row);
            List<string> options = ConstitutionSystem.Options(_empire, row);
            bool locked = ConstitutionSystem.IsPlayerLocked(_empire, row);
            Pane line = list.Cell(0f, i * (tall + gap), list.W, tall, row == _clause);
            line.Icon(Icons.TryGetValue(row, out string icon) ? icon : "edict", 8f, 8f);
            line.Text(Name(row), 44f, 0f, 112f, tall, options.Count == 0 ? ShellColors.Muted : ShellColors.Text);
            line.Hit(0f, 0f, line.W, tall, () => Choose(row), Name(row), ConstitutionSystem.ValueText(row, value) + (options.Count == 0 ? L("constitution_readonly_mark") : "") +
                (Hinted.Contains(row) ? "\n\n" + L($"constitution_{row}_hint") : ""));
            if (locked)
            {
                // 随制度变的条款点一下锁就交还制度；别的手定了就是手定
                bool derived = ConstitutionSystem.IsDerived(row);
                line.Mark(line.W - 32f, 9f, "lock", true, derived ? () =>
                {
                    _clause = row;
                    ConstitutionSystem.ReleaseLock(_empire, row);
                    _redraw();
                } : null, L("constitution_locked"), derived ? L("constitution_release") : null);
            }
            float end = line.W - 40f, room = end - 162f;
            if (options.Count == 0)
            {
                line.Text(Short(row, value), 162f, 0f, room, tall, ShellColors.Muted, 15f, TextAnchor.MiddleRight);
                continue;
            }
            float width = options.Sum(option => Pane.TextWidth(Short(row, option), 15f) + 31f);
            if (width <= room)
            {
                line.Choice(end, 8f, options.Select(option => (Short(row, option), option == value, (UnityAction)(() => Amend(row, option)))).ToArray());
                continue;
            }
            // 选项太多排不下：‹ 现值 ›
            int at = options.IndexOf(value);
            const float wide = 190f;
            line.Square(end - wide, 9f, "‹", () => Amend(row, options[(Mathf.Max(0, at) + options.Count - 1) % options.Count]));
            line.Text(Short(row, value), end - wide + 28f, 0f, wide - 56f, tall, ShellColors.TabOn, 15f, TextAnchor.MiddleCenter);
            line.Square(end - 26f, 9f, "›", () => Amend(row, options[(at + 1) % options.Count]));
        }
    }

    // ───────── 思想与路线 ─────────
    private void DrawMood(Pane card, ConstitutionalEconomyState dynamics, float sentiment, float fatigue)
    {
        List<FixedFaction> parties = PartySystem.GetParties(_empire).Where(party => party != null && !party.Ban).OrderByDescending(party => party.CentralRatio).ToList();
        float x = 0f;
        if (parties.Any(party => party.CentralRatio > 0))
            x = card.Pie(parties.Where(party => party.CentralRatio > 0).Select(party => ((float)party.CentralRatio, ShellArt.ColorOf(party), ShellArt.Emblem(party, _empire.CoreKingdom))).ToList(),
                0f, 0f, Mathf.Min(40, Mathf.FloorToInt((card.H / 2f - 6f) / 2f))) + 14f;
        var facts = new List<(string icon, string label, string value, Color32 color, string tip)>
        {
            ("people", L("national_sentiment"), $"{sentiment:0}%", PageBits.Worry(sentiment), null), ("flag", L("ideology_fatigue"), $"{fatigue:0}%", PageBits.Worry(fatigue), null)
        };
        if (dynamics != null)
        {
            string trend = dynamics.economic_crisis ? "economic_trend_crisis" : dynamics.economic_trend >= IdeologyDynamicsSystem.GrowthThreshold ? "economic_trend_growth"
                : dynamics.economic_trend <= IdeologyDynamicsSystem.DeclineThreshold ? "economic_trend_decline" : "economic_trend_stable";
            facts.Add(("cash_coins", L("economic_trend"), L(trend), trend is "economic_trend_crisis" or "economic_trend_decline" ? ShellColors.Red
                : trend == "economic_trend_growth" ? ShellColors.Green : ShellColors.Text, null));
            float pressure = dynamics.speech_pressure;
            facts.Add(("open_book", L("speech_pressure"), Mathf.Abs(pressure) < 10f ? L("speech_pressure_none")
                    : string.Format(L(pressure > 0f ? "speech_pressure_loosen" : "speech_pressure_tighten"), Mathf.RoundToInt(Mathf.Abs(pressure) * 2f)),
                Mathf.Abs(pressure) < 10f ? ShellColors.Muted : pressure > 0f ? ShellColors.Cyan : ShellColors.Red, null));
            if (!string.IsNullOrEmpty(dynamics.ideology_line)) facts.Add(("compass", L("ideology_line"), L("ideology_line_" + dynamics.ideology_line), ShellColors.Gold, null));
            float liberation = IdeologyDynamicsSystem.GetLiberation(_empire);
            if (liberation > 0f)
                facts.Add(("bulb", L("thought_liberation"), string.Format(L("thought_liberation_value"), Mathf.CeilToInt(liberation * IdeologyDynamicsSystem.LiberationYears)), ShellColors.Cyan, null));
            if (dynamics.suppressed_thought >= 1f)
                facts.Add(("lock", L("suppressed_thought"), $"{dynamics.suppressed_thought:0}%", PageBits.Worry(dynamics.suppressed_thought * 2f), null));
        }
        if (CityPopulationSystem.AbstractPopulationEnabled && GranarySystem.Enabled(_empire.CoreKingdom))
            facts.Add(("wheat", L("granary"), UIHelper.ShortCount((long)GranarySystem.Stock(_empire.CoreKingdom)), ShellColors.Text, null));
        EmpireCore front = EmpireCoreManager.Get(_empire);
        if (front?.warlord_parent_core_id > 0) front = EmpireCoreManager.Get(front.warlord_parent_core_id) ?? front;
        if (NationalSentimentSystem.InUnitedFront(front)) facts.Add(("shield", L("nation_united_front"), "✓", ShellColors.Cyan, L("nation_united_front_active")));
        card.Sub(x, 0f, card.W - x, card.H, "Mood").Facts(facts, "constitution_mood");
    }

    // ───────── 选中的一条 ─────────
    private void DrawClause(Pane page, float x, float y, float width, float height)
    {
        string value = ConstitutionSystem.CurrentValue(_constitution.clauses, _clause);
        bool agenda = ConstitutionSystem.AgendaClauses.Contains(_clause);
        Pane card = page.Card(x, y, width, height, $"{Name(_clause)} › {Short(_clause, value)}", Icons.TryGetValue(_clause, out string icon) ? icon : "edict",
            agenda ? string.Format(L("constitution_need"), $"{ConstitutionSystem.AmendmentThreshold(_empire):P0}") : null, true);
        // 各党在这一条上的主张：与现行相同的绿，想改的写它要什么；想改的一共占几成，到线就改得动
        List<FixedFaction> parties = agenda ? PartySystem.GetParties(_empire).Where(party => party != null && !party.Ban).OrderByDescending(party => party.CentralRatio).ToList() : new List<FixedFaction>();
        var stands = parties.Select(party => (party, wants: ConstitutionSystem.PartyPosition(_empire, party.Ideology, _clause))).Where(item => !string.IsNullOrEmpty(item.wants)).ToList();
        if (stands.Count > 0)
        {
            float keep = stands.Where(item => item.wants == value).Sum(item => item.party.CentralRatio), change = stands.Where(item => item.wants != value).Sum(item => item.party.CentralRatio);
            float at = 0f;
            if (keep + change > 0f)
                at = card.Pie(new List<(float, Color32, Sprite)> { (keep, ShellColors.For, null), (change, ShellColors.Against, null) }, 0f, Mathf.Max(0f, (card.H - 148f) / 2f), 33, 18,
                    ShellArt.Icon(icon ?? "edict")) + 16f;
            Pane list = card.Scroll(at, 0f, card.W - at, card.H, stands.Count * 34f, "constitution_stands");
            for (int i = 0; i < stands.Count; i++)
            {
                (FixedFaction party, string wants) = stands[i];
                list.Line(0f, i * 34f, list.W, ShellArt.Emblem(party, _empire.CoreKingdom), party.Name, Short(_clause, wants), wants == value ? ShellColors.Green : ShellColors.Orange,
                    ConstitutionSystem.ValueText(_clause, wants));
            }
            return;
        }
        // 没有党争可言的条款：各选项全文，下接说明
        List<string> options = ConstitutionSystem.Options(_empire, _clause);
        if (options.Count == 0) options = new List<string> { value };
        string hint = Hinted.Contains(_clause) ? L($"constitution_{_clause}_hint") : L(_constitution.provisional ? "constitution_hint_provisional" : "constitution_hint");
        float note = ShellText.HeightOf(hint, card.W - 16f, 13f) + 10f;
        Pane body = card.Scroll(0f, 0f, card.W, card.H, options.Count * 34f + note, "constitution_options");
        for (int i = 0; i < options.Count; i++)
        {
            string option = options[i];
            bool on = option == value;
            Pane row = body.Cell(0f, i * 34f, body.W, 30f, on);
            row.Text(ConstitutionSystem.ValueText(_clause, option), 12f, 0f, row.W - 20f, 30f, on ? ShellColors.Gold : ShellColors.Text, 14f);
            if (!on) row.Hit(0f, 0f, row.W, 30f, () => Amend(_clause, option), null);
        }
        body.Paragraph(2f, options.Count * 34f + 6f, body.W - 6f, hint, ShellColors.Muted, 13f);
    }

    // ───────── 修宪记录 ─────────
    private void DrawRecords(Pane card, int most, int columns)
    {
        List<ConstitutionAmendmentRecord> records = Enumerable.Reverse(_constitution.amendments ?? new List<ConstitutionAmendmentRecord>()).Take(most).ToList();
        if (records.Count == 0)
        {
            card.Text(L("label_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        const float tall = 48f, gap = 6f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, Mathf.Ceil(records.Count / (float)columns) * (tall + gap), "constitution_records_" + columns);
        float width = (list.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < records.Count; i++)
        {
            ConstitutionAmendmentRecord record = records[i];
            string by = record.by ?? "", who = by.StartsWith("party:", StringComparison.Ordinal) ? PartySystem.GetParties(_empire).FirstOrDefault(party => party?.GetID() == by.Substring(6))?.Name : null;
            who ??= L(by switch { "player" => "constitution_by_player", "line" => "constitution_by_line", "pressure" => "constitution_by_pressure", _ => "constitution_by_sync" });
            string clause = UIHelper.LocalizeOrRaw($"constitution_clause_{record.clause}");
            Pane row = list.Cell(i % columns * (width + gap), i / columns * (tall + gap), width, tall);
            row.Icon(Icons.TryGetValue(record.clause ?? "", out string icon) ? icon : "edict", 8f, 10f);
            row.Text(Head(clause, '（', '('), 44f, 4f, width - 150f, 20f, ShellColors.Text, 14f);
            row.Text($"{Short(record.clause, record.from)} → {Short(record.clause, record.to)}", 44f, 24f, width - 52f, 20f, ShellColors.Gold, 14f);
            row.Text($"{PageBits.Ago(record.time)} · {who}", width - 150f, 4f, 142f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, width, tall, null, clause, $"{ConstitutionSystem.ValueText(record.clause, record.from)}\n→ {ConstitutionSystem.ValueText(record.clause, record.to)}");
        }
    }
}
