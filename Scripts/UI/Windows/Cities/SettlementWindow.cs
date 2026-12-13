using System;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.UI.Windows;

// 一处村镇、关城的卡(2026-12-13 起并进城市窗口的村镇页，见 CityOverviewWindow.DrawVillages，这里只画那张卡、留开窗的入口)：
//   名字(可改)、档位(村 → 镇 → 有墙大镇，升降；毡帐的有墙大营围木栅；废墟也能改)、约多少人、完好或毁了几年；
//   生计(务农、伐木、采矿、放牧、打鱼，见 LivelihoodSystem；毡帐的也能改)与一年的出产，林场、矿、牧的官营民营；
//   样式(关城没有)：随所在的城、各文化系的画法、毡帐(见 RuralSettlementSystem.SetStyle)；
//   换个样子(只换这一处的布局种子)、毁弃(完好的毁为废墟，废墟彻底抹去)或重建废墟。手动的一概不设限
public static class SettlementWindow
{
    // 四百宽、四百三十八高的卡里，内容的左边与宽
    internal const float Left = 11f, Width = 378f;

    public static void Open(RuralSettlement settlement)
    {
        if (settlement != null) CityOverviewWindow.OpenSite("s" + settlement.id, RuralSettlementSystem.CityOf(settlement));
    }

    internal static void Tip(string text)
    {
        if (!string.IsNullOrEmpty(text)) WorldTip.showNow(text, false, "top", 3f);
    }

    // 哪座城、哪国的；无主的说无主
    internal static string Owner(City city) => city == null ? LM.Get("settlement_unowned")
        : string.Format(LM.Get("settlement_owner"), city.GetCityName(), city.kingdom?.GetKingdomName() ?? "");

    internal static void Draw(Pane card, RuralSettlement site, Action redraw)
    {
        City city = RuralSettlementSystem.CityOf(site);
        bool ruined = site.ruined_at >= 0d;
        int tier = RuralSettlementSystem.Tier(site), trade = LivelihoodSystem.Of(site);
        void Then(Action act)
        {
            act();
            redraw();
        }

        card.Icon(site.fort ? "tower" : !site.town ? "houses" : site.walled ? "wall" : "market", Left, 12f, 84f, ruined);
        card.Input(106f, 12f, 283f, 32f, RuralSettlementSystem.Label(site), null, text => Then(() => RuralSettlementSystem.Rename(site, text)), 8);
        card.Text(RuralSettlementSystem.TierName(site), 106f, 47f, 180f, 26f, ShellColors.Gold, 16f);
        card.Square(335f, 48f, "\u2212", tier > 0 ? () => Then(() => RuralSettlementSystem.SetTier(site, tier - 1)) : null, LM.Get("settlement_downgrade"));
        card.Square(363f, 48f, "+", tier < RuralSettlementSystem.MaxTier ? () => Then(() => RuralSettlementSystem.SetTier(site, tier + 1)) : null,
            LM.Get("settlement_upgrade"));
        card.Text(Owner(city), 106f, 74f, 283f, 22f, ShellColors.Muted, 14f);

        float at = 106f;
        if (ruined)
            card.Line(Left, at, Width, "broken_chain", LM.Get("city_ruins"), string.Format(LM.Get("settlement_window_ruined"),
                Mathf.Max(0, Date.getYearsSince(site.ruined_at))), ShellColors.Orange);
        else if (site.fort) card.Line(Left, at, Width, "shield", LM.Get("cityw_defence"), $"+{(tier + 1) * 30}%", ShellColors.Green,
            string.Format(LM.Get("fort_window_defense"), (tier + 1) * 30));
        else card.Line(Left, at, Width, "people", LM.Get("cityw_population"), UIHelper.ShortCount(RuralSettlementSystem.PeopleOf(site, city)), ShellColors.Text);
        at += 34f;

        if (trade >= 0)
        {
            // 生计：五行的图标，点哪个改哪行
            string[] icons = { "wheat", "axe", "peaks", "cocoons", "sailboat" };
            card.Text(LM.Get("cityw_trades"), Left, at, 60f, 30f, ShellColors.Text, 15f);
            for (int i = 0; i < LivelihoodSystem.Count; i++)
            {
                int chosen = i;
                card.IconChip(icons[i], Left + 66f + i * 49f, at, i == trade, () => Then(() => RuralSettlementSystem.SetTrade(site, chosen)), LivelihoodSystem.Name(i));
            }
            card.Text(LivelihoodSystem.Name(trade), Left + 316f, at, 62f, 30f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
            at += 34f;
            card.Text(LivelihoodSystem.Describe(site, city), Left, at, Width, 24f, ruined ? ShellColors.Orange : ShellColors.Green, 15f);
            at += 28f;
            if (LivelihoodSystem.IsEnterprise(trade))
            {
                card.Text(LM.Get("cityw_owned_by") + LivelihoodSystem.LevelText(city, trade), Left, at, 180f, 30f, ShellColors.Text, 15f);
                card.Choice(Left + Width, at, (LM.Get("enterprise_state"), site.state, () => Then(() => RuralSettlementSystem.SetState(site, true))),
                    (LM.Get("enterprise_private"), !site.state, () => Then(() => RuralSettlementSystem.SetState(site, false))));
                at += 36f;
            }
        }

        if (!site.fort)
        {
            string current = RuralSettlementSystem.StyleOf(site);
            card.Text($"{LM.Get("settlement_window_style")} \u00b7 {RuralSettlementSystem.StyleName(current)}", Left, at, Width, 24f, ShellColors.Muted, 14f);
            at += 26f;
            const int perRow = 6;
            const float wide = (Width - (perRow - 1) * 5f) / perRow;
            string[] styles = RuralSettlementSystem.Styles;
            for (int i = 0; i < styles.Length; i++)
            {
                string style = styles[i];
                Pane cell = card.Cell(Left + i % perRow * (wide + 5f), at + i / perRow * 41f, wide, 36f, style == current);
                cell.Picture(CityOverviewWindow.StyleIcon(style), (wide - 28f) / 2f, 4f, 28f, 28f);
                cell.Hit(0f, 0f, wide, 36f, () => Then(() => RuralSettlementSystem.SetStyle(site, style)), RuralSettlementSystem.StyleName(style),
                    LM.Get("settlement_style_hint"));
            }
        }

        bool locked = RuralSettlementSystem.Fixed;
        card.Picture(ShellArt.Icon("lock"), Left, 361f, 28f, 28f, !locked);
        card.Hit(Left, 361f, 28f, 28f, null, LM.Get("cityw_fixed"), LM.Get(locked ? "settlement_window_fixed_on" : "settlement_window_fixed_off") + "\n" +
            LM.Get("settlement_window_assign_hint"));
        float part = ruined ? (Width - 12f) / 3f : (Width - 6f) / 2f, left = Left;
        card.Button(LM.Get("settlement_reroll"), left, 393f, part, 34f, () => Then(() => RuralSettlementSystem.Reroll(site)), true, true,
            LM.Get("settlement_reroll"), LM.Get("settlement_window_reroll_hint"));
        left += part + 6f;
        if (ruined)
        {
            card.Button(LM.Get("settlement_rebuild"), left, 393f, part, 34f, () => Then(() => RuralSettlementSystem.Rebuild(site)));
            left += part + 6f;
        }
        card.Button(LM.Get(ruined ? "settlement_erase" : "raze_settlement"), left, 393f, part, 34f, () => Then(() => Tip(RuralSettlementSystem.Raze(site))), true);
    }
}
