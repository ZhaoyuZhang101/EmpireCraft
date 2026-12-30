using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 模组设置(参考稿 Tasks/ui-mockups/full/e01.png)：加载器模组列表里点本模组的「设置」打开这里(见 ModSettingsPatch)，代替加载器的统一清单。
//   · 左栏：设置、版本 → 主页与各分类(带项数) → 恢复本类默认、终端、在线更新；
//   · 右边：搜设置、已开几项 → 分组卡片两栏，一项一格：开关点一下切换，数值加减或直接输入；细说在悬停里；
//     画面一类空着的地方摆一张天下各国图；终端开着时另给扫码卡；
//   · 改动当场调设置回调并存盘(与加载器窗口关上时的效果一样)；纯净地图这类标"重启"。
// 设置项仍是 default_config.json 的 Default 组，分类只在这里排：不改组名，免得已存的设置读不回来。
// 新加设置项：default_config.json 加一项，再在下面 Categories 里挂到某张卡上(没挂上的不显示)。
public partial class ModSettingsWindow : ShellWindow<ModSettingsWindow>
{
    private const string ConfigGroup = "Default";

    private enum Kind { Switch, Number, Choice }

    private sealed class Setting
    {
        public string Id;
        public Kind Kind;
        public bool DefaultOn;
        public int DefaultValue, Min, Max, Step;
        // 单位格式键("{0} 年")，空 = 只写数字；Zero = 0 的说法键(不限、永不)
        public string Unit, Zero;
        // 几选一：各选项的说法键，存的是第几个
        public string[] Options;
        public bool Restart;
        // 归进"其他"的项不知道默认值，恢复默认时跳过
        public bool HasDefault = true;
    }

    private sealed class Card
    {
        public string Key, Icon;
        public Setting[] Items;
    }

    private sealed class Category
    {
        public string Key, Icon;
        public Card[] Cards;
    }

    private static Setting Switch(string id, bool on, bool restart = false) =>
        new() { Id = id, Kind = Kind.Switch, DefaultOn = on, Restart = restart };

    private static Setting Number(string id, int value, int min, int max, int step, string unit = null, string zero = null) =>
        new() { Id = id, Kind = Kind.Number, DefaultValue = value, Min = min, Max = max, Step = step, Unit = unit, Zero = zero };

    // 一排至多并着几个选项
    private const int MaxChoices = 3;

    private static Setting Choose(string id, int value, params string[] options) =>
        new() { Id = id, Kind = Kind.Choice, DefaultValue = value, Max = options.Length - 1, Options = options };

    // 取值范围与 ConfigActions 里各回调的夹取一致
    private static readonly Category[] Categories =
    {
        new()
        {
            Key = "mod_settings_cat_display", Icon = "sun",
            Cards = new[]
            {
                new Card
                {
                    Key = "mod_settings_card_map", Icon = "title", Items = new[]
                    {
                        Switch("pure_map_toggle", true, restart: true),
                        Switch("smooth_borders_toggle", true),
                        Choose("Map_Style_Text", MapStyleRules.Default, "map_style_ink_dark", "map_style_ink_light", "map_style_bright", "map_style_scroll", "map_style_wash_ink", "map_style_old_map"),
                        Switch("map_relief_toggle", true),
                        Switch("night_effect_toggle", false),
                        Switch("map_desk_toggle", true),
                        Switch("city_marker_toggle", true),
                        Number("City_Marker_Size_Text", 100, CityMarkers.SizeLeast, CityMarkers.SizeMost, 10, "mod_settings_unit_percent"),
                        Number("Corps_Plate_Size_Text", 100, CorpsMapRenderer.SizeLeast, CorpsMapRenderer.SizeMost, 10, "mod_settings_unit_percent"),
                        Switch("real_portrait_toggle", false),
                        Choose("Interface_Layout_Text", 0, "interface_layout_auto", "interface_layout_portrait", "interface_layout_landscape"),
                        Switch("power_tab_single_toggle", true),
                        Switch("performance_stable_framerate_toggle", false),
                    }
                },
                new Card
                {
                    Key = "mod_settings_card_speed", Icon = "locomotive", Items = new[]
                    {
                        Switch("performance_high_population_toggle", true),
                        Switch("performance_adaptive_throughput_toggle", true),
                        Switch("performance_hidden_visuals_toggle", true),
                        Switch("performance_nameplate_overlap_toggle", true),
                        Switch("performance_diagnostics_toggle", false),
                    }
                },
                new Card
                {
                    Key = "mod_settings_card_save", Icon = "tablet", Items = new[]
                    {
                        Switch("save_freeze_toggle_Text", false),
                    }
                },
            }
        },
        new()
        {
            Key = "mod_settings_cat_empire", Icon = "crown",
            Cards = new[]
            {
                new Card
                {
                    Key = "mod_settings_card_names", Icon = "imperial_seal", Items = new[]
                    {
                        Switch("realm_name_rules_toggle", true),
                        Switch("multi_capital_toggle", true),
                    }
                },
                new Card
                {
                    Key = "mod_settings_card_rise", Icon = "governance", Items = new[]
                    {
                        Switch("kingdom_institution_reforms_toggle", true),
                        Switch("hre_dissolution_toggle", true),
                    }
                },
                new Card
                {
                    Key = "mod_settings_card_limits", Icon = "list", Items = new[]
                    {
                        Number("Feudal_Union_Realm_Limit_Text", 3, 1, 99, 1, "mod_settings_unit_realms"),
                        Number("Same_Culture_Empire_Limit_Text", 2, 1, 99, 1, "mod_settings_unit_empires"),
                    }
                },
            }
        },
        new()
        {
            Key = "mod_settings_cat_title", Icon = "seal",
            Cards = new[]
            {
                new Card
                {
                    Key = "mod_settings_card_title", Icon = "seal", Items = new[]
                    {
                        Switch("Title_Freeze_Toggle", true),
                        Number("Title_Been_Destroy_Text", 50, 1, 9999, 10, "mod_settings_unit_years"),
                        Number("Title_Max_Cities_Text", 3, 0, 999, 1, "mod_settings_unit_cities", "mod_settings_unlimited"),
                        Number("Title_Share_Limit_Text", 2, 1, 99, 1, "mod_settings_unit_shares"),
                        Number("Core_Share_Limit_Text", 5, 1, 99, 1, "mod_settings_unit_shares"),
                        Number("Tianxia_Share_Limit_Text", 2, 1, 99, 1, "mod_settings_unit_shares"),
                    }
                },
            }
        },
        new()
        {
            Key = "mod_settings_cat_war", Icon = "swords",
            Cards = new[]
            {
                new Card
                {
                    Key = "mod_settings_card_war", Icon = "swords", Items = new[]
                    {
                        Number("war_end_year_Text", 10, 1, 9999, 5, "mod_settings_unit_years"),
                        Number("Warlord_Era_Years_Text", 200, 0, 9999, 10, "mod_settings_unit_years", "mod_settings_never"),
                    }
                },
            }
        },
        new()
        {
            Key = "mod_settings_cat_city", Icon = "city",
            Cards = new[]
            {
                new Card
                {
                    Key = "mod_settings_card_city", Icon = "houses", Items = new[]
                    {
                        Number("City_Max_Zones_Text", 100, 0, 99999, 10, "mod_settings_unit_zones", "mod_settings_unlimited"),
                        Switch("wilderness_toggle", true),
                        Switch("wilderness_jungle_developed_toggle", true),
                    }
                },
                new Card
                {
                    Key = "mod_settings_card_cost", Icon = "cash_coins", Items = new[]
                    {
                        Number("Settlement_Base_Gold_Text", 200, 50, 100000, 50, "mod_settings_unit_gold"),
                        Number("Settlement_Per_City_Gold_Text", 25, 0, 100000, 5, "mod_settings_unit_gold"),
                        Number("Settlement_Reserve_Gold_Text", 200, 0, 100000, 50, "mod_settings_unit_gold"),
                        Number("Settlement_Wood_Text", 20, 1, 100000, 5),
                        Number("Settlement_Stone_Text", 10, 1, 100000, 5),
                    }
                },
                new Card
                {
                    Key = "mod_settings_card_migrants", Icon = "people", Items = new[]
                    {
                        Number("Settlement_Min_Households_Text", 10, 10, 1000, 5, "mod_settings_unit_households"),
                        Number("Settlement_Target_Households_Text", 20, 10, 1000, 5, "mod_settings_unit_households"),
                        Number("Settlement_Retain_Households_Text", 30, 30, 1000, 5, "mod_settings_unit_households"),
                        Number("Settlement_Migration_Percent_Text", 25, 1, 25, 1, "mod_settings_unit_percent"),
                    }
                },
                new Card
                {
                    Key = "mod_settings_card_timing", Icon = "calendar", Items = new[]
                    {
                        Number("Settlement_Food_Years_Text", 2, 1, 20, 1, "mod_settings_unit_years"),
                        Number("Settlement_Preparation_Months_Text", 6, 1, 120, 1, "mod_settings_unit_months"),
                        Number("Settlement_Cooldown_Months_Text", 36, 1, 1200, 6, "mod_settings_unit_months"),
                    }
                },
            }
        },
        // 终端模式(手机网页接着管一国，见 TerminalHost)；配对码、各席位领哪位君主在终端窗口里(左栏按钮)
        new()
        {
            Key = "mod_settings_cat_terminal", Icon = "envoy",
            Cards = new[]
            {
                new Card
                {
                    Key = "mod_settings_card_terminal", Icon = "envoy", Items = new[]
                    {
                        Switch("terminal_mode_toggle", false),
                        Switch(EmpireCraft.Scripts.Terminal.LightweightHostMode.SettingId, false),
                        Switch(EmpireCraft.Scripts.Terminal.CoreHost.SettingId, false),
                        Number("Terminal_Speed_Text", 10, 1, 100, 5, "mod_settings_unit_percent"),
                        Number("Terminal_Port_Text", 8765, 1024, 65535, 1),
                        Number("Terminal_Max_Seats_Text", 8, 1, 16, 1),
                        // 联机大厅(房间名、另填的大厅地址在终端窗口里填)
                        Switch("terminal_lobby_toggle", false),
                        Switch("terminal_open_mode_toggle", false),
                        Switch("terminal_open_board_toggle", true),
                        Switch("terminal_room_open_toggle", false),
                    }
                },
            }
        },
    };

    // 别的窗口改文字项(终端窗口填外网地址)
    public static void SetText(string id, string text)
    {
        ModConfigItem item = Item(id);
        if (item == null) return;
        item.SetValue(text ?? "");
        Save();
    }

    // 别的窗口改开关项(终端窗口开关终端模式)：当场调回调并存盘
    public static void SetSwitch(string id, bool on)
    {
        ModConfigItem item = Item(id);
        if (item == null) return;
        item.SetValue(on);
        Save();
    }

    private int _category;
    // 恢复默认要点两下：第一下按钮变成"再点一次确认"
    private bool _confirmReset;
    // 搜设置：按名字与说明在全部分类里找
    private string _search = "";
    // 这次画的分类：固定的五类，加上没排进分类的设置项归成的"其他"(有才加)
    private readonly List<Category> _categories = new();

    // 加载器的「设置」按钮走这里(见 ModSettingsPatch)；窗口没建好时返回 false，交回加载器自己的窗口
    public static bool Open()
    {
        if (Instance == null || ModClass.modConfig == null) return false;
        ScrollWindow.showWindow(WindowId);
        return true;
    }

    protected override void OnOpen()
    {
        _relayShown = null;
        _reorder = false;
        _confirmReset = false;
        _search = "";
        if (!_toScribe) return;
        _toScribe = false;
        Prepare();
        _category = _categories.FindIndex(category => category.Key == ScribeCategory);
    }

    // 以后 default_config.json 新加了设置项却没排进上面的分类，也不能看不到：开关、整数两类归进"其他"，没有默认值可恢复
    private void Prepare()
    {
        _categories.Clear();
        // 主页排第一(打开设置先到这里)：模组简介、赞赏码
        _categories.Add(new Category
        {
            Key = HomeCategory, Icon = "palace", Cards = Array.Empty<Card>()
        });
        _categories.AddRange(Categories);
        // 史官：不是加载器里的设置项，自成一页(见 .Scribe)
        _categories.Add(new Category { Key = ScribeCategory, Icon = "brush", Cards = Array.Empty<Card>() });
        var known = new HashSet<string>(Categories.SelectMany(category => category.Cards)
            .SelectMany(card => card.Items).Select(setting => setting.Id));
        var others = new List<Setting>();
        foreach (ModConfigItem item in ConfigItems())
        {
            if (item == null || known.Contains(item.Id)) continue;
            if (item.Type == ConfigItemType.SWITCH)
                others.Add(new Setting { Id = item.Id, Kind = Kind.Switch, HasDefault = false });
            else if (item.Type == ConfigItemType.TEXT && int.TryParse(item.TextVal, out _))
                others.Add(new Setting { Id = item.Id, Kind = Kind.Number, Min = 0, Max = 999999, Step = 1, HasDefault = false });
        }
        if (others.Count > 0)
            _categories.Add(new Category
            {
                Key = "mod_settings_cat_other", Icon = "list",
                Cards = new[] { new Card { Key = "mod_settings_card_other", Icon = "list", Items = others.ToArray() } }
            });
        _category = Mathf.Clamp(_category, 0, _categories.Count - 1);
    }

    private Category Current => _categories[_category];

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Prepare();
        var foot = new List<(Sprite, string, UnityEngine.Events.UnityAction, string)>();
        if (_search.Length == 0 && Present(Current).Any(setting => setting.HasDefault))
            foot.Add((null, LM.Get(_confirmReset ? "mod_settings_reset_confirm" : "mod_settings_reset"), ResetCategory, null));
        foot.Add((ShellArt.Icon("envoy"), LM.Get("terminal_open"), () => ScrollWindow.showWindow(nameof(TerminalWindow)), null));
        if (EmpireCraft.Scripts.Diagnostics.EmpireCraftUpdateService.Supported)
            foot.Add((ShellArt.Icon("edict"), LM.Get("online_update_button"), () => ScrollWindow.showWindow(nameof(OnlineUpdateWindow)), null));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("governance"), Nation = ShellArt.DefaultNation, Name = LM.Get("mod_settings_button"),
            Line = ModClass._declare?.Version ?? "", Title = LM.Get("mod_settings_rail_title"), Facts = LM.Get("mod_settings_hint"), Foot = foot
        }, _search.Length > 0 ? null : Current.Key, _categories.Select((category, index) => new RailNavItem
        {
            Id = category.Key, Label = LM.Get(category.Key), Icon = ShellArt.Icon(category.Icon), Open = () => Select(index),
            Count = category.Key is HomeCategory or ScribeCategory ? null : Present(category).Count().ToString()
        }));
    }

    private void Select(int index)
    {
        _category = index;
        _confirmReset = false;
        _search = "";
        Refresh();
    }

    // ───────── 右边 ─────────
    private const string TerminalCategory = "mod_settings_cat_terminal", DisplayCategory = "mod_settings_cat_display", HomeCategory = "mod_settings_cat_home";
    private const float RowHeight = 50f, RowGap = 5f;

    protected override void DrawPage(Pane page)
    {
        List<Setting> shown = _search.Length > 0 ? Found() : Present(Current).ToList();
        string enabled = EnabledChip(shown);
        float top = enabled == null ? RealmShell.Head(page, Array.Empty<(string, bool, UnityEngine.Events.UnityAction)>())
            : RealmShell.Head(page, Array.Empty<(string, bool, UnityEngine.Events.UnityAction)>(), ("token", enabled, ShellColors.Text, null));
        page.Search(0f, 0f, 220f, _search, LM.Get("mod_settings_search"), text =>
        {
            _search = text;
            _confirmReset = false;
            Refresh();
        });
        Pane body = page.Sub(0f, top, page.W, page.H - top, "Body");
        if (_search.Length > 0)
        {
            DrawFound(body, shown);
            return;
        }
        if (Current.Key == HomeCategory)
        {
            DrawHome(body);
            return;
        }
        if (Current.Key == ScribeCategory)
        {
            DrawScribe(body);
            return;
        }
        if (shown.Count == 0)
        {
            body.Style(ShellStyle.Card).Empty("list", LM.Get("mod_settings_empty"));
            return;
        }
        DrawCards(body);
    }

    private List<Setting> Found() => _categories.SelectMany(Present).Where(setting =>
        LM.Get(setting.Id).IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0 ||
        (Detail(setting)?.IndexOf(_search, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0).ToList();

    private void DrawFound(Pane body, List<Setting> found)
    {
        Pane card = body.Card(0f, 0f, body.W, body.H, _search, "list", found.Count.ToString());
        if (found.Count == 0)
        {
            card.Empty("list", LM.Get("mod_settings_search_none"));
            return;
        }
        float width = (card.W - 14f - RowGap) / 2f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (found.Count + 1) / 2 * (RowHeight + RowGap) - RowGap);
        for (int i = 0; i < found.Count; i++) DrawSetting(list, found[i], i % 2 * (width + RowGap), i / 2 * (RowHeight + RowGap), width);
    }

    // 分组卡两栏，下一张总接在矮的那栏；剩下的空处摆图或扫码卡
    private void DrawCards(Pane body)
    {
        const float gap = 8f;
        float width = (body.W - gap) / 2f;
        var tall = new float[2];
        bool terminal = Current.Key == TerminalCategory;
        foreach (Card card in Current.Cards)
        {
            List<Setting> items = card.Items.Where(setting => Item(setting.Id) != null).ToList();
            if (items.Count == 0) continue;
            int column = terminal || tall[0] <= tall[1] ? 0 : 1;
            float height = 54f + items.Count * (RowHeight + RowGap) - RowGap + 2f;
            // 没排进分类的设置多得摆不下时才滚
            float room = Mathf.Min(height, body.H - tall[column]);
            Pane inner = body.Card(column * (width + gap), tall[column], width, room, LM.Get(card.Key), card.Icon, EnabledChip(items));
            Pane list = room < height ? inner.Scroll(0f, 0f, inner.W, inner.H, items.Count * (RowHeight + RowGap)) : inner;
            for (int i = 0; i < items.Count; i++) DrawSetting(list, items[i], 0f, i * (RowHeight + RowGap), list.W);
            tall[column] += room + gap;
        }
        if (terminal) TerminalConnectCard.Draw(body, width + gap, 0f, width, Mathf.Min(620f, body.H), Refresh);
        if (Current.Key != DisplayCategory || World.world?.kingdoms == null) return;
        int low = tall[0] <= tall[1] ? 0 : 1;
        float left = body.H - tall[low];
        if (left < 160f) return;
        Pane map = body.Card(low * (width + gap), tall[low], width, left, LM.Get("mod_settings_preview"), "title");
        ShellMap.Realms(map, 0f, 0f, map.W, map.H, "mod_settings", Array.Empty<Kingdom>(), "", kingdom => kingdom.GetKingdomFullName(), null);
    }

    // 主页：简介与致谢在左，赞赏码(微信，图在 GameResources/ui/DonateWeChat.png)在右
    private static void DrawHome(Pane body)
    {
        const float side = 330f, gap = 8f;
        float width = body.W - side - gap;
        string intro = LM.Get("mod_settings_home_intro"), thanks = LM.Get("mod_settings_thanks");
        float tall = Mathf.Min(body.H - 200f, ShellText.HeightOf(intro, width - 36f) + 60f);
        Pane about = body.Card(0f, 0f, width, tall, LM.Get("mod_settings_card_about"), "palace");
        about.Scroll(0f, 0f, about.W, about.H, ShellText.HeightOf(intro, width - 36f)).Paragraph(0f, 0f, width - 36f, intro);
        Pane praise = body.Card(0f, tall + gap, width, body.H - tall - gap, LM.Get("mod_settings_card_thanks"), "people");
        praise.Scroll(0f, 0f, praise.W, praise.H, ShellText.HeightOf(thanks, width - 36f)).Paragraph(0f, 0f, width - 36f, thanks);
        Pane support = body.Card(width + gap, 0f, side, body.H, LM.Get("mod_settings_card_support"), "cash_coins", null, true);
        support.Paragraph(0f, 2f, support.W, LM.Get("mod_settings_support_label"), ShellColors.Gold);
        Sprite code = SpriteTextureLoader.getSprite("ui/DonateWeChat");
        float at = 32f;
        if (code != null)
        {
            float height = Mathf.Min(420f, support.W * code.rect.height / Mathf.Max(1f, code.rect.width));
            support.Picture(code, 0f, at, support.W, height);
            at += height + 10f;
        }
        string note = LM.Get("mod_settings_support_text");
        support.Scroll(0f, at, support.W, support.H - at, ShellText.HeightOf(note, support.W - 14f, 14f)).Paragraph(0f, 0f, support.W - 14f, note, ShellColors.Muted, 14f);
    }

    // 配对码、端口状态变了(见 TerminalHost.NotifyWindows)：正开着终端这一类就重画
    public static void RefreshTerminalPage()
    {
        if (Instance == null || !Instance.gameObject.activeInHierarchy || Instance._categories.Count == 0) return;
        if (Instance._search.Length == 0 && Instance.Current.Key == TerminalCategory) Instance.Refresh();
    }

    private static string Detail(Setting setting)
    {
        string key = setting.Id + " Description";
        return LM.Has(key) ? LM.Get(key) : null;
    }

    // 图标照设置的内容挑；没列的用所在分类的
    private static readonly Dictionary<string, string> Icons = new()
    {
        ["pure_map_toggle"] = "people", ["smooth_borders_toggle"] = "title", ["Map_Style_Text"] = "calligraphy", ["map_relief_toggle"] = "peaks", ["night_effect_toggle"] = "bulb", ["map_desk_toggle"] = "edict", ["city_marker_toggle"] = "city", ["City_Marker_Size_Text"] = "city", ["Corps_Plate_Size_Text"] = "swords", ["real_portrait_toggle"] = "people", ["Interface_Layout_Text"] = "tablet", ["performance_stable_framerate_toggle"] = "calendar",
        ["performance_high_population_toggle"] = "houses", ["performance_adaptive_throughput_toggle"] = "locomotive",
        ["performance_hidden_visuals_toggle"] = "sun", ["performance_nameplate_overlap_toggle"] = "tablet", ["performance_diagnostics_toggle"] = "book",
        ["save_freeze_toggle_Text"] = "lock", ["realm_name_rules_toggle"] = "calligraphy", ["multi_capital_toggle"] = "palace",
        ["kingdom_institution_reforms_toggle"] = "governance", ["hre_dissolution_toggle"] = "broken_chain", ["Feudal_Union_Realm_Limit_Text"] = "crown",
        ["Same_Culture_Empire_Limit_Text"] = "banners", ["Title_Freeze_Toggle"] = "lock", ["Title_Been_Destroy_Text"] = "calendar",
        ["Title_Max_Cities_Text"] = "city", ["Title_Share_Limit_Text"] = "chain", ["Core_Share_Limit_Text"] = "title", ["Tianxia_Share_Limit_Text"] = "sun",
        ["war_end_year_Text"] = "whiteflag", ["Warlord_Era_Years_Text"] = "broken_chain", ["City_Max_Zones_Text"] = "title", ["wilderness_toggle"] = "peaks",
        ["wilderness_jungle_developed_toggle"] = "bamboo", ["Settlement_Base_Gold_Text"] = "cash_coins", ["Settlement_Per_City_Gold_Text"] = "money_bag",
        ["Settlement_Reserve_Gold_Text"] = "ingots", ["Settlement_Wood_Text"] = "axe", ["Settlement_Stone_Text"] = "wall",
        ["Settlement_Min_Households_Text"] = "people", ["Settlement_Target_Households_Text"] = "houses", ["Settlement_Retain_Households_Text"] = "city",
        ["Settlement_Migration_Percent_Text"] = "road_connect", ["Settlement_Food_Years_Text"] = "wheat", ["Settlement_Preparation_Months_Text"] = "brush",
        ["Settlement_Cooldown_Months_Text"] = "calendar", ["terminal_mode_toggle"] = "envoy", ["Terminal_Speed_Text"] = "locomotive",
        ["Terminal_Port_Text"] = "anchor", ["Terminal_Max_Seats_Text"] = "crown", ["terminal_lobby_toggle"] = "road_connect",
        ["terminal_open_mode_toggle"] = "swords", ["terminal_open_board_toggle"] = "tablet", ["terminal_room_open_toggle"] = "keys", [EmpireCraft.Scripts.Terminal.LightweightHostMode.SettingId] = "bulb",
        [EmpireCraft.Scripts.Terminal.CoreHost.SettingId] = "tower"
    };

    private void DrawSetting(Pane list, Setting setting, float x, float y, float width)
    {
        Pane row = list.Cell(x, y, width, RowHeight);
        string name = LM.Get(setting.Id), detail = Detail(setting);
        row.Icon(Icons.TryGetValue(setting.Id, out string icon) ? icon : "list", 10f, (RowHeight - 28f) / 2f);
        bool isSwitch = setting.Kind == Kind.Switch, isChoice = setting.Kind == Kind.Choice;
        // 选项多的一排放不下：左右翻着选
        bool isCycle = isChoice && setting.Options.Length > MaxChoices;
        float control = isSwitch ? 60f : isChoice && !isCycle ? setting.Options.Sum(key => Pane.TextWidth(LM.Get(key), 15f) + 31f) + 12f : 186f, badge = setting.Restart ? Pane.TextWidth(LM.Get("mod_settings_restart"), 13f) + 8f : 0f;
        float room = width - 48f - control - badge, wide = Mathf.Min(room, Pane.TextWidth(name) + 2f);
        row.Text(name, 48f, 0f, wide, RowHeight);
        if (badge > 0f) row.Text(LM.Get("mod_settings_restart"), 48f + wide + 8f, 0f, badge, RowHeight, ShellColors.Orange, 13f);
        row.Hit(0f, 0f, width - control, RowHeight, isSwitch ? () => SetSwitch(setting, !Item(setting.Id).BoolVal) : null, name, detail);
        if (isSwitch)
        {
            bool on = Item(setting.Id).BoolVal;
            row.Toggle(width - 54f, (RowHeight - 22f) / 2f, on, () => SetSwitch(setting, !on), name, detail);
            return;
        }
        int value = ValueOf(setting);
        if (isCycle)
        {
            float square = (RowHeight - 26f) / 2f, from = width - control + 4f;
            int last = setting.Options.Length - 1;
            row.Square(from, square, "‹", () => SetNumber(setting, value <= 0 ? last : value - 1));
            row.Text(LM.Get(setting.Options[Mathf.Clamp(value, 0, last)]), from + 28f, 0f, 118f, RowHeight, ShellColors.Gold, 15f, TextAnchor.MiddleCenter);
            row.Square(from + 148f, square, "›", () => SetNumber(setting, value >= last ? 0 : value + 1));
            return;
        }
        if (isChoice)
        {
            row.Choice(width - 10f, (RowHeight - 30f) / 2f, setting.Options.Select((key, i) =>
                (LM.Get(key), i == value, (UnityEngine.Events.UnityAction)(() => SetNumber(setting, i)))).ToArray());
            return;
        }
        float top = (RowHeight - 26f) / 2f, at = width - control + 4f;
        row.Square(at, top, "−", value > setting.Min ? () => SetNumber(setting, value - setting.Step) : null);
        row.Input(at + 29f, top - 1f, 72f, 28f, value.ToString(), null, text =>
        {
            // 输入框回车或失焦时：当场存值(随后关窗也不丢)，重画放到下一帧，不在输入框自己的事件里拆掉它
            if (!int.TryParse(text, out int typed) || typed == value) return;
            Apply(setting, typed);
            if (gameObject.activeInHierarchy) StartCoroutine(RefreshNextFrame());
        }, 8);
        row.Square(at + 104f, top, "+", value < setting.Max ? () => SetNumber(setting, value + setting.Step) : null);
        bool zero = value == 0 && !string.IsNullOrEmpty(setting.Zero);
        row.Text(zero ? LM.Get(setting.Zero) : UnitWord(setting), at + 134f, 0f, 44f, RowHeight, zero ? ShellColors.Cyan : ShellColors.Muted, 14f);
    }

    // ───────── 取值、显示 ─────────
    private static IEnumerable<Setting> Present(Category category) =>
        category.Cards.SelectMany(card => card.Items).Where(setting => Item(setting.Id) != null);

    private static Dictionary<string, ModConfigItem> ConfigGroupItems()
    {
        ModConfig config = ModClass.modConfig;
        if (config == null) return null;
        try
        {
            return config[ConfigGroup];
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    private static IEnumerable<ModConfigItem> ConfigItems() =>
        ConfigGroupItems()?.Values ?? Enumerable.Empty<ModConfigItem>();

    private static ModConfigItem Item(string id) =>
        ConfigGroupItems() is { } items && items.TryGetValue(id, out ModConfigItem item) ? item : null;

    private static int ValueOf(Setting setting) =>
        int.TryParse(Item(setting.Id)?.TextVal, out int value) ? value : setting.DefaultValue;

    // "已开 3/5"；没有开关项时为空
    private static string EnabledChip(IEnumerable<Setting> settings)
    {
        List<Setting> switches = settings.Where(setting => setting.Kind == Kind.Switch).ToList();
        if (switches.Count == 0) return null;
        return string.Format(LM.Get("mod_settings_enabled"), switches.Count(setting => Item(setting.Id).BoolVal), switches.Count);
    }

    // 输入框旁的单位字(格式里去掉数字)
    private static string UnitWord(Setting setting) =>
        string.IsNullOrEmpty(setting.Unit) ? "" : string.Format(LM.Get(setting.Unit), "").Trim();

    // ───────── 改值(当场调回调并存盘) ─────────
    private void SetSwitch(Setting setting, bool on)
    {
        ModConfigItem item = Item(setting.Id);
        if (item == null) return;
        item.SetValue(on);
        Save();
        Refresh();
    }

    private void SetNumber(Setting setting, int value)
    {
        Apply(setting, value);
        Refresh();
    }

    private static void Apply(Setting setting, int value)
    {
        ModConfigItem item = Item(setting.Id);
        if (item == null) return;
        value = Mathf.Clamp(value, setting.Min, setting.Max);
        if (item.TextVal == value.ToString()) return;
        item.SetValue(value.ToString());
        Save();
    }

    private IEnumerator RefreshNextFrame()
    {
        yield return null;
        Refresh();
    }

    private void ResetCategory()
    {
        if (!_confirmReset)
        {
            _confirmReset = true;
            Refresh();
            return;
        }
        _confirmReset = false;
        foreach (Setting setting in Present(Current).Where(setting => setting.HasDefault))
        {
            ModConfigItem item = Item(setting.Id);
            if (setting.Kind == Kind.Switch)
            {
                if (item.BoolVal != setting.DefaultOn) item.SetValue(setting.DefaultOn);
            }
            else if (item.TextVal != setting.DefaultValue.ToString())
                item.SetValue(setting.DefaultValue.ToString());
        }
        Save();
        Refresh();
    }

    private static void Save()
    {
        try
        {
            ModClass.modConfig?.Save();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][设置] 存设置失败: {exception.Message}");
        }
    }
}
