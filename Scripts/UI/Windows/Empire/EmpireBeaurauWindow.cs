using NeoModLoader.api;
using NeoModLoader.General.UI.Prefabs;
using NeoModLoader.General;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using NCMS.Extensions;
using EpPathFinding.cs;
using DG.Tweening;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine.Events;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General.UI.Window;
using UnityEngine.Pool;
using NeoModLoader.services;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.api.attributes;

namespace EmpireCraft.Scripts.UI.Windows;
// 宽窗口(480×380，沿用 AbstractWideWindow + WideWindowScrollArea)：官职金字塔列数多，窄窗口挤不下
public partial class EmpireBeaurauWindow : AbstractWideWindow<EmpireBeaurauWindow>
{
    private AutoVertLayoutGroup _root;
    private ScrollWindow TabsWindow => GetComponent<ScrollWindow>();
    public Empire _empire;
    public string culture = "Huaxia";
    AutoHoriLayoutGroup topSpace;
    AutoGridLayoutGroup topOfficeGroup1;
    AutoGridLayoutGroup topOfficeGroup2;

    AutoVertLayoutGroup coreOfficeSpace;
    AutoGridLayoutGroup coreOfficeGroup;

    AutoVertLayoutGroup divisionsSpace;
    AutoGridLayoutGroup divisionsGroup;

    AutoVertLayoutGroup haremsSpace;
    AutoGridLayoutGroup haremsGroup;

    AutoVertLayoutGroup provincesSpace;
    AutoGridLayoutGroup provincesGroup;
    AutoVertLayoutGroup virtualPeeragesSpace;
    AutoGridLayoutGroup virtualPeeragesGroup;
    [Header("UI Prefab & 根容器")]
    public GameObject _itemPrefab;
    public ListPool<GameObject> pool = new ListPool<GameObject>();
    // 内容宽度：独立窗口是全宽；帝国窗口的"官僚"页签把本窗口的内容画进右栏时改成右栏宽度
    private float _contentWidth = UIHelper.WidePanelWidth;
    private int GridColumns => Mathf.Max(1, (int)((_contentWidth + 3f) / 103f));

    // 帝国窗口的"官僚"页签：官制不再单独开窗口，直接用本窗口的绘制逻辑画进帝国窗口右栏。
    // 画出来的东西挂在帝国窗口的页面下，随帝国窗口翻页一起销毁；这里不留引用，免得本窗口 Clear 时碰到已销毁的物体
    public void RenderInto(AutoVertLayoutGroup root, Empire empire, float width)
    {
        if (root == null || empire?.CoreKingdom == null) return;
        AutoVertLayoutGroup ownRoot = _root;
        float ownWidth = _contentWidth;
        Empire ownEmpire = _empire;
        _root = root;
        _empire = empire;
        _contentWidth = width;
        try
        {
            BuildBureauPage();
            if (_empire.CoreKingdom.GetRegime()?.enfeoff_virtual_only == true) BuildVirtualPeerages();
        }
        finally
        {
            pool.Clear();
            topSpace = null;
            virtualPeeragesSpace = null;
            _root = ownRoot;
            _contentWidth = ownWidth;
            _empire = ownEmpire;
        }
    }
    protected override void Init()
    {
        UIHelper.FixWideWindowScrollArea(BackgroundTransform);
        _root = UIHelper.SetupWideWindowContentRoot(ContentTransform, 3f, new RectOffset(3, 3, 3, 3));
    }
    private void InitialTabButtons()
    {
        if (TabsWindow.tabs._tabs.All(p => p.name != "empire_bureau_offices"))
        {
            var tab = GameObject.Instantiate(SimpleWindowTab.Prefab);
            tab.Setup("empire_bureau_offices", TabsWindow, action: ShowBureauOffices,
                sprite: SpriteTextureLoader.getSprite("ui/icons/iconOptions"));
        }
        if (TabsWindow.tabs._tabs.All(p => p.name != "empire_virtual_peerages"))
        {
            var tab = GameObject.Instantiate(SimpleWindowTab.Prefab);
            tab.Setup("empire_virtual_peerages", TabsWindow, action: ShowVirtualPeerages,
                sprite: SpriteTextureLoader.getSprite("ChineseCrown"));
        }
    }

    private void ShowBureauOffices(WindowMetaTab _)
    {
        _empire = EmpireCraftMetaTypeLibrary.selected_empire;
        if (_empire?.CoreKingdom == null) return;
        Clear();
        BuildBureauPage();
    }

    private void ShowVirtualPeerages(WindowMetaTab _)
    {
        _empire = EmpireCraftMetaTypeLibrary.selected_empire;
        if (_empire?.CoreKingdom == null) return;
        // 不行虚封的政体只有推恩令封的侯王可看(见 CityPeerageSystem)
        bool virtualOnly = _empire.CoreKingdom.GetRegime()?.enfeoff_virtual_only == true;
        if (!virtualOnly && GeneralSystems.CityPeerageSystem.SeatsIn(_empire).Count == 0) return;
        Clear();
        if (virtualOnly)
        {
            InitialTopPartInfoLvLing();
            BuildVirtualPeerages();
        }
        BuildCityPeerages();
    }

    private void BuildVirtualPeerages()
    {
        virtualPeeragesSpace = _root.BeginVertGroup();
        AddSectionHeader(virtualPeeragesSpace, LM.Get("empire_virtual_peerages"), "ChineseCrown", "ui/icons/iconCrown");
        AddSubHeader(virtualPeeragesSpace, LM.Get("empire_legal_virtual_peerages").ColorString("#5AD9FF"));
        virtualPeeragesGroup = _root.BeginGridGroup(GridColumns, GridLayoutGroup.Constraint.FixedColumnCount, pCellSize: new Vector2(100, 55));
        Regime regime = _empire.CoreKingdom.GetRegime();
        EmpireCore core = EmpireCoreManager.Get(_empire);
        List<KingdomTitle> titles = EmpireCoreManager.GetTitles(core)
            .Where(t => t != null && !t.isRekt() && !string.Equals(t.data.name, _empire.GetEmpireName(), StringComparison.Ordinal))
            .OrderBy(t => t.data.name)
            .ToList();
        List<Actor> honoraryHolders = _empire.getUnits()
            .Where(a => a != null && !a.isRekt() && a.HasHonoraryPeerage(_empire))
            .ToList();

        // 法理只生成封地席位；王或国公在实际授予时才确定。
        foreach (KingdomTitle title in titles)
        {
            Kingdom landedKingdom = _empire.GetLandedLegalTitleKingdom(title);
            Actor holder = _empire.GetLegalPeerageHolder(title);
            bool isLanded = landedKingdom != null;
            // 封国之君没有实体的(见 KingdomRulers)按人显示，不当成空缺
            GeneralSystems.PersonView landedRuler = holder == null && isLanded ? GeneralSystems.KingdomRulers.RulerPerson(landedKingdom) : default;
            SpecificClan holderClan = holder?.GetSpecificClan() ?? landedRuler.Identity?._specificClan;
            bool isImperialClan = holderClan != null &&
                                   SpecificClanManager.SameLineage(holderClan, _empire.EmpireSpecificClan);
            bool isPetitionedTributaryTitle = landedKingdom?.GetTakenAllianceEmpire() == _empire;
            string peerageKey = _empire.data.legal_peerage_types?.TryGetValue(title.id, out string savedType) == true
                ? savedType
                : isLanded && (holder != null || landedRuler.Exists)
                    ? DeJureTitleBindingRules.GetLandedPeerageKey(isImperialClan || isPetitionedTributaryTitle)
                    : holder?.GetOrCreate().virtual_enfeoff_peerage_key ?? "";
            SetVirtualPeerageView(holder, title, peerageKey, false, isLanded,
                ref virtualPeeragesGroup, landedRuler);
        }
        virtualPeeragesSpace.AddChild(virtualPeeragesGroup.gameObject);

        AddSubHeader(virtualPeeragesSpace, LM.Get("empire_honorary_virtual_peerages").ColorString("#FFBF33"));
        var honoraryGroup = _root.BeginGridGroup(GridColumns, GridLayoutGroup.Constraint.FixedColumnCount, pCellSize: new Vector2(100, 55));
        foreach (string peerage in regime.virtual_honorary_peerages ?? new List<string>())
        {
            Actor holder = honoraryHolders.FirstOrDefault(a => a.GetOrCreate().honorary_peerage_key == peerage);
            // 地图上没有持爵人的：帝国登记的持爵人没有实体(纯净地图)也照人物视图显示
            SetVirtualPeerageView(holder, null, peerage, true, false, ref honoraryGroup,
                holder == null ? HonoraryDataHolder(peerage) : default);
        }
        virtualPeeragesSpace.AddChild(honoraryGroup.gameObject);
        _root.AddChild(virtualPeeragesSpace.gameObject);
    }

    // 推恩令封的侯、王：封号、持爵人、食邑之城、传到第几代
    private void BuildCityPeerages()
    {
        List<City> seats = GeneralSystems.CityPeerageSystem.SeatsIn(_empire);
        if (seats.Count == 0) return;
        AutoVertLayoutGroup space = _root.BeginVertGroup();
        AddSubHeader(space, LM.Get("empire_city_peerages").ColorString("#7CD98A"));
        var group = _root.BeginGridGroup(GridColumns, GridLayoutGroup.Constraint.FixedColumnCount, pCellSize: new Vector2(100, 55));
        foreach (City city in seats.OrderByDescending(city => GeneralSystems.CityPeerageSystem.Of(city).level).ThenBy(city => city.id))
        {
            var peerage = GeneralSystems.CityPeerageSystem.Of(city);
            GeneralSystems.PersonView holder = GeneralSystems.PersonView.Of(SpecificClanManager.getPerson(peerage.holder));
            var lines = new List<string>
            {
                peerage.holder_name.ColorString(holder.Alive ? "#E6E0CF" : "#8FA0A8"),
                $"{LM.Get("label_fief")} {city.GetCityName()}".ColorString("#A8B8BE"),
                string.Format(LM.Get("city_peerage_generation"), peerage.generation).ColorString("#8FA0A8")
            };
            AddPersonCard(group, GeneralSystems.CityPeerageSystem.Name(peerage, city).ColorString("#7CD98A"), "", holder, lines, null);
        }
        space.AddChild(group.gameObject);
        _root.AddChild(space.gameObject);
    }

    // 帝国登记的荣衔持有人里没有实体、还在世、扩展数据记着这个荣衔的人
    private GeneralSystems.PersonView HonoraryDataHolder(string peerage)
    {
        if (_empire.data.honorary_peerage_holders == null ||
            !_empire.data.honorary_peerage_holders.TryGetValue(peerage, out long id) || id <= 0) return default;
        GeneralSystems.PersonView person = GeneralSystems.PersonView.Of(id, -1L);
        return person.Virtual && person.OfficeExtras()?.honorary_peerage_key == peerage ? person : default;
    }

    // dataHolder：地图上没有持爵人时，没有实体的持爵人(只给荣衔用)
    private void SetVirtualPeerageView(Actor actor, KingdomTitle title, string peerageKey, bool honorary,
        bool hasLandedFief, ref AutoGridLayoutGroup parent, GeneralSystems.PersonView dataHolder = default)
    {
        string fief = title?.data?.name ?? actor?.city?.GetCityName() ?? dataHolder.City?.GetCityName() ?? LM.Get("label_none");
        bool isVacant = actor == null && !dataHolder.Exists;
        if (!honorary && actor != null && string.IsNullOrWhiteSpace(peerageKey))
        {
            if (hasLandedFief)
            {
                bool isImperialClan = actor.GetSpecificClan() != null &&
                                       SpecificClanManager.SameLineage(actor.GetSpecificClan(), _empire.EmpireSpecificClan);
                peerageKey = DeJureTitleBindingRules.GetLandedPeerageKey(isImperialClan);
            }
            else
            {
                actor.GetPeerageDisplayName();
                peerageKey = actor.GetOrCreate().virtual_enfeoff_peerage_key;
            }
        }
        string peerage = !honorary && isVacant ? LM.Get("label_peerage_pending") : LM.Get(peerageKey);
        string displayName = isVacant
            ? honorary ? $"{peerage} ({LM.Get("label_vacant")})" : $"{fief} ({LM.Get("label_peerage_pending")})"
            : honorary ? peerage : FormatVirtualPeerageName(fief, peerage);
        string holderName = actor?.getName() ?? (dataHolder.Exists ? dataHolder.Name : LM.Get("label_vacant"));
        string fiefText = honorary ? LM.Get("label_honorary") : fief;
        string titleHex = isVacant ? "#8FA0A8" : honorary ? "#FFBF33" : "#5AD9FF";
        var lines = new List<string>
        {
            holderName.ColorString(isVacant ? "#8FA0A8" : "#E6E0CF"),
            $"{LM.Get("OfficialLevel")} {peerage}".ColorString(titleHex),
            $"{LM.Get("label_fief")} {fiefText}".ColorString(honorary ? "#FF9A5A" : "#A8B8BE")
        };
        if (!honorary)
            lines.Add((hasLandedFief ? LM.Get("label_landed_fief") : LM.Get("label_unlanded_fief"))
                .ColorString(hasLandedFief ? "#65D66E" : "#8FA0A8"));
        if (actor == null && dataHolder.Exists) AddPersonCard(parent, displayName.ColorString(titleHex), "", dataHolder, lines, null);
        else AddPersonCard(parent, displayName.ColorString(titleHex), "", actor, lines, null);
    }

    private static string FormatVirtualPeerageName(string fief, string peerage)
    {
        if (fief.Length == 1 && (peerage == "公" || peerage == "侯")) fief += "国";
        return fief + peerage;
    }
    // 顶部人物卡(内阁、选帝侯、议会)：占满内容宽，里面左右两栏
    private (AutoVertLayoutGroup card, AutoVertLayoutGroup left, AutoVertLayoutGroup right, float column)
        BeginTopCard(string title, string headerValue, params string[] icons)
    {
        float inner = _contentWidth - 12f;
        float column = Mathf.Floor((inner - UIHelper.CardGap) / 2f);
        var card = _root.BeginCard(_contentWidth, title, "#F3C34A", headerValue, icons);
        pool.Add(card.gameObject);
        var columns = card.BeginColumns(inner);
        return (card, TopColumn(columns, column), TopColumn(columns, column), column);
    }

    private static AutoVertLayoutGroup TopColumn(AutoHoriLayoutGroup columns, float width)
    {
        var column = columns.BeginVertGroup(pSpacing: 1, pAlignment: TextAnchor.UpperLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        UIHelper.FixPanelWidth(column.transform, width);
        return column;
    }

    // 人物行：头像 + 职位 / 姓名 / 补充一行(派系、政府类型)
    private static void AddPersonCell(AutoVertLayoutGroup parent, float width, Actor actor, string role, string roleHex,
        string detail) =>
        AddPersonCell(parent, width, actor?.data != null && !actor.isRekt() ? GeneralSystems.PersonView.Of(actor) : default,
            role, roleHex, detail);

    // 按人(纯净地图下的数据官员没有实体：名字、头像照人物视图)
    private static void AddPersonCell(AutoVertLayoutGroup parent, float width, GeneralSystems.PersonView person, string role,
        string roleHex, string detail)
    {
        bool alive = person.Alive;
        var row = parent.BeginHoriGroup(new Vector2(width, 32f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        row.transform.localPosition = Vector3.zero;
        row.AddPersonViewIntoHoriLayout(alive ? person : default);
        float textWidth = width - 34f;
        var text = row.BeginVertGroup(new Vector2(textWidth, 30f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        text.transform.localPosition = Vector3.zero;
        text.AddTextIntoVertLayout(role.ColorString(roleHex), true, TextAnchor.MiddleLeft, new Vector2(textWidth, 9f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        text.AddTextIntoVertLayout((alive ? person.Name : LM.Get("label_none")).ColorString(alive ? "#F2EEE2" : "#8FA0A8"),
            true, TextAnchor.MiddleLeft, new Vector2(textWidth, 11f)).UseFixedFontSize(8, HorizontalWrapMode.Overflow);
        if (string.IsNullOrEmpty(detail)) return;
        SimpleText detailText = text.AddTextIntoVertLayout(detail, true, TextAnchor.MiddleLeft, new Vector2(textWidth, 9f));
        detailText.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(detailText);
    }

    private static string FactionDetail(Actor actor)
    {
        string name = actor?.data == null || actor.isRekt() ? null : actor.GetFaction()?.Name;
        return string.IsNullOrWhiteSpace(name) ? LM.Get("label_none").ColorString("#8FA0A8") : name.ColorString(pColor: GoverningColor);
    }

    private static SimpleText AddColumnLabel(AutoVertLayoutGroup column, float width, string text)
    {
        SimpleText label = column.AddTextIntoVertLayout(text.ColorString("#8FA0A8"), true, TextAnchor.MiddleLeft,
            new Vector2(width, 10f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        return label;
    }

    private static bool Serving(Actor actor) => actor?.data != null && !actor.isRekt();

    // 内阁卡与选帝侯卡见 EmpireBeaurauWindow.Council.cs
    [Hotfixable]
    private void InitialTopPartInfoNormal()
    {
        // 没有内阁时顶部那块 220x100 的框里只有两行字，空得难看；君主本人已经在下面金字塔的顶端了，
        // 这里改成正文里一条细的信息条。
        topSpace = null;
        var info = _root.BeginVertGroup(pAlignment: TextAnchor.MiddleCenter);
        pool.Add(info.gameObject);
        AddSectionHeader(info, $"{LM.Get("empire_bureau_no_cabinet")} · {LM.Get("empire_bureau_direct_rule")}",
            "ui/icons/iconCrown", "ui/icons/iconKingdom");
        var dominate = _empire.CoreKingdom.GetRegime().GetDominateFaction();
        if (dominate != null)
        {
            AddDominantFactionRow(dominate);
        }
    }
    // 主导派系改成横式卡片后放不进顶部 220 宽的内阁框里了，挪到正文最上面单独一行
    // (顶部框被 AdjustTopPart 移出了布局，所以这一行就是正文的第一项)。只展示，不改格局。
    private void AddDominantFactionRow(FixedFaction faction)
    {
        var holder = _root.BeginVertGroup(pAlignment: TextAnchor.MiddleCenter);
        pool.Add(holder.gameObject);
        UIHelper.AddFactionCard(faction, _empire.CoreKingdom, parentV: holder);
    }

    public void ShowCoreSpace()
    {
        coreOfficeSpace = _root.BeginVertGroup();
        //中央核心部门
        AddSectionHeader(coreOfficeSpace, LM.Get("CoreOffice"), "ui/icons/iconKingdom");

        coreOfficeGroup = _root.BeginGridGroup(4, pCellSize: new Vector2(100, 55));
        foreach (var oid in _empire.data.centerOffice.CoreOffices)
        {
            SetOfficeView(oid, ref coreOfficeGroup);
        }
        coreOfficeSpace.AddChild(coreOfficeGroup.gameObject);

        _root.AddChild(coreOfficeSpace.gameObject);
    }

    public void ShowDivisionSpace()
    {
        divisionsSpace = _root.BeginVertGroup();
        //中央二级部门
        AddSectionHeader(divisionsSpace, LM.Get("Divisions"), "ui/icons/iconWorldLaws", "ui/icons/iconKnowledge");

        divisionsGroup = _root.BeginGridGroup(4, GridLayoutGroup.Constraint.FixedColumnCount, pCellSize:new Vector2(100, 55));
        foreach (var o2 in _empire.data.centerOffice.Divisions)
        {
            SetOfficeView(o2, ref divisionsGroup);
        }
        divisionsSpace.AddChild(divisionsGroup.gameObject);

        _root.AddChild(divisionsSpace.gameObject);
    }

    public void ShowHaremSpace()
    {
        haremsSpace = _root.BeginVertGroup();
        //后宫
        AddSectionHeader(haremsSpace, LM.Get("Harems"), "ui/icons/iconFamily", "ui/icons/iconCrown");

        haremsGroup = _root.BeginGridGroup(4, GridLayoutGroup.Constraint.FixedColumnCount, pCellSize:new Vector2(100, 55));
        foreach (var o2 in _empire.data.centerOffice.Harems)
        {
            SetOfficeView(o2, ref haremsGroup);
        }
        haremsSpace.AddChild(haremsGroup.gameObject);

        _root.AddChild(haremsSpace.gameObject);
    }

    public void ShowProvincesSpace()
    {
        provincesSpace = _root.BeginVertGroup();
        //省级部门
        AddSectionHeader(provincesSpace, LM.Get("province"), "ui/icons/iconCity");

        provincesGroup = _root.BeginGridGroup(4, GridLayoutGroup.Constraint.FixedColumnCount, pCellSize: new Vector2(100, 55));
        foreach (Kingdom kingdom in _empire.kingdoms_hashset)
        {
            SetOfficeView(kingdom.GetOfficeID(), ref provincesGroup, kingdom);
        }

        provincesSpace.AddChild(provincesGroup.gameObject);

        _root.AddChild(provincesSpace.gameObject);
    }

    // 议会召开后显示立法机构卡(按体制分四种版式，见 EmpireBeaurauWindow.Legislature.cs)
    private static readonly Color GoverningColor = new Color(0.0f, 1f, 0.5f);
    private static readonly Color ConstitutionalistColor = new Color(0.35f, 0.85f, 1f);
    private static readonly Color OppositionColor = new Color(1f, 0.55f, 0.4f);

    private static Color GetSeatColor(bool governing, bool constitutionalist) =>
        governing ? GoverningColor : constitutionalist ? ConstitutionalistColor : OppositionColor;

    private static readonly Color[] FallbackPartyColors =
    {
        new(0.85f, 0.33f, 0.31f), new(0.31f, 0.55f, 0.85f), new(0.95f, 0.76f, 0.29f), new(0.4f, 0.75f, 0.45f),
        new(0.65f, 0.45f, 0.8f), new(0.55f, 0.55f, 0.55f)
    };

    // 政党颜色取理念颜色；同一理念的几个党依次调亮，免得在议席图上分不清
    private static Dictionary<string, Color> PartyColors(List<GeneralSystems.ParliamentFactionView> factions)
    {
        var result = new Dictionary<string, Color>();
        var used = new Dictionary<GeneralSystems.PartyIdeology, int>();
        for (int i = 0; i < factions.Count; i++)
        {
            GeneralSystems.ParliamentFactionView faction = factions[i];
            ColorAsset asset = EmpireCraftNamePlateLibrary.GetIdeologyColorAsset(faction.Ideology);
            Color color = asset?.getColorBanner() ?? FallbackPartyColors[i % FallbackPartyColors.Length];
            color.a = 1f;
            used.TryGetValue(faction.Ideology, out int repeat);
            used[faction.Ideology] = repeat + 1;
            result[faction.Faction.GetID()] = Color.Lerp(color, Color.white, 0.28f * repeat);
        }
        return result;
    }

    // 一段一段地画：哪一段读到空值抛错，只丢这一段(原处写一行"没画出来")，后面的照画，错误连调用栈记进日志
    // (用户 10-29 "有时候行政界面不显示完全应该是哪一步读取出了空值被卡住了"：以前一处出错，后面整页都不画、也没留下线索)
    private void Section(string name, Action build)
    {
        try
        {
            build();
        }
        catch (Exception exception)
        {
            LogService.LogError($"[EmpireCraft][行政界面] {_empire?.data?.name}「{name}」没画出来: {exception}");
            try
            {
                SimpleText notice = _root.AddTextIntoVertLayout(string.Format(LM.Get("bureau_section_failed"), name)
                    .ColorString("#E07A5F"), true, TextAnchor.MiddleCenter, new Vector2(_contentWidth, 12f));
                notice.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
                pool.Add(notice.gameObject);
            }
            catch (Exception)
            {
                // 连提示都写不上就算了，日志里已有
            }
        }
    }

    // 官制品级里的一张卡出错只丢这一张
    private GameObject SafeNode(string name, Func<GameObject> build)
    {
        try
        {
            return build();
        }
        catch (Exception exception)
        {
            LogService.LogError($"[EmpireCraft][行政界面] {_empire?.data?.name} 官制品级「{name}」卡片没画出来: {exception}");
            return null;
        }
    }

    private void BuildBureauPage()
    {
        if (_empire?.data == null || _empire.isRekt() || _empire.CoreKingdom == null) return;
        // 宽窗口：顶部框作为滚动内容的第一项，跟着正文一起滚动
        Section(LM.Get("bureau_section_top"), BuildTopPart);
        if (GeneralSystems.BannerSystem.Organized(_empire.CoreKingdom)) Section(LM.Get("banner_section"), BuildBannerPart);
        if (GeneralSystems.EthnicRankSystem.SchemeOf(_empire) != GeneralSystems.EthnicRankRules.Scheme.None)
            Section(LM.Get("ethnic_rank_section"), BuildEthnicRankPart);
        Section(LM.Get(GeneralSystems.OfficialRankSystem.PyramidKey(_empire)), ShowOfficePyramid);
    }

    private void BuildTopPart()
    {
        Regime regime = _empire.CoreKingdom.GetRegime();
        if (GeneralSystems.ParliamentSystem.HasParliament(_empire))
        {
            InitialTopPartInfoParliament();
        }
        else switch (regime?.type)
        {
            case RegimeType.Feudalism:
                InitialTopPartInfoFeudalism();
                break;
            case RegimeType.LvLing:
                InitialTopPartInfoLvLing();
                break;
            case RegimeType.ClassicalRepublic:
                InitialTopPartInfoSenate();
                break;
            case RegimeType.Transmigrant:
                InitialTopPartInfoTransmigrant();
                break;
            case RegimeType.ZhouFeudalism:
                InitialTopPartInfoZhou();
                break;
            case RegimeType.HuaxiaOrigin when GeneralSystems.TribalCouncilSystem.Active(_empire):
                InitialTopPartInfoTribalCouncil();
                break;
            default:
                InitialTopPartInfoNormal();
                break;
        }
    }

    public override void OnNormalEnable()
    {
        base.OnNormalEnable();
        UIHelper.FixWideWindowScrollArea(BackgroundTransform);
        InitialTabButtons();
        _empire = EmpireCraftMetaTypeLibrary.selected_empire;
        Clear();
        BuildBureauPage();
        StartCoroutine(UIHelper.StabilizeWideWindowScrollArea(BackgroundTransform));
    }

    public override void OnFirstEnable()
    {
        base.OnFirstEnable();
        UIHelper.FixWideWindowScrollArea(BackgroundTransform);
        InitialTabButtons();
        _empire = EmpireCraftMetaTypeLibrary.selected_empire;
        Clear();
        BuildBureauPage();
        StartCoroutine(UIHelper.StabilizeWideWindowScrollArea(BackgroundTransform));
    }

    public void Clear()
    {

        if (pool == null) return;
        float deleteTime = 0.1f;
        foreach (GameObject go in pool)
        {
            go.SetActive(false);
            Destroy(go, deleteTime);
            deleteTime += 0.1f;
        }
        if (topSpace != null)
        {
            topSpace.gameObject.SetActive(false);
            Destroy(topSpace, deleteTime);
        }
        if (haremsSpace != null)
        {
            haremsSpace.gameObject.SetActive(false);
            Destroy(haremsSpace, deleteTime);
        }
        if (coreOfficeSpace != null)
        {
            coreOfficeSpace.gameObject.SetActive(false);
            Destroy(coreOfficeSpace, deleteTime);
        }
        if (divisionsSpace != null)
        {
            divisionsSpace.gameObject.SetActive(false);
            Destroy(divisionsSpace, deleteTime);
        }
        if (provincesSpace != null)
        {
            provincesSpace.gameObject.SetActive(false);
            Destroy(provincesSpace, deleteTime);
        }
        if (virtualPeeragesSpace != null)
        {
            virtualPeeragesSpace.gameObject.SetActive(false);
            Destroy(virtualPeeragesSpace, deleteTime);
        }
        pool.Clear();
    }
    [Hotfixable]
    public void SetOfficeView(long oid, ref AutoGridLayoutGroup parent, NanoObject o = null)
    {
        GameObject card = BuildOfficeCard(oid, o);
        if (card != null) parent.AddChild(card);
    }

    // 旧的网格卡片(SetOfficeView 仍在用)。任上的人按人认(GetHolder)：纯净地图下的数据官员没有实体，名字、头像照人物视图
    private GameObject BuildOfficeCard(long oid, NanoObject o = null)
    {
        //寻找存在的官制
        if (!OfficeManager.Offices.TryGetValue(oid, out var officeObject)) return null;
        GeneralSystems.PersonView officer = officeObject.GetHolder();
        bool vacant = !officer.Exists;
        var lines = new List<string>
        {
            vacant ? LM.Get("office_vacant").ColorString("#8FA0A8") : officer.Name.ColorString("#E6E0CF"),
            officeObject.GetName(o).ColorString("#65D6C4")
        };
        // 空缺时 GetOnTime() 是 -1，不显示这一行
        if (!vacant) lines.Add($"{LM.Get("i_on_office_time")} {officeObject.GetOnTime()}".ColorString("#A8B8BE"));
        lines.Add(BuildPowerLine(officeObject, officer));
        string badge = string.Format(LM.Get("office_history_count"), officeObject.history_officers.Count);
        return BuildPersonCard(officeObject.GetOfficeName(o).ColorString("#F3C34A"), badge, officer, lines,
            () => ChangeOfficer(officeObject));
    }

    // 金字塔里的官职节点：卡面只放一眼要看的(官职名 / 头像 / 姓名 / 官阶 / 前两项权能)，
    // 在任时长、历任人数、完整权能放进悬浮提示。
    private GameObject BuildOfficeNode(long oid, string titleHex, NanoObject o = null)
    {
        if (!OfficeManager.Offices.TryGetValue(oid, out var officeObject)) return null;
        GeneralSystems.PersonView officer = officeObject.GetHolder();
        bool vacant = !officer.Exists;
        string officeName = officeObject.GetOfficeName(o);
        string rank = officeObject.GetName(o);
        List<string> powers = GetPowerEntries(officeObject, officer);
        string footer = powers.Count == 0
            ? LM.Get("label_none").ColorString("#8FA0A8")
            : (string.Join(" ", powers.Take(2)) + (powers.Count > 2 ? " …" : "")).ColorString("#65D66E");

        var tip = new List<string>
        {
            vacant ? LM.Get("office_vacant") : officer.Name,
            $"{LM.Get("OfficialLevel")}: {rank}"
        };
        if (!vacant) tip.Add($"{LM.Get("i_on_office_time")}: {officeObject.GetOnTime()}");
        tip.Add(string.Format(LM.Get("office_history_count"), officeObject.history_officers.Count));
        tip.Add($"{LM.Get("office_powers")}: " +
                (powers.Count == 0 ? LM.Get("label_none") : string.Join(" · ", powers)).ColorString("#65D66E"));
        // 政党政治下标出官员党籍(后宫不标)；不属于任何政党的为"无党派"。
        // 按实际岗位属性显示身份；division 中的部长也是政治任命。
        string rankLine = rank.ColorString("#65D6C4");
        // 律令以外的政体：卡面标出级别，空缺的官位标岗位本身的级别
        GeneralSystems.OfficialRank grade = vacant
            ? GeneralSystems.OfficialRankSystem.OfPost(officeObject, _empire.CoreKingdom)
            : GeneralSystems.OfficialRankSystem.Of(officer);
        if (grade.Shown)
        {
            tip.Add($"{LM.Get(grade.LabelKey)}: {grade.Text}");
            if (!GeneralSystems.OfficialRankSystem.UsesPerformanceLadder(_empire.CoreKingdom))
                rankLine += " " + grade.Name.ColorString("#F3C34A");
        }
        bool careerPost = o == null && GeneralSystems.ParliamentSystem.IsCareerCivilServiceOffice(_empire, oid);
        if (!vacant && careerPost && GeneralSystems.PartySystem.IsActive(_empire))
        {
            rankLine += " " + LM.Get("bureau_career_civil_servant").ColorString("#8FA0A8");
            tip.Add(string.Format(LM.Get("bureau_officer_party"), LM.Get("bureau_career_civil_servant"))
                .ColorString("#C9A7E8"));
        }
        else if (!vacant && titleHex != HaremTitleHex && GeneralSystems.PartySystem.IsActive(_empire))
        {
            FixedFaction party = FactionPeople.FactionOf(officer);
            bool member = party != null && party.IsParty;
            string partyName = member ? party.Name : LM.Get("party_label_none");
            rankLine += " " + partyName.ColorString(member ? "#C9A7E8" : "#8FA0A8");
            tip.Add(string.Format(LM.Get("bureau_officer_party"), member
                ? $"{party.Name} [{GeneralSystems.PartySystem.GetIdeologyName(party.Ideology)}]"
                : partyName).ColorString("#C9A7E8"));
        }
        // 行政区卡片点一下直接打开对应的国家界面
        Kingdom province = o as Kingdom;
        UnityAction openKingdom = null;
        if (province != null && !province.isRekt())
        {
            tip.Add(LM.Get("bureau_open_kingdom_hint").ColorString("#7FD8EA"));
            openKingdom = () =>
            {
                if (province.isRekt()) return;
                KingdomOverviewWindow.Open(province);
            };
        }

        return BuildNode(officeName, titleHex, officer,
            (vacant ? LM.Get("office_vacant") : officer.Name).ColorString(vacant ? "#8FA0A8" : "#F2EEE2"),
            rankLine, footer, $"office_{oid}", string.Join("\n", tip),
            () => ChangeOfficer(officeObject), highlight: false, onClick: openKingdom, warOf: province);
    }

    // 金字塔顶端的君主
    private GameObject BuildSovereignNode()
    {
        // 君主按人认(君主改纯数据后多半没有实体，见 KingdomRulers)
        GeneralSystems.PersonView emperor = _empire.EmperorPerson;
        string name = emperor.Exists ? emperor.Name : LM.Get("office_vacant");
        string title = GeneralSystems.RepublicSystem.IsRepublic(_empire)
            ? GeneralSystems.RepublicSystem.GetHeadOfStateTitle(_empire)
            // 穿越政体没有君主：执委会主席(元老院主席)
            : _empire.CoreKingdom.GetRegime()?.type == RegimeType.Transmigrant
                ? LM.Get(GeneralSystems.DynastyNaming.RankKey(RegimeType.Transmigrant, 0, _empire.CoreKingdom))
                : LM.Get("bureau_sovereign");
        return BuildNode(title, "#F3C34A", emperor,
            name.ColorString(emperor.Exists ? "#F2EEE2" : "#8FA0A8"),
            _empire.GetEmpireName().ColorString("#65D6C4"), "", $"sovereign_{_empire.id}",
            $"{name}\n{_empire.GetEmpireName()}", null, highlight: true);
    }

    // 现任官员在各项权能上的加成(没有实体的按人物才干，见 OfficePeople.CalcPower)；空缺记 0
    private List<string> GetPowerEntries(OfficeObject officeObject, GeneralSystems.PersonView officer) =>
        officeObject.powers.Select(power => OfficeManager.AllPower.Contains(power)
            ? $"{power}{(officer.Exists ? OfficePeople.CalcPower(officer, power, _empire).addition[power] : 0)}"
            : power.ToString()).ToList();

    // "权能 人事5 · 军事10"：权能名 + 现任官员在这项上的加成；没有权能就写"无"。
    private string BuildPowerLine(OfficeObject officeObject, GeneralSystems.PersonView officer)
    {
        string label = LM.Get("office_powers").ColorString("#A8B8BE");
        List<string> powers = GetPowerEntries(officeObject, officer);
        if (powers.Count == 0) return $"{label} {LM.Get("label_none")}";
        return $"{label} {string.Join(" · ", powers).ColorString("#65D66E")}";
    }

    // ── 卡片部件 ──
    // 官职卡和爵位卡共用：标题行(名称 + 小字角标 + 可选的更换按钮)，下面左头像、右几行信息。
    private const float CardWidth = 100f;
    private const float CardHeight = 55f;

    private void AddPersonCard(AutoGridLayoutGroup parent, string title, string badge, Actor actor,
        List<string> lines, UnityAction onChange)
    {
        parent.AddChild(BuildPersonCard(title, badge, GeneralSystems.PersonView.Of(actor), lines, onChange));
    }

    private void AddPersonCard(AutoGridLayoutGroup parent, string title, string badge, GeneralSystems.PersonView person,
        List<string> lines, UnityAction onChange)
    {
        parent.AddChild(BuildPersonCard(title, badge, person, lines, onChange));
    }

    private GameObject BuildPersonCard(string title, string badge, GeneralSystems.PersonView person, List<string> lines,
        UnityAction onChange)
    {
        var card = _root.BeginVertGroup(new Vector2(CardWidth, CardHeight), pSpacing: 1,
            pAlignment: TextAnchor.UpperCenter, pPadding: new RectOffset(5, 5, 4, 3));

        var header = card.BeginHoriGroup(new Vector2(CardWidth - 10f, 10f), TextAnchor.MiddleLeft, 2);
        string headerText = string.IsNullOrEmpty(badge) ? title : $"{title} {badge.ColorString("#8FA0A8")}";
        var titleText = header.AddTextIntoHoriLayout(headerText, true, TextAnchor.MiddleLeft,
            new Vector2(onChange == null ? CardWidth - 12f : CardWidth - 23f, 10f));
        titleText.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        if (onChange != null)
            header.AddButtonIntoHoriLayout("change_officer", "", onChange,
                SpriteTextureLoader.getSprite("ui/changeOfficer"), size: new Vector2(9, 9), showTip: true);

        var body = card.BeginHoriGroup(new Vector2(CardWidth - 10f, CardHeight - 18f), TextAnchor.MiddleLeft, 2);
        body.AddPersonViewIntoHoriLayout(person);
        var info = body.BeginVertGroup(new Vector2(CardWidth - 44f, CardHeight - 18f), pSpacing: 0,
            pAlignment: TextAnchor.MiddleLeft);
        for (int i = 0; i < lines.Count; i++)
        {
            var line = info.AddTextIntoVertLayout(lines[i], true, TextAnchor.MiddleLeft,
                new Vector2(CardWidth - 44f, 8.5f));
            line.UseFixedFontSize(i == 0 ? 6 : 5, HorizontalWrapMode.Overflow);
        }

        card.transform.AddStretchBackground("FactionFrame", size: new Vector2(CardWidth, CardHeight));
        pool.Add(card.gameObject);
        return card.gameObject;
    }

    // ── 官职金字塔 ──
    // 跟制度科技树同一套 GraphView：可拖拽平移、滚轮缩放。自上而下按品级一层一层往下排——
    // 君主 → 后宫 → 中央部门 → 下级部门 → 行政区，每一层居中，越往下人越多，整体呈金字塔。
    // 一层超过 MaxCardsPerRow 张就折成几行，免得最底下的行政区一行拉得太长。
    private float GraphWidth => _contentWidth;
    private const float GraphHeight = 240f;
    private const int MaxCardsPerRow = 6;
    private const float NodeWidth = 72f;
    private const float NodeHeight = 80f;
    private const float CardGapX = 6f;
    private const float RowGapY = 12f;
    private const float TierLabelHeight = 14f;
    private const float GraphPadding = 12f;
    private const string HaremTitleHex = "#F29BC0";
    private const string OfficeTitleHex = "#F3C34A";
    private GraphView _officeGraph;

    private void ShowOfficePyramid()
    {
        var space = _root.BeginVertGroup(pSpacing: 2, pAlignment: TextAnchor.UpperCenter);
        pool.Add(space.gameObject);
        AddSectionHeader(space, LM.Get(GeneralSystems.OfficialRankSystem.PyramidKey(_empire)), "ui/icons/iconKingdom");
        var header = space.BeginHoriGroup(new Vector2(GraphWidth, 12f), TextAnchor.MiddleCenter, 3);
        var hint = header.AddTextIntoHoriLayout(LM.Get("bureau_graph_hint").ColorString("#8FA0A8"), true,
            TextAnchor.MiddleLeft, new Vector2(GraphWidth - 40f, 11f));
        hint.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        header.AddButtonIntoHoriLayout("institution_graph_reset", LM.Get("institution_graph_reset"),
            () => _officeGraph?.ResetView(), size: new Vector2(32, 10));
        _officeGraph = GraphView.Create(space.transform, new Vector2(GraphWidth, GraphHeight),
            GraphOrientation.Vertical, objectName: "BureauOfficeGraph");
        _officeGraph.SetClampMargin(new Vector2(NodeWidth / 2f, NodeHeight / 2f));

        var tiers = new List<(string label, List<GameObject> cards)>
        {
            ("", new List<GameObject> { BuildSovereignNode() })
        };
        void AddTier(string labelKey, IEnumerable<GameObject> cards)
        {
            List<GameObject> built = cards.Where(card => card != null).ToList();
            if (built.Count > 0) tiers.Add((LM.Get(labelKey), built));
        }
        CenterOffice office = _empire.data.centerOffice ?? new CenterOffice();
        AddTier("Harems", (office.Harems ?? new List<long>()).Select(oid => SafeNode(LM.Get("Harems"), () => BuildOfficeNode(oid, HaremTitleHex))));
        // 穿越政体：主席下面一层是执委会(临时执委会、元老院内阁)各成员，与顶部名单一致
        // (用户 10-29 "临高政体的下面的官职怎么和上面的说明对不上"：以前这里只有主席和行政区)
        if (GeneralSystems.TransmigrantSystem.Of(_empire.CoreKingdom) is TransmigrantState transmigrant)
        {
            List<GameObject> committee = CommitteeNodes(transmigrant).Where(card => card != null).ToList();
            if (committee.Count > 0) tiers.Add((LM.Get(CommitteeKey(transmigrant.stage)), committee));
        }
        AddTier("CoreOffice", (office.CoreOffices ?? new List<long>()).Select(oid =>
            SafeNode(LM.Get("CoreOffice"), () => BuildOfficeNode(oid, OfficeTitleHex))));
        AddTier("Divisions", (office.Divisions ?? new List<long>()).Select(oid =>
            SafeNode(LM.Get("Divisions"), () => BuildOfficeNode(oid, OfficeTitleHex))));
        AddTier("province", _empire.kingdoms_hashset.Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).Select(kingdom =>
            SafeNode(kingdom.data.name, () => BuildOfficeNode(kingdom.GetOfficeID(), OfficeTitleHex, kingdom))));
        LayoutPyramid(tiers);
    }

    private void LayoutPyramid(List<(string label, List<GameObject> cards)> tiers)
    {
        // 先把每层折成行，算出整张图的尺寸，再从上往下摆
        var rows = new List<(string label, List<GameObject> cards)>();
        foreach ((string label, List<GameObject> cards) in tiers)
            for (int start = 0; start < cards.Count; start += MaxCardsPerRow)
                rows.Add((start == 0 ? label : "", cards.Skip(start).Take(MaxCardsPerRow).ToList()));

        float RowWidth(int count) => count * NodeWidth + (count - 1) * CardGapX;
        float contentWidth = rows.Max(row => RowWidth(row.cards.Count)) + GraphPadding * 2f;
        float contentHeight = GraphPadding * 2f + rows.Sum(row =>
            NodeHeight + (string.IsNullOrEmpty(row.label) ? 0f : TierLabelHeight)) + (rows.Count - 1) * RowGapY;

        Transform content = _officeGraph.ContentTransform;
        Vector2 half = new Vector2(NodeWidth / 2f, NodeHeight / 2f);
        var edgeColor = new Color(0.53f, 0.78f, 0.86f, 0.75f);
        float top = contentHeight / 2f - GraphPadding;
        float? previousRowY = null;
        foreach ((string label, List<GameObject> cards) in rows)
        {
            if (!string.IsNullOrEmpty(label))
            {
                CreateTierLabel(content, label, new Vector2(0f, top - TierLabelHeight / 2f));
                top -= TierLabelHeight;
            }
            float rowY = top - NodeHeight / 2f;
            float startX = -RowWidth(cards.Count) / 2f + NodeWidth / 2f;
            for (int i = 0; i < cards.Count; i++)
            {
                var position = new Vector2(startX + i * (NodeWidth + CardGapX), rowY);
                // 连线从上一层的中轴垂下来再分到每张卡片，像一棵倒挂的树
                if (previousRowY.HasValue)
                    _officeGraph.CreateElbow(new Vector2(0f, previousRowY.Value), position, half, edgeColor);
                PlaceInGraph(cards[i], content, position);
            }
            previousRowY = rowY;
            top = rowY - NodeHeight / 2f - RowGapY;
        }

        var contentSize = new Vector2(contentWidth, contentHeight);
        // 打开时按宽度缩到尽量装下(不低于 GraphView 的下限)，顶端贴住视口上沿，从君主开始往下看
        float fitScale = Mathf.Clamp(GraphWidth / contentWidth, 0.45f, 1f);
        var fitPosition = new Vector2(0f, GraphHeight / 2f - contentHeight * fitScale / 2f);
        _officeGraph.SetContent(contentSize, fitScale, fitPosition);
    }

    private static void PlaceInGraph(GameObject card, Transform content, Vector2 position)
    {
        var rect = card.GetComponent<RectTransform>();
        rect.SetParent(content, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one;
        rect.anchoredPosition = position;
    }

    // 层级标题做成一枚深色小胶囊，压在连线上，比裸字清楚
    private static void CreateTierLabel(Transform content, string text, Vector2 position)
    {
        SimpleText pill = Instantiate(SimpleText.Prefab, content);
        pill.Setup(text.ColorString("#F3C34A"), TextAnchor.MiddleCenter, new Vector2(64f, 11f));
        pill.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        RectTransform rect = pill.GetComponent<RectTransform>();
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one;
        rect.anchoredPosition = position;
        foreach (Graphic graphic in pill.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
    }

    // 竖版节点卡：标题条 / 头像 / 姓名 / 官阶 / 权能，右上角一个小的更换按钮。
    // 用绝对坐标摆放，不走布局组——布局组在这么小的卡片里总是把文字挤到一角。
    private GameObject BuildNode(string title, string titleHex, Actor actor, string nameLine, string rankLine,
        string footerLine, string tipKey, string tipBody, UnityAction onChange, bool highlight,
        UnityAction onClick = null, Kingdom warOf = null) =>
        BuildNode(title, titleHex, GeneralSystems.PersonView.Of(actor), nameLine, rankLine, footerLine, tipKey, tipBody, onChange,
            highlight, onClick, warOf);

    // 按人(纯净地图下的数据官员没有实体：头像照人物表画)
    private GameObject BuildNode(string title, string titleHex, GeneralSystems.PersonView person, string nameLine, string rankLine,
        string footerLine, string tipKey, string tipBody, UnityAction onChange, bool highlight,
        UnityAction onClick = null, Kingdom warOf = null)
    {
        var root = new GameObject("OfficeNode", typeof(RectTransform), typeof(CanvasGroup));
        var rect = root.GetComponent<RectTransform>();
        rect.SetParent(_officeGraph.ContentTransform, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(NodeWidth, NodeHeight);
        root.transform.AddStretchBackground(highlight ? "FactionFrame_dominate" : "FactionFrame",
            new Vector2(NodeWidth, NodeHeight));
        // 空缺的官位整体压暗
        root.GetComponent<CanvasGroup>().alpha = !person.Exists ? 0.7f : 1f;

        SimpleText titleBar = Instantiate(SimpleText.Prefab, rect);
        titleBar.Setup(title.ColorString(titleHex), TextAnchor.MiddleCenter, new Vector2(NodeWidth - 12f, 11f));
        titleBar.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        titleBar.text.fontStyle = FontStyle.Bold;
        PlaceChild(titleBar.GetComponent<RectTransform>(), new Vector2(0f, NodeHeight / 2f - 10f));
        foreach (Graphic graphic in titleBar.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;

        var avatar = _root.BeginHoriGroup(new Vector2(30f, 30f), TextAnchor.MiddleCenter, 0);
        avatar.AddPersonViewIntoHoriLayout(person);
        PlaceChild(avatar.GetComponent<RectTransform>(), new Vector2(0f, 9f), rect);

        CreateNodeText(rect, nameLine, -13f, 6, FontStyle.Bold);
        CreateNodeText(rect, rankLine, -21f, 5, FontStyle.Normal);
        if (!string.IsNullOrEmpty(footerLine)) CreateNodeText(rect, footerLine, -29f, 5, FontStyle.Normal);

        if (onChange != null)
        {
            var buttonHolder = _root.BeginHoriGroup(new Vector2(9f, 9f), TextAnchor.MiddleCenter, 0);
            buttonHolder.AddButtonIntoHoriLayout("change_officer", "", onChange,
                SpriteTextureLoader.getSprite("ui/changeOfficer"), size: new Vector2(8f, 8f), showTip: true);
            PlaceChild(buttonHolder.GetComponent<RectTransform>(),
                new Vector2(NodeWidth / 2f - 8f, NodeHeight / 2f - 17f), rect);
        }

        if (onClick != null)
        {
            // 点击整张卡片；拖拽平移时 Unity 不会再派发点击，不会误触
            Button button = root.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(onClick);
        }
        // 行政区正在打仗：左上角挂战争图标，点开看战争详情(见 WarBadge)
        UI.Components.WarBadge.Place(rect, warOf, new Vector2(-NodeWidth / 2f + 8f, NodeHeight / 2f - 17f), 9f);
        UIHelper.AttachTextTooltip(root, $"bureau_{tipKey}", title, tipBody);
        pool.Add(root);
        return root;
    }

    private static void PlaceChild(RectTransform child, Vector2 position, RectTransform parent = null)
    {
        if (parent != null) child.SetParent(parent, false);
        var element = child.GetComponent<LayoutElement>() ?? child.gameObject.AddComponent<LayoutElement>();
        element.ignoreLayout = true;
        child.anchorMin = child.anchorMax = new Vector2(0.5f, 0.5f);
        child.pivot = new Vector2(0.5f, 0.5f);
        child.localScale = Vector3.one;
        child.anchoredPosition = position;
    }

    private static void CreateNodeText(RectTransform parent, string text, float y, int fontSize, FontStyle style)
    {
        var textObject = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        var rect = textObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(NodeWidth - 8f, 9f);
        rect.anchoredPosition = new Vector2(0f, y);
        Text label = textObject.GetComponent<Text>();
        label.font = LocalizedTextManager.current_font;
        label.fontSize = fontSize;
        label.fontStyle = style;
        label.alignment = TextAnchor.MiddleCenter;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.supportRichText = true;
        label.raycastTarget = false;
        label.color = Color.white;
        label.text = text;
    }

    // 分区标题：一条深色细条，左侧图标 + 金色标题(原来是一整块灰底大字)
    private void AddSectionHeader(AutoVertLayoutGroup space, string text, params string[] icons)
    {
        var bar = space.BeginHoriGroup(new Vector2(_contentWidth, 15f), TextAnchor.MiddleCenter, 3);
        UIHelper.AddInsetBackground(bar, new Vector2(_contentWidth, 15f));
        UIHelper.AddLayoutIcon(bar.transform, UIHelper.FirstSprite(icons), 11f);
        var label = bar.AddTextIntoHoriLayout(text.ColorString("#F3C34A"), true, TextAnchor.MiddleLeft,
            new Vector2(_contentWidth - 24f, 13f));
        label.UseFixedFontSize(9, HorizontalWrapMode.Overflow);
    }

    private void AddSubHeader(AutoVertLayoutGroup space, string text)
    {
        var label = space.AddTextIntoVertLayout(text, true, TextAnchor.MiddleCenter, new Vector2(_contentWidth, 11f));
        label.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
    }

    private void ChangeOfficer(OfficeObject o=null, Kingdom province=null)
    {
        ConfigData.CURRENT_SELECTED_OFFICE = o;
        SelectedMetas.selected_city = null;
        ScrollWindow.showWindow(nameof(ChangeUnitWindow));
    }
}
