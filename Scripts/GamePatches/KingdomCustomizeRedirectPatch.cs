using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"自定义王国"窗口改道到模组的旗帜与颜色窗口：原版窗口改的是原版旗的底纹、纹章，
// 而挂生成旗的国(见 KingdomFlagSystem)那面原版旗哪儿都不显示了。原始政体、部落、穿越政权仍挂原版旗，照旧开原版窗口。
// 帝国设置里的"更改颜色"(EmpireColorPatch.Open)也是开这个原版窗口，一并走到这里
public class KingdomCustomizeRedirectPatch : VanillaWindowRedirect
{
    protected override string VanillaId => "kingdom_customize";

    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return MetaColorWindow.OpenKingdom(SelectedMetas.selected_kingdom);
#endif
    }
}
