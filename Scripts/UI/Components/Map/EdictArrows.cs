using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Components;

// 权臣号召诸镇的金箭头(见 EmperorMarkerRenderer.Hegemon)：从他的都城到应召各镇的都城，一道略弯的虚线、一个箭头、一卷诏书。
// 几道箭头合成一张网格，单开一块子画布：镜头动、应召的变了才重画，不牵动兵牌和皇帝标记那一层
public sealed class EdictArrows : ScreenArrowGraphic
{
    private const float Dash = 11f, Space = 7f, Half = 1.8f, Rim = 1.7f, Head = 11f, From = 34f, Until = 20f, Scroll = 27f;
    private const int MaxDashes = 60;
    private static readonly Color32 Gold = new(255, 214, 96, 255), Dark = new(30, 18, 10, 235);

    private static EdictArrows _current;
    private static readonly List<(Vector2 from, Vector2 to)> Wanted = new();
    private static Sprite _edict;

    private readonly List<(Vector2 from, Vector2 to)> _shown = new();
    private readonly List<Image> _scrolls = new();

    public static void Clear() => Wanted.Clear();

    public static void Collect(Camera camera, Kingdom holder, IEnumerable<Kingdom> called)
    {
        Vector2 from = default;
        bool ready = false;
        foreach (Kingdom lord in called)
        {
            WorldTile tile = lord.capital?.getTile();
            if (tile == null || lord.capital == holder.capital) continue;
            if (!ready)
            {
                from = camera.WorldToScreenPoint(holder.capital.getTile().posV);
                ready = true;
            }
            Vector2 to = camera.WorldToScreenPoint(tile.posV);
            // 两头都在屏幕外的不画
            if (!Near(from) && !Near(to)) continue;
            Wanted.Add((from, to));
        }
    }

    private static bool Near(Vector2 point) => point.x >= -60f && point.x <= Screen.width + 60f && point.y >= -60f && point.y <= Screen.height + 60f;

    // 一帧收齐了再画。root 是皇帝标记那一层
    public static void Flush(RectTransform root)
    {
        if (Wanted.Count == 0 && (_current == null || _current._shown.Count == 0)) return;
        if (root == null) return;
        if (_current == null)
        {
            var go = new GameObject("EmpireCraftEdicts", typeof(RectTransform), typeof(Canvas), typeof(EdictArrows));
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(root.parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            // 垫在国名、兵牌底下：比它们那两块画布低一层
            var own = go.GetComponent<Canvas>();
            own.overrideSorting = true;
            own.sortingOrder = root.parent.GetComponentInParent<Canvas>().sortingOrder - 1;
            _current = go.GetComponent<EdictArrows>();
            _current.raycastTarget = false;
        }
        if (_current.transform.parent != root.parent)
        {
            Object.Destroy(_current.gameObject);
            _current = null;
            return;
        }
        _current.Show();
    }

    private void Show()
    {
        bool same = _shown.Count == Wanted.Count;
        for (int i = 0; same && i < Wanted.Count; i++)
            same = (_shown[i].from - Wanted[i].from).sqrMagnitude < 0.2f && (_shown[i].to - Wanted[i].to).sqrMagnitude < 0.2f;
        if (same) return;
        _shown.Clear();
        _shown.AddRange(Wanted);
        SetVerticesDirty();
        float scale = canvas == null ? 1f : Mathf.Max(0.01f, canvas.rootCanvas.scaleFactor);
        for (int i = 0; i < _shown.Count; i++)
        {
            Image scroll = ScrollAt(i);
            if (!scroll.gameObject.activeSelf) scroll.gameObject.SetActive(true);
            Lay(_shown[i]);
            Vector2 way = (Path[Steps] - Path[Steps - 2]).normalized;
            scroll.rectTransform.sizeDelta = new Vector2(Scroll, Scroll) / scale;
            // 诏书挂在箭头一侧，不压住都城
            Vector2 side = new Vector2(-way.y, way.x) * (way.y > 0f ? -1f : 1f);
            scroll.rectTransform.position = Path[Steps] + side * (Scroll * 0.75f) - way * 6f;
        }
        for (int i = _shown.Count; i < _scrolls.Count; i++)
            if (_scrolls[i].gameObject.activeSelf) _scrolls[i].gameObject.SetActive(false);
    }

    private Image ScrollAt(int index)
    {
        while (_scrolls.Count <= index)
        {
            var go = new GameObject("Edict", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(transform, false);
            Image image = go.GetComponent<Image>();
            if (_edict == null)
            {
                _edict = SpriteTextureLoader.getSprite("ui/icons/emperor/marker_edict");
                if (_edict != null) _edict.texture.filterMode = FilterMode.Point;
            }
            image.sprite = _edict;
            image.raycastTarget = false;
            image.preserveAspect = true;
            _scrolls.Add(image);
        }
        return _scrolls[index];
    }

    // 屏幕上的弯线：两头让开印和都城
    private void Lay((Vector2 from, Vector2 to) arrow) => Lay(arrow.from, arrow.to, From, Until, Head);

    protected override void OnPopulateMesh(VertexHelper helper)
    {
        helper.Clear();
        foreach (var arrow in _shown)
        {
            Lay(arrow);
            float total = Length();
            float line = Mathf.Max(0f, total - Head), stretch = Mathf.Max(1f, line / (MaxDashes * (Dash + Space)));
            float dash = Dash * stretch, step = (Dash + Space) * stretch;
            for (int pass = 0; pass < 2; pass++)
            {
                float half = pass == 0 ? Half + Rim : Half, grow = pass == 0 ? Rim : 0f;
                for (float at = 0f; at < line; at += step)
                    Strip(helper, At(at - grow), At(Mathf.Min(line, at + dash) + grow), half, pass == 0 ? Dark : Gold);
                Vector2 tip = Path[Steps], way = (tip - At(total - Head)).normalized, normal = new(-way.y, way.x);
                float size = Head + (pass == 0 ? Rim * 1.6f : 0f);
                Vector2 nose = tip + way * (pass == 0 ? Rim * 1.8f : 0f), back = nose - way * (size * 1.35f);
                Triangle(helper, nose, back + normal * size * 0.72f, back - normal * size * 0.72f, pass == 0 ? Dark : Gold);
            }
        }
    }
}
