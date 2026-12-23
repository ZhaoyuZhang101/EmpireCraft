#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Terminal;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 开盘模式(见 TerminalHost.Open)：国名、铭牌的下方写领着这一国的玩家名称(用户 2026-12-24 "显示在下方的""和宗主的标号错开")。
// 宗主标号、AI 徽记都在国名上方；国名下面另有小字行时写在小字行底下
public sealed class OpenPlayerTag : MonoBehaviour
{
    // 名称的字高是国名的几成，落到屏幕上不小于、不大于几像素；字按 FontSize 画好再缩放
    private const float Share = 0.5f, LeastPixels = 14f, MostPixels = 34f, PlatePixels = 20f;
    private const int FontSize = 32;
    private static readonly Color32 Ink = ShellColors.Hex(0x8FE3D2);
    private static readonly Dictionary<NameplateText, OpenPlayerTag> Plates = new();

    private Text _text;
    private NameplateText _plate;

    private static OpenPlayerTag Make(Transform parent)
    {
        var made = new GameObject("OpenPlayerTag", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text), typeof(Outline), typeof(LayoutElement));
        made.transform.SetParent(parent, false);
        made.GetComponent<LayoutElement>().ignoreLayout = true;
        var tag = made.AddComponent<OpenPlayerTag>();
        Text text = tag._text = made.GetComponent<Text>();
        text.raycastTarget = false;
        // 名称是人自己填的，里面的尖括号当字看
        text.supportRichText = false;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.fontSize = FontSize;
        text.color = Ink;
        Outline outline = made.GetComponent<Outline>();
        outline.effectColor = new Color(0.06f, 0.05f, 0.04f, 0.95f);
        outline.effectDistance = new Vector2(2.2f, -2.2f);
        RectTransform rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(10f, FontSize * 1.2f);
        return tag;
    }

    private void Dress(string name, Font fallback, float alpha)
    {
        Font font = MapOverlayCanvas.NameplateFont();
        if (font == null) font = fallback;
        if (_text.font != font) _text.font = font;
        if (_text.text != name) _text.text = name;
        _text.canvasRenderer.SetAlpha(alpha);
        if (!gameObject.activeSelf) gameObject.SetActive(true);
    }

    // 地图国名：half 是整块字(连小字行)高的一半、rise 是弯字中间拱起多少(负的是垂下去)，都是 text 自己的单位；pixel 是一个单位落到屏幕上的像素
    public static void OnLabel(ref OpenPlayerTag tag, RectTransform text, Kingdom realm, float half, float rise, float pixel, float alpha)
    {
        string name = alpha <= 0.02f || pixel <= 0f ? null : TerminalHost.OpenPlayer(realm);
        if (name == null)
        {
            if (tag != null && tag.gameObject.activeSelf) tag.gameObject.SetActive(false);
            return;
        }
        if (tag == null) tag = Make(text);
        float size = Mathf.Clamp(half * 2f * pixel * Share, LeastPixels, MostPixels) / pixel;
        RectTransform rect = tag._text.rectTransform;
        rect.localScale = Vector3.one * (size / FontSize);
        rect.localRotation = Quaternion.Inverse(text.localRotation);
        rect.anchoredPosition = new Vector2(0f, -OpenModeRules.TagDrop(half, -rise, size));
        rect.SetAsLastSibling();
        tag.Dress(name, text.GetComponent<Text>().font, alpha);
    }

    // 铭牌(对象池里循环用)：每次备好牌子时按这块现在是谁家的写上或摘掉
    public static void OnPlate(NameplateText plate, Kingdom realm)
    {
        string name = TerminalHost.OpenPlayer(realm);
        if (name == null && Plates.Count == 0) return;
        if (!Plates.TryGetValue(plate, out OpenPlayerTag tag) || tag == null)
        {
            if (name == null) return;
            foreach (NameplateText gone in Plates.Keys.Where(key => key == null).ToList()) Plates.Remove(gone);
            Plates[plate] = tag = Make(plate.transform);
            tag._plate = plate;
            tag._text.rectTransform.localScale = Vector3.one * (PlatePixels / FontSize);
        }
        if (name != null) tag.Dress(name, plate._text_name.font, 1f);
        else if (tag.gameObject.activeSelf) tag.gameObject.SetActive(false);
    }

    private void LateUpdate()
    {
        if (_plate == null || _plate._background_image == null) return;
        RectTransform back = _plate._background_image.rectTransform;
        transform.position = back.TransformPoint(new Vector3(back.rect.center.x, back.rect.yMin - PlatePixels * 0.6f, 0f));
        transform.SetAsLastSibling();
    }
}
#endif
