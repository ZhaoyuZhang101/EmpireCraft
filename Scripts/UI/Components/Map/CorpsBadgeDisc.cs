using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 有标识的兵牌正中的国徽：只取国旗圆徽里圈的徽记(外圈让给兵牌的环)，画成一个圆片。
// 国徽各在各的贴图上，进不了兵牌那张大图，所以单独一层，夹在印面与环之间(见 CorpsMapRenderer.Seal)
public sealed class CorpsBadgeDisc : MaskableGraphic
{
    // 圆徽的里圈占整枚的几成
    private const float Inner = 0.66f;
    private const int Edges = 28;

    internal Sprite Badge;
    internal float Radius;

    public override Texture mainTexture => Badge != null ? Badge.texture : s_WhiteTexture;

    internal static CorpsBadgeDisc Create(Transform parent)
    {
        var go = new GameObject("Badge", typeof(RectTransform), typeof(CanvasRenderer), typeof(CorpsBadgeDisc));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        var disc = go.GetComponent<CorpsBadgeDisc>();
        disc.raycastTarget = false;
        return disc;
    }

    internal void Set(Sprite badge, float radius)
    {
        if (ReferenceEquals(Badge, badge) && Radius == radius) return;
        Badge = badge;
        Radius = radius;
        SetAllDirty();
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        helper.Clear();
        if (Badge == null) return;
        Rect cut = Badge.rect;
        Vector2 whole = new(mainTexture.width, mainTexture.height), middle = cut.center, half = cut.size * (0.5f * Inner);
        for (int i = 0; i < Edges; i++)
        {
            float turn = i * 2f * Mathf.PI / Edges;
            Vector2 way = new(Mathf.Cos(turn), Mathf.Sin(turn)), from = middle + Vector2.Scale(way, half);
            helper.AddVert(way * Radius, Color.white, new Vector2(from.x / whole.x, from.y / whole.y));
            if (i >= 2) helper.AddTriangle(0, i - 1, i);
        }
    }
}
