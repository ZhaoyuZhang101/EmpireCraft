using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;

namespace EmpireCraft.Scripts.GeneralSystems;

// 性格遗传(用户 2026-12-24 "性格有概率遗传")：地图上生的孩子原版自会随父母的特质；只记在族谱里的孩子以前一样性格也没有。
// 建人物表条目时(见 People.Create)父母的心性各有几成传下来，一样没传到的几成自己长一样。相克的不同时有
public static class TemperInheritance
{
    private const string Group = "mind";

    public sealed class Temper
    {
        public string Id;
        public int Weight;
        public List<string> Opposites = new();
        public bool Clashes(ICollection<string> own) => own.Contains(Id) || Opposites.Any(own.Contains);
    }

    private static List<Temper> _all;

    // 原版"mind"一组里出生就可能有的；独立核心没有原版的特质表，用规则里的那份
    public static List<Temper> All()
    {
        if (_all != null) return _all;
        List<Temper> found = AssetManager.traits?.list?.Where(trait => trait != null && trait.group_id == Group && trait.rate_birth > 0)
            .Select(trait => new Temper { Id = trait.id, Weight = trait.rate_birth, Opposites = trait.opposite_list?.ToList() ?? new List<string>() }).ToList();
        if (found is { Count: > 0 }) return _all = found;
        return _all = GeneralshipRules.Config.tempers.Select(pair => new Temper { Id = pair.Key, Weight = 1, Opposites = pair.Value ?? new List<string>() }).ToList();
    }

    public static bool IsTemper(string trait) => All().Exists(temper => temper.Id == trait);

    // 凭空抽几样
    public static void Roll(Person person, int count)
    {
        person.traits ??= new List<string>();
        for (int i = 0; i < count; i++)
        {
            List<Temper> open = All().Where(temper => !temper.Clashes(person.traits)).ToList();
            int total = open.Sum(temper => temper.Weight);
            if (total <= 0) return;
            int roll = UnityEngine.Random.Range(0, total);
            foreach (Temper temper in open)
            {
                if ((roll -= temper.Weight) >= 0) continue;
                person.traits.Add(temper.Id);
                break;
            }
        }
    }

    public static void Give(Person person, Person father, Person mother)
    {
        if (person == null || !person.Alive || person.traits is { Count: > 0 }) return;
        GeneralshipRules rules = GeneralshipRules.Config;
        List<string> own = Inherit(All(), father?.traits, mother?.traits, rules.temper_inherit, rules.temper_most, () => UnityEngine.Random.value);
        if (own.Count > 0) person.traits = own;
        else if (UnityEngine.Random.value < rules.temper_innate) Roll(person, 1);
    }

    // 父母两边每样各掷一次，两边都有的掷两次
    private static List<string> Inherit(List<Temper> all, List<string> father, List<string> mother, float share, int most, Func<float> roll)
    {
        var own = new List<string>();
        foreach (List<string> side in new[] { father, mother })
        {
            if (side == null) continue;
            foreach (string id in side)
            {
                if (own.Count >= most) return own;
                Temper temper = all.FirstOrDefault(entry => entry.Id == id);
                if (temper != null && !temper.Clashes(own) && roll() < share) own.Add(id);
            }
        }
        return own;
    }
}
