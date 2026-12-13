using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 族群文化：给每个文明种族指定文化模板。左边各族群一格(图标、名字、现在用哪种文化)，点一个；右边点一种文化就赋予它。
// 「注入文化」按现在的搭配给地图上已有的文化补上模板
public class CultureSpeciesPairWindow : ShellWindow<CultureSpeciesPairWindow>
{
    // 从哪个文化的窗口过来的(左栏抬头用)；从工具栏直接打开为空
    private static string _pendingCulture = "";
    private string _culture = "", _search = "", _selected = "";

    public static void Open(string culture)
    {
        _pendingCulture = culture ?? "";
        ScrollWindow.showWindow(nameof(CultureSpeciesPairWindow));
    }

    protected override void OnOpen()
    {
        _culture = _pendingCulture;
        _pendingCulture = "";
        _selected = _search = "";
    }

    protected override void DrawRail() => CultureNav.Draw(Shell, _culture, CultureNav.Species);

    private static string CultureOf(string species) => ConfigData.speciesCulturePair.TryGetValue(species, out string culture) ? culture ?? "" : "";

    private void Select(string species)
    {
        _selected = _selected == species ? "" : species;
        Refresh();
    }

    protected override void DrawPage(Pane page)
    {
        page.Search(0f, 0f, 260f, _search, LM.Get("culture_pair_search"), text =>
        {
            _search = text;
            Refresh();
        });
        float button = Pane.TextWidth(LM.Get("insert_all_culture"), 15f) + 60f;
        page.Button(LM.Get("insert_all_culture"), page.W - button, 0f, button, 30f, InsertAllCulture, true, true, LM.Get("insert_all_culture"),
            LM.Get("insert_all_culture_description"), 15f);

        const float top = 38f;
        float left = Mathf.Round(page.W * 0.56f);
        List<ActorAsset> species = ConfigData.AllCivSpecies.Where(asset => _search == "" || asset.id.Contains(_search) ||
            asset.getLocalizedName().IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        DrawSpecies(page.Card(0f, top, left, page.H - top, LM.Get("culture_pair_species"), "people", species.Count.ToString()), species);
        float x = left + 8f;
        ActorAsset chosen = string.IsNullOrEmpty(_selected) ? null : AssetManager.actor_library.get(_selected);
        DrawCultures(page.Card(x, top, page.W - x, page.H - top,
            chosen == null ? LM.Get("culture_pair_pick") : string.Format(LM.Get("culture_pair_give"), chosen.getLocalizedName()),
            chosen == null ? ShellArt.Icon("open_book") : chosen.getSpriteIcon(), null, chosen != null), chosen);
    }

    private void DrawSpecies(Pane card, List<ActorAsset> species)
    {
        if (species.Count == 0)
        {
            card.Empty("people", LM.Get("label_none"));
            return;
        }
        const int columns = 3;
        const float tall = 60f, gap = 6f;
        int rows = (species.Count + columns - 1) / columns;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows * (tall + gap) - gap, "species:list");
        float width = (list.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < species.Count; i++)
        {
            ActorAsset asset = species[i];
            string culture = CultureOf(asset.id);
            bool known = !string.IsNullOrEmpty(culture), on = asset.id == _selected;
            Pane cell = list.Cell(i % columns * (width + gap), i / columns * (tall + gap), width, tall, on);
            cell.Picture(asset.getSpriteIcon(), 8f, 12f, 36f, 36f);
            cell.Text(asset.getLocalizedName(), 52f, 8f, width - 94f, 22f, on ? ShellColors.Gold : ShellColors.Text);
            cell.Text(known ? culture.GetCultureTranslate() : LM.Get("culture_pair_unset"), 52f, 31f, width - 94f, 20f, known ? ShellColors.Muted : ShellColors.Orange, 14f);
            if (known) cell.Picture(CultureIcons.Get(culture), width - 38f, 14f, 32f, 32f);
            cell.Hit(0f, 0f, width, tall, () => Select(asset.id));
        }
    }

    private void DrawCultures(Pane card, ActorAsset chosen)
    {
        string now = chosen == null ? "" : CultureOf(chosen.id);
        List<string> cultures = ConfigData.currentExistCulture.OrderBy(culture => culture.GetCultureTranslate(), StringComparer.Ordinal).ToList();
        const int columns = 4;
        const float tall = 88f, gap = 6f;
        int rows = (cultures.Count + columns - 1) / columns;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, rows * (tall + gap) - gap, "species:cultures");
        float width = (list.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < cultures.Count; i++)
        {
            string culture = cultures[i];
            list.Tile(i % columns * (width + gap), i / columns * (tall + gap), width, tall, CultureIcons.Get(culture), culture.GetCultureTranslate(), null, null,
                culture == now, true, () => SetCulture(culture), chosen == null ? LM.Get("culture_pair_pick") : null, 44f);
        }
    }

    private void SetCulture(string culture)
    {
        if (string.IsNullOrEmpty(_selected))
        {
            WorldTip.showNow("please_select_species_first", true, "top", 3f, "#F3961F");
            return;
        }
        ConfigData.speciesCulturePair[_selected] = culture;
        SavePairs();
        WorldTip.showNow("set_culture_complete", true, "top", 3f, "#F3961F");
        Refresh();
    }

    private static void SavePairs()
    {
        try
        {
            string parentFolder = Directory.GetParent(ModClass._declare.FolderPath)?.FullName;
            if (parentFolder == null) return;
            File.WriteAllText(Path.Combine(parentFolder, "CultureSpeciesPairPlayerConfig.json"),
                JsonConvert.SerializeObject(ConfigData.speciesCulturePair, Formatting.Indented));
            LogService.LogInfo("储存用户文化配置数据成功");
        }
        catch (Exception e)
        {
            LogService.LogError($"储存用户文化配置数据失败: {e}");
        }
    }

    public void InsertAllCulture()
    {
        foreach (Culture culture in World.world.cultures)
        {
            if (culture.species_id == "") continue;
            string cultureName = OverallHelperFunc.GetCultureFromSpecies(culture.species_id);
            if (!OnomasticsRule.ALL_CULTURE_RULE.ContainsKey(cultureName)) continue;
            CulturePatch.insertCultureTemplate(culture, cultureName);
        }
    }
}
