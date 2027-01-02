using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.AI;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;
using UnityEngine;

namespace EmpireCraft.Scripts.GeneralSystems;

// 趁虚而入(用户 2026-12-30)：以前开战只比两国的国力，对方的主力陷在千里之外也照满员算。现在邻国正同别家打仗、
// 主力回不来、朝着我方的边境空了，就把它的国力看低几成(数值见 OpeningRules)：
//   · 比国力的几处照旧先按原数比，不够了才看有没有空子：对外宣战的总闸(FeudalVassalService.CanDeclareExternalWar，
//     朝议、统一战争都过它)、模组开战与独立国宣战各自挑对象的两处；
//   · 同样打得的邻国，空着的那家看着近些(Order)；朝议挑对象时加分(ClaimTargetRules 的 opening)；
//   · 本来今年无意用兵的皇帝，见了大空子也动心(Tempts)；
//   · 空子往往只开几个月，君主半年才议一回开战，多半赶不上：正在打仗的国每月让邻国各掂量一回(MonthTick)，
//     看准了就定策集结(见 WarMuster)，对方回师得快、集结途中没了空子就作罢；
//   · 胆子看君主：雄主、暴君敢，庸主、幼主不敢，狡诈的多一分、诚实的少一分。
// 名分、姻亲、盟约、停战、军饷各道闸一概照旧；对方已同几家在打的不再添一家。
public static class WarOpening
{
    private static readonly Dictionary<(long, long), (double at, float gap)> Gaps = new();

    public static void ResetWorldState() => Gaps.Clear();

    private static OpeningRules Rules => OpeningRules.Config;

    private static bool Alive(Kingdom kingdom) => kingdom?.data != null && !kingdom.isRekt();

    // 一方：所在帝国的各国；有封建宗主的连宗主那一家(比国力时也算上了它)
    private static HashSet<Kingdom> Side(Kingdom kingdom, bool withLord)
    {
        var side = new HashSet<Kingdom>();
        void Add(Kingdom one)
        {
            if (!Alive(one)) return;
            side.Add(one);
            if (one.GetEmpire() is not { } empire || empire.isRekt() || empire.kingdoms_list == null) return;
            foreach (Kingdom member in empire.kingdoms_list)
                if (Alive(member)) side.Add(member);
        }
        Add(kingdom);
        if (withLord && FeudalVassalService.GetOverlord(kingdom) != null) Add(FeudalVassalService.GetFeudalRoot(kingdom));
        return side;
    }

    // attacker 眼里 target 有多空(0~1)。一对国家一个月算一次
    public static float Gap(Kingdom attacker, Kingdom target)
    {
        if (!Rules.use_opening || !CorpsSystem.Enabled || !Alive(attacker) || !Alive(target) || attacker == target) return 0f;
        double now = World.world.getCurWorldTime();
        (long, long) key = (attacker.id, target.id);
        bool known = Gaps.TryGetValue(key, out var last) && now >= last.at;
        if (known && now - last.at < WorldPace.MonthSeconds) return last.gap;
        float gap = Measure(attacker, target);
        if (known) gap = Rules.Remember(last.gap, Date.getMonthsSince(last.at), gap);
        if (Gaps.Count > 4096) Gaps.Clear();
        Gaps[key] = (now, gap);
        return gap;
    }

    private static float Measure(Kingdom attacker, Kingdom target)
    {
        HashSet<Kingdom> theirs = Side(target, true);
        // 它没在打仗：主力随时回得来(多数国家到这里就完了)
        if (!theirs.Any(side => side.hasEnemies())) return 0f;
        HashSet<Kingdom> ours = Side(attacker, false);
        if (theirs.Overlaps(ours)) return 0f;
        var foes = new HashSet<Kingdom>();
        foreach (Kingdom side in theirs)
            foreach (Kingdom enemy in side.getEnemiesKingdoms())
            {
                if (!Alive(enemy) || enemy.isNeutral() || theirs.Contains(enemy)) continue;
                // 已经同我方打着
                if (ours.Contains(enemy)) return 0f;
                foes.Add(FrontSystem.Realm(enemy));
            }
        if (foes.Count == 0 || foes.Count >= Rules.pile_most) return 0f;
        List<TileZone> border = Border(ours, theirs, target);
        if (border.Count == 0) return 0f;
        float all = 0f, near = 0f, tied = 0f;
        foreach (Kingdom side in theirs)
            foreach (CorpsData corps in CorpsSystem.Of(side))
            {
                if (corps.militia || corps.strength <= 0f || CorpsSystem.Zone(corps) is not { } at) continue;
                // 比强弱按操练折过(见 RegularArmy)
                float force = corps.strength * RegularArmy.CombatFactor(corps);
                all += force;
                if (border.Exists(zone => CorpsSystem.ZoneDistance(zone, at) <= Rules.near_zones)) near += force;
                else if (corps.task != "reserve") tied += force;
            }
        return Rules.Gap(all, near, tied, ours.Sum(side => CorpsSystem.Power(side, militia: false)), foes.Count);
    }

    // 对方朝着我方的边城；隔海的取离我方都城最近的一座
    private static List<TileZone> Border(HashSet<Kingdom> ours, HashSet<Kingdom> theirs, Kingdom target)
    {
        var border = new List<TileZone>();
        foreach (Kingdom side in theirs)
        {
            if (side.cities == null) continue;
            foreach (City city in side.cities)
                if (city?.data != null && !city.isRekt() && city.getTile()?.zone is { } zone &&
                    WarReach.WalkableNeighbours(city).Any(other => ours.Contains(other.kingdom))) border.Add(zone);
        }
        if (border.Count > 0) return border;
        WorldTile home = ours.Select(side => side.capital?.getTile()).FirstOrDefault(tile => tile != null);
        City shore = home == null ? null : target.cities?.Where(city => city?.data != null && !city.isRekt() && city.getTile() != null)
            .OrderBy(city => Toolbox.SquaredDistTile(home, city.getTile())).FirstOrDefault();
        if (shore?.getTile()?.zone is { } landing) border.Add(landing);
        return border;
    }

    private static float Nerve(Kingdom kingdom)
    {
        PersonView ruler = kingdom.RulerPerson();
        return ruler.Alive ? Rules.Nerve(RulerTemper.GradeOf(kingdom, ruler), ruler.HasTrait) : Rules.Nerve("Average", null);
    }

    // 空子之外，外族看种姓文明各顾各的诸邦，常年有机可乘(见 CasteSystem.Inviting)
    private static float Lure(Kingdom attacker, Kingdom target)
    {
        float gap = Gap(attacker, target);
        return Rules.use_opening ? Mathf.Max(gap, CasteSystem.Inviting(attacker, target)) : gap;
    }

    // 对方的国力在 attacker 眼里还剩几成；没有空子为 1
    public static float Weakened(Kingdom attacker, Kingdom target)
    {
        float gap = Lure(attacker, target);
        return gap <= 0f ? 1f : Rules.Weakened(gap, Nerve(attacker));
    }

    // 国力压得过。先按原数比，不够了才看有没有空子(空子要翻各军，省着算)
    public static bool Stronger(Kingdom attacker, Kingdom target, double ours, double theirs) =>
        ours > theirs || ours > theirs * Rules.weakest && ours > theirs * Weakened(attacker, target);

    // 挑目标的远近：空着的邻国看着近些
    public static float Order(Kingdom attacker, Kingdom target, float distance)
    {
        float gap = Lure(attacker, target);
        return gap <= 0f ? distance : distance * Rules.Nearer(gap, Nerve(attacker));
    }

    // 本来无意用兵的，见了这个空子也动心
    public static bool Tempts(Kingdom attacker, Kingdom target)
    {
        float gap = Lure(attacker, target);
        return gap > 0f && Rules.Tempts(gap, Nerve(attacker));
    }

    // 每月(各国月结)：target 正在打仗，四邻各掂量一回要不要趁虚动手，一个月至多招来一家
    public static void MonthTick(Kingdom target)
    {
        if (!Rules.use_opening || Rules.strike <= 0f || !Alive(target) || target.wild || !target.hasEnemies() && !CasteSystem.Divided(target) || !target.hasCities() ||
            FrontSystem.Realm(target) != target || DiplomacyLaws.WarBlocked) return;
        foreach (Kingdom attacker in WarReach.WalkableNeighbourKingdoms(target).Select(FrontSystem.Realm).Distinct().ToList())
        {
            if (!Alive(attacker) || attacker == target || attacker.wild || attacker.isNeutral() || attacker.isInWarWith(target)) continue;
            // 先掷骰再量：多数月份不必翻各军
            float roll = Random.value;
            if (roll >= Rules.Strike(1f, Rules.nerve_most)) continue;
            float gap = Lure(attacker, target);
            if (gap <= 0f || roll >= Rules.Strike(gap, Nerve(attacker)) || !EmpireCraftPlotsAddition.MayStrike(attacker, target)) continue;
            if (!WarMuster.Declare(attacker, target, EmpireWarType.None)) continue;
            LogService.LogInfo($"[EmpireCraft][趁虚] {attacker.GetKingdomName()} 见 {target.GetKingdomName()} 空虚({gap:0.00})，定策出兵");
            return;
        }
    }

    // 开战那一刻(见 WarPatch.new_war)：真是钻了空子的，两边都记一笔
    public static void OnWarStarted(War war)
    {
        Kingdom attacker = war?.main_attacker, target = war?.main_defender;
        // 起事、内战不算；只认先前掂量过的(这时两国已是敌国，不能现量)
        if (!Alive(attacker) || !Alive(target) || war.getAsset() != WarTypeLibrary.normal || attacker.IsInSameEmpire(target) ||
            !Gaps.TryGetValue((attacker.id, target.id), out var seen) || seen.gap < Rules.tell_gap ||
            Date.getMonthsSince(seen.at) > 12) return;
        string text = string.Format(LM.Get("war_opening_begin"), attacker.GetKingdomName(), target.GetKingdomName());
        FrontSystem.Log(attacker, text);
        FrontSystem.Log(target, text);
        attacker.GetEmpire()?.RecordHistory(directContent: text, kingdomId: attacker.id);
        target.GetEmpire()?.RecordHistory(directContent: text, kingdomId: target.id);
        LogService.LogInfo($"[EmpireCraft][趁虚] {attacker.GetKingdomName()} 趁虚伐 {target.GetKingdomName()}：空虚 {seen.gap:0.00}，" +
                           $"国力 {WarSituation.Power(attacker):0} 对 {WarSituation.Power(target):0}，胆子 {Nerve(attacker):0.0}");
    }
}
