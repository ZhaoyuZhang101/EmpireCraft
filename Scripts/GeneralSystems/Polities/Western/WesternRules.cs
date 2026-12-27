using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 西方联姻得国与雄主的数值与算法(根目录 WesternRules.json)。算法只认数，不碰世界对象；用在哪里见 WesternRealm、
// EmpireCraftKingdomBehCheckHeir.CrownedCognate、RoyalMarriageSystem.HeiressBonus、PersonalUnionService
public sealed class WesternRules
{
    // 先君没有在世子女：外孙、外甥已是别国君主或储君的，多大机会排到兄弟、孙辈前面；隔几步以内
    public float cognate_first = 0.8f;
    public int cognate_steps = 4;
    // 议婚更看重女王、女储君，其次是没有兄弟的公主
    public float heiress_bonus = 2f, brotherless_bonus = 1.5f;
    // 议到婚的那一年，至多给几位还没定亲的王室成员各议一门(储君、国王在前，再到王子公主)
    public int royal_matches = 3;
    // 王室子女夭折(在各国都有的幼儿夭折之外另算)：几成的人家子女多半养不大，那样的人家、寻常人家各夭折几成。
    // 不能家家一样：一位君主平均生六个，人人多夭折三四成也还是个个有后，外家、女继承人轮不上
    public float frail_house = 0.3f, frail_death = 0.95f, child_death = 0.15f;
    // 雄主：几位君主里挑一位、上一位身后隔几年、每年几分之一的机会出一位；多大年纪的才点(太老的打不了几年)
    public int conqueror_one_in = 10, conqueror_gap_years = 60, conqueror_chance_one_in = 8;
    public int conqueror_from_age = 16, conqueror_until_age = 50;
    // 雄主：兵力到对方几成就敢打；几倍就要整国吞并；本国各军战力
    public float conqueror_strength = 0.6f, conqueror_annex_strength = 1.2f, conqueror_combat = 1.2f;
    // 雄主几个月另起一场战事；自己挑起的仗至多几场(挨打的、助战的不算)
    public int campaign_months = 6, campaign_wars = 4;
    // 雄主身后，无主之地几城以上归一位部将；至多几位
    public int marshal_cities = 2, most_marshals = 4;

    // 按国与先君定死，反复问都一样
    public bool CognateFirst(long kingdom, long dead) => Roll(kingdom, dead) < cognate_first;

    // 这家的孩子夭折几成：按父(母)一方的编号定死，一辈子不变
    public float ChildDeath(long parent) => Roll(parent, 7919L) < frail_house ? frail_death : child_death;

    private static double Roll(long a, long b)
    {
        ulong mixed = unchecked((ulong)a * 0x9E3779B97F4A7C15UL ^ (ulong)b * 0xC2B2AE3D27D4EB4FUL);
        mixed ^= mixed >> 31;
        mixed = unchecked(mixed * 0xBF58476D1CE4E5B9UL);
        return (mixed >> 11) / (double)(1UL << 53);
    }

    public float Heiress(bool female, bool enthroned, bool brotherless) =>
        !female ? 0f : enthroned ? heiress_bonus : brotherless ? brotherless_bonus : 0f;

    // 分割继承：各国(主要王国在前)归第几个孩子。whole：这一国是先君凭血缘新得的，头一回传位不拆，随长子女
    public static int[] Allot(IReadOnlyList<bool> whole, int children)
    {
        var heirs = new int[whole.Count];
        int next = 1;
        for (int i = 1; i < whole.Count; i++)
            if (!whole[i] && next < children) heirs[i] = next++;
        return heirs;
    }

    public bool InPrime(int age) => age >= conqueror_from_age && age <= conqueror_until_age;

    // 雄主敢不敢打：只看两家兵力。手上几场仗、有没有反霸同盟都不管
    public bool Dares(double ours, double theirs) => ours >= theirs * conqueror_strength;

    public const string FileName = "WesternRules.json";
    private static WesternRules _config;

    public static WesternRules Config
    {
        get
        {
            if (_config != null) return _config;
            try
            {
                string path = Path.Combine(ModClass._declare.FolderPath, FileName);
                if (File.Exists(path)) _config = JsonConvert.DeserializeObject<WesternRules>(File.ReadAllText(path));
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][西方] {FileName} 读取失败，按默认规则：{exception.Message}");
            }
            return _config ??= new WesternRules();
        }
    }
}
