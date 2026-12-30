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
//   1 宣称：在领主手里绿；被占、旧领主还有宣称橙(剩的年数越少越淡)；领主之国已亡灰；每城单独描边；
//   2 私兵：城主截留得越多越红，国王直辖的都城、没有私兵的绿；正在私战的紫；不论私兵的(采邑)灰(见 RoyalPower、FiefFeud)。
// 每城一枚铭牌(PlateText)；悬停显示领主、现主人、宣称、城主、私兵，点击打开封地窗口
public static class FiefMap
{
    public const string TooltipType = "empirecraft_city_fief";
    public const int LordMode = 0, ClaimMode = 1, PrivateMode = 2;

    // 在领主手里、宣称还多、宣称过半、宣称将尽、领主已亡；私兵少、私兵半、私兵多、私战中
    private static readonly string[] StateHex =
        { "#3fb24f", "#e8792a", "#f0a85a", "#f3d29a", "#8a8a8a", "#d8c34a", "#e08a35", "#c8402f", "#8c4fc0" };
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

    private static int PrivateState(City city)
    {
        if (!RoyalPower.Applies(city.kingdom)) return 4;
        if (FiefFeud.Opponent(city) != null) return 8;
        float share = RoyalPower.PrivateShare(city);
        return share < 0.05f ? 0 : share < 0.2f ? 5 : share < 0.4f ? 6 : 7;
    }

    private static int StateOf(City city, int mode) => mode == PrivateMode ? PrivateState(city) : State(city);

    private static IMetaObject MetaOf(City city, int mode)
    {
        if (!Shown(city)) return null;
        if (mode != LordMode) return ColorOf(StateOf(city, mode));
        Kingdom lord = WesternTitles.LordOf(city);
        return lord != null ? lord : ColorOf(4);
    }

    private static long Key(City city, int mode)
    {
        if (!Shown(city)) return long.MinValue;
        if (mode != LordMode) return city.getID();
        Kingdom lord = WesternTitles.LordOf(city);
        return lord != null ? lord.getID() : -2L - city.getID();
    }

    private static bool Border(TileZone neighbour, City city, int mode)
    {
        City other = neighbour?.city;
        if (other == city) return false;
        return Key(other, mode) != Key(city, mode);
    }

    #region 铭牌

    private static readonly List<City> _plates = new();
    private static readonly Dictionary<(long city, int mode), string> _texts = new();
    private static float _platesAt = -10f;
    private const float PlateSeconds = 2f;

    public static void ResetWorldState()
    {
        _plates.Clear();
        _texts.Clear();
        _platesAt = -10f;
    }

    // 有封地的城，人多的在前(隔两秒重排一次，文字跟着重写)
    public static List<City> Plates()
    {
        float now = Time.unscaledTime;
        if (now - _platesAt >= PlateSeconds || now < _platesAt)
        {
            ResetWorldState();
            _platesAt = now;
            foreach (City city in World.world.cities.list)
                if (Shown(city)) _plates.Add(city);
            _plates.Sort((a, b) => b.getPopulationPeople().CompareTo(a.getPopulationPeople()));
        }
        _plates.RemoveAll(city => city?.data == null || city.isRekt() || city.kingdom == null || city.kingdom.wild);
        return _plates;
    }

    public static string PlateText(City city, int mode)
    {
        if (_texts.TryGetValue((city.id, mode), out string text)) return text;
        text = city.GetCityName();
        if (mode == ClaimMode)
        {
            float left = WesternTitles.ClaimYearsLeft(city);
            if (left >= 0f) text += " " + string.Format(LM.Get("fief_plate_claim"), WesternTitles.LordOf(city).GetKingdomName(), Mathf.CeilToInt(left));
        }
        else if (mode == PrivateMode)
        {
            if (PrivateText(city) is string troops) text += " " + troops;
            if (FiefFeud.Opponent(city) is City foe) text += " " + string.Format(LM.Get("fief_plate_feud"), foe.GetCityName());
            else if (RoyalPower.SeatOf(city) is City seat && seat != city) text += " " + string.Format(LM.Get("fief_plate_over"), seat.GetCityName());
        }
        else
        {
            PersonView leader = city.LeaderPerson();
            if (city.kingdom.capital == city) leader = city.kingdom.RulerPerson();
            if (leader.Exists) text += " " + leader.Name;
        }
        // 国王在外打仗时，各家应召没有
        if (mode != ClaimMode && FeudalService.Text(city).text is string service) text += " " + service;
        return _texts[(city.id, mode)] = text;
    }

    public static ColorAsset PlateColor(City city, int mode) =>
        mode == LordMode && WesternTitles.LordOf(city) is Kingdom lord ? lord.getColor() : ColorOf(StateOf(city, mode)).getColor();

    public static Sprite PlateIcon(City city, int mode) => SpriteTextureLoader.getSprite(
        mode == PrivateMode && FiefFeud.Opponent(city) != null || mode == ClaimMode && WesternTitles.ClaimYearsLeft(city) >= 0f
            ? "ui/Icons/iconWar" : city.kingdom.capital == city ? "ui/Icons/iconKings" : "ui/icons/godpowers/fief_layer");

    // 私兵：人数与占比；都城归国王自己，不论私兵的国没有
    public static string PrivateText(City city) =>
        !RoyalPower.Applies(city?.kingdom) ? null
        : city == city.kingdom.capital ? LM.Get("fief_royal")
        : string.Format(LM.Get("fief_private_value"), RoyalPower.PrivateTroops(city), Mathf.RoundToInt(RoyalPower.PrivateShare(city) * 100f));

    #endregion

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
        asset.tile_get_metaobject_2 = zone => MetaOf(zone?.city, PrivateMode);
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
            "#E8BC55", pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("fief_owner"), city.kingdom.GetKingdomName(),
            lord != null && lord != city.kingdom ? "#D0604C" : "#E6E0D0", pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get(lord != null && lord != city.kingdom ? "fief_occupied" : "fief_held"),
            string.Format(LM.Get("fief_years"), (int)WesternTitles.OwnerYears(city)), "#D8D2B8", pPercent: false, pLocalize: false);
        float left = WesternTitles.ClaimYearsLeft(city);
        tooltip.addLineText(LM.Get("fief_claim"), left >= 0f && lord != null
                ? string.Format(LM.Get("fief_tip_claim_value"), lord.GetKingdomName(), Mathf.CeilToInt(left))
                : LM.Get("fief_no_claim"),
            left >= 0f ? "#D9934A" : "#7DB86A", pPercent: false, pLocalize: false);
        PersonView leader = city.LeaderPerson();
        if (leader.Exists) tooltip.addLineText(LM.Get("fief_count"), leader.Name, "#E6E0D0", pPercent: false, pLocalize: false);
        if (PrivateText(city) is string troops)
            tooltip.addLineText(LM.Get("fief_private"), troops, StateHex[PrivateState(city)], pPercent: false, pLocalize: false);
        (string service, string serviceHex) = FeudalService.Text(city);
        if (service != null) tooltip.addLineText(LM.Get("fief_service"), service, serviceHex, pPercent: false, pLocalize: false);
        (string serfs, string serfHex) = SerfdomSystem.Text(city);
        if (serfs != null) tooltip.addLineText(LM.Get("serf_label"), serfs, serfHex, pPercent: false, pLocalize: false);
        if (RoyalPower.SeatOf(city) is City seat && seat != city)
            tooltip.addLineText(LM.Get("fief_over"), seat.GetCityName(), "#D0604C", pPercent: false, pLocalize: false);
        if (FiefFeud.Opponent(city) is City foe)
            tooltip.addLineText(LM.Get("fief_feud"), foe.GetCityName(), "#D0604C", pPercent: false, pLocalize: false);
        (string power, string powerHex) = RoyalPower.Text(city.kingdom);
        if (power != null) tooltip.addLineText(LM.Get("royal_power"), power, powerHex, pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("fief_layer_click"), "", "#8D9690", pPercent: false, pLocalize: false);
    }
}
