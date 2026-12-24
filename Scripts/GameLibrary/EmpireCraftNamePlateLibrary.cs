using db;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.api.attributes;
using UnityEngine;
using UnityEngine.Assertions;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace EmpireCraft.Scripts.GameLibrary;
public static class EmpireCraftNamePlateLibrary
{
    public static string additionNum => ModClass.REAL_NUM_SWITCH ? "k" : "";
    private static double _last_plate_update_ts = -1L;
    private static UnityEngine.Vector3 _last_cam_pos;
    private static float _last_cam_size = -1f;
    private static readonly Dictionary<string, Sprite> _sliced_sprite_cache = new Dictionary<string, Sprite>(256);
    private static readonly Dictionary<int, string> _text_cache = new Dictionary<int, string>(512);
    private static readonly Dictionary<int, Vector3> _text_position_cache = new Dictionary<int, Vector3>(512);
    private static readonly Dictionary<long, Vector3> _empire_position_cache = new Dictionary<long, Vector3>(128);
    private static readonly Dictionary<long, float> _empire_position_cache_time = new Dictionary<long, float>(128);
    private static readonly List<Empire> _cached_empires = new List<Empire>();
    private static readonly List<Kingdom> _cached_kingdoms = new List<Kingdom>();
    private static readonly List<Kingdom> _cached_kingdoms_no_back = new List<Kingdom>();
    private static readonly List<City> _cached_cities = new List<City>();
    private static readonly List<City> _cached_cities_no_title = new List<City>();
    private static readonly List<City> _cached_neutral_cities = new List<City>();
    private static readonly List<City> _cached_culture_cities = new List<City>();
    private static readonly Dictionary<string, (Sprite icon, Sprite background)> _culture_banner_sprite_cache = new Dictionary<string, (Sprite icon, Sprite background)>();
    // “简化铭牌”文化图层用：按文化分组的城市列表缓存，避免每帧重新分配。
    private static readonly Dictionary<string, List<City>> _culture_territory_groups = new Dictionary<string, List<City>>();
    private static readonly Dictionary<PartyIdeology, List<City>> _ideology_territory_groups = new();
    private static readonly Dictionary<PartyIdeology, City> _ideology_representative_cities = new();
    private static readonly Dictionary<PartyIdeology, IdeologyMapColor> _ideology_colors = new();
    private const string IdeologyShareTooltipType = "empirecraft_ideology_share";
    private static readonly List<Kingdom> _render_kingdoms_buffer = new List<Kingdom>();
    private static readonly List<Kingdom> _render_kingdoms_no_back_buffer = new List<Kingdom>();
    private static readonly HashSet<long> _empire_city_members = new HashSet<long>();
    private static readonly HashSet<long> _empire_city_visited = new HashSet<long>();
    private static readonly List<City> _empire_component_cities = new List<City>();
    private static readonly List<City> _empire_best_component_cities = new List<City>();
    private static readonly Queue<City> _empire_city_queue = new Queue<City>();
    private static MetaType _last_nameplate_mode = MetaType.None;
    private static bool _is_camera_moving_this_frame;
    private static bool SimplifiedNameplatesEnabled =>
        EmpireCraftWorldLawLibrary.empirecraft_law_simplify_nameplates?.isEnabled() == true;
    private static bool IsNameplateReady =>
        World.world != null && ModClass.EMPIRE_MANAGER != null &&
        EmpireCraftWorldLawLibrary.empirecraft_law_simplify_nameplates != null;
    public static void RequestRefresh()
    {
        _last_plate_update_ts = -1L;
        _last_nameplate_mode = MetaType.None;
        _text_cache.Clear();
        _text_position_cache.Clear();
        _kingdom_plates.Clear();
        _empire_plates.Clear();
    }
    public static void ResetWorldState()
    {
        RequestRefresh();
        _empire_name_cache.Clear();
        _kingdom_name_cache.Clear();
        _empire_position_cache.Clear();
        _empire_position_cache_time.Clear();
        _cached_empires.Clear();
        _cached_kingdoms.Clear();
        _cached_kingdoms_no_back.Clear();
        _cached_cities.Clear();
        _cached_cities_no_title.Clear();
        _cached_neutral_cities.Clear();
        _cached_culture_cities.Clear();
        _culture_territory_groups.Clear();
        _ideology_territory_groups.Clear();
        _ideology_representative_cities.Clear();
        _ideology_colors.Clear();
        if (_last_culture_tooltip_owner != null)
            Tooltip.hideTooltip(_last_culture_tooltip_owner, true, CultureShareTooltipType);
        _last_culture_tooltip_owner = null;
        _render_kingdoms_buffer.Clear();
        _render_kingdoms_no_back_buffer.Clear();
        _empire_city_members.Clear();
        _empire_city_visited.Clear();
        _empire_component_cities.Clear();
        _empire_best_component_cities.Clear();
        _empire_city_queue.Clear();
        TerritoryLabelRenderer.ResetWorldState();
    }
    private static Empire GetDisplayedEmpireForKingdom(Kingdom kingdom)
    {
        if (kingdom == null) return null;
        if (kingdom.IsInEmpire()) return kingdom.GetEmpire();
        if (kingdom.HasTakenAlliance()) return kingdom.GetTakenAllianceEmpire();
        return null;
    }
    private static bool IsCameraMoving()
    {
        return _is_camera_moving_this_frame;
    }
    private static bool _shouldThrottle(MetaType pMode)
    {
        var cam = MoveCamera.instance?.main_camera;
        if (cam == null) return false;
        if (Time.timeScale == 0f) return false;
        var now = World.world.getCurWorldTime();
        var pos = cam.transform.position;
        var moved = UnityEngine.Vector3.Distance(pos, _last_cam_pos);
        float zoomChanged = _last_cam_size < 0f ? 0f : Mathf.Abs(cam.orthographicSize - _last_cam_size);
        _is_camera_moving_this_frame = moved > 0.01f || zoomChanged > 0.01f;
        if (_last_nameplate_mode != pMode)
        {
            _last_nameplate_mode = pMode;
            _last_cam_pos = pos;
            _last_cam_size = cam.orthographicSize;
            _last_plate_update_ts = now;
            return false;
        }
        var heavy = (World.world.kingdoms.Count > 120) || (World.world.cities.Count > 250);
        if (_is_camera_moving_this_frame)
        {
            _last_cam_pos = pos;
            _last_cam_size = cam.orthographicSize;
            _last_plate_update_ts = now;
            return false;
        }
        if (_last_plate_update_ts > 0)
        {
            var interval = heavy ? 0.35 : 0.2;
            if (now - _last_plate_update_ts < interval && moved < 0.5) return true;
        }
        _last_cam_pos = pos;
        _last_cam_size = cam.orthographicSize;
        _last_plate_update_ts = now;
        return false;
    }
    public static void init()
    {
        NameplateAsset asset = new NameplateAsset
        {
            id = "plate_empire",
            path_sprite = "ui/nameplates/nameplate_empire",
            map_mode = MetaTypeExtension.Empire,
            padding_left = 26,
            padding_right = 26,
            padding_top = -2,
            action_main = delegate (NameplateManager pManager, NameplateAsset pAsset)
            {
                if (!IsNameplateReady) return;
                // 国旗图层开着「隐藏铭牌」：铭牌、地图上的国名都不画(主纹摆在领土中间，铭牌正好压在上面，见 SmoothBorders.Flags)
                if (EmpireCraft.Scripts.GeneralSystems.SmoothBorders.FlagLabelsHidden)
                {
                    TerritoryLabelRenderer.HideAll();
                    return;
                }
                if (SimplifiedNameplatesEnabled)
                {
                    RenderSimplifiedEmpireLayer();
                    RenderAncientWarfareKingdoms(pManager);
                    return;
                }
                TerritoryLabelRenderer.HideAll();

                bool throttle = _shouldThrottle(MetaTypeExtension.Empire);
                if (throttle)
                {
                    _cached_empires.Sort((a, b) => (a?.countWarriors() ?? 0).CompareTo(b?.countWarriors() ?? 0));
                    for (int i = 0; i < _cached_empires.Count; i++)
                    {
                        var empire = _cached_empires[i];
                        if (!ShouldShowEmpirePlate(empire)) continue;
                        Vector3 empirePos = GetEmpireDisplayPosition(empire);
                        if (!isWithinCamera(empirePos)) continue;
                        var npt = prepareNext(pManager, pAsset, empire, 37, 12, 39, 11);
                        npt._showing = true;
                        npt.setPriority(9999999 + empire.CountPopulation());
                        showTextEmpire(npt, empire.CoreKingdom);
                    }
                }
                else
                {
                    _cached_empires.Clear();
                    foreach (var empire in ModClass.EMPIRE_MANAGER)
                    {
                        if (!ShouldShowEmpirePlate(empire)) continue;
                        _cached_empires.Add(empire);
                    }
                    _cached_empires.Sort((a, b) => (a?.countWarriors() ?? 0).CompareTo(b?.countWarriors() ?? 0));
                    for (int i = 0; i < _cached_empires.Count; i++)
                    {
                        var empire = _cached_empires[i];
                        if (!ShouldShowEmpirePlate(empire)) continue;
                        var npt = prepareNext(pManager, pAsset, empire, 37, 12, 39, 11);
                        npt._showing = true;
                        npt.setPriority(9999999 + empire.CountPopulation());
                        showTextEmpire(npt, empire.CoreKingdom);
                    }
                }

                _render_kingdoms_no_back_buffer.Clear();
                _render_kingdoms_buffer.Clear();
                switch (EmpireCraftMetaTypeLibrary.empire.getZoneOptionState())
                {
                    case 0:
                        if (throttle)
                        {
                            _cached_kingdoms_no_back.Clear();
                            _cached_kingdoms.Clear();
                            foreach (Kingdom kingdom in World.world.kingdoms)
                            {
                                if (!kingdom.IsEmpire() && kingdom.hasCapital() && (kingdom.IsInEmpire() || kingdom.HasTakenAlliance() || EmpireMembershipService.MapEmpire(kingdom) != null) && isWithinCamera(kingdom.capital.city_center))
                                {

                                    _cached_kingdoms_no_back.Add(kingdom);
                                }
                            }
                            foreach (Kingdom kingdom in World.world.kingdoms)
                            {
                                if (kingdom.hasCapital() && !kingdom.IsInEmpire() && !kingdom.HasTakenAlliance() && EmpireMembershipService.MapEmpire(kingdom) == null && isWithinCamera(kingdom.capital.city_center))
                                {
                                    _cached_kingdoms.Add(kingdom);
                                }
                            }
                            _render_kingdoms_no_back_buffer.AddRange(_cached_kingdoms_no_back);
                            _render_kingdoms_buffer.AddRange(_cached_kingdoms);
                        }
                        else
                        {
                            _cached_kingdoms_no_back.Clear();
                            _cached_kingdoms.Clear();
                            foreach (Kingdom kingdom in World.world.kingdoms)
                            {
                                if (!kingdom.IsEmpire() && kingdom.hasCapital() && (kingdom.IsInEmpire() || kingdom.HasTakenAlliance() || EmpireMembershipService.MapEmpire(kingdom) != null) && isWithinCamera(kingdom.capital.city_center))
                                {
                                    _cached_kingdoms_no_back.Add(kingdom);
                                }
                            }
                            foreach (Kingdom kingdom in World.world.kingdoms)
                            {
                                if (kingdom.hasCapital() && !kingdom.IsInEmpire() && !kingdom.HasTakenAlliance() && EmpireMembershipService.MapEmpire(kingdom) == null && isWithinCamera(kingdom.capital.city_center))
                                {
                                    _cached_kingdoms.Add(kingdom);
                                }
                            }
                            _render_kingdoms_no_back_buffer.AddRange(_cached_kingdoms_no_back);
                            _render_kingdoms_buffer.AddRange(_cached_kingdoms);
                        }
                        break;
                    case 1:
                        if (throttle)
                        {
                            _cached_kingdoms_no_back.Clear();
                            foreach (Kingdom kingdom in World.world.kingdoms)
                            {
                                if (!kingdom.IsEmpire() && kingdom.hasCapital() && kingdom.HasTakenAlliance() && isWithinCamera(kingdom.capital.city_center))
                                {
                                    _cached_kingdoms_no_back.Add(kingdom);
                                }
                            }
                            _render_kingdoms_no_back_buffer.AddRange(_cached_kingdoms_no_back);
                        }
                        else
                        {
                            _cached_kingdoms_no_back.Clear();
                            foreach (Kingdom kingdom in World.world.kingdoms)
                            {
                                if (!kingdom.IsEmpire() && kingdom.hasCapital() && kingdom.HasTakenAlliance() && isWithinCamera(kingdom.capital.city_center))
                                {
                                    _cached_kingdoms_no_back.Add(kingdom);
                                }
                            }
                            _render_kingdoms_no_back_buffer.AddRange(_cached_kingdoms_no_back);
                        }
                        break;
                    case 2:
                        if (throttle)
                        {
                            _cached_kingdoms_no_back.Clear();
                            foreach (Kingdom kingdom in World.world.kingdoms)
                            {
                                if (!kingdom.IsEmpire() && kingdom.hasCapital() && kingdom.HasGivenAlliance() && isWithinCamera(kingdom.capital.city_center))
                                {
                                    _cached_kingdoms_no_back.Add(kingdom);
                                }
                            }
                            _render_kingdoms_no_back_buffer.AddRange(_cached_kingdoms_no_back);
                        }
                        else
                        {
                            _cached_kingdoms_no_back.Clear();
                            foreach (Kingdom kingdom in World.world.kingdoms)
                            {
                                if (!kingdom.IsEmpire() && kingdom.hasCapital() && kingdom.HasGivenAlliance() && isWithinCamera(kingdom.capital.city_center))
                                {
                                    _cached_kingdoms_no_back.Add(kingdom);
                                }
                            }
                            _render_kingdoms_no_back_buffer.AddRange(_cached_kingdoms_no_back);
                        }
                        break;
                }

                for (int i = 0; i < _render_kingdoms_no_back_buffer.Count; i++)
                {
                    Kingdom kingdom = _render_kingdoms_no_back_buffer[i];
                    if (kingdom == null || kingdom.isRekt() || !kingdom.hasCapital()) continue;
                    if (HiddenInArea(kingdom, HoveredArea(GetHoveredKingdom())) && EmpireMembershipService.MapEmpire(kingdom) == null) continue;
                    if (EmpireMembershipService.MapEmpire(kingdom) is Empire plateEmpire)
                    {
                        Kingdom hoveredPlate = GetHoveredKingdom();
                        if (hoveredPlate == null || EmpireMembershipService.MapEmpire(hoveredPlate) != plateEmpire) continue;
                    }
                    NameplateText nameplateText = pManager.prepareNext(AssetManager.nameplates_library._plate_kingdom, kingdom);
                    nameplateText._showing = true;
                    nameplateText.setPriority(kingdom.getPopulationPeople());
                    showTextKingdomNoBack(nameplateText, kingdom);
                }

                bool showAlliances = ModClass.EMPIRE_SHOW_ALLIANCE_SWITCH;
                for (int i = 0; i < _render_kingdoms_buffer.Count; i++)
                {
                    Kingdom kingdom = _render_kingdoms_buffer[i];
                    if (kingdom == null || kingdom.isRekt() || !kingdom.hasCapital()) continue;
                    // 叠加同盟时，同盟成员由同盟铭牌代表(同原版同盟视图)
                    if (showAlliances && kingdom.hasAlliance()) continue;
                    NameplateText nameplateText = pManager.prepareNext(AssetManager.nameplates_library._plate_kingdom, kingdom);
                    nameplateText._showing = true;
                    nameplateText.setPriority(kingdom.getPopulationPeople());
                    showTextKingdom(nameplateText, kingdom);
                }
                RenderEmpireLayerAlliances(pManager);
            }
        };
        AssetManager.nameplates_library.add(asset);

        NameplateAsset asset2 = new NameplateAsset
        {
            id = "plate_kingdomTitle",
            map_mode = MetaTypeExtension.KingdomTitle,
            path_sprite = "ui/nameplates/nameplate_kingdomTitle",
            // The legal layer only uses map-label text, not the nameplate frame.
            padding_left = 0,
            padding_right = 0,
            padding_top = 0,
            action_main = delegate (NameplateManager pManager, NameplateAsset pAsset)
            {
                int zoneOptionState = EmpireCraftMetaTypeLibrary.kingdomTitle.getZoneOptionState();
                TerritoryLabelRenderer.RenderLawLayer(zoneOptionState);
                RenderLawLayerUntitledCities(pManager);
            },
        };
        AssetManager.nameplates_library.add(asset2);
        
        NameplateAsset asset5 = new NameplateAsset
        {
            id = "plate_city",
            path_sprite = "ui/nameplates/nameplate_city",
            map_mode = MetaType.City,
            padding_left = 6,
            padding_right = 7,
            padding_top = -2,
            action_main = delegate(NameplateManager pManager, NameplateAsset _)
            {
                int num = 0;
                bool throttle = _shouldThrottle(MetaType.City);
                if (throttle)
                {
                    for (int i = 0; i < _cached_cities.Count && num < _.max_nameplate_count; i++)
                    {
                        var current = _cached_cities[i];
                        if (current == null || current.isRekt()) continue;
                        if (isWithinCamera(current.city_center))
                        {
                            NameplateText nameplateText = pManager.prepareNext(AssetManager.nameplates_library._plate_city, current);
                            showTextCity(nameplateText, current, current.city_center);
                            num++;
                        }
                    }
                }
                else
                {
                    using ListPool<City> listPool = new ListPool<City>(World.world.cities.list);
                    listPool.Sort(sortByMembers);
                    _cached_cities.Clear();
                    if (MetaTypeLibrary.city.getZoneOptionState() == 0)
                    {
                        foreach (ref City item in listPool)
                        {
                            City current = item;
                            if (num >= _.max_nameplate_count)
                            {
                                break;
                            }
                            if (isWithinCamera(current.city_center))
                            {
                                _cached_cities.Add(current);
                                NameplateText nameplateText = pManager.prepareNext(AssetManager.nameplates_library._plate_city, current);
                                showTextCity(nameplateText, current, current.city_center);
                                num++;
                            }
                        }
                    }
                    else
                    {
                        foreach (City city in World.world.cities)
                        {
                            if (num >= _.max_nameplate_count)
                            {
                                break;
                            }
                            Actor pForceActor = null;
                            if (city.hasLeader() && !city.leader.isRekt() && city.leader.is_visible)
                            {
                                pForceActor = city.leader;
                            }
                            // 纯净地图下城主是城官职的任上者(见 CityLeaders)，多半没有实体：有实体的铭牌照旧跟着他走，
                            // 没有实体的落在城中心。以前靠城里有单位才定得了位，没有实体的城整座没有铭牌；
                            // 城里路过的别的实体不拿来定位，免得铭牌跟着过路人跑。只按官职上记的编号查一次实体，不去翻族谱
                            else if (!city.hasLeader() && CityLeaders.DataMode(city))
                            {
                                long holderId = city.GetOffice()?.actor_id ?? -1L;
                                Actor holder = holderId > 0 ? World.world.units.get(holderId) : null;
                                if (holder == null || holder.isRekt())
                                {
                                    if (!isWithinCamera(city.city_center)) continue;
                                    _cached_cities.Add(city);
                                    showTextCity(pManager.prepareNext(_, city), city, city.city_center);
                                    num++;
                                    continue;
                                }
                                if (holder.is_visible) pForceActor = holder;
                            }
                            if (getPositionForMeta(city, out var pPosition, pForceActor))
                            {
                                _cached_cities.Add(city);
                                var npt = pManager.prepareNext(_, city);
                                showTextCity(npt, city, pPosition);
                                num++;
                            }
                        }
                    }
                }
            }
        };
        AssetManager.nameplates_library.dict.Remove("City");
        AssetManager.nameplates_library.map_modes_nameplates[asset5.map_mode] = asset5;
        AssetManager.nameplates_library.dict["City"] = asset5;
        
        
        NameplateAsset asset6 = new NameplateAsset
        {
            id = "plate_kingdom",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            padding_left = 26,
            padding_right = 26,
            padding_top = -2,
            map_mode = MetaType.Kingdom,
            action_main = delegate(NameplateManager pManager, NameplateAsset pAsset)
            {
                if (!IsNameplateReady) return;
                if (SimplifiedNameplatesEnabled)
                {
                    RenderSimplifiedKingdomLayer();
                    RenderAncientWarfareKingdoms(pManager);
                    RenderNeutralCities(pManager);
                    return;
                }
                TerritoryLabelRenderer.HideAll();

                bool throttle = _shouldThrottle(MetaType.Kingdom);
                Kingdom hoveredArea = HoveredArea(GetHoveredKingdom());
                if (throttle)
                {
                    for (int i = 0; i < _cached_kingdoms.Count; i++)
                    {
                        var kingdom = _cached_kingdoms[i];
                        if (kingdom == null || kingdom.isRekt() || !kingdom.hasCapital()) continue;
                        if (HiddenInArea(kingdom, hoveredArea)) continue;
                        if (!isWithinCamera(kingdom.capital.city_center)) continue;
                        NameplateText nameplateText = pManager.prepareNext(pAsset, kingdom);
                        showTextKingdom(nameplateText, kingdom);
                    }
                    const int neutralCityBudget = 128;
                    int renderedNeutralCities = 0;
                    for (int i = 0; i < _cached_neutral_cities.Count; i++)
                    {
                        var city = _cached_neutral_cities[i];
                        if (city == null || city.isRekt()) continue;
                        if (!isWithinCamera(city.city_center)) continue;
                        var npt = pManager.prepareNext(AssetManager.nameplates_library._plate_city, city);
                        showTextCity(npt, city, city.city_center);
                        if (++renderedNeutralCities >= neutralCityBudget) break;
                    }
                }
                else
                {
                    _cached_kingdoms.Clear();
                    _cached_neutral_cities.Clear();
                    foreach (Kingdom kingdom in World.world.kingdoms)
                    {
                        if (kingdom.hasCapital() && isWithinCamera(kingdom.capital.city_center))
                        {
                            _cached_kingdoms.Add(kingdom);
                            if (HiddenInArea(kingdom, hoveredArea)) continue;
                            NameplateText  nameplateText = pManager.prepareNext(pAsset, kingdom);
                            showTextKingdom(nameplateText, kingdom);
                        }
                    }
                    if (WildKingdomsManager.neutral.cities.Count > 0)
                    {
                        foreach (City city in WildKingdomsManager.neutral.cities)
                        {
                            _cached_neutral_cities.Add(city);
                            var npt = pManager.prepareNext(AssetManager.nameplates_library._plate_city, city);
                            showTextCity(npt, city, city.city_center);
                        }
                    }
                }
            }
        };
        AssetManager.nameplates_library.dict.Remove("Kingdom");
        AssetManager.nameplates_library.map_modes_nameplates[asset6.map_mode] = asset6;
        AssetManager.nameplates_library.dict["Kingdom"] = asset6;

        // 屏蔽原版"文化"地图图层（原来按 Kingdom.culture / city.getCulture() / 全局 Culture
        // 实体展示，跟模组自己按占比维护的城市主流文化完全对不上）。改成按模组文化展示：
        // 每种模组主流文化只显示一块铭牌（不再每座城市都显示一次），铭牌样式跟"王国"
        // 图层用同一份（同一张 nameplate_kingdom 底板 + 同一个 KingdomBanner 组件），
        // 只是图标/颜色按文化哈希取，而不是按王国旗帜。
        NameplateAsset assetCulture = new NameplateAsset
        {
            id = "plate_culture",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaType.Culture,
            padding_left = 26,
            padding_right = 26,
            padding_top = -2,
            action_main = delegate (NameplateManager pManager, NameplateAsset pAsset)
            {
                if (!IsNameplateReady) return;
                // “简化铭牌”世界法开启时，文化图层跟王国/帝国图层一样改用
                // TerritoryLabelRenderer：不再按城市去重画方框旗帜铭牌，而是按每种
                // 模组文化实际占据的城市（不分王国归属）算出一整块领土范围，
                // 在这块范围内画一条跟随轮廓弯曲的文字标签——逻辑跟
                // RenderSimplifiedKingdomLayer 对王国领土的处理完全一致，
                // 只是分组依据从”王国”换成”文化”。
                // 悬停城市的文化占比 Tooltip 跟具体用哪种铭牌渲染方式无关（简化铭牌的
                // 领土标签模式下鼠标依然可能停在某座城市上），所以放在两个分支之前，
                // 两种模式下都会更新／在切换模式时正确隐藏，不会卡住不消失。
                City hoveredCity = GetHoveredCultureCity();
                UpdateCultureShareTooltip(hoveredCity);

                if (SimplifiedNameplatesEnabled)
                {
                    RenderSimplifiedCultureLayer();
                    return;
                }
                TerritoryLabelRenderer.HideAll();

                int num = 0;
                bool throttle = _shouldThrottle(MetaType.Culture);
                if (throttle)
                {
                    for (int i = 0; i < _cached_culture_cities.Count && num < pAsset.max_nameplate_count; i++)
                    {
                        City current = _cached_culture_cities[i];
                        if (current == null || current.isRekt()) continue;
                        if (!isWithinCamera(current.city_center)) continue;
                        string cultureKey = LayerCityCache.Culture(current);
                        if (!CultureService.IsValidCulture(cultureKey)) continue;
                        // 悬停城市不再跳过常规铭牌——文化占比改用真正的 Tooltip 展示，
                        // 不需要再挪用这个槽位画透明详情铭牌。
                        NameplateText nameplateText = pManager.prepareNext(pAsset, current);
                        showTextCultureForCity(nameplateText, current, cultureKey);
                        num++;
                    }
                }
                else
                {
                    _cached_culture_cities.Clear();
                    // 同一种文化只保留第一座（遍历顺序中最先遇到的）城市来显示铭牌，
                    // 避免同一个文化在地图上重复刷出一大堆一模一样的铭牌。
                    var shownCultures = new HashSet<string>();
                    foreach (City city in World.world.cities)
                    {
                        if (num >= pAsset.max_nameplate_count) break;
                        if (city == null || city.isRekt()) continue;
                        if (AncientWarfareCompatibility.OwnsObject(city)) continue;
                        if (!isWithinCamera(city.city_center)) continue;
                        string cultureKey = LayerCityCache.Culture(city);
                        if (!CultureService.IsValidCulture(cultureKey)) continue;
                        if (!shownCultures.Add(cultureKey)) continue;
                        _cached_culture_cities.Add(city);
                        // 悬停城市不再跳过常规铭牌——文化占比改用真正的 Tooltip 展示，
                        // 不需要再挪用这个槽位画透明详情铭牌。
                        NameplateText nameplateText = pManager.prepareNext(pAsset, city);
                        showTextCultureForCity(nameplateText, city, cultureKey);
                        num++;
                    }
                }
            }
        };
        AssetManager.nameplates_library.dict.Remove("Culture");
        AssetManager.nameplates_library.map_modes_nameplates[assetCulture.map_mode] = assetCulture;
        AssetManager.nameplates_library.dict["Culture"] = assetCulture;

        // 上面这个 assetCulture 只是铭牌（NameplateAsset），管的是文字/旗帜怎么画；
        // 地图上那一块块的地块底色、以及鼠标悬停/选中时的高亮，走的是完全独立的另一
        // 套东西——原版内建的 MetaType.Culture 对应的 MetaTypeAsset（draw_zones /
        // check_cursor_highlight 字段），下面单独接管它。
        HookVanillaCultureMapModeColoring();

        // 宗教图层：原版方框铭牌换成模组文字铭牌，每教一条(见 Layer/ReligionMap)；悬停城市出模组提示
        NameplateAsset assetReligion = new NameplateAsset
        {
            id = "plate_religion",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaType.Religion,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.BeginFrame(MetaType.Religion);
                ReligionMap.SubmitLabels();
                TerritoryLabelRenderer.EndFrame();
            }
        };
        AssetManager.nameplates_library.dict.Remove("Religion");
        AssetManager.nameplates_library.map_modes_nameplates[assetReligion.map_mode] = assetReligion;
        AssetManager.nameplates_library.dict["Religion"] = assetReligion;
        ReligionMap.Configure();

        NameplateAsset assetIdeology = new NameplateAsset
        {
            id = "plate_ideology",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaTypeExtension.Ideology,
            padding_left = 8,
            padding_right = 8,
            padding_top = -2,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                if (SimplifiedNameplatesEnabled)
                {
                    RenderSimplifiedIdeologyLayer();
                    return;
                }
                TerritoryLabelRenderer.HideAll();
                _ideology_representative_cities.Clear();
                foreach (City city in World.world.cities)
                {
                    if (city == null || city.isRekt() || AncientWarfareCompatibility.OwnsObject(city) ||
                        !isWithinCamera(city.city_center) || !IdeologyPeopled(city)) continue;
                    PartyIdeology ideology = LayerCityCache.Ideology(city);
                    if (!_ideology_representative_cities.TryGetValue(ideology, out City representative) ||
                        city.getPopulationPeople() > representative.getPopulationPeople())
                        _ideology_representative_cities[ideology] = city;
                }
                foreach (KeyValuePair<PartyIdeology, City> entry in _ideology_representative_cities
                             .OrderByDescending(pair => pair.Value.getPopulationPeople())
                             .Take(asset.max_nameplate_count))
                {
                    City city = entry.Value;
                    NameplateText plate = manager.prepareNext(asset, city);
                    ShowTextIdeologyForCity(plate, city, entry.Key);
                }
            }
        };
        // 理念有自己的图层，原版宗教图层与铭牌保持原样
        AssetManager.nameplates_library.map_modes_nameplates[assetIdeology.map_mode] = assetIdeology;
        AssetManager.nameplates_library.dict["Ideology"] = assetIdeology;

        // 民族情绪图层只看地块颜色和悬停提示，不画铭牌。但原版 NameplateManager.update 每帧按当前图层
        // 直接取 map_modes_nameplates[图层]，没登记就每帧抛异常，打断 MapBox.Update 后面的整帧世界更新
        NameplateAsset assetNation = new NameplateAsset
        {
            id = "plate_nation",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaTypeExtension.Nation,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.HideAll();
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetNation.map_mode] = assetNation;
        AssetManager.nameplates_library.dict["Nation"] = assetNation;

        // 天下图层：每个天下一枚纯文字铭牌，只写天下名(见 TianxiaMap.SubmitLabels)
        NameplateAsset assetTianxia = new NameplateAsset
        {
            id = "plate_tianxia",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaTypeExtension.Tianxia,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.BeginFrame(MetaTypeExtension.Tianxia);
                EmpireCraft.Scripts.Layer.TianxiaMap.SubmitLabels();
                TerritoryLabelRenderer.EndFrame();
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetTianxia.map_mode] = assetTianxia;
        AssetManager.nameplates_library.dict["Tianxia"] = assetTianxia;

        // 商品市场图层：不止一国的市场一枚纯文字铭牌，写"某某市场"(见 MarketMap.SubmitLabels)
        NameplateAsset assetMarket = new NameplateAsset
        {
            id = "plate_market",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaTypeExtension.Market,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.BeginFrame(MetaTypeExtension.Market);
                EmpireCraft.Scripts.Layer.MarketMap.SubmitLabels();
                TerritoryLabelRenderer.EndFrame();
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetMarket.map_mode] = assetMarket;
        AssetManager.nameplates_library.dict["Market"] = assetMarket;

        // 教化图层、政令图层也只看色块与悬停提示，不画铭牌(没登记原版每帧抛异常，见上)
        foreach ((MetaType mode, string id) in new[] { (MetaTypeExtension.Edification, "Edification"), (MetaTypeExtension.Governance, "Governance") })
        {
            var plate = new NameplateAsset
            {
                id = "plate_" + id.ToLowerInvariant(),
                path_sprite = "ui/nameplates/nameplate_city",
                map_mode = mode,
                action_main = (manager, asset) =>
                {
                    if (IsNameplateReady) TerritoryLabelRenderer.HideAll();
                }
            };
            AssetManager.nameplates_library.map_modes_nameplates[plate.map_mode] = plate;
            AssetManager.nameplates_library.dict[id] = plate;
        }

        // 世家图层：郡望之城挂头一家的牌子，颜色是立场，世家带牌坊图标(见 GentryMap)
        NameplateAsset assetGentry = new NameplateAsset
        {
            id = "plate_gentry",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaTypeExtension.Gentry,
            padding_left = 8,
            padding_right = 8,
            padding_top = -2,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.HideAll();
                int shown = 0;
                foreach ((City city, EmpireCraft.Scripts.System.SpecificClan clan) in EmpireCraft.Scripts.Layer.GentryMap.Plates())
                {
                    if (!isWithinCamera(city.city_center)) continue;
                    if (shown++ >= asset.max_nameplate_count) break;
                    ShowTextForCity(manager.prepareNext(asset, city), city, EmpireCraft.Scripts.GeneralSystems.GentrySystem.JunWang(clan),
                        EmpireCraft.Scripts.Layer.GentryMap.ColorOf(clan),
                        clan.gentry ? SpriteTextureLoader.getSprite("ui/icons/godpowers/gentry_layer") : null,
                        (clan.gentry ? 1000000 : 0) + (int)EmpireCraft.Scripts.GeneralSystems.GentrySystem.Influence(clan));
                }
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetGentry.map_mode] = assetGentry;
        AssetManager.nameplates_library.dict["Gentry"] = assetGentry;

        // 阶级图层：每国国都上一枚，挂当家(或最怨)那个阶级的图标与名字，颜色就是图例(见 ClassMap)
        NameplateAsset assetClass = new NameplateAsset
        {
            id = "plate_class",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaTypeExtension.Class,
            padding_left = 8,
            padding_right = 8,
            padding_top = -2,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.HideAll();
                int mode = EmpireCraftMetaTypeLibrary.socialClass?.getZoneOptionState() ?? 0, shown = 0;
                foreach ((City city, SocialClass social, EmpireCraft.Scripts.Layer.ClassMap.Reading reading) in EmpireCraft.Scripts.Layer.ClassMap.Plates(mode))
                {
                    if (!isWithinCamera(city.city_center)) continue;
                    if (shown++ >= asset.max_nameplate_count) break;
                    ShowTextForCity(manager.prepareNext(asset, city), city, social.ToTranslate(), reading.Band(mode).getColor(),
                        SpriteTextureLoader.getSprite(EmpireCraft.Scripts.Layer.ClassMap.IconPath(social)), city.kingdom.cities.Count);
                }
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetClass.map_mode] = assetClass;
        AssetManager.nameplates_library.dict["Class"] = assetClass;

        // 邦交图层(原版同盟图层改的，见 Layer.RelationMap)：按阵营时一家一枚牌子挂在为首之国，按关系时各国一枚、名字前一个字标关系；
        // 牌子带国旗，底色同地块
        NameplateAsset assetRelation = new NameplateAsset
        {
            id = "plate_relation",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaType.Alliance,
            padding_left = 26,
            padding_right = 8,
            padding_top = -2,
            banner_only_mode_scale = 2.5f,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.HideAll();
                int shown = 0;
                foreach ((Kingdom kingdom, EmpireCraft.Scripts.Layer.RelationMap.Entry entry, string text, int priority) in
                         EmpireCraft.Scripts.Layer.RelationMap.Plates().OrderByDescending(plate => plate.priority))
                {
                    if (!isWithinCamera(kingdom.capital.city_center)) continue;
                    if (shown++ >= asset.max_nameplate_count) break;
                    NameplateText plate = manager.prepareNext(asset, kingdom);
                    ShowTextForCity(plate, kingdom.capital, text, entry.color.getColor(), null, priority);
                    // 点牌子按国家认(见 KingdomOverviewPatch)
                    plate.nano_object = kingdom;
                    plate._show_banner_kingdom = true;
                    if (plate._banner_kingdoms != null)
                    {
                        plate._banner_kingdoms.gameObject.SetActive(true);
                        plate._banner_kingdoms.load(kingdom);
                    }
                }
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetRelation.map_mode] = assetRelation;
        AssetManager.nameplates_library.dict["plate_relation"] = assetRelation;

        // AI 势力图层：只写国名，不挂牌子(见 RenderAiRealmLayer)
        NameplateAsset assetAiRealm = new NameplateAsset
        {
            id = "plate_ai_realm",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaTypeExtension.AiRealm,
            action_main = (manager, asset) =>
            {
                if (IsNameplateReady) RenderAiRealmLayer();
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetAiRealm.map_mode] = assetAiRealm;
        AssetManager.nameplates_library.dict["plate_ai_realm"] = assetAiRealm;

        // 财富图层不画任何铭牌(用户要求，只看色块；城市富庶度与国库见悬停提示，见 WealthMap.ShowTooltip)
        NameplateAsset assetWealth = new NameplateAsset
        {
            id = "plate_wealth",
            path_sprite = "ui/nameplates/nameplate_city",
            map_mode = MetaTypeExtension.Wealth,
            action_main = (manager, asset) =>
            {
                if (IsNameplateReady) TerritoryLabelRenderer.HideAll();
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetWealth.map_mode] = assetWealth;
        // 封地图层：一城一枚牌子——领主模式写城名与城主，宣称模式写谁还有几年宣称，私兵模式写私兵与私战(见 FiefMap.PlateText)
        NameplateAsset assetFief = new NameplateAsset
        {
            id = "plate_fief",
            path_sprite = "ui/nameplates/nameplate_city",
            map_mode = MetaTypeExtension.Fief,
            padding_left = 8,
            padding_right = 8,
            padding_top = -2,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.HideAll();
                int mode = EmpireCraftMetaTypeLibrary.fief.getZoneOptionState(), shown = 0;
                foreach (City city in EmpireCraft.Scripts.Layer.FiefMap.Plates())
                {
                    if (!isWithinCamera(city.city_center)) continue;
                    if (shown++ >= asset.max_nameplate_count) break;
                    ShowTextForCity(manager.prepareNext(asset, city), city, EmpireCraft.Scripts.Layer.FiefMap.PlateText(city, mode),
                        EmpireCraft.Scripts.Layer.FiefMap.PlateColor(city, mode), EmpireCraft.Scripts.Layer.FiefMap.PlateIcon(city, mode),
                        city.getPopulationPeople());
                }
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetFief.map_mode] = assetFief;
        AssetManager.nameplates_library.dict["Fief"] = assetFief;
        AssetManager.nameplates_library.dict["Wealth"] = assetWealth;

        // 矿产图层不画铭牌，每帧在这里提交矿藏图标(见 Layer/MineralMap.cs)
        NameplateAsset assetMineral = new NameplateAsset
        {
            id = "plate_mineral",
            path_sprite = "ui/nameplates/nameplate_kingdom",
            map_mode = MetaTypeExtension.Mineral,
            action_main = (manager, asset) =>
            {
                if (!IsNameplateReady) return;
                TerritoryLabelRenderer.HideAll();
                EmpireCraft.Scripts.Layer.MineralIconRenderer.Submit(
                    EmpireCraftMetaTypeLibrary.mineral?.getZoneOptionState() ?? 0);
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetMineral.map_mode] = assetMineral;
        AssetManager.nameplates_library.dict["Mineral"] = assetMineral;

        // 城市图层只看模拟的城市，不画任何铭牌
        NameplateAsset assetCityView = new NameplateAsset
        {
            id = "plate_cityview",
            path_sprite = "ui/nameplates/nameplate_city",
            map_mode = MetaTypeExtension.CityView,
            action_main = (manager, asset) =>
            {
                if (IsNameplateReady) TerritoryLabelRenderer.HideAll();
            }
        };
        AssetManager.nameplates_library.map_modes_nameplates[assetCityView.map_mode] = assetCityView;
        AssetManager.nameplates_library.dict["CityView"] = assetCityView;
    }

    private static IdeologyMapColor GetIdeologyColor(PartyIdeology ideology)
    {
        if (AssetManager.culture_colors_library?.list?.Count is not > 0) return null;
        if (!_ideology_colors.TryGetValue(ideology, out IdeologyMapColor color))
            _ideology_colors[ideology] = color = IdeologyMapColor.Create(ideology);
        return color;
    }

    public static ColorAsset GetIdeologyColorAsset(PartyIdeology ideology) =>
        GetIdeologyColor(ideology)?.getColor();

    // 理念图层的地块着色、悬停高亮、点击(由 EmpireCraftMetaTypeLibrary.AddIdeologyMeta 注册图层时调用)
    public static void ConfigureIdeologyMapAsset(MetaTypeAsset mapAsset)
    {
        if (mapAsset == null) return;
        // 三种显示模式(跟法理、帝国图层一样用图层按钮切换)：
        //   0 理念区块：同理念的城市连成一片，只描理念交界；
        //   1 城市边界：每座城单独描边，看得出同一片理念区内部哪些城在分化；
        //   2 执政理念：按国家执政党的理念着色、描国界，没有政党政治的国家不上色。
        mapAsset.draw_zones = (MetaZoneDrawAction)(asset =>
        {
            int mode = asset.getZoneOptionState();
            foreach (City city in World.world.cities)
            {
                if (city == null || city.isRekt() || AncientWarfareCompatibility.OwnsObject(city) ||
                    !IdeologyPeopled(city)) continue;
                PartyIdeology ideology;
                if (mode == 2)
                {
                    if (!TryGetRulingIdeology(city.kingdom, out ideology)) continue;
                }
                else ideology = LayerCityCache.Ideology(city);
                IdeologyMapColor color = GetIdeologyColor(ideology);
                if (color == null) continue;
                foreach (TileZone zone in city.zones)
                {
                    EmpireCraftMetaTypeLibrary.zone_manager.drawBegin();
                    EmpireCraftMetaTypeLibrary.zone_manager.drawZoneMeta(color, zone,
                        IsLayerBorder(mode, zone.zone_up, city, ideology),
                        IsLayerBorder(mode, zone.zone_down, city, ideology),
                        IsLayerBorder(mode, zone.zone_left, city, ideology),
                        IsLayerBorder(mode, zone.zone_right, city, ideology),
                        color.data, asset);
                    EmpireCraftMetaTypeLibrary.zone_manager.drawEnd(zone);
                }
            }
        });
        mapAsset.check_cursor_highlight = (MetaZoneHighlightAction)((asset, tile, highlight) =>
        {
            City hovered = tile?.zone?.city;
            if (hovered == null || hovered.isRekt()) return;
            PartyIdeology ideology = LayerCityCache.Ideology(hovered);
            foreach (City city in World.world.cities)
                if (city != null && !city.isRekt() && IdeologyPeopled(city) &&
                    LayerCityCache.Ideology(city) == ideology)
                    QuantumSpriteLibrary.colorZones(highlight, city.zones, highlight.color);
        });
        // 原版 MouseCursor/CursorTooltipHelper 每帧无条件调用这两个委托，不设会每帧抛空引用
        mapAsset.check_tile_has_meta = (MetaZoneTooltipAction)((zone, asset, option) =>
        {
            City city = zone?.city;
            return city != null && !city.isRekt() && IdeologyPeopled(city);
        });
        // 提示必须由这里显示并返回 true：返回 false 时原版 CursorTooltipHelper 会立刻隐藏所有地图提示
        mapAsset.check_cursor_tooltip = (zone, asset, option) =>
        {
            City city = zone?.city;
            if (city == null || city.isRekt() || !IdeologyPeopled(city)) return false;
            Tooltip.hideTooltip(city, true, IdeologyShareTooltipType);
            Tooltip.show(city, IdeologyShareTooltipType, new TooltipData
            {
                city = city, kingdom = city.kingdom, tooltip_scale = 0.7f, is_sim_tooltip = true
            });
            return true;
        };
        mapAsset.click_action_zone = new MetaZoneClickAction((tile, power) =>
        {
            City city = tile?.zone?.city;
            if (city == null || city.isRekt()) return false;
            EmpireCraft.Scripts.UI.Windows.IdeologyInfoWindow.Open(city);
            return true;
        });
    }

    private static bool IsLayerBorder(int mode, TileZone neighbour, City city, PartyIdeology ideology) => mode switch
    {
        1 => neighbour?.city != city,
        2 => neighbour?.city?.kingdom != city.kingdom,
        _ => IsIdeologyBorder(neighbour, ideology)
    };

    // 国家执政党的理念(共和国/开放党禁后的执政党)；有地方选举的行政区按本省执政党；没有政党政治返回 false
    public static bool TryGetRulingIdeology(Kingdom kingdom, out PartyIdeology ideology)
    {
        ideology = default;
        Empire empire = kingdom?.GetEmpire();
        FixedFaction party = empire == null ? null
            : ProvincialPoliticsSystem.GetGoverningParty(empire, kingdom) ?? PartySystem.GetGovernmentParty(empire);
        if (party?.IsParty != true || party.Ban) return false;
        ideology = party.Ideology;
        return true;
    }

    private static bool IsIdeologyBorder(TileZone neighbour, PartyIdeology ideology) =>
        neighbour?.city == null || neighbour.city.isRekt() || !IdeologyPeopled(neighbour.city) ||
        LayerCityCache.Ideology(neighbour.city) != ideology;

    // 理念图层认的"城里有人"(2026-12-02 城主改纯数据)：纯净地图下城主也没有实体，多数城一个实体都没有，
    // 以前写"城里有单位"，理念图层的铭牌、上色、悬停、提示只剩有君主实体的都城几块，改按人口认(见 CityLeaderChecks.Peopled)。
    // 有实体的城先判实体、不数人口；没有实体的要数一遍人口分组，描边时每块地的四邻都来问，一帧里每城只数一次
    private static readonly Dictionary<long, bool> _ideology_peopled = new Dictionary<long, bool>();
    private static int _ideology_peopled_frame = -1;

    private static bool IdeologyPeopled(City city)
    {
        if (city?.data == null) return false;
        if (city.units?.Count > 0) return true;
        if (_ideology_peopled_frame != Time.frameCount)
        {
            _ideology_peopled_frame = Time.frameCount;
            _ideology_peopled.Clear();
        }
        if (!_ideology_peopled.TryGetValue(city.data.id, out bool peopled))
            _ideology_peopled[city.data.id] = peopled = CityLeaderChecks.Peopled(city);
        return peopled;
    }

    // 名字前显示理念徽章
    private static void ShowTextIdeologyForCity(NameplateText plate, City city, PartyIdeology ideology) =>
        ShowTextForCity(plate, city, PartySystem.GetIdeologyName(ideology), GetIdeologyColor(ideology)?.getColor(),
            SpriteTextureLoader.getSprite(IdeologyTraitIcons.Path(ideology)), city.getPopulationPeople());

    // 城上一枚纯文字牌子(理念图层、世家图层)：底色、文字、名字前的小图标
    private static void ShowTextForCity(NameplateText plate, City city, string text, ColorAsset color, Sprite emblem, int priority)
    {
        if (plate == null || color == null) return;
        HideIdeologyNameplateBanners(plate);
        plate._background_image.enabled = true;
        plate._text_name.fontStyle = FontStyle.Normal;
        Outline outline = plate._text_name.GetComponent<Outline>();
        if (outline != null) outline.enabled = false;
        plate.setupMeta(city.data, color);
        plate.nano_object = city;
        // A plate follows the camera even when its text and world-space city position are unchanged.
        plate.setText(text, city.city_center);
        // 借用铭牌左侧的物种图标位
        if (emblem != null && !plate.is_mini)
        {
            plate.showSpecies(emblem);
            if (plate._icon_species != null && !plate._icon_species.gameObject.activeSelf)
                plate._icon_species.gameObject.SetActive(true);
        }
        plate.setPriority(priority);
    }

    private static void HideIdeologyNameplateBanners(NameplateText plate)
    {
        plate._show_banner_kingdom = false;
        plate._show_banner_religion = false;
        plate._show_banner_culture = false;
        plate._show_banner_city = false;
        plate._show_banner_clan = false;
        plate._show_banner_alliance = false;
        plate._show_banner_army = false;
        plate._show_banner_family = false;
        plate._show_banner_subspecies = false;
        plate._show_banner_language = false;
        plate._show_icon_species = false;
        plate._show_icon_special = false;
        plate._show_capture_counter = false;
        if (plate._banner_kingdoms != null) plate._banner_kingdoms.gameObject.SetActive(false);
        if (plate._banner_religion != null) plate._banner_religion.gameObject.SetActive(false);
        if (plate._banner_culture != null) plate._banner_culture.gameObject.SetActive(false);
        if (plate._banner_city != null) plate._banner_city.gameObject.SetActive(false);
        if (plate._banner_clan != null) plate._banner_clan.gameObject.SetActive(false);
        if (plate._banner_alliance != null) plate._banner_alliance.gameObject.SetActive(false);
        if (plate._banner_army != null) plate._banner_army.gameObject.SetActive(false);
        if (plate._banner_family != null) plate._banner_family.gameObject.SetActive(false);
        if (plate._banner_subspecies != null) plate._banner_subspecies.gameObject.SetActive(false);
        if (plate._banner_language != null) plate._banner_language.gameObject.SetActive(false);
    }

    private static void RenderSimplifiedIdeologyLayer()
    {
        City hovered = GetHoveredCultureCity();
        PartyIdeology? hoveredIdeology = hovered == null || hovered.isRekt()
            ? null : LayerCityCache.Ideology(hovered);
        TerritoryLabelRenderer.BeginFrame(MetaTypeExtension.Ideology);
        _ideology_territory_groups.Clear();
        foreach (City city in World.world.cities)
        {
            if (city == null || city.isRekt() || AncientWarfareCompatibility.OwnsObject(city) ||
                !IdeologyPeopled(city)) continue;
            PartyIdeology ideology = LayerCityCache.Ideology(city);
            if (!_ideology_territory_groups.TryGetValue(ideology, out List<City> cities))
                _ideology_territory_groups[ideology] = cities = new List<City>();
            cities.Add(city);
        }
        foreach (KeyValuePair<PartyIdeology, List<City>> group in _ideology_territory_groups)
            TerritoryLabelRenderer.SubmitCities($"ideology:{group.Key}", PartySystem.GetIdeologyName(group.Key),
                group.Value, TerritoryLabelRenderer.KingdomStyle, hoveredIdeology == group.Key,
                icon: SpriteTextureLoader.getSprite(IdeologyTraitIcons.Path(group.Key)));
        TerritoryLabelRenderer.EndFrame();
    }

    // 接管原版“文化”地图图层的地块染色（常驻底色）与鼠标悬停高亮。
    //
    // 一个 MetaTypeAsset 的地块底色其实分两套完全独立、分别触发的机制：draw_zones
    // （每帧都自己重画，走 ZoneCalculator.drawZoneMeta，需要一个真正的 IMetaObject，
    // 其 .data 是 MetaObjectData 派生类，靠一个 color_id 去查该对象专属的
    // ColorLibrary 取色）负责“不管有没有悬停都一直看得到”的常驻底色；
    // check_cursor_highlight 只是叠加在它上面的一层临时高亮特效，只有鼠标真的停在
    // 某个地块上那一帧才会被引擎调用，用引擎塞过来的 QuantumSpriteAsset 调
    // QuantumSpriteLibrary.colorZones 补一层颜色，不会自己持续画（对照
    // EmpireCraftMetaTypeLibrary 里“empire”/“kingdomTitle”这两个真正常驻的自定义
    // 图层能看到两者都用了）。只接 check_cursor_highlight、不接 draw_zones，地块
    // 颜色就只会在鼠标悬停的那些帧被短暂盖过去，鼠标一移开又变回原版自己的底色——
    // 这正是"图层颜色时对时不对"的根本原因，不是染色算错了。
    //
    // 这里直接实现 draw_zones，而且不用造假对象：CultureService.ResolveNativeCulture
    // （通过只读包装 GetNativeCultureObject）会在 World.world.cultures 里找一个
    // 已经被 SetRealmCulture/SyncActorToCityMainCulture 等既有逻辑打上标记、真正属于
    // 原版的 Culture 对象——那些既有逻辑本来就会在王国/演员的文化被设置成某个模组文化
    // 时，顺手在原版那边创建/关联一个真正的 Culture 实体（不然王国自己的“文化”铭牌、
    // 图腾都没法画）。既然这个真实对象本来就存在，直接拿它去调用
    // zone_manager.drawZoneMeta(nativeCulture, zone, 边框标志×4, nativeCulture.data,
    // cultureMapAsset) 就行——跟 drawZoneKingdomTitleWithCityBorder 用的是同一个 API，
    // 只是这次的 IMetaObject 换成“这座城市当前模组主流文化”所对应的原版 Culture 对象，
    // 颜色也就直接是原版给这个 Culture 分配的真实颜色（ColorLibrary/color_id）——
    // 用户明确要求“直接读、用原版文化自己的颜色就好”，所以这里不再自己配一份颜色。
    // 找不到对应原版 Culture 对象的城市（极少数情况：这座城市的主流文化从没有被同步
    // 到任何一个原版演员/王国身上）会被跳过、不画——特意不在渲染回调里顺手创建新的
    // Culture 对象（虽然 ResolveNativeCulture 支持这么做），因为在每帧都跑的画面
    // 回调里触发有副作用的世界状态变更不是好习惯；实际游玩中一座城市只要曾经走过
    // 城市/王国文化转变的既有流程，早就已经创建好对应的原版 Culture 对象了。
    //
    // check_cursor_highlight 简化成跟 highlightKingdomZones 完全一样的做法：直接用
    // 引擎塞过来的 pQAsset.color（跟其它地图模式的高亮用的是同一份），只把悬停城市
    // 所属文化的所有城市（跨王国）的地块重新涂一遍——因为下面已经有 draw_zones 提供
    // 的、真正常驻正确的原版底色了，高亮只需要在它上面叠一层引擎自己的高亮色。
    private static void HookVanillaCultureMapModeColoring()
    {
        MetaTypeAsset cultureMapAsset = MetaType.Culture.getAsset();
        if (cultureMapAsset == null) return;

        cultureMapAsset.draw_zones = (MetaZoneDrawAction)(pMetaTypeAsset =>
        {
            // 流动区块模式(按人口分布着色)照原版画，之前这里不管选哪种模式都按城市着色，跟原版对不上
            if (pMetaTypeAsset.isMetaZoneOptionSelectedFluid())
            {
                EmpireCraftMetaTypeLibrary.drawDefaultFluid(pMetaTypeAsset);
                return;
            }
            foreach (City city in World.world.cities)
            {
                if (city == null || city.isRekt()) continue;
                if (AncientWarfareCompatibility.OwnsObject(city)) continue;
                string cultureKey = LayerCityCache.Culture(city);
                if (!CultureService.IsValidCulture(cultureKey)) continue;
                Culture nativeCulture = NativeCultureThisFrame(cultureKey);
                // 找不到原版文化对象(世上没有实体小人的世界建不出来，坏版本里存过的档已经丢了)：按铭牌用的文化色画，
                // 以前整城跳过，文化图层只剩名字没有颜色
                CultureMapColor fallbackColor = nativeCulture == null ? CultureMapColorOf(cultureKey) : null;
                if (nativeCulture == null && fallbackColor == null) continue;

                foreach (TileZone zone in city.zones)
                {
                    EmpireCraftMetaTypeLibrary.zone_manager.drawBegin();
                    if (nativeCulture != null) drawZoneCultureWithCityBorder(zone, cultureKey, nativeCulture, pMetaTypeAsset);
                    else
                        EmpireCraftMetaTypeLibrary.zone_manager.drawZoneMeta(fallbackColor, zone,
                            isBorderColor_culture(zone.zone_up, cultureKey), isBorderColor_culture(zone.zone_down, cultureKey),
                            isBorderColor_culture(zone.zone_left, cultureKey), isBorderColor_culture(zone.zone_right, cultureKey),
                            fallbackColor.data, pMetaTypeAsset);
                    EmpireCraftMetaTypeLibrary.zone_manager.drawEnd(zone);
                }
            }
        });

        cultureMapAsset.check_cursor_highlight = (MetaZoneHighlightAction)((pMetaTypeAsset, pTile, pQAsset) =>
        {
            City hoveredCity = pTile?.zone?.city;
            if (hoveredCity == null || hoveredCity.isRekt()) return;
            string hoveredCulture = LayerCityCache.Culture(hoveredCity);
            if (!CultureService.IsValidCulture(hoveredCulture)) return;

            Color color = pQAsset.color;
            foreach (City city in World.world.cities)
            {
                if (city == null || city.isRekt()) continue;
                if (!string.Equals(LayerCityCache.Culture(city), hoveredCulture, StringComparison.Ordinal)) continue;
                QuantumSpriteLibrary.colorZones(pQAsset, city.zones, color);
            }
        });

        // 文化图层点击地块：直接打开模组文化窗口（该城市的主流模组文化）
        cultureMapAsset.click_action_zone = new MetaZoneClickAction(OpenCultureWindowForZone);
    }

    private static bool OpenCultureWindowForZone(WorldTile pTile = null, string pPower = null)
    {
        City city = pTile?.zone?.city;
        if (city == null || city.isRekt()) return false;
        string culture = LayerCityCache.Culture(city);
        if (!CultureService.IsValidCulture(culture)) return false;
        EmpireCraft.Scripts.UI.Windows.CultureInfoWindow.Open(culture);
        return true;
    }

    // 跟 EmpireCraftMetaTypeLibrary.drawZoneKingdomTitleWithCityBorder 是同一个模式：
    // 相邻地块只要不属于同一种模组主流文化就当作边界。
    private static void drawZoneCultureWithCityBorder(TileZone pZone, string pCulture, Culture pNativeCulture, MetaTypeAsset pCultureMapAsset)
    {
        bool pUp = isBorderColor_culture(pZone.zone_up, pCulture);
        bool pDown = isBorderColor_culture(pZone.zone_down, pCulture);
        bool pLeft = isBorderColor_culture(pZone.zone_left, pCulture);
        bool pRight = isBorderColor_culture(pZone.zone_right, pCulture);
        EmpireCraftMetaTypeLibrary.zone_manager.drawZoneMeta(pNativeCulture, pZone, pUp, pDown, pLeft, pRight, pNativeCulture.data, pCultureMapAsset);
    }

    private static bool isBorderColor_culture(TileZone pZone, string pCulture)
    {
        if (pZone == null) return true;
        string cultureOnZone = pZone.city != null && !pZone.city.isRekt()
            ? LayerCityCache.Culture(pZone.city)
            : null;
        return !string.Equals(cultureOnZone, pCulture, StringComparison.Ordinal);
    }

    public static void showTextCultureForCity(NameplateText npt, City city, string cultureKey)
    {
        if (npt == null || city?.data == null || string.IsNullOrEmpty(cultureKey)) return;
        ColorAsset colorAsset = GetCultureBannerColor(cultureKey);
        if (colorAsset == null) return;

        npt._background_image.enabled = true;
        npt._text_name.fontStyle = FontStyle.Normal;
        var leftoverOutline = npt._text_name.GetComponent<Outline>();
        if (leftoverOutline != null)
        {
            leftoverOutline.enabled = false;
        }

        npt.setupMeta(city.data, colorAsset);
        // 点击铭牌时原版按 nano_object 选中并打开文化窗口；指向该模组文化对应的原版文化对象，
        // 打开窗口的请求会被 CultureWindowRedirectPatch 改道到模组文化窗口
        Culture nativeCulture = CultureService.GetNativeCultureObject(cultureKey);
        if (nativeCulture != null) npt.nano_object = nativeCulture;
        string cultureName = cultureKey.GetCultureTranslate();
        string text = npt.getStringForNameplate(cultureName, city.getPopulationPeople()) + additionNum;
        setTextIfChanged(npt, text, city.city_center);
        npt.setPriority(city.getPopulationPeople());

        Subspecies mainSubspecies = null;
        try { mainSubspecies = city.getMainSubspecies(); } catch { }
        if (mainSubspecies != null && !mainSubspecies.isRekt())
        {
            npt.showSpecies(mainSubspecies.getActorAsset().getSpriteIcon());
        }

        // 不再用单独的文化铭牌（CultureBanner/_banner_culture），改成跟"王国"图层
        // 完全同一份铭牌组件（KingdomBanner/_banner_kingdoms），只是图标颜色按文化哈希取。
        npt._show_banner_culture = false;
        if (npt._banner_culture != null)
        {
            npt._banner_culture.enabled = false;
            npt._banner_culture.gameObject.SetActive(false);
        }
        npt._show_banner_kingdom = true;
        KingdomBanner banner = npt._banner_kingdoms;
        if (banner != null)
        {
            banner.enabled = true;
            banner.gameObject.SetActive(true);
            ApplyCultureBannerVisual(banner, cultureKey, colorAsset);
        }
    }

    // 鼠标当前悬停的城市（文化图层用）——取当前帧鼠标所在瓦块归属的城市，跟相机是否在动无关。
    private static City GetHoveredCultureCity()
    {
        return World.world?.getMouseTilePosCachedFrame()?.zone_city;
    }

    // 悬停某座城市时，用真正的鼠标悬停 Tooltip 展示它自己的文化占比前三
    // （不要求它是所属文化的代表城市），取代原来伪造一块透明铭牌顶替常规铭牌的做法。
    // 用法跟 EmpireCraftMetaTypeLibrary.ShowEmpireCursorTooltip（”empire”图层悬停
    // 帝国用的那个）完全一致：同一帧内先 hideTooltip 再 show，让内容随悬停城市
    // 每帧刷新；实际内容渲染在 EmpireCraftTooltipLibrary.showCultureShareTooltip
    // （TooltipAsset id=”empirecraft_culture_share”）。
    private const string CultureShareTooltipType = "empirecraft_culture_share";
    private static object _last_culture_tooltip_owner;

    private static bool IsHoveringNameplate()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null || !eventSystem.IsPointerOverGameObject()) return false;
        var hits = new List<RaycastResult>();
        eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = Input.mousePosition }, hits);
        return hits.Count > 0 && hits[0].gameObject?.GetComponentInParent<NameplateText>() != null;
    }

    private static void UpdateCultureShareTooltip(City hoveredCity)
    {
        if (IsHoveringNameplate()) hoveredCity = null;
        if (hoveredCity != null && !hoveredCity.isRekt() && isWithinCamera(hoveredCity.city_center))
        {
            string hoveredCulture = LayerCityCache.Culture(hoveredCity);
            if (CultureService.IsValidCulture(hoveredCulture))
            {
                object owner = hoveredCity;
                if (ReferenceEquals(_last_culture_tooltip_owner, owner)) return;
                if (_last_culture_tooltip_owner != null)
                    Tooltip.hideTooltip(_last_culture_tooltip_owner, true, CultureShareTooltipType);
                Tooltip.show(owner, CultureShareTooltipType, new TooltipData
                {
                    city = hoveredCity,
                    tooltip_scale = 0.7f,
                    is_sim_tooltip = true
                });
                _last_culture_tooltip_owner = owner;
                return;
            }
        }

        // 鼠标移出、或移到没有有效追踪文化的城市上——显式收起上一次显示的 tooltip，
        // 否则它会卡在原地不消失（这里没有引擎自带的悬停自动收起机制可以依赖）。
        if (_last_culture_tooltip_owner != null)
        {
            Tooltip.hideTooltip(_last_culture_tooltip_owner, true, CultureShareTooltipType);
            _last_culture_tooltip_owner = null;
        }
    }

    private static void ApplyCultureBannerVisual(KingdomBanner banner, string cultureKey, ColorAsset colorAsset)
    {
        if (banner.background == null || banner.icon == null) return;
        if (!_culture_banner_sprite_cache.TryGetValue(cultureKey, out var sprites))
        {
            int iconIndex = Math.Abs(cultureKey.GetHashCode()) % 8;
            int decorIndex = Math.Abs((cultureKey + "_decor").GetHashCode()) % 9;
            sprites = (AssetManager.culture_banners_library.getSpriteIcon(iconIndex),
                AssetManager.culture_banners_library.getSpriteBackground(decorIndex));
            _culture_banner_sprite_cache[cultureKey] = sprites;
        }
        banner.icon.sprite = sprites.icon;
        banner.background.sprite = sprites.background;
        banner.icon.color = colorAsset.getColorBanner();
        banner.background.color = colorAsset.getColorMainSecond();
    }

    private static ColorAsset GetCultureBannerColor(string cultureKey)
    {
        List<ColorAsset> list = AssetManager.culture_colors_library?.list;
        if (list == null || list.Count == 0) return null;
        int idx = Math.Abs(cultureKey.GetHashCode()) % list.Count;
        return AssetManager.culture_colors_library.getColorByIndex(idx);
    }

    // 文化图层的备用色：颜色序号同 GetCultureBannerColor，铭牌和地块一个颜色。不进世界的文化集合，也不存档
    private sealed class CultureMapColor : MetaObject<IdeologyMapColorData>
    {
        public override MetaType meta_type => MetaType.Culture;
        public override ColorLibrary getColorLibrary() => AssetManager.culture_colors_library;
    }

    private static readonly Dictionary<string, CultureMapColor> _culture_map_colors = new();

    // 平滑国界取文化图层每格的归属(见 SmoothBorders.LayerMeta)：古战模组的城照原版取；其余按模组主流文化，
    // 有原版文化对象用它，没有用备用色，不是哪种文化的城为空
    public static bool TryCultureLayerMeta(TileZone zone, out IMetaObject meta)
    {
        meta = null;
        City city = zone?.city;
        if (city != null && !city.isRekt() && AncientWarfareCompatibility.OwnsObject(city)) return false;
        if (city == null || city.isRekt()) return true;
        string cultureKey = LayerCityCache.Culture(city);
        if (!CultureService.IsValidCulture(cultureKey)) return true;
        Culture nativeCulture = NativeCultureThisFrame(cultureKey);
        meta = nativeCulture != null && nativeCulture.isAlive() ? (IMetaObject)nativeCulture : CultureMapColorOf(cultureKey);
        return true;
    }

    // 查原版文化对象要把世上的文化挨个看一遍，平滑国界每块地要查二十几次：同一帧里记下查过的
    private static readonly Dictionary<string, Culture> _native_culture_this_frame = new();
    private static int _native_culture_frame = -1;

    private static Culture NativeCultureThisFrame(string cultureKey)
    {
        if (_native_culture_frame != Time.frameCount)
        {
            _native_culture_this_frame.Clear();
            _native_culture_frame = Time.frameCount;
        }
        if (!_native_culture_this_frame.TryGetValue(cultureKey, out Culture culture))
        {
            culture = CultureService.GetNativeCultureObject(cultureKey);
            _native_culture_this_frame[cultureKey] = culture;
        }
        return culture;
    }

    private static CultureMapColor CultureMapColorOf(string cultureKey)
    {
        if (_culture_map_colors.TryGetValue(cultureKey, out CultureMapColor cached)) return cached;
        List<ColorAsset> list = AssetManager.culture_colors_library?.list;
        if (list == null || list.Count == 0) return null;
        var data = new IdeologyMapColorData { name = cultureKey };
        data.setColorID(Math.Abs(cultureKey.GetHashCode()) % list.Count);
        var color = new CultureMapColor();
        color.loadData(data);
        _culture_map_colors[cultureKey] = color;
        return color;
    }

    // 领土大字要交的东西(标签、样式、归哪个帝国)每国留一份，PlateSeconds 到两倍之间按国错开着过期。
    // 以前每帧给几百国重问一遍宗主、归属、叛乱再拼标签，名字又是同一帧一起过期一起重拼，平时两毫秒、隔半秒跳一下
    private const float PlateSeconds = 0.5f;

    private sealed class KingdomPlate
    {
        public Kingdom Kingdom;
        public float Until;
        public string Id, Name, EmpireName; // EmpireName：国家图层上帝国的中央国写帝国名，不是的为 null
        public string AreaName; // 兼镇主镇合挂那块的军号(连同下面那行小字)；不在兼镇里为 null
        public TerritoryLabelStyle Style;
        public bool Seal, Imperial; // Imperial：帝国的中央国，国家图层上用帝国样式
        public string Label; // 国家图层上写的字
        public bool Vassal; // 藩国(见 VassalCourt.Shown)
        public bool Paired; // 两套国号，带第二行小字(见 Paired)
        public Empire MapEmpire;
    }

    private sealed class EmpirePlate
    {
        public Empire Empire;
        public float Until;
        public string Name;
        public bool Renderable, Seal, Vassal, Paired;
    }

    private static readonly Dictionary<long, KingdomPlate> _kingdom_plates = new();
    private static readonly Dictionary<long, EmpirePlate> _empire_plates = new();

    private static float PlateUntil(long id, float now) => now + PlateSeconds * (1f + (id * 37 % 64 + 64) % 64 / 64f);

    private static KingdomPlate PlateOf(Kingdom kingdom)
    {
        float now = Time.unscaledTime;
        if (_kingdom_plates.TryGetValue(kingdom.id, out KingdomPlate plate) && ReferenceEquals(plate.Kingdom, kingdom) &&
            now < plate.Until) return plate;
        if (plate == null)
        {
            // 亡了的国不单独清，攒多了一并丢掉重来
            if (_kingdom_plates.Count > World.world.kingdoms.Count * 2 + 64) _kingdom_plates.Clear();
            _kingdom_plates[kingdom.id] = plate = new KingdomPlate { Id = $"political-kingdom:{kingdom.id}" };
        }
        Empire own = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        plate.Kingdom = kingdom;
        plate.Name = GetTerritoryKingdomName(kingdom);
        plate.AreaName = CommandAreaSystem.AreaOf(kingdom) != null ? Tagged(CommandAreaSystem.MapName(kingdom), kingdom) : null;
        plate.Imperial = own != null;
        plate.EmpireName = own != null && IsRenderableEmpire(own) ? GetSafeEmpireName(own) : null;
        plate.Style = GetTerritoryKingdomStyle(kingdom);
        // 藩国的朝堂：赤铜国名，上方写所奉朝廷的国号(见 VassalCourt)
        plate.Vassal = VassalCourt.Shown(kingdom);
        plate.Paired = false;
        plate.Label = plate.EmpireName == null ? plate.Name : plate.Vassal ? Tagged(plate.EmpireName, kingdom) : Paired(plate.EmpireName, own, out plate.Paired);
        plate.Seal = UseSealName(kingdom);
        plate.MapEmpire = EmpireMembershipService.MapEmpire(kingdom);
        plate.Until = PlateUntil(kingdom.id, now);
        return plate;
    }

    // 有没有城要把成员国数一遍，跟着名字一起留；亡没亡、核心国还在不在每帧都看
    private static EmpirePlate PlateOf(Empire empire)
    {
        if (empire?.data == null || empire.IsArchived() || empire.CoreKingdom?.data == null || empire.CoreKingdom.isRekt()) return null;
        float now = Time.unscaledTime;
        if (_empire_plates.TryGetValue(empire.id, out EmpirePlate plate) && ReferenceEquals(plate.Empire, empire) &&
            now < plate.Until) return plate.Renderable ? plate : null;
        if (plate == null)
        {
            if (_empire_plates.Count > 512) _empire_plates.Clear();
            _empire_plates[empire.id] = plate = new EmpirePlate();
        }
        plate.Empire = empire;
        plate.Renderable = IsRenderableEmpire(empire);
        plate.Vassal = VassalCourt.Shown(empire.CoreKingdom);
        plate.Paired = false;
        plate.Name = !plate.Renderable ? "" : plate.Vassal ? Tagged(GetSafeEmpireName(empire), empire.CoreKingdom) : Paired(GetSafeEmpireName(empire), empire, out plate.Paired);
        plate.Seal = UseSealName(empire.CoreKingdom);
        plate.Until = PlateUntil(empire.id, now);
        return plate.Renderable ? plate : null;
    }

    private static void RenderSimplifiedEmpireLayer()
    {
        using var timing = FrameProfiler.Measure("铭牌·交国名");
        int view = EmpireCraftMetaTypeLibrary.empire.getZoneOptionState();
        Kingdom hoveredKingdom = GetHoveredKingdom();
        Empire hoveredEmpire = GetHoveredEmpire(hoveredKingdom, view);

        TerritoryLabelRenderer.BeginFrame(MetaTypeExtension.Empire);
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            EmpirePlate plate = PlateOf(empire);
            if (plate == null) continue;
            if (view == 1 && empire.CoreKingdom.HasTakenAlliance()) continue;
            if (view == 2 && empire.CoreKingdom.HasGivenAlliance()) continue;

            TerritoryLabelStyle style = empire == hoveredEmpire
                ? plate.Vassal ? TerritoryLabelRenderer.FadedVassalStyle : plate.Paired ? TerritoryLabelRenderer.FadedPairedEmpireStyle : TerritoryLabelRenderer.FadedEmpireStyle
                : plate.Vassal ? TerritoryLabelRenderer.VassalStyle : plate.Paired ? TerritoryLabelRenderer.PairedEmpireStyle : TerritoryLabelRenderer.EmpireStyle;
            TerritoryLabelRenderer.SubmitCities(
                $"political-empire:{view}:{empire.id}",
                plate.Name,
                EnumerateEmpireViewCities(empire, view),
                style,
                view != 0 && empire == hoveredEmpire,
                sealFont: plate.Seal,
                withWilderness: true, realm: empire.CoreKingdom);
        }

        // 帝国视图的补充：同盟标签覆盖其(不在帝国里的)成员国，悬停时淡出并显示成员国
        bool showAlliances = ModClass.EMPIRE_SHOW_ALLIANCE_SWITCH && view == 0;
        Alliance hoveredAlliance = showAlliances && hoveredKingdom != null && !hoveredKingdom.IsInEmpire() &&
                                   hoveredKingdom.hasAlliance()
            ? hoveredKingdom.getAlliance()
            : null;
        if (showAlliances)
        {
            foreach (Alliance alliance in World.world.alliances)
            {
                if (alliance == null || !alliance.isAlive()) continue;
                // 排版时才真去数城，平时只看有没有
                IEnumerable<City> cities = alliance.kingdoms_hashset
                    .Where(member => IsRenderableKingdom(member) && !member.IsInEmpire())
                    .SelectMany(member => member.cities);
                if (!cities.Any()) continue;
                TerritoryLabelRenderer.SubmitCities(
                    $"political-alliance:{alliance.id}",
                    alliance.data?.name,
                    cities,
                    alliance == hoveredAlliance ? TerritoryLabelRenderer.FadedAllianceStyle : TerritoryLabelRenderer.AllianceStyle);
            }
        }

        if (view == 0)
        {
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                if (!IsRenderableKingdom(kingdom)) continue;
                // 封建附庸画进了宗主的帝国版图，同成员国一样只在悬停那个帝国时显示
                KingdomPlate plate = PlateOf(kingdom);
                Empire mapEmpire = plate.MapEmpire;
                bool belongsToHoveredEmpire = mapEmpire != null && mapEmpire == hoveredEmpire;
                if (mapEmpire != null && !belongsToHoveredEmpire) continue;
                bool belongsToHoveredAlliance = hoveredAlliance != null && kingdom.getAlliance() == hoveredAlliance;
                if (showAlliances && !kingdom.IsInEmpire() && kingdom.hasAlliance() && !belongsToHoveredAlliance) continue;
                belongsToHoveredEmpire |= belongsToHoveredAlliance;
                // 各画各的兼镇：同国家图层，合挂一块「某某军」，鼠标放上去才摊开
                Kingdom seat = mapEmpire == null ? AreaSeat(kingdom) : null;
                if (seat != null && seat != HoveredArea(hoveredKingdom) && (seat != kingdom || SubmitArea(seat, plate))) continue;
                // 展开的帝国里，中央直辖的那块写首都城名并带都城星标，不再重复一遍国号
                City directSeat = belongsToHoveredEmpire && hoveredEmpire?.CoreKingdom == kingdom
                    ? kingdom.capital
                    : null;
                bool showDirectSeat = directSeat != null && !directSeat.isRekt();
                // 华夏朝代演进：周制写本国国名，郡县以后写司州/京畿道/直隶省(见 DynastyNaming)
                string seatLabel = showDirectSeat ? DynastyNaming.CapitalRegionLabel(kingdom) : null;
                if (showDirectSeat && seatLabel == null) seatLabel = directSeat.GetCityName();
                else if (showDirectSeat && seatLabel.Length == 0) seatLabel = plate.Name;
                TerritoryLabelRenderer.SubmitCities(
                    plate.Id,
                    showDirectSeat ? seatLabel : plate.Name,
                    kingdom.cities,
                    plate.Style,
                    kingdom == hoveredKingdom || belongsToHoveredEmpire,
                    // The faded empire caption is only contextual while hovered;
                    // its member administrative labels must render above it.
                    belongsToHoveredEmpire,
                    icon: showDirectSeat ? DirectSeatIcon : null,
                    sealFont: plate.Seal,
                    // 直辖那块的帝国名上已经挂过了
                    withWilderness: true, realm: showDirectSeat ? null : kingdom);
            }
        }
        TerritoryLabelRenderer.EndFrame();
    }

    private static Sprite _direct_seat_icon;
    private static Sprite DirectSeatIcon =>
        _direct_seat_icon ??= SpriteTextureLoader.getSprite("ui/Icons/iconCapital");

    private static void RenderSimplifiedKingdomLayer()
    {
        using var timing = FrameProfiler.Measure("铭牌·交国名");
        Kingdom hoveredKingdom = GetHoveredKingdom();
        TerritoryLabelRenderer.BeginFrame(MetaType.Kingdom);
        Kingdom hoveredArea = HoveredArea(hoveredKingdom);
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (!IsRenderableKingdom(kingdom)) continue;
            KingdomPlate plate = PlateOf(kingdom);
            // 兼镇合挂一块「某某军」；鼠标放上去就换成各镇自己的
            Kingdom seat = AreaSeat(kingdom);
            if (seat != null && seat != hoveredArea)
            {
                if (seat != kingdom) continue;
                if (SubmitArea(seat, plate)) continue;
            }
            TerritoryLabelRenderer.SubmitCities(
                plate.Id,
                plate.Label,
                kingdom.cities,
                plate.Imperial && !plate.Vassal ? plate.Paired ? TerritoryLabelRenderer.PairedEmpireStyle : TerritoryLabelRenderer.EmpireStyle : plate.Style,
                kingdom == hoveredKingdom || seat != null && seat == hoveredArea,
                sealFont: plate.Seal,
                withWilderness: true, realm: kingdom);
        }
        TerritoryLabelRenderer.EndFrame();
    }

    // AI 势力图层：国名写法同国家图层，字色随档(见 UI.Components.AiRealmNames)；别国只写几个大的，悬停哪国写哪国
    private static void RenderAiRealmLayer()
    {
#if !EC_SERVER
        using var timing = FrameProfiler.Measure("铭牌·交国名");
        Kingdom hovered = AiRealmMap.SeatOf(GetHoveredKingdom());
        TerritoryLabelRenderer.BeginFrame(MetaTypeExtension.AiRealm);
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (!IsRenderableKingdom(kingdom) || AiRealmMap.SeatOf(kingdom) != kingdom || kingdom != hovered && !AiRealmMap.Named(kingdom)) continue;
            KingdomPlate plate = PlateOf(kingdom);
            // 不带第二行小字(宗主、朝贡)：是哪一档看地色
            IEnumerable<City> cities = CommandAreaSystem.MapMembers(kingdom)?.Where(member => IsRenderableKingdom(member) && AiRealmMap.SeatOf(member) == kingdom)
                .SelectMany(member => member.cities) ?? kingdom.cities;
            TerritoryLabelRenderer.SubmitCities($"ai-realm:{kingdom.id}", plate.EmpireName ?? GetSafeKingdomName(kingdom), cities,
                AiRealmNames.StyleOf(AiRealmMap.KindOf(kingdom)), kingdom == hovered, sealFont: plate.Seal, withWilderness: true, realm: kingdom);
        }
        TerritoryLabelRenderer.EndFrame();
#endif
    }

    // 兼镇合挂的那一块；凑不成兼镇返回 false
    private static bool SubmitArea(Kingdom seat, KingdomPlate plate)
    {
        List<Kingdom> members = CommandAreaSystem.MapMembers(seat);
        if (members == null) return false;
        TerritoryLabelRenderer.SubmitCities($"command-area:{seat.id}", plate.AreaName ?? Tagged(CommandAreaSystem.MapName(seat), seat),
            members.Where(IsRenderableKingdom).SelectMany(member => member.cities), plate.Style,
            sealFont: plate.Seal, withWilderness: true, realm: seat);
        return true;
    }

    // 画成一家的兼镇的主镇(平滑国界画的，见 CommandAreaSystem.MapSeat)；不在兼镇里、没开平滑国界为空
    private static Kingdom AreaSeat(Kingdom kingdom) =>
        SmoothBorders.Enabled && kingdom != null && CommandAreaSystem.AreaOf(kingdom) != null
            ? CommandAreaSystem.MapMembers(kingdom)?[0]
            : null;

    private static Kingdom HoveredArea(Kingdom hovered) => AreaSeat(hovered);

    // 横幅式铭牌：没悬停到的兼镇只留主镇那块
    private static bool HiddenInArea(Kingdom kingdom, Kingdom hoveredArea) =>
        AreaSeat(kingdom) is Kingdom seat && seat != kingdom && seat != hoveredArea;

    // 文化图层的“简化铭牌”渲染：按模组主流文化把全图城市分组（不看王国归属，
    // 一座城市只看它自己的 CultureService.GetMainCulture），每种文化提交一次
    // TerritoryLabelRenderer.SubmitCities，样式跟王国领土标签同一份
    // （TerritoryLabelRenderer.KingdomStyle），悬停城市所属的那种文化标签
    // 用 fullyOpaque 高亮——跟 RenderSimplifiedKingdomLayer 里
    // "kingdom == hoveredKingdom" 的处理方式一致，只是换成按文化比较。
    private static void RenderSimplifiedCultureLayer()
    {
        City hoveredCity = GetHoveredCultureCity();
        string hoveredCulture = hoveredCity != null && !hoveredCity.isRekt()
            ? LayerCityCache.Culture(hoveredCity)
            : null;

        TerritoryLabelRenderer.BeginFrame(MetaType.Culture);

        _culture_territory_groups.Clear();
        foreach (City city in World.world.cities)
        {
            if (city == null || city.isRekt()) continue;
            if (AncientWarfareCompatibility.OwnsObject(city)) continue;
            string cultureKey = LayerCityCache.Culture(city);
            if (!CultureService.IsValidCulture(cultureKey)) continue;
            if (!_culture_territory_groups.TryGetValue(cultureKey, out List<City> cities))
            {
                cities = new List<City>();
                _culture_territory_groups[cultureKey] = cities;
            }
            cities.Add(city);
        }

        foreach (KeyValuePair<string, List<City>> group in _culture_territory_groups)
        {
            string cultureKey = group.Key;
            bool isHoveredCulture = hoveredCulture != null &&
                                     string.Equals(cultureKey, hoveredCulture, StringComparison.Ordinal);
            TerritoryLabelRenderer.SubmitCities($"culture:{cultureKey}", cultureKey.GetCultureTranslate(),
                group.Value, TerritoryLabelRenderer.KingdomStyle, isHoveredCulture);
        }
        TerritoryLabelRenderer.EndFrame();
    }

    private static void RenderAncientWarfareKingdoms(NameplateManager manager)
    {
        if (!AncientWarfareCompatibility.Loaded) return;
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom == null || kingdom.isRekt() || !kingdom.hasCapital() ||
                !AncientWarfareCompatibility.Owns(kingdom) || !isWithinCamera(kingdom.capital.city_center)) continue;
            var plate = manager.prepareNext(AssetManager.nameplates_library._plate_kingdom, kingdom);
            plate.showTextKingdom(kingdom, kingdom.capital.city_center);
        }
    }

    private static void RenderNeutralCities(NameplateManager manager)
    {
        if (WildKingdomsManager.neutral?.cities == null) return;
        foreach (City city in WildKingdomsManager.neutral.cities)
        {
            if (city == null || city.isRekt() || !isWithinCamera(city.city_center)) continue;
            NameplateText nameplate = manager.prepareNext(AssetManager.nameplates_library._plate_city, city);
            showTextCity(nameplate, city, city.city_center);
        }
    }

    private static Kingdom GetHoveredKingdom()
    {
        return WildernessTerritory.KingdomAt(World.world?.getMouseTilePosCachedFrame()?.zone);
    }

    private static Empire GetHoveredEmpire(Kingdom kingdom, int view)
    {
        if (kingdom == null) return null;
        Empire empire = view != 0 && kingdom.IsInEmpire() ? kingdom.GetEmpire() : view switch
        {
            0 => EmpireMembershipService.MapEmpire(kingdom),
            1 when kingdom.HasTakenAlliance() => kingdom.GetTakenAllianceEmpire(),
            2 when kingdom.HasGivenAlliance() => kingdom.GetGivenAllianceEmpire(),
            _ => null
        };
        return IsRenderableEmpire(empire) ? empire : null;
    }

    private static IEnumerable<City> EnumerateEmpireViewCities(Empire empire, int view)
    {
        HashSet<City> yieldedCities = new HashSet<City>();
        foreach (City city in EmpireMembershipService.EnumerateCities(empire))
            if ((view != 0 || !HegemonCourt.IsLord(city.kingdom)) && yieldedCities.Add(city)) yield return city;
        if (view == 0)
            foreach (Kingdom vassal in EmpireMembershipService.MapVassals(empire))
            {
                if (!IsRenderableKingdom(vassal)) continue;
                foreach (City city in vassal.cities)
                    if (city != null && !city.isRekt() && city.kingdom == vassal && yieldedCities.Add(city)) yield return city;
            }

        List<Kingdom> associatedKingdoms = view == 1 ? empire.taken_Kingdoms :
            view == 2 ? empire.given_Kingdoms : null;
        if (associatedKingdoms == null) yield break;
        foreach (Kingdom kingdom in associatedKingdoms)
        {
            if (!IsRenderableKingdom(kingdom)) continue;
            if (view == 1 && kingdom.GetTakenAllianceEmpire() != empire ||
                view == 2 && kingdom.GetGivenAllianceEmpire() != empire) continue;
            foreach (City city in kingdom.cities)
                if (city != null && !city.isRekt() && city.kingdom == kingdom && yieldedCities.Add(city)) yield return city;
        }
    }

    // 帝国铭牌：没有领土的帝国、以及核心王国已经登记在别的帝国名下（数据错乱）的帝国都不显示，
    // 否则会出现没有国名、人口兵力为旧值或 0 的"幽灵"铭牌
    private static bool ShouldShowEmpirePlate(Empire empire) =>
        empire != null && !AncientWarfareCompatibility.OwnsObject(empire) && IsRenderableEmpire(empire) &&
        empire.CoreKingdom.GetEmpire() == empire;

    private static bool IsRenderableEmpire(Empire empire)
    {
        // 只认成员国实际持有的城市；cities_list 是缓存，可能残留已经易主的城市
        return empire != null && empire.data != null && !empire.IsArchived() &&
               !AncientWarfareCompatibility.Owns(empire.CoreKingdom) &&
               empire.CoreKingdom != null && empire.CoreKingdom.data != null &&
               !empire.CoreKingdom.isRekt() && empire.CoreKingdom.GetEmpire() == empire &&
               EmpireMembershipService.EnumerateCities(empire).Any();
    }

    private static bool IsRenderableKingdom(Kingdom kingdom)
    {
        return kingdom != null && kingdom.data != null && !kingdom.isRekt() &&
               !AncientWarfareCompatibility.Owns(kingdom) &&
               kingdom.cities != null && kingdom.cities.Count > 0;
    }

    // 铭牌/地图标签每帧都要取国号，完整国号要拼接核心名、类型后缀、军阀时期称呼等，缓存半秒(只用于显示)
    private const float NameCacheSeconds = 0.5f;
    private static readonly Dictionary<long, (string name, float at)> _empire_name_cache = new();
    private static readonly Dictionary<long, (string name, float at)> _kingdom_name_cache = new();

    // 与地图铭牌一致的国名：帝国核心王国显示政府(帝国)国号，其余显示王国国号。世界提示据此统一名称
    public static string GetDisplayName(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return "";
        Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        if (IsRenderableEmpire(empire) && empire.CoreKingdom == kingdom)
        {
            string empireName = GetSafeEmpireName(empire);
            if (!string.IsNullOrWhiteSpace(empireName)) return empireName;
        }
        return GetSafeKingdomName(kingdom);
    }

    private static string GetSafeEmpireName(Empire empire)
    {
        if (!IsRenderableEmpire(empire)) return "";
        float now = Time.unscaledTime;
        if (_empire_name_cache.TryGetValue(empire.id, out var cached) && now - cached.at < NameCacheSeconds)
            return cached.name;
        string name = BuildSafeEmpireName(empire);
        _empire_name_cache[empire.id] = (name, now);
        return name;
    }

    // 华夏国号用大篆(见 TerritoryFontSettings.SealHuaxiaNames)：华夏文化、不是现代政体、内置篆书可用
    private static bool UseSealName(Kingdom kingdom) =>
        kingdom != null && TerritoryFontSettings.SealHuaxiaNames && kingdom.GetRegime()?.type != RegimeType.Modern &&
        kingdom.GetEmpireCraftCulture() == "Huaxia" && BundledTerritoryFonts.Available;

    private static string BuildSafeEmpireName(Empire empire)
    {
        string empireName = empire.GetEmpireFullName();
        if (string.IsNullOrWhiteSpace(empireName)) return GetSafeKingdomName(empire.CoreKingdom);
        // 篆书国号不带后缀
        if (UseSealName(empire.CoreKingdom) && empire.CoreKingdom?.HasCustomCountryNaming() != true)
            return OverallHelperFunc.JoinNameParts(OverallHelperFunc.LocalizeDirectPrefix(empire.data),
                empire.GetEmpireName()) + OverallHelperFunc.SurnameSuffix(empire.data);
        if (empire.CoreKingdom?.GetRegime()?.type == RegimeType.Modern ||
            TransmigrantSystem.StageOf(empire.CoreKingdom) >= TransmigrantSystem.RestorationStage) return empireName;
        if (!ModClass.SIMPLE_NAMEPLATE_SWITCH) return empireName;
        if (empire.CoreKingdom?.HasCustomCountryNaming() == true) return empire.GetEmpireName();
        if (empire.ShowsWesternOrdinal()) return empireName;
        return OverallHelperFunc.JoinNameParts(OverallHelperFunc.LocalizeDirectPrefix(empire.data),
            empire.GetEmpireName()) + OverallHelperFunc.SurnameSuffix(empire.data);
    }

    private static string GetSafeKingdomName(Kingdom kingdom)
    {
        if (kingdom == null) return "";
        float now = Time.unscaledTime;
        if (_kingdom_name_cache.TryGetValue(kingdom.id, out var cached) && now - cached.at < NameCacheSeconds)
            return cached.name;
        string name = BuildSafeKingdomName(kingdom);
        _kingdom_name_cache[kingdom.id] = (name, now);
        return name;
    }

    private static string BuildSafeKingdomName(Kingdom kingdom)
    {
        string kingdomName = kingdom?.GetKingdomFullName() ?? "";
        if (kingdom?.IsEmpire() == true && kingdom.GetRegime()?.type == RegimeType.Modern ||
            TransmigrantSystem.StageOf(kingdom) >= TransmigrantSystem.RestorationStage)
            return kingdomName;
        // 篆书国号不带后缀；帝国里的行政区、封国照样带后缀(州、道、省、某某国……)，否则看不出是哪一级
        if (UseSealName(kingdom) && !(kingdom.IsInEmpire() && !kingdom.IsEmpire()) &&
            !string.IsNullOrWhiteSpace(kingdom.GetKingdomName())) return kingdom.GetKingdomName();
        if (!ModClass.SIMPLE_NAMEPLATE_SWITCH || string.IsNullOrWhiteSpace(kingdomName)) return kingdomName;
        // 隐藏后缀：没有法理的现代势力只显示都城名(不显示原版随机国名)
        if (kingdom.GetRegime()?.type == RegimeType.Modern && !kingdom.HasMainTitle())
            return kingdom.GetModernUntitledFront();
        return kingdom.GetKingdomName();
    }

    private static string GetTerritoryKingdomName(Kingdom kingdom)
    {
        string name = GetSafeKingdomName(kingdom);
        Kingdom lord = FeudalVassalService.GetOverlord(kingdom);
        if (lord != null)
        {
            string label = string.Format(LM.Get("label_feudal_vassal_of"), GetSafeKingdomName(lord));
            return $"{name}\n<size=70><color=#FF5555>{label}</color></size>";
        }
        // 战国离开帝国的周诸侯：名字下面一行金字"某诸侯国"(霸主、羁縻地区同理，见 ZhouVassalTag)
        if (VassalCourt.Tag(kingdom) != null || ZhouVassalTag(kingdom) != null) return Tagged(name, kingdom);
        if (!kingdom.HasTakenAlliance()) return name;
        Empire overlord = kingdom.GetTakenAllianceEmpire();
        if (!IsRenderableEmpire(overlord)) return name;
        string suffix = LM.Get("territory_label_tributary_suffix");
        return $"{name} {suffix.Replace("{0}", GetSafeEmpireName(overlord))}";
    }

    // 两套国号：占优的那种文化的写大字，另一个写在下面作小字；没有第二个的就是名字本身
    private static string Paired(string name, Empire empire, out bool paired)
    {
        string other = CompositeEmpireService.PairedName(empire, out bool leads);
        paired = !string.IsNullOrWhiteSpace(other) && !string.IsNullOrWhiteSpace(name);
        if (!paired) return name;
        return $"{(leads ? other : name)}\n<size=70><color=#E8B840>{(leads ? name : other)}</color></size>";
    }

    // 名字下面带上那行金色小字(没有就是名字本身)。霸府时局里的军府反过来：所奉朝廷的国号写在名字上方(见 HegemonCourt.PlateTag)
    // 各种藩国都这么写(见 VassalCourt.Tag)
    private static string Tagged(string name, Kingdom kingdom)
    {
        if (ZhouVassalTag(kingdom) is string tag) name = $"{name}\n<size=70><color=#E8B840>{tag}</color></size>";
        return VassalCourt.Tag(kingdom) is string court ? $"<size=70><color=#E8B840>{court}</color></size>\n{name}" : name;
    }

    private static TerritoryLabelStyle GetTerritoryKingdomStyle(Kingdom kingdom)
    {
        // 挟制天子的那一镇镶金边
        if (HegemonCourt.IsHolder(kingdom)) return TerritoryLabelRenderer.HolderStyle;
        bool rebelling = kingdom != null && (kingdom.IsFactionRebelling() || kingdom.IsLocalRebelling());
        if (!rebelling && FeudalVassalService.GetOverlord(kingdom) == null && VassalCourt.Shown(kingdom)) return TerritoryLabelRenderer.VassalStyle;
        // 带第二行小字(附庸宗主、战国周诸侯金字)的要开富文本，否则 <size>/<color> 标签会原样显示
        if (FeudalVassalService.GetOverlord(kingdom) != null || VassalCourt.Tag(kingdom) != null || ZhouVassalTag(kingdom) != null)
            return rebelling ? TerritoryLabelRenderer.FeudalVassalRebellionStyle
                : TerritoryLabelRenderer.FeudalVassalStyle;
        return rebelling ? TerritoryLabelRenderer.RebellionKingdomStyle : TerritoryLabelRenderer.KingdomStyle;
    }

    private static void RenderLawLayerUntitledCities(NameplateManager manager)
    {
        bool throttle = _shouldThrottle(MetaTypeExtension.KingdomTitle);
        if (throttle)
        {
            for (int i = 0; i < _cached_cities_no_title.Count; i++)
            {
                City city = _cached_cities_no_title[i];
                if (city == null || city.isRekt() || !isWithinCamera(city.city_center)) continue;
                KingdomTitle title = city.GetTitle();
                if (title != null && !title.isRekt()) continue;
                NameplateText nameplate = manager.prepareNext(AssetManager.nameplates_library._plate_city, city);
                showTextCity(nameplate, city, city.city_center);
            }
            return;
        }

        _cached_cities_no_title.Clear();
        foreach (City city in World.world.cities)
        {
            if (city == null || city.isRekt() || !isWithinCamera(city.city_center)) continue;
            KingdomTitle title = city.GetTitle();
            if (title != null && !title.isRekt()) continue;
            _cached_cities_no_title.Add(city);
            NameplateText nameplate = manager.prepareNext(AssetManager.nameplates_library._plate_city, city);
            showTextCity(nameplate, city, city.city_center);
        }
    }

    // 铭牌第二行小字：春秋霸主标"霸主"；战国离开帝国的周诸侯所奉的国号写在上方(见 VassalCourt.Tag)；羁縻地区(都护府、羁縻州)标青字"羁縻 · 某帝国"
    // (用户 2026-10-17 选"地图标记")；奉部落联盟为共主的部落(见 TribalFissionService)：标"共事某某"
    private static string ZhouVassalTag(Kingdom kingdom)
    {
        if (ZhouEraSystem.IsHegemon(kingdom)) return LM.Get("zhou_plate_hegemon");
        if (JimiSystem.IsJimiAdministration(kingdom) && kingdom.GetEmpire() is Empire jimi && !jimi.isRekt())
            return $"<color=#7FD8C8>{string.Format(LM.Get("jimi_plate_tag"), jimi.GetEmpireName())}</color>";
        return TribalFissionService.OverlordOf(kingdom) is Empire overlord
            ? string.Format(LM.Get("tribal_vassal_tag"), TribalFissionService.OverlordName(overlord))
            : null;
    }

    private static string AppendFeudalLordLabel(NameplateText plate, Kingdom subject, string text)
    {
        Kingdom lord = FeudalVassalService.GetOverlord(subject);
        int fontSize = Mathf.Max(1, Mathf.RoundToInt(plate._text_name.fontSize * 0.55f));
        if (AiRulerBadge.PlateLine(subject) is string ruled) text = $"{text}\n<size={fontSize}>{ruled}</size>";
        if (VassalCourt.Tag(subject) is string court)
        {
            if (lord == null && ZhouVassalTag(subject) is string rank) text = $"{text}\n<size={fontSize}><color=#E8B840>{rank}</color></size>";
            return $"<size={fontSize}><color=#E8B840>{court}</color></size>\n{text}";
        }
        if (lord == null)
            return ZhouVassalTag(subject) is string zhou
                ? $"{text}\n<size={fontSize}><color=#E8B840>{zhou}</color></size>"
                : text;
        string label = string.Format(LM.Get("label_feudal_vassal_of"), GetSafeKingdomName(lord));
        return $"{text}\n<size={fontSize}><color=#FF5555>{label}</color></size>";
    }

    public static void showTextKingdom(NameplateText npt, Kingdom pMetaObject)
    {
        if (pMetaObject?.data == null) return;
        if (AncientWarfareCompatibility.Owns(pMetaObject))
        {
            npt.showTextKingdom(pMetaObject, pMetaObject.capital.city_center);
            return;
        }
        if (pMetaObject.data.banner_background_id < 0) pMetaObject.data.banner_background_id = 0;
        if (pMetaObject.data.banner_icon_id < 0) pMetaObject.data.banner_icon_id = 0;
        npt.setupMeta((MetaObjectData) pMetaObject.data, pMetaObject.getColor());
        // 兼镇没悬停时只挂主镇这块，写军号
        string displayName = AreaSeat(pMetaObject) == pMetaObject && HoveredArea(GetHoveredKingdom()) != pMetaObject
            ? CommandAreaSystem.MapName(pMetaObject)
            : GetSafeKingdomName(pMetaObject);
        string pNewText = $"{displayName}  {pMetaObject.getPopulationPeople().ToString()+additionNum}";
        int num;
        if (DebugConfig.isOn(DebugOption.ShowWarriorsCityText))
        {
            string[] strArray = new string[5]
            {
                pNewText,
                " | ",
                null,
                null,
                null
            };
            num = pMetaObject.countTotalWarriors();
            strArray[2] = num.ToString();
            strArray[3] = "/";
            num = pMetaObject.countWarriorsMax();
            strArray[4] = num.ToString();
            pNewText = string.Concat(strArray);
        }
        if (DebugConfig.isOn(DebugOption.ShowCityWeaponsText))
        {
            string str1 = pNewText;
            num = pMetaObject.countWeapons();
            string str2 = num.ToString();
            pNewText = $"{str1} | w{str2}";
        }
        pNewText = AppendFeudalLordLabel(npt, pMetaObject, pNewText);
        npt._text_name.supportRichText = true;
        setTextIfChanged(npt, pNewText, (Vector3)pMetaObject.capital.city_center);
        // 给文字加蓝色边框（描边）
        var outline = npt._text_name.GetComponent<Outline>();
        if (outline != null)
        {
            outline.enabled = false;
        }
        npt.priority_population = pMetaObject.units.Count;
        npt.showSpecies(pMetaObject.getSpriteIcon());
        bool bannerLoaded = TryLoadKingdomBanner(npt, pMetaObject);
        npt._show_banner_kingdom = bannerLoaded;
        npt._banner_kingdoms.enabled = bannerLoaded;
        float scale = (MapZoomLimit.Full-MoveCamera.instance.main_camera.orthographicSize+100)*0.001f*3;
        npt.forceScale((scale>0.4f?0.4f:scale)*Vector2.one);
        Clan kingClan = pMetaObject.getKingClan();
        // 原版只照君主实体取氏族：没有实体的君主(见 KingdomRulers)照本国记着的王族挂旗
        if (kingClan == null && KingdomRulers.DataMode(pMetaObject) && pMetaObject.HasRulerPerson())
        {
            Clan royal = KingdomRulers.RoyalClanOf(pMetaObject);
            if (royal?.data != null && !royal.isRekt()) kingClan = royal;
        }
        if (kingClan != null)
        {
            npt._show_banner_clan = true;
            npt._banner_clan.enabled = true;
            npt._banner_clan.load((NanoObject) kingClan);
        }
        npt.transform.SetAsFirstSibling();
        npt.nano_object = (NanoObject) pMetaObject;
        UI.Components.HolderPlateFrame.Show(npt, pMetaObject);
    }

    private static bool TryLoadKingdomBanner(NameplateText nameplate, Kingdom kingdom)
    {
        if (nameplate?._banner_kingdoms == null || kingdom?.data == null) return false;
        try
        {
            nameplate._banner_kingdoms.load((NanoObject)kingdom);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            kingdom.generateBanner();
            try
            {
                nameplate._banner_kingdoms.load((NanoObject)kingdom);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                kingdom.data.banner_background_id = 0;
                kingdom.data.banner_icon_id = 0;
                return false;
            }
        }
    }

    public static void showTextKingdomNoBack(NameplateText npt, Kingdom pMetaObject)
    {
        if (AncientWarfareCompatibility.Owns(pMetaObject))
        {
            npt.showTextKingdom(pMetaObject, pMetaObject.capital.city_center);
            return;
        }
        var displayedEmpire = GetDisplayedEmpireForKingdom(pMetaObject);
        var displayColor = pMetaObject.HasTakenAlliance() && displayedEmpire?.CoreKingdom != null
            ? displayedEmpire.CoreKingdom.getColor()
            : pMetaObject.getColor();
        npt.setupMeta(pMetaObject.data, displayColor);
        string displayName = GetSafeKingdomName(pMetaObject);
        // 无小人模式：兵力显示军团总人数(一个兵代表一个军团)
        string warriors = CityPopulationSystem.AbstractPopulationEnabled
            ? CityPopulationSystem.LegionPeople(pMetaObject).ToString()
            : $"{pMetaObject.countTotalWarriors()}/{pMetaObject.countWarriorsMax()}";
        string pNewText = $"{displayName} {pMetaObject.getPopulationPeople().ToString()+additionNum} | {warriors}";
        pNewText = AppendFeudalLordLabel(npt, pMetaObject, pNewText);
        if (pMetaObject.HasTakenAlliance() && displayedEmpire != null)
        {
            pNewText += $"\n{LM.Get("label_tributary_target")}: {GetSafeEmpireName(displayedEmpire)}";
        }
        switch (EmpireCraftMetaTypeLibrary.empire.getZoneOptionState())
        {
            case 0:
                if (pMetaObject.IsInEmpire())
                {
                    if (GetHoveredKingdom() == pMetaObject)
                    {
                        var corruption = (int)(pMetaObject.GetCorruptionRate()*100);
                        pNewText += "\n" + (pMetaObject.GetHighestFactionRatio() == null
                            ? LM.Get("label_no_faction_influence")
                            : pMetaObject.FactionRatioToString());
                        PersonView governor = pMetaObject.RulerPerson(); // 长官按人读(没有实体的也显示，见 KingdomRulers)
                        if (governor.Exists) {
                            pNewText +=
                                $"\n{LM.Get("label_governor_influence")}: {governor.Renown}";
                            if (governor.HasOfficeIdentity())
                            {
                                var officeIdentity = governor.GetIdentity();
                                if (officeIdentity != null)
                                {
                                    var level = officeIdentity.ViolateLevel;
                                    var levelText = level.ToString();
                                    pNewText += $" | {LM.Get("label_brutality")}: {(
                                        level>30?
                                            level>70?
                                                levelText.ColorString(pColor:new Color(1, 0,0)):
                                                levelText.ColorString(pColor:new Color(0.8f, 0.8f, 0)):
                                            levelText.ColorString(pColor:new Color(0,1,0)))}%";
                                }
                            
                            }
                        }
                        pNewText +=
                            $"\n{LM.Get("label_corruption")}:{corruption.ToString().ColorString(pColor: corruption <= 30 ? Color.green : Color.red)}%";
                    }
                }
                break;
            case 1:
                if (pMetaObject.HasTakenAlliance())
                {
                    pNewText += "\n" + string.Format(LM.Get("nameplate_tribute_amount"), (CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Households(pMetaObject) : pMetaObject.countUnits())/2, pMetaObject.GetLeaveTakenAlliancePreference() * 100);
                }
                break;
            case 2:
                break;
        }
        npt._text_name.supportRichText = true;
        setTextIfChanged(npt, pNewText, pMetaObject.capital.city_center);
        npt._background_image.enabled = false;
        npt.priority_population = pMetaObject.units.Count;
        npt.showSpecies(pMetaObject.getSpriteIcon());
        npt._show_banner_kingdom = false;
        npt._banner_kingdoms.enabled = false;
        npt._show_banner_clan = false;
        npt._banner_clan.enabled = false;
        if (pMetaObject.IsInEmpire() || pMetaObject.HasTakenAlliance())
        {
            npt._text_name.color = Color.white;
        }
        float scale = (MapZoomLimit.Full-MoveCamera.instance.main_camera.orthographicSize+100)*0.001f*3;
        npt.forceScale((scale>0.4f?0.4f:scale)*Vector2.one);
        // 给文字加蓝色边框（描边）
        var outline = npt._text_name.GetComponent<Outline>();
        if (outline != null)
        {
            outline.enabled = false;
        }
        npt.transform.SetAsFirstSibling();
        npt.nano_object = pMetaObject;
    }	
    public static bool getPositionForMeta(IMetaObject pMetaObject, out Vector3 pPosition, Actor pForceActor = null)
    {
        if (!pMetaObject.isAlive() || !pMetaObject.hasUnits())
        {
            pPosition = Vector3.zero;
            return false;
        }
        var actor = pForceActor ?? pMetaObject.getOldestVisibleUnitForNameplatesCached();
        if (actor == null)
        {
            pPosition = Vector3.zero;
            return false;
        }
        Vector3 vector = actor.current_position;
        vector.y += actor.getHeight();
        vector.y += -2f;
        pPosition = vector;
        return true;
    }
    // 城市铭牌的底板(见 Tools/IconForge/frame_forge.py)：深底细边，都城铜边带一枚印；取不到图用原版的
    private static readonly Sprite[] CityPlates = new Sprite[2];

    private static Sprite CityPlate(bool capital)
    {
        ref Sprite plate = ref CityPlates[capital ? 1 : 0];
        if (plate != null) return plate;
        Sprite native = SpriteTextureLoader.getSprite("ui/nameplates/nameplate_city" + (capital ? "_capital" : ""));
        Sprite source = SpriteTextureLoader.getSprite(capital ? "ui/CityPlate_capital" : "ui/CityPlate");
        if (source == null) return plate = native;
        source.texture.filterMode = FilterMode.Point;
        return plate = Sprite.Create(source.texture, source.rect, new Vector2(0.5f, 0.5f), native != null ? native.pixelsPerUnit : 1f, 0,
            SpriteMeshType.FullRect, new Vector4(8f, 8f, 8f, 8f));
    }

    public static void showTextCity(NameplateText npt, City pMetaObject, Vector2 pPosition)
    {
        if (AncientWarfareCompatibility.OwnsObject(pMetaObject))
        {
            npt.showTextCity(pMetaObject, pPosition);
            return;
        }
        npt.setupMeta(pMetaObject.data, pMetaObject.kingdom.getColor());
        npt._background_image.sprite = CityPlate(pMetaObject.isCapitalCity());
        int populationPeople = pMetaObject.getPopulationPeople();
        string text = npt.getStringForNameplate(pMetaObject.GetCityFullName(), populationPeople) + additionNum;
        if (pMetaObject?.kingdom?.IsInEmpire()??false)
        {
            var corruption = (int)(pMetaObject.GetCorruptionRate()*100);
            text +=
                $" | {LM.Get("label_corruption")}:{corruption.ToString().ColorString(pColor: corruption <= 30 ? Color.green : Color.red)}%";
        }
        if (npt.is_full)
        {
            if (DebugConfig.isOn(DebugOption.ShowWarriorsCityText))
            {
                text = text + " | " + pMetaObject.countWarriors() + "/" + pMetaObject.getMaxWarriors();
                if (Config.isEditor)
                {
                    string text2 = "  :  " + (int)(pMetaObject.getArmyMaxMultiplier() * 100f) + "%";
                    text += text2;
                }
            }
            if (DebugConfig.isOn(DebugOption.ShowCityWeaponsText))
            {
                text = text + " | w" + pMetaObject.countWeapons();
            }
            if (DebugConfig.isOn(DebugOption.ShowFoodCityText))
            {
                text = text + " | F" + pMetaObject.getTotalFood();
            }
        }
        // 纯净地图模式：建筑不画，铭牌文字后写民居最高等级(见 CityDevelopment)
        bool pureMap = PureMapMode.Enabled;
        if (pureMap && EmpireCraft.Scripts.Layer.CityDevelopment.HouseTier(pMetaObject) is int tier && tier > 0)
            text += string.Format(LM.Get("city_house_tier_suffix"), tier);
        setTextIfChanged(npt, text, pPosition);
        Subspecies mainSubspecies = null;
        try
        {
            mainSubspecies = pMetaObject.getMainSubspecies();
        }
        catch
        {
        }

        // 纯净地图模式：种族头像换成城市性质徽记(工业城、港城、商城……，见 CityDevelopment)
        Sprite cityEmblem = pureMap ? EmpireCraft.Scripts.Layer.CityDevelopment.Emblem(pMetaObject) : null;
        if (cityEmblem != null)
        {
            npt.showSpecies(cityEmblem);
        }
        else if (mainSubspecies != null)
        {
            npt.showSpecies(mainSubspecies.getActorAsset().getSpriteIcon());
        }
        if (pMetaObject.last_visual_capture_ticks != 0)
        {
            npt._show_capture_counter = true;
            npt._active_check_dirty = true;
            if (pMetaObject.being_captured_by != null && pMetaObject.being_captured_by.isAlive())
            {
                npt._conquer_text.color = pMetaObject.being_captured_by.getColor().getColorText();
            }
            npt._conquer_text.text = pMetaObject.last_visual_capture_ticks + "%";
        }
        else
        {
            npt._show_capture_counter = false;
            npt._active_check_dirty = true;
        }
        if (npt._show_capture_counter)
        {
            Vector2 anchoredPosition = ((!npt.is_full) ? new Vector2(3f, -25f) : new Vector2(0f, -1f));
            npt._container_capture.anchoredPosition = anchoredPosition;
        }
        // 给文字加蓝色边框（描边）
        var outline = npt._text_name.GetComponent<Outline>();
        if (outline != null)
        {
            outline.enabled = false;
        }
        float scale = (MapZoomLimit.Full-MoveCamera.instance.main_camera.orthographicSize+100)*0.001f*3;
        npt.forceScale((scale>0.4f?0.4f:scale)*Vector2.one);
        npt._text_name.supportRichText = true;
        npt._show_banner_city = true;
        npt._banner_city.enabled = true;
        npt._banner_city.load(pMetaObject);
        npt.priority_capital = pMetaObject.isCapitalCity();
        npt.setPriority(populationPeople);
    }

    public static bool isWithinCamera(Vector2 pVector)
    {
        return World.world.move_camera.isWithinCameraViewNotPowerBar(pVector);
    }
    // 帝国视图的补充：开关打开时叠加原版同盟铭牌，放在同盟里最强成员(在镜头内)的都城
    private static void RenderEmpireLayerAlliances(NameplateManager pManager)
    {
        if (!ModClass.EMPIRE_SHOW_ALLIANCE_SWITCH || World.world?.alliances == null) return;
        if (EmpireCraftMetaTypeLibrary.empire.getZoneOptionState() != 0) return;
        NameplateAsset allianceAsset = AssetManager.nameplates_library.get("plate_alliance");
        if (allianceAsset == null) return;
        foreach (Alliance alliance in World.world.alliances)
        {
            if (alliance == null || !alliance.isAlive()) continue;
            Kingdom strongest = null;
            foreach (Kingdom member in alliance.kingdoms_hashset)
            {
                if (member == null || member.isRekt() || !member.hasCapital()) continue;
                if (!isWithinCamera(member.capital.city_center)) continue;
                if (strongest == null || strongest.power < member.power) strongest = member;
            }
            if (strongest == null) continue;
            NameplateText nameplateText = pManager.prepareNext(allianceAsset, alliance);
            nameplateText._showing = true;
            nameplateText.setPriority(strongest.getPopulationPeople());
            nameplateText.showTextAlliance(alliance, strongest.capital);
        }
    }

    public static NameplateText prepareNext(NameplateManager __instance, NameplateAsset pAsset, NanoObject pMeta, float left = 0, float bottom = 0, float right = 0, float top = 0)
    {
        NameplateText nameplateText;
        if (__instance._active.Count > __instance._next_index)
        {
            nameplateText = __instance._active[__instance._next_index];
        }
        else
        {
            nameplateText = __instance._pool.Count != 0 ? __instance._pool.Pop() : __instance.createNew();
            __instance._active.Add(nameplateText);
        }
        var key = pAsset.path_sprite + "|" + left + "|" + bottom + "|" + right + "|" + top;
        if (!_sliced_sprite_cache.TryGetValue(key, out var sliced))
        {
            Sprite sprite = SpriteTextureLoader.getSprite(pAsset.path_sprite);
            var text = sprite.texture;
            var rect = sprite.rect;
            var pivot = sprite.pivot;
            float ppu = sprite.pixelsPerUnit;
            sliced = Sprite.Create(text, rect, pivot, ppu, 0, SpriteMeshType.FullRect, new Vector4(left, bottom, right, top));
            _sliced_sprite_cache[key] = sliced;
        }
        var img = nameplateText._background_image;
        img.sprite = sliced;
        img.type = Image.Type.Sliced;
        nameplateText.layout_group.padding.left = pAsset.padding_left;
        nameplateText.layout_group.padding.right = pAsset.padding_right;
        nameplateText.layout_group.padding.top = pAsset.padding_top;
        nameplateText._text_name.supportRichText = true;
        __instance._next_index++;
        prepare(nameplateText, pAsset, pMeta, __instance._tween_scale, __instance._nameplate_mode, __instance._nano_object_set, __instance._selected_nano_object);
        img.sprite = sliced;
        img.type = Image.Type.Sliced;
        
        
        
        return nameplateText;
    }
    public static void prepare(NameplateText nameplateText, NameplateAsset pAsset, NanoObject pMeta, float pGlobalScale, NameplateRenderingType pNameplateMode, bool pNanoObjectSet, NanoObject pSelectedNanoObject)
    {
        if (pNanoObjectSet)
        {
            pNameplateMode = ((pSelectedNanoObject == pMeta) ? NameplateRenderingType.Full : NameplateRenderingType.BannerOnly);
        }
        ResetReusableNameplateVisuals(nameplateText);
        if (pNameplateMode != nameplateText._last_mode)
        {
            nameplateText.clearCaches();
            nameplateText._active_check_dirty = true;
            nameplateText._last_mode = pNameplateMode;
        }
        ApplyReusableNameplateMode(nameplateText, pAsset, pMeta);
        nameplateText.updateScale(pMeta, pGlobalScale, pNanoObjectSet, pSelectedNanoObject);
        nameplateText.resetElements();
        nameplateText.setShowing(pVal: true);
        nameplateText.setAssetAndMeta(pAsset, pMeta);
        if (((IFavoriteable)pMeta).isFavorite())
        {
            nameplateText.showFavoriteIcon();
        }
        else
        {
            nameplateText._show_icon_favorite = false;
        }
        nameplateText.checkSetActive(nameplateText._icon_favorite, nameplateText._show_icon_favorite);
        if (pAsset != null)
        {
            switch (pAsset.map_mode)
            {
                case MetaTypeExtension.KingdomTitle:
                    City capital = pMeta as City;
                    if (capital == null)
                    {
                        capital = (pMeta as KingdomTitle)?.title_capital;
                    }
                    KingdomTitle title = capital?.GetTitle();
                    if (capital == null || capital.isRekt() || title == null || title.isRekt()) break;
                    if (title.data.banner_background_id < 0) title.data.banner_background_id = 0;
                    if (title.data.banner_icon_id < 0) title.data.banner_icon_id = 0;

                    nameplateText.setupMeta(capital.data, title.getColor());
                    nameplateText._text_name.fontStyle = FontStyle.Bold;
                    nameplateText._banner_kingdoms.gameObject.transform.localPosition = Vector3.zero;
                    nameplateText._text_name.transform.localScale = Vector3.one * 1.5f;
                    nameplateText._text_name.color = Color.white;
                    
                    nameplateText._banner_kingdoms.enabled = true;
                    nameplateText._banner_kingdoms.gameObject.SetActive(true);
                    // 法理铭牌挂持有之国的圆徽(见 KingdomFlagSystem.TitleBadge)；原始部落、无主之地照原版半透明旗
                    if (!EmpireCraft.Scripts.GeneralSystems.KingdomFlagSystem.Dress(nameplateText._banner_kingdoms.background, nameplateText._banner_kingdoms.icon,
                            EmpireCraft.Scripts.GeneralSystems.KingdomFlagSystem.TitleBadge(title), 0.85f))
                    {
                        nameplateText._banner_kingdoms.background.sprite = title.getElementBackground();
                        nameplateText._banner_kingdoms.icon.sprite = title.getElementIcon();
                        var color = title.kingdomColor.getColorBanner();
                        color = new Color(color.r, color.g, color.b, 0.5f);
                        nameplateText._banner_kingdoms.background.color = color;
                        nameplateText._banner_kingdoms.icon.color = color;
                    }
                    nameplateText._banner_kingdoms.gameObject.transform.localPosition = Vector3.zero;
                    nameplateText._banner_kingdoms.gameObject.transform.localScale = Vector3.one * 1.5f;
                    
                    nameplateText._banner_city.enabled = false;
                    nameplateText._banner_city.gameObject.SetActive(false);
                    
                    nameplateText._banner_clan.enabled = false;
                    nameplateText._banner_clan.gameObject.SetActive(false);
                    break;
                case MetaTypeExtension.Empire:
                    if (!SimplifiedNameplatesEnabled)
                    {
                        nameplateText._show_banner_city = false;
                        nameplateText._show_banner_clan = false;
                        nameplateText._banner_kingdoms.dead_image.gameObject.SetActive(value: false);
                        nameplateText._banner_kingdoms.left_image.gameObject.SetActive(value: false);
                        nameplateText._banner_kingdoms.winner_image.gameObject.SetActive(value: false);
                        nameplateText._banner_kingdoms.loser_image.gameObject.SetActive(value: false);
                        nameplateText._show_banner_kingdom = false;
                        nameplateText._show_banner_culture = false;
                        nameplateText._background_image.enabled = true;
                        
                        nameplateText._banner_kingdoms.enabled = false;
                        nameplateText._banner_kingdoms.gameObject.SetActive(false);
                        
                        nameplateText._banner_city.enabled = false;
                        nameplateText._banner_city.gameObject.SetActive(false);
                    
                        nameplateText._banner_clan.enabled = false;
                        nameplateText._banner_clan.gameObject.SetActive(false);
                    }
                    break;
            }
        }
    }
    private static void ResetReusableNameplateVisuals(NameplateText nameplateText)
    {
        if (nameplateText == null)
        {
            return;
        }

        nameplateText._text_name.supportRichText = true;
        nameplateText._text_name.fontStyle = FontStyle.Normal;
        nameplateText._text_name.color = Color.white;
        nameplateText._text_name.transform.localPosition = Vector3.zero;
        nameplateText._text_name.transform.localScale = Vector3.one;

        var outline = nameplateText._text_name.GetComponent<Outline>();
        if (outline != null)
        {
            outline.enabled = false;
        }

        nameplateText._background_image.transform.localPosition = Vector3.zero;
        nameplateText._background_image.transform.localScale = Vector3.one;
        nameplateText._background_image.enabled = true;

        if (nameplateText._banner_kingdoms != null)
        {
            nameplateText._banner_kingdoms.enabled = true;
            nameplateText._banner_kingdoms.gameObject.SetActive(true);
            nameplateText._banner_kingdoms.gameObject.transform.localPosition = Vector3.zero;
            nameplateText._banner_kingdoms.gameObject.transform.localScale = Vector3.one;
        }
        if (nameplateText._banner_city != null)
        {
            nameplateText._banner_city.enabled = true;
            nameplateText._banner_city.gameObject.SetActive(true);
            nameplateText._banner_city.gameObject.transform.localPosition = Vector3.zero;
            nameplateText._banner_city.gameObject.transform.localScale = Vector3.one;
        }
        if (nameplateText._banner_clan != null)
        {
            nameplateText._banner_clan.enabled = true;
            nameplateText._banner_clan.gameObject.SetActive(true);
            nameplateText._banner_clan.gameObject.transform.localPosition = Vector3.zero;
            nameplateText._banner_clan.gameObject.transform.localScale = Vector3.one;
        }
    }

    // 按当前铭牌模式设定底板：完整模式显示边框底板，仅旗帜模式隐藏并按原版比例缩放。
    // 铭牌对象是池化复用的，原版只在模式变化时才设底板，不设就会沿用上一帧别的铭牌留下的状态
    internal static void ApplyReusableNameplateMode(NameplateText nameplateText, NameplateAsset pAsset, NanoObject pMeta)
    {
        if (nameplateText == null)
        {
            return;
        }

        var outline = nameplateText._text_name.GetComponent<Outline>();
        if (outline != null)
        {
            outline.enabled = false;
        }

        switch (nameplateText._last_mode)
        {
            case NameplateRenderingType.Full:
                nameplateText._background_image.transform.localScale = Vector3.one;
                nameplateText._background_image.enabled = true;
                nameplateText._banner_kingdoms.gameObject.transform.localScale = Vector3.one;
                nameplateText._text_name.fontStyle = FontStyle.Normal;
                nameplateText._text_name.transform.localScale = Vector3.one;
                break;
            case NameplateRenderingType.BannerOnly:
                if (pMeta != null && pMeta.meta_type == MetaTypeExtension.KingdomTitle)
                {
                    nameplateText._background_image.transform.localScale = Vector3.one;
                    nameplateText._background_image.enabled = false;
                    nameplateText._banner_kingdoms.enabled = false;
                }
                else
                {
                    nameplateText._text_name.fontStyle = FontStyle.Normal;
                    nameplateText._text_name.transform.localScale = Vector3.one;
                    float scale = pAsset != null ? pAsset.banner_only_mode_scale : 1f;
                    nameplateText._background_image.transform.localScale = new Vector3(scale, scale, 1f);
                    nameplateText._background_image.enabled = false;
                }
                break;
        }
    }
    public static int sortByMembers(City pObject1, City pObject2)
    {
        if (pObject1.isFavorite() && !pObject2.isFavorite())
        {
            return -1;
        }
        if (!pObject1.isFavorite() && pObject2.isFavorite())
        {
            return 1;
        }
        return pObject2.units.Count.CompareTo(pObject1.units.Count);
    }

    private static void setTextIfChanged(NameplateText npt, string text, Vector3 position)
    {
        if (npt == null)
        {
            return;
        }

        if (IsCameraMoving())
        {
            npt.setText(text, position);
            return;
        }

        int cacheKey = npt.GetInstanceID();
        if (_text_cache.TryGetValue(cacheKey, out string lastText)
            && _text_position_cache.TryGetValue(cacheKey, out Vector3 lastPosition)
            && lastText == text
            && (lastPosition - position).sqrMagnitude <= 0.0001f)
        {
            return;
        }

        npt.setText(text, position);
        _text_cache[cacheKey] = text;
        _text_position_cache[cacheKey] = position;
    }

    [Hotfixable]
    public static void showTextEmpire(NameplateText plateText, Kingdom pMetaObject)
    {
        if (pMetaObject == null) return;
        if (!pMetaObject.isAlive()) return;
        Empire empire = pMetaObject.GetEmpire();
        if (empire == null) return;
        plateText.setPriority(99999999);
        plateText._showing = true;
        plateText.setupMeta(pMetaObject.data, pMetaObject.getColor());
        string displayName = OverallHelperFunc.WrapEnglishDisplayName(GetSafeEmpireName(empire));
        string text = displayName + "  " + empire.CountPopulation() + additionNum;
        text = text.ColorString(pColor: new Color(1, 1, 1));
        int difference = (empire.data.PreviousYearsMoney.Count > 2
            ? (empire.data.PreviousYearsMoney.Last() -
               empire.data.PreviousYearsMoney[empire.data.PreviousYearsMoney.Count - 2])
            : 0);
        string moneyText =
            $"\n{LM.Get("label_treasury")}:{empire.CoreKingdom.GetMoney()}" +
            $"({difference.ToString().ColorString(pColor:difference<0?Color.red : Color.green)})";
        switch (EmpireCraftMetaTypeLibrary.empire.getZoneOptionState())
        {
            case 0:
                if (RepublicSystem.IsRepublic(empire))
                {
                    text = OverallHelperFunc.JoinNameParts(displayName,
                        RepublicSystem.GetCalendarText(empire), empire.CountPopulation().ToString());
                }
                else if (empire.IsAllowToMakeYearName() || VassalCourt.YearText(empire.CoreKingdom).Length > 0)
                {
                    if (empire.HasYearName() || !empire.IsAllowToMakeYearName())
                    {
                        text = OverallHelperFunc.JoinNameParts(displayName,
                            empire.GetYearNameWithTime(), empire.CountPopulation().ToString());
                    }
                }

                text = text + " | " + empire.countWarriors() + $"{additionNum}/" + empire.countWarriorsMax() + additionNum;
                if (!SimplifiedNameplatesEnabled)
                {
                    FixedFaction faction = empire.CoreKingdom.GetRegime().GetDominateFaction();
                    if (faction != null)
                    {
                        var tf = empire.RunningTemporaryFaction;
                        InstitutionReformState reform = empire.data.institution_state?.active_reform;
                        string reformText = "";
                        if (reform != null)
                        {
                            InstitutionNodeConfig reformNode = InstitutionDefinitionRegistry.Get(reform.node_id);
                            FixedFaction sponsor = InstitutionSystem.GetReformSponsor(empire, reform);
                            reformText = "\n" + string.Format(LM.Get("institution_nameplate_reform"),
                                InstitutionSystem.ReformName(empire, reform), reform.progress,
                                sponsor?.Name ?? LM.Get("institution_reform_origin_ruler"), reform.radicalism)
                                .ColorString(pColor: reform.radicalism >= 70f
                                    ? new Color(0.9f, 0.35f, 0.3f)
                                    : new Color(0.95f, 0.75f, 0.25f));
                        }
                        Dictionary<SocialClass, float> classShares = InstitutionSystem.BuildClassShares(empire);
                        KeyValuePair<SocialClass, float> socialTension = InstitutionSystem
                            .GetClassGrievances(empire)
                            .Where(pair => classShares.TryGetValue(pair.Key, out float share) && share > 0f)
                            .OrderByDescending(pair => pair.Value).FirstOrDefault();
                        string socialText = socialTension.Value >= 50f
                            ? "\n" + string.Format(LM.Get("institution_nameplate_social_tension"),
                                LM.Get($"class_{socialTension.Key}"), socialTension.Value)
                                .ColorString(pColor: socialTension.Value >=
                                                       InstitutionDefinitionRegistry.Global.social_unrest.rebellion_threshold
                                    ? new Color(0.9f, 0.25f, 0.2f)
                                    : new Color(0.9f, 0.55f, 0.25f))
                            : "";
                        text =
                            $"\n{(JapanCourt.HouseText(empire) ?? empire.EmpireClan?.name ?? LM.Get(DynastyNaming.Term(empire, "label_no_royal_clan"))).ColorString(pColor: Color.yellow)} | {LM.Get("label_dominant_faction")}: {faction.Name}" +
                            moneyText + "\n"+ $"{LM.Get(empire.LegitimacyLabelKey)}:{empire.Legitimacy}" + "\n" +
                            text +
                            $"\n{LM.Get("label_claim")}:{(tf!=null ? TranslateHelper.GetTemporaryFactionClaimText(tf.type, empire) : LM.Get("label_none"))}".ColorString(
                                pColor: new Color(0.5f, 0.9f, 0.5f)) +
                            (tf!=null?tf.ShowAsPlot?$"({LM.Get("tf_starting")})"
                                : $"({(int)(tf.progress / tf.progressMax * 100)}/100)"
                                : "") + reformText + socialText;
                    }
                }
                break;
            case 1:
                text += ("\n" + LM.Get("nameplate_tributary_alliance")).ColorString(pColor:new Color(0.5f, 0.9f, 0.5f)) + moneyText;
                break;
            case 2:
                if (!empire.CoreKingdom.HasGivenAlliance())
                {
                    text += ("\n" + LM.Get("nameplate_annual_payment_alliance")).ColorString(pColor: new Color(0.9f, 0.2f, 0.8f)) + moneyText;
                } 
                break;

        }

        if (AiRulerBadge.PlateLine(empire.CoreKingdom) is string ruled)
            text += $"\n<size={Mathf.Max(1, Mathf.RoundToInt(plateText._text_name.fontSize * 0.55f))}>{ruled}</size>";
        setTextIfChanged(plateText, text, GetEmpireDisplayPosition(empire));
        plateText._text_name.supportRichText = true;
        plateText._text_name.fontStyle = FontStyle.Bold;
        // 给文字加蓝色边框（描边）
        var outline = plateText._text_name.GetComponent<Outline>();
        if (outline == null)
        {
            outline = plateText._text_name.gameObject.AddComponent<Outline>();
        }
        else
        {
            outline.enabled = true;
        }

        bool containsLatin = displayName.Any(character =>
            (character >= 'A' && character <= 'Z') || (character >= 'a' && character <= 'z'));
        float outlineDistance = containsLatin ? 3f : 2f;
        outline.effectColor = new Color(0f, 0f, 0f, containsLatin ? 0.92f : 0.75f);
        outline.effectDistance = new Vector2(outlineDistance, -outlineDistance);
        
        float scale = (MapZoomLimit.Full-MoveCamera.instance.main_camera.orthographicSize+100)*0.001f*3;
        plateText.forceScale((scale > 0.4f ? 0.5f : scale * 1.25f) * Vector2.one);
        plateText._background_image.enabled = SimplifiedNameplatesEnabled;
        plateText._text_name.color = Color.white;
        
        plateText.priority_population = pMetaObject.units.Count;
        plateText._show_icon_species = false;
        plateText._show_banner_kingdom = false;
        plateText._show_banner_clan = false;
        plateText.transform.SetAsLastSibling();
        plateText.nano_object = empire.CoreKingdom;
    }

    private static Vector3 GetEmpireDisplayPosition(Empire empire)
    {
        if (empire == null)
        {
            return new Vector2(99, 99);
        }
        long empireId = empire.id;
        float now = Time.unscaledTime;
        if (!IsCameraMoving()
            && _empire_position_cache.TryGetValue(empireId, out Vector3 cachedPosition)
            && _empire_position_cache_time.TryGetValue(empireId, out float cachedTime)
            && now - cachedTime <= 0.25f)
        {
            return cachedPosition;
        }

        List<City> cities = empire.AllCities();
        Vector3 fallback = empire.CoreKingdom?.capital?.city_center ?? new Vector2(99, 99);
        if (cities == null || cities.Count <= 0)
        {
            _empire_position_cache[empireId] = fallback;
            _empire_position_cache_time[empireId] = now;
            return fallback;
        }
        Vector3 result = GetDominantCitiesDisplayPosition(cities, fallback);
        _empire_position_cache[empireId] = result;
        _empire_position_cache_time[empireId] = now;
        return result;
    }

    // Nameplates belong to the principal landmass; detached possessions must not pull them across the map.
    private static Vector3 GetDominantCitiesDisplayPosition(List<City> cities, Vector3 fallback)
    {
        if (cities == null || cities.Count <= 0)
        {
            return fallback;
        }

        _empire_city_members.Clear();
        _empire_city_visited.Clear();
        _empire_component_cities.Clear();
        _empire_best_component_cities.Clear();
        for (int i = 0; i < cities.Count; i++)
        {
            City city = cities[i];
            if (city == null || city.isRekt()) continue;
            _empire_city_members.Add(city.getID());
        }

        if (_empire_city_members.Count <= 0)
        {
            return fallback;
        }

        int bestWeight = -1;
        for (int i = 0; i < cities.Count; i++)
        {
            City start = cities[i];
            if (start == null || start.isRekt() || !_empire_city_visited.Add(start.getID())) continue;
            _empire_component_cities.Clear();
            _empire_city_queue.Clear();
            _empire_city_queue.Enqueue(start);
            int componentWeight = 0;
            while (_empire_city_queue.Count > 0)
            {
                City city = _empire_city_queue.Dequeue();
                _empire_component_cities.Add(city);
                componentWeight += city.zones?.Count ?? 0;
                if (city.neighbours_cities == null) continue;
                foreach (City neighbour in city.neighbours_cities)
                {
                    if (neighbour == null || neighbour.isRekt() ||
                        !_empire_city_members.Contains(neighbour.getID()) ||
                        !_empire_city_visited.Add(neighbour.getID())) continue;
                    _empire_city_queue.Enqueue(neighbour);
                }
            }
            if (componentWeight <= bestWeight) continue;
            bestWeight = componentWeight;
            _empire_best_component_cities.Clear();
            _empire_best_component_cities.AddRange(_empire_component_cities);
        }

        if (_empire_best_component_cities.Count <= 0) return fallback;

        float avgX = 0f;
        float avgY = 0f;
        int zoneCount = 0;
        TileZone nearestZone = null;
        float nearestDist = float.MaxValue;

        for (int i = 0; i < _empire_best_component_cities.Count; i++)
        {
            City city = _empire_best_component_cities[i];
            if (city == null || city.isRekt() || city.zones == null) continue;

            for (int j = 0; j < city.zones.Count; j++)
            {
                TileZone zone = city.zones[j];
                if (zone?.centerTile == null) continue;
                avgX += zone.centerTile.posV3.x;
                avgY += zone.centerTile.posV3.y;
                zoneCount++;
            }
        }

        if (zoneCount <= 0)
        {
            return _empire_best_component_cities[0]?.city_center ?? fallback;
        }

        avgX /= zoneCount;
        avgY /= zoneCount;

        for (int i = 0; i < _empire_best_component_cities.Count; i++)
        {
            City city = _empire_best_component_cities[i];
            if (city == null || city.isRekt() || city.zones == null) continue;

            for (int j = 0; j < city.zones.Count; j++)
            {
                TileZone zone = city.zones[j];
                if (zone?.centerTile == null) continue;
                float dist = Toolbox.SquaredDist(zone.centerTile.posV3.x, zone.centerTile.posV3.y, avgX, avgY);
                if (dist < nearestDist)
                {
                    nearestDist = dist;
                    nearestZone = zone;
                }
            }
        }

        if (nearestZone?.centerTile != null)
        {
            Vector3 center = nearestZone.centerTile.posV3;
            center.y += 2f;
            return center;
        }

        return _empire_best_component_cities[0]?.city_center ?? fallback;
    }

}
