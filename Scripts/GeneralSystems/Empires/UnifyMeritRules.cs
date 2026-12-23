using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一统之功的数：根目录 UnifyMeritRules.json(怎么用见 UnifyMerit)。算法只认数，不碰世界对象
public sealed class UnifyMeritRules
{
    // 会战得胜、破一座城各消多少积弊、加多少正统；破的是都城再乘 capital_factor
    public float battle_strain = 0.3f, battle_mandate = 0.3f;
    public float city_strain = 0.6f, city_mandate = 0.6f, capital_factor = 4f;
    // 会战、破城合计一年至多消、加多少
    public float year_strain = 4f, year_mandate = 5f;
    // 打赢整场仗：底数 + 随对手大小(对手开战时的城数比本方，至多算一倍)的一份，不受一年的限
    public float war_strain = 1f, war_strain_scale = 11f;
    public float war_mandate = 1f, war_mandate_scale = 9f;

    // 转移矛盾(见 UnificationSystem.Diversion)：积弊到 divert_strain、或帝国正统不到 divert_legit 就强行开战；
    // 至少 divert_cities 座城，国力要有对方几成，隔几年才能再来一次
    public bool divert = true;
    public float divert_strain = 60f, divert_legit = 30f, divert_power = 0.8f, divert_years = 5f;
    public int divert_cities = 3;

    public bool Pressed(float strain, float legitimacy) => divert && (strain >= divert_strain || legitimacy < divert_legit);

    public bool Beatable(double ours, double theirs) => ours > 0d && ours >= theirs * divert_power;

    // 对手有多大：0~1
    public static float Weight(int enemyCities, int ownCities) =>
        enemyCities <= 0 ? 0f : Math.Min(1f, enemyCities / (float)Math.Max(1, ownCities));

    public (float strain, float mandate) Victory(int enemyCities, int ownCities)
    {
        float weight = Weight(enemyCities, ownCities);
        return (Math.Max(0f, war_strain + war_strain_scale * weight), Math.Max(0f, war_mandate + war_mandate_scale * weight));
    }

    // 一年的限额里还能记多少
    public static float Allow(float amount, float used, float cap) => Math.Max(0f, Math.Min(amount, cap - Math.Max(0f, used)));

    // 正统只记整数：零头攒着，凑满一点才加
    public static int Whole(ref float carry, float gain)
    {
        carry = Math.Max(0f, carry) + Math.Max(0f, gain);
        // 0.3 累加的浮点误差不能少算一点
        int whole = (int)Math.Floor(carry + 0.0001f);
        carry = Math.Max(0f, carry - whole);
        return whole;
    }

    public const string FileName = "UnifyMeritRules.json";
    private static UnifyMeritRules _config;

    public static UnifyMeritRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<UnifyMeritRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][一统之功] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new UnifyMeritRules();
        }
    }
}
