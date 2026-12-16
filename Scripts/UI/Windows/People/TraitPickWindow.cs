using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 挑特质的窗口(参考稿 e09)：派系取哪几项、给人物、语言、物种增删特质都用它。
// 左栏按类别分(能分"已有"的多一栏)；中间六列图标，已有的描金，格角的 ＋ × 直接添上、除去；右边是选中那项的说明与已有的几项。
// 子类答：给谁挑(Head)、有哪些(Owned)、能不能动(Blocked)、怎么添怎么除(Put、Take)
public abstract class TraitPickWindow<TWindow, TTrait> : ShellWindow<TWindow>
    where TWindow : TraitPickWindow<TWindow, TTrait> where TTrait : BaseTrait<TTrait>
{
    private const int Columns = 6, Slots = 5;
    private const string Own = "*own";

    // 空 = 全部类别
    private string _group = "", _search = "", _picked;

    private string Keep => "trait_pick:" + typeof(TWindow).Name;

    // 没有可挑的对象(没选中、没了)时为 false
    protected abstract bool Ready { get; }
    protected abstract AssetLibrary<TTrait> Library { get; }
    protected abstract IReadOnlyCollection<string> Owned { get; }
    protected abstract RealmShell.RailHead Head();
    protected abstract void Put(TTrait trait);
    protected abstract void Take(TTrait trait);

    // 至多几项，0 为不限
    protected virtual int Most => 0;
    // 点不动的缘由，能动为空
    protected virtual string Blocked(TTrait trait, bool owned) => null;
    protected virtual bool Offered(TTrait trait) => true;

    protected virtual void DrawLarge(Pane card, TTrait trait, float x, float y, float size) => card.Picture(trait.getSprite(), x, y, size, size);

    protected string OwnedLine => Most > 0 ? string.Format(LM.Get("clanw_trait_owned"), Owned.Count, Most) : string.Format(LM.Get("trait_edit_owned"), Owned.Count);

    private TTrait Find(string id) => string.IsNullOrEmpty(id) ? null : Library.get(id);

    private IEnumerable<TTrait> Pool => Library.list.Where(trait => trait.getGroup() != null && (Offered(trait) || Owned.Contains(trait.id)));

    protected override void OnOpen()
    {
        _group = _search = "";
        _picked = null;
        Pane.ForgetScroll(Keep);
    }

    private void Show(string group)
    {
        _group = group;
        Pane.ForgetScroll(Keep);
        Refresh();
    }

    private void Pick(string id)
    {
        _picked = id;
        Refresh();
    }

    protected override void DrawRail()
    {
        if (!Ready) return;
        List<TTrait> pool = Pool.ToList();
        var items = new List<RailNavItem>
        {
            new() { Id = "", Icon = ShellArt.Icon("list"), Label = LM.Get("clan_members_all"), Count = pool.Count.ToString(), Open = () => Show("") },
            new() { Id = Own, Icon = ShellArt.Icon("seal"), Label = LM.Get("trait_edit_own"), Count = Owned.Count.ToString(), Open = () => Show(Own) }
        };
        foreach (IGrouping<string, TTrait> group in pool.GroupBy(trait => trait.getGroup().id))
        {
            string id = group.Key;
            items.Add(new RailNavItem
            {
                Id = id, Icon = group.First().getSprite(), Label = LM.Get(group.First().getGroup().getLocaleID()), Count = group.Count().ToString(), Open = () => Show(id)
            });
        }
        Shell.DrawRail(Head(), _group, items);
    }

    protected override void DrawPage(Pane page)
    {
        if (!Ready)
        {
            page.Card(0f, 0f, page.W, page.H).Empty("banners", LM.Get("label_none"));
            return;
        }
        List<TTrait> traits = Pool.Where(trait => _group.Length == 0 || (_group == Own ? Owned.Contains(trait.id) : trait.getGroup().id == _group))
            .Where(trait => _search.Length == 0 || (trait.getTranslatedName() ?? "").IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderByDescending(trait => Owned.Contains(trait.id)).ToList();
        bool full = Most > 0 && Owned.Count >= Most;
        RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(), ("list", traits.Count.ToString(), ShellColors.Text, null),
            ("seal", Most > 0 ? $"{Owned.Count}/{Most}" : Owned.Count.ToString(), full ? ShellColors.Orange : ShellColors.Green, OwnedLine));
        page.Search(0f, 0f, 180f, _search, LM.Get("clanw_trait_search"), text =>
        {
            _search = text;
            Pane.ForgetScroll(Keep);
            this.Later(Refresh);
        });

        const float top = 38f, asideW = 240f;
        Pane card = page.Card(0f, top, page.W - asideW - 8f, page.H - top);
        Pane aside = page.Card(page.W - asideW, top, asideW, page.H - top, null, (Sprite)null, null, true);
        TTrait picked = Find(_picked) ?? traits.FirstOrDefault();
        _picked = picked?.id;
        if (picked == null) aside.Empty("seal", LM.Get("label_none"));
        else DrawPicked(aside, picked);
        if (traits.Count == 0)
        {
            card.Empty("book", LM.Get("label_none"));
            return;
        }
        const float gap = 8f, height = 106f;
        int rows = Mathf.CeilToInt(traits.Count / (float)Columns);
        Pane grid = card.Scroll(0f, 0f, card.W + 6f, card.H, rows * (height + gap) - gap, Keep);
        float width = (grid.W - gap * (Columns - 1)) / Columns;
        for (int i = 0; i < traits.Count; i++)
        {
            TTrait trait = traits[i];
            bool owned = Owned.Contains(trait.id);
            string blocked = Why(trait, owned);
            Pane cell = grid.Cell(i % Columns * (width + gap), i / Columns * (height + gap), width, height, trait.id == _picked);
            if (owned) cell.Outline(0f, 0f, width, height, ShellColors.Gold, 3f);
            cell.Picture(trait.getSprite(), (width - 56f) / 2f, 10f, 56f, 56f, blocked != null && !owned);
            cell.Text(trait.getTranslatedName(), 4f, 72f, width - 8f, 26f, owned ? ShellColors.Gold : blocked != null ? ShellColors.Locked : ShellColors.Text, 14f,
                TextAnchor.MiddleCenter);
            string about = trait.getTranslatedDescription();
            cell.Hit(0f, 0f, width, height, () => Pick(trait.id), trait.getTranslatedName(), blocked == null ? about : about + "\n" + blocked);
            if (blocked == null) cell.Square(width - 29f, 3f, owned ? "×" : "+", () => Toggle(trait), LM.Get(owned ? "clanw_trait_remove" : "clanw_trait_add"));
        }
    }

    private string Why(TTrait trait, bool owned) => Blocked(trait, owned) ?? (!owned && Most > 0 && Owned.Count >= Most ? LM.Get("over_trait_limit") : null);

    private void DrawPicked(Pane card, TTrait trait)
    {
        bool owned = Owned.Contains(trait.id);
        string blocked = Why(trait, owned);
        DrawLarge(card, trait, (card.W - 112f) / 2f, 8f, 112f);
        card.Text(trait.getTranslatedName(), 0f, 130f, card.W, 28f, owned ? ShellColors.Gold : ShellColors.Text, 20f, TextAnchor.MiddleCenter);
        BaseCategoryAsset group = trait.getGroup();
        if (group != null) card.Text(LM.Get(group.getLocaleID()), 0f, 160f, card.W, 22f, group.getColor(), 14f, TextAnchor.MiddleCenter);
        card.Fill(0f, 190f, card.W, 2f, ShellColors.Rule);

        // 已有的几项，点了看它；不限数目的一行放不下就滚
        float slot = (card.W - 4f * (Slots - 1)) / Slots, line = slot + 4f;
        int count = Mathf.Max(Slots, Owned.Count), lines = (count + Slots - 1) / Slots, seen = Mathf.Min(lines, 3);
        float strip = card.H - 48f - seen * line;
        card.Text(OwnedLine, 0f, strip - 28f, card.W, 24f, ShellColors.Gold, 15f);
        card.Paragraph(0f, 200f, card.W, PeopleKit.Fit(trait.getTranslatedDescription(), card.W, 15f, strip - 28f - 200f - 8f), ShellColors.Text, 15f);
        Pane slots = card.Scroll(0f, strip, card.W + (lines > seen ? 14f : 0f), seen * line, lines * line - 4f, Keep + ":own");
        List<TTrait> has = Owned.Select(Find).Where(item => item != null).ToList();
        for (int i = 0; i < lines * Slots; i++)
        {
            TTrait item = i < has.Count ? has[i] : null;
            Pane cell = slots.Cell(i % Slots * (slot + 4f), i / Slots * line, slot, slot, item != null && item.id == _picked);
            if (item == null) continue;
            cell.Picture(item.getSprite(), 4f, 4f, slot - 8f, slot - 8f);
            cell.Hit(0f, 0f, slot, slot, () => Pick(item.id), item.getTranslatedName(), item.getTranslatedDescription());
        }
        card.Button(LM.Get(owned ? "clanw_trait_remove" : "clanw_trait_add"), 0f, card.H - 40f, card.W, 40f, () => Toggle(trait), quiet: owned, enabled: blocked == null,
            title: blocked, size: 18f);
    }

    private void Toggle(TTrait trait)
    {
        bool owned = Owned.Contains(trait.id);
        if (Why(trait, owned) is { } blocked)
        {
            WorldTip.showNowTop(blocked, false);
            return;
        }
        _picked = trait.id;
        if (owned) Take(trait);
        else Put(trait);
        // 添除时别的规矩可能拦下(心志坚定的人改不了性情)
        if (Owned.Contains(trait.id) == owned) WorldTip.showNowTop(LM.Get("trait_edit_failed"), false);
        Refresh();
    }
}

// 给世上的对象(人物、语言、物种)改特质：规矩同原版的特质编辑页——没发现的、不许改的动不了，添上一项就除去与它相冲的；
// 原版要付费版才能改，这里照样
public abstract class TraitEditWindow<TWindow, TTrait> : TraitPickWindow<TWindow, TTrait>
    where TWindow : TraitEditWindow<TWindow, TTrait> where TTrait : BaseTrait<TTrait>
{
    protected abstract ITraitsOwner<TTrait> Owner { get; }

    protected override IReadOnlyCollection<string> Owned => Owner?.getTraits()?.Select(trait => trait.id).ToList() ?? new List<string>();

    protected override string Blocked(TTrait trait, bool owned) =>
        !trait.can_be_given || !trait.can_be_removed ? LM.Get("trait_edit_fixed") : !owned && !trait.isAvailable() ? LM.Get("trait_edit_unknown") : null;

    protected override void Put(TTrait trait)
    {
        Owner.traitModifiedEvent();
        Owner.addTrait(trait, true);
    }

    protected override void Take(TTrait trait) => Owner.removeTrait(trait);

    protected static void Enter(Action prepare)
    {
        if (!Config.hasPremium)
        {
            ScrollWindow.showWindow("premium_menu");
            return;
        }
        prepare();
        ScrollWindow.showWindow(typeof(TWindow).Name);
    }
}
