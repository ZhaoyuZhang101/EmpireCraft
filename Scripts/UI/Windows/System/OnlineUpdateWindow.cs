using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Diagnostics;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 在线更新(参考稿 Tasks/ui-mockups/full/e06.png)：左边一张是现在到哪一步、下载进度、两个开关与按钮，右边是改了什么(一条一格)。
// 左栏可去报错、设置。检查与下载在后台走，这里每四分之一秒看一眼有没有新进展，有才重画
public class OnlineUpdateWindow : ShellWindow<OnlineUpdateWindow>
{
    private long _lastRevision = -1;
    private float _nextRefresh;
    // 打开文件夹成没成的一句话；有新进展就让开
    private string _note;

    protected override void OnOpen() => _note = null;

    private void Update()
    {
        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + 0.25f;
        if (EmpireCraftUpdateService.GetSnapshot().Revision == _lastRevision) return;
        _note = null;
        Refresh();
    }

    private UnityAction Then(Action action) => () =>
    {
        action();
        Refresh();
    };

    protected override void DrawRail()
    {
        EmpireCraftUpdateSnapshot snapshot = EmpireCraftUpdateService.GetSnapshot();
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("edict"), Nation = ShellArt.DefaultNation, Name = LM.Get("online_update_window_title"),
            Line = snapshot.CurrentVersion ?? "",
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (null, LM.Get("online_update_open_mods"), Then(() => _note = LM.Get(EmpireCraftUpdateService.OpenModsFolder()
                    ? "online_update_mods_opened" : "online_update_mods_open_failed")), LM.Get("online_update_open_mods_description")),
                (null, LM.Get("online_update_open_archives"), Then(() => _note = LM.Get(EmpireCraftUpdateService.OpenArchivedVersionsFolder()
                    ? "online_update_archives_opened" : "online_update_archives_open_failed")), LM.Get("online_update_open_archives_description"))
            }
        }, nameof(OnlineUpdateWindow), Siblings());
    }

    // 更新、报错、设置三个窗口互相去得了
    internal static RailNavItem[] Siblings() => EmpireCraftUpdateService.Supported ? AllSiblings() : AllSiblings().Where(item => item.Id != nameof(OnlineUpdateWindow)).ToArray();

    private static RailNavItem[] AllSiblings() => new[]
    {
        new RailNavItem
        {
            Id = nameof(OnlineUpdateWindow), Label = LM.Get("online_update_nav"), Icon = ShellArt.Icon("sun"),
            Open = () => { if (!ScrollWindow.isCurrentWindow(nameof(OnlineUpdateWindow))) ScrollWindow.showWindow(nameof(OnlineUpdateWindow)); }
        },
        new RailNavItem
        {
            Id = nameof(BugReportWindow), Label = LM.Get("bug_report_nav"), Icon = ShellArt.Icon("heat_flag"),
            Open = () => { if (!ScrollWindow.isCurrentWindow(nameof(BugReportWindow))) ScrollWindow.showWindow(nameof(BugReportWindow)); }
        },
        new RailNavItem
        {
            Id = nameof(ModSettingsWindow), Label = LM.Get("mod_settings_button"), Icon = ShellArt.Icon("governance"), Leaves = true,
            Open = () => ScrollWindow.showWindow(nameof(ModSettingsWindow))
        }
    };

    protected override void DrawPage(Pane page)
    {
        EmpireCraftUpdateSnapshot snapshot = EmpireCraftUpdateService.GetSnapshot();
        _lastRevision = snapshot.Revision;
        const float side = 360f, gap = 8f;
        DrawState(page.Card(0f, 0f, side, page.H, LM.Get("online_update_window_title"), "sun", null, true), snapshot);
        DrawNotes(page.Card(side + gap, 0f, page.W - side - gap, page.H, LM.Get("online_update_notes"), "book", snapshot.AvailableVersion), snapshot.ReleaseNotes);
    }

    private void DrawState(Pane card, EmpireCraftUpdateSnapshot snapshot)
    {
        bool fresh = !string.IsNullOrEmpty(snapshot.AvailableVersion) && snapshot.AvailableVersion != snapshot.CurrentVersion;
        bool bad = snapshot.Status is EmpireCraftUpdateStatus.Failed or EmpireCraftUpdateStatus.InstallFailed;
        card.Icon("edict", card.W / 2f - 56f, 10f, 112f);
        card.Text(snapshot.AvailableVersion ?? snapshot.CurrentVersion ?? LM.Get("label_none"), 0f, 130f, card.W, 36f, fresh ? ShellColors.Gold : ShellColors.Text, 26f,
            TextAnchor.MiddleCenter);
        card.Hit(0f, 10f, card.W, 156f, null, LM.Get("online_update_window_title"), string.Format(LM.Get("online_update_versions"),
            snapshot.CurrentVersion ?? LM.Get("label_none"), snapshot.AvailableVersion ?? LM.Get("label_none")));
        float top = 176f;
        if (snapshot.Status == EmpireCraftUpdateStatus.Downloading)
        {
            card.Bar(0f, top, card.W - 60f, 14f, (snapshot.ProgressPercent / 100f, ShellColors.Green));
            card.Text(snapshot.ProgressPercent + "%", card.W - 56f, top - 6f, 56f, 26f, ShellColors.Green, 16f, TextAnchor.MiddleRight);
            top += 30f;
        }
        string status = _note ?? BuildStatus(snapshot);
        const float foot = 2f * 44f + 8f + 50f;
        float room = card.H - top - foot, wide = card.W - 16f;
        card.Scroll(0f, top, card.W, room, ShellText.HeightOf(status, wide)).Paragraph(0f, 0f, wide, status, bad && _note == null ? ShellColors.Orange : ShellColors.Text);

        top = card.H - foot + 4f;
        bool manual = EmpireCraftUpdateService.ManualPackageMode, archive = EmpireCraftUpdateService.ArchiveCurrentVersion;
        Switch(card, top, "seal", "online_update_manual_mode", LM.Get("online_update_manual_mode_explanation"), manual,
            () => EmpireCraftUpdateService.SetManualPackageMode(!manual));
        Switch(card, top + 44f, "tablet", "online_update_archive_version", LM.Get("online_update_archive_version_description"), archive,
            () => EmpireCraftUpdateService.SetArchiveCurrentVersion(!archive));
        float half = (card.W - 6f) / 2f;
        string download = manual ? "online_update_download_zip" : "online_update_download";
        card.Button(LM.Get("online_update_check"), 0f, card.H - 44f, half, 44f, EmpireCraftUpdateService.CheckForUpdates, true, true,
            LM.Get("online_update_check"), LM.Get("online_update_check_description"));
        card.Button(LM.Get(download), half + 6f, card.H - 44f, half, 44f, EmpireCraftUpdateService.DownloadAndInstall, false, true,
            LM.Get(download), LM.Get(download + "_description"));
    }

    private void Switch(Pane card, float y, string icon, string key, string body, bool on, Action flip)
    {
        Pane row = card.Cell(0f, y, card.W, 40f);
        row.Icon(icon, 8f, 6f);
        row.Text(LM.Get(key), 44f, 0f, card.W - 104f, 40f, ShellColors.Text, 15f);
        row.Hit(0f, 0f, card.W - 56f, 40f, Then(flip), LM.Get(key), body);
        row.Toggle(card.W - 54f, 9f, on, Then(flip), LM.Get(key), body);
    }

    // 更新说明一条一格，# 打头的是小标题；写法是随发布来的纯文本
    private static void DrawNotes(Pane card, string notes)
    {
        List<string> lines = (notes ?? "").Replace("\r", "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        if (lines.Count == 0)
        {
            card.Empty("book", LM.Get("online_update_no_notes"));
            return;
        }
        float wide = card.W - 14f, total = 0f;
        var rows = new List<(string text, bool head, float height)>();
        foreach (string line in lines)
        {
            bool head = line.StartsWith("#");
            string text = line.TrimStart('#', '-', '*', '•', ' ').Replace("**", "");
            if (text.Length == 0) continue;
            float height = head ? 34f : Mathf.Max(48f, ShellText.HeightOf(text, wide - 66f) + 18f);
            rows.Add((text, head, height));
            total += height + 6f;
        }
        Pane list = card.Scroll(0f, 0f, card.W, card.H, total);
        float at = 0f;
        foreach ((string text, bool head, float height) in rows)
        {
            if (head) list.Text(text, 2f, at, wide, height, ShellColors.Gold, 18f);
            else
            {
                Pane cell = list.Cell(0f, at, wide, height);
                cell.Icon(NoteArt.Icon(text), 12f, (height - 28f) / 2f);
                cell.Paragraph(54f, (height - ShellText.HeightOf(text, wide - 66f)) / 2f, wide - 66f, text);
            }
            at += height + 6f;
        }
    }

    private static string BuildStatus(EmpireCraftUpdateSnapshot snapshot)
    {
        string text = snapshot.Status switch
        {
            EmpireCraftUpdateStatus.Checking => LM.Get("online_update_checking"),
            EmpireCraftUpdateStatus.UpToDate => LM.Get("online_update_up_to_date"),
            EmpireCraftUpdateStatus.UpdateAvailable => LM.Get("online_update_available"),
            EmpireCraftUpdateStatus.Downloading => string.Format(LM.Get("online_update_downloading"), snapshot.ProgressPercent),
            EmpireCraftUpdateStatus.InstallScheduled => LM.Get("online_update_install_scheduled"),
            EmpireCraftUpdateStatus.InstallPending => LM.Get("online_update_install_pending"),
            EmpireCraftUpdateStatus.Installing => LM.Get("online_update_installing"),
            EmpireCraftUpdateStatus.InstallSucceeded => LM.Get("online_update_install_succeeded"),
            EmpireCraftUpdateStatus.InstallFailed => string.Format(
                LM.Get("online_update_install_failed"), snapshot.LocalPackagePath ?? ""),
            EmpireCraftUpdateStatus.ManualPackageReady => string.Format(
                LM.Get("online_update_manual_package_ready"), snapshot.LocalPackagePath ?? ""),
            EmpireCraftUpdateStatus.ManualInstallRequired => string.Format(
                LM.Get("online_update_manual_install"), snapshot.LocalPackagePath ?? ""),
            EmpireCraftUpdateStatus.Failed => LM.Get("online_update_failed"),
            _ => LM.Get("online_update_idle")
        };

        if (!string.IsNullOrWhiteSpace(snapshot.Error) &&
            snapshot.Status is EmpireCraftUpdateStatus.Failed or EmpireCraftUpdateStatus.InstallFailed or
                EmpireCraftUpdateStatus.ManualInstallRequired)
            text += "\n" + snapshot.Error;
        return text;
    }
}
