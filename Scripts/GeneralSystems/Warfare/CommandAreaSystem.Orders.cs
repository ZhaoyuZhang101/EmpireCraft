using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.GamePatches;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;

namespace EmpireCraft.Scripts.GeneralSystems;

// 都督区的任免(军事页「都督」签用，见 MilitaryPage.Command)：加授、增镇、减镇、收兵权。朝廷自己的任免见 Scan
public static partial class CommandAreaSystem
{
    // 这国的朝廷设不设都督
    public static bool Available(Kingdom core) =>
        Alive(core) && CorpsSystem.Enabled && core.GetEmpire() is Empire empire && !empire.isRekt() && empire.CoreKingdom == core && Eligible(empire);

    public static List<CommandAreaData> RegionalOf(Empire empire) =>
        empire?.data?.command_areas?.Where(area => area is { supreme: false }).ToList() ?? new List<CommandAreaData>();

    // 还没归哪个都督、听朝廷调遣、养着兵的成员国
    private static List<Kingdom> Free(Empire empire)
    {
        List<CommandAreaData> areas = RegionalOf(empire);
        return empire.kingdoms_list.Where(kingdom => Alive(kingdom) && kingdom != empire.CoreKingdom && EmpirePeacePatch.Obeys(empire, kingdom) &&
            kingdom.GetRegime()?.IsAllowArmy() == true && !areas.Any(area => area.members.Contains(kingdom.id))).ToList();
    }

    private static bool Fit(PersonView ruler) => ruler.Alive && ruler.Adult && ruler.Identity != null;

    private static IEnumerable<Kingdom> Beside(Kingdom kingdom) => kingdom.cities.Where(city => city?.neighbours_cities != null)
        .SelectMany(city => city.neighbours_cities).Select(city => city?.kingdom).Where(other => other != null && other != kingdom).Distinct();

    // 能加授兼镇的国君，边患重、会打仗、有名望的在前；边上没有可兼的镇的不算
    public static List<(Kingdom kingdom, PersonView ruler, float danger)> Candidates(Empire empire)
    {
        List<Kingdom> free = Free(empire);
        return free.Select(kingdom => (kingdom, ruler: kingdom.RulerPerson(), danger: FrontSystem.BorderDanger(kingdom)))
            .Where(entry => Fit(entry.ruler) && Beside(entry.kingdom).Any(free.Contains))
            .OrderByDescending(entry => Merit(entry.ruler, entry.danger)).ToList();
    }

    // 挨着 have 里任一镇、还能并进来的；满了就没有
    public static List<Kingdom> Joinable(Empire empire, ICollection<Kingdom> have) =>
        have.Count >= CommandRules.Config.area_max_members ? new List<Kingdom>()
            : Free(empire).Where(kingdom => !have.Contains(kingdom) && Beside(kingdom).Any(have.Contains)).ToList();

    public static bool Join(Empire empire, CommandAreaData area, Kingdom kingdom)
    {
        if (!RegionalOf(empire).Contains(area) || !Joinable(empire, MembersOf(empire, area)).Contains(kingdom)) return false;
        area.members.Add(kingdom.id);
        Refresh();
        return true;
    }

    // 减镇：本镇不能减，至少留够一区的数；都督记恨，跋扈涨一截
    public static bool Leave(Empire empire, CommandAreaData area, Kingdom kingdom)
    {
        if (!RegionalOf(empire).Contains(area) || !CanLeave(area, kingdom)) return false;
        area.members.Remove(kingdom.id);
        area.defiance = UnityEngine.Mathf.Clamp(area.defiance + CommandRules.Config.trim_anger, 0f, 100f);
        Refresh();
        return true;
    }

    public static bool CanLeave(CommandAreaData area, Kingdom kingdom) =>
        kingdom != null && kingdom.id != area.seat_kingdom_id && area.members.Contains(kingdom.id) &&
        area.members.Count > CommandRules.Config.area_min_members;

    // 收兵权时拒命起兵的机会；不许自立时不会反
    public static float ResistChance(Empire empire, CommandAreaData area) => SecessionGate.Forbids() ? 0f
        : CommandRules.Config.Resist(area.defiance, Troops(MembersOf(empire, area)), Troops(new[] { empire.CoreKingdom }), Ambitious(HolderOf(area)));

    // 收兵权：肯听的还镇，不肯的起兵。返回反了没有
    public static bool Relieve(Empire empire, CommandAreaData area)
    {
        if (!RegionalOf(empire).Contains(area)) return false;
        PersonView holder = HolderOf(area);
        bool rebelled = holder.Alive && UnityEngine.Random.value < ResistChance(empire, area) &&
                        Rebel(empire, area, holder, "command_trim_rebel_history");
        if (!rebelled) Dissolve(empire, area, holder, "command_trimmed_history");
        Refresh();
        return rebelled;
    }

    public static int YearsOf(CommandAreaData area) => UnityEngine.Mathf.Max(0, Date.getYearsSince(area.since));
}
