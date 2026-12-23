using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 身份玩法的进身之路(用户 2026-12-16 "那他们都怎么做大做强呢""比如我想当皇帝从城主做起怎么办"，底子见 TerminalHost.Life)：
//   · 割据：据一城 → 养部曲、聚人望 → 自立为君 → 并到数城 → 称帝；
//   · 权臣：入朝 → 结党 → 受禅(扶新君的是自己)；
//   · 兵权：领一军 → 收军心 → 举兵(边将的自立) → 称帝；
//   · 后宫：得宠 → 有子 → 子为储君 → 子即位，临朝或交给儿子接着走；皇子：圣心、党羽、储位、登极。
// 每一步都是世界里的真事(真官职、真军、真立国)，做成了席位照真实身份转过去。数值在 LifeStories.json
public static partial class TerminalHost
{
    private sealed class LifeStep
    {
        public string Key;
        public bool Done;
        // 这一步差什么：读数、要到多少
        public List<(string key, float goal)> Needs = new();
        // 点了就办的事(为空是没有一步到位的办法，靠经营与故事攒)
        public string Act;
        public float Odds = 1f;
        public string Off;
        // 说明换一句(同一步有两种办法时)
        public string How;
    }

    private static LifeStep Step(string key, bool done, string act = null, params (string key, float goal)[] needs) =>
        new() { Key = key, Done = done, Act = act, Needs = needs.ToList() };

    private static List<(string key, List<LifeStep> steps)> LifePaths(LifeScene scene)
    {
        LifeStoryConfig c = LifeStoryRules.Config;
        var paths = new List<(string key, List<LifeStep> steps)>();
        bool modern = LifeGauge(scene, "modern") > 0f;
        int cities = scene.Ruler ? CityCount(scene.Realm) : 0;
        LifeStep Expand() => Step("expand", scene.Ruler && cities >= c.lord_cities, null, ("cities", c.lord_cities));
        LifeStep Crown()
        {
            LifeStep step = Step("crown", scene.Role == "emperor", scene.Ruler ? "crown" : null);
            if (scene.Role is "king" or "lord")
            {
                if (scene.Realm.GetEmpire() != null) step.Off = LM.Get("life_off_member");
                else if (!EmpireCraftKingdomBehCheckEmpire.CanStartEmpireFormation(scene.Realm)) step.Off = Words(EmpireFormationService.Diagnose(scene.Realm));
            }
            return step;
        }
        // 名分：占住一块王国法理的大半城池就能取，有了才称得了帝(城邦共和不用)
        LifeStep Title()
        {
            bool titled = scene.Ruler && (scene.Realm.HasMainTitle() || CityStateService.IsCityState(scene.Realm));
            if (titled || !scene.Ruler) return Step("title", titled);
            KingdomTitle title = LifeTitleGoal(scene.Realm);
            if (title == null) return new LifeStep { Key = "title", Off = LM.Get("life_off_notitle") };
            LifeStep step = Step("title", false, "title", ("titled", LifeTitleNeed(title)));
            step.How = string.Format(LM.Get("life_step_title_need"), title.data.name, LifeTitleNeed(title));
            return step;
        }
        LifeStep Secede()
        {
            LifeStep step = Step("secede", scene.Ruler, "secede", ("retinue", c.secede_retinue), ("fame", c.secede_fame), ("money", c.secede_money));
            step.Odds = LifeSecedeOdds(scene);
            if (CityLeaders.CityOf(scene.Me) == null) step.Off = LM.Get("life_off_nocity");
            return step;
        }
        LifeStep Court() => Step("court", scene.Role == "official", "court", ("fame", c.court_fame), ("money", c.court_money));
        LifeStep Usurp()
        {
            LifeStep step = Step("usurp", scene.Role == "emperor", "usurp", ("allies", c.usurp_allies), ("fame", c.usurp_fame));
            step.Odds = LifeUsurpOdds(scene);
            if (scene.Role != "official" || scene.Seat.Held) step.Off = LM.Get("life_off_nocourt");
            else if (UnificationSystem.InGrace(scene.Empire?.CoreKingdom)) step.Off = LM.Get("life_off_grace");
            return step;
        }
        switch (scene.Role)
        {
            case "emperor":
                paths.Add(("unify", new List<LifeStep>
                {
                    Step("people", LifeGauge(scene, "stab") >= 60f, null, ("stab", 60f)), Step("mandate", LifeGauge(scene, "mandate") >= 70f, null, ("mandate", 70f)),
                    Step("tianxia", TianxiaSystem.Holder(TianxiaSystem.LeadOf(scene.City)) == scene.Realm)
                }));
                break;
            case "king":
            case "lord":
                paths.Add(("realm", new List<LifeStep> { Expand(), Step("free", scene.Realm.GetEmpire() == null && !EmpireFormationService.IsSubject(scene.Realm)), Title(), Crown() }));
                break;
            case "consort":
                bool dowager = LifeGauge(scene, "dowager") > 0f;
                LifeStep heir = Step("setheir", dowager || LifeGauge(scene, "heirmine") > 0f, "setheir", ("favor", 80f), ("allies", 40f));
                if (LifeGauge(scene, "sons") <= 0f) heir.Off = LM.Get("life_off_noson");
                else if (!Hereditary(scene.Realm)) heir.Off = LM.Get("life_off_elective");
                paths.Add(("harem", new List<LifeStep>
                {
                    Step("love", dowager || LifeGauge(scene, "favor") >= 70f, null, ("favor", 70f)), Step("son", dowager || LifeGauge(scene, "sons") > 0f, null, ("sons", 1f)),
                    heir, Step("dowager", dowager)
                }));
                break;
            case "prince":
                bool crowned = scene.Realm != null && scene.Realm.GetHeirPerson().Identity?.id == scene.Me.Identity.id;
                paths.Add(("prince", new List<LifeStep>
                {
                    Step("love", crowned || LifeGauge(scene, "favor") >= 70f, null, ("favor", 70f)), Step("party", crowned || LifeGauge(scene, "allies") >= 40f, null, ("allies", 40f)),
                    Step("crownprince", crowned), Step("throne", false)
                }));
                break;
        }
        if (scene.Ruler && scene.Role != "official" || scene.Role == "consort") return paths;
        // 割据
        if (!scene.Seat.Held)
        {
            LifeStep post = Step("post", CityLeaders.CityOf(scene.Me) != null, "post", ("fame", c.court_fame / 2f), ("money", c.court_money / 2f));
            if (!post.Done && LifeOpenCity(scene) == null)
            {
                // 没有出缺的：挤走一位现任，花费加倍，未必挤得动
                City rival = LifeRivalCity(scene);
                if (rival == null) post.Off = LM.Get("life_off_nopost");
                else
                {
                    post.Needs = new List<(string key, float goal)> { ("fame", c.court_fame / 2f), ("money", c.court_money) };
                    post.Odds = LifeOustOdds(scene);
                    post.How = string.Format(LM.Get("life_step_post_oust"), rival.GetCityName(), rival.LeaderPerson().Name);
                }
            }
            paths.Add(("warlord", new List<LifeStep> { post, Secede(), Expand(), Title(), Crown() }));
        }
        // 兵权
        if (CorpsSystem.Enabled && scene.Me.Male)
        {
            bool leads = CorpsSystem.CorpsOf(scene.Me) != null;
            LifeStep corps = Step("corps", leads, "corps", ("retinue", c.corps_retinue), ("fame", c.corps_fame));
            if (scene.Role == "prince") corps.Off = LM.Get("life_off_prince");
            LifeStep heart = Step("heart", scene.Role == "general" && LifeGauge(scene, "loyalty") >= 60f, null, ("loyalty", 60f));
            // 统领的自立在「兵权」页上办(看军心、牙兵)
            LifeStep rise = Step("rise", scene.Ruler);
            paths.Add(("soldier", new List<LifeStep> { corps, heart, rise, Expand(), Title(), Crown() }));
        }
        // 权臣：有朝廷的国才有，共和、现代靠选举
        if (scene.Empire != null && !modern && scene.Role != "prince" && !scene.Seat.Held)
            paths.Add(("minister", new List<LifeStep> { Court(), Step("party", LifeGauge(scene, "allies") >= c.usurp_allies, null, ("allies", c.usurp_allies)), Usurp() }));
        return paths;
    }

    private static JArray LifePathsJson(LifeScene scene) => new(LifePaths(scene).Select(path =>
    {
        // 眼下这一步：头一个没做到的
        int at = path.steps.FindIndex(step => !step.Done);
        return new JObject
        {
            ["id"] = path.key, ["name"] = LifeText(scene, "life_path_" + path.key), ["at"] = at < 0 ? path.steps.Count : at,
            ["steps"] = new JArray(path.steps.Select((step, i) =>
            {
                var json = new JObject { ["id"] = step.Key, ["name"] = LifeText(scene, "life_step_" + step.Key), ["done"] = step.Done || at < 0 || i < at };
                if (i != at) return json;
                json["hint"] = step.How ?? LifeText(scene, "life_step_" + step.Key + "_how");
                json["needs"] = new JArray(step.Needs.Select(need =>
                {
                    float now = LifeGauge(scene, need.key);
                    return new JObject
                    {
                        ["k"] = need.key, ["n"] = LM.Get("life_g_" + need.key), ["now"] = float.IsNaN(now) ? 0 : Mathf.FloorToInt(now), ["goal"] = Mathf.CeilToInt(need.goal)
                    };
                }));
                if (step.Off != null) json["off"] = step.Off;
                if (step.Act != null && step.Off == null && LifeShort(scene, step) is string gap) json["gap"] = gap;
                if (step.Act != null) json["act"] = step.Act;
                if (step.Odds < 1f) json["odds"] = Mathf.RoundToInt(step.Odds * 100f);
                return json;
            }))
        };
    }));

    // 头一样没够的
    private static string LifeShort(LifeScene scene, LifeStep step)
    {
        foreach ((string key, float goal) in step.Needs)
            if (!(LifeGauge(scene, key) >= goal)) return LifeNeed(key, goal.ToString("0"));
        return null;
    }

    private static float LifeSecedeOdds(LifeScene scene)
    {
        LifeStoryConfig c = LifeStoryRules.Config;
        float odds = c.secede_base + (scene.Record.retinue - c.secede_retinue) / 2000f + (scene.Record.fame - 40f) / 200f + scene.Record.allies / 400f;
        // 朝廷在打仗，顾不过来
        if (LifeGauge(scene, "war") > 0f) odds += 0.15f;
        return Mathf.Clamp(odds + (LifeStats(scene)[2] - 50) / 300f, 0.05f, 0.9f);
    }

    private static float LifeUsurpOdds(LifeScene scene)
    {
        LifeStoryConfig c = LifeStoryRules.Config;
        float odds = c.usurp_base + (scene.Record.allies - c.usurp_allies) / 60f + (LifeStats(scene)[2] - 50) / 200f + scene.Record.retinue / 4000f;
        if (scene.Empire != null) odds += (50f - scene.Empire.Mandate) / 200f;
        return Mathf.Clamp(odds, 0.05f, 0.85f);
    }

    // 谋得到的城：本国长官出缺、他任得了的(大城在前)
    private static City LifeOpenCity(LifeScene scene) =>
        scene.Realm?.cities?.Where(city => city?.data != null && !city.isRekt() && !city.HasLeaderPerson() && city.GetOffice()?.Accepts(scene.Me) == true)
            .OrderByDescending(city => city.getPopulationPeople()).FirstOrDefault();

    private static int LifeTitleHeld(Kingdom realm, KingdomTitle title) => title.city_list.Count(city => city?.kingdom == realm);

    // 同 GetControlledTitle 的算法：占到这块法理规定的份额
    private static int LifeTitleNeed(KingdomTitle title) => Math.Max(1, (int)Math.Ceiling(title.city_list.Count * title.data.title_controlled_rate));

    // 最近到手的一块法理：本国有城在内的，差得最少的在前，同样的先取都城所在
    private static KingdomTitle LifeTitleGoal(Kingdom realm)
    {
        if (realm?.cities == null) return null;
        KingdomTitle home = realm.capital?.GetTitle();
        return realm.cities.Select(city => city?.GetTitle()).Where(title => title?.data != null && !title.isRekt() && title.city_list.Count > 0).Distinct()
            .OrderBy(title => Math.Max(0, LifeTitleNeed(title) - LifeTitleHeld(realm, title))).ThenByDescending(title => title == home).ThenBy(title => title.id).FirstOrDefault();
    }

    // 挤得动的城：本国都城以外、现任不是别的席位领着的(小城在前)
    private static City LifeRivalCity(LifeScene scene) =>
        scene.Realm?.cities?.Where(city => city?.data != null && !city.isRekt() && city != scene.Realm.capital && city.HasLeaderPerson() &&
                !LifeTaken(city.LeaderPerson().Identity?.id ?? -1L, scene.Seat) && city.GetOffice()?.Accepts(scene.Me) == true)
            .OrderBy(city => city.getPopulationPeople()).ThenBy(city => city.getID()).FirstOrDefault();

    private static float LifeOustOdds(LifeScene scene) =>
        LifeStoryRules.OustOdds(LifeStoryRules.Config, LifeStats(scene)[2], scene.Record.fame, scene.Record.allies);

    private static void LifeRise(LifeScene scene, string act)
    {
        LifeStep step = LifePaths(scene).Select(path => path.steps.FirstOrDefault(found => !found.Done)).FirstOrDefault(found => found?.Act == act);
        if (step == null || step.Off != null || LifeShort(scene, step) != null) return;
        LifeStoryConfig c = LifeStoryRules.Config;
        LifeRecord record = scene.Record;
        PersonView me = scene.Me;
        string text = null;
        switch (act)
        {
            case "post":
            {
                City city = LifeOpenCity(scene);
                if (city == null)
                {
                    city = LifeRivalCity(scene);
                    if (city == null) return;
                    PersonView rival = city.LeaderPerson();
                    LifePay(scene, -c.court_money);
                    LifeFeel(scene, rival, c.oust_grudge, LM.Get("life_mem_oust"));
                    if (UnityEngine.Random.value >= step.Odds)
                    {
                        record.fame = Mathf.Max(0f, record.fame - c.oust_fame);
                        text = string.Format(LM.Get("life_rise_post_oust_fail"), me.Name, rival.Name, city.GetCityName());
                        break;
                    }
                    CityLeaders.Vacate(city);
                }
                else LifePay(scene, -c.court_money / 2f);
                city.GetOffice().SetPerson(me);
                bool seated = CityLeaders.CityOf(LifeOf(me.Identity.id)) == city;
                text = string.Format(LM.Get(seated ? "life_rise_post" : "life_rise_post_fail"), me.Name, city.GetCityName());
                break;
            }
            case "court":
            {
                LifePay(scene, -c.court_money);
                OfficeObject post = CourtOffices(scene.Empire).FirstOrDefault(office => !office.GetHolder().Exists && office.Accepts(me));
                if (post == null)
                {
                    // 眼下没有空缺：钱记在人情上，人望、党羽各长一点
                    record.allies = Mathf.Clamp(record.allies + 8f, 0f, 100f);
                    text = LifeText(scene, "life_rise_court_wait");
                    break;
                }
                // 入朝就卸下地方的官(一身不兼两任)
                if (CityLeaders.CityOf(me) is { } left) CityLeaders.Vacate(left);
                post.SetPerson(LifeOf(me.Identity.id));
                text = string.Format(LifeText(scene, "life_rise_court"), me.Name, OfficialPostName(post, null));
                break;
            }
            case "corps":
            {
                // 先接没有统领的军；都有主了，就拿部曲就地成一军
                CorpsData corps = FreeCorps(scene.Realm);
                if (corps == null && scene.City != null && scene.City.kingdom == scene.Realm)
                {
                    corps = CorpsSystem.RaiseStanding(scene.Realm, scene.City, record.retinue * LifeMenPerRetinue);
                    if (corps != null) record.retinue /= 3;
                }
                if (corps == null || !CorpsSystem.ChooseGeneral(scene.Realm, corps, me))
                {
                    text = LM.Get("terminal_general_no_free");
                    break;
                }
                text = string.Format(LM.Get("terminal_general_r_command"), TerminalIntel.Strip(CorpsSystem.Name(corps)));
                break;
            }
            case "secede":
                text = LifeSecede(scene, step.Odds);
                break;
            case "usurp":
                text = LifeUsurp(scene, step.Odds);
                break;
            case "setheir":
            {
                PersonView son = KinRoster.Children(me.Identity).Where(child => child.is_alive && KinRoster.Male(child)).Select(PersonView.Of)
                    .OrderByDescending(child => child.Age).FirstOrDefault();
                if (!son.Alive) return;
                // 夫君由别的席位领着：立谁为储是他的事
                if (TakenBy(scene.Lord.Id, scene.Seat) != null)
                {
                    text = LM.Get("life_rise_setheir_asked");
                    break;
                }
                scene.Realm.DesignateHeir(son);
                scene.Realm.SetHeir(son);
                LifeAdd(scene, "envy", 25f, default);
                text = string.Format(LifeText(scene, "life_rise_setheir"), son.Name);
                break;
            }
            case "title":
            {
                KingdomTitle goal = LifeTitleGoal(scene.Realm);
                List<KingdomTitle> taken = TitleHolders.Take(me);
                // 取到的不一定立为主法理(从旁人名下拿来的只记名)：占着大半城池的那一块立起来
                if (!scene.Realm.HasMainTitle() && goal != null && TitleHolders.Owns(me, goal)) scene.Realm.SetMainTitle(goal);
                text = scene.Realm.HasMainTitle()
                    ? string.Format(LM.Get("life_rise_title"), me.Name, scene.Realm.GetMainTitle().data.name)
                    : string.Format(LM.Get("life_rise_title_fail"), taken.FirstOrDefault()?.data.name ?? goal?.data.name ?? "");
                break;
            }
            case "crown":
                // 称帝走君主的谕令(见 TerminalHost.Decrees)
                Issue(scene.Seat, "empire", null, null);
                return;
        }
        if (text == null) return;
        LifeLog(record, text);
        Notify(scene.Seat, text, "court");
        // 得了官、领了军：席位当下就转成那一种
        if (act is "post" or "court" or "corps" && !scene.Seat.Held && scene.Seat.PrinceKin <= 0) LifeRoute(scene.Seat, LifeOf(me.Identity.id));
    }

    // 一名部曲拉得起多少兵
    private const int LifeMenPerRetinue = 10;

    // 据城自立：成了立国、部曲成军、与旧主开战；败了丢官、折一半部曲、与旧主结仇
    private static string LifeSecede(LifeScene scene, float odds)
    {
        PersonView me = scene.Me;
        LifeRecord record = scene.Record;
        City home = CityLeaders.CityOf(me);
        Kingdom origin = home?.kingdom;
        if (origin == null) return null;
        LifePay(scene, -LifeStoryRules.Config.secede_money);
        if (UnityEngine.Random.value >= odds)
        {
            record.retinue /= 2;
            record.fame = Mathf.Max(0f, record.fame - 15f);
            CityLeaders.Vacate(home);
            LifeFeel(scene, scene.Lord, -60, LM.Get("life_mem_secede"));
            return string.Format(LM.Get("life_rise_secede_fail"), me.Name, home.GetCityName());
        }
        CorpsData corps = CorpsSystem.CorpsOf(me);
        Kingdom rebel = RaiseBanner(home, me, origin);
        if (rebel == null)
        {
            LifePay(scene, LifeStoryRules.Config.secede_money);
            Notify(scene.Seat, LM.Get("terminal_general_rebel_forbidden"), "court");
            return null;
        }
        if (corps != null) CorpsSystem.Transfer(corps, origin, rebel, home);
        CorpsSystem.RaiseStanding(rebel, home, record.retinue * LifeMenPerRetinue);
        record.retinue /= 3;
        string history = string.Format(LM.Get("terminal_general_rebel_history"), me.Name, home.GetCityName(), NameOf(origin));
        EventRecorder.Record(origin, history, me);
        return history;
    }

    // 据一座城自成一国、与旧主开战(城主、边将的自立都走这里)：任一步不成就退回原样、返回空。不许自立的闸在 Found 里
    private static Kingdom RaiseBanner(City home, PersonView me, Kingdom origin)
    {
        string official = FactionRebelNaming.CityOfficialName(home, me);
        Kingdom rebel = KingdomFounding.Found(home, me, rebellion: true);
        if (rebel == null) return null;
        War war = rebel.StartLocalRebelling(EmpireWarType.地方叛乱, official: official) ? World.world.diplomacy.startWar(rebel, origin, WarTypeLibrary.rebellion) : null;
        if (war == null)
        {
            RebellionStartupService.RollbackCitySplit(home, origin, rebel);
            return null;
        }
        war.SetEmpireWarType(EmpireWarType.地方叛乱);
        war.data.name = string.Format(LM.Get("terminal_general_rebel_war"), home.GetCityName(), me.Name);
        return rebel;
    }

    // 受禅：旧君离位，自己坐上；成了照篡位算(积弊承接旧朝、至多 40，国号照篡位者定，见 Empire.NewEmperor)。败了下狱论死是律法的事，这里丢官、散党、结仇
    private static string LifeUsurp(LifeScene scene, float odds)
    {
        Empire empire = scene.Empire;
        Kingdom core = empire?.CoreKingdom;
        PersonView me = scene.Me, former = empire?.EmperorPerson ?? default;
        LifeRecord record = scene.Record;
        if (core == null || !former.Exists) return null;
        string old = TerminalIntel.Strip(empire.GetEmpireName() ?? "");
        bool seated = false;
        if (UnityEngine.Random.value < odds && TakenBy(former.Id, scene.Seat) == null)
        {
            PrinceStruggleSystem.Note(core, me.Body, PrinceStruggleSystem.NoteUsurp);
            KingdomRulers.Vacate(core);
            DynasticCycleSystem.Expect(empire, DynasticCycleSystem.Transition.Keep,
                () => FallenDynastySystem.Expect(empire, FallenDynastySystem.Mode.Abdication, () => KingdomRulers.Appoint(core, me)));
            seated = KingdomRulers.IsRulerOf(LifeOf(me.Identity.id), core);
            // 没坐上：请旧君复位
            if (!seated && !core.HasRulerPerson()) KingdomRulers.Appoint(core, LifeOf(former.Identity?.id ?? -1L));
        }
        if (!seated)
        {
            record.allies /= 3f;
            record.fame = Mathf.Max(0f, record.fame - 25f);
            if (me.GetOffice() is { } office) OfficialRelease(me, office);
            LifeFeel(scene, former, -80, LM.Get("life_mem_usurp"));
            return string.Format(LifeText(scene, "life_rise_usurp_fail"), me.Name);
        }
        string text = string.Format(LifeText(scene, "life_rise_usurp"), me.Name, former.Name, old);
        empire.RecordHistory(directContent: text, actorId: me.Id, kingdomId: core.id);
        return text;
    }

    // ───────── 经营 ─────────
    private static string LifeGrowOff(LifeScene scene, LifeGrow grow) =>
        scene.Me.Age < grow.min_age ? LM.Get("life_off_young") : scene.Record.ap < grow.ap ? LM.Get("terminal_prince_no_ap")
            : LifePurse(scene) < LifeMoney(scene, grow.money) ? LM.Get("terminal_prince_poor") : null;

    private static JArray LifeGrowJson(LifeScene scene) => new(LifeStoryRules.Config.grow.Select(pair =>
    {
        var json = new JObject { ["id"] = pair.Key, ["name"] = LM.Get("life_grow_" + pair.Key), ["cost"] = LifeMoney(scene, pair.Value.money), ["gain"] = LifeGains(pair.Value.gain) };
        if (LifeGrowOff(scene, pair.Value) is string off) json["off"] = off;
        return json;
    }));

    private static void LifeGrowAct(LifeScene scene, string id)
    {
        if (id == null || !LifeStoryRules.Config.grow.TryGetValue(id, out LifeGrow grow) || LifeGrowOff(scene, grow) != null) return;
        LifePay(scene, -grow.money);
        scene.Record.ap -= grow.ap;
        foreach (KeyValuePair<string, float> gain in grow.gain) LifeAdd(scene, gain.Key, gain.Value, default);
        string text = LM.Get("life_grow_" + id + "_done");
        LifeLog(scene.Record, text);
        Notify(scene.Seat, text, "court");
    }
}
