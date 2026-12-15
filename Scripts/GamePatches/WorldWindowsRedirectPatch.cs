using EmpireCraft.Scripts.UI.Windows;

namespace EmpireCraft.Scripts.GamePatches;

// 原版的世界法则、世界信息/纪事/时代/知识、收藏的人物/器物与器物详情，改道到模组的法则、天下、藏品三个窗口。
// 改道按窗口 id 登记，一个 id 一个类；三个窗口左栏的"原版窗口"走 OpenVanilla。
// 原版"统计"是跨世界的游戏总计、图表对比、界面语言都不接管。
public abstract class WorldWindowsRedirectPatch : VanillaWindowRedirect
{
    protected override bool TryOpen()
    {
#if EC_SERVER
        return false;
#else
        return Open();
#endif
    }

#if !EC_SERVER
    protected abstract bool Open();

    public static void OpenVanilla(string id) => ShowVanilla(id);
#endif
}

public class WorldLawsRedirectPatch : WorldWindowsRedirectPatch
{
    protected override string VanillaId => "world_laws";
#if !EC_SERVER
    protected override bool Open() => LawsWindow.Open();
#endif
}

public class WorldInfoRedirectPatch : WorldWindowsRedirectPatch
{
    protected override string VanillaId => "world_info";
#if !EC_SERVER
    protected override bool Open() => WorldAffairsWindow.Open(WorldAffairsWindow.Overview);
#endif
}

public class WorldHistoryRedirectPatch : WorldWindowsRedirectPatch
{
    protected override string VanillaId => "world_history";
#if !EC_SERVER
    protected override bool Open() => WorldAffairsWindow.Open(WorldAffairsWindow.Chronicle);
#endif
}

public class WorldAgesRedirectPatch : WorldWindowsRedirectPatch
{
    protected override string VanillaId => "world_ages";
#if !EC_SERVER
    protected override bool Open() => WorldAffairsWindow.Open(WorldAffairsWindow.Ages);
#endif
}

public class KnowledgeListRedirectPatch : WorldWindowsRedirectPatch
{
    protected override string VanillaId => "list_knowledge";
#if !EC_SERVER
    protected override bool Open() => WorldAffairsWindow.Open(WorldAffairsWindow.Knowledge);
#endif
}

public class FavoriteUnitsRedirectPatch : WorldWindowsRedirectPatch
{
    protected override string VanillaId => "list_favorite_units";
#if !EC_SERVER
    protected override bool Open() => CollectionWindow.Open(CollectionWindow.People);
#endif
}

public class FavoriteItemsRedirectPatch : WorldWindowsRedirectPatch
{
    protected override string VanillaId => "list_favorite_items";
#if !EC_SERVER
    protected override bool Open() => CollectionWindow.Open(CollectionWindow.Items);
#endif
}

public class ItemWindowRedirectPatch : WorldWindowsRedirectPatch
{
    protected override string VanillaId => "item";
#if !EC_SERVER
    protected override bool Open() => SelectedMetas.selected_item != null && CollectionWindow.Open(CollectionWindow.Items, SelectedMetas.selected_item);
#endif
}
