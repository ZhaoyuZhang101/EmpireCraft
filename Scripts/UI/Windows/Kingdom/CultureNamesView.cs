using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using EmpireCraft.Scripts.UI.Shell;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 给每种文化各配一个法理名(见 CultureNames)：一种文化一行，空着就是没配；眼下的文化排最前、描金。
// 帝国法理窗口的「各文化名」页与法理台共用
public static class CultureNamesView
{
    private const float RowHeight = 42f;

    public static void Draw(Pane card, float x, float y, float width, float height, int columns, object group, Action<string, string> commit, string scrollKey)
    {
        string now = CultureNames.CultureOf(group);
        List<string> cultures = CultureService.CultureKeys.Where(CultureService.IsValidCulture).OrderByDescending(culture => culture == now)
            .ThenByDescending(culture => CultureNames.Of(group, culture) != null).ThenBy(culture => culture.GetCultureTranslate()).ToList();
        int rows = (cultures.Count + columns - 1) / columns;
        Pane list = card.Scroll(x, y, width, height, rows * RowHeight, scrollKey);
        float cell = (list.W - 6f * (columns - 1)) / columns, label = columns > 1 ? 130f : 92f;
        for (int i = 0; i < cultures.Count; i++)
        {
            string culture = cultures[i], name = CultureNames.Of(group, culture);
            bool current = culture == now;
            if (current && name == null) name = group is KingdomTitle title ? title.data.name : EmpireCoreManager.GetDisplayName((EmpireCore)group);
            Pane row = list.Cell(i % columns * (cell + 6f), i / columns * RowHeight, cell, RowHeight - 6f, current);
            row.Picture(CultureIcons.Get(culture) ?? ShellArt.Icon("open_book"), 6f, 5f, 26f, 26f);
            row.Text(culture.GetCultureTranslate(), 38f, 0f, label, RowHeight - 6f, current ? ShellColors.Gold : name == null ? ShellColors.Muted : ShellColors.Text, 15f);
            row.Input(42f + label, 3f, cell - label - 48f, 30f, name ?? "", LM.Get("culture_name_unset"), value =>
            {
                value = value?.Trim() ?? "";
                if (value != (name ?? "")) commit(culture, value);
            });
        }
    }
}
