using System.Collections.Generic;
using System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GodPowers;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Windows;
using NCMS.Utils;
using NeoModLoader.api;
using NeoModLoader.api.attributes;
using NeoModLoader.General;
using NeoModLoader.General.UI.Tab;
using NeoModLoader.services;
using NeoModLoader.utils;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI;

internal static class MainTab
{
    // 一个标签页，页首五个分类开关(见 PowerCategories)；每类按组排，组与组之间画分隔线(同原版标签页)。
    // 每组先放本组的图层、再放本组的工具；按钮多的笔刷组放在类尾，前面的短组不用滚动就看得到：
    //   法理与帝国：王国法理 | 帝国法理 | 天下 | 帝国 | 行政区 | 显示 | 工具
    //   列国与人物：邦交 | 征伐 | 春秋战国 | 人物 | 穿越
    //   文化与宗教：文化 | 宗教 | 科技 | 易俗
    //   营建：城池 | 村镇 | 厂区 | 道路 | 无人区 | 高原 | 民生 | 矿藏
    //   理念种子：理念图层 | 各派种子
    // 排版只看这里各类的组顺序，跟 _addButtons 里加按钮的先后无关
    // ---- 法理与帝国 ----
    public const string KINGDOM_TITLE_GROUP = "kingdom_title_group";
    public const string EMPIRE_CORE_GROUP = "empire_core_group";
    public const string TIANXIA_GROUP = "tianxia_group";
    public const string EMPIRE_GROUP = "empire_layer_group";
    public const string PROVINCE_GROUP = "province_group";
    public const string DISPLAY_GROUP = "display_tool_group";
    public const string TOOL_GROUP = "debug_tool_group";
    // ---- 列国与人物 ----
    public const string DIPLOMACY_GROUP = "diplomacy_vassal_group";
    public const string WAR_GROUP = "war_command_group";
    public const string ZHOU_GROUP = "zhou_era_group";
    public const string PEOPLE_GROUP = "people_group";
    public const string TRANSMIGRANT_GROUP = "transmigrant_group";
    // ---- 文化与宗教 ----
    public const string CULTURE_GROUP = "culture_ideology_group";
    public const string RELIGION_GROUP = "religion_group";
    public const string TECH_GROUP = "tech_rollback_group";
    public const string CULTURE_BRUSH_GROUP = "culture_brush_group";
    // ---- 营建 ----
    public const string CITY_GROUP = "city_group";
    public const string SETTLEMENT_GROUP = "city_building_group";
    public const string FACTORY_GROUP = "factory_group";
    public const string ROAD_GROUP = "road_group";
    public const string WILD_GROUP = "wilderness_group";
    public const string PLATEAU_GROUP = "plateau_brush_group";
    public const string LIVELIHOOD_GROUP = "livelihood_group";
    public const string RESOURCE_BRUSH_GROUP = "resource_brush_group";
    // ---- 理念种子(用户 2026-11-10 "把理念种子单独列一栏") ----
    public const string IDEOLOGY_GROUP = "ideology_layer_group";
    public const string IDEOLOGY_SEED_GROUP = "ideology_seed_group";

    public const string LAW_CATEGORY = "empire_category_law";
    public const string REALM_CATEGORY = "empire_category_realm";
    public const string CULTURE_CATEGORY = "empire_category_culture";
    public const string BUILD_CATEGORY = "empire_category_build";
    public const string IDEOLOGY_CATEGORY = "empire_category_ideology";

    public static PowersTab tab;

    // 分类开关的图标与组顺序；组归哪一类也由这里定
    private static readonly (string id, string icon, string[] groups)[] _layout =
    {
        (LAW_CATEGORY, "TabEmpire.png", new[]
            { KINGDOM_TITLE_GROUP, EMPIRE_CORE_GROUP, TIANXIA_GROUP, EMPIRE_GROUP, PROVINCE_GROUP, DISPLAY_GROUP, TOOL_GROUP }),
        (REALM_CATEGORY, "TabWarfare.png", new[]
            { DIPLOMACY_GROUP, WAR_GROUP, ZHOU_GROUP, PEOPLE_GROUP, TRANSMIGRANT_GROUP }),
        (CULTURE_CATEGORY, "TabCulturePlanning.png", new[]
            { CULTURE_GROUP, RELIGION_GROUP, TECH_GROUP, CULTURE_BRUSH_GROUP }),
        (BUILD_CATEGORY, "TabBuild.png", new[]
            { CITY_GROUP, SETTLEMENT_GROUP, FACTORY_GROUP, ROAD_GROUP, WILD_GROUP, PLATEAU_GROUP, LIVELIHOOD_GROUP, RESOURCE_BRUSH_GROUP }),
        (IDEOLOGY_CATEGORY, "TabIdeologySeed.png", new[] { IDEOLOGY_GROUP, IDEOLOGY_SEED_GROUP }),
    };

    public static void Init()
    {
        tab = TabManager.CreateTab("EmpireTab", "empire_tab_name", "empire_tab_description", TabIcon("TabEmpire.png"));
        // NML 照原版生物页克隆，powerButton 还指着生物页签，换成自己的(首次引导按它指页签，见 GuideCard)
        Transform entry = CanvasMain.instance.canvas_ui.transform.Find(
            "CanvasBottom/BottomElements/BottomElementsMover/TabsButtons/Button_EmpireTab");
        if (entry != null) tab.powerButton = entry.GetComponent<Button>();
        // 竖屏：点标签页就推上神力面板，再点收起(加载器自己的开关标签页先执行)
        if (entry != null) tab.powerButton.onClick.AddListener(() =>
        {
            if (!TallLayout.On) return;
            if (tab.isCurrentPowerTabSelected()) PowerDrawer.Open();
            else PowerDrawer.Close();
        });
        // 面板收起以后从这里再打开；只有竖屏才摆出来
        _drawerButton = HoverTip(PowerButtonCreator.CreateSimpleButton("power_drawer_button", PowerDrawer.Toggle, ShellArt.Icon("list")), "power_drawer_button");
        Place(_drawerButton);
        ShowDrawerButton(TallLayout.On);
        TallCanvas.Ensure();
        foreach ((string id, string icon, string[] _) in _layout) Place(PowerCategories.Create(id, TabIcon(icon)));
        // 模组设置挨着开关，哪一类都看得到
        Place(WindowButton("mod_settings_button", nameof(ModSettingsWindow),
            SpriteTextureLoader.getSprite("ui/icons/iconOptions"), "mod_settings_button"));
        EmpireCraft.Scripts.Diagnostics.StartupClock.Lap("界面·标签页");
        _addButtons();
        EmpireCraft.Scripts.Diagnostics.StartupClock.Lap("界面·按钮");
        _createWindows();
        EmpireCraft.Scripts.Diagnostics.StartupClock.Lap("界面·窗口");
        PlaceGroups();
        PowerCategories.Attach(tab);
    }

    private static Sprite TabIcon(string file) =>
        SpriteLoadUtils.LoadSingleSprite(ModClass._declare.FolderPath + "/GameResources/" + file);

    private static string CategoryOf(string group)
    {
        foreach ((string id, string _, string[] groups) in _layout)
            if (Array.IndexOf(groups, group) >= 0) return id;
        return null;
    }

    private static void _createWindows()
    {
        EmpireListWindow.CreateAndInit(nameof(EmpireListWindow), new Vector2(590f, 380f));
        CultureSpeciesPairWindow.CreateAndInit(nameof(CultureSpeciesPairWindow), new Vector2(590f, 380f));
        // 帝国窗口换宽窗口(标题用 "<窗口id> Title" 约定 key)
        EmpireWindow.CreateAndInit(nameof(EmpireWindow), new Vector2(590f, 380f));
        // 法理窗口换宽窗口(标题用 "<窗口id> Title" 约定 key)
        KingdomTitleWindow.CreateAndInit(nameof(KingdomTitleWindow), new Vector2(590f, 380f));
        // 城市窗口：村镇、厂区、城貌、地名都是它的一页(改道见 CityWindowRedirectPatch)
        CityOverviewWindow.CreateAndInit(nameof(CityOverviewWindow), new Vector2(590f, 380f));
        // 官僚管理换成宽窗口：标题用 "<窗口id> Title"(带空格)约定 key，见下面 InstitutionWindow 的说明
        EmpireBeaurauWindow.CreateAndInit(nameof(EmpireBeaurauWindow), new Vector2(590f, 380f));
        ChangeUnitWindow.CreateAndInit(nameof(ChangeUnitWindow), new Vector2(590f, 380f));
        // 宗族与天下宗族名册：卷册宽窗口(支派、族谱树都并在宗族窗口里)，标题用 "<窗口id> Title" 约定 key
        SpecificClanWindow.CreateAndInit(nameof(SpecificClanWindow), new Vector2(590f, 380f));
        // 帝国设置：国号前缀、纪年谥号、旗色地图色
        EmpireSettingWindow.CreateAndInit(nameof(EmpireSettingWindow), new Vector2(590f, 380f));
        MetaColorWindow.CreateAndInit(nameof(MetaColorWindow), new Vector2(590f, 380f));
        // 政体、派系详情改宽窗口(标题用 "<窗口id> Title" 约定 key)
        RegimeWindow.CreateAndInit(nameof(RegimeWindow), new Vector2(590f, 380f));
        SpecificClanListWindow.CreateAndInit(nameof(SpecificClanListWindow), new Vector2(590f, 380f));
        FactionDetailWindow.CreateAndInit(nameof(FactionDetailWindow), new Vector2(590f, 380f));
        TraitsSelectWindow.CreateAndInit(nameof(TraitsSelectWindow), new Vector2(590f, 380f));
        // 增删特质：人物、语言、物种(各自窗口「特质」卡的「编辑」)，文化、宗教、氏族、王国(左栏的「特质」)
        PersonTraitWindow.CreateAndInit(nameof(PersonTraitWindow), new Vector2(590f, 380f));
        LanguageTraitWindow.CreateAndInit(nameof(LanguageTraitWindow), new Vector2(590f, 380f));
        SubspeciesTraitWindow.CreateAndInit(nameof(SubspeciesTraitWindow), new Vector2(590f, 380f));
        CultureTraitWindow.CreateAndInit(nameof(CultureTraitWindow), new Vector2(590f, 380f));
        ReligionTraitWindow.CreateAndInit(nameof(ReligionTraitWindow), new Vector2(590f, 380f));
        ClanTraitWindow.CreateAndInit(nameof(ClanTraitWindow), new Vector2(590f, 380f));
        KingdomTraitWindow.CreateAndInit(nameof(KingdomTraitWindow), new Vector2(590f, 380f));
        AddFactionMemberWindow.CreateAndInit(nameof(AddFactionMemberWindow), new Vector2(590f, 380f));
        AddFactionWindow.CreateAndInit(nameof(AddFactionWindow), new Vector2(590f, 380f));
        EmpireHistoryWindow.CreateAndInit(nameof(EmpireHistoryWindow), new Vector2(590f, 380f));
        // 世系图(历代君主窗口左栏打开)
        // 世家世系表(宗族窗口概览、帝国窗口世家页打开)
        GentryLineageWindow.CreateAndInit(nameof(GentryLineageWindow), new Vector2(590f, 380f));
        EmpireCoreWindow.CreateAndInit(nameof(EmpireCoreWindow), new Vector2(590f, 380f));
        TianxiaWindow.CreateAndInit(nameof(TianxiaWindow), new Vector2(590f, 380f));
        // 加载器模组列表里「设置」按钮打开的分类设置窗口(见 ModSettingsPatch)
        ModSettingsWindow.CreateAndInit(nameof(ModSettingsWindow), new Vector2(590f, 380f));
        // 终端模式的电脑这一头：配对码、席位、各席位领哪位君主(模组设置左栏打开)
        TerminalWindow.CreateAndInit(nameof(TerminalWindow), new Vector2(590f, 380f));
        BugReportWindow.CreateAndInit(nameof(BugReportWindow), new Vector2(590f, 380f));
        PureMapNoticeWindow.CreateAndInit(nameof(PureMapNoticeWindow), new Vector2(590f, 380f));
        // 世界地图(原版新世界窗口的模板按钮打开，见 WorldMapTemplatePatch)
        WorldMapWindow.CreateAndInit(nameof(WorldMapWindow), new Vector2(590f, 380f));
        TerritoryFontWindow.CreateAndInit(nameof(TerritoryFontWindow), new Vector2(590f, 380f));
        OnlineUpdateWindow.CreateAndInit(nameof(OnlineUpdateWindow), new Vector2(590f, 380f));
        // InstitutionWindow 换成了 AbstractWideWindow(真宽窗口)，注册方式跟其它
        // AutoLayoutWindow<T> 窗口不一样：CreateAndInit 只认 (窗口id, 尺寸)，标题固定用
        // "<窗口id> Title"(带空格)这个约定 key，不能像 CreateWindow 那样自己传 titleKey。
        InstitutionWindow.CreateAndInit(nameof(InstitutionWindow), new Vector2(590f, 380f));
        // 模组文化窗口（点击文化图层/原版文化链接时打开，见 CultureWindowRedirectPatch）
        CultureInfoWindow.CreateAndInit(nameof(CultureInfoWindow), new Vector2(590f, 380f));
        // 语言窗口、家族窗口(原版语言、家族链接改道过来，见 LanguageWindowRedirectPatch、FamilyWindowRedirectPatch)
        LanguageInfoWindow.CreateAndInit(nameof(LanguageInfoWindow), new Vector2(590f, 380f));
        FamilyInfoWindow.CreateAndInit(nameof(FamilyInfoWindow), new Vector2(590f, 380f));
        // 亚种窗口、谋划窗口(见 SubspeciesWindowRedirectPatch、PlotWindowRedirectPatch)
        SubspeciesInfoWindow.CreateAndInit(nameof(SubspeciesInfoWindow), new Vector2(590f, 380f));
        PlotInfoWindow.CreateAndInit(nameof(PlotInfoWindow), new Vector2(590f, 380f));
        // 名录窗口：原版十二个列表并成一个(见 RegistryRedirectPatch)
        RegistryWindow.CreateAndInit(nameof(RegistryWindow), new Vector2(590f, 380f));
        // 徽记窗口：原版七个"自定义"窗口并成一个(见 EmblemRedirectPatch)
        EmblemWindow.CreateAndInit(nameof(EmblemWindow), new Vector2(590f, 380f));
        LawsWindow.CreateAndInit(nameof(LawsWindow), new Vector2(590f, 380f));
        WorldAffairsWindow.CreateAndInit(nameof(WorldAffairsWindow), new Vector2(590f, 380f));
        CollectionWindow.CreateAndInit(nameof(CollectionWindow), new Vector2(590f, 380f));
        TrendWindow.CreateAndInit(nameof(TrendWindow), new Vector2(590f, 380f));
        // 宗教窗口(点宗教图层、原版宗教链接时打开，见 ReligionWindowRedirectPatch)与天下宗教名册
        ReligionInfoWindow.CreateAndInit(nameof(ReligionInfoWindow), new Vector2(590f, 380f));
        WorldReligionsWindow.CreateAndInit(nameof(WorldReligionsWindow), new Vector2(590f, 380f));
        // 战争窗口(原版战争链接、战争徽标、战争列表打开，见 WarWindowRedirectPatch)
        WarInfoWindow.CreateAndInit(nameof(WarInfoWindow), new Vector2(590f, 380f));
        IdeologyInfoWindow.CreateAndInit(nameof(IdeologyInfoWindow), new Vector2(590f, 380f));
        TechWindow.CreateAndInit(nameof(TechWindow), new Vector2(590f, 380f));
        // 国情(帝国图层上点不属于帝国的国家时打开)
        KingdomOverviewWindow.CreateAndInit(nameof(KingdomOverviewWindow), new Vector2(590f, 380f));
        NationWikiWindow.CreateAndInit(nameof(NationWikiWindow), new Vector2(590f, 380f));
        // 封地(西方伯爵领、周制采邑，城窗口页签打开)
        FiefWindow.CreateAndInit(nameof(FiefWindow), new Vector2(590f, 380f));
        CultureBooksWindow.CreateAndInit(nameof(CultureBooksWindow), new Vector2(590f, 380f));
        // 名臣名将名册(见 FamousTalentSystem)
        FamousTalentWindow.CreateAndInit(nameof(FamousTalentWindow), new Vector2(590f, 380f));
        // 元老院名册(见 TransmigrantSystem)
        SenateWindow.CreateAndInit(nameof(SenateWindow), new Vector2(590f, 380f));
        // 外交(见 DiplomacyLedger、DiplomacyActions)
        DiplomacyWindow.CreateAndInit(nameof(DiplomacyWindow), new Vector2(590f, 380f));
        // 市场汇总(见 CommodityMarketSystem、MarketWindow)
        MarketWindow.CreateAndInit(nameof(MarketWindow), new Vector2(590f, 380f));
        // 公司、财富榜、股市(见 CompanySystem、StockMarketSystem、CompanyWindow)
        CompanyWindow.CreateAndInit(nameof(CompanyWindow), new Vector2(590f, 380f));
        // 无人区(地图上点无人区、营建页「无人区」按钮打开，见 WildernessWindow)；各图层点地块没接的、点在无人区上的交给它
        WildernessWindow.CreateAndInit(nameof(WildernessWindow), new Vector2(590f, 380f));
        // 发起诉求时选目标(派系窗口诉求页的「发起」打开，见 ClaimTargetWindow)
        ClaimTargetWindow.CreateAndInit(nameof(ClaimTargetWindow), new Vector2(590f, 380f));
        // 入门：几步上手、看懂地图、词语与角标(见 GuideWindow)
        GuideWindow.CreateAndInit(nameof(GuideWindow), new Vector2(590f, 380f));
        WildernessWindow.HookClicks();
        SetWindowIcons();
    }

    // NML 建的窗口默认图标是 neomodloader；原版返回按钮会显示"上一个窗口"的图标，换成贴题的原版图标
    private static void SetWindowIcons()
    {
        var icons = new Dictionary<string, string>
        {
            [nameof(EmpireWindow)] = "iconKings",
            [nameof(WorldMapWindow)] = "iconKingdomZones",
            [nameof(EmpireSettingWindow)] = "iconOptions",
            [nameof(CityOverviewWindow)] = "iconCity",
            [nameof(MetaColorWindow)] = "iconKingdom",
            [nameof(EmpireBeaurauWindow)] = "iconKingdom",
            [nameof(KingdomTitleWindow)] = "iconWorldLaws",
            [nameof(EmpireCoreWindow)] = "iconCity",
            [nameof(EmpireListWindow)] = "iconKingdomList",
            [nameof(EmpireHistoryWindow)] = "iconClock",
            [nameof(GentryLineageWindow)] = "iconFamily",
            [nameof(SpecificClanWindow)] = "iconFamily",
            [nameof(SpecificClanListWindow)] = "iconFamilyList",
            [nameof(InstitutionWindow)] = "iconKnowledge",
            [nameof(FactionDetailWindow)] = "iconFamily",
            [nameof(RegimeWindow)] = "iconBooks",
            [nameof(KingdomOverviewWindow)] = "iconKingdom",
            [nameof(NationWikiWindow)] = "iconBooks",
            [nameof(FiefWindow)] = "iconKingdom",
            [nameof(FamousTalentWindow)] = "iconKings",
            [nameof(SenateWindow)] = "iconKings",
            [nameof(DiplomacyWindow)] = "iconKingdom",
            [nameof(MarketWindow)] = "iconMoney",
            [nameof(CompanyWindow)] = "iconMoney",
            [nameof(ReligionInfoWindow)] = "iconReligion",
            [nameof(LanguageInfoWindow)] = "iconLanguage",
            [nameof(FamilyInfoWindow)] = "iconFamily",
            [nameof(SubspeciesInfoWindow)] = "iconGene",
            [nameof(PlotInfoWindow)] = "iconPlot",
            [nameof(RegistryWindow)] = "iconKingdomList",
            [nameof(EmblemWindow)] = "iconClan",
            [nameof(LawsWindow)] = "iconWorldLaws",
            [nameof(WorldAffairsWindow)] = "iconWorldInfo",
            [nameof(CollectionWindow)] = "iconFavoritesList",
            [nameof(CultureBooksWindow)] = "iconBooks",
            [nameof(TrendWindow)] = "iconCompareStatistics",
            [nameof(WorldReligionsWindow)] = "iconReligion",
            [nameof(WarInfoWindow)] = "iconWar",
            [nameof(WildernessWindow)] = "iconLand",
            [nameof(ClaimTargetWindow)] = "iconKingdom",
            [nameof(GuideWindow)] = "iconBooks",
        };
        foreach (KeyValuePair<string, string> pair in icons)
        {
            WindowAsset asset = AssetManager.window_library.get(pair.Key);
            if (asset == null || SpriteTextureLoader.getSprite("ui/Icons/" + pair.Value) == null) continue;
            asset.icon_path = pair.Value;
        }
    }
    [Hotfixable]
    private static void _addButtons()
    {
        _addEmpireButtons();
        _addWarButtons();
        _addCultureButtons();
        _addBuildButtons();
        _addIdeologyButtons();
    }

    // ======== 法理与帝国 ========
    private static void _addEmpireButtons()
    {
        // ---- 王国法理：法理台、图层、建立、加入、兼属、移出 ----
        // 法理台：三层法理在一张全屏图上划(见 DeJureDeskScreen)
        AddButton(KINGDOM_TITLE_GROUP, HoverTip(PowerButtonCreator.CreateSimpleButton("dejure_desk", DeJureDeskScreen.Open,
            SpriteTextureLoader.getSprite("ui/icons/iconToolDeJureDesk.png")), "dejure_desk"));
        AddButton(KINGDOM_TITLE_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.KingdomTitle,
            SpriteTextureLoader.getSprite("ui/icons/iconToolTitleLayer.png")));
        // 封地图层(西方伯爵领、周制采邑)：领主、宣称、私兵三种模式(见 Layer/FiefMap.cs)
        AddButton(KINGDOM_TITLE_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Fief,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/fief_layer"), maxOption: 3));
        CreateTitleButton.init();
        AddButton(KINGDOM_TITLE_GROUP, Power("create_title", "ui/icons/iconToolTitleCreate.png"));
        AddTitleButton.init();
        AddButton(KINGDOM_TITLE_GROUP, Power("add_title", "ui/icons/iconToolTitleAdd.png"));
        // 兼属(城另挂一个王国法理、王国法理另挂一个帝国法理、帝国法理另挂一个天下，见 DeJureShareSystem)
        DeJureSharePowers.init();
        AddButton(KINGDOM_TITLE_GROUP, Power(DeJureSharePowers.TitleShare, "ui/icons/iconToolTitleShare.png"));
        RemoveTitleButton.init();
        AddButton(KINGDOM_TITLE_GROUP, Power("remove_title", "ui/icons/iconToolTitleRemove.png"));

        // ---- 帝国法理(帝国核心)：图层(法理图层的帝国法理显示)、建立、加入、兼属、移出、销毁 ----
        CreateEmpireCoreButton.init();
        AddButton(EMPIRE_CORE_GROUP, Power(DeJureSharePowers.CoreLayer, "ui/icons/iconToolCoreLayer.png"));
        AddButton(EMPIRE_CORE_GROUP, Power("create_empire_core", "ui/icons/iconToolCoreCreate.png"));
        AddTitleToEmpireCoreButton.init();
        AddButton(EMPIRE_CORE_GROUP, Power("add_title_to_empire_core", "ui/icons/iconToolCoreAddTitle.png"));
        AddButton(EMPIRE_CORE_GROUP, Power(DeJureSharePowers.CoreShare, "ui/icons/iconToolCoreShare.png"));
        RemoveTitleFromEmpireCoreButton.init();
        AddButton(EMPIRE_CORE_GROUP, Power("remove_title_from_empire_core", "ui/icons/iconToolCoreRemoveTitle.png"));
        DestroyEmpireCoreButton.init();
        AddButton(EMPIRE_CORE_GROUP, Power("destroy_empire_core", "ui/icons/iconToolCoreDestroy.png"));

        // ---- 天下：图层(按天下给城上色，模式二按各家据有着色，点城打开天下窗口，见 TianxiaMap)、并入、兼属、退出 ----
        AddButton(TIANXIA_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Tianxia,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/tianxia_layer"), maxOption: 2));
        TianxiaPowers.init();
        AddButton(TIANXIA_GROUP, Power("tianxia_join", "ui/icons/iconToolTianxiaJoin.png"));
        AddButton(TIANXIA_GROUP, Power(DeJureSharePowers.TianxiaShare, "ui/icons/iconToolTianxiaShare.png"));
        AddButton(TIANXIA_GROUP, Power("tianxia_leave", "ui/icons/iconToolTianxiaLeave.png"));

        // ---- 帝国：图层与同盟叠加、加入、称帝、移除、分封、帝国列表 ----
        AddButton(EMPIRE_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Empire,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/empire_layer")));
        // 国旗图层：帝国图层上各方领土铺自己那面旗、不显示地形(见 SmoothBorders.Flags)
        FlagMapButton.init();
        FlagMapButton.Restore();
        AddButton(EMPIRE_GROUP, PowerButtonCreator.CreateToggleButton(FlagMapButton.PowerId,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/flag_layer")));
        // 国旗图层铺着时隐藏铭牌(主纹摆在领土中间，铭牌会压在上面)
        AddButton(EMPIRE_GROUP, PowerButtonCreator.CreateToggleButton(FlagMapButton.LabelsPowerId,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/flag_layer_labels")));
        CreateEmpireButton.init();
        AddButton(EMPIRE_GROUP, Power("create_empire", "ui/icons/godpowers/create_empire"));
        EmpireFormButton.init();
        AddButton(EMPIRE_GROUP, Power("empire_form", "ui/icons/godpowers/empire_form"));
        RemoveEmpireButton.init();
        AddButton(EMPIRE_GROUP, Power("remove_empire", "ui/icons/godpowers/remove_empire"));
        EmpireEnfeoffButton.init();
        AddButton(EMPIRE_GROUP, PowerButtonCreator.CreateGodPowerButton("empire_enfeoff",
            SpriteLoadUtils.LoadSingleSprite(ModClass._declare.FolderPath + "/GameResources/SplitAllUnderHeaven.png")));
        AddButton(EMPIRE_GROUP, WindowButton("empire_list", nameof(EmpireListWindow),
            SpriteTextureLoader.getSprite("ui/icons/godpowers/empire_list"), "show_empire_list"));

        // ---- 行政区：政令图层(行政控制力，鞭长莫及)，省份的增删，羁縻规划 ----
        AddButton(PROVINCE_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Governance,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/governance_layer"), maxOption: 2));
        CreateProvinceButton.init();
        AddButton(PROVINCE_GROUP, Power("create_province", "ui/icons/iconToolProvinceCreate.png"));
        AddProvinceButton.init();
        AddButton(PROVINCE_GROUP, Power("add_province", "ui/icons/iconToolProvinceAdd.png"));
        RemoveProvinceButton.init();
        AddButton(PROVINCE_GROUP, Power("remove_province", "ui/icons/iconToolProvinceRemove.png"));
        JimiPolicyPower.Init();
        AddButton(PROVINCE_GROUP, Power("jimi_policy", "ui/icons/godpowers/jimi_policy"));

        // ---- 显示：人口数字、铭牌、声音、路网 ----
        SwitchRealNumButton.init();
        AddButton(DISPLAY_GROUP, PowerButtonCreator.CreateToggleButton("real_num",
            SpriteTextureLoader.getSprite("ui/realNumToggle")));
        SwitchSimpleNameplateButton.init();
        AddButton(DISPLAY_GROUP, PowerButtonCreator.CreateToggleButton("simple_nameplate",
            SpriteTextureLoader.getSprite("ui/icons/iconHideUI")));
        // 领土铭牌字体：自动(传统书体优先) / 游戏字体 / 本机任一字体
        AddButton(DISPLAY_GROUP, WindowButton("territory_font_button", nameof(TerritoryFontWindow),
            SpriteTextureLoader.getSprite("ui/icons/godpowers/territory_font"), "territory_font_button"));
        // 战声：镜头拉近到交战处时听得到厮杀声(见 BattleSound)
        SwitchBattleSoundButton.init();
        AddButton(DISPLAY_GROUP, PowerButtonCreator.CreateToggleButton("battle_sound",
            SpriteTextureLoader.getSprite("ui/icons/godpowers/battle_sound")));
        // 文明乐：镜头拉近到某一系文明的地盘时放那一系的曲子(见 CivMusic)
        SwitchCivMusicButton.init();
        AddButton(DISPLAY_GROUP, PowerButtonCreator.CreateToggleButton("civ_music",
            SpriteTextureLoader.getSprite("ui/icons/godpowers/civ_music")));
        // 路网：关掉后地图上不画道路，选用道路工具时照画(见 RoadOverlay)
        SwitchRoadLayerButton.init();
        AddButton(DISPLAY_GROUP, PowerButtonCreator.CreateToggleButton(SwitchRoadLayerButton.PowerId,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/road_layer")));

        // ---- 工具：入门、反馈与更新；性能面板、战线调试只在开着「性能诊断日志」时显示 ----
        AddButton(TOOL_GROUP, WindowButton("guide_button", nameof(GuideWindow),
            SpriteTextureLoader.getSprite("ui/icons/iconBooks"), "guide_button"));
        AddButton(TOOL_GROUP, WindowButton("bug_report_button", nameof(BugReportWindow), GetOriginalBugIcon(), "bug_report_button"));
        Sprite updateIcon = SpriteTextureLoader.getSprite("ui/icons/iconArrowUP") ??
                            SpriteTextureLoader.getSprite("ui/icons/iconSteam");
        if (EmpireCraft.Scripts.Diagnostics.EmpireCraftUpdateService.Supported)
        {
            PowerButton updateButton = WindowButton("online_update_button", nameof(OnlineUpdateWindow), updateIcon, "online_update_button");
            AddButton(TOOL_GROUP, updateButton);
            EmpireCraft.Scripts.UI.Components.UpdateBadge.Attach(updateButton);
        }
        // 原版性能面板：打开原版自带的计时窗口
        VanillaBenchmarkButton.init();
        AddDebugButton(Power("vanilla_benchmark", "ui/icons/iconClock"));
        DebugFrontLineButton.init();
        AddDebugButton(Power("debug_frontline", "ui/icons/iconWar"));
    }

    // ======== 列国与人物 ========
    private static void _addWarButtons()
    {
        // ---- 邦交：外交(先点发起国、再点对象国，打开两国的外交界面)，强制附庸(先点宗主再点目标)与解除附庸 ----
        DiplomacyPower.Init();
        AddButton(DIPLOMACY_GROUP, Power(DiplomacyPower.Id, "ui/icons/godpowers/" + DiplomacyPower.Id));
        VassalPowerButtons.init();
        AddButton(DIPLOMACY_GROUP, Power("force_vassal", "ui/icons/godpowers/force_vassal"));
        AddButton(DIPLOMACY_GROUP, Power("release_vassal", "ui/icons/godpowers/release_vassal"));
        // AI 势力图层：看一个 AI 执政之国的本国、藩属、朝贡、盟国与方略所指(见 AiRealmMap)
        AddButton(DIPLOMACY_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.AiRealm,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/ai_realm_layer"), maxOption: 2));

        // ---- 征伐：太平时期的驻军兵牌；军令(先点一国的城，再点目标城：本国的城固守，交战敌国的城集中攻打，见 CorpsCommandSystem) ----
        SwitchGarrisonButton.init();
        AddButton(WAR_GROUP, PowerButtonCreator.CreateToggleButton("show_garrison",
            SpriteTextureLoader.getSprite("TabMilitary")));
        CorpsCommandPower.init();
        AddButton(WAR_GROUP, Power(CorpsCommandPower.Id, "ui/icons/godpowers/" + CorpsCommandPower.Id));

        // ---- 春秋战国(周制)：召集会盟、赐胙立霸主、推进时代 ----
        ZhouEraPowers.init();
        AddButton(ZHOU_GROUP, Power("zhou_conference", "ui/icons/godpowers/zhou_conference"));
        AddButton(ZHOU_GROUP, Power("zhou_bestow", "ui/icons/godpowers/zhou_bestow"));
        AddButton(ZHOU_GROUP, Power("zhou_advance", "ui/icons/godpowers/zhou_advance"));

        // ---- 人物：世家图层、名臣名将名册、册封名将与名臣(点人物直接封，再点晋一档)、宗族列表 ----
        AddButton(PEOPLE_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Gentry,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/gentry_layer"), maxOption: 2));
        AddButton(PEOPLE_GROUP, WindowButton("famous_talents", nameof(FamousTalentWindow),
            SpriteTextureLoader.getSprite("ui/icons/godpowers/famous_talents"), "show_famous_talents"));
        FamousTalentPowers.init();
        AddButton(PEOPLE_GROUP, Power(FamousTalentPowers.BestowGeneral, "ui/icons/godpowers/" + FamousTalentPowers.BestowGeneral));
        AddButton(PEOPLE_GROUP, Power(FamousTalentPowers.BestowMinister, "ui/icons/godpowers/" + FamousTalentPowers.BestowMinister));
        AddButton(PEOPLE_GROUP, WindowButton("specific_clan_list", nameof(SpecificClanListWindow),
            SpriteLoadUtils.LoadSingleSprite(ModClass._declare.FolderPath + "/GameResources/ui/specificClanIcon.png"),
            "show_specific_clan_list"));

        // ---- 穿越：五百二十一名穿越者连同城、船、枪与物资凭空出现(见 TransmigrantSystem)；元老院名册 ----
        EmpireCraft.Scripts.GeneralSystems.TransmigrantSystem.InitPower();
        string landingId = EmpireCraft.Scripts.GeneralSystems.TransmigrantSystem.PowerId;
        AddButton(TRANSMIGRANT_GROUP, Power(landingId, "ui/icons/godpowers/" + landingId, setTip: true));
        AddButton(TRANSMIGRANT_GROUP, WindowButton("transmigrant_senate", nameof(SenateWindow),
            SpriteTextureLoader.getSprite("ui/icons/godpowers/transmigrant_senate"), "show_transmigrant_senate"));
    }

    // ======== 文化与宗教 ========
    private static void _addCultureButtons()
    {
        // ---- 文化：文化图层、民族情绪图层、教化图层(四方文化教化所及)、文化配置 ----
        // 原版文化图层的第二个入口：复用同一个 GodPower/OptionAsset，因此这里与
        // 原版按钮的区域模式、边框和名称开关始终同步。
        AddButton(CULTURE_GROUP, FixFunctions.CloneExistingLayerButton(MetaType.Culture,
            SpriteTextureLoader.getSprite("ui/icons/iconCulture")));
        AddButton(CULTURE_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Nation,
            SpriteTextureLoader.getSprite("ui/icons/iconNationLayer")));
        AddButton(CULTURE_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Edification,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/edification_layer"), maxOption: 2));
        AddButton(CULTURE_GROUP, WindowButton("culture_list", nameof(CultureSpeciesPairWindow),
            SpriteTextureLoader.getSprite("ui/icons/iconCultureList") ?? SpriteTextureLoader.getSprite("ui/icons/iconCulture"),
            "show_culture_config"));
        // 书库：天下所有的书(见 CultureBooksWindow)
        AddButton(CULTURE_GROUP, WindowButton("world_library", nameof(CultureBooksWindow),
            SpriteTextureLoader.getSprite("ui/icons/godpowers/world_library"), "show_world_library"));

        // ---- 宗教：宗教图层(原版图层，铭牌换成模组文字铭牌，见 EmpireCraftNamePlateLibrary)、天下宗教名册、指定圣地 ----
        AddButton(RELIGION_GROUP, FixFunctions.CloneExistingLayerButton(MetaType.Religion,
            SpriteTextureLoader.getSprite("ui/icons/iconReligion")));
        AddButton(RELIGION_GROUP, WindowButton("world_religions", nameof(WorldReligionsWindow),
            SpriteTextureLoader.getSprite("ui/icons/iconReligionList") ?? SpriteTextureLoader.getSprite("ui/icons/iconReligion"),
            "show_world_religions"));
        // 指定圣地：点一座城，它成为它所奉宗教的圣地(见 HolyCityPower)
        HolyCityPower.init();
        AddButton(RELIGION_GROUP, Power(HolyCityPower.Id, "ui/icons/iconToolHolyCity.png"));

        // ---- 科技：点城退回上一个时代；举世退回原始(点两下确认)，见 TechRollbackPowers ----
        TechRollbackPowers.Init();
        foreach (string powerId in TechRollbackPowers.Ids)
            AddButton(TECH_GROUP, Power(powerId, "ui/icons/godpowers/" + powerId, setTip: true));

        // ---- 易俗：举国 / 举朝易俗开关与复旧法理(见 RealmCulturePowers)，再是各文化笔刷：点城一键改换文化，
        //      本国最后一座城连国家制度一并改(见 CityCulturePower) ----
        RealmCulturePowers.Init();
        foreach (string toggle in new[] { RealmCulturePowers.Kingdom, RealmCulturePowers.Empire })
            AddButton(CULTURE_BRUSH_GROUP, PowerButtonCreator.CreateToggleButton(toggle,
                SpriteTextureLoader.getSprite("ui/icons/godpowers/" + toggle)));
        AddButton(CULTURE_BRUSH_GROUP, Power(RealmCulturePowers.Restore, "ui/icons/godpowers/" + RealmCulturePowers.Restore));
        foreach ((string powerId, string culture) in CityCulturePower.Init())
            AddButton(CULTURE_BRUSH_GROUP, Power(powerId, EmpireCraft.Scripts.UI.Components.CultureIcons.Get(culture), setTip: true));
    }

    // ======== 营建 ========
    private static void _addBuildButtons()
    {
        SettlementPowers.Init();
        var placed = new HashSet<string>();
        PowerButton SettlementButton(string powerId)
        {
            placed.Add(powerId);
            return Power(powerId, "ui/icons/godpowers/" + powerId);
        }
        // ---- 城池：城市图层(只显示模拟的城市，纯净地图)、建城、点小人建国、迁城、营宫殿、城貌、撤城 ----
        AddButton(CITY_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.CityView,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/city_view"), maxOption: 1));
        AddButton(CITY_GROUP, SettlementButton(SettlementPowers.NewCity));
        ActorCreateKingdom.init();
        AddButton(CITY_GROUP, Power("actor_create_kingdom", "ui/icons/godpowers/actor_create_kingdom"));
        foreach (string id in new[] { SettlementPowers.Relocate, SettlementPowers.Palace, SettlementPowers.Restyle })
            AddButton(CITY_GROUP, SettlementButton(id));
        // 撤城：点一座城，百姓迁往本国最近的城，城市废弃
        CityDissolutionPower.init();
        AddButton(CITY_GROUP, Power("dissolve_city", "ui/icons/godpowers/dissolve_city"));

        // ---- 村镇：立村、设镇、筑关、毁弃、改隶(见 SettlementPowers) ----
        foreach (string id in new[] { SettlementPowers.Village, SettlementPowers.Town, SettlementPowers.Fort,
                     SettlementPowers.Raze, SettlementPowers.Assign })
            AddButton(SETTLEMENT_GROUP, SettlementButton(id));

        // ---- 厂区：公司(点城、点厂区打开公司窗口，见 CompanyPower)，小、中、大厂区 ----
        CompanyPower.Init();
        AddButton(FACTORY_GROUP, Power(CompanyPower.Id, "ui/icons/godpowers/" + CompanyPower.Id, setTip: true));
        foreach (string id in new[] { SettlementPowers.FactorySmall, SettlementPowers.FactoryMedium, SettlementPowers.FactoryLarge })
            AddButton(FACTORY_GROUP, SettlementButton(id));

        // ---- 道路：绘制、擦除(笔刷)，连路(先后点两座城)，见 RoadPowers ----
        RoadPowers.Init();
        foreach (string id in RoadPowers.Ids)
            AddButton(ROAD_GROUP, Power(id, "ui/icons/godpowers/" + id));

        // ---- 无人区：中立区、开发、无人区法理、还给法理，无人区名册(全图各片、改名，见 WildernessWindow) ----
        foreach (string id in new[] { SettlementPowers.WildNeutral, SettlementPowers.WildDevelop,
                     SettlementPowers.WildTitle, SettlementPowers.WildTitleClear })
            AddButton(WILD_GROUP, SettlementButton(id));
        AddButton(WILD_GROUP, WindowButton("wild_window", nameof(WildernessWindow),
            SpriteTextureLoader.getSprite("ui/icons/godpowers/wild_window"), "show_wild_window"));

        // ---- 高原画笔：高寒、黄土、草原三种高原，松手后新画的边上自动起山脊坡地(见 PlateauPowers) ----
        PlateauPowers.Init();
        foreach ((string id, string _, string icon) in PlateauPowers.Brushes)
            AddButton(PLATEAU_GROUP, Power(id, "ui/icons/" + icon, setTip: true));

        // ---- 民生：财富图层(红到绿：最穷到最富)、商品市场图层、阶级图层，人口增减与繁荣笔刷 ----
        // ---- 矿藏：矿产图层，各矿藏笔刷与清除矿藏(见 CityResourcePowers) ----
        AddButton(LIVELIHOOD_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Wealth,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/wealth_layer"), maxOption: 3));
        AddButton(LIVELIHOOD_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Market,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/market_layer"), maxOption: 3));
        AddButton(LIVELIHOOD_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Class,
            SpriteTextureLoader.getSprite("ui/icons/godpowers/class_layer"), maxOption: 2));
        AddButton(RESOURCE_BRUSH_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Mineral,
            SpriteTextureLoader.getSprite("ui/icons/resources/iconRes_coal")));
        foreach ((string powerId, string icon) in CityResourcePowers.Init())
        {
            bool livelihood = powerId is CityResourcePowers.PopulationAdd or CityResourcePowers.PopulationRemove or CityResourcePowers.Flourish;
            AddButton(livelihood ? LIVELIHOOD_GROUP : RESOURCE_BRUSH_GROUP, Power(powerId, icon, setTip: true));
        }
        // SettlementPowers 以后新加、上面没分到组的权能先归村镇一组，免得漏掉
        foreach (string id in SettlementPowers.Ids)
            if (!placed.Contains(id)) AddButton(SETTLEMENT_GROUP, SettlementButton(id));
    }

    // ======== 理念种子 ========
    private static void _addIdeologyButtons()
    {
        // 理念图层(独立于原版宗教图层)
        AddButton(IDEOLOGY_GROUP, FixFunctions.CreateLayerButton(MetaTypeExtension.Ideology,
            SpriteTextureLoader.getSprite("ui/icons/iconBooks")));
        IdeologyTraitIcons.Register();
        IdeologySeedPower.Init();
        foreach (GeneralSystems.PartyIdeology ideology in Enum.GetValues(typeof(GeneralSystems.PartyIdeology)))
        {
            // 只按身份归属、不在民间流传的理念(皇权、门阀、外戚、宦官、宗亲，见 IdeologyFamilies.IsIdentityStance)，撒种子没有意义
            if (GeneralSystems.IdeologyFamilies.IsIdentityStance(ideology)) continue;
            string powerId = IdeologySeedPower.Id(ideology);
            AddButton(IDEOLOGY_SEED_GROUP, Power(powerId,
                SpriteTextureLoader.getSprite(IdeologyTraitIcons.Path(ideology)), setTip: true));
        }
    }

    // 调试按钮：随设置「性能诊断日志」显隐(见 ConfigActions.PerformanceDiagnosticsCallBack)，平时不摆出来
    private static readonly List<PowerButton> _debugButtons = new();

    private static void AddDebugButton(PowerButton button)
    {
        if (button == null) return;
        AddButton(TOOL_GROUP, button);
        PowerCategories.Hide(button.gameObject, !_showDebug);
        _debugButtons.Add(button);
    }

    // 启动时应用设置可能早于建标签页，先记着
    private static bool _showDebug;

    public static void ShowDebugButtons(bool show)
    {
        _showDebug = show;
        foreach (PowerButton button in _debugButtons)
            if (button != null) PowerCategories.Hide(button.gameObject, !show);
    }

    // 各组的按钮(按加入顺序)，用于自行分组排版
    private static readonly List<KeyValuePair<string, PowerButton>> _buttonsInOrder = new();

    // 按名字找模组自己的按钮和它那一类的开关(首次引导指着它，见 GuideCard)；标签页没打开过时 PowerButton.get 还认不得它们
    public static bool TryFindButton(string name, out PowerButton button, out PowerButton category)
    {
        foreach (KeyValuePair<string, PowerButton> pair in _buttonsInOrder)
        {
            if (pair.Value == null || pair.Value.name != name) continue;
            button = pair.Value;
            category = PowerCategories.SwitchOf(CategoryOf(pair.Key));
            return true;
        }
        button = category = null;
        return false;
    }

    // 把这个按钮露出来：标签页没开就打开，再换到它那一类
    public static void Reveal(string name)
    {
        OpenTab();
        foreach (KeyValuePair<string, PowerButton> pair in _buttonsInOrder)
            if (pair.Value != null && pair.Value.name == name) PowerCategories.Select(CategoryOf(pair.Key));
    }

    public static void OpenTab()
    {
        if (tab != null && !tab.gameObject.activeInHierarchy) tab.powerButton?.onClick.Invoke();
    }

    private static void AddButton(string group, PowerButton button)
    {
        if (button == null) return;
        if (CategoryOf(group) == null)
        {
            LogService.LogWarning($"[EmpireCraft] 按钮 {button.name} 的组 {group} 没有归到任何分类");
            return;
        }
        _buttonsInOrder.Add(new KeyValuePair<string, PowerButton>(group, button));
        EmpireCraft.Scripts.UI.Shell.IconReel.Follow(button.icon, (RectTransform)button.transform, () => PowerButtonSelector.instance?.selectedButton == button);
    }

    // ───────── 竖屏的神力面板(Shell/Tall/PowerDrawer)用 ─────────
    private static PowerButton _drawerButton;
    private static readonly Dictionary<PowerButton, string> _tipKeys = new();

    public static void ShowDrawerButton(bool show)
    {
        if (_drawerButton == null || _drawerButton.gameObject.activeSelf == show) return;
        _drawerButton.gameObject.SetActive(show);
        PowerCategories.Arrange();
    }

    public static IEnumerable<string> DrawerCategories
    {
        get
        {
            foreach ((string id, string _, string[] _) in _layout) yield return id;
        }
    }

    // 一类的按钮，次序同标签页上排的；平时藏着的调试按钮不列
    public static IEnumerable<PowerButton> ButtonsOf(string category)
    {
        foreach ((string id, string _, string[] groups) in _layout)
        {
            if (id != category) continue;
            foreach (string group in groups)
                foreach (KeyValuePair<string, PowerButton> pair in _buttonsInOrder)
                    if (pair.Key == group && pair.Value != null && !PowerCategories.Hidden(pair.Value.gameObject)) yield return pair.Value;
        }
    }

    public static bool Owns(PowerButton button) => _buttonsInOrder.Exists(pair => pair.Value == button);

    // 按钮的名字与说明，同悬停提示
    public static (string title, string body) TipOf(PowerButton button)
    {
        string key = _tipKeys.TryGetValue(button, out string tip) ? tip : AssetManager.powers.get(button.name)?.getLocaleID() ?? button.name;
        return (LM.Get(key), LM.Has(key + "_description") ? LM.Get(key + "_description") : "");
    }

    // 照原版点一下这个按钮：普通按钮的动作挂在点击事件上，其余归原版分派
    public static void Press(PowerButton button)
    {
        if (button.type == PowerButtonType.Library) button.GetComponent<Button>().onClick.Invoke();
        else button.clickButton();
    }

    private static void Place(PowerButton button)
    {
        if (button == null) return;
        button.transform.SetParent(tab.transform);
        button.transform.localScale = Vector3.one;
    }

    private static PowerButton Power(string powerId, string iconPath, bool setTip = false) =>
        Power(powerId, SpriteTextureLoader.getSprite(iconPath), setTip);

    // 神力还没注册就不建按钮：原版按钮启用时按名字取一次神力，取不到以后一点就在 clickPowerButton 里报空引用
    private static PowerButton Power(string powerId, Sprite icon, bool setTip = false)
    {
        if (AssetManager.powers.get(powerId) == null)
        {
            LogService.LogWarning($"[EmpireCraft] 神力 {powerId} 没有注册，不建按钮");
            return null;
        }
        PowerButton button = PowerButtonCreator.CreateGodPowerButton(powerId, icon);
        if (setTip) SetTip(button, powerId);
        return button;
    }

    // 打开窗口的按钮；悬停提示用 <tipKey>、<tipKey>_description
    private static PowerButton WindowButton(string id, string windowId, Sprite icon, string tipKey)
    {
        return HoverTip(PowerButtonCreator.CreateWindowButton(id, windowId, icon), tipKey);
    }

    private static PowerButton HoverTip(PowerButton button, string tipKey)
    {
        if (button == null) return null;
        _tipKeys[button] = tipKey;
        button._button.OnHover(() =>
        {
            Tooltip.show(button, "normal", new TooltipData
            {
                tip_name = tipKey,
                tip_description = tipKey + "_description"
            });
        });
        button._button.OnHoverOut(Tooltip.hideTooltip);
        return button;
    }

    // NML 从原版 inspect 按钮克隆 GodPower 按钮。当前游戏版本的预制体自带
    // TipButton，若不覆盖就会一直显示它继承来的 "Normal Tooltip"：改成这个权能的名字与说明(<id>、<id>_description)
    private static void SetTip(PowerButton button, string powerId)
    {
        TipButton tip = button?.GetComponent<TipButton>();
        if (tip == null) return;
        tip.textOnClick = powerId;
        tip.textOnClickDescription = powerId + "_description";
        tip.text_description_2 = "";
        tip.type = "normal";
    }

    // 原版 PowersTab.sortButtons 按子物体顺序排版，跳过没摆出来的；名字以 "_line" 开头的子物体是分隔线，
    // 遇到就收尾当前列、画一条线再继续。所以按分类、组的顺序放子物体，每组前面放一条线，线也归那一类跟着显隐
    private static void PlaceGroups()
    {
        GameObject template = FindVanillaLine(tab);
        int lines = 0;
        foreach ((string id, string _, string[] groups) in _layout)
            foreach (string group in groups)
            {
                bool first = true;
                foreach (KeyValuePair<string, PowerButton> pair in _buttonsInOrder)
                {
                    if (pair.Key != group || pair.Value == null) continue;
                    if (first) PowerCategories.Add(id, CreateLine(tab.transform, template, lines++));
                    first = false;
                    Place(pair.Value);
                    PowerCategories.Add(id, pair.Value.gameObject);
                }
            }
    }

    // 从原版标签页里找一条现成的分隔线做模板，外观与原版一致
    private static GameObject FindVanillaLine(PowersTab target)
    {
        foreach (PowersTab other in Resources.FindObjectsOfTypeAll<PowersTab>())
        {
            if (other == null || other == target) continue;
            foreach (Transform child in other.transform)
                if (child.name.StartsWith("_line")) return child.gameObject;
        }
        return null;
    }

    private static GameObject CreateLine(Transform parent, GameObject template, int number)
    {
        GameObject line;
        if (template != null)
        {
            line = UnityEngine.Object.Instantiate(template, parent);
        }
        else
        {
            line = new GameObject("_line", typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.Image));
            line.transform.SetParent(parent, false);
            var image = line.GetComponent<UnityEngine.UI.Image>();
            image.color = new Color(0.16f, 0.14f, 0.12f, 0.9f);
            image.raycastTarget = false;
            line.GetComponent<RectTransform>().sizeDelta = new Vector2(2f, 48f);
        }
        line.name = $"_line_empirecraft_{number}";
        var lineImage = line.GetComponent<UnityEngine.UI.Image>();
        if (lineImage != null) lineImage.enabled = true;
        line.SetActive(true);
        return line;
    }

    private static Sprite GetOriginalBugIcon()
    {
        Sprite originalIcon = SpriteTextureLoader.getSprite("ui/icons/iconDebug");
        if (originalIcon != null) return originalIcon;

        string[] exactNames = { "iconDebug", "iconBug", "icon_bug", "bug" };
        Sprite[] sprites = Resources.FindObjectsOfTypeAll<Sprite>();
        foreach (string name in exactNames)
        {
            foreach (Sprite sprite in sprites)
            {
                if (string.Equals(sprite.name, name, StringComparison.OrdinalIgnoreCase)) return sprite;
            }
        }
        return SpriteTextureLoader.getSprite("ui/icons/iconMainInfo");
    }
}
