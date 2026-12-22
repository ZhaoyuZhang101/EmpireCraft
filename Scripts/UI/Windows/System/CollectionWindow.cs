using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 藏品窗口(参考稿 Tasks/ui-mockups/collection-window.png)：原版"收藏的人物""收藏的器物"两个列表和器物详情并成一个窗口
// (改道见 WorldWindowsRedirectPatch)。
//   人物 → 收藏的人一人一张卡片，点了进人物档案
//   器物 → 一格一件；右边是选中那件的品类、持有者、加成、耐久、斩获、词缀，底下看持有者、收藏/取消收藏
// 重铸、附魔这些改器物的操作不搬，仍在原版器物窗口(左栏底部)。
public class CollectionWindow : ShellWindow<CollectionWindow>
{
    public const string People = "collection_people", Items = "collection_items";
    private const float Side = 326f, PersonH = 76f, ItemH = 92f;
    private static readonly string[] PeopleSorts = { "collection_sort_renown", "collection_sort_age", "collection_sort_kills", "collection_sort_realm" };
    private static readonly string[] ItemFilters = { "laws_filter_all", "collection_weapons", "collection_armor", "collection_trinkets" };

    private static string _pendingPage;
    private static Item _pendingItem;
    // 收藏的人物、器物：开窗口、换页、改收藏时各扫一遍，翻页搜名字不重扫
    private static List<Actor> _people;
    private static List<Item> _things;

    private string _tab = People;
    private int _sort, _filter, _page;
    private string _word = "";
    private Item _item;

    public static bool Open(string page, Item item = null)
    {
        if (World.world?.units == null) return false;
        _pendingPage = page;
        _pendingItem = item;
        ScrollWindow.showWindow(nameof(CollectionWindow));
        return true;
    }

    protected override void OnOpen()
    {
        if (_pendingPage != null) _tab = _pendingPage;
        if (_pendingItem != null) _item = _pendingItem;
        _pendingPage = null;
        _pendingItem = null;
        _people = null;
        _things = null;
    }

    // ───────── 取数 ─────────
    private static bool Ok(Item item) => item != null && !item.isRekt();

    private static List<Actor> Favorites()
    {
        if (_people != null) return _people;
        _people = new List<Actor>();
        foreach (Actor unit in World.world.units)
            if (unit != null && unit.isAlive() && unit.isFavorite()) _people.Add(unit);
        return _people;
    }

    private List<Item> Things()
    {
        if (_things == null)
        {
            _things = new List<Item>();
            foreach (Item item in World.world.items)
                if (Ok(item) && item.isFavorite()) _things.Add(item);
        }
        // 从别处点进来看的那件没收藏：也列在头一个
        if (Ok(_item) && !_things.Contains(_item)) _things.Insert(0, _item);
        return _things;
    }

    private static int Group(Item item) => item.getAsset().equipment_type switch
    {
        EquipmentType.Weapon => 1,
        EquipmentType.Ring or EquipmentType.Amulet => 3,
        _ => 2
    };

    private static Color32 Quality(Item item) =>
        ColorUtility.TryParseHtmlString(item.getQualityColor(), out Color color) ? (Color32)color : ShellColors.Text;

    private static string Holder(Item item)
    {
        Actor actor = item.getActor();
        if (actor != null && actor.isAlive()) return actor.getName();
        City city = item.getCity();
        return city != null ? city.GetCityName() : LM.Get("label_none");
    }

    private static string Realm(Actor actor) => actor.kingdom != null && actor.kingdom.isCiv() ? actor.kingdom.GetKingdomName() : "";

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        var foot = new List<(Sprite, string, UnityAction, string)>();
        if (_tab == Items)
            foot.Add((ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), OpenVanilla, LM.Get("collection_vanilla_tip")));
        var head = new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("imperial_seal_lesser"), Nation = ShellArt.DefaultNation, Name = LM.Get("CollectionWindow Title"),
            Line = LM.Get(_tab), Foot = foot
        };
        int people = Favorites().Count, things = Things().Count;
        Shell.DrawRail(head, _tab, new[]
        {
            new RailNavItem { Id = People, Label = LM.Get(People), Icon = ShellArt.Icon("people"), Open = () => Go(People), Count = people > 0 ? people.ToString() : null },
            new RailNavItem { Id = Items, Label = LM.Get(Items), Icon = ShellArt.Icon("sword"), Open = () => Go(Items), Count = things > 0 ? things.ToString() : null }
        });
    }

    private void OpenVanilla()
    {
        if (Ok(_item))
        {
            SelectedMetas.selected_item = _item;
            WorldWindowsRedirectPatch.OpenVanilla("item");
        }
        else WorldWindowsRedirectPatch.OpenVanilla("list_favorite_items");
    }

    private void Go(string tab)
    {
        if (tab == _tab) return;
        _tab = tab;
        _sort = _filter = _page = 0;
        _word = "";
        _people = null;
        _things = null;
        Refresh();
    }

    private (string, bool, UnityAction)[] Chips(string[] keys, int current, Action<int> pick) => keys.Select((key, index) =>
        (LM.Get(key), index == current, (UnityAction)(() =>
        {
            pick(index);
            _page = 0;
            Refresh();
        }))).ToArray();

    private void DrawSearch(Pane page, (string, bool, UnityAction)[] chips) =>
        page.Search(chips.Sum(chip => Pane.TextWidth(chip.Item1, 16f) + 32f) + 6f, 0f, 170f, _word, LM.Get("registry_search"), word =>
        {
            _word = word ?? "";
            _page = 0;
            Refresh();
        });

    private bool Matches(string name) => string.IsNullOrWhiteSpace(_word) || (name ?? "").NameHas(_word);

    protected override void DrawPage(Pane page)
    {
        if (_tab == Items) DrawItems(page);
        else DrawPeople(page);
    }

    // ───────── 人物 ─────────
    private void DrawPeople(Pane page)
    {
        List<Actor> people = Favorites().Where(actor => actor.isAlive() && Matches(actor.getName())).ToList();
        switch (_sort)
        {
            case 0: people.Sort((a, b) => b.data.renown.CompareTo(a.data.renown)); break;
            case 1: people.Sort((a, b) => b.getAge().CompareTo(a.getAge())); break;
            case 2: people.Sort((a, b) => b.data.kills.CompareTo(a.data.kills)); break;
            default: people.Sort((a, b) => string.CompareOrdinal(Realm(a), Realm(b))); break;
        }
        (string, bool, UnityAction)[] chips = Chips(PeopleSorts, _sort, index => _sort = index);
        float top = RealmShell.Head(page, chips, ("people", people.Count.ToString(), ShellColors.Gold, LM.Get(People)));
        DrawSearch(page, chips);
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get(People), "people");
        if (people.Count == 0)
        {
            card.Empty("people", LM.Get("collection_no_people"));
            return;
        }
        const int columns = 3;
        int rows = Mathf.Max(1, (int)((card.H - 30f) / (PersonH + 6f))), per = rows * columns, pages = (people.Count + per - 1) / per;
        _page = Mathf.Clamp(_page, 0, pages - 1);
        float wide = (card.W - 6f * (columns - 1)) / columns;
        for (int i = 0; i < per && _page * per + i < people.Count; i++)
        {
            Actor actor = people[_page * per + i];
            PersonView person = PersonView.Of(actor);
            string realm = Realm(actor), rank = ShellPeople.Rank(person);
            string post = string.IsNullOrEmpty(rank) ? realm : string.IsNullOrEmpty(realm) ? rank : $"{realm} · {rank}";
            string note = string.Format(LM.Get("collection_person_note"), actor.getAge(), UIHelper.ShortCount(actor.data.renown), actor.data.kills);
            card.Person(i % columns * (wide + 6f), i / columns * (PersonH + 6f), wide, PersonH, person, person.Name, post, note,
                realm: actor.kingdom != null && actor.kingdom.isCiv() ? actor.kingdom : null);
        }
        card.Pager(card.W, card.H - 26f, _page, pages, turn =>
        {
            _page = turn;
            Refresh();
        });
    }

    // ───────── 器物 ─────────
    private void DrawItems(Pane page)
    {
        List<Item> things = Things().Where(item => Ok(item) && (_filter == 0 || Group(item) == _filter) && Matches(item.getName())).ToList();
        (string, bool, UnityAction)[] chips = Chips(ItemFilters, _filter, index => _filter = index);
        float top = RealmShell.Head(page, chips, ("sword", things.Count.ToString(), ShellColors.Gold, LM.Get(Items)));
        DrawSearch(page, chips);

        float wide = page.W - Side - 8f, tall = page.H - top;
        Pane card = page.Card(0f, top, wide, tall, LM.Get(Items), "sword");
        Item picked = things.Contains(_item) ? _item : Ok(_item) && Things().Contains(_item) && things.Count == 0 ? _item : things.FirstOrDefault();
        _item = picked ?? _item;
        if (things.Count == 0) card.Empty("sword", LM.Get("collection_no_items"));
        else
        {
            const int columns = 5;
            int rows = Mathf.Max(1, (int)((card.H - 30f) / (ItemH + 6f))), per = rows * columns, pages = (things.Count + per - 1) / per;
            _page = Mathf.Clamp(_page, 0, pages - 1);
            float cell = (card.W - 6f * (columns - 1)) / columns;
            for (int i = 0; i < per && _page * per + i < things.Count; i++)
            {
                Item item = things[_page * per + i];
                Pane tile = card.Cell(i % columns * (cell + 6f), i / columns * (ItemH + 6f), cell, ItemH, item == picked);
                Sprite sprite = item.getSprite();
                if (sprite != null) tile.Picture(sprite, (cell - 40f) / 2f, 6f, 40f, 40f);
                tile.Text(item.getName(), 2f, 48f, cell - 4f, 22f, Quality(item), 13f, TextAnchor.MiddleCenter);
                tile.Text(Holder(item), 2f, 68f, cell - 4f, 20f, ShellColors.Muted, 12f, TextAnchor.MiddleCenter);
                tile.Hit(0f, 0f, cell, ItemH, () => Pick(item), item.getName(), LM.Get(item.getItemKeyType()));
            }
            card.Pager(card.W, card.H - 26f, _page, pages, turn =>
            {
                _page = turn;
                Refresh();
            });
        }

        // 器物名能就地改(同原版器物窗口)
        Pane info = page.Card(page.W - Side, top, Side, tall, picked?.getName() ?? LM.Get(Items), "sword", null, true, Ok(picked) ? text =>
        {
            if (MetaRename.Apply(picked, text, picked.getName()))
            {
                _things = null;
                Refresh();
            }
        } : null);
        if (!Ok(picked)) info.Empty("sword", LM.Get("collection_no_items"));
        else DrawItem(info, picked);
    }

    private void Pick(Item item)
    {
        if (item == _item) return;
        _item = item;
        Refresh();
    }

    private static string StatText(BaseStatsContainer stat)
    {
        bool percent = stat.asset != null && stat.asset.show_as_percents;
        string value = percent ? $"{stat.value * 100f:0.#}%" : stat.value.ToString("0.#");
        return stat.value > 0f ? "+" + value : value;
    }

    private void DrawItem(Pane card, Item item)
    {
        EquipmentAsset asset = item.getAsset();
        Sprite sprite = item.getSprite();
        Pane slot = card.Cell(0f, 0f, 64f, 64f, true);
        if (sprite != null) slot.Picture(sprite, 8f, 8f, 48f, 48f);
        slot.Hit(0f, 0f, 64f, 64f, null, item.getName(), item.getItemDescription());
        card.Text(LM.Get(item.getItemKeyType()), 74f, 4f, card.W - 74f, 26f, Quality(item), 17f);
        string material = !string.IsNullOrEmpty(asset.material) && asset.material != "basic" ? LM.Get(asset.getMaterialID()) : "";
        card.Text(material, 74f, 32f, card.W - 74f, 22f, ShellColors.Muted, 14f);

        var lines = new List<(string icon, string label, string value, Color32 color)>
        {
            ("people", LM.Get("collection_holder"), Holder(item), ShellColors.Text),
            ("swords", LM.Get("collection_kills"), item.data.kills.ToString(), item.data.kills > 0 ? ShellColors.Red : ShellColors.Muted),
            ("calendar", LM.Get("collection_age"), item.getAge().ToString(), ShellColors.Text)
        };
        float at = 72f;
        foreach ((string icon, string label, string value, Color32 color) in lines)
        {
            card.Icon(icon, 0f, at + 2f, 22f);
            card.Text(label, 30f, at, 90f, 26f, ShellColors.Text, 15f);
            card.Text(value, 122f, at, card.W - 122f, 26f, color, 15f, TextAnchor.MiddleRight);
            at += 26f;
        }
        int max = Mathf.Max(1, item.getDurabilityMax()), now = Mathf.Clamp(item.getDurabilityCurrent(), 0, max);
        card.Icon("anvil", 0f, at + 2f, 22f);
        card.Text(LM.Get("collection_durability"), 30f, at, 90f, 26f, ShellColors.Text, 15f);
        card.Text($"{now} / {max}", 122f, at, card.W - 122f, 26f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        card.Bar(0f, at + 28f, card.W, 8f, ((float)now / max, now * 3 < max ? ShellColors.Red : ShellColors.Green));
        at += 44f;

        // 加成、词缀：一行两格，放不下的进滚动区
        const float button = 34f;
        List<BaseStatsContainer> stats = item.getFullStats()?.getList()?.Where(stat => stat != null && stat.asset is { hidden: false } && Mathf.Abs(stat.value) > 0.0001f).ToList()
                                         ?? new List<BaseStatsContainer>();
        var mods = new List<string>();
        foreach (string id in item.data.modifiers)
        {
            ItemModAsset mod = AssetManager.items_modifiers.get(id);
            string key = mod?.getLocaleID();
            if (mod != null) mods.Add(string.IsNullOrEmpty(key) ? id : LM.Get(key));
        }
        float room = card.H - at - button * 2f - 12f, half = (card.W - 6f) / 2f;
        int statRows = (stats.Count + 1) / 2, modRows = (mods.Count + 1) / 2;
        float content = 24f + statRows * 26f + (mods.Count > 0 ? 28f + modRows * 26f : 0f);
        Pane list = card.Scroll(0f, at, card.W, room, Mathf.Max(room, content), "collection_item");
        float wideIn = list.W, col = (wideIn - 6f) / 2f, y = 0f;
        list.Text(LM.Get("collection_bonus"), 0f, y, wideIn, 22f, ShellColors.Gold, 14f);
        y += 24f;
        if (stats.Count == 0) list.Text(LM.Get("label_none"), 0f, y, wideIn, 22f, ShellColors.Muted, 14f);
        for (int i = 0; i < stats.Count; i++)
        {
            BaseStatsContainer stat = stats[i];
            float x = i % 2 * (col + 6f), row = y + i / 2 * 26f;
            list.Text(LM.Get(stat.asset.getLocaleID()), x, row, col - 56f, 24f, ShellColors.Text, 14f);
            list.Text(StatText(stat), x + col - 56f, row, 56f, 24f, stat.value > 0f ? ShellColors.Green : ShellColors.Red, 14f, TextAnchor.MiddleRight);
        }
        y += statRows * 26f;
        if (mods.Count > 0)
        {
            list.Text(LM.Get("collection_mods"), 0f, y + 4f, wideIn, 22f, ShellColors.Gold, 14f);
            y += 28f;
            for (int i = 0; i < mods.Count; i++)
                list.Text(mods[i], i % 2 * (col + 6f), y + i / 2 * 26f, col, 24f, ShellColors.Cyan, 14f);
        }

        Actor actor = item.getActor();
        City city = item.getCity();
        UnityAction see = actor != null && actor.isAlive() ? () => ShellPeople.Open(PersonView.Of(actor)) : city != null ? () => CultureNav.OpenCity(city) : null;
        card.Button(LM.Get("collection_see_holder"), 0f, card.H - button * 2f - 6f, half, button, see, false, see != null);
        bool favorite = item.isFavorite();
        card.Button(LM.Get(favorite ? "collection_unfavorite" : "collection_favorite"), half + 6f, card.H - button * 2f - 6f, half, button, () =>
        {
            item.setFavorite(!favorite);
            _things = null;
            Refresh();
        }, favorite);
        card.Button(LM.Get("collection_vanilla_item"), 0f, card.H - button, card.W, button, OpenVanilla, true);
    }
}
