using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.Flags;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.Terminal;

// 世系格挂即位时的国旗(用户 2026-12-11 "君主世系的人物卡片能显示黑白遗像和君主的国旗")：
// 从这国(帝国按中央国)的国旗沿革里挑即位那年在挂的一面(即位当年因改朝换的旗也算)，画成 PNG 放进国旗那一份，
// 手机照 /flag/<旗号>.png 取。沿革里一面旗的参数不会再变，画过的按参数记住。
public static partial class TerminalHost
{
    private const int LineageFlagsPerCall = 16;
    private static readonly Dictionary<string, string> EntryFlagTags = new();
    private static int _lineageFlagsDrawn;
    private static int _lineageFlagFrame = -1;

    private static string LineageFlagTag(Kingdom realm, int startYearsAgo)
    {
        if (realm?.data == null || startYearsAgo < 0) return null;
        List<FlagEntry> list;
        try
        {
            list = KingdomFlagSystem.History(realm);
        }
        catch
        {
            return null;
        }
        FlagEntry pick = null;
        foreach (FlagEntry entry in list)
        {
            if (entry == null) continue;
            if (pick == null || Date.getYearsSince(entry.at) >= startYearsAgo - 1) pick = entry;
        }
        if (pick == null) return null;
        string key = pick.civ + "|" + pick.stage + "|" + pick.realm + "|" + pick.dynasty + "|" + pick.name + "|" + pick.ideology + "|" + pick.virtue + "|" + pick.shift +
                     (pick.custom != null ? "|m" + pick.custom.Signature() : pick.charge >= 0 || pick.colorA >= 0 || pick.colorB >= 0 || pick.colorC >= 0 || pick.colorD >= 0
                         ? "|t" + pick.charge + "," + pick.colorA + "," + pick.colorB + "," + pick.colorC + "," + pick.colorD : "");
        if (EntryFlagTags.TryGetValue(key, out string known) && (known == null || FlagPngs.ContainsKey(known))) return known;
        // 一回备状态至多新画几面，其余下一回
        int frame = UnityEngine.Time.frameCount;
        if (frame != _lineageFlagFrame)
        {
            _lineageFlagFrame = frame;
            _lineageFlagsDrawn = 0;
        }
        if (_lineageFlagsDrawn >= LineageFlagsPerCall) return null;
        _lineageFlagsDrawn++;
        string tag = null;
        try
        {
            FlagImage image = KingdomFlagSystem.FlagImageOf(pick);
            byte[] png = image == null ? null : FlagPng(image);
            if (png != null)
            {
                tag = "h" + pick.realm + "-" + ((uint)StableHash(key)).ToString("x8");
                if (FlagPngs.Count >= MaxFlagPngs) FlagPngs.Clear();
                FlagPngs[tag] = png;
            }
        }
        catch (Exception e)
        {
            LogService.LogWarning("[EmpireCraft][终端] 世系国旗 " + key + ": " + e.Message);
        }
        if (EntryFlagTags.Count > 2000) EntryFlagTags.Clear();
        EntryFlagTags[key] = tag;
        return tag;
    }
}
