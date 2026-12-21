using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Layer;

// AI 势力图层(MetaTypeExtension.AiRealm，参考稿 Tasks/ui-mockups/full/ai_clean01.png，用户 2026-12-21 "减少文字尽量用图例"认可)：
// 只看一个 AI 执政之国，各国是哪一档只靠地色与界线说，图例在右边(见 UI.Components.AiRealmPanel)：本国国色金边，附庸、朝贡淡，盟国绿，
// 方略里先打的红、提防的黄、不犯的白虚线边，别国压暗只描细界。地图上只留国名(别国只写几个大的)，先打的名字后跟几格进度。
// 各国的地盘同国家图层：平滑国界、占领区、并进国土的无人区都一样(见 SmoothBorders.ControlLayer)，只换颜色与界线。
// 几国都交 AI 时在右边点国徽换看哪一国，或点那一国的地；点所看之国的地打开执政页。
// 两种显示模式：0 按势力；1 按城市边界(各国境内再描城界)
public static class AiRealmMap
{
    public const string TooltipType = "empirecraft_ai_realm";
    // 各档：本国、附庸、朝贡、盟国、先打、提防、不犯、别国
    public static readonly string[] Kinds = { "self", "vassal", "tribute", "ally", "first", "guard", "spare", "other" };
    public const int Self = 0, Vassal = 1, Tribute = 2, Ally = 3, First = 4, Guard = 5, Spare = 6, Other = 7;
    private const string AllyHex = "#3F7A4C", FirstHex = "#A83A2A", GuardHex = "#966C24", SpareHex = "#2E312A", OtherHex = "#35382F";
    private const float RefreshSeconds = 1.5f;
    // 别国的国名只写城最多的几个
    private const int OtherNames = 8;

    // 界线：颜色、哪一档高(两国之间由高的一侧画)、画不画成虚线
    private static readonly (Color32 line, int rank, bool dash)[] Lines =
    {
        (new Color32(236, 200, 104, 255), 8, false), (new Color32(190, 158, 92, 255), 5, false), (new Color32(156, 140, 104, 255), 4, false),
        (new Color32(124, 192, 138, 255), 3, false), (new Color32(240, 120, 92, 255), 7, false), (new Color32(232, 176, 64, 255), 6, false),
        (new Color32(222, 212, 184, 255), 2, true), (new Color32(86, 90, 78, 255), 1, false)
    };

    private static readonly Dictionary<Kingdom, int> Kind = new();
    private static readonly Dictionary<Kingdom, (int done, int want)> Taking = new();
    private static readonly HashSet<Kingdom> Large = new();
    private static readonly Dictionary<string, RadianceMapColor> Colors = new();
    private static readonly int[] Counts = new int[8];
    private static long _focus = -1L;
    // 上回重算时看的那一国(着色逐城问，不再每城挑一遍)
    private static Kingdom _shown;
    private static object _world;
    private static float _builtAt = -100f;
    private static int _activeFrame = -1;
    private static bool _active;
    // 上回各国分档的指纹：变了(开战、称臣、换了方略)才让色块重画；画布接手时它自己看得出变动，不用叫(见 Settle)
    private static long _print;
    private static bool _stale;

    public static bool Active
    {
        get
        {
            int frame = Time.frameCount;
            if (_activeFrame == frame) return _active;
            _activeFrame = frame;
            return _active = World.world?.getCachedMapMetaAsset()?.map_mode == MetaTypeExtension.AiRealm;
        }
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && kingdom.isCiv() && !kingdom.wild;

    // 交 AI 执政的各国(还在的)
    public static List<Kingdom> Realms() => AiRulerBook.Seats.Where(seat => seat.active).Select(AiRulerBook.RealmOf).Where(Alive).ToList();

    // 眼下看哪一国：选过的，没选或已不在就是头一个
    public static Kingdom Focus
    {
        get
        {
            List<Kingdom> realms = Realms();
            return realms.FirstOrDefault(realm => realm.id == _focus) ?? realms.FirstOrDefault();
        }
    }

    public static void SetFocus(Kingdom kingdom)
    {
        if (kingdom == null || kingdom.id == _focus) return;
        _focus = kingdom.id;
        Redraw();
    }

    public static void Redraw()
    {
        _builtAt = -100f;
        _stale = true;
    }

    // 每帧(AiRealmPanel.Tick 调)：分档变了，原版画法(平滑国界关着)的地块要叫它重画。分档是着色途中现算的，那时不能清
    public static void Settle()
    {
        Refresh();
        if (!_stale) return;
        _stale = false;
        if (Active && !SmoothBorders.CanvasActive) World.world?.zone_calculator?.dirtyAndClear();
    }

    private static RadianceMapColor ColorOf(string hex)
    {
        if (!Colors.TryGetValue(hex, out RadianceMapColor color))
            Colors[hex] = color = RadianceMapColor.Create(MetaTypeExtension.AiRealm, "ai_realm_" + hex, hex);
        return color;
    }

    private static string Hex(Color color) => "#" + ColorUtility.ToHtmlStringRGB(color);

    // 某一档的颜色：本国取国色(同国家图层那样压过)，附庸、朝贡往灰里退
    public static RadianceMapColor ColorOf(Kingdom focus, int kind)
    {
        Color own = MapTone.Nation((Color32)((CustomColorSystem.Of(focus) ?? focus?.getColor())?.getColorMain() ?? Color.white));
        own.a = 1f;
        return ColorOf(kind switch
        {
            Self => Hex(own),
            Vassal => Hex(Color.Lerp(own, new Color(0.32f, 0.32f, 0.29f), 0.4f)),
            Tribute => Hex(Color.Lerp(own, new Color(0.3f, 0.3f, 0.27f), 0.65f)),
            Ally => AllyHex,
            First => FirstHex,
            Guard => GuardHex,
            Spare => SpareHex,
            _ => OtherHex
        });
    }

    // 平滑国界取色(见 SmoothBorders.SafeColor)：这个图层上各国按档涂
    public static ColorAsset Tint(IMetaObject meta)
    {
        if (!Active || meta is not Kingdom kingdom) return null;
        int kind = KindOf(kingdom);
        return ColorOf(_shown, kind).getColor();
    }

    // 平滑国界画界线(见 SmoothBorders.RankedLine)
    public static (Color32 line, int rank, bool dash) LineOf(Kingdom kingdom) => Lines[KindOf(kingdom)];

    public static Color32 LineOf(int kind) => Lines[kind].line;

    public static bool Dashed(int kind) => Lines[kind].dash;

    // 各国对所看之国是哪一档；隔一阵重算
    private static void Refresh()
    {
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _focus = -1L;
            _builtAt = -100f;
        }
        if (Time.unscaledTime - _builtAt < RefreshSeconds) return;
        _builtAt = Time.unscaledTime;
        Kind.Clear();
        Taking.Clear();
        Large.Clear();
        global::System.Array.Clear(Counts, 0, Counts.Length);
        Kingdom focus = _shown = Focus;
        if (focus == null) return;
        Kind[focus] = Self;
        foreach (Kingdom other in DiplomacyLedger.Dependents(focus))
            if (Alive(other)) Kind[other] = DiplomacyLedger.RoleKey(other, focus) == "tributary" ? Tribute : Vassal;
        AiRulerPlan plan = AiRulerBook.PlanOf(focus);
        foreach (Kingdom other in DiplomacyLedger.Realms())
        {
            if (Kind.ContainsKey(other)) continue;
            if (plan != null && plan.first.Contains(other.id) || focus.isEnemy(other)) Kind[other] = First;
            else if (plan != null && plan.guard.Contains(other.id)) Kind[other] = Guard;
            else if (DiplomacyLedger.Allied(focus, other)) Kind[other] = Ally;
            else if (plan != null && plan.spare.Contains(other.id)) Kind[other] = Spare;
        }
#if !EC_SERVER
        if (plan != null)
            foreach (AiRulerStep step in plan.steps)
                if (step.kind == "take" && !step.done && step.size > 0 && World.world.kingdoms.get(step.target) is { } target && Alive(target))
                    Taking[target] = (Mathf.RoundToInt(AiRulerCourse.Progress(focus, step).share * step.size), (int)step.size);
#endif
        foreach (City city in World.world.cities)
            if (RadianceLayers.Shown(city)) Counts[Kind.TryGetValue(city.kingdom, out int kind) ? kind : Other]++;
        foreach (Kingdom other in DiplomacyLedger.Realms().Where(other => !Kind.ContainsKey(other) && other.cities.Count > 0)
                     .OrderByDescending(other => other.cities.Count).ThenBy(other => other.id).Take(OtherNames)) Large.Add(other);
        long print = focus.id;
        foreach (KeyValuePair<Kingdom, int> pair in Kind) print += (pair.Key.id * 7L + 1L) * (pair.Value + 3L);
        foreach (int count in Counts) print = print * 31L + count;
        if (print == _print) return;
        _print = print;
        _stale = true;
    }

    public static int KindOf(Kingdom kingdom)
    {
        Refresh();
        return kingdom != null && Kind.TryGetValue(kingdom, out int kind) ? kind : Other;
    }

    // 某一档是哪几国，城多的在前(侧栏图例后面列国徽用)
    public static List<Kingdom> RealmsOf(int kind)
    {
        Refresh();
        return Kind.Where(pair => pair.Value == kind && Alive(pair.Key)).Select(pair => pair.Key).OrderByDescending(realm => realm.cities.Count)
            .ThenBy(realm => realm.id).ToList();
    }

    // 方略定了要打它几城、已得几城；没定的 want 为 0
    public static (int done, int want) TakingOf(Kingdom kingdom)
    {
        Refresh();
        return kingdom != null && Taking.TryGetValue(kingdom, out (int, int) taking) ? taking : default;
    }

    // 这一国的国名写不写：有来往的都写，别国只写几个大的
    public static bool Named(Kingdom kingdom) => KindOf(kingdom) != Other || Large.Contains(kingdom);

    // 各档有几座城(侧栏图例用)
    public static int Count(int kind)
    {
        Refresh();
        return Counts[kind];
    }

    // 势力内的城：本国连附庸、朝贡
    public static int Sway() => Count(0) + Count(1) + Count(2);

    private static (string key, RadianceMapColor color) BucketOf(City city)
    {
        int kind = KindOf(city.kingdom);
        Kingdom focus = _shown;
        if (!Alive(focus)) return (null, null);
        // 别国各国一档：压暗了也看得出国界
        return (kind == Other ? "o" + city.kingdom.id : Kinds[kind], ColorOf(focus, kind));
    }

    // 画在谁名下：兼镇合在主镇名下(同国家图层)，两家不是一档的各画各的
    public static Kingdom SeatOf(Kingdom kingdom)
    {
        Kingdom seat = CommandAreaSystem.MapSeat(kingdom);
        return seat != kingdom && KindOf(seat) != KindOf(kingdom) ? kingdom : seat;
    }

    private static Kingdom Holder(TileZone zone) => zone?.city is { } city && RadianceLayers.Shown(city) ? SeatOf(city.kingdom) : null;

    public static void Configure(MetaTypeAsset asset)
    {
        RadianceLayers.Configure(asset, BucketOf, TooltipType, smooth: false);
        // 各国一方，同国家图层(兼镇合在主镇名下)：平滑国界据此接手
        asset.tile_get_metaobject = (zone, _) => Holder(zone);
        asset.tile_get_metaobject_0 = asset.tile_get_metaobject_1 = asset.tile_get_metaobject_2 = zone => Holder(zone);
        asset.check_cursor_highlight = (MetaZoneHighlightAction)((meta, tile, highlight) =>
        {
            Kingdom hovered = tile?.zone?.city?.kingdom;
            if (!Alive(hovered)) return;
            foreach (City city in hovered.getCities()) QuantumSpriteLibrary.colorZones(highlight, city.zones, highlight.color);
        });
        asset.click_action_zone = new MetaZoneClickAction((tile, power) => Click(tile?.zone?.city?.kingdom));
    }

    // 点地：点别的 AI 执政之国换着看，点所看之国打开执政页
    public static bool Click(Kingdom kingdom)
    {
#if !EC_SERVER
        if (World.world?.nameplate_manager?.isOverNameplate() == true) return false;
#endif
        if (!Alive(kingdom) || !Realms().Contains(kingdom)) return false;
        if (kingdom != Focus)
        {
            SetFocus(kingdom);
            return true;
        }
#if !EC_SERVER
        UI.Windows.KingdomOverviewWindow.Open(kingdom, UI.Windows.KingdomOverviewWindow.AiRule);
#endif
        return true;
    }

    // 点铭牌：同点地
    public static bool ClickPlate(Kingdom kingdom)
    {
        if (!Alive(kingdom) || !Realms().Contains(kingdom)) return false;
        if (kingdom != Focus) SetFocus(kingdom);
#if !EC_SERVER
        else UI.Windows.KingdomOverviewWindow.Open(kingdom, UI.Windows.KingdomOverviewWindow.AiRule);
#endif
        return true;
    }

    // 悬停：这一国对所看之国是哪一档、好感、城数，要打它几城、通过几封国书
    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Kingdom focus = Focus;
        City city = data?.city;
        Kingdom kingdom = city?.kingdom ?? data?.kingdom;
        if (focus == null || !Alive(kingdom)) return;
        tooltip.clear();
        tooltip.setTitle(kingdom.GetKingdomFullName(), "ai_realm_layer_tooltip", "#FFFFFF");
        int kind = KindOf(kingdom);
        tooltip.addLineText(focus.GetKingdomName(), LM.Get("ai_realm_kind_" + Kinds[kind]), Hex((Color)LineOf(kind)), pPercent: false, pLocalize: false);
        if (kind != Self)
        {
            int opinion = DiplomacyLedger.Opinion(kingdom, focus);
            tooltip.addLineText(LM.Get("ai_map_tip_opinion"), opinion.ToString(), opinion < 0 ? "#E07A62" : "#7FD8C8", pPercent: false, pLocalize: false);
        }
        tooltip.addLineText(LM.Get("ai_realm_cities"), kingdom.cities.Count.ToString(), "#E8BC55", pPercent: false, pLocalize: false);
        (int done, int want) = TakingOf(kingdom);
        if (want > 0) tooltip.addLineText(LM.Get("ai_realm_taken"), done + "/" + want, "#F0A08C", pPercent: false, pLocalize: false);
        int letters = kind == Self ? 0 : AiRulerBook.Of(focus)?.letters.Count(letter => letter.to == kingdom.id || letter.from == kingdom.id) ?? 0;
        if (letters > 0) tooltip.addLineText(LM.Get("ai_map_tip_letters"), letters.ToString(), "#C9C3B2", pPercent: false, pLocalize: false);
        if (kind == Self || Realms().Contains(kingdom))
            tooltip.addLineText(LM.Get(kind == Self ? "ai_realm_click_open" : "ai_realm_click_focus"), "", "#8D9690", pPercent: false, pLocalize: false);
    }
}
