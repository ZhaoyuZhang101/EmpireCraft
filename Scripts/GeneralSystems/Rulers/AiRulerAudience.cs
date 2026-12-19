#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 君主自己召见(用户 2026-12-17「建议ai可以自己走召见这个」)：放权到「放手」以上才有，每召一人多问一次。
// 来使谈得拢当场立约——本国只许得出钱货、通商、借道、罢兵、盟好这几样，割地、称臣不在内；臣子的话核过，属实的嘉许，欺瞒的申斥
public static class AiRulerAudience
{
    private sealed class Summons
    {
        public AiRulerSeat Seat;
        public AiRulerDeed Deed;
        public AudienceAsk Ask;
        // 许得出去的钱
        public long Purse;
        public bool Sent;
    }

    private static readonly List<Summons> Calls = new();
    private static AiRulerRules Rules => AiRulerBook.Rules;

    public static bool Asking(AiRulerDeed deed) => Calls.Exists(call => ReferenceEquals(call.Deed, deed));

    // ───────── 召谁 ─────────
    private static List<AudienceEntry> Guests(Kingdom self)
    {
        List<AudienceEntry> all = AudienceRoster.Of(self).Where(entry => entry.Topics.Count > 0 && !entry.Guest.Scribe && Audience.Why(entry.Guest) == null).ToList();
        return all.Where(entry => entry.Guest.Envoy && !AudienceBook.SentHome(self, entry.Guest.From)).Concat(all.Where(entry => !entry.Guest.Envoy).Take(Rules.summon_ministers)).ToList();
    }

    public static string Options(Kingdom self) => AiRulerBrief.Say("guests", string.Join(LM.Get("list_separator"), Guests(self).Select(entry => entry.Guest.Envoy
        ? AiRulerBrief.Say("envoy", entry.Guest.Who.Name, entry.Guest.Who.Identity.id, entry.Guest.From.GetKingdomName(), entry.Topics[0].Line)
        : AiRulerBrief.Say("minister", entry.Guest.Who.Name, entry.Guest.Who.Identity.id, AiRulerBrief.Plain(entry.Guest.Post), entry.Topics[0].Line))));

    public static string Why(AiRulerSeat seat, Kingdom self, long person)
    {
        int most = Rules.Freedom(seat.freedom).summon;
        if (most <= 0) return "ai_ruler_why_freedom";
        if (Audience.HostOf(self) != self) return "surrender_why_member";
        if (Calls.Count(call => call.Seat == seat) >= most) return "ai_ruler_why_summon";
        List<AudienceEntry> guests = Guests(self);
        return guests.Count == 0 || person >= 0L && !guests.Exists(entry => entry.Guest.Who.Identity.id == person) ? "ai_ruler_why_guest" : null;
    }

    // 记下要问的，逐个发出去(见 Tick)；答了才有分晓
    public static string Summon(AiRulerSeat seat, Kingdom self, AiRulerDeed deed)
    {
        if (Guests(self).Find(item => item.Guest.Who.Identity.id == deed.target_id) is not { } entry) return "ai_ruler_why_guest";
        string question = AiRulerRules.Tidy(deed.value, AudienceBook.Rules.ask_chars);
        deed.value = question.Length > 0 ? question : entry.Topics[0].Ask;
        deed.to = entry.Guest.Envoy ? entry.Guest.From.GetKingdomName() : "";
        Calls.Add(new Summons
        {
            Seat = seat, Deed = deed, Purse = (long)(AiRuler.PurseOf(seat, self) * Rules.summon_share), Ask = new AudienceAsk { Guest = entry.Guest, Question = deed.value, World = ScribeArchive.World }
        });
        return null;
    }

    private static void Pay(Summons call, (long tokens, double cost) used)
    {
        call.Seat.tokens += used.tokens;
        call.Seat.cost += used.cost;
    }

    // ───────── 每帧 ─────────
    public static void Tick()
    {
        if (Calls.Count == 0) return;
        // 换了世界：旧世界的人不作数
        if (Calls.Exists(call => call.Ask.World != ScribeArchive.World))
        {
            foreach (Summons call in Calls.Where(call => call.Sent)) Pay(call, call.Ask.Abort());
            Calls.Clear();
            return;
        }
        if (BackgroundSave.Busy) return;
        if (Calls.Find(call => call.Sent && call.Ask.Done) is { } heard)
        {
            Calls.Remove(heard);
            Pay(heard, heard.Ask.Charge());
            Hear(heard);
            AiRulerBook.Touch();
            return;
        }
        if (Calls.Find(call => !call.Sent) is not { } next) return;
        ScribeProvider provider = AiRuler.ProviderOf(next.Seat);
        // 一次只答得了一问的接口：等前头的答完
        if (HistoryScribe.OneByOne(provider) && (AiRuler.Busy || Calls.Exists(call => call.Sent))) return;
        Kingdom self = AiRulerBook.RealmOf(next.Seat);
        string refused = self == null || !next.Seat.active || Audience.Why(next.Ask.Guest) != null ? "gone" : Audience.Send(next.Ask, provider);
        next.Sent = true;
        if (refused == null) return;
        Calls.Remove(next);
        Fail(next, self, refused == "budget" ? "ai_ruler_why_budget" : "ai_ruler_later_unheard");
        AiRulerBook.Touch();
    }

    private static void Fail(Summons call, Kingdom self, string why)
    {
        call.Deed.done = false;
        call.Deed.why = why;
        if (self != null) AiRulerTally.Close(call.Deed, self, false, LM.Get(why));
    }

    private static void Hear(Summons call)
    {
        Kingdom self = AiRulerBook.RealmOf(call.Seat);
        AudienceGuest guest = call.Ask.Guest;
        bool gone = self == null || Audience.Why(guest) != null || guest.Envoy && (guest.From.data == null || guest.From.isRekt());
        if (gone || Audience.Read(call.Ask) is not { } reply)
        {
            Fail(call, self, "ai_ruler_later_unheard");
            return;
        }
        Audience.Keep(call.Ask, reply);
        if (guest.Envoy)
        {
            Settle(call, self, guest);
            return;
        }
        // 臣子：话里有假就申斥，句句属实就嘉许
        bool lied = reply.Marks.Exists(mark => mark.verdict == AudienceMark.False), honest = !lied && reply.Marks.Exists(mark => mark.verdict == AudienceMark.True);
        List<AudienceDeed> deeds = AudienceActs.Of(guest);
        if ((lied || honest) && deeds.Count > 1) AudienceActs.Do(deeds[lied ? 1 : 0], guest);
        call.Deed.gain = LM.Get(lied ? "audience_rebuke" : honest ? "audience_praise" : "ai_ruler_later_asked");
        AiRulerTally.Close(call.Deed, self, true, AiRulerRules.Tidy(reply.Say, 40));
    }

    // 来使谈的：本国许不起、许不得的划去，他肯就立约
    private static void Settle(Summons call, Kingdom self, AudienceGuest guest)
    {
        List<AudienceOption> options = AudienceParley.Options(guest);
        List<AudienceTermSay> On() => AudienceParley.Draft(guest, options).Where(say => say.on && !say.refused).ToList();
        AudienceOption Ours(AudienceTermSay say) => options.Find(option => option.Key == say.key && option.Ours);
        foreach (AudienceTermSay say in On())
            if (Ours(say) is { } ours && !Rules.summon_gives.Contains(ours.Kind.id)) AudienceParley.Toggle(guest, options, say.key);
        long given = 0L;
        foreach (AudienceTermSay say in On())
        {
            if (Ours(say) is not { } gift || gift.Kind.sizes.Count == 0) continue;
            int money = AudienceParley.MoneyOf(gift, say.size, guest.Host, guest.From);
            if (given + money > call.Purse) AudienceParley.Toggle(guest, options, say.key);
            else given += money;
        }
        string why = AudienceParley.Sign(guest);
        if (why != null)
        {
            Fail(call, self, why);
            return;
        }
        AudiencePact pact = AudiencePacts.Of(self).FirstOrDefault(made => made.from == guest.From.id);
        call.Deed.spent += given;
        call.Deed.gain = pact?.name ?? LM.Get("ai_ruler_later_signed");
        AiRulerTally.Close(call.Deed, self, true, pact == null ? LM.Get("ai_ruler_later_signed") : string.Join(LM.Get("audience_comma"), pact.clauses.Select(clause => clause.what)));
    }
}
#endif
