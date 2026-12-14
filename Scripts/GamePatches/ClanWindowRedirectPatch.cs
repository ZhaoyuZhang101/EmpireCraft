using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"氏族"窗口改道到模组的宗族窗口：人物窗口、城市与王国窗口里的氏族一行、氏族列表都走这里；
// 只管对得上模组宗族的氏族，对不上的照旧开原版窗口。宗族窗口左栏的"原版窗口"走 OpenVanilla
public class ClanWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "clan";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
#if EC_SERVER
        Clan clan = null;
#else
        Clan clan = SelectedMetas.selected_clan;
#endif
        if (clan?.data == null || clan.isRekt()) return false;
        SpecificClan specific = clan.GetSpecificClan();
        if (specific == null) return false;
        SpecificClanWindow.ShowClan(specific);
        return true;
    }

    // 模组宗族对着的原版氏族(族人都不在地图上时没有)
    public static Clan VanillaOf(SpecificClan specific)
    {
        if (specific == null || World.world?.clans == null) return null;
        foreach (Clan clan in World.world.clans.list)
            if (clan?.data != null && !clan.isRekt() && clan.GetSpecificClan() == specific) return clan;
        return null;
    }

    public static void OpenVanilla(Clan clan)
    {
        if (clan?.data == null || clan.isRekt()) return;
#if !EC_SERVER
        SelectedMetas.selected_clan = clan;
#endif
        ShowVanilla(Id);
    }
}
