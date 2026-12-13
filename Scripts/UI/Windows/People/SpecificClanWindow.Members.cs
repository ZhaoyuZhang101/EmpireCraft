using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 族人名录：页首搜名字/官职/所在城，图标签按在世/已故/居官/全部筛、按声望/辈分/年龄排；三列八行人物格，点人换成他
public partial class SpecificClanWindow
{
    private enum MemberFilter { Living, Dead, Office, All }
    private enum MemberSort { Renown, Generation, Age }

    private const int MemberColumns = 3, MemberRows = 8;
    private MemberFilter _memberFilter = MemberFilter.Living;
    private MemberSort _memberSort = MemberSort.Renown;
    private string _memberSearch = "";
    private int _memberPage;

    private void DrawMembers(Pane page)
    {
        List<PersonalClanIdentity> list = SortedMembers(FilteredMembers()).ToList();
        const int perPage = MemberColumns * MemberRows;
        int pages = Mathf.Max(1, Mathf.CeilToInt(list.Count / (float)perPage));
        _memberPage = Mathf.Clamp(_memberPage, 0, pages - 1);

        RealmShell.Head(page, new (string, bool, UnityAction)[0]);
        page.Search(0f, 0f, 170f, _memberSearch, LM.Get("input_name_for_unit"), text =>
        {
            _memberSearch = text;
            _memberPage = 0;
            this.Later(Refresh);
        });
        float at = 178f;
        void Filter(string icon, MemberFilter filter, string key) =>
            at += page.IconChip(icon, at, 0f, _memberFilter == filter, () => SetMemberFilter(filter), LM.Get(key)) + 5f;
        Filter("people", MemberFilter.Living, "clan_members_living");
        Filter("hu", MemberFilter.Office, "clan_members_office");
        Filter("tablet", MemberFilter.Dead, "clan_members_dead");
        Filter("list", MemberFilter.All, "clan_members_all");
        at += 12f;
        void Sort(string icon, MemberSort sort, string key) => at += page.IconChip(icon, at, 0f, _memberSort == sort, () => SetMemberSort(sort),
            LM.Get("clan_members_sort") + " · " + LM.Get(key)) + 5f;
        Sort("temple", MemberSort.Renown, "clan_members_sort_renown");
        Sort("bamboo", MemberSort.Generation, "clan_members_sort_generation");
        Sort("calendar", MemberSort.Age, "clan_members_sort_age");
        float pager = page.Pager(page.W, 0f, _memberPage, pages, target =>
        {
            _memberPage = target;
            Refresh();
        });
        string count = string.Format(LM.Get("clan_kpi_people"), list.Count);
        float right = page.W - pager - (pager > 0f ? 12f : 0f);
        page.Text(count, right - 180f, 0f, 180f, 30f, ShellColors.Gold, 15f, TextAnchor.MiddleRight);
        page.Hit(right - Pane.TextWidth(count, 15f), 0f, Pane.TextWidth(count, 15f), 30f, null, count, PopulationHint() ??
            string.Format(LM.Get("clan_members_chip"), UIHelper.ShortCount(_living.Count), UIHelper.ShortCount(_people.Count)));

        if (list.Count == 0)
        {
            page.Card(0f, Top, page.W, BodyH).Empty("people", LM.Get("clan_members_none"));
            return;
        }
        float width = (page.W - Gap * (MemberColumns - 1)) / MemberColumns, height = (BodyH - Gap * (MemberRows - 1)) / MemberRows;
        int index = 0;
        foreach (PersonalClanIdentity person in list.Skip(_memberPage * perPage).Take(perPage))
        {
            MemberCell(page, index % MemberColumns * (width + Gap), Top + index / MemberColumns * (height + Gap), width, height, person);
            index++;
        }
    }

    private void MemberCell(Pane page, float x, float y, float width, float height, PersonalClanIdentity person)
    {
        GeneralSystems.PersonView view = GeneralSystems.PersonView.Of(person);
        string generation = string.Format(LM.Get("clan_generation"), GenerationOf(person)), post = Post(person), city = CityName(person);
        Pane cell = page.Cell(x, y, width, height, person == _identity);
        float size = height - 18f, left = size + 18f, wide = width - left - 8f;
        cell.Avatar(view, 8f, 9f, size, ShellPeople.Faction(view, Realm));
        cell.Text(person.name, left, 8f, wide - 60f, 22f, person.is_alive ? ShellColors.Text : ShellColors.Muted, 17f);
        cell.Text(generation, left + wide - 60f, 8f, 60f, 22f, ShellColors.Cyan, 14f, TextAnchor.MiddleRight);
        cell.Text(post, left, 31f, wide, 20f, OnOffice(person) ? ShellColors.Gold : ShellColors.Muted, 14f);
        cell.Text(Life(person), left, 52f, wide - 70f, 18f, ShellColors.Muted, 13f);
        cell.Text(city, left + wide - 70f, 52f, 70f, 18f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
        cell.Hit(0f, 0f, width, height, () => Focus(person, person.is_alive ? Page.Profile : Page.Biography), person.name,
            string.Join("\n", new[] { generation, post, Life(person), city }.Where(part => !string.IsNullOrWhiteSpace(part))));
    }

    private IEnumerable<PersonalClanIdentity> FilteredMembers()
    {
        IEnumerable<PersonalClanIdentity> list = _memberFilter switch
        {
            MemberFilter.Living => _people.Where(person => person.is_alive),
            MemberFilter.Dead => _people.Where(person => !person.is_alive),
            MemberFilter.Office => _people.Where(OnOffice),
            _ => _people
        };
        if (_memberSearch.Length == 0) return list;
        return list.Where(person => Matches(person, _memberSearch));
    }

    private static bool Matches(PersonalClanIdentity person, string text) =>
        new[] { person.name, person.officeName, person.fullOfficeName, person.posthumous_name, person.prince_title, CityName(person) }
            .Any(value => !string.IsNullOrEmpty(value) && value.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);

    private IEnumerable<PersonalClanIdentity> SortedMembers(IEnumerable<PersonalClanIdentity> list) => _memberSort switch
    {
        MemberSort.Generation => list.OrderBy(person => person.generation).ThenByDescending(person => person.age),
        MemberSort.Age => list.OrderByDescending(person => person.is_alive).ThenByDescending(person => person.age),
        _ => list.OrderByDescending(person => person.is_alive).ThenByDescending(OnOffice).ThenByDescending(Renown)
            .ThenBy(person => person.generation)
    };

    private void SetMemberFilter(MemberFilter filter)
    {
        _memberFilter = filter;
        _memberPage = 0;
        Refresh();
    }

    private void SetMemberSort(MemberSort sort)
    {
        _memberSort = sort;
        _memberPage = 0;
        Refresh();
    }
}
