#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 朝议(用户 2026-12-19"朝堂有人说话")：定大计之前，在任的大臣照眼下国情上奏，君主逐道批红。
//   · 奏章由游戏照数据拟(不另问 AI)：用兵、议和、赈济、节用、募兵、边备、劾奏、立储、减税；
//   · 一件事交给一位大臣，尚武的、在兵部的先领用兵边备，诚直的先领劾奏，没有合适的谁都可以；
//   · 批红：采纳的本人名望涨、所在派系圣眷涨；驳回的派系怨望涨；留中的小涨怨望。
public static class AiRulerCouncil
{
    private static AiRulerLively Set => AiRulerBook.Rules.lively;

    // 拟这一回的奏章，记在 seat.memos 等回话来批
    public static void Draft(AiRulerSeat seat, Kingdom realm)
    {
        seat.memos.Clear();
        if (!seat.council) return;
        Empire empire = realm.IsEmpire() ? realm.GetEmpire() : null;
        List<PersonView> court = (empire != null ? CliqueSystem.Courtiers(empire).AsEnumerable() : CourtSystem.CoreOfficeHolders(realm))
            .Where(person => person is { Alive: true, Adult: true, IsKing: false }).Distinct().Take(24).ToList();
        if (court.Count == 0) return;
        var used = new HashSet<long>();
        foreach ((string issue, Kingdom target, string about) in Issues(realm))
        {
            if (seat.memos.Count >= Set.memo_most) break;
            PersonView who = court.Where(person => person.Identity != null && !used.Contains(person.Identity.id)).OrderByDescending(person => Fit(person, issue)).ThenByDescending(person => person.Renown).FirstOrDefault();
            if (!who.Exists) break;
            used.Add(who.Identity.id);
            FixedFaction faction = empire != null ? CourtSystem.FactionOf(empire, who) : null;
            seat.memos.Add(new AiRulerMemo
            {
                person = who.Identity.id, target = target?.id ?? -1L, name = who.Name, post = Post(who), faction = faction?.Name ?? "", issue = issue,
                stance = LM.Get("ai_ruler_memo_stance_" + issue), text = Text(issue, target, about)
            });
        }
    }

    // 眼下该上奏的事，急的在前
    private static IEnumerable<(string issue, Kingdom target, string about)> Issues(Kingdom realm)
    {
        var found = new List<(int weight, string issue, Kingdom target, string about)>();
        double own = Math.Max(1d, WarSituation.Power(realm));
        War worst = realm.getWars().Where(war => war?.data != null && !war.hasEnded()).OrderByDescending(WarSituation.WarYears).FirstOrDefault();
        if (worst != null)
        {
            Kingdom foe = worst.main_attacker == realm ? worst.main_defender : worst.main_attacker;
            if (foe?.data != null && (SurrenderSystem.Peril(realm) != null || WarSituation.WarYears(worst) >= 3f))
                found.Add((SurrenderSystem.Peril(realm) != null ? 95 : 60, "peace", foe, ""));
        }
        else
        {
            Kingdom prey = AiRulerBrief.Targets(realm, 6).Where(other => !realm.isInWarWith(other) && WarSituation.Power(other) < own * 0.6d && WarReach.Reachable(realm, other))
                .OrderBy(WarSituation.Power).FirstOrDefault();
            if (prey != null) found.Add((45, "war", prey, ""));
        }
        Kingdom threat = AiRulerBrief.Targets(realm, 6).Where(other => !realm.isInWarWith(other) && WarSituation.Power(other) > own * 1.5d && realm.IsNeighbourWith(other))
            .OrderByDescending(WarSituation.Power).FirstOrDefault();
        if (threat != null) found.Add((50, "guard", threat, ""));
        City hungry = realm.cities.FirstOrDefault(city => city?.data != null && FamineUnrestSystem.InFamine(city));
        if (hungry != null) found.Add((80, "relief", null, hungry.GetCityName()));
        if (TreasurySystem.Report(realm) is { } books && books.operating_balance < 0) found.Add((55, "treasury", null, ""));
        if (AiRulerBrief.Heart(realm) < 45) found.Add((58, "tax", null, ""));
        if (!realm.GetHeirPerson().Alive && realm.RulerPerson().Age >= 40) found.Add((52, "heir", null, ""));
        if (Corrupt(realm) is { } crime) found.Add((48, "impeach", null, crime));
        if (worst == null && found.Count < 2) found.Add((20, "build", null, ""));
        return found.OrderByDescending(item => item.weight).Select(item => (item.issue, item.target, item.about));
    }

    // 有罪在身的官：「某某贪墨」
    private static string Corrupt(Kingdom realm)
    {
        foreach (PersonView person in CourtSystem.CoreOfficeHolders(realm))
        {
            if (person.Identity == null || person.IsKing) continue;
            string crimes = AudienceFacts.CrimeNames(person);
            if (!string.IsNullOrEmpty(crimes)) return person.Name + "\u0001" + crimes.Split('、', ',', '，')[0];
        }
        return null;
    }

    private static string Text(string issue, Kingdom target, string about)
    {
        string line = Set.memos.TryGetValue(issue, out string form) ? form : issue;
        string[] parts = about.Split('\u0001');
        string first = target?.data != null ? AiRulerBrief.Plain(target.GetKingdomName()) : parts[0];
        return string.Format(line, first, parts.Length > 1 ? parts[1] : "");
    }

    // 合不合他上这道奏：尚武的领兵事、诚直的劾奏、在兵部户部的领本部的事
    private static int Fit(PersonView person, string issue)
    {
        string post = Post(person);
        int fit = 0;
        bool martial = person.HasTrait("militarist") || person.HasTrait("ambitious") || person.HasTrait("bloodlust");
        switch (issue)
        {
            case "war":
            case "guard":
            case "army": fit += (martial ? 3 : 0) + (post.Contains("兵") || post.Contains("军") || post.Contains("尉") ? 2 : 0); break;
            case "peace":
            case "tax": fit += person.HasTrait("pacifist") || person.HasTrait("peaceful") || person.HasTrait("content") ? 3 : 0; break;
            case "impeach": fit += person.HasTrait("honest") ? 4 : 0; break;
            case "treasury":
            case "relief": fit += post.Contains("户") || post.Contains("司农") || post.Contains("度支") ? 3 : 0; break;
            case "heir": fit += post.Contains("礼") || post.Contains("宗") ? 3 : 0; break;
        }
        return fit;
    }

    private static string Post(PersonView person)
    {
        string post = person.Identity?.officeName;
        if (string.IsNullOrEmpty(post)) post = person.Identity?.fullOfficeName;
        return string.IsNullOrEmpty(post) ? LM.Get("ai_ruler_memo_courtier") : post;
    }

    public static IEnumerable<string> Brief(AiRulerSeat seat) => seat.memos.Select((memo, at) =>
        AiRulerBrief.Say("memo", at + 1, memo.name, memo.post, memo.faction.Length > 0 ? "·" + memo.faction : "", memo.stance, memo.text));

    // 批红：照回话里的 rulings 定，照办圣眷、名望、怨望
    public static List<AiRulerMemo> Rule(AiRulerSeat seat, Kingdom realm, List<(int memo, string how, string say)> rulings)
    {
        Empire empire = realm.IsEmpire() ? realm.GetEmpire() : null;
        foreach ((int at, string how, string say) in rulings)
        {
            if (at < 1 || at > seat.memos.Count) continue;
            AiRulerMemo memo = seat.memos[at - 1];
            (memo.ruling, memo.say) = (how, say);
            PersonView who = AiRulerLife.Person(memo.person);
            FixedFaction faction = empire != null && who.Exists ? CourtSystem.FactionOf(empire, who) : null;
            switch (how)
            {
                case "adopt":
                    CourtSystem.AdjustFaction(empire, faction, "favor", Set.favor_adopt);
                    if (who.Alive) who.AddRenown(Set.renown_grant);
                    break;
                case "half": CourtSystem.AdjustFaction(empire, faction, "favor", Set.favor_half); break;
                case "shelve": CourtSystem.AdjustFaction(empire, faction, "grievance", Set.grievance_shelve); break;
                case "reject":
                    CourtSystem.AdjustFaction(empire, faction, "grievance", Set.grievance_reject);
                    // 驳回直谏的，君主心里记一份(劾奏、议和、减税这几样是直言)
                    if (memo.issue is "impeach" or "peace" or "tax" && seat.mind) AiRulerLife.Note(seat, realm, "shame_" + memo.issue, memo.name);
                    break;
            }
        }
        List<AiRulerMemo> made = seat.memos.ToList();
        seat.memos.Clear();
        return made;
    }
}
#endif
