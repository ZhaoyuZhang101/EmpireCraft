using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems.WorldMap;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 世界地图(参考稿 Tasks/ui-mockups/full/e03.png；从原版新世界窗口的模板按钮打开，见 WorldMapTemplatePatch)：
//   · 左栏：预设、自定、地图范围 → 编辑所选或新建空白；
//   · 中间：剧本一张小地图一格(见 ScenarioThumbs)，预设可筛东方西方；自定页上面一排是新建、导入、文件夹、刷新；
//     范围页是所选剧本放进各范围的样子，点一个就用它；
//   · 右边：所选剧本的图、说明、国家城市战事事件各多少、地图大小、生成世界；预设可存为自定，自定可编辑、删除。
// 预设"存为自定剧本"复制一份去改，"打开剧本文件夹"拷给别人分享；"从当前世界导入"把读着的存档(连同行政区、法理、外交)
// 写成自定剧本，直接进编辑器接着改(见 ScenarioWorldExport)；自定剧本可删，删除要连点两下
public class WorldMapWindow : ShellWindow<WorldMapWindow>
{
    private const string Presets = "presets", Custom = "custom", Frames = "frames";
    private const int PerPage = 9;
    private const float ListWidth = 686f, Gap = 8f;

    private static int _frame;
    private static int _size = 1;
    private static string _era;
    // 第一下点删除记下要删哪个(按钮变字)，再点才删，换选别的剧本就作废
    private static string _deleting;

    private string _page = Presets, _search = "";
    // 预设的筛选：0 全部、1 东方、2 西方
    private int _focus, _turn;

    private bool _ready;
    private WorldMapEra _selected;
    private WorldMapFrame _map;
    private string _importNote;
    private bool _importBad;

    protected override void OnOpen()
    {
        _deleting = null;
        _search = "";
        _turn = 0;
        LoadCustom();
    }

    private void Prepare()
    {
        _ready = WorldMapData.EnsureLoaded();
        if (!_ready) return;
        _selected = WorldMapData.Eras.Concat(WorldMapData.Custom).FirstOrDefault(era => era.id == _era) ?? WorldMapData.Eras[0];
        _era = _selected.id;
        _map = EarthTerrain.Frames[Mathf.Clamp(_frame, 0, EarthTerrain.Frames.Length - 1)];
        _importNote = null;
        // 剧本定死了大小的，地图范围也照剧本
        if (_selected.HasSize && !string.IsNullOrEmpty(_selected.frame))
            _map = EarthTerrain.Frames.FirstOrDefault(item => item.id == _selected.frame) ?? _map;
        // 导入地图的自定剧本：范围照图(见 WorldMapImporter)，只选大小
        if (!WorldMapImporter.Uses(_selected)) return;
        WorldMapImporter.Loaded loaded = WorldMapImporter.Load(_selected, out string importError);
        _importBad = loaded == null;
        if (loaded != null) _map = loaded.frame;
        _importNote = loaded != null ? string.Format(LM.Get("world_map_imported_frame"), loaded.cols, loaded.rows) : LM.Get(importError);
    }

    private Vector2Int ChosenSize() => _selected.HasSize ? _selected.FixedSize : _map.sizes[Mathf.Clamp(_size, 0, _map.sizes.Length - 1)];

    // 范围由剧本定死的(导入的地图、定了大小的)不给选
    private bool FrameFixed => _importNote != null || _selected.HasSize;

    private string FrameName => _importNote != null ? LM.Get("world_map_frame_imported") : LM.Get("world_map_frame_" + _map.id);

    #region 左栏

    protected override void DrawRail()
    {
        Prepare();
        var foot = new List<(Sprite, string, UnityAction, string)>();
        if (_ready)
        {
            WorldMapEra selected = _selected;
            foot.Add(selected.Custom
                ? (ShellArt.Icon("brush"), LM.Get("world_map_custom_edit"), () => Edit(selected), null)
                : (ShellArt.Icon("brush"), LM.Get("world_map_custom_blank"), NewBlank, null));
        }
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("title"), Nation = ShellArt.DefaultNation, Name = LM.Get("world_map_title"),
            Line = LM.Get("world_map_subtitle"), Foot = foot
        }, _page, !_ready ? Array.Empty<RailNavItem>() : new[]
        {
            new RailNavItem { Id = Presets, Label = LM.Get("world_map_nav_presets"), Icon = ShellArt.Icon("title"), Count = WorldMapData.Eras.Count.ToString(), Open = Go(Presets) },
            new RailNavItem { Id = Custom, Label = LM.Get("world_map_nav_custom"), Icon = ShellArt.Icon("brush"), Count = WorldMapData.Custom.Count.ToString(), Open = Go(Custom) },
            new RailNavItem { Id = Frames, Label = LM.Get("world_map_rail_frame"), Icon = ShellArt.Icon("compass"), Open = Go(Frames) }
        });
    }

    private UnityAction Go(string page) => () => Select(() =>
    {
        _page = page;
        _turn = 0;
    });

    #endregion

    #region 右边

    protected override void DrawPage(Pane page)
    {
        if (!_ready)
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get("world_map_title"), "title").Empty("title", LM.Get("world_map_data_missing"));
            return;
        }
        List<WorldMapEra> eras = Listed();
        int pages = _page == Frames ? 1 : Mathf.Max(1, (eras.Count + PerPage - 1) / PerPage);
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        float top = DrawHead(page);
        Pane body = page.Sub(0f, top, page.W, page.H - top, "Body");
        Pane list = body.Card(0f, 0f, ListWidth, body.H, LM.Get(_page == Frames ? "world_map_rail_frame" : _page == Custom ? "world_map_custom" : "world_map_list"),
            _page == Frames ? "compass" : "list");
        if (_page == Frames) DrawFrames(list);
        else
        {
            list.Pager(list.W, -38f, _turn, pages, turn => Select(() => _turn = turn));
            DrawEras(list, eras);
        }
        DrawSelected(body.Card(ListWidth + Gap, 0f, body.W - ListWidth - Gap, body.H, _selected.Name, "title", _selected.YearText, true));
    }

    private List<WorldMapEra> Listed()
    {
        IEnumerable<WorldMapEra> eras = _page == Custom ? WorldMapData.Custom : WorldMapData.Eras;
        if (_page == Presets && _focus != 0) eras = eras.Where(era => era.East == (_focus == 1));
        if (_search.Length > 0)
            eras = eras.Where(era => (era.Name + era.YearText + era.Description).IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0);
        return eras.ToList();
    }

    private float DrawHead(Pane page)
    {
        (string, bool, UnityAction)[] chips = _page switch
        {
            Presets => new[] { "terminal_filter_all", "world_map_east", "world_map_west" }.Select((key, index) =>
                (LM.Get(key), _focus == index, (UnityAction)(() => Select(() =>
                {
                    _focus = index;
                    _turn = 0;
                })))).ToArray(),
            Custom => new (string, bool, UnityAction)[]
            {
                (LM.Get("world_map_custom_blank"), false, NewBlank),
                // 读着的世界没有文明城时导不了，点了只提示
                (LM.Get("world_map_custom_import"), false, ImportWorld),
                (LM.Get("world_map_custom_folder"), false, OpenFolder),
                (LM.Get("world_map_custom_refresh"), false, Reload)
            },
            _ => Array.Empty<(string, bool, UnityAction)>()
        };
        Vector2Int size = ChosenSize();
        float top = RealmShell.Head(page, chips, ("compass", FrameName, ShellColors.Text, _importNote), ("title", $"{size.x * 64} × {size.y * 64}", ShellColors.Text, LM.Get("world_map_rail_size")));
        if (_page != Frames)
            page.Search(chips.Sum(chip => Pane.TextWidth(chip.Item1, 15f) + 31f) + 4f, 0f, 180f, _search, LM.Get("world_map_search"), text => Select(() =>
            {
                _search = text;
                _turn = 0;
            }));
        return top;
    }

    private void DrawEras(Pane list, List<WorldMapEra> eras)
    {
        if (eras.Count == 0)
        {
            list.Empty("title", LM.Get(_page == Custom && _search.Length == 0 ? "world_map_custom_none" : "world_map_search_none"));
            if (_page == Custom && _search.Length == 0)
                list.Text(LM.Get("world_map_custom_empty"), 60f, list.H / 2f + 48f, list.W - 120f, 90f, ShellColors.Muted, 14f, TextAnchor.UpperCenter, true);
            return;
        }
        const float gap = 6f;
        float width = (list.W - 2f * gap) / 3f, height = (list.H - 2f * gap) / 3f;
        for (int i = 0; i < PerPage && _turn * PerPage + i < eras.Count; i++)
        {
            WorldMapEra era = eras[_turn * PerPage + i];
            bool on = era.id == _era;
            Pane cell = list.Cell(i % 3 * (width + gap), i / 3 * (height + gap), width, height, on);
            DrawThumb(cell, ScenarioThumbs.Of(era, 98, 70), 7f, width - 14f, height - 56f);
            cell.Text(era.Name, 4f, height - 48f, width - 8f, 22f, on ? ShellColors.Gold : ShellColors.Text, 17f, TextAnchor.MiddleCenter);
            cell.Text(string.Format(LM.Get("world_map_card_meta"), era.YearText, era.polities.Count), 4f, height - 25f, width - 8f, 18f, ShellColors.Muted, 14f,
                TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, height, () => Select(() => PickEra(era)), era.Name, era.Description);
        }
    }

    private static void DrawThumb(Pane cell, Sprite picture, float y, float width, float height)
    {
        float left = (cell.W - width) / 2f;
        cell.Fill(left, y, width, height, ShellColors.Trough);
        if (picture != null) cell.Picture(picture, left, y, width, height);
        else cell.Icon("title", cell.W / 2f - 28f, y + height / 2f - 28f, 56f, true);
        cell.Outline(left, y, width, height, ShellColors.Edge);
    }

    // 所选剧本放进各个范围的样子
    private void DrawFrames(Pane list)
    {
        if (FrameFixed)
        {
            Vector2Int own = ChosenSize();
            DrawThumb(list, ScenarioThumbs.In(_selected, _map, own, 240), 0f, list.W, list.H - 40f);
            list.Text(_importNote ?? string.Format(LM.Get("world_map_size_fixed"), own.x * 64, own.y * 64), 0f, list.H - 32f, list.W, 28f,
                _importBad ? ShellColors.Orange : ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
            return;
        }
        const float gap = 6f;
        int rows = (EarthTerrain.Frames.Length + 2) / 3;
        float width = (list.W - 2f * gap) / 3f, height = (list.H - (rows - 1) * gap) / rows;
        for (int i = 0; i < EarthTerrain.Frames.Length; i++)
        {
            int index = i;
            WorldMapFrame frame = EarthTerrain.Frames[i];
            bool on = i == _frame;
            Vector2Int size = frame.sizes[Mathf.Clamp(_size, 0, frame.sizes.Length - 1)];
            Pane cell = list.Cell(i % 3 * (width + gap), i / 3 * (height + gap), width, height, on);
            DrawThumb(cell, ScenarioThumbs.In(_selected, frame, size, 98), 7f, width - 14f, height - 56f);
            cell.Text(LM.Get("world_map_frame_" + frame.id), 4f, height - 48f, width - 8f, 22f, on ? ShellColors.Gold : ShellColors.Text, 16f, TextAnchor.MiddleCenter);
            cell.Text($"{size.x * 64} × {size.y * 64}", 4f, height - 25f, width - 8f, 18f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, height, () => Select(() => _frame = index));
        }
    }

    private void DrawSelected(Pane card)
    {
        WorldMapEra selected = _selected;
        WorldMapFrame frame = _map;
        Vector2Int size = ChosenSize();
        DrawThumb(card, ScenarioThumbs.In(selected, frame, size, 140), 0f, card.W, 190f);
        card.Hit(0f, 0f, card.W, 190f, Go(Frames), FrameName, _importNote ?? LM.Get("world_map_frame"));

        // 说明长的在自己那块里滚；自定剧本的作者、自带城表、对不上的地方接在后面
        const float foot = 34f + 8f + 40f + 24f, middle = 2f * 56f + 5f + 8f + 34f + 30f + 8f;
        float top = 198f, room = card.H - top - foot - middle;
        var notes = new List<(string text, Color32 color)> { (selected.Description, ShellColors.Text) };
        if (selected.Custom)
        {
            if (!string.IsNullOrWhiteSpace(selected.author)) notes.Add((string.Format(LM.Get("world_map_custom_author"), selected.author), ShellColors.Muted));
            if (selected.OwnWorld) notes.Add((string.Format(LM.Get("world_map_custom_own_world"), selected.cities.Count), ShellColors.Muted));
            if (_importNote != null) notes.Add((_importNote, _importBad ? ShellColors.Orange : ShellColors.Muted));
            if (selected.problems.Count > 0)
                notes.Add((string.Format(LM.Get("world_map_custom_problems"), selected.problems.Count, string.Join(LM.Get("list_separator"), selected.problems.Take(3))), ShellColors.Orange));
        }
        float wide = card.W - 14f, at = 0f;
        Pane text = card.Scroll(0f, top, card.W, room, notes.Sum(note => ShellText.HeightOf(note.text, wide) + 4f), "world_map_" + selected.id);
        foreach ((string note, Color32 color) in notes) at += text.Paragraph(0f, at, wide, note, color) + 4f;

        top += room + 8f;
        float half = (card.W - 5f) / 2f;
        int wars = selected.relations?.Count(item => item.kind == "war") ?? 0;
        card.Stat(0f, top, half, 56f, "banners", LM.Get("world_map_kpi_realms"), selected.polities.Count.ToString());
        card.Stat(half + 5f, top, half, 56f, "city", LM.Get("world_map_kpi_cities"),
            WorldMapData.CityCount(selected, frame, size, !selected.HasSize && _size == 0).ToString());
        card.Stat(0f, top + 61f, half, 56f, "swords", LM.Get("world_map_kpi_wars"), wars.ToString(), wars > 0 ? ShellColors.Red : null);
        card.Stat(half + 5f, top + 61f, half, 56f, "tablet", LM.Get("world_map_kpi_events"), (selected.events?.Count ?? 0).ToString());
        top += 125f;

        // 剧本定死了大小的不用选；别的大中小，东西、南北多少格写在页首
        card.Icon("compass", 0f, top + 1f);
        card.Text(LM.Get("world_map_rail_size"), 33f, top, 90f, 30f, ShellColors.Text, 15f);
        if (selected.HasSize) card.Text($"{size.x * 64} × {size.y * 64}", card.W - 150f, top, 150f, 30f, ShellColors.Muted, 15f, TextAnchor.MiddleRight);
        else
            card.Choice(card.W, top, Enumerable.Range(0, Mathf.Min(3, frame.sizes.Length)).Select(index =>
                (LM.Get("world_map_size_" + index), index == _size, (UnityAction)(() => Select(() => _size = index)))).ToArray());
        card.Hit(0f, top, 120f, 30f, null, LM.Get("world_map_rail_size"), string.Format(LM.Get("world_map_size_hint"), size.x * 64, size.y * 64,
            LM.Get(_size == 0 && !selected.HasSize ? "world_map_size_hint_small" : "world_map_size_hint_full")));

        // 选中自定剧本：编辑、删除它；选中预设：存为自定剧本
        top = card.H - foot + 8f;
        if (selected.Custom)
        {
            card.Button(LM.Get("world_map_custom_edit"), 0f, top, half, 34f, () => Edit(selected), true);
            card.Button(LM.Get(_deleting == selected.id ? "world_map_custom_delete_confirm" : "world_map_custom_delete"), half + 5f, top, half, 34f,
                () => Delete(selected), _deleting != selected.id, size: 14f);
        }
        else card.Button(LM.Get("world_map_custom_copy"), 0f, top, card.W, 34f, () => CopyAsCustom(selected), true);
        card.Button(LM.Get("world_map_generate"), 0f, card.H - 48f, card.W, 48f, () => WorldMapGenerator.Start(frame, _size, selected), false, true,
            LM.Get("world_map_generate"), LM.Get("world_map_replace_notice"), 20f);
    }

    #endregion

    #region 操作

    private static void LoadCustom()
    {
        WorldMapData.LoadCustom();
        ScenarioThumbs.Forget();
    }

    // 选剧本：剧本记了地图范围(自定剧本，见剧本编辑器)就换到那档
    private static void PickEra(WorldMapEra era)
    {
        _era = era.id;
        int index = Array.FindIndex(EarthTerrain.Frames, frame => frame.id == era.frame);
        if (index >= 0) _frame = index;
    }

    private static string FrameId => EarthTerrain.Frames[Mathf.Clamp(_frame, 0, EarthTerrain.Frames.Length - 1)].id;

    // 预设存为自定剧本：拷进剧本文件夹并选中它(记下现在选的地图范围)
    private void CopyAsCustom(WorldMapEra preset)
    {
        string name = WorldMapData.CopyAsCustom(preset, FrameId);
        if (name == null)
        {
            WorldTip.showNow("world_map_custom_copy_failed", true, "top", 3f);
            return;
        }
        LoadCustom();
        _era = "custom/" + name;
        WorldTip.showNow(string.Format(LM.Get("world_map_custom_copied"), Path.Combine(WorldMapData.CustomFolder, name)),
            false, "top", 5f);
        Refresh();
    }

    // 删除自定剧本：连点两下才删，删的是整个剧本文件夹，找不回来
    private void Delete(WorldMapEra custom)
    {
        if (_deleting != custom.id)
        {
            _deleting = custom.id;
            Refresh();
            return;
        }
        _deleting = null;
        string name = custom.Name;
        if (WorldMapData.DeleteCustom(custom))
        {
            _era = null;
            ScenarioThumbs.Forget();
            WorldTip.showNow(string.Format(LM.Get("world_map_custom_deleted"), name), false, "top", 3f);
        }
        else WorldTip.showNow("world_map_custom_delete_failed", true, "top", 3f);
        Refresh();
    }

    // 打开剧本编辑器(全屏，见 ScenarioEditorScreen)
    private static void Edit(WorldMapEra custom)
    {
        if (custom == null || !custom.Custom) return;
        ScrollWindow.hideAllEvent();
        ScenarioEditorScreen.Open(custom);
    }

    // 新建空白剧本：地球地图上一座城也没有，建好直接进编辑器
    private void NewBlank()
    {
        string name = ScenarioEditing.CreateBlank(FrameId);
        if (name == null)
        {
            WorldTip.showNow("world_map_custom_copy_failed", true, "top", 3f);
            return;
        }
        LoadCustom();
        _era = "custom/" + name;
        WorldMapEra created = WorldMapData.Custom.FirstOrDefault(era => era.id == _era);
        if (created != null) Edit(created);
        else Refresh();
    }

    // 从当前世界导入(用户 10-30 "现在的剧本编辑器可以导入已经设置好行政区的存档嘛"→"都做")：先在游戏里读好存档再来点，
    // 不另问什么——剧本名取世界名(重名的文件夹加 _2…)，写好就选中它、进编辑器(同「编辑剧本」)
    private void ImportWorld()
    {
        if (!ScenarioWorldExport.CanExport)
        {
            WorldTip.showNow("scenario_export_no_world", true, "top", 3f);
            return;
        }
        if (!ScenarioWorldExport.Export(ScenarioWorldExport.DefaultName(), out string name, out string error))
        {
            WorldTip.showNow(error ?? "scenario_export_failed", true, "top", 4f);
            return;
        }
        LoadCustom();
        _era = "custom/" + name;
        WorldMapEra created = WorldMapData.Custom.FirstOrDefault(era => era.id == _era);
        if (created != null)
            WorldTip.showNow(string.Format(LM.Get("world_map_custom_imported"), Path.Combine(WorldMapData.CustomFolder, name),
                created.cities?.Count ?? 0, created.polities.Count, created.polities.Sum(polity => polity.divisions?.Count ?? 0)), false, "top", 5f);
        if (created != null) Edit(created);
        else Refresh();
    }

    private static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(WorldMapData.CustomFolder);
            Application.OpenURL("file:///" + WorldMapData.CustomFolder.Replace('\\', '/'));
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][世界地图] 打不开剧本文件夹: {exception.Message}");
        }
    }

    private void Reload()
    {
        LoadCustom();
        Refresh();
    }

    private void Select(Action change)
    {
        change();
        _deleting = null;
        Refresh();
    }

    #endregion
}
