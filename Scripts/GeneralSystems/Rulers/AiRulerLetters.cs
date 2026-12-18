#if !EC_SERVER
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国书(用户 2026-12-19"诏书、国书上屏")：AI 执政的国结盟、宣战、议和、称臣时附一封国书给对方；
// 对方也交给 AI 的，下一回问它时列在【来书】里，回书写在同一封上。国书只是文字，办不办照游戏规则(见 AiRulerActs)
public static class AiRulerLetters
{
    private static AiRulerLively Set => AiRulerBook.Rules.lively;

    public static List<AiRulerLetter> Send(AiRulerSeat seat, Kingdom realm, List<(long to, string kind, string text)> letters)
    {
        var sent = new List<AiRulerLetter>();
        if (!seat.edicts) return sent;
        int no = AiRulerBook.Seats.SelectMany(one => one.letters).Select(letter => letter.no).DefaultIfEmpty(0).Max();
        foreach ((long to, string kind, string text) in letters)
        {
            Kingdom other = World.world.kingdoms.get(to);
            if (other?.data == null || other.isRekt() || other == realm) continue;
            var letter = new AiRulerLetter
            {
                no = ++no, from = realm.id, to = to, from_name = realm.GetKingdomName(), to_name = other.GetKingdomName(), kind = kind, text = text,
                at = World.world.getCurWorldTime(), era = AiRulerBrief.YearText(realm)
            };
            seat.letters.Add(letter);
            sent.Add(letter);
        }
        if (seat.letters.Count > Set.letters_kept) seat.letters.RemoveRange(0, seat.letters.Count - Set.letters_kept);
        return sent;
    }

    // 寄给这一国、还没回的(两年内)
    public static List<AiRulerLetter> Inbox(Kingdom realm) => AiRulerBook.Seats.SelectMany(seat => seat.letters)
        .Where(letter => letter.to == realm.id && letter.answered_at < 0d && World.world.getCurWorldTime() - letter.at < 120d).OrderBy(letter => letter.at).Take(3).ToList();

    public static IEnumerable<string> Brief(Kingdom realm) => Inbox(realm).Select(letter =>
        AiRulerBrief.Say("letter_in", letter.no, AiRulerBrief.Plain(letter.from_name), letter.from, letter.era, letter.text));

    public static List<AiRulerLetter> Answer(Kingdom realm, List<(int letter, string text)> replies)
    {
        var answered = new List<AiRulerLetter>();
        List<AiRulerLetter> inbox = Inbox(realm);
        foreach ((int no, string text) in replies)
            if (inbox.Find(letter => letter.no == no) is { } letter)
            {
                (letter.answer, letter.answered_at, letter.answer_era) = (text, World.world.getCurWorldTime(), AiRulerBrief.YearText(realm));
                answered.Add(letter);
            }
        return answered;
    }

    // 本国收发的，新的在前(执政页「国书」)
    public static List<AiRulerLetter> Of(Kingdom realm) => AiRulerBook.Seats.SelectMany(seat => seat.letters)
        .Where(letter => letter.from == realm.id || letter.to == realm.id).OrderByDescending(letter => letter.at).ToList();
}
#endif
