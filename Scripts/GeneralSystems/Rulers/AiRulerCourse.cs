#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主的方略怎么走：立下几年之略(AiRulerPlan)，每月看办到哪一步、把盈余照比例分给兵、营建、赈济、存库。
// 先打谁、不犯谁、提防谁由开战与行军的现有规则去认(见 AiRulerBook.Aims、Guards、HoldBack)
public static class AiRulerCourse
{
    private const double Year = 60d;
    private static readonly (string pot, string power)[] Pots = { ("army", "drill"), ("build", "build"), ("relief", "relief") };

    private static AiRulerRules Rules => AiRulerBook.Rules;

    private static Kingdom Find(long id)
    {
        Kingdom realm = id < 0L ? null : World.world.kingdoms.get(id);
        return realm?.data == null || realm.isRekt() ? null : realm;
    }

    public static bool Running(AiRulerPlan plan) => plan != null && World.world.getCurWorldTime() < plan.until;
    public static int YearsLeft(AiRulerPlan plan) => plan == null ? 0 : Math.Max(0, (int)Math.Ceiling((plan.until - World.world.getCurWorldTime()) / Year));

    // 立方略：对象不在了的步骤不要，没写要办到多少的照眼下的家底定一个
    public static void Adopt(AiRulerSeat seat, Kingdom self, AiRulerPlan plan)
    {
        double now = World.world.getCurWorldTime();
        (plan.at, plan.until, plan.era) = (now, now + plan.years * Year, AiRulerBrief.YearText(self));
        plan.steps.RemoveAll(step => step.kind is "friend" or "take" && (Find(step.target) == null || step.target == self.id));
        if (plan.steps.Count == 0) return;
        if (seat.plan is { } old)
        {
            // 另立方略：接着办的那几步不算作罢，取地的接着原先的数；别的没办到头的就此作罢，留着看
            foreach (AiRulerStep step in plan.steps)
                if (old.steps.Find(was => was.kind == step.kind && was.target == step.target && was.state is (AiRulerTrack.Going or AiRulerTrack.Stalled)) is { } same)
                {
                    if (step.kind == "take" && (step.size <= 0L || step.size == same.size)) (step.start, step.size) = (same.start, same.size);
                    old.steps.Remove(same);
                }
            foreach (AiRulerStep step in old.steps.Where(step => step.kind != "other" && step.state is (AiRulerTrack.Going or AiRulerTrack.Stalled))) End(self, step, false);
            if (old.steps.Count > 0) seat.plans_past.Add(old);
            if (seat.plans_past.Count > Rules.plans_kept) seat.plans_past.RemoveRange(0, seat.plans_past.Count - Rules.plans_kept);
        }
        foreach (AiRulerStep step in plan.steps)
        {
            Kingdom other = Find(step.target);
            step.name = other?.GetKingdomName() ?? "";
            bool carried = step.start > 0L;
            if (!carried) step.start = Standing(self, step);
            step.size = step.kind switch
            {
                "take" => Math.Max(1L, Math.Min(step.size > 0L ? step.size : 2L, step.start)),
                "rest" => step.size > step.start ? step.size : Math.Max(200L, step.start * 2L),
                "arm" => step.size > step.start ? step.size : Math.Max(100L, step.start * 5L / 4L),
                "calm" => step.size > 0L ? Math.Min(95L, step.size) : 60L,
                "friend" => Rules.friend_opinion, _ => 0L
            };
            (step.state, step.moved, step.until, step.now) = (AiRulerTrack.Going, now, plan.until, Reached(self, step));
        }
        List<long> Alive(List<long> ids) => ids.Where(id => id != self.id && Find(id) != null).ToList();
        (plan.first, plan.spare, plan.guard) = (Alive(plan.first), Alive(plan.spare), Alive(plan.guard));
        seat.plan = plan;
    }

    // 这一步眼下的数：对方还剩几城、国库、兵、民心
    private static long Standing(Kingdom self, AiRulerStep step) => step.kind switch
    {
        "take" => Find(step.target) is { } foe ? WarSituation.SideCities(foe) : 0L, "rest" => self.GetMoney(), "arm" => WarSituation.SideWarriors(self),
        "calm" => AiRulerBrief.Heart(self), _ => 0L
    };

    // 往「要办到的数」走到了多少：取地数夺来的城，结好数好感，别的就是眼下的数
    private static long Reached(Kingdom self, AiRulerStep step) => step.kind switch
    {
        "take" => Math.Max(0L, Math.Min(step.size, step.start - Standing(self, step))), "friend" => Find(step.target) is { } friend ? DiplomacyLedger.Opinion(friend, self) : 0L, _ => Standing(self, step)
    };

    // 成效页：几成、眼下多少、要多少
    public static (float share, string now, string want) Figures(Kingdom self, AiRulerStep step) =>
        (Progress(self, step).share, string.Format(LM.Get("ai_ruler_now_" + step.kind), Reached(self, step)), string.Format(LM.Get("ai_ruler_want_" + step.kind), step.kind == "friend" ? Rules.friend_opinion : step.size));

    private static void End(Kingdom self, AiRulerStep step, bool good)
    {
        (step.reached, step.later) = Progress(self, step);
        step.state = good ? AiRulerTrack.Done : AiRulerTrack.Failed;
        step.closed = World.world.getCurWorldTime();
        step.closed_era = AiRulerBrief.YearText(self);
    }

    // 办到了几成，与给人看的字
    public static (float share, string text) Progress(Kingdom self, AiRulerStep step)
    {
        long now = Standing(self, step);
        switch (step.kind)
        {
            case "friend":
                if (Find(step.target) is not { } friend) return (1f, "");
                if (DiplomacyLedger.Allied(self, friend)) return (1f, LM.Get("ai_ruler_act_ally"));
                if (RoyalMarriageSystem.Allied(self, friend)) return (1f, LM.Get("ai_ruler_act_marry"));
                if (GreatPowerDiplomacy.Bound(self, friend)) return (1f, LM.Get("ai_ruler_act_pact"));
                int opinion = DiplomacyLedger.Opinion(friend, self);
                return (Clamp(opinion / (float)Rules.friend_opinion), string.Format(LM.Get("ai_ruler_step_opinion"), opinion, Rules.friend_opinion));
            case "take":
                long taken = Math.Max(0L, Math.Min(step.size, step.start - now));
                return (Clamp(taken / (float)Math.Max(1L, step.size)), string.Format(LM.Get("ai_ruler_step_cities"), taken, step.size));
            case "rest":
            case "arm":
            case "calm":
                return (Clamp(now / (float)Math.Max(1L, step.size)), string.Format(LM.Get("ai_ruler_step_" + step.kind), now, step.size));
        }
        return (0f, "");
    }

    private static float Clamp(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

    // 眼下走到哪一步；都办完了是 -1
    public static int Current(AiRulerPlan plan) => plan.steps.FindIndex(step => !step.done);

    public static string NameOf(AiRulerStep step) => step.text.Length > 0 ? step.text : LM.Get("ai_ruler_step_name_" + step.kind);

    // ───────── 每月 ─────────
    public static void Month(AiRulerSeat seat, Kingdom self)
    {
        AiRulerPlan plan = seat.plan;
        if (plan == null) return;
        bool moved = false;
        foreach (AiRulerStep step in plan.steps.Where(step => !step.done && step.kind != "other" && step.state != AiRulerTrack.Failed))
        {
            // 结好不止看好感：结了盟、通了婚也算
            int before = step.state;
            step.done = Progress(self, step).share >= 1f;
            if (!step.done) Rules.Track(step, Math.Min(Reached(self, step), step.size - 1L), World.world.getCurWorldTime());
            if (step.done || step.state == AiRulerTrack.Failed) End(self, step, step.done);
            moved |= step.state != before;
        }
        if (moved) AiRulerBook.Touch();
        if (!Running(plan)) return;
        // 先打之国亡了、成了一家，不再挂着
        int count = plan.first.Count;
        plan.first = plan.first.Where(id => Find(id) is { } foe && !self.IsInSameEmpire(foe)).ToList();
        if (plan.first.Count != count) AiRulerBook.Touch();
        // 没有回话的时候照旧例，钱也不替它花
        if (seat.failed.Length > 0) return;
        double income = (TreasurySystem.Report(self)?.operating_balance ?? 0L) / 12d;
        // 打着仗：营建、赈济的钱都去养兵，攒着的也挪过去(用户 2026-12-20 选「战时财政护栏」)
        bool war = AiRulerWar.Footing(self);
        if (war)
            foreach (string pot in new[] { "build", "relief" })
                if (seat.pots.TryGetValue(pot, out double idle) && idle > 0d)
                {
                    seat.pots.TryGetValue("army", out double army);
                    (seat.pots["army"], seat.pots[pot]) = (army + idle, 0d);
                }
        if (income > 0d)
            foreach ((string pot, string _) in Pots)
            {
                seat.pots.TryGetValue(pot, out double held);
                double monthly = income * (war ? WarShare(plan, pot) : Share(plan, pot)) / 100d;
                // 攒到头就不再攒，留在库里
                seat.pots[pot] = Math.Min(held + monthly, Math.Max(held, monthly * Rules.pot_months));
            }
        foreach ((string pot, string power) in Pots)
        {
            if (!seat.Holds(power) || !seat.pots.TryGetValue(pot, out double held) || held < 1d) continue;
            long spent = AiRulerWorks.Spend(seat, self, pot, (long)held);
            if (spent > 0L) seat.pots[pot] = Math.Max(0d, held - spent);
        }
    }

    public static int Share(AiRulerPlan plan, string pot) => pot switch { "army" => plan.army, "build" => plan.build, "relief" => plan.relief, _ => plan.keep };

    // 打着仗时的分法：营建、赈济的并进养兵(存库的本来就不分出来)
    public static int WarShare(AiRulerPlan plan, string pot) => pot == "army" ? plan.army + plan.build + plan.relief : 0;

    // 附在国情里的方略：走到哪一步、每月怎么分钱
    public static string Brief(AiRulerSeat seat, Kingdom self)
    {
        AiRulerPlan plan = seat.plan;
        if (plan == null) return AiRulerBrief.Say("plan_none");
        if (!Running(plan)) return AiRulerBrief.Say("plan_out");
        string steps = string.Join("；", plan.steps.Select((step, at) => AiRulerBrief.Say("step", (at + 1) + ".", NameOf(step) + (step.name.Length > 0 ? " " + step.name : ""),
            step.done ? "✓" : Progress(self, step).text)));
        return AiRulerBrief.Say("plan", plan.years, plan.era, YearsLeft(plan), steps, plan.army, plan.build, plan.relief, plan.keep);
    }
}
#endif
