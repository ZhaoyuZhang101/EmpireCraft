using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.Layer;

// 世家图层(MetaTypeExtension.Gentry，参考稿 Tasks/ui-mockups/great-house-3，用户 2026-12-13 认可)：大族郡望所在的城按头一家对朝廷的
// 立场上色(亲附绿、中立灰、离心红)，城上挂这一家的牌子；点城、点牌子都打开这一家。没有大族的城不上色。
// 两种显示模式：0 按立场(同色连成一片)；1 按城市边界
public static class GentryMap
{
    public const string TooltipType = "empirecraft_city_gentry";
    private static readonly string[] StanceHex = { "#d8473a", "#98a0a0", "#4fb45a" };
    private static readonly string[] StanceKeys = { "gentry_stance_estranged", "gentry_stance_neutral", "gentry_stance_loyal" };
    private static RadianceMapColor[] _colors;

    // 这座城牌子上的那一家：郡望在此的世家，没有世家的取势力最大的豪族
    public static SpecificClan Leading(City city) => GentrySystem.LeadingIn(city).FirstOrDefault();

    private static int Bucket(SpecificClan clan) => GentrySystem.Stance(clan, GentrySystem.RealmOf(clan)) + 1;

    public static ColorAsset ColorOf(SpecificClan clan) => Colors[Bucket(clan)].getColor();

    private static RadianceMapColor[] Colors =>
        _colors ??= StanceHex.Select((hex, i) => RadianceMapColor.Create(MetaTypeExtension.Gentry, "gentry_" + i, hex)).ToArray();

    private static (string key, RadianceMapColor color) BucketOf(City city)
    {
        if (Leading(city) is not { } clan) return (null, null);
        int bucket = Bucket(clan);
        return (bucket.ToString(), Colors[bucket]);
    }

    public static void Configure(MetaTypeAsset asset)
    {
        RadianceLayers.Configure(asset, BucketOf, TooltipType);
        asset.click_action_zone = new MetaZoneClickAction((tile, power) => Open(tile?.zone?.city));
    }

    // 打开这座城头一家的宗族窗口；没有大族返回假
    public static bool Open(City city)
    {
        if (!RadianceLayers.Shown(city) || Leading(city) is not { } clan) return false;
#if !EC_SERVER
        UI.Windows.SpecificClanWindow.ShowClan(clan);
#endif
        return true;
    }

    // 要挂牌子的城：世家在前，势力大的在前
    public static IEnumerable<(City city, SpecificClan clan)> Plates() => World.world.cities.Where(RadianceLayers.Shown)
        .Select(city => (city, clan: Leading(city))).Where(entry => entry.clan != null)
        .OrderByDescending(entry => entry.clan.gentry).ThenByDescending(entry => GentrySystem.Influence(entry.clan));

    // 悬停：本城各家、等第、立场，和因为他们少收的税、多出的守备
    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        City city = data?.city;
        if (city == null || city.isRekt()) return;
        tooltip.clear();
        tooltip.setTitle(city.GetCityFullName(), "gentry_layer_tooltip", "#FFFFFF");
        List<SpecificClan> clans = GentrySystem.LeadingIn(city);
        if (clans.Count == 0)
        {
            tooltip.addDescription(LM.Get("gentry_layer_none"));
            return;
        }
        foreach (SpecificClan clan in clans.Take(4))
        {
            int bucket = Bucket(clan);
            tooltip.addLineText(GentrySystem.JunWang(clan), GentrySystem.Standing(clan) + " · " + LM.Get(StanceKeys[bucket]), StanceHex[bucket],
                pPercent: false, pLocalize: false);
        }
        foreach ((string label, string value) in GentrySystem.CitySway(city))
            tooltip.addLineText(label, value, "#E8BC55", pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("gentry_layer_click"), "", "#8D9690", pPercent: false, pLocalize: false);
    }
}
