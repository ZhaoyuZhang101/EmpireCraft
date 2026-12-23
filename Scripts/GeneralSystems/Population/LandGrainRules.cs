using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 按粮食定人口的数(见 LandGrainSystem)：根目录 LandGrainRules.json。算法只认数，不碰世界对象
public sealed class LandGrainRules
{
    public bool enabled = true;
    // 一格地产多少粮(低平土为 1)
    public float low = 1f, high = 0.8f, loess = 0.8f, steppe = 0.5f, savanna = 0.5f, jungle = 0.4f, swamp = 0.3f, hills = 0.1f, frozen = 0.1f;
    // 连片平原：高处的好地算几格平地；零碎地至少按几成算；平原占比的几次方
    public float high_flat = 0.7f, scattered = 0.15f, plain_power = 2f;
    // 开局人口密度占几成分量
    public float heritage = 0.7f;
    // 人口上限倍数的上下限、每年至多挪多少
    public float min = 0.3f, max = 4f, yearly_step = 0.04f;

    // 连片平原给收成打几折(plain：四邻平地占比)
    public float Plain(float plain)
    {
        float floor = Clamp(scattered, 0f, 1f);
        return floor + (1f - floor) * (float)Math.Pow(Clamp(plain, 0f, 1f), Math.Max(0f, plain_power));
    }

    // 一块宜居地税后留下多少粮。crowd：开局时的人口密度比全天下平均(负数 = 这张图没有开局人口，只看地形)
    public float Yield(float grain, float livable, float crowd, float tools, float levied)
    {
        if (livable <= 0f) return 0f;
        float land = Math.Max(0f, grain) / livable, share = crowd < 0f ? 0f : Clamp(heritage, 0f, 1f);
        if (share > 0f)
            land = (float)(Math.Pow(Math.Max(Faint, land), 1f - share) * Math.Pow(Math.Max(Faint, crowd), share));
        return land * Math.Max(0f, tools) * (1f - Clamp(levied, 0f, 1f));
    }

    // 相乘时的下限，免得一头是零就全归零
    private const float Faint = 0.02f;

    public float Factor(float yield, float mean) => mean <= 0f ? 1f : Clamp(yield / mean, min, max);

    // 全天下的平均产量：使 Σ(住房 × 倍数) = Σ住房，总人口不变。倍数随平均数增大而减小，二分求
    public float Mean(IReadOnlyList<(float yield, float weight)> cities)
    {
        double total = 0d;
        float top = 0f;
        foreach ((float yield, float weight) in cities)
        {
            if (weight <= 0f) continue;
            total += weight;
            top = Math.Max(top, yield);
        }
        if (total <= 0d || top <= 0f) return 0f;
        double lowest = 0d, highest = top / Math.Max(0.01f, min);
        for (int i = 0; i < 40; i++)
        {
            double middle = (lowest + highest) / 2d, sum = 0d;
            foreach ((float yield, float weight) in cities)
                if (weight > 0f) sum += weight * Factor(yield, (float)middle);
            if (sum > total) lowest = middle;
            else highest = middle;
        }
        return (float)((lowest + highest) / 2d);
    }

    public float Step(float now, float target) => now + Clamp(target - now, -Math.Max(0f, yearly_step), Math.Max(0f, yearly_step));

    private static float Clamp(float value, float from, float to) => value < from ? from : value > to ? to : value;

    public const string FileName = "LandGrainRules.json";
    private static LandGrainRules _config;

    public static LandGrainRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<LandGrainRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][粮食人口] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new LandGrainRules();
        }
    }
}
