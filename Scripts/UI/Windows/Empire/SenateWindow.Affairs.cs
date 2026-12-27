using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 院务页：元老分派、朝廷的疑心、外派站、生活秘书与保密(见 TransmigrantSystem 的 Postings、Siege、Stations)
public partial class SenateWindow
{
    private const float AffairsLeft = 590f, AffairsUpper = 336f;

    private static readonly (AosongRules.Duty duty, string icon, string key)[] Duties =
    {
        (AosongRules.Duty.Army, "helmet", "army"), (AosongRules.Duty.District, "city", "district"),
        (AosongRules.Duty.Station, "envoy", "station"), (AosongRules.Duty.Workshop, "factory", "workshop")
    };

    private void DrawAffairs(Pane page, Kingdom realm, TransmigrantState state)
    {
        TransmigrantSystem.PostingReport report = TransmigrantSystem.Postings(realm);
        List<KingdomTitle> gateways = TransmigrantSystem.OpenGateways(realm, state);
        string aim = gateways.Count == 0 ? LM.Get("senate_cities")
            : LM.Get("senate_cities") + "\n" + string.Format(LM.Get("senate_gateway"), string.Join(LM.Get("list_separator"), gateways.Select(title => title.data.name)));
        float top = RealmShell.Head(page, NoChips,
            ("people", $"{LM.Get("senate_affairs_able")} {Mathf.RoundToInt(report.able)}", ShellColors.Text, string.Format(LM.Get("senate_affairs_able_tip"), report.senators, AosongRules.Config.senator_max_age)),
            ("city", string.Format(LM.Get("senate_unit_district"), report.cities), ShellColors.Text, aim),
            ("helmet", Short(TransmigrantSystem.FuboStrength(realm)), ShellColors.Green, LM.Get("senate_duty_army")),
            ("cash_coins", MoneyDisplay.Format(realm.GetMoney()), ShellColors.Text, LM.Get("label_treasury")));
        float right = AffairsLeft + 8f, low = top + AffairsUpper + 8f;
        DrawPostings(page.Card(0f, top, AffairsLeft, AffairsUpper, LM.Get("senate_postings"), "people"), report);
        DrawSuspicion(page.Card(right, top, page.W - right, AffairsUpper, TransmigrantSystem.SuspicionTitle(state), "eye"), realm, state);
        int cap = Mathf.Max(AosongRules.Config.StationCap(state.stage), state.stations?.Count ?? 0);
        DrawStations(page.Card(0f, low, AffairsLeft, page.H - low, LM.Get("senate_duty_station"), "envoy", $"{state.stations?.Count ?? 0} / {cap}"), realm, state, cap);
        DrawSecrecy(page.Card(right, low, page.W - right, page.H - low, LM.Get("senate_secrecy"), "lock"), state, report);
    }

    private static void DrawPostings(Pane card, TransmigrantSystem.PostingReport report)
    {
        int[] counts = { report.corps, report.cities, report.stations, report.factories };
        float tall = (card.H - 24f) / 4f;
        for (int i = 0; i < Duties.Length; i++)
        {
            (AosongRules.Duty duty, string icon, string key) = Duties[i];
            float cover = report.Cover(duty);
            Color32 color = cover >= 1f ? ShellColors.Green : ShellColors.Gold;
            Pane cell = card.Cell(0f, i * (tall + 8f), card.W, tall);
            cell.Icon(icon, 12f, (tall - 40f) / 2f, 40f);
            cell.Text(LM.Get("senate_duty_" + key), 64f, 6f, 120f, 26f, ShellColors.Text, 18f);
            cell.Text(string.Format(LM.Get("senate_unit_" + key), counts[i]), 64f, 32f, 120f, 22f, ShellColors.Muted, 14f);
            cell.Bar(190f, tall / 2f - 6f, cell.W - 310f, 12f, (cover, color));
            cell.Text($"{Mathf.RoundToInt(report.given[i])} / {Mathf.RoundToInt(report.needs[i])}", cell.W - 114f, 0f, 102f, tall, color, 17f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, cell.W, tall, null, LM.Get("senate_duty_" + key), LM.Get("senate_duty_" + key + "_tip"));
        }
    }

    private static void DrawSuspicion(Pane card, Kingdom realm, TransmigrantState state)
    {
        if (!state.western && TransmigrantSystem.DisguiseLord(realm) == null)
        {
            card.Empty("eye", LM.Get(state.revealed ? "senate_suspicion_over" : "senate_suspicion_none"));
            return;
        }
        float max = AosongRules.Config.suspicion_max, share = Mathf.Clamp01(state.suspicion / max), wide = card.W - 32f;
        card.Text(Mathf.RoundToInt(state.suspicion).ToString(), 0f, 0f, card.W, 64f, share >= 0.7f ? ShellColors.Red : ShellColors.Gold, 44f, TextAnchor.MiddleCenter);
        card.Bar(16f, 74f, wide, 14f, (share, share >= 0.7f ? ShellColors.Red : ShellColors.Gold));
        card.Fill(16f + wide - 3f, 68f, 3f, 26f, ShellColors.Red);
        card.Text(state.western ? string.Format(LM.Get("senate_suspicion_limit_west"), AosongRules.Config.coalition_from, max) : string.Format(LM.Get("senate_suspicion_limit"), max), 0f, 94f, card.W, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        List<(string icon, string key, float value)> rows = TransmigrantSystem.SuspicionDrift(realm, state);
        float gap = rows.Count > 3 ? 4f : 8f, tall = (card.H - 126f - gap * (rows.Count - 1)) / rows.Count;
        string patron = TransmigrantSystem.Patron(realm)?.GetKingdomName() ?? LM.Get("label_none");
        for (int i = 0; i < rows.Count; i++)
        {
            Pane cell = card.Cell(0f, 126f + i * (tall + gap), card.W, tall);
            cell.Icon(rows[i].icon, 10f, (tall - 28f) / 2f);
            cell.Text(string.Format(LM.Get(rows[i].key), patron), 48f, 0f, cell.W - 146f, tall);
            cell.Text(rows[i].value.ToString("+0.#;-0.#;0"), cell.W - 92f, 0f, 80f, tall,
                rows[i].value > 0f ? ShellColors.Red : rows[i].value < 0f ? ShellColors.Green : ShellColors.Muted, 18f, TextAnchor.MiddleRight);
        }
    }

    private static void DrawStations(Pane card, Kingdom realm, TransmigrantState state, int cap)
    {
        List<AosongStation> stations = (state.stations ?? new List<AosongStation>()).Where(station => TransmigrantSystem.StationCity(station) != null).ToList();
        // 一屏三处，多了往下滚
        int rows = Mathf.Max(3, Mathf.Max(stations.Count, cap));
        float tall = (card.H - 16f) / 3f;
        Pane list = rows > 3 ? card.Scroll(0f, 0f, card.W, card.H, rows * (tall + 8f) - 8f, "senate_stations") : card;
        for (int i = 0; i < rows; i++)
        {
            Pane cell = list.Cell(0f, i * (tall + 8f), list.W, tall);
            if (i >= stations.Count)
            {
                string text = LM.Get(i < cap ? "senate_station_open" : "senate_station_later");
                float width = Mathf.Min(cell.W - 60f, Pane.TextWidth(text, 15f) + 4f), left = (cell.W - width - 36f) / 2f;
                cell.Icon(i < cap ? "embassy" : "lock", left, (tall - 28f) / 2f, 28f, true);
                cell.Text(text, left + 36f, 0f, width, tall, ShellColors.Muted, 15f);
                continue;
            }
            City city = TransmigrantSystem.StationCity(stations[i]);
            cell.Icon("embassy", 12f, (tall - 44f) / 2f, 44f);
            cell.Text(city.GetCityName(), 68f, tall / 2f - 28f, 180f, 26f, ShellColors.Text, 18f);
            cell.Text(string.Format(LM.Get("senate_station_since"), city.kingdom.GetKingdomName(), Date.getCurrentYear() - stations[i].year + 1), 68f, tall / 2f, 180f, 22f, ShellColors.Muted, 14f);
            cell.IconText("cash_coins", MoneyDisplay.Format(stations[i].earned), 256f, (tall - 30f) / 2f, ShellColors.Green, 17f, 120f);
            cell.Hit(0f, 0f, cell.W - 136f, tall, () => CityOverviewWindow.Open(city), city.GetCityName(), string.Format(LM.Get("senate_station_earned"), MoneyDisplay.Format(stations[i].earned)));
            bool bribes = TransmigrantSystem.StationBribes(realm, stations[i]);
            (string icon, string key, bool on)[] works = { ("hands", "senate_station_bribe", bribes), ("eye", "senate_station_intel", true), ("people", "senate_station_hire", true) };
            for (int j = 0; j < works.Length; j++)
            {
                float x = cell.W - 128f + j * 40f;
                cell.Icon(works[j].icon, x, (tall - 28f) / 2f, 28f, !works[j].on);
                cell.Hit(x, (tall - 28f) / 2f, 28f, 28f, null, null, TransmigrantSystem.Say(works[j].key));
            }
        }
    }

    private static void DrawSecrecy(Pane card, TransmigrantState state, TransmigrantSystem.PostingReport report)
    {
        AosongRules rules = AosongRules.Config;
        float tall = (card.H - 8f) / 2f;
        void Row(int index, string icon, string title, string value, Color32 color, float share, string note, Color32 noteColor)
        {
            Pane cell = card.Cell(0f, index * (tall + 8f), card.W, tall);
            cell.Icon(icon, 14f, 16f, 44f);
            cell.Text(title, 72f, 12f, cell.W - 204f, 26f, ShellColors.Text, 18f);
            cell.Text(value, cell.W - 130f, 12f, 118f, 26f, color, 18f, TextAnchor.MiddleRight);
            cell.Bar(72f, 48f, cell.W - 84f, 12f, (share, color));
            cell.Text(note, 72f, 68f, cell.W - 84f, tall - 72f, noteColor, 15f, TextAnchor.UpperLeft, true);
        }
        float staffed = rules.Secretarial(state.secretaries, report.senators), leak = TransmigrantSystem.LeakRisk(state);
        Row(0, "people", LM.Get("senate_secretaries"), $"{Mathf.RoundToInt(state.secretaries)} / {report.senators}", ShellColors.Gold, staffed,
            state.maid_committee ? string.Format(LM.Get("senate_secretary_gain"), Mathf.RoundToInt(staffed * rules.secretary_bonus * 100f)) : LM.Get("senate_secretary_none"),
            state.maid_committee ? ShellColors.Green : ShellColors.Muted);
        string count = string.Format(LM.Get("senate_leak_count"), state.leaks);
        if (state.arms_clients?.Count > 0) count += " · " + string.Format(LM.Get("senate_arms_clients"), state.arms_clients.Count);
        Row(1, "open_book", LM.Get("senate_leak_year"), $"{Mathf.RoundToInt(leak * 100f)}%", ShellColors.Red, leak / Mathf.Max(0.01f, rules.leak_max),
            TransmigrantSystem.LeakGuarded ? count + " · " + LM.Get("senate_leak_guard") : count, ShellColors.Muted);
    }
}
