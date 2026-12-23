using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace EmpireCraft.Scripts.UI.Components;

// 纯净地图模式的皇帝标记：原版的君主、城主头像不画了(人物到处瞬移，头像闪来闪去，见 PureMapMode)，
// 改为在皇帝所属的城(没有就都城)城心上方画一枚皇帝标记——帝国颜色的圆形印面、旧铜环、冠
// (Tools/IconForge/emperor_marker_forge.py，印面单独一层按帝国颜色染色)。不跟着实体走，所以不闪；
// 微服私访、出访、御驾亲征时标记像兵牌一样沿路走(见 EmperorTourSystem)，换了地块在一秒里匀速滑过去，暂停时不动。
// 画在地图浮层画布上(关掉「地图名称」也照画，见 MapOverlayCanvas)，按屏幕像素定大小。共和国的元首不画。
// 鼠标停在标记上：标记放大、置顶，显示皇帝的基本情况——帝国、年龄、在位几年、资质、眼下在做什么(在宫中、微服私访、
// 出访、御驾亲征、回銮途中)、储君、天命正统(兵牌悬停时让路)。这些说法按帝国文化换(CultureDoctrines.Key：文化 → 谱系 →
// _other → 原键，如西方是正统、宫廷、巡游、亲征、返驾)，没配的谱系照原键。
//   · 按文化取冠：帝国制度文化的谱系(CultureDoctrines.SetOf，与派系学说、教廷判西方同一口径)查 Crowns 表——罗马一线
//     (西方各族)画西方帝冠，没列的照旧画华夏冕；以后加汗、哈里发等，在表里加一行、在 IconForge 里画一枚冠即可；
//   · 教宗标记：西方宗教(圣地是罗马一线文化的城，或教廷所在国属罗马一线，同 PapacySystem 的年度诊断)有教宗时，
//     在圣地(教廷所在)城心上方画一枚同样印面、铜环的标记，冠换成三重冕，印面用教廷所在国的国色。教宗本人就是皇帝
//     (圣座帝国、教廷就在帝国核心国)时只画这一枚三重冕、不再画帝冠，皇帝出行时跟着行程走，否则不动。滑动、悬停放大置顶、
//     兵牌让路都与皇帝标记一样，悬停显示教宗的情况——教会、圣地与所在国(是否教宗国)、年龄与在位、资质、教权、独立还是
//     受谁挟制、近况、进行中的圣战、骑士团；兼做皇帝的再加兼帝位、储君、正统；
//   · 教宗与别的皇帝同在一城(或在屏幕上挨着)时左右错开：皇帝在左、教宗在右，挨得越近推得越开，重叠时正好并排。
//   · 现代国家(近代政体、穿越政权，见 ModernStability.IsModern；用户 2026-12-08 "现代化国家好像也没有现代的领导人图标"
//     "用国徽然后再做点处理""仅限现代")：不画冠，印面上叠本国的圆徽(KingdomFlagSystem.BadgePicture)，外面一圈旧铜环
//     (marker_modern.png，只有环)；悬停说法换现代的(元首称号、执政、接班人，见 Say)。
public static partial class EmperorMarkerRenderer
{
    private const float Size = 43f, Lift = 31f, HoverScale = 1.3f, TooltipRefresh = 1f, Gap = 2f;
    private const float CrownRefresh = 2f, SeeRefresh = 1f;
    public const string TooltipType = "empirecraft_emperor_marker";
    public const string PopeTooltipType = "empirecraft_pope_marker";

    private const string DefaultCrown = "ui/icons/emperor/marker", PopeCrown = "ui/icons/emperor/marker_pope",
        ModernRing = "ui/icons/emperor/marker_modern";
    // 国徽占印面的大小(环内径约八成)
    private const float BadgeInset = 0.13f;
    private const string RomaSet = "roma";

    // 按文化取冠：谱系(CultureDoctrines.SetOf) → 冠图；没列的用华夏冕(DefaultCrown)。
    // 游牧汗冠、阿拉伯缠头巾与新月、印度王冠、日本菊纹、阿兹特克羽冠、奥吉布瓦鹰羽(用户 2026-12-20 "用的都是华夏的")
    private static readonly Dictionary<string, string> Crowns = new(StringComparer.Ordinal)
    {
        [RomaSet] = "ui/icons/emperor/marker_roma",
        ["youmu"] = "ui/icons/emperor/marker_youmu",
        ["arabic"] = "ui/icons/emperor/marker_arabic",
        ["india"] = "ui/icons/emperor/marker_india",
        ["japan"] = "ui/icons/emperor/marker_japan",
        ["aztec"] = "ui/icons/emperor/marker_aztec",
        ["ojibwe"] = "ui/icons/emperor/marker_ojibwe"
    };

    private enum Kind { Emperor, Pope, Minister }

    private sealed class Mark
    {
        public RectTransform Root;
        // 印面、冠、反光、小尖、双剑都在 Body 里，跟着浮；影子、落尘在 Root 里不动(见 Motion)
        public RectTransform Body;
        public Image Field, Badge, Overlay;
        public Image Glint, Tip, Shadow, Swords, Dust;
        // 权臣的权威金环(用到才建，见 DrawGauge)
        public Image Gauge, GaugeFill;
    }

    // 本帧要画的一枚：皇帝、权臣标记的 Id 是帝国 id，教宗标记的是宗教 id
    private struct Entry
    {
        public Kind Kind;
        public long Id;
        public Vector2 Screen;
        public Color Color;
        public Sprite Crown;
        // 现代国家的国徽(其余为空)
        public Sprite Badge;
        // 天子挨着权臣画时小一号、往左上挪；权臣的权威几成(0 不画环)
        public float Shrink, Gauge;
        public Vector2 Offset;
        // 御驾亲征中(画交叉双剑)、正在路上走(画落尘)
        public bool Campaign, Moving;
    }

    private static RectTransform _root;
    private static readonly List<Mark> Marks = new();
    // 各帝国(教宗按宗教)的标记画在哪(世界坐标)、滑向哪、多快：目标一变就定一个速度，在一个游戏秒里匀速滑过去
    private static readonly Dictionary<long, (Vector3 at, Vector3 target, float speed)> Drawn = new();
    private static readonly Dictionary<long, (Vector3 at, Vector3 target, float speed)> DrawnPope = new();
    private static Sprite _field;
    private static readonly Dictionary<string, Sprite> Sprites = new(StringComparer.Ordinal);
    // 各帝国取哪枚冠(隔两秒重查一次：制度文化要按治下多数城市算)
    private static readonly Dictionary<long, (Sprite crown, Sprite badge, float at)> EmpireCrowns = new();
    // 有教宗的西方宗教(每秒重查一次)
    private static readonly List<Religion> Sees = new();
    // 本帧要画的教宗，及兼做皇帝的帝国(这些帝国不再另画帝冠)
    private static readonly List<(Religion religion, Kingdom papacy, City holy, Empire throne)> Popes = new();
    private static readonly HashSet<long> PopeThrones = new();
    private static float _seesAt = float.NegativeInfinity;
    private static object _seesWorld;
    private static readonly List<Entry> Entries = new();
    // 本帧画出的标记：屏幕中心、哪一种、帝国或宗教(悬停判定)
    private static readonly List<(Vector2 center, Kind kind, long id, Mark mark, float scale)> Hits = new();
    private static Kind _hoverKind;
    private static long _hover = -1L;
    private static float _tipAt = float.NegativeInfinity;
    private static readonly object TipOwner = new();
    private static PointerEventData _pointer;

    // 悬停皇帝、教宗标记时原版地图提示让路(见 CorpsPatch)
    public static bool Hovering => _hover >= 0;
    private static readonly List<RaycastResult> RaycastHits = new();

    // 画在地图浮层画布上(见 MapOverlayCanvas)：以前挂在地名画布下，原版关掉「地图名称」时跟着一起看不见
    public static void EnsureHost()
    {
        Canvas canvas = MapOverlayCanvas.Ensure();
        if (canvas == null) return;
        if (_root != null && _root.parent == canvas.transform) return;
        if (_root != null) Object.Destroy(_root.gameObject);
        Marks.Clear();
        var rootObject = new GameObject("EmpireCraftEmperors", typeof(RectTransform), typeof(Canvas), typeof(EmperorMarkerHost));
        _root = rootObject.GetComponent<RectTransform>();
        _root.SetParent(canvas.transform, false);
        _root.anchorMin = Vector2.zero;
        _root.anchorMax = Vector2.one;
        _root.offsetMin = Vector2.zero;
        _root.offsetMax = Vector2.zero;
        _root.SetAsLastSibling();
        // 国名画在地名画布上，会压住标记(用户 2026-12-18 "这个文字会挡着图标")：标记单开一层，比地名高一层、比原版界面(2)低
        var own = rootObject.GetComponent<Canvas>();
        own.overrideSorting = true;
        own.sortingOrder = canvas.sortingOrder + 1;
    }

    internal static void HostLateUpdate()
    {
        using var timing = FrameProfiler.Measure("纯净地图·皇帝标记");
        // 保持皇帝标记在最上层，画在兵牌上面
        if (_root != null && _root.parent != null && _root.GetSiblingIndex() != _root.parent.childCount - 1)
            _root.SetAsLastSibling();
        int used = 0;
        Hits.Clear();
        Entries.Clear();
        EdictArrows.Clear();
        Canvas canvas = MapOverlayCanvas.Current;
        if (PureMapMode.Enabled && !AiRealmMap.Active && World.world?.camera != null && canvas != null && ModClass.EMPIRE_MANAGER != null)
        {
            MapOverlayCanvas.Sync();
            Camera camera = World.world.camera;
            float scale = Mathf.Max(0.01f, canvas.scaleFactor);
            CollectPopes();
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            {
                // 皇帝按人认(君主改纯数据后多半没有实体，见 KingdomRulers)
                if (empire?.data == null || !empire.EmperorPerson.Alive || RepublicSystem.IsRepublic(empire)) continue;
                // 教宗本人就是皇帝：只画三重冕那一枚
                if (PopeThrones.Contains(empire.data.id)) continue;
                // 被挟制的：先画权臣，天子住在他都城里的挨着他画
                bool beside = AddMinister(camera, empire);
                // 出行途中按进度画在两块地之间，每个游戏秒往前挪一点、滑过去(见 EmperorTourSystem.DrawPosition)
                Vector3? away = EmperorTourSystem.DrawPosition(empire);
                WorldTile home = away == null ? EmperorTourSystem.Home(empire)?.getTile() : null;
                if (away == null && home == null) continue;
                Vector3 at = Glide(Drawn, empire.data.id, away ?? home.posV);
                if (!OnScreen(camera, at, out Vector2 screen)) continue;
                Color color = empire.getColor()?.getColorMain() ?? Color.white;
                Sprite crown = CrownOf(empire, out Sprite badge);
                Entries.Add(new Entry { Kind = Kind.Emperor, Id = empire.data.id, Screen = screen, Color = color, Crown = crown, Badge = badge,
                    Shrink = beside && away == null ? BesideScale : 0f, Offset = beside && away == null ? Beside : default,
                    Campaign = OnCampaign(empire), Moving = Moving(Drawn, empire.data.id) });
            }
            foreach (var (religion, papacy, holy, throne) in Popes)
            {
                // 教宗兼做皇帝时跟着皇帝的行程走，否则在圣地不动
                Vector3? away = throne != null ? EmperorTourSystem.DrawPosition(throne) : null;
                WorldTile seat = away == null ? holy.getTile() : null;
                if (away == null && seat == null) continue;
                Vector3 at = Glide(DrawnPope, religion.data.id, away ?? seat.posV);
                if (!OnScreen(camera, at, out Vector2 screen)) continue;
                Color color = papacy.getColor()?.getColorMain() ?? Color.white;
                Entries.Add(new Entry { Kind = Kind.Pope, Id = religion.data.id, Screen = screen, Color = color, Crown = Load(PopeCrown),
                    Campaign = throne != null && OnCampaign(throne), Moving = Moving(DrawnPope, religion.data.id) });
            }
            Separate();
            foreach (Entry entry in Entries)
            {
                Mark mark = Get(used++);
                mark.Root.gameObject.SetActive(true);
                Vector2 center = new Vector2(entry.Screen.x, entry.Screen.y + Lift) + entry.Offset;
                float size = entry.Shrink > 0f ? entry.Shrink : 1f;
                mark.Root.position = center;
                mark.Root.sizeDelta = new Vector2(Size, Size) / scale;
                mark.Root.localScale = Vector3.one * size;
                Hits.Add((center, entry.Kind, entry.Id, mark, size));
                DrawGauge(mark, entry.Gauge);
                Color color = entry.Color;
                color.a = 1f;
                mark.Field.color = color;
                Sprite crown = entry.Crown != null ? entry.Crown : Load(DefaultCrown);
                if (mark.Overlay.sprite != crown) mark.Overlay.sprite = crown;
                bool badged = entry.Badge != null;
                if (mark.Badge.gameObject.activeSelf != badged) mark.Badge.gameObject.SetActive(badged);
                if (badged && mark.Badge.sprite != entry.Badge) mark.Badge.sprite = entry.Badge;
                Animate(mark, entry, scale);
            }
        }
        for (int i = used; i < Marks.Count; i++)
            if (Marks[i].Root.gameObject.activeSelf) Marks[i].Root.gameObject.SetActive(false);
        EdictArrows.Flush(_root);
        UpdateHover();
    }

    private static bool OnScreen(Camera camera, Vector3 at, out Vector2 screen)
    {
        Vector3 point = camera.WorldToScreenPoint(at);
        screen = new Vector2(point.x, point.y);
        return point.z >= 0f && point.x >= -40f && point.x <= Screen.width + 40f && point.y >= -40f &&
               point.y <= Screen.height + 40f;
    }

    // 教宗与皇帝(或两位教宗)在屏幕上挨着时左右错开：皇帝先入列，所以同一横坐标时皇帝在左、教宗在右；
    // 挨得越近推得越开，正好重叠时两枚并排、中间留两像素。皇帝与皇帝之间照旧不管
    private static void Separate()
    {
        for (int i = 0; i < Entries.Count; i++)
        for (int j = i + 1; j < Entries.Count; j++)
        {
            Entry a = Entries[i], b = Entries[j];
            if (a.Kind != Kind.Pope && b.Kind != Kind.Pope) continue;
            Vector2 delta = b.Screen - a.Screen;
            float push = (Size + Gap - delta.magnitude) * 0.5f;
            if (push <= 0f) continue;
            float side = delta.x >= 0f ? 1f : -1f;
            a.Screen.x -= side * push;
            b.Screen.x += side * push;
            Entries[i] = a;
            Entries[j] = b;
        }
    }

    private const string VassalCap = "ui/icons/emperor/marker_vassal";

    // 帝国的冠：按帝国制度文化的谱系查表；现代国家只画环、印面叠国徽(没有国徽的照旧画冠)。隔两秒重查
    private static Sprite CrownOf(Empire empire, out Sprite badge)
    {
        float now = Time.unscaledTime;
        long id = empire.data.id;
        if (EmpireCrowns.TryGetValue(id, out var cached) && cached.crown != null && now - cached.at < CrownRefresh)
        {
            badge = cached.badge;
            return cached.crown;
        }
        badge = Modern(empire) ? KingdomFlagSystem.BadgePicture(empire.CoreKingdom) : null;
        Sprite crown = badge != null ? Load(ModernRing) : null;
        if (crown == null)
        {
            badge = null;
            string set = CultureDoctrines.SetOf(CultureDoctrines.CultureOf(empire));
            // 藩国的君主：铁圈官帽，不戴冕(用户 2026-12-23 "不用皇帝的图标，用官员的""单独画一个""也不要金边，用铁的"，见 VassalCourt)
            crown = VassalCourt.Shown(empire.CoreKingdom) ? Load(VassalCap) : null;
            crown ??= (Crowns.TryGetValue(set, out string path) ? Load(path) : null) ?? Load(DefaultCrown);
        }
        EmpireCrowns[id] = (crown, badge, now);
        return crown;
    }

    private static bool Modern(Empire empire) => empire?.CoreKingdom != null && ModernStability.IsModern(empire.CoreKingdom);

    // 本帧有教宗可画的西方宗教，记下兼做皇帝的帝国
    private static void CollectPopes()
    {
        Popes.Clear();
        PopeThrones.Clear();
        RefreshSees();
        foreach (Religion religion in Sees)
        {
            if (religion?.data == null || religion.isRekt()) continue;
            // 教宗按人认(没有实体的教宗也画标记，见 PapacySystem.PopePerson)
            PersonView pope = PapacySystem.PopePerson(religion);
            Kingdom papacy = PapacySystem.Papacy(religion);
            City holy = PapacySystem.SeeCity(religion);
            if (!pope.Exists || papacy == null || holy == null) continue;
            Empire throne = Throne(pope, papacy);
            if (throne != null) PopeThrones.Add(throne.data.id);
            Popes.Add((religion, papacy, holy, throne));
        }
    }

    // 有教宗的西方宗教，每秒(换了世界立即)重查一次
    private static void RefreshSees()
    {
        float now = Time.unscaledTime;
        if (ReferenceEquals(_seesWorld, World.world) && now - _seesAt < SeeRefresh) return;
        _seesAt = now;
        _seesWorld = World.world;
        Sees.Clear();
        if (World.world?.religions == null) return;
        foreach (Religion religion in World.world.religions)
        {
            if (religion?.data == null || religion.isRekt()) continue;
            Kingdom papacy = PapacySystem.Papacy(religion);
            City holy = PapacySystem.SeeCity(religion);
            if (papacy == null || holy == null || !PapacySystem.PopePerson(religion).Exists || !WesternSee(holy, papacy)) continue;
            Sees.Add(religion);
        }
    }

    // 西方的教廷(同 PapacySystem.TryYearlyDiagnose 的西方宗教)：圣地是罗马一线文化的城，或教廷所在国属罗马一线
    private static bool WesternSee(City holy, Kingdom papacy) =>
        CultureDoctrines.SetOf(CultureService.GetRealmCulture(papacy)) == RomaSet ||
        CultureDoctrines.SetOf(CultureService.GetMainCulture(holy, initialize: false)) == RomaSet;

    // 教宗兼做皇帝的帝国(圣座帝国，或教廷就在帝国核心国；共和的元首不算)
    private static Empire Throne(PersonView pope, Kingdom papacy)
    {
        Empire empire = papacy?.GetEmpire();
        return empire?.data != null && !empire.isRekt() && KingdomRulers.IsRulerOf(pope, empire.CoreKingdom) && !RepublicSystem.IsRepublic(empire)
            ? empire
            : null;
    }

    private static void UpdateHover()
    {
        int found = -1;
        if (InputHelpers.mouseSupported && !ScrollWindow.isWindowActive() && !ScrollWindow.isAnimationActive() &&
            !CorpsMapRenderer.Hovering)
        {
            Vector2 mouse = Input.mousePosition;
            // 正悬停的那枚放大了，先看它(两枚并排时不来回跳)
            for (int i = Hits.Count - 1; i >= 0 && _hover >= 0; i--)
            {
                if (Hits[i].kind != _hoverKind || Hits[i].id != _hover) continue;
                float radius = Size * 0.5f * HoverScale * Hits[i].scale;
                if ((mouse - Hits[i].center).sqrMagnitude <= radius * radius) found = i;
                break;
            }
            for (int i = Hits.Count - 1; i >= 0 && found < 0; i--)
            {
                float radius = Size * 0.5f * Hits[i].scale;
                if ((mouse - Hits[i].center).sqrMagnitude <= radius * radius) found = i;
            }
            if (found >= 0 && PointerOverPanels()) found = -1;
        }
        if (found < 0)
        {
            if (_hover < 0) return;
            _hover = -1L;
            Reorder();
            Tooltip.hideTooltip(null, true, string.Empty);
            return;
        }
        var hit = Hits[found];
        if (hit.kind != _hoverKind || hit.id != _hover)
        {
            if (_hover >= 0) Reorder();
            _hoverKind = hit.kind;
            _hover = hit.id;
            _tipAt = float.NegativeInfinity;
        }
        hit.mark.Root.localScale = Vector3.one * (HoverScale * hit.scale);
        hit.mark.Root.SetAsLastSibling();
        float now = Time.unscaledTime;
        if (now - _tipAt < TooltipRefresh) return;
        _tipAt = now;
        if (hit.kind == Kind.Pope)
        {
            Religion religion = World.world?.religions?.get(hit.id);
            Tooltip.show(TipOwner, PopeTooltipType, new TooltipData
            {
                religion = religion, kingdom = PapacySystem.Papacy(religion), tooltip_scale = 0.7f, is_sim_tooltip = true,
                sound_allowed = false
            });
            return;
        }
        Empire empire = ModClass.EMPIRE_MANAGER?.get(hit.id);
        Tooltip.show(TipOwner, hit.kind == Kind.Minister ? HegemonTooltipType : TooltipType, new TooltipData
        {
            kingdom = empire?.CoreKingdom, tooltip_scale = 0.7f, is_sim_tooltip = true, sound_allowed = false
        });
    }

    // 鼠标压在界面面板上(地名画布、地图浮层以外的 UI)时不算悬停
    internal static bool PointerOverPanels()
    {
        if (EventSystem.current == null) return false;
        _pointer ??= new PointerEventData(EventSystem.current);
        _pointer.position = Input.mousePosition;
        RaycastHits.Clear();
        EventSystem.current.RaycastAll(_pointer, RaycastHits);
        return RaycastHits.Any(hit => hit.gameObject != null && !MapOverlayCanvas.IsMap(hit.gameObject.transform));
    }

    private const string Plain = "#D8D2B8";

    // 悬停详情
    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Empire empire = data?.kingdom?.GetEmpire();
        PersonView emperor = empire == null ? default : empire.EmperorPerson;
        if (!emperor.Alive) return;
        tooltip.clear();
        string colorHex = empire.getColor()?.color_text ?? "#E8BC55";
        string culture = CultureDoctrines.CultureOf(empire);
        bool modern = Modern(empire);
        tooltip.setTitle(emperor.Name, modern ? ModernTitle(empire) : RepublicSystem.CustomHeadTitle(empire) ?? "emperor_tip_subtitle", colorHex);
        tooltip.addLineText(VassalCourt.IsCourt(empire) ? LM.Get("vassal_court_realm") : Say("emperor_tip_empire", null, modern), empire.GetEmpireFullName(), colorHex, pPercent: false, pLocalize: false);
        tooltip.addLineText(Say("emperor_tip_age", culture, modern), string.Format(T("emperor_tip_age_value", culture), emperor.Age,
            empire.GetEmperorYear()), Plain, pPercent: false, pLocalize: false);
        AddGrade(tooltip, emperor, culture);
        tooltip.addLineText(T("emperor_tip_state", culture), State(empire, culture, modern), "#9FD0E8", pPercent: false, pLocalize: false);
        // 漕运运不足时：到京几成、京仓还能撑几个月(见 GrainRoute)
        if (GrainRoute.Text(empire) is string grain)
            tooltip.addLineText(GrainRoute.Word(empire), grain, GrainRoute.Hungry(empire) ? "#E07A5F" : "#E8C170", pPercent: false, pLocalize: false);
        AddHeirAndMandate(tooltip, empire, culture, modern);
        // 底下一行君主的特质格(资质、开国雄主等，见 TraitTooltipRow)
        TraitTooltipRow.Show(tooltip, emperor.Traits());
    }

    // 现代国家的元首称号：穿越政权是执委会主席，别的按执政理念(主席、总统、执政……见 RepublicSystem.GetHeadOfStateTitle)
    private static string ModernTitle(Empire empire)
    {
        if (TransmigrantSystem.Governs(empire) || TransmigrantSystem.IsTransmigrant(empire.CoreKingdom)) return LM.Get("emperor_tip_subtitle_transmigrant");
        string title = RepublicSystem.GetHeadOfStateTitle(empire);
        return string.IsNullOrEmpty(title) ? LM.Get("head_of_state") : title;
    }

    // 现代国家先找 <键>_modern，没有照文化的说法；culture 为空时照原键
    private static string Say(string key, string culture, bool modern) =>
        modern && LM.Has(key + "_modern") ? LM.Get(key + "_modern") : culture == null ? LM.Get(key) : T(key, culture);

    // 储君、天命正统(皇帝标记，与兼做皇帝的教宗共用)
    private static void AddHeirAndMandate(Tooltip tooltip, Empire empire, string culture, bool modern = false)
    {
        Kingdom core = empire.CoreKingdom;
        // 储君按人认：没有实体的(立储不落成)照族谱的名字、岁数
        PersonView heir = core != null ? core.GetHeirPerson() : default;
        bool designated = core != null && core.HasDesignatedHeir();
        tooltip.addLineText(Say("emperor_tip_heir", culture, modern), !heir.Alive
                ? Say("emperor_tip_no_heir", culture, modern)
                : string.Format(Say(designated ? "emperor_tip_heir_designated" : "emperor_tip_heir_law", culture, modern), heir.Name, heir.Age),
            !heir.Alive ? "#E07A5F" : Plain, pPercent: false, pLocalize: false);
        tooltip.addLineText(Say("emperor_tip_mandate", culture, modern), empire.Mandate.ToString(), "#E8BC55", pPercent: false, pLocalize: false);
    }

    // 按文化取说法：文化 → 谱系 → _other → 原键(见 CultureDoctrines.Key)
    private static string T(string key, string culture) => LM.Get(CultureDoctrines.Key(key, culture));

    // 教宗标记的悬停详情
    public static void ShowPopeTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Religion religion = data?.religion;
        if (religion?.data == null || religion.isRekt()) return;
        PersonView pope = PapacySystem.PopePerson(religion);
        Kingdom papacy = PapacySystem.Papacy(religion);
        City holy = PapacySystem.SeeCity(religion);
        if (!pope.Exists || papacy == null || holy == null) return;
        tooltip.clear();
        string colorHex = papacy.getColor()?.color_text ?? "#E8BC55";
        tooltip.setTitle(pope.Name, "pope_tip_subtitle", colorHex);
        tooltip.addLineText(LM.Get("pope_tip_church"), religion.name, colorHex, pPercent: false, pLocalize: false);
        bool papalState = papacy.GetKingdomType() == KingdomType.Feudalism_papal_state;
        tooltip.addLineText(LM.Get("papacy_holy_city"), string.Format(LM.Get(papalState ? "pope_tip_see_papal" : "pope_tip_see_secular"),
            holy.GetCityName(), papacy.GetKingdomName()), Plain, pPercent: false, pLocalize: false);
        double since = papacy.data.timestamp_king_rule;
        int reign = since >= 0d ? Date.getYearsSince(since) + 1 : 1;
        string culture = CultureDoctrines.CultureOf(papacy);
        tooltip.addLineText(T("emperor_tip_age", culture), string.Format(T("emperor_tip_age_value", culture), Mathf.Max(0, pope.Age), reign),
            Plain, pPercent: false, pLocalize: false);
        AddGrade(tooltip, pope, culture);
        float authority = PapacySystem.Authority(religion);
        tooltip.addLineText(LM.Get("papacy_authority"), $"{authority:0}",
            authority >= 60f ? "#7CD27C" : authority >= 35f ? Plain : "#E07A5F", pPercent: false, pLocalize: false);
        // 教宗本人的正统(见 PopeLegitimacy)
        if (PopeLegitimacy.Applies(religion))
        {
            int legitimacy = PopeLegitimacy.Get(religion);
            tooltip.addLineText(LM.Get("religion_pope_legitimacy"), legitimacy.ToString(),
                legitimacy >= 60 ? "#7CD27C" : legitimacy >= PopeLegitimacy.AntipopeBelow ? Plain : "#E07A5F", pPercent: false,
                pLocalize: false);
        }
        bool captive = PapacySystem.IsCaptive(religion);
        tooltip.addLineText(LM.Get("papacy_state"), SeeState(religion, papacy, captive), captive ? "#E07A5F" : "#7CD27C",
            pPercent: false, pLocalize: false);
        // 兼做皇帝：帝国、储君、正统
        Empire throne = Throne(pope, papacy);
        string throneCulture = throne != null ? CultureDoctrines.CultureOf(throne) : culture;
        if (throne != null)
        {
            tooltip.addLineText(LM.Get("pope_tip_throne"), throne.GetEmpireFullName(), throne.getColor()?.color_text ?? colorHex,
                pPercent: false, pLocalize: false);
            AddHeirAndMandate(tooltip, throne, throneCulture);
        }
        tooltip.addLineText(T("emperor_tip_state", culture), throne != null
            ? State(throne, throneCulture)
            : string.Format(LM.Get("pope_tip_state_see"), holy.GetCityName()), "#9FD0E8", pPercent: false, pLocalize: false);
        War crusade = PapacySystem.ActiveCrusade(religion);
        if (crusade?.data != null)
            tooltip.addLineText(LM.Get("papacy_crusade_title"), crusade.data.name, "#E07A5F", pPercent: false, pLocalize: false);
        int orders = PapacySystem.Orders(religion).Count();
        if (orders > 0)
            tooltip.addLineText(LM.Get("papacy_orders_title"), orders.ToString(), Plain, pPercent: false, pLocalize: false);
        TraitTooltipRow.Show(tooltip, pope.Traits());
    }

    // 资质(皇帝、教宗共用)
    private static void AddGrade(Tooltip tooltip, PersonView ruler, string culture)
    {
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(ruler);
        tooltip.addLineText(T("emperor_tip_grade", culture), T(grade switch
            {
                RulerQualitySystem.Grade.Wise => "trait_" + RulerQualitySystem.Wise,
                RulerQualitySystem.Grade.Minor => "emperor_tip_grade_minor",
                RulerQualitySystem.Grade.Weak => "trait_" + RulerQualitySystem.Weak,
                RulerQualitySystem.Grade.Fatuous => "trait_" + RulerQualitySystem.Fatuous,
                RulerQualitySystem.Grade.Dissolute => "trait_" + RulerQualitySystem.Dissolute,
                RulerQualitySystem.Grade.Tyrant => "trait_" + RulerQualitySystem.Tyrant,
                _ => "emperor_tip_grade_average"
            }, culture), grade == RulerQualitySystem.Grade.Wise ? "#7CD27C" : grade is RulerQualitySystem.Grade.Average or RulerQualitySystem.Grade.Minor ? Plain : "#E07A5F",
            pPercent: false, pLocalize: false);
    }

    // 教廷独立，还是受谁挟制(教廷之囚；满二十年对立教宗并立，大分裂)
    private static string SeeState(Religion religion, Kingdom papacy, bool captive)
    {
        if (!captive) return LM.Get("papacy_state_free");
        var data = religion.GetOrCreate();
        int years = data.CaptiveSince >= 0d ? Date.getYearsSince(data.CaptiveSince) : 0;
        return string.Format(LM.Get(data.Schism ? "pope_tip_schism" : "pope_tip_captive"),
            papacy.GetEmpire()?.GetEmpireFullName() ?? papacy.GetKingdomName(), years);
    }

    // 眼下在做什么(见 EmperorTourSystem)，说法按文化
    private static string State(Empire empire, string culture, bool modern = false)
    {
        var data = empire.data;
        // 被挟往别处、还都、出奔(见 HegemonCourt.Journey)
        if (HegemonCourt.RoadText(empire) is string road) return road;
        // 寄居权臣的都城(见 HegemonCourt)
        if (string.IsNullOrEmpty(data.tour_kind) && HegemonCourt.Displaced(empire) && HegemonCourt.HolderOf(empire) is Kingdom holder)
            return string.Format(LM.Get("emperor_tip_state_held"), EmperorTourSystem.Home(empire)?.GetCityName() ?? "", holder.RulerPerson().Name);
        if (string.IsNullOrEmpty(data.tour_kind))
            return string.Format(Say("emperor_tip_state_palace", culture, modern), EmperorTourSystem.Home(empire)?.GetCityName() ?? "");
        if (data.tour_returning) return Say("emperor_tip_state_returning", culture, modern);
        if (data.tour_kind == EmperorTourSystem.Campaign)
        {
            CorpsData corps = CorpsSystem.Find(empire.CoreKingdom, data.tour_corps);
            return string.Format(Say("emperor_tip_state_campaign", culture, modern), corps == null ? "" : CorpsSystem.Name(corps));
        }
        City city = World.world.cities.get(data.tour_city);
        if (data.tour_kind == EmperorTourSystem.Forage) return string.Format(LM.Get("emperor_tip_state_forage"), city?.GetCityName() ?? "");
        string where = data.tour_kind == EmperorTourSystem.Visit ? city?.kingdom?.data?.name ?? "" : city?.GetCityName() ?? "";
        return string.Format(Say(data.tour_kind == EmperorTourSystem.Visit ? "emperor_tip_state_visit" : "emperor_tip_state_tour", culture, modern), where);
    }

    // 换了位置就在一个游戏秒里匀速滑过去(太远就直接到，如换了皇帝)；暂停时不动
    private static Vector3 Glide(Dictionary<long, (Vector3 at, Vector3 target, float speed)> drawn, long id, Vector3 target)
    {
        if (!drawn.TryGetValue(id, out var glide) || (target - glide.at).magnitude > 40f)
        {
            drawn[id] = (target, target, 0f);
            return target;
        }
        if (glide.target != target) glide = (glide.at, target, Mathf.Max(0.5f, (target - glide.at).magnitude));
        float delta = Config.paused ? 0f : Time.deltaTime * Mathf.Max(1f, Config.time_scale_asset?.multiplier ?? 1f);
        glide.at = Vector3.MoveTowards(glide.at, glide.target, glide.speed * delta);
        drawn[id] = glide;
        return glide.at;
    }

    private static Mark Get(int index)
    {
        while (Marks.Count <= index)
        {
            var rootObject = new GameObject("EmperorMark", typeof(RectTransform));
            var root = rootObject.GetComponent<RectTransform>();
            root.SetParent(_root, false);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            // 先后即叠放次序：影子、落尘垫在最底下；本体里双剑在印面后面，反光、小尖在冠上面
            Image shadow = Doubled(Layer(root, "Shadow", Load(ShadowPicture)));
            Image dust = Doubled(Layer(root, "Dust", null));
            var bodyObject = new GameObject("Body", typeof(RectTransform));
            var body = bodyObject.GetComponent<RectTransform>();
            body.SetParent(root, false);
            body.anchorMin = Vector2.zero;
            body.anchorMax = Vector2.one;
            body.offsetMin = body.offsetMax = Vector2.zero;
            Image swords = Doubled(Layer(body, "Swords", null));
            var mark = new Mark
            {
                Root = root,
                Body = body,
                Shadow = shadow,
                Dust = dust,
                Swords = swords,
                Field = Layer(body, "Field", _field ??= Load("ui/icons/emperor/marker_field")),
                Badge = Inset(Layer(body, "Badge", null), BadgeInset),
                Overlay = Layer(body, "Overlay", Load(DefaultCrown))
            };
            mark.Glint = Layer(body, "Glint", null);
            mark.Tip = Doubled(Layer(body, "Tip", Load(TipPicture)));
            dust.gameObject.SetActive(false);
            swords.gameObject.SetActive(false);
            mark.Glint.gameObject.SetActive(false);
            Marks.Add(mark);
        }
        return Marks[index];
    }

    private static Sprite Load(string path)
    {
        if (Sprites.TryGetValue(path, out Sprite cached) && cached != null) return cached;
        Sprite sprite = SpriteTextureLoader.getSprite(path);
        if (sprite != null) sprite.texture.filterMode = FilterMode.Point;
        Sprites[path] = sprite;
        return sprite;
    }

    // 国徽层缩在环里(四边各让 inset)，平滑缩放；没有国徽时藏起来
    private static Image Inset(Image image, float inset)
    {
        var rect = (RectTransform)image.transform;
        rect.anchorMin = new Vector2(inset, inset);
        rect.anchorMax = new Vector2(1f - inset, 1f - inset);
        image.gameObject.SetActive(false);
        return image;
    }

    private static Image Layer(RectTransform parent, string name, Sprite sprite)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var rect = go.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        Image image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        image.preserveAspect = true;
        return image;
    }
}

public sealed class EmperorMarkerHost : MonoBehaviour
{
    private void LateUpdate() => EmperorMarkerRenderer.HostLateUpdate();
}
