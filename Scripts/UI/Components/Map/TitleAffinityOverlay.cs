using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Components;

// 法理图层(按王国法理那几档)上的亲疏(用户 2026-12-13 "法理亲疏最好能在ui上体现出来, 特别是法理图层上")：
// 鼠标在一块法理上停稳，相邻各块就按亲疏着色——越亲越暖、越疏越冷，首府处写明「亲疏」与数(固定过的加红框)；别处压暗。
// 自家标重要度(见 TitleImportanceSystem)，同系各块(连它自己)里最重要的那块前面加星。
// 着色是一块地一个像素的贴图，盖在图层色块上、铭牌下；停的法理换了才重画。数字画在地图浮层画布上，按屏幕像素定大小
public static class TitleAffinityOverlay
{
    // 停稳多久才显示；显示着时隔多久重算；数字牌在首府下面多远
    private const float Rest = 0.5f, Refresh = 1f, Below = 26f;
    private static readonly Color32 Dim = new(18, 20, 16, 120), Own = new(255, 226, 140, 80), Clear = new(0, 0, 0, 0);
    private static readonly Color Ink = new(0.06f, 0.07f, 0.05f, 0.92f), Gold = new(0.95f, 0.76f, 0.29f), PinFrame = new(0.86f, 0.32f, 0.24f);

    private sealed class Pill
    {
        public RectTransform Root;
        public Image Frame, Fill;
        public Text Label;
    }

    private struct Link
    {
        public KingdomTitle Title;
        public TitleAffinitySystem.Parts Parts;
    }

    private static RectTransform _root;
    private static readonly List<Pill> Pills = new();
    private static int _pills;
    private static KingdomTitle _resting, _shown, _lead;
    private static float _restedAt, _at = float.NegativeInfinity;
    private static GameObject _object;
    private static SpriteRenderer _renderer;
    private static Texture2D _texture;
    private static Color32[] _pixels;
    private static List<Link> _links = new();
    private static bool _failed;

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
    }

    private static void Draw(KingdomTitle title, float scale)
    {
        if (title != _shown || Time.unscaledTime - _at > Refresh)
        {
            _shown = title;
            _at = Time.unscaledTime;
            TitleAffinitySystem.Fresh();
            _links = TitleAffinitySystem.Neighbours(title).Select(entry => new Link { Title = entry.title, Parts = entry.parts }).ToList();
            _lead = _links.Where(link => link.Parts.total >= TitleImportanceSystem.Kin).Select(link => link.Title).Append(title)
                .OrderByDescending(TitleImportanceSystem.Of).First();
            Paint(title);
        }
        if (_renderer != null && World.world.zone_calculator?.sprRnd is { } source) _renderer.enabled = source.enabled;
        // 先疏后亲，亲的压在上面
        foreach (Link link in Enumerable.Reverse(_links))
        {
            if (link.Title.isRekt() || At(link.Title) is not Vector2 at) continue;
            Put(at - new Vector2(0f, Below), (link.Title == _lead ? "★" : "") + $"{NeoModLoader.General.LM.Get("title_affinity_short")} {link.Parts.total:0}", Tint(link.Parts.total),
                link.Parts.pinned ? PinFrame : Ink, scale);
        }
        if (At(title) is Vector2 home)
            Put(home - new Vector2(0f, Below), (title == _lead ? "★" : "") + Weight(title), Gold, title.data.importance_pin != null ? PinFrame : Ink, scale);
    }

    private static void Paint(KingdomTitle title)
    {
        ZoneCalculator zones = World.world.zone_calculator;
        if (zones?.sprRnd?.sprite == null || !Ensure(zones, zones.sprRnd)) return;
        var tints = new Dictionary<KingdomTitle, Color32>();
        foreach (Link link in _links)
        {
            Color color = Tint(link.Parts.total);
            color.a = 0.72f;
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
        _renderer.sortingOrder = source.sortingOrder + 4;
        return true;
    }

    private static string Weight(KingdomTitle title) => $"{NeoModLoader.General.LM.Get("title_importance")} {TitleImportanceSystem.Of(title):0}";

    // 冷(疏) → 灰 → 暖(亲)
    public static Color Tint(float value)
    {
        Color cold = new(0.42f, 0.60f, 0.78f), plain = new(0.78f, 0.77f, 0.70f), warm = new(0.95f, 0.62f, 0.22f);
        return value < 40f ? Color.Lerp(cold, plain, value / 40f) : Color.Lerp(plain, warm, (value - 40f) / 40f);
    }

    private static Vector2? At(KingdomTitle title)
    {
        City seat = title.title_capital ?? title.city_list.FirstOrDefault();
        WorldTile tile = seat == null || seat.isRekt() ? null : seat.getTile();
        return tile == null ? null : Screen(new Vector2(tile.x, tile.y));
    }

    private static Vector2 Screen(Vector2 world) => World.world.camera.WorldToScreenPoint(new Vector3(world.x + 0.5f, world.y + 0.5f));

    private static void Put(Vector2 at, string text, Color color, Color frame, float scale)
    {
        if (_pills >= Pills.Count)
        {
            Image outer = Box(_root, "Pill");
            Image inner = Box((RectTransform)outer.transform, "Fill");
            Stretch((RectTransform)inner.transform, 2f);
            inner.color = new Color(0.12f, 0.13f, 0.10f, 0.95f);
            var labelObject = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            var rect = labelObject.GetComponent<RectTransform>();
            rect.SetParent(outer.transform, false);
            Stretch(rect, 0f);
            Text label = labelObject.GetComponent<Text>();
            label.font = MapOverlayCanvas.NameplateFont();
            label.alignment = TextAnchor.MiddleCenter;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            Pills.Add(new Pill { Root = (RectTransform)outer.transform, Frame = outer, Fill = inner, Label = label });
        }
        Pill pill = Pills[_pills++];
        pill.Root.gameObject.SetActive(true);
        pill.Frame.color = frame;
        pill.Label.color = color;
        if (pill.Label.text != text) pill.Label.text = text;
        int size = Mathf.Max(1, Mathf.RoundToInt(14f / scale));
        if (pill.Label.fontSize != size) pill.Label.fontSize = size;
        float width = pill.Label.preferredWidth * scale + 12f;
        pill.Root.position = at;
        pill.Root.sizeDelta = new Vector2(width, 21f) / scale;
        ((RectTransform)pill.Fill.transform).offsetMin = Vector2.one * (2f / scale);
        ((RectTransform)pill.Fill.transform).offsetMax = Vector2.one * (-2f / scale);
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
