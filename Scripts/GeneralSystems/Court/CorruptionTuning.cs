using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 腐败率涨落的数：根目录 CorruptionRules.json(用户 2026-12-23 "贪腐率 100% 的问题也改一下")。
// 以前一年最多涨 13.5 个百分点、到 100% 才停，清明之君一年只降两三个，一位坏皇帝就把中央吏治败到顶、几十年下不来。
// 现在越烂涨得越慢(可捞的越来越少)，每年再自然回落一部分(官员更替、旧案清理)：最坏的君主久任也停在六成上下，
// 换了寻常君主十来年降掉一半多。算法只认数，不碰世界对象
public sealed class CorruptionTuning
{
    // 涨到这里就不再涨
    public float ceiling = 0.8f;
    // 每年自然回落现有的几成
    public float settle = 0.05f;

    // 涨的部分离上限越近越小；降的照旧
    public double Damp(double current, double addition) =>
        addition <= 0d ? addition : addition * Clamp01(1d - Clamp01(current) / Math.Max(0.01d, ceiling));

    // 一年自然回落多少(负数)
    public double Settle(double current) => -Clamp01(current) * Clamp01(settle);

    private static double Clamp01(double value) => value > 0d ? Math.Min(1d, value) : 0d;

    public const string FileName = "CorruptionRules.json";
    private static CorruptionTuning _config;

    public static CorruptionTuning Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<CorruptionTuning>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][吏治] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new CorruptionTuning();
        }
    }
}
