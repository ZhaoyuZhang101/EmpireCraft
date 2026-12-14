using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 旗帜与颜色(2026-12-13 照 Tasks/ui-mockups/full/e08)：左边大旗连三个小样，右边旗式、纹样、颜色三块格子，点哪个换哪个。
// 旗是模组按国生成的那一面(KingdomFlagSystem)，不是原版的底纹加纹章：原版旗除了原始部落哪儿都不挂了，改它看不见。
//   · 国家、帝国(OpenKingdom，原版"自定义王国"窗口改道到这里，见 KingdomCustomizeRedirectPatch)：
//     整面换一式；古代本文化旗另可换纹样、旗面三色；五德牙旗、三辰旗、龙旗换五德；再加地图颜色。
//   · 法理头衔等自己没有旗的(Open)：只改颜色，左边挂持有之国的旗看个样子。
public class MetaColorWindow : ShellWindow<MetaColorWindow>
{
    private const int PerRow = 4, PerPage = 8, Columns = 10;
    // 颜色卡里改哪一处：旗面三色(底、辅、点缀)与地图颜色
    private const int PartMap = 3;

    private static string _titleKey;
    private static Func<ColorLibrary> _library;
    private static Func<int> _get;
    private static Action<int> _set;
    // 可改旗的国；只看不改的(法理头衔的持有之国)
    private static Kingdom _realm;
    private static Func<Kingdom> _shown;
    // 打开时的样子，「还原」回到这里
    private static int _firstColor;
    private static (int shift, int virtue, long charge, int a, int b, int c)? _firstFlag;

    private int _stylePage, _chargePage, _part = PartMap;

    public static void Open(string titleKey, Func<ColorLibrary> library, Func<int> get, Action<int> set, Func<Kingdom> shown = null)
    {
        _titleKey = titleKey;
        _library = library;
        _get = get;
        _set = set;
        _realm = null;
        _shown = shown;
        _firstColor = get?.Invoke() ?? -1;
        _firstFlag = null;
        ScrollWindow.showWindow(nameof(MetaColorWindow));
    }

    // 国家的旗帜与颜色；不挂生成旗的(原始政体、部落、穿越政权)答 false，照旧用原版窗口
    public static bool OpenKingdom(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt() || KingdomFlagSystem.EditSpec(kingdom) == null) return false;
        Open(null, () => AssetManager.kingdom_colors_library, () => kingdom.data.color_id, index =>
        {
            if (kingdom.data == null || kingdom.isRekt()) return;
            kingdom.updateColor(AssetManager.kingdom_colors_library.list[index]);
            // 帝国的颜色就是核心王国的颜色
            Empire empire = kingdom.GetEmpire();
            if (empire != null && !empire.isRekt() && empire.CoreKingdom == kingdom) EmpireColorPatch.SyncFromCore(empire);
        });
        _realm = kingdom;
        _firstFlag = KingdomFlagSystem.EditState(kingdom);
        return true;
    }

    protected override void OnOpen()
    {
        FlagSpec spec = Spec;
        _stylePage = (spec?.Shift ?? 0) / PerPage;
        _chargePage = 0;
        if (spec != null)
            for (int i = 1; i < KingdomFlagSystem.ChargeCount; i++)
                if (KingdomFlagSystem.ChargeAt(spec, i) == spec.Charge) _chargePage = i / PerPage;
        _part = PartMap;
    }

    private static bool Ready => _library?.Invoke() != null && _get != null && _set != null;

    private static Kingdom Realm => _realm?.data == null || _realm.isRekt() ? null : _realm;

    private static FlagSpec Spec => Realm == null ? null : KingdomFlagSystem.EditSpec(Realm);

    // 左边挂谁的旗：可改的国，不然是只看的那一国
    private static Kingdom Flown
    {
        get
        {
            Kingdom kingdom = Realm ?? _shown?.Invoke();
            return kingdom?.data == null || kingdom.isRekt() ? null : kingdom;
        }
    }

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

    private static Color32 Rgb(int value) => new((byte)(value >> 16), (byte)(value >> 8), (byte)value, 255);

    protected override void DrawRail()
    {
        Kingdom flown = Flown;
        Sprite flag = flown == null ? null : KingdomFlagSystem.FlagPicture(flown);
        string name = Realm != null ? Realm.data.name : string.IsNullOrEmpty(_titleKey) ? LM.Get("MetaColorWindow Title") : LM.Get(_titleKey);
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Flag = flag, Icon = flag == null ? ShellArt.Icon("banners") : null, Nation = Cloth, Name = name,
            Line = Ready && _get() >= 0 ? $"{_get() + 1} / {_library().list.Count}" : "",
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
        FlagSpec spec = Spec;
        int kind = spec == null ? -1 : FlagForge.EditKind(spec);
        if (kind != 1 && _part != PartMap) _part = PartMap;
        string hex = ShellColors.Tag(Cloth);
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get("color_random"), false, Randomize) },
            ("brush", hex, ShellColors.Text, LM.Get("metaw_color")));

        Kingdom flown = Flown;
        Sprite whole = spec != null ? KingdomFlagSystem.Preview(spec, false) : flown == null ? null : KingdomFlagSystem.FlagPicture(flown);
        Sprite badge = spec != null ? KingdomFlagSystem.Preview(spec, true) : flown == null ? null : KingdomFlagSystem.BadgePicture(flown);
        Pane flag = page.WholeCard(0f, top, 548f, 684f, LM.Get("metaw_flag"), "flag", null, true);
        Pane field = flag.Cell(11f, 45f, 526f, 514f);
        if (whole != null)
        {
            // 整面旗 120×86；下面三个小样：整旗、圆徽、列表里那么小的圆徽
            field.Picture(whole, 43f, 99f, 440f, 316f);
            flag.Picture(whole, 96f, 584f, 120f, 86f);
            if (badge != null)
            {
                flag.Picture(badge, 262f, 586f, 80f, 80f);
                flag.Picture(badge, 388f, 610f, 32f, 32f);
            }
        }
        else
        {
            field.Fill(43f, 103f, 440f, 308f, Cloth);
            field.Outline(43f, 103f, 440f, 308f, ShellColors.Edge);
        }

        float at = top;
        if (spec != null)
        {
            DrawChoices(page.WholeCard(560f, at, 438f, 216f, LM.Get("metaw_style"), "list"), KingdomFlagSystem.StyleCount, _stylePage, to => _stylePage = to,
                index =>
                {
                    FlagSpec other = spec.Copy();
                    other.Shift = index;
                    other.Charge = -1;
                    other.A = other.B = other.C = -1;
                    return KingdomFlagSystem.Preview(other, false);
                },
                index => index == spec.Shift,
                index => Change(state =>
                {
                    // 整面换一式：上一式上改的纹样、颜色不带过来
                    state.shift = index;
                    state.charge = -1;
                    state.colorA = state.colorB = state.colorC = -1;
                }, true),
                index => $"{index + 1} / {KingdomFlagSystem.StyleCount}");
            at += 228f;
            if (kind == 1)
            {
                DrawChoices(page.WholeCard(560f, at, 438f, 216f, LM.Get("metaw_charge"), "seal"), KingdomFlagSystem.ChargeCount, _chargePage, to => _chargePage = to,
                    index =>
                    {
                        FlagSpec other = spec.Copy();
                        other.Charge = KingdomFlagSystem.ChargeAt(spec, index);
                        return KingdomFlagSystem.Preview(other, true);
                    },
                    index => KingdomFlagSystem.ChargeAt(spec, index) == spec.Charge,
                    index => Change(state => state.charge = KingdomFlagSystem.ChargeAt(spec, index)),
                    index => $"{index + 1} / {KingdomFlagSystem.ChargeCount}");
                at += 228f;
            }
            else if (kind == 2)
            {
                DrawChoices(page.WholeCard(560f, at, 438f, 132f, LM.Get("metaw_virtue"), "seal"), 5, 0, _ => { },
                    index =>
                    {
                        FlagSpec other = spec.Copy();
                        other.Virtue = index;
                        return KingdomFlagSystem.Preview(other, false);
                    },
                    index => index == spec.Virtue,
                    index => Change(state => state.virtue = index),
                    index => LM.Get("flag_virtue_" + index), 5);
                at += 144f;
            }
        }
        Pane colors = page.WholeCard(560f, at, 438f, 722f - at, LM.Get("metaw_color"), "brush",
            _part == PartMap && _get() >= 0 ? $"{_get() + 1} / {_library().list.Count}" : null);
        float from = 45f;
        if (kind == 1)
        {
            (string, bool, UnityAction) Part(int part, string key) => (LM.Get(key), _part == part, () =>
            {
                _part = part;
                Refresh();
            });
            colors.Chips(11f, 45f, Part(0, "metaw_part_field"), Part(1, "metaw_part_second"), Part(2, "metaw_part_third"), Part(PartMap, "metaw_part_map"));
            from = 83f;
        }
        if (_part == PartMap) DrawColors(colors, from);
        else DrawPalette(colors, from, spec);
    }

    // 一卡格子：每格一面试画出来的旗，点哪个换哪个
    private void DrawChoices(Pane card, int total, int page, Action<int> turn, Func<int, Sprite> picture, Func<int, bool> on, Action<int> pick,
        Func<int, string> tip, int perRow = PerRow)
    {
        int perPage = perRow == PerRow ? PerPage : perRow, pages = (total + perPage - 1) / perPage;
        page = Mathf.Clamp(page, 0, pages - 1);
        card.Pager(427f, 8f, page, pages, to =>
        {
            // 按住原版"批量"热键一次翻 5 页
            turn(HotkeyLibrary.many_mod.isHolding() ? Mathf.Clamp(page + (to - page) * 5, 0, pages - 1) : to);
            Refresh();
        });
        float wide = (416f - (perRow - 1) * 6f) / perRow;
        const float tall = 78f;
        for (int i = 0; i < perPage && page * perPage + i < total; i++)
        {
            int index = page * perPage + i;
            Pane cell = card.Cell(11f + i % perRow * (wide + 6f), 45f + i / perRow * (tall + 6f), wide, tall, on(index));
            Sprite sprite = picture(index);
            if (sprite != null) cell.Picture(sprite, 7f, 7f, wide - 14f, tall - 14f);
            cell.Hit(0f, 0f, wide, tall, () => pick(index), tip(index));
        }
    }

    // 地图颜色：原版色板任选一色
    private void DrawColors(Pane card, float from)
    {
        ColorLibrary library = _library();
        int count = library.list.Count, current = _get();
        const float gap = 5f;
        int rows = (count + Columns - 1) / Columns;
        float room = card.H - from - 9f, cellTall = Mathf.Clamp((room - (rows - 1) * gap) / rows, 30f, 72f);
        Pane list = card.Scroll(11f, from, 416f, room, rows * (cellTall + gap) - gap, "meta_colors");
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

    // 旗面三色：从本文化的旗色里挑
    private void DrawPalette(Pane card, float from, FlagSpec spec)
    {
        int[] pool = FlagForge.Palette(spec.Civ), now = FlagForge.DesignColours(spec);
        if (pool.Length == 0 || now == null) return;
        int part = _part, current = now[part];
        const int columns = 5;
        const float gap = 6f;
        int rows = (pool.Length + columns - 1) / columns;
        float room = card.H - from - 9f, wide = (416f - (columns - 1) * gap) / columns;
        float tall = Mathf.Clamp((room - (rows - 1) * gap) / rows, 30f, 64f);
        for (int i = 0; i < pool.Length; i++)
        {
            int value = pool[i];
            float x = 11f + i % columns * (wide + gap), y = from + i / columns * (tall + gap);
            Color32 color = Rgb(value);
            card.Fill(x, y, wide, tall, color);
            card.Outline(x, y, wide, tall, value == current ? ShellColors.Cream : ShellColors.Edge, value == current ? 3f : 2f);
            card.Hit(x, y, wide, tall, () => Change(state =>
            {
                if (part == 0) state.colorA = value;
                else if (part == 1) state.colorB = value;
                else state.colorC = value;
            }), ShellColors.Tag(color));
        }
    }

    private void Change(Action<Data.FlagState> change, bool restyled = false)
    {
        Kingdom realm = Realm;
        if (realm == null) return;
        KingdomFlagSystem.Edit(realm, change);
        if (restyled) _chargePage = 0;
        Refresh();
    }

    private void PickColor(int index)
    {
        if (index >= 0) _set?.Invoke(index);
        World.world.zone_calculator.dirtyAndClear();
        Refresh();
    }

    // 有旗的换一式旗，只有颜色的换一色
    private void Randomize()
    {
        if (!Ready) return;
        if (Realm == null)
        {
            PickColor(UnityEngine.Random.Range(0, _library().list.Count));
            return;
        }
        int shift = UnityEngine.Random.Range(0, KingdomFlagSystem.StyleCount);
        _stylePage = shift / PerPage;
        Change(state =>
        {
            state.shift = shift;
            state.charge = -1;
            state.colorA = state.colorB = state.colorC = -1;
        }, true);
    }

    private void Restore()
    {
        if (Realm != null && _firstFlag is { } first)
        {
            KingdomFlagSystem.Edit(Realm, state =>
            {
                state.shift = first.shift;
                state.virtue = first.virtue;
                state.charge = first.charge;
                state.colorA = first.a;
                state.colorB = first.b;
                state.colorC = first.c;
            });
        }
        OnOpen();
        PickColor(_firstColor);
    }
}
