using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 封爵面板(参考稿 enfeoff，用户 2026-12-25 认可)：上头封号(能自己写)与下诏的印；封号、封地两格，点亮哪一格就在底下的法理图上给哪一格选；
// 爵级用 ▼▲ 升降，公、王认整块法理，伯、侯认城；封地不给就是虚封。封号那格的 ＋ 换成自创的名号(见 PeerageShelf，各存档通用)
public partial class SpecificClanWindow
{
    private static readonly Color32 NameTone = new(123, 90, 148, 255), LandTone = new(168, 130, 47, 255), NameText = new(227, 200, 245, 255);

    private PeeragesLevel _rank;
    // 封号、封地各选的哪一块(DirectPeerage.Choice.Key)；_rankPlace 自己写的、自创的封号名字(不带爵称)
    private string _rankName, _rankLand, _rankPlace;
    private bool _pickingLand, _pickingOwn;

    private void ResetEnnoble()
    {
        PeeragesLevel now = HeldPeerages.LevelOf(_identity);
        _rank = now >= PeeragesLevel.peerages_2 ? PeeragesLevel.peerages_2 : now < PeeragesLevel.peerages_5 ? PeeragesLevel.peerages_4 : now;
        _rankName = _rankLand = _rankPlace = null;
        _pickingLand = _pickingOwn = false;
        ClaimTargetMap.ForgetView(EnnobleView(true));
        ClaimTargetMap.ForgetView(EnnobleView(false));
    }

    private string EnnobleView(bool titles) => "ennoble:" + _identity.id + (titles ? ":t" : ":c");

    // 升降一等。公王与伯侯之间换了选法，原先挑的作废；自己写的名号留着
    private void ShiftRank(PeeragesLevel level)
    {
        if (DirectPeerage.ByTitle(level) != DirectPeerage.ByTitle(_rank)) _rankName = _rankLand = null;
        _rank = level;
        Refresh();
    }

    private void DrawEnnoble(Pane page, float x, float y, float width, float height, PersonView view)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("edict_ennoble"), "crown", null, true);
        List<DirectPeerage.Choice> choices = DirectPeerage.Choices(view, _rank);
        long home = view.City?.id ?? -1L;
        DirectPeerage.Choice name = choices.Find(choice => choice.Key == _rankName) ??
                                    choices.Find(choice => choice.Taken == null && (choice.City?.id == home || choice.Title != null && choice.Title == view.City?.GetTitle())) ??
                                    choices.Find(choice => choice.Taken == null);
        DirectPeerage.Choice land = choices.Find(choice => choice.Key == _rankLand && choice.Landed);
        bool own = _rankPlace != null;
        string place = _rankPlace ?? name?.Place ?? view.City?.GetCityName() ?? view.Name;
        string title = DirectPeerage.Name(view, _rank, place);

        card.Icon("crown", 0f, 0f, 44f);
        // 点笔只改名字，爵称不进输入框
        float wide = card.W - 54f - 84f, shown = Mathf.Min(Pane.TextWidth(title, 22f), wide - 28f);
        PixelLabel label = card.Text(title, 54f, 6f, wide - 28f, 30f, ShellColors.Gold, 22f);
        card.Icon("brush", 54f + shown + 4f, 10f, 22f);
        card.Hit(54f, 6f, shown + 30f, 30f, card.NameEditor(label, place, typed =>
        {
            TakeName(view, typed);
            Refresh();
        }, 50f, 6f, wide, 30f), title, LM.Get("company_rename"));
        card.IconButton("imperial_seal", card.W - 74f, 4f, 74f, 36f, () =>
        {
            string granted = DirectPeerage.Grant(view, _rank, place, "", own ? null : name?.Title, land);
            if (granted == null)
            {
                Told("mil_failed");
                return;
            }
            WorldTip.showNow(string.Format(LM.Get("peerage_direct_done"), view.Name, granted), false, "top", 3f);
            _edict = Edict.None;
            Refresh();
        }, title, LM.Get(land == null ? "peerage_direct_title_tip" : land.Realm ? "peerage_direct_realm_tip" : "peerage_direct_city_tip"), red: true);
        card.Fill(0f, 48f, card.W, 2f, ShellColors.Rule);

        float half = (card.W - 7f) / 2f;
        Slot(card, 0f, half, "title", "peerage_slot_name", own ? place : name?.Place, NameTone, !_pickingLand, () =>
        {
            _pickingLand = false;
            Refresh();
        });
        card.Square(half - 36f, 70f, _pickingOwn ? "‹" : "+", () =>
        {
            _pickingOwn = !_pickingOwn;
            _pickingLand = false;
            Refresh();
        }, LM.Get(_pickingOwn ? "peerage_own_back" : "peerage_own"));
        Slot(card, half + 7f, half, "city", "peerage_slot_land", land?.Place, LandTone, _pickingLand, () =>
        {
            _pickingLand = true;
            _pickingOwn = false;
            Refresh();
        });
        if (land != null)
        {
            if (land.Title != null)
            {
                card.Icon("city", card.W - 96f, 69f, 28f);
                card.Text(land.Cities.ToString(), card.W - 66f, 56f, 28f, 54f, ShellColors.Text, 15f);
            }
            card.Square(card.W - 36f, 70f, "×", () =>
            {
                _rankLand = null;
                Refresh();
            }, LM.Get("peerage_land_clear"));
        }

        DrawRanks(card, 118f, view);
        const float top = 154f;
        if (_pickingOwn) DrawOwnNames(card, top, view);
        else DrawEnnobleMap(card, top, choices, own ? null : name, land);
    }

    private static void Slot(Pane card, float x, float width, string icon, string key, string value, Color32 tone, bool on, UnityEngine.Events.UnityAction pick)
    {
        Pane cell = card.Cell(x, 56f, width, 54f, on);
        cell.Fill(8f, 7f, 8f, 40f, string.IsNullOrEmpty(value) ? ShellColors.Rule : tone);
        cell.Icon(icon, 26f, 13f);
        cell.Text(LM.Get(key), 62f, 5f, width - 110f, 20f, ShellColors.Muted, 14f);
        cell.Text(string.IsNullOrEmpty(value) ? LM.Get("peerage_land_none") : value, 62f, 25f, width - 62f - 100f, 24f, string.IsNullOrEmpty(value) ? ShellColors.Muted : ShellColors.Text);
        cell.Hit(0f, 0f, width, 54f, pick, LM.Get(key), LM.Get(key + "_tip"));
    }

    // ▼ 伯 侯 公 王 ▲
    private void DrawRanks(Pane card, float y, PersonView view)
    {
        PeeragesLevel[] ranks = PeerageShelf.Ranks;
        int now = global::System.Array.IndexOf(ranks, _rank);
        const float wide = 34f, step = 42f;
        void Arrow(float x, string mark, int to, string key)
        {
            bool can = to >= 0 && to < ranks.Length;
            Pane arrow = card.Sub(x, y, wide, 30f, "Rank").Style(can ? ShellStyle.ChipOn : ShellStyle.Chip);
            arrow.Text(mark, 0f, 0f, wide, 30f, can ? ShellColors.TabOn : ShellColors.Locked, 16f, TextAnchor.MiddleCenter);
            arrow.Hit(0f, 0f, wide, 30f, can ? () => ShiftRank(ranks[to]) : null, LM.Get(key));
        }
        Arrow(0f, "▼", now - 1, "peerage_rank_down");
        for (int i = 0; i < ranks.Length; i++)
        {
            PeeragesLevel level = ranks[i];
            Pane chip = card.Sub((i + 1) * step, y, wide, 30f, "Rank").Style(i == now ? ShellStyle.ChipOn : ShellStyle.Chip);
            chip.Text(LM.Get("peerage_rank_mark_" + level), 0f, 0f, wide, 30f, i == now ? ShellColors.TabOn : ShellColors.Tab, 15f, TextAnchor.MiddleCenter);
            chip.Hit(0f, 0f, wide, 30f, i == now ? null : () => ShiftRank(level), DirectPeerage.Suffix(view, level).Trim());
        }
        Arrow((ranks.Length + 1) * step, "▲", now + 1, "peerage_rank_up");
    }

    // 自己写的只是封号的名字，爵级由 ▼▲ 定；顺手带了爵称的("冠军侯")去掉
    private void TakeName(PersonView view, string typed) => DirectPeerage.Parse(view, typed, out _rankPlace, out _);

    // 自创的封号：只写名字，写一个存一个，各存档通用；点了就用，爵级由 ▼▲ 定
    private void DrawOwnNames(Pane card, float top, PersonView view)
    {
        card.Input(0f, top, card.W, 32f, "", LM.Get("peerage_own_hint"), typed =>
        {
            typed = typed?.Trim() ?? "";
            if (typed.Length == 0) return;
            if (typed.Length > PeerageShelf.NameLimit) typed = typed.Substring(0, PeerageShelf.NameLimit);
            TakeName(view, typed);
            if (PeerageShelf.Keep(_rankPlace) is { } failed) Told(failed);
            // 输入框在自己的回调里不能当场拆
            PeopleKit.Later(this, Refresh);
        }, PeerageShelf.NameLimit);
        IReadOnlyList<PeerageShelf.Entry> all = PeerageShelf.All;
        float below = top + 40f, room = card.H - below;
        if (all.Count == 0)
        {
            card.Sub(0f, below, card.W, room).Empty("crown", LM.Get("peerage_own_none"));
            return;
        }
        const float row = 44f, gap = 6f;
        Pane list = card.Scroll(0f, below, card.W + 6f, room, Mathf.Ceil(all.Count / 2f) * row, "profile_own_peerages");
        float half = (list.W - gap) / 2f;
        for (int i = 0; i < all.Count; i++)
        {
            PeerageShelf.Entry entry = all[i];
            bool on = _rankPlace == entry.name;
            Pane cell = list.Cell(i % 2 * (half + gap), i / 2 * row, half, row - gap, on);
            cell.Text(entry.name, 12f, 0f, half - 52f, row - gap, on ? ShellColors.Gold : ShellColors.Text);
            cell.Hit(0f, 0f, half - 38f, row - gap, () =>
            {
                _rankPlace = entry.name;
                Refresh();
            }, DirectPeerage.Name(view, _rank, entry.name), LM.Get("peerage_own_pick"));
            cell.Square(half - 32f, 6f, "×", () =>
            {
                if (!PeerageShelf.Drop(entry)) Told("peerage_shelf_failed");
                Refresh();
            }, LM.Get("peerage_own_drop"));
        }
    }

    // 法理图：紫 = 封号认的，金 = 封地；公、王按整块法理分界写名，伯、侯按城
    private void DrawEnnobleMap(Pane card, float top, List<DirectPeerage.Choice> choices, DirectPeerage.Choice name, DirectPeerage.Choice land)
    {
        bool titles = choices.Any(choice => choice.Title != null);
        var byTitle = choices.Where(choice => choice.Title != null).ToDictionary(choice => choice.Title.id);
        var byCity = titles ? null : choices.ToDictionary(choice => choice.City.id);
        DirectPeerage.Choice Of(City city) => city?.data == null || city.isRekt() ? null
            : titles ? city.GetTitle() is { } held && byTitle.TryGetValue(held.id, out DirectPeerage.Choice whole) ? whole : null
            : byCity.TryGetValue(city.id, out DirectPeerage.Choice one) ? one : null;
        IEnumerable<TileZone> Zones(DirectPeerage.Choice choice) => choice == null ? Enumerable.Empty<TileZone>()
            : choice.Title != null ? choice.Title.getCities().Where(city => city?.data != null && !city.isRekt()).SelectMany(city => city.zones) : choice.City.zones;
        var zones = Zones(name).Concat(Zones(land)).ToList();
        // 只看一座城时连它的邻城一起看
        if (!titles) zones.AddRange(new[] { name, land }.Where(choice => choice != null).SelectMany(choice => choice.City.neighbours_cities).Where(city => city?.data != null && !city.isRekt()).SelectMany(city => city.zones));
        if (zones.Count == 0) zones = choices.SelectMany(Zones).ToList();
        LandMap.Place(card, 0f, top, card.W, card.H - top, EnnobleView(titles), zones, "", (map, _) =>
        {
            int count = map.Cities.Count;
            var parts = new DirectPeerage.Choice[count];
            var tones = new Color32[count];
            var group = new int[count];
            var groups = new List<DirectPeerage.Choice>();
            for (int i = 0; i < count; i++)
            {
                DirectPeerage.Choice choice = parts[i] = Of(map.Cities[i]);
                int at = choice == null ? -1 : groups.IndexOf(choice);
                if (at < 0)
                {
                    at = groups.Count;
                    groups.Add(choice);
                }
                group[i] = at;
                Color32 plain = ShellMap.Tone(map.Cities[i].kingdom, false);
                // 相邻两块同一国的颜色一样，按编号稍错开
                tones[i] = choice == null ? RealmMiniMap.Mix(plain, RealmMiniMap.Wild, 0.7f)
                    : choice == land ? LandTone : choice == name ? NameTone
                    : RealmMiniMap.Mix(plain, RealmMiniMap.Grey, 0.35f + 0.1f * ((choice.Title?.id ?? choice.City.id) % 3));
            }
            var pixels = new Color32[map.Owner.Length];
            var cell = new int[map.Owner.Length];
            var sumX = new float[groups.Count];
            var sumY = new float[groups.Count];
            var size = new int[groups.Count];
            for (int at = 0; at < pixels.Length; at++)
            {
                int city = map.City[at];
                if (map.Owner[at] < 0 || city < 0)
                {
                    pixels[at] = map.Owner[at] == -2 ? RealmMiniMap.Water : RealmMiniMap.Wild;
                    cell[at] = map.Owner[at] == -2 ? -2 : -1;
                    continue;
                }
                int part = cell[at] = group[city];
                bool both = parts[city] != null && parts[city] == name && parts[city] == land;
                // 封号、封地是同一块：两色相间
                pixels[at] = both && (at % map.Width + at / map.Width) % 8 < 4 ? NameTone : tones[city];
                sumX[part] += at % map.Width;
                sumY[part] += at / map.Width;
                size[part]++;
            }
            RealmMiniMap.Outline(map, pixels, cell, part => groups[part] != null && (groups[part] == name || groups[part] == land), ShellColors.Gold);
            DirectPeerage.Choice At(int px, int py)
            {
                int city = px < 0 ? -1 : map.City[py * map.Width + px];
                return city < 0 ? null : parts[city];
            }
            var frame = new ClaimTargetMap.Frame
            {
                Width = map.Width, Height = map.Height, Pixels = pixels,
                OnClick = (px, py) =>
                {
                    if (At(px, py) is not { } choice) return;
                    if (_pickingLand)
                    {
                        if (!choice.Landed)
                        {
                            Told("peerage_direct_no_land");
                            return;
                        }
                        _rankLand = choice.Key;
                    }
                    else
                    {
                        if (choice.Taken != null)
                        {
                            WorldTip.showNow(string.Format(LM.Get("peerage_direct_taken"), choice.Place, choice.Taken.name), false, "top", 3f);
                            return;
                        }
                        _rankName = choice.Key;
                        _rankPlace = null;
                    }
                    Refresh();
                }
            };
            // 太小的不写名，免得糊成一片
            int least = map.Width * map.Height / (titles ? 260 : 170);
            for (int part = 0; part < groups.Count; part++)
            {
                if (groups[part] is not { } choice) continue;
                bool picked = choice == name || choice == land;
                if (size[part] == 0 || size[part] < least && !picked) continue;
                Color32 tone = choice == land ? ShellColors.Cream : choice == name ? NameText : choice.Taken != null && !_pickingLand || !choice.Landed && _pickingLand ? ShellColors.Locked : ShellColors.Muted;
                frame.AddLabel(sumX[part] / size[part], sumY[part] / size[part], choice.Place, tone, (picked ? 22f : titles ? 17f : 14f) * Pane.K);
            }
            return frame;
        }, bare: true);
    }
}
