using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 招揽派系成员：本帝国有官身、不在本派的人。纯净地图下官员多半没有实体，候选另加官职表上没有实体、有官身的任上者，一律按人物视图列
public class AddFactionMemberWindow : ShellWindow<AddFactionMemberWindow>, IShellRealm
{
    private const int PerPage = 8;
    private const string All = "all", Free = "free", Other = "other";

    private FixedFaction _faction;
    private List<PersonView> _people = new();
    private string _filter = All, _search = "";
    private int _turn, _order;
    private long _picked = -1L;

    private Empire Realm => _faction?.Empire;
    public Kingdom ShellRealm => Realm?.CoreKingdom;

    // 候选：按绩效从高到低
    internal static List<PersonView> Candidates(FixedFaction faction)
    {
        Empire empire = faction?.Empire;
        if (empire == null || empire.isRekt()) return new List<PersonView>();
        List<PersonView> people = empire.getUnits().ToList().FindAll(actor => actor.HasOfficeIdentity()).Select(PersonView.Of).Where(person => person.Exists).ToList();
        people.AddRange(FactionPeople.VirtualHolders(empire).Where(person => person.GetIdentity() != null));
        return people.Where(person => (person.Body == null || !person.Body.isRekt()) && !faction.IsMember(person.Id)).OrderByDescending(FactionPeople.Performance).ToList();
    }

    protected override void OnOpen()
    {
        _faction = ConfigData.CURRENT_SELECTED_FACTION;
        _people = Candidates(_faction);
        _filter = All;
        _search = "";
        _turn = _order = 0;
        _picked = -1L;
    }

    private bool Match(PersonView person, string filter)
    {
        if (filter == All) return true;
        return FactionPeople.FactionOf(person, Realm) == null == (filter == Free);
    }

    protected override void DrawRail()
    {
        RailNavItem Nav(string id, string key, string icon) => new()
        {
            Id = id, Label = LM.Get(key), Icon = ShellArt.Icon(icon), Count = _people.Count(person => Match(person, id)).ToString(), Open = () =>
            {
                _filter = id;
                _turn = 0;
                Refresh();
            }
        };
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = _faction == null ? ShellArt.Icon("party_affairs") : ShellArt.Emblem(_faction, ShellRealm), Nation = ShellArt.Nation(ShellRealm),
            Name = _faction?.Name ?? LM.Get("label_none"), Line = _faction == null ? "" : string.Format(LM.Get("faction_members_count"), _faction.Count)
        }, _filter, new[] { Nav(All, "faction_filter_all", "people"), Nav(Free, "faction_filter_free", "hu"), Nav(Other, "faction_filter_other", "party_affairs") });
    }

    protected override void DrawPage(Pane page)
    {
        double Order(PersonView person) => _order switch { 1 => person.Renown, 2 => person.Age, _ => FactionPeople.Performance(person) };
        List<PersonView> rows = _people.Where(person => person.Alive && _faction?.IsMember(person.Id) != true && Match(person, _filter) &&
            (string.IsNullOrWhiteSpace(_search) || person.Name.IndexOf(_search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)).OrderByDescending(Order).ToList();
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(), ("people", rows.Count.ToString(), ShellColors.Text, LM.Get("faction_recruit")));
        page.Search(0f, 0f, 200f, _search, LM.Get("faction_search_person"), value =>
        {
            _search = value ?? "";
            _turn = 0;
            Refresh();
        });
        int pages = Mathf.Max(1, (rows.Count + PerPage - 1) / PerPage);
        _turn = Mathf.Clamp(_turn, 0, pages - 1);
        Pane card = page.Card(0f, top, 650f, page.H - top, LM.Get("faction_recruit"), "people");
        card.Pager(card.W, -36f, _turn, pages, turn =>
        {
            _turn = turn;
            Refresh();
        });
        card.Choice(pages > 1 ? card.W - 110f : card.W, -40f, new[] { "faction_order_perf", "faction_order_renown", "faction_order_age" }.Select((key, index) =>
            (LM.Get(key), index == _order, (UnityAction)(() =>
            {
                _order = index;
                Refresh();
            }))).ToArray());
        Pane side = page.Card(658f, top, page.W - 658f, page.H - top, LM.Get("faction_recruit_pick"), "minister", null, true);
        if (rows.Count == 0)
        {
            card.Empty("people", LM.Get("label_none"));
            side.Empty("minister", LM.Get("label_none"));
            return;
        }
        PersonView picked = rows.FirstOrDefault(person => person.Id == _picked);
        if (!picked.Exists) picked = rows[_turn * PerPage];
        float tall = (card.H - 6f * (PerPage - 1)) / PerPage, most = Mathf.Max(1f, (float)rows.Max(Order));
        for (int i = 0; i < PerPage && _turn * PerPage + i < rows.Count; i++)
        {
            PersonView person = rows[_turn * PerPage + i];
            FixedFaction faction = FactionPeople.FactionOf(person, Realm);
            Pane row = card.Person(0f, i * (tall + 6f), card.W, tall, person, person.Name, faction?.Name ?? LM.Get("faction_filter_free"), null, person.Id == picked.Id, faction, ShellRealm, () =>
            {
                _picked = person.Id;
                Refresh();
            }, textWidth: 110f);
            row.Text(person.GetOffice()?.GetOfficeName() ?? LM.Get("faction_commoner"), 190f, tall / 2f - 21f, 200f, 21f, ShellColors.Gold, 15f);
            row.Text(ShellPeople.Rank(person), 190f, tall / 2f, 200f, 19f, ShellColors.Muted, 13f);
            row.Bar(402f, (tall - 10f) / 2f, card.W - 402f - 62f, 10f, ((float)Order(person) / most, ShellColors.RingOn));
            row.Text($"{Order(person):0}", card.W - 58f, 0f, 50f, tall, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        }

        side.Avatar(picked, (side.W - 128f) / 2f, 4f, 128f, FactionPeople.FactionOf(picked, Realm), () => ShellPeople.Open(picked), ShellRealm);
        side.Text(picked.Name, 0f, 140f, side.W, 28f, ShellColors.Text, 20f, TextAnchor.MiddleCenter);
        side.Text(picked.GetOffice()?.GetOfficeName() ?? LM.Get("faction_commoner"), 0f, 168f, side.W, 22f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
        side.Text(ShellPeople.Peerage(picked), 0f, 190f, side.W, 22f, ShellColors.Purple, 15f, TextAnchor.MiddleCenter);
        side.Text(ShellPeople.Rank(picked), 0f, 212f, side.W, 20f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        (string stat, string icon)[] stats = { ("stewardship", "cash_coins"), ("intelligence", "open_book"), ("diplomacy", "envoy"), ("warfare", "swords") };
        for (int i = 0; i < stats.Length; i++)
        {
            int value = picked.Stat(stats[i].stat);
            side.Meter(0f, 246f + i * 34f, side.W, stats[i].icon, LM.Get(stats[i].stat), value / 30f, ShellColors.RingOn, value.ToString());
        }
        side.Line(0f, 388f, side.W, "shield", LM.Get("faction_order_renown"), picked.Renown.ToString());
        side.Line(0f, 420f, side.W, "hu", LM.Get("faction_order_perf"), $"{FactionPeople.Performance(picked):0}");
        side.Line(0f, 452f, side.W, "calendar", LM.Get("faction_order_age"), picked.Age.ToString());
        side.Button(LM.Get("court_page_view"), 0f, side.H - 78f, side.W, 34f, () => ShellPeople.Open(picked), true);
        side.Button(LM.Get("faction_recruit_join"), 0f, side.H - 38f, side.W, 38f, () =>
        {
            // 走 Join：先出旧派(不留影子)、记一笔入派生平
            FactionPeople.Join(picked, _faction);
            _picked = -1L;
            Refresh();
        }, false, _faction != null);
    }
}
