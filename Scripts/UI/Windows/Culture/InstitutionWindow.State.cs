using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 制度窗口的后几页：经济(市面、劳工、产业)、民情(民意、党禁与选举、理念路线、阶层怨气)、街头(抗争、革命形势)、文化等级
public partial class InstitutionWindow
{
    private static Color32 Heat(float value, float warn, float bad) =>
        value >= bad ? ShellColors.Red : value >= warn ? ShellColors.Orange : ShellColors.Green;

    // 底下一排按钮：平分宽度。浏览别的文化时一律不画
    private void Buttons(Pane card, params (string text, string tip, bool on, UnityAction run)[] items)
    {
        if (_browsing || items.Length == 0) return;
        float wide = (card.W - 8f * (items.Length - 1)) / items.Length;
        for (int i = 0; i < items.Length; i++)
            card.Button(items[i].text, i * (wide + 8f), card.H - 34f, wide, 34f, items[i].run, i > 0, items[i].on, items[i].text, items[i].tip, 15f);
    }

    // 应对：返回的是为什么不行，行就重画
    private void Respond(string error)
    {
        if (error != null) ActionLibrary.showWhisperTip(error);
        else Refresh();
    }

    // ───────── 经济 ─────────
    private void DrawEconomy(Pane page)
    {
        ConstitutionalEconomyState state = _empire.data.constitutional_economy;
        const float gap = 8f;
        float half = (page.W - gap) / 2f, high = 330f;
        DrawCycle(page, state, 0f, Top, half, high);
        DrawLabour(page, state, half + gap, Top, half, high);
        DrawIndustry(page, state, Top + high + gap, page.H - Top - high - gap);
    }

    // 市面兴衰：景气到过热线还差多少；萧条时换成还要几年与四条对策
    private void DrawCycle(Pane page, ConstitutionalEconomyState state, float x, float y, float width, float height)
    {
        int phase = state?.cycle_phase ?? EconomicCycleSystem.None;
        bool crisis = phase != EconomicCycleSystem.None && EconomicCycleSystem.InCrisis(_empire);
        Color32 color = crisis ? ShellColors.Red : phase == EconomicCycleSystem.Overheat ? ShellColors.Orange : ShellColors.Green;
        Pane card = page.Card(x, y, width, height, LM.Get("label_economic_cycle"), "market", phase == EconomicCycleSystem.None ? null : EconomicCycleSystem.PhaseName(phase));
        if (phase == EconomicCycleSystem.None)
        {
            card.Empty("market", EconomicCycleSystem.PhaseName(phase));
            return;
        }
        float share = crisis ? 1f : Mathf.Clamp01(state.cycle_heat / Mathf.Max(1f, EconomicCycleSystem.OverheatAt));
        float side = card.Pie(new List<(float, Color32, Sprite)> { (share, color, null), (Mathf.Max(0.001f, 1f - share), ShellColors.Blank, null) },
            0f, 0f, 34, 20, ShellArt.Icon("cash_coins"));
        float left = side + 14f, room = card.W - left;
        card.Text(EconomicCycleSystem.PhaseName(phase), left, 0f, room, 30f, color, 20f);
        string response = LM.Get(string.IsNullOrEmpty(state.cycle_response) ? "economic_cycle_response_none" : "economic_cycle_response_" + state.cycle_response);
        card.Paragraph(left, 36f, room, crisis
            ? string.Format(LM.Get("economic_cycle_slump_line"), Mathf.Max(1, state.cycle_depression_years), response)
            : string.Format(LM.Get("economic_cycle_heat_line"), state.cycle_heat.ToString("0"), EconomicCycleSystem.OverheatAt.ToString("0")), ShellColors.Text);
        string detail = LM.Get(crisis ? "economic_cycle_cause_" + (string.IsNullOrEmpty(state.cycle_cause) ? "bubble" : state.cycle_cause)
            : "economic_cycle_hint_" + Mathf.Clamp(phase, 1, 3));
        if (WorldOrderSystem.WorldDepression) detail += "  " + LM.Get("economic_cycle_world_depression");
        card.Paragraph(0f, side + 8f, card.W, detail, ShellColors.Muted, 14f);
        if (!crisis) return;
        Buttons(card, new[] { EconomicCycleSystem.Laissez, EconomicCycleSystem.Stimulus, EconomicCycleSystem.Austerity, EconomicCycleSystem.Tariff }.Select(kind =>
        {
            string blocked = EconomicCycleSystem.CanPlayerRespond(_empire, kind);
            string tip = kind == EconomicCycleSystem.Stimulus
                ? string.Format(LM.Get("economic_cycle_response_stimulus_tip"), EconomicCycleSystem.StimulusCost(_empire))
                : LM.Get("economic_cycle_response_" + kind + "_tip");
            return (LM.Get("economic_cycle_response_" + kind), blocked == null ? tip : tip + "\n" + blocked.ColorString("#D98C8C"), blocked == null,
                (UnityAction)(() => Respond(EconomicCycleSystem.PlayerRespond(_empire, kind))));
        }).ToArray());
    }

    // 劳工：工会声势到有工潮还差多少，工钱、劳动法、福利几档；闹工潮时让步或弹压
    private void DrawLabour(Pane page, ConstitutionalEconomyState state, float x, float y, float width, float height)
    {
        bool strike = state != null && state.strike_stage > LabourSystem.NoStrike, applies = state != null && (strike || LabourSystem.Applies(_empire));
        Pane card = page.Card(x, y, width, height, LM.Get("label_labour"), "factory", applies ? LabourSystem.UnionStatusName(state.union_status) : null);
        if (!applies)
        {
            card.Empty("factory", LM.Get("labour_quiet_line"));
            return;
        }
        float strength = Mathf.Clamp01(state.union_strength / Mathf.Max(1f, LabourSystem.StrikeAt));
        Color32 color = strike ? ShellColors.Red : Heat(strength, 0.5f, 0.85f);
        float side = card.Pie(new List<(float, Color32, Sprite)> { (strength, color, null), (Mathf.Max(0.001f, 1f - strength), ShellColors.Blank, null) },
            0f, 0f, 34, 20, ShellArt.Icon("banners"));
        string line = string.Format(LM.Get("labour_line"), state.union_strength.ToString("0"), LabourSystem.StrikeAt.ToString("0"), state.wage_level, state.labour_law, state.welfare_level);
        card.Hit(0f, 0f, side, side, null, LM.Get("label_labour"), line);
        float left = side + 14f, room = card.W - left;
        card.Line(left, 0f, room, "banners", LM.Get("labour_stat_union"), $"{state.union_strength:0}/{LabourSystem.StrikeAt:0}", color, line);
        card.Line(left, 30f, room, "cash_coins", LM.Get("labour_stat_wage"), state.wage_level.ToString());
        card.Line(left, 60f, room, "edict", LM.Get("labour_stat_law"), state.labour_law.ToString());
        card.Line(left, 90f, room, "houses", LM.Get("labour_stat_welfare"), $"{state.welfare_level}/3");
        string detail = strike
            ? LM.Get(state.strike_stage >= LabourSystem.GeneralStrike ? "labour_general_strike_line" : "labour_strike_wave_line")
            : string.IsNullOrEmpty(state.strike_outcome) || state.strike_resolved_at < 0d
                ? LM.Get("labour_quiet_line")
                : string.Format(LM.Get("labour_last_strike_line"), Date.getYearsSince(state.strike_resolved_at), LM.Get("labour_outcome_" + state.strike_outcome));
        card.Paragraph(0f, side + 8f, card.W, detail, strike ? ShellColors.Red : ShellColors.Muted, 14f);
        if (strike)
            Buttons(card, (LM.Get("labour_response_concede"), LM.Get("labour_response_concede_tip"), true, () => Respond(LabourSystem.PlayerRespond(_empire, false))),
                (LM.Get("labour_response_repress"), LM.Get("labour_response_repress_tip"), true, () => Respond(LabourSystem.PlayerRespond(_empire, true))));
    }

    // 产业：国有几成、垄断、教育；财阀与政治世家；公司格局、财富榜、股市的入口
    private void DrawIndustry(Pane page, ConstitutionalEconomyState state, float y, float height)
    {
        int firms = CompanySystem.All.Count(company => CompanySystem.RealmOf(company) == _empire);
        Pane card = page.Card(0f, y, page.W, height, LM.Get("label_industry"), "loom", firms > 0 ? string.Format(LM.Get("company_count"), firms) : null);
        if (state == null)
        {
            card.Empty("loom", LM.Get("industry_no_houses"));
            return;
        }
        float monopoly = ConglomerateSystem.Monopoly(_empire);
        bool funded = state.education_level <= 0 || state.education_funded;
        float cell = (card.W - 16f) / 3f;
        card.Stat(0f, 0f, cell, 56f, "factory", LM.Get("industry_stat_ownership"), ModernPolicySystem.NationalizationName(state.nationalization), ShellColors.Gold);
        card.Stat(cell + 8f, 0f, cell, 56f, "chain", LM.Get("industry_stat_monopoly"), $"{monopoly * 100f:0}%", Heat(monopoly, 0.3f, 0.6f));
        card.Stat((cell + 8f) * 2f, 0f, cell, 56f, "book", LM.Get("industry_stat_education"),
            $"{state.education_level} · {LM.Get(funded ? "agenda_welfare_funded" : "agenda_welfare_unfunded")}", funded ? ShellColors.Text : ShellColors.Red);

        var houses = ConglomerateSystem.Of(_empire).OrderByDescending(house => house.share).ToList();
        var dynasties = ConglomerateSystem.Houses(_empire).ToList();
        float top = 66f, room = card.H - top - 44f, half = (card.W - 12f) / 2f;
        if (houses.Count + dynasties.Count == 0) card.Text(LM.Get("industry_no_houses"), 0f, top, card.W, room, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else
        {
            Pane left = card.Scroll(0f, top, half, room, houses.Count * 28f, "industry:houses");
            for (int i = 0; i < houses.Count; i++)
                left.Meter(0f, i * 28f, left.W, "factory", houses[i].name, houses[i].share, ShellColors.Orange, $"{houses[i].share * 100f:0}%", 150f);
            Pane right = card.Scroll(half + 12f, top, half, room, dynasties.Count * 28f, "industry:dynasties");
            for (int i = 0; i < dynasties.Count; i++)
                right.Line(0f, i * 28f, right.W, "gentry", LM.Get("political_house_label"), string.Format(LM.Get("political_house_entry"), dynasties[i].name, dynasties[i].terms), ShellColors.Gold);
        }
        if (firms == 0) return;
        (string key, int tab)[] entries = { ("company_landscape_button", 4), ("company_page_rich", 2), ("company_page_stocks", 3) };
        float wide = 150f;
        for (int i = 0; i < entries.Length; i++)
        {
            int tab = entries[i].tab;
            card.Button(LM.Get(entries[i].key), card.W - (entries.Length - i) * (wide + 8f) + 8f, card.H - 34f, wide, 34f, () => CompanyWindow.OpenRealm(_empire, tab), true, true, null, null, 15f);
        }
    }

    // ───────── 民情 ─────────
    private void DrawMood(Pane page)
    {
        const float gap = 8f;
        float half = (page.W - gap) / 2f, high = 372f;
        ConstitutionalEconomyState state = _empire.data.constitutional_economy;
        bool parties = state != null && PartySystem.IsActive(_empire);
        Pane opinion = page.Card(0f, Top, half, high, LM.Get("public_opinion_title"), "people",
            parties ? PublicOpinionSystem.GetLevelName(PublicOpinionSystem.GetLevel(_empire)) : null);
        Pane ban = page.Card(half + gap, Top, half, high, LM.Get("party_ban_title"), "party_affairs", parties ? LM.Get($"party_ban_mode_{PartyBanSystem.GetMode(_empire)}") : null);
        if (parties)
        {
            DrawOpinion(opinion, state);
            DrawPartyBan(ban);
        }
        else
        {
            opinion.Empty("people", LM.Get("institution_no_parties"));
            DrawRoutes(ban, 0f);
            ban.Text(LM.Get("institution_no_parties"), 0f, 90f, ban.W, ban.H - 90f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        }
        DrawTension(page, Top + high + gap, page.H - Top - high - gap);
    }

    // 民意：支持、异见各几成，百姓想要哪家理念，外国理念从哪压过来；顺应民意与提前大选
    private void DrawOpinion(Pane card, ConstitutionalEconomyState state)
    {
        int level = PublicOpinionSystem.GetLevel(_empire);
        Color32 color = level == 0 ? ShellColors.Green : level == 1 ? ShellColors.Gold : level == 2 ? ShellColors.Orange : ShellColors.Red;
        float support = Mathf.Clamp01(state.opinion_support), dissent = Mathf.Clamp01(state.opinion_dissent);
        float side = card.Pie(new List<(float, Color32, Sprite)>
        {
            (support, ShellColors.For, null), (dissent, ShellColors.Against, null), (Mathf.Max(0.001f, 1f - support - dissent), ShellColors.Blank, null)
        }, 0f, 0f, 34, 20, ShellArt.Icon("people"));
        card.Hit(0f, 0f, side, side, null, LM.Get("public_opinion_title"), string.Format(LM.Get("public_opinion_support_dissent"), (support * 100f).ToString("0"), (dissent * 100f).ToString("0")));
        float left = side + 14f, room = card.W - left;
        card.Text(PublicOpinionSystem.GetLevelName(level), left, 0f, room, 28f, color, 20f);
        card.Text(string.Format(LM.Get("public_opinion_support_dissent"), (support * 100f).ToString("0"), (dissent * 100f).ToString("0")), left, 30f, room, 24f, ShellColors.Text, 15f);
        bool preferred = PublicOpinionSystem.TryGetPreferred(_empire, out PartyIdeology wanted);
        if (preferred)
            card.Line(left, 58f, room, ShellArt.Emblem(wanted, _culture), string.Format(LM.Get("public_opinion_preferred"), PartySystem.GetIdeologyName(wanted, _culture)), null,
                ShellColors.Purple, null, () => IdeologyInfoWindow.Open(wanted));
        ParliamentView parliament = ParliamentSystem.GetView(_empire);
        bool oneParty = RepublicSystem.IsOneParty(_empire);
        string election = !parliament.Exists ? LM.Get("public_opinion_no_parliament") : oneParty ? LM.Get("public_opinion_one_party")
            : string.Format(LM.Get("public_opinion_next_election"), parliament.YearsUntilElection);
        if (level >= PublicOpinionSystem.RevolutionaryWave)
            election += "\n" + string.Format(LM.Get("public_opinion_wave_years"), state.opinion_wave_years, 2).ColorString("#E05A4F");
        card.Paragraph(left, 88f, room, election, ShellColors.Muted, 14f);

        List<IdeologyPressureSource> pressure = (state.ideology_pressure ?? new List<IdeologyPressureSource>()).Take(4).ToList();
        float y = side + 8f;
        card.Text(pressure.Count == 0 ? LM.Get("public_opinion_no_pressure") : LM.Get("public_opinion_pressure"), 0f, y, card.W, 24f, ShellColors.Muted, 14f);
        y += 26f;
        foreach (IdeologyPressureSource source in pressure)
        {
            PartyIdeology ideology = source.ideology;
            card.Line(0f, y, card.W, ShellArt.Emblem(ideology, _culture), source.empire_name, $"{PartySystem.GetIdeologyName(ideology)} {source.amount:0}", ShellColors.Orange, null,
                () => IdeologyInfoWindow.Open(ideology));
            y += 27f;
        }
        // 顺应民意：十年冷却、执政的已是民意所向、没有那一理念的政党时按不动，悬停写明为什么
        var buttons = new List<(string, string, bool, UnityAction)>();
        if (preferred)
        {
            bool can = PublicOpinionSystem.CanAccept(_empire, out string blocked);
            buttons.Add((LM.Get("public_opinion_accept"), string.IsNullOrEmpty(blocked) ? null : LM.Get(blocked), can, () =>
            {
                PublicOpinionSystem.AcceptPreferred(_empire);
                Refresh();
            }));
        }
        if (parliament.Exists && !oneParty)
            buttons.Add((LM.Get("public_opinion_snap_election"), null, true, () =>
            {
                PublicOpinionSystem.CallSnapElection(_empire);
                Refresh();
            }));
        Buttons(card, buttons.ToArray());
    }

    // 党禁、选举制度、独裁度/重开压力、废君压力、政治协商，加理念路线
    private void DrawPartyBan(Pane card)
    {
        string mode = PartyBanSystem.GetMode(_empire);
        bool open = mode == PartyBanSystem.ModeOpen, choose = PartyBanSystem.CanChooseElectoralSystem(_empire), centralism = PartyBanSystem.UsesDemocraticCentralism(_empire);
        float y = DrawRoutes(card, 0f);
        card.Line(0f, y, card.W, open ? "keys" : "lock", LM.Get("party_ban_title"), LM.Get($"party_ban_mode_{mode}"), open ? ShellColors.Green : ShellColors.Orange);
        y += 28f;
        card.Line(0f, y, card.W, "list", LM.Get("electoral_title"), LM.Get(!choose ? "electoral_restricted" : centralism ? "electoral_democratic_centralism" : "electoral_universal_suffrage"));
        y += 28f;
        float pressure = open ? PartyBanSystem.GetAutocracy(_empire) : PartyBanSystem.GetReopenPressure(_empire);
        string metric = open ? string.Format(LM.Get("party_ban_autocracy"), pressure.ToString("0"))
            : string.Format(LM.Get("party_ban_reopen_pressure"), pressure.ToString("0"), (PartyBanSystem.GetCoreSupport(_empire).support * 100f).ToString("0"));
        y = Gauge(card, y, open ? "staff" : "keys", metric, pressure);
        float abolition = RepublicSystem.GetAbolitionPressure(_empire);
        if (abolition > 0f) y = Gauge(card, y, "crown", string.Format(LM.Get("republic_abolition_pressure"), abolition.ToString("0")), abolition);
        List<FixedFaction> consultative = PartyBanSystem.GetConsultativeParties(_empire);
        if (consultative.Count > 0)
            card.Line(0f, y, card.W, "hall_seat", LM.Get("consultation_title"), string.Join(LM.Get("list_separator"), consultative.Select(party => party.Name)), ShellColors.Cyan,
                string.Format(LM.Get("consultation_body"), string.Join(LM.Get("list_separator"), consultative.Select(party => $"{party.Name}[{PartySystem.GetIdeologyName(party.Ideology)}]")),
                    PartyBanSystem.ConsultationLegitimacy, Mathf.RoundToInt(PartyBanSystem.ConsultationDissent * 100f)));

        var buttons = new List<(string, string, bool, UnityAction)>();
        if (PartyBanSystem.IsClosed(_empire))
            buttons.Add((LM.Get("party_ban_open"), null, true, () =>
            {
                PartyBanSystem.OpenManually(_empire);
                Refresh();
            }));
        else if (PartyBanSystem.CanCloseManually(_empire, out _, out _))
            buttons.Add((LM.Get("party_ban_close"), null, true, () =>
            {
                PartyBanSystem.CloseManually(_empire);
                Refresh();
            }));
        if (choose)
            buttons.Add((LM.Get(centralism ? "electoral_switch_to_suffrage" : "electoral_switch_to_centralism"), null, true, () =>
            {
                PartyBanSystem.ToggleElectoralSystem(_empire);
                Refresh();
            }));
        Buttons(card, buttons.ToArray());
    }

    private static float Gauge(Pane card, float y, string icon, string text, float value)
    {
        Color32 color = Heat(value, 30f, 60f);
        card.IconText(icon, text, 0f, y, color, 15f);
        card.Bar(0f, y + 30f, card.W, 8f, (Mathf.Clamp01(value / 100f), color));
        return y + 44f;
    }

    // 理念路线：各条路线一枚签，眼下走的那条亮着；没有已研究理念的路线点不动
    private float DrawRoutes(Pane card, float y)
    {
        IdeologyRoute[] routes = Enum.GetValues(typeof(IdeologyRoute)).Cast<IdeologyRoute>().Where(route => PartySystem.HasResearchedRoute(_culture, route)).ToArray();
        if (routes.Length == 0) return y;
        IdeologyRoute? active = PartySystem.GetActiveRoute(_culture);
        card.Text(LM.Get("ideology_route_label"), 0f, y, card.W, 24f, ShellColors.Muted, 14f);
        card.Chips(0f, y + 26f, routes.Select(route => (PartySystem.GetRouteName(route), active == route, (UnityAction)(() =>
        {
            if (!_browsing && PartySystem.SwitchRoute(_culture, route)) Refresh();
        }))).ToArray());
        return y + 66f;
    }

    // 阶层怨气：哪几个阶层、几成、为什么；组织动员压没压得住
    private void DrawTension(Pane page, float y, float height)
    {
        Dictionary<SocialClass, float> shares = InstitutionSystem.BuildClassShares(_empire);
        List<KeyValuePair<SocialClass, float>> tensions = InstitutionSystem.GetClassGrievances(_empire)
            .Where(pair => pair.Value >= 0.5f && shares.TryGetValue(pair.Key, out float share) && share > 0f).OrderByDescending(pair => pair.Value).ToList();
        Pane card = page.Card(0f, y, page.W, height, LM.Get("institution_social_tension"), "banners");
        if (tensions.Count == 0)
        {
            card.Empty("people", LM.Get("institution_no_tension"));
            return;
        }
        float bad = InstitutionDefinitionRegistry.Global.social_unrest.rebellion_threshold;
        float half = (card.W - 16f) * 0.56f, right = half + 16f, room = card.W - right;
        Pane list = card.Scroll(0f, 0f, half, card.H, tensions.Count * 30f, "mood:tension");
        for (int i = 0; i < tensions.Count; i++)
        {
            SocialClass social = tensions[i].Key;
            float value = tensions[i].Value;
            list.Meter(0f, i * 30f, list.W, IssueArt.Icon(social), LM.Get($"class_{social}"), value / 100f,
                value >= bad ? ShellColors.Red : value >= 50f ? ShellColors.Orange : ShellColors.Neutral, $"{value:0}%", 80f, 50f,
                string.Format(LM.Get("institution_social_tension_cause"), LM.Get($"class_{social}"), InstitutionSystem.GetSocialGrievanceCause(_empire, social)));
        }
        SocialClass highest = tensions[0].Key;
        float y2 = card.Paragraph(right, 0f, room, string.Format(LM.Get("institution_social_tension_cause"), LM.Get($"class_{highest}"),
            InstitutionSystem.GetSocialGrievanceCause(_empire, highest)), ShellColors.Orange) + 8f;
        // 怨气不等于起事：组织动员、镇压与还没爆发的原因
        float mobilization = SocialCrisisSystem.GetMobilization(_empire, highest), threshold = SocialCrisisSystem.MobilizationThreshold;
        card.Bar(right, y2, room, 8f, (Mathf.Clamp01(mobilization / Mathf.Max(1f, threshold)), Heat(mobilization / Mathf.Max(1f, threshold), 0.5f, 0.85f)));
        y2 += 14f;
        y2 += card.Paragraph(right, y2, room, string.Format(LM.Get("social_mobilization_line"), mobilization, threshold, SocialCrisisSystem.GetSuppression(_empire)), ShellColors.Text, 14f) + 4f;
        string quiet = SocialCrisisSystem.QuietReason(_empire);
        if (!string.IsNullOrEmpty(quiet)) card.Paragraph(right, y2, room, string.Format(LM.Get("social_quiet_line"), quiet), ShellColors.Muted, 14f);
    }

    // ───────── 街头 ─────────
    private void DrawStreet(Pane page)
    {
        const float gap = 8f;
        float half = (page.W - gap) / 2f, height = page.H - Top;
        DrawUnrest(page, half, height);
        DrawRevolution(page, half + gap, half, height);
    }

    // 苛政与街头抗争(见 HarshRuleSystem)：现代国家出现抗争时给出镇压、让步；一年内没按的话，冲突及以上时由朝廷自己定
    private void DrawUnrest(Pane page, float width, float height)
    {
        int stage = HarshRuleSystem.GetStreetStage(_empire);
        float burden = HarshRuleSystem.GetBurden(_empire);
        Color32 color = stage >= HarshRuleSystem.Riots ? ShellColors.Red : stage >= HarshRuleSystem.Clashes ? ShellColors.Orange : stage > HarshRuleSystem.Calm ? ShellColors.Gold : ShellColors.Green;
        bool modern = ModernLegitimacy.Applies(_empire);
        Pane card = page.Card(0f, Top, width, height, LM.Get("label_street_unrest"), "banners", modern ? HarshRuleSystem.GetStageName(stage) : null);
        if (modern)
        {
            card.Text(HarshRuleSystem.GetStageName(stage), 0f, 0f, card.W, 30f, color, 20f, TextAnchor.MiddleCenter);
            float cell = (card.W - 12f) / 3f;
            for (int i = 1; i <= 3; i++)
            {
                card.Fill((i - 1) * (cell + 6f), 38f, cell, 10f, stage >= i ? color : ShellColors.Trough);
                card.Text(HarshRuleSystem.GetStageName(i), (i - 1) * (cell + 6f), 52f, cell, 22f, stage == i ? color : ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            }
        }
        float y = modern ? 92f : 0f;
        card.Meter(0f, y, card.W, "sentencing", LM.Get("label_harsh_rule"), burden / 100f, Heat(burden, 30f, 60f), burden.ToString("0"), 80f);
        y += 36f;
        List<(string key, int value)> causes = HarshRuleSystem.Breakdown(_empire);
        Pane list = card.Scroll(0f, y, card.W, card.H - y - 44f, causes.Count * 28f, "street:causes");
        for (int i = 0; i < causes.Count; i++)
            list.Line(0f, i * 28f, list.W, causes[i].value >= 0 ? "chain" : "shield", LM.Get(causes[i].key), $"{(causes[i].value > 0 ? "+" : "")}{causes[i].value}",
                causes[i].value > 0 ? ShellColors.Red : ShellColors.Green);
        if (!modern || stage == HarshRuleSystem.Calm && burden < 30f) return;
        string blocked = HarshRuleSystem.CanPlayerRespond(_empire);
        Respondable(card, "street_response", blocked, repress => HarshRuleSystem.PlayerRespond(_empire, repress));
    }

    // 革命形势(见 RevolutionSystem)：矛盾、组织、阶段、领头的党与主因；暗流以上给出镇压、让步，两年一回。逊位谈判、革命之后的激进与回摆也在这里
    private void DrawRevolution(Pane page, float x, float width, float height)
    {
        ConstitutionalEconomyState state = _empire.data.constitutional_economy;
        bool aftermath = state != null && RevolutionSystem.InAftermath(_empire), talks = state != null && RevolutionSystem.InTalks(_empire);
        int stage = state == null ? RevolutionSystem.Calm : RevolutionSystem.Stage(_empire);
        Pane card = page.Card(x, Top, width, height, LM.Get(aftermath ? "label_post_revolution" : "label_revolution_situation"), "flag",
            aftermath ? RevolutionSystem.AftermathPhaseName(_empire) : null);
        if (state == null || !aftermath && !talks && !RevolutionSystem.Applies(_empire))
        {
            card.Empty("flag", LM.Get("revolution_stage_0"));
            return;
        }
        if (aftermath)
        {
            float radical = state.post_revolution_radical;
            card.Text(RevolutionSystem.AftermathPhaseName(_empire), 0f, 0f, card.W, 30f, ShellColors.Orange, 20f, TextAnchor.MiddleCenter);
            card.Bar(0f, 40f, card.W, 12f, (Mathf.Clamp01(radical / 100f), Heat(radical, 35f, 65f)));
            card.Text(string.Format(LM.Get("post_revolution_line"), radical.ToString("0"), state.post_revolution_purges, Date.getYearsSince(state.post_revolution_since)),
                0f, 60f, card.W, 26f, ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            card.Paragraph(0f, 98f, card.W, LM.Get("post_revolution_hint"), ShellColors.Muted, 14f);
            return;
        }
        Color32 color = stage >= RevolutionSystem.Ripe ? ShellColors.Red : stage >= RevolutionSystem.Undercurrent ? ShellColors.Orange : ShellColors.Green;
        card.Text(LM.Get("revolution_stage_" + Mathf.Clamp(stage, 0, 3)), 0f, 0f, card.W, 30f, color, 20f, TextAnchor.MiddleCenter);
        string line = string.Format(LM.Get("revolution_situation_line"), state.revolution_tension.ToString("0"), RevolutionSystem.RipeAt.ToString("0"),
            state.revolution_org.ToString("0"), RevolutionSystem.OrgNeeded.ToString("0"));
        float y = 44f;
        card.Meter(0f, y, card.W, "flask", LM.Get("revolution_stat_tension"), state.revolution_tension / Mathf.Max(1f, RevolutionSystem.RipeAt), color,
            $"{state.revolution_tension:0}/{RevolutionSystem.RipeAt:0}", 60f, 76f, line);
        y += 34f;
        card.Meter(0f, y, card.W, "party_affairs", LM.Get("revolution_stat_org"), state.revolution_org / Mathf.Max(1f, RevolutionSystem.OrgNeeded), color,
            $"{state.revolution_org:0}/{RevolutionSystem.OrgNeeded:0}", 60f, 76f, line);
        y += 44f;
        string cause = string.IsNullOrEmpty(state.revolution_cause) ? "" : LM.Get("revolution_cause_" + state.revolution_cause);
        string detail = talks ? LM.Get("revolution_talks_line")
            : string.Format(LM.Get("revolution_movement_line"), RevolutionSystem.MovementName(_empire), cause) + (stage == RevolutionSystem.Ripe ? "\n" + LM.Get("revolution_waiting_spark") : "");
        card.Paragraph(0f, y, card.W, detail, ShellColors.Text);
        if (stage >= RevolutionSystem.Undercurrent && stage < RevolutionSystem.Uprising)
            Respondable(card, "revolution_response", RevolutionSystem.CanPlayerRespond(_empire), repress => RevolutionSystem.PlayerRespond(_empire, repress));
    }

    // 镇压 / 让步两个按钮：眼下不能应对的按不动，悬停写明缘由
    private void Respondable(Pane card, string prefix, string blocked, Func<bool, string> respond)
    {
        string Tip(string kind) => LM.Get($"{prefix}_{kind}_tip") + (blocked == null ? "" : "\n" + blocked.ColorString("#D98C8C"));
        Buttons(card, (LM.Get(prefix + "_repress"), Tip("repress"), blocked == null, () => Respond(respond(true))),
            (LM.Get(prefix + "_concede"), Tip("concede"), blocked == null, () => Respond(respond(false))));
    }

    // ───────── 文化等级 ─────────
    private void DrawRanks(Pane page)
    {
        List<InstitutionCultureRanking> cultures = InstitutionSystem.GetCultureRankings().OrderByDescending(item => item.Level).ThenByDescending(item => item.Advancement).ToList();
        Pane card = page.Card(0f, Top, page.W, page.H - Top, LM.Get("institution_culture_ranking"), "ding", cultures.Count.ToString());
        card.Hit(0f, -42f, 200f, 32f, null, LM.Get("institution_culture_ranking"), LM.Get("institution_culture_ranking_hint"));
        if (cultures.Count == 0)
        {
            card.Empty("ding", LM.Get("label_none"));
            return;
        }
        const int columns = 3;
        const float tall = 76f, gap = 8f;
        int rows = (cultures.Count + columns - 1) / columns, highest = Math.Max(1, cultures.Max(item => item.Advancement));
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows * (tall + gap) - gap, "institution:ranks");
        float width = (list.W - gap * (columns - 1)) / columns;
        int minimum = InstitutionSystem.GetMinimumCultureLevel(), maximum = InstitutionSystem.GetMaximumCultureLevel();
        for (int i = 0; i < cultures.Count; i++)
        {
            InstitutionCultureRanking item = cultures[i];
            string culture = item.Culture;
            Pane cell = list.Cell(i % columns * (width + gap), i / columns * (tall + gap), width, tall, culture == _culture);
            cell.Picture(CultureIcons.Get(culture), 8f, 8f, 40f, 40f);
            cell.Text(culture.GetCultureTranslate(), 56f, 4f, width - 150f, 26f, culture == _culture ? ShellColors.Gold : ShellColors.Text);
            cell.Text(item.LevelName, 56f, 28f, width - 150f, 22f, ShellColors.Muted, 14f);
            cell.Bar(8f, tall - 16f, width - 16f, 8f, (Mathf.Clamp01(item.Advancement / (float)highest), ShellColors.Cyan));
            (string level, float _) = BuildLevelLine(item);
            cell.Hit(0f, 0f, width - 96f, tall, () => CultureInfoWindow.Open(culture, CultureNav.Tree), culture.GetCultureTranslate(),
                $"{LM.Get(InstitutionDefinitionRegistry.GetLineNameKey(item.Line))}\n{level}\n{LM.Get(item.Manual ? "institution_level_manual" : "institution_level_auto")}");
            // 浏览别的文化：只看不改
            if (_browsing) continue;
            cell.Square(width - 92f, 8f, "−", item.Level > minimum ? () => SetLevel(culture, item.Level - 1) : null, LM.Get("institution_level_down"));
            cell.Square(width - 62f, 8f, "A", item.Manual ? () => SetLevel(culture, 0) : null, LM.Get("institution_level_auto"));
            cell.Square(width - 32f, 8f, "+", item.Level < maximum ? () => SetLevel(culture, item.Level + 1) : null, LM.Get("institution_level_up"));
        }
    }

    // 0 = 回到自动
    private void SetLevel(string culture, int level)
    {
        InstitutionSystem.SetCultureLevel(culture, level);
        Refresh();
    }
}
