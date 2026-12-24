using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Succession;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.UI.Windows;

// 世家世系表(统一外壳)：一家历代宗子，见 GentrySystem.House。每格上行是所持世爵(没有的写第几代宗子)，副题是官职，
// 下行是对上一代宗子的亲属关系；近支入继、过继、远支入承、立功受封的标红。建树、布局、画图在基类 LineageChartWindow。
// 从宗族窗口概览的「宗子」一行、帝国窗口世家页的世爵卡打开
public class GentryLineageWindow : LineageChartWindow<GentryLineageWindow>
{
    private static SpecificClan _pendingClan;
    private SpecificClan _clan;

    public static void Open(SpecificClan clan)
    {
        if (GentrySystem.HeadOf(clan) == null) return;
        _pendingClan = clan;
        ScrollWindow.showWindow(nameof(GentryLineageWindow));
    }

    protected override void OnOpen() => _clan = _pendingClan ?? _clan;

    protected override void DrawRail()
    {
        if (_clan == null) return;
        HouseHead head = GentrySystem.HeadOf(_clan);
        PersonalClanIdentity lord = head == null ? null : SpecificClanManager.getPerson(head.identity);
        (string text, string hex) = SpecificClanWindow.Standing(_clan, SpecificClanWindow.RulingEmpire(_clan));
        SpecificClan clan = _clan;
        RailNavItem Nav(string icon, string key, SpecificClanWindow.Page page) => new()
        {
            Id = page.ToString(), Icon = ShellArt.Icon(icon), Label = LM.Get(key), Leaves = true, Open = () => SpecificClanWindow.ShowClan(clan, page)
        };
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("gentry"), Nation = PeopleKit.Tone(SpecificClanWindow.ClanHex(clan)),
            Name = GentrySystem.JunWang(clan), Line = text, Title = clan.GetDisplayName(), Open = () => SpecificClanWindow.ShowClan(clan),
            Foot = lord == null ? null : new()
            {
                (ShellArt.Icon("minister"), lord.name, () => SpecificClanWindow.ShowFor(lord, SpecificClanWindow.Page.Profile), LM.Get("clan_pedigree_head"))
            }
        }, "lineage", new List<RailNavItem>
        {
            new() { Id = "lineage", Icon = ShellArt.Icon("tablet"), Label = LM.Get("clan_page_lineage"), Open = Refresh, Count = clan.house?.heads.Count.ToString() },
            Nav("gentry", "clanw_nav_overview", SpecificClanWindow.Page.Overview),
            Nav("phoenix", "clan_page_tree", SpecificClanWindow.Page.Tree),
            Nav("houses", "clanw_nav_branches", SpecificClanWindow.Page.Branches)
        });
    }

    protected override string ChartTitle => _clan == null ? "" : GentrySystem.JunWang(_clan);

    protected override List<Entry> Entries()
    {
        var entries = new List<Entry>();
        foreach (HouseHead head in _clan?.house?.heads ?? new List<HouseHead>())
        {
            PersonalClanIdentity person = SpecificClanManager.getPerson(head.identity);
            entries.Add(new Entry
            {
                person = person, name = head.name,
                title = head == GentrySystem.HeadOf(_clan) && GentrySystem.HoldsPeerage(_clan) ? GentrySystem.StandingPeerage(_clan)
                    : head.peerage.Length > 0 ? head.peerage : string.Format(LM.Get("lineage_reign_n"), entries.Count + 1),
                subtitle = person?.officeName, relation = Relation(entries.LastOrDefault()?.person, person, head.way),
                flagged = head.way is not (HeirWay.Founder or HeirWay.Direct)
            });
        }
        return entries;
    }

    private static string Relation(PersonalClanIdentity previous, PersonalClanIdentity person, HeirWay way)
    {
        if (way == HeirWay.Founder) return LM.Get("lineage_way_founder");
        string kin = LineageTree.KinTerm(previous, person);
        if (way == HeirWay.Direct) return kin;
        string mark = LM.Get("lineage_way_" + way.ToString().ToLowerInvariant());
        return kin.Length == 0 ? mark : kin + "·" + mark;
    }
}
