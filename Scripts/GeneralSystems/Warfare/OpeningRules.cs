using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 趁虚而入的规则(根目录 OpeningRules.json，用户 2026-12-30)：邻国主力陷在别处、朝着我方的边境空了，AI 更敢开战。
// 算法只认数，不碰世界对象；用在哪里见 WarOpening
public sealed class OpeningRules
{
    public bool use_opening = true;
    // 对方的军离两国边境几个地块以内算守着这一面；没有战事在身的，几成赶得回来
    public float near_zones = 5f, idle_back = 0.6f;
    // 赶得及守这一面的兵到我方的几成，就算守得住(没有空子)
    public float guard_enough = 0.8f;
    // 空虚(0~1)不到多少不当回事；对方至少有多少兵才谈得上"主力在外"
    public float least_gap = 0.25f, least_men = 300f;
    // 对方已经同几家在打，就不再添一家(免得一国受挫四邻群起瓜分)
    public int pile_most = 3;
    // 全空时把对方的国力看低几成(乘君主的胆子)；再胆大也至少当它还剩 weakest
    public float discount = 0.5f, weakest = 0.45f;
    // 挑目标：全空的邻国看着近几成
    public float lure = 0.5f;
    // 空子多大，本来今年无意用兵的君主也动心；他得有这么大的胆子
    public float tempt_gap = 0.45f, tempt_nerve = 0.9f;
    // 邻国见了空子当月就掂量要不要动手：每月多大机会(乘空虚、胆子)
    public float strike = 0.15f;
    // 看准了空子以后，对方回师也不马上作罢：每月淡忘多少
    public float fade = 0.08f;
    // 空子多大才在开战时记一笔
    public float tell_gap = 0.3f;
    // 君主的胆子(1 为常人)：按资质，再按性情加减，夹在 nerve_least 与 nerve_most 之间
    public float nerve_least = 0f, nerve_most = 1.5f;
    public Dictionary<string, float> grade_nerve = new()
    {
        ["Hero"] = 1.3f, ["Wise"] = 1.1f, ["Average"] = 0.8f, ["Tyrant"] = 1.2f, ["Weak"] = 0.3f, ["Fatuous"] = 0.5f, ["Dissolute"] = 0.4f, ["Minor"] = 0.3f
    };
    public Dictionary<string, float> trait_nerve = new()
    {
        ["ambitious"] = 0.3f, ["deceitful"] = 0.3f, ["greedy"] = 0.2f, ["bloodlust"] = 0.2f, ["honest"] = -0.4f, ["content"] = -0.3f, ["paranoid"] = -0.1f, ["pacifist"] = -1f
    };

    private static float Clamp(float value, float least, float most) => Math.Max(least, Math.Min(most, value));

    // 空虚几成：all 对方全部正规军，near 守着这一面的，tied 陷在别处战事里的，ours 我方的兵，foes 对方正同几家在打
    public float Gap(float all, float near, float tied, float ours, int foes)
    {
        if (!use_opening || foes <= 0 || foes >= pile_most || all < least_men || ours <= 0f || tied <= 0f) return 0f;
        float idle = Math.Max(0f, all - near - tied);
        float guard = near + idle * idle_back;
        float open = 1f - Clamp(guard / Math.Max(1f, ours * guard_enough), 0f, 1f);
        float gap = Clamp(tied / all, 0f, 1f) * open;
        return gap < least_gap ? 0f : gap;
    }

    // 上回看到的空子过了几个月还记得多少，同眼下的取大的
    public float Remember(float before, int months, float now)
    {
        float left = before - fade * Math.Max(0, months);
        return Math.Max(now, left < least_gap ? 0f : left);
    }

    public float Nerve(string grade, Func<string, bool> has)
    {
        float value = grade_nerve != null && grade != null && grade_nerve.TryGetValue(grade, out float own) ? own : 1f;
        if (has != null && trait_nerve != null)
            foreach (KeyValuePair<string, float> trait in trait_nerve)
                if (has(trait.Key)) value += trait.Value;
        return Clamp(value, nerve_least, nerve_most);
    }

    // 对方的国力在他眼里还剩几成
    public float Weakened(float gap, float nerve) => Clamp(1f - discount * gap * nerve, weakest, 1f);

    // 空着的邻国看着近几成
    public float Nearer(float gap, float nerve) => Clamp(1f - lure * gap * nerve, 0.1f, 1f);

    public bool Tempts(float gap, float nerve) => gap >= tempt_gap && nerve >= tempt_nerve;

    public float Strike(float gap, float nerve) => Clamp(strike * gap * nerve, 0f, 1f);

    public const string FileName = "OpeningRules.json";
    private static OpeningRules _config;

    public static OpeningRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                // 字典整份换掉，不接在默认值后面
                if (File.Exists(path))
                    _config = JsonConvert.DeserializeObject<OpeningRules>(File.ReadAllText(path),
                        new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][用兵] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new OpeningRules();
        }
    }
}
