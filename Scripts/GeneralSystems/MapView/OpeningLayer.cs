#if !EC_SERVER
using EmpireCraft.Scripts.GodPowers;

namespace EmpireCraft.Scripts.GeneralSystems;

// 刚进游戏自动打开帝国图层：每次启动只做一次，之后切到别的图层、换地图、读档都不再动它
public static class OpeningLayer
{
    private static bool _opened;

    public static void Tick()
    {
        if (_opened || World.world?.zone_calculator == null || !Config.game_loaded || SmoothLoader.isLoading() ||
            PowerButtonSelector.instance == null) return;
        _opened = true;
        FlagMapButton.ShowEmpireLayer();
        PowerButtonSelector.instance.checkToggleIcons();
    }
}
#endif
