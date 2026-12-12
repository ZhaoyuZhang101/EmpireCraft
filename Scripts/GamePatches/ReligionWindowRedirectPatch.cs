using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"宗教"窗口改道到模组的宗教窗口：图层地块、铭牌、人物/王国窗口里的宗教链接都走这里；
// 宗教窗口左栏的"原版宗教窗口"按钮走 OpenVanilla
public class ReligionWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "religion";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
        Religion religion = SelectedMetas.selected_religion;
        if (religion?.data == null || religion.isRekt() ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(religion)) return false;
        ReligionInfoWindow.Open(religion);
        return true;
    }

    public static void OpenVanilla(Religion religion)
    {
        if (religion?.data != null) SelectedMetas.selected_religion = religion;
        ShowVanilla(Id);
    }
}
