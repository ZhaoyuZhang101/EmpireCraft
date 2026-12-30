using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 维京出海(根目录 VikingRules.json)：派几条船、抢不抢得动、抢走多少、谁交钱买平安、哪里能落脚。只认数，不碰世界对象；用在哪里见 VikingSystem
public sealed class VikingRules
{
    public bool enabled = true;
    // 每年开春出海的机会；一队几条船(底数，每多一座港口多几条，至多几条)，一船几个人；几座城出一队、同时至多几队
    public float sail_chance = 0.55f, ships_base = 2f, ships_per_port = 0.5f;
    public int ships_most = 8, men_per_ship = 40, cities_per_fleet = 4, fleets_most = 3;
    // 至多走多远(区块)、一个月走几块；一块里有几格水长船就过得去(河道窄，长船吃水浅)
    public int reach = 90, speed = 9, river_water = 14;
    // 城堡里的守军按几倍算
    public float castle_guard = 1.5f;
    // 抢走几成钱、粮、人；城里有修道院的多抢几倍；被打退折几成人；抢来的人有几成带回本国
    public float loot_money = 0.2f, loot_food = 0.25f, loot_people = 0.01f, abbey_loot = 1.6f, repelled_loss = 0.4f, home_share = 0.5f;
    // 城烧几个月、安定扣多少
    public int burn_months = 3;
    public float raid_stability = 12f;
    // 每被抢一回怕几分、每年忘几分；怕到几分起每年有多大机会交钱，交国库的几成、至少多少，一回管几年
    public float fear_step = 1f, fear_fade = 0.25f, pay_fear = 2f, pay_chance = 0.5f, pay_share = 0.12f;
    public int pay_least = 30, pay_years = 4;
    // 落脚：多少年里、多大地方以内抢成过几回，对方不止几座城；过几个月的冬，人比守军多几成才占得下
    public int settle_sacks = 2, settle_memory = 15, settle_least_cities = 3, winter_months = 6;
    public float settle_radius = 45f, settle_edge = 1.2f;
    // 落脚几年后每年有多大机会改奉当地的教、再几年后随当地文化
    public int faith_years = 25, blend_years = 55;
    public float faith_chance = 0.12f, blend_chance = 0.1f;

    public int Ships(int ports, float luck) => (int)Math.Max(1f, Math.Min(ships_most, ships_base + ports * ships_per_port + luck * 2f));
    public int Fleets(int cities) => Math.Max(1, Math.Min(fleets_most, cities / Math.Max(1, cities_per_fleet)));

    // 上岸抢得成的机会：来的人对城里的守军，城堡另加
    public float Odds(float men, float garrison, float castles)
    {
        float guard = Math.Max(0f, garrison) + Math.Max(0f, castles) * castle_guard;
        return men <= 0f ? 0f : men / (men + guard);
    }

    // 挑哪座城：油水、修道院、把握越大越想去，越远越懒得去
    public float Appeal(float wealth, bool abbey, float odds, int far) =>
        (float)Math.Sqrt(Math.Max(1f, wealth)) * (abbey ? abbey_loot : 1f) * odds * odds / (1f + far / 40f);

    public float Loot(float share, bool abbey) => Math.Min(0.9f, share * (abbey ? abbey_loot : 1f));
    public float Fade(float fear) => Math.Max(0f, fear - fear_fade);
    public bool Pays(float fear, int treasury, float roll) => fear >= pay_fear && treasury * pay_share >= pay_least && roll < pay_chance;
    public int Toll(int treasury) => Math.Max(pay_least, (int)(treasury * pay_share));
    public bool Winters(int sacks, int cities) => sacks >= settle_sacks && cities >= settle_least_cities;
    public bool Seizes(float men, float garrison) => men > garrison * settle_edge;
    public bool Converts(float years, float roll) => years >= faith_years && roll < faith_chance;
    public bool Blends(float years, float roll) => years >= blend_years && roll < blend_chance;

    public const string FileName = "VikingRules.json";
    private static VikingRules _config;

    public static VikingRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<VikingRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][维京] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new VikingRules();
        }
    }
}
