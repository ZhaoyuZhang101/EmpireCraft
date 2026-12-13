using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 地图字体(参考稿 Tasks/ui-mockups/full/e05.png)：地图上大号国名用什么字。
//   · 左栏：主字体、兜底字体(主字体缺字时用)两页，重新扫描；
//   · 中间：一款字体一格，字样就用那款字写，点一下选用；
//   · 右边：天下几个大国的国名照现在的设置写出来看，下面是华夏国号用篆书的开关与两种字体现在是哪款
public class TerritoryFontWindow : ShellWindow<TerritoryFontWindow>
{
    private const string Primary = "primary", Fallback = "fallback";
    private const int PerPage = 9;
    private const float Side = 446f, Gap = 8f;

    private string _page = Primary, _search = "";
    private int _turn;

    protected override void OnOpen()
    {
        _page = Primary;
        _search = "";
        _turn = 0;
    }

    private UnityAction Then(Action action) => () =>
    {
        action();
        Refresh();
    };

    private static string NameOf(string font) => font == TerritoryFontSettings.Game ? LM.Get("territory_font_game")
        : BundledTerritoryFonts.DisplayName(font) ?? LM.Get("territory_font_game");

    private static string PrimaryName => NameOf(TerritoryFontSettings.Choice == TerritoryFontSettings.Game ? TerritoryFontSettings.Game : TerritoryFontSettings.ResolveFontName());

    private static string FallbackName => TerritoryFontSettings.FallbackChoice == TerritoryFontSettings.FallbackClerical
        ? LM.Get("territory_font_fallback_clerical") : NameOf(TerritoryFontSettings.FallbackChoice);

    protected override void DrawRail()
    {
        RailNavItem Page(string id, string label, string icon) => new()
        {
            Id = id, Label = LM.Get(label), Icon = ShellArt.Icon(icon), Open = Then(() =>
            {
                _page = id;
                _turn = 0;
            })
        };
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("calligraphy"), Nation = ShellArt.DefaultNation, Name = LM.Get("territory_font_window_title"), Line = PrimaryName,
            Title = LM.Get("territory_font_window_title"), Facts = LM.Get("territory_font_hint"),
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (null, LM.Get("territory_font_rescan"), Then(TerritoryFontSettings.Rescan), LM.Get("territory_font_seal_install_hint"))
            }
        }, _page, new[] { Page(Primary, "territory_font_nav_primary", "calligraphy"), Page(Fallback, "territory_font_nav_fallback", "list") });
    }

    protected override void DrawPage(Pane page)
    {
        bool primary = _page == Primary;
        string choice = primary ? TerritoryFontSettings.Choice : TerritoryFontSettings.FallbackChoice;
        (string key, string value)[] modes = primary
            ? new[] { ("territory_font_auto", TerritoryFontSettings.Auto), ("territory_font_game", TerritoryFontSettings.Game) }
            : new[] { ("territory_font_fallback_clerical", TerritoryFontSettings.FallbackClerical), ("territory_font_game", TerritoryFontSettings.Game) };
        (string, bool, UnityAction)[] chips = modes.Select(mode => (LM.Get(mode.key), choice == mode.value, Then(() => Choose(mode.value)))).ToArray();
        float top = RealmShell.Head(page, chips, ("calligraphy", primary ? PrimaryName : FallbackName, ShellColors.Gold, LM.Get(primary ? "territory_font_nav_primary" : "territory_font_nav_fallback")));
        page.Search(chips.Sum(chip => Pane.TextWidth(chip.Item1, 15f) + 31f) + 4f, 0f, 220f, _search, LM.Get("territory_font_search"), text => Then(() =>
        {
            _search = text;
            _turn = 0;
        })());

        List<(string name, string styleKey)> fonts = TerritoryFontSettings.TraditionalFonts().Select(item => (item.name, item.styleKey))
            .Concat(TerritoryFontSettings.OtherFonts().Select(name => (name, "territory_font_style_other")))
            .Where(item => _search.Length == 0 || (BundledTerritoryFonts.DisplayName(item.Item1) + " " + item.Item1 + " " + LM.Get(item.Item2))
                .IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        int pages = Mathf.Max(1, (fonts.Count + PerPage - 1) / PerPage);
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        Pane list = page.Card(0f, top, page.W - Side - Gap, page.H - top, LM.Get("territory_font_window_title"), "calligraphy");
        float turner = list.Pager(list.W, -38f, _turn, pages, turn => Then(() => _turn = turn)());
        list.Text(fonts.Count.ToString(), list.W - turner - 70f, -38f, 60f, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        if (fonts.Count == 0) list.Empty("calligraphy", LM.Get("territory_font_no_results"));
        const float gap = 6f;
        float width = (list.W - 2f * gap) / 3f, height = (list.H - 2f * gap) / 3f;
        for (int i = 0; i < PerPage && _turn * PerPage + i < fonts.Count; i++)
        {
            (string name, string styleKey) = fonts[_turn * PerPage + i];
            bool on = choice == name;
            Pane cell = list.Cell(i % 3 * (width + gap), i / 3 * (height + gap), width, height, on);
            DrawSample(cell, LM.Get("territory_font_preview"), name, 6f, 10f, width - 12f, height - 66f, on ? ShellColors.Gold : ShellColors.Text);
            cell.Text(BundledTerritoryFonts.DisplayName(name), 6f, height - 50f, width - 12f, 22f, on ? ShellColors.Gold : ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            cell.Text(LM.Get(styleKey), 6f, height - 27f, width - 12f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, height, Then(() => Choose(name)), BundledTerritoryFonts.DisplayName(name), LM.Get(on ? "territory_font_selected" : "territory_font_pick"));
        }

        float bottom = 54f + 3f * 36f + (BundledTerritoryFonts.Available ? 0f : 30f), left = page.W - Side;
        DrawNames(page.Card(left, top, Side, page.H - top - bottom - Gap, LM.Get("territory_font_on_map"), "title", null, true));
        Pane use = page.Card(left, page.H - bottom, Side, bottom, LM.Get("territory_font_use"), "brush");
        use.Line(0f, 0f, use.W, "calligraphy", LM.Get("territory_font_nav_primary"), PrimaryName, ShellColors.Gold);
        use.Line(0f, 36f, use.W, "list", LM.Get("territory_font_nav_fallback"), FallbackName, ShellColors.Gold);
        // 华夏国号用大篆(不带后缀)
        bool seal = TerritoryFontSettings.SealHuaxiaNames;
        string tip = LM.Get(seal ? "territory_font_seal_huaxia_on" : "territory_font_seal_huaxia_off");
        use.Line(0f, 72f, use.W - 60f, "seal", LM.Get("territory_font_seal"), null);
        use.Toggle(use.W - 46f, 75f, seal, Then(() => TerritoryFontSettings.SealHuaxiaNames = !seal), LM.Get("territory_font_seal"), tip);
        if (!BundledTerritoryFonts.Available) use.Text(LM.Get("territory_font_seal_missing"), 0f, 106f, use.W, 26f, ShellColors.Red, 14f);
    }

    // 天下几个大国的国名，底色是各自的国旗色；还没有世界时写一句样字
    private static void DrawNames(Pane card)
    {
        const int rows = 5;
        string font = TerritoryFontSettings.Choice == TerritoryFontSettings.Game ? null : TerritoryFontSettings.ResolveFontName();
        List<Kingdom> realms = World.world?.kingdoms?.list?.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.cities?.Count > 0)
            .OrderByDescending(kingdom => kingdom.cities.Count).Take(rows).ToList() ?? new List<Kingdom>();
        if (realms.Count == 0)
        {
            DrawSample(card, LM.Get("territory_font_preview"), font, 0f, 0f, card.W, card.H, ShellColors.Cream);
            return;
        }
        float height = (card.H - (realms.Count - 1) * 6f) / realms.Count;
        for (int i = 0; i < realms.Count; i++)
        {
            Pane band = card.Cell(0f, i * (height + 6f), card.W, height);
            Color32 nation = ShellArt.Nation(realms[i]);
            band.Fade(2f, 2f, card.W - 4f, height - 4f, ShellColors.Shade(nation, 0.85f), ShellColors.Shade(nation, 0.4f));
            DrawSample(band, realms[i].GetKingdomName(), font, 10f, 4f, card.W - 20f, height - 8f, ShellColors.Cream);
        }
    }

    private void Choose(string choice)
    {
        if (_page == Fallback) TerritoryFontSettings.FallbackChoice = choice;
        else TerritoryFontSettings.Choice = choice;
    }

    // ───────── 字样 ─────────
    // 用某款字体写一行字，尽量写满那一块；name 为空用游戏字体。缺字或画不出来的用兜底的隶书
    private static void DrawSample(Pane pane, string text, string name, float x, float y, float width, float height, Color32 color)
    {
        Pane holder = pane.Sub(x, y, width, height, "Sample");
        // 外壳里的 Text 都换成像素字(见 ShellTextPatch)，只有输入框里的不换：挂一个不启用的输入框，字样才是它本来的字体
        holder.Object.SetActive(false);
        holder.Object.AddComponent<InputField>().enabled = false;
        var label = new GameObject("Text", typeof(RectTransform)).AddComponent<Text>();
        label.transform.SetParent(holder.Rect, false);
        Font font = name == null ? LocalizedTextManager.current_font : TerritoryLabelRenderer.GetOsFont(name);
        string shown = text;
        BundledFont bundled = BundledTerritoryFonts.Of(font);
        // 繁体篆书先把字样转成繁体
        bool usable = name == null || (bundled != null ? bundled.TryAdapt(text, false, out shown)
            : font != null && text.Where(letter => !char.IsWhiteSpace(letter)).All(font.HasCharacter));
        if (name != null && !(usable && TerritoryLabelRenderer.CanRender(font, shown, false)))
        {
            Font clerical = TerritoryLabelRenderer.ClericalFallback(text, false, out string fallback);
            shown = clerical != null ? fallback : text;
            font = clerical != null ? clerical : LocalizedTextManager.current_font;
        }
        int wide = Mathf.Max(1, shown.Sum(letter => letter >= 0x2E80 ? 10 : 6));
        float size = Mathf.Min(height * 0.72f, width * 0.94f * 10f / wide) * Pane.K;
        label.font = font;
        label.text = shown;
        label.color = color;
        label.alignment = TextAnchor.MiddleCenter;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.resizeTextForBestFit = false;
        label.supportRichText = false;
        label.raycastTarget = false;
        // 字形包字体不认字号(设了每次排版都报警告)：字号设 0，按参考字号排好的字形整体缩放；系统字体放大一倍排再缩，边上不糊
        bool baked = BundledTerritoryFonts.BakedOf(font) != null;
        label.fontSize = baked ? 0 : Mathf.Max(1, Mathf.RoundToInt(size * 2f));
        RectTransform rect = label.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(width, height) * Pane.K;
        rect.localScale = Vector3.one * (baked ? size / BakedGlyphFont.ReferenceSize : 0.5f);
        holder.Object.SetActive(true);
    }
}
