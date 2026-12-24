using System;

namespace EmpireCraft.Scripts.Layer;

public enum EmpireFoundingNameSource
{
    MainTitle,
    AncestralEmpire,
    AncestralTitle,
    OwnedTitle,
    EmpireCore,
    KingdomName,
    ClanOriginTitle,
    CapitalTitle,
    // 天下之名(见 RealmNamingSystem)：据有三分之二的帝国法理、复国的祖号
    DominionCore,
    RestoredAncestral,
    // 选定国号(见 RealmNamingSystem.Founding)：美号、起义军打的前朝旗号
    GrandName,
    RebelBanner,
    // 攀附同姓前代(刘氏称汉、李氏称唐)、先受封为某王再称帝
    Ancestral,
    Enfeoffed,
    // 受前朝赐姓，接着打它的国号(后唐)
    GrantedSurname,
    // 以天下之名为号(日本，见 JapanCourt)
    Tianxia
}

public sealed class EmpireFoundingNameChoice
{
    public string Name { get; }
    public EmpireFoundingNameSource Source { get; }
    public string SourceName { get; }

    public string SourceLocalizationKey => Source switch
    {
        EmpireFoundingNameSource.MainTitle => "empire_name_source_main_title",
        EmpireFoundingNameSource.AncestralEmpire => "empire_name_source_ancestral_empire",
        EmpireFoundingNameSource.AncestralTitle => "empire_name_source_ancestral_title",
        EmpireFoundingNameSource.OwnedTitle => "empire_name_source_owned_title",
        EmpireFoundingNameSource.EmpireCore => "empire_name_source_empire_core",
        EmpireFoundingNameSource.ClanOriginTitle => "empire_name_source_clan_origin_title",
        EmpireFoundingNameSource.CapitalTitle => "empire_name_source_capital_title",
        EmpireFoundingNameSource.DominionCore => "empire_name_source_dominion",
        EmpireFoundingNameSource.RestoredAncestral => "empire_name_source_restored",
        EmpireFoundingNameSource.GrandName => "empire_name_source_grand",
        EmpireFoundingNameSource.RebelBanner => "empire_name_source_rebel_banner",
        EmpireFoundingNameSource.Ancestral => "empire_name_source_ancestral",
        EmpireFoundingNameSource.Enfeoffed => "empire_name_source_enfeoffed",
        EmpireFoundingNameSource.Tianxia => "empire_name_source_tianxia",
        _ => "empire_name_source_kingdom_name"
    };

    public EmpireFoundingNameChoice(string name, EmpireFoundingNameSource source, string sourceName = null)
    {
        Name = name ?? "";
        Source = source;
        SourceName = string.IsNullOrWhiteSpace(sourceName) ? Name : sourceName;
    }
}

public static class EmpireFoundingNameRules
{
    public static EmpireFoundingNameChoice Select(string mainTitleName, string ancestralEmpireName,
        string ancestralTitleName, string ownedTitleName, string empireCoreName, string kingdomName)
    {
        if (!string.IsNullOrWhiteSpace(mainTitleName))
            return new EmpireFoundingNameChoice(mainTitleName, EmpireFoundingNameSource.MainTitle);
        if (!string.IsNullOrWhiteSpace(ancestralEmpireName))
            return new EmpireFoundingNameChoice(ancestralEmpireName, EmpireFoundingNameSource.AncestralEmpire);
        if (!string.IsNullOrWhiteSpace(ancestralTitleName))
            return new EmpireFoundingNameChoice(ancestralTitleName, EmpireFoundingNameSource.AncestralTitle);
        if (!string.IsNullOrWhiteSpace(ownedTitleName))
            return new EmpireFoundingNameChoice(ownedTitleName, EmpireFoundingNameSource.OwnedTitle);
        if (!string.IsNullOrWhiteSpace(empireCoreName))
            return new EmpireFoundingNameChoice(empireCoreName, EmpireFoundingNameSource.EmpireCore);
        return new EmpireFoundingNameChoice(kingdomName, EmpireFoundingNameSource.KingdomName);
    }
}
