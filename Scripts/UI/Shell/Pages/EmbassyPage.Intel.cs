using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 近代外交的谍报一页：软木板上钉着设了站的各国，红线连回本国；桌上的卷宗是还没设站的。右边派活、底下是援助。
// 「反谍」换成查得到的外国情报站
public sealed partial class EmbassyPage
{
    private int _intelTab, _op;

    // 照片钉在哪(左上角)：本国在正下方
    private static readonly Vector2 HomePin = new(294f, 340f);
    private static readonly Vector2[] Pins =
    {
        new(392f, 150f), new(180f, 196f), new(538f, 112f), new(62f, 96f), new(500f, 300f), new(60f, 300f), new(262f, 64f), new(290f, 206f)
    };

    private static string OpIcon(int kind) => kind switch
    {
        IntelSystem.Steal => "open_book", IntelSystem.Fund => "banners", IntelSystem.Subvert => "broken_chain", IntelSystem.Propaganda => "people", IntelSystem.Sabotage => "fire", _ => "rocket"
    };

    public void DrawIntel(Pane page)
    {
        List<StationData> stations = IntelSystem.Of(_empire).Where(station => Alive(station.target) != null).OrderByDescending(station => _other != null && station.target == _other.id)
            .ThenByDescending(station => station.op >= 0).ThenByDescending(station => station.depth).ToList();
        List<StationData> known = IntelSystem.Known(_empire).Where(station => Alive(station.owner) != null).OrderByDescending(station => station.depth).ToList();
        int spending = ForeignAidSystem.All.Where(aid => aid.from == _empire.id && aid.kind != ForeignAidSystem.Loan).Sum(aid => aid.amount);
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
            {
                (L("embassy_tab_abroad"), _intelTab == 0, Do(() => _intelTab = 0)), (L("embassy_tab_counter") + " " + known.Count, _intelTab == 1, Do(() => _intelTab = 1))
            },
            ("eye", stations.Count.ToString(), ShellColors.Text, L("embassy_kpi_stations")),
            ("cash_coins", spending > 0 ? "-" + Money(spending) : "0", spending > 0 ? ShellColors.Red : ShellColors.Muted, L("embassy_kpi_aid")));
        DrawBoard(page, top, _intelTab == 0 ? stations : known, stations);
        if (_other == null)
        {
            Nobody(page, top);
            return;
        }
        float width = page.W - Side;
        const float hero = 384f;
        DrawStation(page, Side, top, width, hero, known);
        DrawAid(page, Side, top + hero + Gap, width, page.H - top - hero - Gap);
    }

    private void DrawBoard(Pane page, float top, List<StationData> shown, List<StationData> stations)
    {
        bool abroad = _intelTab == 0;
        SceneCanvas canvas = ModernScenes.Den(Stage, page.H - top);
        int count = Mathf.Min(Pins.Length, shown.Count);
        // 红线画在底图上，照片压着线
        for (int i = 0; i < count; i++)
            canvas.Line((HomePin.x + 34f) / 2f, HomePin.y / 2f, (Pins[i].x + 34f) / 2f, Pins[i].y / 2f, SceneCanvas.Rgb(176, 44, 34), 2);
        Pane stage = canvas.Place(page, 0f, top, Stage, page.H - top);
        for (int i = 0; i < count; i++)
        {
            Empire empire = Alive(abroad ? shown[i].target : shown[i].owner);
            Photo(stage, empire, Pins[i], shown[i].op >= 0 && (abroad || shown[i].blown > 0) ? IntelSystem.OpName(shown[i].op) : L("embassy_station"), shown[i]);
        }
        Photo(stage, _empire, HomePin, null, null);
        if (count == 0)
            stage.Text(L(abroad ? "embassy_no_station" : "embassy_no_spies"), 0f, 200f, stage.W, 30f, ShellColors.Hex(0x50402C), 18f, TextAnchor.MiddleCenter);
        if (shown.Count > count) stage.Text("+" + (shown.Count - count), stage.W - 100f, 390f, 60f, 28f, ShellColors.Hex(0x50402C), 16f, TextAnchor.MiddleRight);
        // 桌上的卷宗：还没设站的国家，国力大的在前
        List<Empire> files = WorldOrderSystem.Sovereigns().Where(state => state != _empire && stations.All(station => station.target != state.id))
            .OrderByDescending(state => state == _other).ThenByDescending(state => state.GetNationalPower()).Take(6).ToList();
        float from = stage.W / 2f - files.Count * 51f;
        for (int i = 0; i < files.Count; i++)
        {
            Empire file = files[i];
            float x = from + i * 102f, y = stage.H - 112f;
            Pane folder = stage.Sub(x, y, 94f, 78f, "File");
            folder.Fill(0f, 8f, 94f, 70f, file == _other ? SceneCanvas.Picked : ShellColors.Edge);
            folder.Fill(2f, 0f, 40f, 12f, ShellColors.Hex(0xC4A268));
            folder.Fill(2f, 10f, 90f, 66f, ShellColors.Hex(0xB08E56));
            folder.Fill(2f, 10f, 90f, 3f, ShellColors.Hex(0xC4A268));
            folder.Flag(file.CoreKingdom, 24f, 18f, 46f);
            folder.Text(file.CoreKingdom.GetKingdomName(), 4f, 53f, 86f, 22f, ShellColors.Hex(0x3C3022), 14f, TextAnchor.MiddleCenter);
            folder.Hit(0f, 0f, 94f, 78f, () => Pick(file), NameOf(file), L("intel_reason_no_station"));
        }
    }

    // 钉在板上的一张照片：旗与一行字，图钉在顶上
    private void Photo(Pane stage, Empire empire, Vector2 at, string note, StationData station)
    {
        float height = note == null ? 58f : 80f;
        bool home = station == null, on = !home && empire == _other;
        Pane photo = stage.Sub(at.x, at.y, 72f, height, "Photo");
        photo.Fill(0f, 0f, 72f, height, on ? SceneCanvas.Picked : ShellColors.Edge);
        photo.Fill(2f, 2f, 68f, height - 4f, home ? ShellColors.Hex(0xCEB064) : ShellColors.Hex(0xE8E0C8));
        photo.Flag(empire.CoreKingdom, 8f, 9f, 56f);
        if (note != null) photo.Text(note, 2f, 52f, 68f, 24f, on ? ShellColors.Hex(0x78221A) : ShellColors.Hex(0x3C3022), 15f, TextAnchor.MiddleCenter);
        photo.Fill(31f, -4f, 10f, 10f, ShellColors.Hex(0xBE2C22));
        photo.Fill(33f, -2f, 4f, 4f, ShellColors.Hex(0xEC826E));
        photo.Hit(0f, 0f, 72f, height, home ? null : () => Pick(empire), NameOf(empire), home ? null : StationNote(station));
    }

    private static string StationNote(StationData station)
    {
        string text = F("embassy_depth", Mathf.RoundToInt(station.depth));
        if (station.op >= 0) text += "\n" + IntelSystem.OpName(station.op) + " · " + Months(IntelSystem.MonthsLeft(station));
        if (station.done > 0) text += "\n" + F("embassy_ops_done", station.done);
        if (station.blown > 0) text += "\n" + F("embassy_ops_blown", station.blown).ColorString("#D98C8C");
        return text;
    }

    private void DrawStation(Pane page, float x, float y, float width, float height, List<StationData> known)
    {
        // 反谍：看他们在本国的站；外站：看本国在那里的站
        StationData station = _intelTab == 0 ? IntelSystem.Station(_empire, _other) : known.FirstOrDefault(item => item.owner == _other.id);
        Pane body = page.NationHero(x, y, width, height, _other.CoreKingdom, NameOf(_other), station == null ? L("embassy_without_station") : F("embassy_depth", Mathf.RoundToInt(station.depth)),
            station == null ? ShellColors.Muted : ShellColors.Cyan, null, 96f);
        if (_intelTab == 1)
        {
            if (station == null)
            {
                body.Empty("eye", L("embassy_no_spies"));
                return;
            }
            body.Line(0f, 4f, body.W, "eye", L("embassy_doing"), station.op >= 0 ? IntelSystem.OpName(station.op) : "—", ShellColors.Text);
            body.Line(0f, 38f, body.W, "compass", L("embassy_done"), station.done.ToString(), ShellColors.Orange);
            body.Line(0f, 72f, body.W, "fire", L("embassy_blown"), station.blown.ToString(), ShellColors.Green);
            Deed(body, 0f, body.H - 40f, body.W, 40f, "envoy", L("embassy_recall"), L("embassy_recall_tip"), EnvoySystem.CanRecall(_empire, _other), () => EnvoySystem.Recall(_empire, _other));
            return;
        }
        float third = (body.W - 12f) / 3f, tile = (body.H - 40f - 38f - 12f) / 2f;
        for (int kind = 0; kind < IntelSystem.Kinds; kind++)
        {
            int op = kind;
            bool on = station != null && (station.op >= 0 ? station.op == kind : _op == kind);
            string block = station == null ? "intel_reason_no_station" : station.op >= 0 ? null : IntelSystem.CanRun(_empire, _other, kind);
            Pane cell = body.Cell(kind % 3 * (third + 6f), kind / 3 * (tile + 6f), third, tile, on);
            cell.Icon(OpIcon(kind), third / 2f - 14f, tile / 2f - 27f, 28f, block != null);
            cell.Text(IntelSystem.OpName(kind), 2f, tile / 2f + 1f, third - 4f, 24f, on ? ShellColors.Gold : block != null ? ShellColors.Locked : ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, third, tile, Do(() => _op = op), IntelSystem.OpName(kind), F("embassy_op_tip", L("intel_op_" + kind + "_tip"), Mathf.RoundToInt(IntelSystem.Need(kind)), Money(IntelSystem.OpCost(_empire, kind))) +
                (block == null ? "" : "\n" + L(block).ColorString("#D98C8C")));
        }
        float line = body.H - 40f - 34f;
        if (station == null)
        {
            body.Line(0f, line, body.W, "cash_coins", L("embassy_station"), "-" + Money(IntelSystem.StationCost(_empire)), ShellColors.Red);
            Deed(body, 0f, body.H - 40f, body.W, 40f, "eye", L("embassy_open_station"), L("embassy_open_station_tip"), IntelSystem.CanOpen(_empire, _other), () => IntelSystem.Open(_empire, _other), false);
            return;
        }
        int chosen = station.op >= 0 ? station.op : _op;
        float chance = IntelSystem.Chance(station, chosen), exposure = IntelSystem.Exposure(station, chosen), half = body.W / 2f;
        foreach ((string icon, float share, Color32 color, float left, string tip) in new[]
                 {
                     ("eye", chance, ShellColors.Green, 0f, "embassy_chance"), ("fire", exposure, ShellColors.Red, half, "embassy_exposure")
                 })
        {
            body.Icon(icon, left, line);
            body.Bar(left + 32f, line + 8f, half - 84f, 12f, (share, color));
            body.Text(Pct(share), left + half - 50f, line, 44f, 28f, color, 15f, TextAnchor.MiddleRight);
            body.Hit(left, line, half - 4f, 28f, null, L(tip), Pct(share));
        }
        const float close = 44f;
        bool busy = station.op >= 0;
        Deed(body, 0f, body.H - 40f, body.W - close - 6f, 40f, "eye", busy ? Months(IntelSystem.MonthsLeft(station)) : L("embassy_run"), "-" + Money(IntelSystem.OpCost(_empire, chosen)),
            IntelSystem.CanRun(_empire, _other, chosen), () => IntelSystem.Run(_empire, _other, chosen), false);
        Pane shut = body.Sub(body.W - close, body.H - 40f, close, 40f, "Close").Style(ShellStyle.ButtonQuiet);
        shut.Icon("lock", close / 2f - 13f, 7f, 26f);
        shut.Hit(0f, 0f, close, 40f, () => Act(IntelSystem.Close(_empire, _other)), L("embassy_close_station"), L("embassy_close_station_tip"));
    }

    private void DrawAid(Pane page, float x, float y, float width, float height)
    {
        Pane card = page.Card(x, y, width, height, L("condition_aid"), "cash_coins", L("label_treasury") + " " + Money(_empire.CoreKingdom.GetMoney()));
        float step = (card.H + 6f) / 3f, tall = step - 6f;
        for (int kind = 0; kind < 3; kind++)
        {
            int aidKind = kind;
            ForeignAidData aid = ForeignAidSystem.Find(_empire, _other, kind);
            bool loan = kind == ForeignAidSystem.Loan;
            Pane row = card.Cell(0f, kind * step, card.W, tall, aid != null);
            row.Icon(kind switch { ForeignAidSystem.Economic => "cash_coins", ForeignAidSystem.Military => "tank", _ => "list" }, 10f, tall / 2f - 14f);
            row.Text(L("embassy_aid_" + kind), 46f, tall / 2f - 25f, 110f, 24f, aid != null ? ShellColors.Gold : ShellColors.Text, 15f);
            string note = aid == null ? "-" + Money(ForeignAidSystem.AmountOf(_empire, kind)) : loan ? F("embassy_owed", Money(aid.owed))
                : "-" + Money(aid.amount) + " · " + Years(Mathf.Max(0, aid.years - Date.getYearsSince(aid.since)));
            row.Text(note, 46f, tall / 2f - 1f, 130f, 24f, loan && aid != null ? ShellColors.Muted : ShellColors.Red, 14f);
            float wide = card.W - 190f;
            string why = aid == null ? ForeignAidSystem.CanGive(_empire, _other, kind) : loan ? "embassy_reason_loan" : null;
            Deed(row, card.W - wide - 8f, tall / 2f - 17f, wide, 34f, aid == null ? "hands" : "broken_chain", L(aid == null ? "embassy_aid_give" : loan ? "embassy_aid_lent" : "embassy_aid_stop"),
                L("embassy_aid_" + kind + "_tip"), why, () => aid == null ? ForeignAidSystem.Give(_empire, _other, aidKind) : ForeignAidSystem.Stop(_empire, _other, aidKind), aid != null);
        }
    }
}
