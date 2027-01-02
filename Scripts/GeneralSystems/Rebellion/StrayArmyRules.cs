using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 流军的数(见 StrayArmies)：根目录 StrayArmyRules.json。算法只认数，不碰世界对象
public sealed class StrayArmyRules
{
    public enum Answer { Watch, Fight, Amnesty }
    // 首领打什么主意：占地称王、只图钱财、求个安身、图复故国
    public enum Goal { Throne, Loot, Haven, Restore }

    public bool enabled = true;
    // 全天下至多几支；多少人才成得了一支(掉到这以下就散)；国亡时几成人不肯降；哗变后没处去的几成机会出走
    public int armies_most = 12;
    public float fewest = 300f, fall_share = 0.6f, roam_chance = 0.7f;
    // 流窜满几年散伙；每人每月花多少；断了钱粮每月散几成
    public int years_most = 12;
    public float keep = 0.01f, hungry_loss = 0.04f;
    // 一月走几块；陆上、海上找得到多远的去处
    public float speed = 1.5f;
    public int reach = 45, sea_reach = 120;
    // 空城也算有这么多人守；胜算到几成才敢占城
    public float least_guard = 150f, settle_odds = 0.6f;
    // 打进城抢走几成现钱、扰民多凶、多少家底算富；攻城不下折几成
    public float loot_share = 0.3f, loot_abuse = 0.8f, rich = 2000f, repelled_loss = 0.25f;
    // 官府几个月理会一次；多近的官军来得及；兵力到对方几成才剿；剿一回对方折几成、官军折几成
    public int answer_months = 3;
    public float near_zones = 8f, fight_ratio = 0.8f, fight_loss = 0.3f, court_loss = 0.1f;
    // 官府肯抚的机会：平时、正打着别的仗、自己打不过它；每人给多少安家钱
    public float amnesty_base = 0.25f, amnesty_war = 0.25f, amnesty_weak = 0.4f, amnesty_bounty = 1f;
    // 流军肯受抚的机会：平时、断了粮多几成、首领有野心少几成；受抚以后心里还留几分怨气
    // 亡国之将几成图复国(野心大的少、重情义的多)；别的里头几成求安身、几成只图财；有野心的都想称王
    public float restore_chance = 0.65f, restore_ambitious = 0.35f, haven_chance = 0.3f, loot_chance = 0.35f;
    // 图复国的找仇家的城多看重几倍；求安身的多几成肯受抚
    public float restore_pull = 3f, accept_haven = 0.4f;
    public float accept_base = 0.5f, accept_hungry = 0.3f, accept_ambitious = 0.3f, amnesty_grudge = 30f;

    public Goal Aim(bool fallen, bool ambitious, bool loyal, float first, float second)
    {
        if (fallen && first < restore_chance - (ambitious ? restore_ambitious : 0f) + (loyal ? restore_ambitious : 0f)) return Goal.Restore;
        if (ambitious) return Goal.Throne;
        return second < haven_chance ? Goal.Haven : second < haven_chance + loot_chance ? Goal.Loot : Goal.Throne;
    }

    public float Odds(float power, float guard) => power <= 0f ? 0f : power / (power + Math.Max(least_guard, guard));

    // 去哪座城：胜算、占不占得住、抢头大不大；断了粮先奔有钱的
    public float Appeal(float odds, float wealth, bool weakRealm, bool seizable, bool hungry, int steps, Goal goal, bool foe)
    {
        float rob = Math.Max(0f, wealth) / (Math.Max(0f, wealth) + rich) * (hungry ? 1.6f : 0.8f) * (goal == Goal.Loot ? 2f : goal == Goal.Haven ? 0.5f : 1f);
        float seize = seizable && odds >= settle_odds ? weakRealm ? 1.5f : 1f : 0f;
        return odds * odds * (rob + seize + 0.05f) * (goal == Goal.Restore && foe ? restore_pull : 1f) / (1f + steps / (float)Math.Max(1, reach));
    }

    // 官府剿还是抚。force 赶得到的官军，power 流军；roll 0~1
    public Answer Decide(float force, float power, bool canPay, bool atWar, float roll)
    {
        float amnesty = canPay ? amnesty_base + (atWar ? amnesty_war : 0f) + (force < power ? amnesty_weak : 0f) : 0f;
        if (roll < amnesty) return Answer.Amnesty;
        return force >= power * fight_ratio ? Answer.Fight : Answer.Watch;
    }

    // 灭了故国的仇家来招，图复国的不受
    public bool Accepts(bool hungry, bool ambitious, Goal goal, bool foe, float roll) =>
        !(goal == Goal.Restore && foe) && roll < accept_base + (goal == Goal.Haven ? accept_haven : 0f) + (hungry ? accept_hungry : 0f) - (ambitious ? accept_ambitious : 0f);

    // 剿一回两边各折几成
    public (float stray, float court) Clash(float force, float power)
    {
        float ratio = force / Math.Max(1f, power);
        return (Math.Min(0.8f, fight_loss * ratio), Math.Min(0.4f, court_loss / Math.Max(0.1f, ratio)));
    }

    public const string FileName = "StrayArmyRules.json";
    private static StrayArmyRules _config;

    public static StrayArmyRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<StrayArmyRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][流军] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new StrayArmyRules();
        }
    }
}
