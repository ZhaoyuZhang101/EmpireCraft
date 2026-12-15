using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版十二个列表窗口(王国、城市、同盟、战争、军队、宗族、家族、亚种、文化、宗教、语言、谋划)改道到模组的名录窗口，各进对应的一页。
// 改道按窗口 id 登记，一个 id 一个类；名录窗口左栏的"原版窗口"走 OpenVanilla
public abstract class RegistryRedirectPatch : VanillaWindowRedirect
{
    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return RegistryWindow.Open(RegistryWindow.KindOfVanilla(VanillaId));
#endif
    }

#if !EC_SERVER
    public static void OpenVanilla(string id) => ShowVanilla(id);
#endif
}

public class KingdomListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_kingdoms"; }
public class CityListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_cities"; }
public class AllianceListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_alliances"; }
public class WarListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_wars"; }
public class ArmyListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_armies"; }
public class ClanListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_clans"; }
public class FamilyListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_families"; }
public class SubspeciesListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_subspecies"; }
public class CultureListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_cultures"; }
public class ReligionListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_religions"; }
public class LanguageListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_languages"; }
public class PlotListRedirectPatch : RegistryRedirectPatch { protected override string VanillaId => "list_plots"; }
