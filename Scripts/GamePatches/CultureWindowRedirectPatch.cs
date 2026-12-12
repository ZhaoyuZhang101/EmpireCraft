using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Windows;
using HarmonyLib;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"文化"窗口改道到模组的文化窗口：选中的原版文化能对应到一个模组文化就打开 CultureInfoWindow；
// 模组文化窗口里的"原版文化窗口"按钮走 OpenVanilla
public class CultureWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "culture";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
        string culture = CulturePatch.GetInjectedCultureName(GetSelectedCulture());
        if (!CultureService.IsValidCulture(culture)) return false;
        CultureInfoWindow.Open(culture);
        return true;
    }

    public static void OpenVanilla(string culture)
    {
        Culture native = CultureService.GetNativeCultureObject(culture);
        if (native != null) SetSelectedCulture(native);
        ShowVanilla(Id);
    }

    // 原版"当前选中的文化"。用反射读写，避免游戏版本字段名不同时整个模组编译失败
    private static Culture GetSelectedCulture()
    {
        Traverse selected = Traverse.Create(typeof(SelectedMetas));
        if (selected.Field("selected_culture").FieldExists()) return selected.Field("selected_culture").GetValue<Culture>();
        if (selected.Property("selected_culture").PropertyExists())
            return selected.Property("selected_culture").GetValue<Culture>();
        return null;
    }

    private static void SetSelectedCulture(Culture culture)
    {
        Traverse selected = Traverse.Create(typeof(SelectedMetas));
        if (selected.Field("selected_culture").FieldExists()) selected.Field("selected_culture").SetValue(culture);
        else if (selected.Property("selected_culture").PropertyExists())
            selected.Property("selected_culture").SetValue(culture);
    }
}
