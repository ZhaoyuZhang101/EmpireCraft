using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 书库·翻阅：一部书摊开来读，多卷的左边列卷目。没有正文的书是一页题记(见 LibrarySystem.VolumesOf)
public partial class CultureBooksWindow
{
    private bool _reading;
    private int _volume, _leaf;

    private void OpenBook(Book book)
    {
        _selected = book.id;
        _volume = _leaf = 0;
        _reading = true;
        Refresh();
    }

    private void DrawReader(Pane page, Book book)
    {
        List<BookExtension.BookVolume> volumes = LibrarySystem.VolumesOf(book);
        _volume = Mathf.Clamp(_volume, 0, volumes.Count - 1);
        BookExtension.BookVolume volume = volumes[_volume];
        page.Button("‹ " + LM.Get("library_back"), 0f, 0f, 110f, 30f, () =>
        {
            _reading = false;
            Refresh();
        }, true);
        page.Text("《" + book.name + "》", 122f, 0f, 420f, 30f, ShellColors.Gold, 19f);
        float right = page.W;
        if (book.Peek()?.ai == true) right -= ScribeDesk.Mark(page, right, 3f) + 10f;
        string byline = string.Format(LM.Get("library_byline"), book.data.author_name, Place(book));
        float wide = Mathf.Min(right - 560f, Pane.TextWidth(byline, 15f) + 4f);
        page.Text(byline, right - wide, 0f, wide, 30f, ShellColors.Muted, 15f, TextAnchor.MiddleRight);

        const float foot = 38f, side = 226f;
        float left = 0f, height = page.H - Top - foot;
        if (volumes.Count > 1)
        {
            left = side + 8f;
            DrawVolumes(page.Card(0f, Top, side, page.H - Top, LM.Get("library_volumes"), "bamboo", volumes.Count.ToString()), book, volumes, _volume);
        }
        float width = page.W - left;
        string spine = volumes.Count > 1 ? book.name + string.Format(LM.Get("library_volume"), LineageTree.Numeral(_volume + 1)) : book.name;
        int pages = page.Draw(left, Top, width, height, volume.title, volume.text, _leaf, Leaf, spine, "library:" + book.id + ":" + _volume);
        _leaf = Mathf.Clamp(_leaf, 0, pages - 1);
        float y = page.H - 32f;
        page.Pager(left + width / 2f + 50f, y + 3f, _leaf, pages, Leaf);
        if (_volume > 0) page.Button("‹ " + LM.Get("library_previous"), left, y, 100f, 32f, () => Volume(-1), true);
        if (_volume < volumes.Count - 1) page.Button(LM.Get("library_next") + " ›", left + 108f, y, 100f, 32f, () => Volume(1), true);
        bool export = book.Peek()?.volumes != null;
        if (export)
            page.Button(LM.Get("scribe_export"), page.W - 92f, y, 92f, 32f, () => ScribeDesk.Export(book.name,
                string.Join("\n\n", volumes.ConvertAll(item => item.title + "\n\n" + item.text)),
                () => BookEpub.Build(book, !BookPage.Across && VerticalLayout.Suits(volume.text))), true, true, LM.Get("scribe_export"), LM.Get("scribe_export_tip"));
        // 汉字多的书可换竖排、横排
        if (VerticalLayout.Suits(volume.text)) BookPage.LayoutChips(page, page.W - (export ? 100f : 0f) - 93f, y + 1f, Refresh);
    }

    private void Leaf(int to)
    {
        _leaf = to;
        Refresh();
    }

    private void Volume(int by)
    {
        _volume += by;
        _leaf = 0;
        Refresh();
    }
}
