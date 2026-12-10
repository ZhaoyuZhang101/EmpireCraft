using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 原版人物窗口的特质也套内凹小格(用户 2026-12-11，同人物概览的特质格，见 WideKit.AddTraitTile)：
// 原版特质栏从对象池取按钮、可拖动排序，不能另包一层格子，就在每个按钮最底下垫一层内凹底(深框 + 深底)，
// 按钮本身、悬停说明、拖动都不动。挂在特质栏的格子上，新建的按钮(对象池扩容)进来时补垫
public class TraitButtonInset : MonoBehaviour
{
    private const string LayerName = "EcTraitInset";
    private static readonly Color EdgeColor = new Color32(0x14, 0x16, 0x0F, 0xFF);
    private static readonly Color WellColor = new Color32(0x1B, 0x1E, 0x17, 0xFF);

    public static void Attach(Transform grid)
    {
        if (grid == null) return;
        if (!grid.TryGetComponent(out TraitButtonInset inset)) inset = grid.gameObject.AddComponent<TraitButtonInset>();
        inset.DecorateChildren();
    }

    private void OnEnable() => DecorateChildren();

    private void OnTransformChildrenChanged() => DecorateChildren();

    private void DecorateChildren()
    {
        foreach (Transform child in transform) Decorate(child);
    }

    private static void Decorate(Transform button)
    {
        if (button == null || button.GetComponent<ActorTraitButton>() == null || button.Find(LayerName) != null) return;
        RectTransform edge = Layer(LayerName, button, EdgeColor, 0f);
        edge.SetSiblingIndex(0);
        edge.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Layer("Well", edge, WellColor, 1f);
    }

    private static RectTransform Layer(string name, Transform parent, Color color, float inset)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return rect;
    }
}
