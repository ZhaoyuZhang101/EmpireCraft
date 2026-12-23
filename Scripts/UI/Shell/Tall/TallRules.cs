using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.UI.Shell;

// 界面版式：自动(看屏幕宽高比)、强制竖屏、强制横屏；次序就是设置里存的 0、1、2
public enum TallMode
{
    Auto, Portrait, Landscape
}

// 一次量屏的结果。单位是竖屏设计像素(宽恒为 390)，ColumnPx 是这 390 占多少屏幕像素
public readonly struct TallMeasure : IEquatable<TallMeasure>
{
    public readonly bool On;
    public readonly float ColumnPx, Height, Top, Bottom;

    public TallMeasure(bool on, float columnPx, float height, float top, float bottom)
    {
        On = on;
        ColumnPx = columnPx;
        Height = height;
        Top = top;
        Bottom = bottom;
    }

    public bool Equals(TallMeasure other) => On == other.On && ColumnPx == other.ColumnPx && Height == other.Height && Top == other.Top && Bottom == other.Bottom;
    public override bool Equals(object other) => other is TallMeasure measure && Equals(measure);
    public override int GetHashCode() => ColumnPx.GetHashCode() ^ Height.GetHashCode();
}

// 竖屏版面里只看数、不碰界面的规则：何时用竖屏、尺寸怎么折、页归哪一类、面板停在哪一档(测试见 tests/TallShell)
public static class TallRules
{
    public const float Width = 390f;
    // 宽高比窄于此算竖屏；比 390×700 还宽的屏(平板)只用正中一列，免得撑得太大
    public const float NarrowAspect = 0.8f, LeastHeight = 700f;
    // 有手势条的高屏：系统没报底部安全区也让开一点
    private const float GestureHeight = 800f, GestureInset = 14f;

    public static bool IsTall(TallMode mode, float width, float height) =>
        width > 0f && height > 0f && (mode == TallMode.Portrait || mode == TallMode.Auto && width / height < NarrowAspect);

    // safeLow、safeHigh：安全区下沿、上沿离屏幕底边多少像素
    public static TallMeasure Measure(TallMode mode, float width, float height, float safeLow, float safeHigh)
    {
        if (!IsTall(mode, width, height)) return default;
        float column = Math.Min(width, height * Width / LeastHeight), unit = Width / column, tall = (float)Math.Floor(height * unit);
        float top = Inset(height - safeHigh, height) * unit, bottom = Inset(safeLow, height) * unit;
        if (tall > GestureHeight) bottom = Math.Max(bottom, GestureInset);
        return new TallMeasure(true, column, tall, (float)Math.Ceiling(top), (float)Math.Ceiling(bottom));
    }

    // 个别机器报的安全区是错的(负数、占掉小半屏)：不信它
    private static float Inset(float inset, float height) => inset <= 0f || inset > height * 0.15f ? 0f : inset;

    // ───────── 底栏五类 ─────────
    public const string State = "rail_nav_state", Court = "rail_nav_court", Foreign = "rail_nav_foreign", Livelihood = "rail_nav_livelihood", Legacy = "rail_nav_legacy";

    public static readonly string[] Groups = { State, Court, Foreign, Livelihood, Legacy };

    // 同一页在帝国窗口、国情窗口、独立窗口里各有各的编号：认成一个，换窗口后页签照样亮着
    private static readonly Dictionary<string, string> Same = new()
    {
        [""] = "overview", ["empire_controlled_kingdoms"] = "overview", ["realm_summary"] = "overview",
        ["empire_bureau"] = "bureau", ["empire_page_bureau"] = "bureau", ["empire_scales"] = "scales", ["empire_decision_scale"] = "scales",
        ["empire_law"] = "law", ["kov_open_law"] = "law", ["empire_military"] = "military", ["kingdom_military"] = "military",
        ["empire_diplomacy"] = "diplomacy", ["diplomacy_window"] = "diplomacy", ["empire_technology"] = "technology", ["empire_page_technology"] = "technology",
        ["empire_institutions"] = "institutions", ["empire_page_institutions"] = "institutions", ["past_emperors"] = "annals", ["annals_title"] = "annals"
    };

    public static string Page(string id) => id == null ? null : Same.TryGetValue(id, out string page) ? page : id;

    private static readonly Dictionary<string, string> GroupByPage = new[]
    {
        (State, new[] { "overview", "empire_finance", "empire_condition", "empire_members", "empire_dependencies", "kov_open_empire" }),
        (Court, new[] { "bureau", "audience_page", "throne_page", "estates_page", "towns_page", "affairs_page", "scheme_page", "scales", "empire_gentry", "empire_diet", "empire_constitution", "law" }),
        (Foreign, new[] { "military", "diplomacy", "kcl_page", "empire_papacy" }),
        (Livelihood, new[] { "technology", "market_window", "company_landscape_button" }),
        (Legacy, new[] { "kov_open_regime", "institutions", "annals", "nation_wiki_open", "ai_ruler_page", "empire_setting", "kov_open_traits", "kov_open_vanilla" })
    }.SelectMany(group => group.Item2.Select(page => (page, group.Item1))).ToDictionary(item => item.page, item => item.Item2);

    // 这一页归哪一类；不是国家窗口的页返回空
    public static string GroupOf(string id) => Page(id) is { } page && GroupByPage.TryGetValue(page, out string group) ? group : null;

    private const int LeastKnown = 4;

    // 目录里过半的页认得出类别(且不止一两页碰巧同名)才画底栏：国家的窗口画，图鉴、设置、文化这些整份目录都摆成页签
    public static bool Grouped(IEnumerable<string> ids)
    {
        int known = 0, all = 0;
        foreach (string id in ids)
        {
            all++;
            if (GroupOf(id) != null) known++;
        }
        return known >= LeastKnown && known * 2 > all;
    }

    // ───────── 面板 ─────────
    private const float Flick = 600f, CloseShare = 0.6f;

    // 松手时停在哪：shown 露出多高，speed 往上为正(每秒像素)，stops 从矮到高；返回 0 是收起。
    // 划得快就往那个方向挪一档，否则就近；最矮一档只剩六成以下算收起
    public static float Settle(float shown, float speed, IReadOnlyList<float> stops)
    {
        if (speed >= Flick)
        {
            foreach (float stop in stops)
                if (stop > shown) return stop;
            return stops[stops.Count - 1];
        }
        if (speed <= -Flick)
        {
            for (int i = stops.Count - 1; i >= 0; i--)
                if (stops[i] < shown - 1f) return stops[i];
            return 0f;
        }
        if (shown < stops[0] * CloseShare) return 0f;
        float best = stops[0];
        foreach (float stop in stops)
            if (Math.Abs(stop - shown) < Math.Abs(best - shown)) best = stop;
        return best;
    }

    // ───────── 页签 ─────────
    // 一排页签各多宽(连间隔 gap)：装得下就把余下的匀给各签，装不下照原宽(横滑)
    public static float[] Spread(IReadOnlyList<float> widths, float room, float gap)
    {
        float extra = widths.Count == 0 ? 0f : Math.Max(0f, (room - gap * (widths.Count - 1) - widths.Sum()) / widths.Count);
        return widths.Select(width => width + extra).ToArray();
    }
}
