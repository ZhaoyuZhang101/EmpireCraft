using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"战争"窗口改道到模组的战争窗口：战争列表、战争徽标、各窗口里的战争链接都走这里；
// 战争窗口左栏的"原版战争窗口"按钮走 OpenVanilla
public class WarWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "war";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
        War war = SelectedMetas.selected_war;
        if (war?.data == null || EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(war)) return false;
        WarInfoWindow.Open(war);
        return true;
    }

    public static void OpenVanilla(War war)
    {
        if (war?.data != null) SelectedMetas.selected_war = war;
        ShowVanilla(Id);
    }
}
