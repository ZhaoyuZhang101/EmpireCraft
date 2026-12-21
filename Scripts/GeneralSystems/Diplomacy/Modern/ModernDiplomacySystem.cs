using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 近代外交的总闸(用户 2026-12-13 "还有国家外交也要现代化"，四块全做)：近代的主权国家(见 WorldOrderSystem.Sovereign)之间
//   · 邦交与承认(EnvoySystem)、条约(TreatySystem)、危机(CrisisSystem)、公会表决(WorldOrderSystem.Motions)、谍报(IntelSystem)；
//   · 这里管共用的几样：数据、两国一对的速查(好感、宣战闸每次都要问)、旧怨、每年与每月的结算。
// 每年只看四分之一的国家对(四年一轮)，大国相互之间年年看。数值都在 ModernRules.json
public static class ModernDiplomacySystem
{
    private const int Slices = 4;

    public static ModernDiplomacyData Data => WorldOrderSystem.Data.diplomacy ??= new ModernDiplomacyData();

    private sealed class Pair
    {
        public RelationData relation;
        public readonly List<TreatyData> treaties = new();
        public CrisisData crisis;
    }

    private static readonly Dictionary<(long, long), Pair> Pairs = new();
    private static bool _dirty = true;
    private static double _lastMonth = -1d;

    internal static void Load()
    {
        _dirty = true;
        _lastMonth = -1d;
        ModernDiplomacyData data = Data;
        data.known ??= new List<long>();
        data.relations ??= new List<RelationData>();
        data.recognitions ??= new List<RecognitionData>();
        data.treaties ??= new List<TreatyData>();
        data.grudges ??= new List<GrudgeData>();
        data.crises ??= new List<CrisisData>();
        data.hotlines ??= new List<HotlineData>();
        data.motions ??= new List<MotionData>();
        data.stations ??= new List<StationData>();
    }

    internal static void Touch() => _dirty = true;

    private static (long, long) Key(long a, long b) => a < b ? (a, b) : (b, a);

    private static Pair PairOf(long a, long b, bool create = false)
    {
        if (_dirty)
        {
            _dirty = false;
            Pairs.Clear();
            foreach (RelationData relation in Data.relations) Slot(relation.a, relation.b).relation = relation;
            foreach (TreatyData treaty in Data.treaties) Slot(treaty.a, treaty.b).treaties.Add(treaty);
            foreach (CrisisData crisis in Data.crises)
                if (crisis.outcome == 0) Slot(crisis.a, crisis.b).crisis = crisis;
        }
        return create ? Slot(a, b) : Pairs.TryGetValue(Key(a, b), out Pair pair) ? pair : null;
    }

    private static Pair Slot(long a, long b)
    {
        (long, long) key = Key(a, b);
        if (!Pairs.TryGetValue(key, out Pair pair)) Pairs[key] = pair = new Pair();
        return pair;
    }

    internal static RelationData Relation(Empire a, Empire b, bool create = false)
    {
        if (a == null || b == null || a == b) return null;
        Pair pair = PairOf(a.id, b.id, create);
        if (pair == null || pair.relation != null || !create) return pair?.relation;
        (long low, long high) = Key(a.id, b.id);
        pair.relation = new RelationData { a = low, b = high, level = -1 };
        Data.relations.Add(pair.relation);
        return pair.relation;
    }

    private static readonly List<TreatyData> NoTreaties = new();

    internal static List<TreatyData> Treaties(Empire a, Empire b) => a == null || b == null || a == b ? NoTreaties : PairOf(a.id, b.id)?.treaties ?? NoTreaties;

    internal static CrisisData Crisis(Empire a, Empire b) => a == null || b == null || a == b ? null : PairOf(a.id, b.id)?.crisis;

    // 一国真正的当家人：成员国按中央
    internal static Empire Top(Kingdom kingdom) => kingdom?.GetEmpire() is { } empire && empire.data != null && !empire.isRekt() ? empire : null;

    internal static Empire Living(long id)
    {
        Empire empire = id > 0 ? ModClass.EMPIRE_MANAGER?.get(id) : null;
        return empire?.data != null && !empire.isRekt() && !empire.IsArchived() && empire.CoreKingdom?.data != null && !empire.CoreKingdom.isRekt() ? empire : null;
    }

    internal static double Now => World.world?.getCurWorldTime() ?? 0d;
    internal static double Months(int months) => months * WorldPace.MonthSeconds;
    internal static string Name(Empire empire) => empire?.GetEmpireFullName() ?? "";

    // ───────── 旧怨 ─────────
    internal static void Grudge(Empire from, Empire to, int value, int years, string kind)
    {
        if (from == null || to == null || from == to || value == 0 || years <= 0) return;
        Data.grudges.RemoveAll(item => item.from == from.id && item.to == to.id && item.kind == kind);
        Data.grudges.Add(new GrudgeData { from = from.id, to = to.id, value = value, years = years, since = Now, kind = kind });
    }

    internal static int GrudgeOf(Empire from, Empire to, string kind = null)
    {
        float sum = 0f;
        foreach (GrudgeData item in Data.grudges)
            if (item.from == from.id && item.to == to.id && (kind == null || item.kind == kind))
                sum += item.value * Mathf.Clamp01(1f - Date.getYearsSince(item.since) / (float)Mathf.Max(1, item.years));
        return Mathf.RoundToInt(sum);
    }

    // ───────── 好感(见 EmpireCraftOpinionAddition) ─────────
    public static int OpinionOf(Kingdom main, Kingdom target)
    {
        Empire self = Top(main), them = Top(target);
        if (self == null || them == null || self == them) return 0;
        ModernDiplomacyData data = Data;
        if (data.relations.Count == 0 && data.treaties.Count == 0 && data.grudges.Count == 0) return 0;
        int value = GrudgeOf(self, them);
        if (PairOf(self.id, them.id) is { } pair)
        {
            if (pair.relation != null) value += EnvoySystem.OpinionAt(EnvoySystem.Level(self, them));
            foreach (TreatyData treaty in pair.treaties) value += TreatySystem.OpinionAt(treaty.kind);
        }
        return value + EnvoySystem.RecognitionOpinion(self, them);
    }

    // ───────── 宣战闸(见 WarGate) ─────────
    // 有约在身不打：互不侵犯、共同防御、驻军、维和
    public static bool Bound(Kingdom a, Kingdom b) => WorldOrderSystem.Data.diplomacy != null && TreatySystem.ForbidsWar(Top(a), Top(b));

    // 正闹着危机：打不打由危机自己走到头(见 CrisisSystem)，别的缘由不抢先
    public static bool InCrisis(Kingdom a, Kingdom b) => WorldOrderSystem.Data.diplomacy != null && !CrisisSystem.Igniting && Crisis(Top(a), Top(b)) != null;

    // ───────── 结算 ─────────
    // 每年(WorldOrderSystem.Scan)
    internal static void Yearly(List<Empire> states, List<Empire> greats, double now)
    {
        ModernDiplomacyData data = Data;
        var alive = new HashSet<long>(states.Select(empire => empire.id));
        // 亡了国、成了别国附从的，邦交条约一并作废
        int before = data.relations.Count + data.treaties.Count + data.stations.Count;
        data.relations.RemoveAll(item => !alive.Contains(item.a) || !alive.Contains(item.b));
        data.treaties.RemoveAll(item => !alive.Contains(item.a) || !alive.Contains(item.b));
        data.stations.RemoveAll(item => !alive.Contains(item.owner) || !alive.Contains(item.target));
        data.hotlines.RemoveAll(item => !alive.Contains(item.a) || !alive.Contains(item.b));
        data.grudges.RemoveAll(item => !alive.Contains(item.from) || !alive.Contains(item.to) || Date.getYearsSince(item.since) >= item.years);
        if (before != data.relations.Count + data.treaties.Count + data.stations.Count) _dirty = true;

        EnvoySystem.Recognise(states, now);
        TreatySystem.Settle(now);
        data.turn = (data.turn + 1) % Slices;
        for (int i = 0; i < states.Count; i++)
            for (int j = i + 1; j < states.Count; j++)
            {
                Empire a = states[i], b = states[j];
                bool great = greats.Contains(a) && greats.Contains(b);
                if (!great && (i + j) % Slices != data.turn) continue;
                int ours = DiplomacyLedger.Opinion(a.CoreKingdom, b.CoreKingdom), theirs = DiplomacyLedger.Opinion(b.CoreKingdom, a.CoreKingdom);
                EnvoySystem.Drift(a, b, ours, theirs);
                TreatySystem.Deliberate(a, b, ours, theirs);
                CrisisSystem.Brew(a, b, ours, theirs, great ? 1f : Slices);
            }
        IntelSystem.Yearly(states, greats);
        LogService.LogInfo($"[EmpireCraft][近代外交] 邦交 {data.relations.Count}，待承认 {data.recognitions.Count}，条约 " +
                           $"{string.Join("/", Enumerable.Range(0, TreatySystem.Kinds).Select(kind => data.treaties.Count(item => item.kind == kind)))}，" +
                           $"危机 {data.crises.Count(item => item.outcome == 0)}/{data.crises.Count}，议案 {data.motions.Count}，情报站 {data.stations.Count}");
    }

    // 每月：危机的台阶、公会的表决、情报站的差事
    public static void TryMonthlyScan()
    {
        if (World.world == null || ModClass.EMPIRE_MANAGER == null || ModClass.IS_CLEAR || WorldOrderSystem.Data.diplomacy == null) return;
        double now = Now;
        if (_lastMonth >= 0d && now >= _lastMonth && Date.getMonthsSince(_lastMonth) < 1) return;
        _lastMonth = now;
        try
        {
            CrisisSystem.Monthly(now);
            WorldOrderSystem.MonthlyMotions(now);
            IntelSystem.Monthly(now);
        }
        catch (Exception exception)
        {
            LogService.LogWarning($"[EmpireCraft][近代外交] 月结失败: {exception}");
        }
    }

    internal static void Record(string key, Empire main, Empire other, params object[] args) =>
        WorldOrderSystem.Record(string.Format(LM.Get(key), args), main, new[] { other });
}
