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

// 手机科技(参考稿 Tasks/ui-mockups/phone-reform.png ⑥~⑧；页面在 Terminal/reform.js)：
//   · 时代(走到哪、进下一时代还差什么、在研几项)、科技谱、一项科技(脉络、触类旁通、几条推法)；
//   · 求学：派人去时代更高的国家学本国没有的科技，几年后学成带回，也带回那一国的想法；有的学不全，有的不回来；
//   · 研究本身照科技系统原来的规则(TechnologySystem、TechDriveSystem)，这里只添募匠、挖匠师、求学，数值在 TerminalReform.json。
// 科技归文化，独立与否都能推：封国、郡县的君主也能定主攻、募匠、派人
public static partial class TerminalHost
{
    private static readonly string[] TechLanes = { "metallurgy", "construction", "science", "military", "naval", "civics" };

    private static string TechCulture(Seat seat)
    {
        string culture = TechnologySystem.GetCultureOf(seat.Realm);
        return string.IsNullOrEmpty(culture) || !TechnologySystem.IsActiveFor(culture) ? null : culture;
    }

    private static JObject TechRow(TechNodeConfig tech, string culture)
    {
        bool known = TechnologySystem.HasTech(culture, tech.id), doing = !known && TechnologySystem.GetState(culture).current_techs.Contains(tech.id);
        float cost = Mathf.Max(1f, TechnologySystem.GetCost(culture, tech));
        return new JObject
        {
            ["id"] = tech.id, ["n"] = TechnologySystem.GetTechName(tech.id, culture), ["i"] = NodeIconNames.Tech(tech.id, tech.branch, true),
            ["s"] = known ? "own" : doing ? "do" : TechnologySystem.ArePrerequisitesMet(culture, tech) ? "rdy" : "lk",
            ["p"] = known ? 100 : Mathf.FloorToInt(Mathf.Clamp01(TechnologySystem.GetProgress(culture, tech.id) / cost) * 100f)
        };
    }

    private static List<TechNodeConfig> AimedFirst(string culture)
    {
        CultureTechState state = TechnologySystem.GetState(culture);
        return TechnologySystem.GetResearchTargets(culture).OrderByDescending(tech => Aimed(culture, state, tech)).ToList();
    }

    // 定为主攻的：就是这一项，或通往主攻的那一步
    private static bool Aimed(string culture, CultureTechState state, TechNodeConfig tech) =>
        state.player_targets.Any(id => id == tech.id || TechnologySystem.NextStepToward(culture, id)?.id == tech.id);

    // 还要几年：在研的几项平分一年的研究
    private static int TechYears(string culture, TechNodeConfig tech)
    {
        CultureTechState state = TechnologySystem.GetState(culture);
        float share = state.last_yearly_points / Mathf.Max(1, TechnologySystem.GetResearchSlots(culture));
        return share <= 0.01f ? -1 : Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(0f, TechnologySystem.GetCost(culture, tech) - TechnologySystem.GetProgress(culture, tech.id)) / share));
    }

    // ───────── ⑥ 时代 ─────────
    private static JObject EraJson(Seat seat)
    {
        string culture = TechCulture(seat);
        if (culture == null) return new JObject { ["none"] = LM.Get("tref_off_notech") };
        bool modern = ModernCourt(seat.Realm);
        CultureTechState state = TechnologySystem.GetState(culture);
        int tier = TechnologySystem.GetEraTier(culture), top = TechnologySystem.MaxEraTier;
        int from = Mathf.Clamp(tier - 2, 1, Mathf.Max(1, top - 4));
        TechEraConfig next = TechnologySystem.GetNextEra(culture, out int have, out int need, out bool _);
        List<TechNodeConfig> research = AimedFirst(culture);
        var json = new JObject
        {
            ["tier"] = tier, ["era"] = TechnologySystem.EraName(tier),
            ["eras"] = new JArray(Enumerable.Range(from, Mathf.Min(top, from + 4) - from + 1).Select(step => new JObject { ["t"] = step, ["n"] = TechnologySystem.EraName(step) })),
            // 同一时代里看知道几国走在前头
            ["rank"] = 1 + KnownRealms(seat).Where(other => !Province(other)).Select(TechnologySystem.GetCultureOf).Where(found => !string.IsNullOrEmpty(found) && found != culture).Distinct()
                .Count(found => TechnologySystem.GetEraTier(found) > tier),
            ["points"] = Math.Round(state.last_yearly_points, 1), ["who"] = SpokesJson(seat.Realm, modern ? "tref_t_smith_m" : "tref_t_smith")
        };
        TechNodeConfig lead = research.FirstOrDefault();
        int leadYears = lead == null ? -1 : TechYears(culture, lead);
        json["say"] = lead == null ? RefName("say_smith_idle", modern) : string.Format(RefName(leadYears is >= 0 and <= 2 ? "say_smith_near" : "say_smith_far", modern), TechnologySystem.GetTechName(lead.id, culture));
        json["mood"] = LM.Get(leadYears is >= 0 and <= 2 ? "tref_mood_eager" : "tref_mood_calm");
        if (next != null)
            json["next"] = new JObject
            {
                ["n"] = TechnologySystem.EraName(next.tier), ["techs"] = new JArray((next.node ?? new List<string>()).Where(id => TechnologySystem.TryGetTech(id, out _))
                    .Select(id => { TechnologySystem.TryGetTech(id, out TechNodeConfig tech); return TechRow(tech, culture); })),
                ["have"] = have, ["need"] = need, ["level"] = TechnologySystem.GetRequiredCultureLevel(next.tier), ["levelOk"] = TechnologySystem.GetMaxTierForCulture(culture) >= next.tier
            };
        json["research"] = new JArray(research.Select(tech =>
        {
            JObject row = TechRow(tech, culture);
            row["aim"] = Aimed(culture, state, tech);
            row["y"] = TechYears(culture, tech);
            return row;
        }));
        if (OwnEmpire(seat)?.data?.tech_drive is { } drive && TechnologySystem.TryGetTech(drive.tech_id, out TechNodeConfig driven))
        {
            JObject row = TechRow(driven, culture);
            row["by"] = drive.sponsor_name;
            row["cost"] = TechDriveSystem.YearlyCost(OwnEmpire(seat), drive.tech_id);
            json["drive"] = row;
        }
        return json;
    }

    private static JObject TechsJson(Seat seat)
    {
        string culture = TechCulture(seat);
        if (culture == null) return new JObject { ["none"] = LM.Get("tref_off_notech") };
        var nodes = new JArray();
        foreach (TechNodeConfig tech in TechnologySystem.Techs.OrderBy(tech => tech.tier))
        {
            JObject row = TechRow(tech, culture);
            row["l"] = TechLanes.Contains(tech.branch) ? tech.branch : "science";
            row["a"] = tech.tier;
            row["r"] = new JArray(TechnologySystem.Requires(tech, culture).Cast<object>().ToArray());
            nodes.Add(row);
        }
        return new JObject
        {
            ["nodes"] = nodes, ["era"] = TechnologySystem.EraName(TechnologySystem.GetEraTier(culture)),
            ["lanes"] = new JArray(TechLanes.Select(lane => new JObject { ["id"] = lane, ["n"] = TechnologySystem.GetBranchName(lane), ["i"] = NodeIconNames.Branch(lane) })),
            ["research"] = new JArray(AimedFirst(culture).Select(tech =>
            {
                JObject row = TechRow(tech, culture);
                row["aim"] = Aimed(culture, TechnologySystem.GetState(culture), tech);
                return row;
            }))
        };
    }

    // ───────── ⑦ 一项科技 ─────────
    // 知道的各国里会这一项的：好感高的在前；属国、郡县与同一文化的不算外国
    private static List<Kingdom> Knowing(Seat seat, string culture, string tech) => KnownRealms(seat)
        .Where(other => !Province(other) && TechnologySystem.GetCultureOf(other) is { Length: > 0 } found && found != culture && TechnologySystem.HasTech(found, tech))
        .OrderByDescending(other => DiplomacyLedger.Opinion(other, seat.Realm)).ToList();

    private static Kingdom PoachFrom(Seat seat, string culture, string tech) => Knowing(seat, culture, tech).FirstOrDefault(other => !seat.Realm.isInWarWith(other));

    private static float PoachChance(Seat seat, Kingdom from) => TerminalReformRules.PoachOdds(TerminalReformRules.Config, DiplomacyLedger.Opinion(from, seat.Realm),
        Mathf.Max(1, seat.Realm.GetMoney()) / (float)Mathf.Max(1, from.GetMoney()));

    // 募匠按本国城数花钱，不按这一项的研究总价：小文化一年只出几点研究，照总价折算谁也付不起
    private static int FundCost(Kingdom realm) => TerminalReformRules.Price(TerminalReformRules.Config.fund_cost, CityCount(realm));

    // 最热心这一项的一派来倡议
    private static FixedFaction DriveSponsor(Empire empire, string tech) => empire?.CoreKingdom?.GetRegime()?.GetPlayerFactions()?.Where(faction => faction != null && !faction.Ban)
        .OrderByDescending(faction => TechDriveSystem.Stance(empire, faction, tech)).FirstOrDefault();

    private static string TechOff(Seat seat, string culture, TechNodeConfig tech, string act)
    {
        Kingdom realm = seat.Realm;
        if (TechnologySystem.HasTech(culture, tech.id)) return "tref_off_known";
        TerminalReformConfig rules = TerminalReformRules.Config;
        if (act == "aim") return TechnologySystem.NextStepToward(culture, tech.id) == null ? "tref_off_path" : null;
        if (act == "drive")
            return OwnEmpire(seat) is not { } empire ? "tref_off_empire" : DriveSponsor(empire, tech.id) is not { } sponsor ? "tref_off_noparty" : TechDriveSystem.CannotStart(empire, sponsor, tech.id, false);
        if (!TechnologySystem.ArePrerequisitesMet(culture, tech)) return "tref_off_path";
        if (ReformBook.WaitLeft(realm, act, MonthNow()) > 0) return "tref_off_wait";
        if (act == "fund") return realm.GetMoney() < FundCost(realm) ? "tref_off_money" : null;
        if (PoachFrom(seat, culture, tech.id) == null) return "tref_off_nobody";
        return realm.GetMoney() < TerminalReformRules.Price(rules.poach_cost, CityCount(realm)) ? "tref_off_money" : null;
    }

    private static JObject TechJson(Seat seat, string id)
    {
        string culture = TechCulture(seat);
        if (culture == null) return new JObject { ["none"] = LM.Get("tref_off_notech") };
        if (!TechnologySystem.TryGetTech(id, out TechNodeConfig tech)) return null;
        TerminalReformConfig rules = TerminalReformRules.Config;
        Kingdom realm = seat.Realm;
        bool modern = ModernCourt(realm);
        CultureTechState state = TechnologySystem.GetState(culture);
        JObject json = TechRow(tech, culture);
        bool known = TechnologySystem.HasTech(culture, tech.id);
        json["branch"] = TechnologySystem.GetBranchName(tech.branch);
        json["era"] = TechnologySystem.EraName(tech.tier);
        json["desc"] = TerminalIntel.Strip(TechnologySystem.GetTechDescription(tech.id, culture) ?? "");
        json["y"] = known ? 0 : TechYears(culture, tech);
        List<string> requires = TechnologySystem.Requires(tech, culture);
        JArray Rows(IEnumerable<TechNodeConfig> list) => new(list.Take(3).Select(found => TechRow(found, culture)));
        // 前置里没会的排在前头；后头接着的先看不差别的、便宜的
        json["pre"] = Rows(requires.Select(found => TechnologySystem.TryGetTech(found, out TechNodeConfig step) ? step : null).Where(step => step != null).OrderBy(step => TechnologySystem.HasTech(culture, step.id)));
        json["post"] = Rows(TechnologySystem.Techs.Where(later => TechnologySystem.Requires(later, culture).Contains(tech.id)).OrderBy(later => later.tier).ThenBy(later => later.cost));
        var checks = new JArray();
        void Check(string text, bool ok, string right, bool boost = false, string open = null) =>
            checks.Add(new JObject { ["t"] = TerminalIntel.Strip(text), ["ok"] = ok, ["v"] = right, ["b"] = boost, ["open"] = open });
        if (!known)
        {
            foreach (string found in requires)
                if (!TechnologySystem.HasTech(culture, found)) Check(TechnologySystem.GetTechName(found, culture), false, LM.Get("tref_unknown"), false, "tech:" + found);
            foreach (string material in tech.requires_materials)
            {
                bool got = TechnologySystem.HasMaterial(culture, material);
                Check(TechnologySystem.GetMaterialName(material), got, LM.Get(got ? "tref_ready" : "tref_lack"));
            }
            foreach (TechInstitutionRequirement requirement in tech.requires_institutions)
            {
                bool got = TechnologySystem.IsInstitutionRequirementMet(culture, requirement);
                Check(TechnologySystem.DescribeFeature(new TechInstitutionLink { feature = requirement.feature, min_value = requirement.min_value }, culture), got, LM.Get(got ? "tref_held" : "tref_unheld"));
            }
            if (TechnologySystem.GetMaxTierForCulture(culture) < tech.tier) Check(DipF("tref_need_level", TechnologySystem.GetRequiredCultureLevel(tech.tier)), false, LM.Get("tref_unheld"));
            bool boosted = state.boosted.Contains(tech.id);
            foreach (TechBoostConfig boost in tech.boosts.Where(boost => boost.type is not "contact_knows").Take(3))
            {
                bool met = TechnologySystem.IsBoostMet(culture, tech, boost, null);
                Check(TechnologySystem.DescribeBoost(boost), met, LM.Get(boosted && met ? "tref_boosted" : "tref_boost"), true);
            }
            List<Kingdom> masters = Knowing(seat, culture, tech.id);
            if (masters.Count > 0)
                json["masters"] = new JObject
                {
                    ["n"] = masters.Count, ["cut"] = Mathf.RoundToInt(TechnologySystem.GetDiffusionDiscount(culture, tech.id) * 100f),
                    ["flags"] = new JArray(masters.Take(3).Select(other => WithFlag(new JObject { ["name"] = DipName(other) }, other)))
                };
            Kingdom from = PoachFrom(seat, culture, tech.id);
            var acts = new JArray();
            void Act(string act, string icon, string name, int cost, JObject more)
            {
                string off = TechOff(seat, culture, tech, act);
                more["id"] = act;
                more["i"] = icon;
                more["n"] = name;
                more["cost"] = cost;
                more["off"] = off == null ? null : OffText(off, realm, act);
                acts.Add(more);
            }
            Act("aim", "crown", RefName("k_aim", modern), 0, new JObject { ["on"] = state.player_targets.Contains(tech.id) });
            Act("fund", "cash_coins", RefName("k_fund", modern), FundCost(realm), new JObject { ["gain"] = Mathf.RoundToInt(rules.fund_share * 100f) });
            Act("poach", "people", from == null ? RefName("k_poach", modern) : string.Format(RefName("k_poach_from", modern), DipName(from)), TerminalReformRules.Price(rules.poach_cost, CityCount(realm)),
                from == null ? new JObject() : new JObject { ["odds"] = Mathf.RoundToInt(PoachChance(seat, from) * 100f), ["op"] = -rules.poach_goodwill, ["gain"] = Mathf.RoundToInt(rules.poach_gain * 100f) });
            if (OwnEmpire(seat) is { } empire)
            {
                FixedFaction sponsor = DriveSponsor(empire, tech.id);
                Act("drive", "minister", RefName("k_drive", modern), TechDriveSystem.YearlyCost(empire, tech.id), new JObject { ["by"] = sponsor?.Name, ["yearly"] = true, ["on"] = empire.data.tech_drive?.tech_id == tech.id });
            }
            json["acts"] = acts;
            // 可以派人去哪一国学
            Kingdom teacher = StudyHosts(seat, culture).FirstOrDefault(host => StudyTechs(culture, host).Any(found => found.id == tech.id));
            if (teacher != null) json["school"] = new JObject { ["id"] = teacher.id.ToString(), ["n"] = DipName(teacher) };
        }
        json["checks"] = checks;
        json["gives"] = new JArray(TechnologySystem.DescribeUnlockDetails(tech).Where(unlock => unlock.present).Select(unlock => TerminalIntel.Strip(unlock.label)).Distinct().Take(4).Cast<object>().ToArray());
        return json;
    }

    // ───────── ⑧ 求学 ─────────
    private static int EraGap(string culture, Kingdom host) => Mathf.Max(0, TechnologySystem.GetEraTier(TechnologySystem.GetCultureOf(host)) - TechnologySystem.GetEraTier(culture));

    // 学得来的：对方会、本国不会、前置已齐
    private static List<TechNodeConfig> StudyTechs(string culture, Kingdom host)
    {
        string theirs = TechnologySystem.GetCultureOf(host);
        return TechnologySystem.Techs.Where(tech => TechnologySystem.HasTech(theirs, tech.id) && !TechnologySystem.HasTech(culture, tech.id) && TechnologySystem.ArePrerequisitesMet(culture, tech))
            .OrderByDescending(tech => tech.tier).ToList();
    }

    private static List<Kingdom> StudyHosts(Seat seat, string culture)
    {
        TerminalReformConfig rules = TerminalReformRules.Config;
        // 一种文化里挑一国就够：学问是文化的，挑国力大的
        return KnownRealms(seat).Where(other => !Province(other) && !seat.Realm.isInWarWith(other) && ColonySystem.MetropoleOf(other) == null &&
                TechnologySystem.GetCultureOf(other) is { Length: > 0 } found && found != culture && TechnologySystem.GetEraTier(found) >= TechnologySystem.GetEraTier(culture) &&
                DiplomacyLedger.Opinion(other, seat.Realm) > rules.study_hate)
            .GroupBy(TechnologySystem.GetCultureOf).Where(group => StudyTechs(culture, group.First()).Count > 0)
            .SelectMany(group => group.OrderByDescending(other => other.countCities()).Take(2))
            .OrderByDescending(other => EraGap(culture, other)).ThenByDescending(other => DiplomacyLedger.Opinion(other, seat.Realm)).Take(rules.study_hosts).ToList();
    }

    private static int Intellect(PersonView person) => PrinceBook.Talents(person.Identity.id, person)[0];

    // 派得出去的人：宗室(储君除外)、世家子弟、朝中年轻的官；君主、别的席位领着的人不派
    private static List<(PersonView person, bool kin)> StudyPeople(Seat seat)
    {
        TerminalReformConfig rules = TerminalReformRules.Config;
        Kingdom realm = seat.Realm;
        PersonView ruler = seat.Who;
        bool modern = ModernCourt(realm);
        long clan = ruler.Identity?._specificClan?.id ?? -1L;
        var found = new Dictionary<long, (PersonView person, bool kin)>();
        void Add(PersonView person, bool kin)
        {
            if (!person.Alive || person.Identity == null || person.IsKing || person.Identity.id == ruler.Identity?.id || !modern && !person.Male) return;
            long id = person.Identity.id;
            if (person.Age < rules.study_age_min || person.Age > rules.study_age_max || found.ContainsKey(id) || realm.IsHeir(person.Identity) || PrinceTaken(id, null)) return;
            if (ReformBook.Data.lost.Contains(id) || ReformBook.Data.students.Any(item => item.kin == id)) return;
            found[id] = (person, kin);
        }
        if (ruler.Identity != null)
            foreach (PersonView child in LifeChildren(ruler.Identity)) Add(child, true);
        foreach (PersonView minister in Ministers(seat, ruler)) Add(minister, false);
        foreach (SpecificClan house in SpecificClanManager._specificClans.Where(house => house != null && house.gentry && house.Count > 0).OrderByDescending(house => house.gentry_pedigree).Take(14))
            foreach (PersonView man in house.LivingPeople.Select(PersonView.Of).Where(man => man.Kingdom == realm).Take(8)) Add(man, house.id == clan);
        return found.Values.OrderByDescending(item => Intellect(item.person)).Take(rules.study_people).ToList();
    }

    private static int StudyFee(Seat seat, int years) => TerminalReformRules.Price(TerminalReformRules.Config.study_cost * years, CityCount(seat.Realm));

    // 没有名姓的寒门士子：总有人肯去，才智平平
    private const int PlainIntellect = 45;

    private static JObject StudyJson(Seat seat, string hostId, string kinId, string techId)
    {
        string culture = TechCulture(seat);
        if (culture == null) return new JObject { ["none"] = LM.Get("tref_off_notech") };
        TerminalReformConfig rules = TerminalReformRules.Config;
        bool modern = ModernCourt(seat.Realm);
        int month = MonthNow();
        List<ReformStudent> away = ReformBook.Data.students.Where(item => item.realm == seat.Realm.id).ToList();
        var json = new JObject
        {
            ["away"] = new JArray(away.Select(item =>
            {
                Kingdom at = World.world.kingdoms.get(item.host);
                PersonView person = LifeOf(item.kin);
                var row = new JObject
                {
                    ["id"] = item.id.ToString(), ["n"] = item.name, ["kin"] = item.kin > 0 ? item.kin.ToString() : "s" + item.id, ["look"] = person.Alive ? Look(person, seat.Realm) : LookText(true, 24, "commoner", seat.Realm),
                    ["at"] = DipName(at), ["tech"] = TechnologySystem.GetTechName(item.tech, culture), ["left"] = Mathf.Max(0, item.due - month), ["p"] = Mathf.RoundToInt(100f * (month - item.started) / Mathf.Max(1, item.due - item.started))
                };
                return Standing(at) ? WithFlag(row, at) : row;
            })),
            ["max"] = rules.study_max
        };
        List<Kingdom> hosts = StudyHosts(seat, culture);
        List<(PersonView person, bool kin)> people = StudyPeople(seat);
        json["hosts"] = new JArray(hosts.Select(host => WithFlag(new JObject
        {
            ["id"] = host.id.ToString(), ["n"] = DipName(host), ["era"] = TechnologySystem.EraName(TechnologySystem.GetEraTier(TechnologySystem.GetCultureOf(host))), ["op"] = DiplomacyLedger.Opinion(host, seat.Realm)
        }, host)));
        var folk = new JArray(people.Select(item => new JObject
        {
            ["id"] = item.person.Identity.id.ToString(), ["n"] = item.person.Name, ["kin"] = item.person.Identity.id.ToString(), ["look"] = Look(item.person, seat.Realm), ["wit"] = Intellect(item.person),
            ["idea"] = PartySystem.GetIdeologyName(FactionPeople.Ideology(item.person), culture), ["age"] = item.person.Age
        }));
        if (people.Count < rules.study_people)
            folk.Add(new JObject { ["id"] = "-1", ["n"] = RefName("plain", modern), ["kin"] = "plain" + seat.Realm.id, ["look"] = LookText(true, 22, "commoner", seat.Realm), ["wit"] = PlainIntellect, ["idea"] = "" });
        json["people"] = folk;
        Kingdom chosen = hosts.FirstOrDefault(host => host.id.ToString() == hostId) ?? hosts.FirstOrDefault();
        if (chosen == null)
        {
            json["who"] = SpokesJson(seat.Realm, modern ? "tref_t_school_m" : "tref_t_school");
            json["say"] = RefName("say_school_none", modern);
            return json;
        }
        List<TechNodeConfig> techs = StudyTechs(culture, chosen);
        TechNodeConfig tech = techs.FirstOrDefault(found => found.id == techId) ?? techs[0];
        JToken who = folk.FirstOrDefault(item => (string)item["id"] == kinId) ?? folk[0];
        int gap = EraGap(culture, chosen), years = TerminalReformRules.StudyYears(rules, gap), fee = StudyFee(seat, years), opinion = DiplomacyLedger.Opinion(chosen, seat.Realm);
        bool kin = people.Any(item => item.kin && item.person.Identity.id.ToString() == (string)who["id"]);
        json["techs"] = new JArray(techs.Take(rules.study_techs).Union(new[] { tech }).Select(found => TechRow(found, culture)));
        json["host"] = chosen.id.ToString();
        json["hostName"] = DipName(chosen);
        json["person"] = who["id"];
        json["tech"] = tech.id;
        json["techName"] = TechnologySystem.GetTechName(tech.id, culture);
        json["idea"] = PartySystem.GetIdeologyName(IdeologyFamilies.StateIdeology(chosen), culture);
        json["odds"] = Mathf.RoundToInt(TerminalReformRules.StudyOdds(rules, (int)who["wit"], gap) * 100f);
        json["stay"] = Mathf.RoundToInt(TerminalReformRules.StayOdds(rules, gap, opinion, kin) * 100f);
        json["years"] = years;
        json["cost"] = fee;
        json["gain"] = Mathf.RoundToInt(rules.study_gain * 100f);
        json["who"] = new JObject { ["name"] = (string)who["id"] == "-1" ? "" : who["n"], ["title"] = (string)who["id"] == "-1" ? who["n"] : LM.Get(modern ? "tref_t_student_m" : "tref_t_student"), ["kin"] = who["kin"], ["look"] = who["look"] };
        json["say"] = string.Format(RefName("say_student", modern), TechnologySystem.GetTechName(tech.id, culture), DipName(chosen));
        json["mood"] = LM.Get("tref_mood_depart");
        json["off"] = away.Count >= rules.study_max ? LM.Get("tref_off_away") : seat.Realm.GetMoney() < fee ? LM.Get("tref_off_money") : null;
        return json;
    }

    private static void SendStudent(Seat seat, string culture, string hostId, string choice)
    {
        string[] picks = (choice ?? "").Split(':');
        if (picks.Length != 2) return;
        // 照页面同一份数据办：页面上挑不出来的，命令也办不了
        JObject page = StudyJson(seat, hostId, picks[0], picks[1]);
        string off = (string)page["off"];
        if ((string)page["host"] != hostId || (string)page["person"] != picks[0] || (string)page["tech"] != picks[1]) off = LM.Get("tref_off_none");
        if (off != null || !long.TryParse(hostId, out long host) || !long.TryParse(picks[0], out long kin))
        {
            DipNote(seat, off ?? LM.Get("tref_off_none"), false);
            return;
        }
        int month = MonthNow(), years = (int)page["years"];
        Kingdom school = World.world.kingdoms.get(host);
        Spend(seat.Realm, (int)page["cost"], TreasuryCategory.Research);
        string name = kin > 0 ? LifeOf(kin).Name : RefName("plain", ModernCourt(seat.Realm));
        ReformBook.Data.students.Add(new ReformStudent
        {
            id = ReformBook.Data.next++, realm = seat.Realm.id, host = host, kin = kin, name = name, tech = picks[1], idea = IdeologyFamilies.StateIdeology(school).ToString(),
            started = month, due = month + years * 12, odds = (int)page["odds"] / 100f, stay = (int)page["stay"] / 100f
        });
        DipNote(seat, DipF("tref_r_study", name, DipName(school), TechnologySystem.GetTechName(picks[1], culture)), true);
    }

    private static void RunStudents(Seat seat, int month)
    {
        TerminalReformConfig rules = TerminalReformRules.Config;
        string culture = TechnologySystem.GetCultureOf(seat.Realm);
        foreach (ReformStudent item in ReformBook.Data.students.Where(item => item.realm == seat.Realm.id).ToList())
        {
            Kingdom host = World.world.kingdoms.get(item.host);
            bool fallen = !Standing(host), war = !fallen && seat.Realm.isInWarWith(host);
            PersonView person = LifeOf(item.kin);
            if (item.kin > 0 && !person.Alive)
            {
                ReformBook.Data.students.Remove(item);
                Notify(seat, DipF("tref_n_dead", item.name));
                continue;
            }
            string tech = TechnologySystem.GetTechName(item.tech, culture);
            if (fallen || war)
            {
                // 打起来了、那一国亡了：半路回来，学到几分算几分
                ReformBook.Data.students.Remove(item);
                Learn(culture, item.tech, rules.study_half * Mathf.Clamp01((month - item.started) / (float)Mathf.Max(1, item.due - item.started)));
                Notify(seat, DipF(war ? "tref_n_flee" : "tref_n_fallen", item.name, tech));
                continue;
            }
            if (item.due > month) continue;
            ReformBook.Data.students.Remove(item);
            string end = TerminalReformRules.StudyEnd(item.odds, item.stay, UnityEngine.Random.value, UnityEngine.Random.value);
            if (end == "stay")
            {
                if (item.kin > 0) ReformBook.Data.lost.Add(item.kin);
                Notify(seat, DipF("tref_n_stay", item.name, DipName(host)));
                continue;
            }
            Learn(culture, item.tech, end == "done" ? rules.study_gain : rules.study_half);
            string idea = "";
            if (Enum.TryParse(item.idea, out PartyIdeology ideology))
            {
                // 带回来的不只是手艺：本人信了那一国的道理，也说给旁人听
                IdeologySpreadSystem.Carry(culture, ideology, end == "done" ? rules.study_ideology : rules.study_ideology / 2f);
                if (item.kin > 0) FactionPeople.SetIdeology(person, ideology);
                idea = PartySystem.GetIdeologyName(ideology, culture);
            }
            Notify(seat, DipF(end == "done" ? "tref_n_back" : "tref_n_half", item.name, tech, idea));
        }
    }

    // 学成的当即接着研：前置齐了就排上主攻，攒够了的年底便成
    private static void Learn(string culture, string tech, float fraction)
    {
        if (string.IsNullOrEmpty(culture) || fraction <= 0f) return;
        TechnologySystem.AddTechProgressFraction(culture, tech, fraction);
        if (fraction >= TerminalReformRules.Config.study_gain && TechnologySystem.TryGetTech(tech, out TechNodeConfig found) && TechnologySystem.ArePrerequisitesMet(culture, found) &&
            !TechnologySystem.HasTech(culture, tech) && !TechnologySystem.GetState(culture).player_targets.Contains(tech)) TechnologySystem.SetPlayerTarget(culture, tech);
    }

    // ───────── 发令 ─────────
    private static bool TechDecree(Seat seat, string what, string target, string choice)
    {
        if (what is not ("aim" or "fund" or "poach" or "drive" or "study" or "recall")) return false;
        string culture = TechCulture(seat);
        if (culture == null)
        {
            DipNote(seat, LM.Get("tref_off_notech"), false);
            return true;
        }
        if (what == "study")
        {
            SendStudent(seat, culture, target, choice);
            return true;
        }
        if (what == "recall")
        {
            ReformStudent student = ReformBook.Data.students.FirstOrDefault(item => item.realm == seat.Realm.id && item.id.ToString() == target);
            if (student == null) return true;
            ReformBook.Data.students.Remove(student);
            Learn(culture, student.tech, TerminalReformRules.Config.study_half * Mathf.Clamp01((MonthNow() - student.started) / (float)Mathf.Max(1, student.due - student.started)));
            DipNote(seat, DipF("tref_r_recall", student.name), true);
            return true;
        }
        if (!TechnologySystem.TryGetTech(target, out TechNodeConfig tech)) return true;
        string off = TechOff(seat, culture, tech, what), name = TechnologySystem.GetTechName(tech.id, culture);
        if (off != null)
        {
            DipNote(seat, OffText(off, seat.Realm, what), false);
            return true;
        }
        TerminalReformConfig rules = TerminalReformRules.Config;
        switch (what)
        {
            case "aim":
                bool had = TechnologySystem.GetState(culture).player_targets.Contains(tech.id);
                TechnologySystem.SetPlayerTarget(culture, tech.id);
                DipNote(seat, DipF(had ? "tref_r_unaim" : "tref_r_aim", name), true);
                break;
            case "fund":
                Spend(seat.Realm, FundCost(seat.Realm), TreasuryCategory.Research);
                TechnologySystem.AddTechProgressFraction(culture, tech.id, rules.fund_share);
                ReformBook.Wait(seat.Realm, "fund", MonthNow() + rules.fund_wait);
                DipNote(seat, DipF("tref_r_fund", name, Mathf.RoundToInt(rules.fund_share * 100f)), true);
                break;
            case "poach":
                Kingdom from = PoachFrom(seat, culture, tech.id);
                bool won = UnityEngine.Random.value < PoachChance(seat, from);
                int price = TerminalReformRules.Price(rules.poach_cost, CityCount(seat.Realm));
                Spend(seat.Realm, won ? price : Mathf.Max(1, price / 2), TreasuryCategory.Research);
                EnvoyBook.Shift(seat.Realm, from, -rules.poach_goodwill);
                if (won) TechnologySystem.AddTechProgressFraction(culture, tech.id, rules.poach_gain);
                ReformBook.Wait(seat.Realm, "poach", MonthNow() + rules.poach_wait);
                DipNote(seat, DipF(won ? "tref_r_poach" : "tref_r_poach_l", name, DipName(from)), won);
                break;
            case "drive":
                Empire empire = OwnEmpire(seat);
                FixedFaction sponsor = DriveSponsor(empire, tech.id);
                bool begun = TechDriveSystem.Start(empire, sponsor, tech.id, false);
                DipNote(seat, DipF(begun ? "tref_r_drive" : "tref_off_none", name, sponsor?.Name), begun);
                break;
        }
        return true;
    }
}
