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
        foreach (AiRulerStep step in plan.steps)
        {
            Kingdom other = Find(step.target);
            step.name = other?.GetKingdomName() ?? "";
            step.start = Standing(self, step);
            step.size = step.kind switch
            {
                "take" => Math.Max(1L, Math.Min(step.size > 0L ? step.size : 2L, step.start)),
                "rest" => step.size > step.start ? step.size : Math.Max(200L, step.start * 2L),
                "arm" => step.size > step.start ? step.size : Math.Max(100L, step.start * 5L / 4L),
                "calm" => step.size > 0L ? Math.Min(95L, step.size) : 60L,
                _ => 0L
            };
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
        if (!Running(plan)) return;
        bool moved = false;
        foreach (AiRulerStep step in plan.steps.Where(step => !step.done && step.kind != "other"))
            if (Progress(self, step).share >= 1f) step.done = moved = true;
        // 先打之国亡了、成了一家，不再挂着
        int count = plan.first.Count;
        plan.first = plan.first.Where(id => Find(id) is { } foe && !self.IsInSameEmpire(foe)).ToList();
        if (moved || plan.first.Count != count) AiRulerBook.Touch();
        // 没有回话的时候照旧例，钱也不替它花
        if (seat.failed.Length > 0) return;
        double income = (TreasurySystem.Report(self)?.operating_balance ?? 0L) / 12d;
        if (income > 0d)
            foreach ((string pot, string _) in Pots)
            {
                seat.pots.TryGetValue(pot, out double held);
                double monthly = income * Share(plan, pot) / 100d;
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
