using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版"语言"窗口改道到模组的语言窗口：人物、城市、王国窗口里的语言一行、语言列表都走这里。
// 语言窗口左栏的"原版窗口"走 OpenVanilla
public class LanguageWindowRedirectPatch : VanillaWindowRedirect
{
    private const string Id = "language";

    protected override string VanillaId => Id;

    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return LanguageInfoWindow.Open(SelectedMetas.selected_language);
#endif
    }

#if !EC_SERVER
    public static void OpenVanilla(Language language)
    {
        if (language?.data == null || language.isRekt()) return;
        SelectedMetas.selected_language = language;
        ShowVanilla(Id);
    }
#endif
}
