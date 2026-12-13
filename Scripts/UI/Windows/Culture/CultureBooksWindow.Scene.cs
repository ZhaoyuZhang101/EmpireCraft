using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 文化典籍·藏书阁(参考稿 f06)：六格书架各放一类，一部书一道书脊，读的人越多越高越厚，名著烫金；右边是抽出来的那一部
public partial class CultureBooksWindow
{
    private const int PerShelf = 6;

    private static readonly (string id, string icon, Color32 color)[] Shelves =
    {
        ("politics", "governance", ShellColors.Hex(0x626A74)), ("economy", "market", ShellColors.Hex(0x8A7434)), ("military", "swords", ShellColors.Hex(0x8D3526)),
        ("literature", "brush", ShellColors.Hex(0x3D5590)), ("science", "compass", ShellColors.Hex(0x8D5A3A)), ("history", "tablet", ShellColors.Hex(0x5B4A7A))
    };

    private bool _listed;
    // 「禁毁」点过一下、等再点一次的那部
    private long _burning = -1L;

    private float Views(Pane page) => 14f + page.Chips(0f, 0f, (LM.Get("scene_library"), !_listed, () => Show(false)), (LM.Get("scene_catalog"), _listed, () => Show(true)));

    private void Show(bool listed)
    {
        _listed = listed;
        _page = 0;
        Refresh();
    }

    private static int ShelfOf(Book book)
    {
        int at = Array.FindIndex(Shelves, shelf => shelf.id == GetCategory(book));
        return at < 0 ? 3 : at;
    }

    // 书脊上写得下的名字：汉字竖写至多五个，别的文字不写
    private static string Spine(Book book)
    {
        string name = book.name ?? "";
        if (name.Length == 0 || name[0] < 0x2E80) return "";
        return name.Length <= 5 ? name : name.Substring(0, 4) + "…";
    }

    private void DrawLibrary(Pane page, List<Book> books)
    {
        float left = Views(page);
        page.Search(left, 0f, 180f, _search, LM.Get("culture_books_search"), text =>
        {
            _search = text;
            _page = 0;
            Refresh();
        });
        List<Book>[] shelves = Enumerable.Range(0, Shelves.Length).Select(shelf => books.Where(book => ShelfOf(book) == shelf)
            .Where(book => _search == "" || Contains(book.name) || Contains(book.data.author_name))
            .OrderByDescending(IsLandmark).ThenByDescending(book => book.data.times_read).ThenByDescending(book => book.data.created_time).ToList()).ToArray();
        int pages = Mathf.Max(1, shelves.Max(shelf => (shelf.Count + PerShelf - 1) / PerShelf));
        _page = Mathf.Clamp(_page, 0, pages - 1);
        float edge = page.W - page.Pager(page.W, 0f, _page, pages, turn =>
        {
            _page = turn;
            Refresh();
        }) - 12f;
        string total = string.Format(LM.Get("culture_books_made"), books.Count);
        float wide = Pane.TextWidth(total) + 33f;
        page.IconText("open_book", total, edge - wide, 1f);
        page.Hit(edge - wide, 0f, wide, 30f, null, string.Format(LM.Get("culture_books_summary"), books.Count, books.Count(IsLandmark), books.Sum(book => book.data.times_read)));

        const float top = 38f;
        float tall = page.H - top, side = page.W - SceneParts.SideLeft;
        List<(Book book, int shelf)> here = shelves.SelectMany((shelf, index) => shelf.Skip(_page * PerShelf).Take(PerShelf).Select(book => (book, index))).ToList();
        if (here.Count > 0 && here.All(item => item.book.id != _selected)) _selected = here.OrderByDescending(item => IsLandmark(item.book)).First().book.id;

        var canvas = new SceneCanvas(SceneParts.StageWidth, tall, SceneCanvas.Rgb(38, 26, 18));
        int bottom = canvas.H - 1;
        Color32 wood = SceneCanvas.Rgb(104, 66, 38), light = SceneCanvas.Rgb(154, 106, 62);
        canvas.Box(0, 0, canvas.W, 12, SceneCanvas.Rgb(96, 60, 34));
        canvas.Box(0, 0, canvas.W, 2, SceneCanvas.Rgb(134, 90, 52));
        canvas.Across(0, canvas.W, 12, light);
        foreach (int x in new[] { 0, 160, 320 }) canvas.Pillar(x, 12, bottom, 10, SceneCanvas.Rgb(90, 56, 32));
        int[] boards = { 112, 222, bottom - 8 };
        foreach (int y in boards)
        {
            canvas.Box(0, y, canvas.W, y + 8, wood);
            canvas.Across(0, canvas.W, y, light);
            canvas.Box(0, y + 7, canvas.W, y + 9, SceneCanvas.Rgb(50, 30, 18));
            foreach ((int from, int to) in new[] { (10, 159), (170, 319) })
            {
                if (y < bottom - 20) canvas.Box(from, y + 10, to, y + 15, SceneCanvas.Rgb(26, 18, 13));
                canvas.Glow((from + to) / 2f, y - 42f, 60f, strength: 34);
            }
        }

        // 高矮厚薄按读过的次数(取根号，免得一部独高)
        float most = Mathf.Sqrt(Mathf.Max(1, here.Count == 0 ? 1 : here.Max(item => item.book.data.times_read)));
        var spines = new List<(Book book, float x, float y, float width, float height, string name)>();
        for (int shelf = 0; shelf < Shelves.Length; shelf++)
        {
            int start = 15 + shelf % 2 * 160, board = boards[shelf / 2], x = start;
            Color32 color = Shelves[shelf].color;
            int index = 0;
            foreach (Book book in here.Where(item => item.shelf == shelf).Select(item => item.book))
            {
                string name = Spine(book);
                float share = Mathf.Sqrt(book.data.times_read) / most;
                int width = 17 + Mathf.RoundToInt(share * 6f), height = Mathf.Max(name.Length * 9 + 26, 46 + Mathf.RoundToInt(share * 40f));
                bool on = book.id == _selected, fine = IsLandmark(book);
                int y = board - height + (on ? 5 : 0);
                if (on) canvas.Glow(x + width / 2f, y + height / 2f, 46f, SceneCanvas.Picked, 150);
                Color32 skin = SceneCanvas.Shade(color, 0.88f + index++ % 3 * 0.1f);
                canvas.Box(x, y, x + width, board - 1, SceneCanvas.Shade(skin, 0.45f));
                canvas.Box(x + 1, y, x + width - 1, board - 1, skin);
                canvas.Box(x + 1, y, x + 2, board - 1, SceneCanvas.Shade(skin, 1.35f));
                canvas.Box(x + width - 2, y, x + width - 1, board - 1, SceneCanvas.Shade(skin, 0.68f));
                Color32 band = fine ? SceneCanvas.Picked : SceneCanvas.Rgb(150, 124, 74);
                foreach (int row in new[] { y + 5, board - 9 }) canvas.Box(x + 1, row, x + width - 1, row + (fine ? 2 : 1), band);
                if (name.Length > 0) canvas.Box(x + 4, y + 11, x + width - 4, y + 14 + name.Length * 9, SceneCanvas.Rgb(216, 200, 158));
                if (on) canvas.Frame(x - 1, y - 1, x + width + 1, board, SceneCanvas.Picked);
                spines.Add((book, x * 2f, y * 2f, width * 2f, (board - y) * 2f, name));
                x += width + 2;
            }
            // 空处横着摞几册
            for (int pile = 0; x < start + 118; pile++, x += 34)
                for (int i = 0; i < 2 + (shelf + pile) % 2; i++)
                {
                    int end = Mathf.Min(start + 144, x + 22 + (shelf * 5 + pile * 3 + i * 4) % 8);
                    canvas.Box(x + 2, board - 6 - i * 6, end, board - 1 - i * 6, SceneCanvas.Shade(color, 0.46f + 0.08f * i));
                    canvas.Across(x + 2, end, board - 6 - i * 6, SceneCanvas.Shade(color, 0.8f));
                }
        }

        Pane stage = canvas.Place(page, 0f, top, SceneParts.StageWidth, tall);
        foreach ((Book book, float x, float y, float width, float height, string name) in spines)
        {
            if (name.Length > 0) stage.Vertical(name, x + (width - 24f) / 2f + 1f, y + 24f, ShellColors.Hex(0x3A2416), 16f);
            stage.Hit(x, y, width, height, () =>
            {
                _selected = book.id;
                _burning = -1L;
                Refresh();
            }, "《" + book.name + "》", $"{book.data.author_name}\n{LM.Get("culture_books_read")} {string.Format(LM.Get("culture_books_times"), book.data.times_read)}");
        }
        for (int shelf = 0; shelf < Shelves.Length; shelf++)
        {
            string id = Shelves[shelf].id;
            stage.Label(30f + shelf % 2 * 320f, boards[shelf / 2] * 2f - 5f, LM.Get("culture_books_category_" + id) + " " + shelves[shelf].Count, Shelves[shelf].icon);
            stage.Hit(30f + shelf % 2 * 320f, boards[shelf / 2] * 2f - 5f, 120f, 26f, () =>
            {
                _category = id;
                Show(true);
            }, LM.Get("scene_catalog"));
        }

        Book picked = here.FirstOrDefault(item => item.book.id == _selected).book;
        if (picked == null) page.Card(SceneParts.SideLeft, top, side, tall).Empty("book", LM.Get("culture_books_empty"));
        else DrawTome(page, top, tall, side, picked);
    }

    private void DrawTome(Pane page, float top, float tall, float wide, Book book)
    {
        bool landmark = IsLandmark(book);
        string category = LM.Get($"culture_books_category_{GetCategory(book)}");
        const float upper = 336f;
        (Pane hero, float at) = page.Hero(SceneParts.SideLeft, top, wide, upper, new SceneParts.HeroHead
        {
            Ground = ShellColors.Shade(Shelves[ShelfOf(book)].color, 0.6f), Name = "《" + book.name + "》", NameColor = landmark ? ShellColors.Gold : ShellColors.Text,
            Note = string.Format(LM.Get("culture_books_years"), Years(book)), Role = landmark ? LM.Get("culture_books_category_landmark") + " · " + category : category,
            RoleColor = landmark ? ShellColors.Gold : ShellColors.Cyan, Line = $"{LM.Get("culture_books_author")} {book.data.author_name}"
        });
        Cover(hero, book, wide / 2f - 60f, 16f, 120f);
        GameObject hover = hero.Sub(wide / 2f - 60f, 16f, 120f, 120f, "Hover").Object;
        hover.AddComponent<UnityEngine.UI.Image>().color = Color.clear;
        hover.AddComponent<TipButton>().hoverAction = () => Tooltip.show(hover, "book", new TooltipData { book = book });
        int most = Mathf.Max(1, CultureBooks().Max(other => other.data.times_read));
        hero.Meter(13f, at, wide - 26f, "people", LM.Get("culture_books_read"), book.data.times_read / (float)most, ShellColors.RingOn, string.Format(LM.Get("culture_books_times"), book.data.times_read), 60f, 66f);
        PersonView author = PersonView.Of(book.data.author_id, -1L);
        bool asked = _burning == book.id;
        hero.Buttons(13f, upper - 43f, wide - 26f, 32f, (LM.Get("culture_books_author"), () => ShellPeople.Open(author), true, author.Exists, null),
            (LM.Get(asked ? "scene_again" : "scene_book_burn"), () => Burn(book, asked), false, true, LM.Get("scene_book_burn_tip")));

        Pane card = page.Card(SceneParts.SideLeft, top + upper + 8f, wide, tall - upper - 8f, LM.Get("culture_books_place"), "title", Place(book));
        float y = 0f;
        // 名著推动的科技；理念著作写宣扬哪家
        if (book.TryGetLandmark(out BookExtension.BookExtraData data) && LandmarkBookSystem.TryGetBook(data.landmark_id, out LandmarkBookConfig config))
            foreach (KeyValuePair<string, float> pair in config.techs.Take(4))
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
        City city = World.world.cities.get(book.data.author_city_id);
        if (city?.data == null || city.isRekt())
        {
            card.Text(Place(book), 0f, y, card.W, card.H - y, ShellColors.Muted, 16f, TextAnchor.MiddleCenter);
            return;
        }
        // 写在哪座城(金)、同一文化的城都读得到(黄)
        ShellMap.Cities(card, 0f, y, card.W, card.H - y, "book:" + city.id, city.kingdom == null ? new List<Kingdom>() : new List<Kingdom> { city.kingdom }, city.GetCityName(),
            other => other == city ? ShellColors.Gold : CultureService.GetMainCulture(other, false) == _culture ? ShellColors.Hex(0x7A6434) : (Color32?)null, null, other => other == city, null,
            null, CultureNav.OpenCity);
    }

    // 烧掉：原版的焚书(各语言、文化、宗教的书目一并清)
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
