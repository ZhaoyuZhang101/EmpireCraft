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

// 语言窗口(参考稿 Tasks/ui-mockups/language-window.png；原版语言窗口改道到这里，见 LanguageWindowRedirectPatch)。
//   概况     → 分布图(各城通行哪门语言)、源流(创制者 → 其族 → 其国 → 其城)、天下语言饼图、通行之国与消长、典籍分类、特质
//   典籍     → 用这门语言写的书，按类筛
//   天下语言 → 各语言一格，点了换着看
// 语言本身照原版走(谁说、怎么传)，这里只是看；数人头按各城通行的语言算，和文化窗口同一口径。
public class LanguageInfoWindow : ShellWindow<LanguageInfoWindow>
{
    private const string Overview = "language_nav_overview", Books = "language_nav_books", All = "language_nav_all", AnyCategory = "all";
    private const int BooksPerPage = 24;
    private static readonly string[] Categories = { "politics", "economy", "military", "science", "history", "literature" };

    private static Language _pendingLanguage;
    private static string _pendingPage = Overview;

    private Language _language;
    private string _page = Overview, _category = AnyCategory;
    private int _bookPage;

    private sealed class Tally
    {
        public int Cities;
        public float People;
        public readonly Dictionary<Kingdom, int> Realms = new();
    }

    public static bool Open(Language language)
    {
        if (!Alive(language)) return false;
        _pendingLanguage = language;
        _pendingPage = Overview;
        ScrollWindow.showWindow(nameof(LanguageInfoWindow));
        return true;
    }

    private static bool Alive(Language language) => language?.data != null && !language.isRekt();

    protected override void OnOpen()
    {
        if (_language != _pendingLanguage)
        {
            _category = AnyCategory;
            _bookPage = 0;
        }
        _language = _pendingLanguage;
        _page = _pendingPage;
        RealmMiniMap.Invalidate();
    }

    // 各语言通行几城、多少人、在哪些国
    private static Dictionary<Language, Tally> Census(out int cities, out float people)
    {
        var all = new Dictionary<Language, Tally>();
        cities = 0;
        people = 0f;
        foreach (City city in World.world?.cities ?? Enumerable.Empty<City>())
        {
            if (city?.data == null || city.isRekt()) continue;
            int count = city.getPopulationPeople();
            cities++;
            people += count;
            Language language = city.getLanguage();
            if (!Alive(language)) continue;
            if (!all.TryGetValue(language, out Tally tally)) all[language] = tally = new Tally();
            tally.Cities++;
            tally.People += count;
            if (city.kingdom != null && !city.kingdom.isRekt()) tally.Realms[city.kingdom] = tally.Realms.TryGetValue(city.kingdom, out int held) ? held + 1 : 1;
        }
        return all;
    }

    private static Color32 Ink(Language language) => (Color32)language.getColor().getColorMain();

    private List<Book> LanguageBooks()
    {
        long id = _language.getID();
        return World.world?.books == null ? new List<Book>() : World.world.books.Where(book => book?.data != null && !book.isRekt() && book.data.language_id == id).ToList();
    }

    protected override void DrawRail()
    {
        bool known = Alive(_language);
        Dictionary<Language, Tally> census = Census(out _, out _);
        Tally own = known && census.TryGetValue(_language, out Tally found) ? found : new Tally();
        Language language = _language;
        var head = new RealmShell.RailHead
        {
            Rename = known ? text =>
            {
                if (MetaRename.Apply(language, text)) Refresh();
            } : null,
            Centered = true, Icon = ShellArt.Icon("open_book"), Nation = known ? Ink(_language) : ShellArt.DefaultNation,
            Name = known ? _language.data.name : LM.Get(All), Line = known ? string.Format(LM.Get("culture_nav_line"), own.Realms.Count, own.Cities) : null,
            Foot = new List<(Sprite, string, UnityAction, string)>()
        };
        if (known) head.Foot.Add((ShellArt.Icon("seal"), LM.Get("EmblemWindow Title"), () => EmblemWindow.Open(_language), LM.Get("emblem_open_tip")));
        if (known) head.Foot.Add((ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => LanguageWindowRedirectPatch.OpenVanilla(_language), null));
        RailNavItem Item(string id, string icon, int count = 0) => new()
        {
            Id = id, Label = LM.Get(id), Icon = ShellArt.Icon(icon), Open = () => Go(id), Count = count > 0 ? count.ToString() : null, Visible = known || id == All
        };
        Shell.DrawRail(head, _page, new[] { Item(Overview, "governance"), Item(Books, "open_book", known ? LanguageBooks().Count : 0), Item(All, "compass", census.Count) });
    }

    protected override void DrawPage(Pane page)
    {
        if (!Alive(_language)) _page = All;
        if (_page == All) DrawAll(page);
        else if (_page == Books) DrawBooks(page);
        else DrawOverview(page);
    }

    private void Go(string page)
    {
        _pendingPage = _page = page;
        Refresh();
    }

    private void Switch(Language language)
    {
        _pendingLanguage = _language = language;
        _category = AnyCategory;
        _bookPage = 0;
        RealmMiniMap.Invalidate();
        Go(Overview);
    }

    // ───────── 概况 ─────────
    private void DrawOverview(Pane page)
    {
        Dictionary<Language, Tally> census = Census(out int cities, out float people);
        Tally own = census.TryGetValue(_language, out Tally found) ? found : new Tally();
        List<Book> books = LanguageBooks();
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("people", $"{UIHelper.ShortCount((int)own.People)} · {(people > 0f ? own.People / people * 100f : 0f):0.#}%", ShellColors.Gold, LM.Get("language_speakers_tip")),
            ("city", own.Cities.ToString(), ShellColors.Text, null), ("banners", own.Realms.Count.ToString(), ShellColors.Text, null),
            ("open_book", books.Count.ToString(), ShellColors.Text, LM.Get(Books)));

        const float upper = 418f, left = 586f;
        Pane map = page.Card(0f, top, left, upper, LM.Get("language_distribution"), "title", LM.Get("language_map_hint"));
        Color32 ink = Ink(_language);
        ShellMap.Cities(map, 0f, 0f, map.W, map.H, "language:" + _language.getID(), own.Realms.Keys.ToList(), LM.Get("mini_map_zoom_hint"),
            city => city.getLanguage() == _language ? ink : (Color32?)null, null, null,
            city => city.kingdom?.capital == city && own.Realms.ContainsKey(city.kingdom) ? KingdomFlagSystem.FlagPicture(city.kingdom) : null,
            city => $"{city.kingdom?.GetKingdomName()} · {city.name}  {(Alive(city.getLanguage()) ? city.getLanguage().data.name : LM.Get("label_none"))}", CultureNav.OpenCity);

        float x = left + 8f, right = page.W - x;
        DrawOrigin(page.Card(x, top, right, 150f, LM.Get("language_origin"), "tablet", _language.getFoundedDate()));
        DrawWorld(page.Card(x, top + 158f, right, upper - 158f, LM.Get(All), "compass", census.Count.ToString()), census, cities);

        float below = top + upper + 8f, tall = page.H - below;
        const float shelf = 330f, traits = 214f;
        DrawRealms(page.Card(0f, below, page.W - shelf - traits - 16f, tall, LM.Get("language_realms"), "banners", own.Realms.Count.ToString()), own);
        DrawShelf(page.Card(page.W - shelf - traits - 8f, below, shelf, tall, LM.Get(Books), "open_book", books.Count.ToString()), books);
        DrawTraits(page.Card(page.W - traits, below, traits, tall, LM.Get("language_traits"), "seal"));
        page.Button(LM.Get("trait_edit"), page.W - 11f - 64f, below + 6f, 64f, 26f, () => LanguageTraitWindow.Open(_language), quiet: true, title: LM.Get("trait_edit"),
            body: LM.Get("trait_edit_tip"), size: 14f);
    }

    // 源流：创制者 → 其族 → 其国 → 其城，还在的都能点
    private void DrawOrigin(Pane card)
    {
        LanguageData data = _language.data;
        float step = card.W / 4f;
        void Hop(int index, string name, string label, Action<Pane, float, float> picture, UnityAction open)
        {
            float x = index * step;
            if (index > 0) card.Text("›", x - 8f, 14f, 16f, 30f, ShellColors.Muted, 20f, TextAnchor.MiddleCenter);
            picture(card, x + (step - 52f) / 2f, 2f);
            card.Text(string.IsNullOrWhiteSpace(name) ? "—" : name, x, 58f, step, 20f, open != null ? ShellColors.Text : ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            card.Text(label, x, 78f, step, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
            if (open != null) card.Hit(x, 0f, step, 96f, open, name, label);
        }
        Action<Pane, float, float> Art(string icon, bool dim) => (pane, x, y) => pane.Icon(icon, x, y, 52f, dim);

        PersonView creator = data.creator_id > 0 ? PersonView.Of(data.creator_id, -1L) : default;
        Hop(0, creator.Exists ? creator.Name : data.creator_name, LM.Get("language_origin_creator"),
            creator.Exists ? (pane, x, y) => pane.Avatar(creator, x, y, 52f) : Art("brush", true), creator.Exists ? () => ShellPeople.Open(creator) : null);

        Clan clan = data.creator_clan_id > 0 ? World.world.clans.get(data.creator_clan_id) : null;
        bool clanAlive = clan?.data != null && !clan.isRekt();
        Hop(1, clanAlive ? clan.data.name : data.creator_clan_name, LM.Get("language_origin_clan"), Art("gentry", !clanAlive), clanAlive
            ? () =>
            {
                SelectedMetas.selected_clan = clan;
                ScrollWindow.showWindow("clan");
            } : null);

        Kingdom kingdom = data.creator_kingdom_id > 0 ? World.world.kingdoms.get(data.creator_kingdom_id) : null;
        bool realmAlive = kingdom?.data != null && !kingdom.isRekt();
        Hop(2, realmAlive ? kingdom.GetKingdomName() : data.creator_kingdom_name, LM.Get("language_origin_realm"),
            realmAlive ? (pane, x, y) => pane.Flag(kingdom, x - 6f, y + 6f, 64f) : Art("banners", true), realmAlive ? () => KingdomOverviewWindow.Open(kingdom) : null);

        City city = data.creator_city_id > 0 ? World.world.cities.get(data.creator_city_id) : null;
        bool cityAlive = city?.data != null && !city.isRekt();
        Hop(3, cityAlive ? city.name : data.creator_city_name, LM.Get("language_origin_city"), Art("city", !cityAlive), cityAlive ? () => CultureNav.OpenCity(city) : null);
    }

    private void DrawWorld(Pane card, Dictionary<Language, Tally> census, int cities)
    {
        List<KeyValuePair<Language, Tally>> ordered = census.OrderByDescending(item => item.Value.Cities).ToList();
        if (ordered.Count == 0)
        {
            card.Empty("open_book", LM.Get("label_none"));
            return;
        }
        List<KeyValuePair<Language, Tally>> listed = ordered.Take(5).ToList();
        if (listed.All(item => item.Key != _language) && census.TryGetValue(_language, out Tally own)) listed[listed.Count - 1] = new KeyValuePair<Language, Tally>(_language, own);
        int rest = cities - listed.Sum(item => item.Value.Cities);
        var parts = listed.Select(item => ((float)item.Value.Cities, Ink(item.Key), (Sprite)null)).ToList();
        if (rest > 0) parts.Add((rest, ShellColors.Blank, null));
        float side = card.Pie(parts, 0f, Mathf.Max(0f, (card.H - 150f) / 2f), 34, 17, ShellArt.Icon("open_book")), at = side + 10f, wide = card.W - at;
        float step = Mathf.Min(30f, card.H / Mathf.Max(5, listed.Count));
        for (int i = 0; i < listed.Count; i++)
        {
            Language language = listed[i].Key;
            Tally tally = listed[i].Value;
            float y = i * step;
            card.Fill(at, y + step / 2f - 6f, 12f, 12f, Ink(language));
            card.Text(language.data.name, at + 20f, y, wide - 62f, step, language == _language ? ShellColors.Gold : ShellColors.Text, 15f);
            card.Text($"{tally.Cities * 100f / Mathf.Max(1, cities):0}%", card.W - 42f, y, 42f, step, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            card.Hit(at, y, wide, step, () => Switch(language), language.data.name, string.Format(LM.Get("culture_nav_line"), tally.Realms.Count, tally.Cities));
        }
    }

    // 通行之国：这一国几成的城说这门语言；底下一条新学、改说、失传
    private void DrawRealms(Pane card, Tally own)
    {
        const float row = 44f, foot = 52f;
        List<KeyValuePair<Kingdom, int>> realms = own.Realms.OrderByDescending(item => item.Value).ToList();
        if (realms.Count == 0) card.Text(LM.Get("language_no_realm"), 0f, 0f, card.W, 30f, ShellColors.Muted, 14f);
        int room = Mathf.Max(1, (int)((card.H - foot) / row));
        Kingdom origin = _language.data.creator_kingdom_id > 0 ? World.world.kingdoms.get(_language.data.creator_kingdom_id) : null;
        for (int i = 0; i < realms.Count && i < room; i++)
        {
            Kingdom kingdom = realms[i].Key;
            int held = realms[i].Value, all = Mathf.Max(1, kingdom.cities?.Count ?? 1);
            float share = Mathf.Clamp01(held / (float)all);
            Pane cell = card.Cell(0f, i * row, card.W, row - 4f, kingdom == origin);
            cell.Flag(kingdom, 6f, 6f, 40f);
            cell.Text(kingdom.GetKingdomName(), 54f, 0f, 120f, cell.H, kingdom == origin ? ShellColors.Gold : ShellColors.Text, 15f);
            cell.Bar(178f, cell.H / 2f - 5f, cell.W - 178f - 128f, 10f, (share, ShellColors.Gold));
            cell.Text($"{share * 100f:0}%", cell.W - 122f, 0f, 48f, cell.H, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Text(string.Format(LM.Get("empire_cities_value"), held), cell.W - 70f, 0f, 62f, cell.H, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, cell.W, cell.H, () => KingdomOverviewWindow.Open(kingdom), kingdom.GetKingdomFullName(),
                string.Format(LM.Get("language_realm_line"), held, all));
        }

        int learned = _language.getSpeakersNew(), turned = _language.getSpeakersConverted(), lost = _language.getSpeakersLost();
        float total = Mathf.Max(1, learned + turned + lost), y = card.H - foot + 6f;
        card.Icon("wheat", 0f, y - 4f, 22f);
        card.Text(LM.Get("language_flow"), 28f, y - 4f, 44f, 22f, ShellColors.Muted, 13f);
        card.Bar(76f, y + 1f, card.W - 76f, 12f, (learned / total, ShellColors.Green), (turned / total, ShellColors.Cyan), (lost / total, ShellColors.Red));
        float third = card.W / 3f;
        card.Text(string.Format(LM.Get("language_flow_new"), learned), 0f, y + 20f, third, 20f, ShellColors.Green, 13f);
        card.Text(string.Format(LM.Get("language_flow_turned"), turned), third, y + 20f, third, 20f, ShellColors.Cyan, 13f, TextAnchor.MiddleCenter);
        card.Text(string.Format(LM.Get("language_flow_lost"), lost), 2f * third, y + 20f, third, 20f, ShellColors.Red, 13f, TextAnchor.MiddleRight);
        card.Hit(0f, y - 6f, card.W, foot, null, LM.Get("language_flow"), LM.Get("language_flow_tip"));
    }

    // 典籍：按类各几本，点了去典籍页；底下是最新的一本
    private void DrawShelf(Pane card, List<Book> books)
    {
        const int columns = 3;
        float wide = (card.W - 6f * (columns - 1)) / columns, tall = 62f;
        for (int i = 0; i < Categories.Length; i++)
        {
            string category = Categories[i];
            int count = books.Count(book => CultureBooksWindow.GetCategory(book) == category);
            card.Tile(i % columns * (wide + 6f), i / columns * (tall + 6f), wide, tall, CultureBooksWindow.IconOfCategory(category), LM.Get($"culture_books_category_{category}"),
                count.ToString(), count > 0 ? ShellColors.Gold : ShellColors.Muted, false, count > 0, () => PickCategory(category));
        }
        Book latest = books.OrderByDescending(book => book.data.created_time).FirstOrDefault();
        float y = 2f * (tall + 6f) + 2f;
        if (latest == null || y + 34f > card.H) return;
        Pane line = card.Cell(0f, y, card.W, 34f);
        line.Icon(CultureBooksWindow.IconOfCategory(CultureBooksWindow.GetCategory(latest)), 6f, 5f, 24f);
        line.Text("《" + latest.name + "》", 36f, 0f, line.W - 150f, 34f, ShellColors.Text, 14f);
        line.Text(latest.data.author_name, line.W - 112f, 0f, 106f, 34f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        line.Hit(0f, 0f, line.W, 34f, () => PickCategory(AnyCategory), "《" + latest.name + "》", BookLine(latest));
    }

    private void PickCategory(string category)
    {
        _category = category;
        _bookPage = 0;
        Go(Books);
    }

    private void DrawTraits(Pane card)
    {
        List<LanguageTrait> traits = _language.getTraits().ToList();
        if (traits.Count == 0)
        {
            card.Empty("seal", LM.Get("label_none"));
            return;
        }
        const int columns = 2;
        float wide = (card.W - 6f) / columns, tall = Mathf.Min(74f, (card.H - 6f * 2f) / 3f);
        for (int i = 0; i < traits.Count && i < columns * 3; i++)
        {
            LanguageTrait trait = traits[i];
            card.Tile(i % columns * (wide + 6f), i / columns * (tall + 6f), wide, tall, trait.getSprite(), trait.getTranslatedName(), null, null, false, true, null,
                trait.getTranslatedDescription());
        }
    }

    // ───────── 典籍 ─────────
    private static string BookLine(Book book) =>
        $"{LM.Get($"culture_books_category_{CultureBooksWindow.GetCategory(book)}")} · {book.data.author_name} · {book.data.author_city_name ?? book.data.author_kingdom_name}";

    private void DrawBooks(Pane page)
    {
        List<Book> books = LanguageBooks();
        var chips = new List<(string, bool, UnityAction)> { (LM.Get("language_books_all"), _category == AnyCategory, () => PickCategory(AnyCategory)) };
        chips.AddRange(Categories.Select(category => (LM.Get($"culture_books_category_{category}"), _category == category, (UnityAction)(() => PickCategory(category)))));
        float top = RealmShell.Head(page, chips.ToArray(), ("open_book", books.Count.ToString(), ShellColors.Gold, LM.Get(Books)));
        List<Book> shown = books.Where(book => _category == AnyCategory || CultureBooksWindow.GetCategory(book) == _category)
            .OrderByDescending(book => book.data.created_time).ToList();
        Pane card = page.Card(0f, top, page.W, page.H - top);
        if (shown.Count == 0)
        {
            card.Empty("open_book", LM.Get("label_none"));
            return;
        }
        int pages = (shown.Count + BooksPerPage - 1) / BooksPerPage;
        _bookPage = Mathf.Clamp(_bookPage, 0, pages - 1);
        const int columns = 3;
        float wide = (card.W - 8f * (columns - 1)) / columns, tall = (card.H - 34f - 6f * (BooksPerPage / columns - 1)) / (BooksPerPage / columns);
        List<Book> list = shown.Skip(_bookPage * BooksPerPage).Take(BooksPerPage).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            Book book = list[i];
            Pane cell = card.Cell(i % columns * (wide + 8f), i / columns * (tall + 6f), wide, tall);
            cell.Icon(CultureBooksWindow.IconOfCategory(CultureBooksWindow.GetCategory(book)), 8f, (tall - 30f) / 2f, 30f);
            cell.Text("《" + book.name + "》", 46f, 2f, wide - 52f, tall / 2f, ShellColors.Text, 15f);
            cell.Text($"{book.data.author_name} · {Date.getYear(book.data.created_time)}", 46f, tall / 2f - 2f, wide - 52f, tall / 2f, ShellColors.Muted, 13f);
            cell.Hit(0f, 0f, wide, tall, null, "《" + book.name + "》", BookLine(book));
        }
        card.Pager(card.W, card.H - 26f, _bookPage, pages, turn =>
        {
            _bookPage = turn;
            Refresh();
        });
    }

    // ───────── 天下语言 ─────────
    private void DrawAll(Pane page)
    {
        Dictionary<Language, Tally> census = Census(out int cities, out _);
        List<Language> languages = (World.world?.languages?.list ?? new List<Language>()).Where(Alive)
            .OrderByDescending(language => census.TryGetValue(language, out Tally tally) ? tally.Cities : 0).ThenByDescending(language => language.countUnits()).ToList();
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[] { (LM.Get(All), true, null) }, ("open_book", languages.Count.ToString(), ShellColors.Text, null));
        Pane card = page.Card(0f, top, page.W, page.H - top);
        if (languages.Count == 0)
        {
            card.Empty("open_book", LM.Get("label_none"));
            return;
        }
        const int columns = 4;
        const float tall = 64f;
        float wide = (card.W - 8f * (columns - 1) - 8f) / columns;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (languages.Count + columns - 1) / columns * (tall + 6f), "languages:all");
        for (int i = 0; i < languages.Count; i++)
        {
            Language language = languages[i];
            Tally tally = census.TryGetValue(language, out Tally found) ? found : new Tally();
            Pane cell = list.Cell(i % columns * (wide + 8f), i / columns * (tall + 6f), wide, tall, language == _language);
            cell.Fill(8f, 8f, 6f, tall - 16f, Ink(language));
            cell.Text(language.data.name, 22f, 6f, wide - 82f, 26f, language == _language ? ShellColors.Gold : ShellColors.Text, 16f);
            cell.Text(string.Format(LM.Get("culture_nav_line"), tally.Realms.Count, tally.Cities), 22f, 32f, wide - 30f, 22f, ShellColors.Muted, 13f);
            cell.Text($"{tally.Cities * 100f / Mathf.Max(1, cities):0}%", wide - 58f, 6f, 50f, 26f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, wide, tall, () => Switch(language), language.data.name);
        }
    }
}
