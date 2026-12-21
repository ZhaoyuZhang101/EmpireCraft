using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Layer;

// 邦交图层(原版的同盟图层改的，MetaType.Alliance；参考稿 Tasks/ui-mockups/relation-layer.png，用户 2026-12-15 认可)。
// 原来结盟的按同盟画、其余按城画：帝国与成员不入同盟，图上多半只剩城市色块，又和帝国图层的「显示同盟」重复。
//   · 没选国家：按阵营。帝国连同成员、附庸、朝贡国是一家，同盟是一家(见 RealmRelations.HeadOf)，一家一色、为首的最亮；独一国的压灰。
//   · 点中一国：按它的关系上色(本国、同一系、同盟、附属、宗主、有约、交战、无往来)，颜色同外交窗口的关系图；
//     再点别国换视角，点它自己回到按阵营。
// 归属仍是各国自己(国界照画)，只是颜色换成阵营或关系的(平滑国界见 SmoothBorders.SafeColor，方块画法见 Configure)。
// 铭牌见 EmpireCraftNamePlateLibrary 的 plate_relation
public static class RelationMap
{
    public const string TooltipType = "empirecraft_realm_relation";
    private const string LoneHex = "#4A4D45";
    private const float RefreshSeconds = 1.5f, MemberShade = 0.78f;

    public struct Entry
    {
        public RadianceMapColor color;
        public RealmRelation relation;
        public Kingdom head;
        // 这一家有几国(按阵营时)
        public int size;
    }

    private static readonly Dictionary<Kingdom, Entry> Entries = new();
    private static readonly Dictionary<string, RadianceMapColor> Colors = new();
    private static Kingdom _focus;
    private static object _world;
    private static float _builtAt = -100f;
    private static int _activeFrame = -1;
    private static bool _active;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && kingdom.isCiv() && !kingdom.wild;

    // 眼下显示的是不是这一层(一帧只问一次)
    public static bool Active
    {
        get
        {
            int frame = Time.frameCount;
            if (_activeFrame == frame) return _active;
            _activeFrame = frame;
            return _active = World.world?.getCachedMapMetaAsset()?.map_mode == MetaType.Alliance;
        }
    }

    // 眼下按谁的视角；没选返回 null(按阵营)
    public static Kingdom Focus
    {
        get
        {
            if (_focus != null && !Alive(_focus)) SetFocus(null);
            return _focus;
        }
    }

    public static void SetFocus(Kingdom kingdom)
    {
        kingdom = Alive(kingdom) ? kingdom : null;
        if (ReferenceEquals(_focus, kingdom)) return;
        _focus = kingdom;
        _builtAt = -100f;
        World.world?.zone_calculator?.dirtyAndClear();
    }

    private static RadianceMapColor ColorOf(string hex)
    {
        if (!Colors.TryGetValue(hex, out RadianceMapColor color))
            Colors[hex] = color = RadianceMapColor.Create(MetaType.Alliance, "relation_" + hex, hex);
        return color;
    }

    private static string Shade(ColorAsset asset, float scale)
    {
        Color32 main = asset.getColorMain32();
        return "#" + ColorUtility.ToHtmlStringRGB(new Color32((byte)(main.r * scale), (byte)(main.g * scale), (byte)(main.b * scale), 255));
    }

    // 各国眼下的颜色、关系、所属的一家；隔一阵重算(结盟、开战、称臣都会变)
    private static void Refresh()
    {
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _focus = null;
            _builtAt = -100f;
        }
        if (Time.unscaledTime - _builtAt < RefreshSeconds) return;
        _builtAt = Time.unscaledTime;
        Entries.Clear();
        List<Kingdom> realms = DiplomacyLedger.Realms().ToList();
        var heads = new Dictionary<Kingdom, Kingdom>();
        var sizes = new Dictionary<Kingdom, int>();
        foreach (Kingdom kingdom in realms)
        {
            Kingdom head = RealmRelations.HeadOf(kingdom);
            if (!Alive(head)) head = kingdom;
            heads[kingdom] = head;
            sizes[head] = sizes.TryGetValue(head, out int count) ? count + 1 : 1;
        }
        Kingdom focus = Focus;
        global::System.Func<Kingdom, RealmRelation> relationOf = focus == null ? null : RealmRelations.From(focus);
        foreach (Kingdom kingdom in realms)
        {
            Kingdom head = heads[kingdom];
            int size = sizes[head];
            var entry = new Entry { head = head, size = size, relation = relationOf?.Invoke(kingdom) ?? RealmRelation.None };
            string hex = relationOf != null ? RealmRelations.Hex(entry.relation)
                : size < 2 ? LoneHex
                : (CustomColorSystem.Of(head) ?? head.getColor()) is ColorAsset own ? Shade(own, kingdom == head ? 1f : MemberShade) : LoneHex;
            entry.color = ColorOf(hex);
            Entries[kingdom] = entry;
        }
    }

    public static bool TryGet(Kingdom kingdom, out Entry entry)
    {
        entry = default;
        if (kingdom == null) return false;
        Refresh();
        return Entries.TryGetValue(kingdom, out entry);
    }

    // 平滑国界取色(见 SmoothBorders.SafeColor)：这一层开着时，各国换成阵营或关系的颜色
    public static ColorAsset Tint(IMetaObject meta) =>
        meta is Kingdom kingdom && Active && TryGet(kingdom, out Entry entry) ? entry.color.getColor() : null;

    // 一块地在这一层上归谁：城所在的国(野地、中立的不上色)
    public static IMetaObject MetaOf(TileZone zone) => zone?.city?.kingdom is Kingdom kingdom && Alive(kingdom) ? kingdom : null;

    // 一家的名字与国数：帝国之主写帝国名，盟主写同盟名，别的写国名
    public static string BlocName(Kingdom head)
    {
        if (head.hasAlliance() && AllianceChronicle.Leader(head.getAlliance()) == head) return head.getAlliance().data.name;
        Empire empire = head.GetEmpire();
        return empire != null && !empire.isRekt() && empire.CoreKingdom == head ? empire.GetEmpireName() : head.GetKingdomName();
    }

    public static void Configure(MetaTypeAsset asset)
    {
        // 方块画法(平滑国界关着时)：一国一档
        RadianceLayers.Configure(asset, city => RadianceLayers.Shown(city) && TryGet(city.kingdom, out Entry entry)
            ? (city.kingdom.id.ToString(), entry.color) : (null, null), TooltipType, smooth: false);
        asset.check_cursor_highlight = (MetaZoneHighlightAction)((meta, tile, highlight) =>
        {
            Kingdom hovered = tile?.zone?.city?.kingdom;
            if (!Alive(hovered)) return;
            foreach (City city in hovered.getCities()) QuantumSpriteLibrary.colorZones(highlight, city.zones, highlight.color);
        });
        asset.click_action_zone = new MetaZoneClickAction((tile, power) => Click(tile?.zone?.city?.kingdom));
        asset.force_zone_when_selected = false;
    }

    // 点地块：点一国按它的视角，点它自己或空地回到按阵营
    public static bool Click(Kingdom kingdom)
    {
#if !EC_SERVER
        // 点在铭牌上的归 ClickPlate，不再按底下的地块算一次
        if (World.world?.nameplate_manager?.isOverNameplate() == true) return false;
#endif
        if (!Alive(kingdom))
        {
            // 点空地：回到按阵营
            if (Focus == null) return false;
            SetFocus(null);
            return true;
        }
        SetFocus(Focus == kingdom ? null : kingdom);
        return true;
    }

    // 点铭牌：按阵营时，同盟的牌子进同盟页、帝国的进帝国窗口、别的一家进为首之国的外交窗口，独一国的按它的视角；
    // 按关系时，点别国换视角，点本国进它的外交窗口
    public static bool ClickPlate(Kingdom kingdom)
    {
        if (!Alive(kingdom) || !TryGet(kingdom, out Entry entry)) return false;
#if !EC_SERVER
        if (Focus == kingdom) UI.Windows.DiplomacyWindow.Open(kingdom);
        else if (Focus != null || entry.size < 2) SetFocus(kingdom);
        else if (kingdom.hasAlliance() && AllianceChronicle.Leader(kingdom.getAlliance()) == kingdom) UI.Windows.DiplomacyWindow.OpenAlliance(kingdom.getAlliance());
        else if (kingdom.GetEmpire() is { } empire && !empire.isRekt() && empire.CoreKingdom == kingdom) UI.Windows.EmpireWindow.Open(empire);
        else UI.Windows.DiplomacyWindow.Open(kingdom);
#endif
        return true;
    }

    // 要挂的牌子(先大后小)：按阵营时一家一枚，挂在为首之国；按关系时各国一枚
    public static IEnumerable<(Kingdom kingdom, Entry entry, string text, int priority)> Plates()
    {
        Refresh();
        Kingdom focus = Focus;
        foreach (KeyValuePair<Kingdom, Entry> pair in Entries)
        {
            Kingdom kingdom = pair.Key;
            Entry entry = pair.Value;
            if (!Alive(kingdom) || !kingdom.hasCapital()) continue;
            int people = kingdom.getPopulationPeople();
            if (focus != null)
            {
                bool self = kingdom == focus;
                string mark = self || entry.relation == RealmRelation.None ? "" : LM.Get(RealmRelations.MarkKey(entry.relation)) + " ";
                yield return (kingdom, entry, mark + kingdom.GetKingdomName(), self ? int.MaxValue : entry.relation == RealmRelation.None ? people : 10000000 + people);
            }
            else if (entry.size < 2) yield return (kingdom, entry, kingdom.GetKingdomName(), people);
            else if (entry.head == kingdom) yield return (kingdom, entry, BlocName(kingdom) + " · " + entry.size, 10000000 + people);
        }
    }

    // 悬停：所属的一家；选了视角时再写与它的关系、往来
    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        Kingdom kingdom = data?.kingdom;
        if (!Alive(kingdom) || !TryGet(kingdom, out Entry entry)) return;
        tooltip.clear();
        tooltip.setTitle(kingdom.GetKingdomFullName(), "relation_layer_tooltip", "#FFFFFF");
        if (entry.size >= 2)
            tooltip.addLineText(LM.Get("relation_layer_bloc"), BlocName(entry.head) + " · " + entry.size, "#E8BC55", pPercent: false, pLocalize: false);
        Kingdom focus = Focus;
        if (focus == null || focus == kingdom) return;
        tooltip.addLineText(focus.GetKingdomName(), LM.Get(RealmRelations.Key(entry.relation)), RealmRelations.Hex(entry.relation),
            pPercent: false, pLocalize: false);
        foreach (DiplomacyLedger.Tie tie in DiplomacyLedger.Ties(focus, kingdom).Take(5))
            tooltip.addLineText(tie.text, "", tie.hex, pPercent: false, pLocalize: false);
    }
}
