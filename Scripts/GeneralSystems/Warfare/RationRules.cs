using System;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 军粮的数(用户 2026-12-31 "打仗断粮太频繁了不符合现实")：根目录 RationRules.json。算法只认数，不碰世界对象。
// 查存档：补给线几乎不断，断的是口粮——军粮只从各城"存粮"里调，而百姓的粮一入库就吃掉，存粮常年是 0，
// 国家粮仓没有富余时全国的军当月就一粒没有，野战军有六成的人在挨饿。改成三条：
//   · 征发：各城按一年实际吃用的几成征军粮(平时、战时、存亡之战三档)，闹饥荒、被围的城征得少；征走的下回收成里实扣，
//     战时那一档以内算百姓省着吃，再多才算缺粮；
//   · 随军粮：每支军带几个月的粮，调不到、粮道断了先吃自己带的，调得到时慢慢补满；
//   · 挨饿按缺多少减员，不再缺一点也照死
public sealed class RationRules
{
    public bool use_levy = true, use_larder = true;
    // 每月征一年吃用的几成(再除以 12)
    public float levy_peace = 0.08f, levy_war = 0.15f, levy_allout = 0.25f;
    // 缺粮的城按缺多少少征，吃不到这几成就不征了
    public float levy_stop = 0.5f;
    // 带几个月的粮；调得到粮时每月补几个月的
    public float larder_months = 2f, larder_refill = 0.5f;
    // 粮道断了、随军粮还没吃完时，打仗的补给按几成算
    public float carry_supply = 0.5f;
    // 粒米没有时每月死几成、掉多少组织度；差得比这还少的不算挨饿
    public float starve_loss = 0.08f, starve_org = 10f, hunger_floor = 0.1f;

    public float LevyShare(bool war, bool allOut) => !use_levy ? 0f : allOut ? levy_allout : war ? levy_war : levy_peace;

    // 一座城这个月能征多少：eaten、shortage 是一年吃到、缺了多少，relief 是运得出来几成(被围的少)
    public float CityLevy(float eaten, float shortage, float relief, bool war, bool allOut)
    {
        if (eaten <= 0f) return 0f;
        float fed = eaten / (eaten + Math.Max(0f, shortage));
        return eaten / 12f * LevyShare(war, allOut) * Clamp01((fed - levy_stop) / Math.Max(0.01f, 1f - levy_stop)) * Clamp01(relief);
    }

    // 征走的军粮叫百姓少吃的，战时那一档以内算省着吃
    public float Tightened(float shortage, float levied, float need) =>
        Math.Max(0f, Math.Min(Math.Max(0f, shortage), Math.Min(levied, Math.Max(0f, need) * levy_war)));

    // 随军粮：rations 是这个月调到几成；返回实际吃到几成，larder 跟着减
    public float Eat(float rations, ref float larder)
    {
        rations = Clamp01(rations);
        if (!use_larder) return rations;
        float drawn = Math.Min(1f - rations, Math.Max(0f, larder));
        larder = Math.Max(0f, larder - drawn);
        return rations + drawn;
    }

    // 这个月另要几个月的粮补随军粮
    public float Refill(float larder) =>
        !use_larder ? 0f : Math.Max(0f, Math.Min(larder_refill, larder_months - Math.Max(0f, larder)));

    // 挨饿的轻重 0~1
    public float Severity(float rations, float supply, bool carrying)
    {
        float hunger = 1f - Clamp01(rations);
        // 粮道断了、自己还带着粮的不算挨饿
        float cut = supply < 0.3f && !(use_larder && carrying) ? (0.3f - Math.Max(0f, supply)) / 0.3f : 0f;
        float severity = Math.Max(hunger, cut);
        return severity <= hunger_floor ? 0f : severity;
    }

    // 打仗时的补给：带着粮的不至于一断就垮
    public float Fighting(float supply, bool carrying) =>
        use_larder && carrying ? Math.Max(Clamp01(supply), carry_supply) : Clamp01(supply);

    private static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    public const string FileName = "RationRules.json";
    private static RationRules _config;

    public static RationRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<RationRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][军粮] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new RationRules();
        }
    }
}
