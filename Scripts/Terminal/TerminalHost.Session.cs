using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 朝会(用户 2026-12-10 "君主能做的应该不止这些""要让玩家直观的感受到他能左右朝堂"，参考稿 Tasks/ui-mockups/court-session.png 认可)：
//   · 每季开一回朝会：各派把最急的一件诉求拿到殿上(兵事、和事、清丈……就是各派自己的诉求清单)，另有一派弹劾另一派首领的党争；
//     各派当场表态(本派立场、阶层亲疏、战和倾向，见 CourtIssues.Stance)，至多同时三件；
//   · 君主当场裁决：准(进奏议施行队列，朝中空出来就照奏议的路子施行)、驳、留中、交部议(半年后再上)；
//     裁决立刻落到各派的圣眷、怨望上，再按实力把占比往前推一季(见 FactionStrengthSystem.Pull)，页面上看得见占比、温度怎么动、群臣怎么反应；
//   · 扶与压：对一派首领召见、恩赏、倚重；申饬、罢官、抄家、赐死；另立新党(钦点一人为首领拉出一派)。
//   · 朝局温度：各派怨望(按占比)与失衡合成，权臣坐大时直接落到"权臣当道"一段；只是读数，后果走游戏里已有的罢朝、权臣机制。
// 数值都是我定的(用户没逐条定)，写在下面的常量里。皇帝亲自掌着时才有(王国没有朝堂)；朝会在宫里，裁决与扶压当场办。
// 各文化线的说法与规则不同(多久一回、有没有交议、压的手段、抄没几成，见 CourtCustoms)：文字走 CW，手机页面自带的华夏原文由 words 换掉
public static partial class TerminalHost
{
    internal sealed class CourtSession
    {
        public int Next = int.MinValue;
        public readonly List<SessionIssue> Issues = new();
        public float Temp = -1f, PrevTemp = -1f;
        // 上一回裁决之前各派的占比(派系编号 → 占比)，页面据此画 ▲▼
        public Dictionary<string, int> PrevShares;
        public int VerdictMonth = int.MinValue;
        public string Verdict;
        public readonly List<JObject> Reactions = new();
        public readonly List<string> Log = new();
        // 准了、等朝中空出来施行的诉求：派系编号、诉求、准的月份
        public readonly List<(string faction, string claim, int since)> Queue = new();
        // 召见、倚重：派系编号 + 动作 → 月份
        public readonly Dictionary<string, int> Used = new();
    }

    internal sealed class SessionIssue
    {
        public long Id;
        public string Kind, Proposer, Target, Claim;
        public int DeferTo = int.MinValue;
        public bool Shelved;
    }

    private const int MaxSessionIssues = 3, QueueMonths = 24, VerdictShowMonths = 2, MaxSessionLog = 8;
    private const float ImpeachChance = 0.5f, ImpeachGrievance = 25f;
    private static readonly string[] SessionChoices = { "approve", "reject", "shelve", "refer" };
    private static readonly string[] RaiseActs = { "summon", "reward", "rely" };
    // 压的手段各文化不同(见 CourtCustom.Press)；这里是全部认得的
    private static readonly string[] PressActs = { "rebuke", "dismiss", "seize", "death", "exile" };
    private static readonly Dictionary<string, string> SessionActIcons = new()
    {
        ["summon"] = "g_palace", ["reward"] = "k_treasury", ["rely"] = "i_chief",
        ["rebuke"] = "g_law", ["dismiss"] = "i_office", ["seize"] = "tk_money", ["death"] = "i_dead", ["exile"] = "i_tour"
    };
    private static readonly Dictionary<string, int> ActMonths = new() { ["summon"] = 3, ["rely"] = 12, ["seize"] = 12, ["death"] = 12, ["exile"] = 12 };

    // 朝堂文字按本朝文化(见 CourtCustoms)
    private static string CW(Empire empire, string key) => CourtCustoms.Text(key, empire);

    private static int ActWait(Empire empire, string kind) =>
        kind == "seize" ? CourtCustoms.Of(empire).SeizeMonths : ActMonths.TryGetValue(kind, out int months) ? months : 0;

    private static bool HasAct(Empire empire, string kind) => RaiseActs.Contains(kind) || CourtCustoms.Of(empire).Press.Contains(kind);

    private static bool HasChoice(Empire empire, string choice) => SessionChoices.Contains(choice) && (choice != "refer" || CourtCustoms.HasRefer(empire));

    // 手机页面上自带华夏原文的字(ss_*)：本文化另有说法的发过去换掉
    private static readonly string[] PageWords =
    {
        "rs_session", "ss_temp", "ss_calm", "ss_strife", "ss_minister", "ss_auth", "ss_next", "ss_issues", "ss_none", "ss_queue", "ss_deferred",
        "ss_log", "ss_found", "ss_found_note", "ss_found_pick", "ss_none_found", "ss_shelved", "ss_shelve", "ss_refer", "ss_approve", "ss_reject",
        "ss_c_approve", "ss_c_reject", "ss_c_shelve", "ss_c_refer", "ss_favor", "ss_grievance", "ss_hall", "ss_court", "ss_after", "ss_sent", "ss_school"
    };

    private static JObject PageWordsOf(Empire empire)
    {
        var words = new JObject();
        foreach (string word in PageWords)
            if (CourtCustoms.Variant("terminal_" + word, empire) is string text) words[word] = text;
        return words;
    }

    // ───────── 每秒：开朝会、施行准了的诉求 ─────────
    private static void RunSession(Seat seat)
    {
        Empire empire = OwnEmpire(seat);
        if (empire?.data == null || !CourtSystem.Applies(empire)) return;
        CourtSession session = seat.Session ??= new CourtSession();
        int now = MonthNow();
        RunQueue(seat, empire, session, now);
        session.Issues.RemoveAll(issue => !IssueValid(empire, issue));
        if (session.Temp < 0f) session.Temp = Temperature(empire);
        if (session.Next != int.MinValue && now < session.Next) return;
        bool first = session.Next == int.MinValue;
        session.Next = now + CourtCustoms.Of(empire).SessionMonths;
        int added = OpenSession(empire, session);
        if (!first && added > 0) Notify(seat, string.Format(CW(empire, "terminal_session_open"), added), "court");
    }

    private static int OpenSession(Empire empire, CourtSession session)
    {
        int added = 0;
        int now = MonthNow();
        var busy = new HashSet<string>(session.Issues.Select(issue => issue.Proposer));
        List<FixedFaction> factions = CourtSystem.Factions(empire).Where(faction => !faction.Ban).ToList();
        if (factions.Count == 0) return 0;
        ClaimAgendaContext context = ClaimAgendaSystem.BuildContext(empire);
        var picks = new List<(FixedFaction faction, TemporaryFaction claim, float urgency)>();
        foreach (FixedFaction faction in factions)
        {
            if (busy.Contains(faction.GetID())) continue;
            TemporaryFaction best = null;
            float bestUrgency = 0f;
            foreach (TemporaryFaction claim in faction.TemporaryFactions ?? new List<TemporaryFaction>())
            {
                if (claim == null || !Proposable(empire, faction, claim)) continue;
                float urgency = ClaimAgendaSystem.Evaluate(context, faction, claim)?.Urgency ?? 0f;
                if (urgency > bestUrgency)
                {
                    best = claim;
                    bestUrgency = urgency;
                }
            }
            if (best != null) picks.Add((faction, best, bestUrgency * (0.6f + Convert.ToSingle(faction.CentralRatio) / 100f)));
        }
        int room = MaxSessionIssues - session.Issues.Count(issue => issue.DeferTo <= now);
        // 党争：怨望最深的一派弹劾占比最大、首领在中枢任官的另一派
        if (room > 0 && factions.Count >= 3 && !session.Issues.Any(issue => issue.Kind == "impeach") && UnityEngine.Random.value < ImpeachChance)
        {
            FixedFaction accuser = factions.OrderByDescending(faction => CourtSystem.FactionState(empire, faction).grievance).First();
            string ally = CourtSystem.FactionState(empire, accuser).ally;
            FixedFaction accused = factions.Where(faction => faction != accuser && faction.GetID() != ally &&
                                                             CourtActions.LeaderOffices(empire, faction).Count > 0)
                .OrderByDescending(faction => faction.CentralRatio).FirstOrDefault();
            if (accused != null && CourtSystem.FactionState(empire, accuser).grievance >= ImpeachGrievance && !busy.Contains(accuser.GetID()))
            {
                session.Issues.Add(new SessionIssue { Id = ++_seq, Kind = "impeach", Proposer = accuser.GetID(), Target = accused.GetID() });
                busy.Add(accuser.GetID());
                room--;
                added++;
            }
        }
        foreach ((FixedFaction faction, TemporaryFaction claim, float _) in picks.OrderByDescending(pick => pick.urgency))
        {
            if (room <= 0) break;
            if (busy.Contains(faction.GetID())) continue;
            if (session.Issues.Any(issue => issue.Claim == claim.type.ToString())) continue;
            session.Issues.Add(new SessionIssue { Id = ++_seq, Kind = "claim", Proposer = faction.GetID(), Claim = claim.type.ToString() });
            busy.Add(faction.GetID());
            room--;
            added++;
        }
        return added;
    }

    // 递得上殿：朝中眼下有别的奏议、别的诉求正在施行都不碍事(准了就排队)
    private static bool Proposable(Empire empire, FixedFaction faction, TemporaryFaction claim)
    {
        // 驳回过的诉求冷着(同殿上驳回奏议)
        if (CourtSystem.FactionState(empire, faction).cooldowns.TryGetValue(claim.type.ToString(), out double until) &&
            until > World.world.getCurWorldTime()) return false;
        string blocked = ClaimTargetRules.Preview(() => CourtSystem.CannotGodPropose(empire, faction, claim));
        if (blocked == null) return true;
        if (blocked != "court_god_propose_busy" && blocked != "court_god_propose_running") return false;
        // 被"朝中正忙"挡在前头的那几项(直接办的、条件、目标、经费)补查一遍：准了得真办得成
        return !CourtIssues.IsDirectAction(claim.type) && ClaimTargetRules.Preview(() => claim.CheckCondition() && claim.CheckTarget() && claim.CanAffordBudget());
    }

    private static bool IssueValid(Empire empire, SessionIssue issue)
    {
        FixedFaction proposer = CourtSystem.FindFaction(empire, issue.Proposer);
        if (proposer == null || proposer.Ban) return false;
        if (issue.Kind == "impeach")
        {
            FixedFaction target = CourtSystem.FindFaction(empire, issue.Target);
            return target != null && CourtActions.LeaderOffices(empire, target).Count > 0;
        }
        TemporaryFaction claim = ClaimOf(proposer, issue.Claim);
        return claim != null && Proposable(empire, proposer, claim);
    }

    private static TemporaryFaction ClaimOf(FixedFaction faction, string type) =>
        faction?.TemporaryFactions?.FirstOrDefault(claim => claim != null && claim.type.ToString() == type);

    // 准了的诉求：朝中没有奏议、没有正在施行的诉求时，照奏议的路子递上去当场准奏施行(神力上奏 + 神力准奏，见 CourtSystem.GodPropose)
    private static void RunQueue(Seat seat, Empire empire, CourtSession session, int now)
    {
        if (session.Queue.Count == 0) return;
        (string factionId, string type, int since) = session.Queue[0];
        FixedFaction faction = CourtSystem.FindFaction(empire, factionId);
        TemporaryFaction claim = ClaimOf(faction, type);
        string name = TerminalIntel.Strip(CourtSystem.IssueName(type, empire));
        if (claim == null || now - since > QueueMonths)
        {
            session.Queue.RemoveAt(0);
            Notify(seat, string.Format(CW(empire, "terminal_session_queue_drop"), name), "court");
            return;
        }
        if (CourtSystem.State(empire)?.memorial != null || empire.RunningTemporaryFaction?.IsStarted() == true) return;
        session.Queue.RemoveAt(0);
        string blocked = ClaimTargetRules.Preview(() => CourtSystem.CannotGodPropose(empire, faction, claim));
        if (blocked == null && CourtSystem.GodPropose(empire, faction, claim) && CourtSystem.GodDecide(empire, "approve"))
            Notify(seat, string.Format(CW(empire, "terminal_session_enacted"), name), "court");
        else Notify(seat, string.Format(CW(empire, "terminal_session_queue_drop"), name), "court");
    }

    // ───────── 朝局温度：0~33 君臣相得 / 33~66 党争 / 66~100 权臣当道 ─────────
    private static float Temperature(Empire empire)
    {
        List<FixedFaction> factions = CourtSystem.Factions(empire);
        float total = 0f, grievance = 0f;
        foreach (FixedFaction faction in factions)
        {
            float share = Mathf.Max(0f, Convert.ToSingle(faction.CentralRatio));
            total += share;
            grievance += share * CourtSystem.FactionState(empire, faction).grievance;
        }
        float strife = total > 0f ? grievance / total : 0f;
        float imbalance = FactionBalanceSystem.Imbalance(empire);
        float temp = Mathf.Clamp(0.6f * strife + 0.4f * imbalance, 0f, 100f) * 0.66f;
        PersonView minister = CourtSystem.MinisterPerson(empire);
        if (minister.Alive) temp = Mathf.Max(temp, 66f + 0.34f * Mathf.Clamp(Convert.ToSingle(empire.data.powerful_minister_progress), 0f, 100f));
        return Mathf.Round(temp);
    }

    private static string TempZone(float temp) => temp >= 66f ? "minister" : temp >= 33f ? "strife" : "calm";

    // ───────── 给手机的朝会 ─────────
    private static JObject SessionJson(Seat seat)
    {
        Empire empire = OwnEmpire(seat);
        if (empire?.data == null || !CourtSystem.Applies(empire) || seat.Session == null) return null;
        CourtSession session = seat.Session;
        int now = MonthNow();
        List<FixedFaction> factions = CourtSystem.Factions(empire).OrderByDescending(faction => faction.CentralRatio).ToList();
        if (factions.Count == 0) return null;
        float temp = Temperature(empire);
        session.Temp = temp;
        var list = new JArray();
        for (int index = 0; index < factions.Count; index++)
        {
            FixedFaction faction = factions[index];
            CourtFactionState data = CourtSystem.FactionState(empire, faction);
            PersonView leader = faction.GetLeaderPerson();
            string id = faction.GetID();
            int share = Mathf.RoundToInt(Convert.ToSingle(faction.CentralRatio));
            var row = new JObject
            {
                ["id"] = id, ["name"] = TerminalIntel.Strip(faction.Name ?? ""), ["ideo"] = IdeologyIcon(empire, faction),
                ["color"] = FactionColors[index % FactionColors.Length], ["share"] = share,
                ["favor"] = Mathf.RoundToInt(data.favor), ["grievance"] = Mathf.RoundToInt(data.grievance),
                ["lean"] = Mathf.RoundToInt(FactionStanceSystem.Lean(faction))
            };
            if (session.PrevShares != null && now - session.VerdictMonth <= VerdictShowMonths && session.PrevShares.TryGetValue(id, out int before))
                row["prev"] = before;
            if (leader.Alive)
            {
                row["leader"] = leader.Name;
                row["pid"] = Pid(leader);
                row["look"] = Look(leader, empire.CoreKingdom);
                OfficeObject office = CourtActions.LeaderOffices(empire, faction).FirstOrDefault();
                if (office != null) row["office"] = TerminalIntel.Strip(office.GetName() ?? "");
                row["renown"] = Mathf.RoundToInt(leader.Renown);
                row["acts"] = SessionActs(seat, empire, faction, session, now);
            }
            list.Add(row);
        }
        FixedFaction angry = factions.OrderByDescending(faction => CourtSystem.FactionState(empire, faction).grievance).First();
        var issues = new JArray();
        foreach (SessionIssue issue in session.Issues.Where(issue => issue.DeferTo <= now))
        {
            JObject json = IssueJson(empire, issue, factions);
            if (json != null) issues.Add(json);
        }
        var result = new JObject
        {
            ["temp"] = temp, ["prevTemp"] = session.PrevTemp >= 0f && now - session.VerdictMonth <= VerdictShowMonths ? session.PrevTemp : -1f,
            ["zone"] = TempZone(temp), ["authority"] = Authority(empire.CoreKingdom),
            ["angry"] = new JObject
            {
                ["name"] = TerminalIntel.Strip(angry.Name ?? ""), ["ideo"] = IdeologyIcon(empire, angry),
                ["v"] = Mathf.RoundToInt(CourtSystem.FactionState(empire, angry).grievance)
            },
            ["next"] = Math.Max(0, session.Next - now), ["factions"] = list, ["issues"] = issues,
            ["deferred"] = session.Issues.Count(issue => issue.DeferTo > now), ["queue"] = session.Queue.Count,
            ["log"] = new JArray(session.Log.Cast<object>().ToArray()),
            ["choices"] = new JArray(SessionChoices.Where(choice => HasChoice(empire, choice)).Cast<object>().ToArray()),
            ["words"] = PageWordsOf(empire)
        };
        if (session.Verdict != null && now - session.VerdictMonth <= VerdictShowMonths)
            result["verdict"] = new JObject { ["text"] = session.Verdict, ["reactions"] = new JArray(session.Reactions.Cast<object>().ToArray()) };
        if (CliqueSystem.Applies(empire)) result["found"] = FoundCandidates(empire);
        return result;
    }

    private static JObject IssueJson(Empire empire, SessionIssue issue, List<FixedFaction> factions)
    {
        FixedFaction proposer = CourtSystem.FindFaction(empire, issue.Proposer);
        if (proposer == null) return null;
        TemporaryFaction claim = issue.Kind == "claim" ? ClaimOf(proposer, issue.Claim) : null;
        FixedFaction target = issue.Kind == "impeach" ? CourtSystem.FindFaction(empire, issue.Target) : null;
        if (claim == null && target == null) return null;
        PersonView leader = proposer.GetLeaderPerson();
        PersonView accused = target?.GetLeaderPerson() ?? default;
        string title = claim != null ? TerminalIntel.Strip(CourtSystem.IssueName(claim.type, empire))
            : string.Format(CW(empire, "terminal_session_impeach_title"), accused.Alive ? accused.Name : TerminalIntel.Strip(target.Name ?? ""));
        var stances = new JArray();
        float yes = 0f, wait = 0f, no = 0f;
        foreach (FixedFaction faction in factions)
        {
            (int stance, string reason) = StanceOf(empire, issue, faction, proposer, target, claim);
            float share = Mathf.Max(0f, Convert.ToSingle(faction.CentralRatio));
            if (stance > 0) yes += share;
            else if (stance < 0) no += share;
            else wait += share;
            stances.Add(new JObject
            {
                ["id"] = faction.GetID(), ["name"] = TerminalIntel.Strip(faction.Name ?? ""), ["ideo"] = IdeologyIcon(empire, faction),
                ["stance"] = stance, ["share"] = Mathf.RoundToInt(share), ["reason"] = reason
            });
        }
        var predict = new JArray();
        foreach (string choice in SessionChoices.Where(choice => HasChoice(empire, choice))) predict.Add(new JObject { ["choice"] = choice, ["text"] = Predict(empire, issue, proposer, target, factions, choice) });
        return new JObject
        {
            ["id"] = issue.Id, ["kind"] = issue.Kind, ["title"] = title, ["icon"] = claim != null ? ClaimIcon(claim.type) : "i_purge",
            ["proposer"] = TerminalIntel.Strip(proposer.Name ?? ""), ["ideo"] = IdeologyIcon(empire, proposer),
            ["leader"] = leader.Alive ? leader.Name : null, ["shelved"] = issue.Shelved,
            ["note"] = claim != null ? string.Format(CW(empire, "terminal_session_claim_note"), leader.Alive ? leader.Name : TerminalIntel.Strip(proposer.Name ?? ""), title)
                : string.Format(CW(empire, "terminal_session_impeach_note"), TerminalIntel.Strip(proposer.Name ?? ""), TerminalIntel.Strip(target.Name ?? "")),
            ["yes"] = Mathf.RoundToInt(yes), ["wait"] = Mathf.RoundToInt(wait), ["no"] = Mathf.RoundToInt(no),
            ["stances"] = stances, ["predict"] = predict
        };
    }

    private static (float yes, float no) Tally(Empire empire, SessionIssue issue, List<FixedFaction> factions, FixedFaction proposer,
        FixedFaction target, TemporaryFaction claim)
    {
        float yes = 0f, no = 0f;
        foreach (FixedFaction faction in factions)
        {
            int stance = StanceOf(empire, issue, faction, proposer, target, claim).stance;
            float share = Mathf.Max(0f, Convert.ToSingle(faction.CentralRatio));
            if (stance > 0) yes += share;
            else if (stance < 0) no += share;
        }
        return (yes, no);
    }

    private static (int stance, string reason) StanceOf(Empire empire, SessionIssue issue, FixedFaction faction, FixedFaction proposer,
        FixedFaction target, TemporaryFaction claim)
    {
        if (faction == proposer) return (1, CW(empire, "terminal_session_own"));
        if (claim != null)
        {
            int level = CourtIssues.StanceLevel(faction, claim);
            var parts = CourtIssues.Explain(faction, claim);
            string reason = null;
            if (parts != null && parts.Count > 0)
            {
                var top = parts.OrderByDescending(part => Mathf.Abs(part.value)).First();
                reason = SafeFormat(top.key, top.arg) + " " + (top.value >= 0f ? "+" : "") + Mathf.RoundToInt(top.value);
            }
            return (level, reason ?? "");
        }
        string ally = CourtSystem.FactionState(empire, faction).ally;
        if (faction == target) return (-1, CW(empire, "terminal_session_accused"));
        if (ally == target.GetID()) return (-1, CW(empire, "terminal_session_ally_of_accused"));
        if (ally == proposer.GetID()) return (1, CW(empire, "terminal_session_ally_of_accuser"));
        float grievance = CourtSystem.FactionState(empire, faction).grievance;
        return grievance >= 50f ? (1, CW(empire, "terminal_session_discontent")) : (0, CW(empire, "terminal_session_watch"));
    }

    private static string SafeFormat(string key, string arg)
    {
        string text = LM.Has(key) ? LM.Get(key) : key;
        try
        {
            return TerminalIntel.Strip(string.Format(text, string.IsNullOrEmpty(arg) ? "" : LM.Has(arg) ? LM.Get(arg) : arg));
        }
        catch (FormatException)
        {
            return TerminalIntel.Strip(text);
        }
    }

    // 各裁决的后果预估(同 Verdict 里真记的数)
    private static string Predict(Empire empire, SessionIssue issue, FixedFaction proposer, FixedFaction target, List<FixedFaction> factions,
        string choice)
    {
        string text = PredictText(empire, issue, proposer, target, factions, choice);
        if (CourtCustoms.Of(empire).Overrule > 1f && choice is "approve" or "reject")
        {
            (float yes, float no) = Tally(empire, issue, factions, proposer, target, issue.Kind == "claim" ? ClaimOf(proposer, issue.Claim) : null);
            if (choice == "reject" && yes > no || choice == "approve" && no > yes) text += " · " + CW(empire, "terminal_session_p_overrule");
        }
        return text;
    }

    private static string PredictText(Empire empire, SessionIssue issue, FixedFaction proposer, FixedFaction target, List<FixedFaction> factions,
        string choice)
    {
        string p = TerminalIntel.Strip(proposer.Name ?? "");
        FixedFaction opponent = StrongestOpponent(empire, issue, proposer, target, factions);
        string o = opponent == null ? null : TerminalIntel.Strip(opponent.Name ?? "");
        if (issue.Kind == "impeach")
        {
            string t = TerminalIntel.Strip(target.Name ?? "");
            return choice switch
            {
                "approve" => string.Format(CW(empire, "terminal_session_p_impeach_yes"), p, t),
                "reject" => string.Format(CW(empire, "terminal_session_p_impeach_no"), p, t),
                "shelve" => string.Format(CW(empire, "terminal_session_p_shelve"), p, t),
                _ => CW(empire, "terminal_session_p_refer")
            };
        }
        return choice switch
        {
            "approve" => o == null ? string.Format(CW(empire, "terminal_session_p_yes_alone"), p) : string.Format(CW(empire, "terminal_session_p_yes"), p, o),
            "reject" => o == null ? string.Format(CW(empire, "terminal_session_p_no_alone"), p) : string.Format(CW(empire, "terminal_session_p_no"), p, o),
            "shelve" => o == null ? string.Format(CW(empire, "terminal_session_p_shelve_alone"), p) : string.Format(CW(empire, "terminal_session_p_shelve"), p, o),
            _ => CW(empire, "terminal_session_p_refer")
        };
    }

    private static FixedFaction StrongestOpponent(Empire empire, SessionIssue issue, FixedFaction proposer, FixedFaction target,
        List<FixedFaction> factions)
    {
        if (issue.Kind == "impeach") return target;
        TemporaryFaction claim = ClaimOf(proposer, issue.Claim);
        if (claim == null) return null;
        return factions.Where(faction => faction != proposer && CourtIssues.StanceLevel(faction, claim) < 0)
            .OrderByDescending(faction => faction.CentralRatio).FirstOrDefault();
    }

    private static JArray SessionActs(Seat seat, Empire empire, FixedFaction faction, CourtSession session, int now)
    {
        var acts = new JArray();
        string id = faction.GetID();
        foreach (string kind in RaiseActs.Concat(CourtCustoms.Of(empire).Press))
        {
            string off = ActBlocked(empire, faction, session, kind, now);
            acts.Add(new JObject
            {
                ["kind"] = kind, ["label"] = CW(empire, "terminal_session_act_" + kind), ["icon"] = SessionActIcons[kind],
                ["raise"] = RaiseActs.Contains(kind), ["cost"] = ActCost(empire, faction, kind), ["off"] = off,
                ["effect"] = CW(empire, "terminal_session_fx_" + kind)
            });
        }
        return acts;
    }

    private static string ActCost(Empire empire, FixedFaction faction, string kind) => kind switch
    {
        "reward" => string.Format(CW(empire, "court_act_cost"), CourtActions.RewardCost(empire)),
        "seize" => string.Format(CW(empire, "terminal_session_cost_seize"), (long)(Math.Max(0L, faction.GetLeaderPerson().Money) * CourtCustoms.Of(empire).SeizeShare)),
        _ => CW(empire, "terminal_session_cost_" + kind)
    };

    private static string ActBlocked(Empire empire, FixedFaction faction, CourtSession session, string kind, int now)
    {
        string id = faction.GetID();
        PersonView leader = faction.GetLeaderPerson();
        if (!leader.Alive) return CW(empire, "terminal_session_no_leader");
        int months = ActWait(empire, kind);
        if (months > 0 && session.Used.TryGetValue(id + ":" + kind, out int at) && now - at < months)
            return string.Format(CW(empire, "court_act_wait"), months - (now - at));
        if (kind is "reward" or "rebuke" or "dismiss")
        {
            int wait = CourtActions.Wait(empire, id, kind);
            if (wait > 0) return string.Format(CW(empire, "court_act_wait"), wait);
        }
        if (kind == "dismiss" && CourtActions.LeaderOffices(empire, faction).Count == 0) return CW(empire, "court_act_no_office");
        if (kind == "death" && leader.Id == empire.EmperorPerson.Id) return CW(empire, "terminal_session_no_leader");
        return null;
    }

    // 另立新党的人选：朝中有名望、还没领一派的人(各带他本人所宗的学说)
    private static JArray FoundCandidates(Empire empire)
    {
        var leaders = new HashSet<long>(CourtSystem.Factions(empire).Select(faction => faction.GetLeaderPerson()).Where(person => person.Alive)
            .Select(person => person.Id));
        var list = new JArray();
        foreach (PersonView person in CliqueSystem.Courtiers(empire).Where(person => person.Alive && !leaders.Contains(person.Id))
                     .OrderByDescending(person => person.Renown).Take(8))
        {
            PartyIdeology ideology = CliqueSystem.StanceOf(empire, person);
            list.Add(new JObject
            {
                ["pid"] = Pid(person), ["name"] = person.Name, ["look"] = Look(person, empire.CoreKingdom), ["renown"] = Mathf.RoundToInt(person.Renown),
                ["school"] = CultureDoctrines.Name(ideology, CliqueSystem.CultureOf(empire)), ["ideo"] = IdeologyFile(empire, ideology)
            });
        }
        return list;
    }

    // 派系的理念圆徽(GameResources/ui/icons/actor_traits/ideology_*.png，有本文化的变体就用变体)，网页从 /ideo/ 取
    private static string IdeologyIcon(Empire empire, FixedFaction faction) => IdeologyFile(empire, faction.Ideology);

    private static readonly Dictionary<string, bool> IdeologyFiles = new();

    private static string IdeologyFile(Empire empire, PartyIdeology ideology)
    {
        string set = CliqueSystem.SetOf(empire);
        string name = "ideology_" + ideology;
        if (!string.IsNullOrEmpty(set) && set != "huaxia" && IdeologyExists(name + "_" + set)) return name + "_" + set;
        return IdeologyExists(name) ? name : null;
    }

    private static bool IdeologyExists(string name)
    {
        lock (IdeologyFiles)
        {
            if (IdeologyFiles.TryGetValue(name, out bool known)) return known;
            bool exists = File.Exists(IdeologyPath(name));
            IdeologyFiles[name] = exists;
            return exists;
        }
    }

    private static string IdeologyPath(string name) =>
        Path.Combine(ModClass._declare.FolderPath, "GameResources", "ui", "icons", "actor_traits", name + ".png");

    private static bool IdeologyAsset(string path, out string file)
    {
        file = null;
        if (!path.StartsWith("/ideo/", StringComparison.Ordinal) || !path.EndsWith(".png", StringComparison.Ordinal)) return false;
        string name = path.Substring(6, path.Length - 10);
        if (name.Length is 0 or > 60 || !name.StartsWith("ideology_", StringComparison.Ordinal)) return false;
        foreach (char ch in name)
            if (!char.IsLetterOrDigit(ch) && ch != '_') return false;
        file = IdeologyPath(name);
        return File.Exists(file);
    }

    // 手机页面照游戏里新版外壳的图标(Tools/IconForge/shell_forge.py 导出的那一套)：/shell/<名>.png
    private static bool ShellAsset(string path, out string file)
    {
        file = null;
        if (!path.StartsWith("/shell/", StringComparison.Ordinal) || !path.EndsWith(".png", StringComparison.Ordinal)) return false;
        string name = path.Substring(7, path.Length - 11);
        if (name.Length is 0 or > 40) return false;
        foreach (char ch in name)
            if (!char.IsLetterOrDigit(ch) && ch != '_') return false;
        // 兵牌的大图也从这里给(开盘时手机上的兵牌照它拼)
        file = name == "seal_sheet" ? Path.Combine(ModClass._declare.FolderPath, "GameResources", "ui", "icons", "corps", name + ".png")
            : Path.Combine(ModClass._declare.FolderPath, "GameResources", "ui", "shell", name + ".png");
        return File.Exists(file);
    }

    private static string ClaimIcon(TemporaryFactionType type) => FactionStanceSystem.Kind(type) switch
    {
        1 => "d_declare",
        -1 => "d_peace",
        _ => "k_treasury"
    };

    // ───────── 命令(当场办) ─────────
    private static bool SessionDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null) return false;
        bool issue = id.StartsWith("session:", StringComparison.Ordinal), act = id.StartsWith("sact:", StringComparison.Ordinal), found = id == "sfound";
        if (!issue && !act && !found) return false;
        Empire empire = OwnEmpire(seat);
        if (empire == null || seat.Session == null || !CourtSystem.Applies(empire)) return true;
        if (issue) Verdict(seat, empire, id.Substring(8), choice);
        else if (act) LeaderAct(seat, empire, id.Substring(5), choice);
        else Found(seat, empire, target);
        return true;
    }

    private static void Snapshot(Empire empire, CourtSession session)
    {
        session.PrevShares = CourtSystem.Factions(empire).ToDictionary(faction => faction.GetID(), faction => Mathf.RoundToInt(Convert.ToSingle(faction.CentralRatio)));
        session.PrevTemp = Temperature(empire);
        session.VerdictMonth = MonthNow();
        session.Reactions.Clear();
    }

    // 裁决之后按实力推一季的占比(圣眷变了，应得的占比跟着变)
    private static void Settle(Empire empire, CourtSession session, string verdict)
    {
        List<FixedFaction> factions = CourtSystem.Factions(empire);
        if (FactionStrengthSystem.Applies(empire)) FactionStrengthSystem.Pull(empire.CoreKingdom, empire, factions, 0.25f);
        session.Verdict = verdict;
        session.Temp = Temperature(empire);
        session.Log.Insert(0, verdict);
        if (session.Log.Count > MaxSessionLog) session.Log.RemoveRange(MaxSessionLog, session.Log.Count - MaxSessionLog);
    }

    private static void React(Empire empire, CourtSession session, FixedFaction faction, string key, string effect, string tone)
    {
        if (faction == null) return;
        PersonView leader = faction.GetLeaderPerson();
        session.Reactions.Add(new JObject
        {
            ["name"] = leader.Alive ? leader.Name : TerminalIntel.Strip(faction.Name ?? ""), ["ideo"] = IdeologyIcon(empire, faction),
            ["look"] = leader.Alive ? Look(leader, empire.CoreKingdom) : null,
            ["text"] = CW(empire, key), ["effect"] = effect, ["tone"] = tone
        });
    }

    private static string Change(Empire empire, FixedFaction faction, string field, float delta)
    {
        CourtFactionState data = CourtSystem.FactionState(empire, faction);
        float before = field == "favor" ? data.favor : data.grievance;
        CourtSystem.AdjustFaction(empire, faction, field, delta);
        float after = field == "favor" ? data.favor : data.grievance;
        return string.Format(CW(empire, "terminal_session_change_" + field), TerminalIntel.Strip(faction.Name ?? ""), Mathf.RoundToInt(before), Mathf.RoundToInt(after));
    }

    private static void Verdict(Seat seat, Empire empire, string issueId, string choice)
    {
        CourtSession session = seat.Session;
        SessionIssue issue = session.Issues.FirstOrDefault(found => found.Id.ToString() == issueId);
        if (issue == null || !HasChoice(empire, choice) || !IssueValid(empire, issue)) return;
        FixedFaction proposer = CourtSystem.FindFaction(empire, issue.Proposer);
        FixedFaction target = issue.Kind == "impeach" ? CourtSystem.FindFaction(empire, issue.Target) : null;
        List<FixedFaction> factions = CourtSystem.Factions(empire);
        FixedFaction opponent = StrongestOpponent(empire, issue, proposer, target, factions);
        TemporaryFaction claim = issue.Kind == "claim" ? ClaimOf(proposer, issue.Claim) : null;
        string title = claim != null ? TerminalIntel.Strip(CourtSystem.IssueName(claim.type, empire))
            : string.Format(CW(empire, "terminal_session_impeach_title"), target.GetLeaderPerson().Alive ? target.GetLeaderPerson().Name : TerminalIntel.Strip(target.Name ?? ""));
        if (choice == "refer")
        {
            issue.DeferTo = MonthNow() + CourtCustoms.Of(empire).ReferMonths;
            Notify(seat, string.Format(CW(empire, "terminal_session_v_refer"), title), "court");
            return;
        }
        Snapshot(empire, session);
        // 拂逆殿上多数：驳了多数赞成的、准了多数反对的，落下的怨望按本文化加倍(忽里勒台)
        (float yes, float no) = Tally(empire, issue, factions, proposer, target, claim);
        float overrule = CourtCustoms.Of(empire).Overrule;
        float against = choice == "reject" && yes > no || choice == "approve" && no > yes ? overrule : 1f;
        switch (choice)
        {
            case "approve" when issue.Kind == "impeach":
            {
                string failed = CourtActions.DismissLeader(empire, target);
                if (failed != null)
                {
                    Notify(seat, CW(empire, failed), "court");
                    return;
                }
                React(empire, session, proposer, "terminal_session_r_win", Change(empire, proposer, "favor", 6f), "g");
                React(empire, session, target, "terminal_session_r_fall", Change(empire, target, "grievance", 0f), "b");
                break;
            }
            case "approve":
                session.Queue.Add((issue.Proposer, issue.Claim, MonthNow()));
                React(empire, session, proposer, "terminal_session_r_thank", Change(empire, proposer, "favor", 8f), "g");
                foreach (FixedFaction faction in factions.Where(faction => faction != proposer && CourtIssues.StanceLevel(faction, claim) > 0))
                    CourtSystem.AdjustFaction(empire, faction, "favor", 3f);
                foreach (FixedFaction faction in factions.Where(faction => faction != proposer && CourtIssues.StanceLevel(faction, claim) < 0))
                {
                    string change = Change(empire, faction, "grievance", 6f * against);
                    if (faction == opponent) React(empire, session, faction, "terminal_session_r_sulk", change, "b");
                }
                break;
            case "reject":
                React(empire, session, proposer, "terminal_session_r_rebuffed", Change(empire, proposer, "grievance", (issue.Kind == "impeach" ? 8f : 10f) * against), "b");
                if (against > 1f)
                    foreach (FixedFaction faction in factions.Where(faction => faction != proposer && StanceOf(empire, issue, faction, proposer, target, claim).stance > 0))
                        CourtSystem.AdjustFaction(empire, faction, "grievance", 3f);
                CourtSystem.AdjustFaction(empire, proposer, "favor", -3f);
                if (opponent != null) React(empire, session, opponent, "terminal_session_r_relief", Change(empire, opponent, "favor", issue.Kind == "impeach" ? 4f : 5f), "g");
                if (claim != null) CourtSystem.FactionState(empire, proposer).cooldowns[issue.Claim] = World.world.getCurWorldTime() + 12 * 5d;
                break;
            default:
                issue.Shelved = true;
                React(empire, session, proposer, "terminal_session_r_wait", Change(empire, proposer, "grievance", 3f), "b");
                if (opponent != null) CourtSystem.AdjustFaction(empire, opponent, "grievance", 3f);
                break;
        }
        if (choice != "shelve") session.Issues.Remove(issue);
        else issue.DeferTo = session.Next;
        // 门户之见：反对一方里有人与别派暗通款曲(怨望深的一派与另一派结盟)，记一句反应
        FixedFaction plotter = factions.Where(faction => faction != proposer && faction != opponent && faction != target &&
                                                         CourtSystem.FactionState(empire, faction).grievance >= 30f)
            .OrderByDescending(faction => CourtSystem.FactionState(empire, faction).grievance).FirstOrDefault();
        if (plotter != null && opponent != null && choice == "approve" && string.IsNullOrEmpty(CourtSystem.FactionState(empire, plotter).ally))
            React(empire, session, plotter, "terminal_session_r_plot", string.Format(CW(empire, "terminal_session_plot_with"), TerminalIntel.Strip(opponent.Name ?? "")), "a");
        string verdict = string.Format(CW(empire, "terminal_session_v_" + choice), title);
        Settle(empire, session, verdict);
        Notify(seat, verdict, "court");
    }

    private static void LeaderAct(Seat seat, Empire empire, string factionId, string kind)
    {
        CourtSession session = seat.Session;
        FixedFaction faction = CourtSystem.FindFaction(empire, factionId);
        if (faction == null || !HasAct(empire, kind)) return;
        int now = MonthNow();
        string off = ActBlocked(empire, faction, session, kind, now);
        if (off != null)
        {
            Notify(seat, off, "court");
            return;
        }
        PersonView leader = faction.GetLeaderPerson();
        string name = leader.Name;
        Snapshot(empire, session);
        string failed = null;
        List<FixedFaction> others = CourtSystem.Factions(empire).Where(other => other != faction).ToList();
        switch (kind)
        {
            case "summon":
                React(empire, session, faction, "terminal_session_r_summon", Change(empire, faction, "grievance", -6f), "g");
                CourtSystem.AdjustFaction(empire, faction, "favor", 5f);
                break;
            case "reward":
                failed = CourtActions.Reward(empire, faction);
                if (failed == null) React(empire, session, faction, "terminal_session_r_thank", Change(empire, faction, "favor", 0f), "g");
                break;
            case "rely":
                React(empire, session, faction, "terminal_session_r_rely", Change(empire, faction, "favor", 10f), "g");
                foreach (FixedFaction other in others) CourtSystem.AdjustFaction(empire, other, "grievance", 3f);
                break;
            case "rebuke":
                failed = CourtActions.Rebuke(empire, faction);
                if (failed == null) React(empire, session, faction, "terminal_session_r_rebuke", Change(empire, faction, "grievance", 0f), "b");
                break;
            case "dismiss":
                failed = CourtActions.DismissLeader(empire, faction);
                if (failed == null) React(empire, session, faction, "terminal_session_r_fall", Change(empire, faction, "grievance", 0f), "b");
                break;
            case "seize":
            {
                CourtCustom custom = CourtCustoms.Of(empire);
                long money = Math.Max(0L, leader.Money);
                int taken = (int)Math.Min(int.MaxValue, (long)(money * custom.SeizeShare));
                if (taken > 0)
                {
                    leader.AddMoney(-taken);
                    empire.CoreKingdom.AddMoney(taken);
                }
                CourtSystem.AdjustFaction(empire, faction, "capital", -custom.SeizeCapital);
                CourtSystem.AdjustFaction(empire, faction, "favor", -12f);
                React(empire, session, faction, "terminal_session_r_seize", Change(empire, faction, "grievance", 20f), "b");
                if (custom.SeizeOthers > 0f)
                    foreach (FixedFaction other in others) CourtSystem.AdjustFaction(empire, other, "grievance", custom.SeizeOthers);
                break;
            }
            case "death":
            {
                PersonView emperor = empire.EmperorPerson;
                string cause = string.Format(CW(empire, "terminal_session_death_cause"), emperor.Alive ? emperor.Name : "");
                if (leader.Body != null) BiographySystem.Kill(leader.Body, cause, emperor, executed: true);
                else if (leader.Identity != null && leader.Identity.is_virtual) VirtualGenealogySystem.Kill(leader.Identity, cause, true, emperor, executed: true);
                else failed = "court_act_fail";
                if (failed == null)
                {
                    CourtSystem.AdjustFaction(empire, faction, "favor", -20f);
                    CourtCustom custom = CourtCustoms.Of(empire);
                    React(empire, session, faction, "terminal_session_r_death", Change(empire, faction, "grievance", custom.DeathGrievance), "b");
                    foreach (FixedFaction other in others) CourtSystem.AdjustFaction(empire, other, "grievance", custom.DeathOthers);
                }
                break;
            }
            case "exile":
            {
                // 放逐(不杀)：罢去官职、逐出本派，一派失了首领
                foreach (OfficeObject office in CourtActions.LeaderOffices(empire, faction)) office.RemoveActor();
                FactionPeople.Dismiss(leader);
                faction.RemoveMember(leader.Id);
                FactionPeople.Leave(leader);
                FactionPeople.Bio(leader, string.Format(CW(empire, "terminal_session_exile_bio"), empire.EmperorPerson.Alive ? empire.EmperorPerson.Name : ""));
                CourtSystem.AdjustFaction(empire, faction, "capital", -20f);
                CourtSystem.AdjustFaction(empire, faction, "favor", -10f);
                React(empire, session, faction, "terminal_session_r_exile", Change(empire, faction, "grievance", 18f), "b");
                foreach (FixedFaction other in others) CourtSystem.AdjustFaction(empire, other, "grievance", 2f);
                break;
            }
        }
        if (failed != null)
        {
            session.PrevShares = null;
            Notify(seat, CW(empire, failed), "court");
            return;
        }
        if (ActWait(empire, kind) > 0) session.Used[factionId + ":" + kind] = now;
        string verdict = string.Format(CW(empire, "terminal_session_a_" + kind), name, TerminalIntel.Strip(faction.Name ?? ""));
        Settle(empire, session, verdict);
        Notify(seat, verdict, "court");
    }

    private static void Found(Seat seat, Empire empire, string pid)
    {
        if (!CliqueSystem.Applies(empire) || string.IsNullOrEmpty(pid)) return;
        PersonView person = CliqueSystem.Courtiers(empire).FirstOrDefault(found => Pid(found) == pid);
        if (!person.Alive) return;
        if (CourtSystem.Factions(empire).Any(faction => faction.GetLeaderPerson().Id == person.Id)) return;
        CourtSession session = seat.Session;
        Snapshot(empire, session);
        FixedFaction created = CliqueSystem.Found(empire, person);
        if (created == null)
        {
            session.PrevShares = null;
            Notify(seat, CW(empire, "court_act_fail"), "court");
            return;
        }
        CourtSystem.AdjustFaction(empire, created, "favor", 70f);
        React(empire, session, created, "terminal_session_r_found", TerminalIntel.Strip(created.Name ?? ""), "g");
        string verdict = string.Format(CW(empire, "terminal_session_a_found"), person.Name, TerminalIntel.Strip(created.Name ?? ""));
        Settle(empire, session, verdict);
        Notify(seat, verdict, "court");
    }
}
