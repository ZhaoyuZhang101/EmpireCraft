#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.UI.Windows;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 被问话的人与召他的那一国。来使另有所来的国与来意
public sealed class AudienceGuest
{
    public PersonView Who;
    public Kingdom Host, From;
    public string Purpose = "";

    public bool Envoy => From != null;
    // 问的是本国君主自己：没有人召得动，是上天在跟他说话(用户 2026-12-19 "不是史官，是天意")
    public bool Heaven => !Envoy && Host.RulerPerson() is { Alive: true, Identity: { } lord } && lord.id == Who.Identity.id;

    public string Post => Envoy ? string.Format(LM.Get("audience_envoy_post"), From.GetKingdomName()) : PostOf(Who);

    public static string PostOf(PersonView person) => person.IsKing && person.Kingdom is { } realm
        ? string.Format(LM.Get("audience_ruler_post"), realm.GetKingdomName()) : person.Identity == null ? "" : SpecificClanWindow.Post(person.Identity);

    // 来使、君主自己不论派系
    public FixedFaction Faction => !Envoy && !Heaven && Host.IsEmpire() && CourtSystem.Applies(Host.GetEmpire()) ? CourtSystem.FactionOf(Host.GetEmpire(), Who) : null;
}

// 在问的一次
public sealed class AudienceAsk : AiCall
{
    internal override bool ForAudience => true;
    public AudienceGuest Guest;
    public PersonView Other;
    public string Question = "", Heard = "";
    // Relay：对质，这人答完接着问对方
    public bool Pressed, Relay;
    // 问的是交给 AI 执政的君主本人：上天的话他会表态、应允，随后照办(见 AiRulerOmens.Heard)
    public bool Heaven;
    internal AudienceFacts Facts;
    // 来使：这一问给他看的可议之款
    internal List<AudienceOption> Options;
}

// 没问成的一次，留着好再问
public sealed class AudienceTrouble
{
    public AudienceAsk Ask;
    public string Why = "";
    public int Status;
}

// 召见问对(用户 2026-12-16 认可的参考稿 y01~y05)：AI 照实情扮被召的人答话，真假由游戏核(见 AudienceRules.Parse)。
// 点了才问，一次只问一人，花费算在 AI 的总额度里；话本身不改世界，处置才作数(见 AudienceActs)。没回话的不算、不记旧录
public static class Audience
{
    private static readonly Dictionary<long, (int world, long host, long from, string purpose)> Envoys = new();

    public static AudienceAsk Ask { get; private set; }
    public static AudienceTrouble Trouble { get; private set; }
    private static AudienceRules Rules => AudienceBook.Rules;

    public static ScribeProvider Provider => ScribeSettings.Current.ChosenForAudience;

    // 单独挑一家，空 = 随设置。正在等的那一问不受影响；没答成的还留着，换了家可以再问
    public static void Choose(string provider)
    {
        ScribeSettings.Current.audience_provider = provider;
        ScribeSettings.Save();
        AudienceBook.Touch();
    }

    // ───────── 谁 ─────────
    private static Kingdom Usable(Kingdom realm) => realm?.data == null || realm.isRekt() ? null : realm;

    // 这人归谁召：来使是受访国，别人是本国，帝国治下的是朝廷
    public static AudienceGuest GuestOf(PersonalClanIdentity identity)
    {
        if (identity == null) return null;
        PersonView who = PersonView.Of(identity);
        Kingdom own = Usable(who.Kingdom);
        if (own == null) return null;
        if (Envoys.TryGetValue(identity.id, out var mission) && mission.world == ScribeArchive.World && Usable(World.world.kingdoms.get(mission.host)) is { } visited &&
            Usable(World.world.kingdoms.get(mission.from)) is { } from && from != visited)
            return new AudienceGuest { Who = who, Host = visited, From = from, Purpose = mission.purpose };
        return new AudienceGuest { Who = who, Host = HostOf(own) };
    }

    public static Kingdom HostOf(Kingdom own)
    {
        Empire empire = own.GetEmpire();
        return empire != null && !empire.isRekt() && !empire.IsArchived() ? Usable(empire.CoreKingdom) ?? own : own;
    }

    // 请来使上殿：记下受访国与来意，人物窗口照这个开；本朝的人不用记
    public static void Receive(AudienceGuest guest)
    {
        if (guest.Envoy) Envoys[guest.Who.Identity.id] = (ScribeArchive.World, guest.Host.id, guest.From.id, guest.Purpose);
        else Envoys.Remove(guest.Who.Identity.id);
    }

    // 问不得的缘由(本地化键)；空 = 可以问
    public static string Why(AudienceGuest guest)
    {
        if (guest == null) return "audience_why_realm";
        if (!guest.Who.Alive) return "audience_why_dead";
        return guest.Who.Adult ? null : "audience_why_young";
    }

    // ───────── 发问 ─────────
    // 对质时 other 是对方：both 两人依次答，否则只问这一个
    public static void Speak(AudienceGuest guest, string question, PersonView other = default, bool pressed = false, bool both = true) =>
        Begin(new AudienceAsk { Guest = guest, Question = AiRulerRules.Tidy(question, Rules.ask_chars), Other = other, Pressed = pressed, Relay = both && other.Alive });

    private static void Begin(AudienceAsk ask)
    {
        if (Ask != null || ask.Question.Length == 0 || Why(ask.Guest) != null) return;
        Trouble = null;
        ask.World = ScribeArchive.World;
        ScribeProvider provider = Provider;
        string refused = "unset";
        if (provider != null)
        {
            refused = Send(ask, provider);
        }
        if (refused != null)
        {
            Fail(ask, refused, 0);
            return;
        }
        Ask = ask;
        AudienceBook.Touch();
    }

    // 把实情、可议之款附上，发给这一家(AI 君主自己召见也走这里，见 AiRulerAudience)；没发成的返回缘由
    internal static string Send(AudienceAsk ask, ScribeProvider provider)
    {
        ask.World = ScribeArchive.World;
        ask.Facts = AudienceFacts.Of(ask.Guest, ask.Question, ask.Other);
        if (ask.Guest.Envoy) ask.Options = AudienceParley.Options(ask.Guest);
        ask.Heaven = ask.Guest.Heaven && AiRulerOmens.Listens(ask.Guest.Host);
        return ask.Launch(provider, Rules.SystemText(ScribeSettings.Current.Language, ask.Options != null, ask.Heaven), ask.Facts.Text(ask.Guest, ask.Question, ask.Other, ask.Heard, ask.Pressed, ask.Options),
            Rules.max_tokens, Rules.idle_seconds);
    }

    // 收到的话；认不出来的返回空
    internal static AudienceReply Read(AudienceAsk ask) => ask.Failed == null ? Rules.Parse(ask.Text, ask.Facts.List, LM.Get("audience_unsaid"), ask.Options) : null;

    public static void Again()
    {
        if (Trouble?.Ask is not { } old || GuestOf(old.Guest.Who.Identity) is not { } guest) return;
        PersonView other = old.Other.Identity != null ? PersonView.Of(old.Other.Identity) : default;
        Begin(new AudienceAsk { Guest = guest, Question = old.Question, Other = other, Pressed = old.Pressed, Relay = old.Relay, Heard = old.Heard });
    }

    // 作罢：在问的停下，没问成的不再提
    public static void Drop()
    {
        Ask?.Abort();
        Ask = null;
        Trouble = null;
        AudienceBook.Touch();
    }

    private static void Fail(AudienceAsk ask, string why, int status, string trouble = "")
    {
        Trouble = new AudienceTrouble { Ask = ask, Why = why, Status = status };
        // 只记缘由与状态码：回话、地址里可能带着密钥
        LogService.LogInfo($"[EmpireCraft][召见] 没有回话: {why} {status}{trouble}");
        AudienceBook.Touch();
    }

    // ───────── 收话 ─────────
    public static void Tick()
    {
        AudienceConsults.Tick();
        // 换了世界：旧世界的人不作数
        if (Trouble != null && Trouble.Ask.World != ScribeArchive.World) Trouble = null;
        AudienceAsk ask = Ask;
        if (ask == null) return;
        if (ask.World != ScribeArchive.World)
        {
            Drop();
            return;
        }
        if (!ask.Done || BackgroundSave.Busy) return;
        Ask = null;
        ask.Charge();
        AudienceReply reply = Read(ask);
        if (reply == null)
        {
            Fail(ask, ask.Failed ?? "garbled", ask.Status, ask.Trouble);
            return;
        }
        Keep(ask, reply);
        // 对质：话传到对方耳朵里，接着让对方答
        if (!ask.Relay || GuestOf(ask.Other.Identity) is not { } second || Why(second) != null) return;
        Begin(new AudienceAsk { Guest = second, Question = ask.Question, Other = PersonView.Of(ask.Guest.Who.Identity), Heard = reply.Say });
    }

    internal static void Keep(AudienceAsk ask, AudienceReply reply)
    {
        PersonalClanIdentity self = ask.Guest.Who.Identity;
        // 推到谁头上：只认给过它的那几个人
        bool known = ask.Facts.Named.Any(person => person.Identity.id == reply.Accuse) || ask.Other.Identity?.id == reply.Accuse;
        var turn = new AudienceTurn
        {
            at = World.world.getCurWorldTime(), era = AiRulerBrief.YearText(ask.Guest.Host), ask = ask.Question, say = reply.Say, mood = reply.Mood, refused = reply.Refused,
            pressed = ask.Pressed, marks = reply.Marks, next = reply.Next, accuse = known && reply.Accuse != self.id ? reply.Accuse : -1L, face = ask.Other.Exists ? ask.Other.Name : "",
            heed = ask.Heaven ? reply.Heed : "", charge = ask.Heaven ? reply.Charge : ""
        };
        if (ask.Pressed && ask.Guest.Faction is { } faction) CourtSystem.AdjustFaction(ask.Guest.Host.GetEmpire(), faction, "favor", Rules.press_favor);
        // 等话的工夫里他已复命的，不再往下谈
        List<AudienceOption> options = ask.Guest.Envoy && !AudienceBook.SentHome(ask.Guest.Host, ask.Guest.From) ? AudienceParley.Options(ask.Guest) : null;
        // 问到了却谈不成的，不管他嘴上怎么说，缘由摆在前头
        if (options != null)
            turn.marks.InsertRange(0, AudienceParley.Press(ask.Guest, ask.Question, options, reply.Terms).Select(barred => new AudienceMark
            {
                icon = barred.kind.icon, says = string.Format(LM.Get("audience_barred"), LM.Get("audience_c_" + barred.kind.id)), real = LM.Get(barred.why), verdict = AudienceMark.Barred
            }));
        AudienceBook.Add(self.id, turn);
        // 上天的话：表了态的记进天命，应允的随后照办
        if (ask.Heaven && turn.heed.Length > 0) AiRulerOmens.Heard(ask.Guest.Host, ask.Question, reply.Say, turn.heed, turn.charge);
        if (options != null && reply.Terms.Count > 0) AudienceParley.Heard(ask.Guest, options, reply.Terms);
    }
}
#endif
