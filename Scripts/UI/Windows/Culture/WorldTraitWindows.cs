using EmpireCraft.Scripts.UI.Shell;

namespace EmpireCraft.Scripts.UI.Windows;

// 语言、物种的特质增删(各自窗口「特质」卡的「编辑」)，版式与规矩见 TraitPickWindow、TraitEditWindow
public class LanguageTraitWindow : TraitEditWindow<LanguageTraitWindow, LanguageTrait>
{
    private static Language _asked;
    private Language _language;

    public static void Open(Language language) => Enter(() => _asked = language);

    protected override void OnOpen()
    {
        base.OnOpen();
        _language = _asked;
    }

    protected override bool Ready => _language?.data != null && !_language.isRekt();
    protected override AssetLibrary<LanguageTrait> Library => AssetManager.language_traits;
    protected override ITraitsOwner<LanguageTrait> Owner => _language;

    protected override RealmShell.RailHead Head() => new()
    {
        Centered = true, Icon = ShellArt.Icon("open_book"), Nation = (UnityEngine.Color32)_language.getColor().getColorMain(), Name = _language.data.name, Line = OwnedLine
    };
}

public class SubspeciesTraitWindow : TraitEditWindow<SubspeciesTraitWindow, SubspeciesTrait>
{
    private static Subspecies _asked;
    private Subspecies _subspecies;

    public static void Open(Subspecies subspecies) => Enter(() => _asked = subspecies);

    protected override void OnOpen()
    {
        base.OnOpen();
        _subspecies = _asked;
    }

    protected override bool Ready => _subspecies?.data != null && !_subspecies.isRekt();
    protected override AssetLibrary<SubspeciesTrait> Library => AssetManager.subspecies_traits;
    protected override ITraitsOwner<SubspeciesTrait> Owner => _subspecies;

    protected override RealmShell.RailHead Head() => new()
    {
        Centered = true, Icon = _subspecies.getActorAsset()?.getSpriteIcon() ?? ShellArt.Icon("people"), Nation = (UnityEngine.Color32)_subspecies.getColor().getColorMain(),
        Name = _subspecies.data.name, Line = OwnedLine
    };

    // 这一种生物用不上的不列(同原版)
    protected override bool Offered(SubspeciesTrait trait)
    {
        ActorAsset asset = _subspecies.getActorAsset();
        return asset?.trait_filter_subspecies?.Contains(trait.id) != true && asset?.trait_group_filter_subspecies?.Contains(trait.group_id) != true;
    }

    protected override void Put(SubspeciesTrait trait)
    {
        base.Put(trait);
        _subspecies.eventGMO();
    }

    // 原版改过物种就记一笔，族中各人才跟着重算；记号(gmo)本身能除去，除它时不再记
    protected override void Take(SubspeciesTrait trait)
    {
        base.Take(trait);
        if (trait.id != "gmo") _subspecies.eventGMO();
    }
}
