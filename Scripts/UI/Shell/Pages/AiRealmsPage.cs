using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 天下窗口的「AI 诸国」页(参考稿 x03)：哪几国交给了 AI，各是什么性子、打算怎么走；天下图上亮着的就是它们；近来各办了什么
public static class AiRealmsPage
{
    private static void Open(Kingdom realm) => KingdomOverviewWindow.Open(realm, KingdomOverviewWindow.AiRule);

    public static void Draw(Pane page, Action redraw)
    {
        ScribeSettings settings = ScribeSettings.Current;
        List<(AiRulerSeat seat, Kingdom realm)> all = AiRulerBook.Seats.Where(seat => seat.active).Select(seat => (seat, AiRulerBook.RealmOf(seat)))
            .Where(pair => pair.Item2 != null).ToList();
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityEngine.Events.UnityAction)>(),
            ("edict", string.Format(LM.Get("ai_ruler_times"), settings.ai_asks), ShellColors.Text, LM.Get("ai_ruler_asks_all")),
            settings.Provider.relay
                ? ("cash_coins", settings.relay_left < 0d ? "…" : string.Format(LM.Get("ai_ruler_yuan"), AiRulerPage.Yuan(RelayRules.Shown(settings.relay_left))), ShellColors.Gold, LM.Get("relay_left"))
                : ("cash_coins", $"{AiRulerPage.Yuan(settings.ai_spent)} / {string.Format(LM.Get("ai_ruler_yuan"), settings.ai_budget.ToString("0.#"))}", ShellColors.Gold,
                    LM.Get("ai_ruler_budget")));
        const float side = 340f, gap = 8f, news = 250f;
        float tall = page.H - top, left = side + gap, wide = page.W - left;
        int most = AiRulerBook.Rules.most_realms;
        Pane list = page.Card(0f, top, side, tall, LM.Get("ai_ruler_realms"), "imperial_seal", $"{all.Count} / {most}");
        float part = (list.H - 82f) / most;
        if (all.Count == 0) list.Empty("imperial_seal", LM.Get("ai_ruler_realms_none"));
        for (int i = 0; i < all.Count; i++)
        {
            (AiRulerSeat seat, Kingdom realm) = all[i];
            Pane cell = list.Cell(0f, i * part, list.W, part - gap);
            cell.Fill(0f, 0f, 4f, part - gap, ShellArt.Nation(realm));
            cell.Flag(realm, 14f, 12f, 60f);
            cell.Text(realm.GetKingdomName(), 86f, 8f, list.W - 150f, 28f, ShellColors.Gold, 18f);
            cell.Text(AiRulerBadge.StateText(seat), 86f, 36f, list.W - 150f, 22f, seat.failed.Length > 0 ? ShellColors.Muted : ShellColors.Cyan, 14f);
            cell.Picture(AiRulerBadge.Picture(seat), list.W - 52f, 10f, 42f, 42f);
            cell.IconText(AiRulerPage.PersonIcon(seat.person), AiRulerPage.PersonName(seat.person), 14f, 66f);
            cell.IconText("city", WarSituation.SideCities(realm).ToString(), 118f, 66f);
            cell.IconText("calendar", AiRulerBadge.NextText(seat), 186f, 66f, ShellColors.Muted, 14f, list.W - 192f);
            cell.Paragraph(14f, 102f, list.W - 28f, seat.strategy.Length > 0 ? seat.strategy : LM.Get("ai_ruler_strategy_none"), ShellColors.Text, 14f);
            cell.Hit(0f, 0f, list.W, part - gap, () => Open(realm));
        }
        list.Button(LM.Get("ai_ruler_recall_all"), list.W - 130f, list.H - 36f, 130f, 34f, AiRuler.RecallAll, true, all.Count > 0);
        // 生气总开关、诏书弹窗开关(用户 2026-12-19)
        list.Icon("sun", 0f, list.H - 32f, 24f);
        list.Toggle(28f, list.H - 31f, settings.ai_lively, () =>
        {
            settings.ai_lively = !settings.ai_lively;
            ScribeSettings.Save();
            AiRulerBook.Touch();
            redraw();
        }, LM.Get("ai_ruler_lively_all"), LM.Get("ai_ruler_lively_all_tip"));
        list.Icon("tablet", 84f, list.H - 32f, 24f);
        list.Toggle(112f, list.H - 31f, settings.ai_popups, () =>
        {
            settings.ai_popups = !settings.ai_popups;
            ScribeSettings.Save();
            if (!settings.ai_popups) EdictHerald.Clear();
            redraw();
        }, LM.Get("ai_ruler_popups"), LM.Get("ai_ruler_popups_tip"));
        // 地图上画什么(见 AiRulerMap，用户 2026-12-20)：方略箭头、军令箭头、落点标记、国书往来
        void MapToggle(float x, string icon, string key, bool on, global::System.Action flip)
        {
            list.Icon(icon, x, list.H - 66f, 24f);
            list.Toggle(x + 28f, list.H - 65f, on, () =>
            {
                flip();
                ScribeSettings.Save();
                AiRulerMap.Dirty();
                redraw();
            }, LM.Get("ai_map_show_" + key), LM.Get("ai_map_show_" + key + "_tip"));
        }
        MapToggle(0f, "compass", "plan", settings.ai_map_plan, () => settings.ai_map_plan = !settings.ai_map_plan);
        MapToggle(78f, "flag", "orders", settings.ai_map_orders, () => settings.ai_map_orders = !settings.ai_map_orders);
        MapToggle(156f, "city", "marks", settings.ai_map_marks, () => settings.ai_map_marks = !settings.ai_map_marks);
        MapToggle(234f, "envoy", "letters", settings.ai_map_letters, () => settings.ai_map_letters = !settings.ai_map_letters);

        Pane map = page.Card(left, top, wide, tall - news - gap, LM.Get("world_map"), "globe", LM.Get("ai_ruler_map_tip"));
        ShellMap.Realms(map, 0f, 0f, map.W, map.H, "world:ai", all.Select(pair => pair.realm).ToList(), LM.Get("mini_map_zoom_hint"),
            kingdom => kingdom.GetKingdomName(), Open);

        Pane recent = page.Card(left, top + tall - news, wide, news, LM.Get("ai_ruler_recent"), "tablet");
        var lines = all.SelectMany(pair => pair.seat.decisions.Select(made => (pair.realm, made))).OrderByDescending(pair => pair.made.at)
            .Take(Mathf.FloorToInt(recent.H / 34f)).ToList();
        if (lines.Count == 0) recent.Empty("tablet", LM.Get("ai_ruler_record_none"));
        for (int i = 0; i < lines.Count; i++)
        {
            (Kingdom realm, AiRulerDecision made) = lines[i];
            float y = i * 34f;
            recent.Flag(realm, 0f, y + 3f, 36f);
            recent.Text(made.era, 46f, y, 130f, 32f, ShellColors.Cyan, 13f);
            string deeds = string.Join(LM.Get("punct_comma"), made.deeds.Where(deed => deed.done).Select(AiRulerPage.DeedLine));
            recent.Text(made.title + (deeds.Length > 0 ? LM.Get("punct_colon") + deeds : ""), 180f, y, recent.W - 184f, 32f, ShellColors.Text, 15f);
            recent.Hit(0f, y, recent.W, 32f, () => Open(realm), made.title, made.reason);
        }
        AiRulerWatch.Attach(page, redraw);
    }
}
