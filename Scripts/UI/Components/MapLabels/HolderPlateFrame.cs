using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 原版样式的国家铭牌(没开"简化铭牌"时)：挟制天子的那一镇，顺着底板轮廓镶一圈金边(见 HegemonCourt.IsHolder)。
// 金边图与底板同一尺寸(Tools/IconForge/emperor_marker_forge.py 的 plate_frame)，照底板的样子拉伸。
// 铭牌是轮着用的：下一帧换成了别的国家、城市，自己收起来
public sealed class HolderPlateFrame : MonoBehaviour
{
    private static Sprite _sprite;
    private NameplateText _plate;
    private Image _image;

    public static void Show(NameplateText plate, Kingdom kingdom)
    {
        if (!HegemonCourt.IsHolder(kingdom) || plate._background_image == null) return;
        HolderPlateFrame frame = plate.GetComponent<HolderPlateFrame>() ?? plate.gameObject.AddComponent<HolderPlateFrame>();
        frame.Draw(plate);
    }

    private void Draw(NameplateText plate)
    {
        _plate = plate;
        if (_image == null)
        {
            var go = new GameObject("HolderFrame", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(plate._background_image.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.SetAsFirstSibling();
            _image = go.GetComponent<Image>();
            _image.raycastTarget = false;
            _image.sprite = Frame(plate._background_image.sprite);
            _image.type = plate._background_image.type;
        }
        if (!_image.gameObject.activeSelf) _image.gameObject.SetActive(true);
    }

    private static Sprite Frame(Sprite plate)
    {
        if (_sprite != null) return _sprite;
        Sprite source = SpriteTextureLoader.getSprite("ui/nameplates/plate_holder_frame");
        if (source == null) return null;
        source.texture.filterMode = FilterMode.Point;
        return _sprite = Sprite.Create(source.texture, source.rect, new Vector2(0.5f, 0.5f), plate != null ? plate.pixelsPerUnit : 1f, 0,
            SpriteMeshType.FullRect, plate != null ? plate.border : new Vector4(37f, 12f, 39f, 11f));
    }

    private void LateUpdate()
    {
        if (_image == null || !_image.gameObject.activeSelf) return;
        if (_plate == null || !(_plate.nano_object is Kingdom kingdom) || !HegemonCourt.IsHolder(kingdom)) _image.gameObject.SetActive(false);
    }
}
