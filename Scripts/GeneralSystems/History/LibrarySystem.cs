using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 天下藏书(用户 2026-12-16 "这些传记可以加入到书籍系统去")：书分六架，史书传记带正文。
//   · 写出来的都是真正的原版书，放进城里能藏书的建筑，读得到、烧得掉；正文、卷目挂在扩展上(BookExtension)，随存档；
//   · 同一国的史、同一人的传只有一部，再成书时换新卷、添新卷。
public static class LibrarySystem
{
    public const string Annals = "annals", Lives = "life", Landmark = "landmark", State = "state", Letters = "letters", Learning = "learning";
    public static readonly string[] Shelves = { Annals, Lives, Landmark, State, Letters, Learning };

    private static readonly Dictionary<string, string> ByCategory = new()
    {
        ["politics"] = State, ["economy"] = State, ["military"] = State, ["history"] = Annals, ["science"] = Learning, ["literature"] = Letters
    };

    private static readonly Dictionary<string, string> ByType = new(StringComparer.Ordinal)
    {
        ["stewardship_manual"] = "politics", ["diplomacy_manual"] = "politics", ["bad_story_about_king"] = "politics", ["economy_manual"] = "economy",
        ["warfare_manual"] = "military", ["mathbook"] = "science", ["biology_book"] = "science", ["history_book"] = "history",
        ["family_story"] = "literature", ["love_story"] = "literature", ["friendship_story"] = "literature", ["fable"] = "literature"
    };

    // ───────── 归类 ─────────
    // 政治、经济、军事、学术、史学、文学
    public static string CategoryOf(Book book)
    {
        if (book.TryGetLandmark(out BookExtension.BookExtraData data) && LandmarkBookSystem.TryGetBook(data.landmark_id, out LandmarkBookConfig config) &&
            !string.IsNullOrEmpty(config.category)) return config.category;
        if (!string.IsNullOrEmpty(data?.kind)) return "history";
        return ByType.TryGetValue(book.data.book_type ?? "", out string category) ? category : "literature";
    }

    // 放在哪一架：有正文的史书、传记各归各架，名著单列，其余按类
    public static string ShelfOf(Book book)
    {
        BookExtension.BookExtraData data = book.Peek();
        if (!string.IsNullOrEmpty(data?.kind)) return data.kind;
        if (!string.IsNullOrEmpty(data?.landmark_id)) return Landmark;
        return ByCategory.TryGetValue(CategoryOf(book), out string shelf) ? shelf : Letters;
    }

    public static IEnumerable<Book> All => World.world?.books == null ? Enumerable.Empty<Book>()
        : World.world.books.Where(book => book?.data != null && !book.isRekt());

    // 写一国的史、一人的传(见 ScribeSources 的编号)
    public static Book About(string subject) => string.IsNullOrEmpty(subject) ? null : All.FirstOrDefault(book => book.Peek()?.subject == subject);

    // 这个人写的书
    public static List<Book> By(PersonView person)
    {
        long id = person.Id;
        return id <= 0 ? new List<Book>() : All.Where(book => book.data.author_id == id).ToList();
    }

    public static List<Book> In(City city) => city?.data == null ? new List<Book>() : All.Where(book => HomeOf(book) == city).ToList();

    // 现在藏在哪座城(书随建筑走)；建筑没了的按写书的城
    public static City HomeOf(Book book)
    {
        Building building = book.data.building_id >= 0 ? World.world.buildings.get(book.data.building_id) : null;
        City city = building?.city ?? World.world.cities.get(book.data.author_city_id);
        return city?.data == null || city.isRekt() ? null : city;
    }

    // ───────── 写书 ─────────
    // 这个人写一部书(书种由原版定)：本人在城里就由他写，否则请城里的读书人执笔、署他的名。没有地方放书时写不成，返回空
    public static Book WriteBy(PersonView person, City city)
    {
        City home = Room(city) ?? Room(person.Kingdom?.capital);
        if (home == null) return null;
        bool self = person.OnMap && person.Adult && person.Body.city == home && person.Body.language != null && person.Body.culture != null;
        Book book = Make(self ? person.Body : LandmarkBookSystem.PickAuthor(new List<City> { home }));
        if (book != null && !self)
        {
            book.data.author_name = person.Name;
            book.data.author_id = person.Id;
            book.data.author_clan_name = null;
            book.data.author_clan_id = -1L;
        }
        return book;
    }

    private static City Room(City city) => city?.data != null && !city.isRekt() && city.getBuildingWithBookSlot() != null ? city : null;

    private static Book Make(Actor author)
    {
        // 原版写书要作者有语言、文化(有的书种要记文化)
        if (author?.city == null || author.language == null || author.culture == null) return null;
        try
        {
            return World.world.books.generateNewBook(author);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][藏书] 书没写成: {exception.Message}");
            return null;
        }
    }

    // ───────── 成书入藏 ─────────
    // 把写好的各篇编成一部书。找不到能执笔的人返回空
    public static Book Publish(string kind, string subject, string title, List<BookExtension.BookVolume> volumes, bool ai, Kingdom realm, string culture)
    {
        if (World.world == null || volumes == null || volumes.Count == 0) return null;
        Book book = About(subject);
        if (book == null)
        {
            book = Compile(realm, culture);
            if (book == null) return null;
            // 史学的书种：原版的读书效果照史书
            if (AssetManager.book_types?.get("history_book") is { } type)
            {
                book.data.book_type = type.id;
                book.data.path_icon = type.getNewIconPath();
            }
        }
        if (book.name != title)
        {
            book.setName(title);
            BookNamingSystem.MarkUsed(title);
        }
        BookExtension.BookExtraData data = book.GetOrCreate();
        data.id = book.getID();
        data.kind = kind;
        data.subject = subject;
        data.ai = ai;
        data.volumes = volumes;
        if (CultureService.IsValidCulture(culture)) data.culture = culture;
        Tell(book, realm);
        return book;
    }

    // 编书的人与地方：先本国都城、本国别的城、同文化的城、天下任一城；有空架的优先，都满了就加一架，没有藏书楼的存在官府。
    // 史书、传记是点了才编的，不能因为书架让别的书占满就编不成
    private static Book Compile(Kingdom realm, string culture)
    {
        if (realm?.data == null || realm.isRekt()) realm = null;
        List<City> cities = World.world.cities.Where(city => city?.data != null && !city.isRekt()).ToList();
        int Rank(City city) => realm != null && city == realm.capital ? 0 : realm != null && city.kingdom == realm ? 1
            : CultureService.GetMainCulture(city, false) == culture ? 2 : 3;
        foreach (City city in cities.OrderBy(city => Room(city) != null ? 0 : 1).ThenBy(Rank).Take(CompileTries))
        {
            Actor author = Writer(city);
            if (author == null) continue;
            Book book = Room(city) != null ? Make(author) : Squeeze(author, city);
            if (book != null) return book;
        }
        return null;
    }

    private const int CompileTries = 12;

    // 城里最有学识的；没有实体的请一位读书人
    private static Actor Writer(City city)
    {
        Actor best = city.units?.Where(actor => actor != null && actor.isAlive() && actor.isAdult() && actor.city == city && actor.language != null &&
                                                actor.culture != null && !actor.IsWarMachine()).OrderByDescending(actor => actor.stats["intelligence"]).FirstOrDefault();
        if (best != null) return best;
        if (city.language == null || city.culture == null) return null;
        Actor called = CityPopulationSystem.SpawnScholar(city);
        return called?.city != null && called.language != null && called.culture != null ? called : null;
    }

    // 没有空架：原版 generateNewBook 会放弃，这里直接写成再塞进去
    private static Book Squeeze(Actor author, City city)
    {
#if EC_SERVER
        return null;
#else
        try
        {
            Book book = World.world.books.newBook(author);
            if (book == null) return null;
            city.buildings.FirstOrDefault(building => building?.asset != null && building.asset.book_slots > 0 && building.data?.books != null)?.addBook(book);
            city.setStatusDirty();
            TechnologyPatch.AfterBookWritten(author, book);
            return book;
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][藏书] 书没写成: {exception.Message}");
            return null;
        }
#endif
    }

    // 新书问世：屏上一条，点开就读(见 ScreenFeedPatch)
    private static void Tell(Book book, Kingdom realm)
    {
        ScreenFeedPatch.PendingBook = book.id;
        try
        {
            TranslateHelper.LogMajor(string.Format(LM.Get("library_published"), book.name, book.data.author_name, HomeOf(book)?.GetCityName() ?? ""), realm);
        }
        finally
        {
            ScreenFeedPatch.PendingBook = -1L;
        }
    }

    // ───────── 正文 ─────────
    // 翻开来看的各卷。没有正文的(原版书、名著)按已知的写一页题记：谁写的、哪儿成书、讲什么
    public static List<BookExtension.BookVolume> VolumesOf(Book book)
    {
        BookExtension.BookExtraData data = book.Peek();
        if (data?.volumes != null && data.volumes.Count > 0) return data.volumes;
        var lines = new List<string>
        {
            string.Format(LM.Get("library_preface_author"), book.name, book.data.author_name ?? "", book.data.author_city_name ?? book.data.author_kingdom_name ?? "",
                Date.getYear(book.data.created_time)),
            LM.Get("library_preface_" + CategoryOf(book))
        };
        if (!string.IsNullOrEmpty(data?.landmark_id) && LandmarkBookSystem.TryGetBook(data.landmark_id, out LandmarkBookConfig config))
        {
            List<string> techs = config.techs.Keys.Where(id => TechnologySystem.TryGetTech(id, out _)).Select(id => TechnologySystem.GetTechName(id, data.culture)).Take(4).ToList();
            if (techs.Count > 0) lines.Add(string.Format(LM.Get("library_preface_landmark"), string.Join(LM.Get("nation_wiki_list_sep"), techs)));
        }
        if (book.data.times_read > 0) lines.Add(string.Format(LM.Get("library_preface_read"), book.data.times_read));
        return new List<BookExtension.BookVolume> { new() { title = LM.Get("library_preface"), text = string.Join("\n", lines) } };
    }

    // 近五年写成的算新书
    public static bool IsNew(Book book) => World.world.getCurWorldTime() - book.data.created_time < 5d * 60d;
}
