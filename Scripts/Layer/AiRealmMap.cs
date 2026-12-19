using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Layer;

// AI 势力图层(MetaTypeExtension.AiRealm，参考稿 Tasks/ui-mockups/full/ai_map04.png，用户 2026-12-20 认可)：只看一个 AI 执政之国，
// 本国亮色，附庸与帝国成员淡一层，朝贡国再淡，盟国绿，方略里先打的暗红、提防的暗黄，别国压暗只描国界。
// 几国都交 AI 时在右边点选看哪一国(见 UI.Components.AiRealmPanel)，或点那一国的地；点所看之国的地打开执政页。
// 两种显示模式：0 按势力(同档连成一片，别国各描国界)；1 按城市边界
public static class AiRealmMap
{
    public const string TooltipType = "empirecraft_ai_realm";
    // 各档：本国、附庸、朝贡、盟国、先打、提防、别国
    public static readonly string[] Kinds = { "self", "vassal", "tribute", "ally", "first", "guard", "other" };
    private const string AllyHex = "#4F9A5C", FirstHex = "#8E3227", GuardHex = "#8F6A22", OtherHex = "#3F423B";
    private const float RefreshSeconds = 1.5f;

    private static readonly Dictionary<Kingdom, int> Kind = new();
    private static readonly Dictionary<string, RadianceMapColor> Colors = new();
    private static readonly int[] Counts = new int[7];
    private static long _focus = -1L;
    // 上回重算时看的那一国(着色逐城问，不再每城挑一遍)
    private static Kingdom _shown;
    private static object _world;
    private static float _builtAt = -100f;
    private static int _activeFrame = -1;
    private static bool _active;
    // 上回各国分档的指纹：变了(开战、称臣、换了方略)才让色块重画
    private static long _print;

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
        if (Active) World.world?.zone_calculator?.dirtyAndClear();
    }

    private static RadianceMapColor ColorOf(string hex)
    {
        if (!Colors.TryGetValue(hex, out RadianceMapColor color))
            Colors[hex] = color = RadianceMapColor.Create(MetaTypeExtension.AiRealm, "ai_realm_" + hex, hex);
        return color;
    }

    private static string Hex(Color color) => "#" + ColorUtility.ToHtmlStringRGB(color);

    // 某一档的颜色：本国取国色，附庸、朝贡往白里淡
    public static RadianceMapColor ColorOf(Kingdom focus, int kind)
    {
        Color own = (CustomColorSystem.Of(focus) ?? focus.getColor())?.getColorMain() ?? Color.white;
        own.a = 1f;
        return ColorOf(kind switch
        {
            0 => Hex(own),
            1 => Hex(Color.Lerp(own, Color.white, 0.3f)),
            2 => Hex(Color.Lerp(Color.Lerp(own, Color.gray, 0.35f), Color.white, 0.45f)),
            3 => AllyHex,
            4 => FirstHex,
            5 => GuardHex,
            _ => OtherHex
        });
    }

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
        global::System.Array.Clear(Counts, 0, Counts.Length);
        Kingdom focus = _shown = Focus;
        if (focus == null) return;
        Kind[focus] = 0;
        foreach (Kingdom other in DiplomacyLedger.Dependents(focus))
            if (Alive(other)) Kind[other] = DiplomacyLedger.RoleKey(other, focus) == "tributary" ? 2 : 1;
        AiRulerPlan plan = AiRulerBook.PlanOf(focus);
        foreach (Kingdom other in DiplomacyLedger.Realms())
        {
            if (!Alive(other) || Kind.ContainsKey(other)) continue;
            if (plan != null && plan.first.Contains(other.id) || focus.isEnemy(other)) Kind[other] = 4;
            else if (plan != null && plan.guard.Contains(other.id)) Kind[other] = 5;
            else if (DiplomacyLedger.Allied(focus, other)) Kind[other] = 3;
        }
        foreach (City city in World.world.cities)
            if (RadianceLayers.Shown(city)) Counts[city.kingdom != null && Kind.TryGetValue(city.kingdom, out int kind) ? kind : 6]++;
        long print = focus.id;
        foreach (KeyValuePair<Kingdom, int> pair in Kind) print += (pair.Key.id * 7L + 1L) * (pair.Value + 3L);
        foreach (int count in Counts) print = print * 31L + count;
        if (print == _print) return;
        _print = print;
        if (Active) World.world?.zone_calculator?.dirtyAndClear();
    }

    public static int KindOf(Kingdom kingdom)
    {
        Refresh();
        return kingdom != null && Kind.TryGetValue(kingdom, out int kind) ? kind : 6;
    }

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
        return (kind == 6 ? "o" + city.kingdom.id : Kinds[kind], ColorOf(focus, kind));
    }

    public static void Configure(MetaTypeAsset asset)
    {
        RadianceLayers.Configure(asset, BucketOf, TooltipType);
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

    // 铭牌：本国与有来往的各国，名字前标档
    public static IEnumerable<(Kingdom kingdom, RadianceMapColor color, string text, int priority)> Plates()
    {
        Kingdom focus = Focus;
        if (focus == null) yield break;
        foreach (Kingdom kingdom in DiplomacyLedger.Realms())
        {
            if (!Alive(kingdom) || !kingdom.hasCapital()) continue;
            int kind = KindOf(kingdom), people = kingdom.getPopulationPeople();
            string mark = kind is 0 or 6 ? "" : LM.Get("ai_realm_mark_" + Kinds[kind]) + " ";
            yield return (kingdom, ColorOf(focus, kind), mark + kingdom.GetKingdomName(), kind == 0 ? int.MaxValue : kind == 6 ? people : 10000000 + people);
        }
    }

    // 悬停：这一国对所看之国是哪一档、好感，方略里怎么定的
    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Kingdom focus = Focus;
        City city = data?.city;
        Kingdom kingdom = city?.kingdom ?? data?.kingdom;
        if (focus == null || !Alive(kingdom)) return;
        tooltip.clear();
        tooltip.setTitle(kingdom.GetKingdomFullName(), "ai_realm_layer_tooltip", "#FFFFFF");
        int kind = KindOf(kingdom);
        tooltip.addLineText(focus.GetKingdomName(), LM.Get("ai_realm_kind_" + Kinds[kind]), Hex(ColorOf(focus, kind).getColor().getColorMain()),
            pPercent: false, pLocalize: false);
        if (kind != 0)
            tooltip.addLineText(LM.Get("ai_map_tip_opinion"), DiplomacyLedger.Opinion(kingdom, focus).ToString(), "#7FD8C8", pPercent: false, pLocalize: false);
        tooltip.addLineText(LM.Get("ai_realm_cities"), kingdom.cities.Count.ToString(), "#E8BC55", pPercent: false, pLocalize: false);
        if (kind == 0 || Realms().Contains(kingdom))
            tooltip.addLineText(LM.Get(kind == 0 ? "ai_realm_click_open" : "ai_realm_click_focus"), "", "#8D9690", pPercent: false, pLocalize: false);
    }
}
