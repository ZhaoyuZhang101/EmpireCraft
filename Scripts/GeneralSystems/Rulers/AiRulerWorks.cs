#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主的练兵、赈济、营建、改制、迁都，与决议、科技、任免(用户 2026-12-16 "感觉ai执政感觉影响力有限"、2026-12-17 "总之自由度高点")。
// 都走游戏现成的入口，条件照旧；这里只添三样：要花的钱(单价在 AiRuler.json)、眼下有哪些可选、得了什么
public static class AiRulerWorks
{
    private const double Year = 60d;
    // 逐项核条件不便宜(制度、科技各有上百项)，一次最多看这么久
    private const double ScanMilliseconds = 12d;

    private static readonly Dictionary<string, string> Decrees = new()
    {
        ["cabinet"] = RulerDecrees.ReformCabinet, ["enfeoff"] = RulerDecrees.ReformEnfeoff, ["prefecture"] = RulerDecrees.ReformPrefecture,
        ["province"] = RulerDecrees.ReformProvince, ["tenno"] = RulerDecrees.TennoRule, ["move_capital"] = RulerDecrees.MoveCapital,
        ["add_jing"] = RulerDecrees.AddJing, ["remove_jing"] = RulerDecrees.RemoveJing, ["set_zhili"] = RulerDecrees.SetZhili
    };

    // 游牧入主后怎么治属地(用户 2026-12-17 "如果是游牧还可以自己汉化改姓改制什么的")：采用属地制度、易俗改制是两件决议，
    // 三条路线与重申本俗直接定(见 CompositeEmpireService)
    private const string AdoptPlot = "adopt_central_plains_institutions";
    private static readonly string[] Customs = { "institutions", "customs", "adopt", "joint", "dual", "native" };

    private static AiRulerRules Rules => AiRulerBook.Rules;

    internal static Empire Court(Kingdom self) => self.IsEmpire() ? self.GetEmpire() : null;

    public static City CityOf(Kingdom self, long id)
    {
        City city = id < 0L ? null : World.world.cities.get(id);
        return city?.data == null || city.isRekt() || city.kingdom != self ? null : city;
    }

    private static IEnumerable<City> CitiesOf(Kingdom self) => (self.cities ?? new List<City>()).Where(city => city?.data != null && !city.isRekt());

    // ───────── 用度 ─────────
    private static IEnumerable<CorpsData> Corps(Kingdom self) => CorpsSystem.Of(self).Where(corps => !corps.militia && corps.order_id < 0);

    private static float Lacking(Kingdom self) => Corps(self).Sum(corps => Mathf.Max(0f, corps.full - corps.strength));

    private static int RefitCost(Kingdom self) => Mathf.CeilToInt(Lacking(self) * Rules.refit_per_man);

    private static int Grain(City city) => Mathf.Clamp(Mathf.CeilToInt(CityPopulationSystem.Households(city) * 0.5f), 10, 500);

    private static List<City> Hungry(Kingdom self) => CitiesOf(self).Where(FamineUnrestSystem.InFamine).ToList();

    private static int FlourishCost(City city) => Rules.flourish_base + Mathf.CeilToInt((city.buildings?.Count ?? 0) * Rules.flourish_per_building);

    // 没办成、没效果的记在哪
    internal static string DudKey(string act, long city) => "dud:" + act + (city >= 0L ? city.ToString() : "");

    private static bool Dud(AiRulerSeat seat, string act, long city) => Lately(seat, DudKey(act, city), Rules.dud_years);

    // 列得出来的几座城里，这件事办得成的
    private static List<City> Open(AiRulerSeat seat, string act, Kingdom self) =>
        AiRulerBrief.Listed(self, Rules.Detail(seat.detail).cities).Where(city => CityWhy(seat, act, self, city) == null).ToList();

    private static string CityWhy(AiRulerSeat seat, string act, Kingdom self, City city)
    {
        if (Dud(seat, act, city.data.id)) return "ai_ruler_why_lately";
        switch (act)
        {
            case "raise": return CorpsSystem.ManualBlocker(self, city, true);
            case "flourish": return Lately(seat, "flourish" + city.data.id, Rules.flourish_gap_years) ? "ai_ruler_why_lately" : null;
            case "road":
                if (self.capital == null || city == self.capital) return "ai_ruler_why_city";
                return CityLeaderBonus.ConnectedToCapital(self, city) ? "ai_ruler_why_road" : null;
            default: return null;
        }
    }

    // 蠲免花多少：近一年岁入的一份
    private static int LightenCost(Kingdom self) => Mathf.Max(Rules.lighten_least, Mathf.CeilToInt((TreasurySystem.Report(self)?.income ?? 0L) * Rules.lighten_share));

    // ───────── 办不办得成 ─────────
    public static string Why(AiRulerSeat seat, string id, Kingdom self, string value, long target)
    {
        City city = CityOf(self, target);
        bool asked = !string.IsNullOrEmpty(value);
        switch (id)
        {
            case "refit":
                // 缺得不多、士气足的不必整训；上回没补上几个人的，等兵源养起来再说
                if (Lacking(self) < Corps(self).Sum(corps => corps.full) * Rules.refit_least && !Corps(self).Any(corps => corps.org < 60f)) return "ai_ruler_why_drilled";
                if (Dud(seat, id, -1L)) return "ai_ruler_why_recruits";
                return AiRulerActs.Short(self, RefitCost(self));
            case "arm":
                List<CorpsData> old = Corps(self).Where(CorpsArmSystem.CanRefit).ToList();
                return old.Count == 0 ? "ai_ruler_why_armed" : AiRulerActs.Short(self, old.Min(CorpsArmSystem.RefitCost));
            case "raise":
                City camp = city ?? Open(seat, id, self).FirstOrDefault() ?? CorpsSystem.ManualSeats(self, 1).FirstOrDefault();
                return camp == null ? "corps_manual_unavailable" : Dud(seat, id, camp.data.id) ? "ai_ruler_why_lately" : CorpsSystem.ManualBlocker(self, camp, true) ?? AiRulerActs.Short(self, CorpsSystem.ManualCost(self, camp));
            case "relief":
                List<City> hungry = Hungry(self);
                return hungry.Count == 0 ? "ai_ruler_why_fed" : AiRulerActs.Short(self, Mathf.CeilToInt(hungry.Min(Grain) * Rules.relief_per_grain));
            case "flourish":
            case "road":
                if (city != null ? CityWhy(seat, id, self, city) is { } barred : (barred = Open(seat, id, self).Count > 0 ? null : "ai_ruler_why_built") != null) return barred;
                return AiRulerActs.Short(self, id == "road" ? Rules.road_cost : city == null ? Rules.flourish_base : FlourishCost(city));
            case "settle": return !PureMapMode.Enabled ? "ai_ruler_why_pure" : city != null && Dud(seat, id, target) ? "ai_ruler_why_land" : AiRulerActs.Short(self, Rules.settle_cost);
            case "lighten":
                if (AiRulerBrief.Heart(self) >= Rules.content_heart) return "ai_ruler_why_content";
                return Lately(seat, "lighten", Rules.lighten_gap_years) ? "ai_ruler_why_lately" : AiRulerActs.Short(self, LightenCost(self));
            case "cleanse":
                if (Court(self) is { } rotten) return CorruptionSystem.CanCampaign(rotten, self) ? null : "ai_ruler_why_clean";
                if (Lately(seat, "cleanse", Rules.cleanse_gap_years)) return "ai_ruler_why_lately";
                return self.IsInEmpire() || CorruptionSystem.GetRate(self) < 0.25d ? "ai_ruler_why_clean" : null;
            case "decree":
                if (asked) return DecreeWhy(self, Decrees.TryGetValue(value, out string decree) ? decree : "", -1L);
                return Ready(self).Any(advice => IsReform(advice.id)) ? null : "ai_ruler_why_decree";
            case "move_capital":
            case "add_jing":
            case "remove_jing":
            case "set_zhili":
                return target >= 0L ? DecreeWhy(self, Decrees[id], target) : Ready(self).Any(advice => advice.id == Decrees[id]) ? null : "ai_ruler_why_decree";
            case "sinicize":
                return asked ? CustomWhy(self, value) : Customs.Any(custom => CustomWhy(self, custom) == null) ? null : "ai_ruler_why_nomad";
            case "retreat": return Court(self) is { } away && CompositeEmpireService.CanRetreat(away) ? null : "ai_ruler_why_retreat";
            case "institute":
                InstitutionRealm realm = InstitutionRealm.Of(self);
                if (realm?.Core != self) return "ai_ruler_why_court";
                if (!asked) return Institutions(self).Count > 0 ? null : "ai_ruler_why_decree";
                if (InstitutionDefinitionRegistry.Get(value) is not { } node) return "diplomacy_reason_invalid";
                return InstitutionSystem.CanStartReform(realm, node, out string reason) ? null : reason;
            case "research":
                Empire empire = Court(self);
                if (empire == null) return "ai_ruler_why_court";
                if (!asked) return Techs(empire).Count > 0 ? null : "ai_ruler_why_decree";
                return Sponsor(empire, value) is { } sponsor ? TechDriveSystem.CannotStart(empire, sponsor, value, false) : "tech_drive_invalid";
            case "scheme":
                if (!asked) return Ready(self).Any(advice => Common(advice.id)) ? null : "ai_ruler_why_decree";
                if (!Common(value) || DecisionSystem.Def(value) is not { } def) return "diplomacy_reason_invalid";
                return def.money_cost > 0 ? AiRulerActs.Short(self, def.money_cost) : null;
            case "appoint":
            case "dismiss":
            case "chief":
                if (Court(self) is not { } court || CourtSystem.DeciderPerson(court).role != "emperor") return "ai_ruler_why_regent";
                if (id == "chief") return target < 0L || Fit(target).Exists ? null : "ai_ruler_why_person";
                if (!asked) return Offices(seat, court).Count > 0 && (id != "appoint" || Officials(seat, court).Count > 0) ? null : "ai_ruler_why_office";
                if (OfficeOf(court, value) is not { } office) return "ai_ruler_why_office";
                if (id == "dismiss") return office.GetHolder().Alive ? null : "ai_ruler_why_vacant";
                // 空缺随时补；在任的、刚挪过的人，几年内不再动
                if (office.GetHolder().Alive && Lately(seat, "office" + AiRulerRules.Number(value), Rules.post_years) || Lately(seat, "post" + target, Rules.post_years)) return "ai_ruler_why_post";
                return Fit(target).Exists && office.Accepts(Fit(target)) ? null : "ai_ruler_why_person";
        }
        return "diplomacy_reason_invalid";
    }

    internal static bool Lately(AiRulerSeat seat, string key, int years) =>
        seat.last.TryGetValue(key, out double at) && World.world.getCurWorldTime() - at < years * Year;

    // 迁都、改制：能不能发起由决议那头说，用度与这一回的限额先看一眼
    private static string DecreeWhy(Kingdom self, string id, long target)
    {
        if (DecisionSystem.Def(id) is not { } def) return "diplomacy_reason_invalid";
        DecisionSystem.Advice advice = Advice(self).FirstOrDefault(item => item.id == id && (target < 0L || item.target < 0L || item.target == target));
        if (advice == null) return "decision_outcome_target";
        return advice.blocked ?? (def.money_cost > 0 && AiRulerActs.Purse is { } left && left < def.money_cost ? "ai_ruler_why_purse" : null);
    }

    private static string CustomWhy(Kingdom self, string custom)
    {
        if (custom is "institutions" or "customs")
            return Ready(self).Any(advice => advice.id == (custom == "customs" ? CultureReformSystem.Plot : AdoptPlot)) ? null : "ai_ruler_why_nomad";
        if (Court(self) is not { } empire || !CompositeEmpireService.Unmerged(empire)) return "ai_ruler_why_nomad";
        if (custom == "native") return CompositeEmpireService.CanProclaimNativism(empire) ? null : "ai_ruler_why_same";
        if (CompositeEmpireService.FixedRoute(empire)) return "ai_ruler_why_court_set";
        int route = RouteOf(custom);
        if (route == CompositeEmpireService.RouteAdopt && CompositeEmpireService.NativistActive(empire)) return "ai_ruler_why_lately";
        return CompositeEmpireService.GetRoute(empire) == route ? "ai_ruler_why_same" : null;
    }

    private static int RouteOf(string custom) =>
        custom switch { "dual" => CompositeEmpireService.RouteDual, "joint" => CompositeEmpireService.RouteJoint, _ => CompositeEmpireService.RouteAdopt };

    // 这件事立的是哪项决议；不是决议的为空
    internal static string PlotOf(AiRulerDeed deed) => deed.act switch
    {
        "decree" => Decrees.TryGetValue(deed.value, out string decree) ? decree : null, "move_capital" or "add_jing" or "remove_jing" or "set_zhili" => Decrees[deed.act],
        "scheme" => deed.value, "sinicize" => deed.value == "institutions" ? AdoptPlot : deed.value == "customs" ? CultureReformSystem.Plot : null, _ => null
    };

    // 任的那一官，眼下还是不是他
    internal static bool Holds(Empire empire, AiRulerDeed deed) => OfficeOf(empire, deed.value)?.GetHolder() is { Alive: true } holder && holder.Id == deed.target_id;

    private static string CustomName(string custom) => custom switch
    {
        "institutions" => UI.Shell.Pages.SchemePage.NameOf(AdoptPlot), "customs" => UI.Shell.Pages.SchemePage.NameOf(CultureReformSystem.Plot),
        "native" => LM.Get("国语骑射"), "adopt" or "joint" or "dual" => LM.Get("composite_route_" + RouteOf(custom)), _ => custom
    };

    // 平常的决议：大政归改制、迁都，入主那两件归改制
    private static bool Common(string id) => !RulerDecrees.IsManual(id) && DecisionSystem.SchemeOf(id)?.People == null && id != AdoptPlot && id != CultureReformSystem.Plot;

    private static bool IsReform(string id) =>
        id is RulerDecrees.ReformCabinet or RulerDecrees.ReformEnfeoff or RulerDecrees.ReformPrefecture or RulerDecrees.ReformProvince or RulerDecrees.TennoRule;

    // 没办成的细处：权威差多少
    public static string Note(string act, string why, Kingdom self, string value)
    {
        if (why != "decision_outcome_authority") return "";
        string id = Decrees.TryGetValue(act == "decree" ? value : act, out string found) ? found : "";
        return string.Format(LM.Get("ai_ruler_note_authority"), RulerDecrees.Authority(self), RulerDecrees.MinAuthority(id));
    }

    // ───────── 眼下有哪些可选 ─────────
    private static (int frame, long realm, List<DecisionSystem.Advice> list) _advice;

    // 这位君主能议的事：同一帧里各件事问好几遍，只过一回秤
    private static List<DecisionSystem.Advice> Advice(Kingdom self)
    {
        if (_advice.list == null || _advice.frame != Time.frameCount || _advice.realm != self.id)
            _advice = (Time.frameCount, self.id, DecisionSystem.AdviseFor(self.RulerPerson()));
        return _advice.list;
    }

    private static IEnumerable<DecisionSystem.Advice> Ready(Kingdom self) => Advice(self).Where(advice => advice.blocked == null);

    // 游牧出身的：统治族群与属地之民、走哪条路、融了几分，写进国情
    public static string Origins(Kingdom self)
    {
        Empire empire = Court(self);
        string Named(string culture) => CultureService.IsValidCulture(culture) ? AiRulerBrief.Plain(culture.GetCultureTranslate()) : "—";
        if (empire != null && CompositeEmpireService.Unmerged(empire))
            return AiRulerBrief.Say("conquest", Named(CompositeEmpireService.GetRulingCulture(empire)), Named(CompositeEmpireService.GetInstitutionalCulture(empire)),
                AiRulerBrief.Plain(CompositeEmpireService.GetRouteName(empire)), empire.data.composite_integration);
        string own = CultureService.GetRealmCulture(self), local = self.capital == null ? null : CultureService.GetMainCulture(self.capital, initialize: false);
        return CompositeEmpireService.IsNomadicCulture(own) && CultureService.IsValidCulture(local) && local != own ? AiRulerBrief.Say("nomad", Named(own), Named(local)) : "";
    }

    private static List<InstitutionNodeConfig> Institutions(Kingdom self)
    {
        var found = new List<InstitutionNodeConfig>();
        InstitutionRealm realm = InstitutionRealm.Of(self);
        if (realm?.Core != self || InstitutionSystem.EnsureRealmState(realm)?.active_reform != null) return found;
        Stopwatch watch = Stopwatch.StartNew();
        foreach (InstitutionNodeConfig node in InstitutionDefinitionRegistry.GetForLine(InstitutionSystem.GetCultureLine(realm.Culture)))
        {
            if (found.Count >= Rules.max_options || watch.Elapsed.TotalMilliseconds > ScanMilliseconds) break;
            if (InstitutionSystem.CanStartReform(realm, node, out _)) found.Add(node);
        }
        foreach (InstitutionNodeConfig node in InstitutionSystem.Learnable(realm))
            if (found.Count < Rules.max_options && InstitutionSystem.CanStartReform(realm, node, out _)) found.Add(node);
        return found;
    }

    // 一门科技由最想要它的一派出头，各派都不想要的由势力最大的一派出头
    private static FixedFaction Sponsor(Empire empire, string tech) => CourtSystem.Factions(empire)
        .OrderByDescending(faction => TechDriveSystem.Stance(empire, faction, tech)).ThenByDescending(faction => faction.CentralRatio).FirstOrDefault();

    private static List<TechNodeConfig> Techs(Empire empire)
    {
        if (empire?.data == null || empire.data.tech_drive != null) return new List<TechNodeConfig>();
        FixedFaction first = CourtSystem.Factions(empire).OrderByDescending(faction => faction.CentralRatio).FirstOrDefault();
        return TechDriveSystem.PreferenceOrder(empire, first).Select(item => item.tech).Take(Rules.max_options * 2)
            .Where(tech => TechDriveSystem.CannotStart(empire, Sponsor(empire, tech.id), tech.id, false) == null).Take(Rules.max_options).ToList();
    }

    private static List<OfficeObject> AllOffices(Empire empire) => empire.data.centerOffice?.GetAllOffices(empire) ?? new List<OfficeObject>();

    // 空缺的在前，近年动过的不列
    internal static List<(int slot, OfficeObject office)> Offices(AiRulerSeat seat, Empire empire) => AllOffices(empire).Select((office, slot) => (slot, office))
        .Where(item => item.office != null && !(item.office.GetHolder().Alive && Lately(seat, "office" + item.slot, Rules.post_years)))
        .OrderBy(item => item.office.GetHolder().Alive).Take(Rules.max_offices).ToList();

    private static List<PersonView> Officials(AiRulerSeat seat, Empire empire) =>
        CourtSystem.CabinetCandidatePeople(empire).Where(person => !Lately(seat, "post" + person.Id, Rules.post_years)).Take(Rules.max_officials).ToList();

    internal static OfficeObject OfficeOf(Empire empire, string value)
    {
        List<OfficeObject> all = AllOffices(empire);
        long slot = AiRulerRules.Number(value);
        return slot >= 0L && slot < all.Count ? all[(int)slot] : null;
    }

    private static PersonView Fit(long id)
    {
        PersonView person = id > 0L ? FactionPeople.Of(id) : default;
        return person.Id > 0L && FactionPeople.Living(person) && CourtSystem.Present(person) ? person : default;
    }

    public static string PersonName(long id)
    {
        PersonView person = Fit(id);
        return person.Exists ? person.Name : "";
    }

    internal static string OfficeName(OfficeObject office) => AiRulerBrief.Plain(office.GetOfficeName(office.meta_object));

    // 说的是哪一件：决议、科技、制度、官职的名字
    public static string Title(string act, Kingdom self, string value) => act switch
    {
        "scheme" => DecisionSystem.Def(value) == null ? value : UI.Shell.Pages.SchemePage.NameOf(value),
        "research" => TechnologySystem.TryGetTech(value, out _) ? TechnologySystem.GetTechName(value, self.GetEmpire() is { } empire ? TechDriveSystem.CultureOf(empire) : null) : value,
        "institute" => InstitutionDefinitionRegistry.Get(value) is { } node ? InstitutionSystem.GetNodeName(node, InstitutionRealm.Of(self)?.Culture) : value,
        "sinicize" => AiRulerBrief.Plain(CustomName(value)),
        "dismiss" => Court(self) is { } court && OfficeOf(court, value) is { } office ? OfficeName(office) : "",
        _ => ""
    };

    // 附在可行之事后头：可填什么、要花多少
    public static string Options(AiRulerSeat seat, string act, Kingdom self)
    {
        // 调兵、拓边、移民列的是自己那几样(见 AiRulerReach)
        if (AiRulerReach.Owns(act)) return AiRulerReach.Options(seat, act, self);
        string List(string key, IEnumerable<string> items) => AiRulerBrief.Say(key, string.Join(LM.Get("list_separator"), items));
        string Cost(long cost) => AiRulerBrief.Say("cost", cost);
        string At() => AiRulerBrief.Say("cities_ok", string.Join(" ", Open(seat, act, self).Select(city => "C" + city.data.id)));
        switch (act)
        {
            case "refit": return Cost(RefitCost(self));
            case "arm": return Cost(Corps(self).Where(CorpsArmSystem.CanRefit).Sum(corps => (long)CorpsArmSystem.RefitCost(corps)));
            case "raise": return Cost(CorpsSystem.ManualCost(self, CorpsSystem.ManualSeats(self, 1).FirstOrDefault())) + At();
            case "relief": return Cost(Mathf.CeilToInt(Hungry(self).Sum(Grain) * Rules.relief_per_grain));
            case "flourish": return Cost(FlourishCost(self.capital ?? CitiesOf(self).First())) + At();
            case "road": return Cost(Rules.road_cost) + At();
            case "lighten": return Cost(LightenCost(self));
            case "summon": return AiRulerAudience.Options(self);
            case "settle": return Cost(Rules.settle_cost);
            case "decree":
                return List("options", Decrees.Where(pair => IsReform(pair.Value) && Ready(self).Any(advice => advice.id == pair.Value))
                    .Select(pair => AiRulerBrief.Say("option_cost", pair.Key, Title("scheme", self, pair.Value), DecisionSystem.Def(pair.Value)?.money_cost ?? 0)));
            case "sinicize":
                return List("options", Customs.Where(custom => CustomWhy(self, custom) == null).Select(custom => AiRulerBrief.Say("option", custom, AiRulerBrief.Plain(CustomName(custom)))));
            case "move_capital":
            case "add_jing":
            case "remove_jing":
            case "set_zhili":
                return List("options", Ready(self).Where(advice => advice.id == Decrees[act] && advice.target >= 0L).Select(advice =>
                    AiRulerBrief.Say("option_cost", "C" + advice.target, AiRulerBrief.Plain(advice.targetName), advice.cost)));
            case "institute":
                string culture = InstitutionRealm.Of(self)?.Culture;
                return List("options", Institutions(self).Select(node => AiRulerBrief.Say("option", node.id, AiRulerBrief.Plain(InstitutionSystem.GetNodeName(node, culture)))));
            case "research":
                Empire empire = Court(self);
                return List("options", Techs(empire).Select(tech =>
                    AiRulerBrief.Say("option_cost", tech.id, AiRulerBrief.Plain(Title("research", self, tech.id)), TechDriveSystem.YearlyCost(empire, tech.id))));
            case "scheme":
                PersonView ruler = self.RulerPerson();
                return List("options", Ready(self).Where(advice => Common(advice.id)).Take(Rules.max_options).Select(advice =>
                {
                    List<Kingdom> aims = DecisionSystem.AimsOf(ruler, advice.id);
                    string name = AiRulerBrief.Plain(Title("scheme", self, advice.id));
                    return aims.Count == 0 ? AiRulerBrief.Say("option_cost", advice.id, name, advice.cost)
                        : AiRulerBrief.Say("option_aims", advice.id, name, advice.cost, string.Join(" ", aims.Take(4).Select(aim => $"{AiRulerBrief.Plain(aim.GetKingdomName())}[K{aim.id}]")));
                }));
            case "appoint":
                Empire court = Court(self);
                return "；" + List("offices", Offices(seat, court).Select(item =>
                       {
                           PersonView holder = item.office.GetHolder();
                           return AiRulerBrief.Say("office", "O" + item.slot, OfficeName(item.office), holder.Alive ? holder.Name : AiRulerBrief.Say("office_vacant"));
                       })) + "；" +
                       List("officials", Officials(seat, court).Select(person => AiRulerBrief.Say("official", "P" + person.Id, person.Name, person.Age, AiRulerBrief.SexOf(person))));
        }
        return "";
    }

    // ───────── 去办 ─────────
    public static string Run(AiRulerSeat seat, string id, Kingdom self, AiRulerDeed deed)
    {
        City city = CityOf(self, deed.target_id);
        Empire empire = Court(self);
        PersonView ruler = self.RulerPerson();
        switch (id)
        {
            case "refit": return Refit(seat, self, deed);
            case "lighten": return Lighten(seat, self, deed);
            case "cleanse": return Cleanse(seat, self, deed);
            case "arm": return Arm(self, deed);
            case "raise":
                if (CorpsSystem.RaiseManual(self, city, true) is not { } raised) return CorpsSystem.LastManualFailure ?? "diplomacy_reason_failed";
                deed.gain = string.Format(LM.Get("ai_ruler_gain_men"), Mathf.RoundToInt(raised.strength));
                return null;
            case "relief": return Relieve(self, deed);
            case "flourish": return Flourish(seat, self, city, deed);
            case "road":
                if (RoadBuildingSystem.ConnectByPower(self.capital, city, out int built) < 0) return "terminal_fail_road";
                if (built <= 0) return "terminal_fail_road_done";
                self.SubMoney(built * Rules.road_cost, TreasuryCategory.Construction);
                AdministrativeControlSystem.Refresh(self);
                deed.gain = string.Format(LM.Get("ai_ruler_gain_road"), built);
                return null;
            case "settle": return Settle(self, city, deed);
            case "decree": return Launch(ruler, Decrees[deed.value], -1L, deed);
            case "move_capital":
            case "add_jing":
            case "remove_jing":
            case "set_zhili": return Launch(ruler, Decrees[id], deed.target_id, deed);
            case "scheme":
                string refused = Launch(ruler, deed.value, deed.target_id, deed);
                if (refused == null && deed.target_id >= 0L && World.world.kingdoms.get(deed.target_id) is { } aim && aim.data != null) deed.to = aim.GetKingdomName();
                return refused;
            case "sinicize":
                if (deed.value == "institutions") return Launch(ruler, AdoptPlot, -1L, deed);
                if (deed.value == "customs") return Launch(ruler, CultureReformSystem.Plot, -1L, deed);
                if (deed.value == "native")
                {
                    seat.route = 0;
                    if (CompositeEmpireService.ProclaimNativism(empire) is not { } told) return "diplomacy_reason_failed";
                    EventRecorder.Record(empire, told);
                    return null;
                }
                seat.route = RouteOf(deed.value);
                return CompositeEmpireService.Reroute(empire, seat.route) ? null : "diplomacy_reason_failed";
            case "retreat":
                if (!CompositeEmpireService.Retreat(empire)) return "diplomacy_reason_failed";
                seat.route = 0;
                deed.target = self.capital?.GetCityName() ?? "";
                return null;
            case "institute":
                if (!InstitutionSystem.StartReform(InstitutionRealm.Of(self), deed.value)) return "diplomacy_reason_failed";
                deed.gain = LM.Get("ai_ruler_gain_begun");
                return null;
            case "research":
                if (!TechDriveSystem.Start(empire, Sponsor(empire, deed.value), deed.value, false)) return "diplomacy_reason_failed";
                deed.gain = LM.Get("ai_ruler_gain_begun");
                return null;
            case "appoint":
            {
                OfficeObject office = OfficeOf(empire, deed.value);
                PersonView person = Fit(deed.target_id), before = office.GetHolder();
                deed.from = before.Alive ? before.Name : "";
                deed.to = OfficeName(office);
                office.SetPerson(person);
                if (office.actor_id != person.Id) return "ai_ruler_why_person";
                seat.last["post" + person.Id] = seat.last["office" + AiRulerRules.Number(deed.value)] = World.world.getCurWorldTime();
                return null;
            }
            case "dismiss":
            {
                OfficeObject office = OfficeOf(empire, deed.value);
                deed.from = office.GetHolder().Name;
                deed.to = OfficeName(office);
                office.RemoveActor();
                return null;
            }
            case "chief":
                deed.from = empire.GetCabinetLeaderPerson() is { Alive: true } old ? old.Name : "";
                return empire.SetCabinetLeader(Fit(deed.target_id)) ? null : "ai_ruler_why_person";
        }
        return "diplomacy_reason_failed";
    }

    // 决议立了项，照决议的规矩一月月办下去
    private static string Launch(PersonView ruler, string id, long target, AiRulerDeed deed)
    {
        string refused = DecisionSystem.Launch(ruler, id, target);
        if (refused == null) deed.gain = LM.Get("ai_ruler_gain_begun");
        _advice = default;
        return refused;
    }

    private static string Refit(AiRulerSeat seat, Kingdom self, AiRulerDeed deed)
    {
        float lacking = Lacking(self), before = Corps(self).Sum(corps => corps.strength);
        if (CorpsSystem.Refit(self) == 0) return "diplomacy_reason_failed";
        int men = Mathf.Max(0, Mathf.RoundToInt(Corps(self).Sum(corps => corps.strength) - before));
        // 兵源不够补不满的，只算补上的人
        self.SubMoney(Mathf.CeilToInt(men * Rules.refit_per_man), TreasuryCategory.Military);
        deed.gain = string.Format(LM.Get("ai_ruler_gain_men"), men);
        // 兵源跟不上：缺的补不上一成，几年内不必再提
        if (men >= lacking * 0.1f) return null;
        seat.last[DudKey("refit", -1L)] = World.world.getCurWorldTime();
        return "ai_ruler_why_recruits";
    }

    // 蠲免：替百姓免一年杂派，国库的钱还给各城
    private static string Lighten(AiRulerSeat seat, Kingdom self, AiRulerDeed deed)
    {
        int heart = AiRulerBrief.Heart(self), cost = LightenCost(self);
        self.SubMoney(cost, TreasuryCategory.Welfare);
        List<City> cities = CitiesOf(self).ToList();
        foreach (City city in cities) EnterpriseSystem.ReturnToLocal(city, cost / Mathf.Max(1, cities.Count));
        if (Court(self) is { } empire)
        {
            foreach (SocialClass folk in (SocialClass[])Enum.GetValues(typeof(SocialClass)))
                if (PopularGrievance.IsCommoner(folk)) ClaimPolicySystem.AddGrievance(empire, folk, -8f);
            MaladySystem.Relieve(empire, MaladySystem.Levies, 10f);
            if (empire.data.constitutional_economy is { } state) state.harsh_burden = Mathf.Max(0f, state.harsh_burden - 6f);
        }
        else if (!self.IsInEmpire()) self.GetOrCreate().harsh_burden = Mathf.Max(0f, self.GetOrCreate().harsh_burden - 8f);
        seat.last["lighten"] = World.world.getCurWorldTime();
        int rise = AiRulerBrief.Heart(self) - heart;
        if (rise > 0) deed.gain = string.Format(LM.Get("ai_ruler_gain_heart"), rise);
        Tell(self, string.Format(LM.Get("ai_ruler_log_lighten"), self.GetKingdomFullName()));
        return null;
    }

    // 整顿吏治：帝国走现成的那一套，独立之国照样办最重的三城
    private static string Cleanse(AiRulerSeat seat, Kingdom self, AiRulerDeed deed)
    {
        int Rate() => Mathf.RoundToInt((float)((Court(self) is { } court ? CorruptionSystem.GetRate(court) : CorruptionSystem.GetRate(self)) * 100d));
        deed.from = Rate() + "%";
        if (Court(self) is { } empire)
        {
            if (!CorruptionSystem.TryCampaign(empire, self)) return "ai_ruler_why_clean";
            Tell(self, string.Format(LM.Get("anticorruption_campaign_history"), empire.GetEmpireFullName()));
        }
        else
        {
            self.AddCorruptionRate(-0.05d);
            foreach (City city in CitiesOf(self).OrderByDescending(city => city.GetCorruptionRate()).Take(3)) city.AddCorruptionRate(-0.1d);
            seat.last["cleanse"] = World.world.getCurWorldTime();
            Tell(self, string.Format(LM.Get("anticorruption_campaign_history"), self.GetKingdomFullName()));
        }
        deed.to = Rate() + "%";
        return null;
    }

    private static void Tell(Kingdom self, string text) => EventRecorder.Record(Court(self), text, default(PersonView), self);

    // 一回里的任免并成一句记进国史，逐条记太碎
    public static void TellPosts(Kingdom self, List<AiRulerDeed> deeds)
    {
        List<AiRulerDeed> done = deeds.Where(deed => deed.done && deed.act is ("appoint" or "dismiss" or "chief")).ToList();
        if (done.Count == 0) return;
        Tell(self, string.Format(LM.Get("ai_ruler_log_posts"), self.GetKingdomFullName(), string.Join(LM.Get("list_separator"), done.Select(deed => deed.act switch
        {
            "appoint" => string.Format(LM.Get("ai_ruler_log_appoint"), deed.target, deed.to), "dismiss" => string.Format(LM.Get("ai_ruler_log_dismiss"), deed.from, deed.to),
            _ => string.Format(LM.Get("ai_ruler_log_chief"), deed.target)
        }))));
    }

    // 兵多的先换，钱不够了就停
    private static string Arm(Kingdom self, AiRulerDeed deed)
    {
        int count = 0;
        long left = AiRulerActs.Purse ?? long.MaxValue;
        foreach (CorpsData corps in Corps(self).Where(CorpsArmSystem.CanRefit).OrderByDescending(corps => corps.strength).ToList())
        {
            int cost = CorpsArmSystem.RefitCost(corps);
            if (cost > left || !CorpsArmSystem.Refit(self, corps)) continue;
            left -= cost;
            count++;
        }
        if (count == 0) return "statecraft_reason_no_money";
        deed.gain = string.Format(LM.Get("ai_ruler_gain_corps"), count);
        return null;
    }

    // 开仓：同朝议里的「赈济灾荒」，粮按克扣后的发，钱按发出去的粮收；人多的城先赈，限额用完就停
    private static string Relieve(Kingdom self, AiRulerDeed deed)
    {
        int heart = AiRulerBrief.Heart(self), grain = 0;
        float efficiency = GranarySystem.ReliefEfficiency(self);
        long left = AiRulerActs.Purse ?? long.MaxValue;
        var fed = new List<City>();
        foreach (City city in Hungry(self).OrderByDescending(CityPopulationSystem.GetTotal))
        {
            int sent = Grain(city), cost = Mathf.CeilToInt(sent * Rules.relief_per_grain);
            if (cost > left || self.GetMoney() < cost) continue;
            left -= cost;
            self.SubMoney(cost, TreasuryCategory.Welfare);
            int got = Mathf.Max(1, Mathf.RoundToInt(sent * efficiency));
            city.addResourcesToRandomStockpile("bread", got);
            grain += got;
            fed.Add(city);
        }
        if (fed.Count == 0) return "statecraft_reason_no_money";
        LawEvents.ReliefSkimmed(fed, efficiency);
        if (Court(self) is { } empire)
        {
            ClaimPolicySystem.AddGrievance(empire, SocialClass.Peasant, -6f * efficiency);
            ClaimPolicySystem.AddGrievance(empire, SocialClass.Labour, -3f * efficiency);
        }
        deed.target = string.Join(LM.Get("list_separator"), fed.Take(2).Select(city => city.GetCityName()));
        if (fed.Count > 2) deed.target = string.Format(LM.Get("ai_ruler_cities_more"), deed.target, fed.Count);
        int rise = AiRulerBrief.Heart(self) - heart;
        deed.gain = rise > 0 ? string.Format(LM.Get("ai_ruler_gain_heart"), rise) : string.Format(LM.Get("ai_ruler_gain_grain"), grain);
        return null;
    }

    private static string Flourish(AiRulerSeat seat, Kingdom self, City city, AiRulerDeed deed)
    {
        int cost = FlourishCost(city);
        (int built, int upgraded) = CityConstructionSystem.Flourish(city);
        // 没有可修的也记一笔，免得月月都看它
        seat.last["flourish" + city.data.id] = World.world.getCurWorldTime();
        if (built + upgraded == 0) return "ai_ruler_why_built";
        self.SubMoney(cost, TreasuryCategory.Construction);
        deed.gain = string.Format(LM.Get("ai_ruler_gain_built"), built, upgraded);
        return null;
    }

    // 在一城辖地里找块地立村、设镇、筑关：关城挑靠着外国的地，村镇挑离城远些的
    private static string Settle(Kingdom self, City city, AiRulerDeed deed)
    {
        bool fort = deed.value == "fort", town = deed.value == "town";
        TileZone middle = city.getTile()?.zone;
        if (city.zones == null || middle == null) return "ai_ruler_why_city";
        int Edge(TileZone zone) => zone.neighbours?.Count(near => near?.city?.kingdom is { } other && other != self) ?? 0;
        List<TileZone> spots = city.zones.Where(zone => zone?.centerTile != null && zone != middle).OrderByDescending(zone => fort ? Edge(zone) : 0)
            .ThenByDescending(zone => Mathf.Min(6f, CorpsSystem.ZoneDistance(zone, middle))).ThenBy(zone => zone.id * 7919L % 101L).Take(Rules.fort_tries).ToList();
        int before = RuralSettlementSystem.InCity(city).Count;
        foreach (TileZone spot in spots)
        {
            RuralSettlementSystem.Place(spot.centerTile, town, fort);
            if (RuralSettlementSystem.InCity(city).Count <= before) continue;
            self.SubMoney(Rules.settle_cost, TreasuryCategory.Construction);
            deed.gain = LM.Get("ai_ruler_gain_begun");
            return null;
        }
        return "ai_ruler_why_land";
    }

    // ───────── 照方略每月花的(见 AiRulerCourse) ─────────
    // 攒的款子够办哪件就办哪件；返回花了多少
    public static long Spend(AiRulerSeat seat, Kingdom self, string pot, long purse)
    {
        long? before = AiRulerActs.Purse;
        long money = self.GetMoney();
        AiRulerActs.Purse = Math.Min(purse, Math.Max(0L, money));
        var deed = new AiRulerDeed();
        try
        {
            switch (pot)
            {
                case "army":
                    if (Why(seat, "refit", self, "", -1L) == null) Refit(seat, self, deed);
                    else if (Why(seat, "arm", self, "", -1L) == null) Arm(self, deed);
                    break;
                case "relief":
                    if (Why(seat, "relief", self, "", -1L) == null) Relieve(self, deed);
                    break;
                default:
                    City city = CitiesOf(self).Where(item => !Lately(seat, "flourish" + item.data.id, Rules.flourish_gap_years * 3))
                        .OrderByDescending(CityPopulationSystem.GetTotal).FirstOrDefault();
                    if (city == null || FlourishCost(city) > AiRulerActs.Purse) break;
                    Flourish(seat, self, city, deed);
                    break;
            }
        }
        finally
        {
            AiRulerActs.Purse = before;
        }
        return Math.Max(0L, money - self.GetMoney());
    }
}
#endif
