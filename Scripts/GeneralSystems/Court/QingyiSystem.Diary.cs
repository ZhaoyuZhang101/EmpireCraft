using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using Random = UnityEngine.Random;

namespace EmpireCraft.Scripts.GeneralSystems;

// 起居注与文字狱(用户 2026-12-11 "然后做起居注和文字狱")：
//   · 起居注：皇帝在位以来的过失(杖杀谏臣、夺情、兴文字狱、掩盖贪墨、宠信近侍、无视天象……)由史官记下，存 CourtState.diary，
//     没被删改的过失计入在位记录(EmpireCraftHistory.diary_faults)，四条以上得恶谥(见 PosthumousNameGenerator)。
//     没看过的过失攒到两条，皇帝可能要观起居注(昏暴之君更想看)：尊史不观(清议涨)、令其删改(过失抹去，清议大跌)、
//     杀史官(一半能压下、一半史官之弟照旧直书，连杀史官一并记下；清议暴跌，史官名动天下)。
//   · 文字狱：暴君、游牧入主之朝、清议低迷又正统不足时，政治资本最多的一派告发另一派(怨望最重的)的名士诗文讥讪。
//     兴大狱(诛首恶、株连罢官、该派圣眷尽失，清议大跌、士林寒心五年；入主之朝正统反涨)、只诛首恶、不予追究。
public static partial class QingyiSystem
{
    public static readonly string[] DiaryOptions = { "rewrite", "kill_historian", "respect" };
    public static readonly string[] WenziyuOptions = { "purge", "punish_one", "drop_case" };
    private const int DiaryCap = 20, DiaryAskFaults = 2, BadShiFaults = 4, ChillYears = 5;

    #region 起居注

    // 换了皇帝从头记
    private static void TrackEmperor(Empire empire, CourtState state)
    {
        long id = empire.EmperorPerson.Identity?.id ?? empire.EmperorPerson.Id;
        if (state.diary_emperor == id) return;
        state.diary_emperor = id;
        state.diary ??= new List<CourtDiaryEntry>();
        state.diary.Clear();
    }

    // 史官记一条过失(手机终端的事件抉择也调)
    public static void Record(Empire empire, string key, params object[] args)
    {
        if (!Has(empire, "diary")) return;
        CourtState state = CourtSystem.State(empire);
        TrackEmperor(empire, state);
        string text;
        try
        {
            text = string.Format(CourtCustoms.Text(key, empire), args);
        }
        catch (global::System.FormatException)
        {
            text = CourtCustoms.Text(key, empire);
        }
        state.diary.Insert(0, new CourtDiaryEntry { time = World.world?.getCurWorldTime() ?? 0d, text = text });
        if (state.diary.Count > DiaryCap) state.diary.RemoveRange(DiaryCap, state.diary.Count - DiaryCap);
        EmpireCraftHistory reign = empire.data.currentHistory;
        if (reign != null) reign.diary_faults++;
    }

    public static int Faults(Empire empire) => empire?.data?.currentHistory?.diary_faults ?? 0;

    private static List<CourtDiaryEntry> Unseen(CourtState state) =>
        state.diary?.Where(entry => entry != null && !entry.seen && !entry.struck).ToList() ?? new List<CourtDiaryEntry>();

    private static void TryDiary(Empire empire, CourtState state)
    {
        if (Unseen(state).Count < DiaryAskFaults) return;
        bool bad = RulerQualitySystem.Of(empire) is RulerQualitySystem.Grade.Tyrant or RulerQualitySystem.Grade.Fatuous
            or RulerQualitySystem.Grade.Dissolute;
        if (Random.value >= (bad ? 0.5f : 0.2f)) return;
        // 修起居注的史官：在朝不在议事会的官员里随一位
        var council = new HashSet<long>(CourtSystem.CouncilPeople(empire).Select(person => person.Id));
        PersonView historian = CourtSystem.CoreOfficeHolders(empire.CoreKingdom)
            .Where(person => person.Alive && !council.Contains(person.Id) && person.Id != empire.EmperorPerson.Id)
            .OrderBy(_ => Random.value).FirstOrDefault();
        if (!historian.Alive) return;
        state.affair = new CourtAffair
        {
            kind = "diary", since = World.world.getCurWorldTime(), actor = historian.Id, kin = historian.Identity?.id ?? -1L,
            name = historian.Name
        };
        CourtSystem.Log(state, "court_log_diary_ask", historian.Name);
        LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} 欲观起居注，史官 {historian.Name}，过失 {Unseen(state).Count}");
    }

    #endregion

    #region 文字狱

    private static void TryWenziyu(Empire empire, CourtState state, List<FixedFaction> factions)
    {
        if (factions.Count < 2) return;
        // 上一场大狱之后士林寒心的五年里不再起(不然清议越跌越常起，一朝连兴几场)
        if (state.chill_until > 0d && World.world.getCurWorldTime() < state.chill_until) return;
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(empire);
        float chance = grade == RulerQualitySystem.Grade.Tyrant ? 0.25f : 0f;
        if (CompositeEmpireService.IsComposite(empire)) chance += 0.15f;
        if (Get(empire) <= 30f && empire.Legitimacy < 50) chance += 0.1f;
        if (chance <= 0f || Random.value >= chance) return;
        FixedFaction accuser = factions.OrderByDescending(faction => CourtSystem.FactionState(empire, faction).capital).First();
        FixedFaction target = factions.Where(faction => faction != accuser)
            .OrderByDescending(faction => CourtSystem.FactionState(empire, faction).grievance).FirstOrDefault();
        if (target == null) return;
        PersonView accused = target.MemberViews.Where(person => person.Alive && person.Id != empire.EmperorPerson.Id)
            .OrderByDescending(person => person.Renown + Random.value * 20f).FirstOrDefault();
        if (!accused.Alive) return;
        state.affair = new CourtAffair
        {
            kind = "wenziyu", since = World.world.getCurWorldTime(), actor = accused.Id, kin = accused.Identity?.id ?? -1L,
            name = accused.Name, faction = target.GetID(), accuser = accuser.GetID()
        };
        CourtSystem.Log(state, "court_log_wenziyu_ask", accuser.Name, target.Name, accused.Name);
        LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} 文字狱告发：{accuser.Name} 告 {target.Name} 的 {accused.Name}");
    }

    #endregion

    #region 定夺

    private static bool ValidMore(Empire empire, CourtAffair affair)
    {
        PersonView person = PersonView.Of(affair.actor, affair.kin);
        if (!person.Alive) return false;
        return affair.kind != "wenziyu" || CourtSystem.FindFaction(empire, affair.faction) != null;
    }

    private static string DescribeMore(Empire empire, CourtAffair affair)
    {
        if (affair.kind == "diary")
            return string.Format(CourtCustoms.Text("court_affair_diary", empire), affair.name, Unseen(CourtSystem.State(empire)).Count);
        string accuser = CourtSystem.FindFaction(empire, affair.accuser)?.Name ?? "";
        string target = CourtSystem.FindFaction(empire, affair.faction)?.Name ?? "";
        return string.Format(CourtCustoms.Text("court_affair_wenziyu", empire), accuser, target, affair.name);
    }

    private static string AiChoiceMore(Empire empire, CourtAffair affair, RulerQualitySystem.Grade grade)
    {
        float roll = Random.value;
        if (affair.kind == "diary")
            return grade switch
            {
                RulerQualitySystem.Grade.Tyrant => roll < 0.35f ? "kill_historian" : roll < 0.8f ? "rewrite" : "respect",
                RulerQualitySystem.Grade.Fatuous or RulerQualitySystem.Grade.Dissolute => roll < 0.5f ? "rewrite" : "respect",
                RulerQualitySystem.Grade.Wise => "respect",
                _ => roll < 0.2f ? "rewrite" : "respect"
            };
        if (grade == RulerQualitySystem.Grade.Tyrant) return roll < 0.6f ? "purge" : roll < 0.9f ? "punish_one" : "drop_case";
        if (CompositeEmpireService.IsComposite(empire)) return roll < 0.35f ? "purge" : roll < 0.7f ? "punish_one" : "drop_case";
        if (grade == RulerQualitySystem.Grade.Wise) return "drop_case";
        return roll < 0.3f ? "punish_one" : "drop_case";
    }

    private static string ResolveMore(Empire empire, CourtState state, CourtAffair affair, PersonView person, string option)
    {
        PersonView emperor = empire.EmperorPerson;
        string emperorName = emperor.Alive ? emperor.Name : "";
        if (affair.kind == "diary")
        {
            List<CourtDiaryEntry> unseen = Unseen(state);
            switch (option)
            {
                case "rewrite":
                    Strike(empire, unseen);
                    Change(empire, -10f);
                    person.AddRenown(20);
                    return CourtSystem.Log(state, "court_log_diary_rewrite", emperorName, person.Name, unseen.Count);
                case "kill_historian":
                {
                    Change(empire, -25f);
                    person.AddRenown(100);
                    // 史官之弟继书：一半压不下去
                    bool suppressed = Random.value < 0.5f;
                    FactionPeople.Execute(person, CourtCustoms.Text("court_death_historian", empire), emperor);
                    if (suppressed)
                    {
                        Strike(empire, unseen);
                        return CourtSystem.Log(state, "court_log_diary_killed", emperorName, person.Name, unseen.Count);
                    }
                    foreach (CourtDiaryEntry entry in unseen) entry.seen = true;
                    Record(empire, "court_diary_killed_historian", person.Name);
                    return CourtSystem.Log(state, "court_log_diary_killed_vain", emperorName, person.Name);
                }
                default:
                    foreach (CourtDiaryEntry entry in unseen) entry.seen = true;
                    Change(empire, 3f);
                    person.AddRenown(10);
                    return CourtSystem.Log(state, "court_log_diary_respect", emperorName, person.Name);
            }
        }
        FixedFaction target = CourtSystem.FindFaction(empire, affair.faction);
        FixedFaction accuser = CourtSystem.FindFaction(empire, affair.accuser);
        CourtFactionState targetState = target == null ? null : CourtSystem.FactionState(empire, target);
        switch (option)
        {
            case "purge":
            {
                FactionPeople.Execute(person, CourtCustoms.Text("court_death_wenziyu", empire), emperor);
                // 株连：同派在任的再罢两人
                int implicated = 0;
                if (target != null)
                    foreach (PersonView member in target.MemberViews.Where(member => member.Alive && member.IsOnOffice() && member.Id != person.Id &&
                                                                                    member.Id != emperor.Id).OrderBy(_ => Random.value).Take(2).ToList())
                    {
                        FactionPeople.Dismiss(member);
                        implicated++;
                    }
                if (targetState != null)
                {
                    targetState.favor = Mathf.Max(0f, targetState.favor - 20f);
                    targetState.grievance = Mathf.Min(100f, targetState.grievance + 20f);
                    targetState.capital = 0f;
                }
                if (accuser != null) CourtSystem.FactionState(empire, accuser).favor += 10f;
                Change(empire, -15f);
                state.chill_until = World.world.getCurWorldTime() + ChillYears * 60d;
                // 入主之朝借文字狱立威
                if (CompositeEmpireService.IsComposite(empire)) empire.AddMandate(2);
                Record(empire, "court_diary_wenziyu", person.Name);
                return CourtSystem.Log(state, "court_log_wenziyu_purge", person.Name, target?.Name ?? "", implicated);
            }
            case "punish_one":
                FactionPeople.Execute(person, CourtCustoms.Text("court_death_wenziyu", empire), emperor);
                if (targetState != null) targetState.grievance = Mathf.Min(100f, targetState.grievance + 10f);
                Change(empire, -6f);
                Record(empire, "court_diary_wenziyu_one", person.Name);
                return CourtSystem.Log(state, "court_log_wenziyu_one", person.Name);
            default:
                if (accuser != null) CourtSystem.FactionState(empire, accuser).favor -= 5f;
                Change(empire, 3f);
                return CourtSystem.Log(state, "court_log_wenziyu_drop", accuser?.Name ?? "", person.Name);
        }
    }

    // 删改：过失抹去，谥法不再算
    private static void Strike(Empire empire, List<CourtDiaryEntry> entries)
    {
        EmpireCraftHistory reign = empire.data.currentHistory;
        foreach (CourtDiaryEntry entry in entries)
        {
            entry.struck = true;
            entry.seen = true;
            if (reign != null && reign.diary_faults > 0) reign.diary_faults--;
        }
    }

    #endregion
}
