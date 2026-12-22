using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 纯净地图：点城市先选中(照 Tasks/ui-mockups/city-pick.png)。
//   · 拉近时点城里任何一处，拉远时点城所在的地块或城名牌，都选中这座城；再点一下已选中的城才开城市窗口；点别处取消；
//   · 选中后右上角一块详情牌：国旗、城名、守臣、人口/驻军/府库/岁入、民心与政令两条，下面「详情」进城市窗口；
//   · 拉远时城上套一个四角框，一收一放，表示正选着它；拉近到看得清街坊就不套了。
// 点击的时机与判定走原版"点一下查看"的那一处(见 CorpsPatch.BeforeInspectClick)
public static class CityPick
{
    private const float RefWidth = 1600f, RefHeight = 900f;
    // 牌面按面板单位画(见 Pane.K)，整块放大到参考分辨率下约 280 宽
    private const float Wide = 330f, Tall = 322f, Zoom = 1.7f;
    // 一格占这么多屏幕像素以上才点得中城
    private const float PickFrom = 3.5f;
    private const float RefreshSeconds = 1.5f;
    // 四角框：一收一放一秒一个来回，离城边 GapMin~GapMax 个屏幕像素；框至少 MinBox 见方
    private const float PulseSeconds = 1f, GapMin = 4f, GapMax = 12f, MinBox = 30f, Arm = 14f, Thick = 3f;
    private static readonly Color32 BracketColor = ShellColors.Hex(0xFFE08A);

    private static City _selected;
    private static object _world;
    private static GameObject _root;
    private static RectTransform _canvasRect, _plateHost, _bracket;
    private static readonly RectTransform[] Corners = new RectTransform[4];
    private static Canvas _canvas;
    private static CanvasGroup _bracketGroup;
    private static string _shown;
    private static float _shownAt;

    public static City Selected => Alive(_selected) ? _selected : null;

    private static bool Alive(City city) =>
        city?.data != null && !city.isRekt() && ReferenceEquals(_world, World.world) && city.kingdom != null && !city.kingdom.isNeutral();

    // 光标下有没有这里要管的东西：城，或者已有选中(点空处要取消)
    public static bool Wants() => PureMapMode.Enabled && (Selected != null || Under() != null);

    // 光标下的城：城名牌；拉近时城里的格，拉远时建成的地块；拉远画着城标时只认图标，旁边的地块不算(见 CityMarkers)
    private static City Under()
    {
        // 拉远看全图时不点城(用户 2026-12-19 "缩小到看全部的地图了怎么还是能选中城市")：点下去照原版看国家
        // 画着城标时由城标自己定(只剩首都那一档点不中，见 CityMarkers.Hit)
        if (!CityMarkers.Picking && MapZoomTier.Current < PickFrom) return null;
        if (World.world?.nameplate_manager?.cursor_over_text is NameplateText plate && plate.nano_object is City named) return named;
        if (CityMarkers.Picking) return CityMarkers.Hit(Input.mousePosition);
        WorldTile tile = World.world?.getMouseTilePosCachedFrame();
        City city = tile?.zone?.city;
        if (city?.data == null || city.isRekt() || city.kingdom == null || city.kingdom.isNeutral()) return null;
        if (MapZoomTier.Current >= MapZoomTier.Near) return PureMapPatch.UrbanTile(tile) ? city : null;
        return PureMapPatch.BuiltZones(city)?.Contains(tile.zone.id) == true ? city : null;
    }

    // 点了一下：答 true 是这里接了，原版不再往下查看
    public static bool TryClick()
    {
        City city = Under();
        if (city == null)
        {
            // 点空处只取消选中，原版照常处理这一下
            Clear();
            return false;
        }
        if (ReferenceEquals(city, Selected))
        {
            CityOverviewWindow.Open(city);
            return true;
        }
        _world = World.world;
        _selected = city;
        _shown = null;
        return true;
    }

    public static void Clear()
    {
        _selected = null;
        _shown = null;
        if (_root != null) _root.SetActive(false);
    }

    public static void Update()
    {
        if (_selected == null) return;
        if (!PureMapMode.Enabled || !Alive(_selected))
        {
            Clear();
            return;
        }
        Ensure();
        // 开着窗口时让开，关了窗口还选着
        bool show = !ScrollWindow.isWindowActive() && !Shell.FullScreen.IsOpen;
        if (_root.activeSelf != show) _root.SetActive(show);
        if (!show) return;
        string key = Key(_selected);
        float now = Time.unscaledTime;
        if (_shown == null || key != _shown && now - _shownAt >= RefreshSeconds)
        {
            _shown = key;
            _shownAt = now;
            DrawPlate(_selected);
        }
        PlaceBracket(_selected);
    }

    // 牌上的数变没变(变了才重画，免得悬停提示跟着闪)
    private static string Key(City city)
    {
        CityStabilityData state = CityStabilitySystem.State(city);
        return $"{city.data.id}|{city.GetCityName()}|{city.kingdom?.data?.id}|{city.getPopulationPeople()}|{city.GetTreasuryBalance()}|" +
               $"{city.LeaderPerson().Id}|{(state == null ? -1 : Mathf.RoundToInt(CityStabilitySystem.Effective(city)))}|" +
               $"{Mathf.RoundToInt(AdministrativeControlSystem.Get(city) * 100f)}";
    }

    private static void Ensure()
    {
        if (_root != null) return;
        _root = new GameObject("EmpireCraftCityPick", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        Object.DontDestroyOnLoad(_root);
        _canvas = _root.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 1;
        CanvasScaler scaler = _root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        _canvasRect = (RectTransform)_root.transform;

        // 四角框：不接射线，点得穿
        _bracket = Child("Bracket", _canvasRect);
        _bracket.anchorMin = _bracket.anchorMax = Vector2.zero;
        _bracket.pivot = new Vector2(0.5f, 0.5f);
        _bracketGroup = _bracket.gameObject.AddComponent<CanvasGroup>();
        _bracketGroup.blocksRaycasts = false;
        _bracketGroup.interactable = false;
        for (int k = 0; k < 4; k++)
        {
            bool right = (k & 1) == 1, top = k >= 2;
            RectTransform corner = Child("Corner", _bracket);
            corner.anchorMin = corner.anchorMax = corner.pivot = new Vector2(right ? 1f : 0f, top ? 1f : 0f);
            corner.sizeDelta = new Vector2(Arm, Arm);
            Stroke(corner, right, top, true);
            Stroke(corner, right, top, false);
            Corners[k] = corner;
        }

        _plateHost = Child("Plate", _canvasRect);
        _plateHost.anchorMin = _plateHost.anchorMax = _plateHost.pivot = new Vector2(1f, 1f);
        _plateHost.anchoredPosition = new Vector2(-22f, -64f);
        _plateHost.sizeDelta = new Vector2(Wide * Pane.K, Tall * Pane.K);
        _plateHost.localScale = Vector3.one * (Zoom / Pane.K / 2f);
    }

    private static RectTransform Child(string name, Transform parent)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        return rect;
    }

    // 角上的一横或一竖，带一道深色的影
    private static void Stroke(RectTransform corner, bool right, bool top, bool flat)
    {
        RectTransform bar = Child(flat ? "Flat" : "Upright", corner);
        bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(right ? 1f : 0f, top ? 1f : 0f);
        bar.sizeDelta = flat ? new Vector2(Arm, Thick) : new Vector2(Thick, Arm);
        Image image = bar.gameObject.AddComponent<Image>();
        image.color = BracketColor;
        image.raycastTarget = false;
        Shadow shadow = bar.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
        shadow.effectDistance = new Vector2(0f, -2f);
    }

    private static void PlaceBracket(City city)
    {
        float far = 1f - MapZoomTier.Past(MapZoomTier.Near);
        Camera camera = World.world.camera;
        // 画着城标的只套图标，图标没画(太远、让了位)就不套；没画城标的套整座城区
        bool marked = CityMarkers.Enabled;
        Rect area = default;
        if (far <= 0.01f || camera == null || !(marked ? CityMarkers.Find(city, out area) : Bounds(city, out area)))
        {
            _bracketGroup.alpha = 0f;
            return;
        }
        Vector3 low = marked ? (Vector3)area.min : camera.WorldToScreenPoint(new Vector3(area.xMin, area.yMin, 0f)),
            high = marked ? (Vector3)area.max : camera.WorldToScreenPoint(new Vector3(area.xMax, area.yMax, 0f));
        float gap = Mathf.Lerp(GapMin, GapMax, 0.5f - 0.5f * Mathf.Cos(Time.unscaledTime / PulseSeconds * 2f * Mathf.PI));
        float width = Mathf.Max(MinBox, high.x - low.x) + 2f * gap, height = Mathf.Max(MinBox, high.y - low.y) + 2f * gap;
        float scale = Mathf.Max(0.01f, _canvas.scaleFactor);
        _bracket.anchoredPosition = new Vector2((low.x + high.x) / 2f, (low.y + high.y) / 2f) / scale;
        _bracket.sizeDelta = new Vector2(width, height) / scale;
        _bracketGroup.alpha = far;
    }

    // 城在地图上占的范围(世界坐标)：建成的地块；还没算出平面图的取城心那块地
    private static bool Bounds(City city, out Rect area)
    {
        area = default;
        int size = Config.CITY_ZONE_SIZE;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        var built = PureMapPatch.BuiltZones(city);
        if (built != null && city.zones != null)
            foreach (TileZone zone in city.zones)
            {
                if (zone == null || !built.Contains(zone.id)) continue;
                x0 = Mathf.Min(x0, zone.x * size);
                y0 = Mathf.Min(y0, zone.y * size);
                x1 = Mathf.Max(x1, zone.x * size + size);
                y1 = Mathf.Max(y1, zone.y * size + size);
            }
        if (x0 == float.MaxValue)
        {
            TileZone center = city.getTile()?.zone;
            if (center == null) return false;
            x0 = center.x * size;
            y0 = center.y * size;
            x1 = x0 + size;
            y1 = y0 + size;
        }
        area = Rect.MinMaxRect(x0, y0, x1, y1);
        return true;
    }

    private static void DrawPlate(City city)
    {
        for (int i = _plateHost.childCount - 1; i >= 0; i--) Object.Destroy(_plateHost.GetChild(i).gameObject);
        Kingdom kingdom = city.kingdom;
        Pane plate = Pane.Create(_plateHost, 0f, 0f, Wide, Tall, "Body").Style(ShellStyle.Card);
        plate.Paint.raycastTarget = true;
        plate.Outline(0f, 0f, Wide, Tall, ShellColors.Brass);
        plate.Outline(-2f, -2f, Wide + 4f, Tall + 4f, ShellColors.Edge);

        // 标题条：国旗、城名(都城加冠)、国名 · 都城/城
        Pane head = plate.Sub(2f, 2f, Wide - 4f, 58f, "Head").Style(ShellStyle.Header, ShellArt.Nation(kingdom));
        head.Flag(kingdom, 8f, 9f, 56f, () => KingdomOverviewWindow.Open(kingdom));
        string name = city.GetCityName();
        float nameWide = Mathf.Min(Pane.TextWidth(name, 21f) + 4f, Wide - 150f);
        head.Text(name, 74f, 5f, nameWide, 28f, ShellColors.Cream, 21f);
        if (kingdom.capital == city) head.Icon("crown", 76f + nameWide, 8f, 22f);
        head.Text($"{kingdom.GetKingdomName()} · {CityOverviewWindow.Standing(city)}", 74f, 32f, Wide - 122f, 20f, ShellColors.Hex(0xD8C9A0), 14f);
        head.Square(Wide - 38f, 8f, "×", Clear);

        // 守臣
        PersonView leader = city.LeaderPerson();
        bool vacant = !leader.Alive;
        plate.Avatar(leader, 12f, 68f, 56f, null, vacant ? null : () => ShellPeople.Open(leader), kingdom);
        string post = CityLeaders.Seat(city)?.GetOfficeName(city);
        if (string.IsNullOrEmpty(post)) post = LM.Get("village_statistics_leader");
        plate.Text(vacant ? LM.Get("office_vacant") : leader.Name, 80f, 72f, Wide - 92f, 24f, vacant ? ShellColors.Orange : ShellColors.Text, 17f);
        plate.Text(post, 80f, 96f, Wide - 92f, 20f, ShellColors.Gold, 14f);
        plate.Fill(12f, 132f, Wide - 24f, 2f, ShellColors.Edge);

        // 四个数：只画图标和数，名目进悬停
        CityPopulationData data = CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Get(city) : null;
        CityStabilityData state = CityStabilitySystem.State(city);
        long cash = city.GetTreasuryBalance();
        const float half = (Wide - 24f) / 2f;
        Number(plate, 12f, 140f, half, "people", UIHelper.ShortCount(city.getPopulationPeople()), ShellColors.Text, "cityw_population");
        Number(plate, 12f + half, 140f, half, "shield", state == null ? "-" : CityStabilitySystem.GarrisonText(city), ShellColors.Text, "cityw_garrison");
        Number(plate, 12f, 172f, half, "cash_coins", MoneyDisplay.Format(cash), cash >= 0 ? ShellColors.Green : ShellColors.Red, "cityw_coffer");
        Number(plate, 12f + half, 172f, half, "ingots", data == null ? "-" : MoneyDisplay.Format(data.last_income), ShellColors.Gold, "cityw_income");
        plate.Fill(12f, 208f, Wide - 24f, 2f, ShellColors.Edge);

        // 民心、政令
        float calm = state == null ? 0f : CityStabilitySystem.Effective(city);
        Gauge(plate, 214f, "heat_flag", calm / 100f, calm >= 50f ? ShellColors.Green : ShellColors.Red, state == null ? "-" : $"{calm:0}", "cityw_calm",
            state?.pressure_detail);
        float control = AdministrativeControlSystem.Get(city);
        Gauge(plate, 244f, "edict", control, ShellColors.Gold, AdministrativeControlSystem.Known(city) ? $"{control:P0}" : "-", "cityw_control",
            AdministrativeControlSystem.Describe(city));

        plate.Button(LM.Get("kingdom_title_details"), 12f, 280f, Wide - 24f - 2f * 46f, 32f, () => CityOverviewWindow.Open(city));
        Tool(plate, Wide - 12f - 86f, "city", LM.Get("cityw_locate"), () => World.world.locatePosition(city.city_center));
        Tool(plate, Wide - 12f - 40f, "crown", kingdom.GetKingdomFullName(), () => KingdomOverviewWindow.Open(kingdom));
    }

    private static void Number(Pane plate, float x, float y, float width, string icon, string value, Color32 color, string label)
    {
        plate.Icon(icon, x, y, 28f);
        plate.Text(value, x + 34f, y, width - 38f, 28f, color, 17f);
        plate.Hit(x, y, width - 4f, 28f, null, LM.Get(label));
    }

    private static void Gauge(Pane plate, float y, string icon, float share, Color32 color, string value, string label, string detail)
    {
        plate.Icon(icon, 12f, y, 26f);
        plate.Bar(46f, y + 8f, Wide - 46f - 58f, 10f, (Mathf.Clamp01(share), color));
        plate.Text(value, Wide - 54f, y, 42f, 26f, color, 15f, TextAnchor.MiddleRight);
        plate.Hit(12f, y, Wide - 24f, 26f, null, LM.Get(label), detail ?? "");
    }

    private static void Tool(Pane plate, float x, string icon, string tip, UnityEngine.Events.UnityAction action)
    {
        Pane button = plate.Sub(x, 280f, 40f, 32f, "Tool").Style(ShellStyle.ButtonQuiet);
        button.Icon(icon, 8f, 4f, 24f);
        button.Hit(0f, 0f, 40f, 32f, action, tip);
    }
}
