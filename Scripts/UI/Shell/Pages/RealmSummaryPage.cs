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
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 王国总览的「概要」，一屏看完：疆域图、国力六项、眼下要紧的事、朝中要人、与别国的往来(宗主、属国、盟友、敌国各排一行旗)
public sealed partial class RealmSummaryPage
{
    // 去本窗口的哪一页
    private readonly Action<string> _open;
    private Kingdom _realm;

    public RealmSummaryPage(Action<string> open) => _open = open;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    public void Draw(RealmShell shell, Kingdom realm, List<War> wars, string standing, (string text, bool on, UnityAction action)[] tabs)
    {
        _realm = realm;
        if (TallLayout.On)
        {
            DrawTall(shell.OpenTall(), wars, standing, tabs);
            return;
        }
        Pane page = shell.OpenPage();
        float top = RealmShell.Head(page, tabs, PageBits.WithCaste(realm,
            ("banners", standing, ShellColors.Gold, null),
            ("calendar", string.Format(LM.Get("annals_years"), RealmAge.Years(realm)), ShellColors.Text, null)));
        const float left = 546f, upper = 412f;
        float x = left + 8f, right = page.W - x, below = top + upper + 8f, lower = page.H - below;
        DrawLand(page.Card(0f, top, left, upper, LM.Get("empire_rail_territory"), "title", string.Format(LM.Get("empire_cities_value"), realm.countCities())));
        DrawPower(page, x, top, right, 244f);
        DrawUrgent(page, x, top + 252f, right, upper - 252f, wars);
        DrawCourt(page.Card(0f, below, left, lower, LM.Get("realm_court"), "palace"));
        DrawTies(page.Card(x, below, right, lower, LM.Get("realm_ties"), "envoy"), wars);
    }

    private void DrawLand(Pane card)
    {
        var focus = new HashSet<Kingdom> { _realm };
        ShellMap.Realms(card, 0f, 0f, card.W, card.H, "realm:" + _realm.id, focus, LM.Get("mini_map_zoom_hint"), kingdom => kingdom.GetKingdomFullName(),
            kingdom =>
            {
                if (kingdom != _realm && Alive(kingdom)) KingdomOverviewWindow.Open(kingdom);
            });
    }

    // 六个主要的数；点了去哪一页(空 = 点不动)
    private (string icon, string name, string value, Color32 color, string more, Color32 moreColor, string page)[] Figures()
    {
        bool ledger = TreasurySystem.Enabled(_realm);
        long balance = ledger ? TreasurySystem.Report(_realm).operating_balance : 0L;
        double corruption = CorruptionSystem.GetRate(_realm);
        return new (string icon, string name, string value, Color32 color, string more, Color32 moreColor, string page)[]
        {
            ("crown", LM.Get("kov_kpi_power"), UIHelper.ShortCount(_realm.GetNationalPower()), ShellColors.Gold, "", ShellColors.Muted, null),
            ("people", LM.Get("kov_kpi_population"), UIHelper.ShortCount(_realm.getPopulationPeople()), ShellColors.Text, "", ShellColors.Muted, null),
            ("helmet", LM.Get("kov_kpi_army"), UIHelper.ShortCount(_realm.countTotalWarriors()), ShellColors.Text, "", ShellColors.Muted, KingdomOverviewWindow.Military),
            ("cash_coins", LM.Get("label_national_treasury"), MoneyDisplay.Format(ledger ? _realm.GetTreasuryBalance() : _realm.GetMoney()), ShellColors.Text,
                ledger ? (balance > 0 ? "+" : "") + MoneyDisplay.Format(balance) : "", balance < 0 ? ShellColors.Red : ShellColors.Green, KingdomOverviewWindow.Affairs),
            ("wheat", LM.Get("granary"), UIHelper.ShortCount(GranarySystem.Stock(_realm)), ShellColors.Text, "", ShellColors.Muted, null),
            ("chain", LM.Get("empire_rail_corruption"), $"{corruption:P0}", corruption >= 0.5d ? ShellColors.Red : ShellColors.Text, "", ShellColors.Muted, null)
        };
    }

    private void DrawPower(Pane page, float x, float y, float width, float height)
    {
        double power = _realm.GetNationalPower();
        int rank = 1 + World.world.kingdoms.list.Count(other => other != _realm && Alive(other) && !other.isNeutral() && other.GetNationalPower() > power);
        Pane card = page.Card(x, y, width, height, LM.Get("kov_kpi_power"), "staff", string.Format(LM.Get("empire_rank_value"), rank));
        var cells = Figures();
        float cell = (card.W - 6f) / 2f, tall = (card.H - 12f) / 3f;
        for (int i = 0; i < cells.Length; i++)
        {
            var item = cells[i];
            Pane box = card.Cell(i % 2 * (cell + 6f), i / 2 * (tall + 6f), cell, tall);
            box.Icon(item.icon, 10f, (tall - 28f) / 2f);
            box.Text(item.name, 46f, 5f, cell - 50f, 20f, ShellColors.Muted, 14f);
            float wide = Mathf.Min(cell - 50f, Pane.TextWidth(item.value, 18f) + 2f);
            box.Text(item.value, 46f, 25f, wide, 26f, item.color, 18f);
            if (item.more.Length > 0) box.Text(item.more, 46f + wide + 6f, 27f, cell - 56f - wide, 22f, item.moreColor, 14f);
            string to = item.page;
            if (to != null) box.Hit(0f, 0f, cell, tall, () => _open(to));
        }
    }

    // ───────── 眼下 ─────────
    private IEnumerable<(string icon, string text, Color32 color, string go, UnityAction open)> Urgent(List<War> wars)
    {
        if (!_realm.HasRulerPerson())
            yield return ("crown", LM.Get("realm_urgent_throne"), ShellColors.Red, LM.Get("scheme_page"), () => _open(KingdomOverviewWindow.Schemes));
        if (wars.Count > 0)
        {
            War war = wars[0];
            Kingdom foe = war.isAttacker(_realm) ? war.main_defender : war.main_attacker;
            yield return ("swords", string.Format(LM.Get("empire_urgent_war"), foe?.GetKingdomName() ?? "?", wars.Count), ShellColors.Red,
                LM.Get("kingdom_military"), () => _open(KingdomOverviewWindow.Military));
        }
        if (SchismSystem.StatusText(_realm) is string schism)
            yield return ("broken_chain", schism, ShellColors.Orange, LM.Get("affairs_page"), () => _open(KingdomOverviewWindow.Affairs));
        if (TreasurySystem.Enabled(_realm))
        {
            long funds = _realm.GetTreasuryBalance();
            if (funds <= 0L)
                yield return ("cash_coins", LM.Get("empire_urgent_broke"), ShellColors.Red, LM.Get("affairs_page"), () => _open(KingdomOverviewWindow.Affairs));
            else if (TreasurySystem.Report(_realm).operating_balance < 0L)
                yield return ("cash_coins", LM.Get("empire_urgent_deficit"), ShellColors.Orange, LM.Get("affairs_page"), () => _open(KingdomOverviewWindow.Affairs));
        }
        if (Hereditary() && _realm.HasRulerPerson() && !_realm.GetHeirPerson().Alive)
            yield return ("phoenix", LM.Get("empire_urgent_heir"), ShellColors.Orange, LM.Get("annals_title"), () => _open(KingdomOverviewWindow.Annals));
        if (CorruptionSystem.GetRate(_realm) >= 0.5d)
            yield return ("chain", LM.Get("realm_urgent_corruption"), ShellColors.Orange, LM.Get("kov_open_law"), () => _open(KingdomOverviewWindow.Law));
    }

    private bool Hereditary() => _realm.GetRegime()?.type is not (RegimeType.Modern or RegimeType.Transmigrant or RegimeType.ClassicalRepublic);

    private void DrawUrgent(Pane page, float x, float y, float width, float height, List<War> wars)
    {
        List<(string icon, string text, Color32 color, string go, UnityAction open)> urgent = Urgent(wars).ToList();
        Pane card = page.Card(x, y, width, height, LM.Get("empire_urgent_title"), "heat_flag", urgent.Count > 0 ? urgent.Count.ToString() : null);
        if (urgent.Count == 0)
        {
            card.Text(LM.Get("empire_urgent_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        Pane list = card.Scroll(0f, 0f, card.W, card.H, urgent.Count * 39f - 5f);
        for (int i = 0; i < urgent.Count; i++)
        {
            var item = urgent[i];
            Pane line = list.Cell(0f, i * 39f, list.W, 34f);
            float go = Pane.TextWidth(item.go + " ›") + 4f;
            line.Icon(item.icon, 9f, 3f);
            line.Text(item.text, 44f, 0f, line.W - 60f - go, 34f, item.color);
            line.Text(item.go + " ›", line.W - go - 8f, 0f, go, 34f, ShellColors.Muted, 16f, TextAnchor.MiddleRight);
            line.Hit(0f, 0f, line.W, 34f, item.open);
        }
    }

    // ───────── 朝中要人 ─────────
    // 君主、储君之后：兵最多的将领、派系首领、都城城主，同一人只列一回
    private List<(string title, PersonView person, Sprite badge)> Notables()
    {
        var result = new List<(string title, PersonView person, Sprite badge)>
        {
            (LM.Get("village_statistics_king"), _realm.RulerPerson(), ShellArt.Icon("crown"))
        };
        if (Hereditary()) result.Add((LM.Get("empire_heir"), _realm.GetHeirPerson(), ShellArt.Icon("phoenix")));
        var seen = new HashSet<long>(result.Where(item => item.person.Alive).Select(item => item.person.Id));
        void Add(string title, PersonView person, Sprite badge)
        {
            if (result.Count < 4 && person.Alive && seen.Add(person.Id)) result.Add((title, person, badge));
        }
        if (CorpsSystem.Enabled)
            foreach (CorpsData corps in CorpsSystem.Of(_realm).OrderByDescending(corps => corps.strength).Take(1))
                Add(CorpsSystem.Name(corps), CorpsSystem.GeneralView(corps), ShellArt.Icon("helmet"));
        foreach (FixedFaction faction in _realm.GetRegime()?.GetPlayerFactions() ?? new List<FixedFaction>())
            Add(faction.Name, faction.GetLeaderPerson(), ShellArt.Emblem(faction, _realm));
        foreach (City city in _realm.cities.Where(city => city?.data != null && !city.isRekt()).OrderByDescending(city => city == _realm.capital)
                     .ThenByDescending(city => city.getPopulationPeople()))
            Add(city.GetCityName(), city.LeaderPerson(), ShellArt.Icon("city"));
        return result;
    }

    private void DrawCourt(Pane card)
    {
        List<(string title, PersonView person, Sprite badge)> people = Notables();
        float cell = (card.W - 6f) / 2f, tall = (card.H - 6f) / 2f;
        for (int i = 0; i < people.Count; i++)
        {
            (string title, PersonView person, Sprite badge) = people[i];
            Pane box = card.Cell(i % 2 * (cell + 6f), i / 2 * (tall + 6f), cell, tall);
            box.Text(title, 72f, 10f, cell - 112f, 22f, ShellColors.Gold, 15f);
            box.Text(person.Alive ? person.Name : "—", 72f, 32f, cell - 112f, 24f);
            string note = person.Alive ? string.Join(" · ", new[] { ShellPeople.Peerage(person), string.Format(LM.Get("realm_age"), person.Age) }
                .Where(part => !string.IsNullOrWhiteSpace(part))) : LM.Get("office_vacant");
            box.Text(note, 72f, 56f, cell - 78f, 22f, person.Alive ? ShellColors.Muted : ShellColors.Orange, 14f);
            box.Picture(badge, cell - 36f, (tall - 28f) / 2f, 28f, 28f);
            PersonView who = person;
            if (person.Alive) box.Hit(0f, 0f, cell, tall, () => ShellPeople.Open(who), person.Name, ShellPeople.Rank(person));
            box.Avatar(person, 10f, (tall - 52f) / 2f, 52f);
        }
    }

    // ───────── 往来 ─────────
    // 宗主：傀儡、帝国治下、朝贡、殖民地、封建附庸，依次认头一个
    private Kingdom Lord()
    {
        if (PuppetStateSystem.Master(_realm) is { } master) return master;
        Empire empire = _realm.GetEmpire();
        if (empire != null && !empire.isRekt() && !empire.IsArchived()) return empire.CoreKingdom == _realm ? null : empire.CoreKingdom;
        if (_realm.HasTakenAlliance() && _realm.GetTakenAllianceEmpire() is { } suzerain && !suzerain.isRekt()) return suzerain.CoreKingdom;
        return ColonySystem.MetropoleOf(_realm) ?? FeudalVassalService.GetOverlord(_realm) ?? VassalCourt.LordOf(_realm)?.CoreKingdom;
    }

    private void DrawTies(Pane card, List<War> wars)
    {
        Kingdom lord = Lord();
        (string mood, string _) = VassalLoyalty.MoodText(_realm);
        IEnumerable<Kingdom> subjects = PuppetStateSystem.PuppetsOf(_realm).Concat(ColonySystem.ColoniesOf(_realm)).Concat(FeudalVassalService.GetDirectVassals(_realm));
        IEnumerable<Kingdom> allies = _realm.getAlliance()?.kingdoms_list ?? Enumerable.Empty<Kingdom>();
        IEnumerable<Kingdom> foes = wars.Select(war => war.isAttacker(_realm) ? war.main_defender : war.main_attacker);
        const float rows = 4f;
        float tall = (card.H - 6f * (rows - 1f)) / rows, y = 0f;
        void Line(string icon, string label, IEnumerable<Kingdom> kingdoms, string note, Color32 color)
        {
            Pane line = card.Cell(0f, y, card.W, tall);
            y += tall + 6f;
            line.Icon(icon, 9f, (tall - 28f) / 2f);
            line.Text(label, 44f, 0f, 60f, tall, color);
            List<Kingdom> shown = kingdoms.Where(kingdom => Alive(kingdom) && kingdom != _realm).Distinct().ToList();
            float x = 110f, room = line.W - 110f - 8f - (note == null ? 0f : Pane.TextWidth(note, 14f) + 8f);
            if (shown.Count == 0) line.Text("—", x, 0f, 60f, tall, ShellColors.Locked);
            int fit = Mathf.Max(1, (int)(room / 50f));
            bool more = shown.Count > fit;
            foreach (Kingdom kingdom in shown.Take(more ? fit - 1 : fit))
            {
                Kingdom target = kingdom;
                line.Flag(target, x, (tall - 31f) / 2f, 43f, () => KingdomOverviewWindow.Open(target));
                x += 50f;
            }
            if (more) line.Text("+" + (shown.Count - fit + 1), x, 0f, 46f, tall, ShellColors.Muted, 15f);
            if (note != null) line.Text(note, line.W - Pane.TextWidth(note, 14f) - 12f, 0f, Pane.TextWidth(note, 14f) + 4f, tall, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            else if (shown.Count > 0) line.Text(shown.Count.ToString(), line.W - 40f, 0f, 32f, tall, color, 16f, TextAnchor.MiddleRight);
        }
        Line("imperial_seal", LM.Get("empire_overlord"), new[] { lord }, lord == null ? LM.Get("kov_standing_independent") : WandererSystem.Note(_realm) ?? mood, ShellColors.Gold);
        Line("token", LM.Get("empire_rail_dependencies"), subjects, null, ShellColors.Text);
        Line("envoy", LM.Get("empire_rail_alliance"), allies, null, ShellColors.Green);
        Line("swords", LM.Get("empire_rail_wars"), foes, null, ShellColors.Red);
    }
}
