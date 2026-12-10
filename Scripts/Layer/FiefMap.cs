using System.Collections.Generic;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Layer;

// 封地状态的颜色(宣称模式用)
public sealed class FiefMapColor : MetaObject<IdeologyMapColorData>
{
    private ColorAsset _color;

    public override MetaType meta_type => MetaTypeExtension.Fief;
    public override ColorLibrary getColorLibrary() => AssetManager.culture_colors_library;
    public override ColorAsset getColor() => _color;

    public static FiefMapColor Create(int state, string hex)
    {
        ColorAsset asset = ColorAsset.tryMakeNewColorAsset(hex);
        asset.initColor();
        var color = new FiefMapColor { _color = asset };
        color.loadData(new IdeologyMapColorData { name = "fief_" + state });
        return color;
    }
}

// 封地图层(用户 2026-12-11 "给伯爵领和采邑也做个地图图层"，选"两种模式切换")：只给西方伯爵领、周制采邑着色，郡县的城留空(见 WesternTitles)。
//   0 领主：按领主之国的颜色，同一领主的连成一片，只描领主交界；
//   1 宣称：在领主手里绿；被占、旧领主还有宣称橙(剩的年数越少越淡)；领主之国已亡灰；每城单独描边。
// 悬停显示领主、现主人、宣称，点击打开封地窗口
public static class FiefMap
{
    public const string TooltipType = "empirecraft_city_fief";
    public const int LordMode = 0, ClaimMode = 1;

    // 在领主手里、宣称还多、宣称过半、宣称将尽、领主已亡
    private static readonly string[] StateHex = { "#3fb24f", "#e8792a", "#f0a85a", "#f3d29a", "#8a8a8a" };
    private static FiefMapColor[] _colors;

    private static FiefMapColor ColorOf(int state)
    {
        if (_colors == null)
        {
            _colors = new FiefMapColor[StateHex.Length];
            for (int i = 0; i < StateHex.Length; i++) _colors[i] = FiefMapColor.Create(i, StateHex[i]);
        }
        return _colors[state];
    }

    private static bool Shown(City city) =>
        city != null && !city.isRekt() && !AncientWarfareCompatibility.OwnsObject(city) &&
        city.kingdom != null && !city.kingdom.wild && WesternTitles.KindOf(city) != WesternTitles.FiefKind.None;

    public static int State(City city)
    {
        Kingdom lord = WesternTitles.LordOf(city);
        if (lord == null) return 4;
        if (lord == city.kingdom) return 0;
        float left = WesternTitles.ClaimYearsLeft(city);
        if (left < 0f) return 4;
        float share = left / WesternTitles.ClaimYears;
        return share > 2f / 3f ? 1 : share > 1f / 3f ? 2 : 3;
    }

    private static IMetaObject MetaOf(City city, int mode)
    {
        if (!Shown(city)) return null;
        if (mode == ClaimMode) return ColorOf(State(city));
        Kingdom lord = WesternTitles.LordOf(city);
        return lord != null ? lord : ColorOf(4);
    }

    private static long Key(City city, int mode)
    {
        if (!Shown(city)) return long.MinValue;
        if (mode == ClaimMode) return city.getID();
        Kingdom lord = WesternTitles.LordOf(city);
        return lord != null ? lord.getID() : -2L - city.getID();
    }

    private static bool Border(TileZone neighbour, City city, int mode)
    {
        City other = neighbour?.city;
        if (other == city) return false;
        return Key(other, mode) != Key(city, mode);
    }

    public static void Configure(MetaTypeAsset asset)
    {
        asset.draw_zones = (MetaZoneDrawAction)(meta =>
        {
            int mode = meta.getZoneOptionState();
            foreach (City city in World.world.cities)
            {
                if (MetaOf(city, mode) is not IMetaObject owner) continue;
                MetaObjectData ownerData = owner is Kingdom kingdom ? kingdom.data : ((FiefMapColor)owner).data;
                foreach (TileZone zone in city.zones)
                {
                    EmpireCraftMetaTypeLibrary.zone_manager.drawBegin();
                    EmpireCraftMetaTypeLibrary.zone_manager.drawZoneMeta(owner, zone,
                        Border(zone.zone_up, city, mode), Border(zone.zone_down, city, mode),
                        Border(zone.zone_left, city, mode), Border(zone.zone_right, city, mode), ownerData, meta);
                    EmpireCraftMetaTypeLibrary.zone_manager.drawEnd(zone);
                }
            }
        });
        asset.check_cursor_highlight = (MetaZoneHighlightAction)((meta, tile, highlight) =>
        {
            City hovered = tile?.zone?.city;
            if (!Shown(hovered)) return;
            QuantumSpriteLibrary.colorZones(highlight, hovered.zones, highlight.color);
        });
        // 按地块取归属：平滑国界(整图画布)要它才画得出来(见 SmoothBorders.Smoothable)
        asset.tile_get_metaobject = (zone, option) => MetaOf(zone?.city, option);
        asset.tile_get_metaobject_0 = zone => MetaOf(zone?.city, LordMode);
        asset.tile_get_metaobject_1 = zone => MetaOf(zone?.city, ClaimMode);
        asset.tile_get_metaobject_2 = zone => MetaOf(zone?.city, ClaimMode);
        // 原版每帧无条件调用这两个委托，不设会每帧抛空引用
        asset.check_tile_has_meta = (MetaZoneTooltipAction)((zone, meta, option) => Shown(zone?.city));
        asset.check_cursor_tooltip = (zone, meta, option) =>
        {
            City city = zone?.city;
            if (!Shown(city)) return false;
            Tooltip.hideTooltip(city, true, TooltipType);
            Tooltip.show(city, TooltipType, new TooltipData
            {
                city = city, kingdom = city.kingdom, tooltip_scale = 0.7f, is_sim_tooltip = true
            });
            return true;
        };
        asset.click_action_zone = new MetaZoneClickAction((tile, power) =>
        {
            City city = tile?.zone?.city;
            if (!Shown(city)) return false;
#if !EC_SERVER
            UI.Windows.FiefWindow.Open(city);
#endif
            return true;
        });
    }

    // 悬停：封地名(城名 + 伯爵领/采邑)、领主、现主人、宣称
    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        City city = data?.city;
        if (!Shown(city)) return;
        tooltip.clear();
        int state = State(city);
        tooltip.setTitle(WesternTitles.FiefName(city), "fief_tab", StateHex[state]);
        Kingdom lord = WesternTitles.LordOf(city);
        tooltip.addLineText(LM.Get("fief_lord"), lord != null ? lord.GetKingdomName() : LM.Get("fief_vacant"),
            "#F3C34A", pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("fief_owner"), city.kingdom.GetKingdomName(),
            lord != null && lord != city.kingdom ? "#FF6666" : "#F2EEE2", pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get(lord != null && lord != city.kingdom ? "fief_occupied" : "fief_held"),
            string.Format(LM.Get("fief_years"), (int)WesternTitles.OwnerYears(city)), "#D8D2B8", pPercent: false, pLocalize: false);
        float left = WesternTitles.ClaimYearsLeft(city);
        tooltip.addLineText(LM.Get("fief_claim"), left >= 0f && lord != null
                ? string.Format(LM.Get("fief_tip_claim_value"), lord.GetKingdomName(), Mathf.CeilToInt(left))
                : LM.Get("fief_no_claim"),
            left >= 0f ? "#E9A85B" : "#65D66E", pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("fief_layer_click"), "", "#8FA0A8", pPercent: false, pLocalize: false);
    }
}
