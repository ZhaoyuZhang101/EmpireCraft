using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 地图拉远时城市改画成小城标(用户 2026-12-23，照 Tasks/ui-mockups/city-relief.png；设置「城市显示」关得掉)：
//   · 十二系文化各一套(见 CityStyleSystem.Family，跟着城区建筑走，改建完才换)，首都、首府各有独立的图标，
//     其余按城郊档位 urban_tier 分五档；图集由 Tools/IconForge/city_marker_forge.py 生成；
//   · 越远越少：先隐去县城、小镇、村落，再隐去大城、都会、首府，最远只留大国首都；挤在一起时低一级的先隐去；
//   · 只突出重点(用户 2026-12-23 "地图上图标过多了")：首都按国的分量分三等(见 MapViewRules.CapitalGrade)，天子、霸主、大国的才用首都图标、
//     远近都画，中等国的当首府，一两城的小国按城的规模——列国林立时一城一国，全当首都就满屏都是；正在交战的城远近都画；
//     其余的让开国名和停着的兵牌，彼此隔开一段；
//   · 城市只画图标、平时不写城名，光标移到哪座才显示哪座的(用户 2026-12-23)；关城点不了，名字照写；
//   · 关城也标出来(见 RuralSettlementSystem.Forts)：两山夹一座关楼，样式随所在的城，与首府、大城同一级显隐，只看不点；
//   · 拉近到看得清城区(MapZoomTier.Near)就换回真实城区；点选只认图标(见 CityPick)，最远只剩首都那一档点不中。
// 图标在地图浮层画布上、兵牌之下，按屏幕像素定大小；平移只挪整层，缩放或隔 RefreshSeconds 才重排
public static class CityMarkers
{
    private const string Picture = "ui/citymap/markers";
    private const int CellW = 80, CellH = 70, Kinds = 8;
    private const int Capital = 0, Seat = 1, Metropolis = 2, BigCity = 3, County = 4, Town = 5, Village = 6, Pass = 7;
    // 城堡另一张图集(castle_marker_forge.py)：四系各三级，右半边是同一格的旗面，最下一行是围城的虚线圈
    private const string KeepPicture = "ui/citymap/castles", KeepTooltip = "empirecraft_castle";
    private const int KeepW = 80, KeepH = 84, KeepRows = 4;
    private static readonly int[] KeepWide = { 36, 36, 49 }, KeepHigh = { 41, 48, 53 };
    private static readonly Color Besieged = new Color32(236, 150, 54, 255), Guarded = new Color32(190, 190, 176, 255);
    private const float RefreshSeconds = 0.5f, ListSeconds = 2f, Margin = 160f;
    // 图标之间、图标与关名之间留几个屏幕像素
    private const float Gap = 3f;
    // 名字的字号(1080 高的屏幕)
    private const float Letters = 12f;

    // 图集的行序、各列图形的宽高(连描边)，与 city_marker_forge.py 一致
    private static readonly string[] Families =
        { "huaxia", "japan", "western", "roma", "viking", "arab", "persia", "egypt", "india", "aztec", "nomad", "woodland" };
    private static readonly int[] Wide = { 78, 56, 66, 56, 46, 42, 31, 74 }, High = { 61, 47, 52, 45, 39, 30, 23, 44 };
    // 城郊档位 0~4(赤贫、清贫、小康、殷实主城、富庶主城)各用哪一枚
    private static readonly int[] KindOfTier = { Village, Town, County, BigCity, Metropolis };

    private sealed class Entry
    {
        // 关城记它所在的城，Fort 是它自己
        public City City;
        public RuralSettlement Fort;
        // 城堡；Inland：内地的平时不画，光标移到它的城上才画
        public CastleData Keep;
        public bool Inland;
        public Vector2 World;
        public int Kind, Family, People;
        // 画到哪一级才露面(见 Level)、占地方的先后；Key 的不用让开别人；Petty 是小国的首都，国名就标着它
        public int Level, Order;
        public bool Key, Petty;
        // 只有关城写名字
        public string Name;
    }

    private struct Shown
    {
        public City City;
        public Rect Area;
    }

    private sealed class View
    {
        public Image Icon;
        public Text Label;
    }

    private sealed class KeepView
    {
        public Image Ring, Icon, Cloth, Store, Left;
        public Text Label;
    }

    private static readonly List<KeepView> KeepViews = new();
    private static readonly List<(CastleData castle, Rect area)> Keeps = new();
    private static readonly Sprite[] KeepSprites = new Sprite[KeepRows * 6];
    private static Sprite _ring;
    // 光标下的城堡、光标下那座城(它内地的城堡这时才画)
    private static CastleData _keep;
    private static City _peek;
    private static float _tipAt;
    private static readonly object KeepTip = new();

    public static bool Hovering => _keep != null;

    private static Text _hover;
    private static bool _enabled = true;
    private static RectTransform _root;
    private static CanvasGroup _group;
    private static object _world;
    private static float _listedAt = float.NegativeInfinity, _arrangedAt = float.NegativeInfinity, _size;
    private static int _width, _height;
    private static Vector3 _anchor;
    private static Vector2 _shift;
    private static bool _reported;
    private static readonly List<Entry> Entries = new();
    private static readonly List<Shown> Placed = new();
    private static readonly List<Rect> Taken = new();
    // 上一回画着的(城、关各按编号)：再让位要压得更深，免得在边上来回时忽隐忽现
    private static HashSet<long> _was = new(), _now = new();
    private static readonly List<View> Views = new();
    private static readonly Sprite[] Sprites = new Sprite[12 * Kinds];
    private static bool _loaded;

    public static void Set(bool on)
    {
        _enabled = on;
        _arrangedAt = float.NegativeInfinity;
    }

    // 设置「城市图标大小」：百分比，乘在 MapViewRules.marker_scale 上；点选范围、相互避让跟着图标走
    public const int SizeLeast = 40, SizeMost = 250;
    private static float _resize = 1f;

    public static void Resize(int percent)
    {
        _resize = Mathf.Clamp(percent, SizeLeast, SizeMost) / 100f;
        _arrangedAt = float.NegativeInfinity;
    }

    // 开着、且现在该画城市(国旗图层藏了城市的不算)
    public static bool Enabled => _enabled && Load() && PureMapPatch.CitiesShown && !SmoothBorders.FlagLabelsHidden;

    // 现在按城标点选：图标还没让位给真实城区
    public static bool Picking => Enabled && MapZoomTier.Current < MapZoomTier.Near;

    // 城区粗图让出多少(0~1)：换成城标时淡掉
    public static float PlanFade => Enabled ? MapZoomTier.Past(MapZoomTier.Near) : 1f;

    // 看全整张图时一格占多少屏幕像素
    private static float Whole => Mathf.Min(Screen.height / (float)Mathf.Max(1, MapBox.height), Screen.width / (float)Mathf.Max(1, MapBox.width));

    // 这么远画到哪一级：0 只画大国首都和交战的城，1 加首府、都会、大城，2 全画。城市图层本就是看城的，早些全画
    private static int Level(float pixels) =>
        Plates && pixels >= MapViewRules.Config.marker_major_max ? 2 : MapViewRules.Config.MarkerLevel(pixels, Whole);

    // 光标下的城标；最远只剩首都那一档点不中
    public static City Hit(Vector2 mouse)
    {
        if (!Picking || Level(MapZoomTier.Current) == 0) return null;
        foreach (Shown item in Placed)
            if (new Rect(item.Area.position + _shift, item.Area.size).Contains(mouse)) return Alive(item.City) ? item.City : null;
        return null;
    }

    // 这座城的图标在屏幕上占的地方；没画的答 false
    public static bool Find(City city, out Rect area)
    {
        foreach (Shown item in Placed)
        {
            if (!ReferenceEquals(item.City, city)) continue;
            area = new Rect(item.Area.position + _shift, item.Area.size);
            return true;
        }
        area = default;
        return false;
    }

    private static bool Alive(City city) => city?.data != null && !city.isRekt() && city.kingdom?.data != null && !city.kingdom.isNeutral();

    public static void Update()
    {
        try
        {
            Camera camera = World.world?.camera;
            float alpha = camera == null || !Enabled ? 0f : 1f - MapZoomTier.Past(MapZoomTier.Near);
            if (alpha <= 0.01f || !Ensure())
            {
                Hide();
                return;
            }
            if (!_root.gameObject.activeSelf) _root.gameObject.SetActive(true);
            _group.alpha = alpha;
            MapOverlayCanvas.Sync();
            float now = Time.unscaledTime;
            if (!ReferenceEquals(_world, World.world) || now - _listedAt >= ListSeconds)
            {
                _world = World.world;
                _listedAt = now;
                List();
            }
            Vector3 shift = camera.WorldToScreenPoint(Vector3.zero) - _anchor;
            if (now - _arrangedAt >= RefreshSeconds || _size != camera.orthographicSize || _width != Screen.width || _height != Screen.height ||
                Mathf.Abs(shift.x) > Margin * 0.8f || Mathf.Abs(shift.y) > Margin * 0.8f)
            {
                _arrangedAt = now;
                Arrange(camera);
                shift = Vector3.zero;
            }
            _shift = shift;
            _root.anchoredPosition = _shift / Mathf.Max(0.01f, MapOverlayCanvas.Current.scaleFactor);
            Hover();
        }
        catch (Exception error)
        {
            if (!_reported) LogService.LogError($"[EmpireCraft][城标] {error}");
            _reported = true;
            Hide();
        }
    }

    // 1080 高的屏幕一比一，更高的屏幕按比例放大
    internal static float Zoom => Mathf.Max(0.75f, Screen.height / 1080f);
    internal static float IconScale => Zoom * Mathf.Clamp(MapViewRules.Config.marker_scale, 0.2f, 2f) * _resize;

    // 城市图层自己有城名牌
    private static bool Plates => World.world.nameplate_manager?.getCurrentMode() == MetaType.City || CityViewMap.Active;

    // 光标下那座城的名字写在图标底下；最远只剩首都那一档点不中，名字照样显示
    private static void Hover()
    {
        City city = null;
        Rect area = default;
        if (!Plates && !WildernessOverlay.OverPanels())
        {
            Vector2 mouse = (Vector2)Input.mousePosition - _shift;
            foreach (Shown item in Placed)
            {
                if (!item.Area.Contains(mouse) || !Alive(item.City)) continue;
                city = item.City;
                area = item.Area;
                break;
            }
        }
        HoverKeep(city);
        if (_hover == null)
        {
            if (city == null) return;
            _hover = Label(_root);
        }
        if (_hover.enabled != (city != null)) _hover.enabled = city != null;
        if (city == null) return;
        // 新添的图标会排到后面，名字始终压在图标上
        _hover.transform.SetAsLastSibling();
        Write(_hover, city.GetCityName(), city.kingdom.capital == city ? new Color32(255, 227, 154, 255) : new Color32(244, 238, 222, 255),
            new Vector2(area.center.x, area.y));
    }

    // 把名字写在 foot(图标底边中点，屏幕像素)下面
    internal static void Write(Text label, string name, Color32 color, Vector2 foot)
    {
        float scale = Mathf.Max(0.01f, MapOverlayCanvas.Current.scaleFactor), letters = Letters * Zoom;
        label.text = name;
        label.color = color;
        // 字按画布单位给够大再缩回来，免得发糊
        label.fontSize = Mathf.Max(6, Mathf.RoundToInt(letters));
        label.rectTransform.localScale = Vector3.one / scale;
        label.rectTransform.anchoredPosition = new Vector2(foot.x, foot.y - letters * 0.75f) / scale;
    }

    private static void Hide()
    {
        LeaveKeep();
        _peek = null;
        Keeps.Clear();
        Placed.Clear();
        _arrangedAt = float.NegativeInfinity;
        if (_root != null && _root.gameObject.activeSelf) _root.gameObject.SetActive(false);
    }

    private static bool Load()
    {
        if (_loaded) return Sprites[0] != null;
        _loaded = true;
        Sprite sheet = SpriteTextureLoader.getSprite(Picture);
        if (sheet == null)
        {
            LogService.LogWarning($"[EmpireCraft][城标] 没有读到 {Picture}，拉远仍画城区");
            return false;
        }
        sheet.texture.filterMode = FilterMode.Bilinear;
        for (int row = 0; row < Families.Length; row++)
            for (int kind = 0; kind < Kinds; kind++)
                Sprites[row * Kinds + kind] = Sprite.Create(sheet.texture,
                    new Rect(sheet.rect.x + kind * CellW, sheet.rect.y + (Families.Length - 1 - row) * CellH, CellW, CellH), new Vector2(0.5f, 0f),
                    sheet.pixelsPerUnit, 0, SpriteMeshType.FullRect);
        LoadKeeps();
        return true;
    }

    private static bool Ensure()
    {
        Canvas canvas = MapOverlayCanvas.Ensure();
        if (canvas == null) return false;
        if (_root != null) return true;
        Views.Clear();
        KeepViews.Clear();
        var root = new GameObject("EmpireCraftCityMarkers", typeof(RectTransform), typeof(CanvasGroup));
        root.layer = canvas.gameObject.layer;
        _root = (RectTransform)root.transform;
        _root.SetParent(canvas.transform, false);
        // 垫在兵牌、皇帝标记之下
        _root.SetAsFirstSibling();
        _root.anchorMin = _root.anchorMax = _root.pivot = Vector2.zero;
        _root.sizeDelta = Vector2.zero;
        _group = root.GetComponent<CanvasGroup>();
        _group.blocksRaycasts = false;
        _group.interactable = false;
        return true;
    }

    private static void List()
    {
        Entries.Clear();
        int largest = 0;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom?.data != null && !kingdom.isRekt()) largest = Mathf.Max(largest, kingdom.countCities());
        foreach (City city in World.world.cities)
        {
            if (!Alive(city)) continue;
            WorldTile tile = city.getTile();
            Vector2 at = tile != null ? new Vector2(tile.x + 0.5f, tile.y + 0.5f) : (Vector2)city.city_center;
            int kind = KindOf(city, largest, out bool petty);
            bool fought = FrontSystem.Battles.TryGetValue(city.id, out FrontSystem.BattleView battle) && !FrontSystem.BattleOver(city, battle, false);
            Entries.Add(new Entry
            {
                City = city, World = at, Kind = kind, Petty = petty, Key = kind == Capital || fought,
                Level = kind == Capital || fought ? 0 : kind <= BigCity ? 1 : 2, Order = fought ? Mathf.Min(1, kind * 2) : kind * 2, Family = Mathf.Max(0, Array.IndexOf(Families, CityStyleSystem.Established(city))),
                People = city.getPopulationPeople()
            });
        }
        foreach (RuralSettlement fort in RuralSettlementSystem.Forts())
        {
            City city = RuralSettlementSystem.CityOf(fort);
            if (fort.ruined_at >= 0d || !Alive(city)) continue;
            string style = string.IsNullOrEmpty(fort.style) ? CityStyleSystem.Established(city) : fort.style;
            Entries.Add(new Entry
            {
                City = city, Fort = fort, World = new Vector2(fort.x + 0.5f, fort.y + 0.5f), Kind = Pass, Level = 1, Order = BigCity * 2 + 1,
                Family = Mathf.Max(0, Array.IndexOf(Families, style)), People = fort.size, Name = fort.name
            });
        }
        foreach (CastleData castle in CastleSystem.Castles())
        {
            City city = CastleSystem.CityOf(castle);
            if (castle.ruined_at >= 0d || !Alive(city) || _ring == null) continue;
            bool held = CastleSystem.HoldsOut(castle);
            Entries.Add(new Entry
            {
                City = city, Keep = castle, World = new Vector2(castle.x + 0.5f, castle.y + 0.5f), Key = held, Inland = !held && !city.IsBorderCity(),
                Level = held ? 0 : 1, Order = held ? 1 : BigCity * 2 + 2, Family = Mathf.Max(0, Array.IndexOf(KeepFamilies, CityStyleSystem.Established(city))), People = castle.level
            });
        }
        // 高一级的先占地方，同级的看人口；编号垫底，免得一样大的两座轮流隐现
        Entries.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order)
            : a.People != b.People ? b.People.CompareTo(a.People) : a.Fort != null && b.Fort != null ? a.Fort.id.CompareTo(b.Fort.id)
            : a.Keep != null && b.Keep != null ? a.Keep.id.CompareTo(b.Keep.id) : a.City.data.id.CompareTo(b.City.data.id));
    }

    // 大国首都、首府不论规模；首府是中等国的首都、一方法理(辖两座城以上)的治所和各京。petty：小国的首都
    private static int KindOf(City city, int largest, out bool petty)
    {
        petty = false;
        Kingdom kingdom = city.kingdom;
        if (kingdom.capital == city)
        {
            int grade = MapViewRules.Config.CapitalGrade(kingdom.IsEmpire() || UnificationSystem.IsHegemon(kingdom) || ZhouEraSystem.IsHegemon(kingdom),
                kingdom.IsInEmpire(), kingdom.countCities(), largest);
            if (grade == 2) return Capital;
            if (grade == 1) return Seat;
            petty = true;
        }
        KingdomTitle title = city.GetTitle();
        if (title != null && title.title_capital == city && title.city_list?.Count > 1 || MultiCapitalSystem.IsJing(city)) return Seat;
        int tier = city.GetOrCreate().urban_tier;
        return KindOfTier[Mathf.Clamp(tier < 0 ? EconomicCircleSystem.RegionTier(city) : tier, 0, 4)];
    }

    private static void Arrange(Camera camera)
    {
        _size = camera.orthographicSize;
        _width = Screen.width;
        _height = Screen.height;
        _anchor = camera.WorldToScreenPoint(Vector3.zero);
        Placed.Clear();
        Taken.Clear();
        float scale = Mathf.Max(0.01f, MapOverlayCanvas.Current.scaleFactor), pixels = MapZoomTier.Current;
        float zoom = Zoom, icon = IconScale;
        int level = Level(pixels);
        bool plates = Plates;
        float apart = level < 2 && !plates ? Mathf.Max(Gap, MapViewRules.Config.marker_gap * zoom) : Gap;
        _now.Clear();
        // 有城名牌时图标挪到牌子上面
        float lift = plates ? 18f * zoom : -High[County] * icon * 0.5f;
        float letters = Letters * zoom;
        int used = 0, keeps = 0;
        Keeps.Clear();
        foreach (Entry entry in Entries)
        {
            if (entry.Level > level || !Alive(entry.City) || entry.Inland && entry.City != _peek) continue;
            Vector3 screen = camera.WorldToScreenPoint(entry.World);
            if (screen.x < -Margin || screen.y < -Margin || screen.x > Screen.width + Margin || screen.y > Screen.height + Margin) continue;
            if (entry.Keep != null)
            {
                if (PlaceKeep(entry, keeps, screen, icon, lift, letters, scale, entry.Key ? Gap : apart, plates)) keeps++;
                continue;
            }
            float wide = Wide[entry.Kind] * icon, high = High[entry.Kind] * icon;
            var area = new Rect(Mathf.Round(screen.x - wide / 2f), Mathf.Round(screen.y + lift), wide, high);
            if (Crowded(area, entry.Key ? Gap : apart)) continue;
            long id = entry.Fort != null ? -1L - entry.Fort.id : entry.City.id;
            if (!entry.Key && !plates && Covered(area, _was.Contains(id), level < 2 || entry.Petty)) continue;
            _now.Add(id);
            Taken.Add(area);
            if (entry.Fort == null) Placed.Add(new Shown { City = entry.City, Area = area });
            View view = used < Views.Count ? Views[used] : Add();
            used++;
            if (!view.Icon.gameObject.activeSelf) view.Icon.gameObject.SetActive(true);
            view.Icon.sprite = Sprites[entry.Family * Kinds + entry.Kind];
            RectTransform rect = view.Icon.rectTransform;
            rect.anchoredPosition = new Vector2(area.x + wide / 2f, area.y) / scale;
            rect.sizeDelta = new Vector2(CellW * icon, CellH * icon) / scale;
            // 关名写在图标底下，放不下的不写；城市不写
            float length = CorpsTooltipRows.Measure(entry.Name ?? string.Empty) / 6f * letters;
            var words = new Rect(screen.x - length / 2f, area.y - letters * 1.4f, length, letters * 1.3f);
            bool named = entry.Fort != null && !string.IsNullOrEmpty(entry.Name) && !Crowded(words, Gap, area);
            if (named) Taken.Add(words);
            if (view.Label.enabled != named) view.Label.enabled = named;
            if (!named) continue;
            Write(view.Label, entry.Name, new Color32(244, 238, 222, 255), Vector2.zero);
        }
        for (int i = used; i < Views.Count; i++)
            if (Views[i].Icon.gameObject.activeSelf) Views[i].Icon.gameObject.SetActive(false);
        for (int i = keeps; i < KeepViews.Count; i++)
            if (KeepViews[i].Ring.transform.parent.gameObject.activeSelf) KeepViews[i].Ring.transform.parent.gameObject.SetActive(false);
        (_was, _now) = (_now, _was);
    }

    #region 城堡(见 CastleSystem)：平时只画边境的，城丢了还在守的一律画

    private static readonly string[] KeepFamilies = { "western", "roma", "viking", "arab" };

    private static void LoadKeeps()
    {
        Sprite sheet = SpriteTextureLoader.getSprite(KeepPicture);
        if (sheet == null)
        {
            LogService.LogWarning($"[EmpireCraft][城标] 没有读到 {KeepPicture}，城堡不画图标");
            return;
        }
        sheet.texture.filterMode = FilterMode.Bilinear;
        for (int row = 0; row < KeepRows; row++)
            for (int column = 0; column < 6; column++)
                KeepSprites[row * 6 + column] = Sprite.Create(sheet.texture, new Rect(sheet.rect.x + column * KeepW, sheet.rect.y + (KeepRows - row) * KeepH, KeepW, KeepH),
                    new Vector2(0.5f, 0f), sheet.pixelsPerUnit, 0, SpriteMeshType.FullRect);
        _ring = Sprite.Create(sheet.texture, new Rect(sheet.rect.x, sheet.rect.y, KeepW * 2, KeepH), new Vector2(0.5f, 0.5f), sheet.pixelsPerUnit, 0, SpriteMeshType.FullRect);
    }

    private static bool PlaceKeep(Entry entry, int index, Vector3 screen, float icon, float lift, float letters, float scale, float apart, bool plates)
    {
        CastleData castle = entry.Keep;
        int column = Mathf.Clamp(castle.level, 1, 3) - 1, state = CastleSystem.State(castle);
        float wide = KeepWide[column] * icon, high = KeepHigh[column] * icon;
        var area = new Rect(Mathf.Round(screen.x - wide / 2f), Mathf.Round(screen.y + lift), wide, high);
        if (Crowded(area, apart)) return false;
        long id = long.MinValue + castle.id;
        if (!entry.Key && !entry.Inland && !plates && Covered(area, _was.Contains(id), true)) return false;
        _now.Add(id);
        Taken.Add(area);
        Keeps.Add((castle, area));
        KeepView view = index < KeepViews.Count ? KeepViews[index] : AddKeep();
        var root = (RectTransform)view.Ring.transform.parent;
        if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
        root.anchoredPosition = new Vector2(area.x + wide / 2f, area.y) / scale;
        view.Icon.sprite = KeepSprites[entry.Family * 6 + column];
        view.Cloth.sprite = KeepSprites[entry.Family * 6 + column + 3];
        view.Icon.rectTransform.sizeDelta = view.Cloth.rectTransform.sizeDelta = new Vector2(KeepW, KeepH) * icon / scale;
        view.Cloth.color = PureMapPatch.FlagColor(CastleSystem.OwnerOf(castle));
        view.Ring.enabled = state != CastleRules.Loose;
        view.Ring.color = state == CastleRules.Invested ? Besieged : Guarded;
        view.Ring.rectTransform.sizeDelta = new Vector2(KeepW * 2, KeepH) * icon * 0.95f / scale;
        view.Ring.rectTransform.anchoredPosition = new Vector2(0f, 11f * icon) / scale;
        bool store = state == CastleRules.Invested;
        view.Store.enabled = view.Left.enabled = store;
        if (store)
        {
            float full = 36f * icon / scale, left = Mathf.Clamp01(castle.stores / Mathf.Max(1f, CastleRules.Config.Stores(castle.level)));
            view.Store.rectTransform.sizeDelta = new Vector2(full + 2f, 5f * icon / scale);
            view.Left.rectTransform.sizeDelta = new Vector2(full * left, 3f * icon / scale);
            view.Store.rectTransform.anchoredPosition = new Vector2(0f, -7f * icon / scale);
            view.Left.rectTransform.anchoredPosition = new Vector2(-full / 2f, -7f * icon / scale);
            view.Left.color = left > 0.35f ? new Color32(214, 170, 72, 255) : new Color32(206, 74, 52, 255);
        }
        view.Label.enabled = state != CastleRules.Loose;
        if (state != CastleRules.Loose)
            Write(view.Label, state == CastleRules.Invested ? string.Format(LM.Get("castle_mark_siege"), castle.siege_months) : LM.Get("castle_mark_watched"),
                new Color32(244, 238, 222, 255), new Vector2(0f, -(store ? 11f : 6f) * icon));
        return true;
    }

    private static KeepView AddKeep()
    {
        var root = new GameObject("Castle", typeof(RectTransform));
        root.layer = _root.gameObject.layer;
        var rect = (RectTransform)root.transform;
        rect.SetParent(_root, false);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        Image Part(string name, float pivotX, float pivotY, Sprite sprite, Color color)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
            image.gameObject.layer = root.layer;
            image.transform.SetParent(rect, false);
            image.raycastTarget = false;
            image.sprite = sprite;
            image.color = color;
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            image.rectTransform.pivot = new Vector2(pivotX, pivotY);
            return image;
        }
        var view = new KeepView
        {
            Ring = Part("Ring", 0.5f, 0.5f, _ring, Color.white), Icon = Part("Icon", 0.5f, 0f, null, Color.white), Cloth = Part("Cloth", 0.5f, 0f, null, Color.white),
            Store = Part("Store", 0.5f, 0.5f, null, new Color32(24, 20, 16, 255)), Left = Part("Left", 0f, 0.5f, null, Color.white), Label = Label(rect)
        };
        KeepViews.Add(view);
        return view;
    }

    private static void LeaveKeep()
    {
        if (_keep == null) return;
        _keep = null;
        Tooltip.hideTooltip(null, true, string.Empty);
    }

    private static void HoverKeep(City city)
    {
        CastleData found = null;
        if (!WildernessOverlay.OverPanels() && !ScrollWindow.isWindowActive() && !World.world.isOverUI())
        {
            Vector2 mouse = (Vector2)Input.mousePosition - _shift;
            foreach ((CastleData castle, Rect area) in Keeps)
                if (area.Contains(mouse)) found = castle;
        }
        // 移到城上就把它内地的城堡也画出来；移到城堡上时照旧留着
        City peek = found != null ? CastleSystem.CityOf(found) : city;
        if (peek != _peek)
        {
            _peek = peek;
            _arrangedAt = float.NegativeInfinity;
        }
        if (found != _keep)
        {
            if (found == null) LeaveKeep();
            _keep = found;
            _tipAt = float.NegativeInfinity;
        }
        if (_keep == null || Input.GetMouseButton(0) || Time.unscaledTime - _tipAt < 1f) return;
        _tipAt = Time.unscaledTime;
        Tooltip.show(KeepTip, KeepTooltip, new TooltipData { tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false });
    }

    public static string KeepTooltipType => KeepTooltip;

    public static void ShowKeepTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        if (_keep is not { } castle) return;
        tooltip.clear();
        tooltip.setTitle(CastleSystem.Name(castle), "", "#E8BC55");
        void Line(string key, string value, string hex = "#F0E8D2") => tooltip.addLineText(LM.Get(key), value, hex, pPercent: false, pLocalize: false, pLimitValue: 40);
        bool held = CastleSystem.HoldsOut(castle);
        int state = CastleSystem.State(castle);
        Line("castle_tip_level", CastleSystem.LevelName(castle));
        Kingdom owner = CastleSystem.OwnerOf(castle);
        Line("castle_tip_owner", owner?.GetKingdomName() ?? "?", owner?.getColor()?.color_text ?? "#F0E8D2");
        if (!string.IsNullOrEmpty(castle.keeper)) Line("castle_tip_keeper", castle.keeper);
        Line("castle_tip_garrison", Mathf.RoundToInt(held ? castle.garrison : CastleRules.Config.Garrison(castle.level)).ToString());
        Line("castle_tip_stores", string.Format(LM.Get("castle_tip_months"), Mathf.CeilToInt(held ? castle.stores : CastleRules.Config.Stores(castle.level))), "#D6AA48");
        if (!held) return;
        Kingdom watcher = CastleSystem.WatcherOf(castle);
        Line("castle_tip_siege", state == CastleRules.Loose || watcher == null ? LM.Get("castle_tip_loose")
            : watcher.GetKingdomName() + " " + (state == CastleRules.Invested ? string.Format(LM.Get("castle_tip_month"), castle.siege_months) : LM.Get("castle_mark_watched")), "#E2785A");
        tooltip.addBottomDescription(LM.Get("castle_tip_effect"));
    }

    #endregion

    // 压着国名(names 才查)或停着的兵牌。shown：上一回画着的，压进去四分之一才算
    private static bool Covered(Rect area, bool shown, bool names)
    {
        if (shown) area = new Rect(area.x + area.width * 0.25f, area.y + area.height * 0.25f, area.width * 0.5f, area.height * 0.5f);
        return names && TerritoryLabelRenderer.Covers(area) || CorpsMapRenderer.Covers(area);
    }

    private static bool Crowded(Rect area, float gap, Rect? own = null)
    {
        var wider = new Rect(area.x - gap, area.y - gap, area.width + 2f * gap, area.height + 2f * gap);
        foreach (Rect taken in Taken)
            if (taken != own && taken.Overlaps(wider)) return true;
        return false;
    }

    private static View Add()
    {
        var icon = new GameObject("City", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
        icon.gameObject.layer = _root.gameObject.layer;
        icon.transform.SetParent(_root, false);
        icon.raycastTarget = false;
        RectTransform rect = icon.rectTransform;
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.pivot = new Vector2(0.5f, 0f);
        var view = new View { Icon = icon, Label = Label(icon.transform) };
        Views.Add(view);
        return view;
    }

    internal static Text Label(Transform parent)
    {
        var label = new GameObject("Name", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text), typeof(Outline)).GetComponent<Text>();
        label.gameObject.layer = parent.gameObject.layer;
        label.transform.SetParent(parent, false);
        Font font = MapOverlayCanvas.NameplateFont();
        label.font = font != null ? font : Resources.GetBuiltinResource<Font>("Arial.ttf");
        label.alignment = TextAnchor.MiddleCenter;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.raycastTarget = false;
        label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        label.rectTransform.sizeDelta = Vector2.zero;
        Outline edge = label.GetComponent<Outline>();
        edge.effectColor = new Color(0.06f, 0.05f, 0.04f, 0.9f);
        edge.effectDistance = new Vector2(1f, -1f);
        return label;
    }
}
