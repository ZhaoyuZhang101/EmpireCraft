using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using EmpireCraft.Scripts.UI.Shell.Pages;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 外交界面(用户 2026-10-28 "国与国之间的外交关系界面，能够详细地查看和操作他们之间的外交关系"；方案 Docs/plan-diplomacy-window.md)。
// 数据都从 DiplomacyLedger 读，简图的上色在 DiplomacyWindow.Map.cs：
//   · 左栏：焦点国 → 五页；底下是国情、换对方为焦点；
//   · 总览：左上态度图(态度 / 关系 / 势力三种上色)、左下列国，页首筛选与搜索同图联动；右边是选中的对方：态度、条约、国力对比、常用操作；
//   · 双边：两国位置、双向的态度构成、力量对比(本国 / 连同附属)、条约(生效、到期)与往来大事；
//   · 操作：每项一格，做不了的压灰写原因，有顾虑的橙字照常能点(用户 2026-11-09"给予玩家充分的打仗裁定权"，见 DiplomacyActions)；宣战先挑目标；
//   · 市场：焦点国所在的共同市场——各物资的产量需求价格缺口进出口、通商政策、成员、关税同盟的签与退、各大市场；
//   · 体系图：焦点国所在的宗主一系、世界格局(阵营、冷战、万国公会、航天、关税战)、所在天下的各家占比；
//   · 焦点是近代国家时另有邦交、危机、公会、谍报(见 DiplomacyWindow.Modern.cs)。
// 入口：帝国页的「外交」权能(先点发起国、再点对象国直接进两国的双边页，同一国点两下进总览，见 DiplomacyPower)；国情窗口左栏的「外交」
public partial class DiplomacyWindow : ShellWindow<DiplomacyWindow>, IShellRealm
{
    private enum Page { Overview, Bilateral, Actions, Market, System, Alliance, Envoys, Crises, League, Intel, Revolution }
    private enum Filter { All, Neighbours, Tianxia, Empire, Market, War }
    private enum Trade { Members, Union, Markets }

    private const int ListPageSize = 5;
    private const float Left = 586f, Gap = 8f;

    private static long _pendingFocus = -1L, _pendingOther = -1L;
    private static bool _pendingMarket;

    private Page _page = Page.Overview;
    private Filter _filter = Filter.All;
    private Trade _trade = Trade.Members;
    private string _search = "";
    private int _listPage;
    private bool _bloc, _chronicle;
    private WarGoal _goal = WarGoal.夺城;
    private long _focusId = -1L, _otherId = -1L;

    private Kingdom _focus, _other;
    private List<Kingdom> _rows = new();

    public Kingdom ShellRealm => _focus;

    public static void Open(Kingdom focus, Kingdom other = null)
    {
        if (!Alive(focus)) return;
        _pendingFocus = focus.id;
        _pendingOther = Alive(other) && other != focus ? other.id : -1L;
        ScrollWindow.showWindow(nameof(DiplomacyWindow));
    }

    // 市场图层点地块：以这国为焦点直接打开市场页(见 MarketMap)
    public static void OpenMarket(Kingdom focus)
    {
        if (!Alive(focus)) return;
        _pendingMarket = true;
        Open(focus);
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    protected override void OnOpen()
    {
        if (_pendingFocus >= 0)
        {
            _focusId = _pendingFocus;
            _otherId = _pendingOther;
            _page = _pendingAlliance ? Page.Alliance : _pendingMarket ? Page.Market : _otherId >= 0 ? Page.Bilateral : Page.Overview;
        }
        _pendingFocus = _pendingOther = -1L;
        _pendingMarket = _pendingAlliance = false;
        // 两家都是近代国家：直接进谈判厅
        bool pair = _page == Page.Bilateral && Sovereign(World.world?.kingdoms?.get(_focusId)) != null && Sovereign(World.world?.kingdoms?.get(_otherId)) != null;
        if (pair) _page = Page.Envoys;
        _embassy.Reset(pair);
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
        _filter = Filter.All;
        _search = "";
        _listPage = 0;
        _chronicle = false;
    }

    // ───────── 数据 ─────────
    private void Prepare()
    {
        _focus = World.world?.kingdoms?.get(_focusId);
        if (!Alive(_focus)) _focus = SelectedMetas.selected_kingdom;
        if (!Alive(_focus)) _focus = DiplomacyLedger.Realms().OrderByDescending(kingdom => kingdom.cities.Count).FirstOrDefault();
        _focusId = _focus?.id ?? -1L;
        _rows = Alive(_focus) ? Rows() : new List<Kingdom>();
        _listPage = Mathf.Clamp(_listPage, 0, Mathf.Max(0, (_rows.Count - 1) / ListPageSize));
        _other = World.world?.kingdoms?.get(_otherId);
        // 没选过对方：名单上头一个(关系最密的)
        if (!Alive(_other) || _other == _focus) _other = _rows.FirstOrDefault() ?? (Alive(_focus) ? DiplomacyLedger.Realms().FirstOrDefault(kingdom => kingdom != _focus) : null);
        SettlePage();
    }

    private List<Kingdom> Rows()
    {
        IEnumerable<Kingdom> rows = DiplomacyLedger.Realms().Where(kingdom => kingdom != _focus);
        HashSet<Kingdom> near = _filter == Filter.Neighbours ? DiplomacyLedger.NeighboursOf(_focus) : null;
        rows = _filter switch
        {
            Filter.Neighbours => rows.Where(near.Contains),
            Filter.Tianxia => rows.Where(kingdom => DiplomacyLedger.SameTianxia(_focus, kingdom)),
            Filter.Empire => rows.Where(kingdom => DiplomacyLedger.SameBloc(_focus, kingdom)),
            Filter.Market => rows.Where(kingdom => DiplomacyLedger.SameMarket(_focus, kingdom)),
            Filter.War => rows.Where(kingdom => _focus.isEnemy(kingdom)),
            _ => rows
        };
        if (_search.Length > 0) rows = rows.Where(kingdom => kingdom.GetKingdomFullName().NameHas(_search));
        // 有关系的在前，再按态度
        return rows.OrderByDescending(kingdom => DiplomacyLedger.Ties(_focus, kingdom).Count > 0)
            .ThenByDescending(kingdom => DiplomacyLedger.Opinion(_focus, kingdom)).ToList();
    }

    private void Go(Page page)
    {
        _page = page;
        Refresh();
    }

    // 选一国当对方：已经是对方的再点一下，进两国的双边页
    private void Choose(Kingdom kingdom)
    {
        if (!Alive(kingdom) || kingdom == _focus) return;
        if (kingdom == _other && _page < Page.Envoys)
        {
            bool pair = Modern && Sovereign(kingdom) != null;
            _page = pair ? Page.Envoys : Page.Bilateral;
            if (pair) _embassy.Reset(true);
        }
        _otherId = kingdom.id;
        Refresh();
    }

    private void Focus(Kingdom kingdom)
    {
        if (!Alive(kingdom)) return;
        Kingdom previous = _focus;
        if (previous != null && previous != kingdom) _otherId = previous.id;
        _focusId = kingdom.id;
        _listPage = 0;
        Refresh();
    }

    private IEnumerator RefreshNextFrame()
    {
        yield return null;
        Refresh();
    }

    private static string PageKey(Page page) => "diplomacy_page_" + page.ToString().ToLowerInvariant();
    private static string TextOf(string key, params object[] parts) => string.Format(LM.Get(key), parts);
    private static string Signed(int value) => value > 0 ? "+" + value : value.ToString();
    private static Color32 Tint(int opinion) => opinion >= 50 ? ShellColors.Green : opinion >= 0 ? ShellColors.Text : opinion > -50 ? ShellColors.Orange : ShellColors.Red;
    private static Color32 HexOf(string hex) => ColorUtility.TryParseHtmlString(hex, out Color color) ? (Color32)color : ShellColors.Text;
    private static string Mood(int opinion) => LM.Get(opinion >= 25 ? "diplomacy_map_friendly" : opinion > -25 ? "diplomacy_map_cool" : "diplomacy_map_hostile");

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Prepare();
        if (!Alive(_focus))
        {
            Shell.DrawRail(new RealmShell.RailHead
            {
                Centered = true, Icon = ShellArt.Icon("banners"), Nation = ShellArt.DefaultNation, Name = LM.Get("diplomacy_window"), Line = LM.Get("diplomacy_pick_hint")
            }, "", new List<RailNavItem>());
            return;
        }
        var foot = new List<(Sprite, string, UnityAction, string)>
        {
            (KingdomFlagSystem.FlagPicture(_focus), LM.Get("dip_nation"), () => KingdomOverviewWindow.Open(_focus), _focus.GetKingdomFullName())
        };
        if (_other != null) foot.Add((KingdomFlagSystem.FlagPicture(_other), LM.Get("dip_swap"), () => Focus(_other), LM.Get("diplomacy_swap") + " " + _other.GetKingdomFullName()));
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Flag = KingdomFlagSystem.FlagPicture(_focus), Nation = ShellArt.Nation(_focus), Name = _focus.GetKingdomName(),
            Line = DiplomacyLedger.Standing(_focus), Title = _focus.GetKingdomFullName(), Open = () => KingdomOverviewWindow.Open(_focus), Foot = foot
        }, RailPage.ToString(), (Modern
            ? new[]
            {
                (Page.Overview, "compass"), (Page.Envoys, "embassy"), (Page.Crises, "fire"), (Page.League, "globe"), (Page.Intel, "eye"), (Page.Revolution, "heat_flag"),
                (Page.Market, "market"), (Page.System, "chain"), (Page.Alliance, "shield")
            }
            : new[] { (Page.Overview, "compass"), (Page.Bilateral, "banners"), (Page.Actions, "envoy"), (Page.Market, "market"), (Page.System, "chain"), (Page.Alliance, "shield") }
        ).Select(entry => new RailNavItem
        {
            Id = entry.Item1.ToString(), Label = LM.Get(PageKey(entry.Item1)), Icon = ShellArt.Icon(entry.Item2), Alarm = entry.Item1 == Page.Crises,
            // 没有同盟的国家不列「同盟」页；不输出革命、也不挨着输出国的不列「革命」页
            Visible = entry.Item1 == Page.Alliance ? _focus.hasAlliance() : entry.Item1 != Page.Revolution || EmbassyPage.RevolutionRelevant(Sovereign(_focus)),
            Count = entry.Item1 == Page.Overview ? _rows.Count.ToString() : entry.Item1 == Page.Crises && CrisisSystem.Active.Count() is > 0 and var crises ? crises.ToString() : null,
            Open = () => Go(entry.Item1)
        }));
    }

    // ───────── 右边 ─────────
    protected override void DrawPage(Pane page)
    {
        if (!Alive(_focus))
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get("diplomacy_window"), "banners").Empty("banners", LM.Get("diplomacy_empty"));
            return;
        }
        if (_other == null && _page is (Page.Bilateral or Page.Actions))
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get(PageKey(_page)), "banners").Empty("banners", LM.Get("diplomacy_pick_other"));
            return;
        }
        switch (_page)
        {
            case Page.Bilateral: DrawBilateral(page); break;
            case Page.Actions: DrawActions(page); break;
            case Page.Market: DrawMarket(page); break;
            case Page.System: DrawSystem(page); break;
            case Page.Alliance: DrawAlliance(page); break;
            case >= Page.Envoys: DrawEmbassy(page); break;
            default: DrawOverview(page); break;
        }
    }

    // ───────── 总览 ─────────
    private void DrawOverview(Pane page)
    {
        List<Kingdom> all = DiplomacyLedger.Realms().Where(kingdom => kingdom != _focus).ToList();
        int allies = all.Count(kingdom => DiplomacyLedger.Allied(_focus, kingdom)), wars = all.Count(kingdom => _focus.isEnemy(kingdom));
        (string, bool, UnityAction)[] filters = new[] { Filter.All, Filter.Neighbours, Filter.Tianxia, Filter.Empire, Filter.Market, Filter.War }
            .Select(filter => (LM.Get("diplomacy_filter_" + filter.ToString().ToLowerInvariant()), _filter == filter, (UnityAction)(() =>
            {
                _filter = filter;
                _listPage = 0;
                Refresh();
            }))).ToArray();
        float top = RealmShell.Head(page, filters,
            ("banners", allies.ToString(), ShellColors.Green, LM.Get("diplomacy_kpi_allies")),
            ("swords", wars.ToString(), wars > 0 ? ShellColors.Red : ShellColors.Muted, LM.Get("diplomacy_kpi_wars")),
            ("crown", DiplomacyLedger.Dependents(_focus).Count.ToString(), ShellColors.Cyan, LM.Get("diplomacy_kpi_dependents")));
        // 输入框提交里直接重画会毁掉它自己，隔一帧再画
        page.Search(Left + Gap, 0f, 200f, _search, LM.Get("diplomacy_search"), text =>
        {
            _search = text;
            _listPage = 0;
            if (gameObject.activeInHierarchy) StartCoroutine(RefreshNextFrame());
        });

        const float tall = 388f;
        DrawOverviewMap(page.Card(0f, top, Left, tall, LM.Get("diplomacy_map_title"), "compass"));
        page.Choice(Left - 9f, top + 5f, new[] { "diplomacy_map_mode_opinion", "diplomacy_map_mode_ties", "diplomacy_map_mode_bloc" }
            .Select((key, mode) => (LM.Get(key), _mapMode == mode, (UnityAction)(() =>
            {
                _mapMode = mode;
                Refresh();
            }))).ToArray());

        float y = top + tall + Gap;
        Pane card = page.Card(0f, y, Left, page.H - y, LM.Get("diplomacy_relations_title"), "flag");
        int pages = (_rows.Count + ListPageSize - 1) / ListPageSize;
        page.Pager(Left - 11f, y + 7f, _listPage, pages, target =>
        {
            _listPage = target;
            Refresh();
        });
        if (_rows.Count == 0) card.Empty("flag", LM.Get("diplomacy_empty_rows"));
        float step = card.H / ListPageSize;
        for (int i = 0; i < ListPageSize && _listPage * ListPageSize + i < _rows.Count; i++) DrawRealm(card, i * step, step - 4f, _rows[_listPage * ListPageSize + i]);

        if (_other != null) DrawPair(page, Left + Gap, top, page.W - Left - Gap, page.H - top, false, Tail.Actions);
        else page.Card(Left + Gap, top, page.W - Left - Gap, page.H - top).Empty("banners", LM.Get("diplomacy_empty_rows"));
    }

    private void DrawRealm(Pane card, float y, float height, Kingdom kingdom)
    {
        int opinion = DiplomacyLedger.Opinion(_focus, kingdom);
        List<DiplomacyLedger.Tie> ties = DiplomacyLedger.Ties(_focus, kingdom);
        Pane row = card.Cell(0f, y, card.W, height, kingdom == _other);
        row.Flag(kingdom, 6f, (height - 30f) / 2f, 42f);
        row.Text(kingdom.GetKingdomName(), 58f, 0f, 150f, height);
        if (ties.Count > 0) row.Text(ties[0].text, 214f, 0f, 120f, height, HexOf(ties[0].hex), 14f);
        row.Balance(344f, height / 2f - 5f, card.W - 344f - 62f, 10f, opinion / 100f, ShellColors.For, ShellColors.Against);
        row.Text(Signed(opinion), card.W - 56f, 0f, 48f, height, Tint(opinion), 16f, TextAnchor.MiddleRight);
        row.Hit(0f, 0f, card.W, height, () => Choose(kingdom), kingdom.GetKingdomFullName(), ties.Count == 0 ? LM.Get("diplomacy_no_ties")
            : string.Join("\n", ties.Select(tie => tie.text.ColorString(tie.hex))));
    }

    // ───────── 两国 ─────────
    // 那张描金卡的下半截摆什么：常用操作、条约
    private enum Tail { Actions, Ties }

    private void DrawPair(Pane page, float x, float y, float width, float height, bool full, Tail tail)
    {
        bool war = _focus.isEnemy(_other);
        int opinion = DiplomacyLedger.Opinion(_focus, _other);
        List<DiplomacyLedger.Tie> ties = DiplomacyLedger.Ties(_focus, _other);
        Pane card = page.Card(x, y, width, height, _other.GetKingdomFullName(), war ? "swords" : "banners", full ? null : LM.Get(war ? "diplomacy_chip_war" : "diplomacy_chip_peace"), true);
        if (full)
            page.Choice(x + width - 9f, y + 5f, (LM.Get("diplomacy_power_own"), !_bloc, () => SetBloc(false)), (LM.Get("diplomacy_power_bloc"), _bloc, () => SetBloc(true)));
        const float flag = 96f, side = 110f;
        float right = card.W - flag, middle = card.W - 2f * side;
        card.Flag(_focus, 0f, 0f, flag, () => KingdomOverviewWindow.Open(_focus));
        card.Flag(_other, right, 0f, flag, () => KingdomOverviewWindow.Open(_other));
        card.Text(Signed(opinion), side, 2f, middle, 40f, Tint(opinion), 32f, TextAnchor.MiddleCenter);
        card.Text(Mood(opinion), side, 44f, middle, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
        card.Hit(side, 0f, middle, 66f, null, TextOf("diplomacy_opinion_title", _focus.GetKingdomName()), OpinionTip());
        card.Text(_focus.GetKingdomName(), 0f, 70f, flag + 12f, 20f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
        card.Text(_other.GetKingdomName(), right - 12f, 70f, flag + 12f, 20f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
        PersonView ours = MilitaryRegency.LeaderOf(_focus), theirs = MilitaryRegency.LeaderOf(_other);
        card.Avatar(ours, 21f, 92f, 54f, null, ours.Exists ? () => ShellPeople.Open(ours) : null, _focus);
        card.Avatar(theirs, card.W - 75f, 92f, 54f, null, theirs.Exists ? () => ShellPeople.Open(theirs) : null, _other);
        for (int i = 0; i < Mathf.Min(3, ties.Count); i++)
            card.Text(ties[i].text, side, 72f + i * 24f, middle, 24f, HexOf(ties[i].hex), 15f, TextAnchor.MiddleCenter);
        if (ties.Count == 0) card.Text(LM.Get("diplomacy_map_none"), side, 92f, middle, 24f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        else card.Hit(side, 70f, middle, 76f, null, LM.Get("diplomacy_ties_title"), string.Join("\n", ties.Select(tie => tie.text.ColorString(tie.hex) + "  " + DiplomacyLedger.TermText(tie))));

        float at = 156f;
        DiplomacyLedger.Strength a = DiplomacyLedger.StrengthOf(_focus, full && _bloc), b = DiplomacyLedger.StrengthOf(_other, full && _bloc);
        foreach ((string icon, string key, float left, float other, bool always) in new[]
                 {
                     ("crown", "national_power", a.power, b.power, true), ("helmet", "diplomacy_power_army", a.army, b.army, true),
                     ("anchor", "diplomacy_power_navy", a.navy, b.navy, false), ("city", "diplomacy_power_cities", a.cities, b.cities, true),
                     ("people", "i_population", a.population, b.population, false), ("cash_coins", "diplomacy_power_money", a.money, b.money, true)
                 })
        {
            if (!always && !full) continue;
            (float one, float two) = WarMap.Shares(left, other);
            WarMap.Versus(card, 0f, at, card.W, icon, UIHelper.ShortCount((long)left), one, UIHelper.ShortCount((long)other), two, ShellColors.Against, ShellColors.For, LM.Get(key));
            at += 30f;
        }
        at += 6f;
        if (tail == Tail.Actions) DrawQuick(card, at);
        else DrawTies(card, at, ties);
    }

    private void SetBloc(bool bloc)
    {
        _bloc = bloc;
        Refresh();
    }

    private string OpinionTip() => string.Join("\n", DiplomacyLedger.OpinionParts(_focus, _other).Select(part => part.label + "  " + Colored(Signed(part.value), Tint(part.value * 4))));

    private static void DrawTies(Pane card, float y, List<DiplomacyLedger.Tie> ties)
    {
        if (card.H - y < 30f) return;
        Pane list = card.Scroll(0f, y, card.W + 6f, card.H - y, Mathf.Max(1, ties.Count) * 32f, "diplomacy_ties");
        if (ties.Count == 0) list.Text(LM.Get("diplomacy_no_ties"), 0f, 0f, list.W, 30f, ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        for (int i = 0; i < ties.Count; i++)
        {
            string term = DiplomacyLedger.TermText(ties[i]);
            float wide = Pane.TextWidth(term, 14f) + 4f;
            list.Icon("seal", 0f, i * 32f);
            list.Text(ties[i].text, 34f, i * 32f, list.W - 40f - wide, 28f, HexOf(ties[i].hex), 15f);
            list.Text(term, list.W - wide, i * 32f, wide, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
        }
    }

    private void DrawBilateral(Pane page)
    {
        bool war = _focus.isEnemy(_other), near = DiplomacyLedger.NeighboursOf(_focus).Contains(_other);
        // 两国自己的城挨着的有几座(隔着无人区、经成员国接壤的数不出来，只写接壤)
        int touching = _focus.cities?.Count(city => city?.neighbours_cities != null && city.neighbours_cities.Any(next => next != null && next.kingdom == _other)) ?? 0;
        string border = touching > 0 ? TextOf("diplomacy_map_adjacent", touching) : LM.Get(near ? "diplomacy_map_adjacent_plain" : "diplomacy_map_apart");
        (string, bool, UnityAction)[] tabs = PairChips();
        float top = RealmShell.Head(page, tabs,
            (war ? "swords" : "bamboo", LM.Get(war ? "diplomacy_chip_war" : "diplomacy_chip_peace"), war ? ShellColors.Red : ShellColors.Green, null),
            ("title", border, ShellColors.Text, LM.Get("diplomacy_map_pair_title")));
        if (tabs.Length == 0) page.Text(_focus.GetKingdomFullName() + " — " + _other.GetKingdomFullName(), 2f, 0f, 520f, 30f, ShellColors.Gold, 18f);

        const float map = 336f, pair = 400f;
        DrawPairMap(page.Card(0f, top, Left, map, LM.Get("diplomacy_map_pair_title"), "title"));
        float y = top + map + Gap, half = (Left - Gap) / 2f;
        DrawOpinion(page, 0f, y, half, page.H - y, _focus, _other);
        DrawOpinion(page, half + Gap, y, half, page.H - y, _other, _focus);

        float x = Left + Gap, width = page.W - x;
        DrawPair(page, x, top, width, pair, true, Tail.Ties);
        y = top + pair + Gap;
        List<(double at, string text)> history = DiplomacyLedger.History(_focus, _other);
        List<DiplomacyLedger.Tie> ties = DiplomacyLedger.Ties(_focus, _other);
        Pane card = page.Card(x, y, width, page.H - y, LM.Get(_chronicle ? "diplomacy_history_title" : "diplomacy_ties_title"), _chronicle ? "book" : "seal");
        page.Choice(x + width - 9f, y + 5f, (LM.Get("dip_tab_ties") + " " + ties.Count, !_chronicle, () => SetChronicle(false)),
            (LM.Get("dip_tab_history") + " " + history.Count, _chronicle, () => SetChronicle(true)));
        if (!_chronicle)
        {
            DrawTies(card, 0f, ties);
            return;
        }
        if (history.Count == 0)
        {
            card.Empty("book", LM.Get("diplomacy_no_history"));
            return;
        }
        List<(double at, string text)> shown = history.Take(150).ToList();
        float room = card.W - 64f;
        List<float> heights = shown.Select(entry => Mathf.Max(28f, PixelLabel.HeightOf(entry.text, 14f, room) + 8f)).ToList();
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, heights.Sum(), "diplomacy_history");
        float line = 0f;
        for (int i = 0; i < shown.Count; i++)
        {
            list.Text(HistoryDateFormatter.GetYear(shown[i].at), 0f, line, 56f, 28f, ShellColors.Gold, 14f);
            list.Text(shown[i].text, 60f, line, room, heights[i], ShellColors.Text, 14f, wrap: true);
            line += heights[i];
        }
    }

    private void SetChronicle(bool chronicle)
    {
        _chronicle = chronicle;
        Refresh();
    }

    private static void DrawOpinion(Pane page, float x, float y, float width, float height, Kingdom from, Kingdom to)
    {
        int total = DiplomacyLedger.Opinion(from, to);
        List<(string label, int value)> parts = DiplomacyLedger.OpinionParts(from, to);
        Pane card = page.Card(x, y, width, height, TextOf("diplomacy_opinion_title", from.GetKingdomName()), KingdomFlagSystem.BadgePicture(from), Colored(Signed(total), Tint(total)));
        if (parts.Count == 0)
        {
            card.Empty("calligraphy", LM.Get("diplomacy_no_opinion_parts"));
            return;
        }
        float most = Mathf.Max(20f, parts.Max(part => Mathf.Abs(part.value)));
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, parts.Count * 30f, "diplomacy_opinion_" + from.id);
        float at = 0f;
        foreach ((string label, int value) in parts.OrderByDescending(part => Mathf.Abs(part.value)))
        {
            list.Text(label, 0f, at, list.W - 130f, 28f, ShellColors.Text, 14f);
            list.Balance(list.W - 124f, at + 9f, 76f, 10f, value / most, ShellColors.For, ShellColors.Against);
            list.Text(Signed(value), list.W - 44f, at, 42f, 28f, Tint(value * 4), 15f, TextAnchor.MiddleRight);
            list.Hit(0f, at, list.W, 28f, null, label, Signed(value));
            at += 30f;
        }
    }

    // ───────── 操作 ─────────
    private static string ActionIcon(string key) => key switch
    {
        "diplomacy_act_declare" => "swords",
        "diplomacy_act_peace" => "whiteflag",
        "diplomacy_act_truce" => "lock",
        "diplomacy_act_ally" => "banners",
        "diplomacy_act_leave_alliance" => "broken_chain",
        "diplomacy_act_marry" => "phoenix",
        "diplomacy_act_pact" => "envoy",
        "diplomacy_act_protect" => "shield",
        "diplomacy_act_access_short" or "diplomacy_act_access_long" => "road_connect",
        "diplomacy_act_access_end" => "wall",
        "diplomacy_act_tribute" => "ding",
        "diplomacy_act_end_tribute" => "broken_chain",
        "diplomacy_act_vassalize" => "chain",
        "diplomacy_act_release_vassal" => "broken_chain",
        "diplomacy_act_colonize" => "sailboat",
        "diplomacy_act_charter" => "compass",
        "diplomacy_act_free_colony" => "broken_chain",
        "diplomacy_act_rotate_governor" => "token",
        "diplomacy_act_nationalize" => "factory",
        "diplomacy_act_union_in" => "market",
        "diplomacy_act_union_out" => "lock",
        "diplomacy_act_trade_war" => "cash_coins",
        "diplomacy_act_trade_peace" => "money_bag",
        "diplomacy_act_opinion_up" => "wine",
        "diplomacy_act_opinion_down" => "axe",
        "diplomacy_act_opinion_reset" => "temple",
        _ => "seal"
    };

    private void DrawAction(Pane pane, float x, float y, float width, float height, DiplomacyActions.Action action, string reason, bool quick)
    {
        bool can = reason == null;
        // 能做、但有顾虑的(停战年限未满、够不着、与对方有约)：橙字写明，照常能点
        string warning = can ? DiplomacyActions.Warn(action, _focus, _other) : null;
        string line = !can ? LM.Get(reason) : warning != null ? LM.Get(warning) : null;
        string body = LM.Get(action.key + "_desc") + (line == null ? "" : "\n" + Colored(line, can ? ShellColors.Orange : ShellColors.Red));
        pane.Tile(x, y, width, height, ActionIcon(action.key), LM.Get(action.key), line, can ? ShellColors.Orange : ShellColors.Locked, false, can, () =>
        {
            // 总览上的宣战先去操作页挑目标
            if (quick && action.key == "diplomacy_act_declare") Go(Page.Actions);
            else Act(action);
        }, body, height >= 100f ? 44f : 0f);
    }

    // 总览卡上的九格：眼下办得了的在前，最后一格去操作页
    private void DrawQuick(Pane card, float y)
    {
        const int columns = 3;
        const float gap = 6f;
        float width = (card.W - gap * 2f) / columns, height = (card.H - y - gap * 2f) / 3f;
        List<(DiplomacyActions.Action action, string reason)> list = DiplomacyActions.Groups.SelectMany(group => group.actions)
            .Select(action => (action, reason: DiplomacyActions.Check(action, _focus, _other))).OrderBy(entry => entry.reason != null).Take(8).ToList();
        for (int i = 0; i < list.Count; i++)
            DrawAction(card, i % columns * (width + gap), y + i / columns * (height + gap), width, height, list[i].action, list[i].reason, true);
        card.Tile(2f * (width + gap), y + 2f * (height + gap), width, height, "list", LM.Get("dip_more"), action: () => Go(Page.Actions), iconSize: height >= 100f ? 44f : 0f);
    }

    private void DrawActions(Pane page)
    {
        const int columns = 5;
        const float gap = 6f, step = 98f;
        float x = Left + Gap;
        if (PairChips() is { Length: > 0 } tabs)
        {
            float head = RealmShell.Head(page, tabs);
            page = page.Sub(0f, head, page.W, page.H - head, "Actions");
        }
        Pane card = page.Card(0f, 0f, Left, page.H, _focus.GetKingdomName() + " → " + _other.GetKingdomName(), "envoy");
        int goalRows = Mathf.CeilToInt(DiplomacyActions.Goals.Length / (float)columns);
        float content = DiplomacyActions.Groups.Sum(group => 30f + Mathf.Ceil(group.actions.Count / (float)columns) * step + (group.withGoals ? goalRows * 34f + 4f : 0f) + 4f);
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, content, "diplomacy_actions");
        float width = (list.W - gap * (columns - 1)) / columns, at = 0f;
        foreach (DiplomacyActions.Group group in DiplomacyActions.Groups)
        {
            list.Text(LM.Get(group.titleKey), 0f, at, list.W, 28f, ShellColors.Gold);
            at += 30f;
            if (group.withGoals)
            {
                // 宣战先挑目标
                for (int i = 0; i < DiplomacyActions.Goals.Length; i++)
                {
                    WarGoal goal = DiplomacyActions.Goals[i];
                    Pane chip = list.Sub(i % columns * (width + gap), at + i / columns * 34f, width, 30f, "Goal").Style(_goal == goal ? ShellStyle.ChipOn : ShellStyle.Chip);
                    chip.Text(DiplomacyActions.GoalName(goal), 4f, 0f, width - 8f, 30f, _goal == goal ? ShellColors.TabOn : ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
                    chip.Hit(0f, 0f, width, 30f, () =>
                    {
                        _goal = goal;
                        Refresh();
                    }, DiplomacyActions.GoalName(goal));
                }
                at += goalRows * 34f + 4f;
            }
            for (int i = 0; i < group.actions.Count; i++)
                DrawAction(list, i % columns * (width + gap), at + i / columns * step, width, step - gap, group.actions[i], DiplomacyActions.Check(group.actions[i], _focus, _other), false);
            at += Mathf.Ceil(group.actions.Count / (float)columns) * step + 4f;
        }
        DrawPair(page, x, 0f, page.W - x, page.H, true, Tail.Ties);
    }

    private void Act(DiplomacyActions.Action action)
    {
        string failure = DiplomacyActions.Do(action, _focus, _other, _goal);
        Say(failure == null ? TextOf("diplomacy_done", LM.Get(action.key)) : TextOf("diplomacy_failed", LM.Get(action.key), LM.Get(failure)));
        RealmMiniMap.Invalidate();
        Refresh();
    }

    private static void Say(string text) => WorldTip.showNow(text, false, "top", 3f);

    // ───────── 市场 ─────────
    private void DrawMarket(Pane page)
    {
        CommodityMarketSystem.Market market = CommodityMarketSystem.MarketOf(_focus);
        if (market == null)
        {
            Pane empty = page.Card(0f, 0f, page.W, page.H, LM.Get(PageKey(Page.Market)), "market");
            empty.Empty("market", LM.Get("diplomacy_market_pending"));
            empty.Hit(0f, 0f, empty.W, empty.H, null, LM.Get("diplomacy_market_pending"), LM.Get("diplomacy_market_pending_hint"));
            return;
        }
        Kingdom country = _focus;
        const float head = 54f;
        float quarter = (page.W - 3f * Gap) / 4f;
        page.Stat(0f, 0f, quarter, head, "crown", LM.Get("diplomacy_market_leader"), market.leader?.GetKingdomName() ?? "—", ShellColors.Gold,
            LM.Get(market.great ? "diplomacy_market_great" : "diplomacy_market_minor"), () => MarketWindow.Open(country));
        page.Stat(quarter + Gap, 0f, quarter, head, "flag", LM.Get("diplomacy_market_members"), market.members.Count.ToString());
        page.Stat(2f * (quarter + Gap), 0f, quarter, head, "sailboat", LM.Get("diplomacy_market_trade"), UIHelper.ShortCount((long)market.trade_value), ShellColors.Green);
        page.Stat(3f * (quarter + Gap), 0f, quarter, head, "wine", LM.Get("diplomacy_market_luxury"),
            Mathf.RoundToInt(CommodityMarketSystem.LuxurySatisfaction(_focus) * 100f) + "%");
        float y = head + Gap;
        DrawGoods(page.Card(0f, y, Left, page.H - y, LM.Get("diplomacy_goods_title"), "cocoons", LM.Get("diplomacy_goods_hint")), country, market);

        float x = Left + Gap, width = page.W - x;
        const float policy = 190f;
        DrawPolicy(page.Card(x, y, width, policy, LM.Get("market_policy_title"), "edict"), market, country);
        y += policy + Gap;
        Pane card = page.Card(x, y, width, page.H - y, LM.Get(_trade == Trade.Members ? "diplomacy_market_members_title" : _trade == Trade.Union ? "diplomacy_union_title" : "diplomacy_markets_title"), "market");
        (string, bool, UnityAction) Chip(Trade trade, string key) => (LM.Get(key), _trade == trade, () =>
        {
            _trade = trade;
            Refresh();
        });
        page.Choice(x + width - 9f, y + 5f, Chip(Trade.Members, "diplomacy_market_members"), Chip(Trade.Union, "dip_tab_union"), Chip(Trade.Markets, "dip_tab_markets"));
        switch (_trade)
        {
            case Trade.Union: DrawUnion(card, market); break;
            case Trade.Markets:
                DrawRealms(card, "diplomacy_markets", CommodityMarketSystem.AllMarkets.Where(other => Alive(other.leader)).OrderByDescending(other => other.power).Take(30)
                    .Select(other => (other.leader, TextOf("dip_members_count", other.members.Count), UIHelper.ShortCount((long)other.trade_value), other == market, (UnityAction)(() => MarketWindow.Open(other.leader, false)),
                        TextOf("diplomacy_markets_line", other.members.Count, UIHelper.ShortCount((long)other.trade_value), LM.Get(other.great ? "diplomacy_market_great" : "diplomacy_market_minor")))).ToList());
                break;
            default:
                DrawRealms(card, "diplomacy_members", market.members.Where(Alive).OrderByDescending(member => member == market.leader)
                    .Select(member => (member, "", DiplomacyLedger.MarketRole(member, market.leader), member == _focus, (UnityAction)(() => Choose(member)), (string)null)).ToList());
                break;
        }
    }

    private static void DrawRealms(Pane card, string keep, List<(Kingdom kingdom, string note, string value, bool on, UnityAction open, string tip)> rows)
    {
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, rows.Count * 42f, keep);
        for (int i = 0; i < rows.Count; i++)
        {
            (Kingdom kingdom, string note, string value, bool on, UnityAction open, string tip) = rows[i];
            float wide = Pane.TextWidth(value, 14f) + 4f, aside = Pane.TextWidth(note, 14f) + 4f;
            Pane row = list.Cell(0f, i * 42f, list.W, 38f, on);
            row.Flag(kingdom, 6f, 5f, 40f);
            row.Text(kingdom.GetKingdomName(), 56f, 0f, list.W - 70f - wide - aside, 38f, on ? ShellColors.Cream : ShellColors.Text);
            row.Text(note, list.W - 14f - wide - aside, 0f, aside, 38f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Text(value, list.W - 8f - wide, 0f, wide, 38f, ShellColors.Gold, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, list.W, 38f, open, kingdom.GetKingdomFullName(), tip);
        }
    }

    private void DrawUnion(Pane card, CommodityMarketSystem.Market market)
    {
        Kingdom leader = CommodityMarketSystem.UnionOf(_focus);
        if (leader != null)
        {
            card.Flag(leader, card.W / 2f - 48f, 12f, 96f);
            card.Text(TextOf("diplomacy_union_in", leader.GetKingdomName()), 0f, 92f, card.W, 28f, ShellColors.Text, 16f, TextAnchor.MiddleCenter);
            card.Button(LM.Get("diplomacy_union_leave"), 40f, card.H - 40f, card.W - 80f, 34f, () => UnionAct(CommodityMarketSystem.LeaveUnion(_focus)));
            return;
        }
        // 只列够得着的(同宣战，见 DiplomacyActions.OutOfReach)
        List<CommodityMarketSystem.Market> open = CommodityMarketSystem.AllMarkets.Where(other => other != market && other.great && Alive(other.leader))
            .OrderByDescending(other => other.power).Where(other => DiplomacyActions.CanReachUnion(_focus, other.leader)).Take(8).ToList();
        if (open.Count == 0)
        {
            card.Empty("market", LM.Get("dip_union_none"));
            return;
        }
        DrawRealms(card, "diplomacy_union", open.Select(other => (other.leader, TextOf("dip_members_count", other.members.Count), LM.Get("dip_union_join"), false,
            (UnityAction)(() => UnionAct(CommodityMarketSystem.JoinUnion(_focus, other.leader))), TextOf("diplomacy_union_join", other.leader.GetKingdomName()))).ToList());
    }

    private void UnionAct(string failure)
    {
        Say(LM.Get(failure ?? "diplomacy_union_done"));
        Refresh();
    }

    // 通商政策：四选一，领衔国定(条约、律令定死的写在下面)
    private void DrawPolicy(Pane card, CommodityMarketSystem.Market market, Kingdom country)
    {
        Kingdom leader = market.leader;
        if (Alive(leader))
        {
            TradePolicy current = CommodityMarketSystem.PolicyOf(leader);
            (TradePolicy policy, string icon)[] choices =
            {
                (TradePolicy.Mercantile, "ingots"), (TradePolicy.Free, "sailboat"), (TradePolicy.Protective, "shield"), (TradePolicy.Closed, "lock")
            };
            float width = (card.W - 18f) / 4f;
            for (int i = 0; i < choices.Length; i++)
            {
                TradePolicy policy = choices[i].policy;
                string tariff = Mathf.RoundToInt(CommodityMarketSystem.PolicyTariff(policy) * 100f) + "%";
                card.Tile(i * (width + 6f), 0f, width, 82f, choices[i].icon, CommodityMarketSystem.PolicyName(policy), tariff, ShellColors.Orange, policy == current, true, () =>
                {
                    string failure = CommodityMarketSystem.SetPolicy(leader, policy);
                    if (failure != null) Say(LM.Get(failure));
                    Refresh();
                }, TextOf("market_policy_hint_" + policy.ToString().ToLowerInvariant(), tariff));
            }
            Kingdom treaty = TradeRouteSystem.TreatyPartner(leader);
            string bound = treaty != null ? TextOf("dip_policy_treaty", treaty.GetKingdomName()) : TradeRouteSystem.ClosedByLaw(leader) ? LM.Get("market_policy_law") : null;
            if (bound != null)
            {
                card.Text(bound, 0f, 83f, card.W, 20f, ShellColors.Orange, 13f, TextAnchor.MiddleCenter);
                if (treaty != null)
                    card.Hit(0f, 83f, card.W, 20f, null, LM.Get("market_policy_title"),
                        TextOf("market_policy_treaty", treaty.GetKingdomName(), Mathf.RoundToInt(CommodityMarketSystem.PolicyTariff(TradePolicy.Free) * 100f) + "%"));
            }
        }
        card.Button(LM.Get("dip_open_market"), 0f, card.H - 30f, card.W, 30f, () => MarketWindow.Open(country), quiet: true, size: 15f);
    }

    private static string Amount(float value) =>
        value >= 10f ? Mathf.RoundToInt(value).ToString() : value >= 0.05f ? value.ToString("0.0") : value > 0f ? "<0.1" : "0";

    // 各物资一行：名字、产量、需求、价格、缺口条、进口、出口；点一行看这样物资
    private static void DrawGoods(Pane card, Kingdom country, CommodityMarketSystem.Market market)
    {
        float[] at = { 0f, 112f, 184f, 256f, 320f, 440f, 504f };
        string[] keys = { "name", "made", "wanted", "price", "short", "import", "export" };
        for (int i = 0; i < keys.Length; i++)
            card.Text(LM.Get("diplomacy_goods_" + keys[i]), at[i], 0f, (i + 1 < at.Length ? at[i + 1] : card.W) - at[i] - 6f, 26f, ShellColors.Muted, 14f);
        List<CommodityConfig> goods = CommodityMarketSystem.AllGoods.Where(good => Of(market.supply, good) > 0f || Of(market.demand, good) > 0f)
            .OrderByDescending(good => Of(market.shortage, good)).ToList();
        Pane list = card.Scroll(0f, 28f, card.W + 6f, card.H - 28f, goods.Count * 32f, "diplomacy_goods");
        for (int i = 0; i < goods.Count; i++)
        {
            CommodityConfig good = goods[i];
            float y = i * 32f, price = Of(market.price, good), shortage = Of(market.shortage, good), imported = Of(market.imports, good), exported = Of(market.exports, good);
            Color32 tint = shortage >= 0.5f ? ShellColors.Red : shortage > 0.05f ? ShellColors.Orange : ShellColors.Green;
            list.Text(DiplomacyLedger.GoodName(good), at[0], y, 108f, 30f, ShellColors.Text, 15f);
            list.Text(Amount(Of(market.supply, good)), at[1], y, 66f, 30f, ShellColors.Text, 15f);
            list.Text(Amount(Of(market.demand, good)), at[2], y, 66f, 30f, ShellColors.Muted, 15f);
            list.Text((price > 0f ? price : good.price).ToString("0.0"), at[3], y, 58f, 30f, ShellColors.Gold, 15f);
            list.Bar(at[4], y + 10f, 64f, 10f, (shortage, tint));
            list.Text(Mathf.RoundToInt(shortage * 100f) + "%", at[4] + 70f, y, 44f, 30f, tint, 14f);
            list.Text(imported > 0f ? Amount(imported) : "—", at[5], y, 58f, 30f, ShellColors.Cyan, 15f);
            list.Text(exported > 0f ? Amount(exported) : "—", at[6], y, list.W - at[6], 30f, ShellColors.Green, 15f);
            list.Fill(0f, y + 30f, list.W, 2f, ShellColors.Alpha(ShellColors.Rule, 0.5f));
            list.Hit(0f, y, list.W, 30f, () => MarketWindow.OpenGood(country, good.id), DiplomacyLedger.GoodName(good));
        }
    }

    private static float Of(Dictionary<string, float> table, CommodityConfig good) => table.TryGetValue(good.id, out float value) ? value : 0f;

    // ───────── 体系图 ─────────
    private void DrawSystem(Pane page)
    {
        Kingdom root = DiplomacyLedger.TopOf(_focus) ?? _focus;
        List<(Kingdom kingdom, int depth, string role, string key)> tree = DiplomacyLedger.Tree(root).ToList();
        const float map = 400f;
        DrawSystemMap(page.Card(0f, 0f, Left, map, LM.Get("diplomacy_map_system_title"), "chain", TextOf("diplomacy_map_system_count", BlocName(root), tree.Count)), root, tree);
        float y = map + Gap;
        Pane card = page.Card(0f, y, Left, page.H - y, LM.Get("diplomacy_tree_title"), "chain", tree.Count.ToString());
        const int columns = 2;
        const float step = 40f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, Mathf.Ceil(tree.Count / (float)columns) * step, "diplomacy_tree");
        float width = (list.W - 6f) / columns;
        for (int i = 0; i < tree.Count; i++)
        {
            (Kingdom kingdom, int depth, string role, string key) = tree[i];
            float indent = Mathf.Min(3, depth) * 10f;
            Pane row = list.Cell(i % columns * (width + 6f), i / columns * step, width, step - 4f, kingdom == _focus);
            if (depth > 0) row.Fill(4f, 4f, 3f + indent * 0.4f, step - 12f, RoleColor(key));
            row.Flag(kingdom, 12f + indent, 5f, 36f);
            float wide = Pane.TextWidth(role, 14f) + 4f;
            row.Text(kingdom.GetKingdomName(), 56f + indent, 0f, width - 66f - indent - wide, step - 4f, depth == 0 ? ShellColors.Gold : ShellColors.Text, 15f);
            row.Text(role, width - 6f - wide, 0f, wide, step - 4f, RoleColor(key), 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, width, step - 4f, () => Focus(kingdom), kingdom.GetKingdomFullName(), role);
        }

        float x = Left + Gap;
        Pane world = page.Card(x, 0f, page.W - x, page.H, LM.Get("dip_world"), "sun");
        List<(float height, Action<Pane, float> draw)> lines = WorldLines();
        if (lines.Count == 0)
        {
            world.Empty("sun", LM.Get("dip_world_none"));
            return;
        }
        Pane body = world.Scroll(0f, 0f, world.W + 6f, world.H, lines.Sum(line => line.height), "diplomacy_world");
        float at = 0f;
        foreach ((float height, Action<Pane, float> draw) in lines)
        {
            draw(body, at);
            at += height;
        }
    }

    private static Empire FindEmpire(long id)
    {
        Empire empire = ModClass.EMPIRE_MANAGER?.get(id);
        return empire?.data != null && !empire.isRekt() && !empire.IsArchived() && Alive(empire.CoreKingdom) ? empire : null;
    }

    // 天下各家、世界格局(见 WorldOrderSystem)一行行排下来：世界上还没有的不列
    private List<(float height, Action<Pane, float> draw)> WorldLines()
    {
        var lines = new List<(float, Action<Pane, float>)>();
        void Title(string icon, string text, string note, Color32 color, string tip = null) => lines.Add((36f, (pane, y) =>
        {
            float wide = string.IsNullOrEmpty(note) ? 0f : Pane.TextWidth(note, 13f) + 4f;
            pane.Icon(icon, 0f, y + 4f);
            pane.Text(text, 34f, y + 2f, pane.W - 40f - wide, 30f, color);
            if (wide > 0f) pane.Text(note, pane.W - wide, y + 2f, wide, 30f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            if (tip != null) pane.Hit(0f, y, pane.W, 34f, null, text, tip);
        }));
        void Realm(Kingdom kingdom, string name, string note, Color32 color, float share = -1f) => lines.Add((40f, (pane, y) =>
        {
            float wide = Pane.TextWidth(note, 14f) + 4f;
            Pane row = pane.Cell(0f, y, pane.W, 36f, kingdom == _focus);
            row.Flag(kingdom, 6f, 4f, 38f);
            row.Text(name, 52f, 0f, share >= 0f ? 110f : pane.W - 64f - wide, 36f, color, 15f);
            if (share >= 0f) row.Bar(166f, 13f, pane.W - 178f - wide, 10f, (share, color));
            row.Text(note, pane.W - 6f - wide, 0f, wide, 36f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, pane.W, 36f, () => Focus(kingdom), name, note);
        }));
        void Gauge(string text, float share, string note, Color32 color, string tip) => lines.Add((48f, (pane, y) =>
        {
            float wide = Pane.TextWidth(note, 14f) + 4f;
            pane.Text(text, 0f, y, pane.W - wide - 6f, 24f, ShellColors.Text, 15f);
            pane.Text(note, pane.W - wide, y, wide, 24f, color, 14f, TextAnchor.MiddleRight);
            pane.Bar(0f, y + 27f, pane.W, 10f, (share, color));
            pane.Hit(0f, y, pane.W, 42f, null, text, tip);
        }));

        // 所在天下的各家占比
        EmpireCore lead = _focus.capital == null ? null : TianxiaSystem.LeadOf(_focus.capital);
        if (lead != null)
        {
            (Dictionary<Kingdom, int> held, int total) = TianxiaSystem.Holdings(lead);
            Kingdom holder = TianxiaSystem.Holder(lead);
            Title("imperial_seal", TianxiaSystem.Name(lead), holder == null ? LM.Get("diplomacy_tianxia_vacant") : TextOf("diplomacy_tianxia_holder", holder.GetKingdomName()), ShellColors.Gold);
            foreach (KeyValuePair<Kingdom, int> pair in held.Where(pair => Alive(pair.Key)).OrderByDescending(pair => pair.Value).Take(12))
            {
                float share = total == 0 ? 0f : pair.Value / (float)total;
                Realm(pair.Key, pair.Key.GetKingdomName(), pair.Value + "/" + total + " · " + Mathf.RoundToInt(share * 100f) + "%", pair.Key == holder ? ShellColors.Gold : ShellColors.Cyan, share);
            }
        }
        // 阵营
        BlocData own = WorldOrderSystem.BlocOf(_focus);
        foreach (BlocData bloc in WorldOrderSystem.Blocs)
        {
            Empire leader = WorldOrderSystem.LeaderOf(bloc);
            Title("banners", WorldOrderSystem.BlocName(bloc), TextOf("world_bloc_card_header", bloc.members.Count, LM.Get("world_arms_level_" + Mathf.Clamp(bloc.arms_level, 0, 3))),
                bloc == own ? ShellColors.Gold : ShellColors.Cyan);
            foreach (Empire member in bloc.members.Select(FindEmpire).Where(member => member != null).OrderByDescending(member => member == leader)
                         .ThenByDescending(member => member.GetNationalPower()).Take(10))
                Realm(member.CoreKingdom, member.GetEmpireFullName(), member == leader ? LM.Get("world_bloc_leader") : PartySystem.GetIdeologyName(WarlordEraSystem.GovernmentIdeology(member)),
                    member == leader ? ShellColors.Gold : ShellColors.Text);
        }
        if (WorldOrderSystem.ColdWars.Count > 0)
        {
            Title("rifle_shells", LM.Get("world_cold_war_title"), null, ShellColors.Red);
            double now = World.world.getCurWorldTime();
            foreach (ColdWarData war in WorldOrderSystem.ColdWars)
            {
                BlocData one = WorldOrderSystem.Bloc(war.a), two = WorldOrderSystem.Bloc(war.b);
                if (one == null || two == null) continue;
                bool detente = war.detente_until >= 0d && now < war.detente_until;
                string state = LM.Get(detente ? "world_cold_war_detente" : war.tension >= WorldOrderSystem.IronCurtainAt ? "world_cold_war_curtain" : "world_cold_war_tense");
                Gauge(WorldOrderSystem.BlocName(one) + " · " + WorldOrderSystem.BlocName(two), war.tension / 100f, state, detente ? ShellColors.Cyan : ShellColors.Red,
                    TextOf("world_cold_war_row", Mathf.RoundToInt(war.tension), state, Date.getYearsSince(war.since), war.crises));
            }
        }
        // 万国公会与受制裁的国
        LeagueData league = WorldOrderSystem.League;
        if (league != null || WorldOrderSystem.Sanctions.Count > 0)
        {
            Title("governance", LM.Get("world_league_title"), league == null ? null : TextOf("world_league_card_header", league.members.Count, league.resolutions, league.failures), ShellColors.Green);
            if (league != null)
                foreach (Empire member in league.members.Select(FindEmpire).Where(member => member != null).OrderByDescending(member => member.GetNationalPower()).Take(5))
                    Realm(member.CoreKingdom, member.GetEmpireFullName(), LM.Get("world_league_council"), ShellColors.Text);
            foreach (SanctionData sanction in WorldOrderSystem.Sanctions)
                if (FindEmpire(sanction.target_id) is Empire target)
                    Realm(target.CoreKingdom, target.GetEmpireFullName(), TextOf("world_sanction_row", Mathf.Max(0, sanction.years - Date.getYearsSince(sanction.since))), ShellColors.Red);
        }
        // 航天竞赛与去殖民浪潮(见 SpaceRaceSystem、DecolonizationSystem)
        if (DecolonizationSystem.Active)
            Title("broken_chain", LM.Get("decolonization_title"), TextOf("annals_years", Date.getYearsSince(DecolonizationSystem.Since)), ShellColors.Cyan, LM.Get("decolonization_hint"));
        Empire racer = _focus.GetEmpire();
        bool racing = racer != null && SpaceRaceSystem.Level(racer) < SpaceRaceSystem.Moon && (SpaceRaceSystem.Progress(racer) > 0f || SpaceRaceSystem.Level(racer) > 0);
        if (SpaceRaceSystem.Firsts.Count > 0 || racing)
        {
            Title("sun", LM.Get("space_race_title"), null, ShellColors.Cyan);
            foreach (SpaceFirstData first in SpaceRaceSystem.Firsts)
                lines.Add((30f, (pane, y) => pane.Line(0f, y, pane.W, "flag", SpaceRaceSystem.StepName(first.kind), first.name, ShellColors.Gold, TextOf("space_first_row", first.name, Date.getYearsSince(first.at)))));
            if (racing)
            {
                string aim = TextOf("space_progress_row", SpaceRaceSystem.StepName(SpaceRaceSystem.Level(racer) + 1));
                Gauge(racer.GetEmpireFullName(), SpaceRaceSystem.Progress(racer) / 100f, aim, ShellColors.Cyan, aim);
            }
        }
        // 关税战与世界性大萧条(见 TradeWarSystem、EconomicCycleSystem)
        if (TradeWarSystem.All.Count > 0 || WorldOrderSystem.WorldDepression)
        {
            Title("cash_coins", LM.Get("trade_war_title"), WorldOrderSystem.WorldDepression ? TextOf("world_depression_header", Date.getYearsSince(WorldOrderSystem.DepressionSince)) : null,
                ShellColors.Orange, WorldOrderSystem.WorldDepression ? LM.Get("world_depression_hint") : null);
            foreach (TradeWarData war in TradeWarSystem.All)
            {
                Empire one = FindEmpire(war.a), two = FindEmpire(war.b);
                if (one == null || two == null) continue;
                bool embargo = war.level >= TradeWarSystem.Embargo;
                Realm((one.CoreKingdom == _focus ? two : one).CoreKingdom, one.GetEmpireName() + " · " + two.GetEmpireName(),
                    TextOf("trade_war_row", LM.Get(embargo ? "trade_war_level_2" : "trade_war_level_1"), Date.getYearsSince(war.since)), embargo ? ShellColors.Red : ShellColors.Text);
            }
        }
        return lines;
    }
}
