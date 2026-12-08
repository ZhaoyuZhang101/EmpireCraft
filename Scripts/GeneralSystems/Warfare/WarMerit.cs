using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战功(用户 2026-12-08 问答选「战功记分」)：打仗时各参战国各记各的，战后按它花点数(见 WarSettlement)，价目见 WarPointRules——
//   · 占领：眼下占着敌方的地，按占了那座城几成 × 城的底价(随占随算，丢了就没了)；
//   · 破城：这场仗里打下来、还在手里的城，城的底价另加 TakenCityBonus；被原主一边夺回去就勾销；
//   · 歼敌：会战里对方的伤亡，按我方各国的兵力分(每千人 KillPointsPerThousand)；
//   · 会战得胜：赢的一边按兵力分 BattlePoints。
// 失点：主攻、主守两国各自丢的城 + 被占的地，占它(眼下全境 + 丢的城)的几成；到 DefeatShare 即判负(见 Defeated，
// WarObjective.Check 每月问一次)。只管走结算的国战(见 WarSettlement.Applies)。
public static class WarMerit
{
    public struct Entry
    {
        public int occupation, cities, kills, battles;
        public float killed;
        public int Total => occupation + cities + kills + battles;
    }

    public sealed class Sheet
    {
        public readonly Dictionary<long, Entry> entries = new();
        // 主攻、主守两国：丢的城、被占的地、眼下全境、失点几成
        public int attackerLost, attackerOccupied, attackerRealm, defenderLost, defenderOccupied, defenderRealm;
        public double attackerShare, defenderShare;
        public int attackers, defenders;
        internal double at;

        public Entry Of(Kingdom kingdom) => kingdom != null && entries.TryGetValue(kingdom.id, out Entry entry) ? entry : default;
    }

    private const double CacheSeconds = 5d;
    private static readonly Dictionary<long, Sheet> Cache = new();

    public static void ResetWorldState() => Cache.Clear();

    #region 记功

    // 会战(FrontSystem.ResolveCity)：两边的伤亡记成对方的歼敌，赢的一边记会战得胜
    public static void OnBattle(Kingdom attacker, Kingdom owner, List<(Kingdom kingdom, CorpsData corps)> attackers,
        List<(Kingdom kingdom, CorpsData corps)> holders, float attackersKilled, float holdersKilled, float ratio, bool standing)
    {
        try
        {
            War war = WarSituation.FindWar(attacker, owner);
            if (war?.data == null || !WarSettlement.Applies(war)) return;
            WarExtension.WarExtraData data = war.GetOrCreate();
            Credit(data, holders, attackersKilled, ratio <= 0.4f && standing);
            Credit(data, attackers, holdersKilled, ratio >= 0.55f);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][战功] 记会战失败: {exception.Message}");
        }
    }

    private static void Credit(WarExtension.WarExtraData data, List<(Kingdom kingdom, CorpsData corps)> side, float killed, bool won)
    {
        if (side == null || side.Count == 0) return;
        float strength = 0f;
        foreach ((Kingdom _, CorpsData corps) in side) strength += Math.Max(0f, corps.strength);
        if (strength <= 0f) return;
        data.merit_kills ??= new Dictionary<long, float>();
        foreach ((Kingdom kingdom, CorpsData corps) in side)
        {
            if (kingdom?.data == null) continue;
            float share = Math.Max(0f, corps.strength) / strength;
            if (killed > 0f)
            {
                data.merit_kills.TryGetValue(kingdom.id, out float before);
                data.merit_kills[kingdom.id] = before + killed * share;
            }
            if (!won) continue;
            data.merit_battles ??= new Dictionary<long, int>();
            data.merit_battles.TryGetValue(kingdom.id, out int points);
            // 四舍五入会把小股的份抹掉：至少记 1
            data.merit_battles[kingdom.id] = points + Math.Max(1, (int)Math.Round(WarPointRules.BattlePoints * share));
        }
    }

    // 城在会战里易手(FrontSystem.ResolveCity)：记到打下它的一国名下；原主一边夺回去的勾销
    public static void OnCityTaken(City city, Kingdom taker, Kingdom from)
    {
        try
        {
            if (city?.data == null || taker?.data == null || from?.data == null || taker == from) return;
            War war = WarSituation.FindWar(taker, from);
            if (war?.data == null || !WarSettlement.Applies(war)) return;
            WarExtension.WarExtraData data = war.GetOrCreate();
            data.merit_cities ??= new List<MeritCity>();
            MeritCity record = data.merit_cities.Find(item => item.city_id == city.id);
            if (record != null)
            {
                data.merit_cities.Remove(record);
                Kingdom original = World.world.kingdoms.get(record.from_id);
                // 夺回来了：勾销，不另记
                if (original != null && SameSide(war, original, taker)) return;
            }
            data.merit_cities.Add(new MeritCity
            {
                city_id = city.id, taker_id = taker.id, from_id = record?.from_id ?? from.id, points = WarPointRules.Base(city)
            });
            Cache.Remove(war.data.id);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][战功] 记破城失败: {exception.Message}");
        }
    }

    private static bool SameSide(War war, Kingdom a, Kingdom b) =>
        war.isAttacker(a) && war.isAttacker(b) || war.isDefender(a) && war.isDefender(b);

    #endregion

    #region 算账

    public static Sheet Of(War war)
    {
        var sheet = new Sheet();
        if (war?.data == null || World.world == null) return sheet;
        double now = World.world.getCurWorldTime();
        if (Cache.TryGetValue(war.data.id, out Sheet cached) && now >= cached.at && now - cached.at < CacheSeconds) return cached;
        sheet.at = now;
        WarExtension.WarExtraData data = war.GetOrCreate();
        Kingdom attacker = war.main_attacker, defender = war.main_defender;
        // 占领：一边各国占着另一边各城几成
        sheet.defenderOccupied = Occupation(war._list_attackers, war._list_defenders, defender, sheet);
        sheet.attackerOccupied = Occupation(war._list_defenders, war._list_attackers, attacker, sheet);
        if (data.merit_cities != null)
            foreach (MeritCity record in data.merit_cities)
            {
                City city = World.world.cities.get(record.city_id);
                // 还在打下它的那一国手里才算
                if (city?.data != null && !city.isRekt() && city.kingdom != null && city.kingdom.id == record.taker_id)
                    Add(sheet, record.taker_id, cities: (int)Math.Round(record.points * (1d + WarPointRules.TakenCityBonus)));
                if (attacker != null && record.from_id == attacker.id) sheet.attackerLost += record.points;
                else if (defender != null && record.from_id == defender.id) sheet.defenderLost += record.points;
            }
        if (data.merit_kills != null)
            foreach (KeyValuePair<long, float> pair in data.merit_kills)
                Add(sheet, pair.Key, kills: WarPointRules.KillPoints(pair.Value), killed: pair.Value);
        if (data.merit_battles != null)
            foreach (KeyValuePair<long, int> pair in data.merit_battles) Add(sheet, pair.Key, battles: pair.Value);
        sheet.attackerRealm = PeaceTermRules.RealmValue(attacker);
        sheet.defenderRealm = PeaceTermRules.RealmValue(defender);
        sheet.attackerShare = WarPointRules.LostShare(sheet.attackerLost, sheet.attackerOccupied, sheet.attackerRealm);
        sheet.defenderShare = WarPointRules.LostShare(sheet.defenderLost, sheet.defenderOccupied, sheet.defenderRealm);
        foreach (KeyValuePair<long, Entry> pair in sheet.entries)
        {
            Kingdom kingdom = World.world.kingdoms.get(pair.Key);
            if (kingdom == null) continue;
            if (war.isAttacker(kingdom)) sheet.attackers += pair.Value.Total;
            else if (war.isDefender(kingdom)) sheet.defenders += pair.Value.Total;
        }
        Cache[war.data.id] = sheet;
        return sheet;
    }

    // occupiers 各国占着 owners 各城的地：记进各自的占领；返回其中占着 main 那一国的城折多少点
    private static int Occupation(List<Kingdom> occupiers, List<Kingdom> owners, Kingdom main, Sheet sheet)
    {
        double onMain = 0d;
        foreach (Kingdom owner in owners)
        {
            if (owner?.cities == null || owner.isRekt()) continue;
            foreach (City city in owner.cities)
            {
                if (city?.data == null || city.isRekt() || !city.HasOccupiedZones()) continue;
                int total = city.zones?.Count ?? 0;
                if (total == 0) continue;
                int value = WarPointRules.Base(city);
                foreach (Kingdom occupier in occupiers)
                {
                    if (occupier?.data == null || occupier.isRekt()) continue;
                    int held = city.GetOccupiedTileZoneCount(occupier);
                    if (held <= 0) continue;
                    double points = value * Math.Min(1d, held / (double)total);
                    Add(sheet, occupier.id, occupation: (int)Math.Round(points));
                    if (owner == main) onMain += points;
                }
            }
        }
        return (int)Math.Round(onMain);
    }

    private static void Add(Sheet sheet, long kingdom, int occupation = 0, int cities = 0, int kills = 0, int battles = 0, float killed = 0f)
    {
        sheet.entries.TryGetValue(kingdom, out Entry entry);
        entry.occupation += occupation;
        entry.cities += cities;
        entry.kills += kills;
        entry.battles += battles;
        entry.killed += killed;
        sheet.entries[kingdom] = entry;
    }

    // 失点过半的一国(主攻或主守)；两国都过半时算失得多的；都没到返回 null
    public static Kingdom Defeated(War war)
    {
        if (war?.data == null || war.hasEnded()) return null;
        Sheet sheet = Of(war);
        bool attackerDown = sheet.attackerShare >= WarPointRules.DefeatShare, defenderDown = sheet.defenderShare >= WarPointRules.DefeatShare;
        if (!attackerDown && !defenderDown) return null;
        if (attackerDown && defenderDown) return sheet.attackerShare > sheet.defenderShare ? war.main_attacker : war.main_defender;
        return attackerDown ? war.main_attacker : war.main_defender;
    }

    #endregion
}
