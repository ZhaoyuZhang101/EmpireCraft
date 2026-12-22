#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主临朝与立嗣(用户 2026-12-16 "还有立嗣""朝堂的一些决议也能够做决定")：
//   · 批奏：朝中正议着的那件，准、驳、留中，同手机席位亲自批红(CourtSystem.RulerDecide)，驳回众望所归的照样可能有人死谏；
//   · 定夺：丁忧夺情、死谏伏阙一类等皇帝拿主意的事(QingyiSystem.Resolve)；
//   · 交议：朝中没有奏议时，替一派把它办得成的一条诉求递上去，之后票拟、廷议照旧，批红时再问它；
//   · 立嗣：在合规矩的子嗣里钦定一位(不立女主、已为他国之君的本来就不在人选里)。
// 幼主、被挟制、怠政的皇帝照旧由权臣、议程官代批，AI 也批不了
public static class AiRulerCourt
{
    // 交议的人选逐条核条件不便宜，一次最多看这么久
    private const double ScanMilliseconds = 12d;

    private static AiRulerRules Rules => AiRulerBook.Rules;

    private static Empire Court(Kingdom self) => self.IsEmpire() && CourtSystem.Applies(self.GetEmpire()) ? self.GetEmpire() : null;

    private static bool InPerson(Empire empire) => empire != null && CourtSystem.DeciderPerson(empire).role == "emperor";

    // ───────── 批奏、定夺、交议 ─────────
    public static string Why(string id, Kingdom self, string value)
    {
        Empire empire = Court(self);
        if (empire == null) return "ai_ruler_why_court";
        if (!InPerson(empire)) return "ai_ruler_why_regent";
        CourtMemorial memorial = CourtSystem.State(empire)?.memorial;
        switch (id)
        {
            case "rule": return memorial != null && memorial.stage < 4 && memorial.decision is not ("approve" or "remonstrance") ? null : "ai_ruler_why_no_memorial";
            case "affair":
                CourtAffair affair = QingyiSystem.Pending(empire);
                if (affair == null) return "ai_ruler_why_no_affair";
                return string.IsNullOrEmpty(value) || QingyiSystem.OptionsOf(affair).Contains(value) ? null : "diplomacy_reason_invalid";
            default:
                if (memorial != null || empire.RunningTemporaryFaction?.IsStarted() == true) return "court_god_propose_busy";
                return string.IsNullOrEmpty(value) || Find(empire, value).claim != null ? null : "court_god_propose_condition";
        }
    }

    // 说的是哪件事：正议的奏议、待定的人、要交议的诉求
    public static string About(string id, Kingdom self, string value)
    {
        Empire empire = Court(self);
        if (empire == null) return "";
        return id switch
        {
            "rule" => CourtSystem.State(empire)?.memorial is { } memorial ? CourtSystem.IssueName(memorial.claim, empire) : "",
            "affair" => QingyiSystem.Pending(empire)?.name ?? "",
            "propose" => Enum.TryParse(value, out TemporaryFactionType type) ? CourtSystem.IssueName(type, empire) : "",
            _ => ""
        };
    }

    public static string Run(string id, Kingdom self, AiRulerDeed deed)
    {
        Empire empire = Court(self);
        switch (id)
        {
            case "rule":
                return CourtSystem.RulerDecide(empire, deed.value) ? null : "diplomacy_reason_failed";
            case "affair":
                return QingyiSystem.Resolve(empire, deed.value, false) != null ? null : "diplomacy_reason_failed";
            default:
                (FixedFaction faction, TemporaryFaction claim) = Find(empire, deed.value);
                if (claim == null) return "court_god_propose_condition";
                return CourtSystem.OfficialPropose(empire, faction, claim, self.RulerPerson().Name) ? null : "court_god_propose_condition";
        }
    }

    private static (FixedFaction faction, TemporaryFaction claim) Find(Empire empire, string type)
    {
        foreach (FixedFaction faction in CourtSystem.Factions(empire))
            foreach (TemporaryFaction claim in faction.TemporaryFactions ?? new List<TemporaryFaction>())
                if (claim != null && claim.type.ToString() == type && Open(empire, faction, claim)) return (faction, claim);
        return default;
    }

    private static bool Open(Empire empire, FixedFaction faction, TemporaryFaction claim) =>
        !Rules.propose_skip.Contains(claim.type.ToString()) &&
        !(CourtSystem.FactionState(empire, faction).cooldowns.TryGetValue(claim.type.ToString(), out double until) && until > World.world.getCurWorldTime()) &&
        ClaimTargetRules.Preview(() => CourtSystem.CannotGodPropose(empire, faction, claim)) == null;

    // 发问时附上的朝议：正议着什么、各派怎么站，或眼下能交议哪些
    public static List<string> Brief(AiRulerSeat seat, Kingdom self)
    {
        var lines = new List<string>();
        Empire empire = Court(self);
        if (empire == null || !seat.Holds("court") || !InPerson(empire)) return lines;
        CourtState state = CourtSystem.State(empire);
        if (state.memorial is { } memorial && Why("rule", self, "") == null)
        {
            string stances = string.Join(NeoModLoader.General.LM.Get("list_separator"), memorial.stances.Select(pair =>
                (CourtSystem.FindFaction(empire, pair.Key)?.Name ?? "") + CourtSystem.StanceName(pair.Value)));
            lines.Add(AiRulerBrief.Say("memorial", CourtSystem.FindFaction(empire, memorial.proposer)?.Name ?? "", CourtSystem.IssueName(memorial.claim, empire),
                memorial.support < 0f ? "—" : memorial.support.ToString("0") + "%", stances.Length == 0 ? AiRulerBrief.Say("none") : stances));
        }
        if (QingyiSystem.Pending(empire) is { } affair)
            lines.Add(AiRulerBrief.Say("affair", QingyiSystem.Describe(empire, affair), string.Join(NeoModLoader.General.LM.Get("list_separator"), QingyiSystem.OptionsOf(affair))));
        if (state.memorial == null && Why("propose", self, "") == null)
        {
            var open = new List<string>();
            Stopwatch watch = Stopwatch.StartNew();
            foreach (FixedFaction faction in CourtSystem.Factions(empire).OrderByDescending(faction => faction.CentralRatio))
                foreach (TemporaryFaction claim in faction.TemporaryFactions ?? new List<TemporaryFaction>())
                {
                    if (open.Count >= Rules.max_proposals || watch.Elapsed.TotalMilliseconds > ScanMilliseconds) break;
                    if (claim != null && Open(empire, faction, claim)) open.Add(AiRulerBrief.Say("propose", claim.type, CourtSystem.IssueName(claim.type, empire), faction.Name));
                }
            if (open.Count > 0) lines.Add(AiRulerBrief.Say("proposals", string.Join(NeoModLoader.General.LM.Get("list_separator"), open)));
        }
        return lines;
    }

    // ───────── 立嗣 ─────────
    private static List<PersonView> Candidates(Kingdom self) =>
        EmpireCraftKingdomBehCheckHeir.DesignationPool(self).Where(person => person.Identity != null).OrderByDescending(person => person.Age).Take(Rules.max_heirs).ToList();

    public static string HeirWhy(Kingdom self, long target)
    {
        Regime regime = self.GetRegime();
        if (regime == null || regime.GetLeaderSelectMethod() != LeaderSelectMethod.Succession || self.GetSuccessionLaw() == SuccessionLawType.强者继承法 ||
            !self.RulerPerson().Alive) return "ai_ruler_why_heir_law";
        List<PersonView> people = Candidates(self);
        if (people.Count == 0) return "ai_ruler_why_heir_none";
        if (target < 0) return null;
        if (!people.Exists(person => person.Identity.id == target)) return "ai_ruler_why_heir_unfit";
        return self.HasDesignatedHeir() && self.DesignatedHeirPerson().Identity?.id == target ? "ai_ruler_why_same" : null;
    }

    // 钦定并立为储君；没有实体的皇子只记族谱身份，即位时才落成
    public static string RunHeir(Kingdom self, AiRulerDeed deed)
    {
        PersonView heir = Candidates(self).Find(person => person.Identity.id == deed.target_id), old = self.GetHeirPerson();
        deed.from = old.Alive ? old.Name : "";
        // 同皇帝自己立储一样记国史、上提示、入本人生平；秘密立储的不张扬
        if (HeirNamingSystem.MayName(self)) HeirNamingSystem.Name(self, self.RulerPerson(), heir);
        else
        {
            self.DesignateHeir(heir);
            self.SetHeir(heir);
        }
        // 行秘密立储的：从今年起算，十年内不另定(见 LateImperialSystem.Designate)
        self.GetOrCreate().secret_heir_at = World.world.getCurWorldTime();
        deed.target = deed.to = heir.Name;
        return null;
    }

    public static string NameOf(long identity) => EmpireCraft.Scripts.System.SpecificClanManager.getPerson(identity)?.name ?? "";

    public static List<string> BriefHeirs(AiRulerSeat seat, Kingdom self)
    {
        if (!seat.Holds("heir") || HeirWhy(self, -1L) != null) return new List<string>();
        long now = self.GetHeirPerson().Identity?.id ?? -1L;
        return Candidates(self).Select(person => AiRulerBrief.Say("heir", person.Name, "P" + person.Identity.id, person.Age,
            Math.Round(LateImperialSystem.Ability(person)), person.Identity.id == now ? AiRulerBrief.Say("heir_now") : "", AiRulerBrief.SexOf(person))).ToList();
    }
}
#endif
