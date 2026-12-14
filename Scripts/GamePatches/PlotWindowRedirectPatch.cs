using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"谋划"窗口改道到模组的谋划窗口(谋局)：只是还照原版走的那些谋划；模组自己的谋划在国情窗口的谋划页。
// 窗口左栏的"原版窗口"走 OpenVanilla
public class PlotWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "plot";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return PlotInfoWindow.Open(SelectedMetas.selected_plot);
#endif
    }

#if !EC_SERVER
    public static void OpenVanilla(Plot plot)
    {
        if (plot?.data == null || plot.isRekt()) return;
        SelectedMetas.selected_plot = plot;
        ShowVanilla(Id);
    }
#endif
}
