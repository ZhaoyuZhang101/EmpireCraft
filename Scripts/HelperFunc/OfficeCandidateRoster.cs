using System;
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
    //     整理分几回做(一回 RegroupPerCall 人)，没整理完照用旧桶；
    //   · 取用时仍按人物视图复核在世、没有实体、所在城属于要的国；
    //   · 挑最合适的一位(Best)：各桶按科名、才干、年纪排好序存着，从高往低看，后面的不可能更好就停
    //     (以前每补一个官都把全帝国的候补逐个核一遍再排序，12-15 日志大战时一次七八毫秒)。
    //     排好的顺序至多沿用 RankWorldSeconds 世界秒、RankRealSeconds 真实秒(后一条管暂停时神力改人)
    private const float RegroupSeconds = 60f;
    private const int RegroupPerCall = 400;
    private const double RankWorldSeconds = 60d;
    private const float RankRealSeconds = 3f;

    private sealed class Bucket
    {
        public readonly List<long> Ids = new();
        public List<(long id, long key)> Ranked;
        public double RankedAt;
        public float RankedClock;
    }

    private static readonly HashSet<long> DataIds = new();
    private static Dictionary<long, Bucket> ByKingdom = new();
    // 正在整理的一轮：起轮那一刻的名单、做到第几个、新的桶
    private static Dictionary<long, Bucket> _regrouping;
    private static readonly List<long> RegroupIds = new();
    private static int _regroupCursor;
    private static readonly List<long> Pending = new();
    private static readonly HashSet<long> Moved = new();
    private static bool _scanned;
    private static float _groupedAt = -1f;

    public static void ResetData()
    {
        DataIds.Clear();
        ByKingdom.Clear();
        _regrouping = null;
        RegroupIds.Clear();
        _regroupCursor = 0;
        Pending.Clear();
        Moved.Clear();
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
        if (id <= 0) return;
        if (DataIds.Add(id)) Pending.Add(id);
        // 早就在册的又记一回(多是中了更高的科名)：排好的名册里把他挪到新的位置，不等顺序过期
        else Moved.Add(id);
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
            if (!ByKingdom.TryGetValue(kingdom.data.id, out Bucket bucket)) continue;
            foreach (long id in bucket.Ids)
            {
                PersonView person = Resolve(id);
                if (person.Exists && person.Kingdom == kingdom) result.Add(person);
            }
        }
        return result;
    }

    // 这些国的候补里最合适的一位：够格的(fits)里合择官偏好的(preferred)在先，favorsUpper 时再尽上等的(upper)，然后按排序键。
    // 同"先筛出全部、再排序取头一个"一样；favorsUpper 有了够格的人才问，只问一回(按配额掷骰)
    public static PersonView Best(IEnumerable<Kingdom> kingdoms, Func<PersonView, bool> fits, Func<PersonView, bool> preferred,
        Func<bool> favorsUpper, Func<PersonView, bool> upper)
    {
        PersonView best = default;
        if (kingdoms == null || World.world == null) return best;
        EnsureIndex();
        bool found = false, favors = false;
        int bestTier = -1, topTier = 3;
        long bestKey = 0L;
        foreach (Kingdom kingdom in new HashSet<Kingdom>(kingdoms.Where(kingdom => kingdom?.data != null && !kingdom.isRekt())))
        {
            if (!ByKingdom.TryGetValue(kingdom.data.id, out Bucket bucket)) continue;
            List<(long id, long key)> ranked = Ranked(bucket);
            for (int i = 0; i < ranked.Count; i++)
            {
                (long id, long key) = ranked[i];
                if (found && bestTier == topTier && key <= bestKey) break;
                PersonView person = Resolve(id);
                if (!person.Exists || person.Kingdom != kingdom) continue;
                int tier = preferred(person) ? 2 : 0;
                int reach = found && !favors ? tier : tier + 1;
                if (found && (reach < bestTier || reach == bestTier && key <= bestKey)) continue;
                if (!fits(person)) continue;
                if (!found)
                {
                    favors = favorsUpper();
                    topTier = favors ? 3 : 2;
                }
                if (favors && upper(person)) tier++;
                if (found && (tier < bestTier || tier == bestTier && key <= bestKey)) continue;
                found = true;
                best = person;
                bestTier = tier;
                bestKey = key;
            }
        }
        return best;
    }

    private static List<(long id, long key)> Ranked(Bucket bucket)
    {
        double now = World.world.getCurWorldTime();
        float clock = Time.unscaledTime;
        if (bucket.Ranked != null && now >= bucket.RankedAt && now - bucket.RankedAt < RankWorldSeconds &&
            clock - bucket.RankedClock < RankRealSeconds) return bucket.Ranked;
        using var timing = global::FrameProfiler.Measure("选官·名册排序");
        var ranked = new List<(long id, long key)>(bucket.Ids.Count);
        foreach (long id in bucket.Ids)
        {
            PersonView person = Resolve(id);
            if (person.Exists) ranked.Add((id, RankKey(person)));
        }
        // 稳定排序：键相同的照入桶先后
        bucket.Ranked = ranked.OrderByDescending(entry => entry.key).ToList();
        bucket.RankedAt = now;
        bucket.RankedClock = clock;
        return bucket.Ranked;
    }

    // 排序键(大的在先)：科名 → 才干(智谋+治事+外交) → 年长
    private static long RankKey(PersonView person)
    {
        long talent = person.Stat("intelligence") + person.Stat("stewardship") + person.Stat("diplomacy") + (1L << 24);
        return ((long)EmpireCraft.Scripts.Regimes.OfficePeople.ExamRank(person) << 48) + (talent << 16) + person.Age + 1L;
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
        // 新记上的先归桶；正在整理的那一轮名单里没有他们，新旧两套桶都放
        if (Pending.Count > 0)
        {
            foreach (long id in Pending.ToArray())
            {
                PersonView person = Resolve(id);
                if (!person.Exists) continue;
                Place(ByKingdom, id, person);
                if (_regrouping != null) Place(_regrouping, id, person);
            }
            Pending.Clear();
        }
        if (Moved.Count > 0)
        {
            foreach (long id in Moved)
            {
                PersonView person = Resolve(id);
                if (person.Exists && person.Kingdom?.data != null && ByKingdom.TryGetValue(person.Kingdom.data.id, out Bucket bucket) &&
                    bucket.Ranked != null && bucket.Ranked.RemoveAll(entry => entry.id == id) > 0) Insert(bucket, id, person);
            }
            Moved.Clear();
        }
        float clock = Time.unscaledTime;
        bool first = _groupedAt < 0f;
        if (_regrouping == null)
        {
            if (!first && clock - _groupedAt < RegroupSeconds) return;
            _groupedAt = clock;
            _regrouping = new Dictionary<long, Bucket>();
            RegroupIds.Clear();
            RegroupIds.AddRange(DataIds);
            _regroupCursor = 0;
        }
        using (global::FrameProfiler.Measure("选官·名册整理"))
        {
            int end = first ? RegroupIds.Count : Math.Min(RegroupIds.Count, _regroupCursor + RegroupPerCall);
            for (; _regroupCursor < end; _regroupCursor++)
            {
                long id = RegroupIds[_regroupCursor];
                PersonView person = Resolve(id);
                if (!person.Exists)
                {
                    // 死了、落成了的剔掉；人物表还没建条目、族谱上还是在世虚拟族人的(刚入谱)留着下回再认
                    bool fresh = People.Get(id) == null &&
                                 EmpireCraft.Scripts.System.SpecificClanManager._actorToPersonLookup.TryGetValue(id, out var identity) &&
                                 identity is { is_alive: true, is_virtual: true };
                    if (!fresh) DataIds.Remove(id);
                    continue;
                }
                Place(_regrouping, id, person);
            }
            if (_regroupCursor < RegroupIds.Count) return;
            ByKingdom = _regrouping;
            _regrouping = null;
            RegroupIds.Clear();
        }
    }

    // 一人只归一回桶(DataIds 不重；整理时另起新桶)，不用查重(以前逐个 List.Contains，人一多按平方涨)；
    // 已排好序的桶把人插到该在的位置
    private static void Place(Dictionary<long, Bucket> buckets, long id, PersonView person)
    {
        Kingdom kingdom = person.Kingdom;
        if (kingdom?.data == null) return;
        if (!buckets.TryGetValue(kingdom.data.id, out Bucket bucket)) buckets[kingdom.data.id] = bucket = new Bucket();
        bucket.Ids.Add(id);
        if (bucket.Ranked != null) Insert(bucket, id, person);
    }

    private static void Insert(Bucket bucket, long id, PersonView person)
    {
        long key = RankKey(person);
        int at = bucket.Ranked.FindIndex(entry => entry.key < key);
        bucket.Ranked.Insert(at < 0 ? bucket.Ranked.Count : at, (id, key));
    }
    #endregion
}
