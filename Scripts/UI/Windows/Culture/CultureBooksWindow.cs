using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 文化典籍：本文化写出的所有书，按政治/经济/军事/学术/史学/文学分类，时代名著单列一类。
// 书的归属：写书时作者的模组文化记在书的扩展上；这个功能之前写的旧书按作者所在城市现在的文化推断。
// 左边藏书一格一部(名著在前，其余按新到旧)，右边是点中的那部：撰者、成书、读过几次、推动哪些科技、写于哪座城。
// 默认页是「藏书阁」场景(见 .Scene)，这里的书目是第二种看法
public partial class CultureBooksWindow : ShellWindow<CultureBooksWindow>
{
    private const int Columns = 2, Rows = 7;
    private const string Landmarks = "landmark";
    private const string All = "all";
    private static readonly string[] Categories =
        { All, Landmarks, "politics", "economy", "military", "science", "history", "literature" };

    private static readonly Dictionary<string, string> TypeCategory = new(StringComparer.Ordinal)
    {
        ["stewardship_manual"] = "politics", ["diplomacy_manual"] = "politics", ["bad_story_about_king"] = "politics",
        ["economy_manual"] = "economy",
        ["warfare_manual"] = "military",
        ["mathbook"] = "science", ["biology_book"] = "science",
        ["history_book"] = "history",
        ["family_story"] = "literature", ["love_story"] = "literature", ["friendship_story"] = "literature",
        ["fable"] = "literature"
    };

    private static string _pendingCulture = "";

    private string _culture = "", _category = All, _search = "";
    private int _page;
    private long _selected = -1L;
    private Pane _board, _detail;

    public static void Open(string culture)
    {
        if (!CultureService.IsValidCulture(culture)) return;
        _pendingCulture = culture;
        ScrollWindow.showWindow(nameof(CultureBooksWindow));
    }

    protected override void OnOpen()
    {
        if (_culture != _pendingCulture)
        {
            _category = All;
            _page = 0;
            _search = "";
            _selected = -1L;
        }
        _culture = _pendingCulture;
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    public static string GetCultureOf(Book book)
    {
        if (book == null) return "";
        BookExtension.BookExtraData data = ExtensionManager<Book, BookExtension.BookExtraData>.GetOrCreate(book, true);
        if (!string.IsNullOrEmpty(data?.culture)) return data.culture;
        if (!string.IsNullOrEmpty(data?.origin_culture)) return data.origin_culture;
        City city = World.world.cities.get(book.data.author_city_id);
        if (city != null && !city.isRekt()) return CultureService.GetMainCulture(city, false) ?? "";
        Kingdom kingdom = World.world.kingdoms.get(book.data.author_kingdom_id);
        return kingdom != null && !kingdom.isRekt() ? CultureService.GetRealmCulture(kingdom) : "";
    }

    public static string GetCategory(Book book)
    {
        if (book.TryGetLandmark(out BookExtension.BookExtraData data) &&
            LandmarkBookSystem.TryGetBook(data.landmark_id, out LandmarkBookConfig config) &&
            !string.IsNullOrEmpty(config.category))
            return config.category;
        return TypeCategory.TryGetValue(book.data.book_type ?? "", out string category) ? category : "literature";
    }

    private static bool IsLandmark(Book book) => book.TryGetLandmark(out _);

    private List<Book> CultureBooks() => World.world?.books == null ? new List<Book>() : World.world.books
        .Where(book => book != null && !book.isRekt() && GetCultureOf(book) == _culture).ToList();

    private static bool In(Book book, string category) => category == All || (category == Landmarks ? IsLandmark(book) : GetCategory(book) == category);

    protected override void DrawRail() => CultureNav.Draw(Shell, _culture, CultureNav.Books, CultureBooks().Count);

    private void Pick(string category)
    {
        _category = category;
        _page = 0;
        Refresh();
    }

    protected override void DrawPage(Pane page)
    {
        _board = page;
        _detail = null;
        List<Book> books = CultureBooks();
        if (!_listed)
        {
            DrawLibrary(page, books);
            return;
        }
        float views = Views(page), chips = views + page.Chips(views, 0f, Categories.Select(category =>
            (LM.Get($"culture_books_category_{category}"), category == _category, (UnityEngine.Events.UnityAction)(() => Pick(category)))).ToArray());
        string total = string.Format(LM.Get("culture_books_made"), books.Count);
        float wide = Pane.TextWidth(total) + 33f;
        page.IconText("open_book", total, page.W - wide, 1f);
        page.Hit(page.W - wide, 0f, wide, 30f, null, string.Format(LM.Get("culture_books_summary"), books.Count, books.Count(IsLandmark), books.Sum(book => book.data.times_read)));
        page.Search(chips + 12f, 0f, Mathf.Max(90f, page.W - wide - chips - 26f), _search, LM.Get("culture_books_search"), text =>
        {
            _search = text;
            _page = 0;
            Refresh();
        });

        List<Book> shown = books.Where(book => In(book, _category)).Where(book => _search == "" || Contains(book.name) || Contains(book.data.author_name))
            .OrderByDescending(IsLandmark).ThenByDescending(book => book.data.created_time).ToList();
        const float top = 38f, side = 294f;
        Pane card = page.Card(0f, top, page.W - side - 8f, page.H - top, LM.Get("culture_books_shelf"), "open_book", shown.Count.ToString());
        if (shown.Count == 0)
        {
            card.Empty("open_book", LM.Get("culture_books_empty"));
            DrawDetail(null);
            return;
        }
        const int size = Columns * Rows;
        int pages = (shown.Count + size - 1) / size;
        _page = Mathf.Clamp(_page, 0, pages - 1);
        List<Book> here = shown.Skip(_page * size).Take(size).ToList();
        if (here.All(book => book.id != _selected)) _selected = here[0].id;
        const float gap = 6f;
        float room = card.H - (pages > 1 ? 34f : 0f), width = (card.W - gap) / Columns, tall = (room - gap * (Rows - 1)) / Rows;
        for (int i = 0; i < here.Count; i++) DrawBook(card, here[i], i % Columns * (width + gap), i / Columns * (tall + gap), width, tall);
        card.Pager(card.W, card.H - 26f, _page, pages, turn =>
        {
            _page = turn;
            Refresh();
        });
        DrawDetail(here.First(book => book.id == _selected));
    }

    private bool Contains(string text) => text != null && text.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0;

    private static int Years(Book book) => Math.Max(0, Date.getYearsSince(book.data.created_time));
    private static string Place(Book book) => book.data.author_city_name ?? book.data.author_kingdom_name ?? "";

    private static string CategoryIcon(Book book) => IconOfCategory(GetCategory(book));

    // 语言窗口的典籍也用这套图标
    internal static string IconOfCategory(string category) => category switch
    {
        "politics" => "governance", "economy" => "market", "military" => "swords", "science" => "compass", "history" => "tablet", _ => "brush"
    };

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

    private void DrawBook(Pane card, Book book, float x, float y, float width, float tall)
    {
        bool landmark = IsLandmark(book);
        Pane cell = card.Cell(x, y, width, tall, book.id == _selected);
        float size = tall - 14f, left = size + 18f, wide = width - left - 38f;
        Cover(cell, book, 7f, 7f, size);
        cell.Text("《" + book.name + "》", left, 8f, wide, 24f, landmark ? ShellColors.Gold : ShellColors.Text);
        cell.Text(book.data.author_name ?? "", left, 32f, wide, 20f, ShellColors.Text, 14f);
        cell.Text($"{Place(book)} · {string.Format(LM.Get("culture_books_years"), Years(book))}", left, 52f, wide, 20f, ShellColors.Muted, 13f);
        cell.Icon(CategoryIcon(book), width - 34f, 6f, 26f);
        if (book.data.times_read > 0) cell.Text(book.data.times_read.ToString(), width - 44f, tall - 26f, 36f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        cell.Hit(0f, 0f, width, tall, () =>
        {
            _selected = book.id;
            Refresh();
        });
    }

    // ───────── 右边：点中的那部 ─────────
    private void DrawDetail(Book book)
    {
        const float top = 38f, side = 294f;
        _detail = _board.Sub(_board.W - side, top, side, _board.H - top, "Detail");
        if (book == null)
        {
            _detail.Style(ShellStyle.Card);
            _detail.Empty("book", LM.Get("culture_books_empty"));
            return;
        }
        Pane card = _detail.Card(0f, 0f, side, _detail.H, "《" + book.name + "》", CategoryIcon(book), LM.Get($"culture_books_category_{GetCategory(book)}"), true);
        Cover(card, book, 0f, 0f, 92f);
        GameObject hover = card.Sub(0f, 0f, 92f, 92f, "Hover").Object;
        hover.AddComponent<UnityEngine.UI.Image>().color = Color.clear;
        TipButton tip = hover.AddComponent<TipButton>();
        tip.hoverAction = () => Tooltip.show(hover, "book", new TooltipData { book = book });
        float left = 102f, wide = card.W - left;
        card.Text(IsLandmark(book) ? LM.Get("culture_books_category_landmark") : LM.Get($"culture_books_category_{GetCategory(book)}"), left, 2f, wide, 24f,
            IsLandmark(book) ? ShellColors.Gold : ShellColors.Muted, 15f);
        card.Text(string.Format(LM.Get("culture_books_years"), Years(book)), left, 32f, wide, 24f, ShellColors.Text, 15f);
        card.Text($"{LM.Get("culture_books_read")} {string.Format(LM.Get("culture_books_times"), book.data.times_read)}", left, 60f, wide, 24f, ShellColors.Text, 15f);

        PersonView author = PersonView.Of(book.data.author_id, -1L);
        card.Person(0f, 102f, card.W, 66f, author, book.data.author_name ?? "", LM.Get("culture_books_author"), book.data.author_clan_name);
        float y = 176f;
        City city = World.world.cities.get(book.data.author_city_id);
        bool standing = city?.data != null && !city.isRekt();
        card.Line(0f, y, card.W, "city", LM.Get("culture_books_place"), Place(book), null, null, standing ? () => CultureNav.OpenCity(city) : null);
        y += 32f;
        // 名著推动的科技；理念著作写宣扬哪家
        if (book.TryGetLandmark(out BookExtension.BookExtraData data) && LandmarkBookSystem.TryGetBook(data.landmark_id, out LandmarkBookConfig config))
            foreach (KeyValuePair<string, float> pair in config.techs.Take(5))
            {
                if (!TechnologySystem.TryGetTech(pair.Key, out TechNodeConfig tech)) continue;
                card.Line(0f, y, card.W, NodeIcons.Tech(tech.id, tech.branch), TechnologySystem.GetTechName(tech.id, _culture), $"+{pair.Value * 100f:0}%", ShellColors.Green);
                y += 30f;
            }
        if (book.TryGetIdeologyTreatise(out BookExtension.BookExtraData treatise) && Enum.TryParse(treatise.ideology, out PartyIdeology ideology))
        {
            card.Line(0f, y, card.W, ShellArt.Emblem(ideology, _culture), PartySystem.GetIdeologyName(ideology, _culture), null, null, null, () => IdeologyInfoWindow.Open(ideology));
            y += 32f;
        }
        if (!standing || card.H - y < 150f) return;
        y += 4f;
        ShellMap.Cities(card, 0f, y, card.W, card.H - y, "book:" + city.id, city.kingdom == null ? new List<Kingdom>() : new List<Kingdom> { city.kingdom }, city.name,
            other => other == city ? ShellColors.Gold : other.kingdom == city.kingdom ? ShellMap.Tone(other.kingdom, false) : (Color32?)null, null, other => other == city, null,
            null, CultureNav.OpenCity);
    }
}
