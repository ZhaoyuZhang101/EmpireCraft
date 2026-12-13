using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 邦交与承认(近代外交之一)：
//   · 五级：断交、未建交、代办、大使、盟好。级数越高双方越亲善，条约、情报站也要看它；升级要对方点头，降级、断交自己就能定；
//     开战即断交，和约之后从未建交重新走起；没有单独记过的按寻常邦交(代办，同阵营的互派大使)；
//   · 承认：革命夺权的新政权、新立之国，要一国国争取承认。没得到对方承认的只能停在未建交，谈不了条约；
//     六成国家认下(或过了十五年)就算在国际上立足，正统上升。理念相近的认得快，相左的迟迟不认。
// 数值在 ModernRules.json 的 envoys 一节
public static class EnvoySystem
{
    public const int Severed = 0, Unopened = 1, Charge = 2, Ambassador = 3, Cordial = 4;
    public const int NewState = 0, Revolution = 1;

    private static EnvoyRules R => ModernRules.Config.envoys;
    private static ModernDiplomacyData Data => ModernDiplomacySystem.Data;

    public static string LevelName(int level) => LM.Get("envoy_level_" + Mathf.Clamp(level, Severed, Cordial));

    internal static int OpinionAt(int level) => level >= 0 && level < R.opinion.Length ? R.opinion[level] : 0;

    #region 查询

    // 两国邦交的级数
    public static int Level(Empire a, Empire b)
    {
        if (a == null || b == null || a == b) return Charge;
        if (a.CoreKingdom.isInWarWith(b.CoreKingdom)) return Severed;
        int level = ModernDiplomacySystem.Relation(a, b) is { level: >= 0 } relation ? relation.level
            : WorldOrderSystem.SameBloc(a.CoreKingdom, b.CoreKingdom) ? Ambassador : Charge;
        return level > Unopened && !Mutual(a, b) ? Unopened : level;
    }

    public static RecognitionData Pending(Empire subject) => subject == null ? null : Data.recognitions.FirstOrDefault(item => item.subject == subject.id);

    // by 认不认 subject 这个政权
    public static bool Recognises(Empire by, Empire subject) => Data.recognitions.Count == 0 || by == subject || Pending(subject) is not { } item || item.yes.Contains(by.id);

    private static bool Mutual(Empire a, Empire b) => Recognises(a, b) && Recognises(b, a);

    internal static int RecognitionOpinion(Empire self, Empire them) => Data.recognitions.Count > 0 && !Recognises(them, self) ? R.unrecognised_opinion : 0;

    #endregion

    #region 动作：办不成返回原因键

    private static string Common(Empire a, Empire b) => a == null || b == null || a == b ? "diplomacy_reason_invalid"
        : !WorldOrderSystem.Sovereign(a) || !WorldOrderSystem.Sovereign(b) ? "statecraft_reason_not_modern"
        : a.CoreKingdom.isInWarWith(b.CoreKingdom) ? "diplomacy_reason_at_war" : null;

    // 升一级：对方好感够才点头
    public static string CanRaise(Empire a, Empire b)
    {
        string reason = Common(a, b);
        if (reason != null) return reason;
        if (!Recognises(a, b)) return "envoy_reason_not_recognised";
        if (!Recognises(b, a)) return "envoy_reason_they_refuse";
        int next = Level(a, b) + 1;
        if (next > Cordial) return "envoy_reason_top";
        return DiplomacyLedger.Opinion(b.CoreKingdom, a.CoreKingdom) < R.accept[next] ? "envoy_reason_cold" : null;
    }

    public static string Raise(Empire a, Empire b)
    {
        string reason = CanRaise(a, b);
        if (reason != null) return reason;
        Set(a, b, Level(a, b) + 1, true);
        return null;
    }

    // 召回大使：盟好、大使降为代办
    public static string CanRecall(Empire a, Empire b) => Common(a, b) ?? (Level(a, b) < Ambassador ? "envoy_reason_no_ambassador" : null);

    public static string Recall(Empire a, Empire b)
    {
        string reason = CanRecall(a, b);
        if (reason != null) return reason;
        Set(a, b, Charge, true);
        return null;
    }

    // 断交：两国的条约一并作废(维和的除外)
    public static string CanSever(Empire a, Empire b) => Common(a, b) ?? (Level(a, b) == Severed ? "diplomacy_reason_already"
        : WorldOrderSystem.SameBloc(a.CoreKingdom, b.CoreKingdom) ? "statecraft_reason_same_bloc" : null);

    public static string Sever(Empire a, Empire b)
    {
        string reason = CanSever(a, b);
        if (reason != null) return reason;
        Set(a, b, Severed, true);
        return null;
    }

    public static string CanRecognise(Empire by, Empire subject) => Common(by, subject) ?? (Recognises(by, subject) ? "envoy_reason_recognised" : null);

    public static string Recognise(Empire by, Empire subject)
    {
        string reason = CanRecognise(by, subject);
        if (reason != null) return reason;
        Admit(by, Pending(subject), subject);
        return null;
    }

    // 撤回承认：只对还在争取承认的政权
    public static string CanWithdraw(Empire by, Empire subject) =>
        Common(by, subject) ?? (Pending(subject) is { } item && item.yes.Contains(by.id) ? null : "envoy_reason_settled");

    public static string Withdraw(Empire by, Empire subject)
    {
        string reason = CanWithdraw(by, subject);
        if (reason != null) return reason;
        Pending(subject).yes.Remove(by.id);
        Set(by, subject, Unopened, true, false);
        ModernDiplomacySystem.Record("envoy_withdraw_history", by, subject, ModernDiplomacySystem.Name(by), ModernDiplomacySystem.Name(subject));
        return null;
    }

    #endregion

    // 定级：记史、断交时作废条约。当局的大使往来、代办升降不上屏幕
    internal static void Set(Empire a, Empire b, int level, bool byPlayer, bool record = true)
    {
        int old = Level(a, b);
        RelationData relation = ModernDiplomacySystem.Relation(a, b, true);
        relation.level = level;
        relation.since = ModernDiplomacySystem.Now;
        relation.by_player = byPlayer;
        if (level <= Unopened) TreatySystem.Void(a, b);
        if (!record || old == level) return;
        string key = level == Severed ? "envoy_severed_history" : level > old ? level == Cordial ? "envoy_cordial_history" : "envoy_raised_history" : "envoy_recalled_history";
        string text = string.Format(LM.Get(key), ModernDiplomacySystem.Name(a), ModernDiplomacySystem.Name(b), LevelName(level));
        // 大国之间的、亲自定的才上屏幕
        if (byPlayer || level is Severed or Cordial && (WorldOrderSystem.IsGreatPower(a) || WorldOrderSystem.IsGreatPower(b))) WorldOrderSystem.Record(text, a, new[] { b });
        else EventRecorder.RecordRoutine(a, text);
    }

    // ───────── 当局 ─────────
    // 一年一级地往双方好感该到的级数走：好感以冷淡的一方为准
    internal static void Drift(Empire a, Empire b, int ours, int theirs)
    {
        RelationData relation = ModernDiplomacySystem.Relation(a, b);
        if (a.CoreKingdom.isInWarWith(b.CoreKingdom))
        {
            // 开战即断交；和约之后从未建交走起
            if (relation is not { level: Unopened }) Set(a, b, Unopened, false, false);
            return;
        }
        if (relation is { by_player: true } && Date.getYearsSince(relation.since) < R.hold_years) return;
        int level = Level(a, b), opinion = Mathf.Min(ours, theirs);
        bool bloc = WorldOrderSystem.SameBloc(a.CoreKingdom, b.CoreKingdom);
        int wanted = level;
        if (!bloc && opinion < R.sever_below && level > Severed && Random.value < R.sever_chance) wanted = level - 1;
        else if (!bloc && opinion < R.recall_below && level > Charge) wanted = Charge;
        else if (level < Cordial && Mutual(a, b) && opinion >= R.accept[level + 1] + 10) wanted = level + 1;
        if (wanted != level) Set(a, b, wanted, false);
    }

    // 新立之国、革命政权争取承认
    internal static void Recognise(List<Empire> states, double now)
    {
        List<long> known = Data.known;
        // 头一回结算(旧档、剧本开局)：现有的国家都算早已立足
        if (known.Count == 0)
        {
            known.AddRange(states.Select(empire => empire.id));
            return;
        }
        foreach (Empire empire in states)
        {
            double overturned = empire.data.constitutional_economy?.post_revolution_since ?? -1d;
            bool revolution = overturned >= 0d && Date.getYearsSince(overturned) < 1;
            bool fresh = !known.Contains(empire.id);
            if (fresh) known.Add(empire.id);
            // 早已有国、只是刚迈进近代的不用争承认
            bool born = fresh && empire.data.created_time >= 0d && Date.getYearsSince(empire.data.created_time) <= 3;
            if (!revolution && !born || Pending(empire) != null) continue;
            var item = new RecognitionData { subject = empire.id, reason = revolution ? Revolution : NewState, since = now };
            // 同阵营的、原来的宗主放手的，当场就认
            foreach (Empire other in states)
                if (other != empire && WorldOrderSystem.SameBloc(other.CoreKingdom, empire.CoreKingdom)) item.yes.Add(other.id);
            Data.recognitions.Add(item);
            ModernDiplomacySystem.Touch();
            EventRecorder.RecordRoutine(empire, string.Format(LM.Get("envoy_pending_" + item.reason + "_history"), ModernDiplomacySystem.Name(empire)));
        }
        known.RemoveAll(id => ModernDiplomacySystem.Living(id) == null);
        foreach (RecognitionData item in Data.recognitions.ToList())
        {
            Empire subject = states.FirstOrDefault(empire => empire.id == item.subject);
            if (subject == null)
            {
                if (ModernDiplomacySystem.Living(item.subject) == null) Data.recognitions.Remove(item);
                continue;
            }
            item.yes.RemoveAll(id => ModernDiplomacySystem.Living(id) == null);
            foreach (Empire other in states)
            {
                if (other == subject || item.yes.Contains(other.id) || other.CoreKingdom.isInWarWith(subject.CoreKingdom)) continue;
                int kin = WorldOrderSystem.IdeologyOpinion(other.CoreKingdom, subject.CoreKingdom);
                // 盟主认了，同阵营的跟着认
                Empire leader = WorldOrderSystem.LeaderOf(WorldOrderSystem.BlocOf(other));
                float chance = kin > 0 ? R.recognise_close : kin < 0 ? R.recognise_far : R.recognise_normal;
                if (leader != null && leader != other) chance += item.yes.Contains(leader.id) ? 0.3f : -0.2f;
                if (Random.value < chance) item.yes.Add(other.id);
            }
            int others = states.Count - 1;
            if (others > 0 && item.yes.Count < others * R.recognition_share && Date.getYearsSince(item.since) < R.recognition_years) continue;
            Data.recognitions.Remove(item);
            subject.AddMandate(R.recognised_mandate);
            ModernDiplomacySystem.Touch();
            WorldOrderSystem.Record(string.Format(LM.Get("envoy_established_history"), ModernDiplomacySystem.Name(subject)), subject);
        }
    }

    private static void Admit(Empire by, RecognitionData item, Empire subject)
    {
        item.yes.Add(by.id);
        ModernDiplomacySystem.Record("envoy_recognised_history", by, subject, ModernDiplomacySystem.Name(by), ModernDiplomacySystem.Name(subject));
    }
}
