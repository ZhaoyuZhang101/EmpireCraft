using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Regimes.TemporaryFactions;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.Terminal;

// 扮演官员的各条命令(席位、数据见 TerminalHost.Official)
public static partial class TerminalHost
{
    // 国色(同游戏窗口标题栏的取法，见 ShellArt.Nation)：旗面底色，太亮太暗的收一收
    private static string FlagTint(Kingdom kingdom)
    {
        Color32 ground = new Color32(0x6B, 0x2A, 0x20, 255);
        try
        {
            ground = KingdomFlagSystem.PixelsOf(kingdom)?.Ground ?? (Color32)(kingdom.getColor()?.getColorMain() ?? (Color)ground);
        }
        catch (Exception)
        {
            // 旗还没画好：照默认的漆红
        }
        Color.RGBToHSV(ground, out float hue, out float saturation, out float value);
        Color32 tone = Color.HSVToRGB(hue, Mathf.Min(saturation, 0.78f), Mathf.Clamp(value, 0.28f, 0.5f));
        return "#" + tone.r.ToString("x2") + tone.g.ToString("x2") + tone.b.ToString("x2");
    }

    private static bool OfficialDecree(Seat seat, string id, string target, string choice)
    {
        if (id == null || !id.StartsWith("official:", StringComparison.Ordinal)) return false;
        string what = id.Substring(9);
        if (what == "take")
        {
            if (seat.Held || !long.TryParse(target, out long kin) || OfficialTaken(kin, seat)) return true;
            PersonView person = PersonView.Of(SpecificClanManager.getPerson(kin));
            if (!OfficialEligible(person)) return true;
            seat.Vacate("none");
            seat.PrinceKin = seat.GentryKin = seat.GeneralKin = -1;
            seat.OfficialKin = kin;
            OfficialBook.Of(person);
            seat.NextState = 0f;
            return true;
        }
        if (!OfficialMode(seat)) return true;
        PersonView me = OfficialOf(seat);
        OfficialRecord record = me.Alive ? OfficialBook.Of(me) : null;
        if (record == null) return true;
        string kind = OfficialPost(me, out OfficeObject office, out City city, out Kingdom realm, out Empire court);
        FixedFaction mine = court != null ? FactionOf(court, me) : null;
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        switch (what)
        {
            case "leave":
                seat.OfficialKin = -1;
                seat.Vacate("none");
                break;
            case "act":
                if (kind == "city") OfficialAct(seat, me, record, city, court, choice);
                break;
            case "case":
                if (kind == "city" && int.TryParse(target, out int index)) OfficialCaseChoice(seat, me, record, city, court, index, choice);
                break;
            case "plea":
                if (kind != "idle") record.plea = choice == "stay" || choice == "move" ? record.plea == choice ? "" : choice : "";
                break;
            case "grease":
                if (kind != "idle" && !record.greased && me.Money >= rules.grease_cost)
                {
                    me.AddMoney(-rules.grease_cost);
                    record.greased = true;
                    record.heat += rules.grease_heat;
                    OfficialSay(seat, record, LM.Get("terminal_official_r_grease"));
                }
                break;
            case "voice":
                OfficialVoiceNow(seat, me, record, kind, court, choice == "against" ? -1 : 1);
                break;
            case "pick":
                if (court != null && long.TryParse(target, out long who) && OfficialPeers(me, court, 12).Any(found => found.person.Id == who))
                    record.target = record.target == who ? -1 : who;
                break;
            case "crime":
                if (Array.IndexOf(OfficialCrimes, choice) >= 0) record.crime = choice;
                break;
            case "probe":
                OfficialProbe(seat, me, record, court);
                break;
            case "impeach":
                OfficialImpeach(seat, me, record, kind, office, court);
                break;
            case "recommend":
                OfficialRecommend(seat, me, record, court, mine, target, choice);
                break;
            case "bill":
                OfficialBill(seat, me, record, kind, court, mine, choice);
                break;
            case "move":
                OfficialMove(seat, me, record, kind, office, court, mine, choice);
                break;
        }
        seat.NextState = 0f;
        return true;
    }

    private static void OfficialSay(Seat seat, OfficialRecord record, string text)
    {
        OLog(record, text);
        Notify(seat, text, "court");
    }

    private static void OfficialRepute(OfficialRecord record, float delta) => record.repute = Mathf.Clamp(record.repute + delta, 0f, 100f);

    private static void OfficialFavor(OfficialRecord record, float delta) => record.favor = Mathf.Clamp(record.favor + delta, 0f, 100f);

    // 结怨的对头：本地门第最高的世家里在世的成年人(没有就不结)
    private static PersonView OfficialLocalFoe(PersonView me)
    {
        SpecificClan house = SpecificClanManager._specificClans
            .Where(clan => clan != null && clan.gentry && clan.Count > 0 && clan != me.Identity?._specificClan)
            .OrderByDescending(clan => clan.gentry_pedigree)
            .FirstOrDefault(clan => clan.LivingPeople.Select(PersonView.Of).Any(Local));
        return house == null ? default : house.LivingPeople.Select(PersonView.Of).Where(Local).OrderByDescending(person => person.Renown).FirstOrDefault();

        // 本国的成年族人，不是哪一国的君主
        bool Local(PersonView person) =>
            person.Alive && person.Adult && person.Identity != null && person.Kingdom == me.Kingdom && RulingRealm(person) == null;
    }

    // ───────── 施政 ─────────
    private static void OfficialAct(Seat seat, PersonView me, OfficialRecord record, City city, Empire court, string act)
    {
        if (Array.IndexOf(OfficialSeatRules.Acts, act) < 0) return;
        string blocked = OfficialActBlocked(me, record, act);
        if (blocked != null)
        {
            Notify(seat, blocked, "court");
            return;
        }
        OfficialActRule rule = OfficialSeatRules.Act(act);
        record.tokens--;
        if (rule.money > 0) me.AddMoney(-rule.money);
        if (rule.city_money_per_pop > 0f)
        {
            int gain = Mathf.RoundToInt(city.getPopulationPeople() * rule.city_money_per_pop);
            if (gain > 0) city.AddMoney(gain, act == "road" ? TreasuryCategory.CommercialTax : TreasuryCategory.LandTax);
        }
        if (rule.stability != 0f) Stab(city, rule.stability);
        if (rule.corruption != 0f) city.AddCorruptionRate(rule.corruption);
        if (rule.school_months > 0) record.school = Math.Max(record.school, MonthNow()) + rule.school_months;
        if (rule.repute != 0f) OfficialRepute(record, rule.repute);
        if (rule.heat != 0) record.heat += rule.heat;
        if (rule.landlord_grievance != 0f && court != null) ClaimPolicySystem.AddGrievance(court, SocialClass.Landlord, rule.landlord_grievance);
        string text = string.Format(LM.Get("terminal_official_r_" + act), city.GetCityName());
        if (rule.rival_chance > 0f && UnityEngine.Random.value < rule.rival_chance)
        {
            PersonView foe = OfficialLocalFoe(me);
            if (foe.Exists)
            {
                PersonalTieSystem.MakeRivals(me, foe, PersonalTieSystem.CauseDismissed);
                text += string.Format(LM.Get("terminal_official_r_foe"), foe.Name);
            }
        }
        OfficialSay(seat, record, text);
    }

    // ───────── 案牍 ─────────
    private static void OfficialCaseChoice(Seat seat, PersonView me, OfficialRecord record, City city, Empire court, int index, string option)
    {
        if (index < 0 || index >= record.cases.Count) return;
        OfficialCase item = record.cases[index];
        if (!OfficialCaseOptions.TryGetValue(item.kind, out string[] options) || Array.IndexOf(options, option) < 0) return;
        switch (item.kind + ":" + option)
        {
            case "annex:strict":
            {
                Stab(city, 3f);
                city.AddCorruptionRate(-0.02d);
                OfficialRepute(record, 4f);
                PersonView foe = OfficialLocalFoe(me);
                if (foe.Exists) PersonalTieSystem.MakeRivals(me, foe, PersonalTieSystem.CauseDismissed);
                break;
            }
            case "annex:mediate":
                Stab(city, 1f);
                break;
            case "annex:gift":
                me.AddMoney(600);
                record.heat += 2;
                OfficialRepute(record, -3f);
                city.AddCorruptionRate(0.02d);
                if (court != null) ClaimPolicySystem.AddGrievance(court, SocialClass.Peasant, 1f);
                break;
            case "squeeze:pay":
                if (me.Money < 400)
                {
                    Notify(seat, LM.Get("terminal_prince_poor"), "court");
                    return;
                }
                me.AddMoney(-400);
                OfficialFavor(record, 3f);
                record.heat++;
                break;
            case "squeeze:refuse":
                OfficialFavor(record, -4f);
                OfficialRepute(record, 3f);
                break;
            case "squeeze:report":
                // 拿到他索贿的实据：记进证据，盯上他
                if (item.who > 0)
                {
                    record.evidence[item.who] = Math.Min(10, (record.evidence.TryGetValue(item.who, out int had) ? had : 0) + 4);
                    record.target = item.who;
                    record.crime = "graft";
                }
                OfficialRepute(record, 1f);
                break;
            case "refugee:settle":
                if (me.Money < 300)
                {
                    Notify(seat, LM.Get("terminal_prince_poor"), "court");
                    return;
                }
                me.AddMoney(-300);
                Stab(city, 2f);
                OfficialRepute(record, 3f);
                break;
            case "refugee:enlist":
                city.AddMoney(Mathf.RoundToInt(city.getPopulationPeople() * 0.2f), TreasuryCategory.LandTax);
                Stab(city, -1f);
                break;
            default: // refugee:expel
                Stab(city, 1f);
                OfficialRepute(record, -3f);
                break;
        }
        record.cases.RemoveAt(index);
        OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_case"), LM.Get("terminal_official_case_" + item.kind),
            LM.Get("terminal_official_case_" + item.kind + "_" + option)));
    }

    // ───────── 附议、驳议 ─────────
    private static void OfficialVoiceNow(Seat seat, PersonView me, OfficialRecord record, string kind, Empire court, int side)
    {
        if (court == null || kind == "idle" || !CourtSystem.Applies(court)) return;
        CourtState state = CourtSystem.State(court);
        CourtMemorial memorial = state?.memorial;
        TemporaryFaction claim = memorial != null ? CourtSystem.FindClaim(court, memorial) : null;
        if (claim == null || memorial.stage >= 3 || record.voiced == memorial.proposed) return;
        record.voiced = memorial.proposed;
        memorial.god_factors ??= new List<CourtScaleFactor>();
        memorial.god_factors.Add(new CourtScaleFactor
        {
            key = side > 0 ? "court_scale_official_second" : "court_scale_official_object", value = side * OfficialVoice(record, kind), arg = me.Name
        });
        string issue = TerminalIntel.Strip(CourtSystem.IssueName(claim.type, court) ?? "");
        CourtSystem.Log(state, side > 0 ? "court_log_official_second" : "court_log_official_object", me.Name, issue);
        OfficialRepute(record, 1f);
        OfficialSay(seat, record, string.Format(LM.Get(side > 0 ? "terminal_official_r_second" : "terminal_official_r_object"), issue));
    }

    // ───────── 查访、弹劾 ─────────
    private static (PersonView person, string post, City city) OfficialTarget(PersonView me, OfficialRecord record, Empire court) =>
        court == null ? default : OfficialPeers(me, court, 12).FirstOrDefault(found => found.person.Id == record.target);

    private static void OfficialProbe(Seat seat, PersonView me, OfficialRecord record, Empire court)
    {
        (PersonView person, string post, City city) = OfficialTarget(me, record, court);
        if (!person.Exists || record.tokens <= 0) return;
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        record.tokens--;
        double venal = Venal(person, city);
        int had = record.evidence.TryGetValue(person.Id, out int ev) ? ev : 0;
        int gain = rules.probe_base + (int)Math.Round(venal * rules.probe_venal * UnityEngine.Random.value) + (me.Stat("intelligence") >= 12 ? 1 : 0);
        // 查不出什么的人：证据到不了上疏的线
        int cap = venal < 0.3d ? Math.Min(10, rules.clean_cap - 1) : 10;
        int now = Math.Min(cap, had + gain);
        record.evidence[person.Id] = Math.Max(had, now);
        OfficialSay(seat, record, string.Format(LM.Get(now > had ? "terminal_official_r_probe" : "terminal_official_r_probe_none"), person.Name));
    }

    private static LawType OfficialLaw(string crime) => crime == "abuse" ? LawType.滥用职权 : crime == "neglect" ? LawType.玩忽职守 : LawType.贪污;

    private static void OfficialImpeach(Seat seat, PersonView me, OfficialRecord record, string kind, OfficeObject office, Empire court)
    {
        (PersonView person, string post, City city) = OfficialTarget(me, record, court);
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        int evidence = person.Exists && record.evidence.TryGetValue(person.Id, out int ev) ? ev : 0;
        if (!person.Exists || kind == "idle" || record.tokens <= 0 || evidence < rules.need_evidence) return;
        record.tokens--;
        record.evidence.Remove(person.Id);
        record.target = -1;
        // 上了弹章，两人结怨
        PersonalTieSystem.MakeRivals(me, person, PersonalTieSystem.CauseImpeached);
        float odds = OfficialSeatRules.ImpeachOdds(rules, evidence, record.repute, record.favor);
        string text;
        if (UnityEngine.Random.value < odds)
        {
            Kingdom venue = person.Kingdom ?? court.CoreKingdom;
            LawEnforcementContext done = EmpireLawSystem.Prosecute(person, OfficialLaw(record.crime), venue, "law_reason_official_impeach", null, me);
            OfficialRepute(record, rules.impeach_win_repute);
            OfficialFavor(record, rules.impeach_win_favor);
            me.AddRenown(10);
            text = string.Format(LM.Get(done != null ? "terminal_official_r_impeach_win" : "terminal_official_r_impeach_noted"), post, person.Name);
        }
        else
        {
            OfficialRepute(record, -rules.impeach_lose_repute);
            OfficialFavor(record, -rules.impeach_lose_favor);
            text = string.Format(LM.Get("terminal_official_r_impeach_lose"), post, person.Name);
            // 京官参人不成：有机会被外放
            if (kind == "court" && UnityEngine.Random.value < rules.impeach_exile_chance && OfficialMovePost(me, null, court) is OfficeObject away &&
                OfficialTransfer(me, office, away))
                text += LM.Get("terminal_official_r_exiled");
        }
        // 皇帝若有人在做：弹章记到他的考课表上(见 TerminalHost.Review)
        foreach (Seat other in SeatByToken.Values)
        {
            if (other == seat || !other.Held || OwnEmpire(other) != court) continue;
            other.Charges.Add(new Charge
            {
                Accuser = me.Id, Target = person.Id, City = city?.getID() ?? 0L, AccuserName = me.Name, AccuserFaction = FactionName(other, me), Month = MonthNow()
            });
            Add(other, string.Format(LM.Get("terminal_impeach"), me.Name, post, person.Name), true, false, "impeach", city?.getID() ?? 0L);
        }
        OfficialSay(seat, record, text);
    }

    // ───────── 举荐 ─────────
    private static void OfficialRecommend(Seat seat, PersonView me, OfficialRecord record, Empire court, FixedFaction mine, string target, string choice)
    {
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        if (court == null || record.tokens <= 0 || record.favor < rules.recommend_favor) return;
        if (!long.TryParse(target, out long kin) || !long.TryParse(choice, out long postId)) return;
        PersonView person = OfficialCandidates(me, mine).FirstOrDefault(found => found.Identity.id == kin);
        OfficeObject post = CourtOffices(court).FirstOrDefault(found => found.OfficeID == postId && !found.GetHolder().Exists);
        if (!person.Exists || post == null) return;
        record.tokens--;
        string name = OfficialPostName(post, null);
        if (!post.Accepts(person) || UnityEngine.Random.value >= Mathf.Clamp01(rules.recommend_base + record.favor * rules.recommend_per_favor))
        {
            OfficialFavor(record, -2f);
            OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_recommend_fail"), person.Name, name));
            return;
        }
        post.SetPerson(person);
        if (!post.GetHolder().Exists)
        {
            OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_recommend_fail"), person.Name, name));
            return;
        }
        PersonalTieSystem.MakePatron(person, me, PersonalTieSystem.CauseFavourite);
        OfficialRepute(record, 2f);
        OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_recommend"), person.Name, name));
    }

    // ───────── 上奏(替本派) ─────────
    private static void OfficialBill(Seat seat, PersonView me, OfficialRecord record, string kind, Empire court, FixedFaction mine, string choice)
    {
        if (kind != "court" || court == null || mine == null || record.tokens < 2) return;
        TemporaryFaction claim = (mine.TemporaryFactions ?? new List<TemporaryFaction>()).FirstOrDefault(item => item != null && item.type.ToString() == choice);
        if (claim == null) return;
        string blocked = CourtSystem.CannotGodPropose(court, mine, claim);
        if (blocked != null)
        {
            Notify(seat, LM.Get(blocked), "court");
            return;
        }
        if (!CourtSystem.OfficialPropose(court, mine, claim, me.Name)) return;
        record.tokens -= 2;
        CourtMemorial memorial = CourtSystem.State(court)?.memorial;
        if (memorial != null) record.voiced = memorial.proposed;
        OfficialRepute(record, 2f);
        OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_bill"), TerminalIntel.Strip(CourtSystem.IssueName(claim.type, court) ?? "")));
    }

    // ───────── 进退 ─────────
    private static void OfficialMove(Seat seat, PersonView me, OfficialRecord record, string kind, OfficeObject office, Empire court, FixedFaction mine,
        string move)
    {
        if (Array.IndexOf(OfficialMoves, move) < 0) return;
        string blocked = OfficialMoveBlocked(me, record, move, kind, court, mine);
        if (blocked != null)
        {
            Notify(seat, blocked, "court");
            return;
        }
        OfficialSeatConfig rules = OfficialSeatRules.Config;
        switch (move)
        {
            case "patron":
            {
                PersonView pick = OfficialPatronPick(me, court);
                me.AddMoney(-rules.patron_cost);
                if (UnityEngine.Random.value < Mathf.Clamp01(rules.patron_base + record.repute * rules.patron_per_repute))
                {
                    PersonalTieSystem.MakePatron(me, pick, PersonalTieSystem.CauseFavourite);
                    OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_patron"), pick.Name));
                }
                else OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_patron_fail"), pick.Name));
                break;
            }
            case "secret":
            {
                // 密折：不结怨；皇帝有人在做就记到他的考课表上，没人做的按证据掷一回，查实了照律论处
                (PersonView person, string post, City city) = OfficialTarget(me, record, court);
                if (!person.Exists) return;
                record.tokens--;
                int evidence = record.evidence.TryGetValue(person.Id, out int ev) ? ev : 0;
                OfficialFavor(record, 2f);
                bool read = false;
                foreach (Seat other in SeatByToken.Values)
                {
                    if (other == seat || !other.Held || OwnEmpire(other) != court) continue;
                    read = true;
                    other.Charges.Add(new Charge
                    {
                        Accuser = me.Id, Target = person.Id, City = city?.getID() ?? 0L, AccuserName = me.Name, AccuserFaction = FactionName(other, me),
                        Month = MonthNow()
                    });
                    Add(other, string.Format(LM.Get("terminal_official_secret_report"), me.Name, post, person.Name), true, false, "impeach", city?.getID() ?? 0L);
                }
                if (!read && UnityEngine.Random.value < evidence * rules.secret_chance_per_evidence)
                {
                    EmpireLawSystem.Prosecute(person, OfficialLaw(record.crime), person.Kingdom ?? court.CoreKingdom, "law_reason_official_impeach", null, me);
                    record.evidence.Remove(person.Id);
                    record.target = -1;
                    OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_secret_win"), post, person.Name));
                }
                else OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_secret"), person.Name));
                break;
            }
            case "join":
            {
                FixedFaction near = CliqueSystem.NearestClique(court, me);
                if (near == null || me.Id <= 0) return;
                near.Members ??= new List<long>();
                if (!near.Members.Contains(me.Id)) near.Members.Add(me.Id);
                FactionPeople.InvalidateHolders();
                OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_join"), TerminalIntel.Strip(near.Name ?? "")));
                break;
            }
            case "found":
            {
                if (mine != null) mine.Members?.Remove(me.Id);
                FixedFaction made = CliqueSystem.Found(court, me);
                if (made == null)
                {
                    if (mine != null && !mine.Members.Contains(me.Id)) mine.Members.Add(me.Id);
                    return;
                }
                FactionPeople.InvalidateHolders();
                OfficialRepute(record, -10f);
                OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_found"), TerminalIntel.Strip(made.Name ?? "")));
                break;
            }
            case "outpost":
            {
                OfficeObject away = OfficialMovePost(me, null, court);
                if (away == null || !OfficialTransfer(me, office, away)) return;
                OfficialFavor(record, -2f);
                OfficialRepute(record, 2f);
                break;
            }
            case "retire":
                OfficialRelease(me, office);
                OfficialRepute(record, 3f);
                OfficialSay(seat, record, string.Format(LM.Get("terminal_official_r_retire"), record.postName));
                break;
            case "restore":
            {
                me.AddMoney(-rules.restore_cost);
                OfficeObject back = OfficialMovePost(me, null, court);
                if (back != null && UnityEngine.Random.value < Mathf.Clamp01(rules.restore_base + record.favor / 200f + record.repute / 200f) &&
                    OfficialTransfer(me, null, back)) return;
                OfficialSay(seat, record, LM.Get("terminal_official_r_restore_fail"));
                break;
            }
        }
    }
}
