#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 问话时附上的实情：问到的国、说话人自己、牵涉到的人，眼下在游戏里真是什么样。回话里的说法就照这一份核(见 AudienceRules.Parse)
public sealed class AudienceFacts
{
    public readonly List<AudienceFact> List = new();
    public readonly List<PersonView> Named = new();
    private static AudienceRules Rules => AudienceBook.Rules;

    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);
    private static string Plain(string text) => Regex.Replace(text ?? "", "<[^>]*>", "").Replace('\n', ' ').Trim();

    public static AudienceFacts Of(AudienceGuest guest, string ask, PersonView other)
    {
        var facts = new AudienceFacts();
        facts.FindNamed(guest, ask, other);
        facts.Realm(guest.From ?? guest.Host);
        if (guest.Envoy) facts.Abroad(guest);
        facts.Person(guest.Who, guest, true);
        if (other.Alive) facts.Person(other, guest, false);
        foreach (PersonView person in facts.Named) facts.Person(person, guest, false);
        if (facts.List.Count > Rules.facts_most) facts.List.RemoveRange(Rules.facts_most, facts.List.Count - Rules.facts_most);
        for (int i = 0; i < facts.List.Count; i++) facts.List[i].Id = "F" + (i + 1);
        return facts;
    }

    private void Add(string kind, string state, string detail, string subject, bool mine = false)
    {
        AudienceFact fact = Rules.Make(kind, state, Plain(detail), subject, mine);
        if (fact != null && !List.Exists(old => old.Kind == fact.Kind && old.Detail == fact.Detail && old.Subject == fact.Subject)) List.Add(fact);
    }

    private static string Pick(string[] states, double value, List<float> marks, bool up) => states[Math.Min(states.Length - 1, AudienceRules.Step(value, marks, up))];

    // ───────── 国 ─────────
    private void Realm(Kingdom realm)
    {
        string name = Plain(realm.GetKingdomName());
        TreasuryReport report = TreasurySystem.Report(realm);
        double yearly = report.expense * 12d / Math.Max(1, report.months);
        long money = realm.GetMoney();
        double years = money <= 0 ? 0d : yearly <= 0d ? 99d : money / yearly;
        Add("money", Pick(new[] { "plenty", "enough", "short", "empty" }, years, Rules.money_years, true),
            years >= 99d || money <= 0 ? F("audience_f_money", money) : F("audience_f_money_years", money, years.ToString("0.0", CultureInfo.InvariantCulture)), name);
        Pay(realm);
        int heart = AiRulerBrief.Heart(realm);
        Add("heart", Pick(new[] { "calm", "uneasy", "angry" }, heart, Rules.heart_marks, true), F("audience_f_heart", heart), name);
        List<City> cities = realm.cities?.Where(city => city?.data != null && !city.isRekt()).ToList() ?? new List<City>();
        if (cities.Count > 0)
        {
            int hungry = cities.Count(FamineUnrestSystem.InFamine);
            Add("famine", hungry == 0 ? "none" : hungry * 3 < cities.Count ? "some" : "many", F(hungry == 0 ? "audience_f_fed" : "audience_f_famine", hungry), name);
            double rotten = cities.Average(city => city.GetCorruptionRate());
            Add("corrupt", Pick(new[] { "clean", "some", "rotten" }, rotten, Rules.corrupt_marks, false), F("audience_f_corrupt", Math.Round(rotten * 100d)), name);
        }
        string foes = string.Join(LM.Get("audience_comma"), realm.getWars().Where(war => war?.data != null && !war.hasEnded())
            .Select(war => war.isAttacker(realm) ? war.main_defender : war.main_attacker).Where(foe => foe?.data != null).Distinct().Take(3).Select(foe => Plain(foe.GetKingdomName())));
        Add("war", foes.Length > 0 ? "war" : "peace", foes.Length > 0 ? F("audience_f_war", foes) : LM.Get("audience_f_peace"), name);
        // 不传子孙的国(共和、选举)没有储位可说
        if (!realm.HasRulerPerson() || realm.GetRegime()?.GetLeaderSelectMethod() != Regimes.LeaderSelectMethod.Succession) return;
        PersonView heir = realm.GetHeirPerson();
        Add("heir", heir.Alive ? "set" : "unset", heir.Alive ? F("audience_f_heir", heir.Name) : LM.Get("audience_f_no_heir"), name);
    }

    private void Pay(Kingdom realm)
    {
        if (!CorpsSystem.Enabled || CorpsSystem.Of(realm).Count == 0) return;
        bool owed = CorpsSystem.Unpaid(realm);
        Add("pay", owed ? "owed" : "paid", owed ? F("audience_f_unpaid", Math.Max(1, realm.GetOrCreate().corps_unpaid_months)) : LM.Get("audience_f_paid"), Plain(realm.GetKingdomName()));
    }

    private void Abroad(AudienceGuest guest)
    {
        string name = Plain(guest.From.GetKingdomName());
        int opinion = DiplomacyLedger.Opinion(guest.From, guest.Host);
        Add("ties", opinion >= 20 ? "warm" : opinion > -20 ? "cool" : "cold", F("audience_f_ties", opinion), name, true);
        double ratio = WarSituation.SideWarriors(guest.From) / Math.Max(1d, WarSituation.SideWarriors(guest.Host));
        Add("might", ratio >= 1.25d ? "strong" : ratio > 0.8d ? "even" : "weak", F("audience_f_might", WarSituation.SideWarriors(guest.From)), name, true);
    }

    // ───────── 人 ─────────
    // 这人手里的兵：统领的军；一国之君算全国的
    public static (float strength, float full, Kingdom realm) ArmyOf(PersonView person)
    {
        Kingdom realm = person.Kingdom;
        if (!CorpsSystem.Enabled || realm?.data == null) return (0f, 0f, null);
        if (person.IsKing)
        {
            List<CorpsData> all = CorpsSystem.Of(realm);
            return (all.Sum(Real), all.Sum(corps => corps.full), realm);
        }
        CorpsData own = CorpsSystem.CorpsOf(person);
        return own == null ? (0f, 0f, null) : (Real(own), own.full, World.world.kingdoms.get(own.kingdom_id) ?? realm);
    }

    private static float Real(CorpsData corps) => corps.strength * PalaceArmySystem.RealShare(corps);

    // 全国(帝国连同各成员)有多少兵
    public static float AllArmy(Kingdom host) => (host.IsEmpire() ? host.GetEmpire().kingdoms_list : new List<Kingdom> { host })
        .Where(realm => realm?.data != null && !realm.isRekt()).Sum(realm => CorpsSystem.Of(realm).Sum(Real));

    public static int CrimesOf(PersonView person) =>
        EmpireLawSystem.Enabled && person.Kingdom is { } realm && EmpireLawSystem.RealmKingdom(realm) != null ? EmpireLawSystem.PendingCrimes(person).Count : 0;

    // 犯的是什么罪：列出罪名，同一种只列一回，多了后头记个"等几件"
    public static string CrimeNames(PersonView person)
    {
        List<string> names = EmpireLawSystem.PendingCrimes(person).Select(record => EmpireLawSystem.LocalizeCrimeName(((LawType)record.law_type).ToString())).ToList(),
            listed = names.Distinct().Take(Rules.crimes_most).ToList();
        string text = string.Join(LM.Get("audience_comma"), listed);
        return names.Distinct().Count() > listed.Count ? F("audience_crimes_more", text, names.Count) : text;
    }

    private void Person(PersonView person, AudienceGuest guest, bool mine)
    {
        string name = person.Name;
        (float strength, float full, Kingdom realm) = ArmyOf(person);
        if (full > 0f && !guest.Envoy)
        {
            Add("army", Pick(new[] { "full", "thin", "hollow" }, strength / full, Rules.army_marks, true), F("audience_f_army", Math.Round(full), Math.Round(strength)), name, mine);
            float share = strength / Math.Max(1f, AllArmy(guest.Host));
            if (!guest.Heaven) Add("power", share >= Rules.power_mark ? "heavy" : "common", F("audience_f_power", Math.Round(share * 100f)), name, mine);
            Pay(realm);
        }
        if (guest.Envoy) return;
        Add("wealth", Pick(new[] { "rich", "middling", "poor" }, person.Money, Rules.wealth_marks, true), F("audience_f_wealth", person.Money), name, mine);
        int crimes = CrimesOf(person);
        if (EmpireLawSystem.Enabled && !guest.Heaven) Add("crime", crimes > 0 ? "guilty" : "none", crimes > 0 ? F("audience_f_crime", CrimeNames(person)) : LM.Get("audience_f_no_crime"), name, mine);
        if (!mine || person.Identity is not { } self) return;
        foreach (PersonalTie tie in (self.ties ?? new List<PersonalTie>()).Where(tie => tie is { kind: PersonalTieSystem.Rival or PersonalTieSystem.Patron }).Take(3))
        {
            if (SpecificClanManager.getPerson(tie.other) is not { is_alive: true } met) continue;
            bool rival = tie.kind == PersonalTieSystem.Rival;
            int years = tie.since < 0d ? 0 : (int)((World.world.getCurWorldTime() - tie.since) / 60d);
            Add(rival ? "rival" : "patron", "have", rival ? F("audience_f_rival", met.name, years) : F("audience_f_patron", met.name), name, true);
        }
        if (!string.IsNullOrEmpty(self.ambition) && !self.ambition_done) Add("ambition", "have", F("audience_f_ambition", LM.Get("ambition_" + self.ambition)), name, true);
    }

    // 牵涉之人：话里点了名的在前，再是仇家、座主，再是当权的、兵最多的
    private void FindNamed(AudienceGuest guest, string ask, PersonView other)
    {
        if (guest.Envoy) return;
        var seen = new HashSet<long> { guest.Who.Identity.id, other.Identity?.id ?? -1L, guest.Host.RulerPerson().Identity?.id ?? -1L };
        void Take(PersonView person)
        {
            if (Named.Count < Rules.named_most && person is { Alive: true, Identity: not null } && seen.Add(person.Identity.id)) Named.Add(person);
        }
        List<PersonView> people = AudienceRoster.People(guest.Host);
        foreach (PersonView person in people.Where(person => person.Name.Length > 1 && ask.Contains(person.Name))) Take(person);
        foreach (PersonalTie tie in (guest.Who.Identity.ties ?? new List<PersonalTie>()).Where(tie => tie != null).OrderByDescending(tie => tie.kind).Take(2))
            if (SpecificClanManager.getPerson(tie.other) is { } met) Take(PersonView.Of(met));
        if (guest.Host.IsEmpire()) Take(CourtSystem.MinisterPerson(guest.Host.GetEmpire()));
        Take(people.OrderByDescending(person => ArmyOf(person).strength).FirstOrDefault());
    }

    private static IEnumerable<string> Neighbours(Kingdom self)
    {
        double own = Math.Max(1d, WarSituation.Power(self));
        return AiRulerBrief.Targets(self, Rules.world_most).Select(other => Rules.Say("realm", Plain(other.GetKingdomFullName()), other.id, AiRulerBrief.Where(self, other),
            Rules.Say(AiRulerActs.WarBetween(self, other) != null ? "near_war" : self.hasAlliance() && self.getAlliance().kingdoms_list.Contains(other) ? "near_ally" : "near_calm"),
            (WarSituation.Power(other) / own).ToString("0.0", CultureInfo.InvariantCulture), DiplomacyLedger.Opinion(other, self)));
    }

    // ───────── 写成一段 ─────────
    public string Text(AudienceGuest guest, string question, PersonView other, string heard, bool pressed, List<AudienceOption> options = null)
    {
        var text = new StringBuilder();
        void Section(string key, IEnumerable<string> lines)
        {
            string body = string.Join("\n", lines.Where(line => !string.IsNullOrWhiteSpace(line)));
            if (body.Length > 0) text.Append(AiRulerRules.Of(Rules.heads, key)).Append('\n').Append(body).Append("\n\n");
        }
        string Scene(string key, params object[] args) => string.Format(AiRulerRules.Of(Rules.scenes, key), args);
        PersonView who = guest.Who, ruler = guest.Host.RulerPerson();
        string host = Plain(guest.Host.GetKingdomFullName()), lord = ruler.Alive ? ruler.Name : "—", era = AiRulerBrief.YearText(guest.Host);
        Section("scene", new[]
        {
            guest.Envoy ? Scene("envoy", host, lord, era, Plain(guest.From.GetKingdomFullName()), AiRulerRules.Of(Rules.purposes, guest.Purpose))
                : guest.Heaven ? Scene("heaven", host, lord, era) : other.Alive ? Scene("face", host, lord, era, other.Name) : Scene("court", host, lord, era),
            string.IsNullOrEmpty(heard) ? "" : Scene("heard", host, lord, era, other.Name, heard), pressed ? Scene("pressed") : "",
            EmpireLawSystem.IsImprisoned(who.Identity) ? Scene("jailed") : "", guest.Envoy && AudienceActs.Feasted(guest) ? Scene("feast") : ""
        });
        FixedFaction faction = guest.Faction;
        float favor = faction == null ? 50f : CourtSystem.FactionState(guest.Host.GetEmpire(), faction).favor;
        string traits = string.Join(LM.Get("list_separator"), who.Traits().Where(trait => LM.Has("trait_" + trait)).Take(6).Select(trait => LM.Get("trait_" + trait))),
            candour = who.HasTrait("honest") ? "open" : who.HasTrait("deceitful") ? "sly" : favor < 25f ? "cold" : "plain", clan = who.Identity._specificClan?.GetDisplayName();
        Section("self", new[]
        {
            Rules.Say("self", who.Name, Plain(guest.Post), who.Age, AiRulerRules.Of(Rules.candour, candour)), traits.Length > 0 ? Rules.Say("traits", traits) : "",
            string.IsNullOrEmpty(clan) ? "" : Rules.Say("clan", Plain(clan)), faction == null ? "" : Rules.Say("faction", Plain(faction.Name), Math.Round(favor)),
            guest.Heaven && AiRulerBook.Of(guest.Host) is { active: true } seat ? Rules.Say("faith", seat.faith) : ""
        });
        Section("facts", List.Select(Rules.FactLine));
        Section("history", AiRulerWar.History(guest.Host, guest.From, includeLive: true));
        // 上天问君主：四邻的远近、强弱、交情，好谈开战结盟
        if (guest.Heaven) Section("world", Neighbours(guest.Host));
        if (options != null) Section("terms", AudienceParley.Lines(guest, options));
        Section("people", Named.Concat(other.Alive ? new[] { other } : Enumerable.Empty<PersonView>())
            .Select(person => Rules.Say("person", "P" + person.Identity.id, person.Name, Plain(AudienceGuest.PostOf(person)))));
        List<AudienceTurn> turns = AudienceBook.Of(who.Identity.id)?.turns ?? new List<AudienceTurn>();
        Section("past", turns.Skip(Math.Max(0, turns.Count - Rules.brief_turns)).Select(turn => Rules.Say("past", turn.era, turn.ask, turn.say)));
        Section("ask", new[] { question });
        return text.ToString().Trim();
    }
}
#endif
