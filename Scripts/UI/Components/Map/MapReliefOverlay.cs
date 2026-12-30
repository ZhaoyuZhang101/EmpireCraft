using System;
using System.Threading;
using EmpireCraft.Scripts.Diagnostics;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.services;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Components;

// 纯净地图：照地图风格(见 MapStyle)画的底图垫在国色底下(替下 MapInkWash 那层墨色)，地形起伏盖在国色上面。
// 地形分帧抄成一格一个字节，后台画(见 MapReliefBaker)，画好了一帧传一块；之后接着一圈圈核对，地形变了才重画
public static class MapReliefOverlay
{
    private const int ChunkTiles = 256;
    // 每帧抄、核对几格：头一遍快些，之后慢慢转
    private const int FirstTiles = 60000, SweepTiles = 6000;
    private const float RebakeSeconds = 10f;

    private sealed class Layer
    {
        public GameObject Object;
        public SpriteRenderer Renderer;
        public Texture2D Texture;
        public int Hash;
    }

    private sealed class Baked
    {
        public MapReliefBaker.Result Result;
        public int Stamp, Generation;
    }

    private static object _world;
    private static int _width, _height, _cols, _rows, _cursor, _generation, _bakedStamp = int.MinValue, _upload = -1;
    private static byte[] _kinds;
    private static bool _copied, _changed, _baking, _broken, _laid;
    private static float _bakedAt;
    private static volatile Baked _fresh;
    private static Baked _current;
    private static Layer[] _sheets = Array.Empty<Layer>(), _shades = Array.Empty<Layer>();
    private static Color32[] _pixels;

    // 设置里的「地形起伏」
    public static bool Relief { get; private set; } = true;
    // 底图已经铺好：不用再垫墨色
    public static bool SheetReady { get; private set; }

    public static void SetRelief(bool on) => Relief = on;

    // 设置里换了「地图风格」：国色、城市、道路、无人区都照新的重画
    public static void SetStyle(int index)
    {
        if (!MapTone.Use(index) || World.world?.zone_calculator == null) return;
        SmoothBorders.Restyled();
        EmpireCraft.Scripts.GamePatches.ZonePaintBudget.RepaintEverything();
        CityPlanOverlay.MarkAll();
        CityDetailOverlay.ResetWorldState();
        WildernessOverlay.ResetWorldState();
        RoadOverlay.Restyled();
    }

    private static int Stamp => MapTone.Version * 2 + (Relief ? 1 : 0);

    public static void Update()
    {
        MapBox world = World.world;
        SpriteRenderer source = world?.zone_calculator?.sprRnd;
        if (!ReferenceEquals(world?.tiles_list, _world) || MapBox.width != _width || MapBox.height != _height) Reset(world);
        MapStyle style = MapTone.Style;
        bool wanted = PureMapMode.Enabled && source?.sprite != null && !_broken && (style.HasSheet || Relief && style.HasRelief);
        if (!wanted || world?.tiles_list == null || _width <= 0)
        {
            SheetReady = false;
            Show(source, false);
            return;
        }
        try
        {
            using (FrameProfiler.Measure("地图底图·核对地形")) Sweep(world.tiles_list);
            Bake(style);
            Take(source);
        }
        catch (Exception exception)
        {
            _broken = true;
            LogService.LogWarning($"[EmpireCraft][地图底图] 出错，改回只垫一层颜色：{exception}");
        }
        // 头一遍铺齐了才露出来；之后重铺(地形变了、换了风格)旧的留着一块块换，不再垫回墨色，不然每重铺一次闪一下
        SheetReady = !_broken && _laid && style.HasSheet;
        Show(source, !_broken && _laid && source.enabled);
    }

    private static void Reset(MapBox world)
    {
        foreach (Layer layer in _sheets) Release(layer);
        foreach (Layer layer in _shades) Release(layer);
        _world = world?.tiles_list;
        _width = MapBox.width;
        _height = MapBox.height;
        _cols = (_width + ChunkTiles - 1) / ChunkTiles;
        _rows = (_height + ChunkTiles - 1) / ChunkTiles;
        _sheets = new Layer[_cols * _rows];
        _shades = new Layer[_cols * _rows];
        _kinds = null;
        // 后台还没交回来的那份留着：Take 看到不是这个世界的就丢掉
        _current = null;
        _copied = _changed = _broken = _laid = false;
        _cursor = 0;
        _upload = -1;
        _bakedStamp = int.MinValue;
        _generation++;
        SheetReady = false;
    }

    private static void Sweep(WorldTile[] tiles)
    {
        int count = _width * _height;
        if (tiles.Length < count) return;
        _kinds ??= new byte[count];
        int left = _copied ? SweepTiles : FirstTiles;
        while (left-- > 0)
        {
            byte kind = KindOf(tiles[_cursor]);
            if (_kinds[_cursor] != kind)
            {
                _kinds[_cursor] = kind;
                _changed = true;
            }
            if (++_cursor < count) continue;
            _cursor = 0;
            _copied = true;
            return;
        }
    }

    private static byte KindOf(WorldTile tile)
    {
        TileTypeBase type = tile?.main_type;
        if (type == null || type.lava) return MapReliefBaker.Other;
        if (type.ocean || type.liquid)
            return type.id == "deep_ocean" ? MapReliefBaker.Ocean : type.id == "close_ocean" ? MapReliefBaker.Sea : MapReliefBaker.Shallow;
        if (type.summit) return MapReliefBaker.Summit;
        if (type.mountains) return MapReliefBaker.Mountain;
        return type.id switch
        {
            "hills" => MapReliefBaker.Hill,
            "sand" => MapReliefBaker.Sand,
            "soil_high" => MapReliefBaker.High,
            PlateauTerrain.AlpineId => MapReliefBaker.Alpine,
            PlateauTerrain.LoessId => MapReliefBaker.Loess,
            PlateauTerrain.SteppeId => MapReliefBaker.Steppe,
            "grey_goo" => MapReliefBaker.Other,
            _ => MapReliefBaker.Low
        };
    }

    private static void Bake(MapStyle style)
    {
        if (!_copied || _baking || _upload >= 0 || _fresh != null) return;
        int stamp = Stamp;
        if (stamp == _bakedStamp && (!_changed || Time.unscaledTime - _bakedAt < RebakeSeconds)) return;
        _bakedStamp = stamp;
        _bakedAt = Time.unscaledTime;
        _changed = false;
        _baking = true;
        var kinds = (byte[])_kinds.Clone();
        int width = _width, height = _height, generation = _generation;
        bool relief = Relief;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var baked = new Baked { Stamp = stamp, Generation = generation };
            try
            {
                baked.Result = MapReliefBaker.Bake(kinds, width, height, style, relief);
            }
            catch (Exception)
            {
                // 主线程看到没有结果就改回只垫一层颜色(见 Take)
                baked.Result = null;
            }
            _fresh = baked;
        });
    }

    // 画好了：一帧传一块，没变的块不传
    private static void Take(SpriteRenderer source)
    {
        if (_fresh != null)
        {
            Baked fresh = _fresh;
            _fresh = null;
            _baking = false;
            if (fresh.Generation != _generation) _bakedStamp = int.MinValue;
            else if (fresh.Result == null) throw new InvalidOperationException("后台没画成");
            else
            {
                _current = fresh;
                _upload = 0;
            }
        }
        if (_upload < 0) return;
        using var timing = FrameProfiler.Measure("地图底图·传贴图");
        Upload(_sheets, _upload, _current.Result.Sheet, source, "EmpireCraftMapSheet");
        Upload(_shades, _upload, _current.Result.Shade, source, "EmpireCraftMapRelief");
        if (++_upload < _sheets.Length) return;
        _upload = -1;
        _laid = true;
        // 传完了，两张整图不占内存
        _current = null;
    }

    private static void Upload(Layer[] layers, int index, Color32[] from, SpriteRenderer source, string name)
    {
        int x0 = index % _cols * ChunkTiles, y0 = index / _cols * ChunkTiles;
        int w = Mathf.Min(ChunkTiles, _width - x0), h = Mathf.Min(ChunkTiles, _height - y0);
        int hash = 17;
        bool any = false;
        if (from != null)
        {
            if (_pixels == null || _pixels.Length != w * h) _pixels = new Color32[w * h];
            for (int y = 0; y < h; y++) Array.Copy(from, (y0 + y) * _width + x0, _pixels, y * w, w);
            foreach (Color32 pixel in _pixels)
            {
                any |= pixel.a != 0;
                hash = unchecked(hash * 31 + (pixel.r | pixel.g << 8 | pixel.b << 16 | pixel.a << 24));
            }
        }
        Layer layer = layers[index];
        if (!any)
        {
            Release(layer);
            layers[index] = null;
            return;
        }
        if (layer?.Object != null && layer.Hash == hash) return;
        if (layer?.Object == null)
        {
            // 带缩小的几级：拉远时山形、纸纹自己糊开变淡，不闪成一片碎点
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, true)
            {
                name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            var holder = new GameObject(name);
            holder.transform.SetParent(source.transform, false);
            var renderer = holder.AddComponent<SpriteRenderer>();
            Vector2 pivot = MapSheetOrder.Pivot(MapSheetOrder.Anchor(_width, _height, MapSheetOrder.Sheet), x0, y0, w, h);
            renderer.sprite = Sprite.Create(texture, new Rect(0f, 0f, w, h), pivot, 1f, 0, SpriteMeshType.FullRect);
            renderer.spriteSortPoint = SpriteSortPoint.Pivot;
            layers[index] = layer = new Layer { Object = holder, Renderer = renderer, Texture = texture };
        }
        layer.Hash = hash;
        layer.Texture.SetPixels32(_pixels);
        layer.Texture.Apply(true);
    }

    private static void Show(SpriteRenderer source, bool on)
    {
        if (_sheets.Length == 0) return;
        bool mini = on && MapBox.isRenderMiniMap();
        // 热力图层的深浅是读数，国旗图层铺的是旗面：不盖起伏
        bool shade = on && SmoothBorders.Toned && !SmoothBorders.FlagFillVisible;
        // 拉近、国色淡下去时跟着淡
        float share = on ? Mathf.Clamp01(source.color.a / 0.78f) : 0f;
        Bounds bounds = on ? source.sprite.bounds : default;
        for (int i = 0; i < _sheets.Length; i++)
        {
            // 底图与原来那层墨色同一级(见 MapInkWash)；起伏与色块同一级、盖在色块上(见 MapSheetOrder)，城市、道路都在它上面
            Place(_sheets[i], source, on, bounds, mini ? -1 : -3, 1f);
            Place(_shades[i], source, shade, bounds, 0, share);
        }
    }

    private static void Place(Layer layer, SpriteRenderer source, bool on, Bounds bounds, int order, float alpha)
    {
        if (layer?.Renderer == null) return;
        if (layer.Renderer.enabled != on) layer.Renderer.enabled = on;
        if (!on) return;
        float unitX = bounds.size.x / _width, unitY = bounds.size.y / _height;
        Transform at = layer.Object.transform;
        // 各块共用一个锚点(见 MapSheetOrder)
        Vector2 anchor = MapSheetOrder.Anchor(_width, _height, MapSheetOrder.Sheet);
        var position = new Vector3(bounds.min.x + anchor.x * unitX, bounds.min.y + anchor.y * unitY, 0f);
        if (at.localPosition != position) at.localPosition = position;
        var scale = new Vector3(unitX, unitY, 1f);
        if (at.localScale != scale) at.localScale = scale;
        layer.Renderer.sortingLayerID = source.sortingLayerID;
        layer.Renderer.sortingOrder = source.sortingOrder + order;
        var tint = new Color(1f, 1f, 1f, alpha);
        if (layer.Renderer.color != tint) layer.Renderer.color = tint;
    }

    private static void Release(Layer layer)
    {
        if (layer == null) return;
        if (layer.Object != null) Object.Destroy(layer.Object);
        if (layer.Texture != null) Object.Destroy(layer.Texture);
    }
}
