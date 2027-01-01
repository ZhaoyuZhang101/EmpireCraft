using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 开盘模式的兵与和(用户 2027-01-01)：
//   · 军队：有人领着的国与同它们交战的国，各军大家共用一份(同地图，见 OpenPublic)；往哪去只告诉自己人；
//   · 征兵：兵源最多的一座城组建一军，钱从国库出(同军事页"组建新军")；派兵：指一支军、点一处，就是一道手令(CorpsDirectOrders)；
//   · 战争结算：交战中随时能摆，借议和台(PeaceTable)的条款与折价，只留土地、银钱、物产；电脑管的国照天平答应，
//     有人领着的递过去问，对方手机只在顶上提一句，点开才看。不受最短战期限制
public static partial class TerminalHost
{
    private static volatile OpenShot _openArmies;
    private static float _openArmyAt;

    private static void RunOpenArmies(float now)
    {
        if (now < _openArmyAt || OpenPresent == 0) return;
        _openArmyAt = now + OpenModeRules.Config.army_seconds;
        var shown = new HashSet<long>(OpenHolders.Keys);
        foreach ((long a, long b) in _openFoesNow)
        {
            if (Held(a)) shown.Add(b);
            if (Held(b)) shown.Add(a);
        }
        int height = World.world.zone_calculator.zones_total_y;
        var found = new List<(float men, JArray row)>();
        if (CorpsSystem.Enabled && shown.Count > 0)
            foreach (Kingdom kingdom in World.world.kingdoms)
            {
                if (kingdom?.data == null || kingdom.isRekt() || OpenHead(kingdom) is not { } head || !shown.Contains(head.id)) continue;
                foreach (CorpsData corps in CorpsSystem.Of(kingdom))
                {
                    if (corps.strength < 1f || CorpsSystem.Zone(corps) is not { } zone) continue;
                    found.Add((corps.strength, new JArray(corps.id.ToString(), head.id.ToString(), zone.x + 0.5, height - 0.5 - zone.y, Coarse(corps.strength),
                        (int)FrontSystem.PoseOf(kingdom, corps), CorpsArmSystem.Of(corps).ToString().ToLowerInvariant(), (int)CorpsIdentity.Of(kingdom, corps),
                        Mathf.RoundToInt(corps.org / 10f) * 10, Mathf.RoundToInt(Mathf.Clamp01(corps.strength / Mathf.Max(1f, corps.full)) * 10f) * 10)));
                }
            }
        string body = new JArray(found.OrderByDescending(each => each.men).Take(OpenModeRules.Config.armies).Select(each => each.row)).ToString(Newtonsoft.Json.Formatting.None);
        if (_openArmies?.Body == body) return;
        int stamp = ++_openStamp;
        _openArmies = new OpenShot { Stamp = stamp, Body = body, Json = "{\"stamp\":" + stamp + ",\"rows\":" + body + "}" };
    }

    // ───────── 征兵、派兵 ─────────
    // 征不了的缘由：网页照 x_levy_… 出字
    private static string LevyBlock(Kingdom realm, out City home)
    {
        home = CorpsSystem.Enabled ? CorpsSystem.ManualSeats(realm, 1).FirstOrDefault() : null;
        if (home == null) return "levy_no";
        string why = CorpsSystem.ManualBlocker(realm, home, true);
        return why == null ? null : LevyWhy(why);
    }

    private static string LevyWhy(string key) => key switch
    {
        "corps_manual_no_money" => "levy_money",
        "corps_manual_limit" => "levy_limit",
        "corps_manual_no_people" or "corps_manual_no_recruits" => "levy_people",
        _ => "levy_no"
    };

    private static JObject LevyJson(Kingdom realm)
    {
        string why = LevyBlock(realm, out City home);
        var json = new JObject();
        if (why != null) json["why"] = why;
        if (home != null)
        {
            json["n"] = Coarse(CorpsSystem.ManualSize(realm, home));
            json["cost"] = CorpsSystem.ManualCost(realm, home);
        }
        return json;
    }

    private static string OpenLevy(Seat seat, Kingdom realm)
    {
        string why = LevyBlock(realm, out City home);
        if (why != null) return why;
        CorpsData corps = CorpsSystem.RaiseManual(realm, home, true);
        if (corps == null) return LevyWhy(CorpsSystem.LastManualFailure);
        OpenNote(seat, "levied", true, home.GetCityName(), Coarse(corps.strength).ToString());
        _openArmyAt = 0f;
        return null;
    }

    private static IEnumerable<(Kingdom kingdom, CorpsData corps)> OpenCorps(Kingdom realm) =>
        Camp(realm).SelectMany(each => CorpsSystem.Of(each).Select(corps => (each, corps)));

    // 本国各军正往哪去：军的编号 → 格子；奉着手令的第三项是 1
    private static JObject OpenRoutes(Kingdom realm)
    {
        var routes = new JObject();
        int height = World.world.zone_calculator.zones_total_y;
        foreach ((Kingdom kingdom, CorpsData corps) in OpenCorps(realm))
        {
            City goal = CorpsDirectOrders.Target(kingdom, corps);
            TileZone to = goal?.getTile()?.zone ?? (corps.target_zone_id == corps.zone_id ? null : CorpsSystem.ZoneById(corps.target_zone_id));
            if (to != null) routes[corps.id.ToString()] = new JArray(to.x + 0.5, height - 0.5 - to.y, goal == null ? 0 : 1);
        }
        return routes;
    }

    // at 是地图上第几格(行 0 在上)，ids 是逗号隔开的各军
    private static string OpenMarch(Seat seat, Kingdom realm, long at, string ids)
    {
        ZoneCalculator calc = World.world.zone_calculator;
        int width = calc.zones_total_x, height = calc.zones_total_y;
        if (at < 0 || at >= (long)width * height) return "march";
        TileZone zone = calc.getZone((int)(at % width), height - 1 - (int)(at / width));
        if (zone == null) return "march";
        var wanted = new HashSet<string>((ids ?? "").Split(','));
        City goal = null;
        int sent = 0;
        foreach ((Kingdom kingdom, CorpsData corps) in OpenCorps(realm).ToList())
        {
            if (!wanted.Contains(corps.id.ToString())) continue;
            goal = MarchGoal(kingdom, zone);
            if (goal == null) return "march";
            CorpsDirectOrders.Set(corps, goal);
            sent++;
        }
        if (sent == 0) return "gone";
        OpenNote(seat, "marched", true, goal.GetCityName());
        return null;
    }

    // 点的那一格是哪座城；点在野地、水里的取近处去得了的一座
    private static City MarchGoal(Kingdom kingdom, TileZone zone)
    {
        bool May(City city) => city?.data != null && !city.isRekt() && city.kingdom?.data != null &&
                               (CorpsDirectOrders.Ours(kingdom, city.kingdom) || FrontSystem.Hostile(kingdom, city.kingdom));
        if (zone.city?.data != null && !zone.city.isRekt()) return May(zone.city) ? zone.city : null;
        return World.world.cities.list.Where(May).Select(city => (city, seat: city.getTile()?.zone)).Where(each => each.seat != null)
            .Select(each => (each.city, far: CorpsSystem.ZoneDistance(each.seat, zone))).Where(each => each.far <= OpenModeRules.Config.march_near)
            .OrderBy(each => each.far).Select(each => each.city).FirstOrDefault();
    }

    private static string OpenRecall(Seat seat, Kingdom realm, string ids)
    {
        var wanted = new HashSet<string>((ids ?? "").Split(','));
        foreach ((Kingdom _, CorpsData corps) in OpenCorps(realm))
            if (wanted.Contains(corps.id.ToString())) CorpsDirectOrders.Clear(corps);
        OpenNote(seat, "recalled", true);
        return null;
    }

    // ───────── 战争结算 ─────────
    private static War DeskWar(Kingdom realm, Kingdom other) => World.world.wars.list.FirstOrDefault(war => PeaceTable.Usable(war) &&
        (OpenHead(war.main_attacker) == realm && OpenHead(war.main_defender) == other || OpenHead(war.main_defender) == realm && OpenHead(war.main_attacker) == other));

    private static Kingdom OtherSide(War war, Kingdom realm) => OpenHead(war.main_attacker) == realm ? war.main_defender : war.main_attacker;

    private static bool OnDesk(PeaceTerm term) => term.IsCity || term.kind is PeaceTermKind.Indemnity or PeaceTermKind.Tribute;

    private static IEnumerable<PeaceTerm> DeskOptions(War war, bool byAttacker) =>
        PeaceTable.Options(war, byAttacker).Where(option => option.reason == null && OnDesk(option.term)).Select(option => option.term);

    private static PeaceDeal DeskDeal(Seat seat, Kingdom realm, War war)
    {
        bool fresh = !PeaceDrafts.GetOrCreateValue(seat).ContainsKey(war.data.id);
        PeaceDeal deal = SeatDraft(seat, war);
        // 头一回打开：先摆一份两边都肯的
        if (fresh) PeaceTable.BalanceWith(war, deal, OnDesk, OtherSide(war, realm));
        return deal;
    }

    // op：desk 打开、term 加撤一项、even 凑到两边都肯、offer 提出
    private static string OpenDesk(Seat seat, Kingdom realm, Kingdom other, string op, string key)
    {
        War war = DeskWar(realm, other);
        if (war == null) return "no_war";
        PeaceDeal deal = DeskDeal(seat, realm, war);
        if (op == "term")
        {
            PeaceTerm term = DeskOptions(war, true).Concat(DeskOptions(war, false)).FirstOrDefault(each => each.Key == key);
            if (term != null && deal.terms.RemoveAll(each => each.Key == key) == 0)
            {
                deal.terms.RemoveAll(each => each.Slot == term.Slot);
                deal.terms.Add(term.Copy());
            }
        }
        else if (op == "even")
        {
            PeaceTable.BalanceWith(war, deal, OnDesk, OtherSide(war, realm));
        }
        else if (op == "offer") return OpenSettle(seat, realm, other, war, deal, false);
        seat.Open.DeskStamp = ++_openId;
        seat.Open.DeskJson = DeskJson(seat, realm, other, war, deal).ToString(Newtonsoft.Json.Formatting.None);
        seat.NextState = 0f;
        return null;
    }

    private static JObject DeskJson(Seat seat, Kingdom realm, Kingdom other, War war, PeaceDeal deal)
    {
        bool attacker = OpenHead(war.main_attacker) == realm;
        PeaceBasis basis = PeaceTable.Basis(war);
        (PeaceOpinion a, PeaceOpinion d) = PeaceTable.Evaluate(war, deal, basis);
        PeaceOpinion mine = attacker ? a : d, theirs = attacker ? d : a;
        JArray Side(bool byAttacker)
        {
            int cities = 0;
            var rows = new JArray();
            var seen = new HashSet<string>();
            foreach (PeaceTerm term in deal.terms.Where(term => term.by_attacker == byAttacker)
                         .Concat(DeskOptions(war, byAttacker).Where(term => !deal.Has(term))))
            {
                bool on = deal.Has(term);
                if (term.IsCity && ++cities > OpenModeRules.Config.desk_cities && !on) continue;
                string label = DeskLabel(war, term);
                // 国库空的拿不出赔款；几档赔款一个数的只列一条
                if (!on && PeaceTable.Value(war, term, basis) <= 0 || !seen.Add(label)) continue;
                rows.Add(new JObject
                {
                    ["key"] = term.Key, ["n"] = label, ["i"] = term.IsCity ? "city" : term.kind == PeaceTermKind.Indemnity ? "gold" : "ore",
                    ["v"] = PeaceTable.Value(war, term, basis), ["on"] = on ? 1 : 0
                });
            }
            return rows;
        }
        return new JObject
        {
            ["stamp"] = seat.Open.DeskStamp, ["foe"] = other.id.ToString(), ["give"] = Side(attacker), ["take"] = Side(!attacker),
            // 正的是本国占上风
            ["lead"] = theirs.standing, ["ok"] = theirs.Accepts, ["mine"] = mine.Accepts, ["ask"] = OpenHolders.ContainsKey(other.id)
        };
    }

    private static string DeskLabel(War war, PeaceTerm term) => TerminalIntel.Strip(
        term.kind == PeaceTermKind.City && World.world.cities.get(term.city_id) is { } city ? city.GetCityName() : PeaceTable.Label(war, term).label ?? "");

    private static string OpenSettle(Seat seat, Kingdom realm, Kingdom other, War war, PeaceDeal deal, bool agreed)
    {
        OpenHolders.TryGetValue(other.id, out Seat host);
        if (host != null && !agreed)
        {
            // 又提一回的顶掉前一回
            host.Open.Asks.RemoveAll(ask => ask.From == seat.Token && ask.Kind == "peace");
            bool mine = OpenHead(war.main_attacker) == realm;
            return OpenSend(seat, host, realm, "peace", -1L, true, ask =>
            {
                ask.Terms = string.Join("|", deal.terms.Select(term => term.Key));
                ask.Get = new JArray(deal.terms.Where(term => term.by_attacker == mine).Select(term => DeskLabel(war, term)));
                ask.Lose = new JArray(deal.terms.Where(term => term.by_attacker != mine).Select(term => DeskLabel(war, term)));
            });
        }
        string summary = TerminalIntel.Strip(PeaceTable.Describe(war, deal));
        if (!MembershipCooldown.ByGod(() => PeaceTable.SignDeal(war, deal, agreed ? null : OtherSide(war, realm)))) return "refused";
        PeaceDrafts.GetOrCreateValue(seat).Remove(war.data.id);
        _openFoesNow.Remove(OpenPair(realm.id, other.id));
        if (!realm.isRekt() && !other.isRekt()) SetTruce(realm, other, 1);
        OpenNote(seat, "settled", true, OpenName(other), summary);
        if (host != null) OpenNote(host, "settled", true, OpenName(realm), summary);
        return null;
    }

    // 应下：条款照眼下重新认一遍，城已易主、银钱不够的自然没了
    private static string OpenAccept(Seat from, Kingdom sender, Kingdom realm, string terms)
    {
        War war = DeskWar(sender, realm);
        if (war == null) return "no_war";
        var keys = new HashSet<string>(terms.Split('|'));
        var deal = new PeaceDeal();
        foreach (PeaceTerm term in DeskOptions(war, true).Concat(DeskOptions(war, false)))
            if (keys.Contains(term.Key) && !deal.Has(term)) deal.terms.Add(term.Copy());
        return OpenSettle(from, sender, realm, war, deal, true);
    }
}
