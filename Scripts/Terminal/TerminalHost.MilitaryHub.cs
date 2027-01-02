using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 军务按手机竖屏重做(用户 2026-12-08 "照这个做""并进军务")：国势里一屏总览——总兵力与满编、几个状态小签、正在打的仗
// (双方国旗、拉锯条、战局)、军团/将领/兵种建制/纪事四个入口、组建新军；原来单独的「战事」一节并进来。
// 入口点进去才向游戏要(/api/military)：军团名单(可筛出征、驻防、缺额)、一支军团、将领、兵种建制与海军、纪事。
// 字里能由手机拼的(几城几年)只给数，手机按语言拼
public static partial class TerminalHost
{
    private static readonly HashSet<string> MilPages = new() { "corps", "corp", "generals", "mix", "log" };
    private static readonly ConcurrentDictionary<string, bool> MilWant = new();
    private static readonly ConcurrentDictionary<string, string> MilReady = new();

    private static TerminalServer.Reply MilitaryReply(Seat seat, string body)
    {
        string page = Field(body, "page") ?? "corps";
        string id = Field(body, "id") ?? "";
        if (!MilPages.Contains(page)) return TerminalServer.Reply.Error(400, "bad_request");
        string key = seat.Token + "|" + page + "|" + id;
        if (MilReady.TryRemove(key, out string built)) return TerminalServer.Reply.Json(built);
        if (MilWant.Count < 32 && MilWant.TryAdd(key, true))
            Commands.Enqueue(() =>
            {
                MilWant.TryRemove(key, out _);
                if (MilReady.Count > 64) MilReady.Clear();
                try
                {
                    MilReady[key] = MilPage(seat, page, id).ToString(Newtonsoft.Json.Formatting.None);
                }
                catch (Exception exception)
                {
                    NeoModLoader.services.LogService.LogWarning($"[EmpireCraft][终端] 备军务页出错: {exception.Message}");
                    MilReady[key] = new JObject { ["ready"] = true, ["gone"] = true, ["note"] = LM.Get("kov_gone") }.ToString(Newtonsoft.Json.Formatting.None);
                }
            });
        return TerminalServer.Reply.Json("{\"ready\":false}");
    }

    private static List<Kingdom> MilRealms(Seat seat)
    {
        Kingdom realm = seat.Realm;
        Empire empire = OwnEmpire(seat);
        return empire != null
            ? empire.kingdoms_list.Where(kingdom => kingdom?.data != null && !kingdom.isRekt()).OrderBy(kingdom => kingdom == realm ? 0 : 1).ToList()
            : new List<Kingdom> { realm };
    }

    // ───────── 总览(随状态一起送) ─────────
    private static JObject MilitaryJson(Seat seat)
    {
        Kingdom realm = seat.Realm;
        if (realm?.data == null) return null;
        if (!CorpsSystem.Enabled) return new JObject { ["off"] = LM.Get("corps_disabled_hint") };
        List<Kingdom> realms = MilRealms(seat);
        var all = realms.SelectMany(kingdom => CorpsSystem.Of(kingdom).Select(corps => (kingdom, corps))).ToList();
        float strength = all.Sum(entry => entry.corps.strength), full = all.Sum(entry => entry.corps.full);
        float org = all.Count == 0 ? 0f : all.Average(entry => entry.corps.org);
        long pay = realms.Sum(kingdom => CorpsSystem.MonthlyBill(kingdom)) * 12L;
        var json = new JObject
        {
            ["str"] = Mathf.RoundToInt(strength), ["full"] = Mathf.RoundToInt(full),
            ["strT"] = CorpsSystem.ShortStrength(strength), ["gapT"] = CorpsSystem.ShortStrength(Mathf.Max(0f, full - strength)),
            ["payT"] = MoneyDisplay.Format(pay)
        };
        // 状态小签：战时/承平、动员、军饷、粮草、组织度
        var tags = new JArray();
        void Tag(string text, string tone) => tags.Add(new JObject { ["t"] = text, ["tone"] = tone });
        bool war = CorpsSystem.IsAtWar(realm);
        Tag(LM.Get(war ? "kingdom_military_war" : "kingdom_military_peace"), war ? "b" : "g");
        Tag(LM.Get("kov_mobilization_" + WarScopeSystem.Level(realm)), null);
        (string payText, bool unpaid) = VsPay(realm);
        Tag(TerminalIntel.Strip(payText), unpaid ? "b" : "g");
        (string foodText, bool hungry) = VsFood(realm);
        Tag(TerminalIntel.Strip(foodText), hungry ? "b" : "g");
        Tag(LM.Get("corps_col_org") + " " + Mathf.RoundToInt(org), org < 40f ? "b" : null);
        json["tags"] = tags;
        string season = WarWeather.SeasonLine();
        if (season != null) json["season"] = TerminalIntel.Strip(string.Format(LM.Get("corps_season_line"), season));
        json["wars"] = MilWars(seat, realms);
        json["corps"] = new JObject
        {
            ["n"] = all.Count, ["low"] = all.Count(entry => entry.corps.strength < entry.corps.full * 0.5f),
            ["out"] = all.Count(entry => entry.corps.task is "attack" or "march")
        };
        PersonView commander = WarCommandSystem.CommanderPerson(realm);
        json["gens"] = new JObject
        {
            ["n"] = all.Count(entry => CorpsSystem.HasGeneral(entry.corps)),
            ["chief"] = commander.Alive ? TerminalIntel.Strip($"{WarCommandSystem.TitleOf(realm)} {commander.Name}") : null
        };
        var mix = new JArray();
        foreach (var group in all.GroupBy(entry => CorpsArmSystem.Of(entry.corps)).OrderByDescending(group => group.Sum(entry => entry.corps.strength)).Take(6))
            mix.Add(new JObject { ["t"] = CorpsArmSystem.Name(group.Key), ["v"] = Mathf.RoundToInt(group.Sum(entry => entry.corps.strength)) });
        json["mix"] = mix;
        var log = realms.SelectMany(FrontSystem.LogOf).OrderByDescending(entry => entry.time).ToList();
        if (log.Count > 0)
            json["log"] = new JObject
            {
                ["peek"] = TerminalIntel.Strip(log[0].text), ["n"] = log.Count(entry => Date.getYearsSince(entry.time) <= 0),
                ["ago"] = Math.Max(0, Date.getYearsSince(log[0].time))
            };
        int fleets = realms.Sum(kingdom => NavySystem.Of(kingdom).Count(fleet => fleet.warships + fleet.transports > 0));
        if (fleets > 0) json["navy"] = fleets;
        // 组建新军：接施政里现成的政令 recruit(一个月后在驻地组建，钱从国库出)
        var recruit = new JArray();
        foreach (City seatCity in CorpsSystem.ManualSeats(realm, MilRecruitSeats))
        {
            string blocker = CorpsSystem.ManualBlocker(realm, seatCity, true);
            var act = new JObject
            {
                ["id"] = "recruit", ["target"] = seatCity.getID().ToString(), ["label"] = TerminalIntel.Strip(seatCity.GetCityName()),
                ["size"] = CorpsSystem.ShortStrength(CorpsSystem.ManualSize(realm, seatCity)),
                ["cost"] = MoneyDisplay.Format(CorpsSystem.ManualCost(realm, seatCity))
            };
            if (blocker != null) act["off"] = LM.Get(blocker);
            recruit.Add(act);
        }
        json["recruit"] = recruit;
        json["manual"] = new JArray(CorpsSystem.ManualCount(realm), CorpsSystem.ManualLimit(realm));
        return json;
    }

    // 正在打的仗：双方(国旗、兵力)、本国在哪边、战局、目标几城拿下了几城、打了几年、几年后强制停战；在分战果的另列
    private static JArray MilWars(Seat seat, List<Kingdom> realms)
    {
        var list = new JArray();
        foreach (War war in realms.SelectMany(kingdom => kingdom.getWars()).Where(war => war?.data != null && !war.hasEnded())
                     .Distinct().OrderByDescending(war => war.data.created_time).Take(10))
        {
            bool attacking = realms.Any(kingdom => war.isAttacker(kingdom));
            (string standing, string tone) = WarStanding(war);
            var row = new JObject
            {
                ["id"] = war.data.id.ToString(), ["name"] = TerminalIntel.Strip(war.data.name ?? ""), ["ours"] = attacking ? "a" : "d",
                ["a"] = MilSide(war, true), ["d"] = MilSide(war, false), ["st"] = standing, ["tone"] = tone,
                ["years"] = war.getDuration()
            };
            WarExtension.WarExtraData data = war.GetOrCreate();
            List<City> targets = WarCatalog.Cities(data).Where(city => city?.data != null).ToList();
            City main = WarObjective.Main(data);
            if (main?.data != null && !targets.Contains(main)) targets.Insert(0, main);
            if (targets.Count > 0)
                row["goal"] = new JArray(targets.Count(city => WarObjective.HeldShareOf(war, city) >= 1f), targets.Count);
            if (!(WarlordEraSystem.IsCivilWar(war) || RulerTraitSystem.IsFounderUnificationWar(war)))
                row["truce"] = Math.Max(0, ModClass.WAR_END_YEAR - war.getDuration());
            if (PeaceTable.Usable(war) && realms.Contains(war.main_attacker) || PeaceTable.Usable(war) && realms.Contains(war.main_defender))
                row["table"] = true;
            list.Add(row);
        }
        foreach (WarSettlementData settling in WarSettlement.Involving(realms))
        {
            bool won = realms.Any(kingdom => settling.victors.Any(victor => victor.kingdom_id == kingdom.id));
            list.Add(new JObject
            {
                ["id"] = settling.war_id.ToString(), ["name"] = TerminalIntel.Strip(settling.war_name ?? ""), ["settle"] = true, ["won"] = won,
                ["month"] = Math.Min(3, WarSettlement.Months(settling) + 1)
            });
        }
        return list;
    }

    private static JObject MilSide(War war, bool attackers)
    {
        Kingdom main = attackers ? war.main_attacker : war.main_defender;
        var side = new JObject
        {
            ["n"] = AdminRealmName(main), ["v"] = Mathf.RoundToInt(WarArmy(war, attackers)), ["vT"] = WarCount(WarArmy(war, attackers)),
            ["c"] = main?.data == null ? null : Hex(RealmMiniMap.KingdomColor(main))
        };
        return WithFlag(side, main);
    }

    // ───────── 点进去的页 ─────────
    private static JObject MilPage(Seat seat, string page, string id)
    {
        if (!WorldReady() || !seat.Held || seat.Realm?.data == null) return new JObject { ["ready"] = true, ["gone"] = true, ["note"] = LM.Get("kov_gone") };
        List<Kingdom> realms = MilRealms(seat);
        var all = realms.SelectMany(kingdom => CorpsSystem.Of(kingdom).Select(corps => (kingdom, corps))).ToList();
        var json = new JObject { ["ready"] = true, ["page"] = page };
        switch (page)
        {
            case "corps":
                var rows = new JArray();
                foreach ((Kingdom kingdom, CorpsData corps) in all.OrderBy(entry => entry.kingdom == seat.Realm ? 0 : 1)
                             .ThenBy(entry => entry.corps.militia).ThenBy(entry => entry.corps.serial))
                    rows.Add(MilCorpsRow(kingdom, corps, realms.Count > 1));
                json["rows"] = rows;
                break;
            case "corp":
                long.TryParse(id, out long corpsId);
                (Kingdom owner, CorpsData one) = all.FirstOrDefault(entry => entry.corps.id == corpsId);
                if (one == null) return new JObject { ["ready"] = true, ["gone"] = true, ["note"] = LM.Get("kov_gone") };
                json["corp"] = MilCorpsDetail(seat, owner, one);
                break;
            case "generals":
                json["cards"] = new JArray(MilGenerals(seat.Realm, all));
                break;
            case "mix":
                json["cards"] = new JArray(new[] { MilMix(all), MilNavy(realms) }.Where(card => card != null));
                break;
            case "log":
                json["cards"] = new JArray(MilLogCard(realms));
                break;
        }
        return json;
    }

    private static JObject MilCorpsRow(Kingdom kingdom, CorpsData corps, bool several)
    {
        CorpsArmSystem.Arm arm = CorpsArmSystem.Of(corps);
        var row = new JObject
        {
            ["id"] = corps.id.ToString(), ["name"] = TerminalIntel.Strip(CorpsSystem.Name(corps)), ["arm"] = "arm_" + arm.ToString().ToLowerInvariant(),
            ["armT"] = CorpsArmSystem.Name(arm), ["task"] = corps.task, ["taskT"] = MilTask(kingdom, corps),
            ["str"] = Mathf.RoundToInt(corps.strength), ["full"] = Mathf.RoundToInt(corps.full),
            ["strT"] = CorpsSystem.ShortStrength(corps.strength), ["fullT"] = CorpsSystem.ShortStrength(corps.full), ["org"] = Mathf.RoundToInt(corps.org)
        };
        if (FormationSystem.Def(corps.formation) is FormationDef def)
            row["form"] = TerminalIntel.Strip(FormationSystem.DisplayName(def)) + (RegularArmy.Is(corps) ? " · " + RegularArmy.GradeName(corps) : "");
        if (CorpsVeterancy.Tier(corps) > 0) row["vet"] = CorpsVeterancy.TierName(corps);
        if (corps.pocket_months > 0) row["pocket"] = corps.pocket_months;
        if (several) row["k"] = NameOf(kingdom);
        string general = CorpsSystem.GeneralName(corps);
        if (!string.IsNullOrEmpty(general)) row["gen"] = TerminalIntel.Strip(general);
        return row;
    }

    private static JObject MilCorpsDetail(Seat seat, Kingdom kingdom, CorpsData corps)
    {
        JObject row = MilCorpsRow(kingdom, corps, kingdom != seat.Realm);
        if (CorpsSystem.Home(corps) is City home) row["home"] = TerminalIntel.Strip(home.GetCityName());
        City focus = (corps.sector_city_id >= 0 ? World.world.cities.get(corps.sector_city_id) : null) ?? CorpsSystem.Home(corps);
        if (focus?.data != null && !focus.isRekt()) row["city"] = focus.getID().ToString();
        PersonView general = CorpsSystem.GeneralView(corps);
        if (general.Exists)
        {
            var who = new JObject { ["name"] = TerminalIntel.Strip(general.Name), ["age"] = Math.Max(0, general.Age) };
            if (general.Id > 0) who["pid"] = general.Id.ToString();
            string look = Look(general, kingdom);
            if (look != null) who["look"] = look;
            row["general"] = who;
        }
        // 这支军的纪事：本国军团纪事里提到它番号的几条
        string name = TerminalIntel.Strip(CorpsSystem.Name(corps));
        var log = new JArray();
        foreach ((double time, string text) in FrontSystem.LogOf(kingdom).OrderByDescending(entry => entry.time))
        {
            string line = TerminalIntel.Strip(text);
            if (!line.Contains(name)) continue;
            log.Add(new JObject { ["t"] = line, ["ago"] = Math.Max(0, Date.getYearsSince(time)) });
            if (log.Count >= 6) break;
        }
        row["log"] = log;
        // 裁撤：自家本国的、不在打仗的才行(政令 fiscal:disband:)
        if (kingdom == seat.Realm)
        {
            if (Idle(corps)) row["disband"] = "fiscal:disband:" + corps.id;
            else row["noDisband"] = LM.Get("corps_task_" + corps.task);
        }
        return row;
    }
}
