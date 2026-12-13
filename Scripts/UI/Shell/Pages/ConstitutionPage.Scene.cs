using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 宪法·宪章(参考稿 f10)：一张羊皮纸，一条一行，各选项排开，火漆印盖在现行的那一项上，一条红线串下来；点别的选项就改
public sealed partial class ConstitutionPage
{
    private const int PerSheet = 10;
    private int _sheet;

    private void DrawCharter(Pane page, float top, float height)
    {
        string[] rows = ConstitutionSystem.EditableRows;
        int sheets = (rows.Length + PerSheet - 1) / PerSheet;
        _sheet = Mathf.Clamp(_sheet, 0, sheets - 1);
        string[] here = rows.Skip(_sheet * PerSheet).Take(PerSheet).ToArray();
        const float width = SceneParts.StageWidth, first = 92f;
        float step = (height - first - 44f) / PerSheet;

        var canvas = new SceneCanvas(width, height, SceneCanvas.Rgb(44, 34, 26));
        int bottom = canvas.H - 1;
        canvas.Planks(0, 0, canvas.W, bottom, SceneCanvas.Rgb(58, 42, 30), 12, 60);
        canvas.Glow(165f, 150f, 190f, strength: 60);
        Color32 paper = SceneCanvas.Rgb(212, 194, 150), rule = SceneCanvas.Rgb(168, 140, 92);
        // 毛边的纸
        for (int y = 10; y <= bottom - 10; y++)
        {
            int left = 18 + (y * 7 / 5) % 3, right = canvas.W - 19 - (y * 11 / 7) % 3;
            canvas.Across(left + 4, right + 4, y + 4, SceneCanvas.Rgb(22, 16, 12));
        }
        for (int y = 10; y <= bottom - 10; y++)
        {
            int left = 18 + (y * 7 / 5) % 3, right = canvas.W - 19 - (y * 11 / 7) % 3;
            canvas.Across(left, right, y, SceneCanvas.Shade(paper, y < 14 ? 1.08f : y > bottom - 15 ? 0.9f : 1f));
        }
        canvas.Frame(26, 17, canvas.W - 27, bottom - 17, rule);
        canvas.Frame(28, 19, canvas.W - 29, bottom - 19, SceneCanvas.Rgb(190, 166, 118));
        foreach (int x in new[] { 26, canvas.W - 27 })
            foreach (int y in new[] { 17, bottom - 17 })
            {
                canvas.Box(x - 3, y - 3, x + 3, y + 3, rule);
                canvas.Box(x - 1, y - 1, x + 1, y + 1, paper);
            }
        // 现行各条的落点，用红线串起来
        var spots = new List<(string row, string value, List<string> options, int at, float x, float y)>();
        const float from = 216f, until = 600f;
        for (int i = 0; i < here.Length; i++)
        {
            string row = here[i], value = ConstitutionSystem.CurrentValue(_constitution.clauses, row);
            List<string> options = ConstitutionSystem.Options(_empire, row);
            int at = options.IndexOf(value);
            // 选项多的只摆现行的和前后两个
            if (options.Count > 4)
            {
                int start = Mathf.Clamp(at - 1, 0, options.Count - 3);
                options = options.GetRange(start, 3);
                at = options.IndexOf(value);
            }
            float each = (until - from) / Mathf.Max(1, options.Count), x = at < 0 ? (from + until) / 2f : from + (at + 0.5f) * each;
            spots.Add((row, value, options, at, x, first + (i + 0.5f) * step));
        }
        foreach ((string row, string _, List<string> _, int _, float _, float y) in spots)
            if (row == _clause) canvas.Box(30, Mathf.RoundToInt((y - step / 2f) / 2f) + 1, canvas.W - 31, Mathf.RoundToInt((y + step / 2f) / 2f) - 1, new Color32(165, 67, 47, 46));
        for (int i = 0; i < spots.Count; i++)
        {
            if (i > 0) canvas.Across(32, canvas.W - 33, Mathf.RoundToInt((spots[i].y - step / 2f) / 2f), new Color32(168, 140, 92, 130));
            if (i > 0) canvas.Line(spots[i - 1].x / 2f, spots[i - 1].y / 2f, spots[i].x / 2f, spots[i].y / 2f, SceneCanvas.Rgb(141, 53, 38), 2);
        }
        foreach ((string _, string value, List<string> options, int _, float x, float y) in spots) Wax(canvas, Mathf.RoundToInt(x / 2f), Mathf.RoundToInt(y / 2f), options.Count == 0);

        Pane stage = canvas.Place(page, 0f, top, width, height);
        Color32 ink = ShellColors.Hex(0x3A2416), faint = ShellColors.Hex(0x6B5436);
        stage.Text(_constitution.name, 70f, 46f, 360f, 36f, ShellColors.Hex(0x4A2A18), 25f);
        if (sheets > 1)
            stage.Pager(width - 70f, 50f, _sheet, sheets, sheet =>
            {
                _sheet = sheet;
                _clause = rows[sheet * PerSheet];
                _redraw();
            });
        foreach ((string row, string value, List<string> options, int at, float x, float y) in spots)
        {
            float high = y - step / 2f;
            stage.Hit(60f, high, 560f, step, () => Choose(row), Name(row), ConstitutionSystem.ValueText(row, value) + (options.Count == 0 ? L("constitution_readonly_mark") : "") +
                (Hinted.Contains(row) ? "\n\n" + L($"constitution_{row}_hint") : ""));
            Pane mark = stage.Sub(68f, y - 17f, 34f, 34f, "Mark");
            mark.Fill(0f, 0f, 34f, 34f, ShellColors.Hex(0x3A2A1C));
            mark.Icon(Icons.TryGetValue(row, out string icon) ? icon : "edict", 3f, 3f);
            stage.Text(Name(row), 110f, high, 102f, step, ink, 17f);
            float each = (until - from) / Mathf.Max(1, options.Count);
            for (int i = 0; i < options.Count; i++)
            {
                if (i == at) continue;
                string option = options[i], text = Short(row, option);
                float wide = Mathf.Min(each - 10f, Pane.TextWidth(text, 14f) + 16f), left = from + (i + 0.5f) * each - wide / 2f;
                Pane chip = stage.Sub(left, y - 13f, wide, 26f, "Option");
                chip.Fill(0f, 0f, wide, 26f, ShellColors.Hex(0xA88C5C));
                chip.Fill(2f, 2f, wide - 4f, 22f, ShellColors.Hex(0xD4C296));
                chip.Text(text, 3f, 0f, wide - 6f, 26f, faint, 14f, TextAnchor.MiddleCenter);
                chip.Hit(0f, 0f, wide, 26f, () => Amend(row, option), ConstitutionSystem.ValueText(row, option), L("constitution_tab_clauses"));
            }
            // 火漆印上的字：长的压小，再长的写到旁边
            string now = Short(row, value);
            float seal = Pane.TextWidth(now, 14f);
            if (seal <= 46f) stage.Text(now, x - 30f, y - 14f, 58f, 26f, ShellColors.Hex(0xFFE3B0), 14f, TextAnchor.MiddleCenter);
            else
            {
                float wide = Mathf.Min(each - 4f, seal + 12f);
                Pane band = stage.Sub(x - wide / 2f, y - 12f, wide, 24f, "Band");
                band.Fill(0f, 0f, wide, 24f, ShellColors.Hex(0x54120E));
                band.Fill(1f, 1f, wide - 2f, 22f, options.Count == 0 ? ShellColors.Hex(0x5C4A3A) : ShellColors.Hex(0x9E281E));
                band.Text(now, 3f, 0f, wide - 6f, 24f, ShellColors.Hex(0xFFE3B0), 14f, TextAnchor.MiddleCenter);
            }
            stage.Hit(x - 30f, y - 22f, 60f, 44f, () => Choose(row), ConstitutionSystem.ValueText(row, value));
            if (!ConstitutionSystem.IsPlayerLocked(_empire, row)) continue;
            // 随制度变的条款点一下锁就交还制度；别的手定了就是手定
            bool derived = ConstitutionSystem.IsDerived(row);
            stage.Icon("lock", 606f, y - 12f, 24f);
            stage.Hit(604f, y - 14f, 28f, 28f, derived ? () =>
            {
                _clause = row;
                ConstitutionSystem.ReleaseLock(_empire, row);
                _redraw();
            } : null, L("constitution_locked"), derived ? L("constitution_release") : null);
        }
    }

    // 一枚火漆印；改不得的条款是灰泥印
    private static void Wax(SceneCanvas canvas, int x, int y, bool dull)
    {
        Color32 red = dull ? SceneCanvas.Rgb(112, 92, 74) : SceneCanvas.Rgb(158, 40, 30);
        canvas.Oval(x + 1, y + 1, 14f, 14f, SceneCanvas.Shade(red, 0.52f));
        canvas.Oval(x, y, 13.5f, 13.5f, red);
        canvas.Oval(x, y, 10.5f, 10.5f, SceneCanvas.Shade(red, 0.8f));
        for (int i = 0; i < 12; i++)
        {
            float angle = (190f + i * 7f) * Mathf.Deg2Rad;
            canvas.Dot(Mathf.RoundToInt(x + Mathf.Cos(angle) * 12f), Mathf.RoundToInt(y + Mathf.Sin(angle) * 12f), SceneCanvas.Shade(red, 1.5f));
        }
    }
}
