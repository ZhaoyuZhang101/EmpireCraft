using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 焦点国是近代的主权国家时，「双边」「操作」收进「邦交」，另添危机、公会、谍报、革命四页(画在 EmbassyPage)
public partial class DiplomacyWindow
{
    private readonly EmbassyPage _embassy;

    public DiplomacyWindow() => _embassy = new EmbassyPage(Refresh, Choose) { Enter = () => _page = Page.Envoys };

    private static Empire Sovereign(Kingdom kingdom) =>
        kingdom?.GetEmpire() is { } empire && empire.CoreKingdom == kingdom && WorldOrderSystem.Sovereign(empire) ? empire : null;

    private bool Modern => Alive(_focus) && Sovereign(_focus) != null;

    // 焦点换成不是近代国家的，近代的页就没有了；反过来旧页照样能看
    private void SettlePage()
    {
        if (_page >= Page.Envoys && !Modern) _page = _page == Page.Envoys ? Page.Bilateral : Page.Overview;
        if (_page == Page.Alliance && !(Alive(_focus) && _focus.hasAlliance())) _page = Page.Overview;
        if (_page == Page.Revolution && !EmbassyPage.RevolutionRelevant(Sovereign(_focus))) _page = Page.Overview;
    }

    // 左栏亮着哪一项：双边、操作在近代归在邦交里
    private Page RailPage => Modern && _page is Page.Bilateral or Page.Actions ? Page.Envoys : _page;

    private (string, bool, UnityAction)[] OldTabs() => new (string, bool, UnityAction)[]
    {
        (LM.Get("diplomacy_map_mode_opinion"), _page == Page.Bilateral, () => Go(Page.Bilateral)), (LM.Get(PageKey(Page.Actions)), _page == Page.Actions, () => Go(Page.Actions))
    };

    private (string, bool, UnityAction)[] PairChips()
    {
        if (!Modern) return Array.Empty<(string, bool, UnityAction)>();
        _embassy.Pair(Sovereign(_focus), _other?.GetEmpire());
        return _embassy.EnvoyChips(OldTabs());
    }

    private void DrawEmbassy(Pane page)
    {
        _embassy.Pair(Sovereign(_focus), _other?.GetEmpire());
        switch (_page)
        {
            case Page.Crises: _embassy.DrawCrises(page); break;
            case Page.League: _embassy.DrawLeague(page); break;
            case Page.Intel: _embassy.DrawIntel(page); break;
            case Page.Revolution: _embassy.DrawRevolution(page); break;
            default: _embassy.DrawEnvoys(page, OldTabs()); break;
        }
    }
}
