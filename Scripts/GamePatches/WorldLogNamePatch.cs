using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using HarmonyLib;
using NeoModLoader.api;

namespace EmpireCraft.Scripts.GamePatches;

// 世界提示里的国名与地图铭牌统一：原版和部分模组提示直接写 kingdom.name / empire.data.name(如"楚帝国""南越")，
// 而铭牌显示的是模组国号(如"中华苏维埃共和国""楚联合临时政府")。提示加入列表前，把与某国原始名称
// 完全相同的 special 换成该国铭牌上的名称；同名城市、多国重名时不替换，以免误改。
// 另外，现代政体的国家不再有国王、王室：原版的国王/王国提示改用现代措辞(领导人、政权)，王室家族提示不再出现。
public class WorldLogNamePatch : GamePatch
{
    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(WorldLogNamePatch)).Patch(
            AccessTools.Method(typeof(WorldLogMessageExtensions), nameof(WorldLogMessageExtensions.add)),
            prefix: new HarmonyMethod(GetType(), nameof(unify_names)));
    }

    // 原版提示 → 现代措辞(沿用原版的图标、分组和占位符，文本键为 modern_ + 原 id)
    private static readonly HashSet<string> ModernVariants = new()
    {
        "king_new", "king_left", "king_fled_capital", "king_fled_city", "king_dead", "king_killed",
        "kingdom_new", "kingdom_destroyed", "kingdom_shattered", "kingdom_fractured"
    };

    // 现代国家不再有王室，王室家族的更替不再提示
    private static readonly HashSet<string> MonarchyOnly = new()
    {
        "kingdom_royal_clan_new", "kingdom_royal_clan_changed", "kingdom_royal_clan_dead"
    };

    // 西方建国提示("即位为某某国王/皇帝")里写的是国号本名，不换成中央国铭牌上带爵号的全称(否则成了"某某 公国 国王")
    private static readonly HashSet<string> KeepShortName = new()
    {
        "become_new_kingdom_west_log", "become_new_empire_west_log"
    };

    private static bool unify_names(WorldLogMessage pMessage)
    {
        if (pMessage == null || World.world?.kingdoms == null) return true;
        try
        {
            string assetId = pMessage.asset_id;
            if (assetId != null && (ModernVariants.Contains(assetId) || MonarchyOnly.Contains(assetId)) &&
                IsModern(pMessage.kingdom_id))
            {
                if (MonarchyOnly.Contains(assetId)) return false;
                pMessage.asset_id = ModernAsset(assetId);
            }
            if (string.IsNullOrEmpty(pMessage.special1) && string.IsNullOrEmpty(pMessage.special2) &&
                string.IsNullOrEmpty(pMessage.special3)) return true;
            if (assetId != null && KeepShortName.Contains(assetId)) return true;
            Dictionary<string, string> names = SharedNames();
            Dictionary<string, string> own = OwnNames(pMessage.kingdom_id);
            pMessage.special1 = Replace(pMessage.special1, own, names);
            pMessage.special2 = Replace(pMessage.special2, own, names);
            pMessage.special3 = Replace(pMessage.special3, own, names);
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft] 世界提示国名统一失败: {exception.Message}");
        }
        return true;
    }

    private static bool IsModern(long kingdomId)
    {
        if (kingdomId <= 0) return false;
        Kingdom kingdom = World.world.kingdoms.get(kingdomId);
        return kingdom?.data != null && kingdom.GetRegime()?.type == RegimeType.Modern;
    }

    private static string ModernAsset(string id)
    {
        string modernId = "modern_" + id;
        WorldLogLibrary library = AssetManager.world_log_library;
        if (library.get(modernId) != null) return modernId;
        WorldLogAsset original = library.get(id);
        if (original == null) return id;
        library.add(new WorldLogAsset
        {
            id = modernId,
            group = original.group,
            path_icon = original.path_icon,
            color = original.color,
            text_replacer = original.text_replacer
        });
        return modernId;
    }

    // 提示本身指向的国家优先(own)，再查全图的名表
    private static string Replace(string special, Dictionary<string, string> own, Dictionary<string, string> names)
    {
        if (string.IsNullOrEmpty(special)) return special;
        if (own != null && own.TryGetValue(special, out string display)) return display;
        return names.TryGetValue(special, out display) ? display : special;
    }

    // 提示所属国家：即便与其首都同名也按国家处理(原版国家提示的第一个 special 就是国名)
    private static Dictionary<string, string> OwnNames(long messageKingdomId)
    {
        Kingdom own = messageKingdomId > 0 ? World.world.kingdoms.get(messageKingdomId) : null;
        if (own?.data == null || own.isRekt()) return null;
        string display = EmpireCraftNamePlateLibrary.GetDisplayName(own);
        if (string.IsNullOrWhiteSpace(display)) return null;
        var map = new Dictionary<string, string>();
        foreach (string raw in RawNames(own)) map[raw] = display;
        return map;
    }

    // 全图的名表留着用半个月(世界时间)：以前每来一条提示就把全图各国的铭牌名、全名、帝国名重拼一遍，
    // 三四百国时这一项占主线程 5%。国家刚改名的那半个月里，新名的提示对不上名表、照原文显示，不会改错
    private const double SharedNamesSeconds = 2.5d;
    private static Dictionary<string, string> _sharedNames;
    private static double _sharedNamesAt;
    private static MapBox _sharedNamesWorld;

    private static Dictionary<string, string> SharedNames()
    {
        double now = World.world.getCurWorldTime();
        if (_sharedNames != null && ReferenceEquals(_sharedNamesWorld, World.world) && now >= _sharedNamesAt &&
            now - _sharedNamesAt < SharedNamesSeconds) return _sharedNames;
        _sharedNames = BuildNameMap();
        _sharedNamesAt = now;
        _sharedNamesWorld = World.world;
        return _sharedNames;
    }

    // 各国的铭牌名与原始名称各留一份，平时每帧顺手重拼几国(见 NamesTick)，约 EntrySeconds(世界时间)轮完一遍；
    // 提示来时只把现成的拼成名表。以前名表过期后下一条提示当场把几百国全拼一遍，单帧几十到两百多毫秒，
    // 决议办成、帝位更替这些必写提示的事都跟着卡一下。国家本名变了的不等轮到，当场重拼
    private sealed class NameEntry
    {
        public string BaseName, Display;
        public string[] Raws;
    }

    private const double EntrySeconds = 5d, TickMilliseconds = 0.5d;
    private static readonly Dictionary<long, NameEntry> Entries = new();
    private static MapBox _entriesWorld;
    private static double _tickedAt = -1d, _entriesDue;
    private static int _entryCursor;

    private static NameEntry Refresh(Kingdom kingdom)
    {
        string display = EmpireCraftNamePlateLibrary.GetDisplayName(kingdom);
        return Entries[kingdom.id] = new NameEntry
        {
            BaseName = kingdom.data.name,
            Display = display,
            Raws = string.IsNullOrWhiteSpace(display) ? Array.Empty<string>() : new List<string>(RawNames(kingdom)).ToArray()
        };
    }

    private static void AdoptWorld()
    {
        if (ReferenceEquals(_entriesWorld, World.world)) return;
        _entriesWorld = World.world;
        Entries.Clear();
        _entryCursor = 0;
        _entriesDue = 0d;
        _tickedAt = -1d;
    }

    // 每帧(ModClass.Update)：还没来过提示、暂停着时不走
    public static void NamesTick()
    {
        if (Entries.Count == 0 || World.world?.kingdoms == null || !Config.game_loaded || Config.paused || SmoothLoader.isLoading()) return;
        AdoptWorld();
        double now = World.world.getCurWorldTime();
        List<Kingdom> kingdoms = World.world.kingdoms.list;
        double passed = _tickedAt < 0d || now < _tickedAt ? 0d : now - _tickedAt;
        _tickedAt = now;
        _entriesDue = Math.Min(kingdoms.Count, _entriesDue + kingdoms.Count * passed / EntrySeconds);
        if (_entriesDue < 1d) return;
        using var timing = FrameProfiler.Measure("提示国名·轮换");
        var watch = global::System.Diagnostics.Stopwatch.StartNew();
        while (_entriesDue >= 1d && watch.Elapsed.TotalMilliseconds < TickMilliseconds)
        {
            _entriesDue -= 1d;
            if (_entryCursor >= kingdoms.Count)
            {
                _entryCursor = 0;
                DropGone();
                if (kingdoms.Count == 0) return;
            }
            Kingdom kingdom = kingdoms[_entryCursor++];
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            try { Refresh(kingdom); }
            catch (Exception) { Entries.Remove(kingdom.id); } // 名字正拼不出来的，等提示来时再拼
        }
    }

    private static void DropGone()
    {
        List<long> gone = null;
        foreach (long id in Entries.Keys)
            if (World.world.kingdoms.get(id)?.data == null) (gone ??= new List<long>()).Add(id);
        if (gone == null) return;
        foreach (long id in gone) Entries.Remove(id);
    }

    // 原始名称 → 铭牌名称。各国若原始名称撞名(不同国家、或与城市同名)就不替换；提示所属的国家另算(见 OwnNames)
    private static Dictionary<string, string> BuildNameMap()
    {
        AdoptWorld();
        var map = new Dictionary<string, string>();
        var ambiguous = new HashSet<string>();
        foreach (Kingdom kingdom in World.world.kingdoms)
        {
            if (kingdom?.data == null || kingdom.isRekt()) continue;
            if (!Entries.TryGetValue(kingdom.id, out NameEntry entry) || entry.BaseName != kingdom.data.name) entry = Refresh(kingdom);
            string display = entry.Display;
            if (string.IsNullOrWhiteSpace(display)) continue;
            foreach (string raw in entry.Raws)
            {
                if (ambiguous.Contains(raw)) continue;
                if (map.TryGetValue(raw, out string existing) && existing != display)
                {
                    map.Remove(raw);
                    ambiguous.Add(raw);
                    continue;
                }
                map[raw] = display;
            }
        }
        if (World.world.cities != null)
            foreach (City city in World.world.cities)
                if (city?.data != null && !string.IsNullOrEmpty(city.data.name))
                    map.Remove(city.data.name);
        foreach (string key in new List<string>(map.Keys))
            if (map[key] == key) map.Remove(key);
        return map;
    }

    // 把一段文字(如战争名)里出现的这些国家的原始名称换成铭牌名称；每国只替换一次，先匹配最长的名称。
    // 单字名称只在开头出现时才换，免得误改普通字词；已经是显示名称的不重复替换
    public static string UseDisplayNames(string text, params Kingdom[] kingdoms)
    {
        if (string.IsNullOrEmpty(text) || kingdoms == null) return text;
        try
        {
            var done = new HashSet<long>();
            foreach (Kingdom kingdom in kingdoms)
            {
                if (kingdom?.data == null || kingdom.isRekt() || !done.Add(kingdom.id)) continue;
                string display = EmpireCraftNamePlateLibrary.GetDisplayName(kingdom);
                if (string.IsNullOrWhiteSpace(display) || text.Contains(display)) continue;
                var raws = new List<string>(RawNames(kingdom));
                raws.Sort((a, b) => b.Length.CompareTo(a.Length));
                foreach (string raw in raws)
                {
                    if (raw == display || !text.Contains(raw)) continue;
                    if (raw.Length < 2 && !text.StartsWith(raw, StringComparison.Ordinal)) continue;
                    int at = text.IndexOf(raw, StringComparison.Ordinal);
                    // 铭牌名本就含这个短名(核心名)，而文中这处短名紧挨着分隔、已是带了类别的全名(如"盖雷新 帝国")：不再换。
                    // 以前把其中的"盖雷新"换成此时的铭牌名"盖雷新 公国"，战争名每年(军阀时期年度扫描)、帝位每换一家就叠一层，
                    // 成了"盖雷新 公国 帝国 公国 帝国帝国扩张战争"
                    if (display.Contains(raw) && Decorated(text, at, raw.Length)) continue;
                    text = text.Substring(0, at) + display + text.Substring(at + raw.Length);
                    break;
                }
            }
        }
        catch (Exception exception)
        {
            NeoModLoader.services.LogService.LogWarning($"[EmpireCraft] 名称替换失败: {exception.Message}");
        }
        return text;
    }

    // 文中这处名字前后紧挨着名称分隔(窄空格、空格)：是"某某 帝国""The Duchy of 某某"这样带了类别的全名的一部分
    private static bool Decorated(string text, int at, int length)
    {
        static bool Separator(char c) => c == ' ' || ModClass.NARROW_SPACE.IndexOf(c) >= 0;
        return at > 0 && Separator(text[at - 1]) || at + length < text.Length && Separator(text[at + length]);
    }

    private static IEnumerable<string> RawNames(Kingdom kingdom)
    {
        var names = new HashSet<string>();
        void Add(string name)
        {
            if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
        }
        Add(kingdom.data.name);
        Add(kingdom.GetKingdomName());
        Add(kingdom.GetKingdomFullName());
        Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        if (empire?.data != null && empire.CoreKingdom == kingdom)
        {
            Add(empire.data.name);
            Add(empire.GetEmpireName());
            Add(empire.GetBaseEmpireFullName());
            Add(empire.GetEmpireFullName());
        }
        return names;
    }
}
