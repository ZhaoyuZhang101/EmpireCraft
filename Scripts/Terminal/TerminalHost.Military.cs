using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 国势页的「军务」(用户 2026-12-08 要把游戏里的军事页搬到手机)：照 EmpireWindow.Military / KingdomMilitaryWindow 的口径——
//   · 总览：军团数与满编、总兵力、缺额待补、一年军饷、平均组织度、交战之城；动员、军饷、粮草、战备；时令；
//   · 构成：兵种、建制各占多少(堆叠条)，各兵种兵力对满编(柱状图)；
//   · 各军：番号、兵种与建制、兵力/满编、组织度、驻地或任务、统领(帝国之主连各成员的军一起列，同帝国窗口)；
//   · 战线：在打的仗(点开战事详情)、在分战果的结算、各处交战；将领；海军；军团纪事；
//   · 整军：招募新军、裁军——接的是施政里现成的两道政令(recruit、fiscal:disband:)，不另立规则。
// 军务是自家的事，不过迷雾、不打折(同国势里"自家的事不打折"的几页)
public static partial class TerminalHost
{
    private const int MilCorpsRows = 40, MilBattleRows = 8, MilGeneralRows = 16, MilLog = 8, MilRecruitSeats = 5;
    private static readonly string[] MilColors = { "b", "i", "o", "g", "p", "a", "u", "w" };

    private static JObject MilitaryJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        if (realm?.data == null) return null;
        // 帝国之主：帝国各国的军一起看(同帝国窗口的军团页)；别的只看本国
        Empire empire = OwnEmpire(seat);
        List<Kingdom> realms = empire != null
            ? empire.kingdoms_list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).OrderBy(kingdom => kingdom == realm ? 0 : 1).ToList()
            : new List<Kingdom> { realm };
        if (!CorpsSystem.Enabled)
            return XPanelOf(LM.Get("kingdom_military"), new[] { XCard(LM.Get("kingdom_military"), "k_army").XAdd(XNote(LM.Get("corps_disabled_hint"))) });
        var all = realms.SelectMany(kingdom => CorpsSystem.Of(kingdom).Select(corps => (kingdom, corps))).ToList();
        var battles = FrontSystem.Battles.Values.Where(battle => realms.Any(kingdom => kingdom.id == battle.attacker_id || kingdom.id == battle.defender_id))
            .ToList();
        return XPanelOf(LM.Get("kingdom_military"), new[]
        {
            MilOverview(realm, realms, all, battles.Count),
            MilMix(all),
            MilCorps(realms, all),
            MilFront(seat, realms, battles),
            MilGenerals(realm, all),
            MilNavy(realms),
            MilOrders(realm),
            MilLogCard(realms)
        });
    }

    private static JObject MilOverview(Kingdom realm, List<Kingdom> realms, List<(Kingdom kingdom, CorpsData corps)> all, int battles)
    {
        float strength = all.Sum(entry => entry.corps.strength), full = all.Sum(entry => entry.corps.full);
        float org = all.Count == 0 ? 0f : all.Average(entry => entry.corps.org);
        long pay = realms.Sum(kingdom => CorpsSystem.MonthlyBill(kingdom)) * 12L;
        var card = XCard(LM.Get("kingdom_military"), "k_army");
        card.XAdd(XTiles(3, new[]
        {
            XTile("tk_corps", LM.Get("corps_kpi_count"), all.Count.ToString(),
                string.Format(LM.Get("war_vs_corps_value"), all.Count, full > 0f ? strength / full : 0f)),
            XTile("k_army", LM.Get("corps_kpi_strength"), CorpsSystem.ShortStrength(strength), null, "g"),
            XTile("i_recruit", LM.Get("terminal_mil_gap"), CorpsSystem.ShortStrength(Mathf.Max(0f, full - strength)), null, full - strength > full * 0.25f ? "a" : null),
            XTile("tk_money", LM.Get("corps_kpi_pay"), MoneyDisplay.Format(pay), null, "a"),
            XTile("k_trust", LM.Get("corps_kpi_org"), Mathf.RoundToInt(org).ToString(), null, org < 40f ? "b" : "i"),
            XTile("k_war", LM.Get("corps_kpi_battles"), battles.ToString(), null, battles > 0 ? "b" : "m")
        }));
        bool war = CorpsSystem.IsAtWar(realm);
        card.XAdd(XRow(LM.Get("kingdom_military_state"), LM.Get(war ? "kingdom_military_war" : "kingdom_military_peace"), war ? "b" : "g"));
        card.XAdd(XRow(LM.Get("kov_mobilization"), LM.Get("kov_mobilization_" + WarScopeSystem.Level(realm)), "m"));
        (string payText, bool unpaid) = VsPay(realm);
        card.XAdd(XRow(LM.Get("war_vs_pay"), payText, unpaid ? "b" : "g"));
        (string foodText, bool hungry) = VsFood(realm);
        card.XAdd(XRow(LM.Get("war_vs_food"), foodText, hungry ? "b" : "g"));
        string season = WarWeather.SeasonLine();
        if (season != null) card.XAdd(XNote(TerminalIntel.Strip(string.Format(LM.Get("corps_season_line"), season))));
        return card;
    }

    // 兵种与建制：各占多少，各兵种兵力对满编
    private static JObject MilMix(List<(Kingdom kingdom, CorpsData corps)> all)
    {
        if (all.Count == 0) return null;
        var card = XCard(LM.Get("terminal_mil_mix"), "arm_infantry");
        var arms = all.GroupBy(entry => CorpsArmSystem.Of(entry.corps)).OrderByDescending(group => group.Sum(entry => entry.corps.strength)).ToList();
        card.XAdd(XHead(LM.Get("corps_col_arm")));
        card.XAdd(XStack(arms.Select((group, index) => (CorpsArmSystem.Name(group.Key), group.Sum(entry => entry.corps.strength), MilColors[index % MilColors.Length]))));
        card.XAdd(XBars(arms.Take(8).Select(group => ((string)null, "arm_" + group.Key.ToString().ToLowerInvariant(),
                new[] { group.Sum(entry => entry.corps.strength), group.Sum(entry => entry.corps.full) })),
            new[] { (LM.Get("corps_col_strength"), "g"), (LM.Get("terminal_mil_full"), "m") }));
        var formations = all.GroupBy(entry => FormationSystem.Def(entry.corps.formation) is FormationDef def ? FormationSystem.DisplayName(def) : LM.Get("formation_tip_none"))
            .OrderByDescending(group => group.Sum(entry => entry.corps.strength)).ToList();
        card.XAdd(XHead(LM.Get("terminal_mil_formation")));
        card.XAdd(XStack(formations.Select((group, index) => (TerminalIntel.Strip(group.Key), group.Sum(entry => entry.corps.strength),
            MilColors[(index + 2) % MilColors.Length]))));
        return card;
    }

    // 各军：番号(老兵、被围)、兵种 · 建制 · 驻地 · 任务 · 统领 · 组织度，右边兵力/满编
    private static JObject MilCorps(List<Kingdom> realms, List<(Kingdom kingdom, CorpsData corps)> all)
    {
        var card = XCard(LM.Get("corps_kpi_count"), "tk_corps");
        card["note"] = string.Format(LM.Get("corps_table_header"), all.Count(entry => CorpsSystem.HasGeneral(entry.corps)));
        if (all.Count == 0)
        {
            card.XAdd(XNote(LM.Get("corps_none")));
            return card;
        }
        int rows = 0;
        foreach (Kingdom kingdom in realms)
        {
            List<CorpsData> list = CorpsSystem.Of(kingdom);
            if (list.Count == 0 || rows >= MilCorpsRows) continue;
            if (realms.Count > 1) card.XAdd(XHead(NameOf(kingdom)));
            foreach (CorpsData corps in list.OrderBy(corps => corps.militia).ThenBy(corps => corps.serial))
            {
                if (rows++ >= MilCorpsRows) break;
                string name = TerminalIntel.Strip(CorpsSystem.Name(corps));
                if (CorpsVeterancy.Tier(corps) > 0) name += " · " + CorpsVeterancy.TierName(corps);
                if (corps.pocket_months > 0) name += " · " + string.Format(LM.Get("corps_tip_pocket_format"), corps.pocket_months);
                CorpsArmSystem.Arm arm = CorpsArmSystem.Of(corps);
                var parts = new List<string> { CorpsArmSystem.Name(arm) };
                if (FormationSystem.Def(corps.formation) is FormationDef def) parts.Add(FormationSystem.DisplayName(def));
                parts.Add(LM.Get("corps_col_home") + " " + (CorpsSystem.Home(corps) is City home ? TerminalIntel.Strip(home.GetCityName()) : "—"));
                parts.Add(MilTask(kingdom, corps));
                string general = CorpsSystem.GeneralName(corps);
                if (!string.IsNullOrEmpty(general)) parts.Add(TerminalIntel.Strip(general));
                parts.Add(LM.Get("corps_col_org") + " " + Mathf.RoundToInt(corps.org));
                string tone = corps.pocket_months > 0 || corps.org < 30f ? "b" : corps.task is "attack" ? "b" : corps.task is "defend" ? "i" : null;
                card.XAdd(XRow(name, $"{CorpsSystem.ShortStrength(corps.strength)}/{CorpsSystem.ShortStrength(corps.full)}", tone,
                    string.Join(" · ", parts), "arm_" + arm.ToString().ToLowerInvariant()));
            }
        }
        if (all.Count > MilCorpsRows) card.XAdd(XNote("… " + (all.Count - MilCorpsRows)));
        return card;
    }

    private static string MilTask(Kingdom kingdom, CorpsData corps)
    {
        string text = LM.Get("corps_task_" + corps.task);
        if (CorpsCommandSystem.Ordered(kingdom, corps)) text = LM.Get("corps_task_ordered") + text;
        City sector = corps.sector_city_id >= 0 ? World.world.cities.get(corps.sector_city_id) : null;
        if (sector?.data != null && !sector.isRekt()) text += " " + TerminalIntel.Strip(sector.GetCityName());
        return text;
    }

    // 战线：在打的仗(点开详情)、在分战果的结算、各处交战
    private static JObject MilFront(Seat seat, List<Kingdom> realms, List<FrontSystem.BattleView> battles)
    {
        var card = XCard(LM.Get("corps_front_title"), "k_war", battles.Count > 0 ? "b" : null);
        card["note"] = string.Format(LM.Get("corps_front_header"), battles.Count);
        foreach (War war in realms.SelectMany(kingdom => kingdom.getWars()).Where(war => war?.data != null && !war.hasEnded())
                     .Distinct().OrderByDescending(war => war.data.created_time).Take(10))
        {
            string sub = null;
            if (WarSettlement.Applies(war))
            {
                WarMerit.Sheet sheet = WarMerit.Of(war);
                bool attacking = realms.Any(kingdom => war.isAttacker(kingdom));
                sub = string.Format(LM.Get("settle_military_live"), (attacking ? sheet.attackers : sheet.defenders).ToString("#,0"),
                    (attacking ? sheet.defenders : sheet.attackers).ToString("#,0"));
            }
            card.XAdd(MilWarRow(XRow(TerminalIntel.Strip(war.data.name ?? ""), "", "o", sub, "k_war"), war.data.id));
        }
        foreach (WarSettlementData settling in WarSettlement.Involving(realms))
        {
            bool won = realms.Any(kingdom => settling.victors.Any(victor => victor.kingdom_id == kingdom.id));
            card.XAdd(MilWarRow(XRow(TerminalIntel.Strip(string.Format(LM.Get("settle_military_row"), settling.war_name,
                LM.Get(won ? "settle_military_won" : "settle_military_lost"), Mathf.Min(3, WarSettlement.Months(settling) + 1))), "", won ? "o" : "b",
                null, "i_seal"), settling.war_id));
        }
        foreach (FrontSystem.BattleView battle in battles.OrderByDescending(battle => battle.attack + battle.defend).Take(MilBattleRows))
        {
            City city = World.world.cities.get(battle.city_id);
            if (city?.data == null || city.isRekt()) continue;
            Kingdom attacker = World.world.kingdoms.get(battle.attacker_id), defender = World.world.kingdoms.get(battle.defender_id);
            bool ours = realms.Any(kingdom => kingdom.id == battle.attacker_id);
            int occupied = city.zones?.Count(zone => FrontSystem.Hostile(city.kingdom, FrontSystem.Controller(zone))) ?? 0;
            string detail = string.Format(LM.Get("corps_battle_detail"), Mathf.RoundToInt(battle.ratio * 100f), CorpsSystem.ShortStrength(battle.attack),
                CorpsSystem.ShortStrength(battle.defend), occupied, city.zones?.Count ?? 0);
            JObject row = XRow($"{TerminalIntel.Strip(city.GetCityName())} · {(attacker != null ? NameOf(attacker) : "?")} → {(defender != null ? NameOf(defender) : "?")}",
                Mathf.RoundToInt(battle.ratio * 100f) + "%", ours ? "g" : "b", detail, "i_city");
            War war = WarSituation.FindWar(attacker, defender);
            card.XAdd(war?.data != null ? MilWarRow(row, war.data.id) : row);
        }
        if (XEmpty(card)) card.XAdd(XNote(LM.Get("corps_front_none")));
        return card;
    }

    // 点这一行打开战事详情(网页见 openWar)
    private static JObject MilWarRow(JObject row, long warId)
    {
        row["war"] = warId.ToString();
        return row;
    }

    // 将领：统帅，各军统领
    private static JObject MilGenerals(Kingdom realm, List<(Kingdom kingdom, CorpsData corps)> all)
    {
        var card = XCard(LM.Get("terminal_mil_generals"), "x_general");
        PersonView commander = WarCommandSystem.CommanderPerson(realm);
        card.XAdd(XRow(LM.Get("war_vs_commander"), commander.Alive ? TerminalIntel.Strip($"{WarCommandSystem.TitleOf(realm)} {commander.Name}") : LM.Get("label_none"),
            commander.Alive ? "o" : "m", null, "i_crown"));
        foreach ((Kingdom _, CorpsData corps) in all.Where(entry => CorpsSystem.HasGeneral(entry.corps)).OrderByDescending(entry => entry.corps.strength).Take(MilGeneralRows))
        {
            PersonView general = CorpsSystem.GeneralView(corps);
            string name = TerminalIntel.Strip(general.Exists ? general.Name : CorpsSystem.GeneralName(corps));
            if (string.IsNullOrEmpty(name)) continue;
            card.XAdd(XRow(name, CorpsSystem.ShortStrength(corps.strength), null,
                TerminalIntel.Strip(CorpsSystem.Name(corps)) + (general.Exists && general.Age > 0 ? " · " + string.Format(LM.Get("terminal_mil_age"), general.Age) : ""),
                "x_general"));
        }
        return card;
    }

    // 海军：各舰队、被封锁的港口；没有港口也没有舰队的不列
    private static JObject MilNavy(List<Kingdom> realms)
    {
        var fleets = realms.SelectMany(kingdom => NavySystem.Of(kingdom).Select(fleet => (kingdom, fleet)))
            .Where(entry => entry.fleet.warships + entry.fleet.transports > 0).ToList();
        var ports = realms.SelectMany(NavySystem.Ports).ToList();
        if (fleets.Count == 0 && ports.Count == 0) return null;
        int controlled = SeaRegionSystem.All.Count(region => NavySystem.Controller(region) is Kingdom owner && realms.Contains(owner));
        var card = XCard(LM.Get("navy_card_title"), "m_chart");
        card["note"] = TerminalIntel.Strip(string.Format(LM.Get("navy_card_header"), fleets.Count, fleets.Sum(entry => entry.fleet.warships),
            fleets.Sum(entry => entry.fleet.transports), controlled, realms.Count > 0 ? Mathf.RoundToInt(StraitReach.Radius(realms[0])) : 0));
        foreach ((Kingdom kingdom, FleetData fleet) in fleets.OrderByDescending(entry => entry.fleet.warships).Take(12))
        {
            string name = TerminalIntel.Strip(NavySystem.Name(fleet));
            if (realms.Count > 1) name = NameOf(kingdom) + " · " + name;
            card.XAdd(XRow(name, $"{fleet.warships} + {fleet.transports}", fleet.org < 30f ? "b" : fleet.task is "escort" or "blockade" ? "a" : "i",
                LM.Get(NavySystem.TierKey(kingdom)) + " · " + LM.Get("navy_task_" + fleet.task) + " · " + LM.Get("corps_col_org") + " " + Mathf.RoundToInt(fleet.org)));
        }
        var blockaded = ports.Where(NavySystem.IsBlockaded).Select(city => TerminalIntel.Strip(city.GetCityName())).ToList();
        if (blockaded.Count > 0) card.XAdd(XNote(string.Format(LM.Get("navy_blockaded"), string.Join(LM.Get("list_separator"), blockaded)), "b"));
        return card;
    }

    // 整军：招募新军(政令 recruit，一个月后在驻地组建，钱从国库出)、裁军(政令 fiscal:disband:，打仗的军不能裁)
    private static JObject MilOrders(Kingdom realm)
    {
        var card = XCard(LM.Get("corps_manual_title"), "i_recruit");
        card["note"] = string.Format(LM.Get("corps_manual_row"), NameOf(realm), CorpsSystem.ManualCount(realm), CorpsSystem.ManualLimit(realm));
        string go = LM.Get("terminal_modern_go");
        var recruit = new List<JObject>();
        foreach (City seatCity in CorpsSystem.ManualSeats(realm, MilRecruitSeats))
        {
            string blocker = CorpsSystem.ManualBlocker(realm, seatCity, true);
            var act = new JObject
            {
                ["id"] = "recruit", ["target"] = seatCity.getID().ToString(), ["label"] = TerminalIntel.Strip(seatCity.GetCityName()), ["go"] = go,
                ["sub"] = $"{CorpsSystem.ShortStrength(CorpsSystem.ManualSize(realm, seatCity))} · {MoneyDisplay.Format(CorpsSystem.ManualCost(realm, seatCity))}"
            };
            if (blocker != null) act["off"] = LM.Get(blocker);
            recruit.Add(act);
        }
        card.XAdd(XActs(recruit));
        var disband = new List<JObject>();
        foreach (CorpsData corps in CorpsSystem.Of(realm).Where(Idle).OrderByDescending(item => item.strength).Take(MaxDisband))
            disband.Add(new JObject
            {
                ["id"] = "fiscal:disband:" + corps.id, ["label"] = TerminalIntel.Strip(CorpsSystem.Name(corps)), ["go"] = LM.Get("fiscal_disband"),
                ["sub"] = string.Format(LM.Get("fiscal_corps_line"), (int)corps.strength, CorpsSystem.Home(corps) is City home ? TerminalIntel.Strip(home.GetCityName()) : "")
            });
        card.XAdd(XHead(LM.Get("fiscal_disband_title")));
        card.XAdd(disband.Count > 0 ? XActs(disband) : XNote(LM.Get("fiscal_disband_none")));
        return card;
    }

    private static JObject MilLogCard(List<Kingdom> realms)
    {
        var card = XCard(LM.Get("corps_log_title"), "a_history");
        foreach ((double time, string text) in realms.SelectMany(FrontSystem.LogOf).OrderByDescending(entry => entry.time).Take(MilLog))
        {
            int years = Date.getYearsSince(time);
            card.XAdd(XRow(TerminalIntel.Strip(text), years <= 0 ? LM.Get("court_log_this_year") : string.Format(LM.Get("court_log_years_ago"), years), "m"));
        }
        if (XEmpty(card)) card.XAdd(XNote(LM.Get("corps_log_none")));
        return card;
    }
}
