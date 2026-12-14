using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 全屏界面(城池全图 CityPlanScreen、法理台 DeJureDeskScreen)共用的搭法：自建一块盖在原版界面之上的画布，
// 按 1600×900 参考、只照高度缩放；深色底板铺满接住射线，点不到地图、放不了神力。
// 这块画布盖在原版提示框上面，用不了悬停框，说明写到底部状态栏(见 Tap、HoverLine)
public static class FullScreen
{
    public const float RefWidth = 1600f, RefHeight = 900f;

    private static readonly Color Backdrop = new Color(0.06f, 0.07f, 0.07f, 0.92f);

    private static GameObject _open;

    // 有全屏界面开着(地图上的牌子、选框让开)
    public static bool IsOpen => _open != null;

    // 指着的那一格的说明
    public static string HoverLine { get; private set; }

    public static GameObject Create<THost>(string name) where THost : MonoBehaviour
    {
        var root = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(THost));
        Object.DontDestroyOnLoad(root);
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // 盖过原版各层界面(窗口、提示)
        canvas.sortingOrder = 30000;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        RectTransform backdrop = Child("Backdrop", root.transform);
        Place(backdrop, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Fill(backdrop, Backdrop, true);
        HoverLine = null;
        return _open = root;
    }

    public static RectTransform Child(string name, Transform parent)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        return rect;
    }

    public static void Place(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }

    public static Image Fill(RectTransform rect, Color color, bool raycast = false)
    {
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    // 外壳的面板(Pane)按参考稿像素量、每像素半个界面单位；这块画布一单位就是一像素，所以放它的底座放大一倍。
    // 钉在上沿的左角或右角(右角的面板往左量，x 给负的)
    public static RectTransform Host(Transform parent, string name, bool right)
    {
        RectTransform rect = Child(name, parent);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(right ? 1f : 0f, 1f);
        rect.sizeDelta = Vector2.zero;
        rect.anchoredPosition = Vector2.zero;
        rect.localScale = new Vector3(1f / Pane.K, 1f / Pane.K, 1f);
        return rect;
    }

    public static void Empty(Transform host)
    {
        for (int i = host.childCount - 1; i >= 0; i--) Object.Destroy(host.GetChild(i).gameObject);
    }

    // 铺满父物体(四边各让 from、to)的一行像素字
    public static PixelLabel Label(Transform parent, string name, float size, Color32 color, TextAnchor anchor, Vector2 from, Vector2 to, bool wrap = false)
    {
        RectTransform rect = Child(name, parent);
        Place(rect, Vector2.zero, Vector2.one, from, to);
        PixelLabel label = rect.gameObject.AddComponent<PixelLabel>();
        label.Setup("", size, color, anchor, wrap);
        return label;
    }

    // 整格可点，指着时状态栏写 tip；点完取消选中，免得空格、回车又按一次
    public static void Tap(Pane cell, UnityAction action, string tip)
    {
        Pane holder = cell.Sub(0f, 0f, cell.W, cell.H, "Tap");
        Image area = holder.Object.AddComponent<Image>();
        area.color = Color.clear;
        holder.Object.AddComponent<FullScreenHover>().Text = tip;
        if (action == null) return;
        UIHelper.MakeClickable(holder.Object, () =>
        {
            EventSystem.current?.SetSelectedGameObject(null);
            action();
        });
    }

    internal static void Hover(string text, bool on)
    {
        if (on) HoverLine = text;
        else if (HoverLine == text) HoverLine = null;
    }
}

// 指着一格时把它的说明送到状态栏
public sealed class FullScreenHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public string Text;

    public void OnPointerEnter(PointerEventData data) => FullScreen.Hover(Text, true);
    public void OnPointerExit(PointerEventData data) => FullScreen.Hover(Text, false);
    private void OnDisable() => FullScreen.Hover(Text, false);
}

// 指着一块(连它里面的格子)时叫一声，离开再叫一声；里面的格子各有自己的说明
public sealed class FullScreenPeek : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public global::System.Action<bool> Shown;

    public void OnPointerEnter(PointerEventData data) => Shown?.Invoke(true);
    public void OnPointerExit(PointerEventData data) => Shown?.Invoke(false);
}

// 能缩放、拖动的一块图：content 按世界格 (X0, Y0) 起、W×H 格摆在视口里；滚轮以光标为中心缩放，右键、中键(panLeft 时连左键)拖动平移
public sealed class MapView
{
    private readonly RectTransform _viewport, _content;
    private int _x0, _y0, _w, _h, _autoFit, _dragButton = -1;
    private Vector2 _center, _dragLast;

    public MapView(RectTransform viewport, RectTransform content)
    {
        _viewport = viewport;
        _content = content;
    }

    // 每格多少画布单位；Version 每挪动、缩放一次加一
    public float Zoom { get; private set; } = 1f;
    public int Version { get; private set; }
    public bool Panning => _dragButton >= 0;

    public void Bounds(int x0, int y0, int width, int height)
    {
        _x0 = x0;
        _y0 = y0;
        _w = width;
        _h = height;
        Layout();
    }

    // 接下来几帧跟着视口大小整图适配(画布头一帧还没量好尺寸)
    public void FitSoon() => _autoFit = 3;

    public void Tick()
    {
        if (_autoFit <= 0) return;
        _autoFit--;
        Fit();
    }

    private float FitZoom()
    {
        Rect view = _viewport.rect;
        return _w <= 0 || view.width < 2f || view.height < 2f ? 0f : Mathf.Min(view.width / _w, view.height / _h);
    }

    // 整张图正好装进视口
    public void Fit()
    {
        float fit = FitZoom();
        if (fit <= 0f) return;
        Zoom = fit * 0.97f;
        _center = new Vector2(_x0 + _w / 2f, _y0 + _h / 2f);
        Layout();
    }

    // 对准一片，四周留边
    public void Focus(Rect area)
    {
        float fit = FitZoom();
        if (fit <= 0f) return;
        _autoFit = 0;
        Rect view = _viewport.rect;
        float zoom = Mathf.Min(view.width / Mathf.Max(1f, area.width), view.height / Mathf.Max(1f, area.height)) * 0.4f;
        Zoom = Mathf.Clamp(zoom, fit, Mathf.Max(fit, 12f));
        _center = area.center;
        Layout();
    }

    // 以光标为中心缩放：光标下那一格缩放前后不动；最小到整图一半大，最大到一格 36 单位(或整图两倍)
    private void ZoomAt(Vector2 screen, float factor)
    {
        float fit = FitZoom();
        if (fit <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, screen, null, out Vector2 local)) return;
        _autoFit = 0;
        local -= _viewport.rect.center;
        Vector2 world = _center + local / Zoom;
        Zoom = Mathf.Clamp(Zoom * factor, fit * 0.5f, Mathf.Max(fit * 2f, 36f));
        _center = world - local / Zoom;
        Layout();
    }

    public void HandleMouse(Vector2 mouse, bool inside, bool panLeft)
    {
        float wheel = Input.mouseScrollDelta.y;
        if (inside && Mathf.Abs(wheel) > 0.01f) ZoomAt(mouse, Mathf.Pow(1.2f, wheel));
        if (_dragButton < 0)
        {
            int button = Input.GetMouseButtonDown(1) ? 1 : Input.GetMouseButtonDown(2) ? 2 : Input.GetMouseButtonDown(0) && panLeft ? 0 : -1;
            if (button >= 0 && inside && RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, mouse, null, out _dragLast))
            {
                _dragButton = button;
                _autoFit = 0;
            }
        }
        else if (!Input.GetMouseButton(_dragButton)) _dragButton = -1;
        else if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, mouse, null, out Vector2 local) && local != _dragLast)
        {
            _center -= (local - _dragLast) / Zoom;
            _dragLast = local;
            Layout();
        }
    }

    // 屏幕点 → 世界格坐标(带小数)；Overlay 画布不传相机
    public bool ScreenToWorld(Vector2 screen, out Vector2 world)
    {
        world = default;
        if (Zoom <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, screen, null, out Vector2 local)) return false;
        world = _center + (local - _viewport.rect.center) / Zoom;
        return true;
    }

    // 世界格坐标 → 视口正中量起的位置
    public Vector2 WorldToView(Vector2 world) => (world - _center) * Zoom;

    // 按视图摆图：中心别拖出整图
    public void Layout()
    {
        if (_content == null || _w <= 0) return;
        _center.x = Mathf.Clamp(_center.x, _x0, _x0 + _w);
        _center.y = Mathf.Clamp(_center.y, _y0, _y0 + _h);
        _content.sizeDelta = new Vector2(_w * Zoom, _h * Zoom);
        _content.anchoredPosition = (new Vector2(_x0 + _w / 2f, _y0 + _h / 2f) - _center) * Zoom;
        Version++;
    }
}
