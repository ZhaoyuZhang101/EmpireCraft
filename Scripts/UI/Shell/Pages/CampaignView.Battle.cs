using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell;

// 单役：兵力消长图(中线往上红、往下蓝，一支军一条带，援军哪月到、各军剩多少)，底下两边的将领与结果
public sealed partial class CampaignView
{
    private static readonly Color32[] Reds = { new(166, 66, 46, 255), new(141, 53, 38, 255), new(110, 42, 32, 255), new(152, 84, 46, 255), new(122, 62, 40, 255) };
    private static readonly Color32[] Blues = { new(63, 90, 134, 255), new(92, 128, 188, 255), new(74, 128, 132, 255), new(80, 96, 150, 255), new(58, 108, 120, 255) };
    private const int Bands = 5;

    // 图上的一条带：一支军，或人少的几支合起来
    private sealed class Band
    {
        public string Name = "";
        public Color32 Color;
        public int[] Men;
        public int First;
    }

    private void DrawOne(Pane page, CampaignWar war, Campaign battle)
    {
        List<Campaign> all = war.battles.OrderBy(item => item.no).ToList();
        int at = all.IndexOf(battle);
        float pager = page.Pager(page.W, 2f, at, all.Count, turn => Set(() => _picked = all[turn].no));
        RealmShell.Head(page.Sub(0f, 0f, page.W - (pager > 0f ? pager + 12f : 0f), 30f, "Head"), new (string, bool, UnityAction)[]
            {
                ("‹ " + LM.Get("campaign_each"), false, () => Set(() => _open = false)), (WarAnnals.TitleOf(war, battle), true, null)
            },
            ("calendar", Say("campaign_months", battle.months), ShellColors.Text, null),
            ("helmet", Say("campaign_first", WarAnnals.Ratio(battle.first_attack, battle.first_defend)), ShellColors.Gold, LM.Get("campaign_first_tip")));
        const float low = 250f;
        float tall = page.H - Top - low - Gap;
        string Role(bool red) => (battle.forward == red ? battle.attacker_name : battle.defender_name) + " " + LM.Get(battle.forward == red ? "campaign_attacking" : "campaign_defending");
        Pane chart = page.Card(0f, Top, page.W, tall, LM.Get("campaign_strength"), "shield",
            Role(true).ColorString(WarDisplay.AttackText) + "   " + Role(false).ColorString(WarDisplay.DefendText));
        if (battle.corps == null || battle.at == null || battle.at.Count == 0) chart.Empty("tablet", LM.Get("campaign_brief_only"));
        else DrawChart(chart, battle);

        float y = page.H - low, middle = 234f, wide = (page.W - middle - 2f * Gap) / 2f;
        DrawSide(page.Card(0f, y, wide, low, Role(true), "swords"), battle, true);
        DrawResult(page.Card(wide + Gap, y, middle, low, LM.Get("campaign_result"), "seal", null, true), battle);
        DrawSide(page.Card(wide + middle + 2f * Gap, y, wide, low, Role(false), "shield"), battle, false);
    }

    // 各军按到场先后排，先到的贴着中线；多出来的并成一条
    private static List<Band> BandsOf(Campaign battle, bool red)
    {
        int columns = battle.at.Count;
        int[] Line(CampaignCorps corps) => Enumerable.Range(0, columns + 1).Select(i => i == columns
            // 末尾一格是打完剩下的；中途走了的是零
            ? corps.men.Count >= columns && corps.men[columns - 1] > 0 ? corps.left : 0 : i < corps.men.Count ? corps.men[i] : 0).ToArray();
        List<CampaignCorps> side = battle.corps.Where(corps => corps.attacking == (battle.forward == red)).OrderByDescending(corps => corps.men.DefaultIfEmpty(0).Max()).ToList();
        List<CampaignCorps> own = side.Take(side.Count > Bands ? Bands - 1 : Bands).ToList(), rest = side.Skip(own.Count).ToList();
        Color32[] tones = red ? Reds : Blues;
        List<Band> bands = own.OrderBy(WarAnnals.Arrival).Select((corps, i) => new Band { Name = corps.name, Color = tones[i % tones.Length], Men = Line(corps), First = Mathf.Max(0, WarAnnals.Arrival(corps)) }).ToList();
        if (rest.Count == 0) return bands;
        var sum = new int[columns + 1];
        foreach (int[] line in rest.Select(Line))
            for (int i = 0; i <= columns; i++) sum[i] += line[i];
        bands.Add(new Band { Name = Say("campaign_rest", rest.Count), Color = tones[Bands - 1], Men = sum, First = Mathf.Max(0, Array.FindIndex(sum, men => men > 0)) });
        return bands;
    }

    // 两格之间怎么走：没到的在前一格末尾一段升上来，别的匀着变
    private static float At(Band band, float x)
    {
        int left = Mathf.Clamp((int)x, 0, band.Men.Length - 2);
        float part = x - left, from = band.Men[left], to = band.Men[left + 1];
        if (from <= 0f) part = Mathf.Clamp01((part - 0.75f) / 0.25f);
        return Mathf.Lerp(from, to, part);
    }

    private static void DrawChart(Pane card, Campaign battle)
    {
        const float head = 26f, foot = 26f;
        int columns = battle.at.Count;
        List<Band> red = BandsOf(battle, true), blue = BandsOf(battle, false);
        float width = card.W, height = card.H - foot;
        var canvas = new SceneCanvas(width, height, ShellColors.Cell);
        int top = (int)(head / 2f) + 2, bottom = canvas.H - 4;
        float peakRed = Mathf.Max(1f, Enumerable.Range(0, columns + 1).Max(i => red.Sum(band => band.Men[i]))), peakBlue = Mathf.Max(1f, Enumerable.Range(0, columns + 1).Max(i => blue.Sum(band => band.Men[i])));
        float unit = (bottom - top) / (peakRed + peakBlue);
        int axis = Mathf.Clamp(top + Mathf.RoundToInt(peakRed * unit), top + 12, bottom - 12);
        for (int x = 0; x < canvas.W; x++)
        {
            float at = x / (float)Mathf.Max(1, canvas.W - 1) * columns;
            foreach (bool up in new[] { true, false })
            {
                float sum = 0f;
                foreach (Band band in up ? red : blue)
                {
                    float men = At(band, at);
                    if (men <= 0f) continue;
                    int from = Mathf.RoundToInt(sum * unit), to = Mathf.RoundToInt((sum + men) * unit);
                    sum += men;
                    if (to <= from) continue;
                    // 靠外的一格提亮，带与带分得开
                    if (up)
                    {
                        canvas.Box(x, axis - to, x, axis - from - 1, band.Color);
                        canvas.Dot(x, axis - to, ShellColors.Shade(band.Color, 1.3f));
                    }
                    else
                    {
                        canvas.Box(x, axis + from + 1, x, axis + to, band.Color);
                        canvas.Dot(x, axis + to, ShellColors.Shade(band.Color, 1.3f));
                    }
                }
            }
        }
        canvas.Across(0, canvas.W - 1, axis, ShellColors.Gold);
        float column = width / columns;
        for (int i = 1; i < columns; i++)
            for (int y = top - 4; y < canvas.H - 1; y += 4) canvas.Dot(Mathf.RoundToInt(i * column / 2f), y, ShellColors.Muted);
        Pane stage = canvas.Place(card, 0f, 0f, width, height);

        // 兵力对比与年月：挤不下的隔几格写一个
        int every = Mathf.Max(1, Mathf.CeilToInt(118f / column));
        for (int i = 0; i < columns; i += every)
        {
            float room = Mathf.Min(column * every, width - i * column);
            stage.Text(N(red.Sum(band => band.Men[i])) + " : " + N(blue.Sum(band => band.Men[i])), i * column, 3f, room, 22f, ShellColors.Gold, 15f, TextAnchor.MiddleCenter);
            card.Text(WarAnnals.Month(battle.at[i]), i * column, height + 3f, room, 22f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        }
        // 带上写名字与到场人数，太薄的不写，悬停里都有
        foreach (bool up in new[] { true, false })
            foreach (Band band in up ? red : blue)
            {
                float middle = band.First + (band.First == 0 ? 0f : 0.05f), below = (up ? red : blue).TakeWhile(other => other != band).Sum(other => At(other, middle)), men = At(band, middle);
                float thick = men * unit * 2f, x = middle * column + 10f, y = up ? (axis - (below + men / 2f) * unit) * 2f : (axis + (below + men / 2f) * unit) * 2f;
                if (thick < 18f || width - x < 60f) continue;
                string text = band.First > 0 ? Say("campaign_band_came", band.Name, N(band.Men[band.First])) : band.Name + " " + N(band.Men[0]);
                stage.Text(text, x, y - 10f, Mathf.Min(width - x - 4f, Pane.TextWidth(text, 15f) + 6f), 20f, ShellColors.Cream, 15f);
            }
        for (int i = 0; i < columns; i++)
        {
            int month = i;
            string Row(Band band) => band.Men[month] > 0 ? band.Name + "  " + N(band.Men[month]) : null;
            stage.Hit(i * column, 0f, column, height, null, WarAnnals.Month(battle.at[i]), string.Join("\n", red.Select(band => Row(band)?.ColorString(WarDisplay.AttackText))
                .Concat(blue.Select(band => Row(band)?.ColorString(WarDisplay.DefendText))).Where(line => line != null)));
        }
    }

    // 一边的各军：统领、番号、老练、从多少打到多少
    private static void DrawSide(Pane card, Campaign battle, bool red)
    {
        List<CampaignCorps> side = battle.corps?.Where(corps => corps.attacking == (battle.forward == red)).OrderByDescending(corps => corps.men.DefaultIfEmpty(0).Max()).ToList();
        if (side == null || side.Count == 0)
        {
            card.Text(Say("campaign_brief", red == battle.forward ? battle.attacker_name : battle.defender_name, N(Peak(battle, red)), N(Lost(battle, red))), 0f, 0f, card.W, card.H, ShellColors.Muted, 15f,
                TextAnchor.MiddleCenter, true);
            return;
        }
        const float tall = 58f, step = 64f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, side.Count * step - 6f, red ? "campaign_red" : "campaign_blue");
        for (int i = 0; i < side.Count; i++)
        {
            CampaignCorps corps = side[i];
            int came = corps.men.Find(men => men > 0);
            Pane row = list.Cell(0f, i * step, list.W, tall);
            row.Fill(2f, 2f, 4f, tall - 4f, red ? RedTone : BlueTone);
            PersonView person = corps.general_id >= 0L || corps.general_identity > 0L ? PersonView.Of(corps.general_id, corps.general_identity) : default;
            if (person.Exists) row.Avatar(person, 11f, 7f, 44f, null, () => ShellPeople.Open(person));
            else row.Icon(corps.id == CampaignRules.Militia ? "people" : "helmet", 19f, 15f);
            float names = Mathf.Min(120f, list.W * 0.34f), x = 64f + names, wide = list.W - x - 10f;
            bool led = !string.IsNullOrEmpty(corps.general);
            row.Text(led ? corps.general : corps.name, 62f, 7f, names, 24f, ShellColors.Text);
            if (led) row.Text(corps.name, 62f, 31f, names, 20f, ShellColors.Muted, 13f);
            row.Bar(x, 14f, wide, 10f, (came > 0 ? Mathf.Clamp01(corps.left / (float)came) : 0f, red ? RedTone : BlueTone));
            if (corps.veteran >= 0) row.Text(LM.Get("corps_veterancy_" + corps.veteran), x, 31f, 60f, 20f, ShellColors.Gold, 13f);
            row.Text(N(came) + " → " + N(corps.left), x + 60f, 31f, wide - 60f, 20f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            row.Hit(56f, 0f, list.W - 56f, tall, null, corps.name, WarAnnals.RealmName(battle, corps) + (led ? " · " + corps.general : "") + "\n" + Say("campaign_lost", N(corps.lost)));
        }
    }

    private void DrawResult(Pane card, Campaign battle)
    {
        int result = battle.end < 0d ? 0 : CampaignRules.Result(battle);
        if (result == 0) card.Icon(battle.end < 0d ? "swords" : "whiteflag", card.W / 2f - 28f, 2f, 56f);
        else Flag(card, result > 0 ? battle.attacker : battle.defender, card.W / 2f - 42f, 2f, 84f);
        card.Text(WarAnnals.OutcomeLine(battle), 0f, 66f, card.W, 28f, ShellColors.Gold, 19f, TextAnchor.MiddleCenter);
        card.Text(WarAnnals.Outcome(battle), 0f, 94f, card.W, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        card.Text(N(Lost(battle, true)), 0f, 118f, card.W / 2f - 18f, 26f, RedInk, 16f, TextAnchor.MiddleRight);
        card.Icon("tablet", card.W / 2f - 14f, 117f);
        card.Text(N(Lost(battle, false)), card.W / 2f + 18f, 118f, card.W / 2f - 18f, 26f, BlueInk, 16f);
        card.Hit(0f, 117f, card.W, 28f, null, LM.Get("campaign_losses"));
        card.Button(LM.Get("campaign_write"), 0f, card.H - 38f, card.W, 36f, () =>
        {
            _chapter = battle.no;
            Turn(true);
        });
    }
}
