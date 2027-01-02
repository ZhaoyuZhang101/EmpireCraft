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

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 战线页里的一仗：上面两边是谁、多少兵、谁领兵，打到哪一步，一句话说谁占优、因为什么；
// 中间胜算拆成一项项，看哪一项利攻、哪一项利守(见 BattleAccount)；底下在途的军几月后到、近几个月各折了多少
public sealed partial class MilitaryPage
{
    private static readonly Color32 AttackTone = ShellColors.Hex(0xC0563A), DefendTone = ShellColors.Hex(0x4F86C9);
    private const int MostFactors = 9, MostComing = 3;

    private static string FactorIcon(BattleAccount.Factor factor) => factor switch
    {
        BattleAccount.Factor.Men => "helmet",
        BattleAccount.Factor.Org => "banners",
        BattleAccount.Factor.Veteran => "tablet",
        BattleAccount.Factor.Drill => "swords",
        BattleAccount.Factor.Might => "flag",
        BattleAccount.Factor.Arm => "sword",
        BattleAccount.Factor.General => "sun",
        BattleAccount.Factor.Supply => "wheat",
        BattleAccount.Factor.Tactics or BattleAccount.Factor.Stratagem => "edict",
        BattleAccount.Factor.Terrain => "peaks",
        BattleAccount.Factor.Match => "compass",
        BattleAccount.Factor.Mix => "scales",
        BattleAccount.Factor.Front => "people",
        BattleAccount.Factor.Landing => "sailboat",
        BattleAccount.Factor.Dug => "shield",
        BattleAccount.Factor.Fort => "tower",
        BattleAccount.Factor.Famine => "fire",
        BattleAccount.Factor.Wall or BattleAccount.Factor.CityWall => "wall",
        _ => "list"
    };

    private static string BattleIcon(FrontSystem.BattleView battle) => battle.landing ? "sailboat" : battle.invest || battle.storm || battle.wall ? "wall" : "swords";

    private void DrawBattleRow(Pane list, float y, float height, FrontSystem.BattleView battle, bool on)
    {
        City city = CityOf(battle.city_id);
        Kingdom attacker = KingdomOf(battle.attacker_id), defender = KingdomOf(battle.defender_id);
        Pane row = list.Cell(0f, y, list.W, height, on);
        if (attacker != null) row.Flag(attacker, 8f, 8f, 44f);
        if (defender != null) row.Flag(defender, list.W - 52f, 8f, 44f);
        float middle = list.W - 128f;
        row.Text(BattleText.Name(battle, city), 64f, 5f, middle, 24f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
        row.Bar(64f, 31f, middle, 8f, (battle.ratio, AttackTone), (1f - battle.ratio, DefendTone));
        row.Text(CorpsSystem.ShortStrength(battle.attack), 4f, 42f, 60f, 22f, AttackTone, 14f, TextAnchor.MiddleCenter);
        row.Text(CorpsSystem.ShortStrength(battle.defend), list.W - 64f, 42f, 60f, 22f, DefendTone, 14f, TextAnchor.MiddleCenter);
        row.Text(BattleText.State(battle).ColorString(BattleText.StateHex(battle)), 64f, 42f, middle, 22f, ShellColors.Text, 14f, TextAnchor.MiddleCenter);
        row.Hit(0f, 0f, list.W, height, () =>
        {
            _battle = battle.city_id;
            _redraw();
        }, BattleText.Name(battle, city), BattleText.Headline(battle, city));
    }

    private void DrawBattle(Pane page, float x, float top, float width, float height, FrontSystem.BattleView battle)
    {
        City city = CityOf(battle.city_id);
        Kingdom attacker = KingdomOf(battle.attacker_id), defender = KingdomOf(battle.defender_id);
        const float head = 150f, foot = 158f;
        DrawBattleHead(page.Sub(x, top, width, head).Style(ShellStyle.CardOn), width, city, attacker, defender, battle);
        float y = top + head + 8f, tall = height - head - foot - 16f;
        const float side = 268f;
        DrawOdds(page.Card(x, y, width - side - 8f, tall, LM.Get("mil_battle_odds"), "scales", LM.Get("mil_battle_odds_side"), true), battle);
        DrawFacts(page.Card(x + width - side, y, side, tall, LM.Get("mil_battle_facts"), BattleIcon(battle), battle.months > 0 ? TextOf("battle_month", battle.months) : null), city, battle);
        y += tall + 8f;
        float half = Mathf.Floor((width - 8f) * 0.5f);
        DrawComing(page.Card(x, y, half, foot, LM.Get("mil_en_route"), "banners"), city);
        DrawLosses(page.Card(x + half + 8f, y, width - half - 8f, foot, LM.Get("mil_losses"), "broken_chain"), battle);
    }

    // 领兵的：这一边到了这座城下、兵最多的那支军的统领
    private static (Kingdom kingdom, CorpsData corps) Lead(FrontSystem.BattleView battle, Kingdom side, string task) =>
        side == null ? default : CorpsSystem.Of(side).Where(corps => corps.sector_city_id == battle.city_id && corps.task == task)
            .OrderByDescending(corps => FrontSystem.EngagedLastMonth(corps)).ThenByDescending(corps => corps.strength).Select(corps => (side, corps)).FirstOrDefault();

    private static void DrawBattleHead(Pane card, float width, City city, Kingdom attacker, Kingdom defender, FrontSystem.BattleView battle)
    {
        void Side(Kingdom kingdom, bool left, float men, int corps)
        {
            Color32 tone = left ? AttackTone : DefendTone;
            const float room = 226f;
            float at = left ? 12f : width - room - 12f;
            if (kingdom == null) return;
            card.Flag(kingdom, left ? at : at + room - 58f, 14f, 58f);
            (Kingdom kingdom, CorpsData corps) lead = Lead(battle, kingdom, left ? "attack" : "defend");
            PersonView general = lead.corps == null ? default : CorpsSystem.GeneralView(lead.corps);
            card.Avatar(general, left ? at + 66f : at + room - 118f, 10f, 52f, null, null, kingdom);
            TextAnchor anchor = left ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
            float text = left ? at + 126f : at, wide = room - 126f;
            card.Text(lead.corps == null ? "" : CorpsSystem.GeneralName(lead.corps) ?? "", text, 10f, wide, 24f, ShellColors.Gold, 15f, anchor);
            card.Text(TextOf("corps_tip_corps_men", corps, CorpsSystem.ShortStrength(men)), text, 36f, wide, 24f, tone, 14f, anchor);
        }
        Side(attacker, true, battle.attack, battle.attack_corps);
        Side(defender, false, battle.defend, battle.defend_corps);
        float middle = width - 500f;
        card.Text(BattleText.Name(battle, city), 250f, 8f, middle, 52f, ShellColors.Gold, 18f, TextAnchor.MiddleCenter, true);
        // 打到哪一步
        string[] steps = battle.invest || battle.storm ? new[] { "battle_state_invest", "battle_state_storm", "battle_phase_open" }
            : new[] { "battle_phase_muster", "battle_phase_fight", "battle_phase_pursue" };
        int now = battle.invest ? 0 : battle.storm ? 1 : battle.months > 0 ? 1 : 2;
        float step = (width - 24f) / steps.Length;
        for (int i = 0; i < steps.Length; i++)
        {
            string name = LM.Get(steps[i]);
            float wide = Mathf.Min(step - 14f, Pane.TextWidth(name, 14f) + 2f), left = 12f + step * i + (step - wide - 16f) / 2f;
            if (i > 0) card.Fill(12f + step * i - 40f, 79f, 80f, 2f, i <= now ? ShellColors.Trim : ShellColors.Rule);
            card.Fill(left, 75f, 10f, 10f, i == now ? ShellColors.Gold : i < now ? ShellColors.Trim : ShellColors.Rule);
            card.Text(name, left + 16f, 68f, wide, 24f, i == now ? ShellColors.Gold : ShellColors.Muted, 14f);
        }
        // 一句话说清
        card.Fill(12f, 96f, width - 24f, 44f, ShellColors.Trough);
        card.Fill(12f, 96f, 4f, 44f, ShellColors.Brass);
        card.Text(BattleText.Headline(battle, city), 26f, 96f, width - 50f, 44f, ShellColors.Text, 15f, wrap: true);
        War war = WarSituation.FindWar(attacker, defender);
        card.Hit(0f, 0f, width, 92f, war == null ? null : () => WarInfoWindow.Open(war, WarInfoWindow.Page.Fronts), BattleText.Name(battle, city), LM.Get("corps_tip_click_war"));
    }

    private static void DrawOdds(Pane card, FrontSystem.BattleView battle)
    {
        int odds = BattleText.Percent(battle.ratio);
        card.Text(odds + "%", 0f, 0f, 60f, 28f, AttackTone, 20f);
        card.Text(100 - odds + "%", card.W - 60f, 0f, 60f, 28f, DefendTone, 20f, TextAnchor.MiddleRight);
        float bar = card.W - 136f, decisive = BattleRules.Config.decisive;
        card.Bar(68f, 7f, bar, 14f, (battle.ratio, AttackTone), (1f - battle.ratio, DefendTone));
        // 会战：一方占到这条线当月分胜负
        if (battle.months > 0 && !battle.invest)
        {
            card.Fill(68f + bar * decisive - 1f, 3f, 2f, 22f, ShellColors.Cream);
            card.Fill(68f + bar * (1f - decisive) - 1f, 3f, 2f, 22f, ShellColors.Cream);
            card.Hit(60f, 0f, bar + 16f, 28f, null, LM.Get("mil_battle_odds"), TextOf("battle_decisive", BattleText.Percent(decisive)));
        }
        if (battle.account == null)
        {
            card.Text(LM.Get("battle_no_account"), 0f, 34f, card.W, card.H - 34f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter, true);
            return;
        }
        List<BattleAccount.Factor> factors = battle.account.Top(Mathf.Min(MostFactors, Mathf.FloorToInt((card.H - 36f) / 28f)));
        float step = factors.Count == 0 ? 0f : Mathf.Min(38f, (card.H - 36f) / factors.Count), name = OverallHelperFunc.IsEnglishLanguage() ? 116f : 72f;
        for (int i = 0; i < factors.Count; i++)
        {
            float y = 36f + step * i, edge = battle.account.Edge(factors[i]);
            card.Icon(FactorIcon(factors[i]), 0f, y);
            card.Text(FrontSystem.FactorName(factors[i]), 34f, y, name, 28f, ShellColors.Text, 15f);
            // 强一倍画满；往左利守、往右利攻
            card.Balance(40f + name, y + 9f, card.W - name - 40f - 60f, 10f, edge / 0.7f, AttackTone, DefendTone);
            card.Text("+" + battle.account.Percent(factors[i]) + "%", card.W - 56f, y, 56f, 28f, edge > 0f ? AttackTone : DefendTone, 15f, TextAnchor.MiddleRight);
            card.Hit(0f, y, card.W, 28f, null, FrontSystem.FactorName(factors[i]),
                TextOf(edge > 0f ? "battle_favor_attack" : "battle_favor_defend", battle.account.Percent(factors[i])));
        }
    }

    private static void DrawFacts(Pane card, City city, FrontSystem.BattleView battle)
    {
        float y = 0f;
        void Fact(string icon, string key, string value, Color32 color)
        {
            if (string.IsNullOrEmpty(value) || y + 28f > card.H) return;
            // 两行放：名目在上，值在下，长的值也放得开
            bool tight = Pane.TextWidth(LM.Get(key), 15f) + Pane.TextWidth(value, 15f) + 48f > card.W;
            card.Line(0f, y, card.W, icon, LM.Get(key), tight ? null : value, color);
            y += 28f;
            if (!tight) return;
            card.Text(value, 33f, y - 4f, card.W - 33f, 24f, color, 15f, TextAnchor.MiddleRight);
            y += 22f;
        }
        string outlook = BattleText.Outlook(battle, out _);
        Fact("calendar", "battle_tip_outlook", outlook, ShellColors.Orange);
        if (battle.invest && battle.storm_ratio >= 0f)
            Fact("swords", "battle_tip_storm", TextOf("battle_storm_need", BattleText.Percent(battle.storm_ratio), BattleText.Percent(SiegeRules.Config.storm_sure)), ShellColors.Orange);
        Fact("wheat", "battle_tip_food", BattleText.CityFood(battle, city), ShellColors.Orange);
        Fact("wall", "battle_tip_wall", BattleText.Wall(battle), battle.wall_left >= 0.5f ? ShellColors.Text : ShellColors.Orange);
        Fact("tower", "battle_tip_shut", BattleText.Shut(battle), ShellColors.Text);
        Fact("tower", "battle_tip_household", BattleText.Household(battle), ShellColors.Text);
        Fact("people", "battle_tip_front", BattleText.Front(battle), ShellColors.Text);
        (Kingdom kingdom, CorpsData corps) lead = Lead(battle, KingdomOf(battle.attacker_id), "attack");
        if (lead.corps != null)
            Fact("wheat", "battle_attack_supply", BattleText.Percent(lead.corps.supply) + "%",
                lead.corps.supply >= BattleText.SupplyGood ? ShellColors.Green : lead.corps.supply >= BattleText.SupplyCut ? ShellColors.Orange : ShellColors.Red);
        Fact("heat_flag", "corps_tip_occupied", FrontSystem.OccupiedZones(city) + " / " + (city.zones?.Count ?? 0), ShellColors.Text);
        Fact("peaks", "corps_tip_terrain", WarWeather.Tag(battle.terrain), ShellColors.Text);
        if (battle.wall) Fact("wall", "corps_tip_wall", LM.Get(battle.wall_breach ? "corps_tip_wall_breached" : "corps_tip_wall_across"), ShellColors.Text);
    }

    // 派来还没到的，先到的在前
    private static void DrawComing(Pane card, City city)
    {
        List<(Kingdom kingdom, CorpsData corps, bool attacking, int eta)> coming = FrontSystem.Coming(city)
            .Select(entry => (entry.kingdom, entry.corps, entry.attacking, CorpsSystem.EtaMonths(entry.corps)))
            .OrderBy(entry => entry.Item4 < 0 ? int.MaxValue : entry.Item4).ThenByDescending(entry => entry.corps.strength).ToList();
        if (coming.Count == 0)
        {
            card.Text(LM.Get("mil_en_route_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        for (int i = 0; i < coming.Count && i < MostComing; i++)
        {
            (Kingdom kingdom, CorpsData corps, bool attacking, int eta) = coming[i];
            float y = i * 34f;
            Color32 tone = attacking ? AttackTone : DefendTone;
            card.Fill(0f, y + 2f, 4f, 28f, tone);
            card.Picture(ArmIcon(corps), 10f, y + 2f, 28f, 28f);
            string when = eta > 0 ? TextOf("map_arrive", eta) : LM.Get(corps.embarked ? "corps_task_embarked" : "corps_task_" + corps.task);
            float wide = Pane.TextWidth(when, 14f) + 4f;
            card.Text(CorpsSystem.Name(corps), 44f, y, card.W - 44f - 74f - wide, 32f, ShellColors.Text, 14f);
            card.Text(CorpsSystem.ShortStrength(corps.strength), card.W - wide - 70f, y, 62f, 32f, tone, 14f, TextAnchor.MiddleRight);
            card.Text(when, card.W - wide, y, wide, 32f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            card.Hit(0f, y, card.W, 32f, null, CorpsSystem.Name(corps), kingdom.GetKingdomName() + LM.Get("punct_colon") + BattleText.Situation(corps));
        }
    }

    private static void DrawLosses(Pane card, FrontSystem.BattleView battle)
    {
        List<BattleMonth> history = battle.history;
        float most = history == null || history.Count == 0 ? 0f : history.Max(month => Mathf.Max(month.Attack, month.Defend));
        if (most < 1f)
        {
            card.Text(LM.Get("mil_losses_none"), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        // 标题行右边：几个月合计
        string mine = CorpsSystem.ShortStrength(history.Sum(month => month.Attack)), theirs = CorpsSystem.ShortStrength(history.Sum(month => month.Defend));
        card.Text(theirs, card.W - 70f, -38f, 70f, 26f, DefendTone, 15f, TextAnchor.MiddleRight);
        card.Text(mine, card.W - 144f, -38f, 70f, 26f, AttackTone, 15f, TextAnchor.MiddleRight);
        float step = card.W / history.Count, room = card.H - 24f;
        int first = Mathf.Max(1, battle.months - history.Count + 1);
        card.Fill(0f, room, card.W, 2f, ShellColors.Rule);
        for (int i = 0; i < history.Count; i++)
        {
            float middle = step * (i + 0.5f), attack = Mathf.Max(2f, history[i].Attack / most * room), defend = Mathf.Max(2f, history[i].Defend / most * room);
            card.Fill(middle - 18f, room - attack, 16f, attack, AttackTone);
            card.Fill(middle + 2f, room - defend, 16f, defend, DefendTone);
            string month = TextOf("mil_month_short", first + i);
            card.Text(month, step * i, room + 3f, step, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            card.Hit(step * i, 0f, step, card.H, null, month, TextOf("mil_losses_tip", CorpsSystem.ShortStrength(history[i].Attack), CorpsSystem.ShortStrength(history[i].Defend), BattleText.Percent(history[i].Ratio)));
        }
    }
}
