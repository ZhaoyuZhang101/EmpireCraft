using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"亚种"窗口改道到模组的亚种窗口(演化谱系)：人物、家族、城市窗口里的亚种一行、亚种列表都走这里。
// 窗口左栏的"原版窗口"走 OpenVanilla
public class SubspeciesWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "subspecies";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return SubspeciesInfoWindow.Open(SelectedMetas.selected_subspecies);
#endif
    }

#if !EC_SERVER
    public static void OpenVanilla(Subspecies subspecies)
    {
        if (subspecies?.data == null || subspecies.isRekt()) return;
        SelectedMetas.selected_subspecies = subspecies;
        ShowVanilla(Id);
    }
#endif
}
