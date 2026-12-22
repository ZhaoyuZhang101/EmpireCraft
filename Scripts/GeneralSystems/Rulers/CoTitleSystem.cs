using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 帝国眼下兼领着的一个称号(存档在 EmpireData.co_titles)
public sealed class CoTitleHold
{
    public string id = "";
    // 受号的君主；换了君主要重新获认(confirmed = false，自 pending_since 起算)
    public long holder = -1L;
    public double since = -1d;
    public bool confirmed = true;
    public double pending_since = -1d;
}

// 兼领称号(用户 2026-12-15 "建议加一个天可汗机制""可以让皇帝掌握多个称号"，问答定：通用的兼领称号、诸部共上尊号、
// 四项效果、换代要重新获认；"并且列在人物和世系表上")：
//   · 一位君主在本号之外，兼领另一圈政权(规则里按文化的政治特性圈定，如草原诸部)的共主之号；规则在 CoTitleRules.json，
//     一条一个称号，第一条是定居帝国的君主受草原诸部共上的尊号；
//   · 得号：够得着的那一圈政权里，臣服的(帝国成员、朝贡、封建附庸)够数、过半，又没有别的共主(那一圈里自立的帝国)，
//     本朝正统够，诸部共上尊号；
//   · 效果(号在、且已获认时)：那一圈的朝贡国、羁縻州离心减半有余；那一圈的劫掠联盟不以它为目标；打仗时臣服诸部从征、
//     新成的军里有一份是征来的骑兵(见 CorpsArmSystem.Pick)；
//     那一圈文化的地不算异族之地(见 ForeignLandSystem)；
//   · 换代：君主一换，称号待认——新君正统够、臣服的还够数，下一年诸部复上尊号；满期不获认，称号失去、诸部离心；
//     臣服的散得只剩少数也失去；
//   · 记在这一朝的在位记录(EmpireCraftHistory.co_titles)上，人物页、帝王世系照它列。
// 每年一次
public static class CoTitleSystem
{
    private const string Tag = "[EmpireCraft][兼领]";
    private static double _lastScan = -1d;

    // 上回年度扫描量出的臣服数(界面上列进度用)：(帝国, 称号) → 臣服几家、够得着的共几家、有没有别的共主
    private static readonly Dictionary<(long, string), (int subjects, int total, bool rival)> Tallies = new();

    public static void ResetWorldState()
    {
        _lastScan = -1d;
        Tallies.Clear();
    }

    #region 查询

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    private static bool Alive(Empire empire) =>
        empire?.data != null && !empire.isRekt() && !empire.IsArchived() && Alive(empire.CoreKingdom);

    private static bool InSphere(Kingdom kingdom, CoTitleRule rule) =>
        Alive(kingdom) && CultureService.GetRealmCulture(kingdom).HasPoliticalTrait(rule.sphere_trait);

    private static bool SeatInSphere(Kingdom kingdom, CoTitleRule rule) =>
        kingdom.capital?.data != null && CultureService.GetMainCulture(kingdom.capital, initialize: false).HasPoliticalTrait(rule.sphere_trait);

    // 这个从属国算不算那一圈的：本国文化是，或是帝国成员而治所的风俗是
    private static bool SubjectInSphere(Kingdom subject, Empire empire, CoTitleRule rule) =>
        InSphere(subject, rule) || (Alive(subject) && subject.GetEmpire() == empire && SeatInSphere(subject, rule));

    // 帝国已获认的称号
    private static IEnumerable<CoTitleRule> Held(Empire empire)
    {
        List<CoTitleHold> holds = empire?.data?.co_titles;
        if (holds == null || holds.Count == 0) yield break;
        foreach (CoTitleHold hold in holds)
        {
            if (hold == null || !hold.confirmed) continue;
            CoTitleRule rule = CoTitleRules.Get(hold.id);
            if (rule != null) yield return rule;
        }
    }

    public static string Name(string id)
    {
        CoTitleRule rule = CoTitleRules.Get(id);
        string key = rule?.name_key;
        return string.IsNullOrEmpty(key) ? id ?? "" : LM.Get(key);
    }

    private static string Join(IEnumerable<string> ids)
    {
        if (ids == null) return "";
        return string.Join(LM.Get("co_title_separator"), ids.Where(id => !string.IsNullOrEmpty(id)).Distinct().Select(Name));
    }

    // 这一朝在位记录上的兼领称号(没有为空)
    public static string Names(EmpireCraftHistory history) => Join(history?.co_titles);

    // 这位君主兼领过的称号：在位的看帝国眼下获认的，故去的看在位记录
    public static string NamesOfPerson(long personId)
    {
        if (personId < 0 || ModClass.EMPIRE_MANAGER == null) return "";
        var ids = new List<string>();
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
        {
            if (empire?.data == null) continue;
            if (empire.data.co_titles != null)
                foreach (CoTitleHold hold in empire.data.co_titles)
                    if (hold != null && hold.confirmed && hold.holder == personId) ids.Add(hold.id);
            if (empire.data.history == null) continue;
            foreach (EmpireCraftHistory record in empire.data.history)
                if (record?.co_titles != null && record.id == personId) ids.AddRange(record.co_titles);
        }
        if (ModClass.ALL_HISTORY_DATA != null)
            foreach (List<EmpireCraftHistory> list in ModClass.ALL_HISTORY_DATA.Values)
            {
                if (list == null) continue;
                foreach (EmpireCraftHistory record in list)
                    if (record?.co_titles != null && record.id == personId) ids.AddRange(record.co_titles);
            }
        return Join(ids);
    }

    // 帝国窗口上的几行：兼领着的、待新君复认的、还没得号但已有臣服的(进度照上回年度扫描)
    public static string StandingLines(Empire empire)
    {
        if (empire?.data == null) return "";
        var lines = new List<string>();
        foreach (CoTitleRule rule in CoTitleRules.Titles)
        {
            CoTitleHold hold = empire.data.co_titles?.FirstOrDefault(item => item != null && item.id == rule.id);
            string title = Name(rule.id);
            if (hold != null && hold.confirmed)
            {
                lines.Add(LM.Get("co_title_label") + title);
                continue;
            }
            if (!Tallies.TryGetValue((empire.data.id, rule.id), out var tally) || (hold == null && tally.subjects == 0)) continue;
            string line = string.Format(LM.Get(hold != null ? "co_title_awaiting" : "co_title_progress"), title, Sphere(rule),
                tally.subjects, tally.total);
            if (hold == null && rule.no_rival_paramount && tally.rival) line += LM.Get("co_title_progress_rival");
            lines.Add(line);
        }
        return string.Join("\n", lines);
    }

    // 离心乘几(朝贡退出倾向、羁縻叛去机会)：宗主兼领着这一圈的共主之号
    public static float LeaveFactor(Kingdom subject, Empire empire)
    {
        float factor = 1f;
        foreach (CoTitleRule rule in Held(empire))
            if (SubjectInSphere(subject, empire, rule)) factor = Math.Min(factor, Math.Max(0f, rule.leave_factor));
        return factor;
    }

    // 劫掠联盟不以共主为目标
    public static bool ShieldsFromRaid(Kingdom leader, Kingdom target)
    {
        Empire empire = target?.GetEmpire();
        foreach (CoTitleRule rule in Held(empire))
            if (rule.raid_immunity && InSphere(leader, rule)) return true;
        return false;
    }

    // 这国新成的军里几成是征来的骑兵：它所在帝国的君主兼领着带征调的称号
    public static float CavalryLevy(Kingdom kingdom)
    {
        float share = 0f;
        foreach (CoTitleRule rule in Held(kingdom?.GetEmpire()))
            if (rule.levy) share = Math.Max(share, rule.levy_cavalry);
        return Math.Min(1f, share);
    }

    // 这种文化的地对这个帝国不算异族之地
    public static bool ExemptsForeign(Empire empire, string culture)
    {
        foreach (CoTitleRule rule in Held(empire))
            if (rule.foreign_exempt && culture.HasPoliticalTrait(rule.sphere_trait)) return true;
        return false;
    }

    #endregion

    #region 年度

    public static void TryYearlyScan()
    {
        if (World.world?.kingdoms == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR) return;
        double now = World.world.getCurWorldTime();
        if (_lastScan >= 0d && now >= _lastScan && Date.getYearsSince(_lastScan) < 1) return;
        _lastScan = now;
        if (CoTitleRules.Titles.Count == 0) return;
        // 逐个帝国、逐个称号分帧做，清点那一圈政权也逐国分段(以前到期那一帧做完，单次峰值两百多毫秒；
        // 后来一个帝国一段，大国清点一圈一段七十多毫秒)
        Yearly.StartStages(() =>
        {
            var stages = new SliceStages();
            foreach (Empire empire in ModClass.EMPIRE_MANAGER.ToList()) AddScanStages(stages, empire);
            return stages;
        });
    }

    private static readonly YearlySlices Yearly = new("年度扫描·兼领称号·分帧");

    private static bool Eligible(Empire empire, CoTitleRule rule)
    {
        Kingdom core = empire.CoreKingdom;
        if (RepublicSystem.IsRepublic(empire) || EmpireFormationService.IsSubject(core) ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(core)) return false;
        string culture = InstitutionSystem.GetCustomsCulture(empire);
        if (!CultureService.IsValidCulture(culture)) return false;
        if (!string.IsNullOrEmpty(rule.holder_trait) && !culture.HasPoliticalTrait(rule.holder_trait)) return false;
        if (rule.holder_kin is { Count: > 0 } && !rule.holder_kin.Any(kin => CultureService.SameKin(culture, kin))) return false;
        return string.IsNullOrEmpty(rule.holder_not_trait) || !culture.HasPoliticalTrait(rule.holder_not_trait);
    }

    // 一个帝国这一轮的清点(分几段做，见 AddScanStages)
    private sealed class ScanRun
    {
        public bool stopped;   // 帝国没了或出了错：这一轮余下的不做
        public bool counting;  // 这个称号够格，正在清点
        public Kingdom core;
        public readonly List<Kingdom> subjects = new();
        public int total;
        public bool rival;
    }

    // 一个帝国分几段：先清掉作废的称号；再逐个称号，够格的逐国清点那一圈政权，清点完定得号、失号、征调
    private static void AddScanStages(SliceStages stages, Empire empire)
    {
        var run = new ScanRun();
        stages.Then(() => Guarded(run, empire, () =>
        {
            EmpireData data = empire.data;
            data.co_titles ??= new List<CoTitleHold>();
            data.co_titles.RemoveAll(hold => hold == null || CoTitleRules.Get(hold.id) == null);
        }));
        foreach (CoTitleRule rule in CoTitleRules.Titles)
            stages.Then(() => Guarded(run, empire, () => BeginTally(empire, rule, run)))
                .Each(() => run.counting && !run.stopped ? World.world.kingdoms.ToList() : new List<Kingdom>(),
                    kingdom => Guarded(run, empire, () => Tally(empire, rule, kingdom, run)))
                .Then(() => Guarded(run, empire, () => Settle(empire, rule, run)));
    }

    // 帝国还在才做；出了错记一笔，这个帝国这一轮余下的不做
    private static void Guarded(ScanRun run, Empire empire, Action action)
    {
        if (run.stopped) return;
        if (!Alive(empire))
        {
            run.stopped = true;
            return;
        }
        try
        {
            action();
        }
        catch (Exception exception)
        {
            run.stopped = true;
            LogService.LogWarning($"{Tag} 年度扫描出错：{exception.Message}");
        }
    }

    // 这个称号这一轮：帝国够不上的当场失号，够得上的开始清点
    private static void BeginTally(Empire empire, CoTitleRule rule, ScanRun run)
    {
        run.subjects.Clear();
        run.total = 0;
        run.rival = false;
        run.core = empire.CoreKingdom;
        run.counting = Eligible(empire, rule);
        if (run.counting) return;
        Tallies.Remove((empire.data.id, rule.id));
        CoTitleHold hold = empire.data.co_titles.FirstOrDefault(item => item.id == rule.id);
        if (hold != null) Lapse(empire, rule, hold, null);
    }

    // 够得着的那一圈政权，逐国清点：臣服的(帝国成员、朝贡、封建附庸)、总数、有没有别的共主。别的帝国的成员随其核心，不另数
    private static void Tally(Empire empire, CoTitleRule rule, Kingdom kingdom, ScanRun run)
    {
        Kingdom core = run.core;
        if (kingdom == core || !Alive(kingdom) ||
            EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(kingdom)) return;
        Empire theirs = kingdom.GetEmpire();
        // 帝国自己的成员：本国文化随了朝廷的都护府、羁縻州，看治所的风俗
        if (theirs == empire)
        {
            if (!InSphere(kingdom, rule) && !SeatInSphere(kingdom, rule)) return;
            run.subjects.Add(kingdom);
            run.total++;
            return;
        }
        if (!InSphere(kingdom, rule) || (theirs != null && theirs.CoreKingdom != kingdom)) return;
        if (kingdom.GetTakenAllianceEmpire() == empire || FeudalVassalService.GetOverlord(kingdom) == core)
        {
            run.subjects.Add(kingdom);
            run.total++;
            return;
        }
        if (!TributaryRelations.InReach(kingdom, empire)) return;
        run.total++;
        if (theirs != null && !EmpireFormationService.IsSubject(kingdom)) run.rival = true;
    }

    // 清点完了：记下进度，定得号、失号、待认、征调。清点途中亡了的臣服之国不算
    private static void Settle(Empire empire, CoTitleRule rule, ScanRun run)
    {
        if (!run.counting) return;
        EmpireData data = empire.data;
        List<Kingdom> subjects = run.subjects;
        int total = run.total - subjects.RemoveAll(kingdom => !Alive(kingdom));
        bool rival = run.rival;
        double now = World.world.getCurWorldTime();
        long emperor = empire.EmperorPerson.Id;
        CoTitleHold hold = data.co_titles.FirstOrDefault(item => item.id == rule.id);
        Tallies[(data.id, rule.id)] = (subjects.Count, total, rival);
        float share = total > 0 ? subjects.Count / (float)total : 0f;
        if (hold == null)
        {
            if (emperor >= 0 && subjects.Count >= rule.min_subjects && share >= rule.min_share &&
                (!rule.no_rival_paramount || !rival) && empire.Legitimacy >= rule.min_legitimacy)
                Grant(empire, rule, emperor, now);
            return;
        }
        if (subjects.Count == 0 || share < rule.lose_share)
        {
            Lapse(empire, rule, hold, subjects);
            return;
        }
        // 换君没走即位登记的(读档修复、挪中央)：照换代算
        if (hold.confirmed && emperor >= 0 && hold.holder != emperor) Suspend(empire, rule, hold, emperor, now);
        if (!hold.confirmed)
        {
            if (emperor >= 0 && empire.Legitimacy >= rule.confirm_legitimacy && subjects.Count >= rule.min_subjects)
                Reconfirm(empire, rule, hold, emperor);
            else if (hold.pending_since < 0d || Date.getYearsSince(hold.pending_since) >= rule.grace_years)
                Lapse(empire, rule, hold, subjects);
            return;
        }
        if (rule.levy) Levy(empire, rule, subjects);
    }

    private static string Sphere(CoTitleRule rule) => string.IsNullOrEmpty(rule.sphere_key) ? "" : LM.Get(rule.sphere_key);

    private static void Note(Empire empire, CoTitleRule rule)
    {
        EmpireCraftHistory history = empire.data.currentHistory;
        if (history == null) return;
        history.co_titles ??= new List<string>();
        if (!history.co_titles.Contains(rule.id)) history.co_titles.Add(rule.id);
    }

    private static void Grant(Empire empire, CoTitleRule rule, long emperor, double now)
    {
        empire.data.co_titles.Add(new CoTitleHold { id = rule.id, holder = emperor, since = now, confirmed = true });
        Note(empire, rule);
        PersonView person = empire.EmperorPerson;
        string title = Name(rule.id), sphere = Sphere(rule);
        string story = string.Format(LM.Get("personal_history_co_title"), sphere, title);
        if (person.Body != null) person.Body.RecordPersonalHistory(story, "personal_history_co_title", major: true);
        else person.Identity?.RecordPersonalHistory(story);
        TranslateHelper.LogMajor(string.Format(LM.Get("co_title_granted"), sphere, empire.GetEmpireFullName(), person.Name, title),
            empire.CoreKingdom);
        LogService.LogInfo($"{Tag} {empire.GetEmpireFullName()} {person.Name} 得号 {rule.id}");
    }

    // 换了君主：称号待认
    public static void OnSucceeded(Empire empire, Actor emperor)
    {
        List<CoTitleHold> holds = empire?.data?.co_titles;
        if (holds == null || holds.Count == 0 || emperor?.data == null || World.world == null) return;
        double now = World.world.getCurWorldTime();
        foreach (CoTitleHold hold in holds)
        {
            CoTitleRule rule = hold == null ? null : CoTitleRules.Get(hold.id);
            if (rule == null || hold.holder == emperor.data.id) continue;
            Suspend(empire, rule, hold, emperor.data.id, now);
        }
    }

    private static void Suspend(Empire empire, CoTitleRule rule, CoTitleHold hold, long emperor, double now)
    {
        bool was = hold.confirmed;
        hold.holder = emperor;
        hold.confirmed = false;
        if (was || hold.pending_since < 0d) hold.pending_since = now;
        if (!was) return;
        TranslateHelper.LogEventMessage(string.Format(LM.Get("co_title_pending"), empire.GetEmpireFullName(),
            empire.EmperorPerson.Name, Sphere(rule), Name(rule.id)), empire.CoreKingdom);
    }

    private static void Reconfirm(Empire empire, CoTitleRule rule, CoTitleHold hold, long emperor)
    {
        hold.holder = emperor;
        hold.confirmed = true;
        hold.pending_since = -1d;
        Note(empire, rule);
        PersonView person = empire.EmperorPerson;
        string title = Name(rule.id), sphere = Sphere(rule);
        string story = string.Format(LM.Get("personal_history_co_title"), sphere, title);
        if (person.Body != null) person.Body.RecordPersonalHistory(story, "personal_history_co_title", major: true);
        else person.Identity?.RecordPersonalHistory(story);
        TranslateHelper.LogEventMessage(string.Format(LM.Get("co_title_reconfirmed"), sphere, empire.GetEmpireFullName(),
            person.Name, title), empire.CoreKingdom);
    }

    // 失去称号：还臣服着的那一圈朝贡国各添离心
    private static void Lapse(Empire empire, CoTitleRule rule, CoTitleHold hold, List<Kingdom> subjects)
    {
        empire.data.co_titles.Remove(hold);
        if (subjects != null)
            foreach (Kingdom subject in subjects)
                if (Alive(subject) && subject.GetTakenAllianceEmpire() == empire)
                    subject.GetOrCreate().leave_taken_alliance_preference += Math.Max(0f, rule.lapse_disaffection);
        TranslateHelper.LogMajor(string.Format(LM.Get("co_title_lapsed"), Sphere(rule), empire.GetEmpireFullName(), Name(rule.id)),
            empire.CoreKingdom);
        LogService.LogInfo($"{Tag} {empire.GetEmpireFullName()} 失号 {rule.id}");
    }

    // 从征：共主打仗，臣服的那一圈朝贡国、附庸够得着敌国的出兵(帝国成员本就随核心，羁縻州另有边防义务，见 JimiSystem)
    private static void Levy(Empire empire, CoTitleRule rule, List<Kingdom> subjects)
    {
        Kingdom core = empire.CoreKingdom;
        if (!core.hasEnemies() || subjects.Count == 0) return;
        foreach (War war in new List<War>(core.getWars()))
        {
            if (war?.data == null || !war.isAlive() || war.hasEnded() || war.GetEmpireWarType() == EmpireWarType.劫掠) continue;
            bool attacks = war.isAttacker(core);
            if (!attacks && !war.isDefender(core)) continue;
            Kingdom enemy = attacks ? war.main_defender : war.main_attacker;
            if (!Alive(enemy)) continue;
            foreach (Kingdom subject in subjects)
            {
                if (!Alive(subject) || subject.GetEmpire() == empire || subject == enemy || war.hasKingdom(subject) ||
                    subject.isInWarWith(core) || WarSituation.TooBusyForWar(subject)) continue;
                if (!WarReach.Reachable(subject, enemy) || !WarGate.CanDeclare(subject, enemy)) continue;
                if (attacks) war.joinAttackers(subject);
                else war.joinDefenders(subject);
                if (!war.hasKingdom(subject)) continue;
                TranslateHelper.LogEventOnly(string.Format(LM.Get("co_title_levy"), subject.GetKingdomName(),
                    empire.GetEmpireFullName()), subject);
            }
        }
    }

    #endregion
}
