using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Guide;

// 教程的章与题(用户 2026-12-25 "教程页面一定要做的详细")。结构在根目录 Guide.json：每题的版式、配图、打开哪里；
// 文字在语言文件里，一题五条：guide_q_<题>(短签)、_title(题目)、_pic(图下的字)、_do(照着做)、_note(要留意的)，
// 后三条一行一条，写成 "标题|说明"。加一题：Guide.json 加一行，五种语言各补五条，再跑 tests/Guide/run.py
public sealed class GuideQuestion
{
    public string id = "";
    // 空 = 上面一排图、下面两栏；hands = 左边一张大图带图例、右边照着做；terms = 词语格；badges = 角标
    public string layout = "";
    // 每格一张图(写法见 GuideArt)；hands 里是图例的记号，badges 里是角标名
    public string[] pics = Array.Empty<string>();
    // 图与图之间画箭头：一步接一步的
    public bool chain;
    // hands 的大图
    public string map = "";
    // 第几步的按钮打开哪里(写法见 GuideDoor)，空的没有按钮
    public string[] open = Array.Empty<string>();
    // hands 里"会有什么变化"各格的图标
    public string[] notes = Array.Empty<string>();

    [JsonIgnore] public GuideChapter Chapter;

    public string Label => LM.Get("guide_q_" + id);
    public string Title => LM.Get("guide_q_" + id + "_title");
    public List<(string name, string text)> Pictures => GuideBook.Lines("guide_q_" + id + "_pic");
    public List<(string name, string text)> Steps => GuideBook.Lines("guide_q_" + id + "_do");
    public List<(string name, string text)> Notes => GuideBook.Lines("guide_q_" + id + "_note");
    public bool Read => GuideBook.IsRead(id);
}

public sealed class GuideChapter
{
    public string id = "", icon = "";
    public GuideQuestion[] questions = Array.Empty<GuideQuestion>();

    public string Name => LM.Get("guide_c_" + id);
    public string Ask => LM.Get("guide_c_" + id + "_ask");
    public int ReadCount => questions.Count(question => question.Read);
}

public static class GuideBook
{
    private sealed class Contents
    {
        public string[] asked = Array.Empty<string>();
        public GuideChapter[] chapters = Array.Empty<GuideChapter>();
    }

    // 读过哪些题、最后看的是哪题，记在本机，换存档不重来
    private const string ReadKey = "EmpireCraft_GuideRead", LastKey = "EmpireCraft_GuideLast";

    private static Contents _contents;
    private static List<GuideQuestion> _all;
    private static HashSet<string> _read;

    private static Contents Data
    {
        get
        {
            if (_contents != null) return _contents;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, "Guide.json");
                if (File.Exists(path)) _contents = JsonConvert.DeserializeObject<Contents>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][教程] Guide.json 读取失败：{exception.Message}");
            }
            _contents ??= new Contents();
            foreach (GuideChapter chapter in _contents.chapters)
                foreach (GuideQuestion question in chapter.questions) question.Chapter = chapter;
            return _contents;
        }
    }

    public static GuideChapter[] Chapters => Data.chapters;
    public static List<GuideQuestion> All => _all ??= Chapters.SelectMany(chapter => chapter.questions).ToList();
    public static GuideQuestion Find(string id) => All.Find(question => question.id == id);
    public static GuideChapter Chapter(string id) => Array.Find(Chapters, chapter => chapter.id == id);
    // 常有人问的几题
    public static IEnumerable<GuideQuestion> Asked => Data.asked.Select(Find).Where(question => question != null);

    // 前一题、后一题，跨章接着走；到头为空
    public static GuideQuestion Next(GuideQuestion question, int step)
    {
        int at = All.IndexOf(question) + step;
        return at >= 0 && at < All.Count ? All[at] : null;
    }

    public static List<(string name, string text)> Lines(string key)
    {
        var lines = new List<(string, string)>();
        if (!LM.Has(key)) return lines;
        foreach (string line in LM.Get(key).Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            int cut = line.IndexOf('|');
            lines.Add(cut < 0 ? (line.Trim(), "") : (line.Substring(0, cut).Trim(), line.Substring(cut + 1).Trim()));
        }
        return lines;
    }

    // ───────── 进度 ─────────
    private static HashSet<string> ReadIds =>
        _read ??= new HashSet<string>(PlayerPrefs.GetString(ReadKey, "").Split(',').Where(id => id.Length > 0));

    public static bool IsRead(string id) => ReadIds.Contains(id);
    public static int ReadCount => All.Count(question => question.Read);

    public static void MarkRead(GuideQuestion question)
    {
        if (question == null || !ReadIds.Add(question.id)) return;
        PlayerPrefs.SetString(ReadKey, string.Join(",", ReadIds));
        PlayerPrefs.Save();
    }

    public static void Remember(GuideQuestion question)
    {
        if (question == null || PlayerPrefs.GetString(LastKey, "") == question.id) return;
        PlayerPrefs.SetString(LastKey, question.id);
        PlayerPrefs.Save();
    }

    // 接着看：上回停在的那题，读过了就是它后面头一道没读的；全读完了为空
    public static GuideQuestion Resume
    {
        get
        {
            int from = Math.Max(0, All.IndexOf(Find(PlayerPrefs.GetString(LastKey, ""))));
            return All.Skip(from).Concat(All.Take(from)).FirstOrDefault(question => !question.Read);
        }
    }

    // ───────── 搜词 ─────────
    // 题目里有的排前，其次图下的字，再次步骤与要留意的；line 是对上的那一句
    public static List<(GuideQuestion question, string line)> Search(string typed)
    {
        string word = (typed ?? "").Trim();
        var found = new List<(int rank, GuideQuestion question, string line)>();
        if (word.Length == 0) return new List<(GuideQuestion, string)>();
        bool Has(string text) => text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
        foreach (GuideQuestion question in All)
        {
            List<(string name, string text)> pictures = question.Pictures;
            List<(string name, string text)> rest = question.Steps.Concat(question.Notes).ToList();
            int rank;
            (string name, string text) hit = default;
            if (Has(question.Label) || Has(question.Title)) rank = 0;
            else if (pictures.Any(line => Has(line.name)))
            {
                rank = 1;
                hit = pictures.First(line => Has(line.name));
            }
            else if (rest.Concat(pictures).Any(line => Has(line.name) || Has(line.text)))
            {
                rank = 2;
                hit = rest.Concat(pictures).First(line => Has(line.name) || Has(line.text));
            }
            else continue;
            if (hit.name == null) hit = pictures.FirstOrDefault();
            found.Add((rank, question, string.IsNullOrEmpty(hit.text) ? hit.name ?? "" : hit.name + LM.Get("punct_colon") + hit.text));
        }
        return found.OrderBy(item => item.rank).Select(item => (item.question, item.line)).ToList();
    }
}
