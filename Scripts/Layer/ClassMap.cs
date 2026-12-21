using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Layer;

// 阶级图层(MetaTypeExtension.Class，参考稿 Tasks/ui-mockups/build_classes.py 的 cl3，用户 2026-12-21 认可)：一国一色(帝国连同成员算一国)。
// 两种显示模式：0 谁当家——朝廷听哪个阶级的；1 谁最怨——怨气越大颜色越亮，太平的灰着。数都取自 ClassPowerSystem 每年结好的，这里只读
public static class ClassMap
{
    public const string TooltipType = "empirecraft_class_layer";
    public const int Anger = 1;
    // 怨气不满这个数的算太平(同民情页的火苗)
    public const float Restless = 22f;
    private const string Quiet = "#4B4E44";
    private const float RefreshSeconds = 1.5f;
    // 附庸小国不跟着年结，图层开着时每轮补算几国
    private const int SettleEach = 2;

    // 各阶级一色，民情页的台子、小人与本图层共用
    private static readonly Dictionary<SocialClass, Color32> Tones = new()
    {
        [SocialClass.Peasant] = new Color32(125, 143, 60, 255), [SocialClass.Labour] = new Color32(168, 85, 58, 255), [SocialClass.Merchant] = new Color32(192, 154, 58, 255),
        [SocialClass.Army] = new Color32(124, 58, 54, 255), [SocialClass.Officer] = new Color32(70, 99, 154, 255), [SocialClass.Noble] = new Color32(128, 80, 142, 255),
        [SocialClass.Landlord] = new Color32(143, 102, 56, 255), [SocialClass.Citizen] = new Color32(74, 135, 144, 255), [SocialClass.Capitalist] = new Color32(184, 122, 42, 255),
        [SocialClass.Intellectual] = new Color32(79, 143, 120, 255), [SocialClass.Slave] = new Color32(116, 106, 98, 255), [SocialClass.SlaveOwner] = new Color32(112, 66, 48, 255),
        [SocialClass.Guoren] = new Color32(62, 118, 84, 255), [SocialClass.Yeren] = new Color32(150, 148, 84, 255), [SocialClass.Banner] = new Color32(196, 96, 62, 255)
    };

    // 一国的读数
    public sealed class Reading
    {
        public InstitutionRealm Realm;
        public SocialClass? Ruler, Angry;
        public float Value;
        internal readonly string[] Hex = new string[2];
        internal readonly RadianceMapColor[] Bands = new RadianceMapColor[2];

        public RadianceMapColor Band(int mode) => Bands[mode == Anger ? 1 : 0];
        // 这一档挂哪个阶级的牌子；太平的、没结算过的不挂
        public SocialClass? Shown(int mode) => mode == Anger ? Angry : Ruler;
    }

    private static readonly Dictionary<(bool empire, long id), Reading> Readings = new();
    private static readonly Dictionary<Kingdom, Reading> ByKingdom = new();
    private static object _world;
    private static float _builtAt = -100f;
    private static int _budget;

    public static Color32 Tone(SocialClass social) => Tones.TryGetValue(social, out Color32 tone) ? tone : new Color32(92, 97, 87, 255);

    // 图标在界面那边(见 IssueArt)；独立服务器不画铭牌
    public static string IconPath(SocialClass social) =>
#if EC_SERVER
        "";
#else
        "ui/shell/" + UI.Shell.IssueArt.Icon(social);
#endif

    // 怨气越大越亮：从灰底往本色提
    public static Color32 Heat(SocialClass social, float anger)
    {
        Color32 tone = Tone(social);
        float t = 0.35f + 0.65f * Mathf.Min(1f, anger / 80f);
        return Color32.Lerp(new Color32(46, 46, 46, 255), tone, t);
    }

    private static string Hex(Color32 color) => "#" + ColorUtility.ToHtmlStringRGB(color);

    private static void Refresh()
    {
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            Readings.Clear();
            _builtAt = -100f;
        }
        if (Time.unscaledTime - _builtAt < RefreshSeconds && Time.unscaledTime >= _builtAt) return;
        _builtAt = Time.unscaledTime;
        _budget = SettleEach;
        ByKingdom.Clear();
    }

    public static Reading Of(Kingdom kingdom)
    {
        Refresh();
        if (kingdom?.data == null || kingdom.isRekt() || kingdom.wild) return null;
        if (ByKingdom.TryGetValue(kingdom, out Reading reading)) return reading;
        InstitutionRealm realm = InstitutionRealm.Of(kingdom);
        (bool, long) key = realm.IsEmpire ? (true, realm.Empire.getID()) : (false, kingdom.id);
        if (!Readings.TryGetValue(key, out reading)) Readings[key] = reading = new Reading();
        reading.Realm = realm;
        ClassStruggleState state = realm.State?.classes;
        if ((state == null || state.power.Count == 0) && realm.Core?.capital != null && _budget > 0)
        {
            _budget--;
            ClassPowerSystem.Shares(realm);
            state = realm.State?.classes;
        }
        reading.Ruler = ClassPowerSystem.Ruling(state);
        (reading.Angry, reading.Value) = ClassPowerSystem.Angriest(realm.State, Restless);
        Paint(reading, 0, reading.Ruler is { } ruler ? Hex(Tone(ruler)) : Quiet);
        // 五分一档，免得怨气动一点就换色重画
        Paint(reading, 1, reading.Angry is { } angry ? Hex(Heat(angry, Mathf.Round(reading.Value / 5f) * 5f)) : Quiet);
        return ByKingdom[kingdom] = reading;
    }

    private static void Paint(Reading reading, int mode, string hex)
    {
        if (reading.Hex[mode] == hex) return;
        reading.Hex[mode] = hex;
        reading.Bands[mode] = RadianceMapColor.Create(MetaTypeExtension.Class, "class_" + mode, hex);
    }

    public static void Configure(MetaTypeAsset asset)
    {
        RadianceLayers.Configure(asset, city => Of(city.kingdom) is { } reading
            ? ((reading.Realm.IsEmpire ? "e" + reading.Realm.Empire.getID() : "k" + city.kingdom.id), reading.Band(asset.getZoneOptionState())) : (null, null),
            TooltipType, smooth: false, byCity: false);
        LegendLayers.Smooth(asset, (city, option) => Of(city.kingdom)?.Band(option), cityOption: -1);
        asset.click_action_zone = new MetaZoneClickAction((tile, power) => Click(tile?.zone?.city?.kingdom));
    }

    // 点一国：打开它的民情页
    public static bool Click(Kingdom kingdom)
    {
#if !EC_SERVER
        if (World.world?.nameplate_manager?.isOverNameplate() == true) return false;
#endif
        return Open(kingdom);
    }

    public static bool Open(Kingdom kingdom)
    {
        if (Of(kingdom) is not { } reading) return false;
#if !EC_SERVER
        if (reading.Realm.IsEmpire) UI.Windows.EmpireWindow.OpenPeople(reading.Realm.Empire);
        else UI.Windows.KingdomOverviewWindow.OpenPeople(reading.Realm.Kingdom);
#endif
        return true;
    }

    // 各国挂一枚牌子，在国都上
    public static IEnumerable<(City city, SocialClass social, Reading reading)> Plates(int mode)
    {
        Refresh();
        return World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom.isCiv()).Select(Of).Where(reading => reading != null).Distinct()
            .Where(reading => reading.Shown(mode) != null && RadianceLayers.Shown(reading.Realm.Core?.capital))
            .Select(reading => (reading.Realm.Core.capital, reading.Shown(mode).Value, reading))
            .OrderByDescending(item => item.capital.kingdom.cities.Count);
    }

    // 悬停。谁当家：当家的、最怨的、联手的；谁最怨：最怨的、为什么、在闹什么
    public static void ShowTooltip(Tooltip tooltip, string type, TooltipData data)
    {
        if (Of(data?.city?.kingdom ?? data?.kingdom) is not { } reading) return;
        tooltip.clear();
        tooltip.setTitle(reading.Realm.IsEmpire ? reading.Realm.Empire.GetEmpireFullName() : reading.Realm.Name, "class_layer_tooltip", "#FFFFFF");
        void Line(string label, string value, string color) => tooltip.addLineText(LM.Get(label), value, color, pPercent: false, pLocalize: false);
        string angry = reading.Angry is { } who ? who.ToTranslate() + " " + Mathf.RoundToInt(reading.Value) : LM.Get("class_calm");
        if (GameLibrary.EmpireCraftMetaTypeLibrary.socialClass?.getZoneOptionState() != Anger)
        {
            if (reading.Ruler is { } ruler) Line("class_kpi_ruler", ruler.ToTranslate(), "#E8BC55");
            Line("class_kpi_angry", angry, reading.Angry != null ? "#E07A62" : "#7DB86A");
            List<SocialClass> together = reading.Realm.State?.classes?.coalition;
            if (together?.Count > 1) Line("class_ally_title", ClassMovementSystem.Names(together), "#F0A08C");
        }
        else
        {
            Line("class_kpi_angry", angry, reading.Angry != null ? "#E07A62" : "#7DB86A");
            if (reading.Angry is { } social)
            {
                string cause = InstitutionSystem.ShortGrievanceCause(reading.Realm, social);
                if (cause.Length > 0) Line("class_layer_cause", cause, "#C9C3B2");
                if (reading.Realm.State.classes.movements.TryGetValue(social, out ClassMovement movement))
                    Line("class_acts_title", LM.Get("class_act_" + movement.act) + " " + string.Format(LM.Get("class_act_years"), ClassMovementSystem.Years(movement)), "#F0A08C");
            }
        }
        tooltip.addLineText(LM.Get("class_layer_click"), "", "#8D9690", pPercent: false, pLocalize: false);
    }
}
