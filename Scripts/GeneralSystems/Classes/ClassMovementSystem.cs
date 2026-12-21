using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 阶级的动作、联合与起事资格(规则见 ClassRules，用户 2026-12-21)：
//   · 平日：怨气过线就各有各的闹法(地主隐田、商人罢市、贵族不出兵、工人罢工、军人闹饷……)，拖的是税、兵、正统；
//   · 朝廷：每隔几年应对一回——让步要动别人的利益，被动的阶级拦得住就办不成(记下是谁不答应)，办不成的有钱先花钱买平安，
//     没钱的按君主的脾气弹压或不理；
//   · 久拖：闹了多年没人理，组织得更快、起事的怨气线更低；
//   · 联合：都一肚子气、有共同的对头，就结成一气。带头的必须自己够强，弱的阶级怨气再大也只能跟着；
//   · 起事：带头的挣得开头上的压制、合伙压得过朝廷才反；赢了得势，压人的失势，输了反过来。
// 近代的工潮另有一套(LabourSystem)，这里只替它记着闹了几年、谁在拦。只在主线程调用
public static class ClassMovementSystem
{
    public const string Yield = "yield", Buy = "buy", Guard = "guard", Blocked = "blocked", Ignored = "none";
    private const int NoteYears = 15;

    private static ClassRules Rules => ClassRules.Config;

    #region 年结

    // 怨气结完之后
    public static void Settle(InstitutionRealm realm, float years)
    {
        InstitutionEmpireState host = realm?.State;
        ClassStruggleState state = host?.classes;
        if (state == null || World.world == null) return;
        double now = World.world.getCurWorldTime();
        ClassPowerSystem.Press(host, state);
        foreach (SocialClass social in ClassRules.All)
        {
            float power = ClassRules.Get(state.power, social), grievance = ClassRules.Get(host.class_grievances, social);
            state.movements.TryGetValue(social, out ClassMovement movement);
            if (power < 0.003f || movement != null && grievance < Rules.CalmAt(social))
            {
                state.movements.Remove(social);
                continue;
            }
            if (movement == null)
            {
                if (grievance < Rules.ActAt(social) || Rules.ActOf(social) is not ClassAct act) continue;
                state.movements[social] = movement = new ClassMovement { act = act.id, since = now };
                Note(realm, state, $"{social}:{act.id}", string.Format(LM.Get($"class_act_{act.id}_history"), Name(realm), social.ToTranslate()));
            }
            movement.heat = Rules.Heat(social, movement.heat, grievance, years);
        }
        Ally(realm, host, state, now);
        foreach (KeyValuePair<SocialClass, ClassMovement> pair in state.movements.ToList())
            Answer(realm, host, state, pair.Key, pair.Value, now);
        Tally(realm, state);
        if (realm.IsEmpire) MonarchyLegitimacy.Invalidate(realm.Empire);
    }

    public static int Years(ClassMovement movement) =>
        movement == null || movement.since < 0d || World.world == null || World.world.getCurWorldTime() < movement.since ? 0 : Math.Max(0, Date.getYearsSince(movement.since));

    // 久拖不理的组织得更快
    public static float MobiliseFactor(InstitutionEmpireState host, SocialClass social) =>
        host?.classes != null && host.classes.movements.TryGetValue(social, out ClassMovement movement) && Years(movement) >= Rules.stale_years
            ? Rules.stale_mobilise : 1f;

    // 闹出来的损失合计(近代工潮的减产在 LabourSystem 另算)
    private static void Tally(InstitutionRealm realm, ClassStruggleState state)
    {
        state.losses.Clear();
        foreach (KeyValuePair<SocialClass, ClassMovement> pair in state.movements)
        {
            if (pair.Key == SocialClass.Labour && LabourSystem.Applies(realm.Empire)) continue;
            ClassAct act = Rules.acts.FirstOrDefault(found => found.id == pair.Value.act);
            float bite = Rules.Bite(act, ClassRules.Get(state.power, pair.Key), pair.Value.heat, Years(pair.Value));
            if (bite <= 0f) continue;
            state.losses.TryGetValue(act.effect, out float sum);
            state.losses[act.effect] = sum + bite;
        }
    }

    // 帝国写进史书，同一阶级同一种闹法 NoteYears 年记一回；独立小国太多，不记
    private static void Note(InstitutionRealm realm, ClassStruggleState state, string key, string text, bool grave = false)
    {
        if (!realm.IsEmpire) return;
        double now = World.world.getCurWorldTime();
        if (state.noted.TryGetValue(key, out double at) && now >= at && Date.getYearsSince(at) < NoteYears) return;
        state.noted[key] = now;
        if (grave) EventRecorder.Record(realm.Empire, text);
        else EventRecorder.RecordRoutine(realm.Empire, text);
    }

    private static string Name(InstitutionRealm realm) => realm.IsEmpire ? realm.Empire.GetEmpireFullName() : realm.Name;

    #endregion

    #region 联合

    private static void Ally(InstitutionRealm realm, InstitutionEmpireState host, ClassStruggleState state, double now)
    {
        List<SocialClass> before = state.coalition.ToList();
        SocialClass? head = Head(host, state);
        state.coalition = head == null ? new List<SocialClass>() : Allies(realm, host, state, head.Value);
        if (state.coalition.Count < 2)
        {
            state.coalition.Clear();
            state.coalition_since = -1d;
            return;
        }
        if (before.Count >= 2 && before[0] == state.coalition[0]) return;
        state.coalition_since = now;
        Note(realm, state, "ally:" + state.coalition[0], string.Format(LM.Get("class_coalition_history"), Name(realm), Names(state.coalition)), grave: true);
    }

    public static string Names(IEnumerable<SocialClass> classes) => string.Join(LM.Get("list_separator"), classes.Select(social => social.ToTranslate()));

    // 够强、够怨、最有把握的那个：别人只能跟着他
    private static SocialClass? Head(InstitutionEmpireState host, ClassStruggleState state)
    {
        SocialClass? best = null;
        float top = 0f;
        foreach (SocialClass social in state.movements.Keys)
        {
            if (ClassRules.Get(host.class_grievances, social) < Rules.join_grievance || !CanLead(host, state, social)) continue;
            float odds = Rules.Odds(social, null, state.power, host.class_grievances, host.class_mobilization, host.social_suppression);
            if (odds <= top) continue;
            top = odds;
            best = social;
        }
        return best;
    }

    public static bool CanLead(InstitutionEmpireState host, ClassStruggleState state, SocialClass social)
    {
        float power = ClassRules.Get(state.power, social);
        return Rules.Leads(social, power, Rules.Strength(power, ClassRules.Get(host.class_mobilization, social)),
            Rules.Held(social, state.power, host.class_grievances, host.social_suppression));
    }

    private static List<SocialClass> Allies(InstitutionRealm realm, InstitutionEmpireState host, ClassStruggleState state, SocialClass head)
    {
        var allies = new List<SocialClass> { head };
        float crisis = ClassPowerSystem.Crisis(realm);
        string Cause(SocialClass social) => host.class_grievance_causes != null && host.class_grievance_causes.TryGetValue(social, out string cause) ? cause : "";
        foreach (SocialClass social in ClassRules.All.OrderByDescending(social => ClassRules.Get(state.power, social)))
        {
            if (social == head || ClassRules.Get(host.class_grievances, social) < Rules.join_grievance) continue;
            // 跟带头的说得来，跟已入伙的也不是死对头
            bool same = !string.IsNullOrEmpty(Cause(head)) && Cause(social) == Cause(head);
            if (Rules.Bond(head, social, state.power, same, crisis) < Rules.bond_need) continue;
            if (allies.Any(ally => Rules.Bond(ally, social, state.power, same, crisis) <= 0f)) continue;
            allies.Add(social);
            if (allies.Count > Rules.most_allies) break;
        }
        return allies;
    }

    #endregion

    #region 起事

    // 今年谁反得起来；没人反得起来的说明缘由(social_quiet_*)
    public static SocialClass? Riser(InstitutionRealm realm, float threshold, out string quiet)
    {
        quiet = "";
        InstitutionEmpireState host = realm?.State;
        ClassStruggleState state = host?.classes;
        if (state == null) return null;
        int best = 0;
        // 越往后越接近起事：说最接近的那一个的缘由
        void Say(int stage, string reason, ref string text)
        {
            if (stage <= best) return;
            best = stage;
            text = reason;
        }
        foreach (SocialClass social in state.power.Where(pair => pair.Value > 0.003f).OrderByDescending(pair => ClassRules.Get(host.class_grievances, pair.Key)).Select(pair => pair.Key))
        {
            // 国人不起兵割据，怨气大了在国都暴动、逐君(见 GuoyeSystem)
            if (social == SocialClass.Guoren) continue;
            state.movements.TryGetValue(social, out ClassMovement movement);
            if (ClassRules.Get(host.class_grievances, social) < Rules.RiseAt(threshold, Years(movement))) continue;
            if (ClassRules.Get(state.power, social) < Rules.lead_power || Rules.never_lead.Contains(social))
            {
                Say(1, "weak", ref quiet);
                continue;
            }
            if (ClassRules.Get(host.class_mobilization, social) < SocialCrisisSystem.MobilizationThreshold)
            {
                Say(2, host.social_suppression >= 10f ? "suppressed" : "mobilizing", ref quiet);
                continue;
            }
            List<SocialClass> allies = state.coalition.Count > 0 && state.coalition[0] == social ? state.coalition : new List<SocialClass> { social };
            if (!CanLead(host, state, social) ||
                Rules.Odds(social, allies, state.power, host.class_grievances, host.class_mobilization, host.social_suppression) < Rules.rebel_ratio)
            {
                Say(3, "held", ref quiet);
                continue;
            }
            quiet = "";
            return social;
        }
        return null;
    }

    // 跟着带头的一起反的
    public static List<SocialClass> Followers(Empire empire, SocialClass head)
    {
        ClassStruggleState state = ClassPowerSystem.Of(empire);
        return state != null && state.coalition.Count > 1 && state.coalition[0] == head ? state.coalition.Skip(1).ToList() : new List<SocialClass>();
    }

    // 一城一地的民变(苛政、无地、饥荒)：庶民合起来够不够得着头上的压制。anger 是眼下的火气(0~100)，不看全国组织到几成
    public static bool CommonersCanRise(Kingdom kingdom, float anger)
    {
        InstitutionEmpireState host = InstitutionRealm.Of(kingdom)?.State;
        ClassStruggleState state = host?.classes;
        if (state == null || state.power.Count == 0) return true;
        List<SocialClass> commoners = ClassRules.All.Where(PopularGrievance.IsCommoner).ToList();
        float power = commoners.Sum(social => ClassRules.Get(state.power, social));
        if (power < Rules.lead_power) return false;
        float gathered = Math.Max(anger, commoners.Max(social => ClassRules.Get(host.class_mobilization, social)));
        SocialClass main = commoners.OrderByDescending(social => ClassRules.Get(state.power, social)).First();
        return Rules.Strength(power, gathered) >= Rules.Held(main, state.power, host.class_grievances, host.social_suppression, commoners) * Rules.local_ratio;
    }

    // 起事收场：赢的得势、压他的失势；输的抬不起头。followers 是一同起事的，得失减半
    public static void Settled(ClassStruggleState state, SocialClass social, IEnumerable<SocialClass> followers, bool won)
    {
        if (state == null) return;
        void Move(SocialClass who, float amount) => state.fortune[who] = Mathf.Clamp(ClassRules.Get(state.fortune, who) + amount, -0.9f, 0.9f);
        Move(social, won ? Rules.win_fortune : Rules.lose_fortune);
        foreach (SocialClass follower in followers ?? Enumerable.Empty<SocialClass>()) Move(follower, (won ? Rules.win_fortune : Rules.lose_fortune) * 0.5f);
        if (won)
            foreach (SocialClass presser in ClassRules.All)
                if (Rules.PressOf(presser, social) is float weight and > 0f) Move(presser, Rules.win_foe_fortune * Mathf.Min(1f, weight));
        state.movements.Remove(social);
        state.coalition.Clear();
        state.coalition_since = -1d;
    }

    // 农民军打赢打输(无地起义、饥民起义)：原主那边记一笔，自己立的国里地主贵族一时抬不起头
    public static void PeasantWarEnded(Kingdom rebel, Kingdom origin, bool won)
    {
        Settled(ClassPowerSystem.Of(origin), SocialClass.Peasant, null, won);
        if (!won || rebel == null || rebel.isRekt() || InstitutionRealm.Of(rebel) is not { Core: not null } realm) return;
        ClassPowerSystem.Shares(realm);
        Settled(realm.State?.classes, SocialClass.Peasant, new[] { SocialClass.Labour }, true);
    }

    #endregion

    #region 朝廷应对

    // 求的一方使多大劲：自己、一同闹的、朝中替他说话的
    private static float PushOf(InstitutionRealm realm, InstitutionEmpireState host, ClassStruggleState state, SocialClass social)
    {
        state.movements.TryGetValue(social, out ClassMovement movement);
        float allied = state.coalition.Contains(social)
            ? state.coalition.Where(ally => ally != social).Sum(ally => ClassRules.Get(state.power, ally) * ClassRules.Get(host.class_grievances, ally) / 100f) : 0f;
        float power = ClassRules.Get(state.power, social);
        return Rules.Push(power, ClassRules.Get(host.class_grievances, social), Years(movement), ClassRules.Get(host.class_mobilization, social), allied,
                   RulerQualitySystem.Of(realm.RulerPerson).ToString()) +
               0.5f * power * Mathf.Max(0f, ClassRules.Get(state.regard, social));
    }

    // 这件事谁拦着：办得成返回空。harms 是伤着的阶级与轻重(怨气分)
    public static SocialClass? Blocker(InstitutionRealm realm, IEnumerable<SocialClass> askers, Dictionary<SocialClass, float> harms)
    {
        (float push, float veto, SocialClass? who) = Weigh(realm, askers, harms);
        return push >= veto ? null : who;
    }

    // 求的一方使多大劲、拦的一方多大劲、拦得最凶的是谁
    private static (float push, float veto, SocialClass? who) Weigh(InstitutionRealm realm, IEnumerable<SocialClass> askers, Dictionary<SocialClass, float> harms)
    {
        InstitutionEmpireState host = realm?.State;
        ClassStruggleState state = host?.classes;
        if (state == null || state.power.Count == 0 || harms == null || harms.Count == 0) return (0f, 0f, null);
        float masses = ClassPowerSystem.Tide(state, "masses");
        Dictionary<SocialClass, float> heard = harms.ToDictionary(pair => pair.Key,
            pair => pair.Value * Rules.VetoVoice(PopularGrievance.IsCommoner(pair.Key), masses));
        (float veto, SocialClass? who) = Rules.Veto(heard, state.power, state.regard);
        return (askers.Sum(social => PushOf(realm, host, state, social)), veto, who);
    }

    // 闹着的一方求什么、被谁拦着(界面「谁拦着」)：近代工人求的是工钱、工时，别的求的是治本的那几样
    public sealed class Standoff
    {
        public SocialClass Asker, Blocker;
        public string Ask;
        public float Push, Veto;
        // 一同不肯的、说得来能拉来帮腔的
        public List<SocialClass> Against, Friends;
    }

    public static Standoff StandoffOf(InstitutionRealm realm, SocialClass asker)
    {
        ClassStruggleState state = realm?.State?.classes;
        if (state == null || !state.movements.TryGetValue(asker, out ClassMovement movement) || movement.blocked_by == null) return null;
        var asks = new List<(string ask, Dictionary<SocialClass, float> harms)>();
        if (asker == SocialClass.Labour && LabourSystem.Applies(realm.Empire)) asks.Add(LabourSystem.NextAsk(realm.Empire));
        else asks.AddRange(ClassSoothing.For(asker).Where(act => act.grievance < 0f).OrderBy(act => act.grievance).Select(act => (act.id, ClassSoothing.Harms(act, asker))));
        foreach ((string ask, Dictionary<SocialClass, float> harms) in asks)
        {
            (float push, float veto, SocialClass? who) = Weigh(realm, new[] { asker }, harms);
            if (who == null || push >= veto) continue;
            float crisis = ClassPowerSystem.Crisis(realm);
            return new Standoff
            {
                Asker = asker, Blocker = who.Value, Ask = ask, Push = push, Veto = veto,
                Against = harms.Keys.Where(social => ClassRules.Get(state.power, social) >= 0.01f).OrderByDescending(social => harms[social] * ClassRules.Get(state.power, social)).ToList(),
                Friends = ClassRules.All.Where(social => social != asker && !harms.ContainsKey(social) && ClassRules.Get(state.power, social) >= 0.01f &&
                        Rules.Bond(asker, social, state.power, false, crisis) >= Rules.bond_need).OrderByDescending(social => ClassRules.Get(state.power, social)).ToList()
            };
        }
        return null;
    }

    public static SocialClass? Blocker(Empire empire, SocialClass asker, Dictionary<SocialClass, float> harms) =>
        empire == null ? null : Blocker(InstitutionRealm.Of(empire), new[] { asker }, harms);

    // 诉求里动人根本利益的那几样(劳动立法、普选、土地改革……)：被动的阶级势力大，根本提不上朝
    public static SocialClass? ClaimBlocker(Empire empire, TemporaryFactionType claim)
    {
        if (empire == null || !Rules.veto_claims.Contains(claim.ToString())) return null;
        var gains = new List<SocialClass>();
        var harms = new Dictionary<SocialClass, float>();
        foreach (SocialClass social in ClassRules.All)
        {
            float effect = FactionClassSystem.GetClaimClassEffect(claim, social);
            if (effect > 0f) gains.Add(social);
            else if (effect < 0f) harms[social] = -effect;
        }
        return Blocker(InstitutionRealm.Of(empire), gains, harms);
    }

    // 近代工潮那边记一笔：谁拦着不让步
    public static void NoteBlocked(Empire empire, SocialClass asker, SocialClass blocker, string ask)
    {
        ClassStruggleState state = ClassPowerSystem.Of(empire);
        if (state == null || !state.movements.TryGetValue(asker, out ClassMovement movement)) return;
        MarkBlocked(InstitutionRealm.Of(empire), state, asker, movement, blocker, ask);
    }

    private static void MarkBlocked(InstitutionRealm realm, ClassStruggleState state, SocialClass social, ClassMovement movement, SocialClass blocker, string ask)
    {
        movement.refused++;
        movement.blocked_by = blocker;
        movement.answer = Blocked;
        movement.answered_at = World.world.getCurWorldTime();
        Note(realm, state, $"{social}:blocked", string.Format(LM.Get("class_blocked_history"), Name(realm), social.ToTranslate(), LM.Get("class_ask_" + ask), blocker.ToTranslate()));
    }

    private static void Answer(InstitutionRealm realm, InstitutionEmpireState host, ClassStruggleState state, SocialClass social, ClassMovement movement, double now)
    {
        if (movement.answered_at >= 0d && now >= movement.answered_at && Date.getYearsSince(movement.answered_at) < Rules.answer_wait_years) return;
        // 近代的劳资自有一套(见 LabourSystem)
        if (social == SocialClass.Labour && LabourSystem.Applies(realm.Empire)) return;
        Kingdom core = realm.Core;
        long money = core.GetMoney();
        string grade = RulerQualitySystem.Of(realm.RulerPerson).ToString();
        // 不挑阶级的开仓济贫只给庶民与市民：大户、官吏、军人不缺这一口
        bool poor = PopularGrievance.IsCommoner(social) || social == SocialClass.Citizen;
        List<SootheAct> acts = ClassSoothing.For(social).Where(act => act.grievance < 0f && (poor || act.classes?.Length > 0)).ToList();
        // 先想治本的(动别人利益的)，拦下了再想花钱的
        SocialClass? blocker = null;
        string ask = "";
        bool willing = UnityEngine.Random.value < Mathf.Clamp01(0.6f * (Rules.ruler_push.TryGetValue(grade, out float push) ? push : 1f));
        if (willing)
            foreach (SootheAct act in acts.OrderByDescending(act => act.others.Count > 0).ThenBy(act => act.grievance))
            {
                int price = ClassSoothing.Price(act, core);
                if (price > 0 && money < price * Rules.relief_reserve) continue;
                Dictionary<SocialClass, float> harms = ClassSoothing.Harms(act, social);
                if (Blocker(realm, new[] { social }, harms) is SocialClass who)
                {
                    blocker ??= who;
                    if (ask == "") ask = act.id;
                    continue;
                }
                if (price > 0) core.SubMoney(price, TreasuryCategory.Welfare);
                ClassSoothing.Apply(host, act, social);
                movement.answer = harms.Count > 0 ? Yield : Buy;
                movement.answered_at = now;
                movement.heat *= 0.5f;
                if (harms.Count > 0) movement.blocked_by = null;
                Note(realm, state, $"{social}:{movement.answer}", string.Format(LM.Get("class_yield_history"), Name(realm), LM.Get("class_ask_" + act.id), social.ToTranslate()));
                if (blocker is SocialClass still)
                {
                    movement.refused++;
                    movement.blocked_by = still;
                }
                return;
            }
        if (blocker is SocialClass opposed) MarkBlocked(realm, state, social, movement, opposed, ask);
        // 弹压：只压组织，怨气更深
        if (ClassRules.Get(host.class_mobilization, social) >= 40f && social is not (SocialClass.Army or SocialClass.Officer) &&
            TerminalReformRules.Config.soothe.FirstOrDefault(act => act.mobilization < 0f) is SootheAct guard &&
            UnityEngine.Random.value < (Rules.ruler_guard.TryGetValue(grade, out float harsh) ? harsh : 0.4f))
        {
            ClassSoothing.Apply(host, guard, social);
            movement.answer = Guard;
            movement.answered_at = now;
            Note(realm, state, $"{social}:guard", string.Format(LM.Get("class_guard_history"), Name(realm), social.ToTranslate()));
            return;
        }
        if (blocker != null) return;
        movement.answer = Ignored;
        movement.answered_at = now;
    }

    #endregion

    #region 效果

    private static float Loss(Kingdom kingdom, string effect) =>
        ClassPowerSystem.Of(kingdom)?.losses is { } losses && losses.TryGetValue(effect, out float value) ? value : 0f;

    // 税收流失的比例(见 TaxErosionSystem)：各税各有各的闹法，官吏怠政样样少收
    public static float TaxLoss(Kingdom kingdom, TreasuryCategory category)
    {
        string effect = category switch
        {
            TreasuryCategory.LandTax => "land_tax",
            TreasuryCategory.ResidentTax => "resident_tax",
            TreasuryCategory.CommercialTax => "commerce_tax",
            TreasuryCategory.IndustrialTax => "industry_tax",
            _ => null
        };
        return effect == null ? 0f : Mathf.Min(Rules.tax_most, Loss(kingdom, effect) + Loss(kingdom, "all_tax"));
    }

    // 兵源(见 CorpsSystem)：贵族不出兵、军人闹饷
    public static float LevyFactor(Kingdom kingdom) => 1f - Mathf.Min(Rules.levy_most, Loss(kingdom, "levy"));

    // 正统(见 MonarchyLegitimacy、ModernLegitimacy)：读书人上书议政
    public static int LegitimacyPenalty(Empire empire) => ClassPowerSystem.Of(empire)?.losses is { } losses && losses.TryGetValue("legitimacy", out float value)
        ? -Mathf.RoundToInt(value) : 0;

    #endregion
}
