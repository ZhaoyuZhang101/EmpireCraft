#if !EC_SERVER
using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 眼下可以问他的一件事：图标、名册上那一行、问出口的话
public sealed class AudienceTopic
{
    public string Icon = "", Line = "", Ask = "";
    // 越大越急，过了 Pressing 才算"有事可问"；Tone 同 AudienceDeed
    public int Weight, Tone;
    public const int Pressing = 40;
}

public sealed class AudienceEntry
{
    public AudienceGuest Guest;
    public string Group = "";
    public List<AudienceTopic> Topics = new();
    public int Weight => Topics.Count == 0 ? 0 : Topics[0].Weight;
}

// 可召之人：朝臣、将帅、宗室、城主、来使，有事可问的排在前头
public static class AudienceRoster
{
    public static readonly string[] Groups = { "court", "general", "royal", "city", "envoy" };
    private static AudienceRules Rules => AudienceBook.Rules;

    private static string F(string key, params object[] args) => string.Format(LM.Get(key), args);

    // 本朝说得上话的人(君主除外)；话里点名、找牵涉的人也在这里头找
    public static List<PersonView> People(Kingdom host) => Grouped(host).Select(pair => pair.person).ToList();

    private static List<(PersonView person, string group)> Grouped(Kingdom host)
    {
        var found = new List<(PersonView, string)>();
        var seen = new HashSet<long> { host.RulerPerson().Identity?.id ?? -1L };
        void Take(PersonView person, string group)
        {
            if (person is { Alive: true, Identity: not null, Adult: true } && seen.Add(person.Identity.id)) found.Add((person, group));
        }
        Empire empire = host.IsEmpire() ? host.GetEmpire() : null;
        List<Kingdom> realms = (empire != null ? empire.kingdoms_list : new List<Kingdom> { host }).Where(realm => realm?.data != null && !realm.isRekt()).ToList();
        if (CorpsSystem.Enabled)
            foreach (Kingdom realm in realms)
                foreach (CorpsData corps in CorpsSystem.Of(realm).OrderByDescending(corps => corps.strength)) Take(CorpsSystem.GeneralView(corps), "general");
        foreach (Kingdom realm in realms.Where(realm => realm != host)) Take(realm.RulerPerson(), "royal");
        Take(host.GetHeirPerson(), "royal");
        foreach (City city in host.cities)
            if (city?.data != null && !city.isRekt()) Take(city.LeaderPerson(), "city");
        SpecificClan house = host.RulerPerson().Identity?._specificClan;
        foreach (PersonView person in empire != null ? CliqueSystem.Courtiers(empire) : CourtSystem.CoreOfficeHolders(host))
            Take(person, house != null && !person.InOffice && person.Identity?._specificClan == house ? "royal" : "court");
        return found;
    }

    public static List<AudienceEntry> Of(Kingdom host)
    {
        float army = CorpsSystem.Enabled ? AudienceFacts.AllArmy(host) : 0f;
        List<AudienceEntry> entries = Grouped(host).Select(pair =>
        {
            var guest = new AudienceGuest { Who = pair.person, Host = host };
            return new AudienceEntry { Guest = guest, Group = pair.group, Topics = Topics(guest, army) };
        }).ToList();
        entries.AddRange(Envoys(host).Select(guest => new AudienceEntry { Guest = guest, Group = "envoy", Topics = Topics(guest, army) }));
        return entries.OrderByDescending(entry => entry.Weight).ThenByDescending(entry => entry.Guest.Who.Renown).ToList();
    }

    // ───────── 有什么可问 ─────────
    // army 是全国的兵额，一次列许多人时先算好；小于 0 现算
    public static List<AudienceTopic> Topics(AudienceGuest guest, float army = -1f)
    {
        var topics = new List<AudienceTopic>();
        void Add(string key, string icon, int weight, int tone, params object[] args) => topics.Add(new AudienceTopic
        {
            Icon = icon, Weight = weight, Tone = tone, Line = F("audience_t_" + key, args), Ask = F("audience_q_" + key, args)
        });
        if (guest.Envoy)
        {
            string name = guest.From.GetKingdomName();
            if (AudienceBook.ConsultOf(guest.Host, guest.From) is { } consult)
                topics.Add(new AudienceTopic
                {
                    Icon = "envoy", Weight = consult.state == AudienceConsult.Waiting ? 50 : 100, Tone = consult.state == AudienceConsult.No ? -1 : 1, Line = AudienceConsults.Line(consult), Ask = F("audience_q_consult", consult.what)
                });
            Add("envoy_" + guest.Purpose, guest.Purpose switch { "peace" => "whiteflag", "aid" => "cash_coins", "access" => "road_connect", _ => "envoy" }, 100, 1,
                AudienceActs.AidCost(guest.Host, guest.From));
            if (guest.From.hasEnemies()) Add("envoy_war", "swords", 30, 0, name);
            Add("envoy_home", "wheat", 20, 0, name);
            Add("envoy_army", "military", 10, 0, name);
            return topics;
        }
        PersonView who = guest.Who;
        if (guest.Scribe)
        {
            Add("own_worry", "brush", 30, 0);
            Add("own_heir", "crown", 20, 0);
            Add("own_trust", "people", 10, 0);
            return topics;
        }
        PersonalClanIdentity self = who.Identity;
        (float strength, float full, Kingdom realm) = AudienceFacts.ArmyOf(who);
        if (full > 0f)
        {
            if (CorpsSystem.Unpaid(realm)) Add("unpaid", "cash_coins", 90, -1);
            if (army < 0f) army = AudienceFacts.AllArmy(guest.Host);
            if (army > 0f && strength / army >= Rules.power_mark) Add("power", "helmet", 80, -1);
            if (strength / full < Mark(Rules.army_marks, 1, 0.5f)) Add("hollow", "helmet", 70, -1);
        }
        int crimes = AudienceFacts.CrimesOf(who);
        if (crimes > 0) Add("crime", "sentencing", 85, -1, AudienceFacts.CrimeNames(who));
        if (!self.ambition_done && self.ambition == AmbitionSystem.Throne) Add("throne", "sword", 75, -1);
        City city = CityLeaders.CityOf(who);
        if (city?.data != null && !city.isRekt())
        {
            if (FamineUnrestSystem.InFamine(city)) Add("famine", "wheat", 65, -1, city.GetCityName());
            if (city.GetCorruptionRate() >= Mark(Rules.corrupt_marks, 1, 0.3f)) Add("corrupt", "money_bag", 55, -1, city.GetCityName());
        }
        PersonalClanIdentity foe = (self.ties ?? new List<PersonalTie>()).Where(tie => tie is { kind: PersonalTieSystem.Rival })
            .Select(tie => SpecificClanManager.getPerson(tie.other)).FirstOrDefault(person => person is { is_alive: true });
        if (foe != null) Add("rival", "swords", 60, 0, foe.name);
        if (who.Money >= Mark(Rules.wealth_marks, 0, 400f)) Add("wealth", "money_bag", 50, -1);
        // 谁都能问的几句
        if (guest.Faction != null) Add("faction", "party_affairs", 8, 0, guest.Faction.Name);
        Add("treasury", "cash_coins", 6, 0);
        Add("people", "people", 4, 0);
        Add("talent", "hands", 2, 0);
        return topics.OrderByDescending(topic => topic.Weight).ToList();
    }

    private static float Mark(List<float> marks, int at, float fallback) => marks.Count > at ? marks[at] : fallback;

    // ───────── 来使 ─────────
    // 眼下哪几国有事要遣使来：照两国的情形定，不另记
    private static List<AudienceGuest> Envoys(Kingdom host)
    {
        var guests = new List<AudienceGuest>();
        // 回国请示的先列：等着回话，或回话到了
        foreach (AudienceConsult consult in AudienceBook.Consults.Where(consult => consult.host == host.id))
            if (World.world.kingdoms.get(consult.from) is { data: not null } asker && !asker.isRekt() && SpecificClanManager.getPerson(consult.person) is { is_alive: true } person)
                guests.Add(new AudienceGuest { Who = PersonView.Of(person), Host = host, From = asker, Purpose = consult.purpose });
        foreach (Kingdom from in AiRulerBrief.Targets(host))
        {
            if (guests.Count >= Rules.envoys_most) break;
            if (guests.Exists(guest => guest.From == from) || AudienceBook.SentHome(host, from) || PurposeOf(host, from) is not { } purpose) continue;
            PersonView envoy = EnvoyOf(from);
            if (envoy.Alive) guests.Add(new AudienceGuest { Who = envoy, Host = host, From = from, Purpose = purpose });
        }
        return guests;
    }

    // 一国派谁出使：在任的官里最会说话的
    public static PersonView EnvoyOf(Kingdom from) => CourtSystem.CoreOfficeHolders(from).Where(person => person is { Identity: not null, Adult: true, IsKing: false })
        .OrderByDescending(person => person.Stat("diplomacy")).ThenBy(person => person.Identity.id).FirstOrDefault();

    private static string PurposeOf(Kingdom host, Kingdom from)
    {
        War war = AiRulerActs.WarBetween(host, from);
        if (war != null) return PeaceTable.Usable(war) && WarPeaceRules.MayNegotiate(war) ? "peace" : null;
        if (host.isInWarWith(from)) return null;
        // 近年背过约的，要更亲近的国才肯来谈
        int opinion = DiplomacyLedger.Opinion(from, host) - (AudiencePacts.Faithless(host) ? Rules.wary_opinion : 0), aid = AudienceActs.AidCost(host, from);
        if (opinion >= 0 && from.GetMoney() < aid && host.GetMoney() > aid * 3) return "aid";
        if (opinion >= Rules.ally_opinion && Blocked("ally", host, from) == null) return "ally";
        if (opinion >= Rules.pact_opinion && Blocked("pact", host, from) == null) return "pact";
        return opinion >= Rules.access_opinion && from.hasEnemies() && Blocked("access", host, from) == null ? "access" : null;
    }

    // 这件事眼下办不成的缘由
    private static string Blocked(string purpose, Kingdom host, Kingdom from) => AudienceParley.CoreWhy(purpose, host, from);
}
#endif
