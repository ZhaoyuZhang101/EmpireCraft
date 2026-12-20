using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 军事、战争、外交三处的简图：按国上色(不相干的国归成一片灰、不画界)，几国并成一块、描金边、目标城打斜纹、插旗、标军团与交战处。
// 框、缩放、底下那行字见 ShellMap.Place
public static class WarMap
{
    public sealed class Mark
    {
        public Vector2 Tile;
        public Sprite Picture;
        public string Text;
        // 写在图标底下的字，空 = 不写
        public string Label;
        public Action Action;
        public float Size = 26f;
    }

    public sealed class Look
    {
        public IEnumerable<Kingdom> Focus = Enumerable.Empty<Kingdom>();
        // 开头只看这一处四周、横着 Span 格地(空 = 看 Focus 的全境)
        public Vector2? Near;
        public int Span;
        public string Legend = "";
        // 空 = 不相干
        public Func<Kingdom, Color32?> Tone;
        public Func<Kingdom, Kingdom> Group;
        public Func<Kingdom, bool> Ring;
        public ICollection<Kingdom> Flags = new List<Kingdom>();
        public int MoreFlags;
        public Func<City, Color32?> Stripe;
        public List<Mark> Marks = new();
        // 两处之间的虚线(各镇到大营)
        public List<(Vector2 from, Vector2 to)> Links = new();
        public Func<Kingdom, City, string> Tell;
        public Action<Kingdom> Pick;
        public Action<City> PickCity;
        // 标出来的城：给名字的颜色，空 = 不标。图标与名字按要紧的先摆，摆不下的不写名字，放大了再出来
        public Func<City, Color32?> Town;
        // 不管挤不挤都写名字的城(都城、手令要去的)
        public Func<City, bool> KeyTown;
        // 城用什么图标，空 = 小城
        public Func<City, Sprite> TownIcon;
        // 点海面、指着海面
        public Action<TileZone> PickSea;
        public Func<TileZone, string> TellSea;
        // 国内各城之间画淡淡的界(要在图上点城的时候)
        public bool CityLines;
    }

    public static bool TryTile(TileZone zone, out Vector2 at)
    {
        WorldTile tile = zone?.centerTile;
        at = tile == null ? Vector2.zero : new Vector2(tile.x, tile.y);
        return tile != null;
    }

    public static bool TryTile(City city, out Vector2 at)
    {
        WorldTile tile = city?.getTile();
        at = tile == null ? Vector2.zero : new Vector2(tile.x, tile.y);
        return tile != null;
    }

    public static void Draw(Pane pane, float x, float y, float width, float height, string key, Look look)
    {
        var tones = new Dictionary<Kingdom, Color32?>();
        var stripes = new Dictionary<City, Color32?>();
        ShellMap.Place(pane, x, y, width, height, key, look.Focus, look.Legend, (map, say) =>
        {
            int kingdoms = map.Kingdoms.Count;
            var tone = new Color32?[kingdoms];
            var group = new int[kingdoms];
            var ring = new bool[kingdoms];
            for (int i = 0; i < kingdoms; i++)
            {
                Kingdom kingdom = map.Kingdoms[i];
                if (!tones.TryGetValue(kingdom, out tone[i])) tones[kingdom] = tone[i] = look.Tone(kingdom);
                Kingdom head = look.Group?.Invoke(kingdom);
                group[i] = tone[i] == null ? RealmMiniMap.Quiet : head != null && map.KingdomIndex.TryGetValue(head.id, out int at) ? at : i;
            }
            for (int i = 0; i < kingdoms; i++)
                if (tone[i] != null && look.Ring?.Invoke(map.Kingdoms[i]) == true && group[i] >= 0) ring[group[i]] = true;

            var pixels = new Color32[map.Owner.Length];
            var cell = new int[map.Owner.Length];
            for (int at = 0; at < pixels.Length; at++)
            {
                int owner = map.Owner[at];
                if (owner < 0)
                {
                    pixels[at] = owner == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
                    cell[at] = owner;
                    continue;
                }
                cell[at] = group[owner];
                pixels[at] = tone[owner] ?? RealmMiniMap.QuietColor;
                if (look.Stripe == null || map.City[at] < 0) continue;
                City city = map.Cities[map.City[at]];
                if (!stripes.TryGetValue(city, out Color32? stripe)) stripes[city] = stripe = look.Stripe(city);
                if (stripe != null && (at % map.Width + at / map.Width) % 6 < 3) pixels[at] = stripe.Value;
            }
            if (look.CityLines) DrawCityLines(map, pixels, tone);
            RealmMiniMap.Outline(map, pixels, cell, part => part >= 0 && part < kingdoms && ring[part], ShellColors.Gold);

            foreach ((Vector2 from, Vector2 to) in look.Links) DrawLink(map, pixels, from, to, width);
            var frame = new ClaimTargetMap.Frame { Width = map.Width, Height = map.Height, Pixels = pixels };
            if (look.Town != null) PlantTowns(frame, map, look, width);
            ShellMap.PlantFlags(frame, map, look.Flags, look.MoreFlags);
            var shown = new List<(float x, float y, Mark mark)>();
            foreach (Mark mark in look.Marks)
            {
                float px = (mark.Tile.x - map.X0) / map.Step, py = (mark.Tile.y - map.Y0) / map.Step;
                if (px < 0f || py < 0f || px >= map.Width || py >= map.Height) continue;
                shown.Add((px, py, mark));
                frame.AddMark(px, py, mark.Picture, mark.Size * Pane.K);
                if (!string.IsNullOrEmpty(mark.Label))
                    frame.AddLabel(px, LabelSpot(mark, px, py, width / map.Width).center.y * map.Width / width, mark.Label, ShellColors.Cream, LabelFont * Pane.K);
            }
            // 标记占多大一圈：按图上的格换算，点在这一圈里就算点中
            float reach = Mathf.Max(3f, 16f * map.Width / width);
            Mark At(int px, int py)
            {
                Mark best = null;
                float near = reach * reach;
                foreach ((float mx, float my, Mark mark) in shown)
                {
                    float far = (mx - px) * (mx - px) + (my - py) * (my - py);
                    if (far >= near) continue;
                    near = far;
                    best = mark;
                }
                return best;
            }
            frame.OnClick = (px, py) =>
            {
                if (px < 0) return;
                if (At(px, py) is Mark { Action: not null } mark)
                {
                    mark.Action();
                    return;
                }
                int at = py * map.Width + px, owner = map.Owner[at];
                if (owner == -2 && ZoneAt(map, px, py) is { } sea) look.PickSea?.Invoke(sea);
                if (owner < 0) return;
                if (look.PickCity != null && map.City[at] >= 0) look.PickCity(map.Cities[map.City[at]]);
                else look.Pick?.Invoke(map.Kingdoms[owner]);
            };
            frame.OnHover = (px, py) =>
            {
                if (px < 0)
                {
                    say(null);
                    return;
                }
                if (At(px, py) is Mark { Text: not null } mark)
                {
                    say(mark.Text);
                    return;
                }
                int at = py * map.Width + px, owner = map.Owner[at];
                if (owner == -2 && look.TellSea != null)
                {
                    say(look.TellSea(ZoneAt(map, px, py)));
                    return;
                }
                say(owner < 0 ? null : look.Tell?.Invoke(map.Kingdoms[owner], map.City[at] >= 0 ? map.Cities[map.City[at]] : null));
            };
            return frame;
        }, look.Near, look.Span);
    }

    private static TileZone ZoneAt(RealmMiniMap.MapData map, int px, int py) =>
        World.world.GetTile(map.X0 + px * map.Step + map.Step / 2, map.Y0 + py * map.Step + map.Step / 2)?.zone;

    private static void DrawCityLines(RealmMiniMap.MapData map, Color32[] pixels, Color32?[] tone)
    {
        for (int y = 0; y < map.Height; y++)
        for (int x = 0; x < map.Width; x++)
        {
            int at = y * map.Width + x, city = map.City[at];
            if (city < 0 || map.Owner[at] < 0 || tone[map.Owner[at]] == null) continue;
            if (x + 1 < map.Width && map.City[at + 1] >= 0 && map.City[at + 1] != city || y + 1 < map.Height && map.City[at + map.Width] >= 0 && map.City[at + map.Width] != city)
                pixels[at] = ShellColors.Shade(pixels[at], 0.72f);
        }
    }

    // 城：一枚小城图标，名字写在底下，底下被占了写上头；先摆要紧的、地大的，军团与交战处的图标先占住位置
    private static void PlantTowns(ClaimTargetMap.Frame frame, RealmMiniMap.MapData map, Look look, float width)
    {
        // 图标按旗的宽高比摆(见 ClaimTargetMap.PutMark)：宽 28 的方图标实高 20
        const float icon = 28f, tall = 20f, size = 13f;
        float unit = width / map.Width;
        var area = new int[map.Cities.Count];
        foreach (int city in map.City)
            if (city >= 0) area[city]++;
        var taken = new List<Rect>();
        foreach (Mark mark in look.Marks)
        {
            float mx = (mark.Tile.x - map.X0) / map.Step, my = (mark.Tile.y - map.Y0) / map.Step;
            taken.Add(Around(mx * unit, my * unit, mark.Size, mark.Size * 0.72f));
            if (!string.IsNullOrEmpty(mark.Label)) taken.Add(LabelSpot(mark, mx, my, unit));
        }
        var towns = new List<Rect>();
        Sprite plain = ShellArt.Icon("city");
        foreach (int i in Enumerable.Range(0, map.Cities.Count).OrderByDescending(i => look.KeyTown?.Invoke(map.Cities[i]) == true).ThenByDescending(i => area[i]))
        {
            City city = map.Cities[i];
            if (look.Town(city) is not { } color || !TryTile(city, out Vector2 tile)) continue;
            float px = (tile.x - map.X0) / map.Step, py = (tile.y - map.Y0) / map.Step;
            if (px < 0f || py < 0f || px >= map.Width || py >= map.Height) continue;
            float x = px * unit, y = py * unit;
            Rect spot = Around(x, y, tall, tall);
            bool key = look.KeyTown?.Invoke(city) == true;
            if (!key && towns.Any(other => other.Overlaps(spot))) continue;
            frame.AddMark(px, py, look.TownIcon?.Invoke(city) ?? plain, icon * Pane.K);
            towns.Add(spot);
            string name = city.GetCityName();
            Vector2 plate = ClaimTargetMap.LabelSize(name, size * Pane.K) / Pane.K;
            foreach (float side in new[] { -1f, 1f })
            {
                float middle = y + side * (tall / 2f + plate.y / 2f + 1f);
                Rect label = Around(x, middle, plate.x, plate.y);
                if (taken.Any(other => other.Overlaps(label)) && !(key && side > 0f)) continue;
                frame.AddLabel(px, middle / unit, name, color, size * Pane.K);
                taken.Add(label);
                break;
            }
        }
    }

    private const float LabelFont = 13f;

    // 标记底下那行字占的框(屏上尺寸，y 朝上)
    private static Rect LabelSpot(Mark mark, float px, float py, float unit)
    {
        Vector2 plate = ClaimTargetMap.LabelSize(mark.Label, LabelFont * Pane.K) / Pane.K;
        return Around(px * unit, py * unit - mark.Size * 0.36f - plate.y / 2f - 1f, plate.x, plate.y);
    }

    private static void DrawLink(RealmMiniMap.MapData map, Color32[] pixels, Vector2 from, Vector2 to, float width)
    {
        Vector2 a = new((from.x - map.X0) / map.Step, (from.y - map.Y0) / map.Step), b = new((to.x - map.X0) / map.Step, (to.y - map.Y0) / map.Step);
        int steps = Mathf.CeilToInt((b - a).magnitude * 2f);
        // 虚实各约 6 个屏上单位，拉近拉远一样密；线宽两个单位
        float dash = Mathf.Max(2f, 12f * map.Width / width);
        int thick = Mathf.Max(1, Mathf.RoundToInt(2f * map.Width / width));
        for (int i = 0; i < steps; i++)
        {
            if (i / dash % 2f >= 1f) continue;
            Vector2 at = Vector2.Lerp(a, b, i / (float)steps);
            for (int dy = 0; dy < thick; dy++)
            for (int dx = 0; dx < thick; dx++)
            {
                int x = Mathf.RoundToInt(at.x) + dx, y = Mathf.RoundToInt(at.y) + dy;
                if (x >= 0 && y >= 0 && x < map.Width && y < map.Height) pixels[y * map.Width + x] = ShellColors.Gold;
            }
        }
    }

    private static Rect Around(float x, float y, float width, float height) => new(x - width / 2f, y - height / 2f, width, height);

    // 两边对照一行(高 30)：数、条、图标、条、数；两条都从中间往外长
    public static void Versus(Pane pane, float x, float y, float width, string icon, string left, float leftShare, string right, float rightShare,
        Color32 leftColor, Color32 rightColor, string title = null, string body = null, float textWidth = 62f, UnityAction action = null)
    {
        float bar = (width - 2f * textWidth - 28f - 4f * 7f) / 2f;
        pane.Text(left, x, y, textWidth, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        float at = x + textWidth + 7f;
        pane.Fill(at, y + 8f, bar, 12f, ShellColors.Trough);
        float part = Mathf.Clamp01(leftShare) * bar;
        pane.Fill(at + bar - part, y + 8f, part, 12f, leftColor);
        at += bar + 7f;
        pane.Icon(icon, at, y);
        at += 35f;
        pane.Bar(at, y + 8f, bar, 12f, (rightShare, rightColor));
        pane.Text(right, at + bar + 7f, y, textWidth, 28f, ShellColors.Text, 15f);
        if (title != null || action != null) pane.Hit(x, y, width, 28f, action, title, body);
    }

    // 两个数折成各自条长：大的那边占满九成
    public static (float left, float right) Shares(float left, float right)
    {
        float top = Mathf.Max(1f, Mathf.Max(left, right));
        return (Mathf.Max(0f, left) / top * 0.94f, Mathf.Max(0f, right) / top * 0.94f);
    }
}
