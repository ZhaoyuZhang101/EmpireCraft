using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 等级会议(西方王国，见 EstatesSystem)：
//   会议：国王要多少、三级议席、各级肯出多少开什么价、怎么了结；约章：两条路、立过的约、贵族联盟；旧案：了结过的
public sealed class EstatesPage
{
    public const string Id = "estates_page";

    private const int Session = 0, Pacts = 1, Past = 2;
    private const float Gap = 8f;

    private static readonly Color32[] Tones = { ShellColors.Hex(0x8D3F2C), ShellColors.Hex(0x6D4A7C), ShellColors.Hex(0x4C7A55) };
    private static readonly Color32[] Words = { ShellColors.Hex(0xFF8A73), ShellColors.Hex(0xC9A2DC), ShellColors.Hex(0x8FC79A) };
    private static readonly string[] Icons = { "kite_shield", "latin_cross", "shop_sign" };
    // 入盟、动摇、忠于国王
    private static readonly Color32[] Lands = { ShellColors.Hex(0x8D3F2C), ShellColors.Hex(0x8A7434), ShellColors.Hex(0x3F5A86) };

    private readonly Action _redraw;
    private int _tab;
    private Kingdom _realm;
    private EstatesState _state;

    public EstatesPage(Action redraw) => _redraw = redraw;

    public void Reset() => _tab = Session;

    // 目录里摆不摆：管得着的国，或留着旧案的
    public static bool Shown(Kingdom kingdom) => EstatesSystem.Applies(kingdom) || EstatesSystem.Of(kingdom)?.records.Count > 0;

    // 目录上标红：正开着会，或联盟快起兵、已起兵
    public static int Alarm(Kingdom kingdom) => EstatesSystem.Of(kingdom) is { active: true } state &&
        (state.session != null || state.war >= 0L || state.league >= EstatesRules.Config.rise_at * 0.75f) ? 1 : 0;

    private static string L(string key) => LM.Get("estates_" + key);
    private static string F(string key, params object[] args) => string.Format(LM.Get("estates_" + key), args);
    private static string Percent(float share) => Mathf.RoundToInt(share * 100f) + "%";
    private static string Money(long value) => MoneyDisplay.Format(value);
    private static string Power(float cost) => F("power_cost", cost.ToString("0.#"));

    private static string ClauseIcon(string key) => key switch
    {
        EstatesRules.Peers => "sentencing", EstatesRules.Abroad => "great_helm", EstatesRules.Regular => "calendar", EstatesRules.Church => "latin_cross",
        EstatesRules.Towns => "city", _ => "cash_coins"
    };

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _realm = realm;
        _state = EstatesSystem.Of(realm) ?? new EstatesState();
        Pane page = shell.OpenPage();
        void Turn(int tab)
        {
            _tab = tab;
            _redraw();
        }
        long balance = realm.GetTreasuryBalance();
        float top = RealmShell.Head(page, new (string, bool, UnityEngine.Events.UnityAction)[]
        {
            (L("tab_session"), _tab == Session, () => Turn(Session)), (L("tab_pacts"), _tab == Pacts, () => Turn(Pacts)), (L("tab_past"), _tab == Past, () => Turn(Past))
        }, ("west_crown", F("power", Mathf.RoundToInt(RoyalPower.Of(realm))), ShellColors.Text, L("power_tip")),
            ("cash_coins", Money(balance), balance <= 0L ? ShellColors.Red : ShellColors.Text, L("treasury_tip")));
        if (_tab == Past)
        {
            Pane card = page.Card(0f, top, page.W, page.H - top, L("tab_past"), "book");
            card.Log(_state.records.Select(record => (PageBits.Ago(record.at), record.text)), L("past_none"), "estates_past", 110f);
        }
        else if (_tab == Pacts) DrawPacts(page, top);
        else DrawSession(page, top);
    }

    private void Act(Action act)
    {
        MembershipCooldown.ByGod(act);
        _redraw();
    }

    // ───────── 会议 ─────────
    private void DrawSession(Pane page, float top)
    {
        if (_state.session == null)
        {
            DrawQuiet(page, top);
            return;
        }
        DrawStages(page, top);
        top += 58f + Gap;
        const float ask = 318f, upper = 238f, foot = 72f;
        DrawAsk(page.Card(0f, top, ask, upper, L("ask"), "edict"));
        DrawHouse(page.Card(ask + Gap, top, page.W - ask - Gap, upper, L("house"), "diet", L("house_note")));
        top += upper + Gap;
        List<EstatesStand> stands = _state.session.stands;
        float width = (page.W - Gap * (stands.Count - 1)) / Mathf.Max(1, stands.Count), height = page.H - top - foot - Gap;
        for (int i = 0; i < stands.Count; i++) DrawStand(page, stands[i], i * (width + Gap), top, width, height);
        DrawDeeds(page, page.H - foot, foot);
    }

    private void DrawQuiet(Pane page, float top)
    {
        bool war = _state.war >= 0L;
        Pane none = page.Card(0f, top, page.W, page.H - top, L(war ? "quiet_war" : "quiet"), "diet");
        none.Empty("diet", L(war ? "none_war" : _state.road == EstatesRules.Absolute ? "none_absolute" : "none"));
        none.Text(F("none_hint", EstatesRules.Config.min_cities), 0f, none.H / 2f + 46f, none.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        if (_state.last_at >= 0d) none.Text(F("last", PageBits.Ago(_state.last_at)), 0f, none.H / 2f + 70f, none.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        bool able = !war && EstatesSystem.Applies(_realm) && _realm.HasRulerPerson();
        none.Button(L("act_summon"), none.W / 2f - 90f, none.H / 2f + 106f, 180f, 34f, () => Act(() => EstatesSystem.Summon(_realm)), false, able, L("act_summon"), L("act_summon_tip"));
    }

    // 召集 → 议价 → 表决 → 兑现
    private void DrawStages(Pane page, float y)
    {
        EstatesSession session = _state.session;
        Pane bar = page.WholeCard(0f, y, page.W, 58f);
        float middle = bar.H / 2f;
        string title = L("title_" + session.cause);
        bar.Icon("diet", 11f, middle - 14f);
        float left = 46f + Mathf.Min(300f, Pane.TextWidth(title, 18f) + 8f);
        bar.Text(title, 46f, middle - 14f, left - 46f, 28f, ShellColors.Gold, 18f);
        string[] names = { L("stage_summon"), L("stage_haggle"), L("stage_vote"), L("stage_keep") };
        int on = EstatesSystem.Stage(session);
        float[] widths = names.Select(name => Pane.TextWidth(name, 15f) + 18f).ToArray();
        left += 14f;
        float line = Mathf.Max(8f, (bar.W - left - 12f - widths.Sum()) / 3f - 16f);
        for (int i = 0; i < names.Length; i++)
        {
            if (i > 0)
            {
                bar.Fill(left + 8f, middle - 1f, line, 2f, i <= on ? ShellColors.Trim : ShellColors.Rule);
                left += line + 16f;
            }
            bar.Fill(left, middle - 6f, 12f, 12f, ShellColors.Trough);
            bar.Fill(left + 2f, middle - 4f, 8f, 8f, i == on ? ShellColors.Gold : i < on ? ShellColors.Trim : ShellColors.Rule);
            bar.Text(names[i], left + 18f, middle - 12f, widths[i] - 14f, 24f, i == on ? ShellColors.TabOn : ShellColors.Muted, 15f);
            left += widths[i];
        }
        bar.Hit(0f, 0f, bar.W, bar.H, null, title, F("stage_tip", EstatesSystem.Month(session), EstatesRules.Config.haggle_months));
    }

    private void DrawAsk(Pane card)
    {
        EstatesSession session = _state.session;
        card.Icon("cash_coins", 6f, 0f, 48f);
        card.Text(Money(session.ask), 68f, -2f, card.W - 68f, 30f, ShellColors.Gold, 22f);
        card.Text(L("cause_" + session.cause), 68f, 27f, card.W - 68f, 20f, ShellColors.Muted, 14f);
        card.Fill(0f, 56f, card.W, 2f, ShellColors.Rule);
        bool war = EstatesSystem.Fighting(_realm);
        card.Line(0f, 62f, card.W, "military", L("at_war"), L(war ? _state.abroad ? "war_abroad" : "war_home" : "war_none"), war ? ShellColors.Red : ShellColors.Muted);
        LeagueLine(card, 90f);
        int nature = EstatesSystem.Stance(_realm);
        card.Line(0f, 118f, card.W, "west_crown", L("nature"), L(nature > 0 ? "nature_yielding" : nature < 0 ? "nature_stubborn" : "nature_steady"),
            nature > 0 ? ShellColors.Green : nature < 0 ? ShellColors.Red : ShellColors.Text, L("nature_tip"));
        float half = (card.W - 6f) / 2f, foot = card.H - 34f;
        card.Button(L("act_less"), 0f, foot, half, 32f, () => Act(() => EstatesSystem.SetAsk(_realm, 0.5f)), true, session.ask > session.base_ask / 4L, L("act_less"), L("act_less_tip"));
        card.Button(L("act_more"), half + 6f, foot, half, 32f, () => Act(() => EstatesSystem.SetAsk(_realm, 2f)), true, session.ask < session.base_ask * 4L, L("act_more"), L("act_more_tip"));
    }

    // 贵族联盟的声势(会开着时也看得见)
    private void LeagueLine(Pane card, float y) => card.Line(0f, y, card.W, "kite_shield", L("league"), Mathf.RoundToInt(_state.league).ToString(),
        PageBits.Worry(_state.league), F("league_tip", (int)EstatesRules.Config.rise_at));

    private void DrawHouse(Pane card)
    {
        List<EstatesStand> stands = _state.session.stands;
        const float half = 316f;
        var parts = new List<(int seats, Color32 color)>();
        int done = 0;
        for (int i = 0; i < stands.Count; i++)
        {
            int ayes = EstatesSystem.Ayes(_realm, _state, stands[i]);
            if (ayes * 2 > stands[i].seats) done++;
            Color32 tone = Tones[stands[i].estate];
            parts.Add((ayes, ShellColors.Shade(tone, 1.25f)));
            parts.Add((stands[i].seats - ayes, ShellColors.Shade(tone, 0.45f)));
            float y = 14f + i * 34f;
            card.Meter(half + 14f, y, card.W - half - 14f, Icons[stands[i].estate], L("estate_" + stands[i].estate), ayes / (float)stands[i].seats, tone,
                $"{ayes} / {stands[i].seats}", 62f, 58f, L("estate_" + stands[i].estate + "_tip"));
        }
        DietPage.Hemicycle(card, 0f, 0f, half, card.H, parts.Where(part => part.seats > 0).ToList());
        card.Avatar(_realm.RulerPerson(), half / 2f - 24f, card.H - 52f, 48f, null, () => ShellPeople.Open(_realm.RulerPerson()), _realm);
        float below = 14f + stands.Count * 34f + 6f;
        card.Fill(half + 14f, below, card.W - half - 14f, 2f, ShellColors.Rule);
        card.Text(L(stands.Count > 2 ? "need_three" : "need_two"), half + 14f, below + 6f, card.W - half - 110f, 24f, ShellColors.Muted, 14f);
        card.Text(F("have", done), card.W - 90f, below + 6f, 90f, 24f, done >= 2 ? ShellColors.Green : ShellColors.Orange, 14f, TextAnchor.MiddleRight);
    }

    private void DrawStand(Pane page, EstatesStand stand, float x, float y, float width, float height)
    {
        EstatesSession session = _state.session;
        int estate = stand.estate;
        City city = EstatesSystem.Speaker(_realm, estate);
        PersonView person = city.LeaderPerson();
        bool crownTown = city == _realm.capital;
        float support = EstatesSystem.Support(_realm, _state, stand);
        Pane card = page.Card(x, y, width, height, null, (string)null, null, stand.granted);
        page.Fill(x, y, width, 4f, Tones[estate]);
        if (crownTown) card.Icon(Icons[estate], 6f, 8f, 40f);
        else card.Avatar(person, 0f, 4f, 50f, null, person.Exists ? () => ShellPeople.Open(person) : null, _realm);
        string mood = L(stand.granted ? "mood_granted" : support >= 0.5f ? "mood_willing" : support >= 0.38f ? "mood_wavering" : "mood_against");
        float moody = Pane.TextWidth(mood, 14f) + 4f;
        string label = L("estate_" + estate);
        float named = Pane.TextWidth(label, 16f) + 6f;
        card.Text(label, 60f, 4f, named, 24f, Words[estate], 16f);
        card.Text(crownTown ? city.GetCityName() : person.Exists ? person.Name : F("lord_of", city.GetCityName()), 60f + named, 4f, card.W - 64f - named - moody, 24f, ShellColors.Text, 16f);
        card.Text(mood, card.W - moody, 4f, moody, 24f, support >= 0.5f ? ShellColors.Green : support >= 0.38f ? ShellColors.Orange : ShellColors.Red, 14f, TextAnchor.MiddleRight);
        int cities = EstatesSystem.Cities(_realm, estate).Count;
        card.Text(estate == EstatesRules.Nobles ? F("noble_note", stand.seats, UIHelper.ShortCount(EstatesSystem.Cities(_realm, estate).Sum(RoyalPower.PrivateTroops)))
            : F("seat_note", stand.seats, cities), 60f, 28f, card.W - 60f, 20f, ShellColors.Muted, 14f);
        card.Line(0f, 58f, card.W, "cash_coins", L("offers"), Money(EstatesSystem.Offer(session, stand)), ShellColors.Gold, L("offers_tip"));
        card.Fill(0f, 90f, card.W, 2f, ShellColors.Rule);
        if (stand.wants.Count == 0) card.Text(L("wants_none"), 0f, 98f, card.W, 24f, ShellColors.Muted, 14f);
        for (int i = 0; i < stand.wants.Count; i++)
        {
            string want = stand.wants[i];
            card.Line(0f, 96f + i * 30f, card.W, ClauseIcon(want), L("clause_" + want),
                Power(EstatesRules.Cost(want) * (stand.haggled && stand.wants.Count == 1 ? 0.5f : 1f)), ShellColors.Red, L("clause_" + want + "_tip"));
        }
        float half = (card.W - 8f) / 2f, foot = card.H - 36f;
        if (stand.granted)
        {
            card.Button(L("act_withdraw"), 0f, foot, card.W, 34f, () => Act(() => EstatesSystem.SetGranted(_realm, estate, false)), true, true, L("act_withdraw"), L("act_withdraw_tip"));
            return;
        }
        bool asks = stand.wants.Count > 0;
        card.Button(L("act_grant"), 0f, foot, half, 34f, () => Act(() => EstatesSystem.SetGranted(_realm, estate, true)), false, asks, L("act_grant"), L("act_grant_tip"));
        card.Button(L("act_haggle"), half + 8f, foot, half, 34f, () => Act(() => EstatesSystem.Haggle(_realm, estate)), true, asks && !stand.haggled, L("act_haggle"),
            L(stand.haggled ? "act_haggled" : "act_haggle_tip"));
    }

    private void DrawDeeds(Pane page, float y, float height)
    {
        Pane card = page.Card(0f, y, page.W, height);
        float chance = EstatesSystem.Chance(_realm, _state), width = (card.W - 7f * 3f) / 4f;
        bool force = _state.road != EstatesRules.Parliament;
        void Deed(int index, string icon, string key, string line, Color32 color, bool on, bool enabled, Action act)
        {
            Pane cell = card.Cell(index * (width + 7f), 0f, width, card.H, on);
            cell.Icon(icon, 8f, cell.H / 2f - 14f, 28f, !enabled);
            cell.Text(L("act_" + key), 44f, 4f, width - 48f, 22f, !enabled ? ShellColors.Locked : on ? ShellColors.Gold : ShellColors.Text, 16f);
            cell.Text(line, 44f, cell.H - 25f, width - 48f, 20f, enabled ? color : ShellColors.Locked, 14f);
            cell.Hit(0f, 0f, width, cell.H, enabled ? () => Act(act) : null, L("act_" + key), L("act_" + key + "_tip"));
        }
        Deed(0, "diet", "vote", F("chance", Percent(chance)), chance >= 0.5f ? ShellColors.Green : ShellColors.Orange, true, true, () => EstatesSystem.Vote(_realm));
        Deed(1, "great_helm", "force", force ? F("force_line", Mathf.RoundToInt(EstatesSystem.ForceAnger(_realm, _state))) : L("force_barred"), ShellColors.Red, false, force,
            () => EstatesSystem.Force(_realm));
        Deed(2, "broken_chain", "dissolve", L("dissolve_line"), ShellColors.Muted, false, true, () => EstatesSystem.Dissolve(_realm));
        Deed(3, "calendar", "hold", L("hold_line"), ShellColors.Muted, false, true, () => EstatesSystem.Hold(_realm));
    }

    // ───────── 约章 ─────────
    private void DrawPacts(Pane page, float top)
    {
        const float road = 156f, left = 450f;
        DrawRoad(page.Card(0f, top, page.W, road, L("roads"), "sentencing"));
        top += road + Gap;
        List<(string icon, string key, Color32 tone, string note, string status, Color32 color, bool on)> pacts = PactRows();
        int rows = Mathf.Clamp((pacts.Count + 2) / 3, 1, 2);
        float height = 50f + rows * 58f;
        Pane card = page.Card(0f, top, page.W, height, L("pacts"), "edict", L("pacts_note"));
        if (pacts.Count == 0) card.Text(L("pacts_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else
        {
            float width = (card.W - 14f) / 3f;
            Pane list = card.Scroll(0f, 0f, card.W, card.H, (pacts.Count + 2) / 3 * 58f - 7f, "estates_pacts");
            for (int i = 0; i < pacts.Count; i++)
            {
                (string icon, string key, Color32 tone, string note, string status, Color32 color, bool on) = pacts[i];
                Pane cell = list.Cell(i % 3 * (width + 7f), i / 3 * 58f, width, 51f, on);
                cell.Fill(0f, 0f, 3f, 51f, tone);
                cell.Icon(icon, 9f, 12f, 28f);
                float said = Pane.TextWidth(status, 14f) + 4f;
                cell.Text(L("clause_" + key), 44f, 4f, width - 54f - said, 22f, ShellColors.Text, 16f);
                cell.Text(note, 44f, 26f, width - 52f, 20f, ShellColors.Muted, 14f);
                cell.Text(status, width - said - 8f, 4f, said, 22f, color, 14f, TextAnchor.MiddleRight);
                cell.Hit(0f, 0f, width, 51f, null, L("clause_" + key), L("clause_" + key + "_tip"));
            }
        }
        top += height + Gap;
        (List<City> joined, List<City> wavering, List<City> loyal) = EstatesSystem.Sides(_realm, _state);
        DrawLeagueMap(page, top, left, page.H - top, joined, wavering, loyal);
        DrawLeague(page.Card(left + Gap, top, page.W - left - Gap, page.H - top, L(_state.war >= 0L ? "league_war" : "league_wants"), "edict"), joined, wavering);
    }

    // 立过的约；争位时许下的减税、教会免税也列在一起
    private List<(string, string, Color32, string, string, Color32, bool)> PactRows()
    {
        var rows = new List<(string, string, Color32, string, string, Color32, bool)>();
        foreach (EstatesClause clause in _state.clauses)
        {
            string note = clause.until >= 0d ? F("years_left", Mathf.Max(1, Mathf.CeilToInt((float)((clause.until - World.world.getCurWorldTime()) / 60d)))) : L("clause_" + clause.key + "_note");
            rows.Add((ClauseIcon(clause.key), clause.key, Tones[clause.estate], note, clause.broken > 0 ? F("broken", clause.broken) : L("kept"),
                clause.broken > 0 ? ShellColors.Red : ShellColors.Green, clause.broken > 0));
        }
        foreach (string charter in new[] { ThroneWarRules.Tax, ThroneWarRules.Church })
        {
            int cities = _realm.cities.Count(city => city?.data != null && city.GetOrCreate().throne_charter == charter && ThroneWarSystem.CharterFactor(city) < 1f);
            if (cities > 0) rows.Add((charter == ThroneWarRules.Tax ? "cash_coins" : "latin_cross", "throne_" + charter, ShellColors.Trim, F("throne_note", cities), L("kept"), ShellColors.Green, false));
        }
        return rows;
    }

    private void DrawRoad(Pane card)
    {
        card.Icon("diet", 0f, 4f);
        card.Text(L("road_parliament"), 36f, -2f, 300f, 22f, ShellColors.Gold, 16f);
        card.Text(L("road_parliament_note"), 36f, 19f, card.W / 2f - 40f, 20f, ShellColors.Muted, 14f);
        card.Icon("west_crown", card.W - 28f, 4f);
        card.Text(L("road_absolute"), card.W - 336f, -2f, 300f, 22f, ShellColors.Gold, 16f, TextAnchor.MiddleRight);
        card.Text(L("road_absolute_note"), card.W / 2f, 19f, card.W / 2f - 36f, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        card.Bar(0f, 56f, card.W, 14f, (0.28f, Tones[2]), (0.44f, ShellColors.Hex(0x62665A)), (0.28f, Tones[0]));
        float at = EstatesSystem.Position(_realm) / 100f;
        card.Icon("west_crown", Mathf.Clamp(card.W * at - 14f, 0f, card.W - 28f), 40f);
        float y = card.H - 24f;
        card.Text(F("road_pacts", _state.clauses.Count), 0f, y, 200f, 22f, ShellColors.Muted, 14f);
        card.Text(L(_state.road == EstatesRules.Parliament ? "road_now_parliament" : _state.road == EstatesRules.Absolute ? "road_now_absolute" : "road_now_shared"), 200f, y, card.W - 400f, 22f,
            ShellColors.Orange, 15f, TextAnchor.MiddleCenter);
        card.Text(F("road_forced", _state.forced), card.W - 200f, y, 200f, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        card.Hit(0f, 0f, card.W / 2f, card.H, null, L("road_parliament"), L("road_parliament_tip"));
        card.Hit(card.W / 2f, 0f, card.W / 2f, card.H, null, L("road_absolute"), L("road_absolute_tip"));
    }

    private void DrawLeagueMap(Pane page, float y, float width, float height, List<City> joined, List<City> wavering, List<City> loyal)
    {
        Kingdom rebel = _state.war >= 0L ? World.world.kingdoms.get(_state.realm) : null;
        if (rebel?.data != null && !rebel.isRekt()) joined = rebel.cities.Where(city => city?.data != null).ToList();
        List<City>[] sides = { joined, wavering, loyal };
        Pane card = page.Card(0f, y, width, height, L("league"), "kite_shield", F("cities", sides.Sum(side => side.Count)));
        var stand = new Dictionary<City, int>();
        for (int i = 0; i < sides.Length; i++)
            foreach (City city in sides[i]) stand[city] = i;
        var focus = new HashSet<Kingdom>(stand.Keys.Select(city => city.kingdom).Where(kingdom => kingdom != null)) { _realm };
        ShellMap.Cities(card, 0f, 0f, card.W, card.H - 28f, "estates_league", focus, L("map_hint"),
            city => stand.TryGetValue(city, out int side) ? Lands[side] : null, null, stand.ContainsKey,
            city => city == _realm.capital ? ShellArt.Icon("west_crown") : null,
            city => stand.TryGetValue(city, out int side) ? city.GetCityName() + LM.Get("punct_colon") + L("side_" + side) : city.GetCityName(),
            city => EmpireCraft.Scripts.UI.Windows.KingdomOverviewWindow.Open(city.kingdom));
        float share = card.W / 3f;
        for (int i = 0; i < 3; i++)
        {
            card.Fill(i * share, card.H - 16f, 10f, 10f, Lands[i]);
            card.Text($"{L("side_" + i)} {sides[i].Count}", i * share + 16f, card.H - 23f, share - 18f, 24f, ShellColors.Text, 14f);
        }
    }

    private void DrawLeague(Pane card, List<City> joined, List<City> wavering)
    {
        bool war = _state.war >= 0L;
        City seat = war ? null : EstatesSystem.Leader(joined);
        PersonView leader = war ? World.world.kingdoms.get(_state.realm) is { } rebel && rebel.data != null ? rebel.RulerPerson() : default : seat?.LeaderPerson() ?? default;
        float rise = EstatesRules.Config.rise_at;
        string state = war ? L("risen") : F("rises_at", (int)rise);
        float said = Pane.TextWidth(state, 14f) + 4f;
        if (leader.Exists)
        {
            card.Avatar(leader, 0f, 0f, 48f, null, () => ShellPeople.Open(leader));
            card.Text(F("leader", leader.Name), 58f, 2f, card.W - 62f - said, 24f, Words[0], 16f);
            if (seat != null) card.Text(F("leader_note", RoyalPower.Holdings(seat).Count, UIHelper.ShortCount(RoyalPower.HoldingTroops(seat))), 58f, 26f, card.W - 60f, 20f, ShellColors.Muted, 14f);
        }
        else card.Text(L("no_leader"), 0f, 10f, card.W - said, 26f, ShellColors.Muted, 15f);
        card.Text(state, card.W - said, 2f, said, 24f, ShellColors.Orange, 14f, TextAnchor.MiddleRight);

        const float label = 56f, value = 96f;
        float wide = card.W - label - value - 6f;
        card.Text(L("momentum"), 0f, 54f, label, 26f, ShellColors.Text, 14f);
        card.Bar(label, 61f, wide, 12f, (_state.league / 100f, ShellColors.Against), (1f - _state.league / 100f, ShellColors.Trough));
        card.Fill(label + wide * rise / 100f, 60f, 2f, 14f, ShellColors.Gold);
        card.Text(Mathf.RoundToInt(_state.league).ToString(), card.W - value, 54f, value, 26f, PageBits.Worry(_state.league), 15f, TextAnchor.MiddleRight);
        card.Hit(0f, 54f, card.W, 26f, null, L("momentum"), F("league_tip", (int)rise));
        (float ours, float crown) = EstatesSystem.Forces(_realm, _state, joined);
        float all = Mathf.Max(1f, ours + crown);
        card.Text(L("might"), 0f, 80f, label, 26f, ShellColors.Text, 14f);
        card.Bar(label, 87f, wide, 12f, (ours / all, Lands[0]), (crown / all, Lands[2]));
        card.Text($"{UIHelper.ShortCount((long)ours)} : {UIHelper.ShortCount((long)crown)}", card.W - value, 80f, value, 26f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
        card.Hit(0f, 80f, card.W, 26f, null, L("might"), L("might_tip"));

        if (war)
        {
            card.Text(L("war_note"), 0f, 112f, card.W, card.H - 112f, ShellColors.Muted, 14f, TextAnchor.UpperLeft);
            return;
        }
        long price = EstatesSystem.CourtPrice(_realm, wavering.Count), balance = _realm.GetTreasuryBalance();
        float half = (card.W - 6f) / 2f, foot = card.H - 72f;
        card.Button(L("act_reaffirm"), 0f, foot, half, 32f, () => Act(() => EstatesSystem.Reaffirm(_realm)), false, _state.league > 0f, L("act_reaffirm"), L("act_reaffirm_tip"));
        card.Button(_state.owed > 0L ? F("act_refund_sum", Money(_state.owed)) : L("act_refund"), half + 6f, foot, half, 32f, () => Act(() => EstatesSystem.Refund(_realm)), true,
            EstatesSystem.CanRefund(_realm), L("act_refund"), L(_state.owed <= 0L ? "act_refund_none" : "act_refund_tip"));
        card.Button(L("act_court"), 0f, foot + 38f, half, 32f, () => Act(() => EstatesSystem.Court(_realm)), true, wavering.Count > 0 && balance >= price, L("act_court"),
            wavering.Count == 0 ? L("act_court_none") : F("act_court_tip", wavering.Count, Money(price), EstatesRules.Config.court_years));
        card.Button(L("act_strike"), half + 6f, foot + 38f, half, 32f, () => Act(() => EstatesSystem.Strike(_realm)), true, seat != null, L("act_strike"),
            L(seat == null ? "act_strike_none" : "act_strike_tip"));
    }
}
