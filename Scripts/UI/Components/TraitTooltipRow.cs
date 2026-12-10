using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 人物提示框(empirecraft_actor，原版普通提示框)底下的一行特质格(用户 2026-12-11，同人物概览的特质格)：
// 提示框里悬停不到按钮，只画内凹小格 + 原版特质图标，大小照原版人物提示框的特质行(14 格、宽 104)。
// 这一类提示框只给人物用(原版按类型各开一个实例)，行挂在实例上反复用，格子不够再添、多的藏起
public static class TraitTooltipRow
{
    private const string RowName = "EcTraitRow";
    private const float Cell = 14f, Width = 104f;
    private const int MaxTraits = 21;
    private static readonly Color EdgeColor = new Color32(0x14, 0x16, 0x0F, 0xFF);
    private static readonly Color WellColor = new Color32(0x1B, 0x1E, 0x17, 0xFF);

    public static void Show(Tooltip tooltip, IEnumerable<string> traitIds)
    {
        if (tooltip == null) return;
        var sprites = new List<Sprite>();
        if (traitIds != null)
            foreach (string id in traitIds)
            {
                if (sprites.Count >= MaxTraits) break;
                ActorTrait asset = string.IsNullOrEmpty(id) ? null : AssetManager.traits?.get(id);
                if (asset == null) continue;
                Sprite sprite = asset.getSprite();
                if (sprite != null) sprites.Add(sprite);
            }
        Transform row = Row(tooltip);
        for (int i = 0; i < sprites.Count; i++)
        {
            Transform tile = i < row.childCount ? row.GetChild(i) : Tile(row);
            tile.gameObject.SetActive(true);
            tile.GetChild(0).GetChild(0).GetComponent<Image>().sprite = sprites[i];
        }
        for (int i = sprites.Count; i < row.childCount; i++) row.GetChild(i).gameObject.SetActive(false);
        row.gameObject.SetActive(sprites.Count > 0);
    }

    // 原版人物提示框(tooltip_actor)的特质行：原版每格是一张图，换成"深框 + 深底 + 图标"三层。
    // 原版每次把图标写到格子本身，这里挪到里层的图标上，格子本身改画深框
    public static void InsetVanillaIcons(Tooltip tooltip)
    {
        if (tooltip == null) return;
        foreach (TooltipActorTraitsRow row in tooltip.GetComponentsInChildren<TooltipActorTraitsRow>(false))
        {
            Transform parent = row.items_parent;
            if (parent == null) continue;
            foreach (Transform cell in parent)
            {
                if (!cell.gameObject.activeSelf || !cell.TryGetComponent(out Image frame)) continue;
                Transform well = cell.Find(VanillaWell);
                Image icon;
                if (well == null)
                {
                    Image wellImage = Layer(VanillaWell, cell, WellColor, 1f, true);
                    icon = Layer("Icon", wellImage.transform, Color.white, 0.5f, true);
                    icon.preserveAspect = true;
                }
                else icon = well.GetChild(0).GetComponent<Image>();
                if (frame.sprite != null)
                {
                    icon.sprite = frame.sprite;
                    frame.sprite = null;
                }
                frame.color = EdgeColor;
            }
        }
    }

    private const string VanillaWell = "EcWell";

    private static Transform Row(Tooltip tooltip)
    {
        Transform row = tooltip.transform.Find(RowName);
        if (row != null) return row;
        var go = new GameObject(RowName, typeof(RectTransform), typeof(GridLayoutGroup), typeof(LayoutElement));
        var rect = (RectTransform)go.transform;
        rect.SetParent(tooltip.transform, false);
        rect.sizeDelta = new Vector2(Width, Cell);
        var grid = go.GetComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(Cell, Cell);
        grid.spacing = new Vector2(1f, 1f);
        grid.childAlignment = TextAnchor.UpperCenter;
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = Mathf.FloorToInt((Width + 1f) / (Cell + 1f));
        // 放在文字行(Stats)后面；提示框结构不同就放最后
        Transform stats = tooltip.stats_container != null ? tooltip.stats_container.transform : null;
        if (stats != null && stats.parent == tooltip.transform) rect.SetSiblingIndex(stats.GetSiblingIndex() + 1);
        return rect;
    }

    private static Transform Tile(Transform row)
    {
        Image edge = Layer("Tile", row, EdgeColor, 0f, false);
        Image well = Layer("Well", edge.transform, WellColor, 1f, true);
        Image icon = Layer("Icon", well.transform, Color.white, 0.5f, true);
        icon.preserveAspect = true;
        return edge.transform;
    }

    private static Image Layer(string name, Transform parent, Color color, float inset, bool stretch)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        if (stretch)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }
        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }
}
