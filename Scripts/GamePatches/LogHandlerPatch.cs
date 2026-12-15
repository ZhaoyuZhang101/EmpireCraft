using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using NeoModLoader.api;
using NeoModLoader.services;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.GamePatches;

// 原版 LogHandler.ProcessLog 把每条普通日志都拼进静态字符串 LogHandler.log，只有报错时才清空，报错满 100 条后连清空也不走了。
// 这个串只有"发邮件报错"的按钮读末尾 4000 字，却越拼越长，每条 Debug.Log 都要重新分配一个整串、拷一遍。
// 11-02 那局开局一分钟字体报错就占满 100 条，此后串一路涨到 49 MB：十秒 127 条日志就分配 6 GB、回收 6 次 2 代，
// 帧越跑越慢；最后连续 49 MB 再也分配不到，275 次 OutOfMemoryException 全抛在这一处。只留末尾，按钮读到的内容不变
public class LogHandlerPatch : GamePatch
{
    private const int TrimAtChars = 8000, KeepChars = 4000;

    public ModDeclare declare { get; set; }

    public void Initialize()
    {
        new Harmony(nameof(TrimLog)).Patch(
            AccessTools.Method(typeof(LogHandler), "ProcessLog"),
            prefix: new HarmonyMethod(GetType(), nameof(TrimLog))
        );
#if !EC_SERVER
        try
        {
            new Harmony(nameof(RefreshConsole)).Patch(
                AccessTools.Method(typeof(WorldBoxConsole.Console), "Update"),
                prefix: new HarmonyMethod(GetType(), nameof(RefreshConsole)));
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 控制台减负没挂上: {exception.Message}");
        }
#endif
    }

    public static void TrimLog()
    {
        string log = LogHandler.log;
        if (log != null && log.Length > TrimAtChars) LogHandler.log = log.Substring(log.Length - KeepChars);
    }

#if !EC_SERVER
    // 原版控制台(一报错就自己弹出来)开着时，每来一条日志就把全部文字清空重填，三百来块文字整个重排，
    // 一帧 1.3～2 秒(日志 12-16)。改成半秒刷一次、只改变了的那几块；只留最近几百条，完整的在 Player.log 里
    private const float ConsoleSeconds = 0.5f;
    private const int ConsoleMost = 400, ConsoleKeep = 250, LinesPerBlock = 10;
    private static readonly StringBuilder Block = new();
    private static float _consoleNext;

    public static bool RefreshConsole(WorldBoxConsole.Console __instance, List<Text> ____text_obj,
        Queue<string> ____texts, ConcurrentQueue<LogItem> ___log_queue,
        ref int ____error_repeated, ref int ____warning_repeated, ref int ____line_num)
    {
        while (___log_queue.TryDequeue(out LogItem item))
            WorldBoxConsole.Console.ProcessLog(item.log, item.stack_trace, item.type, item.time);
        if (____line_num == ____texts.Count + ____error_repeated + ____warning_repeated) return false;
        // 刚打开时 OnEnable 把行数归零，当场就填
        if (____line_num != 0 && Time.unscaledTime < _consoleNext && Time.unscaledTime > _consoleNext - ConsoleSeconds) return false;
        _consoleNext = Time.unscaledTime + ConsoleSeconds;
        if (____texts.Count > ConsoleMost)
            while (____texts.Count > ConsoleKeep) ____texts.Dequeue();

        int blocks = 0, lines = 0;
        Block.Clear();
        void Flush()
        {
            while (____text_obj.Count <= blocks) __instance.addText();
            string shown = Block.ToString();
            if (____text_obj[blocks].text != shown) ____text_obj[blocks].text = shown;
            blocks++;
            lines = 0;
            Block.Clear();
        }
        void Add(string text)
        {
            foreach (string line in text.Split('\n'))
            {
                if (lines > 0) Block.Append('\n');
                Block.Append(line.Trim('\n', ' '));
                if (++lines >= LinesPerBlock) Flush();
            }
        }
        foreach (string text in ____texts) Add(text);
        if (____error_repeated > 0)
        {
            Add($"<color=red>( previous errors repeated {____error_repeated} times )</color>");
            if (____error_repeated > 10) Add("<color=red>YOU SHOULD RESTART THE GAME</color>");
        }
        else if (____warning_repeated > 0)
            Add($"<color=yellow>( previous warning repeated {____warning_repeated} times )</color>");
        if (lines > 0) Flush();
        for (int i = blocks; i < ____text_obj.Count; i++)
            if (____text_obj[i].text.Length > 0) ____text_obj[i].text = "";
        ____line_num = ____texts.Count + ____error_repeated + ____warning_repeated;
        return false;
    }
#endif
}
