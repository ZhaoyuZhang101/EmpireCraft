using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 藩国之君称王不称帝(用户 2026-12-24 "怎么还是皇帝""把所有这种以及庙号和谥号也还是皇帝的")：史书、世界日志、生平里的句子是各系统
// 照帝国写的，藩国的(见 VassalCourt.StyledAsKing)在写进去的那一刻统一改称：先帝→先王、幼帝→幼主、皇位→王位……
//   · 对照表是语言键 vassal_court_wording，"旧=新"用竖线隔开，长的在前；旧的一边是正则。~ 是对君主的称呼，^ 首字母大写，% 太后，& 王后；
//   · 说到别的帝国的句子不改(宗主的皇帝还是皇帝)；
//   · 谥号称王、不立庙号见 PosthumousNameGenerator.Decide。以前已经写下的由 Repair 理一次
public static class KingWording
{
    private static string _source;
    private static Regex _pattern;
    private static string[] _words = Array.Empty<string>();

    private static bool Ready()
    {
        const string key = "vassal_court_wording";
        string source = LM.Has(key) ? LM.Get(key) : "";
        if (source == _source) return _pattern != null;
        _source = source;
        _pattern = null;
        List<string[]> pairs = source.Split('|').Select(item => item.Split('=')).Where(item => item.Length == 2 && item[0].Length > 0).ToList();
        if (pairs.Count == 0) return false;
        _words = pairs.Select(item => item[1]).ToArray();
        _pattern = new Regex(string.Join("|", pairs.Select(item => $"({item[0]})")), RegexOptions.CultureInvariant);
        return true;
    }

    // 对这位君主的称呼：国公、没称王的诸侯是国君，其余是国王
    private static string Ruler(Kingdom core)
    {
        bool lesser = HegemonCourt.RankOf(core) == HegemonRules.StageDuke || ZhouEraSystem.IsDetachedVassal(core) && !ZhouEraSystem.IsKing(core);
        return LM.Get(lesser ? "vassal_court_ruler" : "sub_tianxia_king_title");
    }

    // 藩国的太后、王后(用户 2026-12-24 "那太后呢")：各文化另有叫法的用自己的(朝鲜大妃、王妃)
    public static string Dowager(Kingdom core) => Named(core, "vassal_court_dowager");

    // 国公的正室称夫人(同 DynastyNaming.RankKey)
    public static string Consort(Kingdom core) =>
        HegemonCourt.RankOf(core) == HegemonRules.StageDuke ? LM.Get("ZhouFeudalism_officiallevel_15") : Named(core, "vassal_court_consort");

    private static string Named(Kingdom core, string key) => LM.Get(DynastyNaming.CultureVariant(key, CultureService.GetRealmCulture(core)) ?? key);

    // 这一国的记事该怎么写；不是藩国的原样返回
    public static string Of(Kingdom kingdom, string text)
    {
        if (string.IsNullOrEmpty(text) || kingdom?.data == null || !Ready() || !_pattern.IsMatch(text) || !VassalCourt.StyledAsKing(kingdom)) return text;
        return Reword(SubTianxia.Core(kingdom), text);
    }

    public static string Of(Empire empire, string text) => Of(empire?.CoreKingdom, text);

    private static string Reword(Kingdom core, string text)
    {
        string dowager = Dowager(core), consort = Consort(core);
        return Swap(_pattern, _words.Select(word => word.Replace("%", dowager).Replace("&", consort)).ToArray(), text, Ruler(core), Others(core));
    }

    // 纯文字的一步(测试直接调)：others 是别的称帝的国号，说到它们的不改。
    // 一个字的国号(明、元)常是人名里的字，只看它是不是紧挨在前头(明皇帝、明朝皇帝、明国皇帝)
    public static string Swap(Regex pattern, string[] words, string text, string title, List<string> others)
    {
        if (others.Any(name => name.Length > 1 && text.Contains(name))) return text;
        string lower = title.ToLowerInvariant();
        return pattern.Replace(text, match =>
        {
            string before = text.Substring(0, match.Index).TrimEnd('朝', '国', '國', '帝');
            if (others.Any(name => name.Length == 1 && before.EndsWith(name, StringComparison.Ordinal))) return match.Value;
            for (int i = 0; i < words.Length; i++)
                if (match.Groups[i + 1].Success) return words[i].Replace("~", lower).Replace("^", title);
            return match.Value;
        });
    }

    // 别的称帝的帝国的国号
    private static List<string> Others(Kingdom core)
    {
        var names = new List<string>();
        Empire own = core?.GetEmpire();
        foreach (Empire empire in ModClass.EMPIRE_MANAGER ?? Enumerable.Empty<Empire>())
        {
            if (empire?.data == null || empire == own || empire.isRekt() || empire.IsArchived() || VassalCourt.IsCourt(empire)) continue;
            string name = empire.GetEmpireName();
            if (!string.IsNullOrEmpty(name)) names.Add(name);
        }
        return names;
    }

    #region 旧档

    // 已经写下的理一次：称王的各朝撤庙号、谥号称王，史书与生平改称。文化生来是子天下的历朝都算；别的只理记着称王的那几朝(以前真当过皇帝的不动)
    public static void Repair(Empire court)
    {
        if (court?.data == null || court.data.king_worded || !Ready()) return;
        court.data.king_worded = true;
        Kingdom core = court.CoreKingdom;
        bool always = SubTianxia.MainOf(CultureService.GetRealmCulture(core)).Length > 0;
        List<EmpireCraftHistory> reigns = (court.data.history ?? new List<EmpireCraftHistory>()).Append(court.data.currentHistory)
            .Where(reign => reign != null && !reign.is_republic && (always || reign.styled_king)).ToList();
        foreach (EmpireCraftHistory reign in reigns)
        {
            reign.styled_king = true;
            // 剧本写的史实称号没有在位统计，留着
            if (reign.start_cities < 0) continue;
            reign.miaohao_name = "";
            reign.miaohao_suffix = "";
            reign.shihao_long = null;
        }
        Regex[] named = { Named("history_name_previous_emperor_reason"), Named("history_name_previous_emperor_no_temple") };
        foreach (EmpireCraftHistory reign in reigns)
            foreach (HistoryDescription line in reign.descriptions ?? new List<HistoryDescription>())
            {
                if (string.IsNullOrEmpty(line?.description)) continue;
                line.description = Renamed(court, reigns, named, line.description) ?? Reword(core, line.description);
            }
        int people = always ? RepairPeople(court, core) : 0;
        LogService.LogInfo($"[EmpireCraft][藩国] {court.GetEmpireName()} 旧史改称王：{reigns.Count} 朝，生平 {people} 条");
    }

    // 这国的人的生平，连同追尊的父祖
    private static int RepairPeople(Empire court, Kingdom core)
    {
        int changed = 0;
        string prefix = court.GetEmpireName(), suffix = LM.Get("emperor_suffix_long"), king = LM.Get("default_peerages_2");
        foreach (SpecificClan clan in SpecificClanManager._specificClans?.ToList() ?? new List<SpecificClan>())
            foreach (PersonalClanIdentity person in clan?.SnapshotPeople() ?? Array.Empty<PersonalClanIdentity>())
            {
                if (person == null) continue;
                string honored = person.posthumous_name;
                bool ancestor = !string.IsNullOrEmpty(honored) && !string.IsNullOrEmpty(prefix) &&
                                honored.StartsWith(prefix, StringComparison.Ordinal) && honored.EndsWith(suffix, StringComparison.Ordinal);
                if (ancestor) person.posthumous_name = honored.Substring(0, honored.Length - suffix.Length) + king;
                foreach (PersonalHistoryRecord record in person.personal_history ?? new List<PersonalHistoryRecord>())
                {
                    if (string.IsNullOrEmpty(record?.content)) continue;
                    string text = ancestor ? record.content.Replace(honored, person.posthumous_name) : record.content;
                    if (record.empire_id == court.id) text = Reword(core, text);
                    if (text == record.content) continue;
                    record.content = text;
                    changed++;
                }
            }
        return changed;
    }

    // 按模板认出旧的定谥一句
    private static Regex Named(string key) =>
        new("^" + Regex.Replace(Regex.Escape(LM.Get(key)), @"\\\$(\w+?)\\?\$", "(?<$1>.*?)") + "$", RegexOptions.CultureInvariant);

    private static string Renamed(Empire court, List<EmpireCraftHistory> reigns, Regex[] named, string text)
    {
        foreach (Regex pattern in named)
        {
            Match match = pattern.Match(text);
            if (!match.Success) continue;
            // 名字与缘由在中文里连着写，正则分不开，合起来按名字切
            string late = match.Groups["actor2"].Value + match.Groups["reason"].Value;
            EmpireCraftHistory reign = reigns.LastOrDefault(item => !string.IsNullOrEmpty(item.shihao_name) && !string.IsNullOrEmpty(item.emperor) &&
                                                                    late.StartsWith(item.emperor, StringComparison.Ordinal));
            if (reign == null) return null;
            string reason = late.Substring(reign.emperor.Length);
            return PosthumousLine(match.Groups["actor"].Value, reign, reason, court);
        }
        return null;
    }

    #endregion

    // 为先王定谥的一句
    public static string PosthumousLine(string conferrer, EmpireCraftHistory reign, string reason, Empire court) =>
        LM.Get("history_name_previous_king").Replace("$actor$", conferrer).Replace("$actor2$", reign.emperor)
            .Replace("$reason$", reason).Replace("$shihao$", PosthumousNameGenerator.ShiTitle(reign, court));
}
