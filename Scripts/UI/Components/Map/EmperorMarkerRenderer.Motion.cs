using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Components;

// 标记的动画(用户 2026-12-20 "动画灵动一点"，参考稿选 A 加两种状态)：
//   · 整枚每 2 秒上下轻浮 1 像素，地上的影子不动，浮起来时淡一点；下面一个小尖指着所在的城，跟着浮；
//   · 铜环上一道反光扫过去，再歇一会儿；
//   · 御驾亲征：印面后面交叉两把剑，一道寒光沿剑身走；
//   · 正在路上走(出行、亲征、回銮)：身后落尘。
// 帧条由 Tools/IconForge/emperor_marker_forge.py 画(24 帧一圈、每秒 12 帧)；各枚错开节拍，免得满图齐刷刷一起浮。
// 动画只是好看，不挡点击、不改位置判定；暂停时照样动(和原版地图上的旗、水一样)
public static partial class EmperorMarkerRenderer
{
    private const string GlintStrip = "ui/icons/emperor/marker_glint", SwordsStrip = "ui/icons/emperor/marker_swords",
        DustStrip = "ui/icons/emperor/marker_dust", TipPicture = "ui/icons/emperor/marker_tip",
        ShadowPicture = "ui/icons/emperor/marker_shadow";
    private const float MotionFps = 12f, BobSeconds = 2f;
    // 影子平时、浮起来时的浓淡
    private const float ShadowAlpha = 1f, ShadowLifted = 0.6f;
    private static readonly Dictionary<string, Sprite[]> Reels = new();

    private static void Animate(Mark mark, Entry entry, float scale)
    {
        float now = Time.unscaledTime + Stagger(entry.Kind, entry.Id);
        // 浮动：正弦取整，只有 -1、0、1 三档，像素对齐
        int lift = Mathf.RoundToInt(Mathf.Sin(now / BobSeconds * 2f * Mathf.PI));
        float pixel = Size / 28f / scale;
        mark.Body.anchoredPosition = new Vector2(0f, lift * pixel);
        Color shade = mark.Shadow.color;
        shade.a = lift > 0 ? ShadowLifted : ShadowAlpha;
        mark.Shadow.color = shade;
        int frame = Mathf.FloorToInt(now * MotionFps);
        Play(mark.Glint, GlintStrip, 28, frame, true);
        Play(mark.Swords, SwordsStrip, 56, frame, entry.Campaign);
        Play(mark.Dust, DustStrip, 56, frame, entry.Moving);
    }

    // 这一枚该显示的那一帧；不该显示就收起来
    private static void Play(Image image, string strip, int side, int frame, bool shown)
    {
        Sprite[] frames = shown ? Reel(strip, side) : null;
        shown = frames is { Length: > 0 };
        if (image.gameObject.activeSelf != shown) image.gameObject.SetActive(shown);
        if (!shown) return;
        Sprite sprite = frames[((frame % frames.Length) + frames.Length) % frames.Length];
        if (image.sprite != sprite) image.sprite = sprite;
    }

    // 帧条切成一帧帧(横排，每帧 side×side)
    private static Sprite[] Reel(string path, int side)
    {
        if (Reels.TryGetValue(path, out Sprite[] made) && (made.Length == 0 || made[0] != null)) return made;
        Sprite strip = Load(path);
        if (strip == null) return Reels[path] = new Sprite[0];
        Rect area = strip.rect;
        int count = Mathf.Max(1, (int)area.width / side);
        var frames = new Sprite[count];
        for (int i = 0; i < count; i++)
            frames[i] = Sprite.Create(strip.texture, new Rect(area.x + i * side, area.y, side, side), new Vector2(0.5f, 0.5f), strip.pixelsPerUnit);
        return Reels[path] = frames;
    }

    // 各枚错开节拍(0~2 秒)：皇帝、教宗、权臣同一个编号也错开
    private static float Stagger(Kind kind, long id)
    {
        ulong mixed = unchecked((ulong)id * 0x9E3779B97F4A7C15UL + (ulong)kind * 0x632BE59BD9B4E019UL);
        return (mixed >> 40) % 1000 / 1000f * BobSeconds;
    }

    // 56 像素的大框，与标记同心(标记占正中一半)
    private static Image Doubled(Image image)
    {
        var rect = (RectTransform)image.transform;
        rect.anchorMin = new Vector2(-0.5f, -0.5f);
        rect.anchorMax = new Vector2(1.5f, 1.5f);
        return image;
    }

    // 御驾亲征中(回銮途中不算)
    private static bool OnCampaign(Empire empire) =>
        empire?.data != null && empire.data.tour_kind == EmperorTourSystem.Campaign && !empire.data.tour_returning;

    // 标记还在往目的地滑(见 Glide)
    private static bool Moving(Dictionary<long, (Vector3 at, Vector3 target, float speed)> drawn, long id) =>
        drawn.TryGetValue(id, out var glide) && (glide.target - glide.at).sqrMagnitude > 0.01f;
}
