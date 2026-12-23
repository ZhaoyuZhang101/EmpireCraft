using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 史官的史料：把国史、个人生平里已记下的事排成一条条，交给写作接口。只取真实记录，没记的不补。
// 编号：一国 E<帝国>/K<王国>，一朝 <国>/p<族谱身份>@<起年>，通史 <国>/all，总论 <国>/sum，一人 P<族谱身份>，天下 W
public static class ScribeSources
{
    public static string KeyOf(NationAnnals annals)
    {
        if (annals == null) return "";
        if (annals.EmpireId >= 0L) return "E" + annals.EmpireId;
        return annals.Kingdom?.data == null ? "" : "K" + annals.Kingdom.getID();
    }

    // reign 为空 = 通史
    public static string KeyOf(NationAnnals annals, AnnalsReign reign) => reign == null ? KeyOf(annals) + "/all"
        : $"{KeyOf(annals)}/{(reign.Identity != null ? "p" + reign.Identity.id : "n" + reign.Name)}@{(int)Math.Round(reign.From)}";

    public static string SummaryKey(NationAnnals annals) => KeyOf(annals) + "/sum";

    public const string WorldKey = "W";

    public static string KeyOf(PersonalClanIdentity person) => "P" + person.id;

    // 国号单字的称"某书"，别的称"某某史"
    public static string BookTitle(NationAnnals annals)
    {
        AnnalsReign last = annals.Reigns.LastOrDefault();
        string dynasty = (last?.Record == null ? "" : last.Dynasty ?? "").TrimStart('\u0001').Trim();
        return dynasty.Length == 1 && dynasty[0] >= 0x2E80 ? string.Format(LM.Get("scribe_book_short"), dynasty) : string.Format(LM.Get("scribe_book_annals"), annals.Name);
    }

    public static string ChapterTitle(AnnalsReign reign) => reign == null ? LM.Get("scribe_whole")
        : string.Format(LM.Get("scribe_chapter_reign"), reign.Current ? reign.Name : reign.Title);

    public static string LifeTitle(PersonalClanIdentity person) => string.Format(LM.Get("scribe_book_life"), person.name);

    // ───────── 一国 ─────────
    public static ScribeSource Of(NationAnnals annals, AnnalsReign reign)
    {
        var source = new ScribeSource
        {
            Kind = reign == null ? "annals" : "reign", Key = KeyOf(annals, reign), Title = reign == null ? annals.Name : $"{annals.Name} {reign.Title} {reign.Name}"
        };
        if (reign != null) Fact(source, "scribe_fact_realm", annals.Name);
        else
        {
            Realm(source, annals);
            foreach (AnnalsReign ruler in annals.Reigns)
            {
                source.Facts.Add(Line(ruler));
                // 各朝按在位长短分史料，取最要紧的
                int share = Math.Max(3, (int)Math.Round(ScribeArchive.Rules.max_facts * 0.8d * ruler.Years / Math.Max(1, annals.Years)));
                source.Facts.AddRange(Chosen(ruler.Events, share, ruler.Name).Select(Line));
            }
            ScribeContext.Realm(source, annals, null);
            return source;
        }
        Fact(source, "scribe_fact_ruler", Line(reign));
        if (reign.Identity != null) Person(source, reign.Identity);
        int at = annals.Reigns.IndexOf(reign);
        if (at > 0) Fact(source, "scribe_fact_before", $"{annals.Reigns[at - 1].Title} {annals.Reigns[at - 1].Name}");
        if (at >= 0 && at + 1 < annals.Reigns.Count)
            Fact(source, "scribe_fact_after", $"{annals.Reigns[at + 1].Title} {annals.Reigns[at + 1].Name} {annals.Reigns[at + 1].Relation}");
        Fact(source, "scribe_fact_merits", Merits(reign));
        // 按事类归拢，每类之内按先后：好写成一事一段，不是逐月报账
        List<AnnalsEvent> chosen = Chosen(reign.Events, ScribeArchive.Rules.reign_facts, reign.Name);
        foreach (IGrouping<string, AnnalsEvent> group in chosen.GroupBy(item => item.Kind).OrderBy(group => Array.IndexOf(NationAnnals.Kinds, group.Key)))
        {
            source.Heads[source.Facts.Count] = group.Key;
            source.Facts.AddRange(group.Select(Line));
        }
        ScribeContext.Realm(source, annals, reign);
        return source;
    }

    // 最要紧的 most 件，仍按先后(见 ScribeRules.Weigh)
    private static List<AnnalsEvent> Chosen(IEnumerable<AnnalsEvent> events, int most, string hero = null)
    {
        List<AnnalsEvent> told = events.Where(Told).ToList();
        List<ScribeFact> facts = told.Select(item => new ScribeFact
        {
            Kind = item.Kind, Text = item.Text, Cities = item.Gained.Count + item.Lost.Count, Hero = !string.IsNullOrWhiteSpace(hero) && item.Text.Contains(hero)
        }).ToList();
        return ScribeRules.Pick(ScribeArchive.Rules.Weigh(facts), most).Select(i => told[i]).ToList();
    }

    private static string Merits(AnnalsReign reign) => string.Join("，", reign.Merits.Where(merit => merit.Points != 0).OrderByDescending(merit => Math.Abs(merit.Points)).Take(4)
        .Select(merit => LM.Get(MeritKey(merit)) + " " + merit.Points.ToString("+0;-0")));

    // 一国的总论(用户 2026-12-16 "还有帝国总结什么的")：各朝起落与功过在前，再取牵动大局的事
    public static ScribeSource Summary(NationAnnals annals)
    {
        var source = new ScribeSource { Kind = "summary", Key = SummaryKey(annals), Title = annals.Name };
        Realm(source, annals);
        int room = Math.Max(20, ScribeArchive.Rules.max_facts - 2 * annals.Reigns.Count);
        var picked = new HashSet<AnnalsEvent>(Chosen(annals.Reigns.SelectMany(reign => reign.Events), room));
        foreach (AnnalsReign reign in annals.Reigns)
        {
            source.Facts.Add(Line(reign));
            string merits = Merits(reign);
            if (merits.Length > 0) source.Facts.Add($"{LM.Get("scribe_fact_merits")}（{reign.Name}）：{merits}");
            source.Facts.AddRange(reign.Events.Where(picked.Contains).Select(Line));
        }
        ScribeContext.Realm(source, annals, null);
        return source;
    }

    // 功过一条的文字键，同国史页的秤
    public static string MeritKey(PosthumousMerit merit) =>
        "posthumous_merit_" + merit.Key + (merit.Points < 0 && merit.Key is "war" or "mandate" ? "_bad" : "");

    // 一国的基本：历年、君主数、极盛、亡于谁
    private static void Realm(ScribeSource source, NationAnnals annals)
    {
        Fact(source, "scribe_fact_realm", annals.Name);
        Fact(source, "scribe_fact_years", annals.Years.ToString());
        Fact(source, "scribe_fact_rulers", annals.Reigns.Count.ToString());
        if (annals.Peak > 0) Fact(source, "scribe_fact_peak", annals.Peak.ToString());
        if (annals.Fallen == null) return;
        Fact(source, "scribe_fact_fallen", annals.Fallen.fallen_at >= 0d ? HistoryDateFormatter.GetYear(annals.Fallen.fallen_at) + " " + annals.Fallen.fallen_by : annals.Fallen.fallen_by);
        Fact(source, "scribe_fact_remnant", annals.Fallen.remnant);
    }

    // ───────── 天下 ─────────
    // 如今各国强弱、已亡的帝国在前；史料取编年里的兴亡、君位、战事，兴亡先占位子
    public static ScribeSource OfWorld()
    {
        var source = new ScribeSource { Kind = "world", Key = WorldKey, Title = LM.Get("scribe_world") };
        Fact(source, "scribe_fact_now", HistoryDateFormatter.GetYear(World.world.getCurWorldTime()));
        List<Empire> empires = ModClass.EMPIRE_MANAGER.Where(empire => empire?.data != null && !empire.isRekt() && !empire.IsArchived()).OrderByDescending(empire => empire.cities_list.Count).ToList();
        List<Kingdom> alone = World.world.kingdoms.Where(kingdom => kingdom?.data != null && !kingdom.isRekt() && kingdom.isCiv() && kingdom.GetEmpire() == null)
            .OrderByDescending(kingdom => kingdom.countCities()).ToList();
        string Size(string name, int cities) => $"{name} {LM.Get("annals_cities")} {cities}";
        // 一国一行，免得太长被截
        foreach (Empire empire in empires.Take(8)) Fact(source, "scribe_fact_empires", Size(empire.GetEmpireFullName(), empire.cities_list.Count));
        foreach (Kingdom kingdom in alone.Take(8)) Fact(source, "scribe_fact_kingdoms", Size(kingdom.GetKingdomFullName(), kingdom.countCities()));
        foreach (FallenEmpireRecord record in FallenEmpireRecords.Records.Where(record => record != null && !string.IsNullOrWhiteSpace(record.name)).OrderByDescending(record => record.years).Take(16)
                     .OrderBy(record => record.established_at))
            Fact(source, "scribe_fact_fallen", $"{record.name}，{string.Format(LM.Get("annals_years"), record.years)}，" +
                                               $"{(record.fallen_at >= 0d ? HistoryDateFormatter.GetYear(record.fallen_at) : "")} {record.fallen_by}".Trim());
        List<ChronicleEntry> told = WorldStory();
        foreach (ChronicleEntry entry in told) source.Facts.Add($"[{HistoryDateFormatter.GetYear(entry.t)}] {entry.text}");
        return source;
    }

    private static List<ChronicleEntry> WorldStory()
    {
        int room = ScribeArchive.Rules.max_facts;
        var picked = new List<ChronicleEntry>();
        foreach (string kind in new[] { WorldChronicle.Realm, WorldChronicle.Throne, WorldChronicle.War })
        {
            // 每类至多占剩下的六成，隔几条取一条，头尾都有
            int share = kind == WorldChronicle.War ? room - picked.Count : (int)((room - picked.Count) * 0.6f);
            picked.AddRange(ScribeRules.Thin(WorldChronicle.Entries.Where(entry => entry.major && entry.kind == kind).ToList(), share));
        }
        return picked.OrderBy(entry => entry.t).ToList();
    }

    // 天下大势写成后编成一部
    public static Book PublishWorld()
    {
        ScribeDraft draft = ScribeArchive.Get(WorldKey);
        if (draft == null) return null;
        string title = LM.Get("scribe_world");
        return LibrarySystem.Publish(LibrarySystem.Annals, WorldKey, title, new List<BookExtension.BookVolume> { new() { key = WorldKey, title = title, text = draft.text } }, true, null, "");
    }

    // 历代还没有本传的各朝：在位的还没盖棺，不写；写过的、没有记录可写的跳过(用户 2026-12-16)
    public static List<AnnalsReign> Unwritten(NationAnnals annals) =>
        annals.Reigns.Where(reign => !reign.Current && ScribeArchive.Get(KeyOf(annals, reign)) == null && CountOf(annals, reign) > 0).ToList();

    // 史料有几条
    public static int CountOf(NationAnnals annals, AnnalsReign reign) =>
        reign == null ? annals.Reigns.Sum(ruler => ruler.Events.Count(Told)) : reign.Events.Count(Told);

    private static bool Told(AnnalsEvent item) => !string.IsNullOrWhiteSpace(item.Text) || item.Gained.Count + item.Lost.Count > 0;

    private static string Line(AnnalsReign reign)
    {
        var parts = new List<string> { $"{reign.Title} {reign.Name}".Trim(), reign.Posthumous, reign.Era, reign.Relation, string.Format(LM.Get("annals_years"), reign.Years) };
        if (reign.StartCities >= 0 && reign.EndCities >= 0) parts.Add($"{LM.Get("annals_cities")} {reign.StartCities} → {reign.EndCities}");
        if (reign.Won >= 0) parts.Add($"{LM.Get("annals_wars")} {reign.Won} : {reign.Lost}");
        if (reign.Rebellions > 0) parts.Add($"{LM.Get("annals_rebellions")} {reign.Rebellions}");
        if (reign.Current) parts.Add(LM.Get("scribe_fact_reigning"));
        return string.Join("，", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private static string Line(AnnalsEvent item)
    {
        string text = item.Text ?? "";
        if (item.Gained.Count > 0) text += $" ({string.Format(LM.Get("scribe_fact_gained"), string.Join(" ", item.Gained.Take(8)))})";
        if (item.Lost.Count > 0) text += $" ({string.Format(LM.Get("scribe_fact_lost"), string.Join(" ", item.Lost.Take(8)))})";
        return $"[{(item.Era + " " + item.Month).Trim()}] {text.Trim()}";
    }

    // ───────── 一人 ─────────
    public static ScribeSource Of(PersonalClanIdentity person)
    {
        var source = new ScribeSource { Kind = "life", Key = KeyOf(person), Title = person.name };
        Person(source, person);
        List<PersonalHistoryRecord> told = LifeChronicle.Of(person).Where(record => !string.IsNullOrWhiteSpace(record?.content)).ToList();
        List<int> weights = ScribeArchive.Rules.Weigh(told.Select(record => new ScribeFact { Kind = LifeKind(record.event_key), Text = record.content, Major = record.major }).ToList());
        foreach (PersonalHistoryRecord record in ScribeRules.Pick(weights, ScribeArchive.Rules.life_facts).Select(i => told[i]))
            source.Facts.Add($"[{HistoryDateFormatter.GetYear(record.timestamp, record.date)} {HistoryDateFormatter.GetMonthDay(record.timestamp, record.date)}] {TerminalIntel.Strip(record.content).Trim()}");
        foreach (string line in new[] { PersonalTieSystem.Describe(person), AmbitionSystem.Describe(person) })
            if (!string.IsNullOrWhiteSpace(line)) source.Facts.Add(TerminalIntel.Strip(line).Trim());
        ScribeContext.Life(source, person);
        return source;
    }

    // 他自己的经历是一类；在位时国史里的事照原来的类别
    private static string LifeKind(string key) => key switch
    {
        "war_reign" => NationAnnals.War, "reign_throne" => NationAnnals.Throne, "reign_land" => NationAnnals.Land, "reign_dipl" => NationAnnals.Diplomacy,
        "reign_inst" => NationAnnals.Institution, "reign_person" => NationAnnals.Person, _ => "own"
    };

    private static void Person(ScribeSource source, PersonalClanIdentity person)
    {
        string Name(long id) => id > 0 ? SpecificClanManager.getPerson(id)?.name : null;
        Fact(source, "scribe_fact_name", person.name);
        Fact(source, "scribe_fact_home", person.birthplace);
        Fact(source, "scribe_fact_clan", person._specificClan?.GetDisplayName());
        Fact(source, "scribe_fact_father", Name(person.father));
        Fact(source, "scribe_fact_mother", Name(person.mother));
        Fact(source, "scribe_fact_spouse", Name(person.lover.identity));
        List<string> children = (person.children ?? new List<long>()).Select(Name).Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
        if (children.Count > 0) Fact(source, "scribe_fact_children", string.Join(" ", children.Take(12)) + (children.Count > 12 ? $" … ({children.Count})" : ""));
        Fact(source, "scribe_fact_age", person.age.ToString());
        Fact(source, "scribe_fact_state", LM.Get(person.is_alive ? "scribe_fact_alive" : "scribe_fact_dead"));
        Fact(source, "scribe_fact_office", person.fullOfficeName);
        // 爵位、散官记的是语言键(文化_peerages_N 等)：换成叫法，无爵(peerages_6)不写
        if (!(person.PeeragesLevel ?? "").EndsWith("peerages_6", StringComparison.Ordinal)) Fact(source, "scribe_fact_peerage", TranslateHelper.PeerageName(person.PeeragesLevel));
        Fact(source, "scribe_fact_honorary", LM.Has(person.honoraryOfficial ?? "") ? LM.Get(person.honoraryOfficial) : "");
        Fact(source, "scribe_fact_prince", person.prince_title);
        if (person.ownedTitleNames?.Count > 0) Fact(source, "scribe_fact_titles", string.Join(" ", person.ownedTitleNames.Take(8)));
        Fact(source, "scribe_fact_posthumous", person.posthumous_name);
        TalentRecord talent = person.actor_id > 0 ? FamousTalentSystem.OfActorId(person.actor_id) : null;
        if (talent != null) Fact(source, "scribe_fact_fame", $"{FamousTalentSystem.RankName(talent.rank)} {FamousTalentSystem.KindName(talent.kind)} {FamousTalentSystem.TitleText(talent)}");
        // 用户 2026-12-18 转群友"个人立传调用的信息范围小了点，应该把人物的特质性格也搞上去"：特质、才干、出身、党派、名望、前科
        Character(source, person);
    }

    // 为人：特质(性格、天赋、病残)、四项才干、科举出身、所属党派、名望、前科
    private static void Character(ScribeSource source, PersonalClanIdentity person)
    {
        PersonView view = PersonView.Of(person);
        List<string> traits = view.Traits().Where(trait => LM.Has("trait_" + trait)).Select(trait => LM.Get("trait_" + trait)).Distinct().ToList();
        if (traits.Count > 0) Fact(source, "scribe_fact_traits", string.Join(LM.Get("list_separator"), traits.Take(ScribeArchive.Rules.life_traits)));
        int[] stats = { view.Stat("stewardship"), view.Stat("warfare"), view.Stat("intelligence"), view.Stat("diplomacy") };
        if (stats.Any(value => value > 0)) Fact(source, "scribe_fact_ability", string.Format(LM.Get("scribe_ability"), stats[0], stats[1], stats[2], stats[3]));
        string degree = (person.educationLevel ?? "").Split('/').Reverse().FirstOrDefault(key => key.Length > 0 && LM.Has(key));
        if (degree != null) Fact(source, "scribe_fact_degree", LM.Get(degree));
        Fact(source, "scribe_fact_faction", person.factionName);
        int renown = view.Renown;
        if (renown > 0) Fact(source, "scribe_fact_renown", renown.ToString());
        List<string> crimes = (person.law_convictions ?? new List<LawConvictionRecord>()).Where(record => record.Crime != null)
            .Select(record => $"{record.date} {EmpireLawSystem.GetLawName(record.Crime.Value)}".Trim()).ToList();
        if (crimes.Count > 0) Fact(source, "scribe_fact_convictions", string.Join("；", crimes.Take(6)));
    }

    private static void Fact(ScribeSource source, string label, string value)
    {
        value = TerminalIntel.Strip(value ?? "").Trim();
        if (value.Length > 0) source.Basics.Add(LM.Get(label) + "：" + value);
    }

    // ───────── 成书 ─────────
    // 一国写好的各篇编成一部：总论、通史在前，各朝按先后
    // 一国、一人的书算哪种文化(书籍样式也按它)
    public static string CultureOf(NationAnnals annals)
    {
        if (annals == null) return "";
        if (annals.Kingdom?.data != null && !annals.Kingdom.isRekt()) return CultureService.GetRealmCulture(annals.Kingdom);
        return !string.IsNullOrEmpty(annals.Fallen?.culture) ? annals.Fallen.culture : annals.Reigns.LastOrDefault(reign => reign.Identity != null)?.Identity.culture ?? "";
    }

    public static string CultureOf(PersonalClanIdentity person, Kingdom realm = null) =>
        !string.IsNullOrEmpty(person?.culture) ? person.culture : realm == null ? "" : CultureService.GetRealmCulture(realm);

    public static Book Publish(NationAnnals annals)
    {
        var volumes = new List<BookExtension.BookVolume>();
        foreach (string key in new[] { SummaryKey(annals), KeyOf(annals, null) }.Concat(annals.Reigns.Select(reign => KeyOf(annals, reign))))
            if (ScribeArchive.Get(key) is { } draft)
                volumes.Add(new BookExtension.BookVolume { key = draft.key, title = draft.title, text = draft.text });
        Kingdom realm = annals.Kingdom?.data != null && !annals.Kingdom.isRekt() ? annals.Kingdom : null;
        string culture = CultureOf(annals);
        return LibrarySystem.Publish(LibrarySystem.Annals, KeyOf(annals), BookTitle(annals), volumes, true, realm, culture);
    }

    // 一人的传：ai 取史官写的，否则取自动成文的列传
    public static Book Publish(PersonalClanIdentity person, bool ai)
    {
        ScribeDraft draft = ai ? ScribeArchive.Get(KeyOf(person)) : null;
        string title = LifeTitle(person), text = draft?.text ?? BiographySystem.Compose(person);
        if (string.IsNullOrWhiteSpace(text)) return null;
        Kingdom realm = PersonView.Of(person).Kingdom;
        string culture = CultureOf(person, realm);
        return LibrarySystem.Publish(LibrarySystem.Lives, KeyOf(person), title,
            new List<BookExtension.BookVolume> { new() { key = KeyOf(person), title = title, text = text } }, draft != null, realm, culture);
    }
}
