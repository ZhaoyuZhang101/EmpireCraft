using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 身份玩法的故事与人情(底子见 TerminalHost.Life)：读数、来人、抉择的成败与效果、身边的人
public static partial class TerminalHost
{
    // 各身份页头上的三格读数
    private static readonly Dictionary<string, string[]> LifeGaugeSets = new()
    {
        ["consort"] = new[] { "favor", "sons", "envy" }, ["emperor"] = new[] { "mandate", "vigor", "stab" }, ["king"] = new[] { "treasury", "vigor", "stab" },
        ["lord"] = new[] { "favor", "treasury", "stab" }, ["prince"] = new[] { "favor", "allies", "fame" }, ["gentry"] = new[] { "favor", "pedigree", "heat" },
        ["general"] = new[] { "loyalty", "favor", "suspicion" }, ["official"] = new[] { "favor", "repute", "heat" },
        ["mayor"] = new[] { "coffer", "stab", "clout" }, ["idle"] = new[] { "fame", "retinue", "allies" }
    };

    private static readonly string[] LifeStatKeys = { "wen", "wu", "mou", "de" };

    private static string[] LifeGaugeKeys(LifeScene scene) => LifeGaugeSets.TryGetValue(scene.Role, out string[] keys) ? keys : LifeGaugeSets["idle"];

    // 没有现成系统管着的几样(忌恨、豪强、主君的信任……)记在自己册子上，平时往底数回落
    private static float LifeBase(string key) => key is "envy" or "clout" or "heat" ? 30f : 45f;

    private static float LifeOwn(LifeRecord record, string key) => record.gauges.TryGetValue(key, out float value) ? value : LifeBase(key);

    // ───────── 读数：条件、成算、页面三格都读它；这人没有这一项给 NaN ─────────
    // 体魄、宠爱记在君主的宫廷册上(见 TerminalHost.Palace)：后宫看夫君的，君主看自己的
    private static PalaceRecord LifePalace(LifeScene scene)
    {
        PersonView ruler = scene.Role == "consort" ? scene.Lord : scene.Ruler ? scene.Me : default;
        long id = ruler.Identity?.id ?? -1L;
        if (id <= 0) return null;
        if (!PalaceBook.Records.TryGetValue(id, out PalaceRecord palace)) PalaceBook.Records[id] = palace = new PalaceRecord { id = id };
        if (palace.vigor < 0f) palace.vigor = Mathf.Clamp(90f - Math.Max(0, ruler.Age - 30) * 1.2f, 20f, 90f);
        return palace;
    }

    private static float LifeGauge(LifeScene scene, string key)
    {
        PersonView me = scene.Me;
        LifeRecord record = scene.Record;
        bool clerk = scene.Role == "official" && !scene.Ruler;
        switch (key)
        {
            case "ap": return record.ap;
            case "age": return me.Age;
            case "female": return me.Male ? 0f : 1f;
            case "money": return LifePurse(scene);
            case "retinue": return record.retinue;
            case "fame": return record.fame;
            case "allies":
                return scene.Role == "prince" && scene.Realm != null && PrinceBook.Of(me) is { } backed ? Mathf.Max(record.allies, Backing(scene.Realm, backed)) : record.allies;
            case "estate": return record.estate;
            case "renown": return me.Renown;
            case "kids": return KinRoster.Children(me.Identity).Count(child => child.is_alive);
            case "sons": return KinRoster.Children(me.Identity).Count(child => child.is_alive && KinRoster.Male(child));
            case "war": return scene.Realm != null && CorpsSystem.IsAtWar(scene.Realm) ? 1f : 0f;
            case "modern": return scene.Realm?.GetRegime()?.type == RegimeType.Modern ? 1f : 0f;
            case "empire": return scene.Empire != null ? 1f : 0f;
            case "cities": return scene.Realm?.cities?.Count ?? 0;
            case "titled": return LifeTitleGoal(scene.Realm) is { } goal ? LifeTitleHeld(scene.Realm, goal) : 0f;
            case "lord": return scene.Lord.Alive ? 1f : 0f;
            case "lord_age": return scene.Lord.Alive ? scene.Lord.Age : float.NaN;
            case "dowager": return scene.Role == "consort" && scene.Lord.Identity?.mother == me.Identity.id ? 1f : 0f;
            case "heirmine":
                return scene.Realm != null && KinRoster.Children(me.Identity).Any(child => child.id == (scene.Realm.GetHeirPerson().Identity?.id ?? -1L)) ? 1f : 0f;
            case "hereditary": return scene.Realm != null && Hereditary(scene.Realm) ? 1f : 0f;
            case "strongman": return scene.Empire?.GetPowerfulMinisterPerson().Alive == true ? 1f : 0f;
            case "frontier": return Frontier(scene.City) ? 1f : 0f;
            case "treasury": return scene.Realm?.GetMoney() ?? float.NaN;
            case "coffer": return scene.City != null ? scene.City.GetMoney() : float.NaN;
            case "mandate": return scene.Empire?.Mandate ?? float.NaN;
            case "vigor": return LifePalace(scene)?.vigor ?? float.NaN;
            case "stab":
                return scene.Ruler ? scene.Realm?.cities?.Count > 0 ? AverageStability(scene.Realm) : float.NaN
                    : scene.City != null ? CityStabilitySystem.State(scene.City)?.stability ?? 50f : float.NaN;
            case "pedigree": return ClanOf(me)?.gentry_pedigree ?? 0f;
            case "favor":
                return scene.Role switch
                {
                    "consort" => LifePalace(scene) is { } palace ? palace.love.TryGetValue(me.Identity.id, out int love) ? love : 40f : float.NaN,
                    "prince" => PrinceBook.Of(me).favor, "gentry" => GentryBook.Of(me).favor, "general" => GeneralBook.Of(me).favor,
                    _ => clerk ? OfficialBook.Of(me).favor : LifeOwn(record, "favor")
                };
            case "loyalty": return scene.Role == "general" ? GeneralBook.Of(me).loyalty : LifeOwn(record, key);
            case "suspicion": return scene.Role == "general" ? GeneralBook.Of(me).suspicion : LifeOwn(record, key);
            case "army": return CorpsSystem.CorpsOf(me)?.strength ?? 0f;
            case "repute": return clerk ? OfficialBook.Of(me).repute : record.fame;
            case "heat":
                // 物议、风声：世家、官员记的是几件，折成百分
                return scene.Role == "gentry" ? Mathf.Clamp(GentryBook.Of(me).heat * 15f, 0f, 100f)
                    : clerk ? Mathf.Clamp(OfficialBook.Of(me).heat * 15f, 0f, 100f) : LifeOwn(record, key);
            default: return LifeOwn(record, key);
        }
    }

    // 花钱、得钱：君主动的是国库，数目随城数放大；旁人动的是自己的私囊
    private static int LifeMoney(LifeScene scene, float amount) =>
        scene.Ruler ? Mathf.RoundToInt(amount * Mathf.Max(1f, CityCount(scene.Realm) / 3f)) : Mathf.RoundToInt(amount);

    private static long LifePurse(LifeScene scene) => scene.Ruler ? scene.Realm?.GetMoney() ?? 0 : scene.Me.Money;

    private static void LifePay(LifeScene scene, float amount)
    {
        int money = LifeMoney(scene, amount);
        if (money == 0) return;
        if (scene.Ruler) scene.Realm?.AddMoney(money, money < 0 ? TreasuryCategory.Palace : TreasuryCategory.Gift);
        else scene.Me.AddMoney(money);
    }

    private static void LifeAdd(LifeScene scene, string key, float v, PersonView guest, string memory = null)
    {
        PersonView me = scene.Me;
        LifeRecord record = scene.Record;
        bool clerk = scene.Role == "official" && !scene.Ruler;
        float Up(float now) => Mathf.Clamp(now + v, 0f, 100f);
        switch (key)
        {
            case "money":
            case "treasury" when scene.Ruler: LifePay(scene, v); break;
            case "coffer": scene.City?.AddMoney(Mathf.RoundToInt(v), TreasuryCategory.Gift); break;
            case "renown": me.AddRenown(Mathf.RoundToInt(v)); break;
            case "fame": record.fame = Up(record.fame); break;
            case "allies": record.allies = Up(record.allies); break;
            case "retinue": record.retinue = Math.Max(0, record.retinue + Mathf.RoundToInt(v)); break;
            case "estate": record.estate = Math.Max(0, record.estate + Mathf.RoundToInt(v)); break;
            case "ap": record.ap = Math.Max(0, record.ap + Mathf.RoundToInt(v)); break;
            case "wen": case "wu": case "mou": case "de": LifeTeach(me, record, Array.IndexOf(LifeStatKeys, key), Mathf.RoundToInt(v)); break;
            case "feel": LifeFeel(scene, guest, Mathf.RoundToInt(v), memory); break;
            // 结怨、拜座主、收门生：记进真的个人恩怨(见 PersonalTieSystem)
            case "foe": PersonalTieSystem.MakeRivals(me, guest, PersonalTieSystem.CauseFavourite); break;
            case "amends": PersonalTieSystem.Reconcile(me.Identity, guest.Identity); break;
            case "patron": PersonalTieSystem.MakePatron(me, guest, PersonalTieSystem.CauseFavourite); break;
            case "protege": PersonalTieSystem.MakePatron(guest, me, PersonalTieSystem.CauseFavourite); break;
            // 拆来人的台
            case "guest_renown": if (guest.Exists) guest.AddRenown(Mathf.RoundToInt(v)); break;
            case "mandate": scene.Empire?.AddMandate(Mathf.RoundToInt(v)); break;
            case "vigor": if (LifePalace(scene) is { } body) body.vigor = Up(body.vigor); break;
            case "stab":
                if (scene.Ruler) foreach (City city in scene.Realm?.cities?.ToList() ?? new List<City>()) Stab(city, v);
                else Stab(scene.City, v);
                break;
            case "graft": Malady(scene.Empire, MaladySystem.Graft, v); break;
            case "favor":
                if (scene.Role == "consort" && LifePalace(scene) is { } palace)
                    palace.love[me.Identity.id] = Mathf.Clamp((palace.love.TryGetValue(me.Identity.id, out int love) ? love : 40) + Mathf.RoundToInt(v), 0, 100);
                else if (scene.Role == "prince") PrinceBook.Of(me).favor = Up(PrinceBook.Of(me).favor);
                else if (scene.Role == "gentry") GentryBook.Of(me).favor = Up(GentryBook.Of(me).favor);
                else if (scene.Role == "general") GeneralBook.Of(me).favor = Up(GeneralBook.Of(me).favor);
                else if (clerk) OfficialBook.Of(me).favor = Up(OfficialBook.Of(me).favor);
                else record.gauges["favor"] = Up(LifeOwn(record, "favor"));
                break;
            case "repute":
                if (clerk) OfficialBook.Of(me).repute = Up(OfficialBook.Of(me).repute);
                else record.fame = Up(record.fame);
                break;
            case "heat":
                int marks = v > 0f ? Mathf.CeilToInt(v / 15f) : Mathf.FloorToInt(v / 15f);
                if (scene.Role == "gentry") GentryBook.Of(me).heat = Math.Max(0, GentryBook.Of(me).heat + marks);
                else if (clerk) OfficialBook.Of(me).heat = Math.Max(0, OfficialBook.Of(me).heat + marks);
                else record.gauges["heat"] = Up(LifeOwn(record, "heat"));
                break;
            case "loyalty" when scene.Role == "general": GeneralBook.Of(me).loyalty = Up(GeneralBook.Of(me).loyalty); break;
            case "suspicion" when scene.Role == "general": GeneralBook.Of(me).suspicion = Up(GeneralBook.Of(me).suspicion); break;
            case "merit":
                if (scene.Role == "general") GeneralBook.Of(me).merit += Mathf.RoundToInt(v);
                else if (scene.Role == "prince") PrinceBook.Of(me).merit += Mathf.RoundToInt(v);
                else if (scene.Role == "gentry") GentryBook.Of(me).merit += Mathf.RoundToInt(v);
                else me.AddRenown(Mathf.RoundToInt(v * 10f));
                break;
            case "org": if (CorpsSystem.CorpsOf(me) is { } corps) corps.org = Mathf.Clamp(corps.org + v, 0f, 100f); break;
            // 添丁(后宫)：v 是机会
            case "child":
                if (scene.Role == "consort" && scene.Lord.Identity != null && UnityEngine.Random.value < v &&
                    VirtualGenealogySystem.AddRoyalChild(scene.Lord.Identity, me.Identity, scene.Realm?.capital))
                {
                    string born = LM.Get("life_log_child");
                    LifeLog(record, born);
                    Notify(scene.Seat, born, "court");
                }
                break;
            default: record.gauges[key] = Up(LifeOwn(record, key)); break;
        }
    }

    // 长本事：皇子、世家子弟、边将的四才记在各自的册子上，同时改；教养记在这边，换了身份还在
    private static void LifeTeach(PersonView person, LifeRecord record, int index, int points)
    {
        if (index < 0 || record == null || person.Identity == null) return;
        record.taught[index] = Mathf.Clamp(record.taught[index] + points, -20, 40);
        long kin = person.Identity.id;
        int Up(int now) => Mathf.Clamp(now + points, 5, 95);
        if (PrinceBook.Records.TryGetValue(kin, out PrinceRecord p) && p.wen >= 0)
            _ = index switch { 0 => p.wen = Up(p.wen), 1 => p.wu = Up(p.wu), 2 => p.mou = Up(p.mou), _ => p.de = Up(p.de) };
        if (GentryBook.Records.TryGetValue(kin, out GentryRecord g) && g.wen >= 0)
            _ = index switch { 0 => g.wen = Up(g.wen), 1 => g.wu = Up(g.wu), 2 => g.mou = Up(g.mou), _ => g.de = Up(g.de) };
        if (GeneralBook.Records.TryGetValue(kin, out GeneralRecord j) && j.wen >= 0)
            _ = index switch { 0 => j.wen = Up(j.wen), 1 => j.wu = Up(j.wu), 2 => j.mou = Up(j.mou), _ => j.de = Up(j.de) };
    }

    // ───────── 人情 ─────────
    private static float LifeFeeling(LifeRecord record, long kin) => record.feel.TryGetValue(kin, out float value) ? value : 0f;

    private static void LifeFeel(LifeScene scene, PersonView guest, int delta, string memory)
    {
        long kin = guest.Identity?.id ?? -1L;
        if (kin <= 0 || delta == 0) return;
        LifeRecord record = scene.Record;
        float before = LifeFeeling(record, kin), now = Mathf.Clamp(before + delta, -100f, 100f);
        record.feel[kin] = now;
        if (!string.IsNullOrEmpty(memory))
        {
            record.memories.Insert(0, new LifeMemory { who = kin, text = memory, delta = delta, year = Date.getCurrentYear() });
            int max = LifeStoryRules.Config.memory_max;
            if (record.memories.Count > max) record.memories.RemoveRange(max, record.memories.Count - max);
        }
        // 恨到头：真的结仇
        float line = LifeStoryRules.Config.foe_line;
        if (before > line && now <= line) PersonalTieSystem.MakeRivals(scene.Me, guest, PersonalTieSystem.CauseFavourite);
    }

    private static readonly string[] LifeWants = { "power", "wealth", "fame", "kin", "peace", "revenge" };
    private static readonly string[] LifeFears = { "purge", "poverty", "shame", "childless", "war", "death" };

    private static string LifeWant(PersonView person) =>
        person.HasTrait("ambitious") ? "power" : person.HasTrait("greedy") ? "wealth"
            : LifeWants[(int)((uint)(person.Identity.id * 2654435761L) % (uint)LifeWants.Length)];

    private static string LifeFear(PersonView person) => LifeFears[(int)((uint)(person.Identity.id * 40503L + 7) % (uint)LifeFears.Length)];

    // 身边的人：来客、主君、结过仇认过门的、记得事的、亲属
    private const int LifeCircleLeast = 6;

    private static List<(PersonView person, string tie)> LifeCircle(LifeScene scene)
    {
        var list = new List<(PersonView person, string tie)>();
        PersonalClanIdentity self = scene.Me.Identity;
        var seen = new HashSet<long> { self.id };
        void Take(PersonView person, string tie)
        {
            if (person.Alive && person.Identity != null && list.Count < 14 && seen.Add(person.Identity.id)) list.Add((person, tie));
        }
        Take(scene.Lord, scene.Role == "consort" ? scene.Lord.Identity?.mother == self.id ? "child" : "husband" : scene.Role == "prince" ? "father" : "lord");
        foreach (PersonalTie tie in (self.ties ?? new List<PersonalTie>()).Where(tie => tie != null).ToList())
            Take(LifeOf(tie.other), tie.kind == PersonalTieSystem.Rival ? "rival" : tie.kind == PersonalTieSystem.Patron ? "patron" : "protege");
        if (self.hasLover()) Take(LifeOf(self.lover.identity), "spouse");
        foreach (PersonalClanIdentity child in KinRoster.Children(self).Where(child => child.is_alive).Take(4)) Take(PersonView.Of(child), "child");
        if (scene.Role == "consort") foreach (PersonView other in Consorts(scene.Lord).Take(4)) Take(other, "peer");
        if (scene.Role == "prince") foreach (PersonView brother in Brothers(scene.Lord).Take(4)) Take(brother, "sibling");
        if (scene.Record.arc is { who: > 0 } arc) Take(LifeOf(arc.who), "known");
        foreach (long kin in scene.Record.memories.Select(memory => memory.who).Distinct().Take(6).ToList()) Take(LifeOf(kin), "known");
        if (scene.Ruler) foreach (PersonView minister in Ministers(scene.Seat, scene.Me).Take(4)) Take(minister, "minister");
        foreach (PersonalClanIdentity sibling in KinRoster.Siblings(self).Where(sibling => sibling is { is_alive: true }).Take(3)) Take(PersonView.Of(sibling), "sibling");
        // 亲故少的：补上同族长辈与本国各城的长官(大城在前)，不至于无人可交
        if (!scene.Ruler && list.Count < LifeCircleLeast && self._specificClan != null)
            foreach (PersonalClanIdentity kin in KinRoster.Lineage(self._specificClan).Where(kin => kin is { is_alive: true } && KinRoster.Adult(kin))
                         .OrderByDescending(kin => PersonView.Of(kin).Age).ThenBy(kin => kin.id).Take(3).ToList())
                Take(PersonView.Of(kin), "kinsman");
        if (!scene.Ruler && scene.Role != "consort" && list.Count < LifeCircleLeast && scene.Realm?.cities != null)
            foreach (City city in scene.Realm.cities.Where(city => city?.data != null && !city.isRekt() && city.HasLeaderPerson())
                         .OrderByDescending(city => city == scene.City).ThenByDescending(city => city.getPopulationPeople()).Take(3).ToList())
                Take(city.LeaderPerson(), "governor");
        return list;
    }

    private static JArray LifePeopleJson(LifeScene scene)
    {
        LifeStoryConfig rules = LifeStoryRules.Config;
        return new JArray(LifeCircle(scene).Select(row =>
        {
            long kin = row.person.Identity.id;
            return new JObject
            {
                ["kin"] = kin.ToString(), ["name"] = row.person.Name, ["age"] = Math.Max(0, row.person.Age), ["look"] = Look(row.person, scene.Realm),
                ["tie"] = LM.Get("life_tie_" + row.tie), ["feel"] = Mathf.RoundToInt(LifeFeeling(scene.Record, kin)), ["want"] = LM.Get("life_want_" + LifeWant(row.person)),
                ["fear"] = LM.Get("life_fear_" + LifeFear(row.person)), ["allied"] = scene.Record.done.ContainsKey("ally:" + kin),
                ["need"] = rules.ally_need, ["gift"] = LifeMoney(scene, rules.gift_money), ["odds"] = Mathf.RoundToInt(LifeSchemeOdds(scene, row.person) * 100f),
                ["mem"] = new JArray(scene.Record.memories.Where(memory => memory.who == kin).Take(4)
                    .Select(memory => new JObject { ["y"] = memory.year, ["t"] = memory.text, ["d"] = memory.delta }))
            };
        }));
    }

    private static float LifeSchemeOdds(LifeScene scene, PersonView person) =>
        LifeStoryRules.Odds(LifeStoryRules.Config, LifeStoryRules.Config.scheme_odds, LifeStats(scene)[2], 50f - Mathf.Min(40f, person.Renown / 10f) + scene.Record.allies / 3f);

    private static void LifeDeal(LifeScene scene, string what, long kin)
    {
        LifeStoryConfig rules = LifeStoryRules.Config;
        LifeRecord record = scene.Record;
        PersonView person = LifeCircle(scene).Select(row => row.person).FirstOrDefault(found => found.Identity?.id == kin);
        if (!person.Alive || record.ap <= 0) return;
        string text;
        switch (what)
        {
            case "talk":
                LifeFeel(scene, person, Math.Max(1, rules.talk_gain + (LifeStats(scene)[3] - 50) / 10), null);
                text = string.Format(LM.Get("life_deal_talk"), person.Name);
                break;
            case "gift":
                int cost = LifeMoney(scene, rules.gift_money);
                if (LifePurse(scene) < cost) return;
                LifePay(scene, -rules.gift_money);
                person.AddMoney(rules.gift_money);
                LifeFeel(scene, person, LifeWant(person) == "wealth" ? rules.gift_gain * 3 / 2 : rules.gift_gain, LM.Get("life_mem_gift"));
                text = string.Format(LM.Get("life_deal_gift"), person.Name, cost);
                break;
            case "ally":
                if (LifeFeeling(record, kin) < rules.ally_need || record.done.ContainsKey("ally:" + kin)) return;
                record.done["ally:" + kin] = MonthNow();
                record.allies = Mathf.Clamp(record.allies + rules.ally_gain, 0f, 100f);
                LifeFeel(scene, person, 10, LM.Get("life_mem_ally"));
                // 名望高的一方作座主
                if (person.Renown >= scene.Me.Renown) PersonalTieSystem.MakePatron(scene.Me, person, PersonalTieSystem.CauseFavourite);
                else PersonalTieSystem.MakePatron(person, scene.Me, PersonalTieSystem.CauseFavourite);
                text = string.Format(LM.Get("life_deal_ally"), person.Name);
                break;
            default:
                bool won = UnityEngine.Random.value < LifeSchemeOdds(scene, person);
                if (won) person.AddRenown(-Math.Max(20, person.Renown / 4));
                record.fame = Mathf.Clamp(record.fame + (won ? 3f : -8f), 0f, 100f);
                LifeFeel(scene, person, won ? -10 : -45, won ? null : LM.Get("life_mem_scheme"));
                text = string.Format(LM.Get(won ? "life_deal_scheme_w" : "life_deal_scheme_l"), person.Name);
                break;
        }
        record.ap--;
        LifeLog(record, text);
        Notify(scene.Seat, text, "court");
    }

    // ───────── 故事 ─────────
    private static LifeStory LifeStoryOf(string id) => LifeStoryRules.Config.stories.FirstOrDefault(story => story.id == id);

    private static void LifeStoryMonth(LifeScene scene, int month)
    {
        LifeStoryConfig rules = LifeStoryRules.Config;
        LifeRecord record = scene.Record;
        if (!scene.Me.Adult) return;
        if (record.arc != null)
        {
            LifeStory running = LifeStoryOf(record.arc.id);
            // 规则里删了的、来人已死的：就此作罢
            if (running == null || !running.stages.ContainsKey(record.arc.stage) || record.arc.who > 0 && !LifeOf(record.arc.who).Alive) LifeEndArc(record, month);
            // 久久不决：按最末一样办
            else if (month - record.arc.since >= rules.expire_months) LifeChoose(scene, running.stages[record.arc.stage].opts.Last().id);
            return;
        }
        if (record.arcNext == int.MinValue) record.arcNext = month;
        // 头一件不等；往后每月碰碰运气
        if (month < record.arcNext || record.deeds > 0 && UnityEngine.Random.value >= rules.chance) return;
        LifeStory story = LifeStoryRules.Pick(rules.stories, scene.Role, month, record.done, key => LifeGauge(scene, key), UnityEngine.Random.value);
        if (story == null) return;
        var arc = new LifeArc { id = story.id, stage = "a", since = month };
        if (!LifeCast(scene, story.stages["a"].who ?? story.who, arc)) return;
        record.arc = arc;
        record.beats.Clear();
        Notify(scene.Seat, string.Format(LM.Get("life_notify"), LifeGuestName(arc), LifeText(scene, "life_s_" + story.id)), "court");
    }

    private static void LifeEndArc(LifeRecord record, int month)
    {
        if (record.arc != null) record.done[record.arc.id] = month;
        record.arc = null;
        record.arcNext = month + LifeStoryRules.Config.gap_months;
    }

    // 来的是谁："peer|npc:elder" 依次试；same 是上一步那位；npc 是没有真人的(医官、商人……)。定不下来就不演这一件
    private static bool LifeCast(LifeScene scene, string who, LifeArc arc)
    {
        foreach (string option in (string.IsNullOrEmpty(who) ? "npc:clerk" : who).Split('|'))
        {
            if (option == "same")
            {
                if (arc.who > 0 || arc.npc != null) return true;
                continue;
            }
            if (option.StartsWith("npc:", StringComparison.Ordinal))
            {
                arc.who = -1;
                arc.npc = option.Substring(4);
                return true;
            }
            PersonView person = LifeFind(scene, option);
            if (!person.Alive || person.Identity == null || person.Identity.id == scene.Me.Identity.id) continue;
            arc.who = person.Identity.id;
            arc.npc = null;
            return true;
        }
        return false;
    }

    private static PersonView LifeFind(LifeScene scene, string who)
    {
        PersonalClanIdentity self = scene.Me.Identity;
        LifeRecord record = scene.Record;
        bool Fit(PersonView person) => person.Alive && person.Adult && person.Identity != null && person.Identity.id != self.id;
        PersonView Any(IEnumerable<PersonView> people)
        {
            List<PersonView> fit = people.Where(Fit).ToList();
            return fit.Count == 0 ? default : fit[UnityEngine.Random.Range(0, fit.Count)];
        }
        switch (who)
        {
            case "lord": return scene.Lord;
            case "rival":
                PersonView hated = record.feel.Where(pair => pair.Value <= -20f).OrderBy(pair => pair.Value).Select(pair => LifeOf(pair.Key)).FirstOrDefault(Fit);
                return hated.Exists ? hated : Any((self.ties ?? new List<PersonalTie>()).Where(tie => tie?.kind == PersonalTieSystem.Rival).Select(tie => LifeOf(tie.other)));
            case "friend": return record.feel.Where(pair => pair.Value >= 20f).OrderByDescending(pair => pair.Value).Select(pair => LifeOf(pair.Key)).FirstOrDefault(Fit);
            case "spouse": return self.hasLover() ? LifeOf(self.lover.identity) : default;
            case "child": return KinRoster.Children(self).Select(PersonView.Of).Where(child => child.Alive && child.Age is >= 6 and <= 16).OrderByDescending(child => child.Age).FirstOrDefault();
            case "kin": return Any(KinRoster.Siblings(self).Where(sibling => sibling != null).Select(PersonView.Of));
            case "peer":
                return scene.Role switch
                {
                    "consort" => Any(Consorts(scene.Lord)), "prince" => Any(Brothers(scene.Lord)), _ => scene.Ruler ? Any(Ministers(scene.Seat, scene.Me)) : Any(LifeHeads(scene))
                };
            case "minister":
                return scene.Ruler ? Any(Ministers(scene.Seat, scene.Me)) : scene.Empire != null ? Any(CourtOffices(scene.Empire).Select(office => office.GetHolder())) : default;
            case "strongman": return scene.Empire?.GetPowerfulMinisterPerson() ?? default;
            case "general": return scene.Realm == null ? default : Any(CorpsSystem.Of(scene.Realm).Where(CorpsSystem.HasGeneral).Select(CorpsSystem.GeneralView));
            case "consort": return scene.Ruler ? Any(Consorts(scene.Me)) : default;
            case "foreign":
                return scene.Realm == null ? default : Any(World.world.kingdoms.Where(kingdom => kingdom?.data != null && kingdom.isAlive() && !kingdom.wild &&
                    kingdom != scene.Realm && (scene.Empire == null || kingdom.GetEmpire() != scene.Empire)).OrderByDescending(kingdom => kingdom.isEnemy(scene.Realm))
                    .Take(6).Select(kingdom => kingdom.RulerPerson()));
            default: return default;
        }
    }

    // 同国别城的长官
    private static IEnumerable<PersonView> LifeHeads(LifeScene scene) =>
        (scene.Realm?.cities?.ToList() ?? new List<City>()).Where(city => city?.data != null && city != scene.City).Take(12).Select(city => CityHead(city, true));

    private static string LifeGuestName(LifeArc arc) => arc.who > 0 ? LifeOf(arc.who).Name : LM.Get("life_npc_" + arc.npc);

    // 没有真人的来客照说法配一身穿戴
    private static string LifeGuestLook(LifeScene scene, LifeArc arc)
    {
        if (arc.who > 0) return Look(LifeOf(arc.who), scene.Realm);
        string role = arc.npc is "captain" or "scout" ? "general" : arc.npc is "envoy" or "clerk" or "censor" ? "minister" : "commoner";
        return LookText(arc.npc != "maid", arc.npc is "elder" or "monk" ? 58 : 34, role, scene.Realm);
    }

    private static string LifeText(LifeScene scene, string key) => CourtCustoms.Text(key, scene.Empire);

    // {0} 本人、{1} 来人、{2} 主君、{3} 城、{4} 国
    private static string LifeSay(LifeScene scene, LifeArc arc, string key) =>
        string.Format(LifeText(scene, key), scene.Me.Name, LifeGuestName(arc), scene.Lord.Exists ? scene.Lord.Name : LM.Get("life_nolord"),
            scene.City?.GetCityName() ?? "", NameOf(scene.Realm));

    private static string LifeNeed(string name, string value, bool less = false) => string.Format(LM.Get(less ? "life_need_less" : "life_need"), LM.Get("life_g_" + name), value);

    private static string LifeBlocked(LifeScene scene, LifeOption option)
    {
        float Read(string key) => LifeGauge(scene, key);
        string miss = option.need.FirstOrDefault(term => !LifeStoryRules.Met(term, Read));
        if (miss != null)
        {
            (string name, string op, float value) = LifeStoryRules.Parse(miss);
            return LifeNeed(name, value.ToString("0"), op.StartsWith("<", StringComparison.Ordinal));
        }
        foreach (KeyValuePair<string, float> cost in option.cost)
        {
            float want = cost.Key == "money" ? LifeMoney(scene, cost.Value) : cost.Value;
            if (Read(cost.Key) < want) return LifeNeed(cost.Key, want.ToString("0"));
        }
        return null;
    }

    private static float LifeOdds(LifeScene scene, LifeOption option)
    {
        int stat = option.stat == null ? 50 : LifeStats(scene)[Math.Max(0, Array.IndexOf(LifeStatKeys, option.stat))];
        return LifeStoryRules.Odds(LifeStoryRules.Config, option.odds, stat, option.by == null ? float.NaN : LifeGauge(scene, option.by));
    }

    private static void LifeChoose(LifeScene scene, string choice)
    {
        LifeRecord record = scene.Record;
        LifeArc arc = record.arc;
        LifeStory story = arc == null ? null : LifeStoryOf(arc.id);
        if (story == null || !story.stages.TryGetValue(arc.stage, out LifeStage stage)) return;
        LifeOption option = stage.opts.FirstOrDefault(found => found.id == choice);
        int month = MonthNow();
        // 还没到下一步的日子
        if (option == null || month < arc.since) return;
        bool lapsed = month - arc.since >= LifeStoryRules.Config.expire_months;
        if (!lapsed && LifeBlocked(scene, option) != null) return;
        PersonView guest = arc.who > 0 ? LifeOf(arc.who) : default;
        bool won = UnityEngine.Random.value < LifeOdds(scene, option);
        string key = "life_s_" + arc.id + "_" + arc.stage + "_" + option.id;
        string label = LifeSay(scene, arc, key), text = LifeSay(scene, arc, key + (won ? "_w" : "_l"));
        if (!lapsed)
            foreach (KeyValuePair<string, float> cost in option.cost) LifeAdd(scene, cost.Key, -cost.Value, guest);
        Dictionary<string, float> gains = won ? option.win : option.lose;
        foreach (KeyValuePair<string, float> gain in gains) LifeAdd(scene, gain.Key, gain.Value, guest, LifeText(scene, "life_s_" + arc.id) + " · " + label);
        record.deeds++;
        record.beats.Add(label);
        record.outcome = text;
        record.outcomeWon = won;
        record.outcomeGain = new Dictionary<string, float>(gains);
        LifeLog(record, text);
        Notify(scene.Seat, text, "court");
        string next = won ? option.next : option.fail;
        if (next != null && story.stages.TryGetValue(next, out LifeStage then))
        {
            var step = new LifeArc { id = arc.id, stage = next, since = month + Math.Max(0, then.wait), who = arc.who, npc = arc.npc };
            if (LifeCast(scene, then.who ?? "same", step))
            {
                record.arc = step;
                return;
            }
        }
        LifeEndArc(record, month);
    }

    // 添减的几样(结怨、拜门是有或没有，不写数)
    private static JArray LifeGains(Dictionary<string, float> gains) => new(gains.Select(pair =>
    {
        var item = new JObject { ["k"] = pair.Key, ["n"] = LM.Get("life_g_" + pair.Key) };
        if (pair.Key is not ("foe" or "amends" or "patron" or "protege")) item["v"] = Math.Round(pair.Key == "child" ? pair.Value * 100f : pair.Value, 1);
        return item;
    }));

    private static JObject LifeArcJson(LifeScene scene)
    {
        LifeArc arc = scene.Record.arc;
        LifeStory story = arc == null ? null : LifeStoryOf(arc.id);
        if (story == null || !story.stages.TryGetValue(arc.stage, out LifeStage stage)) return null;
        var json = new JObject
        {
            ["id"] = arc.id, ["title"] = LifeText(scene, "life_s_" + arc.id), ["beats"] = new JArray(scene.Record.beats.Cast<object>().ToArray()),
            ["bg"] = stage.bg ?? story.bg, ["step"] = scene.Record.beats.Count + 1, ["steps"] = LifeDepth(story)
        };
        int month = MonthNow();
        // 下一步还没到日子：只说还有几个月
        if (month < arc.since)
        {
            json["wait"] = arc.since - month;
            return json;
        }
        json["guest"] = new JObject
        {
            ["kin"] = arc.who > 0 ? arc.who.ToString() : "npc" + arc.npc, ["name"] = LifeGuestName(arc), ["look"] = LifeGuestLook(scene, arc),
            ["face"] = LM.Get("life_face_" + (stage.face ?? story.face)), ["feel"] = Mathf.RoundToInt(LifeFeeling(scene.Record, arc.who)), ["real"] = arc.who > 0
        };
        json["say"] = LifeSay(scene, arc, "life_s_" + arc.id + "_" + arc.stage);
        json["left"] = Math.Max(0, LifeStoryRules.Config.expire_months - (month - arc.since));
        json["opts"] = new JArray(stage.opts.Select(option =>
        {
            float odds = LifeOdds(scene, option);
            var item = new JObject
            {
                ["id"] = option.id, ["label"] = LifeSay(scene, arc, "life_s_" + arc.id + "_" + arc.stage + "_" + option.id), ["win"] = LifeGains(option.win),
                ["cost"] = new JArray(option.cost.Select(cost => new JObject
                {
                    ["k"] = cost.Key, ["n"] = LM.Get("life_g_" + cost.Key), ["v"] = cost.Key == "money" ? LifeMoney(scene, cost.Value) : cost.Value
                }))
            };
            if (odds < 1f)
            {
                item["odds"] = Mathf.RoundToInt(odds * 100f);
                item["lose"] = LifeGains(option.lose);
            }
            if (LifeBlocked(scene, option) is string off) item["off"] = off;
            return item;
        }));
        return json;
    }

    // 这件事最长走几步(页面的进度格)
    private static int LifeDepth(LifeStory story)
    {
        int Walk(string stage, int deep)
        {
            if (stage == null || deep > 6 || !story.stages.TryGetValue(stage, out LifeStage found)) return 0;
            return 1 + found.opts.Select(option => Math.Max(Walk(option.next, deep + 1), Walk(option.fail, deep + 1))).DefaultIfEmpty(0).Max();
        }
        return Walk("a", 0);
    }
}
