using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GamePatches;

// 屏幕左上角的提示(原版 HistoryHud)：用户 2026-10-27 嫌"提示太多了""看都看不过来"，问答选"只上大事""至多 5 条"。
// 只管上不上屏，所有提示照旧进世界日志窗口(原版 WorldLogMessage.add 另行写库)，能翻到。
// 用户 2026-12-31 又嫌多，分成三档、可只看选中的国家(见 WorldFeed)。每条算哪一档见 Grade：
//   · 精简(默认)：称帝、篡位、新帝即位、帝国崩溃分治这类大事，帝国、大国(帝国连同成员算，至少 MajorCities 城)彼此开战议和，国家崩解，宠儿身死；
//   · 适中：再加帝国、大国进史书的事(LogEventMessage)和它们对小国的战和，皇帝驾崩遇刺，天灾，新书问世；
//   · 全部：各国的都报，连同寻常提示(LogEventOnly)、建城、立国、结盟、法理、派系、官职这些；
//   · 只看选中的国家时，它们一律当大国看：战和、换君、立国亡国在精简档就报；战事有一方是它就算；
//   · 别的模组的提示照上；
//   · 同一种提示两秒内只上一条；屏上至多 MaxShown 条，满了新的顶掉最旧的。
public class ScreenFeedPatch : GamePatch
{
    public ModDeclare declare { get; set; }

    private const int MaxShown = 5, MajorCities = 8;
    private const float RepeatSeconds = 2f;

    public enum Level { None, Minor, History, Major }

    // 眼下正在发的模组通用提示是哪一档、关于哪国(TranslateHelper 发之前设，原版 add 同步上屏，发完复原)
    public static Level Pending = Level.None;
    public static Kingdom PendingKingdom;
    // 眼下正在发的提示说的是哪一家大族(见 GentrySystem.Herald)：屏上那条点开就是这一家
    public static long PendingClan = -1L;
    // 眼下正在发的提示说的是哪一部新书(见 LibrarySystem)：点开就读
    public static long PendingBook = -1L;
    // 眼下正在发的提示说的是哪个刚亡的帝国(见 FallenEmpireRecords.Announce)：点开是它的总论
    public static long PendingFallen = -1L;
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<WorldLogMessage, object> ClanLinks = new(), BookLinks = new(), FallenLinks = new();
    // 原版的宣战、议和提示不带国家(只有国名)：发之前在原版 WorldLog 里算好是哪一档、有没有选中的国家
    private static int? _warGrade;
    private static bool _warWatched;

    private static readonly Dictionary<string, float> LastShown = new();
    private static HashSet<string> _major;

    private static readonly HashSet<string> VanillaWars = new() { "diplomacy_war_started", "diplomacy_war_ended", "total_war_started" };
    private static readonly HashSet<string> VanillaKings = new() { "king_new", "king_dead", "king_killed", "king_left", "king_fled_capital", "king_fled_city" };
    private static readonly HashSet<string> VanillaAlways = new() { "favorite_dead", "favorite_killed", "kingdom_shattered", "kingdom_fractured" };
    private static readonly HashSet<string> VanillaMinor = new()
    {
        "city_new", "log_city_revolted", "alliance_new", "alliance_dissolved", "kingdom_new", "kingdom_destroyed",
        "kingdom_royal_clan_new", "kingdom_royal_clan_changed", "kingdom_royal_clan_dead", "city_destroyed", "auto_tester"
    };

    public void Initialize()
    {
        try
        {
            var harmony = new Harmony(nameof(ScreenFeedPatch));
            harmony.Patch(AccessTools.Method(typeof(HistoryHud), nameof(HistoryHud.newHistory)),
                prefix: new HarmonyMethod(typeof(ScreenFeedPatch), nameof(BeforeNewHistory)));
            var finalizer = new HarmonyMethod(typeof(ScreenFeedPatch), nameof(AfterWarLog));
            harmony.Patch(AccessTools.Method(typeof(WorldLog), nameof(WorldLog.logNewWar)),
                prefix: new HarmonyMethod(typeof(ScreenFeedPatch), nameof(BeforeNewWar)), finalizer: finalizer);
            harmony.Patch(AccessTools.Method(typeof(WorldLog), nameof(WorldLog.logWarEnded)),
                prefix: new HarmonyMethod(typeof(ScreenFeedPatch), nameof(BeforeWarEnded)), finalizer: finalizer);
            harmony.Patch(AccessTools.Method(typeof(WorldLog), nameof(WorldLog.logNewTotalWar)),
                prefix: new HarmonyMethod(typeof(ScreenFeedPatch), nameof(BeforeTotalWar)), finalizer: finalizer);
#if !EC_SERVER
            harmony.Patch(AccessTools.Method(typeof(WorldLogMessageExtensions), nameof(WorldLogMessageExtensions.jumpToLocation)),
                prefix: new HarmonyMethod(typeof(ScreenFeedPatch), nameof(OpenClan)));
#endif
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 屏幕提示筛选未生效: {exception.Message}");
        }
    }

#if !EC_SERVER
    // 点屏上说大族的那条提示：打开这一家，不跳地图；说新书的打开那部书，说亡国的打开那一国的总论
    public static bool OpenClan(WorldLogMessage pMessage)
    {
        if (pMessage != null && BookLinks.TryGetValue(pMessage, out object book))
        {
            EmpireCraft.Scripts.UI.Windows.CultureBooksWindow.Read((long)book);
            return false;
        }
        if (pMessage != null && FallenLinks.TryGetValue(pMessage, out object empire))
        {
            EmpireCraft.Scripts.UI.Windows.EmpireHistoryWindow.OpenSummary((long)empire);
            return false;
        }
        if (pMessage == null || !ClanLinks.TryGetValue(pMessage, out object id) ||
            EmpireCraft.Scripts.System.SpecificClanManager.Get((long)id) is not { } clan) return true;
        EmpireCraft.Scripts.UI.Windows.SpecificClanWindow.ShowClan(clan);
        return false;
    }
#endif

    public static void BeforeNewWar(Kingdom pKingdom1, Kingdom pKingdom2)
    {
        _warGrade = WarGrade(MajorRealm(pKingdom1), MajorRealm(pKingdom2));
        _warWatched = WorldFeed.Filtering && (WorldFeed.Watches(pKingdom1) || WorldFeed.Watches(pKingdom2));
    }

    public static void BeforeWarEnded(War pWar)
    {
        _warGrade = WarGrade(MajorRealm(pWar?.main_attacker), MajorRealm(pWar?.main_defender));
        _warWatched = WorldFeed.Filtering && pWar != null && (pWar.getAttackers().Any(WorldFeed.Watches) || pWar.getDefenders().Any(WorldFeed.Watches));
    }

    // 与天下为敌：自己是大国就算大事
    public static void BeforeTotalWar(Kingdom pKingdom)
    {
        bool major = MajorRealm(pKingdom);
        _warGrade = WarGrade(major, major);
        _warWatched = WorldFeed.Filtering && WorldFeed.Watches(pKingdom);
    }

    // 两边都是大国的算大事，一边是的次之
    public static int WarGrade(bool one, bool other) => one && other ? WorldFeed.Brief : one || other ? WorldFeed.Medium : WorldFeed.Full;

    public static Exception AfterWarLog(Exception __exception)
    {
        _warGrade = null;
        _warWatched = false;
        return __exception;
    }

    // 别国也听得到的事(终端的外讯只收这些，见 TerminalHost.Feed)：开战议和、换君、立国亡国、模组的大事种类(称帝、篡位、
    // 帝国崩溃这类)，以及按"不论哪国都上屏"发的大事。别国的判案、朝议、派系、官署这些内情不算
    public static bool PublicNews(WorldLogMessage message)
    {
        string id = message?.asset_id;
        if (string.IsNullOrEmpty(id)) return false;
        if (id == EmpireCraftWorldLogLibrary.empirecraft_event_log?.id) return Pending == Level.Major;
        return VanillaWars.Contains(id) || VanillaKings.Contains(id) || VanillaAlways.Contains(id) || id == "kingdom_new" ||
               id == "kingdom_destroyed" || Major().Contains(id);
    }

    // 模组自己的提示种类里算大事的
    private static HashSet<string> Major()
    {
        if (_major != null) return _major;
        _major = new HashSet<string>();
        foreach (WorldLogAsset asset in new[]
                 {
                     EmpireCraftWorldLogLibrary.history_new_emperor, EmpireCraftWorldLogLibrary.history_new_emperor_west,
                     EmpireCraftWorldLogLibrary.history_new_head_of_state,
                     EmpireCraftWorldLogLibrary.powerful_minister_controls_court_log,
                     EmpireCraftWorldLogLibrary.powerful_minister_usurpation_log,
                     EmpireCraftWorldLogLibrary.empress_dowager_installs_son_log, EmpireCraftWorldLogLibrary.restore_historcial_empire,
                     EmpireCraftWorldLogLibrary.empire_pianan, EmpireCraftWorldLogLibrary.empire_crashed,
                     EmpireCraftWorldLogLibrary.empire_division_log, EmpireCraftWorldLogLibrary.become_new_empire_log,
                     EmpireCraftWorldLogLibrary.become_new_empire_west_log, EmpireCraftWorldLogLibrary.become_new_kingdom_west_log,
                     EmpireCraftWorldLogLibrary.history_new_king_west, EmpireCraftWorldLogLibrary.minister_aqcuire_empire_log,
                     EmpireCraftWorldLogLibrary.royal_king_become_emperor_log
                 })
            if (asset?.id != null) _major.Add(asset.id);
        return _major;
    }

    private static bool IsModAsset(string id) =>
        EmpireCraftWorldLogLibrary.empirecraft_event_log?.id == id || IsModLibraryAsset(id);

    // 模组提示库里登记过的种类(按字段反射一次)
    private static HashSet<string> _modAssets;

    private static bool IsModLibraryAsset(string id)
    {
        if (_modAssets == null)
        {
            _modAssets = new HashSet<string>();
            foreach (var field in typeof(EmpireCraftWorldLogLibrary).GetFields(global::System.Reflection.BindingFlags.Public |
                                                                              global::System.Reflection.BindingFlags.Static))
                if (field.FieldType == typeof(WorldLogAsset) && field.GetValue(null) is WorldLogAsset asset && asset.id != null)
                    _modAssets.Add(asset.id);
        }
        return _modAssets.Contains(id);
    }

    // 帝国(连同成员)，或至少 MajorCities 城的大国
    private static bool MajorRealm(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return false;
        Kingdom realm = FrontSystem.Realm(kingdom) ?? kingdom;
        if (realm.IsEmpire() || kingdom.IsEmpire()) return true;
        return (realm.cities?.Count ?? 0) >= MajorCities;
    }

    // 这一条至少要开到哪一档才上屏。own = 说的是选中的国家
    private static int Grade(WorldLogMessage message, bool own)
    {
        string id = message.asset_id;
        if (string.IsNullOrEmpty(id)) return WorldFeed.Brief;
        if (id == EmpireCraftWorldLogLibrary.empirecraft_event_log?.id)
            return Pending switch
            {
                Level.Major => PendingBook >= 0 ? WorldFeed.Medium : WorldFeed.Brief,
                Level.History => own || MajorRealm(PendingKingdom ?? message.kingdom) ? WorldFeed.Medium : WorldFeed.Full,
                _ => WorldFeed.Full
            };
        if (id == "auto_tester") return WorldFeed.Never;
        if (id.StartsWith("worldlog_disaster_", StringComparison.Ordinal)) return WorldFeed.Medium;
        if (VanillaAlways.Contains(id)) return WorldFeed.Brief;
        if (VanillaWars.Contains(id)) return own ? WorldFeed.Brief : _warGrade ?? (MajorRealm(message.kingdom) ? WorldFeed.Medium : WorldFeed.Full);
        if (VanillaKings.Contains(id))
        {
            Kingdom kingdom = message.kingdom;
            return own ? WorldFeed.Brief : kingdom?.data != null && !kingdom.isRekt() && kingdom.IsEmpire() ? WorldFeed.Medium : WorldFeed.Full;
        }
        if (id is "kingdom_new" or "kingdom_destroyed") return own ? WorldFeed.Brief : WorldFeed.Full;
        if (VanillaMinor.Contains(id)) return WorldFeed.Full;
        if (IsModAsset(id)) return Major().Contains(id) ? WorldFeed.Brief : WorldFeed.Full;
        return WorldFeed.Brief;
    }

    private static bool Show(WorldLogMessage message)
    {
        if (message == null) return false;
        bool filtering = WorldFeed.Filtering;
        bool own = filtering && (VanillaWars.Contains(message.asset_id ?? "") && _warGrade != null ? _warWatched : WorldFeed.About(message, PendingKingdom));
        if (filtering) WorldFeed.Prune();
        return (!filtering || own) && Grade(message, own) <= WorldFeed.Level;
    }

    public static bool BeforeNewHistory(HistoryHud __instance, WorldLogMessage pMessage)
    {
        // 终端模式的奏报也从这里取(上不上屏都收，见 TerminalHost.Feed)
        // 编年(管理员页的世界历史，随存档，见 WorldChronicle)
        EmpireCraft.Scripts.GeneralSystems.WorldChronicle.Note(pMessage);
        EmpireCraft.Scripts.Terminal.TerminalHost.Feed(pMessage);
        try
        {
            if (!Show(pMessage)) return false;
            if (PendingClan >= 0 && !ClanLinks.TryGetValue(pMessage, out _)) ClanLinks.Add(pMessage, PendingClan);
            if (PendingBook >= 0 && !BookLinks.TryGetValue(pMessage, out _)) BookLinks.Add(pMessage, PendingBook);
            if (PendingFallen >= 0 && !FallenLinks.TryGetValue(pMessage, out _)) FallenLinks.Add(pMessage, PendingFallen);
            // 同一种提示(模组通用提示按内容)两秒内只上一条
            string key = pMessage.asset_id == EmpireCraftWorldLogLibrary.empirecraft_event_log?.id
                ? pMessage.special1 ?? ""
                : pMessage.asset_id ?? "";
            float now = Time.unscaledTime;
            if (LastShown.TryGetValue(key, out float at) && now >= at && now - at < RepeatSeconds) return false;
            if (LastShown.Count > 500) LastShown.Clear();
            LastShown[key] = now;
            // 屏上至多 MaxShown 条：新的顶掉最旧的
            while (__instance._history_items.Count >= MaxShown) __instance.makeInactive(__instance._history_items[0]);
            WorldFeed.Note(pMessage, PendingKingdom);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 屏幕提示筛选出错: {exception.Message}");
        }
        return true;
    }
}
