using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 书库(用户 2026-12-16 "我的书籍系统界面都没有优化过 入口也不明显"，参考稿 w05)：天下一处看全部的书。
//   · 左栏：六架(正史、传记、名著、政兵、文学、学术)带数目；页首换书架 / 书目、搜索、挑文化、只看新成的；
//   · 书架见 .Scene，书目一格一部；右边是点中的那部，「翻阅」摊开读正文，见 .Read；
//   · 从文化、城、人物窗口进来的只看那一处的，左栏底下可回到全部。
// 书的归属：写书时作者的模组文化记在书的扩展上；这个功能之前写的旧书按作者所在城市现在的文化推断
public partial class CultureBooksWindow : ShellWindow<CultureBooksWindow>
{
    private const int Columns = 2, Rows = 7;
    private const float Top = 38f;

    // 打开时要看的范围
    private sealed class Scope
    {
        public string Culture = "";
        public long City = -1L, Author = -1L, Identity = -1L;
        public long Book = -1L;
        public bool Reading;
    }

    private static Scope _pending;

    private Scope _scope = new();
    // 空 = 六架都看
    private string _shelf = "", _search = "";
    private int _page;
    private long _selected = -1L;
    private bool _listed, _fresh, _choosing, _world, _wars;
    private readonly ScribeDesk _desk = new();
    private List<Book> _books = new();

    // ───────── 入口 ─────────
    public static void OpenAll() => Show(new Scope());

    public static void Open(string culture)
    {
        if (CultureService.IsValidCulture(culture)) Show(new Scope { Culture = culture });
    }

    public static void Open(City city)
    {
        if (city?.data != null && !city.isRekt()) Show(new Scope { City = city.getID() });
    }

    // 这个人写的书与写他的传
    public static void Open(PersonView person)
    {
        if (person.Exists) Show(new Scope { Author = person.Id, Identity = person.Identity?.id ?? -1L });
    }

    // 直接翻开这一部
    public static void Read(long book) => Show(new Scope { Book = book, Reading = true });

    private static void Show(Scope scope)
    {
        _pending = scope;
        // 正开着就地换
        if (Instance != null && ScrollWindow.isCurrentWindow(nameof(CultureBooksWindow)))
        {
            Instance.OnOpen();
            Instance.Refresh();
        }
        else ScrollWindow.showWindow(nameof(CultureBooksWindow));
    }

    protected override void OnOpen()
    {
        _scope = _pending ?? new Scope();
        _pending = null;
        _shelf = _search = "";
        _page = _volume = _leaf = 0;
        _fresh = _choosing = _world = _wars = false;
        _burning = -1L;
        _selected = _scope.Book;
        _reading = _scope.Reading;
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    // ───────── 书 ─────────
    public static string GetCultureOf(Book book)
    {
        if (book == null) return "";
        BookExtension.BookExtraData data = book.Peek();
        if (!string.IsNullOrEmpty(data?.culture)) return data.culture;
        if (!string.IsNullOrEmpty(data?.origin_culture)) return data.origin_culture;
        City city = World.world.cities.get(book.data.author_city_id);
        if (city != null && !city.isRekt()) return CultureService.GetMainCulture(city, false) ?? "";
        Kingdom kingdom = World.world.kingdoms.get(book.data.author_kingdom_id);
        return kingdom != null && !kingdom.isRekt() ? CultureService.GetRealmCulture(kingdom) : "";
    }

    // 语言窗口的典籍也用这套分类与图标
    public static string GetCategory(Book book) => LibrarySystem.CategoryOf(book);

    internal static string IconOfCategory(string category) => category switch
    {
        "politics" => "governance", "economy" => "market", "military" => "swords", "science" => "compass", "history" => "tablet", _ => "brush"
    };

    private static bool IsLandmark(Book book) => book.TryGetLandmark(out _);

    private City ScopeCity => _scope.City < 0 ? null : World.world.cities.get(_scope.City);

    private bool InScope(Book book)
    {
        if (_scope.Culture.Length > 0) return GetCultureOf(book) == _scope.Culture;
        if (_scope.City >= 0) return LibrarySystem.HomeOf(book) is { } home && home == ScopeCity;
        if (_scope.Author > 0 || _scope.Identity > 0)
            return _scope.Author > 0 && book.data.author_id == _scope.Author || _scope.Identity > 0 && book.Peek()?.subject == "P" + _scope.Identity;
        return true;
    }

    private bool Found(Book book) => _search == "" || Contains(book.name) || Contains(book.data.author_name);
    private bool Contains(string text) => text != null && text.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0;

    private static int Years(Book book) => Math.Max(0, Date.getYearsSince(book.data.created_time));
    private static string Place(Book book) => LibrarySystem.HomeOf(book)?.GetCityName() ?? book.data.author_city_name ?? book.data.author_kingdom_name ?? "";
    private static string ShelfName(string shelf) => LM.Get("library_shelf_" + shelf);

    // 有正文、名著在前，其余读得多的在前
    private static IEnumerable<Book> Sorted(IEnumerable<Book> books) => books.OrderByDescending(book => book.Peek()?.volumes != null).ThenByDescending(IsLandmark)
        .ThenByDescending(book => book.data.times_read).ThenByDescending(book => book.data.created_time);

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        _books = LibrarySystem.All.Where(InScope).ToList();
        City city = ScopeCity;
        PersonView author = _scope.Author > 0 || _scope.Identity > 0 ? PersonView.Of(_scope.Author, _scope.Identity) : default;
        bool whole = _scope.Culture.Length == 0 && _scope.City < 0 && !author.Exists;
        var foot = new List<(Sprite, string, UnityAction, string)>();
        if (_scope.Culture.Length > 0)
        {
            string culture = _scope.Culture;
            foot.Add((CultureIcons.Get(culture), culture.GetCultureTranslate(), () => CultureInfoWindow.Open(culture, CultureNav.Overview), null));
        }
        if (city?.data != null && !city.isRekt()) foot.Add((ShellArt.Icon("city"), city.GetCityName(), () => CultureNav.OpenCity(city), null));
        if (author.Exists) foot.Add((ShellArt.Icon("minister"), author.Name, () => ShellPeople.Open(author), null));
        if (!whole) foot.Add((ShellArt.Icon("open_book"), LM.Get("library_all"), () => Show(new Scope()), null));
        string name = _scope.Culture.Length > 0 ? string.Format(LM.Get("library_of"), _scope.Culture.GetCultureTranslate())
            : city != null ? string.Format(LM.Get("library_of"), city.GetCityName()) : author.Exists ? string.Format(LM.Get("library_of_person"), author.Name) : LM.Get("library_all");
        // 天下大势：史官照编年写的一篇，只在看全部藏书时有
        var items = new[] { "" }.Concat(LibrarySystem.Shelves).Select(shelf => new RailNavItem
        {
            Id = shelf, Label = shelf == "" ? LM.Get("library_every") : ShelfName(shelf), Icon = ShellArt.Icon(shelf == "" ? "open_book" : IconOf(shelf)),
            Count = (shelf == "" ? _books.Count : _books.Count(book => LibrarySystem.ShelfOf(book) == shelf)).ToString(), Tip = shelf == "" ? null : LM.Get("library_shelf_" + shelf + "_tip"),
            Open = () => Pick(shelf)
        }).ToList();
        items.Add(new RailNavItem
        {
            Id = ScribeSources.WorldKey, Label = LM.Get("scribe_world"), Icon = ShellArt.Icon("globe"), Tip = LM.Get("scribe_world_tip"), Visible = whole, Open = () =>
            {
                _world = true;
                _reading = _choosing = _wars = false;
                Refresh();
            }
        });
        // 历次战争：打完的仗也查得到战役、写得成战史(见 .Wars)
        items.Add(new RailNavItem
        {
            Id = WarsKey, Label = LM.Get("library_wars"), Icon = ShellArt.Icon("swords"), Tip = LM.Get("library_wars_tip"), Visible = whole, Count = WarCampaigns.All.Count().ToString(), Open = OpenWars
        });
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("open_book"), Nation = ShellArt.DefaultNation, Name = name, Line = string.Format(LM.Get("library_count"), _books.Count), Foot = foot
        }, _reading ? null : _wars ? WarsKey : _world ? ScribeSources.WorldKey : _shelf, items);
    }

    private void Pick(string shelf)
    {
        _shelf = shelf;
        _page = 0;
        _reading = _choosing = _world = _wars = false;
        Refresh();
    }

    // ───────── 右边 ─────────
    protected override void DrawPage(Pane page)
    {
        Book open = _reading ? LibrarySystem.All.FirstOrDefault(book => book.id == _selected) : null;
        if (open != null)
        {
            DrawReader(page, open);
            return;
        }
        _reading = false;
        if (_wars)
        {
            DrawWars(page);
            return;
        }
        if (_world)
        {
            DrawWorld(page);
            return;
        }
        if (_choosing)
        {
            DrawCultures(page);
            return;
        }
        List<Book> shown = Sorted(_books.Where(book => (_shelf == "" || LibrarySystem.ShelfOf(book) == _shelf) && (!_fresh || LibrarySystem.IsNew(book)) && Found(book))).ToList();
        float x = page.Chips(0f, 0f, (LM.Get("scene_library"), !_listed, () => Turn(false)), (LM.Get("scene_catalog"), _listed, () => Turn(true))) + 8f;
        page.Search(x, 0f, 170f, _search, LM.Get("culture_books_search"), text =>
        {
            _search = text;
            _page = 0;
            Refresh();
        });
        x += 178f;
        // 从城、人物进来的范围已经定死，不再挑文化
        if (_scope.City < 0 && _scope.Author <= 0 && _scope.Identity <= 0)
            x += page.Chips(x, 0f, (string.Format(LM.Get("library_culture"), _scope.Culture.Length == 0 ? LM.Get("library_every") : _scope.Culture.GetCultureTranslate()), _scope.Culture.Length > 0, () =>
            {
                _choosing = true;
                Refresh();
            })) + 8f;
        int fresh = _books.Count(LibrarySystem.IsNew);

        int pages = _listed ? Mathf.Max(1, (shown.Count + Columns * Rows - 1) / (Columns * Rows)) : PagesOf(shown);
        _page = Mathf.Clamp(_page, 0, pages - 1);
        float edge = page.W - page.Pager(page.W, 2f, _page, pages, turn =>
        {
            _page = turn;
            Refresh();
        }) - 12f;
        if (fresh > 0 || _fresh)
        {
            string text = string.Format(LM.Get("library_new"), fresh);
            float wide = Pane.TextWidth(text) + 33f;
            page.IconText("tablet", text, edge - wide, 1f, _fresh ? ShellColors.Gold : ShellColors.Text);
            if (_fresh) page.Fill(edge - wide, 29f, wide, 2f, ShellColors.Gold);
            page.Hit(edge - wide, 0f, wide, 30f, () =>
            {
                _fresh = !_fresh;
                _page = 0;
                Refresh();
            }, LM.Get("library_new_tip"));
        }
        if (_listed) DrawList(page, shown);
        else DrawScene(page, shown);
    }

    private void DrawWorld(Pane page)
    {
        ScribeSource source = ScribeSources.OfWorld();
        Pane card = page.WholeCard(0f, 0f, page.W, page.H, source.Title, "globe", null, true);
        if (ScribeArchive.Get(source.Key) != null) ScribeDesk.Mark(card, card.W - Pane.CardPadX, 8f);
        _desk.Key = _desk.Subject = source.Key;
        _desk.Title = _desk.Spine = source.Title;
        _desk.Facts = source.Facts.Count;
        _desk.Source = () => source;
        _desk.Publish = ScribeSources.PublishWorld;
        _desk.Fallback = LM.Get("scribe_unset_world");
        _desk.Redraw = Refresh;
        _desk.Draw(card.Sub(Pane.CardPadX, 45f, card.W - 2f * Pane.CardPadX, card.H - 45f - Pane.CardPadY, "Desk"), 0f);
    }

    private void Turn(bool listed)
    {
        _listed = listed;
        _page = 0;
        Refresh();
    }

    private void DrawCultures(Pane page)
    {
        page.Button("‹ " + LM.Get("library_back"), 0f, 0f, 110f, 30f, () =>
        {
            _choosing = false;
            Refresh();
        }, true);
        if (_scope.Culture.Length > 0) page.Button(LM.Get("library_every"), 118f, 0f, 110f, 30f, () => Show(new Scope()), true);
        List<string> cultures = LibrarySystem.All.Select(GetCultureOf).Where(CultureService.IsValidCulture).GroupBy(culture => culture)
            .OrderByDescending(group => group.Count()).Select(group => group.Key).ToList();
        Pane card = page.Card(0f, Top, page.W, page.H - Top, LM.Get("library_pick_culture"), "open_book", cultures.Count.ToString());
        if (cultures.Count == 0) card.Empty("open_book", LM.Get("culture_books_empty"));
        else CultureNav.Grid(card, cultures, _scope.Culture, null, Open, "library_cultures");
    }

    // ───────── 书目 ─────────
    private void DrawList(Pane page, List<Book> shown)
    {
        Pane card = page.Card(0f, Top, SceneParts.SideLeft - 8f, page.H - Top, _shelf == "" ? LM.Get("culture_books_shelf") : ShelfName(_shelf), _shelf == "" ? "open_book" : IconOf(_shelf),
            shown.Count.ToString());
        List<Book> here = shown.Skip(_page * Columns * Rows).Take(Columns * Rows).ToList();
        Book picked = Picked(here);
        if (picked == null) card.Empty("open_book", LM.Get("culture_books_empty"));
        const float gap = 6f;
        float width = (card.W - gap) / Columns, tall = (card.H - gap * (Rows - 1)) / Rows;
        for (int i = 0; i < here.Count; i++) DrawBook(card, here[i], i % Columns * (width + gap), i / Columns * (tall + gap), width, tall);
        DrawPicked(page, picked);
    }

    private Book Picked(List<Book> here)
    {
        Book picked = here.Find(book => book.id == _selected) ?? here.FirstOrDefault();
        if (picked != null) _selected = picked.id;
        return picked;
    }

    private void Choose(Book book)
    {
        // 点第二下就翻开
        if (_selected == book.id) OpenBook(book);
        else
        {
            _selected = book.id;
            _burning = -1L;
            Refresh();
        }
    }

    private void DrawBook(Pane card, Book book, float x, float y, float width, float tall)
    {
        bool rich = IsLandmark(book) || book.Peek()?.volumes != null;
        Pane cell = card.Cell(x, y, width, tall, book.id == _selected);
        float size = tall - 14f, left = size + 18f, wide = width - left - 38f;
        Cover(cell, book, 7f, 7f, size);
        cell.Text("《" + book.name + "》", left, 8f, wide, 24f, rich ? ShellColors.Gold : ShellColors.Text);
        cell.Text(book.data.author_name ?? "", left, 32f, wide, 20f, ShellColors.Text, 14f);
        cell.Text($"{Place(book)} · {string.Format(LM.Get("culture_books_years"), Years(book))}", left, 52f, wide, 20f, ShellColors.Muted, 13f);
        var icon = cell.Icon(IconOf(LibrarySystem.ShelfOf(book)), width - 34f, 6f, 26f);
        if (LibrarySystem.IsNew(book)) IconMotion.Attach(icon, IconMotion.Kind.Glow);
        if (book.data.times_read > 0) cell.Text(book.data.times_read.ToString(), width - 44f, tall - 26f, 36f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        cell.Hit(0f, 0f, width, tall, () => Choose(book));
    }

    // 封面：原版的书皮叠上书的图案
    private static void Cover(Pane pane, Book book, float x, float y, float size)
    {
        pane.Sub(x, y, size, size, "Slot").Style(ShellStyle.Slot);
        Sprite cover = SpriteTextureLoader.getSprite("books/book_covers/" + book.data.path_cover);
        Sprite mark = SpriteTextureLoader.getSprite("books/book_icons/" + AssetManager.book_types.get(book.data.book_type)?.path_icons + book.data.path_icon);
        float inner = size * 0.78f, pad = (size - inner) / 2f;
        if (cover != null) pane.Picture(cover, x + pad, y + pad, inner, inner);
        else pane.Picture(ShellArt.Icon("book"), x + pad, y + pad, inner, inner);
        if (cover != null && mark != null) pane.Picture(mark, x + size * 0.3f, y + size * 0.3f, size * 0.4f, size * 0.4f);
    }

    // ───────── 右边：点中的那部 ─────────
    private void DrawPicked(Pane page, Book book)
    {
        const float left = SceneParts.SideLeft, upper = 254f;
        float wide = page.W - left;
        if (book == null)
        {
            page.Card(left, Top, wide, page.H - Top).Empty("book", LM.Get("culture_books_empty"));
            return;
        }
        BookExtension.BookExtraData data = book.Peek();
        string shelf = LibrarySystem.ShelfOf(book);
        Pane card = page.WholeCard(left, Top, wide, upper, "《" + book.name + "》", IconOf(shelf), null, true);
        if (data?.ai == true) ScribeDesk.Mark(card, wide - 11f, 9f);
        // 线装的封面：书皮按架上色，题签竖写；西文名的用原版书皮
        const float face = 88f, tall = 112f;
        if (VerticalLayout.Suits(book.name) && book.name.Length <= 6)
        {
            Color32 skin = ColorOf(shelf);
            card.Fill(11f, 49f, face, tall, ShellColors.Shade(skin, 0.5f));
            card.Fill(13f + face - 8f, 51f, 6f, tall - 6f, ShellColors.Hex(0xE2D4B0));
            card.Fill(11f, 45f, face - 4f, tall - 4f, skin);
            card.Fill(11f, 45f, 12f, tall - 4f, ShellColors.Shade(skin, 0.7f));
            for (float at = 51f; at < 45f + tall - 8f; at += 12f) card.Fill(16f, at, 2f, 2f, ShellColors.Hex(0xDCC896));
            float label = book.name.Length * 16f + 8f;
            card.Fill(40f, 53f, 26f, label, ShellColors.Hex(0xDCCEA6));
            card.Vertical(book.name, 42f, 56f, ShellColors.Hex(0x3A2416), 14f, 6);
        }
        else Cover(card, book, 11f, 45f, face + 12f);
        GameObject hover = card.Sub(11f, 45f, face, tall, "Hover").Object;
        hover.AddComponent<UnityEngine.UI.Image>().color = Color.clear;
        hover.AddComponent<TipButton>().hoverAction = () => Tooltip.show(hover, "book", new TooltipData { book = book });

        const float x = 124f;
        float room = wide - x - 11f;
        card.Text(ShelfName(shelf), x, 44f, room, 24f, shelf is LibrarySystem.Landmark or LibrarySystem.Annals ? ShellColors.Gold : ShellColors.Cyan);
        PersonView author = PersonView.Of(book.data.author_id, -1L);
        card.Text($"{LM.Get("culture_books_author")} {book.data.author_name}", x, 70f, room, 22f, author.Exists ? ShellColors.Text : ShellColors.Muted, 15f);
        if (author.Exists) card.Hit(x, 70f, room, 22f, () => ShellPeople.Open(author), book.data.author_name);
        City city = LibrarySystem.HomeOf(book);
        card.Text($"{LM.Get("library_kept_in")} {Place(book)}", x, 93f, room, 22f, city != null ? ShellColors.Text : ShellColors.Muted, 15f);
        if (city != null) card.Hit(x, 93f, room, 22f, () => CultureNav.OpenCity(city), Place(book));
        card.Text(string.Format(LM.Get("culture_books_years"), Years(book)), x, 116f, room, 22f, ShellColors.Muted, 14f);
        int most = Mathf.Max(1, _books.Count == 0 ? 1 : _books.Max(other => other.data.times_read));
        card.Meter(11f, 168f, wide - 22f, "people", LM.Get("culture_books_read"), book.data.times_read / (float)most, ShellColors.RingOn,
            string.Format(LM.Get("culture_books_times"), book.data.times_read), 60f, 66f);
        bool asked = _burning == book.id;
        card.Button(LM.Get("library_open_book"), 11f, upper - 49f, wide - 22f - 86f, 38f, () => OpenBook(book), size: 18f);
        card.Button(LM.Get(asked ? "scene_again" : "scene_book_burn"), wide - 91f, upper - 49f, 80f, 38f, () => Burn(book, asked), true, true, LM.Get("scene_book_burn"),
            LM.Get("scene_book_burn_tip"));

        float low = Top + upper + 8f;
        if (data?.volumes != null && data.volumes.Count > 0)
        {
            Pane volumes = page.Card(left, low, wide, page.H - low, LM.Get("library_volumes"), "bamboo", string.Format(LM.Get("library_volume_count"), data.volumes.Count));
            DrawVolumes(volumes, book, data.volumes, -1);
            return;
        }
        DrawBackground(page.Card(left, low, wide, page.H - low, LM.Get("culture_books_place"), "title", Place(book)), book, data);
    }

    private void DrawVolumes(Pane card, Book book, List<BookExtension.BookVolume> volumes, int marked)
    {
        const float row = 43f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, volumes.Count * row - 5f, "library_volumes");
        for (int i = 0; i < volumes.Count; i++)
        {
            int index = i;
            Pane cell = list.Cell(0f, i * row, list.W, 38f, i == marked);
            string number = string.Format(LM.Get("library_volume"), LineageTree.Numeral(i + 1)), length = string.Format(LM.Get("library_words"), volumes[i].text?.Length ?? 0);
            float lead = Pane.TextWidth(number, 14f) + 10f, tail = list.W < 240f ? 0f : Pane.TextWidth(length, 14f) + 4f;
            cell.Text(number, 10f, 0f, lead, 38f, ShellColors.Muted, 14f);
            cell.Text(volumes[i].title, 12f + lead, 0f, list.W - lead - tail - 28f, 38f, i == marked ? ShellColors.Gold : ShellColors.Text);
            if (tail > 0f) cell.Text(length, list.W - tail - 9f, 0f, tail, 38f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, list.W, 38f, () =>
            {
                _volume = index;
                _leaf = 0;
                _reading = true;
                _selected = book.id;
                Refresh();
            });
        }
    }

    // 没有正文的书：名著推动的科技，理念著作写宣扬哪家，底下是写在哪座城
    private void DrawBackground(Pane card, Book book, BookExtension.BookExtraData data)
    {
        string culture = GetCultureOf(book);
        float y = 0f;
        if (!string.IsNullOrEmpty(data?.landmark_id) && LandmarkBookSystem.TryGetBook(data.landmark_id, out LandmarkBookConfig config))
            foreach (KeyValuePair<string, float> pair in config.techs.Take(4))
            {
                if (!TechnologySystem.TryGetTech(pair.Key, out TechNodeConfig tech)) continue;
                card.Line(0f, y, card.W, NodeIcons.Tech(tech.id, tech.branch), TechnologySystem.GetTechName(tech.id, culture), $"+{pair.Value * 100f:0}%", ShellColors.Green);
                y += 30f;
            }
        if (book.TryGetIdeologyTreatise(out BookExtension.BookExtraData treatise) && Enum.TryParse(treatise.ideology, out PartyIdeology ideology))
        {
            card.Line(0f, y, card.W, ShellArt.Emblem(ideology, culture), PartySystem.GetIdeologyName(ideology, culture), null, null, null, () => IdeologyInfoWindow.Open(ideology));
            y += 32f;
        }
        City city = LibrarySystem.HomeOf(book);
        if (city == null)
        {
            card.Text(Place(book), 0f, y, card.W, card.H - y, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        // 藏在哪座城(金)、同一文化的城都读得到(黄)
        ShellMap.Cities(card, 0f, y, card.W, card.H - y, "book:" + city.id, city.kingdom == null ? new List<Kingdom>() : new List<Kingdom> { city.kingdom }, city.GetCityName(),
            other => other == city ? ShellColors.Gold : CultureService.GetMainCulture(other, false) == culture ? ShellColors.Hex(0x7A6434) : (Color32?)null, null, other => other == city, null,
            null, CultureNav.OpenCity);
    }

    // 烧掉：原版的焚书(各语言、文化、宗教的书目一并清)。「禁毁」点一下变成再点一次确认
    private long _burning = -1L;

    private void Burn(Book book, bool sure)
    {
        if (!sure) _burning = book.id;
        else
        {
            _burning = _selected = -1L;
            if (book.data != null && !book.isRekt()) World.world.books.burnBook(book);
        }
        Refresh();
    }
}
