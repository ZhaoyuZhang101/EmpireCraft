using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Diagnostics;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 本人在哪(用户 2026-12-10 "这个核心的个人角色最好能在地图上显示自己的位置""有代入感一点""包括领兵打仗也需要有图示")：
// 做皇子、世家子弟、边将时(席位不领国)，身份页多一页舆图，图上站着本人的立绘小像：
//   · 皇子在京(父皇的都城)，就藩了在封地，圈禁了在京城禁中；
//   · 世家子弟白身、入仕在郡望(宗族的祖籍城)，做县令郡守在任上的城，侍郎以上在京；
//   · 边将跟着所统的军走(同游戏兵牌的位置)：行军画去向，交战画出战事(哪座城、胜算、攻守兵力)。
// 随军情一起报(self)，同报本国与交战之敌的军、天下各处的交战牌子、皇帝教宗标记。全图没有迷雾(同选人页)，
// 别国的军只给个大概兵数；军令一概不给(席位不领国)
public static partial class TerminalHost
{
    private const float PersonaArmySeconds = 2f;

    private static bool PersonaMode(Seat seat) => PrinceMode(seat) || GentryMode(seat) || GeneralMode(seat) || OfficialMode(seat) || LifeMode(seat);

    private static void RunPersonaArmies(Seat seat, float now)
    {
        if (seat.Held || seat.MapCells == null || !PersonaMode(seat)) return;
        if (seat.ArmySnapshot != null && (!seat.Watched || now < seat.NextArmy)) return;
        seat.NextArmy = now + PersonaArmySeconds;
        using var profile = FrameProfiler.Measure("终端·本人所在");
        JObject self = SelfMarker(seat, out Kingdom side, out CorpsData mine);
        JArray armies = side == null ? new JArray() : PersonaArmies(seat, side, mine);
        JArray battles = SeeBattles(seat, false, side ?? seat.Realm);
        foreach (JToken battle in battles)
            if (battle is JObject row) row.Remove("w");
        JArray crowns = SeeCrowns(seat, true);
        string text = (self?.ToString(Newtonsoft.Json.Formatting.None) ?? "") + armies.ToString(Newtonsoft.Json.Formatting.None) +
                      battles.ToString(Newtonsoft.Json.Formatting.None) + crowns.ToString(Newtonsoft.Json.Formatting.None);
        // 都没动：不算新军情，手机不用再取
        if (seat.ArmySnapshot != null && text == seat.ArmySeenText) return;
        seat.ArmySeenText = text;
        // 回头领了国：本朝军情从头看(见 RunArmies)
        seat.ArmySeen = null;
        var report = new JObject
        {
            ["ready"] = true, ["at"] = MonthNow(), ["every"] = 0, ["armies"] = armies, ["battles"] = battles, ["crowns"] = crowns,
            ["writs"] = new JArray(), ["orders"] = new JObject()
        };
        if (self != null) report["self"] = self;
        seat.ArmySnapshot = new ArmyReport(++seat.ArmyStamp, report);
    }

    // 本人的标记：x、y 站在哪；what 在做什么(court 在京、fief 就藩、confined 圈禁、seat 居乡、post 在任、camp 驻军、march 行军、
    // fight 交战、sea 渡海、idle 闲居)；at 哪座城；r 哪一国(总图上的编号)；corps 所统的军(去向、几月到)；fight 在打的那一仗
    private static JObject SelfMarker(Seat seat, out Kingdom side, out CorpsData mine)
    {
        side = null;
        mine = null;
        PersonView me;
        string role, title, what;
        City at = null;
        if (GeneralMode(seat))
        {
            me = GeneralOf(seat);
            GeneralRecord record = GeneralBook.Of(me);
            if (!me.Alive || record == null) return null;
            role = "general";
            title = LM.Get("terminal_general_post_" + Mathf.Clamp(record.post, 0, GeneralMaxPost));
            mine = CorpsSystem.CorpsOf(me);
            if (mine != null && mine.strength < 1f) mine = null;
            side = CorpsRealm(mine) ?? me.Kingdom;
            what = "idle";
            if (mine == null) at = me.City ?? side?.capital;
        }
        else if (OfficialMode(seat))
        {
            // 官员(见 TerminalHost.Official)：地方官在任上的城，京官在京，闲居的在家
            me = OfficialOf(seat);
            if (!me.Alive) return null;
            role = "official";
            string kind = OfficialPost(me, out OfficeObject office, out City seatCity, out Kingdom home, out Empire court);
            title = kind == "idle" ? "" : OfficialPostName(office, seatCity);
            side = home ?? me.Kingdom;
            if (kind == "city") { what = "post"; at = seatCity; }
            else if (kind == "court") { what = "court"; at = court?.CoreKingdom?.capital ?? side?.capital ?? me.City; }
            else { what = "idle"; at = me.City ?? side?.capital; }
        }
        else if (LifeMode(seat))
        {
            // 后宫在京、城主在任、闲居在乡(见 TerminalHost.Life)
            LifeScene scene = LifeSceneOf(seat);
            if (scene == null) return null;
            me = scene.Me;
            role = scene.Role;
            title = LifeTitle(scene);
            side = scene.Realm;
            what = role == "consort" ? "court" : role == "mayor" ? "post" : "idle";
            at = role == "consort" ? side?.capital : scene.City;
        }
        else if (PrinceMode(seat))
        {
            me = PrinceOf(seat);
            PrinceRecord record = PrinceBook.Of(me);
            if (!me.Alive || record == null) return null;
            role = "prince";
            title = LM.Get("terminal_prince_peerage_" + Mathf.Clamp(record.peerage, 0, 2));
            Kingdom court = FatherRealm(me, out _) ?? me.Kingdom;
            side = court;
            if (record.confined > 0) { what = "confined"; at = court?.capital ?? me.City; }
            else if (record.fief) { what = "fief"; at = me.City ?? court?.capital; }
            else { what = "court"; at = court?.capital ?? me.City; }
        }
        else
        {
            me = GentryOf(seat);
            GentryRecord record = GentryBook.Of(me);
            if (!me.Alive || record == null) return null;
            role = "gentry";
            title = LM.Get("terminal_gentry_office_" + Mathf.Clamp(record.office, 0, GentryMaxOffice));
            side = me.Kingdom;
            if (record.office >= 4) { what = "court"; at = side?.capital ?? me.City; }
            else if (record.office >= 2) { what = "post"; at = me.City ?? side?.capital; }
            else { what = "seat"; at = GentrySystem.Seat(ClanOf(me)) ?? me.City ?? side?.capital; }
        }
        if (at?.data == null || at.isRekt()) at = null;
        if (side?.data == null || side.isRekt()) side = null;
        Vector3 where;
        var json = new JObject
        {
            ["role"] = role, ["kin"] = me.Identity?.id.ToString() ?? me.Id.ToString(), ["name"] = TerminalIntel.Strip(me.Name),
            ["look"] = Look(me, side), ["title"] = title ?? ""
        };
        if (mine != null)
        {
            where = CorpsSystem.ShownPosition(mine);
            var corps = new JObject
            {
                ["name"] = TerminalIntel.Strip(CorpsSystem.Name(mine)), ["n"] = Mathf.RoundToInt(mine.strength), ["full"] = Mathf.RoundToInt(mine.full),
                ["org"] = Mathf.RoundToInt(mine.org), ["arm"] = CorpsArmSystem.Of(mine).ToString().ToLowerInvariant(),
                ["task"] = mine.embarked ? "sea" : mine.task ?? "reserve"
            };
            AddMarch(corps, mine);
            WorldTile to = mine.target_zone_id == mine.zone_id ? null : CorpsSystem.ZoneById(mine.target_zone_id)?.centerTile;
            if (to != null)
            {
                (double tx, double ty) = CellOf(seat, to.x, to.y);
                corps["tx"] = tx;
                corps["ty"] = ty;
            }
            json["corps"] = corps;
            City sector = mine.sector_city_id < 0 ? null : World.world.cities.get(mine.sector_city_id);
            at = sector?.data != null && !sector.isRekt() ? sector : CorpsSystem.Zone(mine)?.city;
            if (at?.data == null || at.isRekt()) at = null;
            JObject fight = FightOf(seat, side, mine);
            if (fight != null) json["fight"] = fight;
            what = mine.embarked ? "sea" : fight != null ? "fight" : to != null ? "march" : "camp";
        }
        else
        {
            WorldTile tile = at?.getTile();
            if (tile == null) return null;
            where = tile.posV;
        }
        (double x, double y) = CellOf(seat, where.x, where.y);
        json["x"] = x;
        json["y"] = y;
        json["what"] = what;
        if (at?.data != null) json["at"] = TerminalIntel.Strip(at.data.name);
        if (side != null)
        {
            json["realm"] = NameOf(side);
            if (seat.Slots.TryGetValue(side.getID(), out int slot)) json["r"] = slot;
        }
        return json;
    }

    // 所统之军在打的那一仗：就在它那块地上的；上个月接过战的，算离它最近的(六块地以内)本朝的仗
    private static JObject FightOf(Seat seat, Kingdom side, CorpsData corps)
    {
        Kingdom realm = FrontSystem.Realm(side);
        TileZone here = CorpsSystem.Zone(corps);
        if (realm == null || here == null) return null;
        bool engaged = FrontSystem.EngagedLastMonth(corps);
        FrontSystem.BattleView best = null;
        float bestDistance = 6.5f;
        foreach (FrontSystem.BattleView battle in FrontSystem.Battles.Values)
        {
            Kingdom attacker = World.world.kingdoms.get(battle.attacker_id), defender = World.world.kingdoms.get(battle.defender_id);
            bool attacking = attacker != null && FrontSystem.Realm(attacker) == realm, defending = defender != null && FrontSystem.Realm(defender) == realm;
            if (!attacking && !defending) continue;
            if (battle.zone_id == corps.zone_id) { best = battle; break; }
            if (!engaged) continue;
            TileZone zone = CorpsSystem.ZoneById(battle.zone_id);
            if (zone == null) continue;
            float distance = CorpsSystem.ZoneDistance(here, zone);
            if (distance < bestDistance) { bestDistance = distance; best = battle; }
        }
        if (best == null) return null;
        City city = World.world.cities.get(best.city_id);
        if (city?.data == null || city.isRekt()) return null;
        WorldTile spot = CorpsSystem.ZoneById(best.zone_id)?.centerTile ?? city.getTile();
        if (spot == null) return null;
        Kingdom atk = World.world.kingdoms.get(best.attacker_id), def = World.world.kingdoms.get(best.defender_id);
        bool mineAttacks = atk != null && FrontSystem.Realm(atk) == realm;
        Kingdom foe = mineAttacks ? def : atk;
        int zones = city.zones?.Count ?? 0, held = 0;
        for (int i = 0; i < zones; i++)
            if (FrontSystem.Hostile(city.kingdom, FrontSystem.Controller(city.zones[i]))) held++;
        (double x, double y) = CellOf(seat, spot.x, spot.y);
        var row = new JObject
        {
            ["c"] = TerminalIntel.Strip(city.data.name), ["x"] = x, ["y"] = y, ["p"] = Mathf.RoundToInt(best.ratio * 100f),
            ["fa"] = Mathf.RoundToInt(best.attack), ["fd"] = Mathf.RoundToInt(best.defend), ["h"] = held, ["z"] = zones,
            ["me"] = mineAttacks ? 1 : 2, ["foe"] = foe?.data != null ? NameOf(foe) : ""
        };
        if (best.landing) row["l"] = true;
        if (best.wall) row["wall"] = true;
        return row;
    }

    // 本国与交战之敌的军(所统的那支画成本人，不在这里)：本国的给确数，敌军只给整千
    private static JArray PersonaArmies(Seat seat, Kingdom side, CorpsData mine)
    {
        var armies = new JArray();
        var sides = new List<(Kingdom kingdom, bool foe)> { (side, false) };
        foreach (War war in side.getWars())
        {
            if (war?.data == null || war.hasEnded()) continue;
            foreach (Kingdom other in new[] { war.main_attacker, war.main_defender })
                if (other?.data != null && !other.isRekt() && other != side && side.isInWarWith(other) && sides.All(found => found.kingdom != other))
                    sides.Add((other, true));
        }
        foreach ((Kingdom kingdom, bool foe) in sides)
        {
            if (!seat.Slots.TryGetValue(kingdom.getID(), out int slot)) continue;
            foreach (CorpsData corps in kingdom.GetOrCreate().corps ?? new List<CorpsData>())
            {
                if (armies.Count >= MaxArmies) return armies;
                if (corps == mine || corps.strength < 1f || CorpsSystem.Zone(corps)?.centerTile == null) continue;
                Vector3 at = CorpsSystem.ShownPosition(corps);
                (double x, double y) = CellOf(seat, at.x, at.y);
                var row = new JObject
                {
                    ["id"] = corps.id.ToString(), ["r"] = slot, ["x"] = x, ["y"] = y,
                    ["n"] = foe ? Math.Max(1000, Mathf.RoundToInt(corps.strength / 1000f) * 1000) : Mathf.RoundToInt(corps.strength),
                    ["arm"] = CorpsArmSystem.Of(corps).ToString().ToLowerInvariant()
                };
                if (foe) row["foe"] = true;
                else row["ally"] = true;
                if (corps.embarked) row["task"] = "sea";
                armies.Add(row);
            }
        }
        return armies;
    }
}
