using System.Collections.Generic;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 纯净地图的路网图层(见 RoadNetwork)：修通的路按等级画(土路淡褐、驿道浅黄、官道黄、公路金黄、柏油公路橙)，
// 在修的路段画成灰色，航线画成浅色虚线，盖在国家色块之上——
// 海面与无主地在色块里是空的，所以单独用一张与地图等大的贴图画，跟着色块图层一起显示。
// 画成城区的格(城墙以内等，见 PureMapPatch.UrbanTile)有自己的街格，干道不压上去，一直通到城墙下。路网变了、或城在长，至多每十秒重画一次(整张贴图上传不便宜)。
// 高德式(2026-10-14 用户选定)：土路浅灰、驿道白、官道浅黄、公路黄、柏油公路橙；驿道以上两侧描一道深色细边，
// 任何国色上都看得清；
// 换了地图图层(底色全变)半秒后重画一次。
// 纯净地图下一直画；城市图层也画(不要求纯净地图，见 PureMapPatch.CitiesShown)。
// 小径(用户 2026-11-04 问答定"把小径画出来"，见 RoadNetwork.IsTrail)：无人区里军队能走的路线画成土色细虚线，同支线近景起出现；修通了路面盖上去。
// 分级显示(见 MapZoomTier)：干线(官道、公路、柏油公路)一张图，任何远近都显示(用户 2026-10-27 "主干道在拉远后不见了"，
// 以前中景起才出现)；支线(土路、驿道)与城外的巷子、零散房屋另一张图，近景起出现。城市图层不分级，一直全显示。
// 2026-12-19 起再拉远越来越淡、拉到最远不画(门槛在 MapViewRules.json)；显示组的「路网」开关关掉就不画(见 SwitchRoadLayerButton)。
public static class RoadOverlay
{
    private const float RedrawSeconds = 20f, MinRedrawSeconds = 10f;
    // 远景一张(用户 2026-12-19 "道路看起来像是断开的一节节的""没有层次感")：一格一像素、点采样的路网图拉远到一格不到一两个
    // 屏幕像素时隔格漏画，线断成一截截。另画一张半分辨率、平滑采样的干线图(一条两格宽)，远看是连续的一条淡线；
    // 拉近(一格 SwapFrom~SwapTo 像素)换回逐格的那张(按等级配色、带描边)，再近才出支线——远中近三档，层次分明
    // 远景配色随新版地图(见 MapTone：墨底、铜线、压暗国色)——用暗一些的铜色，像旧舆图上的细线，不是浮在上面的白网
    // (用户 2026-12-19 王国图层截图 "这个图层怎么不适配新版的风格")。远景只画官道以上：驿道把每座城都连上，远看织成一张网盖住城界
    // (同日 "完全看不清行政区")，驿道中景起才出
    private const float SwapFrom = 2f, SwapTo = 3.5f, TrunkAlpha = 0.55f;
    private const int TrunkScale = 2;
    private static readonly Color32 TrunkColor = new(178, 146, 86, 255), TrunkSilk = new(196, 98, 78, 255);
    private static readonly Color32 Lane = new(138, 127, 100, 190), Building = new(96, 92, 78, 170), Clear = new(0, 0, 0, 0),
        Trail = new(163, 148, 108, 165);
    private static readonly Color32[] Grades =
    {
        new(0, 0, 0, 0), new(141, 132, 104, 210), new(222, 200, 146, 248), new(250, 226, 168, 255),
        new(250, 206, 120, 255), new(232, 160, 84, 255)
    };
    // 干线：驿道及以上(用户 2026-12-19 "拉近看路还是一节一节断开的"：城与城之间多半只修到驿道，以前驿道归支线、近景才出，
    // 城市平面图的出城大路又只画到本城地界，中景城间就空着一截)。颜色向平面图的大路色(255,231,174)靠，出城那段与城间那段接得上；
    // 官道最亮、驿道略暗，土路仍是近景的支线
    private const int MajorGrade = 2;
    // 描边(驿道以上)
    private static readonly Color32 Casing = new(26, 22, 17, 150);
    // 丝绸之路(见 WorldMap.SilkRoadSystem)：绛红，任何远近都显示(画在干线那张图上)
    private static readonly Color32 Silk = new(208, 96, 76, 250);

    // 各级路的颜色、描边(城池全图的预览照这个画，见 CityPlanWorks.DrawOverPreview)
    internal static Color32 GradeColor(int grade) => Grades[Mathf.Clamp(grade, 1, Grades.Length - 1)];
    internal static Color32 CasingColor => Casing;
    private static object _layer;
    private static int _layerOption = -1;

    private sealed class Sheet
    {
        public GameObject Object;
        public SpriteRenderer Renderer;
        public Texture2D Texture;
        public Color32[] Pixels;
        // 空白处的颜色：平滑采样的那张用路色透明(黑色透明会在线边混出一圈暗边)
        public Color32 Empty;
        public readonly List<int> Painted = new();
        // 上次上传时画了的格与指纹：这回画出来一样就不上传(整张与地图等大的贴图上传是大头，空地图、路没变时每 20 秒白传两张)
        public int UploadedCount = -1, UploadedHash;
    }

    private static Sheet _major, _minor, _trunk;
    private static int _drawnVersion = -1;
    private static float _drawnAt = -1000f;
    // 画好了还没上传的张数(先干线后支线)
    private static int _uploads;

    public static void Update()
    {
        ZoneCalculator zones = World.world?.zone_calculator;
        SpriteRenderer source = zones?.sprRnd;
        // 纯净地图，或城市图层(不论纯净地图开没开)；「路网」开关关着时不画(选着道路工具照画，见 SwitchRoadLayerButton)
        if (!PureMapMode.Enabled && !EmpireCraft.Scripts.Layer.CityViewMap.Active || source?.sprite == null ||
            !EmpireCraft.Scripts.GodPowers.SwitchRoadLayerButton.Shown)
        {
            if (_major?.Renderer != null) _major.Renderer.enabled = false;
            if (_minor?.Renderer != null) _minor.Renderer.enabled = false;
            if (_trunk?.Renderer != null) _trunk.Renderer.enabled = false;
            return;
        }
        if (!Ensure(zones, source)) return;
        // 国旗图层开着「隐藏铭牌」：拉近到城市才显示(见 MapZoomTier.FlagCityFade)
        float shown = (PureMapPatch.CitiesShown ? 1f : 0f) * MapZoomTier.FlagCityFade;
        // 城市图层不分级
        bool tiered = !EmpireCraft.Scripts.Layer.CityViewMap.Active;
        // 路在城市之下(用户 2026-10-27 "路应该在城市下面")：平常在城市平面图层(色块之下，见 CityPlanOverlay)之下；
        // 拉远到原版小地图模式时色块不透明，路放到色块之上、城市平面图之下
        // 国旗图层的色块远近都不透明(见 FlagMapPatch)：同小地图模式，放到色块之上
        int order = MapInkWash.PlansAbove ? 1 : -2;
        // 远看换成淡而连续的干线图(用户 2026-12-19 "这个大路会使得地图看着好乱")，不全藏(用户 2026-10-27 嫌拉远主干道没了)。城市图层不分级
        float near = tiered ? Mathf.InverseLerp(SwapFrom, SwapTo, MapZoomTier.Current) : 1f;
        // 再拉远越来越淡，拉到最远不画(用户 2026-12-19 "缩放得越广道路越淡"，问答定"拉到最远完全消失")；近看不变。门槛见 MapViewRules.json
        if (tiered) shown *= MapViewRules.Config.RoadFade(MapZoomTier.Current);
        Show(_major, source, shown * near, order);
        Show(_trunk, source, shown * (1f - near) * TrunkAlpha, order);
        Show(_minor, source, shown * (tiered ? MapZoomTier.Past(MapZoomTier.Near) : 1f), order);
        // 三张都看不见(淡没了、色块没显示)：先不重画，再显示时到期照常重画
        if (!_major.Renderer.enabled && !_trunk.Renderer.enabled && !_minor.Renderer.enabled) return;
        float now = Time.unscaledTime;
        // 换了地图图层：底色全变，半秒后(色块重画完)重画路
        MetaTypeAsset layer = World.world.getCachedMapMetaAsset();
        int option = layer?.getZoneOptionState() ?? -1;
        if (!ReferenceEquals(layer, _layer) || option != _layerOption)
        {
            _layer = layer;
            _layerOption = option;
            _drawnAt = Mathf.Min(_drawnAt, now - RedrawSeconds + 0.5f);
        }
        float since = now - _drawnAt;
        // 神力画、擦了路：当场并进路网、马上重画(画的时候至多每四分之一秒一次，见 RoadPaintSystem)
        bool painted = _uploads == 0 && RoadPaintSystem.TakeRedraw(now);
        bool due = painted || since < 0f || since >= RedrawSeconds ||
                   _drawnVersion != RoadNetwork.Version && since >= MinRedrawSeconds;
        // 分三帧：画、传干线那张、传支线那张(以前一帧做完，二三十毫秒一下)
        if (_uploads > 0)
        {
            using (FrameProfiler.Measure("路网·贴图上传")) Upload(_uploads-- switch { 3 => _major, 2 => _minor, _ => _trunk });
            return;
        }
        if (!due) return;
        _drawnVersion = RoadNetwork.Version;
        _drawnAt = now;
        using (FrameProfiler.Measure("路网·贴图重画")) Redraw();
    }

    private static void Show(Sheet sheet, SpriteRenderer source, float alpha, int order)
    {
        sheet.Renderer.enabled = source.enabled && alpha > 0.01f;
        sheet.Renderer.color = new Color(1f, 1f, 1f, alpha);
        sheet.Renderer.sortingLayerID = source.sortingLayerID;
        sheet.Renderer.sortingOrder = source.sortingOrder + order;
    }

    private static bool Ensure(ZoneCalculator zones, SpriteRenderer source)
    {
        int width = MapBox.width, height = MapBox.height;
        if (width <= 0 || height <= 0) return false;
        int trunkWidth = (width + TrunkScale - 1) / TrunkScale, trunkHeight = (height + TrunkScale - 1) / TrunkScale;
        if (Valid(_major, zones, width, height) && Valid(_minor, zones, width, height) && Valid(_trunk, zones, trunkWidth, trunkHeight)) return true;
        _major = Create("EmpireCraftRoadsMajor", _major, zones, source, width, height);
        _minor = Create("EmpireCraftRoadsMinor", _minor, zones, source, width, height);
        _trunk = Create("EmpireCraftRoadsTrunk", _trunk, zones, source, trunkWidth, trunkHeight, TrunkScale);
        _drawnAt = -1000f;
        _uploads = 0;
        return true;
    }

    private static bool Valid(Sheet sheet, ZoneCalculator zones, int width, int height) =>
        sheet?.Object != null && sheet.Texture != null && sheet.Texture.width == width && sheet.Texture.height == height &&
        sheet.Object.transform.parent == zones.transform;

    private static Sheet Create(string name, Sheet old, ZoneCalculator zones, SpriteRenderer source, int width, int height, int scale = 1)
    {
        if (old?.Object != null) Object.Destroy(old.Object);
        var sheet = new Sheet
        {
            Texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name, filterMode = scale > 1 ? FilterMode.Bilinear : FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            },
            Pixels = new Color32[width * height],
            Empty = scale > 1 ? new Color32(TrunkColor.r, TrunkColor.g, TrunkColor.b, 0) : Clear
        };
        if (scale > 1)
            for (int i = 0; i < sheet.Pixels.Length; i++) sheet.Pixels[i] = sheet.Empty;
        // 与色块图层同一锚点、同一比例，叠在它的正上方
        Sprite reference = source.sprite;
        var pivot = new Vector2(reference.pivot.x / reference.rect.width, reference.pivot.y / reference.rect.height);
        sheet.Object = new GameObject(name);
        sheet.Object.transform.SetParent(zones.transform, false);
        sheet.Renderer = sheet.Object.AddComponent<SpriteRenderer>();
        // 缩小 scale 倍的图：每单位像素也少 scale 倍，铺出来与色块一样大
        sheet.Renderer.sprite = Sprite.Create(sheet.Texture, new Rect(0f, 0f, width, height), pivot, reference.pixelsPerUnit / scale);
        return sheet;
    }

    private static void Redraw()
    {
        Clean(_major);
        Clean(_minor);
        Clean(_trunk);
        WorldTile[] tiles = World.world.tiles_list;
        foreach (int id in RoadNetwork.LaneTileIds) Paint(_minor, id, Lane);
        // 小径只画在无人区里(城的地上是村镇、田野，路线没修不画)
        foreach (int id in RoadNetwork.TrailTileIds)
        {
            TileZone zone = id >= 0 && id < tiles.Length ? tiles[id]?.zone : null;
            if (zone != null && zone.city == null && WildernessSystem.IsWild(zone) && Outside(tiles, id)) Paint(_minor, id, Trail);
        }
        foreach (int id in RoadNetwork.BuildingTileIds)
            if (Outside(tiles, id)) Paint(_minor, id, Building);
        // 先描边(路两侧不是路的格)，再画路面，路面压在描边上；描边跟着各自那一级的路
        var roads = RoadNetwork.RoadTileGrades;
        foreach (var pair in roads)
        {
            bool silk = RoadPaintSystem.IsSilk(pair.Key);
            if (pair.Value < 2 && !silk || !Outside(tiles, pair.Key)) continue;
            Sheet sheet = pair.Value >= MajorGrade || silk ? _major : _minor;
            WorldTile tile = tiles[pair.Key];
            foreach (WorldTile next in tile.neighbours ?? global::System.Array.Empty<WorldTile>())
            {
                int id = next?.data?.tile_id ?? -1;
                if (id < 0 || roads.ContainsKey(id) || sheet.Pixels[id].a > 0 || !Outside(tiles, id)) continue;
                Paint(sheet, id, Casing);
            }
        }
        foreach (var pair in roads)
        {
            if (!Outside(tiles, pair.Key)) continue;
            int grade = Mathf.Clamp(pair.Value, 1, Grades.Length - 1);
            if (RoadPaintSystem.IsSilk(pair.Key)) Paint(_major, pair.Key, Silk);
            // 土路画成断续的
            else if (grade > 1 || (tiles[pair.Key].x + tiles[pair.Key].y) % 4 != 0) Paint(grade >= MajorGrade ? _major : _minor, pair.Key, Grades[grade]);
        }
        // 远景干线图：官道以上与丝路，每格落到半分辨率的那一格(穿城也画，远看城只是一个点，路不该在城下断开)
        int trunkWidth = _trunk.Texture.width;
        foreach (var pair in roads)
        {
            bool silk = RoadPaintSystem.IsSilk(pair.Key);
            if (pair.Value < 3 && !silk) continue;
            WorldTile tile = tiles[pair.Key];
            int cell = tile.y / TrunkScale * trunkWidth + tile.x / TrunkScale;
            Color32 color = silk ? TrunkSilk : TrunkColor;
            if (silk || _trunk.Pixels[cell].a < color.a) Paint(_trunk, cell, color);
        }
        _uploads = 3;
    }

    private static void Clean(Sheet sheet)
    {
        foreach (int id in sheet.Painted) sheet.Pixels[id] = sheet.Empty;
        sheet.Painted.Clear();
    }

    private static void Upload(Sheet sheet)
    {
        int hash = 17;
        foreach (int id in sheet.Painted)
        {
            Color32 color = sheet.Pixels[id];
            hash = unchecked(hash * 31 + id);
            hash = unchecked(hash * 31 + (color.r | color.g << 8 | color.b << 16 | color.a << 24));
        }
        if (sheet.UploadedCount == sheet.Painted.Count && sheet.UploadedHash == hash) return;
        sheet.UploadedCount = sheet.Painted.Count;
        sheet.UploadedHash = hash;
        sheet.Texture.SetPixels32(sheet.Pixels);
        sheet.Texture.Apply(false);
    }

    // 画成城区的格有自己的街格，路不压上去(按格看，不按整块建成地块，见 PureMapPatch.UrbanTile)
    private static bool Outside(WorldTile[] tiles, int id)
    {
        WorldTile tile = tiles != null && id >= 0 && id < tiles.Length ? tiles[id] : null;
        return tile?.zone != null && !PureMapPatch.UrbanTile(tile);
    }

    private static void Paint(Sheet sheet, int id, Color32 color)
    {
        if (id < 0 || id >= sheet.Pixels.Length) return;
        sheet.Pixels[id] = color;
        sheet.Painted.Add(id);
    }
}
