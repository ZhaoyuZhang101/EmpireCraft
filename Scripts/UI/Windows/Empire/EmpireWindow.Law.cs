using EmpireCraft.Scripts.Layer;

namespace EmpireCraft.Scripts.UI.Windows
{
    // 律法页、天平页的入口；内容见 Shell/Pages 的 LawPage、ScalesPage(独立王国的国务窗口共用)
    public partial class EmpireWindow
    {
        // 直接打开某帝国的律法页(独立王国的律法页遇到帝国治下的国家时转到这里)
        public static void OpenLaw(Empire empire) => Open(empire, "empire_law");

        // 天平页(国务窗口对帝国中央转到这里，见 KingdomOverviewWindow)
        public static void OpenScales(Empire empire) => Open(empire, "empire_scales");
    }
}
