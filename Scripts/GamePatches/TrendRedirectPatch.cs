using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版「图表对比」窗口(chart_comparer)改道到模组的走势窗口；走势窗口左栏的"原版窗口"走 OpenVanilla
public class TrendRedirectPatch : VanillaWindowRedirect
{
    protected override string VanillaId => "chart_comparer";

    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return TrendWindow.Open();
#endif
    }

#if !EC_SERVER
    public static void OpenVanilla() => ShowVanilla("chart_comparer");
#endif
}
