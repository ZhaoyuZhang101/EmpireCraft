using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 名臣名将(参考稿 c07，名册见 FamousTalentSystem)：左栏在世 / 名臣 / 名将 / 青史 / 全部；页首排序、青史的陨落方式、按势力筛；
// 左边一人一条(头像、官职、旗、称号、功业条)，点了右边出这人的详情：大头像、品爵、功业年龄、特质与加成，看人、谋划。
// 默认页是「凌烟阁」场景(见 .Scene)，这里的名册是第二种看法
public partial class FamousTalentWindow : ShellWindow<FamousTalentWindow>
{
    private enum View { Alive, Fallen, All }
    private enum Sort { Realm, Fame, Age }

    private const int RealmChips = 6;
    private const float Top = 38f, ListW = 646f;

    private View _view = View.Alive;
    private Sort _sort = Sort.Realm;
    // -1 = 全部类别、全部陨落方式；空 = 全部势力
    private int _kind = -1, _fall = -1;
    private string _realm = "";
    private TalentRecord _picked;

    private List<TalentRecord> _alive = new(), _fallen = new();

    protected override void OnOpen()
    {
        _realm = "";
        _kind = _fall = -1;
        _picked = null;
        Pane.ForgetScroll("talent_list");
    }

    private void Set(Action change)
    {
        change();
        Pane.ForgetScroll("talent_list");
        Refresh();
    }

    private static string RealmName(TalentRecord record) =>
        string.IsNullOrEmpty(record.realm_name) ? LM.Get("talent_no_realm") : record.realm_name;

    private static string RealmKey(TalentRecord record) =>
        record.empire_id >= 0 ? "e" + record.empire_id : "k" + record.kingdom_id;

    protected override void DrawRail()
    {
        _alive = FamousTalentSystem.Alive().ToList();
        _fallen = FamousTalentSystem.Fallen().ToList();
        RailNavItem Nav(string icon, string key, View view, int kind, int count) => new()
        {
            Id = view + "_" + kind, Icon = ShellArt.Icon(icon), Label = LM.Get(key), Count = count.ToString(), Open = () => Set(() =>
            {
                (_view, _kind, _fall, _realm) = (view, kind, -1, "");
                _picked = null;
            })
        };
        int pillars = _alive.Count(record => record.rank == TalentRank.Pillar);
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Icon = ShellArt.Icon("flag"), Nation = ShellArt.DefaultNation, Name = LM.Get("talent_window"),
            Line = string.Format(LM.Get("talent_rail_summary"), _alive.Count, _fallen.Count), Title = LM.Get("talent_window"),
            Facts = $"{LM.Get("talent_kpi_pillar")} {pillars}\n{LM.Get("talent_empty_hint")}"
        }, _view + "_" + _kind, new List<RailNavItem>
        {
            Nav("people", "talent_view_alive", View.Alive, -1, _alive.Count),
            Nav("hu", "talent_kind_minister", View.Alive, (int)TalentKind.Minister, _alive.Count(record => record.kind == TalentKind.Minister)),
            Nav("swords", "talent_kind_general", View.Alive, (int)TalentKind.General, _alive.Count(record => record.kind == TalentKind.General)),
            Nav("tablet", "talent_view_fallen", View.Fallen, -1, _fallen.Count),
            Nav("list", "talent_view_all", View.All, -1, _alive.Count + _fallen.Count)
        });
    }

    protected override void DrawPage(Pane page)
    {
        List<TalentRecord> scope = (_view == View.Alive ? _alive : _view == View.Fallen ? _fallen : _alive.Concat(_fallen))
            .Where(record => _kind < 0 || (int)record.kind == _kind).ToList();
        List<IGrouping<string, TalentRecord>> realms = scope.GroupBy(RealmKey).OrderByDescending(group => group.Count())
            .ThenBy(group => RealmName(group.First())).ToList();
        if (_realm.Length > 0 && realms.All(group => group.Key != _realm)) _realm = "";
        List<TalentRecord> shown = Order(scope.Where(record => (_realm.Length == 0 || RealmKey(record) == _realm) &&
            (_view != View.Fallen || _fall < 0 || (int)record.fall == _fall))).ToList();
        if (!_listed)
        {
            DrawGallery(page, realms, shown);
            return;
        }
        DrawHead(page, realms, shown.Count);

        Pane card = page.Card(0f, Top, ListW, page.H - Top);
        if (shown.Count == 0)
        {
            bool fallen = _view == View.Fallen;
            card.Empty(fallen ? "tablet" : "flag", LM.Get(fallen ? "talent_empty_fallen" : "talent_empty"));
            page.Card(ListW + 8f, Top, page.W - ListW - 8f, page.H - Top).Empty("book", LM.Get("talent_empty_hint"));
            return;
        }
        if (_picked == null || !shown.Contains(_picked)) _picked = shown[0];
        const float step = 88f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, shown.Count * step, "talent_list");
        float most = Mathf.Max(1f, shown.Max(record => record.fame));
        for (int i = 0; i < shown.Count; i++) DrawRow(list, i * step, step - 6f, shown[i], most);
        DrawPicked(page.Card(ListW + 8f, Top, page.W - ListW - 8f, page.H - Top, null, (Sprite)null, null, true), _picked);
    }

    // 在世的在前；青史按卒年从近到远
    private IEnumerable<TalentRecord> Order(IEnumerable<TalentRecord> records)
    {
        List<TalentRecord> list = records.ToList();
        Dictionary<string, int> size = list.GroupBy(RealmKey).ToDictionary(group => group.Key, group => group.Count());
        IOrderedEnumerable<TalentRecord> ordered = list.OrderByDescending(record => record.alive);
        ordered = _view == View.Fallen && _sort == Sort.Realm ? ordered.ThenByDescending(record => record.died_at) : _sort switch
        {
            Sort.Fame => ordered.ThenByDescending(record => record.fame),
            Sort.Age => ordered.ThenByDescending(Age),
            _ => ordered.ThenByDescending(record => size[RealmKey(record)]).ThenBy(RealmName).ThenByDescending(record => record.rank)
        };
        return ordered.ThenByDescending(record => record.fame);
    }

    private void DrawHead(Pane page, List<IGrouping<string, TalentRecord>> realms, int count)
    {
        RealmShell.Head(page, new (string, bool, UnityAction)[0], ("people", count.ToString(), ShellColors.Gold, string.Format(LM.Get("talent_chip_count"), count)));
        float at = Views(page);
        void SortChip(string icon, Sort sort, string key) => at += page.IconChip(icon, at, 0f, _sort == sort, () => Set(() => _sort = sort),
            LM.Get("talent_sort") + " · " + LM.Get(key)) + 5f;
        SortChip(_view == View.Fallen ? "tablet" : "banners", Sort.Realm, _view == View.Fallen ? "talent_view_fallen" : "talent_sort_realm");
        SortChip("seal", Sort.Fame, "talent_sort_fame");
        SortChip("calendar", Sort.Age, "talent_sort_age");
        if (_view == View.Fallen)
        {
            at += 10f;
            foreach ((TalentFall fall, string icon) in new[]
                     {
                         (TalentFall.Battle, "swords"), (TalentFall.Age, "staff"), (TalentFall.Illness, "ding"), (TalentFall.Executed, "axe"), (TalentFall.Other, "tablet")
                     })
            {
                int fell = _fallen.Count(record => record.fall == fall);
                if (fell == 0 && _fall != (int)fall) continue;
                at += page.IconChip(icon, at, 0f, _fall == (int)fall, () => Set(() => _fall = _fall == (int)fall ? -1 : (int)fall),
                    FamousTalentSystem.FallName(fall) + " · " + fell) + 5f;
            }
        }
        if (realms.Count >= 2) RealmChipsAt(page, realms, at + 10f);
    }

    private void RealmChipsAt(Pane page, List<IGrouping<string, TalentRecord>> realms, float at)
    {
        foreach (IGrouping<string, TalentRecord> group in realms.Take(RealmChips))
        {
            TalentRecord first = group.First();
            Kingdom kingdom = KingdomOf(first);
            Sprite flag = kingdom == null ? null : KingdomFlagSystem.FlagPicture(kingdom);
            at += page.SpriteChip(flag != null ? flag : ShellArt.Icon("banners"), at, 0f, _realm == group.Key, () => Set(() => _realm = _realm == group.Key ? "" : group.Key),
                string.Format(LM.Get("talent_section_realm"), RealmName(first), group.Count())) + 5f;
        }
    }

    // 名册上记的国；亡了为空
    private static Kingdom KingdomOf(TalentRecord record)
    {
        Empire empire = record.empire_id >= 0 ? ModClass.EMPIRE_MANAGER?.get(record.empire_id) : null;
        Kingdom kingdom = empire?.data != null && !empire.isRekt() ? empire.CoreKingdom : World.world?.kingdoms?.get(record.kingdom_id);
        return kingdom?.data == null || kingdom.isRekt() ? null : kingdom;
    }

    private static string KindIcon(TalentRecord record) => record.kind == TalentKind.General ? "swords" : "hu";

    private static string LastLine(TalentRecord record) => record.alive ? FamousTalentSystem.PostText(record)
        : $"{HistoryDateFormatter.GetYear(record.died_at)} · {FamousTalentSystem.FallName(record.fall)}";

    private void DrawRow(Pane list, float y, float height, TalentRecord record, float most)
    {
        Color32 tone = PeopleKit.Tone(FamousTalentSystem.RankHex(record.rank));
        Kingdom kingdom = KingdomOf(record);
        Pane row = list.Cell(0f, y, list.W, height, record == _picked);
        void Pick()
        {
            _picked = record;
            Refresh();
        }
        row.Hit(0f, 0f, list.W, height, Pick, record.name, FamousTalentSystem.TitleText(record) + "\n" + LastLine(record));
        row.Avatar(FamousTalentSystem.ViewOf(record), 8f, (height - 58f) / 2f, 58f, action: Pick);
        row.Text(record.name, 78f, 12f, 150f, 24f, record.alive ? ShellColors.Text : ShellColors.Muted, 18f);
        row.Text(LastLine(record), 78f, 40f, 160f, 22f, record.alive ? ShellColors.Gold : ShellColors.Muted, 14f);
        if (kingdom != null) row.Flag(kingdom, 244f, (height - 32f) / 2f, 44f, () => KingdomOverviewWindow.Open(kingdom));
        else row.Text(RealmName(record), 238f, 0f, 60f, height, ShellColors.Muted, 13f, TextAnchor.MiddleCenter);
        row.Icon(KindIcon(record), 302f, (height - 32f) / 2f, 32f, !record.alive);
        row.Text(FamousTalentSystem.TitleText(record), 344f, 12f, list.W - 352f, 24f, PeopleKit.Tone(FamousTalentSystem.KindHex(record.kind)), 16f);
        row.Bar(344f, 46f, list.W - 410f, 10f, (Mathf.Clamp01(record.fame / most), tone));
        row.Text(Mathf.RoundToInt(record.fame).ToString(), list.W - 60f, 38f, 52f, 26f, tone, 16f, TextAnchor.MiddleRight);
    }

    private void DrawPicked(Pane card, TalentRecord record)
    {
        PersonView view = FamousTalentSystem.ViewOf(record);
        Color32 tone = PeopleKit.Tone(FamousTalentSystem.RankHex(record.rank));
        card.Avatar(view, (card.W - 108f) / 2f, 4f, 108f, ShellPeople.Faction(view, view.Kingdom?.GetEmpire()));
        float at = 118f;
        void Line(string text, float size, Color32 color)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            card.Text(text, 0f, at, card.W, size + 8f, color, size, TextAnchor.MiddleCenter);
            at += size + 8f;
        }
        Line(record.name, 20f, record.alive ? ShellColors.Text : ShellColors.Muted);
        Line(FamousTalentSystem.TitleText(record), 17f, PeopleKit.Tone(FamousTalentSystem.KindHex(record.kind)));
        Line(view.Alive ? ShellPeople.Rank(view) : null, 14f, ShellColors.Text);
        Line(view.Alive ? ShellPeople.Peerage(view) : null, 14f, ShellColors.Purple);
        at += 6f;

        const float tall = 50f, gap = 6f;
        float half = (card.W - gap) / 2f;
        int cell = 0;
        void Stat(string icon, string key, string value, Color32 color, UnityAction action = null)
        {
            card.Stat(cell % 2 * (half + gap), at + cell / 2 * (tall + gap), half, tall, icon, LM.Get(key), value, color, action: action);
            cell++;
        }
        Stat(KindIcon(record), record.kind == TalentKind.General ? "talent_kind_general" : "talent_kind_minister", FamousTalentSystem.RankName(record.rank), tone);
        Stat("seal", "talent_metric_fame", Mathf.RoundToInt(record.fame).ToString(), ShellColors.Gold);
        Stat("calendar", "talent_metric_age", Age(record).ToString(), ShellColors.Text);
        Stat("flag", "talent_metric_years", $"{Mathf.Max(0, Date.getYearsSince(record.founded_at))}{LM.Get("Year")}", ShellColors.Cyan);
        at += 2f * (tall + gap) + 4f;
        Kingdom kingdom = KingdomOf(record);
        card.Line(0f, at, card.W, kingdom == null ? ShellArt.Icon("banners") : KingdomFlagSystem.FlagPicture(kingdom) ?? ShellArt.Icon("banners"), RealmName(record),
            null, ShellColors.Text, null, kingdom == null ? null : () => KingdomOverviewWindow.Open(kingdom));
        at += 32f;
        card.Line(0f, at, card.W, record.alive ? "hu" : "tablet", LastLine(record), null, ShellColors.Text);
        at += 38f;
        card.Fill(0f, at, card.W, 2f, ShellColors.Rule);
        at += 10f;
        card.Trait(TraitOf(record), 0f, at, 48f);
        card.Text(FamousTalentSystem.EffectLine(record), 58f, at, card.W - 58f, 48f, ShellColors.Green, 14f, TextAnchor.MiddleLeft, true);

        PersonalClanIdentity identity = view.Identity;
        // 没有实体的去宗族窗口的档案页，有实体没有族谱的开原版人物窗口
        UnityAction open = identity?._specificClan != null ? () => SpecificClanWindow.ShowFor(identity, SpecificClanWindow.Page.Profile)
            : view.Body != null ? () => UIHelper.actorClick(view.Body) : null;
        card.Button(LM.Get("court_page_view"), 0f, card.H - 74f, card.W, 34f, open, enabled: open != null);
        card.Button(LM.Get("scheme_page"), 0f, card.H - 34f, card.W, 34f, () => PeopleKit.Scheme(view), quiet: true, enabled: PeopleKit.CanScheme(view));
    }

    // 档位对应的名将名臣特质(没定档的按第一档)
    private static string TraitOf(TalentRecord record) =>
        FamousTalentSystem.TraitOf(record.kind, record.rank == TalentRank.None ? TalentRank.Fine : record.rank);

    private static int Age(TalentRecord record)
    {
        PersonView view = record.alive ? FamousTalentSystem.ViewOf(record) : default;
        return view.Alive ? Mathf.Max(0, view.Age) : record.died_age;
    }
}
