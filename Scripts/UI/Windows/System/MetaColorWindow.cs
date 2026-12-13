using System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 旗帜与颜色(2026-12-13 照 Tasks/ui-mockups/full/e08)：左边大旗连三个小样，右边底纹、纹章、颜色三块格子，点哪个换哪个。
// 用于没有原版自定义窗口可借的对象(法理头衔等)；帝国直接借原版窗口，见 EmpireColorPatch。
public class MetaColorWindow : ShellWindow<MetaColorWindow>
{
    // 旗帜部分：不传则窗口只有颜色区
    public sealed class BannerSpec
    {
        public Func<Sprite> background;
        public Func<Sprite> icon;
        public Func<int> background_get;
        public Action<int> background_set;
        public Func<int> background_count;
        public Func<int> icon_get;
        public Action<int> icon_set;
        public Func<int> icon_count;
    }

    private const int PerRow = 4, PerPage = 8, Columns = 10;

    private static string _titleKey;
    private static Func<ColorLibrary> _library;
    private static Func<int> _get;
    private static Action<int> _set;
    private static BannerSpec _banner;
    // 打开时的样子，「还原」回到这里
    private static int _firstColor, _firstBackground, _firstIcon;

    private int _backgroundPage, _iconPage;

    public static void Open(string titleKey, Func<ColorLibrary> library, Func<int> get, Action<int> set,
        BannerSpec banner = null)
    {
        _titleKey = titleKey;
        _library = library;
        _get = get;
        _set = set;
        _banner = banner;
        _firstColor = get?.Invoke() ?? -1;
        _firstBackground = banner?.background_get?.Invoke() ?? 0;
        _firstIcon = banner?.icon_get?.Invoke() ?? 0;
        ScrollWindow.showWindow(nameof(MetaColorWindow));
    }

    protected override void OnOpen()
    {
        _backgroundPage = (_banner?.background_get?.Invoke() ?? 0) / PerPage;
        _iconPage = (_banner?.icon_get?.Invoke() ?? 0) / PerPage;
    }

    private static bool Ready => _library?.Invoke() != null && _get != null && _set != null;

    private static ColorAsset Current
    {
        get
        {
            ColorLibrary library = _library?.Invoke();
            int index = _get?.Invoke() ?? -1;
            return library != null && index >= 0 && index < library.list.Count ? library.list[index] : null;
        }
    }

    private static Color32 Cloth => Current == null ? ShellArt.DefaultNation : (Color32)Current.getColorMainSecond();

    protected override void DrawRail()
    {
        Color32 nation = Cloth;
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("banners"), Nation = nation, Name = string.IsNullOrEmpty(_titleKey) ? LM.Get("MetaColorWindow Title") : LM.Get(_titleKey),
            Line = Ready ? $"{_get() + 1} / {_library().list.Count}" : "",
            Foot = new global::System.Collections.Generic.List<(Sprite, string, UnityAction, string)>
            {
                (null, LM.Get("metaw_restore"), Restore, LM.Get("metaw_restore_tip"))
            }
        }, "flag", new[] { new RailNavItem { Id = "flag", Label = LM.Get("metaw_flag"), Icon = ShellArt.Icon("flag"), Open = Refresh } });
    }

    protected override void DrawPage(Pane page)
    {
        if (!Ready)
        {
            page.Empty("banners", LM.Get("label_none"));
            return;
        }
        ColorAsset color = Current;
        string hex = ShellColors.Tag(Cloth);
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get("color_random"), false, Randomize) },
            ("brush", hex, ShellColors.Text, LM.Get("metaw_color")));

        Pane flag = page.WholeCard(0f, top, 548f, 684f, LM.Get("metaw_flag"), "flag", null, true);
        Pane field = flag.Cell(11f, 45f, 526f, 514f);
        Sprite background = _banner?.background?.Invoke(), icon = _banner?.icon?.Invoke();
        DrawFlag(field, 43f, 37f, 440f, background, icon, color);
        DrawFlag(flag, 110f, 568f, 104f, background, icon, color);
        DrawFlag(flag, 256f, 588f, 64f, background, icon, color);
        DrawFlag(flag, 362f, 604f, 32f, background, icon, color);

        float at = top;
        if (_banner != null)
        {
            DrawDesigns(page.WholeCard(560f, at, 438f, 216f, LM.Get("banner_design"), "list"), _banner.background, _banner.background_get, _banner.background_set,
                _banner.background_count, _backgroundPage, to => _backgroundPage = to, true);
            at += 228f;
            DrawDesigns(page.WholeCard(560f, at, 438f, 216f, LM.Get("banner_emblem"), "seal"), _banner.icon, _banner.icon_get, _banner.icon_set,
                _banner.icon_count, _iconPage, to => _iconPage = to, false);
            at += 228f;
        }
        DrawColors(page.WholeCard(560f, at, 438f, 722f - at, LM.Get("metaw_color"), "brush", $"{_get() + 1} / {_library().list.Count}"));
    }

    // 一面旗：底纹染底色、纹章染纹章色；没有旗帜的只画一块色
    private static void DrawFlag(Pane pane, float x, float y, float size, Sprite background, Sprite icon, ColorAsset color)
    {
        if (_banner == null)
        {
            pane.Fill(x, y + size * 0.15f, size, size * 0.7f, Cloth);
            pane.Outline(x, y + size * 0.15f, size, size * 0.7f, ShellColors.Edge);
            return;
        }
        Tinted(pane, background, x, y, size, color?.getColorMainSecond() ?? Color.white);
        Tinted(pane, icon, x, y, size, color?.getColorBanner() ?? Color.white);
    }

    private static void Tinted(Pane pane, Sprite sprite, float x, float y, float size, Color tint)
    {
        if (sprite == null) return;
        Image image = pane.Picture(sprite, x, y, size, size);
        if (image != null) image.color = tint;
    }

    // 底纹、纹章的格子：第 i 种长什么样只能先换成它再取图，取完换回来(只动编号，不刷新地图)
    private void DrawDesigns(Pane card, Func<Sprite> fetch, Func<int> get, Action<int> set, Func<int> count, int page, Action<int> turn, bool cloth)
    {
        int total = count?.Invoke() ?? 0;
        if (total <= 0 || fetch == null || get == null || set == null)
        {
            card.Empty("banners", LM.Get("label_none"));
            return;
        }
        int current = get(), pages = (total + PerPage - 1) / PerPage;
        page = Mathf.Clamp(page, 0, pages - 1);
        card.Pager(427f, 8f, page, pages, to =>
        {
            // 按住原版"批量"热键一次翻 5 页
            turn(HotkeyLibrary.many_mod.isHolding() ? Mathf.Clamp(page + (to - page) * 5, 0, pages - 1) : to);
            Refresh();
        });
        const float wide = (416f - (PerRow - 1) * 6f) / PerRow, tall = 78f, size = 66f;
        ColorAsset color = Current;
        try
        {
            for (int i = 0; i < PerPage && page * PerPage + i < total; i++)
            {
                int index = page * PerPage + i;
                set(index);
                Sprite sprite = fetch();
                Pane cell = card.Cell(11f + i % PerRow * (wide + 6f), 45f + i / PerRow * (tall + 6f), wide, tall, index == current);
                Color tint = color == null ? Color.white : cloth ? color.getColorMainSecond() : color.getColorBanner();
                Tinted(cell, sprite, (wide - size) / 2f, (tall - size) / 2f, size, tint);
                cell.Hit(0f, 0f, wide, tall, () =>
                {
                    set(index);
                    Refresh();
                }, $"{index + 1} / {total}");
            }
        }
        finally
        {
            set(current);
        }
    }

    private void DrawColors(Pane card)
    {
        ColorLibrary library = _library();
        int count = library.list.Count, current = _get();
        const float gap = 5f;
        int rows = (count + Columns - 1) / Columns;
        float room = card.H - 54f, cellTall = Mathf.Clamp((room - (rows - 1) * gap) / rows, 30f, 72f);
        Pane list = card.Scroll(11f, 45f, 416f, room, rows * (cellTall + gap) - gap, "meta_colors");
        float wide = (list.W - (Columns - 1) * gap) / Columns;
        for (int i = 0; i < count; i++)
        {
            int index = i;
            ColorAsset color = library.getColorByIndex(i);
            if (color == null) continue;
            float x = i % Columns * (wide + gap), y = i / Columns * (cellTall + gap);
            Color32 cloth = color.getColorMainSecond(), edge = color.getColorBorderInsideAlpha32();
            edge.a = 255;
            list.Fill(x, y, wide, cellTall, cloth);
            list.Outline(x, y, wide, cellTall, i == current ? ShellColors.Cream : edge, i == current ? 3f : 2f);
            list.Hit(x, y, wide, cellTall, () => PickColor(index), $"{i + 1} / {count}", ShellColors.Tag(cloth));
        }
    }

    private void PickColor(int index)
    {
        if (index >= 0) _set?.Invoke(index);
        World.world.zone_calculator.dirtyAndClear();
        Refresh();
    }

    private void Randomize()
    {
        if (!Ready) return;
        if (_banner != null)
        {
            int backgrounds = _banner.background_count?.Invoke() ?? 0;
            int icons = _banner.icon_count?.Invoke() ?? 0;
            if (backgrounds > 0) _banner.background_set?.Invoke(UnityEngine.Random.Range(0, backgrounds));
            if (icons > 0) _banner.icon_set?.Invoke(UnityEngine.Random.Range(0, icons));
        }
        OnOpen();
        PickColor(UnityEngine.Random.Range(0, _library().list.Count));
    }

    private void Restore()
    {
        _banner?.background_set?.Invoke(_firstBackground);
        _banner?.icon_set?.Invoke(_firstIcon);
        OnOpen();
        PickColor(_firstColor);
    }
}
