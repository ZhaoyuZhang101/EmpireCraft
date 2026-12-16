using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 史官写成的一篇，随存档
public sealed class ScribeDraft
{
    public string key = "", kind = "", title = "", text = "", style = "";
    // 用了几条史料、写成的世界时间
    public int facts;
    public double written_at;
}

// 史官的存稿：一国通史、各朝本纪、个人列传各一篇，重写时换掉旧的。写作见 HistoryScribe，编号见 ScribeSources
public static class ScribeArchive
{
    private const int Cap = 600;
    private static Dictionary<string, ScribeDraft> _drafts = new();
    private static ScribeRules _rules;

    // 换世界时加一：上个世界没写完的不落进这个世界
    public static int World { get; private set; }
    // 有新稿、改动时加一，界面据此重画
    public static int Revision { get; private set; }

    public static ScribeRules Rules
    {
        get
        {
            if (_rules != null) return _rules;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Scribe.json");
                if (File.Exists(path)) _rules = JsonConvert.DeserializeObject<ScribeRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][史官] Scribe.json 读取失败：{exception.Message}");
            }
            _rules ??= new ScribeRules();
            // 手机上跑不了本机模型，不列
            if (UnityEngine.Application.isMobilePlatform) _rules.providers.RemoveAll(item => item.local);
            return _rules;
        }
    }

    public static ScribeDraft Get(string key) => key != null && _drafts.TryGetValue(key, out ScribeDraft draft) ? draft : null;

    // 一国名下已写成的各篇
    public static IEnumerable<ScribeDraft> Under(string realm) => _drafts.Values.Where(draft => draft.key.StartsWith(realm + "/", StringComparison.Ordinal));

    public static void Put(ScribeDraft draft)
    {
        _drafts[draft.key] = draft;
        Revision++;
        if (_drafts.Count <= Cap) return;
        foreach (ScribeDraft old in _drafts.Values.OrderBy(item => item.written_at).Take(_drafts.Count - Cap).ToList()) _drafts.Remove(old.key);
    }

    public static void ResetWorldState()
    {
        _drafts = new Dictionary<string, ScribeDraft>();
        World++;
        Revision++;
    }

    public static void Load(List<ScribeDraft> drafts)
    {
        _drafts = new Dictionary<string, ScribeDraft>();
        foreach (ScribeDraft draft in drafts ?? new List<ScribeDraft>())
            if (!string.IsNullOrEmpty(draft?.key) && !string.IsNullOrEmpty(draft.text)) _drafts[draft.key] = draft;
        Revision++;
    }

    public static List<ScribeDraft> Save() => _drafts.Values.ToList();
}
