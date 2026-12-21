using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 地图上按屏幕坐标画弯箭头的公用部分(诏令金箭头 EdictArrows、AI 执政的方略与军令箭头 AiRulerMapArrows)：
// 两头让开、略弯的二次曲线，沿线取点，画一段、一个三角，顶点都是屏幕坐标
public abstract class ScreenArrowGraphic : MaskableGraphic
{
    protected const int Steps = 24;
    protected readonly Vector2[] Path = new Vector2[Steps + 1];
    // 从箭尾到各点沿线多远(见 At)
    private readonly float[] _walked = new float[Steps + 1];
    // 屏幕坐标换成这层的坐标：一张网格几千个顶点，逐个问 Transform 要两三毫秒，重建时取一次矩阵
    private Matrix4x4 _toLocal = Matrix4x4.identity;

    protected override void UpdateGeometry()
    {
        _toLocal = transform.worldToLocalMatrix;
        base.UpdateGeometry();
    }

    // 屏幕上的弯线：起头让开 from、末尾让开 until，弯向左手边 bend 倍长(至多 most 像素)
    protected void Lay(Vector2 a, Vector2 b, float from, float until, float head, float bend = 0.12f, float most = 60f)
    {
        Vector2 along = b - a;
        float length = Mathf.Max(1f, along.magnitude);
        Vector2 way = along / length, normal = new(-way.y, way.x);
        float gap = Mathf.Min(1f, length / (from + until + head * 3f));
        Vector2 start = a + way * (from * gap), end = b - way * (until * gap);
        Vector2 middle = (start + end) * 0.5f + normal * Mathf.Min(most, length * bend);
        for (int i = 0; i <= Steps; i++)
        {
            float t = i / (float)Steps;
            Path[i] = (1f - t) * (1f - t) * start + 2f * (1f - t) * t * middle + t * t * end;
            _walked[i] = i == 0 ? 0f : _walked[i - 1] + (Path[i] - Path[i - 1]).magnitude;
        }
    }

    protected float Length() => _walked[Steps];

    // 沿弯线走多远处的点
    protected Vector2 At(float distance)
    {
        if (distance <= 0f) return Path[0];
        if (distance >= _walked[Steps]) return Path[Steps];
        int low = 0, high = Steps;
        while (high - low > 1)
        {
            int middle = (low + high) >> 1;
            if (_walked[middle] < distance) low = middle; else high = middle;
        }
        float piece = _walked[high] - _walked[low];
        return Vector2.Lerp(Path[low], Path[high], piece <= 0f ? 1f : (distance - _walked[low]) / piece);
    }

    protected void Strip(VertexHelper helper, Vector2 a, Vector2 b, float half, Color32 ink)
    {
        Vector2 way = (b - a).normalized, normal = new Vector2(-way.y, way.x) * half;
        int start = helper.currentVertCount;
        Put(helper, a + normal, ink);
        Put(helper, b + normal, ink);
        Put(helper, b - normal, ink);
        Put(helper, a - normal, ink);
        helper.AddTriangle(start, start + 1, start + 2);
        helper.AddTriangle(start, start + 2, start + 3);
    }

    protected void Triangle(VertexHelper helper, Vector2 a, Vector2 b, Vector2 c, Color32 ink)
    {
        int start = helper.currentVertCount;
        Put(helper, a, ink);
        Put(helper, b, ink);
        Put(helper, c, ink);
        helper.AddTriangle(start, start + 1, start + 2);
    }

    protected void Put(VertexHelper helper, Vector2 screen, Color32 ink)
    {
        UIVertex vertex = UIVertex.simpleVert;
        vertex.position = _toLocal.MultiplyPoint3x4(screen);
        vertex.color = ink;
        helper.AddVert(vertex);
    }
}
