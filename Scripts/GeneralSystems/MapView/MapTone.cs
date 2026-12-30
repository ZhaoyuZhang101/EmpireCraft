using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 地图的色调：照设置里选的风格(见 MapStyle)。头一种「沉墨」和窗口外壳(ShellColors)是同一套——国色压暗、降饱和，
// 边界用墨线与铜线，城市用土色街坊、青灰瓦顶。
// 各处照旧取自己的颜色，最后画上去之前从这里过一遍，不必逐个改常量
public static class MapTone
{
    // 眼下的风格(设置里选，见 MapStyle)与换过几次：贴图、调色表记着上色时的次数，对不上就重画
    private static MapStyle _style;
    public static MapStyle Style => _style ??= Load(MapStyleRules.Config.At(Index));
    public static int Index { get; private set; } =
#if EC_SERVER
        0;
#else
        MapStyleRules.Default;
#endif
    public static int Version { get; private set; }

    public static readonly Color32 Paper = new(230, 224, 208, 255);
    // 墨线、帝国外界的铜线；藩国朝堂的国界(用户 2026-12-23 "用亮赤铜"，比帝国的金边低一级，见 VassalCourt)；
    // 战线两侧：亮的一侧朱红与暗红相间，另一侧暗红
    private static Color32 _ink, _brass, _copper, _front, _frontDark, _wash, _water, _road;
    public static Color32 Ink { get { _ = Style; return _ink; } }
    public static Color32 Brass { get { _ = Style; return _brass; } }
    public static Color32 Copper { get { _ = Style; return _copper; } }
    public static Color32 Front { get { _ = Style; return _front; } }
    public static Color32 FrontDark { get { _ = Style; return _frontDark; } }
    // 垫在地形与色块之间的墨色(见 MapInkWash)：国色半透明，底下的地形太亮会把它冲淡
    public static Color32 Wash { get { _ = Style; return _wash; } }

    // 换风格：只换数，重画由各层看 Version
    public static bool Use(int index)
    {
        index = Mathf.Clamp(index, 0, MapStyleRules.Config.styles.Count - 1);
        if (index == Index) return false;
        Index = index;
        // 当场读好：上色是几个核一起跑的，别让它们抢着读
        _style = Load(MapStyleRules.Config.At(Index));
        Version++;
        return true;
    }

    private static MapStyle Load(MapStyle style)
    {
        var plain = new MapStyle();
        Color32 Read(string text, string standard) => MapStyle.Hex(text, MapStyle.Hex(standard, new Color32(0, 0, 0, 255)));
        _ink = Read(style.ink, plain.ink);
        _brass = Read(style.gold, plain.gold);
        _copper = Read(style.copper, plain.copper);
        _front = Read(style.front, plain.front);
        _frontDark = Read(style.front_dark, plain.front_dark);
        _wash = Read(style.wash, plain.wash);
        _wash.a = style.wash_alpha;
        _water = MapStyle.Hex(style.water, default);
        _road = MapStyle.Hex(style.road, default);
        return style;
    }

    // 图例的色块在纯净地图下的不透明度(原版 170)
    private const byte LegendAlpha = 214;

    // 图层上一方的颜色。shift：挨着的两方太像时错开的明暗(见 SmoothBorders.Tones)
    public static Color32 Nation(Color32 color, float shift = 0f) => Nation(Style, color, shift);

    // 手机终端的城市图：那边的舆图另有一套配色，一直照沉墨
    public static Color32 NationInk(Color32 color) => Nation(MapStyleRules.Config.At(0), color, 0f);

    private static Color32 Nation(MapStyle style, Color32 color, float shift)
    {
        float value = Max(color) / 255f;
        Split(color, value, out float r, out float g, out float b);
        float target = Mathf.Clamp(style.floor + style.span * value + shift, style.low, style.high);
        float saturation = 1f - Mathf.Min(r, Mathf.Min(g, b));
        float keep = saturation <= 0f ? 1f : Mathf.Min(saturation * style.saturation, style.saturation_cap) / saturation;
        return Join(r, g, b, keep, target, 0f, color.a);
    }

    // 色块内部：同上，纯净地图下再浓一些，不让地形透得太多
    public static Color32 NationFill(Color32 color, float shift = 0f)
    {
        Color32 fill = Nation(color, shift);
        // 比原版还不透明的(国旗)不动
        if (fill.a > 0 && PureMapMode.Enabled && fill.a <= LegendAlpha) fill.a = Style.fill_alpha;
        return fill;
    }

    // 图例上的颜色：原样，只在纯净地图下浓一些
    public static Color32 Solid(Color32 fill)
    {
        if (fill.a > 0 && PureMapMode.Enabled && fill.a < LegendAlpha) fill.a = LegendAlpha;
        return fill;
    }

    // 边线：这一方自己颜色的深色
    public static Color32 Edge(Color32 color) => Scale(Nation(color), 0.45f);

    // 城市平面图、精细图上的一个像素
    public static Color32 City(Color32 color)
    {
        if (color.a == 0) return color;
        MapStyle style = Style;
        // 浅蓝的是水：同底图的水面一个色调(沉墨没有底图，照垫了墨色的水面)
        if (Watery(color))
            return _water.a > 0 ? new Color32(_water.r, _water.g, _water.b, color.a)
                : new Color32((byte)(color.r * 0.36f), (byte)(color.g * 0.43f), (byte)(color.b * 0.46f), color.a);
        float value = Max(color) / 255f;
        Split(color, value, out float r, out float g, out float b);
        return Join(r, g, b, style.city_saturation, Mathf.Clamp01(value * (style.city_gain - style.city_bend * value)), style.city_warm, color.a);
    }

    private const byte WaterBlue = 215;
    private static bool Watery(Color32 color) => color.b >= WaterBlue && color.b - color.r >= 70 && color.b >= color.g;

    // 过了 City 之后正好还原成 color 的颜色：城市的底色掺着已经调过的国色，先反着换一遍，免得压两次
    public static Color32 Uncity(Color32 color)
    {
        MapStyle style = Style;
        float gain = style.city_gain, bend = Mathf.Max(0.01f, style.city_bend);
        float value = Mathf.Min(Max(color) / 255f, gain - bend);
        Split(color, Max(color) / 255f, out float r, out float g, out float b);
        float raw = (gain - Mathf.Sqrt(Mathf.Max(0f, gain * gain - 4f * bend * value))) / (2f * bend);
        Color32 back = Join(Cool(r, 0f), Cool(g, 1f), Cool(b, 2f), 1f, raw, 0f, color.a);
        // 亮的风格里蓝色的国家反着换出来会落进 City 认作水的那一段：整体压暗一点躲开(沉墨照旧)
        return Index > 0 && Watery(back) ? Scale(back, (WaterBlue - 1f) / back.b) : back;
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
        Mathf.Clamp01(1f - (1f - share / (1f - Style.city_warm * Warmth(channel))) / Style.city_saturation);

    // 道路：纸底的风格里往深色靠
    public static Color32 Road(Color32 color)
    {
        float k = Style.road_share;
        if (_road.a == 0 || k <= 0f || color.a == 0) return color;
        return new Color32(Byte(color.r + (_road.r - color.r) * k), Byte(color.g + (_road.g - color.g) * k), Byte(color.b + (_road.b - color.b) * k), color.a);
    }

    private static byte Byte(float value) => (byte)Mathf.Clamp(value + 0.5f, 0f, 255f);
}
