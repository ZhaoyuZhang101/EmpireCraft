using System;
using System.Collections.Generic;
using System.IO;
using EmpireCraft.Scripts.HelperFunc;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.GamePatches;

// 韩语界面走中文的逻辑：
// 1. 名字词库(Locales 下的 csv)和各政体称谓表(Scripts/Regimes/Configs/<政体>/OfficialType.csv)有韩语栏的，加载器已经读进韩语表
//    (写好的韩文，直接拿来起名)；没写韩语栏的行(如政体编辑器新加的称谓)，切到韩语时把繁体列抄给韩语，起名、取词照中文的逻辑走；
// 2. Unity 文字显示前过一遍 KoreanReading：汉字转韩文读音，助词定形，中文标点换半角
public class KoreanDisplayPatch : GamePatch
{
    private static bool _prepared;

    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        var harmony = new Harmony(nameof(KoreanDisplayPatch));
        harmony.Patch(AccessTools.PropertySetter(typeof(Text), nameof(Text.text)),
            prefix: new HarmonyMethod(typeof(KoreanDisplayPatch), nameof(BeforeSetText)));
        // 赶在加载器把语言表应用上去(它挂在 setLanguage 之后)之前把词库抄好
        harmony.Patch(AccessTools.Method(typeof(LocalizedTextManager), nameof(LocalizedTextManager.setLanguage)),
            prefix: new HarmonyMethod(typeof(KoreanDisplayPatch), nameof(BeforeSetLanguage)) { priority = Priority.First });
        KoreanReading.Active = LocalizedTextManager.instance?.language == "ko";
    }

    public static void BeforeSetText(ref string value)
    {
        if (KoreanReading.Active) value = KoreanReading.Convert(value);
    }

    public static void BeforeSetLanguage(string pLanguage)
    {
        KoreanReading.Active = pLanguage == "ko";
        if (KoreanReading.Active) PrepareLocale();
    }

    // 读档前(ModClass.OnLoad 应用语言表之前)调用：已经是韩语界面就先把词库抄好
    public static void PrepareIfKorean()
    {
        if (LocalizedTextManager.instance?.language != "ko") return;
        KoreanReading.Active = true;
        PrepareLocale();
    }

    // 词库里的键和语言文件不重名，直接写进韩语表；加载器把 csv 读成"语言 → 键 → 字"，这里照它的读法取韩语栏，
    // 没有取繁体列，再没有取简体列(韩语栏加载器已读过，这里再写一遍，免得被后写的繁体盖掉)
    private static void PrepareLocale()
    {
        if (_prepared || ModClass._declare == null) return;
        _prepared = true;
        Action<string, string, string> add = AddMethod();
        if (add == null) return;
        int count = 0;
        foreach (string path in CsvTables())
        {
            try
            {
                string[] lines = File.ReadAllText(path).Replace("\r\n", "\n").Split('\n');
                if (lines.Length < 2) continue;
                string[] head = lines[0].TrimStart('﻿').Split(',');
                int korean = Array.IndexOf(head, "ko"), traditional = Array.IndexOf(head, "ch"), simplified = Array.IndexOf(head, "cz");
                if (korean < 1 && traditional < 1 && simplified < 1) continue;
                for (int i = 1; i < lines.Length; i++)
                {
                    string[] cells = lines[i].Split(',');
                    if (cells.Length < 2 || cells.Length > head.Length || string.IsNullOrEmpty(cells[0])) continue;
                    string value = korean > 0 && korean < cells.Length && cells[korean].Length > 0 ? cells[korean]
                        : traditional > 0 && traditional < cells.Length && cells[traditional].Length > 0 ? cells[traditional]
                        : simplified > 0 && simplified < cells.Length ? cells[simplified] : "";
                    if (value.Length == 0) continue;
                    add("ko", cells[0], value.Replace("\\n", "\n"));
                    count++;
                }
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][韩语] 词库读取失败 {path}: {exception.Message}");
            }
        }
        LogService.LogInfo($"[EmpireCraft][韩语] 名字词库按繁体抄给韩语 {count} 条");
    }

    // 加载器按 csv 读进语言表的：Locales 下的名字词库，各政体目录的称谓表
    private static IEnumerable<string> CsvTables()
    {
        string root = Path.Combine(ModClass._declare.FolderPath, "Locales");
        if (Directory.Exists(root))
            foreach (string path in Directory.EnumerateFiles(root, "*.csv", SearchOption.AllDirectories)) yield return path;
        string regimes = Path.Combine(ModClass._declare.FolderPath, "Scripts", "Regimes", "Configs");
        if (!Directory.Exists(regimes)) yield break;
        foreach (string dir in Directory.GetDirectories(regimes))
        {
            string titles = Path.Combine(dir, "OfficialType.csv");
            if (File.Exists(titles)) yield return titles;
        }
    }

    // LM.Add(语言, 键, 字)：按反射取，老版本加载器没有就不抄(韩语界面的名字退回英文)
    private static Action<string, string, string> AddMethod()
    {
        try
        {
            var method = typeof(LM).GetMethod("Add", new[] { typeof(string), typeof(string), typeof(string) });
            return method == null ? null : (Action<string, string, string>)Delegate.CreateDelegate(typeof(Action<string, string, string>), method);
        }
        catch
        {
            return null;
        }
    }
}
