using System;
using System.Collections.Generic;
using System.Linq;

namespace EmpireCraft.Scripts.GeneralSystems;

// 一件人生小事：谁、多大岁数、什么处境下会碰上。文字见语言文件 lifeev_<id>：{0} 所在的城 {1} 同行的人
public sealed class LifeEventConfig
{
    public string id = "";
    // youth 少年、ruler 君主、court 朝官、city 城主、general 统领、noble 有爵有封地
    public List<string> roles = new();
    public int min_age = 16, max_age = 200, min_era, max_era = 99;
    public int min_intelligence, min_stewardship, min_warfare;
    public float weight = 1f;
    // 一生一次；不是的隔 gap 年才再有
    public bool once;
    public int gap = 5;
    // famine 所在的城闹饥荒、war 本国在打仗、calm 既无饥荒也无战事
    public string need = "";
    public string without_trait = "";
    // 同行的人：elder 长者、younger 后辈、peer 年岁相近、ruler 本国之君、child 自己的子女；对方生平里记 companion_id 那一条
    public string companion = "", companion_id = "";
    public int renown, money;
    // 真写出一部书来(见 LibrarySystem)
    public bool writes;
}

// 一个人眼下的处境，判断碰得上哪些事只看这些
public sealed class LifeSituation
{
    public readonly HashSet<string> Roles = new();
    public int Age, Era, Intelligence, Stewardship, Warfare;
    public bool Famine, War;
    public Func<string, bool> HasTrait = _ => false;
    // 这件事上回是几年前；没有过为负
    public Func<string, double> YearsSince = _ => -1d;
}

// 人生小事的挑选(用户 2026-12-16 "人物的历史记录还是太贫瘠了""发生的事件太少了")。
// 数值与清单在根目录 LifeEvents.json；这里只按处境筛、按权重抽，不碰世界对象
public sealed class LifeEventRules
{
    public float yearly_chance = 0.07f, youth_chance = 0.22f, last_words_chance = 0.5f;
    public int max_per_life = 14, max_per_year = 160, people_per_step = 24, youth_age = 18, old_age = 55, ruler_children = 4;
    public int faction_merge_years = 3, battle_gap_years = 2, last_words = 6;
    public List<LifeEventConfig> events = new();

    public bool Fits(LifeEventConfig item, LifeSituation who)
    {
        if (item == null || string.IsNullOrEmpty(item.id) || item.weight <= 0f || !item.roles.Any(who.Roles.Contains)) return false;
        if (who.Age < item.min_age || who.Age > item.max_age || who.Era < item.min_era || who.Era > item.max_era) return false;
        if (who.Intelligence < item.min_intelligence || who.Stewardship < item.min_stewardship || who.Warfare < item.min_warfare) return false;
        if (item.need == "famine" && !who.Famine || item.need == "war" && !who.War || item.need == "calm" && (who.Famine || who.War)) return false;
        if (!string.IsNullOrEmpty(item.without_trait) && who.HasTrait(item.without_trait)) return false;
        double since = who.YearsSince(item.id);
        return since < 0d || !item.once && since >= item.gap;
    }

    // roll 在 0~1 之间
    public LifeEventConfig Pick(LifeSituation who, float roll)
    {
        List<LifeEventConfig> open = events.Where(item => Fits(item, who)).ToList();
        float total = open.Sum(item => item.weight), at = Math.Max(0f, roll) * total;
        foreach (LifeEventConfig item in open)
            if ((at -= item.weight) < 0f) return item;
        return open.LastOrDefault();
    }

    // 生平里一串入派记录收拢：前后脚换的只留最后一次，换回原来那派的不另记。给出要去掉的下标
    public static HashSet<int> FoldJoins(IReadOnlyList<(double years, string text)> joins, double within)
    {
        var drop = new HashSet<int>();
        var kept = new List<int>();
        for (int i = 0; i < joins.Count; i++)
        {
            while (kept.Count > 0 && joins[i].years - joins[kept[kept.Count - 1]].years < within)
            {
                // 紧接着又入同一派：留早的那条
                if (joins[kept[kept.Count - 1]].text == joins[i].text) break;
                drop.Add(kept[kept.Count - 1]);
                kept.RemoveAt(kept.Count - 1);
            }
            if (kept.Count > 0 && joins[kept[kept.Count - 1]].text == joins[i].text) drop.Add(i);
            else kept.Add(i);
        }
        return drop;
    }
}
