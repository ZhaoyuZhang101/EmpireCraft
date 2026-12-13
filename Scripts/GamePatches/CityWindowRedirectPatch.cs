#if !EC_SERVER
using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 点城市改道到模组的城市窗口(CityOverviewWindow)：改道的机关见 VanillaWindowRedirect。
// 城市窗口左栏的「原版界面」走 OpenVanilla，看书籍、装备、家族这些没搬过来的
public class CityWindowRedirectPatch : VanillaWindowRedirect
{
    protected override string VanillaId => "city";

    protected override bool TryOpen()
    {
        City city = SelectedMetas.selected_city;
        if (city?.data == null || city.isRekt() || city.kingdom == null || city.kingdom.isNeutral() ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.OwnsObject(city)) return false;
        CityOverviewWindow.Open(city);
        return true;
    }

    public static void OpenVanilla(City city)
    {
        if (city?.data != null) SelectedMetas.selected_city = city;
        ShowVanilla("city");
    }
}
#endif
