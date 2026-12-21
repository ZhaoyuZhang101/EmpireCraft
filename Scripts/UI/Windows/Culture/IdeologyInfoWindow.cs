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

// 理念窗口(参考稿 Tasks/ui-mockups/full/d13.png；理念图层点城市、各窗口的"理念"一行打开)：
//   左栏：古代或近代的各理念；
//   概况 → 信奉的城、天下理念的饼图、坐标、哪些阶层信、信众最多的国家、近亲
//   政党 → 这个理念的政党、以它为主导理念的文化
//   路线树 → 最信它的那个文化里这一支制度的横树
//   点着某座城进来的另有一签：这座城里各理念几成、城中哪些藏书在推
public class IdeologyInfoWindow : ShellWindow<IdeologyInfoWindow>
{
    private const int Overview = 0, Parties = 1, Tree = 2, Town = 3;
    private const float Gap = 8f;

    private static PartyIdeology? _pendingSelection;
    private static City _pendingCity;
    private PartyIdeology _selected = PartyIdeology.Conservatism;
    private City _focusedCity;
    private int _tab;
    private string _node = "";
    private readonly Dictionary<PartyIdeology, int> _people = new(), _dominant = new();
    private int _total;

    private static string L(string key) => LM.Get(key);
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);

    public static void Open()
    {
        City capital = SelectedMetas.selected_kingdom?.capital;
        _pendingSelection = capital == null ? null : IdeologyPopulationSystem.GetDominant(capital);
        _pendingCity = capital;
        ScrollWindow.showWindow(nameof(IdeologyInfoWindow));
    }

    public static void Open(PartyIdeology ideology)
    {
        _pendingSelection = ideology;
        _pendingCity = null;
        ScrollWindow.showWindow(nameof(IdeologyInfoWindow));
    }

    public static void Open(City city)
    {
        if (city == null || city.isRekt()) return;
        _pendingSelection = IdeologyPopulationSystem.GetDominant(city);
        _pendingCity = city;
        ScrollWindow.showWindow(nameof(IdeologyInfoWindow));
    }

    protected override void OnOpen()
    {
        if (_pendingSelection.HasValue) _selected = _pendingSelection.Value;
        _focusedCity = _pendingCity;
        _pendingSelection = null;
        _pendingCity = null;
        _tab = Overview;
        _node = "";
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    private void Select(PartyIdeology ideology)
    {
        _selected = ideology;
        _node = "";
        Refresh();
    }

    private void Turn(int tab)
    {
        _tab = tab;
        Refresh();
    }

    // 一次扫描得到全世界各理念人数和主理念城市数
    private void Survey()
    {
        _people.Clear();
        _dominant.Clear();
        _total = 0;
        foreach (City city in World.world?.cities ?? Enumerable.Empty<City>())
        {
            if (city?.data == null || city.isRekt()) continue;
            int here = 0;
            foreach (KeyValuePair<PartyIdeology, int> pair in IdeologyPopulationSystem.GetCityCounts(city))
            {
                _people[pair.Key] = People(pair.Key) + pair.Value;
                here += pair.Value;
            }
            if (here <= 0) continue;
            _total += here;
            PartyIdeology dominant = IdeologyPopulationSystem.GetDominant(city);
            _dominant[dominant] = (_dominant.TryGetValue(dominant, out int cities) ? cities : 0) + 1;
        }
    }

    private int People(PartyIdeology ideology) => _people.TryGetValue(ideology, out int count) ? count : 0;
    private static Color32 Ink(PartyIdeology ideology) => UIHelper.IdeologyColor(ideology);
    private static string Percent(int part, int total) => total <= 0 ? "0%" : $"{100f * part / total:0.#}%";

    private static List<Empire> LiveEmpires() =>
        (ModClass.EMPIRE_MANAGER ?? Enumerable.Empty<Empire>()).Where(empire => empire?.data != null && !empire.IsArchived() && !empire.isRekt()).ToList();

    // 古代或近代的各理念，按路线排
    private static List<PartyIdeology> Family(bool ancient) =>
        Enum.GetValues(typeof(PartyIdeology)).Cast<PartyIdeology>().Where(ideology => IdeologyFamilies.IsAncient(ideology) == ancient)
            .OrderBy(ideology => PartySystem.RouteOf(ideology)).ThenBy(ideology => ideology).ToList();

    private string CityCulture() => _focusedCity?.data == null || _focusedCity.isRekt() ? null : CultureService.GetMainCulture(_focusedCity);

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        Survey();
        IdeologyPoint position = PartySystem.GetPosition(_selected);
        Shell.DrawRail(new RealmShell.RailHead
            {
                Centered = true, Icon = ShellArt.Emblem(_selected), Nation = ShellArt.DefaultNation, Name = PartySystem.GetIdeologyName(_selected),
                Line = IdeologyAxes.Describe(position, IdeologyAxes.All, IdeologyFamilies.IsAncient(_selected)), Title = $"{PartySystem.GetIdeologyName(_selected)} · {PartySystem.GetRouteName(PartySystem.RouteOf(_selected))}",
                Facts = About(_selected)
            }, _selected.ToString(),
            Family(IdeologyFamilies.IsAncient(_selected)).Select(ideology => new RailNavItem
            {
                Id = ideology.ToString(), Label = PartySystem.GetIdeologyName(ideology), Icon = ShellArt.Emblem(ideology), Open = () => Select(ideology), Tip = About(ideology)
            }));
    }

    // 说明、在哪里流传、别的文化叫什么
    private static string About(PartyIdeology ideology)
    {
        string others = CultureDoctrines.OtherNames(ideology);
        return string.Join("\n", new[] { Description(ideology), AncientScope(ideology), string.IsNullOrEmpty(others) ? "" : F("ideology_window_other_cultures", others) }
            .Where(line => !string.IsNullOrEmpty(line)));
    }

    // 古代理念在哪里流传、要什么科技(见 IdeologyPopulationSystem.AddPremodern、AncientSchoolsSystem)
    private static string AncientScope(PartyIdeology ideology)
    {
        if (!IdeologyFamilies.IsAncient(ideology)) return "";
        if (ideology == PartyIdeology.Animism) return L("ideology_scope_animism");
        if (IdeologyFamilies.IsIdentityStance(ideology)) return L("ideology_scope_court");
        if (!IdeologyFamilies.IsSchool(ideology)) return L("ideology_scope_stance");
        List<string> techs = AncientSchoolsSystem.Requirements(ideology);
        return techs.Count == 0 ? L("ideology_scope_school") : F("ideology_scope_school_techs", string.Join(LM.Get("list_separator"), techs));
    }

    private static string Description(PartyIdeology ideology)
    {
        string snake = string.Concat(ideology.ToString().Select((ch, index) =>
            index > 0 && char.IsUpper(ch) ? "_" + char.ToLowerInvariant(ch) : char.ToLowerInvariant(ch).ToString()));
        string key = $"institution_ideology_{snake}_desc", text = LM.Get(key);
        return string.IsNullOrWhiteSpace(text) || text == key ? "" : text;
    }

    // ───────── 页 ─────────
    protected override void DrawPage(Pane page)
    {
        bool ancient = IdeologyFamilies.IsAncient(_selected), town = CityCulture() != null;
        if (_tab == Town && !town) _tab = Overview;
        // 换一代：先看那一代里信众最多的
        void Era(bool old)
        {
            if (old != ancient) Select(Family(old).OrderByDescending(People).First());
        }
        float at = page.Chips(0f, 0f, (L("ideology_tab_ancient"), ancient, () => Era(true)), (L("ideology_tab_modern"), !ancient, () => Era(false))) + 20f;
        page.Fill(at - 11f, 4f, 2f, 22f, ShellColors.Rule);
        var tabs = new List<(string, bool, UnityAction)>
        {
            (L("ideology_tab_overview"), _tab == Overview, () => Turn(Overview)), (L("ideology_tab_parties"), _tab == Parties, () => Turn(Parties)), (L("ideology_tab_tree"), _tab == Tree, () => Turn(Tree))
        };
        if (town) tabs.Add((_focusedCity.name, _tab == Town, () => Turn(Town)));
        page.Chips(at, 0f, tabs.ToArray());

        List<Empire> empires = LiveEmpires();
        int people = People(_selected), governing = empires.Count(empire => PartySystem.GetGovernmentParty(empire)?.Ideology == _selected);
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("people", $"{UIHelper.ShortCount(people)} · {Percent(people, _total)}", ShellColors.Text, L("ideology_window_believers")),
            ("city", (_dominant.TryGetValue(_selected, out int cities) ? cities : 0).ToString(), ShellColors.Text, L("ideology_window_dominant_cities")),
            ("hall_seat", governing.ToString(), ShellColors.Gold, L("ideology_window_governing")));
        switch (_tab)
        {
            case Parties: DrawParties(page, top, empires); break;
            case Tree: DrawTree(page, top, empires); break;
            case Town: DrawTown(page, top); break;
            default: DrawOverview(page, top, empires); break;
        }
    }

    // ───────── 概况 ─────────
    private void DrawOverview(Pane page, float top, List<Empire> empires)
    {
        const float upper = 406f, left = 586f, mix = 264f;
        Pane map = page.Card(0f, top, left, upper, L("ideology_card_spread"), "title", L("ideology_map_hint"));
        PartyIdeology selected = _selected;
        Color32 ink = Ink(selected);
        ShellMap.Cities(map, 0f, 0f, map.W, map.H, "ideology:" + selected, World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.cities.Count > 0).ToList(),
            L("mini_map_zoom_hint"), city =>
            {
                float share = IdeologyPopulationSystem.GetCityShare(city, selected);
                return share < 0.02f ? null : RealmMiniMap.Mix(RealmMiniMap.QuietColor, ink, 0.2f + 0.8f * Mathf.Clamp01(share * 1.4f));
            }, null, city => city == _focusedCity, city => city.kingdom?.capital == city && city.kingdom.countCities() > 1 ? KingdomFlagSystem.FlagPicture(city.kingdom) : null,
            city => $"{city.kingdom?.GetKingdomName()} · {city.name}  {IdeologyPopulationSystem.GetCityShare(city, selected):P0}", Open);
        float x = left + Gap, side = page.W - x;
        DrawMix(page.Card(x, top, side, mix, L("ideology_window_world_mix"), "open_book"), _people, _total, "ideology:mix");
        DrawCompass(page.Card(x, top + mix + Gap, side, upper - mix - Gap, L("ideology_card_compass"), "compass", PartySystem.GetRouteName(PartySystem.RouteOf(_selected))));

        const float edge = 210f;
        float below = top + upper + Gap, tall = page.H - below;
        DrawClasses(page.Card(0f, below, edge, tall, L("ideology_card_classes"), "people"));
        DrawRealms(page.Card(edge + Gap, below, page.W - 2f * (edge + Gap), tall, L("ideology_card_realms"), "banners"), empires);
        DrawKin(page.Card(page.W - edge, below, edge, tall, L("ideology_card_kin"), "bamboo"));
    }

    // 饼图与图例(天下的、一座城的同一副样子)；点一行换着看
    private void DrawMix(Pane card, IReadOnlyDictionary<PartyIdeology, int> counts, int total, string keep, int radius = 47)
    {
        List<KeyValuePair<PartyIdeology, int>> ordered = counts.Where(pair => pair.Value > 0).OrderByDescending(pair => pair.Value).ToList();
        if (ordered.Count == 0 || total <= 0)
        {
            card.Empty("open_book", L("ideology_tooltip_none"));
            return;
        }
        float at = card.Pie(ordered.Select(pair => ((float)pair.Value, Ink(pair.Key), ShellArt.Emblem(pair.Key))).ToList(), 0f, (card.H - (2 * radius + 6) * 2f) / 2f, radius) + 8f;
        const float row = 30f;
        Pane list = card.Scroll(at, 0f, card.W - at, card.H, ordered.Count * row, keep);
        for (int i = 0; i < ordered.Count; i++)
        {
            PartyIdeology ideology = ordered[i].Key;
            list.Fill(0f, i * row + 1f, 3f, 26f, Ink(ideology));
            list.Picture(ShellArt.Emblem(ideology), 7f, i * row, 28f, 28f);
            list.Text(PartySystem.GetIdeologyName(ideology), 39f, i * row, list.W - 84f, 28f, ideology == _selected ? ShellColors.Gold : ShellColors.Text, 15f);
            list.Text($"{100f * ordered[i].Value / total:0}%", list.W - 44f, i * row, 44f, 28f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            list.Hit(0f, i * row, list.W, 28f, () => Select(ideology), PartySystem.GetIdeologyName(ideology), $"{UIHelper.ShortCount(ordered[i].Value)} · {Percent(ordered[i].Value, total)}");
        }
    }

    // 四根轴一根一条，游标是它站的地方；古代学说不论经济、民族，只画权力、传统两根
    private void DrawCompass(Pane card)
    {
        IdeologyPoint position = PartySystem.GetPosition(_selected);
        bool ancient = IdeologyFamilies.IsAncient(_selected);
        int[] axes = Enumerable.Range(0, IdeologyAxes.Count).Where(axis => !ancient || axis is IdeologyAxes.Power or IdeologyAxes.Trad || Mathf.Abs(position[axis]) >= IdeologyAxes.LeanFrom).ToArray();
        float side = axes.SelectMany(axis => new[] { false, true }.Select(end => Pane.TextWidth(IdeologyAxes.EndName(axis, end, ancient), 14f))).Max() + 4f;
        float step = card.H / axes.Length, tall = Mathf.Min(24f, step), width = card.W - 2f * side - 16f;
        for (int i = 0; i < axes.Length; i++)
        {
            float y = step * i + (step - tall) / 2f, value = position[axes[i]];
            card.Text(IdeologyAxes.EndName(axes[i], false, ancient), 0f, y, side, tall, value <= -IdeologyAxes.LeanFrom ? ShellColors.Text : ShellColors.Muted, 14f);
            card.Text(IdeologyAxes.EndName(axes[i], true, ancient), card.W - side, y, side, tall, value >= IdeologyAxes.LeanFrom ? ShellColors.Text : ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            card.Fill(side + 8f, y + tall / 2f - 4f, width, 8f, ShellColors.Trough);
            card.Fill(side + 8f + width / 2f - 1f, y + tall / 2f - 6f, 2f, 12f, ShellColors.Muted);
            card.Fill(side + 8f + Mathf.Clamp01((value + 100f) / 200f) * (width - 10f), y + tall / 2f - 8f, 10f, 16f, ShellColors.Gold);
        }
        card.Hit(0f, 0f, card.W, card.H, null, IdeologyAxes.Describe(position, IdeologyAxes.All, ancient, IdeologyAxes.Count), About(_selected));
    }

    // 最信的四个阶层、最不信的两个
    private void DrawClasses(Pane card)
    {
        List<(SocialClass social, float affinity)> all = Enum.GetValues(typeof(SocialClass)).Cast<SocialClass>()
            .Select(social => (social, PartySystem.GetAffinity(_selected, social))).OrderByDescending(item => item.Item2).ToList();
        List<(SocialClass social, float affinity)> shown = all.Where(item => item.affinity >= 30f).Take(4).ToList();
        shown.AddRange(all.Where(item => item.affinity <= 0f).OrderBy(item => item.affinity).Take(6 - Mathf.Max(3, shown.Count)).OrderByDescending(item => item.affinity));
        if (shown.Count == 0)
        {
            card.Empty("people", L("label_none"));
            return;
        }
        float step = Mathf.Min(36f, card.H / shown.Count);
        string tip = $"{L("ideology_window_attracts")}{L("punct_colon")}{Names(all.Where(item => item.affinity >= 30f))}\n{L("ideology_window_repels")}{L("punct_colon")}{Names(all.Where(item => item.affinity <= 0f).Reverse())}";
        for (int i = 0; i < shown.Count; i++)
        {
            (SocialClass social, float affinity) = shown[i];
            Color32 color = affinity > 0f ? ShellColors.Green : ShellColors.Red;
            card.Fill(0f, i * step, 3f, 28f, color);
            card.Icon(IssueArt.Icon(social), 8f, i * step);
            card.Text(social.ToTranslate(), 41f, i * step, card.W - 88f, 28f, ShellColors.Text, 15f);
            card.Text($"{affinity:+0;-0;0}", card.W - 46f, i * step, 46f, 28f, color, 15f, TextAnchor.MiddleRight);
            card.Hit(0f, i * step, card.W, 28f, null, $"{social.ToTranslate()} {affinity:+0;-0;0}", tip);
        }
    }

    private static string Names(IEnumerable<(SocialClass social, float affinity)> classes)
    {
        string text = string.Join(LM.Get("list_separator"), classes.Select(item => $"{item.social.ToTranslate()} {item.affinity:+0;-0;0}"));
        return text.Length > 0 ? text : L("label_none");
    }

    private void DrawRealms(Pane card, List<Empire> empires)
    {
        var realms = empires.Select(empire =>
            {
                Dictionary<PartyIdeology, int> counts = IdeologyPopulationSystem.GetEmpireCounts(empire);
                return (empire, believers: counts.TryGetValue(_selected, out int count) ? count : 0, all: counts.Values.Sum());
            }).Where(item => item.believers > 0).OrderByDescending(item => item.believers).ToList();
        if (realms.Count == 0)
        {
            card.Empty("banners", L("ideology_window_no_realms"));
            return;
        }
        const float gap = 6f;
        float tall = (card.H - 2f * gap) / 3f;
        Pane list = card.Scroll(0f, 0f, card.W, card.H, (realms.Count + 1) / 2 * (tall + gap) - gap, "ideology:realms");
        float width = (list.W - gap) / 2f;
        for (int i = 0; i < realms.Count; i++)
        {
            (Empire empire, int believers, int all) = realms[i];
            FixedFaction government = PartySystem.GetGovernmentParty(empire);
            bool ruling = government?.Ideology == _selected;
            float share = believers / (float)Mathf.Max(1, all);
            Pane cell = list.Cell(i % 2 * (width + gap), i / 2 * (tall + gap), width, tall);
            cell.Flag(empire.CoreKingdom, 8f, (tall - 34f) / 2f, 47f);
            cell.Text(empire.GetEmpireName(), 62f, 0f, 74f, tall, ShellColors.Text, 15f);
            cell.Bar(140f, tall / 2f - 4f, width - 140f - (ruling ? 84f : 54f), 8f, (share, Ink(_selected)));
            cell.Text($"{share:P0}", width - (ruling ? 80f : 50f), 0f, 44f, tall, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            if (ruling) cell.Icon("hall_seat", width - 33f, (tall - 28f) / 2f);
            cell.Hit(0f, 0f, width, tall, () => empire.SelectAndInspect(), empire.GetEmpireFullName(),
                F("ideology_window_realm_share", believers, all, Percent(believers, all), $"{100f * IdeologyPopulationSystem.GetMilitaryShare(empire, _selected):0.#}%") + "\n" +
                (government == null ? L("ideology_window_no_government") : $"{L("republic_ruling_party")} {government.Name}"));
        }
    }

    // 近亲：同一代里坐标上最近的两个、最远的一个；点了换着看
    private void DrawKin(Pane card)
    {
        IdeologyPoint own = PartySystem.GetPosition(_selected);
        List<(PartyIdeology ideology, float distance)> ordered = Family(IdeologyFamilies.IsAncient(_selected)).Where(ideology => ideology != _selected)
            .Select(ideology => (ideology, IdeologyAxes.Distance(PartySystem.GetPosition(ideology), own))).OrderBy(item => item.Item2).ToList();
        if (ordered.Count == 0)
        {
            card.Empty("bamboo", L("label_none"));
            return;
        }
        List<(PartyIdeology ideology, float distance)> shown = ordered.Take(2).ToList();
        if (ordered.Count > 2) shown.Add(ordered[ordered.Count - 1]);
        float tall = (card.H - 12f) / 3f;
        for (int i = 0; i < shown.Count; i++)
        {
            (PartyIdeology ideology, float distance) = shown[i];
            (string key, Color32 color) = distance < 45f ? ("ideology_kin_near", ShellColors.Green) : distance < 90f ? ("ideology_kin_apart", ShellColors.Orange) : ("ideology_kin_rival", ShellColors.Red);
            Pane cell = card.Cell(0f, i * (tall + 6f), card.W, tall);
            cell.Picture(ShellArt.Emblem(ideology), 8f, (tall - 28f) / 2f, 28f, 28f);
            cell.Text(PartySystem.GetIdeologyName(ideology), 42f, 0f, card.W - 88f, tall, ShellColors.Text, 15f);
            cell.Text(L(key), card.W - 48f, 0f, 42f, tall, color, 14f, TextAnchor.MiddleRight);
            cell.Hit(0f, 0f, card.W, tall, () => Select(ideology), PartySystem.GetIdeologyName(ideology), About(ideology));
        }
    }

    // ───────── 政党 ─────────
    private void DrawParties(Pane page, float top, List<Empire> empires)
    {
        List<(Empire empire, FixedFaction party)> parties = empires.SelectMany(empire => PartySystem.GetParties(empire).Where(party => party.Ideology == _selected).Select(party => (empire, party)))
            .OrderByDescending(item => item.party.CentralRatio).ToList();
        const float left = 640f, row = 62f;
        Pane card = page.Card(0f, top, left, page.H - top, L("ideology_window_party_list"), "party_affairs", parties.Count.ToString());
        if (parties.Count == 0) card.Empty("party_affairs", L("ideology_window_no_parties"));
        Pane list = card.Scroll(0f, 0f, card.W, card.H, parties.Count * row, "ideology:parties");
        for (int i = 0; i < parties.Count; i++)
        {
            (Empire empire, FixedFaction party) = parties[i];
            bool governing = PartySystem.GetGovernmentParty(empire) == party;
            Pane cell = list.Cell(0f, i * row, list.W, row - 6f, governing);
            cell.Picture(ShellArt.Emblem(party, empire.CoreKingdom), 8f, 9f, 38f, 38f);
            cell.Text(party.Name, 54f, 4f, 250f, 26f, governing ? ShellColors.Gold : ShellColors.Text);
            cell.Text(empire.GetEmpireName() + (governing ? $" · {L("empire_faction_dominant_short")}" : ""), 54f, 28f, 250f, 22f, ShellColors.Muted, 14f);
            cell.Bar(312f, 24f, cell.W - 450f, 8f, (party.CentralRatio / 100f, Ink(_selected)));
            cell.Text($"{party.CentralRatio}%", cell.W - 132f, 0f, 48f, row - 6f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            cell.Flag(empire.CoreKingdom, cell.W - 72f, 6f, 62f);
            cell.Hit(0f, 0f, cell.W, row - 6f, () => UIHelper.OpenFactionDetail(party, empire.CoreKingdom), party.Name, F("ideology_window_party_line", party.Count, party.CentralRatio));
        }

        // 掌握了它的文化；以它为主导理念的标金
        float x = left + Gap;
        List<string> cultures = OnomasticsRule.ALL_CULTURE_RULE.Keys.Where(culture => PartySystem.IsResearched(culture, _selected) || Led(culture)).OrderByDescending(Led).ToList();
        Pane side = page.Card(x, top, page.W - x, page.H - top, L("ideology_card_cultures"), "open_book", $"{cultures.Count}/{OnomasticsRule.ALL_CULTURE_RULE.Count}");
        if (cultures.Count == 0)
        {
            side.Empty("open_book", L("ideology_tree_none"));
            return;
        }
        Pane board = side.Scroll(0f, 0f, side.W, side.H, cultures.Count * 34f, "ideology:cultures");
        for (int i = 0; i < cultures.Count; i++)
        {
            string culture = cultures[i];
            bool led = Led(culture);
            board.Line(0f, i * 34f, board.W, CultureIcons.Get(culture), culture.GetCultureTranslate(), L(led ? "ideology_window_state_cultures" : "ideology_window_researched"),
                led ? ShellColors.Gold : ShellColors.Muted, PartySystem.GetIdeologyName(_selected, culture), () => CultureInfoWindow.Open(culture));
        }
    }

    private bool Led(string culture) => InstitutionSystem.GetOrCreateCultureState(culture)?.state_ideology == _selected.ToString();

    // ───────── 路线树 ─────────
    // 看哪个文化的：信众最多的帝国；没有帝国的看点进来的城、主理念是它的城
    private string TreeCulture(List<Empire> empires)
    {
        Empire lead = empires.Select(empire => (empire, count: IdeologyPopulationSystem.GetEmpireCounts(empire).TryGetValue(_selected, out int count) ? count : 0))
            .Where(item => item.count > 0).OrderByDescending(item => item.count).Select(item => item.empire).FirstOrDefault();
        if (lead != null) return InstitutionSystem.GetPrimaryCulture(lead);
        City city = CityCulture() != null ? _focusedCity
            : World.world?.cities?.FirstOrDefault(item => item?.data != null && !item.isRekt() && IdeologyPopulationSystem.GetDominant(item) == _selected);
        return city == null ? "" : CultureService.GetMainCulture(city);
    }

    private void DrawTree(Pane page, float top, List<Empire> empires)
    {
        string culture = TreeCulture(empires);
        if (!CultureService.IsValidCulture(culture))
        {
            page.Empty("bamboo", L("ideology_tree_none"));
            return;
        }
        List<InstitutionNodeView> path = InstitutionSystem.BuildCultureLineView(culture).Where(view => view.Node.branch == IdeologyInstitutionPaths.Branch(_selected)).ToList();
        if (path.Count == 0)
        {
            page.Empty("bamboo", L("ideology_tree_none"));
            return;
        }
        if (path.All(view => view.Node.id != _node)) _node = InstitutionTree.FirstOf(path);
        const float side = 262f;
        InstitutionTree.Draw(page, 0f, top, page.W - side - Gap, page.H - top, path, Array.Empty<InstitutionNodeView>(), culture, InstitutionSystem.GetCultureRanking(culture).Advancement, _node, id =>
        {
            _node = id;
            Refresh();
        }, CultureInfoWindow.Describe, $"ideology:{_selected}:{culture}");
        InstitutionNodeView picked = path.FirstOrDefault(view => view.Node.id == _node) ?? path[0];
        Pane detail = page.Sub(page.W - side, top, side, page.H - top, "Detail");
        NodeDetail.Draw(detail, InstitutionTree.IconOf(picked), InstitutionSystem.GetNodeName(picked.Node, culture), InstitutionTree.StatusName(picked.Status, true),
            InstitutionTree.ColorOf(picked.Status), CultureInfoWindow.Describe(picked).body, null,
            new[] { new NodeDetail.Action { Text = culture.GetCultureTranslate(), Tip = L("ideology_population_tree"), Run = () => CultureInfoWindow.Open(culture), Quiet = true } });
    }

    // ───────── 点进来的那座城 ─────────
    private void DrawTown(Pane page, float top)
    {
        Dictionary<PartyIdeology, int> local = IdeologyPopulationSystem.GetCityCounts(_focusedCity);
        Dictionary<PartyIdeology, float> books = LandmarkBookSystem.GetCityBookInfluences(_focusedCity);
        const float left = 610f;
        DrawMix(page.Card(0f, top, left, page.H - top, _focusedCity.GetCityFullName(), "city", UIHelper.ShortCount(local.Values.Sum())), local, local.Values.Sum(), "ideology:town", 72);
        float x = left + Gap;
        Pane place = page.Card(x, top, page.W - x, 210f, _focusedCity.kingdom?.GetKingdomName() ?? L("label_none"), "flag");
        if (_focusedCity.kingdom != null) place.Flag(_focusedCity.kingdom, (place.W - 140f) / 2f, 4f, 140f, () => KingdomOverviewWindow.Open(_focusedCity.kingdom));
        place.Button(L("city_window_open"), 0f, place.H - 34f, place.W, 34f, () => CultureNav.OpenCity(_focusedCity), true);
        Pane shelf = page.Card(x, top + 218f, page.W - x, page.H - top - 218f, L("ideology_city_books"), "book", books.Count.ToString());
        if (books.Count == 0)
        {
            shelf.Empty("book", L("label_none"));
            return;
        }
        float most = Mathf.Max(0.01f, books.Values.Max()), y = 0f;
        Pane list = shelf.Scroll(0f, 0f, shelf.W, shelf.H, books.Count * 34f, "ideology:books");
        string tip = F("ideology_window_city_books", string.Join(LM.Get("list_separator"), books.Keys.Select(PartySystem.GetIdeologyName)));
        foreach (KeyValuePair<PartyIdeology, float> pair in books.OrderByDescending(pair => pair.Value))
        {
            PartyIdeology ideology = pair.Key;
            list.Meter(0f, y, list.W, ShellArt.Emblem(ideology), PartySystem.GetIdeologyName(ideology), pair.Value / most, Ink(ideology), $"{pair.Value:0.##}", 110f, 50f, tip, () => Select(ideology));
            y += 34f;
        }
    }
}
