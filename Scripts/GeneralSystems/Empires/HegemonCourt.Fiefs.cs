using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;


namespace EmpireCraft.Scripts.GeneralSystems;

// 军府与王国法理(用户 2026-12-18 "封国公意味着天子赐予法理""在此之前法理只是代管")：
//   · 没受封的军府只代管所在的王国法理(行政区原有的受托管理，见 KingdomExtension.GetAdministrativeTitle)，法理归天子(见 Entrust)；
//   · 封国公＝天子把他代管的那块赐给他，从此改军为国(见 Bestow)。没有可赐的法理就封不了；
//   · 受封以后想要别的法理仍须请示，朝廷降诏加封(见 Endow)；加九锡封王时，他据有首府的几块一并加封；
//   · 朝廷收回兵权，法理一并交还(见 Yield)
public static partial class HegemonCourt
{
    // 成局时、每年：没受封的军府名下的王国法理交还天子，只留代管；代管着的无主法理归天子名下
    private static void Entrust(Empire empire)
    {
        PersonView emperor = empire.EmperorPerson;
        if (!emperor.Exists || !emperor.Alive) return;
        foreach (Kingdom lord in Lords(empire))
        {
            if (RankOf(lord) < HegemonRules.StageDuke) Yield(empire, lord);
            KingdomTitle tended = lord.GetAdministrativeTitle();
            if (tended != null && Grantable(empire, lord, tended)) GiveTo(emperor, tended);
        }
    }

    // 这一镇名下的王国法理都交还天子，原来那块改为代管。不能用 TitleHolders.Drop：国名同法理名的会当场退出帝国
    private static void Yield(Empire empire, Kingdom lord)
    {
        KingdomTitle main = lord.GetMainTitle();
        PersonView emperor = empire.EmperorPerson;
        foreach (long id in lord.GetRealmTitleIds().Concat(TitleHolders.Titles(lord.RulerPerson())).Distinct().ToList())
        {
            KingdomTitle title = ModClass.KINGDOM_TITLE_MANAGER.get(id);
            if (title?.data == null || title.isRekt() || title != main && title.FindMainTitleKingdom() is Kingdom other && other != lord) continue;
            if (title == main) lord.RemoveMainTitle();
            lord.UnregisterRealmTitle(title);
            GiveTo(emperor, title);
        }
        if (main != null) lord.SetAdministrativeTitle(main);
    }

    private static void GiveTo(PersonView person, KingdomTitle title)
    {
        if (person.Exists && person.Alive && !TitleHolders.Same(TitleHolders.Owner(title), person)) TitleHolders.Grant(person, title);
    }

    // 天子能不能把这块赐给他：不是朝廷自己的、也不是别的受封之国的
    private static bool Grantable(Empire empire, Kingdom lord, KingdomTitle title)
    {
        if (title?.data == null || title.isRekt() || !Usable(title.title_capital)) return false;
        if ((title.FindMainTitleKingdom() ?? lord) != lord) return false;
        Kingdom realm = TitleHolders.OwnerRealm(title);
        return realm == null || realm == lord || realm == empire.CoreKingdom || IsLord(realm) && RankOf(realm) < HegemonRules.StageDuke;
    }

    // 封国公赐哪块：先是他代管的，再是都城所在的，再是他据有首府的。wide：当权者自封，他兼领的各镇、只占了一部分的也行
    private static KingdomTitle FiefOf(Empire empire, Kingdom lord, bool wide)
    {
        IEnumerable<KingdomTitle> options = new[] { lord.GetAdministrativeTitle(), lord.capital?.GetTitle() }
            .Concat(lord.cities.Select(city => city?.GetTitle()));
        if (wide) options = options.Concat(Bloc(empire, lord).SelectMany(member => member.cities).Select(city => city?.GetTitle()));
        List<KingdomTitle> fit = options.Where(title => Grantable(empire, lord, title)).Distinct().ToList();
        return fit.FirstOrDefault(title => title.title_capital.kingdom == lord) ?? (wide ? fit.FirstOrDefault() : null);
    }

    // 受封之国据有首府、还没归他的王国法理
    private static List<KingdomTitle> MoreFiefs(Empire empire, Kingdom lord) => lord.cities.Select(city => city?.GetTitle())
        .Where(title => Grantable(empire, lord, title) && title.title_capital.kingdom == lord && !TitleHolders.HeldByRuler(lord, title)).Distinct().ToList();

    // 加封一块
    private static void Endow(Kingdom lord, KingdomTitle title)
    {
        TitleHolders.Grant(lord.RulerPerson(), title);
        lord.RegisterRealmTitle(title);
    }

    // 受爵：改军为国，王国法理这时才归他
    private static void Bestow(Empire empire, Kingdom lord, int rank)
    {
        var data = lord.GetOrCreate();
        KingdomTitle fief = lord.HasMainTitle() ? null : FiefOf(empire, lord, wide: true);
        data.hegemon_rank = global::System.Math.Max(data.hegemon_rank, rank);
        if (data.hegemon_rank < HegemonRules.StageDuke) return;
        if (fief != null)
        {
            _granting = true;
            try
            {
                TitleHolders.Grant(lord.RulerPerson(), fief);
                lord.SetMainTitle(fief);
            }
            finally
            {
                _granting = false;
            }
        }
        // 先记回军府再核类别：类别变了才会换发官职(不换的话国名改了、官名还是节度使)
        if (lord.IsEmpire()) return;
        lord.SetKingdomType(KingdomType.LvLing_jiedushi);
        EmpireCraftKingdomBehCheckKingdomType.SyncKingdomStatus(lord);
        World.world.zone_calculator?.dirtyAndClear();
    }

    private static string FiefName(KingdomTitle title) => title?.data?.name ?? "";

    // 国家窗口、悬停提示：法理是代管的还是受封的
    private static string TenureText(Kingdom lord)
    {
        KingdomTitle held = lord.GetMainTitle(), tended = held == null ? lord.GetAdministrativeTitle() : null;
        return held != null ? Text("hegemon_tenure_held", FiefName(held)) : tended != null ? Text("hegemon_tenure_tended", FiefName(tended)) : null;
    }
}
