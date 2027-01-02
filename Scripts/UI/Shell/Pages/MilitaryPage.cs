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
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using UnityEngine;
using UnityEngine.Events;

namespace EmpireCraft.Scripts.UI.Shell.Pages;

// 军事(见 CorpsSystem、FrontSystem、NavySystem)：帝国(算上成员国)、王国共用一页。
//   · 军团：左上布防图(各军兵种图标、交战处刀剑)，右上选中的军(统领、读数、换将换装合并解散定位整编)，底下各军一格；
//   · 战线：左边在打的、在结算的各场战争与各处交战，右边选中的一仗拆开看(见 MilitaryPage.Battle)；
//   · 都督：各都督区、都督诸军的任免(见 MilitaryPage.Command)；
//   · 水师：海图、选中的舰队(调遣、移港、并舰、分舰)、新建舰队(见 MilitaryPage.Navy)；
//   · 纪事：军团大事
public sealed partial class MilitaryPage
{
    private enum Tab { Corps, Fronts, Command, Navy, Log }
    private enum Side { Corps, General, Raise, Send }

    private const int Columns = 3, PerPage = 6, Seats = 5, MostCandidates = 40;
    // 调兵时布防图横着看多少格地：城的图标与名字都摆得开
    private const int DispatchSpan = 220;

    private readonly Action _redraw;
    private List<Kingdom> _realms = new();
    private Kingdom _core;
    private Tab _tab;
    private Side _side;
    // 调兵：点了「调兵」等着在布防图上点一座城(见 CorpsDirectOrders)
    private bool _dispatch;
    private int _page;
    private long _corps = -1L, _battle = -1L;
    // 从地图点进来的军与城：同一批只定位一回，之后随人点
    private HashSet<long> _focusCorps;
    private long _focusCity = -1L;

    public MilitaryPage(Action redraw) => _redraw = redraw;

    public void Reset()
    {
        _tab = Tab.Corps;
        _side = Side.Corps;
        _page = 0;
        _corps = _battle = -1L;
        _focusCorps = null;
        _focusCity = -1L;
        ResetNavy();
        ResetCommand();
    }

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();
    private static Kingdom KingdomOf(long id) => World.world.kingdoms.get(id) is { } kingdom && Alive(kingdom) ? kingdom : null;
    private static City CityOf(long id) => id >= 0 && World.world.cities.get(id) is { data: not null } city && !city.isRekt() ? city : null;
    private bool Ours(Kingdom kingdom) => kingdom != null && _realms.Contains(kingdom);

    private static string TextOf(string key, params object[] parts) => string.Format(LM.Get(key), parts);

    private static Sprite ArmIcon(CorpsData corps)
    {
        Sprite sprite = SpriteTextureLoader.getSprite(CorpsArmSystem.IconPath(CorpsArmSystem.Of(corps)));
        return sprite != null ? sprite : ShellArt.Icon("military");
    }

    private static Color32 OrgColor(float org) => org < 30f ? ShellColors.Red : org < 60f ? ShellColors.Orange : ShellColors.Green;

    private static Color32 TaskColor(string task) => task switch
    {
        "attack" => ShellColors.Orange,
        "defend" => ShellColors.Cyan,
        "march" => ShellColors.Gold,
        "retreat" => ShellColors.Red,
        _ => ShellColors.Muted
    };

    // 奉军令固守、攻打的另标(见 CorpsCommandSystem)
    private static string TaskText(CorpsData corps, bool sector)
    {
        string text = LM.Get("corps_task_" + corps.task);
        if (CorpsCommandSystem.Ordered(KingdomOf(corps.kingdom_id), corps) || CorpsDirectOrders.Has(corps)) text = LM.Get("corps_task_ordered") + text;
        return sector && CityOf(corps.sector_city_id) is City city ? text + " · " + city.GetCityName() : text;
    }

    public void Draw(RealmShell shell, Kingdom core, IEnumerable<Kingdom> realms, HashSet<long> focusCorps = null, long focusCity = -1L)
    {
        _core = core;
        _realms = realms.Where(Alive).OrderBy(kingdom => kingdom == core ? 0 : 1).ToList();
        Pane page = shell.OpenPage();
        if (!CorpsSystem.Enabled)
        {
            Pane card = page.Card(0f, 0f, page.W, page.H, LM.Get("corps_kpi_count"), "military");
            card.Empty("military", LM.Get("mil_none"));
            card.Text(LM.Get("corps_disabled_hint"), card.W / 2f - 260f, card.H / 2f + 50f, 520f, 60f, ShellColors.Muted, 14f, TextAnchor.UpperCenter, true);
            return;
        }
        List<(Kingdom kingdom, CorpsData corps)> all = _realms.SelectMany(kingdom => CorpsSystem.Of(kingdom).OrderBy(corps => corps.militia)
            .ThenBy(corps => corps.serial).Select(corps => (kingdom, corps))).ToList();
        List<FrontSystem.BattleView> battles = FrontSystem.Battles.Values.Where(battle => CityOf(battle.city_id) != null &&
            _realms.Any(kingdom => kingdom.id == battle.attacker_id || kingdom.id == battle.defender_id))
            .OrderByDescending(battle => battle.attack + battle.defend).ToList();
        Aim(focusCorps, focusCity, all, battles);

        float strength = all.Sum(entry => entry.corps.strength), full = all.Sum(entry => entry.corps.full);
        long pay = _realms.Sum(kingdom => CorpsSystem.MonthlyBill(kingdom));
        float org = all.Count == 0 ? 0f : all.Average(entry => entry.corps.org);
        (string, bool, UnityAction) Chip(Tab tab, string key, int count) =>
            (LM.Get(key) + (count > 0 ? " " + count : ""), _tab == tab, () => Show(tab));
        if (_tab == Tab.Command && !HasCommand) _tab = Tab.Corps;
        var tabs = new List<(string, bool, UnityAction)> { Chip(Tab.Corps, "corps_kpi_count", all.Count), Chip(Tab.Fronts, "corps_front_title", battles.Count) };
        // 都督：设得了都督的帝国中央才有(见 MilitaryPage.Command)
        if (HasCommand) tabs.Add(Chip(Tab.Command, "command_tab", CommandCount));
        tabs.Add(Chip(Tab.Navy, "navy_card_title", 0));
        tabs.Add(Chip(Tab.Log, "corps_log_title", 0));
        float top = RealmShell.Head(page, tabs.ToArray(),
            _tab == Tab.Navy ? NavyFacts() : Captives(new (string, string, Color32, string)[]
            {
                ("helmet", CorpsSystem.ShortStrength(strength), ShellColors.Text,
                    LM.Get("corps_kpi_strength") + " " + CorpsSystem.ShortStrength(strength) + " / " + CorpsSystem.ShortStrength(full)),
                ("sun", Mathf.RoundToInt(org).ToString(), OrgColor(org), LM.Get("corps_kpi_org")),
                ("swords", battles.Count.ToString(), battles.Count > 0 ? ShellColors.Red : ShellColors.Muted, LM.Get("corps_kpi_battles")),
                ("cash_coins", MoneyDisplay.Format(pay), ShellColors.Orange, LM.Get("corps_kpi_pay") + " " + MoneyDisplay.Format(pay * 12L))
            }));
        switch (_tab)
        {
            case Tab.Fronts: DrawFronts(page, top, battles); break;
            case Tab.Command: DrawCommand(page, top); break;
            case Tab.Navy: DrawNavy(page, top); break;
            case Tab.Log: DrawLog(page, top); break;
            default: DrawCorps(page, top, all, battles); break;
        }
    }

    // 关着降兵的多一格(见 CorpsSystem.Prisoners)，悬停看是谁家的、怎么处置
    private (string, string, Color32, string)[] Captives((string, string, Color32, string)[] facts)
    {
        float held = _realms.Sum(CorpsSystem.Prisoners);
        return held < 1f ? facts : facts.Append(("chain", CorpsSystem.ShortStrength(held), ShellColors.Muted,
            LM.Get("mil_prisoners") + "\n" + string.Join("\n", _realms.SelectMany(CorpsSystem.PrisonerLines).Take(8)))).ToArray();
    }

    private void Show(Tab tab)
    {
        _tab = tab;
        _redraw();
    }

    private void Aim(HashSet<long> focusCorps, long focusCity, List<(Kingdom kingdom, CorpsData corps)> all, List<FrontSystem.BattleView> battles)
    {
        if (ReferenceEquals(focusCorps, _focusCorps) && focusCity == _focusCity) return;
        _focusCorps = focusCorps;
        _focusCity = focusCity;
        int at = focusCorps is { Count: > 0 } ? all.FindIndex(entry => focusCorps.Contains(entry.corps.id)) : -1;
        if (focusCity >= 0) _battle = focusCity;
        if (at >= 0)
        {
            _tab = Tab.Corps;
            _side = Side.Corps;
            _corps = all[at].corps.id;
            _page = at / PerPage;
        }
        else if (focusCity >= 0 && battles.Any(battle => battle.city_id == focusCity)) _tab = Tab.Fronts;
    }

    private void Pick(CorpsData corps)
    {
        _corps = corps.id;
        _side = Side.Corps;
        _dispatch = false;
        _redraw();
    }

    private void Turn(Side side)
    {
        _side = _side == side ? Side.Corps : side;
        _dispatch = false;
        _redraw();
    }

    private static void OpenCity(City city)
    {
        if (city?.data == null || city.isRekt()) return;
        SelectedMetas.selected_city = city;
        ScrollWindow.showWindow("city");
    }

    // ───────── 军团 ─────────
    private void DrawCorps(Pane page, float top, List<(Kingdom kingdom, CorpsData corps)> all, List<FrontSystem.BattleView> battles)
    {
        const float upper = 408f, left = 626f;
        // 选中的：点过的那一支，没点过是最强的
        (Kingdom kingdom, CorpsData corps) chosen = all.FirstOrDefault(entry => entry.corps.id == _corps);
        if (chosen.corps == null && all.Count > 0) chosen = all.OrderByDescending(entry => entry.corps.strength).First();
        _corps = chosen.corps?.id ?? -1L;

        DrawDeployment(page.Card(0f, top, left, upper, LM.Get("mil_deployment"), "title", all.Count.ToString()), all, battles);
        float x = left + 8f, width = page.W - x;
        if (_side == Side.Raise) DrawRaise(page, x, top, width, upper);
        else if (_side == Side.Send) DrawSend(page, x, top, width, upper);
        else if (chosen.corps == null) page.Card(x, top, width, upper, LM.Get("corps_kpi_count"), "military").Empty("military", LM.Get("mil_none"));
        else if (_side == Side.General) DrawCandidates(page, x, top, width, upper, chosen.kingdom, chosen.corps);
        else DrawChosen(page, x, top, width, upper, chosen.kingdom, chosen.corps);

        float y = top + upper + 8f;
        Pane card = page.Card(0f, y, page.W, page.H - y, LM.Get("corps_kpi_count"), "military");
        int pages = Mathf.Max(1, Mathf.CeilToInt(all.Count / (float)PerPage));
        _page = Mathf.Clamp(_page, 0, pages - 1);
        // 标题行右边：组建新军(花钱征兵)、增派军队(当场成军)、翻页
        float right = page.W - 11f;
        right -= page.Pager(right, y + 7f, _page, pages, turn =>
        {
            _page = turn;
            _redraw();
        });
        if (pages > 1) right -= 10f;
        const float wide = 52f;
        if (_realms.Any(kingdom => CorpsSystem.ManualSeats(kingdom, 1).Count > 0))
        {
            page.IconButton("seal", right - wide, y + 5f, wide, 30f, () => Turn(Side.Send), LM.Get("mil_send_title"), LM.Get("mil_send_open_tip"), "+", lit: _side == Side.Send);
            page.IconButton("banners", right - 2f * wide - 6f, y + 5f, wide, 30f, () => Turn(Side.Raise), LM.Get("corps_manual_title"), LM.Get("mil_raise_open_tip"), "+",
                lit: _side == Side.Raise);
        }
        if (all.Count == 0)
        {
            card.Empty("military", LM.Get("mil_none"));
            card.Hit(0f, 0f, card.W, card.H, null, LM.Get("corps_kpi_count"), LM.Get("corps_none"));
            return;
        }
        float cell = (card.W - 8f * (Columns - 1)) / Columns, tall = (card.H - 8f) / 2f;
        for (int i = 0; i < PerPage && _page * PerPage + i < all.Count; i++)
        {
            (Kingdom kingdom, CorpsData corps) = all[_page * PerPage + i];
            DrawTile(card, i % Columns * (cell + 8f), i / Columns * (tall + 8f), cell, tall, kingdom, corps);
        }
    }

    private void DrawTile(Pane card, float x, float y, float width, float height, Kingdom kingdom, CorpsData corps)
    {
        bool on = corps.id == _corps;
        Pane cell = card.Cell(x, y, width, height, on);
        PersonView general = CorpsSystem.GeneralView(corps);
        cell.Avatar(general, 8f, (height - 60f) / 2f, 60f, ShellPeople.Faction(general, kingdom.GetEmpire()), null, kingdom);
        const float left = 78f;
        float room = width - left - 10f, at = Mathf.Max(6f, (height - 84f) / 2f);
        string task = TaskText(corps, false);
        float taskWidth = Pane.TextWidth(task, 14f) + 4f;
        cell.Text(CorpsSystem.Name(corps), left, at, room - taskWidth - 4f, 24f, corps.pocket_months > 0 ? ShellColors.Red : ShellColors.Gold);
        cell.Text(task, width - 10f - taskWidth, at, taskWidth, 24f, TaskColor(corps.task), 14f, TextAnchor.MiddleRight);
        cell.Picture(ArmIcon(corps), left, at + 25f, 22f, 22f);
        cell.Text(CorpsSystem.HasGeneral(corps) ? CorpsSystem.GeneralName(corps) : CorpsArmSystem.Name(CorpsArmSystem.Of(corps)), left + 27f, at + 25f,
            room - 27f - 74f, 22f, ShellColors.Text, 14f);
        cell.Text(CorpsSystem.ShortStrength(corps.strength), width - 84f, at + 25f, 74f, 22f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
        cell.Bar(left, at + 53f, room, 10f, (corps.full <= 0f ? 0f : corps.strength / corps.full, ShellArt.Nation(kingdom)));
        cell.Bar(left, at + 69f, room, 8f, (corps.org / 100f, OrgColor(corps.org)));
        cell.Hit(0f, 0f, width, height, () => Pick(corps), CorpsSystem.Name(corps), Brief(kingdom, corps));
    }

    private static string Brief(Kingdom kingdom, CorpsData corps) => string.Join("\n", new[]
    {
        kingdom.GetKingdomName() + " · " + (CorpsSystem.Home(corps)?.GetCityName() ?? LM.Get("label_none")),
        LM.Get("corps_col_strength") + " " + CorpsSystem.ShortStrength(corps.strength) + " / " + CorpsSystem.ShortStrength(corps.full),
        LM.Get("corps_col_org") + " " + Mathf.RoundToInt(corps.org),
        LM.Get("corps_col_arm") + " " + CorpsArmSystem.Name(CorpsArmSystem.Of(corps)),
        LM.Get("corps_col_task") + " " + TaskText(corps, true),
        corps.pocket_months > 0 ? TextOf("corps_tip_pocket_format", corps.pocket_months).ColorString("#E8584F") : null
    }.Where(line => line != null));

    // 布防图：各国的地按国旗色，交战的敌国压成暗红，其余归成一片灰；各军插兵种图标，交战处插刀剑。
    // 等着点城(调兵)时只看这支军四周，别的军与国旗都收起来：大国几十支军、几十面旗全压在城上，全境四百多座城只露得出三四十个城名
    // (用户 2026-12-21 "军团的界面里面我想操作军团但是却不显示城市")
    private void DrawDeployment(Pane card, List<(Kingdom kingdom, CorpsData corps)> all, List<FrontSystem.BattleView> battles)
    {
        (Kingdom kingdom, CorpsData corps) chosen = all.FirstOrDefault(entry => entry.corps.id == _corps);
        // 正等着点城：军与交战处不接点，点到的是底下的城
        bool dispatching = _dispatch && chosen.corps != null;
        Vector2? near = null;
        var marks = new List<WarMap.Mark>();
        foreach ((Kingdom _, CorpsData corps) in all.OrderBy(entry => entry.corps.id == _corps ? 1 : 0))
        {
            if (dispatching && corps != chosen.corps || !WarMap.TryTile(CorpsSystem.Zone(corps), out Vector2 at) && !WarMap.TryTile(CorpsSystem.Home(corps), out at)) continue;
            if (dispatching) near = at;
            CorpsData pick = corps;
            marks.Add(new WarMap.Mark
            {
                Tile = at, Picture = ArmIcon(corps), Size = corps.id == _corps && !dispatching ? 40f : 26f, Action = dispatching ? null : () => Pick(pick),
                Text = dispatching ? null : CorpsSystem.Name(corps) + " · " + CorpsSystem.ShortStrength(corps.strength) + " · " + TaskText(corps, true)
            });
        }
        foreach (FrontSystem.BattleView battle in battles)
        {
            City city = CityOf(battle.city_id);
            if (!WarMap.TryTile(CorpsSystem.ZoneById(battle.zone_id), out Vector2 at) && !WarMap.TryTile(city, out at)) continue;
            long id = battle.city_id;
            marks.Add(new WarMap.Mark
            {
                Tile = at, Picture = ShellArt.Icon("swords"), Size = 30f, Text = dispatching ? null : city.GetCityName() + " · " + Versus(battle), Action = dispatching ? null : () =>
                {
                    _battle = id;
                    Show(Tab.Fronts);
                }
            });
        }
        // 选中的军奉着手令：在要去的城上插一面令旗
        City goal = chosen.corps == null ? null : CorpsDirectOrders.Target(chosen.kingdom, chosen.corps);
        if (goal != null && WarMap.TryTile(goal, out Vector2 flag))
            marks.Add(new WarMap.Mark { Tile = flag, Picture = ShellArt.Icon("edict"), Size = 30f, Text = TextOf("mil_dispatch_mark", CorpsSystem.Name(chosen.corps), goal.GetCityName()) });
        string season = WarWeather.SeasonLine();
        WarMap.Draw(card, 0f, 0f, card.W, card.H, dispatching ? DispatchView(chosen.corps) : "military", new WarMap.Look
        {
            Focus = _realms, Near = near, Span = DispatchSpan, Flags = dispatching ? new List<Kingdom>() : _realms, MoreFlags = dispatching ? 0 : 5, Marks = marks,
            Legend = dispatching ? TextOf("mil_dispatch_hint", CorpsSystem.Name(chosen.corps)) : season == null ? "" : TextOf("corps_season_line", season),
            PickCity = dispatching ? city => Dispatch(chosen.kingdom, chosen.corps, city) : null,
            Tone = kingdom => Ours(kingdom) ? ShellMap.Tone(kingdom, kingdom == _core) : Foe(kingdom) ? ShellColors.Shade(ShellColors.Against, 0.62f) : (Color32?)null,
            CityLines = dispatching, KeyTown = city => city == goal || Ours(city.kingdom) && city.kingdom.capital == city,
            // 等着点城时只标这支军去得了的：自家的、交战敌国的(帝国的仗成员国的军也算，见 FrontSystem.Hostile)
            Town = city => city.kingdom == null ? null
                : (dispatching ? FrontSystem.Hostile(chosen.kingdom, city.kingdom) : Foe(city.kingdom)) ? ShellColors.Orange
                : (dispatching ? CorpsDirectOrders.Ours(chosen.kingdom, city.kingdom) : Ours(city.kingdom)) ? ShellColors.Cream : (Color32?)null,
            Ring = Ours, Tell = (kingdom, city) => kingdom.GetKingdomName() + (city == null ? "" : " · " + city.GetCityName())
        });
    }

    private static string DispatchView(CorpsData corps) => "military_dispatch:" + corps.id;

    private bool Foe(Kingdom kingdom) => _realms.Any(realm => FrontSystem.Hostile(realm, kingdom));

    private static string Versus(FrontSystem.BattleView battle) =>
        CorpsSystem.ShortStrength(battle.attack) + " : " + CorpsSystem.ShortStrength(battle.defend) + " · " + Mathf.RoundToInt(battle.ratio * 100f) + "%";

    private void DrawChosen(Pane page, float x, float y, float width, float height, Kingdom kingdom, CorpsData corps)
    {
        // 番号能就地改(原版军队窗口能改军队名，这里是它的去处，见 ArmyWindowRedirectPatch)
        Pane card = page.Card(x, y, width, height, CorpsSystem.Name(corps), "military", TaskText(corps, false), true, text =>
        {
            if (CorpsSystem.Rename(corps, text)) _redraw();
        });
        PersonView general = CorpsSystem.GeneralView(corps);
        bool led = CorpsSystem.HasGeneral(corps);
        card.Avatar(general, 0f, 0f, 84f, ShellPeople.Faction(general, kingdom.GetEmpire()), general.Exists ? () => ShellPeople.Open(general) : null, kingdom);
        float left = 98f, room = card.W - left;
        card.Text(led ? CorpsSystem.GeneralName(corps) : LM.Get("label_none"), left, 0f, room, 24f, led ? ShellColors.Text : ShellColors.Muted, 18f);
        string rank = ShellPeople.Rank(general), peerage = ShellPeople.Peerage(general);
        card.Text(string.IsNullOrEmpty(rank) ? LM.Get("corps_tip_general") : rank, left, 24f, room, 20f, ShellColors.Gold, 14f);
        card.Text(string.IsNullOrEmpty(peerage) ? kingdom.GetKingdomName() : peerage, left, 44f, room, 20f, ShellColors.Muted, 14f);
        card.Picture(ArmIcon(corps), left, 65f, 22f, 22f);
        FormationDef def = FormationSystem.Def(corps.formation);
        card.Text(CorpsArmSystem.Name(CorpsArmSystem.Of(corps)) + (def == null ? "" : " · " + FormationSystem.DisplayName(def)) +
                  (RegularArmy.Is(corps) ? " · " + RegularArmy.GradeName(corps) : ""), left + 27f, 65f, room - 27f, 22f,
            RegularArmy.Is(corps) ? ShellColors.Gold : ShellColors.Text, 14f);
        card.Hit(left, 62f, room, 28f, null, CorpsSystem.Name(corps), FormationTip(kingdom, corps));
        // 统领与这支军相习多深(见 CorpsSystem.Bond)
        if (led) card.Hit(left, 0f, room, 24f, null, LM.Get("corps_tip_bond"), TextOf("corps_tip_bond_format", Mathf.RoundToInt(CorpsSystem.Bond(corps)),
            EditParts.Signed((CorpsSystem.BondFactor(corps) - 1f) * 100f)));
        // 编在大军里的：悬停看主将(见 HostCommand)
        if (HostCommand.Line(corps) is { } marshal) card.Hit(left, 24f, room, 20f, null, LM.Get("corps_tip_marshal"), marshal);

        const float step = 28f;
        DrawReadings(card, 98f, step, kingdom, corps);
        DrawFills(card, 98f + 4f * step, kingdom, corps);
        float at = 98f + 4f * step + 35f;
        City home = CorpsSystem.Home(corps);
        card.IconText("city", home?.GetCityName() ?? LM.Get("label_none"), 0f, at, ShellColors.Text, 15f, 120f);
        card.Hit(0f, at, 156f, 28f, home == null ? null : () => OpenCity(home), LM.Get("corps_col_home"));
        City ordered = CorpsDirectOrders.Target(kingdom, corps);
        if (corps.pocket_months > 0) card.IconText("heat_flag", TextOf("corps_tip_pocket_format", corps.pocket_months), 168f, at, ShellColors.Red, 15f, 130f);
        else if (ordered != null)
        {
            card.IconText("edict", ordered.GetCityName(), 168f, at, ShellColors.Gold, 15f, 130f);
            card.Hit(168f, at, card.W - 168f, 28f, null, LM.Get("mil_dispatch"), TextOf("mil_dispatch_mark", CorpsSystem.Name(corps), ordered.GetCityName()));
        }
        else if (CityOf(corps.sector_city_id) is City sector)
        {
            card.IconText("swords", sector.GetCityName(), 168f, at, TaskColor(corps.task), 15f, 130f);
            card.Hit(168f, at, card.W - 168f, 28f, null, TaskText(corps, true));
        }
        else if (BorderPostSystem.PostOf(corps) is City border)
        {
            // 边镇：常驻哪座边城，统领跋扈的标红
            card.IconText("shield", border.GetCityName(), 168f, at, BorderPostSystem.Refuses(corps) ? ShellColors.Red : ShellColors.Text, 15f, 130f);
            card.Hit(168f, at, card.W - 168f, 28f, () => OpenCity(border), LM.Get("corps_tip_border"), BorderPostSystem.Line(corps));
        }

        // 底下两排：换将、调兵、换装、定位 / 合并、解散、整编、撤令
        const float tall = 34f, gap = 6f;
        float third = (card.W - 3f * gap) / 4f, low = card.H - tall * 2f - gap;
        void Put(int slot, string icon, string text, UnityAction action, bool enabled, string body, bool lit = false) =>
            card.IconButton(icon, slot % 4 * (third + gap), low + slot / 4 * (tall + gap), third, tall, action, text, body, enabled: enabled, lit: lit);
        Put(0, "minister", LM.Get("mil_change_general"), () => Turn(Side.General), true, LM.Get("mil_change_general_tip"));
        // 调兵：先点这里，再在布防图上点一座城；海上的、分遣出去的不接令
        bool movable = !corps.embarked && corps.parent_id < 0 && corps.strength >= 1f;
        Put(1, "flag", LM.Get("mil_dispatch"), () =>
        {
            _dispatch = !_dispatch;
            // 每回调兵都从这支军四周看起；点城之前自己拖开、缩放的不动
            if (_dispatch) ClaimTargetMap.ForgetView(DispatchView(corps));
            _redraw();
        }, movable, LM.Get(movable ? "mil_dispatch_tip" : "mil_dispatch_unavailable"), _dispatch);
        bool refit = CorpsArmSystem.CanRefit(corps);
        Put(2, "sword", LM.Get("corps_refit"), () =>
        {
            if (CorpsArmSystem.Refit(kingdom, corps)) _redraw();
            else Say("mil_failed");
        }, refit, refit ? TextOf("corps_refit_tip", CorpsArmSystem.Name(CorpsArmSystem.UpgradeOf(corps)), MoneyDisplay.Format(CorpsArmSystem.RefitCost(corps)),
            MoneyDisplay.Format(kingdom.GetMoney())) : LM.Get("mil_refit_none"));
        Put(3, "globe", LM.Get("corps_locate"), () =>
        {
            if (!CorpsMapRenderer.Locate(corps)) Say("corps_locate_unavailable");
        }, true, LM.Get("corps_locate_description"));
        CorpsData into = CorpsSystem.MergeTarget(kingdom, corps);
        Put(4, "chain", LM.Get("corps_merge"), () =>
        {
            CorpsData merged = CorpsSystem.MergeManual(kingdom, corps);
            if (merged == null)
            {
                Say("corps_merge_unavailable");
                return;
            }
            WorldTip.showNow(TextOf("corps_merged_into", CorpsSystem.Name(merged)), false, "top", 3f);
            _corps = merged.id;
            _redraw();
        }, into != null, into == null ? LM.Get("corps_merge_unavailable") : TextOf("corps_merge_tip", CorpsSystem.Name(into)));
        bool idle = corps.manual && corps.task is not ("attack" or "defend");
        Put(5, "whiteflag", LM.Get("corps_manual_disband"), () =>
        {
            if (CorpsSystem.DisbandManual(kingdom, corps)) _redraw();
            else Say("mil_failed");
        }, idle, LM.Get(!corps.manual ? "mil_disband_standing" : idle ? "mil_disband_tip" : "mil_disband_fighting"));
        bool reorganize = FormationSystem.ReorganizeCandidates(kingdom).Contains(corps);
        // 奉着手令的军可以定打法，点一下换一种；没有手令时这一格是整编
        if (ordered != null) Put(6, "swords", TacticName(CorpsTactics.Of(corps)), () =>
        {
            CorpsTactics.Set(corps, NextTactic(CorpsTactics.Of(corps)));
            _redraw();
        }, true, TacticTip(corps), CorpsTactics.Of(corps) != null);
        else Put(6, "banners", LM.Get("corps_reorganize_title"), () =>
        {
            if (FormationSystem.Reorganize(kingdom, corps, FormationSystem.Fubo)) _redraw();
            else Say("mil_failed");
        }, reorganize, reorganize
            ? TextOf("corps_reorganize_button", CorpsSystem.Name(corps), FormationSystem.DisplayName(FormationSystem.Def(FormationSystem.Fubo))) + "\n" + LM.Get("corps_reorganize_tip")
            : LM.Get("mil_reorganize_none"));
        Put(7, "edict", LM.Get("mil_recall"), () =>
        {
            CorpsDirectOrders.Clear(corps);
            _dispatch = false;
            _redraw();
        }, ordered != null, LM.Get(ordered != null ? "mil_recall_tip" : "mil_recall_none"));
    }

    private static string TacticName(string tactic) => LM.Get("mil_tactic_" + (tactic ?? "none"));

    // 照规则里的先后轮着换，轮完回到不定
    private static string NextTactic(string now)
    {
        List<string> all = StateAffairsRules.Config.tactics.Keys.ToList();
        return all.ElementAtOrDefault(now == null ? 0 : all.IndexOf(now) + 1);
    }

    private static string TacticTip(CorpsData corps)
    {
        string text = LM.Get("mil_tactic_tip");
        if (StateAffairsRules.Tactic(StateAffairsRules.Config, CorpsTactics.Of(corps)) is not { } rule) return text;
        return text + "\n" + TextOf("mil_tactic_effect", EditParts.Signed((rule.attack - 1f) * 100f), EditParts.Signed((rule.defend - 1f) * 100f),
            EditParts.Signed((rule.own_loss - 1f) * 100f), EditParts.Signed((rule.foe_loss - 1f) * 100f));
    }

    // 调兵：给这支军下手令。本国或同一帝国里的城去驻守，交战敌国的城去攻打；别国的城不接
    private void Dispatch(Kingdom kingdom, CorpsData corps, City city)
    {
        if (city?.data == null || city.isRekt() || city.kingdom == null) return;
        bool foe = FrontSystem.Hostile(kingdom, city.kingdom);
        if (!foe && !CorpsDirectOrders.Ours(kingdom, city.kingdom))
        {
            Say("mil_dispatch_invalid");
            return;
        }
        CorpsDirectOrders.Set(corps, city);
        _dispatch = false;
        WorldTip.showNow(TextOf(foe ? "mil_dispatch_attack" : "mil_dispatch_guard", CorpsSystem.Name(corps), city.GetCityName()), false, "top", 3f);
        _redraw();
    }

    private static void Say(string key) => WorldTip.showNow(LM.Get(key), false, "top", 3f);

    // 建制、兵源、补员、军饷、任务、指挥、不能列装的兵种、旧称，以及这个月为什么补不了员
    private static string FormationTip(Kingdom kingdom, CorpsData corps)
    {
        FormationDef def = FormationSystem.Def(corps.formation);
        List<string> feats = CorpsSystem.FeatLines(corps).ToList();
        if (feats.Count > 0) feats.Insert(0, LM.Get("corps_tip_feats"));
        if (def == null) return feats.Count > 0 ? string.Join("\n", feats) : LM.Get("formation_tip_none");
        var lines = new List<string>
        {
            TextOf("formation_tip_identity", FormationSystem.DisplayName(def), LM.Get("formation_command_" + def.command)),
            RegularArmy.Line(corps),
            TextOf("formation_tip_source", LM.Get("formation_source_" + def.source), Mathf.RoundToInt(def.raise * 100f)),
            TextOf("formation_tip_training", Mathf.RoundToInt(def.training * 100f), Mathf.RoundToInt(def.veteran_cap)),
            TextOf("formation_tip_upkeep", Mathf.RoundToInt(FormationSystem.PayRate(corps) * 100f)),
            TextOf("formation_tip_task", LM.Get("formation_task_" + def.task))
        };
        if (def.denied_arms is { Count: > 0 })
            lines.Add(TextOf("formation_tip_denied", string.Join(LM.Get("list_separator"), def.denied_arms.Select(arm => LM.Get("corps_arm_" + arm.ToLowerInvariant())))));
        if (corps.former_names is { Count: > 0 }) lines.Add(TextOf("formation_tip_former", string.Join(LM.Get("list_separator"), corps.former_names)));
        lines.AddRange(feats);
        if (corps.grudge > 0f) lines.Add(TextOf("army_grudge_format", Mathf.RoundToInt(corps.grudge)).ColorString("#E8584F"));
        if (RegularArmy.Homesick(corps) > 0f) lines.Add(TextOf("army_homesick_format", corps.field_months, Mathf.RoundToInt(RegularArmy.Homesick(corps))).ColorString("#E8C35A"));
        string block = FormationSystem.ReinforceBlock(kingdom, corps);
        if (block != null) lines.Add(LM.Get(block).ColorString("#E8584F"));
        return string.Join("\n", lines);
    }

    // 换将：能挂帅的人各一行，点谁谁接印
    private void DrawCandidates(Pane page, float x, float y, float width, float height, Kingdom kingdom, CorpsData corps)
    {
        List<PersonView> people = CorpsSystem.Candidates(kingdom, MostCandidates);
        Pane card = page.Card(x, y, width, height, LM.Get("mil_change_general") + " · " + CorpsSystem.Name(corps), "token", null, true);
        page.Square(x + width - 37f, y + 8f, "×", () => Turn(Side.Corps));
        if (people.Count == 0)
        {
            card.Empty("people", LM.Get("mil_no_candidates"));
            return;
        }
        const float step = 62f;
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, people.Count * step, "military_general");
        for (int i = 0; i < people.Count; i++)
        {
            PersonView person = people[i];
            string rank = ShellPeople.Rank(person);
            Pane row = list.Person(0f, i * step, list.W, step - 6f, person, person.Name, string.IsNullOrEmpty(rank) ? ShellPeople.Peerage(person) : rank, null, false,
                ShellPeople.Faction(person, kingdom.GetEmpire()), kingdom, () =>
                {
                    if (!CorpsSystem.ChooseGeneral(kingdom, corps, person)) Say("mil_failed");
                    _side = Side.Corps;
                    _redraw();
                }, LM.Get("mil_change_general_tip"), list.W - 150f);
            row.Icon("sword", row.W - 70f, (row.H - 28f) / 2f);
            row.Text(person.Stat("warfare").ToString("0"), row.W - 38f, 0f, 34f, row.H, ShellColors.Text, 17f);
        }
    }

    // 组建新军：各国兵源最多的几座城，点哪座就在哪座建(可动用整个国库，见 CorpsSystem.ManualBlocker)
    private void DrawRaise(Pane page, float x, float y, float width, float height)
    {
        Pane card = page.Card(x, y, width, height, LM.Get("corps_manual_title"), "banners", null, true);
        page.Square(x + width - 37f, y + 8f, "×", () => Turn(Side.Corps));
        var rows = new List<(Kingdom kingdom, City seat)>();
        foreach (Kingdom kingdom in _realms)
        {
            List<City> seats = CorpsSystem.ManualSeats(kingdom, Seats);
            if (seats.Count == 0) continue;
            rows.Add((kingdom, null));
            rows.AddRange(seats.Select(seat => (kingdom, seat)));
        }
        if (rows.Count == 0)
        {
            card.Empty("banners", LM.Get("corps_manual_unavailable"));
            return;
        }
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, rows.Count * 42f, "military_raise");
        for (int i = 0; i < rows.Count; i++)
        {
            (Kingdom kingdom, City seat) = rows[i];
            float at = i * 42f;
            if (seat == null)
            {
                list.Flag(kingdom, 2f, at + 6f, 40f);
                list.Text(kingdom.GetKingdomName(), 52f, at, list.W - 120f, 38f, ShellColors.Gold);
                list.Text(CorpsSystem.ManualCount(kingdom) + " / " + CorpsSystem.ManualLimit(kingdom), list.W - 70f, at, 64f, 38f, ShellColors.Muted, 15f, TextAnchor.MiddleRight);
                continue;
            }
            string blocker = CorpsSystem.ManualBlocker(kingdom, seat, true);
            string size = CorpsSystem.ShortStrength(CorpsSystem.ManualSize(kingdom, seat)), cost = MoneyDisplay.Format(CorpsSystem.ManualCost(kingdom, seat));
            Color32 tint = blocker == null ? ShellColors.Text : ShellColors.Locked;
            Pane row = list.Cell(0f, at, list.W, 38f);
            row.Icon("city", 6f, 5f, dim: blocker != null);
            row.Text(seat.GetCityName(), 42f, 0f, 104f, 38f, tint);
            row.IconText("helmet", size, 150f, 5f, tint, 14f, 56f);
            row.IconText("cash_coins", cost, 240f, 5f, tint, 14f, row.W - 276f);
            row.Hit(0f, 0f, row.W, 38f, blocker != null ? null : () =>
            {
                CorpsData raised = CorpsSystem.RaiseManual(kingdom, seat, true);
                if (raised == null)
                {
                    Say(CorpsSystem.LastManualFailure ?? "corps_manual_unavailable");
                    return;
                }
                WorldTip.showNow(TextOf("corps_manual_done", CorpsSystem.Name(raised)), false, "top", 3f);
                _corps = raised.id;
                _side = Side.Corps;
                _redraw();
            }, LM.Get("corps_manual_title"), TextOf("corps_manual_tip", seat.GetCityName(), size, cost, MoneyDisplay.Format(kingdom.GetMoney())) +
                                             (blocker == null ? "" : "\n" + LM.Get(blocker).ColorString("#E8584F")));
        }
    }

    // ───────── 战线 ─────────
    private void DrawFronts(Pane page, float top, List<FrontSystem.BattleView> battles)
    {
        const float left = 300f, step = 70f;
        float height = page.H - top, upper = Mathf.Floor(height * 0.4f);
        // 在打的战争；走战后结算的带上眼下两边的战功(本国一边在前，见 WarMerit)，分出胜负、正在分战果的排在后头
        List<War> wars = _realms.SelectMany(kingdom => kingdom.getWars()).Where(war => war?.data != null && !war.hasEnded()).Distinct()
            .OrderByDescending(war => war.data.created_time).ToList();
        List<WarSettlementData> settling = WarSettlement.Involving(_realms).ToList();
        Pane card = page.Card(0f, top, left, upper, LM.Get("mil_wars"), "swords", (wars.Count + settling.Count).ToString());
        if (wars.Count + settling.Count == 0) card.Empty("bamboo", LM.Get("mil_no_wars"));
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, (wars.Count + settling.Count) * step, "military_wars");
        float at = 0f;
        foreach (War war in wars)
        {
            bool attacking = _realms.Any(kingdom => war.isAttacker(kingdom));
            Kingdom ours = attacking ? war.main_attacker : war.main_defender, theirs = attacking ? war.main_defender : war.main_attacker;
            string merit = null;
            float share = -1f;
            if (WarSettlement.Applies(war))
            {
                WarMerit.Sheet sheet = WarMerit.Of(war);
                float mine = attacking ? sheet.attackers : sheet.defenders, other = attacking ? sheet.defenders : sheet.attackers;
                merit = TextOf("settle_military_live", mine.ToString("#,0"), other.ToString("#,0"));
                share = mine + other <= 0f ? 0.5f : mine / (mine + other);
            }
            Pane row = list.Cell(0f, at, list.W, step - 6f);
            if (Alive(ours)) row.Flag(ours, 8f, 17f, 46f);
            if (Alive(theirs)) row.Flag(theirs, list.W - 54f, 17f, 46f);
            row.Text(war.data.name, 60f, 6f, list.W - 120f, 24f, ShellColors.Gold, 16f, TextAnchor.MiddleCenter);
            if (share >= 0f) row.Bar(66f, 38f, list.W - 132f, 12f, (share, ShellColors.For), (1f - share, ShellColors.Against));
            else row.Text(TextOf("annals_years", war.getAge()), 60f, 32f, list.W - 120f, 22f, ShellColors.Muted, 14f, TextAnchor.MiddleCenter);
            row.Hit(0f, 0f, list.W, step - 6f, () => WarInfoWindow.Open(war), war.data.name, merit);
            at += step;
        }
        foreach (WarSettlementData settlement in settling)
        {
            War ended = World.world.wars.get(settlement.war_id);
            bool won = _realms.Any(kingdom => settlement.victors.Any(victor => victor.kingdom_id == kingdom.id));
            string outcome = LM.Get(won ? "settle_military_won" : "settle_military_lost");
            int month = Mathf.Min(3, WarSettlement.Months(settlement) + 1);
            Pane row = list.Cell(0f, at, list.W, step - 6f);
            row.Icon(won ? "seal" : "whiteflag", 12f, 12f, 40f);
            row.Text(settlement.war_name, 64f, 6f, list.W - 76f, 24f, won ? ShellColors.Gold : ShellColors.Orange);
            row.Text(outcome, 64f, 32f, 70f, 22f, ShellColors.Muted, 14f);
            row.Bar(140f, 38f, list.W - 160f, 10f, (month / 3f, ShellColors.Gold));
            row.Hit(0f, 0f, list.W, step - 6f, ended?.data == null ? null : () => WarInfoWindow.Open(ended, WarInfoWindow.Page.Settlement), settlement.war_name,
                TextOf("settle_military_row", settlement.war_name, outcome, month));
            at += step;
        }

        Pane fronts = page.Card(0f, top + upper + 8f, left, height - upper - 8f, LM.Get("corps_front_title"), "heat_flag", battles.Count.ToString());
        fronts.Hit(0f, -36f, 140f, 30f, null, LM.Get("corps_front_title"), LM.Get("corps_rules_hint"));
        if (battles.Count == 0)
        {
            fronts.Empty("shield", LM.Get("corps_front_none"));
            page.Card(left + 8f, top, page.W - left - 8f, height).Empty("shield", LM.Get("corps_front_none"));
            return;
        }
        // 没点过、点过的那一仗已经打完：看兵最多的一处
        FrontSystem.BattleView chosen = battles.FirstOrDefault(battle => battle.city_id == _battle) ?? battles[0];
        const float tall = 74f;
        Pane field = fronts.Scroll(0f, 0f, fronts.W + 6f, fronts.H, battles.Count * tall, "military_battles");
        for (int i = 0; i < battles.Count; i++) DrawBattleRow(field, i * tall, tall - 6f, battles[i], battles[i] == chosen);
        DrawBattle(page, left + 8f, top, page.W - left - 8f, height, chosen);
    }

    // ───────── 纪事 ─────────
    private void DrawLog(Pane page, float top)
    {
        List<(double time, string text, Kingdom kingdom)> entries = _realms.SelectMany(kingdom => FrontSystem.LogOf(kingdom).Select(entry => (entry.time, entry.text, kingdom)))
            .OrderByDescending(entry => entry.time).Take(80).ToList();
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("corps_log_title"), "calendar", entries.Count == 0 ? null : entries.Count.ToString());
        if (entries.Count == 0)
        {
            card.Empty("book", LM.Get("corps_log_none"));
            return;
        }
        float room = card.W - 190f;
        List<float> heights = entries.Select(entry => Mathf.Max(34f, PixelLabel.HeightOf(entry.text, 15f, room) + 12f)).ToList();
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, heights.Sum() + 4f * entries.Count, "military_log");
        float at = 0f;
        for (int i = 0; i < entries.Count; i++)
        {
            (double time, string text, Kingdom kingdom) = entries[i];
            int years = Date.getYearsSince(time);
            Pane row = list.Cell(0f, at, list.W, heights[i]);
            row.Text(years <= 0 ? LM.Get("court_log_this_year") : TextOf("court_log_years_ago", years), 10f, 0f, 96f, heights[i], ShellColors.Muted, 14f);
            row.Flag(kingdom, 112f, (heights[i] - 24f) / 2f, 36f);
            row.Text(text, 160f, 0f, room, heights[i], ShellColors.Text, 15f, wrap: true);
            at += heights[i] + 4f;
        }
    }
}
