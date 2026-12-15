using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 徽记窗口(参考稿 Tasks/ui-mockups/emblem-window.png)：原版同盟、宗族、文化、家族、语言、宗教、亚种七个"自定义"窗口并成一个版式，
// 各自改道到这里(见 EmblemRedirectPatch)。王国的在「旗帜与颜色」窗口(MetaColorWindow)，不在这里。
//   左边 → 大徽记(底纹、纹章、颜色合起来的样子)和三个小样
//   右边 → 底纹、纹章(家族是边框，亚种没有)、颜色三块格子，点哪个换哪个，立刻生效
// 徽记的数据就是原版的那三个编号，读写走原版的 MetaCustomizationAsset；这里只是换了个一眼看全的选法。
public class EmblemWindow : ShellWindow<EmblemWindow>
{
    private const int PerRow = 4, PerPage = 8, Columns = 10;

    private sealed class Kind
    {
        public MetaType Type;
        public string Vanilla, Label, Second = "emblem_icon";
        // 把这个对象放回原版的"当前选中"：原版的读写都认它
        public Action<NanoObject> Select;
        public Func<NanoObject, string> Name;
        public Func<NanoObject, int> Units;
        public Func<List<Sprite>> Backgrounds, Seconds;
        // 图只取一次：名录里每张卡片都要画徽记
        private List<Sprite> _firsts, _others;
        public List<Sprite> Firsts() => _firsts ??= Backgrounds();
        public List<Sprite> Others() => _others ??= Seconds();
        public bool Is(NanoObject target) => target != null && Match(target);
        public Func<NanoObject, bool> Match;
        // 这个对象眼下的底纹、纹章编号(画徽记用，不动原版的"当前选中")
        public Func<NanoObject, (int first, int second)> Ids;
        public Func<NanoObject, ColorAsset, bool> Recolor;
    }

    private static List<Sprite> Load(List<string> paths) => (paths ?? new List<string>()).Select(SpriteTextureLoader.getSprite).ToList();

    private static readonly Kind[] All =
    {
        new()
        {
            Type = MetaType.Alliance, Vanilla = "alliance_customize", Label = "registry_alliances", Match = target => target is Alliance, Recolor = (target, color) => ((Alliance)target).updateColor(color), Ids = target => { var d = ((Alliance)target).data; return (d.banner_background_id, d.banner_icon_id); },
            Select = target => SelectedMetas.selected_alliance = (Alliance)target, Name = target => ((Alliance)target).data.name, Units = target => ((Alliance)target).countKingdoms(),
            Backgrounds = () => World.world.alliances.getBackgroundsList().ToList(), Seconds = () => World.world.alliances.getIconsList().ToList()
        },
        new()
        {
            Type = MetaType.Clan, Vanilla = "clan_customize", Label = "registry_clans", Match = target => target is Clan, Recolor = (target, color) => ((Clan)target).updateColor(color), Ids = target => { var d = ((Clan)target).data; return (d.banner_background_id, d.banner_icon_id); },
            Select = target => SelectedMetas.selected_clan = (Clan)target, Name = target => ((Clan)target).data.name, Units = target => ((Clan)target).countUnits(),
            Backgrounds = () => Load(AssetManager.clan_banners_library.getCurrentAsset().backgrounds), Seconds = () => Load(AssetManager.clan_banners_library.getCurrentAsset().icons)
        },
        new()
        {
            Type = MetaType.Culture, Vanilla = "culture_customize", Label = "registry_cultures", Match = target => target is Culture, Recolor = (target, color) => ((Culture)target).updateColor(color), Ids = target => { var d = ((Culture)target).data; return (d.banner_decor_id, d.banner_element_id); },
            Select = target => SelectedMetas.selected_culture = (Culture)target, Name = target => ((Culture)target).data.name, Units = target => ((Culture)target).countUnits(),
            Backgrounds = () => Load(AssetManager.culture_banners_library.getCurrentAsset().backgrounds), Seconds = () => Load(AssetManager.culture_banners_library.getCurrentAsset().icons)
        },
        new()
        {
            Type = MetaType.Family, Vanilla = "family_customize", Label = "registry_families", Second = "emblem_frame", Match = target => target is Family, Recolor = (target, color) => ((Family)target).updateColor(color), Ids = target => { var d = ((Family)target).data; return (d.banner_background_id, d.banner_frame_id); },
            Select = target => SelectedMetas.selected_family = (Family)target, Name = target => ((Family)target).data.name, Units = target => ((Family)target).countUnits(),
            Backgrounds = () => Load(AssetManager.family_banners_library.getCurrentAsset().backgrounds), Seconds = () => Load(AssetManager.family_banners_library.getCurrentAsset().frames)
        },
        new()
        {
            Type = MetaType.Language, Vanilla = "language_customize", Label = "registry_languages", Match = target => target is Language, Recolor = (target, color) => ((Language)target).updateColor(color), Ids = target => { var d = ((Language)target).data; return (d.banner_background_id, d.banner_icon_id); },
            Select = target => SelectedMetas.selected_language = (Language)target, Name = target => ((Language)target).data.name, Units = target => ((Language)target).countUnits(),
            Backgrounds = () => Load(AssetManager.language_banners_library.getCurrentAsset().backgrounds), Seconds = () => Load(AssetManager.language_banners_library.getCurrentAsset().icons)
        },
        new()
        {
            Type = MetaType.Religion, Vanilla = "religion_customize", Label = "registry_religions", Match = target => target is Religion, Recolor = (target, color) => ((Religion)target).updateColor(color), Ids = target => { var d = ((Religion)target).data; return (d.banner_background_id, d.banner_icon_id); },
            Select = target => SelectedMetas.selected_religion = (Religion)target, Name = target => ((Religion)target).data.name, Units = target => ((Religion)target).countUnits(),
            Backgrounds = () => Load(AssetManager.religion_banners_library.getCurrentAsset().backgrounds), Seconds = () => Load(AssetManager.religion_banners_library.getCurrentAsset().icons)
        },
        new()
        {
            Type = MetaType.Subspecies, Vanilla = "subspecies_customize", Label = "registry_subspecies", Match = target => target is Subspecies, Recolor = (target, color) => ((Subspecies)target).updateColor(color), Ids = target => { var d = ((Subspecies)target).data; return (d.banner_background_id, 0); },
            Select = target => SelectedMetas.selected_subspecies = (Subspecies)target, Name = target => ((Subspecies)target).data.name, Units = target => ((Subspecies)target).countUnits(),
            Backgrounds = () => Load(AssetManager.subspecies_banners_library.getCurrentAsset().backgrounds), Seconds = () => new List<Sprite>()
        }
    };

    private static NanoObject _pending;
    // 打开时的样子，「还原」回到这里
    private static (int first, int second, int color) _origin;

    private NanoObject _target;
    private int _firstPage, _secondPage;

    private static Kind KindOf(NanoObject target) => target == null || target.isRekt() ? null : All.FirstOrDefault(kind => kind.Is(target));

    private static MetaCustomizationAsset Asset(Kind kind) => AssetManager.meta_customization_library.getAsset(kind.Type);

    public static bool CanOpen(NanoObject target) => KindOf(target) != null;

    public static bool Open(NanoObject target)
    {
        Kind kind = KindOf(target);
        if (kind == null) return false;
        _pending = target;
        kind.Select(target);
        MetaCustomizationAsset asset = Asset(kind);
        _origin = (asset.option_1_editable ? asset.option_1_get() : 0, asset.option_2_editable ? asset.option_2_get() : 0, asset.color_get());
        ScrollWindow.showWindow(nameof(EmblemWindow));
        return true;
    }

    // 原版"自定义"窗口的 id → 此刻原版选中的那个对象
    public static NanoObject SelectedOf(string vanilla) => vanilla switch
    {
        "alliance_customize" => SelectedMetas.selected_alliance,
        "clan_customize" => SelectedMetas.selected_clan,
        "culture_customize" => SelectedMetas.selected_culture,
        "family_customize" => SelectedMetas.selected_family,
        "language_customize" => SelectedMetas.selected_language,
        "religion_customize" => SelectedMetas.selected_religion,
        "subspecies_customize" => SelectedMetas.selected_subspecies,
        _ => null
    };

    protected override void OnOpen()
    {
        if (!ReferenceEquals(_target, _pending)) _firstPage = _secondPage = 0;
        _target = _pending;
    }

    // ───────── 画一枚徽记(名录等别处也用) ─────────
    // 底纹染副色、纹章染徽色(家族的边框不染)，和原版旗的配法一致。对象不是这七类时答 false，什么也不画
    public static bool Draw(Pane pane, NanoObject target, float x, float y, float size)
    {
        Kind kind = KindOf(target);
        if (kind == null) return false;
        try
        {
            MetaCustomizationAsset asset = Asset(kind);
            (int first, int second) = kind.Ids(target);
            Paint(pane, x, y, size, target.getColor(), asset.option_1_editable ? Pick(kind.Firsts(), first) : null,
                asset.option_2_editable ? Pick(kind.Others(), second) : null, asset.option_2_color_editable);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static Sprite Pick(List<Sprite> sprites, int index) => sprites == null || sprites.Count == 0 ? null : sprites[Mathf.Clamp(index, 0, sprites.Count - 1)];

    private static void Paint(Pane pane, float x, float y, float size, ColorAsset color, Sprite first, Sprite second, bool tintSecond)
    {
        float edge = Mathf.Max(2f, size / 26f);
        pane.Fill(x, y, size, size, ShellColors.CardEdge);
        pane.Fill(x + edge, y + edge, size - 2f * edge, size - 2f * edge, color == null ? ShellColors.Blank : (Color32)color.getColorMain());
        float inner = size - 2f * edge;
        if (first != null)
        {
            Image image = pane.Picture(first, x + edge, y + edge, inner, inner);
            if (color != null) image.color = color.getColorMainSecond();
        }
        if (second != null)
        {
            Image image = pane.Picture(second, x + edge, y + edge, inner, inner);
            if (color != null && tintSecond) image.color = color.getColorBanner();
        }
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Kind kind = KindOf(_target);
        var head = new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("seal"), Nation = kind == null || _target.getColor() == null ? ShellArt.DefaultNation : (Color32)_target.getColor().getColorMain(),
            Name = kind == null ? LM.Get("EmblemWindow Title") : kind.Name(_target),
            Line = kind == null ? null : $"{LM.Get(kind.Label)} · {kind.Units(_target)}",
            Foot = new List<(Sprite, string, UnityAction, string)>()
        };
        if (kind != null)
        {
            head.Foot.Add((ShellArt.Icon("compass"), LM.Get("emblem_random"), Randomize, LM.Get("emblem_random_tip")));
            head.Foot.Add((ShellArt.Icon("calendar"), LM.Get("emblem_restore"), Restore, LM.Get("emblem_restore_tip")));
            head.Foot.Add((ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => EmblemRedirectPatch.OpenVanilla(kind.Vanilla), null));
        }
        Shell.DrawRail(head, "emblem", new[] { new RailNavItem { Id = "emblem", Label = LM.Get("EmblemWindow Title"), Icon = ShellArt.Icon("seal"), Open = () => { } } });
    }

    // ───────── 改 ─────────
    private void Apply(int? first, int? second, int? color)
    {
        Kind kind = KindOf(_target);
        if (kind == null) return;
        kind.Select(_target);
        MetaCustomizationAsset asset = Asset(kind);
        if (first.HasValue && asset.option_1_editable) asset.option_1_set(Mathf.Clamp(first.Value, 0, Mathf.Max(0, asset.option_1_count() - 1)));
        if (second.HasValue && asset.option_2_editable) asset.option_2_set(Mathf.Clamp(second.Value, 0, Mathf.Max(0, asset.option_2_count() - 1)));
        if (color.HasValue && asset.color_editable)
        {
            List<ColorAsset> colors = asset.color_library().list;
            if (colors.Count > 0 && kind.Recolor(_target, colors[Mathf.Clamp(color.Value, 0, colors.Count - 1)])) asset.on_new_color?.Invoke();
        }
        Refresh();
    }

    private void Randomize()
    {
        Kind kind = KindOf(_target);
        if (kind == null) return;
        kind.Select(_target);
        MetaCustomizationAsset asset = Asset(kind);
        Apply(asset.option_1_editable ? UnityEngine.Random.Range(0, Mathf.Max(1, asset.option_1_count())) : (int?)null,
            asset.option_2_editable ? UnityEngine.Random.Range(0, Mathf.Max(1, asset.option_2_count())) : (int?)null,
            asset.color_editable ? UnityEngine.Random.Range(0, Mathf.Max(1, asset.color_library().list.Count)) : (int?)null);
    }

    private void Restore() => Apply(_origin.first, _origin.second, _origin.color);

    // ───────── 页面 ─────────
    protected override void DrawPage(Pane page)
    {
        Kind kind = KindOf(_target);
        if (kind == null)
        {
            page.Card(0f, 0f, page.W, page.H).Empty("seal", LM.Get("label_none"));
            return;
        }
        kind.Select(_target);
        MetaCustomizationAsset asset = Asset(kind);
        ColorAsset color = _target.getColor();
        List<Sprite> firsts = asset.option_1_editable ? kind.Firsts() : new List<Sprite>(), seconds = asset.option_2_editable ? kind.Others() : new List<Sprite>();
        int first = asset.option_1_editable ? asset.option_1_get() : 0, second = asset.option_2_editable ? asset.option_2_get() : 0, tone = asset.color_get();
        Sprite firstSprite = Pick(firsts, first), secondSprite = Pick(seconds, second);
        string hex = color == null ? "" : "#" + ColorUtility.ToHtmlStringRGB(color.getColorMain());
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(), ("title", string.Format(LM.Get("emblem_map_color"), hex), ShellColors.Text, LM.Get("emblem_map_color_tip")));

        const float side = 440f;
        float tall = page.H - top, wide = page.W - side - 8f;
        Pane show = page.Card(0f, top, wide, tall, LM.Get("EmblemWindow Title"), "seal", null, true);
        const float samples = 86f;
        float stage = show.H - samples - 6f, big = Mathf.Min(260f, Mathf.Min(show.W, stage) - 24f);
        show.Fill(0f, 0f, show.W, stage, ShellColors.Cell);
        Paint(show, (show.W - big) / 2f, (stage - big) / 2f, big, color, firstSprite, secondSprite, asset.option_2_color_editable);
        float third = (show.W - 12f) / 3f, at = stage + 6f;
        string name = kind.Name(_target);
        Pane large = show.Cell(0f, at, third, samples);
        Paint(large, 10f, 8f, 48f, color, firstSprite, secondSprite, asset.option_2_color_editable);
        large.Text(name, 64f, 8f, third - 70f, 48f, ShellColors.Text, 16f);
        large.Text(LM.Get("RegistryWindow Title"), 0f, samples - 24f, third, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        Pane small = show.Cell(third + 6f, at, third, samples);
        Paint(small, 14f, 18f, 28f, color, firstSprite, secondSprite, asset.option_2_color_editable);
        small.Text(name, 48f, 12f, third - 54f, 40f, ShellColors.Text, 15f);
        small.Text(LM.Get("emblem_used_small"), 0f, samples - 24f, third, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        Pane layer = show.Cell(2f * (third + 6f), at, third, samples);
        layer.Fill((third - 64f) / 2f, 12f, 64f, 40f, ShellColors.CardEdge);
        layer.Fill((third - 60f) / 2f, 14f, 60f, 36f, color == null ? ShellColors.Blank : (Color32)color.getColorMain());
        layer.Text(LM.Get("emblem_used_layer"), 0f, samples - 24f, third, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);

        // 右边：底纹、纹章、颜色；没有的那块不画，余下的往上顶
        float x = page.W - side, y = top;
        const float grid = 224f;
        if (asset.option_1_editable && firsts.Count > 0)
        {
            DrawGrid(page.Card(x, y, side, grid, LM.Get("emblem_background"), "list", $"{first + 1} / {firsts.Count}"), firsts, first, ref _firstPage, null, color?.getColorMainSecond(),
                index => Apply(index, null, null), turn => _firstPage = turn);
            y += grid + 8f;
        }
        if (asset.option_2_editable && seconds.Count > 0)
        {
            DrawGrid(page.Card(x, y, side, grid, LM.Get(kind.Second), "seal", $"{second + 1} / {seconds.Count}"), seconds, second, ref _secondPage, firstSprite == null ? null : color,
                asset.option_2_color_editable ? color?.getColorBanner() : null, index => Apply(null, index, null), turn => _secondPage = turn);
            y += grid + 8f;
        }
        if (asset.color_editable)
        {
            List<ColorAsset> colors = asset.color_library().list;
            Pane card = page.Card(x, y, side, page.H - y, LM.Get("emblem_color"), "brush", $"{tone + 1} / {colors.Count}");
            int rows = (colors.Count + Columns - 1) / Columns;
            float cell = (card.W - 8f - 4f * (Columns - 1)) / Columns, high = Mathf.Min(cell, 36f);
            Pane list = card.Scroll(0f, 0f, card.W, card.H, rows * (high + 4f), "emblem:colors");
            for (int i = 0; i < colors.Count; i++)
            {
                int index = i;
                float cx = i % Columns * (cell + 4f), cy = i / Columns * (high + 4f);
                list.Fill(cx, cy, cell, high, i == tone ? ShellColors.Gold : ShellColors.CardEdge);
                float rim = i == tone ? 3f : 2f;
                list.Fill(cx + rim, cy + rim, cell - 2f * rim, high - 2f * rim, (Color32)colors[i].getColorMain());
                list.Hit(cx, cy, cell, high, () => Apply(null, null, index));
            }
        }
    }

    // 一块格子：一页八个，选中的描金；翻页不改选中
    private void DrawGrid(Pane card, List<Sprite> sprites, int chosen, ref int pageIndex, ColorAsset under, Color? tint, Action<int> pick, Action<int> turnTo)
    {
        int pages = (sprites.Count + PerPage - 1) / PerPage;
        pageIndex = Mathf.Clamp(pageIndex, 0, pages - 1);
        float room = card.H - 30f, wide = (card.W - 6f * (PerRow - 1)) / PerRow, tall = (room - 6f) / 2f, size = Mathf.Min(wide, tall) - 12f;
        for (int i = 0; i < PerPage && pageIndex * PerPage + i < sprites.Count; i++)
        {
            int index = pageIndex * PerPage + i;
            Pane cell = card.Cell(i % PerRow * (wide + 6f), i / PerRow * (tall + 6f), wide, tall, index == chosen);
            float sx = (wide - size) / 2f, sy = (tall - size) / 2f;
            if (under != null) cell.Fill(sx, sy, size, size, (Color32)under.getColorMain());
            Image image = cell.Picture(sprites[index], sx, sy, size, size);
            if (tint.HasValue) image.color = tint.Value;
            cell.Hit(0f, 0f, wide, tall, () => pick(index));
        }
        card.Pager(card.W, card.H - 26f, pageIndex, pages, turn =>
        {
            turnTo(turn);
            Refresh();
        });
    }
}
