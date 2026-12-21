#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 挂在国名旁边的小记号(参考稿 ai_clean01、ai_clean02，用户 2026-12-21 "减少文字尽量用图例")：
//   · AI 势力图层：方略定了要打几城的，名字后面几格进度，得一城填一格；
//   · 别的图层：AI 执政之国先打的名字前一枚刀剑小方框，提防的一枚盾牌。细说在悬停里(见 AiRulerMap)
public sealed class AiRealmMark : MaskableGraphic
{
    private const float LeastBox = 20f, MostBox = 34f, LeastPip = 7f, MostPip = 12f, PlateSize = 26f;
    private const int MostPips = 8;
    private static readonly Color32 Dark = new(28, 30, 23, 245), Ink = new(20, 14, 10, 255), Full = new(236, 190, 84, 255), Empty = new(110, 34, 25, 255);

    private static readonly List<AiRealmMark> Shown = new();
    private static readonly Dictionary<NameplateText, AiRealmMark> Plates = new();

    private Image _icon;
    private Kingdom _realm;
    private NameplateText _plate;
    private string _name = "";
    private Color32 _tint;
    private int _full, _pips;
    private float _size;

    private static AiRealmMark Make(Transform parent)
    {
        var made = new GameObject("AiRealmMark", typeof(RectTransform), typeof(CanvasRenderer), typeof(LayoutElement), typeof(AiRealmMark));
        made.transform.SetParent(parent, false);
        made.GetComponent<LayoutElement>().ignoreLayout = true;
        AiRealmMark mark = made.GetComponent<AiRealmMark>();
        mark.raycastTarget = false;
        RectTransform rect = mark.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        mark._icon = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
        mark._icon.transform.SetParent(rect, false);
        mark._icon.raycastTarget = false;
        mark._icon.preserveAspect = true;
        mark._icon.rectTransform.anchorMin = new Vector2(0.14f, 0.14f);
        mark._icon.rectTransform.anchorMax = new Vector2(0.86f, 0.86f);
        mark._icon.rectTransform.offsetMin = mark._icon.rectTransform.offsetMax = Vector2.zero;
        return mark;
    }

    private static bool Wanted(Kingdom realm, out string icon, out Color32 tint, out int full, out int pips)
    {
        icon = "";
        tint = default;
        full = pips = 0;
        if (realm?.data == null) return false;
        if (!AiRealmMap.Active) return AiRulerMap.MarkOf(realm, out icon, out tint);
        (int done, int want) = AiRealmMap.TakingOf(realm);
        if (want <= 0) return false;
        pips = Mathf.Min(want, MostPips);
        full = Mathf.Clamp(Mathf.FloorToInt(done * pips / (float)want + 0.001f), 0, pips);
        return true;
    }

    private void Dress(Kingdom realm, string icon, Color32 tint, int full, int pips, float size, float alpha)
    {
        _realm = realm;
        Vector2 wide = pips > 0 ? new Vector2(pips * size * 1.25f - size * 0.25f, size) : new Vector2(size, size);
        if (rectTransform.sizeDelta != wide) rectTransform.sizeDelta = wide;
        if (_name != icon || !_tint.Equals(tint) || _full != full || _pips != pips || !Mathf.Approximately(_size, size))
        {
            (_name, _tint, _full, _pips, _size) = (icon, tint, full, pips, size);
            if (icon.Length > 0) _icon.sprite = ShellArt.Icon(icon);
            SetVerticesDirty();
        }
        if (_icon.enabled != icon.Length > 0) _icon.enabled = icon.Length > 0;
        canvasRenderer.SetAlpha(alpha);
        _icon.canvasRenderer.SetAlpha(alpha);
        if (!gameObject.activeSelf) gameObject.SetActive(true);
    }

    // 地图国名：text 是那一行字，width、height 是字宽、字高(text 自己的单位)，pixel 是一个单位落到屏幕上的像素。
    // 图标摆在名字前，进度格摆在名字后，都不跟着字歪
    public static void OnLabel(ref AiRealmMark mark, RectTransform text, Kingdom realm, float width, float height, float pixel, float alpha)
    {
        if (alpha <= 0.02f || pixel <= 0f || !Wanted(realm, out string icon, out Color32 tint, out int full, out int pips))
        {
            if (mark != null && mark.gameObject.activeSelf) mark.gameObject.SetActive(false);
            return;
        }
        if (mark == null) mark = Make(text);
        float tall = height * pixel, size = (pips > 0 ? Mathf.Clamp(tall * 0.3f, LeastPip, MostPip) : Mathf.Clamp(tall * 0.75f, LeastBox, MostBox)) / pixel;
        RectTransform rect = mark.rectTransform;
        mark.Dress(realm, icon, tint, full, pips, size, alpha);
        rect.anchoredPosition = new Vector2((pips > 0 ? 1f : -1f) * (width * 0.5f + rect.sizeDelta.x * 0.5f + size * (pips > 0 ? 0.6f : 0.15f)), 0f);
        rect.localRotation = Quaternion.Inverse(text.localRotation);
        rect.SetAsLastSibling();
    }

    // 铭牌(没开简易铭牌时)：对象池里循环用，每次备好牌子时按这块现在是谁家的挂上或摘掉
    public static void OnPlate(NameplateText plate, Kingdom realm)
    {
        bool wanted = Wanted(realm, out string icon, out Color32 tint, out int full, out int pips) && pips == 0;
        if (!wanted && Plates.Count == 0) return;
        if (!Plates.TryGetValue(plate, out AiRealmMark mark) || mark == null)
        {
            if (!wanted) return;
            foreach (NameplateText gone in Plates.Keys.Where(key => key == null).ToList()) Plates.Remove(gone);
            Plates[plate] = mark = Make(plate.transform);
            mark._plate = plate;
        }
        if (wanted) mark.Dress(realm, icon, tint, full, pips, PlateSize, 1f);
        else if (mark.gameObject.activeSelf) mark.gameObject.SetActive(false);
    }

    private void LateUpdate()
    {
        if (_plate == null || _plate._background_image == null) return;
        RectTransform back = _plate._background_image.rectTransform;
        transform.position = back.TransformPoint(new Vector3(back.rect.xMin - PlateSize * 0.6f, back.rect.center.y, 0f));
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        Shown.Add(this);
    }

    protected override void OnDisable()
    {
        Shown.Remove(this);
        base.OnDisable();
    }

    // 鼠标指着哪一国的图标(进度格不算，那一国的悬停提示里有)
    public static Kingdom Under(Vector3 mouse)
    {
        foreach (AiRealmMark mark in Shown)
        {
            if (mark._pips > 0) continue;
            Canvas on = mark.canvas;
            Camera eye = on == null || on.renderMode == RenderMode.ScreenSpaceOverlay ? null : on.worldCamera;
            if (RectTransformUtility.RectangleContainsScreenPoint(mark.rectTransform, mouse, eye)) return mark._realm;
        }
        return null;
    }

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        helper.Clear();
        Rect area = rectTransform.rect;
        if (_pips <= 0)
        {
            float line = area.width * 0.08f;
            Quad(helper, Grow(area, line * 0.8f), Ink);
            Quad(helper, area, _tint);
            Quad(helper, Grow(area, -line), Dark);
            return;
        }
        for (int i = 0; i < _pips; i++)
        {
            var cell = new Rect(area.xMin + i * _size * 1.25f, area.yMin, _size, _size);
            Quad(helper, Grow(cell, _size * 0.14f), Ink);
            Quad(helper, cell, i < _full ? Full : Empty);
        }
    }

    private static Rect Grow(Rect area, float by) => new(area.x - by, area.y - by, area.width + by * 2f, area.height + by * 2f);

    private static void Quad(VertexHelper helper, Rect area, Color32 ink)
    {
        int start = helper.currentVertCount;
        UIVertex vertex = UIVertex.simpleVert;
        vertex.color = ink;
        vertex.position = new Vector3(area.xMin, area.yMin);
        helper.AddVert(vertex);
        vertex.position = new Vector3(area.xMin, area.yMax);
        helper.AddVert(vertex);
        vertex.position = new Vector3(area.xMax, area.yMax);
        helper.AddVert(vertex);
        vertex.position = new Vector3(area.xMax, area.yMin);
        helper.AddVert(vertex);
        helper.AddTriangle(start, start + 1, start + 2);
        helper.AddTriangle(start, start + 2, start + 3);
    }
}
#endif
