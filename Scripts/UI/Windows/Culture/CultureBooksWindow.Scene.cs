using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 书库·书架(参考稿 w05)：六格各放一架，一部书一道书脊，读的人越多越高越厚，名著与有正文的烫金；新写成的一明一暗。
// 左栏挑定了一架时六格都摆那一架的
public partial class CultureBooksWindow
{
    private const int PerCell = 6, Cells = 6;

    private static readonly Dictionary<string, (string icon, Color32 color)> Looks = new()
    {
        [LibrarySystem.Annals] = ("tablet", ShellColors.Hex(0x5B4A7A)), [LibrarySystem.Lives] = ("minister", ShellColors.Hex(0x8D3526)),
        [LibrarySystem.Landmark] = ("seal", ShellColors.Hex(0x8A7434)), [LibrarySystem.State] = ("swords", ShellColors.Hex(0x626A74)),
        [LibrarySystem.Letters] = ("brush", ShellColors.Hex(0x3D5590)), [LibrarySystem.Learning] = ("compass", ShellColors.Hex(0x8D5A3A))
    };

    private static string IconOf(string shelf) => Looks.TryGetValue(shelf, out (string icon, Color32 color) look) ? look.icon : "book";
    private static Color32 ColorOf(string shelf) => Looks.TryGetValue(shelf, out (string icon, Color32 color) look) ? look.color : ShellColors.Hex(0x3D5590);

    // 书脊上写得下的名字：汉字竖写至多五个，别的文字不写
    private static string Spine(Book book)
    {
        string name = book.name ?? "";
        if (name.Length == 0 || name[0] < 0x2E80) return "";
        return name.Length <= 5 ? name : name.Substring(0, 4) + "…";
    }

    private List<Book>[] ByShelf(List<Book> shown) => LibrarySystem.Shelves.Select(shelf => shown.Where(book => LibrarySystem.ShelfOf(book) == shelf).ToList()).ToArray();

    private int PagesOf(List<Book> shown) => Mathf.Max(1, _shelf == "" ? ByShelf(shown).Max(books => (books.Count + PerCell - 1) / PerCell)
        : (shown.Count + PerCell * Cells - 1) / (PerCell * Cells));

    private void DrawScene(Pane page, List<Book> shown)
    {
        float tall = page.H - Top;
        List<Book>[] shelves = ByShelf(shown);
        List<Book>[] cells = Enumerable.Range(0, Cells).Select(cell => _shelf == "" ? shelves[cell].Skip(_page * PerCell).Take(PerCell).ToList()
            : shown.Skip(_page * PerCell * Cells + cell * PerCell).Take(PerCell).ToList()).ToArray();
        List<Book> here = cells.SelectMany(books => books).ToList();
        // 头一回打开先挑有正文的
        Book picked = here.Find(book => book.id == _selected) ?? Sorted(here).FirstOrDefault();
        _selected = picked?.id ?? -1L;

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
        float most = Mathf.Sqrt(Mathf.Max(1, here.Count == 0 ? 1 : here.Max(book => book.data.times_read)));
        var spines = new List<(Book book, float x, float y, float width, float height, string name)>();
        for (int cell = 0; cell < Cells; cell++)
        {
            int start = 15 + cell % 2 * 160, board = boards[cell / 2], x = start, index = 0;
            Color32 color = ColorOf(_shelf == "" ? LibrarySystem.Shelves[cell] : _shelf);
            foreach (Book book in cells[cell])
            {
                string name = Spine(book);
                float share = Mathf.Sqrt(book.data.times_read) / most;
                // 卷数多的厚一分
                int volumes = book.Peek()?.volumes?.Count ?? 0;
                int width = 17 + Mathf.Max(Mathf.RoundToInt(share * 6f), Mathf.Min(6, volumes)), height = Mathf.Max(name.Length * 9 + 26, 46 + Mathf.RoundToInt(share * 40f));
                bool on = book == picked, fine = IsLandmark(book) || volumes > 0;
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
            // 空处横着摞几册；满架的才摞，空架就空着
            for (int pile = 0; index > 0 && x < start + 118; pile++, x += 34)
                for (int i = 0; i < 2 + (cell + pile) % 2; i++)
                {
                    int end = Mathf.Min(start + 144, x + 22 + (cell * 5 + pile * 3 + i * 4) % 8);
                    canvas.Box(x + 2, board - 6 - i * 6, end, board - 1 - i * 6, SceneCanvas.Shade(color, 0.46f + 0.08f * i));
                    canvas.Across(x + 2, end, board - 6 - i * 6, SceneCanvas.Shade(color, 0.8f));
                }
        }

        Pane stage = canvas.Place(page, 0f, Top, SceneParts.StageWidth, tall);
        foreach ((Book book, float x, float y, float width, float height, string name) in spines)
        {
            if (name.Length > 0) stage.Vertical(name, x + (width - 24f) / 2f + 1f, y + 24f, ShellColors.Hex(0x3A2416), 16f);
            // 新写成的：书脊上一圈金光一明一暗
            if (LibrarySystem.IsNew(book))
            {
                Pane glow = stage.Sub(x - 2f, y - 2f, width + 4f, height + 2f, "New");
                glow.Outline(0f, 0f, glow.W, glow.H, ShellColors.Gold);
                IconMotion.Attach(glow.Paint, IconMotion.Kind.Glow);
            }
            stage.Hit(x, y, width, height, () => Choose(book), "《" + book.name + "》",
                $"{book.data.author_name}\n{LM.Get("culture_books_read")} {string.Format(LM.Get("culture_books_times"), book.data.times_read)}");
        }
        for (int cell = 0; cell < Cells; cell++)
        {
            if (_shelf != "" && cell > 0) break;
            string id = _shelf == "" ? LibrarySystem.Shelves[cell] : _shelf;
            float x = 30f + cell % 2 * 320f, y = boards[cell / 2] * 2f - 5f;
            stage.Label(x, y, ShelfName(id) + " " + (_shelf == "" ? shelves[cell].Count : shown.Count), IconOf(id));
            if (_shelf == "") stage.Hit(x, y, 120f, 26f, () => Pick(id), ShelfName(id));
        }
        DrawPicked(page, picked);
    }
}
