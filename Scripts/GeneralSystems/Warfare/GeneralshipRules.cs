using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 用兵的数值与算法(根目录 GeneralshipRules.json)：掂量胜算(FrontSystem.Prudence)、名将用计(FrontSystem.Stratagem)、
// 名将派到要紧处(CorpsSystem.Deploy)、性格遗传(TemperInheritance)。算法只认数，不碰世界对象
public sealed class GeneralshipRules
{
    // —— 掂量胜算 ——
    public bool use_prudence = true;
    // 胜算(本方战力占两边的几成)低于这条线就不打；君主的品级、特质往上往下挪，夹在 floor_least～floor_most
    public float floor = 0.38f, floor_least = 0.2f, floor_most = 0.5f;
    // 打着的仗，胜算再低这么多才抽身(免得来回)
    public float leave_margin = 0.04f;
    public Dictionary<string, float> grade_floor = new()
    {
        ["Hero"] = -0.08f, ["Wise"] = -0.02f, ["Tyrant"] = -0.1f, ["Weak"] = 0.07f, ["Fatuous"] = 0.04f, ["Dissolute"] = 0.04f, ["Minor"] = 0.08f
    };
    public Dictionary<string, float> trait_floor = new()
    {
        ["ambitious"] = -0.05f, ["bloodlust"] = -0.06f, ["evil"] = -0.02f, ["madness"] = -0.08f, ["greedy"] = -0.02f,
        ["pacifist"] = 0.08f, ["content"] = 0.05f, ["paranoid"] = 0.03f
    };
    // 看走眼：把胜算估高估低多少(一年一变)；昏庸又好大喜功的一味往高里估，再加 vainglory
    public float misjudge = 0.02f, vainglory = 0.12f;
    public Dictionary<string, float> grade_misjudge = new()
    {
        ["Hero"] = -0.02f, ["Wise"] = -0.02f, ["Weak"] = 0.04f, ["Fatuous"] = 0.1f, ["Dissolute"] = 0.08f, ["Tyrant"] = 0.06f, ["Minor"] = 0.04f
    };
    public List<string> vain_grades = new() { "Fatuous", "Dissolute", "Tyrant" };
    public List<string> vain_traits = new() { "ambitious", "bloodlust", "greedy", "madness" };
    // 挑城时多少块地以内的军算得上能合力；碰过壁的城几个月里兵力不到上回的几倍不再去
    public float gather_zones = 14f;
    public int shun_months = 6;
    public float shun_grow = 1.25f;
    // 主动撤退也会被追上，折损是溃退的几成
    public float leave_chase = 0.3f;
    // 守方野战没指望时先退进城、退守险地
    public bool use_fall_back = true;
    // 退守险地：找多少块地以内的城，地势抵得上近多少块
    public float strong_zones = 20f, strong_capital = 3f;
    public Dictionary<string, float> strong_ground = new() { ["Mountain"] = 6f, ["Hills"] = 4f, ["River"] = 3f, ["Swamp"] = 2f, ["Forest"] = 1f };

    // —— 用计 ——
    public bool use_stratagem = true;
    // 武略到这么多才会用计；用过一回隔几个月才有下一回
    public int plan_warfare = 12, plan_rest = 3;
    // 出兵前还不知道对面统领是谁，按这么高的武略估
    public int foe_guess = 8;
    // 成算：chance 起，比对面统领每高一点武略加 chance_per，夹在 chance_least～chance_most
    public float chance = 0.3f, chance_per = 0.025f, chance_least = 0.05f, chance_most = 0.85f;
    // 计成的力道随武略高出多少加深：高出 depth_full 点打满，不高出的只有 depth_least 成
    public float depth_least = 0.4f, depth_full = 16f;
    public Dictionary<string, Plan> plans = new()
    {
        // 诱敌：地形险、守着打
        ["lure"] = new Plan { power = 1.7f, foe_power = 0.7f, foe_org = 18f, foe_loss = 1.6f, own_loss = 0.9f, fail = 0.85f, fail_loss = 1.2f,
            ground = new() { ["Mountain"] = 0.12f, ["Hills"] = 0.12f, ["Forest"] = 0.1f, ["Jungle"] = 0.08f, ["Swamp"] = 0.08f, ["River"] = 0.05f, ["Plains"] = -0.12f, ["Desert"] = -0.1f } },
        // 断粮道：对面深入、补给本就不宽裕
        ["supply"] = new Plan { power = 1.15f, foe_power = 0.75f, foe_org = 12f, foe_supply = 0.4f, fail = 0.95f, fail_loss = 1.1f,
            ground = new() { ["Mountain"] = 0.05f, ["Desert"] = 0.1f, ["Snow"] = 0.08f } },
        // 背水：兵少又攻着，置之死地；败了折得重
        ["river"] = new Plan { power = 2f, foe_power = 0.85f, foe_org = 10f, foe_loss = 1.3f, own_loss = 1.1f, fail = 0.75f, fail_loss = 1.5f,
            ground = new() { ["River"] = 0.15f } },
        // 夜袭：哪里都行，力道小
        ["night"] = new Plan { power = 1.4f, foe_power = 0.8f, foe_org = 14f, foe_loss = 1.3f, fail = 0.9f, fail_loss = 1.2f, ground = new() }
    };

    // —— 名将派到要紧处 ——
    public bool use_deploy = true;
    // 名将的武略至少比在任的高这么多才换；一支军换过一回隔几个月；那一仗两边兵力不到本国总兵力的几成不值得换
    public int deploy_gain = 4, deploy_rest = 18;
    public float deploy_scale = 0.12f, deploy_capital = 1.6f;

    // —— 性格遗传 ——
    // 父母每样心性各有几成传给子女；一样也没传到的，几成自己长出一样
    public float temper_inherit = 0.4f, temper_innate = 0.5f;
    public int temper_most = 3;
    // 独立核心没有原版特质表时用的心性，后面是相克的
    public Dictionary<string, List<string>> tempers = new()
    {
        ["ambitious"] = new() { "content" }, ["content"] = new() { "ambitious", "greedy" }, ["greedy"] = new() { "content" }, ["honest"] = new() { "deceitful" },
        ["deceitful"] = new() { "honest" }, ["paranoid"] = new(), ["bloodlust"] = new() { "pacifist" }, ["pacifist"] = new() { "bloodlust" }
    };

    public sealed class Plan
    {
        public float power = 1f, foe_power = 1f, foe_org, foe_supply, foe_loss = 1f, own_loss = 1f, fail = 1f, fail_loss = 1f;
        public Dictionary<string, float> ground = new();
    }

    private static float Of(Dictionary<string, float> table, string key) =>
        table != null && key != null && table.TryGetValue(key, out float value) ? value : 0f;

    private static float Clamp(float value, float least, float most) => Math.Max(least, Math.Min(most, value));

    // 这位君主的底线
    public float Floor(string grade, Func<string, bool> has)
    {
        float value = floor + Of(grade_floor, grade);
        if (has != null && trait_floor != null)
            foreach (KeyValuePair<string, float> trait in trait_floor)
                if (has(trait.Key)) value += trait.Value;
        return Clamp(value, floor_least, floor_most);
    }

    // 把胜算估偏多少。roll：0~1，一年一变
    public float Misjudge(string grade, Func<string, bool> has, float roll)
    {
        float span = Math.Max(0f, misjudge + Of(grade_misjudge, grade));
        bool vain = vain_grades != null && vain_grades.Contains(grade) && has != null && vain_traits != null && vain_traits.Exists(trait => has(trait));
        return vain ? span * roll + vainglory : span * (roll * 2f - 1f);
    }

    public static float Share(float own, float foe) => own + foe <= 0f ? 0.5f : own / (own + foe);

    // 碰过壁的城：兵力没比上回多出多少就别再去
    public bool Shuns(int months, float before, float now) => months < shun_months && now < before * shun_grow;

    public float Chance(Plan plan, int own, int foe, string terrain) =>
        Clamp(chance + (own - foe) * chance_per + Of(plan.ground, terrain), chance_least, chance_most);

    public float Depth(int own, int foe) => Clamp(depth_least + (1f - depth_least) * (own - foe) / Math.Max(1f, depth_full), depth_least, 1f);

    public static float Scale(float full, float depth) => 1f + (full - 1f) * depth;

    // 计成了，两边战力之比变成几倍
    public static float Swing(Plan plan, float depth) => Scale(plan.power, depth) / Math.Max(0.1f, Scale(plan.foe_power, depth));

    // 有计可用的，掂量胜算时把计策的指望算进去
    public static float Hope(Plan plan, float chance, float depth) => chance * Swing(plan, depth) + (1f - chance) * plan.fail;

    // 眼下用得上的计里指望最大的一条；own、foe 是两边的兵力(背水要兵少，断粮道要对面在外)
    public string Pick(bool attacking, bool foeAbroad, float foeSupply, float own, float foe, int warfare, int foeWarfare, string terrain, bool walls)
    {
        if (!use_stratagem || warfare < plan_warfare || plans == null) return null;
        string best = null;
        float most = 1f;
        foreach (KeyValuePair<string, Plan> pair in plans)
        {
            bool fits = pair.Key switch
            {
                "lure" => !walls && (!attacking || own < foe),
                "supply" => foeAbroad || foeSupply < 0.8f,
                "river" => !walls && attacking && own < foe * 0.8f,
                _ => true
            };
            if (!fits || pair.Value == null) continue;
            float hope = Hope(pair.Value, Chance(pair.Value, warfare, foeWarfare, terrain), Depth(warfare, foeWarfare));
            if (hope <= most) continue;
            most = hope;
            best = pair.Key;
        }
        return best;
    }

    // 出兵前掂量：带兵的统领会用计，指望能把战力抬几倍
    public float Promise(bool attacking, float own, float foe, int warfare, string terrain) =>
        Pick(attacking, !attacking, 1f, own, foe, warfare, foe_guess, terrain, false) is { } key
            ? Math.Max(1f, Hope(plans[key], Chance(plans[key], warfare, foe_guess, terrain), Depth(warfare, foe_guess))) : 1f;

    public const string FileName = "GeneralshipRules.json";
    private static GeneralshipRules _config;

    public static GeneralshipRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                // 列表、字典整份换掉，不接在默认值后面
                if (File.Exists(path))
                    _config = JsonConvert.DeserializeObject<GeneralshipRules>(File.ReadAllText(path),
                        new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][用兵] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new GeneralshipRules();
        }
    }
}
