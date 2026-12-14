using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"同盟"窗口改道到外交窗口的「同盟」页(焦点是盟主)：城市与王国窗口里的同盟一行、同盟列表、邦交图层点同盟都走这里
public class AllianceWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "alliance";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        Alliance alliance = SelectedMetas.selected_alliance;
        if (!AllianceChronicle.Alive(alliance) || AllianceChronicle.Leader(alliance) == null) return false;
        DiplomacyWindow.OpenAlliance(alliance);
        return true;
#endif
    }
}
