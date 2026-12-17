using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Layer;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

public static class KingdomColorService
{
    // 周制(分封)：帝国(天子)用核心王国的颜色，诸侯各用各的颜色——不与天子同色，也尽量不与别的诸侯同色。
    // 分封出来的诸侯原先沿用宗主颜色，满图一片同色看不出列国
    public static bool KeepsOwnColor(Kingdom member)
    {
        var empire = member?.GetEmpire();
        Kingdom core = empire?.CoreKingdom;
        if (core == null || core == member) return false;
        // 南明诸镇各用各的颜色(同一色系，见 SouthernGarrisonSystem)
        return core.GetRegime()?.type == Regimes.RegimeType.ZhouFeudalism || SouthernGarrisonSystem.IsGarrison(member);
    }

    public static void EnsureDistinctInZhou(Kingdom member)
    {
        if (!KeepsOwnColor(member) || AncientWarfareCompatibility.Owns(member)) return;
        // 南明诸镇的色系每年由 SouthernGarrisonSystem 配(ApplyGarrisonFamily)，这里不另换
        if (SouthernGarrisonSystem.IsGarrison(member)) return;
        // 周室：整个周室同一色系(见 ApplySphereFamily)；不是周室的分封帝国才走下面的"各不相同"
        if (ZhouEraSystem.Applies(member.GetEmpire()))
        {
            ApplySphereFamily(member.GetEmpire());
            return;
        }
        var empire = member.GetEmpire();
        Kingdom core = empire.CoreKingdom;
        ColorAsset current = member.getColor();
        bool clash = current == null || current == core.getColor() || current == empire.getColor();
        if (!clash)
            foreach (Kingdom other in empire.kingdoms_list)
                if (other != null && other != member && !other.isRekt() && other.getColor() == current &&
                    other.id < member.id)
                {
                    clash = true;
                    break;
                }
        if (!clash) return;
        var library = member.getColorLibrary();
        var colors = library?.list;
        if (colors == null || colors.Count == 0) return;
        var used = new global::System.Collections.Generic.HashSet<ColorAsset> { core.getColor(), empire.getColor() };
        foreach (Kingdom other in empire.kingdoms_list)
            if (other != null && other != member && !other.isRekt()) used.Add(other.getColor());
        ColorAsset next = null;
        int original = member.data.original_color_id;
        if (original >= 0 && original < colors.Count && colors[original] != null && !used.Contains(colors[original]))
            next = colors[original];
        if (next == null)
            foreach (ColorAsset candidate in colors)
                if (candidate != null && !used.Contains(candidate))
                {
                    next = candidate;
                    break;
                }
        // 颜色用尽：至少与天子不同色
        if (next == null)
            foreach (ColorAsset candidate in colors)
                if (candidate != null && candidate != core.getColor() && candidate != empire.getColor())
                {
                    next = candidate;
                    break;
                }
        if (next == null) return;
        int nextId = colors.IndexOf(next);
        member._cached_color = null;
        member.data.setColorID(nextId);
        member.updateColor(next);
        World.world?.zone_calculator?.dirtyAndClear();
    }

    private const float GraySaturation = 0.18f, DarkValue = 0.22f;

    // 同一周室同一色系(内部同一大色系、细微差别，像暖色系、冷色系，一眼看出是一家)：
    //   以天子的颜色为基准，诸侯(含战国离开帝国的)按色相离基准由近到远，依次取色板里还没被占用的颜色——
    //   诸侯少时都挤在基准色附近，多了才往两侧铺开；灰白与很暗的颜色看不出色相，除非天子本身是这类颜色，否则排到最后；
    //   别的周室(王畿与诸侯)在用的颜色不取，免得两个周室混成一片。
    //   已经在本色系里的诸侯不动，只给新来的、或色系外的换色，不会每月闪色。
    // 部落联盟(用户 2026-10-17 "共事的时候应该和诸侯国一样用统一色系")：共事同一共主的部落照此以共主的颜色为基准取同一色系；
    //   别的周室、别的部落联盟在用的颜色都不取。
    public static void ApplySphereFamily(Empire sphere)
    {
        if (!ZhouEraSystem.Applies(sphere)) return;
        ApplyFamily(sphere, ZhouEraSystem.Vassals(sphere));
    }

    // 南明、霸府的诸镇(见 SouthernGarrisonSystem)：以朝廷的颜色为基准取同一色系，国家图层看得出诸镇林立、又是一家。
    // 朝廷自己是黑灰白的取不出色系，诸镇会散成一片互不相干的颜色(用户 2026-12-18 "我地图上看不出来唐朝的版图")：先给朝廷换一个有色相的
    public static void ApplyGarrisonFamily(Empire empire, IEnumerable<Kingdom> garrisons)
    {
        EnsureHue(empire);
        ApplyFamily(empire, garrisons);
    }

    public static bool Hued(Color color)
    {
        Color.RGBToHSV(color, out _, out float saturation, out float value);
        return saturation >= GraySaturation && value >= DarkValue;
    }

    // 挑和现有各帝国、独立国都离得远的一个
    private static void EnsureHue(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        if (core?.data == null || core.isRekt() || AncientWarfareCompatibility.Owns(core)) return;
        ColorAsset royal = empire.getColor() ?? core.getColor();
        List<ColorAsset> colors = core.getColorLibrary()?.list;
        if (royal == null || Hued(royal.getColorMain()) || colors == null) return;
        List<Color> taken = World.world.kingdoms.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild &&
                                                                  kingdom.GetEmpire() != empire && kingdom.cities?.Count > 0)
            .Select(kingdom => kingdom.getColor()).Where(color => color != null).Select(color => color.getColorMain()).ToList();
        float Gap(ColorAsset color)
        {
            Color mine = color.getColorMain();
            float gap = 3f;
            foreach (Color other in taken)
                gap = Mathf.Min(gap, Mathf.Abs(other.r - mine.r) + Mathf.Abs(other.g - mine.g) + Mathf.Abs(other.b - mine.b));
            return gap;
        }
        ColorAsset best = colors.Where(color => color != null && Hued(color.getColorMain())).OrderByDescending(Gap).FirstOrDefault();
        if (best == null) return;
        core._cached_color = null;
        core.data.setColorID(colors.IndexOf(best));
        core.updateColor(best);
        empire.updateColor(best);
        World.world.zone_calculator?.dirtyAndClear();
    }

    // 每月(TribalFissionService.EnforceOneCity)：各有共事部落的部落联盟。换了色返回 true，由调用方重画
    // (每月整理的整图重画并到末尾一次，见 TribalFissionService.Redraw；以前每换一家就整图重画一遍)
    // 这一轮配色里各家只算一遍(见 Families；轮外不缓存)
    private static List<(Empire head, IEnumerable<Kingdom> members)> _families;

    public static bool ApplyTribalFamilies()
    {
        _families = BuildFamilies();
        bool changed = false;
        try
        {
            var confederations = new HashSet<Empire>(TribalFissionService.Confederations());
            foreach ((Empire head, IEnumerable<Kingdom> members) in _families.ToList())
                if (confederations.Contains(head)) changed |= ApplyFamily(head, members, redraw: false);
        }
        finally
        {
            _families = null;
        }
        return changed;
    }

    // 一家(周室或有共事部落的部落联盟)：基准帝国与它的诸侯、共事的部落(没有共事部落的部落联盟不算一家)
    private static List<(Empire head, IEnumerable<Kingdom> members)> Families() => _families ?? BuildFamilies();

    private static List<(Empire head, IEnumerable<Kingdom> members)> BuildFamilies()
    {
        var result = new List<(Empire head, IEnumerable<Kingdom> members)>();
        foreach (Empire empire in ModClass.EMPIRE_MANAGER?.ToList() ?? new List<Empire>())
        {
            if (empire?.CoreKingdom == null) continue;
            if (ZhouEraSystem.Applies(empire)) result.Add((empire, ZhouEraSystem.Vassals(empire)));
        }
        Dictionary<long, List<Kingdom>> vassals = TribalFissionService.VassalMap();
        foreach (Empire confederation in TribalFissionService.Confederations())
            if (vassals.TryGetValue(confederation.id, out List<Kingdom> members) && members.Count > 0)
                result.Add((confederation, members));
        return result;
    }

    // redraw：换了色当场整图重画；false 时只返回换没换(由调用方并着画)
    private static bool ApplyFamily(Empire sphere, IEnumerable<Kingdom> members, bool redraw = true)
    {
        Kingdom core = sphere?.CoreKingdom;
        if (core?.data == null || core.isRekt() || AncientWarfareCompatibility.Owns(core)) return false;
        List<Kingdom> vassals = members
            .Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom != core && !AncientWarfareCompatibility.Owns(kingdom))
            .OrderBy(kingdom => kingdom.id).ToList();
        if (vassals.Count == 0) return false;
        List<ColorAsset> colors = core.getColorLibrary()?.list;
        ColorAsset royal = sphere.getColor() ?? core.getColor();
        if (colors == null || colors.Count == 0 || royal == null) return false;
        Color.RGBToHSV(royal.getColorMain(), out float hue, out float saturation, out float value);
        bool grayBase = saturation < GraySaturation || value < DarkValue;
        var excluded = new HashSet<ColorAsset> { royal, core.getColor() };
        foreach ((Empire other, IEnumerable<Kingdom> otherMembers) in Families())
        {
            if (other == sphere) continue;
            excluded.Add(other.getColor());
            excluded.Add(other.CoreKingdom.getColor());
            foreach (Kingdom kingdom in otherMembers) excluded.Add(kingdom?.getColor());
        }
        List<ColorAsset> family = colors.Where(color => color != null && !excluded.Contains(color))
            .OrderBy(color => Distance(color, hue, grayBase)).Take(vassals.Count).ToList();
        var palette = new HashSet<ColorAsset>(family);
        var kept = new HashSet<ColorAsset>();
        var pending = new List<Kingdom>();
        foreach (Kingdom vassal in vassals)
        {
            ColorAsset current = vassal.getColor();
            if (current != null && palette.Contains(current) && kept.Add(current)) continue;
            pending.Add(vassal);
        }
        bool changed = false;
        foreach (Kingdom vassal in pending)
        {
            ColorAsset next = family.FirstOrDefault(color => !kept.Contains(color));
            if (next == null) break;
            kept.Add(next);
            vassal._cached_color = null;
            vassal.data.setColorID(colors.IndexOf(next));
            vassal.updateColor(next);
            changed = true;
        }
        if (changed && redraw) World.world?.zone_calculator?.dirtyAndClear();
        return changed;
    }

    // 与基准色相的距离(0~0.5，按色环取近的一侧)；灰白黑排在最后(天子是灰色系时反过来)
    private static float Distance(ColorAsset color, float hue, bool grayBase)
    {
        Color.RGBToHSV(color.getColorMain(), out float h, out float s, out float v);
        bool gray = s < GraySaturation || v < DarkValue;
        if (grayBase) return gray ? s : 1f + s;
        if (gray) return 2f;
        float d = Mathf.Abs(h - hue);
        return Mathf.Min(d, 1f - d);
    }

    // Native generateColor changes data.color_id without clearing _cached_color.
    // Resolve from persisted IDs and use updateColor so banners and map readers agree.
    public static void Restore(Kingdom kingdom, int preferredColorId = -1,
        ColorAsset formerOverlordColor = null, bool useOriginalColor = true)
    {
        if (kingdom?.data == null || kingdom.isRekt() || AncientWarfareCompatibility.Owns(kingdom)) return;
        var library = kingdom.getColorLibrary();
        var colors = library?.list;
        if (colors == null || colors.Count == 0) return;
        int index = preferredColorId;
        if (useOriginalColor && (index < 0 || index >= colors.Count || colors[index] == null))
            index = kingdom.data.original_color_id;
        ColorAsset next = index >= 0 && index < colors.Count ? colors[index] : null;
        if (next == null || next == formerOverlordColor)
        {
            next = library.getNextColor(kingdom.getActorAsset());
            if (next == null || next == formerOverlordColor)
            {
                next = null;
                foreach (ColorAsset candidate in colors)
                    if (candidate != null && candidate != formerOverlordColor)
                    {
                        next = candidate;
                        break;
                    }
            }
        }
        if (next == null) return;
        int nextId = colors.IndexOf(next);
        if (nextId < 0) return;
        bool changed = kingdom.data.color_id != nextId ||
                       kingdom._cached_color != null && kingdom._cached_color != next;
        // Also repair a legacy mismatch where the cached color already equals the target,
        // but the persisted color ID points elsewhere (updateColor would early-return).
        kingdom._cached_color = null;
        if (kingdom.data.color_id < 0 || kingdom.data.color_id >= colors.Count)
            kingdom.data.setColorID(nextId);
        kingdom.updateColor(next);
        if (kingdom.data.original_color_id < 0 || kingdom.data.original_color_id >= colors.Count)
            kingdom.data.original_color_id = nextId;
        if (changed) World.world?.zone_calculator?.dirtyAndClear();
    }
}
