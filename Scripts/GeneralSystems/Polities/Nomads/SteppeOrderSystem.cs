using System;
using System.Collections.Generic;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 草原常态(用户 2026-10-20 定"常态下——没灾、没雄主——的游牧国家"四项，全要)：
//   1. 平时不大扩张：大规模的游牧扩张诉求只在雄主在位时发动(见 TempFac_游牧扩张)；平时游牧政权(部落阶段除外，部落之间的征伐
//      照部落联合的规矩走，见 TribalWarSystem)主动开的一般战争只打 PeaceMaxCities 城以内、不在任何帝国里的小国——
//      至多小打小闹(原版挑宣战对象见 WarTargetPatch，帝国与成员见 EmpireCraftPlotsAddition.GetWarTarget；派系诉求
//      "谋求统一""扩张地盘"挑目标与开战时也查，用户 2026-10-21 选"堵平时扩张的漏口"，见 TempFac_谋求统一、TempFac_扩张地盘)；
//      平时的动静只有草原压力引起的劫掠(见 NomadRaidSystem)与下面的争草场。
//   2. 部落争草场(见 SteppeOrderSystem.Feuds)；
//   3. 依附强部(见 SteppeOrderSystem.Attach)；
//   4. 朝贡换赏赐(见 SteppeOrderSystem.Tribute)。
// 每年随草原压力一起结算(NomadRaidSystem 算完压力后分段调用 StepYearlyPart)，每月看争草场到期(Monthly)。诊断日志 [EmpireCraft][游牧常态]。
public static partial class SteppeOrderSystem
{
    public const string LogTag = "[EmpireCraft][游牧常态]";
    public const int PeaceMaxCities = 2;

    // 平时(没有雄主在位)的游牧政权主动开一般战争，只许打两城以内、不在帝国里的小国；别的政权、雄主、部落不受此限。
    // 编旗的政权(八旗多元制、入关前的后金)也不受此限：它是要入主中原的帝国，不是草原常态下的部落(明清鼎革里清打了头几年就只收草原，再不南下)
    public static bool PeacetimeWarAllowed(Kingdom initiator, Kingdom target)
    {
        if (initiator?.data == null || target?.data == null) return true;
        Kingdom realm = FrontSystem.Realm(initiator);
        if (!NomadRaidSystem.IsNomad(realm) || TribalFissionService.IsTribal(initiator) || RulerTraitSystem.FounderReigns(realm) ||
            BannerSystem.Organized(realm))
            return true;
        return !target.IsEmpire() && !target.IsInEmpire() && (target.cities?.Count ?? 0) <= PeaceMaxCities;
    }

    // 每年(见 NomadRaidSystem.StepYear；nomads 是算过草原压力的有劫掠传统的国家)：0 争草场、1 依附强部、2 朝贡换赏赐，依次做
    // 分帧：这一项还没轮到的政权(开头排好次序)、做到第几个、今年已经挑起几场争草场
    private static readonly List<Kingdom> PartQueue = new();
    private static int _part = -1, _partCursor, _feudsStarted;
    private const int PerStep = 3;

    public static void AbortYear()
    {
        PartQueue.Clear();
        _part = -1;
        _partCursor = _feudsStarted = 0;
    }

    // 一项做一段(每段至多 PerStep 个政权，做满一段的时限、真打起来、真有人投靠或称臣就结束这一段；
    // 一家就要三四毫秒，以前固定三家一段，大存档一段十几毫秒)；这一项还有剩下的返回 true
    public static bool StepYearlyPart(int part, List<Kingdom> nomads)
    {
        if (_part != part)
        {
            AbortYear();
            _part = part;
            PartQueue.AddRange(part == 0 ? FeudOrder(nomads) : nomads);
        }
        int end = Math.Min(PartQueue.Count, _partCursor + PerStep);
        while (_partCursor < end)
        {
            Kingdom kingdom = PartQueue[_partCursor++];
            try
            {
                bool acted = part switch
                {
                    0 => FeudYearly(kingdom),
                    1 => AttachYearly(kingdom),
                    _ => TributeYearly(kingdom)
                };
                if (acted) break;
            }
            catch (Exception exception)
            {
                string name = part == 0 ? "争草场" : part == 1 ? "依附强部" : "朝贡换赏赐";
                LogService.LogWarning($"{LogTag} {name}结算失败: {exception.Message}");
            }
            if (YearlySlices.StepDue()) break;
        }
        if (_partCursor < PartQueue.Count && !(part == 0 && _feudsStarted >= MaxFeudsPerYear)) return true;
        AbortYear();
        return false;
    }

    public static void Monthly()
    {
        try
        {
            FeudsMonthly();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"{LogTag} 争草场到期结算失败: {exception.Message}");
        }
    }
}
