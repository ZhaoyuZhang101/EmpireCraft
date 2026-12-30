using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Components;

// 纯净地图：地形(连同水面)之上、色块之下垫一层半透明的墨色，水面成了墨蓝，国色不会被亮草地、亮沙地冲淡。
// 只有一个像素，拉大到整张地图；不改地形自己的颜色，关了图层、关了纯净地图就看不出来过
public static class MapInkWash
{
    // 拉得很近、色块淡下去时，墨色只略淡一点：近看时底下的地形一格一个颜色，不压住就斑斑驳驳
    private const float NearShare = 0.9f;
    private const byte WaitAlpha = 168;
    private static GameObject _object;
    private static SpriteRenderer _renderer;

    // 城市与道路画在色块之上：小地图模式、国旗图层的色块不透明；纯净地图下远近都在上面，拉近拉远颜色才一样
    public static bool PlansAbove => MapBox.isRenderMiniMap() || SmoothBorders.FlagFillVisible || PureMapMode.Enabled;

    public static void Update()
    {
        // 要逐格画底图的风格(见 MapStyle)归 MapReliefOverlay；底图铺好之前先垫一层颜色
        MapReliefOverlay.Update();
        SpriteRenderer source = World.world?.zone_calculator?.sprRnd;
        bool on = PureMapMode.Enabled && source?.sprite != null && source.enabled && !MapReliefOverlay.SheetReady;
        if (!on)
        {
            if (_renderer != null && _renderer.enabled) _renderer.enabled = false;
            return;
        }
        Ensure(source);
        Bounds bounds = source.sprite.bounds;
        Transform at = _object.transform;
        // 小地图模式下地形是同一排序层的一张图(序号 0)，垫在它上面；同序号的无人区贴图排在它上面(见 MapSheetOrder)
        at.localPosition = new Vector3(bounds.min.x, bounds.min.y, 0.5f);
        at.localScale = new Vector3(bounds.size.x, bounds.size.y, 1f);
        _renderer.sortingLayerID = source.sortingLayerID;
        _renderer.sortingOrder = source.sortingOrder - (MapBox.isRenderMiniMap() ? 1 : 3);
        Color32 wash = MapTone.Wash;
        // 纸底是不透明的：整张先盖上会看不见水陆，等底图时淡一些
        if (wash.a > WaitAlpha) wash.a = WaitAlpha;
        Color color = wash;
        color.a *= Mathf.Lerp(NearShare, 1f, source.color.a / 0.78f);
        if (_renderer.color != color) _renderer.color = color;
        if (!_renderer.enabled) _renderer.enabled = true;
    }

    private static void Ensure(SpriteRenderer source)
    {
        if (_object != null && _object.transform.parent == source.transform) return;
        if (_object != null) Object.Destroy(_object);
        var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { name = "EmpireCraftInkWash", filterMode = FilterMode.Point };
        texture.SetPixels32(new[] { new Color32(255, 255, 255, 255) });
        texture.Apply(false);
        _object = new GameObject("EmpireCraftInkWash");
        _object.transform.SetParent(source.transform, false);
        _renderer = _object.AddComponent<SpriteRenderer>();
        _renderer.sprite = Sprite.Create(texture, new Rect(0f, 0f, 1f, 1f), Vector2.zero, 1f);
    }
}
