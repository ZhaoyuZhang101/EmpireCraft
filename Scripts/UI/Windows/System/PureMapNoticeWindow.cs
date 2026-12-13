using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 纯净地图模式的开局提示(用户 2026-10-16："老有人问为什么建筑和树木小人消失了""给两个选项一个是再也不提示一个是知道了")：
// 开着纯净地图时，每次启动游戏、读进第一个世界后弹一次，说明地图上不画建筑、植物、小人是这个模式，以及怎么关；
// "知道了"只关这一次，"不再提示"记在本机(PlayerPrefs)，以后都不弹。
// 上面一张天下图(眼下地图的样子)，下面三格：看不到什么 / 照常运作 / 怎么恢复
public class PureMapNoticeWindow : ShellWindow<PureMapNoticeWindow>
{
    private const string HiddenKey = "EmpireCraft_PureMapNoticeHidden";
    private const float DelaySeconds = 2f;
    private static bool _shownThisLaunch;
    private static float _readyAt = -1f;

    // 每帧由 PureMapMode.Tick 调用(只在纯净地图开着、世界读完时)
    public static void TryShow()
    {
        if (_shownThisLaunch) return;
        if (PlayerPrefs.GetInt(HiddenKey, 0) == 1)
        {
            _shownThisLaunch = true;
            return;
        }
        if (_readyAt < 0f) _readyAt = Time.unscaledTime + DelaySeconds;
        if (Time.unscaledTime < _readyAt) return;
        _shownThisLaunch = true;
        ScrollWindow.showWindow(nameof(PureMapNoticeWindow));
    }

    protected override void DrawRail() => Shell.DrawRail(new RealmShell.RailHead
    {
        Centered = true, Icon = ShellArt.Icon("title"), Nation = ShellArt.DefaultNation, Name = LM.Get("pure_map_notice_title"), Line = LM.Get("pure_map_notice_subtitle"),
        Foot = new List<(Sprite, string, UnityAction, string)>
        {
            (ShellArt.Icon("governance"), LM.Get("mod_settings_button"), () => ScrollWindow.showWindow(nameof(ModSettingsWindow)), null)
        }
    }, null, Array.Empty<RailNavItem>());

    protected override void DrawPage(Pane page)
    {
        const float gap = 8f, cards = 230f, foot = 48f;
        float tall = page.H - cards - foot - 2f * gap;
        Pane map = page.Card(0f, 0f, page.W, tall, LM.Get("pure_map_notice_title"), "title", null, true);
        if (World.world?.kingdoms != null)
            ShellMap.Realms(map, 0f, 0f, map.W, map.H, "pure_map_notice", Array.Empty<Kingdom>(), "", kingdom => kingdom.GetKingdomFullName(), null);
        float width = (page.W - 2f * gap) / 3f, top = tall + gap;
        (string icon, string key)[] items = { ("houses", "hidden"), ("people", "running"), ("governance", "restore") };
        for (int i = 0; i < items.Length; i++)
        {
            (string icon, string key) = items[i];
            Pane card = page.Card(i * (width + gap), top, width, cards, LM.Get($"pure_map_notice_{key}_title"), icon);
            string text = LM.Get($"pure_map_notice_{key}_text");
            card.Scroll(0f, 0f, card.W, card.H, ShellText.HeightOf(text, card.W - 14f, 16f)).Paragraph(0f, 0f, card.W - 14f, text, null, 16f);
        }
        float half = (page.W - gap) / 2f;
        page.Button(LM.Get("pure_map_notice_never"), 0f, page.H - foot, half, foot, () =>
        {
            PlayerPrefs.SetInt(HiddenKey, 1);
            PlayerPrefs.Save();
            Close();
        }, true);
        page.Button(LM.Get("pure_map_notice_ok"), half + gap, page.H - foot, half, foot, Close, size: 18f);
    }

    private static void Close() => ScrollWindow.hideAllEvent();
}
