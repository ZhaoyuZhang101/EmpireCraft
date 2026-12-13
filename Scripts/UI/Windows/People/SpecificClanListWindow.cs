using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 天下宗族(参考稿 c06)：左栏分档(全部、皇族、世家、豪族、寒门、已绝)；页首搜索、排序(门第、人丁、居官、按姓归并)与物种；
// 下面三列四行的宗族卡：宗子头像、族名与等第、所在国旗、门第分，底行人丁、居官、田产。点卡打开宗族窗口的门第页。
// 各族的人数、物种、门第在打开窗口时算一遍(族多时逐族取族人要些工夫)，筛选翻页只用算好的
public partial class SpecificClanListWindow : ShellWindow<SpecificClanListWindow>
{
    private enum Filter { All, Ruling, Gentry, Local, Humble, Extinct }
    private enum Sort { Pedigree, People, Office, Surname }

    private sealed class Entry
    {
        public SpecificClan clan;
        public int living;
        // 族人：世家按族众(远支旁系，见 GentrySystem.Kin)，其余同在世人数
        public int members;
        public string species;
        public Empire ruling;
        public long group;
        // 居官几人、田产几城：逐人逐城数，用到才算
        private int _officials = -1, _land = -1;
        public int Officials => _officials >= 0 ? _officials : _officials = clan.LivingPeople.Count(SpecificClanWindow.OnOffice);
        public int Land => _land >= 0 ? _land : _land = LandEconomySystem.GetSpecificClanHoldings(clan).Count;
        public float Pedigree => ruling != null || !clan.gentry_assessed ? 0f : GentrySystem.Pedigree(clan);
    }

    private const int Columns = 3, Rows = 4, SpeciesChips = 4;

    private Filter _filter = Filter.All;
    private Sort _sort = Sort.Pedigree;
    // 空 = 全部物种
    private string _species = "", _search = "";
    private int _page;
    private readonly List<Entry> _entries = new();
    // 各姓有几支(卡上写"几支")
    private readonly Dictionary<long, int> _branches = new();

    // 每次打开重算各族数据；从宗族窗口返回时用原来算好的，筛选、页码也还在
    protected override void OnOpen() => Collect();

    private void Collect()
    {
        _entries.Clear();
        // 在位皇室按始祖宗族记一次(同一始祖的各支都算这家)
        var ruling = new Dictionary<SpecificClan, Empire>();
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            {
                if (empire?.data == null || empire.isRekt() || empire.IsArchived() || empire.EmpireSpecificClan == null) continue;
                SpecificClan root = empire.EmpireSpecificClan.GetRootClan();
                if (root != null && !ruling.ContainsKey(root)) ruling[root] = empire;
            }
        foreach (SpecificClan clan in SpecificClanManager._specificClans.ToList())
        {
            if (clan == null) continue;
            List<PersonalClanIdentity> living = clan.LivingPeople;
            PersonalClanIdentity sample = living.FirstOrDefault(person => !string.IsNullOrEmpty(person.species)) ??
                                          clan.SnapshotPeople().FirstOrDefault(person => person != null && !string.IsNullOrEmpty(person.species));
            if (sample == null) continue;
            SpecificClan clanRoot = clan.GetRootClan();
            ruling.TryGetValue(clanRoot ?? clan, out Empire empire);
            _entries.Add(new Entry
            {
                clan = clan, living = living.Count, members = GentrySystem.Members(clan, living.Count), species = sample.species,
                ruling = empire, group = clan.SurnameRoot()?.id ?? clan.id
            });
        }
        _branches.Clear();
        foreach (Entry entry in _entries) _branches[entry.group] = _branches.TryGetValue(entry.group, out int size) ? size + 1 : 1;
    }

    // ───────── 筛选与排序 ─────────
    private static bool Fits(Entry entry, Filter filter) => filter switch
    {
        Filter.Ruling => entry.ruling != null,
        Filter.Gentry => entry.clan.gentry && entry.living > 0,
        Filter.Local => entry.clan.gentry_local && entry.living > 0,
        Filter.Humble => entry.living > 0 && entry.ruling == null && !entry.clan.gentry && !entry.clan.gentry_local,
        Filter.Extinct => entry.living == 0,
        _ => entry.living > 0
    };

    private List<Entry> Shown()
    {
        IEnumerable<Entry> list = _entries.Where(entry => (_species.Length == 0 || entry.species == _species) && Fits(entry, _filter));
        if (_search.Length > 0) list = list.Where(entry => Matches(entry.clan, _search));
        if (_sort == Sort.Surname)
        {
            // 按姓归并：分了支的姓各占一组(人多的姓在前，组里本宗在前、再按分出先后)，单独的宗族排在最后
            List<List<Entry>> groups = list.GroupBy(entry => entry.group).Select(group => group.ToList()).ToList();
            return groups.Where(group => group.Count > 1).OrderByDescending(group => group.Sum(entry => entry.members))
                .SelectMany(group => group.OrderBy(entry => entry.clan.id == entry.group ? 0 : 1).ThenBy(entry => entry.clan.established_timestamp))
                .Concat(groups.Where(group => group.Count == 1).SelectMany(group => group).OrderByDescending(entry => entry.members)
                    .ThenBy(entry => entry.clan.established_timestamp)).ToList();
        }
        IOrderedEnumerable<Entry> ordered = _sort switch
        {
            Sort.People => list.OrderByDescending(entry => entry.members),
            Sort.Office => list.OrderByDescending(entry => entry.Officials),
            _ => list.OrderByDescending(entry => entry.ruling != null).ThenByDescending(entry => entry.Pedigree)
        };
        return ordered.ThenByDescending(entry => entry.members).ThenBy(entry => entry.clan.established_timestamp).ToList();
    }

    private static bool Matches(SpecificClan clan, string text)
    {
        bool Has(string value) => !string.IsNullOrEmpty(value) && value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
        if (Has(clan.GetDisplayName()) || Has(clan.name) || Has(clan.branch_label) || Has(clan.empire_name) ||
            clan.gentry_assessed && Has(GentrySystem.JunWang(clan))) return true;
        return clan.SnapshotPeople().Any(person => person != null && (Has(person.name) || Has(person.cityName) || Has(person.kingdomName)));
    }

    private void Set(Action change)
    {
        change();
        _page = 0;
        Refresh();
    }

    protected override void DrawRail()
    {
        List<Entry> alive = _entries.Where(entry => entry.living > 0).ToList();
        RailNavItem Nav(string icon, string key, Filter filter) => new()
        {
            Id = filter.ToString(), Icon = ShellArt.Icon(icon), Label = LM.Get(key), Count = _entries.Count(entry => Fits(entry, filter)).ToString(),
            Open = () => Set(() => _filter = filter)
        };
        Entry largest = alive.OrderByDescending(entry => entry.members).FirstOrDefault();
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("gentry"), Nation = ShellArt.DefaultNation, Name = LM.Get("clan_list_title"),
            Line = string.Format(LM.Get("clan_list_summary"), alive.Count, UIHelper.ShortCount(alive.Sum(entry => entry.members))),
            Foot = largest == null ? null : new List<(Sprite, string, UnityAction, string)>
            {
                (ShellArt.Icon("people"), largest.clan.GetDisplayName(), () => SpecificClanWindow.ShowClan(largest.clan),
                    LM.Get("clan_list_largest") + " · " + string.Format(LM.Get("clan_kpi_people"), UIHelper.ShortCount(largest.members)))
            }
        }, _filter.ToString(), new List<RailNavItem>
        {
            Nav("list", "clan_list_all", Filter.All), Nav("crown", "clan_list_ruling", Filter.Ruling), Nav("gentry", "clan_list_gentry", Filter.Gentry),
            Nav("farmland", "clan_list_local", Filter.Local), Nav("houses", "clanw_list_humble", Filter.Humble), Nav("tablet", "clan_list_extinct", Filter.Extinct)
        });
    }

    protected override void DrawPage(Pane page)
    {
        List<Entry> shown = Shown();
        if (!_listed)
        {
            DrawQuarter(page, shown);
            return;
        }
        const int perPage = Columns * Rows;
        int pages = Mathf.Max(1, Mathf.CeilToInt(shown.Count / (float)perPage));
        _page = Mathf.Clamp(_page, 0, pages - 1);

        RealmShell.Head(page, new (string, bool, UnityAction)[0]);
        float at = Views(page);
        page.Search(at, 0f, 160f, _search, LM.Get("clan_list_search"), text =>
        {
            _search = text;
            _page = 0;
            this.Later(Refresh);
        });
        at += 168f;
        void SortChip(string icon, Sort sort, string key) => at += page.IconChip(icon, at, 0f, _sort == sort, () => Set(() => _sort = sort), LM.Get(key)) + 5f;
        SortChip("temple", Sort.Pedigree, "clan_pedigree_score");
        SortChip("people", Sort.People, "clan_list_living");
        SortChip("hu", Sort.Office, "clan_list_officials");
        SortChip("phoenix", Sort.Surname, "clanw_list_surname");
        List<(string id, int count)> species = _entries.Where(entry => entry.living > 0).GroupBy(entry => entry.species)
            .Select(group => (group.Key, group.Count())).OrderByDescending(item => item.Item2).ToList();
        if (species.Count > 1)
        {
            at += 12f;
            foreach ((string id, int count) in species.Take(SpeciesChips))
            {
                ActorAsset asset = AssetManager.actor_library.get(id);
                string name = asset != null ? LM.Get(asset.getLocaleID()) : id;
                // 再点一下回到全部物种
                at += page.SpriteChip(asset?.getSpriteIcon(), at, 0f, _species == id, () => Set(() => _species = _species == id ? "" : id),
                    name + " · " + string.Format(LM.Get("clan_list_count"), count)) + 5f;
            }
        }
        float pager = page.Pager(page.W, 0f, _page, pages, target =>
        {
            _page = target;
            Refresh();
        });
        page.Text(string.Format(LM.Get("clan_list_count"), shown.Count), page.W - pager - 132f, 0f, 120f, 30f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);

        const float top = 38f, gap = 8f;
        if (shown.Count == 0)
        {
            page.Card(0f, top, page.W, page.H - top).Empty("gentry", LM.Get("clan_list_none"));
            return;
        }
        float width = (page.W - gap * (Columns - 1)) / Columns, height = (page.H - top - gap * (Rows - 1)) / Rows;
        int index = 0;
        foreach (Entry entry in shown.Skip(_page * perPage).Take(perPage))
        {
            DrawClan(page, index % Columns * (width + gap), top + index / Columns * (height + gap), width, height, entry);
            index++;
        }
    }

    private void DrawClan(Pane page, float x, float y, float width, float height, Entry entry)
    {
        SpecificClan clan = entry.clan;
        PersonalClanIdentity heir = SpecificClanWindow.Heir(clan) ?? SpecificClanManager.getPerson(clan.founder);
        PersonView lord = heir == null ? default : PersonView.Of(heir);
        (string standing, string hex) = SpecificClanWindow.Standing(clan, entry.ruling);
        Kingdom kingdom = lord.Alive ? lord.Kingdom : null;
        if (kingdom?.data == null || kingdom.isRekt()) kingdom = entry.ruling?.CoreKingdom;
        int siblings = _branches.TryGetValue(entry.group, out int size) ? size : 1;

        Pane card = page.Card(x, y, width, height);
        card.Fill(-8f, -6f, 4f, height - 12f, PeopleKit.Tone(SpecificClanWindow.ClanHex(clan)));
        // 先铺点击区，头像框与旗自己接点击
        card.Hit(-8f, -6f, width - 6f, height - 6f, () => SpecificClanWindow.ShowClan(clan), clan.GetDisplayName(), Detail(entry, heir, siblings));
        card.Avatar(lord, 0f, 2f, 60f, action: () => SpecificClanWindow.ShowClan(clan));
        bool flagged = kingdom?.data != null && !kingdom.isRekt();
        float wide = card.W - 72f - (flagged ? 52f : 0f);
        card.Text(clan.GetDisplayName(), 72f, 0f, wide, 24f, entry.living > 0 ? ShellColors.Gold : ShellColors.Muted, 18f);
        card.Text(standing, 72f, 24f, wide, 20f, PeopleKit.Tone(hex), 14f);
        card.Text(heir == null ? "" : LM.Get(entry.living > 0 ? "clan_list_heir" : "clan_list_last") + " " + heir.name, 72f, 44f, wide, 20f, ShellColors.Muted, 14f);
        if (flagged)
        {
            Kingdom target = kingdom;
            card.Flag(kingdom, card.W - 44f, 4f, 44f, () => KingdomOverviewWindow.Open(target));
        }
        // 门第分到世家那一线算满
        float line = card.H - 62f;
        bool assessed = entry.ruling == null && clan.gentry_assessed;
        card.Icon("temple", 0f, line - 4f, 24f, !assessed);
        card.Bar(32f, line + 3f, card.W - 78f, 10f, (assessed ? Mathf.Clamp01(entry.Pedigree / 100f) : 0f, ShellColors.Gold));
        card.Text(assessed ? Mathf.RoundToInt(entry.Pedigree).ToString() : "—", card.W - 42f, line - 4f, 42f, 24f, assessed ? ShellColors.Gold : ShellColors.Muted, 15f,
            TextAnchor.MiddleRight);

        float foot = card.H - 28f, cell = card.W / 4f;
        void Fact(int index, string icon, string value, Color32 color) => card.IconText(icon, value, index * cell, foot, color, 15f, cell - 32f);
        Fact(0, "people", UIHelper.ShortCount(entry.members), entry.living > 0 ? ShellColors.Green : ShellColors.Red);
        Fact(1, "hu", entry.Officials.ToString(), entry.Officials > 0 ? ShellColors.Gold : ShellColors.Muted);
        Fact(2, "farmland", entry.Land.ToString(), entry.Land > 0 ? ShellColors.Cyan : ShellColors.Muted);
        Fact(3, "houses", siblings.ToString(), siblings > 1 ? ShellColors.Text : ShellColors.Muted);
    }

    private static string Detail(Entry entry, PersonalClanIdentity heir, int siblings)
    {
        SpecificClan clan = entry.clan;
        List<PersonalClanIdentity> people = clan.SnapshotPeople().Where(person => person != null).ToList();
        PersonalClanIdentity founder = SpecificClanManager.getPerson(clan.founder);
        int generations = people.Count == 0 ? 0 : people.Max(person =>
            founder != null && founder.generation > 0 && person.generation >= founder.generation
                ? person.generation - founder.generation + 1 : Mathf.Max(1, person.generation));
        var lines = new List<string>();
        if (clan.gentry_assessed) lines.Add(string.Format(LM.Get("clan_list_seat"), GentrySystem.JunWang(clan)));
        if (heir != null) lines.Add($"{LM.Get(entry.living > 0 ? "clan_list_heir" : "clan_list_last")} {heir.name} · {SpecificClanWindow.Post(heir)}");
        lines.Add($"{LM.Get(entry.members > entry.living ? "clan_list_kin" : "clan_list_living")} {UIHelper.ShortCount(entry.members)}");
        lines.Add($"{LM.Get("clan_list_generations")} {generations}");
        lines.Add($"{LM.Get("clan_list_officials")} {entry.Officials}");
        lines.Add($"{LM.Get("clan_list_land")} {string.Format(LM.Get("clan_kpi_cities"), entry.Land)}");
        if (siblings > 1) lines.Add(string.Format(LM.Get("clan_group_header"), (SpecificClanManager.Get(entry.group) ?? clan).GetDisplayName(), siblings));
        return string.Join("\n", lines);
    }
}
