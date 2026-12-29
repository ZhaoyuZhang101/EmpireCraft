using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 地图上的虚线路径：一段段短划合成一张网(牙帐转场、长船航路这类)。每帧 Begin，一条路 Add 几次再 End，最后 Commit
public sealed class MapTrails : MaskableGraphic
{
    private const float Dash = 9f, Gap = 6f, Thick = 1.6f;
    private readonly List<Vector2> _points = new(), _drawn = new();
    private readonly List<int> _ends = new(), _drawnEnds = new();
    private float _scale = 1f;

    public bool Open => _points.Count > (_ends.Count == 0 ? 0 : _ends[_ends.Count - 1]);

    public void Begin()
    {
        _points.Clear();
        _ends.Clear();
    }

    public void Add(Vector2 at, bool joined) => _points.Add(at);
    public void End() => _ends.Add(_points.Count);

    // 位置没变就不重排
    public void Commit(float scale)
    {
        bool same = _scale == scale && _points.Count == _drawn.Count && _ends.Count == _drawnEnds.Count;
        for (int i = 0; same && i < _points.Count; i++) same = (_points[i] - _drawn[i]).sqrMagnitude < 0.01f;
        for (int i = 0; same && i < _ends.Count; i++) same = _ends[i] == _drawnEnds[i];
        if (same) return;
        _scale = scale;
        _drawn.Clear();
        _drawn.AddRange(_points);
        _drawnEnds.Clear();
        _drawnEnds.AddRange(_ends);
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        int from = 0;
        foreach (int end in _drawnEnds)
        {
            // 虚线连着走，不在每个折点重起
            float run = 0f;
            for (int i = from; i + 1 < end; i++)
            {
                Vector2 a = _drawn[i], b = _drawn[i + 1];
                float length = (b - a).magnitude;
                if (length < 0.01f) continue;
                Vector2 way = (b - a) / length;
                for (float at = 0f; at < length;)
                {
                    float phase = Mathf.Repeat(run + at, (Dash + Gap) / _scale), dash = Dash / _scale;
                    float step = Mathf.Min(length - at, (phase < dash ? dash : (Dash + Gap) / _scale) - phase) + 0.001f;
                    if (phase < dash && mesh.currentVertCount < 60000)
                    {
                        Quad(mesh, a + way * at, a + way * (at + step), way, Thick / _scale * 1.9f, new Color32(28, 40, 58, 150));
                        Quad(mesh, a + way * at, a + way * (at + step), way, Thick / _scale, new Color32(244, 232, 200, 235));
                    }
                    at += step;
                }
                run += length;
            }
            from = end;
        }
    }

    private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 way, float half, Color32 color)
    {
        Vector2 side = new Vector2(-way.y, way.x) * half;
        int first = mesh.currentVertCount;
        foreach (Vector2 at in new[] { a - side, a + side, b + side, b - side }) mesh.AddVert(at, color, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first + 2, first + 3, first);
    }
}
