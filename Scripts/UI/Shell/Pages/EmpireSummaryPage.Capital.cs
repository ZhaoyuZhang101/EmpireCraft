using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 自选都城(见 DirectCapital)：疆域图下面一条写着眼下的都城，点了把疆域卡换成选城的名单，选好按下当场迁
public sealed partial class EmpireSummaryPage
{
    private const int SeatRows = 60;
    // 迁的是中央的都
    private Kingdom Throne => _empire.CoreKingdom ?? _realm;
    private bool _moving;
    private long _seat = -1L;
    private string _seatSearch = "";

    // 眼下的都城，右边一支笔
    private void DrawCapitalBar(Pane pane, float x, float y, float width, float height)
    {
        City capital = Throne.capital;
        // 藩国：右半写宗主国，点了看宗主(用户 2026-12-24 "界面里面也没有任何宗主国的影子")
        if (VassalCourt.LordOf(Throne)?.CoreKingdom is { } lord && lord != Throne && PageBits.Alive(lord))
        {
            float half = (width - 6f) / 2f;
            DrawLord(pane, x + half + 6f, y, half, height, lord);
            width = half;
        }
        Pane cell = pane.Cell(x, y, width, height);
        cell.Icon("palace", 8f, (height - 26f) / 2f, 26f);
        cell.Text(capital?.data == null ? LM.Get("label_none") : capital.GetCityName(), 42f, 0f, width - 80f, height, ShellColors.Gold);
        // 没有都城的(朝廷寄居在别人那里)没有都可迁
        if (capital?.data == null) return;
        cell.Icon("brush", width - 30f, (height - 20f) / 2f, 20f);
        cell.Hit(0f, 0f, width, height, () => Moving(true), LM.Get("capital_move_title"), LM.Get("capital_move_open_tip"));
    }

    private static void DrawLord(Pane pane, float x, float y, float width, float height, Kingdom lord)
    {
        Pane cell = pane.Cell(x, y, width, height);
        string label = LM.Get("empire_overlord");
        float wide = Pane.TextWidth(label) + 4f;
        cell.Flag(lord, 8f, (height - 23f) / 2f, 32f);
        cell.Text(lord.GetKingdomFullName(), 48f, 0f, width - wide - 60f, height, ShellColors.Gold);
        cell.Text(label, width - wide - 8f, 0f, wide, height, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        cell.Hit(0f, 0f, width, height, () => KingdomOverviewWindow.Open(lord), label, lord.GetKingdomFullName());
    }

    private void Moving(bool on)
    {
        _moving = on;
        _seat = -1L;
        _seatSearch = "";
        _redraw();
    }

    private void DrawMove(Pane page, float x, float y, float width, float height)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("capital_move_title"), "palace", null, true);
        page.Square(x + width - 37f, y + 8f, "×", () => Moving(false));
        List<City> all = DirectCapital.Seats(Throne);
        if (all.Count == 0)
        {
            card.Empty("city", LM.Get("capital_move_none"));
            return;
        }
        card.Icon("eye", 0f, 3f);
        UnityEngine.UI.InputField field = null;
        field = card.Input(38f, 0f, card.W - 38f, 34f, _seatSearch, LM.Get("capital_move_search"), typed =>
        {
            string text = typed?.Trim() ?? "";
            if (text == _seatSearch) return;
            _seatSearch = text;
            if (field.gameObject.activeInHierarchy) field.Later(() => _redraw());
            else _redraw();
        });
        List<City> cities = all.Where(city => _seatSearch.Length == 0 ||
            city.GetCityName().IndexOf(_seatSearch, global::System.StringComparison.OrdinalIgnoreCase) >= 0).Take(SeatRows).ToList();
        City chosen = cities.FirstOrDefault(city => city.data.id == _seat);

        const float row = 40f, top = 42f, foot = 36f;
        Pane list = card.Scroll(0f, top, card.W + 6f, card.H - top - foot - 8f, cities.Count * row, "capital_move:" + _seatSearch);
        for (int i = 0; i < cities.Count; i++)
        {
            City city = cities[i];
            Pane cell = list.Cell(0f, i * row, list.W, row - 4f, city == chosen);
            cell.Icon("city", 6f, 4f);
            float name = (cell.W - 150f) / 2f;
            cell.Text(city.GetCityName(), 42f, 0f, name, row - 4f, city == chosen ? ShellColors.Gold : ShellColors.Text);
            // 成员国的城写明是谁的，迁过去要先划归中央
            if (city.kingdom != Throne) cell.Text(city.kingdom.GetKingdomName(), 42f + name, 0f, name, row - 4f, ShellColors.Orange, 14f);
            cell.Icon("people", cell.W - 100f, 4f);
            cell.Text(UIHelper.ShortCount(city.getPopulationPeople()), cell.W - 68f, 0f, 60f, row - 4f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, cell.W, row - 4f, () =>
            {
                _seat = city.data.id;
                _redraw();
            }, city.GetCityName(), city.kingdom == Throne ? null : string.Format(LM.Get("capital_move_member_tip"), city.kingdom.GetKingdomName()));
        }
        card.IconButton("palace", 0f, card.H - foot, card.W, foot, () =>
        {
            if (DirectCapital.Move(Throne, chosen))
            {
                WorldTip.showNow(string.Format(LM.Get("capital_move_done"), chosen.GetCityName()), false, "top", 3f);
                Moving(false);
            }
            else WorldTip.showNow(LM.Get("mil_failed"), false, "top", 3f);
        }, LM.Get("capital_move_title"), chosen == null ? LM.Get("capital_move_pick") : $"{Throne.capital?.GetCityName()} → {chosen.GetCityName()}",
            enabled: chosen != null, red: true);
    }
}
