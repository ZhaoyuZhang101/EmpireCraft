using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.UI.Windows;

// 语言、物种的特质增删(各自窗口「特质」卡的「编辑」)，文化、宗教、氏族、王国的(各自窗口左栏的「特质」)，版式与规矩见 TraitPickWindow、TraitEditWindow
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

// 文化：模组的一种文化可能对着好几个原版文化，一起改；记着的是文化名，原版对象随时会被回收重建
public class CultureTraitWindow : TraitEditWindow<CultureTraitWindow, CultureTrait>
{
    private static string _asked;
    private string _culture;

    public static bool CanEdit(string culture) => Natives(culture).Any();

    public static void Open(string culture) => Enter(() => _asked = culture);

    private static IEnumerable<Culture> Natives(string culture) => string.IsNullOrEmpty(culture) || World.world?.cultures == null
        ? Enumerable.Empty<Culture>()
        : World.world.cultures.Where(item => item?.data != null && !item.isRekt() && CulturePatch.GetInjectedCultureName(item) == culture);

    protected override void OnOpen()
    {
        base.OnOpen();
        _culture = _asked;
    }

    protected override bool Ready => CanEdit(_culture);
    protected override AssetLibrary<CultureTrait> Library => AssetManager.culture_traits;
    protected override ITraitsOwner<CultureTrait> Owner => Natives(_culture).FirstOrDefault();

    protected override RealmShell.RailHead Head() => new()
    {
        Centered = true, Icon = CultureIcons.Get(_culture), Nation = (UnityEngine.Color32)_culture.GetCultureColor(), Name = _culture.GetCultureTranslate(), Line = OwnedLine
    };

    protected override void Put(CultureTrait trait)
    {
        foreach (Culture culture in Natives(_culture).ToList())
        {
            culture.traitModifiedEvent();
            culture.addTrait(trait, true);
        }
    }

    protected override void Take(CultureTrait trait)
    {
        foreach (Culture culture in Natives(_culture).ToList()) culture.removeTrait(trait);
    }
}

public class ReligionTraitWindow : TraitEditWindow<ReligionTraitWindow, ReligionTrait>
{
    private static Religion _asked;
    private Religion _religion;

    public static void Open(Religion religion) => Enter(() => _asked = religion);

    protected override void OnOpen()
    {
        base.OnOpen();
        _religion = _asked;
    }

    protected override bool Ready => _religion?.data != null && !_religion.isRekt();
    protected override AssetLibrary<ReligionTrait> Library => AssetManager.religion_traits;
    protected override ITraitsOwner<ReligionTrait> Owner => _religion;

    protected override RealmShell.RailHead Head() => new()
    {
        Centered = true, Icon = ReligionBadge.Of(_religion), Nation = (UnityEngine.Color32)ReligionDisplay.MainColor(_religion), Name = _religion.name, Line = OwnedLine
    };
}

public class ClanTraitWindow : TraitEditWindow<ClanTraitWindow, ClanTrait>
{
    private static Clan _asked;
    private Clan _clan;

    public static void Open(Clan clan) => Enter(() => _asked = clan);

    protected override void OnOpen()
    {
        base.OnOpen();
        _clan = _asked;
    }

    protected override bool Ready => _clan?.data != null && !_clan.isRekt();
    protected override AssetLibrary<ClanTrait> Library => AssetManager.clan_traits;
    protected override ITraitsOwner<ClanTrait> Owner => _clan;

    protected override RealmShell.RailHead Head() => new()
    {
        Centered = true, Icon = ShellArt.Icon("gentry"), Nation = (UnityEngine.Color32)_clan.getColor().getColorMain(), Name = _clan.data.name, Line = OwnedLine
    };
}

public class KingdomTraitWindow : TraitEditWindow<KingdomTraitWindow, KingdomTrait>
{
    private static Kingdom _asked;
    private Kingdom _kingdom;

    public static void Open(Kingdom kingdom) => Enter(() => _asked = kingdom);

    protected override void OnOpen()
    {
        base.OnOpen();
        _kingdom = _asked;
    }

    protected override bool Ready => _kingdom?.data != null && !_kingdom.isRekt();
    protected override AssetLibrary<KingdomTrait> Library => AssetManager.kingdoms_traits;
    protected override ITraitsOwner<KingdomTrait> Owner => _kingdom;

    // 税率由政体的税级定(见 KingdomExtension.GetTaxRate)，原版的税率、贡赋特质改了不起作用
    protected override string Blocked(KingdomTrait trait, bool owned) =>
        trait.group_id is "local_tax" or "tribute" ? LM.Get("trait_edit_tax") : base.Blocked(trait, owned);

    protected override RealmShell.RailHead Head() => new()
    {
        Centered = true, Flag = KingdomFlagSystem.FlagPicture(_kingdom) ?? KingdomFlagSystem.BadgePicture(_kingdom), Nation = ShellArt.Nation(_kingdom),
        Name = _kingdom.GetKingdomName(), Line = OwnedLine
    };
}
