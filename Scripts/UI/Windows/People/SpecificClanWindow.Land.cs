using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 田产：左边舆图，占地越多颜色越深、郡望描金；右上各城田产，右下族众住在哪几座城。点一行或点图上的城，两边一起亮
public partial class SpecificClanWindow
{
    private long _landCity = -1L;

    private void DrawLand(Pane page)
    {
        List<ClanLandHoldingView> holdings = LandEconomySystem.GetSpecificClanHoldings(_sc).OrderByDescending(holding => holding.Share).ToList();
        List<(City city, int recorded, int unrecorded)> places = GentrySystem.PopulationPlaces(_sc, _living)
            .OrderByDescending(place => place.recorded + place.unrecorded).ToList();
        City seat = GentrySystem.IsLanded(_sc) ? GentrySystem.Seat(_sc) : null;
        int kin = places.Sum(place => place.recorded + place.unrecorded);
        RealmShell.Head(page, new (string, bool, UnityAction)[] { (seat != null ? GentrySystem.JunWang(_sc) : _sc.GetDisplayName(), true, null) },
            ("farmland", holdings.Sum(holding => holding.Share).ToString("0.#") + "%", ShellColors.Green, LM.Get("clan_overview_land_total")),
            ("city", holdings.Count.ToString(), ShellColors.Text, string.Format(LM.Get("clan_kpi_cities"), holdings.Count)),
            ("people", UIHelper.ShortCount(kin), ShellColors.Gold, PopulationHint() ?? LM.Get("clan_card_spread")));

        var shares = new Dictionary<City, float>();
        foreach (ClanLandHoldingView holding in holdings)
            if (holding.City != null) shares[holding.City] = holding.Share;
        Dictionary<City, int> people = places.Where(place => place.city != null).GroupBy(place => place.city)
            .ToDictionary(group => group.Key, group => group.Sum(place => place.recorded + place.unrecorded));
        List<Kingdom> focus = shares.Keys.Concat(people.Keys).Select(city => Usable(city.kingdom)).Where(kingdom => kingdom != null).Distinct().ToList();

        const float left = 606f, right = left + Gap;
        float width = page.W - right, half = (BodyH - Gap) / 2f;
        Pane map = page.Card(0f, Top, left, BodyH, LM.Get("clan_card_land"), "farmland");
        if (focus.Count == 0) map.Empty("farmland", LM.Get("clan_overview_no_land"));
        else
            ShellMap.Cities(map, 0f, 0f, map.W, map.H, "clan_land", focus, null, city =>
                {
                    if (shares.TryGetValue(city, out float share)) return Color32.Lerp(ShellColors.Hex(0x3E5A34), ShellColors.Green, Mathf.Clamp01(share / 40f));
                    return people.ContainsKey(city) ? ShellColors.Hex(0x5C4A2A) : (Color32?)null;
                }, ringed: city => city.getID() == _landCity, mark: city => city == seat ? ShellArt.Icon("gentry") : null,
                tell: city => city.GetCityName() + (shares.TryGetValue(city, out float part) ? $" · {part:0.#}%" : "") +
                              (people.TryGetValue(city, out int lives) ? " · " + string.Format(LM.Get("clan_kpi_people"), lives) : ""),
                pick: PickCity);

        Pane lands = page.Card(right, Top, width, half, LM.Get("clan_card_land"), "farmland", holdings.Count.ToString());
        if (holdings.Count == 0) lands.Text(LM.Get("clan_overview_no_land"), 0f, 0f, lands.W, lands.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else
        {
            float most = Mathf.Max(1f, holdings[0].Share);
            CityRows(lands, "clan_land", holdings.Select(holding => (holding.City, holding.CityName, holding.KingdomName + " · " +
                string.Format(LM.Get("clan_overview_city_rank"), holding.Rank), holding.Share / most, holding.Share.ToString("0.#") + "%")).ToList(), ShellColors.Green);
        }
        Pane spread = page.Card(right, Top + half + Gap, width, half, LM.Get("clan_card_spread"), "people", UIHelper.ShortCount(kin));
        if (kin == 0) spread.Text(LM.Get("label_none"), 0f, 0f, spread.W, spread.H, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else
        {
            float most = Mathf.Max(1f, places[0].recorded + places[0].unrecorded);
            CityRows(spread, "clan_spread", places.Select(place => (place.city, place.city?.GetCityName() ?? LM.Get("clan_population_unknown"),
                place.unrecorded > 0 ? LM.Get("clan_population_places_hint") : Usable(place.city?.kingdom)?.GetKingdomName() ?? "",
                (place.recorded + place.unrecorded) / most, UIHelper.ShortCount(place.recorded + place.unrecorded))).ToList(), ShellColors.Gold);
        }
    }

    private void CityRows(Pane card, string keep, List<(City city, string name, string note, float share, string value)> rows, Color32 color)
    {
        const float step = 36f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, rows.Count * step, keep);
        for (int i = 0; i < rows.Count; i++)
        {
            (City city, string name, string note, float share, string value) = rows[i];
            bool live = city?.data != null && city.isAlive();
            Pane row = list.Cell(0f, i * step, list.W, step - 5f, live && city.getID() == _landCity);
            row.Text(name, 8f, 0f, 112f, row.H, ShellColors.Text, 15f);
            row.Bar(124f, (row.H - 10f) / 2f, row.W - 224f, 10f, (Mathf.Clamp01(share), color));
            row.Text(value, row.W - 94f, 0f, 58f, row.H, color, 15f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, row.W - 34f, row.H, live ? () => PickCity(city) : null, name + " " + value, note);
            if (!live) continue;
            row.Icon("city", row.W - 30f, (row.H - 24f) / 2f, 24f);
            row.Hit(row.W - 32f, 0f, 32f, row.H, () => MetaType.City.getAsset().selectAndInspect(city), name, LM.Get("court_page_view"));
        }
    }

    private void PickCity(City city)
    {
        long id = city.getID();
        _landCity = _landCity == id ? -1L : id;
        Refresh();
    }
}
