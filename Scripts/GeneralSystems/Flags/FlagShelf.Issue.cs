using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;

namespace EmpireCraft.Scripts.GeneralSystems.Flags;

// 旗库里的旗自己挂出去(用户 2026-12-17：在哪个文化设计的就用在哪个文化；挂了理念的，那个理念的政党执政就用作国旗，也作党徽)：
//   · 没挂理念的：同文化新立国、改朝时挂上，同一面不两国同挂(跟着国号写字的不限，各写各的)；
//   · 挂了理念的：同文化里这个理念的政党上台就换上，下台换回原来那面。亲手给这一国做的旗平时不动，只在换执政理念时让位，下台还它。
// 挂出去的是副本，存在 FlagState.issued 里：库里删了、换一台设备打开存档，旗都还在
public static partial class FlagShelf
{
    // 这个文化归哪些旗：本文化的优先，其次全部文化通用的
    private static List<Entry> Fit(string culture, string ideology)
    {
        List<Entry> fit = All.Where(entry => entry.used && entry.ideology == ideology && (entry.culture.Length == 0 || entry.culture == culture)).ToList();
        List<Entry> own = fit.Where(entry => entry.culture.Length > 0).ToList();
        return own.Count > 0 ? own : fit;
    }

    private static Entry Pick(List<Entry> fit, long seed) => fit.Count == 0 ? null : fit[(int)((seed & 0x7FFFFFFFL) % fit.Count)];

    // 这一国里这个理念用哪面：国旗、党徽都问这里，取的是同一面
    public static FlagDesign ForIdeology(string culture, string ideology, long seed) =>
        string.IsNullOrEmpty(ideology) ? null : Pick(Fit(culture, ideology), seed)?.design;

    // 没挂理念的：taken 答别国是不是正挂着这一面
    private static FlagDesign ForCulture(string culture, long seed, Func<FlagDesign, bool> taken)
    {
        List<Entry> fit = Fit(culture, "");
        return fit.Count == 0 ? null : Pick(fit.Where(entry => entry.design.Live() || !taken(entry.design)).ToList(), seed)?.design;
    }

    // ruling = 执政理念，没有政党、共和国为空；fresh = 刚立国或改了朝；look = 旗库变过，再看一眼有没有合适的
    public static void Issue(FlagState state, string culture, string ruling, bool fresh, bool look, long seed, Func<FlagDesign, bool> taken)
    {
        bool known = state.issued_for != null, turned = (state.issued_for ?? "") != ruling;
        if (turned || !known)
        {
            state.issued_for = ruling;
            // 旧存档头一回判：亲手做的、手动选了照规则的都不动
            if (turned && known) Turn(state, culture, ruling, seed);
        }
        if (state.custom != null || state.plain && !fresh || !turned && !fresh && !look) return;
        if (ForIdeology(culture, ruling, seed) is { } party)
        {
            if (state.issued == null || state.issued_ideology != ruling) Hang(state, party, ruling);
            return;
        }
        if (!fresh) return;
        FlagDesign drawn = ForCulture(culture, seed, taken);
        if (drawn != null || state.issued_ideology.Length == 0) Hang(state, drawn, "");
    }

    // 换了执政理念
    private static void Turn(FlagState state, string culture, string ruling, long seed)
    {
        // 上一个理念的旗下台就撤，哪怕是亲手挂上的那一面
        if (state.custom != null && Find(state.custom) is { ideology.Length: > 0 } mine && mine.ideology != ruling) state.custom = null;
        if (state.issued_ideology.Length > 0) Hang(state, null, "");
        if (ForIdeology(culture, ruling, seed) != null)
        {
            state.plain = false;
            if (state.custom == null || Find(state.custom)?.ideology == ruling) return;
            state.kept = state.custom;
            state.custom = null;
        }
        else if (state.kept != null)
        {
            state.custom ??= state.kept;
            state.kept = null;
        }
    }

    private static void Hang(FlagState state, FlagDesign design, string ideology)
    {
        state.issued = design?.Copy();
        state.issued_ideology = design == null ? "" : ideology;
        if (design != null) state.plain = false;
    }
}
