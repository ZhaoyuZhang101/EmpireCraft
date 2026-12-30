using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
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

// 战争窗口(参考稿 Tasks/ui-mockups/full/b07.png、b08.png)：原版战争链接、战争徽标、战争列表都打开这里(见 WarWindowRedirectPatch)。
//   · 左栏：两面旗对摆、战争名、第几年；页目；底下是原版战争窗口；
//   · 战局：两军(旗、君主、统帅、盟国、兵力之比)、战场图(攻红守蓝、目标城金斜纹)、对比、目标(目标城进度 / 门槛 / 改目标)；
//   · 战线：交战的城与胜算、海战；兵力：参战各国与主力军团；战报：编年，按类筛；
//   · 议和(WarInfoWindow.Peace.cs)：两国各自所求，点图取舍城池，成否看两国意愿；
//   · 结算、战功(WarInfoWindow.Settlement.cs)：分出胜负后按战功点数分战果，三个月了结；点数价目
public partial class WarInfoWindow : ShellWindow<WarInfoWindow>, IShellRealm
{
    public enum Page { Overview, Fronts, Sides, Chronicle, Peace, Settlement, Prices, Campaigns, Annals }

    private const float Left = 586f, Gap = 8f;
    private static readonly Color32 AttackTone = new(141, 53, 38, 255), DefendTone = new(63, 90, 134, 255), GoalTone = new(232, 188, 85, 255);
    private static readonly Color32 AttackInk = HexOf(WarDisplay.AttackText), DefendInk = HexOf(WarDisplay.DefendText);

    private static War _pending;
    private static Page _pendingPage;
    private War _war;
    private Page _page;
    private int _logKind = -1;
    // 目标卡：0 目标城、1 门槛、2 改目标
    private int _goalTab;
    // 战役、战史两页(见 CampaignView)
    private CampaignView _campaigns;

    public Kingdom ShellRealm => WarDisplay.Alive(_war) && _war.main_attacker?.data != null ? _war.main_attacker : null;

    public static void Open(War war, Page page = Page.Overview)
    {
        if (!WarDisplay.Alive(war)) return;
        _pending = war;
        _pendingPage = page;
        ScrollWindow.showWindow(nameof(WarInfoWindow));
    }

    protected override void OnOpen()
    {
        RealmMiniMap.Invalidate();
        if (_pending == null) return;
        if (_pending != _war)
        {
            _logKind = -1;
            _goalTab = 0;
            _peaceByAttacker = false;
            _peaceKind = -1;
            _willSide = -1;
            _settleBuyer = -1L;
            _settleFilter = 0;
            _priceTab = 0;
        }
        _war = _pending;
        _page = _pendingPage;
        _pending = null;
    }

    private void Go(Page page)
    {
        _page = page;
        Refresh();
    }

    private void Set(Action change)
    {
        change();
        Refresh();
    }

    private static Color32 HexOf(string hex) => ColorUtility.TryParseHtmlString(hex, out Color color) ? (Color32)color : ShellColors.Text;
    private static string N(int value) => value.ToString("#,0");
    private static string Signed(int value) => value > 0 ? "+" + N(value) : N(value);
    private static string Format(string key, params object[] parts) => string.Format(LM.Get(key), parts);
    private static string NameOf(Kingdom kingdom) => kingdom?.data != null ? kingdom.GetKingdomName() : "—";
    private static Sprite Banner(Kingdom kingdom) => kingdom?.data == null ? null : KingdomFlagSystem.FlagPicture(kingdom) ?? KingdomFlagSystem.VanillaBanner(kingdom);
    private List<WarChronicleEntry> Log() => _war?.GetOrCreate().chronicle ?? new List<WarChronicleEntry>();

    // ───────── 左栏 ─────────
    protected override void DrawRail()
    {
        if (!WarDisplay.Alive(_war))
        {
            Shell.DrawRail(new RealmShell.RailHead
            {
                Centered = true, Icon = ShellArt.Icon("swords"), Nation = ShellArt.DefaultNation, Name = LM.Get("WarInfoWindow Title"), Line = ""
            }, "", new List<RailNavItem>());
            return;
        }
        War war = _war;
        string kinds = WarCatalog.Kind(war).ColorString(WarCatalog.Color(war)) + string.Concat(WarCatalog.Tags(war).Select(tag => " · " + tag));
        string when = war.hasEnded() ? Format("war_rail_ended", war.getYearStarted(), war.getYearEnded()) : WarDisplay.Started(war);
        var items = new List<RailNavItem>();
        void Add(Page page, string icon, string key, string count = null) => items.Add(new RailNavItem
        {
            Id = page.ToString(), Label = LM.Get(key), Icon = ShellArt.Icon(icon), Count = count, Open = () => Go(page)
        });
        Add(Page.Overview, "swords", "war_rail_state");
        Add(Page.Fronts, "title", "war_page_fronts", WarDisplay.Battles(war).Count.ToString());
        Add(Page.Sides, "helmet", "war_rail_forces", (WarDisplay.Side(war, true).Count + WarDisplay.Side(war, false).Count).ToString());
        if (PeaceTable.Usable(war)) Add(Page.Peace, "whiteflag", "war_page_peace");
        // 分出胜负、正在分战果的仗才有结算
        if (WarSettlement.Find(war) is WarSettlementData settling) Add(Page.Settlement, "ding", "war_page_settlement", Math.Min(3, WarSettlement.Months(settling) + 1) + "/3");
        Add(Page.Chronicle, "book", "war_page_chronicle", Log().Count.ToString());
        Add(Page.Campaigns, "tower", "war_page_campaigns", (WarCampaigns.Of(war.data.id)?.battles.Count ?? 0).ToString());
        Add(Page.Annals, "brush", "war_page_annals");
        Add(Page.Prices, "ingots", "war_rail_merit");
        Shell.DrawRail(new RealmShell.RailHead
        {
            Centered = true, Flag = Banner(war.main_attacker), Rival = Banner(war.main_defender),
            Nation = ShellArt.Nation(war.main_attacker), Name = war.data.name, Line = war.hasEnded() ? WarDisplay.Standing(war).text : Format("war_year_n", war.getDuration() + 1),
            Title = war.data.name, Facts = kinds + "\n" + when,
            Rename = text =>
            {
                if (MetaRename.Apply(war, text)) Refresh();
            },
            Foot = new List<(Sprite, string, UnityAction, string)> { (ShellArt.Icon("list"), LM.Get("war_foot_vanilla"), () => WarWindowRedirectPatch.OpenVanilla(war), LM.Get("war_open_vanilla")) }
        }, _page.ToString(), items);
    }

    // ───────── 右边 ─────────
    protected override void DrawPage(Pane page)
    {
        if (!WarDisplay.Alive(_war))
        {
            page.Card(0f, 0f, page.W, page.H, LM.Get("WarInfoWindow Title"), "swords").Empty("swords", LM.Get("war_gone_hint"));
            return;
        }
        switch (_page)
        {
            case Page.Fronts: DrawFronts(page); break;
            case Page.Sides: DrawSides(page); break;
            case Page.Chronicle: DrawChronicle(page); break;
            case Page.Peace: DrawPeace(page); break;
            case Page.Settlement: DrawSettlement(page); break;
            case Page.Prices: DrawPrices(page); break;
            case Page.Campaigns: Campaigns.Draw(page, WarCampaigns.Of(_war.data.id)); break;
            case Page.Annals: Campaigns.DrawAnnals(page, WarCampaigns.Of(_war.data.id)); break;
            default: DrawOverview(page); break;
        }
    }

    private CampaignView Campaigns => _campaigns ??= new CampaignView { Redraw = Refresh, Turn = annals => Go(annals ? Page.Annals : Page.Campaigns) };

    // 页首：同 RealmShell.Head，右侧读数的悬停拆成题目(第一行)与说明
    private static float Head(Pane page, (string text, bool on, UnityAction action)[] chips, params (string icon, string text, Color32 color, string tip)[] facts)
    {
        float top = RealmShell.Head(page, chips, facts.Select(fact => (fact.icon, fact.text, fact.color, (string)null)).ToArray()), right = page.W;
        foreach ((string _, string text, Color32 _, string tip) in facts.Reverse())
        {
            float width = 33f + Pane.TextWidth(text);
            right -= width;
            string[] parts = (tip ?? "").Split(new[] { '\n' }, 2);
            if (parts[0].Length > 0) page.Hit(right, 0f, width, 30f, null, parts[0], parts.Length > 1 ? parts[1] : null);
            right -= 12f;
        }
        return top;
    }

    // ───────── 战局 ─────────
    private void DrawOverview(Pane page)
    {
        War war = _war;
        (string standing, string standingHex) = WarDisplay.Standing(war);
        var facts = new List<(string, string, Color32, string)>
        {
            ("calendar", war.hasEnded() ? war.getYearStarted() + " – " + war.getYearEnded() : Format("war_year_n", war.getDuration() + 1), ShellColors.Text, WarDisplay.Started(war)),
            ("token", WarGoalSystem.Get(war) == WarGoal.None ? WarCatalog.Kind(war) : WarCatalog.GoalText(war), ShellColors.Gold, LM.Get("war_goal")),
            ("sun", standing, HexOf(standingHex), LM.Get("war_kpi_standing"))
        };
        float top = Head(page, Array.Empty<(string, bool, UnityAction)>(), facts.ToArray());

        const float armies = 232f, versus = 234f;
        DrawArmies(page.Card(0f, top, page.W, armies, LM.Get("war_card_armies"), "swords"), war);
        float y = top + armies + Gap, x = Left + Gap, width = page.W - x;
        DrawField(page.Card(0f, y, Left, page.H - y, LM.Get("war_card_field"), "title", Legend(war)), war, false);
        DrawVersus(page.Card(x, y, width, versus, LM.Get("war_card_compare"), "military"), war);
        y += versus + Gap;
        DrawGoal(page, x, y, width, page.H - y, war);
    }

    private static string Legend(War war) => NameOf(war.main_attacker).ColorString(WarDisplay.AttackText) + "   " + NameOf(war.main_defender).ColorString(WarDisplay.DefendText) + "   " +
                                             LM.Get("war_goal").ColorString("#E8BC55");

    private static void DrawArmies(Pane card, War war)
    {
        float attack = WarDisplay.Army(war, true), defend = WarDisplay.Army(war, false), total = attack + defend;
        float share = total > 0f ? attack / total : 0.5f;
        const int radius = 34;
        float ring = (2f * radius + 6f) * 2f, x = (card.W - ring) / 2f;
        card.Pie(new List<(float, Color32, Sprite)> { (share, AttackTone, null), (1f - share, DefendTone, null) }, x, 0f, radius, 20, ShellArt.Icon("swords"));
        int percent = Mathf.RoundToInt(share * 100f);
        card.Text(percent + " : " + (100 - percent), x - 20f, card.H - 32f, ring + 40f, 30f, ShellColors.Gold, 22f, TextAnchor.MiddleCenter);
        card.Hit(x, 0f, ring, card.H, null, LM.Get("war_kpi_army"), WarDisplay.Count(attack) + " / " + WarDisplay.Count(defend));
        DrawArmy(card, war, true, x - 24f);
        DrawArmy(card, war, false, x - 24f);
    }

    // 一边：旗、君主头像、国名、攻守与君主、统帅、动员；下面一排盟国小旗
    private static void DrawArmy(Pane card, War war, bool attackers, float width)
    {
        Kingdom main = attackers ? war.main_attacker : war.main_defender;
        const float flag = 84f, face = 62f;
        float X(float at, float wide) => attackers ? at : card.W - at - wide;
        TextAnchor side = attackers ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
        if (main?.data == null || main.isRekt())
        {
            card.Text(LM.Get("war_party_died"), X(0f, width), 40f, width, 30f, ShellColors.Muted, 18f, side);
            return;
        }
        Kingdom realm = FrontSystem.Realm(main) ?? main;
        PersonView ruler = MilitaryRegency.LeaderOf(main), commander = WarCommandSystem.CommanderPerson(realm);
        card.Flag(main, X(0f, flag), 20f, flag, () => OpenKingdom(main));
        card.Avatar(ruler, X(flag + 12f, face), 19f, face, null, ruler.Exists ? () => ShellPeople.Open(ruler) : null, main);
        float at = flag + face + 24f, wide = width - at;
        card.Text(main.GetKingdomName(), X(at, wide), 6f, wide, 26f, ShellColors.Text, 20f, side);
        card.Text(LM.Get(attackers ? "war_card_attackers" : "war_card_defenders") + (ruler.Exists ? " · " + ruler.Name : ""), X(at, wide), 32f, wide, 22f, ShellColors.Muted, 14f, side);
        card.Text(commander.Alive ? WarCommandSystem.TitleOf(realm) + " " + commander.Name : LM.Get("war_vs_commander") + " —", X(at, wide), 54f, wide, 22f, ShellColors.Gold, 14f, side);
        if (commander.Alive) card.Hit(X(at, wide), 54f, wide, 22f, () => ShellPeople.Open(commander), LM.Get("war_vs_commander"), commander.Name);
        Kingdom rival = attackers ? war.main_defender : war.main_attacker;
        bool broken = !war.hasEnded() && rival?.data != null && FrontCollapse.Collapsing(realm, FrontSystem.Realm(rival) ?? rival);
        card.Text(LM.Get("kov_mobilization_" + WarScopeSystem.Level(realm)) + (broken ? "  " + LM.Get("war_vs_collapsing").ColorString("#E0604F") : ""), X(at, wide), 76f, wide, 22f, ShellColors.Muted, 14f, side);

        List<Kingdom> allies = WarDisplay.Side(war, attackers).Where(kingdom => kingdom != main).ToList();
        int room = Mathf.Max(1, (int)((width - 40f) / 48f));
        for (int i = 0; i < allies.Count && i < room; i++)
        {
            Kingdom ally = allies[i];
            card.Flag(ally, X(i * 48f, 40f), 122f, 40f, () => OpenKingdom(ally));
            card.Hit(X(i * 48f, 40f), 122f, 40f, 29f, () => OpenKingdom(ally), ally.GetKingdomFullName(), WarDisplay.Role(war, ally, attackers));
        }
        if (allies.Count > room) card.Text("+" + (allies.Count - room), X(room * 48f, 40f), 122f, 40f, 29f, ShellColors.Muted, 15f, side);
    }

    // 目标城：主城池排头；叛乱打的是京城
    private static List<City> Targets(War war)
    {
        if (WarGoalSystem.Get(war) != WarGoal.None)
        {
            WarExtension.WarExtraData data = war.GetOrCreate();
            City main = WarObjective.Main(data);
            List<City> cities = WarCatalog.Cities(data).ToList();
            if (main != null && !cities.Contains(main)) cities.Insert(0, main);
            return cities.Where(city => city?.data != null && !city.isRekt()).OrderByDescending(city => city == main).ToList();
        }
        return WarObjective.RebelWar(war) && war.main_defender?.capital is City capital ? new List<City> { capital } : new List<City>();
    }

    private static City MainCity(War war) => WarGoalSystem.Get(war) == WarGoal.None ? null : WarObjective.Main(war.GetOrCreate());

    // 战场图：攻方一边红、守方一边蓝(主国深、盟国淡)，目标城金斜纹，交战处插双剑、海战插锚；点城开城池窗口
    private void DrawField(Pane card, War war, bool fronts)
    {
        var attackers = new HashSet<Kingdom>(WarDisplay.Side(war, true));
        var defenders = new HashSet<Kingdom>(WarDisplay.Side(war, false));
        var targets = new HashSet<City>(Targets(war));
        var marks = new List<WarMap.Mark>();
        foreach (FrontSystem.BattleView battle in WarDisplay.Battles(war))
        {
            City city = World.world.cities.get(battle.city_id);
            if (city?.data == null || !WarMap.TryTile(city, out Vector2 at)) continue;
            marks.Add(new WarMap.Mark { Tile = at, Picture = ShellArt.Icon(battle.landing ? "anchor" : "swords"), Text = BattleText(battle, city), Action = () => OpenCity(city) });
        }
        if (!fronts)
            foreach (City city in targets)
                if (WarDisplay.Battles(war).All(battle => battle.city_id != city.id) && WarMap.TryTile(city, out Vector2 at))
                    marks.Add(new WarMap.Mark
                    {
                        Tile = at, Picture = ShellArt.Icon("city"), Text = city.GetCityName() + "  " + WarDisplay.Progress(war, city).text, Action = () => OpenCity(city)
                    });
        WarMap.Draw(card, 0f, 0f, card.W, card.H, (fronts ? "war:fronts:" : "war:field:") + war.data.id, new WarMap.Look
        {
            Focus = attackers.Concat(defenders).ToList(), Tone = kingdom => ToneOf(war, kingdom, attackers, defenders),
            Stripe = city => targets.Contains(city) ? GoalTone : (Color32?)null, Flags = new[] { war.main_attacker, war.main_defender }.Where(Living).ToList(), MoreFlags = 8, Marks = marks,
            Tell = (kingdom, city) => Tell(war, kingdom, city, attackers, defenders), PickCity = OpenCity
        });
    }

    private static bool Living(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static Color32? ToneOf(War war, Kingdom kingdom, HashSet<Kingdom> attackers, HashSet<Kingdom> defenders)
    {
        bool attack = attackers.Contains(kingdom);
        if (!attack && !defenders.Contains(kingdom)) return null;
        Color32 tone = attack ? AttackTone : DefendTone;
        return kingdom == war.main_attacker || kingdom == war.main_defender ? tone : RealmMiniMap.Mix(tone, RealmMiniMap.QuietColor, 0.3f);
    }

    private static string Tell(War war, Kingdom kingdom, City city, HashSet<Kingdom> attackers, HashSet<Kingdom> defenders)
    {
        string text = (city != null ? city.GetCityName() + "  " : "") + kingdom.GetKingdomName();
        if (attackers.Contains(kingdom)) text += "  " + WarDisplay.Role(war, kingdom, true).ColorString(WarDisplay.AttackText);
        else if (defenders.Contains(kingdom)) text += "  " + WarDisplay.Role(war, kingdom, false).ColorString(WarDisplay.DefendText);
        return text;
    }

    // 对比：兵力、伤亡、占城、军团满编、粮、饷；说法细的悬停看
    private static void DrawVersus(Pane card, War war)
    {
        Kingdom attacker = FrontSystem.Realm(war.main_attacker), defender = FrontSystem.Realm(war.main_defender);
        float y = 0f;
        void Row(string icon, string key, string left, float leftShare, string right, float rightShare, string body = null)
        {
            WarMap.Versus(card, 0f, y, card.W, icon, left, leftShare, right, rightShare, AttackTone, DefendTone, LM.Get(key), body);
            y += 30f;
        }
        float attack = WarDisplay.Army(war, true), defend = WarDisplay.Army(war, false);
        (float a, float d) = WarMap.Shares(attack, defend);
        Row("helmet", "war_kpi_army", WarDisplay.Count(attack), a, WarDisplay.Count(defend), d);
        (a, d) = WarMap.Shares(WarChronicle.Losses(war, true), WarChronicle.Losses(war, false));
        Row("tablet", "war_kpi_losses", WarDisplay.Losses(war, true), a, WarDisplay.Losses(war, false), d);
        int attackerLost = WarDisplay.CitiesLost(war, true), defenderLost = WarDisplay.CitiesLost(war, false);
        (a, d) = WarMap.Shares(attackerLost, defenderLost);
        Row("city", "war_kpi_lost_cities", attackerLost.ToString(), a, defenderLost.ToString(), d);
        if (!Living(attacker) || !Living(defender)) return;
        (string count, float full) one = Corps(attacker), two = Corps(defender);
        Row("shield", "war_vs_corps", one.count, one.full, two.count, two.full, Percent(one.full) + " / " + Percent(two.full));
        float attackFood = Fed(attacker), defendFood = Fed(defender);
        Row("wheat", "war_vs_food", Percent(attackFood), attackFood, Percent(defendFood), defendFood);
        (string text, float share) ours = Paid(attacker), theirs = Paid(defender);
        Row("cash_coins", "war_vs_pay", ours.text, ours.share, theirs.text, theirs.share);
    }

    private static (string count, float full) Corps(Kingdom realm)
    {
        List<CorpsData> corps = CorpsSystem.Of(realm);
        float strength = corps.Sum(item => item.strength), full = corps.Sum(item => item.full);
        return (corps.Count == 0 ? "—" : Format("war_corps_n", corps.Count), full > 0f ? Mathf.Clamp01(strength / full) : 0f);
    }

    private static float Fed(Kingdom realm)
    {
        var data = realm.GetOrCreate();
        return data.war_food_need <= 0f || data.war_food_short <= 0f ? 1f : Mathf.Clamp01(1f - data.war_food_short / data.war_food_need);
    }

    private static (string, float) Paid(Kingdom realm)
    {
        int months = realm.GetOrCreate().corps_unpaid_months;
        return months > 0 ? (Format("war_unpaid_n", months), Mathf.Clamp01(1f - months / 12f)) : (LM.Get("war_vs_paid"), 1f);
    }

    // ───────── 目标 ─────────
    private void DrawGoal(Pane page, float x, float y, float width, float height, War war)
    {
        bool switchable = !war.hasEnded() && WarGoalSystem.Switchable(war);
        WarGoalSystem.GoalFacts? facts = !war.hasEnded() && WarGoalSystem.Get(war) != WarGoal.None ? WarGoalSystem.Facts(war) : null;
        int tab = _goalTab == 1 && facts == null || _goalTab == 2 && !switchable ? 0 : _goalTab;
        Pane card = page.Card(x, y, width, height, LM.Get("war_goal"), "token");
        var chips = new List<(string, bool, UnityAction)> { (LM.Get("war_goal_tab_targets"), tab == 0, () => Set(() => _goalTab = 0)) };
        if (facts != null) chips.Add((LM.Get("war_goal_tab_gates"), tab == 1, () => Set(() => _goalTab = 1)));
        if (switchable) chips.Add((LM.Get("war_goal_tab_change"), tab == 2, () => Set(() => _goalTab = 2)));
        if (chips.Count > 1) page.Choice(x + width - 9f, y + 5f, chips.ToArray());
        if (tab == 1 && facts != null) DrawGates(card, war, facts.Value);
        else if (tab == 2) DrawSwitch(card, war);
        else DrawTargets(card, war);
    }

    private void DrawTargets(Pane card, War war)
    {
        List<City> targets = Targets(war);
        City main = MainCity(war);
        var lines = new List<(string icon, string label, string value, Color32 color, string tip, UnityAction action)>();
        if (targets.Count == 0) lines.AddRange(SpecialGoal(war));
        string outcome = WarCatalog.Outcome(war);
        if (!string.IsNullOrEmpty(outcome)) lines.Add(("ding", LM.Get("war_row_outcome"), outcome, ShellColors.Text, outcome, null));
        if (!war.hasEnded())
        {
            (string preview, string hex) = PeaceTable.Preview(war);
            if (preview != null) lines.Add(("whiteflag", LM.Get("war_row_peace_now"), preview + " ›", HexOf(hex), preview, () => Go(Page.Peace)));
            else if (WarGoalSystem.Get(war) != WarGoal.None) lines.Add(("whiteflag", LM.Get("war_row_peace_now"), WarDisplay.PeacePreview(war), ShellColors.Orange, null, null));
            lines.Add(("calendar", LM.Get("war_row_truce"), WarDisplay.TruceLimit(war), ShellColors.Muted, null, null));
        }
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, targets.Count * 44f + lines.Count * 32f, "war_goal:" + war.data.id);
        float y = 0f;
        foreach (City city in targets)
        {
            (float share, string text, string hex) = WarDisplay.Progress(war, city);
            Pane row = list.Cell(0f, y, list.W, 40f, city == main);
            row.Icon("city", 8f, 6f);
            float wide = Pane.TextWidth(text, 15f) + 4f;
            row.Text(city.GetCityName(), 42f, 0f, 96f, 40f);
            if (share < 1f) row.Bar(144f, 15f, list.W - 162f - wide, 10f, (share, ShellColors.Gold));
            row.Text(text, list.W - 10f - wide, 0f, wide, 40f, HexOf(hex), 15f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, list.W, 40f, () => OpenCity(city), city.GetCityName() + (city == main ? LM.Get("war_main_city_mark") : ""), LM.Get("war_goal_rule"));
            y += 44f;
        }
        foreach ((string icon, string label, string value, Color32 color, string tip, UnityAction action) in lines)
        {
            list.Line(0f, y + 2f, list.W, icon, label, value, color, tip, action);
            y += 32f;
        }
    }

    // 没有目标城的仗：按类型写清楚要什么
    private static IEnumerable<(string, string, string, Color32, string, UnityAction)> SpecialGoal(War war)
    {
        WarExtension.WarExtraData data = war.GetOrCreate();
        if (WarGoalSystem.Get(war) != WarGoal.None)
        {
            yield return ("token", LM.Get("war_row_goal"), WarCatalog.GoalText(war), ShellColors.Gold, null, null);
            yield break;
        }
        switch (war.GetEmpireWarType())
        {
            case EmpireWarType.劫掠 when data.raid != null:
                yield return ("axe", LM.Get("war_row_raid_goal"), Format("war_raid_progress", data.raid.sacked, data.raid.goal), ShellColors.Orange, null, null);
                string loot = Format("war_raid_loot", MoneyDisplay.Format((long)data.raid.loot_money), (int)data.raid.loot_food, UIHelper.ShortCount(data.raid.loot_people));
                yield return ("money_bag", LM.Get("war_row_raid_loot"), loot, ShellColors.Gold, loot, null);
                break;
            case EmpireWarType.索取法理 when war.GetTitleTarget() is var title && title != null:
                yield return ("title", LM.Get("war_row_goal"), Format("war_goal_text_claim", title.data.name), ShellColors.Gold, null, null);
                break;
            default:
                yield return ("token", LM.Get("war_row_goal"), WarCatalog.Kind(war), ShellColors.Gold, null, null);
                break;
        }
    }

    // 门槛：兵力对比、割地、吞并·臣服、城数(与 WarGoalSystem.Decide 同一套算式)；绿 = 已达，橙 = 还差
    private static void DrawGates(Pane card, War war, WarGoalSystem.GoalFacts facts)
    {
        float cede = WarGoalSystem.ConquestStrength, annex = WarGoalSystem.AnnexStrength, y = 0f, step = Mathf.Min(34f, card.H / 4f);
        int small = WarGoalSystem.AnnexSmallCities;
        string note = LM.Get("war_gate_note_" + facts.rule);
        if (!facts.SmallEnough) note += "\n" + Format("war_gate_annex_short", small, facts.ours / 2);
        void Gate(string icon, string key, float share, bool done, string value, string rule)
        {
            card.Meter(0f, y, card.W, icon, LM.Get(key), Mathf.Clamp01(share), done ? ShellColors.Green : ShellColors.Orange, value, 92f, 96f, (rule == null ? "" : rule + "\n") + note);
            y += step;
        }
        Gate("helmet", "war_gate_strength", facts.strength / annex, facts.strength >= 1f, Format("war_gate_ratio", facts.strength), null);
        Gate("title", "war_gate_cede", facts.borders ? facts.strength / cede : 0f, facts.CanCede, facts.borders ? Format("war_gate_ratio", facts.strength) : LM.Get("war_gate_no_border"), Format("war_gate_cede_rule", cede));
        Gate("chain", "war_gate_annex", facts.strength / annex, facts.CanAnnex, Format("war_gate_annex_value", facts.strength, annex), Format("war_gate_annex_rule", annex));
        Gate("city", "war_gate_cities", facts.SmallEnough || facts.theirs <= 0 ? 1f : Mathf.Max(small, facts.ours / 2) / (float)facts.theirs, facts.SmallEnough,
            Format("war_gate_cities_value", "", facts.theirs).Trim(), NameOf(war.main_defender) + " " + Format("war_gate_cities_rule", small));
    }

    // 神力点名战争目标：不要代价、不受门槛限制(见 WarGoalSystem.SetByPlayer)
    private void DrawSwitch(Pane card, War war)
    {
        const int columns = 4;
        const float gap = 6f;
        WarGoal current = WarGoalSystem.Coarse(WarGoalSystem.Get(war));
        List<WarGoal> goals = WarGoalSystem.PlayerGoals.ToList();
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, Mathf.Ceil(goals.Count / (float)columns) * 36f, "war_switch");
        float width = (list.W - gap * (columns - 1)) / columns;
        for (int i = 0; i < goals.Count; i++)
        {
            WarGoal goal = goals[i];
            string name = WarGoalSystem.Name(goal, war.main_attacker);
            Chip(list, i % columns * (width + gap), i / columns * 36f, width, name, goal == current, () =>
            {
                if (WarGoalSystem.SetByPlayer(war, goal)) Refresh();
            }, LM.Get("war_goal_chip_tip"));
        }
    }

    // 定宽的一块可点小签(高 30)
    private static void Chip(Pane pane, float x, float y, float width, string text, bool on, UnityAction action, string tip = null)
    {
        Pane chip = pane.Sub(x, y, width, 30f, "Chip").Style(on ? ShellStyle.ChipOn : ShellStyle.Chip);
        chip.Text(text, 4f, 0f, width - 8f, 30f, on ? ShellColors.TabOn : ShellColors.Muted, 15f, TextAnchor.MiddleCenter);
        chip.Hit(0f, 0f, width, 30f, action, text, tip);
    }

    // ───────── 战线 ─────────
    private static string BattleTags(FrontSystem.BattleView battle)
    {
        string tags = WarWeather.Tag(battle.terrain);
        if (battle.wall) tags += " · " + LM.Get(battle.wall_breach ? "war_front_wall_breached" : "war_front_wall");
        if (battle.landing) tags += " · " + LM.Get("war_front_landing");
        return tags;
    }

    private static string BattleText(FrontSystem.BattleView battle, City city) => city.GetCityName() + "  " +
        Format("war_front_detail", Mathf.Clamp01(battle.ratio), BattleTags(battle), battle.taken, city.GetOccupiedTileZoneRate(World.world.kingdoms.get(battle.attacker_id)));

    private void DrawFronts(Pane page)
    {
        War war = _war;
        List<FrontSystem.BattleView> battles = WarDisplay.Battles(war).Where(battle => World.world.cities.get(battle.city_id)?.data != null).ToList();
        List<NavySystem.BattleView> naval = WarDisplay.NavalBattles(war);
        int attackTaken = battles.Where(battle => WarDisplay.AttackerSide(war, World.world.kingdoms.get(battle.attacker_id))).Sum(battle => battle.taken);
        int defendTaken = battles.Sum(battle => battle.taken) - attackTaken;
        float top = Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("swords", battles.Count.ToString(), ShellColors.Gold, LM.Get("war_kpi_fronts")),
            ("flag", Format("war_push_value", attackTaken, defendTaken), AttackInk, LM.Get("war_kpi_push")),
            ("sailboat", naval.Count.ToString(), ShellColors.Cyan, LM.Get("war_kpi_naval")),
            ("anchor", battles.Count(battle => battle.landing).ToString(), ShellColors.Orange, LM.Get("war_kpi_landing")));
        const float sea = 190f;
        float x = Left + Gap, width = page.W - x, map = naval.Count > 0 ? page.H - top - sea - Gap : page.H - top;
        DrawField(page.Card(0f, top, Left, map, LM.Get("war_card_field"), "title", Legend(war)), war, true);
        if (naval.Count > 0)
        {
            Pane card = page.Card(0f, top + map + Gap, Left, sea, LM.Get("war_card_naval"), "anchor", naval.Count.ToString());
            Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, naval.Count * 34f, "war_naval");
            for (int i = 0; i < naval.Count; i++)
            {
                NavySystem.BattleView battle = naval[i];
                Kingdom a = World.world.kingdoms.get(battle.attacker_id), d = World.world.kingdoms.get(battle.defender_id);
                (float left, float right) = WarMap.Shares(battle.attacker_ships, battle.defender_ships);
                bool ours = WarDisplay.AttackerSide(war, a);
                WarMap.Versus(list, 0f, i * 34f, list.W, "sailboat", NameOf(a) + " " + battle.attacker_ships, left, battle.defender_ships + " " + NameOf(d), right, ours ? AttackTone : DefendTone,
                    ours ? DefendTone : AttackTone, Format("war_naval_sides", NameOf(a), NameOf(d)),
                    Format("war_naval_value", battle.attacker_ships, battle.defender_ships, battle.sunk_attacker, battle.sunk_defender), 110f);
            }
        }
        Pane land = page.Card(x, top, width, page.H - top, LM.Get("war_card_land"), "swords", battles.Count.ToString());
        if (!CorpsSystem.Enabled || battles.Count == 0)
        {
            land.Empty("swords", LM.Get(CorpsSystem.Enabled ? "war_fronts_none" : "war_fronts_off"));
            if (!CorpsSystem.Enabled) land.Hit(0f, 0f, land.W, land.H, null, LM.Get("war_page_fronts"), LM.Get("war_fronts_no_corps"));
            return;
        }
        const float step = 84f;
        Pane rows = land.Scroll(0f, 0f, land.W + 6f, land.H, battles.Count * step, "war_land");
        for (int i = 0; i < battles.Count; i++)
        {
            FrontSystem.BattleView battle = battles[i];
            City city = World.world.cities.get(battle.city_id);
            Kingdom attacker = World.world.kingdoms.get(battle.attacker_id), defender = World.world.kingdoms.get(battle.defender_id);
            bool ours = WarDisplay.AttackerSide(war, attacker);
            float odds = Mathf.Clamp01(battle.ratio);
            Pane row = rows.Cell(0f, i * step, rows.W, step - 6f);
            row.Icon(battle.landing ? "anchor" : "city", 8f, 4f);
            row.Text(city.GetCityName(), 42f, 4f, 150f, 28f);
            row.Text(BattleTags(battle), 196f, 4f, rows.W - 206f, 28f, ShellColors.Muted, 14f, TextAnchor.MiddleRight);
            row.Flag(attacker, 8f, 37f, 34f);
            row.Flag(defender, rows.W - 42f, 37f, 34f);
            row.Bar(50f, 38f, rows.W - 100f, 12f, (odds, ours ? AttackTone : DefendTone), (1f - odds, ours ? DefendTone : AttackTone));
            row.Text(Percent(odds), 50f, 52f, 60f, 22f, ours ? AttackInk : DefendInk, 14f);
            row.Text("+" + battle.taken + " · " + Percent(Mathf.Clamp01(city.GetOccupiedTileZoneRate(attacker))), 110f, 52f, rows.W - 220f, 22f, ShellColors.Gold, 14f, TextAnchor.MiddleCenter);
            row.Text(Percent(1f - odds), rows.W - 110f, 52f, 60f, 22f, ours ? DefendInk : AttackInk, 14f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, rows.W, step - 6f, () => OpenCity(city), city.GetCityName(), BattleText(battle, city));
        }
    }

    // ───────── 兵力 ─────────
    private void DrawSides(Pane page)
    {
        War war = _war;
        int left = war.getPastAttackers().Count() + war.getPastDefenders().Count();
        float top = Head(page, Array.Empty<(string, bool, UnityAction)>(),
            ("helmet", WarDisplay.Count(WarDisplay.Army(war, true)) + " / " + WarDisplay.Count(WarDisplay.Army(war, false)), ShellColors.Gold, LM.Get("war_kpi_army")),
            ("city", WarDisplay.Cities(war, true) + " / " + WarDisplay.Cities(war, false), ShellColors.Text, LM.Get("war_gate_cities")),
            ("whiteflag", left.ToString(), ShellColors.Muted, LM.Get("war_party_left")));
        float half = (page.W - Gap) / 2f, tall = (page.H - top - Gap) / 2f;
        for (int i = 0; i < 2; i++)
        {
            bool attackers = i == 0;
            float x = i * (half + Gap);
            Kingdom main = attackers ? war.main_attacker : war.main_defender;
            DrawParty(page.Card(x, top, half, tall, LM.Get(attackers ? "war_card_attackers" : "war_card_defenders"), KingdomFlagSystem.BadgePicture(main),
                Format("war_party_summary", WarDisplay.Cities(war, attackers), WarDisplay.Count(WarDisplay.Army(war, attackers)))), war, attackers);
            DrawCorps(page.Card(x, top + tall + Gap, half, tall, LM.Get("war_card_corps"), "banners"), war, attackers);
        }
    }

    private static void DrawParty(Pane card, War war, bool attackers)
    {
        var rows = WarDisplay.Side(war, attackers).Select(kingdom => (kingdom, note: WarDisplay.Role(war, kingdom, attackers), color: attackers ? AttackInk : DefendInk, live: true))
            .OrderByDescending(entry => entry.kingdom == (attackers ? war.main_attacker : war.main_defender)).ThenByDescending(entry => entry.kingdom.cities?.Count ?? 0).ToList();
        rows.AddRange((attackers ? war.getPastAttackers() : war.getPastDefenders()).Where(kingdom => kingdom?.data != null)
            .Select(kingdom => (kingdom, LM.Get("war_party_left"), ShellColors.Muted, false)));
        rows.AddRange((attackers ? war.getDiedAttackers() : war.getDiedDefenders()).Where(kingdom => kingdom?.data != null)
            .Select(kingdom => (kingdom, LM.Get("war_party_died"), ShellColors.Red, false)));
        if (rows.Count == 0)
        {
            card.Empty("flag", LM.Get("war_party_died"));
            return;
        }
        float most = Mathf.Max(1f, rows.Max(row => row.kingdom.cities?.Count ?? 0));
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, rows.Count * 44f, attackers ? "war_attackers" : "war_defenders");
        for (int i = 0; i < rows.Count; i++)
        {
            (Kingdom kingdom, string note, Color32 color, bool live) = rows[i];
            int cities = live ? kingdom.cities?.Count ?? 0 : 0;
            Pane row = list.Cell(0f, i * 44f, list.W, 40f);
            row.Flag(kingdom, 6f, 5f, 42f);
            row.Text(live ? kingdom.GetKingdomName() : kingdom.data.name, 58f, 0f, 130f, 40f, live ? ShellColors.Text : ShellColors.Muted);
            row.Text(note, 192f, 0f, 100f, 40f, color, 14f);
            if (live)
            {
                row.Bar(298f, 15f, list.W - 298f - 50f, 10f, (cities / most, attackers ? AttackTone : DefendTone));
                row.Text(cities.ToString(), list.W - 46f, 0f, 38f, 40f, ShellColors.Text, 15f, TextAnchor.MiddleRight);
            }
            row.Hit(0f, 0f, list.W, 40f, live ? () => OpenKingdom(kingdom) : null, live ? kingdom.GetKingdomFullName() : kingdom.data.name,
                live ? Format("war_party_detail", note, cities) : note);
        }
    }

    private static void DrawCorps(Pane card, War war, bool attackers)
    {
        List<CorpsData> corps = WarDisplay.Realms(war, attackers).SelectMany(CorpsSystem.Of).OrderByDescending(item => item.strength).Take(30).ToList();
        if (corps.Count == 0)
        {
            card.Empty("banners", LM.Get("war_vs_no_corps"));
            return;
        }
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, corps.Count * 56f, attackers ? "war_corps_a" : "war_corps_d");
        for (int i = 0; i < corps.Count; i++)
        {
            CorpsData item = corps[i];
            // 统领按人物视图(统领实体，或挂名的人)
            string general = CorpsSystem.GeneralName(item), name = CorpsSystem.Name(item), arm = CorpsArmSystem.Name(CorpsArmSystem.Of(item));
            City sector = item.sector_city_id >= 0 ? World.world.cities.get(item.sector_city_id) : null;
            string task = LM.Get("corps_task_" + item.task) + (sector?.data != null ? " " + sector.GetCityName() : "");
            Pane row = list.Cell(0f, i * 56f, list.W, 52f);
            row.Icon("helmet", 8f, 12f);
            row.Text(name, 42f, 4f, 170f, 22f, attackers ? AttackInk : DefendInk, 15f);
            row.Text(string.IsNullOrEmpty(general) ? arm : general + " · " + arm, 42f, 26f, 170f, 20f, ShellColors.Muted, 13f);
            row.Bar(218f, 11f, list.W - 218f - 112f, 10f, (item.full > 0f ? Mathf.Clamp01(item.strength / item.full) : 0f, attackers ? AttackTone : DefendTone));
            row.Text(WarDisplay.Count(item.strength) + " / " + WarDisplay.Count(item.full), list.W - 108f, 4f, 100f, 22f, ShellColors.Text, 14f, TextAnchor.MiddleRight);
            row.Text(task, 218f, 26f, list.W - 226f, 20f, ShellColors.Gold, 13f, TextAnchor.MiddleRight);
            row.Hit(0f, 0f, list.W, 52f, sector?.data != null ? () => OpenCity(sector) : null, name, arm + "\n" + task);
        }
    }

    // ───────── 战报 ─────────
    private static string KindIcon(int kind) => kind switch
    {
        WarChronicle.Declare => "flag",
        WarChronicle.City => "city",
        WarChronicle.Commander => "helmet",
        WarChronicle.Collapse => "broken_chain",
        WarChronicle.Goal => "token",
        WarChronicle.End => "whiteflag",
        _ => "envoy"
    };

    private static Color32 KindColor(int kind) => kind switch
    {
        WarChronicle.Declare => ShellColors.Gold,
        WarChronicle.City => AttackInk,
        WarChronicle.Commander => ShellColors.Red,
        WarChronicle.Collapse => ShellColors.Red,
        WarChronicle.Goal => ShellColors.Green,
        WarChronicle.End => ShellColors.Cyan,
        _ => ShellColors.Text
    };

    private void DrawChronicle(Pane page)
    {
        War war = _war;
        List<WarChronicleEntry> log = Log();
        (string, bool, UnityAction) Filter(string key, int kind) => (LM.Get(key), _logKind == kind, () => Set(() => _logKind = kind));
        float top = Head(page, new[]
            {
                Filter("war_log_filter_all", -1), Filter("war_log_filter_city", WarChronicle.City), Filter("war_log_filter_commander", WarChronicle.Commander),
                Filter("war_log_filter_diplomacy", WarChronicle.Diplomacy)
            }, ("tablet", WarDisplay.Losses(war, true) + " / " + WarDisplay.Losses(war, false), ShellColors.Orange, LM.Get("war_kpi_losses")),
            ("city", WarDisplay.CitiesLost(war, true) + " / " + WarDisplay.CitiesLost(war, false), ShellColors.Text, LM.Get("war_kpi_lost_cities")));
        List<WarChronicleEntry> shown = Enumerable.Reverse(log).Where(entry => _logKind < 0 || entry.kind == _logKind ||
            _logKind == WarChronicle.Diplomacy && entry.kind is WarChronicle.Declare or WarChronicle.End).ToList();
        Pane card = page.Card(0f, top, page.W, page.H - top, LM.Get("war_card_chronicle"), "book", shown.Count.ToString());
        if (shown.Count == 0)
        {
            card.Empty("book", LM.Get("war_log_none"));
            return;
        }
        float room = card.W - 130f;
        List<float> heights = shown.Select(entry => Mathf.Max(34f, PixelLabel.HeightOf(entry.text, 15f, room) + 10f)).ToList();
        Pane list = card.Scroll(0f, 0f, card.W + 6f, card.H, heights.Sum(), "war_log:" + war.data.id + ":" + _logKind);
        float y = 0f;
        for (int i = 0; i < shown.Count; i++)
        {
            list.Text(HistoryDateFormatter.GetYear(shown[i].time), 0f, y, 70f, 32f, ShellColors.Gold, 14f);
            list.Fill(89f, y, 2f, heights[i], ShellColors.Rule);
            list.Icon(KindIcon(shown[i].kind), 76f, y + 2f);
            list.Text(shown[i].text, 114f, y, room, heights[i], KindColor(shown[i].kind), 15f, wrap: true);
            y += heights[i];
        }
    }

    // ───────── 去处 ─────────
    private static void OpenCity(City city)
    {
        if (city?.data == null || city.isRekt()) return;
        SelectedMetas.selected_city = city;
        ScrollWindow.showWindow("city");
    }

    private static void OpenKingdom(Kingdom kingdom)
    {
        if (!Living(kingdom)) return;
        Empire empire = kingdom.GetEmpire();
        if (empire != null && empire.CoreKingdom == kingdom && !empire.isRekt())
        {
            SelectedMetas.selected_kingdom = empire.CoreKingdom;
            GameLibrary.EmpireCraftMetaTypeLibrary.selected_empire = empire;
            ScrollWindow.showWindow(nameof(EmpireWindow));
            return;
        }
        KingdomOverviewWindow.Open(kingdom);
    }
}
