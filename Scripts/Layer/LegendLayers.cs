using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.Layer;

// 热力类图层(教化、政令、财富、世家)接进平滑国界的整图画布(见 SmoothBorders.Canvas)：每座城归图例上的一档，同档连成一片；
// "按城市边界"那一档每城自成一方，颜色照旧取所在的档。
// 这类图层的深浅就是读数：画布照图例的颜色原样涂，不压暗、不错开明暗、国界往里不加深(见 SmoothBorders.LegendColored)
public static class LegendLayers
{
    private sealed class Entry
    {
        public MetaTypeAsset asset;
        public Func<City, int, IMetaObject> bandOf;
        public int cityOption;
    }

    private static readonly List<Entry> Entries = new();

    // bandOf：这座城在这一档显示模式下归图例上哪一色(没有的不上色)；cityOption：按城市边界画的是第几档
    public static void Smooth(MetaTypeAsset asset, Func<City, int, IMetaObject> bandOf, int cityOption = 1)
    {
        Entries.Add(new Entry { asset = asset, bandOf = bandOf, cityOption = cityOption });

        IMetaObject Band(City city, int option) => RadianceLayers.Shown(city) ? bandOf(city, option) : null;

        IMetaObject Owner(TileZone zone, int option)
        {
            IMetaObject band = Band(zone?.city, option);
            return band != null && option == cityOption ? zone.city : band;
        }

        asset.tile_get_metaobject = (zone, option) => Owner(zone, option);
        asset.tile_get_metaobject_0 = zone => Owner(zone, 0);
        asset.tile_get_metaobject_1 = zone => Owner(zone, 1);
        asset.tile_get_metaobject_2 = zone => Owner(zone, 2);
        // 悬停提亮按归属来：同档连成一片的，悬停哪一档就亮哪一档；按城市边界的只亮这座城
        asset.check_cursor_highlight = (MetaZoneHighlightAction)((meta, tile, highlight) =>
        {
            City hovered = tile?.zone?.city;
            int option = meta.getZoneOptionState();
            IMetaObject band = Band(hovered, option);
            if (band == null || option == cityOption)
            {
                if (RadianceLayers.Shown(hovered)) QuantumSpriteLibrary.colorZones(highlight, hovered.zones, highlight.color);
                return;
            }
            QuantumSpriteLibrary.colorZones(highlight, World.world.cities.Where(city => ReferenceEquals(Band(city, option), band))
                .SelectMany(city => city.zones).ToList(), highlight.color);
        });
    }

    private static Entry Of(MetaTypeAsset asset)
    {
        if (asset == null) return null;
        foreach (Entry entry in Entries)
            if (ReferenceEquals(entry.asset, asset)) return entry;
        return null;
    }

    public static bool Owns(MetaTypeAsset asset) => Of(asset) != null;

    // 平滑国界取色(见 SmoothBorders.SafeColor)：按城市边界画时，城换成它所在那一档的颜色
    public static ColorAsset Tint(IMetaObject meta)
    {
        if (meta is not City city || Of(World.world?.getCachedMapMetaAsset()) is not { } entry) return null;
        int option = entry.asset.getZoneOptionState();
        return option == entry.cityOption && RadianceLayers.Shown(city) ? entry.bandOf(city, option)?.getColor() : null;
    }
}
