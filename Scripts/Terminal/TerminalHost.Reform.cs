using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 手机制度(用户 2026-12-16 认可的参考稿 Tasks/ui-mockups/phone-reform.png ①~④；页面在 Terminal/reform.js)：
//   · 制度谱、一项制度(谁要谁不要、还差什么)、变法(四步推进、应对反对者)、民情(各阶层的怨从哪来、怎么安抚)；
//     外制见 TerminalHost.ReformAlien，时代、科技、求学见 TerminalHost.ReformTech，账本见 ReformBook；
//   · 能不能推、推多快、几时起事都照制度系统原来的规则(InstitutionSystem)，这里只添排队与几样办法，数值在 TerminalReform.json。
// 取页走 /api/diplomacy 的同一条路(rf:<页>)，办事走谕令 ref:<办法>
public static partial class TerminalHost
{
    private const float PopularGrievanceHot = 60f;
    private static int _reformPrune = -1;

    private static string RefName(string key, bool modern = false) => EnvoyWords("tref_" + key, modern);

    // 这位君主管不管得了本国的制度：帝国看朝廷那一国，王国要独立。管不了返回缘由
    private static string ReformBar(Seat seat, out InstitutionRealm realm)
    {
        realm = InstitutionRealm.Of(seat.Realm);
        if (realm?.Core == null || InstitutionSystem.EnsureRealmState(realm) == null) return "tref_off_none";
        return realm.Core != seat.Realm ? "tref_off_court" : realm.IsSovereign ? null : "tref_off_lord";
    }

    // 手上正推着一项时，别的制度一概"已有改革在推"；排队要看的是推完以后行不行，所以先当没有在推的来看
    private static T Idle<T>(InstitutionRealm realm, Func<T> look)
    {
        InstitutionEmpireState state = InstitutionSystem.EnsureRealmState(realm);
        InstitutionReformState active = state.active_reform;
        state.active_reform = null;
        try
        {
            return look();
        }
        finally
        {
            state.active_reform = active;
        }
    }

    private static (bool ok, string reason) Startable(InstitutionRealm realm, InstitutionNodeConfig node, bool force) => Idle(realm, () =>
    {
        bool ok = InstitutionSystem.CanStartReform(realm, node, out string reason, force);
        return (ok, reason);
    });

    private static JObject PersonOf(PersonView person, Kingdom realm, string title, string role, string fallback) => new()
    {
        ["name"] = person.Exists ? person.Name : "", ["title"] = title, ["kin"] = person.Identity?.id.ToString() ?? fallback + realm.id,
        ["look"] = person.Exists ? Look(person, realm) : LookText(true, 46, role, realm)
    };

    private static JObject ReformPage(Seat seat, string[] parts)
    {
        string arg = parts.Length > 1 ? parts[1] : "";
        JObject json = parts[0] switch
        {
            "inst" => InstJson(seat), "node" => NodeJson(seat, arg), "reform" => ReformJson(seat), "folk" => FolkJson(seat, arg), "alien" => AlienJson(seat, arg),
            "era" => EraJson(seat), "techs" => TechsJson(seat), "tech" => TechJson(seat, arg),
            "study" => StudyJson(seat, arg, parts.Length > 2 ? parts[2] : "", parts.Length > 3 ? parts[3] : ""), _ => null
        };
        if (json == null) return null;
        WithFlag(json, seat.Realm);
        (int reform, int folk, int study) = ReformHot(seat);
        json["hot"] = new JObject { ["reform"] = reform, ["folk"] = folk, ["study"] = study };
        json["money"] = seat.Realm.GetMoney();
        return json;
    }

    // 角标：变法到了要紧处、几个阶层怨得厉害、几人在外
    private static (int reform, int folk, int study) ReformHot(Seat seat)
    {
        int away = ReformBook.Data.students.Count(item => item.realm == seat.Realm.id);
        if (ReformBar(seat, out InstitutionRealm realm) != null) return (0, 0, away);
        InstitutionReformState active = realm.State.active_reform;
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(active?.node_id);
        bool alarm = node != null && TerminalReformRules.Alarming(TerminalReformRules.Config, active.radicalism, node.resistance.rebellion_threshold);
        return (alarm ? 1 : 0, realm.IsEmpire ? realm.State.class_grievances.Count(pair => pair.Value >= PopularGrievanceHot) : 0, away);
    }

    // ───────── 每月 ─────────
    private static void RunReforms(Seat seat)
    {
        int month = MonthNow();
        if (seat.ReformMonth == month || !Standing(seat.Realm)) return;
        seat.ReformMonth = month;
        if (_reformPrune != month / 12)
        {
            _reformPrune = month / 12;
            ReformBook.Prune(month);
        }
        RunStudents(seat, month);
        if (ReformBar(seat, out InstitutionRealm realm) == null)
        {
            RunMissions(seat, realm, month);
            RunQueue(seat, realm);
            TellReform(seat, realm);
        }
        (int reform, int folk, int _) = ReformHot(seat);
        seat.ReformCount = reform + folk;
    }

    private static void RunQueue(Seat seat, InstitutionRealm realm)
    {
        if (realm.State.active_reform != null || !ReformBook.Data.queues.TryGetValue(seat.Realm.id, out List<string> queue) || queue == null || queue.Count == 0) return;
        string culture = realm.Culture;
        string next = TerminalReformRules.Next(queue,
            id => InstitutionDefinitionRegistry.Get(id) == null || InstitutionSystem.IsEnacted(culture, id) || InstitutionSystem.IsSuperseded(culture, id),
            id => InstitutionSystem.CanStartReform(realm, InstitutionDefinitionRegistry.Get(id), out _));
        if (next == null || !InstitutionSystem.StartReform(realm, next)) return;
        queue.Remove(next);
        Notify(seat, DipF("tref_n_queue", InstitutionSystem.GetNodeName(InstitutionDefinitionRegistry.Get(next), culture)));
    }

    // 变法走到下一步、告成、作罢、快出事了，各报一声
    private static void TellReform(Seat seat, InstitutionRealm realm)
    {
        InstitutionReformState active = realm.State.active_reform;
        string before = seat.ReformStamp, id = active?.node_id ?? "";
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(id);
        bool alarm = node != null && TerminalReformRules.Alarming(TerminalReformRules.Config, active.radicalism, node.resistance.rebellion_threshold);
        seat.ReformStamp = node == null ? "" : id + "|" + (int)active.stage + "|" + (alarm ? 1 : 0);
        if (before == null || before == seat.ReformStamp) return;
        string[] old = before.Split('|');
        string Name(string which) => InstitutionSystem.GetNodeName(InstitutionDefinitionRegistry.Get(which), realm.Culture);
        if (old.Length == 3 && old[0] != id)
            Notify(seat, DipF(InstitutionSystem.IsEnacted(realm.Culture, old[0]) ? "tref_n_done" : "tref_n_gone", Name(old[0])));
        if (node == null || old.Length != 3 || old[0] != id) return;
        if (alarm && old[2] == "0") Notify(seat, DipF("tref_n_alarm", Name(id)), "war");
        else if (old[1] != ((int)active.stage).ToString()) Notify(seat, DipF("tref_n_stage", Name(id), LM.Get("tref_stage_" + (int)active.stage)));
    }

    private static bool Spend(Kingdom kingdom, int amount, TreasuryCategory category)
    {
        if (amount <= 0) return true;
        if (kingdom.GetMoney() < amount) return false;
        kingdom.AddMoney(-amount, category);
        return true;
    }

    // ───────── ① 制度谱 ─────────
    private static string LaneOf(string branch) => branch is "administration" or "military" ? branch : branch is "finance" or "production" ? "finance" : "society";

    private static string StateOf(InstitutionNodeView view) => view.Status switch
    {
        InstitutionNodeStatus.Enacted or InstitutionNodeStatus.Absorbed => "own",
        InstitutionNodeStatus.Superseded => "old",
        InstitutionNodeStatus.Available => "rdy",
        InstitutionNodeStatus.Forceable => "hot",
        InstitutionNodeStatus.Reforming => "do",
        _ => view.Reason == "institution_reform_outdated" ? "old" : view.Reason == "institution_reform_opposition_dominant" ? "hot" : "lk"
    };

    private static JObject NodeRow(InstitutionNodeConfig node, string culture) => new()
    {
        ["id"] = node.id, ["n"] = InstitutionSystem.GetNodeName(node, culture), ["i"] = NodeIconNames.Institution(node.id, node.branch)
    };

    private static JObject ActiveRow(InstitutionRealm realm)
    {
        InstitutionReformState active = realm.State.active_reform;
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(active?.node_id);
        if (node == null) return null;
        JObject row = NodeRow(node, realm.Culture);
        row["p"] = Mathf.FloorToInt(active.progress);
        row["stage"] = RefName("stage_" + (int)active.stage, ModernCourt(realm.Core));
        return row;
    }

    private static JArray QueueRows(Seat seat, InstitutionRealm realm) => new(ReformBook.QueueOf(seat.Realm)
        .Select(InstitutionDefinitionRegistry.Get).Where(node => node != null).Select(node => NodeRow(node, realm.Culture)));

    private static JObject InstJson(Seat seat)
    {
        string bar = ReformBar(seat, out InstitutionRealm realm);
        if (realm?.State == null) return null;
        string culture = realm.Culture, active = realm.State.active_reform?.node_id;
        FixedFaction party = realm.IsEmpire ? PartySystem.GetGovernmentParty(realm.Empire) : null;
        IReadOnlyList<InstitutionNodeView> views = Idle(realm, () => InstitutionSystem.BuildLineView(realm));
        // 理念那些分支只看执政党自己的一支
        views = party?.IsParty == true ? IdeologyInstitutionPaths.Visible(views, party.Ideology)
            : views.Where(view => !IdeologyInstitutionPaths.TryGetIdeology(view.Node.branch, out _)).ToList();
        views = views.Where(view => view.Reason != "institution_reform_no_tradition").ToList();
        var shown = new HashSet<string>(views.Select(view => view.Node.id), StringComparer.Ordinal);
        var nodes = new JArray();
        foreach (InstitutionNodeView view in views.OrderBy(view => view.Node.advancement))
        {
            string state = view.Node.id == active ? "do" : StateOf(view);
            JObject row = NodeRow(view.Node, culture);
            row["l"] = LaneOf(view.Node.branch);
            row["a"] = view.Node.advancement;
            row["s"] = state;
            row["r"] = new JArray(InstitutionDefinitionRegistry.GetAllPrerequisites(view.Node).Where(shown.Contains).Distinct().Cast<object>().ToArray());
            if (state is "rdy" or "hot")
            {
                row["sup"] = Mathf.RoundToInt(view.Support);
                row["opp"] = Mathf.RoundToInt(view.Opposition);
                row["y"] = YearsFor(realm, view.Node, new InstitutionPoliticalBalance { Support = view.Support, Opposition = view.Opposition });
            }
            nodes.Add(row);
        }
        return new JObject
        {
            ["level"] = InstitutionSystem.GetCultureRanking(culture).Level, ["culture"] = culture.GetCultureTranslate(), ["nodes"] = nodes,
            ["lanes"] = new JArray(new[] { "administration", "finance", "military", "society" }
                .Select(lane => new JObject { ["id"] = lane, ["n"] = LM.Get("tref_lane_" + lane), ["i"] = NodeIconNames.Branch(lane) })),
            ["active"] = ActiveRow(realm), ["queue"] = QueueRows(seat, realm), ["off"] = bar == null ? null : LM.Get(bar)
        };
    }

    private static int YearsFor(InstitutionRealm realm, InstitutionNodeConfig node, InstitutionPoliticalBalance balance)
    {
        float perYear = InstitutionSystem.AnnualReformProgress(realm, node, balance, out int minimum);
        return TerminalReformRules.YearsLeft(0f, perYear, 0, minimum);
    }

    // ───────── ② 一项制度 ─────────
    private sealed class Weigher
    {
        public string Name;
        public float Value;
        public PersonView Leader;
        public FixedFaction Faction;
        public SocialClass? Social;
    }

    private static string ClassRole(SocialClass social) => social switch
    {
        SocialClass.Army or SocialClass.Banner => "general", SocialClass.Officer => "minister", SocialClass.Noble => "governor", _ => "commoner"
    };

    // 谁赞成、谁反对，各出几分：与 CalculatePoliticalBalance 同一套算法，拆开来列(时势那一份不是人，不列)
    private static (List<Weigher> support, List<Weigher> oppose) Weighers(InstitutionRealm realm, InstitutionNodeConfig node)
    {
        var support = new List<Weigher>();
        var oppose = new List<Weigher>();
        void Add(List<Weigher> list, Weigher item)
        {
            if (item.Value >= 0.5f) list.Add(item);
        }
        Dictionary<SocialClass, float> shares = InstitutionSystem.BuildClassShares(realm);
        foreach (KeyValuePair<SocialClass, float> pair in shares)
        {
            Weigher Of(float weight) => new() { Name = pair.Key.ToTranslate(), Social = pair.Key, Value = InstitutionSystem.GetClassContribution(realm, pair.Key, weight, shares) };
            if (node.politics.support_classes.TryGetValue(pair.Key, out float yes)) Add(support, Of(yes));
            if (node.politics.oppose_classes.TryGetValue(pair.Key, out float no)) Add(oppose, Of(no));
        }
        foreach (FixedFaction faction in realm.Core.GetRegime()?.GetPlayerFactions() ?? Enumerable.Empty<FixedFaction>())
        {
            float share = realm.Core.GetFactionRatioValue(faction);
            Weigher Of(float weight) => new() { Name = faction.Name, Faction = faction, Leader = faction.GetLeaderPerson(), Value = share * weight };
            if (node.politics.support_factions.TryGetValue(faction.Type, out float yes)) Add(support, Of(yes));
            if (node.politics.oppose_factions.TryGetValue(faction.Type, out float no)) Add(oppose, Of(no));
        }
        (float gentryYes, float gentryNo) = GentrySystem.ReformLean(realm, node);
        Add(support, new Weigher { Name = LM.Get("tref_gentry"), Social = SocialClass.Noble, Value = gentryYes });
        Add(oppose, new Weigher { Name = LM.Get("tref_gentry"), Social = SocialClass.Noble, Value = gentryNo });
        return (support.OrderByDescending(item => item.Value).ToList(), oppose.OrderByDescending(item => item.Value).ToList());
    }

    // 分量最重的三家；人凑不够总数的那一截是时势(邻国先行、正统高低)，单列一格，好让几个数加得起来
    private static JArray WeigherRows(List<Weigher> list, Kingdom realm, float total)
    {
        float trend = total - list.Sum(item => item.Value);
        bool worth = trend >= 3f;
        var rows = new JArray(list.Take(worth ? 2 : 3).Select(item => new JObject
        {
            ["n"] = item.Name, ["v"] = Mathf.RoundToInt(item.Value), ["kin"] = item.Leader.Identity?.id.ToString() ?? "w" + item.Name,
            ["look"] = item.Leader.Exists ? Look(item.Leader, realm) : LookText(true, 40, item.Social is { } social ? ClassRole(social) : "minister", realm)
        }));
        if (worth) rows.Add(new JObject { ["n"] = LM.Get("tref_trend"), ["v"] = Mathf.RoundToInt(trend) });
        return rows;
    }

    // 上殿说话的：有首领的派系里分量最重的一位；没有就朝中口才最好的
    private static JObject Voice(List<Weigher> list, Kingdom realm, string titleKey)
    {
        Weigher speaker = list.FirstOrDefault(item => item.Leader.Exists);
        return speaker == null ? SpokesJson(realm, titleKey) : PersonOf(speaker.Leader, realm, speaker.Name, "minister", "v");
    }

    // 说话分几类：政、财、军、民、生产、思潮
    private static string TalkOf(InstitutionNodeConfig node) => node.branch is "administration" or "finance" or "military" or "production" ? node.branch
        : IdeologyInstitutionPaths.TryGetIdeology(node.branch, out _) || node.branch == "ideology" ? "ideology" : "society";

    private static string SayOf(string kind, InstitutionNodeConfig node, string culture, bool modern) =>
        string.Format(RefName($"say_{kind}_{TalkOf(node)}", modern), InstitutionSystem.GetNodeName(node, culture));

    private static JObject NodeJson(Seat seat, string id)
    {
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(id);
        string bar = ReformBar(seat, out InstitutionRealm realm);
        if (node == null || realm?.State == null) return null;
        string culture = realm.Culture;
        bool modern = ModernCourt(seat.Realm), active = realm.State.active_reform?.node_id == id;
        bool own = InstitutionSystem.IsEnacted(culture, id), old = !own && InstitutionSystem.IsSuperseded(culture, id);
        InstitutionPoliticalBalance balance = InstitutionSystem.CalculatePoliticalBalance(realm, node);
        (List<Weigher> support, List<Weigher> oppose) = Weighers(realm, node);
        (bool ready, string reason) = Startable(realm, node, false);
        (bool forceable, string _) = Startable(realm, node, true);
        List<string> queue = ReformBook.QueueOf(seat.Realm);
        JObject json = NodeRow(node, culture);
        json["state"] = active ? "do" : own ? "own" : old ? "old" : ready ? "rdy" : forceable ? "hot" : "lk";
        json["branch"] = LM.Get("tref_lane_" + LaneOf(node.branch));
        json["tier"] = node.advancement;
        json["desc"] = TerminalIntel.Strip(InstitutionSystem.GetNodeDescription(node, culture));
        json["sup"] = Mathf.RoundToInt(balance.Support);
        json["opp"] = Mathf.RoundToInt(balance.Opposition);
        json["for"] = WeigherRows(support, realm.Core, balance.Support);
        json["against"] = WeigherRows(oppose, realm.Core, balance.Opposition);
        json["replaces"] = new JArray(node.replaces.Where(found => InstitutionSystem.IsEnacted(culture, found)).Select(InstitutionDefinitionRegistry.Get)
            .Where(found => found != null).Select(found => NodeRow(found, culture)));
        json["years"] = YearsFor(realm, node, balance);
        json["who"] = Voice(support, realm.Core, "tref_t_sponsor");
        json["say"] = own ? RefName("say_own", modern) : old ? RefName("say_old", modern) : SayOf("for", node, culture, modern);
        json["mood"] = LM.Get(own ? "tref_mood_calm" : old ? "tref_mood_sigh" : ready ? "tref_mood_urge" : "tref_mood_doubt");
        json["checks"] = own || old ? new JArray() : NodeChecks(realm, node, balance);
        InstitutionNodeConfig running = InstitutionDefinitionRegistry.Get(realm.State.active_reform?.node_id);
        if (running != null && !active && !own && !old)
            json["after"] = new JObject { ["id"] = running.id, ["n"] = InstitutionSystem.GetNodeName(running, culture), ["y"] = YearsToGo(realm, running) };
        json["queued"] = queue.Contains(id);
        json["full"] = queue.Count >= TerminalReformRules.Config.queue_max;
        // 排队的可以先排着，等前置、正统够了自然轮到；眼下就办不成的说缘由
        json["bar"] = bar != null;
        if (bar != null) json["off"] = LM.Get(bar);
        else if (!ready && !own && !old && !active) json["off"] = LM.Get(reason);
        if (forceable && bar == null) json["force"] = Mathf.RoundToInt(node.reform.force_radicalism);
        return json;
    }

    private static int YearsToGo(InstitutionRealm realm, InstitutionNodeConfig node)
    {
        InstitutionReformState active = realm.State.active_reform;
        float perYear = InstitutionSystem.AnnualReformProgress(realm, node, InstitutionSystem.CalculatePoliticalBalance(realm, node), out int minimum);
        return TerminalReformRules.YearsLeft(active.progress, perYear, Math.Max(0, Date.getYearsSince(active.started_timestamp)), minimum);
    }

    private static JArray NodeChecks(InstitutionRealm realm, InstitutionNodeConfig node, InstitutionPoliticalBalance balance)
    {
        string culture = realm.Culture;
        var checks = new JArray();
        void Add(string text, bool ok, string right, string open = null) => checks.Add(new JObject { ["t"] = text, ["ok"] = ok, ["v"] = right, ["open"] = open });
        string Name(string id) => InstitutionSystem.GetNodeName(InstitutionDefinitionRegistry.Get(id), culture);
        string Held(bool held) => LM.Get(held ? "tref_held" : "tref_unheld");
        // 外来制度的前置在别的线上，不看；看的是往来够不够
        bool foreign = InstitutionSystem.IsForeignNode(culture, node);
        foreach (string id in node.requires.Where(id => !foreign && InstitutionDefinitionRegistry.Get(id) != null))
        {
            bool held = InstitutionSystem.IsPrerequisiteHeld(culture, id);
            Add(Name(id), held, Held(held), "node:" + id);
        }
        List<string> any = node.requires_any.Where(id => !foreign && InstitutionDefinitionRegistry.Get(id) != null).ToList();
        if (any.Count > 0)
        {
            string got = any.FirstOrDefault(id => InstitutionSystem.IsPrerequisiteHeld(culture, id));
            Add(got != null ? Name(got) : DipF("tref_any", string.Join(LM.Get("tref_or"), any.Take(3).Select(Name))), got != null, Held(got != null), "node:" + (got ?? any[0]));
        }
        foreach (string id in TechnologySystem.GetInstitutionRequiredTechs(node))
        {
            bool known = TechnologySystem.RealmHasTech(realm.Core, id);
            Add(DipF("tref_need_tech", TechnologySystem.GetTechName(id, culture)), known, LM.Get(known ? "tref_known" : "tref_unknown"), "tech:" + id);
        }
        int mandate = node.research.mandate_required;
        if (mandate > 0) Add(DipF(realm.IsEmpire ? "tref_need_mandate" : "tref_need_authority", mandate), realm.Authority >= mandate, DipF("tref_now", realm.Authority));
        if (balance.Support < balance.Opposition) Add(LM.Get("tref_need_support"), false, DipF("tref_short", Mathf.CeilToInt(balance.Opposition - balance.Support)));
        return checks;
    }

    // ───────── ③ 变法 ─────────
    private static JObject ReformJson(Seat seat)
    {
        string bar = ReformBar(seat, out InstitutionRealm realm);
        if (realm?.State == null) return null;
        TerminalReformConfig rules = TerminalReformRules.Config;
        string culture = realm.Culture;
        bool modern = ModernCourt(seat.Realm);
        var json = new JObject { ["queue"] = QueueRows(seat, realm), ["off"] = bar == null ? null : LM.Get(bar) };
        InstitutionReformState active = realm.State.active_reform;
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(active?.node_id);
        if (node == null)
        {
            // 眼下没有在推的：把开得了的列出来，合人心的在前
            json["open"] = new JArray(InstitutionSystem.BuildLineView(realm).Where(view => view.Status == InstitutionNodeStatus.Available)
                .OrderByDescending(view => view.Support - view.Opposition).Take(5).Select(view =>
                {
                    JObject row = NodeRow(view.Node, culture);
                    row["sup"] = Mathf.RoundToInt(view.Support);
                    row["opp"] = Mathf.RoundToInt(view.Opposition);
                    return row;
                }));
            json["who"] = SpokesJson(realm.Core, "tref_t_sponsor");
            json["say"] = RefName("say_idle", modern);
            return json;
        }
        double now = World.world.getCurWorldTime();
        (List<Weigher> support, List<Weigher> oppose) = Weighers(realm, node);
        InstitutionPoliticalBalance balance = InstitutionSystem.CalculatePoliticalBalance(realm, node);
        bool paused = now < active.paused_until, war = active.resistance_war_id > 0, alarm = TerminalReformRules.Alarming(rules, active.radicalism, node.resistance.rebellion_threshold);
        JObject item = NodeRow(node, culture);
        item["stage"] = (int)active.stage;
        item["year"] = Math.Max(0, Date.getYearsSince(active.started_timestamp)) + 1;
        item["left"] = YearsToGo(realm, node);
        item["p"] = Mathf.FloorToInt(active.progress);
        item["rad"] = Mathf.RoundToInt(active.radicalism);
        item["mark"] = Mathf.RoundToInt(node.resistance.rebellion_threshold);
        item["sup"] = Mathf.RoundToInt(balance.Support);
        item["opp"] = Mathf.RoundToInt(balance.Opposition);
        item["concede"] = Mathf.RoundToInt(active.ConcededAt(now));
        item["pause"] = paused ? Mathf.Max(1, Mathf.CeilToInt((float)((active.paused_until - now) / 5d))) : 0;
        item["war"] = war;
        item["empire"] = realm.IsEmpire;
        json["item"] = item;
        json["stages"] = new JArray(Enumerable.Range(0, 4).Select(stage => (object)RefName("stage_" + stage, modern)).ToArray());
        // 有人反对就让反对的上殿；没人反对，主张的人来报喜
        bool hostile = oppose.Count > 0;
        json["who"] = Voice(hostile ? oppose : support, realm.Core, hostile ? "tref_t_critic" : "tref_t_sponsor");
        json["say"] = war ? RefName("say_war", modern) : paused ? RefName("say_paused", modern) : hostile ? SayOf(alarm ? "hot" : "against", node, culture, modern) : RefName("say_smooth", modern);
        json["mood"] = LM.Get(war ? "tref_mood_break" : alarm ? "tref_mood_rage" : hostile ? "tref_mood_resent" : "tref_mood_glad");
        json["tactics"] = new JArray(rules.tactics.Select(tactic =>
        {
            string off = bar ?? TacticOff(seat, realm, active, tactic, oppose);
            return new JObject
            {
                ["id"] = tactic.id, ["i"] = tactic.icon, ["n"] = RefName("a_" + tactic.id, modern), ["cost"] = TerminalReformRules.Price(tactic.cost, CityCount(seat.Realm)),
                ["opp"] = tactic.opposition, ["rad"] = tactic.radicalism, ["prog"] = tactic.progress, ["pause"] = tactic.pause_months > 0, ["grudge"] = tactic.id == "demote",
                ["target"] = tactic.id == "demote" ? Ringleader(realm, oppose)?.Leader.Name : null, ["off"] = off == null ? null : OffText(off, seat.Realm, "t_" + tactic.id)
            };
        }));
        return json;
    }

    private static string OffText(string key, Kingdom realm, string wait) =>
        key == "tref_off_wait" ? DipF(key, Mathf.Max(1, ReformBook.WaitLeft(realm, wait, MonthNow()))) : LM.Get(key);

    // 为首的：反对的派系里，首领还在朝中任职的分量最重的一家
    private static Weigher Ringleader(InstitutionRealm realm, List<Weigher> oppose) => oppose.FirstOrDefault(item => item.Faction != null && item.Leader.Alive &&
        (realm.IsEmpire ? CourtActions.LeaderOffices(realm.Empire, item.Faction).Count > 0 : CourtSystem.CoreOfficeHolders(realm.Core).Any(person => person.Id == item.Leader.Id)));

    private static string TacticOff(Seat seat, InstitutionRealm realm, InstitutionReformState active, ReformTactic tactic, List<Weigher> oppose)
    {
        if (active.resistance_war_id > 0) return "tref_off_war";
        if (ReformBook.WaitLeft(seat.Realm, "t_" + tactic.id, MonthNow()) > 0) return "tref_off_wait";
        if (tactic.progress > 0f && World.world.getCurWorldTime() < active.paused_until) return "tref_off_paused";
        if (tactic.opposition > 0f && oppose.Count == 0) return "tref_off_noone";
        if (tactic.id == "demote" && Ringleader(realm, oppose) == null) return "tref_off_noleader";
        return seat.Realm.GetMoney() < TerminalReformRules.Price(tactic.cost, CityCount(seat.Realm)) ? "tref_off_money" : null;
    }

    private static void UseTactic(Seat seat, InstitutionRealm realm, string id)
    {
        TerminalReformConfig rules = TerminalReformRules.Config;
        ReformTactic tactic = rules.tactics.FirstOrDefault(found => found.id == id);
        InstitutionReformState active = realm.State.active_reform;
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(active?.node_id);
        if (tactic == null || node == null) return;
        (List<Weigher> _, List<Weigher> oppose) = Weighers(realm, node);
        string off = TacticOff(seat, realm, active, tactic, oppose), who = "";
        if (off != null)
        {
            DipNote(seat, OffText(off, seat.Realm, "t_" + id), false);
            return;
        }
        if (id == "demote")
        {
            Weigher ringleader = Ringleader(realm, oppose);
            PersonView leader = ringleader.Leader;
            who = leader.Name;
            string failed = null;
            if (realm.IsEmpire) failed = CourtActions.DismissLeader(realm.Empire, ringleader.Faction);
            else FactionPeople.Dismiss(leader);
            if (failed != null)
            {
                DipNote(seat, Words(failed), false);
                return;
            }
            PersonalTieSystem.MakeRivals(leader, seat.Who, PersonalTieSystem.CauseDismissed);
        }
        double now = World.world.getCurWorldTime();
        Spend(seat.Realm, TerminalReformRules.Price(tactic.cost, CityCount(seat.Realm)), TreasuryCategory.Policy);
        if (tactic.opposition > 0f)
        {
            active.concession = TerminalReformRules.Concede(rules, active.ConcededAt(now), tactic.opposition);
            active.concession_until = now + tactic.years * 60d;
        }
        active.radicalism = InstitutionRules.Clamp100(active.radicalism + tactic.radicalism);
        active.progress = TerminalReformRules.Push(active.progress, tactic.progress);
        active.stage = InstitutionRules.ResolveStage(active.progress);
        if (tactic.pause_months > 0) active.paused_until = now + tactic.pause_months * 5d;
        ReformBook.Wait(seat.Realm, "t_" + id, MonthNow() + tactic.wait_months);
        DipNote(seat, DipF("tref_r_" + id, InstitutionSystem.GetNodeName(node, realm.Culture), who), true);
    }

    // ───────── ④ 民情 ─────────
    private static string ClassGroup(SocialClass social) => social switch
    {
        SocialClass.Army or SocialClass.Banner => "army", SocialClass.Noble or SocialClass.Landlord or SocialClass.SlaveOwner => "noble",
        SocialClass.Merchant or SocialClass.Citizen or SocialClass.Capitalist => "merchant", SocialClass.Labour => "labour",
        SocialClass.Officer or SocialClass.Intellectual => "officer", SocialClass.Slave => "slave", _ => "peasant"
    };

    // 怨从哪来：制度的写制度名，日子难过的写缘由
    private static string GrievanceCause(InstitutionRealm realm, SocialClass social)
    {
        if (!realm.State.class_grievance_causes.TryGetValue(social, out string cause) || string.IsNullOrEmpty(cause)) return "";
        if (cause.StartsWith("material:", StringComparison.Ordinal)) return LM.Get("tref_cause_" + cause.Substring(9));
        if (cause.StartsWith("regression:", StringComparison.Ordinal)) return LM.Get("tref_cause_regression");
        if (cause == "constitution") return LM.Get("tref_cause_constitution");
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(cause);
        return node == null ? "" : InstitutionSystem.GetNodeName(node, realm.Culture);
    }

    private static JObject FolkJson(Seat seat, string pick)
    {
        string bar = ReformBar(seat, out InstitutionRealm realm);
        if (realm?.State == null) return null;
        bool modern = ModernCourt(seat.Realm);
        Kingdom core = realm.Core;
        var json = new JObject { ["off"] = bar == null ? null : LM.Get(bar), ["mark"] = InstitutionDefinitionRegistry.Global.social_unrest.rebellion_threshold };
        if (!realm.IsEmpire)
        {
            // 独立小国不分阶层记怨(阶层怨气只有帝国逐年结算)，看各城民心
            json["towns"] = new JArray(core.getCities().Where(city => city != null && !city.isRekt()).Select(city => (city, loyalty: city.getLoyalty())).OrderBy(item => item.loyalty).Take(12)
                .Select(item => new JObject { ["n"] = item.city.GetCityName(), ["v"] = item.loyalty }));
            json["burden"] = Mathf.RoundToInt(PopularGrievance.Index(core));
            json["who"] = PersonOf(default, core, RefName("t_folk_peasant", modern), "commoner", "folk");
            json["say"] = RefName("say_folk_town", modern);
            return json;
        }
        Dictionary<SocialClass, float> shares = InstitutionSystem.BuildClassShares(realm);
        float Value(SocialClass social) => realm.State.class_grievances.TryGetValue(social, out float value) ? value : 0f;
        bool Present(SocialClass social) => shares.TryGetValue(social, out float share) && share >= 0.005f;
        List<SocialClass> classes = shares.Keys.Where(Present).OrderByDescending(Value).ToList();
        if (classes.Count == 0) return json;
        SocialClass chosen = Enum.TryParse(pick, out SocialClass found) && classes.Contains(found) ? found : classes[0];
        json["rows"] = new JArray(classes.Select(social => new JObject
        {
            ["id"] = social.ToString(), ["n"] = social.ToTranslate(), ["v"] = Mathf.RoundToInt(Value(social)), ["why"] = GrievanceCause(realm, social), ["share"] = Mathf.RoundToInt(shares[social] * 100f),
            ["kin"] = "c" + social + core.id, ["look"] = LookText(true, 40, ClassRole(social), core)
        }));
        float grievance = Value(chosen);
        string heat = grievance >= PopularGrievanceHot ? "hot" : grievance >= 30f ? "sore" : "calm";
        json["pick"] = chosen.ToString();
        json["pickName"] = chosen.ToTranslate();
        json["gather"] = Mathf.RoundToInt(SocialCrisisSystem.GetMobilization(realm.Empire, chosen));
        json["who"] = PersonOf(default, core, RefName("t_folk_" + ClassGroup(chosen), modern), ClassRole(chosen), "c" + chosen);
        json["say"] = RefName($"say_folk_{ClassGroup(chosen)}_{heat}", modern);
        json["mood"] = LM.Get(heat == "hot" ? "tref_mood_grief" : heat == "sore" ? "tref_mood_resent" : "tref_mood_calm");
        json["acts"] = new JArray(TerminalReformRules.Config.soothe.Where(act => TerminalReformRules.Suits(act, chosen.ToString())).Select(act =>
        {
            string off = bar ?? SootheOff(seat, act, chosen, grievance);
            var others = new JArray();
            foreach (KeyValuePair<string, float> pair in act.others)
                if (Enum.TryParse(pair.Key, out SocialClass other) && other != chosen && Present(other)) others.Add(new JArray(other.ToTranslate(), pair.Value));
            return new JObject
            {
                ["id"] = act.id, ["i"] = act.icon, ["n"] = RefName("s_" + act.id, modern), ["cost"] = TerminalReformRules.Price(act.cost, CityCount(seat.Realm)), ["v"] = act.grievance,
                ["calm"] = act.mobilization < 0f, ["off"] = off == null ? null : OffText(off, seat.Realm, $"s_{act.id}_{chosen}"), ["others"] = others
            };
        }));
        return json;
    }

    private static string SootheOff(Seat seat, SootheAct act, SocialClass social, float grievance)
    {
        if (ReformBook.WaitLeft(seat.Realm, $"s_{act.id}_{social}", MonthNow()) > 0) return "tref_off_wait";
        if (grievance < 5f) return "tref_off_calm";
        return seat.Realm.GetMoney() < TerminalReformRules.Price(act.cost, CityCount(seat.Realm)) ? "tref_off_money" : null;
    }

    private static void Soothe(Seat seat, InstitutionRealm realm, string target, string id)
    {
        SootheAct act = TerminalReformRules.Config.soothe.FirstOrDefault(found => found.id == id);
        if (act == null || !realm.IsEmpire || !Enum.TryParse(target, out SocialClass social) || !TerminalReformRules.Suits(act, social.ToString())) return;
        InstitutionEmpireState state = realm.State;
        string off = SootheOff(seat, act, social, state.class_grievances.TryGetValue(social, out float now) ? now : 0f);
        if (off != null)
        {
            DipNote(seat, OffText(off, seat.Realm, $"s_{act.id}_{social}"), false);
            return;
        }
        Spend(seat.Realm, TerminalReformRules.Price(act.cost, CityCount(seat.Realm)), TreasuryCategory.Welfare);
        Aggrieve(state, social, act.grievance);
        foreach (KeyValuePair<string, float> pair in act.others)
            if (Enum.TryParse(pair.Key, out SocialClass other) && other != social) Aggrieve(state, other, pair.Value);
        if (act.mobilization != 0f && state.class_mobilization != null && state.class_mobilization.TryGetValue(social, out float gathered))
            state.class_mobilization[social] = Mathf.Clamp(gathered + act.mobilization, 0f, 100f);
        ReformBook.Wait(seat.Realm, $"s_{act.id}_{social}", MonthNow() + act.wait_months);
        DipNote(seat, DipF("tref_r_s_" + id, social.ToTranslate()), true);
    }

    private static void Aggrieve(InstitutionEmpireState state, SocialClass social, float delta)
    {
        if (state.class_grievances.TryGetValue(social, out float value)) state.class_grievances[social] = InstitutionRules.Clamp100(value + delta);
    }

    // ───────── 发令 ─────────
    private static bool ReformDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("ref:", StringComparison.Ordinal)) return false;
        if (!seat.Held || !WorldReady() || !Standing(seat.Realm)) return true;
        string what = id.Substring(4);
        if (TechDecree(seat, what, target, choice)) return true;
        string bar = ReformBar(seat, out InstitutionRealm realm);
        if (bar != null)
        {
            DipNote(seat, LM.Get(bar), false);
            return true;
        }
        InstitutionNodeConfig node = InstitutionDefinitionRegistry.Get(target);
        switch (what)
        {
            case "start" or "force" when node != null:
                bool force = what == "force";
                if (!InstitutionSystem.CanStartReform(realm, node, out string reason, force)) DipNote(seat, Words(reason), false);
                else if (InstitutionSystem.StartReform(realm, node.id, force))
                {
                    ReformBook.QueueOf(seat.Realm).Remove(node.id);
                    DipNote(seat, DipF(force ? "tref_r_force" : "tref_r_start", InstitutionSystem.GetNodeName(node, realm.Culture)), true);
                }
                break;
            case "queue" when node != null && !InstitutionSystem.IsEnacted(realm.Culture, node.id) && realm.State.active_reform?.node_id != node.id:
                List<string> queue = ReformBook.QueueOf(seat.Realm);
                bool had = queue.Contains(node.id), moved = TerminalReformRules.Queue(queue, node.id, TerminalReformRules.Config.queue_max);
                DipNote(seat, DipF(!moved ? "tref_off_full" : had ? "tref_r_unqueue" : "tref_r_queue", InstitutionSystem.GetNodeName(node, realm.Culture)), moved);
                break;
            case "tactic":
                UseTactic(seat, realm, target);
                break;
            case "soothe":
                Soothe(seat, realm, target, choice);
                break;
            case "adopt" or "invite" or "observe" or "shun" or "open":
                AlienAct(seat, realm, what, target);
                break;
        }
        return true;
    }
}
