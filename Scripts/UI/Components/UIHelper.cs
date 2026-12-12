using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.api.attributes;
using NeoModLoader.General;
using NeoModLoader.General.UI.Prefabs;
using NeoModLoader.General.UI.Window.Layout;
using NeoModLoader.services;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General.UI.Window.Utils.Extensions;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Components;
public static class UIHelper
{
    /// <summary>
    /// 在运行时动态创建一个 Panel（Image）并挂到 Canvas 下
    /// </summary>
    public static RectTransform CreateUIPanel(string name, Transform parentCanvas)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));

        RectTransform rt = go.GetComponent<RectTransform>();

        rt.SetParent(parentCanvas, false);

        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;

        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;

        Image img = go.GetComponent<Image>();
        img.color = new Color(0, 0, 0, 0);

        return rt;
    }
    public static void ClearChildren(this Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Object.Destroy(parent.GetChild(i).gameObject);
        }
    }
    /// <summary>
    /// 在 parent 下创建一个 VerticalLayoutGroup 容器
    /// </summary>
    public static RectTransform CreateVerticalLayoutContainer(string name, Vector2 size)
    {
        // 1. 新 GameObject：它自带 RectTransform、CanvasRenderer、Image（可无）、VerticalLayoutGroup
        var go = new GameObject(name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),               // 如果你想给它一个背景色／图块
            typeof(VerticalLayoutGroup),
            typeof(ContentSizeFitter)    // 自动根据内部内容调整尺寸
        );

        // 2. 设置到父节点，并保持本地坐标不变
        var rt = go.GetComponent<RectTransform>();

        // 3. 刚创建的 RectTransform 默认 anchorMin=anchorMax=(0.5,0.5)，pivot=(0.5,0.5)
        //    这里举例让它铺满整个父容器（根据需求自行调整）
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;

        // 4. 配置 VerticalLayoutGroup
        var vlg = go.GetComponent<VerticalLayoutGroup>();
        vlg.childAlignment = TextAnchor.UpperCenter;  // 子元素对齐方式
        vlg.spacing = 10;                             // 元素之间的间隔
        vlg.padding = new RectOffset(5, 5, 5, 5);        // 容器四周留白
        vlg.childForceExpandWidth = false;            // 强制子物体宽度填满
        vlg.childForceExpandHeight = false;           // 不自动撑高
        vlg.childControlWidth = false;                 // 允许它控制子宽度
        vlg.childControlHeight = false;                // 允许它控制子高度

        rt.sizeDelta = size;

        // 5. 配置 ContentSizeFitter （如果你想要容器随内容增高／减高）
        var fitter = go.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // 6. （可选）给背景上个半透明，方便调试和视觉分层
        var img = go.GetComponent<Image>();
        img.color = new Color(0, 0, 0, 0);

        return rt;
    }

    /// <summary>
    /// 在 parent 下创建一个 HorizontalLayoutGroup 容器
    /// </summary>
    public static RectTransform CreateHorizontalLayoutContainer(string name, Vector2 size)
    {
        // 1. 新 GameObject：它自带 RectTransform、CanvasRenderer、Image（可无）、HorizontalLayoutGroup
        var go = new GameObject(name,
            typeof(RectTransform),
            typeof(CanvasRenderer),
            typeof(Image),               // 如果你想给它一个背景色／图块
            typeof(HorizontalLayoutGroup),
            typeof(ContentSizeFitter)    // 自动根据内部内容调整尺寸
        );

        // 2. 设置到父节点，并保持本地坐标不变
        var rt = go.GetComponent<RectTransform>();

        // 3. 刚创建的 RectTransform 默认 anchorMin=anchorMax=(0.5,0.5)，pivot=(0.5,0.5)
        //    这里举例让它铺满整个父容器（根据需求自行调整）
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.anchoredPosition = Vector2.zero;
        rt.sizeDelta = Vector2.zero;

        // 4. 配置 HorizontalLayoutGroup
        var vlg = go.GetComponent<HorizontalLayoutGroup>();
        vlg.childAlignment = TextAnchor.UpperCenter;  // 子元素对齐方式
        vlg.spacing = 10;                             // 元素之间的间隔
        vlg.padding = new RectOffset(5, 5, 5, 5);        // 容器四周留白
        vlg.childForceExpandWidth = false;            // 强制子物体宽度填满
        vlg.childForceExpandHeight = true;           // 不自动撑高
        vlg.childControlWidth = false;                 // 允许它控制子宽度
        vlg.childControlHeight = true;                // 允许它控制子高度

        rt.sizeDelta = size;

        // 5. 配置 ContentSizeFitter （如果你想要容器随内容增高／减高）
        var fitter = go.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.MinSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.MinSize;

        // 6. （可选）给背景上个半透明，方便调试和视觉分层
        var img = go.GetComponent<Image>();
        img.color = new Color(0, 0, 0, 0);

        return rt;
    }
    public static void actorClick(Actor actor)
    {
        if (actor != null)
        {
            ActionLibrary.openUnitWindow(actor);
        }
        LogService.LogInfo("点击角色");
    }
    // 头像缩放(用户 2026-10-27 两次截图：帝国窗口里皇帝头像连人带框大了好几倍；官制品级图里行政区长官的卡被头像框撑满)：
    // 别的种族模组(夏人种族)给君主用四倍像素的高清身体帧，只在原版检视面板里缩回去。这里一律按 AvatarScale 显示、
    // 框也按 AvatarScale(框的缩放 × 头像的缩放 = AvatarScale)；身体帧高过 AvatarRefHeight 像素的(高清帧)按比例缩回去，框不跟着变。
    // 以前先按种族缩放收、再在末尾把整体缩放硬改回 1.2，框却还按收小的倍数反放大，高清帧的人框大了四五倍
    private const float AvatarScale = 1.2f, AvatarRefHeight = 16f;

    // 载入头像：人站在水面上时原版取游泳帧，没有游泳帧的种族(模组种族)就抛空引用——以前这一抛，帝国窗口左栏、派系卡等
    // 画到这个人就断了，后面全没了(用户 2026-11-03 截图：左栏只剩国号和元首)。纯净地图下人物隐藏着，站在水面上并不少见。
    // 抛错时按陆上的样子再载一次，还不行返回假，由调用方换通用小人图标
    private static bool _avatarWarned;

    private static bool LoadAvatar(UnitAvatarLoader loader, Actor actor)
    {
        // 虚拟族人落成的新实体：头型没定的按人物表记的种子画(落成前后是同一张脸，见 Person.seed)
        EmpireCraft.Scripts.Data.Person person = EmpireCraft.Scripts.GeneralSystems.People.Of(actor);
        if (person != null && person.Seed != actor.data.id && actor.data.head < 0)
        {
            try
            {
                var seeded = new ActorAvatarData();
                seeded.setData(actor);
                seeded.actor_id = person.Seed;
                loader.load(seeded, true);
                return true;
            }
            catch (Exception)
            {
                // 照原样再载
            }
        }
        try
        {
            loader.load(actor);
            return true;
        }
        catch (Exception exception)
        {
            if (!_avatarWarned)
            {
                _avatarWarned = true;
                LogService.LogWarning($"[EmpireCraft][头像] {actor.getName()}(种族 {actor.asset?.id})头像载入失败，已改按陆上载入(本局只记一次): {exception.Message}");
            }
        }
        try
        {
            var data = new ActorAvatarData();
            data.setData(actor);
            data.is_touching_liquid = false;
            loader.load(data, true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void FitAvatar(UnitAvatarLoader loader)
    {
        if (loader == null) return;
        Sprite sprite = loader._actor_image != null ? loader._actor_image.sprite : null;
        float height = sprite == null ? 0f : sprite.rect.height;
        float scale = height > AvatarRefHeight ? AvatarScale * AvatarRefHeight / height : AvatarScale;
        loader.transform.localScale = new Vector3(scale, scale, 0f);
        if (loader._frame != null) loader._frame.localScale = new Vector3(AvatarScale / scale, AvatarScale / scale, 0f);
    }

    [Hotfixable]
    public static SimpleButton CreateAvatarView(long actor_id, UnityAction action=null, bool pIsAlive=true,
        PersonalClanIdentity pIdentity=null)
    {
        UnitAvatarLoader pPrefab = Resources.Load<UnitAvatarLoader>($"ui/AvatarLoaderFramed");
        SimpleButton clickFrame = UnityEngine.Object.Instantiate(SimpleButton.Prefab);
        UnitAvatarLoader unitLoader = UnityEngine.Object.Instantiate(pPrefab, clickFrame.transform, true);
        // 没有人(空缺、已故、虚拟族人)时按 AvatarScale 显示；有人时载入后按身体帧大小定(见 FitAvatar)
        unitLoader.transform.localScale = new Vector2(AvatarScale, AvatarScale);
        RectTransform rt = clickFrame.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        clickFrame.Icon.raycastTarget = true;

        Actor actor = World.world.units.get(actor_id);
        if (actor?.data == null || actor.isRekt()) actor = null;
        // 没有实体的(虚拟族人、故人)：人物表里记着长相的照原版画(见 PersonAvatar)
        EmpireCraft.Scripts.Data.Person stored =
            actor == null ? EmpireCraft.Scripts.GeneralSystems.PersonRef.Look(actor_id, pIdentity?.id ?? -1L) : null;
        if (action == null)
        {
            // 默认点击：地图上有实体的开原版人物窗口；没有实体(虚拟族人、故人)而找得到族谱身份的，开宗族窗口的本人概览
            clickFrame.Setup(() =>
            {
                if (actor != null)
                {
                    actorClick(actor);
                    return;
                }
                PersonalClanIdentity identity = pIdentity ?? PersonView.Of(actor_id, -1L).Identity;
                if (identity != null) SpecificClanWindow.ShowFor(identity, SpecificClanWindow.Page.Profile);
                // 只有人物表记录、没有族谱身份的人：没有可开的详情，给一句提示
                else if (stored != null) ActionLibrary.showWhisperTip("person_avatar_no_detail");
                else actorClick(null);
            }, SpriteTextureLoader.getSprite(""), pSize: new Vector2(30, 30));
        }
        else
        {
            clickFrame.Setup(action, SpriteTextureLoader.getSprite(""), pSize: new Vector2(30, 30));
        }
        clickFrame.Background.color = new Color(0, 0, 0, 0.0f);
        clickFrame.Icon.color = new Color(0, 0, 0, 0.0f);
        if (actor != null || actor_id > 0 || pIdentity != null)
        {
            clickFrame.Button.OnHover(() =>
            {
                Tooltip.show(unitLoader, "empirecraft_actor", new TooltipData
                {
                    actor = actor,
                    tip_name = actor_id.ToString(),
                    tip_description = (pIdentity?.id ?? -1L).ToString()
                });
            });
            clickFrame.Button.OnHoverOut(Tooltip.hideTooltip);
        }
        bool avatarLoaded = true, storedDrawn = false;
        if (actor != null)
        {
            unitLoader._actor_image.gameObject.SetActive(true);
            avatarLoaded = LoadAvatar(unitLoader, actor);
            FitAvatar(unitLoader);
        }
        else if (stored != null && PersonAvatar.Load(unitLoader, stored))
        {
            storedDrawn = true;
            unitLoader._actor_image.gameObject.SetActive(true);
            FitAvatar(unitLoader);
            // 故人褪一点色(以前压暗到五成多，小头像里谁都一个样)
            if (!pIsAlive || !stored.Alive) unitLoader._actor_image.color = new Color(0.8f, 0.8f, 0.8f, 0.85f);
        }
        else
        {
            unitLoader._actor_image.gameObject.SetActive(false);
        }
        // 虚拟族人(无小人模式：在世但没有实体单位)人物表里没记长相的用通用小人图标；头像实在载不出来的同样用它
        bool virtualPerson = pIsAlive && !storedDrawn &&
                             (!avatarLoaded || actor == null && pIdentity is { is_virtual: true, is_alive: true });
        if (!pIsAlive && !storedDrawn || virtualPerson)
        {
            unitLoader._actor_image.sprite = SpriteTextureLoader.getSprite(virtualPerson ? "ui/virtualPersonIcon" : "ui/deadIcon");
            unitLoader._actor_image.transform.localScale = new Vector2(1, 1);
            var rt1 = unitLoader._actor_image.rectTransform;            // shortcut for GetComponent<RectTransform>()
            rt1.anchorMin       = new Vector2(0.5f, 0.5f);
            rt1.anchorMax       = new Vector2(0.5f, 0.5f);
            rt1.pivot           = new Vector2(0.5f, 0.5f);
            rt1.anchoredPosition = Vector2.up*1;    // 正中央
            rt1.localScale      = Vector3.one;      // 保持原始大小
            unitLoader._actor_image.gameObject.SetActive(true);
        }

        unitLoader.transform.SetAsLastSibling();
        return clickFrame;
    }
    // AbstractWideWindow<T> 不像 AutoLayoutWindow<T> 那样把窗口自身就做成一个 AutoVertLayoutGroup——
    // 它给的只是一个裸的 ContentTransform，要自己在上面搭一层 AutoVertLayoutGroup 才能用
    // BeginVertGroup/AddTextIntoVertLayout 这套。这段就是照抄 NML 里 AutoLayoutWindow.CreateWindow
    // 给 transform_content 做的那一遍初始化(VerticalLayoutGroup 的六个 child* 开关、spacing/padding、
    // ContentSizeFitter)，两个宽窗口共用一份，避免各写一遍还漏配置项。
    public static AutoVertLayoutGroup SetupWideWindowContentRoot(Transform contentTransform,
        float spacing = 2f, RectOffset padding = null, TextAnchor alignment = TextAnchor.UpperCenter)
    {
        contentTransform.gameObject.AddComponent<VerticalLayoutGroup>();
        AutoVertLayoutGroup root = contentTransform.gameObject.AddComponent<AutoVertLayoutGroup>();
        VerticalLayoutGroup layoutGroup = root.layout;
        layoutGroup.childAlignment = alignment;
        layoutGroup.childControlHeight = false;
        layoutGroup.childControlWidth = false;
        layoutGroup.childForceExpandHeight = false;
        layoutGroup.childForceExpandWidth = false;
        layoutGroup.childScaleHeight = false;
        layoutGroup.childScaleWidth = false;
        layoutGroup.spacing = spacing;
        layoutGroup.padding = padding ?? new RectOffset(3, 3, 3, 3);
        ContentSizeFitter fitter = contentTransform.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        return root;
    }

    public const float WidePanelWidth = 440f;

    // 分节标题：与官僚窗口同一套设计语言——深色内嵌条 + 左侧小图标 + 左对齐标题。
    // 图标路径找不到时自动降级为纯文字条，不会出白块
    public static SimpleText AddSectionHeader(this AutoVertLayoutGroup layout, float width, string text,
        string hex = "#F3C34A", bool localize = true, params string[] icons)
    {
        string label = localize ? LM.Get(text) : text;
        var bar = layout.BeginHoriGroup(new Vector2(width, 15f), TextAnchor.MiddleCenter, 3);
        AddInsetBackground(bar, new Vector2(width, 15f));
        Sprite icon = FirstSprite(icons);
        AddLayoutIcon(bar.transform, icon, 11f);
        SimpleText header = bar.AddTextIntoHoriLayout(label.ColorString(hex), true, TextAnchor.MiddleLeft,
            new Vector2(width - (icon != null ? 24f : 10f), 13f));
        header.UseFixedFontSize(9, HorizontalWrapMode.Overflow);
        return header;
    }

    // ═══ 宽窗口设计语言「卷册」：横屏应用式布局 ═══
    // 骨架：左栏(RailWidth)常驻的档案/导航，右栏(PageMainWidth)是当前页内容；右栏内容横向铺开(两栏/三栏/网格)，
    // 尽量一屏看完，不再像窄窗口那样从上往下堆清单。
    // 卡片是唯一容器：像素框 + 标题条(图标·金色标题·右侧状态值) + 细分隔线 + 内容；主指标格(AddKpiTile)大字号压阵。
    public const float RailWidth = 128f;
    public const float PageGap = 4f;
    public const float PageMainWidth = WidePanelWidth - RailWidth - PageGap;       // 308
    public const float CardGap = 4f;
    public const float PageColumnWidth = (PageMainWidth - CardGap) / 2f;           // 152

    // 定宽、高度随内容(卡片/栏用)
    public static void FixPanelWidth(Transform panel, float width)
    {
        var rect = panel as RectTransform;
        if (rect == null) return;
        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        LayoutElement element = panel.GetComponent<LayoutElement>() ?? panel.gameObject.AddComponent<LayoutElement>();
        element.minWidth = width;
        element.preferredWidth = width;
        var fitter = panel.GetComponent<ContentSizeFitter>() ?? panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }

    // 多栏容器：定宽横排，里面放栏卡/指标格
    public static AutoHoriLayoutGroup BeginColumns(this AutoVertLayoutGroup parent, float width)
    {
        var columns = parent.BeginHoriGroup(pSpacing: CardGap, pAlignment: TextAnchor.UpperLeft, pPadding: new RectOffset(0, 0, 0, 0));
        FixPanelWidth(columns.transform, width);
        return columns;
    }

    // 竖排的栏(栏里再放多张卡)
    public static AutoVertLayoutGroup BeginColumn(this AutoHoriLayoutGroup columns, float width)
    {
        var column = columns.BeginVertGroup(pSpacing: CardGap, pAlignment: TextAnchor.UpperCenter, pPadding: new RectOffset(0, 0, 0, 0));
        FixPanelWidth(column.transform, width);
        return column;
    }

    // 卡片(竖排父级里)
    public static AutoVertLayoutGroup BeginCard(this AutoVertLayoutGroup parent, float width, string title = null,
        string titleHex = "#F3C34A", string headerValue = null, params string[] icons)
    {
        var card = parent.BeginVertGroup(pSpacing: 1, pAlignment: TextAnchor.UpperCenter, pPadding: new RectOffset(6, 6, 5, 6));
        return SetupCard(card, width, title, titleHex, headerValue, icons);
    }

    // 卡片(横排父级里，即多栏中的一栏)
    public static AutoVertLayoutGroup BeginColumnCard(this AutoHoriLayoutGroup columns, float width, string title = null,
        string titleHex = "#F3C34A", string headerValue = null, params string[] icons)
    {
        var card = columns.BeginVertGroup(pSpacing: 1, pAlignment: TextAnchor.UpperCenter, pPadding: new RectOffset(6, 6, 5, 6));
        return SetupCard(card, width, title, titleHex, headerValue, icons);
    }

    private static AutoVertLayoutGroup SetupCard(AutoVertLayoutGroup card, float width, string title,
        string titleHex, string headerValue, string[] icons)
    {
        FixPanelWidth(card.transform, width);
        AddCardFrame(card.transform);
        if (!string.IsNullOrEmpty(title)) AddCardTitle(card, width, LocalizeOrRaw(title), titleHex, headerValue, 0f, icons);
        return card;
    }

    // 估算一行文字的显示宽度：汉字约一个字号宽，其余字符约 0.6 个字号(去掉富文本标签)
    public static float EstimateTextWidth(string text, int fontSize)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        string plain = global::System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "");
        float width = 0f;
        foreach (char c in plain) width += c >= 0x2E80 ? fontSize : fontSize * 0.6f;
        return width;
    }

    // 自动换行后大约占几行：分行写的说明(一句定性 + "· "分条)每段各自折行再相加
    public static int EstimateWrappedLines(string text, int fontSize, float width)
    {
        if (string.IsNullOrEmpty(text) || width <= 0f) return 0;
        int lines = 0;
        foreach (string part in text.Split('\n'))
            lines += Mathf.Max(1, Mathf.CeilToInt((EstimateTextWidth(part, fontSize) * 1.1f + 6f) / width));
        return lines;
    }

    // 本地化 key 或现成文本(国名、宪法名这类直接显示)
    public static string LocalizeOrRaw(string text) => !string.IsNullOrEmpty(text) && LM.Has(text) ? LM.Get(text) : text;

    // 像素框(FactionFrame 一类 36×36 的框)切好九宫格的精灵：角不拉伸，只拉中间；方框至少 36 高才不压扁边
    public static Sprite SlicedFrame(string frame)
    {
        if (CardFrames.TryGetValue(frame, out Sprite sliced) && sliced != null) return sliced;
        var source = SpriteTextureLoader.getSprite($"ui/{frame}");
        if (source == null) return null;
        sliced = Sprite.Create(source.texture, source.rect, new Vector2(0.5f, 0.5f),
            source.pixelsPerUnit, 0, SpriteMeshType.FullRect, new Vector4(11, 11, 24, 24));
        CardFrames[frame] = sliced;
        return sliced;
    }

    // 卡片像素框：铺满父级的九宫格(自动高的卡片用；定高面板仍用 AddStretchBackground)
    public static void AddCardFrame(Transform panel, string frame = "FactionFrame")
    {
        Sprite sliced = SlicedFrame(frame);
        if (sliced == null) return;
        var frameObject = new GameObject("CardFrame", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(LayoutElement));
        var rect = frameObject.GetComponent<RectTransform>();
        rect.SetParent(panel, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        Image image = frameObject.GetComponent<Image>();
        image.sprite = sliced;
        image.type = Image.Type.Sliced;
        image.raycastTarget = false;
        frameObject.GetComponent<LayoutElement>().ignoreLayout = true;
        rect.SetAsFirstSibling();
    }

    // 卡片标题条：图标 + 标题 + 右侧状态值，下面一条细分隔线。reserveRight 给调用方在条尾追加小按钮留位置
    public static AutoHoriLayoutGroup AddCardTitle(AutoVertLayoutGroup card, float width, string title, string titleHex,
        string headerValue, float reserveRight, params string[] icons)
    {
        float inner = width - 12f;
        var bar = card.BeginHoriGroup(new Vector2(inner, 14f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        Sprite icon = FirstSprite(icons);
        AddLayoutIcon(bar.transform, icon, 11f);
        float room = inner - reserveRight - (icon != null ? 14f : 0f) - 3f * 2f;
        // 状态值按字数给宽(至少留一半给标题)，长了用悬停滚动
        float valueWidth = string.IsNullOrEmpty(headerValue) ? 0f
            : Mathf.Min(room * 0.6f, Mathf.Max(room - EstimateTextWidth(title, 9) - 4f, room * 0.35f));
        var label = bar.AddTextIntoHoriLayout(title.ColorString(titleHex), true, TextAnchor.MiddleLeft,
            new Vector2(room - valueWidth, 13f));
        label.UseFixedFontSize(9, HorizontalWrapMode.Overflow);
        if (valueWidth > 0f)
        {
            var value = bar.AddTextIntoHoriLayout(headerValue.ColorString("#C8C2B4"), true, TextAnchor.MiddleRight,
                new Vector2(valueWidth, 13f));
            value.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
            HoverMarqueeText.Attach(value);
        }
        card.AddTextIntoVertLayout("", false, TextAnchor.MiddleCenter, new Vector2(inner, 2f));
        return bar;
    }

    // 主指标：小灰标签 + 大字号数值，一张卡放一个压阵
    public static void AddHeroStat(this AutoVertLayoutGroup card, float width, string label, string value, string hex = "#F3C34A")
    {
        float inner = width - 12f;
        var row = card.BeginHoriGroup(new Vector2(inner, 18f), TextAnchor.MiddleLeft, 4, new RectOffset(0, 0, 0, 0));
        var l = row.AddTextIntoHoriLayout(label.ColorString("#8FA0A8"), true, TextAnchor.MiddleLeft, new Vector2(inner * 0.42f, 16f));
        l.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        var v = row.AddTextIntoHoriLayout(value.ColorString(hex), true, TextAnchor.MiddleRight, new Vector2(inner * 0.58f - 4f, 16f));
        v.UseFixedFontSize(12, HorizontalWrapMode.Overflow);
    }

    // 主指标格：深色内嵌底，上行小灰标签、下行大字号数值；页面顶部一排三格用
    public static void AddKpiTile(AutoHoriLayoutGroup row, float width, string label, string value, string hex = "#F3C34A")
    {
        var tile = row.BeginVertGroup(new Vector2(width, 30f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(5, 4, 2, 2));
        AddInsetBackground(tile, new Vector2(width, 30f));
        tile.AddTextIntoVertLayout(label.ColorString("#8FA0A8"), true, TextAnchor.MiddleLeft, new Vector2(width - 9f, 9f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        tile.AddTextIntoVertLayout(value.ColorString(hex), true, TextAnchor.MiddleLeft, new Vector2(width - 9f, 16f))
            .UseFixedFontSize(12, HorizontalWrapMode.Overflow);
    }

    // 指标格：上行小灰标签、下行亮色数值；卡片里一排多格并列用
    public static void AddMetricCell(AutoHoriLayoutGroup row, float width, string label, string value, string hex = "#F2EEE2")
    {
        var cell = row.BeginVertGroup(new Vector2(width, 22f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft, pPadding: new RectOffset(2, 2, 0, 0));
        var l = cell.AddTextIntoVertLayout(label.ColorString("#8FA0A8"), true, TextAnchor.MiddleLeft, new Vector2(width - 4f, 9f));
        l.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        var v = cell.AddTextIntoVertLayout(value.ColorString(hex), true, TextAnchor.MiddleLeft, new Vector2(width - 4f, 12f));
        v.UseFixedFontSize(9, HorizontalWrapMode.Overflow);
    }

    // 条形行：标签 | 按比例填充的条 | 数值(收支构成这类对比用)
    public static void AddBarRow(AutoVertLayoutGroup card, float width, string label, string value, float fill, Color color)
    {
        const float labelWidth = 38f, valueWidth = 38f;
        var row = card.BeginHoriGroup(new Vector2(width, 11f), TextAnchor.MiddleLeft, 3, new RectOffset(0, 0, 0, 0));
        var l = row.AddTextIntoHoriLayout(label, true, TextAnchor.MiddleLeft, new Vector2(labelWidth, 10f));
        l.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(l);
        AddShareBar(row.transform, new Vector2(Mathf.Max(10f, width - labelWidth - valueWidth - 6f), 4f), fill, color);
        row.AddTextIntoHoriLayout(value, true, TextAnchor.MiddleRight, new Vector2(valueWidth, 10f))
            .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
    }

    // 让整块区域可点：没有图形就补一张透明图接收指针，挂一个无过渡的按钮。
    // 里面的小按钮照常各自响应；点在文字/背景上的点击会冒泡到这里。
    public static void MakeClickable(GameObject target, UnityAction action)
    {
        if (target == null || action == null) return;
        Graphic graphic = target.GetComponent<Graphic>();
        if (graphic == null)
        {
            Image hitArea = target.AddComponent<Image>();
            hitArea.color = Color.clear;
            graphic = hitArea;
        }
        graphic.raycastTarget = true;
        Button button = target.GetComponent<Button>() ?? target.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(action);
    }

    // 宽度由窗口确定，高度由子项确定；不能让水平 PreferredSize 又把面板缩回旧窄宽度。
    public static void UseWidePanel(Transform panel)
    {
        var rect = panel as RectTransform;
        if (rect == null) return;
        var parent = panel.parent as RectTransform;
        var layout = parent?.GetComponent<HorizontalOrVerticalLayoutGroup>();
        float available = parent != null ? parent.rect.width - (layout?.padding.horizontal ?? 0) : WidePanelWidth;
        rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
            available > 100f ? Mathf.Min(WidePanelWidth, available) : WidePanelWidth);
        var fitter = panel.GetComponent<ContentSizeFitter>() ?? panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }

    // AbstractWideWindow.SetSize 只改 BackgroundTransform(和标题/关闭按钮)的尺寸，里面的
    // Scroll View、Viewport、Content 和滚动条仍保留窄窗口尺寸。宽窗口必须把这三层一起拉伸；
    // Content 上原版的窄背景也要关掉，否则会在宽图中间留下一个黑色小窗口。
    // 宽窗口的标题栏压在窗口上沿、并不占用窗口内部空间，顶部只需让出边框的厚度；
    // 之前给 40 是照搬窄窗口，结果滚动区可见范围从窗口中部才开始，上面空一大截。
    public const float WideWindowTopMargin = 12f;

    public static void FixWideWindowScrollArea(Transform backgroundTransform, float topMargin = WideWindowTopMargin,
        float bottomMargin = 6f, float sideMargin = 6f)
    {
        if (backgroundTransform == null) return;
        WideWindowScrollArea area = backgroundTransform.GetComponent<WideWindowScrollArea>();
        if (area == null) area = backgroundTransform.gameObject.AddComponent<WideWindowScrollArea>();
        area.Configure(topMargin, bottomMargin, sideMargin);
        PlaceWideWindowBackButton(backgroundTransform);
    }

    // ── 左栏共用组件(帝国、法理、帝国核心、历史等窗口) ──
    public const float RailInset = RailWidth + 10f;
    public const float RailRowHeight = 11f;

    // 左栏卡片：像素框、定宽、高随内容
    public static AutoVertLayoutGroup BeginRailCard(this AutoVertLayoutGroup rail, string frame = "FactionFrame")
    {
        var card = rail.BeginVertGroup(pSpacing: 1, pAlignment: TextAnchor.UpperLeft, pPadding: new RectOffset(4, 4, 4, 4));
        FixPanelWidth(card.transform, RailWidth);
        AddCardFrame(card.transform, frame);
        return card;
    }

    // 左栏一行文字(标题/说明)
    public static SimpleText AddRailText(this AutoVertLayoutGroup card, string text, int fontSize, float height,
        bool wrap = false)
    {
        var label = card.AddTextIntoVertLayout(text, true, TextAnchor.MiddleLeft, new Vector2(RailWidth - 8f, height));
        label.UseFixedFontSize(fontSize, wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow);
        if (!wrap) HoverMarqueeText.Attach(label);
        return label;
    }

    // 左栏紧凑行：标签左、数值右，一行放完(过长时悬停滚动)，隔行垫深色底
    public static void AddRailRow(this AutoVertLayoutGroup card, float width, string label, string value, string hex, int index)
    {
        var row = card.BeginHoriGroup(new Vector2(width, RailRowHeight), TextAnchor.MiddleLeft, 2, new RectOffset(2, 2, 0, 0));
        if (index % 2 == 0) AddInsetBackground(row, new Vector2(width, RailRowHeight));
        float labelWidth = (width - 6f) * 0.45f;
        var labelText = row.AddTextIntoHoriLayout(label.ColorString("#B8C6CC"), true, TextAnchor.MiddleLeft,
            new Vector2(labelWidth, RailRowHeight));
        labelText.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(labelText);
        var valueText = row.AddTextIntoHoriLayout(value.ColorString(hex), true, TextAnchor.MiddleRight,
            new Vector2(width - 6f - labelWidth, RailRowHeight));
        valueText.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(valueText);
    }

    // 左栏输入框：小字标签 + 整宽输入框
    public static TextInput AddRailInput(this AutoVertLayoutGroup card, string label, string value, UnityAction<string> action)
    {
        card.AddRailText(label.ColorString("#8FA0A8"), 6, 9f);
        TextInput input = Object.Instantiate(TextInput.Prefab, null);
        input.Setup(value ?? "", action);
        // NML 输入框的文字开了自动适配字号：框太矮时最小字号放不下，整段文字就不画了(看起来输入不进去)。
        // 给够高度并放低最小字号
        input.SetSize(new Vector2(RailWidth - 8f, 18f));
        Text inputText = input.input.textComponent;
        if (inputText != null)
        {
            inputText.resizeTextMinSize = 6;
            inputText.resizeTextMaxSize = 10;
        }
        card.AddChild(input.gameObject);
        return input;
    }

    // 人口这类大数：万/亿取整(英文 K/M)，窄栏里不折行
    public static string ShortCount(double value)
    {
        bool english = PlayerConfig.dict.TryGetValue("language", out var language) && language.stringVal == "en";
        double absolute = Math.Abs(value);
        if (english)
            return absolute >= 1e6 ? $"{value / 1e6:0.#}M" : absolute >= 1e3 ? $"{value / 1e3:0}K" : $"{value:0}";
        return absolute >= 1e8 ? $"{value / 1e8:0.#}亿" : absolute >= 1e4 ? $"{value / 1e4:0}万" : $"{value:0}";
    }

    // 页头：左侧金色页名，右侧状态摘要(用 · 隔开)，按字数分配宽度
    public static void AddPageHeader(this AutoVertLayoutGroup main, float width, string title, params string[] chips)
    {
        var header = main.BeginHoriGroup(new Vector2(width, 16f), TextAnchor.MiddleLeft, 4, new RectOffset(2, 2, 0, 0));
        string chipText = string.Join("  ·  ", (chips ?? Array.Empty<string>()).Where(chip => !string.IsNullOrEmpty(chip)));
        string titleText = LocalizeOrRaw(title);
        float room = width - 8f;
        float titleWidth = Mathf.Clamp(EstimateTextWidth(titleText, 10) + 6f, room * 0.3f, room * 0.75f);
        float chipWidth = chipText.Length == 0 ? 0f : room - titleWidth;
        var label = header.AddTextIntoHoriLayout(titleText.ColorString("#F3C34A"), true,
            TextAnchor.MiddleLeft, new Vector2(chipText.Length == 0 ? room : titleWidth, 15f));
        label.UseFixedFontSize(10, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(label);
        if (chipWidth <= 0f) return;
        var chipLabel = header.AddTextIntoHoriLayout(chipText.ColorString("#C8C2B4"), true, TextAnchor.MiddleRight,
            new Vector2(chipWidth, 15f));
        chipLabel.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(chipLabel);
    }

    // 清空左栏(先隐藏再销毁，避免这一帧旧卡片还参与布局)
    public static void ClearRail(AutoVertLayoutGroup rail)
    {
        if (rail == null) return;
        foreach (Transform child in rail.transform) child.gameObject.SetActive(false);
        rail.transform.ClearChildren();
    }

    // 横屏骨架的固定左栏：滚动区右移让位，左栏挂在窗口背景上，不随正文滚动
    public static AutoVertLayoutGroup CreateWideWindowRail(Transform backgroundTransform, float width, float inset)
    {
        WideWindowScrollArea area = backgroundTransform.GetComponent<WideWindowScrollArea>();
        area?.SetLeftInset(inset);
        // 视口：左栏太长(帝国窗口人物、国势多)时不再画出窗口底边，裁掉超出的部分、滚轮滚动(见 RailScroller)
        var viewObject = new GameObject("WideWindowRailViewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(RectMask2D));
        var view = viewObject.GetComponent<RectTransform>();
        view.SetParent(backgroundTransform, false);
        view.anchorMin = new Vector2(0f, 0f);
        view.anchorMax = new Vector2(0f, 1f);
        view.pivot = new Vector2(0f, 1f);
        view.offsetMin = new Vector2(8f, 8f);
        view.offsetMax = new Vector2(8f + width, -(WideWindowTopMargin + 3f));
        view.localScale = Vector3.one;
        // 透明底：滚轮在卡片之间的空隙上也接得到
        Image hit = viewObject.GetComponent<Image>();
        hit.color = new Color(0f, 0f, 0f, 0f);
        hit.raycastTarget = true;
        AutoVertLayoutGroup rail = CreateColumn(view, "WideWindowRail", width);
        viewObject.AddComponent<RailScroller>().Rail = (RectTransform)rail.transform;
        return rail;
    }

    // 不随窗口滚动的一列(左栏、地图上的引导卡)：定宽、高度随内容，左上角对齐父物体
    public static AutoVertLayoutGroup CreateColumn(Transform parent, string name, float width)
    {
        var columnObject = new GameObject(name, typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        var rect = columnObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = Vector2.zero;
        rect.localScale = Vector3.one;
        AutoVertLayoutGroup column = columnObject.AddComponent<AutoVertLayoutGroup>();
        VerticalLayoutGroup layout = column.layout;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlHeight = false;
        layout.childControlWidth = false;
        layout.childForceExpandHeight = false;
        layout.childForceExpandWidth = false;
        layout.spacing = 4f;
        layout.padding = new RectOffset(0, 0, 0, 0);
        FixPanelWidth(columnObject.transform, width);
        columnObject.AddComponent<RailSettler>();
        return column;
    }

    // 原版返回按钮(empty 窗口预制体的 BackButtonContainer，挂在窗口根上、居中)按 240×320 的窄窗摆在左上角外缘；
    // 宽窗口把整个容器平移同样的相对位置。显示/隐藏、上一窗口图标、点击返回都仍由原版 WindowHistory 负责。
    public static void PlaceWideWindowBackButton(Transform backgroundTransform)
    {
        var background = backgroundTransform as RectTransform;
        ScrollWindow window = background?.parent?.GetComponent<ScrollWindow>();
        var container = window?._back_button_container?.transform as RectTransform;
        if (container == null) return;
        Vector2 size = background.sizeDelta;
        if (size.x <= 240f && size.y <= 320f) return;
        container.anchoredPosition = new Vector2(-(size.x - 240f) / 2f, (size.y - 320f) / 2f);
    }

    public static IEnumerator StabilizeWideWindowScrollArea(Transform backgroundTransform,
        float topMargin = WideWindowTopMargin, float bottomMargin = 6f, float sideMargin = 6f)
    {
        // Re-apply after the empty-window opening animation and its first layout passes. Those
        // passes restore the prefab's original narrow scrollbar coordinates.
        for (int frame = 0; frame < 3; frame++)
        {
            yield return CoroutineHelper.wait_for_next_frame;
            FixWideWindowScrollArea(backgroundTransform, topMargin, bottomMargin, sideMargin);
        }
        yield return new WaitForSecondsRealtime(0.2f);
        FixWideWindowScrollArea(backgroundTransform, topMargin, bottomMargin, sideMargin);
    }

    public static TextInput GenerateTextInput(this Transform parent, Vector2 size=default, Vector2 offset=default, string default_text = "", UnityAction<string> action = null, TextInput input=null)
    {
        Vector2 dSize = size==default?new Vector2(130, 15):size;
        TextInput inputComp;
        if (input == null)
        {
            inputComp = GameObject.Instantiate(TextInput.Prefab, parent);
        }
        else
        {
            inputComp = input;
        }

        if (action != null)
        {
            inputComp.Setup("", action);
        }
        inputComp.SetSize(dSize);
        inputComp.input.textComponent.alignment = TextAnchor.MiddleCenter;
        var rt1 = inputComp.input.GetComponent<RectTransform>();
        rt1.sizeDelta = dSize;
        if (offset != default)
        {
            inputComp.transform.localPosition = Vector3.up*offset.y+Vector3.left*offset.x;
        }
        inputComp.input.text = default_text;

        if (inputComp.input.placeholder == null)
        {
            inputComp.input.SetupPlaceholder(inputComp.text.font,"请输入您的内容", Color.yellow);
        }
        inputComp.transform.SetAsLastSibling();
        return inputComp;
    }

    public static AutoVertLayoutGroup AddActorViewIntoVertLayout(this AutoVertLayoutGroup layout, Actor actor, SimpleButton button=null, string description="")
    {
        AutoVertLayoutGroup avatarLayoutGroup = layout.BeginVertGroup(new Vector2(30, 30), pSpacing:15, pAlignment: TextAnchor.MiddleCenter);

        long id = actor?.data == null || actor.isRekt() ? -1L : actor.getID();
        SimpleButton clickFrame = CreateAvatarView(id, pIsAlive:true);
        if (button != null)
        {
            avatarLayoutGroup.AddChild(button.gameObject);
        }
        avatarLayoutGroup.AddChild(clickFrame.gameObject);
        if (description != "")
        {
            avatarLayoutGroup.AddTextIntoVertLayout("\n\n"+description, true, TextAnchor.MiddleCenter, new Vector2(20, 20), ignorePosition:true);
        }
        avatarLayoutGroup.transform.localPosition = Vector3.zero;
        return avatarLayoutGroup;
    }

    public static void ShowTrait(this Transform parent, string traitName)
    {
        ActorTraitButton traitButton = Resources.Load<ActorTraitButton>($"ui/unit_window_elements/ActorTraitButton");
        var go = Object.Instantiate(traitButton.gameObject, parent, false);
        var comp = go.GetComponent<ActorTraitButton>();
        comp.load(traitName);
        comp.unlockElement();
        comp.fillTooltipData(AssetManager.traits.get(traitName));
        // 垫内凹小格(同人物概览、原版人物窗口的特质格，见 TraitButtonInset)
        TraitButtonInset.Decorate(go.transform);
        if (go.TryGetComponent(out DraggableLayoutElement component))
        {
            component.enabled = false;
        }
    }
    public static void AddTraitIntoVertLayout(this AutoVertLayoutGroup parent, string traitName)
    {
        parent.transform.ShowTrait(traitName);
    }
    public static void AddTraitIntoHoriLayout(this AutoHoriLayoutGroup parent, string traitName)
    {
        parent.transform.ShowTrait(traitName);
    }
    [Hotfixable]
    public static void ShowActorPowerCard(this Actor pActor, OfficerPowerType pPower, AutoHoriLayoutGroup parent, Empire empire, UnityAction action = null)
    {
        var contentSpace = parent.BeginVertGroup(pAlignment:TextAnchor.MiddleCenter);
        contentSpace.AddTextIntoVertLayout(pActor.name, hideBackground:true, TextAnchor.MiddleCenter);
        var actorSpace = contentSpace.BeginHoriGroup(pAlignment: TextAnchor.MiddleCenter);
        actorSpace.AddActorViewIntoHoriLayout(pActor);
        actorSpace.AddButtonIntoHoriLayout("add_member", "", action: action, SpriteTextureLoader.getSprite("ui/setOfficer"), size: new Vector2(8, 8));
        contentSpace.AddTextIntoVertLayout(pActor.IsOnOffice() ? (pActor.GetOffice()?.GetName()??"无") : "无", hideBackground:true, TextAnchor.MiddleCenter);
        EmpireAddition personalAddition = new EmpireAddition();
        foreach (var power in OfficeManager.AllPower)
        {
            var addition = pActor.CalcPower(power, empire);
            personalAddition.Add(addition);
        }
        contentSpace.AddTextIntoVertLayout($"{pPower.ToString()}: {personalAddition.addition[pPower].ToString().ColorString(pColor:personalAddition.addition[pPower]>=0? Color.green : Color.red)}", 
            anchor: TextAnchor.MiddleCenter, size: new Vector2(80, 15));
        contentSpace.transform.AddStretchBackground("FactionFrame", size: new Vector2(85, 90));
    }
    [Hotfixable]
    public static void ShowActorPerformanceCard(this Actor pActor, AutoHoriLayoutGroup parent, UnityAction action = null)
    {
        var identity = pActor.GetIdentity();
        if (identity == null) return;
        var contentSpace = parent.BeginVertGroup(pAlignment:TextAnchor.MiddleCenter);
        contentSpace.AddTextIntoVertLayout(pActor.name, hideBackground:true, TextAnchor.MiddleCenter);
        var actorSpace = contentSpace.BeginHoriGroup(pAlignment: TextAnchor.MiddleCenter);
        actorSpace.AddActorViewIntoHoriLayout(pActor);
        actorSpace.AddButtonIntoHoriLayout("add_member", "", action: action, SpriteTextureLoader.getSprite("ui/setOfficer"), size: new Vector2(8, 8));
        contentSpace.AddTextIntoVertLayout(pActor.IsOnOffice() ? (pActor.GetOffice()?.GetName()??"无") : "无", hideBackground:true, TextAnchor.MiddleCenter);
        contentSpace.AddTextIntoVertLayout($"绩效值: {(int)identity.TotalPerformance}", anchor: TextAnchor.MiddleCenter, size: new Vector2(80, 15));
        contentSpace.transform.AddStretchBackground("FactionFrame", size: new Vector2(85, 90));
    }
    public static AutoVertLayoutGroup AddActorViewIntoHoriLayout(this AutoHoriLayoutGroup layout, Actor actor, SimpleButton button=null, string description="")
    {
        AutoVertLayoutGroup avatarLayoutGroup = layout.BeginVertGroup(new Vector2(30, 30), pSpacing:15, pAlignment: TextAnchor.MiddleCenter);

        long id = actor?.data == null || actor.isRekt() ? -1L : actor.getID();
        SimpleButton clickFrame = CreateAvatarView(id, pIsAlive:true);
        if (button != null)
        {
            avatarLayoutGroup.AddChild(button.gameObject);
        }
        avatarLayoutGroup.AddChild(clickFrame.gameObject);
        if (description != "")
        {
            avatarLayoutGroup.AddTextIntoVertLayout("\n\n"+description, true, TextAnchor.MiddleCenter, new Vector2(20, 20), ignorePosition:true);
        }
        avatarLayoutGroup.transform.localPosition = Vector3.zero;
        return avatarLayoutGroup;
    }
    // 人物视图的头像(2026-12-01 第 7 期：纯净地图下派系成员、首领、宠臣可以没有实体)：有实体的同 AddActorViewIntoHoriLayout；
    // 没有实体的按人物表画，点开宗族窗口的本人概览(见 CreateAvatarView)
    public static AutoVertLayoutGroup AddPersonViewIntoHoriLayout(this AutoHoriLayoutGroup layout, PersonView person)
    {
        if (person.Body != null || !person.Exists) return layout.AddActorViewIntoHoriLayout(person.Body);
        AutoVertLayoutGroup avatarLayoutGroup = layout.BeginVertGroup(new Vector2(30, 30), pSpacing:15, pAlignment: TextAnchor.MiddleCenter);
        SimpleButton clickFrame = CreateAvatarView(person.Id, pIsAlive: person.Alive, pIdentity: person.Identity);
        avatarLayoutGroup.AddChild(clickFrame.gameObject);
        avatarLayoutGroup.transform.localPosition = Vector3.zero;
        return avatarLayoutGroup;
    }
    public static SimpleText AddTextIntoVertLayout(this AutoVertLayoutGroup layout, string text, bool hideBackground=false, TextAnchor anchor=TextAnchor.MiddleLeft, Vector2 size=default, bool ignorePosition=false, HorizontalWrapMode mode= HorizontalWrapMode.Overflow)
    {
        SimpleText timeText = Object.Instantiate(SimpleText.Prefab, layout.transform);
        timeText.Setup(text, pSize: size==default?new Vector2(50, 10):size, pAlignment:anchor);
        if (hideBackground)
        {
            timeText.background.enabled = false;
        }

        if (ignorePosition)
        {
            var le = timeText.GetComponent<LayoutElement>() ?? timeText.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
            // 关键：让鼠标穿透
            foreach (var g in timeText.GetComponentsInChildren<Graphic>(true))
                g.raycastTarget = false;
        }

        return timeText;
    }
    public static SimpleText AddTextIntoGridLayout(this AutoGridLayoutGroup layout, string text, bool hideBackground=false, TextAnchor anchor=TextAnchor.MiddleLeft, Vector2 size=default, bool ignorePosition=false, HorizontalWrapMode mode= HorizontalWrapMode.Overflow)
    {
        SimpleText timeText = Object.Instantiate(SimpleText.Prefab, layout.transform);
        timeText.Setup(text, pSize: size==default?new Vector2(50, 10):size, pAlignment:anchor);
        if (hideBackground)
        {
            timeText.background.enabled = false;
        }

        if (ignorePosition)
        {
            var le = timeText.GetComponent<LayoutElement>() ?? timeText.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
            // 关键：让鼠标穿透
            foreach (var g in timeText.GetComponentsInChildren<Graphic>(true))
                g.raycastTarget = false;
        }

        return timeText;
    }
    public static SimpleText AddTextIntoHoriLayout(this AutoHoriLayoutGroup layout, string text, bool hideBackground=false, TextAnchor anchor=TextAnchor.MiddleLeft, Vector2 size=default, bool ignorePosition=false, HorizontalWrapMode mode= HorizontalWrapMode.Overflow)
    {
        SimpleText timeText = Object.Instantiate(SimpleText.Prefab, layout.transform);
        timeText.Setup(text, pSize: size==default?new Vector2(50, 10):size, pAlignment:anchor);
        if (hideBackground)
        {
            timeText.background.enabled = false;
        }
        if (ignorePosition)
        {
            var le = timeText.GetComponent<LayoutElement>() ?? timeText.AddComponent<LayoutElement>();
            le.ignoreLayout = true;
            // 关键：让鼠标穿透
            foreach (var g in timeText.GetComponentsInChildren<Graphic>(true))
                g.raycastTarget = false;
        }
        
        return timeText;
    }

    public static AdvancedButton AddButtonIntoVertLayout(this AutoVertLayoutGroup layout, string buttonID, string text="", UnityAction action=null, Sprite icon=null, Sprite background=null, Vector2 size=default, bool isToggle=false, bool showTip=false, bool hideBackground=false, bool customIcon=false, int iconType=0)
    {
        AdvancedButton button = Object.Instantiate(AdvancedButton.Prefab, layout.transform);
        button.Setup(buttonID, action, icon, text, size, backgroundSprite:background, isToggle:isToggle,  showTip:showTip, iconType:iconType);
        button.Background.enabled = !hideBackground;
        return button;
    }    
    public static AdvancedButton AddNormalOptionIntoHori(this Transform parent, AutoHoriLayoutGroup container, string title, UnityAction action, bool option, bool hasIcon=false, bool isOption=false, int index = -1, Vector2 size=default, bool hasTitle=true)
    {
        int toggleType;
        if (!isOption)
        {
            toggleType = 1;
            if (hasTitle)
            {
                container.AddTextIntoHoriLayout(LM.Get(title), hideBackground:true);
            }
        }
        else
        {
            toggleType = 0;
        }
        var button = container.AddButtonIntoHoriLayout(isOption?title+index:title, isToggle:true, size:size==default?new Vector2(15, 15):size, showTip:true, customIcon:hasIcon, iconType:toggleType);
        button.Button.onClick.RemoveAllListeners();
        button.Button.onClick.AddListener(action);
        button.SetStatus(option);
        button.Background.enabled = false;
        container.transform.SetParent(parent);
        return button;
    }
    public static AdvancedButton AddNormalOptionIntoVert(this Transform parent, AutoVertLayoutGroup container, string title, UnityAction action, bool option, bool hasIcon=false, bool isOption=false, int index = -1, Vector2 size=default, bool hasTitle=true)
    {
        int toggleType;
        if (!isOption)
        {
            toggleType = 1;
            if (hasTitle)
            {
                container.AddTextIntoVertLayout(LM.Get(title), hideBackground:true);
            }
        }
        else
        {
            toggleType = 0;
        }
        var button = container.AddButtonIntoVertLayout(isOption?title+index:title, isToggle:true, size:size==default?new Vector2(15, 15):size, showTip:true, customIcon:hasIcon, iconType:toggleType);
        button.Button.onClick.RemoveAllListeners();
        button.Button.onClick.AddListener(action);
        button.SetStatus(option);
        button.Background.enabled = false;
        container.transform.SetParent(parent);
        return button;
    }
    public static List<AdvancedButton> AddMultipleOption(this Transform parent, AutoHoriLayoutGroup container, string title, UnityAction<string, int> action, int option, int num, bool hasIcon=false)
    {
        List<AdvancedButton> options = new List<AdvancedButton>();
        container.AddTextIntoHoriLayout(LM.Get(title), hideBackground:true);
        for (int i = 0; i < num; i++)
        {
            int index = i; 
            var isOn = option == i;
            var button = parent.AddNormalOptionIntoHori(container, title, ()=>action(title, index), isOn, hasIcon, true, index, size:new Vector2(10, 10));
            options.Add(button);
        }
        return options;
    }
    public static AdvancedButton AddButtonIntoHoriLayout(this AutoHoriLayoutGroup layout, string buttonID, string text="", UnityAction action=null, Sprite icon=null, 
        Sprite background=null, Vector2 size=default, bool isToggle=false, bool showTip=false, bool customIcon=false, int iconType=0, bool hideBackground=false)
    {
        AdvancedButton button = GameObject.Instantiate(AdvancedButton.Prefab, layout.transform);
        button.Setup(buttonID, action, icon, text, size, backgroundSprite: background, isToggle: isToggle,
            showTip: showTip, customIcon: customIcon, iconType: iconType);
        button.Background.enabled = !hideBackground;
        return button;
    }
    public static AdvancedButton AddButtonIntoGirdLayout(this AutoGridLayoutGroup layout, string buttonID, string text="", UnityAction action=null, Sprite icon=null, 
        Sprite background=null, Vector2 size=default, bool isToggle=false, bool showTip=false, bool customIcon=false, int iconType=0, bool hideBackground=false)
    {
        AdvancedButton button = GameObject.Instantiate(AdvancedButton.Prefab, layout.transform);
        button.Setup(buttonID, action, icon, text, size, backgroundSprite:background, isToggle:isToggle,  showTip:showTip, customIcon:customIcon, iconType:iconType);
        button.Background.enabled = !hideBackground;
        return button;
    }
    public static void SetupPlaceholder(this InputField inputField, Font font, string placeholderText, Color color)
    {
        // 1. 创建 Placeholder 子物体
        var go = new GameObject("Placeholder", typeof(RectTransform));
        go.transform.SetParent(inputField.transform, false);

        // 2. 拉伸整个区域
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        // 3. 加 Text 组件做占位
        var txt = go.AddComponent<Text>();
        txt.font = font;
        txt.text = placeholderText;
        txt.color = color;
        txt.alignment = TextAnchor.MiddleLeft;    // 根据你的需求调整
        txt.fontStyle = FontStyle.Italic;

        // 4. 把它赋给 InputField.placeholder
        inputField.placeholder = txt;

        // 5. （可选）为了风格一致，也可以把这个 Text 拖到 inputField.textComponent 的兄弟顺序下
        go.transform.SetAsFirstSibling();
    }
    /// <summary>
    /// 派系显示组件
    /// </summary>
    /// <param name="groups">UI区块组</param>
    /// <param name="layout">决定派系卡片的排列方式</param>
    /// <param name="kingdom">派系所属国家</param>
    public static void InitialFactionSpace(AutoHoriLayoutGroup layout, Kingdom kingdom, List<GameObject> groups=null)
    {
        // 政体窗口和帝国界面统一用同一套横式派系面板，不再各画一套(原来这里是三张竖卡片)。
        if (layout == null) return;
        InitialEmpireFactionSpace(layout, kingdom);
        groups?.Add(layout.gameObject);
    }

    /// <summary>
    /// 帝国总览使用的紧凑派系面板。配置窗口仍使用竖卡片，这里只呈现政治格局摘要。
    /// </summary>
    public static void InitialEmpireFactionSpace(AutoHoriLayoutGroup layout, Kingdom kingdom)
    {
        if (layout == null || kingdom == null || kingdom.isRekt()) return;
        layout.gameObject.name = "EmpireFactionOverview";

        Regime regime = kingdom.GetRegime();
        if (regime == null)
        {
            kingdom.LoadRegime();
            regime = kingdom.GetRegime();
        }
        if (regime == null) return;

        List<FixedFaction> factions = regime.GetPlayerFactions()?.Where(faction => faction != null).ToList()
                                      ?? new List<FixedFaction>();
        Empire empire = kingdom.GetEmpire();
        FactionClassSystem.EnsureEmpireProfiles(empire, factions);

        // 开放党禁后：底部换成"组建X党"按钮(每个可用理念一个，两个一行)
        bool partyMode = empire != null && PartySystem.IsActive(empire);
        Dictionary<PartyIdeology, int> ideologyCounts = partyMode
            ? IdeologyPopulationSystem.GetEmpireCounts(empire) : null;
        int ideologyPopulation = ideologyCounts?.Values.Sum() ?? 0;
        List<PartyIdeology> foundable = partyMode
            ? Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>()
                .Where(ideology => ideologyPopulation > 0 &&
                    ideologyCounts.TryGetValue(ideology, out int supporters) &&
                    supporters >= ideologyPopulation * IdeologyPopulationSystem.PartyFoundingShare).ToList()
            : new List<PartyIdeology>();
        float bottomHeight = partyMode ? Mathf.CeilToInt(foundable.Count / 2f) * 15f + 4f
            : factions.Count < 3 ? 20f : 0f;
        float overviewWidth = layout.GetComponentInParent<EmpireCraft.Scripts.UI.Windows.EmpireWindow>() != null
            ? WidePanelWidth : 196f;
        float rowWidth = overviewWidth - 8f;
        float panelHeight = 19f + factions.Count * (FactionCardHeight + 2f) + bottomHeight;
        RectTransform overviewRect = layout.GetComponent<RectTransform>();
        overviewRect.sizeDelta = new Vector2(overviewWidth, panelHeight);
        LayoutElement overviewElement = layout.GetComponent<LayoutElement>() ?? layout.gameObject.AddComponent<LayoutElement>();
        overviewElement.minWidth = overviewWidth;
        overviewElement.preferredWidth = overviewWidth;
        overviewElement.minHeight = panelHeight;
        overviewElement.preferredHeight = panelHeight;
        var panel = layout.BeginVertGroup(new Vector2(overviewWidth - 2f, panelHeight), pSpacing: 2,
            pAlignment: TextAnchor.UpperCenter, pPadding: new RectOffset(3, 3, 2, 2));
        var header = panel.BeginHoriGroup(new Vector2(rowWidth, 13), TextAnchor.MiddleCenter, 2);
        // 开放党禁后派系已改组为政党
        string landscapeKey = factions.Any(faction => faction.IsParty) ? "empire_party_landscape" : "empire_faction_landscape";
        var title = header.AddTextIntoHoriLayout(LM.Get(landscapeKey).ColorString("#7FD8EA"),
            true, TextAnchor.MiddleLeft, new Vector2(rowWidth - 30f, 12));
        title.UseFixedFontSize(8, HorizontalWrapMode.Overflow);
        header.AddButtonIntoHoriLayout("recover_faction", "", () =>
        {
            regime.RecoverFactions();
            RefreshEmpireFactionSpace(layout, kingdom);
            bool saved = FactionManager.Save();
            ActionLibrary.showWhisperTip(saved ? "save_success" : "save_failed");
        }, SpriteTextureLoader.getSprite("ui/changeOfficer"), size: new Vector2(11, 11), showTip: true);
        header.AddButtonIntoHoriLayout("save_faction", "", () =>
        {
            FactionManager.Config.PlayerRegimeFactions[regime.type] = regime.GetPlayerFactions()
                .Select(faction => faction.DeepClone()).ToList();
            bool saved = FactionManager.Save();
            ActionLibrary.showWhisperTip(saved ? "save_success" : "save_failed");
        }, SpriteTextureLoader.getSprite("ui/icons/iconSaveLocal"), size: new Vector2(11, 11), showTip: true);

        foreach (FixedFaction faction in factions)
        {
            try
            {
                faction.FixMissedTemporaryFactions();
                AddEmpireFactionRow(panel, faction, kingdom, layout, width: rowWidth);
            }
            catch (Exception exception)
            {
                LogService.LogError($"帝国派系摘要绘制失败 ({faction.Name ?? faction.Type.ToString()}): {exception}");
            }
        }

        if (partyMode)
        {
            for (int start = 0; start < foundable.Count; start += 2)
            {
                var foundRow = panel.BeginHoriGroup(new Vector2(rowWidth, 14), TextAnchor.MiddleCenter, 2);
                foreach (PartyIdeology ideology in foundable.Skip(start).Take(2))
                {
                    PartyIdeology target = ideology;
                    bool can = PartySystem.CanPlayerFound(empire, target, out string reason);
                    var button = foundRow.AddButtonIntoHoriLayout($"party_found_{target}",
                        string.Format(LM.Get("party_found_button"), PartySystem.GetIdeologyName(target))
                            .ColorString(can ? "#FFFFFF" : "#8FA0A8"),
                        () =>
                        {
                            if (PartySystem.PlayerFoundParty(empire, target) != null)
                                RefreshEmpireFactionSpace(layout, kingdom);
                            else ActionLibrary.showWhisperTip(reason);
                        }, SpriteTextureLoader.getSprite("ui/setOfficer"), size: new Vector2((rowWidth - 6f) / 2f, 13));
                    AttachTextTooltip(button.gameObject, $"party_found_{target}",
                        string.Format(LM.Get("party_found_button"), PartySystem.GetIdeologyName(target)),
                        can ? LM.Get("party_found_tip") : LM.Get(reason));
                }
            }
        }
        else if (FactionEditor.HasRoom(kingdom))
        {
            var addRow = panel.BeginHoriGroup(new Vector2(rowWidth, 16), TextAnchor.MiddleCenter, 2);
            AddFactionSlot(addRow, kingdom, new Vector2(rowWidth - 4f, 14f));
        }

        panel.transform.AddStretchBackground("regimeFrame", new Vector2(overviewWidth - 2f, panelHeight));
        regime.FactionSpace = layout;
    }

    // ═══ 帝国主页：政党/派系格局 = 左侧占比扇形图(扇区摆理念徽章、悬停出详情) + 右侧 2×n 派系卡 ═══
    // 宿主是一个横排组：派系变动后 RefreshEmpireFactionSpace 认出这个标记，按原宽度整块重建
    public sealed class FactionOverviewHost : MonoBehaviour
    {
        public Kingdom Kingdom;
        public float Width;
    }

    private const float FactionTileHeight = 36f;
    private const float FactionPieSize = 104f;

    public static void InitialEmpireFactionOverview(AutoHoriLayoutGroup host, Kingdom kingdom, float width)
    {
        if (host == null || kingdom == null || kingdom.isRekt()) return;
        host.gameObject.name = "EmpireFactionOverview";
        FactionOverviewHost marker = host.GetComponent<FactionOverviewHost>() ?? host.gameObject.AddComponent<FactionOverviewHost>();
        marker.Kingdom = kingdom;
        marker.Width = width;
        FixPanelWidth(host.transform, width);
        Regime regime = kingdom.GetRegime();
        if (regime == null)
        {
            kingdom.LoadRegime();
            regime = kingdom.GetRegime();
        }
        if (regime == null) return;
        regime.FactionSpace = host;

        List<FixedFaction> factions = regime.GetPlayerFactions()?.Where(faction => faction != null).ToList()
                                      ?? new List<FixedFaction>();
        Empire empire = kingdom.GetEmpire();
        FactionClassSystem.EnsureEmpireProfiles(empire, factions);
        foreach (FixedFaction faction in factions) faction.Update();
        void Refresh() => RefreshEmpireFactionSpace(host, kingdom);

        // 开放党禁后：可组建的理念各占一格"组建X党"
        bool partyMode = empire != null && PartySystem.IsActive(empire);
        Dictionary<PartyIdeology, int> ideologyCounts = partyMode ? IdeologyPopulationSystem.GetEmpireCounts(empire) : null;
        int ideologyPopulation = ideologyCounts?.Values.Sum() ?? 0;
        List<PartyIdeology> foundable = partyMode
            ? Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>()
                .Where(ideology => ideologyPopulation > 0 &&
                    ideologyCounts.TryGetValue(ideology, out int supporters) &&
                    supporters >= ideologyPopulation * IdeologyPopulationSystem.PartyFoundingShare).ToList()
            : new List<PartyIdeology>();

        FixedFaction dominant = regime.GetDominateFaction();
        string landscapeKey = factions.Any(faction => faction.IsParty) ? "empire_party_landscape" : "empire_faction_landscape";
        string headerValue = dominant != null ? string.Format(LM.Get("faction_overview_dominant"), dominant.Name) : null;
        var card = host.BeginColumnCard(width);
        var titleBar = AddCardTitle(card, width, LM.Get(landscapeKey), "#7FD8EA", headerValue, 26f, "ui/icons/iconPopulation20");
        titleBar.AddButtonIntoHoriLayout("recover_faction", "", () =>
        {
            regime.RecoverFactions();
            Refresh();
            bool saved = FactionManager.Save();
            ActionLibrary.showWhisperTip(saved ? "save_success" : "save_failed");
        }, SpriteTextureLoader.getSprite("ui/changeOfficer"), size: new Vector2(11, 11), showTip: true);
        titleBar.AddButtonIntoHoriLayout("save_faction", "", () =>
        {
            FactionManager.Config.PlayerRegimeFactions[regime.type] = regime.GetPlayerFactions()
                .Select(faction => faction.DeepClone()).ToList();
            bool saved = FactionManager.Save();
            ActionLibrary.showWhisperTip(saved ? "save_success" : "save_failed");
        }, SpriteTextureLoader.getSprite("ui/icons/iconSaveLocal"), size: new Vector2(11, 11), showTip: true);

        float inner = width - 12f;
        var body = card.BeginHoriGroup(pSpacing: CardGap, pAlignment: TextAnchor.UpperLeft, pPadding: new RectOffset(0, 0, 0, 0));
        FixPanelWidth(body.transform, inner);

        // 左：占比扇形图
        string culture = CultureService.GetRealmCulture(kingdom);
        InstitutionReformState activeReform = empire?.data.institution_state?.active_reform;
        // 朋党：按权画——阶级派系一块(自己 + 投靠它的学说朋党)，投靠了的学说朋党并进去不单独占块，
        // 不投靠任何一方的学说朋党按影响单独一块(见 CliqueSystem.Power)
        bool cliquePie = factions.Any(faction => faction.IsClique && CliqueSystem.IsClassClique(faction));
        int PieShare(FixedFaction faction) => !cliquePie || !faction.IsClique ? Mathf.Max(0, faction.CentralRatio)
            : CliqueSystem.IsClassClique(faction) ? CliqueSystem.Power(faction)
            : CliqueSystem.Patron(empire, faction) == null ? Mathf.Max(0, faction.CentralRatio) : 0;
        List<FixedFaction> pieFactions = factions.Where(faction => PieShare(faction) > 0 || !cliquePie).ToList();
        float total = pieFactions.Sum(faction => (float)PieShare(faction));
        var slices = new List<FactionPieChart.Slice>();
        // 古代学说的徽章按本朝堂的文化线取(见 IdeologyTraitIcons.Path)
        string doctrineCulture = FactionEditor.CultureOf(kingdom);
        foreach (FixedFaction faction in pieFactions)
        {
            (List<InstitutionNodeConfig> supports, List<InstitutionNodeConfig> opposes) =
                InstitutionSystem.GetFactionInstitutionStance(culture, faction.Type);
            (string titleKey, string bodyKey) = BuildFactionTooltip(faction, supports, opposes, empire, activeReform, true);
            PartyIdeology ideology = PartySystem.LeaningOf(faction);
            FixedFaction target = faction;
            slices.Add(new FactionPieChart.Slice
            {
                Share = total > 0f ? PieShare(faction) / total : 0f,
                Color = IdeologyColor(ideology),
                Emblem = SpriteTextureLoader.getSprite(EmpireCraft.Scripts.GameLibrary.IdeologyTraitIcons.Path(ideology, doctrineCulture)),
                TipTitleKey = titleKey,
                TipBodyKey = bodyKey,
                OnClick = () => OpenFactionDetail(target, kingdom)
            });
        }
        var pieColumn = body.BeginVertGroup(new Vector2(FactionPieSize, FactionPieSize), pSpacing: 0,
            pAlignment: TextAnchor.MiddleCenter, pPadding: new RectOffset(0, 0, 0, 0));
        FactionPieChart.Create(pieColumn.transform, FactionPieSize, 36f, slices);

        // 右：2×n 派系卡，最后几格是"组建X党"/"添加派系"
        float gridWidth = inner - FactionPieSize - CardGap;
        float tileWidth = (gridWidth - CardGap) / 2f;
        var grid = body.BeginVertGroup(pSpacing: CardGap, pAlignment: TextAnchor.UpperLeft, pPadding: new RectOffset(0, 0, 0, 0));
        FixPanelWidth(grid.transform, gridWidth);
        // 华夏朋党：阶级派系(帝国的骨架)与学说朋党分两组，各带小标题
        bool cliqueMode = factions.Any(faction => faction.IsClique);
        var groups = cliqueMode
            ? new List<(string header, List<FixedFaction> members)>
            {
                (LM.Get("faction_group_class"), factions.Where(CliqueSystem.IsClassClique).ToList()),
                (LM.Get("faction_group_school"), factions.Where(faction => !CliqueSystem.IsClassClique(faction)).ToList())
            }
            : new List<(string header, List<FixedFaction> members)> { (null, factions) };
        foreach ((string header, List<FixedFaction> members) in groups)
        {
            if (header != null)
                grid.AddTextIntoVertLayout(header.ColorString("#C9B57A"), true, TextAnchor.MiddleLeft, new Vector2(gridWidth, 9f))
                    .UseFixedFontSize(6, HorizontalWrapMode.Overflow);
            var cells = new List<Action<AutoHoriLayoutGroup>>();
            foreach (FixedFaction faction in members)
            {
                FixedFaction tileFaction = faction;
                cells.Add(row => AddFactionTile(row, tileFaction, kingdom, tileWidth, Refresh));
            }
            // 空席(添加派系)：固定派系三席、朋党八席(见 FactionEditor)；政党另有组党条，朋党的空席只放在学说一组后面
            if (!partyMode && FactionEditor.HasRoom(kingdom) && (!cliqueMode || header == LM.Get("faction_group_school")))
                cells.Add(row => AddFactionSlot(row, kingdom, new Vector2(tileWidth, FactionTileHeight)));
            if (header != null && cells.Count == 0)
                grid.AddTextIntoVertLayout(LM.Get("faction_group_empty").ColorString("#8FA0A8"), true, TextAnchor.MiddleLeft,
                    new Vector2(gridWidth, 9f)).UseFixedFontSize(5, HorizontalWrapMode.Overflow);
            for (int index = 0; index < cells.Count; index += 2)
            {
                var row = grid.BeginHoriGroup(new Vector2(gridWidth, FactionTileHeight), TextAnchor.UpperLeft, CardGap,
                    new RectOffset(0, 0, 0, 0));
                cells[index](row);
                if (index + 1 < cells.Count) cells[index + 1](row);
            }
        }
        if (foundable.Count > 0) AddFoundPartyStrip(card, inner, empire, foundable, Refresh);
    }

    // 空席：派系不满三个时，空出的那一格画成深色内嵌格，中间一枚小加号和"增设派系"小字，整格可点
    private static void AddFactionSlot(AutoHoriLayoutGroup row, Kingdom kingdom, Vector2 size)
    {
        string label = LM.Get("empire_add_faction_slot");
        var slot = row.BeginHoriGroup(size, TextAnchor.MiddleCenter, 3, new RectOffset(0, 0, 0, 0));
        AddInsetBackground(slot, size);
        AddLayoutIcon(slot.transform, SpriteTextureLoader.getSprite("ui/setOfficer"), 9f);
        slot.AddTextIntoHoriLayout(label.ColorString("#A8B8BE"), true, TextAnchor.MiddleLeft,
            new Vector2(EstimateTextWidth(label, 6) + 4f, 10f)).UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        MakeClickable(slot.gameObject, () => OpenSelectionWindow(kingdom));
        AttachTextTooltip(slot.gameObject, "add_faction_slot", LM.Get("add_faction"), LM.Get("add_faction_description"));
    }

    private static void OpenFactionDetail(FixedFaction faction, Kingdom kingdom)
    {
        if (faction == null || kingdom == null || kingdom.isRekt()) return;
        ConfigData.CURRENT_SELECTED_FACTION = faction;
        SelectedMetas.selected_kingdom = kingdom;
        ScrollWindow.showWindow(nameof(FactionDetailWindow));
    }

    // 派系卡(2×n 网格的一格)：理念色条 | 徽章·名称·占比 / 地位·理念 / 支持反对·操作按钮。
    // 整张卡可点打开派系详情，悬停显示与扇形图相同的派系详情提示
    private static void AddFactionTile(AutoHoriLayoutGroup row, FixedFaction faction, Kingdom kingdom, float width,
        Action refresh)
    {
        Regime regime = kingdom.GetRegime();
        Empire empire = kingdom.GetEmpire();
        bool isDominate = regime.GetDominateFaction() == faction;
        string culture = CultureService.GetRealmCulture(kingdom);
        (List<InstitutionNodeConfig> supports, List<InstitutionNodeConfig> opposes) =
            InstitutionSystem.GetFactionInstitutionStance(culture, faction.Type);
        InstitutionReformState activeReform = empire?.data.institution_state?.active_reform;
        PartyIdeology ideology = PartySystem.LeaningOf(faction);
        Color ideologyColor = IdeologyColor(ideology);

        // 右边多留几像素：卡框的金角压在右上、右下，占比数字贴着右缘会压到角上(用户 2026-11-28 截图"这个界面超了")
        var tile = row.BeginHoriGroup(new Vector2(width, FactionTileHeight), TextAnchor.MiddleLeft, 2, new RectOffset(3, 8, 2, 2));
        AddColorBlock(tile.transform, new Vector2(2, FactionTileHeight - 8f), ideologyColor);
        float inner = width - 15f;
        var info = tile.BeginVertGroup(new Vector2(inner, FactionTileHeight - 4f), pSpacing: 0, pAlignment: TextAnchor.MiddleLeft,
            pPadding: new RectOffset(0, 0, 0, 0));
        // 第一行：理念徽章 + 名称 + 中央占比
        var top = info.BeginHoriGroup(new Vector2(inner, 11f), TextAnchor.MiddleLeft, 2, new RectOffset(0, 0, 0, 0));
        AddLayoutIcon(top.transform, SpriteTextureLoader.getSprite(
            EmpireCraft.Scripts.GameLibrary.IdeologyTraitIcons.Path(ideology, FactionEditor.CultureOf(kingdom))), 10f);
        // 朋党：阶级派系写权(并入投靠它的学说朋党)，学说朋党写影响(见 CliqueSystem.Power)
        bool school = faction.IsClique && !CliqueSystem.IsClassClique(faction);
        float shareWidth = school ? 38f : 24f;
        var name = top.AddTextIntoHoriLayout(CliqueTitle(faction).ColorString(isDominate ? "#FFE9A8" : "#F2EEE2"), true,
            TextAnchor.MiddleLeft, new Vector2(inner - 14f - shareWidth, 10f));
        name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        string share = school ? string.Format(LM.Get("faction_influence_share"), faction.CentralRatio).ColorString("#A8B8BE")
            : $"{CliqueSystem.Power(faction)}%".ColorString(isDominate ? "#F3C34A" : "#E6E0CF");
        top.AddTextIntoHoriLayout(share, true, TextAnchor.MiddleRight, new Vector2(shareWidth, 10f))
            .UseFixedFontSize(school ? 6 : 7, HorizontalWrapMode.Overflow);
        // 第二行：地位 · 理念
        string state = isDominate ? LM.Get("empire_faction_dominant_short").ColorString("#F3C34A")
            : !kingdom.IsEmpire() ? LM.Get("empire_faction_inactive_short").ColorString("#D98C8C") : "";
        if (faction.IsParty && empire != null && PartyBanSystem.IsConsultative(empire, faction))
            state = (string.IsNullOrEmpty(state) ? "" : state + " ") + LM.Get("party_consultative_short").ColorString("#7FD8EA");
        // 古代学说按本朝堂的文化线叫(西方写"属经院正统"，见 CultureDoctrines)
        string ideologyLabel = IdeologyFamilies.FactionLeaning(faction, FactionEditor.CultureOf(kingdom))
            .ColorString(pColor: Color.Lerp(ideologyColor, Color.white, 0.35f));
        // 朋党：阶级派系没人领头时"蛰伏"；学说朋党标出投靠哪个阶级派系
        if (faction.IsClique && empire != null)
        {
            if (CliqueSystem.IsClassClique(faction) && !faction.HasLeader)
                ideologyLabel += " · " + LM.Get("faction_dormant").ColorString("#8FA0A8");
            else if (!CliqueSystem.IsClassClique(faction))
            {
                if (CliqueSystem.OfficialSchool(empire) == faction.Ideology)
                    ideologyLabel += " · " + LM.Get("faction_official_school").ColorString("#F3C34A");
                FixedFaction patron = CliqueSystem.Patron(empire, faction);
                string patronText = patron == null ? LM.Get("faction_patron_none")
                    : string.Format(LM.Get("faction_patron"), patron.Name);
                ideologyLabel += " · " + patronText.ColorString(patron == null ? "#8FA0A8" : "#F2C66D");
            }
        }
        var stateLine = info.AddTextIntoVertLayout(string.IsNullOrEmpty(state) ? ideologyLabel : $"{state} · {ideologyLabel}",
            true, TextAnchor.MiddleLeft, new Vector2(inner, 9f));
        stateLine.UseFixedFontSize(5, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(stateLine);
        // 第三行：制度立场 + 锁定 / 提升占比 / 合并 / 移除
        var bottom = info.BeginHoriGroup(new Vector2(inner, 10f), TextAnchor.MiddleLeft, 1, new RectOffset(0, 0, 0, 0));
        FixedFaction mergePartner = faction.IsParty ? PartySystem.FindMergePartner(empire, faction) : null;
        bool canRealign = faction.IsClique && empire != null && !CliqueSystem.IsClassClique(faction);
        float buttonsWidth = (mergePartner != null || canRealign ? 4 : 3) * 10f;
        bottom.AddTextIntoHoriLayout(string.Format(LM.Get("faction_tile_stance"), supports.Count, opposes.Count)
                .ColorString("#A8B8BE"), true, TextAnchor.MiddleLeft, new Vector2(inner - buttonsWidth - 2f, 9f))
            .UseFixedFontSize(5, HorizontalWrapMode.Overflow);
        var lockButton = bottom.transform.AddNormalOptionIntoHori(bottom, "LockFaction", () =>
        {
            faction.Force = !faction.Force;
            if (faction.Force)
            {
                foreach (FixedFaction other in regime.GetPlayerFactions().Where(other => other != faction))
                {
                    other.Force = false;
                    other.LockButton?.SetStatus(false);
                }
            }
            faction.LockButton?.SetStatus(faction.Force);
        }, faction.Force, isOption: true, size: new Vector2(9, 9));
        faction.LockButton = lockButton;
        AddFactionRatioUpButton(bottom, faction, kingdom, refresh);
        // 学说朋党改投：自动 → 各阶级派系 → 不投靠 → 自动
        if (canRealign)
        {
            var realign = bottom.AddButtonIntoHoriLayout("faction_realign", "", () =>
            {
                CliqueSystem.CyclePatron(empire, faction);
                refresh?.Invoke();
            }, SpriteTextureLoader.getSprite("ui/changeOfficer"), size: new Vector2(9, 9));
            AttachTextTooltip(realign.gameObject, $"faction_realign_{faction.GetID()}", LM.Get("faction_realign"),
                CliqueSystem.PatronLocked(empire, faction) ? LM.Get("faction_realign_locked") : LM.Get("faction_realign_auto"));
        }
        if (mergePartner != null)
        {
            var mergeButton = bottom.AddButtonIntoHoriLayout("merge_party", "", () =>
            {
                if (PartySystem.MergeParties(empire, faction)) refresh?.Invoke();
            }, SpriteTextureLoader.getSprite("ui/changeOfficer"), size: new Vector2(9, 9));
            AttachTextTooltip(mergeButton.gameObject, $"merge_party_{faction.GetID()}", LM.Get("merge_party"),
                string.Format(LM.Get("merge_party_tip"), faction.Name, mergePartner.Name));
        }
        // 政党：× 是"解散政党"(党员各投立场最近的党)；派系：× 是从格局里移除
        bottom.AddButtonIntoHoriLayout(faction.IsParty ? "dissolve_party" : "remove_faction", "", () =>
        {
            if (faction.IsParty)
            {
                if (!PartySystem.DissolveParty(empire, faction))
                    ActionLibrary.showWhisperTip("party_dissolve_last");
            }
            else regime.GetPlayerFactions().Remove(faction);
            refresh?.Invoke();
        }, SpriteTextureLoader.getSprite("ui/iconDeleteFaction"), size: new Vector2(9, 9), showTip: true);

        tile.transform.AddStretchBackground(isDominate ? "FactionFrame_dominate" : "FactionFrame",
            new Vector2(width, FactionTileHeight));
        MakeClickable(tile.gameObject, () => OpenFactionDetail(faction, kingdom));
        AttachFactionTooltip(tile.gameObject, faction, supports, opposes, empire, activeReform, includeBasicInfo: true);
        faction.CardUI = info;
    }

    // 可组建新党细栏：深色内嵌底，"可组建"小字 + 每个理念一枚现成的理念徽章与理念名；放不下自动换行。
    // 悬停说明能否组建(及原因)，点击即组建
    private static void AddFoundPartyStrip(AutoVertLayoutGroup card, float width, Empire empire,
        List<PartyIdeology> ideologies, Action refresh)
    {
        const float rowHeight = 15f, leadWidth = 44f, chipGap = 6f;
        AutoHoriLayoutGroup row = null;
        float used = 0f;
        bool leadAdded = false;
        foreach (PartyIdeology ideology in ideologies)
        {
            string name = PartySystem.GetIdeologyName(ideology);
            float chipWidth = 14f + EstimateTextWidth(name, 6) + 4f;
            if (row == null || used + chipWidth > width - 8f)
            {
                row = card.BeginHoriGroup(new Vector2(width, rowHeight), TextAnchor.MiddleLeft, chipGap, new RectOffset(4, 4, 0, 0));
                AddInsetBackground(row, new Vector2(width, rowHeight));
                used = 8f;
                if (!leadAdded)
                {
                    leadAdded = true;
                    var lead = row.AddTextIntoHoriLayout(LM.Get("party_found_strip").ColorString("#8FA0A8"), true,
                        TextAnchor.MiddleLeft, new Vector2(leadWidth, 13f));
                    lead.UseFixedFontSize(6, HorizontalWrapMode.Overflow);
                    used += leadWidth + chipGap;
                }
            }
            AddFoundPartyChip(row, empire, ideology, name, chipWidth, refresh);
            used += chipWidth + chipGap;
        }
    }

    private static void AddFoundPartyChip(AutoHoriLayoutGroup row, Empire empire, PartyIdeology ideology, string name,
        float width, Action refresh)
    {
        bool can = PartySystem.CanPlayerFound(empire, ideology, out string reason);
        var chip = row.BeginHoriGroup(new Vector2(width, 13f), TextAnchor.MiddleLeft, 2, new RectOffset(0, 0, 0, 0));
        AddLayoutIcon(chip.transform, SpriteTextureLoader.getSprite(EmpireCraft.Scripts.GameLibrary.IdeologyTraitIcons.Path(ideology)), 12f);
        chip.AddTextIntoHoriLayout(name.ColorString(can ? "#F3C34A" : "#8FA0A8"), true, TextAnchor.MiddleLeft,
            new Vector2(width - 14f, 12f)).UseFixedFontSize(6, HorizontalWrapMode.Overflow);
        if (!can)
            foreach (Image icon in chip.GetComponentsInChildren<Image>(true)) icon.color = new Color(1f, 1f, 1f, 0.45f);
        MakeClickable(chip.gameObject, () =>
        {
            if (PartySystem.PlayerFoundParty(empire, ideology) != null) refresh?.Invoke();
            else ActionLibrary.showWhisperTip(reason);
        });
        string label = string.Format(LM.Get("party_found_button"), name);
        AttachTextTooltip(chip.gameObject, $"party_found_{ideology}", label,
            can ? LM.Get("party_found_tip") : LM.Get(reason));
    }

    // 三种用法共用这一张横式卡片：
    //   普通(派系格局面板) —— 详情 + 锁定 / 提升占比 / 移除；
    //   readOnly(官署窗口顶部只展示主导派系) —— 只留详情；
    //   addMode(添加派系窗口里的派系库) —— 详情 + 加入本国 / 从派系库删除。
    // 派系卡片高度：名称、理念、占比条、阶层与立场四行
    private const float FactionCardHeight = 40f;

    private static void AddEmpireFactionRow(AutoVertLayoutGroup panel, FixedFaction faction, Kingdom kingdom,
        AutoHoriLayoutGroup overview, bool readOnly = false, bool addMode = false, UnityAction onLibraryChanged = null, float width = 188f)
    {
        faction.Update();
        Regime regime = kingdom.GetRegime();
        Empire empire = kingdom.GetEmpire();
        bool isDominate = regime.GetDominateFaction() == faction;
        string culture = CultureService.GetRealmCulture(kingdom);
        (List<InstitutionNodeConfig> supports, List<InstitutionNodeConfig> opposes) =
            InstitutionSystem.GetFactionInstitutionStance(culture, faction.Type);
        InstitutionReformState activeReform = empire?.data.institution_state?.active_reform;

        // 卡片：理念色条 | 理念徽章 | 领袖头像 | 名称·理念·中央占比条·阶层与立场 | 按钮
        PartyIdeology ideology = PartySystem.LeaningOf(faction);
        Color ideologyColor = IdeologyColor(ideology);
        var row = panel.BeginHoriGroup(new Vector2(width, FactionCardHeight), TextAnchor.MiddleLeft, 2,
            new RectOffset(2, 2, 1, 1));
        AddColorBlock(row.transform, new Vector2(3, FactionCardHeight - 4f), ideologyColor);
        var badge = row.BeginVertGroup(new Vector2(15, FactionCardHeight - 4f), pSpacing: 0, pAlignment: TextAnchor.MiddleCenter);
        AddLayoutIcon(badge.transform,
            SpriteTextureLoader.getSprite(EmpireCraft.Scripts.GameLibrary.IdeologyTraitIcons.Path(ideology, FactionEditor.CultureOf(kingdom))), 15f);
        row.AddPersonViewIntoHoriLayout(faction.GetLeaderPerson());

        // 政党行多一个"合并"按钮，按钮栏加宽一格、信息栏让出来
        bool partyRow = faction.IsParty && !readOnly && !addMode;
        float infoWidth = width - (partyRow ? 104f : 94f);
        var details = row.BeginVertGroup(new Vector2(infoWidth, FactionCardHeight - 2f), pSpacing: 1,
            pAlignment: TextAnchor.MiddleLeft);
        string state = addMode ? "" : kingdom.IsEmpire()
            ? isDominate ? LM.Get("empire_faction_dominant_short").ColorString("#F3C34A") : ""
            : LM.Get("empire_faction_inactive_short").ColorString("#D98C8C");
        if (!addMode && faction.IsParty && empire != null && PartyBanSystem.IsConsultative(empire, faction))
            state = (string.IsNullOrEmpty(state) ? "" : state + " ") +
                    LM.Get("party_consultative_short").ColorString("#7FD8EA");
        // 第一行：名称(主导派系标金色"主导")
        string title = CliqueTitle(faction).ColorString(isDominate ? "#FFE9A8" : "#F2EEE2");
        var name = details.AddTextIntoVertLayout(string.IsNullOrEmpty(state) ? title : $"{title} {state}", true,
            TextAnchor.MiddleLeft, new Vector2(infoWidth, 8.5f));
        name.UseFixedFontSize(7, HorizontalWrapMode.Overflow);
        HoverMarqueeText.Attach(name);
        // 第二行：理念(党禁前的派系标"倾向")，政党再标民族色彩
        string ideologyLabel = IdeologyFamilies.FactionLeaning(faction, FactionEditor.CultureOf(kingdom));
        string ideologyLine = ideologyLabel.ColorString(pColor: Color.Lerp(ideologyColor, Color.white, 0.35f));
        if (faction.IsParty && faction.Empire != null)
            ideologyLine += (" · " + LM.Get(EmpireCraft.Scripts.GeneralSystems.NationalSentimentSystem.ColorKey(
                EmpireCraft.Scripts.GeneralSystems.NationalSentimentSystem.PartyColor(faction.Empire, faction.Ideology))))
                .ColorString("#A8B8BE");
        details.AddTextIntoVertLayout(ideologyLine, true, TextAnchor.MiddleLeft, new Vector2(infoWidth, 7.5f))
            .UseFixedFontSize(5, HorizontalWrapMode.Overflow);
        // 第三行：中央占比条
        var shareRow = details.BeginHoriGroup(new Vector2(infoWidth, 7f), TextAnchor.MiddleLeft, 2);
        AddShareBar(shareRow.transform, new Vector2(infoWidth - 26f, 3f), faction.CentralRatio / 100f, ideologyColor);
        shareRow.AddTextIntoHoriLayout($"{faction.CentralRatio}%".ColorString("#E6E0CF"), true, TextAnchor.MiddleLeft,
            new Vector2(22f, 7f)).UseFixedFontSize(5, HorizontalWrapMode.Overflow);
        // 第四行：阶层力量与制度立场
        details.AddTextIntoVertLayout(string.Format(LM.Get("empire_faction_card_footer"),
                    faction.ClassPower.ToString("0.#"), supports.Count, opposes.Count).ColorString("#A8B8BE"), true,
                TextAnchor.MiddleLeft, new Vector2(infoWidth, 7f))
            .UseFixedFontSize(5, HorizontalWrapMode.Overflow);
        AttachFactionTooltip(details.gameObject, faction, supports, opposes, empire, activeReform,
            includeBasicInfo: true);

        var actions = row.BeginVertGroup(new Vector2(partyRow ? 42 : 32, FactionCardHeight - 4f), pSpacing: 1,
            pAlignment: TextAnchor.MiddleCenter);
        var detailButton = actions.AddButtonIntoVertLayout("EnterFactionCard", LM.Get("empire_faction_details_short"),
            () =>
            {
                ConfigData.CURRENT_SELECTED_FACTION = faction;
                SelectedMetas.selected_kingdom = kingdom;
                ScrollWindow.showWindow(nameof(FactionDetailWindow));
            }, size: new Vector2(25, 10));
        AttachFactionTooltip(detailButton.gameObject, faction, supports, opposes, empire, activeReform,
            includeBasicInfo: true);
        if (readOnly) { }
        else if (addMode)
        {
            var libraryButtons = actions.BeginHoriGroup(new Vector2(31, 10), TextAnchor.MiddleCenter, 3);
            libraryButtons.AddButtonIntoHoriLayout("add_faction", "", () =>
            {
                regime.GetPlayerFactions().Add(faction);
                AutoHoriLayoutGroup space = regime.FactionSpace;
                if (space != null) RefreshEmpireFactionSpace(space, kingdom);
                ScrollWindow.getCurrentWindow().clickBack();
            }, SpriteTextureLoader.getSprite("ui/setOfficer"), size: new Vector2(9, 9), showTip: true);
            libraryButtons.AddButtonIntoHoriLayout("delete_faction_preset", "", () =>
            {
                FactionManager.Config.PlayerFactions.Remove(faction);
                onLibraryChanged?.Invoke();
            }, SpriteTextureLoader.getSprite("ui/iconDeleteFaction"), size: new Vector2(9, 9), showTip: true);
        }
        else
        {
            var switches = actions.BeginHoriGroup(new Vector2(partyRow ? 41 : 31, 10), TextAnchor.MiddleCenter, 1);
            var lockButton = actions.transform.AddNormalOptionIntoHori(switches, "LockFaction", () =>
            {
                faction.Force = !faction.Force;
                if (faction.Force)
                {
                    foreach (FixedFaction other in regime.GetPlayerFactions().Where(other => other != faction))
                    {
                        other.Force = false;
                        other.LockButton?.SetStatus(false);
                    }
                }
                faction.LockButton?.SetStatus(faction.Force);
            }, faction.Force, isOption: true, size: new Vector2(9, 9));
            faction.LockButton = lockButton;
            AddFactionRatioUpButton(switches, faction, kingdom, () => RefreshEmpireFactionSpace(overview, kingdom));
            // 政党：理念相近的小党可以合并(有可合并对象时才出现)
            FixedFaction mergePartner = faction.IsParty ? PartySystem.FindMergePartner(empire, faction) : null;
            if (mergePartner != null)
            {
                var mergeButton = switches.AddButtonIntoHoriLayout("merge_party", "", () =>
                {
                    if (PartySystem.MergeParties(empire, faction)) RefreshEmpireFactionSpace(overview, kingdom);
                }, SpriteTextureLoader.getSprite("ui/changeOfficer"), size: new Vector2(9, 9));
                AttachTextTooltip(mergeButton.gameObject, $"merge_party_{faction.GetID()}", LM.Get("merge_party"),
                    string.Format(LM.Get("merge_party_tip"), faction.Name, mergePartner.Name));
            }
            // 政党：× 是"解散政党"(党员各投立场最近的党)；派系：× 是从格局里移除
            switches.AddButtonIntoHoriLayout(faction.IsParty ? "dissolve_party" : "remove_faction", "", () =>
            {
                if (faction.IsParty)
                {
                    if (!PartySystem.DissolveParty(empire, faction))
                        ActionLibrary.showWhisperTip("party_dissolve_last");
                }
                else regime.GetPlayerFactions().Remove(faction);
                RefreshEmpireFactionSpace(overview, kingdom);
            }, SpriteTextureLoader.getSprite("ui/iconDeleteFaction"), size: new Vector2(9, 9), showTip: true);
        }

        row.transform.AddStretchBackground(isDominate ? "FactionFrame_dominate" : "FactionFrame",
            new Vector2(width, FactionCardHeight));
        if (!readOnly && !addMode) faction.CardUI = details;
    }

    public static Color IdeologyColor(PartyIdeology ideology)
    {
        ColorAsset asset = EmpireCraft.Scripts.GameLibrary.EmpireCraftNamePlateLibrary.GetIdeologyColorAsset(ideology);
        Color color = asset?.getColorBanner() ?? new Color(0.5f, 0.85f, 0.92f);
        color.a = 1f;
        return color;
    }

    private static void AddColorBlock(Transform parent, Vector2 size, Color color)
    {
        var block = new GameObject("ColorBlock", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(LayoutElement));
        var rect = block.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        Image image = block.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        LayoutElement element = block.GetComponent<LayoutElement>();
        element.preferredWidth = element.minWidth = size.x;
        element.preferredHeight = element.minHeight = size.y;
    }

    // 占比条：深色底 + 按比例填充的颜色
    public static void AddShareBar(Transform parent, Vector2 size, float fill, Color color)
    {
        var track = new GameObject("ShareBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(LayoutElement));
        var trackRect = track.GetComponent<RectTransform>();
        trackRect.SetParent(parent, false);
        trackRect.sizeDelta = size;
        Image trackImage = track.GetComponent<Image>();
        trackImage.color = new Color(0f, 0f, 0f, 0.55f);
        trackImage.raycastTarget = false;
        LayoutElement element = track.GetComponent<LayoutElement>();
        element.preferredWidth = element.minWidth = size.x;
        element.preferredHeight = element.minHeight = size.y;
        var bar = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var barRect = bar.GetComponent<RectTransform>();
        barRect.SetParent(trackRect, false);
        barRect.anchorMin = Vector2.zero;
        barRect.anchorMax = new Vector2(Mathf.Clamp01(fill), 1f);
        barRect.offsetMin = Vector2.zero;
        barRect.offsetMax = Vector2.zero;
        Image barImage = bar.GetComponent<Image>();
        barImage.color = color;
        barImage.raycastTarget = false;
    }

    // 提升该派系的中央占比：调用 TryIncreaseFactionRatio，总量已满时会按比例挤压其他派系
    public const int FactionRatioStep = 5;

    private static void AddFactionRatioUpButton(AutoHoriLayoutGroup parent, FixedFaction faction, Kingdom kingdom,
        Action refresh)
    {
        // 统一战线的政协友党已到占比上限：按钮变灰不可点，悬停说明原因
        Empire empire = kingdom != null && kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        Dictionary<FixedFaction, int> ratios = kingdom?.GetOrCreate().FactionRatio;
        bool capped = empire != null && PartyBanSystem.IsConsultative(empire, faction) && ratios != null &&
                      ratios.TryGetValue(faction, out int ratio) && ratio >= PartyBanSystem.ConsultativeRatioCap;
        AdvancedButton button = parent.AddButtonIntoHoriLayout("faction_ratio_up", "", () =>
        {
            if (kingdom == null || kingdom.isRekt()) return;
            if (kingdom.TryIncreaseFactionRatio(faction, FactionRatioStep)) refresh?.Invoke();
        }, SpriteTextureLoader.getSprite("ui/setOfficer"), size: new Vector2(9, 9), showTip: !capped);
        if (!capped) return;
        button.Button.interactable = false;
        if (button.Icon != null) button.Icon.color = new Color(0.45f, 0.45f, 0.45f, 0.6f);
        if (button.Background != null) button.Background.color = new Color(0.45f, 0.45f, 0.45f, 0.6f);
        AttachTextTooltip(button.gameObject, $"consultative_ratio_capped_{faction.GetID()}",
            LM.Get("consultative_ratio_capped_title"),
            string.Format(LM.Get("consultative_ratio_capped_body"), PartyBanSystem.ConsultativeRatioCap));
    }

    private static void RefreshEmpireFactionSpace(AutoHoriLayoutGroup layout, Kingdom kingdom)
    {
        if (layout == null) return;
        layout.transform.ClearChildren();
        FactionOverviewHost overview = layout.GetComponent<FactionOverviewHost>();
        if (overview != null)
        {
            InitialEmpireFactionOverview(layout, overview.Kingdom ?? kingdom, overview.Width);
            return;
        }
        InitialEmpireFactionSpace(layout, kingdom);
    }
    /// <summary>
    /// 单个派系显示组件
    /// </summary>
    /// <param name="groups">UI区块组</param>
    /// <param name="layout">决定派系卡片的排列方式</param>
    /// <param name="kingdom">派系所属国家</param>
    public static void AddFactionCard(FixedFaction faction, Kingdom kingdom, AutoHoriLayoutGroup parentH = null, AutoVertLayoutGroup parentV = null, bool addMode = false, UnityAction action=null)
    {
        // 所有地方的派系卡片都统一成帝国界面那种横式卡片(头像 | 名称/占比/立场 | 按钮)。
        // 不在派系格局面板里的(官署窗口顶部)只展示，不给锁定/占比/移除这些会改动格局的按钮。
        if (faction == null || kingdom == null || (parentH == null && parentV == null)) return;
        if (kingdom.GetRegime() == null) kingdom.LoadRegime();
        if (kingdom.GetRegime() == null) return;
        AutoVertLayoutGroup panel = parentV ?? parentH.BeginVertGroup(pSpacing: 0,
            pAlignment: TextAnchor.MiddleCenter);
        AddEmpireFactionRow(panel, faction, kingdom, kingdom.GetRegime().FactionSpace, readOnly: !addMode,
            addMode: addMode, onLibraryChanged: action);
    }

    // 卡片上只放得下"支持几项/反对几项"的摘要，具体是哪些制度节点、节点背后是哪些阶层在
    // 撑腰、以及原来铺在卡片上的那份诉求(TemporaryFaction)列表，都挪到悬浮提示里——
    // 跟制度科技树节点的 tooltip 用的是同一套 LM.AddToCurrentLocale 注册手法。
    private static void AttachFactionTooltip(GameObject target, FixedFaction faction,
        List<InstitutionNodeConfig> supports, List<InstitutionNodeConfig> opposes,
        Empire empire, InstitutionReformState activeReform = null, bool includeBasicInfo = false)
    {
        (string titleKey, string bodyKey) = BuildFactionTooltip(faction, supports, opposes, empire, activeReform,
            includeBasicInfo);
        if (titleKey == null) return;
        TipButton tip = target.GetComponent<TipButton>() ?? target.AddComponent<TipButton>();
        tip.type = "normal";
        tip.textOnClick = titleKey;
        tip.textOnClickDescription = bodyKey;
        tip.text_description_2 = "";
        tip.hoverAction = tip.showTooltipDefault;
        tip.enabled = true;
    }

    // 组派系提示文本并注册到当前语言，返回(标题 key, 正文 key)；没有可显示的内容时返回 (null, null)
    private static (string titleKey, string bodyKey) BuildFactionTooltip(FixedFaction faction,
        List<InstitutionNodeConfig> supports, List<InstitutionNodeConfig> opposes,
        Empire empire, InstitutionReformState activeReform, bool includeBasicInfo)
    {
        // 支持/反对的节点里如果正好有一个是当前正在推进的那个改革，直接标出来进度——
        // 派系卡片跟"眼下到底在发生什么"之前完全脱节，这里把两者接上。
        string MarkIfActive(InstitutionNodeConfig node)
        {
            if (activeReform == null || activeReform.node_id != node.id) return "";
            string role = activeReform.sponsor_faction_id == faction.GetID()
                ? LM.Get("institution_faction_role_sponsor")
                : node.politics.oppose_factions.ContainsKey(faction.Type)
                    ? LM.Get("institution_faction_role_opponent")
                    : LM.Get("institution_faction_role_supporter");
            return $"({role} · {LM.Get("institution_status_reforming")} {activeReform.progress:0.0}%)"
                .ColorString("#65D6C4");
        }

        Dictionary<SocialClass, float> classShares = empire != null ? InstitutionSystem.BuildClassShares(empire) : null;

        var lines = new List<string>();
        if (includeBasicInfo)
        {
            lines.Add($"{LM.Get("label_central_ratio")}: {faction.CentralRatio}%".ColorString("#7FD8EA") +
                      "  ·  " + $"人数: {faction.Count}".ColorString("#7FD8EA"));
        }
        if (supports.Count > 0)
            lines.Add(($"{LM.Get("institution_support")}: " + string.Join("、", supports.Select(node =>
                $"{InstitutionSystem.GetNodeName(empire, node)}({FormatClassContributions(node.politics.support_classes, empire, classShares)}){MarkIfActive(node)}")))
                .ColorString("#65D66E"));
        if (opposes.Count > 0)
            lines.Add(($"{LM.Get("institution_opposition")}: " + string.Join("、", opposes.Select(node =>
                $"{InstitutionSystem.GetNodeName(empire, node)}({FormatClassContributions(node.politics.oppose_classes, empire, classShares)}){MarkIfActive(node)}")))
                .ColorString("#D98C8C"));
        if (supports.Count > 0 || opposes.Count > 0)
            lines.Add(LM.Get("institution_contribution_hint").ColorString("#8FA0A8"));

        // 诉求分三种状态显示，用颜色区分：正在推进中(青)、眼下条件已经满足、可以推进(绿)、
        // 其它(暂时不满足条件/冷却中/未激活，灰)——CheckCondition 本来就是游戏每月都会调用
        // 一次的只读检查，这里额外调用一次做展示不会有副作用。
        var claimLines = new List<string>();
        foreach (TemporaryFaction tempFac in faction.TemporaryFactions ?? new List<TemporaryFaction>())
        {
            if (tempFac == null || (tempFac.Hide && !tempFac.IsStarted())) continue;
            // 诉求名按帝国的文化线(见 CultureDoctrines)；以前直接写枚举名，英文界面也是中文
            string label = TranslateHelper.GetTemporaryFactionClaimText(tempFac.type, empire);
            if (tempFac.IsStarted())
            {
                string startContent = tempFac.ShowAsPlot
                    ? $"({LM.Get("tf_starting")})"
                    : $" {LM.Get("tf_starting")}:({(int)(tempFac.progress / tempFac.progressMax * 100.0f)}/100)";
                claimLines.Add((label + startContent).ColorString("#65D6C4"));
            }
            else if (!tempFac.Active || tempFac.CountDown > 0)
            {
                claimLines.Add((label + (!tempFac.Active ? "(未激活)" : "(冷却中)")).ColorString("#8FA0A8"));
            }
            else
            {
                bool ready;
                // 提示框只是看看：朝廷挑中还没落成的族谱人也不落成(见 ClaimTargetRules.Preview)；
                // 判完把目标还原——奏议中、还没施行的诉求，目标是递奏时定下的，不能让提示框改掉
                (long id, MetaType type) savedTarget = (tempFac.TargetID, tempFac.TargetType);
                try { ready = ClaimTargetRules.Preview(() => tempFac.CheckCondition() && tempFac.CheckTarget()); }
                catch { ready = false; }
                finally { tempFac.RestoreTarget(savedTarget); }
                claimLines.Add(ready
                    ? (label + $"({LM.Get("faction_claim_ready")})").ColorString("#65D66E")
                    : label.ColorString("#B8B8B8"));
            }
        }
        if (claimLines.Count > 0) lines.Add($"<核心诉求>\n{string.Join("\n", claimLines)}");

        if (lines.Count == 0) return (null, null);
        // faction._id 是个带连字符的 GUID——LM.Get 查不到 key 时会把连字符也当非法字符处理掉
        // (返回一个连字符换成下划线的"猜测版本")，导致这里注册的 key 和查找时用的 key 对不上，
        // tooltip 直接显示原始 key 名。这里自己先把连字符换掉，两头用同一个字符串。
        // "制度倾向"和"详情"两个按钮内容不完全一样(后者多一段基础信息)，key 也要分开，
        // 不然后注册的会把先注册的覆盖掉。
        string safeId = (faction._id ?? faction.GetHashCode().ToString()).Replace("-", "_");
        string variant = includeBasicInfo ? "full" : "stance";
        string titleKey = $"faction_tip_title_{safeId}_{variant}";
        string bodyKey = $"faction_tip_body_{safeId}_{variant}";
        LM.AddToCurrentLocale(titleKey, faction.Name);
        LM.AddToCurrentLocale(bodyKey, string.Join("\n", lines));
        return (titleKey, bodyKey);
    }

    // 按顺序试几个图标名，取第一个存在的——游戏版本之间图标偶尔改名，找不到返回 null，调用方就不画图标。
    public static Sprite FirstSprite(params string[] paths)
    {
        foreach (string path in paths)
        {
            Sprite sprite = SpriteTextureLoader.getSprite(path);
            if (sprite != null) return sprite;
        }
        return null;
    }

    // 往布局组里塞一个固定大小的小图标(不接收点击)；sprite 为空时什么都不加，不会出白块。
    public static void AddLayoutIcon(Transform parent, Sprite sprite, float size)
    {
        if (sprite == null) return;
        var iconObject = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
            typeof(LayoutElement));
        var rect = iconObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(size, size);
        Image image = iconObject.GetComponent<Image>();
        image.sprite = sprite;
        image.preserveAspect = true;
        image.raycastTarget = false;
        LayoutElement element = iconObject.GetComponent<LayoutElement>();
        element.preferredWidth = element.minWidth = size;
        element.preferredHeight = element.minHeight = size;
    }

    // 竖向布局版内嵌底(顶栏左右信息块用)，同横向版：铺满、不参与布局、不挡点击。
    public static void AddInsetBackground(AutoVertLayoutGroup group, Vector2 size)
    {
        SimpleText background = group.AddTextIntoVertLayout("", false, TextAnchor.MiddleLeft, size,
            ignorePosition: true);
        RectTransform rect = background.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        background.transform.SetAsFirstSibling();
    }

    // 给布局组垫一块铺满的深色内嵌底(SimpleText 自带的 windowInnerSliced)，不参与布局、不挡点击。
    public static void AddInsetBackground(AutoHoriLayoutGroup group, Vector2 size)
    {
        SimpleText background = group.AddTextIntoHoriLayout("", false, TextAnchor.MiddleLeft, size,
            ignorePosition: true);
        RectTransform rect = background.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        background.transform.SetAsFirstSibling();
    }

    // 给任意界面元素挂一个悬浮说明。title/body 是已经本地化好的文字，key 用来在当前语言里注册，
    // 同一个 key 重复调用会覆盖旧内容（与派系卡片 tooltip 相同的 LM.AddToCurrentLocale 手法）。
    public static void AttachTextTooltip(GameObject target, string key, string title, string body)
    {
        if (target == null || string.IsNullOrWhiteSpace(key)) return;
        // 查找时 key 会被规范化(大写/连字符等会被改写，如 ZhouFeudalism → zhou_feudalism)，
        // 注册前先统一成全小写 + 下划线，两头用同一个字符串，否则 tooltip 显示原始 key 名。
        string safeKey = new string(key.ToLowerInvariant()
            .Select(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ? c : '_').ToArray());
        string titleKey = $"empirecraft_tip_title_{safeKey}";
        string bodyKey = $"empirecraft_tip_body_{safeKey}";
        LM.AddToCurrentLocale(titleKey, title ?? "");
        LM.AddToCurrentLocale(bodyKey, body ?? "");
        // 原版 TipButton 只在同物体上有 Button 或 Slider 时才挂悬停事件(见 TipButton.Start)，
        // 纯文字没有 Button，悬停就什么都不显示：补一个不带视觉过渡的 Button，并让文字能接收指针
        if (target.GetComponent<Button>() == null && target.GetComponent<Slider>() == null)
        {
            Button button = target.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
        }
        Graphic graphic = target.GetComponent<Graphic>() ?? target.GetComponentInChildren<Graphic>(true);
        if (graphic != null) graphic.raycastTarget = true;
        TipButton tip = target.GetComponent<TipButton>() ?? target.AddComponent<TipButton>();
        tip.type = "normal";
        tip.textOnClick = titleKey;
        tip.textOnClickDescription = bodyKey;
        tip.text_description_2 = "";
        tip.hoverAction = tip.showTooltipDefault;
        tip.enabled = true;
    }

    // 朋党名后注明所主的理念(见 CliqueSystem)，如"清流(儒家)"
    // 卡片第二行已写明代表谁、宗哪一家，标题只留名字
    private static string CliqueTitle(FixedFaction faction) => faction.Name;

    private static string FormatClassContributions(Dictionary<SocialClass, float> classes, Empire empire,
        Dictionary<SocialClass, float> classShares)
    {
        if (classes == null || classes.Count == 0) return "";
        return string.Join(",", classes.Select(pair =>
            $"{LM.Get($"class_{pair.Key}")}{InstitutionWindow.FormatContribution(InstitutionSystem.GetClassContribution(empire, pair.Key, pair.Value, classShares))}"));
    }

    // 别的窗口(添加派系、派系详情)改了派系：帝国主页的派系格局跟着重画
    public static void RefreshFactionSpace(Kingdom kingdom)
    {
        AutoHoriLayoutGroup space = kingdom?.data != null && !kingdom.isRekt() ? kingdom.GetRegime()?.FactionSpace : null;
        if (space != null) RefreshEmpireFactionSpace(space, kingdom);
    }

    public static void OpenSelectionWindow(Kingdom kingdom)
    {
        SelectedMetas.selected_kingdom = kingdom;
        ScrollWindow.showWindow(nameof(AddFactionWindow));
    }
    /// <summary>
    /// 在 personalGroup 下插入一个全铺满的 Image 背景，
    /// 并保留所有其他子对象在它之上。
    /// </summary>
    /// <param name="personalGroup"></param>
    /// <param name="backAddress">背景图片地址，从“ui/”开始</param>
    /// <param name="size">背景大小</param>
    /// <param name="offset">偏移值</param>
    [Hotfixable]
    public static void AddStretchBackground(this Transform personalGroup, string backAddress, Vector2 size=default, Vector2 offset=default)
    {
        if (!CardFrames.TryGetValue(backAddress, out Sprite sliced) || sliced == null)
        {
            var bgSprite = SpriteTextureLoader.getSprite($"ui/{backAddress}");
            if (bgSprite == null) return;
            sliced = Sprite.Create(bgSprite.texture, bgSprite.rect, new Vector2(0.5f, 0.5f),
                bgSprite.pixelsPerUnit, 0, SpriteMeshType.FullRect, new Vector4(11, 11, 24, 24));
            CardFrames[backAddress] = sliced;
        }
        var back = personalGroup.transform.Find("CardBackground");
        if (back != null)
        {
            Object.Destroy(back.gameObject);
        }
        // 1. 在 personalGroup 下建一个专用子物体做背景
        var bgGO = new GameObject("CardBackground", typeof(RectTransform));
        bgGO.transform.SetParent(personalGroup, false);

        // 2. 铺满父容器
        var bgRT = bgGO.GetComponent<RectTransform>();
        bgRT.anchorMin = bgRT.anchorMax = new Vector2(0.5f, 0.5f);
        // 关闭拉伸，用 sizeDelta 定宽高
        bgRT.offsetMin = bgRT.offsetMax = Vector2.zero;
        bgRT.localScale = Vector3.one;
        bgRT.sizeDelta = size == default
            ? new Vector2(200, 60)
            : new Vector2(size.x, size.y);
        
        // 局部坐标归零（中心对中心）
        bgRT.anchoredPosition = offset == default 
            ? Vector2.zero 
            : new Vector2(offset.x, -offset.y);

        // 3. Image + 9-slice
        var img = bgGO.AddComponent<Image>();
        img.sprite = sliced;
        img.type   = Image.Type.Sliced;
        img.color  = Color.white;
        img.raycastTarget = false;

        // 3.1 忽略父布局对它的控制
        var le = bgGO.AddComponent<LayoutElement>();
        le.ignoreLayout = true;

        // 4. 保证在所有其他子物体下方
        bgGO.transform.SetAsFirstSibling();
    }
    private static readonly Dictionary<string, Sprite> CardFrames = new();
    public static SimpleButton CreateToggleButton(UnityAction action)
    {
        SimpleButton year_name_button = UnityEngine.Object.Instantiate(SimpleButton.Prefab, null);
        year_name_button.Setup(action, SpriteTextureLoader.getSprite("ui/icons/iconArrowUP"));
        year_name_button.Background.enabled = false;
        year_name_button.SetSize(new Vector2(15, 15));
        return year_name_button;
    }
    /// <summary>
    /// 能够将任何一个组件放到其父结点上并且无视其布局
    /// </summary>
    /// <param name="gObj"></param>
    /// <param name="windowRoot"></param>
    /// <param name="offset"></param>
    public static void AdjustTopPart(this GameObject gObj, Transform windowRoot, Vector2 offset = default)
    {
        var rt = gObj.GetComponent<RectTransform>();
        var parentRt = windowRoot.parent as RectTransform;

        // 1) 先忽略布局（第一次就生效）
        var le = gObj.GetComponent<LayoutElement>() ?? gObj.AddComponent<LayoutElement>();
        le.ignoreLayout = true;

        // 2) 改父节点，并立即重建一次父布局，释放驱动
        gObj.transform.SetParent(windowRoot.parent, false);
        if (parentRt != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(parentRt);

        // 3) 现在自己控制位置
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;

        rt.anchoredPosition = (offset == default) ? new Vector2(0, 10) : offset;

        gObj.transform.SetAsLastSibling(); // 你只需要调一次
    }

}
