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

// 国势页的「军务」(用户 2026-12-08 要把游戏里的军事页搬到手机)：照 EmpireWindow.Military / KingdomMilitaryWindow 的口径。
// 总览与各页的组织见 TerminalHost.MilitaryHub；这里是点进去以后几页的卡片：兵种建制、将领、海军、军团纪事。
// 军务是自家的事，不过迷雾、不打折(同国势里"自家的事不打折"的几页)
public static partial class TerminalHost
{
    private const int MilGeneralRows = 16, MilLog = 8, MilRecruitSeats = 5;
    private static readonly string[] MilColors = { "b", "i", "o", "g", "p", "a", "u", "w" };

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

    private static string MilTask(Kingdom kingdom, CorpsData corps)
    {
        string text = LM.Get("corps_task_" + corps.task);
        if (CorpsCommandSystem.Ordered(kingdom, corps)) text = LM.Get("corps_task_ordered") + text;
        City sector = corps.sector_city_id >= 0 ? World.world.cities.get(corps.sector_city_id) : null;
        if (sector?.data != null && !sector.isRekt()) text += " " + TerminalIntel.Strip(sector.GetCityName());
        return text;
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
