using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 国史条目(用户 2026-11-29 "国家历史可以做成 wikipedia 那种归纳")：把一国散在各处的史料归纳成一篇条目——
//   导言(谁建的、何时立国、传几代、极盛多大、怎么亡的) → 信息框 → 建国、历代君主、疆域、战争、制度沿革、外交与藩属、灭亡。
// 史料：帝国史书(EmpireCraftHistory，活着的在帝国身上、亡了的在 ALL_HISTORY_DATA)、已亡帝国名录(FallenEmpireRecords)、
// 编年(WorldChronicle，按国编号或文中国号归到这一国)、原版国家的历代国君(past_rulers)与旧国号(past_names)。
// 只读、只拼字，不改任何对象；每次打开窗口现拼一遍(编年几千条、史书几十代，一次一毫秒上下)。
public sealed class NationArticle
{
    public string Title = "", Kind = "", Status = "", Span = "", Lead = "";
    public readonly List<(string label, string value)> Facts = new();
    public readonly List<NationSection> Sections = new();
    public Kingdom Kingdom;
    public Empire Empire;
    public FallenEmpireRecord Fallen;
    public List<EmpireCraftHistory> Reigns = new();
    // 同一帝国法理上的前朝、后继(参见)
    public NationLink Predecessor, Successor;
    public bool Alive => Kingdom?.data != null && !Kingdom.isRekt();
}

public sealed class NationSection
{
    public string Key = "", Title = "";
    public readonly List<string> Paragraphs = new();
    public readonly List<NationRow> Rows = new();
    public readonly List<(string date, string text)> Events = new();
    // 没列出来的较早记载条数
    public int More;
    public bool Empty => Paragraphs.Count == 0 && Rows.Count == 0 && Events.Count == 0;
}

public sealed class NationRow
{
    public string Title = "", Name = "", Reign = "", Note = "";
    public bool Current;
}

// 参见里的一项：活着的帝国、王国，或已亡帝国名录里的一条
public sealed class NationLink
{
    public string Name = "";
    public Empire Empire;
    public Kingdom Kingdom;
    public FallenEmpireRecord Fallen;
}

public static class NationWiki
{
    public const string Founding = "founding", Rulers = "rulers", Territory = "territory", Wars = "wars",
        Institutions = "institutions", Diplomacy = "diplomacy", Fall = "fall";
    public static readonly string[] SectionOrder = { Founding, Rulers, Territory, Wars, Institutions, Diplomacy, Fall };
    private const int EventsPerSection = 14, FoundingEvents = 4, FallEvents = 4, FoundingYears = 10;

    // ───────── 入口 ─────────
    public static NationArticle For(Kingdom kingdom)
    {
        if (kingdom?.data == null || kingdom.isRekt()) return null;
        Empire empire = kingdom.GetEmpire();
        // 帝国中央国的条目就是这个帝国的条目(国号、历代君主都在帝国史书里)
        if (empire?.data != null && !empire.isRekt() && empire.CoreKingdom == kingdom) return Build(kingdom, empire, null);
        return Build(kingdom, null, null);
    }

    public static NationArticle For(Empire empire)
    {
        if (empire?.data == null || empire.isRekt()) return null;
        Kingdom core = empire.CoreKingdom?.data != null && !empire.CoreKingdom.isRekt() ? empire.CoreKingdom : null;
        return Build(core, empire, null);
    }

    public static NationArticle For(FallenEmpireRecord record) => record == null ? null : Build(null, null, record);

    public static NationArticle For(NationLink link) =>
        link == null ? null : link.Empire != null ? For(link.Empire) : link.Kingdom != null ? For(link.Kingdom) : For(link.Fallen);

    // ───────── 拼条目 ─────────
    private static NationArticle Build(Kingdom kingdom, Empire empire, FallenEmpireRecord fallen)
    {
        var article = new NationArticle { Kingdom = kingdom, Empire = empire, Fallen = fallen };
        article.Reigns = ReignsOf(empire, fallen);
        EmpireCraftHistory first = article.Reigns.FirstOrDefault();
        EmpireCraftHistory last = article.Reigns.LastOrDefault();
        bool isEmpire = empire != null || fallen != null;
        // 西方封建制只称王的(在世的按眼下定级，已亡的按亡时所记)：类别、称帝句、亡国句都按王国写
        bool king = empire != null ? WesternTitles.StyledAsKingdom(empire) : fallen?.styled_king == true;

        article.Title = empire != null ? Safe(empire.GetEmpireFullName) : fallen != null ? fallen.name : Safe(kingdom.GetKingdomFullName);
        if (string.IsNullOrWhiteSpace(article.Title)) article.Title = last?.empire_full_name ?? kingdom?.data?.name ?? "";
        article.Kind = kingdom != null && empire == null ? LM.Get(kingdom.GetKingdomTypeDisplayKey())
            : LM.Get(isEmpire && !king ? "nation_wiki_kind_empire" : "nation_wiki_kind_kingdom");
        article.Status = LM.Get(fallen != null ? "nation_wiki_status_fallen" : "nation_wiki_status_alive");

        // 年代：立国(王国立国时刻；帝国按称帝时刻，没有就取王国)到亡国或今天
        double founded = kingdom?.data != null ? kingdom.data.created_time : -1d;
        double proclaimed = empire?.data != null ? empire.data.timestamp_established_time : fallen?.established_at ?? -1d;
        // 开局就有的国立国时刻是 0，也算知道
        double start = kingdom?.data != null ? founded : proclaimed;
        string startText = YearLabel(start, article.Reigns);
        string endText = fallen != null ? fallen.fallen_at >= 0d ? Year(fallen.fallen_at) : LastToldYear(article.Reigns) : "";
        // 帝国同史册各位君主一道算，称帝前的王国年头不混进来
        int years = fallen != null ? fallen.years : empire != null ? RealmAge.Total(empire) : start >= 0d ? Date.getYearsSince(start) + 1 : article.Reigns.Sum(r => r.total_time);
        if (years < 1) years = 1;
        article.Span = fallen != null ? $"{startText} — {endText}" : $"{startText} — {LM.Get("nation_wiki_present")}";

        string people = PeopleOf(kingdom, empire, fallen);
        string founder = FounderOf(kingdom, article.Reigns);
        string capital = CapitalOf(kingdom, first, fallen);
        int rulers = RulerCount(kingdom, article.Reigns);
        int peak = article.Reigns.Count == 0 ? -1 : article.Reigns.Max(r => Math.Max(r.max_cities, Math.Max(r.start_cities, r.end_cities)));
        int now = empire?.cities_list?.Count ?? kingdom?.countCities() ?? -1;
        if (now > peak && fallen == null) peak = now;
        List<string> names = FormerNames(kingdom, article.Reigns, article.Title);
        (article.Predecessor, article.Successor) = Neighbours(empire, fallen);
        string fallenBy = fallen?.fallen_by ?? "";

        // 导言
        var lead = new List<string>();
        if (!string.IsNullOrWhiteSpace(people)) lead.Add(string.Format(LM.Get("nation_wiki_lead_identity"), article.Title, people, article.Kind));
        if (!string.IsNullOrWhiteSpace(founder)) lead.Add(string.Format(LM.Get("nation_wiki_lead_founded_by"), startText, founder));
        else if (!string.IsNullOrWhiteSpace(startText)) lead.Add(string.Format(LM.Get("nation_wiki_lead_founded"), startText));
        if (empire != null && kingdom?.data != null && proclaimed > 0d && Date.getYear(proclaimed) > Date.getYear(founded))
            lead.Add(string.Format(LM.Get(JapanCourt.StyleKey("nation_wiki_lead_empire", empire)), Year(proclaimed), article.Title));
        // 西方同一片法理先后几个帝国：史称第几帝国(见 Empire.AssignWesternOrdinal)
        int ordinal = fallen != null ? fallen.ordinal : empire?.ShowsWesternOrdinal() == true ? empire.data.western_ordinal : 0;
        if (ordinal > 0) lead.Add(string.Format(LM.Get("nation_wiki_lead_ordinal"), article.Title, Empire.GetOrdinalText(ordinal)));
        if (rulers > 0)
            lead.Add(string.Format(LM.Get(fallen != null ? "nation_wiki_lead_rulers_fallen" : "nation_wiki_lead_rulers_alive"), years, rulers));
        if (peak > 0)
            lead.Add(fallen != null || now < 0 ? string.Format(LM.Get("nation_wiki_lead_peak_fallen"), peak)
                : string.Format(LM.Get("nation_wiki_lead_peak"), peak, now));
        if (names.Count > 0) lead.Add(string.Format(LM.Get("nation_wiki_lead_names"), string.Join(LM.Get("nation_wiki_list_sep"), names)));
        if (fallen != null) lead.Add(FallSentence(fallen, endText));
        // 中文句末是"。"，直接相接；英文句子之间空一格
        article.Lead = string.Concat(lead.Select((sentence, i) => i > 0 && !lead[i - 1].EndsWith("。") ? " " + sentence : sentence));

        // 信息框
        AddFact(article, "nation_wiki_fact_people", people);
        AddFact(article, "nation_wiki_fact_regime", RegimeOf(kingdom));
        if (fallen == null && empire != null) AddFact(article, "nation_wiki_fact_government", GovernmentForm.Name(empire));
        AddFact(article, "nation_wiki_fact_capital", capital);
        AddFact(article, "nation_wiki_fact_founded", startText);
        AddFact(article, "nation_wiki_fact_founder", founder);
        AddFact(article, fallen != null ? "nation_wiki_fact_ruler_last" : "nation_wiki_fact_ruler_now", RulerNow(kingdom, fallen, last));
        AddFact(article, "nation_wiki_fact_lasted", string.Format(LM.Get("nation_wiki_years"), years));
        if (peak > 0) AddFact(article, "nation_wiki_fact_peak", string.Format(LM.Get("nation_wiki_cities"), peak));
        if (fallen == null && now >= 0) AddFact(article, "nation_wiki_fact_cities", string.Format(LM.Get("nation_wiki_cities"), now));
        AddFact(article, "nation_wiki_fact_religion", kingdom?.religion?.name);
        AddFact(article, "nation_wiki_fact_predecessor", article.Predecessor?.Name);
        AddFact(article, "nation_wiki_fact_successor", article.Successor?.Name ?? fallen?.remnant);
        if (fallen != null) AddFact(article, "nation_wiki_fact_fallen_by", fallenBy);

        // 编年里归这一国的记载(按时间先后)
        List<ChronicleEntry> told = ChronicleOf(kingdom, empire, fallen, names, article.Title);
        double end = fallen?.fallen_at ?? -1d;

        // 一 建国
        var founding = Section(article, Founding);
        if (!string.IsNullOrWhiteSpace(founder) || !string.IsNullOrWhiteSpace(startText))
            founding.Paragraphs.Add(string.IsNullOrWhiteSpace(capital)
                ? string.IsNullOrWhiteSpace(founder) ? string.Format(LM.Get("nation_wiki_lead_founded"), startText)
                : string.Format(LM.Get("nation_wiki_lead_founded_by"), startText, founder)
                : string.Format(LM.Get("nation_wiki_founding_capital"), startText, string.IsNullOrWhiteSpace(founder) ? article.Title : founder, capital));
        if (first?.initial_cities?.Count > 1)
            founding.Paragraphs.Add(string.Format(LM.Get("nation_wiki_founding_cities"), first.initial_cities.Count,
                string.Join(LM.Get("nation_wiki_list_sep"), first.initial_cities.Take(6))));
        if (empire != null && proclaimed > 0d)
            founding.Paragraphs.Add(string.Format(LM.Get(JapanCourt.StyleKey("nation_wiki_lead_empire", empire)), Year(proclaimed), article.Title));
        double foundingEnd = start >= 0d ? start + FoundingYears * YearTime : double.MaxValue;
        AddEvents(founding, told.Where(e => e.kind == WorldChronicle.Realm && e.t <= foundingEnd), FoundingEvents, oldest: true);

        // 二 历代君主
        var reignSection = Section(article, Rulers);
        FillRulers(reignSection, kingdom, article.Reigns, empire != null ? RealmAge.Spans(empire, article.Reigns)
            : fallen != null ? RealmAge.Spans(fallen, article.Reigns) : Array.Empty<ReignSpan>(), fallen == null);

        // 三 疆域
        var territory = Section(article, Territory);
        if (!string.IsNullOrWhiteSpace(capital) && fallen == null && now >= 0)
            territory.Paragraphs.Add(string.Format(LM.Get("nation_wiki_territory_now"), capital, now,
                Population(empire, kingdom)));
        EmpireCraftHistory height = article.Reigns.Where(r => r.max_cities > 0).OrderByDescending(r => r.max_cities).FirstOrDefault();
        if (height != null)
            territory.Paragraphs.Add(string.Format(LM.Get("nation_wiki_territory_peak"), RulerName(height), height.max_cities));
        if (names.Count > 0)
            territory.Paragraphs.Add(string.Format(LM.Get("nation_wiki_names"), string.Join(LM.Get("nation_wiki_list_sep"), names)));
        AddEvents(territory, told.Where(e => e.kind == WorldChronicle.Realm && e.t > foundingEnd), EventsPerSection);

        // 四 战争
        var wars = Section(article, Wars);
        int won = article.Reigns.Sum(r => r.wars_won), lost = article.Reigns.Sum(r => r.wars_lost);
        int risings = article.Reigns.Sum(r => r.rebellions), risingsLost = article.Reigns.Sum(r => r.rebellions_lost);
        if (won + lost + risings > 0)
            wars.Paragraphs.Add(string.Format(LM.Get("nation_wiki_wars_stats"), won, lost, Math.Max(0, risings - risingsLost), risingsLost));
        AddEvents(wars, told.Where(e => e.kind == WorldChronicle.War), EventsPerSection);

        // 五 制度沿革
        var institutions = Section(article, Institutions);
        string regime = RegimeOf(kingdom);
        if (!string.IsNullOrWhiteSpace(regime)) institutions.Paragraphs.Add(string.Format(LM.Get("nation_wiki_regime_now"), regime));
        string forms = FormLineage(empire);
        if (!string.IsNullOrWhiteSpace(forms)) institutions.Paragraphs.Add(string.Format(LM.Get("nation_wiki_government_lineage"), forms));
        AddEvents(institutions, told.Where(e => e.kind == WorldChronicle.Culture || e.kind == WorldChronicle.Faith), EventsPerSection);

        // 六 外交与藩属
        AddEvents(Section(article, Diplomacy), told.Where(e => e.kind == WorldChronicle.Diplomacy), EventsPerSection);

        // 七 灭亡
        if (fallen != null)
        {
            var fall = Section(article, Fall);
            fall.Paragraphs.Add(FallSentence(fallen, endText));
            if (!string.IsNullOrWhiteSpace(fallen.last_ruler))
                fall.Paragraphs.Add(string.Format(LM.Get("nation_wiki_fall_last"), fallen.last_ruler));
            if (end >= 0d) AddEvents(fall, told.Where(e => e.major && e.t >= end - YearTime && e.t <= end + 1d), FallEvents);
        }
        return article;
    }

    // ───────── 君主 ─────────
    private static List<EmpireCraftHistory> ReignsOf(Empire empire, FallenEmpireRecord fallen)
    {
        var result = new List<EmpireCraftHistory>();
        var seen = new HashSet<EmpireCraftHistory>();
        IEnumerable<EmpireCraftHistory> source = empire?.data != null
            ? (empire.data.history ?? new List<EmpireCraftHistory>()).Concat(new[] { empire.data.currentHistory })
            : FallenEmpireRecords.Histories(fallen);
        foreach (EmpireCraftHistory reign in source)
            if (reign != null && seen.Add(reign)) result.Add(reign);
        return result;
    }

    private static void FillRulers(NationSection section, Kingdom kingdom, List<EmpireCraftHistory> reigns, ReignSpan[] spans, bool alive)
    {
        if (reigns.Count > 0)
        {
            for (int i = 0; i < reigns.Count; i++)
            {
                EmpireCraftHistory reign = reigns[i];
                bool current = alive && i == reigns.Count - 1;
                string from = ReignStart(reign);
                section.Rows.Add(new NationRow
                {
                    Title = TitleOf(reign),
                    Name = string.IsNullOrWhiteSpace(reign.year_name) ? reign.emperor ?? "" : $"{reign.emperor} · {reign.year_name}",
                    Reign = current ? string.Format(LM.Get("nation_wiki_reign_now"), from)
                        : string.Format(LM.Get("nation_wiki_reign_years"), from, i < spans.Length ? spans[i].Years : Math.Max(1, reign.total_time)),
                    Note = string.IsNullOrEmpty(reign.succession_note) ? "" : LM.Get("lineage_note_" + reign.succession_note),
                    Current = current
                });
            }
            return;
        }
        // 没有帝国史书的王国：原版记的历代国君(至多三十位)
        List<LeaderEntry> past = kingdom?.data?.past_rulers?.Where(entry => entry != null).ToList() ?? new List<LeaderEntry>();
        for (int i = 0; i < past.Count; i++)
        {
            LeaderEntry entry = past[i];
            bool current = kingdom.HasRulerPerson() && entry.id == kingdom.RulerPerson().Id && i == past.Count - 1;
            double stop = entry.timestamp_end > 0d ? entry.timestamp_end : i + 1 < past.Count ? past[i + 1].timestamp_ago : -1d;
            int span = stop > 0d && entry.timestamp_ago >= 0d ? Math.Max(1, (int)((stop - entry.timestamp_ago) / YearTime)) : 0;
            string from = entry.timestamp_ago >= 0d ? Year(entry.timestamp_ago) : "?";
            section.Rows.Add(new NationRow
            {
                Name = entry.name ?? "",
                Reign = current ? string.Format(LM.Get("nation_wiki_reign_now"), from)
                    : span > 0 ? string.Format(LM.Get("nation_wiki_reign_years"), from, span) : from,
                Current = current
            });
        }
        int unrecorded = (kingdom?.data?.total_kings ?? 0) - past.Count;
        if (unrecorded > 0) section.Paragraphs.Add(string.Format(LM.Get("nation_wiki_rulers_more"), unrecorded));
    }

    // 庙号(没有就谥号；共和国元首写职务)
    private static string TitleOf(EmpireCraftHistory reign)
    {
        if (reign.is_republic) return reign.office_title ?? "";
        if (!string.IsNullOrEmpty(reign.miaohao_name))
            return LM.Get(reign.miaohao_name) + (string.IsNullOrEmpty(reign.miaohao_suffix) ? "" : LM.Get(reign.miaohao_suffix));
        if (!string.IsNullOrEmpty(reign.shihao_name))
        {
            try
            {
                return PosthumousNameGenerator.ShiTitle(reign);
            }
            catch (Exception)
            {
                return "";
            }
        }
        return "";
    }

    private static string RulerName(EmpireCraftHistory reign)
    {
        string title = TitleOf(reign);
        return string.IsNullOrWhiteSpace(title) ? reign.emperor ?? "" : $"{title}({reign.emperor})";
    }

    private static string ReignStart(EmpireCraftHistory reign)
    {
        HistoryDescription first = reign.descriptions?.FirstOrDefault(item => item != null);
        if (first == null) return "?";
        if (!string.IsNullOrWhiteSpace(first.time)) return HistoryDateFormatter.GetYear(-1d, Strip(first.time));
        return first.timestamp >= 0d ? Year(first.timestamp) : "?";
    }

    private static int RulerCount(Kingdom kingdom, List<EmpireCraftHistory> reigns) =>
        reigns.Count > 0 ? reigns.Count : kingdom?.data?.total_kings ?? 0;

    private static string FounderOf(Kingdom kingdom, List<EmpireCraftHistory> reigns)
    {
        string first = reigns.FirstOrDefault()?.emperor;
        if (!string.IsNullOrWhiteSpace(first)) return first;
        // 原版只留最近三十位国君：总数比记下的多，开国之君就不知道了
        List<LeaderEntry> past = kingdom?.data?.past_rulers;
        if (past == null || past.Count == 0 || kingdom.data.total_kings > past.Count) return "";
        return past[0]?.name ?? "";
    }

    private static string RulerNow(Kingdom kingdom, FallenEmpireRecord fallen, EmpireCraftHistory last)
    {
        if (fallen != null) return string.IsNullOrWhiteSpace(fallen.last_ruler) ? last?.emperor ?? "" : fallen.last_ruler;
        if (kingdom.HasRulerPerson()) return kingdom.RulerPerson().Name;
        return "";
    }

    // ───────── 名号、地望 ─────────
    private static string PeopleOf(Kingdom kingdom, Empire empire, FallenEmpireRecord fallen)
    {
        string culture = fallen?.culture;
        try
        {
            if (empire != null) culture = empire.GetCulture();
            else if (kingdom != null) culture = CultureService.GetRealmCulture(kingdom);
        }
        catch (Exception)
        {
            // 核心国没了取不到文化
        }
        if (string.IsNullOrWhiteSpace(culture) || culture == "unknown") return "";
        return OnomasticsRule.ALL_CULTURE_TRANSLATE.ContainsKey(culture) ? culture.GetCultureTranslate() : culture;
    }


    // 政制沿革：一笔一笔"某某(年份)"，用 → 连起来；只有一笔不写
    private static string FormLineage(Empire empire)
    {
        List<GovernmentFormRecord> records = empire?.data?.constitutional_economy?.government_forms;
        if (records == null || records.Count < 2) return null;
        return string.Join(" → ", records.Where(record => record != null && !string.IsNullOrEmpty(record.form)).Select(record =>
            record.since >= 0d ? GovernmentForm.RecordName(record) + string.Format(LM.Get("paren_wrap"), Year(record.since)) : GovernmentForm.RecordName(record)));
    }
    private static string RegimeOf(Kingdom kingdom)
    {
        try
        {
            var regime = kingdom?.GetRegime();
            return regime == null ? "" : BannerSystem.RegimeName(kingdom, LM.Get("regime_type_" + regime.type));
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static string CapitalOf(Kingdom kingdom, EmpireCraftHistory first, FallenEmpireRecord fallen)
    {
        if (kingdom?.capital?.data != null) return kingdom.capital.GetCityName();
        if (!string.IsNullOrWhiteSpace(fallen?.capital)) return fallen.capital;
        return first?.initial_cities?.FirstOrDefault() ?? "";
    }

    private static string Population(Empire empire, Kingdom kingdom)
    {
        long people = empire != null ? empire.kingdoms_list?.Where(k => k?.data != null && !k.isRekt()).Sum(k => (long)k.getPopulationPeople()) ?? 0L
            : kingdom?.getPopulationPeople() ?? 0;
        return people.ToString("N0");
    }

    // 国号先后(史书各代的国号、原版旧国号)，去掉现名、去重，按先后
    private static List<string> FormerNames(Kingdom kingdom, List<EmpireCraftHistory> reigns, string title)
    {
        var result = new List<string>();
        // 比较时不计空格(有的国号字间带空格)
        var seen = new HashSet<string> { Bare(title) };
        void Add(string name)
        {
            name = Strip(name)?.Trim();
            if (string.IsNullOrWhiteSpace(name) || !seen.Add(Bare(name))) return;
            result.Add(name);
        }
        foreach (EmpireCraftHistory reign in reigns) Add(!string.IsNullOrWhiteSpace(reign.empire_full_name) ? reign.empire_full_name : reign.empire_name);
        if (kingdom?.data?.past_names != null)
            foreach (NameEntry entry in kingdom.data.past_names) Add(entry.name);
        return result.Take(8).ToList();
    }

    // 同一帝国法理上一个、下一个帝国
    private static (NationLink, NationLink) Neighbours(Empire empire, FallenEmpireRecord fallen)
    {
        long id = empire?.data?.id ?? fallen?.id ?? -1L;
        EmpireCore core = null;
        try
        {
            core = empire != null ? EmpireCoreManager.Get(empire) : fallen?.core_id > 0 ? EmpireCoreManager.Get(fallen.core_id) : null;
        }
        catch (Exception)
        {
            core = null;
        }
        List<long> ids = core?.empire_history_ids;
        int at = ids?.IndexOf(id) ?? -1;
        if (at < 0) return (null, null);
        return (at > 0 ? LinkOf(ids[at - 1]) : null, at + 1 < ids.Count ? LinkOf(ids[at + 1]) : null);
    }

    private static NationLink LinkOf(long empireId)
    {
        Empire live = ModClass.EMPIRE_MANAGER?.get(empireId);
        if (live?.data != null && !live.isRekt() && !live.IsArchived())
            return new NationLink { Name = Safe(live.GetEmpireFullName), Empire = live };
        FallenEmpireRecord record = FallenEmpireRecords.Records.FirstOrDefault(r => r?.id == empireId);
        if (record != null) return new NationLink { Name = record.name, Fallen = record };
        return null;
    }

    private static string FallSentence(FallenEmpireRecord fallen, string endText)
    {
        if (string.IsNullOrWhiteSpace(endText)) return LM.Get("nation_wiki_fall_unknown");
        if (!string.IsNullOrWhiteSpace(fallen.fallen_by)) return string.Format(LM.Get("nation_wiki_lead_fall_by"), endText, fallen.fallen_by);
        if (!string.IsNullOrWhiteSpace(fallen.remnant)) return string.Format(LM.Get(WesternTitles.KingKey("nation_wiki_lead_fall_remnant", fallen.styled_king)), endText, fallen.remnant);
        return string.Format(LM.Get("nation_wiki_lead_fall"), endText);
    }

    // ───────── 编年 ─────────
    // 归这一国的：记在本国编号下的，或文中写着本国国号(含旧国号，两个字以上才认，免得单字国号误认)
    private static List<ChronicleEntry> ChronicleOf(Kingdom kingdom, Empire empire, FallenEmpireRecord fallen, List<string> names, string title)
    {
        var ids = new HashSet<long>();
        if (kingdom?.data != null) ids.Add(kingdom.getID());
        if (empire?.CoreKingdom?.data != null) ids.Add(empire.CoreKingdom.getID());
        var words = new List<string> { title };
        words.AddRange(names);
        if (kingdom?.data != null) words.Add(Safe(kingdom.GetKingdomName));
        if (empire != null) words.Add(Safe(empire.GetEmpireName));
        words = words.Where(w => !string.IsNullOrWhiteSpace(w) && w.Length >= 2).Distinct().ToList();
        double from = kingdom?.data != null ? kingdom.data.created_time : fallen?.established_at ?? empire?.data?.timestamp_established_time ?? -1d;
        double to = fallen != null && fallen.fallen_at >= 0d ? fallen.fallen_at + 1d : double.MaxValue;
        var result = new List<ChronicleEntry>();
        foreach (ChronicleEntry entry in WorldChronicle.Entries)
        {
            if (entry == null || entry.t < from - 1d || entry.t > to) continue;
            if ((entry.kingdom >= 0 && ids.Contains(entry.kingdom)) || words.Any(w => entry.text.IndexOf(w, StringComparison.Ordinal) >= 0))
                result.Add(entry);
        }
        return result;
    }

    // 列出至多 limit 条：默认取最近的(按先后排)，oldest 取最早的；大事优先留
    private static void AddEvents(NationSection section, IEnumerable<ChronicleEntry> entries, int limit, bool oldest = false)
    {
        List<ChronicleEntry> all = entries.ToList();
        if (all.Count == 0) return;
        List<ChronicleEntry> majors = all.Where(e => e.major).ToList();
        List<ChronicleEntry> pool = majors.Count >= Math.Min(limit, all.Count) ? majors : all;
        List<ChronicleEntry> picked = (oldest ? pool.Take(limit) : pool.Skip(Math.Max(0, pool.Count - limit))).ToList();
        foreach (ChronicleEntry entry in picked) section.Events.Add((Year(entry.t), entry.text));
        section.More = all.Count - picked.Count;
    }

    // ───────── 小工具 ─────────
    private static NationSection Section(NationArticle article, string key)
    {
        var section = new NationSection { Key = key, Title = LM.Get("nation_wiki_sec_" + key) };
        article.Sections.Add(section);
        return section;
    }

    private static void AddFact(NationArticle article, string key, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) article.Facts.Add((LM.Get(key), value));
    }

    // 一年的世界时长(原版一月 5 秒)
    private static double YearTime => WorldPace.MonthSeconds * 12d;

    private static string Year(double time) => time >= 0d ? HistoryDateFormatter.GetYear(time) : "";

    // 立国那年：剧本写进史册的(没有时刻)照史册，否则按时刻
    private static string YearLabel(double at, List<EmpireCraftHistory> reigns)
    {
        HistoryDescription told = reigns.FirstOrDefault()?.descriptions?.FirstOrDefault(item => item != null);
        if (told != null && told.timestamp < 0d && !string.IsNullOrWhiteSpace(told.time)) return HistoryDateFormatter.GetYear(-1d, Strip(told.time));
        if (at >= 0d) return Year(at);
        return told == null ? "" : HistoryDateFormatter.GetYear(told.timestamp, Strip(told.time ?? ""));
    }

    private static string LastToldYear(List<EmpireCraftHistory> reigns)
    {
        HistoryDescription told = reigns.LastOrDefault()?.descriptions?.LastOrDefault(item => item != null);
        return told == null ? "" : HistoryDateFormatter.GetYear(told.timestamp, Strip(told.time ?? ""));
    }

    private static string Bare(string text) => (text ?? "").Replace(" ", "").Replace("　", "");

    // 去掉颜色等富文本标记
    private static readonly Regex Tags = new("<[^<>]+>");

    private static string Strip(string text) => text == null ? null : Tags.Replace(text, "");

    private static string Safe(Func<string> get)
    {
        try
        {
            return get() ?? "";
        }
        catch (Exception)
        {
            return "";
        }
    }
}
