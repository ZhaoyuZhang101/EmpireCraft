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

// 左右(用户 2026-12-19"身边的人也有心思")：储君、后妃、权臣、大将各有所图，递话给君主，君主准与不准。
//   · 谁在身边、图什么由游戏照数据定(储君年纪与战事、后妃有没有亲子、权臣、兵最多的将)，不另问 AI；
//   · 亲疏 0~100 按人记：准了近、驳了远，平日慢慢回到六十；
//   · 疏到 lean_sore 以下的权臣、大将，所在派系怨望涨(结党、谋变走朝堂现有的规则)。
public static class AiRulerRetinue
{
    private static AiRulerLively Set => AiRulerBook.Rules.lively;

    public static void Draft(AiRulerSeat seat, Kingdom realm)
    {
        seat.aides.Clear();
        if (!seat.retinue) return;
        PersonView ruler = realm.RulerPerson();
        bool war = realm.getWars().Any(item => item?.data != null && !item.hasEnded());
        Kingdom foe = realm.getWars().Where(item => item?.data != null && !item.hasEnded()).Select(item => item.main_attacker == realm ? item.main_defender : item.main_attacker)
            .FirstOrDefault(other => other?.data != null);
        var seen = new HashSet<long> { ruler.Identity?.id ?? -1L };
        void Take(PersonView person, string role, Func<int, string> aim, string arg = "")
        {
            if (seat.aides.Count >= Set.aides || person is not { Alive: true, Identity: not null } || !seen.Add(person.Identity.id)) return;
            int lean = Lean(seat, person);
            string goal = aim(lean);
            seat.aides.Add(new AiRulerAide
            {
                person = person.Identity.id, role = role, name = person.Name, aim = goal, lean = lean, era = AiRulerBrief.YearText(realm),
                say = string.Format(Set.whispers.TryGetValue(goal, out string line) ? line : "", arg)
            });
        }
        PersonView heir = realm.GetHeirPerson();
        Take(heir, "heir", _ => war && heir.Age >= 16 ? "heir_war" : ruler.Age >= 55 && heir.Adult ? "heir_rule" : "heir_learn");
        PersonView consort = AiRulerMind.Spouse(ruler);
        bool ownSon = consort.Identity != null && RulerPersonText.Children(ruler).Any(child => child.is_alive && child.id != heir.Identity?.id && IsChildOf(child, consort));
        string kin = consort.Identity?.familyName is { Length: > 0 } family ? family + LM.Get("ai_ruler_aide_kin") : LM.Get("ai_ruler_aide_kin_plain");
        Take(consort, "consort", _ => ownSon ? "consort_heir" : war && realm.getWars().Any(item => WarSituation.WarYears(item) >= 2f) ? "consort_calm" : "consort_kin", kin);
        Empire empire = realm.IsEmpire() ? realm.GetEmpire() : null;
        PersonView minister = (empire != null ? CliqueSystem.Courtiers(empire).AsEnumerable() : CourtSystem.CoreOfficeHolders(realm))
            .Where(person => person is { Alive: true, Adult: true, IsKing: false } && person.InOffice).OrderByDescending(person => person.Renown).FirstOrDefault();
        string rival = Rival(realm, minister);
        Take(minister, "minister", lean => lean < 40 ? "minister_power" : AiRulerBrief.Heart(realm) < 50 ? "minister_reform" : rival.Length > 0 ? "minister_purge" : "minister_power",
            AiRulerBrief.Heart(realm) < 50 || rival.Length == 0 ? LM.Get("ai_ruler_aide_affairs") : rival);
        if (CorpsSystem.Enabled && CorpsSystem.Of(realm).OrderByDescending(corps => corps.strength).FirstOrDefault() is { } top)
            Take(CorpsSystem.GeneralView(top), "general", lean => lean < 35 ? "general_hold" : war && foe != null ? "general_war" : realm.GetMoney() < 200 ? "general_pay" : "general_war",
                foe != null ? AiRulerBrief.Plain(foe.GetKingdomName()) : LM.Get("ai_ruler_aide_border"));
        // 「求战」的大将没有仗可请时改求增饷
        foreach (AiRulerAide aide in seat.aides.Where(aide => aide.aim == "general_war" && foe == null))
            (aide.aim, aide.say) = ("general_pay", Set.whispers.TryGetValue("general_pay", out string pay) ? pay : "");
    }

    private static bool IsChildOf(PersonalClanIdentity child, PersonView parent) =>
        RulerPersonText.Children(parent).Exists(one => one.id == child.id);

    // 权臣要清的人：别派里名望最高的官
    private static string Rival(Kingdom realm, PersonView minister)
    {
        if (!minister.Exists || !realm.IsEmpire()) return "";
        Empire empire = realm.GetEmpire();
        FixedFaction own = CourtSystem.FactionOf(empire, minister);
        PersonView other = CliqueSystem.Courtiers(empire).Where(person => person.Alive && person.Identity?.id != minister.Identity?.id && own != null && CourtSystem.FactionOf(empire, person) is { } theirs && theirs != own)
            .OrderByDescending(person => person.Renown).FirstOrDefault();
        return other.Exists ? other.Name : "";
    }

    // 亲疏：记过的照记的，没记过的六十起，特质加减；每问一回往六十挪一点
    private static int Lean(AiRulerSeat seat, PersonView person)
    {
        long id = person.Identity.id;
        if (!seat.leans.TryGetValue(id, out int lean))
            lean = 60 - (person.HasTrait("ambitious") ? 12 : 0) - (person.HasTrait("deceitful") ? 6 : 0) + (person.HasTrait("honest") ? 8 : 0) + (person.HasTrait("content") ? 6 : 0);
        else if (lean != 60) lean += Math.Sign(60 - lean) * Math.Min(Set.lean_drift, Math.Abs(60 - lean));
        seat.leans[id] = Math.Max(0, Math.Min(100, lean));
        return seat.leans[id];
    }

    public static IEnumerable<string> Brief(AiRulerSeat seat) => seat.aides.Select((aide, at) => AiRulerBrief.Say("aide", at + 1, aide.name,
        Set.roles.TryGetValue(aide.role, out string role) ? role : aide.role, Set.aims.TryGetValue(aide.aim, out string aim) ? aim : aide.aim, aide.lean, aide.say));

    // 答复：亲疏跟着动；准了名望涨；疏远了的权臣、大将所在派系怨望涨
    public static void Answer(AiRulerSeat seat, Kingdom realm, List<(int aide, string grant, string say)> grants)
    {
        Empire empire = realm.IsEmpire() ? realm.GetEmpire() : null;
        foreach ((int at, string grant, string say) in grants)
        {
            if (at < 1 || at > seat.aides.Count) continue;
            AiRulerAide aide = seat.aides[at - 1];
            (aide.grant, aide.reply) = (grant, say);
            aide.lean = seat.leans[aide.person] = AiRulerBook.Rules.Lean(aide.lean, grant);
            PersonView who = AiRulerLife.Person(aide.person);
            if (grant == "yes" && who.Alive) who.AddRenown(Set.renown_grant);
            if (aide.lean < Set.lean_sore && aide.role is "minister" or "general" && empire != null && who.Exists)
                CourtSystem.AdjustFaction(empire, CourtSystem.FactionOf(empire, who), "grievance", Set.grievance_reject);
        }
        // 记得多了按人删(只留眼下这几位与亲疏偏得远的)
        if (seat.leans.Count > 40)
            foreach (long id in seat.leans.Where(pair => Math.Abs(pair.Value - 60) < 10 && !seat.aides.Exists(aide => aide.person == pair.Key)).Select(pair => pair.Key).ToList())
                seat.leans.Remove(id);
    }
}
#endif
