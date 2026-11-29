using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GodPowers;

// 神力栏营建页「公司」(用户 2026-11-29 "目前的入口实在是太隐蔽, 一般人真找不到")：
// 点在厂区上打开经营它的那家公司，点城的地界打开公司窗口的城市页并选好这座城(见 CompanyWindow)
public static class CompanyPower
{
    public const string Id = "companies";

    public static void Init()
    {
        if (AssetManager.powers.get(Id) != null) return;
        AssetManager.powers.add(new GodPower { id = Id, name = Id, click_action = Click });
    }

    private static bool Click(WorldTile tile, string power)
    {
        if (FactorySystem.At(tile) is { } site && CompanySystem.Of(site) is { } company)
        {
            CompanyWindow.Open(company);
            return true;
        }
        City city = tile?.zone?.city;
        if (city?.data == null || city.isRekt())
        {
            WorldTip.showNow(LM.Get("company_power_no_city"), false, "top", 2f);
            return false;
        }
        CompanyWindow.OpenCity(city);
        return true;
    }
}
