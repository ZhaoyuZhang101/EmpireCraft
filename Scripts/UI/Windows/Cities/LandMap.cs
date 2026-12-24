using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 图上插的一个记号(世界格)：指着写 Tell，点了走 Pick；On 的画大一号
public sealed class LandMark
{
    public int X, Y;
    public Sprite Icon;
    public bool On;
    public string Tell;
    public Action Pick;
}

// 以一片地(一座城、一片无人区)为中心的简图：ShellMap.Place 的视野按国家取，这里按地块取，其余照它的样子(底下一行字、右上「对准」「全图」)
public static class LandMap
{
    private const float CaptionHeight = 24f;

    public static void Place(Pane pane, float x, float y, float width, float height, string key, IEnumerable<TileZone> zones, string legend,
        Func<RealmMiniMap.MapData, Action<string>, ClaimTargetMap.Frame> paint, bool bare = false)
    {
        // bare：图占满，「对准」「全图」放到图上头那一行的右端，底下不写字
        float tall = bare ? height : height - CaptionHeight;
        Pane holder = pane.Sub(x, y, width, tall, "Map");
        PixelLabel caption = bare ? null : pane.Text(legend, x, y + tall + 2f, width, CaptionHeight - 2f, ShellColors.Muted, 14f);
        void Say(string text)
        {
            if (caption != null) caption.Text = string.IsNullOrEmpty(text) ? legend : text;
        }
        ClaimTargetMap map;
        try
        {
            map = ClaimTargetMap.Create(holder.Rect, width * Pane.K, tall * Pane.K, Around(zones, width / tall),
                tiles => paint(RealmMiniMap.Snapshot(tiles), Say), key);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][简图] 没画成: {exception.Message}");
            return;
        }
        var view = (RectTransform)map.transform.parent;
        view.anchorMin = view.anchorMax = view.pivot = new Vector2(0f, 1f);
        view.anchoredPosition = Vector2.zero;
        Pane tools = pane.Sub(x, bare ? y - 34f : y, width, 34f, "MapTools");
        tools.Outline(0f, bare ? 34f : 0f, width, tall, ShellColors.Edge);
        string near = LM.Get("mini_map_home"), whole = LM.Get("mini_map_whole");
        float right = width - Pane.TextWidth(near, 15f) - Pane.TextWidth(whole, 15f) - 52f - 5f - (bare ? 0f : 6f);
        tools.Chips(right, bare ? 0f : 6f, (near, false, map.Home), (whole, false, map.Whole));
    }

    // 这些地块外接的方框，四边各留一点，撑成 aspect 的宽高比
    private static RectInt Around(IEnumerable<TileZone> zones, float aspect)
    {
        RectInt whole = RealmMiniMap.Whole(aspect);
        int size = Config.CITY_ZONE_SIZE, minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        if (zones != null)
            foreach (TileZone zone in zones)
            {
                if (zone == null) continue;
                minX = Mathf.Min(minX, zone.x * size);
                minY = Mathf.Min(minY, zone.y * size);
                maxX = Mathf.Max(maxX, (zone.x + 1) * size);
                maxY = Mathf.Max(maxY, (zone.y + 1) * size);
            }
        if (minX > maxX) return whole;
        float width = (maxX - minX) * 1.3f + 16f, height = (maxY - minY) * 1.3f + 16f;
        if (width / height < aspect) width = height * aspect;
        else height = width / aspect;
        if (width >= whole.width || height >= whole.height) return whole;
        int w = Mathf.Max(1, Mathf.RoundToInt(width)), h = Mathf.Max(1, Mathf.RoundToInt(height));
        return new RectInt(Mathf.Clamp(Mathf.RoundToInt((minX + maxX - width) / 2f), whole.x, whole.xMax - w),
            Mathf.Clamp(Mathf.RoundToInt((minY + maxY - height) / 2f), whole.y, whole.yMax - h), w, h);
    }

    // 一座城与四邻：本城提亮描金，别的城按国旗色压暗；点记号附近选记号，点别的城 pick
    public static void Town(Pane pane, float x, float y, float width, float height, string key, City home, string legend,
        IReadOnlyList<LandMark> marks = null, Action<City> pick = null) =>
        Place(pane, x, y, width, height, key, home.zones, legend, (map, say) =>
        {
            int own = map.CityIndex.TryGetValue(home.id, out int index) ? index : -5, count = map.Cities.Count;
            var tones = new Color32[count];
            for (int i = 0; i < count; i++)
                tones[i] = i == own ? ShellMap.Tone(home.kingdom, true) : ShellColors.Shade(ShellMap.Tone(map.Cities[i].kingdom, false), 0.75f);
            var pixels = new Color32[map.City.Length];
            var cell = new int[map.City.Length];
            for (int at = 0; at < pixels.Length; at++)
            {
                int city = map.City[at];
                bool water = map.Owner[at] == -2;
                pixels[at] = city >= 0 ? tones[city] : water ? RealmMiniMap.Water : RealmMiniMap.Wild;
                cell[at] = city >= 0 ? city : water ? -2 : -1;
            }
            RealmMiniMap.Outline(map, pixels, cell, part => part == own, ShellColors.Gold);

            Vector2 Spot(LandMark mark) => new((mark.X - map.X0) / (float)map.Step, (mark.Y - map.Y0) / (float)map.Step);
            LandMark Near(int px, int py)
            {
                if (px < 0 || marks == null) return null;
                float best = Mathf.Max(3f, map.Width / 40f);
                LandMark found = null;
                foreach (LandMark mark in marks)
                {
                    float far = Vector2.Distance(new Vector2(px, py), Spot(mark));
                    if (far >= best) continue;
                    best = far;
                    found = mark;
                }
                return found;
            }
            City At(int px, int py)
            {
                int city = px < 0 ? -1 : map.City[py * map.Width + px];
                return city < 0 ? null : map.Cities[city];
            }
            var frame = new ClaimTargetMap.Frame
            {
                Width = map.Width, Height = map.Height, Pixels = pixels,
                OnClick = (px, py) =>
                {
                    if (Near(px, py) is { } mark) mark.Pick?.Invoke();
                    else if (At(px, py) is City city && city != home) pick?.Invoke(city);
                },
                OnHover = (px, py) => say(Near(px, py)?.Tell ?? At(px, py)?.name)
            };
            if (marks == null) return frame;
            foreach (LandMark mark in marks)
            {
                Vector2 spot = Spot(mark);
                if (spot.x >= 0f && spot.y >= 0f && spot.x < map.Width && spot.y < map.Height)
                    frame.AddMark(spot.x, spot.y, mark.Icon, (mark.On ? 40f : 26f) * Pane.K);
            }
            return frame;
        });
}
