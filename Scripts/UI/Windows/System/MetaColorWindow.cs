using System;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 旗帜与颜色(2026-12-13 照 Tasks/ui-mockups/full/e08)：左边大旗连三个小样，右边旗式、纹样、颜色三块格子，点哪个换哪个；
// 国家另有「国号」一页(改国名，旗上的字跟着走)与「沿革」一页(列挂过的每一面旗)。
// 国旗分「照规则」「自制」两档，自制一档见 MetaColorWindow.Maker.cs。
// 旗是模组按国生成的那一面(KingdomFlagSystem)，不是原版的底纹加纹章：原版旗除了原始部落哪儿都不挂了，改它看不见。
//   · 国家、帝国(OpenKingdom，原版"自定义王国"窗口改道到这里，见 KingdomCustomizeRedirectPatch)：
//     整面换一式；古代本文化旗另可换纹样、旗面三色；五德牙旗、三辰旗、龙旗换五德；再加地图颜色。
//   · 法理头衔等自己没有旗的(Open)：只改颜色，左边挂持有之国的旗看个样子。
public partial class MetaColorWindow : ShellWindow<MetaColorWindow>
{
    private const int PerRow = 4, PerPage = 8, Columns = 10;
    // 颜色卡里改哪一处：旗面三色(底、辅、点缀)、镶边、地图颜色
    private const int PartTrim = 3, PartMap = 4;

    private static string _titleKey;
    private static Func<ColorLibrary> _library;
    private static Func<int> _get;
    private static Action<int> _set;
    // 可改旗的国；只看不改的(法理头衔的持有之国)
    private static Kingdom _realm;
    private static Func<Kingdom> _shown;
    // 打开时的样子，「还原」回到这里
    private static int _firstColor;
    private static (int shift, int virtue, long charge, int a, int b, int c, int d, Data.FlagDesign custom, bool plain)? _firstFlag;

    private int _stylePage, _chargePage, _part = PartMap;
    private string _tab = "flag";

    public static void Open(string titleKey, Func<ColorLibrary> library, Func<int> get, Action<int> set, Func<Kingdom> shown = null) => Show(titleKey, library, get, set, shown, null);

    // 改的是哪一国要在开窗之前记好：没有别的窗口开着时，showWindow 当场就画，晚了就认不出国家，旗和「自制」都不出来
    private static void Show(string titleKey, Func<ColorLibrary> library, Func<int> get, Action<int> set, Func<Kingdom> shown, Kingdom realm)
    {
        _titleKey = titleKey;
        _library = library;
        _get = get;
        _set = set;
        _realm = realm;
        _shown = shown;
        _firstColor = get?.Invoke() ?? -1;
        _firstFlag = realm == null ? null : KingdomFlagSystem.EditState(realm);
        ScrollWindow.showWindow(nameof(MetaColorWindow));
    }

    public static bool CanEdit(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && KingdomFlagSystem.EditSpec(kingdom) != null;

    // 国家的旗帜与颜色；不挂生成旗的(原始政体、部落、穿越政权)答 false，照旧用原版窗口
    public static bool OpenKingdom(Kingdom kingdom)
    {
        if (!CanEdit(kingdom)) return false;
        Show(null, () => AssetManager.kingdom_colors_library, () => kingdom.data.color_id, index =>
        {
            if (kingdom.data == null || kingdom.isRekt()) return;
            kingdom.updateColor(AssetManager.kingdom_colors_library.list[index]);
            // 帝国的颜色就是核心王国的颜色
            Empire empire = kingdom.GetEmpire();
            if (empire != null && !empire.isRekt() && empire.CoreKingdom == kingdom) EmpireColorPatch.SyncFromCore(empire);
        }, null, kingdom);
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
        _tab = "flag";
        OpenMaker();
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
        }, _tab, Realm == null
            ? new[] { Nav("flag", "metaw_flag", "flag") }
            : new[] { Nav("flag", "metaw_flag", "flag"), Nav("name", "metaw_name", "calligraphy"), Nav("history", "metaw_history", "tablet") });
    }

    private RailNavItem Nav(string id, string key, string icon) => new()
    {
        Id = id, Label = LM.Get(key), Icon = ShellArt.Icon(icon), Open = () =>
        {
            _tab = id;
            Refresh();
        }
    };

    protected override void DrawPage(Pane page)
    {
        if (!Ready)
        {
            page.Empty("banners", LM.Get("label_none"));
            return;
        }
        if (_tab == "history" && Realm != null)
        {
            DrawHistory(page);
            return;
        }
        if (_tab == "name" && Realm != null)
        {
            DrawNaming(page);
            return;
        }
        FlagSpec spec = Spec;
        if (spec?.Custom != null)
        {
            DrawMaker(page, spec);
            return;
        }
        int kind = spec == null ? -1 : FlagForge.EditKind(spec);
        int[] now = kind == 1 ? FlagForge.DesignColours(spec) : null;
        bool trimmed = now != null && now[PartTrim] >= 0;
        if (now == null || _part == PartTrim && !trimmed) _part = PartMap;
        string hex = ShellColors.Tag(Cloth);
        (string, bool, UnityAction) random = (LM.Get("color_random"), false, Randomize);
        float top = RealmShell.Head(page, spec == null ? new[] { random } : new[] { (LM.Get("flagmk_rule"), true, (UnityAction)null), (LM.Get("flagmk_own"), false, StartMaker), random },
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
                    other.A = other.B = other.C = other.D = -1;
                    return KingdomFlagSystem.Preview(other, false);
                },
                index => index == spec.Shift,
                index => Change(state =>
                {
                    // 整面换一式：上一式上改的纹样、颜色不带过来
                    state.shift = index;
                    state.charge = -1;
                    state.colorA = state.colorB = state.colorC = state.colorD = -1;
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
            // 这面旗上没有镶边的不给「镶边」一档
            if (trimmed)
                colors.Chips(11f, 45f, Part(0, "metaw_part_field"), Part(1, "metaw_part_second"), Part(2, "metaw_part_third"),
                    Part(PartTrim, "metaw_part_trim"), Part(PartMap, "metaw_part_map"));
            else
                colors.Chips(11f, 45f, Part(0, "metaw_part_field"), Part(1, "metaw_part_second"), Part(2, "metaw_part_third"), Part(PartMap, "metaw_part_map"));
            from = 83f;
        }
        if (_part == PartMap) DrawColors(colors, from);
        else DrawPalette(colors, from, spec, now);
    }

    // 国号：帝国改帝国国号(同帝国窗口)，别的国改国名与后缀(同国家窗口的自定义国名)；旗上写字的跟着国号换字
    private void DrawNaming(Pane page)
    {
        Kingdom realm = Realm;
        Empire empire = realm.GetEmpire();
        bool core = empire != null && !empire.isRekt() && empire.CoreKingdom == realm;
        Pane flag = page.WholeCard(0f, 0f, 548f, 722f, LM.Get("metaw_flag"), "flag", null, true);
        Pane field = flag.Cell(11f, 45f, 526f, 666f);
        Sprite whole = KingdomFlagSystem.FlagPicture(realm);
        if (whole != null) field.Picture(whole, 43f, 175f, 440f, 316f);

        Pane card = page.WholeCard(560f, 0f, 438f, 722f, LM.Get("metaw_name"), "calligraphy");
        const float left = 11f, wide = 416f;
        card.Text(core ? empire.GetEmpireFullName() : realm.GetKingdomFullName(), left, 49f, wide, 40f, ShellColors.Gold, 24f);
        void Named()
        {
            EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(realm);
            KingdomFlagSystem.NameChanged();
            Refresh();
        }
        if (core)
        {
            card.Text(LM.Get("empire_name"), left, 104f, wide, 26f, ShellColors.Muted);
            card.Input(left, 132f, wide, 34f, empire.GetEmpireFullName(), null, text =>
            {
                if (EmpireWindow.Rename(empire, text)) Named();
            });
            return;
        }
        card.Text(LM.Get("kingdom_custom_name"), left, 104f, wide, 26f, ShellColors.Muted);
        card.Input(left, 132f, wide, 34f, realm.GetCustomCountryName(), realm.GetKingdomName(), text =>
        {
            if (realm.data == null || text == realm.GetCustomCountryName()) return;
            realm.SetCustomCountryName(text);
            Named();
        });
        card.Text(LM.Get("kingdom_custom_suffix"), left, 184f, wide, 26f, ShellColors.Muted);
        card.Input(left, 212f, wide, 34f, realm.GetCustomCountrySuffix(), LM.Get("kingdom_custom_suffix"), text =>
        {
            if (realm.data == null || text == realm.GetCustomCountrySuffix()) return;
            realm.SetCustomCountrySuffix(text);
            Named();
        });
    }

    // 沿革：挂过的每一面旗，从早到晚一格一面(同国史条目里那一节)，眼下这面描金
    private void DrawHistory(Pane page)
    {
        global::System.Collections.Generic.List<Data.FlagEntry> flags = KingdomFlagSystem.History(Realm);
        Pane card = page.WholeCard(0f, 0f, 998f, 722f, LM.Get("metaw_history"), "tablet", flags.Count.ToString());
        if (flags.Count == 0)
        {
            card.Empty("banners", LM.Get("label_none"));
            return;
        }
        const int columns = 5;
        const float gap = 8f, height = 196f;
        float width = (976f - 14f - (columns - 1) * gap) / columns;
        int rows = (flags.Count + columns - 1) / columns;
        Pane list = card.Scroll(11f, 45f, 976f, 668f, rows * (height + gap) - gap, "meta_flag_history");
        for (int i = 0; i < flags.Count; i++)
        {
            Data.FlagEntry entry = flags[i];
            bool current = i == flags.Count - 1;
            string year = entry.at >= 0d ? HistoryDateFormatter.GetYear(entry.at) : "", told = KingdomFlagSystem.Describe(entry);
            Pane cell = list.Cell(i % columns * (width + gap), i / columns * (height + gap), width, height, current);
            cell.Picture(KingdomFlagSystem.PictureOf(entry, false), 14f, 12f, width - 28f, 124f);
            cell.Text(year, 6f, 142f, width - 12f, 22f, ShellColors.Cyan, 15f, TextAnchor.MiddleCenter);
            cell.Text(told, 6f, 166f, width - 12f, 22f, current ? ShellColors.Gold : ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, height, null, year.Length > 0 ? year : LM.Get("metaw_flag"), told);
        }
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

    // 旗面三色从本文化的旗色里挑，镶边从本文化的金属色与深色里挑
    private void DrawPalette(Pane card, float from, FlagSpec spec, int[] now)
    {
        int part = _part;
        int[] pool = FlagForge.Palette(spec.Civ, part == PartTrim);
        if (pool.Length == 0 || now == null) return;
        int current = now[part];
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
                else if (part == 2) state.colorC = value;
                else state.colorD = value;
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
            state.colorA = state.colorB = state.colorC = state.colorD = -1;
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
                state.colorD = first.d;
                state.custom = first.custom;
                state.plain = first.plain;
            });
        }
        OnOpen();
        PickColor(_firstColor);
    }
}
