using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 议国号的一条凭据：Kind 是哪一类(法理、封号、旧朝……)，Names 是从这条里能取的名字，Args 给说明用
public sealed class NameGround
{
    public string Kind = "";
    public List<string> Names = new();
    public object[] Args = Array.Empty<object>();
    // 取了这条里的名字，国号来源记成哪种
    public int Source;
    public long Core = -1L;
    public string Surname = "";
}

// 议定国号(用户 2026-12-18 "就像历史上的那些王朝议定国号一样""总之要给他目前模组定国号的全部信息")：
// 把称帝选号(见 Founding)看的那些都摆出来——握着的帝国法理、王国法理、历代受封与谥号、曾经据有的法理、族中旧朝、同姓前代、
// 起家之地、前朝用过的号、眼下别国在用的号。挑哪个由拿主意的人定；另有改奉主法理(手机与 AI 共用)
public static partial class RealmNamingSystem
{
    private const int CouncilElders = 8, CouncilRows = 12;

    public static List<NameGround> NameGrounds(Kingdom kingdom)
    {
        var found = new List<NameGround>();
        if (kingdom?.data == null || kingdom.isRekt()) return found;
        Empire empire = kingdom.IsEmpire() ? kingdom.GetEmpire() : null;
        PersonView ruler = kingdom.RulerPerson();
        EmpireCore lead = TianxiaSystem.LeadOf(kingdom.capital);
        void Add(string kind, int source, IEnumerable<string> names, params object[] args)
        {
            List<string> clean = names.Select(EmpireCoreManager.NormalizeCoreName).Where(name => !string.IsNullOrWhiteSpace(name) && !SubTianxia.NameBarred(name, kingdom)).Distinct().ToList();
            if (clean.Count > 0) found.Add(new NameGround { Kind = kind, Source = source, Names = clean, Args = args });
        }

        // 帝国法理：据几城、握没握首府、眼下归谁
        foreach ((EmpireCore core, int held, int total) in EmpireCoreManager.EmpireCores.Values.ToList().Where(IsFormalCore)
                     .Select(core => (core, Holding(core, kingdom).held, Holding(core, kingdom).total)).Where(item => item.Item2 > 0)
                     .OrderByDescending(item => item.Item2).Take(CouncilRows))
        {
            City seat = EmpireCoreManager.GetHomeCity(core);
            Add("core", SourceEmpireTitle, new[] { CoreName(core) }, CoreName(core), held, total, seat?.GetCityName() ?? "",
                seat?.kingdom != null && EmpireCoreControl.Sovereign(seat.kingdom) == kingdom, HolderOf(core, empire)?.GetEmpireName() ?? "");
            if (found.Count > 0) found[found.Count - 1].Core = core.id;
        }
        // 王国法理：起家的、别的；照地名起的注明
        KingdomTitle main = kingdom.GetMainTitle();
        foreach (KingdomTitle title in kingdom.GetControlledTitles().Where(title => title?.data != null && !title.isRekt())
                     .OrderByDescending(title => title == main).ThenByDescending(TitleImportanceSystem.Of).Take(CouncilRows))
            Add("title", SourceKingdomTitle, new[] { title.data.name }, title.data.name, title == main, PlaceTitle(title));
        // 曾据有、今已失的王国法理
        List<(string name, int from, int to)> once = ModClass.KINGDOM_TITLE_MANAGER.Where(title => title?.data != null && !title.isRekt() && title != main)
            .SelectMany(title => (title.data.jurisdiction_history ?? new List<KingdomTitleJurisdictionRecord>())
                .Where(record => record != null && record.kingdom_id == kingdom.id && record.relation == KingdomTitle.JurisdictionHolder && record.end_time >= 0d)
                .Select(record => (title.data.name, Year(record.start_time), Year(record.end_time)))).Take(CouncilRows).ToList();
        foreach ((string name, int from, int to) in once) Add("once", SourceKingdomTitle, new[] { name }, name, from, to);
        // 世系：国君本人与父祖各代受封的王号、持有的法理、身后的谥号
        var seen = new HashSet<long>();
        PersonalClanIdentity person = ruler.Identity;
        for (int up = 0; person != null && up < CouncilElders && seen.Add(person.id); up++, person = person.father > 0 ? SpecificClanManager.getPerson(person.father) : null)
        {
            List<string> fiefs = (person.ownedTitleNames ?? new List<string>()).Prepend(person.prince_title).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToList();
            Add("elder", SourceEnfeoffed, fiefs.SelectMany(name => new[] { name, FiefName(name) }), up, person.name ?? "", string.Join(NeoModLoader.General.LM.Get("list_separator"), fiefs), person.posthumous_name ?? "");
        }
        // 族中建过的旧朝(分家的往上找)
        SpecificClan clan = RulerPersonText.ClanOf(ruler);
        var houses = new HashSet<long>();
        for (SpecificClan current = clan; current != null && houses.Add(current.id); current = current.parent_clan_id >= 0 ? SpecificClanManager.Get(current.parent_clan_id) : null)
        {
            if (!current.HasHistoryEmpire() || current.empire_fall_timestamp < 0d) continue;
            Add("house", SourceRestoration, new[] { current.empire_name }, current.empire_name, Date.getYearsSince(current.empire_fall_timestamp),
                World.world.cities.get(current.capital_city_id)?.GetCityName() ?? "");
        }
        // 同姓前代：本天下亡了的、史上同姓的
        string surname = Surname(ruler);
        Dictionary<string, (string surname, City capital)> fallen = FallenDynasties(lead);
        List<string> kin = fallen.Where(pair => surname.Length > 0 && EmpireCoreManager.NormalizeCoreName(pair.Value.surname) == surname).Select(pair => pair.Key)
            .Concat(HistoricAncestralNames(surname)).Distinct().ToList();
        Add("kin", SourceAncestral, kin, surname, string.Join(NeoModLoader.General.LM.Get("list_separator"), kin));
        if (found.LastOrDefault() is { Kind: "kin" } same) same.Surname = surname;
        // 起家之地：郡望、驻地、都城所在的王国法理
        List<string> bases = BaseCities(ruler, kingdom).Distinct().Where(city => city?.data != null && !city.isRekt()).Select(city => city.GetTitle()?.data?.name)
            .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().ToList();
        Add("base", SourceEnfeoffed, bases, string.Join(NeoModLoader.General.LM.Get("list_separator"), bases));
        // 只拿前朝当号召的另立国号，以前朝宗室自居的才算来历(见 SelectBannerName)
        if (PretenderSystem.Claims(kingdom)) Add("banner", SourceRebelBanner, new[] { kingdom.GetOrCreate().rebel_banner_name }, kingdom.GetOrCreate().rebel_banner_name);
        // 以下只是要避让、要知道的，不算来历
        List<string> gone = fallen.Take(CouncilRows).Select(pair => pair.Key + (string.IsNullOrWhiteSpace(pair.Value.surname) ? "" : "(" + pair.Value.surname + ")")).ToList();
        if (gone.Count > 0) found.Add(new NameGround { Kind = "fallen", Args = new object[] { string.Join(NeoModLoader.General.LM.Get("list_separator"), gone) } });
        List<string> used = ModClass.EMPIRE_MANAGER.Where(other => other?.data != null && other != empire && !other.isRekt() && !other.IsArchived() && other.CoreKingdom != null)
            .Select(other => other.GetEmpireName()).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct().Take(CouncilRows * 2).ToList();
        if (used.Count > 0) found.Add(new NameGround { Kind = "used", Args = new object[] { string.Join(NeoModLoader.General.LM.Get("list_separator"), used) } });
        return found;
    }

    private static int Year(double at) => at < 0d ? 0 : Date.getYear(at);

    // "魏王"取"魏"
    private static string FiefName(string title)
    {
        string king = NeoModLoader.General.LM.Get("King");
        return !string.IsNullOrWhiteSpace(king) && title.Length > king.Length && title.EndsWith(king, StringComparison.Ordinal) ? title.Substring(0, title.Length - king.Length) : title;
    }

    // 议定的国号落到帝国上：来历照凭据记，对不上任何凭据的是自拟的美号；前朝用过的照旧冠方位或"后"
    public static void AdoptName(Empire empire, string name)
    {
        Kingdom kingdom = empire?.CoreKingdom;
        if (empire?.data == null || kingdom?.data == null || SubTianxia.NameBarred(name, kingdom)) return;
        List<NameGround> grounds = NameGrounds(kingdom).Where(ground => ground.Names.Contains(name)).ToList();
        // 别家正据着的帝国法理，不能说成是凭它定的号
        NameGround ground = grounds.FirstOrDefault(one => one.Core < 0L || HolderOf(EmpireCoreManager.Get(one.Core), empire) == null);
        EmpireData data = empire.data;
        bool chinese = IsHuaxia(empire) || CompositeEmpireService.KeepsCentralCourt(empire);
        DropClaim(empire);
        data.name_blocked_core = data.name_place_title = "";
        data.named_core_id = ground?.Core ?? -1L;
        data.name_source = ground?.Source ?? (chinese ? SourceGrandName : SourceLegacy);
        if (data.name_source == SourceAncestral) data.ancestral_surname = ground.Surname;
        if (chinese && !data.capital_loss_prefix_applied)
        {
            data.founding_prefix = data.rival_name_prefix = "";
            string prefix = ground == null ? GrandPrefixOf(CultureService.GetRealmCulture(kingdom)) : "";
            name = GrandCore(name, prefix);
            MarkReuse(empire, kingdom, name, TianxiaSystem.LeadOf(kingdom.capital));
            if (prefix.Length > 0 && data.directPre.Length == 0) data.directPre = prefix;
        }
        empire.SetEmpireName(name, preserveEmpireType: true);
    }

    // ───────── 主法理 ─────────
    // 帝国能不能改奉这个帝国法理：没归别的帝国，握着它的首府或据有过半
    public static bool CanFollowCore(Empire empire, EmpireCore core, out int held, out int total, out City capital, out bool seated)
    {
        List<City> mine = EmpireCoreControl.HeldCities(empire, core);
        held = mine.Count;
        total = EmpireCoreControl.GetHolders(core).total;
        capital = EmpireCoreManager.GetHomeCity(core);
        seated = capital != null && mine.Contains(capital);
        Empire bound = core.empire_id > 0 && core.empire_id != empire.id ? ModClass.EMPIRE_MANAGER.get(core.empire_id) : null;
        bool free = bound == null || bound.isRekt();
        return free && !SubTianxia.NameBarred(CoreName(core), empire.CoreKingdom) && core.false_core_against_empire_id <= 0 && total > 0 && (seated || held * 2 > total);
    }

    // 改奉这一处为主：帝国绑到它名下，国号用它的名字(同称帝定号的写法)
    public static void FollowCore(Empire empire, EmpireCore core)
    {
        EmpireCoreManager.RebindEmpire(empire, core);
        string name = CoreName(core);
        if (!string.IsNullOrWhiteSpace(name)) AdoptName(empire, name);
        empire.data.name_source = SourceEmpireTitle;
        empire.data.named_core_id = core.id;
    }

    // 王国能不能换这块王国法理为主：须据有它的首府
    public static bool CanFollowTitle(Kingdom realm, KingdomTitle title) =>
        title?.data != null && !title.isRekt() && title.title_capital != null && !title.title_capital.isRekt() &&
        title.title_capital.kingdom == realm && realm.HasRulerPerson();

    public static bool FollowTitle(Kingdom realm, KingdomTitle title)
    {
        // 君主按人认：有实体的头衔照旧挂到本人名下；没有实体的君主按人记(见 TitleHolders)，主头衔跟着本国的走
        PersonView lord = realm.RulerPerson();
        if (lord.Body != null)
        {
            lord.Body.AddOwnedTitle(title);
            lord.Body.SetMainTitle(title);
        }
        else TitleHolders.Grant(lord, title);
        realm.SetMainTitle(title);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(realm);
        return realm.GetMainTitle() == title;
    }
}
