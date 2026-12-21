using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell;

// 竖屏时浮在地图与窗口上面的一层：国牌、神力面板、「正在用」条、点开的说明。
// 自建画布，底座缩放成屏幕正中 390 宽的一列，Pane 的坐标照写；横屏时整层关着
public sealed class TallCanvas : MonoBehaviour
{
    // 高过原版窗口(5)与主界面(2)，低于原版提示(32767)与模组全屏界面(30000)
    private const int Order = 30;
    private const string BarPath = "CanvasBottom/BottomElements/BottomElementsMover/TabsButtons";

    private static TallCanvas _instance;
    private static readonly Vector3[] Corners = new Vector3[4];

    private Canvas _canvas;
    private RectTransform _host, _map, _top;
    private RectTransform _bar;
    private int _layout = -1;

    public static void Ensure()
    {
        if (_instance != null) return;
        var root = new GameObject("EmpireCraft Tall", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(TallCanvas));
        DontDestroyOnLoad(root);
    }

    // 地图上的东西(国牌、面板、正在用)放这层；说明条放 Over，总在最上
    public static Pane Map(string name) => Layer(_instance._map, name);
    public static Pane Over(string name) => Layer(_instance._top, name);

    private static Pane Layer(Transform parent, string name) => Pane.Create(parent, 0f, 0f, TallLayout.W, TallLayout.H, name);

    private void Awake()
    {
        _instance = this;
        _canvas = GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = Order;
        _host = Column("Column", transform);
        _map = Column("Map", _host);
        _top = Column("Over", _host);
    }

    private static RectTransform Column(string name, Transform parent)
    {
        RectTransform rect = FullScreen.Child(name, parent);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = Vector2.zero;
        return rect;
    }

    // 原版神力栏(连页签)占了屏底多高(设计像素)；它收下去时按零算
    public static float BarHeight()
    {
        if (_instance == null || CanvasMain.instance == null) return 0f;
        if (_instance._bar == null) _instance._bar = CanvasMain.instance.canvas_ui.transform.Find(BarPath) as RectTransform;
        if (_instance._bar == null) return TallLayout.Bottom;
        _instance._bar.GetWorldCorners(Corners);
        return Mathf.Clamp(Corners[1].y * TallLayout.W / Mathf.Max(1f, TallLayout.ColumnPx), TallLayout.Bottom, TallLayout.H * 0.4f);
    }

    private void Update()
    {
        bool on = TallLayout.On && CanvasMain.instance != null && !FullScreen.IsOpen && !SmoothLoader.isLoading() && !Config.ui_main_hidden;
        if (_canvas.enabled != on)
        {
            _canvas.enabled = on;
            if (!on) CloseAll();
        }
        if (_layout != TallLayout.Version)
        {
            _layout = TallLayout.Version;
            CloseAll();
            MainTab.ShowDrawerButton(TallLayout.On);
            if (TallLayout.On) Fit();
        }
        if (!on) return;
        NationPlate.Tick();
        PowerDrawer.Tick();
        TallNote.Tick();
    }

    private void Fit()
    {
        _canvas.scaleFactor = TallLayout.ColumnPx / (TallLayout.W * Pane.K);
        var size = new Vector2(TallLayout.W * Pane.K, TallLayout.H * Pane.K);
        _host.sizeDelta = _map.sizeDelta = _top.sizeDelta = size;
    }

    private static void CloseAll()
    {
        NationPlate.Close();
        PowerDrawer.Close();
        TallNote.Hide();
    }
}
