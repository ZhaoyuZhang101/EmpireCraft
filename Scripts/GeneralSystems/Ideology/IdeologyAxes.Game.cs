using System;
using System.Collections.Generic;
using System.IO;
using NeoModLoader.General;
using NeoModLoader.services;
using Newtonsoft.Json;

namespace EmpireCraft.Scripts.GeneralSystems;

// 理念坐标里要碰游戏的部分：读根目录 IdeologyRules.json、按本文化的科技算长出了哪几根轴(见 IdeologyAxes.cs)
public static partial class IdeologyAxes
{
    public const string FileName = "IdeologyRules.json";

    private static IdeologyRules LoadRules()
    {
        try
        {
            string folder = ModClass._declare?.FolderPath;
            string path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, FileName);
            if (path != null && File.Exists(path))
                return JsonConvert.DeserializeObject<IdeologyRules>(File.ReadAllText(path),
                    new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace });
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][理念坐标] {FileName} 读取失败，按默认规则：{exception.Message}");
        }
        return new IdeologyRules();
    }

    // 本文化长出了哪几根轴(位掩码)。科技系统没开的文化、没有文化的地方一律四根全有
    public static int UnlockedMask(string culture)
    {
        if (!CultureService.IsValidCulture(culture) || !TechnologySystem.IsActiveFor(culture)) return All;
        int mask = 0;
        for (int axis = 0; axis < Count; axis++)
        {
            IdeologyAxisRule rule = Rules.axes[axis];
            bool unlocked = true;
            if (rule?.unlock_techs != null)
                foreach (string tech in rule.unlock_techs)
                    if (!string.IsNullOrEmpty(tech) && !TechnologySystem.HasTech(culture, tech))
                    {
                        unlocked = false;
                        break;
                    }
            if (unlocked) mask |= 1 << axis;
        }
        return mask;
    }

    public static string AxisId(int axis) => axis >= 0 && axis < Count ? Rules.axes[axis]?.id ?? "" : "";

    // 轴两端的叫法：经济、民族两根只有近代叫法；权力、传统在多半人还信古代学说的时候用古代叫法(分权 ↔ 集权、变法 ↔ 守礼)
    public static string EndName(int axis, bool positive, bool ancient)
    {
        string key = $"ideology_axis_{AxisId(axis)}_{(positive ? "pos" : "neg")}";
        if (ancient && LM.Has(key + "_ancient")) key += "_ancient";
        return LM.Get(key);
    }

    // 站在这根轴的哪一头，用话说：到 StrongFrom 直呼那一端的名字，到 LeanFrom 是「偏某某」，再近是「某某居中」
    public const float LeanFrom = 15f, StrongFrom = 50f;

    public static string Lean(int axis, float value, bool ancient) => Math.Abs(value) < LeanFrom
        ? string.Format(LM.Get("ideology_lean_middle"), LM.Get("ideology_axis_" + AxisId(axis)))
        : Math.Abs(value) >= StrongFrom ? EndName(axis, value > 0f, ancient) : string.Format(LM.Get("ideology_lean_toward"), EndName(axis, value > 0f, ancient));

    // 一处坐标用话说：偏得最明显的几根轴(至多 most 根)，都不偏的说「不偏不倚」
    public static string Describe(IdeologyPoint point, int mask, bool ancient, int most = 2, bool brief = false)
    {
        var leans = new List<int>();
        for (int axis = 0; axis < Count; axis++)
            if (Unlocked(mask, axis) && Math.Abs(point[axis]) >= LeanFrom) leans.Add(axis);
        leans.Sort((a, b) => Math.Abs(point[b]).CompareTo(Math.Abs(point[a])));
        if (leans.Count == 0) return LM.Get("ideology_lean_none");
        if (leans.Count > most) leans.RemoveRange(most, leans.Count - most);
        return string.Join(" · ", leans.ConvertAll(axis => brief ? EndName(axis, point[axis] > 0f, ancient) : Lean(axis, point[axis], ancient)));
    }
}
