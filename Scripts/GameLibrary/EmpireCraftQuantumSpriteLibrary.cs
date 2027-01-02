using System.Collections;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.GameLibrary;

public static class EmpireCraftQuantumSpriteLibrary
{
    public static Sprite _LvLing_emperor_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_normal");
    public static Sprite _LvLing_emperor_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_angry");
    public static Sprite _LvLing_emperor_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_surprised");
    public static Sprite _LvLing_emperor_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_happy");
    public static Sprite _LvLing_emperor_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_sad");

    public static Sprite _LvLing_officer_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_officer_normal");
    public static Sprite _LvLing_officer_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_officer_angry");
    public static Sprite _LvLing_officer_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_officer_surprised");
    public static Sprite _LvLing_officer_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_officer_happy");
    public static Sprite _LvLing_officer_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_officer_sad");

    public static Sprite _LvLing_jiedushi_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_normal");
    public static Sprite _LvLing_jiedushi_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_angry");
    public static Sprite _LvLing_jiedushi_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_surprised");
    public static Sprite _LvLing_jiedushi_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_happy");
    public static Sprite _LvLing_jiedushi_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_sad");

    public static Sprite _LvLing_king_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_normal");
    public static Sprite _LvLing_king_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_angry");
    public static Sprite _LvLing_king_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_surprised");
    public static Sprite _LvLing_king_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_happy");
    public static Sprite _LvLing_king_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_sad");

    public static Sprite _Feudalism_Western_emperor_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/minimap_king_normal");
    public static Sprite _Feudalism_Western_emperor_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/minimap_king_angry");
    public static Sprite _Feudalism_Western_emperor_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/minimap_king_surprised");
    public static Sprite _Feudalism_Western_emperor_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/minimap_king_happy");
    public static Sprite _Feudalism_Western_emperor_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/minimap_king_sad");

    public static Sprite _Feudalism_Western_king_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/minimap_king_normal");
    public static Sprite _Feudalism_Western_king_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/minimap_king_angry");
    public static Sprite _Feudalism_Western_king_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/minimap_king_surprised");
    public static Sprite _Feudalism_Western_king_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/minimap_king_happy");
    public static Sprite _Feudalism_Western_king_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/minimap_king_sad");

    public static Sprite _Feudalism_Eastern_emperor_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_normal");
    public static Sprite _Feudalism_Eastern_emperor_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_angry");
    public static Sprite _Feudalism_Eastern_emperor_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_surprised");
    public static Sprite _Feudalism_Eastern_emperor_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_happy");
    public static Sprite _Feudalism_Eastern_emperor_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_emperor_sad");

    public static Sprite _Feudalism_Eastern_king_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_normal");
    public static Sprite _Feudalism_Eastern_king_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_angry");
    public static Sprite _Feudalism_Eastern_king_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_surprised");
    public static Sprite _Feudalism_Eastern_king_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_happy");
    public static Sprite _Feudalism_Eastern_king_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/LvLing/minimap_jiedushi_sad");

    public static Sprite _Feudalism_MidEastern_emperor_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/minimap_king_normal");
    public static Sprite _Feudalism_MidEastern_emperor_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/minimap_king_angry");
    public static Sprite _Feudalism_MidEastern_emperor_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/minimap_king_surprised");
    public static Sprite _Feudalism_MidEastern_emperor_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/minimap_king_happy");
    public static Sprite _Feudalism_MidEastern_emperor_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/minimap_king_sad");

    public static Sprite _Feudalism_MidEastern_king_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/minimap_king_normal");
    public static Sprite _Feudalism_MidEastern_king_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/minimap_king_angry");
    public static Sprite _Feudalism_MidEastern_king_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/minimap_king_surprised");
    public static Sprite _Feudalism_MidEastern_king_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/minimap_king_happy");
    public static Sprite _Feudalism_MidEastern_king_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/minimap_king_sad");

    public static Sprite _Republic_president_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/minimap_leader_normal");
    public static Sprite _Republic_president_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/minimap_leader_angry");
    public static Sprite _Republic_president_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/minimap_leader_surprised");
    public static Sprite _Republic_president_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/minimap_leader_happy");
    public static Sprite _Republic_president_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/minimap_leader_sad");

    public static Sprite _Republic_officer_sprite_normal =    SpriteTextureLoader.getSprite("civ/icons/minimap_leader_normal");
    public static Sprite _Republic_officer_sprite_angry =     SpriteTextureLoader.getSprite("civ/icons/minimap_leader_angry");
    public static Sprite _Republic_officer_sprite_surprised = SpriteTextureLoader.getSprite("civ/icons/minimap_leader_surprised");
    public static Sprite _Republic_officer_sprite_happy =     SpriteTextureLoader.getSprite("civ/icons/minimap_leader_happy");
    public static Sprite _Republic_officer_sprite_sad =       SpriteTextureLoader.getSprite("civ/icons/minimap_leader_sad");
    public static void init()
    {
        // 覆盖原版的同名资产：先从库里移除，免得 add 在日志里报"duplicate asset"错误
        foreach (string id in new[] { "kings", "capturing_zones" })
        {
            AssetManager.quantum_sprites.dict.Remove(id);
            AssetManager.quantum_sprites.list.RemoveAll(asset => asset.id == id);
        }
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "kings",
            id_prefab = "p_mapSprite",
            base_scale = 0.3f,
            render_map = true,
            selected_city_scale = true,
            draw_call = DrawEmperor,
            create_object = delegate (QuantumSpriteAsset _, QuantumSprite pQSprite)
            {
                pQSprite.setSharedMat(LibraryMaterials.instance.mat_minis);
            },
            default_amount = 10
        }); 
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "city_line",
            id_prefab = "p_mapArrow_line",
            base_scale = 0.5f,
            draw_call = DrawCityLine,
            render_map = true,
            render_gameplay = true,
            color = new Color(0.4f, 0.4f, 1f, 0.9f)
        });
        // 纯净地图的谋划图标：同原版 "plots"(同一预制件、同样大小与画法)，只是画在发起国都城的中央，不跟人走
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "empirecraft_scheme_plots",
            id_prefab = "p_plot",
            base_scale = 0.3f,
            render_map = true,
            render_gameplay = true,
            selected_city_scale = true,
            draw_call = DrawSchemePlots,
            default_amount = 10
        });
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "empire_line",
            id_prefab = "p_mapArrow_line",
            base_scale = 0.5f,
            draw_call = DrawKingdomLine,
            render_map = true,
            render_gameplay = true,
            color = new Color(0.4f, 0.4f, 1f, 0.9f)
        });
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "vassal_line",
            id_prefab = "p_mapArrow_line",
            base_scale = 0.5f,
            draw_call = DrawVassalLines,
            render_map = true,
            render_gameplay = true,
            color = new Color(1f, 0.75f, 0.3f, 0.9f)
        });
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "province_line",
            id_prefab = "p_mapArrow_line",
            base_scale = 0.5f,
            draw_call = DrawProvinceLine,
            render_map = true,
            render_gameplay = true,
            color = new Color(0.4f, 0.4f, 1f, 0.9f)
        });
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "trade_route_line",
            id_prefab = "p_mapArrow_line",
            base_scale = 0.5f,
            draw_call = DrawTradeRouteLine,
            render_map = true,
            render_gameplay = true,
            color = new Color(0.4f, 0.8f, 1f, 0.9f)
        });
        // 外交权能已选发起国：国土描亮(同原版挑拨战争)、都城拉箭头到光标(见 GodPowers.DiplomacyPower)
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "diplomacy_pick",
            id_prefab = "p_mapZone",
            base_scale = 1f,
            draw_call = DrawDiplomacyPick,
            render_map = true,
            add_camera_zoom_multiplier = false,
            color = new Color(1f, 1f, 1f, 0.35f)
        });
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "diplomacy_line",
            id_prefab = "p_mapArrow_line",
            base_scale = 0.5f,
            draw_call = DrawDiplomacyLine,
            render_map = true,
            render_gameplay = true,
            color = new Color(1f, 0.85f, 0.4f, 0.9f)
        });
        AssetManager.quantum_sprites.add(new QuantumSpriteAsset
        {
            id = "capturing_zones",
            id_prefab = "p_mapZone_lines",
            base_scale = 1f,
            draw_call = DrawCapturingZones,
            create_object = delegate(QuantumSpriteAsset _, QuantumSprite pQSprite)
            {
                pQSprite.sprite_renderer.sortingLayerID = SortingLayer.NameToID("EffectsBack");
                pQSprite.sprite_renderer.sortingOrder = 0;
            },
            render_map = true,
            add_camera_zoom_multiplier = false
        });
        // 纯净地图船队账的船标(见 BoatLedger)
        EmpireCraft.Scripts.UI.Components.BoatMarkerRenderer.Init();
    }
    private static void DrawCapturingZones(QuantumSpriteAsset pAsset)
    {
        // 平滑国界：被占的地已按占领方上色、国界跟着战线走(见 SmoothBorders)，不再叠占领斜杠
        if (EmpireCraft.Scripts.GeneralSystems.SmoothBorders.Enabled) return;
        if (!Zones.showKingdomZones() && 
            !Zones.showCityZones() && 
            !Zones.showAllianceZones() && 
            !ShowEmpireZones())
        {
            return;
        }

        // 如果占领模式开启，使用 EmpireCraft 自定义占领区渲染
        if (EmpireCraftWorldLawLibrary.empirecraft_law_switch_occupy_mode.isEnabled())
        {
            DrawEmpireCraftOccupiedZones(pAsset);
            return;
        }

        // 否则使用原版占领区渲染
        DrawVanillaCapturingZones(pAsset);
    }
    private static void DrawVanillaCapturingZones(QuantumSpriteAsset pAsset)
    {
        using ListPool<TileZone> listPool = new ListPool<TileZone>();

        foreach (City city in World.world.cities)
        {
            if (!city.being_captured_by.isRekt() && city.hasZones())
            {
                float num = (float)city.last_visual_capture_ticks / 100f * (float)city.zones.Count;

                if (num > (float)city.zones.Count)
                {
                    num = city.zones.Count;
                }

                CapturingZonesCalculator.getListToDraw(city, (int)num, listPool);

                for (int i = 0; i < ((ICollection)listPool).Count; i++)
                {
                    TileZone tileZone = ((IList<TileZone>)listPool)[i];

                    if (tileZone == null)
                    {
                        continue;
                    }

                    QuantumSprite quantumSprite = QuantumSpriteLibrary.drawQuantumSprite(
                        pAsset, 
                        tileZone.centerTile, 
                        pTileTarget: null
                    );

                    Color pColor = city.being_captured_by.getColor().getColorBorderOut_capture();
                    quantumSprite.setColor(ref pColor);
                }
            }
        }
    }
private static void DrawEmpireCraftOccupiedZones(QuantumSpriteAsset pAsset)
{
    if (CityPopulationSystem.AbstractPopulationEnabled) { DrawIndexedOccupiedZones(pAsset); return; }
    using ListPool<TileZone> listPool = new ListPool<TileZone>();

    foreach (City city in World.world.cities)
    {
        if (city == null)
        {
            continue;
        }

        if (!city.hasZones())
        {
            continue;
        }

        Dictionary<Kingdom, List<TileZone>> occupiedStatus = city.GetOccupiedStatus();

        if (occupiedStatus == null || occupiedStatus.Count == 0)
        {
            continue;
        }

        List<Kingdom> emptyOrInvalidOccupiers = null;

        foreach (var pair in occupiedStatus)
        {
            Kingdom occupier = pair.Key;
            List<TileZone> occupiedZones = pair.Value;

            if (occupier == null || occupier.isRekt())
            {
                if (occupier != null)
                {
                    emptyOrInvalidOccupiers ??= new List<Kingdom>();
                    emptyOrInvalidOccupiers.Add(occupier);
                }
                continue;
            }

            if (occupiedZones == null || occupiedZones.Count == 0)
            {
                emptyOrInvalidOccupiers ??= new List<Kingdom>();
                emptyOrInvalidOccupiers.Add(occupier);
                continue;
            }

            if (city.kingdom == occupier || city.kingdom == null || occupier.isInWarOnSameSide(city.kingdom))
            {
                occupiedZones.Clear();
                emptyOrInvalidOccupiers ??= new List<Kingdom>();
                emptyOrInvalidOccupiers.Add(occupier);
                continue;
            }

            ((IList<TileZone>)listPool).Clear();
            List<TileZone> staleZones = null;

            foreach (TileZone tileZone in occupiedZones)
            {
                if (tileZone == null)
                {
                    staleZones ??= new List<TileZone>();
                    staleZones.Add(tileZone);
                    continue;
                }

                if (tileZone.centerTile == null)
                {
                    staleZones ??= new List<TileZone>();
                    staleZones.Add(tileZone);
                    continue;
                }

                // 防止脏数据：只绘制这个 city 自己的 zone
                if (tileZone.city != city)
                {
                    staleZones ??= new List<TileZone>();
                    staleZones.Add(tileZone);
                    continue;
                }

                Kingdom currentOccupier = city.GetTileZoneOccupier(tileZone);
                if (currentOccupier != occupier)
                {
                    staleZones ??= new List<TileZone>();
                    staleZones.Add(tileZone);
                    continue;
                }

                ((IList<TileZone>)listPool).Add(tileZone);
            }

            if (staleZones != null)
            {
                for (int i = 0; i < staleZones.Count; i++)
                {
                    occupiedZones.Remove(staleZones[i]);
                }
            }

            if (((ICollection)listPool).Count == 0)
            {
                emptyOrInvalidOccupiers ??= new List<Kingdom>();
                emptyOrInvalidOccupiers.Add(occupier);
                continue;
            }

            Color pColor = occupier.getColor().getColorBorderOut_capture();

            for (int i = 0; i < ((ICollection)listPool).Count; i++)
            {
                TileZone tileZone = ((IList<TileZone>)listPool)[i];

                if (tileZone == null)
                {
                    continue;
                }

                if (tileZone.centerTile == null)
                {
                    continue;
                }

                QuantumSprite quantumSprite = QuantumSpriteLibrary.drawQuantumSprite(
                    pAsset,
                    tileZone.centerTile,
                    pTileTarget: null
                );

                quantumSprite.setColor(ref pColor);
            }
        }

        if (emptyOrInvalidOccupiers != null)
        {
            for (int i = 0; i < emptyOrInvalidOccupiers.Count; i++)
            {
                occupiedStatus.Remove(emptyOrInvalidOccupiers[i]);
            }
        }
    }
}
    private static void DrawIndexedOccupiedZones(QuantumSpriteAsset asset)
    {
        foreach (City city in World.world.cities)
        {
            if (city == null || !city.hasZones()) continue;
            foreach (OccupationReadIndex.Group group in OccupationReadIndex.Read(city))
            {
                Kingdom occupier = group.Occupier;
                if (occupier == null || occupier.isRekt() || city.kingdom == null || city.kingdom == occupier ||
                    occupier.isInWarOnSameSide(city.kingdom)) continue;
                Color color = occupier.getColor().getColorBorderOut_capture();
                foreach (TileZone zone in group.Zones)
                {
                    if (zone?.centerTile == null || zone.city != city || city.GetTileZoneOccupier(zone) != occupier) continue;
                    QuantumSpriteLibrary.drawQuantumSprite(asset, zone.centerTile, pTileTarget: null).setColor(ref color);
                }
            }
        }
    }
    // 纯净地图下的谋划图标(用户 2026-12-02)：朝堂人物多半没有实体，原版牌子挂不上、图标也就没了。模组谋划在办的，
    // 照原版谋划图标的图、画法与大小(QuantumSpriteLibrary.drawPlotIcon)画在发起国都城的中央，不跟人走、不为显示落成实体；
    // 一国同时办几件只画一件(进度最高的)，没有都城的国不画。有小人的模式照旧挂原版牌子，这里不画
    private static readonly Dictionary<long, (EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionCase item, float progress)> _schemeIcons = new();

    private static void DrawSchemePlots(QuantumSpriteAsset pAsset)
    {
        if (!PureMapMode.Enabled || !PlayerConfig.optionBoolEnabled("marks_plots") || World.world?.kingdoms == null) return;
        _schemeIcons.Clear();
        foreach (EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionCase item in EmpireCraft.Scripts.GeneralSystems.Decisions.Schemes.All())
        {
            if (item == null || item.realm < 0 || string.IsNullOrEmpty(item.def)) continue;
            float progress = item.effort > 0f ? Mathf.Clamp01(item.progress / item.effort) : 0f;
            if (_schemeIcons.TryGetValue(item.realm, out var shown) && shown.progress >= progress) continue;
            _schemeIcons[item.realm] = (item, progress);
        }
        foreach (KeyValuePair<long, (EmpireCraft.Scripts.GeneralSystems.Decisions.DecisionCase item, float progress)> entry in _schemeIcons)
        {
            Kingdom realm = World.world.kingdoms.get(entry.Key);
            City capital = realm?.data != null && !realm.isRekt() ? realm.capital : null;
            if (capital?.data == null || capital.isRekt() || capital.city_center.x == Globals.POINT_IN_VOID_2.x) continue;
            if (EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(realm)) continue;
            if (capital.getTile()?.zone?.visible != true) continue;
            PlotAsset def = AssetManager.plots_library.get(entry.Value.item.def);
            if (string.IsNullOrEmpty(def?.path_icon)) continue;
            Sprite icon = SpriteTextureLoader.getSprite(def.path_icon);
            if (icon == null) continue;
            Vector3 pos = capital.city_center;
            pos.y += 5.5f * QuantumSpriteLibrary.getCameraScaleZoomMultiplier(pAsset) * capital.mark_scale_effect;
            QuantumSprite sprite = QuantumSpriteLibrary.drawQuantumSprite(pAsset, pos, null, null, capital, null, 1f);
            sprite.setSprite(icon);
            CircleIconShaderMod shader = sprite.GetComponent<CircleIconShaderMod>();
            if (shader == null) continue;
            shader.sprite_renderer_with_mat.sprite = icon;
            shader.setShaderVal(entry.Value.progress);
        }
    }

    public static bool ShowEmpireZones(bool pCheckOnlyOption = false)
    {
        return EmpireCraftMetaTypeLibrary.empire.isActive(pCheckOnlyOption);
    }
    private static void DrawEmperor(QuantumSpriteAsset pAsset)
    {
        if (!PlayerConfig.optionBoolEnabled("map_kings_leaders"))
        {
            return;
        }
        int num = 0;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom.isRekt()) continue;
            var regime =  kingdom.GetRegime();
            if (regime == null) continue;
            if (num > 2)
            {
                break;
            }
            Actor king = kingdom.king;
            if (!king.isRekt() && !king.isInMagnet() && king.current_zone.visible)
            {
                Vector3 pPos = king.current_position;
                pPos.y -= 3f;
                Sprite pSprite;
                switch (kingdom.GetKingdomType())
                {
                    // 藩国的君主用官员的头像(见 VassalCourt)
                    case KingdomType.ZhouFeudalism_empire when EmpireCraft.Scripts.GeneralSystems.VassalCourt.Shown(kingdom):
                    case KingdomType.LvLing_centre when EmpireCraft.Scripts.GeneralSystems.VassalCourt.Shown(kingdom):
                        pSprite = king.has_attack_target ? EmpireCraft.Scripts.HelperFunc.SpriteGetHelper._officer_sprite_angry : king.hasPlot() ? EmpireCraft.Scripts.HelperFunc.SpriteGetHelper._officer_sprite_surprised : kingdom.hasEnemies() ? EmpireCraft.Scripts.HelperFunc.SpriteGetHelper._officer_sprite_normal : EmpireCraft.Scripts.HelperFunc.SpriteGetHelper._officer_sprite_happy;
                        break;
                    case KingdomType.ZhouFeudalism_empire:
                    case KingdomType.LvLing_centre:
                        pSprite = king.has_attack_target ?  _LvLing_emperor_sprite_angry: king.hasPlot() ? _LvLing_emperor_sprite_surprised : kingdom.hasEnemies() ? _LvLing_emperor_sprite_normal : _LvLing_emperor_sprite_happy;
                        break;
                    case KingdomType.LvLing_jiedushi:
                    case KingdomType.LvLing_jimizhou:
                    case KingdomType.LvLing_kingdom:
                        pSprite = king.has_attack_target ?  _LvLing_jiedushi_sprite_angry: king.hasPlot() ? _LvLing_jiedushi_sprite_surprised : kingdom.hasEnemies() ? _LvLing_jiedushi_sprite_normal : _LvLing_jiedushi_sprite_happy;
                        break;
                    case KingdomType.LvLing_province:
                    case KingdomType.YouMu_province:
                    case KingdomType.ClassicalRepublic_province:
                    case KingdomType.ZhouFeudalism_jun:
                    case KingdomType.Feudalism_intendancy:
                    case KingdomType.Feudalism_diocese:
                    case KingdomType.Feudalism_free_city:
                    case KingdomType.Feudalism_prince_bishopric:
                        pSprite = king.has_attack_target ?  _LvLing_officer_sprite_angry: king.hasPlot() ? _LvLing_officer_sprite_surprised : kingdom.hasEnemies() ? _LvLing_officer_sprite_normal : _LvLing_officer_sprite_happy;
                        break;
                    default:
                        pSprite = (king.has_attack_target ? QuantumSpriteLibrary._king_sprite_angry : (king.hasPlot() ? QuantumSpriteLibrary._king_sprite_surprised : (kingdom.hasEnemies() ? QuantumSpriteLibrary._king_sprite_normal : QuantumSpriteLibrary._king_sprite_happy))); 
                        break;
                }
                
                if (!pAsset.group_system.is_within_active_index)
                {
                    num++;
                }
                QuantumSprite quantumSprite = QuantumSpriteLibrary.drawQuantumSprite(pAsset, pPos, null, kingdom, king.city);
                Sprite icon = DynamicSprites.getIcon(pSprite, kingdom.getColor());
                quantumSprite.setSprite(icon);

            }
        }

    }

    private static void DrawCityLine(QuantumSpriteAsset pAsset)
    {
        if (!InputHelpers.mouseSupported || World.world.isBusyWithUI() || !World.world.isSelectedPower("add_title"))
        {
            return;
        }
        City unity_A = ConfigData.selected_cityA;
        if (unity_A == null)
        {
            return;
        }
        Vector2 mousePos = World.world.getMousePos();
        Color pColor = unity_A.getColor().getColorMain();
        QuantumSpriteLibrary.drawArrowQuantumSprite(pAsset, unity_A.getTile()!.posV, mousePos, ref pColor);
    }


    private static void DrawKingdomLine(QuantumSpriteAsset pAsset)
    {
        if (!InputHelpers.mouseSupported || World.world.isBusyWithUI() || !World.world.isSelectedPower("create_empire"))
        {
            return;
        }
        Kingdom unity_A = Config.unity_A;
        if (unity_A == null)
        {
            return;
        }
        Vector2 mousePos = World.world.getMousePos();
        foreach (City city in unity_A.cities)
        {
            Color pColor = city.getColor().getColorMain();
            QuantumSpriteLibrary.drawArrowQuantumSprite(pAsset, city.getTile().posV, mousePos, ref pColor);
        }

    }


    // 附庸神力的指示线(与 city_line 同一套箭头)：强制附庸已选宗主时画宗主首都到光标；
    // 两个附庸神力选中期间都画出现有的附庸关系(宗主首都 → 附庸首都)
    private static void DrawVassalLines(QuantumSpriteAsset pAsset)
    {
        if (!InputHelpers.mouseSupported || World.world.isBusyWithUI()) return;
        bool forcing = World.world.isSelectedPower("force_vassal");
        if (!forcing && GodPowers.VassalPowerButtons.SelectedLordId > 0)
            GodPowers.VassalPowerButtons.SelectedLordId = -1L;
        if (!forcing && !World.world.isSelectedPower("release_vassal")) return;
        foreach (Kingdom subject in World.world.kingdoms)
        {
            if (subject == null || subject.isRekt() || subject.capital == null) continue;
            Kingdom lord = GeneralSystems.FeudalVassalService.GetOverlord(subject);
            if (lord == null || lord.isRekt() || lord.capital == null) continue;
            Color pColor = lord.getColor().getColorMain();
            QuantumSpriteLibrary.drawArrowQuantumSprite(pAsset, lord.capital.getTile().posV,
                subject.capital.getTile().posV, ref pColor);
        }
        Kingdom selected = GodPowers.VassalPowerButtons.SelectedLord();
        if (forcing && selected?.capital != null)
        {
            Color pColor = selected.getColor().getColorMain();
            QuantumSpriteLibrary.drawArrowQuantumSprite(pAsset, selected.capital.getTile().posV,
                World.world.getMousePos(), ref pColor);
        }
    }

    private static Kingdom DiplomacyPicked() =>
        World.world.isBusyWithUI() || !World.world.isSelectedPower(GodPowers.DiplomacyPower.Id) ? null : GodPowers.DiplomacyPower.Selected();

    private static void DrawDiplomacyPick(QuantumSpriteAsset pAsset)
    {
        Kingdom picked = DiplomacyPicked();
        if (picked == null) return;
        foreach (City city in picked.cities) QuantumSpriteLibrary.colorZones(pAsset, city.zones, pAsset.color);
    }

    private static void DrawDiplomacyLine(QuantumSpriteAsset pAsset)
    {
        if (!InputHelpers.mouseSupported) return;
        Kingdom picked = DiplomacyPicked();
        if (picked?.capital == null) return;
        Color pColor = picked.getColor().getColorMain();
        QuantumSpriteLibrary.drawArrowQuantumSprite(pAsset, picked.capital.getTile().posV, World.world.getMousePos(), ref pColor);
    }

    // 城市图层里悬停有商路的港口城时画出它的海上商路，交战禁运、断绝通商画红。
    // 只在城市图层画：那里的悬停提示写着"海上商路：与某城贸易"，线才有出处；王国、帝国等图层不画
    private static void DrawTradeRouteLine(QuantumSpriteAsset pAsset)
    {
        if (!InputHelpers.mouseSupported || World.world.isBusyWithUI()) return;
        if (World.world.getCachedMapMetaAsset()?.map_mode != MetaType.City) return;
        City city = World.world.getMouseTilePosCachedFrame()?.zone_city;
        if (city == null || city.isRekt()) return;
        City partner = World.world.cities.get(GeneralSystems.TradeRouteSystem.PartnerOf(city));
        if (partner?.data == null || partner.isRekt()) return;
        bool embargo = city.kingdom != null && partner.kingdom != null &&
                       (city.kingdom.isInWarWith(partner.kingdom) || GeneralSystems.MarketSystem.Severed(city.kingdom, partner.kingdom));
        Color pColor = embargo ? new Color(1f, 0.3f, 0.25f, 0.9f) : new Color(0.4f, 0.8f, 1f, 0.9f);
        QuantumSpriteLibrary.drawArrowQuantumSprite(pAsset, city.getTile().posV, partner.getTile().posV, ref pColor);
    }

    private static void DrawProvinceLine(QuantumSpriteAsset pAsset)
    {
        if (!InputHelpers.mouseSupported || World.world.isBusyWithUI() || !World.world.isSelectedPower("create_province"))
        {
            return;
        }
        City unity_A = ConfigData.selected_cityA;
        if (unity_A == null)
        {
            return;
        }
        Vector2 mousePos = World.world.getMousePos();
        Color pColor = unity_A.getColor().getColorMain();
        QuantumSpriteLibrary.drawArrowQuantumSprite(pAsset, unity_A.getTile().posV, mousePos, ref pColor);

    }
}
