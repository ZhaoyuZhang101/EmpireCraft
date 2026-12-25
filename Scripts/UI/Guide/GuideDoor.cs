using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Guide;

// 教程里"打开""带我去"的去处，写在 Guide.json 的 open 里：
// layer:<图层> 切到那个图层；win:<窗口名>；empire:<页>、realm:<页> 开最强一国的那一页；
// power:<按钮编号> 收起窗口，地图上把那个按钮指出来；category:<分类> 打开神力栏的那一类；其余是单个窗口(见 Window)
public static class GuideDoor
{
    // 按钮上的字、点了做什么；去不了(还没有帝国、没有这个按钮)时 act 为空，按钮灰着
    public static bool Find(string door, out string label, out UnityAction act)
    {
        label = LM.Get("guide_open");
        act = null;
        if (string.IsNullOrEmpty(door)) return false;
        int cut = door.IndexOf(':');
        string kind = cut < 0 ? door : door.Substring(0, cut), target = cut < 0 ? "" : door.Substring(cut + 1);
        Empire empire = GuideSteps.StrongestEmpire();
        Kingdom realm = GuideSteps.StrongestRealm();
        switch (kind)
        {
            case "layer":
                MetaType layer = Layer(target);
                if (layer != MetaType.None) act = () => ShowLayer(layer);
                break;
            case "win":
                act = () => ScrollWindow.showWindow(target);
                break;
            case "empire":
                if (empire != null) act = () => EmpireWindow.Open(empire, target);
                break;
            case "realm":
                if (realm != null) act = () => KingdomOverviewWindow.Open(realm, target);
                break;
            case "power":
                label = LM.Get("guide_lead");
                if (MainTab.TryFindButton(target, out PowerButton _, out PowerButton _)) act = () => Lead(target);
                break;
            case "category":
                label = LM.Get("guide_lead");
                act = () => LeadCategory(target);
                break;
            default:
                act = Window(kind, empire, realm);
                break;
        }
        return true;
    }

    private static UnityAction Window(string kind, Empire empire, Kingdom realm)
    {
        if (kind == "desk") return DeJureDeskScreen.Open;
        if (kind == "ideology") return () => IdeologyInfoWindow.Open();
        if (realm == null) return null;
        switch (kind)
        {
            case "tech":
                return () => TechWindow.Open(realm);
            case "inst":
                return empire != null ? () => InstitutionWindow.Open(empire) : () => InstitutionWindow.Open(realm);
            case "regime": return () => RegimeWindow.Open(realm);
            case "diplomacy": return () => DiplomacyWindow.Open(realm);
            case "market": return () => MarketWindow.Open(realm);
            case "city":
                City capital = realm.capital;
                return capital?.data == null || capital.isRekt() ? null : () => CityOverviewWindow.Open(capital);
            case "throne":
                // 正闹王位之争的一国，没有就灰着
                foreach (Kingdom kingdom in World.world.kingdoms.list)
                    if (kingdom?.data != null && !kingdom.isRekt() && ThroneWarSystem.Of(kingdom) != null)
                        return () => KingdomOverviewWindow.Open(kingdom, Shell.Pages.ThronePage.Id);
                return null;
            default: return null;
        }
    }

    private static MetaType Layer(string name) => name switch
    {
        "empire" => MetaTypeExtension.Empire,
        "title" => MetaTypeExtension.KingdomTitle,
        "tianxia" => MetaTypeExtension.Tianxia,
        "gentry" => MetaTypeExtension.Gentry,
        "governance" => MetaTypeExtension.Governance,
        "edification" => MetaTypeExtension.Edification,
        "wealth" => MetaTypeExtension.Wealth,
        "market" => MetaTypeExtension.Market,
        "city" => MetaTypeExtension.CityView,
        "ideology" => MetaTypeExtension.Ideology,
        "culture" => MetaType.Culture,
        _ => MetaType.None
    };

    public static void ShowLayer(MetaType layer)
    {
        ScrollWindow.hideAllEvent();
        if (World.world.getCachedMapMetaAsset()?.map_mode != layer) EmpireCraftHotKeyLibrary.ToggleLayer(layer);
    }

    private static void Lead(string power)
    {
        ScrollWindow.hideAllEvent();
        MainTab.Reveal(power);
        GuideCard.Point(power);
    }

    private static void LeadCategory(string id)
    {
        ScrollWindow.hideAllEvent();
        MainTab.OpenTab();
        PowerCategories.Select(id);
    }
}
