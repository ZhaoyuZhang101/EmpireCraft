using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 战事详情(用户 2026-12-08 要把游戏里的战争窗口搬到手机)：照 WarInfoWindow 的几页，一场仗一张详情——
//   · 概况：兵力、伤亡、失城、战局；战争目标(目标城逐座进度、主城池、拿到会怎样、门槛、此刻议和会怎样、强制停战)；两军对比；仗还在打时的眼下战功；
//   · 战线：双方交战的城(胜率、地形、城墙、登陆、本月推进)，海战；
//   · 双方：参战国怎么卷进来的、城、兵；中途退出的、亡于此战的；双方主力军团；
//   · 战报：WarChronicle，新的在前；
//   · 结算：分出胜负、正在按战功分战果的仗才有(只读：三步、战功、各家所求、裁定)。
// 战争窗口在 Scripts/UI 下(独立核心不编)，这里照它的口径自己取数，字用游戏已有的 LM 键按语言取好，拼成像素面板的卡片(见 TerminalHost.Panels)。
// 迷雾：席位只看本国(或本国所在帝国)参战、牵涉其结算的仗；管理员全看。
// 点进去才要(/api/war)：网络线程记下要哪一场哪一页，命令队列里(主线程)备好放着，手机隔一会儿再问
public static partial class TerminalHost
{
    private static readonly HashSet<string> WarPages = new() { "overview", "fronts", "sides", "chronicle", "settlement" };
    private static readonly ConcurrentDictionary<string, bool> WarWant = new();
    private static readonly ConcurrentDictionary<string, string> WarReady = new();
    private const int WarRoomTargets = 6, WarRoomBattles = 10, WarRoomCorps = 8, WarRoomParties = 10, WarRoomLog = 40;

    // ───────── 网络线程 ─────────
    private static TerminalServer.Reply WarRoomReply(Seat seat, string body, bool god)
    {
        string page = Field(body, "page") ?? "overview";
        if (!long.TryParse(Field(body, "war"), out long warId) || !WarPages.Contains(page)) return TerminalServer.Reply.Error(400, "bad_request");
        string key = seat.Token + "|" + warId + "|" + page;
        if (WarReady.TryRemove(key, out string built)) return TerminalServer.Reply.Json(built);
        if (WarWant.Count < 32 && WarWant.TryAdd(key, true))
            Commands.Enqueue(() =>
            {
                WarWant.TryRemove(key, out _);
                if (WarReady.Count > 64) WarReady.Clear();
                try
                {
                    WarReady[key] = WarRoom(seat, god, warId, page).ToString(Newtonsoft.Json.Formatting.None);
                }
                catch (Exception exception)
                {
                    NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][终端] 备战事详情出错: {exception.Message}");
                    WarReady[key] = WarGone(warId).ToString(Newtonsoft.Json.Formatting.None);
                }
            });
        return TerminalServer.Reply.Json("{\"ready\":false}");
    }

    // ───────── 主线程 ─────────
    private static JObject WarGone(long warId) => new()
    {
        ["ready"] = true, ["gone"] = true, ["war"] = warId.ToString(), ["note"] = LM.Get("war_gone_hint")
    };

    private static WarSettlementData SettlementOf(long warId) => WarSettlement.All().FirstOrDefault(data => data.war_id == warId);

    // 这场仗的一边(活着的国)
    private static List<Kingdom> WarSide(War war, bool attackers) =>
        ((attackers ? war?.getAttackers() : war?.getDefenders()) ?? Enumerable.Empty<Kingdom>())
        .Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).Distinct().ToList();

    // 战争记下的编号(中途退出的)→ 还在的国
    private static IEnumerable<Kingdom> WarFormer(List<long> ids) =>
        (ids ?? new List<long>()).Select(id => World.world.kingdoms.get(id)).Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).Distinct();

    // 一边各家按帝国中央归并
    private static List<Kingdom> WarRealms(War war, bool attackers) =>
        WarSide(war, attackers).Select(FrontSystem.Realm).Where(realm => realm?.data != null).Distinct().ToList();

    private static float WarArmy(War war, bool attackers) => WarRealms(war, attackers).Sum(WarSituation.SideWarriors);

    private static string WarCount(float value) => CorpsSystem.ShortStrength(Mathf.Max(0f, value));

    private static string N0(int value) => value.ToString("#,0");

    // 席位看不看得见这场仗：本国、本国所在帝国参战(主攻主守、随战、中途退出的都算)，或牵涉它的结算
    private static bool WarVisible(Seat seat, War war, WarSettlementData settle)
    {
        Kingdom realm = seat.Realm;
        if (!seat.Held || realm?.data == null) return false;
        Kingdom mine = FrontSystem.Realm(realm);
        bool Ours(Kingdom kingdom) => kingdom?.data != null && (kingdom == realm || FrontSystem.Realm(kingdom) == mine);
        if (war != null)
        {
            IEnumerable<Kingdom> all = WarSide(war, true).Concat(WarSide(war, false)).Concat(WarFormer(war.data.past_attackers))
                .Concat(WarFormer(war.data.past_defenders));
            if (Ours(war.main_attacker) || Ours(war.main_defender) || all.Any(Ours)) return true;
        }
        if (settle == null) return false;
        return Ours(World.world.kingdoms.get(settle.loser_id)) || settle.victors.Any(victor => Ours(World.world.kingdoms.get(victor.kingdom_id)));
    }

    private static JObject WarRoom(Seat seat, bool god, long warId, string page)
    {
        if (!WorldReady() || !god && !seat.Held) return WarGone(warId);
        War war = World.world.wars.get(warId);
        if (war?.data == null) war = null;
        WarSettlementData settle = SettlementOf(warId);
        if (war == null && settle == null) return WarGone(warId);
        if (!god && !WarVisible(seat, war, settle)) return WarGone(warId);

        // 分页：没有这场仗的记录(只剩结算)就只有结算一页
        var tabs = new JArray();
        void Tab(string id, string key, string count)
        {
            var tab = new JObject { ["id"] = id, ["label"] = LM.Get(key) };
            if (count != null) tab["n"] = count;
            tabs.Add(tab);
        }
        if (war != null)
        {
            Tab("overview", "war_page_overview", null);
            Tab("fronts", "war_page_fronts", CorpsSystem.Enabled ? WarBattles(war).Count.ToString() : null);
            Tab("sides", "war_page_sides", (WarSide(war, true).Count + WarSide(war, false).Count).ToString());
            Tab("chronicle", "war_page_chronicle", (war.GetOrCreate().chronicle?.Count ?? 0).ToString());
        }
        if (settle != null) Tab("settlement", "war_page_settlement", string.Format(LM.Get("settle_rail_month"), Math.Min(3, WarSettlement.Months(settle) + 1)));
        if (!tabs.Any(tab => (string)tab["id"] == page)) page = (string)tabs[0]["id"];

        var json = new JObject { ["ready"] = true, ["war"] = warId.ToString(), ["page"] = page, ["tabs"] = tabs };
        if (war != null)
        {
            json["name"] = TerminalIntel.Strip(war.data.name ?? "");
            var head = new List<string> { WarCatalog.Kind(war) };
            head.AddRange(WarCatalog.Tags(war));
            json["sub"] = TerminalIntel.Strip(string.Join(" · ", head));
            json["when"] = war.hasEnded()
                ? string.Format(LM.Get("war_rail_ended"), war.getYearStarted(), war.getYearStarted() + war.getDuration())
                : string.Format(LM.Get("war_started_years"), war.getYearStarted(), war.getDuration());
            // 顶上的对阵卡：双方国旗、兵力、伤亡、失城、战局(手机拼成三条拉锯，见网页 warVersus)
            (string standing, string standingTone) = WarStanding(war);
            JObject Side(bool attackers)
            {
                JObject side = MilSide(war, attackers);
                side["loss"] = Mathf.RoundToInt(WarChronicle.Losses(war, attackers));
                side["lossT"] = WarCount(WarChronicle.Losses(war, attackers));
                side["lost"] = WarCitiesLost(war, attackers);
                side["k"] = WarSide(war, attackers).Count;
                return side;
            }
            json["vs"] = new JObject { ["a"] = Side(true), ["d"] = Side(false), ["st"] = standing, ["tone"] = standingTone };
            // 本国在哪一边(拉锯条上标"本国")
            if (!god && seat.Realm != null)
            {
                Kingdom mine = FrontSystem.Realm(seat.Realm);
                if (war.isAttacker(seat.Realm) || WarRealms(war, true).Contains(mine)) json["ours"] = "a";
                else if (WarSide(war, false).Contains(seat.Realm) || WarRealms(war, false).Contains(mine)) json["ours"] = "d";
            }
            json["att"] = string.Format(LM.Get("war_rail_attackers"), WarSide(war, true).Count) + " · " + NameOf(war.main_attacker);
            json["def"] = string.Format(LM.Get("war_rail_defenders"), WarSide(war, false).Count) + " · " + NameOf(war.main_defender);
            // 本国是主攻主守、还在议和台上的仗：详情里也给议和台的入口(见 TerminalHost.Peace)
            if (!god && seat.Realm != null && PeaceTable.Usable(war) && (war.main_attacker == seat.Realm || war.main_defender == seat.Realm))
            {
                json["table"] = true;
                json["enemy"] = NameOf(war.main_attacker == seat.Realm ? war.main_defender : war.main_attacker);
            }
        }
        else
        {
            json["name"] = TerminalIntel.Strip(settle.war_name ?? "");
            json["sub"] = LM.Get("war_page_settlement");
        }
        JArray cards = new JArray();
        IEnumerable<JObject> built = page switch
        {
            "fronts" => WarFronts(war),
            "sides" => WarParties(war),
            "chronicle" => WarLog(war),
            "settlement" => WarSettle(settle),
            _ => WarOverview(war)
        };
        foreach (JObject card in built)
            if (card != null && !XEmpty(card)) cards.Add(card);
        json["cards"] = cards;
        return json;
    }

    // ───────── 概况 ─────────
    private static IEnumerable<JObject> WarOverview(War war)
    {
        // 兵力、伤亡、失城、战局在顶上的对阵卡里(见 WarRoom 的 vs)
        yield return WarGoalCard(war);
        yield return WarVersus(war);
        if (!war.hasEnded() && WarSettlement.Applies(war)) yield return WarLiveMerit(war);
    }

    private static int WarCitiesLost(War war, bool attackers)
    {
        Kingdom main = attackers ? war.main_attacker : war.main_defender;
        return main?.data == null ? 0 : Math.Max(0, WarSituation.CitiesLost(war, main));
    }

    // 战局(同 WarDisplay.Standing)：目标已达成 / 攻方占优 / 守方占优 / 相持；打完了说谁胜
    private static (string text, string tone) WarStanding(War war)
    {
        if (war.hasEnded())
            return war.data.winner switch
            {
                WarWinner.Attackers => (LM.Get("war_standing_won_attackers"), "b"),
                WarWinner.Defenders => (LM.Get("war_standing_won_defenders"), "i"),
                _ => (LM.Get("war_standing_peace"), "m")
            };
        if (war.GetOrCreate().goal_achieved) return (LM.Get("war_standing_achieved"), "g");
        (int attackerGain, int defenderGain) = WarGoalSystem.Gains(war);
        float attack = WarArmy(war, true), defend = WarArmy(war, false);
        if (attackerGain >= defenderGain + 1 || attackerGain == defenderGain && attack >= defend * 1.5f)
            return (LM.Get("war_standing_attackers"), "b");
        if (defenderGain >= attackerGain + 1 || attackerGain == defenderGain && defend >= attack * 1.5f)
            return (LM.Get("war_standing_defenders"), "i");
        return (LM.Get("war_standing_even"), "m");
    }

    // 目标城的进度：已攻下 / 攻方占 62% / 未围
    private static JObject WarProgress(War war, City city, string mark)
    {
        float share = WarObjective.HeldShareOf(war, city);
        string label = TerminalIntel.Strip(city.GetCityName()) + mark;
        if (share >= 1f) return XGauge(label, 100f, 100f, LM.Get("war_progress_taken"), "g", "i_city");
        if (share <= 0f) return XGauge(label, 0f, 100f, LM.Get("war_progress_none"), null, "i_city");
        return XGauge(label, share * 100f, 100f, string.Format(LM.Get("war_progress_held"), share), share >= 0.5f ? "g" : "a", "i_city");
    }

    private static JObject WarGoalCard(War war)
    {
        WarExtension.WarExtraData data = war.GetOrCreate();
        WarGoal goal = WarGoalSystem.Get(war);
        var card = XCard(string.Format(LM.Get("war_card_goal"), WarCatalog.Kind(war)), "i_seal", "o");
        if (WarObjective.Achievable(goal)) card["note"] = LM.Get("war_goal_rule");
        if (goal != WarGoal.None)
        {
            card.XAdd(XRow(LM.Get("war_row_goal"), TerminalIntel.Strip(WarCatalog.GoalText(war)), "o"));
            City main = WarObjective.Main(data);
            List<City> targets = WarCatalog.Cities(data);
            if (main != null && !targets.Contains(main)) targets.Insert(0, main);
            foreach (City city in targets.Where(city => city?.data != null).OrderByDescending(city => city == main).Take(WarRoomTargets))
                card.XAdd(WarProgress(war, city, city == main ? LM.Get("war_main_city_mark") : ""));
        }
        else if (WarObjective.RebelWar(war) && war.main_defender?.capital is City capital && capital.data != null)
            card.XAdd(WarProgress(war, capital, LM.Get("war_capital_mark")));
        else
            switch (war.GetEmpireWarType())
            {
                case EmpireWarType.劫掠 when data.raid != null:
                    card.XAdd(XRow(LM.Get("war_row_raid_goal"), string.Format(LM.Get("war_raid_progress"), data.raid.sacked, data.raid.goal), "a"));
                    card.XAdd(XRow(LM.Get("war_row_raid_loot"), string.Format(LM.Get("war_raid_loot"), MoneyDisplay.Format((long)data.raid.loot_money),
                        (int)data.raid.loot_food, CorpsSystem.ShortStrength(data.raid.loot_people)), "o"));
                    break;
                case EmpireWarType.索取法理 when war.GetTitleTarget() is { } title:
                    card.XAdd(XRow(LM.Get("war_row_goal"), TerminalIntel.Strip(string.Format(LM.Get("war_goal_text_claim"), title.data.name)), "o"));
                    break;
                default:
                    card.XAdd(XRow(LM.Get("war_row_goal"), WarCatalog.Kind(war), "o"));
                    break;
            }
        string outcome = WarCatalog.Outcome(war);
        if (!string.IsNullOrEmpty(outcome)) card.XAdd(XNote(TerminalIntel.Strip(outcome)));
        if (war.hasEnded()) return card;
        // 门槛：兵力对比、割地、吞并·臣服、城数(同 WarGoalSystem.Decide 一套算式)；绿 = 已达，橙 = 还差
        if (goal != WarGoal.None && WarGoalSystem.Facts(war) is WarGoalSystem.GoalFacts facts)
        {
            float cede = WarGoalSystem.ConquestStrength, annex = WarGoalSystem.AnnexStrength;
            int small = WarGoalSystem.AnnexSmallCities;
            card.XAdd(XHead(LM.Get("war_gate_strength") + " · " + string.Format(LM.Get("war_gate_ratio"), facts.strength)));
            card.XAdd(XRow(LM.Get("war_gate_cede"), facts.borders ? string.Format(LM.Get("war_gate_cede_value"), facts.strength) : LM.Get("war_gate_no_border"),
                facts.CanCede ? "g" : "a", string.Format(LM.Get("war_gate_cede_rule"), cede)));
            card.XAdd(XRow(LM.Get("war_gate_annex"), string.Format(LM.Get("war_gate_annex_value"), facts.strength, annex), facts.CanAnnex ? "g" : "a",
                string.Format(LM.Get("war_gate_annex_rule"), annex)));
            card.XAdd(XRow(LM.Get("war_gate_cities"), string.Format(LM.Get("war_gate_cities_value"), NameOf(war.main_defender), facts.theirs),
                facts.SmallEnough ? "g" : "a", string.Format(LM.Get("war_gate_cities_rule"), small)));
            string note = LM.Get("war_gate_note_" + facts.rule);
            if (!facts.SmallEnough) note += " · " + string.Format(LM.Get("war_gate_annex_short"), small, facts.ours / 2);
            card.XAdd(XNote(note));
        }
        (string preview, string previewHex) = PeaceTable.Preview(war);
        if (preview != null)
            card.XAdd(XNote(LM.Get("war_row_peace_now") + " · " + TerminalIntel.Strip(preview), HexTone(previewHex)));
        else if (goal != WarGoal.None)
        {
            (int attackerGain, int defenderGain) = WarGoalSystem.Gains(war);
            string text = attackerGain >= defenderGain + 1 ? string.Format(LM.Get("war_peace_preview_attackers"), attackerGain - defenderGain)
                : defenderGain >= attackerGain + 1 ? string.Format(LM.Get("war_peace_preview_defenders"), defenderGain - attackerGain)
                : LM.Get("war_peace_preview_white");
            card.XAdd(XNote(LM.Get("war_row_peace_now") + " · " + text, "a"));
        }
        bool exempt = WarlordEraSystem.IsCivilWar(war) || RulerTraitSystem.IsFounderUnificationWar(war);
        card.XAdd(XRow(LM.Get("war_row_truce"), exempt ? LM.Get("war_truce_exempt")
            : string.Format(LM.Get("war_truce_years"), Math.Max(0, ModClass.WAR_END_YEAR - war.getDuration())), "m"));
        return card;
    }

    private static string HexTone(string hex) => hex switch
    {
        "#65D66E" => "g",
        "#FF6666" => "b",
        _ => "a"
    };

    // 两军对比(按帝国算)：统帅、军团、粮草、军饷、动员、兵败如山倒；左攻右守
    private static JObject WarVersus(War war)
    {
        Kingdom attacker = FrontSystem.Realm(war.main_attacker), defender = FrontSystem.Realm(war.main_defender);
        if (attacker?.data == null || defender?.data == null) return null;
        var card = XCard(LM.Get("war_card_versus"), "k_army");
        card["note"] = LM.Get("war_versus_by_realm") + " · " + NameOf(attacker) + " / " + NameOf(defender);
        void Line(string key, (string text, bool bad) a, (string text, bool bad) d) =>
            card.XAdd(XRow(LM.Get(key), a.text + " / " + d.text, a.bad || d.bad ? "b" : null));
        Line("war_vs_commander", (VsCommander(attacker), false), (VsCommander(defender), false));
        Line("war_vs_corps", (VsCorps(attacker), false), (VsCorps(defender), false));
        Line("war_vs_food", VsFood(attacker), VsFood(defender));
        Line("war_vs_pay", VsPay(attacker), VsPay(defender));
        Line("war_vs_mobilization", (LM.Get("kov_mobilization_" + WarScopeSystem.Level(attacker)), false),
            (LM.Get("kov_mobilization_" + WarScopeSystem.Level(defender)), false));
        bool attackerBroken = FrontCollapse.Collapsing(attacker, defender), defenderBroken = FrontCollapse.Collapsing(defender, attacker);
        Line("war_vs_collapse", (LM.Get(attackerBroken ? "war_vs_collapsing" : "war_vs_holding"), attackerBroken),
            (LM.Get(defenderBroken ? "war_vs_collapsing" : "war_vs_holding"), defenderBroken));
        return card;
    }

    private static string VsCommander(Kingdom realm)
    {
        PersonView commander = WarCommandSystem.CommanderPerson(realm);
        return commander.Alive ? TerminalIntel.Strip($"{WarCommandSystem.TitleOf(realm)} {commander.Name}") : LM.Get("label_none");
    }

    private static string VsCorps(Kingdom realm)
    {
        List<CorpsData> corps = CorpsSystem.Of(realm);
        if (corps.Count == 0) return LM.Get("war_vs_no_corps");
        float strength = corps.Sum(item => item.strength), full = corps.Sum(item => item.full);
        return string.Format(LM.Get("war_vs_corps_value"), corps.Count, full > 0f ? strength / full : 0f);
    }

    private static (string, bool) VsFood(Kingdom realm)
    {
        var data = realm.GetOrCreate();
        if (data.war_food_need <= 0f || data.war_food_short <= 0f) return (LM.Get("war_vs_enough"), false);
        return (string.Format(LM.Get("war_vs_food_short"), data.war_food_short / data.war_food_need), true);
    }

    private static (string, bool) VsPay(Kingdom realm)
    {
        int months = realm.GetOrCreate().corps_unpaid_months;
        return months > 0 ? (string.Format(LM.Get("war_vs_unpaid"), months), true) : (LM.Get("war_vs_paid"), false);
    }

    // 仗还在打：眼下各家战功与两边失地(见 WarMerit)
    private static JObject WarLiveMerit(War war)
    {
        WarMerit.Sheet sheet = WarMerit.Of(war);
        var card = XCard(LM.Get("settle_live_title"), "x_tianxia");
        card["note"] = string.Format(LM.Get("settle_live_header"), Pct(sheet.attackerShare), Pct(sheet.defenderShare));
        foreach ((Kingdom kingdom, bool attack) in WarSide(war, true).Select(kingdom => (kingdom, true))
                     .Concat(WarSide(war, false).Select(kingdom => (kingdom, false)))
                     .OrderByDescending(pair => sheet.Of(pair.kingdom).Total).Take(WarRoomParties))
        {
            WarMerit.Entry entry = sheet.Of(kingdom);
            card.XAdd(XRow(NameOf(kingdom), N0(entry.Total), attack ? "b" : "i",
                $"{LM.Get("settle_live_occupation")} {N0(entry.occupation)} · {LM.Get("settle_live_cities")} {N0(entry.cities)} · " +
                $"{LM.Get("settle_live_kills")} {N0(entry.kills)} · {LM.Get("settle_live_battles")} {N0(entry.battles)}"));
        }
        float defeat = (float)WarPointRules.DefeatShare * 100f;
        card.XAdd(XGauge(string.Format(LM.Get("settle_live_lost"), NameOf(war.main_attacker)), (float)sheet.attackerShare * 100f, 100f,
            Pct(sheet.attackerShare), sheet.attackerShare >= WarPointRules.DefeatShare ? "b" : null, null, defeat));
        card.XAdd(XGauge(string.Format(LM.Get("settle_live_lost"), NameOf(war.main_defender)), (float)sheet.defenderShare * 100f, 100f,
            Pct(sheet.defenderShare), sheet.defenderShare >= WarPointRules.DefeatShare ? "b" : null, null, defeat));
        return card;
    }

    private static string Pct(double share) => Mathf.RoundToInt((float)(share * 100d)) + "%";

    // ───────── 战线 ─────────
    // 这场仗的陆战(军团月结，见 FrontSystem)：交战双方分在这场仗的两边
    private static List<FrontSystem.BattleView> WarBattles(War war)
    {
        var attackers = new HashSet<Kingdom>(WarSide(war, true));
        var defenders = new HashSet<Kingdom>(WarSide(war, false));
        var result = new List<FrontSystem.BattleView>();
        foreach (FrontSystem.BattleView battle in FrontSystem.Battles.Values)
        {
            Kingdom a = World.world.kingdoms.get(battle.attacker_id), d = World.world.kingdoms.get(battle.defender_id);
            if (a == null || d == null) continue;
            if (attackers.Contains(a) && defenders.Contains(d) || defenders.Contains(a) && attackers.Contains(d)) result.Add(battle);
        }
        return result.OrderByDescending(battle => battle.time).ToList();
    }

    private static IEnumerable<JObject> WarFronts(War war)
    {
        if (!CorpsSystem.Enabled)
        {
            yield return XCard(LM.Get("war_page_fronts"), "k_war").XAdd(XNote(LM.Get("war_fronts_no_corps")));
            yield break;
        }
        List<FrontSystem.BattleView> battles = WarBattles(war);
        var attackers = new HashSet<Kingdom>(WarSide(war, true));
        var defenders = new HashSet<Kingdom>(WarSide(war, false));
        List<NavySystem.BattleView> naval = NavySystem.Battles.Values.Where(battle =>
        {
            Kingdom a = World.world.kingdoms.get(battle.attacker_id), d = World.world.kingdoms.get(battle.defender_id);
            return a != null && d != null && (attackers.Contains(a) && defenders.Contains(d) || defenders.Contains(a) && attackers.Contains(d));
        }).OrderByDescending(battle => battle.time).ToList();
        int attackTaken = battles.Where(battle => attackers.Contains(World.world.kingdoms.get(battle.attacker_id))).Sum(battle => battle.taken);
        int defendTaken = battles.Sum(battle => battle.taken) - attackTaken;
        var kpi = XCard(LM.Get("war_page_fronts"), "k_war");
        kpi.XAdd(XTiles(2, new[]
        {
            XTile("k_war", LM.Get("war_kpi_fronts"), battles.Count.ToString(), null, "o"),
            XTile("k_army", LM.Get("war_kpi_push"), string.Format(LM.Get("war_push_value"), attackTaken, defendTaken), null, "b"),
            XTile("m_chart", LM.Get("war_kpi_naval"), naval.Count.ToString(), null, "i"),
            XTile("i_campaign", LM.Get("war_kpi_landing"), battles.Count(battle => battle.landing).ToString(), null, "a")
        }));
        yield return kpi;
        var land = XCard(LM.Get("war_card_land"), "i_city");
        land["note"] = LM.Get("war_land_hint");
        if (battles.Count == 0) land.XAdd(XNote(LM.Get("war_fronts_none")));
        foreach (FrontSystem.BattleView battle in battles.Take(WarRoomBattles))
        {
            City city = World.world.cities.get(battle.city_id);
            if (city?.data == null) continue;
            Kingdom attacker = World.world.kingdoms.get(battle.attacker_id);
            bool ours = attackers.Contains(attacker);
            float odds = Mathf.Clamp01(battle.ratio);
            string tags = WarWeather.Tag(battle.terrain);
            if (battle.wall) tags += " · " + LM.Get(battle.wall_breach ? "war_front_wall_breached" : "war_front_wall");
            if (battle.landing) tags += " · " + LM.Get("war_front_landing");
            string detail = string.Format(LM.Get("war_front_detail"), odds, tags, battle.taken, city.GetOccupiedTileZoneRate(attacker));
            // 条 = 这场仗攻方一边占的胜算(攻城的是守方一边时取反)，同游戏里的条
            land.XAdd(XGauge($"{TerminalIntel.Strip(city.GetCityName())}({NameOf(city.kingdom)})", (ours ? odds : 1f - odds) * 100f, 100f,
                Mathf.RoundToInt(odds * 100f) + "%", ours ? "b" : "i", null, -1f, TerminalIntel.Strip(detail)));
        }
        yield return land;
        if (naval.Count == 0) yield break;
        var sea = XCard(LM.Get("war_card_naval"), "m_chart");
        foreach (NavySystem.BattleView battle in naval.Take(WarRoomBattles))
        {
            Kingdom a = World.world.kingdoms.get(battle.attacker_id), d = World.world.kingdoms.get(battle.defender_id);
            sea.XAdd(XRow(string.Format(LM.Get("war_naval_sides"), a != null ? NameOf(a) : "?", d != null ? NameOf(d) : "?"),
                string.Format(LM.Get("war_naval_value"), battle.attacker_ships, battle.defender_ships, battle.sunk_attacker, battle.sunk_defender), "i"));
        }
        yield return sea;
    }

    // ───────── 双方 ─────────
    private static IEnumerable<JObject> WarParties(War war)
    {
        yield return WarParty(war, true);
        yield return WarParty(war, false);
        var corps = XCard(LM.Get("war_card_corps"), "tk_corps");
        foreach ((CorpsData item, bool attack) in WarRealms(war, true).SelectMany(CorpsSystem.Of).Select(item => (item, true))
                     .Concat(WarRealms(war, false).SelectMany(CorpsSystem.Of).Select(item => (item, false)))
                     .OrderByDescending(pair => pair.item.strength).Take(WarRoomCorps))
        {
            string general = CorpsSystem.GeneralName(item);
            City sector = item.sector_city_id >= 0 ? World.world.cities.get(item.sector_city_id) : null;
            string task = LM.Get("corps_task_" + item.task) + (sector?.data != null ? " " + TerminalIntel.Strip(sector.GetCityName()) : "") +
                          (!string.IsNullOrEmpty(general) ? " · " + TerminalIntel.Strip(general) : "");
            CorpsArmSystem.Arm arm = CorpsArmSystem.Of(item);
            corps.XAdd(XRow(TerminalIntel.Strip(CorpsSystem.Name(item)), $"{WarCount(item.strength)} / {WarCount(item.full)}", attack ? "b" : "i",
                CorpsArmSystem.Name(arm) + " · " + task, "arm_" + arm.ToString().ToLowerInvariant()));
        }
        if (XEmpty(corps)) corps.XAdd(XNote(LM.Get("war_corps_none")));
        yield return corps;
    }

    private static JObject WarParty(War war, bool attackers)
    {
        List<Kingdom> side = WarSide(war, attackers);
        var card = XCard(LM.Get(attackers ? "war_card_attackers" : "war_card_defenders"), "k_mandate", attackers ? "b" : null);
        card["note"] = string.Format(LM.Get("war_party_summary"), side.Sum(kingdom => kingdom.cities?.Count ?? 0), WarCount(WarArmy(war, attackers)));
        Kingdom main = attackers ? war.main_attacker : war.main_defender;
        foreach (Kingdom kingdom in side.Take(WarRoomParties))
            card.XAdd(WithFlag(XRow(NameOf(kingdom), WarCount(WarSituation.SideWarriors(kingdom)), kingdom == main ? "o" : null,
                string.Format(LM.Get("war_party_detail"), WarRole(war, kingdom, attackers), kingdom.cities?.Count ?? 0)), kingdom));
        // 中途退出的、亡于此战的(按战争记下的编号找；国已亡、找不到的只记个数)
        foreach (Kingdom kingdom in WarFormer(attackers ? war.data.past_attackers : war.data.past_defenders).Take(3))
            card.XAdd(XRow(NameOf(kingdom), LM.Get("war_party_left"), "m"));
        List<long> died = (attackers ? war.data.died_attackers : war.data.died_defenders) ?? new List<long>();
        List<Kingdom> named = died.Select(id => World.world.kingdoms.get(id)).Where(kingdom => kingdom?.data != null).Take(3).ToList();
        foreach (Kingdom kingdom in named)
            card.XAdd(XRow(TerminalIntel.Strip(kingdom.data.name ?? ""), LM.Get("war_party_died"), "b"));
        if (died.Count > named.Count) card.XAdd(XRow(LM.Get("war_party_died"), "×" + (died.Count - named.Count), "b"));
        return card;
    }

    // 这一国怎么卷进来的(同 WarDisplay.Role)
    private static string WarRole(War war, Kingdom kingdom, bool attackers)
    {
        Kingdom main = attackers ? war.main_attacker : war.main_defender;
        if (kingdom == main) return LM.Get(attackers ? "war_role_main_attacker" : "war_role_main_defender");
        if (main?.data == null) return LM.Get("war_role_ally");
        Empire empire = main.GetEmpire();
        if (empire != null && kingdom.GetEmpire() == empire) return LM.Get("war_role_member");
        Kingdom overlord = FeudalVassalService.GetOverlord(kingdom);
        if (overlord != null && FrontSystem.Realm(overlord) == FrontSystem.Realm(main)) return LM.Get("war_role_vassal");
        if (FeudalVassalService.GetOverlord(main) == kingdom) return LM.Get("war_role_overlord");
        if (kingdom.hasAlliance() && kingdom.getAlliance() == main.getAlliance()) return LM.Get("war_role_alliance");
        return LM.Get("war_role_ally");
    }

    // ───────── 战报 ─────────
    private static IEnumerable<JObject> WarLog(War war)
    {
        List<WarChronicleEntry> log = war.GetOrCreate().chronicle ?? new List<WarChronicleEntry>();
        var card = XCard(LM.Get("war_card_chronicle"), "a_history");
        card["note"] = string.Format(LM.Get("war_log_count"), log.Count);
        if (log.Count == 0) card.XAdd(XNote(LM.Get("war_log_none")));
        foreach (WarChronicleEntry entry in Enumerable.Reverse(log).Take(WarRoomLog))
            card.XAdd(XRow(TerminalIntel.Strip(entry.text ?? ""), HistoryDateFormatter.GetYear(entry.time), entry.kind switch
            {
                WarChronicle.Declare => "o",
                WarChronicle.City => "b",
                WarChronicle.Commander or WarChronicle.Collapse => "b",
                WarChronicle.Goal => "g",
                WarChronicle.End => "i",
                _ => "m"
            }));
        yield return card;
    }

    // ───────── 结算(只读) ─────────
    private static IEnumerable<JObject> WarSettle(WarSettlementData data)
    {
        Kingdom loser = data != null ? WarSettlement.Loser(data) : null;
        if (data == null || loser?.data == null)
        {
            yield return XCard(LM.Get("war_page_settlement"), "i_seal").XAdd(XNote(LM.Get(data == null ? "settle_pending_hint" : "settle_closed_hint")));
            yield break;
        }
        int month = Math.Min(3, WarSettlement.Months(data) + 1);
        var head = XCard(LM.Get("war_page_settlement"), "i_seal", "o");
        head["note"] = string.Format(LM.Get("settle_header_month"), month) + " · " +
                       string.Format(LM.Get(data.deep ? "settle_header_deep" : "settle_header_shallow"), NameOf(loser));
        head.XAdd(XTrack(new[] { LM.Get("settle_step_claim"), LM.Get("settle_step_rule"), LM.Get("settle_step_effect") }, Math.Min(2, data.stage)));
        int merit = data.victors.Sum(victor => victor.merit), spent = data.claims.Sum(claim => claim.price);
        int left = data.victors.Sum(victor => Math.Max(0, WarSettlement.Left(data, victor.kingdom_id)));
        head.XAdd(XTiles(2, new[]
        {
            XTile("x_tianxia", LM.Get("settle_kpi_merit"), N0(merit), null, "o"),
            XTile("k_cities", LM.Get("settle_kpi_realm"), N0(data.loser_realm), null, "i"),
            XTile("i_ok", LM.Get("settle_kpi_claimed"), N0(spent), null, "g"),
            XTile("tk_money", LM.Get("settle_kpi_left"), N0(left),
                TerminalIntel.Strip(string.Format(LM.Get("settle_tip_left"), MoneyDisplay.Format(WarSettlement.LeftoverMoney(data)))), "a")
        }));
        yield return head;

        var victors = XCard(LM.Get("settle_card_victors"), "k_mandate", "b");
        victors["note"] = string.Format(LM.Get("settle_victors_count"), data.victors.Count);
        // 帝国连同各省一起战胜时一列几十家：没战功、没报所求的(主战胜国除外)并成一行
        bool Listed(SettlementVictor victor) => victor.kingdom_id == data.lead_id || victor.merit > 0 || data.claims.Any(claim => claim.buyer_id == victor.kingdom_id);
        foreach (SettlementVictor victor in data.victors.Where(Listed))
        {
            Kingdom kingdom = World.world.kingdoms.get(victor.kingdom_id);
            if (kingdom?.data == null) continue;
            int own = WarSettlement.Left(data, victor.kingdom_id);
            string name = NameOf(kingdom) + (victor.kingdom_id == data.lead_id ? " " + LM.Get("settle_tag_lead") : "");
            string tip = string.Format(LM.Get("settle_tip_victor"), N0(victor.merit), N0(victor.occupation), N0(victor.cities), N0(victor.kills),
                N0(victor.battles), N0(victor.merit - own)).Replace("\n", " · ");
            victors.XAdd(XRow(name, string.Format(LM.Get("settle_victor_detail"), N0(victor.merit), N0(Math.Max(0, own))),
                victor.kingdom_id == data.lead_id ? "o" : null, tip));
        }
        List<Kingdom> idle = data.victors.Where(victor => !Listed(victor)).Select(victor => World.world.kingdoms.get(victor.kingdom_id))
            .Where(kingdom => kingdom?.data != null).ToList();
        if (idle.Count > 0)
            victors.XAdd(XRow(idle.Count == 1 ? NameOf(idle[0]) : string.Format(LM.Get("corps_chip_realms"), NameOf(idle[0]), idle.Count),
                string.Format(LM.Get("settle_victor_detail"), 0, 0), "m"));
        victors.XAdd(XRow(string.Format(LM.Get("settle_loser_row"), NameOf(loser)),
            string.Format(LM.Get(data.deep ? "settle_lost_deep" : "settle_lost_shallow"), Pct(data.lost_share)), data.deep ? "b" : "m"));
        yield return victors;

        // 各家所求(只读；改所求、裁定在游戏里的结算页)：列出来的那几家
        foreach (SettlementVictor victor in data.victors.Where(Listed))
        {
            Kingdom buyer = World.world.kingdoms.get(victor.kingdom_id);
            if (buyer?.data == null) continue;
            List<SettlementClaim> claims = data.claims.Where(claim => claim.buyer_id == victor.kingdom_id).ToList();
            var card = XCard(string.Format(LM.Get("settle_card_claims"), NameOf(buyer)), "i_title");
            card["note"] = string.Format(LM.Get("peace_items"), claims.Count);
            if (claims.Count == 0) card.XAdd(XNote(string.Format(LM.Get("settle_claims_none"), NameOf(buyer))));
            foreach (SettlementClaim claim in claims)
            {
                (string label, string tag, string _) = WarSettlement.Label(data, claim);
                string sub = TerminalIntel.Strip(tag ?? "");
                if (claim.added) sub = (sub.Length > 0 ? sub + " · " : "") + LM.Get("peace_tag_new");
                card.XAdd(XRow(TerminalIntel.Strip(label ?? ""), N0(claim.price), claim.goal ? "o" : null, sub.Length > 0 ? sub : null));
            }
            int used = WarSettlement.Spent(data.claims, victor.kingdom_id);
            card.XAdd(XRow(LM.Get("settle_spent"), $"{N0(used)} / {N0(victor.merit)}", used > victor.merit ? "b" : "o"));
            yield return card;
        }
        if (data.rulings.Count == 0) yield break;
        var rulings = XCard(LM.Get("settle_card_rulings"), "g_law");
        foreach (string ruling in data.rulings) rulings.XAdd(XNote(TerminalIntel.Strip(ruling)));
        yield return rulings;
    }
}
