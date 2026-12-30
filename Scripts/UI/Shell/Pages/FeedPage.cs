using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 天下窗口的「播报」页(参考稿 Tasks/ui-mockups/build_world_feed.py)：屏幕提示报多少、报哪国；点图选国；近来上过屏的几条。规则见 WorldFeed
public static class FeedPage
{
    private static readonly string[] LevelIcons = { "bell", "tablet", "list" };
    private static readonly string[] LevelKeys = { "brief", "medium", "full" };

    public static void Draw(Pane page, Action redraw)
    {
        const float side = 340f, gap = 8f, levels = 168f, news = 224f, row = 46f, line = 34f;
        WorldFeed.Prune();
        List<Kingdom> watched = WorldFeed.Watched();
        void Again()
        {
            RealmMiniMap.Invalidate();
            redraw();
        }
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityEngine.Events.UnityAction)>(),
            ("bell", string.Format(LM.Get("world_feed_year"), WorldFeed.CountThisYear()), ShellColors.Text, LM.Get("world_feed_year_tip")));
        float tall = page.H - top, left = side + gap, wide = page.W - left;

        Pane much = page.Card(0f, top, side, levels, LM.Get("world_feed_much"));
        float cell = (much.W - 12f) / 3f;
        for (int i = 0; i < LevelKeys.Length; i++)
        {
            int level = i;
            string key = "world_feed_" + LevelKeys[i];
            much.Tile(i * (cell + 6f), 0f, cell, much.H, LevelIcons[i], LM.Get(key), LM.Get(key + "_line"), null, WorldFeed.Level == i, true, () =>
            {
                WorldFeed.Level = level;
                redraw();
            }, LM.Get(key + "_tip"));
        }

        Pane who = page.Card(0f, top + levels + gap, side, tall - levels - gap, LM.Get("world_feed_who"), (string)null,
            watched.Count > 0 ? string.Format(LM.Get("world_feed_count"), watched.Count) : null);
        who.Chips(0f, 0f, (LM.Get("world_feed_world"), !WorldFeed.Only, () =>
        {
            WorldFeed.Only = false;
            Again();
        }), (LM.Get("world_feed_only"), WorldFeed.Only, () =>
        {
            WorldFeed.Only = true;
            Again();
        }));
        const float head = 38f, foot = 42f;
        float room = who.H - head - foot;
        if (!WorldFeed.Only || watched.Count == 0)
            who.Empty(WorldFeed.Only ? "compass" : "globe", LM.Get(WorldFeed.Only ? "world_feed_pick" : "world_feed_everyone"));
        else
        {
            Pane list = who.Scroll(0f, head, who.W, room, watched.Count * (row + 6f), "world_feed");
            for (int i = 0; i < watched.Count; i++)
            {
                Kingdom realm = watched[i];
                Pane item = list.Cell(0f, i * (row + 6f), list.W, row);
                item.Fill(0f, 0f, 4f, row, ShellArt.Nation(realm));
                item.Flag(realm, 12f, 8f, 44f);
                item.Text(realm.GetKingdomName(), 66f, 0f, list.W - 66f - 112f, row, ShellColors.Gold, 16f);
                item.IconText("city", (realm.cities?.Count ?? 0).ToString(), list.W - 106f, 9f);
                item.Button("×", list.W - 36f, 9f, 28f, 28f, () =>
                {
                    WorldFeed.Toggle(realm);
                    Again();
                }, true);
            }
            who.Button(LM.Get("world_feed_clear"), 0f, who.H - 34f, who.W, 34f, () =>
            {
                WorldFeed.Clear();
                Again();
            }, true);
        }

        Pane map = page.Card(left, top, wide, tall - news - gap, LM.Get("world_feed_map"));
        ShellMap.Realms(map, 0f, 0f, map.W, map.H, "world:feed", WorldFeed.Only ? watched : new List<Kingdom>(), LM.Get("mini_map_zoom_hint"),
            kingdom => kingdom.GetKingdomName(), kingdom =>
            {
                // 图上看的是天下时点一国：从头选起，不接着上回留下的名单
                if (!WorldFeed.Only) WorldFeed.Clear();
                WorldFeed.Toggle(kingdom);
                Again();
            });

        Pane recent = page.Card(left, top + tall - news, wide, news, LM.Get("world_feed_recent"));
        List<WorldFeed.Line> lines = WorldFeed.Recent.Reverse().Take(Mathf.FloorToInt((recent.H + 4f) / (line + 4f))).ToList();
        if (lines.Count == 0) recent.Empty("bell", LM.Get("world_feed_none"));
        for (int i = 0; i < lines.Count; i++)
        {
            WorldFeed.Line shown = lines[i];
            Pane item = recent.Cell(0f, i * (line + 4f), recent.W, line);
            string icon = shown.Asset?.path_icon;
            item.Picture((string.IsNullOrEmpty(icon) ? null : SpriteTextureLoader.getSprite(icon)) ?? ShellArt.Icon("tablet"), 6f, 5f, 24f, 24f);
            Kingdom realm = World.world.kingdoms.get(shown.Kingdom);
            bool flagged = realm?.data != null && !realm.isRekt();
            if (flagged) item.Flag(realm, 38f, 6f, 32f);
            float from = flagged ? 80f : 38f;
            item.Text(shown.Text, from, 0f, recent.W - from - 100f, line, ShellColors.Text, 14f);
            item.Text(string.Format(LM.Get("world_date"), Date.getYear(shown.At), Date.getMonth(shown.At)), recent.W - 94f, 0f, 88f, line, ShellColors.Muted, 13f,
                TextAnchor.MiddleRight);
        }
    }
}
