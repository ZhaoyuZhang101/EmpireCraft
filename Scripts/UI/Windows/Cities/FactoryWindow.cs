using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 一片厂区的卡(2026-12-13 起并进城市窗口的村镇页，同 SettlementWindow)：
//   名字(可改)、大小(小 → 中 → 大，扩建缩建)、合计岗位与年产值、官营民营、经营它的公司；
//   里面每座厂一格(图标、名字、等级，升、降、拆)，没满时末尾一格「+」，点了挑哪一门
//   (手动的不看科技、不要码头，见 FactorySystem 开头；扩建只看出不出地图)；换个样子、拆除
public static class FactoryWindow
{
    // 正在挑添哪一门厂
    internal static bool Adding;

    public static void Open(FactorySite site)
    {
        Adding = false;
        if (site != null) CityOverviewWindow.OpenSite("f" + site.id, FactorySystem.CityOf(site));
    }

    public static Sprite IconOf(string type) => SpriteTextureLoader.getSprite("ui/icons/factories/" + type);

    internal static void Draw(Pane card, FactorySite site, Action redraw)
    {
        const float left = SettlementWindow.Left, width = SettlementWindow.Width;
        City city = FactorySystem.CityOf(site);
        int capacity = FactorySystem.Capacity(site.size);
        void Then(Action act)
        {
            act();
            redraw();
        }

        card.Icon("factory", left, 12f, 84f);
        card.Input(106f, 12f, 283f, 32f, FactorySystem.Label(site), null, text => Then(() => FactorySystem.Rename(site, text)), 8);
        card.Text($"{LM.Get("factory_size_" + site.size)} \u00b7 {site.units.Count}/{capacity}", 106f, 47f, 200f, 26f, ShellColors.Gold, 16f);
        card.Square(335f, 48f, "\u2212", site.size > 1 ? () => Then(() => SettlementWindow.Tip(FactorySystem.Resize(site, site.size - 1))) : null,
            LM.Get("factory_shrink"));
        card.Square(363f, 48f, "+", site.size < FactorySystem.MaxSize
            ? () => Then(() => SettlementWindow.Tip(FactorySystem.Resize(site, site.size + 1, true))) : null, LM.Get("factory_expand"));
        card.Text(SettlementWindow.Owner(city), 106f, 74f, 283f, 22f, ShellColors.Muted, 14f);

        const float half = (width - 8f) / 2f;
        card.Stat(left, 106f, half, 46f, "ingots", LM.Get("cityw_output"), MoneyDisplay.Format(site.units.Sum(FactorySystem.ValueOf)), ShellColors.Gold);
        card.Stat(left + half + 8f, 106f, half, 46f, "people", LM.Get("cityw_posts"), site.units.Sum(FactorySystem.JobsOf).ToString());
        // 官营的利润上缴国库(见 EnterpriseSystem)；换了官民，经营它的公司当场换(见 CompanySystem)
        void Own(bool state)
        {
            if (site.state == state) return;
            site.state = state;
            CompanySystem.Reassign(site);
        }
        float at = 160f;
        CompanyData company = CompanySystem.Of(site);
        if (company != null)
        {
            card.Text(company.name, left, at, 200f, 30f, ShellColors.Gold, 15f);
            card.Hit(left, at, 200f, 30f, () => CompanyWindow.Open(company), company.name, LM.Get("company_open"));
        }
        else card.Text(LM.Get("cityw_owned_by"), left, at, 200f, 30f, ShellColors.Text, 15f);
        card.Choice(left + width, at, (LM.Get("enterprise_state"), site.state, () => Then(() => Own(true))),
            (LM.Get("enterprise_private"), !site.state, () => Then(() => Own(false))));
        at = 198f;

        if (Adding && site.units.Count < capacity) DrawTypes(card, site, city, at, Then);
        else
        {
            Adding = false;
            const float wide = (width - 12f) / 3f, tall = 91f;
            for (int i = 0; i < site.units.Count; i++)
            {
                int index = i;
                FactoryUnit unit = site.units[i];
                Pane cell = card.Cell(left + i % 3 * (wide + 6f), at + i / 3 * (tall + 5f), wide, tall);
                string name = FactorySystem.TypeName(unit.type, city);
                cell.Picture(IconOf(unit.type), 8f, 5f, 34f, 34f);
                cell.Text($"{unit.level}{LM.Get("cityw_grade")}", 46f, 8f, wide - 52f, 28f, ShellColors.Gold, 15f);
                cell.Text(name, 4f, 40f, wide - 8f, 20f, ShellColors.Text, 14f, TextAnchor.MiddleCenter);
                cell.Hit(0f, 0f, wide, 60f, null, name, string.Format(LM.Get("factory_window_unit"), name, unit.level, FactorySystem.JobsOf(unit),
                    Mathf.RoundToInt(FactorySystem.ValueOf(unit))));
                float square = (wide - 88f) / 2f;
                cell.Square(square, 61f, "\u2212", unit.level > 1 ? () => Then(() => FactorySystem.SetLevel(site, index, unit.level - 1)) : null,
                    LM.Get("factory_level_down"));
                cell.Square(square + 31f, 61f, "+", unit.level < FactorySystem.MaxLevel ? () => Then(() => FactorySystem.SetLevel(site, index, unit.level + 1)) : null,
                    LM.Get("factory_level_up"));
                cell.Square(square + 62f, 61f, "\u00d7", () => Then(() => FactorySystem.RemoveUnit(site, index)), LM.Get("factory_unit_remove"));
            }
            if (site.units.Count < capacity)
            {
                int i = site.units.Count;
                Pane cell = card.Cell(left + i % 3 * (wide + 6f), at + i / 3 * (tall + 5f), wide, tall);
                cell.Text("+", 0f, 0f, wide, tall, ShellColors.Gold, 30f, TextAnchor.MiddleCenter);
                cell.Hit(0f, 0f, wide, tall, () => Then(() => Adding = true), LM.Get("cityw_add_unit"));
            }
        }

        if (Adding)
        {
            card.Button(LM.Get("shell_back"), left, 393f, width, 34f, () => Then(() => Adding = false), true);
            return;
        }
        card.Button(LM.Get("settlement_reroll"), left, 393f, half, 34f, () => Then(() => FactorySystem.Reroll(site)), true);
        card.Button(LM.Get("factory_remove"), left + half + 8f, 393f, half, 34f, () => Then(() => SettlementWindow.Tip(FactorySystem.Remove(site))), true);
    }

    // 古代工场在前、各地物产的工场其次、近代厂在后；物产工场的说明按本城时代叫(工业时代以前是糖坊、碾坊……)
    private static void DrawTypes(Pane card, FactorySite site, City city, float at, Action<Action> then)
    {
        bool old = city != null && FactorySystem.EraOf(city) < FactorySystem.IndustrialEra;
        int Group(string type) => FactorySystem.Ancient.Contains(type) ? 0 : FactorySystem.Lasting.Contains(type) ? 1 : 2;
        List<string> types = FactorySystem.AllTypes().OrderBy(Group).ToList();
        const int perRow = 7;
        Pane list = card.Scroll(SettlementWindow.Left, at, SettlementWindow.Width, 188f, (types.Count + perRow - 1) / perRow * 52f, "factory_types");
        float wide = (list.W - (perRow - 1) * 4f) / perRow;
        for (int i = 0; i < types.Count; i++)
        {
            string type = types[i], key = "factory_type_" + type + (Group(type) == 1 && old ? "_old" : "");
            Pane cell = list.Cell(i % perRow * (wide + 4f), i / perRow * 52f, wide, 48f);
            cell.Picture(IconOf(type), (wide - 36f) / 2f, 6f, 36f, 36f);
            cell.Hit(0f, 0f, wide, 48f, () => then(() =>
            {
                SettlementWindow.Tip(FactorySystem.AddUnit(site, type));
                Adding = false;
            }), LM.Get(key), LM.Has(key + "_description") ? LM.Get(key + "_description") : "");
        }
    }
}
