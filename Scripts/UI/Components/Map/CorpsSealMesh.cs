using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 一块兵牌除了字以外的各层(旗、铭带、兵力条、印、器物、尘火)合成一张网格，照 Parts 的先后画，都取自同一张大图。
// 以前每层各是一个 Image，一块牌子十来个：每秒换 12 帧，每换一帧各层各自重建，整张画布跟着重新合批，
// 屏上百来块牌子时一帧十几二十毫秒(用户 2026-12-22 大战掉到七八帧)。
// 坐标从牌子左下角算起，单位同牌子的大小
public sealed class CorpsSealMesh : MaskableGraphic
{
    internal sealed class Part
    {
        public Sprite Sprite;
        public Color Color = Color.white;
        public Vector2 Center, Size;
        // 左右翻过来；九宫格(边距照图上的像素，一个像素一个单位)
        public bool Flip, Sliced;
    }

    internal Part[] Parts = new Part[0];
    private Texture _sheet;
    // 图上一个像素是贴图的几分之几
    private float _wide, _high;

    public override Texture mainTexture => _sheet != null ? _sheet : s_WhiteTexture;

    internal static CorpsSealMesh Create(Transform parent, Texture sheet, Part[] parts)
    {
        var go = new GameObject("Seal", typeof(RectTransform), typeof(CanvasRenderer), typeof(CorpsSealMesh));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
        rect.anchoredPosition = rect.sizeDelta = Vector2.zero;
        var mesh = go.GetComponent<CorpsSealMesh>();
        mesh.raycastTarget = false;
        mesh._sheet = sheet;
        mesh.Parts = parts;
        mesh.SetAllDirty();
        return mesh;
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        using var timing = FrameProfiler.Measure("军团牌子·网格");
        helper.Clear();
        _wide = 1f / mainTexture.width;
        _high = 1f / mainTexture.height;
        foreach (Part part in Parts)
        {
            if (part.Sprite == null || part.Size.x <= 0f || part.Size.y <= 0f) continue;
            Rect cut = part.Sprite.rect;
            Vector2 low = part.Center - part.Size * 0.5f, high = part.Center + part.Size * 0.5f;
            if (part.Sliced) Slice(helper, low, high, cut, part.Sprite.border, part.Color);
            else if (part.Flip) Quad(helper, low.x, low.y, high.x, high.y, cut.xMax, cut.yMin, cut.xMin, cut.yMax, part.Color);
            else Quad(helper, low.x, low.y, high.x, high.y, cut.xMin, cut.yMin, cut.xMax, cut.yMax, part.Color);
        }
    }

    // 九宫格：四角原样，边与正中拉长
    private void Slice(VertexHelper helper, Vector2 low, Vector2 high, Rect cut, Vector4 border, Color32 ink)
    {
        for (int row = 0; row < 3; row++)
        for (int column = 0; column < 3; column++)
        {
            float left = column == 0 ? low.x : column == 1 ? low.x + border.x : high.x - border.z;
            float right = column == 0 ? low.x + border.x : column == 1 ? high.x - border.z : high.x;
            float bottom = row == 0 ? low.y : row == 1 ? low.y + border.y : high.y - border.w;
            float top = row == 0 ? low.y + border.y : row == 1 ? high.y - border.w : high.y;
            if (right <= left || top <= bottom) continue;
            Quad(helper, left, bottom, right, top,
                column == 0 ? cut.xMin : column == 1 ? cut.xMin + border.x : cut.xMax - border.z,
                row == 0 ? cut.yMin : row == 1 ? cut.yMin + border.y : cut.yMax - border.w,
                column == 0 ? cut.xMin + border.x : column == 1 ? cut.xMax - border.z : cut.xMax,
                row == 0 ? cut.yMin + border.y : row == 1 ? cut.yMax - border.w : cut.yMax, ink);
        }
    }

    // 图上的位置按像素给，这里折成 0~1
    private void Quad(VertexHelper helper, float left, float bottom, float right, float top, float fromX, float fromY, float toX, float toY, Color32 ink)
    {
        int start = helper.currentVertCount;
        helper.AddVert(new Vector3(left, bottom), ink, new Vector2(fromX * _wide, fromY * _high));
        helper.AddVert(new Vector3(left, top), ink, new Vector2(fromX * _wide, toY * _high));
        helper.AddVert(new Vector3(right, top), ink, new Vector2(toX * _wide, toY * _high));
        helper.AddVert(new Vector3(right, bottom), ink, new Vector2(toX * _wide, fromY * _high));
        helper.AddTriangle(start, start + 1, start + 2);
        helper.AddTriangle(start + 2, start + 3, start);
    }
}
