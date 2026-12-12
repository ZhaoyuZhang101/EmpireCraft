using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"王国"窗口改道到模组的国情窗口：不管从地图、铭牌、列表还是别的窗口点一国，开的都是同一个界面
// (以前帝国图层开国情、王国图层开原版窗口、属国页又开原版窗口，同一国看到两套界面)。
// 原版窗口才有的旗帜、特质等，从国情窗口左栏的"原版王国界面"进(OpenVanilla)
public class KingdomWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "kingdom";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
        Kingdom kingdom = SelectedMetas.selected_kingdom;
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.isNeutral() ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return false;
        KingdomOverviewWindow.Open(kingdom);
        return true;
    }

    public static void OpenVanilla(Kingdom kingdom)
    {
        if (kingdom?.data != null) SelectedMetas.selected_kingdom = kingdom;
        ShowVanilla(Id);
    }
}
