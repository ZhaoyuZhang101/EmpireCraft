using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 城池全图(用户 2026-10-28 "能不能在宽窗口直接显示这个城镇的形状和完整城市样式, 然后允许玩家随意修改"，确认示意后要
// "窗口全屏，整座城显示完整")：自建一块全屏画布(不用 ScrollWindow，那个窗口大小固定)，盖在原版界面之上，深色底板挡住地图点击——
//   左「城池全图」：打开时缩放到整座城连同城郊村镇田路都看得见(纹理见 CityPlanEditing.RenderPreview)；滚轮以光标为中心缩放，
//     右键、中键拖动平移(选「查看」时左键也拖)；左边工具栏四组图标(2026-12-13 换统一外壳重排)——
//       规划：查看、城区、宫城、中轴·城门、城墙、护城河、坊市疏密、换个样子、古迹拆留；看全城、撤销、交还规矩(五秒内再点一次才交还)在标题行；
//         城区按住拖着刷，一笔只记一步撤销；宫城工具下右键点一下宫城交还规矩；
//       营建、村镇、道路(用户 2026-10-28 "修建的建筑都会改变实际人口也会影响城市功能的"，"道路可以自动链接也可以手动"，
//         "画完村镇和城市后可以一键自动连接")：市集、寺庙、书院、兵营、码头、拆(点城区里一块地) | 村、镇、关、厂区(小/中/大)、
//         毁弃(点本城城郊一格) | 画路、擦路(按住拖，笔刷 3×3)、一键连路(立即)；营建都是真盖真拆，不能撤销。
//     规划走 CityPlanEditing、营建走 CityPlanEditing/CityPlanWorks，返回的提示写在底部状态栏；改不了时工具栏变灰、状态栏写原因，右栏照常能用；指着工具时状态栏写它的全名与用法；
//   右窄栏(可收成一道边)：概况、营建、城貌，取数与按钮同城市窗口的营建页(CityOverviewWindow)；
//   纯净地图下街道一级点主城城区、「城貌」神力点城打开(见 MapLabelOverlay.HandleClick、SettlementPowers.ClickRestyle)，
//   城市窗口里「全景」「规划」也打开；Esc、右上角关闭；城没了、换存档时自己关掉。
public static class CityPlanScreen
{
    // 规划：查看、城区、宫城、中轴；营建：功能建筑(种类见 _buildKind)、拆、村镇(种类见 _settleKind)、毁弃、画路、擦路
    // (营建的都排在 Building 及以后，见 ToolHint)
    private enum Tool { View, Zone, Palace, Axis, Building, Demolish, Settle, Raze, Road, RoadErase }

    // 功能建筑与村镇的种类(CityPlanEditing.PlaceBuilding、CityPlanWorks.PlaceSettlement 认的名字，按钮文字 city_plan_ui_b_ + 名字)
    private static readonly string[] BuildKinds = { "market", "temple", "library", "barracks", "docks" };
    private static readonly string[] SettleKinds = { "village", "town", "fort" };
    private static readonly string[] FactoryKinds = { "factory_small", "factory_medium", "factory_large" };

    // 画布按 1600×900 参考、只照高度缩放：1080p 下一单位 1.2 像素，正文 15 号约 18 像素高；宽屏、窄屏高度都是 900 单位
    private const float RefWidth = 1600f, RefHeight = 900f;
    private const float HeaderHeight = 52f, StatusHeight = 30f, Margin = 10f, ToolWidth = 230f, SideWidth = 320f, SideFolded = 30f,
        BodyHeight = RefHeight - HeaderHeight - StatusHeight - 14f;
    private const float RenderSeconds = 5f, PanelSeconds = 1f, ConfirmSeconds = 5f, MessageSeconds = 6f;
    // 拖着刷城区时每块地都改一次，全图(一次几十到一百多毫秒)至多每 0.3 秒重画一次，松手立刻补画
    private const float StrokeRenderSeconds = 0.3f;
    // 按下到松开挪动不超过这么多屏幕像素算点一下(宫城、中轴、功能建筑、拆、村镇、毁弃)
    private const float ClickSlop = 6f;
    // 画路、擦路的笔刷半径(格)：1 即光标所在格连同四周一圈，3×3
    private const int RoadBrush = 1;
    // 地块标记：能并入/划出、眼下是城区、归本城、能盖眼下选的功能建筑(只在功能建筑工具下问)
    private const int FlagEditable = 1, FlagTown = 2, FlagOwn = 4, FlagAllowed = 8;

    private static readonly Color Backdrop = new Color(0.06f, 0.07f, 0.07f, 0.92f);
    private static readonly Color MapBack = new Color(0.04f, 0.05f, 0.04f, 1f);

    // 叠加层(每格一像素)：城区——可并入的淡绿、可划出的淡红、地块网格；宫城——本城的地淡金、现宫城红底金边；中轴——现中轴两条金线；
    // 功能建筑——能盖的城区地块淡绿；拆——本城城区淡红；村镇、毁弃——本城城郊淡绿、城区灰；画路、擦路——本城领地淡黄
    private static readonly Color32 Clear = new Color32(0, 0, 0, 0);
    private static readonly Color32 GridLine = new Color32(255, 255, 255, 34);
    private static readonly Color32 AddTint = new Color32(90, 220, 110, 46);
    private static readonly Color32 EraseTint = new Color32(235, 90, 70, 40);
    private static readonly Color32 OwnTint = new Color32(240, 200, 90, 34);
    private static readonly Color32 TownGray = new Color32(150, 150, 150, 72);
    private static readonly Color32 RoadTint = new Color32(250, 228, 100, 40);
    private static readonly Color32 PalaceFill = new Color32(220, 60, 50, 110);
    private static readonly Color32 AxisLine = new Color32(255, 214, 90, 120);
    // 光标下：地块描边与底色、中轴十字、村镇落点、路的笔刷
    private static readonly Color32 AddEdge = new Color32(110, 255, 130, 235), AddFill = new Color32(110, 255, 130, 70);
    private static readonly Color32 EraseEdge = new Color32(255, 110, 90, 235), EraseFill = new Color32(255, 110, 90, 70);
    private static readonly Color32 LockedEdge = new Color32(170, 170, 170, 200), LockedFill = new Color32(120, 120, 120, 50);
    private static readonly Color32 PalaceEdge = new Color32(255, 210, 90, 235), PalaceHover = new Color32(255, 210, 90, 70);
    private static readonly Color32 CrossLine = new Color32(255, 255, 255, 90), CrossCenter = new Color32(255, 230, 120, 255);
    private static readonly Color32 RoadBrushColor = new Color32(255, 225, 110, 170), RoadEraseColor = new Color32(255, 110, 90, 170);

    private static GameObject _root;
    private static RectTransform _canvasRect, _mapArea, _side, _strip, _viewport, _tip, _toolHost, _titleHost;
    private static RawImage _map, _over;
    private static PixelLabel _title, _subtitle, _status, _tipText, _empty, _mapHint;
    private static ShellPaint _header;
    // 工具栏、右栏上回画的样子：没变就不重画
    private static string _toolKey, _panelKey, _hoverText;

    private static City _city;
    private static long _cityId = -1L;
    private static bool _folded;
    private static Tool _tool = Tool.View;
    // 功能建筑工具盖哪种；村镇工具建哪种("factory" 是厂区，档位见 _factory：0 小、1 中、2 大，关窗也记着)
    private static string _buildKind = "market", _settleKind = "village";
    private static int _factory;
    private static bool _editable;
    private static string _reason, _message, _option, _styleLine;
    private static float _messageAt = -100f, _renderedAt = -100f, _panelAt = -100f, _resetArmedAt = -100f;

    // 预览纹理与它对着的世界格范围(纹理第 0 行是最下面一格 y0)
    private static Texture2D _preview, _overlay;
    private static int _x0, _y0, _w, _h, _scale = 1, _revision = int.MinValue, _renderSerial, _planKey;
    // 营建、换城貌之后下一帧补画一次
    private static bool _renderDue;
    // 视图：视口中心对着的世界格坐标、每格多少画布单位；打开后头几帧跟着视口大小整图适配(画布头一帧还没量好尺寸)
    private static Vector2 _center;
    private static float _zoom = 1f;
    private static int _autoFit;

    // 叠加层：底层随工具、重渲变才重建，光标换地块(中轴换格)只在底层上补画
    private static Color32[] _base, _pixels;
    // 刷城区改了某块地：只把那块重问一遍、底层重铺(全图等限流的重画)
    private static bool _baseDirty;
    private static int _baseSerial = -1, _hoverKey = int.MinValue, _palaceZone = -1;
    private static Tool _baseTool = Tool.View;
    // 底层按哪种功能建筑铺的(能不能盖随种类变，换种类也得重建)
    private static string _baseKind;
    private static readonly Dictionary<int, int> ZoneFlags = new Dictionary<int, int>();

    // 鼠标：平移用哪个键、上一帧的视口坐标；左键按下的位置；城区、路拖着画时的模式与上一处
    private static WorldTile _hoverTile;
    private static int _dragButton = -1;
    private static Vector2 _dragLast, _pressAt, _rightAt, _paintWorld;
    private static bool _pressed, _rightPressed, _painting, _paintAdd;
    private static TileZone _paintZone;
    // 拖着画路(擦路)：这一笔是路不是城区；笔刷扫过的格(一笔里每格只问一次)；铺上(擦掉)了几格；笔刷中心上一格
    private static bool _roading;
    private static readonly HashSet<int> RoadDone = new HashSet<int>();
    private static int _roadCount, _roadLast = int.MinValue;

    // 悬停提示里这块地的建筑(CityPlanEditing.ZoneInfo)：同一块地、没改动时至多每秒问一次
    private static string _infoText;
    private static int _infoZone = int.MinValue, _infoRevision;
    private static float _infoAt = -100f;

    public static bool IsOpen => _root != null;

    public static void Open(City city)
    {
        if (city?.data == null || city.isRekt()) return;
        Close();
        _city = city;
        _cityId = city.data.id;
        _tool = Tool.View;
        try
        {
            Build();
            Fold(_folded);
            _autoFit = 3;
            Rerender();
            RefreshToolbar();
            RefreshPanel();
            UpdateStatus();
        }
        catch (global::System.Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 城池全图打开失败: {exception}");
            Close();
        }
    }

    public static void Close()
    {
        EndPaint();
        if (_root != null) Object.Destroy(_root);
        if (_preview != null) Object.Destroy(_preview);
        if (_overlay != null) Object.Destroy(_overlay);
        _root = null;
        _preview = _overlay = null;
        _map = _over = null;
        _city = null;
        _cityId = -1L;
        _base = _pixels = null;
        _w = _h = 0;
        _baseSerial = -1;
        _hoverKey = int.MinValue;
        _hoverTile = null;
        _dragButton = -1;
        _pressed = _rightPressed = _renderDue = _baseDirty = false;
        _paintZone = null;
        _message = null;
        _resetArmedAt = -100f;
        _revision = int.MinValue;
        _baseKind = null;
        _infoText = null;
        _infoZone = int.MinValue;
        _toolKey = _panelKey = _hoverText = null;
        ZoneFlags.Clear();
    }

    #region 搭界面

    private static void Build()
    {
        _root = new GameObject("EmpireCraftCityPlanScreen", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
            typeof(GraphicRaycaster), typeof(CityPlanScreenHost));
        Object.DontDestroyOnLoad(_root);
        Canvas canvas = _root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        // 盖过原版各层界面(窗口、提示)
        canvas.sortingOrder = 30000;
        CanvasScaler scaler = _root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        _canvasRect = (RectTransform)_root.transform;

        // 底板：铺满全屏接住射线，原版 World.world.isOverUI() 为真，点不到地图、放不了神力
        RectTransform backdrop = Child("Backdrop", _canvasRect);
        Place(backdrop, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        Fill(backdrop, Backdrop, true);

        // 标题行：城池 · 城名，国家 · 现城貌；右边看全城、撤销、交还规矩、关闭(见 RefreshToolbar)
        RectTransform header = Child("Header", _canvasRect);
        Place(header, new Vector2(0f, 1f), Vector2.one, new Vector2(Margin, 4f - HeaderHeight), new Vector2(-Margin, -4f));
        _header = ShellPaint.Attach(header.gameObject, ShellStyle.Header);
        _title = Label(header, "Title", 22f, ShellColors.Cream, TextAnchor.MiddleLeft, new Vector2(14f, 0f), Vector2.zero);
        Place(_title.rectTransform, Vector2.zero, new Vector2(0f, 1f), new Vector2(14f, 0f), new Vector2(430f, 0f));
        _subtitle = Label(header, "Subtitle", 15f, ShellColors.Text, TextAnchor.MiddleLeft, new Vector2(440f, 0f), new Vector2(-360f, 0f));
        _titleHost = Host(header, "Actions", true);

        // 底部状态栏：操作提示、各操作返回的提示、改不了的原因、指着的工具叫什么
        RectTransform status = Child("Status", _canvasRect);
        Place(status, Vector2.zero, new Vector2(1f, 0f), new Vector2(Margin, 4f), new Vector2(-Margin, 4f + StatusHeight));
        ShellPaint.Attach(status.gameObject, ShellStyle.Cell);
        _status = Label(status, "Text", 15f, ShellColors.Text, TextAnchor.MiddleLeft, new Vector2(12f, 0f), new Vector2(-12f, 0f));

        RectTransform body = Child("Body", _canvasRect);
        Place(body, Vector2.zero, Vector2.one, new Vector2(Margin, StatusHeight + 9f), new Vector2(-Margin, -HeaderHeight));
        _toolHost = Host(body, "Tools", false);
        BuildMap(body);
        _side = Host(body, "Side", true);
        // 收起后剩的一道边：点开再展开
        _strip = Host(body, "SideStrip", true);
        Pane strip = Pane.Create(_strip, -SideFolded, 0f, SideFolded, BodyHeight, "Strip").Style(ShellStyle.Card);
        strip.Text("‹", 0f, 0f, SideFolded, BodyHeight, ShellColors.Gold, 20f, TextAnchor.MiddleCenter);
        Tap(strip, () => Fold(false), LM.Get("city_plan_ui_overview"));
        _strip.gameObject.SetActive(false);

        // 光标旁的小提示(并入、划出、挪宫城……)，大小随字(见 UpdateTip)
        _tip = Child("Tip", _canvasRect);
        _tip.anchorMin = _tip.anchorMax = new Vector2(0.5f, 0.5f);
        _tip.pivot = new Vector2(0f, 1f);
        ShellPaint.Attach(_tip.gameObject, ShellStyle.Slot);
        _tipText = Label(_tip, "Text", 15f, ShellColors.Text, TextAnchor.MiddleLeft, new Vector2(9f, 4f), new Vector2(0f, -4f));
        _tip.gameObject.SetActive(false);
    }

    private static void BuildMap(RectTransform body)
    {
        _mapArea = Child("MapArea", body);
        Place(_mapArea, Vector2.zero, Vector2.one, new Vector2(ToolWidth + Margin, 0f), new Vector2(-(SideWidth + Margin), 0f));
        ShellPaint.Attach(_mapArea.gameObject, ShellStyle.CardOn);
        Label(_mapArea, "MapTitle", 17f, ShellColors.Gold, TextAnchor.MiddleLeft, new Vector2(12f, BodyHeight - 36f), new Vector2(-12f, -4f)).Text =
            LM.Get("city_plan_ui_map");
        _mapHint = Label(_mapArea, "MapHint", 14f, ShellColors.Muted, TextAnchor.MiddleRight, new Vector2(120f, BodyHeight - 36f), new Vector2(-12f, -4f));
        _mapHint.Text = LM.Get("city_plan_ui_map_hint");

        // 视口：裁掉放大后伸出去的部分；预览与叠加层同尺寸叠在一起，按视图摆放(见 Layout)
        _viewport = Child("Viewport", _mapArea);
        Place(_viewport, Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -38f));
        Fill(_viewport, MapBack, true);
        _viewport.gameObject.AddComponent<RectMask2D>();
        RectTransform preview = Child("Preview", _viewport);
        preview.anchorMin = preview.anchorMax = preview.pivot = new Vector2(0.5f, 0.5f);
        _map = preview.gameObject.AddComponent<RawImage>();
        _map.raycastTarget = false;
        _map.enabled = false;
        RectTransform overlay = Child("Overlay", preview);
        Place(overlay, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        _over = overlay.gameObject.AddComponent<RawImage>();
        _over.raycastTarget = false;
        _over.enabled = false;
        _empty = Label(_viewport, "Empty", 18f, ShellColors.Muted, TextAnchor.MiddleCenter, new Vector2(40f, 40f), new Vector2(-40f, -40f), true);
    }

    private static RectTransform Child(string name, Transform parent)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        return rect;
    }

    private static void Place(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }

    private static Image Fill(RectTransform rect, Color color, bool raycast = false)
    {
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    // 外壳的面板(Pane)按参考稿像素量、每像素半个界面单位；这块画布一单位就是一像素，所以放它的底座放大一倍。
    // 钉在上沿的左角或右角(右角的面板往左量，x 给负的)
    private static RectTransform Host(Transform parent, string name, bool right)
    {
        RectTransform rect = Child(name, parent);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(right ? 1f : 0f, 1f);
        rect.sizeDelta = Vector2.zero;
        rect.anchoredPosition = Vector2.zero;
        rect.localScale = new Vector3(1f / Pane.K, 1f / Pane.K, 1f);
        return rect;
    }

    private static void Empty(Transform host)
    {
        for (int i = host.childCount - 1; i >= 0; i--) Object.Destroy(host.GetChild(i).gameObject);
    }

    // 铺满父物体(四边各让 from、to)的一行像素字
    private static PixelLabel Label(Transform parent, string name, float size, Color32 color, TextAnchor anchor, Vector2 from, Vector2 to, bool wrap = false)
    {
        RectTransform rect = Child(name, parent);
        Place(rect, Vector2.zero, Vector2.one, from, to);
        PixelLabel label = rect.gameObject.AddComponent<PixelLabel>();
        label.Setup("", size, color, anchor, wrap);
        return label;
    }

    // 整格可点，指着时状态栏写 tip(这块画布盖在原版提示框上面，用不了悬停框)；点完取消选中，免得空格、回车又按一次
    private static void Tap(Pane cell, UnityAction action, string tip)
    {
        Pane holder = cell.Sub(0f, 0f, cell.W, cell.H, "Tap");
        Image area = holder.Object.AddComponent<Image>();
        area.color = Color.clear;
        holder.Object.AddComponent<CityPlanHover>().Text = tip;
        if (action == null) return;
        UIHelper.MakeClickable(holder.Object, () =>
        {
            EventSystem.current?.SetSelectedGameObject(null);
            action();
        });
    }

    internal static void Hover(string text, bool on)
    {
        if (on) _hoverText = text;
        else if (_hoverText == text) _hoverText = null;
    }

    private static void Fold(bool folded)
    {
        _folded = folded;
        if (_side == null) return;
        _side.gameObject.SetActive(!folded);
        _strip.gameObject.SetActive(folded);
        _mapArea.offsetMax = new Vector2(-((folded ? SideFolded : SideWidth) + Margin), 0f);
        Layout();
    }

    #endregion

    #region 每帧

    internal static void Tick(CityPlanScreenHost host)
    {
        if (_root == null || host == null || host.gameObject != _root) return;
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
            return;
        }
        if (!Alive(out bool gone))
        {
            Close();
            if (gone) WorldTip.showNow(LM.Get("city_style_none"), false, "top", 3f);
            return;
        }
        try
        {
            float now = Time.unscaledTime;
            // 城自己长大、改建(平面图指纹变了)：每秒比一次，至多每 5 秒重画一次
            if (now - _panelAt >= PanelSeconds)
            {
                RefreshPanel();
                RefreshToolbar();
                if (now - _renderedAt >= RenderSeconds && CityPlanEditing.PlanKey(_city) != _planKey) _renderDue = true;
            }
            // 改了就重画(拖着刷城区时限流，松手立刻补)
            if (_renderDue || CityPlanEditing.Revision != _revision && (!_painting || now - _renderedAt >= StrokeRenderSeconds))
            {
                Rerender();
                RefreshToolbar();
            }
            if (_autoFit > 0)
            {
                _autoFit--;
                Fit();
            }
            if (_resetArmedAt > 0f && now - _resetArmedAt > ConfirmSeconds)
            {
                _resetArmedAt = -100f;
                RefreshToolbar();
            }
            HandleMouse();
            UpdateOverlay();
            UpdateTip();
            UpdateStatus();
        }
        catch (global::System.Exception exception)
        {
            // 出错就关掉，免得全屏盖着回不去
            LogService.LogWarning($"[EmpireCraft] 城池全图出错，已关闭: {exception}");
            Close();
        }
    }

    // 城还在、还是打开时那座(换存档、重新生成世界后城对象换了，或正在清场、读档)
    private static bool Alive(out bool gone)
    {
        gone = false;
        if (ModClass.IS_CLEAR || SmoothLoader.isLoading() || World.world?.cities == null) return false;
        City now = World.world.cities.get(_cityId);
        if (now != null && now == _city && now.data != null && !now.isRekt()) return true;
        gone = now == null || now == _city;
        return false;
    }

    private static void HandleMouse()
    {
        Vector2 mouse = Input.mousePosition;
        bool inside = RectTransformUtility.RectangleContainsScreenPoint(_viewport, mouse, null);
        int tx = 0, ty = 0;
        bool onTile = inside && TileAt(mouse, out tx, out ty);
        _hoverTile = onTile ? World.world.GetTile(tx, ty) : null;
        TileZone zone = _hoverTile?.zone;

        // 滚轮：以光标为中心缩放
        float wheel = Input.mouseScrollDelta.y;
        if (inside && Mathf.Abs(wheel) > 0.01f) ZoomAt(mouse, Mathf.Pow(1.2f, wheel));

        // 平移：右键、中键拖动；选「查看」(或改不了)时左键也拖
        bool leftPans = _tool == Tool.View || !_editable;
        if (_dragButton < 0)
        {
            int button = Input.GetMouseButtonDown(1) ? 1 : Input.GetMouseButtonDown(2) ? 2
                : Input.GetMouseButtonDown(0) && leftPans ? 0 : -1;
            if (button >= 0 && inside && RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, mouse, null, out _dragLast))
            {
                _dragButton = button;
                _autoFit = 0;
            }
        }
        else if (!Input.GetMouseButton(_dragButton)) _dragButton = -1;
        else if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, mouse, null, out Vector2 local))
        {
            _center -= (local - _dragLast) / _zoom;
            _dragLast = local;
            Layout();
        }

        // 宫城工具下右键点一下(没拖)：宫城交还规矩
        if (Input.GetMouseButtonDown(1) && inside)
        {
            _rightPressed = true;
            _rightAt = mouse;
        }
        if (Input.GetMouseButtonUp(1) && _rightPressed)
        {
            _rightPressed = false;
            if (_tool == Tool.Palace && _editable && (mouse - _rightAt).sqrMagnitude <= ClickSlop * ClickSlop)
                Act(CityPlanEditing.MovePalace(_city, null) ?? LM.Get("city_plan_palace_auto"));
        }

        if (leftPans)
        {
            _pressed = false;
            EndPaint();
            return;
        }
        if (Input.GetMouseButtonDown(0) && inside)
        {
            _pressed = true;
            _pressAt = mouse;
            // 城区：头一块定"画"还是"擦"，当场切换；按住拖的这一笔只记一步撤销
            if (_tool == Tool.Zone && zone != null && ScreenToWorld(mouse, out _paintWorld))
            {
                EndPaint();
                _painting = true;
                _paintAdd = !CityPlanEditing.InTown(_city, zone);
                _paintZone = zone;
                CityPlanEditing.BeginStroke(_city);
                PaintZone(zone);
            }
            // 画路、擦路：按下就在光标处刷一笔刷，拖着一路刷(营建不记撤销，不开 BeginStroke)
            else if ((_tool == Tool.Road || _tool == Tool.RoadErase) && onTile && ScreenToWorld(mouse, out _paintWorld))
            {
                EndPaint();
                _painting = _roading = true;
                _paintAdd = _tool == Tool.Road;
                RoadDone.Clear();
                _roadCount = 0;
                _roadLast = int.MinValue;
                Brush(tx, ty);
            }
        }
        // 拖到视口外(看不见的地方)不画，只跟着记位置
        if (_painting)
        {
            if (!Input.GetMouseButton(0)) EndPaint();
            else if (inside) PaintTo(mouse);
            else ScreenToWorld(mouse, out _paintWorld);
        }
        if (!Input.GetMouseButtonUp(0) || !_pressed) return;
        _pressed = false;
        if (!onTile || (mouse - _pressAt).sqrMagnitude > ClickSlop * ClickSlop) return;
        switch (_tool)
        {
            case Tool.Palace when zone != null:
                Act(CityPlanEditing.MovePalace(_city, zone));
                break;
            case Tool.Axis:
                Act(CityPlanEditing.MoveAxis(_city, tx, ty));
                break;
            case Tool.Building when zone != null:
                Works(CityPlanEditing.PlaceBuilding(_city, zone, _buildKind));
                break;
            case Tool.Demolish when zone != null:
                Works(CityPlanEditing.Demolish(_city, zone));
                break;
            case Tool.Settle when _hoverTile != null:
                Works(CityPlanWorks.PlaceSettlement(_city, _hoverTile, SettleKind()));
                break;
            case Tool.Raze when _hoverTile != null:
                Works(CityPlanWorks.Raze(_city, _hoverTile));
                break;
        }
    }

    // 拖着画城区(路)：从上一处到光标逐段取格(一帧挪得远也不漏地块、不断路)；城区只动与这回模式不符、又能改的地块，
    // 路每过一格(间隔一格取点，3×3 笔刷连得上)刷一次笔刷
    private static void PaintTo(Vector2 screen)
    {
        if (!ScreenToWorld(screen, out Vector2 world)) return;
        float stride = _roading ? 1f : 2f;
        int steps = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(_paintWorld, world) / stride), 1, 512);
        for (int i = 1; i <= steps; i++)
        {
            Vector2 at = Vector2.Lerp(_paintWorld, world, i / (float)steps);
            int x = Mathf.FloorToInt(at.x), y = Mathf.FloorToInt(at.y);
            if (x < _x0 || y < _y0 || x >= _x0 + _w || y >= _y0 + _h) continue;
            if (_roading)
            {
                Brush(x, y);
                continue;
            }
            TileZone zone = World.world.GetTile(x, y)?.zone;
            if (zone == null || zone == _paintZone) continue;
            _paintZone = zone;
            if (CityPlanEditing.InTown(_city, zone) != _paintAdd && CityPlanEditing.ZoneEditable(_city, zone)) PaintZone(zone);
        }
        _paintWorld = world;
    }

    // 并入/划出一块；改成了就让叠加层只重问这一块(拒绝时也有提示，改没改看 Revision)
    private static void PaintZone(TileZone zone)
    {
        int before = CityPlanEditing.Revision;
        Act(CityPlanEditing.ToggleZone(_city, zone));
        if (CityPlanEditing.Revision == before) return;
        ZoneFlags.Remove(zone.id);
        _baseDirty = true;
    }

    // 路的笔刷：以 (cx, cy) 为中心 (2·RoadBrush+1)² 格，每格调一次 PaintRoad/EraseRoad(一笔里同一格只调一次)；
    // 铺上(擦掉)了就数一格，预览等 Revision 变了按限流重画(见 Tick)
    private static void Brush(int cx, int cy)
    {
        int center = cx * 65536 + cy;
        if (center == _roadLast) return;
        _roadLast = center;
        for (int dy = -RoadBrush; dy <= RoadBrush; dy++)
        for (int dx = -RoadBrush; dx <= RoadBrush; dx++)
        {
            int x = cx + dx, y = cy + dy;
            if (x < _x0 || y < _y0 || x >= _x0 + _w || y >= _y0 + _h || !RoadDone.Add(x * 65536 + y)) continue;
            WorldTile tile = World.world.GetTile(x, y);
            if (tile == null) continue;
            if (_paintAdd ? CityPlanWorks.PaintRoad(_city, tile) : CityPlanWorks.EraseRoad(_city, tile)) _roadCount++;
        }
    }

    // 一笔画完(松手、换工具、关窗)：城区整笔记作一步撤销(见 CityPlanEditing.BeginStroke)，路这一笔说一句铺了(擦了)几格；全图下一帧补画
    private static void EndPaint()
    {
        if (!_painting) return;
        _painting = false;
        _paintZone = null;
        _panelAt = -100f;
        if (!_roading)
        {
            CityPlanEditing.EndStroke();
            return;
        }
        _roading = false;
        RoadDone.Clear();
        _roadLast = int.MinValue;
        Say(_roadCount > 0 ? string.Format(LM.Get(_paintAdd ? "city_plan_ui_road_painted" : "city_plan_ui_road_erased"), _roadCount)
            : LM.Get(_paintAdd ? "city_plan_ui_road_none" : "city_plan_ui_road_erase_none"));
    }

    // 屏幕点 → 预览上的格：RawImage 局部点 → 纹理像素 → 世界格(x0 + px/scale, y0 + py/scale)；Overlay 画布不传相机
    private static bool TileAt(Vector2 screen, out int x, out int y)
    {
        x = y = 0;
        if (_preview == null || _w <= 0) return false;
        RectTransform rect = _map.rectTransform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, screen, null, out Vector2 local)) return false;
        Rect r = rect.rect;
        if (r.width <= 0f || r.height <= 0f) return false;
        float u = (local.x - r.xMin) / r.width, v = (local.y - r.yMin) / r.height;
        if (u < 0f || v < 0f || u >= 1f || v >= 1f) return false;
        int scale = Mathf.Max(1, _scale);
        x = _x0 + Mathf.FloorToInt(u * _preview.width) / scale;
        y = _y0 + Mathf.FloorToInt(v * _preview.height) / scale;
        return x < _x0 + _w && y < _y0 + _h;
    }

    // 屏幕点 → 世界格坐标(带小数，视口中心对着 _center)
    private static bool ScreenToWorld(Vector2 screen, out Vector2 world)
    {
        world = default;
        if (_zoom <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, screen, null, out Vector2 local))
            return false;
        world = _center + (local - _viewport.rect.center) / _zoom;
        return true;
    }

    #endregion

    #region 视图

    // 换纹理(打开、改了、定时)：视图按世界格记，城长大、范围变了也不跳
    private static void Rerender()
    {
        _renderedAt = Time.unscaledTime;
        _revision = CityPlanEditing.Revision;
        _renderDue = false;
        _renderSerial++;
        Texture2D texture = CityPlanEditing.RenderPreview(_city, out int x0, out int y0, out int width, out int height, out int scale);
        _planKey = CityPlanEditing.PlanKey(_city);
        if (_preview != null && _preview != texture) Object.Destroy(_preview);
        _preview = texture;
        if (texture == null || width <= 0 || height <= 0)
        {
            _w = _h = 0;
            _map.enabled = _over.enabled = false;
            CityPlanEditing.Editable(_city, out string reason);
            _empty.Text = string.IsNullOrEmpty(reason) ? LM.Get("city_plan_ui_no_preview") : reason;
            return;
        }
        if (_w <= 0) _autoFit = 3;
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        _map.texture = texture;
        _map.enabled = true;
        _empty.Text = "";
        // 城太大、全图只画了城心附近时，标题行右边写一句(见 CityPlanEditing.PreviewNote)
        string note = CityPlanEditing.PreviewNote;
        _mapHint.Text = string.IsNullOrEmpty(note) ? LM.Get("city_plan_ui_map_hint") : note.ColorString("#E9A85B");
        _x0 = x0;
        _y0 = y0;
        _w = width;
        _h = height;
        _scale = Mathf.Max(1, scale);
        Layout();
    }

    private static float FitZoom()
    {
        Rect view = _viewport.rect;
        return _w <= 0 || view.width < 2f || view.height < 2f ? 0f : Mathf.Min(view.width / _w, view.height / _h);
    }

    // 看全城：整座城(连同城郊)正好装进视口
    private static void Fit()
    {
        float fit = FitZoom();
        if (fit <= 0f) return;
        _zoom = fit * 0.97f;
        _center = new Vector2(_x0 + _w / 2f, _y0 + _h / 2f);
        Layout();
    }

    // 以光标为中心缩放：光标下那一格缩放前后不动；最小到整图一半大，最大到一格 36 单位(或整图两倍)
    private static void ZoomAt(Vector2 screen, float factor)
    {
        float fit = FitZoom();
        if (fit <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(_viewport, screen, null, out Vector2 local)) return;
        _autoFit = 0;
        local -= _viewport.rect.center;
        Vector2 world = _center + local / _zoom;
        _zoom = Mathf.Clamp(_zoom * factor, fit * 0.5f, Mathf.Max(fit * 2f, 36f));
        _center = world - local / _zoom;
        Layout();
    }

    // 按视图摆预览：中心别拖出整图
    private static void Layout()
    {
        if (_map == null || _w <= 0) return;
        _center.x = Mathf.Clamp(_center.x, _x0, _x0 + _w);
        _center.y = Mathf.Clamp(_center.y, _y0, _y0 + _h);
        RectTransform rect = _map.rectTransform;
        rect.sizeDelta = new Vector2(_w * _zoom, _h * _zoom);
        rect.anchoredPosition = (new Vector2(_x0 + _w / 2f, _y0 + _h / 2f) - _center) * _zoom;
    }

    #endregion

    #region 叠加层

    private static void UpdateOverlay()
    {
        if (_over == null) return;
        if (_tool == Tool.View || !_editable || _preview == null || _w <= 0)
        {
            if (_over.enabled) _over.enabled = false;
            return;
        }
        bool fresh = _baseSerial != _renderSerial || _baseTool != _tool || _baseKind != BaseKind() || _base == null;
        bool rebuilt = fresh || _baseDirty;
        if (rebuilt) BuildBase(fresh);
        int hover = HoverKey();
        if (!rebuilt && hover == _hoverKey && _over.enabled) return;
        _hoverKey = hover;
        _base.CopyTo(_pixels, 0);
        DrawHover();
        _overlay.SetPixels32(_pixels);
        _overlay.Apply(false);
        _over.texture = _overlay;
        _over.enabled = true;
    }

    // 底层按哪种功能建筑铺(只有功能建筑工具的底层随种类变)
    private static string BaseKind() => _tool == Tool.Building ? _buildKind : null;

    // 底层：每格一像素铺满预览范围；fresh(重画过、换了工具或功能建筑种类)时各地块重新问一遍
    private static void BuildBase(bool fresh)
    {
        _baseDirty = false;
        _baseSerial = _renderSerial;
        _baseTool = _tool;
        _baseKind = BaseKind();
        if (_overlay == null || _overlay.width != _w || _overlay.height != _h)
        {
            if (_overlay != null) Object.Destroy(_overlay);
            _overlay = new Texture2D(_w, _h, TextureFormat.RGBA32, false)
            {
                name = "EmpireCraftCityPlanScreen", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
        }
        int count = _w * _h;
        if (_base == null || _base.Length != count)
        {
            _base = new Color32[count];
            _pixels = new Color32[count];
        }
        if (fresh) ZoneFlags.Clear();
        var state = CityPlanEditing.State(_city);
        _palaceZone = state.palaceZone;
        MapBox world = World.world;
        int size = Config.CITY_ZONE_SIZE;
        for (int y = 0; y < _h; y++)
        for (int x = 0; x < _w; x++)
        {
            WorldTile tile = world.GetTile(_x0 + x, _y0 + y);
            TileZone zone = tile?.zone;
            Color32 color = Clear;
            if (zone != null)
            {
                int lx = tile.x - zone.x * size, ly = tile.y - zone.y * size;
                bool grid = lx == 0 || ly == 0;
                switch (_tool)
                {
                    case Tool.Zone:
                    {
                        int flags = Flags(zone);
                        if ((flags & FlagEditable) != 0) color = (flags & FlagTown) != 0 ? EraseTint : AddTint;
                        if (grid) color = GridLine;
                        break;
                    }
                    case Tool.Palace:
                        if (zone.id == state.palaceZone)
                            color = grid || lx == size - 1 || ly == size - 1 ? PalaceEdge : PalaceFill;
                        else if (zone.city == _city) color = grid ? GridLine : OwnTint;
                        break;
                    case Tool.Axis:
                        if (state.axis && (tile.x == state.axisX || tile.y == state.axisY)) color = AxisLine;
                        break;
                    // 功能建筑：能盖的地块淡绿；拆：本城城区淡红；都带地块网格
                    case Tool.Building:
                        if ((Flags(zone) & FlagAllowed) != 0) color = AddTint;
                        if (grid) color = GridLine;
                        break;
                    case Tool.Demolish:
                    {
                        int flags = Flags(zone);
                        if ((flags & (FlagOwn | FlagTown)) == (FlagOwn | FlagTown)) color = EraseTint;
                        if (grid) color = GridLine;
                        break;
                    }
                    // 村镇、毁弃：本城城郊淡绿、城区灰
                    case Tool.Settle:
                    case Tool.Raze:
                    {
                        int flags = Flags(zone);
                        if ((flags & FlagOwn) != 0) color = (flags & FlagTown) != 0 ? TownGray : AddTint;
                        break;
                    }
                    // 画路、擦路：本城领地淡黄
                    case Tool.Road:
                    case Tool.RoadErase:
                        if (zone.city == _city) color = RoadTint;
                        break;
                }
            }
            _base[y * _w + x] = color;
        }
    }

    // 这块地能不能改、眼下是不是城区、归不归本城、能不能盖眼下选的功能建筑(一次底层重建里每块地只问一次；
    // 换工具、换种类、重画都清掉重问，见 UpdateOverlay)
    private static int Flags(TileZone zone)
    {
        if (zone == null) return 0;
        if (ZoneFlags.TryGetValue(zone.id, out int flags)) return flags;
        flags = (CityPlanEditing.ZoneEditable(_city, zone) ? FlagEditable : 0) | (CityPlanEditing.InTown(_city, zone) ? FlagTown : 0) |
                (zone.city == _city ? FlagOwn : 0);
        if (_tool == Tool.Building && (flags & FlagOwn) != 0 && CityPlanEditing.BuildingAllowed(_city, zone, _buildKind)) flags |= FlagAllowed;
        ZoneFlags[zone.id] = flags;
        return flags;
    }

    // 点格的工具(中轴、村镇、毁弃、路)按格换，点地块的按地块换
    private static bool TileTool => _tool is Tool.Axis or Tool.Settle or Tool.Raze or Tool.Road or Tool.RoadErase;

    private static int HoverKey() => _hoverTile == null ? -1
        : TileTool ? _hoverTile.x * 65536 + _hoverTile.y : _hoverTile.zone?.id ?? -1;

    private static void DrawHover()
    {
        TileZone zone = _hoverTile?.zone;
        if (zone == null) return;
        switch (_tool)
        {
            case Tool.Zone:
            {
                int flags = Flags(zone);
                bool editable = (flags & FlagEditable) != 0, town = (flags & FlagTown) != 0;
                OutlineZone(zone, !editable ? LockedEdge : town ? EraseEdge : AddEdge, !editable ? LockedFill : town ? EraseFill : AddFill);
                break;
            }
            case Tool.Palace:
                OutlineZone(zone, zone.city == _city ? PalaceEdge : LockedEdge, zone.city == _city ? PalaceHover : LockedFill);
                break;
            case Tool.Axis:
            {
                int hx = _hoverTile.x - _x0, hy = _hoverTile.y - _y0;
                if (hx < 0 || hy < 0 || hx >= _w || hy >= _h) return;
                for (int x = 0; x < _w; x++) _pixels[hy * _w + x] = CrossLine;
                for (int y = 0; y < _h; y++) _pixels[y * _w + hx] = CrossLine;
                _pixels[hy * _w + hx] = CrossCenter;
                break;
            }
            // 功能建筑：能盖绿边、盖不了灰边；拆：本城城区红边，别处灰边
            case Tool.Building:
            {
                bool allowed = (Flags(zone) & FlagAllowed) != 0;
                OutlineZone(zone, allowed ? AddEdge : LockedEdge, allowed ? AddFill : LockedFill);
                break;
            }
            case Tool.Demolish:
            {
                bool town = (Flags(zone) & (FlagOwn | FlagTown)) == (FlagOwn | FlagTown);
                OutlineZone(zone, town ? EraseEdge : LockedEdge, town ? EraseFill : LockedFill);
                break;
            }
            // 村镇、毁弃：本城城郊的地块描边(村镇绿、毁弃红)，城区与别处灰；光标那一格点亮(落点)
            case Tool.Settle:
            case Tool.Raze:
            {
                int flags = Flags(zone);
                bool suburb = (flags & FlagOwn) != 0 && (flags & FlagTown) == 0, settle = _tool == Tool.Settle;
                OutlineZone(zone, !suburb ? LockedEdge : settle ? AddEdge : EraseEdge, !suburb ? LockedFill : settle ? AddFill : EraseFill);
                int hx = _hoverTile.x - _x0, hy = _hoverTile.y - _y0;
                if (hx >= 0 && hy >= 0 && hx < _w && hy < _h) _pixels[hy * _w + hx] = CrossCenter;
                break;
            }
            // 画路、擦路：笔刷那 3×3 格
            case Tool.Road:
            case Tool.RoadErase:
            {
                Color32 brush = _tool == Tool.Road ? RoadBrushColor : RoadEraseColor;
                for (int dy = -RoadBrush; dy <= RoadBrush; dy++)
                for (int dx = -RoadBrush; dx <= RoadBrush; dx++)
                {
                    int x = _hoverTile.x + dx - _x0, y = _hoverTile.y + dy - _y0;
                    if (x >= 0 && y >= 0 && x < _w && y < _h) _pixels[y * _w + x] = brush;
                }
                break;
            }
        }
    }

    // 一块地描边、铺底
    private static void OutlineZone(TileZone zone, Color32 edge, Color32 fill)
    {
        if (zone?.tiles == null) return;
        int size = Config.CITY_ZONE_SIZE;
        foreach (WorldTile tile in zone.tiles)
        {
            if (tile == null) continue;
            int x = tile.x - _x0, y = tile.y - _y0;
            if (x < 0 || y < 0 || x >= _w || y >= _h) continue;
            int lx = tile.x - zone.x * size, ly = tile.y - zone.y * size;
            _pixels[y * _w + x] = lx == 0 || ly == 0 || lx == size - 1 || ly == size - 1 ? edge : fill;
        }
    }

    private static void UpdateTip()
    {
        string text = _dragButton < 0 && _editable ? TipText() : null;
        if (string.IsNullOrEmpty(text))
        {
            if (_tip.gameObject.activeSelf) _tip.gameObject.SetActive(false);
            return;
        }
        if (_tipText.Text != text)
        {
            _tipText.Text = text;
            _tip.sizeDelta = new Vector2(PixelFont.Measure(text, 15f) + 22f, PixelLabel.HeightOf(text, 15f, 4000f) + 12f);
        }
        if (!_tip.gameObject.activeSelf) _tip.gameObject.SetActive(true);
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, Input.mousePosition, null, out Vector2 local)) return;
        // 靠右边时提示翻到光标左边(多了一行建筑，提示可能更宽，按实际宽度算)
        bool flip = local.x > _canvasRect.rect.xMax - Mathf.Max(280f, _tip.rect.width + 24f);
        _tip.pivot = new Vector2(flip ? 1f : 0f, 1f);
        _tip.anchoredPosition = local + new Vector2(flip ? -14f : 18f, -18f);
    }

    private static string TipText()
    {
        TileZone zone = _hoverTile?.zone;
        if (zone == null) return null;
        switch (_tool)
        {
            case Tool.Zone:
            {
                int flags = Flags(zone);
                return WithInfo(zone, LM.Get((flags & FlagEditable) == 0 ? "city_plan_ui_tip_locked"
                    : (flags & FlagTown) != 0 ? "city_plan_ui_tip_remove" : "city_plan_ui_tip_add"));
            }
            case Tool.Palace:
                return LM.Get(zone.id == _palaceZone ? "city_plan_ui_tip_palace_here"
                    : zone.city == _city ? "city_plan_ui_tip_palace" : "city_plan_ui_tip_not_own");
            case Tool.Axis:
                return LM.Get("city_plan_ui_tip_axis");
            case Tool.Building:
                if (zone.city != _city) return LM.Get("city_plan_ui_tip_not_own");
                return WithInfo(zone, string.Format(LM.Get((Flags(zone) & FlagAllowed) != 0 ? "city_plan_ui_tip_build" : "city_plan_ui_tip_build_no"),
                    LM.Get("city_plan_ui_b_" + _buildKind)));
            case Tool.Demolish:
                if (zone.city != _city) return LM.Get("city_plan_ui_tip_not_own");
                return WithInfo(zone, LM.Get("city_plan_ui_tip_demolish"));
            case Tool.Settle:
            case Tool.Raze:
            {
                if (zone.city != _city) return LM.Get("city_plan_ui_tip_not_own");
                bool town = (Flags(zone) & FlagTown) != 0, settle = _tool == Tool.Settle;
                if (town) return LM.Get(settle ? "city_plan_ui_tip_settle_town" : "city_plan_ui_tip_raze_town");
                return settle ? string.Format(LM.Get("city_plan_ui_tip_settle"), SettleName()) : LM.Get("city_plan_ui_tip_raze");
            }
            default:
                return null;
        }
    }

    // 悬停提示下面再写一行这块地的建筑(CityPlanEditing.ZoneInfo；没有就不写)
    private static string WithInfo(TileZone zone, string line)
    {
        float now = Time.unscaledTime;
        if (zone.id != _infoZone || _infoRevision != CityPlanEditing.Revision || now - _infoAt >= PanelSeconds)
        {
            _infoZone = zone.id;
            _infoRevision = CityPlanEditing.Revision;
            _infoAt = now;
            _infoText = CityPlanEditing.ZoneInfo(_city, zone);
        }
        return string.IsNullOrEmpty(_infoText) ? line : line + "\n" + _infoText.ColorString("#B9C4C8");
    }

    #endregion

    #region 工具与右栏

    private static void SetTool(Tool tool)
    {
        _tool = tool;
        _pressed = false;
        EndPaint();
        _hoverKey = int.MinValue;
        _message = null;
        RefreshToolbar();
    }

    // 各改动返回的提示写进状态栏(null 表示没变)；工具栏跟着刷新，预览等 Revision 变了下一帧重画
    private static void Act(string tip)
    {
        if (!string.IsNullOrEmpty(tip)) Say(tip);
        RefreshToolbar();
    }

    // 营建(功能建筑、拆、村镇、毁弃、连路)：同 Act，人口、民居、城区容量跟着变，右栏当场刷新
    private static void Works(string tip)
    {
        Act(tip);
        RefreshPanel();
    }

    // 村镇工具眼下建哪种(厂区按档)、叫什么；厂区按钮上带当前档
    private static string SettleKind() => _settleKind == "factory" ? FactoryKinds[Mathf.Clamp(_factory, 0, FactoryKinds.Length - 1)] : _settleKind;

    private static string SettleName() => _settleKind == "factory" ? FactoryLabel() : LM.Get("city_plan_ui_s_" + _settleKind);

    private static string FactoryLabel() =>
        string.Format(LM.Get("city_plan_ui_s_factory"), LM.Get("city_plan_ui_s_factory_" + Mathf.Clamp(_factory, 0, FactoryKinds.Length - 1)));

    private static void Say(string text)
    {
        _message = text;
        _messageAt = Time.unscaledTime;
    }

    // 交还规矩：五秒内再点一次才执行(同营宫殿的二次确认)
    private static void ClickReset()
    {
        if (_city == null) return;
        if (_resetArmedAt > 0f && Time.unscaledTime - _resetArmedAt <= ConfirmSeconds)
        {
            _resetArmedAt = -100f;
            CityPlanEditing.Reset(_city);
            Say(LM.Get("city_plan_ui_reset_done"));
        }
        else
        {
            _resetArmedAt = Time.unscaledTime;
            Say(LM.Get("city_plan_ui_reset_confirm"));
        }
        RefreshToolbar();
    }

    private static string OnOff(string key, bool on) =>
        string.Format(LM.Get("city_plan_ui_toggle"), LM.Get(key), LM.Get(on ? "city_plan_ui_on" : "city_plan_ui_off"));

    // 工具栏：能不能改、城墙护城河中轴开没开、坊市哪一档；跟上回画的一样就不动
    private static void RefreshToolbar()
    {
        if (_toolHost == null || _city == null) return;
        _editable = CityPlanEditing.Editable(_city, out _reason);
        if (!_editable && _tool != Tool.View)
        {
            _tool = Tool.View;
            _pressed = false;
            EndPaint();
        }
        var state = CityPlanEditing.State(_city);
        _palaceZone = state.palaceZone;
        bool armed = _resetArmedAt > 0f && Time.unscaledTime - _resetArmedAt <= ConfirmSeconds;
        bool manual = CityPlanEditing.IsManual(_city), modern = PureMapPatch.ModernStateCity(_city);
        int blocks = Mathf.Clamp(state.blocks, 0, 2);
        string key = $"{_editable}|{_tool}|{_buildKind}|{_settleKind}|{_factory}|{state.walls}|{state.moat}|{state.axis}|{blocks}|{armed}|{manual}|{modern}|" +
                     HeritageLabel();
        if (key == _toolKey) return;
        _toolKey = key;

        Empty(_titleHost);
        Pane head = Pane.Create(_titleHost, -350f, 5f, 344f, 34f, "HeadActions");
        void Action(string text, float x, float width, UnityAction action, bool enabled, bool hot = false)
        {
            head.Button(text, x, 1f, width, 32f, null, !hot, enabled, null, null, 15f);
            Tap(head.Sub(x, 1f, width, 32f), enabled ? action : null, text);
        }
        Action(LM.Get("city_plan_ui_fit"), 0f, 96f, Fit, true);
        // 撤销只撤规划；营建是真盖真拆，提示里顺带说一句撤不回
        Action(LM.Get("city_plan_ui_undo"), 102f, 84f, () =>
        {
            if (_city == null) return;
            Say(LM.Get(CityPlanEditing.Undo(_city) ? "city_plan_ui_undo_done" : "city_plan_ui_undo_none") + "  " +
                LM.Get("city_plan_ui_works_no_undo").ColorString("#8FA0A8"));
            RefreshToolbar();
        }, _editable);
        Action(LM.Get("city_plan_ui_reset"), 192f, 106f, ClickReset, _editable && manual, armed);
        Action("×", 306f, 34f, Close, true);

        Empty(_toolHost);
        Pane bar = Pane.Create(_toolHost, 0f, 0f, ToolWidth, BodyHeight, "ToolBar").Style(ShellStyle.Card);
        const float wide = (ToolWidth - 22f - 10f) / 3f, tall = 70f;
        float top = 8f;
        int slot = 0;
        void Group(string caption)
        {
            if (slot > 0) top += ((slot + 2) / 3) * (tall + 5f) + 5f;
            slot = 0;
            bar.Text(caption, 11f, top, ToolWidth - 22f, 24f, ShellColors.Gold, 15f);
            top += 26f;
        }
        // 一格工具：on 选着(描金)，lit 是开着的(灰的就是关着)；指着时状态栏写全名
        void Tile(string icon, string text, bool on, UnityAction action, bool lit = true, bool enabled = true, string tip = null,
            bool always = false)
        {
            enabled &= _editable || always;
            Pane cell = bar.Cell(11f + slot % 3 * (wide + 5f), top + slot / 3 * (tall + 5f), wide, tall, on);
            slot++;
            cell.Icon(icon, (wide - 34f) / 2f, 7f, 34f, !lit || !enabled);
            cell.Text(text, 2f, 45f, wide - 4f, 20f, !enabled ? ShellColors.Locked : on ? ShellColors.Gold : lit ? ShellColors.Text : ShellColors.Muted, 13f,
                TextAnchor.MiddleCenter);
            Tap(cell, enabled ? action : null, tip ?? text);
        }

        Group(LM.Get("city_plan_ui_row_plan"));
        Tile("compass", LM.Get("city_plan_ui_tool_view"), _tool == Tool.View, () => SetTool(Tool.View), tip: LM.Get("city_plan_ui_hint_view"), always: true);
        Tile("city", LM.Get("city_plan_ui_tool_zone"), _tool == Tool.Zone, () => SetTool(Tool.Zone), true, true, LM.Get("city_plan_ui_hint_zone"));
        Tile("palace", LM.Get("city_plan_ui_tool_palace"), _tool == Tool.Palace, () => SetTool(Tool.Palace), true, true, LM.Get("city_plan_ui_hint_palace"));
        Tile("wall", OnOff("city_plan_ui_walls", state.walls), false, () => Act(CityPlanEditing.ToggleWalls(_city)), state.walls);
        Tile("water_wheel", OnOff("city_plan_ui_moat", state.moat), false, () => Act(CityPlanEditing.ToggleMoat(_city)), state.moat);
        // 中轴·城门：头一下选这个工具(点格挪中轴交点)，已选着再点一下开关中轴
        Tile("staff", OnOff("city_plan_part_axis", state.axis), _tool == Tool.Axis, () =>
        {
            if (_tool == Tool.Axis) Act(CityPlanEditing.ToggleAxis(_city));
            else SetTool(Tool.Axis);
        }, state.axis, true, OnOff("city_plan_ui_tool_axis", state.axis) + "  " + LM.Get("city_plan_ui_hint_axis"));
        Tile("houses", string.Format(LM.Get("city_plan_ui_blocks"), LM.Get("city_plan_ui_blocks_" + blocks)), false, () => Act(CityPlanEditing.CycleBlocks(_city)));
        Tile("brush", LM.Get("city_plan_ui_reroll"), false, () => Act(CityPlanEditing.Reroll(_city)));
        // 现代国家：宫城保留成古迹还是拆掉
        Tile("tablet", HeritageLabel(), false, () =>
        {
            if (_city != null) Act(CityPlanEditing.ToggleHeritage(_city));
        }, modern, modern, LM.Get("city_plan_ui_heritage_raze_description"));

        Group(LM.Get("city_plan_ui_row_works"));
        foreach (string kind in BuildKinds)
        {
            string choice = kind, icon = kind switch { "market" => "market", "temple" => "temple", "library" => "book", "barracks" => "sword", _ => "anchor" };
            Tile(icon, LM.Get("city_plan_ui_b_" + choice), _tool == Tool.Building && _buildKind == choice, () =>
            {
                _buildKind = choice;
                SetTool(Tool.Building);
            }, true, true, string.Format(LM.Get("city_plan_ui_hint_building"), LM.Get("city_plan_ui_b_" + choice)));
        }
        Tile("axe", LM.Get("city_plan_ui_demolish"), _tool == Tool.Demolish, () => SetTool(Tool.Demolish), true, true, LM.Get("city_plan_ui_hint_demolish"));

        Group(LM.Get("cityw_villages"));
        foreach (string kind in SettleKinds)
        {
            string choice = kind, icon = kind switch { "village" => "houses", "town" => "market", _ => "tower" };
            Tile(icon, LM.Get("city_plan_ui_s_" + choice), _tool == Tool.Settle && _settleKind == choice, () =>
            {
                _settleKind = choice;
                SetTool(Tool.Settle);
            }, true, true, string.Format(LM.Get("city_plan_ui_hint_settle"), LM.Get("city_plan_ui_s_" + choice)));
        }
        // 厂区：头一下选这个工具(照上回的档)，已选着再点一下在小、中、大三档间轮换
        Tile("factory", FactoryLabel(), _tool == Tool.Settle && _settleKind == "factory", () =>
        {
            if (_tool == Tool.Settle && _settleKind == "factory")
            {
                _factory = (_factory + 1) % FactoryKinds.Length;
                _message = null;
                RefreshToolbar();
            }
            else
            {
                _settleKind = "factory";
                SetTool(Tool.Settle);
            }
        }, true, true, string.Format(LM.Get("city_plan_ui_hint_factory"), FactoryLabel()));
        Tile("broken_chain", LM.Get("city_plan_ui_raze"), _tool == Tool.Raze, () => SetTool(Tool.Raze), true, true, LM.Get("city_plan_ui_hint_raze"));

        Group(LM.Get("cityw_plan_roads"));
        Tile("road_connect", LM.Get("city_plan_ui_road"), _tool == Tool.Road, () => SetTool(Tool.Road), true, true, LM.Get("city_plan_ui_hint_road"));
        Tile("broken_chain", LM.Get("city_plan_ui_road_erase"), _tool == Tool.RoadErase, () => SetTool(Tool.RoadErase), true, true,
            LM.Get("city_plan_ui_hint_road_erase"));
        Tile("chain", LM.Get("city_plan_ui_connect"), false, () =>
        {
            if (_city != null) Works(CityPlanWorks.ConnectAll(_city));
        });
    }

    private static string HeritageLabel() =>
        LM.Get(_city?.data != null && _city.GetOrCreate().heritage_state == 2 ? "city_plan_ui_heritage_rebuild" : "city_plan_ui_heritage_raze");

    // 状态栏里当前工具怎么用；营建工具后面再说一句营建撤销不了
    private static string ToolHint()
    {
        string hint = _tool switch
        {
            Tool.Zone => LM.Get("city_plan_ui_hint_zone"),
            Tool.Palace => LM.Get("city_plan_ui_hint_palace"),
            Tool.Axis => LM.Get("city_plan_ui_hint_axis"),
            Tool.Building => string.Format(LM.Get("city_plan_ui_hint_building"), LM.Get("city_plan_ui_b_" + _buildKind)),
            Tool.Demolish => LM.Get("city_plan_ui_hint_demolish"),
            Tool.Settle when _settleKind == "factory" => string.Format(LM.Get("city_plan_ui_hint_factory"), SettleName()),
            Tool.Settle => string.Format(LM.Get("city_plan_ui_hint_settle"), SettleName()),
            Tool.Raze => LM.Get("city_plan_ui_hint_raze"),
            Tool.Road => LM.Get("city_plan_ui_hint_road"),
            Tool.RoadErase => LM.Get("city_plan_ui_hint_road_erase"),
            _ => LM.Get("city_plan_ui_hint_view")
        };
        return _tool >= Tool.Building ? hint + "  " + LM.Get("city_plan_ui_works_no_undo").ColorString("#C9A76B") : hint;
    }

    // 状态栏：刚返回的提示 > 指着的工具 > 改不了的原因 > 当前工具怎么用
    private static void UpdateStatus()
    {
        string text = !string.IsNullOrEmpty(_message) && Time.unscaledTime - _messageAt <= MessageSeconds ? _message.ColorString("#F2EEE2")
            : !string.IsNullOrEmpty(_hoverText) ? _hoverText.ColorString("#C9D2C4")
            : !_editable && !string.IsNullOrEmpty(_reason) ? _reason.ColorString("#E9A85B")
            : ToolHint().ColorString("#8FA0A8");
        _status.Text = text;
    }

    private static string PeopleLine(City city) => string.Format(LM.Get("city_window_people"),
        Mathf.RoundToInt(CityPopulationSystem.GetTotal(city)), CityPopulationSystem.Households(city), city.getPopulationMaximum());

    // 城区容量：城区几块、能放几座建筑、民居盖了几座/能盖几座(城区并入当场盖满、划出当场拆，见 CityPlanEditing.Capacity)
    private static string CapacityLine(City city)
    {
        if (!CityPlanEditing.Editable(city, out _)) return null;
        (int zones, int slots, int houses, int housesMax) = CityPlanEditing.Capacity(city);
        return string.Format(LM.Get("city_plan_ui_capacity"), zones, slots, houses, housesMax);
    }

    // 标题与右栏(每秒一次，营建、城貌按过当场；跟上回画的一样就不动)：取数同城市窗口的概况、营建
    private static void RefreshPanel()
    {
        _panelAt = Time.unscaledTime;
        City city = _city;
        if (city?.data == null || _side == null) return;
        bool byHand = city.GetOrCreate().map_style_by_hand;
        string family = CityStyleSystem.Established(city);
        (string target, float progress) = CityStyleSystem.Rebuild(city);
        bool winter = PureMapMode.Enabled && family == "nomad" && PureMapPatch.WinterCamp(city);
        _option = CityStyleSystem.OptionOf(city, winter);
        string kingdom = city.kingdom?.GetKingdomName() ?? LM.Get("settlement_unowned"), style = CityStyleSystem.StyleName(_option);
        _title.Text = string.Format(LM.Get("city_plan_ui_title"), city.GetCityName());
        _subtitle.Text = $"{kingdom} · {style}";
        _header.Nation = ShellArt.Nation(city.kingdom);
        _styleLine = string.Format(LM.Get(byHand ? "city_style_now_hand" : "city_style_now_culture"), style);

        var trades = new List<string>();
        for (int trade = 0; trade < LivelihoodSystem.Count; trade++)
        {
            float shares = LivelihoodSystem.Shares(city, trade);
            if (shares > 0f) trades.Add(LivelihoodSystem.Name(trade) + " " + shares.ToString("0"));
        }
        string work = trades.Count == 0 ? LM.Get("city_window_trades_none")
            : string.Format(LM.Get("city_window_trades"), string.Join(LM.Get("city_window_trades_separator"), trades));
        int people = Mathf.RoundToInt(CityPopulationSystem.GetTotal(city)), most = city.getPopulationMaximum();
        int houses = city.countBuildingsType("type_house", false), housesMax = city.status?.houses_max ?? 0;
        float wealth = CityConstructionSystem.Wealth(city);
        string capacity = CapacityLine(city) ?? "", summary = CityPlanEditing.Summary(city) ?? "", culture = CityStyleSystem.StyleName(CityStyleSystem.CurrentFamily(city));
        string key = $"{city.GetCityName()}|{kingdom}|{people}|{most}|{houses}|{housesMax}|{wealth:P0}|{capacity}|{work}|{_option}|{byHand}|{target}|{progress:P0}|{culture}|{summary}";
        if (key == _panelKey) return;
        _panelKey = key;

        Empty(_side);
        const float inner = SideWidth - 22f, buildHeight = 130f, overviewHeight = 336f;
        Pane side = Pane.Create(_side, -SideWidth, 0f, SideWidth, BodyHeight, "SidePane");
        Pane overview = side.WholeCard(0f, 0f, SideWidth, overviewHeight, LM.Get("city_plan_ui_overview"), "city");
        overview.Square(SideWidth - 37f, 8f, "›", null);
        Tap(overview.Sub(SideWidth - 37f, 8f, 26f, 26f), () => Fold(true), LM.Get("city_plan_ui_fold"));
        if (city.kingdom != null) overview.Flag(city.kingdom, 11f, 47f, 50f);
        overview.Text(city.GetCityName(), 70f, 44f, inner - 60f, 22f, ShellColors.Gold, 18f);
        overview.Text(kingdom, 70f, 66f, inner - 60f, 20f, ShellColors.Muted, 14f);
        void Meter(float y, string icon, string label, float share, Color32 color, string value, string tip)
        {
            overview.Meter(11f, y, inner, icon, label, share, color, value, 48f, 92f);
            Tap(overview.Sub(11f, y, inner, 28f), null, tip);
        }
        Meter(92f, "people", LM.Get("cityw_population"), most > 0 ? people / (float)most : 0f, ShellColors.Green, UIHelper.ShortCount(people), PeopleLine(city));
        Meter(122f, "houses", LM.Get("city_plan_kind_house"), housesMax > 0 ? houses / (float)housesMax : 0f, ShellColors.Cyan, $"{houses}/{housesMax}",
            string.Format(LM.Get("city_window_houses"), houses, housesMax, Mathf.RoundToInt(wealth * 100f)));
        Meter(152f, "ingots", LM.Get("cityw_wealth"), wealth, ShellColors.Gold, $"{wealth:P0}", capacity);
        overview.Text(work, 11f, 183f, inner, 40f, ShellColors.Text, 14f, TextAnchor.UpperLeft, true);
        if (target != null)
            Meter(226f, "axe", CityStyleSystem.StyleName(target), progress, ShellColors.Orange, $"{progress:P0}",
                string.Format(LM.Get("city_style_rebuilding"), CityStyleSystem.StyleName(target), Mathf.RoundToInt(progress * 100f)));
        else overview.Line(11f, 226f, inner, "calligraphy", LM.Get("cityw_style_of_culture"), culture);
        overview.Text(summary, 11f, 260f, inner, 68f, ShellColors.Orange, 14f, TextAnchor.UpperLeft, true);

        // 营建：繁荣、加减人口、营宫殿(同神力)
        Pane build = side.WholeCard(0f, overviewHeight + 10f, SideWidth, buildHeight, LM.Get("city_window_build"), "axe");
        const float half = (inner - 8f) / 2f;
        void Work(int index, string text, UnityAction action, string tip)
        {
            float x = 11f + index % 2 * (half + 8f), y = 45f + index / 2 * 40f;
            build.Button(text, x, y, half, 34f, null, true, true, null, null, 15f);
            Tap(build.Sub(x, y, half, 34f), action, tip);
        }
        Work(0, LM.Get("city_flourish"), Flourish, LM.Get("cityw_flourish_tip"));
        Work(1, LM.Get("build_palace"), BuildPalace, LM.Get("build_palace_description"));
        Work(2, LM.Get("city_window_people_add"), () => People(true), PeopleLine(city));
        Work(3, LM.Get("city_window_people_remove"), () => People(false), PeopleLine(city));

        // 城貌：各文化系画法，末尾「照现文化」(见 CityStyleSystem.SetByHand、FollowCulture)
        float low = overviewHeight + buildHeight + 20f;
        Pane styles = side.WholeCard(0f, low, SideWidth, BodyHeight - low, LM.Get("city_style_window_styles"), "brush");
        string[] options = CityStyleSystem.ManualStyles;
        const int columns = 4;
        int rows = (options.Length + columns) / columns;
        const float wide = (inner - (columns - 1) * 5f) / columns;
        float tall = (BodyHeight - low - 54f - (rows - 1) * 5f) / rows;
        for (int i = 0; i <= options.Length; i++)
        {
            string option = i < options.Length ? options[i] : null;
            bool on = option == null ? !byHand : option == _option;
            Pane cell = styles.Cell(11f + i % columns * (wide + 5f), 45f + i / columns * (tall + 5f), wide, tall, on);
            string text = option == null ? LM.Get("city_style_follow") : CityStyleSystem.StyleName(option);
            float size = Mathf.Min(36f, tall - 26f);
            cell.Picture(option == null ? ShellArt.Icon("calligraphy") : CityOverviewWindow.StyleIcon(option), (wide - size) / 2f, 4f, size, size);
            cell.Text(text, 2f, tall - 21f, wide - 4f, 18f, on ? ShellColors.Gold : ShellColors.Text, 13f, TextAnchor.MiddleCenter);
            Tap(cell, () => Restyle(option), option == null ? LM.Get("city_style_window_hint") : text);
        }
    }

    // 营建、城貌动了城里的房子与画法：知会平面图重算(CityPlanEditing.Touch)，右栏当场刷新，全图下一帧重画
    private static void AfterWorks()
    {
        if (_city != null) CityPlanEditing.Touch(_city);
        _renderDue = true;
        RefreshPanel();
    }

    private static void Flourish()
    {
        if (_city == null) return;
        (int built, int upgraded) = CityConstructionSystem.Flourish(_city);
        Say(built + upgraded == 0 ? LM.Get("city_flourish_full") : string.Format(LM.Get("city_flourish_done"), built, upgraded));
        AfterWorks();
    }

    private static void People(bool add)
    {
        if (_city == null) return;
        EmpireCraft.Scripts.GodPowers.CityResourcePowers.ChangePopulation(_city, add);
        Say(PeopleLine(_city));
        AfterWorks();
    }

    // 营宫殿：五秒内再点一次才营建(确认在 CityPlacementSystem.BuildPalace 里)
    private static void BuildPalace()
    {
        if (_city == null) return;
        string tip = CityPlacementSystem.BuildPalace(_city.getTile());
        if (!string.IsNullOrEmpty(tip)) Say(tip);
        AfterWorks();
    }

    // 换城貌：option 为空是「照现文化」
    private static void Restyle(string option)
    {
        if (_city == null) return;
        if (option == null) CityStyleSystem.FollowCulture(_city);
        else CityStyleSystem.SetByHand(_city, option);
        AfterWorks();
        Say(_styleLine);
    }

    #endregion
}

// 城池全图的每帧输入(Esc、滚轮、拖动、悬停)与定时刷新，挂在全图画布上，画布关掉随之销毁
public sealed class CityPlanScreenHost : MonoBehaviour
{
    private void Update() => CityPlanScreen.Tick(this);
}

// 指着一格时把它的说明送到状态栏
public sealed class CityPlanHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public string Text;

    public void OnPointerEnter(PointerEventData data) => CityPlanScreen.Hover(Text, true);
    public void OnPointerExit(PointerEventData data) => CityPlanScreen.Hover(Text, false);
    private void OnDisable() => CityPlanScreen.Hover(Text, false);
}
