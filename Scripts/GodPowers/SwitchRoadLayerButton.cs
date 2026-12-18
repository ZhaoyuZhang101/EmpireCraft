namespace EmpireCraft.Scripts.GodPowers;

// 路网开关(用户 2026-12-19 "路网可以隐藏吗"，问答定"两样都做"：远看自动变淡，另加这个开关能全藏)：
// 关掉后地图上不画道路(见 UI.Components.RoadOverlay)；选用道路工具(RoadPowers 三样)时照常显示，画、擦、连路看得见。
// 与战声一样随玩家设置保存，换存档不用重开，默认开
public static class SwitchRoadLayerButton
{
    public const string PowerId = "road_layer", Option = "switch_road_layer";

    public static bool On => !PlayerConfig.dict.TryGetValue(Option, out PlayerOptionData option) || option.boolVal;

    // 该不该画路网：开着，或正选着道路工具
    public static bool Shown => On || RoadPowers.Selected;

    public static void init()
    {
        // OptionAsset 要自己登记(理由见 SwitchBattleSoundButton)
        if (!AssetManager.options_library.has(Option))
            AssetManager.options_library.add(new OptionAsset { id = Option, type = OptionType.Bool, default_bool = true });
        if (!PlayerConfig.dict.ContainsKey(Option))
            PlayerConfig.instance.data.add(new PlayerOptionData(Option) { boolVal = true });
        AssetManager.powers.add(new GodPower
        {
            id = PowerId,
            name = PowerId,
            toggle_name = Option
        });
    }
}
