using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 旗帜与颜色「自制」一档(参考稿 Tasks/ui-mockups/full/flagmaker01~03)：左边大画布(拖动移位、拖角缩放)、撤销重做、层、三个小样；
// 右边随选中的换：图案(图案库、摆放、颜色)、文字(国号或自定、字体、摆放、颜色)、旗面(分割、旗形、花边、颜色)。
// 从照规则的那面旗起手：旗面照旧，主纹成了能拖能换的一件。改动立即挂上，存在 FlagState.custom
public partial class MetaColorWindow
{
    private const int ChargesPerPage = 21, FontsPerPage = 6, FieldsPerPage = 24, RealmsPerPage = 24, UndoDepth = 60;
    private static readonly int[] Swatches =
        { 0x8A1E1A, 0xB8402A, 0xA85A22, 0xC8A04A, 0xD6CFBC, 0xF0ECE0, 0x2E5546, 0x2E6A5E, 0x1F3A66, 0x4A8AB0, 0x4A2458, 0x1E1F24 };
    // 切回「照规则」时留一份底稿，再切过来接着改(只在这一局里)
    private static readonly Dictionary<long, FlagDesign> Drafts = new();
    private static object _draftWorld;
    private static readonly Dictionary<string, Sprite> Thumbs = new();

    private List<FlagDesign> _undo = new(), _redo = new();
    private int _picked = -1, _libraryPage, _fontPage, _fieldPage, _realmPage, _fieldPart;
    private string _group = "all";
    private bool _backPart, _borrowing;
    private FlagBoard _stage;

    private void OpenMaker()
    {
        (_undo, _redo) = (new List<FlagDesign>(), new List<FlagDesign>());
        (_picked, _fieldPart, _backPart, _borrowing) = (-1, 0, false, false);
    }

    private static FlagDesign Design => Spec?.Custom;

    // ───────── 进出、撤销 ─────────
    private void StartMaker()
    {
        FlagSpec spec = Spec;
        if (spec == null) return;
        OpenMaker();
        SameWorld();
        FlagDesign design = Drafts.TryGetValue(Realm.data.id, out FlagDesign draft) ? draft : FlagMaker.From(spec);
        if (design.items.Count > 0) _picked = design.items.Count - 1;
        Hang(design);
    }

    private void LeaveMaker()
    {
        if (Realm == null || Design is not { } design) return;
        SameWorld();
        if (Drafts.Count > 200) Drafts.Clear();
        Drafts[Realm.data.id] = design;
        Hang(null);
    }

    // 换了世界，国家编号会重：上个世界的底稿不要了
    private static void SameWorld()
    {
        if (ReferenceEquals(_draftWorld, World.world.map_stats)) return;
        _draftWorld = World.world.map_stats;
        Drafts.Clear();
    }

    private void Hang(FlagDesign design)
    {
        if (Realm != null) KingdomFlagSystem.Edit(Realm, state => state.custom = design);
        Refresh();
    }

    private void Commit(FlagDesign design)
    {
        if (Design is { } before)
        {
            if (before.Signature() == design.Signature())
            {
                Refresh();
                return;
            }
            _undo.Add(before);
            if (_undo.Count > UndoDepth) _undo.RemoveAt(0);
            _redo.Clear();
        }
        Hang(design);
    }

    private void Alter(Action<FlagDesign> change)
    {
        if (Design is not { } now) return;
        FlagDesign design = now.Copy();
        change(design);
        Commit(design);
    }

    // 改选中的那一件
    private void AlterItem(Action<FlagItem> change)
    {
        int picked = _picked;
        Alter(design =>
        {
            if (picked >= 0 && picked < design.items.Count) change(design.items[picked]);
        });
    }

    private void Step(List<FlagDesign> from, List<FlagDesign> to)
    {
        if (from.Count == 0 || Design is not { } now) return;
        FlagDesign design = from[from.Count - 1];
        from.RemoveAt(from.Count - 1);
        to.Add(now);
        if (_picked >= design.items.Count) _picked = design.items.Count - 1;
        Hang(design);
    }

    // ───────── 整页 ─────────
    private void DrawMaker(Pane page, FlagSpec spec)
    {
        FlagDesign design = spec.Custom;
        if (Thumbs.Count > 500)
        {
            foreach (Sprite old in Thumbs.Values)
                if (old != null) Destroy(old.texture);
            Thumbs.Clear();
        }
        if (_picked >= design.items.Count) _picked = -1;
        page.Chips(0f, 0f, (LM.Get("flagmk_rule"), false, LeaveMaker), (LM.Get("flagmk_own"), true, null));
        page.Button(LM.Get("flagmk_borrow"), page.W - 110f, 0f, 110f, 30f, () =>
        {
            _borrowing = !_borrowing;
            Refresh();
        }, true, true, LM.Get("flagmk_borrow"), LM.Get("flagmk_borrow_tip"), 15f);
        page.Button(LM.Get("color_random"), page.W - 200f, 0f, 84f, 30f, () => Alter(Scramble), true, true, null, null, 15f);
        DrawStage(page.WholeCard(0f, 38f, 548f, 684f, LM.Get("metaw_flag"), "flag", null, true), spec, design);
        FlagItem item = _picked >= 0 ? design.items[_picked] : null;
        if (_borrowing) DrawRealms(page);
        else if (item == null) DrawField(page, design);
        else if (item.kind == FlagItem.Text) DrawWords(page, spec, design, item);
        else DrawCharge(page, spec, design, item);
    }

    private void DrawStage(Pane card, FlagSpec spec, FlagDesign design)
    {
        Pane field = card.Cell(11f, 45f, 526f, 372f);
        _stage = FlagBoard.Place(field, 38f, 25f, spec, _picked, (changed, picked) =>
        {
            (_picked, _borrowing, _backPart) = (picked, false, _backPart && picked == _picked);
            if (changed != null) Commit(changed);
            else Refresh();
        });

        bool chosen = _picked >= 0;
        (string key, bool enabled, UnityAction action)[] tools =
        {
            ("undo", _undo.Count > 0, () => Step(_undo, _redo)), ("redo", _redo.Count > 0, () => Step(_redo, _undo)),
            ("up", chosen && _picked < design.items.Count - 1, () => Shift(1)), ("lower", chosen && _picked > 0, () => Shift(-1)),
            ("copy", chosen && design.items.Count < FlagDesign.MostItems, Duplicate), ("delete", chosen, Remove)
        };
        const float wide = (526f - 30f) / 6f;
        for (int i = 0; i < tools.Length; i++)
            card.Button(LM.Get("flagmk_" + tools[i].key), 11f + i * (wide + 6f), 425f, wide, 32f, tools[i].action, true, tools[i].enabled, null, null, 15f);

        // 层：旗面在最底下，往右越来越靠上
        int count = design.items.Count + 1;
        float room = 526f - 118f, cell = Mathf.Min(74f, (room - (count - 1) * 5f) / count);
        for (int i = 0; i < count; i++)
        {
            int index = i - 1;
            FlagItem item = index < 0 ? null : design.items[index];
            Pane layer = card.Cell(11f + i * (cell + 5f), 465f, cell, 74f, index == _picked);
            Sprite picture = item == null ? FieldPicture(design, design.layout, design.trim) : ItemPicture(design, item, spec.Name);
            bool named = cell >= 60f;
            string name = LM.Get(item == null ? "flagmk_field" : item.kind == FlagItem.Text ? "flagmk_words" : "flagmk_charge");
            if (picture != null) layer.Picture(picture, 5f, named ? 6f : 14f, cell - 10f, 44f);
            if (named) layer.Text(name, 2f, 50f, cell - 4f, 22f, index == _picked ? ShellColors.Gold : ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            layer.Hit(0f, 0f, cell, 74f, () =>
            {
                (_picked, _borrowing, _backPart) = (index, false, false);
                Refresh();
            }, named ? null : name);
        }
        bool space = design.items.Count < FlagDesign.MostItems;
        card.Button("+ " + LM.Get("flagmk_charge"), 427f, 465f, 110f, 34f, () => Append(new FlagItem { kind = "star5", size = 16f }), false, space, null, null, 15f);
        card.Button("+ " + LM.Get("flagmk_words"), 427f, 505f, 110f, 34f, () => Append(new FlagItem { kind = FlagItem.Text, live = true, size = 16f }), false, space, null, null, 15f);

        Sprite whole = KingdomFlagSystem.Preview(spec, false), badge = KingdomFlagSystem.Preview(spec, true);
        if (whole != null) card.Picture(whole, 96f, 570f, 120f, 86f);
        if (badge == null) return;
        card.Picture(badge, 262f, 572f, 80f, 80f);
        card.Picture(badge, 388f, 596f, 32f, 32f);
    }

    // ───────── 层的增删挪 ─────────
    private void Append(FlagItem item)
    {
        if (Design is not { } design) return;
        item.color = Contrast(design.a);
        item.back = design.b;
        (_picked, _borrowing, _backPart) = (design.items.Count, false, false);
        Alter(changed => changed.items.Add(item));
    }

    private void Duplicate()
    {
        int picked = _picked;
        _picked = Design?.items.Count ?? -1;
        Alter(design =>
        {
            FlagItem copy = design.items[picked].Copy();
            copy.x = Mathf.Min(58f, copy.x + 4f);
            copy.y = Mathf.Min(38f, copy.y + 3f);
            design.items.Add(copy);
        });
    }

    private void Remove()
    {
        int picked = _picked;
        _picked = picked > 0 ? picked - 1 : Design?.items.Count > 1 ? 0 : -1;
        Alter(design => design.items.RemoveAt(picked));
    }

    private void Shift(int by)
    {
        int from = _picked, to = _picked + by;
        _picked = to;
        Alter(design => (design.items[from], design.items[to]) = (design.items[to], design.items[from]));
    }

    private static float Bright(int color) => (((color >> 16) & 0xFF) * 0.3f + ((color >> 8) & 0xFF) * 0.59f + (color & 0xFF) * 0.11f) / 255f;
    private static int Contrast(int ground) => Bright(ground) > 0.5f ? 0x8A1E1A : 0xC8A04A;

    // 随机一面：分割、三色、一个图案、花边；有跟国号走的字就留着
    private void Scramble(FlagDesign design)
    {
        int Any(int count) => UnityEngine.Random.Range(0, count);
        design.layout = FlagArt.DivisionNames[Any(FlagArt.DivisionNames.Length)];
        design.a = Swatches[Any(Swatches.Length)];
        do design.b = Swatches[Any(Swatches.Length)];
        while (Mathf.Abs(Bright(design.b) - Bright(design.a)) < 0.18f);
        design.c = Swatches[Any(Swatches.Length)];
        design.trim = FlagMaker.Trims[Any(FlagMaker.Trims.Length)];
        design.trimColor = Any(2) == 0 ? 0xC8A04A : 0xD6CFBC;
        design.shape = Any(3) == 0 ? ((FlagFinish.Shape)Any(6)).ToString() : nameof(FlagFinish.Shape.Plain);
        design.items.RemoveAll(item => item.kind != FlagItem.Text || !item.live);
        foreach (FlagItem words in design.items) words.color = Contrast(design.a);
        string holder = Any(3) == 0 ? FlagMaker.Holders[1 + Any(FlagMaker.Holders.Length - 1)] : "none";
        int back = Bright(design.a) > 0.5f ? 0x1E1F24 : 0x8A1E1A;
        design.items.Insert(0, new FlagItem
        {
            kind = FlagCharges.All[Any(FlagCharges.All.Count)].Name, x = design.layout == "hoist_triangle" ? 39f : 30f, y = 20f,
            size = holder == "none" ? 24f : 17f, holder = holder, back = back, color = Contrast(holder is "none" or "ring" ? design.a : back)
        });
        _picked = 0;
    }

    // ───────── 图案 ─────────
    private void DrawCharge(Pane page, FlagSpec spec, FlagDesign design, FlagItem item)
    {
        Pane library = page.WholeCard(560f, 38f, 438f, 318f, LM.Get("flagmk_charge"), "seal");
        float x = 11f, y = 45f;
        foreach (string name in new[] { "all" }.Concat(FlagCharges.Groups))
        {
            string label = LM.Get("flagmk_group_" + name);
            float wide = Pane.TextWidth(label, 14f) + 20f;
            if (x + wide > 427f) (x, y) = (11f, y + 32f);
            Pane chip = library.Sub(x, y, wide, 28f, "Chip").Style(_group == name ? ShellStyle.ChipOn : ShellStyle.Chip);
            chip.Text(label, 2f, 0f, wide - 4f, 28f, _group == name ? ShellColors.TabOn : ShellColors.Tab, 14f, TextAnchor.MiddleCenter);
            chip.Hit(0f, 0f, wide, 28f, () =>
            {
                (_group, _libraryPage) = (name, 0);
                Refresh();
            });
            x += wide + 4f;
        }
        y += 34f;
        List<string> kinds = new();
        // 起手那面旗的主纹也在里头，换走了还能换回来
        if (_group == "all" && design.origin != null && FlagMaker.PieceOf(design, new FlagItem { kind = FlagItem.Origin }, spec.Name) != null) kinds.Add(FlagItem.Origin);
        kinds.AddRange(FlagCharges.All.Where(charge => _group == "all" || charge.Group == _group).Select(charge => charge.Name));
        int pages = (kinds.Count + ChargesPerPage - 1) / ChargesPerPage;
        _libraryPage = Mathf.Clamp(_libraryPage, 0, pages - 1);
        library.Pager(427f, 8f, _libraryPage, pages, to =>
        {
            _libraryPage = to;
            Refresh();
        });
        const float gap = 5f, cellWide = (416f - 6f * gap) / 7f;
        float cellTall = (library.H - 9f - y - 2f * gap) / 3f;
        for (int i = 0; i < ChargesPerPage && _libraryPage * ChargesPerPage + i < kinds.Count; i++)
        {
            string kind = kinds[_libraryPage * ChargesPerPage + i];
            Pane cell = library.Cell(11f + i % 7 * (cellWide + gap), y + i / 7 * (cellTall + gap), cellWide, cellTall, kind == item.kind);
            cell.Picture(ItemPicture(design, new FlagItem { kind = kind, color = kind == FlagItem.Origin ? -1 : 0xC8A04A }, spec.Name), 5f, 4f, cellWide - 10f, cellTall - 8f);
            cell.Hit(0f, 0f, cellWide, cellTall, () => AlterItem(changed =>
            {
                if (changed.color < 0) changed.color = FlagMaker.PieceOf(design, item, spec.Name)?.Own ?? 0xC8A04A;
                if (kind == FlagItem.Origin) changed.color = -1;
                changed.kind = kind;
            }));
        }
        DrawPlacing(page, 364f, design, item);
        DrawItemColour(page, 578f, 144f, spec, design, item);
    }

    // ───────── 文字 ─────────
    private void DrawWords(Pane page, FlagSpec spec, FlagDesign design, FlagItem item)
    {
        Pane words = page.WholeCard(560f, 38f, 438f, 125f, LM.Get("flagmk_words"), "calligraphy");
        words.Choice(427f, 2f, (LM.Get("flagmk_across"), !item.vertical, () => AlterItem(changed => changed.vertical = false)),
            (LM.Get("flagmk_down"), item.vertical, () => AlterItem(changed => changed.vertical = true)));
        (string key, bool live)[] sources = { ("flagmk_live", true), ("flagmk_typed", false) };
        for (int i = 0; i < 2; i++)
        {
            bool live = sources[i].live, on = item.live == live;
            Pane cell = words.Cell(11f + i * 211f, 45f, 205f, 34f, on);
            cell.Text(LM.Get(sources[i].key), 4f, 0f, 197f, 34f, on ? ShellColors.Gold : ShellColors.Text, 16f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, 205f, 34f, () => AlterItem(changed =>
            {
                changed.live = live;
                if (!live && string.IsNullOrEmpty(changed.text)) changed.text = FlagItem.Trim(spec.Name);
            }));
        }
        if (item.live) words.Text(item.Words(spec.Name), 11f, 84f, 416f, 34f, ShellColors.Muted, 18f, TextAnchor.MiddleCenter);
        else
            words.Input(11f, 84f, 416f, 34f, item.text, LM.Get("flagmk_typed_hint"), text =>
            {
                text = FlagItem.Trim(text);
                if (text != item.text && text.Length > 0) AlterItem(changed => changed.text = text);
            }, 8);

        List<(string name, string label)> fonts = FlagGlyphCapture.Choices();
        int pages = (fonts.Count + FontsPerPage - 1) / FontsPerPage;
        _fontPage = Mathf.Clamp(_fontPage, 0, pages - 1);
        Pane library = page.WholeCard(560f, 171f, 438f, 185f, LM.Get("flagmk_font"), "edict");
        library.Pager(427f, 8f, _fontPage, pages, to =>
        {
            _fontPage = HotkeyLibrary.many_mod.isHolding() ? Mathf.Clamp(_fontPage + (to - _fontPage) * 5, 0, pages - 1) : to;
            Refresh();
        });
        string shown = item.Words(spec.Name);
        string sample = shown.Length == 0 ? "國" : shown.Substring(0, 1);
        const float wide = (416f - 12f) / 3f, tall = 62f;
        for (int i = 0; i < FontsPerPage && _fontPage * FontsPerPage + i < fonts.Count; i++)
        {
            (string name, string label) = fonts[_fontPage * FontsPerPage + i];
            bool on = name == (item.font ?? "");
            Pane cell = library.Cell(11f + i % 3 * (wide + 6f), 45f + i / 3 * (tall + 6f), wide, tall, on);
            Sprite picture = FontPicture(name, sample);
            if (picture != null) cell.Picture(picture, 6f, 7f, 48f, 48f);
            cell.Text(label, 60f, 0f, wide - 64f, tall, on ? ShellColors.Gold : picture != null ? ShellColors.Text : ShellColors.Locked, 15f);
            cell.Hit(0f, 0f, wide, tall, () => AlterItem(changed =>
            {
                changed.font = name;
                changed.glyphs = null;
            }), BundledTerritoryFonts.DisplayName(name.Length == 0 ? BundledTerritoryFonts.ShuoWen : name));
        }
        DrawPlacing(page, 364f, design, item);
        DrawItemColour(page, 578f, 144f, spec, design, item);
    }

    // ───────── 摆放：大小、左右、上下、转向、底托 ─────────
    private void DrawPlacing(Pane page, float top, FlagDesign design, FlagItem item)
    {
        Pane card = page.WholeCard(560f, top, 438f, 206f, LM.Get("flagmk_place"), "compass");
        card.Choice(427f, 2f, (LM.Get("flagmk_flip"), item.flip, () => AlterItem(changed => changed.flip = !changed.flip)));
        void Row(int row, string key, float low, float high, float value, Func<float, string> tell, Action<FlagItem, float> set)
        {
            float y = 45f + row * 29f;
            card.Text(LM.Get("flagmk_" + key), 11f, y, 56f, 26f, ShellColors.Muted, 15f);
            PixelLabel told = card.Text(tell(value), 373f, y, 54f, 26f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            FlagDesign With(float share)
            {
                FlagDesign changed = design.Copy();
                set(changed.items[_picked], Mathf.Round(Mathf.Lerp(low, high, share) * 2f) / 2f);
                return changed;
            }
            DragBar.Place(card, 70f, y, 298f, Mathf.InverseLerp(low, high, value), share => _stage?.Preview(With(share)), share => Commit(With(share)));
        }
        string Number(float value) => value.ToString("0.#");
        Row(0, "size", FlagMaker.LeastSize, FlagMaker.MostSize, item.size, Number, (changed, value) => changed.size = value);
        Row(1, "left", 0f, 60f, item.x, Number, (changed, value) => changed.x = value);
        Row(2, "top", 0f, 40f, item.y, Number, (changed, value) => changed.y = value);
        // 转向贴近正着、横着时吸住
        Row(3, "turn", -180f, 180f, item.turn, value => Mathf.RoundToInt(value) + "°",
            (changed, value) => changed.turn = Mathf.Abs(value - Mathf.Round(value / 45f) * 45f) < 4f ? Mathf.Round(value / 45f) * 45f : Mathf.Round(value));
        card.Text(LM.Get("flagmk_holder"), 11f, 165f, 56f, 30f, ShellColors.Muted, 15f);
        card.Chips(70f, 165f, FlagMaker.Holders.Select(holder => (LM.Get("flagmk_holder_" + holder), item.holder == holder, (UnityAction)(() =>
        {
            _backPart = _backPart && holder != "none";
            AlterItem(changed =>
            {
                changed.holder = holder;
                // 底托同纹样一个颜色就看不见纹样了
                int ink = changed.color < 0 ? FlagMaker.PieceOf(design, item, "")?.Own ?? 0xC8A04A : changed.color;
                if (Mathf.Abs(Bright(changed.back) - Bright(ink)) < 0.2f) changed.back = Bright(ink) > 0.45f ? 0x8A1E1A : 0xD6CFBC;
            });
        }))).ToArray());
    }

    // ───────── 旗面 ─────────
    private void DrawField(Pane page, FlagDesign design)
    {
        List<string> layouts = new();
        if (design.origin != null) layouts.Add("origin");
        layouts.AddRange(FlagArt.DivisionNames);
        int pages = (layouts.Count + FieldsPerPage - 1) / FieldsPerPage;
        _fieldPage = Mathf.Clamp(_fieldPage, 0, pages - 1);
        Pane fields = page.WholeCard(560f, 38f, 438f, 298f, LM.Get("flagmk_layout"), "list");
        fields.Pager(427f, 8f, _fieldPage, pages, to =>
        {
            _fieldPage = to;
            Refresh();
        });
        const float gap = 5f, wide = (416f - 5f * gap) / 6f;
        float tall = (298f - 54f - 3f * gap) / 4f;
        for (int i = 0; i < FieldsPerPage && _fieldPage * FieldsPerPage + i < layouts.Count; i++)
        {
            string layout = layouts[_fieldPage * FieldsPerPage + i];
            Pane cell = fields.Cell(11f + i % 6 * (wide + gap), 45f + i / 6 * (tall + gap), wide, tall, layout == design.layout);
            cell.Picture(FieldPicture(design, layout, "none"), 6f, 6f, wide - 12f, tall - 12f);
            cell.Hit(0f, 0f, wide, tall, () => Alter(changed => changed.layout = layout), layout == "origin" ? LM.Get("flagmk_origin") : null);
        }

        Pane shapes = page.WholeCard(560f, 344f, 438f, 108f, LM.Get("flagmk_shape"), "banners");
        for (int i = 0; i < 6; i++)
        {
            string shape = ((FlagFinish.Shape)i).ToString();
            Pane cell = shapes.Cell(11f + i * (wide + gap), 45f, wide, 54f, shape == design.shape);
            cell.Picture(ShapePicture(shape), 6f, 6f, wide - 12f, 42f);
            cell.Hit(0f, 0f, wide, 54f, () => Alter(changed => changed.shape = shape));
        }

        Pane trims = page.WholeCard(560f, 460f, 438f, 108f, LM.Get("flagmk_trim"), "seal");
        for (int i = 0; i < FlagMaker.Trims.Length; i++)
        {
            string trim = FlagMaker.Trims[i];
            Pane cell = trims.Cell(11f + i * (wide + gap), 45f, wide, 54f, trim == design.trim);
            cell.Picture(TrimPicture(design, trim), 6f, 6f, wide - 12f, 42f);
            cell.Hit(0f, 0f, wide, 54f, () => Alter(changed => changed.trim = trim), LM.Get("flagmk_trim_" + trim));
        }

        // 颜色：起手旗的旗面照规则旗的四色改，别的分割改底、第二、第三色
        List<(string key, int now, Action<FlagDesign, int> set)> parts = new();
        FlagEntry origin = design.layout == "origin" ? design.origin : null;
        if (origin == null)
        {
            parts.Add(("flagmk_part_a", design.a, (changed, value) => changed.a = value));
            if (design.layout != "plain") parts.Add(("flagmk_part_b", design.b, (changed, value) => changed.b = value));
            if (design.layout is "triband" or "triband_v") parts.Add(("flagmk_part_c", design.c, (changed, value) => changed.c = value));
        }
        else if (FlagForge.DesignColours(FlagMaker.SpecOf(origin)) is { } now)
        {
            parts.Add(("flagmk_part_a", now[0], (changed, value) => changed.origin.colorA = value));
            parts.Add(("flagmk_part_b", now[1], (changed, value) => changed.origin.colorB = value));
            parts.Add(("flagmk_part_c", now[2], (changed, value) => changed.origin.colorC = value));
            if (now[3] >= 0 && design.trim == "none") parts.Add(("flagmk_trim", now[3], (changed, value) => changed.origin.colorD = value));
        }
        if (design.trim != "none" || design.shape == nameof(FlagFinish.Shape.Vexillum)) parts.Add(("flagmk_trim", design.trimColor, (changed, value) => changed.trimColor = value));
        Pane colour = page.WholeCard(560f, 578f, 438f, 144f, LM.Get("metaw_color"), "brush");
        if (parts.Count == 0)
        {
            colour.Text(LM.Get("flagmk_fixed_colour"), 11f, 45f, 416f, 90f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        _fieldPart = Mathf.Clamp(_fieldPart, 0, parts.Count - 1);
        colour.Choice(427f, 2f, parts.Select((part, index) => (LM.Get(part.key), index == _fieldPart, (UnityAction)(() =>
        {
            _fieldPart = index;
            Refresh();
        }))).ToArray());
        (string _, int value, Action<FlagDesign, int> set) = parts[_fieldPart];
        DrawColour(colour, design, value, set);
    }

    // ───────── 颜色：色板、自调(色相、浓淡、明暗、色号) ─────────
    private void DrawItemColour(Pane page, float top, float height, FlagSpec spec, FlagDesign design, FlagItem item)
    {
        Pane card = page.WholeCard(560f, top, 438f, height, LM.Get("metaw_color"), "brush");
        bool held = item.holder != "none", back = held && _backPart;
        UnityAction Part(bool on) => () =>
        {
            _backPart = on;
            Refresh();
        };
        if (held) card.Choice(427f, 2f, (LM.Get(item.kind == FlagItem.Text ? "flagmk_words" : "flagmk_charge"), !back, Part(false)), (LM.Get("flagmk_holder"), back, Part(true)));
        int picked = _picked, now = back ? item.back : item.color >= 0 ? item.color : FlagMaker.PieceOf(design, item, spec.Name)?.Own ?? 0xC8A04A;
        DrawColour(card, design, now, (changed, value) =>
        {
            if (back) changed.items[picked].back = value;
            else changed.items[picked].color = value;
        });
    }

    private void DrawColour(Pane card, FlagDesign design, int now, Action<FlagDesign, int> set)
    {
        FlagDesign With(int value)
        {
            FlagDesign changed = design.Copy();
            set(changed, value);
            return changed;
        }
        const float gap = 4f, wide = (416f - 11f * gap) / 12f;
        for (int i = 0; i < Swatches.Length; i++)
        {
            int value = Swatches[i];
            float x = 11f + i * (wide + gap);
            card.Fill(x, 45f, wide, 26f, Rgb(value));
            card.Outline(x, 45f, wide, 26f, value == now ? ShellColors.Cream : ShellColors.Edge, value == now ? 3f : 2f);
            card.Hit(x, 45f, wide, 26f, () => Commit(With(value)), ShellColors.Tag(Rgb(value)));
        }
        Color.RGBToHSV(Rgb(now), out float hue, out float rich, out float light);
        int Mix(float h, float s, float v)
        {
            Color32 mixed = Color.HSVToRGB(Mathf.Min(h, 0.999f), s, v);
            return (mixed.r << 16) | (mixed.g << 8) | mixed.b;
        }
        void Bar(string key, float x, float y, float width, float value, Func<float, int> mix)
        {
            card.Text(LM.Get("flagmk_" + key), x, y, 40f, 26f, ShellColors.Muted, 15f);
            DragBar.Place(card, x + 44f, y, width - 44f, value, at => _stage?.Preview(With(mix(at))), at => Commit(With(mix(at))), at => Rgb(mix(at)));
        }
        // 灰黑白没有色相：拖色相时先给一点浓淡明暗，不然怎么拖都不变
        Bar("hue", 11f, 77f, 300f, hue, at => Mix(at, rich < 0.08f ? 0.6f : rich, light < 0.2f ? 0.5f : light));
        Bar("rich", 11f, 107f, 204f, rich, at => Mix(hue, at, light));
        Bar("light", 223f, 107f, 204f, light, at => Mix(hue, rich, at));
        card.Input(319f, 76f, 108f, 27f, ShellColors.Tag(Rgb(now)), null, text =>
        {
            text = (text ?? "").Trim().TrimStart('#');
            if (text.Length == 6 && int.TryParse(text, global::System.Globalization.NumberStyles.HexNumber, null, out int value) && value != now) Commit(With(value));
        }, 7);
    }

    // ───────── 抄他国 ─────────
    private void DrawRealms(Pane page)
    {
        List<(Kingdom realm, FlagSpec spec)> realms = new();
        HashSet<string> seen = new();
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            if (kingdom?.data == null || kingdom == Realm || kingdom.isRekt() || KingdomFlagSystem.EditSpec(kingdom) is not { } spec) continue;
            spec.Canton = null;
            if (seen.Add(spec.Key)) realms.Add((kingdom, spec));
        }
        Pane card = page.WholeCard(560f, 38f, 438f, 684f, LM.Get("flagmk_borrow"), "flag");
        if (realms.Count == 0)
        {
            card.Empty("banners", LM.Get("label_none"));
            return;
        }
        int pages = (realms.Count + RealmsPerPage - 1) / RealmsPerPage;
        _realmPage = Mathf.Clamp(_realmPage, 0, pages - 1);
        card.Pager(427f, 8f, _realmPage, pages, to =>
        {
            _realmPage = to;
            Refresh();
        });
        const float gap = 6f, wide = (416f - 3f * gap) / 4f, tall = (684f - 54f - 5f * gap) / 6f;
        for (int i = 0; i < RealmsPerPage && _realmPage * RealmsPerPage + i < realms.Count; i++)
        {
            (Kingdom realm, FlagSpec spec) = realms[_realmPage * RealmsPerPage + i];
            Pane cell = card.Cell(11f + i % 4 * (wide + gap), 45f + i / 4 * (tall + gap), wide, tall);
            cell.Picture(KingdomFlagSystem.Preview(spec, false), 8f, 7f, wide - 16f, tall - 34f);
            cell.Text(realm.data.name, 4f, tall - 26f, wide - 8f, 22f, ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, wide, tall, () =>
            {
                FlagDesign design = FlagMaker.From(spec);
                (_borrowing, _picked) = (false, design.items.Count - 1);
                Commit(design);
            }, realm.data.name);
        }
    }

    // ───────── 格子里的小样 ─────────
    private static Sprite Thumb(string key, Func<FlagImage> draw)
    {
        if (Thumbs.TryGetValue(key, out Sprite known) && (known == null || known.texture != null)) return known;
        FlagImage image = draw();
        if (image == null) return Thumbs[key] = null;
        Texture2D texture = new(image.Width, image.Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        Color32[] pixels = new Color32[image.Width * image.Height];
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                int from = (y * image.Width + x) * 4;
                pixels[(image.Height - 1 - y) * image.Width + x] = new Color32(image.Rgba[from], image.Rgba[from + 1], image.Rgba[from + 2], image.Rgba[from + 3]);
            }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Thumbs[key] = Sprite.Create(texture, new Rect(0, 0, image.Width, image.Height), new Vector2(0.5f, 0.5f), 100f);
    }

    private static string OriginKey(FlagDesign design) => design.origin == null ? "" : FlagMaker.SpecOf(design.origin).Key;

    private static Sprite ItemPicture(FlagDesign design, FlagItem item, string name)
    {
        string key = item.kind == FlagItem.Text
            ? "t|" + item.Words(name) + "|" + item.font + "|" + item.vertical + "|" + item.color + "|" + (item.glyphs?.Count ?? 0)
            : "i|" + item.kind + "|" + item.color + (item.kind == FlagItem.Origin ? OriginKey(design) : "");
        return Thumb(key, () => FlagMaker.Thumb(design, item, name, 48));
    }

    private static Sprite FontPicture(string font, string sample) => Thumb("w|" + font + "|" + sample, () =>
    {
        FlagDesign design = new();
        design.items.Add(new FlagItem { kind = FlagItem.Text, font = font, text = sample, color = 0xE6E0D0 });
        design = FlagGlyphs.Fill(design, "");
        // 取不到字形的(这款字体没有这个字)不拿小篆充数
        return font.Length > 0 && design.items[0].glyphs == null ? null : FlagMaker.Thumb(design, design.items[0], "", 48);
    });

    private static Sprite FieldPicture(FlagDesign design, string layout, string trim) =>
        Thumb($"f|{layout}|{trim}|{design.a}|{design.b}|{design.c}|{(trim == "none" ? 0 : design.trimColor)}{(layout == "origin" ? OriginKey(design) : "")}",
            () => FlagMaker.FieldThumb(design, layout, trim));

    private static Sprite TrimPicture(FlagDesign design, string trim)
    {
        FlagDesign plain = new() { a = design.a, b = design.a, trimColor = design.trimColor };
        return FieldPicture(plain, "plain", trim);
    }

    private static Sprite ShapePicture(string shape) => KingdomFlagSystem.Preview(new FlagSpec { Custom = new FlagDesign { a = 0x8A1E1A, trimColor = 0xC8A04A, shape = shape } }, false);
}
