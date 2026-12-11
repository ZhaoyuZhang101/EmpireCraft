using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;
using Random = UnityEngine.Random;

namespace EmpireCraft.Scripts.GeneralSystems;

// 致仕与起复、密折(用户 2026-12-11 "然后做致仕和密折")：
//   · 致仕：中枢官 70 岁以上(65 起偶有)乞骸骨，皇帝可优诏慰留、赐金还乡或准其致仕。致仕的老臣在籍(CourtState.retirees)，
//     门生故吏还在，本派每年得政治资本；身故除籍。
//   · 起复：打仗、正统不足或中枢有缺时，老臣那一派请起复：起复(补中枢空缺)、遣使就问(问策不起)、不召。
//   · 密折：心腹之臣请开密折奏事，皇帝准了就行用。行用中每年密奏揭出一事(贪墨、朋党、边情)，内阁一派怨望渐涨、
//     士林以为非制；每年一成五会泄露，可严查泄密、罢废密折或置之不理。手机上的边将在本朝行密折时可上密折。
public static partial class QingyiSystem
{
    public static readonly string[] ZhishiOptions = { "keep", "grant_gold", "retire" };
    public static readonly string[] QifuOptions = { "recall", "consult", "no_recall" };
    public static readonly string[] MizheOpenOptions = { "adopt", "reject_mizhe" };
    public static readonly string[] MizheLeakOptions = { "investigate", "abolish", "let_be" };
    private const int RetireAge = 70, RetireEarlyAge = 65, RecallMaxAge = 80, RetireeCap = 12;

    private static bool ElderKind(string kind) => kind is "zhishi" or "qifu" or "mizhe_open" or "mizhe_leak";

    // 守制或致仕在籍：不出仕
    public static bool Withdrawn(PersonalClanIdentity identity) => InMourning(identity) || identity is { retired: true };

    public static bool Mizhe(Empire empire) => empire != null && Has(empire, "mizhe") && CourtSystem.State(empire)?.mizhe == true;

    public static List<CourtRetiree> Retirees(Empire empire) =>
        Applies(empire) ? CourtSystem.State(empire)?.retirees ?? new List<CourtRetiree>() : new List<CourtRetiree>();

    #region 年结

    private static void ElderYearly(Empire empire, CourtState state, List<FixedFaction> factions)
    {
        state.retirees ??= new List<CourtRetiree>();
        // 身故的除籍；在籍的门生故吏给本派攒资本
        state.retirees.RemoveAll(retiree => retiree == null || !PersonView.Of(retiree.actor, retiree.kin).Alive);
        foreach (CourtRetiree retiree in state.retirees)
            if (CourtSystem.FindFaction(empire, retiree.faction) is FixedFaction faction)
                CourtSystem.FactionState(empire, faction).capital += 2f;
        if (state.mizhe) MizheYearly(empire, state, factions);
        if (state.affair == null && Has(empire, "elders")) TryZhishi(empire, state);
        if (state.affair == null && Has(empire, "elders")) TryQifu(empire, state);
        if (state.affair == null && Has(empire, "mizhe")) TryMizhe(empire, state);
    }

    private static void TryZhishi(Empire empire, CourtState state)
    {
        PersonView emperor = empire.EmperorPerson;
        foreach (PersonView person in CourtSystem.CoreOfficeHolders(empire.CoreKingdom).OrderByDescending(person => person.Age))
        {
            if (person.Id == emperor.Id) continue;
            // 七十致仕；天年短的时代按天年折算(均寿过后即可乞骸骨，提前五年偶有)
            float mean = RealisticAgeSystem.MeanDeathAge(person);
            int full = Mathf.Min(RetireAge, Mathf.RoundToInt(mean)), early = Mathf.Min(RetireEarlyAge, full - 5);
            if (person.Age < early) continue;
            OfficeObject office = person.GetOffice();
            if (CourtEmpire(office) != empire) continue;
            if (Random.value >= (person.Age >= full ? 0.5f : 0.15f)) continue;
            state.affair = new CourtAffair
            {
                kind = "zhishi", since = World.world.getCurWorldTime(), actor = person.Id, kin = person.Identity?.id ?? -1L,
                name = person.Name, office = office.OfficeID, faction = CourtSystem.FactionOf(empire, person)?.GetID() ?? ""
            };
            CourtSystem.Log(state, "court_log_zhishi_ask", OfficeName(office), person.Name, person.Age);
            LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} {person.Name} 年 {person.Age} 乞骸骨");
            return;
        }
    }

    private static void TryQifu(Empire empire, CourtState state)
    {
        if (state.retirees.Count == 0) return;
        bool need = CorpsSystem.IsAtWar(empire.CoreKingdom) || empire.Legitimacy < 40;
        if (!need && VacantOffice(empire, null) == null) return;
        if (Random.value >= (need ? 0.35f : 0.15f)) return;
        CourtRetiree retiree = state.retirees.Where(one => CanRecall(empire, one) && CourtSystem.FindFaction(empire, one.faction) != null)
            .OrderBy(_ => Random.value).FirstOrDefault();
        if (retiree == null) return;
        PersonView person = PersonView.Of(retiree.actor, retiree.kin);
        state.affair = new CourtAffair
        {
            kind = "qifu", since = World.world.getCurWorldTime(), actor = person.Id, kin = person.Identity?.id ?? -1L, name = person.Name,
            faction = retiree.faction
        };
        CourtSystem.Log(state, "court_log_qifu_ask", CourtSystem.FindFaction(empire, retiree.faction).Name, person.Name);
        LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} 请起复 {person.Name}");
    }

    private static void TryMizhe(Empire empire, CourtState state)
    {
        if (state.mizhe) return;
        RulerQualitySystem.Grade grade = RulerQualitySystem.Of(empire);
        // 猜忌之君、明察之君、入主之朝，或权臣当国时，近臣请开密折
        float chance = 0.04f;
        if (grade is RulerQualitySystem.Grade.Wise or RulerQualitySystem.Grade.Tyrant) chance += 0.06f;
        if (CompositeEmpireService.IsComposite(empire)) chance += 0.06f;
        if (CourtSystem.AgendaSetterPerson(empire) is { Alive: true } setter && setter.Id != empire.EmperorPerson.Id) chance += 0.03f;
        if (Random.value >= chance) return;
        PersonView proposer = CourtSystem.CoreOfficeHolders(empire.CoreKingdom)
            .Where(person => person.Alive && person.Id != empire.EmperorPerson.Id && person.Id != CourtSystem.AgendaSetterPerson(empire).Id)
            .OrderBy(_ => Random.value).FirstOrDefault();
        if (!proposer.Alive) return;
        state.affair = new CourtAffair
        {
            kind = "mizhe_open", since = World.world.getCurWorldTime(), actor = proposer.Id, kin = proposer.Identity?.id ?? -1L,
            name = proposer.Name
        };
        CourtSystem.Log(state, "court_log_mizhe_ask", proposer.Name);
        LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} {proposer.Name} 请开密折");
    }

    // 密折行用中：每年密奏揭出一事；内阁一派怨、士林非议；一成五泄露
    private static void MizheYearly(Empire empire, CourtState state, List<FixedFaction> factions)
    {
        Change(empire, -1f);
        FixedFaction cabinet = CourtSystem.FactionOf(empire, CourtSystem.AgendaSetterPerson(empire));
        if (cabinet != null)
        {
            CourtFactionState data = CourtSystem.FactionState(empire, cabinet);
            data.grievance = Mathf.Min(100f, data.grievance + 3f);
        }
        float roll = Random.value;
        if (roll < 0.4f && MaladySystem.Applies(empire))
        {
            MaladySystem.Relieve(empire, MaladySystem.Graft, 3f);
            CourtSystem.Log(state, "court_log_mizhe_graft");
        }
        else if (roll < 0.75f && factions.Count > 0)
        {
            FixedFaction strongest = factions.OrderByDescending(faction => CourtSystem.FactionState(empire, faction).capital).First();
            CourtFactionState data = CourtSystem.FactionState(empire, strongest);
            data.capital *= 0.7f;
            CourtSystem.Log(state, "court_log_mizhe_clique", strongest.Name);
        }
        else
        {
            empire.AddMandate(1);
            CourtSystem.Log(state, "court_log_mizhe_frontier");
        }
        if (state.affair != null || Random.value >= 0.15f) return;
        // 泄露：某人所上密折被内阁或被参之人得知
        PersonView writer = CourtSystem.CoreOfficeHolders(empire.CoreKingdom)
            .Where(person => person.Alive && person.Id != empire.EmperorPerson.Id).OrderBy(_ => Random.value).FirstOrDefault();
        if (!writer.Alive) return;
        state.affair = new CourtAffair
        {
            kind = "mizhe_leak", since = World.world.getCurWorldTime(), actor = writer.Id, kin = writer.Identity?.id ?? -1L, name = writer.Name,
            faction = CourtSystem.FactionOf(empire, writer)?.GetID() ?? ""
        };
        CourtSystem.Log(state, "court_log_mizhe_leak", writer.Name);
        LogService.LogInfo($"[EmpireCraft][清议] {empire.GetEmpireName()} 密折泄露：{writer.Name}");
    }

    #endregion

    #region 起复的去处

    private static bool CanRecall(Empire empire, CourtRetiree retiree)
    {
        PersonView person = PersonView.Of(retiree.actor, retiree.kin);
        return person.Alive && person.Age < RecallMaxAge && !person.IsOnOffice() && RecallOffice(empire, retiree, person) != null;
    }

    // 起复的去处：中枢有空缺补空缺，不然回原职(原职的人改候补)
    private static OfficeObject RecallOffice(Empire empire, CourtRetiree retiree, PersonView person)
    {
        OfficeObject vacant = VacantOffice(empire, person);
        if (vacant != null) return vacant;
        if (retiree == null || !OfficeManager.Offices.TryGetValue(retiree.office_id, out OfficeObject old) || old == null) return null;
        if (CourtEmpire(old) != empire) return null;
        PersonView holder = old.GetHolder();
        if (holder.Alive && (holder.Id == empire.EmperorPerson.Id || holder.Id == CourtSystem.AgendaSetterPerson(empire).Id)) return null;
        return old;
    }

    // 中枢(核心官与各部)空着的官职；person 为空只看有没有空缺
    private static OfficeObject VacantOffice(Empire empire, PersonView? person)
    {
        var center = empire?.data?.centerOffice;
        if (center == null) return null;
        IEnumerable<long> ids = (center.CoreOffices ?? new List<long>()).Concat(center.Divisions ?? new List<long>());
        foreach (long id in ids)
        {
            if (!OfficeManager.Offices.TryGetValue(id, out OfficeObject office) || office == null || office.actor_id > 0) continue;
            if (person == null) return office;
            if (office.Accepts(person.Value)) return office;
        }
        return null;
    }

    #endregion

    #region 定夺

    private static bool ValidElder(Empire empire, CourtAffair affair)
    {
        PersonView person = PersonView.Of(affair.actor, affair.kin);
        if (!person.Alive) return false;
        CourtState state = CourtSystem.State(empire);
        return affair.kind switch
        {
            "zhishi" => OfficeManager.Offices.TryGetValue(affair.office, out OfficeObject office) && office.GetHolder().Id == person.Id,
            "qifu" => state.retirees?.Any(retiree => retiree.actor == affair.actor) == true && !person.IsOnOffice(),
            "mizhe_open" => !state.mizhe,
            _ => state.mizhe
        };
    }

    private static string DescribeElder(Empire empire, CourtAffair affair)
    {
        PersonView person = PersonView.Of(affair.actor, affair.kin);
        switch (affair.kind)
        {
            case "zhishi":
                OfficeManager.Offices.TryGetValue(affair.office, out OfficeObject office);
                return string.Format(CourtCustoms.Text("court_affair_zhishi", empire), OfficeName(office), affair.name, person.Age);
            case "qifu":
                return string.Format(CourtCustoms.Text("court_affair_qifu", empire), CourtSystem.FindFaction(empire, affair.faction)?.Name ?? "", affair.name,
                    CorpsSystem.IsAtWar(empire.CoreKingdom) ? CourtCustoms.Text("court_qifu_war", empire) : CourtCustoms.Text("court_qifu_vacant", empire));
            case "mizhe_open":
                return string.Format(CourtCustoms.Text("court_affair_mizhe_open", empire), affair.name);
            default:
                return string.Format(CourtCustoms.Text("court_affair_mizhe_leak", empire), affair.name);
        }
    }

    private static string AiChoiceElder(Empire empire, CourtAffair affair, RulerQualitySystem.Grade grade)
    {
        float roll = Random.value;
        switch (affair.kind)
        {
            case "zhishi":
            {
                PersonView person = PersonView.Of(affair.actor, affair.kin);
                bool key = CourtSystem.AgendaSetterPerson(empire).Id == person.Id || CourtSystem.MinisterPerson(empire).Id == person.Id;
                if (key && person.Age < 75 && roll < 0.5f) return "keep";
                return empire.CoreKingdom.GetMoney() >= Cost(empire, "grant_gold") * 3 && Random.value < 0.4f ? "grant_gold" : "retire";
            }
            case "qifu":
                if (grade == RulerQualitySystem.Grade.Tyrant) return roll < 0.2f ? "recall" : "no_recall";
                return roll < 0.5f ? "recall" : roll < 0.8f ? "consult" : "no_recall";
            case "mizhe_open":
                return grade is RulerQualitySystem.Grade.Tyrant or RulerQualitySystem.Grade.Wise || CompositeEmpireService.IsComposite(empire)
                    ? roll < 0.7f ? "adopt" : "reject_mizhe"
                    : roll < 0.35f ? "adopt" : "reject_mizhe";
            default:
                if (grade == RulerQualitySystem.Grade.Tyrant) return roll < 0.7f ? "investigate" : "let_be";
                return roll < 0.3f ? "investigate" : roll < 0.5f ? "abolish" : "let_be";
        }
    }

    private static string ResolveElder(Empire empire, CourtState state, CourtAffair affair, PersonView person, string option, bool paid)
    {
        switch (affair.kind)
        {
            case "zhishi":
            {
                OfficeManager.Offices.TryGetValue(affair.office, out OfficeObject office);
                string officeName = OfficeName(office);
                if (option == "keep")
                {
                    person.AddRenown(10);
                    if (CourtSystem.FindFaction(empire, affair.faction) is FixedFaction faction) CourtSystem.FactionState(empire, faction).favor += 3f;
                    return CourtSystem.Log(state, "court_log_zhishi_keep", person.Name);
                }
                bool gold = option == "grant_gold";
                if (gold && !paid)
                {
                    int cost = Cost(empire, option);
                    if (empire.CoreKingdom.GetMoney() < cost) gold = false;
                    else empire.CoreKingdom.SubMoney(cost, TreasuryCategory.Rites);
                }
                Retire(empire, state, person, office, officeName, affair.faction);
                person.AddRenown(gold ? 40 : 20);
                Change(empire, gold ? 2f : 1f);
                if (gold && CourtSystem.FindFaction(empire, affair.faction) is FixedFaction own)
                {
                    CourtFactionState data = CourtSystem.FactionState(empire, own);
                    data.grievance = Mathf.Max(0f, data.grievance - 5f);
                }
                return CourtSystem.Log(state, gold ? "court_log_zhishi_gold" : "court_log_zhishi_grant", person.Name, officeName);
            }
            case "qifu":
            {
                FixedFaction faction = CourtSystem.FindFaction(empire, affair.faction);
                switch (option)
                {
                    case "recall":
                    {
                        CourtRetiree retiree = state.retirees.FirstOrDefault(one => one.actor == person.Id);
                        OfficeObject office = RecallOffice(empire, retiree, person);
                        if (office == null) goto case "consult";
                        if (person.Identity != null) person.Identity.retired = false;
                        state.retirees.RemoveAll(one => one.actor == person.Id);
                        PersonView displaced = office.GetHolder();
                        if (displaced.Alive) FactionPeople.Dismiss(displaced);
                        office.SetPerson(person);
                        if (office.GetHolder().Id != person.Id) goto case "consult";
                        if (faction != null)
                        {
                            CourtSystem.FactionState(empire, faction).favor += 5f;
                            foreach (FixedFaction other in CourtSystem.Factions(empire).Where(other => other != faction))
                            {
                                CourtFactionState data = CourtSystem.FactionState(empire, other);
                                data.grievance = Mathf.Min(100f, data.grievance + 3f);
                            }
                        }
                        empire.AddMandate(1);
                        Change(empire, 3f);
                        return CourtSystem.Log(state, "court_log_qifu_recall", person.Name, OfficeName(office));
                    }
                    case "consult":
                        empire.AddMandate(1);
                        Change(empire, 1f);
                        person.AddRenown(10);
                        return CourtSystem.Log(state, "court_log_qifu_consult", person.Name);
                    default:
                        if (faction != null)
                        {
                            CourtFactionState data = CourtSystem.FactionState(empire, faction);
                            data.grievance = Mathf.Min(100f, data.grievance + 4f);
                        }
                        return CourtSystem.Log(state, "court_log_qifu_decline", person.Name);
                }
            }
            case "mizhe_open":
                if (option != "adopt") return CourtSystem.Log(state, "court_log_mizhe_decline", person.Name);
                state.mizhe = true;
                state.mizhe_since = World.world.getCurWorldTime();
                person.AddRenown(10);
                return CourtSystem.Log(state, "court_log_mizhe_adopt", person.Name);
            default:
                switch (option)
                {
                    case "investigate":
                    {
                        // 严查：揪出一个泄密的罢官
                        PersonView leaker = CourtSystem.CoreOfficeHolders(empire.CoreKingdom)
                            .Where(other => other.Alive && other.Id != person.Id && other.Id != empire.EmperorPerson.Id).OrderBy(_ => Random.value)
                            .FirstOrDefault();
                        Change(empire, -3f);
                        if (!leaker.Alive) return CourtSystem.Log(state, "court_log_mizhe_investigate_none");
                        FactionPeople.Dismiss(leaker);
                        return CourtSystem.Log(state, "court_log_mizhe_investigate", leaker.Name);
                    }
                    case "abolish":
                    {
                        state.mizhe = false;
                        Change(empire, 5f);
                        FixedFaction cabinet = CourtSystem.FactionOf(empire, CourtSystem.AgendaSetterPerson(empire));
                        if (cabinet != null)
                        {
                            CourtFactionState data = CourtSystem.FactionState(empire, cabinet);
                            data.grievance = Mathf.Max(0f, data.grievance - 5f);
                        }
                        return CourtSystem.Log(state, "court_log_mizhe_abolish");
                    }
                    default:
                    {
                        if (CourtSystem.FindFaction(empire, affair.faction) is FixedFaction faction)
                        {
                            CourtFactionState data = CourtSystem.FactionState(empire, faction);
                            data.grievance = Mathf.Min(100f, data.grievance + 8f);
                        }
                        Change(empire, -3f);
                        return CourtSystem.Log(state, "court_log_mizhe_ignore", person.Name);
                    }
                }
        }
    }

    // 准其致仕：去官、在籍
    private static void Retire(Empire empire, CourtState state, PersonView person, OfficeObject office, string officeName, string faction)
    {
        if (office != null && office.GetHolder().Id == person.Id) office.RemoveActor();
        if (person.Identity != null) person.Identity.retired = true;
        state.retirees ??= new List<CourtRetiree>();
        state.retirees.RemoveAll(retiree => retiree.actor == person.Id);
        state.retirees.Insert(0, new CourtRetiree
        {
            actor = person.Id, kin = person.Identity?.id ?? -1L, name = person.Name, office = officeName, office_id = office?.OfficeID ?? -1L,
            faction = faction,
            since = World.world.getCurWorldTime()
        });
        if (state.retirees.Count > RetireeCap) state.retirees.RemoveRange(RetireeCap, state.retirees.Count - RetireeCap);
    }

    #endregion

    // 手机上的边将上密折(TerminalHost.General)：本朝行密折时才能上；返回是否泄露
    public static bool GeneralMemorialLeaks() => Random.value < 0.2f;
}
