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

// 市镇(西方封建国家，见 Merchants)：市镇(谁求特许状、各市动静、谁快自立)、商盟(航路、禁运、钱庄)、佣兵(行市、合约、欠饷的下场)、名家(陈列厅、供养、各城文风)
public sealed partial class TownsPage
{
    public const string Id = "towns_page";

    private const int Towns = 0, League = 1, Hired = 2, Art = 3;
    private const float Gap = 8f;

    // 求特许状、受过特许、将自立
    private static readonly Color32 Asking = ShellColors.Hex(0xC9A23E), Granted = ShellColors.Hex(0x4C7A55), Rising = ShellColors.Hex(0x8D3F2C),
        Rich = ShellColors.Hex(0xB08A3E), Poor = ShellColors.Hex(0x35435A);

    private readonly Action _redraw;
    private int _tab, _level;
    private long _city = -1L;
    private Kingdom _realm;

    public TownsPage(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _tab = Towns;
        _city = -1L;
        _level = 0;
        _company = -1L;
        _hall = _work = -1L;
    }

    public static bool Shown(Kingdom kingdom) => Merchants.Western(kingdom);

    // 目录上标红：几座市在求特许状，欠着哪几团佣兵的饷
    public static int Alarm(Kingdom kingdom) => !Shown(kingdom) ? 0
        : kingdom.cities.Count(city => TownCharterSystem.Of(city)?.want > 0) + MercenarySystem.HiredBy(kingdom).Count(company => company.owed > 0);

    private static string L(string key) => LM.Get("towns_" + key);
    private static string F(string key, params object[] args) => string.Format(LM.Get("towns_" + key), args);
    private static string Money(long value) => MoneyDisplay.Format(value);
    private static string Count(float value) => UIHelper.ShortCount((long)value);

    public void Draw(RealmShell shell, Kingdom realm)
    {
        _realm = realm;
        Pane page = shell.OpenPage();
        void Turn(int tab)
        {
            _tab = tab;
            _redraw();
        }
        long balance = realm.GetTreasuryBalance();
        if (_tab == Art && !RenaissanceRules.Config.enabled) _tab = Towns;
        var tabs = new List<(string, bool, UnityEngine.Events.UnityAction)>
        {
            (L("tab_towns"), _tab == Towns, () => Turn(Towns)), (L("tab_league"), _tab == League, () => Turn(League)), (L("tab_hired"), _tab == Hired, () => Turn(Hired))
        };
        if (RenaissanceRules.Config.enabled) tabs.Add((L("tab_art"), _tab == Art, () => Turn(Art)));
        if (_tab == Art)
        {
            List<City> cities = RenaissanceSystem.CitiesOf(realm);
            List<ArtWork> held = cities.SelectMany(RenaissanceSystem.WorksIn).ToList();
            DrawArt(page, RealmShell.Head(page, tabs.ToArray(),
                ("palette", F("art_masters", cities.Count(city => RenaissanceSystem.MasterIn(city) != null)), ShellColors.Text, null),
                ("open_book", F("art_works", held.Count), ShellColors.Text, null), ("sun", F("art_greats", held.Count(work => work.great)), ShellColors.Text, null)), cities);
            return;
        }
        float top = RealmShell.Head(page, tabs.ToArray(), ("cash_coins", Money(balance), balance <= 0L ? ShellColors.Red : ShellColors.Text, LM.Get("estates_treasury_tip")),
            ("west_crown", string.Format(LM.Get("estates_power"), Mathf.RoundToInt(RoyalPower.Of(realm))), ShellColors.Text, LM.Get("estates_power_tip")));
        if (_tab == League) DrawLeague(page, top);
        else if (_tab == Hired) DrawHired(page, top);
        else DrawTowns(page, top);
    }

    private void Act(Action act)
    {
        MembershipCooldown.ByGod(act);
        _redraw();
    }

    private void DrawTowns(Pane page, float top)
    {
        List<City> towns = TownCharterSystem.Applies(_realm) ? TownCharterSystem.Towns(_realm) : new List<City>();
        if (towns.Count == 0)
        {
            Pane none = page.Card(0f, top, page.W, page.H - top, L("towns"), "market");
            none.Empty("money_bag", L("towns_none"));
            none.Text(F("towns_none_hint", MerchantRules.Config.min_cities), 0f, none.H / 2f + 46f, none.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            return;
        }
        // 求特许状的排前头，其次快自立的，再次有钱的
        towns = towns.OrderByDescending(city => TownCharterSystem.Of(city)?.want > 0).ThenByDescending(city => TownCharterSystem.Of(city)?.autonomy ?? 0f)
            .ThenByDescending(Merchants.Cash).ToList();
        City picked = towns.FirstOrDefault(city => city.id == _city) ?? towns[0];
        const float foot = 58f, list = 226f, map = 494f;
        float upper = page.H - top - foot - list - Gap * 2f;
        DrawTownMap(page.Card(0f, top, map, upper, L("towns"), "market", F("count", towns.Count)), towns, picked);
        DrawPetition(page.Card(map + Gap, top, page.W - map - Gap, upper, F(TownCharterSystem.Of(picked)?.want > 0 ? "asks" : "charter_of", picked.GetCityName()), "edict"), picked);
        top += upper + Gap;
        DrawTownList(page.Card(0f, top, page.W, list, L("states"), "shop_sign", L("states_note")), towns, picked);
        DrawRising(page.WholeCard(0f, page.H - foot, page.W, foot), towns);
    }

    private void Pick(City city)
    {
        _city = city.id;
        _level = 0;
        _redraw();
    }

    private void DrawTownMap(Pane card, List<City> towns, City picked)
    {
        var known = new HashSet<City>(towns);
        ShellMap.Cities(card, 0f, 0f, card.W, card.H - 26f, "towns_map", new[] { _realm }, L("map_hint"),
            city => city.kingdom == _realm ? RealmMiniMap.Mix(Poor, Rich, Mathf.Clamp01(CityConstructionSystem.Wealth(city) * 1.4f)) : null, null, city => city.kingdom == _realm,
            city => known.Contains(city) ? ShellArt.Icon(TownCharterSystem.Of(city)?.want > 0 ? "edict" : TownCharterSystem.Charter(city) > 0 ? "money_bag" : "shop_sign")
                : city == _realm.capital ? ShellArt.Icon("west_crown") : null,
            city => city.GetCityName() + LM.Get("punct_colon") + (known.Contains(city) ? Status(city).text : L("plain")), city =>
            {
                if (known.Contains(city)) Pick(city);
            });
        (string icon, string text)[] legend = { ("edict", L("legend_asking")), ("money_bag", L("legend_granted")), ("shop_sign", L("legend_plain")) };
        float share = card.W / 5f, y = card.H - 22f;
        for (int i = 0; i < legend.Length; i++) card.IconText(legend[i].icon, legend[i].text, i * share * 1.15f, y - 4f, ShellColors.Text, 14f, share * 1.1f);
        card.Fill(share * 3.6f, y + 4f, 10f, 10f, Rich);
        card.Text(L("rich"), share * 3.6f + 15f, y - 2f, share * 0.6f, 22f, ShellColors.Text, 14f);
        card.Fill(share * 4.3f, y + 4f, 10f, 10f, Poor);
        card.Text(L("poor"), share * 4.3f + 15f, y - 2f, share * 0.6f, 22f, ShellColors.Text, 14f);
    }

    private static (string text, Color32 color) Status(City city)
    {
        TownState town = TownCharterSystem.Of(city);
        if (town?.want > 0) return (L("asking"), ShellColors.Gold);
        if (town != null && town.autonomy >= MerchantRules.Config.rise_at * 0.75f) return (L("rising"), ShellColors.Red);
        if (town != null && town.autonomy >= 30f) return (L("sullen"), ShellColors.Orange);
        return (L("calm"), ShellColors.Green);
    }

    private static string Kind(City city) => L(NavySystem.IsPort(city) ? "port" : "inland");
    private static string CharterIcon(int level) => level switch { MerchantRules.Market => "market", MerchantRules.Commune => "edict", _ => "broken_chain" };

    // 求特许状：三档摆出来，准许、加价、回绝；没在求的看它受过什么
    private void DrawPetition(Pane card, City city)
    {
        TownState town = TownCharterSystem.Of(city) ?? new TownState();
        PersonView mayor = city.LeaderPerson();
        card.Avatar(mayor, 0f, 0f, 48f, null, mayor.Exists ? () => ShellPeople.Open(mayor) : null, _realm);
        card.Text(mayor.Exists ? F("mayor", mayor.Name) : L("no_mayor"), 58f, 2f, card.W - 58f, 24f, ShellColors.Text, 16f);
        card.Text(F("town_facts", Kind(city), Money(Merchants.Cash(city))), 58f, 26f, card.W - 58f, 20f, ShellColors.Muted, 14f);
        bool asking = town.want > 0;
        int chosen = asking ? _level > town.charter && _level <= town.want ? _level : town.want : 0;
        float y = 56f, cellH = Mathf.Min(54f, (card.H - 56f - 44f) / 3f - 6f);
        for (int level = MerchantRules.Market; level <= MerchantRules.Free; level++, y += cellH + 6f)
        {
            int at = level;
            bool held = town.charter >= level, open = asking && level > town.charter && level <= town.want;
            Pane cell = card.Cell(0f, y, card.W, cellH, asking ? level == chosen : level == town.charter);
            cell.Icon(CharterIcon(level), 10f, cellH / 2f - 14f, 28f, !open && !held);
            cell.Text(LM.Get("town_charter_" + level), 48f, cellH / 2f - 24f, cell.W - 200f, 24f, open && level == chosen || held ? ShellColors.Gold : open ? ShellColors.Text : ShellColors.Locked, 16f);
            cell.Text(L($"level_{level}_note"), 48f, cellH / 2f, cell.W - 190f, 20f, ShellColors.Muted, 14f);
            if (held) cell.Text(L("held"), cell.W - 150f, cellH / 2f - 12f, 142f, 24f, ShellColors.Green, 14f, TextAnchor.MiddleRight);
            else
            {
                cell.Text("+" + Money(TownCharterSystem.Fee(city, level)), cell.W - 150f, cellH / 2f - 24f, 142f, 24f, open ? ShellColors.Green : ShellColors.Locked, 14f, TextAnchor.MiddleRight);
                cell.Text(L($"level_{level}_cost"), cell.W - 150f, cellH / 2f, 142f, 20f, open ? ShellColors.Red : ShellColors.Locked, 14f, TextAnchor.MiddleRight);
            }
            cell.Hit(0f, 0f, cell.W, cellH, open ? () =>
            {
                _level = at;
                _redraw();
            } : null, LM.Get("town_charter_" + level), L($"level_{level}_tip"));
        }
        float third = (card.W - 12f) / 3f, foot = card.H - 34f;
        if (asking)
        {
            card.Button(L("act_grant"), 0f, foot, third, 34f, () => Act(() => TownCharterSystem.Grant(city, chosen)), false, true, L("act_grant"), L("act_grant_tip"));
            card.Button(L("act_raise"), third + 6f, foot, third, 34f, () => Act(() => TownCharterSystem.Raise(city)), true, !town.raised, L("act_raise"), L(town.raised ? "act_raised" : "act_raise_tip"));
            card.Button(L("act_refuse"), (third + 6f) * 2f, foot, third, 34f, () => Act(() => TownCharterSystem.Refuse(city)), true, true, L("act_refuse"), L("act_refuse_tip"));
            return;
        }
        card.Text(town.since >= 0d ? F("since", PageBits.Ago(town.since)) : L("never"), 0f, foot, card.W - 190f, 34f, ShellColors.Muted, 14f);
        bool can = TownCharterSystem.Askable(city);
        card.Button(L("act_ask"), card.W - 180f, foot, 180f, 34f, () => Act(() => TownCharterSystem.Ask(city)), true, can, L("act_ask"), L(can ? "act_ask_tip" : "act_ask_none"));
    }

    private void DrawTownList(Pane card, List<City> towns, City picked)
    {
        const float width = 238f;
        float step = width + 6f, most = Mathf.Max(1L, towns.Max(Merchants.Cash));
        int columns = Mathf.Max(1, Mathf.FloorToInt((card.W + 6f) / step)), rows = (towns.Count + columns - 1) / columns;
        float height = card.H, wide = (card.W - 6f * (columns - 1)) / columns;
        Pane pane = rows > 1 ? card.Scroll(0f, 0f, card.W, card.H, rows * (height + 6f) - 6f, "towns_list") : card;
        for (int i = 0; i < towns.Count; i++)
        {
            City city = towns[i];
            TownState town = TownCharterSystem.Of(city) ?? new TownState();
            PersonView mayor = city.LeaderPerson();
            (string mood, Color32 tone) = Status(city);
            Pane cell = pane.Cell(i % columns * (wide + 6f), i / columns * (height + 6f), wide, height, city == picked);
            cell.Fill(0f, 0f, wide, 3f, town.want > 0 ? Asking : town.autonomy >= 60f ? Rising : town.charter > 0 ? Granted : ShellColors.Rule);
            cell.Avatar(mayor, 9f, 10f, 44f, null, null, _realm);
            float said = Pane.TextWidth(mood, 14f) + 4f;
            cell.Text(city.GetCityName(), 60f, 9f, wide - 70f - said, 24f, ShellColors.Gold, 16f);
            cell.Text(mood, wide - said - 8f, 9f, said, 24f, tone, 14f, TextAnchor.MiddleRight);
            cell.Text(Kind(city), 60f, 32f, wide - 68f, 20f, ShellColors.Muted, 14f);
            long cash = Merchants.Cash(city);
            cell.Icon("cash_coins", 9f, 62f, 24f);
            cell.Bar(40f, 69f, wide - 50f, 10f, (cash / most, Rich));
            float half = (wide - 18f) / 2f;
            cell.Text(F("cash", Money(cash)), 9f, 90f, half, 20f, ShellColors.Muted, 14f);
            cell.Text(F("guard", Count(RoyalPower.PrivateTroops(city))), 9f + half, 90f, half, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            string deal = town.want > 0 ? F("wants", LM.Get("town_charter_" + town.want)) : town.charter > 0 ? LM.Get("town_charter_" + town.charter)
                : town.refused > 0 ? F("refused", town.refused) : L("no_charter");
            string due = town.due > 0L ? F("due", Money(town.due)) : "";
            float dues = Pane.TextWidth(due, 14f) + 4f;
            cell.Text(deal, 9f, 118f, wide - 20f - dues, 24f, ShellColors.Text, 15f);
            cell.Text(due, wide - dues - 8f, 118f, dues, 24f, ShellColors.Green, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, wide, height, () => Pick(city), city.GetCityName(), F("town_tip", Mathf.RoundToInt(town.autonomy), town.refused, town.forced) +
                string.Concat(GuildSystem.Lines(city).Select(line => "\n" + line)) +
                string.Concat(RenaissanceSystem.Lines(city).Select(line => "\n" + line.label + LM.Get("punct_colon") + line.text)));
        }
    }

    // 最快自立的那一座
    private void DrawRising(Pane bar, List<City> towns)
    {
        City city = towns.OrderByDescending(item => TownCharterSystem.Of(item)?.autonomy ?? 0f).First();
        float value = TownCharterSystem.Of(city)?.autonomy ?? 0f, rise = MerchantRules.Config.rise_at, middle = bar.H / 2f;
        bar.Icon("broken_chain", 12f, middle - 14f);
        string name = city.GetCityName(), label = L("momentum"), note = L("rise_note"), score = $"{Mathf.RoundToInt(value)} / {(int)rise}";
        float at = 50f, named = Pane.TextWidth(name, 16f) + 8f, labelled = Pane.TextWidth(label, 14f) + 12f, noted = Pane.TextWidth(note, 14f) + 6f;
        bar.Text(name, at, middle - 12f, named, 24f, ShellColors.Gold, 16f);
        at += named;
        bar.Text(label, at, middle - 12f, labelled, 24f, ShellColors.Muted, 14f);
        at += labelled;
        float right = bar.W - 14f - noted;
        bar.Text(note, right, middle - 12f, noted, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        right -= 74f;
        bar.Text(score, right, middle - 12f, 68f, 24f, PageBits.Worry(value), 15f, TextAnchor.MiddleCenter);
        float wide = Mathf.Max(40f, right - at - 10f);
        bar.Bar(at, middle - 6f, wide, 12f, (value / 100f, PageBits.WorryBar(value)), (1f - value / 100f, ShellColors.Trough));
        bar.Fill(at + wide * rise / 100f, middle - 7f, 2f, 14f, ShellColors.Gold);
        bar.Hit(0f, 0f, bar.W, bar.H, () => Pick(city), F("rising_of", name), L("momentum_tip"));
    }
}
