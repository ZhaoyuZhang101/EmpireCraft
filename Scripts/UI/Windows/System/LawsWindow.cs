using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Terminal;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace EmpireCraft.Scripts.UI.Windows;

// 法则窗口(参考稿 Tasks/ui-mockups/laws-window.png；原版"世界法则"窗口改道到这里，见 WorldWindowsRedirectPatch)。
//   左栏 → 按法则类别换页，每类写开着几条；模组自己的那一类放第一个
//   中间 → 一格一条，开着描金、关着压暗，点一下开关；顶上只看开着的/关着的、搜名字
//   右边 → 选中那条的说明；时代锁定不是开关，在这里挑一个时代(见 TechnologySystem.EraLock)
// 开关走原版同一套(选项值、开启回调、刷新缓存、切换回调)，法则本身怎么起作用一概不动。「诅咒世界」那一块仍在原版窗口。
public class LawsWindow : ShellWindow<LawsWindow>
{
    private const string ModGroup = "EmpireCraftCommonSetting";
    private const int Columns = 6;
    private const float Side = 300f, TileH = 94f;

    // 时代锁定那一格：不是法则，名单里记作 null
    private const string EraLock = "era_lock";

    private static string _pendingGroup, _pendingLaw;

    private string _group;
    private string _law;
    private int _filter, _page;
    private string _word = "";

    public static void OpenEraLock()
    {
        _pendingLaw = EraLock;
        Open(ModGroup);
    }

    public static bool Open(string group = null)
    {
        if (World.world?.world_laws?.dict == null) return false;
        _pendingGroup = group;
        ScrollWindow.showWindow(nameof(LawsWindow));
        return true;
    }

    protected override void OnOpen()
    {
        if (_pendingGroup != null) _group = _pendingGroup;
        if (_pendingLaw != null)
        {
            _law = _pendingLaw;
            _filter = _page = 0;
            _word = "";
        }
        _pendingGroup = _pendingLaw = null;
    }

    // ───────── 取数 ─────────
    private static bool Listed(WorldLawAsset law) =>
        law != null && law != WorldLawLibrary.world_law_cursed_world && World.world.world_laws.dict.ContainsKey(law.id);

    private static IEnumerable<WorldLawAsset> Laws(string group) => AssetManager.world_laws_library.list.Where(law => Listed(law) && law.group_id == group);

    private static List<WorldLawGroupAsset> Groups() => AssetManager.world_law_groups.list.Where(group => Laws(group.id).Any())
        .OrderByDescending(group => group.id == ModGroup).ToList();

    private static bool On(WorldLawAsset law) => World.world.world_laws.dict[law.id].boolVal;

    private static string GroupName(WorldLawGroupAsset group) => LM.Get(group.getLocaleID());

    private static Sprite Picture(WorldLawAsset law) =>
        (string.IsNullOrEmpty(law.icon_path) ? null : SpriteTextureLoader.getSprite(law.icon_path)) ?? ShellArt.Icon("scales");

    // 照原版开关一条法则的那一套
    private static void Set(WorldLawAsset law, bool state)
    {
        PlayerOptionData option = World.world.world_laws.dict[law.id];
        bool before = option.boolVal;
        if (before == state || (!state && !law.can_turn_off)) return;
        option.boolVal = state;
        if (state) law.on_state_enabled?.Invoke(option);
        World.world.world_laws.updateCaches();
        option.on_switch?.Invoke(option);
    }

    private void Toggle(WorldLawAsset law)
    {
        _law = law.id;
        if (law.requires_premium && !Config.hasPremium)
        {
            ScrollWindow.showWindow("premium_menu");
            return;
        }
        Set(law, !On(law));
        Refresh();
    }

    private void Restore(string group)
    {
        foreach (WorldLawAsset law in Laws(group).ToList())
            if (!law.requires_premium || Config.hasPremium) Set(law, law.default_state);
        if (group == ModGroup) TerminalHost.LockEra(0);
        Refresh();
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        List<WorldLawGroupAsset> groups = Groups();
        if (groups.All(group => group.id != _group)) _group = groups.FirstOrDefault()?.id;
        List<WorldLawAsset> all = AssetManager.world_laws_library.list.Where(Listed).ToList();
        string current = _group;
        var head = new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("scales"), Nation = ShellArt.DefaultNation, Name = LM.Get("LawsWindow Title"),
            Line = string.Format(LM.Get("laws_on_count"), all.Count(On), all.Count),
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (ShellArt.Icon("calendar"), LM.Get("laws_restore"), () => Restore(current), LM.Get("laws_restore_tip")),
                (ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => WorldWindowsRedirectPatch.OpenVanilla("world_laws"), LM.Get("laws_vanilla_tip"))
            }
        };
        Shell.DrawRail(head, _group, groups.Select(group => new RailNavItem
        {
            Id = group.id, Label = GroupName(group), Icon = ShellArt.Icon(group.id == ModGroup ? "imperial_seal" : "scales"), Open = () => Go(group.id),
            Count = $"{Laws(group.id).Count(On)}/{Laws(group.id).Count()}"
        }));
    }

    private void Go(string group)
    {
        if (group == _group) return;
        _group = group;
        _page = 0;
        _law = null;
        Refresh();
    }

    // ───────── 时代锁定 ─────────
    private void PickEraLock()
    {
        _law = EraLock;
        Refresh();
    }

    // 不锁、各时代从低到高各一行，点哪行锁到哪行；最先进的文化已到的时代写成绿字，悬停写这一时代有哪些科技
    private void DrawEraLock(Pane info)
    {
        List<(int tier, string name)> rows = TechnologySystem.EraChoices();
        rows.Insert(0, (0, LM.Get("terminal_admin_era_none")));
        int top = TechnologySystem.TopEraTier(), now = TechnologySystem.EraLockTier;
        float step = Mathf.Min(40f, info.H / rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            (int tier, string name) = rows[i];
            bool on = tier == now;
            Pane row = info.Cell(0f, i * step, info.W, step - 4f, on);
            if (on && tier > 0) row.Icon("lock", 8f, (step - 24f) / 2f - 2f, 24f);
            row.Text(name, 40f, 0f, row.W - 50f, row.H, on ? ShellColors.Gold : tier > 0 && tier <= top ? ShellColors.Green : ShellColors.Text, 15f);
            string techs = string.Join(LM.Get("list_separator"), TechnologySystem.Techs.Where(tech => tech.tier == tier).Take(6).Select(tech => TechnologySystem.GetTechName(tech.id)));
            row.Hit(0f, 0f, row.W, row.H, () =>
            {
                TerminalHost.LockEra(tier);
                Refresh();
            }, name, (techs.Length > 0 ? techs + "\n" : "") + LM.Get("era_lock_tip"));
        }
    }

    // ───────── 页面 ─────────
    protected override void DrawPage(Pane page)
    {
        WorldLawGroupAsset group = Groups().FirstOrDefault(item => item.id == _group);
        if (group == null)
        {
            page.Card(0f, 0f, page.W, page.H).Empty("scales", LM.Get("label_none"));
            return;
        }
        List<WorldLawAsset> whole = Laws(group.id).ToList();
        IEnumerable<WorldLawAsset> shown = whole;
        if (_filter == 1) shown = shown.Where(On);
        else if (_filter == 2) shown = shown.Where(law => !On(law));
        if (!string.IsNullOrWhiteSpace(_word)) shown = shown.Where(law => law.getTranslatedName().IndexOf(_word, StringComparison.OrdinalIgnoreCase) >= 0);
        List<WorldLawAsset> laws = shown.ToList();
        string era = LM.Get("terminal_admin_era");
        // 时代锁定排在科技树后面；没有就排第一个
        if (group.id == ModGroup && (_filter == 0 || _filter == 1 == TechnologySystem.EraLocked) &&
            (string.IsNullOrWhiteSpace(_word) || era.IndexOf(_word, StringComparison.OrdinalIgnoreCase) >= 0))
            laws.Insert(laws.FindIndex(law => law == EmpireCraftWorldLawLibrary.empirecraft_law_tech_tree) + 1, null);
        bool eraPicked = group.id == ModGroup && _law == EraLock;

        (string, bool, UnityAction)[] chips = new[] { "laws_filter_all", "laws_filter_on", "laws_filter_off" }.Select((key, index) => (LM.Get(key), index == _filter, (UnityAction)(() =>
        {
            _filter = index;
            _page = 0;
            Refresh();
        }))).ToArray();
        float top = RealmShell.Head(page, chips, ("scales", $"{whole.Count(On)} / {whole.Count}", ShellColors.Gold, GroupName(group)));
        page.Search(chips.Sum(chip => Pane.TextWidth(chip.Item1, 16f) + 32f) + 6f, 0f, 170f, _word, LM.Get("laws_search"), word =>
        {
            _word = word ?? "";
            _page = 0;
            Refresh();
        });

        float wide = page.W - Side - 8f, tall = page.H - top;
        Pane card = page.Card(0f, top, wide, tall, GroupName(group), group.id == ModGroup ? "imperial_seal" : "scales");
        WorldLawAsset picked = eraPicked ? null
            : whole.FirstOrDefault(law => law.id == _law) ?? laws.FirstOrDefault(law => law != null);
        if (!eraPicked && picked == null && laws.Count > 0) eraPicked = true;
        _law = eraPicked ? EraLock : picked?.id;
        if (laws.Count == 0) card.Empty("scales", LM.Get("label_none"));
        else
        {
            int rows = Mathf.Max(1, (int)((card.H - 30f) / (TileH + 6f))), per = rows * Columns, pages = (laws.Count + per - 1) / per;
            _page = Mathf.Clamp(_page, 0, pages - 1);
            float cell = (card.W - 6f * (Columns - 1)) / Columns;
            for (int i = 0; i < per && _page * per + i < laws.Count; i++)
            {
                WorldLawAsset law = laws[_page * per + i];
                bool on = law == null ? TechnologySystem.EraLocked : On(law);
                string name = law == null ? era : law.getTranslatedName();
                Pane tile = card.Cell(i % Columns * (cell + 6f), i / Columns * (TileH + 6f), cell, TileH, on);
                Image icon = tile.Picture(law == null ? ShellArt.Icon("lock") : Picture(law), (cell - 44f) / 2f, 8f, 44f, 44f, !on);
                if (!on) icon.color = new Color(1f, 1f, 1f, 0.55f);
                tile.Text(law == null && on ? name + "\n" + TechnologySystem.EraNameOfTier(TechnologySystem.EraLockTier) : name, 2f, 56f, cell - 4f, 34f, on ? ShellColors.Gold : ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
                if ((law?.id ?? EraLock) == _law) tile.Outline(0f, 0f, cell, TileH, ShellColors.Text, 2f);
                tile.Hit(0f, 0f, cell, TileH, law == null ? PickEraLock : () => Toggle(law), name, law == null ? LM.Get("era_lock_tip") : law.getTranslatedDescription());
            }
            card.Pager(card.W, card.H - 26f, _page, pages, turn =>
            {
                _page = turn;
                Refresh();
            });
        }

        Pane info = page.Card(page.W - Side, top, Side, tall, picked?.getTranslatedName() ?? (eraPicked ? era : GroupName(group)), eraPicked ? "lock" : "scales", null, true);
        if (eraPicked)
        {
            DrawEraLock(info);
            return;
        }
        if (picked == null)
        {
            info.Empty("scales", LM.Get("label_none"));
            return;
        }
        bool state = On(picked);
        info.Picture(Picture(picked), 0f, 0f, 64f, 64f, !state);
        info.Text(LM.Get(state ? "laws_state_on" : "laws_state_off"), 76f, 6f, info.W - 76f, 28f, state ? ShellColors.Green : ShellColors.Muted, 18f);
        info.Text(GroupName(group), 76f, 34f, info.W - 76f, 22f, ShellColors.Muted, 13f);
        const float button = 34f;
        float body = info.H - 74f - button - 8f;
        Pane text = info.Cell(0f, 74f, info.W, body);
        string tell = picked.getTranslatedDescription();
        text.Text(tell, 10f, 8f, text.W - 20f, text.H - 16f, ShellColors.Text, 15f, TextAnchor.UpperLeft, true);
        text.Hit(0f, 0f, text.W, text.H, null, picked.getTranslatedName(), tell);
        bool locked = state && !picked.can_turn_off;
        info.Button(LM.Get(state ? "laws_turn_off" : "laws_turn_on"), 0f, info.H - button, info.W, button, () => Toggle(picked), state, !locked);
    }
}
