using System;
using System.Collections.Generic;
using System.IO;
using EmpireCraft.Scripts.Diagnostics;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 报错(参考稿 Tasks/ui-mockups/full/e07.png)：左边写遇到了什么，右边是寄出哪些东西(日志必寄，存档默认不寄)、隐私说明、寄出与结果。
// 寄出的只有这里列的几样；写的话在重画、换窗口时留着
public class BugReportWindow : ShellWindow<BugReportWindow>
{
    private bool _includeSaveData;
    private string _draft = "";
    // 打开文件夹成没成的一句话；寄送有新进展就让开
    private string _note;
    private long _lastSendRevision = -1;
    private float _nextStatusRefresh;

    protected override void OnOpen() => _note = null;

    // 寄送在后台走：有新进展只重画右边，不动正在写的字
    private void Update()
    {
        if (Time.unscaledTime < _nextStatusRefresh) return;
        _nextStatusRefresh = Time.unscaledTime + 0.25f;
        if (BugReportService.GetSendSnapshot().Revision == _lastSendRevision) return;
        _note = null;
        DrawSide();
    }

    protected override void DrawRail() => Shell.DrawRail(new RealmShell.RailHead
    {
        Centered = true, Icon = ShellArt.Icon("heat_flag"), Nation = ShellArt.DefaultNation, Name = LM.Get("bug_report_nav"),
        Line = LM.Get("bug_report_recipient") + BugReportService.GetModAuthor(),
        Foot = new List<(Sprite, string, UnityAction, string)>
        {
            (ShellArt.Icon("book"), LM.Get("bug_report_open_log"), () => Say(BugReportService.OpenPlayerLogFolder()
                ? "bug_report_log_opened" : "bug_report_log_missing"), LM.Get("bug_report_open_log_description")),
            (ShellArt.Icon("seal"), LM.Get("bug_report_open_save"), () => Say(BugReportService.OpenEmpireCraftSaveFolder()
                ? "bug_report_save_opened" : "bug_report_save_missing"), LM.Get("bug_report_open_save_description"))
        }
    }, nameof(BugReportWindow), OnlineUpdateWindow.Siblings());

    private void Say(string key)
    {
        _note = LM.Get(key);
        DrawSide();
    }

    // ───────── 右边 ─────────
    private const float Side = 400f, Gap = 8f;
    private Pane _host, _side;

    protected override void DrawPage(Pane page)
    {
        _host = page;
        _side = null;
        DrawDescription(page);
        DrawSide();
    }

    private void DrawDescription(Pane page)
    {
        Pane card = page.Card(0f, 0f, page.W - Side - Gap, page.H, LM.Get("bug_report_describe"), "brush");
        string Count() => $"{_draft.Length} / {BugReportService.MaximumDescriptionLength}";
        PixelLabel count = card.Text(Count(), card.W - 120f, -38f, 120f, 26f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        InputField input = card.Input(0f, 0f, card.W, card.H, _draft, null, text => _draft = text ?? "", BugReportService.MaximumDescriptionLength);
        input.lineType = InputField.LineType.MultiLineNewline;
        ((RectTransform)input.transform).sizeDelta = new Vector2(card.W - 20f, card.H - 16f) * Pane.K;
        Text body = input.textComponent;
        body.alignment = TextAnchor.UpperLeft;
        body.horizontalOverflow = HorizontalWrapMode.Wrap;
        body.verticalOverflow = VerticalWrapMode.Truncate;
        body.resizeTextForBestFit = false;
        body.fontSize = 8;
        PixelLabel hint = card.Text(LM.Get("bug_report_description_placeholder"), 14f, 12f, card.W - 28f, 60f, ShellColors.Locked, 15f, TextAnchor.UpperLeft, true);
        hint.gameObject.SetActive(_draft.Length == 0);
        input.onValueChanged.AddListener(text =>
        {
            _draft = text ?? "";
            count.Text = Count();
            hint.gameObject.SetActive(_draft.Length == 0);
        });
    }

    private void DrawSide()
    {
        if (_host?.Rect == null) return;
        if (_side?.Rect != null) UnityEngine.Object.Destroy(_side.Object);
        BugReportSendResult result = BugReportService.GetSendSnapshot();
        _lastSendRevision = result.Revision;
        _side = _host.Sub(_host.W - Side, 0f, Side, _host.H, "Side");

        string privacy = LM.Get("bug_report_privacy_notice");
        float inner = Side - 2f * Pane.CardPadX, notice = ShellText.HeightOf(privacy, inner, 14f), tall = 54f + 2f * 50f + notice + 8f;
        Pane attach = _side.Card(0f, 0f, Side, tall, LM.Get("bug_report_attach"), "list");
        bool log = File.Exists(BugReportService.FindPlayerLog());
        Pane first = attach.Cell(0f, 0f, attach.W, 44f);
        first.Line(8f, 8f, attach.W - 18f, "book", LM.Get("bug_report_log"), LM.Get(log ? "bug_report_always" : "bug_report_absent"), log ? ShellColors.Green : ShellColors.Red,
            LM.Get(log ? "bug_report_log_found" : "bug_report_log_missing"));
        Pane second = attach.Cell(0f, 50f, attach.W, 44f);
        void ToggleSaveData()
        {
            _includeSaveData = !_includeSaveData;
            _note = null;
            DrawSide();
        }
        string tip = LM.Get("bug_report_include_save_data_description") + "\n\n" + SaveStatus();
        second.Line(8f, 8f, attach.W - 70f, "seal", LM.Get("bug_report_include_save_data"), null, null, tip, ToggleSaveData);
        second.Toggle(attach.W - 54f, 11f, _includeSaveData, ToggleSaveData, LM.Get("bug_report_include_save_data"), tip);
        attach.Paragraph(0f, 102f, attach.W, privacy, ShellColors.Muted, 14f);

        bool sending = result.Status == BugReportSendStatus.Sending;
        Pane send = _side.Card(0f, tall + Gap, Side, _host.H - tall - Gap, LM.Get("bug_report_result"), "envoy", null, true);
        (string text, Color32 color) = _note != null ? (_note, ShellColors.Text) : Describe(result);
        send.Scroll(0f, 0f, send.W, send.H - 56f, ShellText.HeightOf(text, send.W - 14f)).Paragraph(0f, 0f, send.W - 14f, text, color);
        send.Button(LM.Get("bug_report_send"), 0f, send.H - 48f, send.W, 48f, SendReport, false, !sending, LM.Get("bug_report_send"), LM.Get("bug_report_send_description"), 19f);
    }

    private string SaveStatus() => LM.Get(!_includeSaveData ? "bug_report_save_disabled"
        : File.Exists(BugReportService.FindEmpireCraftSaveData()) ? "bug_report_save_found" : "bug_report_save_missing");

    private void SendReport()
    {
        _note = null;
        BugReportService.BeginSend(_includeSaveData, _draft);
        DrawSide();
    }

    private (string text, Color32 color) Describe(BugReportSendResult result)
    {
        if (result.Status == BugReportSendStatus.Idle)
            return (LM.Get(File.Exists(BugReportService.FindPlayerLog()) ? "bug_report_log_found" : "bug_report_log_missing") + "\n" + SaveStatus(), ShellColors.Text);
        string text = LM.Get(result.Status switch
        {
            BugReportSendStatus.Sending => "bug_report_sending",
            BugReportSendStatus.Sent when result.SaveDataIncluded => "bug_report_sent_with_save",
            BugReportSendStatus.Sent => "bug_report_sent",
            BugReportSendStatus.PlayerLogMissing => "bug_report_log_missing",
            BugReportSendStatus.SaveDataMissing => "bug_report_save_required_missing",
            BugReportSendStatus.PayloadTooLarge => "bug_report_too_large",
            _ => "bug_report_failed"
        });
        if (result.Status == BugReportSendStatus.Sent && !string.IsNullOrWhiteSpace(result.ReportId))
            text += "\n" + string.Format(LM.Get("bug_report_report_id"), result.ReportId);
        if (result.Status is BugReportSendStatus.Failed or BugReportSendStatus.PayloadTooLarge && !string.IsNullOrWhiteSpace(result.Error)) text += "\n" + result.Error;
        return (text, result.Status switch
        {
            BugReportSendStatus.Sent => ShellColors.Green,
            BugReportSendStatus.Sending => ShellColors.Gold,
            _ => ShellColors.Orange
        });
    }
}
