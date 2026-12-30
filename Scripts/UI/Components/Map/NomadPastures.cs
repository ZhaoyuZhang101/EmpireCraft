using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using UnityEngine.Rendering;

namespace EmpireCraft.Scripts.UI.Components;

// 走近才显出来的草场肥瘦(见 NomadCampSystem，照 2026-12-30 认可的参考图)：啃秃的发黄、丰茂的发绿，只铺在立了牙帐的国家自己的地上。
// 一块地一个方格合成一张网，贴在国色之上、城市平面图之下；相邻的地四角取平均，草色在最外一圈地里渐隐
public static class NomadPastures
{
    private const float From = 1.6f, Refresh = 2f, Strength = 0.62f;
    private const int Samples = 9, AtlasSide = 16 * Samples;
    private static Texture2D _edges;
    private static readonly Color Bare = new Color32(142, 112, 68, 255), Middle = new Color32(116, 116, 66, 255), Lush = new Color32(62, 112, 58, 255);
    private static GameObject _sheet;
    private static Mesh _mesh;
    private static Material _material;
    private static object _world;
    private static int _revision = -1;
    private static float _drawnAt = float.NegativeInfinity;

    public static void Update()
    {
        SpriteRenderer source = World.world?.zone_calculator?.sprRnd;
        float alpha = source?.sprite == null || !source.enabled || !PureMapMode.Enabled || SmoothBorders.FlagLabelsHidden || NomadCampSystem.Book.camps.Count == 0
            ? 0f : MapZoomTier.Past(From);
        if (alpha <= 0.01f)
        {
            if (_sheet != null && _sheet.activeSelf) _sheet.SetActive(false);
            return;
        }
        bool fresh = _sheet == null || !ReferenceEquals(_world, World.world);
        if (fresh || _revision != NomadCampSystem.Revision && Time.unscaledTime - _drawnAt >= Refresh)
        {
            _world = World.world;
            _revision = NomadCampSystem.Revision;
            _drawnAt = Time.unscaledTime;
            if (_sheet == null) Make(source);
            Fill(source);
        }
        if (!_sheet.activeSelf) _sheet.SetActive(true);
        _material.color = new Color(1f, 1f, 1f, alpha * Strength);
    }

    private static void Make(SpriteRenderer source)
    {
        _sheet = new GameObject("EmpireCraftPastures", typeof(MeshFilter), typeof(MeshRenderer));
        _sheet.transform.SetParent(source.transform, false);
        _mesh = new Mesh { name = "EmpireCraftPastures", indexFormat = IndexFormat.UInt32 };
        _sheet.GetComponent<MeshFilter>().sharedMesh = _mesh;
        if (_edges == null) _edges = MakeEdges();
        _material = new Material(source.sharedMaterial) { mainTexture = _edges };
        MeshRenderer renderer = _sheet.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = _material;
        renderer.sortingLayerID = source.sortingLayerID;
        renderer.sortingOrder = source.sortingOrder + 1;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    // 八邻域的 256 种边缘共用一张小图，不必沿边加密网格。低四位是左、右、下、上，高四位是四个斜角。
    private static Texture2D MakeEdges()
    {
        var pixels = new Color32[AtlasSide * AtlasSide];
        for (int mask = 0; mask < 256; mask++)
        for (int y = 0; y < Samples; y++)
        for (int x = 0; x < Samples; x++)
        {
            float alpha = Coverage(mask, x / (Samples - 1f), y / (Samples - 1f));
            int column = mask % 16 * Samples + x, row = mask / 16 * Samples + y;
            pixels[row * AtlasSide + column] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * alpha));
        }
        var texture = new Texture2D(AtlasSide, AtlasSide, TextureFormat.RGBA32, false)
            { name = "EmpireCraftPastureEdges", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    // 双二次贝塞尔曲面：中心有草，边要两块都有草，角要四块都有草。相邻两块共用同一条边，外沿透明。
    private static float Coverage(int mask, float x, float y)
    {
        float Has(int bits) => (mask & bits) == bits ? 1f : 0f;
        float Row(float left, float center, float right) =>
            (1f - x) * (1f - x) * left + 2f * x * (1f - x) * center + x * x * right;
        float bottom = Row(Has(1 | 4 | 16), Has(4), Has(2 | 4 | 32));
        float middle = Row(Has(1), 1f, Has(2));
        float top = Row(Has(1 | 8 | 64), Has(8), Has(2 | 8 | 128));
        float value = (1f - y) * (1f - y) * bottom + 2f * y * (1f - y) * middle + y * y * top;
        return value * value * (3f - 2f * value);
    }

    private static void Fill(SpriteRenderer source)
    {
        var grass = new Dictionary<(int x, int y), float>();
        foreach (long id in NomadCampSystem.Book.camps.Keys)
            foreach (City city in World.world.kingdoms.get(id)?.cities ?? new List<City>())
                if (city?.zones != null)
                    foreach (TileZone zone in city.zones)
                        // 水多的块不铺，免得河湖染成草色
                        if (zone != null && zone.tiles_with_liquid < 16) grass[(zone.x, zone.y)] = NomadCampSystem.Grazing(zone);
        var points = new List<Vector3>(grass.Count * 4);
        var colors = new List<Color>(grass.Count * 4);
        var uvs = new List<Vector2>(grass.Count * 4);
        var faces = new List<int>(grass.Count * 6);
        Sprite reference = source.sprite;
        float ppu = reference.pixelsPerUnit, size = Config.CITY_ZONE_SIZE;
        Vector2 pivot = reference.pivot;
        // 这个角四块地里有几块算几块
        Color Corner(int x, int y)
        {
            float sum = 0f;
            int count = 0;
            for (int i = 0; i < 4; i++)
                if (grass.TryGetValue((x - i % 2, y - i / 2), out float value))
                {
                    sum += value;
                    count++;
                }
            float mean = count == 0 ? 0f : sum / count;
            return mean < 0.5f ? Color.Lerp(Bare, Middle, mean * 2f) : Color.Lerp(Middle, Lush, mean * 2f - 1f);
        }
        foreach ((int x, int y) in grass.Keys)
        {
            int mask = 0;
            if (grass.ContainsKey((x - 1, y))) mask |= 1;
            if (grass.ContainsKey((x + 1, y))) mask |= 2;
            if (grass.ContainsKey((x, y - 1))) mask |= 4;
            if (grass.ContainsKey((x, y + 1))) mask |= 8;
            if (grass.ContainsKey((x - 1, y - 1))) mask |= 16;
            if (grass.ContainsKey((x + 1, y - 1))) mask |= 32;
            if (grass.ContainsKey((x - 1, y + 1))) mask |= 64;
            if (grass.ContainsKey((x + 1, y + 1))) mask |= 128;
            // 从首个采样点中心到末个采样点中心，双线性过滤不会混进旁边那格的图案
            float u = mask % 16 * Samples + 0.5f, v = mask / 16 * Samples + 0.5f;
            int first = points.Count;
            for (int i = 0; i < 4; i++)
            {
                int cx = x + (i is 1 or 2 ? 1 : 0), cy = y + (i >= 2 ? 1 : 0);
                points.Add(new Vector3((cx * size - pivot.x) / ppu, (cy * size - pivot.y) / ppu, 0f));
                colors.Add(Corner(cx, cy));
                uvs.Add(new Vector2(u + (cx - x) * (Samples - 1), v + (cy - y) * (Samples - 1)) / AtlasSide);
            }
            faces.AddRange(new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
        }
        _mesh.Clear();
        _mesh.SetVertices(points);
        _mesh.SetColors(colors);
        _mesh.SetUVs(0, uvs);
        _mesh.SetTriangles(faces, 0);
        _mesh.RecalculateBounds();
    }
}
