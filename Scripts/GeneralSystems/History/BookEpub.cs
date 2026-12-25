using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using EmpireCraft.Scripts.Terminal;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册导出成 EPUB(用户 2026-12-18 "导出成书册用 epub 格式，搞成古书的样式，还要带封面；考虑历史上史记是怎么排版的；
// 给个世系表还能按照世系表点进个人传记"；又"还可以写藩王，或者其他的将，官员什么的，都可以编入同一册")。
// 照《史记》的体例：本纪(帝王)→表(世系表、帝系年表、各世家世系表)→世家(藩王宗室)→列传(后妃宗亲、名将名臣、历任官员)→叙传(总论)，
// 通卷连排卷一、卷二……，每卷卷首题、篇题低两格、撰者一行、正文、卷尾题；"史臣曰"另起一段朱书。
// 世系表名讳可点，点进本纪、世家或列传；帝系年表同。史官写过的用史官的，没写的用自动成文的列传，两样都没有的不立。
// 用户 2026-12-25 "总之要做成详细的百科全书"：表后有志(见 BookGazette)；本纪附历朝疆域与编年，传后附生平逐年记事，
// 世家世系表上的人各有传；各篇里的人名、城名、国名互相点得过去(见 BookIndex)。
// 竖排的书正文竖写、自右向左翻；表页横排。卷首的图页(国号、疆域、天下、人物、帝系)、内封、本纪题额由 BookPlates 画，
// 材料由 BookPlateSource 从世界里取(用户 2026-12-24 "希望能有点图文"，样页看过)。装订这边纯计算，不碰 Unity
public static class BookEpub
{
    private sealed class Chapter
    {
        public string Section, Title, Text, Body;
        public int Juan;
        public bool Across;
        // 世家世系表是哪一家的
        public BookHouse Clan;
        public BookSheet Sheet;
        // 传主；附在正文后面的逐年记事
        public PersonalClanIdentity Person;
        public List<(string year, string text)> Records;
        // 本纪是第几位君主的(国史次序)；别的为 -1
        public int Reign = -1;
        public string File => $"c{Juan:000}.xhtml";
    }

    private const string Annals = "annals", Table = "table", Treatise = "treatise", House = "house", Lives = "lives", Preface = "preface";
    private static readonly string[] Sections = { Annals, Table, Treatise, House, Lives, Preface };

    // vertical：照书页当时的排法(竖排且是汉字书)，由界面传进来
    public static byte[] Build(Book book, bool vertical)
    {
        BookExtension.BookExtraData data = book.Peek();
        List<BookExtension.BookVolume> volumes = data?.volumes ?? new List<BookExtension.BookVolume>();
        string title = Plain(book.name);
        var chapters = new List<Chapter>();
        // 人→卷(世系表、帝系年表上的名讳链过去)
        var people = new Dictionary<long, Chapter>();
        NationAnnals annals = data?.kind == LibrarySystem.Annals ? AnnalsOf(data.subject) : null;
        if (annals != null) Compile(annals, volumes, chapters, people);
        else
        {
            string section = data?.kind == LibrarySystem.Lives ? Lives : Annals;
            foreach (BookExtension.BookVolume volume in volumes.Where(volume => !string.IsNullOrWhiteSpace(volume?.text)))
                chapters.Add(new Chapter { Section = section, Title = Plain(volume.title), Text = volume.text });
        }
        BookStyle style = BookPlateSource.StyleOf(!string.IsNullOrEmpty(data?.culture) ? data.culture : ScribeSources.CultureOf(annals));
        // 世系表上的字，画成图盖在上头
        var letters = new List<(string file, Task<byte[]> png)>();
        var trees = new BookTrees(style, letters);
        // 表页先编号再写(名讳要链到后面的卷)
        for (int i = 0; i < chapters.Count; i++) chapters[i].Juan = i + 1;
        BookIndex index = IndexOf(annals, chapters, people);
        BookPlateData plate = annals == null ? null : BookPlateSource.Of(annals);
        BookPlates plates = Drafting(title, style);
        if (annals != null)
            foreach (Chapter chapter in chapters.Where(chapter => chapter.Section is Table or Treatise))
            {
                var figures = new BookFigures(plates, index, chapter.File, id => people.TryGetValue(id, out Chapter whose) ? whose.File : null, Digits);
                chapter.Body = chapter.Sheet != null ? SheetBody(chapter, plates, plate, figures) : chapter.Clan != null ? HouseTree(chapter.Clan, people, trees, figures) : chapter.Body == "lineage" ? Lineage(annals, people, trees) : Reigns(annals, people);
            }
        int year = book.data != null ? Date.getYear(book.data.created_time) : 0;
        return Pack(title, Plain(book.data?.author_name), Plain(book.data?.author_city_name), year, book.data?.id.ToString() ?? "", chapters, vertical, data?.ai == true,
            plate, style, letters, index, people, annals, plates);
    }

    // 还没入藏的一篇稿子：单卷成册，不署撰者
    public static byte[] Draft(string title, string text, bool vertical, string culture = null) =>
        Pack(Plain(title), "", "", 0, "draft", new List<Chapter> { new() { Section = Annals, Title = Plain(title), Text = text, Juan = 1 } }, vertical, true, null, BookPlateSource.StyleOf(culture));

    // ───────── 编次 ─────────
    private static void Compile(NationAnnals annals, List<BookExtension.BookVolume> volumes, List<Chapter> chapters, Dictionary<long, Chapter> people)
    {
        var byKey = new Dictionary<string, BookExtension.BookVolume>();
        foreach (BookExtension.BookVolume volume in volumes)
            if (volume?.key != null && !byKey.ContainsKey(volume.key) && !string.IsNullOrWhiteSpace(volume.text))
                byKey[volume.key] = volume;
        var used = new HashSet<string>();
        BookExtension.BookVolume Take(string key)
        {
            if (!byKey.TryGetValue(key, out BookExtension.BookVolume volume)) return null;
            used.Add(key);
            return volume;
        }
        // 本纪：通史在前，各朝按先后；史官没写的朝用自动成文的列传
        if (Take(ScribeSources.KeyOf(annals, null)) is { } whole) chapters.Add(new Chapter { Section = Annals, Title = Plain(whole.title), Text = whole.text });
        foreach (AnnalsReign reign in annals.Reigns)
        {
            BookExtension.BookVolume volume = Take(ScribeSources.KeyOf(annals, reign));
            string text = volume?.text ?? (reign.Identity != null ? BiographySystem.Compose(reign.Identity) : "");
            List<(string year, string text)> records = BookGazette.EventsOf(reign);
            if (string.IsNullOrWhiteSpace(text) && records.Count == 0) continue;
            var chapter = new Chapter { Section = Annals, Title = Plain(volume?.title ?? ScribeSources.ChapterTitle(reign)), Text = text, Reign = annals.Reigns.IndexOf(reign), Records = records };
            chapters.Add(chapter);
            if (reign.Identity != null && !people.ContainsKey(reign.Identity.id)) people[reign.Identity.id] = chapter;
        }
        // 对不上哪一朝的旧篇(改过国号、换过朝)接在本纪后头，不丢
        string summary = ScribeSources.SummaryKey(annals);
        foreach (BookExtension.BookVolume volume in volumes)
            if (volume?.key != null && volume.key != summary && !used.Contains(volume.key) && byKey.TryGetValue(volume.key, out BookExtension.BookVolume kept) && kept == volume)
            {
                used.Add(volume.key);
                chapters.Add(new Chapter { Section = Annals, Title = Plain(volume.title), Text = volume.text });
            }

        // 表
        chapters.Add(new Chapter { Section = Table, Title = LM.Get("epub_lineage"), Body = "lineage", Across = true });
        chapters.Add(new Chapter { Section = Table, Title = LM.Get("epub_reigns"), Body = "reigns", Across = true });
        List<BookHouse> clans = BookHouses.Of(annals);
        foreach (BookHouse house in clans)
            chapters.Add(new Chapter { Section = Table, Title = string.Format(LM.Get("epub_clan"), Plain(house.Name)), Body = "clan", Across = true, Clan = house });

        List<BookSheet> sheets = BookGazette.Of(annals);
        foreach (BookSheet sheet in sheets.Where(sheet => sheet.Table).Concat(sheets.Where(sheet => !sheet.Table)))
            chapters.Add(new Chapter { Section = sheet.Table ? Table : Treatise, Title = sheet.Title, Sheet = sheet, Body = "sheet", Across = true });

        // 世家、列传
        (List<(PersonalClanIdentity person, string text)> houses, List<(PersonalClanIdentity person, string text)> lives) = Cast(annals, people, clans);
        var houseTitles = houses.GroupBy(item => item.person.prince_title).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        foreach ((PersonalClanIdentity person, string text) in houses)
        {
            string name = houseTitles.Contains(person.prince_title) ? person.prince_title + person.name : person.prince_title;
            var chapter = new Chapter { Section = House, Title = string.Format(LM.Get("epub_house"), Plain(name)), Text = text, Person = person, Records = BookGazette.RecordsOf(annals, person) };
            chapters.Add(chapter);
            people[person.id] = chapter;
        }
        foreach ((PersonalClanIdentity person, string text) in lives)
        {
            var chapter = new Chapter { Section = Lives, Title = string.Format(LM.Get("epub_life"), Plain(person.name)), Text = text, Person = person, Records = BookGazette.RecordsOf(annals, person) };
            chapters.Add(chapter);
            people[person.id] = chapter;
        }
        // 叙传
        if (Take(summary) is { } preface) chapters.Add(new Chapter { Section = Preface, Title = Plain(preface.title), Text = preface.text });
    }

    private static string LinkOf(Dictionary<long, Chapter> people, PersonalClanIdentity person) =>
        person != null && people.TryGetValue(person.id, out Chapter chapter) ? chapter.File : null;

    // 选人：世家收本朝宗室有王号的；列传收世系表上的后妃宗亲、本国的名将名臣、在本国做过官的。
    // 史官写过的先收，其次名将名臣、名望高的；每样至多规则里的篇数；同类按生年排
    private static (List<(PersonalClanIdentity, string)> houses, List<(PersonalClanIdentity, string)> lives) Cast(NationAnnals annals, Dictionary<long, Chapter> written, List<BookHouse> clansOf)
    {
        var clans = new HashSet<long>(annals.Reigns.Where(reign => reign.Identity != null).Select(reign => reign.Identity.specific_clan_id));
        var realms = new HashSet<string>(annals.Reigns.Where(reign => !string.IsNullOrWhiteSpace(reign.Identity?.kingdomName)).Select(reign => reign.Identity.kingdomName));
        if (annals.Kingdom?.data != null && !string.IsNullOrWhiteSpace(annals.Kingdom.data.name)) realms.Add(annals.Kingdom.data.name);
        long kingdomId = annals.Kingdom?.data != null ? annals.Kingdom.getID() : -1L;
        var talents = new Dictionary<long, TalentRecord>();
        foreach (TalentRecord talent in FamousTalentSystem.Alive().Concat(FamousTalentSystem.Fallen()))
            if (talent != null && talent.identity_id > 0 && (annals.EmpireId >= 0 && talent.empire_id == annals.EmpireId || kingdomId > 0 && talent.kingdom_id == kingdomId ||
                                                               realms.Contains(talent.realm_name ?? "")))
                talents[talent.identity_id] = talent;

        var houseCandidates = new List<(PersonalClanIdentity person, float score)>();
        var lifeCandidates = new List<(PersonalClanIdentity person, float score)>();
        float Score(PersonalClanIdentity person)
        {
            float score = 0f;
            if (ScribeArchive.Get(ScribeSources.KeyOf(person)) != null) score += 100000f;
            if (talents.ContainsKey(person.id)) score += 10000f;
            if (!string.IsNullOrWhiteSpace(person.fullOfficeName)) score += 1000f;
            return score + PersonView.Of(person).Renown;
        }
        // 世系表上的(后妃、皇子、只为连线画出来的祖先)
        var tree = new LineageTree(annals.Reigns.Select(reign => reign.Identity).ToList(), true);
        Dictionary<LineageTree.Node, PersonalClanIdentity> consorts = tree.AddKin(TreeRulers, 2);
        var onTree = new HashSet<long>(tree.All.Where(node => node.Identity != null).Select(node => node.Identity.id).Concat(consorts.Values.Select(person => person.id)));
        var seen = new HashSet<long>(written.Keys);
        foreach (SpecificClan clan in SpecificClanManager._specificClans.ToList())
        {
            if (clan == null) continue;
            bool royal = clans.Contains(clan.id);
            foreach (PersonalClanIdentity person in clan.SnapshotPeople())
            {
                if (person == null || seen.Contains(person.id)) continue;
                if (royal && !string.IsNullOrWhiteSpace(person.prince_title))
                {
                    seen.Add(person.id);
                    houseCandidates.Add((person, Score(person)));
                }
                else if (onTree.Contains(person.id) || talents.ContainsKey(person.id) ||
                         realms.Contains(person.kingdomName ?? "") && (!string.IsNullOrWhiteSpace(person.fullOfficeName) || ScribeArchive.Get(ScribeSources.KeyOf(person)) != null))
                {
                    seen.Add(person.id);
                    lifeCandidates.Add((person, Score(person) + (onTree.Contains(person.id) ? 5000f : 0f)));
                }
            }
        }
        // 族谱里找不到人的名将名臣(族谱清过)跳过
        ScribeRules rules = ScribeArchive.Rules;
        List<(PersonalClanIdentity person, string text)> houses = Choose(houseCandidates, rules.epub_houses), lives = Choose(lifeCandidates, rules.epub_lives);
        // 各世家世系表上的人一个不落(用户 2026-12-25 "世家的世系表里面的关键人物的所有历史")：不占篇数，只有逐年记事、小传表的也立
        var told = new HashSet<long>(written.Keys.Concat(houses.Select(item => item.person.id)).Concat(lives.Select(item => item.person.id)));
        foreach (PersonalClanIdentity person in clansOf.SelectMany(house => house.Members).Select(member => member.Person))
        {
            if (person == null || !told.Add(person.id)) continue;
            string text = LifeText(person);
            if (!string.IsNullOrWhiteSpace(text) || BookGazette.RecordsOf(annals, person).Count > 0 || BookGazette.FactsOf(annals, person).Count > 1) lives.Add((person, text));
        }
        return (houses, lives.OrderBy(item => LineageTree.Birth(item.person)).ThenBy(item => item.person.id).ToList());
    }

    private const int TreeRulers = 12;

    // 按分数挑出写得成传的，至多 cap 篇；自动成文要翻生平，试到 cap 的四倍为止
    private static List<(PersonalClanIdentity, string)> Choose(List<(PersonalClanIdentity person, float score)> candidates, int cap)
    {
        var picked = new List<(PersonalClanIdentity person, string text)>();
        int tries = 0;
        foreach ((PersonalClanIdentity person, float _) in candidates.OrderByDescending(item => item.score))
        {
            if (picked.Count >= cap || tries++ >= cap * 4) break;
            string text = LifeText(person);
            if (!string.IsNullOrWhiteSpace(text)) picked.Add((person, text));
        }
        return picked.OrderBy(item => LineageTree.Birth(item.person)).ThenBy(item => item.person.id).Select(item => (item.person, item.text)).ToList();
    }

    // 史官写的传，没有就自动成文
    private static string LifeText(PersonalClanIdentity person) =>
        ScribeArchive.Get(ScribeSources.KeyOf(person))?.text ?? BiographySystem.Compose(person) ?? "";

    private static NationAnnals AnnalsOf(string subject)
    {
        if (string.IsNullOrEmpty(subject) || subject.Length < 2 || !long.TryParse(subject.Substring(1), out long id)) return null;
        if (subject[0] == 'E')
        {
            Empire empire = ModClass.EMPIRE_MANAGER?.get(id);
            if (empire?.data != null) return NationAnnals.Of(empire);
            FallenEmpireRecord record = FallenEmpireRecords.Records?.FirstOrDefault(item => item != null && item.id == id);
            return record == null ? null : NationAnnals.Of(record);
        }
        if (subject[0] != 'K') return null;
        Kingdom kingdom = World.world?.kingdoms?.get(id);
        return kingdom == null ? null : NationAnnals.Of(kingdom);
    }

    // ───────── 表 ─────────
    // 世系表：君主双框朱书庙号(称号)，旁注第几位；名讳可点
    private static string Lineage(NationAnnals annals, Dictionary<long, Chapter> people, BookTrees trees)
    {
        var tree = new LineageTree(annals.Reigns.Select(reign => reign.Identity).ToList(), true);
        Dictionary<LineageTree.Node, BookTrees.Card> consorts = tree.AddKin(TreeRulers, 2).ToDictionary(pair => pair.Key,
            pair => new BookTrees.Card { Mark = LM.Get("annals_consort"), Name = Plain(pair.Value.name), Office = "", Link = LinkOf(people, pair.Value) });
        return trees.Draw(tree, node =>
        {
            AnnalsReign reign = node.Ruler && node.Order < annals.Reigns.Count ? annals.Reigns[node.Order] : null;
            string name = node.Identity?.name ?? reign?.Name ?? "";
            string mark = reign != null ? (reign.Current ? reign.Name : reign.Title) : LineageTree.AncestorTitle(node.Identity);
            // 没做过皇帝、身后追尊的父祖：旁注追尊
            string honored = reign == null && !string.IsNullOrWhiteSpace(node.Identity?.posthumous_name) && !OverallHelperFunc.IsEnglishLanguage() ? LM.Get("epub_honored") : null;
            if (reign != null && mark == name) mark = "";
            return new BookTrees.Card { Mark = Plain(mark), Name = Plain(name), Office = "", Link = LinkOf(people, node.Identity), Double = node.Ruler, Order = reign != null ? Ordinal(node.Order + 1) : honored };
        }, consorts, false, Ordinal) + $"<p class=\"note\">{Esc(LM.Get("epub_lineage_note"))}</p>";
    }

    // 世家世系表：历代宗子双框，右书世爵(没有的写第几代)，左书官职；做过官的族人接在谱上
    private static string HouseTree(BookHouse house, Dictionary<long, Chapter> people, BookTrees trees, BookFigures figures)
    {
        var tree = new LineageTree(house.Members.Select(member => member.Person).ToList(), true);
        return trees.Draw(tree, node =>
        {
            BookHouse.Member member = node.Ruler && node.Order < house.Members.Count ? house.Members[node.Order] : null;
            return new BookTrees.Card
            {
                Mark = Plain(member?.Mark ?? node.Identity?.granted_title), Name = Plain(member?.Name ?? node.Identity?.name), Office = Plain(member?.Office ?? node.Identity?.officeName),
                Link = LinkOf(people, node.Identity), Double = member?.Head == true
            };
        }, null, true, Ordinal) + $"<p class=\"note\">{Esc(LM.Get("epub_clan_note"))}</p>" + Lands(house, figures);
    }

    // 世家的田产(用户 2026-12-25 "世家的田产?")：在哪几座城、各占当地田地的几成
    private static string Lands(BookHouse house, BookFigures figures)
    {
        if (house.Lands.Count == 0) return "";
        // 满格照整数的十成：最大的不足一成时照一成
        var grid = new BookGrid { Look = BookLook.Bars, Full = Math.Max(10f, house.Lands.Max(land => land.share)) };
        foreach ((string city, float share, int rank) in house.Lands)
            grid.Rows.Add(new[] { new BookCell { Parts = { (Plain(city), -1L) }, Note = string.Format(LM.Get("epub_land_rank"), rank) }, new BookCell { Raw = true, Value = share, Parts = { (F(share) + "%", -1L) } } });
        return $"<h3>{Esc(LM.Get("epub_lands"))}</h3><p class=\"note\">{Esc(string.Format(LM.Get("epub_lands_note"), house.Lands.Count, F(house.Land)))}</p>" + figures.Draw(grid, 0);
    }

    // ───────── 志 ─────────
    // 能画的画成图(见 BookFigures)，画不成的照列
    private static string SheetBody(Chapter chapter, BookPlates plates, BookPlateData data, BookFigures figures)
    {
        var html = new StringBuilder(chapter.Sheet.Note.Length > 0 ? $"<p class=\"note\">{Esc(chapter.Sheet.Note)}</p>" : "");
        html.Append(plates.Lead(chapter.Sheet, data));
        for (int g = 0; g < chapter.Sheet.Grids.Count; g++)
        {
            BookGrid grid = chapter.Sheet.Grids[g];
            if (grid.Caption.Length > 0) html.Append($"<h3 id=\"g{g}\">{Esc(grid.Caption)}</h3>");
            html.Append(figures.Draw(grid, g) ?? Listed(grid, g, figures));
        }
        return html.ToString();
    }

    private static string Listed(BookGrid grid, int g, BookFigures figures)
    {
        var html = new StringBuilder("<table class=\"di\"><tr>");
        // 整栏都空的不列
        List<int> columns = Enumerable.Range(0, grid.Heads.Length).Where(i => i == 0 || grid.Rows.Any(row => i < row.Length && row[i].Parts.Count > 0)).ToList();
        foreach (int i in columns) html.Append($"<th>{Esc(grid.Heads[i])}</th>");
        html.Append("</tr>");
        for (int r = 0; r < grid.Rows.Count; r++)
        {
            html.Append(grid.Rows[r].Any(cell => cell.Place != null) ? $"<tr id=\"g{g}r{r}\">" : "<tr>");
            foreach (int i in columns)
            {
                BookCell cell = i < grid.Rows[r].Length ? grid.Rows[r][i] : "";
                bool prose = i == grid.Prose;
                html.Append(prose ? "<td class=\"pr\">" : grid.Prose >= 0 || i == 0 ? "<td class=\"nb\">" : "<td>").Append(prose ? figures.Weave(cell) : figures.Names(cell, i > 0)).Append("</td>");
            }
            html.Append("</tr>");
        }
        return html.Append("</table>").ToString();
    }

    // 人名、城名、国名各在哪一篇
    private static BookIndex IndexOf(NationAnnals annals, List<Chapter> chapters, Dictionary<long, Chapter> people)
    {
        var index = new BookIndex();
        if (annals == null) return index;
        foreach (AnnalsReign reign in annals.Reigns)
            if (LinkOf(people, reign.Identity) is { } own) index.Add(Plain(reign.Name), own);
        foreach (Chapter chapter in chapters)
        {
            if (chapter.Person != null) index.Add(Plain(chapter.Person.name), chapter.File);
            for (int g = 0; g < (chapter.Sheet?.Grids.Count ?? 0); g++)
            {
                BookGrid grid = chapter.Sheet.Grids[g];
                if (grid.Place != null) index.Add(grid.Place, $"{chapter.File}#g{g}");
                for (int r = 0; r < grid.Rows.Count; r++)
                    foreach (BookCell cell in grid.Rows[r])
                        if (cell.Place != null) index.Add(cell.Place, $"{chapter.File}#g{g}r{r}");
            }
        }
        return index;
    }

    // 传后的小传表(一行一项)与逐年记事
    private static string Appendix(NationAnnals annals, Chapter chapter, BookIndex index, Dictionary<long, Chapter> people, HashSet<string> seen)
    {
        var html = new StringBuilder();
        if (chapter.Person != null)
            foreach ((string label, string text, long person) in BookGazette.FactsOf(annals, chapter.Person))
                html.Append($"<p class=\"ji\"><span class=\"zan\">{Esc(label)}</span>　{(person > 0 && people.TryGetValue(person, out Chapter whose) ? $"<a class=\"ref\" href=\"{whose.File}\">{Esc(text)}</a>" : Esc(Digits(text)))}</p>");
        if (chapter.Records is not { Count: > 0 }) return html.ToString();
        html.Append($"<h3 class=\"nian\">{Esc(LM.Get(chapter.Person != null ? "epub_records" : "epub_annual"))}</h3>");
        string last = null;
        foreach ((string year, string text) in chapter.Records)
        {
            // 同一年的只在头一条写年份
            string shown = year == last ? "" : $"<span class=\"zan\">{Esc(Digits(year))}</span>　";
            last = year;
            html.Append($"<p class=\"ji\">{shown}{index.Weave(text, chapter.File, seen)}</p>");
        }
        return html.ToString();
    }

    // 帝系年表：世次、称号、名讳(可点)、与先君、在位、年号
    private static string Reigns(NationAnnals annals, Dictionary<long, Chapter> people)
    {
        int longest = Math.Max(1, annals.Reigns.Max(reign => reign.Years));
        var html = new StringBuilder("<table class=\"di\"><tr>");
        foreach (string head in new[] { "epub_th_order", "epub_th_title", "epub_th_name", "epub_th_kin", "epub_th_years", "epub_th_era", "epub_col_posthumous" })
            html.Append($"<th>{Esc(LM.Get(head))}</th>");
        html.Append("</tr>");
        // 追尊的父祖排在头一位做皇帝的子孙之前
        List<LineageTree.Node> honored = Honored(annals).ToList();
        void Before(int reign)
        {
            foreach (LineageTree.Node node in honored.Where(node => HeirOf(annals, node.Identity) == reign))
            {
                string whose = LinkOf(people, node.Identity), called = Esc(Plain(node.Identity.name));
                html.Append($"<tr><td>{Esc(LM.Get("epub_honored"))}</td><td>{Esc(Plain(node.Identity.posthumous_name))}</td><td>{(whose != null ? $"<a href=\"{whose}\">{called}</a>" : called)}</td><td></td><td></td><td></td><td></td></tr>");
            }
        }
        for (int i = 0; i < annals.Reigns.Count; i++)
        {
            Before(i);
            AnnalsReign reign = annals.Reigns[i];
            string link = LinkOf(people, reign.Identity), name = Esc(Plain(reign.Name));
            html.Append("<tr>")
                .Append($"<td>{Esc(Ordinal(i + 1))}</td>")
                .Append($"<td>{Esc(Plain(reign.Current ? LM.Get("scribe_fact_reigning") : reign.Title))}</td>")
                .Append(link != null ? $"<td><a href=\"{link}\">{name}</a></td>" : $"<td>{name}</td>")
                .Append($"<td>{Esc(Plain(reign.Relation))}</td>")
                .Append($"<td>{Esc(string.Format(LM.Get("epub_years"), Numeral(reign.Years)))}<div class=\"bb yr\" style=\"width:{F(Math.Max(2f, 100f * reign.Years / longest))}%\"></div></td>")
                .Append($"<td>{Esc(Plain(reign.Era))}</td>")
                .Append($"<td>{Esc(Plain(reign.Posthumous))}</td>")
                .Append("</tr>");
        }
        return html.Append("</table>").ToString();
    }

    // 头一位做皇帝的子孙是第几位(往上找五代)；找不到的排最前
    private static int HeirOf(NationAnnals annals, PersonalClanIdentity ancestor)
    {
        for (int i = 0; i < annals.Reigns.Count; i++)
        {
            PersonalClanIdentity person = annals.Reigns[i].Identity;
            for (int up = 0; up < 5 && person != null && person.father > 0; up++)
            {
                if (person.father == ancestor.id) return i;
                person = SpecificClanManager.getPerson(person.father);
            }
        }
        return 0;
    }

    private static IEnumerable<LineageTree.Node> Honored(NationAnnals annals) => new LineageTree(annals.Reigns.Select(reign => reign.Identity).ToList(), true).All
        .Where(node => !node.Ruler && !string.IsNullOrWhiteSpace(node.Identity?.posthumous_name)).OrderBy(LineageTree.FirstOrder).ThenBy(node => LineageTree.Birth(node.Identity));

    // ───────── 装订 ─────────
    // 图页的字照界面语言：汉字、韩文逐字竖题；界面或书名是西文的横题
    private static BookPlates Drafting(string title, BookStyle style) => new(title, style, !OverallHelperFunc.IsEnglishLanguage() && title.Any(character => character >= 0x1100), Numeral);

    private static byte[] Pack(string title, string author, string city, int year, string serial, List<Chapter> chapters, bool vertical, bool ai, BookPlateData data, BookStyle style, List<(string file, Task<byte[]> png)> letters = null,
        BookIndex index = null, Dictionary<long, Chapter> people = null, NationAnnals annals = null, BookPlates plates = null)
    {
        string lang = LanguageOf(title + string.Concat(chapters.Take(3).Select(chapter => chapter.Text ?? "")));
        bool cjk = lang.StartsWith("zh", StringComparison.Ordinal);
        // 横题左开的样式，正文也横排
        vertical &= cjk && style.Upright;
        string id = "urn:empirecraft:" + Hash(title + "|" + author + "|" + year).ToString("x8") + ":" + serial;

        var zip = new ZipWriter();
        zip.Add("mimetype", "application/epub+zip", false);
        zip.Add("META-INF/container.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<container version=\"1.0\" xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"><rootfiles>" +
            "<rootfile full-path=\"OEBPS/content.opf\" media-type=\"application/oebps-package+xml\"/></rootfiles></container>");
        // 封面只算像素，另开一条线程画
        Task<byte[]> cover = Task.Run(() => BookCover.Cover(title, style, Hash(title), data?.BadgePixels, data?.BadgeSize ?? 0));
        plates ??= Drafting(title, style);
        // 只有用印的文化钤印
        byte[] seal = style.Upright ? BookCover.Seal(author) : null;
        zip.Add("OEBPS/style.css", Dress(Style + BookFigures.Style, style).Replace("#1f2b3c", BookStyle.Hex(style.Base)));
        if (seal != null) zip.Add("OEBPS/seal.png", seal, false);

        var manifest = new StringBuilder();
        var spine = new StringBuilder();
        void Page(string file, string itemId, string xhtml, string properties = null, bool linear = true)
        {
            zip.Add("OEBPS/" + file, xhtml);
            manifest.Append($"<item id=\"{itemId}\" href=\"{file}\" media-type=\"application/xhtml+xml\"{(properties != null ? $" properties=\"{properties}\"" : "")}/>");
            if (linear) spine.Append($"<itemref idref=\"{itemId}\"/>");
        }

        // 封面；字形包写不出的(韩文)另题在图上
        bool lettered = BookCover.Letters(title);
        Page("cover.xhtml", "cover-page", Doc(LM.Get("epub_cover"), lang, true,
            "<div class=\"cover\">" + (lettered ? "<img src=\"cover.png\" alt=\"" + Esc(title) + "\"/>" : plates.CoverLeaf()) + "</div>", "cv"), lettered ? null : "svg");
        // 内封
        string printed = data?.Date is { Length: > 0 } date ? Digits(date) : year > 0 ? string.Format(LM.Get("epub_year"), Numeral(year)) : "";
        Page("fei.xhtml", "fei", Doc(LM.Get("epub_title_page"), lang, true, plates.TitleLeaf(
            author.Length > 0 || city.Length > 0 ? string.Format(LM.Get("epub_by_city"), city, author).Trim() : "", string.Format(LM.Get("epub_total"), Numeral(chapters.Count)),
            city.Length > 0 ? string.Format(LM.Get("epub_kept"), city) : "", printed.Length > 0 ? string.Format(LM.Get("epub_printed"), printed) : "",
            ai ? LM.Get("scribe_mark") : "", seal != null, data?.Badge), "nf"), "svg");
        // 目录
        var mulu = new StringBuilder($"<h1 class=\"juan\">{Esc(string.Format(LM.Get("epub_mulu"), title))}</h1><p class=\"zhuan\">{Esc(string.Format(LM.Get("epub_total"), Numeral(chapters.Count)))}</p><ol class=\"mu\">");
        var nav = new StringBuilder("<nav epub:type=\"toc\" id=\"toc\"><h1>" + Esc(title) + "</h1><ol>");
        var ncx = new StringBuilder();
        int play = 0;
        string lastSection = null;
        // 卷首图
        List<BookPlates.Plate> front = data == null ? new List<BookPlates.Plate>() : plates.Front(data);
        var frontSpine = new StringBuilder("<itemref idref=\"mulu\"/>");
        for (int i = 0; i < front.Count; i++)
        {
            string file = $"p{i + 1:00}.xhtml", name = front[i].Title;
            if (i == 0) mulu.Append($"<li class=\"sec\">{Esc(LM.Get("epub_sec_plates"))}</li>");
            mulu.Append($"<li><a href=\"{file}\">{Esc(name)}</a></li>");
            nav.Append($"<li><a href=\"{file}\">{Esc(name)}</a></li>");
            ncx.Append($"<navPoint id=\"p{++play}\" playOrder=\"{play}\"><navLabel><text>{Esc(name)}</text></navLabel><content src=\"{file}\"/></navPoint>");
            Page(file, "plate" + (i + 1), Doc(name, lang, true, front[i].Svg, "nf"), "svg", false);
            frontSpine.Append($"<itemref idref=\"plate{i + 1}\"/>");
        }
        var ordinals = new Dictionary<string, int>();
        foreach (Chapter chapter in chapters)
        {
            ordinals[chapter.Section] = ordinals.TryGetValue(chapter.Section, out int n) ? n + 1 : 1;
            string heading = Heading(chapter, ordinals[chapter.Section], chapters.Count(other => other.Section == chapter.Section));
            if (chapter.Section != lastSection)
            {
                mulu.Append($"<li class=\"sec\">{Esc(LM.Get("epub_sec_" + chapter.Section))}</li>");
                lastSection = chapter.Section;
            }
            string juan = string.Format(LM.Get("epub_juan_no"), Numeral(chapter.Juan));
            mulu.Append($"<li><a href=\"{chapter.File}\">{Esc(heading)}</a><span class=\"no\">　{Esc(juan)}</span></li>");
            nav.Append($"<li><a href=\"{chapter.File}\">{Esc(juan + " " + heading)}</a></li>");
            ncx.Append($"<navPoint id=\"p{++play}\" playOrder=\"{play}\"><navLabel><text>{Esc(juan + " " + heading)}</text></navLabel><content src=\"{chapter.File}\"/></navPoint>");
            string head = string.Format(LM.Get("epub_juan"), title, Numeral(chapter.Juan));
            var body = new StringBuilder();
            if (chapter.Across)
            {
                body.Append($"<div class=\"tb\"><h2>{Esc(heading)}</h2>{Dress(chapter.Body, style)}</div>");
                Page(chapter.File, "c" + chapter.Juan, Doc(heading, lang, true, body.ToString()), chapter.Body.Contains("<svg") ? "svg" : null);
                continue;
            }
            body.Append($"<h1 class=\"juan\">{Esc(head)}</h1><h2 class=\"pian\">{Esc(heading)}</h2>");
            if (author.Length > 0) body.Append($"<p class=\"zhuan\">{Esc(string.Format(LM.Get("epub_by"), author))}</p>");
            // 本纪题额
            string opening = data != null && chapter.Reign >= 0 && chapter.Reign < data.Reigns.Count ? plates.Opening(data.Reigns[chapter.Reign], Nth(data, chapter.Reign), chapter.File, vertical) : null;
            if (opening != null) body.Append(opening);
            string domain = opening != null ? plates.Domain(data.Reigns[chapter.Reign], data.LandView, chapter.File, vertical) : null;
            if (domain != null) body.Append(domain);
            var seen = new HashSet<string>();
            body.Append(Paragraphs(chapter.Text, cjk, line => index == null ? Esc(line) : index.Weave(line, chapter.File, seen)));
            if (index != null) body.Append(Appendix(annals, chapter, index, people, seen));
            body.Append($"<p class=\"wei\">{Esc(head)}</p>");
            Page(chapter.File, "c" + chapter.Juan, Doc(heading, lang, !vertical, body.ToString()), opening != null ? "svg" : null);
        }
        mulu.Append("</ol>");
        nav.Append("</ol></nav>");
        for (int i = 0; i < plates.Images.Count; i++)
        {
            zip.Add("OEBPS/" + plates.Images[i].file, plates.Images[i].png, false);
            manifest.Append($"<item id=\"img{i + 1}\" href=\"{plates.Images[i].file}\" media-type=\"image/png\"/>");
        }
        int layer = 0;
        foreach ((string file, Task<byte[]> png) in plates.Layers.Concat(letters ?? new List<(string file, Task<byte[]> png)>()))
        {
            zip.Add("OEBPS/" + file, png.Result, false);
            manifest.Append($"<item id=\"layer{++layer}\" href=\"{file}\" media-type=\"image/png\"/>");
        }
        // 目录页、卷首图排在封面、内封之后、正文之前(spine 里按插入先后，这里另插)
        string muluPage = Doc(LM.Get("epub_mulu_short"), lang, !vertical, mulu.ToString());
        zip.Add("OEBPS/mulu.xhtml", muluPage);
        manifest.Append("<item id=\"mulu\" href=\"mulu.xhtml\" media-type=\"application/xhtml+xml\"/>");
        string spineText = spine.ToString();
        int afterFei = spineText.IndexOf("<itemref idref=\"fei\"/>", StringComparison.Ordinal) + "<itemref idref=\"fei\"/>".Length;
        spineText = spineText.Insert(afterFei, frontSpine.ToString());
        zip.Add("OEBPS/nav.xhtml", Doc(title, lang, true, nav.ToString()));
        manifest.Append("<item id=\"nav\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\" properties=\"nav\"/>");
        zip.Add("OEBPS/toc.ncx",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<ncx xmlns=\"http://www.daisy.org/z3986/2005/ncx/\" version=\"2005-1\"><head>" +
            $"<meta name=\"dtb:uid\" content=\"{Esc(id)}\"/></head><docTitle><text>{Esc(title)}</text></docTitle><navMap>{ncx}</navMap></ncx>");
        manifest.Append("<item id=\"ncx\" href=\"toc.ncx\" media-type=\"application/x-dtbncx+xml\"/>");
        manifest.Append("<item id=\"css\" href=\"style.css\" media-type=\"text/css\"/>");
        manifest.Append("<item id=\"cover-image\" href=\"cover.png\" media-type=\"image/png\" properties=\"cover-image\"/>");
        if (seal != null) manifest.Append("<item id=\"seal\" href=\"seal.png\" media-type=\"image/png\"/>");
        zip.Add("OEBPS/cover.png", cover.Result, false);
        string modified = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", global::System.Globalization.CultureInfo.InvariantCulture);
        zip.Add("OEBPS/content.opf",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<package xmlns=\"http://www.idpf.org/2007/opf\" version=\"3.0\" unique-identifier=\"bookid\"" + $" xml:lang=\"{lang}\">" +
            "<metadata xmlns:dc=\"http://purl.org/dc/elements/1.1/\">" +
            $"<dc:identifier id=\"bookid\">{Esc(id)}</dc:identifier><dc:title>{Esc(title)}</dc:title><dc:language>{lang}</dc:language>" +
            (author.Length > 0 ? $"<dc:creator>{Esc(author)}</dc:creator>" : "") +
            $"<dc:publisher>EmpireCraft</dc:publisher><meta property=\"dcterms:modified\">{modified}</meta><meta name=\"cover\" content=\"cover-image\"/>" +
            $"</metadata><manifest>{manifest}</manifest>" +
            $"<spine toc=\"ncx\"{(vertical ? " page-progression-direction=\"rtl\"" : "")}>{spineText}</spine></package>");
        return zip.ToArray();
    }

    // 本朝第几世
    private static int Nth(BookPlateData data, int reign)
    {
        int nth = 1;
        while (reign > 0 && data.Reigns[reign - 1].Dynasty == data.Reigns[reign].Dynasty)
        {
            reign--;
            nth++;
        }
        return nth;
    }

    // 篇题：本纪、世家、列传加"第几"，表也是；叙传、只有一篇的单用题目
    private static string Heading(Chapter chapter, int order, int count) =>
        chapter.Section == Preface || count <= 1 && chapter.Section != Table ? chapter.Title : string.Format(LM.Get("epub_ordinal"), chapter.Title, Ordinal(order));

    // 正文：一段一行；头一字朱书放大(汉字书)，"史臣曰"开头的朱书
    private static string Paragraphs(string text, bool initial, Func<string, string> weave)
    {
        var html = new StringBuilder();
        foreach (string raw in (text ?? "").Replace("\r", "").Split('\n'))
        {
            string line = Plain(raw).Trim().TrimStart('　');
            if (line.Length == 0) continue;
            string remark = ScribeRules.Remarks.FirstOrDefault(word => line.StartsWith(word, StringComparison.Ordinal));
            if (remark != null) html.Append($"<p class=\"lun\"><span class=\"zan\">{Esc(line.Substring(0, remark.Length))}</span>{weave(line.Substring(remark.Length))}</p>");
            else if (initial && html.Length == 0 && line[0] >= 0x3400 && line[0] <= 0x9FFF) html.Append($"<p><span class=\"da\">{line[0]}</span>{weave(line.Substring(1))}</p>");
            else html.Append($"<p>{weave(line)}</p>");
        }
        return html.ToString();
    }

    private static string Doc(string title, string lang, bool across, string body, string bodyClass = null) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE html>\n" +
        $"<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\" xml:lang=\"{lang}\" lang=\"{lang}\"{(across ? " class=\"h\"" : "")}>" +
        $"<head><meta charset=\"utf-8\"/><title>{Esc(title)}</title><link rel=\"stylesheet\" type=\"text/css\" href=\"style.css\"/></head><body{(bodyClass != null ? $" class=\"{bodyClass}\"" : "")}>{body}</body></html>";

    // 样式表、世系表里的纸色、朱色换成这种文化的
    private static string Dress(string text, BookStyle style) =>
        text.Replace("#f4ecd8", style.Paper).Replace("#8a2a1c", style.Accent).Replace("#a5291f", style.Accent).Replace("#fbf5e6", style.Card).Replace("#e8dcc0", style.Card);

    // 竖排为本，横排的页(表、封面、英文书)html 带 h
    private const string Style =
        "html{writing-mode:vertical-rl;-epub-writing-mode:vertical-rl;-webkit-writing-mode:vertical-rl}\n" +
        "html.h{writing-mode:horizontal-tb;-epub-writing-mode:horizontal-tb;-webkit-writing-mode:horizontal-tb}\n" +
        "body{font-family:\"Songti TC\",\"Songti SC\",\"STSong\",\"SimSun\",\"Noto Serif CJK TC\",\"Noto Serif CJK SC\",\"Source Han Serif\",serif;line-height:1.9;margin:0;padding:1.4em 1.2em;color:#1d1a16;background:#f4ecd8}\n" +
        "p{margin:0;text-indent:0;text-align:justify}\n" +
        "html.h p{text-indent:2em}\n" +
        "h1,h2{font-weight:normal;font-size:1em;margin:0}\n" +
        ".juan{margin-left:.3em;letter-spacing:.06em}\n" +
        ".pian{padding-top:2em;margin-left:.3em}\n" +
        "html.h .pian{padding-top:0;padding-left:2em;margin:.2em 0 .6em}\n" +
        "p.zhuan{text-align:end;margin-left:1.1em;color:#4a3f33;text-indent:0}\n" +
        "html.h p.zhuan{margin:0 0 .8em}\n" +
        ".zan{color:#8a2a1c}\n" +
        "p.wei{margin-right:1.2em;letter-spacing:.06em;text-indent:0}\n" +
        "html.h p.wei{margin:1em 0 0}\n" +
        "ol.mu{list-style:none;margin:0;padding:0}\n" +
        "ol.mu li{margin-left:.15em}\n" +
        "ol.mu a{color:inherit;text-decoration:none}\n" +
        "ol.mu .no{color:#7a6a55}\n" +
        "ol.mu li.sec{color:#8a2a1c;margin-left:.9em}\n" +
        "html.h ol.mu li.sec{margin:.6em 0 .2em}\n" +
        "body.cv,body.nf{padding:0}\n" +
        "body.cv{background:#1f2b3c}\n" +
        ".cover{text-align:center;margin:0;padding:0}\n" +
        ".cover img{display:block;margin:0 auto;max-width:100%;max-height:100vh}\n" +
        "svg.fei,svg.plate,svg.cov{display:block;margin:0 auto;width:100%;height:auto;max-height:80vh;page-break-inside:avoid;break-inside:avoid}\n" +
        "svg.op{display:block;width:100%;max-width:36em;height:auto;margin:.6em auto 1em;page-break-inside:avoid;break-inside:avoid}\n" +
        "svg.up{width:auto;max-width:none;height:40em;max-height:80vh;margin:0 .6em 0 1em}\n" +
        "svg.mp{display:block;width:100%;max-width:36em;height:auto;margin:.6em auto 1em;page-break-inside:avoid;break-inside:avoid}\n" +
        "svg.upmp{width:auto;max-width:none;height:28em;max-height:70vh;margin:0 .8em 0 1em}\n" +
        "a.ref{color:inherit;text-decoration:none;border-bottom:1px solid #b9a888}\n" +
        "h3{font-weight:normal;font-size:1.05em;margin:0;color:#8a2a1c}\n" +
        "h3.nian{margin-right:1em;margin-left:.3em}\n" +
        "html.h h3{margin:1.1em 0 .4em}\n" +
        "p.ji,html.h p.ji{text-indent:0;font-size:.92em}\n" +
        ".da{color:#a5291f;font-size:1.7em;line-height:1}\n" +
        ".tb{font-size:15px}\n" +
        ".tb h2{font-size:1.3em;text-align:center;margin:.2em 0 .6em;letter-spacing:.3em}\n" +
        ".tb svg{width:100%;height:auto;display:block;margin:.4em 0}\n" +
        ".tb svg.tree{max-height:76vh;page-break-inside:avoid;break-inside:avoid}\n" +
        "table.di{border-collapse:collapse;width:100%;margin-top:.8em;font-size:.9em}\n" +
        "table.di th,table.di td{border:1px solid #9b8a6c;padding:.15em .3em;text-align:center}\n" +
        "table.di th{color:#5a4632;font-weight:normal;background:#e8dcc0}\n" +
        "table.di td.pr{text-align:left}\n" +
        "table.di td.nb{white-space:nowrap}\n" +
        ".tb h3{text-align:center;page-break-after:avoid;break-after:avoid}\n" +
        "table.di a{color:#1d1a16;text-decoration:none;border-bottom:1px solid #b9a888}\n" +
        ".tb h2,.tb p.note{page-break-after:avoid;break-after:avoid}\n" +
        ".tb p.note{color:#7a6a55;font-size:.85em;text-align:center;text-indent:0}\n" +
        "nav ol{list-style:none}\n";

    // ───────── 零碎 ─────────
    private static string Ordinal(int n) => Numeral(n);

    // 卷数、年数：汉字界面写成一、十二、一百零五、二千零五(竖排里阿拉伯数字会横躺)；上万的逐位写
    private static string Numeral(int n)
    {
        if (!Chinese || n < 0) return n.ToString();
        if (n == 0) return "零";
        const string digits = "〇一二三四五六七八九";
        string plain = n.ToString();
        if (n >= 10000) return string.Concat(plain.Select(character => digits[character - '0']));
        string[] units = { "", "十", "百", "千" };
        var text = new StringBuilder();
        bool gap = false;
        for (int i = 0; i < plain.Length; i++)
        {
            int digit = plain[i] - '0';
            if (digit == 0)
            {
                gap = true;
                continue;
            }
            if (gap && text.Length > 0) text.Append('零');
            gap = false;
            text.Append(digits[digit]).Append(units[plain.Length - 1 - i]);
        }
        string result = text.ToString();
        return result.StartsWith("一十", StringComparison.Ordinal) ? result.Substring(1) : result;
    }

    private static bool Chinese => LocalizedTextManager.instance?.language is "cz" or "ch"; // 韩语书用阿拉伯数字

    // 汉字占一半以上算中文书；繁体界面标 zh-Hant
    private static string LanguageOf(string text)
    {
        int cjk = 0, letters = 0;
        foreach (char character in text ?? "")
        {
            if (character >= 0x3400 && character <= 0x9FFF) cjk++;
            else if (char.IsLetter(character)) letters++;
        }
        if (KoreanReading.Active) return "ko";
        if (cjk == 0 || cjk < letters) return "en";
        return LocalizedTextManager.instance?.language == "ch" ? "zh-Hant" : "zh-Hans";
    }

    // 韩语界面导出的书也把汉字名转成韩文读音、助词定形；名字里的窄空格同界面一样不显示
    // 西文两段之间的窄空格换成普通空格：阅读器里窄得像连写，图页量字宽也会算错
    internal static string Plain(string text) =>
        global::System.Text.RegularExpressions.Regex.Replace(NameGap.Hide(KoreanReading.Display(TerminalIntel.Strip(text ?? "").Trim())), "[ \u2006\u2009\u200A]*[\u2006\u2009\u200A][ \u2006\u2009\u200A]*", " ")
            // 官职"清 | 兵部尚书"：书里连着写
            .Replace(" | ", OverallHelperFunc.IsEnglishLanguage() ? " " : "");

    // 纪年里的数字：汉字书写成汉字(咸宝5年 → 咸宝五年)
    private static string Digits(string text) => global::System.Text.RegularExpressions.Regex.Replace(text, "[0-9]+", match => int.TryParse(match.Value, out int n) ? Numeral(n) : match.Value);

    internal static string Esc(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var builder = new StringBuilder(text.Length + 8);
        foreach (char character in text)
        {
            switch (character)
            {
                case '&': builder.Append("&amp;"); break;
                case '<': builder.Append("&lt;"); break;
                case '>': builder.Append("&gt;"); break;
                case '"': builder.Append("&quot;"); break;
                default:
                    // XML 1.0 不收的控制字符丢掉
                    if (character >= 0x20 || character is '\t' or '\n') builder.Append(character);
                    break;
            }
        }
        return builder.ToString();
    }

    private static string F(float value) => value.ToString("0.#", global::System.Globalization.CultureInfo.InvariantCulture);

    // FNV-1a：同一部书每回同样的封面花纹与编号(string.GetHashCode 各运行环境不一样)
    private static uint Hash(string text)
    {
        uint hash = 2166136261u;
        foreach (char character in text ?? "")
        {
            hash ^= character;
            hash *= 16777619u;
        }
        return hash;
    }
}
