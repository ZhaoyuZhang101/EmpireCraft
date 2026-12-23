using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 地图的色调：和窗口外壳(ShellColors)是同一套——国色压暗、降饱和，边界用墨线与铜线，城市用土色街坊、青灰瓦顶。
// 各处照旧取自己的颜色，最后画上去之前从这里过一遍，不必逐个改常量
public static class MapTone
{
    // 墨线、帝国外界的铜线；战线两侧：亮的一侧朱红与暗红相间，另一侧暗红
    public static readonly Color32 Ink = new(26, 22, 17, 255), Paper = new(230, 224, 208, 255), Brass = new(196, 162, 92, 255),
        // 藩国朝堂的国界(用户 2026-12-23 "用亮赤铜"，比帝国的金边低一级，见 VassalCourt)
        Copper = new(198, 110, 58, 255),
        Front = new(214, 98, 78, 255), FrontDark = new(110, 34, 25, 255);
    // 垫在地形与色块之间的墨色(见 MapInkWash)：国色半透明，底下的地形太亮会把它冲淡
    public static readonly Color32 Wash = new(26, 34, 34, 168);

    // 国色的明度压到这一段里，饱和度至多这么多
    private const float NationFloor = 0.3f, NationSpan = 0.34f, NationSaturation = 0.85f, NationSaturationCap = 0.66f;
    // 纯净地图下国色色块的不透明度(原版 170)
    private const byte NationAlpha = 214;
    // 城市：明度按 v·(CityGain − CityBend·v) 压，越亮压得越多；饱和度打折，往暖里偏一点
    private const float CityGain = 0.92f, CityBend = 0.2f, CitySaturation = 0.85f, CityWarm = 0.14f;

    // 图层上一方的颜色。shift：挨着的两方太像时错开的明暗(见 SmoothBorders.Tones)
    public static Color32 Nation(Color32 color, float shift = 0f)
    {
        float value = Max(color) / 255f;
        Split(color, value, out float r, out float g, out float b);
        float target = Mathf.Clamp(NationFloor + NationSpan * value + shift, 0.2f, 0.78f);
        float saturation = 1f - Mathf.Min(r, Mathf.Min(g, b));
        float keep = saturation <= 0f ? 1f : Mathf.Min(saturation * NationSaturation, NationSaturationCap) / saturation;
        return Join(r, g, b, keep, target, 0f, color.a);
    }

    // 色块内部：同上，纯净地图下再浓一些，不让地形透得太多
    public static Color32 NationFill(Color32 color, float shift = 0f) => Solid(Nation(color, shift));

    // 图例上的颜色：原样，只在纯净地图下浓一些
    public static Color32 Solid(Color32 fill)
    {
        if (fill.a > 0 && PureMapMode.Enabled && fill.a < NationAlpha) fill.a = NationAlpha;
        return fill;
    }

    // 边线：这一方自己颜色的深色
    public static Color32 Edge(Color32 color) => Scale(Nation(color), 0.45f);

    // 城市平面图、精细图上的一个像素
    public static Color32 City(Color32 color)
    {
        if (color.a == 0) return color;
        // 浅蓝的是水：同垫了墨色的水面一个色调
        if (color.b >= 215 && color.b - color.r >= 70 && color.b >= color.g) return new Color32((byte)(color.r * 0.36f), (byte)(color.g * 0.43f), (byte)(color.b * 0.46f), color.a);
        float value = Max(color) / 255f;
        Split(color, value, out float r, out float g, out float b);
        return Join(r, g, b, CitySaturation, value * (CityGain - CityBend * value), CityWarm, color.a);
    }

    // 过了 City 之后正好还原成 color 的颜色：城市的底色掺着已经调过的国色，先反着换一遍，免得压两次
    public static Color32 Uncity(Color32 color)
    {
        float value = Mathf.Min(Max(color) / 255f, CityGain - CityBend);
        Split(color, Max(color) / 255f, out float r, out float g, out float b);
        float raw = (CityGain - Mathf.Sqrt(Mathf.Max(0f, CityGain * CityGain - 4f * CityBend * value))) / (2f * CityBend);
        return Join(Cool(r, 0f), Cool(g, 1f), Cool(b, 2f), 1f, raw, 0f, color.a);
    }

    // 垫过墨色的地形
    public static Color32 Washed(Color32 terrain)
    {
        float k = Wash.a / 255f;
        return new Color32(Byte(terrain.r + (Wash.r - terrain.r) * k), Byte(terrain.g + (Wash.g - terrain.g) * k), Byte(terrain.b + (Wash.b - terrain.b) * k), terrain.a);
    }

    public static Color32 Scale(Color32 color, float k) => new(Byte(color.r * k), Byte(color.g * k), Byte(color.b * k), color.a);

    private static float Max(Color32 color) => Mathf.Max(color.r, Mathf.Max(color.g, color.b));

    // 三个通道各占最亮那个的几成(黑色算灰)
    private static void Split(Color32 color, float value, out float r, out float g, out float b)
    {
        float max = value * 255f;
        r = max <= 0f ? 1f : color.r / max;
        g = max <= 0f ? 1f : color.g / max;
        b = max <= 0f ? 1f : color.b / max;
    }

    // 暖：绿、蓝各往下掉一点，灰白的会带上纸色
    private static float Warmth(float channel) => channel < 0.5f ? 0f : channel < 1.5f ? 0.35f : 1f;

    private static Color32 Join(float r, float g, float b, float keep, float value, float warm, byte alpha)
    {
        r = 1f - (1f - r) * keep;
        g = (1f - (1f - g) * keep) * (1f - warm * Warmth(1f));
        b = (1f - (1f - b) * keep) * (1f - warm * Warmth(2f));
        float k = value * 255f;
        return new Color32(Byte(r * k), Byte(g * k), Byte(b * k), alpha);
    }

    private static float Cool(float share, float channel) =>
        Mathf.Clamp01(1f - (1f - share / (1f - CityWarm * Warmth(channel))) / CitySaturation);

    private static byte Byte(float value) => (byte)Mathf.Clamp(value + 0.5f, 0f, 255f);
}
