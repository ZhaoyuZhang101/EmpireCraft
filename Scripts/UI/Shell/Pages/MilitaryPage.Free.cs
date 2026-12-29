using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 直接改军团(见 CorpsSystem.Free)：选中的军补员、补给、补士气，兵力与战力旁的笔；增派军队的面板
public sealed partial class MilitaryPage
{
    private const int SendSeats = 40;
    private double _sendMen = 20000d, _sendMight;
    private long _sendCity = -1L;

    private static float MightPercent(CorpsData corps) => (CorpsVeterancy.CombatFactor(corps) * CorpsSystem.MightFactor(corps) - 1f) * 100f;

    // 四条读数：兵力、战力后面有笔
    private void DrawReadings(Pane card, float at, float step, Kingdom kingdom, CorpsData corps)
    {
        const float pen = 24f, value = 62f;
        float width = card.W - pen;
        string men = CorpsSystem.ShortStrength(corps.strength) + " / " + CorpsSystem.ShortStrength(corps.full);
        // 随军养着的伤兵(见 CorpsSystem.Wounded)
        if (corps.wounded_men >= 1f) men += "\n" + TextOf("corps_tip_wounded", CorpsSystem.ShortStrength(corps.wounded_men));
        card.Meter(0f, at, width, "helmet", LM.Get("corps_col_strength"), corps.full <= 0f ? 0f : corps.strength / corps.full, ShellArt.Nation(kingdom),
            CorpsSystem.ShortStrength(corps.strength), 62f, value, men);
        card.NumberPen(width - value, at, value + pen, 28f, Mathf.RoundToInt(corps.strength).ToString(), wanted =>
        {
            if (CorpsSystem.SetMen(kingdom, corps, wanted)) _redraw();
            else Say("mil_failed");
        }, LM.Get("mil_edit_men"), men + "\n" + LM.Get("mil_edit_men_tip"));
        card.Meter(0f, at += step, width, "sun", LM.Get("corps_col_org"), corps.org / 100f, OrgColor(corps.org), Mathf.RoundToInt(corps.org).ToString(), 62f, value);
        float might = MightPercent(corps);
        string veteran = TextOf("corps_tip_veterancy_format", CorpsVeterancy.TierName(corps), Mathf.RoundToInt((CorpsVeterancy.CombatFactor(corps) - 1f) * 100f));
        card.Meter(0f, at += step, width, "swords", LM.Get("mil_might"), (might + 100f) / 200f, ShellColors.Purple, EditParts.Signed(might), 62f, value, veteran);
        card.NumberPen(width - value, at, value + pen, 28f, Mathf.RoundToInt(might).ToString(), percent =>
        {
            CorpsSystem.SetMight(corps, percent);
            _redraw();
        }, LM.Get("mil_edit_might"), veteran + "\n" + LM.Get("mil_edit_might_tip"));
        card.Meter(0f, at + step, width, "wheat", LM.Get("corps_tip_supply"), corps.supply, corps.supply < 0.5f ? ShellColors.Red : ShellColors.Gold,
            Mathf.RoundToInt(corps.supply * 100f) + "%", 62f, value, LM.Get("corps_tip_rations") + " " + Mathf.RoundToInt(corps.rations * 100f) + "%");
    }

    private void DrawFills(Pane card, float y, Kingdom kingdom, CorpsData corps)
    {
        const float gap = 6f;
        float wide = (card.W - 2f * gap) / 3f;
        void Fill(int slot, string icon, string key, bool needed, Action fill) => card.IconButton(icon, slot * (wide + gap), y, wide, 32f, () =>
        {
            fill();
            _redraw();
        }, LM.Get(key), LM.Get(needed ? key + "_tip" : "mil_fill_full"), EditParts.Up, needed);
        Fill(0, "helmet", "mil_fill_men", CorpsSystem.Deficit(kingdom, corps) >= 1f, () => CorpsSystem.FillMen(kingdom, corps));
        Fill(1, "wheat", "mil_fill_supply", corps.supply < 0.995f || corps.rations < 0.995f, () => CorpsSystem.FillSupply(corps));
        Fill(2, "sun", "mil_fill_morale", corps.org < 99.5f, () => CorpsSystem.FillMorale(corps));
    }

    // 增派军队：填人数、战力增益，选一座城，当场成军
    private void DrawSend(Pane page, float x, float y, float width, float height)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("mil_send_title"), "seal", null, true);
        page.Square(x + width - 37f, y + 8f, "×", () => Turn(Side.Corps));
        List<City> cities = _realms.SelectMany(kingdom => kingdom.cities).Where(city => city?.data != null && !city.isRekt()).Distinct()
            .OrderByDescending(city => city.getPopulationPeople()).Take(SendSeats).ToList();
        if (cities.Count == 0)
        {
            card.Empty("city", LM.Get("corps_manual_unavailable"));
            return;
        }
        City seat = cities.FirstOrDefault(city => city.data.id == _sendCity) ?? cities[0];
        _sendCity = seat.data.id;

        void Men(double men)
        {
            _sendMen = Math.Max(1d, Math.Min(CorpsSystem.FreeMenMost, Math.Round(men)));
            _redraw();
        }
        void Might(double percent)
        {
            _sendMight = Math.Max(CorpsSystem.MightLeast * 100d, Math.Min(CorpsSystem.MightMost * 100d, Math.Round(percent)));
            _redraw();
        }
        double step = AmountInput.Step(_sendMen, 100d);
        card.Icon("helmet", 0f, 3f);
        card.Hit(0f, 0f, 30f, 34f, null, LM.Get("corps_col_strength"));
        card.NumberField(38f, 0f, 230f, _sendMen.ToString("0"), () => Men(_sendMen - step), () => Men(_sendMen + step), Men);
        card.Icon("swords", 0f, 43f);
        card.Hit(0f, 40f, 30f, 34f, null, LM.Get("mil_might"));
        card.NumberField(38f, 40f, 230f, EditParts.Signed(_sendMight), () => Might(_sendMight - 10d), () => Might(_sendMight + 10d), Might);
        card.Fill(0f, 82f, card.W, 2f, ShellColors.Rule);

        const float row = 40f, top = 90f, foot = 36f;
        Pane list = card.Scroll(0f, top, card.W + 6f, card.H - top - foot - 8f, cities.Count * row, "military_send");
        for (int i = 0; i < cities.Count; i++)
        {
            City city = cities[i];
            Pane cell = list.Cell(0f, i * row, list.W, row - 4f, city == seat);
            cell.Icon("city", 6f, 4f);
            cell.Text(city.GetCityName(), 42f, 0f, cell.W - 150f, row - 4f, city == seat ? ShellColors.Gold : ShellColors.Text);
            cell.Icon("people", cell.W - 100f, 4f);
            cell.Text(UIHelper.ShortCount(city.getPopulationPeople()), cell.W - 68f, 0f, 60f, row - 4f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, cell.W, row - 4f, () =>
            {
                _sendCity = city.data.id;
                _redraw();
            }, city.GetCityName(), city.kingdom.GetKingdomName());
        }
        card.IconButton("seal", 0f, card.H - foot, card.W, foot, () =>
        {
            CorpsData sent = CorpsSystem.Reinforcements(seat.kingdom, seat, _sendMen, _sendMight);
            if (sent == null)
            {
                Say("mil_failed");
                return;
            }
            WorldTip.showNow(TextOf("corps_manual_done", CorpsSystem.Name(sent)), false, "top", 3f);
            _corps = sent.id;
            _side = Side.Corps;
            _redraw();
        }, LM.Get("mil_send_title"), TextOf("mil_send_tip", seat.GetCityName(), CorpsSystem.ShortStrength((float)_sendMen), EditParts.Signed(_sendMight)), "+", red: true);
    }
}
