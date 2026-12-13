using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 王国总览的另两小页。实力：军力与财力八项、列国国力排名、各处战事、正在研究的科技、宗主与属地；
// 民生：物产、市场(与帝国国库的「工商」共用 GoodsBoard)、地图颜色
public static class RealmStrengthPage
{
    private const float Gap = 8f;

    private static string L(string key) => LM.Get(key);

    // ───────── 实力 ─────────
    public static void Draw(RealmShell shell, Kingdom realm, List<War> wars, (string text, bool on, UnityAction action)[] tabs)
    {
        Pane page = shell.OpenPage();
        float top = RealmShell.Head(page, tabs, ("swords", wars.Count > 0 ? string.Format(L("empire_rail_wars_value"), wars.Count) : L("empire_rail_peace"),
            wars.Count > 0 ? ShellColors.Red : ShellColors.Green, L("empire_rail_wars")));
        const float left = 560f, upper = 286f;
        float x = left + Gap, right = page.W - x, below = top + upper + Gap, lower = page.H - below;
        DrawForces(page.Card(0f, top, left, upper, L("kov_strength"), "staff"), realm);
        DrawRank(page.Card(x, top, right, upper, L("realm_rank_title"), "crown"), realm);
        DrawWars(page.Card(0f, below, left, lower, L("empire_rail_wars"), "swords", wars.Count > 0 ? wars.Count.ToString() : null), realm, wars);

        List<(Kingdom kingdom, string icon, string post, string line, Color32 color)> ties = Ties(realm).ToList();
        float tech = ties.Count == 0 ? lower : Mathf.Round((lower - Gap) * 0.48f);
        DrawTech(page, x, below, right, tech, realm);
        if (ties.Count == 0) return;
        Pane bonds = page.Card(x, below + tech + Gap, right, lower - tech - Gap, L("realm_ties"), "chain", ties.Count.ToString());
        Pane list = bonds.Scroll(0f, 0f, bonds.W, bonds.H, ties.Count * 46f, "realm_bonds");
        for (int i = 0; i < ties.Count; i++)
        {
            var tie = ties[i];
            Pane row = list.Cell(0f, i * 46f, list.W, 41f);
            row.Flag(tie.kingdom, 8f, 6f, 44f);
            row.Icon(tie.icon, 60f, 6f);
            row.Text(tie.kingdom.GetKingdomName(), 94f, 0f, 104f, 41f, ShellColors.Text, 15f);
            row.Text(tie.line, 202f, 0f, row.W - 210f, 41f, tie.color, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, row.W, 41f, () => KingdomOverviewWindow.Open(tie.kingdom), $"{tie.post} · {tie.kingdom.GetKingdomFullName()}", tie.line);
        }
    }

    private static void DrawForces(Pane card, Kingdom realm)
    {
        bool ledger = TreasurySystem.Enabled(realm);
        long balance = ledger ? TreasurySystem.Report(realm).operating_balance : 0L;
        double corruption = CorruptionSystem.GetRate(realm);
        int level = WarScopeSystem.Level(realm), battles = FrontSystem.Battles.Values.Count(battle => battle.attacker_id == realm.id || battle.defender_id == realm.id);
        List<CorpsData> corps = CorpsSystem.Enabled ? CorpsSystem.Of(realm) : null;
        var cells = new (string icon, string name, string value, Color32 color)[]
        {
            ("helmet", L("kov_kpi_army"), UIHelper.ShortCount(realm.countTotalWarriors()), ShellColors.Text),
            ("flag", L("corps_kpi_count"), corps == null ? "—" : $"{corps.Count} · {CorpsSystem.ShortStrength(corps.Sum(entry => entry.strength))}", ShellColors.Text),
            ("heat_flag", L("kov_mobilization"), L("kov_mobilization_" + level), level > 0 ? ShellColors.Red : ShellColors.Text),
            ("swords", L("corps_kpi_battles"), battles.ToString(), battles > 0 ? ShellColors.Red : ShellColors.Muted),
            ("cash_coins", L("label_national_treasury"), MoneyDisplay.Format(ledger ? realm.GetTreasuryBalance() : realm.GetMoney()), ShellColors.Gold),
            ("sentencing", L("kov_balance"), ledger ? PageBits.Signed(balance) : "—", balance < 0L ? ShellColors.Red : ShellColors.Green),
            ("chain", L("empire_rail_corruption"), $"{corruption:P0}", corruption >= 0.5d ? ShellColors.Red : ShellColors.Text),
            ("wheat", L("granary"), UIHelper.ShortCount(GranarySystem.Stock(realm)), ShellColors.Text)
        };
        float wide = (card.W - 6f) / 2f, tall = (card.H - 18f) / 4f;
        for (int i = 0; i < cells.Length; i++)
            card.Stat(i / 4 * (wide + 6f), i % 4 * (tall + 6f), wide, tall, cells[i].icon, cells[i].name, cells[i].value, cells[i].color);
    }

    // 列国国力：最强的几国各一条，本国不在前列时占最末一行
    private static void DrawRank(Pane card, Kingdom realm)
    {
        List<(Kingdom kingdom, double power)> order = World.world.kingdoms.list.Where(kingdom => PageBits.Alive(kingdom) && (kingdom == realm || !kingdom.isNeutral()))
            .Select(kingdom => (kingdom, kingdom.GetNationalPower())).OrderByDescending(item => item.Item2).ToList();
        int rows = Mathf.Max(1, Mathf.FloorToInt(card.H / 33f)), mine = order.FindIndex(item => item.kingdom == realm);
        double most = Math.Max(1d, order.Count > 0 ? order[0].power : 1d);
        List<int> shown = Enumerable.Range(0, Mathf.Min(rows, order.Count)).ToList();
        if (mine >= rows) shown[rows - 1] = mine;
        for (int i = 0; i < shown.Count; i++)
        {
            (Kingdom kingdom, double power) = order[shown[i]];
            float y = i * 33f;
            bool own = kingdom == realm;
            if (own) card.Fill(0f, y, card.W, 31f, ShellColors.CellOn);
            card.Text((shown[i] + 1).ToString(), 2f, y, 28f, 31f, own ? ShellColors.Gold : ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            card.Flag(kingdom, 34f, y + 3f, 36f);
            card.Text(kingdom.GetKingdomName(), 78f, y, 92f, 31f, own ? ShellColors.Gold : ShellColors.Text, 15f);
            card.Bar(176f, y + 11f, card.W - 176f - 62f, 10f, ((float)(power / most), own ? ShellColors.Gold : ShellArt.Nation(kingdom)));
            card.Text(UIHelper.ShortCount(power), card.W - 58f, y, 56f, 31f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            card.Hit(0f, y, card.W, 31f, own ? null : () => KingdomOverviewWindow.Open(kingdom), kingdom.GetKingdomFullName());
        }
    }

    // 战事：一场一行(攻守、对手、年数、双方死伤)，点开战争详情
    private static void DrawWars(Pane card, Kingdom realm, List<War> wars)
    {
        if (wars.Count == 0)
        {
            card.Empty("shield", L("kov_no_war"));
            return;
        }
        Pane list = card.Scroll(0f, 0f, card.W, card.H, wars.Count * 62f, "realm_wars");
        for (int i = 0; i < wars.Count; i++)
        {
            War war = wars[i];
            bool attacker = war.isAttacker(realm);
            Kingdom foe = attacker ? war.main_defender : war.main_attacker;
            int ours = attacker ? war.getDeadAttackers() : war.getDeadDefenders(), theirs = attacker ? war.getDeadDefenders() : war.getDeadAttackers();
            Pane row = list.Cell(0f, i * 62f, list.W, 56f);
            if (PageBits.Alive(foe)) row.Flag(foe, 8f, 10f, 52f);
            row.Icon(attacker ? "sword" : "shield", 70f, 14f);
            row.Text(war.data.name, 106f, 5f, row.W - 250f, 24f);
            row.Text($"{foe?.GetKingdomName() ?? "?"} · {string.Format(L("annals_years"), war.getAge())}", 106f, 29f, row.W - 250f, 20f, ShellColors.Muted, 14f);
            // 双方死伤各占几成
            float total = Mathf.Max(1, ours + theirs), x = row.W - 134f;
            row.Text(UIHelper.ShortCount(ours), x, 7f, 62f, 20f, ShellColors.Red, 14f);
            row.Text(UIHelper.ShortCount(theirs), x + 62f, 7f, 62f, 20f, ShellColors.Green, 14f, TextAnchor.MiddleRight);
            row.Bar(x, 33f, 124f, 10f, (ours / total, ShellColors.Against), (theirs / total, ShellColors.For));
            row.Hit(0f, 0f, row.W, 56f, () =>
            {
                if (war.isRekt()) return;
                SelectedMetas.selected_war = war;
                ScrollWindow.showWindow("war");
            }, war.data.name, string.Format(L("kov_war_detail"), L(attacker ? "kov_war_attack" : "kov_war_defend"), foe?.GetKingdomName() ?? "?", war.getAge(),
                UIHelper.ShortCount(ours), UIHelper.ShortCount(theirs)));
        }
    }

    // 科技按文化算：时代、已研究、年研究点、眼下在研究的技术与进度
    private static void DrawTech(Pane page, float x, float y, float width, float height, Kingdom realm)
    {
        string culture = TechnologySystem.GetCultureOf(realm);
        bool active = !string.IsNullOrWhiteSpace(culture) && TechnologySystem.IsActiveFor(culture);
        Pane card = page.Card(x, y, width, height, L("kov_tech"), "compass", active ? TechnologySystem.GetEraName(culture) : null);
        page.Hit(x, y, width, 40f, () => TechWindow.Open(realm), L("kov_tech"));
        if (!active)
        {
            card.Empty("compass", L("kov_tech_off"));
            return;
        }
        CultureTechState state = TechnologySystem.GetState(culture);
        int total = Mathf.Max(1, TechnologySystem.Techs.Count()), known = state?.researched_techs?.Count ?? 0;
        card.Meter(0f, 0f, card.W, "book", L("kov_tech_researched"), known / (float)total, ShellColors.Gold, $"{known}/{total}", 80f, 60f);
        card.Line(0f, 32f, card.W, "bulb", L("kov_tech_points"), (state?.last_yearly_points ?? 0f).ToString("0.#"), ShellColors.Green);
        var targets = TechnologySystem.GetResearchTargets(culture);
        Pane list = card.Sub(0f, 68f, card.W, card.H - 68f, "Research");
        if (targets.Count == 0) list.Line(0f, 0f, list.W, "open_book", L("kov_tech_current"), L("kov_tech_idle"), ShellColors.Muted, null, () => TechWindow.Open(realm));
        for (int i = 0; i < targets.Count && (i + 1) * 32f <= list.H + 4f; i++)
        {
            TechNodeConfig tech = targets[i];
            float cost = TechnologySystem.GetCost(culture, tech), share = cost <= 0f ? 0f : Mathf.Clamp01(TechnologySystem.GetProgress(culture, tech.id) / cost);
            list.Meter(0f, i * 32f, list.W, "open_book", TechnologySystem.GetTechName(tech.id), share, ShellColors.Cyan, $"{share:P0}", 130f, 48f, L("kov_tech_current"), () => TechWindow.Open(realm));
        }
    }

    // 宗主国、扶植者在前，属地、傀儡在后
    private static IEnumerable<(Kingdom kingdom, string icon, string post, string line, Color32 color)> Ties(Kingdom realm)
    {
        Kingdom metropole = ColonySystem.MetropoleOf(realm), master = PuppetStateSystem.Master(realm);
        if (PageBits.Alive(metropole))
        {
            ColonyState state = ColonySystem.Of(realm);
            Actor governor = state == null ? null : World.world.units.get(state.governor_id);
            yield return (metropole, "crown", L("kov_colony_metropole"), L("kov_colony_kind_" + (state?.kind ?? ColonyState.Governorate)) +
                (governor != null && !governor.isRekt() ? $" · {L("kov_colony_governor")} {governor.getName()}" : "") + $" · {L("kov_colony_autonomy")} {state?.autonomy ?? 0f:0}",
                PageBits.Worry(state?.autonomy ?? 0f));
        }
        if (PageBits.Alive(master))
            yield return (master, "staff", L("kov_puppet_master"), string.Format(L("annals_years"), PuppetStateSystem.Years(realm)), ShellColors.Orange);
        foreach (Kingdom colony in ColonySystem.ColoniesOf(realm).Where(PageBits.Alive))
        {
            ColonyState state = ColonySystem.Of(colony);
            yield return (colony, "sailboat", L("kov_colonies"), string.Format(L("kov_colony_row"), L("kov_colony_kind_" + (state?.kind ?? ColonyState.Governorate)), colony.countCities(), state?.autonomy ?? 0f),
                PageBits.Worry(state?.autonomy ?? 0f));
        }
        foreach (Kingdom puppet in PuppetStateSystem.PuppetsOf(realm).Where(PageBits.Alive))
            yield return (puppet, "staff", L("kov_puppets"), string.Format(L("kov_puppet_row"), puppet.countCities(), PuppetStateSystem.Years(puppet)), ShellColors.Orange);
    }

    // ───────── 民生 ─────────
    public static void DrawPeople(RealmShell shell, Kingdom realm, (string text, bool on, UnityAction action)[] tabs, Action redraw)
    {
        Pane page = shell.OpenPage();
        (string food, Color32 tone) = GoodsBoard.FoodState(realm.cities);
        float top = RealmShell.Head(page, tabs, ("people", UIHelper.ShortCount(realm.getPopulationPeople()), ShellColors.Text, L("kov_kpi_population")), ("wheat", food, tone, L("granary")));
        const float left = 496f, color = 92f;
        float height = page.H - top, x = left + Gap;
        GoodsBoard.Goods(page.Card(0f, top, left, height - color - Gap, L("goods_title"), "wheat"), realm.cities, GranarySystem.Stock(realm), "realm_goods");
        // 地图颜色：当前国色、#RRGGBB 输入框(留空恢复原版颜色，见 CustomColorSystem)
        Pane card = page.Card(0f, page.H - color, left, color, L("custom_color_title"), "brush");
        card.Fill(0f, 0f, 60f, 32f, ShellColors.Body);
        card.Fill(2f, 2f, 56f, 28f, realm.getColor().getColorMain());
        card.Input(72f, 1f, 140f, 30f, CustomColorSystem.Hex(realm), L("custom_color_placeholder"), text =>
        {
            if ((text ?? "").Trim() == (CustomColorSystem.Hex(realm) ?? "")) return;
            CustomColorSystem.Set(realm, text);
            redraw();
        }, 7);
        card.Text(L("custom_color_hint"), 224f, 0f, card.W - 224f, 32f, ShellColors.Muted, 13f);
        GoodsBoard.Market(page, x, top, page.W - x, height, realm, new[] { realm });
    }
}
