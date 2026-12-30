using System;
using System.Collections.Generic;
using System.Threading;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 近景的精细路网(用户 2026-12-20 "城市不丑了这个路还是好丑"，看了参考稿 Tasks/ui-mockups/road-style.png 定"整个游戏都是像素，用像素线")：
//   · 以前近景也是一格一像素的路网图(见 RoadOverlay)：拉近后一格七八个屏幕像素，路是一格宽的大台阶，两边再描一格黑边；
//     城外那一圈又被城市精细层盖住，每座城四周都缺一截。
//   · 现在照城市精细层的精度(一格 4×4，见 PureMapPatch.DetailScale)画像素线：修通的路格先细化成一格宽的骨架，按岔口断成一段段，
//     每段拉直、削角后落到细格上——一条路一笔连下来，几条路挤在一起的地方只画一条；
//     官道、公路两格宽，柏油公路三格，驿道一格，都带一格投影；土路、在修的路、无人区小径、航线是断续的细线；过水的格两边描栏杆(桥)。
//   · 分上下两层：城外的格画在城市精细层之上(长城、法理纹之下)；城区与城外镇、村、关城的格(见 PureMapPatch.CoveredTile)
//     画在城市平面图之下——城画出来就盖住这段，像路进了城门；城没画出来(精细层只画镜头近处十二座，镜头停稳才生成)时路照样连到城心
//     (用户同日 "城市放大后会隐藏，这个时候道路就是一段一段的")。
//   · 地图切成 ChunkTiles 格见方的小块，只画镜头里(连同四周一块)的，每帧画到 BudgetMs 为止，近处先画；离开镜头的至多留 MaxChunks 块。
//     细化、分段、落细格这些不碰世界对象的活在后台线程算(见 RoadFineGeometry)，主线程只拷一份路格，最后按块判上下层、上色、上传。
// 什么远近显示、显示多浓由 RoadOverlay 定(近景才出，远一点换回一格一像素的那张)。
public static class RoadFineOverlay
{
    private const int Scale = RoadFineGeometry.Scale, ChunkTiles = RoadFineGeometry.ChunkTiles, Size = RoadFineGeometry.Size;
    private const int MaxChunks = 144;
    private const double BudgetMs = 1.5d;
    private static readonly double TicksPerMs = global::System.Diagnostics.Stopwatch.Frequency / 1000d;

    private sealed class Layer
    {
        public GameObject Object;
        public SpriteRenderer Renderer;
        public Texture2D Texture;
        public bool Filled;
        public int Hash;
    }

    private sealed class Chunk
    {
        public int Cx, Cy, Stamp = -1;
        public float Seen;
        public readonly Layer Upper = new(), Lower = new();
    }

    private static readonly Dictionary<int, Chunk> Chunks = new();
    private static readonly List<(Chunk chunk, float distance)> Due = new();
    private static readonly Color32[] UpperPixels = new Color32[Size * Size], LowerPixels = new Color32[Size * Size];
    // 判上下层时按格缓存：1 判过、2 城盖得住、4 水面、8 小径画得、16 有路
    private static readonly byte[] TileState = new byte[ChunkTiles * ChunkTiles];
    private static RoadFineGeometry.Result _result;
    private static volatile RoadFineGeometry.Result _fresh;
    private static volatile string _error;
    private static volatile bool _building;
    // 算着的时候路格又变了：算完接着再算(神力画路时每四分之一秒一变)
    private static bool _pending;
    // 换了世界加一：后台算完时世界已经换了的结果不要
    private static volatile int _generation;
    private static int _stamp, _builtVersion = -1, _width, _height;
    private static object _world;
    private static float _alpha;

    public static void ResetWorldState()
    {
        foreach (Chunk chunk in Chunks.Values)
        {
            Release(chunk.Upper);
            Release(chunk.Lower);
        }
        Chunks.Clear();
        _result = null;
        _fresh = null;
        _pending = false;
        _generation++;
        _builtVersion = -1;
        _stamp++;
        _world = null;
    }

    // 路网图层到了该重画的时候(见 RoadOverlay)：路格变了才重新细化，不然只重判上下层(城在长)
    public static void Redraw()
    {
        if (World.world?.tiles_list == null) return;
        if (_builtVersion == RoadNetwork.Version || _building)
        {
            _pending |= _building;
            _stamp++;
            return;
        }
        _pending = false;
        RoadFineGeometry.Input snapshot;
        using (FrameProfiler.Measure("精细路网·拷路格")) snapshot = TakeSnapshot();
        _builtVersion = RoadNetwork.Version;
        _building = true;
        int generation = _generation;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                RoadFineGeometry.Result built = RoadFineGeometry.Build(snapshot);
                if (generation == _generation) _fresh = built;
            }
            catch (Exception exception)
            {
                _error = exception.Message;
            }
            finally
            {
                _building = false;
            }
        });
    }

    // 每帧：alpha 为 0 时全藏；upper、lower 是上下两层的层次(相对国色色块)
    public static void Update(SpriteRenderer source, float alpha, int upper, int lower)
    {
        MapBox world = World.world;
        if (!ReferenceEquals(_world, world) || MapBox.width != _width || MapBox.height != _height)
        {
            ResetWorldState();
            _world = world;
            _width = MapBox.width;
            _height = MapBox.height;
        }
        if (_error != null)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][精细路网] 细化失败: {_error}");
            _error = null;
            _builtVersion = -1;
        }
        RoadFineGeometry.Result fresh = _fresh;
        if (fresh != null)
        {
            _fresh = null;
            _result = fresh;
            _stamp++;
        }
        if (_pending && !_building) Redraw();
        _alpha = alpha;
        if (alpha <= 0.01f || source?.sprite == null || world?.camera == null || _result == null)
        {
            Hide();
            return;
        }
        using (FrameProfiler.Measure("精细路网·上色")) Paint(source, world.camera);
        Show(source, upper, lower);
        Trim();
    }

    private static RoadFineGeometry.Input TakeSnapshot()
    {
        var snapshot = new RoadFineGeometry.Input { Width = MapBox.width, Height = MapBox.height };
        WorldTile[] tiles = World.world.tiles_list;
        foreach (var pair in RoadNetwork.RoadTileGrades)
        {
            int id = pair.Key;
            if (id < 0 || id >= tiles.Length || tiles[id] == null) continue;
            snapshot.Tiles.Add(id);
            snapshot.Kinds.Add(RoadPaintSystem.IsSilk(id) ? RoadFineGeometry.Silk : (byte)Mathf.Clamp(pair.Value, RoadFineGeometry.Dirt, RoadFineGeometry.Asphalt));
            if (tiles[id].Type?.liquid == true) snapshot.Wet.Add(id);
        }
        foreach (int id in RoadNetwork.BuildingTileIds)
        {
            if (id < 0 || id >= tiles.Length || tiles[id] == null) continue;
            snapshot.Tiles.Add(id);
            snapshot.Kinds.Add(RoadFineGeometry.Building);
        }
        // 小径：没修通的陆路(修通的有路格)，画的时候只留无人区里的
        foreach (var pair in RoadNetwork.Plans)
            if (pair.Value.line.Count > 1 && RoadBuildingSystem.Get(pair.Key) is not { grade: > 0 })
                snapshot.Trails.Add(pair.Value.line.ToArray());
        foreach (RoadNetwork.RoadPlan plan in RoadNetwork.LanePlans)
            if (plan.line.Count > 1) snapshot.Lanes.Add(plan.line.ToArray());
        return snapshot;
    }

    #region 主线程：按块判上下层、上色、上传

    private static void Paint(SpriteRenderer source, Camera camera)
    {
        RoadFineGeometry.Result result = _result;
        RectInt view = ViewChunks(camera, source, result.Cols);
        float now = Time.unscaledTime, cx = view.center.x, cy = view.center.y;
        Due.Clear();
        for (int y = view.yMin; y < view.yMax; y++)
        for (int x = view.xMin; x < view.xMax; x++)
        {
            int key = y * result.Cols + x;
            bool has = result.Chunks.ContainsKey(key);
            Chunks.TryGetValue(key, out Chunk chunk);
            if (chunk == null)
            {
                if (!has) continue;
                chunk = new Chunk { Cx = x, Cy = y };
                Chunks[key] = chunk;
            }
            chunk.Seen = now;
            if (chunk.Stamp != _stamp) Due.Add((chunk, (x - cx) * (x - cx) + (y - cy) * (y - cy)));
        }
        if (Due.Count == 0) return;
        Due.Sort((a, b) => a.distance.CompareTo(b.distance));
        long deadline = global::System.Diagnostics.Stopwatch.GetTimestamp() + (long)(BudgetMs * TicksPerMs);
        foreach ((Chunk chunk, _) in Due)
        {
            Raster(chunk, result, source);
            if (global::System.Diagnostics.Stopwatch.GetTimestamp() > deadline) break;
        }
    }

    // 镜头范围(按块，四周各多一块)
    private static RectInt ViewChunks(Camera camera, SpriteRenderer source, int cols)
    {
        Sprite reference = source.sprite;
        float ppu = reference.pixelsPerUnit;
        Vector3 a = source.transform.InverseTransformPoint(camera.ViewportToWorldPoint(new Vector3(0f, 0f, 0f)));
        Vector3 b = source.transform.InverseTransformPoint(camera.ViewportToWorldPoint(new Vector3(1f, 1f, 0f)));
        float x0 = Mathf.Min(a.x, b.x) * ppu + reference.pivot.x, x1 = Mathf.Max(a.x, b.x) * ppu + reference.pivot.x;
        float y0 = Mathf.Min(a.y, b.y) * ppu + reference.pivot.y, y1 = Mathf.Max(a.y, b.y) * ppu + reference.pivot.y;
        int rows = (_height + ChunkTiles - 1) / ChunkTiles;
        int cx0 = Mathf.Clamp(Mathf.FloorToInt(x0 / ChunkTiles) - 1, 0, cols), cx1 = Mathf.Clamp(Mathf.FloorToInt(x1 / ChunkTiles) + 2, 0, cols);
        int cy0 = Mathf.Clamp(Mathf.FloorToInt(y0 / ChunkTiles) - 1, 0, rows), cy1 = Mathf.Clamp(Mathf.FloorToInt(y1 / ChunkTiles) + 2, 0, rows);
        return new RectInt(cx0, cy0, cx1 - cx0, cy1 - cy0);
    }

    private static void Raster(Chunk chunk, RoadFineGeometry.Result result, SpriteRenderer source)
    {
        chunk.Stamp = _stamp;
        Array.Clear(UpperPixels, 0, UpperPixels.Length);
        Array.Clear(LowerPixels, 0, LowerPixels.Length);
        Array.Clear(TileState, 0, TileState.Length);
        int upperCount = 0, lowerCount = 0;
        if (result.Chunks.TryGetValue(chunk.Cy * result.Cols + chunk.Cx, out int[] pixels))
            foreach (int packed in pixels)
            {
                int lx = packed & 127, ly = packed >> 7 & 127;
                byte kind = (byte)(packed >> 14 & 15);
                byte state = State(chunk, lx / Scale, ly / Scale);
                bool lower = (state & 2) != 0;
                if (kind == RoadFineGeometry.Trail && (state & 8) == 0 || kind == RoadFineGeometry.Lane && (state & 4) == 0 ||
                    kind == RoadFineGeometry.Rail && (state & 4) == 0) continue;
                if (kind == RoadFineGeometry.Trail || kind == RoadFineGeometry.Lane) lower = false;
                int index = ly * Size + lx;
                if (lower)
                {
                    if (LowerPixels[index].a == 0) lowerCount++;
                    LowerPixels[index] = InkOf(kind);
                }
                else
                {
                    if (UpperPixels[index].a == 0) upperCount++;
                    UpperPixels[index] = InkOf(kind);
                }
            }
        Upload(chunk, chunk.Upper, UpperPixels, upperCount, source, "EmpireCraftRoadsFine");
        Upload(chunk, chunk.Lower, LowerPixels, lowerCount, source, "EmpireCraftRoadsFineUnder");
    }

    private static byte State(Chunk chunk, int lx, int ly)
    {
        int index = ly * ChunkTiles + lx;
        byte state = TileState[index];
        if (state != 0) return state;
        state = 1;
        WorldTile tile = World.world.GetTile(chunk.Cx * ChunkTiles + lx, chunk.Cy * ChunkTiles + ly);
        if (tile != null)
        {
            if (PureMapPatch.CoveredTile(tile)) state |= 2;
            if (tile.Type?.liquid == true) state |= 4;
            bool road = RoadNetwork.IsRoadTile(tile);
            if (road) state |= 16;
            // 小径只画在无人区里(城的地上是村镇、田野，路线没修不画)，修了路的格不画
            TileZone zone = tile.zone;
            if (!road && zone != null && zone.city == null && WildernessSystem.IsWild(zone)) state |= 8;
        }
        TileState[index] = state;
        return state;
    }

    // 纸底的地图风格里路往深色靠(见 MapTone.Road)；丝路、影子、栏杆照旧
    private static Color32 InkOf(byte kind) =>
        kind is RoadFineGeometry.Silk or RoadFineGeometry.Shadow or RoadFineGeometry.Rail ? RoadFineGeometry.Inks[kind] : MapTone.Road(RoadFineGeometry.Inks[kind]);

    private static void Upload(Chunk chunk, Layer layer, Color32[] pixels, int count, SpriteRenderer source, string name)
    {
        if (count == 0)
        {
            layer.Filled = false;
            if (layer.Renderer != null) layer.Renderer.enabled = false;
            return;
        }
        int hash = count;
        for (int i = 0; i < pixels.Length; i++)
        {
            Color32 c = pixels[i];
            if (c.a != 0) hash = unchecked(hash * 31 + i * 7 + (c.r | c.g << 8 | c.b << 16 | c.a << 24));
        }
        if (layer.Texture == null)
        {
            layer.Texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            layer.Hash = ~hash;
        }
        if (layer.Object == null)
        {
            Sprite reference = source.sprite;
            float ppu = reference.pixelsPerUnit;
            layer.Object = new GameObject(name);
            layer.Renderer = layer.Object.AddComponent<SpriteRenderer>();
            // 一格 Scale 个细格：每单位像素多 Scale 倍，铺出来与色块一样大
            layer.Renderer.sprite = Sprite.Create(layer.Texture, new Rect(0f, 0f, Size, Size), Vector2.zero, ppu * Scale);
            layer.Object.transform.SetParent(source.transform, false);
            layer.Object.transform.localPosition = new Vector3((chunk.Cx * ChunkTiles - reference.pivot.x) / ppu,
                (chunk.Cy * ChunkTiles - reference.pivot.y) / ppu, 0f);
        }
        layer.Filled = true;
        if (layer.Hash == hash) return;
        layer.Hash = hash;
        layer.Texture.SetPixels32(pixels);
        layer.Texture.Apply(false);
    }

    private static void Show(SpriteRenderer source, int upper, int lower)
    {
        var tint = new Color(1f, 1f, 1f, _alpha);
        foreach (Chunk chunk in Chunks.Values)
        {
            Place(chunk.Upper, source, tint, upper);
            Place(chunk.Lower, source, tint, lower);
        }
    }

    private static void Place(Layer layer, SpriteRenderer source, Color tint, int order)
    {
        if (layer.Renderer == null) return;
        bool on = layer.Filled && source.enabled;
        if (layer.Renderer.enabled != on) layer.Renderer.enabled = on;
        if (!on) return;
        if (layer.Renderer.color != tint) layer.Renderer.color = tint;
        if (layer.Renderer.sortingLayerID != source.sortingLayerID) layer.Renderer.sortingLayerID = source.sortingLayerID;
        if (layer.Renderer.sortingOrder != source.sortingOrder + order) layer.Renderer.sortingOrder = source.sortingOrder + order;
    }

    private static void Hide()
    {
        foreach (Chunk chunk in Chunks.Values)
        {
            if (chunk.Upper.Renderer != null && chunk.Upper.Renderer.enabled) chunk.Upper.Renderer.enabled = false;
            if (chunk.Lower.Renderer != null && chunk.Lower.Renderer.enabled) chunk.Lower.Renderer.enabled = false;
        }
    }

    // 块多了：丢最久没进镜头的
    private static void Trim()
    {
        if (Chunks.Count <= MaxChunks) return;
        var order = new List<KeyValuePair<int, Chunk>>(Chunks);
        order.Sort((a, b) => a.Value.Seen.CompareTo(b.Value.Seen));
        for (int i = 0; i < order.Count - MaxChunks; i++)
        {
            Release(order[i].Value.Upper);
            Release(order[i].Value.Lower);
            Chunks.Remove(order[i].Key);
        }
    }

    private static void Release(Layer layer)
    {
        if (layer.Object != null) UnityEngine.Object.Destroy(layer.Object);
        if (layer.Renderer != null && layer.Renderer.sprite != null) UnityEngine.Object.Destroy(layer.Renderer.sprite);
        if (layer.Texture != null) UnityEngine.Object.Destroy(layer.Texture);
        layer.Object = null;
        layer.Renderer = null;
        layer.Texture = null;
        layer.Filled = false;
    }

    #endregion
}
