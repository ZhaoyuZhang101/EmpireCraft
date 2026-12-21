using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Terminal;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 安抚一个阶级的办法(清丈、放良、发饷、减税、限工时……数值在 TerminalReform.json 的 soothe)。手机上亲自下令与 AI 朝廷应对共用
public static class ClassSoothing
{
    public static IEnumerable<SootheAct> For(SocialClass social) =>
        TerminalReformRules.Config.soothe.Where(act => TerminalReformRules.Suits(act, social.ToString()));

    public static int Price(SootheAct act, Kingdom kingdom)
    {
        int cities = kingdom?.GetEmpire()?.kingdoms_list?.Where(member => member?.cities != null && !member.isRekt()).Sum(member => member.cities.Count) ??
                     kingdom?.cities?.Count ?? 1;
        return TerminalReformRules.Price(act.cost, Math.Max(1, cities));
    }

    // 伤着谁：阶级 → 添多少怨气
    public static Dictionary<SocialClass, float> Harms(SootheAct act, SocialClass social)
    {
        var harms = new Dictionary<SocialClass, float>();
        foreach (KeyValuePair<string, float> pair in act.others)
            if (pair.Value > 0f && Enum.TryParse(pair.Key, out SocialClass other) && other != social) harms[other] = pair.Value;
        return harms;
    }

    // 办了：这一头消气，那一头记恨。银钱由调用方出
    public static void Apply(InstitutionEmpireState state, SootheAct act, SocialClass social)
    {
        Aggrieve(state, social, act.grievance);
        foreach (KeyValuePair<string, float> pair in act.others)
            if (Enum.TryParse(pair.Key, out SocialClass other) && other != social) Aggrieve(state, other, pair.Value);
        if (act.mobilization != 0f && state.class_mobilization != null && state.class_mobilization.TryGetValue(social, out float gathered))
            state.class_mobilization[social] = Mathf.Clamp(gathered + act.mobilization, 0f, 100f);
    }

    public static void Aggrieve(InstitutionEmpireState state, SocialClass social, float delta)
    {
        if (state.class_grievances.TryGetValue(social, out float value)) state.class_grievances[social] = InstitutionRules.Clamp100(value + delta);
    }
}
