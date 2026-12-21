#if !EC_SERVER
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// AI 执政的箭头(参考稿 ai_map01、ai_map02，用户 2026-12-20 认可)：方略的先打(红)、不犯(白虚线)、提防(黄)，离间(紫虚线)、国书(细点线)，
// 主攻(宽箭头，本国色金边；神力下的画白色)、手令(本国色虚线)、修官道(金线)。屏幕坐标，一帧收齐了再画，没变不重画
public sealed class AiRulerMapArrows : ScreenArrowGraphic
{
    // 一种画法：线宽一半、描边、箭头大小(0 是没有箭头)、虚线一段与间隔(0 是实线)、两头让开多少、弯多少
    public readonly struct Look
    {
        public readonly float Half, Rim, Head, Dash, Space, From, Until, Bend;
        public readonly Color32 Ink, Edge;

        public Look(Color32 ink, Color32 edge, float half, float rim, float head, float dash = 0f, float space = 0f, float from = 22f, float until = 18f, float bend = 0.12f)
        {
            Ink = ink;
            Edge = edge;
            Half = half;
            Rim = rim;
            Head = head;
            Dash = dash;
            Space = space;
            From = from;
            Until = until;
            Bend = bend;
        }
    }

    private const int MaxDashes = 70;
    private readonly List<(Vector2 a, Vector2 b, Look look)> _wanted = new(), _shown = new();

    public void Begin() => _wanted.Clear();

    public void Add(Vector2 a, Vector2 b, Look look) => _wanted.Add((a, b, look));

    // 这一点离弯线多远(悬停用)
    public float Distance(Vector2 a, Vector2 b, Look look, Vector2 point)
    {
        Lay(a, b, look.From, look.Until, look.Head, look.Bend);
        float least = float.MaxValue;
        for (int i = 1; i <= Steps; i++)
        {
            Vector2 piece = Path[i] - Path[i - 1];
            float t = piece.sqrMagnitude <= 0f ? 0f : Mathf.Clamp01(Vector2.Dot(point - Path[i - 1], piece) / piece.sqrMagnitude);
            least = Mathf.Min(least, (Path[i - 1] + piece * t - point).sqrMagnitude);
        }
        return Mathf.Sqrt(least);
    }

    public void Flush()
    {
        bool same = _shown.Count == _wanted.Count;
        for (int i = 0; same && i < _wanted.Count; i++)
            same = (_shown[i].a - _wanted[i].a).sqrMagnitude < 0.2f && (_shown[i].b - _wanted[i].b).sqrMagnitude < 0.2f && _shown[i].look.Ink.Equals(_wanted[i].look.Ink) &&
                   Mathf.Approximately(_shown[i].look.Half, _wanted[i].look.Half);
        if (same) return;
        _shown.Clear();
        _shown.AddRange(_wanted);
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        helper.Clear();
        foreach ((Vector2 a, Vector2 b, Look look) in _shown)
        {
            Lay(a, b, look.From, look.Until, look.Head, look.Bend);
            float total = Length(), line = Mathf.Max(0f, total - look.Head * 1.1f);
            float dash = look.Dash, step = look.Dash + look.Space;
            if (dash > 0f)
            {
                float stretch = Mathf.Max(1f, line / (MaxDashes * step));
                dash *= stretch;
                step *= stretch;
            }
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 0 && look.Rim <= 0f) continue;
                Color32 ink = pass == 0 ? look.Edge : look.Ink;
                float half = pass == 0 ? look.Half + look.Rim : look.Half, grow = pass == 0 ? look.Rim : 0f;
                if (dash <= 0f)
                    for (int i = 1; i <= Steps; i++)
                    {
                        float at0 = (i - 1) * total / Steps, at1 = i * total / Steps;
                        if (at0 >= line) break;
                        Strip(helper, At(at0 - (i == 1 ? grow : 0f)), At(Mathf.Min(line, at1) + 0.5f), half, ink);
                    }
                else
                    for (float at = 0f; at < line; at += step)
                        Strip(helper, At(at - grow), At(Mathf.Min(line, at + dash) + grow), half, ink);
                if (look.Head <= 0f) continue;
                Vector2 tip = Path[Steps], way = (tip - At(total - look.Head)).normalized, normal = new(-way.y, way.x);
                float size = look.Head + (pass == 0 ? look.Rim * 1.6f : 0f);
                Vector2 nose = tip + way * (pass == 0 ? look.Rim * 1.8f : 0f), back = nose - way * (size * 1.35f);
                Triangle(helper, nose, back + normal * size * 0.72f, back - normal * size * 0.72f, ink);
            }
        }
    }
}
#endif
