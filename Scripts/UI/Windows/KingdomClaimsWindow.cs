using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using UnityEngine;
using UnityEngine.Events;
using static EmpireCraft.Scripts.UI.Components.RealmMiniMap;

namespace EmpireCraft.Scripts.UI.Windows;

// 一国的法理与宣称(「卷册」宽窗口，从国情窗口左栏"去处"打开；用户 2026-12-12 "把君主的宣称法理和实际法理都在 ui 上体现出来"
// "玩家可以自由添加和修改"，问答选"国家窗口加一页")：
//   · 左栏：国名、国旗 → 君主、实际法理几块、宣称几块 → 分页(法理 / 添加宣称) → 去处(国情)；
//   · 右栏「法理」：实际法理 | 宣称法理 两栏。宣称每条写来由(血亲、旧领地、握都城或占过半、手添)、眼下在谁手里、几座城；
//     点一条选中，底下按钮：否掉(算得出的宣称不作数)、撤回(回到照规矩算)；
//   · 右栏「添加宣称」：简化地图上点选(用户 2026-12-12 "改成地图点选")——点别人手里的一块法理即添上宣称，再点一次撤掉，
//     可连着点几块；图同选目标窗口那张(RealmMiniMap / ClaimTargetMap，滚轮缩放、按住拖动)。图下留着可搜名字的列表。
// 账本见 TitleClaims；开战挑目标、战争目标、战后要价都认账本。
public class KingdomClaimsWindow : WideScrollWindow<KingdomClaimsWindow>
{
    private const float HalfWidth = UIHelper.PageColumnWidth;
    private const int PageSize = 8;
    private const float MapWidth = PageWidth - 16f, MapHeight = 190f;
    private static long _pending = -1L;
    private Kingdom _kingdom;
    private bool _adding;
    private long _selected = -1L;
    private string _search = "";
    private int _pageIndex;
    private List<TitleClaims.Holding> _held = new();
    private List<TitleClaims.Entry> _claims = new();
    private SimpleText _hoverText;

    public static void Open(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return;
        _pending = kingdom.id;
        ScrollWindow.showWindow(nameof(KingdomClaimsWindow));
    }

    protected override void OnOpen()
    {
        RealmMiniMap.Invalidate();
        _kingdom = World.world.kingdoms.get(_pending) ?? SelectedMetas.selected_kingdom;
    }

    protected override void Prepare()
    {
        _held = Alive(_kingdom) ? TitleClaims.Held(_kingdom) : new List<TitleClaims.Holding>();
        _claims = Alive(_kingdom) ? TitleClaims.Of(_kingdom) : new List<TitleClaims.Entry>();
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static string NameOf(KingdomTitle title) => title?.data?.name ?? "";

    private void ShowPage(bool adding)
    {
        if (_adding == adding) return;
        _adding = adding;
        _pageIndex = 0;
        Refresh(resetScroll: true);
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail(AutoVertLayoutGroup rail)
    {
        if (!Alive(_kingdom)) return;
        Kingdom kingdom = _kingdom;
        var identity = rail.BeginRailCard("FactionFrame_dominate");
        identity.AddRailText(kingdom.GetKingdomFullName().ColorString(kingdom.getColor().color_text), 10, 26f, wrap: true);
        identity.AddRailText(LM.Get(kingdom.GetKingdomTypeDisplayKey()).ColorString(WideKit.Cyan), 7, 10f);
        identity.AddFlagPair(UIHelper.RailWidth, KingdomFlagSystem.FlagPicture(kingdom), KingdomFlagSystem.BadgePicture(kingdom),
            LM.Get("nation_wiki_flag"), LM.Get("nation_wiki_badge"), 38f, 34f, 10f, 8f);

        var stats = rail.BeginRailCard();
        float width = UIHelper.RailWidth - 8f;
        int row = 0;
        if (kingdom.RulerPerson() is { Exists: true } ruler)
            stats.AddRailRow(width, LM.Get("village_statistics_king"), ruler.Name, WideKit.Gold, row++);
        stats.AddRailRow(width, LM.Get("kcl_held"), string.Format(LM.Get("kcl_blocks"), _held.Count), WideKit.Green, row++);
        int live = _claims.Count(entry => !entry.denied);
        stats.AddRailRow(width, LM.Get("kcl_claims"), string.Format(LM.Get("kcl_blocks"), live),
            live > 0 ? WideKit.Orange : WideKit.Muted, row);

        var pages = rail.BeginRailMenu(LM.Get("law_pages"));
        pages.AddRailOption(SpriteTextureLoader.getSprite("ui/icons/iconKingdom"), LM.Get("kcl_page"), null, !_adding,
            () => ShowPage(false), 0);
        pages.AddRailOption(SpriteTextureLoader.getSprite("ui/icons/iconWar"), LM.Get("kcl_add"), null, _adding,
            () => ShowPage(true), 1);

        var links = rail.BeginRailMenu(LM.Get("kov_links"));
        links.AddRailLink(SpriteTextureLoader.getSprite("ui/icons/iconKingdom"), LM.Get("KingdomOverviewWindow Title"),
            () => KingdomOverviewWindow.Open(kingdom));
        links.AddRailLink(SpriteTextureLoader.getSprite("ui/icons/godpowers/diplomacy"), LM.Get("diplomacy_window"),
            () => DiplomacyWindow.Open(kingdom));
    }

    // ───────── 右栏 ─────────
    protected override void DrawPage(AutoVertLayoutGroup page)
    {
        if (!Alive(_kingdom))
        {
            page.AddEmptyCard(PageWidth, "kov_gone");
            return;
        }
        if (_adding) DrawAdd(page, _kingdom);
        else DrawClaims(page, _kingdom);
    }

    private void DrawClaims(AutoVertLayoutGroup page, Kingdom kingdom)
    {
        string rule = LM.Get(WesternRealm.Applies(kingdom) ? "kcl_rule_blood" : HuaxiaClaims.Applies(kingdom) ? "kcl_rule_huaxia" : "kcl_rule_dejure");
        // 西方之国：这位君主已取过一块王国法理的，写明是哪一块(见 WesternRealm.MayTake)
        long taken = WesternRealm.Applies(kingdom) ? WesternRealm.TakenTitle(kingdom) : -1L;
        if (taken >= 0) rule += " · " + string.Format(LM.Get("kcl_taken"), NameOf(ModClass.KINGDOM_TITLE_MANAGER?.get(taken)));
        else if (WesternRealm.Applies(kingdom)) rule += " · " + LM.Get("kcl_take_free");
        page.AddPageHeader(PageWidth, "kcl_page", rule);
        var columns = page.BeginColumns(PageWidth);

        var held = columns.BeginColumnCard(HalfWidth, "kcl_held", WideKit.Green, string.Format(LM.Get("kcl_blocks"), _held.Count),
            "ui/icons/iconKingdom");
        if (_held.Count == 0) held.AddListRow(HalfWidth, 0, null, LM.Get("label_none"), "", titleWidth: 160f);
        for (int i = 0; i < _held.Count; i++)
        {
            TitleClaims.Holding item = _held[i];
            string detail = string.Format(LM.Get("kcl_held_detail"), item.ours, item.total);
            if (item.capital) detail += " · " + LM.Get("kcl_capital");
            held.AddListRow(HalfWidth, i, null, NameOf(item.title), detail, null,
                item.ours >= item.total ? WideKit.Green : WideKit.Soft, 90f);
        }

        var claims = columns.BeginColumnCard(HalfWidth, "kcl_claims", WideKit.Orange,
            string.Format(LM.Get("kcl_blocks"), _claims.Count(entry => !entry.denied)), "ui/icons/iconWar");
        if (_claims.Count == 0) claims.AddListRow(HalfWidth, 0, null, LM.Get("kcl_none"), "", titleWidth: 160f);
        TitleClaims.Entry chosen = null;
        for (int i = 0; i < _claims.Count; i++)
        {
            TitleClaims.Entry entry = _claims[i];
            long id = entry.title.id;
            bool selected = id == _selected;
            if (selected) chosen = entry;
            string source = entry.denied ? LM.Get("kcl_denied") : SourceText(entry);
            string holder = entry.holder != null ? string.Format(LM.Get("kcl_held_by"), entry.holder.GetKingdomName()) : "";
            string detail = $"{source} · {holder}{string.Format(LM.Get("kcl_city_count"), entry.cities)}";
            claims.AddListRow(HalfWidth, i, null, (selected ? "▶ " : "") + NameOf(entry.title), detail, () =>
            {
                _selected = selected ? -1L : id;
                Refresh();
            }, entry.denied ? WideKit.Muted : selected ? WideKit.Gold : WideKit.Orange, 90f);
        }
        if (chosen != null)
        {
            KingdomTitle title = chosen.title;
            bool ledger = chosen.source == "god" || chosen.denied;
            claims.AddActionRow(HalfWidth - 12f,
                (LM.Get("kcl_deny"), WideKit.Red, !chosen.denied, () =>
                {
                    TitleClaims.Deny(title, kingdom);
                    Refresh();
                }),
                (LM.Get("kcl_clear"), WideKit.Cyan, ledger, () =>
                {
                    TitleClaims.Clear(title, kingdom);
                    Refresh();
                }));
        }
        claims.AddActionRow(HalfWidth - 12f, (LM.Get("kcl_add_button"), WideKit.Gold, true, () => ShowPage(true)));
        page.AddParagraph(PageWidth, LM.Get("kcl_hint").ColorString(WideKit.Muted), 6);
    }

    private static string SourceText(TitleClaims.Entry entry) => entry.years >= 0f && LM.Has("kcl_source_" + entry.source + "_years")
        ? string.Format(LM.Get("kcl_source_" + entry.source + "_years"), Mathf.CeilToInt(entry.years))
        : LM.Get("kcl_source_" + entry.source);

    private void DrawAdd(AutoVertLayoutGroup page, Kingdom kingdom)
    {
        page.AddPageHeader(PageWidth, "kcl_add", LM.Get("kcl_add_hint"));
        Kingdom realm = FrontSystem.Realm(kingdom);
        var taken = new HashSet<long>(_claims.Where(entry => !entry.denied).Select(entry => entry.title.id));
        Vector2 home = kingdom.capital != null ? (Vector2)kingdom.capital.city_center : Vector2.zero;
        var options = new List<(KingdomTitle title, int foreign, Kingdom holder, float distance)>();
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
        {
            if (title == null || title.isRekt() || taken.Contains(title.id)) continue;
            string name = NameOf(title);
            if (_search.Length > 0 && !name.Contains(_search)) continue;
            int foreign = 0;
            float distance = float.MaxValue;
            var owners = new Dictionary<Kingdom, int>();
            foreach (City city in title.getCities())
            {
                if (city?.data == null || city.isRekt() || city.kingdom == null || FrontSystem.Realm(city.kingdom) == realm) continue;
                foreign++;
                owners[city.kingdom] = owners.TryGetValue(city.kingdom, out int count) ? count + 1 : 1;
                distance = Mathf.Min(distance, Vector2.Distance(home, city.city_center));
            }
            if (foreign == 0) continue;
            options.Add((title, foreign, owners.OrderByDescending(pair => pair.Value).First().Key, distance));
        }
        options = options.OrderBy(option => option.distance).ToList();
        DrawMap(page, kingdom, realm);

        var card = page.BeginCard(PageWidth, "kcl_add_list", WideKit.Gold, string.Format(LM.Get("kcl_blocks"), options.Count),
            "ui/icons/iconWar");
        card.AddSearchInput(PageWidth - 16f, _search, value =>
        {
            _search = (value ?? "").Trim();
            _pageIndex = 0;
            Refresh();
        });
        int pages = Mathf.Max(1, Mathf.CeilToInt(options.Count / (float)PageSize));
        _pageIndex = Mathf.Clamp(_pageIndex, 0, pages - 1);
        if (options.Count == 0) card.AddListRow(PageWidth, 0, null, LM.Get("kcl_none"), "", titleWidth: 220f);
        int index = 0;
        foreach (var option in options.Skip(_pageIndex * PageSize).Take(PageSize))
        {
            KingdomTitle title = option.title;
            string detail = string.Format(LM.Get("kcl_held_by"), option.holder.GetKingdomName()) +
                            string.Format(LM.Get("kcl_city_count"), option.foreign);
            card.AddListRow(PageWidth, index++, null, NameOf(title), detail, () =>
            {
                TitleClaims.Add(title, kingdom);
                _selected = title.id;
                Refresh();
            }, WideKit.Soft, 140f);
        }
        card.AddPager(PageWidth - 16f, _pageIndex, pages, LM.Get("diplomacy_page_format"), go =>
        {
            _pageIndex = go;
            Refresh();
        });
    }

    // ───────── 简化地图：点一块法理添上宣称 ─────────
    private void DrawMap(AutoVertLayoutGroup page, Kingdom kingdom, Kingdom realm)
    {
        var card = page.BeginCard(PageWidth, "kcl_map", WideKit.Gold, null, "ui/icons/iconKingdom");
        var claimed = new HashSet<long>(_claims.Where(entry => !entry.denied).Select(entry => entry.title.id));
        var ledger = new HashSet<long>(_claims.Where(entry => entry.source == "god").Select(entry => entry.title.id));
        RectInt home;
        try
        {
            var focus = new HashSet<Kingdom> { kingdom, realm };
            foreach (TitleClaims.Entry entry in _claims)
                if (!entry.denied && entry.holder != null) focus.Add(entry.holder);
            foreach (Kingdom other in World.world.kingdoms.list)
                if (Alive(other) && FrontSystem.Realm(other) == realm) focus.Add(other);
            home = Region(Snapshot(), focus, MapWidth / MapHeight);
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][宣称] 简化地图没画成: {exception.Message}");
            return;
        }
        ClaimTargetMap shown = null;
        card.AddChipRow(PageWidth - 16f,
            (LM.Get("mini_map_home"), false, (UnityAction)(() => shown?.Home())),
            (LM.Get("mini_map_whole"), false, (UnityAction)(() => shown?.Whole())));

        ClaimTargetMap.Frame Draw(RectInt tiles)
        {
            MapData map = Snapshot(tiles);
            int kingdoms = map.Kingdoms.Count, cities = map.Cities.Count;
            var own = new bool[kingdoms];
            var tint = new Color32[kingdoms];
            for (int i = 0; i < kingdoms; i++)
            {
                own[i] = FrontSystem.Realm(map.Kingdoms[i]) == realm;
                tint[i] = own[i] ? (i % 2 == 0 ? OwnGold : OwnGoldDark) : Mix(KingdomColor(map.Kingdoms[i]), Grey, 0.7f);
            }
            // 每座城归哪块法理(下标进 titles)；没有法理的 -1
            var titles = new List<KingdomTitle>();
            var titleAt = new Dictionary<long, int>();
            var cityTitle = new int[cities];
            for (int i = 0; i < cities; i++)
            {
                KingdomTitle title = map.Cities[i]?.GetTitle();
                if (title == null || title.isRekt())
                {
                    cityTitle[i] = -1;
                    continue;
                }
                if (!titleAt.TryGetValue(title.id, out int index))
                {
                    titleAt[title.id] = index = titles.Count;
                    titles.Add(title);
                }
                cityTitle[i] = index;
            }
            int width = map.Width, height = map.Height;
            var pixels = new Color32[width * height];
            var cell = new int[width * height];   // 画边线的分组：水 -2、无主 -1、有法理的城按法理与敌我分、其余按国
            var sumX = new float[titles.Count];
            var sumY = new float[titles.Count];
            var count = new int[titles.Count];
            for (int at = 0; at < pixels.Length; at++)
            {
                int owner = map.Owner[at];
                if (owner < 0)
                {
                    pixels[at] = owner == -2 ? Water : Wild;
                    cell[at] = owner;
                    continue;
                }
                int city = map.City[at];
                int title = city >= 0 ? cityTitle[city] : -1;
                Color32 color = tint[owner];
                if (!own[owner] && title >= 0 && claimed.Contains(titles[title].id))
                {
                    color = Mix(color, Cyan, 0.7f);
                    sumX[title] += at % width;
                    sumY[title] += at / width;
                    count[title]++;
                }
                pixels[at] = color;
                cell[at] = title >= 0 ? (kingdoms + title) * 2 + (own[owner] ? 1 : 0) : owner * 2;
            }
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int at = y * width + x, g = cell[at];
                for (int side = 0; side < 2; side++)
                {
                    int other = side == 0 ? (x + 1 < width ? at + 1 : -1) : (y + 1 < height ? at + width : -1);
                    if (other < 0 || cell[other] == g || g < 0 && cell[other] < 0) continue;
                    pixels[at] = Mix(pixels[at], Ink, 0.55f);
                }
            }

            (KingdomTitle title, City city, Kingdom holder, bool mine) At(int x, int y)
            {
                if (x < 0 || y < 0 || x >= width || y >= height) return default;
                int at = y * width + x, owner = map.Owner[at];
                if (owner < 0) return default;
                int city = map.City[at];
                return (city >= 0 && cityTitle[city] >= 0 ? titles[cityTitle[city]] : null, city >= 0 ? map.Cities[city] : null,
                    map.Kingdoms[owner], own[owner]);
            }

            var view = new ClaimTargetMap.Frame
            {
                Width = width, Height = height, Pixels = pixels,
                OnClick = (x, y) =>
                {
                    var hit = At(x, y);
                    if (hit.title == null || hit.mine) return;
                    // 手添的再点一次撤掉；照规矩算出来的宣称留着(要它不作数去「法理」页否掉)；其余添上
                    if (ledger.Contains(hit.title.id)) TitleClaims.Clear(hit.title, kingdom);
                    else if (!claimed.Contains(hit.title.id)) TitleClaims.Add(hit.title, kingdom);
                    else return;
                    _selected = hit.title.id;
                    Refresh();
                },
                OnHover = (x, y) =>
                {
                    if (_hoverText?.text == null) return;
                    var hit = At(x, y);
                    if (hit.holder == null)
                    {
                        _hoverText.text.text = LegendText();
                        return;
                    }
                    string name = hit.city != null ? $"{hit.city.GetCityName()}({hit.holder.GetKingdomName()})" : hit.holder.GetKingdomName();
                    if (hit.title != null) name = $"{NameOf(hit.title)} · {name}";
                    string state = hit.mine ? "kcl_map_own" : hit.title == null ? "kcl_map_no_title"
                        : ledger.Contains(hit.title.id) ? "kcl_map_remove" : claimed.Contains(hit.title.id) ? "kcl_map_claimed" : "kcl_map_open";
                    _hoverText.text.text = name.ColorString(WideKit.Gold) + "  " + LM.Get(state).ColorString(
                        state == "kcl_map_open" ? WideKit.Green : state == "kcl_map_remove" || state == "kcl_map_claimed" ? WideKit.Cyan : WideKit.Muted);
                }
            };
            for (int i = 0; i < titles.Count; i++)
                if (count[i] > 0) view.AddLabel(sumX[i] / count[i], sumY[i] / count[i], NameOf(titles[i]), Color.white, 6);
            return view;
        }

        shown = ClaimTargetMap.Create(card.transform, MapWidth, MapHeight, home, Draw, $"kcl:{kingdom.id}");
        _hoverText = card.AddParagraph(PageWidth, LegendText(), 6, WideKit.Soft);
    }

    private static string LegendText() => string.Join("  ",
        LM.Get("claim_target_legend_own").ColorString("#C9A44A"),
        LM.Get("kcl_map_legend_claimed").ColorString(WideKit.Cyan),
        LM.Get("kcl_map_legend_click").ColorString(WideKit.Muted),
        LM.Get("mini_map_zoom_hint").ColorString(WideKit.Muted));
}
