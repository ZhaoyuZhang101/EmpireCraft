using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI.KingdomAI;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GeneralSystems.Decisions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.Regimes;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 夺位、立储两件谋划(群友"考虑夺位的谋划吗？和立储"，用户 2026-12-17 选"加成可手动发起的谋划")。只由人亲自发起
// (SchemeDef.People，见 DecisionSystem)，各国自己的夺嫡、册立照旧走每年那几条：
//   · 夺位：宗室、权臣、统帅、派系首领、城主、在朝的官，拥立一位成年宗室(自己是宗室的可以拥立自己)。成败照宫门之变：
//     发起人与被拥立者的本部(统兵的按所统军团，否则按实力折算的亲兵)对京城禁军，伏击者占先手。成则旧君退位，
//     成年的储君被杀；败则两人都按律论处、伏诛。不立帝国的独立王国也行，没有禁军的按国君自己的亲兵算；
//   · 立储：世袭的国，国君从子嗣里册立一位；没有可继位的子嗣才能从宗室里择。立过的可以改立，算废太子。
public static partial class PrinceStruggleSystem
{
    public const string SeizePlot = "seize_throne", NameHeirPlot = "name_heir";
    private const int MaxOffered = 12;

    public static void Register()
    {
        DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
        {
            id = SeizePlot, path_icon = "ui/icons/plots/plot_seize_throne", group_id = DecisionSystem.Group, is_basic_plot = true, min_level = 0,
            min_intelligence = 0, min_diplomacy = 0, min_warfare = 0, min_stewardship = 0, money_cost = 0, progress_needed = 24f, can_be_done_by_leader = true, check_target_actor = true
        }), new SchemeDef
        {
            Roles = SchemeRole.Royal | SchemeRole.Minister | SchemeRole.FactionLeader | SchemeRole.Commander,
            People = ctx => Claimants(ctx.Person, Court(ctx)),
            PersonNote = (ctx, claimant) => Mathf.RoundToInt(SeizeOdds(ctx.Person, claimant, Court(ctx)) * 100f) + "%",
            Possible = ctx => Claimants(ctx.Person, Court(ctx)).Count > 0,
            Begin = ctx => Claims(ctx.TargetPerson, Court(ctx)),
            Continue = ctx => !KingdomRulers.IsRulerOf(ctx.Person, Court(ctx)) && Claims(ctx.TargetPerson, Court(ctx)),
            Execute = ctx => Seize(ctx.Person, ctx.TargetPerson, Court(ctx))
        });
        DecisionSystem.Define(AssetManager.plots_library.add(new PlotAsset
        {
            id = NameHeirPlot, path_icon = "ui/icons/plots/plot_name_heir", group_id = DecisionSystem.Group, is_basic_plot = true, min_level = 0,
            min_intelligence = 0, min_diplomacy = 0, min_warfare = 0, min_stewardship = 0, money_cost = 0, progress_needed = 12f, can_be_done_by_king = true, check_target_actor = true
        }), new SchemeDef
        {
            People = Heirs,
            PersonNote = (_, heir) => heir.Age.ToString(),
            Possible = ctx => Heirs(ctx).Count > 0,
            Begin = ctx => Heirs(ctx).Any(person => person.Id == ctx.TargetPerson.Id),
            Continue = ctx => Heirs(ctx).Any(person => person.Id == ctx.TargetPerson.Id),
            Execute = ctx =>
            {
                if (Heirs(ctx).All(person => person.Id != ctx.TargetPerson.Id)) return false;
                HeirNamingSystem.Name(ctx.Realm, ctx.Realm.RulerPerson(), ctx.TargetPerson);
                return true;
            }
        });
    }

    // ───────── 立储 ─────────
    private static List<PersonView> Heirs(SchemeContext ctx)
    {
        Kingdom realm = ctx.RulesRealm ? ctx.Realm : null;
        if (realm == null || !HeirNamingSystem.MayName(realm)) return new List<PersonView>();
        long named = realm.HasDesignatedHeir() ? realm.DesignatedHeirPerson().Id : -1L;
        return EmpireCraftKingdomBehCheckHeir.DesignationPool(realm).Where(person => person.Alive && person.Id > 0 && person.Id != named).Take(MaxOffered).ToList();
    }

    // ───────── 夺位 ─────────
    // 夺的是谁家的位：帝国看朝廷，独立王国看本国
    private static Kingdom Court(SchemeContext ctx)
    {
        Empire empire = ctx.Empire;
        Kingdom core = empire?.data != null && !empire.isRekt() && !empire.IsArchived() ? empire.CoreKingdom : ctx.Realm;
        return core?.data != null && !core.isRekt() ? core : null;
    }

    private static bool Inside(Kingdom realm, Kingdom core) =>
        realm != null && (realm == core || core.GetEmpire() is { } empire && empire.CoreKingdom == core && realm.GetEmpire() == empire);

    private static bool Hereditary(Kingdom core) =>
        core != null && core.HasRulerPerson() && EmpireCraftKingdomBehCheckKing.NeedSuccession(core) && !TransmigrantSystem.IsTransmigrant(core) && !PapacySystem.ElectsRuler(core);

    // 这家王室里够格坐上去的：成年、在本朝境内、自己没有别的王位，不立女主的国只认男
    private static bool Claims(PersonView person, Kingdom core, bool checkedCourt = false)
    {
        if (!checkedCourt && !Hereditary(core) || !person.Alive || !person.Adult) return false;
        PersonView ruler = core.RulerPerson();
        SpecificClan house = FactionPeople.ClanOf(ruler);
        return house != null && person.Id > 0 && person.Id != ruler.Id && FactionPeople.ClanOf(person) == house &&
               (person.Male || !EmpireCraftKingdomBehCheckHeir.MaleOnlyThrone(core)) && KingdomRulers.RealmOf(person) == null &&
               Inside(DecisionSystem.RealmOf(person), core);
    }

    // 王室里能坐上去的几位，实力大的在前(谋划页也拿它列出能出面的宗室)
    public static List<PersonView> Royals(Kingdom core)
    {
        if (!Hereditary(core)) return new List<PersonView>();
        SpecificClan house = FactionPeople.ClanOf(core.RulerPerson());
        if (house == null) return new List<PersonView>();
        return KinRoster.Lineage(house).Where(person => person != null && person.is_alive).Select(PersonView.Of).Where(person => Claims(person, core, true))
            .OrderByDescending(PersonStrength).Take(MaxOffered).ToList();
    }

    private static List<PersonView> Claimants(PersonView initiator, Kingdom core)
    {
        if (core == null || KingdomRulers.IsRulerOf(initiator, core)) return new List<PersonView>();
        List<PersonView> royals = Royals(core);
        // 自己够格的排头一个
        if (!Claims(initiator, core)) return royals;
        royals.RemoveAll(person => person.Id == initiator.Id);
        royals.Insert(0, initiator);
        return royals;
    }

    private static float Force(PersonView person) =>
        CorpsSystem.CorpsOf(person) is { } corps ? Mathf.Max(corps.strength, 1f) : Mathf.Max(1f, PersonStrength(person) * RetainersPerStrength);

    private static (float ours, float guards) SeizeForces(PersonView initiator, PersonView claimant, Kingdom core)
    {
        float ours = Force(initiator), guards = GuardForce(core);
        if (claimant.Id != initiator.Id && (CorpsSystem.CorpsOf(claimant) is not { } corps || corps != CorpsSystem.CorpsOf(initiator))) ours += Force(claimant);
        if (guards <= 0f) guards = Mathf.Max(1f, PersonStrength(core.RulerPerson()) * RetainersPerStrength);
        return (ours, guards);
    }

    private static float SeizeOdds(PersonView initiator, PersonView claimant, Kingdom core)
    {
        if (core == null) return 0f;
        (float ours, float guards) = SeizeForces(initiator, claimant, core);
        return GateOdds(ours, guards);
    }

    // 举事。真动了手(不论成败)返回 true
    private static bool Seize(PersonView initiator, PersonView claimant, Kingdom core)
    {
        if (!Claims(claimant, core)) return false;
        Empire empire = core.GetEmpire() is { } found && found.CoreKingdom == core ? found : null;
        (float ours, float guards) = SeizeForces(initiator, claimant, core);
        PersonView ruler = core.RulerPerson(), heir = core.GetHeirPerson();
        Actor old = KingdomRulerSummon.Take(core, null, out bool fresh);
        Actor successor = old == null ? null
            : claimant.Body ?? KinRoster.RealizeFirst(new[] { claimant.Identity }, actor => actor.isAlive() && !actor.IsRulerPerson(), 1);
        if (successor == null)
        {
            if (old != null) KingdomRulerSummon.Release(old, fresh);
            return false;
        }
        try
        {
            bool alone = initiator.Id == claimant.Id;
            string name = successor.getName(), led = alone ? name : initiator.Name;
            string gate = string.Format(LM.Get("palace_gate_coup_name"), core.capital?.GetCityName() ?? core.GetKingdomName());
            string mine = CorpsSystem.ShortStrength(ours), theirs = CorpsSystem.ShortStrength(guards);
            if (UnityEngine.Random.value < GateOdds(ours, guards))
            {
                Tell(empire, core, string.Format(LM.Get(alone ? "throne_seized_history" : "throne_seized_for_history"), gate, led, name, ruler.Name, mine, theirs), successor);
                if (heir.Alive && heir.Adult && heir.Id != claimant.Id && heir.Id != initiator.Id)
                {
                    Bio(PersonView.Of(successor), BiographySystem.Format("bio_prince_coup_winner", heir.Name), heir);
                    Kill(heir, BiographySystem.Format("death_cause_coup", led), successor);
                }
                if (!alone) Bio(initiator, BiographySystem.Format("bio_throne_backer", name), PersonView.Of(successor));
                Install(core, successor, NoteCoup);
            }
            else
            {
                Tell(empire, core, string.Format(LM.Get(alone ? "throne_seize_failed_history" : "throne_seize_failed_for_history"), gate, led, name, mine, theirs), successor);
                string cause = BiographySystem.Format("death_cause_strife_lost", ruler.Name);
                LawEvents.FailedUsurper(successor, core, "law_reason_failed_coup");
                BiographySystem.Kill(successor, cause, old, executed: true);
                if (!alone)
                {
                    if (initiator.Body != null) LawEvents.FailedUsurper(initiator.Body, core, "law_reason_failed_coup");
                    if (PersonView.Of(initiator.Id, initiator.Identity?.id ?? -1L).Alive) Kill(initiator, cause, old, executed: true);
                }
            }
            Shake(core, 4f);
            return true;
        }
        finally
        {
            if (old.isAlive()) KingdomRulerSummon.Release(old, fresh);
        }
    }

    private static void Tell(Empire empire, Kingdom core, string text, Actor actor)
    {
        if (empire != null) Record(empire, text, actor);
        else EventRecorder.Record(core, text, actor);
    }
}
