using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 公司窗口的「城市」页：左边本国简图(按产值、官办占、家数上色)与各城一排，右边选中那座城各家的份额
public partial class CompanyWindow
{
    // 简图怎么上色：0 产值、1 官办占、2 家数
    private int _cityMapMode;

    private static readonly Color32 CityValueLow = ShellColors.Hex(0x5A4E2A), CityValueHigh = ShellColors.Hex(0xD8AC45),
        CityStateLow = ShellColors.Hex(0x2F4A4E), CityStateHigh = ShellColors.Hex(0x62BFC8);

    // 本城工坊产值里官办(国企)占几成
    private static float StateShare(CityBook book) =>
        book.total <= 0f ? 0f : book.firms.Where(pair => pair.Key.state).Sum(pair => pair.Value.value) / book.total;

    private void SetCityMapMode(int mode)
    {
        _cityMapMode = mode;
        Refresh();
    }

    private void PickCity(long city)
    {
        _cityId = city;
        Refresh();
    }

    private void DrawCities(Pane page)
    {
        var facts = new List<(string, string, Color32, string)>();
        if (_books.Count > 0)
        {
            facts.Add(("city", _books.Count.ToString(), ShellColors.Text, Word("company_cities_sub")));
            facts.Add(("factory", Unit("company_unit_sites", _books.Sum(book => book.firms.Values.Sum(held => held.sites))), ShellColors.Text, LM.Get("company_col_sites")));
            facts.Add(("people", _books.Sum(book => book.firms.Values.Sum(held => held.jobs)).ToString("N0"), ShellColors.Text, LM.Get("company_kpi_jobs")));
        }
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
        {
            (LM.Get("company_col_output"), _cityMapMode == 0, () => SetCityMapMode(0)),
            (Word("company_kpi_state_short"), _cityMapMode == 1, () => SetCityMapMode(1)),
            (Word("company_kpi_count"), _cityMapMode == 2, () => SetCityMapMode(2))
        }, facts.ToArray());
        if (_realm == null || _books.Count == 0)
        {
            Nothing(page, top, "company_none");
            return;
        }
        CityBook chosen = _books.FirstOrDefault(book => book.city.id == _cityId) ?? _books[0];
        const float left = 618f, upper = 452f;
        DrawCityMap(page.Card(0f, top, left, upper, LM.Get("company_page_cities"), CoIcon("page_cities"), null), chosen);
        DrawCityStrip(page.Card(0f, top + upper + 8f, left, page.H - top - upper - 8f, LM.Get("company_col_output"), "factory"), chosen);
        DrawCityDetail(page.Card(left + 8f, top, page.W - left - 8f, page.H - top, chosen.city.GetCityName(), CoIcon("page_cities"), Money(chosen.total), true), chosen);
    }

    private void DrawCityMap(Pane card, CityBook chosen)
    {
        Dictionary<long, CityBook> books = _books.ToDictionary(book => book.city.id);
        var own = new HashSet<long>(_realm.Cities.Select(city => city.id));
        float most = Mathf.Max(1f, _cityMapMode == 2 ? _books.Max(book => book.firms.Count) : _books.Max(book => book.total));
        long picked = chosen.city.id;
        Color32? Tone(City city)
        {
            if (!own.Contains(city.id)) return null;
            if (!books.TryGetValue(city.id, out CityBook book)) return ShellColors.Blank;
            // 开方拉开小城之间的深浅
            return _cityMapMode == 1 ? Color32.Lerp(CityStateLow, CityStateHigh, StateShare(book))
                : Color32.Lerp(CityValueLow, CityValueHigh, Mathf.Sqrt((_cityMapMode == 2 ? book.firms.Count : book.total) / most));
        }
        ShellMap.Cities(card, 0f, 0f, card.W, card.H, "company_cities:" + _realm.Key, _realm.Cities.Select(city => city.kingdom).Where(kingdom => kingdom != null).Distinct().ToList(),
            LM.Get("mini_map_zoom_hint"), Tone, city => own.Contains(city.id) ? city.id : city.kingdom, city => city.id == picked, null, city =>
            {
                string name = city.GetCityName();
                if (!own.Contains(city.id)) return $"{city.kingdom?.GetKingdomName()}  {LM.Get("company_city_map_other")}";
                return books.TryGetValue(city.id, out CityBook book)
                    ? name + "  " + string.Format(Word("company_city_map_hover"), Money(book.total), book.firms.Values.Sum(held => held.sites), book.firms.Count, Pct(StateShare(book)))
                    : name + "  " + Word("company_city_map_empty");
            }, city =>
            {
                if (books.ContainsKey(city.id)) PickCity(city.id);
            });
    }

    // 各城一格：城名、产值条；点选
    private void DrawCityStrip(Pane card, CityBook chosen)
    {
        const float tall = 38f, gap = 5f;
        int rows = (_books.Count + 1) / 2;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows * (tall + gap) - gap, "company_city_strip");
        float wide = (list.W - gap) / 2f, most = Mathf.Max(1f, _books[0].total);
        for (int i = 0; i < _books.Count; i++)
        {
            CityBook book = _books[i];
            bool on = book == chosen;
            Pane cell = list.Cell(i % 2 * (wide + gap), i / 2 * (tall + gap), wide, tall, on);
            cell.Text(book.city.GetCityName(), 10f, 0f, 96f, tall, on ? ShellColors.Gold : ShellColors.Text);
            cell.Bar(110f, tall / 2f - 5f, wide - 110f - 66f, 10f, (book.total / most, Palette[2]));
            cell.Text(Money(book.total), wide - 62f, 0f, 54f, tall, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            long id = book.city.id;
            cell.Hit(0f, 0f, wide, tall, () => PickCity(id));
        }
    }

    // 选中的城：各家占几成的饼、四笔数，各家一行；看厂区、城市窗口
    private void DrawCityDetail(Pane card, CityBook book)
    {
        List<KeyValuePair<CompanyData, Holding>> ranked = book.firms.OrderByDescending(pair => pair.Value.value).ToList();
        float Share(Holding held) => book.total <= 0f ? 0f : held.value / book.total;
        const int radius = 32;
        const float side = (2 * radius + 6) * 2f;
        card.Pie(Slices(ranked.Select(pair => Share(pair.Value)), 5), 0f, 0f, radius, 16, ShellArt.Icon("factory"));
        card.Hit(0f, 0f, side, side, null, book.city.GetCityName(), string.Format(LM.Get("company_city_top_note"), ranked[0].Key.short_name, Pct(Share(ranked[0].Value))));
        float x = side + 12f, width = card.W - x, y = 8f;
        card.Line(x, y, width, "factory", LM.Get("company_col_sites"), Unit("company_unit_sites", ranked.Sum(pair => pair.Value.sites)));
        card.Line(x, y += 31f, width, CoIcon("form_firm"), Word("company_kpi_count"), Unit("company_unit_firms", ranked.Count));
        card.Line(x, y += 31f, width, "people", LM.Get("company_kpi_jobs"), ranked.Sum(pair => pair.Value.jobs).ToString("N0"));
        if (_realm.IsEmpire && !ShopEra)
            card.Line(x, y + 31f, width, "whiteflag", LM.Get("company_kpi_foreign_short"),
                Pct(ranked.Where(pair => pair.Key.foreign_empire_id >= 0).Sum(pair => Share(pair.Value))), ShellColors.Orange);
        else card.Line(x, y + 31f, width, "seal", Word("company_kpi_state_short"), Pct(StateShare(book)), ShellColors.Cyan);

        const float row = 52f, gap = 5f;
        float top = side + 10f, foot = card.H - 34f;
        Pane list = card.Scroll(0f, top, card.W, foot - 8f - top, ranked.Count * (row + gap) - gap, "company_city:" + book.city.id);
        for (int i = 0; i < ranked.Count; i++)
        {
            (CompanyData company, Holding held) = (ranked[i].Key, ranked[i].Value);
            string sites = FactorySystem.Label(held.biggest) + (held.sites > 1 ? $" +{held.sites - 1}" : "");
            DrawFirmRow(list, i * (row + gap), row, company, i < 5 ? Shade(i) : Rest, Pct(Share(held)), null,
                $"{Tag(company).text} · {TradeName(company)}\n{LM.Get("company_col_sites")} {sites}\n{LM.Get("company_col_jobs")} {held.jobs:N0}");
        }
        City city = book.city;
        FactorySite biggest = book.biggest;
        float half = (card.W - 6f) / 2f;
        card.Button(LM.Get("company_city_locate"), 0f, foot, half, 34f, () => Locate(biggest), true, biggest != null);
        card.Button(LM.Get("company_city_window"), half + 6f, foot, half, 34f, () => OpenCityWindow(city));
    }
}
