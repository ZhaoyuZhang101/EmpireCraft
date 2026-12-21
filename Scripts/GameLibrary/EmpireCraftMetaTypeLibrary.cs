using System.Collections.Generic;
using System.Linq;
using System.Security.Policy;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GameLibrary;
public static class EmpireCraftMetaTypeLibrary
{
    public static Empire selected_empire; 
    public static EmpireCore selected_empireCore;
    public static KingdomTitle selected_kingdomTitle; 
    public static MetaTypeAsset empire; 
    public static MetaTypeAsset kingdomTitle; 
    public static ZoneCalculator zone_manager => World.world.zone_calculator;

    public static void init()
    {
      AddEmpireMeta();
      AddKingdomTitleMeta();
      AddIdeologyMeta();
      AddNationMeta();
      AddWealthMeta();
      AddEdificationMeta();
      AddGovernanceMeta();
      AddMineralMeta();
      AddCityViewMeta();
      AddTianxiaMeta();
      AddMarketMeta();
      AddFiefMeta();
      AddGentryMeta();
      AddAiRealmMeta();
      AddClassMeta();
      // 原版的同盟图层改成邦交图层(见 Layer/RelationMap.cs)
      EmpireCraft.Scripts.Layer.RelationMap.Configure(AssetManager.meta_type_library.get("alliance"));
      AssetManager.meta_type_library.linkAssets();
    }

    // 理念图层：按各城市的主理念上色，独立于原版宗教；点城市打开理念窗口
    public static MetaTypeAsset ideology;
    public static MetaTypeAsset nation;
    public static MetaTypeAsset wealth;
    public static MetaTypeAsset edification;
    public static MetaTypeAsset governance;
    public static MetaTypeAsset mineral;
    public static MetaTypeAsset cityView;
    public static MetaTypeAsset tianxia;
    public static MetaTypeAsset market;
    public static MetaTypeAsset fief;
    public static MetaTypeAsset gentry;
    public static MetaTypeAsset aiRealm;
    public static MetaTypeAsset socialClass;

    // 天下图层：按天下给城上色(见 Layer/TianxiaMap.cs)
    public static void AddTianxiaMeta()
    {
        var asset = new MetaTypeAsset
        {
            id = "tianxia",
            ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5),
            window_name = nameof(TianxiaWindow),
            power_tab_id = "selected_empire",
            force_zone_when_selected = false,
            set_icon_for_cancel_button = true,
            icon_list = "iconReligionList",
            icon_single_path = "ui/icons/godpowers/tianxia_layer",
            has_dynamic_zones = false,
            reports = new string[0],
            map_mode = MetaTypeExtension.Tianxia,
            option_id = "map_Tianxia_layer",
            power_option_zone_id = "Tianxia_layer"
        };
        asset.window_action_clear = (MetaTypeAction) (() => { });
        asset.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.get_list = (MetaTypeListAction) (() => Enumerable.Empty<NanoObject>());
        asset.has_any = (MetaTypeListHasAction) (() => false);
        asset.get_selected = (MetaSelectedGetter) (() => null);
        asset.set_selected = (MetaSelectedSetter) (_ => { });
        asset.get = (MetaGetter) (_ => null);
        asset.check_unit_has_meta = (MetaCheckUnitWindowAction) (_ => false);
        asset.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (_ => { });
        EmpireCraft.Scripts.Layer.TianxiaMap.Configure(asset);
        tianxia = AssetManager.meta_type_library.add(asset);
    }

    // 城市图层：只显示模拟的城市，不涂国家颜色(见 Layer/CityViewMap.cs)
    public static void AddCityViewMeta()
    {
        var asset = new MetaTypeAsset
        {
            id = "cityview",
            ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5),
            window_name = "IdeologyInfoWindow",
            power_tab_id = "selected_empire",
            force_zone_when_selected = false,
            set_icon_for_cancel_button = true,
            icon_list = "iconReligionList",
            icon_single_path = "ui/icons/godpowers/city_view",
            has_dynamic_zones = false,
            reports = new string[0],
            map_mode = MetaTypeExtension.CityView,
            option_id = "map_CityView_layer",
            power_option_zone_id = "CityView_layer"
        };
        asset.window_action_clear = (MetaTypeAction) (() => { });
        asset.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.get_list = (MetaTypeListAction) (() => Enumerable.Empty<NanoObject>());
        asset.has_any = (MetaTypeListHasAction) (() => false);
        asset.get_selected = (MetaSelectedGetter) (() => null);
        asset.set_selected = (MetaSelectedSetter) (_ => { });
        asset.get = (MetaGetter) (_ => null);
        asset.check_unit_has_meta = (MetaCheckUnitWindowAction) (_ => false);
        asset.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (_ => { });
        EmpireCraft.Scripts.Layer.CityViewMap.Configure(asset);
        cityView = AssetManager.meta_type_library.add(asset);
    }

    // 矿产图层：地块按城描边、有矿藏的城淡淡上色，城上方并排显示矿藏图标(见 Layer/MineralMap.cs)
    public static void AddMineralMeta()
    {
        var asset = new MetaTypeAsset
        {
            id = "mineral",
            ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5),
            window_name = "IdeologyInfoWindow",
            power_tab_id = "selected_empire",
            force_zone_when_selected = false,
            set_icon_for_cancel_button = true,
            icon_list = "iconReligionList",
            icon_single_path = "ui/icons/resources/iconRes_coal",
            has_dynamic_zones = false,
            reports = new string[0],
            map_mode = MetaTypeExtension.Mineral,
            option_id = "map_Mineral_layer",
            power_option_zone_id = "Mineral_layer"
        };
        asset.window_action_clear = (MetaTypeAction) (() => { });
        asset.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.get_list = (MetaTypeListAction) (() => Enumerable.Empty<NanoObject>());
        asset.has_any = (MetaTypeListHasAction) (() => false);
        asset.get_selected = (MetaSelectedGetter) (() => null);
        asset.set_selected = (MetaSelectedSetter) (_ => { });
        asset.get = (MetaGetter) (_ => null);
        asset.check_unit_has_meta = (MetaCheckUnitWindowAction) (_ => false);
        asset.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (_ => { });
        EmpireCraft.Scripts.Layer.MineralMap.Configure(asset);
        mineral = AssetManager.meta_type_library.add(asset);
    }

    // 民族情绪图层：与理念图层一样不开 has_dynamic_zones，地块在 draw_zones 里自己画(见 Layer/NationMap.cs)
    public static void AddNationMeta()
    {
        var asset = new MetaTypeAsset
        {
            id = "nation",
            ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5),
            window_name = "IdeologyInfoWindow",
            power_tab_id = "selected_empire",
            force_zone_when_selected = false,
            set_icon_for_cancel_button = true,
            icon_list = "iconReligionList",
            icon_single_path = "ui/icons/iconNationLayer",
            has_dynamic_zones = false,
            reports = new string[0],
            map_mode = MetaTypeExtension.Nation,
            option_id = "map_Nation_layer",
            power_option_zone_id = "Nation_layer"
        };
        asset.window_action_clear = (MetaTypeAction) (() => { });
        asset.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.get_list = (MetaTypeListAction) (() => Enumerable.Empty<NanoObject>());
        asset.has_any = (MetaTypeListHasAction) (() => false);
        asset.get_selected = (MetaSelectedGetter) (() => null);
        asset.set_selected = (MetaSelectedSetter) (_ => { });
        asset.get = (MetaGetter) (_ => null);
        asset.check_unit_has_meta = (MetaCheckUnitWindowAction) (_ => false);
        asset.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (_ => { });
        EmpireCraft.Scripts.Layer.NationMap.Configure(asset);
        nation = AssetManager.meta_type_library.add(asset);
    }

    // 财富图层：结构与民族情绪图层一致(见 Layer/WealthMap.cs)
    public static void AddWealthMeta()
    {
        var asset = new MetaTypeAsset
        {
            id = "wealth",
            ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5),
            window_name = "IdeologyInfoWindow",
            power_tab_id = "selected_empire",
            force_zone_when_selected = false,
            set_icon_for_cancel_button = true,
            icon_list = "iconReligionList",
            icon_single_path = "ui/icons/godpowers/wealth_layer",
            has_dynamic_zones = false,
            reports = new string[0],
            map_mode = MetaTypeExtension.Wealth,
            option_id = "map_Wealth_layer",
            power_option_zone_id = "Wealth_layer"
        };
        asset.window_action_clear = (MetaTypeAction) (() => { });
        asset.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.get_list = (MetaTypeListAction) (() => Enumerable.Empty<NanoObject>());
        asset.has_any = (MetaTypeListHasAction) (() => false);
        asset.get_selected = (MetaSelectedGetter) (() => null);
        asset.set_selected = (MetaSelectedSetter) (_ => { });
        asset.get = (MetaGetter) (_ => null);
        asset.check_unit_has_meta = (MetaCheckUnitWindowAction) (_ => false);
        asset.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (_ => { });
        EmpireCraft.Scripts.Layer.WealthMap.Configure(asset);
        wealth = AssetManager.meta_type_library.add(asset);
    }

    // 教化图层、政令图层：结构与财富图层一致(见 Layer/RadianceMap.cs)
    private static MetaTypeAsset AddRadianceMeta(string id, string icon, MetaType mode, string name)
    {
        var asset = new MetaTypeAsset
        {
            id = id,
            ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5),
            window_name = "IdeologyInfoWindow",
            power_tab_id = "selected_empire",
            force_zone_when_selected = false,
            set_icon_for_cancel_button = true,
            icon_list = "iconReligionList",
            icon_single_path = icon,
            has_dynamic_zones = false,
            reports = new string[0],
            map_mode = mode,
            option_id = $"map_{name}_layer",
            power_option_zone_id = $"{name}_layer"
        };
        asset.window_action_clear = (MetaTypeAction) (() => { });
        asset.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.get_list = (MetaTypeListAction) (() => Enumerable.Empty<NanoObject>());
        asset.has_any = (MetaTypeListHasAction) (() => false);
        asset.get_selected = (MetaSelectedGetter) (() => null);
        asset.set_selected = (MetaSelectedSetter) (_ => { });
        asset.get = (MetaGetter) (_ => null);
        asset.check_unit_has_meta = (MetaCheckUnitWindowAction) (_ => false);
        asset.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (_ => { });
        return asset;
    }

    public static void AddEdificationMeta()
    {
        MetaTypeAsset asset = AddRadianceMeta("edification", "ui/icons/godpowers/edification_layer", MetaTypeExtension.Edification, "Edification");
        EmpireCraft.Scripts.Layer.EdificationMap.Configure(asset);
        edification = AssetManager.meta_type_library.add(asset);
    }

    // 商品市场图层：结构同教化、政令图层(见 Layer/MarketMap.cs)
    public static void AddMarketMeta()
    {
        MetaTypeAsset asset = AddRadianceMeta("market", "ui/icons/godpowers/market_layer", MetaTypeExtension.Market, "Market");
        EmpireCraft.Scripts.Layer.MarketMap.Configure(asset);
        market = AssetManager.meta_type_library.add(asset);
    }

    // 封地图层(西方伯爵领、周制采邑)：结构同市场图层(见 Layer/FiefMap.cs)
    public static void AddFiefMeta()
    {
        MetaTypeAsset asset = AddRadianceMeta("fief", "ui/icons/godpowers/fief_layer", MetaTypeExtension.Fief, "Fief");
        EmpireCraft.Scripts.Layer.FiefMap.Configure(asset);
        fief = AssetManager.meta_type_library.add(asset);
    }

    // 世家图层：结构同封地图层(见 Layer/GentryMap.cs)
    public static void AddGentryMeta()
    {
        MetaTypeAsset asset = AddRadianceMeta("gentry", "ui/icons/godpowers/gentry_layer", MetaTypeExtension.Gentry, "Gentry");
        EmpireCraft.Scripts.Layer.GentryMap.Configure(asset);
        gentry = AssetManager.meta_type_library.add(asset);
    }

    // AI 势力图层：结构同世家图层(见 Layer/AiRealmMap.cs)
    public static void AddAiRealmMeta()
    {
        MetaTypeAsset asset = AddRadianceMeta("ai_realm", "ui/icons/godpowers/ai_realm_layer", MetaTypeExtension.AiRealm, "AiRealm");
        EmpireCraft.Scripts.Layer.AiRealmMap.Configure(asset);
        aiRealm = AssetManager.meta_type_library.add(asset);
    }

    // 阶级图层：一国一色，谁当家 / 谁最怨(见 Layer/ClassMap.cs)
    public static void AddClassMeta()
    {
        MetaTypeAsset asset = AddRadianceMeta("class", "ui/icons/godpowers/class_layer", MetaTypeExtension.Class, "Class");
        EmpireCraft.Scripts.Layer.ClassMap.Configure(asset);
        socialClass = AssetManager.meta_type_library.add(asset);
    }

    public static void AddGovernanceMeta()
    {
        MetaTypeAsset asset = AddRadianceMeta("governance", "ui/icons/godpowers/governance_layer", MetaTypeExtension.Governance, "Governance");
        EmpireCraft.Scripts.Layer.GovernanceMap.Configure(asset);
        governance = AssetManager.meta_type_library.add(asset);
    }

    public static void AddIdeologyMeta()
    {
        var asset = new MetaTypeAsset
        {
            id = "ideology",
            ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5),
            window_name = "IdeologyInfoWindow",
            power_tab_id = "selected_empire",
            force_zone_when_selected = false,
            set_icon_for_cancel_button = true,
            icon_list = "iconReligionList",
            icon_single_path = "ui/icons/iconBooks",
            // 不能开 has_dynamic_zones：那是原版宗教/文化"流动区块"用的，要配 dynamic_zones 委托。
            // 理念图层自己在 draw_zones 里画，没有这个委托；开着它原版每帧都会调一个空委托，
            // 抛空引用把日志刷爆、游戏卡死(帝国/法理图层也都没开)
            has_dynamic_zones = false,
            reports = new string[0],
            map_mode = MetaTypeExtension.Ideology,
            option_id = "map_Ideology_layer",
            power_option_zone_id = "Ideology_layer"
        };
        asset.window_action_clear = (MetaTypeAction) (() => { });
        asset.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => { });
        asset.get_list = (MetaTypeListAction) (() => Enumerable.Empty<NanoObject>());
        asset.has_any = (MetaTypeListHasAction) (() => false);
        asset.get_selected = (MetaSelectedGetter) (() => null);
        asset.set_selected = (MetaSelectedSetter) (_ => { });
        asset.get = (MetaGetter) (_ => null);
        asset.check_unit_has_meta = (MetaCheckUnitWindowAction) (_ => false);
        asset.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (_ => { });
        EmpireCraftNamePlateLibrary.ConfigureIdeologyMapAsset(asset);
        ideology = AssetManager.meta_type_library.add(asset);
    }

    public static void AddEmpireMeta()
    {
        MetaTypeAsset pAsset13 = new MetaTypeAsset();
        pAsset13.id = "empire";
        pAsset13.ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5);
        pAsset13.window_name = "EmpireWindow";
        pAsset13.power_tab_id = "selected_empire";
        pAsset13.force_zone_when_selected = true;
        pAsset13.set_icon_for_cancel_button = true;
        pAsset13.icon_list = "iconKingdomList";
        pAsset13.icon_single_path = "ui/icons/iconKingdom";
        pAsset13.window_action_clear = (MetaTypeAction) (() => selected_empire = (Empire) null);
        pAsset13.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) =>
        {
	        pHistoryData.kingdom = selected_empire?.CoreKingdom; 
        });
        pAsset13.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => SelectedMetas.selected_kingdom = pHistoryData.kingdom);
        pAsset13.has_dynamic_zones = true;
        pAsset13.dynamic_zone_option = 2;
        pAsset13.reports = new string[4]
        {
          "happy",
          "unhappy",
          "many_children",
          "many_homeless"
        };
        pAsset13.get_list = (MetaTypeListAction) (() => ModClass.EMPIRE_MANAGER == null
            ? Enumerable.Empty<NanoObject>()
            : ModClass.EMPIRE_MANAGER.ToList().Where(e => !e.IsArchived()).Cast<NanoObject>());
        pAsset13.has_any = (MetaTypeListHasAction) (() =>
            ModClass.EMPIRE_MANAGER?.ToList().Any(e => !e.IsArchived()) == true);
        pAsset13.get_selected = (MetaSelectedGetter) (() => (NanoObject) selected_empire);
        pAsset13.set_selected = (MetaSelectedSetter) (pElement => selected_empire = pElement as Empire);
        pAsset13.get = (MetaGetter) (pId => (NanoObject) ModClass.EMPIRE_MANAGER?.get(pId));
        pAsset13.map_mode = MetaTypeExtension.Empire;
        pAsset13.option_id = "map_Empire_layer";
      
        pAsset13.power_option_zone_id = "Empire_layer";
        pAsset13.click_action_zone = new MetaZoneClickAction(inspectEmpire);
        pAsset13.selected_tab_action_meta = new MetaTypeActionAsset(defaultClickActionZone);
        pAsset13.check_unit_has_meta = (MetaCheckUnitWindowAction) (pActor => pActor.isKingdomCiv());
        pAsset13.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (pActor => selected_empire = pActor.kingdom.GetEmpire());
        pAsset13.draw_zones = (MetaZoneDrawAction) (pMetaTypeAsset =>
        {
	        if (World.world == null || ModClass.EMPIRE_MANAGER == null) return;
            Kingdom hoveredKingdom = WildernessTerritory.KingdomAt(World.world.getMouseTilePosCachedFrame()?.zone);
	        switch (pMetaTypeAsset.getZoneOptionState())
	        {
		        case 0:
              // 画到了哪些城(没画到的王国最后按本国颜色补上，见 drawUncoveredKingdoms)；每轮重画复用同一个集合
              var covered = CoveredCities;
              covered.Clear();
              foreach (var kingdom in World.world.kingdoms)
              { 
                if (kingdom.IsInEmpire()) continue;
                covered.UnionWith(kingdom.cities);
                // 帝国核心、成员国的封建附庸画进帝国版图(悬停的那一国显示本国颜色，同成员国)
                if (EmpireMembershipService.MapEmpire(kingdom) is Empire lordEmpire)
                {
                  bool hoveredVassal = hoveredKingdom == kingdom;
                  foreach (City city in kingdom.cities)
                  {
                    foreach (TileZone zone in city.zones)
                    {
                      zone_manager.drawBegin();
                      if (hoveredVassal) drawZoneSelectedEmpireWithKingdomBorder(zone, kingdom);
                      else drawZoneEmpireWithKingdomBorder(zone, lordEmpire);
                      zone_manager.drawEnd(zone);
                    }
                  }
                  continue;
                }
                if (kingdom.HasTakenAlliance())
                {
                  var takenEmpire = kingdom.GetTakenAllianceEmpire();
                  if (takenEmpire != null && !takenEmpire.isRekt() && !takenEmpire.IsArchived())
                  {
                    foreach (City city in kingdom.cities)
                    {
                      foreach (TileZone zone in city.zones)
                      {
                        zone_manager.drawBegin();
                        drawZoneEmpireWithKingdomBorder(zone, takenEmpire);
                        zone_manager.drawEnd(zone);
                      }
                    }
                    continue;
                  }
                }
                // 帝国视图显示同盟时，同盟成员涂同盟的颜色(保留各国边界)；悬停的成员国显示本国颜色
                if (ModClass.EMPIRE_SHOW_ALLIANCE_SWITCH && kingdom.hasAlliance())
                {
                  Alliance alliance = kingdom.getAlliance();
                  Kingdom hovered = hoveredKingdom;
                  foreach (City city in kingdom.cities)
                  {
                    foreach (TileZone zone in city.zones)
                    {
                      zone_manager.drawBegin();
                      if (hovered == kingdom) drawZoneSelectedEmpireWithKingdomBorder(zone, kingdom);
                      else drawZoneAllianceWithKingdomBorder(zone, alliance);
                      zone_manager.drawEnd(zone);
                    }
                  }
                  continue;
                }
                // drawDefaultMeta() traverses every kingdom. Calling it once per
                // independent kingdom made this branch quadratic on large worlds.
                // 按城池归属取国家(不跟着王国图层切到的那一档：第二、三档按人口流动数据取，无小人模式下多为空，独立王国就没了颜色)
                drawForCities(kingdom.meta_type_asset, kingdom.getCities(), ZoneKingdom);
              }
              Kingdom kingdomSelect = hoveredKingdom;
              foreach (var pEmpire in ModClass.EMPIRE_MANAGER)
              {
                  if (pEmpire == null || pEmpire.IsArchived()) continue;
                  foreach (City city in pEmpire.getCities())
                  {
                    // 霸府时局的诸镇各画各的：留给后面按本国颜色补
                    if (EmpireCraft.Scripts.GeneralSystems.HegemonCourt.IsLord(city?.kingdom)) continue;
                    covered.Add(city);
                    if (kingdomSelect == null)
                    {
                      foreach (TileZone zone in city.zones)
                      {
                        zone_manager.drawBegin();
                        drawZoneEmpireWithKingdomBorder(zone, pEmpire);
                        zone_manager.drawEnd(zone);
                      }
                    }
                    else
                    {
                      if (city.kingdom != kingdomSelect)
                      {
                        foreach (TileZone zone in city.zones)
                        {
                          zone_manager.drawBegin();
                          drawZoneEmpireWithKingdomBorder(zone, pEmpire);
                          zone_manager.drawEnd(zone);
                        }
                      }
                      else
                      {
                        foreach (TileZone zone in city.zones)
                        {
                          zone_manager.drawBegin();
                          drawZoneSelectedEmpireWithKingdomBorder(zone, kingdomSelect);
                          zone_manager.drawEnd(zone);
                        }
                      }
                    }
                  }
              }
              drawUncoveredKingdoms(covered);
			        break;
		        case 1:
              var drawn = CoveredCities;
              drawn.Clear();

			        foreach (var pEmpire in ModClass.EMPIRE_MANAGER)
			        {
                if (pEmpire == null || pEmpire.IsArchived()) continue;
                if (pEmpire.CoreKingdom == null || pEmpire.CoreKingdom.HasTakenAlliance()) continue;
                drawEmpireViewCities(pEmpire, pEmpire.getCities());
                drawn.UnionWith(pEmpire.getCities());
                foreach (var kingdom in pEmpire.taken_Kingdoms)
                {
                  if (kingdom == null || kingdom.isRekt() || kingdom.GetTakenAllianceEmpire() != pEmpire) continue;
                  drawEmpireViewCities(pEmpire, kingdom.cities.Where(city => city?.kingdom == kingdom));
                  drawn.UnionWith(kingdom.cities.Where(city => city?.kingdom == kingdom));
                }
			        }
              drawUncoveredKingdoms(drawn);
			        break;
		        case 2:
              drawn = CoveredCities;
              drawn.Clear();
              foreach (var pEmpire in ModClass.EMPIRE_MANAGER)
              {
                if (pEmpire == null || pEmpire.IsArchived()) continue;
                if (pEmpire.CoreKingdom == null || pEmpire.CoreKingdom.HasGivenAlliance()) continue;
                drawEmpireViewCities(pEmpire, pEmpire.getCities());
                drawn.UnionWith(pEmpire.getCities());
                foreach (var kingdom in pEmpire.given_Kingdoms)
                {
                  if (kingdom == null || kingdom.isRekt() || kingdom.GetGivenAllianceEmpire() != pEmpire) continue;
                  drawEmpireViewCities(pEmpire, kingdom.cities.Where(city => city?.kingdom == kingdom));
                  drawn.UnionWith(kingdom.cities.Where(city => city?.kingdom == kingdom));
                }
              }
              drawUncoveredKingdoms(drawn);
			        break;
	        }
        });
        double _last_dynamic_zones_ts = -1L;
        pAsset13.dynamic_zones = (MetaZoneDynamicAction) (() =>
        {
          // 原版的流动区块数据约 5 个世界时间单位就过期(ZoneMetaDataVisualizer.clearOldAndDeadZones)，
          // 之前按"每个游戏月"才统计一次，刚写进去就过期，颜色时有时无、跟不上人口移动。
          // 改成每 1 个时间单位统计一次(原版宗教/文化是每次都统计)。
          if (_last_dynamic_zones_ts > 0 && World.world.getCurWorldTime() >= _last_dynamic_zones_ts &&
              World.world.getCurWorldTime() - _last_dynamic_zones_ts < 1d) return;
          List<Actor> simpleList = World.world.units.getSimpleList();
          double curWorldTime = World.world.getCurWorldTime();
          var empireByCity = new Dictionary<City, Empire>();
          int index = 0;
          for (int count = simpleList.Count; index < count; ++index)
          {
            Actor actor = simpleList[index];
            if (actor.asset.show_on_meta_layer)
            {
              TileZone zone = actor.current_tile.zone;
              if (!actor.hasCity()) continue;
              // 同一座城的人都查同一个帝国，按城市缓存，别每个人都查一遍扩展数据
              if (!empireByCity.TryGetValue(actor.city, out Empire cityEmpire))
                empireByCity[actor.city] = cityEmpire = actor.city.kingdom?.GetEmpire();
              if (cityEmpire != null)
                ZoneMetaDataVisualizer.countMetaZone(zone, (IMetaObject) cityEmpire, curWorldTime);
            }
          }
          _last_dynamic_zones_ts = World.world.getCurWorldTime();
        });
        pAsset13.check_cursor_highlight = (MetaZoneHighlightAction) ((pMetaTypeAsset, pTile, pQAsset) =>
        {
          Color color = pQAsset.color;
          int zoneOption = pMetaTypeAsset.getZoneOptionState();
          IMetaObject target = getEmpireLayerMetaObject(pTile?.zone, zoneOption);
          if (target is Kingdom kingdom)
          {
            highlightKingdomZones(kingdom, pQAsset, color);
            return;
          }
          if (target is Empire targetEmpire)
            highlightEmpireZones(targetEmpire, zoneOption, pQAsset, color);
        });
        pAsset13.tile_get_metaobject = (MetaZoneGetMeta) ((pZone, pZoneOption) =>
        {
          return getEmpireLayerMetaObject(pZone, pZoneOption);
        });
        pAsset13.tile_get_metaobject_0 = (MetaZoneGetMetaSimple) (pZone => getEmpireLayerMetaObject(pZone, 0));
        pAsset13.tile_get_metaobject_1 = (MetaZoneGetMetaSimple) (pZone => getEmpireLayerMetaObject(pZone, 1));
        pAsset13.tile_get_metaobject_2 = (MetaZoneGetMetaSimple) (pZone => getEmpireLayerMetaObject(pZone, 2));
        pAsset13.check_tile_has_meta = (MetaZoneTooltipAction) ((pZone, pAsset, pZoneOption) =>
        {
          IMetaObject metaObject = pAsset.tile_get_metaobject(pZone, pZoneOption);
          if (metaObject is Empire m) return !m.isRekt() && !m.IsArchived();
          if (metaObject is Kingdom k) return !k.isRekt() && !k.isNeutral();
          return false;
        });
        pAsset13.check_cursor_tooltip = (pZone, pAsset, pZoneOption) =>
        {
          IMetaObject metaObject = pAsset.tile_get_metaobject(pZone, pZoneOption);
          if (metaObject == null) return false;
          if (metaObject is Empire hoveredEmpire)
          {
            ShowEmpireCursorTooltip(hoveredEmpire, WildernessTerritory.KingdomAt(pZone), WildernessTerritory.AdministrativeCityAt(pZone));
            return true;
          }
          pAsset.cursor_tooltip_action(metaObject as NanoObject);
          return true;
        };
        pAsset13.cursor_tooltip_action = (MetaTooltipShowAction) (pMeta =>
        {
          if (pMeta is Kingdom pKingdom)
          {
            if (pKingdom.isRekt() || pKingdom.isNeutral()) return;
            MetaType.Kingdom.getAsset().cursor_tooltip_action(pKingdom);
            return;
          }
          if (!(pMeta is Empire pEmpire) || pEmpire.isRekt() || pEmpire.IsArchived()) return;
          string str = "empire";
          Tooltip.hideTooltip((object) pEmpire, true, str);
          Tooltip.show((object) pEmpire, str, new TooltipData()
          {
              kingdom = pEmpire.CoreKingdom,
              tip_description = pEmpire.id.ToString(),
              tooltip_scale = 0.7f,
              is_sim_tooltip = true
          });
        });
        pAsset13.stat_hover = (MetaStatAction) ((pMetaId, pField) =>
        {
          Empire pObject = ModClass.EMPIRE_MANAGER.get(pMetaId);
          if (pObject.isRekt() || pObject.IsArchived())
            return;
          Tooltip.show((object) pField, "empire", new TooltipData()
          {
            kingdom = pObject.CoreKingdom,
            tip_description = pObject.id.ToString()
          });
        });
        pAsset13.stat_click = (MetaStatAction) ((pMetaId, _) =>
        {
          Empire pObject = ModClass.EMPIRE_MANAGER.get(pMetaId);
          if (pObject.isRekt() || pObject.IsArchived())
            return;
          selected_empire = pObject;
          SelectedMetas.selected_kingdom = selected_empire.CoreKingdom;
          ScrollWindow.showWindow(nameof(EmpireWindow));
        });
        empire = AssetManager.meta_type_library.add(pAsset13);
    }    
    public static void AddKingdomTitleMeta()
    {
      MetaTypeAsset pAsset13 = new MetaTypeAsset();
        pAsset13.id = "kingdomTitle";
        pAsset13.ranks = MetaTypeLibrary.generateExponentialRanks(100.0, 1.5);
        pAsset13.window_name = "KingdomTitleWindow";
        pAsset13.power_tab_id = "selected_kingdomTitle";
        pAsset13.force_zone_when_selected = true;
        pAsset13.set_icon_for_cancel_button = true;
        pAsset13.icon_list = "iconKingdomList";
        pAsset13.icon_single_path = "ui/icons/iconKingdom";
        pAsset13.window_action_clear = (MetaTypeAction) (() => selected_kingdomTitle = (KingdomTitle) null);
        pAsset13.window_history_action_update = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) =>
        {
	        pHistoryData.city = selected_kingdomTitle?.title_capital; 
        });
        pAsset13.window_history_action_restore = (MetaTypeHistoryAction) ((ref WindowHistoryData pHistoryData) => SelectedMetas.selected_city = pHistoryData.city);
        pAsset13.has_dynamic_zones = true;
        pAsset13.dynamic_zone_option = 2;
        pAsset13.reports = new string[4]
        {
          "happy",
          "unhappy",
          "many_children",
          "many_homeless"
        };
        pAsset13.get_list = (MetaTypeListAction) (() => (IEnumerable<NanoObject>) ModClass.KINGDOM_TITLE_MANAGER);
        pAsset13.has_any = (MetaTypeListHasAction) (() => ModClass.KINGDOM_TITLE_MANAGER.hasAny());
        pAsset13.get_selected = (MetaSelectedGetter) (() => (NanoObject) selected_kingdomTitle);
        pAsset13.set_selected = (MetaSelectedSetter) (pElement => selected_kingdomTitle = pElement as KingdomTitle);
        pAsset13.get = (MetaGetter) (pId => (NanoObject) ModClass.KINGDOM_TITLE_MANAGER.get(pId));
        pAsset13.map_mode = MetaTypeExtension.KingdomTitle;
        pAsset13.option_id = "map_KingdomTitle_layer";
        pAsset13.power_option_zone_id = "KingdomTitle_layer";
        pAsset13.click_action_zone = new MetaZoneClickAction(inspectEmpireCoreOrKingdomTitle);
        pAsset13.selected_tab_action_meta = new MetaTypeActionAsset(defaultClickActionZone);
        pAsset13.check_unit_has_meta = (MetaCheckUnitWindowAction) (pActor => pActor.isKingdomCiv());
        pAsset13.set_unit_set_meta_for_meta_for_window = (MetaUnitSetMetaForWindow) (pActor => selected_kingdomTitle = pActor.city.GetTitle());
        pAsset13.draw_zones = (MetaZoneDrawAction) (pMetaTypeAsset =>
        {
	        switch (pMetaTypeAsset.getZoneOptionState())
	        {
		        case 0:
              foreach (var city in World.world.cities)
              { 
                if (city.hasTitle()) continue;
                // Only this untitled city needs its vanilla color. The old call
                // redrew every city in the world for every untitled city.
                drawZonesForMeta(city.meta_type_asset, city.zones,
                  getZoneDelegate(city.meta_type_asset));
              }
			        drawDefaultMeta(pMetaTypeAsset);
              drawForCities(pMetaTypeAsset, WildKingdomsManager.neutral.getCities(), getZoneDelegate(pMetaTypeAsset));
			        break;
		        case 1:
			        foreach (var kt in ModClass.KINGDOM_TITLE_MANAGER)
			        {
				        foreach (City city in kt.getCities())
				        {
					        foreach (TileZone zone in city.zones)
					        {
						        zone_manager.drawBegin();
						        drawZoneKingdomTitleWithCityBorder(zone, 1);
						        zone_manager.drawEnd(zone);
					        }
				        }
			        }
			        break;
		        case 2:
			        drawDefaultFluid(pMetaTypeAsset);
			        break;
	        }
        });
        double _last_dynamic_zones_ts = -1L;
        pAsset13.dynamic_zones = (MetaZoneDynamicAction) (() =>
        {
          // 原版的流动区块数据约 5 个世界时间单位就过期(ZoneMetaDataVisualizer.clearOldAndDeadZones)，
          // 之前按"每个游戏月"才统计一次，刚写进去就过期，颜色时有时无、跟不上人口移动。
          // 改成每 1 个时间单位统计一次(原版宗教/文化是每次都统计)。
          if (_last_dynamic_zones_ts > 0 && World.world.getCurWorldTime() >= _last_dynamic_zones_ts &&
              World.world.getCurWorldTime() - _last_dynamic_zones_ts < 1d) return;
          List<Actor> simpleList = World.world.units.getSimpleList();
          double curWorldTime = World.world.getCurWorldTime();
          var titleByCity = new Dictionary<City, KingdomTitle>();
          int index = 0;
          for (int count = simpleList.Count; index < count; ++index)
          {
            Actor actor = simpleList[index];
            if (actor.asset.show_on_meta_layer)
            {
              TileZone zone = actor.current_tile.zone;
              if (!actor.hasCity()) continue;
              if (!titleByCity.TryGetValue(actor.city, out KingdomTitle cityTitle))
                titleByCity[actor.city] = cityTitle = actor.city.hasTitle() ? actor.city.GetTitle() : null;
              if (cityTitle != null)
                ZoneMetaDataVisualizer.countMetaZone(zone, (IMetaObject) cityTitle, curWorldTime);
            }
          }
          _last_dynamic_zones_ts = curWorldTime;
        });
        pAsset13.check_cursor_highlight = (MetaZoneHighlightAction) ((pMetaTypeAsset, pTile, pQAsset) =>
        {
          Color color = pQAsset.color;
          if (pMetaTypeAsset.getZoneOptionState() is 0 or 1)
          {
            City city11 = pTile.zone.city;
            if (city11.isRekt())
              return;
            if (pMetaTypeAsset.getZoneOptionState() == 0)
            {
              EmpireCore core = getTitleLayerEmpireCore(pTile.zone);
              if (core != null)
              {
                foreach (City city12 in EmpireCoreManager.GetCities(core))
                  QuantumSpriteLibrary.colorZones(pQAsset, city12.zones, color);
                return;
              }
            }
            if (!city11.hasTitle())
              return;
            foreach (City city12 in EmpireCraft.Scripts.GeneralSystems.DeJureShareSystem.AllCities(city11.GetTitle()))
              QuantumSpriteLibrary.colorZones(pQAsset, city12.zones, color);
          }
          else
            highlightDefault(pTile, pQAsset, color);
        });
        pAsset13.tile_get_metaobject = (MetaZoneGetMeta) ((pZone, pZoneOption) =>
        {
          City cityOnZone = pZone.city;
          if (cityOnZone==null)
            return null;
          // 帝国法理那一档按帝国法理取(平滑国界照它着色)：以前不分档都给王国法理，帝国法理视图画成了王国法理的颜色
          if (pZoneOption == 0) return getKingdomTitleLayerMeta0(pZone);
          return cityOnZone.hasTitle() ? cityOnZone.GetTitle(): null;
        });
        pAsset13.tile_get_metaobject_0 = (MetaZoneGetMetaSimple) (pZone =>
        {
          return getKingdomTitleLayerMeta0(pZone);
        });
        pAsset13.tile_get_metaobject_1 = (MetaZoneGetMetaSimple) (pZone => ZoneMetaDataVisualizer.getZoneMetaData(pZone).meta_object);
        pAsset13.tile_get_metaobject_2 = (MetaZoneGetMetaSimple) (pZone => ZoneMetaDataVisualizer.getZoneMetaData(pZone).meta_object);
        pAsset13.check_tile_has_meta = (MetaZoneTooltipAction) ((pZone, pAsset, pZoneOption) =>
        {
          IMetaObject metaObject = pAsset.tile_get_metaobject(pZone, pZoneOption);
          if (metaObject is DeJureCoreColor) return true;
          Empire empireMeta = metaObject as Empire;
          if (empireMeta != null) return !empireMeta.isRekt() && !empireMeta.IsArchived();
          KingdomTitle kt = metaObject as KingdomTitle;
          if (kt == null) return false;
          return !kt.isRekt();
        });
        pAsset13.check_cursor_tooltip = (pZone, pAsset, pZoneOption) =>
        {
          if (pZoneOption == 0)
          {
            EmpireCore core = getTitleLayerEmpireCore(pZone);
            if (core != null)
            {
              Tooltip.hideTooltip((object) pZone.city, true, "empireCore");
              Tooltip.show((object) pZone.city, "empireCore", new TooltipData()
              {
                city = pZone?.city,
                tooltip_scale = 0.7f,
                is_sim_tooltip = true
              });
              return true;
            }
          }
          return checkCursorTooltipDefault(pZone, pAsset, pZoneOption);
        };
        pAsset13.cursor_tooltip_action = (MetaTooltipShowAction) (pMeta =>
        {
          // 帝国法理的着色对象：悬停提示走 check_cursor_tooltip 的帝国法理提示，这里不再另弹
          if (pMeta is DeJureCoreColor) return;
          if (pMeta is Empire empireMeta)
          {
            if (empireMeta.isRekt() || empireMeta.IsArchived())
              return;
            string empireStr = "empire";
            Tooltip.hideTooltip((object) empireMeta, true, empireStr);
            Tooltip.show((object) empireMeta, empireStr, new TooltipData()
            {
              kingdom = empireMeta.CoreKingdom,
              tooltip_scale = 0.7f,
              is_sim_tooltip = true
            });
            return;
          }
          KingdomTitle kingdomTitle = pMeta as KingdomTitle;
          if (kingdomTitle.isRekt())
            return;
          string str = "kingdomTitle";
          Tooltip.hideTooltip((object) kingdomTitle, true, str);
          Tooltip.show((object) kingdomTitle, str, new TooltipData()
          {
            city = kingdomTitle.title_capital,
            tooltip_scale = 0.7f,
            is_sim_tooltip = true
          });
        });
        pAsset13.stat_hover = (MetaStatAction) ((pMetaId, pField) =>
        {
          Empire empireMeta = ModClass.EMPIRE_MANAGER.get(pMetaId);
          if (empireMeta != null && !empireMeta.isRekt() && !empireMeta.IsArchived())
          {
            Tooltip.show((object) pField, "empire", new TooltipData()
            {
              kingdom = empireMeta.CoreKingdom
            });
            return;
          }
          KingdomTitle pObject = ModClass.KINGDOM_TITLE_MANAGER.get(pMetaId);
          if (pObject == null || pObject.isRekt())
            return;
          Tooltip.show((object) pField, "kingdomTitle", new TooltipData()
          {
            city = pObject.title_capital
          });
        });
        pAsset13.stat_click = (MetaStatAction) ((pMetaId, _) =>
        {
          Empire empireMeta = ModClass.EMPIRE_MANAGER.get(pMetaId);
          if (empireMeta != null && !empireMeta.isRekt() && !empireMeta.IsArchived())
          {
            selected_empire = empireMeta;
            ScrollWindow.showWindow(nameof(EmpireWindow));
            return;
          }
          KingdomTitle pObject = ModClass.KINGDOM_TITLE_MANAGER.get(pMetaId);
          if (pObject == null || pObject.isRekt())
            return;
          selected_kingdomTitle = pObject;
          ScrollWindow.showWindow(nameof(KingdomTitleWindow));
        });
        kingdomTitle = AssetManager.meta_type_library.add(pAsset13);
    }
    public static void defaultClickActionZone(MetaTypeAsset pMetaTypeAsset)
    {
	    switch (pMetaTypeAsset.map_mode)
	    {
		    case MetaTypeExtension.Empire:
          SelectedMetas.selected_kingdom = selected_empire.CoreKingdom;
			    ScrollWindow.showWindow(nameof(EmpireWindow));
			    break;
		    case MetaTypeExtension.KingdomTitle:
			    ScrollWindow.showWindow(nameof(KingdomTitleWindow));
			    break;
	    }
    }  
    public static void drawDefaultFluid(MetaTypeAsset pMetaTypeAsset)
    {
        foreach (ZoneMetaData pData in ZoneMetaDataVisualizer.zone_data_dict.Values)
        {
            if (pData.meta_object != null && pData.meta_object.isAlive())
            {
                zone_manager.drawBegin();
                zone_manager.drawGenericFluid(pData, pMetaTypeAsset);
                zone_manager.drawEnd(pData.zone);
            }
        }
    }
    public static bool inspectEmpire(WorldTile pTile = null, string pPower = null)
    {
      if (pTile?.zone == null) return false;
      IMetaObject target = getEmpireLayerMetaObject(pTile.zone, empire.getZoneOptionState());
      if (target is Kingdom kingdom)
      {
        if (kingdom.isRekt() || kingdom.isNeutral()) return false;
#if !EC_SERVER
        // 竖屏先出国牌，再点一次才开窗口
        if (EmpireCraft.Scripts.UI.Shell.NationPlate.Take(kingdom)) return true;
#endif
        // 不属于帝国、也没被帝国覆盖的国家：打开国情窗口(实力、经济、科技、战事)，原版王国界面从那里再进
        KingdomOverviewWindow.Open(kingdom);
        return true;
      }
      if (!(target is Empire pEmpire) || pEmpire.isRekt() || pEmpire.IsArchived()) return false;
#if !EC_SERVER
      if (EmpireCraft.Scripts.UI.Shell.NationPlate.Take(pEmpire)) return true;
#endif
      pEmpire.SelectAndInspect();
      return true;
    }

    // 帝国图层上这国显示为自己(不属于帝国、也没被帝国覆盖)：点它打开国情窗口(见 KingdomOverviewPatch)
    public static bool ShowsAsKingdom(Kingdom kingdom)
    {
      if (kingdom?.data == null || kingdom.isRekt()) return false;
      City city = kingdom.capital ?? kingdom.cities?.FirstOrDefault();
      TileZone zone = city?.zones?.FirstOrDefault();
      return zone != null && getEmpireLayerMetaObject(zone, empire.getZoneOptionState()) == kingdom;
    }

    private static IMetaObject getEmpireLayerMetaObject(TileZone pZone, int pZoneOption)
    {
      Kingdom kingdom = pZone?.city?.kingdom;
      if (kingdom == null || kingdom.isRekt() || kingdom.isNeutral()) return null;

      if (pZoneOption == 0)
      {
        // 成员国、连同核心与成员国的封建附庸都算帝国(见 EmpireMembershipService.MapEmpire)
        return (IMetaObject)EmpireMembershipService.MapEmpire(kingdom) ?? kingdom;
      }

      Empire relatedEmpire = null;
      if (pZoneOption == 1)
      {
        relatedEmpire = kingdom.HasTakenAlliance()
          ? kingdom.GetTakenAllianceEmpire()
          : kingdom.IsInEmpire() ? kingdom.GetEmpire() : null;
      }
      else if (pZoneOption == 2)
      {
        if (kingdom.HasGivenAlliance())
        {
          relatedEmpire = kingdom.GetGivenAllianceEmpire();
        }
        else if (kingdom.IsInEmpire())
        {
          Empire ownEmpire = kingdom.GetEmpire();
          relatedEmpire = ownEmpire?.CoreKingdom?.HasGivenAlliance() == true
            ? ownEmpire.CoreKingdom.GetGivenAllianceEmpire()
            : ownEmpire;
        }
      }

      return relatedEmpire != null && !relatedEmpire.isRekt() && !relatedEmpire.IsArchived()
        ? relatedEmpire
        : kingdom;
    }

    private static void ShowEmpireCursorTooltip(Empire empireMeta, Kingdom hoveredKingdom, City hoveredCity)
    {
      if (empireMeta == null || empireMeta.isRekt() || empireMeta.IsArchived()) return;
      Kingdom tooltipKingdom = hoveredKingdom != null && !hoveredKingdom.isRekt()
        ? hoveredKingdom
        : empireMeta.CoreKingdom;
      if (tooltipKingdom == null) return;

      object tooltipOwner = hoveredCity != null ? (object)hoveredCity : empireMeta;
      const string tooltipType = "empire";
      Tooltip.hideTooltip(tooltipOwner, true, tooltipType);
      Tooltip.show(tooltipOwner, tooltipType, new TooltipData
      {
        kingdom = tooltipKingdom,
        tip_description = empireMeta.id.ToString(),
        tooltip_scale = 0.7f,
        is_sim_tooltip = true
      });
    }

    private static void highlightKingdomZones(Kingdom kingdom, QuantumSpriteAsset pQAsset, Color color)
    {
      if (kingdom?.cities == null) return;
      foreach (City city in kingdom.cities)
      {
        if (city == null || city.isRekt() || city.kingdom != kingdom) continue;
        QuantumSpriteLibrary.colorZones(pQAsset, city.zones, color);
      }
    }

    private static void highlightEmpireZones(Empire empire, int pZoneOption, QuantumSpriteAsset pQAsset, Color color)
    {
      if (empire == null || empire.isRekt() || empire.IsArchived()) return;
      foreach (City city in empire.AllCities())
      {
        if (city == null || city.isRekt()) continue;
        QuantumSpriteLibrary.colorZones(pQAsset, city.zones, color);
      }

      if (pZoneOption == 0)
        foreach (Kingdom vassal in EmpireMembershipService.MapVassals(empire))
          highlightKingdomZones(vassal, pQAsset, color);

      List<Kingdom> associatedKingdoms = pZoneOption == 1
        ? empire.taken_Kingdoms
        : pZoneOption == 2 ? empire.given_Kingdoms : null;
      if (associatedKingdoms == null) return;
      foreach (Kingdom kingdom in associatedKingdoms)
      {
        if (kingdom == null || pZoneOption == 1 && kingdom.GetTakenAllianceEmpire() != empire ||
            pZoneOption == 2 && kingdom.GetGivenAllianceEmpire() != empire) continue;
        highlightKingdomZones(kingdom, pQAsset, color);
      }
    }

    private static void drawEmpireViewCities(Empire empire, IEnumerable<City> cities)
    {
      if (empire == null || cities == null) return;
      foreach (City city in cities)
      {
        if (city == null || city.isRekt()) continue;
        foreach (TileZone zone in city.zones)
        {
          if (zone?.city != city) continue;
          zone_manager.drawBegin();
          drawZoneEmpireWithKingdomBorder(zone, empire);
          zone_manager.drawEnd(zone);
        }
      }
    }

    public static bool inspectKingdomTitle(WorldTile pTile = null, string pPower = null)
    {
      if (pTile == null)
        return false;
      if (!pTile.hasCity()) return false;
      if (!pTile.zone_city.hasTitle()) return false;
      if (pTile.zone_city.GetTitle().isRekt()) return false;
      KingdomTitle kt = pTile.zone_city.GetTitle();
      selected_kingdomTitle = kt;
      ScrollWindow.showWindow(nameof(KingdomTitleWindow));
      return true;
    }
    public static bool inspectEmpireCoreOrKingdomTitle(WorldTile pTile = null, string pPower = null)
    {
      if (pTile?.zone == null) return false;
      if (kingdomTitle.getZoneOptionState() != 0)
      {
        return inspectKingdomTitle(pTile, pPower);
      }
      EmpireCore core = getTitleLayerEmpireCore(pTile.zone);
      if (core != null)
      {
        return inspectEmpireCore(pTile, pPower);
      }
      return inspectKingdomTitle(pTile, pPower);
    }

    public static bool inspectEmpireCore(WorldTile pTile = null, string pPower = null)
    {
      if (pTile?.zone == null) return false;
      EmpireCore core = getTitleLayerEmpireCore(pTile.zone);
      if (core == null) return false;
      selected_empireCore = core;
      ScrollWindow.showWindow(nameof(EmpireCoreWindow));
      return true;
    }
    public static void highlightDefault(WorldTile pTile, QuantumSpriteAsset pQAsset, Color pColorAnimated)
    {
      ZoneMetaData zoneMetaData = ZoneMetaDataVisualizer.getZoneMetaData(pTile.zone);
      if (zoneMetaData.meta_object == null || !zoneMetaData.meta_object.isAlive())
        return;
      using (ListPool<TileZone> zonesWithMeta = ZoneMetaDataVisualizer.getZonesWithMeta(zoneMetaData.meta_object))
        QuantumSpriteLibrary.colorZones(pQAsset, zonesWithMeta, pColorAnimated);
    }
    // 帝国图层上没被哪个帝国(或同盟视图)画到的王国，按本国颜色补画：同盟视图本来只画帝国与同盟，
    // 独立王国是空的(纯净地图下色块不透明，那里露出底下的地图)
    // 每轮按这一轮实际画到的城算(只是逐国逐城查一遍集合，不分配)：以前名单一秒一算，国家刚并入帝国的那一秒里
    // 它的城帝国画一遍、这里按本国又画一遍(两种颜色每轮来回重画，最后落在本国颜色上)；刚离开帝国的那一秒里
    // 哪边都不画，地块被原版当成没人要清掉，露一下空白再重画，也不翻牌
    // 帝国图层这一轮画到了哪些城(draw_zones 每轮重画都用，不每轮新建)
    private static readonly HashSet<City> CoveredCities = new();

    private static void drawUncoveredKingdoms(HashSet<City> covered)
    {
      using var timing = FrameProfiler.Measure("帝国图层·补画王国");
      foreach (Kingdom kingdom in World.world.kingdoms)
      {
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.isNeutral() || kingdom.cities == null) continue;
        foreach (City city in kingdom.cities)
        {
          if (city?.data == null || city.isRekt() || city.kingdom != kingdom || covered.Contains(city)) continue;
          drawZonesForMeta(city.meta_type_asset, city.zones, ZoneKingdom);
        }
      }
    }

    // 地块所属城池的国家
    private static readonly MetaZoneGetMetaSimple ZoneKingdom = zone => zone?.city?.kingdom;

    public static void drawDefaultMeta(MetaTypeAsset pMetaTypeAsset)
    {
      MetaZoneGetMetaSimple zoneDelegate = getZoneDelegate(pMetaTypeAsset);
      foreach (Kingdom kingdom in (CoreSystemManager<Kingdom, KingdomData>) World.world.kingdoms)
        drawForCities(pMetaTypeAsset, kingdom.getCities(), zoneDelegate);
    }

    private static IMetaObject getKingdomTitleLayerMeta0(TileZone pZone)
    {
      City city = pZone?.city;
      if (city == null) return null;
      KingdomTitle title = city.GetTitle();
      // 帝国法理一片一个着色对象(有没有帝国都一样)，用帝国法理自己那套纹章色(见 DeJureMap)：
      // 以前有帝国取帝国的颜色(就是国家图层的颜色)、没帝国取代表它的王国法理的颜色，三层看不出分别
      EmpireCore core = DeJureMap.CoreOf(city);
      if (core != null) return DeJureMap.CoreMeta(core) ?? (IMetaObject) title;
      return title;
    }

    private static EmpireCore getTitleLayerEmpireCore(TileZone pZone)
    {
      City city = pZone?.city;
      if (city == null) return null;
      KingdomTitle title = city.GetTitle();
      EmpireCore core = city.GetEmpireCore();
      if (core == null || title == null) return null;
      return EmpireCoreManager.ContainsTitle(core, title) ? core : null;
    }

    public static void drawForCities(
      MetaTypeAsset pMetaTypeAsset,
      IEnumerable<City> pListCities,
      MetaZoneGetMetaSimple pZoneGetDelegate)
    {
      foreach (City pListCity in pListCities)
        drawZonesForMeta(pListCity.meta_type_asset, pListCity.zones, pZoneGetDelegate);
    }  

    public static void drawForKingdoms(
      MetaTypeAsset pMetaTypeAsset,
      IEnumerable<Kingdom> pListKingdoms,
      MetaZoneGetMetaSimple pZoneGetDelegate)
    {
      foreach (Kingdom pListKingdom in pListKingdoms)
        foreach (City pListCity in pListKingdom.cities.ToList())
          drawZonesForMeta(pListKingdom.meta_type_asset, pListCity.zones, pZoneGetDelegate);
    }  
    public static void drawZonesForMeta(
      MetaTypeAsset pMetaTypeAsset,
      List<TileZone> pZones,
      MetaZoneGetMetaSimple pZoneGetDelegate)
    {
      foreach (TileZone pZone in pZones)
      {
        zone_manager.drawBegin();
        zone_manager.drawZoneMeta(pZone, pMetaTypeAsset, pZoneGetDelegate);
        zone_manager.drawEnd(pZone);
      }
    }
    public static MetaZoneGetMetaSimple getZoneDelegate(MetaTypeAsset pMetaTypeAsset)
    {
      switch (pMetaTypeAsset.getZoneOptionState())
      {
        case 0:
          return pMetaTypeAsset.tile_get_metaobject_0;
        case 1:
          return pMetaTypeAsset.tile_get_metaobject_1;
        case 2:
          return pMetaTypeAsset.tile_get_metaobject_2;
        default:
          return pMetaTypeAsset.tile_get_metaobject_2;
      }
    }
    public static bool checkCursorTooltipDefault(TileZone pTile, MetaTypeAsset pAsset, int pZoneOption)
    {
      IMetaObject pType = pAsset.tile_get_metaobject(pTile, pZoneOption);
      if (pType == null)
        return false;
      pAsset.cursor_tooltip_action(pType as NanoObject);
      return true;
    }
    
    public static void drawZoneEmpire(TileZone pZone, int pZoneOption = 0)
    {
      Empire empireOnZone = getEmpireOnZone(pZone);
      if (empireOnZone == null)
      {
        ((Kingdom) pZone.getKingdomOnZone(0)).EmpireLeave();
        return;
      };
      bool pUp = isBorderColor_empire(pZone.zone_up, empireOnZone, pZoneOption);
      bool pDown = isBorderColor_empire(pZone.zone_down, empireOnZone, pZoneOption);
      bool pLeft = isBorderColor_empire(pZone.zone_left, empireOnZone, pZoneOption);
      bool pRight = isBorderColor_empire(pZone.zone_right, empireOnZone, pZoneOption);
      zone_manager.drawZoneMeta(empireOnZone, pZone, pUp, pDown, pLeft, pRight, empireOnZone.data, empire);
    }
    public static Empire getEmpireOnZone(TileZone pZone)
    {
      Kingdom kingdom = pZone.city?.kingdom;
      if (kingdom == null) return null;
      if (kingdom.IsInEmpire()) return kingdom.GetEmpire();
      if (kingdom.HasTakenAlliance()) return kingdom.GetTakenAllianceEmpire();
	    return null;
    } 
    public static bool isBorderColor_empire(
        TileZone pZone,
        Empire pEmpire,
        int pZoneOption,
        bool pCheckFriendly = false)
    {
        if (pZone == null)
          return true;
        NanoObject empireOnZone = (NanoObject) getEmpireOnZone(pZone);
        return empireOnZone == null || empireOnZone != pEmpire;
    }
    
    public static void drawZoneKingdomTitleWithCityBorder(TileZone pZone, int pZoneOption = 0)
    { 
	      City cityOnZone = pZone.city;
        bool pUp = zone_manager.isBorderColor_cities(pZone.zone_up, cityOnZone);
        bool pDown = zone_manager.isBorderColor_cities(pZone.zone_down, cityOnZone);
        bool pLeft = zone_manager.isBorderColor_cities(pZone.zone_left, cityOnZone);
        bool pRight = zone_manager.isBorderColor_cities(pZone.zone_right, cityOnZone);
        KingdomTitle kt = cityOnZone.GetTitle();
        zone_manager.drawZoneMeta(kt, pZone, pUp, pDown, pLeft, pRight, kt.data, kingdomTitle);
    }
    
    public static void drawZoneEmpireWithKingdomBorder(TileZone pZone, Empire pEmpire)
    {
        Kingdom kingdomOnZone = pZone?.city?.kingdom;
        if (kingdomOnZone == null) return;
        bool pUp = isBorderColor_empire_kingdoms(pZone.zone_up, kingdomOnZone);
        bool pDown = isBorderColor_empire_kingdoms(pZone.zone_down, kingdomOnZone);
        bool pLeft = isBorderColor_empire_kingdoms(pZone.zone_left, kingdomOnZone);
        bool pRight = isBorderColor_empire_kingdoms(pZone.zone_right, kingdomOnZone);
        zone_manager.drawZoneMeta(pEmpire, pZone, pUp, pDown, pLeft, pRight, pEmpire.data, empire);
    }
    
    public static void drawZoneAllianceWithKingdomBorder(TileZone pZone, Alliance pAlliance)
    {
        Kingdom kingdomOnZone = pZone?.city?.kingdom;
        if (kingdomOnZone == null || pAlliance == null) return;
        bool pUp = isBorderColor_empire_kingdoms(pZone.zone_up, kingdomOnZone);
        bool pDown = isBorderColor_empire_kingdoms(pZone.zone_down, kingdomOnZone);
        bool pLeft = isBorderColor_empire_kingdoms(pZone.zone_left, kingdomOnZone);
        bool pRight = isBorderColor_empire_kingdoms(pZone.zone_right, kingdomOnZone);
        zone_manager.drawZoneMeta(pAlliance, pZone, pUp, pDown, pLeft, pRight, pAlliance.data, empire);
    }

    public static void drawZoneSelectedEmpireWithKingdomBorder(TileZone pZone, Kingdom pKingdom)
    {
        Kingdom kingdomOnZone = pZone?.city?.kingdom;
        if (kingdomOnZone == null) return;
        bool pUp = isBorderColor_empire_kingdoms(pZone.zone_up, kingdomOnZone);
        bool pDown = isBorderColor_empire_kingdoms(pZone.zone_down, kingdomOnZone);
        bool pLeft = isBorderColor_empire_kingdoms(pZone.zone_left, kingdomOnZone);
        bool pRight = isBorderColor_empire_kingdoms(pZone.zone_right, kingdomOnZone);
        zone_manager.drawZoneMeta(pKingdom, pZone, pUp, pDown, pLeft, pRight, pKingdom.data, empire);
    }
    
    
    public static bool isBorderColor_empire_kingdoms(
      TileZone pZone,
      Kingdom pKingdom)
    {
      if (pZone == null)
        return true;
      Kingdom kingdomOnZone = pZone.city?.kingdom;
      return kingdomOnZone == null || kingdomOnZone != pKingdom;
    }
}
