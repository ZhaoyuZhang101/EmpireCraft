using EmpireCraft.Scripts.GeneralSystems;

namespace EmpireCraft.Scripts.GodPowers;

// 「国旗」图层按钮(见 SmoothBorders.Flags)：点开 = 切到帝国图层模式一并铺旗，再点 = 收起旗、留在帝国图层；
// 换到别的图层、帝国图层换了模式，铺旗自己关、按钮跟着灭
public static class FlagMapButton
{
    public const string PowerId = "flag_map", ToggleName = "switch_flag_map";
    // 「隐藏铭牌」：国旗图层铺着时不画铭牌与地图上的国名(见 SmoothBorders.FlagLabelsHidden)
    public const string LabelsPowerId = "flag_map_labels", LabelsToggleName = "switch_flag_map_labels";
    private const string EmpirePower = "Empire_layer";

    public static void init()
    {
        AssetManager.powers.add(new GodPower
        {
            id = PowerId,
            name = PowerId,
            toggle_name = ToggleName,
            toggle_action = Toggle
        });
        SmoothBorders.FlagFillChanged += Sync;
        AssetManager.powers.add(new GodPower
        {
            id = LabelsPowerId,
            name = LabelsPowerId,
            toggle_name = LabelsToggleName,
            toggle_action = ToggleLabels
        });
    }

    // 这时开关还是点之前的值(加载器接在后面才翻)
    private static void ToggleLabels(string pPower) => SmoothBorders.SetFlagHideLabels(!PlayerConfig.dict[LabelsToggleName].boolVal);

    // 开关的值存在玩家设置里、跨局留着：进游戏后头一回用到时对上
    public static void Restore()
    {
        if (PlayerConfig.dict.TryGetValue(LabelsToggleName, out PlayerOptionData option)) SmoothBorders.SetFlagHideLabels(option.boolVal);
        // 铺旗本身不跨局留(离开帝国图层就关)：按钮记的值清掉
        if (PlayerConfig.dict.TryGetValue(ToggleName, out PlayerOptionData fill) && fill.boolVal != SmoothBorders.FlagFill)
            fill.boolVal = SmoothBorders.FlagFill;
    }

    private static void Toggle(string pPower)
    {
        // 这时开关还是点之前的值：加载器接在这个动作后面才翻它(PowerButtonCreator.CreateToggleButton)
        bool on = !PlayerConfig.dict[ToggleName].boolVal;
        _toggling = true;
        try
        {
            if (on) ShowEmpireLayer();
            SmoothBorders.SetFlagFill(on);
        }
        finally
        {
            _toggling = false;
        }
    }

    // 帝国图层没开着、或不在模式一：当作点了一下帝国图层按钮切过去(别的图层跟着关、按钮图标跟着变)
    private static void ShowEmpireLayer()
    {
        GodPower power = AssetManager.powers.get(EmpirePower);
        if (power?.toggle_action == null || !PlayerConfig.dict.TryGetValue(power.toggle_name, out PlayerOptionData option)) return;
        if (option.boolVal && option.intVal == 0) return;
        option.boolVal = false;
        option.intVal = 0;
        power.toggle_action(power.id);
    }

    // 铺旗被自动关了(离开帝国图层)：开关记的值、按钮图标对上
    private static void Sync()
    {
        // 正在处理这个按钮自己的点击：值由点击流程接着翻，不在这里改
        if (_toggling) return;
        if (!PlayerConfig.dict.TryGetValue(ToggleName, out PlayerOptionData option) || option.boolVal == SmoothBorders.FlagFill) return;
        option.boolVal = SmoothBorders.FlagFill;
        PowerButtonSelector.instance?.checkToggleIcons();
    }

    private static bool _toggling;
}
