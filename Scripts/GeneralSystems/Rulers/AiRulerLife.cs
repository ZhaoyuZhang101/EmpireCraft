#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.UI.Components;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// AI 执政的生气七样(用户 2026-12-19"让别人感觉到这个国家是活的"，参考稿 pc01~05、pd01~04)：
//   人格与记忆(AiRulerMind)、朝议(AiRulerCouncil)、天意与神谕(AiRulerOmens)、诏书国书(AiRulerLetters、EdictHerald)、一生关口、左右(AiRulerRetinue)。
// 这里只管串起来：每月记事、发问前拟奏章与左右、往国情里添几节、回话到了逐项照办、交给弹窗。
// 总开关在 AI 设置(ScribeSettings.ai_lively)，各国另有各样的开关(AiRulerSeat.mind 等)；弹窗另有开关(ai_popups)
public static class AiRulerLife
{
    private static AiRulerLively Set => AiRulerBook.Rules.lively;
    public static bool On => ScribeSettings.Current.ai_lively;
    public static bool Popups => ScribeSettings.Current.ai_popups;

    public static PersonView Person(long identity) =>
        identity >= 0 && SpecificClanManager.getPerson(identity) is { } found ? PersonView.Of(found) : default;

    // 没有对象的一件心事：驳了直臣、斥了神谕
    public static void Note(AiRulerSeat seat, Kingdom realm, string key, string name)
    {
        if (!seat.mind) return;
        seat.memories.Add(new AiRulerMemory
        {
            kind = key.StartsWith("oracle") ? "heaven" : "shame", text = string.Format(LM.Get("ai_ruler_note_" + key), name), weight = 1,
            at = World.world.getCurWorldTime(), era = AiRulerBrief.YearText(realm), lord = true
        });
    }

    public static void Month(AiRulerSeat seat, Kingdom realm)
    {
        if (!On) return;
        AiRulerMind.Month(seat, realm);
        AiRulerOmens.Month(seat);
    }

    // 发问前：拟奏章、点左右(回话到了按编号认)
    public static void Prepare(AiRulerSeat seat, Kingdom realm)
    {
        if (On)
        {
            AiRulerCouncil.Draft(seat, realm);
            AiRulerRetinue.Draft(seat, realm);
        }
        else
        {
            seat.memos.Clear();
            seat.aides.Clear();
        }
    }

    // 嘱咐末尾添的说明(各国一样)：神谕与天命不随生气开关，人降下的话总要回
    public static string System => (On ? Set.system + "\n" : "") + AiRulerBook.Rules.heaven_system;

    // 国情里添的几节
    public static IEnumerable<(string key, IEnumerable<string> lines)> Sections(AiRulerSeat seat, Kingdom realm)
    {
        if (On)
        {
            if (seat.mind) yield return ("mind", AiRulerMind.Brief(seat, realm).ToList());
            if (seat.story)
                yield return ("moments", AiRulerMind.Waiting(seat).Select(moment => AiRulerBrief.Say("moment", moment.no, moment.text, moment.era)).ToList());
            yield return ("aides", AiRulerRetinue.Brief(seat).ToList());
            yield return ("memos", AiRulerCouncil.Brief(seat).ToList());
            if (seat.edicts) yield return ("letters", AiRulerLetters.Brief(realm).ToList());
        }
        yield return ("charges", AiRulerOmens.ChargeBrief(seat).ToList());
        yield return ("oracle", AiRulerOmens.Brief(seat).ToList());
    }

    // 回话到了：逐项照办，再上屏
    public static void Apply(AiRulerSeat seat, Kingdom realm, string cause, AiRulerReply reply, AiRulerDecision made)
    {
        PersonView ruler = realm.RulerPerson();
        // 神谕、天命先记：不随生气开关
        AiRulerOracle oracle = AiRulerOmens.Answer(seat, realm, reply.Belief, reply.Answer, made.title, reply.Charge);
        AiRulerOmens.Fulfil(seat, reply.Kept);
        if (!On)
        {
            seat.memos.Clear();
            if (oracle != null && Popups) EdictHerald.Card("oracle", realm, ruler, LM.Get("ai_ruler_oracle_" + oracle.form), made.era, oracle.answer, LM.Get("ai_ruler_belief_" + oracle.belief));
            return;
        }
        string era = made.era;
        if (seat.edicts) made.edict = reply.Edict;
        if (reply.Heart.Length > 0) (seat.heart, seat.heart_era) = (reply.Heart, era);
        made.memos = AiRulerCouncil.Rule(seat, realm, reply.Rulings);
        AiRulerRetinue.Answer(seat, realm, reply.Grants);
        foreach ((long target, string how, string text) in reply.Vows) AiRulerMind.Vow(seat, realm, target, how, text);
        // 兴兵：记进一生
        foreach (AiRulerDeed deed in made.deeds.Where(deed => deed.done && deed.act == "declare"))
            if (World.world.kingdoms.get(deed.target_id) is { } foe) AiRulerMind.Moment(seat, realm, "war", default, foe.GetKingdomName());
        foreach ((int no, string line) in reply.Lines)
            if (seat.moments.Find(moment => moment.no == no && moment.line.Length == 0) is { } moment) moment.line = line;
        List<AiRulerLetter> sent = AiRulerLetters.Send(seat, realm, reply.Letters);
        List<AiRulerLetter> answered = AiRulerLetters.Answer(realm, reply.Replies);

        // ── 上屏 ──
        if (!Popups) return;
        if (oracle != null) EdictHerald.Card("oracle", realm, ruler, LM.Get("ai_ruler_oracle_" + oracle.form), era, oracle.answer, LM.Get("ai_ruler_belief_" + oracle.belief));
        if (seat.edicts && made.edict.Length > 0)
        {
            bool grave = Set.grave_causes.Contains(cause) || made.deeds.Exists(deed => deed.done && Set.grave_acts.Contains(deed.act));
            if (grave) EdictHerald.Card("edict", realm, ruler, made.title, era, made.edict, Deeds(made));
            else EdictHerald.Toast(realm, made.title.Length > 0 ? made.title : made.edict);
        }
        if (seat.story)
            foreach (AiRulerMoment moment in seat.moments.Where(moment => !moment.shown && moment.line.Length > 0).ToList())
            {
                moment.shown = true;
                EdictHerald.Card("story", realm, ruler, LM.Get("ai_ruler_moment_head_" + moment.kind), moment.era, moment.line, moment.text, moment.other);
            }
        foreach (AiRulerLetter letter in sent) EdictHerald.Toast(realm, string.Format(LM.Get("ai_ruler_letter_toast"), letter.from_name, letter.to_name));
        foreach (AiRulerLetter letter in answered) EdictHerald.Toast(realm, string.Format(LM.Get("ai_ruler_letter_answer_toast"), letter.to_name, letter.from_name));
    }

    // 诏书下面一行：办成了的几件
    private static string Deeds(AiRulerDecision made) => string.Join(" · ", made.deeds.Where(deed => deed.done).Take(4)
        .Select(deed => LM.Get("ai_ruler_act_" + deed.act) + (deed.target.Length > 0 ? " " + deed.target : "")));
}
#endif
