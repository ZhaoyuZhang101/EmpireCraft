using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 史官的史料：把国史、个人生平里已记下的事排成一条条，交给写作接口。只取真实记录，没记的不补。
// 编号：一国 E<帝国>/K<王国>，一朝 <国>/p<族谱身份>@<起年>，通史 <国>/all，一人 P<族谱身份>
public static class ScribeSources
{
    public static string KeyOf(NationAnnals annals)
    {
        if (annals?.Fallen != null) return "E" + annals.Fallen.id;
        Kingdom kingdom = annals?.Kingdom;
        if (kingdom?.data == null) return "";
        Empire empire = kingdom.GetEmpire();
        return empire?.data != null && !empire.isRekt() && empire.CoreKingdom == kingdom ? "E" + empire.data.id : "K" + kingdom.getID();
    }

    // reign 为空 = 通史
    public static string KeyOf(NationAnnals annals, AnnalsReign reign) => reign == null ? KeyOf(annals) + "/all"
        : $"{KeyOf(annals)}/{(reign.Identity != null ? "p" + reign.Identity.id : "n" + reign.Name)}@{(int)Math.Round(reign.From)}";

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
        Fact(source, "scribe_fact_realm", annals.Name);
        if (reign == null)
        {
            Fact(source, "scribe_fact_years", annals.Years.ToString());
            Fact(source, "scribe_fact_rulers", annals.Reigns.Count.ToString());
            if (annals.Peak > 0) Fact(source, "scribe_fact_peak", annals.Peak.ToString());
            if (annals.Fallen != null)
                Fact(source, "scribe_fact_fallen", annals.Fallen.fallen_at >= 0d ? HistoryDateFormatter.GetYear(annals.Fallen.fallen_at) + " " + annals.Fallen.fallen_by : annals.Fallen.fallen_by);
            foreach (AnnalsReign ruler in annals.Reigns)
            {
                source.Facts.Add(Line(ruler));
                // 各朝按在位长短分史料，先取即位、疆域、战事
                int share = Math.Max(3, (int)Math.Round(ScribeArchive.Rules.max_facts * 0.8d * ruler.Years / Math.Max(1, annals.Years)));
                source.Facts.AddRange(ruler.Events.Where(Told).Select((item, index) => (item, index)).OrderBy(pair => Rank(pair.item.Kind)).Take(share)
                    .OrderBy(pair => pair.index).Select(pair => Line(pair.item)));
            }
            return source;
        }
        Fact(source, "scribe_fact_ruler", Line(reign));
        if (reign.Identity != null) Person(source, reign.Identity);
        int at = annals.Reigns.IndexOf(reign);
        if (at > 0) Fact(source, "scribe_fact_before", $"{annals.Reigns[at - 1].Title} {annals.Reigns[at - 1].Name}");
        if (at >= 0 && at + 1 < annals.Reigns.Count)
            Fact(source, "scribe_fact_after", $"{annals.Reigns[at + 1].Title} {annals.Reigns[at + 1].Name} {annals.Reigns[at + 1].Relation}");
        source.Facts.AddRange(reign.Events.Where(Told).Select(Line));
        return source;
    }

    // 史料有几条
    public static int CountOf(NationAnnals annals, AnnalsReign reign) =>
        reign == null ? annals.Reigns.Sum(ruler => ruler.Events.Count(Told)) : reign.Events.Count(Told);

    private static bool Told(AnnalsEvent item) => !string.IsNullOrWhiteSpace(item.Text) || item.Gained.Count + item.Lost.Count > 0;

    private static int Rank(string kind) => kind switch { NationAnnals.Throne => 0, NationAnnals.Land => 1, NationAnnals.War => 2, NationAnnals.Person => 4, _ => 3 };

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
        foreach (PersonalHistoryRecord record in LifeChronicle.Of(person))
            if (!string.IsNullOrWhiteSpace(record?.content))
                source.Facts.Add($"[{HistoryDateFormatter.GetYear(record.timestamp, record.date)} {HistoryDateFormatter.GetMonthDay(record.timestamp, record.date)}] {TerminalIntel.Strip(record.content).Trim()}");
        foreach (string told in new[] { PersonalTieSystem.Describe(person), AmbitionSystem.Describe(person) })
            if (!string.IsNullOrWhiteSpace(told)) source.Facts.Add(TerminalIntel.Strip(told).Trim());
        return source;
    }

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
        Fact(source, "scribe_fact_peerage", person.PeeragesLevel);
        Fact(source, "scribe_fact_posthumous", person.posthumous_name);
        TalentRecord talent = person.actor_id > 0 ? FamousTalentSystem.OfActorId(person.actor_id) : null;
        if (talent != null) Fact(source, "scribe_fact_fame", $"{FamousTalentSystem.RankName(talent.rank)} {FamousTalentSystem.KindName(talent.kind)} {FamousTalentSystem.TitleText(talent)}");
    }

    private static void Fact(ScribeSource source, string label, string value)
    {
        value = TerminalIntel.Strip(value ?? "").Trim();
        if (value.Length > 0) source.Basics.Add(LM.Get(label) + "：" + value);
    }

    // ───────── 成书 ─────────
    // 一国写好的各篇编成一部：通史在前，各朝按先后
    public static Book Publish(NationAnnals annals)
    {
        var volumes = new List<BookExtension.BookVolume>();
        foreach (AnnalsReign reign in new AnnalsReign[] { null }.Concat(annals.Reigns))
            if (ScribeArchive.Get(KeyOf(annals, reign)) is { } draft)
                volumes.Add(new BookExtension.BookVolume { key = draft.key, title = draft.title, text = draft.text });
        Kingdom realm = annals.Kingdom?.data != null && !annals.Kingdom.isRekt() ? annals.Kingdom : null;
        string culture = realm != null ? CultureService.GetRealmCulture(realm) : annals.Reigns.LastOrDefault(reign => reign.Identity != null)?.Identity.culture;
        return LibrarySystem.Publish(LibrarySystem.Annals, KeyOf(annals), BookTitle(annals), volumes, true, realm, culture);
    }

    // 一人的传：ai 取史官写的，否则取自动成文的列传
    public static Book Publish(PersonalClanIdentity person, bool ai)
    {
        ScribeDraft draft = ai ? ScribeArchive.Get(KeyOf(person)) : null;
        string title = LifeTitle(person), text = draft?.text ?? BiographySystem.Compose(person);
        if (string.IsNullOrWhiteSpace(text)) return null;
        Kingdom realm = PersonView.Of(person).Kingdom;
        string culture = !string.IsNullOrEmpty(person.culture) ? person.culture : realm == null ? "" : CultureService.GetRealmCulture(realm);
        return LibrarySystem.Publish(LibrarySystem.Lives, KeyOf(person), title,
            new List<BookExtension.BookVolume> { new() { key = KeyOf(person), title = title, text = text } }, draft != null, realm, culture);
    }
}
