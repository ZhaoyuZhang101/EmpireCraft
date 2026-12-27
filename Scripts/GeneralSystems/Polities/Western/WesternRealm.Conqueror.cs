using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Data;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 雄主(亚历山大、拿破仑一类)的征战与身后。雄主一席怎么出、强取之地怎么还见 WesternRealm.cs。
// 用户 2026-12-27："雄主能主动扩大战争""不管是什么战争形势"。以前雄主只多一样"没有宣称也能开战"，别的照旧：
// 只看最近的一个邻国、打着仗不开新仗、反霸同盟压不过就不打、对方有一城是旧领地就只收那一城、过度扩张后只求赔款，
// 一辈子打不了几仗。现在：
//   · 每 campaign_months 个月另起一场战事：不管手上几场仗、是攻是守、有没有反霸同盟，只要兵力到对方的 conqueror_strength；
//     自己挑起的至多 campaign_wars 场。姻亲、盟约、世界法则禁战照旧拦着，停战未满不拦；军饷发不出时不打；
//   · 目标：对那国王位有血缘就夺位兼领，强得多就吞并，否则割地；太远管不到的逼作附庸；
//   · 身后：强取之地还给旧主(YearlyConquests)；旧主已亡的大片归部将，各自称王；在位时收服的附庸脱离。
public static partial class WesternRealm
{
    private static WesternRules Rules => WesternRules.Config;

    // 本国各军的战力加成(RulerTraitSystem.FounderCombat 用)
    public static float ConquerorCombat(Kingdom kingdom) => Conqueror(kingdom) ? Rules.conqueror_combat : 1f;

    // 雄主开战的目标(WarGoalSystem.Decide 用)
    public static WarGoal ConquerorGoal(Kingdom attacker, Kingdom defender, float strength)
    {
        Kingdom top = Top(attacker);
        if (!defender.IsEmpire() && RoyalMarriageSystem.HasClaim(top, defender) && PersonalUnionService.IsUnionRegime(top) &&
            !PersonalUnionService.IsAtFeudalRealmLimit(top.RulerPerson())) return WarGoal.扶立;
        if (AdministrativeControlSystem.OutOfReach(top, defender.capital))
            return defender.IsEmpire() || FeudalVassalService.TooFar(top, defender) ? WarGoal.赔款 : WarGoal.迫使附庸;
        return strength >= Rules.conqueror_annex_strength ? WarGoal.吞并 : WarGoal.割地;
    }

    // 有没有打得动的邻国：四面都打不过的小国出了雄主，一辈子也动不了兵
    private static bool HasPrey(Kingdom realm)
    {
        double ours = FeudalVassalService.GetWarPower(realm, false);
        return LandNeighbours(realm).Concat(Overseas(realm)).Any(target => Rules.Dares(ours, FeudalVassalService.GetWarPower(target, true)) &&
            (realm.isInWarWith(target) || WarGate.CanDeclare(realm, target, powerChecked: true, ignoreTruce: true)));
    }

    private static void MonthlyCampaign()
    {
        if (_months % Math.Max(1, Rules.campaign_months) != 0 || DiplomacyLaws.WarBlocked) return;
        Kingdom realm = World.world.kingdoms.list.FirstOrDefault(kingdom =>
            Alive(kingdom) && kingdom.GetOrCreate().west_conqueror_ruler >= 0 && Conqueror(kingdom));
        if (realm == null || WarMuster.Mustering(realm) || CorpsSystem.Unpaid(realm)) return;
        int wars = realm.getWars().Count(war => war?.data != null && !war.hasEnded() && war.main_attacker == realm);
        if (wars >= Rules.campaign_wars) return;
        double ours = FeudalVassalService.GetWarPower(realm, false);
        int near = 0, barred = 0, strong = 0;
        var targets = new List<Kingdom>();
        // 陆上的邻国一个都打不成，再看隔海的
        void Weigh(List<Kingdom> ring)
        {
            foreach (Kingdom target in ring)
            {
                if (realm.isInWarWith(target)) continue;
                near++;
                if (!WarGate.CanDeclare(realm, target, powerChecked: true, ignoreTruce: true)) barred++;
                else if (!Rules.Dares(ours, FeudalVassalService.GetWarPower(target, true))) strong++;
                else targets.Add(target);
            }
        }
        Weigh(LandNeighbours(realm));
        if (targets.Count == 0) Weigh(Overseas(realm));
        Kingdom chosen = targets.OrderBy(target => ConnectivitySystem.WarTargetOrder(realm, target, Kingdom.distanceBetweenKingdom(realm, target)))
            .ThenBy(target => target.id).FirstOrDefault();
        if (chosen == null)
        {
            LogService.LogInfo($"[EmpireCraft][西方] 雄主 {realm.GetKingdomName()} 无处用兵：邻国 {near}，不得开战 {barred}，太强 {strong}，手上攻势 {wars}");
            return;
        }
        if (!WarMuster.Declare(realm, chosen, EmpireWarType.None, gate: WarMuster.Gate.Forced)) return;
        string text = string.Format(LM.Get("west_conqueror_campaign"), realm.GetKingdomName(), realm.RulerPerson().Name, chosen.GetKingdomName());
        TranslateHelper.LogEventMessage(text, realm);
        realm.GetEmpire()?.RecordHistory(directContent: text, kingdomId: realm.id);
        LogService.LogInfo($"[EmpireCraft][西方] 雄主 {realm.GetKingdomName()} 兵锋指向 {chosen.GetKingdomName()}(手上攻势 {wars}，可打的 {targets.Count} 国)");
    }

    // 别的一家之主
    private static bool Foreign(Kingdom realm, Kingdom other) => Alive(other) && other != realm && other.hasCities() && other.capital != null;

    // 陆上接壤的
    private static List<Kingdom> LandNeighbours(Kingdom realm)
    {
        List<Kingdom> own = realm.IsEmpire() ? realm.GetEmpire().kingdoms_list.Where(Alive).ToList() : new List<Kingdom> { realm };
        return own.SelectMany(member => WarReach.WalkableNeighbourKingdoms(member)).Where(Alive).Select(Top)
            .Where(other => Foreign(realm, other)).Distinct().ToList();
    }

    // 隔海够得着的
    private static List<Kingdom> Overseas(Kingdom realm) => World.world.kingdoms.list.Where(Alive).Select(Top)
        .Where(other => Foreign(realm, other)).Distinct().Where(other => StraitReach.Across(realm, other)).ToList();

    // 雄主身后：他在位时收服的附庸各自脱离
    internal static void FreeSatellites(Kingdom realm, double since, string key = "west_conqueror_satellites")
    {
        if (!Alive(realm) || since < 0d) return;
        int freed = 0;
        foreach (Kingdom vassal in FeudalVassalService.GetDirectVassals(realm).ToList())
        {
            if (vassal.GetOrCreate().feudal_vassal_since < since) continue;
            FeudalVassalService.Break(vassal);
            if (FeudalVassalService.GetOverlord(vassal) != realm) freed++;
        }
        if (freed == 0) return;
        string text = string.Format(LM.Get(key), realm.GetKingdomName(), freed);
        TranslateHelper.LogEventMessage(text, realm);
        EventRecorder.Record(realm, text);
    }

    // 够格分地的部将：各军统领，名望高的在前；已是一国之君的、新君本人不算
    private static Queue<PersonView> Marshals(Kingdom realm) => new(CorpsSystem.Of(realm).Select(CorpsSystem.GeneralView)
        .Where(general => general.Alive && general.Adult && general.Identity != null && KingdomRulers.RealmOf(general) == null && !realm.IsHeir(general.Identity))
        .GroupBy(general => general.Identity.id).Select(group => group.First())
        .OrderByDescending(general => general.Renown).ThenBy(general => general.Identity.id).Take(Rules.most_marshals));
}
