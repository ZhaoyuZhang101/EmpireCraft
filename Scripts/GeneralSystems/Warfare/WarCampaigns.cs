using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 战役档案(GitHub #8 batoosai2nd 的提议，用户 2026-12-30 定)：各役双方逐月的兵力、哪支军哪月赶到、折损与胜负，战后也查得到。
// 只在会战月结时照抄结果(见 FrontSystem.ResolveCity)，不影响结算。海战不记
public static class WarCampaigns
{
    private static Dictionary<long, CampaignWar> _wars = new();
    // 这个月开打前各军多少人
    private static readonly Dictionary<long, float> MenBefore = new();

    // 有新记录时加一
    public static int Revision { get; private set; }

    public static IEnumerable<CampaignWar> All => _wars.Values;
    public static CampaignWar Of(long war) => _wars.TryGetValue(war, out CampaignWar record) ? record : null;
    public static bool Upset(Campaign battle) => CampaignRules.Upset(battle, BattleRules.Config.campaign_few);

    public static void ResetWorldState()
    {
        _wars = new Dictionary<long, CampaignWar>();
        MenBefore.Clear();
        Revision++;
    }

    public static void Load(List<CampaignWar> wars)
    {
        _wars = new Dictionary<long, CampaignWar>();
        foreach (CampaignWar war in wars ?? new List<CampaignWar>())
        {
            if (war == null || war.war < 0L) continue;
            war.battles ??= new List<Campaign>();
            war.battles.RemoveAll(battle => battle == null);
            _wars[war.war] = war;
        }
        Revision++;
    }

    public static List<CampaignWar> Save() => _wars.Values.ToList();

    // ───────── 记 ─────────
    internal static void Before(List<(Kingdom kingdom, CorpsData corps)> attackers, List<(Kingdom kingdom, CorpsData corps)> holders)
    {
        MenBefore.Clear();
        foreach (var entry in attackers) MenBefore[entry.corps.id] = entry.corps.strength;
        foreach (var entry in holders) MenBefore[entry.corps.id] = entry.corps.strength;
    }

    // 会战的一个月。battle：两边都有站得住的军；没有会战的月份只接着记没了结的那一役(守军退了、攻方接着破城)
    internal static void Month(City city, Kingdom attacker, Kingdom owner, List<(Kingdom kingdom, CorpsData corps)> attackers,
        List<(Kingdom kingdom, CorpsData corps)> holders, float militia, bool battle, bool siege, int verdict, string terrain)
    {
        try
        {
            War war = WarSituation.FindWar(attacker, owner) ?? WarSituation.FindWar(FrontSystem.Realm(attacker), FrontSystem.Realm(owner));
            if (war?.data == null) return;
            CampaignWar record = Of(war.data.id);
            Campaign open = record?.battles.Find(item => item.end < 0d && item.city == city.id && item.defender == owner.id);
            if (open == null && !battle) return;
            // 没有会战、也没打到城下：只是收地
            if (!battle && !siege) return;
            double now = World.world.getCurWorldTime();
            record ??= Begin(war);
            open ??= Begin(record, war, city, attacker, owner, terrain, now);
            var present = new List<CampaignRules.Present>();
            foreach (var entry in attackers) Add(present, entry.kingdom, entry.corps, true);
            foreach (var entry in holders) Add(present, entry.kingdom, entry.corps, false);
            int crowd = Mathf.RoundToInt(militia);
            if (crowd > 0)
                present.Add(new CampaignRules.Present
                {
                    corps = new CampaignCorps { id = CampaignRules.Militia, name = LM.Get("campaign_militia"), kingdom = owner.id }, before = crowd, after = crowd
                });
            CampaignRules.Month(open, now, present, verdict, siege, BattleRules.Config.campaign_months);
            Revision++;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][战役] 没记成: {exception.Message}");
        }
    }

    private static void Add(List<CampaignRules.Present> present, Kingdom kingdom, CorpsData corps, bool attacking)
    {
        int before = Mathf.RoundToInt(MenBefore.TryGetValue(corps.id, out float men) ? men : corps.strength);
        if (before <= 0) return;
        PersonView general = CorpsSystem.GeneralView(corps);
        present.Add(new CampaignRules.Present
        {
            corps = new CampaignCorps
            {
                id = corps.id, name = CorpsSystem.Name(corps), general = general.Exists ? general.Name : "", general_id = general.Exists ? general.Id : -1L,
                general_identity = general.Identity?.id ?? -1L, kingdom = kingdom.id, attacking = attacking, veteran = CorpsVeterancy.Tier(corps)
            },
            before = before, after = Mathf.RoundToInt(Mathf.Max(0f, corps.strength))
        });
    }

    private static CampaignWar Begin(War war)
    {
        var record = new CampaignWar { war = war.data.id, start = war.data.created_time };
        Name(record, war);
        return _wars[record.war] = record;
    }

    private static void Name(CampaignWar record, War war)
    {
        if (!string.IsNullOrEmpty(war.data.name)) record.name = war.data.name;
        if (war.main_attacker?.data != null)
        {
            record.attacker = war.main_attacker.id;
            record.attacker_name = war.main_attacker.GetKingdomName();
        }
        if (war.main_defender?.data == null) return;
        record.defender = war.main_defender.id;
        record.defender_name = war.main_defender.GetKingdomName();
    }

    private static Campaign Begin(CampaignWar record, War war, City city, Kingdom attacker, Kingdom owner, string terrain, double now)
    {
        WorldTile tile = city.getTile();
        var battle = new Campaign
        {
            no = record.battles.Count == 0 ? 1 : record.battles.Max(item => item.no) + 1, city = city.id, city_name = city.GetCityName(), x = tile?.x ?? 0, y = tile?.y ?? 0,
            attacker = attacker.id, defender = owner.id, attacker_name = attacker.GetKingdomName(), defender_name = owner.GetKingdomName(),
            forward = war.isAttacker(attacker) || war.isDefender(owner), start = now, last = now, terrain = terrain ?? ""
        };
        record.battles.Add(battle);
        return battle;
    }

    // ───────── 了结 ─────────
    // 月初：城易了主的算破城，歇了几个月没打的收场
    internal static void Sweep(double now)
    {
        bool closed = false;
        foreach (CampaignWar record in _wars.Values)
        {
            if (record.end >= 0d) continue;
            War war = World.world.wars.get(record.war);
            foreach (Campaign battle in record.battles)
                if (battle.end < 0d && (Fallen(battle, war) || now - battle.last > (BattleRules.Config.campaign_gap + 0.5d) * WorldPace.MonthSeconds || war?.data == null))
                {
                    Close(battle, now);
                    closed = true;
                }
            if (war?.data == null) record.end = now;
        }
        if (closed) Trim();
    }

    // 城到了这一役攻方那一边手里
    private static bool Fallen(Campaign battle, War war)
    {
        Kingdom owner = World.world.cities.get(battle.city)?.kingdom;
        if (war?.data == null || owner?.data == null || owner.id == battle.defender) return false;
        return battle.taken = battle.forward ? war.isAttacker(owner) : war.isDefender(owner);
    }

    private static void Close(Campaign battle, double now)
    {
        BattleRules rules = BattleRules.Config;
        CampaignRules.Close(battle, Math.Min(now, battle.last), rules.campaign_detail_men, rules.campaign_few);
    }

    private static void Trim()
    {
        BattleRules rules = BattleRules.Config;
        List<CampaignWar> wars = _wars.Values.ToList();
        CampaignRules.Trim(wars, rules.campaign_per_war, rules.campaign_wars, rules.campaign_details, rules.campaign_few);
        if (wars.Count != _wars.Count) _wars = wars.ToDictionary(war => war.war);
        Revision++;
    }

    // 战争收场(WarPatch.end_war，战果结算、割地之前)
    public static void OnWarEnded(War war, WarWinner winner)
    {
        try
        {
            if (war?.data == null || Of(war.data.id) is not { } record) return;
            double now = World.world.getCurWorldTime();
            foreach (Campaign battle in record.battles.Where(battle => battle.end < 0d))
            {
                Fallen(battle, war);
                Close(battle, now);
            }
            Name(record, war);
            record.end = now;
            record.winner = winner == WarWinner.Attackers ? 1 : winner == WarWinner.Defenders ? -1 : 0;
            record.log = Log(war);
            Trim();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][战役] 没收成: {exception.Message}");
        }
    }

    // 战报里的要事：城池得失、统帅、溃败在前，参战退出的填空
    private static List<WarChronicleEntry> Log(War war)
    {
        int most = BattleRules.Config.campaign_log;
        List<WarChronicleEntry> all = war.GetOrCreate().chronicle ?? new List<WarChronicleEntry>();
        List<WarChronicleEntry> main = all.Where(entry => entry.kind != WarChronicle.Diplomacy).ToList();
        main = ScribeRules.Thin(main, most);
        main.AddRange(ScribeRules.Thin(all.Where(entry => entry.kind == WarChronicle.Diplomacy).ToList(), most - main.Count));
        return main.OrderBy(entry => entry.time).ToList();
    }

    // 写史用的要事：打着的仗看战报，打完的看摘下来的
    public static List<WarChronicleEntry> LogOf(CampaignWar record)
    {
        if (record.log != null) return record.log;
        War war = World.world.wars.get(record.war);
        return war?.data == null ? new List<WarChronicleEntry>() : Log(war);
    }
}
