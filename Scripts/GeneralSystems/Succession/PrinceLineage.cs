using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 藩王一系(用户 2026-10-16："为什么这么多旁支入继却没有一个是藩王或者藩王后代")：
// 皇统绝嗣、旁支入继时先从藩王(受封为王的宗室)和藩王的子孙里找，按亲疏；宗室里一个藩王一系都没有才找别的族人
// (在朝做官没封王的那几支)。以前只按亲疏，常立到太尉、太仆一类在朝宗室的子侄，受封各地的诸王反倒轮不上。
// 王号记在族谱上(PersonalClanIdentity.prince_title)：受封时记下，人没了、转为虚拟族人后也留着；
// 旧档读档时按个人经历里的"获授某王"补上。世系图上这样入继的写"某王入继""某王之子入继"
public static class PrinceLineage
{
    // 藩王的子孙往下认几代
    private const int Generations = 3;

    private static string KingSuffix => LM.Get("default_peerages_2") ?? "王";

    // 藩国(见 VassalCourt)的诸子低一等，封君不封王
    private static string LordSuffix => LM.Get("vassal_prince_suffix") ?? "君";

    private static string SuffixOf(string title) =>
        title.EndsWith(KingSuffix) ? KingSuffix : LordSuffix.Length > 0 && title.EndsWith(LordSuffix) ? LordSuffix : "";

    // 受封(LogPeerageGranted)：封的是王就记下王号
    public static void NoteGrant(Actor actor, string titleName)
    {
        PersonalClanIdentity person = actor?.GetPersonalIdentity();
        if (person == null || string.IsNullOrWhiteSpace(titleName)) return;
        if (titleName.EndsWith(KingSuffix) || actor.GetPeeragesLevel() == PeeragesLevel.peerages_2) person.prince_title = titleName;
    }

    // 是不是藩王：族谱记着王号，或者眼下是王爵(受封为王的宗室、帝国里的封国国君)
    public static bool IsPrince(PersonalClanIdentity person)
    {
        if (person == null) return false;
        if (!string.IsNullOrWhiteSpace(person.prince_title)) return true;
        if (!string.IsNullOrEmpty(person.PeeragesLevel) && person.PeeragesLevel.EndsWith("peerages_2")) return true;
        Actor actor = person.is_alive && !person.is_virtual ? person._actor : null;
        return actor?.data != null && !actor.isRekt() && actor.GetPeeragesLevel() == PeeragesLevel.peerages_2;
    }

    // 本人是藩王，或父祖(往上几代)里有藩王
    public static bool InLine(PersonalClanIdentity person)
    {
        PersonalClanIdentity current = person;
        for (int up = 0; current != null && up <= Generations; up++)
        {
            if (IsPrince(current)) return true;
            current = current.father > 0 ? SpecificClanManager.getPerson(current.father) : null;
        }
        return false;
    }

    // 宗室入继的人选：有藩王一系的只留藩王一系
    public static List<T> PreferPrinces<T>(List<T> pool, global::System.Func<T, PersonalClanIdentity> person)
    {
        if (pool == null || pool.Count == 0) return pool;
        List<T> princes = pool.Where(item => InLine(person(item))).ToList();
        return princes.Count > 0 ? princes : pool;
    }

    // 皇位空缺、先君没有子孙又未立储：藩王本就是正统、向来是皇位人选(用户 2026-10-16："藩王本来就是正统，
    // 向来都可以是皇位候选人，何须入继"，"明朝皇帝不也没入继")——有藩王一系的，最近的一位直接即位，
    // 不过继、不交群臣议立。按亲疏，同样亲疏的先成年、再年长。
    // 只排人选、不落成(2026-12-01)：地图上的照实体判；虚拟族人按族谱判(不立女主的国只要男子)，由交接那边落成复核
    // (EmpireCraftKingdomBehCheckHeir.ResolveHeir)，不合格的当场并回人口、记进 skip 换下一位——以前在这里直接落成，
    // 落成后不合格的留在地图上
    public static (PersonView person, string relation) DirectPrince(Kingdom core, PersonalClanIdentity predecessor,
        HashSet<long> skip = null)
    {
        if (core == null || predecessor == null) return (default, "");
        bool maleOnly = EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.MaleOnlyThrone(core);
        var pool = EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.CollateralPool(core, predecessor);
        foreach ((PersonalClanIdentity person, int kinship) in pool.Where(item => InLine(item.person))
                     .OrderBy(item => item.kinship).ThenByDescending(item => item.person.age >= 18)
                     .ThenByDescending(item => item.person.age).ThenBy(item => item.person.id))
        {
            if (skip != null && skip.Contains(person.id)) continue;
            if (KinRoster.Virtual(person))
            {
                if (maleOnly && person.sex != ActorSex.Male) continue;
                return (PersonView.Of(person), Describe(predecessor, person));
            }
            // 地图上的(并回人口半途中断、单位还在的照旧接回，不新生成)
            Actor actor = person.is_virtual ? person.Realize() : person._actor;
            if (actor?.data == null || actor.isRekt() || !actor.isAlive() ||
                EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.BarredBySex(core, actor)) continue;
            return (PersonView.Of(actor), Describe(predecessor, person));
        }
        return (default, "");
    }

    // 世系图、即位记事：对先君的亲属称谓，受封过王的再写上王号(如"叔·湘王""第三子·南越王")
    public static string Describe(PersonalClanIdentity predecessor, PersonalClanIdentity person)
    {
        string kin = LineageKinship.Term(predecessor, person);
        string title = person?.prince_title;
        if (string.IsNullOrWhiteSpace(title)) return kin;
        return string.IsNullOrEmpty(kin) ? title : kin + "·" + title;
    }

    // 皇子不论当不当官都封王(用户 2026-10-16)：华夏一系帝国每年一轮，在位皇帝的儿子(储君除外)还没有王号的封王。
    // 以前王爵只封给地图上有实体的人，而且要有空着的法理头衔——无小人、纯净地图下皇子多是虚拟族人，法理头衔又有限，
    // 许多皇子到死也没封王，绝嗣时藩王一系就轮不到他们。王号取本国还没有在世藩王用的法理头衔名，没有就取本国城名；
    // 有空着的法理王爵、本人又在地图上的，以后照原来的法理分封改授实封(见 Empire.ProcessLegalPeerageSuccession)
    public static void GrantPrinces(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        PersonalClanIdentity father = empire == null ? null : empire.EmperorPerson.Identity;
        if (father == null || core == null || EnfeoffmentHelper.RegimeForbids(empire) ||
            !EmpireCraft.Scripts.AI.KingdomAI.EmpireCraftKingdomBehCheckHeir.MaleOnlyThrone(core)) return;
        // 储君按人认(立储不落成，没有实体的也是储君)，不封王
        long heir = core.GetHeirPerson().Identity?.id ?? -1L;
        List<PersonalClanIdentity> sons = SpecificClanManager.getChildren(father).Select(pair => pair.Item2)
            .Where(son => son != null && son.is_alive && son.is_main && son.sex == ActorSex.Male && son.id != heir && !IsPrince(son) && string.IsNullOrEmpty(son.granted_title) &&
                          son._actor?.IsRulerPerson() != true)
            .OrderBy(son => son.id).ToList();
        if (sons.Count == 0) return;
        HashSet<string> used = UsedTitles(empire);
        foreach (PersonalClanIdentity son in sons)
        {
            string place = NextPlace(empire, used);
            if (place == null) return;
            used.Add(place);
            Grant(empire, son, place + (VassalCourt.IsCourt(empire) ? LordSuffix : KingSuffix));
        }
    }

    // 公主到了年纪有封号(用户 2026-12-23)：华夏一系帝国每年一轮，在位皇帝的女儿还没有封号的，用本国的地名封"某某公主"。
    // 地名先避开诸王用着的，不够用再只避别的公主。周制的王姬不另封
    public static void GrantPrincesses(Empire empire)
    {
        Kingdom core = empire?.CoreKingdom;
        PersonalClanIdentity ruler = empire == null ? null : empire.EmperorPerson.Identity;
        string culture = ruler == null ? null : CultureDoctrines.CultureOf(empire);
        if (core == null || string.IsNullOrEmpty(culture) || !CultureDoctrines.IsHuaxia(culture) || RepublicSystem.IsRepublic(empire) ||
            EnfeoffmentHelper.RegimeForbids(empire) || ZhouSuccession.Applies(core)) return;
        List<PersonalClanIdentity> daughters = SpecificClanManager.getChildren(ruler).Select(pair => pair.Item2)
            .Where(child => child != null && child.is_alive && child.sex == ActorSex.Female && !child.stripped_royal &&
                            child.age >= GenealogyRules.Config.princess_from && string.IsNullOrWhiteSpace(child.princess_place))
            .OrderBy(child => child.id).ToList();
        if (daughters.Count == 0) return;
        var sisters = new HashSet<string>();
        foreach (SpecificClan clan in SpecificClanManager.LineageClans(empire.EmpireSpecificClan))
        foreach (PersonalClanIdentity person in clan.SnapshotPeople())
            if (person != null && person.is_alive && !string.IsNullOrWhiteSpace(person.princess_place)) sisters.Add(person.princess_place);
        HashSet<string> taken = UsedTitles(empire);
        foreach (PersonalClanIdentity daughter in daughters)
        {
            string place = NextPlace(empire, new HashSet<string>(taken.Concat(sisters))) ?? NextPlace(empire, sisters);
            if (place == null) return;
            sisters.Add(place);
            daughter.princess_place = place;
            daughter.RecordPersonalHistory(
                string.Format(LM.Get("personal_history_peerage_granted"), empire.GetEmpireFullName(), RoyalStyle.PrincessTitle(daughter)),
                kingdomName: core.GetKingdomName(), empireId: empire.id);
        }
    }

    private static void Grant(Empire empire, PersonalClanIdentity son, string title)
    {
        son.prince_title = title;
        Actor actor = son.is_alive && !son.is_virtual ? son._actor : null;
        if (actor?.data != null && !actor.isRekt())
        {
            actor.SetPeeragesLevel(PeeragesLevel.peerages_2);
            TranslateHelper.LogPeerageGranted(actor, empire, title);
            return;
        }
        // 虚拟族人：只记在族谱的个人经历里(不报世界提示，免得年年一串)
        son.personal_history ??= new List<PersonalHistoryRecord>();
        son.personal_history.Add(new PersonalHistoryRecord
        {
            timestamp = World.world.getCurWorldTime(),
            date = Date.getDate(World.world.getCurWorldTime()),
            content = string.Format(LM.Get("personal_history_peerage_granted"), empire.GetEmpireFullName(), title),
            kingdom_name = empire.CoreKingdom?.GetKingdomName() ?? "",
            empire_id = empire.id,
            owner_personal_identity_id = son.id
        });
    }

    // 本朝在世藩王已用的地名(王号去掉"王")
    private static HashSet<string> UsedTitles(Empire empire)
    {
        var used = new HashSet<string>();
        foreach (SpecificClan clan in SpecificClanManager.LineageClans(empire.EmpireSpecificClan))
        foreach (PersonalClanIdentity person in clan.SnapshotPeople())
            if (person != null && person.is_alive && !string.IsNullOrWhiteSpace(person.prince_title))
                used.Add(person.prince_title.Substring(0, person.prince_title.Length - SuffixOf(person.prince_title).Length));
        // 作封号封给别人的法理
        foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER)
            if (title?.data != null && DirectPeerage.Claimant(empire, title) != null) used.Add(title.data.name ?? "");
        used.Add(empire.GetEmpireName() ?? "");
        return used;
    }

    // 下一个王号用的地名：本国的法理头衔(城多的先)，再是本国的城(大的先)；都城那块留给天子
    private static string NextPlace(Empire empire, HashSet<string> used)
    {
        Kingdom core = empire.CoreKingdom;
        string capitalTitle = core?.capital?.GetTitle()?.data?.name;
        if (ModClass.KINGDOM_TITLE_MANAGER != null)
            foreach (KingdomTitle title in ModClass.KINGDOM_TITLE_MANAGER
                         .Where(title => title?.data != null && !title.isRekt() && title.title_capital?.kingdom?.GetEmpire() == empire)
                         .OrderByDescending(title => title.getCities().Count()).ThenBy(title => title.id))
            {
                string name = title.data.name;
                if (!string.IsNullOrWhiteSpace(name) && name != capitalTitle && !used.Contains(name)) return name;
            }
        foreach (City city in empire.getCities().Where(city => city?.data != null && !city.isRekt() && city != core?.capital)
                     .OrderByDescending(city => CityPopulationSystem.GetBackgroundTotal(city)))
        {
            string name = city.GetCityName();
            if (!string.IsNullOrWhiteSpace(name) && !used.Contains(name)) return name;
        }
        return null;
    }

    // 藩王身后定谥(用户 2026-10-16："藩王去世后也有谥号的")：王号里的地名 + 单字谥 + 王，如"湘献王"；
    // 用字同封国国君(见 PosthumousNameGenerator.DecideVassal：早夭殇、冲、悼，死于非命烈、愍、庄，其余孝、恭、惠……)，
    // 同一王号先前的藩王用过的谥加"后"区别。在位的帝王、封国国君另有谥法，不走这里
    public static void OnPrinceDied(PersonalClanIdentity person, bool killed)
        => AssignPosthumous(person, killed, recordHistory: true);

    private static void AssignPosthumous(PersonalClanIdentity person, bool killed, bool recordHistory)
    {
        if (person == null || string.IsNullOrWhiteSpace(person.prince_title) || !string.IsNullOrWhiteSpace(person.posthumous_name)) return;
        if (person._specificClan?.Patrilineal() != true) return;
        string title = person.prince_title;
        string suffix = SuffixOf(title), place = title.Substring(0, title.Length - suffix.Length);
        if (suffix.Length == 0) suffix = KingSuffix;
        if (string.IsNullOrWhiteSpace(place)) return;
        // 同一王号先前的藩王用过的谥字
        var used = new HashSet<string>();
        foreach (SpecificClan clan in SpecificClanManager.LineageClans(person._specificClan))
        foreach (PersonalClanIdentity other in clan.SnapshotPeople())
        {
            string name = other?.posthumous_name;
            if (other == person || string.IsNullOrEmpty(name) || !name.StartsWith(place) || !name.EndsWith(suffix) || name.Length < place.Length + suffix.Length) continue;
            string middle = name.Substring(place.Length, name.Length - place.Length - suffix.Length);
            string later = LM.Get("posthumous_later_prefix") ?? "";
            if (!string.IsNullOrEmpty(later) && middle.StartsWith(later)) middle = middle.Substring(later.Length);
            used.Add(middle);
        }
        // 身故这一刻族谱还记着在世：享年按现算，recordedAge 还是并回人口那年的(以前百岁而终的藩王谥了"殇")
        int age = person.is_alive || person.recordedAge <= 0 ? person.age : person.recordedAge;
        // 选字器会把本次选中的字加入集合；判定是否重谥要保留此前的集合。
        var decision = PosthumousNameGenerator.DecideVassal(-1, age, killed, 0, new HashSet<string>(used));
        string shi = LM.Get(decision.shi);
        if (string.IsNullOrWhiteSpace(shi)) return;
        string posthumous = place + (used.Contains(shi) ? LM.Get("posthumous_later_prefix") ?? "" : "") + shi + suffix;
        person.posthumous_name = posthumous;
        if (recordHistory)
            person.RecordPersonalHistory(string.Format(LM.Get("feudal_posthumous_history"), posthumous, LM.Get(decision.reason)));
    }

    // 旧档补王号发生在身故之后，不能再等死亡回调。只补未定谥的已故藩王，帝王仍由帝国史书定谥。
    // 修复不追加一条发生在读档当天的“薨”记事，也不改已有谥号。
    public static int BackfillPosthumous(IEnumerable<PersonalClanIdentity> people)
    {
        var emperors = new HashSet<long>();
        if (ModClass.EMPIRE_MANAGER != null)
            foreach (Empire empire in ModClass.EMPIRE_MANAGER)
            {
                if (empire?.data?.currentHistory != null) emperors.Add(empire.data.currentHistory.id);
                if (empire?.data?.history != null)
                    foreach (var history in empire.data.history)
                        if (history != null) emperors.Add(history.id);
            }
        if (ModClass.ALL_HISTORY_DATA != null)
            foreach (var histories in ModClass.ALL_HISTORY_DATA.Values)
                if (histories != null)
                    foreach (var history in histories)
                        if (history != null) emperors.Add(history.id);

        int filled = 0;
        foreach (PersonalClanIdentity person in people)
        {
            if (person == null || person.is_alive || string.IsNullOrWhiteSpace(person.prince_title) ||
                !string.IsNullOrWhiteSpace(person.posthumous_name) || person.actor_id > 0 && emperors.Contains(person.actor_id)) continue;
            string assassination = string.Format(LM.Get("virtual_person_death_assassinated"), person.recordedAge);
            bool killed = person.personal_history?.Any(record => record?.content == assassination) == true;
            AssignPosthumous(person, killed, recordHistory: false);
            if (!string.IsNullOrWhiteSpace(person.posthumous_name)) filled++;
        }
        return filled;
    }

    // 读档：旧档没记王号的，按个人经历里最近一次"获授某王"补上
    public static int Backfill(IEnumerable<PersonalClanIdentity> people)
    {
        string template = LM.Get("personal_history_peerage_granted");
        if (string.IsNullOrEmpty(template) || !template.Contains("{1}")) return 0;
        // 模板"受{0}册封，获授{1}。"：取"获授"与结尾之间的部分
        int at = template.IndexOf("{1}");
        string before = template.Substring(template.IndexOf("{0}") + 3, at - template.IndexOf("{0}") - 3), after = template.Substring(at + 3);
        int filled = 0;
        foreach (PersonalClanIdentity person in people)
        {
            if (person == null || !string.IsNullOrWhiteSpace(person.prince_title) || person.personal_history == null) continue;
            for (int i = person.personal_history.Count - 1; i >= 0; i--)
            {
                string content = person.personal_history[i]?.content;
                if (string.IsNullOrEmpty(content)) continue;
                int start = content.IndexOf(before);
                if (start < 0 || !content.EndsWith(after)) continue;
                string title = content.Substring(start + before.Length, content.Length - after.Length - start - before.Length);
                if (SuffixOf(title).Length == 0) continue;
                person.prince_title = title;
                filled++;
                break;
            }
        }
        return filled;
    }
}
