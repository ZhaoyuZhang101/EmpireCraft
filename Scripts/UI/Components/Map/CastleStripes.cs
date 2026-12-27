using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 城丢了、城堡还在守(见 CastleSystem)：城堡罩着的地画原主颜色的斜纹。单独一层贴在国色之上、城市平面图之下，
// 一座城堡一张小贴图，城堡有变动(Revision)才重画，不动国家色块的上色
public static class CastleStripes
{
    private static readonly List<GameObject> Sheets = new();
    private static readonly List<Object> Made = new();
    private static object _world;
    private static int _revision = -1;
    private static bool _shown;

    public static void Update()
    {
        SpriteRenderer source = World.world?.zone_calculator?.sprRnd;
        bool on = source?.sprite != null && source.enabled && PureMapMode.Enabled && !Layer.CityViewMap.Active;
        if (on && (!ReferenceEquals(_world, World.world) || _revision != CastleSystem.Revision))
        {
            _world = World.world;
            _revision = CastleSystem.Revision;
            Clear();
            foreach (CastleData castle in CastleSystem.Castles())
                if (CastleSystem.HoldsOut(castle)) Draw(castle, source);
            _shown = true;
        }
        if (_shown == on) return;
        _shown = on;
        foreach (GameObject sheet in Sheets)
            if (sheet != null) sheet.SetActive(on);
    }

    private static void Clear()
    {
        foreach (GameObject sheet in Sheets)
            if (sheet != null) Object.Destroy(sheet);
        foreach (Object made in Made)
            if (made != null) Object.Destroy(made);
        Sheets.Clear();
        Made.Clear();
    }

    private static void Draw(CastleData castle, SpriteRenderer source)
    {
        var zones = new List<TileZone>(CastleSystem.Covered(castle));
        if (zones.Count == 0) return;
        int size = Config.CITY_ZONE_SIZE, x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0;
        foreach (TileZone zone in zones)
        {
            x0 = Mathf.Min(x0, zone.x * size);
            y0 = Mathf.Min(y0, zone.y * size);
            x1 = Mathf.Max(x1, (zone.x + 1) * size);
            y1 = Mathf.Max(y1, (zone.y + 1) * size);
        }
        int w = x1 - x0, h = y1 - y0;
        var pixels = new Color32[w * h];
        Color32 ink = PureMapPatch.FlagColor(CastleSystem.OwnerOf(castle));
        ink.a = 178;
        foreach (TileZone zone in zones)
            foreach (WorldTile tile in zone.tiles)
                if (tile?.Type != null && !tile.Type.liquid && ((tile.x - tile.y) % 5 + 5) % 5 < 2) pixels[(tile.y - y0) * w + tile.x - x0] = ink;
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "EmpireCraftCastle", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(pixels);
        texture.Apply(false);
        Sprite reference = source.sprite;
        float ppu = reference.pixelsPerUnit;
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, w, h), Vector2.zero, ppu);
        var sheet = new GameObject("EmpireCraftCastle");
        var renderer = sheet.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingLayerID = source.sortingLayerID;
        renderer.sortingOrder = source.sortingOrder + 1;
        sheet.transform.SetParent(source.transform, false);
        sheet.transform.localPosition = new Vector3((x0 - reference.pivot.x) / ppu, (y0 - reference.pivot.y) / ppu, 0f);
        Sheets.Add(sheet);
        Made.Add(texture);
        Made.Add(sprite);
    }
}
