using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Compatibility;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 被围的从属国(用户 2026-12-19 截图金设了漠北行省，朝贡国速不台津汗国嵌在金的版图正中："很影响版图观感"；
// 问答选"只放边地+收并被围"，收并的选"朝贡国和附庸")：
//   · 宗主一家：往上找到头的宗主(封建宗主、宗主国、帝国中央；朝贡国算到它奉的帝国中央)相同的各国——
//     帝国中央与各成员(行政区、封国)、它们的朝贡国、封建附庸、殖民地；
//   · 整片被围：一片城四向相邻的地块都是宗主一家的城；挨着别国、无主之地(无人区)、水面或地图边的不算；
//   · 放城只放边地：扩张上限、水土交当地首领、水土改从游牧这几处放出版图的(朝贡国、附庸、自立)，整片被围的一片不放、改放下一片
//     (见 AdministrativeControlSystem.ReleaseOverreach、ShuiTuSystem.UnfitCluster)。以前速不台津就是坚昆行省在统一战争里打下、
//     控制力不够，被扩张上限连同邻城放给当地首领称臣的；
//   · 每年查一次：整片被宗主一家围住的朝贡国、封建附庸纳土并入——宗主是帝国的，逐城照战后分配归法理所在、接壤最长的行政区
//     (见 WartimeCustodySystem.Allocate)，不是帝国的并入宗主；纳土不算新征服(不会再被扩张上限放出去)。
//     打着仗的、宗主跟它在打仗的不判；帝国中央、帝国成员、傀儡、殖民地、城邦、骑士团国不并；西方一代只取一块王国法理(见 WesternRealm)；
//     世界法则「禁止AI朝贡」开着不并朝贡国，「禁止AI归附」开着不并附庸；读档后头一年不判。
//     到年把从属国排进队，每帧至多判 PerFrame 家
public static class EnclosedSubjects
{
    private const int PerFrame = 4;
    private static readonly Queue<long> Pending = new();
    private static object _world;
    private static double _lastYear = -1d;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    public static void ResetWorldState()
    {
        Pending.Clear();
        _world = null;
        _lastYear = -1d;
    }

    // 一家之主：封建宗主、宗主国、帝国中央往上找到头；朝贡国再算到它奉的帝国中央(至多四跳防循环)
    public static Kingdom Head(Kingdom kingdom)
    {
        Kingdom top = EmpireCoreControl.Sovereign(kingdom);
        for (int hops = 0; hops < 4 && Alive(top) && top.GetTakenAllianceEmpire() is { } empire &&
                           Alive(empire.CoreKingdom) && empire.CoreKingdom != top; hops++)
            top = EmpireCoreControl.Sovereign(empire.CoreKingdom);
        return top;
    }

    // 这一片城整片被 lord 一家围住(四邻地块都是宗主一家的城)
    public static bool Enclosed(IEnumerable<City> cities, Kingdom lord)
    {
        Kingdom head = Head(lord);
        if (!Alive(head) || cities == null) return false;
        var own = new HashSet<TileZone>();
        foreach (City city in cities)
            if (city?.zones != null)
                foreach (TileZone zone in city.zones)
                    if (zone != null) own.Add(zone);
        if (own.Count == 0) return false;
        var sameHead = new Dictionary<Kingdom, bool>();
        bool touched = false;
        foreach (TileZone zone in own)
        {
            TileZone[] near = zone.neighbours;
            // 地图边上
            if (near == null || near.Length < 4) return false;
            foreach (TileZone next in near)
            {
                if (next == null) return false;
                if (own.Contains(next)) continue;
                // 无主之地、无人区、水面
                Kingdom owner = next.city?.kingdom;
                if (!Alive(owner)) return false;
                if (!sameHead.TryGetValue(owner, out bool same)) sameHead[owner] = same = Head(owner) == head;
                if (!same) return false;
                touched = true;
            }
        }
        return touched;
    }

    public static void Tick()
    {
        MapBox world = World.world;
        if (world?.kingdoms == null || ModClass.IS_CLEAR) return;
        if (!ReferenceEquals(_world, world))
        {
            _world = world;
            _lastYear = -1d;
            Pending.Clear();
        }
        if (Pending.Count == 0)
        {
            double now = world.getCurWorldTime();
            if (_lastYear >= 0d && now >= _lastYear && Date.getYearsSince(_lastYear) < 1) return;
            bool first = _lastYear < 0d;
            _lastYear = now;
            // 读档后头一年不判
            if (first) return;
            foreach (Kingdom kingdom in world.kingdoms.list)
                if (Alive(kingdom) && (kingdom.HasTakenAlliance() || FeudalVassalService.GetOverlord(kingdom) != null))
                    Pending.Enqueue(kingdom.id);
            return;
        }
        for (int done = 0; done < PerFrame && Pending.Count > 0; done++)
        {
            if (done > 0 && !SimulationFrameBudget.HasTime) break;
            Kingdom subject = world.kingdoms.get(Pending.Dequeue());
            try
            {
                Consider(subject);
            }
            catch (Exception exception)
            {
                LogService.LogWarning($"[EmpireCraft][被围纳土] {subject?.data?.name}: {exception.Message}");
            }
        }
    }

    // 整片被宗主一家围住的朝贡国、封建附庸纳土并入(返回并了没有)
    public static bool Consider(Kingdom subject)
    {
        if (!Alive(subject) || !subject.hasCities() || subject.IsEmpire() || subject.IsInEmpire() || subject.hasEnemies()) return false;
        bool tributary = subject.HasTakenAlliance();
        Empire suzerain = tributary ? subject.GetTakenAllianceEmpire() : null;
        Kingdom lord = tributary ? suzerain?.CoreKingdom : FeudalVassalService.GetOverlord(subject);
        if (!Alive(lord) || lord == subject || (tributary ? DiplomacyLaws.TributeBlocked : DiplomacyLaws.VassalBlocked)) return false;
        if (PuppetStateSystem.IsPuppet(subject) || ColonySystem.MetropoleOf(subject) != null || CityStateService.IsCityState(subject) ||
            PapacySystem.IsOrderState(subject) || AncientWarfareCompatibility.Owns(subject)) return false;
        if (lord.isInWarWith(subject) || !Enclosed(subject.cities, lord) || !WesternRealm.MayTakeRealm(lord, subject)) return false;
        // 帝国的城照战后分配分给各家；封建宗主是帝国中央的同样分，不是的并入宗主
        Empire empire = suzerain ?? (lord.IsEmpire() ? lord.GetEmpire() : null);
        if (empire != null && (empire.isRekt() || empire.IsArchived() || !Alive(empire.CoreKingdom))) empire = null;
        Absorb(subject, lord, empire, tributary);
        return true;
    }

    private static void Absorb(Kingdom subject, Kingdom lord, Empire empire, bool tributary)
    {
        string name = subject.GetKingdomName();
        string lordName = empire?.GetEmpireName() ?? lord.GetKingdomName();
        City capital = subject.capital;
        var left = subject.cities.Where(city => city?.data != null && !city.isRekt()).ToList();
        int count = left.Count;
        if (tributary) subject.RemoveTakenAlliance(recordHistory: false);
        else FeudalVassalService.Break(subject);
        WesternRealm.NoteRealmTaken(lord, subject, capital);
        Transfer(left, lord, empire, capital);
        string text = string.Format(LM.Get("enclosed_subject_absorbed_history"), name, lordName);
        EventRecorder.Record(lord, text);
        TranslateHelper.LogEventMessage(text, lord);
        LogService.LogInfo($"[EmpireCraft][被围纳土] {name}({count}城，{(tributary ? "朝贡国" : "附庸")}) 四境都在 {lordName} 一家境内，纳土并入");
    }

    // 接收的帝国：在帝国里的归它那个帝国，逐城分给各家；不是的空着
    public static Empire ReceivingEmpire(Kingdom lord) => lord?.GetEmpire() is { } empire && !empire.isRekt() && !empire.IsArchived() && Alive(empire.CoreKingdom) ? empire : null;

    // 一批城并给 lord：有帝国的逐城照战后分配归法理所在、接壤最长的行政区。挨着外头多的先并，last 最后
    // (里头的城等外面的并过去了再按接壤分)；不算新征服
    public static void Transfer(IEnumerable<City> cities, Kingdom lord, Empire empire, City last = null)
    {
        var left = cities.Where(city => city?.data != null && !city.isRekt()).ToList();
        Dictionary<City, Kingdom> owners = left.ToDictionary(city => city, city => city.kingdom);
        while (left.Count > 0)
        {
            City city = left.OrderBy(candidate => candidate == last)
                .ThenByDescending(candidate => Contact(candidate, left)).ThenBy(candidate => candidate.id).First();
            left.Remove(city);
            if (city.kingdom != owners[city]) continue;
            Kingdom target = empire != null ? WartimeCustodySystem.Allocate(city, empire, null) : lord;
            city.joinAnotherKingdom(Alive(target) ? target : lord);
            var data = city.GetOrCreate();
            data.conquered_at = -1d;
            data.conquered_by = -1L;
        }
    }

    // 这一片地被哪一家围着：四邻的陆地里这一家(见 Head)占到 share 以上、又不靠外海、不到地图边。返回这一家里挨得最长的一国。
    // 有主的无人区算那一国的地，无主的不算谁的；隔着的河、湖不计
    public static Kingdom Encloser(ICollection<TileZone> part, float share)
    {
        var own = new HashSet<City>();
        foreach (TileZone zone in part)
            if (zone?.city != null) own.Add(zone.city);
        var contact = new Dictionary<Kingdom, int>();
        int total = 0;
        foreach (TileZone zone in part)
        {
            if (zone?.neighbours == null || zone.neighbours.Length < 4) return null;
            foreach (TileZone next in zone.neighbours)
            {
                if (next == null) return null;
                if (SeaRegionSystem.IsSea(next))
                {
                    if (SeaRegionSystem.IsOpenSea(SeaRegionSystem.Of(next))) return null;
                    continue;
                }
                if (next.city != null && own.Contains(next.city)) continue;
                total++;
                Kingdom holder = next.city != null ? next.city.kingdom : WildernessSystem.OwnerOf(next);
                if (Alive(holder)) contact[holder] = contact.TryGetValue(holder, out int count) ? count + 1 : 1;
            }
        }
        if (total == 0 || contact.Count == 0) return null;
        var family = contact.GroupBy(pair => Head(pair.Key)).OrderByDescending(group => group.Sum(pair => pair.Value)).First();
        if (family.Sum(pair => pair.Value) < total * share) return null;
        return family.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key.id).First().Key;
    }

    // 城四邻里不在这批城里的地块数
    private static int Contact(City city, List<City> batch)
    {
        int contact = 0;
        foreach (TileZone zone in city.zones ?? new List<TileZone>())
            foreach (TileZone next in zone?.neighbours ?? Array.Empty<TileZone>())
                if (next?.city != null && next.city != city && !batch.Contains(next.city)) contact++;
        return contact;
    }
}
