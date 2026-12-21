using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Components;

// 法理图层(按王国法理那几档)上的亲疏(用户 2026-12-13 "法理亲疏最好能在ui上体现出来, 特别是法理图层上")：
// 鼠标在一块法理上停稳，相邻各块就按档着色——同系、可同省、不相干各一色，首府处挂那档的图标(固定过的加红框)；别处压暗。
// 设为地区中心的加冠(见 TitleImportanceSystem.IsCentre)。左下有图例；分数不写在图上，到法理窗口里悬停看。
// 着色是一块地一个像素的贴图，盖在图层色块上、铭牌下；停的法理换了才重画。牌子画在地图浮层画布上，按屏幕像素定大小
public static class TitleAffinityOverlay
{
    // 停稳多久才显示；显示着时隔多久重算；数字牌在首府下面多远
    private const float Rest = 0.5f, Refresh = 1f, Below = 32f;
    private static readonly Color32 Dim = new(18, 20, 16, 120), Own = new(255, 226, 140, 80), Clear = new(0, 0, 0, 0);
    private static readonly Color Ink = new(0.06f, 0.07f, 0.05f, 0.92f), Gold = new(0.95f, 0.76f, 0.29f), PinFrame = new(0.86f, 0.32f, 0.24f);
    // 图例离屏幕左边多远、底边在屏幕高的几成处(让开底下的按钮栏)
    private const float LegendLeft = 12f, LegendBottom = 0.3f;

    private sealed class Pill
    {
        public RectTransform Root;
        public Image Frame, Tone, Fill, Icon, Crown;
    }

    private struct Link
    {
        public KingdomTitle Title;
        public TitleAffinitySystem.Parts Parts;
    }

    private static RectTransform _root;
    private static readonly List<Pill> Pills = new();
    private static int _pills;
    private static KingdomTitle _resting, _shown;
    private static float _restedAt, _at = float.NegativeInfinity;
    private static GameObject _object;
    private static SpriteRenderer _renderer;
    private static Texture2D _texture;
    private static Color32[] _pixels;
    private static List<Link> _links = new();
    private static bool _failed;
    private static Pane _legend;

    public static void EnsureHost()
    {
        Canvas canvas = MapOverlayCanvas.Ensure();
        if (canvas == null || _root != null && _root.parent == canvas.transform) return;
        if (_root != null) Object.Destroy(_root.gameObject);
        Pills.Clear();
        var rootObject = new GameObject("EmpireCraftTitleAffinity", typeof(RectTransform), typeof(TitleAffinityHost));
        _root = rootObject.GetComponent<RectTransform>();
        _root.SetParent(canvas.transform, false);
        Stretch(_root, 0f);
        _legend = null;
    }

    internal static void HostLateUpdate()
    {
        _pills = 0;
        bool shown = false;
        try
        {
            Canvas canvas = MapOverlayCanvas.Current;
            KingdomTitle title = canvas == null ? null : Hovered();
            if (title != _resting)
            {
                _resting = title;
                _restedAt = Time.unscaledTime;
            }
            if (title != null && Time.unscaledTime - _restedAt >= Rest)
            {
                MapOverlayCanvas.Sync();
                shown = true;
                Draw(title, Mathf.Max(0.01f, canvas.scaleFactor));
            }
        }
        catch (Exception error)
        {
            if (!_failed) NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][法理亲疏] 图层绘制出错：{error}");
            _failed = true;
        }
        if (!shown) Hide();
        for (int i = _pills; i < Pills.Count; i++)
            if (Pills[i].Root.gameObject.activeSelf) Pills[i].Root.gameObject.SetActive(false);
    }

    private static KingdomTitle Hovered()
    {
        if (World.world?.camera == null || !Config.game_loaded || ScrollWindow.isWindowActive()) return null;
        MetaTypeAsset layer = World.world.zone_calculator?._mode_asset ?? World.world.getCachedMapMetaAsset();
        // 0 档显示的是帝国法理
        if (layer == null || layer.map_mode != MetaTypeExtension.KingdomTitle || layer.getZoneOptionState() == 0) return null;
        WorldTile tile = World.world.getMouseTilePos();
        if (tile?.zone == null) return null;
        KingdomTitle title = TitleAffinitySystem.TitleAt(tile.zone);
        return title == null || EmperorMarkerRenderer.PointerOverPanels() ? null : title;
    }

    private static void Hide()
    {
        _shown = null;
        if (_renderer != null) _renderer.enabled = false;
        if (_legend?.Rect != null && _legend.Object.activeSelf) _legend.Object.SetActive(false);
    }

    private static void Draw(KingdomTitle title, float scale)
    {
        if (title != _shown || Time.unscaledTime - _at > Refresh)
        {
            _shown = title;
            _at = Time.unscaledTime;
            TitleAffinitySystem.Fresh();
            _links = TitleAffinitySystem.Neighbours(title).Select(entry => new Link { Title = entry.title, Parts = entry.parts }).ToList();
            Paint(title);
        }
        if (_renderer != null && World.world.zone_calculator?.sprRnd is { } source) _renderer.enabled = source.enabled;
        // 先疏后亲，亲的压在上面
        foreach (Link link in Enumerable.Reverse(_links))
        {
            if (link.Title.isRekt() || At(link.Title) is not Vector2 at) continue;
            Put(at - new Vector2(0f, Below), TitleAffinitySystem.Bond(link.Parts), TitleImportanceSystem.IsCentre(link.Title), link.Parts.pinned, scale);
        }
        if (TitleImportanceSystem.IsCentre(title) && At(title) is Vector2 home) Put(home - new Vector2(0f, Below), null, true, false, scale);
        if (_links.Count > 0) ShowLegend(scale);
    }

    private static void ShowLegend(float scale)
    {
        if (_legend?.Rect == null) _legend = TitleBondView.Legend(_root, 0f, 0f);
        if (!_legend.Object.activeSelf) _legend.Object.SetActive(true);
        // 面板一像素是 Pane.K 个单位，折成屏幕像素
        _legend.Rect.localScale = Vector3.one / (Pane.K * scale);
        _legend.Rect.position = new Vector3(LegendLeft, UnityEngine.Screen.height * LegendBottom + TitleBondView.LegendHeight, _root.position.z);
    }

    private static void Paint(KingdomTitle title)
    {
        ZoneCalculator zones = World.world.zone_calculator;
        if (zones?.sprRnd?.sprite == null || !Ensure(zones, zones.sprRnd)) return;
        var tints = new Dictionary<KingdomTitle, Color32>();
        foreach (Link link in _links)
        {
            TitleBond bond = TitleAffinitySystem.Bond(link.Parts);
            Color color = TitleBondView.Tint(bond);
            color.a = bond == TitleBond.Apart ? 0.5f : 0.75f;
            tints[link.Title] = color;
        }
        tints[title] = Own;
        for (int i = 0; i < _pixels.Length; i++) _pixels[i] = Clear;
        foreach (TileZone zone in zones.zones)
        {
            KingdomTitle at = TitleAffinitySystem.TitleAt(zone);
            int index = zone.y * _texture.width + zone.x;
            if (at == null || index < 0 || index >= _pixels.Length) continue;
            _pixels[index] = tints.TryGetValue(at, out Color32 tint) ? tint : Dim;
        }
        _texture.SetPixels32(_pixels);
        _texture.Apply(false);
    }

    private static bool Ensure(ZoneCalculator zones, SpriteRenderer source)
    {
        int width = MapBox.width / 8, height = MapBox.height / 8;
        if (width <= 0 || height <= 0) return false;
        if (_object == null || _texture == null || _texture.width != width || _texture.height != height || _object.transform.parent != zones.transform)
        {
            if (_object != null) Object.Destroy(_object);
            if (_texture != null) Object.Destroy(_texture);
            _texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "EmpireCraftTitleAffinity", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            _pixels = new Color32[width * height];
            Sprite reference = source.sprite;
            var pivot = new Vector2(reference.pivot.x / reference.rect.width, reference.pivot.y / reference.rect.height);
            _object = new GameObject("EmpireCraftTitleAffinityFill");
            _object.transform.SetParent(zones.transform, false);
            _renderer = _object.AddComponent<SpriteRenderer>();
            // 一个像素盖一块地(八格)
            _renderer.sprite = Sprite.Create(_texture, new Rect(0f, 0f, width, height), pivot, reference.pixelsPerUnit / 8f);
        }
        _renderer.sortingLayerID = source.sortingLayerID;
        // 近景精细路网城外那层在 +4(见 RoadFineOverlay)，法理纹压在它上面
        _renderer.sortingOrder = source.sortingOrder + 5;
        return true;
    }

    private static Vector2? At(KingdomTitle title)
    {
        City seat = title.title_capital ?? title.city_list.FirstOrDefault();
        WorldTile tile = seat == null || seat.isRekt() ? null : seat.getTile();
        return tile == null ? null : Screen(new Vector2(tile.x, tile.y));
    }

    private static Vector2 Screen(Vector2 world) => World.world.camera.WorldToScreenPoint(new Vector3(world.x + 0.5f, world.y + 0.5f));

    // 一面牌子：档的图标，地区中心再加一顶冠；bond 为空只画冠(自家)
    private static void Put(Vector2 at, TitleBond? bond, bool centre, bool pinned, float scale)
    {
        if (_pills >= Pills.Count)
        {
            Image frame = Box(_root, "Pill"), tone = Box((RectTransform)frame.transform, "Tone"), fill = Box((RectTransform)frame.transform, "Fill");
            fill.color = new Color(0.12f, 0.13f, 0.10f, 0.95f);
            Pills.Add(new Pill
            {
                Root = (RectTransform)frame.transform, Frame = frame, Tone = tone, Fill = fill,
                Icon = Box((RectTransform)frame.transform, "Icon"), Crown = Box((RectTransform)frame.transform, "Crown")
            });
            Pills[Pills.Count - 1].Crown.sprite = ShellArt.Icon("crown");
        }
        Pill pill = Pills[_pills++];
        pill.Root.gameObject.SetActive(true);
        pill.Root.SetAsLastSibling();
        pill.Frame.color = pinned ? PinFrame : Ink;
        pill.Tone.color = bond is TitleBond known ? TitleBondView.Tint(known) : Gold;
        pill.Icon.enabled = bond != null;
        if (bond is TitleBond shown) pill.Icon.sprite = ShellArt.Icon(TitleBondView.Icon(shown));
        pill.Crown.enabled = centre;
        const float cell = 30f;
        float width = (bond != null && centre ? 2f : 1f) * cell;
        pill.Root.position = at;
        pill.Root.sizeDelta = new Vector2(width + 8f, cell + 8f) / scale;
        Stretch((RectTransform)pill.Tone.transform, 2f / scale);
        Stretch((RectTransform)pill.Fill.transform, 4f / scale);
        Spot(pill.Icon, centre ? -cell / 2f : 0f, scale);
        Spot(pill.Crown, bond != null ? cell / 2f : 0f, scale);
    }

    private static void Spot(Image image, float x, float scale)
    {
        RectTransform rect = image.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x / scale, 0f);
        rect.sizeDelta = Vector2.one * (28f / scale);
    }

    private static Image Box(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.GetComponent<RectTransform>().SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    private static void Stretch(RectTransform rect, float inset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.one * inset;
        rect.offsetMax = Vector2.one * -inset;
    }
}

public sealed class TitleAffinityHost : MonoBehaviour
{
    private void LateUpdate() => TitleAffinityOverlay.HostLateUpdate();
}
