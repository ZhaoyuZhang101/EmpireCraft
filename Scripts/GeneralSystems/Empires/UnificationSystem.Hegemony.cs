using System;
using System.Collections.Generic;
using System.Linq;
using EmpireCraft.Scripts.Enums;
using EmpireCraft.Scripts.GameClassExtensions;
using EmpireCraft.Scripts.HelperFunc;
using EmpireCraft.Scripts.Layer;
using EmpireCraft.Scripts.System;
using NeoModLoader.General;
using NeoModLoader.services;

namespace EmpireCraft.Scripts.GeneralSystems;

// 区域霸业(用户 2026-12-20 "要是能让整个地方自己打出南北朝或者三国也好, 一个一大堆小国打出几个区域霸主然后再次互相兼并最后统一"
// "称帝算法可以把法理亲疏考虑进去")：以前一个天下只有统一者能打兼并之战，别家只有寻常战争(守方占便宜、多半白和)——
// 盛唐那局越问鼎后北方几十个小国打了五十年，第二大的一家从没过一成。
//   · 称雄：天下无共主(有共主的治世、动荡不出霸主)时，一国在起家那块法理的同系各块(亲疏够同系，见 TitleImportanceSystem.Rank)
//     里占够几成城，或占得少些但国力压过这片里的别家，就称雄一方。统一者、受天命的不算；西方之国、无雄主的游牧、部落、周制、
//     依附于人的不出霸主；默认只有有统一倾向的文化出霸主(drive_only)；
//   · 霸域：起家那片；那片占到六成，再扩到手里各块法理的同系——法理亲疏连着走，打下一块就看得见它的同系，几家的霸域渐渐相接；
//     统一者占了三分之一以上的法理不算霸域(南北朝：统一者在南，北方由霸主收拾)；
//   · 兼并之战：霸主对都城在霸域里、接壤的独立之国(连同别家霸主)开战，目标吞并，照统一战争的规矩(不受三十年停战、攻方议和，
//     不受一代人侵占上限、过度扩张，打垮了举国并入，见 IsUnificationWar)；同时一场，霸域占到一半两场；城少的先打；
//     一两城的小国不占这个场数，另外至多同时收两家，也不因为别人打过来就停手(用户 2026-12-23 问北方地多国碎难统一，选"小国不占场数")；
//   · 霸域里一两城的小国见霸主势大，每年有机会归附；
//   · 霸主做大了就够得上问鼎(见 PickContender)，成了统一者就不再是霸主；霸域里占得太少、城太少就失势。
// 年结(Yearly)逐个天下清点，月结里霸主各自开战，同统一者一样一家一段(见 MonthBegin)。数值在根目录 RegionHegemonyRules.json
public static partial class UnificationSystem
{
    private const string SwayLabel = "sway";
    // 同系法理隔几年重算(Neighbours 要把全图法理扫一遍)
    private const float KinRefreshYears = 5f;
    private const int SwayCandidates = 12;

    private static RegionHegemonyRules Sway => RegionHegemonyRules.Config;

    // 霸主这一年的霸域占比、可兼并的各家
    private static readonly Dictionary<long, float> SwayShares = new();
    private static readonly Dictionary<long, List<Kingdom>> SwayPrey = new();
    private static readonly Dictionary<long, (List<KingdomTitle> kin, double at)> KinOf = new();

    private static void ResetSway()
    {
        SwayShares.Clear();
        SwayPrey.Clear();
        KinOf.Clear();
    }

    public static bool IsHegemon(Kingdom kingdom) => Alive(kingdom) && kingdom.GetOrCreate().sway_since >= 0d;

    // 区域霸主称帝(见 HegemonCourt.Crown)：记作霸主，霸域等年结再算
    public static void CrownHegemon(Kingdom kingdom)
    {
        if (!Alive(kingdom) || !Sway.enabled) return;
        var data = kingdom.GetOrCreate();
        if (data.unify_since >= 0d || data.sway_since >= 0d) return;
        data.sway_since = World.world.getCurWorldTime();
        data.sway_realm = "";
    }

    // hegemon 这一年可以兼并 rival(都城在霸域里、接壤)
    private static bool Sways(Kingdom hegemon, Kingdom rival)
    {
        Kingdom sovereign = Sovereign(hegemon), foe = Sovereign(rival);
        return Alive(sovereign) && Alive(foe) && sovereign != foe && sovereign.GetOrCreate().sway_since >= 0d &&
               SwayPrey.TryGetValue(sovereign.id, out List<Kingdom> prey) && prey.Contains(foe);
    }

    // 霸主开的兼并之战(霸主还在)
    private static bool IsSwayWar(War war, Kingdom attacker) =>
        war.GetOrCreate().war_label == SwayLabel && IsHegemon(Sovereign(attacker));

    public static bool IsSwayWar(War war) => war?.data != null && !war.hasEnded() && IsSwayWar(war, war.getMainAttacker());

    // 兼并之战战线推进快几成
    private static float SwayPush(Kingdom sovereign, Kingdom foe) => Sways(sovereign, foe) ? Sway.push : 1f;

    // 一块法理连同它的同系各块(自己在内)
    private static List<KingdomTitle> Kin(KingdomTitle title)
    {
        if (title?.data == null || title.isRekt()) return new List<KingdomTitle>();
        double now = World.world.getCurWorldTime();
        if (KinOf.TryGetValue(title.id, out var cached) && now >= cached.at && Date.getYearsSince(cached.at) < KinRefreshYears)
            return cached.kin;
        List<KingdomTitle> kin = TitleImportanceSystem.Rank(title);
        KinOf[title.id] = (kin, now);
        return kin;
    }

    private static bool KinCached(KingdomTitle title) =>
        KinOf.TryGetValue(title.id, out var cached) && World.world.getCurWorldTime() >= cached.at && Date.getYearsSince(cached.at) < KinRefreshYears;

    // 这几块法理里，sovereign 占几成城(活着的城)
    private static float HeldShare(Kingdom sovereign, IEnumerable<KingdomTitle> titles, out int total)
    {
        int held = 0;
        total = 0;
        foreach (KingdomTitle title in titles)
            foreach (City city in title.city_list)
            {
                if (city?.data == null || city.isRekt()) continue;
                total++;
                if (city.kingdom != null && Sovereign(city.kingdom) == sovereign) held++;
            }
        return total == 0 ? 0f : held / (float)total;
    }

    private static bool InRealm(KingdomTitle title, Realm realm) =>
        title?.data != null && !title.isRekt() && title.city_list.Any(city => city != null && realm.cities.Contains(city));

    // 起家那片：主法理与都城所在法理各连同同系，取占得多的(主法理受封、攀附前代换到了别处的，不能因此一城不占就失势)
    private static List<KingdomTitle> HomeOf(Kingdom kingdom, out float share)
    {
        share = 0f;
        List<KingdomTitle> best = null;
        foreach (KingdomTitle anchor in new[] { TitleImportanceSystem.Origin(kingdom), kingdom.capital?.GetTitle() }.Distinct())
        {
            if (anchor?.data == null || anchor.isRekt()) continue;
            List<KingdomTitle> kin = Kin(anchor);
            float held = HeldShare(kingdom, kin, out _);
            if (best != null && held <= share) continue;
            best = kin;
            share = held;
        }
        return best ?? new List<KingdomTitle>();
    }

    // 霸域：起家那片；那片占到 grow_share，并上去年的霸域，再补霸域里已据有各块的同系(一年新算至多 grow_titles_per_year 块)。
    // 不在这个天下的、统一者占了三分之一以上的法理不算
    private static HashSet<KingdomTitle> SphereOf(Kingdom hegemon, Realm realm, Kingdom unifier, out float homeShare)
    {
        var sphere = new HashSet<KingdomTitle>();
        List<KingdomTitle> home = HomeOf(hegemon, out homeShare);
        if (home.Count == 0) return sphere;
        sphere.UnionWith(home);
        if (Sway.Grows(homeShare))
        {
            foreach (long id in hegemon.GetOrCreate().sway_titles ?? new List<long>())
                if (ModClass.KINGDOM_TITLE_MANAGER?.get(id) is KingdomTitle kept && kept.data != null && !kept.isRekt()) sphere.Add(kept);
            int fresh = 0;
            foreach (KingdomTitle title in sphere.OrderBy(title => title.id).ToList())
            {
                if (!WarGoalSystem.HoldsTitle(hegemon, title)) continue;
                bool cached = KinCached(title);
                if (!cached && fresh >= Sway.grow_titles_per_year) continue;
                if (!cached) fresh++;
                sphere.UnionWith(Kin(title));
            }
        }
        sphere.RemoveWhere(title => !InRealm(title, realm) ||
                                    unifier != null && unifier != hegemon && Sway.UnifierTurf(HeldShare(unifier, new[] { title }, out _)));
        return sphere;
    }

    // 出不出得了霸主(统一者、受命者另算)
    private static bool MaySway(Kingdom kingdom)
    {
        if (!Alive(kingdom) || WesternRealm.NoHegemony(kingdom) || TribalFissionService.IsTribal(kingdom) || Exempt(kingdom) || SubTianxia.Is(kingdom) ||
            WarlordEraSystem.Dependent(kingdom)) return false;
        if ((IsNomad(kingdom) || CasteSystem.NeedsHero(kingdom)) && !RulerTraitSystem.FounderReigns(kingdom) || CasteSystem.Full(kingdom)) return false;
        return !Sway.drive_only || UnificationDrive.Of(kingdom) > 0f;
    }

    private static void EndSway(Kingdom kingdom, bool record)
    {
        var data = kingdom.GetOrCreate();
        if (data.sway_since < 0d) return;
        data.sway_since = -1d;
        data.sway_realm = "";
        data.sway_titles = null;
        SwayShares.Remove(kingdom.id);
        SwayPrey.Remove(kingdom.id);
        if (record && Alive(kingdom)) Record(kingdom, "sway_fall_history", kingdom.GetKingdomName());
    }

    // 年结(见 Yearly)：清点各天下的霸主——失势的退、新起的立，记下霸域、可兼并的各家，霸域里的小国归附
    private static void Hegemony(List<Realm> realms)
    {
        SwayShares.Clear();
        SwayPrey.Clear();
        var tracked = new HashSet<Kingdom>();
        var keys = new HashSet<string>(realms.Select(realm => realm.Key));
        // 帝国换了中央：霸业跟着挪到新中央(新中央的都城在原霸域里才算；被别人收为成员的不算)
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!IsHegemon(kingdom)) continue;
            var from = kingdom.GetOrCreate();
            // 记的天下没了(天下并分)：改在都城所在的天下清点
            if (!string.IsNullOrEmpty(from.sway_realm) && !keys.Contains(from.sway_realm)) from.sway_realm = "";
            Kingdom sovereign = Sovereign(kingdom);
            if (!Alive(sovereign) || sovereign == kingdom) continue;
            var to = sovereign.GetOrCreate();
            if (to.sway_since < 0d && to.unify_since < 0d && sovereign.GetEmpire() == kingdom.GetEmpire() &&
                sovereign.capital?.GetTitle() is KingdomTitle seat && from.sway_titles != null && from.sway_titles.Contains(seat.id))
            {
                to.sway_since = from.sway_since;
                to.sway_realm = from.sway_realm;
                to.sway_titles = from.sway_titles;
            }
            EndSway(kingdom, record: false);
        }
        if (Sway.enabled)
            foreach (Realm realm in realms)
                using (FrameProfiler.Measure("天下大势·区域霸业"))
                    HegemonyIn(realm, tracked);
        // 没算进任何天下的霸主(都城丢了、天下有了共主、天下散了、规则关了)：失势
        foreach (Kingdom kingdom in World.world.kingdoms.list.ToList())
        {
            if (!IsHegemon(kingdom) || tracked.Contains(kingdom)) continue;
            Realm home = realms.FirstOrDefault(realm => realm.IsHome(kingdom));
            string why = !Sway.enabled ? "规则关了" : home == null ? "都城不在哪个天下" : home.lead == null ? "天下无帝国法理" :
                TianxiaSystem.Holder(home.lead) is Kingdom holder ? "天下有了共主 " + holder.GetKingdomName() : "不在本天下清点";
            LogService.LogInfo($"[EmpireCraft][区域霸业] {kingdom.GetKingdomName()} 失势({why})");
            EndSway(kingdom, record: Sway.enabled);
        }
    }

    private static void HegemonyIn(Realm realm, HashSet<Kingdom> tracked)
    {
        if (realm.lead == null) return;
        Kingdom unifier = realm.members.FirstOrDefault(realm.UnifiedBy);
        // 天下有主(治世、动荡)：不出霸主。共主的朝廷已成霸府时局(号令不行、天下皆成军府)的照样出
        Kingdom holder = TianxiaSystem.Holder(realm.lead);
        if (holder != null && !HegemonCourt.Active(holder.GetEmpire())) return;
        var spheres = new Dictionary<Kingdom, HashSet<KingdomTitle>>();
        // 原有的霸主：成了统一者的不再是霸主，霸域里占得太少、城太少的失势
        foreach (Kingdom hegemon in realm.members.Where(IsHegemon).OrderByDescending(member => realm.held[member]).ToList())
        {
            var data = hegemon.GetOrCreate();
            if (hegemon == unifier || data.unify_since >= 0d || TianxiaSystem.HoldsMandate(hegemon, realm.lead))
            {
                LogService.LogInfo($"[EmpireCraft][区域霸业] {realm.line}：{hegemon.GetKingdomName()} 由霸主而{(data.unify_since >= 0d ? "问鼎" : "受命")}");
                EndSway(hegemon, record: false);
                continue;
            }
            // 记的是别的天下：在那边清点(刚称帝、还没记天下的在都城所在的天下清点)
            if (data.sway_realm != realm.Key && !(string.IsNullOrEmpty(data.sway_realm) && realm.IsHome(hegemon))) continue;
            HashSet<KingdomTitle> sphere = SphereOf(hegemon, realm, unifier, out _);
            float share = HeldShare(hegemon, sphere, out _);
            int cities = realm.held[hegemon];
            if (!MaySway(hegemon) || Sway.Falls(cities, share) || spheres.Count >= Sway.max_per_realm)
            {
                LogService.LogInfo($"[EmpireCraft][区域霸业] {realm.line}：{hegemon.GetKingdomName()} 失势(霸域{sphere.Count}块占{share:P0}，{cities}城)");
                EndSway(hegemon, record: true);
                continue;
            }
            data.sway_realm = realm.Key;
            spheres[hegemon] = sphere;
            tracked.Add(hegemon);
        }
        // 新起的：城多的先看；都城在别家霸域里的不另立
        var power = new Dictionary<Kingdom, double>();
        foreach (Kingdom candidate in realm.members.Where(member => !IsHegemon(member) && member != unifier && realm.IsHome(member) &&
                         member.GetOrCreate().unify_since < 0d && !TianxiaSystem.HoldsMandate(member, realm.lead) && MaySway(member))
                     .OrderByDescending(member => realm.held[member]).ThenBy(member => member.id).Take(SwayCandidates).ToList())
        {
            if (spheres.Count >= Sway.max_per_realm) break;
            KingdomTitle seat = candidate.capital?.GetTitle();
            if (seat == null || spheres.Values.Any(sphere => sphere.Contains(seat))) continue;
            List<KingdomTitle> home = HomeOf(candidate, out float share);
            if (home.Count == 0) continue;
            // 这片里的别家，最强的国力
            var homeCities = new HashSet<City>(home.SelectMany(title => title.city_list).Where(city => city?.data != null && !city.isRekt()));
            double second = 0d;
            foreach (Kingdom other in realm.members)
            {
                if (other == candidate || !homeCities.Any(city => city.kingdom != null && Sovereign(city.kingdom) == other)) continue;
                if (!power.TryGetValue(other, out double strength)) power[other] = strength = WarSituation.Power(other);
                second = Math.Max(second, strength);
            }
            if (!power.TryGetValue(candidate, out double ours)) power[candidate] = ours = WarSituation.Power(candidate);
            if (!Sway.Rises(realm.held[candidate], share, ours, second)) continue;
            var data = candidate.GetOrCreate();
            data.sway_since = World.world.getCurWorldTime();
            data.sway_realm = realm.Key;
            HashSet<KingdomTitle> sphere = SphereOf(candidate, realm, unifier, out _);
            spheres[candidate] = sphere;
            tracked.Add(candidate);
            KingdomTitle lead = home[0];
            Record(candidate, "sway_rise_history", candidate.GetKingdomName(), lead.data?.name ?? "");
            LogService.LogInfo($"[EmpireCraft][区域霸业] {realm.line}：{candidate.GetKingdomName()} 称雄 {lead.data?.name}(同系 {home.Count} 块占{share:P0}，" +
                               $"国力比{(second > 0d ? ours / second : 0d):0.0})");
        }
        // 记下霸域、可兼并的各家；霸域里的小国归附
        foreach (KeyValuePair<Kingdom, HashSet<KingdomTitle>> pair in spheres)
        {
            Kingdom hegemon = pair.Key;
            HashSet<KingdomTitle> sphere = pair.Value;
            float share = HeldShare(hegemon, sphere, out int total);
            hegemon.GetOrCreate().sway_titles = sphere.Select(title => title.id).OrderBy(id => id).ToList();
            SwayShares[hegemon.id] = share;
            List<Kingdom> prey = realm.members.Where(rival => rival != hegemon && rival != unifier && Sovereign(rival) == rival &&
                                                              !TianxiaSystem.HoldsMandate(rival, realm.lead) && !Exempt(rival) &&
                                                              !WarlordEraSystem.Dependent(rival) && rival.capital?.GetTitle() is KingdomTitle seat &&
                                                              sphere.Contains(seat) && Borders(hegemon, rival))
                .OrderBy(rival => WarSituation.SideCities(rival)).ThenBy(rival => rival.id).ToList();
            SwayPrey[hegemon.id] = prey;
            SwaySubmissions(hegemon, prey, share);
            LogService.LogInfo($"[EmpireCraft][区域霸业] {realm.line}：{hegemon.GetKingdomName()} 霸域 {sphere.Count} 块 {total} 城占{share:P0}，" +
                               $"可兼并 {prey.Count} 家{(prey.Count > 0 ? "(" + string.Join(",", prey.Take(4).Select(rival => rival.GetKingdomName())) + ")" : "")}");
        }
    }

    // 霸域里一两城的小国，正规军不到霸主几成的，每年有机会举国归附(帝国不归附；高原之国只称臣)
    private static void SwaySubmissions(Kingdom hegemon, List<Kingdom> prey, float share)
    {
        float ours = Army(hegemon).strength;
        foreach (Kingdom rival in prey.ToList())
        {
            if (!Alive(rival) || Sovereign(rival) != rival || rival.IsEmpire() ||
                EmpireCraft.Scripts.Compatibility.AncientWarfareCompatibility.Owns(rival)) continue;
            if (!Sway.MaySubmit(rival.cities?.Count ?? 0, Army(rival).strength, ours) || UnityEngine.Random.value >= Sway.submit_chance) continue;
            if (PlateauTributary.SubmitsInstead(hegemon, rival)) continue;
            LogService.LogInfo($"[EmpireCraft][区域霸业] {rival.GetKingdomName()} 见 {hegemon.GetKingdomName()} 称雄一方(霸域占{share:P0})，举国归附");
            Annex(hegemon, rival, null, "sway_submit_history");
            prey.Remove(rival);
        }
    }

    private static bool Swaying(Kingdom kingdom) =>
        IsHegemon(kingdom) && Sovereign(kingdom) == kingdom && kingdom.GetOrCreate().unify_since < 0d;

    // 月结：兵败如山倒、罢掉僵住的仗，再挑一家开兼并之战
    private static void MonthHegemon(Kingdom hegemon)
    {
        if (!Swaying(hegemon)) return;
        foreach (War war in hegemon.getWars().ToList())
        {
            if (war?.data == null || war.hasEnded() || !war.isAttacker(hegemon) || !IsSwayWar(war, hegemon)) continue;
            Kingdom foe = Sovereign(war.getMainDefender());
            if (Alive(foe) && foe != hegemon) FrontCollapse.Check(hegemon, foe, war);
        }
        EndIdleWars(hegemon);
        DeclareSway(hegemon);
    }

    private static void DeclareSway(Kingdom hegemon)
    {
        if (!SwayPrey.TryGetValue(hegemon.id, out List<Kingdom> prey) || prey.Count == 0) return;
        SwayShares.TryGetValue(hegemon.id, out float share);
        int bigWars = 0, smallWars = 0;
        foreach (War war in hegemon.getWars())
        {
            if (war?.data == null || war.hasEnded() || !war.isAttacker(hegemon) || !IsSwayWar(war, hegemon) ||
                !UnificationRules.HoldsSlot(IdleMonths(war), StallMonths(hegemon, war))) continue;
            Kingdom foe = Sovereign(war.getMainDefender());
            if (Alive(foe) && Sway.Small(WarSituation.SideCities(foe))) smallWars++;
            else bigWars++;
        }
        bool mayBig = Sway.MayOpen(false, bigWars, smallWars, share), maySmall = Sway.MayOpen(true, bigWars, smallWars, share);
        if (!mayBig && !maySmall || CorpsSystem.Unpaid(hegemon) || CorpsSystem.CannotFundWar(hegemon) && !UnifyMerit.Pressed(hegemon) || WarSituation.Overstretched(hegemon) ||
            WarGoalSystem.FightingForSurvival(hegemon, seriousOnly: true) || WarMuster.Mustering(hegemon)) return;
        int ours = WarSituation.SideCities(hegemon), engaged = EngagedCities(hegemon, ours),
            engagedByUs = EngagedCities(hegemon, ours, ownOnly: true);
        foreach (Kingdom target in prey)
        {
            int theirs = Alive(target) ? WarSituation.SideCities(target) : 0;
            bool small = Sway.Small(theirs);
            if (!(small ? maySmall : mayBig)) continue;
            if (!Alive(target) || Sovereign(target) != target || hegemon.isInWarWith(target) || Shunned(hegemon, target) ||
                TribalFissionService.Bound(hegemon, target) || UnificationRules.TwoFronts(ours, small ? engagedByUs : engaged, theirs) ||
                !Borders(hegemon, target) ||
                // 停战未满、同盟姻亲这些照旧守(自己的朝贡国可以收)。集结期间每月按同一道闸再看，登记前不先看会每月定策又作罢
                !WarGate.CanDeclare(hegemon, target, ownTributary: true)) continue;
            void Begun(War war)
            {
                war.GetOrCreate().war_label = SwayLabel;
                WarGoalSystem.Preset(war, CasteSystem.Spare(hegemon, target, WarGoal.吞并));
            }
            if (!WarMuster.Declare(hegemon, target, EmpireWarType.None, CasteSystem.Spare(hegemon, target, WarGoal.吞并), after: Begun, gate: WarMuster.Gate.OwnTributary)) continue;
            LogService.LogInfo($"[EmpireCraft][区域霸业] {hegemon.GetKingdomName()} 兼并霸域里的 {target.GetKingdomName()}({theirs} 城，手上打大国 {bigWars} 场、收小国 {smallWars} 场)");
            return;
        }
    }
}
