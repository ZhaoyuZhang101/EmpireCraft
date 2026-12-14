using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"家族"窗口改道到模组的家族窗口(世系树)：只管有智慧种族的家族，兽群照旧开原版窗口。
// 家族窗口左栏的"原版窗口"走 OpenVanilla
public class FamilyWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "family";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return FamilyInfoWindow.Open(SelectedMetas.selected_family);
#endif
    }

#if !EC_SERVER
    public static void OpenVanilla(Family family)
    {
        if (family?.data == null || family.isRekt()) return;
        SelectedMetas.selected_family = family;
        ShowVanilla(Id);
    }
#endif
}
