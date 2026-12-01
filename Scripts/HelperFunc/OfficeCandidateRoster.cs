using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GeneralSystems;
using UnityEngine;

namespace EmpireCraft.Scripts.HelperFunc;

// 同帧的多个职位共享有序名单；资格、官职、随机评分仍在每次选择时重新检查。
internal static class OfficeCandidateRoster
{
    private sealed class Entry
    {
        internal object World, Source;
        internal int Frame = -1, Count;
        internal long Revision;
        internal Actor[] Actors;
    }
    private static readonly ConditionalWeakTable<Kingdom, Entry> Entries = new();
    private static long _revision;
    public static long Builds { get; private set; }
    public static long Hits { get; private set; }
    public static void Invalidate() { if (CityPopulationSystem.AbstractPopulationEnabled) _revision++; }

    public static IEnumerable<Actor> Empire(IEnumerable<Kingdom> kingdoms)
    {
        if (kingdoms == null) yield break;
        var seen = new HashSet<Kingdom>();
        foreach (Kingdom kingdom in kingdoms.ToArray())
        {
            if (kingdom?.data == null || kingdom.isRekt() || !seen.Add(kingdom) || AncientWarfareCompatibility.Owns(kingdom)) continue;
            var units = kingdom.units;
            if (units == null) continue;
            Entry entry = Entries.GetOrCreateValue(kingdom);
            if (entry.Actors == null || entry.Frame != Time.frameCount || entry.Revision != _revision ||
                !ReferenceEquals(entry.World, World.world) || !ReferenceEquals(entry.Source, units) || entry.Count != units.Count)
            {
                entry.Actors = units.ToArray(); entry.Frame = Time.frameCount; entry.Revision = _revision;
                entry.World = World.world; entry.Source = units; entry.Count = units.Count; Builds++;
            }
            else Hits++;
            foreach (Actor actor in entry.Actors)
            {
                if (kingdom.data == null || kingdom.isRekt()) break;
                if (actor?.data == null || actor.asset == null || !actor.isAlive() || actor.asset.is_boat || actor.kingdom != kingdom ||
                    AncientWarfareCompatibility.Owns(actor)) continue;
                yield return actor;
            }
        }
    }

    #region 没有实体的候补官员(2026-12-01 朝堂人物纯数据化第 7 期)
    // 纯净地图下官员是纯数据：族谱里在世、地图上没有实体，留着官身(做过官的、中了举的)或有科名(举人、贡士、进士)的人。
    //   · 读档、换世界后头一回取用时按人物表扫一遍(ResetData 由 People.ResetWorldState 调)，之后增量：新入谱、新中举、卸任、
    //     并回人口留着官身的人随手记上(Remember / RememberId)；
    //   · 按所在国分桶，至多每 RegroupSeconds 真实秒整理一遍(人随城换了主人、死了、落成了的挪桶或剔掉)，平时只把新记上的人放进桶；
    //   · 取用时仍按人物视图复核在世、没有实体、所在城属于要的国
    private const float RegroupSeconds = 60f;
    private static readonly HashSet<long> DataIds = new();
    private static readonly Dictionary<long, List<long>> ByKingdom = new();
    private static readonly List<long> Pending = new();
    private static bool _scanned;
    private static float _groupedAt = -1f;

    public static void ResetData()
    {
        DataIds.Clear();
        ByKingdom.Clear();
        Pending.Clear();
        _scanned = false;
        _groupedAt = -1f;
    }

    public static void Remember(PersonView person)
    {
        if (person.Virtual && person.Id > 0) RememberId(person.Id);
    }

    // 按人物编号记上(并回人口那一刻人物视图还认不全，下回取用时再归桶)
    public static void RememberId(long id)
    {
        if (id > 0 && DataIds.Add(id)) Pending.Add(id);
    }

    // 这些国(所在城现在的主人)里没有实体的候补官员
    public static List<PersonView> DataPeople(IEnumerable<Kingdom> kingdoms)
    {
        var result = new List<PersonView>();
        if (kingdoms == null || World.world == null) return result;
        var wanted = new HashSet<Kingdom>(kingdoms.Where(kingdom => kingdom?.data != null && !kingdom.isRekt()));
        if (wanted.Count == 0) return result;
        EnsureIndex();
        foreach (Kingdom kingdom in wanted)
        {
            if (!ByKingdom.TryGetValue(kingdom.data.id, out List<long> ids)) continue;
            foreach (long id in ids)
            {
                PersonView person = Resolve(id);
                if (person.Exists && person.Kingdom == kingdom) result.Add(person);
            }
        }
        return result;
    }

    private static PersonView Resolve(long id)
    {
        EmpireCraft.Scripts.Data.Person record = People.Get(id);
        if (record == null || !record.Alive) return default;
        PersonView person = PersonView.Of(record);
        return person.Virtual && person.Identity != null ? person : default;
    }

    private static void EnsureIndex()
    {
        if (!_scanned)
        {
            _scanned = true;
            DataIds.Clear();
            Pending.Clear();
            foreach (EmpireCraft.Scripts.Data.Person person in People.All)
            {
                if (person == null || !person.Alive || person.identity <= 0) continue;
                bool scholar = person.traits != null &&
                               (person.traits.Contains("juren") || person.traits.Contains("gongshi") || person.traits.Contains("jingshi"));
                if (!scholar && PersonExtras.Get(person.id)?.officeIdentity == null) continue;
                if (People.Body(person) != null) continue;
                DataIds.Add(person.id);
            }
            _groupedAt = -1f;
        }
        float clock = Time.unscaledTime;
        if (_groupedAt < 0f || clock - _groupedAt >= RegroupSeconds)
        {
            _groupedAt = clock;
            Pending.Clear();
            ByKingdom.Clear();
            var gone = new List<long>();
            foreach (long id in DataIds)
            {
                PersonView person = Resolve(id);
                if (!person.Exists)
                {
                    // 死了、落成了的剔掉；人物表还没建条目、族谱上还是在世虚拟族人的(刚入谱)留着下回再认
                    bool fresh = People.Get(id) == null &&
                                 EmpireCraft.Scripts.System.SpecificClanManager._actorToPersonLookup.TryGetValue(id, out var identity) &&
                                 identity is { is_alive: true, is_virtual: true };
                    if (!fresh) gone.Add(id);
                    continue;
                }
                Place(id, person.Kingdom);
            }
            foreach (long id in gone) DataIds.Remove(id);
            return;
        }
        if (Pending.Count == 0) return;
        foreach (long id in Pending.ToArray())
        {
            PersonView person = Resolve(id);
            if (person.Exists) Place(id, person.Kingdom);
        }
        Pending.Clear();
    }

    private static void Place(long id, Kingdom kingdom)
    {
        if (kingdom?.data == null) return;
        if (!ByKingdom.TryGetValue(kingdom.data.id, out List<long> ids)) ByKingdom[kingdom.data.id] = ids = new List<long>();
        if (!ids.Contains(id)) ids.Add(id);
    }
    #endregion
}
