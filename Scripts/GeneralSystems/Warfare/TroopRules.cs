using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 军队本身的规则(根目录 TroopRules.json，用户 2026-12-30 "做第一批")：兵种配伍与相克(FrontSystem.Pairing)、成军挑兵种(CorpsArmSystem.Pick)、
// 伤兵与溃卒(CorpsSystem.Wounded)、兵将相习(CorpsSystem.Bond)。算法只认数，不碰世界对象
public sealed partial class TroopRules
{
    // —— 兵种配伍 ——
    // 分成几类：foot 步兵、火枪、步枪，missile 弓兵，horse 骑兵、战车，guns 火炮，armor 装甲车、坦克，air 飞机，rabble 义军
    public bool use_mix = true;
    // 几类搭配着打至多加几成战力；mix_full 是配得多匀算配齐(1 减去各类占比的平方和)。清一色的不加
    public float mix_most = 0.12f, mix_full = 0.6f;
    // 相克：左边这一类打右边那一类，战力乘多少(按对面这一类占几成折算，没写的按 1)
    public Dictionary<string, Dictionary<string, float>> counter = new()
    {
        ["horse"] = new() { ["missile"] = 1.25f, ["guns"] = 1.2f, ["rabble"] = 1.15f, ["armor"] = 0.7f },
        ["foot"] = new() { ["horse"] = 1.15f },
        ["missile"] = new() { ["foot"] = 1.1f, ["rabble"] = 1.1f },
        ["guns"] = new() { ["foot"] = 1.1f, ["armor"] = 1.1f },
        ["armor"] = new() { ["foot"] = 1.1f, ["missile"] = 1.25f, ["horse"] = 1.25f },
        ["air"] = new() { ["armor"] = 1.15f, ["guns"] = 1.1f }
    };

    // —— 成军挑兵种 ——
    // 缺什么补什么、照驻地地形、照对手挑；都关了就按本文化的编成随机
    public bool use_pick = true;
    // 本国这一类占的比编成里该有的少，就多挑；倍数夹在这中间
    public float need_least = 0.4f, need_most = 2.5f;
    // 地形、相克的倍数各取几次方(越大挑得越准)
    public float ground_power = 2f, foe_power = 2f;

    // —— 伤兵与溃卒 ——
    public bool use_wounded = true;
    // 交战折损里伤兵占几成：全败 wounded_lost，全胜 wounded_won，按战况取中间；溃散回乡的占 scatter。余下的是阵亡
    public float wounded_lost = 0.2f, wounded_won = 0.4f, scatter = 0.12f;
    // 溃退时被追杀的折损：伤兵、逃散各占几成
    public float chase_wounded = 0.1f, chase_scatter = 0.45f;
    // 在别国地界上逃散的，几成回得了乡
    public float scatter_abroad = 0.5f;
    // 溃退时丢下几成伤兵
    public float abandon = 0.4f;
    // 伤兵每月好几成；好了的几成归队，余下的落了残疾回乡；每月伤重不治几成，断粮、被围时另算
    public float heal = 0.2f, heal_back = 0.8f, die = 0.04f, die_starved = 0.15f;
    // 溃兵扰民：逃散的人占这座城百姓的比例乘 rout_harm，至多 rout_most，不到 rout_least 不算(记作官军扰民，见 TroopConduct)
    public float rout_harm = 4f, rout_least = 0.05f, rout_most = 0.4f;

    // —— 兵将相习 ——
    public bool use_bond = true;
    // 相习 0~100：0 时战力乘 bond_low，100 时乘 bond_high；旧存档与新成的军从 bond_new 起
    public float bond_low = 0.94f, bond_high = 1.1f, bond_new = 40f;
    // 每月涨多少：平时、交战；没有统领时每月落多少
    public float bond_peace = 0.8f, bond_war = 2.5f, bond_idle = 2f;
    // 换将：旧的相习剩几成；新统领的武略每点补多少、至多补多少(名将一到，军中就服)
    public float bond_keep = 0.3f, bond_fame = 1.5f, bond_fame_most = 30f;
    // 更戍法之下将不专兵，相习到此为止
    public float bond_rotated = 40f;
    // 兵只认将：相习过了 bond_private，名将受的猜忌、拥兵自立的分量至多再加 bond_suspicion 成
    public float bond_private = 60f, bond_suspicion = 0.5f;

    private static float Clamp(float value, float least, float most) => Math.Max(least, Math.Min(most, value));

    // 各类占几成
    public static Dictionary<string, float> Shares(IEnumerable<(string kind, float men)> side)
    {
        var shares = new Dictionary<string, float>();
        float all = 0f;
        foreach ((string kind, float men) in side)
        {
            if (kind == null || !(men > 0f)) continue;
            all += men;
            shares[kind] = shares.TryGetValue(kind, out float had) ? had + men : men;
        }
        if (all > 0f)
            foreach (string kind in new List<string>(shares.Keys)) shares[kind] /= all;
        return shares;
    }

    // 搭配着打加多少；义军不成阵势，按步兵算一类
    public float Mix(Dictionary<string, float> shares)
    {
        if (!use_mix || shares == null || shares.Count < 2) return 1f;
        float same = 0f, foot = 0f;
        foreach (KeyValuePair<string, float> part in shares)
            if (part.Key is "foot" or "rabble") foot += part.Value;
            else same += part.Value * part.Value;
        same += foot * foot;
        return 1f + mix_most * Clamp((1f - same) / Math.Max(0.01f, mix_full), 0f, 1f);
    }

    // 这一类打对面这样的编成，战力乘多少
    public float Counter(string kind, Dictionary<string, float> foes) => use_mix ? Against(kind, foes) : 1f;

    private float Against(string kind, Dictionary<string, float> foes)
    {
        if (kind == null || foes == null || counter == null || !counter.TryGetValue(kind, out Dictionary<string, float> table) || table == null) return 1f;
        float value = 1f;
        foreach (KeyValuePair<string, float> part in foes)
            if (table.TryGetValue(part.Key, out float factor)) value += part.Value * (factor - 1f);
        return value;
    }

    // 成军时这一兵种的分量乘多少：want 编成里该占几成，have 本国眼下占几成，ground 合不合驻地地形
    public float Want(string kind, float want, float have, float ground, Dictionary<string, float> foes) => !use_pick ? 1f
        : Clamp((want + 0.1f) / (have + 0.1f), need_least, need_most) * (float)Math.Pow(Math.Max(0.1f, ground), ground_power) *
          (float)Math.Pow(Math.Max(0.1f, Against(kind, foes)), foe_power);

    // 折损里伤、散各几成。won 这一边的战况(0 全败～1 全胜)，chased 是溃退时被追杀的，abroad 在别国地界上
    public (float wounded, float scattered) Split(float won, bool chased, bool abroad)
    {
        float hurt = chased ? chase_wounded : wounded_lost + (wounded_won - wounded_lost) * Clamp(won, 0f, 1f);
        float gone = (chased ? chase_scatter : scatter) * (abroad ? scatter_abroad : 1f);
        hurt = Clamp(hurt, 0f, 1f);
        return (hurt, Clamp(gone, 0f, 1f - hurt));
    }

    // 这个月的伤兵：死了几成、好了几成(剩下的接着养)。余下不到五个人的一次了结
    public (float dead, float healed) Tend(float men, bool starved)
    {
        float dead = Clamp(starved ? die_starved : die, 0f, 1f);
        if (men < 5f) return (dead, 1f - dead);
        return (dead, starved ? 0f : Clamp(heal, 0f, 1f - dead));
    }

    // 溃兵扰民有多凶
    public float Harm(float scattered, float people)
    {
        if (scattered <= 0f) return 0f;
        float level = Math.Min(rout_most, scattered / Math.Max(1f, people) * rout_harm);
        return level < rout_least ? 0f : level;
    }

    public float Bond(float bond) => use_bond ? bond_low + (bond_high - bond_low) * Clamp(bond, 0f, 100f) / 100f : 1f;

    // 新统领到任时的相习
    public float Start(float before, int warfare) => Clamp(Math.Max(0f, before) * bond_keep + Math.Min(bond_fame_most, Math.Max(0, warfare) * bond_fame), 0f, 100f);

    public float Grow(float bond, bool led, bool fighting, bool rotated)
    {
        if (!led) return Math.Max(0f, bond - bond_idle);
        // 改行更戍以前攒下的慢慢淡，不一下子抹掉
        if (rotated && bond >= bond_rotated) return Math.Max(bond_rotated, bond - bond_idle);
        return Math.Min(rotated ? bond_rotated : 100f, bond + (fighting ? bond_war : bond_peace));
    }

    // 兵只认将：猜忌与自立的分量乘多少
    public float Private(float bond) => !use_bond || bond <= bond_private ? 1f : 1f + bond_suspicion * Clamp((bond - bond_private) / Math.Max(1f, 100f - bond_private), 0f, 1f);

    public const string FileName = "TroopRules.json";
    private static TroopRules _config;

    public static TroopRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                // 字典整份换掉，不接在默认值后面
                if (File.Exists(path))
                    _config = JsonConvert.DeserializeObject<TroopRules>(File.ReadAllText(path),
                        new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][军队] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new TroopRules();
        }
    }
}
