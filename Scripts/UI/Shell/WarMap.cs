using System;
using System.Collections.Generic;
using System.Linq;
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
        public Action Action;
        public float Size = 26f;
    }

    public sealed class Look
    {
        public IEnumerable<Kingdom> Focus = Enumerable.Empty<Kingdom>();
        public string Legend = "";
        // 空 = 不相干
        public Func<Kingdom, Color32?> Tone;
        public Func<Kingdom, Kingdom> Group;
        public Func<Kingdom, bool> Ring;
        public ICollection<Kingdom> Flags = new List<Kingdom>();
        public int MoreFlags;
        public Func<City, Color32?> Stripe;
        public List<Mark> Marks = new();
        public Func<Kingdom, City, string> Tell;
        public Action<Kingdom> Pick;
        public Action<City> PickCity;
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
            RealmMiniMap.Outline(map, pixels, cell, part => part >= 0 && part < kingdoms && ring[part], ShellColors.Gold);

            var frame = new ClaimTargetMap.Frame { Width = map.Width, Height = map.Height, Pixels = pixels };
            ShellMap.PlantFlags(frame, map, look.Flags, look.MoreFlags);
            var shown = new List<(float x, float y, Mark mark)>();
            foreach (Mark mark in look.Marks)
            {
                float px = (mark.Tile.x - map.X0) / map.Step, py = (mark.Tile.y - map.Y0) / map.Step;
                if (px < 0f || py < 0f || px >= map.Width || py >= map.Height) continue;
                shown.Add((px, py, mark));
                frame.AddMark(px, py, mark.Picture, mark.Size * Pane.K);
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
                say(owner < 0 ? null : look.Tell?.Invoke(map.Kingdoms[owner], map.City[at] >= 0 ? map.Cities[map.City[at]] : null));
            };
            return frame;
        });
    }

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
