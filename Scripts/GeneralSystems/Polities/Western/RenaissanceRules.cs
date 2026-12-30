using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 文艺复兴与赞助的规则(根目录 RenaissanceRules.json)。只认数，不碰世界对象；用在哪里见 RenaissanceSystem
public sealed class RenaissanceRules
{
    public bool enabled = true;
    // 到了哪个时代才起、过了哪个时代不再延揽名家；全西方至少几座特许市镇；每年几成机会
    public int from_era = 6, until_era = 8, begin_towns = 2;
    public float begin_chance = 0.05f;
    // 起在哪：有大学、受过特许、古典文化的旧地、港市；古典之都陷落后若干年内学者西奔，机会翻几倍
    public float school_appeal = 2f, charter_appeal = 1.5f, classical_appeal = 1.8f, port_appeal = 1.3f, exile_boost = 3f;
    public int exile_years = 30;
    // 起头几成；传到邻城：每年的机会、上限、多盛才外传；有大学、有印刷术传得快
    public float seed = 0.25f, spread = 0.1f, spread_most = 0.25f, spread_from = 0.35f, school_factor = 1.5f, print_factor = 1.5f;
    // 每年长多少：有大学的、供养着名家的；都没有就淡下去；打仗、大疫各折多少
    public float grow = 0.02f, grow_master = 0.05f, fade = 0.02f, war_loss = 0.03f, plague_loss = 0.06f;
    // 延揽名家：文风几成起、每年几成机会、聘金、年俸；手头要有聘金的几倍；别家挖人的机会
    public float hire_from = 0.1f, hire_chance = 0.35f, lure_chance = 0.02f;
    public int hire_cost = 150, stipend = 60, reserve = 4;
    // 每年几成机会成一件作品、其中几成是传世之作；各花多少；一城至多藏几件
    public float work_chance = 0.2f, great_chance = 0.1f;
    public int work_cost = 80, great_cost = 300, works_most = 8;
    // 赞助人得的名望；教廷大兴土木、摊派四方，每件传世之作损教权多少
    public int renown = 12, great_renown = 50;
    public float see_authority = 2f;
    // 破城：至多掳走几件、文风折多少
    public int loot_most = 3;
    public float taken_loss = 0.2f;
    // 焚毁浮华：文风几成起、每年几成机会、至多烧几件、文风折多少
    public float burn_from = 0.5f, burn_chance = 0.005f, burn_loss = 0.2f;
    public int burn_most = 3;
    // 人文之学：城里守旧教的惯性至多弱几成；改革者更可能出在文风盛的城
    public float doubt = 0.25f, spark_weight = 1f;

    private static float Clamp(float value) => Math.Min(1f, Math.Max(0f, value));

    public bool Begins(int towns, float sinceExile, float roll) =>
        towns >= begin_towns && roll < begin_chance * (sinceExile <= exile_years ? exile_boost : 1f);

    public float Appeal(long cash, bool school, bool charter, bool classical, bool port) =>
        (float)Math.Sqrt(Math.Max(1L, cash)) * (school ? school_appeal : 1f) * (charter ? charter_appeal : 1f) * (classical ? classical_appeal : 1f) * (port ? port_appeal : 1f);

    // around：四邻文风够盛的加起来
    public bool Spreads(float around, bool school, bool print, float roll) =>
        around > 0f && roll < Math.Min(spread_most, spread * around * (school ? school_factor : 1f) * (print ? print_factor : 1f));

    public float Next(float level, bool school, bool master, bool war, bool plague)
    {
        float next = level + ((school ? grow : 0f) + (master ? grow_master : 0f)) * (1f - level) - (school || master ? 0f : fade);
        next -= (war ? war_loss : 0f) + (plague ? plague_loss : 0f);
        return next < 0.03f ? 0f : Clamp(next);
    }

    public bool Hires(float level, long money, float roll) => level >= hire_from && money >= (long)hire_cost * reserve && roll < hire_chance;
    public bool Lures(long rich, long poor, float roll) => rich > poor * 2L && roll < lure_chance;
    // 文风越盛，传世之作越多
    public bool Works(float roll) => roll < work_chance;
    public bool Great(float level, float roll) => roll < great_chance * (0.5f + level);
    public bool Burns(float level, bool strict, bool unrest, float roll) =>
        level >= burn_from && roll < burn_chance * (strict ? 3f : 1f) * (unrest ? 2f : 1f);

    public float Doubt(float level) => 1f - doubt * Clamp(level);
    public float SparkWeight(float level) => 1f + spark_weight * Clamp(level);

    public const string FileName = "RenaissanceRules.json";
    private static RenaissanceRules _config;

    public static RenaissanceRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<RenaissanceRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][文艺复兴] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new RenaissanceRules();
        }
    }
}
