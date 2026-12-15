using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版同盟、宗族、文化、家族、语言、宗教、亚种七个"自定义"窗口改道到模组的徽记窗口。
// 改道按窗口 id 登记，一个 id 一个类；徽记窗口左栏的"原版窗口"走 OpenVanilla。王国的另见 KingdomCustomizeRedirectPatch
public abstract class EmblemRedirectPatch : VanillaWindowRedirect
{
    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return EmblemWindow.Open(EmblemWindow.SelectedOf(VanillaId));
#endif
    }

#if !EC_SERVER
    public static void OpenVanilla(string id) => ShowVanilla(id);
#endif
}

public class AllianceCustomizeRedirectPatch : EmblemRedirectPatch { protected override string VanillaId => "alliance_customize"; }
public class ClanCustomizeRedirectPatch : EmblemRedirectPatch { protected override string VanillaId => "clan_customize"; }
public class CultureCustomizeRedirectPatch : EmblemRedirectPatch { protected override string VanillaId => "culture_customize"; }
public class FamilyCustomizeRedirectPatch : EmblemRedirectPatch { protected override string VanillaId => "family_customize"; }
public class LanguageCustomizeRedirectPatch : EmblemRedirectPatch { protected override string VanillaId => "language_customize"; }
public class ReligionCustomizeRedirectPatch : EmblemRedirectPatch { protected override string VanillaId => "religion_customize"; }
public class SubspeciesCustomizeRedirectPatch : EmblemRedirectPatch { protected override string VanillaId => "subspecies_customize"; }
