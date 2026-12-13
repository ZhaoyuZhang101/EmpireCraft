using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 公会表决(近代外交之四)：会员提案，各国按亲疏投票，几个月后唱票。赞成占投票的三分之二才算通过；五个常任席投了反对的就是否决
// (谴责与代表权不能否决)。六种议案：
//   · 谴责：那国正统跌、会员都冷淡它；  · 制裁：会员与它断绝通商，逐出公会；  · 停火：两国停战，不肯听的受制裁；
//   · 维和：刚停火的两国十年互不侵犯，谁也撕不得；  · 接纳：新会员入会；  · 代表权：把一个常任席换给另一国。
// 会员挨打自动提制裁案，常任席否决多了公会威信扫地(原来的规矩照旧)。每国的票可以亲自定，也可以花钱拉票。数值在 ModernRules.json 的 league 一节
public static partial class WorldOrderSystem
{
    public const int Condemn = 0, Embargo = 1, Ceasefire = 2, Peacekeeping = 3, Admission = 4, Seat = 5, MotionKinds = 6;
    public const int Pending = 0, Passed = 1, Failed = 2, Vetoed = 3;

    private static LeagueRules Rules => ModernRules.Config.league;
    private static List<MotionData> Book => ModernDiplomacySystem.Data.motions;

    public static string MotionName(int kind) => LM.Get("motion_" + kind);
    public static IEnumerable<MotionData> OpenMotions => Book.Where(motion => motion.outcome == Pending);
    public static IEnumerable<MotionData> PastMotions => Book.Where(motion => motion.outcome != Pending).OrderByDescending(motion => motion.ended);

    // 谴责、代表权是程序问题，不能否决
    public static bool CanVeto(int kind) => kind is not (Condemn or Seat);

    // 常任席：成立时国力最强的五国；亡了、退会、受制裁的由国力最强的会员补上
    public static List<Empire> PermanentSeats()
    {
        if (_data.league == null) return new List<Empire>();
        List<long> seats = _data.league.permanent ??= new List<long>();
        seats.RemoveAll(id => Living(id) == null || !_data.league.members.Contains(id));
        if (seats.Count < Rules.seats && seats.Count < _data.league.members.Count)
            foreach (Empire empire in _data.league.members.Select(Living).Where(empire => empire != null && !seats.Contains(empire.id))
                         .OrderByDescending(empire => empire.GetNationalPower()).ToList())
            {
                if (seats.Count >= Rules.seats) break;
                seats.Add(empire.id);
            }
        return seats.Select(Living).ToList();
    }

    #region 提案

    private static Kingdom Core(Empire empire) => empire.CoreKingdom;

    // other：停火、维和是交战的另一方，制裁可空，代表权是让出席位的国
    public static string CanMove(int kind, Empire proposer, Empire target, Empire other = null)
    {
        if (_data.league == null) return "motion_reason_no_league";
        if (proposer == null || target == null || kind < 0 || kind >= MotionKinds) return "diplomacy_reason_invalid";
        if (!IsLeagueMember(proposer)) return "motion_reason_not_member";
        if (Book.Any(motion => motion.outcome == Pending && motion.kind == kind && motion.target == target.id)) return "motion_reason_pending";
        if (!Sovereign(target)) return "statecraft_reason_not_modern";
        switch (kind)
        {
            case Condemn:
                return proposer == target ? "diplomacy_reason_invalid" : null;
            case Embargo:
                return proposer == target ? "diplomacy_reason_invalid" : _data.sanctions.Any(item => OfLeague(item) && item.target_id == target.id) ? "statecraft_reason_sanctioned" : null;
            case Ceasefire:
                return other == null || !Core(target).isInWarWith(Core(other)) ? "diplomacy_reason_not_at_war" : null;
            case Peacekeeping:
                if (other == null || other == target || Core(target).isInWarWith(Core(other))) return "motion_reason_still_fighting";
                double ended = World.world.diplomacy?.getRelation(Core(target), Core(other))?.data?.timestamp_last_war_ended ?? -1d;
                if (ended <= 0d || Date.getYearsSince(ended) > 5) return "motion_reason_no_truce";
                return TreatySystem.Find(target, other, TreatySystem.NonAggression) is { imposed: true } ? "diplomacy_reason_already" : null;
            case Admission:
                return IsLeagueMember(target) ? "diplomacy_reason_already" : EnvoySystem.Pending(target) != null ? "envoy_reason_not_recognised" : null;
            default:
                List<Empire> seats = PermanentSeats();
                return !IsLeagueMember(target) ? "motion_reason_target_not_member" : seats.Contains(target) ? "diplomacy_reason_already"
                    : other == null || !seats.Contains(other) ? "motion_reason_no_seat" : null;
        }
    }

    public static string Move(int kind, Empire proposer, Empire target, Empire other = null)
    {
        string reason = CanMove(kind, proposer, target, other);
        if (reason != null) return reason;
        double now = ModernDiplomacySystem.Now;
        var motion = new MotionData
        {
            id = ModernDiplomacySystem.Data.next_motion_id++, kind = kind, proposer = proposer.id, target = target.id, other = other?.id ?? -1L, since = now,
            due = now + ModernDiplomacySystem.Months(Rules.vote_months), name_proposer = ModernDiplomacySystem.Name(proposer),
            name_target = ModernDiplomacySystem.Name(target), name_other = ModernDiplomacySystem.Name(other)
        };
        Book.Add(motion);
        Poll(motion);
        EventRecorder.RecordRoutine(proposer, string.Format(LM.Get("motion_moved_history"), motion.name_proposer, MotionText(motion)));
        return null;
    }

    // 议案的一句话："制裁某国""某国与某国停火"
    public static string MotionText(MotionData motion) => string.Format(LM.Get("motion_" + motion.kind + "_text"), motion.name_target, motion.name_other);

    #endregion

    #region 投票

    // 一国对这件议案的倾向：过了 lean 赞成，低过 -lean 反对，中间弃权
    public static int Leaning(MotionData motion, Empire member)
    {
        Empire target = Living(motion.target), other = Living(motion.other), proposer = Living(motion.proposer);
        if (target == null || member == null) return 0;
        if (member == proposer) return 100;
        if (member == target) return motion.kind is Admission or Seat ? 100 : motion.kind is Ceasefire or Peacekeeping ? 30 : -100;
        float value = 0f;
        float To(Empire empire) => empire == null || empire == member ? 0f : Mathf.Clamp(DiplomacyLedger.Opinion(Core(member), Core(empire)), -100, 100);
        bool kin = SameBloc(Core(member), Core(target)), rival = ColdWarBetween(Core(member), Core(target)) != null;
        switch (motion.kind)
        {
            case Condemn:
            case Embargo:
                value = -To(target) * 0.6f + To(other) * 0.3f + To(proposer) * 0.2f + (kin ? -60f : 0f) + (rival ? 50f : 0f);
                if (other == member) value += 100f;
                // 做着买卖的舍不得
                if (motion.kind == Embargo && TreatySystem.Find(member, target, TreatySystem.Trade) != null) value -= 25f;
                break;
            case Ceasefire:
            case Peacekeeping:
                value = 30f + To(proposer) * 0.2f;
                // 正占着上风的一方不肯停，它的盟友也护着
                Empire winning = other == null ? null : target.GetNationalPower() >= other.GetNationalPower() ? target : other;
                if (member == winning) value -= 60f;
                else if (member == other) value += 60f;
                else if (winning != null && SameBloc(Core(member), Core(winning))) value -= 45f;
                break;
            case Admission:
                value = 20f + To(target) * 0.5f + (kin ? 40f : 0f) + (rival ? -50f : 0f);
                break;
            case Seat:
                value = (To(target) - To(other)) * 0.5f + (kin ? 35f : 0f) + (rival ? -50f : 0f);
                if (other == member) value -= 100f;
                break;
        }
        return Mathf.RoundToInt(value) + (motion.canvassed.TryGetValue(member.id, out int bought) ? bought : 0);
    }

    // 提案台：以 picked 为题的这一类议案，两边各摆谁。停火找它眼下的对手，维和找刚停战的，代表权是它有席就由本国去争、没席就替它争最疏远的一席
    public static (Empire target, Empire other) Arrange(int kind, Empire proposer, Empire picked)
    {
        if (proposer == null || picked == null) return (picked, null);
        switch (kind)
        {
            case Ceasefire:
                return (picked, Sovereigns().Where(state => state != picked && Core(picked).isInWarWith(Core(state))).OrderByDescending(state => state.GetNationalPower()).FirstOrDefault());
            case Peacekeeping:
                return (picked, Sovereigns().FirstOrDefault(state => state != picked && CanMove(kind, proposer, picked, state) == null));
            case Seat:
                List<Empire> seats = PermanentSeats();
                if (seats.Contains(picked)) return (proposer, picked);
                return (picked, seats.Where(seat => seat != proposer).OrderBy(seat => DiplomacyLedger.Opinion(Core(proposer), Core(seat))).FirstOrDefault());
            default:
                return (picked, null);
        }
    }

    // 还没提的议案，照眼下各国的倾向有几成赞成
    public static float Forecast(int kind, Empire proposer, Empire target, Empire other)
    {
        if (_data.league == null || proposer == null || target == null) return 0f;
        var draft = new MotionData { kind = kind, proposer = proposer.id, target = target.id, other = other?.id ?? -1L };
        Poll(draft);
        return Share(draft);
    }

    // 按眼下的倾向记票；亲自定过的不动
    private static void Poll(MotionData motion)
    {
        if (_data.league == null) return;
        var members = new HashSet<long>(_data.league.members);
        foreach (long gone in motion.votes.Keys.Where(id => !members.Contains(id)).ToList()) motion.votes.Remove(gone);
        foreach (long id in members)
        {
            if (motion.pinned.Contains(id) || Living(id) is not { } member) continue;
            int lean = Leaning(motion, member);
            motion.votes[id] = lean > Rules.lean ? 1 : lean < -Rules.lean ? -1 : 0;
        }
    }

    public static int Count(MotionData motion, int vote) => motion.votes.Count(item => item.Value == vote);

    // 赞成占投票(不算弃权)的几成
    public static float Share(MotionData motion)
    {
        int yes = Count(motion, 1), no = Count(motion, -1);
        return yes + no == 0 ? 0f : yes / (float)(yes + no);
    }

    public static float Majority => Rules.majority;

    public static Empire VetoBy(MotionData motion) => !CanVeto(motion.kind) ? null
        : PermanentSeats().FirstOrDefault(seat => motion.votes.TryGetValue(seat.id, out int vote) && vote < 0);

    // 亲自定一国的票
    public static string Vote(MotionData motion, Empire member, int vote)
    {
        if (motion == null || motion.outcome != Pending) return "motion_reason_closed";
        if (!IsLeagueMember(member)) return "motion_reason_not_member";
        if (!motion.pinned.Contains(member.id)) motion.pinned.Add(member.id);
        motion.votes[member.id] = Mathf.Clamp(vote, -1, 1);
        return null;
    }

    public static int CanvassCost(Empire empire) => ModernRules.Cost(empire, Rules.canvass_cost);

    // 拉票：花钱请还没站过来的里头最接近的一国。toward：1 拉赞成，-1 拉反对
    public static string Canvass(MotionData motion, Empire empire, int toward)
    {
        if (motion == null || motion.outcome != Pending) return "motion_reason_closed";
        if (!IsLeagueMember(empire)) return "motion_reason_not_member";
        int cost = CanvassCost(empire);
        if (empire.CoreKingdom.GetMoney() < cost) return "statecraft_reason_no_money";
        toward = toward >= 0 ? 1 : -1;
        Empire swing = _data.league.members.Select(Living).Where(member => member != null && member != empire && member.id != motion.target && !motion.pinned.Contains(member.id) &&
                                                                           (!motion.votes.TryGetValue(member.id, out int vote) || vote != toward))
            .OrderByDescending(member => Leaning(motion, member) * toward).FirstOrDefault();
        if (swing == null) return "motion_reason_no_swing";
        empire.CoreKingdom.SubMoney(cost, TreasuryCategory.Diplomacy);
        swing.CoreKingdom.AddMoney(cost, TreasuryCategory.Diplomacy);
        motion.canvassed.TryGetValue(swing.id, out int bought);
        motion.canvassed[swing.id] = bought + Rules.canvass * toward;
        Poll(motion);
        return null;
    }

    #endregion

    #region 唱票

    internal static void MonthlyMotions(double now)
    {
        if (Book.Count == 0) return;
        if (_data.league == null)
        {
            Book.RemoveAll(motion => motion.outcome == Pending);
            return;
        }
        foreach (MotionData motion in OpenMotions.ToList())
        {
            if (Living(motion.target) == null || motion.other >= 0 && Living(motion.other) == null || now < motion.since)
            {
                Book.Remove(motion);
                continue;
            }
            if (now < motion.due) continue;
            Poll(motion);
            Conclude(motion, now);
            if (_data.league == null) return;
        }
        foreach (MotionData old in PastMotions.Skip(Rules.history).ToList()) Book.Remove(old);
    }

    private static void Conclude(MotionData motion, double now)
    {
        LeagueData league = _data.league;
        Empire target = Living(motion.target), other = Living(motion.other), proposer = Living(motion.proposer), founder = Living(league.founder_id) ?? proposer;
        motion.ended = now;
        int yes = Count(motion, 1), no = Count(motion, -1);
        Empire veto = VetoBy(motion);
        motion.outcome = Share(motion) < Rules.majority || yes < 2 && league.members.Count > 2 ? Failed : veto != null ? Vetoed : Passed;
        motion.vetoed_by = motion.outcome == Vetoed ? veto.id : -1L;
        Empire[] others = { target, other, proposer };
        if (motion.outcome != Passed)
        {
            Record(string.Format(LM.Get(motion.outcome == Vetoed ? "motion_vetoed_history" : "motion_failed_history"), MotionText(motion), yes, no, ModernDiplomacySystem.Name(veto)),
                founder, others);
            // 兴兵的没人管得住，公会威信扫地；别的议案没过不伤筋骨
            if (motion.kind is Embargo or Ceasefire) Humble(league, founder);
            return;
        }
        Record(string.Format(LM.Get("motion_passed_history"), MotionText(motion), yes, no), founder, others);
        switch (motion.kind)
        {
            case Condemn:
                target.AddMandate(Rules.condemn_mandate);
                foreach (Empire member in league.members.Select(Living).Where(member => member != null && member != target))
                    if (motion.votes.TryGetValue(member.id, out int vote) && vote > 0)
                        ModernDiplomacySystem.Grudge(member, target, Rules.condemn_opinion, 10, "condemned");
                break;
            case Embargo:
                league.resolutions++;
                Sanction(target, Rules.sanction_years, -1, "aggression");
                league.members.Remove(target.id);
                break;
            case Ceasefire:
                if (other == null || !Core(target).isInWarWith(Core(other))) break;
                Empire strong = target.GetNationalPower() >= other.GetNationalPower() ? target : other, weak = strong == target ? other : target;
                if (Random.value < Rules.comply || WarSituation.TooBusyForWar(Core(strong)))
                {
                    league.resolutions++;
                    DiplomacyActions.EndWars(Core(target), Core(other));
                    Record(string.Format(LM.Get("motion_ceasefire_history"), ModernDiplomacySystem.Name(target), ModernDiplomacySystem.Name(other)), target, new[] { other });
                    break;
                }
                // 不听的受制裁
                Sanction(strong, Rules.sanction_years, -1, "defiance");
                league.members.Remove(strong.id);
                Record(string.Format(LM.Get("motion_defied_history"), ModernDiplomacySystem.Name(strong), ModernDiplomacySystem.Name(weak)), strong, new[] { weak });
                break;
            case Peacekeeping:
                league.resolutions++;
                TreatySystem.Impose(target, other, Rules.peace_years);
                break;
            case Admission:
                _data.sanctions.RemoveAll(item => OfLeague(item) && item.target_id == target.id);
                if (!league.members.Contains(target.id)) league.members.Add(target.id);
                break;
            case Seat:
                PermanentSeats();
                int at = other == null ? -1 : league.permanent.IndexOf(other.id);
                if (at >= 0) league.permanent[at] = target.id;
                break;
        }
    }

    // 束手无策一回；屡屡如此就散了
    private static void Humble(LeagueData league, Empire founder)
    {
        league.failures++;
        if (league.failures < LeagueFailuresMax || league.failures <= league.resolutions * 2) return;
        List<Empire> members = league.members.Select(Living).Where(member => member != null).ToList();
        _data.league = null;
        _data.sanctions.RemoveAll(OfLeague);
        Book.RemoveAll(motion => motion.outcome == Pending);
        Record(LM.Get("world_league_dissolved_history"), founder, members);
    }

    #endregion

    // 当局每年提一件案：打了一年多的仗议停火，刚停火的派维和，落到后头的常任席换人
    private static void AgendaYearly(List<Empire> states, List<Empire> greats)
    {
        if (_data.league == null || DiplomacyLaws.Blocked(DiplomacyLaws.Kind.Pact)) return;
        List<Empire> seats = PermanentSeats(), members = states.Where(IsLeagueMember).ToList();
        if (members.Count < 3 || Random.value >= Rules.ai_chance || OpenMotions.Count() >= 4) return;
        foreach (Empire a in members)
            foreach (Empire b in states)
            {
                if (a == b || !Core(a).isInWarWith(Core(b)) || InWorldWar(Core(a))) continue;
                War war = Core(a).getWars().FirstOrDefault(item => item?.data != null && !item.hasEnded() && item.isInWarWith(Core(a), Core(b)));
                if (war == null || war.getAge() < 1.5f || RepublicSystem.IsRevolutionWar(war) || WarlordEraSystem.IsCivilWar(war)) continue;
                Empire weak = a.GetNationalPower() < b.GetNationalPower() ? a : b;
                if (PastMotions.Any(item => item.kind == Ceasefire && (item.target == a.id && item.other == b.id || item.target == b.id && item.other == a.id) && Date.getYearsSince(item.ended) < 3)) continue;
                if (Move(Ceasefire, IsLeagueMember(weak) ? weak : a, a, b) == null) return;
            }
        foreach (Empire a in members)
            foreach (Empire b in members)
                if (a.id < b.id && CanMove(Peacekeeping, a, a, b) == null)
                {
                    Move(Peacekeeping, seats.FirstOrDefault(seat => seat != a && seat != b) ?? a, a, b);
                    return;
                }
        // 常任席早已不是大国，会里又有大国没席位
        Empire faded = seats.FirstOrDefault(seat => !greats.Contains(seat)), risen = greats.FirstOrDefault(great => IsLeagueMember(great) && !seats.Contains(great));
        if (faded != null && risen != null) Move(Seat, risen, risen, faded);
    }
}
