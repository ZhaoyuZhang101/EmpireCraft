using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 列强均势(根目录 PowerBalanceRules.json)：谁算列强、谁算独大、什么仗打完开和会、几时瓜分弱国。只认数，不碰世界对象；用在哪里见 PowerBalance
public sealed class PowerBalanceRules
{
    public bool enabled = true;
    // 从哪个时代起(6 = 火药时代)
    public int from_era = 6;
    // 至多几席，不足几席就没有均势可言；国力(连封臣)到最强的几成才有席位
    public int most_seats = 5, least_seats = 3;
    public float seat_share = 0.2f;
    // 占各席国力之和几成、又比第二名强几倍算独大；掉到几成以下算平复
    public float dominant_share = 0.45f, dominant_lead = 1.4f, calm_share = 0.38f;
    // 几席卷进来、打了几年的仗算大战；和会后各席几年互不开战；从战败的独大之国割出几座城立缓冲国，几年前还独大的也算
    public int great_war_seats = 3, great_war_years = 2, congress_truce = 12, buffer_cities = 3, buffer_memory = 6;
    // 瓜分：弱国国力不到最弱一家瓜分者的几成；每年几成机会；同一国隔几年再分；一回分几成；剩几座城时分完
    public float partition_power = 0.25f, partition_chance = 0.06f, partition_share = 0.34f;
    public int partition_gap = 10, partition_last = 3;

    // 按国力从强到弱排好的各国里有几席
    public int Seats(IReadOnlyList<double> powers)
    {
        int seats = 0;
        while (seats < powers.Count && seats < most_seats && powers[seats] > 0d && powers[seats] >= powers[0] * seat_share) seats++;
        return seats >= least_seats ? seats : 0;
    }

    // 头一席独不独大；was：上回已经独大的，要掉到 calm_share 以下才算平复
    public bool Dominant(IReadOnlyList<double> powers, int seats, bool was)
    {
        if (seats < least_seats) return false;
        double sum = 0d;
        for (int i = 0; i < seats; i++) sum += powers[i];
        double share = sum <= 0d ? 0d : powers[0] / sum;
        return was ? share >= calm_share : share >= dominant_share && powers[0] >= powers[1] * dominant_lead;
    }

    public bool GreatWar(int winners, int losers, float years) => winners > 0 && losers > 0 && winners + losers >= great_war_seats && years >= great_war_years;

    // 几年前还独大的，和会上照独大论处
    public bool Overbearing(bool now, int yearsSince) => now || yearsSince >= 0 && yearsSince <= buffer_memory;

    public bool Prey(double victim, double weakest, float roll) => victim < weakest * partition_power && roll < partition_chance;

    // 这一回分掉几座：剩得不多就分完
    public int Slice(int cities) => cities <= partition_last ? cities : Math.Max(1, (int)Math.Round(cities * partition_share));

    public const string FileName = "PowerBalanceRules.json";
    private static PowerBalanceRules _config;

    public static PowerBalanceRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<PowerBalanceRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][均势] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new PowerBalanceRules();
        }
    }
}
