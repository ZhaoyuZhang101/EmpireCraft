using System.Collections.Generic;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 图层城墙(见 MapWallSystem)：按像素画成长城——墙身石色，垛口一明一暗相间；斜着走的地方补一格转角砖，墙身连成一线
// (不是一串虚点)；隔六格左右一座敌楼(3×3 的方台：深色外圈、浅色楼顶)；东南一侧落一道影子。单独一张与地图等大的贴图，盖在色块与路网之上(无主的荒地、山上也画得出)，远近都画——
// 长城是地标，拉远也看得见。城墙变了才重画
// 关城压在城墙上是关门(见 WallGateSystem)：关城方城那几格不画墙身、影子、转角砖，城墙画到关城两侧，关城(画在色块与精细层里)露出来；
// 敌楼离关城至少 TowerSpacing 格。
// 城池全图真筑的城墙(见 CityPlanWorks)：城市平面图本来就画着这一圈城墙(城门楼、墩台)，这里不再画成长城，免得画两遍
public static class MapWallOverlay
{
    private static readonly Color32 StoneLight = new(214, 204, 180, 255), StoneDark = new(172, 160, 134, 255),
        TowerRoof = new(186, 170, 144, 255), TowerBase = new(100, 88, 76, 255), Shadow = new(0, 0, 0, 70),
        Clear = new(0, 0, 0, 0);
    // 敌楼之间至少隔几格
    private const int TowerSpacing = 6;

    private static GameObject _object;
    private static SpriteRenderer _renderer;
    private static Texture2D _texture;
    private static Color32[] _pixels;
    private static readonly List<int> Painted = new();
    private static int _drawnVersion = -1;
    private static bool _drawnGates;

    public static void Update()
    {
        ZoneCalculator zones = World.world?.zone_calculator;
        SpriteRenderer source = zones?.sprRnd;
        if (!PureMapMode.Enabled || source?.sprite == null || MapWallSystem.Walls.Count == 0 && Painted.Count == 0)
        {
            if (_renderer != null) _renderer.enabled = false;
            return;
        }
        if (!Ensure(zones, source)) return;
        _renderer.enabled = source.enabled;
        _renderer.sortingLayerID = source.sortingLayerID;
        // 近景精细路网城外那层在 +4(见 RoadFineOverlay)，长城压在它上面
        _renderer.sortingOrder = source.sortingOrder + 5;
        bool gates = PureMapPatch.CitiesShown;
        if (_drawnVersion == MapWallSystem.Version && _drawnGates == gates) return;
        _drawnVersion = MapWallSystem.Version;
        _drawnGates = gates;
        using (FrameProfiler.Measure("图层城墙·贴图重画")) Redraw(gates);
    }

    private static bool Ensure(ZoneCalculator zones, SpriteRenderer source)
    {
        int width = MapBox.width, height = MapBox.height;
        if (width <= 0 || height <= 0) return false;
        if (_object != null && _texture != null && _texture.width == width && _texture.height == height &&
            _object.transform.parent == zones.transform)
            return true;
        if (_object != null) Object.Destroy(_object);
        _texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "EmpireCraftWalls",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        _pixels = new Color32[width * height];
        Sprite reference = source.sprite;
        var pivot = new Vector2(reference.pivot.x / reference.rect.width, reference.pivot.y / reference.rect.height);
        _object = new GameObject("EmpireCraftWallOverlay");
        _object.transform.SetParent(zones.transform, false);
        _renderer = _object.AddComponent<SpriteRenderer>();
        _renderer.sprite = Sprite.Create(_texture, new Rect(0f, 0f, width, height), pivot, reference.pixelsPerUnit);
        Painted.Clear();
        _drawnVersion = -1;
        return true;
    }

    private static void Redraw(bool gates)
    {
        foreach (int id in Painted) _pixels[id] = Clear;
        Painted.Clear();
        WorldTile[] tiles = World.world.tiles_list;
        var walls = new List<int>(MapWallSystem.Walls.Keys);
        // 城池全图筑的城墙归城市平面图画
        walls.RemoveAll(CityPlanWorks.Planned);
        walls.Sort();
        bool Wall(WorldTile tile) => MapWallSystem.Contains(tile) && !CityPlanWorks.Planned(tile.data.tile_id);
        // 关城方城那几格让给关城
        bool Covered(WorldTile tile) => gates && tile?.data != null && WallGateSystem.Covered(tile.data.tile_id);
        // 影子：墙东南一格
        foreach (int id in walls)
        {
            WorldTile tile = Tile(tiles, id);
            if (tile == null || Covered(tile)) continue;
            WorldTile shade = World.world.GetTile(tile.x + 1, tile.y - 1);
            if (shade?.data != null && !MapWallSystem.Contains(shade) && !Covered(shade)) Paint(shade.data.tile_id, Shadow);
        }
        // 敌楼：按格序挑，离已有的敌楼至少隔 TowerSpacing 格(沿着墙大致等距)；关城当作已有的一座(不画)，敌楼不贴着关城起
        var towers = new List<WorldTile>();
        int skip = 0;
        if (gates)
            foreach ((int x, int y) in WallGateSystem.Centers)
                if (World.world.GetTile(x, y) is WorldTile center)
                {
                    towers.Add(center);
                    skip++;
                }
        foreach (int id in walls)
        {
            WorldTile tile = Tile(tiles, id);
            if (tile == null || Covered(tile)) continue;
            bool near = false;
            foreach (WorldTile other in towers)
                if (Mathf.Abs(other.x - tile.x) <= TowerSpacing && Mathf.Abs(other.y - tile.y) <= TowerSpacing)
                {
                    near = true;
                    break;
                }
            if (!near) towers.Add(tile);
        }
        towers.RemoveRange(0, skip);
        // 墙身：垛口一明一暗
        foreach (int id in walls)
        {
            WorldTile tile = Tile(tiles, id);
            if (tile == null || Covered(tile)) continue;
            Paint(id, StoneAt(tile.x, tile.y));
        }
        // 转角砖：两格墙只斜着相连(中间两格都不是墙)时补上一格，墙身连成一线
        foreach (int id in walls)
        {
            WorldTile tile = Tile(tiles, id);
            if (tile == null) continue;
            for (int dx = -1; dx <= 1; dx += 2)
            {
                WorldTile diagonal = World.world.GetTile(tile.x + dx, tile.y + 1);
                if (diagonal == null || !Wall(diagonal)) continue;
                WorldTile side = World.world.GetTile(tile.x + dx, tile.y), up = World.world.GetTile(tile.x, tile.y + 1);
                if (side == null || up == null || Wall(side) || Wall(up)) continue;
                WorldTile corner = side.Type?.liquid != true ? side : up;
                if (!Covered(corner)) Paint(corner.data.tile_id, StoneDark);
            }
        }
        // 敌楼：3×3 的方台，深色外圈、浅色楼顶
        foreach (WorldTile tower in towers)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    WorldTile part = World.world.GetTile(tower.x + dx, tower.y + dy);
                    if (part?.data == null || part.Type?.liquid == true || Covered(part)) continue;
                    Paint(part.data.tile_id, dx == 0 && dy == 0 ? TowerRoof : TowerBase);
                }
        }
        _texture.SetPixels32(_pixels);
        _texture.Apply(false);
    }

    // 墙身的颜色：垛口一明一暗(城池全图的预览照这个画，见 CityPlanWorks.DrawOverPreview)
    internal static Color32 StoneAt(int x, int y) => (x + y) % 2 == 0 ? StoneLight : StoneDark;

    private static WorldTile Tile(WorldTile[] tiles, int id) => tiles != null && id >= 0 && id < tiles.Length ? tiles[id] : null;

    private static void Paint(int id, Color32 color)
    {
        if (id < 0 || id >= _pixels.Length) return;
        if (_pixels[id].a == 0) Painted.Add(id);
        _pixels[id] = color;
    }
}
