using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.General.UI.Window.Layout;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Components;

// 左栏目录里的一项：Id 是页名(选中与返回都按它认)；Leaves = 点了另开一个窗口(行尾画"›")，否则在本窗口里换右栏
public sealed class RailNavItem
{
    public string Id, Label, Count, Tip;
    public Sprite Icon;
    public UnityAction Open;
    public bool Leaves;
    // 数目是要紧事：画成红底
    public bool Alarm;
    public bool Visible = true;
}

// 左栏归类目录(帝国窗口、国情窗口共用；用户 2026-12-13 "ui 的层级逻辑不清晰")：
// 以前帝国窗口十七个只有图标的侧边页签、国情窗口一长串去处，都要一个个悬停才知道是什么。
// 现在图标带名字、按国政 / 朝堂 / 对外 / 民生 / 传承归类，两个窗口同一件事在同一类、叫同一个名字
public static class RailNav
{
    public const string State = "rail_nav_state", Court = "rail_nav_court", Foreign = "rail_nav_foreign",
        Livelihood = "rail_nav_livelihood", Legacy = "rail_nav_legacy";

    // 一类的小标题高、一行高：帝国窗口常有十六行，压到不用滚动就看得全
    private const float HeadHeight = 9f, RowHeight = 13f;

    // 按给的次序画各类；一类里没有看得见的项，连小标题一起不画
    public static void AddRailNav(this AutoVertLayoutGroup rail, string current, params (string group, RailNavItem[] items)[] groups)
    {
        AutoVertLayoutGroup card = null;
        foreach ((string group, RailNavItem[] items) in groups)
        {
            var shown = new List<RailNavItem>();
            foreach (RailNavItem item in items)
                if (item is { Visible: true }) shown.Add(item);
            if (shown.Count == 0) continue;
            card ??= rail.BeginRailCard("FactionFrame_dominate");
            card.AddRailText(LM.Get(group).ColorString(WideKit.Cyan), 6, HeadHeight);
            for (int i = 0; i < shown.Count; i++)
            {
                RailNavItem item = shown[i];
                bool selected = !item.Leaves && item.Id == current;
                AutoHoriLayoutGroup row = item.Leaves
                    ? card.AddRailLink(item.Icon, item.Label, item.Open, height: RowHeight)
                    : card.AddRailOption(item.Icon, item.Label, item.Count, selected, item.Open, 1, RowHeight);
                if (!string.IsNullOrEmpty(item.Tip)) UIHelper.AttachTextTooltip(row.gameObject, "rail_nav_" + item.Id, item.Label, item.Tip);
            }
        }
    }

    // 页签旧有的说明(<键>_description)，没有就不挂提示
    public static string TipOf(string key) => LM.Has(key + "_description") ? LM.Get(key + "_description") : null;

    public static Sprite Icon(string path) => SpriteTextureLoader.getSprite(path);
}
