#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.UI.Shell;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.GamePatches;

// 悬停提示与屏上消息条换成同窗口外壳一样的框(参考稿 Tasks/ui-mockups/full/e10.png)：
// 只换底图与颜色，里头写什么、怎么排照原样，原版与模组自己的提示一并生效
public class TooltipSkinPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    private const string Rule = "ShellRule";
    private static readonly HashSet<int> Done = new();
    private static Sprite _frame, _cell, _strip;

    public void Initialize()
    {
        try
        {
            var harmony = new Harmony(nameof(TooltipSkinPatch));
            harmony.Patch(AccessTools.Method(typeof(Tooltip), nameof(Tooltip.getTooltip)), postfix: new HarmonyMethod(typeof(TooltipSkinPatch), nameof(AfterGetTooltip)));
            harmony.Patch(AccessTools.Method(typeof(Tooltip), nameof(Tooltip.showTooltip)), postfix: new HarmonyMethod(typeof(TooltipSkinPatch), nameof(AfterShowTooltip)));
            harmony.Patch(AccessTools.Method(typeof(HistoryHudItem), "Start"), postfix: new HarmonyMethod(typeof(TooltipSkinPatch), nameof(AfterFeedStart)));
        }
        catch (Exception error)
        {
            LogService.LogWarning("[悬停提示] 换框没挂上：" + error.Message);
        }
    }

    // 每种提示只造一个、一直留着用，换一次就够
    private static void AfterGetTooltip(Tooltip __result)
    {
        if (__result == null || !Done.Add(__result.GetInstanceID())) return;
        try
        {
            Dress(__result);
        }
        catch (Exception error)
        {
            LogService.LogWarning("[悬停提示] 换框出错：" + error.Message);
        }
    }

    // 只有标题、底下没有说明的提示不画分隔线
    private static void AfterShowTooltip(Tooltip __instance, string pType)
    {
        Transform line = __instance?.topGraphics == null ? null : __instance.topGraphics.transform.Find(Rule);
        if (line == null) return;
        bool told = pType != "normal" || !string.IsNullOrEmpty(__instance.description?.text) || !string.IsNullOrEmpty(__instance.description_2?.text);
        if (line.gameObject.activeSelf != told) line.gameObject.SetActive(told);
    }

    private static void Dress(Tooltip tip)
    {
        Image back = tip.background;
        if (back == null) return;
        // 底图同一张的都是框：最外一层是金边，里头的小块是深格
        Sprite panel = back.sprite;
        Color orange = tip.name != null ? tip.name.color : Color.clear;
        foreach (Image image in tip.GetComponentsInChildren<Image>(true))
            if (image != back && panel != null && image.sprite == panel) Put(image, _cell ??= Nest(ShellColors.CellEdge, ShellColors.Cell), Color.white);
        Put(back, _frame ??= Nest(ShellColors.Edge, ShellColors.RingOn, ShellColors.Cell), Color.white);
        // 原版提示里的橙字换成外壳的金
        foreach (Text text in tip.GetComponentsInChildren<Text>(true))
            if (text.color == orange) text.color = ShellColors.Gold;
        if (tip.topGraphics == null) return;
        // 原版名字后头的亮条藏掉(它每次会换图，所以只去颜色)，底下画一道分隔线
        tip.topGraphics.color = Color.clear;
        Transform head = tip.topGraphics.transform;
        if (head.Find(Rule) != null) return;
        var line = new GameObject(Rule, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)line.transform;
        rect.SetParent(head, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = new Vector2(1f, 0f);
        rect.offsetMin = new Vector2(6f, 0f);
        rect.offsetMax = new Vector2(-6f, 1f);
        var image_ = line.GetComponent<Image>();
        image_.color = ShellColors.Rule;
        image_.raycastTarget = false;
    }

    private static void AfterFeedStart(HistoryHudItem __instance)
    {
        if (__instance.background != null) Put(__instance.background, _strip ??= Nest(ShellColors.Edge, ShellColors.Trim, ShellColors.Cell), new Color(1f, 1f, 1f, 0.9f));
    }

    private static void Put(Image image, Sprite sprite, Color color)
    {
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
        image.color = color;
    }

    // 一层套一层的小方图，拉伸时只拉正中那一格；一像素正好一个界面单位
    private static Sprite Nest(params Color32[] layers)
    {
        int size = layers.Length * 2 - 1, edge = layers.Length - 1;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixels32(Enumerable.Range(0, size * size)
            .Select(i => layers[Mathf.Min(Mathf.Min(i % size, size - 1 - i % size), Mathf.Min(i / size, size - 1 - i / size))]).ToArray());
        texture.Apply();
        Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(edge, edge, edge, edge));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
#endif
