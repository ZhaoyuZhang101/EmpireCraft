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

// 名录窗口(参考稿 Tasks/ui-mockups/registry-window.png)：原版十二个列表(王国、城市、同盟、战争、军队、宗族、家族、族群、
// 文化、宗教、语言、谋划)并成一个窗口，左栏换类别，原版各列表窗口改道到对应的一页(见 RegistryRedirectPatch)。
//   中间 → 卡片格，顶上换排序、搜名字；每张卡片底下一条按当前排序项画的比例条
//   右边 → 点一张卡片先选中：简图上标出它在哪，下面是摘要和「打开」；打开走原版的窗口 id，由各自的改道接到模组窗口
// 这里只是看和跳转，不改任何东西。
public class RegistryWindow : ShellWindow<RegistryWindow>
{
    public const string Kingdoms = "registry_kingdoms", Cities = "registry_cities", Alliances = "registry_alliances", Wars = "registry_wars",
        Armies = "registry_armies", Clans = "registry_clans", Families = "registry_families", Kinds = "registry_subspecies",
        Cultures = "registry_cultures", Religions = "registry_religions", Languages = "registry_languages", Plots = "registry_plots";
    private const string People = "registry_sort_people", CityCount = "registry_sort_cities", Army = "registry_sort_army", Age = "registry_sort_age",
        Members = "registry_sort_members", Realms = "registry_sort_realms", Renown = "registry_sort_renown", Progress = "registry_sort_progress";
    private const float CardH = 84f, Side = 326f;

    private sealed class Entry
    {
        public object Ref;
        public string Name, Sub;
        public Kingdom A, B;
        public Sprite Picture;
        public Color32 Tint;
        public (string icon, string text)[] Stats;
        public float[] Sort;
        // 战争：攻守兵力
        public float Left, Right;
    }

    private sealed class Kind
    {
        public string Id, Icon, Vanilla;
        public string[] Sorts;
        public Func<int> Count;
        public Func<IEnumerable<Entry>> Items;
    }

    private sealed class Detail
    {
        public PersonView Person;
        public string Post, Note, Right, Legend;
        public Kingdom Realm;
        public readonly List<(string icon, string label, string value, Color32 color)> Lines = new();
        public Func<City, Color32?> Color = _ => null;
        public List<Kingdom> Focus = new();
        public UnityAction Open;
    }

    private static readonly Kind[] All =
    {
        new() { Id = Kingdoms, Icon = "banners", Vanilla = "list_kingdoms", Sorts = new[] { People, CityCount, Army, Age }, Count = () => RealmList().Count(), Items = KingdomItems },
        new() { Id = Cities, Icon = "city", Vanilla = "list_cities", Sorts = new[] { People, Army, Age }, Count = () => CityList().Count(), Items = CityItems },
        new() { Id = Alliances, Icon = "chain", Vanilla = "list_alliances", Sorts = new[] { People, Realms, Army, Age }, Count = () => Live(World.world?.alliances?.list).Count(), Items = AllianceItems },
        new() { Id = Wars, Icon = "swords", Vanilla = "list_wars", Sorts = new[] { Age, Army }, Count = () => WarList().Count(), Items = WarItems },
        new() { Id = Armies, Icon = "helmet", Vanilla = "list_armies", Sorts = new[] { Army }, Count = () => ArmyList().Count(), Items = ArmyItems },
        new() { Id = Clans, Icon = "gentry", Vanilla = "list_clans", Sorts = new[] { Members, Renown, Age }, Count = () => Live(World.world?.clans?.list).Count(), Items = ClanItems },
        new() { Id = Families, Icon = "phoenix", Vanilla = "list_families", Sorts = new[] { Members, Age }, Count = () => Live(World.world?.families?.list).Count(), Items = FamilyItems },
        new() { Id = Kinds, Icon = "people", Vanilla = "list_subspecies", Sorts = new[] { Members, Age }, Count = () => Live(World.world?.subspecies?.list).Count(), Items = SubspeciesItems },
        new() { Id = Cultures, Icon = "open_book", Vanilla = "list_cultures", Sorts = new[] { Members, CityCount, Realms, Age }, Count = () => Live(World.world?.cultures?.list).Count(), Items = CultureItems },
        new() { Id = Religions, Icon = "temple", Vanilla = "list_religions", Sorts = new[] { Members, CityCount, Realms, Age }, Count = () => Live(World.world?.religions?.list).Count(), Items = ReligionItems },
        new() { Id = Languages, Icon = "brush", Vanilla = "list_languages", Sorts = new[] { Members, Age }, Count = () => Live(World.world?.languages?.list).Count(), Items = LanguageItems },
        new() { Id = Plots, Icon = "axe", Vanilla = "list_plots", Sorts = new[] { Progress, Members }, Count = () => PlotList().Count(), Items = PlotItems }
    };

    private static string _pendingKind = Kingdoms;
    // 当前这一类的条目：换类别、重新打开时重取，点卡片、翻页、换排序不重取
    private static List<Entry> _items;
    private static string _itemsOf;

    private string _kind = Kingdoms;
    private int _sort, _page;
    private string _word = "";
    private object _picked;

    public static bool Open(string kind)
    {
        if (All.All(item => item.Id != kind)) return false;
        _pendingKind = kind;
        _items = null;
        ScrollWindow.showWindow(nameof(RegistryWindow));
        return true;
    }

    // 原版列表窗口的 id → 这里的哪一页
    public static string KindOfVanilla(string vanilla) => All.FirstOrDefault(item => item.Vanilla == vanilla)?.Id;

    protected override void OnOpen()
    {
        if (_kind != _pendingKind)
        {
            _sort = _page = 0;
            _word = "";
            _picked = null;
        }
        _kind = _pendingKind;
        _items = null;
        RealmMiniMap.Invalidate();
    }

    private Kind Current => All.FirstOrDefault(item => item.Id == _kind) ?? All[0];

    // ───────── 取数 ─────────
    private static IEnumerable<T> Live<T>(List<T> list) where T : NanoObject => (list ?? new List<T>()).Where(item => item != null && !item.isRekt());

    private static IEnumerable<Kingdom> RealmList() => Live(World.world?.kingdoms?.list).Where(kingdom => kingdom.data != null && !kingdom.isNeutral());

    private static IEnumerable<City> CityList() => (World.world?.cities ?? Enumerable.Empty<City>()).Where(city => city?.data != null && !city.isRekt());

    private static IEnumerable<War> WarList() => Live(World.world?.wars?.list).Where(war => war.data != null && !war.hasEnded() && Ok(war.getMainAttacker()));

    private static IEnumerable<Army> ArmyList() => Live(World.world?.armies?.list).Where(army => army.data != null && army.hasCity() && Ok(army.getKingdom()));

    private static IEnumerable<Plot> PlotList() => Live(World.world?.plots?.list).Where(plot => plot.data != null && plot.getAsset() != null && plot.isActive());

    private static bool Ok(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static float Years(double created) => Mathf.Max(0f, (float)((World.world.getCurWorldTime() - created) / 60.0 / 12.0));

    private static string Short(float value) => UIHelper.ShortCount(value);

    private static Color32 Ink(ColorAsset color) => color == null ? ShellColors.Blank : (Color32)color.getColorMain();

    private static IEnumerable<Entry> KingdomItems() => RealmList().Select(kingdom => new Entry
    {
        Ref = kingdom, Name = kingdom.GetKingdomName(), Sub = DiplomacyLedger.Standing(kingdom) + " · " + kingdom.GetEmpireCraftCulture(true), A = kingdom,
        Stats = new[] { ("city", kingdom.countCities().ToString()), ("people", Short(kingdom.getPopulationPeople())), ("helmet", Short(kingdom.countTotalWarriors())) },
        Sort = new[] { kingdom.getPopulationPeople(), kingdom.countCities(), kingdom.countTotalWarriors(), Years(kingdom.data.created_time) }
    });

    private static IEnumerable<Entry> CityItems() => CityList().Select(city => new Entry
    {
        Ref = city, Name = city.GetCityName(), Sub = Ok(city.kingdom) ? city.kingdom.GetKingdomName() : "", A = Ok(city.kingdom) ? city.kingdom : null,
        Stats = new[] { ("people", Short(city.getPopulationPeople())), ("helmet", Short(city.countWarriors())), ("title", city.countZones().ToString()) },
        Sort = new[] { city.getPopulationPeople(), city.countWarriors(), Years(city.data.created_time) }
    });

    private static Kingdom Head(Alliance alliance) =>
        alliance.kingdoms_list.Where(Ok).OrderByDescending(kingdom => kingdom.getPopulationPeople()).FirstOrDefault();

    private static IEnumerable<Entry> AllianceItems() => Live(World.world?.alliances?.list).Where(alliance => alliance.data != null).Select(alliance => new Entry
    {
        Ref = alliance, Name = alliance.data.name, Sub = Head(alliance)?.GetKingdomName() ?? "", A = Head(alliance),
        Stats = new[] { ("banners", alliance.countKingdoms().ToString()), ("people", Short(alliance.countPopulation())), ("helmet", Short(alliance.countWarriors())) },
        Sort = new[] { alliance.countPopulation(), alliance.countKingdoms(), alliance.countWarriors(), Years(alliance.data.created_time) }
    });

    private static IEnumerable<Entry> WarItems() => WarList().Select(war => new Entry
    {
        Ref = war, Name = war.data.name, Sub = string.Format(LM.Get("registry_years"), Years(war.data.created_time).ToString("0")),
        A = war.getMainAttacker(), B = Ok(war.getMainDefender()) ? war.getMainDefender() : null,
        Left = war.countAttackersWarriors(), Right = war.countDefendersWarriors(),
        Sort = new[] { Years(war.data.created_time), war.countTotalArmy() }
    });

    private static IEnumerable<Entry> ArmyItems() => ArmyList().Select(army =>
    {
        City city = army.getCity();
        Actor captain = army.hasCaptain() ? army.getCaptain() : null;
        return new Entry
        {
            Ref = army, Name = city.GetCityName(), Sub = army.getKingdom().GetKingdomName(), A = army.getKingdom(),
            Stats = new[] { ("helmet", Short(army.countUnits())), ("swords", army.countMelee().ToString()), ("tower", army.countRange().ToString()) }
                .Concat(captain?.data != null && captain.isAlive() ? new[] { ("staff", captain.getName()) } : Array.Empty<(string, string)>()).Take(3).ToArray(),
            Sort = new[] { (float)army.countUnits() }
        };
    });

    private static IEnumerable<Entry> ClanItems() => Live(World.world?.clans?.list).Where(clan => clan.data != null).Select(clan =>
    {
        Actor chief = clan.getChief();
        Kingdom realm = chief?.data != null && chief.isAlive() && Ok(chief.kingdom) ? chief.kingdom : null;
        return new Entry
        {
            Ref = clan, Name = clan.data.name, Sub = realm?.GetKingdomName() ?? "", A = realm, Tint = Ink(clan.getColor()),
            Stats = new[] { ("people", clan.countUnits().ToString()), ("crown", Short(clan.getRenown())) },
            Sort = new[] { clan.countUnits(), clan.getRenown(), Years(clan.data.created_time) }
        };
    });

    private static IEnumerable<Entry> FamilyItems() => Live(World.world?.families?.list).Where(family => family.data != null).Select(family => new Entry
    {
        Ref = family, Name = family.data.name, Sub = family.getFoundedDate(), Tint = Ink(family.getColor()),
        Stats = new[] { ("people", family.countUnits().ToString()), ("gourd", family.countChildren().ToString()) },
        Sort = new[] { family.countUnits(), Years(family.data.created_time) }
    });

    private static IEnumerable<Entry> SubspeciesItems() => Live(World.world?.subspecies?.list).Where(kind => kind.data != null).Select(kind =>
    {
        Sprite face = null;
        try { face = kind.getUnitSpriteForBanner(); }
        catch (Exception) { }
        return new Entry
        {
            Ref = kind, Name = kind.data.name, Sub = string.Format(LM.Get("subspecies_generation"), kind.getGeneration()), Picture = face, Tint = Ink(kind.getColor()),
            Stats = new[] { ("people", Short(kind.countUnits())), ("city", kind.countMainCities().ToString()) },
            Sort = new[] { kind.countUnits(), Years(kind.data.created_time) }
        };
    });

    private static IEnumerable<Entry> CultureItems() => Live(World.world?.cultures?.list).Where(culture => culture.data != null).Select(culture => new Entry
    {
        Ref = culture, Name = culture.data.name, Sub = culture.getFoundedDate(), Tint = Ink(culture.getColor()),
        Stats = new[] { ("people", Short(culture.countUnits())), ("city", culture.countCities().ToString()), ("banners", culture.countKingdoms().ToString()) },
        Sort = new[] { culture.countUnits(), culture.countCities(), culture.countKingdoms(), Years(culture.data.created_time) }
    });

    private static IEnumerable<Entry> ReligionItems() => Live(World.world?.religions?.list).Where(religion => religion.data != null).Select(religion => new Entry
    {
        Ref = religion, Name = religion.data.name, Sub = religion.getFoundedDate(), Tint = Ink(religion.getColor()),
        Stats = new[] { ("people", Short(religion.countUnits())), ("city", religion.countCities().ToString()), ("banners", religion.countKingdoms().ToString()) },
        Sort = new[] { religion.countUnits(), religion.countCities(), religion.countKingdoms(), Years(religion.data.created_time) }
    });

    private static IEnumerable<Entry> LanguageItems() => Live(World.world?.languages?.list).Where(language => language.data != null).Select(language => new Entry
    {
        Ref = language, Name = language.data.name, Sub = language.getFoundedDate(), Tint = Ink(language.getColor()),
        Stats = new[] { ("people", Short(language.countUnits())), ("open_book", language.books.count().ToString()) },
        Sort = new[] { language.countUnits(), Years(language.data.created_time) }
    });

    private static IEnumerable<Entry> PlotItems() => PlotList().Select(plot =>
    {
        Actor author = plot.getAuthor();
        bool alive = author?.data != null && author.isAlive();
        float share = Mathf.Clamp01(plot.getProgress() / Mathf.Max(1f, plot.getProgressMax()));
        return new Entry
        {
            Ref = plot, Name = LM.Get(plot.getAsset().getLocaleID()), Sub = alive ? author.getName() : plot.data.founder_name, Picture = plot.getSprite(),
            A = alive && Ok(author.kingdom) ? author.kingdom : null, Tint = ShellColors.Blank,
            Stats = new[] { ("seal", $"{share * 100f:0}%"), ("people", plot.units.Count.ToString()) },
            Sort = new[] { share * 100f, plot.units.Count }
        };
    });

    private List<Entry> Items()
    {
        if (_items == null || _itemsOf != _kind)
        {
            _items = Current.Items().ToList();
            _itemsOf = _kind;
        }
        IEnumerable<Entry> shown = _items;
        if (!string.IsNullOrWhiteSpace(_word))
            shown = shown.Where(entry => (entry.Name ?? "").IndexOf(_word, StringComparison.OrdinalIgnoreCase) >= 0 || (entry.Sub ?? "").IndexOf(_word, StringComparison.OrdinalIgnoreCase) >= 0);
        int sort = Mathf.Clamp(_sort, 0, Current.Sorts.Length - 1);
        return shown.OrderByDescending(entry => entry.Sort[sort]).ToList();
    }

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Kind current = Current;
        var head = new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("list"), Nation = ShellArt.DefaultNation, Name = LM.Get("RegistryWindow Title"), Line = LM.Get(current.Id),
            Foot = new List<(Sprite, string, UnityAction, string)>
            {
                (ShellArt.Icon("keys"), LM.Get("religion_nav_vanilla"), () => RegistryRedirectPatch.OpenVanilla(current.Vanilla), null)
            }
        };
        Shell.DrawRail(head, _kind, All.Select(kind =>
        {
            int count = kind.Count();
            return new RailNavItem { Id = kind.Id, Label = LM.Get(kind.Id), Icon = ShellArt.Icon(kind.Icon), Open = () => Go(kind.Id), Count = count > 0 ? count.ToString() : null };
        }));
    }

    private void Go(string kind)
    {
        if (kind == _kind) return;
        _pendingKind = _kind = kind;
        _sort = _page = 0;
        _word = "";
        _picked = null;
        _items = null;
        RealmMiniMap.Invalidate();
        Refresh();
    }

    private void Pick(Entry entry)
    {
        if (ReferenceEquals(_picked, entry.Ref)) return;
        _picked = entry.Ref;
        RealmMiniMap.Invalidate();
        Refresh();
    }

    // ───────── 页面 ─────────
    protected override void DrawPage(Pane page)
    {
        Kind current = Current;
        List<Entry> items = Items();
        int sort = Mathf.Clamp(_sort, 0, current.Sorts.Length - 1);
        (string, bool, UnityAction)[] chips = current.Sorts.Select((key, index) => (LM.Get(key), index == sort, (UnityAction)(() =>
        {
            _sort = index;
            _page = 0;
            Refresh();
        }))).ToArray();
        float top = RealmShell.Head(page, chips, (current.Icon, items.Count.ToString(), ShellColors.Gold, LM.Get(current.Id)));
        page.Search(chips.Sum(chip => Pane.TextWidth(chip.Item1, 16f) + 32f) + 6f, 0f, 170f, _word, LM.Get("registry_search"), word =>
        {
            _word = word ?? "";
            _page = 0;
            Refresh();
        });

        Entry picked = items.FirstOrDefault(entry => ReferenceEquals(entry.Ref, _picked)) ?? items.FirstOrDefault();
        _picked = picked?.Ref;
        float wide = page.W - Side - 8f, tall = page.H - top;
        Pane card = page.Card(0f, top, wide, tall, LM.Get(current.Id), current.Icon);
        if (items.Count == 0) card.Empty(current.Icon, LM.Get("label_none"));
        else DrawCards(card, items, picked, sort);

        const float map = 286f;
        Detail detail = picked == null ? new Detail() : Describe(picked);
        Pane chart = page.Card(page.W - Side, top, Side, map, LM.Get("registry_where"), "title", detail.Legend);
        ShellMap.Cities(chart, 0f, 0f, chart.W, chart.H, $"registry:{_kind}:{(picked?.Ref as NanoObject)?.getID() ?? 0}", detail.Focus, LM.Get("mini_map_zoom_hint"),
            detail.Color, null, null, null, city => $"{(Ok(city.kingdom) ? city.kingdom.GetKingdomName() : "")} · {city.GetCityName()}", CultureNav.OpenCity);
        Pane info = page.Card(page.W - Side, top + map + 8f, Side, tall - map - 8f, picked?.Name ?? LM.Get(current.Id), current.Icon, detail.Right, true);
        if (picked == null) info.Empty(current.Icon, LM.Get("label_none"));
        else DrawDetail(info, picked, detail);
    }

    private void DrawCards(Pane card, List<Entry> items, Entry picked, int sort)
    {
        bool war = _kind == Wars;
        int columns = war ? 1 : 2, rows = Mathf.Max(1, (int)((card.H - 30f) / (CardH + 6f))), per = columns * rows;
        int pages = (items.Count + per - 1) / per;
        _page = Mathf.Clamp(_page, 0, pages - 1);
        float wide = (card.W - 6f * (columns - 1)) / columns, most = Mathf.Max(1f, items.Max(entry => entry.Sort[sort]));
        for (int i = 0; i < per && _page * per + i < items.Count; i++)
        {
            Entry entry = items[_page * per + i];
            Pane cell = card.Cell(i % columns * (wide + 6f), i / columns * (CardH + 6f), wide, CardH, entry == picked);
            if (war) DrawWarCard(cell, entry);
            else DrawCard(cell, entry, entry.Sort[sort] / most);
            cell.Hit(0f, 0f, wide, CardH, () => Pick(entry), entry.Name, LM.Get("registry_pick_hint"));
        }
        card.Pager(card.W, card.H - 26f, _page, pages, turn =>
        {
            _page = turn;
            Refresh();
        });
    }

    // 卡片左边那一块：有国旗画国旗(城、军、同盟画所属之国的)，有小像画小像，否则一块本色
    private static void DrawBadge(Pane cell, Entry entry, float x, float y, float width, string icon)
    {
        // 宗族、家族、文化、宗教、语言、同盟画各自的徽记(见 EmblemWindow)；族群、谋划有小像的仍画小像
        if (entry.Picture == null && entry.Ref is NanoObject meta && EmblemWindow.Draw(cell, meta, x + (width - 48f) / 2f, y, 48f)) return;
        if (entry.Picture != null)
        {
            cell.Fill(x + (width - 48f) / 2f, y, 48f, 48f, ShellColors.Alpha(entry.Tint, 0.45f));
            cell.Picture(entry.Picture, x + (width - 44f) / 2f, y + 2f, 44f, 44f);
        }
        else if (entry.A != null) cell.Flag(entry.A, x, y, width);
        else
        {
            cell.Fill(x + (width - 48f) / 2f, y, 48f, 48f, entry.Tint);
            cell.Icon(icon, x + (width - 32f) / 2f, y + 8f, 32f);
        }
    }

    private void DrawCard(Pane cell, Entry entry, float share)
    {
        const float badge = 72f, left = 90f;
        DrawBadge(cell, entry, 8f, 16f, badge, Current.Icon);
        float wide = cell.W - left - 8f;
        float sub = Mathf.Min(wide * 0.55f, Pane.TextWidth(entry.Sub ?? "", 13f) + 4f);
        cell.Text(entry.Name, left, 4f, wide - sub - 4f, 24f, ShellColors.Text, 17f);
        cell.Text(entry.Sub, left + wide - sub, 6f, sub, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        float at = left;
        foreach ((string icon, string text) in entry.Stats ?? Array.Empty<(string, string)>())
            at += cell.IconText(icon, text, at, 30f, ShellColors.Text, 14f, (wide - 16f) / 3f) + 10f;
        cell.Bar(left, 66f, wide, 8f, (Mathf.Clamp01(share), ShellColors.Gold));
    }

    private static void DrawWarCard(Pane cell, Entry entry)
    {
        const float flag = 54f;
        cell.Flag(entry.A, 8f, 22f, flag);
        cell.Icon("swords", 8f + flag + 4f, 30f, 24f);
        if (entry.B != null) cell.Flag(entry.B, 8f + flag + 32f, 22f, flag);
        float left = 8f + 2f * flag + 42f, wide = cell.W - left - 8f, total = entry.Left + entry.Right;
        cell.Text(entry.Name, left, 4f, wide - 70f, 24f, ShellColors.Text, 17f);
        cell.Text(entry.Sub, left + wide - 66f, 6f, 66f, 20f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        float share = total <= 0f ? 0.5f : entry.Left / total;
        cell.Bar(left, 34f, wide, 10f, (share, ShellColors.Green), (1f - share, ShellColors.Red));
        cell.Text(Short(entry.Left), left, 48f, wide / 2f, 20f, ShellColors.Green, 13f);
        cell.Text(Short(entry.Right), left + wide / 2f, 48f, wide / 2f, 20f, ShellColors.Red, 13f, TextAnchor.MiddleRight);
    }

    // ───────── 右边：选中的这一个 ─────────
    private static void Show(string id) => ScrollWindow.showWindow(id);

    private static string Line(string key) => LM.Get(key);

    private static Detail Describe(Entry entry)
    {
        var detail = new Detail();
        void Add(string icon, string label, string value, Color32? color = null)
        {
            if (!string.IsNullOrEmpty(value)) detail.Lines.Add((icon, Line(label), value, color ?? ShellColors.Text));
        }
        void Lead(Actor actor, string post, Kingdom realm)
        {
            if (actor?.data == null || !actor.isAlive()) return;
            detail.Person = PersonView.Of(actor);
            string rank = ShellPeople.Rank(detail.Person);
            detail.Post = string.IsNullOrEmpty(rank) ? post : rank;
            detail.Note = string.Format(LM.Get("realm_age"), detail.Person.Age);
            detail.Realm = realm;
        }
        Func<City, Color32?> Gold(Func<City, bool> own) => city => own(city) ? ShellColors.Gold : (Color32?)null;
        switch (entry.Ref)
        {
            case Kingdom kingdom:
                detail.Right = DiplomacyLedger.Standing(kingdom);
                Lead(kingdom.king, Line("registry_ruler"), kingdom);
                Add("city", "registry_capital", kingdom.capital?.data != null ? kingdom.capital.GetCityName() : null);
                Add("calendar", "registry_founded", kingdom.getFoundedDate());
                Add("chain", "registry_alliance", kingdom.getAlliance()?.data?.name, ShellColors.Gold);
                int wars = WarList().Count(war => war.hasKingdom(kingdom));
                Add("swords", "registry_wars", wars > 0 ? wars.ToString() : null, ShellColors.Red);
                detail.Color = Gold(city => city.kingdom == kingdom);
                detail.Focus.Add(kingdom);
                detail.Open = () => { SelectedMetas.selected_kingdom = kingdom; Show("kingdom"); };
                break;
            case City city:
                detail.Right = entry.Sub;
                Lead(city.leader, Line("registry_city_leader"), city.kingdom);
                Add("people", People, Short(city.getPopulationPeople()));
                Add("helmet", Army, Short(city.countWarriors()));
                Add("title", "registry_zones", city.countZones().ToString());
                Add("calendar", "registry_founded", city.getFoundedDate());
                detail.Color = Gold(other => other == city);
                if (Ok(city.kingdom)) detail.Focus.Add(city.kingdom);
                detail.Open = () => { SelectedMetas.selected_city = city; Show("city"); };
                break;
            case Alliance alliance:
                Kingdom head = Head(alliance);
                detail.Right = string.Format(LM.Get("registry_realm_count"), alliance.countKingdoms());
                if (head != null) Lead(head.king, Line("registry_ruler"), head);
                Add("banners", "registry_head", head?.GetKingdomName(), ShellColors.Gold);
                Add("people", People, Short(alliance.countPopulation()));
                Add("helmet", Army, Short(alliance.countWarriors()));
                Add("calendar", "registry_founded", alliance.getFoundedDate());
                detail.Color = Gold(other => alliance.kingdoms_hashset.Contains(other.kingdom));
                detail.Focus.AddRange(alliance.kingdoms_list.Where(Ok));
                detail.Open = () => { SelectedMetas.selected_alliance = alliance; Show("alliance"); };
                break;
            case War war:
                detail.Right = entry.Sub;
                detail.Legend = $"<color=#{ColorUtility.ToHtmlStringRGB(ShellColors.Gold)}>■</color> {Line("registry_attack")}  <color=#{ColorUtility.ToHtmlStringRGB(ShellColors.Red)}>■</color> {Line("registry_defend")}";
                Add("seal", "registry_war_kind", war.getAsset() == null ? null : LM.Get(war.getAsset().localized_type));
                Add("calendar", "registry_started", war.getFoundedDate());
                Add("helmet", Army, $"{Short(entry.Left)} : {Short(entry.Right)}");
                Add("banners", Realms, $"{war.countAttackers()} : {war.countDefenders()}");
                Add("city", CityCount, $"{war.countAttackersCities()} : {war.countDefendersCities()}");
                detail.Color = other => !Ok(other.kingdom) ? null : war.isAttacker(other.kingdom) ? ShellColors.Gold : war.isDefender(other.kingdom) ? ShellColors.Red : (Color32?)null;
                detail.Focus.AddRange(new[] { entry.A, entry.B }.Where(Ok));
                detail.Open = () => { SelectedMetas.selected_war = war; Show("war"); };
                break;
            case Army army:
                City home = army.getCity();
                detail.Right = entry.Sub;
                Lead(army.hasCaptain() ? army.getCaptain() : null, Line("registry_captain"), army.getKingdom());
                Add("helmet", Army, Short(army.countUnits()));
                Add("swords", "registry_melee", army.countMelee().ToString());
                Add("tower", "registry_range", army.countRange().ToString());
                detail.Color = Gold(other => other == home);
                detail.Focus.Add(army.getKingdom());
                detail.Open = () => { SelectedMetas.selected_army = army; Show("army"); };
                break;
            case Clan clan:
                detail.Right = entry.Sub;
                Lead(clan.getChief(), Line("registry_chief"), entry.A);
                Add("people", Members, clan.countUnits().ToString());
                Add("crown", Renown, Short(clan.getRenown()));
                Add("calendar", "registry_founded", clan.getFoundedDate());
                detail.Color = Gold(other => other.leader?.clan == clan || other.kingdom?.king?.clan == clan);
                if (entry.A != null) detail.Focus.Add(entry.A);
                detail.Open = () => { SelectedMetas.selected_clan = clan; Show("clan"); };
                break;
            case Family family:
                Add("people", Members, family.countUnits().ToString());
                Add("gourd", "registry_children", family.countChildren().ToString());
                Add("calendar", "registry_founded", family.getFoundedDate());
                detail.Color = Gold(other => other.leader?.family == family || other.kingdom?.king?.family == family);
                detail.Open = () => { SelectedMetas.selected_family = family; Show("family"); };
                break;
            case Subspecies kind:
                detail.Right = entry.Sub;
                Add("people", Members, Short(kind.countUnits()));
                Add("city", CityCount, kind.countMainCities().ToString());
                Add("banners", Realms, kind.countMainKingdoms().ToString());
                Add("calendar", "registry_founded", kind.getFoundedDate());
                detail.Color = other => other.getMainSubspecies() == kind ? Ink(kind.getColor()) : (Color32?)null;
                detail.Open = () => { SelectedMetas.selected_subspecies = kind; Show("subspecies"); };
                break;
            case Culture culture:
                Add("people", Members, Short(culture.countUnits()));
                Add("city", CityCount, culture.countCities().ToString());
                Add("banners", Realms, culture.countKingdoms().ToString());
                Add("calendar", "registry_founded", culture.getFoundedDate());
                detail.Color = other => other.getCulture() == culture ? Ink(culture.getColor()) : (Color32?)null;
                detail.Open = () => { SelectedMetas.selected_culture = culture; Show("culture"); };
                break;
            case Religion religion:
                Add("people", Members, Short(religion.countUnits()));
                Add("city", CityCount, religion.countCities().ToString());
                Add("banners", Realms, religion.countKingdoms().ToString());
                Add("calendar", "registry_founded", religion.getFoundedDate());
                detail.Color = other => other.getReligion() == religion ? Ink(religion.getColor()) : (Color32?)null;
                detail.Open = () => { SelectedMetas.selected_religion = religion; Show("religion"); };
                break;
            case Language language:
                Add("people", Members, Short(language.countUnits()));
                Add("open_book", "registry_books", language.books.count().ToString());
                Add("calendar", "registry_founded", language.getFoundedDate());
                detail.Color = other => other.getLanguage() == language ? Ink(language.getColor()) : (Color32?)null;
                detail.Open = () => { SelectedMetas.selected_language = language; Show("language"); };
                break;
            case Plot plot:
                Actor author = plot.getAuthor();
                detail.Right = entry.Stats[0].text;
                Lead(author, Line("plot_author"), entry.A);
                Add("people", "plot_supporters", $"{plot.units.Count} / {plot.getMaxSupporters()}");
                Add("swords", "plot_power", plot.getPower().ToString());
                Add("banners", "plot_target", Ok(plot.target_kingdom) ? plot.target_kingdom.GetKingdomName() : plot.target_city?.data != null ? plot.target_city.GetCityName() : null, ShellColors.Red);
                Add("calendar", "registry_started", plot.getFoundedDate());
                City den = author?.data != null && author.isAlive() ? author.city : null;
                detail.Legend = $"<color=#{ColorUtility.ToHtmlStringRGB(ShellColors.Gold)}>■</color> {Line("plot_author")}  <color=#{ColorUtility.ToHtmlStringRGB(ShellColors.Red)}>■</color> {Line("plot_target")}";
                detail.Color = other => other == plot.target_city || (plot.target_city == null && Ok(plot.target_kingdom) && other.kingdom == plot.target_kingdom) ? ShellColors.Red
                    : den != null && other == den ? ShellColors.Gold : (Color32?)null;
                if (entry.A != null) detail.Focus.Add(entry.A);
                detail.Open = () => { SelectedMetas.selected_plot = plot; Show("plot"); };
                break;
        }
        return detail;
    }

    private void DrawDetail(Pane card, Entry entry, Detail detail)
    {
        float at = 0f;
        if (entry.Ref is War)
        {
            const float flag = 96f;
            card.Flag(entry.A, 0f, 0f, flag);
            card.Icon("swords", (card.W - 34f) / 2f, 14f, 34f);
            if (entry.B != null) card.Flag(entry.B, card.W - flag, 0f, flag);
            at = 70f;
        }
        else if (detail.Person.Exists)
        {
            PersonView person = detail.Person;
            card.Person(0f, 0f, card.W, 64f, person, person.Name, detail.Post, detail.Note, realm: detail.Realm);
            at = 70f;
        }
        const float button = 34f;
        float room = card.H - at - button - 6f, step = Mathf.Min(34f, room / Mathf.Max(1, detail.Lines.Count));
        for (int i = 0; i < detail.Lines.Count; i++)
        {
            (string icon, string label, string value, Color32 color) = detail.Lines[i];
            float y = at + i * step;
            card.Icon(icon, 0f, y + (step - 24f) / 2f, 24f);
            card.Text(label, 32f, y, 90f, step, ShellColors.Text, 15f);
            card.Text(value, 124f, y, card.W - 124f, step, color, 16f, TextAnchor.MiddleRight);
        }
        card.Button(LM.Get("registry_open"), 0f, card.H - button, card.W, button, detail.Open, false, detail.Open != null);
    }
}
