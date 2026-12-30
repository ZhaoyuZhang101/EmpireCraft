using EmpireCraft.Scripts.HelperFunc;
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 天下窗口(参考稿 Tasks/ui-mockups/world-window.png、world-window-chronicle.png)：原版的世界信息、世界纪事、时代、知识
// 四个窗口并成一个，各进对应的一页(改道见 WorldWindowsRedirectPatch)。
//   概况 → 舆图、生民几个数、时代八格与进度、近事
//   统计 → 世界统计按类分页
//   纪事 → 原版世界日志一行一条，按类筛、搜；点一条右边简图标出地方，可把镜头移过去、进涉及的国家
//   播报 → 屏幕提示报多少、报哪国(见 FeedPage)
//   时代 → 八格各选一个纪元，快慢、停走
//   知识 → 各类解锁进度
//   AI 诸国 → 交给 AI 执政的几国(见 AiRealmsPage)
// 数都读原版的；能改的只有时代那一页(原版时代窗口同样的几项)。图表对比、界面语言不接管，左栏底部留入口。
public class WorldAffairsWindow : ShellWindow<WorldAffairsWindow>
{
    public const string Overview = "world_overview", Stats = "world_stats", Chronicle = "world_chronicle", Ages = "world_ages_page", Knowledge = "world_knowledge", Feed = "world_feed", AiRealms = "ai_ruler_realms_page";
    private const float Side = 326f, RowH = 34f;
    private static readonly float[] Speeds = { 0.5f, 1f, 2f, 5f, 10f, 20f };
    private static readonly string[] ChronicleFilters = { "laws_filter_all", "world_log_wars", "world_log_thrones", "world_log_cities", "world_log_disasters" };
    private static readonly string[][] ChronicleGroups =
    {
        null, new[] { "wars" }, new[] { "kings", "clans", "emperors" }, new[] { "cities", "kingdoms" }, new[] { "disasters" }
    };
    private static readonly (string key, WorldStatsTabs tab)[] StatTabs =
    {
        ("world_stats_general", WorldStatsTabs.General), ("world_stats_noosphere", WorldStatsTabs.Noosphere),
        ("world_stats_deaths", WorldStatsTabs.Deaths), ("world_stats_biomes", WorldStatsTabs.Biomes)
    };

    private sealed class Entry
    {
        public WorldLogMessage Message;
        public WorldLogAsset Asset;
        public string Text, Plain;
    }

    private static string _pendingPage;
    // 世界日志从原版的库里读一次(最多两千条)：开窗口时读，翻页、筛、搜都不重读
    private static List<Entry> _log;

    private string _tab = Overview;
    private int _filter, _page, _slot = -1;
    private string _word = "";
    private int _picked;

    public static bool Open(string page)
    {
        if (World.world?.map_stats == null) return false;
        _pendingPage = page;
        ScrollWindow.showWindow(nameof(WorldAffairsWindow));
        return true;
    }

    protected override void OnOpen()
    {
        if (_pendingPage != null) _tab = _pendingPage;
        _pendingPage = null;
        _log = null;
    }

    // ───────── 取数 ─────────
    private static bool Ok(Kingdom kingdom) => kingdom != null && kingdom.isAlive() && kingdom.isCiv();

    private static List<Entry> Log()
    {
        if (_log != null) return _log;
        _log = new List<Entry>();
        try
        {
            using ListPool<WorldLogMessage> messages = db.DBGetter.getWorldLogMessages();
            foreach (WorldLogMessage message in messages)
            {
                WorldLogAsset asset = message?.getAsset();
                if (asset == null) continue;
                string id = asset.random_ids > 0 ? asset.getLocaleID(message.timestamp % asset.random_ids + 1) : asset.getLocaleID();
                string text = LocalizedTextManager.getText(id);
                asset.text_replacer?.Invoke(message, ref text);
                _log.Add(new Entry { Message = message, Asset = asset, Text = text, Plain = RichChar.Plain(text) });
            }
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 读世界日志失败: {exception.Message}");
        }
        return _log;
    }

    private static string DateOf(WorldLogMessage message) =>
        string.Format(LM.Get("world_date"), Date.getYear(message.timestamp), Date.getMonth(message.timestamp));

    private static Sprite IconOf(WorldLogAsset asset) =>
        (string.IsNullOrEmpty(asset.path_icon) ? null : SpriteTextureLoader.getSprite(asset.path_icon)) ?? ShellArt.Icon("tablet");

    private static string StatValue(StatisticsAsset asset)
    {
        try
        {
            return asset.string_action?.Invoke(asset) ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string StatValue(string id)
    {
        StatisticsAsset asset = AssetManager.statistics_library.get(id);
        return asset == null ? "" : StatValue(asset);
    }

    private static WorldAgeManager Era => World.world.era_manager;

    private static int Slots => World.world.map_stats.world_ages_slots?.Length ?? 0;

    private static string AgeName(WorldAgeAsset age) => LM.Get(age.getLocaleID());

    private static int KnowledgeShare()
    {
        int total = 0, known = 0;
        foreach (KnowledgeAsset asset in AssetManager.knowledge_library.list.Where(item => item.show_in_knowledge_window))
        {
            total += asset.countTotal();
            known += asset.countUnlockedByPlayer();
        }
        return total > 0 ? Mathf.RoundToInt(known * 100f / total) : 0;
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        var head = new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("compass"), Nation = ShellArt.DefaultNation, Name = World.world.map_stats.name,
            Rename = text =>
            {
                if (MetaRename.ApplyWorld(text)) Refresh();
            },
            Line = string.Format(LM.Get("world_year"), Date.getCurrentYear()),
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (ShellArt.Icon("list"), LM.Get("world_open_charts"), () => ScrollWindow.showWindow("chart_comparer"), null),
                (ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => WorldWindowsRedirectPatch.OpenVanilla(VanillaOf(_tab)), null)
            }
        };
        int log = Log().Count;
        Shell.DrawRail(head, _tab, new[]
        {
            new RailNavItem { Id = Overview, Label = LM.Get(Overview), Icon = ShellArt.Icon("compass"), Open = () => Go(Overview) },
            new RailNavItem { Id = Stats, Label = LM.Get(Stats), Icon = ShellArt.Icon("list"), Open = () => Go(Stats) },
            new RailNavItem { Id = Chronicle, Label = LM.Get(Chronicle), Icon = ShellArt.Icon("tablet"), Open = () => Go(Chronicle), Count = log > 0 ? log.ToString() : null },
            new RailNavItem { Id = Feed, Label = LM.Get(Feed), Icon = ShellArt.Icon("bell"), Open = () => Go(Feed) },
            new RailNavItem { Id = Ages, Label = LM.Get(Ages), Icon = ShellArt.Icon("sun"), Open = () => Go(Ages) },
            new RailNavItem { Id = Knowledge, Label = LM.Get(Knowledge), Icon = ShellArt.Icon("open_book"), Open = () => Go(Knowledge), Count = KnowledgeShare() + "%" },
            new RailNavItem { Id = AiRealms, Label = LM.Get(AiRealms), Icon = ShellArt.Icon("ai_mark"), Open = () => Go(AiRealms), Count = AiRuler.Serving > 0 ? AiRuler.Serving.ToString() : null }
        });
    }

    private static string VanillaOf(string tab) => tab switch
    {
        Chronicle or Feed => "world_history",
        Ages => "world_ages",
        Knowledge => "list_knowledge",
        _ => "world_info"
    };

    private void Go(string tab)
    {
        if (tab == _tab) return;
        _tab = tab;
        _filter = _page = 0;
        _word = "";
        RealmMiniMap.Invalidate();
        Refresh();
    }

    private (string, bool, UnityAction)[] Chips(IEnumerable<string> keys) => keys.Select((key, index) =>
        (LM.Get(key), index == _filter, (UnityAction)(() =>
        {
            _filter = index;
            _page = 0;
            Refresh();
        }))).ToArray();

    protected override void DrawPage(Pane page)
    {
        switch (_tab)
        {
            case Stats: DrawStats(page); break;
            case Chronicle: DrawChronicle(page); break;
            case Feed: FeedPage.Draw(page, Refresh); break;
            case Ages: DrawAges(page); break;
            case Knowledge: DrawKnowledge(page); break;
            case AiRealms: AiRealmsPage.Draw(page, Refresh); break;
            default: DrawOverview(page); break;
        }
    }

    // ───────── 概况 ─────────
    private void DrawOverview(Pane page)
    {
        int soldiers = 0;
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (Ok(kingdom)) soldiers += kingdom.countTotalWarriors();
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("crown", World.world.kingdoms.Count.ToString(), ShellColors.Gold, LM.Get("registry_kingdoms")),
            ("city", World.world.cities.Count.ToString(), ShellColors.Text, LM.Get("registry_cities")),
            ("swords", World.world.wars.Count.ToString(), ShellColors.Red, LM.Get("registry_wars")));
        float left = page.W - Side - 8f, tall = page.H - top;
        Pane chart = page.Card(0f, top, left, tall, LM.Get("world_map"), "compass");
        ShellMap.Cities(chart, 0f, 0f, chart.W, chart.H, "world:overview", null, LM.Get("mini_map_zoom_hint"),
            city => Ok(city.kingdom) ? ShellArt.Nation(city.kingdom) : (Color32?)null, null, null, null,
            city => $"{(Ok(city.kingdom) ? city.kingdom.GetKingdomName() : "")} · {city.GetCityName()}", CultureNav.OpenCity);

        float x = page.W - Side;
        const float ages = 132f, folk = 176f;
        Pane era = page.Card(x, top, Side, ages, LM.Get(Ages), "sun");
        DrawWheel(era, 0f, 0f, era.W, 48f, Era.getCurrentSlotIndex(), null);
        WorldAgeAsset current = Era.getCurrentAge();
        if (current != null)
        {
            era.Text(AgeName(current), 0f, 54f, era.W * 0.5f, 24f, ShellColors.Gold, 16f);
            era.Text(Era.isPaused() ? LM.Get("world_ages_paused") : string.Format(LM.Get("world_ages_left"), Era.calculateMoonsLeft()),
                era.W * 0.5f, 54f, era.W * 0.5f, 24f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            era.Bar(0f, 82f, era.W, 8f, (Mathf.Clamp01(World.world.map_stats.current_age_progress), ShellColors.Gold));
        }
        era.Hit(0f, 0f, era.W, era.H, () => Go(Ages), LM.Get(Ages), null);

        Pane people = page.Card(x, top + ages + 8f, Side, folk, LM.Get("world_folk"), "people");
        (string icon, string label, string value, Color32 color)[] facts =
        {
            ("people", LM.Get("world_stat_people"), StatValue("world_statistics_population"), ShellColors.Gold),
            ("houses", LM.Get("world_stat_houses"), StatValue("world_statistics_houses"), ShellColors.Text),
            ("helmet", LM.Get("world_stat_soldiers"), UIHelper.ShortCount(soldiers), ShellColors.Text),
            ("gourd", LM.Get("world_stat_born"), StatValue("world_statistics_creatures_born"), ShellColors.Green),
            ("axe", LM.Get("world_stat_dead"), StatValue("world_statistics_deaths_total"), ShellColors.Red),
            ("pine", LM.Get("world_stat_beasts"), StatValue("world_statistics_beasts"), ShellColors.Text)
        };
        float cell = (people.W - 12f) / 3f, high = (people.H - 6f) / 2f;
        for (int i = 0; i < facts.Length; i++)
            people.Stat(i % 3 * (cell + 6f), i / 3 * (high + 6f), cell, high, facts[i].icon, facts[i].label, facts[i].value, facts[i].color);

        float at = top + ages + folk + 16f;
        Pane news = page.Card(x, at, Side, page.H - at, LM.Get("world_news"), "tablet", LM.Get(Chronicle) + " ›");
        List<Entry> log = Log();
        if (log.Count == 0) news.Empty("tablet", LM.Get("world_log_empty"));
        int lines = Mathf.Max(0, (int)(news.H / 30f));
        for (int i = 0; i < lines && i < log.Count; i++)
        {
            Entry entry = log[i];
            news.Picture(IconOf(entry.Asset), 0f, i * 30f + 3f, 22f, 22f);
            news.Text(entry.Text, 28f, i * 30f, news.W - 28f - 64f, 28f, ShellColors.Text, 13f);
            news.Text(Date.getYear(entry.Message.timestamp).ToString(), news.W - 60f, i * 30f, 60f, 28f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        }
        news.Hit(0f, 0f, news.W, news.H, () => Go(Chronicle), LM.Get(Chronicle), null);
    }

    // 时代的格子：一格一个纪元，眼下那格描金；pick 有值时点了选中那一格
    private void DrawWheel(Pane pane, float x, float y, float width, float size, int current, Action<int> pick)
    {
        int count = Slots;
        if (count <= 0) return;
        float gap = 4f, cell = Mathf.Min(size, (width - gap * (count - 1)) / count), left = x + (width - (cell * count + gap * (count - 1))) / 2f;
        for (int i = 0; i < count; i++)
        {
            WorldAgeAsset age = Era.getAgeFromSlot(i);
            int index = i;
            Pane slot = pane.Cell(left + i * (cell + gap), y, cell, cell, i == current);
            Sprite sprite = age?.getSprite();
            if (sprite != null) slot.Picture(sprite, 4f, 4f, cell - 8f, cell - 8f, i != current && pick == null);
            if (pick != null && i == _slot) slot.Outline(0f, 0f, cell, cell, ShellColors.Text, 2f);
            if (pick != null) slot.Hit(0f, 0f, cell, cell, () => pick(index), age == null ? null : AgeName(age), age == null ? null : LM.Get(age.getDescriptionID()));
        }
    }

    // ───────── 统计 ─────────
    private void DrawStats(Pane page)
    {
        _filter = Mathf.Clamp(_filter, 0, StatTabs.Length - 1);
        WorldStatsTabs tab = StatTabs[_filter].tab;
        List<StatisticsAsset> stats = AssetManager.statistics_library.list.Where(asset => asset.is_world_statistics &&
            (asset.world_stats_tabs == tab || (asset.world_stats_tabs == WorldStatsTabs.Everything && tab == WorldStatsTabs.General))).ToList();
        (string, bool, UnityAction)[] chips = Chips(StatTabs.Select(item => item.key));
        float top = RealmShell.Head(page, chips, ("list", stats.Count.ToString(), ShellColors.Gold, LM.Get(Stats)));
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get(StatTabs[_filter].key), "list");
        const int columns = 4;
        const float high = 52f;
        int rows = Mathf.Max(1, (int)((card.H - 30f) / (high + 6f))), per = rows * columns, pages = Mathf.Max(1, (stats.Count + per - 1) / per);
        _page = Mathf.Clamp(_page, 0, pages - 1);
        float wide = (card.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < per && _page * per + i < stats.Count; i++)
        {
            StatisticsAsset asset = stats[_page * per + i];
            Pane cell = card.Cell(i % columns * (wide + 6f), i / columns * (high + 6f), wide, high);
            Sprite icon = asset.getIcon();
            if (icon != null) cell.Picture(icon, 8f, 12f, 28f, 28f);
            string name = LM.Get(asset.getLocaleID());
            cell.Text(name, 44f, 6f, wide - 50f, 18f, ShellColors.Muted, 13f);
            cell.Text(StatValue(asset), 44f, 23f, wide - 50f, 24f, ShellColors.Text, 17f);
            cell.Hit(0f, 0f, wide, high, null, name, LM.Get(asset.getDescriptionID()));
        }
        card.Pager(card.W, card.H - 26f, _page, pages, turn =>
        {
            _page = turn;
            Refresh();
        });
    }

    // ───────── 纪事 ─────────
    private void DrawChronicle(Pane page)
    {
        _filter = Mathf.Clamp(_filter, 0, ChronicleFilters.Length - 1);
        string[] groups = ChronicleGroups[_filter];
        List<Entry> log = Log().Where(entry => (groups == null || groups.Contains(entry.Asset.group)) &&
                                               (string.IsNullOrWhiteSpace(_word) || entry.Plain.NameHas(_word))).ToList();
        (string, bool, UnityAction)[] chips = Chips(ChronicleFilters);
        float top = RealmShell.Head(page, chips, ("tablet", log.Count.ToString(), ShellColors.Gold, LM.Get(Chronicle)));
        page.Search(chips.Sum(chip => Pane.TextWidth(chip.Item1, 16f) + 32f) + 6f, 0f, 170f, _word, LM.Get("world_log_search"), word =>
        {
            _word = word ?? "";
            _page = 0;
            Refresh();
        });

        float wide = page.W - Side - 8f, tall = page.H - top;
        Pane card = page.Card(0f, top, wide, tall, LM.Get(Chronicle), "tablet");
        Entry picked = null;
        if (log.Count == 0) card.Empty("tablet", LM.Get("world_log_empty"));
        else
        {
            int per = Mathf.Max(1, (int)((card.H - 30f) / (RowH + 4f))), pages = (log.Count + per - 1) / per;
            _page = Mathf.Clamp(_page, 0, pages - 1);
            _picked = Mathf.Clamp(_picked, _page * per, Mathf.Min(log.Count, (_page + 1) * per) - 1);
            picked = log[_picked];
            for (int i = 0; i < per && _page * per + i < log.Count; i++)
            {
                int index = _page * per + i;
                Entry entry = log[index];
                Pane row = card.Cell(0f, i * (RowH + 4f), card.W, RowH, index == _picked);
                row.Picture(IconOf(entry.Asset), 6f, 5f, 24f, 24f);
                row.Text(entry.Text, 38f, 0f, card.W - 38f - 96f, RowH, ShellColors.Text, 14f);
                row.Text(DateOf(entry.Message), card.W - 92f, 0f, 86f, RowH, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
                row.Hit(0f, 0f, card.W, RowH, () =>
                {
                    if (_picked == index) return;
                    _picked = index;
                    RealmMiniMap.Invalidate();
                    Refresh();
                });
            }
            card.Pager(card.W, card.H - 26f, _page, pages, turn =>
            {
                _page = turn;
                _picked = turn * per;
                RealmMiniMap.Invalidate();
                Refresh();
            });
        }

        const float map = 286f;
        float x = page.W - Side;
        Kingdom realm = picked == null ? null : RealmOf(picked);
        Vector3 spot = picked == null ? Vector3.zero : picked.Message.getLocation();
        City near = spot == Vector3.zero ? null : Nearest(spot);
        Pane chart = page.Card(x, top, Side, map, LM.Get("registry_where"), "title", near != null ? near.GetCityName() : realm?.GetKingdomName());
        ShellMap.Cities(chart, 0f, 0f, chart.W, chart.H, $"world:log:{picked?.Message.timestamp ?? 0}:{_picked}", realm == null ? null : new[] { realm },
            LM.Get("mini_map_zoom_hint"), city => !Ok(city.kingdom) ? (Color32?)null : realm == null ? ShellMap.Tone(city.kingdom, false)
                : city.kingdom == realm ? ShellMap.Tone(realm, true) : RealmMiniMap.Mix(ShellMap.Tone(city.kingdom, false), RealmMiniMap.QuietColor, 0.6f),
            // 有准地点的圈出那座城，没有的圈出那一国
            null, city => near != null ? city == near : realm != null && city.kingdom == realm, null, city => $"{(Ok(city.kingdom) ? city.kingdom.GetKingdomName() : "")} · {city.GetCityName()}", CultureNav.OpenCity);

        Pane info = page.Card(x, top + map + 8f, Side, tall - map - 8f, picked == null ? LM.Get(Chronicle) : DateOf(picked.Message), "tablet", null, true);
        if (picked == null)
        {
            info.Empty("tablet", LM.Get("world_log_empty"));
            return;
        }
        const float button = 34f;
        float half = (info.W - 6f) / 2f, body = info.H - button - 8f;
        info.Text(picked.Text, 0f, 0f, info.W, Mathf.Min(body, 64f), ShellColors.Text, 15f, TextAnchor.UpperLeft, true);
        if (realm != null && body > 100f)
        {
            info.Flag(realm, 0f, 70f, 54f);
            info.Text(realm.GetKingdomName(), 62f, 70f, info.W - 62f, 32f, ShellColors.Gold, 15f);
        }
        WorldLogMessage message = picked.Message;
        bool placed = message.hasLocation() || message.hasFollowLocation();
        // 没记地点的跳到那一国的都城
        City seat = placed || realm == null ? null : realm.capital ?? realm.cities.FirstOrDefault();
        info.Button(LM.Get("world_log_locate"), 0f, info.H - button, half, button, () =>
        {
            ScrollWindow.hideAllEvent();
            if (seat != null) WorldLog.locationJump(seat.city_center);
            else message.jumpToLocation();
        }, false, placed || seat != null);
        Kingdom target = realm;
        info.Button(LM.Get("world_log_realm"), half + 6f, info.H - button, half, button, () => KingdomOverviewWindow.Open(target), true, target != null);
    }

    // 这条说的是哪一国：日志记了的照日志，没记的(旧档里模组的事都没记)照编年，再不行看话里提到了谁(名字两个字以上的，取最长的)
    private static Kingdom RealmOf(Entry entry)
    {
        if (Ok(entry.Message.kingdom)) return entry.Message.kingdom;
        Kingdom known = World.world.kingdoms.get(WorldChronicle.RealmOf(Terminal.TerminalIntel.Strip(entry.Text)?.Trim(), entry.Message.timestamp));
        if (Ok(known)) return known;
        Kingdom named = null;
        int longest = 1;
        foreach (Kingdom kingdom in World.world.kingdoms.list)
        {
            string name = Ok(kingdom) ? kingdom.GetKingdomName() : null;
            if (string.IsNullOrEmpty(name) || name.Length <= longest || entry.Plain.IndexOf(name, StringComparison.Ordinal) < 0) continue;
            (longest, named) = (name.Length, kingdom);
        }
        return named;
    }

    private static City Nearest(Vector3 spot)
    {
        City best = null;
        float least = float.MaxValue;
        foreach (City city in World.world.cities)
        {
            if (city == null || !city.isAlive()) continue;
            float gap = ((Vector2)city.city_center - (Vector2)spot).sqrMagnitude;
            if (gap >= least) continue;
            least = gap;
            best = city;
        }
        return best;
    }

    // ───────── 时代 ─────────
    private void DrawAges(Pane page)
    {
        int count = Slots, current = Era.getCurrentSlotIndex();
        if (_slot < 0 || _slot >= count) _slot = current;
        float speed = World.world.map_stats.world_ages_speed_multiplier;
        (string, bool, UnityAction)[] chips = Speeds.Select(value => ($"×{value:0.#}", Mathf.Approximately(speed, value), (UnityAction)(() =>
        {
            Era.setAgesSpeedMultiplier(value);
            Refresh();
        }))).ToArray();
        WorldAgeAsset now = Era.getCurrentAge();
        float top = RealmShell.Head(page, chips, ("sun", now == null ? "" : AgeName(now), ShellColors.Gold, LM.Get(Ages)));
        float wide = page.W - Side - 8f, tall = page.H - top;
        const float wheel = 132f;
        Pane slots = page.Card(0f, top, wide, wheel, LM.Get("world_ages_cycle"), "sun",
            Era.isPaused() ? LM.Get("world_ages_paused") : string.Format(LM.Get("world_ages_left"), Era.calculateMoonsLeft()));
        DrawWheel(slots, 0f, 0f, slots.W, 72f, current, index =>
        {
            _slot = index;
            Refresh();
        });
        slots.Bar(0f, slots.H - 10f, slots.W, 8f, (Mathf.Clamp01(World.world.map_stats.current_age_progress), ShellColors.Gold));

        WorldAgeAsset chosen = count > 0 ? Era.getAgeFromSlot(_slot) : null;
        Pane pool = page.Card(0f, top + wheel + 8f, wide, tall - wheel - 8f, string.Format(LM.Get("world_ages_pick"), _slot + 1), "calendar");
        List<WorldAgeAsset> all = AssetManager.era_library.list.Where(age => age.id != "age_unknown").ToList();
        const int columns = 5;
        const float high = 92f;
        float cell = (pool.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < all.Count; i++)
        {
            WorldAgeAsset age = all[i];
            bool on = chosen != null && chosen.id == age.id;
            float y = i / columns * (high + 6f);
            if (y + high > pool.H) break;
            Pane tile = pool.Cell(i % columns * (cell + 6f), y, cell, high, on);
            Sprite sprite = age.getSprite();
            if (sprite != null) tile.Picture(sprite, (cell - 48f) / 2f, 6f, 48f, 48f, !on);
            tile.Text(AgeName(age), 2f, 58f, cell - 4f, 28f, on ? ShellColors.Gold : ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            tile.Hit(0f, 0f, cell, high, () =>
            {
                if (count <= 0) return;
                Era.setAgeToSlot(age, _slot);
                Refresh();
            }, AgeName(age), LM.Get(age.getDescriptionID()));
        }

        Pane info = page.Card(page.W - Side, top, Side, tall, chosen == null ? LM.Get(Ages) : AgeName(chosen), "sun", null, true);
        if (chosen == null)
        {
            info.Empty("sun", LM.Get("label_none"));
            return;
        }
        Sprite picture = chosen.getSprite();
        if (picture != null) info.Picture(picture, 0f, 0f, 64f, 64f);
        info.Text(string.Format(LM.Get("world_ages_slot"), _slot + 1), 76f, 6f, info.W - 76f, 26f, ShellColors.Gold, 17f);
        info.Text(_slot == current ? LM.Get("world_ages_now") : "", 76f, 34f, info.W - 76f, 22f, ShellColors.Green, 14f);
        const float button = 34f;
        Pane text = info.Cell(0f, 74f, info.W, info.H - 74f - button * 2f - 14f);
        string tell = LM.Get(chosen.getDescriptionID());
        text.Text(tell, 10f, 8f, text.W - 20f, text.H - 16f, ShellColors.Text, 15f, TextAnchor.UpperLeft, true);
        int slot = _slot;
        info.Button(LM.Get("world_ages_start"), 0f, info.H - button * 2f - 6f, info.W, button, () =>
        {
            Era.setCurrentSlotIndex(slot, 0.01f);
            Refresh();
        }, false, slot != current);
        bool paused = Era.isPaused();
        info.Button(LM.Get(paused ? "world_ages_resume" : "world_ages_pause"), 0f, info.H - button, info.W, button, () =>
        {
            Era.togglePlay(paused);
            Refresh();
        }, !paused);
    }

    // ───────── 知识 ─────────
    private void DrawKnowledge(Pane page)
    {
        List<KnowledgeAsset> all = AssetManager.knowledge_library.list.Where(asset => asset.show_in_knowledge_window).ToList();
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(), ("open_book", KnowledgeShare() + "%", ShellColors.Gold, LM.Get(Knowledge)));
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get(Knowledge), "open_book");
        const int columns = 3;
        const float high = 60f;
        int rows = Mathf.Max(1, (int)((card.H - 30f) / (high + 6f))), per = rows * columns, pages = Mathf.Max(1, (all.Count + per - 1) / per);
        _page = Mathf.Clamp(_page, 0, pages - 1);
        float wide = (card.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < per && _page * per + i < all.Count; i++)
        {
            KnowledgeAsset asset = all[_page * per + i];
            int total = Mathf.Max(0, asset.countTotal()), known = Mathf.Clamp(asset.countUnlockedByPlayer(), 0, total);
            Pane cell = card.Cell(i % columns * (wide + 6f), i / columns * (high + 6f), wide, high, total > 0 && known >= total);
            Sprite icon = asset.getIcon();
            if (icon != null) cell.Picture(icon, 8f, 12f, 36f, 36f);
            string name = LM.Get(asset.getLocaleID());
            cell.Text(name, 52f, 6f, wide - 52f - 84f, 24f, ShellColors.Text, 15f);
            cell.Text($"{known} / {total}", wide - 88f, 6f, 80f, 24f, known >= total ? ShellColors.Gold : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            cell.Bar(52f, 38f, wide - 60f, 8f, (total > 0 ? (float)known / total : 0f, ShellColors.Gold));
            cell.Hit(0f, 0f, wide, high, () => asset.click_icon_action?.Invoke(asset), name, LM.Get("world_knowledge_tip"));
        }
        card.Pager(card.W, card.H - 26f, _page, pages, turn =>
        {
            _page = turn;
            Refresh();
        });
    }
}
