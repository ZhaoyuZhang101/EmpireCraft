#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 成效页上的一行
public sealed class AiRulerGoal
{
    public AiRulerTrack Track;
    public AiRulerDeed Deed;
    public AiRulerStep Step;
    // 出处、眼下多少、要多少、右下角的年份、卡在哪
    public string Source = "", Now = "", Want = "", When = "", Why = "";
    public float Share;
}

// AI 君主说过要办的事，办到哪儿了(用户 2026-12-17「他说的这些政策我很难看到他达成了还是没有」)：
// 当场就办成的记已成；开战、决议、改制、攻科技、召见这些要等的，每月核一遍，到头了记成败与后来怎样
public static class AiRulerTally
{
    private const double Year = 60d;
    private static AiRulerRules Rules => AiRulerBook.Rules;
    private static double Now => World.world.getCurWorldTime();
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);

    private static Kingdom Find(long id)
    {
        Kingdom realm = id < 0L ? null : World.world.kingdoms.get(id);
        return realm?.data == null || realm.isRekt() ? null : realm;
    }

    private static Empire Own(Kingdom self) => self.IsEmpire() ? self.GetEmpire() : null;

    // 立了项、一时见不着分晓的事
    private static bool Slow(AiRulerDeed deed) => deed.act is "declare" or "research" or "institute" or "propose" or "summon" || AiRulerWorks.PlotOf(deed) != null;

    // 刚办下：记起头的数
    public static void Open(AiRulerDeed deed, Kingdom self)
    {
        deed.moved = Now;
        if (!deed.done || !Slow(deed))
        {
            Close(deed, self, deed.done, "");
            return;
        }
        deed.state = AiRulerTrack.Going;
        deed.until = Now + Rules.track_years * Year;
        deed.size = 100L;
        if (deed.act == "declare") deed.start = Find(deed.target_id) is { } foe ? WarSituation.SideCities(foe) : 0L;
        else deed.start = deed.now = Measure(deed, self).value;
    }

    internal static void Close(AiRulerTrack track, Kingdom self, bool good, string later)
    {
        track.state = good ? AiRulerTrack.Done : AiRulerTrack.Failed;
        track.closed = Now;
        track.closed_era = AiRulerBrief.YearText(self);
        if (later.Length > 0) track.later = later;
    }

    // ───────── 每月 ─────────
    public static void Month(AiRulerSeat seat, Kingdom self)
    {
        foreach (AiRulerDecision made in seat.decisions)
            foreach (AiRulerDeed deed in made.deeds)
                if (deed.state is AiRulerTrack.Going or AiRulerTrack.Stalled) Check(deed, self);
    }

    private static void Check(AiRulerDeed deed, Kingdom self)
    {
        int before = deed.state;
        (long value, string end, bool good) = Measure(deed, self);
        if (end != null) Close(deed, self, good, end);
        // 仗打多久都不算停滞，打完才见分晓
        else if (deed.act == "declare") deed.now = value;
        else
        {
            Rules.Track(deed, value, Now);
            if (deed.state == AiRulerTrack.Failed) Close(deed, self, false, LM.Get("ai_ruler_later_overdue"));
        }
        if (deed.state != before) AiRulerBook.Touch();
    }

    // 办到百分之几；end 不为空是有了分晓
    private static (long value, string end, bool good) Measure(AiRulerDeed deed, Kingdom self)
    {
        Empire empire = Own(self);
        (long, string, bool) Dropped() => (0L, LM.Get("ai_ruler_later_dropped"), false);
        switch (deed.act)
        {
            case "declare": return Fight(deed, self);
            case "research":
                string culture = empire == null ? null : TechDriveSystem.CultureOf(empire);
                if (culture == null || !TechnologySystem.TryGetTech(deed.value, out var tech)) return Dropped();
                if (TechnologySystem.HasTech(culture, deed.value)) return (100L, LM.Get("ai_ruler_later_learned"), true);
                return empire.data.tech_drive?.tech_id == deed.value
                    ? (Percent(TechnologySystem.GetProgress(culture, deed.value), TechnologySystem.GetCost(culture, tech)), null, false) : Dropped();
            case "institute":
                InstitutionEmpireState state = InstitutionSystem.EnsureRealmState(InstitutionRealm.Of(self));
                if (state.applied_node_ids.Contains(deed.value) || empire != null && InstitutionSystem.IsEnacted(empire, deed.value)) return (100L, LM.Get("ai_ruler_later_enacted"), true);
                return state.active_reform?.node_id == deed.value ? (Percent(state.active_reform.progress, 100f), null, false) : Dropped();
            case "propose":
                if (empire == null) return Dropped();
                CourtState court = CourtSystem.State(empire);
                if (court.memorial is { } memorial && memorial.claim == deed.value) return (memorial.stage * 20L, null, false);
                CourtMemorialRecord record = court.history?.Where(item => item.claim == deed.value && item.closed >= deed.moved).OrderBy(item => item.closed).FirstOrDefault();
                if (record == null) return (0L, null, false);
                bool passed = record.outcome?.StartsWith("court_log_completed", StringComparison.Ordinal) == true;
                return (passed ? 100L : 0L, LM.Get(passed ? "ai_ruler_later_passed" : record.outcome == "court_log_rejected" ? "ai_ruler_later_rejected" : "ai_ruler_later_dropped"), passed);
            case "summon": return AiRulerAudience.Asking(deed) ? (0L, null, false) : (0L, LM.Get("ai_ruler_later_unheard"), false);
        }
        string plot = AiRulerWorks.PlotOf(deed);
        if (plot == null) return (100L, "", true);
        if (Schemes.Find(plot, self) is { } scheme) return (Percent(scheme.progress, scheme.effort), null, false);
        return DecisionSystem.DoneAt(self, plot) >= deed.moved && deed.moved >= 0d ? (100L, LM.Get("ai_ruler_later_carried"), true) : Dropped();
    }

    private static long Percent(float value, float whole) => Math.Max(0L, Math.Min(99L, (long)(value * 100f / Math.Max(0.01f, whole))));

    private static (long value, string end, bool good) Fight(AiRulerDeed deed, Kingdom self)
    {
        Kingdom foe = Find(deed.target_id);
        if (foe == null) return (deed.start, LM.Get("ai_ruler_later_fallen"), true);
        long taken = Math.Max(0L, deed.start - WarSituation.SideCities(foe));
        if (AiRulerActs.WarBetween(self, foe) is { } war)
        {
            deed.war = war.data.id;
            deed.until = -1d;
            return (taken, null, false);
        }
        if (deed.war >= 0L) return (taken, F(taken > 0L ? "ai_ruler_later_won" : "ai_ruler_later_void", taken), taken > 0L);
        return WarMuster.Against(self, foe) ? (0L, null, false) : (0L, LM.Get("ai_ruler_later_unfought"), false);
    }

    // ───────── 给人看 ─────────
    // 了结了的事，到今天又怎样；没什么可说的是空
    public static string Later(Kingdom self, AiRulerDeed deed)
    {
        if (deed.later.Length > 0 || deed.state != AiRulerTrack.Done) return deed.later;
        Empire empire = Own(self);
        Kingdom other = Find(deed.target_id);
        string Tie(bool holds, string yes, string no) => LM.Get(other == null ? "ai_ruler_later_gone" : holds ? yes : no);
        switch (deed.act)
        {
            case "heir":
                if (self.RulerPerson().Identity?.id == deed.target_id) return LM.Get("ai_ruler_later_crowned");
                return LM.Get(self.GetHeirPerson().Identity?.id == deed.target_id ? "ai_ruler_later_heir" : "ai_ruler_later_heir_lost");
            case "ally": return Tie(other != null && DiplomacyLedger.Allied(self, other), "ai_ruler_later_held", "ai_ruler_later_broken");
            case "pact": return Tie(other != null && GreatPowerDiplomacy.Bound(self, other), "ai_ruler_later_held", "ai_ruler_later_over");
            case "peace": return Tie(other != null && !self.isInWarWith(other), "ai_ruler_later_quiet", "ai_ruler_later_war_again");
            case "relief":
                int hungry = self.cities.Count(city => city?.data != null && FamineUnrestSystem.InFamine(city));
                return hungry == 0 ? LM.Get("ai_ruler_later_fed") : F("ai_ruler_later_hungry", hungry);
            case "tax": return F("ai_ruler_later_tax", AiRulerActs.TaxOf(self));
            case "appoint": return empire == null ? "" : LM.Get(AiRulerWorks.Holds(empire, deed) ? "ai_ruler_later_office" : "ai_ruler_later_office_lost");
            case "stand": return LM.Get(SurrenderSystem.Standing(self) ? "ai_ruler_later_standing" : "ai_ruler_later_stood");
        }
        return "";
    }

    // 说过要办的：现行、先前的方略各步，与历回所办的事；同一件事再三办的只看最近一回。在行的、停滞的在前
    public static List<AiRulerGoal> Goals(AiRulerSeat seat, Kingdom self)
    {
        var goals = new List<AiRulerGoal>();
        foreach (AiRulerPlan plan in seat.plans_past.Append(seat.plan).Where(plan => plan != null).Reverse())
            for (int i = 0; i < plan.steps.Count; i++)
                if (plan.steps[i].kind != "other") goals.Add(Of(self, plan, i));
        var seen = new HashSet<string>();
        foreach (AiRulerDecision made in Enumerable.Reverse(seat.decisions))
            foreach (AiRulerDeed deed in made.deeds)
                if (seen.Add(deed.act + "|" + deed.target_id + "|" + (deed.act is "tax" or "summon" ? "" : deed.value))) goals.Add(Of(self, made, deed));
        return goals.OrderBy(goal => goal.Track.state is AiRulerTrack.Going or AiRulerTrack.Stalled ? 0 : 1).ToList();
    }

    private static AiRulerGoal Of(Kingdom self, AiRulerPlan plan, int at)
    {
        AiRulerStep step = plan.steps[at];
        bool open = step.state is AiRulerTrack.Going or AiRulerTrack.Stalled;
        (float share, string now, string want) = AiRulerCourse.Figures(self, step);
        return new AiRulerGoal
        {
            Track = step, Step = step, Share = step.state == AiRulerTrack.Done ? 1f : open ? share : step.reached, Now = open || step.later.Length == 0 ? now : step.later, Want = open ? want : "",
            Source = F("ai_ruler_goal_plan", plan.years, at + 1), When = open ? Left(plan.until) : step.closed_era.Length > 0 ? step.closed_era : plan.era,
            Why = step.state is AiRulerTrack.Stalled or AiRulerTrack.Failed ? Hindrance(self, step) : ""
        };
    }

    private static AiRulerGoal Of(Kingdom self, AiRulerDecision made, AiRulerDeed deed)
    {
        bool open = deed.state is AiRulerTrack.Going or AiRulerTrack.Stalled;
        var goal = new AiRulerGoal
        {
            Track = deed, Deed = deed, Source = LM.Get("ai_ruler_cause_" + made.cause), Share = deed.state == AiRulerTrack.Done ? 1f : 0f,
            When = open && deed.until >= 0d ? Left(deed.until) : !open && deed.closed_era.Length > 0 ? deed.closed_era : made.era
        };
        if (deed.state == AiRulerTrack.Done)
        {
            string later = Later(self, deed);
            goal.Now = later.Length > 0 ? later : deed.gain;
        }
        else if (!open) goal.Now = goal.Why = deed.note.Length > 0 ? deed.note : deed.later.Length > 0 ? deed.later : deed.why.Length > 0 ? LM.Get(deed.why) : "";
        else if (deed.act == "declare")
        {
            goal.Now = deed.war < 0L ? LM.Get("ai_ruler_goal_muster") : F("ai_ruler_now_take", deed.now);
            goal.Want = F("ai_ruler_goal_foe", deed.start);
            goal.Share = deed.start <= 0L ? 0f : Mathf.Clamp01(deed.now / (float)deed.start);
        }
        else if (deed.act == "summon") goal.Now = LM.Get("ai_ruler_goal_asking");
        else
        {
            long value = Measure(deed, self).value;
            goal.Now = F("ai_ruler_goal_share", value);
            goal.Share = value / 100f;
        }
        return goal;
    }

    private static string Left(double until) => F("ai_ruler_goal_left", Math.Max(0, (int)Math.Ceiling((until - Now) / Year)));

    // 这一步难在哪：民心看最重的病因，存钱看最大的出项
    private static string Hindrance(Kingdom self, AiRulerStep step) => step.kind switch
    {
        "calm" => AiRulerBrief.Ills(self).Select(ill => F("ai_ruler_hard_calm", ill.name, ill.weight)).FirstOrDefault() ?? "",
        "rest" => AiRulerBrief.TopExpense(self) is { name: { Length: > 0 } } top ? F("ai_ruler_hard_rest", top.name, top.amount) : "",
        "arm" => LM.Get("ai_ruler_why_recruits"),
        _ => AiRulerCourse.Progress(self, step).text
    };

    // 卡在哪：停滞的先说，再说最近落空的
    public static List<string> Stuck(List<AiRulerGoal> goals) =>
        goals.Where(goal => goal.Why.Length > 0 && goal.Track.state is (AiRulerTrack.Stalled or AiRulerTrack.Failed))
            .OrderBy(goal => goal.Track.state == AiRulerTrack.Stalled ? 0 : 1).Select(goal => F("ai_ruler_stuck", TitleOf(goal), goal.Why)).Distinct().Take(3).ToList();

    public static string TitleOf(AiRulerGoal goal) =>
        goal.Step != null ? (AiRulerCourse.NameOf(goal.Step) + " " + goal.Step.name).Trim() : UI.Shell.Pages.AiRulerPage.DeedLine(goal.Deed).Trim();
}
#endif
