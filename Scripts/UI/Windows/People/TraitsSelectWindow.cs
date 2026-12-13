using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 派系所取之特质(参考稿 e09)：左栏派系徽与已有几项，按特质类别分；中间六列图标，已有的描金；
// 右边选中那项的说明，底下添上或除去。一派至多五项
public class TraitsSelectWindow : ShellWindow<TraitsSelectWindow>
{
    private const int Most = 5, Columns = 6;

    private FixedFaction _faction;
    // 空 = 全部类别
    private string _group = "", _search = "", _picked;

    protected override void OnOpen()
    {
        _faction = ConfigData.CURRENT_SELECTED_FACTION;
        _group = _search = "";
        _picked = null;
        Pane.ForgetScroll("trait_pick");
    }

    private List<string> Owned => _faction.RequiredTraits ??= new List<string>();

    private void Set(global::System.Action change)
    {
        change();
        Pane.ForgetScroll("trait_pick");
        Refresh();
    }

    protected override void DrawRail()
    {
        if (_faction == null) return;
        var items = new List<RailNavItem>
        {
            new() { Id = "", Icon = ShellArt.Icon("list"), Label = LM.Get("clan_members_all"), Count = AssetManager.traits.list.Count.ToString(), Open = () => Set(() => _group = "") }
        };
        foreach (IGrouping<string, ActorTrait> group in AssetManager.traits.list.Where(trait => trait.getGroup() != null).GroupBy(trait => trait.getGroup().id))
        {
            string id = group.Key;
            items.Add(new RailNavItem
            {
                Id = id, Icon = group.First().getSprite(), Label = LM.Get(group.First().getGroup().getLocaleID()), Count = group.Count().ToString(), Open = () => Set(() => _group = id)
            });
        }
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Emblem(_faction), Nation = ShellArt.ColorOf(_faction), Name = _faction.Name,
            Line = string.Format(LM.Get("clanw_trait_owned"), Owned.Count, Most)
        }, _group, items);
    }

    protected override void DrawPage(Pane page)
    {
        if (_faction == null)
        {
            page.Card(0f, 0f, page.W, page.H).Empty("banners", LM.Get("label_none"));
            return;
        }
        List<ActorTrait> traits = AssetManager.traits.list.Where(trait => trait.getGroup() != null && (_group.Length == 0 || trait.getGroup().id == _group))
            .Where(trait => _search.Length == 0 || (trait.getTranslatedName() ?? "").IndexOf(_search, global::System.StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderByDescending(trait => Owned.Contains(trait.id)).ToList();
        RealmShell.Head(page, new (string, bool, UnityAction)[0], ("list", traits.Count.ToString(), ShellColors.Text, null),
            ("seal", $"{Owned.Count}/{Most}", Owned.Count < Most ? ShellColors.Green : ShellColors.Orange, string.Format(LM.Get("clanw_trait_owned"), Owned.Count, Most)));
        page.Search(0f, 0f, 180f, _search, LM.Get("clanw_trait_search"), text =>
        {
            _search = text;
            Pane.ForgetScroll("trait_pick");
            this.Later(Refresh);
        });

        const float top = 38f, asideW = 240f;
        Pane card = page.Card(0f, top, page.W - asideW - 8f, page.H - top);
        Pane aside = page.Card(page.W - asideW, top, asideW, page.H - top, null, (Sprite)null, null, true);
        if (traits.Count == 0)
        {
            card.Empty("book", LM.Get("label_none"));
            aside.Empty("seal", LM.Get("label_none"));
            return;
        }
        if (_picked == null || AssetManager.traits.get(_picked) == null) _picked = traits[0].id;
        const float gap = 8f, height = 106f;
        int rows = Mathf.CeilToInt(traits.Count / (float)Columns);
        Pane grid = card.Scroll(0f, 0f, card.W + 6f, card.H, rows * (height + gap) - gap, "trait_pick");
        float width = (grid.W - gap * (Columns - 1)) / Columns;
        for (int i = 0; i < traits.Count; i++)
        {
            ActorTrait trait = traits[i];
            bool owned = Owned.Contains(trait.id);
            Pane cell = grid.Cell(i % Columns * (width + gap), i / Columns * (height + gap), width, height, trait.id == _picked);
            if (owned) cell.Outline(0f, 0f, width, height, ShellColors.Gold, 3f);
            cell.Picture(trait.getSprite(), (width - 56f) / 2f, 10f, 56f, 56f);
            cell.Text(trait.getTranslatedName(), 4f, 72f, width - 8f, 26f, owned ? ShellColors.Gold : ShellColors.Text, 14f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, height, () =>
            {
                _picked = trait.id;
                Refresh();
            }, trait.getTranslatedName(), trait.getTranslatedDescription());
        }
        DrawPicked(aside, AssetManager.traits.get(_picked));
    }

    private void DrawPicked(Pane card, ActorTrait trait)
    {
        bool owned = Owned.Contains(trait.id), full = Owned.Count >= Most;
        // 原版特质格：悬停出它的加成
        card.Trait(trait.id, (card.W - 112f) / 2f, 8f, 112f);
        card.Text(trait.getTranslatedName(), 0f, 130f, card.W, 28f, owned ? ShellColors.Gold : ShellColors.Text, 20f, TextAnchor.MiddleCenter);
        BaseCategoryAsset group = trait.getGroup();
        if (group != null) card.Text(LM.Get(group.getLocaleID()), 0f, 160f, card.W, 22f, group.getColor(), 14f, TextAnchor.MiddleCenter);
        card.Fill(0f, 190f, card.W, 2f, ShellColors.Rule);
        card.Paragraph(0f, 200f, card.W, PeopleKit.Fit(trait.getTranslatedDescription(), card.W, 15f, card.H - 420f), ShellColors.Text, 15f);

        // 已取的几项，点了看它
        float at = card.H - 204f;
        card.Text(string.Format(LM.Get("clanw_trait_owned"), Owned.Count, Most), 0f, at, card.W, 24f, ShellColors.Gold, 15f);
        float slot = (card.W - 4f * (Most - 1)) / Most;
        for (int i = 0; i < Most; i++)
        {
            Pane cell = card.Cell(i * (slot + 4f), at + 30f, slot, slot, i < Owned.Count && Owned[i] == _picked);
            ActorTrait has = i < Owned.Count ? AssetManager.traits.get(Owned[i]) : null;
            if (has == null) continue;
            cell.Picture(has.getSprite(), 4f, 4f, slot - 8f, slot - 8f);
            cell.Hit(0f, 0f, slot, slot, () =>
            {
                _picked = has.id;
                Refresh();
            }, has.getTranslatedName(), has.getTranslatedDescription());
        }
        card.Button(LM.Get(owned ? "clanw_trait_remove" : "clanw_trait_add"), 0f, card.H - 40f, card.W, 40f, () => Toggle(trait), quiet: owned, enabled: owned || !full,
            title: full && !owned ? LM.Get("over_trait_limit") : null, size: 18f);
    }

    private void Toggle(ActorTrait trait)
    {
        if (!Owned.Remove(trait.id))
        {
            if (Owned.Count >= Most)
            {
                ActionLibrary.showWhisperTip("over_trait_limit");
                return;
            }
            Owned.Add(trait.id);
            ActionLibrary.showWhisperTip("add_trait_success");
        }
        Refresh();
    }
}
