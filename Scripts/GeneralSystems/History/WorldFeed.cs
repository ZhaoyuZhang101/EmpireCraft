using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Terminal;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 只看哪几国(随存档)
[Serializable]
public sealed class FeedWatch
{
    public long id;
    // 国名：亡国之后还认得出说它的话
    public string name = "";
    // 亡国的时刻，-1 = 还在
    public double gone = -1d;
}

[Serializable]
public sealed class WorldFeedData
{
    public bool only;
    public List<FeedWatch> realms = new();
}

// 世界播报(用户 2026-12-31"世界播报可以减少点，或者玩家可以选择只播报特定的国家")：屏幕左上角的提示报多少、报哪国。
// 哪条算哪一档见 ScreenFeedPatch.Grade，页面见 FeedPage。只管上不上屏，世界日志、编年、终端照收。
//   · 档位是玩家的习惯，记在本机；只看哪几国随存档；
//   · 选了帝国的本国，成员国的事也算它的；选的是成员国就只看这一国；
//   · 亡国的过一年移出名单(亡国那几条还报得出来)，名单空了照旧报天下。
public static class WorldFeed
{
    public const int Brief = 0, Medium = 1, Full = 2, Never = 3;
    private const int RecentCap = 60;
    private const float GoneYears = 1f;
    private const string LevelKey = "EmpireCraft.WorldFeed.Level";

    public sealed class Line
    {
        public double At;
        public string Text;
        public WorldLogAsset Asset;
        public long Kingdom;
    }

    private static WorldFeedData _data = new();
    private static readonly List<Line> Shown = new();
    private static int _level = -1;

    // 上过屏的，新的在后(不存档)
    public static IReadOnlyList<Line> Recent => Shown;
    public static int ThisYear { get; private set; }
    private static int _year = int.MinValue;

    public static int Level
    {
        get
        {
#if !EC_SERVER
            if (_level < 0) _level = Mathf.Clamp(PlayerPrefs.GetInt(LevelKey, Brief), Brief, Full);
#endif
            return _level < 0 ? Brief : _level;
        }
        set
        {
            _level = Mathf.Clamp(value, Brief, Full);
#if !EC_SERVER
            PlayerPrefs.SetInt(LevelKey, _level);
            PlayerPrefs.Save();
#endif
        }
    }

    public static bool Only
    {
        get => _data.only;
        set => _data.only = value;
    }

    // 眼下真在按国家筛：名单空着照报天下
    public static bool Filtering => _data.only && _data.realms.Count > 0;

    public static void ResetWorldState()
    {
        _data = new WorldFeedData();
        Shown.Clear();
        _year = int.MinValue;
        ThisYear = 0;
    }

    public static WorldFeedData Save() => _data;

    public static void Load(WorldFeedData saved)
    {
        ResetWorldState();
        if (saved == null) return;
        _data = saved;
        _data.realms ??= new List<FeedWatch>();
        _data.realms.RemoveAll(watch => watch == null);
    }

    // ───────── 名单 ─────────
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    public static List<Kingdom> Watched()
    {
        var found = new List<Kingdom>();
        foreach (FeedWatch watch in _data.realms)
            if (World.world.kingdoms.get(watch.id) is { } kingdom && Alive(kingdom)) found.Add(kingdom);
        return found;
    }

    // 点一下选上，再点取消。选上头一国就转成只看选中的，取消到一国不剩就回到天下
    public static void Toggle(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return;
        if (_data.realms.RemoveAll(watch => watch.id == kingdom.id) == 0)
        {
            _data.realms.Add(new FeedWatch { id = kingdom.id, name = kingdom.GetKingdomName() ?? "" });
            _data.only = true;
        }
        else if (Watched().Count == 0) Clear();
    }

    public static void Clear()
    {
        _data.realms.Clear();
        _data.only = false;
    }

    private static bool Listed(long id)
    {
        foreach (FeedWatch watch in _data.realms)
            if (watch.id == id) return true;
        return false;
    }

    public static bool Watches(Kingdom kingdom) =>
        kingdom != null && (Listed(kingdom.id) || kingdom.data != null && FrontSystem.Realm(kingdom) is { } realm && Listed(realm.id));

    // 这条说的是不是选中的国家：记的国家是它，或没记国家、事情出在它境内，或话里提到了它(别国割地给它也算)
    public static bool About(WorldLogMessage message, Kingdom pending)
    {
        Kingdom kingdom = pending ?? message.kingdom;
        if (Watches(kingdom) || message.kingdom_id >= 0 && Listed(message.kingdom_id)) return true;
        if (kingdom == null && message.location is { x: >= 0f, y: >= 0f } at && World.world.GetTile((int)at.x, (int)at.y)?.zone?.city?.kingdom is { } host && Watches(host)) return true;
        string text = null;
        foreach (FeedWatch watch in _data.realms)
        {
            Kingdom realm = World.world.kingdoms.get(watch.id);
            if (Alive(realm)) watch.name = realm.GetKingdomName() ?? watch.name;
            text ??= TerminalIntel.Strip(message.GetEmpireHistoryFormatedText()) ?? "";
            if (Mentions(text, watch.name) || Alive(realm) && (Mentions(text, realm.name) || Mentions(text, realm.GetEmpire()?.GetEmpireName()))) return true;
        }
        return false;
    }

    // 话里提到了这个名字：一个字的名字不认(太容易撞)；拼音文字要整个词对上("Han"不算在"Hannover"里)
    public static bool Mentions(string text, string name)
    {
        if (string.IsNullOrEmpty(text) || name == null || name.Length < 2) return false;
        for (int at = text.IndexOf(name, StringComparison.Ordinal); at >= 0; at = text.IndexOf(name, at + 1, StringComparison.Ordinal))
        {
            int end = at + name.Length;
            if ((at == 0 || !Joined(text[at - 1], name[0])) && (end >= text.Length || !Joined(name[name.Length - 1], text[end]))) return true;
        }
        return false;
    }

    // 两个字母连着写的是同一个词(汉字、韩文不分词，不算)
    private static bool Joined(char left, char right) => Spelled(left) && Spelled(right);

    private static bool Spelled(char letter) => letter < 0x1100 && char.IsLetter(letter);

    // 亡国的记下时刻，过一年移出
    public static void Prune()
    {
        if (_data.realms.Count == 0) return;
        double now = World.world.getCurWorldTime();
        for (int i = _data.realms.Count - 1; i >= 0; i--)
        {
            FeedWatch watch = _data.realms[i];
            if (Alive(World.world.kingdoms.get(watch.id))) watch.gone = -1d;
            else if (watch.gone < 0d) watch.gone = now;
            else if (Date.getYearsSince(watch.gone) >= GoneYears) _data.realms.RemoveAt(i);
        }
        if (_data.realms.Count == 0) _data.only = false;
    }

    // ───────── 近来上过屏的 ─────────
    public static void Note(WorldLogMessage message, Kingdom about)
    {
        int year = Date.getCurrentYear();
        if (year != _year) (_year, ThisYear) = (year, 0);
        ThisYear++;
        Shown.Add(new Line
        {
            At = World.world.getCurWorldTime(), Text = message.GetEmpireHistoryFormatedText(), Asset = message.getAsset(),
            Kingdom = (about ?? message.kingdom)?.id ?? message.kingdom_id
        });
        if (Shown.Count > RecentCap) Shown.RemoveAt(0);
    }

    // 今年报了几条：跨了年还没报过的是零
    public static int CountThisYear() => Date.getCurrentYear() == _year ? ThisYear : 0;
}
