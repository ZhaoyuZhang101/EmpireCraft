using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 自制国旗的大画布：点哪件选哪件，按住拖动移位，拖四角缩放、拖四边拉宽拉高，滚轮也缩放；拖的时候现画，松手才交出去(见 MetaColorWindow.Maker)
internal sealed class FlagBoard : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, IScrollHandler
{
    public const float Zoom = 3.75f, Wide = 120f * Zoom, High = 86f * Zoom;
    // 旗面在裁图框(120×86)里的位置；一格合多少参考稿像素
    private const float FaceX = FlagMaker.FaceX * Zoom, FaceY = (FlagMaker.FaceY - 17) * Zoom, Cell = FlagMaker.FaceW * Zoom / 60f;

    private FlagSpec _spec;
    private FlagDesign _design, _before;
    private int _picked, _pickedBefore;
    private Action<FlagDesign, int> _done;
    private Texture2D _texture;
    private Sprite _sprite;
    private RectTransform _frame;
    private enum Grip { None, Corner, Side, Edge }   // 四角缩放、左右边拉宽、上下边拉高
    private Grip _grip;
    private bool _pressed, _changed;
    private Vector2 _from, _spot;
    private float _size, _stretch, _reach, _scrolled = -1f, _drawn;
    private static Sprite _dashAcross, _dashDown;

    // 放进 box 里(左上角 x、y)；done(改过的设计或 null、选中哪件)
    public static FlagBoard Place(Pane box, float x, float y, FlagSpec spec, int picked, Action<FlagDesign, int> done)
    {
        Pane area = box.Sub(x, y, Wide, High, "FlagBoard");
        Image cloth = area.Object.AddComponent<Image>();
        var stage = area.Object.AddComponent<FlagBoard>();
        stage._texture = new Texture2D(120, 120, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        cloth.sprite = stage._sprite = Sprite.Create(stage._texture, new Rect(0, 17, 120, 86), new Vector2(0.5f, 0.5f), 100f);
        (stage._spec, stage._design, stage._picked, stage._done) = (spec.Copy(), spec.Custom, picked, done);
        stage.BuildFrame();
        stage.Redraw();
        return stage;
    }

    // 滑条拖动时先看样子，不交出去
    public void Preview(FlagDesign design)
    {
        if (Time.unscaledTime - _drawn < 0.03f) return;
        _design = design;
        Redraw();
    }

    private FlagItem Picked => _picked >= 0 && _picked < _design.items.Count ? _design.items[_picked] : null;

    private void Redraw()
    {
        _drawn = Time.unscaledTime;
        _spec.Custom = _design;
        FlagImage image = FlagForge.Flag(_spec);
        if (image == null) return;
        var pixels = new Color32[120 * 120];
        for (int y = 0; y < 120; y++)
            for (int x = 0; x < 120; x++)
            {
                int from = (y * 120 + x) * 4;   // 贴图自下而上
                pixels[(119 - y) * 120 + x] = new Color32(image.Rgba[from], image.Rgba[from + 1], image.Rgba[from + 2], image.Rgba[from + 3]);
            }
        _texture.SetPixels32(pixels);
        _texture.Apply(false);
        FlagItem item = Picked;
        (double w, double h)? bounds = item == null ? null : FlagMaker.Bounds(_design, item, _spec.Name);
        _frame.gameObject.SetActive(bounds != null);
        if (bounds is not { } size) return;
        _frame.anchoredPosition = new Vector2(FaceX + item.x * Cell, -(FaceY + item.y * Cell)) * Pane.K;
        _frame.sizeDelta = new Vector2((float)size.w * Cell + 8f, (float)size.h * Cell + 8f) * Pane.K;
        _frame.localRotation = Quaternion.Euler(0f, 0f, -item.turn);
    }

    // ───────── 选中框：虚线加四角、四边的把手 ─────────
    private void BuildFrame()
    {
        _frame = Part(transform, "Frame");
        _frame.anchorMin = _frame.anchorMax = new Vector2(0f, 1f);
        if (_dashAcross == null || _dashAcross.texture == null) (_dashAcross, _dashDown) = (Dash(8, 1), Dash(1, 8));
        Line(new Vector2(0f, 1f), new Vector2(1f, 1f), _dashAcross);
        Line(new Vector2(0f, 0f), new Vector2(1f, 0f), _dashAcross);
        Line(new Vector2(0f, 0f), new Vector2(0f, 1f), _dashDown);
        Line(new Vector2(1f, 0f), new Vector2(1f, 1f), _dashDown);
        foreach (Vector2 corner in new[] { Vector2.zero, Vector2.one, Vector2.up, Vector2.right })
        {
            Handle(corner, 14f, ShellColors.Edge);
            Handle(corner, 10f, ShellColors.Gold);
        }
        foreach (Vector2 side in new[] { new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0f), new Vector2(0.5f, 1f) })
        {
            Handle(side, 12f, ShellColors.Edge);
            Handle(side, 8f, ShellColors.Cream);
        }
    }

    private static RectTransform Part(Transform parent, string name)
    {
        var part = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        var rect = (RectTransform)part.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    private void Line(Vector2 min, Vector2 max, Sprite dash)
    {
        RectTransform rect = Part(_frame, "Dash");
        (rect.anchorMin, rect.anchorMax) = (min, max);
        rect.sizeDelta = min.x == max.x ? new Vector2(1f, 0f) : new Vector2(0f, 1f);
        rect.anchoredPosition = Vector2.zero;
        Image image = rect.gameObject.AddComponent<Image>();
        (image.sprite, image.type, image.raycastTarget) = (dash, Image.Type.Tiled, false);
    }

    private void Handle(Vector2 corner, float size, Color32 color)
    {
        RectTransform rect = Part(_frame, "Handle");
        rect.anchorMin = rect.anchorMax = corner;
        rect.sizeDelta = Vector2.one * (size * Pane.K);
        rect.anchoredPosition = Vector2.zero;
        Image image = rect.gameObject.AddComponent<Image>();
        (image.color, image.raycastTarget) = (color, false);
    }

    private static Sprite Dash(int width, int height)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
        var pixels = new Color32[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = i < 5 ? ShellColors.Gold : ShellColors.Alpha(ShellColors.Edge, 0.7f);
        texture.SetPixels32(pixels);
        texture.Apply(false);
        return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
    }

    // ───────── 点、拖、滚 ─────────
    private bool Spot(PointerEventData data, out Vector2 cell)
    {
        cell = default;
        var rect = (RectTransform)transform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, data.position, data.pressEventCamera, out Vector2 local)) return false;
        cell = (new Vector2(local.x, -local.y) / Pane.K - new Vector2(FaceX, FaceY)) / Cell;
        return true;
    }

    // 点落在这一件的框里几格(转回正的)，框多大
    private bool Inside(FlagItem item, Vector2 cell, out Grip on)
    {
        on = Grip.None;
        if (FlagMaker.Bounds(_design, item, _spec.Name) is not { } size) return false;
        float turn = item.turn * Mathf.Deg2Rad, cos = Mathf.Cos(turn), sin = Mathf.Sin(turn), dx = cell.x - item.x, dy = cell.y - item.y;
        float u = Mathf.Abs(dx * cos + dy * sin), v = Mathf.Abs(-dx * sin + dy * cos);
        float w = Mathf.Max(1.5f, (float)size.w / 2f + 0.5f), h = Mathf.Max(1.5f, (float)size.h / 2f + 0.5f), grip = Application.isMobilePlatform ? 2.6f : 1.5f;
        // 太小的不给边把手，免得按哪儿都是拉伸、挪不动
        if (Mathf.Abs(u - w) < grip && Mathf.Abs(v - h) < grip) on = Grip.Corner;
        else if (Mathf.Abs(u - w) < grip && v < grip && w > grip * 2f) on = Grip.Side;
        else if (Mathf.Abs(v - h) < grip && u < grip && h > grip * 2f) on = Grip.Edge;
        return u <= w && v <= h;
    }

    public void OnPointerDown(PointerEventData data)
    {
        if (!Spot(data, out Vector2 cell)) return;
        Settle();
        (_pressed, _grip, _changed, _before, _pickedBefore) = (true, Grip.None, false, _design, _picked);
        bool held = Picked != null && Inside(Picked, cell, out _grip) || _grip != Grip.None;
        if (!held)
        {
            _picked = -1;
            for (int i = _design.items.Count - 1; i >= 0 && _picked < 0; i--)
                if (Inside(_design.items[i], cell, out _)) _picked = i;
        }
        if (Picked is { } item)
        {
            (_from, _spot, _size, _stretch) = (cell, new Vector2(item.x, item.y), item.size, item.stretch);
            _reach = Mathf.Max(0.8f, Reach(item, cell));
        }
        if (_picked != _pickedBefore) Redraw();
    }

    // 指头离这一件正中多远：拉宽只看横的，拉高只看竖的(跟着图案转)
    private float Reach(FlagItem item, Vector2 cell)
    {
        Vector2 away = cell - _spot;
        if (_grip is Grip.None or Grip.Corner) return away.magnitude;
        float turn = item.turn * Mathf.Deg2Rad, cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
        return Mathf.Abs(_grip == Grip.Side ? away.x * cos + away.y * sin : -away.x * sin + away.y * cos);
    }

    public void OnDrag(PointerEventData data)
    {
        if (!_pressed || Picked == null || !Spot(data, out Vector2 cell)) return;
        if (!_changed && Vector2.Distance(cell, _from) < 0.35f) return;
        if (!_changed) _design = _design.Copy();
        _changed = true;
        FlagItem item = Picked;
        float times = Reach(item, cell) / _reach;
        if (_grip == Grip.Corner) item.size = Mathf.Clamp(_size * times, FlagMaker.LeastSize, FlagMaker.MostSize);
        else if (_grip != Grip.None) FlagMaker.Pull(item, _size, _stretch, _grip == Grip.Side ? times : 1f, _grip == Grip.Edge ? times : 1f);
        else
        {
            Vector2 to = _spot + cell - _from;
            // 靠近正中吸住
            item.x = Mathf.Abs(to.x - 30f) < 0.6f ? 30f : Mathf.Clamp(to.x, -6f, 66f);
            item.y = Mathf.Abs(to.y - 20f) < 0.6f ? 20f : Mathf.Clamp(to.y, -6f, 46f);
        }
        if (Time.unscaledTime - _drawn < 0.03f) return;
        // 画的是眼下这一份，下一下拖动另起一份：画好的图按设计记着签名，原地改会认错
        FlagDesign shown = _design;
        _design = shown.Copy();
        Redraw();
    }

    public void OnPointerUp(PointerEventData data)
    {
        if (!_pressed) return;
        _pressed = false;
        if (_changed) _done?.Invoke(_design, _picked);
        else if (_picked != _pickedBefore) _done?.Invoke(null, _picked);
    }

    public void OnScroll(PointerEventData data)
    {
        if (_pressed || Picked == null) return;
        _design = _design.Copy();
        Picked.size = Mathf.Clamp(Picked.size * (data.scrollDelta.y > 0f ? 1.07f : 1f / 1.07f), FlagMaker.LeastSize, FlagMaker.MostSize);
        _scrolled = Time.unscaledTime;
        Redraw();
    }

    private void Update()
    {
        if (_scrolled >= 0f && Time.unscaledTime - _scrolled > 0.35f) Settle();
    }

    // 滚轮停了才交出去
    private void Settle()
    {
        if (_scrolled < 0f) return;
        _scrolled = -1f;
        _done?.Invoke(_design, _picked);
    }

    private void OnDestroy()
    {
        if (_sprite != null) Destroy(_sprite);
        if (_texture != null) Destroy(_texture);
    }
}

// 能按住拖的滑条：拖的时候报 live，松手报 done；给了 paint 就把整条涂成渐变(色相、浓淡、明暗)
internal sealed class DragBar : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
{
    private float _width, _value;
    private RectTransform _knob, _fill;
    private Action<float> _live, _done;

    public static void Place(Pane pane, float x, float y, float width, float value, Action<float> live, Action<float> done, Func<float, Color32> paint = null)
    {
        Pane area = pane.Sub(x, y, width, 26f, "DragBar");
        var bar = area.Object.AddComponent<DragBar>();
        (bar._width, bar._live, bar._done) = (width, live, done);
        area.Fill(0f, 7f, width, 12f, ShellColors.Edge);
        if (paint != null)
        {
            const int steps = 32;
            float part = (width - 4f) / steps;
            for (int i = 0; i < steps; i++) area.Fill(2f + i * part, 9f, part + 0.5f, 8f, paint((i + 0.5f) / steps));
        }
        else
        {
            area.Fill(2f, 9f, width - 4f, 8f, ShellColors.Trough);
            Pane fill = area.Sub(2f, 9f, 1f, 8f, "Fill");
            fill.Object.AddComponent<Image>().color = ShellColors.Brass;
            bar._fill = fill.Rect;
        }
        Pane knob = area.Sub(0f, 2f, 10f, 22f, "Knob");
        knob.Fill(0f, 0f, 10f, 22f, ShellColors.Edge);
        knob.Fill(2f, 2f, 6f, 18f, ShellColors.Cream);
        bar._knob = knob.Rect;
        foreach (Graphic graphic in area.Object.GetComponentsInChildren<Graphic>()) graphic.raycastTarget = false;
        // 接点按的透明块单独一个物体：底上画过格子的那块已经有一个图形组件，再加一个加不上
        area.Sub(0f, 0f, width, 26f, "Catcher").Object.AddComponent<Image>().color = Color.clear;
        bar.Show(value);
    }

    private void Show(float value)
    {
        _value = Mathf.Clamp01(value);
        _knob.anchoredPosition = new Vector2(_value * (_width - 10f) * Pane.K, _knob.anchoredPosition.y);
        if (_fill != null) _fill.sizeDelta = new Vector2(Mathf.Max(0f, _value * (_width - 10f)) * Pane.K, _fill.sizeDelta.y);
    }

    public void OnPointerDown(PointerEventData data) => Slide(data);
    public void OnDrag(PointerEventData data) => Slide(data);
    public void OnPointerUp(PointerEventData data) => _done?.Invoke(_value);

    private void Slide(PointerEventData data)
    {
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, data.position, data.pressEventCamera, out Vector2 local)) return;
        Show((local.x / Pane.K - 5f) / (_width - 10f));
        _live?.Invoke(_value);
    }
}
