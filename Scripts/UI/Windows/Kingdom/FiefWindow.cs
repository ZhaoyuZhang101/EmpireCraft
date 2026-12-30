using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GameLibrary;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using EmpireCraft.Scripts.UI.Shell;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Windows;

// 封地窗口(2026-12-13 照 Tasks/ui-mockups/full/d07)：西方叫伯爵领、周制叫采邑(见 WesternTitles 封地一节)。
//   · 封地：地图(这位城主手里的几城描金) | 爵级(从封地往上四层，点开对应窗口) → 封况(岁产、私兵、王权、听命、私战) | 沿革 | 宣称(转正与失效两条进度)；
//   · 历任：整份领主沿革。规矩收进宣称卡的悬停
public class FiefWindow : ShellWindow<FiefWindow>, IShellRealm
{
    private const string FiefPage = "fief", PastPage = "past";
    private static long _pending = -1L;

    private long _cityId = -1L;
    private string _page = FiefPage;

    private City Town => _cityId >= 0L && World.world?.cities?.get(_cityId) is { data: not null } city && !city.isRekt() ? city : null;

    public Kingdom ShellRealm => Alive(Town?.kingdom) ? Town.kingdom : null;

    public static void Open(City city)
    {
        if (city?.data == null || city.isRekt()) return;
        _pending = city.getID();
        ScrollWindow.showWindow(nameof(FiefWindow));
    }

    protected override void OnOpen()
    {
        _cityId = (World.world.cities.get(_pending) ?? SelectedMetas.selected_city)?.getID() ?? -1L;
        _page = FiefPage;
        RealmMiniMap.Invalidate();
        ClaimTargetMap.ForgetViews();
    }

    private void Turn(string page)
    {
        _page = page;
        Refresh();
    }

    private static bool IsFief(City city) => city != null && WesternTitles.KindOf(city) != WesternTitles.FiefKind.None;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static string L(string key) => LM.Get(key);

    private static bool Caiyi(City city) => WesternTitles.KindOf(city) == WesternTitles.FiefKind.Caiyi;

    // 四层的叫法：西方 伯爵领/公爵领/王国/帝国，周制 采邑/封国/王土/天子
    private static string LayerName(City city, int level) => L(Caiyi(city)
        ? level switch { 0 => "fief_caiyi", 1 => "fief_fengguo", 2 => "fief_wangtu", _ => "fief_tianzi" }
        : level switch { 0 => "fief_county", 1 => "fief_duchy", 2 => "fief_kingdom", _ => "fief_empire" });

    private static string Years(int years) => string.Format(L("fief_years"), Math.Max(0, years));

    private static Color32 Hue(string hex) => ColorUtility.TryParseHtmlString(hex, out Color color) ? (Color32)color : ShellColors.Text;

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        City city = Town;
        if (!IsFief(city))
        {
            Shell.DrawRail(new RealmShell.RailHead
            {
                Centered = true, Icon = ShellArt.Icon("token"), Nation = ShellArt.Nation(ShellRealm), Name = city?.GetCityName() ?? L("FiefWindow Title"), Line = L("fief_none")
            }, FiefPage, Array.Empty<RailNavItem>());
            return;
        }
        Kingdom kingdom = ShellRealm, lord = WesternTitles.LordOf(city);
        PersonView leader = city.LeaderPerson();
        string culture = CultureService.GetMainCulture(city, false);
        var foot = new List<(Sprite, string, UnityAction, string)>();
        if (kingdom != null)
            foot.Add((KingdomFlagSystem.FlagPicture(kingdom) ?? KingdomFlagSystem.BadgePicture(kingdom), kingdom.GetKingdomName(),
                () => KingdomOverviewWindow.Open(kingdom), L("fief_owner")));
        // 被夺的：旧领主也列在底下
        if (Alive(lord) && lord != kingdom)
            foot.Add((KingdomFlagSystem.FlagPicture(lord) ?? KingdomFlagSystem.BadgePicture(lord), lord.GetKingdomName(),
                () => KingdomOverviewWindow.Open(lord), L("fief_lord")));
        int history = city.GetOrCreate().county_history?.Count ?? 0;
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Portrait = true, Person = leader, Nation = ShellArt.Nation(kingdom), Vacant = !leader.Alive,
            Name = city.GetCityName() + LayerName(city, 0), Line = leader.Alive ? leader.Name : L("office_vacant"),
            Title = city.GetCityName() + LayerName(city, 0), Facts = CultureService.IsValidCulture(culture) ? culture.GetCultureTranslate() : L("label_none"),
            Open = leader.Alive ? () => ShellPeople.Open(leader) : null, Foot = foot
        }, _page, new[]
        {
            new RailNavItem { Id = FiefPage, Label = L("fief_tab"), Icon = ShellArt.Icon("token"), Open = () => Turn(FiefPage) },
            new RailNavItem
            {
                Id = PastPage, Label = L("fief_history"), Icon = ShellArt.Icon("tablet"), Count = history > 0 ? history.ToString() : null, Open = () => Turn(PastPage)
            },
            new RailNavItem { Id = "city", Label = L("fiefw_city"), Icon = ShellArt.Icon("city"), Leaves = true, Open = () => CityOverviewWindow.Open(city) }
        });
    }

    // ───────── 页面 ─────────
    protected override void DrawPage(Pane page)
    {
        City city = Town;
        if (!IsFief(city))
        {
            page.Empty("token", L("fief_none"));
            page.Text(L("fief_none_hint"), 200f, page.H / 2f + 46f, page.W - 400f, 60f, ShellColors.Muted, 14f, TextAnchor.UpperCenter, true);
            return;
        }
        City seat = RoyalPower.SeatOf(city) ?? city;
        List<City> holdings = RoyalPower.Holdings(seat);
        if (!holdings.Contains(city)) holdings.Add(city);
        float top = RealmShell.Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("city", string.Format(L("fiefw_holdings_value"), holdings.Count), ShellColors.Text, L("fiefw_holdings")),
            ("people", UIHelper.ShortCount(holdings.Sum(each => (double)each.getPopulationPeople())), ShellColors.Text, L("cityw_population")));
        if (_page == PastPage)
        {
            DrawHistory(page.WholeCard(0f, top, 998f, 722f - top, L("fief_history"), "tablet"), city, 44f, 16f);
            return;
        }
        DrawMap(page.WholeCard(0f, top, 586f, 456f, LayerName(city, 0), "title"), city, holdings);
        DrawLadder(page.WholeCard(598f, top, 400f, 456f, L("fief_ladder"), "flag"), city);
        float low = top + 468f, tall = 722f - low;
        DrawState(page.WholeCard(0f, low, 420f, tall, L("fiefw_state"), "wheat"), city, seat);
        DrawHistory(page.WholeCard(432f, low, 278f, tall, L("fief_history"), "tablet"), city, 40f, 14f);
        DrawClaim(page.WholeCard(722f, low, 276f, tall, L("fief_claim"), "edict", null, true), city);
    }

    // 这位城主手里的几城描金，同国的提亮，别国压暗；点别的封地就看它，点不是封地的城开城市窗口
    private void DrawMap(Pane card, City city, List<City> holdings)
    {
        Kingdom realm = city.kingdom;
        var own = new HashSet<City>(holdings);
        Color32 gold = ShellColors.Shade(ShellColors.Gold, 0.72f);
        ShellMap.Cities(card, 11f, 45f, 564f, 402f, "fief", new[] { realm }, L("mini_map_zoom_hint"),
            each => own.Contains(each) ? gold : each.kingdom == realm ? ShellMap.Tone(realm, true) : ShellColors.Shade(ShellMap.Tone(each.kingdom, false), 0.75f),
            each => own.Contains(each) ? (object)"own" : each.kingdom, own.Contains, each => own.Contains(each) ? ShellArt.Icon("city") : null,
            each => WesternTitles.LordOf(each) is { } lord && Alive(lord) ? $"{each.GetCityName()} · {L("fief_lord")} {lord.GetKingdomName()}" : each.GetCityName(), each =>
            {
                if (!IsFief(each))
                {
                    CityOverviewWindow.Open(each);
                    return;
                }
                _cityId = each.getID();
                Refresh();
            });
    }

    // 往上：天子/帝国 → 王土/王国 → 封国/公爵领 → 本城；各层眼下的持有者，点一层打开对应窗口
    private static void DrawLadder(Pane card, City city)
    {
        var layers = new List<(Kingdom holder, string name, string value, UnityAction open)>();
        Empire empire = city.kingdom.GetEmpire();
        if (empire != null && !empire.isRekt() && Alive(empire.CoreKingdom) && (Caiyi(city) || !WesternTitles.StyledAsKingdom(empire)))
        {
            Kingdom core = empire.CoreKingdom;
            string value = empire.GetEmpireFullName();
            if (!Caiyi(city)) value += " · " + L(PapacySystem.IsCrowned(empire) ? "fief_crowned" : "fief_uncrowned");
            layers.Add((core, LayerName(city, 3), value, () => KingdomOverviewWindow.Open(core)));
        }
        EmpireCore empireCore = city.GetEmpireCore();
        if (empireCore != null)
        {
            Empire legit = EmpireCoreManager.GetLegitimateEmpire(empireCore);
            bool held = legit != null && !legit.isRekt();
            layers.Add((held ? legit.CoreKingdom : null, LayerName(city, 2),
                $"{RealmNamingSystem.CoreName(empireCore)} · {(held ? legit.GetEmpireFullName() : L("fief_vacant"))}", () =>
                {
                    EmpireCraftMetaTypeLibrary.selected_empireCore = empireCore;
                    ScrollWindow.showWindow(nameof(EmpireCoreWindow));
                }));
        }
        KingdomTitle title = city.GetTitle();
        if (title?.data != null && !title.isRekt())
        {
            Kingdom holder = title.main_kingdom;
            layers.Add((holder, LayerName(city, 1), $"{title.data.name} · {(Alive(holder) ? holder.GetKingdomName() : L("fief_vacant"))}", () =>
            {
                EmpireCraftMetaTypeLibrary.selected_kingdomTitle = title;
                ScrollWindow.showWindow(nameof(KingdomTitleWindow));
            }));
        }
        Kingdom owner = city.kingdom;
        layers.Add((owner, LayerName(city, 0), $"{city.GetCityName()} · {owner.GetKingdomName()}", () => KingdomOverviewWindow.Open(owner)));

        const float tall = 68f, gap = 40f;
        float at = 45f + Mathf.Max(0f, (402f - layers.Count * tall - (layers.Count - 1) * gap) / 2f);
        for (int i = 0; i < layers.Count; i++)
        {
            (Kingdom holder, string name, string value, UnityAction open) = layers[i];
            bool last = i == layers.Count - 1;
            Pane box = card.Cell(30f, at, 340f, tall, last);
            if (Alive(holder)) box.Flag(holder, 10f, 14f, 56f);
            else box.Icon("title", 18f, 14f, 40f, true);
            box.Text(name, 78f, 10f, 254f, 22f, last ? ShellColors.Gold : ShellColors.Muted, 15f);
            box.Text(value, 78f, 33f, 254f, 24f);
            box.Hit(0f, 0f, 340f, tall, open, name, value);
            if (!last) card.Text("▼", 30f, at + tall, 340f, gap, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
            at += tall + gap;
        }
    }

    // 封况：岁产、私兵、王权、归了领主(被占)几年、听命于谁、跟谁私战
    private static void DrawState(Pane card, City city, City seat)
    {
        const float wide = (398f - 8f) / 2f, step = 53f;
        void Stat(int index, string icon, string label, string value, Color32? color = null, string tip = null, UnityAction open = null) =>
            card.Stat(11f + index % 2 * (wide + 8f), 45f + index / 2 * step, wide, step - 6f, icon, label, value, color, tip, open);
        CityPopulationData data = CityPopulationSystem.AbstractPopulationEnabled ? CityPopulationSystem.Get(city) : null;
        Stat(0, "ingots", L("cityw_income"), data == null ? "-" : MoneyDisplay.Format(data.last_income), ShellColors.Gold, L("city_pop_income"));
        int troops = RoyalPower.PrivateTroops(city);
        Stat(1, "helmet", L("fief_private"), troops.ToString(), troops > 0 ? ShellColors.Orange : ShellColors.Green, FiefMap.PrivateText(city));
        (string power, string hex) = RoyalPower.Text(city.kingdom);
        Stat(2, "crown", L("royal_power"), power ?? "-", power == null ? ShellColors.Muted : Hue(hex));
        Kingdom lord = WesternTitles.LordOf(city);
        bool lost = lord != null && lord != city.kingdom;
        Stat(3, "calendar", L(lost ? "fief_occupied" : "fiefw_now"), Years((int)WesternTitles.OwnerYears(city)), lost ? ShellColors.Red : ShellColors.Text);
        bool under = seat != null && seat != city;
        (string service, string serviceHex) = FeudalService.Text(city);
        // 国王征召时看服役，平时看听命于谁
        if (service != null && !under) Stat(4, "chain", L("fief_service"), service, Hue(serviceHex), L("fief_service_tip"));
        else Stat(4, "chain", L("fiefw_under"), under ? seat.GetCityName() : L("fiefw_self"), under ? ShellColors.Red : ShellColors.Text, L("fief_over"),
            under ? () => Open(seat) : null);
        City foe = FiefFeud.Opponent(city);
        // 没在私战时，这一格看农奴
        (string serfs, string serfHex) = SerfdomSystem.Text(city);
        if (foe == null && serfs != null) Stat(5, "chain", L("serf_label"), serfs, Hue(serfHex), L("serf_tip"));
        else Stat(5, "swords", L("fief_feud"), foe?.GetCityName() ?? L("fiefw_peace"), foe != null ? ShellColors.Red : ShellColors.Green, null,
            foe != null ? () => Open(foe) : null);
    }

    // 宣称：领主、现主人；被夺且旧领主还有宣称时两条进度。规矩在悬停里
    private static void DrawClaim(Pane card, City city)
    {
        const float wide = 254f;
        Kingdom lord = WesternTitles.LordOf(city), owner = city.kingdom;
        float left = WesternTitles.ClaimYearsLeft(city);
        bool lost = lord != null && lord != owner;
        string rules = string.Format(L("fief_rules_text"), WesternTitles.LordYears, WesternTitles.ClaimYears);
        card.Line(11f, 45f, wide, "token", L("fief_lord"), Alive(lord) ? lord.GetKingdomName() : L("fief_vacant"), ShellColors.Gold, rules,
            Alive(lord) ? () => KingdomOverviewWindow.Open(lord) : null);
        card.Line(11f, 77f, wide, "flag", L("fief_owner"), owner.GetKingdomName(), lost ? ShellColors.Red : ShellColors.Text, rules,
            () => KingdomOverviewWindow.Open(owner));
        if (left < 0f || lord == null)
        {
            card.Line(11f, 109f, wide, "edict", L("fief_claim"), L("fief_no_claim"), ShellColors.Green, rules);
            return;
        }
        string lordName = lord.GetKingdomName(), ownerName = owner.GetKingdomName();
        string note = string.Format(L("fief_claim_head"), lordName) + "\n" + string.Format(L("fief_claim_note"), ownerName, WesternTitles.LordYears, lordName);
        float held = WesternTitles.OwnerYears(city), gone = WesternTitles.ClaimYears - left;
        card.Meter(11f, 115f, wide, "seal", string.Format(L("fief_bar_settle"), ownerName), held / WesternTitles.LordYears, ShellColors.Red,
            $"{held:0}/{WesternTitles.LordYears}", 92f, 56f, note);
        card.Meter(11f, 149f, wide, "broken_chain", L("fief_bar_expire"), gone / WesternTitles.ClaimYears, ShellColors.Orange,
            $"{gone:0}/{WesternTitles.ClaimYears}", 92f, 56f, note);
    }

    private static void DrawHistory(Pane card, City city, float step, float size)
    {
        List<FiefEvent> history = city.GetOrCreate().county_history;
        if (history == null || history.Count == 0)
        {
            card.Empty("tablet", L("label_none"));
            return;
        }
        Pane list = card.Scroll(11f, 45f, card.W - 22f, card.H - 54f, history.Count * step, "fief_history" + step);
        for (int i = 0; i < history.Count; i++)
        {
            FiefEvent entry = history[i];
            int years = Date.getYearsSince(entry.at);
            string when = years <= 0 ? L("court_log_this_year") : string.Format(L("court_log_years_ago"), years);
            string text = entry.kind switch
            {
                WesternTitles.EventTaken => string.Format(L("fief_ev_taken"), entry.who, entry.from),
                WesternTitles.EventRegained => string.Format(L("fief_ev_regained"), entry.who),
                WesternTitles.EventAbolished => string.Format(L("fief_ev_abolished"), entry.who),
                _ => string.Format(L("fief_ev_lord"), entry.who)
            };
            (string icon, Color32 color) = entry.kind switch
            {
                WesternTitles.EventTaken => ("swords", ShellColors.Red),
                WesternTitles.EventAbolished => ("broken_chain", ShellColors.Muted),
                _ => ("token", ShellColors.Text)
            };
            Pane row = list.Cell(0f, i * step, list.W, step - 5f);
            row.Icon(icon, 6f, (step - 5f - 24f) / 2f, 24f);
            row.Text(text, 37f, 0f, list.W - 37f - 68f, step - 5f, color, size);
            row.Text(when, list.W - 66f, 0f, 60f, step - 5f, ShellColors.Muted, 13f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, list.W, step - 5f, null, when, text);
        }
    }
}
