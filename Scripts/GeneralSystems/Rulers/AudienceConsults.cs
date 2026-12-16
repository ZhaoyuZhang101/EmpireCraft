#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 来使做不得主、遣人回国请示的事(用户 2026-12-17 "他说要商量""之后会有结果吗")：记下议的是哪几条、几时回话，
// 到期照那时两国的情形算他国君主肯不肯——肯、另要一笔钱、不肯。肯了也要当面立约才作数。
// 账记在 AudienceLedger.consults，随存档；两国一时只议一件
public static class AudienceConsults
{
    private const double Year = 60d;
    private static AudienceRules Rules => AudienceBook.Rules;
    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static Kingdom Realm(long id) => World.world?.kingdoms?.get(id) is { data: not null } realm && !realm.isRekt() ? realm : null;

    private static int MonthsLeft(AudienceConsult consult) => Math.Max(1, (int)Math.Ceiling((consult.due - World.world.getCurWorldTime()) / (Year / 12d) - 0.001d));

    // terms 是连同请示的那几条在内的整份；asked 是请示的
    public static bool Begin(AudienceGuest guest, List<AudienceOption> options, List<AudienceTermSay> terms, List<string> asked)
    {
        if (asked.Count == 0 || AudienceBook.ConsultOf(guest.Host, guest.From) != null || AudienceBook.SentHome(guest.Host, guest.From)) return false;
        List<AudienceOption> about = asked.Select(key => options.Find(option => option.Key == key)).Where(option => option != null).ToList();
        if (about.Count == 0) return false;
        double now = World.world.getCurWorldTime();
        AudienceBook.Consults.Add(new AudienceConsult
        {
            host = guest.Host.id, from = guest.From.id, person = guest.Who.Identity.id, purpose = guest.Purpose, at = now, due = now + Rules.consult_months * Year / 12d, asked = asked.ToList(),
            terms = terms.Where(say => say.on && !say.refused).Select(say => new AudienceTermSay { key = say.key, size = say.size }).ToList(),
            what = string.Join(LM.Get("audience_comma"), about.Select(option => AudienceParley.Name(option, terms.Find(say => say.key == option.Key)?.size ?? 1, guest)))
        });
        AudienceBook.Touch();
        return true;
    }

    // 提出来当场先算一遍：他国主肯的、加笔钱就肯的，来使早有授意，不必等(用户 2026-12-17「又是这样」「内附没有吗」)；
    // 眼下差得远的才真遣人回去，到期再照那时的情形算
    public static void Ask(AudienceGuest guest, List<AudienceOption> options, List<AudienceTermSay> terms, List<string> asked)
    {
        if (!Begin(guest, options, terms, asked)) return;
        AudienceConsult consult = AudienceBook.ConsultOf(guest.Host, guest.From);
        if (Judge(guest, options, consult.terms, consult.asked).state == AudienceConsult.No) return;
        consult.due = consult.at;
        Answer(consult, guest);
    }

    // 照眼下的情形，他国主肯不肯：肯、另要一笔钱(写在 note，terms 里也添上)、不肯(note 是缘由)
    public static (int state, string note, List<AudienceTermSay> terms) Judge(AudienceGuest guest, List<AudienceOption> options, List<AudienceTermSay> said, List<string> asked)
    {
        List<AudienceTermSay> terms = said.Where(say => options.Exists(option => option.Key == say.key)).Select(say => new AudienceTermSay { key = say.key, size = say.size }).ToList();
        string lost = asked.Find(key => !terms.Exists(say => say.key == key));
        if (lost != null) return (AudienceConsult.No, LM.Get(AudienceParley.TheirWhy(guest, lost.Split(':')[0]) ?? "diplomacy_reason_failed"), terms);
        AudienceWill will = AudienceParley.Will(guest, options, terms);
        if (will.Accepts) return (AudienceConsult.Yes, "", terms);
        if (-will.Value <= Rules.counter_most && Counter(guest, options, terms) is { } wanted) return (AudienceConsult.More, wanted, terms);
        return (AudienceConsult.No, LM.Get("audience_reply_far"), terms);
    }

    // 每帧问一声；没有请示的事就不做
    public static void Tick()
    {
        if (AudienceBook.Consults.Count == 0 || World.world?.kingdoms == null || BackgroundSave.Busy) return;
        double now = World.world.getCurWorldTime();
        foreach (AudienceConsult consult in AudienceBook.Consults.ToList())
        {
            Kingdom host = Realm(consult.host), from = Realm(consult.from);
            // 亡了国的、战和变了的，原来的话头都不算了
            bool moot = host == null || from == null || host.isInWarWith(from) != (consult.purpose == "peace");
            if (moot || consult.state != AudienceConsult.Waiting && now - consult.due > Rules.reply_years * Year)
            {
                AudienceBook.Consults.Remove(consult);
                if (moot && host != null && from != null && consult.state == AudienceConsult.Waiting)
                    TranslateHelper.LogEventOnly(F("audience_log_moot", from.GetKingdomName(), consult.what), host);
                AudienceBook.Touch();
            }
            else if (consult.state == AudienceConsult.Waiting && now >= consult.due) Answer(consult, host, from);
        }
    }

    private static void Answer(AudienceConsult consult, Kingdom host, Kingdom from)
    {
        PersonView who = SpecificClanManager.getPerson(consult.person) is { } person ? PersonView.Of(person) : default;
        // 来使不在了，换一位来回话
        if (!who.Alive || who.Kingdom != from) who = AudienceRoster.EnvoyOf(from);
        if (!who.Alive)
        {
            AudienceBook.Consults.Remove(consult);
            AudienceBook.Touch();
            return;
        }
        consult.person = who.Identity.id;
        Answer(consult, new AudienceGuest { Who = who, Host = host, From = from, Purpose = consult.purpose });
    }

    private static void Answer(AudienceConsult consult, AudienceGuest guest)
    {
        List<AudienceOption> options = AudienceParley.Options(guest);
        (consult.state, consult.note, consult.terms) = Judge(guest, options, consult.terms, consult.asked);
        AudienceParley.Replied(guest, options, consult);
        TranslateHelper.LogEventMessage(F("audience_log_reply_" + Word(consult), guest.From.GetKingdomName(), consult.what, consult.note), guest.Host);
        AudienceBook.Touch();
    }

    // 还差一点：要对方加一笔钱，从小到大试到肯为止。返回要的是什么，空 = 加钱也不行
    private static string Counter(AudienceGuest guest, List<AudienceOption> options, List<AudienceTermSay> terms)
    {
        foreach (string id in new[] { "gift", "yearly" })
        {
            if (options.Find(option => option.Ours && option.Kind.id == id) is not { } option) continue;
            AudienceTermSay old = terms.Find(say => say.key == option.Key);
            if (old == null && terms.Count(say => options.Find(one => one.Key == say.key) is { Ours: true }) >= Rules.clauses_most) continue;
            for (int size = (old?.size ?? 0) + 1; size <= option.Kind.Most; size++)
            {
                if (guest.Host.GetMoney() < AudienceParley.MoneyOf(option, size, guest.Host, guest.From)) break;
                List<AudienceTermSay> tried = terms.Where(say => say != old).Append(new AudienceTermSay { key = option.Key, size = size }).ToList();
                if (!AudienceParley.Will(guest, options, tried).Accepts) continue;
                terms.Clear();
                terms.AddRange(tried);
                return AudienceParley.Name(option, size, guest);
            }
        }
        return null;
    }

    // ───────── 说法 ─────────
    private static string Word(AudienceConsult consult) => consult.state switch { AudienceConsult.Yes => "yes", AudienceConsult.More => "more", AudienceConsult.No => "no", _ => "wait" };

    // 界面上的一句
    public static string Line(AudienceConsult consult) =>
        consult.state == AudienceConsult.Waiting ? F("audience_consult_wait", consult.what, MonthsLeft(consult)) : F("audience_consult_" + Word(consult), consult.what, consult.note);

    // 写给 AI 的一句
    public static string Told(AudienceConsult consult) => Rules.Say("consult_" + Word(consult), consult.what, consult.state == AudienceConsult.Waiting ? MonthsLeft(consult).ToString() : consult.note);
}
#endif
