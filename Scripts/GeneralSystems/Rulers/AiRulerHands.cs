#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主对人物下手(用户 2026-12-19"让 AI 有更大的权限操控人物""夺民间的商号，多纳妾室，壮大宗族")：
//   抄没商号(CompanySystem.Confiscate)、抑豪强(世家「打压」)、纳妃(按族谱纳妾，同 OfficeSelector 的虚拟妃嫔)、求嗣(RoyalHouseSystem.Beget)、
//   宗室任官(照任官)、赐爵(恩赏爵位，同终端封官)、下狱(诏狱)、赐死、贬黜(罢官，宗室削籍)。
// 跟别的事一样先照游戏规则核过(Why)再办(Run)；后果走现成的路：东家记仇、门第受挫、派系失宠生怨、亲族结仇。数值在 AiRuler.json 的 hands
public static class AiRulerHands
{
    private static AiRulerRules Rules => AiRulerBook.Rules;
    private static AiRulerHandRules Set => Rules.hands;
    private static readonly HashSet<string> Ids = new() { "seize_firm", "take_firm", "seize_clan", "consort", "beget", "kin_post", "ennoble", "jail", "execute", "demote" };
    // 要点名一人、名单列在【人物】里的几件
    private static readonly string[] OnPeople = { "kin_post", "ennoble", "jail", "execute", "demote" };

    public static bool Owns(string id) => Ids.Contains(id);

    private static double Now => World.world.getCurWorldTime();

    // ───────── 名单 ─────────
    // 管得着的只有一国之主那一层：独立之国，或帝国的中央
    private static CompanyRealm Realm(Kingdom self) => CompanyRealm.Of(self) is { } realm && realm.Core == self ? realm : null;

    // 抄得的商号：本国私家的、商号年代的、没有靠山的，最富的在前
    private static List<CompanyData> Firms(Kingdom self)
    {
        CompanyRealm realm = Realm(self);
        if (realm == null) return new List<CompanyData>();
        return CompanySystem.All.Where(company => company != null && !company.state && !CompanySystem.IsCharter(company) && company.foreign_empire_id < 0 && company.capital > 0f &&
                                                  CompanyRules.FormOf(company).guild && CompanySystem.HostOf(company) == realm && !CompanySystem.Protected(company))
            .OrderByDescending(company => company.capital).ToList();
    }

    private static GentryAct Suppress => GentrySystem.Acts.First(act => act.Id == "suppress");

    // 郡望在本国的世家豪族(不含本家)，门第高的在前
    private static List<SpecificClan> Clans(Kingdom self)
    {
        CompanyRealm realm = Realm(self);
        if (realm == null) return new List<SpecificClan>();
        return realm.Cities.SelectMany(GentrySystem.SeatedIn).Distinct().Where(clan => !GentrySystem.IsRoyal(clan, realm))
            .OrderByDescending(clan => clan.gentry_pedigree).ToList();
    }

    private static SpecificClan ClanOf(string value)
    {
        long id = AiRulerRules.Number(value);
        return id >= 0L ? SpecificClanManager.Get(id) : null;
    }

    // 族里一位适龄、未婚、不同宗、非近亲的女子(没有实体的，按族谱纳，不落成)
    private static PersonalClanIdentity Bride(SpecificClan clan, PersonalClanIdentity lord) =>
        clan?.LivingPeople.FirstOrDefault(person => person != null && KinRoster.Virtual(person) && person.sex == ActorSex.Female && person.age >= KinRoster.AdultAge &&
                                                    person.age <= Set.bride_age && !person.is_concubine && !person.hasLover() &&
                                                    !SpecificClanManager.SameLineage(person._specificClan, lord._specificClan) && !KinshipRules.AreCloseKin(lord, person) &&
                                                    person.IsFreeToMarry(lord.id));

    private static int Consorts(PersonalClanIdentity lord) => lord.concubines?.Count(pair => SpecificClanManager.getPerson(pair.Item2)?.is_alive == true) ?? 0;

    // 可点名的人：朝臣、城主、将领(召见名册里的，各国君主不算)，再是宗室
    private static List<PersonView> Court(Kingdom self) => AudienceRoster.People(self).Where(person => person.Alive && person.Id > 0 && !person.IsKing).ToList();

    private static List<PersonView> Kin(Kingdom self)
    {
        PersonView ruler = self.RulerPerson();
        SpecificClan house = ruler.Identity?._specificClan;
        if (house == null) return new List<PersonView>();
        return house.LivingPeople.Where(person => person != null && person.id != ruler.Identity.id).Select(PersonView.Of)
            .Where(person => person is { Alive: true, Adult: true } && person.Id > 0 && !person.IsKing && EmpireLawSystem.IsRoyalKin(person, self))
            .OrderByDescending(person => person.Renown).ToList();
    }

    private static PersonView Known(Kingdom self, long id) =>
        id <= 0L ? default : Court(self).Concat(Kin(self)).FirstOrDefault(person => person.Id == id);

    private static bool IsKin(Kingdom self, PersonView person) => person.Alive && EmpireLawSystem.IsRoyalKin(person, self);

    // ───────── 办不成的缘由 ─────────
    // value 为空、target 小于 0 时只看这件事眼下能不能办
    public static string Why(AiRulerSeat seat, string id, Kingdom self, string value, long target)
    {
        bool asked = !string.IsNullOrEmpty(value) || target >= 0L;
        PersonView ruler = self.RulerPerson();
        if (!ruler.Alive || ruler.Identity == null) return "ai_ruler_why_person";
        switch (id)
        {
            case "seize_firm":
            case "take_firm":
            {
                // 收归宗族：本家的不算，本家没人也收不了
                List<CompanyData> firms = Firms(self);
                if (id == "take_firm")
                {
                    if (ruler.Identity._specificClan is not { } house) return "ai_ruler_why_person";
                    firms = firms.Where(company => company.clan_id != house.id).ToList();
                }
                if (!asked) return firms.Count > 0 ? null : "ai_ruler_why_firm";
                long no = AiRulerRules.Number(value);
                return firms.Exists(company => company.id == no) ? null : "ai_ruler_why_firm";
            }
            case "seize_clan":
            {
                if (!asked) return Clans(self).Any(clan => Suppress.Blocked(clan) == null && !AiRulerWorks.Lately(seat, "clan" + clan.id, Set.clan_gap_years)) ? null : "ai_ruler_why_clan";
                SpecificClan clan = ClanOf(value);
                if (clan == null || !Clans(self).Contains(clan)) return "ai_ruler_why_clan";
                return AiRulerWorks.Lately(seat, "clan" + clan.id, Set.clan_gap_years) ? "ai_ruler_why_lately" : Suppress.Blocked(clan);
            }
            case "consort":
            {
                if (!ruler.Male || !ruler.Adult) return "ai_ruler_why_consort";
                if (!HelperFunc.OfficeSelector.HaremAllowed) return "ai_ruler_why_law";
                if (Consorts(ruler.Identity) >= Set.consorts_most) return "ai_ruler_why_harem_full";
                if (!asked) return Clans(self).Any(clan => Bride(clan, ruler.Identity) != null) ? null : "ai_ruler_why_bride";
                SpecificClan clan = ClanOf(value);
                return clan != null && Clans(self).Contains(clan) && Bride(clan, ruler.Identity) != null ? null : "ai_ruler_why_bride";
            }
            case "beget":
                if (AiRulerWorks.Lately(seat, "beget", Set.beget_gap_years)) return "ai_ruler_why_lately";
                return RoyalHouseSystem.CanBeget(ruler.Identity) ? null : "ai_ruler_why_beget";
            case "kin_post":
            {
                if (AiRulerWorks.Court(self) is not { } court || CourtSystem.DeciderPerson(court).role != "emperor") return "ai_ruler_why_regent";
                List<PersonView> idle = Kin(self).Where(person => !person.InOffice).ToList();
                if (!asked) return AiRulerWorks.Offices(seat, court).Count > 0 && idle.Count > 0 ? null : "ai_ruler_why_kin";
                if (AiRulerWorks.OfficeOf(court, value) is not { } office) return "ai_ruler_why_office";
                PersonView person = idle.FirstOrDefault(one => one.Id == target);
                if (!person.Alive) return "ai_ruler_why_kin";
                if (office.GetHolder().Alive && AiRulerWorks.Lately(seat, "office" + AiRulerRules.Number(value), Rules.post_years)) return "ai_ruler_why_post";
                return office.Accepts(person) ? null : "ai_ruler_why_person";
            }
            case "ennoble":
            {
                if (AiRulerWorks.Court(self) is not { } court) return "ai_ruler_why_court";
                if (court.CoreKingdom?.GetRegime()?.virtual_honorary_peerages is not { Count: > 0 }) return "ai_ruler_why_no_title";
                if (!asked) return Court(self).Concat(Kin(self)).Any(person => !TerminalHost.HoldsTitle(person)) ? null : "ai_ruler_why_no_title";
                PersonView person = Known(self, target);
                if (!person.Alive) return "ai_ruler_why_person";
                return TerminalHost.HoldsTitle(person) ? "ai_ruler_why_titled" : null;
            }
            case "jail":
            case "execute":
            case "demote":
            {
                if (id == "jail" && !EmpireLawSystem.Enabled) return "ai_ruler_why_law_off";
                if (!asked) return Court(self).Count + Kin(self).Count > 0 ? null : "ai_ruler_why_person";
                PersonView person = Known(self, target);
                if (!person.Alive) return "ai_ruler_why_person";
                if (id == "jail" && EmpireLawSystem.IsImprisoned(person.Identity)) return "ai_ruler_why_jailed";
                if (id == "demote" && !person.InOffice && !IsKin(self, person)) return "ai_ruler_why_demote";
                return null;
            }
        }
        return "diplomacy_reason_invalid";
    }

    // 记进决策里的名字：哪家商号、哪家大族、哪个人
    public static string Title(string id, Kingdom self, string value, long target)
    {
        switch (id)
        {
            case "seize_firm":
            case "take_firm":
                long no = AiRulerRules.Number(value);
                return CompanySystem.All.FirstOrDefault(company => company?.id == no)?.name ?? "";
            case "seize_clan":
            case "consort": return ClanOf(value) is { } clan ? AiRulerBrief.Plain(GentrySystem.JunWang(clan)) : "";
            case "beget": return "";
        }
        PersonView person = Known(self, target);
        return person.Alive ? person.Name : "";
    }

    // ───────── 去办 ─────────
    public static string Run(AiRulerSeat seat, string id, Kingdom self, AiRulerDeed deed)
    {
        PersonView ruler = self.RulerPerson();
        Empire empire = self.IsEmpire() ? self.GetEmpire() : null;
        long money = self.GetMoney();
        switch (id)
        {
            case "seize_firm":
            {
                long no = AiRulerRules.Number(deed.value);
                CompanyData company = CompanySystem.All.FirstOrDefault(one => one?.id == no);
                string refused = CompanySystem.Confiscate(company);
                if (refused != null) return refused;
                deed.gain = string.Format(LM.Get("ai_ruler_gain_seized"), Math.Max(0L, self.GetMoney() - money));
                return null;
            }
            case "take_firm":
            {
                // 交给闲居的宗室打理(壮大本家)，没有就记在君主本人名下
                long no = AiRulerRules.Number(deed.value);
                CompanyData company = CompanySystem.All.FirstOrDefault(one => one?.id == no);
                PersonalClanIdentity keeper = Kin(self).FirstOrDefault(person => !person.InOffice).Identity ?? ruler.Identity;
                string refused = CompanySystem.Annex(company, ruler.Identity._specificClan, keeper, ruler);
                if (refused != null) return refused;
                deed.gain = string.Format(LM.Get("ai_ruler_gain_annexed"), keeper.name);
                return null;
            }
            case "seize_clan":
            {
                SpecificClan clan = ClanOf(deed.value);
                string refused = Suppress.Act(clan);
                if (refused != null) return refused;
                seat.last["clan" + clan.id] = Now;
                long seized = self.GetMoney() - money;
                deed.gain = seized > 0L ? string.Format(LM.Get("ai_ruler_gain_seized"), seized) : LM.Get("ai_ruler_gain_demoted");
                return null;
            }
            case "consort":
            {
                SpecificClan clan = ClanOf(deed.value);
                PersonalClanIdentity lord = ruler.Identity, consort = Bride(clan, lord);
                if (consort == null) return "ai_ruler_why_bride";
                // 按族谱纳妾(同 OfficeSelector.VirtualConsort)：妾的配偶记君主，君主的妾室名单记她
                consort.lover = (lord.specific_clan_id, lord.id);
                consort.is_main = false;
                consort.is_concubine = true;
                lord.is_main = true;
                lord.concubines ??= new List<(long specific_clan, long identity)>();
                if (!lord.concubines.Contains((consort.specific_clan_id, consort.id))) lord.concubines.Add((consort.specific_clan_id, consort.id));
                PersonView bride = PersonView.Of(consort);
                ruler.Body?.RecordAddLoverTime();
                ruler.Note(string.Format(LM.Get("personal_history_took_concubine"), bride.Name), "personal_history_took_concubine", -1L, consort.id);
                bride.Note(string.Format(LM.Get("personal_history_became_concubine"), ruler.Name), "personal_history_became_concubine", ruler.Id, lord.id);
                if (ruler.City != null) bride.MoveTo(ruler.City);
                deed.target = bride.Name;
                deed.gain = AiRulerBrief.Plain(GentrySystem.JunWang(clan));
                return null;
            }
            case "beget":
                if (!RoyalHouseSystem.Beget(ruler.Identity)) return "ai_ruler_why_beget";
                seat.last["beget"] = Now;
                deed.gain = LM.Get("ai_ruler_gain_child");
                return null;
            case "kin_post":
            {
                OfficeObject office = AiRulerWorks.OfficeOf(empire, deed.value);
                PersonView person = Known(self, deed.target_id), before = office.GetHolder();
                deed.from = before.Alive ? before.Name : "";
                deed.to = AiRulerWorks.OfficeName(office);
                office.SetPerson(person);
                if (office.actor_id != person.Id) return "ai_ruler_why_person";
                seat.last["post" + person.Id] = seat.last["office" + AiRulerRules.Number(deed.value)] = Now;
                return null;
            }
            case "ennoble":
            {
                PersonView person = Known(self, deed.target_id);
                if (!TerminalHost.GrantTitle(empire, person)) return "ai_ruler_why_no_title";
                Sway(empire, person, Set.ennoble_favor, 0f);
                return null;
            }
            case "jail":
            {
                PersonView person = Known(self, deed.target_id);
                FactionPeople.Dismiss(person);
                if (!EmpireLawSystem.Jail(person.Identity, self, Set.jail_years)) return "ai_ruler_why_jailed";
                FactionPeople.Bio(person, string.Format(LM.Get("ai_ruler_bio_jailed"), ruler.Name), ruler);
                PersonalTieSystem.MakeRivals(person, ruler, PersonalTieSystem.CauseDismissed);
                Sway(empire, person, Set.jail_favor, Set.jail_grievance);
                deed.gain = string.Format(LM.Get("ai_ruler_gain_jail"), Set.jail_years);
                Record(self, empire, "ai_ruler_history_jail", ruler, person);
                return null;
            }
            case "execute":
            {
                PersonView person = Known(self, deed.target_id);
                // 亲族记下血仇(父、子女里在世的头几位)
                List<PersonView> kin = new[] { person.Identity.father }.Concat(person.Identity.children ?? new List<long>())
                    .Select(SpecificClanManager.getPerson).Where(one => one?.is_alive == true).Take(Set.avengers).Select(PersonView.Of).ToList();
                FixedFaction faction = empire != null && CourtSystem.Applies(empire) ? CourtSystem.FactionOf(empire, person) : null;
                FactionPeople.Execute(person, string.Format(LM.Get("ai_ruler_death_cause"), ruler.Name), ruler);
                foreach (PersonView avenger in kin.Where(one => one.Alive && one.Id != ruler.Id)) PersonalTieSystem.MakeRivals(avenger, ruler, PersonalTieSystem.CauseKinKilled);
                if (faction != null)
                {
                    CourtSystem.AdjustFaction(empire, faction, "favor", Set.death_favor);
                    CourtSystem.AdjustFaction(empire, faction, "grievance", Set.death_grievance);
                    foreach (FixedFaction other in CourtSystem.Factions(empire).Where(other => other != faction)) CourtSystem.AdjustFaction(empire, other, "grievance", Set.death_others);
                }
                Record(self, empire, "ai_ruler_history_execute", ruler, person);
                return null;
            }
            case "demote":
            {
                PersonView person = Known(self, deed.target_id);
                bool kin = IsKin(self, person);
                deed.from = person.InOffice ? AiRulerBrief.Plain(AudienceGuest.PostOf(person)) : "";
                FactionPeople.Dismiss(person);
                // 宗室削籍为民：往后不再算宗室(立嗣、亲王、量刑的皇亲砝码都不认)
                if (kin) person.Identity.stripped_royal = true;
                FactionPeople.Bio(person, string.Format(LM.Get(kin ? "ai_ruler_bio_stripped" : "ai_ruler_bio_demoted"), ruler.Name), ruler);
                PersonalTieSystem.MakeRivals(person, ruler, PersonalTieSystem.CauseDismissed);
                Sway(empire, person, Set.demote_favor, Set.demote_grievance);
                deed.gain = LM.Get(kin ? "ai_ruler_gain_stripped" : "ai_ruler_gain_dismissed");
                return null;
            }
        }
        return "diplomacy_reason_failed";
    }

    // 他那一派跟着失宠、生怨(朝堂制的帝国才有派系)
    private static void Sway(Empire empire, PersonView person, float favor, float grievance)
    {
        if (empire == null || !CourtSystem.Applies(empire) || CourtSystem.FactionOf(empire, person) is not { } faction) return;
        if (favor != 0f) CourtSystem.AdjustFaction(empire, faction, "favor", favor);
        if (grievance != 0f) CourtSystem.AdjustFaction(empire, faction, "grievance", grievance);
    }

    private static void Record(Kingdom self, Empire empire, string key, PersonView ruler, PersonView person)
    {
        string text = string.Format(LM.Get(key), self.GetKingdomName(), ruler.Name, person.Name);
        if (empire != null) EventRecorder.Record(empire, text, person, self);
        else EventRecorder.Record(self, text, person);
    }

    // ───────── 写进国情 ─────────
    // 附在可行之事后头：可填哪些商号、大族、官职
    public static string Options(AiRulerSeat seat, string id, Kingdom self)
    {
        string List(string key, IEnumerable<string> items) => AiRulerBrief.Say(key, string.Join(LM.Get("list_separator"), items));
        PersonView ruler = self.RulerPerson();
        switch (id)
        {
            case "seize_firm":
            case "take_firm":
                long house = ruler.Identity?._specificClan?.id ?? -1L;
                return List("options", Firms(self).Where(company => id == "seize_firm" || company.clan_id != house).Take(Rules.max_options).Select(company => AiRulerBrief.Say("firm", company.id, AiRulerBrief.Plain(company.name),
                    company.owner_name ?? "—", Mathf.FloorToInt(company.capital))));
            case "seize_clan":
                return List("options", Clans(self).Where(clan => Suppress.Blocked(clan) == null && !AiRulerWorks.Lately(seat, "clan" + clan.id, Set.clan_gap_years))
                    .Take(Rules.max_options).Select(Clan));
            case "consort":
                return List("options", Clans(self).Where(clan => ruler.Identity != null && Bride(clan, ruler.Identity) != null).Take(Rules.max_options).Select(Clan)) +
                       AiRulerBrief.Say("consorts", ruler.Identity == null ? 0 : Consorts(ruler.Identity), Set.consorts_most);
            case "kin_post":
                return "；" + List("offices", AiRulerWorks.Offices(seat, AiRulerWorks.Court(self)).Select(item =>
                {
                    PersonView holder = item.office.GetHolder();
                    return AiRulerBrief.Say("office", "O" + item.slot, AiRulerWorks.OfficeName(item.office), holder.Alive ? holder.Name : AiRulerBrief.Say("office_vacant"));
                }));
        }
        return "";
    }

    private static string Clan(SpecificClan clan) => AiRulerBrief.Say("clan", clan.id, AiRulerBrief.Plain(GentrySystem.JunWang(clan)), Mathf.RoundToInt(clan.gentry_pedigree));

    // 【人物】：点名办事(任官、赐爵、下狱、赐死、贬黜)用的人，朝臣在前、宗室在后；这几件一件都办不了就不列
    public static IEnumerable<string> Brief(AiRulerSeat seat, Kingdom self)
    {
        if (!Rules.acts.Any(act => OnPeople.Contains(act.id) && seat.Holds(act.power) && Why(seat, act.id, self, "", -1L) == null)) yield break;
        int most = Rules.Detail(seat.detail).targets;
        List<PersonView> court = Court(self).Take(most).ToList();
        if (court.Count > 0)
            yield return AiRulerBrief.Say("people_court", string.Join(LM.Get("list_separator"), court.Select(person =>
                AiRulerBrief.Say("person", person.Id, person.Name, AiRulerBrief.Plain(AudienceGuest.PostOf(person)), person.Age))));
        List<PersonView> kin = Kin(self).Take(most).ToList();
        if (kin.Count > 0)
            yield return AiRulerBrief.Say("people_kin", string.Join(LM.Get("list_separator"), kin.Select(person =>
                AiRulerBrief.Say("person", person.Id, person.Name, person.InOffice ? AiRulerBrief.Plain(AudienceGuest.PostOf(person)) : AiRulerBrief.Say("person_idle"), person.Age))));
    }
}
#endif
