using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"军队"窗口改道到模组的军事页并定位到这支军所属的城：城市与王国窗口里的军队一行、军队列表都走这里，
// 同地图上点兵牌进的是同一页(见 CorpsMapRenderer)。没有主的军队(野怪、中立)照旧开原版窗口
public class ArmyWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "army";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        Army army = SelectedMetas.selected_army;
        if (army?.data == null || army.isRekt()) return false;
        Kingdom kingdom = army.getKingdom();
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.isNeutral() ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return false;
        long city = army.getCity()?.data != null ? army.getCity().id : -1L;
        Empire empire = kingdom.GetEmpire();
        if (empire?.CoreKingdom != null && !empire.isRekt()) EmpireWindow.OpenMilitary(empire, null, city);
        else KingdomOverviewWindow.OpenMilitary(kingdom, null, city);
        return true;
#endif
    }
}
