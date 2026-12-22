using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes.TemporaryFactions.Claims;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 雄主亲自南下(用户 2026-12-22 问"游牧为什么没有南下的动力"，选"中原衰弱时多出雄主""衰到底可打中央")。
// 游牧扩张这条诉求只挂在同化派上，又要当权派来提：试跑里两成的雄主年份朝中没有同化派，有也常不当权，
// 雄主挨着衰到底的唐十几年不南下。这里每年轮着看雄主在位的游牧汗国：
//   · 四邻定居帝国有隙到 campaign_gap、手上没在打游牧扩张、腾得出手(见 TempFac_游牧扩张.HeroFree)、
//     离上回亲征满 campaign_cooldown_years 年；
//   · 目标取游牧扩张候选里的头一个(衰弱帝国的南邻按有隙排前头，兵力只比肯来救的，见 NomadSouth.SouthTarget)，
//     头一个不是南下(有隙不到 campaign_gap)就不亲征；
//   · 集结后宣战，同诉求施行(见 TempFac_游牧扩张.Execute)。诉求那条路照旧，两条路合计手上的游牧扩张之战不过两场。
// 诊断日志 [EmpireCraft][游牧南下]。
public static class NomadCampaign
{
    private static SteppeSouthRules Rules => SteppeSouthRules.Config;

    private static object _world;
    private static double _lastYear = -1d;
    // 这一年还没看的汗国(一回看一家)
    private static readonly List<Empire> Pending = new();

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && kingdom.cities?.Count > 0;

    private static bool Hero(Kingdom core) => Alive(core) && NomadRaidSystem.IsNomad(core) && RulerTraitSystem.FounderReigns(core);

    // 全世界扫描(见 WorldYearlyScans)：每年排一遍雄主在位的游牧汗国，之后一回看一家
    public static void TryScan()
    {
        if (World.world?.kingdoms == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, World.world))
        {
            _world = World.world;
            _lastYear = -1d;
            Pending.Clear();
        }
        double now = World.world.getCurWorldTime();
        if (Pending.Count > 0)
        {
            Empire empire = Pending[Pending.Count - 1];
            Pending.RemoveAt(Pending.Count - 1);
            try
            {
                using (FrameProfiler.Measure("游牧南下·雄主亲征")) Consider(empire, now);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"{NomadSouth.LogTag} {empire?.GetEmpireName()} 雄主亲征结算失败: {exception.Message}");
            }
            return;
        }
        if (_lastYear >= 0d && now >= _lastYear && Date.getYearsSince(_lastYear) < 1) return;
        bool first = _lastYear < 0d;
        _lastYear = now;
        // 读档后头一年只记起点
        if (first) return;
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (Hero(empire?.CoreKingdom)) Pending.Add(empire);
    }

    private static void Consider(Empire empire, double now)
    {
        Kingdom core = empire?.CoreKingdom;
        if (empire == null || empire.isRekt() || !Hero(core)) return;
        // 游牧文化才有(同游牧扩张，见 TempFac_游牧扩张.TargetReady)
        if (!ClaimRules.HasTrait(empire, OnomasticsRule.NomadTrait)) return;
        SteppeState state = NomadRaidSystem.State(core);
        if (state.campaign_at >= 0d && now >= state.campaign_at &&
            Date.getYearsSince(state.campaign_at) < Rules.campaign_cooldown_years) return;
        // 手上已有游牧扩张之战(亲征或诉求发动的)、正为别的仗集结的不再亲征
        if (!TempFac_游牧扩张.HeroFree(core, 1) || core.GetOrCreate().muster_target_id >= 0) return;
        (Kingdom target, float gap) = TempFac_游牧扩张.Candidates(empire).FirstOrDefault();
        if (target == null || gap < Rules.campaign_gap) return;
        if (!WarMuster.Declare(core, target, EmpireWarType.游牧扩张, announce: false, gate: TempFac_游牧扩张.Gate(target))) return;
        state.campaign_at = now;
        Empire theirs = target.GetEmpire();
        PersonView khan = core.RulerPerson();
        string text = string.Format(LM.Get("nomad_campaign_history"), khan.Name, empire.GetEmpireName(),
            theirs?.GetEmpireName() ?? target.GetKingdomName(), target.GetKingdomName());
        EventRecorder.Record(empire, text, khan, core);
        LogService.LogInfo($"{NomadSouth.LogTag} 雄主亲征：{empire.GetEmpireName()} 伐 {target.GetKingdomName()}" +
                           $"({theirs?.GetEmpireName()} 有隙{gap:0.00})，兵力{WarSituation.Power(empire):0} 对 {target.GetNationalPower():0}" +
                           $"(肯来救的 {NomadSouth.ReliefPower(theirs, target):0})");
    }
}
