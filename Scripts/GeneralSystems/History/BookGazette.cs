using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.EmpireLaw;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 书册里各表各志的材料(见 BookSheet)：只写这一朝，以它在位的年月为限(用户 2026-12-25 "就围绕当时那个朝代的")。
// 后妃皇子、封爵、名臣、大事四表；地理、职官、典章、礼、兵、邦交、艺文、刑法八志。能画的都画成图(见 BookFigures)。
// 户口、官员这些只有眼下的数，注明是修书时的情形，已亡的朝代不写。读世界对象，只在主线程调
public static class BookGazette
{
    private static ScribeRules Rules => ScribeArchive.Rules;
    private static double Now => World.world.getCurWorldTime();

    private sealed class Reach
    {
        public NationAnnals Annals;
        public Empire Empire;
        // 还在的朝廷；已亡的为空
        public Kingdom Core;
        public double From, To;
        public HashSet<string> Realms = new();
        public readonly Dictionary<object, PlateImage> Badges = new();
        public bool Living => Core != null;
        public bool Covers(double time) => time >= From - 1d && time <= To + 1d;
    }

    public static List<BookSheet> Of(NationAnnals annals)
    {
        var sheets = new List<BookSheet>();
        _years.Clear();
        if (annals == null || annals.Reigns.Count == 0) return sheets;
        Kingdom core = annals.Fallen == null && annals.Kingdom?.data != null && !annals.Kingdom.isRekt() ? annals.Kingdom : null;
        var reach = new Reach
        {
            Annals = annals, Core = core, Empire = annals.EmpireId >= 0L ? ModClass.EMPIRE_MANAGER?.get(annals.EmpireId) : null, From = annals.TimeAt(0f),
            To = annals.Fallen is { fallen_at: >= 0d } fallen ? fallen.fallen_at : Now,
            Realms = new HashSet<string>(annals.Reigns.Select(reign => reign.Identity?.kingdomName).Append(core?.data.name).Where(name => !string.IsNullOrWhiteSpace(name)))
        };
        void Add(string what, bool table, string title, string note, Action<Reach, BookSheet> fill)
        {
            var sheet = new BookSheet { Table = table, Title = LM.Get(title), Note = note == null ? "" : LM.Get(note) };
            // 一篇取不到不连累别的
            try
            {
                fill(reach, sheet);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft] 书册 {what}: {exception.Message}");
            }
            sheet.Grids.RemoveAll(grid => grid.Rows.Count == 0);
            if (!sheet.Empty) sheets.Add(sheet);
        }
        Add("后妃皇子", true, "epub_sheet_family", null, Family);
        Add("封爵", true, "epub_sheet_peers", null, Peers);
        Add("名臣", true, "epub_sheet_talents", null, Talents);
        Add("大事", true, "epub_sheet_events", null, Events);
        if (reach.Living) Add("地理", false, "epub_sheet_places", "epub_note_now", Places);
        if (reach.Living) Add("职官", false, "epub_sheet_offices", "epub_note_now", Offices);
        Add("典章", false, "epub_sheet_institutions", null, Institutions);
        Add("礼", false, "epub_sheet_rites", null, Rites);
        Add("兵", false, "epub_sheet_wars", null, Wars);
        Add("邦交", false, "epub_sheet_realms", null, Realms);
        Add("艺文", false, "epub_sheet_books", null, Books);
        if (reach.Living) Add("刑法", false, "epub_sheet_cases", "epub_note_cases", Cases);
        return sheets;
    }

    // ───────── 零碎 ─────────
    private static string C(string text) => BookEpub.Plain(text ?? "");

    private static BookGrid Grid(BookSheet sheet, string caption, int prose, params string[] heads) => Grid(sheet, BookLook.Table, caption, prose, heads);

    private static BookGrid Grid(BookSheet sheet, BookLook look, string caption, int prose, params string[] heads)
    {
        var grid = new BookGrid { Look = look, Caption = C(caption), Prose = prose, Heads = heads.Select(LM.Get).ToArray() };
        sheet.Grids.Add(grid);
        return grid;
    }

    private static BookCell Man(PersonalClanIdentity person, string prefix = "") => person == null ? "" : BookCell.Of(C(prefix + person.name), person.id);

    // 条形的一格：长短照 value，字写在条后
    private static BookCell Bar(float value, string text) => new() { Raw = true, Value = value, Parts = { (text, -1L) } };

    // 各国各省的旗徽；一本书里只画头几十面
    private const int Badges = 40;

    private static PlateImage Badge(Reach reach, Kingdom kingdom, FlagEntry flag = null)
    {
        bool living = kingdom?.data != null && !kingdom.isRekt();
        if (!living && flag == null) return null;
        object key = living ? kingdom : flag;
        if (reach.Badges.TryGetValue(key, out PlateImage badge)) return badge;
        return reach.Badges.Count >= Badges ? null : reach.Badges[key] = BookPlateSource.Cut(living ? KingdomFlagSystem.BadgeImageOf(kingdom) : KingdomFlagSystem.BadgeImageOf(flag));
    }

    // 一省自己的徽；跟国徽一样的不画，免得满页同一枚
    private static PlateImage OwnBadge(Reach reach, Kingdom part)
    {
        PlateImage badge = Badge(reach, part), realm = part == reach.Core ? null : Badge(reach, reach.Core);
        return badge != null && realm != null && badge.Png.SequenceEqual(realm.Png) ? null : badge;
    }

    private static string Reigning(AnnalsReign reign) => C(reign.Current || string.IsNullOrWhiteSpace(reign.Title) ? reign.Name : reign.Title);

    // 按月记住：一本书里同一个月要写几百回，推年号又要翻记事
    private static readonly Dictionary<(NationAnnals, long), string> _years = new();

    private static string When(NationAnnals annals, double time)
    {
        if (time < 0d) return "";
        (NationAnnals, long) key = (annals, (long)(time / 5d));
        return _years.TryGetValue(key, out string year) ? year : _years[key] = C(ScribeContext.YearAt(annals, time));
    }

    // 谱上写的日子改写本朝的年号；开局以前的(负数年)不写
    private static string DayYear(NationAnnals annals, string date)
    {
        date = (date ?? "").Trim();
        if (date.Length == 0 || date[0] == '-') return "";
        return HistoryDateFormatter.TryParseTime(date, out double time) ? When(annals, time) : C(HistoryDateFormatter.GetYear(-1d, date));
    }

    private static string Life(NationAnnals annals, PersonalClanIdentity person)
    {
        string born = DayYear(annals, person.birthday), died = person.is_alive ? "" : DayYear(annals, person.deathday);
        return born.Length + died.Length == 0 ? "" : born + "—" + died;
    }

    // ───────── 表 ─────────
    private static void Family(Reach reach, BookSheet sheet)
    {
        BookGrid grid = Grid(sheet, BookLook.Family, "", -1, "epub_col_ruler", "epub_col_consorts", "epub_col_sons", "epub_col_daughters");
        var told = new HashSet<long>();
        var rulers = new HashSet<long>(reach.Annals.Reigns.Where(reign => reign.Identity != null).Select(reign => reign.Identity.id));
        foreach (AnnalsReign reign in reach.Annals.Reigns)
        {
            PersonalClanIdentity self = reign.Identity;
            if (self == null || !told.Add(self.id) || reign.Record?.is_republic == true) continue;
            IEnumerable<long> wives = new[] { self.lover.identity }.Concat((self.concubines ?? new List<(long, long)>()).Select(pair => pair.Item2));
            List<PersonalClanIdentity> children = SpecificClanManager.getChildren(self).Select(pair => pair.Item2).Where(child => child != null).OrderBy(LineageTree.Birth).ToList();
            BookCell Many(IEnumerable<PersonalClanIdentity> people)
            {
                var cell = new BookCell();
                foreach (PersonalClanIdentity person in people.Where(person => person != null && !string.IsNullOrWhiteSpace(person.name)).Take(24))
                    cell.Parts.Add((C(string.IsNullOrWhiteSpace(person.prince_title) ? person.name : OverallHelperFunc.JoinNameParts(person.prince_title, person.name)), person.id));
                return cell;
            }
            BookCell consorts = Many(wives.Where(id => id > 0).Distinct().Select(SpecificClanManager.getPerson)), sons = Many(children.Where(child => child.sex == ActorSex.Male)),
                daughters = Many(children.Where(child => child.sex == ActorSex.Female));
            if (consorts.Parts.Count + sons.Parts.Count + daughters.Parts.Count == 0) continue;
            // 只有做了皇帝的儿子的，世系表上都画着
            if (consorts.Parts.Count + daughters.Parts.Count == 0 && sons.Parts.All(son => rulers.Contains(son.person))) continue;
            grid.Rows.Add(new[] { BookCell.Of(Reigning(reign), self.id), consorts, sons, daughters });
        }
    }

    private static void Peers(Reach reach, BookSheet sheet)
    {
        BookGrid grid = Grid(sheet, BookLook.Cards, "", -1);
        var rulers = new HashSet<long>(reach.Annals.Reigns.Where(reign => reign.Identity != null).Select(reign => reign.Identity.id));
        var found = new List<(PersonalClanIdentity person, string title, int rank)>();
        foreach (SpecificClan clan in SpecificClanManager._specificClans.ToList())
            foreach (PersonalClanIdentity person in clan?.SnapshotPeople() ?? Array.Empty<PersonalClanIdentity>())
            {
                if (person == null || rulers.Contains(person.id) || string.IsNullOrWhiteSpace(person.name)) continue;
                if (!reach.Realms.Contains(person.kingdomName ?? "") && !(reach.Annals.EmpireId >= 0L && person.granted_empire_id == reach.Annals.EmpireId)) continue;
                bool prince = !string.IsNullOrWhiteSpace(person.prince_title), granted = !string.IsNullOrWhiteSpace(person.granted_title);
                string title = prince ? person.prince_title : granted ? person.granted_title : person.ownedTitleNames?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));
                if (!string.IsNullOrWhiteSpace(title)) found.Add((person, title, prince ? 0 : granted ? 1 : 2));
            }
        foreach ((PersonalClanIdentity person, string title, int _) in found.OrderBy(item => item.rank).ThenBy(item => LineageTree.Birth(item.person)).Take(Rules.epub_rows))
            grid.Rows.Add(new BookCell[] { C(title), Man(person) });
    }

    private static void Talents(Reach reach, BookSheet sheet)
    {
        BookGrid grid = Grid(sheet, BookLook.Bars, LM.Get("epub_talents_fame"), -1);
        long realm = reach.Annals.Kingdom?.data?.id ?? -1L;
        foreach (TalentRecord talent in FamousTalentSystem.Alive().Concat(FamousTalentSystem.Fallen())
                     .Where(talent => talent != null && reach.Covers(talent.founded_at) && (reach.Annals.EmpireId >= 0L ? talent.empire_id == reach.Annals.EmpireId : talent.kingdom_id == realm))
                     .OrderByDescending(talent => talent.fame).ThenByDescending(talent => talent.rank).Take(Rules.epub_rows / 2))
        {
            BookCell name = BookCell.Of(C(talent.name), talent.identity_id);
            name.Mark = talent.kind == TalentKind.General ? NationAnnals.War : NationAnnals.Institution;
            name.Note = C(string.IsNullOrWhiteSpace(talent.post) ? FamousTalentSystem.TitleText(talent) : talent.post);
            grid.Rows.Add(new[] { name, Bar(talent.fame, C(FamousTalentSystem.RankName(talent.rank))) });
        }
    }

    // 各省互相驰援、奉诏勤王、就地征粮这些例行的事一年几十条，不进书
    private static readonly string[] Routine = { "member_aid_neighbour_history", "member_aid_center_history", "war_forage_ordered" };

    // text 是不是照这句文案写的({0} 处任填)；文案只剩一两个字的不认
    private static bool Follows(string text, string template)
    {
        string[] parts = global::System.Text.RegularExpressions.Regex.Split(template ?? "", @"\{\d+\}").Select(part => part.Trim()).Where(part => part.Length > 0).ToArray();
        int at = 0;
        if (parts.Sum(part => part.Length) < 4) return false;
        foreach (string part in parts)
        {
            at = text.IndexOf(part, at, StringComparison.Ordinal);
            if (at < 0) return false;
            at += part.Length;
        }
        return true;
    }

    // 剧本前史里"在位：某年—某年"那样的条目，帝系年表已经写了
    private static bool Telling(AnnalsEvent item)
    {
        string trite = LM.Get("world_map_history_reign").Split('{')[0];
        return item.Text.Length > 0 && !Routine.Any(key => Follows(item.Text, LM.Get(key))) && (trite.Length < 2 || !item.Text.StartsWith(trite, StringComparison.Ordinal));
    }

    private static BookCell Dated(string year, string kind)
    {
        BookCell cell = year;
        cell.Mark = kind;
        return cell;
    }

    // 同一年接连设的几省并成一条
    private const int Together = 3;

    private static List<(AnnalsReign reign, AnnalsEvent item)> Gather(List<(AnnalsReign reign, AnnalsEvent item)> all)
    {
        var form = new global::System.Text.RegularExpressions.Regex("^" + global::System.Text.RegularExpressions.Regex.Replace(global::System.Text.RegularExpressions.Regex.Escape(LM.Get("empire_division_log")).Replace(@"\ ", @"\s*"),
            @"\\\$(\w+)\\?\$", match => match.Groups[1].Value == "division" ? "(?<division>.+?)" : ".+?") + "$");
        var gathered = new List<(AnnalsReign reign, AnnalsEvent item)>();
        foreach (var year in all.Select(pair => (pair.reign, pair.item, found: form.Match(pair.item.Text))).GroupBy(pair => (pair.reign, pair.item.Era)))
        {
            List<string> divisions = year.Where(pair => pair.found.Success).Select(pair => pair.found.Groups["division"].Value.Trim()).Distinct().ToList();
            bool told = false;
            foreach (var pair in year)
            {
                if (divisions.Count < Together || !pair.found.Success) gathered.Add((pair.reign, pair.item));
                else if (!told)
                {
                    told = true;
                    gathered.Add((pair.reign, new AnnalsEvent { At = pair.item.At, Era = pair.item.Era, Month = pair.item.Month, Kind = pair.item.Kind, Time = pair.item.Time, Text = string.Format(LM.Get("epub_divided"), string.Join(LM.Get("list_separator"), divisions)) }));
                }
            }
        }
        return gathered;
    }

    // 挑要紧的事，一条一行；写着哪一年
    private static void Tell(Reach reach, BookGrid grid, string kind, int most)
    {
        List<(AnnalsReign reign, AnnalsEvent item)> all = Gather(reach.Annals.Reigns.SelectMany(reign => reign.Events.Select(item => (reign, item)))
            .Where(pair => Telling(pair.item) && (kind == null || pair.item.Kind == kind)).ToList());
        List<int> weights = Rules.Weigh(all.Select(pair => new ScribeFact { Kind = pair.item.Kind, Text = pair.item.Text, Cities = pair.item.Gained.Count + pair.item.Lost.Count }).ToList());
        foreach (int i in ScribeRules.Pick(weights, most, most)) grid.Rows.Add(new[] { Dated(C(all[i].item.Era), all[i].item.Kind), BookCell.Of(Reigning(all[i].reign), all[i].reign.Identity?.id ?? -1L), C(all[i].item.Text) });
    }

    private static void Events(Reach reach, BookSheet sheet) => Tell(reach, Grid(sheet, BookLook.Moments, "", 2), null, Rules.epub_events);

    // ───────── 志 ─────────
    // 一省(行省、藩镇、属国)一张：治所打头，户口多的在前
    private static void Places(Reach reach, BookSheet sheet)
    {
        sheet.Lead = BookLead.Provinces;
        IEnumerable<City> cities = reach.Annals.EmpireId >= 0L ? reach.Empire?.cities_list ?? new List<City>() : reach.Core.cities;
        List<IGrouping<Kingdom, City>> parts = cities.Where(city => city?.data != null && !city.isRekt() && city.kingdom?.data != null).GroupBy(city => city.kingdom)
            .OrderByDescending(group => group.Key == reach.Core).ThenByDescending(group => group.Count()).ToList();
        if (parts.Count == 0) return;
        if (parts.Count > 1)
        {
            BookGrid shares = Grid(sheet, BookLook.Bars, LM.Get("epub_places_shares"), -1);
            foreach (IGrouping<Kingdom, City> part in parts.OrderByDescending(group => group.Sum(city => city.getPopulationPeople())))
            {
                BookCell name = C(part.Key.GetKingdomFullName());
                name.Image = OwnBadge(reach, part.Key);
                name.Note = string.Format(LM.Get("epub_n_cities"), part.Count());
                shares.Rows.Add(new[] { name, BookCell.Number(part.Sum(city => city.getPopulationPeople())) });
            }
        }
        // 各省的条同一个尺度，好互比
        float full = parts.SelectMany(part => part).Max(city => city.getPopulationPeople());
        foreach (IGrouping<Kingdom, City> part in parts)
        {
            string name = C(part.Key.GetKingdomFullName());
            BookGrid grid = Grid(sheet, BookLook.Bars, name, -1);
            grid.Full = full;
            if (part.Key != reach.Core && name.Length > 0) grid.Place = name;
            foreach (City city in part.OrderByDescending(city => city == part.Key.capital).ThenByDescending(city => city.getPopulationPeople()))
            {
                BookCell town = BookCell.Of(C(city.GetCityName()), -1L, C(BookTerritory.Bare(city.GetCityName())));
                town.Mark = city == part.Key.capital ? "capital" : "";
                town.Note = string.Join(LM.Get("list_separator"), GentrySystem.SeatedIn(city).Take(3).Select(clan => C(GentrySystem.JunWang(clan))));
                grid.Rows.Add(new[] { town, BookCell.Number(city.getPopulationPeople()) });
            }
        }
    }

    private static void Offices(Reach reach, BookSheet sheet)
    {
        void Fill(string caption, IEnumerable<OfficeObject> offices)
        {
            BookGrid grid = Grid(sheet, BookLook.Cards, LM.Get(caption), -1);
            foreach (OfficeObject office in offices.Take(Rules.epub_rows))
            {
                PersonView holder = CourtSystem.HolderOf(office);
                BookCell name = holder.Identity != null ? Man(holder.Identity) : C(holder.Exists ? holder.Name : LM.Get("epub_vacant"));
                name.Faint = holder.Identity == null && !holder.Exists;
                grid.Rows.Add(new[] { C(office.GetName()), name });
            }
        }
        if (reach.Empire != null)
        {
            Fill("epub_offices_core", CourtSystem.CoreOfficeObjects(reach.Empire));
            Fill("epub_offices_divisions", CourtSystem.DivisionOfficeObjects(reach.Empire));
        }
        BookGrid local = Grid(sheet, BookLook.Cards, LM.Get("epub_offices_local"), -1);
        foreach (Kingdom part in (reach.Annals.EmpireId >= 0L ? reach.Empire?.kingdoms_list : null) ?? new List<Kingdom>())
        {
            if (part?.data == null || part.isRekt() || part == reach.Core) continue;
            PersonView ruler = part.RulerPerson();
            if (ruler.Identity == null) continue;
            BookCell post = C(string.IsNullOrWhiteSpace(ruler.Identity.fullOfficeName) ? part.GetKingdomFullName() : ruler.Identity.fullOfficeName);
            post.Image = OwnBadge(reach, part);
            local.Rows.Add(new[] { post, Man(ruler.Identity) });
        }
    }

    private static void Institutions(Reach reach, BookSheet sheet)
    {
        if (reach.Empire?.data != null && reach.Living)
        {
            string culture = InstitutionSystem.GetPrimaryCulture(reach.Empire);
            CultureInstitutionState state = InstitutionSystem.GetOrCreateCultureState(culture);
            BookGrid grid = Grid(sheet, BookLook.Tags, LM.Get("epub_institutions_enacted"), -1);
            // 同一年施行的并在一行
            foreach (IGrouping<string, string> year in (state?.enacted_timestamps ?? new Dictionary<string, double>()).Where(pair => pair.Value > 0d && reach.Covers(pair.Value)).OrderBy(pair => pair.Value).Take(Rules.epub_rows)
                         .Select(pair => (year: When(reach.Annals, pair.Value), node: InstitutionDefinitionRegistry.Get(pair.Key))).Where(pair => pair.node != null).GroupBy(pair => pair.year, pair => C(InstitutionSystem.GetNodeName(pair.node, culture))))
            {
                var names = new BookCell();
                foreach (string name in year) names.Parts.Add((name, -1L));
                grid.Rows.Add(new[] { Dated(year.Key, NationAnnals.Institution), names });
            }
        }
        Tell(reach, Grid(sheet, BookLook.Moments, LM.Get("epub_institutions_told"), 2), NationAnnals.Institution, Rules.epub_told);
    }

    private static void Rites(Reach reach, BookSheet sheet)
    {
        BookGrid flags = Grid(sheet, BookLook.Banners, LM.Get("epub_rites_flags"), -1);
        foreach (FlagEntry flag in reach.Annals.Reigns.Select(reign => reign.Flag).Where(flag => flag != null).Distinct().Take(24))
        {
            BookCell year = When(reach.Annals, Math.Max(flag.at, Math.Max(0d, reach.From)));
            year.Image = BookPlateSource.Cut(KingdomFlagSystem.FlagImageOf(flag));
            if (year.Image != null) flags.Rows.Add(new[] { year, C(KingdomFlagSystem.Describe(flag)) });
        }
    }

    private static void Wars(Reach reach, BookSheet sheet)
    {
        sheet.Lead = BookLead.Campaign;
        Tell(reach, Grid(sheet, BookLook.Moments, LM.Get("epub_wars_told"), 2), NationAnnals.War, Rules.epub_told);
    }

    // 只写跟本朝有过名分、交过战的国；朝中的省(成员)在地理志、职官志里
    private static void Realms(Reach reach, BookSheet sheet)
    {
        sheet.Lead = BookLead.Web;
        HashSet<int> own = ScribeContext.OwnRealms(reach.Annals);
        List<RealmTie> ties = RealmLedger.Ties.Where(tie => tie.kind != RealmLedgerRules.Member && own.Contains(tie.a) != own.Contains(tie.b) && tie.from <= reach.To && (tie.to < 0d || tie.to >= reach.From) && LM.Has("realm_tie_" + tie.kind)).OrderBy(tie => tie.from).ToList();
        if (ties.Count == 0) return;
        double from = Math.Max(reach.From, ties[0].from), span = Math.Max(1d, reach.To - from);
        BookGrid log = Grid(sheet, BookLook.Spans, LM.Get("epub_realms_ties"), -1);
        log.From = When(reach.Annals, from);
        log.To = When(reach.Annals, reach.To);
        foreach (IGrouping<int, RealmTie> pair in ties.GroupBy(tie => own.Contains(tie.a) ? tie.b : tie.a).OrderByDescending(pair => RealmLedger.Get(pair.Key)?.peak ?? 0).Take(Rules.epub_rows / 3))
        {
            if (RealmLedger.Get(pair.Key) is not { } entry || string.IsNullOrWhiteSpace(entry.name)) continue;
            string ender = entry.ender > 0 ? RealmLedger.Get(entry.ender)?.name : entry.ender_name, name = C(entry.name);
            // 本朝末了以后的事不写
            bool gone = entry.to >= 0d && entry.to <= reach.To + 1d;
            BookCell realm = BookCell.Of(name, -1L, name);
            realm.Image = Badge(reach, gone || entry.realm < 0L ? null : World.world.kingdoms.get(entry.realm), entry.flag);
            realm.Value = entry.peak;
            realm.Faint = gone;
            realm.Note = !gone ? entry.peak > 0 ? string.Format(LM.Get("epub_n_cities"), entry.peak) : ""
                : When(reach.Annals, entry.to) + " " + (string.IsNullOrEmpty(entry.end) || !LM.Has("realm_end_" + entry.end) ? LM.Get("realm_end_vanished") : string.Format(LM.Get("realm_end_" + entry.end), string.IsNullOrWhiteSpace(ender) ? "—" : C(ender)));
            foreach (RealmTie tie in pair)
                realm.Spans.Add(new BookSpan { Kind = tie.kind, From = (float)((Math.Max(tie.from, from) - from) / span), To = tie.to < 0d || tie.to > reach.To ? 1f : (float)((tie.to - from) / span) });
            log.Rows.Add(new[] { realm });
        }
    }

    private static void Books(Reach reach, BookSheet sheet)
    {
        BookGrid grid = Grid(sheet, BookLook.Volumes, "", -1);
        long core = reach.Annals.Kingdom?.data?.id ?? -1L;
        foreach (Book book in LibrarySystem.All.Where(book => book?.data != null && reach.Covers(book.data.created_time) && (book.data.author_kingdom_id == core || Belongs(reach, book.data.author_kingdom_id)))
                     .OrderBy(book => book.data.created_time).Take(Rules.epub_rows))
            grid.Rows.Add(new[] { C(book.name), BookCell.Of(C(book.data.author_name), SpecificClanManager.PersonByActorId(book.data.author_id)?.id ?? -1L) });
    }

    private static bool Belongs(Reach reach, long kingdom) =>
        reach.Annals.EmpireId >= 0L && reach.Living && kingdom >= 0L && World.world.kingdoms.get(kingdom)?.GetEmpire()?.data?.id == reach.Annals.EmpireId;

    // 逐件列出的只到最近几件
    private const int Recent = 12;

    private static void Cases(Reach reach, BookSheet sheet)
    {
        List<LawCaseRecord> all = EmpireLawSystem.GetRealmRecentCases(reach.Core, Rules.epub_rows).Where(record => reach.Covers(record.timestamp)).OrderBy(record => record.timestamp).ToList();
        void Tally(string caption, IEnumerable<string> names)
        {
            // 三五件案子下面都列着，不另画
            if (all.Count <= Recent) return;
            BookGrid tally = Grid(sheet, BookLook.Bars, LM.Get(caption), -1);
            foreach (IGrouping<string, string> group in names.Where(name => !string.IsNullOrWhiteSpace(name)).GroupBy(name => name).OrderByDescending(group => group.Count()).Take(12)) tally.Rows.Add(new[] { C(group.Key), BookCell.Number(group.Count()) });
        }
        Tally("epub_col_crime", all.Where(record => record.Crime != null).Select(record => EmpireLawSystem.GetLawName(record.Crime.Value)));
        Tally("epub_col_sentence", all.Where(record => record.outcome != LawCaseOutcome.大赦).Select(record => EmpireLawSystem.GetPunishmentsText(record.punishments)));
        BookGrid grid = Grid(sheet, "", -1, "epub_col_year", "epub_th_name", "epub_col_crime", "epub_col_sentence");
        foreach (LawCaseRecord record in all.Skip(Math.Max(0, all.Count - Recent)))
        {
            bool amnesty = record.outcome == LawCaseOutcome.大赦;
            grid.Rows.Add(new[]
            {
                When(reach.Annals, record.timestamp), amnesty ? EmpireLawSystem.GetOutcomeName(record.outcome) : BookCell.Of(C(record.actor_name), record.identity_id),
                record.Crime is LawType type ? C(EmpireLawSystem.GetLawName(type)) : "—", amnesty ? string.Format(LM.Get("law_note_amnesty_released"), record.count) : C(EmpireLawSystem.GetPunishmentsText(record.punishments))
            });
        }
    }

    // ───────── 一人的生平 ─────────
    // 传后附的小传表：籍贯、生卒、父母、官爵、谥号；没有的不写
    public static List<(string label, string text, long person)> FactsOf(NationAnnals annals, PersonalClanIdentity person) => Safely("小传", () => Told(annals, person));

    // 一个人、一朝取不到，不连累整本书
    private static List<T> Safely<T>(string what, Func<List<T>> take)
    {
        try
        {
            return take();
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft] 书册 {what}: {exception.Message}");
            return new List<T>();
        }
    }

    private static List<(string label, string text, long person)> Told(NationAnnals annals, PersonalClanIdentity person)
    {
        var facts = new List<(string label, string text, long person)>();
        void Add(string key, string text, long who = -1L)
        {
            if (!string.IsNullOrWhiteSpace(text)) facts.Add((LM.Get(key), C(text), who));
        }
        PersonalClanIdentity father = person.father > 0 ? SpecificClanManager.getPerson(person.father) : null, mother = person.mother > 0 ? SpecificClanManager.getPerson(person.mother) : null;
        Add("epub_person_place", person.birthplace);
        Add("epub_col_life", Life(annals, person));
        Add("lineage_rel_father", father?.name, father?.id ?? -1L);
        Add("lineage_rel_mother", mother?.name, mother?.id ?? -1L);
        Add("epub_col_office", string.IsNullOrWhiteSpace(person.fullOfficeName) ? person.officeName : person.fullOfficeName);
        Add("epub_col_title", string.IsNullOrWhiteSpace(person.prince_title) ? person.granted_title : person.prince_title);
        Add("epub_col_posthumous", person.posthumous_name);
        return facts;
    }

    // 逐年记事；早年的多已精简，只写还存着的
    public static List<(string year, string text)> RecordsOf(NationAnnals annals, PersonalClanIdentity person) => Safely("生平", () => Lived(annals, person));

    private static List<(string year, string text)> Lived(NationAnnals annals, PersonalClanIdentity person)
    {
        List<PersonalHistoryRecord> all = LifeChronicle.Of(person).Where(record => !string.IsNullOrWhiteSpace(record?.content)).ToList();
        int cap = Rules.epub_records;
        if (all.Count > cap)
        {
            // 大事先留，余下的匀着挑
            List<int> major = ScribeRules.Thin(Enumerable.Range(0, all.Count).Where(i => all[i].major).ToList(), cap);
            List<int> minor = ScribeRules.Thin(Enumerable.Range(0, all.Count).Where(i => !all[i].major).ToList(), cap - major.Count);
            all = major.Concat(minor).OrderBy(i => i).Select(i => all[i]).ToList();
        }
        return all.Select(record => (record.timestamp >= 0d ? When(annals, record.timestamp) : DayYear(annals, record.date), C(record.content))).ToList();
    }

    // 一朝的编年
    public static List<(string year, string text)> EventsOf(AnnalsReign reign) => Safely("编年", () => Annual(reign));

    private static List<(string year, string text)> Annual(AnnalsReign reign)
    {
        List<AnnalsEvent> all = Gather(reign.Events.Where(Telling).Select(item => (reign, item)).ToList()).Select(pair => pair.item).ToList();
        List<int> weights = Rules.Weigh(all.Select(item => new ScribeFact { Kind = item.Kind, Text = item.Text, Cities = item.Gained.Count + item.Lost.Count }).ToList());
        return ScribeRules.Pick(weights, Rules.epub_reign_events, Rules.epub_reign_events).Select(i => (C(all[i].Era), C(all[i].Text))).ToList();
    }
}
