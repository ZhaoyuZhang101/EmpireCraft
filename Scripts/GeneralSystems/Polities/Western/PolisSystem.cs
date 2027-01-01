using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 希腊城邦(城邦共和、不在帝国里的希腊诸国；一城一国、打下来的城邦入盟的底子见 CityStateService)。
//   · 盟会：受强邻威胁的城邦投到近处的强邦名下；盟主每年收贡金，越收越多，盟邦积怨退盟，自立本地君主；
//   · 赛会：几年一届，在一座固定的城办，期间希腊各国互不开战；夺冠者扬名，本城安定几年；
//   · 内争：平民与寡头相争，城里越不安争得越凶，争到头换一伙人当家，有时出僭主；僭主头几年安定，久了被赶走；
//   · 殖民：人口满了送一批人渡海建城，子城自成一邦，与母邦有情分、不相攻。
public static class PolisSystem
{
    public const string Culture = "Hellenic";
    private static PolisRules Rules => PolisRules.Config;
    private static double Now => World.world.getCurWorldTime();
    private static float Roll => UnityEngine.Random.value;
    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt() && !kingdom.wild;
    private static bool Alive(City city) => city?.data != null && !city.isRekt();

    // 希腊诸国(赛会用)：王国、城邦都算，信了一神教、近代化了的不算
    private static bool Greek(Kingdom kingdom) => Alive(kingdom) && Alive(kingdom.capital) && CultureService.GetRealmCulture(kingdom) == Culture &&
        kingdom.GetRegime()?.type != RegimeType.Modern && !ReligionFaith.IsExclusive(kingdom.religion);

    public static bool Applies(Kingdom kingdom) => Rules.enabled && Greek(kingdom) && CityStateService.IsCityState(kingdom) && !kingdom.IsInEmpire() && kingdom.capital != null;

    public static PolisState Of(Kingdom kingdom) => Applies(kingdom) ? kingdom.GetOrCreate().polis : null;

    private static PolisState Book(Kingdom kingdom) => kingdom.GetOrCreate().polis ??= new PolisState { since = Now };

    private static bool Shares(Kingdom a, Kingdom b) => a.HasRulerPerson() && b.HasRulerPerson() && RulerPersonText.SameRuler(a, b);

    #region 盟会

    private static List<Kingdom> League(Kingdom kingdom) => kingdom.hasAlliance() ? kingdom.getAlliance().kingdoms_hashset.Where(Applies).ToList() : new List<Kingdom>();

    // 盟主：兵最多的那一邦(同君的看谁是本家)
    public static Kingdom Leader(Kingdom kingdom)
    {
        List<Kingdom> league = League(kingdom);
        if (league.Count < 2) return null;
        long union = league.Select(member => member.GetOrCreate().union_alliance_leader_kingdom_id).FirstOrDefault(id => id >= 0L && league.Any(member => member.id == id));
        return league.FirstOrDefault(member => member.id == union && member.GetOrCreate().union_alliance_leader_kingdom_id < 0L) ??
               league.OrderByDescending(member => member.countTotalWarriors()).ThenByDescending(CityPopulationSystem.KingdomBackground).ThenBy(member => member.id).First();
    }

    private static void Tribute(Kingdom leader, PolisState state)
    {
        List<Kingdom> members = League(leader).Where(member => member != leader).ToList();
        if (members.Count == 0) return;
        if (state.tribute < 0f) state.tribute = Rules.tribute;
        // 打着仗、国库空了就多收；明君在位往下减
        bool wise = RulerQualitySystem.Of(leader) == RulerQualitySystem.Grade.Wise;
        if (Roll < Rules.raise * (leader.hasEnemies() ? 2f : 1f))
        {
            float rate = Rules.Rate(state.tribute, !wise);
            if (rate > state.tribute) Tell(leader, default, "polis_tribute_up", leader.GetKingdomName(), (rate * 100f).ToString("0"));
            state.tribute = rate;
        }
        foreach (Kingdom member in members)
        {
            int due = (int)Math.Max(0d, Math.Min(int.MaxValue, member.GetMoney() * (double)state.tribute));
            if (due > 0)
            {
                member.SubMoney(due, TreasuryCategory.Gift);
                leader.AddMoney(due, TreasuryCategory.Gift);
            }
            PolisState book = Book(member);
            book.resent = Rules.Resent(book.resent, state.tribute);
            if (book.resent >= Rules.leave_at && Roll < Rules.leave) Leave(member, book, leader);
        }
    }

    // 退盟：与盟主同君的，另立本地的君主
    private static void Leave(Kingdom member, PolisState book, Kingdom leader)
    {
        if (DiplomacyLaws.AllianceBlocked || SecessionGate.Forbids()) return;
        bool shared = Shares(member, leader);
        if (member.hasAlliance()) member.getAlliance().leave(member);
        member.GetOrCreate().union_alliance_leader_kingdom_id = -1L;
        if (shared) Enthrone(member);
        book.resent = 0f;
        Tell(member, default, "polis_left", member.GetKingdomName(), leader.GetKingdomName());
    }

    // 受强邻威胁、还没入盟的城邦，投到近处最强的一邦名下(不换君主)
    private static void Seek(Kingdom kingdom)
    {
        if (kingdom.hasAlliance() || DiplomacyLaws.AllianceBlocked || Roll >= Rules.league) return;
        float own = CityPopulationSystem.KingdomBackground(kingdom);
        bool threatened = kingdom.hasEnemies() || World.world.kingdoms.list.Any(other => Alive(other) && other != kingdom && !Applies(other) &&
            CityPopulationSystem.KingdomBackground(FrontSystem.Realm(other)) > own * Rules.threat && RoyalMarriageSystem.Nearby(kingdom, other));
        if (!threatened) return;
        Kingdom leader = World.world.kingdoms.list.Where(other => other != kingdom && Applies(other) && !kingdom.isEnemy(other) && RoyalMarriageSystem.Nearby(kingdom, other) &&
                (!other.hasAlliance() || Leader(other) == other && League(other).Count < Rules.league_most))
            .OrderByDescending(CityPopulationSystem.KingdomBackground).ThenBy(other => other.id).FirstOrDefault();
        if (leader == null || CityPopulationSystem.KingdomBackground(leader) < own) return;
        PersonalUnionService.JoinAlliance(leader, kingdom);
        if (!kingdom.hasAlliance() || !leader.hasAlliance() || kingdom.getAlliance() != leader.getAlliance()) return;
        if (League(leader).Count == 2) PersonalUnionService.NameAllianceAfterLeader(leader);
        Book(kingdom).resent = 0f;
        Tell(kingdom, default, "polis_joined", kingdom.GetKingdomName(), leader.GetKingdomName());
    }

    #endregion

    #region 赛会

    private static List<Kingdom> Greeks() => World.world.kingdoms.list.Where(Greek).ToList();
    private static City Host() => World.world.cities.list.Where(city => Alive(city) && city.GetOrCreate().festival != null).OrderBy(city => city.id).FirstOrDefault();

    // 停战到何时(世界时间)；WarGate.Forbidden 常来问，只记在内存里，读档后由每年那一趟重记
    private static double _truce = -1d;

    public static bool Truce(Kingdom a, Kingdom b) => _truce >= 0d && Rules.enabled && World.world.getCurWorldTime() is var now && now < _truce && now >= _truce - Rules.games_truce_months * 5d &&
        Greek(a) && Greek(b);

    public static void Festival()
    {
        if (!Rules.enabled) return;
        List<Kingdom> greeks = Greeks();
        if (greeks.Count < Rules.games_least) return;
        City host = Host();
        if (host == null)
        {
            // 头一回：不挑最强的都城，挑一座最小的，谁也不靠谁
            host = greeks.SelectMany(kingdom => kingdom.cities).Where(city => Alive(city) && CultureService.GetMainCulture(city, false) == Culture)
                .OrderBy(CityPopulationSystem.GetBackgroundTotal).ThenBy(city => city.id).FirstOrDefault();
            if (host == null) return;
            host.GetOrCreate().festival = new FestivalState();
        }
        FestivalState state = host.GetOrCreate().festival;
        if (state.last >= 0d && Date.getYearsSince(state.last) < Rules.games_years)
        {
            _truce = state.last + Rules.games_truce_months * 5d;
            return;
        }
        Kingdom home = greeks[UnityEngine.Random.Range(0, greeks.Count)];
        PersonView winner = Champion(home);
        if (!winner.Exists) return;
        state.last = Now;
        state.count++;
        state.winner = winner.Name;
        state.home = home.GetKingdomName();
        _truce = Now + Rules.games_truce_months * 5d;
        winner.AddRenown(Rules.games_renown);
        if (Applies(home)) Book(home).glory = Now;
        Tell(host.kingdom, winner, "polis_games", Title(host), state.count, winner.Name, state.home);
    }

    // 谁去争冠：都城的城主，没有的由君主
    private static PersonView Champion(Kingdom kingdom)
    {
        PersonView leader = kingdom.capital.LeaderPerson();
        return leader.Alive ? leader : kingdom.HasRulerPerson() ? kingdom.RulerPerson() : default;
    }

    public static string Title(City host) => string.Format(LM.Get("polis_games_name"), host.GetCityName());

    #endregion

    #region 内争

    private static void Strife(Kingdom kingdom, PolisState state)
    {
        float unrest = kingdom.capital.GetOrCreate().stability is { } stability ? Math.Max(0f, 60f - stability.stability) / 60f : 0f;
        int reign = Date.getYearsSince(state.since);
        state.strife = Rules.Strife(state.strife, unrest, kingdom.hasEnemies(), state.form, reign);
        if (state.strife < Rules.strife_at || Roll >= Rules.strife) return;
        int before = state.form, form = Rules.Turn(before, Roll);
        // 与盟主同君的城邦里翻了盘，就是赶走了盟主派来的人
        Kingdom leader = Leader(kingdom);
        if (leader != null && leader != kingdom && Shares(leader, kingdom)) kingdom.GetOrCreate().union_alliance_leader_kingdom_id = -1L;
        if (!Enthrone(kingdom)) return;
        state.form = form;
        state.since = Now;
        state.strife = 0f;
        PersonView ruler = kingdom.RulerPerson();
        Tell(kingdom, ruler, before == PolisRules.Tyrant ? "polis_tyrant_out" : "polis_turn_" + form, kingdom.GetKingdomName(), ruler.Name, LM.Get("polis_form_" + form));
    }

    // 换本城的人当君主：城主，已经是君主的另补一位
    private static bool Enthrone(Kingdom kingdom)
    {
        City city = kingdom.capital;
        PersonView old = kingdom.RulerPerson();
        if (!city.HasLeaderPerson() || city.LeaderPerson().Id == old.Id) CityLeaders.Vacate(city);
        if (!city.HasLeaderPerson()) CityPopulationSystem.EnsureLeader(city);
        PersonView leader = city.LeaderPerson();
        if (!leader.Alive || leader.Id == old.Id || leader.IsKing) return false;
        if (old.Exists) KingdomRulers.Vacate(kingdom);
        return KingdomFounding.Crown(kingdom, leader, city);
    }

    #endregion

    #region 殖民城

    // 新城邦认母(见 CityStateService.OnCityBuilt、EnforceOneCity)
    public static void Bear(Kingdom mother, Kingdom colony)
    {
        if (!Rules.enabled || !Alive(mother) || !Alive(colony) || CultureService.GetRealmCulture(mother) != Culture || CultureService.GetRealmCulture(colony) != Culture) return;
        PolisState state = Book(colony);
        state.mother = mother.id;
        state.born = Now;
        if (mother.GetOrCreate().polis != null) state.form = mother.GetOrCreate().polis.form;
    }

    public static bool Kin(Kingdom a, Kingdom b)
    {
        bool Child(Kingdom child, Kingdom parent) => child?.data != null && parent?.data != null && child.GetOrCreate().polis is { mother: >= 0L } state && state.mother == parent.id &&
            Date.getYearsSince(state.born) < Rules.kin_years;
        return Rules.enabled && (Child(a, b) || Child(b, a));
    }

    public static int KinOpinion(Kingdom a, Kingdom b) => Kin(a, b) ? Rules.kin_opinion : 0;

    private static void Sail(Kingdom kingdom, PolisState state)
    {
        if (kingdom.hasEnemies() || !WorldLawLibrary.world_law_kingdom_expansion.isEnabled() || CityPopulationSystem.GetBackgroundTotal(kingdom.capital) < Rules.colony_people ||
            state.sailed >= 0d && Date.getYearsSince(state.sailed) < Rules.colony_rest || kingdom.GetMoney() < Rules.colony_cost * 2 || Roll >= Rules.colony) return;
        state.sailed = Now;
        TileZone site = ColonySystem.FindSite(kingdom, out _, Rules.colony_distance, false);
        if (site == null) return;
        City city = ColonySystem.Plant(kingdom, site, Rules.colony_settlers, out _);
        if (!Alive(city)) return;
        kingdom.SubMoney(Rules.colony_cost, TreasuryCategory.Construction);
        // 分立成子邦由 CityStateService.EnforceOneCity 下个月办，认母在那里
        Tell(kingdom, default, "polis_colony", kingdom.GetKingdomName(), city.GetCityName());
    }

    #endregion

    public static void Yearly(Kingdom kingdom)
    {
        if (!Applies(kingdom)) return;
        PolisState state = Book(kingdom);
        Seek(kingdom);
        if (Leader(kingdom) == kingdom) Tribute(kingdom, state);
        else if (!kingdom.hasAlliance()) state.resent = 0f;
        if (kingdom.HasRulerPerson()) Strife(kingdom, state);
        Sail(kingdom, state);
    }

    // 征兵几成(见 CityPopulationSystem.LevyBackground)
    public static float LevyFactor(City city) => Of(city?.kingdom) is { } state ? Rules.Levy(state.form) : 1f;

    // 城里安定度加减几分(见 CityStabilitySystem.LocalPressures)
    public static float StabilityShift(City city) => Of(city?.kingdom) is { } state ? Rules.Calm(state.form, Date.getYearsSince(state.since), state.strife,
        state.glory >= 0d && Date.getYearsSince(state.glory) < Rules.glory_years) : 0f;

    #region 界面用

    public static string Text(Kingdom kingdom)
    {
        if (Of(kingdom) is not { } state) return null;
        string separator = LM.Get("list_separator"), text = string.Format(LM.Get("polis_text"), LM.Get("polis_form_" + state.form), state.strife.ToString("0"));
        Kingdom leader = Leader(kingdom);
        if (leader == kingdom) text += separator + string.Format(LM.Get("polis_text_leader"), League(kingdom).Count - 1, (Math.Max(0f, state.tribute) * 100f).ToString("0"));
        else if (leader != null) text += separator + string.Format(LM.Get("polis_text_member"), leader.GetKingdomName(), state.resent.ToString("0"));
        Kingdom mother = state.mother >= 0L ? World.world.kingdoms.get(state.mother) : null;
        if (Alive(mother)) text += separator + string.Format(LM.Get("polis_text_mother"), mother.GetKingdomName());
        return text;
    }

    public static string HostText(City city) => Alive(city) && city.GetOrCreate().festival is { count: > 0 } state
        ? string.Format(LM.Get("polis_host_text"), Title(city), state.count, state.winner, state.home) : null;

    #endregion

    private static void Tell(Kingdom kingdom, PersonView person, string key, params object[] args)
    {
        string text = string.Format(LM.Get(key), args);
        TranslateHelper.LogEventMessage(text, kingdom);
        if (person.Exists) person.Note(text);
        LogService.LogInfo($"[EmpireCraft][城邦] {kingdom.GetKingdomName()}：{text}");
    }
}
