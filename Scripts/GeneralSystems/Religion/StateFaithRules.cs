using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国教多难改(根目录 StateFaithRules.json)。已有成熟宗教的国家，境内先有够多的城信了新教，君主才可能改奉、战败才逼得动；
// 多神、萨满、无教之国照旧容易皈依。只认数，不碰世界对象；用在 ReligionConversionSystem、WarGoalSystem.Convertible、ReligionSchismSystem
public sealed class StateFaithRules
{
    // 境内几成的城信了才改得动：一神教改奉别教；同出一源的教派之间；佛教、三教、神道改奉别教
    public float exclusive_share = 0.4f, kindred_share = 0.25f, settled_share = 0.25f;
    // 各邻国、境内少数派对君主的拉力合计至多多少
    public float weight_cap = 3f;
    // 和约逼人改奉：战胜的一方城数至少是对方几倍
    public float imposed_strength = 1.5f;

    // exclusive 一神教(教会、伊斯兰、犹太)，folk 多神、萨满、无教
    public float Need(bool exclusive, bool folk, bool kindred) => folk ? 0f : kindred ? kindred_share : exclusive ? exclusive_share : settled_share;

    public bool Ready(float share, float need) => need <= 0f || share >= need;

    public float Pull(float weight) => Math.Min(weight, weight_cap);

    public bool Imposable(float share, float need, int winnerCities, int loserCities) =>
        Ready(share, need) && winnerCities >= loserCities * imposed_strength;

    public const string FileName = "StateFaithRules.json";
    private static StateFaithRules _config;

    public static StateFaithRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<StateFaithRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][宗教] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new StateFaithRules();
        }
    }
}
