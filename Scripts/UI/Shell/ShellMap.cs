using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell;

// 新界面里的简化地图：图占满给的框，右上角「对准」「全图」，底下一行字写指着的是谁。取样、缩放、拖动见 RealmMiniMap、ClaimTargetMap。
// 怎么上色、怎么分界由页面给(paint)；界线只画页面要的那一层，不画城界(用户 2026-12-13 "该显示什么边界不该显示什么边界不知道吗")
public static class ShellMap
{
    private const float CaptionHeight = 24f;

    // paint：按取好的一片画一帧；第二个参数改底下那行字(空 = 回到 legend)。
    // center：开头(与「对准」)只看这一处四周、横着 span 格地；focus 本来就占得比这小的照旧看全
    public static void Place(Pane pane, float x, float y, float width, float height, string key, IEnumerable<Kingdom> focus, string legend,
        Func<RealmMiniMap.MapData, Action<string>, ClaimTargetMap.Frame> paint, Vector2? center = null, int span = 0)
    {
        float tall = height - CaptionHeight;
        Pane holder = pane.Sub(x, y, width, tall, "Map");
        PixelLabel caption = pane.Text(legend, x, y + tall + 2f, width, CaptionHeight - 2f, ShellColors.Muted, 14f);
        RectInt home;
        try
        {
            home = RealmMiniMap.Region(RealmMiniMap.Snapshot(), focus, width / tall);
            if (center is { } at && span > 0 && home.width > span) home = Around(at, span, width / tall);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][简图] 没画成: {exception.Message}");
            return;
        }
        void Say(string text)
        {
            if (caption != null) caption.Text = string.IsNullOrEmpty(text) ? legend : text;
        }
        ClaimTargetMap map = ClaimTargetMap.Create(holder.Rect, width * Pane.K, tall * Pane.K, home, tiles => paint(RealmMiniMap.Snapshot(tiles), Say), key);
        var view = (RectTransform)map.transform.parent;
        view.anchorMin = view.anchorMax = view.pivot = new Vector2(0f, 1f);
        view.anchoredPosition = Vector2.zero;
        Pane tools = pane.Sub(x, y, width, 34f, "MapTools");
        tools.Outline(0f, 0f, width, tall, ShellColors.Edge);
        string near = LM.Get("mini_map_home"), whole = LM.Get("mini_map_whole");
        float right = width - Pane.TextWidth(near, 15f) - Pane.TextWidth(whole, 15f) - 52f - 5f - 6f;
        tools.Chips(right, 6f, (near, false, map.Home), (whole, false, map.Whole));
    }

    // 以 at 为中心、横着 span 格的一片；伸出地图的由 ClaimTargetMap.Fit 收回来
    internal static RectInt Around(Vector2 at, int span, float aspect)
    {
        int height = Mathf.Max(1, Mathf.RoundToInt(span / aspect));
        return new RectInt(Mathf.RoundToInt(at.x - span / 2f), Mathf.RoundToInt(at.y - height / 2f), span, height);
    }

    // 各国的底色：国旗色压暗，本国提亮
    public static Color32 Tone(Kingdom kingdom, bool own) =>
        own ? RealmMiniMap.Mix(ShellArt.Nation(kingdom), RealmMiniMap.White, 0.28f) : ShellColors.Shade(ShellArt.Nation(kingdom), 0.78f);

    // 各国的重心上插旗：must 里的必插，其余从大到小至多 most 面，太小的不插
    public static void PlantFlags(ClaimTargetMap.Frame frame, RealmMiniMap.MapData map, ICollection<Kingdom> must, int most)
    {
        int kingdoms = map.Kingdoms.Count;
        var sumX = new float[kingdoms];
        var sumY = new float[kingdoms];
        var count = new int[kingdoms];
        for (int at = 0; at < map.Owner.Length; at++)
        {
            int owner = map.Owner[at];
            if (owner < 0) continue;
            sumX[owner] += at % map.Width;
            sumY[owner] += at / map.Width;
            count[owner]++;
        }
        int least = Mathf.Max(16, map.Owner.Length / 160), shown = 0;
        foreach (int i in Enumerable.Range(0, kingdoms).Where(i => count[i] > 0).OrderByDescending(i => must.Contains(map.Kingdoms[i])).ThenByDescending(i => count[i]))
        {
            if (!must.Contains(map.Kingdoms[i]) && (count[i] < least || shown >= most)) continue;
            shown++;
            frame.AddMark(sumX[i] / count[i], sumY[i] / count[i], KingdomFlagSystem.FlagPicture(map.Kingdoms[i]), 34f * Pane.K);
        }
    }

    // 天下各国的图：focus 里的描金边，striped 里的铺斜纹，点一国 pick
    public static void Realms(Pane pane, float x, float y, float width, float height, string key, ICollection<Kingdom> focus, string legend,
        Func<Kingdom, string> tell, Action<Kingdom> pick, ICollection<Kingdom> striped = null)
    {
        var tones = new Dictionary<Kingdom, Color32>();
        Place(pane, x, y, width, height, key, focus, legend, (map, say) =>
        {
            var pixels = new Color32[map.Owner.Length];
            for (int at = 0; at < pixels.Length; at++)
            {
                int owner = map.Owner[at];
                if (owner < 0)
                {
                    pixels[at] = owner == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
                    continue;
                }
                Kingdom kingdom = map.Kingdoms[owner];
                if (!tones.TryGetValue(kingdom, out Color32 tone)) tones[kingdom] = tone = Tone(kingdom, focus.Contains(kingdom));
                bool stripe = striped is { Count: > 0 } && (at % map.Width + at / map.Width) / 3 % 2 == 0 && striped.Contains(kingdom);
                pixels[at] = stripe ? RealmMiniMap.Mix(tone, ShellColors.Gold, 0.7f) : tone;
            }
            RealmMiniMap.Outline(map, pixels, map.Owner, group => group >= 0 && focus.Contains(map.Kingdoms[group]), ShellColors.Gold);
            var frame = new ClaimTargetMap.Frame
            {
                Width = map.Width, Height = map.Height, Pixels = pixels,
                OnClick = (px, py) =>
                {
                    int owner = map.Owner[py * map.Width + px];
                    if (owner >= 0) pick?.Invoke(map.Kingdoms[owner]);
                },
                OnHover = (px, py) =>
                {
                    int owner = px < 0 ? -1 : map.Owner[py * map.Width + px];
                    say(owner < 0 ? null : tell(map.Kingdoms[owner]));
                }
            };
            PlantFlags(frame, map, striped is { Count: > 0 } ? focus.Concat(striped).ToList() : focus, 12);
            return frame;
        });
    }

    // 按国上色的图(成员国、属国、政制页的央地与制裁国……)：color 给空的是不相干的国家，压暗；ring 描金边，flags 里的插旗
    public static void Tinted(Pane pane, float x, float y, float width, float height, string key, ICollection<Kingdom> focus, string legend,
        Func<Kingdom, Color32?> color, Kingdom ring, ICollection<Kingdom> flags, Func<Kingdom, string> tell, Action<Kingdom> pick) =>
        Place(pane, x, y, width, height, key, focus, legend, (map, say) =>
        {
            Color32[] tones = map.Kingdoms.Select(kingdom => color(kingdom) ?? RealmMiniMap.QuietColor).ToArray();
            var pixels = new Color32[map.Owner.Length];
            for (int at = 0; at < pixels.Length; at++)
            {
                int owner = map.Owner[at];
                pixels[at] = owner >= 0 ? tones[owner] : owner == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
            }
            RealmMiniMap.Outline(map, pixels, map.Owner, owner => owner >= 0 && map.Kingdoms[owner] == ring, ShellColors.Gold);
            var frame = new ClaimTargetMap.Frame
            {
                Width = map.Width, Height = map.Height, Pixels = pixels,
                OnClick = (px, py) =>
                {
                    int owner = map.Owner[py * map.Width + px];
                    if (owner >= 0) pick?.Invoke(map.Kingdoms[owner]);
                },
                OnHover = (px, py) =>
                {
                    int owner = px < 0 ? -1 : map.Owner[py * map.Width + px];
                    say(owner < 0 ? null : tell(map.Kingdoms[owner]));
                }
            };
            PlantFlags(frame, map, flags, 0);
            return frame;
        });

    // 各城分着色的图(厂区、信众、文化、封地、宣称……)：color 给空的按底色压暗；border 说哪些城算一片(空 = 按国)，只在片与片之间画界；
    // mark 给要插的小图标(空 = 不插)；点一城 pick；over 在界线上再画一层(航路)，给各城的重心
    public static void Cities(Pane pane, float x, float y, float width, float height, string key, IEnumerable<Kingdom> focus, string legend,
        Func<City, Color32?> color, Func<City, object> border = null, Func<City, bool> ringed = null, Func<City, Sprite> mark = null,
        Func<City, string> tell = null, Action<City> pick = null, Action<RealmMiniMap.MapData, Color32[], Dictionary<City, Vector2>> over = null)
    {
        border ??= city => city.kingdom;
        Place(pane, x, y, width, height, key, focus, legend, (map, say) =>
        {
            int count = map.Cities.Count;
            var tones = new Color32[count];
            var group = new int[count];
            var ring = new List<bool>();
            var groups = new Dictionary<object, int>();
            for (int i = 0; i < count; i++)
            {
                City city = map.Cities[i];
                tones[i] = color(city) ?? RealmMiniMap.QuietColor;
                // 描边的城单独成片，好在它外沿画金线
                bool on = ringed != null && ringed(city);
                object part = on ? ("ring", border(city)) : border(city) ?? "none";
                if (!groups.TryGetValue(part, out group[i]))
                {
                    groups[part] = group[i] = ring.Count;
                    ring.Add(on);
                }
            }
            var pixels = new Color32[map.City.Length];
            var cell = new int[map.City.Length];
            var sumX = new float[count];
            var sumY = new float[count];
            var size = new int[count];
            for (int at = 0; at < pixels.Length; at++)
            {
                int city = map.City[at];
                if (city < 0)
                {
                    pixels[at] = map.Owner[at] == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
                    cell[at] = map.Owner[at] == -2 ? -2 : -1;
                    continue;
                }
                pixels[at] = tones[city];
                cell[at] = group[city];
                sumX[city] += at % map.Width;
                sumY[city] += at / map.Width;
                size[city]++;
            }
            RealmMiniMap.Outline(map, pixels, cell, part => part >= 0 && ring[part], ShellColors.Gold);
            if (over != null)
                over(map, pixels, Enumerable.Range(0, count).Where(i => size[i] > 0).ToDictionary(i => map.Cities[i], i => new Vector2(sumX[i] / size[i], sumY[i] / size[i])));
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
                    if (At(px, py) is City city) pick?.Invoke(city);
                },
                OnHover = (px, py) => say(At(px, py) is City city ? tell?.Invoke(city) ?? city.name : null)
            };
            if (mark != null)
                for (int i = 0; i < count; i++)
                    if (size[i] > 0 && mark(map.Cities[i]) is Sprite sprite) frame.AddMark(sumX[i] / size[i], sumY[i] / size[i], sprite, 28f * Pane.K);
            return frame;
        });
    }
}
