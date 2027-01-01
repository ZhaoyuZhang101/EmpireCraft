using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一国两派教会对立的规则(根目录 ConfessionRules.json)。只认数，不碰世界对象；用在哪里见 ConfessionSystem
public sealed class ConfessionRules
{
    public bool enabled = true;
    // 另一派占到几城、几成才成对立，起头几分
    public int least_cities = 2;
    public float least_share = 0.12f, start_heat = 25f, hold = 2f;
    // 每年：国家不容、收人头税各加几分，宽容减几分；王权低的加、明君在位另算；对立满时不宽容的国里各城安定减几分
    public float strict = 5f, taxed = 2f, lenient = 6f, weak_crown = 3f, wise = -2f, calm_loss = 5f;
    // 街头斗殴：到几分、几成机会、再加几分、那城逃走几成人
    public float brawl_at = 40f, brawl = 0.12f, brawl_heat = 5f, brawl_loss = 0.02f;
    // 宫廷清洗：到几分、几成机会、再加几分、其余领主几成当场起兵
    public float purge_at = 50f, purge = 0.03f, purge_heat = 25f, purge_rise = 0.6f;
    // 起兵：到几分、几成机会；打完歇几年；同教的邻国几成来帮
    public float rise_at = 65f, rise = 0.3f, ally = 0.35f;
    public int rest_years = 8;
    // 收场：国王赢了、议和或输了各落到几分；王权涨跌；国王赢了，另一派的城几成改奉国教
    public float won_heat = 25f, peace_heat = 15f, won_power = 6f, lost_power = 8f, convert = 0.4f;
    // 不打仗也下宽容令：到几分、几成机会(明君加倍)；撤令：王权到几分、几成机会、加几分、各城逃走几成人、带走几成现钱
    public float edict_at = 45f, edict = 0.06f, revoke_power = 70f, revoke = 0.03f, revoke_heat = 25f, exile = 0.12f, exile_wealth = 0.25f;

    private static float Clamp(float value) => Math.Max(0f, Math.Min(100f, value));

    public bool Split(int cities, int total) => cities >= least_cities && cities >= total * least_share;

    // policy：0 不容、1 人头税、2 宽容
    public float Heat(float now, int policy, float power, bool isWise) =>
        Clamp(now + (policy == 2 ? -lenient : (policy == 1 ? taxed : strict) + (power < 40f ? weak_crown : 0f)) + (isWise ? wise : 0f));

    public float Edict(float heat, bool isWise) => heat < edict_at ? 0f : edict * (isWise ? 2f : 1f);
    public float Revoke(float power, bool isWise) => power < revoke_power || isWise ? 0f : revoke;

    public const string FileName = "ConfessionRules.json";
    private static ConfessionRules _config;

    public static ConfessionRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<ConfessionRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][教派] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new ConfessionRules();
        }
    }
}
