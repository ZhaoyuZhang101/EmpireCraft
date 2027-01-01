using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 史官的旁证(用户 2026-12-24 "给 ai 的信息也要更多，这样子写出来的史记才全")：在位记事、生平以外的背景——
// 国的来历、政体、旗号、城数消长、在天下的位次、同时的诸国、邦交名分、同时天下大事、名臣名将；人的亲属、恩怨、所历君主。
// 都取已有的记录(国史条目、列国账、编年、族谱)，没记的不补。条数在 Scribe.json 的 context_*
public static class ScribeContext
{
    private static ScribeRules Rules => ScribeArchive.Rules;
    private static double Now => World.world.getCurWorldTime();

    // reign 为空 = 整个一国(通史、总论)
    public static void Realm(ScribeSource source, NationAnnals annals, AnnalsReign reign)
    {
        double from = reign == null ? annals.TimeAt(0f) : annals.TimeAt(reign.From), to = reign == null || reign.Current ? annals.Fallen is { fallen_at: >= 0d } fallen ? fallen.fallen_at : Now : annals.TimeAt(reign.To);
        bool present = annals.Fallen == null && (reign == null || reign.Current);
        Try(() => Nature(source, annals, reign == null, present));
        HashSet<int> own = OwnRealms(annals);
        if (reign == null) Try(() => Origin(source, own, annals));
        Try(() => Flags(source, annals, reign));
        Try(() => Curve(source, annals, reign));
        if (present) Try(() => Rank(source, annals));
        Try(() => Peers(source, own, from, to, annals));
        Try(() => Ties(source, own, from, to, annals));
        Try(() => Campaigns(source, annals, own, from, to));
        Try(() => Talents(source, annals, from, to));
        IEnumerable<AnnalsReign> told = reign == null ? annals.Reigns : new[] { reign };
        Try(() => Meanwhile(source, annals, new HashSet<string>(told.SelectMany(item => item.Events).Select(item => item.Text)), from, to));
        if (reign?.Identity != null) Try(() => Kin(source, reign.Identity));
    }

    public static void Life(ScribeSource source, PersonalClanIdentity person)
    {
        Try(() => Kin(source, person));
        // 只认领军时记下的族谱身份。即便转仕或故国消亡，仍可查本人带过的军。
        Try(() =>
        {
            if (person.id <= 0) return;
            var led = from war in WarCampaigns.All
                      from battle in war.battles
                      where battle.corps?.Any(c => c?.general_identity == person.id) == true
                      select (war, battle);
            foreach (var item in led.OrderByDescending(x => x.battle.last).Take(Rules.context_wars).Reverse())
                Say(source, "scribe_ctx_war_service", WarAnnals.Service(item.war, item.battle, person.id));
        });
        Try(() =>
        {
            NationAnnals annals = RealmOf(person);
            if (annals == null) return;
            List<AnnalsReign> lords = person.birth_time < 0d ? annals.Reigns.Where(reign => reign.Current).ToList()
                : annals.Reigns.Where(reign => annals.TimeAt(reign.To) > person.birth_time + 15d * Year && (person.is_alive || annals.TimeAt(reign.From) < person.birth_time + person.age * Year)).ToList();
            foreach (AnnalsReign lord in lords.Where(lord => lord.Identity?.id != person.id).Take(8))
                Say(source, "scribe_ctx_lords", Join(annals.Name, $"{lord.Title} {lord.Name}".Trim(), lord.Era, string.Format(LM.Get("annals_years"), lord.Years)));
            if (person.birth_time < 0d) return;
            double from = person.birth_time + 15d * Year, to = person.is_alive ? Now : person.birth_time + person.age * Year;
            HashSet<int> own = OwnRealms(annals);
            Ties(source, own, from, to, annals);
            // 他活着的年月里本国的大事：生平里已有的不重复
            var known = new HashSet<string>(source.Facts);
            List<AnnalsEvent> events = lords.SelectMany(lord => lord.Events).Where(item => item.Time >= from && item.Time <= to && item.Text.Length > 0 && !known.Any(fact => fact.Contains(item.Text))).ToList();
            List<int> weights = Rules.Weigh(events.Select(item => new ScribeFact { Kind = item.Kind, Text = item.Text, Cities = item.Gained.Count + item.Lost.Count }).ToList());
            foreach (int i in ScribeRules.Pick(weights, Rules.context_events)) Say(source, "scribe_ctx_realm", $"[{events[i].Era}] {events[i].Text}");
        });
    }

    private static double Year => WorldPace.MonthSeconds * 12d;

    private static NationAnnals RealmOf(PersonalClanIdentity person)
    {
        Kingdom realm = PersonView.Of(person).Kingdom;
        if (realm != null) return NationAnnals.Of(realm.GetEmpire() is { } empire && !empire.isRekt() ? empire.CoreKingdom ?? realm : realm);
        TalentRecord talent = person.actor_id > 0 ? FamousTalentSystem.OfActorId(person.actor_id) : null;
        if (talent == null) return null;
        if (talent.empire_id >= 0L)
        {
            if (ModClass.EMPIRE_MANAGER?.get(talent.empire_id) is { data: not null } living) return NationAnnals.Of(living);
            return NationAnnals.Of(FallenEmpireRecords.Records?.FirstOrDefault(record => record != null && record.id == talent.empire_id));
        }
        return talent.kingdom_id > 0L ? NationAnnals.Of(World.world.kingdoms.get(talent.kingdom_id)) : null;
    }

    // 旁证的年份照正文史料的写法(天宝 9年)：正文用年号，这里写世界纪年就对不上。拿离得最近的一条本国记事推；推不出的写世界纪年
    private static readonly Regex Dated = new(@"^(\D*[^\d\s]\D*?)(\d+)(\s*[^\d\s]*)");

    internal static string YearAt(NationAnnals annals, double time)
    {
        AnnalsReign reign = annals.Reigns.FirstOrDefault(item => time >= annals.TimeAt(item.From) - 1d && time <= annals.TimeAt(item.To) + 1d)
            // 亡国时末一位的在位年数会记短：还在本朝以内的，算最近即位的那一位
            ?? (annals.Fallen is { fallen_at: >= 0d } fallen && time <= fallen.fallen_at + Year ? annals.Reigns.LastOrDefault(item => time >= annals.TimeAt(item.From) - 1d) : null);
        Match near = null;
        double gap = double.MaxValue, at = 0d;
        foreach (AnnalsEvent item in reign?.Events ?? new List<AnnalsEvent>())
        {
            if (item.Time <= 0d || Math.Abs(item.Time - time) >= gap) continue;
            Match match = Dated.Match(item.Era ?? "");
            if (!match.Success) continue;
            near = match;
            at = item.Time;
            gap = Math.Abs(at - time);
        }
        int year = near == null ? 0 : int.Parse(near.Groups[2].Value) + (int)Math.Floor(time / Year) - (int)Math.Floor(at / Year);
        return year < 1 ? HistoryDateFormatter.GetYear(time) : near.Groups[1].Value + year + near.Groups[3].Value;
    }

    // ───────── 国 ─────────
    // 民族、政体、都城、宗教、前朝后继：照国史条目的信息框
    private static readonly string[] Lasting = { "people", "founded", "founder", "predecessor", "successor" }, Present = { "regime", "government", "capital", "religion" };

    private static void Nature(ScribeSource source, NationAnnals annals, bool whole, bool present)
    {
        Empire empire = annals.EmpireId >= 0L ? ModClass.EMPIRE_MANAGER?.get(annals.EmpireId) : null;
        NationArticle article = annals.Fallen != null ? NationWiki.For(annals.Fallen) : empire != null ? NationWiki.For(empire) : NationWiki.For(annals.Kingdom);
        if (article == null) return;
        var wanted = new HashSet<string>((whole ? Lasting : Array.Empty<string>()).Concat(present || annals.Fallen != null && whole ? Present : Array.Empty<string>()).Select(key => LM.Get("nation_wiki_fact_" + key)));
        foreach ((string label, string value) in article.Facts)
            if (wanted.Contains(label)) Line(source, label, value);
    }

    internal static HashSet<int> OwnRealms(NationAnnals annals)
    {
        long realm = annals.Kingdom?.data != null ? annals.Kingdom.getID() : -1L;
        return new HashSet<int>(RealmLedger.Realms.Where(entry => annals.EmpireId >= 0L ? entry.empires?.Contains(annals.EmpireId) == true : realm > 0L && entry.realm == realm).Select(entry => entry.n));
    }

    private static void Origin(ScribeSource source, HashSet<int> own, NationAnnals annals)
    {
        foreach (RealmEntry entry in RealmLedger.Realms.Where(entry => own.Contains(entry.n) && (!string.IsNullOrEmpty(entry.cause) || entry.mother > 0)).OrderBy(entry => entry.from).Take(6))
            Say(source, "scribe_ctx_origin", Join(YearAt(annals, entry.from), entry.name, string.IsNullOrEmpty(entry.cause) ? "" : LM.Get("realm_cause_" + entry.cause),
                RealmLedger.Get(entry.mother) is { } mother ? string.Format(LM.Get("scribe_ctx_from"), mother.name) : "", entry.founder_name));
    }

    private static void Flags(ScribeSource source, NationAnnals annals, AnnalsReign reign)
    {
        foreach (FlagEntry flag in (reign == null ? annals.Reigns : new List<AnnalsReign> { reign }).Select(item => item.Flag).Where(flag => flag != null).Distinct().Take(6))
            Say(source, "scribe_ctx_flag", KingdomFlagSystem.Describe(flag));
    }

    private static void Curve(ScribeSource source, NationAnnals annals, AnnalsReign reign)
    {
        float start = reign?.From ?? 0f, end = reign?.To ?? float.MaxValue;
        List<(float at, int cities)> points = annals.Cities.Where(point => point.at >= start - 0.01f && point.at <= end + 0.01f).ToList();
        // 城数没变的不重复写
        points = points.Where((point, i) => i == 0 || point.cities != points[i - 1].cities).ToList();
        if (points.Count < 2) return;
        Say(source, "scribe_ctx_curve", Join(ScribeRules.Thin(points, 12).Select(point => string.Format(LM.Get("scribe_ctx_curve_n"), (int)(point.at - start) + 1, point.cities)).ToArray()));
    }

    // 眼下在诸国里排第几、最大的几国
    private static void Rank(ScribeSource source, NationAnnals annals)
    {
        Kingdom core = annals.Kingdom;
        List<(string name, int cities, bool own)> realms = Standing(annals.EmpireId, core);
        int at = realms.FindIndex(realm => realm.own), all = realms.Sum(realm => realm.cities);
        if (at < 0 || all <= 0) return;
        Say(source, "scribe_ctx_rank", string.Format(LM.Get("scribe_ctx_rank_n"), realms[at].cities, at + 1, (int)Math.Round(100d * realms[at].cities / all)));
        foreach ((string name, int cities, bool own) in realms.Where(realm => !realm.own).Take(Rules.context_realms)) Say(source, "scribe_ctx_today", $"{name} {LM.Get("annals_cities")} {cities}");
    }

    private static List<(string name, int cities, bool own)> Standing(long empireId, Kingdom core)
    {
        var realms = new List<(string name, int cities, bool own)>();
        foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            if (empire?.data != null && !empire.isRekt() && !empire.IsArchived()) realms.Add((empire.GetEmpireFullName(), empire.cities_list.Count, empire.data.id == empireId));
        foreach (Kingdom kingdom in World.world.kingdoms)
            if (kingdom?.data != null && !kingdom.isRekt() && kingdom.isCiv() && (kingdom.GetEmpire() == null || empireId < 0L && kingdom == core))
                realms.Add((kingdom.GetKingdomFullName(), kingdom.countCities(), empireId < 0L && kingdom == core));
        return realms.OrderByDescending(realm => realm.cities).ToList();
    }

    // 那些年里并立的别国：大的在前，注明起讫与下场
    private static void Peers(ScribeSource source, HashSet<int> own, double from, double to, NationAnnals annals)
    {
        // 别人治下的行省、郡县不算一国；一直到末了都没出来的才剔
        var inner = new HashSet<int>(RealmLedger.Ties.Where(tie => tie.kind == RealmLedgerRules.Member && tie.from <= to && (tie.to < 0d || tie.to >= to)).Select(tie => tie.b));
        // 开局就在的不写立国
        double dawn = RealmLedger.Realms.Select(entry => entry.from).DefaultIfEmpty(0d).Min() + Year;
        foreach (RealmEntry entry in RealmLedger.Realms.Where(entry => !own.Contains(entry.n) && !inner.Contains(entry.n) && entry.from <= to && (entry.to < 0d || entry.to >= from) && !string.IsNullOrWhiteSpace(entry.name))
                     .OrderByDescending(entry => entry.peak).ThenBy(entry => entry.from).Take(Rules.context_realms).OrderBy(entry => entry.from))
        {
            string ender = entry.ender > 0 ? RealmLedger.Get(entry.ender)?.name : entry.ender_name;
            string end = entry.to < 0d || entry.to > to ? "" : YearAt(annals, entry.to) + " " + (string.IsNullOrEmpty(entry.end) || !LM.Has("realm_end_" + entry.end) ? LM.Get("realm_end_vanished")
                : string.Format(LM.Get("realm_end_" + entry.end), string.IsNullOrWhiteSpace(ender) ? "—" : ender));
            Say(source, "scribe_ctx_peers", Join(entry.name, entry.from >= from && entry.from > dawn ? YearAt(annals, entry.from) + " " + LM.Get("realm_cause_founded") : "", entry.peak > 0 ? string.Format(LM.Get("scribe_ctx_peak"), entry.peak) : "", end));
        }
    }

    // 与别国的名分与交战。上家在前(甲为宗主，乙称臣)
    private static void Ties(ScribeSource source, HashSet<int> own, double from, double to, NationAnnals annals)
    {
        double Weight(RealmTie tie) => (Math.Min(tie.to < 0d ? to : tie.to, to) - Math.Max(tie.from, from)) * (tie.kind == RealmLedgerRules.War ? 0.5d : 1d);
        foreach (RealmTie tie in RealmLedger.Ties.Where(tie => own.Contains(tie.a) != own.Contains(tie.b) && (tie.kind != RealmLedgerRules.Member || own.Contains(tie.b)) && tie.from <= to && (tie.to < 0d || tie.to >= from)).OrderByDescending(Weight)
                     .Take(Rules.context_realms + 4).OrderBy(tie => tie.from))
        {
            RealmEntry upper = RealmLedger.Get(tie.a), lower = RealmLedger.Get(tie.b);
            if (upper == null || lower == null || !LM.Has("realm_tie_" + tie.kind)) continue;
            string years = YearAt(annals, tie.from) + "—" + (tie.to < 0d || tie.to > to ? "" : YearAt(annals, tie.to));
            string text = tie.kind == RealmLedgerRules.War ? string.Format(LM.Get("scribe_ctx_war"), upper.name, lower.name) : string.Format(LM.Get("scribe_ctx_under"), lower.name, upper.name, LM.Get("realm_tie_" + tie.kind));
            Say(source, "scribe_ctx_ties", Join(years, text));
        }
    }

    private static void Campaigns(ScribeSource source, NationAnnals annals, HashSet<int> own, double from, double to)
    {
        var realms = new HashSet<long>(RealmLedger.Realms.Where(entry => own.Contains(entry.n) && entry.realm > 0 &&
            entry.from <= to && (entry.to < 0d || entry.to >= from)).Select(entry => entry.realm));
        if (annals.Kingdom?.data != null) realms.Add(annals.Kingdom.getID());
        var wars = WarCampaigns.All.Where(w => w.start <= to && (w.end < 0d || w.end >= from) &&
            (realms.Contains(w.attacker) || realms.Contains(w.defender)));
        foreach (CampaignWar war in wars.OrderByDescending(w => w.battles.Count(b => b.start <= to && b.last >= from))
                     .ThenByDescending(w => w.start).Take(Rules.context_wars).OrderBy(w => w.start))
            Say(source, "scribe_ctx_wars", WarAnnals.Summary(war, from, to));
    }

    private static void Talents(ScribeSource source, NationAnnals annals, double from, double to)
    {
        long realm = annals.Kingdom?.data != null ? annals.Kingdom.getID() : -1L;
        foreach (TalentRecord talent in FamousTalentSystem.Alive().Concat(FamousTalentSystem.Fallen())
                     .Where(talent => talent != null && talent.founded_at >= from && talent.founded_at <= to && (annals.EmpireId >= 0L && talent.empire_id == annals.EmpireId || realm > 0L && talent.kingdom_id == realm))
                     .OrderByDescending(talent => talent.rank).ThenByDescending(talent => talent.fame).Take(Rules.context_talents).OrderBy(talent => talent.founded_at))
            Say(source, "scribe_ctx_talents", Join(talent.name, $"{FamousTalentSystem.RankName(talent.rank)} {FamousTalentSystem.KindName(talent.kind)} {FamousTalentSystem.TitleText(talent)}".Trim(), talent.post));
    }

    // 同时别国的大事：兴亡、君位在前，战事其次；本国记过的不重复
    private static void Meanwhile(ScribeSource source, NationAnnals annals, HashSet<string> known, double from, double to)
    {
        long realm = annals.Kingdom?.data != null ? annals.Kingdom.getID() : -1L;
        // 说到本国、本国君主的不算别国的事；设行省派主官是例行公事
        List<string> ours = annals.Reigns.Select(reign => Bare(reign.Name)).Append(Bare(annals.Name)).Where(name => name.Length > 1).Distinct().ToList();
        Regex routine = new("^" + Regex.Replace(Regex.Escape(LM.Get("empire_division_log")), @"\\\$\w+\\\$", ".*") + "$");
        List<ChronicleEntry> other = WorldChronicle.Entries.Where(entry => entry is { major: true } && entry.t >= from && entry.t <= to && entry.kingdom != realm && !string.IsNullOrWhiteSpace(entry.text) &&
                                                                             !known.Contains(TerminalIntel.Strip(entry.text).Trim()) && !routine.IsMatch(TerminalIntel.Strip(entry.text).Trim()) &&
                                                                             !ours.Any(Bare(entry.text).Contains)).ToList();
        var picked = new List<ChronicleEntry>();
        foreach (string kind in new[] { WorldChronicle.Realm, WorldChronicle.Throne, WorldChronicle.War })
        {
            int room = Rules.context_events - picked.Count;
            picked.AddRange(ScribeRules.Thin(other.Where(entry => entry.kind == kind).ToList(), kind == WorldChronicle.War ? room : (int)Math.Ceiling(room * 0.6d)));
        }
        foreach (ChronicleEntry entry in picked.OrderBy(entry => entry.t)) Say(source, "scribe_ctx_meanwhile", $"[{YearAt(annals, entry.t)}] {entry.text}");
    }

    private static string Bare(string text) => new(TerminalIntel.Strip(text ?? "").Where(character => !char.IsWhiteSpace(character)).ToArray());

    // ───────── 人 ─────────
    // 父母、妻妾、兄弟、子女各是什么身份；恩怨连年份
    private static void Kin(ScribeSource source, PersonalClanIdentity self)
    {
        var seen = new HashSet<long> { self.id };
        int left = Rules.context_kin;
        void Add(PersonalClanIdentity who, string relation)
        {
            if (left <= 0 || who == null || string.IsNullOrWhiteSpace(who.name) || !seen.Add(who.id)) return;
            left--;
            Say(source, "scribe_ctx_kin", Join(relation, who.name, who.prince_title, who.posthumous_name, who.fullOfficeName, who.kingdomName, LM.Get(who.is_alive ? "scribe_fact_alive" : "scribe_fact_dead")));
        }
        PersonalClanIdentity Find(long id) => id > 0 ? SpecificClanManager.getPerson(id) : null;
        Add(Find(self.father), LM.Get("lineage_rel_father"));
        Add(Find(self.mother), LM.Get("lineage_rel_mother"));
        Add(Find(self.lover.identity), LM.Get("annals_consort"));
        foreach ((long _, long id) in (self.concubines ?? new List<(long, long)>()).Take(4)) Add(Find(id), LM.Get("clan_rel_consort"));
        // 有封号、官职的先写
        IEnumerable<PersonalClanIdentity> Order(IEnumerable<PersonalClanIdentity> people) => people.Where(person => person != null)
            .OrderByDescending(person => !string.IsNullOrWhiteSpace(person.prince_title)).ThenByDescending(person => !string.IsNullOrWhiteSpace(person.fullOfficeName)).ThenBy(LineageTree.Birth);
        foreach (PersonalClanIdentity child in Order(SpecificClanManager.getChildren(self).Select(pair => pair.Item2)).Take(8)) Add(child, LineageTree.KinTerm(self, child));
        foreach (PersonalClanIdentity sibling in Order(SpecificClanManager.GetSiblingsWithRelation(self).Select(pair => pair.Item2)).Take(6)) Add(sibling, LineageKinship.Term(self, sibling));
        foreach (PersonalTie tie in self.ties ?? new List<PersonalTie>())
        {
            PersonalClanIdentity other = Find(tie?.other ?? -1L);
            if (other == null) continue;
            string kind = LM.Get(tie.kind == PersonalTieSystem.Patron ? "life_tie_patron" : tie.kind == PersonalTieSystem.Protege ? "life_tie_protege" : "life_tie_rival");
            Say(source, "scribe_ctx_grudge", Join(tie.since >= 0d ? HistoryDateFormatter.GetYear(tie.since) : "", kind, other.name, other.fullOfficeName, !string.IsNullOrEmpty(tie.cause) && LM.Has("tie_cause_" + tie.cause) ? LM.Get("tie_cause_" + tie.cause) : ""));
        }
    }

    // ───────── 记一条 ─────────
    private static string Join(params string[] parts) => string.Join("，", parts.Where(part => !string.IsNullOrWhiteSpace(part)).Select(part => part.Trim()));

    private static void Say(ScribeSource source, string label, string text) => Line(source, LM.Get(label), text);

    private static void Line(ScribeSource source, string label, string text)
    {
        text = TerminalIntel.Strip(text ?? "").Trim();
        if (text.Length > 0) source.Context.Add(label + "：" + text);
    }

    private static void Try(Action fill)
    {
        try
        {
            fill();
        }
        catch (Exception exception)
        {
            LogService.LogWarning("[EmpireCraft] 史官旁证: " + exception.Message);
        }
    }
}
