#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 来使一方的意愿：Parts 是各项怎么算来的(写给人看的名目, 数)
public sealed class AudienceWill
{
    public int Value;
    public readonly List<(string label, int value)> Parts = new();
    // 谈着的各条加上去，意愿差多少
    public readonly Dictionary<string, int> Effects = new();
    public bool Accepts => Value >= 0;
}

// 问对成约(用户 2026-12-17 认可的参考稿 pa01)：来使话里松了口的条件记成条款，点选凑成一份约，来使一方肯签就立。
// 条款只有游戏里真办得到的那些(见 Audience.json 的 terms)；肯不肯签由这里照两国的家底与处境算，不听 AI 自己说，
// 它松过口的只是打个折。立约不再发问。立下之后怎么守见 AudiencePacts
public static class AudienceParley
{
    private static AudienceRules Rules => AudienceBook.Rules;
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static string Plain(string text) => AiRulerBrief.Plain(text);

    // ───────── 可议之款 ─────────
    // 眼下办得到的条款，编好号；来意那一条排在最前
    public static List<AudienceOption> Options(AudienceGuest guest)
    {
        var found = new List<AudienceOption>();
        if (guest is not { Envoy: true }) return found;
        Kingdom host = guest.Host, from = guest.From;
        War war = AiRulerActs.WarBetween(host, from);
        foreach (AudienceTermKind kind in Rules.terms)
        {
            if (war != null ? !kind.war : !kind.peace) continue;
            foreach (bool ours in kind.mutual ? new[] { true } : new[] { true, false })
            {
                Kingdom giver = ours ? host : from, receiver = ours ? from : host;
                if (kind.id == "goods")
                    foreach (string resource in PeaceTermRules.TributeMinerals(giver, receiver)) Take(new AudienceOption { Kind = kind, Ours = ours, Resource = resource, Subject = Plain(WarCatalog.ResourceName(resource)) });
                else if (kind.id == "city")
                    foreach (City city in Border(giver, receiver)) Take(new AudienceOption { Kind = kind, Ours = ours, City = city.data.id, Subject = Plain(city.GetCityName()) });
                else Take(new AudienceOption { Kind = kind, Ours = ours });

                void Take(AudienceOption option)
                {
                    if (Why(option, host, from) == null) found.Add(option);
                }
            }
        }
        string core = CoreOf(guest.Purpose);
        found = found.OrderByDescending(option => option.Ours && option.Kind.id == core).ToList();
        for (int i = 0; i < found.Count; i++) found[i].Id = "T" + (i + 1);
        return found;
    }

    // 来意落在哪一条上
    public static string CoreOf(string purpose) => Rules.cores.TryGetValue(purpose ?? "", out string id) ? id : "";

    // 这件来意眼下办不成的缘由
    public static string CoreWhy(string purpose, Kingdom host, Kingdom from) =>
        Rules.terms.Find(kind => kind.id == CoreOf(purpose)) is { } core ? Why(new AudienceOption { Kind = core, Ours = true }, host, from) : "diplomacy_reason_invalid";

    // 挨着对方的城，国都不算；对方有宣称的在前，再按贵贱
    private static List<City> Border(Kingdom giver, Kingdom receiver)
    {
        if (giver.cities == null || giver.cities.Count < 2) return new List<City>();
        Kingdom realm = FrontSystem.Realm(receiver) ?? receiver;
        List<City> near = giver.cities.Where(city => city?.data != null && !city.isRekt() && city != giver.capital && PeaceTable.Borders(city, realm)).ToList();
        var claimed = new HashSet<City>(WarGoalSystem.Claimed(receiver, near));
        return near.OrderByDescending(claimed.Contains).ThenByDescending(PeaceTermRules.CityValue).Take(Rules.cities_most).ToList();
    }

    private static PeaceTerm TermOf(AudienceOption option, bool byAttacker) => option.Kind.id switch
    {
        "city" => new PeaceTerm { kind = PeaceTermKind.City, by_attacker = byAttacker, city_id = option.City },
        "goods" => new PeaceTerm { kind = PeaceTermKind.Tribute, by_attacker = byAttacker, resource = option.Resource },
        "market" => new PeaceTerm { kind = PeaceTermKind.Trade, by_attacker = byAttacker },
        "renounce" => new PeaceTerm { kind = PeaceTermKind.Renounce, by_attacker = byAttacker },
        _ => null
    };

    // 这一条眼下办不成的缘由(本地化键)；空 = 办得成
    public static string Why(AudienceOption option, Kingdom host, Kingdom from)
    {
        Kingdom giver = option.Ours ? host : from, receiver = option.Ours ? from : host;
        if (TermOf(option, false) is { } term)
        {
            if (option.Kind.id == "goods" && giver.GetOrCreate().resource_tributes?.Exists(old => old.creditor_kingdom_id == receiver.id && old.resource == option.Resource && old.years_left > 0) == true)
                return "diplomacy_reason_already";
            return PeaceTable.UnavailableBetween(giver, receiver, term);
        }
        switch (option.Kind.id)
        {
            case "truce": return AiRulerActs.WarBetween(host, from) is { } war && PeaceTable.Usable(war) && WarPeaceRules.MayNegotiate(war) ? null : "diplomacy_reason_not_at_war";
            // 已经不会互打的不必再约
            case "swear": return DiplomacyLaws.PactBlocked ? "ai_ruler_why_law" : host.isInWarWith(from) ? "diplomacy_reason_at_war" : WarGate.Forbidden(from, host) || WarGate.Forbidden(host, from) ? "diplomacy_reason_already" : null;
            case "ally": return DiplomacyLaws.AllianceBlocked ? "ai_ruler_why_law" : DiplomacyActions.Check(AiRulerActs.Diplomacy("ally"), host, from);
            case "marry": return DiplomacyLaws.MarriageBlocked ? "ai_ruler_why_law" : DiplomacyActions.Check(AiRulerActs.Diplomacy("marry"), host, from);
            case "access": return MilitaryAccessSystem.Find(giver, receiver) != null ? "diplomacy_reason_already" : DiplomacyActions.Check(AiRulerActs.Diplomacy("access_short"), receiver, giver);
            case "tribute":
            case "incorporate": return SubmitWhy(option.Kind.id, giver, receiver, option.Ours);
            case "withdraw": return WarMuster.Against(giver, receiver) ? null : "diplomacy_reason_invalid";
            case "gift":
            case "yearly": return giver.GetMoney() >= MoneyOf(option, 1, host, from) ? null : option.Ours ? "statecraft_reason_no_money" : "audience_why_they_poor";
            default: return "diplomacy_reason_invalid";
        }
    }

    private static Empire CourtOf(Kingdom realm) => realm.IsEmpire() ? realm.GetEmpire() : null;

    // 称臣、举国内附办不成的缘由。规矩照已有的归附、朝贡两套(见 SubjectRules、TributaryRelations)；行封建的收作附庸
    private static string SubmitWhy(string id, Kingdom giver, Kingdom receiver, bool ours)
    {
        bool whole = id == "incorporate";
        // 受访国把自己整个交出去的不谈
        if (whole && ours) return "diplomacy_reason_invalid";
        Empire court = CourtOf(receiver);
        bool feudal = !whole && FeudalVassalService.UsesFeudalVassals(receiver);
        if (giver.isInWarWith(receiver)) return "audience_why_at_table";
        if (whole || feudal ? DiplomacyLaws.VassalBlocked : DiplomacyLaws.TributeBlocked) return "ai_ruler_why_law";
        if (giver.IsEmpire() && (whole || feudal || court == null || !JapanCourt.MaySubmit(giver, court))) return "audience_why_is_empire";
        if (giver.IsInEmpire() && !giver.IsEmpire()) return "audience_why_bound";
        Kingdom lord = FeudalVassalService.GetOverlord(giver) ?? PuppetStateSystem.Master(giver);
        if (lord != null && lord != receiver || !RealmDiplomacySystem.CanChooseOverlord(giver) || ZhouEraSystem.IsDetachedVassal(giver)) return "audience_why_bound";
        if (court != null && giver.HasRebelledAgainst(court)) return "audience_why_rebel";
        if (court != null && MembershipCooldown.BlocksVoluntary(giver, court)) return "audience_why_recent";
        bool near = court != null ? TributaryRelations.InReach(giver, court) : WarReach.TouchingFrom(new List<Kingdom> { receiver }, giver);
        if (whole)
        {
            if (!near) return "diplomacy_reason_unreachable";
            if (!WesternRealm.MayTakeRealm(receiver, giver)) return "audience_why_took_one";
            return WarSituation.StrengthRatio(giver, receiver) < Rules.submit_ratio ? "audience_why_strong" : null;
        }
        if (lord == receiver || court != null && giver.GetTakenAllianceEmpire() == court) return "diplomacy_reason_already";
        if (feudal) return FeudalVassalService.TooFar(receiver, giver) ? "diplomacy_reason_unreachable" : DiplomacyActions.Check(AiRulerActs.Diplomacy("vassalize"), receiver, giver);
        if (court == null) return "audience_why_no_court";
        if (!FeudalConquestService.HasTributeInstitution(court) || TributaryRelations.IsWestern(court) || RepublicSystem.IsRepublic(court)) return "audience_why_no_tribute";
        if (!giver.CanVoluntarilyBecomeTributaryOf(court)) return "audience_why_homeland";
        return near ? DiplomacyActions.Check(AiRulerActs.Diplomacy("tribute"), giver, receiver) : "diplomacy_reason_unreachable";
    }

    private static bool Submit(string id, Kingdom giver, Kingdom receiver) =>
        id == "incorporate" ? SubjectRules.Incorporate(receiver, giver)
        : FeudalVassalService.UsesFeudalVassals(receiver) ? FeudalVassalService.ForceBind(receiver, giver) : TributaryRelations.Submit(receiver, giver);

    // 要来使一方许的这一条，眼下谈不成的缘由；空 = 谈得成
    public static string TheirWhy(AudienceGuest guest, string id) =>
        Rules.terms.Find(kind => kind.id == id) is not { } found ? "diplomacy_reason_failed" : Why(new AudienceOption { Kind = found, Ours = found.mutual }, guest.Host, guest.From);

    // ───────── 说法 ─────────
    public static int MoneyOf(AudienceOption option, int size, Kingdom host, Kingdom from) =>
        (int)Math.Round(AudienceActs.AidCost(host, from) * (double)option.Kind.SizeOf(size));

    public static string Name(AudienceOption option, int size, AudienceGuest guest) =>
        F("audience_c_" + option.Kind.id, option.Subject.Length > 0 ? option.Subject : MoneyOf(option, size, guest.Host, guest.From));

    public static string Sub(AudienceOption option, int size, int term = 0) => F("audience_cs_" + option.Kind.id, YearsOf(option, size, term));

    // 整份约在行时两国都不能互攻：罢兵、互不侵犯的年限跟着约里最长的一条走
    private static int YearsOf(AudienceOption option, int size, int term) => option.Kind.id is "truce" or "swear" ? Math.Max(term, option.Kind.YearsOf(size)) : option.Kind.YearsOf(size);

    public static int Term(List<AudienceOption> options, List<AudienceTermSay> draft) => Picks(options, draft).Select(pick => pick.option.Kind.YearsOf(pick.size)).DefaultIfEmpty(0).Max();

    // 写给 AI 的清单：谁许谁、有几档、谈到哪儿了，末尾是它那一国眼下的心气
    public static IEnumerable<string> Lines(AudienceGuest guest, List<AudienceOption> options)
    {
        // 称臣、内附谈不成的，说清缘由，免得他含糊其辞
        foreach (AudienceTermKind kind in Rules.terms.Where(kind => kind.submit))
            if (TheirWhy(guest, kind.id) is { } barred) yield return Rules.Say("term_barred", kind.note, LM.Get(barred));
        if (AudienceBook.ConsultOf(guest.Host, guest.From) is { } consult) yield return AudienceConsults.Told(consult);
        if (options.Count == 0) yield break;
        List<AudienceTermSay> draft = Draft(guest, options);
        // 称臣、内附他国主眼下肯不肯，先告诉他：肯的、加笔钱就肯的当场就能应，不许推说回国请示
        if (AudienceBook.ConsultOf(guest.Host, guest.From) == null)
            foreach (AudienceOption option in options.Where(option => option.Kind.submit && !option.Ours))
            {
                List<AudienceTermSay> whole = Rules.Merge(draft, new List<AudienceTermSay> { new() { key = option.Key } }, options, CoreOf(guest.Purpose));
                if (whole.Find(say => say.key == option.Key) is not { } picked) continue;
                picked.on = true;
                AudienceRules.Prefer(whole, options, option.Key);
                (int state, string wanted, _) = AudienceConsults.Judge(guest, options, whole.Where(say => say.on && !say.refused).ToList(), new List<string> { option.Key });
                yield return Rules.Say(state == AudienceConsult.Yes ? "mandate_yes" : state == AudienceConsult.More ? "mandate_more" : "mandate_no", option.Kind.note, wanted);
            }
        foreach (AudienceOption option in options)
        {
            int sizes = Math.Max(option.Kind.years.Count, option.Kind.sizes.Count);
            string Amount(int size) => option.Kind.sizes.Count > 0 ? Rules.Say("term_money", MoneyOf(option, size, guest.Host, guest.From)) : Rules.Say("term_years", option.Kind.YearsOf(size));
            string amount = sizes > 1 ? string.Join(" ", Enumerable.Range(1, sizes).Select(size => size + "=" + Amount(size))) : sizes == 1 ? Amount(1) : "";
            AudienceTermSay said = draft.Find(item => item.key == option.Key);
            yield return Rules.Say("term", option.Id, Rules.Say(option.Kind.mutual ? "term_both" : option.Ours ? "term_host" : "term_from"), string.Format(option.Kind.note, option.Subject),
                amount.Length > 0 ? Rules.Say("term_amount", amount) : "", said == null ? "" : said.refused ? Rules.Say("term_refused") : Rules.Say("term_talked", said.size));
        }
        yield return Rules.Say("will", Will(guest, options, draft).Value);
    }

    // ───────── 谈着的这一份 ─────────
    private static string MissionOf(AudienceGuest guest) => guest.Host.id + "_" + guest.From.id + "_" + guest.Purpose;

    // 谈到哪儿了：头一回是来意那一条。办不到了的不列
    public static List<AudienceTermSay> Draft(AudienceGuest guest, List<AudienceOption> options)
    {
        AudienceRecord record = AudienceBook.Of(guest.Who.Identity.id);
        List<AudienceTermSay> draft = record != null && record.mission == MissionOf(guest) ? record.terms : new List<AudienceTermSay>();
        draft = draft.Where(say => options.Exists(option => option.Key == say.key)).ToList();
        string core = CoreOf(guest.Purpose);
        if (options.Find(option => option.Ours && option.Kind.id == core) is { } first && !draft.Exists(say => say.key == first.Key)) draft.Insert(0, new AudienceTermSay { key = first.Key });
        // 正请示着的也列着(旧档里撤掉了的补回来)
        if (AudienceBook.ConsultOf(guest.Host, guest.From) is { state: AudienceConsult.Waiting } consult)
            foreach (string key in consult.asked.Where(key => options.Exists(option => option.Key == key) && !draft.Exists(say => say.key == key)))
                draft.Add(new AudienceTermSay { key = key, on = false, size = consult.terms.Find(say => say.key == key)?.size ?? 1 });
        return draft;
    }

    private static void Keep(AudienceGuest guest, List<AudienceTermSay> draft)
    {
        AudienceRecord record = AudienceBook.Open(guest.Who.Identity.id);
        (record.mission, record.terms) = (MissionOf(guest), draft);
        AudienceBook.Touch();
    }

    // 他这一答里表了态的几条
    public static void Heard(AudienceGuest guest, List<AudienceOption> options, List<AudienceTermSay> said)
    {
        if (!guest.Envoy || said.Count == 0) return;
        AudienceConsult consult = AudienceBook.ConsultOf(guest.Host, guest.From);
        // 正等回话的、国主已答应的那几条，他一个人再说什么都不算
        List<string> settled = consult == null || consult.state == AudienceConsult.No ? new List<string>()
            : consult.state == AudienceConsult.Waiting ? consult.asked : consult.terms.Select(say => say.key).ToList();
        List<AudienceTermSay> told = said.Where(say => !say.asks && !settled.Contains(say.key)).ToList(), asked = said.Where(say => say.asks).ToList();
        List<AudienceTermSay> draft = Draft(guest, options);
        if (told.Count > 0)
        {
            // 人自己点下去的不再摆回来
            List<string> kept = settled.Where(key => draft.Exists(say => say.key == key && say.on)).ToList();
            draft = Rules.Merge(draft, told, options, CoreOf(guest.Purpose), kept);
            foreach (AudienceTermSay say in told.Where(say => !say.refused)) AudienceRules.Prefer(draft, options, say.key);
            AudienceRules.Hold(draft, options, kept);
        }
        if (asked.Count > 0 && consult == null)
        {
            // 请示的那几条照旧摆在约里，看得见还差多少
            draft = Rules.Merge(draft, asked, options, CoreOf(guest.Purpose));
            foreach (AudienceTermSay say in asked)
            {
                if (draft.Find(one => one.key == say.key) is { } kept) kept.on = true;
                AudienceRules.Prefer(draft, options, say.key);
            }
            Keep(guest, draft);
            AudienceConsults.Ask(guest, options, draft, asked.Select(say => say.key).Where(key => draft.Exists(say => say.key == key && say.on)).ToList());
            return;
        }
        Keep(guest, draft);
    }

    // 问话里点到了、他却没表态的：谈得成的当他要回国请示。返回谈不成的与缘由
    public static List<(AudienceTermKind kind, string why)> Press(AudienceGuest guest, string question, List<AudienceOption> options, List<AudienceTermSay> said)
    {
        var barred = new List<(AudienceTermKind, string)>();
        foreach (AudienceTermKind kind in Rules.Asked(question))
        {
            if (options.Find(option => option.Kind.id == kind.id && option.Ours == kind.mutual) is { } option)
            {
                if (!said.Exists(say => say.key == option.Key)) said.Add(new AudienceTermSay { key = option.Key, asks = true });
            }
            else if (TheirWhy(guest, kind.id) is { } why) barred.Add((kind, why));
        }
        return barred;
    }

    private static List<string> Theirs(List<AudienceOption> options, List<AudienceTermSay> draft) =>
        Picks(options, draft).Where(pick => !pick.option.Ours || pick.option.Kind.mutual).Select(pick => pick.option.Key).ToList();

    // 这一份他不肯签：可以请他国主定夺
    public static bool Consultable(AudienceGuest guest, List<AudienceOption> options, List<AudienceTermSay> draft) =>
        AudienceBook.ConsultOf(guest.Host, guest.From) == null && Theirs(options, draft).Count > 0;

    public static void Refer(AudienceGuest guest)
    {
        List<AudienceOption> options = Options(guest);
        List<AudienceTermSay> draft = Draft(guest, options);
        AudienceConsults.Ask(guest, options, draft, Theirs(options, draft));
        AudienceBook.Touch();
    }

    // 国主回了话：肯的、还价的照回话摆上；只问了一条又不肯的记作回绝，问了几条的是嫌这个价，各条照旧列着
    public static void Replied(AudienceGuest guest, List<AudienceOption> options, AudienceConsult consult)
    {
        List<AudienceTermSay> draft = Draft(guest, options);
        if (consult.state != AudienceConsult.No)
        {
            foreach (AudienceTermSay say in draft) say.on = false;
            draft.RemoveAll(say => consult.terms.Exists(one => one.key == say.key));
            draft.AddRange(consult.terms.Select(say => new AudienceTermSay { key = say.key, size = say.size }));
        }
        else if (consult.asked.Count == 1 && options.Exists(option => option.Key == consult.asked[0]))
        {
            draft.RemoveAll(say => say.key == consult.asked[0]);
            draft.Add(new AudienceTermSay { key = consult.asked[0], refused = true });
        }
        Keep(guest, draft);
    }

    // 点一条：加上或去掉。罢兵那一条去不掉——不罢兵别的都无从谈起
    public static bool Locked(AudienceOption option) => option.Kind.id == "truce";

    public static void Toggle(AudienceGuest guest, List<AudienceOption> options, string key)
    {
        List<AudienceTermSay> draft = Draft(guest, options);
        if (draft.Find(item => item.key == key) is not { refused: false } say || options.Find(option => option.Key == key) is not { } picked || Locked(picked)) return;
        say.on = !say.on;
        AudienceRules.Prefer(draft, options, key);
        Keep(guest, draft);
    }

    private static List<(AudienceOption option, int size)> Picks(List<AudienceOption> options, List<AudienceTermSay> draft) =>
        draft.Where(say => say.on && !say.refused).Select(say => (options.Find(option => option.Key == say.key), say.size)).Where(pick => pick.Item1 != null).ToList();

    // ───────── 来使一方肯不肯 ─────────
    // 底子：交战时是议和台上白和的意愿(战局、疲敝、势头)，平时是两国好感与强弱；再加我方的信用，再逐条加减
    public static AudienceWill Will(AudienceGuest guest, List<AudienceOption> options, List<AudienceTermSay> draft)
    {
        Kingdom host = guest.Host, from = guest.From;
        War war = AiRulerActs.WarBetween(host, from);
        var will = new AudienceWill();
        double realm = Math.Max(1, PeaceTermRules.RealmValue(from)), scale = 100d / realm * Rules.worth_scale;
        void Part(string key, double value)
        {
            int rounded = (int)Math.Round(value);
            if (rounded != 0) will.Parts.Add((LM.Get(key), rounded));
            will.Value += rounded;
        }
        PeaceBasis basis = null;
        if (war != null && PeaceTable.Usable(war))
        {
            basis = PeaceTable.Basis(war);
            (PeaceOpinion attacker, PeaceOpinion defender) = PeaceTable.Evaluate(war, new PeaceDeal(), basis);
            Part("audience_w_war", Math.Max(-Rules.war_most, Math.Min(Rules.war_most, (war.main_attacker == from ? attacker : defender).Total * scale)));
        }
        else
        {
            Part("audience_w_opinion", DiplomacyLedger.Opinion(from, host) / Math.Max(1d, Rules.opinion_share));
            Part("audience_w_power", Math.Max(-Rules.power_bonus, Math.Min(Rules.power_bonus, (WarSituation.StrengthRatio(from, host) - 1d) * Rules.power_bonus)));
        }
        Part("audience_w_trust", AudiencePacts.Trust(host));
        // 要他屈居人下：越是强弱悬殊、走投无路越肯
        if (Picks(options, draft).Exists(pick => pick.option.Kind.submit && !pick.option.Ours))
        {
            Empire court = CourtOf(host);
            Part("audience_w_awe", Rules.Awe(WarSituation.StrengthRatio(from, host)));
            if (from.hasEnemies()) Part("audience_w_beset", Rules.submit_beset);
            if (from.GetMoney() < AudienceActs.AidCost(host, from)) Part("audience_w_broke", Rules.submit_broke);
            if (court?.ContainsKingdomCapitalInCore(from) == true) Part("audience_w_core", Rules.submit_core);
            if (CultureService.SameKin(CultureService.GetRealmCulture(host), CultureService.GetRealmCulture(from))) Part("audience_w_kin", Rules.submit_kin);
            if (court != null && from.GetTakenAllianceEmpire() == court || FeudalVassalService.GetOverlord(from) == host) Part("audience_w_subject", Rules.submit_subject);
        }
        // 国主点过头的：请示的那几条还在就算数，不因一时的起落反悔
        if (AudienceBook.ConsultOf(host, from) is { state: AudienceConsult.Yes or AudienceConsult.More } agreed && agreed.asked.All(key => draft.Exists(say => say.key == key && say.on && !say.refused)))
            Part("audience_w_approved", Rules.approve_bonus);
        double gain = 0d, loss = 0d;
        foreach (AudienceTermSay say in draft)
        {
            if (say.refused || options.Find(one => one.Key == say.key) is not { } option) continue;
            double worth = Worth(option, say.size, guest, war, basis, scale);
            if (!option.Ours) worth *= -Rules.offer_rate;
            will.Effects[say.key] = (int)Math.Round(worth);
            if (!say.on) continue;
            if (option.Ours) gain += worth;
            else loss += worth;
        }
        Part("audience_w_gain", gain);
        Part("audience_w_loss", loss);
        return will;
    }

    // 一条值来使一国全境的百分之几(已乘 scale)：明码标价的照议和台那一套，别的照 json 里定的
    private static double Worth(AudienceOption option, int size, AudienceGuest guest, War war, PeaceBasis basis, double scale)
    {
        Kingdom host = guest.Host, from = guest.From, giver = option.Ours ? host : from, receiver = option.Ours ? from : host;
        if (option.Kind.sizes.Count > 0)
        {
            double years = Math.Max(1d, option.Kind.YearsOf(size) * Rules.later_rate);
            return PeaceTermRules.MoneyValue(from, (long)(MoneyOf(option, size, host, from) * years)) * scale;
        }
        if (TermOf(option, war != null && giver == war.main_attacker) is not { } term) return option.Kind.worth;
        if (war != null && basis != null) return PeaceTable.Value(war, term, basis) * scale;
        double points = option.Kind.id switch
        {
            "city" when World.world.cities.get(option.City) is { } city => WarPointRules.QuoteFor(city, receiver, 0f, 0f) is { Reachable: true } quote ? quote.price : PeaceTermRules.CityValue(city),
            "goods" => Math.Max(WarPointRules.TributeFloor, PeaceTermRules.TributeValue(giver, receiver, option.Resource)),
            "market" => Math.Max(5, PeaceTermRules.Share(giver, PeaceTermRules.TradeShare)),
            "renounce" => ClaimRenunciation.Value(giver, receiver),
            _ => 0d
        };
        // 太平日子里割自己的城：谁也不肯贱卖，本国本土的还要加民意
        if (option.Kind.id == "city" && !option.Ours && World.world.cities.get(option.City) is { } own) points = points * Rules.cede_rate + OccupationPuppetSystem.Resistance(own, giver, receiver, false);
        return points * scale;
    }

    // ───────── 立约 ─────────
    // 立不成的缘由(本地化键)；空 = 立得成
    public static string SignWhy(AudienceGuest guest, List<AudienceOption> options, List<AudienceTermSay> draft, AudienceWill will)
    {
        Kingdom host = guest.Host, from = guest.From;
        if (AudienceBook.SentHome(host, from)) return "audience_why_sent_home";
        List<(AudienceOption option, int size)> picks = Picks(options, draft);
        if (picks.Count == 0) return "audience_why_empty";
        if (host.isInWarWith(from) && !picks.Exists(pick => Locked(pick.option))) return "audience_why_no_truce";
        if (host.GetMoney() < Cost(true)) return "statecraft_reason_no_money";
        if (from.GetMoney() < Cost(false)) return "audience_why_they_poor";
        return will.Accepts ? null : "audience_why_unwilling";

        long Cost(bool ours) => picks.Where(pick => pick.option.Ours == ours && pick.option.Kind.sizes.Count > 0).Sum(pick => (long)MoneyOf(pick.option, pick.size, host, from));
    }

    // 立约：条款一条条办下去，记成一份约。返回办不成的缘由(本地化键)
    public static string Sign(AudienceGuest guest)
    {
        List<AudienceOption> options = Options(guest);
        List<AudienceTermSay> draft = Draft(guest, options);
        string why = SignWhy(guest, options, draft, Will(guest, options, draft));
        if (why != null) return why;
        Kingdom host = guest.Host, from = guest.From;
        List<(AudienceOption option, int size)> picks = Picks(options, draft);
        War war = AiRulerActs.WarBetween(host, from);
        double now = World.world.getCurWorldTime();
        int years = Term(options, draft);
        // 名目、数目先记下：内附一办，国号、城数都变了
        var pact = new AudiencePact
        {
            host = host.id, from = from.id, host_name = Plain(host.GetKingdomName()), from_name = Plain(from.GetKingdomName()), at = now, era = AiRulerBrief.YearText(host), name = NameOf(picks, host)
        };
        foreach ((AudienceOption option, int size) in picks)
            pact.clauses.Add(new AudienceClause
            {
                id = option.Kind.id, ours = option.Ours, what = Name(option, size, guest), years = YearsOf(option, size, years), money = option.Kind.sizes.Count > 0 ? MoneyOf(option, size, host, from) : 0,
                paid = option.Kind.id == "yearly" ? 1 : 0, last = now
            });
        // 结盟、和亲、称臣、内附可能临到头办不成：先办，办不成就不往下办。最容易落空的和亲(无人可配)在归附之前
        foreach ((AudienceOption option, _) in picks.OrderBy(pick => pick.option.Kind.submit))
        {
            if (option.Kind.id is "ally" or "marry" && DiplomacyActions.Do(AiRulerActs.Diplomacy(option.Kind.id), host, from, WarGoal.None) is { } failed) return failed;
            if (option.Kind.submit && !Submit(option.Kind.id, option.Ours ? host : from, option.Ours ? from : host)) return "diplomacy_reason_failed";
        }
        if (war != null)
        {
            // 割城、岁输、通商、弃权照议和台结算，战史里也记着
            var deal = new PeaceDeal();
            deal.terms.AddRange(picks.Select(pick => TermOf(pick.option, (pick.option.Ours ? host : from) == war.main_attacker)).Where(term => term != null));
            if (!PeaceTable.SignDeal(war, deal, null)) return "diplomacy_reason_failed";
        }
        for (int i = 0; i < picks.Count; i++) Carry(picks[i].option, pact.clauses[i].money, picks[i].size, host, from, war != null);
        pact.until = now + years * 60d;
        // 一次办完、没有年限的：立下就了结
        if (years == 0) pact.over = now;
        AudiencePacts.Add(pact);
        AudiencePacts.Tell(F("audience_log_signed", pact.host_name, pact.from_name, pact.name, string.Join(LM.Get("audience_comma"), pact.clauses.Select(clause => clause.what))), host, from);
        if (AudienceBook.Of(guest.Who.Identity.id) is { } record)
        {
            record.terms.Clear();
            if (record.turns.LastOrDefault() is { } turn) turn.deal = pact.name;
        }
        AudienceBook.SendHome(host, from);
        return null;
    }

    // 约以割让的城、会盟的国都为名，没有的以头一条为名
    private static string NameOf(List<(AudienceOption option, int size)> picks, Kingdom host)
    {
        AudienceOption city = picks.Select(pick => pick.option).FirstOrDefault(option => option.Kind.id == "city"), first = picks[0].option;
        if (city != null) return F("audience_pact_name", city.Subject);
        return first.Kind.id == "truce" && host.capital != null ? F("audience_pact_name", Plain(host.capital.GetCityName())) : F("audience_pact_name", LM.Get("audience_cn_" + first.Kind.id));
    }

    private static void Carry(AudienceOption option, int money, int size, Kingdom host, Kingdom from, bool settled)
    {
        Kingdom giver = option.Ours ? host : from, receiver = option.Ours ? from : host;
        switch (option.Kind.id)
        {
            case "gift":
            case "yearly":
                giver.SubMoney(money, TreasuryCategory.Diplomacy);
                receiver.AddMoney(money, TreasuryCategory.Diplomacy);
                if (option.Ours && option.Kind.id == "gift") AudienceBook.Shift(host, from, Rules.aid_opinion);
                break;
            case "access": DiplomacyActions.Do(AiRulerActs.Diplomacy(size > 1 ? "access_long" : "access_short"), receiver, giver, WarGoal.None); break;
            case "withdraw": WarMuster.StandDown(giver, receiver); break;
            // 交战时这四样已由议和台办了
            case "goods" when !settled: ResourceTributeSystem.Impose(giver, receiver, option.Resource); break;
            case "market" when !settled: TradeRouteSystem.ImposeTreaty(giver, receiver); break;
            case "renounce" when !settled: ClaimRenunciation.Impose(giver, receiver); break;
            case "city" when !settled && World.world.cities.get(option.City) is { } city && city.kingdom == giver: WarGoalSystem.QueueCession(city, receiver); break;
        }
    }
}
#endif
