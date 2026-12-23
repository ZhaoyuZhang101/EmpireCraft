using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;

namespace EmpireCraft.Scripts.GeneralSystems;

// 王位之争·给界面看的：从先君到争位者的世系、各种结局的把握
public static partial class ThroneWarSystem
{
    // 从先君走到这位争位者经过的人(两头都在内)，level 是比先君高几辈(负)、低几辈(正)；血缘断了的只有两头
    public static List<(PersonalClanIdentity person, int level)> Lineage(ThroneWarState state, ThroneClaimant claimant)
    {
        PersonalClanIdentity dead = SpecificClanManager.getPerson(state.dead_identity), end = SpecificClanManager.getPerson(claimant.identity);
        List<(PersonalClanIdentity person, int level)> line = Path(dead, end);
        if (line.Count > 0 || dead == null || end == null) return line;
        // 凭妻子的血缘来争的：走到妻子，再接上他本人
        PersonalClanIdentity wife = end.lover.identity > 0 ? SpecificClanManager.getPerson(end.lover.identity) : null;
        line = Path(dead, wife);
        if (line.Count > 0)
        {
            line.Add((end, line[line.Count - 1].level + 1));
            return line;
        }
        return new List<(PersonalClanIdentity, int)> { (dead, 0), (end, 0) };
    }

    private static List<(PersonalClanIdentity person, int level)> Path(PersonalClanIdentity dead, PersonalClanIdentity end)
    {
        var line = new List<(PersonalClanIdentity, int)>();
        if (dead == null || end == null) return line;
        var from = new Dictionary<long, (long before, int level)> { [dead.id] = (-1L, 0) };
        var queue = new Queue<PersonalClanIdentity>();
        queue.Enqueue(dead);
        while (queue.Count > 0 && !from.ContainsKey(end.id) && from.Count < 2000)
        {
            PersonalClanIdentity person = queue.Dequeue();
            int level = from[person.id].level;
            // 先往上再往下：同样远近的取父系一边
            // 往下走过就不再往上：不经子女绕到配偶那边
            bool down = person.id != dead.id && from[person.id].before is var before && before >= 0L && level > from[before].level;
            foreach ((long id, int step) in (down ? new (long, int)[0] : new[] { (person.father, -1), (person.mother, -1) }).Concat((person.children ?? new List<long>()).Select(child => (child, 1))))
            {
                if (id <= 0 || from.ContainsKey(id)) continue;
                PersonalClanIdentity next = SpecificClanManager.getPerson(id);
                if (next == null) continue;
                from[id] = (person.id, level + step);
                queue.Enqueue(next);
            }
        }
        if (!from.ContainsKey(end.id)) return line;
        for (long at = end.id; at >= 0L; at = from[at].before) line.Insert(0, (SpecificClanManager.getPerson(at), from[at].level));
        return line;
    }

    public static (float one, float union, float split, float bought) Endings(Kingdom kingdom, ThroneWarState state)
    {
        List<ThroneClaimant> left = Standing(state);
        return ThroneWarRules.Endings(Odds(kingdom, state, left), left.Select(Foreign).ToList());
    }

    public static Kingdom Home(ThroneClaimant claimant) => Realm(claimant.home);

    public static List<Kingdom> Backers(ThroneClaimant claimant) => claimant.backers.Select(Realm).Where(realm => realm != null).ToList();

    public static City LordCity(ThroneLord lord) => CityOf(lord.city);
}
