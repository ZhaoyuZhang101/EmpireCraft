using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 宗教窗口(参考稿 Tasks/ui-mockups/full/d10.png、d11.png)：点宗教图层、原版宗教链接(见 ReligionWindowRedirectPatch)、天下诸教打开。
//   概况 → 奉教各城的图、教首、教规、国教之国、近事；第二签「教义」：本有与融来的教义、近况、融合进度、奉本教的天下(本文件)
//   教廷 → 教首与正统、天下之名、各帝国、历代教首；西方大分裂、伊斯兰的对立哈里发各一签(ReligionInfoWindow.See.cs)
//   分布、源流、圣战、编年 → ReligionInfoWindow.Spread.cs
public partial class ReligionInfoWindow : ShellWindow<ReligionInfoWindow>
{
    public enum Page { Overview, Papacy, Distribution, Lineage, HolyWar, Chronicle }

    private const int StatesPerPage = 5, RecentEvents = 6, SyncretismSources = 5;
    private const float Gap = 8f;

    private static Religion _pending;
    private static Page _pendingPage;
    private Religion _religion;
    private Page _page;
    private int _tab, _statePage, _chronicleKind = -1, _distributionFilter;
    // 源流页右边看的那一支
    private Religion _branch;

    private readonly List<City> _cities = new();
    private readonly Dictionary<Kingdom, (float faithful, float all)> _realmShares = new();
    private float _people, _worldPeople;
    private List<Kingdom> _states = new();
    // 各天下：本教信众、天下总人口
    private readonly Dictionary<EmpireCore, float> _realmFollowers = new(), _realmPeople = new();

    private static string L(string key) => LM.Get(key);
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);

    public static void Open(Religion religion, Page page = Page.Overview)
    {
        if (!ReligionDisplay.Alive(religion)) return;
        _pending = religion;
        _pendingPage = page;
        ScrollWindow.showWindow(nameof(ReligionInfoWindow));
    }

    protected override void OnOpen()
    {
        if (_pending == null) return;
        if (_pending != _religion)
        {
            _chronicleKind = -1;
            _distributionFilter = _statePage = 0;
            _branch = null;
        }
        _religion = _pending;
        _page = _pendingPage;
        _tab = 0;
        _pending = null;
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    private void Go(Page page)
    {
        _page = page;
        _tab = 0;
        Refresh();
    }

    private void Turn(int tab)
    {
        _tab = tab;
        Refresh();
    }

    private void Survey()
    {
        _cities.Clear();
        _people = _worldPeople = 0f;
        _realmShares.Clear();
        _realmFollowers.Clear();
        _realmPeople.Clear();
        ReligionHeads.Note(_religion);
        foreach (City city in World.world.cities.list)
        {
            if (city?.data == null || city.isRekt()) continue;
            float count = city.CountLivingPopulation(), faithful = city.religion == _religion ? count : 0f;
            _worldPeople += count;
            _people += faithful;
            if (city.religion == _religion) _cities.Add(city);
            if (city.kingdom != null)
            {
                _realmShares.TryGetValue(city.kingdom, out (float faithful, float all) share);
                _realmShares[city.kingdom] = (share.faithful + faithful, share.all + count);
            }
            EmpireCore realm = TianxiaSystem.LeadOf(city);
            if (realm == null) continue;
            _realmPeople.TryGetValue(realm, out float all);
            _realmPeople[realm] = all + count;
            if (city.religion != _religion) continue;
            _realmFollowers.TryGetValue(realm, out float followers);
            _realmFollowers[realm] = followers + faithful;
        }
        _states = World.world.kingdoms.list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild && kingdom.religion == _religion)
            .OrderByDescending(kingdom => kingdom.cities.Count).ToList();
    }

    private float ShareOf(Kingdom kingdom) => _realmShares.TryGetValue(kingdom, out (float faithful, float all) share) && share.all > 0f ? share.faithful / share.all : 0f;
    private string Share() => _worldPeople > 0f ? $"{_people / _worldPeople:P0}" : "—";

    // ReligionDisplay 的颜色是给提示框用的色码，画窗口要换成颜色
    private static Color32 Ink(string hex) => ColorUtility.TryParseHtmlString(hex, out Color color) ? color : ShellColors.Text;

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        var foot = new List<(Sprite, string, UnityAction, string)> { (ShellArt.Icon("list"), L("religion_nav_all"), () => ScrollWindow.showWindow(nameof(WorldReligionsWindow)), null) };
        if (!ReligionDisplay.Alive(_religion))
        {
            Shell.DrawRail(new RealmShell.RailHead { Centered = true, Icon = ShellArt.Icon("temple"), Nation = ShellArt.DefaultNation, Name = L("ReligionInfoWindow Title"), Foot = foot },
                "", Array.Empty<RailNavItem>());
            return;
        }
        Religion religion = _religion;
        Survey();
        foot.Add((ShellArt.Icon("seal"), L("language_traits"), () => ReligionTraitWindow.Open(religion), L("trait_edit_tip")));
        foot.Add((ShellArt.Icon("keys"), L("religion_nav_vanilla"), () => ReligionWindowRedirectPatch.OpenVanilla(religion), L("religion_open_vanilla")));
        (string standing, _) = ReligionDisplay.Standing(religion);
        string branch = IslamicSchismSystem.BranchLabel(religion);
        Color.RGBToHSV(ReligionDisplay.MainColor(religion), out float hue, out float saturation, out float value);
        var head = new RealmShell.RailHead
        {
            Centered = true, Icon = ReligionBadge.Of(religion), Nation = Color.HSVToRGB(hue, Mathf.Min(saturation, 0.78f), Mathf.Clamp(value, 0.28f, 0.5f)),
            Name = religion.name, Line = F("religion_rail_age", religion.getAge()), Title = $"{religion.name} · {standing}",
            Rename = text =>
            {
                if (MetaRename.Apply(religion, text)) Refresh();
            },
            Facts = F("religion_rail_summary", ReligionDisplay.FaithName(religion), ReligionDisplay.SphereName(religion)) +
                    (branch.Length > 0 ? $"\n{L("religion_row_branch")} {branch}" : ""),
            Foot = foot
        };
        RailNavItem Item(Page page, string label, string icon, int count = 0) => new()
        {
            Id = page.ToString(), Label = label, Icon = ShellArt.Icon(icon), Open = () => Go(page), Count = count > 0 ? count.ToString() : null
        };
        Shell.DrawRail(head, _page.ToString(), new[]
        {
            Item(Page.Overview, L("religion_page_overview"), "temple"), Item(Page.Papacy, ReligionDisplay.HierarchyName(religion), "staff"),
            Item(Page.Distribution, L("religion_page_distribution"), "title", _cities.Count), Item(Page.Lineage, L("religion_page_lineage"), "tablet", ReligionDisplay.Children(religion).Count),
            Item(Page.HolyWar, L("papacy_crusade_title"), "swords", PapacySystem.Orders(religion).Count()),
            Item(Page.Chronicle, L("religion_page_chronicle"), "book", ReligionChronicle.Events(religion).Count)
        });
    }

    protected override void DrawPage(Pane page)
    {
        if (!ReligionDisplay.Alive(_religion))
        {
            page.Empty("temple", L("religion_gone_hint"));
            return;
        }
        switch (_page)
        {
            case Page.Papacy: DrawPapacy(page); break;
            case Page.Distribution: DrawDistribution(page); break;
            case Page.Lineage: DrawLineage(page); break;
            case Page.HolyWar: DrawHolyWar(page); break;
            case Page.Chronicle: DrawChronicle(page); break;
            default: DrawOverview(page); break;
        }
    }

    // ───────── 概况 ─────────
    private void DrawOverview(Pane page)
    {
        bool see = PapacySystem.HasSee(_religion);
        float top = RealmShell.Head(page, new (string, bool, UnityAction)[]
            {
                (L("religion_page_overview"), _tab == 0, () => Turn(0)), (L("religion_card_tenets"), _tab == 1, () => Turn(1))
            },
            ("people", $"{UIHelper.ShortCount(_people)} · {Share()}", ShellColors.Text, F("religion_kpi_people", Share())),
            ("city", _cities.Count.ToString(), ShellColors.Text, L("religion_kpi_cities")), ("banners", _states.Count.ToString(), ShellColors.Text, L("religion_kpi_states")),
            ("staff", see ? $"{PapacySystem.Authority(_religion):0}" : "—", ShellColors.Gold, L("papacy_authority")));
        if (_tab == 1)
        {
            DrawDoctrine(page, top);
            return;
        }
        const float upper = 440f, left = 586f;
        Pane map = page.Card(0f, top, left, upper, L("world_religions_people"), "title", L("religion_map_hint"));
        DrawMap(map, 0f, 0f, map.W, map.H);
        float x = left + Gap, side = page.W - x;
        DrawHead(page.Card(x, top, side, 246f, PapacySystem.HasSee(_religion) ? ReligionDisplay.HeadTitle(_religion) : ReligionDisplay.HierarchyName(_religion), "staff", null, true));
        DrawRules(page.Card(x, top + 254f, side, upper - 254f, L("religion_card_nature"), "edict", ReligionDisplay.FaithName(_religion)));

        float below = top + upper + Gap, tall = page.H - below;
        const float recent = 340f;
        DrawStates(page.Card(0f, below, page.W - recent - Gap, tall, L("religion_card_states"), "banners", _states.Count.ToString()));
        DrawRecent(page.Card(page.W - recent, below, recent, tall, L("religion_card_lately"), "book"));
    }

    // 奉本教的城着本教的颜色，圣地与中心插徽，奉为国教的国在都城插旗
    private void DrawMap(Pane card, float x, float y, float width, float height)
    {
        Color32 ink = ReligionDisplay.MainColor(_religion);
        City holy = ReligionSphere.HolySite(_religion), center = ReligionSphere.Center(_religion);
        Sprite badge = ReligionBadge.Of(_religion);
        ShellMap.Cities(card, x, y, width, height, "religion:" + _religion.id, _cities.Select(city => city.kingdom).Where(kingdom => kingdom != null).Distinct().ToList(),
            L("mini_map_zoom_hint"), city => city.religion == _religion ? RealmMiniMap.Mix(RealmMiniMap.QuietColor, ink, city.kingdom?.religion == _religion ? 0.95f : 0.6f) : null,
            null, city => city == holy, city => city == holy || city == center ? badge
                : city.kingdom?.capital == city && city.kingdom.religion == _religion ? KingdomFlagSystem.FlagPicture(city.kingdom) : null,
            city => $"{city.kingdom?.GetKingdomName()} · {city.name}  {(city.hasReligion() ? city.religion.name : L("religion_tip_no_faith"))}", CultureNav.OpenCity);
    }

    // 教首：有教廷的是本教的；教派、地方教会看号召力所在的那一教
    private void DrawHead(Pane card)
    {
        Religion religion = _religion;
        bool see = PapacySystem.HasSee(religion);
        Religion root = see ? religion : RootOf(religion);
        City holy = ReligionSphere.HolySite(religion), center = ReligionSphere.Center(religion), target = PapacySystem.CallsHolyWar(religion) ? PapacySystem.CrusadeCity(religion) : null;
        float y = 0f;
        if (root != null && PapacySystem.HasSee(root))
        {
            PersonView leader = PapacySystem.PopePerson(root);
            card.Person(0f, 0f, card.W, 64f, leader, leader.Exists ? leader.Name : L("label_none"), ReligionDisplay.HeadCaption(root, leader),
                see ? SeeState(religion) : F("religion_hierarchy_branch", root.name), false, null, PapacySystem.Papacy(root));
            y = 68f;
            if (PopeLegitimacy.Applies(root))
            {
                int legitimacy = PopeLegitimacy.Get(root);
                card.Meter(0f, y, card.W, "seal", L("religion_pope_legitimacy"), legitimacy / 100f, ShellColors.Gold, legitimacy.ToString(), 70f);
                y += 27f;
            }
            float authority = PapacySystem.Authority(root);
            card.Meter(0f, y, card.W, "staff", L("papacy_authority"), authority / 100f, ShellColors.Purple, $"{authority:0}", 70f);
            y += 27f;
        }
        else if (JapanCourt.HighPriest(religion, out Empire court) is { Exists: true } tenno)
        {
            // 神道：天皇主祭(见 JapanCourt)
            card.Person(0f, 0f, card.W, 64f, tenno, tenno.Name, ReligionDisplay.HeadTitle(religion),
                court != null ? court.GetEmpireFullName() : "", false, null, court?.CoreKingdom);
            y = 68f;
        }
        else
        {
            card.Paragraph(0f, 0f, card.W, L("religion_no_hierarchy_hint"), ShellColors.Muted, 14f);
            y = 66f;
        }
        void Place(string icon, string label, City city, Color32 color)
        {
            if (y + 28f > card.H + 2f) return;
            card.Line(0f, y, card.W, icon, label, city.kingdom != null ? $"{city.name} · {city.kingdom.GetKingdomName()}" : city.name, color, null, () => CultureNav.OpenCity(city));
            y += 27f;
        }
        if (holy != null) Place("sun", L("papacy_holy_city"), holy, ShellColors.Gold);
        else if (!ReligionSphere.IsLocalChurch(religion))
        {
            card.Line(0f, y, card.W, "sun", L("papacy_holy_city"), L("papacy_see_lost"), ShellColors.Red);
            y += 27f;
        }
        if (target != null && target != holy) Place("swords", L("religion_crusade_city"), target, ShellColors.Red);
        if (center != null && center != holy) Place("temple", L("religion_center_city"), center, ShellColors.Text);
    }

    // 号召力所在：教派看本宗，地方教会看本天下的正教；没有的给空
    private static Religion RootOf(Religion religion)
    {
        Religion root = ReligionSphere.IsBranch(religion) ? ReligionSphere.Root(religion) : ReligionSphere.OrthodoxOf(ReligionSphere.SphereOf(religion));
        return ReligionDisplay.Alive(root) && root != religion && ReligionFaith.HasHierarchy(religion) ? root : null;
    }

    private void DrawRules(Pane card)
    {
        Religion religion = _religion;
        float half = (card.W - 6f) / 2f;
        (string icon, string label, string value, Color32 color)[] rules =
        {
            ("staff", "religion_row_hierarchy", ReligionDisplay.HierarchyValue(religion), PapacySystem.HasSee(religion) ? ShellColors.Gold : ShellColors.Text),
            ("lock", "religion_row_exclusive", ReligionDisplay.ExclusiveName(religion), ReligionFaith.IsExclusive(religion) ? ShellColors.Orange : ShellColors.Text),
            ("envoy", "religion_row_mission", ReligionDisplay.MissionName(religion), ShellColors.Green),
            ("shield", "religion_row_inertia", ReligionDisplay.InertiaName(religion), ShellColors.Text),
            ("swords", "religion_row_holywar", ReligionDisplay.HolyWarName(religion), ReligionFaith.WagesHolyWar(religion) ? ShellColors.Red : ShellColors.Text),
            ("compass", "religion_tip_standing", ReligionDisplay.Standing(religion).text, ShellColors.Text)
        };
        for (int i = 0; i < rules.Length; i++)
            card.Stat(i % 2 * (half + 6f), i / 2 * 45f, half, 42f, rules[i].icon, L(rules[i].label), rules[i].value, rules[i].color, rules[i].value);
    }

    private void DrawStates(Pane card)
    {
        if (_states.Count == 0)
        {
            card.Empty("banners", L("religion_states_none"));
            return;
        }
        int pages = (_states.Count + StatesPerPage - 1) / StatesPerPage;
        _statePage = Mathf.Clamp(_statePage, 0, pages - 1);
        float width = (card.W - 5f * (StatesPerPage - 1)) / StatesPerPage, tall = card.H - (pages > 1 ? 32f : 0f);
        for (int i = 0; i < StatesPerPage; i++)
        {
            int at = _statePage * StatesPerPage + i;
            if (at >= _states.Count) break;
            Kingdom kingdom = _states[at];
            Pane cell = card.Cell(i * (width + 5f), 0f, width, tall);
            float from = (tall - 102f) / 2f;
            cell.Flag(kingdom, (width - 78f) / 2f, from, 78f);
            cell.Text(kingdom.GetKingdomName(), 4f, from + 60f, width - 8f, 22f, ShellColors.Text, 15f, TextAnchor.MiddleCenter);
            cell.Text($"{ShareOf(kingdom):P0}", 4f, from + 82f, width - 8f, 20f, ShellColors.Purple, 14f, TextAnchor.MiddleCenter);
            cell.Hit(0f, 0f, width, tall, () => OpenKingdom(kingdom), kingdom.GetKingdomFullName(), StateDetail(kingdom));
        }
        if (pages > 1)
            card.Pager(card.W, card.H - 28f, _statePage, pages, turn =>
            {
                _statePage = turn;
                Refresh();
            });
    }

    private static string StateDetail(Kingdom kingdom)
    {
        string detail = F("religion_state_cities", kingdom.cities.Count);
        Empire empire = kingdom.GetEmpire();
        if (empire != null && empire.CoreKingdom == kingdom && PapacySystem.Applies(empire))
            detail += " · " + L(PapacySystem.IsCrowned(empire) ? PapacySystem.State(empire).self_crowned ? "papacy_crown_self" : "papacy_crown_pope" : "papacy_crown_none");
        if (ReligionConversionSystem.RecentlyConverted(kingdom)) detail += " · " + L("religion_state_converted");
        string obedience = ReligionDisplay.ObedienceTag(kingdom);
        return obedience.Length > 0 ? detail + " · " + obedience : detail;
    }

    private void DrawRecent(Pane card)
    {
        List<ReligionExtension.ReligionEventData> events = Enumerable.Reverse(ReligionChronicle.Events(_religion)).Take(RecentEvents).ToList();
        if (events.Count == 0)
        {
            card.Empty("book", L("religion_chronicle_none"));
            return;
        }
        float step = Mathf.Min(34f, card.H / events.Count);
        for (int i = 0; i < events.Count; i++)
        {
            ReligionExtension.ReligionEventData entry = events[i];
            string year = HistoryDateFormatter.GetYear(entry.at);
            float wide = Mathf.Min(110f, Pane.TextWidth(year, 14f) + 4f);
            card.Icon(KindIcon(entry.kind), 0f, i * step);
            card.Text(entry.text, 34f, i * step, card.W - 40f - wide, 28f, ShellColors.Text, 14f);
            card.Text(year, card.W - wide, i * step, wide, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            card.Hit(0f, i * step, card.W, 28f, () => Go(Page.Chronicle), $"{year} · {ReligionDisplay.KindName(entry.kind)}", entry.text);
        }
    }

    private static string KindIcon(int kind) => kind switch
    {
        ReligionChronicle.KindPapacy => "staff", ReligionChronicle.KindHolyWar => "swords", ReligionChronicle.KindSchism => "broken_chain",
        ReligionChronicle.KindConversion => "envoy", ReligionChronicle.KindSyncretism => "ding", _ => "sun"
    };

    // ───────── 教义 ─────────
    // 教义：本有的(金)、融来的(紫，效果按六成)；近况；融合进度(条满可融，点开来源宗教)；奉本教的天下(教廷所在的标金)
    private void DrawDoctrine(Pane page, float top)
    {
        Religion religion = _religion;
        List<string> innate = ReligionTenets.Innate(religion);
        List<ReligionExtension.SyncreticTenetData> absorbed = ReligionTenets.Absorbed(religion);
        bool tolerant = ReligionTenets.Tolerant(religion);
        int slots = ReligionTenets.Slots(religion, tolerant);
        const float left = 590f;
        Pane card = page.Card(0f, top, left, page.H - top, L("religion_card_tenets"), "open_book", F("religion_tenets_header", innate.Count, absorbed.Count, slots));
        var rows = innate.Select(id => (name: ReligionDisplay.TenetName(id, null), detail: ReligionDisplay.TenetDetail(id, null, 1f, true), own: true))
            .Concat(absorbed.Select(entry => (name: ReligionDisplay.TenetName(entry.tenet, entry.sphere), detail: ReligionDisplay.AbsorbedDetail(entry), own: false))).ToList();
        const float row = 62f, foot = 46f;
        if (rows.Count == 0) card.Empty("open_book", L("religion_tenets_none"));
        Pane list = card.Scroll(0f, 0f, card.W, card.H - foot, rows.Count * row, "religion:tenets");
        for (int i = 0; i < rows.Count; i++)
        {
            Pane cell = list.Cell(0f, i * row, list.W, row - 6f);
            cell.Fill(2f, 2f, 4f, row - 10f, rows[i].own ? ShellColors.Gold : ShellColors.Purple);
            cell.Icon(rows[i].own ? "open_book" : "ding", 14f, 14f);
            cell.Text(rows[i].name, 50f, 0f, 116f, row - 6f, rows[i].own ? ShellColors.Gold : ShellColors.Purple);
            cell.Text(rows[i].detail, 172f, 0f, cell.W - 180f, row - 6f, ShellColors.Text, 14f, TextAnchor.MiddleLeft, true);
            cell.Hit(0f, 0f, cell.W, row - 6f, null, rows[i].own ? rows[i].name : $"{rows[i].name} {L("religion_tenet_absorbed_tag")}", rows[i].detail);
        }
        card.Text(ReligionDisplay.HomeSummary(religion), 0f, card.H - foot + 4f, card.W, foot - 4f, ShellColors.Muted, 14f, TextAnchor.MiddleLeft, true);

        float x = left + Gap, side = page.W - x;
        const float state = 222f, sync = 224f;
        DrawState(page.Card(x, top, side, state, L("religion_card_recent"), "compass"));
        DrawSyncretism(page.Card(x, top + state + Gap, side, sync, L("religion_card_syncretism"), "ding", F("religion_syncretism_header", ReligionTenets.Openness(religion, tolerant))), slots, absorbed.Count);
        float below = top + state + sync + 2f * Gap;
        DrawRealms(page.Card(x, below, side, page.H - below, L("religion_card_realms"), "hall_seat"));
    }

    private void DrawState(Pane card)
    {
        Religion religion = _religion;
        var data = religion.GetOrCreate();
        War crusade = PapacySystem.ActiveCrusade(religion);
        PapalSchismData schism = PapacySystem.ActiveSchism(religion);
        bool captive = PapacySystem.IsCaptive(religion);
        string origin = ReligionDisplay.OriginText(religion);
        void Row(int at, string icon, string label, string value, Color32 color, UnityAction go) => card.Line(0f, at * 28f, card.W, icon, L(label), value, color, value, go);
        Row(0, "swords", "religion_row_crusade", crusade != null ? crusade.data.name : L("label_none"), crusade != null ? ShellColors.Red : ShellColors.Muted, () => Go(Page.HolyWar));
        Row(1, "helmet", "papacy_orders_title", PapacySystem.Orders(religion).Count().ToString(), ShellColors.Gold, () => Go(Page.HolyWar));
        Row(2, "broken_chain", "religion_row_antipope", schism != null ? $"{PapacySystem.AntipopeName(religion)} · {schism.see_city_name}" : L(data.Schism ? "religion_yes" : "religion_no"),
            data.Schism ? ShellColors.Red : ShellColors.Green, () => Go(Page.Papacy));
        Row(3, "chain", "papacy_state_captive", L(captive ? "religion_yes" : "religion_no"), captive ? ShellColors.Red : ShellColors.Green, () => Go(Page.Papacy));
        Row(4, "tablet", "religion_row_children", ReligionDisplay.Children(religion).Count.ToString(), ShellColors.Purple, () => Go(Page.Lineage));
        // 分出的教会：发端；有教廷的普世教会：宗教改革分出几支
        if (origin.Length > 0) Row(5, "sun", "religion_row_origin", origin, ShellColors.Purple, () => Go(Page.Lineage));
        else if (ReligionFaith.IsPapal(religion)) Row(5, "book", "religion_row_reformations", PapacySystem.Reformations(religion).Count.ToString(), ShellColors.Purple, () => Go(Page.Lineage));
    }

    private void DrawSyncretism(Pane card, int slots, int absorbed)
    {
        var config = ReligionTenets.Syncretism;
        var progress = SyncretismSystem.Progress(_religion, SyncretismSources);
        string hint = slots <= 0 ? L("religion_syncretism_closed") : absorbed >= slots ? L("religion_syncretism_full") : progress.Count == 0 ? L("religion_syncretism_none") : null;
        if (progress.Count == 0)
        {
            card.Empty("ding", hint);
            return;
        }
        float y = 0f;
        if (hint != null)
        {
            card.Text(hint, 0f, 0f, card.W, 24f, ShellColors.Muted, 14f);
            y = 26f;
        }
        foreach ((Religion source, float exposure, int years) in progress)
        {
            if (y + 28f > card.H + 2f) break;
            Religion target = source;
            float share = config.min_exposure > 0f ? Mathf.Clamp01(exposure / config.min_exposure) : 1f;
            bool ready = exposure >= config.min_exposure && years >= config.min_years;
            card.Meter(0f, y, card.W, ReligionBadge.Of(source), source.name, share, ready ? ShellColors.Green : ShellColors.Purple, $"{share:P0}", 110f, 50f,
                F("religion_syncretism_value", exposure, config.min_exposure, years, config.min_years), () => Open(target));
            y += 32f;
        }
    }

    private void DrawRealms(Pane card)
    {
        EmpireCore see = RealmNamingSystem.SeeLead(_religion);
        var realms = _realmFollowers.Where(pair => pair.Value > 0f).OrderByDescending(pair => pair.Value).ToList();
        if (realms.Count == 0)
        {
            card.Empty("hall_seat", L("religion_realms_none"));
            return;
        }
        Pane list = card.Scroll(0f, 0f, card.W, card.H, realms.Count * 30f, "religion:realms");
        for (int i = 0; i < realms.Count; i++)
        {
            EmpireCore realm = realms[i].Key;
            _realmPeople.TryGetValue(realm, out float all);
            float share = all > 0f ? realms[i].Value / all : 0f;
            string detail = F("religion_realm_detail", UIHelper.ShortCount(realms[i].Value), $"{share:P0}") + (realm == see ? " · " + L("religion_realm_see") : "");
            list.Meter(0f, i * 30f, list.W, realm == see ? "staff" : "hall_seat", TianxiaSystem.Name(realm), share, realm == see ? ShellColors.Gold : ShellColors.Purple, $"{share:P0}", 120f, 50f,
                detail, () => TianxiaWindow.Open(realm));
        }
    }

    private static void OpenKingdom(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return;
        Empire empire = kingdom.GetEmpire();
        if (empire != null && empire.CoreKingdom != null && !empire.isRekt())
        {
            SelectedMetas.selected_kingdom = empire.CoreKingdom;
            GameLibrary.EmpireCraftMetaTypeLibrary.selected_empire = empire;
            ScrollWindow.showWindow(nameof(EmpireWindow));
            return;
        }
        KingdomOverviewWindow.Open(kingdom);
    }
}
