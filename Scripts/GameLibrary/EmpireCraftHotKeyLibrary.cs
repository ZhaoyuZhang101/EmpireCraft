using System;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using HarmonyLib;
using UnityEngine;

namespace EmpireCraft.Scripts.GameLibrary;

public static class EmpireCraftHotKeyLibrary
{
    public static HotkeyAsset EmpireLayer;
    public static HotkeyAsset KingdomTitleLayer;
    public static MetaType[] _meta_zones = new MetaType[12]
    {
        MetaType.Army,
        MetaType.Alliance,
        MetaTypeExtension.KingdomTitle,
        MetaTypeExtension.Empire,
        MetaType.Kingdom,
        MetaType.City,
        MetaType.Clan,
        MetaType.Religion,
        MetaType.Culture,
        MetaType.Language,
        MetaType.Family,
        MetaType.Subspecies
    };
    public static void init()
    {
        var lib = AssetManager.hotkey_library;
        lib._meta_zones = _meta_zones;
        EmpireLayer = lib.add(new HotkeyAsset
        {
            id = "empire_layer",
            // 原版 E 是缩小镜头、T 是附身时说话，错开
            default_key_1 = KeyCode.B,
            check_window_not_active = true,
            check_controls_locked = true,
            just_pressed_action = delegate
            {
                ToggleLayer(MetaTypeExtension.Empire);
            }
        });
        KingdomTitleLayer = lib.add(new HotkeyAsset
        {
            id = "kingdom_title_layer",
            default_key_1 = KeyCode.L,
            check_window_not_active = true,
            check_controls_locked = true,
            just_pressed_action = delegate
            {
                ToggleLayer(MetaTypeExtension.KingdomTitle);
            }
        });
    }
    // 按图层本身认，不按 _meta_zones 里的序号：那张表是 Z/X 轮换用的，一改顺序序号就指错图层
    public static void ToggleLayer(MetaType layer)
    {
        MetaTypeAsset asset = AssetManager.meta_type_library.getAsset(layer);
        AssetManager.powers.get(asset.power_option_zone_id).toggle_action(asset.power_option_zone_id);
        PowerButtonSelector.instance.checkToggleIcons();
        GodPower pPower = AssetManager.powers.get(asset.power_option_zone_id);
        WorldTip.instance.showToolbarText(pPower);
    }
}